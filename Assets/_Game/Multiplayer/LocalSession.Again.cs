using System.Collections;
using HakoOnna.Rules;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace HakoOnna.Multiplayer
{
    // Point 26 of the second playtest (the user, 2026-12-05): after the match everyone stays in the room (“结束对局后所有人
    // 都留在房间”), and two of the room's seats only watch (“观战位 2 个”; LobbyRules.FirstWatchSeat).
    //
    // Back to the room. The house is not reset in place: it is loaded again, as it always was after a match
    // (ReturnToMenu), and the players come back into the fresh room by themselves. The results page asks (返回房间,
    // Ask.Back); once everyone still connected has asked, or AgainSeconds after the ending began, the server tells
    // every client (AgainMessage) and loads again: a dedicated server opens the same room afresh, and a player who
    // hosts the room opens it again on the same port. Each client remembers where it was and on which seat (comeBack,
    // kept across the reload), joins again by itself once the house has loaded and asks for that seat; the seats are
    // free, so everyone sits where they sat, then presses 准备 again. 离开房间 on the results page still leaves.
    // Since the third playtest (the user, 2026-12-05: “点击返回房间 玩家会直接回到房间不用等其它人”): on the game's own
    // server the first 返回房间 opens the room again at once. Whoever asked goes with it; the others keep the results on
    // their screen (the connection is gone with the old match, RoomStopped lets it be) and follow the moment they press
    // 返回房间 too, or when the countdown runs out (RoomOpenAgain, BackToRoom). A room a player hosts is that player's
    // house: it opens again when its host asks, or as before.
    //
    // The watchers. No pawn and no part in the rules. On the server they are spectators from the start of the match
    // (SpawnMatchPawns, AddSpectator), so the rolls and the grabs near the explorer they watch reach them as they reach
    // the dead. On their screen the camera watches the explorers as the dead's does (SpectatorView), once the gate
    // intro is over. Out of the voice for the match, as those out of the gate are 【建议】: MatchRules.VoiceReaches knows
    // only those who play, so they neither talk to nor hear the players; the house itself they hear.
    public sealed partial class LocalSession
    {
        private const string AgainMessage = "Hako/Again";
        // After the ending began: its picture (EndingCinematic) and time to read the results 【建议】.
        internal const float AgainSeconds = 120f;
        // A client knocks this many times, a second apart, while the room's server loads the house again.
        private const int AgainKnocks = 45;

        // Kept across the reload: where to go back to, and on which seat.
        private sealed class ComeBack
        {
            public string Address = "";
            public ushort Port;
            public int ServerRoom;
            public string Name = "";
            public int Seat = LobbyRules.NoSeat;
            public bool Host;
        }

        private static ComeBack comeBack;
        // A dedicated server, across its own reload: the install that owned the room, given it back when it comes back
        // (until then whoever came first owns it), for as long as the others may still be knocking.
        private static string ownerAgain;
        private static float ownerAgainUntil;
        // This session came back: the seat it asks for once the room is here.
        private int seatAgain = LobbyRules.NoSeat;
        private bool againSent;
        private float againUntil;
        // This screen asked to go back; the room was opened again while this screen still reads the results.
        private bool askedBack, roomOpenAgain;
        // Every screen: when this match's ending began (for the results page's countdown).
        private float endedAt;
        private Coroutine watchRun;
        private int knocks = ConnectAttempts;

        internal bool Solo => solo;
        // The results page: seconds left before the room opens again by itself.
        internal float AgainLeft => MatchOver ? Mathf.Max(0f, AgainSeconds - (Time.realtimeSinceStartup - endedAt)) : AgainSeconds;
        // This screen watches from a watch seat.
        internal bool Watcher => lobby?.Find(LocalId)?.IsWatcher ?? false;
        // The room is open again and waits for this screen (its results stay up until 返回房间).
        internal bool RoomOpenAgain => roomOpenAgain;

        // The results page's 返回房间: ask, or go at once if the room is open again already.
        internal void BackToRoom()
        {
            if (roomOpenAgain)
            {
                if (!leaving) ReturnToMenu(null);   // comeBack was kept by ReceiveAgain: the reload knocks on the room
                return;
            }
            askedBack = true;
            Ask(LobbyRules.Ask.Back);
        }

        private void ListenToAgain() =>
            manager.CustomMessagingManager.RegisterNamedMessageHandler(AgainMessage, ReceiveAgain);

        // Every screen, ShowEnding. The server starts waiting for everyone to ask.
        private void EndingBegan()
        {
            endedAt = Time.realtimeSinceStartup;
            if (!manager || !manager.IsServer || !roomMode || lobby == null || solo) return;
            againUntil = endedAt + AgainSeconds;
            againSent = false;
            StartCoroutine(AwaitAgain());
        }

        private IEnumerator AwaitAgain()
        {
            while (!leaving && !againSent && lobby != null && lobby.Started)
            {
                if (Time.realtimeSinceStartup >= againUntil)
                {
                    RoomAgain(true);
                    yield break;
                }
                yield return null;
            }
        }

        // Server: after a player asked (ApplyAsk) or left (RoomDisconnected). The game's own server opens the room again
        // at the first ask; a room a player hosts at its host's (see the header).
        private void CheckAgain()
        {
            if (!manager || !manager.IsServer || !roomMode || !MatchOver || lobby == null || !lobby.Started) return;
            if (lobby.EveryoneBack) RoomAgain(true);
            else if (dedicated ? System.Linq.Enumerable.Any(lobby.Members, m => !m.Away && m.Back) : lobby.Find(LocalId)?.Back == true) RoomAgain(false);
        }

        // Server: back to the room. The clients first, then the reload. `everyone`: all go now (all asked, or the time
        // is up); otherwise only those who asked, and the rest when they do.
        private void RoomAgain(bool everyone)
        {
            if (againSent || leaving) return;
            againSent = true;
            if (manager.IsListening && manager.CustomMessagingManager != null)
                using (var writer = new FastBufferWriter(4, Allocator.Temp))
                {
                    writer.WriteValueSafe((byte)(everyone ? 1 : 0));
                    foreach (var client in manager.ConnectedClientsIds)
                        if (client != manager.LocalClientId)
                            manager.CustomMessagingManager.SendNamedMessage(AgainMessage, client, writer);
                }
            // A player's own room: they come back to it too, opening it again where it was (and own it, being first).
            if (!dedicated && manager.IsHost) RememberComeBack(true);
            if (dedicated && lobby.Owner is ulong owner)
            {
                ownerAgain = lobby.Find(owner)?.Install;
                // The owner may still read the results for the rest of the countdown.
                ownerAgainUntil = Time.realtimeSinceStartup + Mathf.Max(0f, againUntil - Time.realtimeSinceStartup) + AgainKnocks + 60f;
            }
            ReturnToMenu(null);
        }

        private void ReceiveAgain(ulong sender, FastBufferReader reader)
        {
            if (manager.IsServer || leaving) return;
            byte everyone = 1;
            try { reader.ReadValueSafe(out everyone); }
            catch (System.OverflowException) { }
            RememberComeBack(false);
            SayGoodbye();   // no seat is kept for this match any more (LocalSession.Rejoin.cs)
            if (everyone != 0 || askedBack || !MatchOver) ReturnToMenu(null);
            else roomOpenAgain = true;   // the results stay; BackToRoom, or the countdown (ResultsScreen), goes
        }

        private void RememberComeBack(bool host)
        {
            var self = lobby?.Find(LocalId);
            comeBack = new ComeBack
            {
                Address = RoomAddress,
                Port = RoomPort,
                ServerRoom = ServerRoom,
                Name = self?.Name ?? joinedName ?? "",
                Seat = self?.Seat ?? LobbyRules.NoSeat,
                Host = host,
            };
        }

        // GameMenu.HouseReady: back into the room after its match, if this session comes from one. True when it is on
        // its way: a client knocks (the connecting page), a host is in its room again (`host`).
        internal bool ComeBackNow(out bool host)
        {
            host = false;
            var back = comeBack;
            comeBack = null;
            if (back == null || !ready || roomMode || manager.IsListening || manager.ShutdownInProgress) return false;
            seatAgain = back.Seat;
            if (back.Host)
            {
                if (!HostRoom(back.Name, back.Port)) return false;
                host = true;
                TakeSeatAgain();
                return true;
            }
            knocks = AgainKnocks;
            if (back.ServerRoom > 0) JoinServerRoom(back.ServerRoom, back.Name);
            else JoinRoom(back.Address, back.Port, back.Name);
            return true;
        }

        // ReceiveRoom and SendRoom: the room has changed on this screen.
        private void RoomMoved()
        {
            TakeSeatAgain();
            WatchIfWatcher();
        }

        // Server, ApproveForRoom: `id` has just joined. The room's owner before the reload gets it back.
        private void OwnerBack(ulong id)
        {
            if (string.IsNullOrEmpty(ownerAgain)) return;
            if (Time.realtimeSinceStartup > ownerAgainUntil)
            {
                ownerAgain = null;
                return;
            }
            if (lobby.Find(id)?.Install != ownerAgain || !lobby.HandOwner(id)) return;
            ownerAgain = null;
        }

        // Come back: the old seat, if it is free.
        private void TakeSeatAgain()
        {
            if (seatAgain == LobbyRules.NoSeat || lobby == null || lobby.Started || !manager.IsListening) return;
            var self = lobby.Find(LocalId);
            if (self == null) return;
            int seat = seatAgain;
            seatAgain = LobbyRules.NoSeat;
            knocks = ConnectAttempts;
            if (!self.Seated && lobby.SeatedAt(seat) == null) Ask(LobbyRules.Ask.Seat, seat);
        }

        // A watcher's screen, once the match has begun: watch the explorers when the gate intro is over.
        private void WatchIfWatcher()
        {
            if (watchRun != null || leaving || lobby == null || !lobby.Started || !manager.IsClient) return;
            if (!Watcher) return;
            watchRun = StartCoroutine(WatchMatch());
        }

        private IEnumerator WatchMatch()
        {
            // The intro's clock runs out as the server brings the pawns; an explorer already here ends the wait too.
            while (!leaving && !MatchOver && !SpectatorView.Current && Intro != null && ServerNow < Intro.End &&
                   SpectatorView.Living().Count == 0)
                yield return null;
            if (leaving || MatchOver || SpectatorView.Current) yield break;
            var at = spawnPoints.Length > 0 ? spawnPoints[0].position : Vector3.zero;
            SpectatorView.Begin(this, WatcherCamera(), at, "spectator.watcher", true);
        }

        // A camera like the explorers' own (the pawn prefab's), with the house's ambience on it as theirs has.
        private Camera WatcherCamera()
        {
            var prefab = manager.NetworkConfig.PlayerPrefab;
            var template = prefab ? prefab.GetComponentInChildren<Camera>(true) : null;
            var holder = new GameObject("Watcher camera", typeof(Camera));
            var camera = holder.GetComponent<Camera>();
            if (template) camera.CopyFrom(template);
            camera.enabled = true;
            camera.targetTexture = null;
            camera.rect = new Rect(0, 0, 1, 1);
            camera.GetUniversalAdditionalCameraData().renderPostProcessing = true;
            holder.tag = "MainCamera";
            holder.AddComponent<AudioListener>();
            if (Foley != null) holder.AddComponent<HouseAmbience>().Begin(Foley);
            if (spawnPoints.Length > 0)
                holder.transform.SetPositionAndRotation(spawnPoints[0].position + Vector3.up * Config.EyeHeight, spawnPoints[0].rotation);
            return camera;
        }
    }
}
