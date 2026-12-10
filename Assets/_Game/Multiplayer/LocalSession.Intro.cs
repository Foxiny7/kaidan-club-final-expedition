using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HakoOnna.Rules;
using Unity.Collections;
using Unity.Netcode;

namespace HakoOnna.Multiplayer
{
    // The gate intro before a match from the menu (Docs/HakoOnna_UI_Proposal.md 4 and 10.8; the user, 2026-12-01:
    // control is handed over in the forecourt, the car's lamps go out with the gate, it is skipped only when everyone
    // asks, no lines). The server keeps its clock (IntroClock): when it starts, when it ends, who asked to skip. Every
    // screen plays it by itself from those times (GateIntro). Nobody has a pawn until it is over; then each explorer
    // appears where the intro left them, at the spawn point of their seat in the forecourt, and she in her container,
    // picked when the match began so that her intro can fly to it. The solo test and the quick launches have no intro.
    public sealed partial class LocalSession
    {
        // Named messages (not table keys).
        private const string IntroMessage = "Hako/Intro";
        private const string IntroSkipMessage = "Hako/IntroSkip";
        // The start goes out this long before the intro begins, so that every client has it in time.
        private const double IntroLead = .3;

        private IntroClock introClock;      // server
        private IEnumerator introRun;       // server
        private int introBox = -1;          // server: her container, for her intro
        private int hiderStart = -1;        // server: the same, until her pawn takes it
        private bool solo;

        // Every client: the intro as the server last told it; null when none runs.
        internal IntroState Intro { get; private set; }

        // The explorers' flashlights are on when their pawns appear: everyone switched theirs on in the intro.
        internal bool LampsOnAtStart { get; private set; }

        // The server's clock in seconds, the one the intro is timed on.
        internal double ServerNow => manager.ServerTime.Time;

        internal sealed class IntroState
        {
            internal double Start, End;
            internal int Votes, Needed;
            internal bool Skipped;
            internal bool Asked;          // this player asked to skip
            internal int HiderBox = -1;   // her own client only: where she starts
        }

        private void ListenToIntro()
        {
            var messages = manager.CustomMessagingManager;
            messages.RegisterNamedMessageHandler(IntroMessage, ReceiveIntro);
            messages.RegisterNamedMessageHandler(IntroSkipMessage, ReceiveIntroSkip);
        }

        private void ClearIntro()
        {
            if (introRun != null) StopCoroutine(introRun);
            introRun = null;
            introClock = null;
            Intro = null;
            introBox = hiderStart = -1;
            LampsOnAtStart = false;
            solo = false;
        }

        // Server, from BeginMatch: the clock starts, her container is picked, and everyone is told before the room says
        // the match has begun (the two messages arrive in the order they were sent). False when this match has none.
        private bool StartIntro()
        {
            if (!roomMode || solo || lobby == null || lobby.Members.Count == 0) return false;
            introClock = new IntroClock(ServerNow + IntroLead);
            LampsOnAtStart = true;
            bool ghost = lobby.Members.Any(m => m.IsGhost);
            introBox = hiderStart = ghost ? HiderStarts.Pick(Routes, Rules.CanHideIn, n => UnityEngine.Random.Range(0, n)) : -1;
            SendIntro();
            introRun = RunIntro();
            StartCoroutine(introRun);
            return true;
        }

        // Server: the pawns come when the clock runs out.
        private IEnumerator RunIntro()
        {
            while (introClock != null && !introClock.Over(ServerNow)) yield return null;
            introRun = null;
            if (introClock != null && manager.IsListening && !leaving) SpawnMatchPawns();
        }

        // Server: her starting container (HiderStarts: a random room upstairs). Picked when the match began if an intro
        // runs, so her intro could fly to it; otherwise now.
        internal int HiderStart()
        {
            int start = hiderStart >= 0 ? hiderStart : HiderStarts.Pick(Routes, Rules.CanHideIn, n => UnityEngine.Random.Range(0, n));
            hiderStart = -1;
            return start;
        }

        // Server: who watches the intro, everyone still in the room (once it has started they all have seats).
        // Not those whose connection is lost (their seat is held, LocalSession.Rejoin.cs): they cannot ask.
        // Those whose say counts: everyone connected but the watch seats (the user, 2026-12-05: “观战的玩家不能包含在是否
        // 跳过动画的选项里面”).
        private HashSet<ulong> Present() => new HashSet<ulong>(lobby.Members.Where(m => !m.Away && !m.IsWatcher).Select(m => m.Id));

        // Server: where the intro stands, to every client (where she starts to her alone) and to this PC's own player.
        private void SendIntro()
        {
            if (introClock == null || lobby == null || !manager.IsServer || !manager.IsListening) return;
            var present = Present();
            int votes = present.Count(introClock.Voted);
            var ghost = lobby.Members.FirstOrDefault(m => m.IsGhost);
            foreach (var client in manager.ConnectedClientsIds)
            {
                int box = ghost != null && MatchOf(client) == ghost.Id ? introBox : -1;
                if (client == manager.LocalClientId)
                {
                    ShowIntro(introClock.Start, introClock.End, votes, present.Count, introClock.Skipped, box);
                    continue;
                }
                using (var writer = new FastBufferWriter(48, Allocator.Temp))
                {
                    writer.WriteValueSafe(introClock.Start);
                    writer.WriteValueSafe(introClock.End);
                    writer.WriteValueSafe((byte)Math.Min(votes, 255));
                    writer.WriteValueSafe((byte)Math.Min(present.Count, 255));
                    writer.WriteValueSafe(introClock.Skipped);
                    writer.WriteValueSafe(box);
                    manager.CustomMessagingManager.SendNamedMessage(IntroMessage, client, writer);
                }
            }
        }

        private void ReceiveIntro(ulong sender, FastBufferReader reader)
        {
            if (manager.IsServer) return;
            try
            {
                reader.ReadValueSafe(out double start);
                reader.ReadValueSafe(out double end);
                reader.ReadValueSafe(out byte votes);
                reader.ReadValueSafe(out byte needed);
                reader.ReadValueSafe(out bool skipped);
                reader.ReadValueSafe(out int box);
                ShowIntro(start, end, votes, needed, skipped, box);
            }
            catch (OverflowException) { }
        }

        private void ShowIntro(double start, double end, int votes, int needed, bool skipped, int box)
        {
            Intro ??= new IntroState();
            Intro.Start = start;
            Intro.End = end;
            Intro.Votes = votes;
            Intro.Needed = needed;
            Intro.Skipped = skipped;
            if (box >= 0) Intro.HiderBox = box;
        }

        // The skip key during the intro (GateIntro): this player asks once.
        internal void AskSkipIntro()
        {
            if (Intro == null || Intro.Asked || !manager.IsListening || Watcher) return;
            Intro.Asked = true;
            if (manager.IsServer)
            {
                VoteSkip(manager.LocalClientId);
                return;
            }
            using (var writer = new FastBufferWriter(4, Allocator.Temp))
            {
                writer.WriteValueSafe((byte)1);
                manager.CustomMessagingManager.SendNamedMessage(IntroSkipMessage, NetworkManager.ServerClientId, writer);
            }
        }

        private void ReceiveIntroSkip(ulong sender, FastBufferReader reader)
        {
            if (manager.IsServer) VoteSkip(MatchOf(sender));
        }

        private void VoteSkip(ulong player)
        {
            if (lobby?.Find(player)?.IsWatcher ?? false) return;   // a watch seat has no say (Present)
            if (introClock != null && lobby != null && introClock.Ask(player, Present(), ServerNow)) SendIntro();
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // Development (GameMenu.Intro.cs, the intro shots): made-up players in the host's own room ask too.
        internal void SkipIntroFor(ulong player) => VoteSkip(player);
#endif

        // Server: someone left the room during the intro. Their vote goes, and the rest may all have asked now.
        private void IntroLeft(ulong player)
        {
            if (introClock == null || lobby == null || introClock.Over(ServerNow)) return;
            introClock.Leave(player, Present(), ServerNow);
            SendIntro();
        }
    }
}
