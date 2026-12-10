using HakoOnna.Rules;
using NUnit.Framework;

namespace HakoOnna.Tests
{
    // The final hunt (rework 2.2, the user 2026-12-02): lighting the incinerator sends her out to hunt until the match
    // ends, at no cost to her, a fifth faster and with every explorer in sight; the seal route is void; and a burn
    // that ends in the same update as her death counts as the burn.
    public sealed class FinalHuntRulesTests
    {
        private const int Ghost = 1, Explorer = 2, Other = 3, Box = 10, Spare = 20;

        private MatchRules rules;
        private MatchRules.Player explorer;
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
            now = 1000;
            rules.AdvanceTo(now);
        }

        private void Wait(double seconds)
        {
            now += seconds;
            rules.AdvanceTo(now);
        }

        // Remains, firewood, gasoline, and then the match that lights it. `upTo`: stop after that many steps.
        private void Feed(int upTo = 4)
        {
            var needs = new[] { ItemKind.Remains, ItemKind.Firewood, ItemKind.Gasoline, ItemKind.Matches };
            for (int step = 0; step < upTo; step++)
            {
                Assert.GreaterOrEqual(explorer.Receive(needs[step], 1), 0);
                Assert.IsTrue(rules.FeedFire(Explorer), needs[step].ToString());
            }
        }

        private void HuntOnHerOwn()
        {
            rules.GainEnergy(100);
            Assert.IsTrue(rules.StartHunt(Ghost));
            Wait(rules.Hunt.EmergeSeconds);
            Assert.AreEqual(HuntPhase.Hunting, rules.Phase);
        }

        [Test]
        public void NothingChangesUntilTheFireIsLit()
        {
            Feed(3);
            Assert.AreEqual(FireStage.Gasoline, rules.Fire);
            Assert.IsFalse(rules.FinalHunt);
            Assert.AreEqual(HuntPhase.Hidden, rules.Phase);
            Assert.AreEqual(Box, rules.HakoOnnaContainer);
            Assert.AreEqual(1, rules.HuntSpeedFactor);
            Assert.IsFalse(rules.SeesAllExplorers);
            Assert.IsFalse(rules.SealVoid);
        }

        [Test]
        public void TheLitFireBringsHerOutWithNoEnergyAtAll()
        {
            Assert.AreEqual(0, rules.Energy);
            Assert.IsFalse(rules.CanHunt);
            Feed();
            Assert.AreEqual(FireStage.Burning, rules.Fire);
            Assert.IsTrue(rules.FinalHunt);
            Assert.AreEqual(HuntPhase.Emerging, rules.Phase, "she climbs out as in any hunt");
            Assert.IsNull(rules.HakoOnnaContainer);
            Wait(rules.Hunt.EmergeSeconds);
            Assert.AreEqual(HuntPhase.Hunting, rules.Phase);
        }

        [Test]
        public void TheLitFireBringsHerOutThroughHerCooldown()
        {
            HuntOnHerOwn();
            Assert.IsTrue(rules.ReturnTo(Ghost, Spare));
            Assert.Greater(rules.CooldownLeft, 0);
            Feed();
            Assert.AreEqual(HuntPhase.Emerging, rules.Phase);
        }

        [Test]
        public void ItCostsHerNothingAndThereIsNoWayBack()
        {
            Feed();
            Wait(rules.Hunt.EmergeSeconds);
            double before = rules.Energy;
            Wait(20);
            Assert.AreEqual(before, rules.Energy, "nothing drains");
            Assert.AreEqual(HuntPhase.Hunting, rules.Phase, "out of energy, and still she stays out");
            Assert.IsFalse(rules.BeginReturn(Ghost));
            Assert.IsFalse(rules.ReturnTo(Ghost, Spare));
            Assert.IsFalse(rules.ReturnTo(Ghost, Spare, true));
            Assert.IsTrue(rules.Grab(Ghost, Other));
            Assert.AreEqual(before, rules.Energy, "a grab costs nothing");
            Wait(rules.Hunt.ExecuteSeconds);
            Assert.AreEqual(before, rules.Energy, "nor does holding");
            Assert.AreEqual(Fate.Taken, rules.FateOf(Other));
            Assert.AreEqual(HuntPhase.Hunting, rules.Phase, "and she goes on");
        }

        [Test]
        public void AHuntAlreadyRunningGoesOnAndStopsDraining()
        {
            HuntOnHerOwn();
            Wait(5);
            Assert.IsTrue(rules.Grab(Ghost, Other));
            Feed();
            Assert.AreEqual(HuntPhase.Holding, rules.Phase, "the one she holds is not let go");
            double left = rules.Energy;
            Wait(rules.Hunt.ExecuteSeconds);
            Assert.AreEqual(Fate.Taken, rules.FateOf(Other));
            Wait(15);
            Assert.AreEqual(left, rules.Energy);
            Assert.AreEqual(HuntPhase.Hunting, rules.Phase);
        }

        [Test]
        public void SheIsFasterSeesEveryoneAndCannotBeSealed()
        {
            HuntOnHerOwn();
            Assert.AreEqual(1, rules.HuntSpeedFactor, "an ordinary hunt is no faster");
            Assert.IsFalse(rules.SeesAllExplorers);
            Feed();
            Assert.AreEqual(1.2, rules.HuntSpeedFactor, 1e-9);
            Assert.IsTrue(rules.SeesAllExplorers);
            Assert.IsTrue(rules.SealVoid);
            rules.FinalHuntSpeedBonus = .5;
            Assert.AreEqual(1.5, rules.HuntSpeedFactor, 1e-9);
            // Over: nothing more to show her.
            Wait(rules.BurnSeconds);
            Assert.IsTrue(rules.DeclareWin(Ending.Burn));
            Assert.IsFalse(rules.SeesAllExplorers);
        }

        [Test]
        public void ATalismanStillFreesTheOneSheHolds()
        {
            Feed();
            Wait(rules.Hunt.EmergeSeconds);
            Assert.IsTrue(rules.Grab(Ghost, Other));
            // A talisman ends an ordinary hunt (2026-12-04; any talisman since 2026-12-10); this one it only frees from.
            Assert.AreEqual(Other, rules.Repel(true));
            Assert.AreEqual(HuntPhase.Hunting, rules.Phase);
            Assert.AreEqual(Fate.Alive, rules.FateOf(Other));
        }

        // Miho's camera ends an ordinary hunt (2026-12-06); not this one, and the one she holds stays held.
        [Test]
        public void APictureOfHerEndsNothing()
        {
            Feed();
            Wait(rules.Hunt.EmergeSeconds);
            Assert.IsTrue(rules.Grab(Ghost, Other));
            Assert.AreEqual(-2, rules.EndHuntByPhoto());
            Assert.AreEqual(HuntPhase.Holding, rules.Phase);
            Assert.AreEqual(Other, rules.Held);
        }

        [Test]
        public void LitWhileSheIsOnHerWayBackSheTurnsRoundAndHuntsOn()
        {
            HuntOnHerOwn();
            Assert.IsTrue(rules.BeginReturn(Ghost));
            Assert.AreEqual(HuntPhase.Returning, rules.Phase);
            Feed();
            Assert.AreEqual(HuntPhase.Hunting, rules.Phase);
            Assert.IsFalse(rules.ReturnTo(Ghost, Spare), "no way back any more");
            Assert.IsTrue(rules.Grab(Ghost, Other));
        }

        [Test]
        public void AHoldThatOutlastsHerEnergyDoesNotSendHerBackOnceTheFireIsLit()
        {
            HuntOnHerOwn();
            Wait(24);   // 4 left
            Assert.IsTrue(rules.Grab(Ghost, Other));
            Wait(2);
            Assert.AreEqual(0, rules.Energy, 1e-6);
            Feed();
            Wait(rules.Hunt.ExecuteSeconds);
            Assert.AreEqual(Fate.Taken, rules.FateOf(Other));
            Assert.AreEqual(HuntPhase.Hunting, rules.Phase);
        }

        [Test]
        public void BeatenDownBeforeTheFireIsDoneIsAKill()
        {
            Feed();
            Wait(10);
            Assert.IsFalse(rules.BurnedOut);
            Assert.IsTrue(rules.Damage(Explorer, rules.Hunt.Health));
            Assert.AreEqual(Ending.Kill, rules.Ending);
            Assert.AreEqual(Rating.S, rules.RatingOf(Explorer));
        }

        [Test]
        public void TheBurnCountsWhenBothEndInTheSameUpdate()
        {
            Feed();
            Wait(rules.BurnSeconds);
            Assert.IsTrue(rules.BurnedOut);
            // The game has not reported the burn yet, and the last blow lands in this same update.
            Assert.IsTrue(rules.Damage(Explorer, rules.Hunt.Health));
            Assert.AreEqual(Ending.Burn, rules.Ending);
            Assert.AreEqual(Rating.A, rules.RatingOf(Explorer), "the fire is the team's: nobody's S");
            Assert.IsFalse(rules.DeclareWin(Ending.Burn), "already over, as the burn");
        }

        [Test]
        public void WithoutAGhostTheFireJustBurns()
        {
            rules = new MatchRules(new RulesSettings(2, 3, 1.5), ItemKind.Gasoline);
            explorer = rules.AddExplorer(Explorer);
            now = 1000;
            rules.AdvanceTo(now);
            Feed();
            Assert.AreEqual(HuntPhase.Hidden, rules.Phase);
            Assert.IsFalse(rules.SeesAllExplorers);
            Wait(rules.BurnSeconds);
            Assert.IsTrue(rules.BurnedOut);
            Assert.IsTrue(rules.DeclareWin(Ending.Burn));
        }
    }
}
