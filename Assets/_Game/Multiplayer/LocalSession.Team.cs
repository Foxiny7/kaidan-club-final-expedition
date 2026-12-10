using System;
using System.Collections.Generic;
using HakoOnna.Rules;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Rework 7.11, “右边的队友栏”: what each explorer's screen knows of the others (drawn by NetworkPlayer.Teammates.cs).
    // The server keeps who is who (the roster of LocalSession.Ending.cs), where each of the dead lies, and, for each
    // explorer, which of the dead they have found: seen with their own eyes (their screen says so, TeamWatch) or heard of
    // from someone who knew, by meeting them (the user: “一个人看到就他的卡变，但是如果其他人遇到这个变了卡的人，就一起跟着变”).
    // Until 2026-12-04 each screen was told only what its explorer knew: a teammate dead and not found was still
    // alive there. Since then (the user, after the first playtest: everyone is told the moment someone is caught,
    // HuntView.Caught.cs) a teammate taken or executed shows as dead on every screen at once. Who has found whom is
    // still kept as before (TeamWatch reports it, meeting passes it on): it no longer decides the portrait.
    // Out of the gate, or gone from the game, shows to everyone at once 【建议】. Where the bodies lie goes to every
    // screen: the blood seeping from under a box is there for anyone to see (TeamWatch draws it).
    public sealed partial class LocalSession
    {
        private const string TeamMessage = "Hako/Team", SawMessage = "Hako/TeamSaw";
        private const float TeamTick = .2f;

        // 【建议】 “Meeting” is two living explorers within voice range of each other (the range a card lights in), and
        // it passes on from one to the next; the radio does not count. “Seeing” is TeamWatch's.
        internal float MeetRange => Config.voiceRange;

        // Away (2026-12-04, at the end: the values travel): the connection is lost and the seat is held for them
        // (LocalSession.Rejoin.cs); they are still alive in the house.
        internal enum MateState : byte { Alive, Dead, Escaped, Left, Away }

        internal sealed class Mate
        {
            public ulong Client;
            public int Seat;           // ExplorerVisual.Names
            public string Name = "";   // the player's own name ("" in the quick launches)
            public MateState State;    // as this screen knows it
            public bool HasBody;       // taken: where they lie, known to every screen
            public int Box = -1;       // dragged into this container (the blood under it); -1: on the floor at At
            public Vector3 At;
            public float DiedAt;       // Time.unscaledTime on this screen when it happened (the blood seeps out after)
            public float AwayUntil;    // Away: Time.unscaledTime on this screen when the hold on their seat runs out
            public int Health = -1;    // the living's health (MatchRules.Health.cs); -1: not told (her screen never is)
        }

        // Every screen: the other explorers as this one knows them, by seat.
        private readonly List<Mate> mates = new List<Mate>();
        internal IReadOnlyList<Mate> Mates => mates;

        // Every screen: the name a player typed for the room ("" when none: the solo test, the quick launches, or not
        // known here). The other explorers' come with the teammate column's rows, from the first of them at the
        // match's start; the server has everyone's in its roster.
        internal string PlayerName(ulong client)
        {
            foreach (var mate in mates)
                if (mate.Client == client) return mate.Name ?? "";
            return manager && manager.IsServer && roster.TryGetValue(client, out var who) ? who.name ?? "" : "";
        }

        // An explorer as the match names them on screen: the character and, in brackets, the player (the user,
        // 2026-12-04: “游戏内带上游戏ID”). The format is UiText.Explorer's.
        internal string ExplorerName(ulong client, int character) => UiText.Explorer(character, PlayerName(client));

        // Server.
        private readonly Dictionary<ulong, (int box, Vector3 at, float when)> bodies = new Dictionary<ulong, (int, Vector3, float)>();
        private readonly Dictionary<ulong, HashSet<ulong>> found = new Dictionary<ulong, HashSet<ulong>>();
        private readonly Dictionary<ulong, (Vector3 at, int box)> lastSeen = new Dictionary<ulong, (Vector3, int)>();
        private readonly Dictionary<ulong, int> teamSent = new Dictionary<ulong, int>();
        private readonly List<ulong> living = new List<ulong>();
        private float teamClock;

        private TeamWatch teamWatch;

        // StartSession and the rooms, once the network runs (from ListenToVoice).
        private void ListenToTeam()
        {
            if (!teamWatch) teamWatch = gameObject.AddComponent<TeamWatch>();
            teamWatch.Begin(this, manager);
            var messages = manager.CustomMessagingManager;
            messages.RegisterNamedMessageHandler(TeamMessage, ReceiveTeam);
            messages.RegisterNamedMessageHandler(SawMessage, ReceiveSaw);
        }

        // Every screen, when the network is gone: nobody to show.
        internal void ClearMates()
        {
            mates.Clear();
            bodies.Clear();
            found.Clear();
            lastSeen.Clear();
            teamSent.Clear();
        }

        private HashSet<ulong> FoundBy(ulong viewer)
        {
            if (!found.TryGetValue(viewer, out var set)) found[viewer] = set = new HashSet<ulong>();
            return set;
        }

        private bool LivingExplorer(ulong client, out NetworkPlayer pawn)
        {
            pawn = PawnOf((long)client);
            return Rules != null && Rules.FateOf(checked((int)client)) == Fate.Alive && pawn && !pawn.Taken;
        }

        // Server, TeamWatch's Update.
        internal void TickTeamServer(float seconds)
        {
            // A new match: the roster starts again (ResetEnding), and so does all this.
            if (Rules == null || roster.Count == 0)
            {
                if (bodies.Count + found.Count + lastSeen.Count + teamSent.Count > 0) ClearMates();
                return;
            }
            teamClock += seconds;
            if (teamClock < TeamTick) return;
            teamClock = 0f;

            // Where the living are (and the container each is at), and, for those just taken, where they lie: the
            // executed where they stood, the dragged-in in the container they were at, else hers.
            living.Clear();
            foreach (var pair in roster)
            {
                ulong client = pair.Key;
                int id = checked((int)client);
                if (LivingExplorer(client, out var pawn))
                {
                    living.Add(client);
                    lastSeen[client] = (pawn.transform.position, pawn.ServerSearchBox);
                }
                else if (Rules.FateOf(id) == Fate.Taken && !bodies.ContainsKey(client) && lastSeen.TryGetValue(client, out var last))
                {
                    // Executed, or dead of their wounds (MatchRules.Health.cs): where they stood.
                    bool executed = Rules.LastExecuted == id || Rules.DiedOfWounds(id);
                    int box = executed ? -1 : last.box >= 0 ? last.box : Rules.HakoOnnaContainer ?? -1;
                    bodies[client] = (box, last.at, Time.unscaledTime);
                }
            }

            // Meeting: those within range of each other know what any of them knows, passed along the chain.
            for (int a = 0; a < living.Count; a++)
            {
                var group = new List<ulong> { living[a] };
                var known = new HashSet<ulong>(FoundBy(living[a]));
                for (int i = 0; i < group.Count; i++)
                {
                    var from = PawnOf((long)group[i]);
                    for (int b = 0; b < living.Count; b++)
                    {
                        if (group.Contains(living[b])) continue;
                        var to = PawnOf((long)living[b]);
                        if (!from || !to || (from.Head - to.Head).sqrMagnitude > MeetRange * MeetRange) continue;
                        group.Add(living[b]);
                        known.UnionWith(FoundBy(living[b]));
                    }
                }
                foreach (ulong member in group) FoundBy(member).UnionWith(known);
            }

            foreach (ulong client in manager.ConnectedClientsIds) SendTeam(client);
        }

        // Server: one screen's view of the others, sent when it has changed.
        private void SendTeam(ulong viewer)
        {
            var rows = new List<Mate>();
            ulong self = MatchOf(viewer);   // the roster goes by the players' numbers in the match
            // Her screen is never told anyone's health (the user, 2026-12-09: 【建议】 she cannot see it).
            bool hers = hiderClient.HasValue && viewer == hiderClient.Value;
            foreach (var pair in roster)
            {
                if (pair.Key == self) continue;
                var fate = Rules.FateOf(checked((int)pair.Key));
                var row = new Mate
                {
                    Client = pair.Key,
                    Seat = pair.Value.seat,
                    Name = pair.Value.name ?? "",
                    // Taken or executed: dead on every screen at once (the user, 2026-12-04), found or not.
                    State = fate == Fate.Escaped ? MateState.Escaped : fate == Fate.Left ? MateState.Left :
                        fate == Fate.Taken ? MateState.Dead : MateState.Alive,
                };
                // Alive, the connection lost, the seat held: every screen is told, with the time that is left.
                if (row.State == MateState.Alive && SeatAway(pair.Key, out float awayLeft))
                {
                    row.State = MateState.Away;
                    row.AwayUntil = Time.unscaledTime + awayLeft;
                }
                if (!hers && (row.State == MateState.Alive || row.State == MateState.Away))
                    row.Health = Rules.Health(checked((int)pair.Key));
                if (bodies.TryGetValue(pair.Key, out var body))
                {
                    row.HasBody = true;
                    row.Box = body.box;
                    row.At = body.at;
                    row.DiedAt = body.when;   // ages, sent below
                }
                rows.Add(row);
            }
            rows.Sort((x, y) => x.Seat.CompareTo(y.Seat));

            int hash = 17;
            foreach (var row in rows)
                hash = ((hash * 31 + (int)row.Client) * 31 + row.Seat) * 31 + ((int)row.State << 2 | (row.HasBody ? 1 : 0)) + row.Box * 7 + (row.Health + 1) * 131;
            if (teamSent.TryGetValue(viewer, out int sent) && sent == hash) return;
            teamSent[viewer] = hash;

            if (viewer == manager.LocalClientId)
            {
                ApplyTeam(rows);
                return;
            }
            using (var writer = new FastBufferWriter(512, Allocator.Temp, 16384))
            {
                writer.WriteValueSafe(rows.Count);
                foreach (var row in rows)
                {
                    writer.WriteValueSafe(row.Client);
                    writer.WriteValueSafe(row.Seat);
                    writer.WriteValueSafe(row.Name);
                    writer.WriteValueSafe((byte)row.State);
                    writer.WriteValueSafe(row.HasBody);
                    writer.WriteValueSafe(row.Box);
                    writer.WriteValueSafe(row.At);
                    writer.WriteValueSafe(row.HasBody ? Time.unscaledTime - row.DiedAt : 0f);
                    writer.WriteValueSafe(row.State == MateState.Away ? row.AwayUntil - Time.unscaledTime : 0f);
                    writer.WriteValueSafe((short)row.Health);
                }
                manager.CustomMessagingManager.SendNamedMessage(TeamMessage, viewer, writer, NetworkDelivery.ReliableSequenced);
            }
        }

        private void ReceiveTeam(ulong sender, FastBufferReader reader)
        {
            if (manager.IsServer) return;
            try
            {
                reader.ReadValueSafe(out int count);
                var rows = new List<Mate>();
                for (int i = 0; i < Mathf.Clamp(count, 0, 16); i++)
                {
                    var row = new Mate();
                    reader.ReadValueSafe(out row.Client);
                    reader.ReadValueSafe(out row.Seat);
                    reader.ReadValueSafe(out row.Name);
                    reader.ReadValueSafe(out byte state);
                    reader.ReadValueSafe(out row.HasBody);
                    reader.ReadValueSafe(out row.Box);
                    reader.ReadValueSafe(out row.At);
                    reader.ReadValueSafe(out float age);
                    reader.ReadValueSafe(out float awayLeft);
                    reader.ReadValueSafe(out short health);
                    row.Health = health;
                    row.State = (MateState)state;
                    row.DiedAt = Time.unscaledTime - age;
                    row.AwayUntil = Time.unscaledTime + awayLeft;
                    rows.Add(row);
                }
                ApplyTeam(rows);
            }
            catch (OverflowException) { }
        }

        private void ApplyTeam(List<Mate> rows)
        {
            // A body keeps the time it was first heard of here (the blood's seeping is timed from it).
            foreach (var row in rows)
                foreach (var old in mates)
                    if (old.Client == row.Client && old.HasBody && row.HasBody) row.DiedAt = Mathf.Min(row.DiedAt, old.DiedAt);
            mates.Clear();
            mates.AddRange(rows);
        }

        // A living explorer's screen (TeamWatch): it has seen this one's body.
        internal void ReportSeen(ulong dead)
        {
            if (!manager || !manager.IsListening) return;
            if (manager.IsServer)
            {
                Saw(manager.LocalClientId, dead);
                return;
            }
            using (var writer = new FastBufferWriter(16, Allocator.Temp))
            {
                writer.WriteValueSafe(dead);
                manager.CustomMessagingManager.SendNamedMessage(SawMessage, NetworkManager.ServerClientId, writer, NetworkDelivery.ReliableSequenced);
            }
        }

        private void ReceiveSaw(ulong sender, FastBufferReader reader)
        {
            if (!manager.IsServer) return;
            try
            {
                reader.ReadValueSafe(out ulong dead);
                Saw(MatchOf(sender), dead);
            }
            catch (OverflowException) { }
        }

        // Server: believed when the viewer is alive and near enough to have seen it.
        private void Saw(ulong viewer, ulong dead)
        {
            if (Rules == null || !bodies.TryGetValue(dead, out var body) || !LivingExplorer(viewer, out var pawn)) return;
            var at = body.box >= 0 && body.box < Containers.Length ? Containers[body.box].transform.position : body.at;
            if ((pawn.transform.position - at).sqrMagnitude > (TeamWatch.SeeRange + 5f) * (TeamWatch.SeeRange + 5f)) return;
            if (FoundBy(viewer).Add(dead)) teamClock = TeamTick;   // told at the next update
        }

        // Every screen: where the blood from under a container lies — the middle of its near edge on the floor (under the
        // container), the way out of the container's front, and its size (across the front, out from it). A share of it
        // lies under the container, so that it seems to seep out from under it (the user: “箱子底下渗到地上就好了”).
        internal bool BloodSpot(int box, out Vector3 near, out Vector3 front, out Vector2 size)
        {
            near = front = default;
            size = default;
            if (box < 0 || box >= Containers.Length || !Containers[box]) return false;
            var visual = Containers[box];
            var collider = visual.GetComponentInChildren<Collider>();
            var shape = collider ? collider.bounds : new Bounds(visual.transform.position, Vector3.one * .6f);
            foreach (var part in visual.GetComponentsInChildren<Renderer>()) shape.Encapsulate(part.bounds);
            var stand = visual.transform.parent ? visual.transform.parent.Find("InteractPoint") : null;
            front = stand ? stand.position - shape.center : visual.transform.forward;
            front.y = 0f;
            front = front.sqrMagnitude > .0001f ? front.normalized : Vector3.forward;
            float reach = Mathf.Abs(shape.extents.x * front.x) + Mathf.Abs(shape.extents.z * front.z);
            float across = Mathf.Abs(shape.extents.x * front.z) + Mathf.Abs(shape.extents.z * front.x);
            size = new Vector2(Mathf.Clamp(across * 2f * .95f, .55f, 1.25f), .9f);
            // The floor just in front of it (under it the container's own collider would be hit).
            var centre = new Vector3(shape.center.x, shape.min.y, shape.center.z);
            var probe = centre + front * (reach + .12f);
            float floorY = Physics.Raycast(probe + Vector3.up * (shape.size.y + .3f), Vector3.down, out var floor, shape.size.y + 3f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? floor.point.y : shape.min.y;
            near = centre + front * (reach - size.y * BloodPool.UnderShare);
            near.y = floorY;
            return true;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // TeamShots: this screen's view, set by hand (the solo test has nobody else).
        internal void TestMates(List<Mate> rows) => ApplyTeam(rows);
        internal TeamWatch TestTeamWatch => teamWatch;
#endif
    }
}
