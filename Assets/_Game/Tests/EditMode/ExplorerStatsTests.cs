using HakoOnna.Rules;
using NUnit.Framework;

namespace HakoOnna.Tests
{
    // Each explorer's own base numbers (ExplorerStats; the user, 2026-12-09) and what the rules do with them.
    public sealed class ExplorerStatsTests
    {
        // Run, stamina, unlock, search, footsteps: the user's table, 大辅 美穂 健太 由香 直樹.
        private static readonly double[][] Table =
        {
            new[] { 1.10, 1.10, 0.90, 0.90, 1.00 },
            new[] { 0.90, 0.85, 1.00, 1.25, 0.90 },
            new[] { 1.20, 1.05, 0.80, 0.90, 1.00 },
            new[] { 0.95, 0.80, 1.25, 1.05, 0.90 },
            new[] { 0.95, 1.05, 1.15, 1.05, 1.10 },
        };

        [Test]
        public void TheTableIsTheUsers()
        {
            Assert.AreEqual(5, ExplorerStats.SeatCount);
            for (int seat = 0; seat < Table.Length; seat++)
            {
                var stats = ExplorerStats.ForSeat(seat);
                var row = Table[seat];
                Assert.AreEqual(row[0], stats.Run, 1e-9, "run " + seat);
                Assert.AreEqual(row[1], stats.Stamina, 1e-9, "stamina " + seat);
                Assert.AreEqual(row[2], stats.Unlock, 1e-9, "unlock " + seat);
                Assert.AreEqual(row[3], stats.Search, 1e-9, "search " + seat);
                Assert.AreEqual(row[4], stats.Steps, 1e-9, "steps " + seat);
            }
        }

        [Test]
        public void ASeatOutOfRangeHasTheSharedValues()
        {
            foreach (int seat in new[] { -1, 5, 99 })
            {
                var stats = ExplorerStats.ForSeat(seat);
                Assert.AreEqual(1, stats.Run);
                Assert.AreEqual(1, stats.Stamina);
                Assert.AreEqual(1, stats.Unlock);
                Assert.AreEqual(1, stats.Search);
                Assert.AreEqual(1, stats.Steps);
            }
        }

        [Test]
        public void SearchesAndPadlocksTakeEachExplorersOwnTime()
        {
            const int Ghost = 1, Miho = 2, Kenta = 3, Plain = 4, Box = 10;
            var rules = new MatchRules(new RulesSettings(2, 3, 1.5), ItemKind.Gasoline);
            rules.AddContainer(Box);
            rules.AddContainer(11);
            rules.PlaceHakoOnna(Ghost, 11);
            rules.AddExplorer(Miho).Stats = ExplorerStats.ForSeat(1);
            rules.AddExplorer(Kenta).Stats = ExplorerStats.ForSeat(2);
            rules.AddExplorer(Plain);

            Assert.AreEqual(2 / 1.25, rules.SearchSecondsOf(Miho), 1e-9, "美穂 searches 25 % faster");
            Assert.AreEqual(1.5 / 1.0, rules.UnlockSecondsOf(Miho), 1e-9);
            Assert.AreEqual(2 / 0.90, rules.SearchSecondsOf(Kenta), 1e-9);
            Assert.AreEqual(1.5 / 0.80, rules.UnlockSecondsOf(Kenta), 1e-9, "健太 unlocks slowly");
            Assert.AreEqual(2, rules.SearchSecondsOf(Plain), 1e-9, "nobody's seat: the shared time");
            Assert.AreEqual(1.5, rules.UnlockSecondsOf(Plain), 1e-9);
        }

        [Test]
        public void TheSearchClockRunsForTheirOwnTime()
        {
            const int Ghost = 1, Miho = 2, Box = 10, Hers = 11;
            var rules = new MatchRules(new RulesSettings(2, 3, 1.5), ItemKind.Gasoline);
            var box = rules.AddContainer(Box);
            rules.AddContainer(Hers);
            rules.PlaceHakoOnna(Ghost, Hers);
            rules.AddExplorer(Miho).Stats = ExplorerStats.ForSeat(1);
            rules.AdvanceTo(100);
            Assert.IsTrue(rules.BeginSearch(Miho, Box));
            rules.StartSearchClock(Miho, Box);
            rules.AdvanceTo(101.55);
            Assert.IsFalse(box.IsOpen, "1.6 s for 美穂, not yet");
            rules.AdvanceTo(101.65);
            Assert.IsTrue(box.IsOpen, "open after 2 s / 1.25");
        }
    }
}
