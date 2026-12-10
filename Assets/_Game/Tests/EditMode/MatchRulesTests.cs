using HakoOnna.Rules;
using NUnit.Framework;

namespace HakoOnna.Tests
{
    public sealed class MatchRulesTests
    {
        private const int HakoOnnaId = 1;
        private const int ExplorerId = 2;
        private const int Source = 10;
        private const int Destination = 20;

        private MatchRules rules;
        private MatchRules.Player hakoOnna;
        private MatchRules.Player explorer;
        private MatchRules.Container source;
        private MatchRules.Container destination;

        [SetUp]
        public void SetUp()
        {
            rules = new MatchRules(new RulesSettings(2, 3), ItemKind.Gasoline);
            source = rules.AddContainer(Source, ItemKind.Diary);
            destination = rules.AddContainer(Destination);
            hakoOnna = rules.PlaceHakoOnna(HakoOnnaId, Source);
            explorer = rules.AddExplorer(ExplorerId, ItemKind.Gasoline, ItemKind.WhiteWoodenStake, ItemKind.GateKey);
        }

        [Test]
        public void GroundExchangeUsesAvailableSlotAndLeavesFullBagUntouched()
        {
            // Seven places (2026-12-04; V1.4 3.8 had six), the flashlight in the last of these.
            var full = rules.AddExplorer(8, ItemKind.Diary, ItemKind.GateKey, ItemKind.Remains, ItemKind.MaryDoll,
                ItemKind.Pliers, ItemKind.Tonic);
            Assert.That(full.Inventory[6], Is.EqualTo(ItemKind.Flashlight));
            Assert.That(full.Receive(ItemKind.Diary, 3), Is.EqualTo(-1));
            Assert.That(full.TryDrop(4, out var dropped), Is.True);
            Assert.That(dropped, Is.EqualTo(ItemKind.Pliers));
            Assert.That(full.TryDrop(4, out _), Is.False);
            Assert.That(full.Receive(ItemKind.Diary, 3), Is.EqualTo(4));
            Assert.That(full.Inventory[3], Is.EqualTo(ItemKind.MaryDoll));
            Assert.That(full.Inventory[4], Is.EqualTo(ItemKind.Diary));
        }

        [Test]
        public void OnlySearcherCanExchangeAfterOpeningAndDisconnectReleasesContainer()
        {
            var other = rules.AddExplorer(3);
            Assert.IsTrue(rules.BeginSearch(3, Destination));
            Assert.IsFalse(rules.ExchangeWithContainer(3, Destination, 0, false));
            rules.AdvanceTo(2);
            Assert.IsFalse(rules.ExchangeWithContainer(ExplorerId, Destination, 0, false));
            Assert.IsTrue(rules.ExchangeWithContainer(3, Destination, 0, false));
            Assert.IsNull(other.Inventory[0]);
            Assert.AreEqual(ItemKind.Flashlight, destination.Item);
            Assert.IsTrue(rules.ExchangeWithContainer(3, Destination, 0, true));
            Assert.IsFalse(rules.ExchangeWithContainer(3, Destination, 0, true));
            Assert.AreEqual(ItemKind.Flashlight, other.Inventory[0]);
            rules.RemoveExplorer(3);
            Assert.IsFalse(destination.IsOpen);
            Assert.IsTrue(rules.BeginSearch(ExplorerId, Destination));
        }

        [Test]
        public void ApproachReservesTheBoxWithoutAdvancingTheSearch()
        {
            Assert.IsTrue(rules.ReserveSearch(ExplorerId, Destination));
            rules.AddExplorer(3);
            Assert.IsFalse(rules.BeginSearch(3, Destination));
            rules.AdvanceTo(12);
            Assert.AreEqual(0, rules.SearchProgress(Destination));
            rules.StartSearchClock(ExplorerId, Destination);
            rules.AdvanceTo(13);
            Assert.AreEqual(.5, rules.SearchProgress(Destination));
            Assert.IsTrue(rules.EndSearch(ExplorerId, Destination));
            Assert.IsTrue(rules.BeginSearch(3, Destination));
        }

        [Test]
        public void ExplorerStartsWithAFlashlightInAnInventorySlot()
        {
            var startingExplorer = rules.AddExplorer(3);

            // Seven places since 2026-12-04 (six before).
            Assert.AreEqual(7, MatchRules.InventorySize);
            Assert.AreEqual(MatchRules.InventorySize, startingExplorer.Capacity);
            Assert.AreEqual(1, startingExplorer.PickupSlot(0));
            Assert.AreEqual(6, startingExplorer.PickupSlot(6));
            Assert.AreEqual(1, startingExplorer.PickupSlot(7), "no eighth place without a bag: the first empty one");
            Assert.AreEqual(ItemKind.Flashlight, startingExplorer.Inventory[0]);
        }

        [Test]
        public void TransferBeforeSearchCompletesLetsExplorerOpenContainer()
        {
            Assert.IsTrue(rules.BeginSearch(ExplorerId, Source));
            rules.AdvanceTo(1);
            Assert.IsFalse(source.IsOpen);
            Assert.AreEqual(0.5, rules.SearchProgress(Source));
            Assert.IsTrue(rules.TryTransfer(HakoOnnaId, Destination));
            rules.AdvanceTo(2);

            Assert.AreEqual(Role.Explorer, explorer.Role);
            Assert.IsTrue(source.IsOpen);
            Assert.AreEqual(1d, rules.SearchProgress(Source));
            Assert.AreEqual(ItemKind.Diary, source.Item);
            Assert.IsTrue(rules.EndSearch(ExplorerId, Source));
            Assert.IsFalse(source.IsOpen);
            Assert.AreEqual(0d, rules.SearchProgress(Source));
        }

        [Test]
        public void SearchBeforeTransferTakesExplorerAndKeepsContainerItem()
        {
            Assert.IsTrue(rules.BeginSearch(ExplorerId, Source));
            rules.AdvanceTo(2);
            Assert.IsTrue(rules.TryTransfer(HakoOnnaId, Destination));

            Assert.AreEqual(Role.Spectator, explorer.Role);
            Assert.IsNull(explorer.ContainerId);
            Assert.IsNull(explorer.Inventory[0]);
            Assert.IsNull(explorer.Inventory[1]);
            Assert.IsNull(explorer.Inventory[2]);
            Assert.IsNull(explorer.Inventory[3]);
            Assert.IsFalse(source.IsOpen);
            Assert.IsNull(source.SearcherId);
            Assert.AreEqual(ItemKind.Diary, source.Item);
        }

        [Test]
        public void CancelResetsProgressAndReleasesContainer()
        {
            rules.AddExplorer(3);
            Assert.IsTrue(rules.BeginSearch(ExplorerId, Source));
            rules.AdvanceTo(1);
            Assert.AreEqual(0.5, rules.SearchProgress(Source));
            Assert.IsFalse(rules.EndSearch(3, Source));
            Assert.IsTrue(rules.EndSearch(ExplorerId, Source));
            rules.AdvanceTo(2);

            Assert.AreEqual(Role.Explorer, explorer.Role);
            Assert.AreEqual(0d, rules.SearchProgress(Source));
            Assert.IsTrue(rules.BeginSearch(3, Source));
            rules.AdvanceTo(3);
            Assert.AreEqual(0.5, rules.SearchProgress(Source));
        }

        [Test]
        public void SearchLocksContainerDuringProgressAndWhileOpen()
        {
            rules.AddExplorer(3);
            Assert.IsTrue(rules.BeginSearch(ExplorerId, Destination));
            Assert.IsFalse(rules.BeginSearch(3, Destination));
            Assert.IsFalse(rules.BeginSearch(ExplorerId, Source));
            Assert.IsFalse(rules.TryTransfer(HakoOnnaId, Destination));
            rules.AdvanceTo(2);
            Assert.IsTrue(destination.IsOpen);
            Assert.IsFalse(rules.BeginSearch(3, Destination));
            Assert.IsFalse(rules.TryTransfer(HakoOnnaId, Destination));

            Assert.IsTrue(rules.EndSearch(ExplorerId, Destination));
            Assert.IsTrue(rules.TryTransfer(HakoOnnaId, Destination));
        }

        [Test]
        public void SearchTakesTheFullTimeAndThenTakesExplorerInAnOccupiedContainer()
        {
            Assert.IsTrue(rules.BeginSearch(ExplorerId, Source));
            rules.AdvanceTo(1);
            Assert.AreEqual(0.5, rules.SearchProgress(Source));
            Assert.IsFalse(source.IsOpen);
            Assert.AreEqual(Role.Explorer, explorer.Role);
            rules.AdvanceTo(2);

            Assert.AreEqual(Role.Spectator, explorer.Role);
            Assert.IsFalse(source.IsOpen);
            Assert.IsNull(source.SearcherId);
        }

        // Only she hides and moves between containers. The taken are in none, cannot transfer or search, and her own
        // cooldown is unchanged by them.
        [Test]
        public void TheTakenCannotTransferAndHerCooldownHolds()
        {
            var taken = TakeInSource(3, 2);
            Assert.IsNull(taken.ContainerId);
            Assert.IsTrue(rules.TryTransfer(HakoOnnaId, Destination));
            Assert.IsFalse(rules.TryTransfer(3, Destination));
            Assert.IsFalse(rules.TryTransfer(ExplorerId, Destination));
            rules.AdvanceTo(4.99);
            Assert.IsFalse(rules.TryTransfer(HakoOnnaId, Source));
            rules.AdvanceTo(5);
            Assert.IsTrue(rules.TryTransfer(HakoOnnaId, Source));
            Assert.IsFalse(rules.TryTransfer(3, Destination));
            Assert.IsFalse(rules.BeginSearch(3, Destination));
        }

        // Nobody stays behind where someone was taken: once she has moved on, that container opens like any other.
        [Test]
        public void AContainerSomeoneWasTakenInIsSafeOnceSheLeaves()
        {
            TakeInSource(3, 2);
            Assert.IsTrue(rules.TryTransfer(HakoOnnaId, Destination));
            Assert.IsTrue(rules.BeginSearch(ExplorerId, Source));
            rules.AdvanceTo(4);

            Assert.AreEqual(Role.Explorer, explorer.Role);
            Assert.IsTrue(source.IsOpen);
            Assert.AreEqual(ItemKind.Diary, source.Item);
        }

        [Test]
        public void CorrectWeaknessDefeatsHakoOnna()
        {
            var taken = TakeInSource(3, 2);

            Assert.AreEqual(WeaknessOutcome.HakoOnnaDefeated, rules.UseWeakness(ExplorerId, 0, Source));
            Assert.IsNull(hakoOnna.ContainerId);
            Assert.IsFalse(rules.TryTransfer(HakoOnnaId, Destination));
            Assert.AreEqual(Role.Spectator, taken.Role);
            Assert.AreEqual(Role.Explorer, explorer.Role);
            Assert.IsNull(explorer.Inventory[0]);
            Assert.AreEqual(ItemKind.WhiteWoodenStake, explorer.Inventory[1]);
            Assert.AreEqual(ItemKind.Diary, source.Item);
        }

        [Test]
        public void WrongWeaknessTakesTheUserAndClosesTheirSearch()
        {
            Assert.IsTrue(rules.BeginSearch(ExplorerId, Destination));

            Assert.AreEqual(WeaknessOutcome.ExplorerTaken, rules.UseWeakness(ExplorerId, 1, Source));
            Assert.AreEqual(Source, hakoOnna.ContainerId);
            Assert.AreEqual(Role.Spectator, explorer.Role);
            Assert.IsNull(explorer.ContainerId);
            Assert.IsNull(explorer.Inventory[0]);
            Assert.IsNull(explorer.Inventory[1]);
            Assert.IsNull(explorer.Inventory[2]);
            Assert.IsNull(explorer.Inventory[3]);
            Assert.IsNull(destination.SearcherId);
            Assert.AreEqual(0d, rules.SearchProgress(Destination));
        }

        [Test]
        public void WeaknessOnAContainerSomeoneWasTakenInIsSpentOnNothing()
        {
            var taken = TakeInSource(3, 2);
            Assert.IsTrue(rules.TryTransfer(HakoOnnaId, Destination));

            Assert.AreEqual(WeaknessOutcome.Consumed, rules.UseWeakness(ExplorerId, 1, Source));
            Assert.IsNull(explorer.Inventory[1]);
            Assert.AreEqual(Role.Spectator, taken.Role);
            Assert.AreEqual(Role.Explorer, explorer.Role);
            Assert.AreEqual(Destination, hakoOnna.ContainerId);
        }

        [Test]
        public void EmptyContainerConsumesWeaknessAndReplayingTheSlotDoesNotConsumeAnotherItem()
        {
            Assert.AreEqual(WeaknessOutcome.Rejected, rules.UseWeakness(ExplorerId, 2, Destination));
            Assert.AreEqual(WeaknessOutcome.Rejected, rules.UseWeakness(ExplorerId, 0, 99));
            Assert.AreEqual(ItemKind.Gasoline, explorer.Inventory[0]);
            Assert.AreEqual(WeaknessOutcome.Consumed, rules.UseWeakness(ExplorerId, 0, Destination));
            Assert.AreEqual(WeaknessOutcome.Rejected, rules.UseWeakness(ExplorerId, 0, Destination));
            Assert.IsNull(explorer.Inventory[0]);
            Assert.AreEqual(ItemKind.WhiteWoodenStake, explorer.Inventory[1]);
            Assert.AreEqual(Role.Explorer, explorer.Role);
        }

        private MatchRules.Player TakeInSource(int playerId, double time)
        {
            var player = rules.AddExplorer(playerId);
            Assert.IsTrue(rules.BeginSearch(playerId, Source));
            rules.AdvanceTo(time);
            Assert.AreEqual(Role.Spectator, player.Role);
            Assert.IsNull(player.ContainerId);
            return player;
        }
    }
}
