using System;
using System.Collections.Generic;
using System.Linq;
using HakoOnna.Rules;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // How a match ends (rules: MatchRules.Outcome.cs). The server watches the rules after everything that can end a
    // match (someone taken, someone out of the gate, someone gone, a team win declared) and, once they say it is over,
    // tells every screen how it ended and what became of each explorer. Each screen then plays that ending's picture
    // and shows the results by itself.
    public sealed partial class LocalSession
    {
        private const string EndingMessage = "Hako/Ending";

        // One explorer on the results page.
        internal struct ResultRow
        {
            public ulong Client;
            public int Seat;          // ExplorerVisual.Names
            public string Name;       // the player's name ("" in the quick launches)
            public Fate Fate;
            public Rating Rating;
            public bool PersonalRoute;
        }

        internal sealed class EndingInfo
        {
            public Ending Ending;
            public float Seconds;     // how long the match ran
            public int Box = -1;      // the container she was in when it ended (-1: nowhere)
            public int Finisher = -1; // the seat of whoever ended her (-1: nobody in particular)
            public bool HasFell;      // the kill route: she was beaten down in the open, there and facing that way
            public Vector3 Fell;
            public float FellYaw;
            public ResultRow[] Rows = Array.Empty<ResultRow>();
            // Her row (the user, 2026-12-05: “游戏结算新增一个郁子的评价”; MatchRules.GhostRating): only when a player
            // played her (not the solo test). Everyone sees it.
            public bool HasGhost;
            public ulong GhostClient;
            public string GhostName = "";
            public int GhostTaken, GhostCounted;
            public Rating GhostRating;
        }

        // Who plays whom this match; kept when a pawn or a connection goes.
        private readonly Dictionary<ulong, (int seat, string name)> roster = new Dictionary<ulong, (int seat, string name)>();
        private double matchStartedAt;

        // Set on every screen once the match is over.
        internal EndingInfo Ended { get; private set; }
        internal bool MatchOver => Ended != null;

        private void ResetEnding()
        {
            Ended = null;
            roster.Clear();
            matchStartedAt = 0;
        }

        private void ListenToEnding() =>
            manager.CustomMessagingManager.RegisterNamedMessageHandler(EndingMessage, ReceiveEnding);

        // Server: an explorer's pawn is in the house.
        internal void Enrol(ulong client, int seat)
        {
            string name = lobby?.Members.FirstOrDefault(member => member.Id == client)?.Name ?? "";
            roster[client] = (seat, name);
            if (matchStartedAt <= 0) matchStartedAt = ServerNow;
        }

        // Server: is it over? Called after anything that could have ended it.
        internal void CheckEnding(int finisherClient = -1)
        {
            if (!manager || !manager.IsServer || Rules == null || MatchOver || TestBox >= 0 || leaving) return;
            var ending = Rules.Ending;
            if (ending == Ending.None) return;
            var info = new EndingInfo
            {
                Ending = ending,
                Seconds = (float)Math.Max(0, ServerNow - matchStartedAt),
                Box = Rules.HakoOnnaContainer ?? -1,
                Finisher = finisherClient >= 0 && roster.TryGetValue((ulong)finisherClient, out var who) ? who.seat : -1,
                HasFell = Hunt && Hunt.Fell.HasValue,
                Fell = Hunt && Hunt.Fell.HasValue ? Hunt.Fell.Value : Vector3.zero,
                FellYaw = Hunt ? Hunt.FellYaw : 0f,
                Rows = roster.OrderBy(pair => pair.Value.seat).Select(pair => new ResultRow
                {
                    Client = pair.Key,
                    Seat = pair.Value.seat,
                    Name = pair.Value.name,
                    Fate = Rules.FateOf(checked((int)pair.Key)),
                    Rating = Rules.RatingOf(checked((int)pair.Key)),
                    PersonalRoute = Rules.PersonalRouteDone(checked((int)pair.Key)),
                }).ToArray(),
                HasGhost = hiderClient.HasValue,
                GhostClient = hiderClient ?? 0,
                GhostName = hiderClient.HasValue ? lobby?.Members.FirstOrDefault(member => member.Id == hiderClient.Value)?.Name ?? "" : "",
                GhostTaken = Rules.GhostTaken,
                GhostCounted = Rules.GhostCounted,
                GhostRating = Rules.GhostRating,
            };
            using (var writer = new FastBufferWriter(1024, Allocator.Temp))
            {
                writer.WriteValueSafe((byte)info.Ending);
                writer.WriteValueSafe(info.Seconds);
                writer.WriteValueSafe(info.Box);
                writer.WriteValueSafe(info.Finisher);
                writer.WriteValueSafe(info.HasFell);
                writer.WriteValueSafe(info.Fell);
                writer.WriteValueSafe(info.FellYaw);
                writer.WriteValueSafe(info.Rows.Length);
                foreach (var row in info.Rows)
                {
                    writer.WriteValueSafe(row.Client);
                    writer.WriteValueSafe(row.Seat);
                    writer.WriteValueSafe(row.Name);
                    writer.WriteValueSafe((byte)row.Fate);
                    writer.WriteValueSafe((byte)row.Rating);
                    writer.WriteValueSafe(row.PersonalRoute);
                }
                writer.WriteValueSafe(info.HasGhost);
                if (info.HasGhost)
                {
                    writer.WriteValueSafe(info.GhostClient);
                    writer.WriteValueSafe(info.GhostName);
                    writer.WriteValueSafe(info.GhostTaken);
                    writer.WriteValueSafe(info.GhostCounted);
                    writer.WriteValueSafe((byte)info.GhostRating);
                }
                foreach (ulong client in manager.ConnectedClientsIds)
                    if (client != manager.LocalClientId)
                        manager.CustomMessagingManager.SendNamedMessage(EndingMessage, client, writer);
            }
            ShowEnding(info);
        }

        private void ReceiveEnding(ulong sender, FastBufferReader reader)
        {
            if (manager.IsServer) return;
            try
            {
                var info = new EndingInfo();
                reader.ReadValueSafe(out byte ending);
                reader.ReadValueSafe(out info.Seconds);
                reader.ReadValueSafe(out info.Box);
                reader.ReadValueSafe(out info.Finisher);
                reader.ReadValueSafe(out info.HasFell);
                reader.ReadValueSafe(out info.Fell);
                reader.ReadValueSafe(out info.FellYaw);
                reader.ReadValueSafe(out int count);
                info.Ending = (Ending)ending;
                info.Rows = new ResultRow[Mathf.Clamp(count, 0, 16)];
                for (int i = 0; i < info.Rows.Length; i++)
                {
                    reader.ReadValueSafe(out info.Rows[i].Client);
                    reader.ReadValueSafe(out info.Rows[i].Seat);
                    reader.ReadValueSafe(out info.Rows[i].Name);
                    reader.ReadValueSafe(out byte fate);
                    reader.ReadValueSafe(out byte rating);
                    reader.ReadValueSafe(out info.Rows[i].PersonalRoute);
                    info.Rows[i].Fate = (Fate)fate;
                    info.Rows[i].Rating = (Rating)rating;
                }
                reader.ReadValueSafe(out info.HasGhost);
                if (info.HasGhost)
                {
                    reader.ReadValueSafe(out info.GhostClient);
                    reader.ReadValueSafe(out info.GhostName);
                    reader.ReadValueSafe(out info.GhostTaken);
                    reader.ReadValueSafe(out info.GhostCounted);
                    reader.ReadValueSafe(out byte ghostRating);
                    info.GhostRating = (Rating)ghostRating;
                }
                ShowEnding(info);
            }
            catch (OverflowException) { }
        }

        private void ShowEnding(EndingInfo info)
        {
            if (MatchOver) return;
            Ended = info;
            EndingBegan();   // the way back to the room (LocalSession.Again.cs)
            // Each screen plays the ending's picture and then shows the results (not on a server without a screen).
            EndingCinematic.Play(this, info);
        }
    }
}
