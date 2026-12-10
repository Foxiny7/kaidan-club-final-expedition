using HakoOnna.Multiplayer;
using NUnit.Framework;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;

namespace HakoOnna.Tests
{
    public sealed class HiderPresentationTests
    {
        [Test]
        public void PrivateHiderHasExplorerDimensionsAndRedBody()
        {
            var prefab = Resources.Load<GameObject>("HakoOnnaPlayer");
            var config = AssetDatabase.LoadAssetAtPath<GameConfig>("Assets/_Game/Config/GameConfig.asset");
            Assert.That(prefab.GetComponent<NetworkHider>(), Is.Not.Null);
            Assert.That(prefab.GetComponent<NetworkObject>().SynchronizeTransform, Is.False);
            var body = prefab.transform.Find("Body");
            Assert.That(body.localScale, Is.EqualTo(new Vector3(config.PlayerRadius * 2,
                config.PlayerHeight / 2, config.PlayerRadius * 2)));
            var color = body.GetComponent<Renderer>().sharedMaterial.color;
            Assert.That(color.r, Is.GreaterThan(color.g * 5));
            Assert.That(color.r, Is.GreaterThan(color.b * 5));
            Assert.That(body.gameObject.activeSelf, Is.False);
        }

        // Any two containers in one room; in a room beside it on the same floor only the container nearest to hers (the
        // user, 2026-12-04, in place of "any container there": “每次只可以移动到同一房间的容器，或者隔壁房间离你当前容器
        // 最近的一个容器”); up or down the stairs and across the yard only the crossing pairs, which since 2026-12-05 (the
        // user, after the second playtest) are the corridor boxes: the kitchen's north-east two and the new boxes of the
        // ground-floor corridor and the east engawa below, the two ends of each upstairs corridor above, and those four
        // below plus the hall's shoe cabinet to the storehouse. The four upstairs corridor boxes reach every box of the
        // rooms nearest to them, and back. Every container still reaches every other one, a transfer at a time.
        // (More on the rule: HiderTransferRuleTests.)
        [Test]
        public void AllHouseContainersReachEachOtherInLocalSteps()
        {
            var house = UnityEditor.SceneManagement.EditorSceneManager.OpenPreviewScene(LocalSession.HouseScene);
            try
            {
                var root = System.Array.Find(house.GetRootGameObjects(), obj => obj.name == "House_Blockout");
                var boxes = root.GetComponentsInChildren<HakoOnna.Art.ContainerVisual>();
                Assert.AreEqual(51, boxes.Length);   // 45 until 2026-12-04, then 47; four more in the corridors on 2026-12-05
                var graph = root.GetComponentInChildren<HakoOnna.Art.HouseGraph>();
                CollectionAssert.AreEqual(boxes, graph.containers);
                int kitchen = graph.RoomIndex("Daidokoro"), store = graph.RoomIndex("Kura"), hall = graph.RoomIndex("Genkan");
                Assert.IsTrue(graph.TryGetLink(kitchen, store, out var kind));
                Assert.AreEqual(HakoOnna.Art.HouseGraph.LinkKind.Yard, kind);
                Assert.IsTrue(graph.TryGetLink(hall, store, out kind), "the storehouse from the hall");
                Assert.AreEqual(HakoOnna.Art.HouseGraph.LinkKind.Yard, kind);
                Assert.IsFalse(graph.Adjacent(graph.RoomIndex("Furo"), store), "the bath no longer reaches the storehouse");
                Assert.IsFalse(graph.Adjacent(kitchen, graph.RoomIndex("Monooki")), "upstairs only by the corridor boxes");
                Assert.IsFalse(graph.Adjacent(graph.RoomIndex("Oku"), graph.RoomIndex("Kodomo")), "upstairs only by the corridor boxes");

                string Name(int box) => boxes[box].transform.parent.name;
                int Box(string name) => System.Array.FindIndex(boxes, b => b.transform.parent.name == name);
                var pairs = new[]
                {
                    ("Daidokoro_Tsuzura_02", "Rouka2F_YofukuTansu_01"), ("Daidokoro_Tsuzura_02", "Rouka2FN_Tsuzura_01"),
                    ("Daidokoro_Komebitsu_04", "Rouka2F_YofukuTansu_01"), ("Daidokoro_Komebitsu_04", "Rouka2FN_Tsuzura_01"),
                    ("Rouka_Tansu_01", "Rouka2F_ChaTansu_02"), ("Rouka_Tansu_01", "Rouka2FN_ChaTansu_02"),
                    ("EngawaE_Komebitsu_01", "Rouka2F_ChaTansu_02"), ("EngawaE_Komebitsu_01", "Rouka2FN_ChaTansu_02"),
                    ("Genkan_GetaBako_02", "Kura_YofukuTansu_03"), ("Daidokoro_Tsuzura_02", "Kura_YofukuTansu_03"),
                    ("Daidokoro_Komebitsu_04", "Kura_YofukuTansu_03"), ("Rouka_Tansu_01", "Kura_YofukuTansu_03"),
                    ("EngawaE_Komebitsu_01", "Kura_YofukuTansu_03"),
                };
                var hubs = new[]
                {
                    ("Rouka2F_YofukuTansu_01", "Monooki"), ("Rouka2F_YofukuTansu_01", "Shinshitsu"),
                    ("Rouka2F_ChaTansu_02", "Kodomo"), ("Rouka2F_ChaTansu_02", "Washitsu2F"),
                    ("Rouka2FN_Tsuzura_01", "Monooki"), ("Rouka2FN_ChaTansu_02", "Kodomo"),
                };
                bool Pair(int a, int b) => System.Array.Exists(pairs, p =>
                    (p.Item1 == Name(a) && p.Item2 == Name(b)) || (p.Item1 == Name(b) && p.Item2 == Name(a)));
                bool Hub(int a, int b) => System.Array.Exists(hubs, h =>
                    (h.Item1 == Name(a) && h.Item2 == graph.rooms[graph.RoomOf(b)].id) ||
                    (h.Item1 == Name(b) && h.Item2 == graph.rooms[graph.RoomOf(a)].id));
                // The container of b's room nearest to a in a straight line; of two as near, the first.
                bool Nearest(int a, int b)
                {
                    float metres = (boxes[b].transform.position - boxes[a].transform.position).sqrMagnitude;
                    for (int i = 0; i < boxes.Length; i++)
                    {
                        if (i == b || graph.RoomOf(i) != graph.RoomOf(b)) continue;
                        float other = (boxes[i].transform.position - boxes[a].transform.position).sqrMagnitude;
                        if (other < metres || (other == metres && i < b)) return false;
                    }
                    return true;
                }
                Assert.AreEqual(pairs.Length, graph.crossings.Length);
                foreach (var (a, b) in pairs) Assert.IsTrue(graph.IsCrossing(Box(a), Box(b)), a + " ↔ " + b);
                Assert.AreEqual(hubs.Length, graph.hubs.Length);

                var steps = new int[boxes.Length];
                for (int a = 0; a < boxes.Length; a++)
                {
                    for (int b = 0; b < boxes.Length; b++)
                    {
                        int ra = graph.RoomOf(a), rb = graph.RoomOf(b);
                        bool linked = graph.TryGetLink(ra, rb, out var link);
                        bool expected = a != b && (ra == rb || Hub(a, b) ||
                            (linked && (link == HakoOnna.Art.HouseGraph.LinkKind.Wall ? Nearest(a, b) : Pair(a, b))));
                        Assert.AreEqual(expected, graph.CanTransfer(a, b), Name(a) + " → " + Name(b));
                        if (expected && graph.AreaOf(a) != graph.AreaOf(b))
                            Assert.IsTrue(Pair(a, b), Name(a) + " → " + Name(b) + ": another floor or building outside a crossing pair");
                    }
                    graph.Transfers(a, steps);
                    for (int b = 0; b < boxes.Length; b++)
                        Assert.That(steps[b], Is.GreaterThanOrEqualTo(0), Name(a) + " never reaches " + Name(b));
                }
            }
            finally { UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(house); }
        }

        // Her bottom bar (HiderRoutes, 2026-12-03): only the rooms she can go to from where she is, and for each other part
        // of the house the crossing box to go by (the corridor boxes since 2026-12-05).
        [Test]
        public void HiderBarListsReachableRoomsAndTheCrossingToGoBy()
        {
            var house = UnityEditor.SceneManagement.EditorSceneManager.OpenPreviewScene(LocalSession.HouseScene);
            try
            {
                var root = System.Array.Find(house.GetRootGameObjects(), obj => obj.name == "House_Blockout");
                var graph = root.GetComponentInChildren<HakoOnna.Art.HouseGraph>();
                int Box(string name) => System.Array.FindIndex(graph.containers, c => c.transform.parent.name == name);
                int Room(string id) => graph.RoomIndex(id);
                var rooms = new System.Collections.Generic.List<int>();
                var areas = new System.Collections.Generic.List<int>();
                var steps = new int[graph.containers.Length];
                const int ground = HakoOnna.Art.HouseGraph.GroundFloor, upper = HakoOnna.Art.HouseGraph.UpperFloor,
                    store = HakoOnna.Art.HouseGraph.Storehouse;

                // The back room: its neighbours on the ground floor, the corridor and the east engawa among them (both hold
                // a container since 2026-12-05); the way up is the nearer of those two corridor boxes, the engawa's.
                int other = Box("Oku_Oshiire_01");
                Assert.GreaterOrEqual(other, 0);
                graph.ReachableRooms(other, rooms);
                CollectionAssert.AreEquivalent(new[] { Room("Zashiki"), Room("Nando"), Room("Rouka"), Room("EngawaE") }, rooms);
                graph.Transfers(other, steps);
                int engawaBox = Box("EngawaE_Komebitsu_01");
                Assert.AreEqual(engawaBox, graph.NearestGate(other, upper, steps));
                // In the engawa's box: its floor's rooms, then both upstairs corridors, then the storehouse.
                graph.ReachableRooms(engawaBox, rooms);
                CollectionAssert.AreEqual(new[]
                {
                    Room("Zashiki"), Room("Oku"), Room("Engawa"), Room("Rouka"), Room("Rouka2F"), Room("Rouka2FN"), Room("Kura"),
                }, rooms);
                graph.GateLeads(engawaBox, areas);
                CollectionAssert.AreEqual(new[] { upper, store }, areas);

                // The hall's shoe cabinet by the front door: the storehouse is on the bar; the way up is the kitchen's
                // rice bin (two transfers like the trunk beside it, and nearer).
                int cabinet = Box("Genkan_GetaBako_02");
                graph.ReachableRooms(cabinet, rooms);
                CollectionAssert.Contains(rooms, Room("Kura"));
                graph.AreasAcross(cabinet, areas);
                CollectionAssert.AreEqual(new[] { upper, store }, areas);
                graph.Transfers(cabinet, steps);
                Assert.AreEqual(Box("Daidokoro_Komebitsu_04"), graph.NearestGate(cabinet, upper, steps));
                Assert.AreEqual(cabinet, graph.NearestGate(cabinet, store, steps), "she is in it already");

                // The west end of the upstairs north corridor: every box of the storeroom, the children's room's nearest,
                // and the kitchen downstairs.
                int north = Box("Rouka2FN_Tsuzura_01");
                graph.ReachableRooms(north, rooms);
                CollectionAssert.AreEqual(new[] { Room("Monooki"), Room("Kodomo"), Room("Daidokoro") }, rooms);
                for (int i = 0; i < graph.containers.Length; i++)
                    if (graph.RoomOf(i) == Room("Monooki"))
                    {
                        Assert.IsTrue(graph.CanTransfer(north, i), "the hub → " + graph.containers[i].transform.parent.name);
                        Assert.IsTrue(graph.CanTransfer(i, north), graph.containers[i].transform.parent.name + " → the hub");
                    }
                graph.GateLeads(north, areas);
                CollectionAssert.AreEqual(new[] { ground }, areas);

                // Deep in the storehouse: no other room on the bar, the way back is its wardrobe, which leads to the hall
                // and the kitchen.
                int chest = Box("Kura_Nagamochi_02");
                graph.ReachableRooms(chest, rooms);
                Assert.IsEmpty(rooms);
                graph.AreasAcross(chest, areas);
                CollectionAssert.AreEqual(new[] { ground }, areas);
                graph.Transfers(chest, steps);
                int storeWardrobe = Box("Kura_YofukuTansu_03");
                Assert.AreEqual(storeWardrobe, graph.NearestGate(chest, ground, steps));
                graph.ReachableRooms(storeWardrobe, rooms);
                CollectionAssert.AreEquivalent(new[] { Room("Genkan"), Room("Daidokoro"), Room("Rouka"), Room("EngawaE") }, rooms);
                // The kitchen's wicker trunk is both the back stairs' box and a way out to the storehouse.
                graph.GateLeads(Box("Daidokoro_Tsuzura_02"), areas);
                CollectionAssert.AreEqual(new[] { upper, store }, areas);
            }
            finally { UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(house); }
        }

        [Test]
        public void CrouchKeepsFeetPlantedAndRequiresStandingClearance()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Game/Prefabs/Explorer.prefab");
            var pawn = Object.Instantiate(prefab);
            var ceiling = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                pawn.transform.position = new Vector3(1000, 10, 1000);
                var player = pawn.GetComponent<NetworkPlayer>();
                player.ConfigureDimensions();
                var controller = pawn.GetComponent<CharacterController>();
                controller.enabled = true;
                Assert.IsTrue(player.SetCrouch(true));
                Physics.SyncTransforms();
                Assert.That(controller.bounds.min.y, Is.EqualTo(pawn.transform.position.y).Within(.01f));
                Assert.That(controller.bounds.size.y, Is.EqualTo(player.Config.crouchHeight).Within(.01f));
                ceiling.transform.position = pawn.transform.position + Vector3.up * 1.45f;
                ceiling.transform.localScale = new Vector3(2, .2f, 2);
                Physics.SyncTransforms();
                Assert.IsFalse(player.SetCrouch(false));
                Assert.IsTrue(player.IsCrouched);
                ceiling.SetActive(false);
                Assert.IsTrue(player.SetCrouch(false));
                Physics.SyncTransforms();
                Assert.That(controller.bounds.size.y, Is.EqualTo(player.Config.PlayerHeight).Within(.01f));
            }
            finally
            {
                Object.DestroyImmediate(ceiling);
                Object.DestroyImmediate(pawn);
            }
        }

        [Test]
        public void ExplorerMapFollowsRoomAndClosesForExclusivePlayerStates()
        {
            var house = UnityEditor.SceneManagement.EditorSceneManager.OpenPreviewScene(LocalSession.HouseScene);
            var sessionRoot = new GameObject("Map test session");
            var pawn = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Game/Prefabs/Explorer.prefab"));
            var player = pawn.GetComponent<NetworkPlayer>();
            const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            void State(string name, object value) => typeof(NetworkPlayer).GetField(name, fields).SetValue(player, value);
            try
            {
                var root = System.Array.Find(house.GetRootGameObjects(), obj => obj.name == "House_Blockout");
                var map = root.GetComponentInChildren<HakoOnna.Art.HouseMapProxy>(true);
                var graph = map.graph;
                var session = sessionRoot.AddComponent<LocalSession>();
                typeof(LocalSession).GetProperty("Map", fields).SetValue(session, map);
                typeof(LocalSession).GetProperty("Routes", fields).SetValue(session, graph);
                State("session", session);
                player.ShowExplorerMap(true);
                Assert.IsFalse(player.Mapping, "Remote explorer");
                typeof(NetworkBehaviour).GetProperty("IsOwner").SetValue(player, true);
                typeof(NetworkBehaviour).GetProperty("IsSpawned").SetValue(player, true);
                int upstairs = System.Array.FindIndex(graph.rooms, r => r.floor == 1 && r.id.Contains("Washitsu"));
                Assert.GreaterOrEqual(upstairs, 0);
                pawn.transform.position = graph.rooms[upstairs].center;
                player.ShowExplorerMap(true);
                player.ReadOwnerInput(false);
                Assert.IsFalse(map.groups[0].gameObject.activeSelf);
                Assert.IsTrue(map.roomHighlights[upstairs].gameObject.activeInHierarchy);
                int next = System.Array.FindIndex(graph.rooms, r => r.floor == 1 && r.id != graph.rooms[upstairs].id
                    && map.roomHighlights[graph.RoomIndex(r.id)] && graph.Adjacent(upstairs, graph.RoomIndex(r.id)));
                Assert.GreaterOrEqual(next, 0);
                pawn.transform.position = graph.rooms[next].center;
                player.ReadOwnerInput(false);
                Assert.IsFalse(map.roomHighlights[upstairs].gameObject.activeSelf);
                Assert.IsTrue(map.roomHighlights[next].gameObject.activeInHierarchy);
                var yard = map.explorerOnly[0].transform.Find("Yard_Ground").GetComponent<Renderer>().bounds;
                pawn.transform.position = new Vector3(yard.max.x - 1, 0, yard.min.z + 1);
                Assert.AreEqual(-1, graph.RoomAt(pawn.transform.position));
                player.ReadOwnerInput(false);
                foreach (var plate in map.roomHighlights) if (plate) Assert.IsFalse(plate.gameObject.activeSelf);

                void Block(string field, object value, object reset)
                {
                    player.ShowExplorerMap(true);
                    Assert.IsTrue(player.Mapping, field);
                    State(field, value);
                    player.ReadOwnerInput(false);
                    Assert.IsFalse(player.Mapping, field + " closes an open map");
                    State(field, value);
                    player.ShowExplorerMap(true);
                    Assert.IsFalse(player.Mapping, field + " prevents opening");
                    State(field, reset);
                }
                Block("searching", 0, -1);
                // An inspection owns its input until the normal release.
                State("smokeHoldingSearch", true);
                Block("requested", 0, -1);
                State("smokeHoldingSearch", false);
                Block("safePanel", true, false);
                Block("grabFace", pawn.transform, null);
                Block("blackUntil", Time.unscaledTime + 30, 0f);
                Block("taken", true, false);
            }
            finally
            {
                typeof(NetworkBehaviour).GetProperty("IsSpawned").SetValue(player, false);
                Object.DestroyImmediate(pawn);
                Object.DestroyImmediate(sessionRoot);
                UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(house);
            }
        }

        [Test]
        public void ExplorerMapShowsLocalLandmarksAndRestoresHiderView()
        {
            var house = UnityEditor.SceneManagement.EditorSceneManager.OpenPreviewScene(LocalSession.HouseScene);
            try
            {
                var root = System.Array.Find(house.GetRootGameObjects(), obj => obj.name == "House_Blockout");
                var map = root.GetComponentInChildren<HakoOnna.Art.HouseMapProxy>(true);
                var graph = map.graph;
                map.SetExplorerView(true);
                map.Show(true);
                map.Explode(5, 0);
                Assert.AreEqual(Vector3.zero, map.groups[2].localPosition);
                // 仏壇 left the map on 2026-12-03 (the purification route is gone, nothing uses it any more).
                CollectionAssert.AreEquivalent(new[] { "玄関口", "勝手口", "表門", "金庫" }, map.landmarkLabels);
                Assert.AreEqual(map.landmarkLabels.Length, map.landmarks.Length);
                foreach (var marker in map.landmarks) Assert.IsTrue(marker.gameObject.activeInHierarchy);
                Assert.AreEqual(graph.rooms.Length, map.roomHighlights.Length);
                int floorless = 0;
                foreach (var plate in map.roomHighlights) if (!plate) floorless++;
                Assert.AreEqual(2, floorless);
                int room = graph.RoomIndex("Daidokoro");
                map.Highlight(room);
                for (int i = 0; i < map.roomHighlights.Length; i++)
                    if (map.roomHighlights[i]) Assert.AreEqual(i == room, map.roomHighlights[i].gameObject.activeSelf);
                map.Highlight(-1);
                Assert.IsFalse(map.roomHighlights[room].gameObject.activeSelf);

                var tint = new MaterialPropertyBlock();
                Assert.AreEqual(graph.containers.Length, map.containerMarkers.Length);
                foreach (var marker in map.containerMarkers)
                {
                    marker.GetPropertyBlock(tint);
                    Vector4 difference = tint.GetColor("_BaseColor") - HakoOnna.Art.HouseMapProxy.ExplorerUnopened;
                    Assert.That(difference.magnitude, Is.LessThan(.0001f));
                }
                for (int i = 0; i < graph.links.Length; i++)
                    if (graph.links[i].kind == HakoOnna.Art.HouseGraph.LinkKind.Yard)
                        Assert.IsFalse(map.linkLines[i].enabled);
                map.ShowGroup(0, false);
                foreach (var marker in map.landmarks) Assert.IsFalse(marker.gameObject.activeInHierarchy);
                map.ShowGroup(0, true);
                map.SetExplorerView(false);
                foreach (var marker in map.landmarks) Assert.IsFalse(marker.gameObject.activeInHierarchy);
                foreach (var marker in map.containerMarkers) Assert.IsFalse(marker.HasPropertyBlock());
                for (int i = 0; i < graph.links.Length; i++)
                    if (graph.links[i].kind == HakoOnna.Art.HouseGraph.LinkKind.Yard)
                        Assert.IsTrue(map.linkLines[i].enabled);
            }
            finally { UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(house); }
        }

        [Test]
        public void SafeUsesAuthoredPivotsAndHidesTakenKey()
        {
            var house = UnityEditor.SceneManagement.EditorSceneManager.OpenPreviewScene(LocalSession.HouseScene);
            try
            {
                var root = System.Array.Find(house.GetRootGameObjects(), obj => obj.name == "House_Blockout");
                var model = root.transform.Find("Gameplay/Safe_Kinko");
                var safe = model.gameObject.AddComponent<HouseSafe>();
                safe.Bind(Resources.Load<GameObject>("GroundItem").transform.Find("Parcel"));
                safe.ResetMatch(true);
                safe.SetDigit(3);
                Assert.Less(Quaternion.Angle(model.Find("Door/Dial").localRotation, Quaternion.Euler(0, 0, 108)), .01f);
                var key = model.Find("KeyAnchor").GetChild(model.Find("KeyAnchor").childCount - 1);
                Assert.IsFalse(key.gameObject.activeSelf);
                safe.Apply(true, false, 0);
                Assert.IsTrue(key.gameObject.activeSelf);
                safe.Apply(true, true, 0);
                Assert.IsFalse(key.gameObject.activeSelf);
            }
            finally { UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(house); }
        }

        [Test]
        public void RollClipIsMonoForSpatialPlayback()
        {
            var roll = Resources.Load<AudioClip>("HiderRoll");
            Assert.That(roll.channels, Is.EqualTo(1));
            Assert.That(roll.length, Is.InRange(.5f, 1.5f));
        }
    }
}
