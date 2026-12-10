using System;
using System.Collections.Generic;
using System.Linq;
using HakoOnna.Rules;
using NUnit.Framework;

namespace HakoOnna.Tests
{
    // What a taken explorer leaves behind (MatchRules.Death.cs; the user, 2026-12-04, after the first playtest):
    // executed, everything falls round the body; taken at her container, the things fill that container, what a route
    // needs first (tiers redone 2026-12-09, pushing out what is of no tier), and the rest is gone, the flashlight, the
    // radio and the personal things always; either way the box, room and garden keys go back onto key spots.
    public sealed class DeathDropRulesTests
    {
        private const int Ghost = 1, Explorer = 2, Other = 3, Box = 10, Spare = 20;

        private MatchRules rules;
        private MatchRules.Player explorer;
        private MatchRules.Container box;
        private List<MatchRules.DeathDrop> deaths;
        private double now;

        [SetUp]
        public void SetUp()
        {
            rules = new MatchRules(new RulesSettings(2, 3, 1.5), ItemKind.Gasoline);
            box = rules.AddContainer(Box);
            rules.AddContainer(Spare);
            explorer = rules.AddExplorer(Explorer);
            rules.AddExplorer(Other);
            rules.PlaceHakoOnna(Ghost, Box);
            deaths = new List<MatchRules.DeathDrop>();
            rules.Died = deaths.Add;
            rules.DeathRandom = new Random(1);
            now = 1000;
            rules.AdvanceTo(now);
        }

        private void Wait(double seconds) => rules.AdvanceTo(now += seconds);

        private void Give(ItemKind kind, int count = 1)
        {
            for (int i = 0; i < count; i++) Assert.AreNotEqual(-1, explorer.Receive(kind, 1), kind.ToString());
        }

        // She comes out, grabs the explorer and the hold runs to its end.
        private void Execute()
        {
            rules.GainEnergy(100);
            Assert.IsTrue(rules.StartHunt(Ghost));
            Wait(rules.Hunt.EmergeSeconds);
            Assert.IsTrue(rules.Grab(Ghost, Explorer));
            Wait(rules.Hunt.ExecuteSeconds);
            Assert.AreEqual(1, rules.Executions);
            Assert.AreEqual(Fate.Taken, rules.FateOf(Explorer));
        }

        // The explorer opens her container without a charm or a talisman: taken on the spot.
        private void OpenHers()
        {
            Assert.IsFalse(explorer.Has(ItemKind.Omamori) || explorer.Has(ItemKind.Ofuda));
            Assert.IsTrue(rules.BeginSearch(Explorer, Box));
            Wait(2);
            Assert.AreEqual(Fate.Taken, rules.FateOf(Explorer));
        }

        private void AssertBagEmpty()
        {
            Assert.That(explorer.Inventory.All(item => !item.HasValue), "nothing stays with the dead");
        }

        // ---------------------------------------------------------------- executed: the spill list

        // “玩家如果被处决身上的东西会爆出来”
        [Test]
        public void AnExecutionSpillsEverythingCarriedInTheBagsOrder()
        {
            Give(ItemKind.Camera);      // Miho's own
            Give(ItemKind.CarKey);      // Naoki's own
            Give(ItemKind.Shotgun);
            Give(ItemKind.Tonic);
            Execute();

            Assert.AreEqual(1, deaths.Count, "told once");
            var drop = deaths[0];
            Assert.IsTrue(ReferenceEquals(drop, rules.LastDeath));
            Assert.AreEqual(Explorer, drop.PlayerId);
            Assert.AreEqual(-1, drop.ContainerId, "no container: executed");
            // The flashlight they started with lies in the first place.
            CollectionAssert.AreEqual(new[] { ItemKind.Flashlight, ItemKind.Camera, ItemKind.CarKey, ItemKind.Shotgun, ItemKind.Tonic },
                drop.Floor);
            CollectionAssert.IsEmpty(drop.Keys);
            CollectionAssert.IsEmpty(drop.Stored);
            CollectionAssert.IsEmpty(drop.Lost);
            AssertBagEmpty();
            Assert.That(rules.ContainerItems(Box).All(item => !item.HasValue), "nothing goes into a container");
        }

        [Test]
        public void WhatStacksSpillsOneByOne()
        {
            Give(ItemKind.Matches, 3);
            Give(ItemKind.Batteries, 2);
            Assert.AreEqual(3, explorer.CountOf(ItemKind.Matches));
            Execute();
            var floor = deaths[0].Floor;
            Assert.AreEqual(3, floor.Count(kind => kind == ItemKind.Matches));
            Assert.AreEqual(2, floor.Count(kind => kind == ItemKind.Batteries));
            Assert.AreEqual(6, floor.Length, "and the flashlight");
        }

        [Test]
        public void TheLoadedShellsStayTheMatchsWhenTheGunSpills()
        {
            Give(ItemKind.Shotgun);
            Give(ItemKind.ShellBox);
            Assert.IsTrue(rules.Reload(Explorer));
            int loaded = rules.Loaded, loose = rules.LooseShells;
            Assert.Greater(loaded, 0);
            Execute();
            CollectionAssert.Contains(deaths[0].Floor, ItemKind.Shotgun);
            Assert.AreEqual(loaded, rules.Loaded, "whoever picks the gun up finds it as it was");
            Assert.AreEqual(loose, rules.LooseShells);
        }

        // ---------------------------------------------------------------- the keys

        // “不管处决还是开箱被拉，玩家死亡身上所携带的钥匙会散落在地图各处”
        [Test]
        public void KeysLeaveTheBagForKeySpotsOnAnExecution()
        {
            var asked = new List<ItemKind>();
            rules.KeySpot = key => { asked.Add(key); return true; };
            Give(ItemKind.BoxKey, 3);
            Give(ItemKind.RoomKey);
            Give(ItemKind.GardenKey);
            Give(ItemKind.GateKey);
            Give(ItemKind.CarKey);
            Execute();

            var drop = deaths[0];
            CollectionAssert.AreEqual(new[] { ItemKind.BoxKey, ItemKind.BoxKey, ItemKind.BoxKey, ItemKind.RoomKey, ItemKind.GardenKey },
                drop.Keys, "each key, pile by pile");
            CollectionAssert.AreEqual(drop.Keys, asked, "the game was asked once for each");
            // The gate key and the car key are route things: they fall with the rest.
            CollectionAssert.AreEqual(new[] { ItemKind.Flashlight, ItemKind.GateKey, ItemKind.CarKey }, drop.Floor);
            AssertBagEmpty();
        }

        [Test]
        public void KeysLeaveTheBagForKeySpotsAtHerContainerToo()
        {
            rules.KeySpot = key => true;
            Give(ItemKind.BoxKey, 2);
            Give(ItemKind.GardenKey);
            OpenHers();

            var drop = deaths[0];
            Assert.AreEqual(Box, drop.ContainerId);
            CollectionAssert.AreEqual(new[] { ItemKind.BoxKey, ItemKind.BoxKey, ItemKind.GardenKey }, drop.Keys);
            CollectionAssert.IsEmpty(drop.Stored, "no key takes a place in the container");
            CollectionAssert.AreEqual(new[] { ItemKind.Flashlight }, drop.Lost, "the flashlight never goes in");
            CollectionAssert.IsEmpty(drop.Floor);
            AssertBagEmpty();
        }

        [Test]
        public void AKeyWithoutAFreeSpotFallsWithTheRestOrLeadsIntoTheContainer()
        {
            // One spot only: the first key gets it.
            int free = 1;
            rules.KeySpot = key => free-- > 0;
            Give(ItemKind.BoxKey, 2);
            Execute();
            CollectionAssert.AreEqual(new[] { ItemKind.BoxKey }, deaths[0].Keys);
            CollectionAssert.AreEqual(new[] { ItemKind.Flashlight, ItemKind.BoxKey }, deaths[0].Floor);

            // No spot at all (nobody to ask), at her container: the keys go in before everything else.
            SetUp();
            Give(ItemKind.Remains);
            Give(ItemKind.RoomKey);
            Give(ItemKind.BoxKey);
            OpenHers();
            CollectionAssert.IsEmpty(deaths[0].Keys);
            // 2026-12-09: the remains before the room key, and a box key is no priority.
            CollectionAssert.AreEqual(new[] { ItemKind.Remains, ItemKind.RoomKey, ItemKind.BoxKey }, deaths[0].Stored);
            CollectionAssert.AreEqual(new[] { ItemKind.Flashlight }, deaths[0].Lost);
        }

        // ---------------------------------------------------------------- her container: the order, and what is gone

        // “如果被拉入击杀 会优先在此容器里面补充 该玩家携带对路线重要的道具”, “其余不够的就消失”
        [Test]
        public void HerContainerTakesWhatARouteNeedsFirstAndTheRestIsGone()
        {
            Give(ItemKind.Tonic);
            Give(ItemKind.Kama);
            Give(ItemKind.Matches, 2);
            Give(ItemKind.GateKey);
            Give(ItemKind.Camera);
            OpenHers();

            var drop = deaths[0];
            Assert.AreEqual(Box, drop.ContainerId);
            // 2026-12-09: the gate key, the sickle (lowest tier), then the rest as it came; the matches are no priority,
            // and the flashlight and Miho's camera never go in.
            CollectionAssert.AreEqual(new[] { ItemKind.GateKey, ItemKind.Kama, ItemKind.Tonic }, drop.Stored);
            CollectionAssert.AreEqual(new ItemKind?[] { ItemKind.GateKey, ItemKind.Kama, ItemKind.Tonic }, rules.ContainerItems(Box));
            CollectionAssert.AreEquivalent(new[] { ItemKind.Flashlight, ItemKind.Camera, ItemKind.Matches, ItemKind.Matches }, drop.Lost);
            CollectionAssert.IsEmpty(drop.Floor, "nothing falls outside it");
            AssertBagEmpty();
            // What went in is still in the house for the routes; what found no place is not.
            Assert.AreEqual(1, rules.CountInHouse(ItemKind.GateKey));
            Assert.AreEqual(0, rules.CountInHouse(ItemKind.Matches));
            Assert.AreEqual(0, rules.CountInHouse(ItemKind.Camera));
            Assert.AreEqual(1, rules.CountInHouse(ItemKind.Flashlight), "only the other explorer's");
        }

        // “如果原本容器内的物品没有这些物品优先则可以直接替换” (2026-12-09)
        [Test]
        public void AThingOfATierPushesOutWhatIsOfNoneButNotWhatIsOfOne()
        {
            rules.PutInContainer(Box, 0, ItemKind.Diary);
            rules.PutInContainer(Box, 2, ItemKind.Tonic);
            Give(ItemKind.Bokken);
            Give(ItemKind.Remains);
            Give(ItemKind.Batteries);
            OpenHers();

            CollectionAssert.AreEqual(new ItemKind?[] { ItemKind.Diary, ItemKind.Remains, ItemKind.Bokken }, rules.ContainerItems(Box),
                "the diary is kept, the remains take the free place, the sword the tonic's");
            CollectionAssert.AreEqual(new[] { ItemKind.Remains, ItemKind.Bokken }, deaths[0].Stored);
            CollectionAssert.AreEqual(new[] { ItemKind.Tonic }, deaths[0].Replaced);
            CollectionAssert.AreEquivalent(new[] { ItemKind.Flashlight, ItemKind.Batteries }, deaths[0].Lost,
                "what is of no tier never pushes anything out");
            Assert.AreEqual(0, rules.CountInHouse(ItemKind.Tonic));
        }

        [Test]
        public void AFullContainerOfNoPriorityGivesWayToTheRemains()
        {
            for (int place = 0; place < MatchRules.ContainerCapacity; place++) rules.PutInContainer(Box, place, ItemKind.Tonic);
            Give(ItemKind.Remains);
            OpenHers();
            CollectionAssert.AreEqual(new[] { ItemKind.Remains }, deaths[0].Stored);
            CollectionAssert.AreEqual(new[] { ItemKind.Tonic }, deaths[0].Replaced);
            CollectionAssert.AreEqual(new[] { ItemKind.Flashlight }, deaths[0].Lost);
            Assert.AreEqual(1, rules.CountInHouse(ItemKind.Remains));
        }

        [Test]
        public void AContainerFullOfPriorityTakesNothing()
        {
            for (int place = 0; place < MatchRules.ContainerCapacity; place++) rules.PutInContainer(Box, place, ItemKind.Diary);
            Give(ItemKind.Remains);
            OpenHers();
            CollectionAssert.IsEmpty(deaths[0].Stored);
            CollectionAssert.IsEmpty(deaths[0].Replaced);
            CollectionAssert.AreEquivalent(new[] { ItemKind.Remains, ItemKind.Flashlight }, deaths[0].Lost);
            Assert.AreEqual(0, rules.CountInHouse(ItemKind.Remains));
        }

        // “手电对讲机个人路线道具不会被放在容器里直接消失”
        [Test]
        public void TheLightTheRadioAndThePersonalThingsAreGoneEvenWithRoomToSpare()
        {
            Give(ItemKind.Radio);
            Give(ItemKind.Camera);
            Give(ItemKind.Film);
            OpenHers();
            CollectionAssert.IsEmpty(deaths[0].Stored);
            CollectionAssert.AreEquivalent(new[] { ItemKind.Flashlight, ItemKind.Radio, ItemKind.Camera, ItemKind.Film }, deaths[0].Lost);
            Assert.That(rules.ContainerItems(Box).All(item => !item.HasValue));
        }

        [Test]
        public void TheWrongOrLateKeyAtHerContainerLeavesTheThingsInItToo()
        {
            Give(ItemKind.Omamori);
            Give(ItemKind.Gasoline);
            Assert.IsTrue(rules.BeginSearch(Explorer, Box));
            Wait(2);
            Assert.AreEqual(Role.Explorer, explorer.Role, "a key is awaited");
            Assert.AreEqual(0, deaths.Count);
            Wait(rules.Items.OpenRescueSeconds + rules.Items.OpenRescueGrace + .01);
            Assert.AreEqual(Fate.Taken, rules.FateOf(Explorer));
            Assert.AreEqual(Box, deaths[0].ContainerId);
            CollectionAssert.AreEqual(new[] { ItemKind.Gasoline, ItemKind.Omamori }, deaths[0].Stored);
            CollectionAssert.AreEqual(new[] { ItemKind.Flashlight }, deaths[0].Lost);
        }

        [Test]
        public void TheTiersAreTheUsers()
        {
            var tiers = MatchRules.DeathTiers;
            Assert.AreEqual(4, tiers.Length);
            CollectionAssert.AreEqual(new[] { ItemKind.GateKey, ItemKind.Remains, ItemKind.RoomKey }, tiers[0], "大门优先 尸骨其次 房间钥匙最后");
            CollectionAssert.AreEquivalent(new[] { ItemKind.Gasoline, ItemKind.Ofuda, ItemKind.Pulley, ItemKind.Rope, ItemKind.Bucket }, tiers[1],
                "符纸是优先的 放在次高优先级");
            CollectionAssert.AreEquivalent(new[] { ItemKind.Diary, ItemKind.CalendarPage }, tiers[2]);
            CollectionAssert.AreEquivalent(new[] { ItemKind.Shotgun, ItemKind.Nata, ItemKind.Kama, ItemKind.Bokken }, tiers[3]);
            Assert.AreEqual(-1, MatchRules.DeathTier(ItemKind.Matches), "火柴不优先");
            Assert.AreEqual(-1, MatchRules.DeathTier(ItemKind.ShellBox), "散弹也不优先");
            CollectionAssert.AreEquivalent(new[] { ItemKind.Flashlight, ItemKind.Radio, ItemKind.Camera, ItemKind.Film, ItemKind.CarKey },
                MatchRules.DeathVanish);
            foreach (var kind in MatchRules.DeathVanish) Assert.AreEqual(-1, MatchRules.DeathTier(kind), kind.ToString());
        }

        [Test]
        public void TheOrderGoesTierByTierAndLeavesOutWhatVanishes()
        {
            var order = MatchRules.DeathOrder(new[]
            {
                ItemKind.Flashlight, ItemKind.Radio, ItemKind.CarKey, ItemKind.Diary, ItemKind.Bokken, ItemKind.ShellBox,
                ItemKind.Matches, ItemKind.Bucket, ItemKind.Ofuda, ItemKind.Gasoline, ItemKind.GateKey, ItemKind.Remains,
                ItemKind.Camera,
            }, new Random(1));
            Assert.AreEqual(9, order.Count);
            CollectionAssert.AreEqual(new[] { ItemKind.GateKey, ItemKind.Remains }, order.Take(2));
            CollectionAssert.AreEquivalent(new[] { ItemKind.Bucket, ItemKind.Gasoline, ItemKind.Ofuda }, order.Skip(2).Take(3));
            CollectionAssert.AreEqual(new[] { ItemKind.Diary, ItemKind.Bokken, ItemKind.ShellBox, ItemKind.Matches },
                order.Skip(5));
        }

        [Test]
        public void InsideATierTheOrderIsRandomButTheFirstTierIsFixed()
        {
            var things = new[] { ItemKind.RoomKey, ItemKind.Nata, ItemKind.Kama, ItemKind.Remains, ItemKind.Bokken, ItemKind.GateKey };
            var firstWeapons = new HashSet<ItemKind>();
            for (int seed = 0; seed < 50; seed++)
            {
                var order = MatchRules.DeathOrder(things, new Random(seed));
                CollectionAssert.AreEqual(new[] { ItemKind.GateKey, ItemKind.Remains, ItemKind.RoomKey }, order.Take(3));
                firstWeapons.Add(order[3]);
            }
            Assert.AreEqual(3, firstWeapons.Count, "each weapon comes first in some deaths");
        }

        [Test]
        public void OfAPileOnlyOneGoesWithTheOthers()
        {
            var order = MatchRules.DeathOrder(new[]
            {
                ItemKind.Matches, ItemKind.Matches, ItemKind.Matches, ItemKind.Omamori, ItemKind.Omamori,
                ItemKind.Ofuda, ItemKind.Tonic, ItemKind.Ofuda, ItemKind.Kama,
            }, new Random(1));
            CollectionAssert.AreEqual(new[]
            {
                // Both talismans (second tier, they do not stack), then the sickle.
                ItemKind.Ofuda, ItemKind.Ofuda, ItemKind.Kama,
                ItemKind.Matches, ItemKind.Omamori, ItemKind.Tonic,
                // The rest of the piles, pile by pile.
                ItemKind.Matches, ItemKind.Omamori, ItemKind.Matches,
            }, order);
        }

        // ---------------------------------------------------------------- where a key goes back to

        private static readonly string[] Groups = { "Zashiki", "Zashiki", "Nando", "Forecourt", "MainGarden", "BackYard" };
        private static readonly bool[] OnTop = { false, true, false, false, false, false };

        private static int Respot(ItemKind key, bool[] taken, string[] shut, int seed) =>
            ItemPlacement.RespotKey(key, Groups, OnTop, taken, shut, new ItemPlacement.Settings(), new Random(seed));

        [Test]
        public void AKeyGoesBackOnlyOntoAFreeSpotOfItsKind()
        {
            var taken = new[] { true, false, false, false, false, true };
            var shut = new[] { "Nando" };
            var box = new HashSet<int>();
            var room = new HashSet<int>();
            var garden = new HashSet<int>();
            for (int seed = 0; seed < 400; seed++)
            {
                box.Add(Respot(ItemKind.BoxKey, taken, shut, seed));
                room.Add(Respot(ItemKind.RoomKey, taken, shut, seed));
                garden.Add(Respot(ItemKind.GardenKey, taken, shut, seed));
            }
            // A box key anywhere free; a room key never behind a locked door; a garden key neither there nor in the
            // main garden.
            CollectionAssert.AreEquivalent(new[] { 1, 2, 3, 4 }, box);
            CollectionAssert.AreEquivalent(new[] { 1, 3, 4 }, room);
            CollectionAssert.AreEquivalent(new[] { 1, 3 }, garden);
        }

        [Test]
        public void AboutTwoKeysInTenGoBackIntoTheYards()
        {
            int yards = 0;
            const int Draws = 2000;
            for (int seed = 0; seed < Draws; seed++)
                if (Respot(ItemKind.BoxKey, null, null, seed) >= 3) yards++;
            Assert.That(yards / (double)Draws, Is.InRange(.15, .25));
        }

        [Test]
        public void IndoorsATabletopIsFavoured()
        {
            int top = 0, floor = 0;
            for (int seed = 0; seed < 2000; seed++)
            {
                int spot = Respot(ItemKind.BoxKey, null, null, seed);
                if (spot == 1) top++;
                else if (spot == 0 || spot == 2) floor++;
            }
            // One tabletop spot weighing four against two floor spots: about two in three.
            Assert.That(top / (double)(top + floor), Is.InRange(.6, .73));
        }

        [Test]
        public void WithItsOwnSideFullAKeyGoesToTheOtherAndWithNoSpotNowhere()
        {
            var indoorsFull = new[] { true, true, true, false, false, false };
            var yardsFull = new[] { false, false, false, true, true, true };
            var full = new[] { true, true, true, true, true, true };
            for (int seed = 0; seed < 200; seed++)
            {
                Assert.GreaterOrEqual(Respot(ItemKind.BoxKey, indoorsFull, null, seed), 3);
                Assert.Less(Respot(ItemKind.BoxKey, yardsFull, null, seed), 3);
                Assert.AreEqual(-1, Respot(ItemKind.BoxKey, full, null, seed));
                // The only free spot is in the main garden: no place for a garden key.
                Assert.AreEqual(-1, Respot(ItemKind.GardenKey, new[] { true, true, true, true, false, true }, null, seed));
            }
        }
    }
}
