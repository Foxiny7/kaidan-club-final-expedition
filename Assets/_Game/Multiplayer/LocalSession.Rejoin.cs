using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HakoOnna.Art;
using HakoOnna.Rules;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Coming back into a match after a lost connection (the user, 2026-12-04: “同时增加 掉线中途重连加入的功能”).
    // Rooms only (the game's own server, and the guests of a room a player hosts); the solo test and the quick
    // launches know nothing of it. The rules: LobbyRules (Hold / Rejoin / Expired), MatchRules.Rejoin.cs, MatchIds.
    //
    // Who is who. Every install makes itself an id once (InstallId) and sends it when it joins; the server keeps it
    // with the seat and never shows or logs it. A player's number in the match is the number of the connection they
    // first came in on (LobbyRules.Member.Id): the rules, the roster, the seats, the teammate column and the voice
    // all go by it. A connection that came back has a new number; MatchOf / Online translate at the network's edge.
    //
    // Lost (OnDisconnected → TryHoldSeat): a living explorer's or her seat is held for GameConfig.rejoinHoldSeconds.
    // The explorer's pawn stays where it stood, owned by the server (NetworkPlayer.Rejoin.cs); her pawn stays hidden
    // and a hunt ends at once (HuntView.Rejoin.cs). Leaving by the menu says so first and holds nothing; the dead,
    // those out of the gate, and players without an install id are let go as before.
    // Watching (the user, 2026-12-05: “我已经死亡了当时观战我突然退游戏了 再启动就无法继续观战”): a watch seat, or
    // an explorer taken by her or out of the gate, whose connection is lost, keeps the seat as one who only watches
    // (LobbyRules.HoldToWatch) until the match is over, and comes back straight into watching (WatchAgain). Leaving
    // by the menu still holds nothing.
    //
    // Back (ApproveRejoin → WelcomeBack): a started room takes only the install whose seat is held. The pawn is
    // handed to the new connection as a fresh spawn that it owns, and SendMatchState sends what a screen that was
    // not there cannot know (the audit is in the report of 2026-12-04; everything else already reaches a late
    // joiner by itself: network variables and lists, things on the ground, SendLoot, the safe's snapshot, the
    // teammate column, the hunt's snapshot).
    //
    // Out of time (TickHolds): the explorer leaves the match as after any lost connection, but what they carried
    // falls where they stood and their keys go back onto key spots (MatchRules.AbandonExplorer); her pawn goes and
    // the match runs on without her.
    public sealed partial class LocalSession
    {
        // Named messages (not table keys).
        private const string SelfMessage = "Hako/You", MatchStateMessage = "Hako/MatchState", LeaveMessage = "Hako/Leave";
        private const string RefusedGone = "dialog.rejoinGone";
        // An approved knock that never turns into a connection gives the seat back to its hold after this long.
        private const float ClaimSeconds = 15f;

        // ------------------------------------------------------------------ who is who

        private readonly MatchIds ids = new MatchIds();
        // A client that came back: its number in the match, told by the server (null: its own connection's).
        private ulong? matchSelf;

        // Server: the match number a connection stands for (itself, unless it came back).
        internal ulong MatchOf(ulong client) => ids.MatchOf(client);

        // Server: is this player on a connection right now, and which.
        internal bool Online(ulong matchId, out ulong client)
        {
            client = ids.ClientOf(matchId);
            return manager && manager.IsListening && manager.IsServer && manager.ConnectedClients.ContainsKey(client) &&
                   ids.MatchOf(client) == matchId;
        }

        // The id this install made for itself, sent with every join and kept by the server with the seat. Never
        // shown, never sent to another client, never logged. -hakoInstall gives a second copy of the game on the
        // same PC an id of its own (they share the saved one), for tests.
        internal static string InstallId
        {
            get
            {
                string forced = LobbyRules.CleanInstall(Argument("-hakoInstall"));
                if (forced.Length > 0) return forced;
                string id = LobbyRules.CleanInstall(PlayerPrefs.GetString(InstallKey, ""));
                if (id.Length > 0) return id;
                id = Guid.NewGuid().ToString("N");
                PlayerPrefs.SetString(InstallKey, id);
                PlayerPrefs.Save();
                return id;
            }
        }

        private const string InstallKey = "Hako.Install";

        // ------------------------------------------------------------------ server: the seats that are held

        private struct Claim
        {
            public ulong Id;
            public double Until;
            public float At;
        }

        private sealed class Takeover
        {
            public NetworkManager.ConnectionApprovalResponse Response;
            public ulong Client;
            public string Install;
        }

        // Approved to come back, not connected yet: connection → the seat's number and the hold it had.
        private readonly Dictionary<ulong, Claim> claims = new Dictionary<ulong, Claim>();
        // Connections that said they are leaving by the menu: nothing is held for them.
        private readonly HashSet<ulong> goodbyes = new HashSet<ulong>();
        // Knocks to come back from an install whose old connection still looks alive: decided on the next frame.
        private readonly List<Takeover> takeovers = new List<Takeover>();
        // Which containers each player has opened (the map's green; SendMatchState).
        private readonly Dictionary<ulong, HashSet<int>> openedBy = new Dictionary<ulong, HashSet<int>>();
        private bool pawnsOut;
        private IEnumerator rejoinRun;

        private static double HoldNow => Time.realtimeSinceStartupAsDouble;

        // From ListenToRoom.
        private void ListenToRejoin()
        {
            var messages = manager.CustomMessagingManager;
            messages.RegisterNamedMessageHandler(SelfMessage, ReceiveSelf);
            messages.RegisterNamedMessageHandler(MatchStateMessage, ReceiveMatchState);
            messages.RegisterNamedMessageHandler(LeaveMessage, ReceiveLeave);
            if (rejoinRun != null) StopCoroutine(rejoinRun);
            rejoinRun = RunRejoin();
            StartCoroutine(rejoinRun);
        }

        // From ClearMatch: a new room.
        private void ResetRejoin()
        {
            ids.Clear();
            claims.Clear();
            goodbyes.Clear();
            takeovers.Clear();
            openedBy.Clear();
            pawnsOut = false;
            matchSelf = null;
            restore = null;
        }

        private IEnumerator RunRejoin()
        {
            while (true)
            {
                yield return null;
                if (!manager || !manager.IsListening || leaving) continue;
                if (manager.IsServer) TickHolds();
                else
                {
                    TickMemory();
                    TickRestore();
                }
            }
        }

        // Server: is this seat held for a lost connection, and for how many more seconds.
        internal bool SeatAway(ulong matchId, out float left)
        {
            var member = lobby?.Find(matchId);
            left = member != null && member.Away ? Mathf.Max(0f, (float)(member.HeldUntil - HoldNow)) : 0f;
            return member != null && member.Away;
        }

        private NetworkHider HiderPawn()
        {
            foreach (var hider in FindObjectsByType<NetworkHider>(FindObjectsSortMode.None))
                if (hider.IsSpawned) return hider;
            return null;
        }

        private NetworkObject PawnObject(LobbyRules.Member member)
        {
            if (member.IsGhost)
            {
                var hider = HiderPawn();
                return hider ? hider.NetworkObject : null;
            }
            var pawn = PawnOf((long)member.Id);
            return pawn ? pawn.NetworkObject : null;
        }

        // Is there anything to come back to: her while she is not beaten, a living explorer still in the house.
        // (Before the pawns are out, during the gate intro, every seat is.)
        private bool Holdable(LobbyRules.Member member)
        {
            if (member == null || !member.Seated || Rules == null) return false;
            if (WatchingMatch(member)) return true;
            if (member.IsGhost) return Rules.Phase != HuntPhase.Dead;
            if (!pawnsOut) return true;
            var pawn = PawnOf((long)member.Id);
            return pawn && pawn.IsSpawned && !pawn.Taken && pawn.CanBeGrabbed;
        }

        // Server: this player only watches the match by now (a watch seat; an explorer taken or out of the gate).
        private bool WatchingMatch(LobbyRules.Member member)
        {
            if (member == null || !member.Seated || member.IsGhost || Rules == null) return false;
            if (member.IsWatcher) return true;
            if (!pawnsOut || !member.IsExplorer) return false;
            var fate = Rules.FateOf(checked((int)member.Id));
            return fate == Fate.Taken || fate == Fate.Escaped;
        }

        // Server: what a returning screen watches as (SendSelf): 0 plays on, 1 one of the dead, 2 out of the gate,
        // 3 a watch seat.
        private byte WatchKind(LobbyRules.Member member)
        {
            if (!WatchingMatch(member)) return 0;
            if (member.IsWatcher) return 3;
            return Rules.FateOf(checked((int)member.Id)) == Fate.Escaped ? (byte)2 : (byte)1;
        }

        // Server: hold the seat of a lost connection; a watching one until the match is over.
        private bool HoldSeat(LobbyRules.Member member, double until) =>
            member != null && (WatchingMatch(member) ? lobby.HoldToWatch(member.Id, double.MaxValue) : lobby.Hold(member.Id, until));

        // Server, from SpawnMatchPawns: a pawn of a room's match is kept when its connection goes, and belongs to
        // the player's number in the match. A player who is away already (lost during the gate intro) gets theirs
        // all the same, standing at the spawn point with the server as its owner until they are back.
        private void SpawnForSeat(NetworkObject pawn, LobbyRules.Member member)
        {
            pawnsOut = true;
            pawn.DontDestroyWithOwner = true;
            bool online = Online(member.Id, out ulong client);
            if (pawn.TryGetComponent<NetworkPlayer>(out var explorer)) explorer.Bind(member.Id);
            if (pawn.TryGetComponent<NetworkHider>(out var hider))
            {
                hider.Bind(member.Id);
                // Her pawn is seen only by its own client (where she hides stays secret); by nobody while she is away.
                if (online) pawn.CheckObjectVisibility = observer => observer == client;
                else pawn.CheckObjectVisibility = _ => false;
                // A player object is otherwise shown to every player who already has a pawn, whatever the check
                // says (NetworkSpawnManager.AddPlayerObject). Without observers it is sent to nobody, its owner
                // included, so the owner is shown it by hand below.
                pawn.SpawnWithObservers = false;
            }
            if (online)
            {
                pawn.SpawnAsPlayerObject(client);
                if (hider && !pawn.IsNetworkVisibleTo(client)) pawn.NetworkShow(client);
            }
            else
            {
                // Approved to come back and not in yet: as in Decide, their own pawn is kept out of what they are
                // sent as they come in.
                foreach (var claim in claims)
                    if (claim.Value.Id == member.Id && !member.IsGhost)
                    {
                        ulong claimant = claim.Key;
                        pawn.CheckObjectVisibility = observer => observer != claimant;
                    }
                pawn.Spawn();
            }
        }

        // Server, room mode: her pawn for her seat.
        private void SpawnHiderForSeat(LobbyRules.Member member) =>
            SpawnForSeat(Instantiate(Resources.Load<GameObject>("HakoOnnaPlayer")).GetComponent<NetworkObject>(), member);

        // Server, from OnDisconnected. True: the seat is held, and nothing of this player is cleared away.
        private bool TryHoldSeat(ulong client)
        {
            if (!roomMode || !manager || !manager.IsServer || lobby == null || leaving || manager.ShutdownInProgress) return false;
            // Approved to come back and gone again before it was in: the seat goes back to the hold it had.
            if (claims.TryGetValue(client, out var claim))
            {
                claims.Remove(client);
                if (HoldSeat(lobby.Find(claim.Id), claim.Until)) return true;
            }
            if (!lobby.Started || MatchOver || goodbyes.Contains(client)) return false;
            ulong id = ids.MatchOf(client);
            var member = lobby.Find(id);
            if (!Holdable(member) || !HoldSeat(member, HoldNow + Config.rejoinHoldSeconds)) return false;
            ids.Forget(client);
            teamSent.Remove(client);
            if (WatchingMatch(member))
                spectators.Remove(id);   // nothing is sent to them while they are away (WelcomeBack adds them again)
            else if (member.IsGhost)
            {
                var hider = HiderPawn();
                if (hider) hider.NetworkObject.CheckObjectVisibility = _ => false;
                if (Hunt) Hunt.HerAway();
            }
            else
            {
                var pawn = PawnOf((long)id);
                if (pawn) pawn.WentAway();
            }
            IntroLeft(id);
            teamClock = TeamTick;
            SendRoom();
            Debug.Log("[Hako] The connection of player " + id + " is lost: the seat is held " +
                      (WatchingMatch(member) ? "to watch until the match is over." : "for " + Mathf.RoundToInt(Config.rejoinHoldSeconds) + " s."));
            return true;
        }

        // Server, from OnDisconnected when nothing is held: what the network no longer removes by itself.
        private void ReleaseSeat(ulong client)
        {
            ulong id = ids.MatchOf(client);
            ids.Forget(client);
            goodbyes.Remove(client);
            if (!roomMode || !manager || !manager.IsServer || lobby == null || leaving || manager.ShutdownInProgress || !pawnsOut) return;
            var member = lobby.Find(id);
            if (member == null) return;
            var pawn = PawnObject(member);
            if (pawn && pawn.IsSpawned) pawn.Despawn();
        }

        // Server, every frame.
        private void TickHolds()
        {
            if (lobby == null || !lobby.Started) return;
            if (takeovers.Count > 0)
            {
                var waiting = takeovers.ToArray();
                takeovers.Clear();
                foreach (var knock in waiting)
                {
                    // The old connection goes first (its seat is then held like any lost one), and the knock is judged.
                    var member = lobby.FindInstall(knock.Install);
                    if (member != null && !member.Away && Online(member.Id, out ulong old) && old != manager.LocalClientId && old != knock.Client)
                        manager.DisconnectClient(old, RefusedGone);
                    Decide(knock.Client, knock.Install, true, knock.Response);
                    knock.Response.Pending = false;
                }
            }
            if (claims.Count > 0)
                foreach (var pair in claims.ToArray())
                    if (!manager.ConnectedClients.ContainsKey(pair.Key) && Time.realtimeSinceStartup - pair.Value.At > ClaimSeconds)
                    {
                        claims.Remove(pair.Key);
                        HoldSeat(lobby.Find(pair.Value.Id), pair.Value.Until);
                    }
            if (!lobby.AnyAway) return;
            double now = HoldNow;
            bool changed = false;
            foreach (var member in lobby.Members.ToArray())
            {
                if (!member.Away) continue;
                if (MatchOver)
                {
                    // The match is over: nobody comes back into it.
                    lobby.Leave(member.Id);
                    changed = true;
                }
                else if (now >= member.HeldUntil)
                {
                    Expire(member);
                    changed = true;
                }
                else if (!Holdable(member))
                {
                    // Taken, executed or out of the gate while away: nothing is left to come back to.
                    spectators.Remove(member.Id);
                    lobby.Leave(member.Id);
                    changed = true;
                }
            }
            if (!changed) return;
            teamClock = TeamTick;
            SendRoom();
            if (dedicated && lobby.Members.Count == 0) ReturnToMenu(null);
        }

        // Server: the hold ran out.
        private void Expire(LobbyRules.Member member)
        {
            ulong id = member.Id;
            Debug.Log("[Hako] Player " + id + " did not come back: the seat is given up.");
            if (member.IsGhost)
            {
                // The match runs on without her, as when her player leaves.
                var hider = HiderPawn();
                if (hider) hider.NetworkObject.Despawn();
            }
            else
            {
                var pawn = PawnOf((long)id);
                if (pawn && pawn.IsSpawned)
                {
                    // What they carried falls where they stand (the pawn is still there for it), then the pawn goes.
                    Rules.AbandonExplorer(checked((int)id));
                    pawn.NetworkObject.Despawn();
                }
                spawnSlots.Remove(id);
            }
            spectators.Remove(id);
            lobby.Leave(id);
            CheckEnding();
        }

        // Server, from ApproveForRoom: a knock on a room whose match has started, or one that asks to come back.
        private void ApproveRejoin(ulong client, string install, bool rejoin, NetworkManager.ConnectionApprovalResponse response)
        {
            var member = lobby.Started && !MatchOver ? lobby.FindInstall(install) : null;
            // The seat's old connection still looks alive (the player's network dropped and the server has not
            // noticed yet, or the game was started again): the new knock wins 【建议】, decided on the next frame.
            if (rejoin && member != null && !member.Away && Holdable(member) && Online(member.Id, out ulong old) &&
                old != manager.LocalClientId && old != client)
            {
                response.Pending = true;
                takeovers.Add(new Takeover { Response = response, Client = client, Install = install });
                return;
            }
            Decide(client, install, rejoin, response);
        }

        private void Decide(ulong client, string install, bool rejoin, NetworkManager.ConnectionApprovalResponse response)
        {
            response.CreatePlayerObject = false;
            response.Approved = false;
            // A new player finds the match started; one who asked to come back finds no seat held for them.
            response.Reason = rejoin ? RefusedGone : "dialog.started";
            if (lobby == null || !lobby.Started || MatchOver || leaving) return;
            var held = lobby.FindInstall(install);
            if (held == null || !held.Away || !Holdable(held)) return;
            double until = held.HeldUntil;
            var member = lobby.Rejoin(install, HoldNow);
            if (member == null) return;
            claims[client] = new Claim { Id = member.Id, Until = until, At = Time.realtimeSinceStartup };
            // The pawn is not in what the new connection is sent as it comes in: it gets it a moment later as a
            // pawn of its own (WelcomeBack), so that it starts on that screen the way an owner's pawn does.
            var pawn = WatchingMatch(member) ? null : PawnObject(member);
            if (pawn)
            {
                if (member.IsGhost) pawn.CheckObjectVisibility = _ => false;
                else pawn.CheckObjectVisibility = observer => observer != client;
            }
            response.Approved = true;
            response.Reason = "";
        }

        // Server, from RoomConnected: a connection that was approved to come back is in.
        private void WelcomeBack(ulong client)
        {
            if (!claims.TryGetValue(client, out var claim)) return;
            claims.Remove(client);
            var member = lobby?.Find(claim.Id);
            if (member == null) return;
            ids.Bind(client, member.Id);
            byte watch = WatchKind(member);
            SendSelf(client, member.Id, watch);
            if (watch != 0)
            {
                // Nothing to hand back: they watch the living again, as from the moment they were taken (AddSpectator).
                AddSpectator(member.Id);
                if (introClock != null && !introClock.Over(ServerNow)) SendIntro();
                SendMatchState(client, member);
                SendBoxHolds(client);
                if (Hunt) Hunt.Resend();
                teamClock = TeamTick;
                Debug.Log("[Hako] Player " + member.Id + " is back to watch the match.");
                return;
            }
            var pawn = PawnObject(member);
            if (pawn && pawn.IsSpawned)
            {
                if (member.IsGhost) pawn.CheckObjectVisibility = observer => observer == client;
                else pawn.CheckObjectVisibility = null;
                // Shown first: ownership only goes to a client that sees the object.
                if (!pawn.IsNetworkVisibleTo(client)) pawn.NetworkShow(client);
                pawn.ChangeOwnership(client);
                manager.ConnectedClients[client].PlayerObject = pawn;
                if (pawn.TryGetComponent<NetworkPlayer>(out var explorer)) explorer.CameBack();
            }
            // Still at the gate: the rest of the intro (the pawns come when it is over, SpawnMatchPawns).
            if (introClock != null && !introClock.Over(ServerNow)) SendIntro();
            SendMatchState(client, member);
            SendBoxHolds(client);
            if (Hunt)
            {
                if (member.IsGhost) Hunt.HerBack();
                else Hunt.Resend();
            }
            teamClock = TeamTick;
            Debug.Log("[Hako] Player " + member.Id + " is back in the match.");
        }

        // `watch`: WatchKind (0: the pawn is handed back).
        private void SendSelf(ulong client, ulong id, byte watch)
        {
            using (var writer = new FastBufferWriter(16, Allocator.Temp))
            {
                writer.WriteValueSafe(id);
                writer.WriteValueSafe(watch);
                manager.CustomMessagingManager.SendNamedMessage(SelfMessage, client, writer);
            }
        }

        private void ReceiveSelf(ulong sender, FastBufferReader reader)
        {
            if (manager.IsServer) return;
            try
            {
                reader.ReadValueSafe(out ulong id);
                reader.ReadValueSafe(out byte watch);
                matchSelf = id;
                if (watch != 0 && watchRun == null) watchRun = StartCoroutine(WatchAgain(watch));
            }
            catch (OverflowException) { }
        }

        // Client, back in a match it only watches: the black card, then the living, as at the moment it was taken
        // (NetworkPlayer.cs), out of the gate, or sat on a watch seat (WatchMatch). The explorers' pawns arrive with
        // the first sync; during the gate intro it waits for the intro as a watcher does.
        private IEnumerator WatchAgain(byte kind)
        {
            float until = Time.unscaledTime + 10f;
            while (!leaving && !MatchOver && !SpectatorView.Current && Time.unscaledTime < until &&
                   (lobby == null || !lobby.Started || SpectatorView.Living().Count == 0 || (Intro != null && ServerNow < Intro.End)))
                yield return null;
            if (leaving || MatchOver || SpectatorView.Current) yield break;
            var at = spawnPoints.Length > 0 ? spawnPoints[0].position : Vector3.zero;
            var living = SpectatorView.Living();
            if (living.Count > 0) at = living[0].transform.position;
            string card = kind == 3 ? "spectator.watcher" : kind == 2 ? "spectator.escaped" : "spectator.taken";
            SpectatorView.Begin(this, WatcherCamera(), at, card, kind != 1);
        }

        // A client leaving by the menu says so, so that its seat is not held (LeaveRoom).
        private void SayGoodbye()
        {
            if (manager && manager.IsServer) return;
            ForgetMatch();
            if (!manager || !manager.IsListening || !connected) return;
            using (var writer = new FastBufferWriter(4, Allocator.Temp))
            {
                writer.WriteValueSafe((byte)1);
                manager.CustomMessagingManager.SendNamedMessage(LeaveMessage, NetworkManager.ServerClientId, writer);
            }
        }

        private void ReceiveLeave(ulong sender, FastBufferReader reader)
        {
            if (manager.IsServer) goodbyes.Add(sender);
        }

        // Server, from NetworkPlayer.RecordOpenedOnMap: this player's search opened this container.
        internal void NoteOpened(ulong matchId, int box)
        {
            if (!openedBy.TryGetValue(matchId, out var set)) openedBy[matchId] = set = new HashSet<int>();
            set.Add(box);
        }

        // ------------------------------------------------------------------ what a returning screen is sent

        // Server: the state of the match that only went out as events while this screen was away (or before it was
        // started again), in one message that makes no sound. Everything else reaches it as it reaches anyone who
        // connects: see the header.
        private void SendMatchState(ulong client, LobbyRules.Member member)
        {
            if (!manager.IsServer || client == manager.LocalClientId || Rules == null) return;
            var own = openedBy.TryGetValue(member.Id, out var mine) ? mine.ToArray() : Array.Empty<int>();
            var others = new HashSet<int>();
            if (!member.IsGhost)
                foreach (var pair in openedBy)
                    if (pair.Key != member.Id) others.UnionWith(pair.Value);
            others.ExceptWith(own);
            var lit = OilLampVisual.All.Where(lamp => lamp.IsLit).Select(lamp => lamp.Id).ToArray();
            byte parts = 0, opened = 0, voided = 0;
            if (Well)
            {
                if (Well.IsInstalled(WellPart.Pulley)) parts |= 1;
                if (Well.IsInstalled(WellPart.Rope)) parts |= 2;
                if (Well.IsInstalled(WellPart.Bucket)) parts |= 4;
            }
            for (int i = 0; i < routeOpen.Length; i++)
            {
                if (routeOpen[i]) opened |= (byte)(1 << i);
                if (routeVoid[i]) voided |= (byte)(1 << i);
            }
            var doors = Array.ConvertAll(Doors, door => (byte)(door.IsOpen ? 1 : 0));
            using (var writer = new FastBufferWriter(1024, Allocator.Temp, 32768))
            {
                writer.WriteValueSafe(ruledOut.ToArray());
                writer.WriteValueSafe(LargestPlace);
                writer.WriteValueSafe(WoodTaken);
                writer.WriteValueSafe(parts);
                writer.WriteValueSafe(RemainsRaised);
                writer.WriteValueSafe((byte)FireStage);
                writer.WriteValueSafe(SealedBox);
                writer.WriteValueSafe(SealLeft);
                writer.WriteValueSafe(lit);
                writer.WriteValueSafe(opened);
                writer.WriteValueSafe(voided);
                writer.WriteValueSafe(traps.Count);
                foreach (var trap in traps)
                {
                    writer.WriteValueSafe(trap != null);
                    writer.WriteValueSafe(trap != null ? trap.At : Vector3.zero);
                    writer.WriteValueSafe(trap != null ? trap.Yaw : 0f);
                    writer.WriteValueSafe(trap != null && trap.Sprung);
                }
                writer.WriteValueSafe(CorpseEmptied);
                writer.WriteValueSafe(doors);
                writer.WriteValueSafe(!member.IsGhost && Rules.PersonalRouteDone(checked((int)member.Id)));
                writer.WriteValueSafe(own);
                writer.WriteValueSafe(others.ToArray());
                manager.CustomMessagingManager.SendNamedMessage(MatchStateMessage, client, writer, NetworkDelivery.ReliableFragmentedSequenced);
            }
        }

        private sealed class Restore
        {
            public int[] Own, Others;
            public bool Personal;
        }

        // What waits for this screen's own pawn (it arrives after the message).
        private Restore restore;

        private void ReceiveMatchState(ulong sender, FastBufferReader reader)
        {
            if (manager.IsServer) return;
            try
            {
                reader.ReadValueSafe(out int[] digits);
                reader.ReadValueSafe(out int largest);
                reader.ReadValueSafe(out int woodTaken);
                reader.ReadValueSafe(out byte parts);
                reader.ReadValueSafe(out bool raised);
                reader.ReadValueSafe(out byte fire);
                reader.ReadValueSafe(out int sealedBox);
                reader.ReadValueSafe(out float sealLeft);
                reader.ReadValueSafe(out int[] lit);
                reader.ReadValueSafe(out byte opened);
                reader.ReadValueSafe(out byte voided);
                reader.ReadValueSafe(out int trapCount);
                var set = new List<(bool there, Vector3 at, float yaw, bool sprung)>();
                for (int i = 0; i < Mathf.Clamp(trapCount, 0, 64); i++)
                {
                    reader.ReadValueSafe(out bool there);
                    reader.ReadValueSafe(out Vector3 at);
                    reader.ReadValueSafe(out float yaw);
                    reader.ReadValueSafe(out bool sprung);
                    set.Add((there, at, yaw, sprung));
                }
                reader.ReadValueSafe(out bool corpseEmptied);
                reader.ReadValueSafe(out byte[] doors);
                reader.ReadValueSafe(out bool personal);
                reader.ReadValueSafe(out int[] own);
                reader.ReadValueSafe(out int[] others);

                // The safe's clues, the well, the fire (LocalSession.Remains.cs), as they stand, without their sounds.
                KnowSafeClues(digits, largest);
                WoodTaken = Mathf.Max(WoodTaken, woodTaken);
                if (Well)
                {
                    if ((parts & 1) != 0) Well.SetInstalled(WellPart.Pulley, true);
                    if ((parts & 2) != 0) Well.SetInstalled(WellPart.Rope, true);
                    if ((parts & 4) != 0) Well.SetInstalled(WellPart.Bucket, true);
                    if (raised)
                    {
                        Well.SalvageProgress = 1f;
                        Well.Remains = WellRemains.Taken;
                    }
                }
                RemainsRaised |= raised;
                FireStage = (FireStage)Mathf.Clamp(fire, 0, (int)FireStage.Burning);
                if (Incinerator)
                {
                    Incinerator.SetRemains(FireStage >= FireStage.Remains);
                    Incinerator.SetWood(FireStage >= FireStage.Wood);
                    Incinerator.SetGasoline(FireStage >= FireStage.Gasoline);
                    if (FireStage == FireStage.Burning)
                    {
                        if (!Incinerator.IsBurning) Incinerator.Ignite(true);
                        if (!fireLoop) fireLoop = ItemFoley.Loop(FireTop, "Foley/Burn_Loop", .85f, 2.5f, 30f);
                    }
                }
                // The talisman on her container, the lamps, the routes, the traps (LocalSession.Items.cs).
                if (IsBox(sealedBox) && sealLeft > 0f)
                {
                    SealedBox = sealedBox;
                    sealShownUntil = Time.unscaledTime + sealLeft;
                    if (sealPaper) Destroy(sealPaper.gameObject);
                    sealPaper = OfudaSeal.Stick(Containers[sealedBox], 0);
                    StopSealPounding();
                    sealPounding = ItemFoley.Loop(BoxFront(sealedBox), "Foley/Seal_Pound_Loop", .7f, 1.5f, 14f);
                }
                foreach (int id in lit)
                {
                    var lamp = OilLampVisual.ById(id);
                    if (lamp) lamp.SetLit(true, true);
                }
                for (int i = 0; i < routeOpen.Length; i++)
                {
                    routeOpen[i] |= (opened & (1 << i)) != 0;
                    routeVoid[i] |= (voided & (1 << i)) != 0;
                }
                for (int i = 0; i < set.Count; i++)
                {
                    if (!set[i].there) continue;
                    while (traps.Count <= i) traps.Add(null);
                    if (traps[i] != null && traps[i].Model) Destroy(traps[i].Model);
                    traps[i] = new Trap { At = set[i].at, Yaw = set[i].yaw };
                    ShowTrap(traps[i], set[i].sprung);
                }
                CorpseEmptied |= corpseEmptied;
                // The doors as they stand (an explorer's pawn asks for them too; her screen has nobody to ask).
                for (int i = 0; i < doors.Length && i < Doors.Length; i++) Doors[i].SetOpenImmediate(doors[i] != 0);
                if (own.Length > 0 || others.Length > 0 || personal)
                    restore = new Restore { Own = own, Others = others, Personal = personal };
            }
            catch (OverflowException) { }
        }

        // Client, every frame: the pawn that was handed back has arrived; what only its own screen keeps goes to it.
        private void TickRestore()
        {
            if (restore == null) return;
            var mine = manager.LocalClient != null ? manager.LocalClient.PlayerObject : null;
            if (!mine || !mine.IsSpawned) return;
            if (mine.TryGetComponent<NetworkPlayer>(out var pawn)) pawn.RestoreKnown(restore.Own, restore.Others, restore.Personal);
            restore = null;
        }

        // ------------------------------------------------------------------ client: the way back in

        // PlayerPrefs: the room of the match this player is in, kept while they are alive in it. A lost connection
        // (or a crash) leaves it there, and the main menu offers 重新加入对局 until the hold has certainly run out.
        // (-hakoInstall gives a second copy of the game on the same PC a memory of its own, as it does an id.)
        private static readonly string MemoryKey = "Hako.Rejoin." + LobbyRules.CleanInstall(Argument("-hakoInstall")) + ".";
        // The stamp is written this often; and the server only starts its hold when it notices the loss, so the
        // way back is offered this much longer than the hold itself 【建议】.
        private const float MemoryEvery = 10f, MemorySlack = 30f;
        // One who only watches may come back for as long as the match runs: by this PC's clock, this long 【建议】.
        private const float WatchMemorySeconds = 1800f;
        private float rememberedAt = -100f, leftCheckedAt = -100f, leftCached;
        private bool rememberedWatching;
        private string joinedName = "";
        private bool joinedToRejoin;

        private void TickMemory()
        {
            if (!roomMode || lobby == null || !connected || !lobby.Started) return;
            // Over: there is nothing to come back to. Taken, out of the gate or on a watch seat: remembered as one who
            // watches, whose seat the server keeps until the match is over (HoldToWatch).
            if (MatchOver)
            {
                if (PlayerPrefs.HasKey(MemoryKey + "At")) ForgetMatch();
                return;
            }
            bool watching = SpectatorView.Current || Watcher;
            if (Time.unscaledTime - rememberedAt < MemoryEvery && watching == rememberedWatching) return;
            rememberedAt = Time.unscaledTime;
            rememberedWatching = watching;
            PlayerPrefs.SetInt(MemoryKey + "Watch", watching ? 1 : 0);
            PlayerPrefs.SetString(MemoryKey + "Address", RoomAddress ?? "");
            PlayerPrefs.SetInt(MemoryKey + "Port", RoomPort);
            PlayerPrefs.SetInt(MemoryKey + "Room", ServerRoom);
            PlayerPrefs.SetString(MemoryKey + "Name", joinedName ?? "");
            PlayerPrefs.SetString(MemoryKey + "At", DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
            PlayerPrefs.Save();
            leftCheckedAt = -100f;
        }

        internal void ForgetMatch()
        {
            foreach (string key in new[] { "Address", "Port", "Room", "Name", "At", "Watch" }) PlayerPrefs.DeleteKey(MemoryKey + key);
            PlayerPrefs.Save();
            leftCheckedAt = -100f;
        }

        // Seconds left to come back into the remembered match, by this PC's clock (0: no match is remembered).
        internal float RejoinLeft
        {
            get
            {
                if (Time.unscaledTime - leftCheckedAt < 1f) return leftCached;
                leftCheckedAt = Time.unscaledTime;
                leftCached = 0f;
                if (!PlayerPrefs.HasKey(MemoryKey + "At")) return 0f;
                if (!long.TryParse(PlayerPrefs.GetString(MemoryKey + "At", ""), NumberStyles.Integer, CultureInfo.InvariantCulture, out long ticks) ||
                    ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks)
                {
                    ForgetMatch();
                    return 0f;
                }
                double gone = (DateTime.UtcNow - new DateTime(ticks, DateTimeKind.Utc)).TotalSeconds;
                float hold = RejoinWatching ? WatchMemorySeconds : manager ? Config.rejoinHoldSeconds : 180f;
                if (gone < -60 || gone > hold + MemorySlack)
                {
                    ForgetMatch();
                    return 0f;
                }
                leftCached = Mathf.Max(1f, hold - (float)gone);
                return leftCached;
            }
        }

        // The remembered match is one this player only watches (the menu offers the way back to watching).
        internal bool RejoinWatching => PlayerPrefs.GetInt(MemoryKey + "Watch", 0) != 0;

        // The room on the game's own server that the remembered match is in (0: none, or not one of those).
        internal int RejoinRoom => RejoinLeft > 0f ? PlayerPrefs.GetInt(MemoryKey + "Room", 0) : 0;

        // The menu's 重新加入对局: knock on the remembered room, asking for the seat that is held.
        internal bool Rejoin()
        {
            if (RejoinLeft <= 0f || !ready || roomMode || manager.IsListening || manager.ShutdownInProgress) return false;
            string address = PlayerPrefs.GetString(MemoryKey + "Address", "");
            int port = PlayerPrefs.GetInt(MemoryKey + "Port", Port);
            if (address.Length == 0 || port < 1 || port > ushort.MaxValue) return false;
            ServerRoom = Mathf.Max(0, PlayerPrefs.GetInt(MemoryKey + "Room", 0));
            JoinRoom(address, (ushort)port, PlayerPrefs.GetString(MemoryKey + "Name", ""), true);
            return true;
        }

        // From RoomStopped: why the network stopped. Refused, or the room closed: no seat waits there.
        private void NoteStopped(string reason)
        {
            if (dedicated || string.IsNullOrEmpty(reason)) return;
            if (reason == RefusedGone || reason == "dialog.started" || reason == "dialog.version" || reason == "dialog.full" ||
                reason == "dialog.hostLeft")
                ForgetMatch();
        }
    }
}
