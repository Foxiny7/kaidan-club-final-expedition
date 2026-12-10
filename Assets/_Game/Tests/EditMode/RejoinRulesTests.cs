using System.Collections.Generic;
using System.Linq;
using HakoOnna.Rules;
using NUnit.Framework;

namespace HakoOnna.Tests
{
    // Coming back into a match after a lost connection (the user, 2026-12-04: “掉线中途重连加入”): the room holds the
    // seat for the install that sat there (LobbyRules), players keep their number whatever connection they are on
    // (MatchIds), and the match's rules go on with the one who is away (MatchRules.Rejoin.cs).
    public sealed class RejoinRulesTests
    {
        private const ulong Ann = 1, Ben = 2, Cid = 3, Dee = 4, Eve = 9;
        private const string AnnPc = "a1a1a1a1-0000-4000-8000-000000000001", BenPc = "b2b2b2b2000040008000000000000002",
            CidPc = "c3c3c3c3000040008000000000000003", DeePc = "d4d4d4d4000040008000000000000004";

        // Her and three explorers, everyone seated and ready, the match started by Ann (the owner).
        private static LobbyRules StartedRoom()
        {
            var room = new LobbyRules(LobbyRules.DefaultMinExplorers, true);
            Assert.IsTrue(room.Join(Ann, "Ann", AnnPc));
            Assert.IsTrue(room.Join(Ben, "Ben", BenPc));
            Assert.IsTrue(room.Join(Cid, "Cid", CidPc));
            Assert.IsTrue(room.Join(Dee, "Dee", DeePc));
            Assert.IsTrue(room.TakeSeat(Ann, LobbyRules.GhostSeat));
            Assert.IsTrue(room.TakeSeat(Ben, 0));
            Assert.IsTrue(room.TakeSeat(Cid, 1));
            Assert.IsTrue(room.TakeSeat(Dee, 2));
            foreach (ulong id in new[] { Ben, Cid, Dee }) Assert.IsTrue(room.SetReady(id, true));
            Assert.IsTrue(room.Start(Ann));
            return room;
        }

        // ---------------------------------------------------------------- the join request

        [Test]
        public void TheJoinRequestCarriesTheInstallAndTheKnockToComeBack()
        {
            var payload = LobbyRules.JoinPayload("0.1.0", "由香", AnnPc, true);
            Assert.IsTrue(LobbyRules.TryReadJoin(payload, out var version, out var name, out var install, out bool rejoin));
            Assert.AreEqual(("0.1.0", "由香", AnnPc), (version, name, install));
            Assert.IsTrue(rejoin);
            Assert.IsTrue(LobbyRules.TryReadJoin(LobbyRules.JoinPayload("0.1.0", "Ben", BenPc, false), out _, out _, out install, out rejoin));
            Assert.AreEqual(BenPc, install);
            Assert.IsFalse(rejoin);
            // The version is still read by the old reader: the check on it stays as it was.
            Assert.IsTrue(LobbyRules.TryReadJoin(payload, out version, out name));
            Assert.AreEqual(("0.1.0", "由香"), (version, name));
        }

        [Test]
        public void ARequestWithoutAnInstallIsANewPlayerWithoutOne()
        {
            // A payload from before the id: the build and the name, nothing after them.
            Assert.IsTrue(LobbyRules.TryReadJoin(LobbyRules.JoinPayload("0.1.0", "Ann"), out _, out var name, out var install, out bool rejoin));
            Assert.AreEqual("Ann", name);
            Assert.AreEqual("", install);
            Assert.IsFalse(rejoin);
            // An id that is not one (too long, or with anything but letters, digits and dashes) is no id.
            Assert.AreEqual("", LobbyRules.CleanInstall(new string('a', LobbyRules.MaxInstallLength + 1)));
            Assert.AreEqual("", LobbyRules.CleanInstall("a b"));
            Assert.AreEqual("", LobbyRules.CleanInstall("a\nb"));
            Assert.AreEqual(AnnPc, LobbyRules.CleanInstall(AnnPc));
            Assert.IsTrue(LobbyRules.TryReadJoin(LobbyRules.JoinPayload("0.1.0", "Ann", "not an id!", false), out _, out _, out install, out _));
            Assert.AreEqual("", install);
        }

        // ---------------------------------------------------------------- the room

        [Test]
        public void TheSecondPlayerFromTheSameInstallJoinsWithoutOne()
        {
            var room = new LobbyRules(0, false);
            Assert.IsTrue(room.Join(Ann, "Ann", AnnPc));
            Assert.IsTrue(room.Join(Ben, "Ann's copy", AnnPc));
            Assert.AreEqual(AnnPc, room.Find(Ann).Install);
            Assert.AreEqual("", room.Find(Ben).Install, "its seat cannot be held, and it cannot take Ann's");
            Assert.IsTrue(ReferenceEquals(room.Find(Ann), room.FindInstall(AnnPc)));
            Assert.IsNull(room.FindInstall(""));
        }

        [Test]
        public void NothingIsHeldBeforeTheMatchOrWithoutASeatOrAnInstall()
        {
            var room = new LobbyRules(0, false);
            room.Join(Ann, "Ann", AnnPc);
            room.Join(Ben, "Ben");   // an older build: no id
            room.Join(Cid, "Cid", CidPc);
            room.TakeSeat(Ann, 0);
            room.TakeSeat(Ben, 1);
            Assert.IsFalse(room.Hold(Ann, 100), "no match yet: leaving the lobby is leaving");
            room.StandUp(Cid);
            // Cid stands, so the room cannot start with him in it; he leaves and the other two start.
            room.Leave(Cid);
            room.SetReady(Ben, true);
            Assert.IsTrue(room.Start(Ann));
            Assert.IsFalse(room.Hold(Ben, 100), "no install id: nobody could prove they are Ben");
            Assert.IsFalse(room.Hold(Eve, 100), "not in the room");
            Assert.IsTrue(room.Hold(Ann, 100));
            Assert.IsTrue(room.AnyAway);
        }

        [Test]
        public void AStartedRoomTakesOnlyTheInstallWhoseSeatIsHeld()
        {
            var room = StartedRoom();
            Assert.AreEqual(LobbyRules.JoinCheck.Started, room.CanJoin(), "nobody new comes in");
            Assert.AreEqual(LobbyRules.JoinCheck.Gone, room.CanRejoin(BenPc, 10), "Ben is still connected: nothing is held");
            Assert.IsTrue(room.Hold(Ben, 190));
            Assert.IsTrue(room.Find(Ben).Away);
            Assert.AreEqual(4, room.Members.Count, "the seat stays in the room");
            Assert.AreEqual(Ben, room.SeatedAt(0).Id);

            Assert.AreEqual(LobbyRules.JoinCheck.Gone, room.CanRejoin(CidPc, 20), "another player's install");
            Assert.AreEqual(LobbyRules.JoinCheck.Gone, room.CanRejoin("e5e5e5e5", 20), "a stranger");
            Assert.AreEqual(LobbyRules.JoinCheck.Gone, room.CanRejoin("", 20), "no id");
            Assert.IsNull(room.Rejoin(CidPc, 20));
            Assert.IsFalse(room.Join(Eve, "Eve", "e5e5e5e5"), "still started for everyone else");

            Assert.AreEqual(LobbyRules.JoinCheck.Ok, room.CanRejoin(BenPc, 20));
            var back = room.Rejoin(BenPc, 20);
            Assert.IsNotNull(back);
            Assert.AreEqual(Ben, back.Id, "the number they always had, whatever connection they are on now");
            Assert.AreEqual(0, back.Seat);
            Assert.IsFalse(back.Away);
            Assert.IsFalse(room.AnyAway);
            Assert.IsNull(room.Rejoin(BenPc, 21), "once: the seat is taken again");
        }

        [Test]
        public void TheHoldRunsOutAndTheSeatIsFree()
        {
            var room = StartedRoom();
            Assert.IsTrue(room.Hold(Ben, 190));
            Assert.IsTrue(room.Hold(Ann, 200), "her seat is held the same way");
            Assert.IsEmpty(room.Expired(189.9));
            Assert.AreEqual(LobbyRules.JoinCheck.Ok, room.CanRejoin(BenPc, 189.9));
            CollectionAssert.AreEqual(new[] { Ben }, room.Expired(190).Select(member => member.Id).ToArray());
            Assert.AreEqual(LobbyRules.JoinCheck.Gone, room.CanRejoin(BenPc, 190), "too late, even before the server has cleared up");
            Assert.IsNull(room.Rejoin(BenPc, 190));
            // The server clears up after each and lets it go.
            foreach (var member in room.Expired(190)) Assert.IsTrue(room.Leave(member.Id));
            Assert.AreEqual(3, room.Members.Count);
            Assert.IsNull(room.SeatedAt(0));
            Assert.AreEqual(LobbyRules.JoinCheck.Gone, room.CanRejoin(BenPc, 191));
            Assert.AreEqual(LobbyRules.JoinCheck.Ok, room.CanRejoin(AnnPc, 191), "hers has ten seconds left");
            CollectionAssert.AreEqual(new[] { Ann }, room.Expired(200).Select(member => member.Id).ToArray());
        }

        [Test]
        public void WhoIsAwayAndTheInstallsNeverLeaveTheServer()
        {
            var room = StartedRoom();
            var before = room.Write();
            Assert.IsTrue(room.Hold(Ben, 190));
            CollectionAssert.AreEqual(before, room.Write(), "the clients' copy of the room is what it was");
            var copy = LobbyRules.Read(room.Write());
            Assert.AreEqual("", copy.Find(Ben).Install);
            Assert.IsFalse(copy.Find(Ben).Away);
            Assert.AreEqual(4, copy.Members.Count);
        }

        // ---------------------------------------------------------------- who is who

        [Test]
        public void AConnectionStandsForItselfUntilAPlayerComesBackOnIt()
        {
            var ids = new MatchIds();
            Assert.AreEqual(Ben, ids.MatchOf(Ben));
            Assert.AreEqual(Ben, ids.ClientOf(Ben));
            Assert.AreEqual(0, ids.Count);

            // Ben's connection 2 is lost; he comes back on connection 7.
            ids.Bind(7, Ben);
            Assert.AreEqual(Ben, ids.MatchOf(7));
            Assert.AreEqual(7UL, ids.ClientOf(Ben));
            Assert.AreEqual(Cid, ids.MatchOf(Cid), "the others are untouched");
            Assert.AreEqual(Cid, ids.ClientOf(Cid));

            // Lost again and back on 8: 7 stands for nobody any more.
            Assert.IsTrue(ids.Forget(7));
            Assert.AreEqual(Ben, ids.ClientOf(Ben), "nobody is on Ben's seat: its own number, a connection that is gone");
            ids.Bind(8, Ben);
            Assert.AreEqual(8UL, ids.ClientOf(Ben));
            Assert.AreEqual(7UL, ids.MatchOf(7));
            Assert.AreEqual(1, ids.Count);

            // Back on 9 while 8 was never noticed gone: 8 no longer stands for Ben.
            ids.Bind(9, Ben);
            Assert.AreEqual(9UL, ids.ClientOf(Ben));
            Assert.AreEqual(8UL, ids.MatchOf(8));
            Assert.AreEqual(1, ids.Count);
            Assert.IsFalse(ids.Forget(Cid), "nothing was kept for a connection that stands for itself");
            ids.Clear();
            Assert.AreEqual(9UL, ids.MatchOf(9));
        }

        // ---------------------------------------------------------------- the match goes on

        private const int Ghost = 1, Explorer = 2, Other = 3, Box = 10, Spare = 20;

        private MatchRules rules;
        private MatchRules.Player explorer;
        private List<MatchRules.DeathDrop> drops;
        private double now;

        [SetUp]
        public void SetUp()
        {
            rules = new MatchRules(new RulesSettings(2, 3, 1.5), ItemKind.Gasoline);
            rules.AddContainer(Box);
            rules.AddContainer(Spare);
            explorer = rules.AddExplorer(Explorer);
            rules.AddExplorer(Other);
            rules.PlaceHakoOnna(Ghost, Box);
            drops = new List<MatchRules.DeathDrop>();
            rules.Died = drops.Add;
            now = 1000;
            rules.AdvanceTo(now);
        }

        private void Wait(double seconds) => rules.AdvanceTo(now += seconds);

        private void Out()
        {
            rules.GainEnergy(100);
            Assert.IsTrue(rules.StartHunt(Ghost));
            Wait(rules.Hunt.EmergeSeconds);
            Assert.AreEqual(HuntPhase.Hunting, rules.Phase);
        }

        // Away is the room's business: for the match's rules the explorer is still in the house. She catches them
        // like anyone, and with no key pressed the hold runs to its end.
        [Test]
        public void AnExplorerWhoIsAwayIsAliveAndCanBeCaught()
        {
            Assert.AreEqual(Fate.Alive, rules.FateOf(Explorer));
            Assert.AreEqual(2, rules.Living);
            Assert.AreEqual(Ending.None, rules.Ending);
            Out();
            Assert.IsTrue(rules.Grab(Ghost, Explorer));
            Assert.IsTrue(rules.IsHeld(Explorer));
            Wait(rules.Hunt.ExecuteSeconds);
            Assert.AreEqual(Fate.Taken, rules.FateOf(Explorer));
            Assert.AreEqual(1, rules.Living);
        }

        [Test]
        public void WhileOnlyTheOneAwayIsLeftTheMatchIsNotOver()
        {
            rules.RemoveExplorer(Other);   // left for good (no seat held)
            Assert.AreEqual(Fate.Left, rules.FateOf(Other));
            Assert.AreEqual(1, rules.Living, "the one who is away still counts");
            Assert.AreEqual(Ending.None, rules.Ending);
            Assert.IsTrue(rules.AbandonExplorer(Explorer));
            Assert.AreEqual(0, rules.Living);
            Assert.AreNotEqual(Ending.None, rules.Ending, "with them gone too, it is");
        }

        [Test]
        public void TheHoldRunningOutLeavesTheBagBehindAndTheKeysOnKeySpots()
        {
            var respotted = new List<ItemKind>();
            rules.KeySpot = key => { respotted.Add(key); return true; };
            explorer.Receive(ItemKind.Remains, 1);
            explorer.Receive(ItemKind.BoxKey, 1);
            explorer.Receive(ItemKind.GateKey, 1);
            explorer.Receive(ItemKind.RoomKey, 1);

            Assert.IsTrue(rules.AbandonExplorer(Explorer));
            Assert.AreEqual(Fate.Left, rules.FateOf(Explorer), "gone like anyone whose connection went, not taken by her");
            Assert.AreEqual(1, drops.Count, "the game is told once, as at a death");
            var drop = drops[0];
            Assert.IsTrue(ReferenceEquals(drop, rules.LastDeath));
            Assert.AreEqual(Explorer, drop.PlayerId);
            Assert.AreEqual(-1, drop.ContainerId, "onto the floor where they stood");
            CollectionAssert.AreEquivalent(new[] { ItemKind.BoxKey, ItemKind.RoomKey }, drop.Keys);
            CollectionAssert.AreEquivalent(new[] { ItemKind.BoxKey, ItemKind.RoomKey }, respotted);
            // Everything else, the flashlight every explorer starts with included, in the bag's order.
            CollectionAssert.AreEqual(new[] { ItemKind.Flashlight, ItemKind.Remains, ItemKind.GateKey }, drop.Floor,
                "what a route needs is not lost with them");
            Assert.IsEmpty(drop.Stored);
            Assert.IsEmpty(drop.Lost);
            Assert.IsTrue(explorer.Inventory.All(item => !item.HasValue));
            Assert.AreEqual(0, rules.Executions, "no execution is counted");

            Assert.IsFalse(rules.AbandonExplorer(Explorer), "only once");
            Assert.IsFalse(rules.AbandonExplorer(Ghost), "never her");
            Assert.AreEqual(1, drops.Count);
            Assert.AreEqual(Fate.Alive, rules.FateOf(Other));
        }

        [Test]
        public void TheHoldRunningOutFreesHerHandsAndTheContainer()
        {
            Assert.IsTrue(rules.BeginSearch(Other, Spare));
            Assert.IsTrue(rules.AbandonExplorer(Other));
            Assert.IsTrue(rules.CanHideIn(Spare), "the container they were at is nobody's again");

            Out();
            Assert.IsTrue(rules.Grab(Ghost, Explorer));
            Assert.IsTrue(rules.AbandonExplorer(Explorer));
            Assert.AreEqual(-1, rules.Held);
            Assert.AreEqual(HuntPhase.Hunting, rules.Phase, "she holds nobody and hunts on");
            Assert.AreEqual(Fate.Left, rules.FateOf(Explorer));
        }

        [Test]
        public void WithHerPlayerAwayNothingFeedsHer()
        {
            rules.GainEnergy(10);
            double had = rules.Energy;
            rules.GhostAway = true;
            rules.GainEnergy(50);
            Assert.AreEqual(had, rules.Energy, 1e-9, "she keeps what she had and gains nothing");
            Assert.IsFalse(rules.Recall(Spare), "hidden already: there is nothing to end");
            Assert.AreEqual(Box, rules.HakoOnnaContainer);
            rules.GhostAway = false;
            rules.GainEnergy(5);
            Assert.Greater(rules.Energy, had);
        }

        [Test]
        public void HerPlayerLostInAHuntFreesTheOneSheHoldsAndPutsHerBack()
        {
            Out();
            Assert.IsTrue(rules.Grab(Ghost, Explorer));
            Assert.AreEqual(HuntPhase.Holding, rules.Phase);
            double energy = rules.Energy;

            Assert.IsTrue(rules.Recall(Spare));
            Assert.AreEqual(-1, rules.Held);
            Assert.IsFalse(rules.IsHeld(Explorer));
            Assert.AreEqual(Fate.Alive, rules.FateOf(Explorer));
            Assert.AreEqual(HuntPhase.Hidden, rules.Phase);
            Assert.AreEqual(Spare, rules.HakoOnnaContainer);
            Assert.AreEqual(energy, rules.Energy, 1e-9, "her energy waits for her");
            Assert.Greater(rules.CooldownLeft, 0, "the usual cooldown, as after any hunt");
            Assert.AreEqual(0, rules.Executions);
        }

        [Test]
        public void SheIsNotPutBackIntoAContainerSomeoneHandlesUnlessItIsForced()
        {
            Out();
            Assert.IsTrue(rules.BeginSearch(Other, Spare));
            Assert.IsFalse(rules.Recall(Spare));
            Assert.AreEqual(HuntPhase.Hunting, rules.Phase);
            Assert.IsFalse(rules.Recall(999), "no such container");
            Assert.IsTrue(rules.Recall(Spare, true), "the last resort, as at the end of any hunt: whoever is at it is pushed off");
            Assert.AreEqual(Spare, rules.HakoOnnaContainer);
            Assert.IsTrue(rules.BeginSearch(Explorer, Box), "and the one she came out of is an ordinary container again");
        }

        [Test]
        public void InTheFinalHuntThereIsNoWayBackButTheOneSheHoldsIsFreed()
        {
            foreach (var needed in new[] { ItemKind.Remains, ItemKind.Firewood, ItemKind.Gasoline, ItemKind.Matches })
            {
                Assert.GreaterOrEqual(explorer.Receive(needed, 1), 0);
                Assert.IsTrue(rules.FeedFire(Explorer), needed.ToString());
            }
            Assert.IsTrue(rules.FinalHunt);
            Wait(rules.Hunt.EmergeSeconds);
            Assert.IsTrue(rules.Grab(Ghost, Other));
            Assert.IsFalse(rules.Recall(Spare, true));
            Assert.AreEqual(-1, rules.Held, "freed all the same");
            Assert.AreEqual(HuntPhase.Hunting, rules.Phase, "she stays out where she stood");
            Assert.IsNull(rules.HakoOnnaContainer);
        }
    }
}
