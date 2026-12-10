using System;
using HakoOnna.Rules;
using NUnit.Framework;

namespace HakoOnna.Tests
{
    // Freeing oneself at the container she hides in (MatchRules.OpenRescue.cs; the user, 2026-12-04: one key within
    // 1.5 seconds).
    public sealed class OpenRescueRulesTests
    {
        private const int Ghost = 1, Explorer = 2, Other = 3, Box = 0, Elsewhere = 1;

        private MatchRules rules;
        private MatchRules.Player explorer, other;
        private MatchRules.Container box;
        private double clock;

        [SetUp]
        public void SetUp()
        {
            rules = new MatchRules(new RulesSettings(2, 3, 1.5), ItemKind.Gasoline);
            box = rules.AddContainer(Box);
            rules.AddContainer(Elsewhere);
            explorer = rules.AddExplorer(Explorer);
            other = rules.AddExplorer(Other);
            rules.PlaceHakoOnna(Ghost, Box);
            clock = 0;
            rules.AdvanceTo(clock);
        }

        private void Wait(double seconds) => rules.AdvanceTo(clock += seconds);

        private static void Give(MatchRules.Player player, ItemKind kind) =>
            Assert.GreaterOrEqual(player.Receive(kind, 1), 0, kind.ToString());

        // The search runs its two seconds on her container; the key is drawn as the game draws it.
        private int OpenHers(int playerId = Explorer)
        {
            Assert.IsTrue(rules.BeginSearch(playerId, Box));
            Wait(2);
            return rules.OfferOpenRescue(playerId, new Random(7));
        }

        private void AssertTaken(MatchRules.Player player, int playerId)
        {
            Assert.AreEqual(Role.Spectator, player.Role);
            Assert.AreEqual(Fate.Taken, rules.FateOf(playerId));
            Assert.AreEqual(-1, rules.OpenGrabVictim);
            Assert.IsNull(box.SearcherId);
            Assert.IsFalse(box.IsOpen);
            Assert.IsFalse(box.Caught);
            Assert.AreEqual(Box, rules.HakoOnnaContainer, "she stays where she is");
        }

        [Test]
        public void TheRightKeyInTimeFreesThemAndSpendsTheCharm()
        {
            Give(explorer, ItemKind.Omamori);
            Give(explorer, ItemKind.Ofuda);
            Assert.AreEqual(-1, rules.OfferOpenRescue(Explorer, new Random(7)), "nothing is awaited yet");
            int key = OpenHers();
            Assert.That(key, Is.InRange(0, 3));
            Assert.AreEqual(Role.Explorer, explorer.Role, "not taken yet");
            Assert.IsTrue(rules.OpenGrabPending(Explorer));
            Assert.IsFalse(rules.OpenGrabPending(Other));
            Assert.AreEqual(Explorer, rules.OpenGrabVictim);
            Assert.IsTrue(box.Caught);
            Assert.IsFalse(box.IsOpen, "nothing in it can be taken");
            Assert.AreEqual(-1, rules.OfferOpenRescue(Explorer, new Random(8)), "one key");
            Assert.AreEqual(-1, rules.OfferOpenRescue(Other, new Random(8)));
            Wait(.8);
            Assert.IsFalse(rules.PressOpenRescue(Other, key), "not the one she has");
            Assert.IsTrue(rules.OpenGrabPending(Explorer));
            Assert.IsTrue(rules.PressOpenRescue(Explorer, key));
            Assert.AreEqual(Role.Explorer, explorer.Role);
            Assert.AreEqual(Fate.Alive, rules.FateOf(Explorer));
            Assert.IsFalse(explorer.Has(ItemKind.Omamori), "the charm is spent");
            Assert.IsTrue(explorer.Has(ItemKind.Ofuda), "the talisman is kept for the route");
            Assert.IsFalse(rules.OpenGrabPending(Explorer));
            Assert.AreEqual(-1, rules.OpenGrabVictim);
            Assert.IsNull(box.SearcherId, "the search is over");
            Assert.IsFalse(box.IsOpen, "the container is shut");
            Assert.IsFalse(box.Caught);
            Assert.AreEqual(Box, rules.HakoOnnaContainer, "she stays where she is");
            Assert.IsFalse(rules.PressOpenRescue(Explorer, key), "nothing is awaited any more");
            Wait(5);
            Assert.AreEqual(Role.Explorer, explorer.Role);
            Assert.IsTrue(rules.BeginSearch(Explorer, Elsewhere), "free to go on");
        }

        [Test]
        public void WithoutACharmATalismanIsSpent()
        {
            Give(explorer, ItemKind.Ofuda);
            int key = OpenHers();
            Assert.IsTrue(rules.PressOpenRescue(Explorer, key));
            Assert.IsFalse(explorer.Has(ItemKind.Ofuda));
            Assert.AreEqual(Role.Explorer, explorer.Role);
        }

        [Test]
        public void AWrongKeyTakesThemAtOnce()
        {
            Give(explorer, ItemKind.Omamori);
            int key = OpenHers();
            Wait(.5);
            Assert.IsFalse(rules.PressOpenRescue(Explorer, (key + 1) % 4));
            AssertTaken(explorer, Explorer);
            Assert.IsFalse(explorer.Has(ItemKind.Omamori), "what they carried is gone with them");
            Assert.IsFalse(rules.PressOpenRescue(Explorer, key), "one try");
            Assert.AreEqual(Role.Spectator, explorer.Role);
        }

        [Test]
        public void TheTimeRunningOutTakesThem()
        {
            Give(explorer, ItemKind.Omamori);
            OpenHers();
            // .9 s (the user, 2026-12-09: 60 % of 1.5 s) and the grace of .25 s.
            Wait(1.14);
            Assert.AreEqual(Role.Explorer, explorer.Role);
            Assert.IsTrue(rules.OpenGrabPending(Explorer));
            Wait(.02);
            AssertTaken(explorer, Explorer);
        }

        [Test]
        public void AKeyNeverDrawnIsNeverRight()
        {
            Give(explorer, ItemKind.Omamori);
            Assert.IsTrue(rules.BeginSearch(Explorer, Box));
            Wait(2);
            for (int key = 0; key < 4; key++) Assert.IsFalse(rules.PressOpenRescue(Explorer, key));
            Assert.AreEqual(Role.Explorer, explorer.Role, "a press before the key is shown does nothing");
            Assert.IsTrue(explorer.Has(ItemKind.Omamori));
            Wait(1.16);
            AssertTaken(explorer, Explorer);
        }

        [Test]
        public void WithNothingToFreeOneselfWithThereIsNoWait()
        {
            Assert.AreEqual(-1, OpenHers());
            AssertTaken(explorer, Explorer);
        }

        [Test]
        public void WithTheSwitchOffAnyoneGetsTheKeyAndNothingIsSpent()
        {
            rules.Items = new ItemSettings { OpenRescueNeedsCharm = false };
            Give(other, ItemKind.Omamori);
            // Without anything in the bag.
            int key = OpenHers();
            Assert.That(key, Is.InRange(0, 3));
            Assert.IsTrue(rules.PressOpenRescue(Explorer, key));
            Assert.AreEqual(Role.Explorer, explorer.Role);
            // With a charm: it is kept.
            key = OpenHers(Other);
            Assert.IsTrue(rules.PressOpenRescue(Other, key));
            Assert.IsTrue(other.Has(ItemKind.Omamori));
            // A wrong key still takes them.
            key = OpenHers();
            Assert.IsFalse(rules.PressOpenRescue(Explorer, (key + 1) % 4));
            AssertTaken(explorer, Explorer);
        }

        [Test]
        public void SheCanNeitherMoveNorHuntMeanwhile()
        {
            Give(explorer, ItemKind.Omamori);
            rules.GainEnergy(1000);
            Assert.IsTrue(rules.BeginSearch(Explorer, Box));
            Wait(1.9);
            Assert.IsTrue(rules.CanHunt, "while the search runs she may still come out");
            Wait(.1);
            int key = rules.OfferOpenRescue(Explorer, new Random(7));
            Assert.IsFalse(rules.CanHunt);
            Assert.IsFalse(rules.StartHunt(Ghost));
            Assert.IsFalse(rules.TryTransfer(Ghost, Elsewhere));
            Assert.AreEqual(HuntPhase.Hidden, rules.Phase);
            Assert.AreEqual(Box, rules.HakoOnnaContainer);
            Assert.IsTrue(rules.PressOpenRescue(Explorer, key));
            Assert.IsTrue(rules.CanHunt, "free again once it is settled");
            Assert.IsTrue(rules.TryTransfer(Ghost, Elsewhere));
        }

        [Test]
        public void TheContainerIsBusyAndTheExplorerCannotLetGoMeanwhile()
        {
            Give(explorer, ItemKind.Omamori);
            Give(explorer, ItemKind.Tonic);
            Give(other, ItemKind.Ofuda);
            Give(other, ItemKind.BoxKey);
            OpenHers();
            Assert.IsFalse(rules.ReserveSearch(Other, Box));
            Assert.IsFalse(rules.BeginSearch(Other, Box));
            Assert.IsFalse(rules.BeginUnlock(Other, Box));
            Assert.AreEqual(OfudaResult.Rejected, rules.StickOfuda(Other, Box), "no talisman on it now");
            Assert.IsTrue(other.Has(ItemKind.Ofuda));
            Assert.IsFalse(rules.EndSearch(Explorer, Box), "no closing it");
            Assert.IsFalse(rules.DrinkTonic(Explorer), "nothing from the bag");
            Assert.IsFalse(explorer.TryDrop(0, out _));
            Assert.IsFalse(rules.BeginSearch(Explorer, Elsewhere));
            Assert.IsFalse(rules.ExchangeWithContainer(Explorer, Box, 0, false), "it is not open to them");
            Assert.IsTrue(rules.OpenGrabPending(Explorer));
            Assert.AreEqual(Explorer, box.SearcherId);
        }

        [Test]
        public void AnExplorerWhoIsGoneLeavesNothingBehind()
        {
            Give(explorer, ItemKind.Omamori);
            rules.GainEnergy(1000);
            OpenHers();
            rules.RemoveExplorer(Explorer);
            Assert.AreEqual(Fate.Left, rules.FateOf(Explorer));
            Assert.AreEqual(-1, rules.OpenGrabVictim);
            Assert.IsFalse(rules.OpenGrabPending(Explorer));
            Assert.IsNull(box.SearcherId);
            Assert.IsFalse(box.Caught);
            Assert.IsFalse(box.IsOpen);
            Assert.IsTrue(rules.CanHunt);
            Wait(5);
            Assert.AreEqual(Fate.Left, rules.FateOf(Explorer), "nobody is taken afterwards");
            // The container is hers as before: the next one to open it without a charm is taken on the spot.
            Assert.AreEqual(-1, OpenHers(Other));
            AssertTaken(other, Other);
        }

        [Test]
        public void AMatchWonMeanwhileTakesNobody()
        {
            Give(explorer, ItemKind.Omamori);
            int key = OpenHers();
            Assert.IsTrue(rules.DeclareWin(Ending.Kill, Other));
            Assert.IsFalse(rules.PressOpenRescue(Explorer, (key + 1) % 4), "a wrong key after the end changes nothing");
            Assert.AreEqual(Role.Explorer, explorer.Role);
            Wait(3);
            Assert.AreEqual(Role.Explorer, explorer.Role);
            Assert.AreEqual(Fate.Alive, rules.FateOf(Explorer));
            Assert.IsTrue(explorer.Has(ItemKind.Omamori), "nothing was spent");
            Assert.IsNull(box.SearcherId);
            Assert.IsFalse(box.Caught);
            Assert.AreEqual(-1, rules.OpenGrabVictim);
        }

        // The lit fire takes her out of any container at once (MatchRules.FinalHunt.cs): whoever was at hers finds it
        // empty, as in any hunt.
        [Test]
        public void TheFinalHuntTakesHerOutAndTheContainerOpensEmpty()
        {
            Give(explorer, ItemKind.Omamori);
            Give(other, ItemKind.Remains);
            Give(other, ItemKind.Firewood);
            Give(other, ItemKind.Gasoline);
            Give(other, ItemKind.Matches);
            int key = OpenHers();
            for (int i = 0; i < 4; i++) Assert.IsTrue(rules.FeedFire(Other));
            Assert.IsTrue(rules.FinalHunt);
            Assert.IsNull(rules.HakoOnnaContainer);
            Assert.AreEqual(-1, rules.OpenGrabVictim);
            Assert.IsFalse(rules.OpenGrabPending(Explorer));
            Assert.IsFalse(rules.PressOpenRescue(Explorer, key), "nothing is awaited any more");
            Wait(.1);
            Assert.AreEqual(Role.Explorer, explorer.Role);
            Assert.IsTrue(explorer.Has(ItemKind.Omamori), "nothing was spent");
            Assert.IsTrue(box.IsOpen);
            Assert.IsFalse(box.Caught);
            Assert.IsTrue(rules.EndSearch(Explorer, Box));
        }

        // The hunt's own row is another matter and is not touched by any of this (ItemRulesTests).
        [Test]
        public void TheHuntsRowIsNotOfferedAtHerContainer()
        {
            Give(explorer, ItemKind.Omamori);
            OpenHers();
            Assert.IsNull(rules.OfferSelfRescue(new Random(1)));
            Assert.AreEqual(-1, rules.PressSelfRescue(Explorer, 0));
            Assert.IsTrue(rules.OpenGrabPending(Explorer));
        }
    }
}
