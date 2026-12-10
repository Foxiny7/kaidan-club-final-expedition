using System.Collections.Generic;
using System.Linq;
using HakoOnna.Art;
using HakoOnna.Multiplayer;
using HakoOnna.Rules;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HakoOnna.Tests
{
    // What a match's placement needs from the real house (V1.4 3.6): the key spots and their groups, the doors that can
    // be locked, containers that take what is put in them, a model for every thing, and a front gate that lets
    // explorers out once its leaves are open.
    public sealed class HouseLootTests
    {
        private const string HousePath = "Assets/_Art/Scenes/House_Blockout.unity";
        private static readonly string[] Yards = { "Forecourt", "BackYard", "MainGarden" };

        private Scene house;
        private Transform root;
        private HouseGraph routes;
        private DoorVisual[] doors;
        private string[] spotGroups;
        private Transform[] spots;

        [OneTimeSetUp]
        public void LoadHouse()
        {
            house = EditorSceneManager.OpenPreviewScene(HousePath);
            root = house.GetRootGameObjects().First(item => item.name == "House_Blockout").transform;
            routes = root.GetComponentInChildren<HouseGraph>();
            doors = root.GetComponentsInChildren<DoorVisual>();
            var groups = new List<string>();
            var found = new List<Transform>();
            foreach (Transform group in root.Find("Gameplay/KeySpawns"))
                foreach (Transform spot in group)
                {
                    groups.Add(group.name);
                    found.Add(spot);
                }
            spotGroups = groups.ToArray();
            spots = found.ToArray();
        }

        private ItemPlacement.Input Describe(int explorers) =>
            LocalSession.DescribeHouse(routes, doors, spotGroups, LocalSession.SpotsOnTop(routes, spots, spotGroups), explorers);

        [OneTimeTearDown]
        public void CloseHouse() => EditorSceneManager.ClosePreviewScene(house);

        [Test]
        public void KeySpotsAreGroupedByRoomOrYardAndOutnumberTheKeys()
        {
            // At most 44 box keys (41 padlocks and 3 spares), 2 room keys and 2 garden keys lie on spots (the user,
            // 2026-12-01: keys = locks + 3).
            Assert.That(spotGroups.Length, Is.GreaterThanOrEqualTo(54));
            foreach (string group in spotGroups.Distinct())
                Assert.IsTrue(Yards.Contains(group) || routes.RoomIndex(group) >= 0, group + " is neither a room id nor a yard");
            Assert.That(spotGroups.Count(group => group == "MainGarden"), Is.GreaterThan(0));
        }

        [Test]
        public void TheLockableDoorsAreInTheHouse()
        {
            foreach (string name in LocalSession.LockableDoorNames.Concat(LocalSession.GardenDoorNames))
                Assert.IsTrue(doors.Any(door => door.name == name), name);
            // The two garden doors start locked; the three room doors do not.
            foreach (string name in LocalSession.GardenDoorNames)
                Assert.IsTrue(doors.First(door => door.name == name).Locked, name);
            foreach (string name in LocalSession.LockableDoorNames)
                Assert.IsFalse(doors.First(door => door.name == name).Locked, name);
        }

        [Test]
        public void TheRealHouseIsPlacedByTheRules()
        {
            var input = Describe(5);
            Assert.AreEqual(routes.containers.Length, input.Containers.Length);
            Assert.AreEqual(3, input.LockableRooms.Length);
            Assert.That(input.Containers.Count(container => container.Long), Is.GreaterThanOrEqualTo(2), "room for the sword and the shotgun");
            Assert.That(input.Containers.Count(container => container.GroundFloor), Is.GreaterThanOrEqualTo(10));
            foreach (string room in input.LockableRooms)
                Assert.IsTrue(input.Containers.Any(container => container.Room == room), room + " has a container");
            for (int seed = 1; seed <= 40; seed++)
            {
                var placed = ItemPlacement.Generate(input, seed);
                for (int i = 0; i < placed.ContainerItems.Length; i++)
                    Assert.That(placed.ContainerItems[i].Count(item => item.HasValue), Is.InRange(1, 3),
                        "seed " + seed + ", " + routes.containers[i].transform.parent.name);
                int things = placed.ContainerItems.Sum(places => places.Count(item => item.HasValue && item != ItemKind.RoomKey && item != ItemKind.GardenKey));
                Assert.AreEqual(ItemPlacement.ItemsFor(5).Count, things, "seed " + seed);
            }
        }

        // The user, 2026-12-01: two in ten keys in the yards, indoors favouring tabletops (about half the indoor keys,
        // from about a quarter of the spots). The game tells a tabletop spot by its height over the room's floor, so no
        // spot may sit near that line.
        [Test]
        public void KeysLieMostlyIndoorsOnTabletops()
        {
            var onTop = LocalSession.SpotsOnTop(routes, spots, spotGroups);
            for (int i = 0; i < spots.Length; i++)
            {
                int room = routes.RoomIndex(spotGroups[i]);
                float height = spots[i].position.y - (room >= 0 ? routes.rooms[room].center.y : 0f);
                Assert.IsTrue(height < .05f || height > .25f, spots[i].name + " lies " + height.ToString("F3") + " m over its floor");
            }
            Assert.That(Enumerable.Range(0, spots.Length).Count(i => onTop[i] && !Yards.Contains(spotGroups[i])), Is.GreaterThanOrEqualTo(30),
                "tabletop spots indoors");

            var input = Describe(4);
            int indoorOnSpots = 0, indoorOnTop = 0;
            for (int seed = 1; seed <= 40; seed++)
            {
                var placed = ItemPlacement.Generate(input, seed);
                int keys = 0, inYards = 0;
                for (int i = 0; i < spots.Length; i++)
                {
                    if (!placed.SpotKeys[i].HasValue) continue;
                    keys++;
                    if (Yards.Contains(spotGroups[i])) inYards++;
                    else
                    {
                        indoorOnSpots++;
                        if (onTop[i]) indoorOnTop++;
                    }
                }
                keys += placed.ContainerItems.Sum(places => places.Count(item => item == ItemKind.RoomKey || item == ItemKind.GardenKey));
                Assert.AreEqual((int)System.Math.Round(keys * .2, System.MidpointRounding.AwayFromZero), inYards, "seed " + seed + ": keys in the yards");
            }
            Assert.That((double)indoorOnTop / indoorOnSpots, Is.GreaterThan(.45), "indoor keys on tabletops");
        }

        [Test]
        public void EveryThingHasAModelAndASize()
        {
            // The house plan is no longer in the containers' list (2026-12-04: the yamabushi carries it) but still lies
            // on the floor once he is gone through.
            var kinds = ItemPlacement.ItemsFor(5).Distinct().Concat(new[] { ItemKind.BoxKey, ItemKind.RoomKey, ItemKind.GardenKey, ItemKind.GateKey, ItemKind.Map });
            foreach (var kind in kinds)
            {
                Assert.IsNotNull(LocalSession.ItemModel(kind), kind + ": no model in Resources/Items");
                var size = LocalSession.ItemFootprint(kind);
                Assert.That(size.x, Is.GreaterThan(.01f), kind + " footprint");
                Assert.That(size.y, Is.GreaterThan(.01f), kind + " footprint");
            }
        }

        // The art lays a container's things out by their sizes (ContainerVisual.ShuffleItemSlots). What the rules put
        // together must fit: over many matches of five explorers, almost every container is laid out without overlap.
        [Test]
        public void WhatTheRulesPutTogetherFitsTheContainers()
        {
            var input = Describe(5);
            int laidOut = 0, crowded = 0;
            var worst = new List<string>();
            for (int seed = 1; seed <= 30; seed++)
            {
                var placed = ItemPlacement.Generate(input, seed);
                for (int i = 0; i < routes.containers.Length; i++)
                {
                    var box = routes.containers[i];
                    Assert.AreEqual(MatchRules.ContainerCapacity, box.ItemSlots.Length, box.transform.parent.name + " places");
                    var sizes = placed.ContainerItems[i].Select(item => item.HasValue ? LocalSession.ItemFootprint(item.Value) : Vector2.zero).ToArray();
                    laidOut++;
                    if (box.ShuffleItemSlots(seed + i * 7919, sizes)) continue;
                    crowded++;
                    if (worst.Count < 12)
                        worst.Add(box.transform.parent.name + ": " + string.Join(" + ", placed.ContainerItems[i].Where(item => item.HasValue)));
                }
            }
            Debug.Log("[HouseLootTests] crowded containers: " + crowded + " of " + laidOut + "\n" + string.Join("\n", worst));
            Assert.That(crowded, Is.LessThanOrEqualTo(laidOut / 200), string.Join("; ", worst));
        }

        [Test]
        public void TheOpenGateLetsExplorersOut()
        {
            var gate = root.Find("Gameplay/Gate_Main");
            var leaves = new[] { gate.Find("GateDoor_L"), gate.Find("GateDoor_R") };
            foreach (var leaf in leaves)
            {
                Assert.IsNotNull(leaf);
                Assert.IsNotNull(leaf.GetComponentInChildren<Collider>(), leaf.name + " can be aimed at");
            }
            var physics = house.GetPhysicsScene();
            Vector3 inside = gate.position + gate.forward * 2f + Vector3.up * .9f, toRoad = -gate.forward;
            Physics.SyncTransforms();
            Assert.IsTrue(physics.SphereCast(inside, .22f, toRoad, out var shut, 3.5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore),
                "the shut gate stops explorers");
            Assert.IsTrue(shut.collider.transform.IsChildOf(gate), "stopped by " + shut.collider.name);
            foreach (var leaf in leaves) leaf.gameObject.SetActive(false);
            try
            {
                Physics.SyncTransforms();
                bool blocked = physics.SphereCast(inside, .22f, toRoad, out var hit, 3.5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                Assert.IsFalse(blocked, "with the leaves out of the way the gateway is blocked by " + (blocked ? hit.collider.name : ""));
                // Ground under the feet up to where an explorer counts as out (NetworkPlayer.EscapeLine, .5 m).
                Assert.IsTrue(physics.Raycast(gate.position - gate.forward * .7f + Vector3.up * .5f, Vector3.down, 1.2f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore), "ground just outside the gate");
            }
            finally
            {
                foreach (var leaf in leaves) leaf.gameObject.SetActive(true);
                Physics.SyncTransforms();
            }
        }
    }
}
