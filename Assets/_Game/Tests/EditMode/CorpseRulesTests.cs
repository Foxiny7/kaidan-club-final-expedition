using System.Linq;
using HakoOnna.Rules;
using NUnit.Framework;

namespace HakoOnna.Tests
{
    // Rework 2.5: the yamabushi's body holds the house plan and one or two of tonic, omamori and batteries (the user,
    // 2026-12-04; before that 1–3 of the pool and no plan), which fall onto the floor the first time an explorer goes
    // through him (2026-12-03); she never hides in him.
    public sealed class CorpseRulesTests
    {
        private const int Ghost = 1, Explorer = 2, Other = 3, Box = 10;
        private const int Corpse = MatchRules.CorpseId;

        private MatchRules rules;
        private MatchRules.Player explorer;
        private double now;

        [SetUp]
        public void SetUp()
        {
            rules = new MatchRules(new RulesSettings(2, 3, 1.5), ItemKind.Gasoline);
            rules.AddContainer(Box);
            rules.AddCorpse(ItemKind.Tonic, ItemKind.Batteries);
            explorer = rules.AddExplorer(Explorer);
            rules.AddExplorer(Other);
            rules.PlaceHakoOnna(Ghost, Box);
            now = 1000;
            rules.AdvanceTo(now);
        }

        [Test]
        public void SheNeverHidesInTheBody()
        {
            Assert.IsFalse(rules.CanHideIn(Corpse));
            Assert.IsFalse(rules.TryTransfer(Ghost, Corpse));
            var fresh = new MatchRules(new RulesSettings(2, 3, 1.5), ItemKind.Gasoline);
            fresh.AddCorpse();
            Assert.Throws<System.InvalidOperationException>(() => fresh.PlaceHakoOnna(Ghost, Corpse));
        }

        // The user 2026-12-03: no search view on him; E throws what lies on him onto the floor, once.
        [Test]
        public void TheBodyIsNotSearchedButEmptiedOntoTheFloorOnce()
        {
            Assert.IsFalse(rules.BeginSearch(Explorer, Corpse), "he is no container to search");
            Assert.IsFalse(rules.CorpseSpilled);
            CollectionAssert.IsEmpty(rules.SpillCorpse(Ghost), "only a living explorer goes through him");
            Assert.IsFalse(rules.CorpseSpilled);
            CollectionAssert.AreEqual(new[] { ItemKind.Tonic, ItemKind.Batteries }, rules.SpillCorpse(Explorer));
            Assert.IsTrue(rules.CorpseSpilled);
            Assert.That(rules.ContainerItems(Corpse).All(item => !item.HasValue), "nothing is left on him");
            CollectionAssert.IsEmpty(rules.SpillCorpse(Other), "the second one finds nothing");
            Assert.AreEqual(Role.Explorer, explorer.Role, "nobody is taken at the body");
            Assert.AreEqual(0, explorer.CountOf(ItemKind.Tonic) + explorer.CountOf(ItemKind.Batteries),
                "the things go to the floor, not the bag");
        }

        // The user, 2026-12-04: he always carries the house plan, and 2–3 things in all.
        [Test]
        public void TheBodyAlwaysHoldsThePlanAndOneOrTwoOfThePool()
        {
            Assert.AreEqual(2, MatchRules.CorpseMin);
            Assert.AreEqual(3, MatchRules.CorpseMax);
            var random = new System.Random(7);
            var counts = new int[MatchRules.CorpseMax + 1];
            for (int i = 0; i < 3000; i++)
            {
                var items = MatchRules.RollCorpse(random);
                Assert.That(items.Length, Is.InRange(2, 3));
                Assert.AreEqual(ItemKind.Map, items[0], "the plan, every time");
                Assert.AreEqual(1, items.Count(kind => kind == ItemKind.Map), "one plan only");
                Assert.That(items.Skip(1).All(kind => MatchRules.CorpsePool.Contains(kind)), "the rest from the pool");
                counts[items.Length]++;
            }
            for (int n = 2; n <= 3; n++)
                Assert.That(counts[n], Is.InRange(1350, 1650), "evenly 2–3");
            CollectionAssert.AreEquivalent(new[] { ItemKind.Tonic, ItemKind.Omamori, ItemKind.Batteries }, MatchRules.CorpsePool);
        }

        // The plan falls onto the floor with the rest; whoever picks it up gives the whole team the map and fills no
        // place with it, exactly as taking it out of a container did.
        [Test]
        public void ThePlanOffTheBodyIsTheTeamsOncePickedUp()
        {
            var fresh = new MatchRules(new RulesSettings(2, 3, 1.5), ItemKind.Gasoline);
            fresh.AddCorpse(MatchRules.RollCorpse(new System.Random(11)));
            var finder = fresh.AddExplorer(Explorer);
            fresh.AddExplorer(Other);
            fresh.AdvanceTo(0);
            var spilled = fresh.SpillCorpse(Other);
            Assert.That(spilled.Length, Is.InRange(2, 3));
            Assert.AreEqual(ItemKind.Map, spilled[0]);
            Assert.IsFalse(fresh.TeamHasMap, "on the floor it is nobody's yet");
            Assert.AreEqual(MatchRules.Absorbed, finder.Receive(spilled[0], 0));
            Assert.IsTrue(fresh.TeamHasMap);
            Assert.IsFalse(finder.Has(ItemKind.Map), "it takes no place in the bag");
            Assert.AreEqual(0, fresh.CountInHouse(ItemKind.Map));
        }
    }
}
