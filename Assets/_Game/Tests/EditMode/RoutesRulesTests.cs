using System;
using System.Linq;
using HakoOnna.Rules;
using NUnit.Framework;

namespace HakoOnna.Tests
{
    // The safe's code and its six diaries (rework 第 3 节第 4 条) and the remains route (rework 2.2).
    public sealed class RoutesRulesTests
    {
        private const int Explorer = 2, Other = 3;

        private MatchRules rules;
        private MatchRules.Player explorer, other;

        [SetUp]
        public void SetUp()
        {
            rules = new MatchRules(new RulesSettings(2, 3, 1.5), ItemKind.Gasoline);
            explorer = rules.AddExplorer(Explorer);
            other = rules.AddExplorer(Other);
        }

        [Test]
        public void TheCodeHasFourDifferentDigitsAndTheSixDiariesNameTheOthers()
        {
            for (int seed = 0; seed < 200; seed++)
            {
                rules = new MatchRules(new RulesSettings(2, 3, 1.5), ItemKind.Gasoline);
                explorer = rules.AddExplorer(Explorer);
                rules.SetSafeCode(new Random(seed));
                var code = rules.SafeCode.ToString("0000").Select(c => c - '0').ToArray();
                Assert.AreEqual(4, code.Distinct().Count(), "seed " + seed);
                Assert.IsTrue(rules.OpensSafe(rules.SafeCode));
                Assert.AreEqual(-1, rules.ReadDiary(Explorer), "no diary carried");
                for (int i = 0; i < 6; i++)
                {
                    Assert.GreaterOrEqual(explorer.Receive(ItemKind.Diary, 1), 0);
                    int digit = rules.ReadDiary(Explorer);
                    Assert.IsFalse(code.Contains(digit), "seed " + seed);
                    Assert.IsFalse(explorer.Has(ItemKind.Diary), "a read diary is used up");
                }
                Assert.AreEqual(6, rules.RuledOut.Distinct().Count());
                CollectionAssert.AreEquivalent(Enumerable.Range(0, 10).Except(code), rules.RuledOut);
                // A seventh diary (there is none in a match) has nothing more to say and is kept.
                explorer.Receive(ItemKind.Diary, 1);
                Assert.AreEqual(-1, rules.ReadDiary(Explorer));
                Assert.IsTrue(explorer.Has(ItemKind.Diary));
            }
        }

        [Test]
        public void TheCalendarPageTellsWhichPlaceHoldsTheLargestDigit()
        {
            for (int seed = 0; seed < 100; seed++)
            {
                rules = new MatchRules(new RulesSettings(2, 3, 1.5), ItemKind.Gasoline);
                explorer = rules.AddExplorer(Explorer);
                rules.SetSafeCode(new Random(seed));
                Assert.AreEqual(0, rules.ReadCalendarPage(Explorer), "no page carried");
                explorer.Receive(ItemKind.CalendarPage, 1);
                int place = rules.ReadCalendarPage(Explorer);
                var code = rules.SafeCode.ToString("0000");
                Assert.That(place, Is.InRange(1, 4));
                Assert.AreEqual(code.Max(), code[place - 1], "seed " + seed);
                Assert.AreEqual(place, rules.LargestPlace);
                Assert.IsFalse(explorer.Has(ItemKind.CalendarPage), "the page is used up");
            }
        }

        [Test]
        public void TheWellNeedsItsThreePartsBeforeTheSalvage()
        {
            Assert.IsNull(rules.InstallWellPart(Explorer));
            explorer.Receive(ItemKind.Rope, 1);
            explorer.Receive(ItemKind.Bucket, 2);
            Assert.AreEqual(ItemKind.Rope, rules.PartToInstall(Explorer));
            Assert.AreEqual(ItemKind.Rope, rules.InstallWellPart(Explorer));
            Assert.AreEqual(ItemKind.Bucket, rules.InstallWellPart(Explorer));
            Assert.IsNull(rules.InstallWellPart(Explorer));
            Assert.IsFalse(explorer.Has(ItemKind.Rope) || explorer.Has(ItemKind.Bucket));
            Assert.IsFalse(rules.WellRigged);
            other.Receive(ItemKind.Pulley, 1);
            Assert.AreEqual(ItemKind.Pulley, rules.InstallWellPart(Other));
            Assert.IsTrue(rules.WellRigged);
            // Rigged: no clue is needed any more (2026-12-05).
            Assert.IsTrue(rules.CanSalvage(Explorer));
            Assert.AreEqual(1, rules.Salvage(Explorer, 1));
            Assert.IsTrue(explorer.Has(ItemKind.Remains));
            // They come up once.
            Assert.IsFalse(rules.CanSalvage(Other));
            Assert.AreEqual(-1, rules.Salvage(Other, 1));
        }

        [Test]
        public void TheFireTakesRemainsWoodGasolineAndAMatchInThatOrderThenBurnsThirtySeconds()
        {
            rules.BurnSeconds = 30;
            explorer.Receive(ItemKind.Matches, 1);
            explorer.Receive(ItemKind.Gasoline, 2);
            Assert.AreEqual(ItemKind.Remains, rules.FireNeeds);
            Assert.IsFalse(rules.FeedFire(Explorer), "the match and the gasoline wait for their turn");
            explorer.Receive(ItemKind.Remains, 3);
            Assert.IsTrue(rules.FeedFire(Explorer));
            Assert.AreEqual(FireStage.Remains, rules.Fire);
            Assert.IsFalse(rules.FeedFire(Explorer), "no firewood yet");
            // The woodshed gives one armful at a time, to anyone, and two in the whole match (2026-12-05).
            Assert.GreaterOrEqual(rules.TakeFirewood(Other, 1), 0);
            Assert.AreEqual(-1, rules.TakeFirewood(Other, 1));
            Assert.IsTrue(rules.FeedFire(Other));
            Assert.GreaterOrEqual(rules.TakeFirewood(Other, 1), 0, "the second armful");
            Assert.IsTrue(rules.WoodshedEmpty);
            Assert.AreEqual(-1, rules.TakeFirewood(Explorer, 3), "the shed has given its two");
            Assert.IsTrue(rules.FeedFire(Explorer));
            Assert.AreEqual(ItemKind.Matches, rules.FireNeeds);
            rules.AdvanceTo(100);
            Assert.IsTrue(rules.FeedFire(Explorer));
            Assert.AreEqual(FireStage.Burning, rules.Fire);
            Assert.IsNull(rules.FireNeeds);
            Assert.IsFalse(explorer.Has(ItemKind.Matches) || explorer.Has(ItemKind.Gasoline) || explorer.Has(ItemKind.Remains));
            rules.AdvanceTo(129.5);
            Assert.IsFalse(rules.BurnedOut);
            Assert.AreEqual(.5, rules.BurnLeft, 1e-9);
            rules.AdvanceTo(130);
            Assert.IsTrue(rules.BurnedOut);
            Assert.IsTrue(rules.DeclareWin(Ending.Burn));
            Assert.AreEqual(Ending.Burn, rules.Ending);
            Assert.AreEqual(Rating.A, rules.RatingOf(Explorer), "the fire is the team's: nobody gets an S for it");
        }
    }
}
