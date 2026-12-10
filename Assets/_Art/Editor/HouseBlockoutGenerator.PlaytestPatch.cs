using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HakoOnna.Art.EditorTools
{
    /// <summary>
    /// 2026-12-04 场景补丁（第一次实际游玩后用户定的两条；不重新生成，再跑一次也一样）：
    /// <list type="bullet">
    /// <item>“灯的照明范围和亮度全部翻倍”：场景里 20 盏廊灯的照亮范围改成 <see cref="LampRange"/>、亮度改成 <see cref="LampPeak"/>。</item>
    /// <item>“二楼走廊多塞俩个容器”：二楼中廊下靠南墙加两个容器（<see cref="CorridorBoxes"/>），排在容器表的最后（原来 45 个的下标不变）。
    ///   中廊下从此是有容器的房间：房间图（Gameplay/HouseGraph）加上它的俯视机位，相邻关系按生成时同一条规则重新算
    ///   （<see cref="ComputeLinks"/>：寝室、二階和室、物置、子供部屋各自和中廊下相邻，不再隔着它直接相邻），
    ///   3D 地图（Gameplay/HouseMapProxy）用 9d 的办法整个重建。</item>
    /// </list>
    /// 场景里有别的会话的补丁，整场景重新生成会冲掉，所以单独补。小地图的平面图要再导一次（9h + Tools~/minimap_plan.py）。
    /// 命令行：Unity -batchmode -executeMethod HakoOnna.Art.EditorTools.HouseBlockoutGenerator.PatchPlaytestBatch -quit
    ///   或 PatchPlaytestAndShoot（补完再按 -hakoShadowSets 拍 ArtSnapshot 的审图截图）。
    /// </summary>
    public static partial class HouseBlockoutGenerator
    {
        const string CorridorBoxRoom = "Rouka2F";
        /// <summary>贴墙的容器背面离墙线：单侧墙厚 + 这一点缝（和 SnapToWalls 摆出来的一样）。</summary>
        const float CorridorBoxGap = .04f;

        /// <summary>
        /// 中廊下的两个容器：沿南墙的位置（世界 x，米）。顺序、种类和 <see cref="Placements"/> 最后两行一样。
        /// 西边的洋服箪笥在观叶植物和寝室拉门停靠处之间，正对裏階段井的扶手墙；东边的茶箪笥在二階和室拉门停靠处东边，正对主階段井的扶手墙。
        /// </summary>
        static readonly (ContainerKind kind, float x)[] CorridorBoxes =
        {
            (ContainerKind.YofukuTansu, 9.75f),
            (ContainerKind.ChaTansu, 27.2f),
        };

        [MenuItem("Hako/Art/9k 场景补丁：廊灯范围和亮度翻倍、二楼中廊下两个容器", priority = 99)]
        public static void PatchPlaytest()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            PatchPlaytestInSceneFile();
        }

        /// <summary>命令行用：失败时抛异常，让 Unity 以非 0 退出。</summary>
        public static void PatchPlaytestBatch()
        {
            if (!PatchPlaytestInSceneFile()) throw new System.Exception("[Hako Art] 游玩后补丁失败，场景没存（看上面的错误）");
        }

        /// <summary>命令行用：补好以后拍审图（ArtSnapshot.ShootShadowCheck 的参数；机位 box2f_west / box2f_east / box2f_long 是两个新容器）。</summary>
        public static void PatchPlaytestAndShoot()
        {
            PatchPlaytestBatch();
            ArtSnapshot.ShootShadowCheck();
        }

        static bool PatchPlaytestInSceneFile()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            if (!PatchPlaytestInScene(scene)) return false;
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene))
            {
                Debug.LogError("[Hako Art] 游玩后补丁：场景没存上");
                return false;
            }
            AssetDatabase.SaveAssets();
            return true;
        }

        /// <summary>在已经打开的场景里补。对不上时返回 false，调用方不要存场景。</summary>
        internal static bool PatchPlaytestInScene(Scene scene)
        {
            var root = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "House_Blockout")?.transform;
            var gameplay = root != null ? root.Find("Gameplay") : null;
            var containers = root != null ? root.Find("Containers") : null;
            var lampParent = gameplay != null ? gameplay.Find("OilLamps") : null;
            var graphNode = gameplay != null ? gameplay.Find("HouseGraph") : null;
            var graph = graphNode != null ? graphNode.GetComponent<HouseGraph>() : null;
            var vantages = gameplay != null ? gameplay.Find("RoomVantages") : null;
            if (containers == null || lampParent == null || graph == null || vantages == null || gameplay.Find("HouseMapProxy") == null)
            {
                Debug.LogError("[Hako Art] 游玩后补丁：场景里找不到 Containers、Gameplay/OilLamps、HouseGraph、RoomVantages 或 HouseMapProxy，没改");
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
                Debug.LogError("[Hako Art] 游玩后补丁：生成代码里的房间和场景里的 HouseGraph 对不上（要整场景重新生成），没改");
                return false;
            }
            int corridor = rooms.FindIndex(r => r.id == CorridorBoxRoom);
            var room = corridor >= 0 ? rooms[corridor] : null;
            if (room == null)
            {
                Debug.LogError($"[Hako Art] 游玩后补丁：没有房间 {CorridorBoxRoom}，没改");
                return false;
            }
            Physics.SyncTransforms();

            // ---- 1. 廊灯：照亮范围、亮度 ----
            int lamps = 0, lampsChanged = 0;
            foreach (var l in lampParent.GetComponentsInChildren<OilLampVisual>(true))
            {
                lamps++;
                bool changed = false;
                foreach (var light in l.GetComponentsInChildren<Light>(true))
                {
                    if (Mathf.Approximately(light.range, LampRange)) continue;
                    light.range = LampRange;
                    EditorUtility.SetDirty(light);
                    changed = true;
                }
                var so = new SerializedObject(l);
                var peak = so.FindProperty("glowPeak");
                if (peak != null && !Mathf.Approximately(peak.floatValue, LampPeak))
                {
                    peak.floatValue = LampPeak;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(l);
                    changed = true;
                }
                if (changed) lampsChanged++;
            }

            // ---- 2. 中廊下的两个容器 ----
            // 款式（A / B）照生成时的办法按表的顺序抽，这样重新生成出来也是同一款
            var rng = new System.Random(4521);
            var picks = new List<GameObject>();
            foreach (var p in Placements)
            {
                string variant = ContainerPrefabBuilder.Variants[rng.Next(ContainerPrefabBuilder.Variants.Length)];
                if (p.room != CorridorBoxRoom) continue;
                if (picks.Count >= CorridorBoxes.Length || p.kind != CorridorBoxes[picks.Count].kind)
                {
                    Debug.LogError("[Hako Art] 游玩后补丁：Placements 里中廊下的容器和 CorridorBoxes 对不上，没改");
                    return false;
                }
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ContainerPrefabBuilder.PathFor(p.kind, variant));
                if (prefab == null)
                {
                    Debug.LogError($"[Hako Art] 游玩后补丁：缺少预制体 {ContainerPrefabBuilder.PathFor(p.kind, variant)}，没改");
                    return false;
                }
                picks.Add(prefab);
            }
            if (picks.Count != CorridorBoxes.Length)
            {
                Debug.LogError($"[Hako Art] 游玩后补丁：Placements 里中廊下的容器应该有 {CorridorBoxes.Length} 个，有 {picks.Count} 个，没改");
                return false;
            }
            // 地面高度和二楼别的容器一样
            float floorY = FloorHeight(room);
            foreach (Transform c in containers)
                if (c.name.StartsWith("Monooki_")) { floorY = c.position.y; break; }

            var placed = new List<Transform>();
            var report = new List<string>();
            for (int i = 0; i < CorridorBoxes.Length; i++)
            {
                var (kind, x) = CorridorBoxes[i];
                string name = $"{CorridorBoxRoom}_{kind}_{i + 1:00}";
                var t = containers.Find(name);
                bool fresh = t == null;
                if (fresh)
                {
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(picks[i], containers);
                    go.name = name;
                    t = go.transform;
                }
                float depth = ContainerPrefabBuilder.Sizes[kind].z * FurnitureScale;
                // 靠南墙、正面朝北（和寝室南墙的洋服箪笥一样是 0°）
                t.SetPositionAndRotation(new Vector3(x, floorY, room.r.yMin + T + CorridorBoxGap + depth / 2f), Quaternion.identity);
                t.localScale = Vector3.one * FurnitureScale;
                EditorUtility.SetDirty(t);
                placed.Add(t);
                report.Add($"{name}（{picks[i].name}，{(fresh ? "新加" : "已经有，位置摆正")}）@ {t.position.x:0.00}, {t.position.y:0.00}, {t.position.z:0.00}");
            }
            Physics.SyncTransforms();

            // 查一遍：不压别的容器、挡路的陈设、门扇；身体里和正面 1 m 内没有别的陈设的三角面
            var clashes = new List<string>();
            var blockers = root.Find("Props/Dressing_Blockers");
            LampMeshes = CollectLampMeshes(root).Where(m => !placed.Any(t => (m.filter != null ? m.filter.transform : null)?.IsChildOf(t) ?? false)).ToList();
            try
            {
                foreach (var t in placed)
                {
                    var wb = WorldBounds(t);
                    if (wb == null) { clashes.Add($"{t.name}：量不到包围盒"); continue; }
                    var b = wb.Value;
                    if (!room.r.Contains(new Vector2(b.center.x, b.center.z)) || b.min.x < room.r.xMin || b.max.x > room.r.xMax || b.max.z > room.r.yMax)
                        clashes.Add($"{t.name}：不在 {room.id} 的范围里");
                    foreach (Transform other in containers)
                    {
                        if (other == t) continue;
                        var ob = WorldBounds(other);
                        if (ob != null && ob.Value.Intersects(b)) clashes.Add($"{t.name}：压着容器 {other.name}");
                    }
                    if (blockers != null)
                        foreach (var c in blockers.GetComponentsInChildren<BoxCollider>())
                            if (BoxWorldBounds(c).Intersects(b)) clashes.Add($"{t.name}：压着陈设 {c.name}");
                    foreach (var door in root.GetComponentsInChildren<DoorVisual>(true))
                    {
                        var db = WorldBounds(door.transform);
                        if (db != null && db.Value.Intersects(b)) clashes.Add($"{t.name}：压着门 {door.name}");
                    }
                    // 身体：四周收 3 cm、离地 5 cm（地上的纸屑、灰不算），顶上留 3 cm
                    var body = new Bounds(b.center + Vector3.up * .01f, b.size - new Vector3(.06f, .08f, .06f));
                    if (LampMeshHit(body, out string what, out string detail)) clashes.Add($"{t.name}：身体里有别的东西 {what}（{detail}）");
                    // 正面 1 m：6 cm 以上到 1.8 m（和 ComputeContainerFronts 一样）
                    var front = new Bounds(new Vector3(b.center.x, b.min.y + .93f, b.max.z + .02f + FrontDepth / 2f), new Vector3(b.size.x + .2f, 1.74f, FrontDepth));
                    if (LampMeshHit(front, out what, out detail)) clashes.Add($"{t.name}：正面 1 m 内有东西 {what}（{detail}）");
                    if (blockers != null)
                        foreach (var c in blockers.GetComponentsInChildren<BoxCollider>())
                            if (BoxWorldBounds(c).Intersects(front)) clashes.Add($"{t.name}：正面 1 m 内有挡路的陈设 {c.name}");
                }
            }
            finally
            {
                LampMeshes = null;
            }

            // ---- 3. 房间图 ----
            var visuals = containers.GetComponentsInChildren<ContainerVisual>();
            int known = graph.containers.Length;
            bool sameHead = visuals.Length >= known && !graph.containers.Where((v, i) => v != visuals[i]).Any();
            if (!sameHead || visuals.Length != Placements.Length)
            {
                Debug.LogError($"[Hako Art] 游玩后补丁：场景里的容器 {visuals.Length} 个（容器表 {Placements.Length} 个），和房间图里的 {known} 个顺序对不上，没改（场景别存）");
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
                    Debug.LogError($"[Hako Art] 游玩后补丁：容器 {name} 的房间和房间图里记的不一样，没改（场景别存）");
                    return false;
                }
                containerRoom[i] = ri;
                if (ri >= 0) has[ri] = true;
            }
            var links = ComputeLinks(rooms, has);
            var crossings = ResolveCrossings(visuals, containerRoom, links);
            if (crossings == null) return false;
            bool Same(HouseGraph.Link l, HouseGraph.Link m) => l.a == m.a && l.b == m.b;
            string LinkName(HouseGraph.Link l) => $"{rooms[l.a].id}-{rooms[l.b].id}";
            var gone = graph.links.Where(l => !links.Any(m => Same(l, m))).Select(LinkName).ToArray();
            var added = links.Where(l => !graph.links.Any(m => Same(l, m))).Select(LinkName).ToArray();

            Undo.RecordObject(graph, "Hako playtest patch");
            graph.containers = visuals;
            graph.containerRoom = containerRoom;
            graph.links = links.ToArray();
            graph.crossings = crossings;

            // 中廊下的俯视机位（和生成时一样挑；别的房间的机位不动）
            var oldVantage = vantages.Find("Vantage_" + room.id);
            if (oldVantage != null) Object.DestroyImmediate(oldVantage.gameObject);
            var probes = AddProbeColliders(root);
            bool backfaces = Physics.queriesHitBackfaces;
            var oldBlockers = BlockerRoot;
            Physics.queriesHitBackfaces = true;
            BlockerRoot = blockers;
            Transform vantage;
            try
            {
                vantage = RoomVantage(vantages, room, visuals, containerRoom, corridor);
            }
            finally
            {
                foreach (var c in probes)
                    if (c != null) Object.DestroyImmediate(c);
                Physics.queriesHitBackfaces = backfaces;
                BlockerRoot = oldBlockers;
                Physics.SyncTransforms();
            }
            // 机位在 RoomVantages 下按房间的顺序排
            int order = 0;
            for (int i = 0; i < corridor; i++)
                if (graph.rooms[i].vantage != null) order++;
            vantage.SetSiblingIndex(order);
            graph.rooms[corridor].hasContainers = true;
            graph.rooms[corridor].vantage = vantage;
            EditorUtility.SetDirty(graph);

            // ---- 4. 3D 地图：整个重建（中廊下的地面颜色、两个容器的小方块、连接线的下标）----
            if (!PatchMapProxyInScene(scene)) return false;

            int maxHops = 0;
            for (int a = 0; a < rooms.Count; a++)
                for (int b = 0; b < rooms.Count; b++)
                    if (has[a] && has[b])
                    {
                        int h = graph.Hops(a, b);
                        if (h < 0) clashes.Add($"房间图：{rooms[a].id} 到 {rooms[b].id} 走不通");
                        maxHops = Mathf.Max(maxHops, h);
                    }
            Debug.Log($"[Hako Art] 游玩后补丁：廊灯 {lamps} 盏，照亮范围 {LampRange:0} m、亮度 {LampPeak:0}（这次改了 {lampsChanged} 盏）；\n" +
                      $"  容器 {visuals.Length} 个：{string.Join("；", report)}\n" +
                      $"  房间图：有容器的房间 {has.Count(x => x)} 个，相邻 {links.Count} 条（去掉 {(gone.Length == 0 ? "无" : string.Join(" ", gone))}；" +
                      $"加上 {(added.Length == 0 ? "无" : string.Join(" ", added))}），固定通道 {crossings.Length} 对，最远 {maxHops} 跳；" +
                      $"机位 {vantage.name} @ {vantage.position.x:0.00}, {vantage.position.y:0.00}, {vantage.position.z:0.00}");
            if (clashes.Count > 0)
                Debug.LogWarning($"[Hako Art] 游玩后补丁：要看一下的地方 {clashes.Count} 处：\n  " + string.Join("\n  ", clashes));
            return true;
        }

        /// <summary>审图机位（ArtSnapshot 的阴影检查用）：两个新容器各一张，再顺着中廊下看一张。场景里还没有这两个容器时什么都不给。</summary>
        internal static IEnumerable<(string name, Vector3 eye, Vector3 look)> CorridorBoxViews()
        {
            var boxes = GameObject.Find("House_Blockout/Containers");
            if (boxes == null) yield break;
            string[] tags = { "west", "east" };
            float y = 0f, z = 0f, x0 = 0f, x1 = 0f;
            int n = 0;
            for (int i = 0; i < CorridorBoxes.Length; i++)
            {
                var t = boxes.transform.Find($"{CorridorBoxRoom}_{CorridorBoxes[i].kind}_{i + 1:00}");
                if (t == null) continue;
                var p = t.position;
                // 站在斜对面（靠北墙）看它
                yield return ("box2f_" + tags[i], new Vector3(p.x + (i == 0 ? 2.2f : -2.2f), p.y + 1.58f, p.z + 1.7f), p + Vector3.up * .9f);
                y = p.y; z = p.z + 1.1f;
                if (n++ == 0) x0 = p.x; else x1 = p.x;
            }
            if (n == 2) yield return ("box2f_long", new Vector3(x0 + 3.5f, y + 1.58f, z), new Vector3(x1, y + 1.0f, z - .6f));
        }
    }
}
