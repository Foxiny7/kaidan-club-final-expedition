using HakoOnna.Rules;
using NUnit.Framework;

namespace HakoOnna.Tests
{
    // Her rating on the results page (MatchRules.Outcome.cs; the user, 2026-12-05: “游戏结算新增一个郁子的评价”, plan
    // answered “都按建议做”): the outcome only, those who left the match not counted.
    public sealed class GhostRatingTests
    {
        private const int Ghost = 1, Box = 0;

        private MatchRules rules;
        private double now;

        private void Match(params int[] explorers)
        {
            rules = new MatchRules(new RulesSettings(2, 3, 1.5), ItemKind.Gasoline);
            rules.AddContainer(Box);
            foreach (int id in explorers) rules.AddExplorer(id);
            rules.PlaceHakoOnna(Ghost, Box);
            rules.AdvanceTo(now = 0);
        }

        // Opens the container she hides in and is taken.
        private void Take(int id)
        {
            Assert.IsTrue(rules.BeginSearch(id, Box), "search by " + id);
            rules.AdvanceTo(now += 60);
            Assert.AreEqual(Fate.Taken, rules.FateOf(id), "taken: " + id);
        }

        private void Out(int id) => Assert.IsTrue(rules.Escape(id), "out of the gate: " + id);

        [Test]
        public void EveryoneTakenIsS()
        {
            Match(2, 3, 4, 5);
            foreach (int id in new[] { 2, 3, 4, 5 }) Take(id);
            Assert.AreEqual(Ending.Taken, rules.Ending);
            Assert.AreEqual(4, rules.GhostTaken);
            Assert.AreEqual(4, rules.GhostCounted);
            Assert.AreEqual(Rating.S, rules.GhostRating);
        }

        [Test]
        public void HalfOrMoreTakenIsA()
        {
            Match(2, 3, 4, 5);
            Take(2);
            Take(3);
            Out(4);
            Out(5);
            Assert.AreEqual(Ending.Escape, rules.Ending);
            Assert.AreEqual(Rating.A, rules.GhostRating, "2 of 4");
            Match(2, 3, 4);
            Take(2);
            Take(3);
            Out(4);
            Assert.AreEqual(Rating.A, rules.GhostRating, "2 of 3");
        }

        [Test]
        public void SomeTakenIsB()
        {
            Match(2, 3, 4, 5);
            Take(2);
            Out(3);
            Out(4);
            Out(5);
            Assert.AreEqual(1, rules.GhostTaken);
            Assert.AreEqual(Rating.B, rules.GhostRating, "1 of 4");
        }

        [Test]
        public void NobodyTakenIsC()
        {
            Match(2, 3);
            Out(2);
            Out(3);
            Assert.AreEqual(Ending.Escape, rules.Ending);
            Assert.AreEqual(0, rules.GhostTaken);
            Assert.AreEqual(Rating.C, rules.GhostRating);
        }

        [Test]
        public void EndedByTheTeamIsCOrD()
        {
            Match(2, 3, 4, 5);
            Take(2);
            Take(3);
            Assert.IsTrue(rules.DeclareWin(Ending.Seal, 4));
            Assert.AreEqual(Rating.C, rules.GhostRating, "sealed, 2 of 4 taken");
            Match(2, 3, 4, 5);
            Take(2);
            Assert.IsTrue(rules.DeclareWin(Ending.Burn));
            Assert.AreEqual(Rating.D, rules.GhostRating, "burned, 1 of 4 taken");
            Match(2, 3);
            Assert.IsTrue(rules.DeclareWin(Ending.Kill, 2));
            Assert.AreEqual(Rating.D, rules.GhostRating, "slain, nobody taken");
        }

        [Test]
        public void ThoseWhoLeftAreNotCounted()
        {
            Match(2, 3, 4);
            rules.RemoveExplorer(4);
            Assert.AreEqual(Fate.Left, rules.FateOf(4));
            Take(2);
            Take(3);
            Assert.AreEqual(2, rules.GhostCounted);
            Assert.AreEqual(Rating.S, rules.GhostRating, "both who stayed were taken (2 of 3 with the one who left: A)");
        }
    }
}
