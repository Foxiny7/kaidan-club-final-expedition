using HakoOnna.Rules;
using NUnit.Framework;

namespace HakoOnna.Tests
{
    // Whose microphone goes where (MatchRules.Voice.cs). The user, 2026-12-04: “另外死亡之后死者可以交流” — the taken
    // talk to each other; the living never hear them; those out of the gate stay out of the voice. The user,
    // 2026-12-05: “现在死者能和郁子对话” — she is on the dead's channel: she and the dead hear each other, the living
    // hear neither, and none of it feeds her energy.
    public sealed class VoiceRulesTests
    {
        private const int Ghost = 1, Alive = 2, Mate = 3, DeadOne = 4, DeadTwo = 5, Escaped = 6, Gone = 7, Box = 0;

        private MatchRules rules;
        private double now;

        [SetUp]
        public void SetUp()
        {
            rules = new MatchRules(new RulesSettings(2, 3, 1.5), ItemKind.Gasoline);
            rules.AddContainer(Box);
            foreach (int id in new[] { Alive, Mate, DeadOne, DeadTwo, Escaped, Gone }) rules.AddExplorer(id);
            rules.PlaceHakoOnna(Ghost, Box);
            rules.AdvanceTo(now = 0);
            Take(DeadOne);
            Take(DeadTwo);
            Assert.IsTrue(rules.Escape(Escaped));
            rules.RemoveExplorer(Gone);
            Assert.AreEqual(Fate.Alive, rules.FateOf(Alive));
            Assert.AreEqual(Fate.Alive, rules.FateOf(Mate));
            Assert.AreEqual(Fate.Escaped, rules.FateOf(Escaped));
            Assert.AreEqual(Fate.Left, rules.FateOf(Gone));
        }

        // Opens the container she hides in and is taken.
        private void Take(int id)
        {
            Assert.IsTrue(rules.BeginSearch(id, Box), "search by " + id);
            rules.AdvanceTo(now += 60);
            Assert.AreEqual(Fate.Taken, rules.FateOf(id), "taken: " + id);
        }

        [Test]
        public void EachFateHasItsChannel()
        {
            Assert.AreEqual(VoiceChannel.Living, rules.VoiceOf(Alive));
            Assert.AreEqual(VoiceChannel.Dead, rules.VoiceOf(DeadOne));
            Assert.AreEqual(VoiceChannel.None, rules.VoiceOf(Escaped), "out of the gate: no voice at all");
            Assert.AreEqual(VoiceChannel.None, rules.VoiceOf(Gone));
            Assert.AreEqual(VoiceChannel.Dead, rules.VoiceOf(Ghost), "in a match her microphone goes to the dead");
            Assert.AreEqual(VoiceChannel.None, rules.VoiceOf(99), "nobody the match knows");
        }

        [Test]
        public void TheDeadHearEachOther()
        {
            Assert.IsTrue(rules.VoiceReaches(DeadOne, DeadTwo));
            Assert.IsTrue(rules.VoiceReaches(DeadTwo, DeadOne));
            Assert.IsFalse(rules.VoiceReaches(DeadOne, DeadOne), "nobody is sent their own voice");
        }

        [Test]
        public void TheLivingNeverHearTheDead()
        {
            Assert.IsFalse(rules.VoiceReaches(DeadOne, Alive));
            Assert.IsFalse(rules.VoiceReaches(DeadOne, Mate));
            Assert.IsFalse(rules.VoiceReaches(DeadTwo, Alive));
        }

        [Test]
        public void SheAndTheDeadHearEachOther()
        {
            Assert.IsTrue(rules.VoiceReaches(DeadOne, Ghost), "she hears the dead");
            Assert.IsTrue(rules.VoiceReaches(DeadTwo, Ghost));
            Assert.IsTrue(rules.VoiceReaches(Ghost, DeadOne), "the dead hear her");
            Assert.IsTrue(rules.VoiceReaches(Ghost, DeadTwo));
            Assert.IsFalse(rules.VoiceReaches(Ghost, Ghost), "nobody is sent their own voice");
        }

        [Test]
        public void TheLivingNeverHearHer()
        {
            Assert.IsFalse(rules.VoiceReaches(Ghost, Alive));
            Assert.IsFalse(rules.VoiceReaches(Ghost, Mate));
            Assert.IsFalse(rules.VoiceReaches(Ghost, Escaped), "nor those out of the gate");
            Assert.IsFalse(rules.VoiceReaches(Ghost, Gone));
            Assert.IsFalse(rules.VoiceReaches(Ghost, 99));
        }

        [Test]
        public void TheDeadAndHerTalkingGiveNoEnergy()
        {
            Assert.AreEqual(0, rules.VoiceEnergy(DeadOne, 10), 1e-12, "the dead make no sound in the house");
            Assert.AreEqual(0, rules.VoiceEnergy(Escaped, 10), 1e-12);
            Assert.AreEqual(0, rules.VoiceEnergy(Ghost, 10), 1e-12, "nor does she, talking to them");
            Assert.AreEqual(rules.Hunt.VoicePerSecond * 10, rules.VoiceEnergy(Alive, 10), 1e-12, "the living's talking feeds her as before");
            Assert.AreEqual(0, rules.VoiceEnergy(Alive, -1), 1e-12);
        }

        [Test]
        public void TheLivingAreHeardAsBefore()
        {
            Assert.IsTrue(rules.VoiceReaches(Alive, Mate), "the living hear each other (the server checks the distance)");
            Assert.IsTrue(rules.VoiceReaches(Alive, Ghost), "she hears them");
            Assert.IsTrue(rules.VoiceReaches(Alive, DeadOne), "the dead hear the house through the teammate they watch");
            Assert.IsFalse(rules.VoiceReaches(Alive, Alive));
        }

        [Test]
        public void ThoseOutOfTheGateNeitherTalkNorHear()
        {
            foreach (int other in new[] { Alive, DeadOne, Ghost, Gone })
            {
                Assert.IsFalse(rules.VoiceReaches(Escaped, other), "from the escaped to " + other);
                Assert.IsFalse(rules.VoiceReaches(Gone, other == Gone ? Alive : other), "from the gone");
            }
            Assert.IsFalse(rules.VoiceReaches(Alive, Escaped), "the escaped do not hear the living");
            Assert.IsFalse(rules.VoiceReaches(DeadOne, Escaped), "nor the dead");
            Assert.IsFalse(rules.VoiceReaches(Alive, Gone));
            Assert.IsFalse(rules.VoiceReaches(Alive, 99), "nor anybody the match does not know");
        }

        [Test]
        public void ATakenExplorerChangesChannelAtOnce()
        {
            Assert.IsFalse(rules.VoiceReaches(Mate, Alive) && rules.VoiceOf(Mate) != VoiceChannel.Living);
            Take(Mate);
            Assert.AreEqual(VoiceChannel.Dead, rules.VoiceOf(Mate));
            Assert.IsFalse(rules.VoiceReaches(Mate, Alive), "no last words to the living");
            Assert.IsTrue(rules.VoiceReaches(Mate, DeadOne));
            Assert.IsTrue(rules.VoiceReaches(DeadOne, Mate));
        }
    }
}
