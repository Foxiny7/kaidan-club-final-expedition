using System.Collections.Generic;
using System.Linq;
using HakoOnna.Art;
using HakoOnna.Multiplayer;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace HakoOnna.Tests
{
    // Her transfer rule since 2026-12-04 (the user: “每次只可以移动到同一房间的容器，或者隔壁房间离你当前容器最近的一个容器”):
    // HouseGraph.CanTransfer, which the server checks and her whole screen is built on. First on a small house made
    // here, then on the real one. Neither counts the rooms or the containers: the house is about to gain some.
    public sealed class HiderTransferRuleTests
    {
        private readonly List<GameObject> made = new List<GameObject>();

        [TearDown]
        public void Clear()
        {
            foreach (var obj in made) Object.DestroyImmediate(obj);
            made.Clear();
        }

        // Inactive, so the art component's own start-up (lids, locks, item slots) never runs: only its place is used.
        private ContainerVisual Box(float x, float y, float z)
        {
            var obj = new GameObject("Box");
            obj.SetActive(false);
            obj.transform.position = new Vector3(x, y, z);
            made.Add(obj);
            return obj.AddComponent<ContainerVisual>();
        }

        // Rooms A, B, C in a row on the ground floor (A–B and B–C share a wall, A–C do not), E beside A, D over A by
        // a staircase whose pair is a1 and d0.
        //   A: a0 (0) a1 (2)    B: b0 (5) b1 (9)    C: c0 (12)    E: e0, e1 both 3 m from a0    D: d0
        private HouseGraph SmallHouse()
        {
            var holder = new GameObject("Graph");
            made.Add(holder);
            var graph = holder.AddComponent<HouseGraph>();
            graph.rooms = new[] { "A", "B", "C", "D", "E" }.Select((id, i) => new HouseGraph.RoomInfo
                { id = id, label = id, floor = i == 3 ? 1 : 0, hasContainers = true }).ToArray();
            graph.links = new[]
            {
                new HouseGraph.Link { a = 0, b = 1, kind = HouseGraph.LinkKind.Wall },
                new HouseGraph.Link { a = 1, b = 2, kind = HouseGraph.LinkKind.Wall },
                new HouseGraph.Link { a = 0, b = 4, kind = HouseGraph.LinkKind.Wall },
                new HouseGraph.Link { a = 0, b = 3, kind = HouseGraph.LinkKind.Stairs },
            };
            graph.containers = new[]
            {
                Box(0, 0, 0), Box(2, 0, 0),      // 0 a0, 1 a1
                Box(5, 0, 0), Box(9, 0, 0),      // 2 b0, 3 b1
                Box(12, 0, 0),                   // 4 c0
                Box(0, 4, 0),                    // 5 d0
                Box(0, 0, 3), Box(0, 0, -3),     // 6 e0, 7 e1
            };
            graph.containerRoom = new[] { 0, 0, 1, 1, 2, 3, 4, 4 };
            graph.crossings = new[] { new HouseGraph.Crossing { a = 1, b = 5 } };
            return graph;
        }

        [Test]
        public void OneTransferReachesHerRoomAndTheNearestBoxNextDoor()
        {
            var graph = SmallHouse();
            const int a0 = 0, a1 = 1, b0 = 2, b1 = 3, c0 = 4, d0 = 5, e0 = 6, e1 = 7;

            // Her own room: any other container, never the one she is in.
            Assert.IsTrue(graph.CanTransfer(a0, a1));
            Assert.IsTrue(graph.CanTransfer(a1, a0));
            Assert.IsFalse(graph.CanTransfer(a0, a0));

            // The room next door: only the container nearest to hers.
            Assert.AreEqual(b0, graph.NearestIn(a0, 1));
            Assert.IsTrue(graph.CanTransfer(a0, b0));
            Assert.IsFalse(graph.CanTransfer(a0, b1), "the farther container next door");
            Assert.IsTrue(graph.CanTransfer(a1, b0));
            Assert.IsFalse(graph.CanTransfer(a1, b1));
            // Which one that is depends on where she is, so the way back is not the way there.
            Assert.AreEqual(a1, graph.NearestIn(b0, 0));
            Assert.IsTrue(graph.CanTransfer(b0, a1));
            Assert.IsFalse(graph.CanTransfer(b0, a0), "a0 reaches b0, b0 does not reach a0");
            Assert.IsTrue(graph.CanTransfer(c0, b1));
            Assert.IsFalse(graph.CanTransfer(c0, b0));
            Assert.IsTrue(graph.CanTransfer(b0, c0));
            Assert.IsTrue(graph.CanTransfer(b1, c0));

            // Two as near: the lower index.
            Assert.AreEqual(e0, graph.NearestIn(a0, 4));
            Assert.IsTrue(graph.CanTransfer(a0, e0));
            Assert.IsFalse(graph.CanTransfer(a0, e1));

            // Not beside each other: never.
            Assert.IsFalse(graph.CanTransfer(a1, c0));
            Assert.IsFalse(graph.CanTransfer(c0, a1));
            Assert.IsFalse(graph.CanTransfer(e0, b0));

            // Up and down the stairs: the fixed pair and nothing else, as before (2026-12-03), however near.
            Assert.IsTrue(graph.CanTransfer(a1, d0));
            Assert.IsTrue(graph.CanTransfer(d0, a1));
            Assert.IsFalse(graph.CanTransfer(a0, d0));
            Assert.IsFalse(graph.CanTransfer(d0, a0));

            // Counted in transfers, there and back: a0 → b0 → c0, but c0 → b1 → a1 → a0.
            var steps = new int[graph.containers.Length];
            graph.Transfers(a0, steps);
            Assert.AreEqual(2, steps[c0]);
            Assert.AreEqual(2, steps[d0], "a0 → a1 → d0");
            graph.Transfers(c0, steps);
            Assert.AreEqual(3, steps[a0]);
            graph.TransfersTo(a0, steps);
            Assert.AreEqual(3, steps[c0], "the same count, asked from the other end");
            Assert.AreEqual(0, steps[a0]);
            graph.TransfersTo(c0, steps);
            Assert.AreEqual(2, steps[a0]);
        }

        // The corridor hubs (the user, 2026-12-05: the upstairs corridor boxes “可以到最近的房间的所有容器”): a hub box
        // reaches every container of its rooms, and each of those reaches the hub back; nothing else changes.
        [Test]
        public void ACorridorHubReachesEveryBoxOfItsRoomsAndBack()
        {
            var graph = SmallHouse();
            const int a0 = 0, a1 = 1, b0 = 2, b1 = 3, c0 = 4, e0 = 6, e1 = 7;
            Assert.IsTrue(graph.CanTransfer(b1, a1), "without the hub only the nearest (a1)");
            Assert.IsFalse(graph.CanTransfer(b1, a0), "without the hub only the nearest");
            Assert.IsFalse(graph.CanTransfer(a0, e1));

            // b1 is a hub for room A; a0 for room E.
            graph.hubs = new[] { new HouseGraph.Hub { box = b1, room = 0 }, new HouseGraph.Hub { box = a0, room = 4 } };
            Assert.IsTrue(graph.HubReaches(b1, 0));
            Assert.IsFalse(graph.HubReaches(b0, 0));
            Assert.IsTrue(graph.CanTransfer(b1, a0));
            Assert.IsTrue(graph.CanTransfer(b1, a1), "every box of A from the hub");
            Assert.IsTrue(graph.CanTransfer(a0, b1), "and back to the hub from any of them");
            Assert.IsTrue(graph.CanTransfer(a1, b1));
            Assert.IsTrue(graph.CanTransfer(a0, e0));
            Assert.IsTrue(graph.CanTransfer(a0, e1));
            Assert.IsTrue(graph.CanTransfer(e1, a0));
            // The others keep the rule: b0 is no hub, a1 still reaches only the nearest box of E.
            Assert.IsFalse(graph.CanTransfer(b0, a0), "a0 reaches b0, b0 does not reach a0");
            Assert.IsFalse(graph.CanTransfer(a1, e1));
            Assert.IsFalse(graph.CanTransfer(e1, a1));
            // A hub reaches only the rooms it serves: not C, not a room it is not beside either.
            Assert.IsTrue(graph.CanTransfer(b1, c0), "C's nearest, as before");
            Assert.IsFalse(graph.CanTransfer(b1, e0));
        }

        // The number keys (the user, 2026-12-04: “同时开启所有有容器地方的视角”): every other room that holds a
        // container, the ones a transfer reaches first, then by transfers, then by metres.
        [Test]
        public void TheNumberKeysListEveryOtherRoomNearestFirst()
        {
            var graph = SmallHouse();
            var steps = new int[graph.containers.Length];
            var rooms = new List<int>();
            const int a0 = 0, c0 = 4, d0 = 5;

            graph.Transfers(a0, steps);
            // From a0: B and E are one transfer away (in the scene's room order); then D (two transfers, 4 m) before
            // C (two transfers, 12 m).
            Assert.AreEqual(2, graph.ViewRooms(a0, steps, rooms));
            CollectionAssert.AreEqual(new[] { 1, 4, 3, 2 }, rooms);

            graph.Transfers(c0, steps);
            // From c0: B; then A (two transfers); then E and D (three each), E a little nearer (12.4 m against 12.6 m).
            Assert.AreEqual(1, graph.ViewRooms(c0, steps, rooms));
            CollectionAssert.AreEqual(new[] { 1, 0, 4, 3 }, rooms);

            graph.Transfers(d0, steps);
            // From d0, the far end of the stairs: A by the crossing; then B and E (two transfers), the nearer first; then C.
            Assert.AreEqual(1, graph.ViewRooms(d0, steps, rooms));
            CollectionAssert.AreEqual(new[] { 0, 4, 1, 2 }, rooms);

            // The rooms that hold a crossing box, and where it leads from there.
            var leads = new List<int>();
            graph.RoomLeads(0, leads);
            CollectionAssert.AreEqual(new[] { HouseGraph.UpperFloor }, leads);
            graph.RoomLeads(3, leads);
            CollectionAssert.AreEqual(new[] { HouseGraph.GroundFloor }, leads);
            graph.RoomLeads(1, leads);
            Assert.IsEmpty(leads);
            Assert.IsTrue(graph.IsGate(1));
            Assert.IsTrue(graph.IsGate(d0));
            Assert.IsFalse(graph.IsGate(a0));
        }

        // The real house (needs the scene). The rule, container by container, worked out here a second time from the
        // containers' places; and every container still reaches every other one, a transfer at a time, in both
        // directions, although the way there is no longer the way back.
        [Test]
        public void EveryContainerOfTheHouseStillReachesEveryOther()
        {
            var house = EditorSceneManager.OpenPreviewScene(LocalSession.HouseScene);
            try
            {
                var root = System.Array.Find(house.GetRootGameObjects(), obj => obj.name == "House_Blockout");
                var graph = root.GetComponentInChildren<HouseGraph>();
                int count = graph.containers.Length;
                Assert.Greater(count, 0);
                string Name(int box) => graph.containers[box].transform.parent.name;

                int Nearest(int from, int room)
                {
                    int best = -1;
                    float metres = float.PositiveInfinity;
                    for (int i = 0; i < count; i++)
                    {
                        if (i == from || graph.RoomOf(i) != room) continue;
                        float d = (graph.containers[i].transform.position - graph.containers[from].transform.position).sqrMagnitude;
                        if (d < metres) { metres = d; best = i; }
                    }
                    return best;
                }

                int oneWay = 0;
                for (int a = 0; a < count; a++)
                    for (int b = 0; b < count; b++)
                    {
                        int ra = graph.RoomOf(a), rb = graph.RoomOf(b);
                        bool expected;
                        if (a == b) expected = false;
                        else if (ra == rb) expected = true;
                        // The upstairs corridor boxes and the rooms they serve (the user, 2026-12-05): either way, any box.
                        else if (graph.HubReaches(a, rb) || graph.HubReaches(b, ra)) expected = true;
                        else if (!graph.TryGetLink(ra, rb, out var kind)) expected = false;
                        else if (kind == HouseGraph.LinkKind.Wall) expected = Nearest(a, rb) == b;
                        else expected = graph.IsCrossing(a, b);
                        Assert.AreEqual(expected, graph.CanTransfer(a, b), Name(a) + " → " + Name(b));
                        if (expected && !graph.CanTransfer(b, a)) oneWay++;
                    }

                // From every container, one transfer reaches every room beside hers on her floor (its nearest
                // container), and no second container there, but for the corridor hubs: a hub reaches every box of
                // its rooms, and every box there reaches the hub.
                for (int a = 0; a < count; a++)
                    for (int room = 0; room < graph.rooms.Length; room++)
                    {
                        if (room == graph.RoomOf(a) || !graph.TryGetLink(graph.RoomOf(a), room, out var kind) || kind != HouseGraph.LinkKind.Wall) continue;
                        int inReach = Enumerable.Range(0, count).Count(b => graph.RoomOf(b) == room && graph.CanTransfer(a, b));
                        var there = Enumerable.Range(0, count).Where(b => graph.RoomOf(b) == room).ToArray();
                        int expect = there.Length == 0 ? 0
                            : graph.HubReaches(a, room) ? there.Length
                            : there.Count(b => b == Nearest(a, room) || graph.HubReaches(b, graph.RoomOf(a)));
                        Assert.AreEqual(expect, inReach, Name(a) + " → " + graph.rooms[room].id);
                    }

                var steps = new int[count];
                var back = new int[count];
                int most = 0;
                for (int a = 0; a < count; a++)
                {
                    graph.Transfers(a, steps);
                    graph.TransfersTo(a, back);
                    for (int b = 0; b < count; b++)
                    {
                        Assert.That(steps[b], Is.GreaterThanOrEqualTo(0), Name(a) + " never reaches " + Name(b));
                        Assert.That(back[b], Is.GreaterThanOrEqualTo(0), Name(b) + " never reaches " + Name(a));
                        most = Mathf.Max(most, steps[b]);
                    }
                }
                TestContext.WriteLine(count + " containers, " + oneWay + " transfers with no direct way back, at most " + most + " transfers between any two");
            }
            finally { EditorSceneManager.ClosePreviewScene(house); }
        }

        // The real house (needs the scene): the bar's rooms from every container. All the other rooms that hold
        // containers, once each; the ones a transfer reaches first; the rest never nearer in transfers than the one
        // before; and the house's crossing rooms carry their arrows' parts of the house.
        [Test]
        public void TheBarOfTheHouseListsEveryRoomFromEveryContainer()
        {
            var house = EditorSceneManager.OpenPreviewScene(LocalSession.HouseScene);
            try
            {
                var root = System.Array.Find(house.GetRootGameObjects(), obj => obj.name == "House_Blockout");
                var graph = root.GetComponentInChildren<HouseGraph>();
                int count = graph.containers.Length;
                var holding = new HashSet<int>(Enumerable.Range(0, count).Select(graph.RoomOf));
                var steps = new int[count];
                var rooms = new List<int>();
                var reachable = new List<int>();
                for (int box = 0; box < count; box++)
                {
                    string name = graph.containers[box].transform.parent.name;
                    graph.Transfers(box, steps);
                    int within = graph.ViewRooms(box, steps, rooms);
                    CollectionAssert.AreEquivalent(holding.Where(r => r != graph.RoomOf(box)), rooms, name);
                    graph.ReachableRooms(box, reachable);
                    CollectionAssert.AreEqual(reachable, rooms.Take(within), name);
                    int Away(int room) => Enumerable.Range(0, count).Where(i => graph.RoomOf(i) == room).Min(i => steps[i]);
                    for (int i = 0; i < rooms.Count; i++)
                    {
                        Assert.AreEqual(i < within, Away(rooms[i]) == 1, name + " → " + graph.rooms[rooms[i]].id);
                        if (i > within) Assert.LessOrEqual(Away(rooms[i - 1]), Away(rooms[i]), name + ": " + graph.rooms[rooms[i]].id + " out of order");
                    }
                }

                var leads = new List<int>();
                int marked = 0;
                foreach (int room in holding)
                {
                    graph.RoomLeads(room, leads);
                    bool gate = Enumerable.Range(0, count).Any(i => graph.RoomOf(i) == room && graph.IsGate(i));
                    Assert.AreEqual(gate, leads.Count > 0, graph.rooms[room].id);
                    if (gate) marked++;
                }
                Assert.Greater(marked, 0, "no room holds a crossing box");
                // The kitchen's wicker trunk is the back stairs' box and a way to the storehouse: both arrows.
                graph.RoomLeads(graph.RoomIndex("Daidokoro"), leads);
                CollectionAssert.AreEqual(new[] { HouseGraph.UpperFloor, HouseGraph.Storehouse }, leads);
                graph.RoomLeads(graph.RoomIndex("Kura"), leads);
                CollectionAssert.AreEqual(new[] { HouseGraph.GroundFloor }, leads);
            }
            finally { EditorSceneManager.ClosePreviewScene(house); }
        }
    }
}
