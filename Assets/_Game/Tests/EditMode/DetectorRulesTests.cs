using HakoOnna.Rules;
using NUnit.Framework;

namespace HakoOnna.Tests
{
    // The metal detector's battery and switch (MatchRules.Detector.cs; the user, 2026-12-04), and the safe's list of
    // wrong codes (SafeTries.cs; the user, 2026-12-04).
    public sealed class DetectorRulesTests
    {
        private const int Ghost = 1, Explorer = 2, Other = 3, Box = 0;

        private MatchRules rules;
        private MatchRules.Player explorer, other;

        [SetUp]
        public void SetUp()
        {
            rules = new MatchRules(new RulesSettings(2, 3, 1.5), ItemKind.Gasoline) { DetectorSeconds = 360 };
            rules.AddContainer(Box);
            explorer = rules.AddExplorer(Explorer);
            other = rules.AddExplorer(Other);
            rules.PlaceHakoOnna(Ghost, Box);
            rules.AdvanceTo(0);
        }

        private static void Give(MatchRules.Player player, ItemKind kind) =>
            Assert.GreaterOrEqual(player.Receive(kind, 1), 0, kind.ToString());

        [Test]
        public void ItStartsFullAndSwitchedOff()
        {
            Give(explorer, ItemKind.MetalDetector);
            Assert.AreEqual(1, rules.DetectorCharge(Explorer), 1e-9);
            Assert.IsFalse(rules.DetectorOn(Explorer));
            Assert.IsFalse(rules.BurnDetector(Explorer, 100), "switched off, nothing burns");
            Assert.AreEqual(1, rules.DetectorCharge(Explorer), 1e-9);
        }

        [Test]
        public void TheSwitchTurnsItOnAndOff()
        {
            Assert.IsFalse(rules.SwitchDetector(Explorer, out _), "nothing to switch without the detector");
            Give(explorer, ItemKind.MetalDetector);
            Assert.IsTrue(rules.SwitchDetector(Explorer, out bool on));
            Assert.IsTrue(on);
            Assert.IsTrue(rules.DetectorOn(Explorer));
            Assert.IsFalse(rules.DetectorOn(Other), "each explorer's own");
            Assert.IsTrue(rules.SwitchDetector(Explorer, out on));
            Assert.IsFalse(on);
            Assert.IsFalse(rules.DetectorOn(Explorer));
        }

        [Test]
        public void ItDrainsOnlyWhileSwitchedOn()
        {
            Give(explorer, ItemKind.MetalDetector);
            rules.SwitchDetector(Explorer, out _);
            Assert.IsTrue(rules.BurnDetector(Explorer, 90));
            Assert.AreEqual(.75, rules.DetectorCharge(Explorer), 1e-9, "six minutes on a full battery");
            rules.SwitchDetector(Explorer, out _);
            Assert.IsFalse(rules.BurnDetector(Explorer, 90));
            Assert.AreEqual(.75, rules.DetectorCharge(Explorer), 1e-9, "off: the charge stays");
            Assert.AreEqual(1, rules.DetectorCharge(Other), 1e-9);
        }

        [Test]
        public void FlatItGoesOffAndStaysOff()
        {
            Give(explorer, ItemKind.MetalDetector);
            rules.SwitchDetector(Explorer, out _);
            Assert.IsFalse(rules.BurnDetector(Explorer, 500), "flat: it goes off");
            Assert.AreEqual(0, rules.DetectorCharge(Explorer), 1e-9);
            Assert.IsFalse(rules.DetectorOn(Explorer));
            Assert.IsTrue(rules.SwitchDetector(Explorer, out bool on), "the switch still clicks");
            Assert.IsFalse(on, "but a flat one does not come on");
            Assert.IsFalse(rules.DetectorOn(Explorer));
        }

        [Test]
        public void ABatteryFillsIt()
        {
            Give(explorer, ItemKind.MetalDetector);
            Assert.IsFalse(rules.SwapDetectorBattery(Explorer), "full already");
            rules.SwitchDetector(Explorer, out _);
            rules.BurnDetector(Explorer, 500);
            Assert.IsFalse(rules.SwapDetectorBattery(Explorer), "no battery");
            Give(explorer, ItemKind.Batteries);
            Give(other, ItemKind.Batteries);
            Assert.IsFalse(rules.SwapDetectorBattery(Other), "no detector");
            Assert.IsTrue(rules.SwapDetectorBattery(Explorer));
            Assert.AreEqual(1, rules.DetectorCharge(Explorer), 1e-9);
            Assert.IsFalse(explorer.Has(ItemKind.Batteries), "the battery is used up");
            Assert.IsTrue(other.Has(ItemKind.Batteries));
            Assert.IsFalse(rules.DetectorOn(Explorer), "it does not come back on by itself");
            Assert.IsTrue(rules.SwitchDetector(Explorer, out bool on) && on);
        }

        [Test]
        public void PutAwayOrGivenUpItIsOff()
        {
            Give(explorer, ItemKind.MetalDetector);
            rules.SwitchDetector(Explorer, out _);
            rules.StopDetector(Explorer);
            Assert.IsFalse(rules.DetectorOn(Explorer), "put away: off");
            rules.SwitchDetector(Explorer, out _);
            Assert.IsTrue(explorer.TryDrop(1, out var dropped));
            Assert.AreEqual(ItemKind.MetalDetector, dropped);
            Assert.IsFalse(rules.DetectorOn(Explorer), "dropped: off");
            Assert.IsFalse(rules.BurnDetector(Explorer, 100));
            Assert.AreEqual(1, rules.DetectorCharge(Explorer), 1e-9, "and nothing burns");
            Give(explorer, ItemKind.MetalDetector);
            Assert.IsFalse(rules.DetectorOn(Explorer), "picked up again, it is still off");
        }

        [Test]
        public void WithoutABatteryLimitItNeverRunsDown()
        {
            rules.DetectorSeconds = 0;
            Give(explorer, ItemKind.MetalDetector);
            rules.SwitchDetector(Explorer, out _);
            Assert.IsTrue(rules.BurnDetector(Explorer, 100000));
            Assert.AreEqual(1, rules.DetectorCharge(Explorer), 1e-9);
        }

        [Test]
        public void TheNearestKeyIsTheOneMarked()
        {
            Assert.AreEqual(-1, MatchRules.Nearest(null));
            Assert.AreEqual(-1, MatchRules.Nearest(new double[0]));
            Assert.AreEqual(2, MatchRules.Nearest(new[] { 9.5, 4, 1.25, 30 }));
            Assert.AreEqual(0, MatchRules.Nearest(new[] { 3.0, 3.0 }), "the first of two equally near");
            Assert.AreEqual(1, MatchRules.Nearest(new[] { double.NaN, 7 }));
        }

        [Test]
        public void TheSafeListsWrongCodesNewestFirst()
        {
            var tries = new SafeTries();
            Assert.IsTrue(tries.Add(1234));
            Assert.IsTrue(tries.Add(42));
            Assert.IsTrue(tries.Add(9870));
            CollectionAssert.AreEqual(new[] { 9870, 42, 1234 }, tries.Codes);
            Assert.IsTrue(tries.Add(1234), "tried again");
            CollectionAssert.AreEqual(new[] { 1234, 9870, 42 }, tries.Codes, "it moves to the top and is listed once");
            Assert.IsFalse(tries.Add(-1));
            Assert.IsFalse(tries.Add(10000));
            Assert.AreEqual(3, tries.Codes.Count);
            Assert.AreEqual("0042", SafeTries.Written(42));
            tries.Clear();
            Assert.AreEqual(0, tries.Codes.Count);
        }

        [Test]
        public void ALateScreenGetsTheSameList()
        {
            var server = new SafeTries();
            foreach (int code in new[] { 1, 22, 333, 22, 4444 }) server.Add(code);
            var late = new SafeTries();
            late.Add(7);
            late.Set(server.Codes);
            CollectionAssert.AreEqual(server.Codes, late.Codes);
            server.Add(5);
            late.Add(5);
            CollectionAssert.AreEqual(server.Codes, late.Codes);
        }

        [Test]
        public void TheColumnShowsWhatFitsAndCountsTheRest()
        {
            var tries = new SafeTries();
            Assert.AreEqual(0, tries.Fit(6, out int shown));
            Assert.AreEqual(0, shown);
            for (int i = 0; i < 6; i++) tries.Add(1000 + i);
            Assert.AreEqual(0, tries.Fit(6, out shown), "six fit in six lines");
            Assert.AreEqual(6, shown);
            tries.Add(2000);
            Assert.AreEqual(2, tries.Fit(6, out shown), "seven: the last line says how many earlier ones there are");
            Assert.AreEqual(5, shown);
            Assert.AreEqual(2000, tries.Codes[0]);
        }
    }
}
