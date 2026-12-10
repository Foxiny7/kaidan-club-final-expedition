using System;
using System.Collections.Generic;
using System.Linq;
using HakoOnna.Rules;
using NUnit.Framework;

namespace HakoOnna.Tests
{
    // V1.4 3.6 with the list of rework 2.4, on a made-up house the size of the real one: 45 containers in 15 rooms,
    // 220 key spots (160 indoors, 40 of them on tabletops). Every rule is checked over many seeds and for one to five
    // explorers.
    public sealed class ItemPlacementTests
    {
        private static readonly string[] Lockable = { "Nando", "Benjo", "Furo" };
        private static readonly string[] Yards = { "Forecourt", "BackYard", "MainGarden" };
        private static readonly int[] Explorers = { 1, 3, 4, 5 };
        private const int Seeds = 150;

        private static ItemPlacement.Input House(int explorers)
        {
            var rooms = new[] { "Genkan", "Daidokoro", "Tsugi", "Butsuma", "Zashiki", "Ima", "Oku", "Engawa", "Nando", "Benjo", "Furo",
                "Kura", "Up1", "Up2", "Up3" };
            var containers = new List<ItemPlacement.ContainerInfo>();
            for (int i = 0; i < 45; i++)
                containers.Add(new ItemPlacement.ContainerInfo
                {
                    Room = rooms[i % rooms.Length],
                    GroundFloor = i % rooms.Length < 12,
                    Long = i % 5 == 0,
                    NoGasoline = i == 6,
                });
            var spots = new List<string>();
            for (int i = 0; i < 160; i++) spots.Add(rooms[i % rooms.Length]);
            spots.AddRange(Enumerable.Repeat("Forecourt", 12));
            spots.AddRange(Enumerable.Repeat("BackYard", 30));
            spots.AddRange(Enumerable.Repeat("MainGarden", 18));
            return new ItemPlacement.Input
            {
                Explorers = explorers,
                Containers = containers.ToArray(),
                SpotGroups = spots.ToArray(),
                // Every fourth indoor spot on a tabletop, and three in the yards (as the real house has).
                SpotOnTop = spots.Select((group, i) => i < 160 ? i % 4 == 0 : i % 20 == 0).ToArray(),
                LockableRooms = Lockable,
            };
        }

        private static void ForEveryMatch(Action<ItemPlacement.Input, ItemPlacement.Result, string> check)
        {
            foreach (int explorers in Explorers)
            {
                var house = House(explorers);
                for (int seed = 1; seed <= Seeds; seed++)
                    check(house, ItemPlacement.Generate(house, seed), "explorers " + explorers + ", seed " + seed);
            }
        }

        private static IEnumerable<ItemKind> Held(ItemKind?[] places) => places.Where(item => item.HasValue).Select(item => item.Value);

        private static bool IsKey(ItemKind kind) => kind == ItemKind.BoxKey || kind == ItemKind.RoomKey || kind == ItemKind.GardenKey;

        [Test]
        public void TheListIsReworksAndGrowsWithTheExplorers()
        {
            // 48 fixed things (rework 7.13, the calendar page of 7.16, the kokkuri sheet of 7.15, twelve boxes of matches
            // since 2026-12-03; since 2026-12-04 four talismans and no house plan; since 2026-12-05 no well clues) and,
            // for each explorer, two batteries and two bags (the user, 2026-12-05: “电池数量改回人数x2”; three on
            // 12-04), and two omamori fewer than there are explorers (the user, 2026-12-04: “御守的数量改成人数-2个”).
            // Since 2026-12-09 one bandage more than there are explorers and one first-aid kit, two from four explorers.
            Assert.AreEqual(55, ItemPlacement.ItemsFor(1).Count);
            Assert.AreEqual(66, ItemPlacement.ItemsFor(3).Count);
            Assert.AreEqual(73, ItemPlacement.ItemsFor(4).Count);
            Assert.AreEqual(79, ItemPlacement.ItemsFor(5).Count);
            Assert.AreEqual(0, ItemPlacement.ItemsFor(1).Count(kind => kind == ItemKind.Omamori), "never fewer than none");
            Assert.AreEqual(0, ItemPlacement.ItemsFor(2).Count(kind => kind == ItemKind.Omamori));
            Assert.AreEqual(1, ItemPlacement.ItemsFor(5).Count(kind => kind == ItemKind.Kokkuri));
            Assert.AreEqual(1, ItemPlacement.ItemsFor(5).Count(kind => kind == ItemKind.CalendarPage));
            var five = ItemPlacement.ItemsFor(5);
            Assert.AreEqual(6, five.Count(kind => kind == ItemKind.Diary));
            Assert.AreEqual(4, five.Count(kind => kind == ItemKind.Ofuda));
            Assert.AreEqual(12, five.Count(kind => kind == ItemKind.Matches));
            Assert.AreEqual(3, five.Count(kind => kind == ItemKind.ShellBox));
            Assert.AreEqual(10, five.Count(kind => kind == ItemKind.Batteries));
            Assert.AreEqual(0, five.Count(kind => kind == ItemKind.WellClue), "the well clue is gone (2026-12-05)");
            Assert.AreEqual(10, five.Count(kind => kind == ItemKind.Bag));
            Assert.AreEqual(3, five.Count(kind => kind == ItemKind.Omamori));
            Assert.AreEqual(0, five.Count(kind => kind == ItemKind.Map), "the yamabushi carries the plan");
            Assert.IsFalse(five.Any(IsKey), "keys are placed apart");
        }

        // The user's list of 2026-12-04, for the three sizes a match has (the totals with 2026-12-09's bandages and kits).
        [TestCase(3, 66, 6, 1)]
        [TestCase(4, 73, 8, 2)]
        [TestCase(5, 79, 10, 3)]
        public void TheLootOfTheFirstPlaytestsChanges(int explorers, int total, int batteries, int omamori)
        {
            var items = ItemPlacement.ItemsFor(explorers);
            Assert.AreEqual(total, items.Count);
            Assert.AreEqual(4, items.Count(kind => kind == ItemKind.Ofuda), "talismans: four whoever plays");
            Assert.AreEqual(omamori, items.Count(kind => kind == ItemKind.Omamori), "two omamori fewer than explorers");
            Assert.AreEqual(batteries, items.Count(kind => kind == ItemKind.Batteries), "two batteries for each explorer");
            Assert.AreEqual(explorers * 2, items.Count(kind => kind == ItemKind.Bag), "two bags for each explorer, as before");
            Assert.IsFalse(items.Contains(ItemKind.Map), "no plan in any container");
            // What does not follow the explorers is as it was.
            Assert.AreEqual(4, items.Count(kind => kind == ItemKind.Tonic));
            Assert.AreEqual(12, items.Count(kind => kind == ItemKind.Matches));
            Assert.AreEqual(2, items.Count(kind => kind == ItemKind.Film));
            Assert.AreEqual(2, items.Count(kind => kind == ItemKind.Trap));
            Assert.AreEqual(4, items.Count(ItemPlacement.IsWeapon));
        }

        [Test]
        public void EveryContainerHoldsOneToThreeThingsAndNothingIsLeftOut()
        {
            ForEveryMatch((house, placed, match) =>
            {
                var all = new List<ItemKind>();
                for (int i = 0; i < placed.ContainerItems.Length; i++)
                {
                    var held = Held(placed.ContainerItems[i]).ToList();
                    Assert.That(held.Count, Is.InRange(1, MatchRules.ContainerCapacity), match + ", container " + i);
                    all.AddRange(held.Where(kind => !IsKey(kind)));
                }
                CollectionAssert.AreEquivalent(ItemPlacement.ItemsFor(house.Explorers), all, match);
            });
        }

        [Test]
        public void ThingsKeepToTheContainersTheyMayShare()
        {
            ForEveryMatch((house, placed, match) =>
            {
                for (int i = 0; i < placed.ContainerItems.Length; i++)
                {
                    var held = Held(placed.ContainerItems[i]).ToList();
                    string where = match + ", container " + i;
                    foreach (var one in new[] { ItemKind.Bag, ItemKind.Matches, ItemKind.Batteries, ItemKind.ShellBox })
                        Assert.That(held.Count(kind => kind == one), Is.LessThanOrEqualTo(1), where + ": " + one);
                    Assert.That(held.Count(ItemPlacement.IsWeapon), Is.LessThanOrEqualTo(1), where + ": weapons");
                    Assert.IsFalse(held.Contains(ItemKind.Shotgun) && held.Contains(ItemKind.ShellBox), where + ": gun with shells");
                    if (!house.Containers[i].Long)
                        Assert.IsFalse(held.Any(ItemPlacement.IsLong), where + ": too long");
                    Assert.That(held.Count(ItemPlacement.IsLong), Is.LessThanOrEqualTo(1), where + ": two long things");
                    if (house.Containers[i].NoGasoline) Assert.IsFalse(held.Contains(ItemKind.Gasoline), where + ": gasoline");
                    // 2026-12-04: the plan is on the yamabushi, in no container at all (it used to lie downstairs).
                    Assert.IsFalse(held.Contains(ItemKind.Map), where + ": the plan in a container");
                    Assert.IsFalse(held.Contains(ItemKind.BoxKey), where + ": a box key in a container");
                }
            });
        }

        [Test]
        public void SevenToNineInTenContainersAreLockedAndOneOrTwoRooms()
        {
            ForEveryMatch((house, placed, match) =>
            {
                int locked = placed.ContainerLocked.Count(isLocked => isLocked);
                Assert.That(locked, Is.InRange(31, 41), match);
                Assert.That(placed.LockedRooms.Length, Is.InRange(1, 2), match);
                CollectionAssert.IsSubsetOf(placed.LockedRooms, Lockable, match);
                CollectionAssert.AllItemsAreUnique(placed.LockedRooms, match);
            });
        }

        [Test]
        public void TheKeysCanAllBeReached()
        {
            ForEveryMatch((house, placed, match) =>
            {
                var shut = new HashSet<string>(placed.LockedRooms);
                int roomKeys = 0, gardenKeys = 0, boxKeys = 0, freeBoxKeys = 0;
                for (int i = 0; i < placed.SpotKeys.Length; i++)
                {
                    if (!placed.SpotKeys[i].HasValue) continue;
                    var key = placed.SpotKeys[i].Value;
                    string group = house.SpotGroups[i];
                    Assert.IsTrue(IsKey(key), match + ": only keys lie on key spots");
                    if (key == ItemKind.RoomKey)
                    {
                        roomKeys++;
                        Assert.IsFalse(shut.Contains(group), match + ": a room key behind a locked door");
                    }
                    else if (key == ItemKind.GardenKey)
                    {
                        gardenKeys++;
                        Assert.IsFalse(shut.Contains(group) || group == "MainGarden", match + ": a garden key out of reach");
                    }
                    else
                    {
                        boxKeys++;
                        if (!shut.Contains(group) && group != "MainGarden") freeBoxKeys++;
                    }
                }
                for (int i = 0; i < placed.ContainerItems.Length; i++)
                    foreach (var key in Held(placed.ContainerItems[i]).Where(IsKey))
                    {
                        Assert.IsFalse(shut.Contains(house.Containers[i].Room), match + ": a key in a locked room's container");
                        if (key == ItemKind.RoomKey) roomKeys++;
                        else gardenKeys++;
                    }
                int locked = placed.ContainerLocked.Count(isLocked => isLocked);
                Assert.AreEqual(placed.LockedRooms.Length, roomKeys, match + ": one room key per locked room");
                Assert.AreEqual(3, gardenKeys, match + ": three garden keys (2026-12-05)");
                // The user, 2026-12-01: keys = locks + 3 (padlocks, locked rooms, the three garden glass doors since
                // 2026-12-05), the three spares being box keys.
                Assert.AreEqual(locked + 3, boxKeys, match + ": a box key per padlock and three spares");
                Assert.AreEqual(locked + placed.LockedRooms.Length + 3 + 3, roomKeys + gardenKeys + boxKeys, match + ": keys = locks + 3");
                Assert.That(freeBoxKeys, Is.GreaterThanOrEqualTo(6), match + ": box keys that need no key");
            });
        }

        // The user, 2026-12-01: indoors : yards = 8 : 2 (a key in a container is indoors).
        [Test]
        public void TwoKeysInTenLieInTheYards()
        {
            ForEveryMatch((house, placed, match) =>
            {
                int inYards = Enumerable.Range(0, placed.SpotKeys.Length)
                    .Count(i => placed.SpotKeys[i].HasValue && Yards.Contains(house.SpotGroups[i]));
                int keys = placed.SpotKeys.Count(key => key.HasValue) + placed.ContainerItems.Sum(places => Held(places).Count(IsKey));
                Assert.AreEqual((int)Math.Round(keys * .2, MidpointRounding.AwayFromZero), inYards, match);
            });
        }

        // The user, 2026-12-01: indoors a key lies on a tabletop more often than on the floor, but the floor is still
        // used. Only the indoor spots are weighted. A quarter of the indoor spots are tabletops; weighted 4 to 1 they
        // take about half the keys (2026-12-02: no more, so that no spot is used match after match).
        [Test]
        public void IndoorKeysFavourTabletops()
        {
            int onSpots = 0, onTop = 0, yardSpots = 0, yardTop = 0;
            ForEveryMatch((house, placed, match) =>
            {
                for (int i = 0; i < placed.SpotKeys.Length; i++)
                {
                    if (!placed.SpotKeys[i].HasValue) continue;
                    if (Yards.Contains(house.SpotGroups[i]))
                    {
                        yardSpots++;
                        if (house.SpotOnTop[i]) yardTop++;
                        continue;
                    }
                    onSpots++;
                    if (house.SpotOnTop[i]) onTop++;
                }
            });
            double share = (double)onTop / onSpots;
            Assert.That(share, Is.InRange(.45, .7), "indoor keys on tabletops (a quarter of the spots)");
            Assert.That((double)yardTop / yardSpots, Is.LessThan(.15), "the yards are not weighted (3 of 60 spots on tops)");
        }

        [Test]
        public void TheSameSeedPlacesTheSameAndAnotherSeedDoesNot()
        {
            var house = House(4);
            string Flat(ItemPlacement.Result placed) =>
                string.Join(",", placed.ContainerItems.SelectMany(places => places).Select(item => item.HasValue ? ((int)item.Value).ToString() : "-")) +
                "|" + string.Join(",", placed.SpotKeys.Select(key => key.HasValue ? ((int)key.Value).ToString() : "-")) +
                "|" + string.Join(",", placed.ContainerLocked) + "|" + string.Join(",", placed.LockedRooms);
            Assert.AreEqual(Flat(ItemPlacement.Generate(house, 7)), Flat(ItemPlacement.Generate(house, 7)));
            Assert.AreNotEqual(Flat(ItemPlacement.Generate(house, 7)), Flat(ItemPlacement.Generate(house, 8)));
        }

        // The user, 2026-12-01: a key should not be found in the same place match after match. With about 220 spots
        // and at most 54 keys, no spot carries a key in more than half the matches.
        [Test]
        public void NoKeySpotIsUsedMatchAfterMatch()
        {
            var house = House(4);
            var used = new int[house.SpotGroups.Length];
            for (int seed = 1; seed <= 400; seed++)
            {
                var placed = ItemPlacement.Generate(house, seed);
                for (int i = 0; i < used.Length; i++)
                    if (placed.SpotKeys[i].HasValue) used[i]++;
            }
            Assert.That(used.Max(), Is.LessThan(200));
        }
    }
}
