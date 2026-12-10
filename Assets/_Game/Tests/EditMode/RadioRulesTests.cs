using System;
using HakoOnna.Rules;
using NUnit.Framework;

namespace HakoOnna.Tests
{
    // The walkie-talkies (MatchRules.Radio.cs): rework 7.4 and its charge, 7.9.
    public sealed class RadioRulesTests
    {
        private const int Ghost = 1, Explorer = 2, Other = 3, Third = 4, Box = 0;

        private MatchRules rules;
        private MatchRules.Player explorer, other, third;

        [SetUp]
        public void SetUp()
        {
            rules = new MatchRules(new RulesSettings(2, 3, 1.5), ItemKind.Gasoline);
            rules.AddContainer(Box);
            explorer = rules.AddExplorer(Explorer);
            other = rules.AddExplorer(Other);
            third = rules.AddExplorer(Third);
            rules.PlaceHakoOnna(Ghost, Box);
            rules.AdvanceTo(0);
        }

        private static void Give(MatchRules.Player player, ItemKind kind) =>
            Assert.GreaterOrEqual(player.Receive(kind, 1), 0, kind.ToString());

        [Test]
        public void WithoutASecondRadioNothingGoesOut()
        {
            Give(explorer, ItemKind.Radio);
            Assert.IsEmpty(rules.TalkOnRadio(Explorer, 10));
            Assert.AreEqual(1, rules.RadioCharge(Explorer), 1e-9, "a call that reaches nobody spends nothing");
            Assert.IsEmpty(rules.TalkOnRadio(Other, 10), "no radio, no call");
        }

        [Test]
        public void TalkingSpendsTheChargeAndListeningDoesNot()
        {
            Give(explorer, ItemKind.Radio);
            Give(other, ItemKind.Radio);
            CollectionAssert.AreEqual(new[] { Other }, rules.TalkOnRadio(Explorer, 90));
            Assert.AreEqual(.5, rules.RadioCharge(Explorer), 1e-9, "three minutes of talking on a full battery");
            Assert.AreEqual(1, rules.RadioCharge(Other), 1e-9);
            Assert.AreEqual(1, rules.RadioCharge(Third), 1e-9, "each explorer's own");
        }

        [Test]
        public void AFlatRadioNeitherSendsNorReceives()
        {
            Give(explorer, ItemKind.Radio);
            Give(other, ItemKind.Radio);
            rules.TalkOnRadio(Explorer, 500);
            Assert.AreEqual(0, rules.RadioCharge(Explorer), 1e-9);
            Assert.IsEmpty(rules.TalkOnRadio(Explorer, 1), "flat: it cannot send");
            Assert.IsEmpty(rules.TalkOnRadio(Other, 1), "and nothing reaches it");
            Assert.AreEqual(1, rules.RadioCharge(Other), 1e-9);
        }

        [Test]
        public void ABatteryFillsTheRadio()
        {
            Give(explorer, ItemKind.Radio);
            Give(other, ItemKind.Radio);
            Assert.IsFalse(rules.SwapRadioBattery(Explorer), "full already");
            rules.TalkOnRadio(Explorer, 120);
            Assert.IsFalse(rules.SwapRadioBattery(Explorer), "no battery");
            Give(explorer, ItemKind.Batteries);
            Assert.IsTrue(rules.SwapRadioBattery(Explorer));
            Assert.AreEqual(1, rules.RadioCharge(Explorer), 1e-9);
            Assert.IsFalse(explorer.Has(ItemKind.Batteries), "the battery is used up");
            Assert.IsFalse(rules.SwapRadioBattery(Other), "a radio with charge left wants none");
        }

        [Test]
        public void EveryChargedRadioHearsTheCall()
        {
            Give(explorer, ItemKind.Radio);
            Give(other, ItemKind.Radio);
            Give(third, ItemKind.Radio);
            CollectionAssert.AreEqual(new[] { Explorer, Third }, rules.RadioListeners(Other));
        }

        [Test]
        public void NobodyCloseByGetsTheCall()
        {
            Give(explorer, ItemKind.Radio);
            Give(other, ItemKind.Radio);
            Give(third, ItemKind.Radio);
            CollectionAssert.AreEqual(new[] { Third }, rules.TalkOnRadio(Explorer, 18, id => id == Other), "the one close by is left out");
            Assert.AreEqual(.9, rules.RadioCharge(Explorer), 1e-9);
            Assert.IsEmpty(rules.TalkOnRadio(Explorer, 18, id => true), "everyone close by: nothing goes out");
            Assert.AreEqual(.9, rules.RadioCharge(Explorer), 1e-9, "and nothing is spent");
        }

        // The user, 2026-12-04: “对讲机固定俩台 优先给没自带道具的”. The seats are 大辅 0, 美穗 1, 健太 2, 由香 3,
        // 直树 4 (ExplorerVisual.Names); Miho brings her camera, Naoki his car key.
        [Test]
        public void TwoRadiosGoFirstToThoseWhoBringNothingOfTheirOwn()
        {
            Assert.AreEqual(ItemKind.Camera, MatchRules.CharacterItem(MatchRules.MihoSeat));
            Assert.AreEqual(ItemKind.CarKey, MatchRules.CharacterItem(MatchRules.NaokiSeat));
            Assert.AreEqual(1, MatchRules.MihoSeat);
            Assert.AreEqual(4, MatchRules.NaokiSeat);
            foreach (int seat in new[] { 0, 2, 3 }) Assert.IsNull(MatchRules.CharacterItem(seat), "seat " + seat);

            var counts = new int[5];
            for (int seed = 0; seed < 300; seed++)
            {
                var picked = MatchRules.PickRadioSeats(new[] { 0, 1, 2, 3, 4 }, 2, new Random(seed));
                Assert.AreEqual(2, picked.Count);
                Assert.Less(picked[0], picked[1], "ascending, no seat twice");
                foreach (int seat in picked) counts[seat]++;
            }
            Assert.AreEqual(0, counts[MatchRules.MihoSeat], "three explorers bring nothing: Miho never gets one");
            Assert.AreEqual(0, counts[MatchRules.NaokiSeat], "nor Naoki");
            foreach (int seat in new[] { 0, 2, 3 }) Assert.Greater(counts[seat], 150, "seat " + seat + ": about two matches in three");
        }

        [Test]
        public void TwoRadiosAreOutEvenWhenOnlyOneExplorerBringsNothing()
        {
            bool miho = false, naoki = false;
            for (int seed = 0; seed < 100; seed++)
            {
                var picked = MatchRules.PickRadioSeats(new[] { MatchRules.MihoSeat, 2, MatchRules.NaokiSeat }, 2, new Random(seed));
                Assert.AreEqual(2, picked.Count);
                CollectionAssert.Contains(picked, 2, "the one who brings nothing always has one");
                miho |= picked.Contains(MatchRules.MihoSeat);
                naoki |= picked.Contains(MatchRules.NaokiSeat);
            }
            Assert.IsTrue(miho && naoki, "the second one goes to either of the two, by the draw");
            CollectionAssert.AreEqual(new[] { MatchRules.MihoSeat, MatchRules.NaokiSeat },
                MatchRules.PickRadioSeats(new[] { MatchRules.NaokiSeat, MatchRules.MihoSeat }, 2, new Random(7)), "nobody brings nothing: both get one");
        }

        [Test]
        public void FewerExplorersThanRadiosAllGetOne()
        {
            CollectionAssert.AreEqual(new[] { 0 }, MatchRules.PickRadioSeats(new[] { 0 }, 2, new Random(3)), "alone: one radio");
            CollectionAssert.AreEqual(new[] { 0, 3 }, MatchRules.PickRadioSeats(new[] { 3, 0, 3, -1 }, 2, new Random(3)), "a seat counts once");
            Assert.IsEmpty(MatchRules.PickRadioSeats(new[] { 0, 2 }, 0, new Random(3)));
            Assert.IsEmpty(MatchRules.PickRadioSeats(null, 2, new Random(3)));
            Assert.Throws<ArgumentNullException>(() => MatchRules.PickRadioSeats(new[] { 0 }, 2, null));
        }

        // The two handed out reach each other from the start, whoever plays.
        [Test]
        public void TheRadiosHandedOutAtTheStartReachEachOther()
        {
            foreach (var seats in new[] { new[] { 0, 1, 2, 3, 4 }, new[] { 1, 2, 4 }, new[] { 1, 4 } })
            {
                var fresh = new MatchRules(new RulesSettings(2, 3, 1.5), ItemKind.Gasoline);
                fresh.AddContainer(Box);
                var radios = MatchRules.PickRadioSeats(seats, 2, new Random(11));
                foreach (int seat in seats)
                {
                    // As NetworkPlayer.InitializeItems does: the thing of their own, then the radio.
                    var player = fresh.AddExplorer(10 + seat);
                    var own = MatchRules.CharacterItem(seat);
                    if (own.HasValue) Assert.GreaterOrEqual(player.Receive(own.Value, 1), 0);
                    if (radios.Contains(seat)) Assert.GreaterOrEqual(player.Receive(ItemKind.Radio, 1), 0);
                }
                fresh.AdvanceTo(0);
                CollectionAssert.AreEqual(new[] { 10 + radios[1] }, fresh.RadioListeners(10 + radios[0]));
                CollectionAssert.AreEqual(new[] { 10 + radios[0] }, fresh.RadioListeners(10 + radios[1]));
            }
        }
    }
}
