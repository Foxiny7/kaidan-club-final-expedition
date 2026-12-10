using System;
using HakoOnna.Rules;
using NUnit.Framework;

namespace HakoOnna.Tests
{
    // The guide markers (GuideMarks.cs; the user, 2026-12-04): what in the bag marks what, and which candidate is the
    // nearest.
    public sealed class GuideMarksTests
    {
        [Test]
        public void MatchesAndTheThreeKeysEachMarkTheirOwnKindOfThing()
        {
            Assert.AreEqual(GuideMarks.Target.Lamp, GuideMarks.Marks(ItemKind.Matches));
            Assert.AreEqual(GuideMarks.Target.Padlock, GuideMarks.Marks(ItemKind.BoxKey));
            Assert.AreEqual(GuideMarks.Target.RoomDoor, GuideMarks.Marks(ItemKind.RoomKey));
            Assert.AreEqual(GuideMarks.Target.GardenDoor, GuideMarks.Marks(ItemKind.GardenKey));
        }

        [Test]
        public void TheGateKeyAndEverythingElseMarkNothing()
        {
            int marking = 0;
            foreach (ItemKind kind in Enum.GetValues(typeof(ItemKind)))
                if (GuideMarks.Marks(kind).HasValue) marking++;
            Assert.AreEqual(GuideMarks.Targets, marking);
            Assert.IsFalse(GuideMarks.Marks(ItemKind.GateKey).HasValue, "the gate is a task point already");
            Assert.IsFalse(GuideMarks.Marks(ItemKind.CarKey).HasValue);
        }

        [Test]
        public void EveryMarkerNamesTheThingThatHasToBeCarried()
        {
            for (int i = 0; i < GuideMarks.Targets; i++)
            {
                var target = (GuideMarks.Target)i;
                Assert.AreEqual(target, GuideMarks.Marks(GuideMarks.Carried(target)), target.ToString());
            }
        }

        [Test]
        public void TheShortestWayOnFootIsTheNearest()
        {
            Assert.AreEqual(1, GuideMarks.Nearest(new[] { 12f, 4.5f, 30f }, new[] { false, false, false }, 3));
        }

        [Test]
        public void OfTwoWaysTheSameLengthTheEarlierCandidateStays()
        {
            Assert.AreEqual(0, GuideMarks.Nearest(new[] { 6f, 6f }, new[] { false, false }, 2));
        }

        [Test]
        public void AClearWayComesBeforeAShorterOneThroughALockedDoor()
        {
            Assert.AreEqual(2, GuideMarks.Nearest(new[] { 3f, 5f, 25f }, new[] { true, true, false }, 3));
        }

        [Test]
        public void WithOnlyWaysThroughLockedDoorsTheShortestOfThem()
        {
            Assert.AreEqual(1, GuideMarks.Nearest(new[] { 9f, 5f }, new[] { true, true }, 2));
        }

        [Test]
        public void ACandidateWithoutAWayIsPassedOver()
        {
            Assert.AreEqual(1, GuideMarks.Nearest(new[] { -1f, 40f, -1f }, new[] { false, true, false }, 3));
        }

        [Test]
        public void WithNoWayToAnyTheCallerFallsBackOnTheStraightLine()
        {
            Assert.AreEqual(-1, GuideMarks.Nearest(new[] { -1f, -1f }, new[] { false, false }, 2));
            Assert.AreEqual(-1, GuideMarks.Nearest(new float[0], new bool[0], 0));
        }

        [Test]
        public void OnlyTheFirstCountCandidatesAreLookedAt()
        {
            Assert.AreEqual(0, GuideMarks.Nearest(new[] { 8f, 2f }, new[] { false, false }, 1));
        }
    }
}
