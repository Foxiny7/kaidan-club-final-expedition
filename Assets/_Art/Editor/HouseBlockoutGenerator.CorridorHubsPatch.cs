using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HakoOnna.Art.EditorTools
{
    /// <summary>
    /// 2026-12-05 场景补丁 9l（第二次实际游玩后用户定；不重新生成，再跑一次也一样）：
    /// <list type="bullet">
    /// <item>走廊加四个容器（<see cref="HubBoxes"/>）：二楼北廊下两头各一个、一楼廊下东头一个、東縁側北段一个，排在容器表的最后（原来 47 个的下标不变）。
    ///   每个先放在定好的位置，压着东西就沿墙每 10 cm 往两边试，直到容器身体、正面 1 m、钥匙点、廊灯都不碰（试不出来就留在定好的位置，日志里写）。</item>
    /// <item>房间图：上下楼、去土蔵只走走廊的容器（<see cref="SpecialLinks"/>、<see cref="CrossingPairs"/>），
    ///   二楼走廊的四个容器通到最近的房间的任意容器（<see cref="HubRooms"/>）；三个新有容器的走廊各加一个俯视机位；3D 地图整个重建。</item>
    /// <item>東縁側北头通后院的玻璃拉门（GlassDoor_EngawaE_0）做成室外钥匙开了能拉开，门外加看不见的斜坡（和 9e 一样的做法）。</item>
    /// </list>
    /// 小地图的平面图要再导一次（9h + Tools~/minimap_plan.py）。
    /// 命令行：Unity -batchmode -executeMethod HakoOnna.Art.EditorTools.HouseBlockoutGenerator.PatchCorridorHubsBatch -quit
    ///   可选 -hakoReport 文件：转移图（每个容器一次能到哪些容器）和检查结果写到这里（默认 Logs/CorridorHubs/report.txt）。
    ///   或 PatchCorridorHubsAndShoot（补完再拍 ArtSnapshot 的审图截图，新容器的机位叫 hub_…）。
    /// </summary>
    public static partial class HouseBlockoutGenerator
    {
        /// <summary>
        /// 四个新容器：房间、种类、贴哪面墙（false = 北墙，正面朝南；true = 西墙，正面朝东）、沿墙的位置（世界坐标，米）和能试的范围。
        /// 顺序、种类和 <see cref="Placements"/> 最后四行一样。范围避开楼梯口、窗和门：
        /// 北廊下的楼梯口在 x 7.28–10.92、25.48–29.12，北墙窗在 16.8–19.2；廊下北墙窗在 31.1–32.1（容器宽 1.5 m，西边离窗 4 cm），
        /// 东头 x 34.5 是通東縁側的口（门口两边各留 0.6 m），钥匙点 Rouka/KeySpawn_Rouka_04 在 (33.92, 19.77)，所以廊下这个只能在 32.9 左右；
        /// 東縁側西墙 z 15.45–17.46 是实墙。
        /// </summary>
        static readonly (string room, ContainerKind kind, bool westWall, float along, float min, float max)[] HubBoxes =
        {
            ("Rouka2FN", ContainerKind.Tsuzura, false, 12.0f, 11.6f, 16.0f),
            ("Rouka2FN", ContainerKind.ChaTansu, false, 24.0f, 19.9f, 24.7f),
            ("Rouka", ContainerKind.Tansu, false, 32.9f, 32.88f, 32.92f),
            ("EngawaE", ContainerKind.Komebitsu, true, 16.45f, 15.95f, 16.96f),
        };

        /// <summary>新容器的地面高度照同一层、同样是木地板的房间里已有的容器。</summary>
        static string FloorReferenceFor(string room) => room == "Rouka2FN" ? "Monooki_" : room == "EngawaE" ? "Engawa_" : "Nando_";

        /// <summary>容器在 HubBoxes 里第 i 个的名字（房间里按顺序数）。</summary>
        static string HubBoxName(int i)
        {
            var (room, kind, _, _, _, _) = HubBoxes[i];
            int n = 0;
            for (int k = 0; k <= i; k++)
                if (HubBoxes[k].room == room) n++;
            return $"{room}_{kind}_{n:00}";
        }

        [MenuItem("Hako/Art/9l 场景补丁：走廊四个容器、上下楼只走走廊容器、東縁側北门能开", priority = 100)]
        public static void PatchCorridorHubs()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            PatchCorridorHubsInSceneFile();
        }

        /// <summary>命令行用：失败时抛异常，让 Unity 以非 0 退出。</summary>
        public static void PatchCorridorHubsBatch()
        {
            if (!PatchCorridorHubsInSceneFile()) throw new System.Exception("[Hako Art] 走廊容器补丁失败，场景没存（看上面的错误）");
        }

        /// <summary>命令行用：补好以后拍审图（ArtSnapshot.ShootShadowCheck 的参数）。</summary>
        public static void PatchCorridorHubsAndShoot()
        {
            PatchCorridorHubsBatch();
            ArtSnapshot.ShootShadowCheck();
        }

        static bool PatchCorridorHubsInSceneFile()
        {
            string report = ExplorerSetup.ArgValue("-hakoReport") ?? Path.GetFullPath("Logs/CorridorHubs/report.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(report));
            var log = new StringBuilder();
            try
            {
                var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                if (!PatchCorridorHubsInScene(scene, log)) return false;
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene))
                {
                    Debug.LogError("[Hako Art] 走廊容器补丁：场景没存上");
                    return false;
                }
                AssetDatabase.SaveAssets();
                return true;
            }
            finally
            {
                File.WriteAllText(report, log.ToString(), new UTF8Encoding(false));
                Debug.Log("[Hako Art] 走廊容器补丁报告：" + report + "\n" + log);
            }
        }

        /// <summary>在已经打开的场景里补。对不上时返回 false，调用方不要存场景。</summary>
        internal static bool PatchCorridorHubsInScene(Scene scene, StringBuilder log)
        {
            var root = HouseRootOf(scene);
            var gameplay = root != null ? root.Find("Gameplay") : null;
            var containers = root != null ? root.Find("Containers") : null;
            var graphNode = gameplay != null ? gameplay.Find("HouseGraph") : null;
            var graph = graphNode != null ? graphNode.GetComponent<HouseGraph>() : null;
            var vantages = gameplay != null ? gameplay.Find("RoomVantages") : null;
            var doors = root != null ? root.Find("Doors") : null;
            var structure = root != null ? root.Find("Structure") : null;
            if (containers == null || graph == null || vantages == null || doors == null || structure == null || gameplay.Find("HouseMapProxy") == null)
            {
                log.AppendLine("场景里找不到 Containers、Doors、Structure、HouseGraph、RoomVantages 或 HouseMapProxy，没改");
                Debug.LogError("[Hako Art] 走廊容器补丁：" + log);
                return false;
            }

            // 和 Generate / 别的补丁一样：材质、房间、门窗（门窗换成新尺度）
            D = DetailMats.Load();
            P = Palette.Load();
            DRooms = DefineRooms(P);
            DOps = DefineOpenings();
            foreach (var o in DOps)
            {
                o.line0 = o.line * OldPS;
                o.center0 = o.center * OldPS;
                o.line *= PlanScale;
                o.center *= PlanScale;
            }
            var rooms = DRooms.Where(r => r.group != GFence).ToList();
            if (rooms.Count != graph.rooms.Length || rooms.Where((r, i) => r.id != graph.rooms[i].id).Any())
            {
                log.AppendLine("生成代码里的房间和场景里的 HouseGraph 对不上（要整场景重新生成），没改");
                Debug.LogError("[Hako Art] 走廊容器补丁：" + log);
                return false;
            }
            Physics.SyncTransforms();

            // ---- 1. 四个容器 ----
            // 款式（A / B）照生成时的办法按表的顺序抽，这样重新生成出来也是同一款
            int first = Placements.Length - HubBoxes.Length;
            var rng = new System.Random(4521);
            var prefabs = new GameObject[HubBoxes.Length];
            for (int i = 0; i < Placements.Length; i++)
            {
                string variant = ContainerPrefabBuilder.Variants[rng.Next(ContainerPrefabBuilder.Variants.Length)];
                if (i < first) continue;
                var p = Placements[i];
                var h = HubBoxes[i - first];
                if (p.room != h.room || p.kind != h.kind)
                {
                    log.AppendLine($"Placements 最后四行和 HubBoxes 对不上（第 {i} 行 {p.room} {p.kind}），没改");
                    Debug.LogError("[Hako Art] 走廊容器补丁：" + log);
                    return false;
                }
                prefabs[i - first] = AssetDatabase.LoadAssetAtPath<GameObject>(ContainerPrefabBuilder.PathFor(p.kind, variant));
                if (prefabs[i - first] == null)
                {
                    log.AppendLine($"缺少预制体 {ContainerPrefabBuilder.PathFor(p.kind, variant)}，没改");
                    Debug.LogError("[Hako Art] 走廊容器补丁：" + log);
                    return false;
                }
            }

            var placed = new Transform[HubBoxes.Length];
            var fresh = new bool[HubBoxes.Length];
            for (int i = 0; i < HubBoxes.Length; i++)
            {
                string name = HubBoxName(i);
                var t = containers.Find(name);
                if (t == null)
                {
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(prefabs[i], containers);
                    go.name = name;
                    t = go.transform;
                    fresh[i] = true;
                }
                t.localScale = Vector3.one * FurnitureScale;
                placed[i] = t;
            }

            var blockers = root.Find("Props/Dressing_Blockers");
            var lamps = gameplay.Find("OilLamps");
            var skipPoints = new HashSet<string> { "HouseGraph", "RoomVantages", "HouseMapProxy", "OilLamps" };
            var points = gameplay.Cast<Transform>().Where(g => !skipPoints.Contains(g.name))
                .SelectMany(g => g.GetComponentsInChildren<Transform>(true)).Where(t => t.childCount == 0).ToList();
            var doorVisuals = root.GetComponentsInChildren<DoorVisual>(true);
            LampMeshes = CollectLampMeshes(root).Where(m => !placed.Any(t => (m.filter != null ? m.filter.transform : null)?.IsChildOf(t) ?? false)).ToList();
            var unresolved = new List<string>();
            log.AppendLine("== 新容器 ==");
            try
            {
                for (int i = 0; i < HubBoxes.Length; i++)
                {
                    var (roomId, kind, westWall, along, min, max) = HubBoxes[i];
                    var room = rooms.First(r => r.id == roomId);
                    var t = placed[i];
                    float floorY = FloorHeight(room);
                    string reference = FloorReferenceFor(roomId);
                    foreach (Transform c in containers)
                        if (c.name.StartsWith(reference)) { floorY = c.position.y; break; }
                    float depth = ContainerPrefabBuilder.Sizes[kind].z * FurnitureScale;
                    var rotation = Quaternion.Euler(0f, westWall ? 90f : 180f, 0f);
                    var facing = rotation * Vector3.forward;
                    Vector3 At(float s) => westWall
                        ? new Vector3(room.r.xMin + T + CorridorBoxGap + depth / 2f, floorY, s)
                        : new Vector3(s, floorY, room.r.yMax - T - CorridorBoxGap - depth / 2f);

                    // 定好的位置先试，再每 10 cm 往两边
                    var tries = new List<float> { along };
                    for (int k = 1; k <= 60; k++)
                        foreach (float s in new[] { along + k * .1f, along - k * .1f })
                            if (s >= min - 1e-4f && s <= max + 1e-4f) tries.Add(s);
                    List<string> best = null;
                    float bestAt = along;
                    foreach (float s in tries)
                    {
                        t.SetPositionAndRotation(At(s), rotation);
                        Physics.SyncTransforms();
                        var clashes = HubBoxClashes(t, room, facing, containers, blockers, doorVisuals, lamps, points);
                        if (best == null || clashes.Count < best.Count)
                        {
                            best = clashes;
                            bestAt = s;
                        }
                        if (clashes.Count == 0) break;
                    }
                    t.SetPositionAndRotation(At(bestAt), rotation);
                    EditorUtility.SetDirty(t);
                    Physics.SyncTransforms();
                    string moved = Mathf.Abs(bestAt - along) < 1e-3f ? "定好的位置" : $"沿墙挪了 {bestAt - along:+0.00;-0.00} m";
                    log.AppendLine($"  {t.name}（{prefabs[i].name}，{(fresh[i] ? "新加" : "已经有，重新摆")}）@ {t.position.x:0.000}, {t.position.y:0.000}, {t.position.z:0.000}，" +
                                   $"朝{(westWall ? "东" : "南")}，{moved}");
                    if (best != null && best.Count > 0)
                    {
                        unresolved.AddRange(best.Select(c => $"{t.name}：{c}"));
                        foreach (var c in best) log.AppendLine("    ！" + c);
                    }
                }
            }
            finally
            {
                LampMeshes = null;
            }

            // ---- 2. 房间图 ----
            var visuals = containers.GetComponentsInChildren<ContainerVisual>();
            int known = graph.containers.Length;
            bool sameHead = visuals.Length >= known && !graph.containers.Where((v, i) => v != visuals[i]).Any();
            if (!sameHead || visuals.Length != Placements.Length)
            {
                log.AppendLine($"场景里的容器 {visuals.Length} 个（容器表 {Placements.Length} 个），和房间图里的 {known} 个顺序对不上，没改（场景别存）");
                Debug.LogError("[Hako Art] 走廊容器补丁：" + log);
                return false;
            }
            var containerRoom = new int[visuals.Length];
            var has = new bool[rooms.Count];
            for (int i = 0; i < visuals.Length; i++)
            {
                string name = visuals[i].transform.parent.name;
                int ri = rooms.FindIndex(r => r.id == name.Split('_')[0]);
                if (i < known && ri != graph.containerRoom[i])
                {
                    log.AppendLine($"容器 {name} 的房间和房间图里记的不一样，没改（场景别存）");
                    Debug.LogError("[Hako Art] 走廊容器补丁：" + log);
                    return false;
                }
                if (i >= first && name != HubBoxName(i - first))
                {
                    log.AppendLine($"第 {i} 个容器是 {name}，应该是 {HubBoxName(i - first)}（Containers 下的顺序不对），没改（场景别存）");
                    Debug.LogError("[Hako Art] 走廊容器补丁：" + log);
                    return false;
                }
                containerRoom[i] = ri;
                if (ri >= 0) has[ri] = true;
            }
            var links = ComputeLinks(rooms, has);
            var crossings = ResolveCrossings(visuals, containerRoom, links);
            var hubs = ResolveHubs(visuals, rooms);
            if (crossings == null || hubs == null)
            {
                log.AppendLine("固定通道或走廊枢纽对不上（看日志），没改（场景别存）");
                return false;
            }
            bool Same(HouseGraph.Link l, HouseGraph.Link m) => l.a == m.a && l.b == m.b && l.kind == m.kind;
            string LinkName(HouseGraph.Link l) => $"{rooms[l.a].id}-{rooms[l.b].id}({l.kind})";
            var gone = graph.links.Where(l => !links.Any(m => Same(l, m))).Select(LinkName).ToArray();
            var added = links.Where(l => !graph.links.Any(m => Same(l, m))).Select(LinkName).ToArray();

            Undo.RecordObject(graph, "Hako corridor hubs patch");
            graph.containers = visuals;
            graph.containerRoom = containerRoom;
            graph.links = links.ToArray();
            graph.crossings = crossings;
            graph.hubs = hubs;

            // 三个新有容器的走廊的俯视机位（和生成时一样挑；别的房间的机位不动），按房间的顺序
            var probes = AddProbeColliders(root);
            bool backfaces = Physics.queriesHitBackfaces;
            var oldBlockers = BlockerRoot;
            Physics.queriesHitBackfaces = true;
            BlockerRoot = blockers;
            log.AppendLine("== 俯视机位 ==");
            try
            {
                foreach (int ri in HubBoxes.Select(h => rooms.FindIndex(r => r.id == h.room)).Distinct().OrderBy(x => x))
                {
                    var room = rooms[ri];
                    var oldVantage = vantages.Find("Vantage_" + room.id);
                    if (oldVantage != null) Object.DestroyImmediate(oldVantage.gameObject);
                    var vantage = RoomVantage(vantages, room, visuals, containerRoom, ri);
                    int order = 0;
                    for (int i = 0; i < ri; i++)
                        if (graph.rooms[i].vantage != null) order++;
                    vantage.SetSiblingIndex(order);
                    graph.rooms[ri].hasContainers = true;
                    graph.rooms[ri].vantage = vantage;
                    log.AppendLine($"  {vantage.name} @ {vantage.position.x:0.00}, {vantage.position.y:0.00}, {vantage.position.z:0.00}");
                }
            }
            finally
            {
                foreach (var c in probes)
                    if (c != null) Object.DestroyImmediate(c);
                Physics.queriesHitBackfaces = backfaces;
                BlockerRoot = oldBlockers;
                Physics.SyncTransforms();
            }
            EditorUtility.SetDirty(graph);

            // ---- 3. 東縁側北头的玻璃拉门：能拉开，门外斜坡 ----
            log.AppendLine("== 東縁側北门 ==");
            const string northDoor = "GlassDoor_EngawaE_0";
            var dt = doors.Find(northDoor);
            if (dt == null || !dt.TryGetComponent<DoorVisual>(out var dv))
            {
                log.AppendLine($"  找不到玻璃拉门 {northDoor}，没改（场景别存）");
                Debug.LogError("[Hako Art] 走廊容器补丁：" + log);
                return false;
            }
            if (dv.SwapsColliders) log.AppendLine($"  {northDoor} 已经能拉开了");
            else
            {
                var panes = new List<Collider>();
                foreach (var link in structure.GetComponentsInChildren<DoorLink>(true))
                    if (link.Door == dv && link.TryGetComponent<Collider>(out var pane)) panes.Add(pane);
                if (!MakeGardenGlassDoorOpenable(dv, panes))
                {
                    log.AppendLine($"  {northDoor} 做不成能拉开的（看日志），没改（场景别存）");
                    return false;
                }
                EditorUtility.SetDirty(dv);
                log.AppendLine($"  {northDoor}：能拉开了（{dt.Cast<Transform>().Count(c => c.name.StartsWith("Leaf_"))} 扇，看不见的 Window_Glass {panes.Count} 块关着才挡人）");
            }
            log.AppendLine("  " + BuildGardenRamp(root, structure, dv));

            // ---- 4. 3D 地图：整个重建（三条走廊的地面颜色、四个容器的小方块、北门的门洞、连接线的下标）----
            if (!PatchMapProxyInScene(scene))
            {
                log.AppendLine("3D 地图重建失败（看日志），没改（场景别存）");
                return false;
            }

            // ---- 5. 转移图：每个容器一次能到哪些容器；走不通的 ----
            log.AppendLine($"== 房间图：有容器的房间 {has.Count(x => x)} 个，容器 {visuals.Length} 个，相邻 {links.Count} 条，固定通道 {crossings.Length} 对，走廊枢纽 {hubs.Length} 条 ==");
            log.AppendLine($"  去掉的连接：{(gone.Length == 0 ? "无" : string.Join(" ", gone))}");
            log.AppendLine($"  加上的连接：{(added.Length == 0 ? "无" : string.Join(" ", added))}");
            string Box(int i) => visuals[i].transform.parent.name;
            log.AppendLine("== 转移图（一次能到的容器；楼层 / 土蔵不同的标 *）==");
            int stuck = 0;
            var steps = new int[visuals.Length];
            int worst = 0;
            for (int from = 0; from < visuals.Length; from++)
            {
                var to = Enumerable.Range(0, visuals.Length).Where(b => graph.CanTransfer(from, b))
                    .Select(b => (graph.AreaOf(b) != graph.AreaOf(from) ? "*" : "") + Box(b)).ToArray();
                log.AppendLine($"  [{from:00}] {Box(from)} → {string.Join(" ", to)}");
                graph.Transfers(from, steps);
                for (int b = 0; b < steps.Length; b++)
                {
                    if (steps[b] < 0)
                    {
                        stuck++;
                        if (stuck <= 20) unresolved.Add($"转移图：{Box(from)} 到不了 {Box(b)}");
                    }
                    worst = Mathf.Max(worst, steps[b]);
                }
            }
            log.AppendLine($"  任意两个容器之间最多转移 {worst} 次；到不了的 {stuck} 对");
            // 上下楼、去土蔵只走这些（用户 2026-12-05 第 7–10 点）
            var crossers = new HashSet<string>();
            for (int a = 0; a < visuals.Length; a++)
                for (int b = 0; b < visuals.Length; b++)
                    if (graph.CanTransfer(a, b) && graph.AreaOf(a) != graph.AreaOf(b)) crossers.Add(Box(a));
            log.AppendLine($"  能换楼层 / 去土蔵的容器：{string.Join(" ", crossers.OrderBy(x => x))}");

            if (unresolved.Count > 0)
            {
                log.AppendLine($"== 要看一下的地方 {unresolved.Count} 处 ==");
                foreach (var u in unresolved) log.AppendLine("  " + u);
                Debug.LogWarning($"[Hako Art] 走廊容器补丁：要看一下的地方 {unresolved.Count} 处：\n  " + string.Join("\n  ", unresolved));
            }
            return true;
        }

        /// <summary>
        /// 一个新容器压着什么：出了房间、压着别的容器 / 挡路的陈设 / 门 / 廊灯、身体里有别的东西、正面 1 m 内有东西、Gameplay 的点（钥匙点等）在身体里。
        /// facing：正面朝向（水平，沿 x 或 z）。
        /// </summary>
        static List<string> HubBoxClashes(Transform t, Room room, Vector3 facing, Transform containers, Transform blockers,
            DoorVisual[] doorVisuals, Transform lamps, List<Transform> points)
        {
            var clashes = new List<string>();
            var wb = WorldBounds(t);
            if (wb == null)
            {
                clashes.Add("量不到包围盒");
                return clashes;
            }
            var b = wb.Value;
            if (b.min.x < room.r.xMin || b.max.x > room.r.xMax || b.min.z < room.r.yMin || b.max.z > room.r.yMax)
                clashes.Add($"不在 {room.id} 的范围里");
            // 正面 1 m：6 cm 以上到 1.8 m（和 ComputeContainerFronts 一样）
            bool alongX = Mathf.Abs(facing.x) > .5f;
            Vector3 frontCentre = alongX
                ? new Vector3(facing.x > 0 ? b.max.x + .02f + FrontDepth / 2f : b.min.x - .02f - FrontDepth / 2f, b.min.y + .93f, b.center.z)
                : new Vector3(b.center.x, b.min.y + .93f, facing.z > 0 ? b.max.z + .02f + FrontDepth / 2f : b.min.z - .02f - FrontDepth / 2f);
            var front = new Bounds(frontCentre, alongX ? new Vector3(FrontDepth, 1.74f, b.size.z + .2f) : new Vector3(b.size.x + .2f, 1.74f, FrontDepth));
            foreach (Transform other in containers)
            {
                if (other == t) continue;
                var ob = WorldBounds(other);
                if (ob == null) continue;
                if (ob.Value.Intersects(b)) clashes.Add($"压着容器 {other.name}");
                else if (ob.Value.Intersects(front)) clashes.Add($"正面 1 m 内有容器 {other.name}");
            }
            if (blockers != null)
                foreach (var c in blockers.GetComponentsInChildren<BoxCollider>())
                {
                    var cb = BoxWorldBounds(c);
                    if (cb.Intersects(b)) clashes.Add($"压着陈设 {c.name}");
                    else if (cb.Intersects(front)) clashes.Add($"正面 1 m 内有挡路的陈设 {c.name}");
                }
            foreach (var door in doorVisuals)
            {
                var db = WorldBounds(door.transform);
                if (db == null) continue;
                if (db.Value.Intersects(b)) clashes.Add($"压着门 {door.name}");
                else if (db.Value.Intersects(front)) clashes.Add($"正面 1 m 内有门 {door.name}");
            }
            if (lamps != null)
                foreach (Transform lamp in lamps)
                {
                    var lb = WorldBounds(lamp);
                    if (lb == null) continue;
                    var grown = lb.Value;
                    grown.Expand(.1f);
                    if (grown.Intersects(b)) clashes.Add($"压着廊灯 {lamp.name}");
                    else if (lb.Value.Intersects(front)) clashes.Add($"正面 1 m 内有廊灯 {lamp.name}");
                }
            // 身体：四周收 3 cm、离地 5 cm（地上的纸屑、灰不算），顶上留 3 cm
            var body = new Bounds(b.center + Vector3.up * .01f, b.size - new Vector3(.06f, .08f, .06f));
            if (LampMeshHit(body, out string what, out string detail)) clashes.Add($"身体里有别的东西 {what}（{detail}）");
            if (LampMeshHit(front, out what, out detail)) clashes.Add($"正面 1 m 内有东西 {what}（{detail}）");
            // Gameplay 的点（钥匙点、火柴点……）：在身体里或贴着（10 cm 内）就会被压在箱子底下 / 里面
            var keep = b;
            keep.Expand(.2f);
            foreach (var p in points)
                if (p && keep.Contains(p.position)) clashes.Add($"Gameplay 的点 {p.parent.name}/{p.name} 在容器里或贴着它");
            return clashes;
        }

        /// <summary>审图机位（ArtSnapshot 的阴影检查用）：四个新容器各一张，站在正面斜前方 1.7 m 看它。场景里还没有的不给。</summary>
        internal static IEnumerable<(string name, Vector3 eye, Vector3 look)> CorridorHubViews()
        {
            var boxes = GameObject.Find("House_Blockout/Containers");
            if (boxes == null) yield break;
            string[] tags = { "2fn_west", "2fn_east", "1f_rouka", "engawa_e" };
            for (int i = 0; i < HubBoxes.Length; i++)
            {
                var t = boxes.transform.Find(HubBoxName(i));
                if (t == null) continue;
                var p = t.position;
                var forward = t.rotation * Vector3.forward;
                var side = Vector3.Cross(Vector3.up, forward);
                yield return ("hub_" + tags[i], p + forward * 1.7f + side * .9f + Vector3.up * 1.58f, p + Vector3.up * .7f);
            }
            // 東縁側北门：从里面看门，再从后院看门外的斜坡
            var door = GameObject.Find("House_Blockout/Doors/GlassDoor_EngawaE_0");
            if (door != null)
            {
                var d = door.transform.position;
                yield return ("hub_north_door_in", new Vector3(d.x - .4f, d.y + 1.58f, d.z - 3.2f), new Vector3(d.x, d.y + 1f, d.z));
                yield return ("hub_north_door_out", new Vector3(d.x + .6f, d.y + 1.2f, d.z + 3.4f), new Vector3(d.x, d.y + .3f, d.z));
            }
        }
    }
}
