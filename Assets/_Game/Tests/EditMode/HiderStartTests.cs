using System.Collections.Generic;
using System.Linq;
using HakoOnna.Art;
using HakoOnna.Multiplayer;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace HakoOnna.Tests
{
    // Her start (the user, 2026-11-26, UI proposal 8.4; 2026-12-05: or the storeroom, the inner room, the guest room):
    // always one of those rooms, and over many matches every one of them that has containers.
    public sealed class HiderStartTests
    {
        private Scene house;
        private HouseGraph graph;

        [OneTimeSetUp]
        public void LoadHouse()
        {
            house = EditorSceneManager.OpenPreviewScene(LocalSession.HouseScene);
            var root = System.Array.Find(house.GetRootGameObjects(), o => o.name == "House_Blockout");
            graph = root.GetComponentInChildren<HouseGraph>();
        }

        [OneTimeTearDown]
        public void CloseHouse() => EditorSceneManager.ClosePreviewScene(house);

        [Test]
        public void StartsInEveryStartRoom()
        {
            var rooms = new HashSet<int>(Enumerable.Range(0, graph.containers.Length)
                .Select(box => graph.RoomOf(box)).Where(room => room >= 0 && HiderStarts.IsStartRoom(graph.rooms[room])));
            Assert.That(rooms.Count, Is.GreaterThan(0), "no start room has a container");
            foreach (var id in HiderStarts.AlsoDownstairs)
                Assert.That(rooms.Contains(graph.RoomIndex(id)), id + " has no container");
            var random = new System.Random(1126);
            var seen = new HashSet<int>();
            for (int i = 0; i < 600; i++)
            {
                int box = HiderStarts.Pick(graph, _ => true, random.Next);
                int room = graph.RoomOf(box);
                Assert.That(room, Is.GreaterThanOrEqualTo(0), graph.containers[box].name);
                Assert.IsTrue(HiderStarts.IsStartRoom(graph.rooms[room]), graph.rooms[room].id);
                seen.Add(room);
            }
            CollectionAssert.AreEquivalent(rooms, seen);
        }

        [Test]
        public void SkipsContainersSheCannotHideIn()
        {
            var random = new System.Random(7);
            int barred = HiderStarts.Pick(graph, _ => true, random.Next);
            for (int i = 0; i < 200; i++)
                Assert.AreNotEqual(barred, HiderStarts.Pick(graph, box => box != barred, random.Next));
        }

        [Test]
        public void WithNoStartRoomAnywhereElse()
        {
            var random = new System.Random(3);
            for (int i = 0; i < 50; i++)
            {
                int box = HiderStarts.Pick(graph, b => !InStartRoom(b), random.Next);
                Assert.IsFalse(InStartRoom(box), graph.containers[box].name);
            }
        }

        private bool InStartRoom(int box)
        {
            int room = graph.RoomOf(box);
            return room >= 0 && HiderStarts.IsStartRoom(graph.rooms[room]);
        }
    }
}
