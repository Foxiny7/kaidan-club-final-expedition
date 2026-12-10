using HakoOnna.Rules;
using NUnit.Framework;

namespace HakoOnna.Tests
{
    // Her energy and her hunts (rework 7.1 and 7.17): what fills the energy, what a hunt costs, the grab, the
    // execution, the way back and the kill route's health.
    // Changed with the rules on 2026-12-04 (the user, after the first playtest): holding drains like the rest of the
    // hunt and the grab has no fixed price; out of energy she goes back on foot (Returning) instead of being put back;
    // an execution begun runs to its end at no energy; a teammate's talisman that frees someone ends the hunt.
    public sealed class HuntRulesTests
    {
        private const int Ghost = 1, Explorer = 2, Other = 3, Box = 10, Spare = 20;

        private MatchRules rules;

        [SetUp]
        public void SetUp()
        {
            rules = new MatchRules(new RulesSettings(2, 3, 1.5), ItemKind.Gasoline);
            rules.AddContainer(Box);
            rules.AddContainer(Spare);
            rules.AddExplorer(Explorer);
            rules.AddExplorer(Other);
            rules.PlaceHakoOnna(Ghost, Box);
            now = 1000;              // NUnit keeps one fixture for every test: the clock must start over
            rules.AdvanceTo(now);    // the match's clock starts wherever the server's happens to be
        }

        private void Fill(double amount = 100)
        {
            rules.GainEnergy(amount);
        }

        // Out of the container and past the climb.
        private void Out(double energy = 100)
        {
            Fill(energy - rules.Energy);
            Assert.IsTrue(rules.StartHunt(Ghost));
            Wait(rules.Hunt.EmergeSeconds);
            Assert.AreEqual(HuntPhase.Hunting, rules.Phase);
        }

        private double now;

        private void Wait(double seconds)
        {
            now += seconds;
            rules.AdvanceTo(now);
        }

        [Test]
        public void TheTimeBeforeTheFirstUpdateGivesNothing()
        {
            Assert.AreEqual(0, rules.Energy, 1e-9);
            Assert.AreEqual(HuntPhase.Hidden, rules.Phase);
        }

        [Test]
        public void TimeFillsTheEnergyUpToTheCap()
        {
            Wait(100);
            Assert.AreEqual(15, rules.Energy, 1e-6);
            Wait(10000);
            Assert.AreEqual(rules.Hunt.EnergyCap, rules.Energy, 1e-6);
        }

        [Test]
        public void ASoundCountsLessFromFartherAwayAndThroughWalls()
        {
            var hunt = rules.Hunt;
            Assert.AreEqual(2, hunt.Heard(2, 0, true, true), 1e-9);
            Assert.AreEqual(1, hunt.Heard(2, 6, true, true), 1e-9);
            Assert.AreEqual(.5, hunt.Heard(2, 6, false, true), 1e-9);
            Assert.AreEqual(.25, hunt.Heard(2, 6, false, false), 1e-9);
            Assert.AreEqual(0, hunt.Heard(2, 12, true, true), 1e-9);
            Assert.AreEqual(0, hunt.Heard(2, 40, true, true), 1e-9);
        }

        [Test]
        public void SheCannotComeOutBelowTheThreshold()
        {
            Fill(59);
            Assert.IsFalse(rules.CanHunt);
            Assert.IsFalse(rules.StartHunt(Ghost));
            Fill(1);
            Assert.IsTrue(rules.CanHunt);
            Assert.IsFalse(rules.StartHunt(Explorer), "only she starts a hunt");
            Assert.IsTrue(rules.StartHunt(Ghost));
            Assert.AreEqual(HuntPhase.Emerging, rules.Phase);
            Assert.IsNull(rules.HakoOnnaContainer, "the container she left is empty");
        }

        [Test]
        public void ClimbingOutCostsNothingAndNothingIsGainedWhileOut()
        {
            Fill(60);
            Assert.IsTrue(rules.StartHunt(Ghost));
            Wait(1.5);
            Assert.AreEqual(HuntPhase.Hunting, rules.Phase);
            Assert.AreEqual(60, rules.Energy, 1e-6);
            rules.GainEnergy(30);
            Assert.AreEqual(60, rules.Energy, 1e-6);
            Wait(5);
            Assert.AreEqual(40, rules.Energy, 1e-6);
        }

        [Test]
        public void AClockThatJumpsPastTheClimbStillDrainsOnlyTheHunt()
        {
            Fill(60);
            Assert.IsTrue(rules.StartHunt(Ghost));
            Wait(3.5);   // 1.5 s climbing, 2 s out
            Assert.AreEqual(52, rules.Energy, 1e-6);
        }

        [Test]
        public void TheContainerSheLeftOpensSafely()
        {
            Assert.IsTrue(rules.BeginSearch(Explorer, Box));
            Fill(60);
            Assert.IsTrue(rules.StartHunt(Ghost), "she may come out of a container that is being opened");
            Wait(2);
            Assert.AreEqual(Fate.Alive, rules.FateOf(Explorer));
            Assert.AreEqual(1, rules.SearchProgress(Box), 1e-9);
        }

        [Test]
        public void AGrabCostsNothingAndHoldingDrainsLikeTheHunt()
        {
            Out(60);
            Assert.AreEqual(0, rules.Hunt.ExecuteCost, "no fixed price any more");
            Assert.IsTrue(rules.Grab(Ghost, Explorer));
            Assert.AreEqual(HuntPhase.Holding, rules.Phase);
            Assert.IsTrue(rules.IsHeld(Explorer));
            Assert.AreEqual(60, rules.Energy, 1e-6);
            Wait(5.9);
            Assert.AreEqual(60 - 5.9 * rules.Hunt.DrainPerSecond, rules.Energy, 1e-6);
            Assert.AreEqual(Fate.Alive, rules.FateOf(Explorer));
            Assert.IsFalse(rules.Grab(Ghost, Other), "one at a time");
        }

        [Test]
        public void AFixedPriceStillWorksWhereTheConfigSetsOne()
        {
            rules.Hunt.ExecuteCost = 10;
            Out(60);
            Assert.IsTrue(rules.Grab(Ghost, Explorer));
            Assert.AreEqual(50, rules.Energy, 1e-6);
        }

        [Test]
        public void SixSecondsLaterTheHeldExplorerIsTaken()
        {
            Out(60);
            Assert.IsTrue(rules.Grab(Ghost, Explorer));
            Wait(7);
            Assert.AreEqual(Fate.Taken, rules.FateOf(Explorer));
            Assert.AreEqual(1, rules.Executions);
            Assert.AreEqual(Explorer, rules.LastExecuted);
            Assert.AreEqual(-1, rules.Held);
            Assert.AreEqual(HuntPhase.Hunting, rules.Phase);
            // Six seconds holding and the second after the execution, all at the hunt's rate.
            Assert.AreEqual(60 - 7 * 4, rules.Energy, 1e-6);
            Assert.IsFalse(rules.Grab(Ghost, Explorer), "the taken cannot be grabbed again");
            Assert.IsTrue(rules.Grab(Ghost, Other));
        }

        [Test]
        public void OutOfEnergyWhileHoldingTheExecutionStillHappensAndThenSheGoesBack()
        {
            Out(60);
            Wait(13);   // 52 drained
            Assert.AreEqual(8, rules.Energy, 1e-6);
            Assert.IsTrue(rules.Grab(Ghost, Explorer));
            Assert.AreEqual(8, rules.Energy, 1e-6);
            Wait(3);    // the last 8 are gone after two of the six seconds
            Assert.AreEqual(0, rules.Energy, 1e-6);
            Assert.AreEqual(HuntPhase.Holding, rules.Phase, "not sent back while she holds someone");
            Assert.IsTrue(rules.IsHeld(Explorer));
            Assert.AreEqual(Fate.Alive, rules.FateOf(Explorer));
            Wait(3.1);
            Assert.AreEqual(Fate.Taken, rules.FateOf(Explorer), "the execution ran to its end");
            Assert.AreEqual(1, rules.Executions);
            Assert.AreEqual(HuntPhase.Returning, rules.Phase, "and only then does she go back");
            Assert.IsFalse(rules.Grab(Ghost, Other));
        }

        [Test]
        public void OutOfEnergySheGoesBackOnFootAndCannotHuntForThirtySeconds()
        {
            Out(60);
            Wait(14.9);
            Assert.AreEqual(HuntPhase.Hunting, rules.Phase);
            Wait(.2);
            Assert.AreEqual(0, rules.Energy, 1e-6);
            Assert.AreEqual(HuntPhase.Returning, rules.Phase, "not in a container yet: the game walks her there");
            Assert.IsNull(rules.HakoOnnaContainer);
            Assert.IsFalse(rules.Grab(Ghost, Explorer), "the hunt is over");
            Assert.IsFalse(rules.BeginReturn(Ghost), "already on her way");
            Wait(8);
            Assert.AreEqual(HuntPhase.Returning, rules.Phase, "for as long as the way takes");
            Assert.AreEqual(0, rules.Energy, 1e-6);
            Assert.IsTrue(rules.ReturnTo(Ghost, Spare));
            Assert.AreEqual(HuntPhase.Hidden, rules.Phase);
            Assert.AreEqual(Spare, rules.HakoOnnaContainer);
            Fill(100);
            Assert.IsFalse(rules.CanHunt);
            Assert.AreEqual(30, rules.CooldownLeft, 1e-6);
            Wait(29.9);
            Assert.IsFalse(rules.CanHunt);
            Wait(.2);
            Assert.IsTrue(rules.CanHunt);
        }

        [Test]
        public void GoingBackEarlyKeepsWhatIsLeft()
        {
            Out(100);
            Wait(5);
            Assert.IsFalse(rules.BeginReturn(Explorer), "only she ends her hunt");
            Assert.IsTrue(rules.BeginReturn(Ghost));
            Assert.AreEqual(HuntPhase.Returning, rules.Phase);
            Wait(3);   // the climb back in
            Assert.AreEqual(80, rules.Energy, 1e-6, "nothing drains on the way back");
            Assert.IsFalse(rules.Grab(Ghost, Explorer));
            Assert.IsTrue(rules.ReturnTo(Ghost, Box));
            Assert.AreEqual(80, rules.Energy, 1e-6);
            Assert.AreEqual(30, rules.CooldownLeft, 1e-6);
            Wait(10);
            Assert.AreEqual(81.5, rules.Energy, 1e-6, "time counts again once she hides");
        }

        [Test]
        public void SheCannotGoBackWhileHoldingOrIntoAContainerBeingHandled()
        {
            Out(100);
            Assert.IsTrue(rules.BeginSearch(Other, Spare));
            Assert.IsFalse(rules.ReturnTo(Ghost, Spare));
            Assert.IsTrue(rules.Grab(Ghost, Explorer));
            Assert.IsFalse(rules.BeginReturn(Ghost));
            Assert.IsFalse(rules.ReturnTo(Ghost, Box));
            Wait(6);
            // The last resort: every container handled, so whoever is at this one is pushed off it.
            Assert.IsTrue(rules.ReturnTo(Ghost, Spare, true));
            Assert.AreEqual(Spare, rules.HakoOnnaContainer);
            Assert.IsTrue(rules.BeginSearch(Other, Box), "the explorer pushed off is free to search again");
        }

        // Miho's camera (the user, 2026-12-06): a picture with her in it ends the hunt, with no daze.
        [Test]
        public void APictureOfHerEndsTheHuntAndFreesTheHeld()
        {
            Assert.AreEqual(-2, rules.EndHuntByPhoto(), "hidden: no hunt to end");
            Out(100);
            Assert.IsTrue(rules.Grab(Ghost, Explorer));
            Wait(2);
            Assert.AreEqual(Explorer, rules.EndHuntByPhoto());
            Assert.AreEqual(-1, rules.Held);
            Assert.AreEqual(HuntPhase.Returning, rules.Phase, "the hunt is over");
            Assert.IsFalse(rules.Staggered, "not thrown back or dazed");
            Assert.IsFalse(rules.Grab(Ghost, Other));
            Assert.AreEqual(-2, rules.EndHuntByPhoto(), "on her way back: nothing more to end");
            Wait(6);
            Assert.AreEqual(Fate.Alive, rules.FateOf(Explorer));
            Assert.AreEqual(0, rules.Executions);
            double kept = rules.Energy;
            Assert.IsTrue(rules.ReturnTo(Ghost, Spare));
            Assert.AreEqual(kept, rules.Energy, 1e-6, "what she had left is kept");
        }

        [Test]
        public void APictureWhileSheOnlyClimbsOutEndsNothing()
        {
            Fill(100);
            Assert.IsTrue(rules.StartHunt(Ghost));
            Assert.AreEqual(-2, rules.EndHuntByPhoto());
            Assert.AreEqual(HuntPhase.Emerging, rules.Phase);
            Wait(rules.Hunt.EmergeSeconds);
            Assert.AreEqual(-1, rules.EndHuntByPhoto(), "all the way out, holding nobody");
            Assert.AreEqual(HuntPhase.Returning, rules.Phase);
        }

        // The safe opened (the user, 2026-12-06): her energy is full at once, hidden or out.
        [Test]
        public void TheSafeOpenedFillsHerEnergy()
        {
            Wait(10);
            Assert.Less(rules.Energy, rules.Hunt.EnergyCap);
            rules.FillEnergy();
            Assert.AreEqual(rules.Hunt.EnergyCap, rules.Energy, 1e-9);
            Out(100);
            Wait(5);
            Assert.Less(rules.Energy, rules.Hunt.EnergyCap);
            rules.FillEnergy();
            Assert.AreEqual(rules.Hunt.EnergyCap, rules.Energy, 1e-9, "out on a hunt too");
        }

        [Test]
        public void ATeammatesTalismanFreesTheHeldAndEndsTheHuntWithTheEnergyKept()
        {
            Out(100);
            Assert.IsTrue(rules.Grab(Ghost, Explorer));
            Wait(3);
            Assert.AreEqual(88, rules.Energy, 1e-6);
            Assert.AreEqual(Explorer, rules.Repel(true));
            Assert.AreEqual(-1, rules.Held);
            Assert.AreEqual(Fate.Alive, rules.FateOf(Explorer));
            Assert.AreEqual(HuntPhase.Returning, rules.Phase, "the hunt is over");
            Assert.IsTrue(rules.Staggered, "thrown back and dazed first");
            Wait(1.5);
            Assert.IsFalse(rules.Staggered);
            Assert.IsFalse(rules.Grab(Ghost, Explorer));
            Wait(5);
            Assert.AreEqual(88, rules.Energy, 1e-6, "what she had left is kept");
            Assert.IsTrue(rules.ReturnTo(Ghost, Spare));
            Assert.AreEqual(88, rules.Energy, 1e-6);
            Assert.AreEqual(30, rules.CooldownLeft, 1e-6);
            Wait(6);
            Assert.AreEqual(0, rules.Executions);
        }

        // The user, 2026-12-10: “改成主动使用符纸还是被动使用符纸都能结束她的猎杀” (before, it only dazed her).
        [Test]
        public void ATalismanWhileSheHoldsNobodyStillEndsTheHunt()
        {
            Out(100);
            Assert.AreEqual(-1, rules.Repel(true));
            Assert.AreEqual(HuntPhase.Returning, rules.Phase, "the hunt is over");
            Assert.IsTrue(rules.Staggered, "thrown back and dazed first");
            Assert.IsFalse(rules.Grab(Ghost, Explorer));
            Wait(1.5);
            Assert.IsFalse(rules.Staggered);
            Assert.IsFalse(rules.Grab(Ghost, Explorer), "on her way back");
            Assert.AreEqual(100, rules.Energy, 1e-6, "what she had left is kept");
        }

        [Test]
        public void TheHeldOnesOwnCharmFreesThemAndTheHuntGoesOn()
        {
            Out(100);
            Assert.IsTrue(rules.Grab(Ghost, Explorer));
            Wait(3);
            Assert.AreEqual(Explorer, rules.Repel());
            Assert.AreEqual(HuntPhase.Hunting, rules.Phase);
            Assert.IsTrue(rules.Staggered);
            Assert.IsFalse(rules.Grab(Ghost, Explorer));
            Wait(1.5);
            Assert.IsFalse(rules.Staggered);
            Assert.AreEqual(Fate.Alive, rules.FateOf(Explorer));
            Assert.AreEqual(100 - 4.5 * 4, rules.Energy, 1e-6, "three seconds holding, then 1.5 s out again");
            Assert.IsTrue(rules.Grab(Ghost, Explorer));
        }

        [Test]
        public void FreedByTheirOwnCharmWithNoEnergyLeftSheGoesBack()
        {
            Out(60);
            Wait(13);
            Assert.IsTrue(rules.Grab(Ghost, Explorer));
            Wait(3);
            Assert.AreEqual(0, rules.Energy, 1e-6);
            Assert.AreEqual(Explorer, rules.Repel());
            Wait(.1);
            Assert.AreEqual(HuntPhase.Returning, rules.Phase);
            Assert.AreEqual(Fate.Alive, rules.FateOf(Explorer));
        }

        [Test]
        public void OnHerWayBackSheIsStillHurtSlowedAndDazed()
        {
            Out(100);
            Assert.IsTrue(rules.BeginReturn(Ghost));
            Assert.IsTrue(rules.Damage(Explorer, 100), "the kill route still reaches her");
            Assert.AreEqual(200, rules.GhostHealth, 1e-6);
            rules.SnareHer();
            Assert.IsTrue(rules.Snared);
            Assert.AreEqual(rules.Items.TrapSpeed, rules.HuntSpeedFactor, 1e-9);
            Assert.AreEqual(-1, rules.Repel(true), "a talisman frees nobody now");
            Assert.AreEqual(HuntPhase.Returning, rules.Phase, "and she goes on once the daze is over");
            Assert.IsTrue(rules.Staggered);
            Wait(rules.Hunt.StunSeconds);
            Assert.IsFalse(rules.Staggered);
            Assert.IsTrue(rules.Damage(Explorer, 200));
            Assert.AreEqual(HuntPhase.Dead, rules.Phase);
            Assert.AreEqual(Ending.Kill, rules.Ending);
            Assert.IsFalse(rules.ReturnTo(Ghost, Spare));
        }

        [Test]
        public void AMissedGrabHoldsHerUpForAMoment()
        {
            Out(100);
            rules.Whiff();
            Assert.IsTrue(rules.Staggered);
            Assert.IsFalse(rules.Grab(Ghost, Explorer));
            Wait(.8);
            Assert.IsTrue(rules.Grab(Ghost, Explorer));
        }

        [Test]
        public void WeaponsOnlyHurtHerWhileSheIsOutAndTheLastBlowWinsTheMatch()
        {
            Assert.IsFalse(rules.Damage(Explorer, 50), "hidden: out of reach");
            Out(100);
            Assert.IsTrue(rules.Grab(Ghost, Other));
            Assert.IsTrue(rules.Damage(Explorer, 250));
            Assert.AreEqual(50, rules.GhostHealth, 1e-6);
            Assert.IsTrue(rules.IsHeld(Other), "a hit does not free the one she holds");
            Assert.AreEqual(Ending.None, rules.Ending);
            Assert.IsTrue(rules.Damage(Explorer, 50));
            Assert.AreEqual(HuntPhase.Dead, rules.Phase);
            Assert.AreEqual(Ending.Kill, rules.Ending);
            Assert.AreEqual(Rating.S, rules.RatingOf(Explorer));
            Wait(10);
            Assert.AreEqual(Fate.Alive, rules.FateOf(Other), "killed while holding: the held explorer lives");
        }

        [Test]
        public void HerHealthDoesNotComeBackBetweenHunts()
        {
            Out(100);
            Assert.IsTrue(rules.Damage(Explorer, 120));
            Assert.IsTrue(rules.ReturnTo(Ghost, Box));
            Wait(40);
            Assert.AreEqual(180, rules.GhostHealth, 1e-6);
        }

        [Test]
        public void TheHeldExplorerLeavingTheMatchFreesHer()
        {
            Out(100);
            Assert.IsTrue(rules.Grab(Ghost, Explorer));
            rules.RemoveExplorer(Explorer);
            Assert.AreEqual(HuntPhase.Hunting, rules.Phase);
            Assert.AreEqual(-1, rules.Held);
            Wait(10);
            Assert.AreEqual(0, rules.Executions);
        }

        // The user, 2026-12-05: the more explorers make sounds close together, the more each sound is worth.
        [TestCase(0, 1.0)]
        [TestCase(1, 1.0)]
        [TestCase(2, 1.5)]
        [TestCase(3, 2.0)]
        [TestCase(4, 2.5)]
        [TestCase(5, 3.0)]
        [TestCase(7, 3.0)]
        public void ACrowdOfSoundMakersMultipliesTheirSounds(int makers, double factor)
        {
            var settings = new HuntSettings();
            Assert.AreEqual(factor, settings.Crowd(makers), 1e-9);
            Assert.AreEqual(8, settings.CrowdRange, 1e-9);
            Assert.AreEqual(1, settings.CrowdWindow, 1e-9);
        }

        [Test]
        public void ACrowdTableOfOneMultipliesNothing()
        {
            var settings = new HuntSettings { CrowdFactors = new double[] { 1 } };
            Assert.AreEqual(1, settings.Crowd(5), 1e-9);
            settings.CrowdFactors = null;
            Assert.AreEqual(1, settings.Crowd(5), 1e-9);
        }

        [Test]
        public void WithoutAGhostNothingHappens()
        {
            var empty = new MatchRules(new RulesSettings(2, 3, 1.5), ItemKind.Gasoline);
            empty.AddContainer(Box);
            empty.AddExplorer(Explorer);
            empty.AdvanceTo(10);
            empty.GainEnergy(100);
            empty.AdvanceTo(500);
            Assert.AreEqual(0, empty.Energy, 1e-9);
            Assert.IsFalse(empty.CanHunt);
            Assert.IsFalse(empty.Damage(Explorer, 10));
        }
    }
}
