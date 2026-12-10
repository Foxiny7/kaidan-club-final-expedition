using System.Collections.Generic;
using System.Linq;
using HakoOnna.Rules;
using NUnit.Framework;

namespace HakoOnna.Tests
{
    // Explorers' health, her claw and healing (MatchRules.Health.cs, MatchRules.Healing.cs; the user, 2026-12-09:
    // 100 for everyone, a bandage gives 40, the first-aid kit all of it, on oneself or a teammate).
    public sealed class HealthRulesTests
    {
        private const int Ghost = 1, Explorer = 2, Mate = 3, Box = 10, Spare = 20;

        private MatchRules rules;
        private MatchRules.Player explorer, mate;
        private List<MatchRules.DeathDrop> deaths;
        private double now;

        [SetUp]
        public void SetUp()
        {
            rules = new MatchRules(new RulesSettings(2, 3, 1.5), ItemKind.Gasoline);
            rules.AddContainer(Box);
            rules.AddContainer(Spare);
            explorer = rules.AddExplorer(Explorer);
            mate = rules.AddExplorer(Mate);
            rules.PlaceHakoOnna(Ghost, Box);
            deaths = new List<MatchRules.DeathDrop>();
            rules.Died = deaths.Add;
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

        [Test]
        public void EveryoneStartsAtAHundred()
        {
            Assert.AreEqual(100, MatchRules.MaxHealth);
            Assert.AreEqual(100, rules.Health(Explorer));
            Assert.AreEqual(100, rules.Health(Mate));
            Assert.AreEqual(0, rules.Health(Ghost), "she has no health of this kind");
            Assert.AreEqual(0, rules.Health(99));
        }

        [Test]
        public void AWoundTakesHealthAndNothingComesBackByItself()
        {
            Assert.AreEqual(HurtOutcome.Hurt, rules.Hurt(Explorer, 30));
            Assert.AreEqual(70, rules.Health(Explorer));
            Wait(600);
            Assert.AreEqual(70, rules.Health(Explorer));
            Assert.AreEqual(HurtOutcome.None, rules.Hurt(Explorer, 0));
            Assert.AreEqual(HurtOutcome.None, rules.Hurt(Explorer, -5));
            Assert.AreEqual(HurtOutcome.None, rules.Hurt(Ghost, 30));
        }

        [Test]
        public void AtNoneTheyDieWhereTheyStandAndEverythingFallsOnTheFloor()
        {
            explorer.Receive(ItemKind.GateKey, 1);
            explorer.Receive(ItemKind.Matches, 1);
            Assert.AreEqual(HurtOutcome.Hurt, rules.Hurt(Explorer, 99));
            Assert.AreEqual(HurtOutcome.Killed, rules.Hurt(Explorer, 5));
            Assert.AreEqual(0, rules.Health(Explorer));
            Assert.AreEqual(Fate.Taken, rules.FateOf(Explorer));
            Assert.AreEqual(Role.Spectator, explorer.Role);
            Assert.IsTrue(rules.DiedOfWounds(Explorer));
            Assert.IsFalse(rules.DiedOfWounds(Mate));
            Assert.AreEqual(1, rules.Killed);
            Assert.AreEqual(Explorer, rules.LastKilled);
            Assert.AreEqual(0, rules.Executions, "not an execution");
            Assert.AreEqual(1, deaths.Count);
            var drop = deaths[0];
            CollectionAssert.AreEquivalent(new[] { ItemKind.GateKey, ItemKind.Matches, ItemKind.Flashlight }, drop.Floor);
            Assert.IsEmpty(drop.Stored);
            Assert.AreEqual(HurtOutcome.None, rules.Hurt(Explorer, 10), "dead already");
        }

        [Test]
        public void DyingOfWoundsAtHerContainerStillLeavesEverythingOnTheFloor()
        {
            explorer.Receive(ItemKind.Kama, 1);
            Assert.IsTrue(rules.BeginSearch(Explorer, Box));
            Assert.AreEqual(HurtOutcome.Killed, rules.Hurt(Explorer, 100));
            CollectionAssert.Contains(deaths[0].Floor, ItemKind.Kama);
            Assert.IsEmpty(deaths[0].Stored);
        }

        [Test]
        public void OneSheHoldsIsHersAndNotWounded()
        {
            Out();
            Assert.IsTrue(rules.Grab(Ghost, Explorer));
            Assert.AreEqual(HurtOutcome.None, rules.Hurt(Explorer, 50));
            Assert.AreEqual(100, rules.Health(Explorer));
        }

        [Test]
        public void TheClawSwingsOnlyOnTheHuntAndOnceASecond()
        {
            Assert.IsFalse(rules.BeginClaw(), "hidden");
            Out();
            Assert.IsTrue(rules.BeginClaw());
            Assert.IsFalse(rules.BeginClaw(), "too soon");
            Wait(.5);
            Assert.IsFalse(rules.CanClaw);
            Wait(.5);
            Assert.IsTrue(rules.BeginClaw());
            Wait(1);
            Assert.IsTrue(rules.Grab(Ghost, Mate));
            Assert.IsFalse(rules.CanClaw, "not while holding someone");
        }

        [Test]
        public void FiveClawsKillAndTheHuntGoesOn()
        {
            Out();
            for (int i = 0; i < 4; i++) Assert.AreEqual(HurtOutcome.Hurt, rules.Hurt(Explorer, rules.ClawDamage));
            Assert.AreEqual(20, rules.Health(Explorer));
            Assert.AreEqual(HurtOutcome.Killed, rules.Hurt(Explorer, rules.ClawDamage));
            Assert.AreEqual(HuntPhase.Hunting, rules.Phase);
        }

        // The user, 2026-12-10: “爪击直加后摇 移速不要减半”.
        [Test]
        public void AfterASwingSheCannotPounceUntilTheClawIsReadyAgain()
        {
            Out();
            Assert.IsFalse(rules.ClawRecovering);
            Assert.IsTrue(rules.BeginClaw());
            Assert.IsTrue(rules.ClawRecovering);
            Assert.IsFalse(rules.Grab(Ghost, Explorer), "in the swing");
            Wait(rules.ClawCooldownSeconds * .9);
            Assert.IsTrue(rules.ClawRecovering);
            Assert.IsFalse(rules.Grab(Ghost, Explorer), "in the recovery");
            Assert.AreEqual(1, rules.HuntSpeedFactor, 1e-9, "her speed is untouched");
            Wait(rules.ClawCooldownSeconds * .1);
            Assert.IsFalse(rules.ClawRecovering);
            Assert.IsTrue(rules.Grab(Ghost, Explorer));
        }

        // The user, 2026-12-10: “处决改成每秒造成当前生命值的伤害，没处决成功可以爪击补刀这种玩法”.
        [Test]
        public void TheHoldTakesTheirHealthEvenlyAndTheExecutionTheLast()
        {
            Out();
            Assert.IsTrue(rules.Grab(Ghost, Explorer));
            Wait(rules.Hunt.ExecuteSeconds / 2);
            Assert.AreEqual(50, rules.Health(Explorer));
            Wait(rules.Hunt.ExecuteSeconds / 2 - .01);
            Assert.AreEqual(1, rules.Health(Explorer), "the last point goes with the execution");
            Assert.AreEqual(Fate.Alive, rules.FateOf(Explorer));
            Wait(.02);
            Assert.AreEqual(Fate.Taken, rules.FateOf(Explorer));
            Assert.AreEqual(0, rules.Health(Explorer));
            Assert.AreEqual(1, rules.Executions);
            Assert.IsFalse(rules.DiedOfWounds(Explorer), "an execution");
        }

        [Test]
        public void AWoundedOneLosesLessASecondButDiesNoSooner()
        {
            rules.Hurt(Explorer, 40);
            Out();
            Assert.IsTrue(rules.Grab(Ghost, Explorer));
            Wait(rules.Hunt.ExecuteSeconds / 2);
            Assert.AreEqual(30, rules.Health(Explorer));
            Wait(rules.Hunt.ExecuteSeconds / 2 - .01);
            Assert.AreEqual(Fate.Alive, rules.FateOf(Explorer));
            Wait(.02);
            Assert.AreEqual(Fate.Taken, rules.FateOf(Explorer));
        }

        [Test]
        public void FreedOnTheWayTheyKeepWhatIsLeftAndHerClawCanFinishThem()
        {
            Out();
            Assert.IsTrue(rules.Grab(Ghost, Explorer));
            Wait(rules.Hunt.ExecuteSeconds / 2);
            Assert.AreEqual(Explorer, rules.Repel());   // the charm: she is thrown back and hunts on
            Assert.AreEqual(50, rules.Health(Explorer));
            Wait(rules.Hunt.ExecuteSeconds);
            Assert.AreEqual(50, rules.Health(Explorer), "nothing more once free");
            Assert.AreEqual(HurtOutcome.Hurt, rules.Hurt(Explorer, rules.ClawDamage));
            Assert.AreEqual(HurtOutcome.Hurt, rules.Hurt(Explorer, rules.ClawDamage));
            Assert.AreEqual(HurtOutcome.Killed, rules.Hurt(Explorer, rules.ClawDamage));
            Assert.IsTrue(rules.DiedOfWounds(Explorer));
        }

        [Test]
        public void ATeammatesTalismanLeavesThemWhatTheHoldHadNotTaken()
        {
            Out();
            Assert.IsTrue(rules.Grab(Ghost, Mate));
            Wait(1.5);
            Assert.AreEqual(Mate, rules.Repel(true));
            Assert.AreEqual(HuntPhase.Returning, rules.Phase);
            Assert.AreEqual(75, rules.Health(Mate));
        }

        [Test]
        public void ABandageGivesFortyAndTheKitEverything()
        {
            rules.Hurt(Explorer, 70);
            explorer.Receive(ItemKind.Bandage, 1);
            explorer.Receive(ItemKind.Bandage, 1);
            explorer.Receive(ItemKind.FirstAidKit, 1);
            Assert.AreEqual(3, rules.HealSeconds(ItemKind.Bandage), 1e-9);
            Assert.AreEqual(6, rules.HealSeconds(ItemKind.FirstAidKit), 1e-9);
            Assert.IsTrue(rules.CanHeal(Explorer, Explorer, ItemKind.Bandage));
            Assert.AreEqual(40, rules.FinishHeal(Explorer, Explorer, ItemKind.Bandage));
            Assert.AreEqual(70, rules.Health(Explorer));
            Assert.AreEqual(1, explorer.Inventory.Count(kind => kind == ItemKind.Bandage), "the two lay in one place");
            int place = explorer.Inventory.ToList().IndexOf(ItemKind.Bandage);
            Assert.AreEqual(1, explorer.Count(place));
            Assert.AreEqual(30, rules.FinishHeal(Explorer, Explorer, ItemKind.FirstAidKit));
            Assert.AreEqual(100, rules.Health(Explorer));
            Assert.IsFalse(explorer.Has(ItemKind.FirstAidKit));
            Assert.IsFalse(rules.CanHeal(Explorer, Explorer, ItemKind.Bandage), "full: nothing to do");
            Assert.AreEqual(0, rules.FinishHeal(Explorer, Explorer, ItemKind.Bandage));
            Assert.IsTrue(explorer.Has(ItemKind.Bandage), "nothing spent at full health");
        }

        [Test]
        public void ABandageNeverGivesPastTheMost()
        {
            rules.Hurt(Explorer, 10);
            explorer.Receive(ItemKind.Bandage, 1);
            Assert.AreEqual(10, rules.FinishHeal(Explorer, Explorer, ItemKind.Bandage));
            Assert.AreEqual(100, rules.Health(Explorer));
        }

        [Test]
        public void ATeammateIsHealedWithTheHealersBandage()
        {
            rules.Hurt(Mate, 50);
            explorer.Receive(ItemKind.Bandage, 1);
            Assert.IsFalse(rules.CanHeal(Mate, Mate, ItemKind.Bandage), "the teammate has none");
            Assert.IsTrue(rules.CanHeal(Explorer, Mate, ItemKind.Bandage));
            Assert.AreEqual(40, rules.FinishHeal(Explorer, Mate, ItemKind.Bandage));
            Assert.AreEqual(90, rules.Health(Mate));
            Assert.IsFalse(explorer.Has(ItemKind.Bandage));
        }

        [Test]
        public void NobodyIsHealedOnceDeadOrInHerHands()
        {
            explorer.Receive(ItemKind.Bandage, 1);
            rules.Hurt(Mate, 50);
            Out();
            Assert.IsTrue(rules.Grab(Ghost, Mate));
            Assert.IsFalse(rules.CanHeal(Explorer, Mate, ItemKind.Bandage), "she holds them");
            Wait(rules.Hunt.ExecuteSeconds);
            Assert.AreEqual(Fate.Taken, rules.FateOf(Mate));
            Assert.IsFalse(rules.CanHeal(Explorer, Mate, ItemKind.Bandage), "dead");
            Assert.IsFalse(rules.CanHeal(Explorer, Explorer, ItemKind.Tonic), "a tonic heals nothing");
        }

        [Test]
        public void OneBandageMoreThanExplorersAndOneOrTwoKits()
        {
            for (int explorers = 1; explorers <= 5; explorers++)
            {
                var items = ItemPlacement.ItemsFor(explorers);
                Assert.AreEqual(explorers + 1, items.Count(kind => kind == ItemKind.Bandage), explorers + " explorers");
                Assert.AreEqual(explorers >= 4 ? 2 : 1, items.Count(kind => kind == ItemKind.FirstAidKit), explorers + " explorers");
            }
            Assert.IsTrue(MatchRules.Stacks(ItemKind.Bandage));
            Assert.IsFalse(MatchRules.Stacks(ItemKind.FirstAidKit));
        }
    }
}
