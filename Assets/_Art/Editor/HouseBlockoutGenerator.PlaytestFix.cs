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
    /// 2026-12-03 试玩（Builds/PhaseOne）发现的问题。生成代码和场景补丁用同一套做法，下次整场景重新生成结果一样：
    /// <list type="number">
    /// <item>主庭园那两组玻璃拉门（V1.4 3.4：GlassDoor_Engawa_1 座敷前、GlassDoor_EngawaE_1 東縁側东面）用室外钥匙开了锁也拉不开：
    /// 当初做成永远锁着、只能晃的门，门扇开的时候只挪 1 mm，Structure 里那层看不见的 Window_Glass 也一直挡着。
    /// 现在锁两边的两扇各叠到旁边那扇上（4 扇的门中间让出两扇宽），开到一半以后 Window_Glass 不挡了，
    /// 换成每扇门扇自己的碰撞体（DoorVisual.MakeOpenable）。关着的时候和原来一模一样。</item>
    /// <item>这两组门外面縁側比院子高 0.55 m，门外只有一块沓脱石，迈不上去（迈得上 0.15 m），出去了只能跳着回来：
    /// 门外加一块看不见的斜坡（BuildGardenRamps）。</item>
    /// <item>奥の間的客用被褥（Oku_GuestFuton）铺在箪笥 Oku_Tansu_03 前面开箱人站的地方，0.29 m 高迈不上去，箪笥前面站不了人：
    /// 搬家求解以后，压在容器交互站位（InteractPoint 那一块）上的实心场景家具（Props）挪到最近的空地（ClearPropsOffContainerStands）。</item>
    /// </list>
    /// 菜单 9e 只改这几处（场景里别的都不动）。命令行 PatchPlaytestFixesAndCheck：改之前、之后各查一遍每个容器站得到、够得着
    /// （AuditContainerReach），试走两组玻璃门（锁着过不去；开着出得去、回得来），挪了的家具拍前后对比（-hakoShotDir），报告写到 -hakoReport。
    /// </summary>
    public static partial class HouseBlockoutGenerator
    {
        /// <summary>V1.4 3.4：室外钥匙能开的玻璃拉门。名字要和玩法 LocalSession.Loot.cs 的 GardenDoors 一样。
        /// 2026-12-05 用户定：東縁側北头通后院的那组（GlassDoor_EngawaE_0）也用室外钥匙开（9l 补丁）。</summary>
        internal static readonly string[] GardenGlassDoors = { "GlassDoor_Engawa_1", "GlassDoor_EngawaE_1", "GlassDoor_EngawaE_0" };

        /// <summary>挪开的场景家具：挪了多少、放在它上面跟着挪的 Gameplay 点、原来挡着哪个容器。</summary>
        sealed class MovedProp
        {
            public Transform prop, container;
            public Vector3 shift;
            public List<Transform> riders;
        }

        // =====================================================================
        // 菜单 / 命令行
        // =====================================================================
        [MenuItem("Hako/Art/9e 试玩修补：玻璃拉门能拉开、门外斜坡、家具让开开箱站位（场景里别的不动）", priority = 94)]
        public static void PatchPlaytestFixes()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var log = new StringBuilder();
            var root = HouseRootOf(scene);
            if (root == null || !ApplyPlaytestFixes(root, log, out _))
            {
                Debug.LogError("[Hako Art] 试玩修补没做完，场景没存：\n" + log);
                return;
            }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[Hako Art] 试玩修补：\n" + log);
        }

        /// <summary>
        /// 命令行：查一遍（改之前）→ 修补、存场景 → 再查一遍、拍挪了的家具前后对比、试走玻璃门。修补失败时抛异常（Unity 非 0 退出）；
        /// 修补以后还有够不着的容器只写进报告，不算失败。
        /// </summary>
        public static void PatchPlaytestFixesAndCheck()
        {
            string shots = ExplorerSetup.ArgValue("-hakoShotDir") ?? Path.GetFullPath("Logs/PlaytestFix");
            string report = ExplorerSetup.ArgValue("-hakoReport") ?? Path.Combine(shots, "report.txt");
            Directory.CreateDirectory(shots);
            var log = new StringBuilder();
            try
            {
                var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                var root = HouseRootOf(scene);
                if (root == null) throw new System.Exception("[Hako Art] 场景里没有 House_Blockout");
                var cfg = LoadReachConfig();
                log.AppendLine($"玩家：半径 {cfg.radius}、身高 {cfg.height}、眼高 {cfg.eye}、够得着 {cfg.reach} m、迈得上 0.15 m");

                log.AppendLine("== 修补之前：容器站得到、够得着 ==");
                AuditContainerReach(root, cfg, log);

                log.AppendLine("== 修补 ==");
                if (!ApplyPlaytestFixes(root, log, out var moved)) throw new System.Exception("[Hako Art] 试玩修补没做完，场景没存");
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new System.Exception("[Hako Art] 试玩修补：场景没存上");
                AssetDatabase.SaveAssets();

                log.AppendLine("== 修补以后：容器站得到、够得着 ==");
                var blocked = AuditContainerReach(root, cfg, log);
                ShootMovedProps(root, moved, shots);
                log.AppendLine("== 两组玻璃拉门试走 ==");
                GlassDoorChecks(root, cfg, log, shots);
                if (blocked.Count > 0) Debug.LogWarning("[Hako Art] 修补以后还有够不着的容器：" + string.Join(" ", blocked));
            }
            finally
            {
                File.WriteAllText(report, log.ToString(), new UTF8Encoding(false));
                Debug.Log("[Hako Art] 试玩修补报告：" + report + "\n" + log);
            }
        }

        static Transform HouseRootOf(Scene scene)
        {
            foreach (var go in scene.GetRootGameObjects())
                if (go.name == "House_Blockout") return go.transform;
            return null;
        }

        /// <summary>只改两组玻璃拉门、门外斜坡和压在开箱站位上的场景家具，别的不动。已经改过的跳过 / 重做（可以重复跑）。</summary>
        static bool ApplyPlaytestFixes(Transform root, StringBuilder log, out List<MovedProp> moved)
        {
            // 和 Generate / PatchMapProxyInScene 一样：房间、门窗（门窗换成新尺度）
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

            bool ok = true;
            var doors = root.Find("Doors");
            var structure = root.Find("Structure");
            foreach (string name in GardenGlassDoors)
            {
                var t = doors != null ? doors.Find(name) : null;
                if (t == null || !t.TryGetComponent<DoorVisual>(out var dv) || structure == null)
                {
                    log.AppendLine($"  找不到玻璃拉门 {name}");
                    ok = false;
                    continue;
                }
                if (dv.SwapsColliders)
                {
                    log.AppendLine($"  {name} 已经能拉开了，跳过");
                    continue;
                }
                var panes = new List<Collider>();
                foreach (var link in structure.GetComponentsInChildren<DoorLink>(true))
                    if (link.Door == dv && link.TryGetComponent<Collider>(out var pane)) panes.Add(pane);
                if (MakeGardenGlassDoorOpenable(dv, panes))
                    log.AppendLine($"  {name}：能拉开了（{t.childCount} 扇，看不见的 Window_Glass {panes.Count} 块关着才挡人）");
                else ok = false;
            }
            BuildGardenRamps(root, log);

            moved = ClearPropsOffContainerStands(root, null);
            foreach (var m in moved)
                log.AppendLine($"  {m.prop.name} 压着 {m.container.name} 的开箱站位，挪开：x {m.shift.x:+0.00;-0.00} m，z {m.shift.z:+0.00;-0.00} m" +
                               (m.riders.Count > 0 ? "；上面的点跟着挪：" + string.Join(" ", m.riders.Select(t => t.parent.name + "/" + t.name)) : ""));
            if (moved.Count == 0) log.AppendLine("  没有实心家具压着开箱站位");
            return ok;
        }

        // =====================================================================
        // 玻璃拉门：开了锁能拉开
        // =====================================================================
        /// <summary>
        /// 一组玻璃拉门做成开了锁能拉开：锁两边的两扇各叠到旁边那扇上；每扇门扇加上碰撞体（按 Frame 网格的范围，开着才挡人）
        /// 和运动学刚体（会动的碰撞体）；panes（Structure 里这组门的 Window_Glass）关着才挡人。门扇 Leaf_0..n−1 从门洞低的一端排。
        /// </summary>
        static bool MakeGardenGlassDoorOpenable(DoorVisual dv, List<Collider> panes)
        {
            var door = dv.transform;
            var leafParts = new List<Transform>();
            foreach (Transform t in door)
                if (t.name.StartsWith("Leaf_")) leafParts.Add(t);
            leafParts.Sort((x, y) => LeafIndex(x).CompareTo(LeafIndex(y)));
            int n = leafParts.Count;
            if (n < 2 || panes == null || panes.Count == 0)
            {
                Debug.LogWarning($"[Hako Art] 玻璃拉门 {door.name}：门扇 {n} 扇、Window_Glass {(panes == null ? 0 : panes.Count)} 块，没法做成能拉开的");
                return false;
            }
            var opening = dv.WorldOpening;
            bool alongX = opening.size.x > opening.size.z;
            float w = (alongX ? opening.size.x : opening.size.z) / n;
            var along = door.InverseTransformDirection(alongX ? Vector3.right : Vector3.forward).normalized;
            var offsets = GardenGlassLeafOffsets(n, w, along);
            var leafColliders = new Collider[n];
            for (int i = 0; i < n; i++)
            {
                var leaf = leafParts[i];
                var frame = leaf.Find("Frame");
                if (frame == null || !frame.TryGetComponent<MeshFilter>(out var mf) || mf.sharedMesh == null)
                {
                    Debug.LogWarning($"[Hako Art] 玻璃拉门 {door.name}/{leaf.name} 没有 Frame 网格，没改");
                    return false;
                }
                var lb = BoundsInSpace(leaf, frame, mf.sharedMesh.bounds);
                if (!leaf.TryGetComponent<BoxCollider>(out var bc)) bc = leaf.gameObject.AddComponent<BoxCollider>();
                bc.center = lb.center;
                bc.size = lb.size;
                if (!leaf.TryGetComponent<Rigidbody>(out var rb)) rb = leaf.gameObject.AddComponent<Rigidbody>();
                rb.isKinematic = true;
                rb.useGravity = false;
                leafColliders[i] = bc;
            }
            dv.MakeOpenable(offsets, panes.ToArray(), leafColliders);
            return true;
        }

        static int LeafIndex(Transform t) => int.TryParse(t.name.Substring(5), out int i) ? i : 0;

        /// <summary>
        /// 每扇门扇开到哪：锁在第 n/2−1 和 n/2 扇交接处，这两扇各往外叠到旁边那扇上（相邻门扇在不同轨道上）；
        /// 一边没有可叠的就只开另一边；两扇的门右边那扇叠到左边。别的门扇不动（留 1 mm，晃的时候沿墙晃，和原来一样）。
        /// </summary>
        static Vector3[] GardenGlassLeafOffsets(int n, float w, Vector3 along)
        {
            var res = new Vector3[n];
            for (int i = 0; i < n; i++) res[i] = along * .001f;
            int lockAt = n / 2;
            bool left = lockAt - 2 >= 0, right = lockAt + 1 < n;
            if (left) res[lockAt - 1] = -along * w;
            if (right) res[lockAt] = along * w;
            if (!left && !right) res[1] = -along * w;
            return res;
        }

        /// <summary>from 本地坐标里的包围盒换到 space 的本地坐标。</summary>
        static Bounds BoundsInSpace(Transform space, Transform from, Bounds local)
        {
            var m = space.worldToLocalMatrix * from.localToWorldMatrix;
            var b = new Bounds(m.MultiplyPoint3x4(local.center), Vector3.zero);
            var e = local.extents;
            for (int i = 0; i < 8; i++)
                b.Encapsulate(m.MultiplyPoint3x4(local.center + new Vector3(
                    (i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z)));
            return b;
        }

        // =====================================================================
        // 门外斜坡：从院子走得回縁側
        // =====================================================================
        const float RampThick = .3f;
        const float RampStep = .05f;
        const float RampProbe = 2.6f;

        /// <summary>
        /// 能开的两组玻璃拉门外面各加一块看不见的斜坡（BoxCollider，没有网格）：縁側比院子高 0.55 m，门外那块沓脱石也迈不上去
        /// （迈得上 0.15 m），开了门只能跳着回来。斜坡宽 = 门开着时让出来的那段再两边各宽 0.2 m；上沿在门槛线上、和縁側地板一样高，
        /// 下沿落到院子地面；长度在 0.8–2.2 m 里取最短的、门外量到的地面（沓脱石）哪儿都不比坡面高出 0.1 m 的。
        /// 挂在縁側那间屋（Structure/Room_…）下面，名字 GardenRamp_门名；重复跑先删掉旧的再量。
        /// 生成时在 BuildDetails 之后调（院子里的石头都有了，钥匙点在后面放会躲开它），补丁时在门改好以后调。
        /// </summary>
        static void BuildGardenRamps(Transform root, StringBuilder log = null)
        {
            var doors = root.Find("Doors");
            var structure = root.Find("Structure");
            foreach (string name in GardenGlassDoors)
            {
                var t = doors != null ? doors.Find(name) : null;
                string msg = t == null || structure == null || !t.TryGetComponent<DoorVisual>(out var dv)
                    ? $"门外斜坡：找不到玻璃拉门 {name}，没加"
                    : BuildGardenRamp(root, structure, dv);
                log?.AppendLine("  " + msg);
                Debug.Log("[Hako Art] " + msg);
            }
        }

        static string BuildGardenRamp(Transform root, Transform structure, DoorVisual dv)
        {
            var door = dv.transform;
            const string prefix = "GlassDoor_";
            string roomId = door.name.Substring(prefix.Length, door.name.LastIndexOf('_') - prefix.Length);
            Transform roomNode = null;
            foreach (Transform r in structure)
                if (r.name.StartsWith($"Room_{roomId}_")) roomNode = r;
            if (roomNode == null) return $"{door.name}：Structure 里找不到 Room_{roomId}_…，没加斜坡";
            var old = roomNode.Find("GardenRamp_" + door.name);
            if (old != null) Object.DestroyImmediate(old.gameObject);
            Physics.SyncTransforms();

            var opening = dv.WorldOpening;
            bool alongX = opening.size.x > opening.size.z;
            var along = alongX ? Vector3.right : Vector3.forward;
            var across = alongX ? Vector3.forward : Vector3.right;
            int n = door.Cast<Transform>().Count(c => c.name.StartsWith("Leaf_"));
            if (n < 2) return $"{door.name}：门扇不到 2 扇，没加斜坡";
            float a = alongX ? opening.min.x : opening.min.z, w = (alongX ? opening.size.x : opening.size.z) / n;
            var offsets = GardenGlassLeafOffsets(n, w, along);
            int lo = n, hi = -1;
            for (int i = 0; i < n; i++)
                if (offsets[i].magnitude > .01f)
                {
                    lo = Mathf.Min(lo, i);
                    hi = Mathf.Max(hi, i);
                }
            float g0 = a + lo * w, g1 = a + (hi + 1) * w, width = g1 - g0 + .4f;
            var mid = alongX ? new Vector3((g0 + g1) / 2f, 0f, opening.center.z) : new Vector3(opening.center.x, 0f, (g0 + g1) / 2f);
            float doorY = opening.min.y;

            // 哪边是院子：门线两边 0.6 m 往下打，低的那边；縁側地板高度在里面 0.3 m 处量
            float plus = GroundAt(mid + across * .6f, doorY + 1f), minus = GroundAt(mid - across * .6f, doorY + 1f);
            var outward = plus < minus ? across : -across;
            float top = GroundAt(mid - outward * .3f, doorY + 1f);
            if (float.IsNegativeInfinity(top)) top = doorY;

            // 门外地面高度：每 5 cm 一排，横着 5 个点取最高
            int count = Mathf.RoundToInt(RampProbe / RampStep);
            var h = new float[count + 1];
            for (int k = 0; k <= count; k++)
            {
                float d = k * RampStep, best = float.NegativeInfinity;
                for (int j = -2; j <= 2; j++)
                    best = Mathf.Max(best, GroundAt(mid + outward * d + along * (j * (width / 2f - .05f) / 2f), top + .6f));
                h[k] = best;
            }
            var yard = h.Skip(Mathf.RoundToInt(2.2f / RampStep)).Where(v => !float.IsNegativeInfinity(v)).ToList();
            float ground = yard.Count > 0 ? yard.Min() : 0f, rise = top - ground;
            if (rise < .15f) return $"{door.name}：门里门外只差 {rise:0.00} m，走得过去，不加斜坡";

            float run = -1f;
            for (float L = .8f; L <= 2.2f + 1e-3f && run < 0f; L += .05f)
            {
                bool fits = true;
                for (int k = 0; k <= count && k * RampStep <= L + 1e-3f && fits; k++)
                    if (!float.IsNegativeInfinity(h[k]) && h[k] > top - rise * (k * RampStep / L) + .1f) fits = false;
                if (fits) run = L;
            }
            bool tooLong = run < 0f;
            if (tooLong) run = 2.2f;

            var sill = new Vector3(mid.x, top, mid.z);
            var downSlope = (outward * run + Vector3.down * rise).normalized;
            var normal = Vector3.Cross(downSlope, along);
            if (normal.y < 0f) normal = -normal;
            var go = new GameObject("GardenRamp_" + door.name);
            go.transform.SetParent(roomNode, false);
            go.transform.SetPositionAndRotation(sill + outward * (run / 2f) + Vector3.down * (rise / 2f) - normal * (RampThick / 2f),
                Quaternion.LookRotation(downSlope, normal));
            var box = go.AddComponent<BoxCollider>();
            box.size = new Vector3(width, RampThick, Mathf.Sqrt(run * run + rise * rise) + .04f);
            GameObjectUtility.SetStaticEditorFlags(go, GameObjectUtility.GetStaticEditorFlags(roomNode.gameObject));
            Physics.SyncTransforms();

            // Gameplay 里的点（钥匙点等）别落在斜坡底下
            var under = new List<string>();
            var gameplay = root.Find("Gameplay");
            if (gameplay != null)
                foreach (var t in gameplay.GetComponentsInChildren<Transform>(true))
                {
                    if (t.childCount != 0 || t.GetComponentInParent<HouseMapProxy>(true) != null) continue;
                    var rel = t.position - sill;
                    float d = Vector3.Dot(rel, outward), s = Vector3.Dot(rel, along);
                    if (d < 0f || d > run || Mathf.Abs(s) > width / 2f) continue;
                    if (t.position.y < top - rise * (d / run) + .3f) under.Add(t.parent.name + "/" + t.name);
                }

            var profile = string.Join(" ", Enumerable.Range(1, 10).Select(i => h[i * 4]).Select(v => float.IsNegativeInfinity(v) ? "—" : v.ToString("0.00")));
            return $"{door.name}：门外加了看不见的斜坡（宽 {width:0.00} m、长 {run:0.00} m、{Mathf.Atan2(rise, run) * Mathf.Rad2Deg:0}°，" +
                   $"縁側 {top:0.00} m → 院子 {ground:0.00} m）；门外地面高度（离门 0.2、0.4 … 2.0 m）：{profile}" +
                   (tooLong ? "；沓脱石太高太远，2.2 m 长的坡也盖不住，要看看" : "") +
                   (under.Count > 0 ? "；斜坡底下有点，要挪：" + string.Join(" ", under) : "");
        }

        /// <summary>从 from 高度往下打到的第一个面的高度；打不到返回负无穷。</summary>
        static float GroundAt(Vector3 p, float from) =>
            Physics.Raycast(new Vector3(p.x, from, p.z), Vector3.down, out var hit, from + 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                ? hit.point.y
                : float.NegativeInfinity;

        // =====================================================================
        // 场景家具让开开箱站位
        // =====================================================================
        /// <summary>
        /// 压在容器交互站位（InteractPoint 那一块，StandZone）上、比迈得上的 0.15 m 高的实心场景家具（Props 下面根节点带 BoxCollider 的）
        /// 挪到最近的空地（5 cm 一档、2.5 m 以内，先试前后左右）：不出原来那间屋的地板，不进任何容器正面 1 m、门口两边 0.8 m、
        /// 容器交互站位、Gameplay 里的点（钥匙点、出生点……，3D 地图除外；放在这件家具上面的点跟着它走）、extra，
        /// 不碰墙、门、别的家具、挡块和容器（碰撞体）。只擦到容器正面 1 m 的边、没压着站位的（例如书桌前的椅子挨着壁橱）不挪。
        /// extra：生成时求解好的陈设（那时还没有挡块碰撞体）；补丁时传 null。
        /// </summary>
        static List<MovedProp> ClearPropsOffContainerStands(Transform root, List<Bounds> extra)
        {
            Physics.SyncTransforms();
            var moved = new List<MovedProp>();
            var props = root.Find("Props");
            var containers = root.Find("Containers");
            if (props == null || containers == null) return moved;
            var fronts = ComputeContainerFronts(root);

            var solids = new List<(Transform prop, BoxCollider box)>();
            foreach (Transform prop in props)
                if (prop.name != "Dressing_Blockers" && prop.TryGetComponent<BoxCollider>(out var bc) && bc.enabled && !bc.isTrigger)
                    solids.Add((prop, bc));

            var stands = new List<(Transform box, Bounds zone)>();
            foreach (Transform t in containers)
            {
                var ip = t.Find("InteractPoint");
                if (ip != null) stands.Add((t, StandZone(ip.position)));
            }
            if (stands.Count == 0) return moved;

            // Gameplay 里的点（钥匙点、物品点、出生点……；3D 地图除外）：放在哪件家具上面的跟着那件走，别的都不能压
            var points = new List<Transform>();
            var gameplay = root.Find("Gameplay");
            if (gameplay != null)
                foreach (var t in gameplay.GetComponentsInChildren<Transform>(true))
                    if (t.childCount == 0 && t.GetComponentInParent<HouseMapProxy>(true) == null) points.Add(t);

            var keepOut = new List<Bounds>(fronts);
            keepOut.AddRange(stands.Select(s => s.zone));
            if (DOps != null)
                foreach (var o in DOps)
                    if (!o.window || o.glass) keepOut.Add(DoorZone(o, .1f, .8f));
            foreach (var t in points)
                if (!solids.Any(s => RestsOn(BoxWorldBounds(s.box), t.position)))
                    keepOut.Add(new Bounds(t.position + Vector3.up * .3f, new Vector3(.5f, .6f, .5f)));
            if (extra != null) keepOut.AddRange(extra);

            var floors = RoomFloorBounds(root);
            foreach (var (prop, self) in solids)
            {
                var b = BoxWorldBounds(self);
                if (b.size.y <= .15f) continue; // 坐垫、草席这种迈得上去的不算挡
                var blocked = stands.FirstOrDefault(s => OverlapVol(b, s.zone) > 1e-4f).box;
                if (blocked == null) continue;
                var floor = FloorUnder(floors, b);
                Vector3? found = null;
                foreach (var shift in NudgeShifts(.05f, 2.5f))
                {
                    var nb = new Bounds(b.center + shift, b.size);
                    if (floor.HasValue && !InsideXZ(floor.Value, nb, .02f)) continue;
                    if (keepOut.Any(z => OverlapVol(nb, z) > 1e-5f)) continue;
                    if (!BoxClear(nb, prop)) continue;
                    found = shift;
                    break;
                }
                if (found == null)
                {
                    Debug.LogWarning($"[Hako Art] {prop.name} 压着 {blocked.name} 的开箱站位，2.5 m 以内找不到空地，没挪");
                    continue;
                }
                var riders = points.Where(t => RestsOn(b, t.position)).ToList();
                prop.position += found.Value;
                foreach (var t in riders) t.position += found.Value;
                Physics.SyncTransforms();
                moved.Add(new MovedProp { prop = prop, container = blocked, shift = found.Value, riders = riders });
                Debug.Log($"[Hako Art] {prop.name} 压着 {blocked.name} 的开箱站位，挪开：x {found.Value.x:+0.00;-0.00} m，z {found.Value.z:+0.00;-0.00} m" +
                          (riders.Count > 0 ? "，上面的点跟着挪：" + string.Join(" ", riders.Select(t => t.name)) : ""));
            }
            return moved;
        }

        /// <summary>这个点放在这件家具顶上（水平在范围里，高度在顶面附近）。</summary>
        static bool RestsOn(Bounds b, Vector3 p) =>
            p.x > b.min.x && p.x < b.max.x && p.z > b.min.z && p.z < b.max.z && p.y > b.max.y - .08f && p.y < b.max.y + .35f;

        /// <summary>生成时：第一遍求解好的陈设（没撤掉、不是平的）的世界包围盒。</summary>
        static List<Bounds> SolvedKitObstacles()
        {
            var res = new List<Bounds>();
            var xs = Kit.ItemXform;
            var ib = Kit.ItemBounds;
            if (xs == null || ib == null) return res;
            for (int i = 0; i < Mathf.Min(xs.Count, ib.Count); i++)
            {
                if (Kit.IsDropped(xs[i]) || ib[i].size == Vector3.zero) continue;
                var b = MapBounds(xs[i], ib[i]);
                if (b.size.y >= .06f) res.Add(b);
            }
            return res;
        }

        /// <summary>半径从小到大，每一档先试前后左右，再试斜的（16 个方向）。</summary>
        static IEnumerable<Vector3> NudgeShifts(float step, float max)
        {
            int steps = Mathf.RoundToInt(max / step);
            for (int s = 1; s <= steps; s++)
            {
                float r = s * step;
                for (int k = 0; k < 16; k++)
                {
                    int dir = k < 4 ? k * 4 : NudgeOblique[k - 4];
                    float a = dir * Mathf.PI / 8f;
                    yield return new Vector3(Mathf.Round(Mathf.Cos(a) * r * 100f) / 100f, 0f, Mathf.Round(Mathf.Sin(a) * r * 100f) / 100f);
                }
            }
        }

        static readonly int[] NudgeOblique = { 2, 6, 10, 14, 1, 3, 5, 7, 9, 11, 13, 15 };

        static readonly Collider[] ClearHits = new Collider[32];

        /// <summary>挪过去的地方（离地 2 cm 起、四边收 1 cm）不碰任何实心碰撞体（自己的除外）。</summary>
        static bool BoxClear(Bounds nb, Transform self)
        {
            var c = nb.center;
            var e = nb.extents - new Vector3(.01f, 0f, .01f);
            c.y += .01f;
            e.y -= .01f;
            int n = Physics.OverlapBoxNonAlloc(c, e, ClearHits, Quaternion.identity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (!ClearHits[i].transform.IsChildOf(self)) return false;
            return true;
        }

        /// <summary>Structure 里每间屋（Room_…）地板（Floor）的渲染范围。</summary>
        static List<(string room, Bounds floor)> RoomFloorBounds(Transform root)
        {
            var res = new List<(string, Bounds)>();
            var structure = root.Find("Structure");
            if (structure == null) return res;
            foreach (Transform room in structure)
            {
                var floor = room.Find("Floor");
                if (floor != null && floor.TryGetComponent<Renderer>(out var r)) res.Add((room.name, r.bounds));
            }
            return res;
        }

        static Bounds? FloorUnder(List<(string room, Bounds floor)> floors, Bounds b)
        {
            foreach (var (_, f) in floors)
                if (b.center.x >= f.min.x && b.center.x <= f.max.x && b.center.z >= f.min.z && b.center.z <= f.max.z &&
                    Mathf.Abs(f.max.y - b.min.y) < .1f)
                    return f;
            return null;
        }

        static bool InsideXZ(Bounds outer, Bounds b, float margin) =>
            b.min.x >= outer.min.x + margin && b.max.x <= outer.max.x - margin &&
            b.min.z >= outer.min.z + margin && b.max.z <= outer.max.z - margin;

        // =====================================================================
        // 查：每个容器站得到、够得着
        // =====================================================================
        struct ReachConfig
        {
            public float radius, height, eye, reach;
        }

        /// <summary>玩家尺寸、眼高、伸手距离：读 GameConfig 资源（美术程序集不引用玩法程序集，按序列化字段名读）。</summary>
        static ReachConfig LoadReachConfig()
        {
            var cfg = new ReachConfig { radius = .22f, height = 1.65f, eye = 1.58f, reach = 2.5f };
            var asset = AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/_Game/Config/GameConfig.asset");
            if (asset == null) return cfg;
            var so = new SerializedObject(asset);
            float F(string name, float fallback)
            {
                var p = so.FindProperty(name);
                return p != null && p.propertyType == SerializedPropertyType.Float ? p.floatValue : fallback;
            }
            cfg.radius = F("playerRadius", cfg.radius);
            cfg.height = F("playerHeight", cfg.height);
            cfg.eye = F("eyeHeight", cfg.eye);
            cfg.reach = F("searchReach", cfg.reach);
            return cfg;
        }

        sealed class RoomGrid
        {
            public string name;
            public Bounds floor;
            public float step;
            public int nx, nz;
            public float[,] y;
            public bool[,] main;

            public Vector3 Cell(int ix, int iz) => new Vector3(floor.min.x + (ix + .5f) * step, y[ix, iz], floor.min.z + (iz + .5f) * step);
        }

        /// <summary>
        /// 每间屋 10 cm 一格：从地板上方 0.5 m 往下打到的第一个面就是脚下（打到矮家具顶上就算站在家具上），胶囊放得下才站得住；
        /// 相邻两格高差不超过 0.16 m（迈得上）才连着。只留连成一片里最大的那片（屋里走得到的地方）。
        /// </summary>
        static List<RoomGrid> BuildRoomGrids(Transform root, ReachConfig cfg)
        {
            var grids = new List<RoomGrid>();
            var hits = new Collider[4];
            foreach (var (name, fb) in RoomFloorBounds(root))
            {
                var g = new RoomGrid { name = name, floor = fb, step = .1f };
                g.nx = Mathf.Max(1, Mathf.FloorToInt(fb.size.x / g.step));
                g.nz = Mathf.Max(1, Mathf.FloorToInt(fb.size.z / g.step));
                g.y = new float[g.nx, g.nz];
                var ok = new bool[g.nx, g.nz];
                float top = fb.max.y + .5f;
                for (int ix = 0; ix < g.nx; ix++)
                    for (int iz = 0; iz < g.nz; iz++)
                    {
                        var from = new Vector3(fb.min.x + (ix + .5f) * g.step, top, fb.min.z + (iz + .5f) * g.step);
                        if (!Physics.Raycast(from, Vector3.down, out var ground, top - fb.min.y + .1f, Physics.DefaultRaycastLayers,
                                QueryTriggerInteraction.Ignore)) continue;
                        var p = ground.point;
                        g.y[ix, iz] = p.y;
                        ok[ix, iz] = Physics.OverlapCapsuleNonAlloc(p + Vector3.up * (cfg.radius + .03f), p + Vector3.up * (cfg.height - cfg.radius),
                            cfg.radius, hits, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) == 0;
                    }
                g.main = LargestPatch(ok, g.y, g.nx, g.nz);
                grids.Add(g);
            }
            return grids;
        }

        static readonly (int dx, int dz)[] Steps4 = { (1, 0), (-1, 0), (0, 1), (0, -1) };

        static bool[,] LargestPatch(bool[,] ok, float[,] y, int nx, int nz)
        {
            var label = new int[nx, nz];
            int best = 0, bestSize = 0, next = 0;
            var queue = new Queue<(int, int)>();
            for (int x = 0; x < nx; x++)
                for (int z = 0; z < nz; z++)
                {
                    if (!ok[x, z] || label[x, z] != 0) continue;
                    int id = ++next, size = 0;
                    label[x, z] = id;
                    queue.Enqueue((x, z));
                    while (queue.Count > 0)
                    {
                        var (cx, cz) = queue.Dequeue();
                        size++;
                        foreach (var (dx, dz) in Steps4)
                        {
                            int ax = cx + dx, az = cz + dz;
                            if (ax < 0 || az < 0 || ax >= nx || az >= nz || !ok[ax, az] || label[ax, az] != 0 ||
                                Mathf.Abs(y[ax, az] - y[cx, cz]) > .16f) continue;
                            label[ax, az] = id;
                            queue.Enqueue((ax, az));
                        }
                    }
                    if (size > bestSize)
                    {
                        bestSize = size;
                        best = id;
                    }
                }
            var main = new bool[nx, nz];
            for (int x = 0; x < nx; x++)
                for (int z = 0; z < nz; z++)
                    main[x, z] = best != 0 && label[x, z] == best;
            return main;
        }

        static readonly float[] AimAt = { .15f, .5f, .85f };

        /// <summary>
        /// 每个容器：有没有一处屋里走得到的地方（RoomGrid.main），从眼睛（EyeHeight）往容器碰撞体里 27 个点看，
        /// SearchReach 以内第一下打到的就是这个容器（和游戏里 LookTarget 一样）。返回够不着的容器名字，详细写进 log。
        /// </summary>
        static List<string> AuditContainerReach(Transform root, ReachConfig cfg, StringBuilder log)
        {
            Physics.SyncTransforms();
            var grids = BuildRoomGrids(root, cfg);
            var blocked = new List<string>();
            int total = 0;
            foreach (Transform box in root.Find("Containers"))
            {
                total++;
                var collision = box.Find("Visual/Collision");
                Bounds cb;
                if (collision != null && collision.TryGetComponent<BoxCollider>(out var main)) cb = main.bounds;
                else
                {
                    var any = box.GetComponentsInChildren<Collider>().FirstOrDefault(c => c.enabled && !c.isTrigger);
                    if (any == null)
                    {
                        log.AppendLine($"  {box.name}: 没有碰撞体？");
                        blocked.Add(box.name);
                        continue;
                    }
                    cb = any.bounds;
                }

                bool indoors = grids.Any(g => cb.center.x >= g.floor.min.x && cb.center.x <= g.floor.max.x &&
                                              cb.center.z >= g.floor.min.z && cb.center.z <= g.floor.max.z);
                if (!indoors)
                {
                    log.AppendLine($"  {box.name}: 不在哪间屋的地板上（院子里？），没查");
                    continue;
                }
                var cells = new List<(Vector3 p, float d)>();
                foreach (var g in grids)
                {
                    int x0 = Mathf.Max(0, Mathf.FloorToInt((cb.min.x - cfg.reach - g.floor.min.x) / g.step));
                    int x1 = Mathf.Min(g.nx - 1, Mathf.CeilToInt((cb.max.x + cfg.reach - g.floor.min.x) / g.step));
                    int z0 = Mathf.Max(0, Mathf.FloorToInt((cb.min.z - cfg.reach - g.floor.min.z) / g.step));
                    int z1 = Mathf.Min(g.nz - 1, Mathf.CeilToInt((cb.max.z + cfg.reach - g.floor.min.z) / g.step));
                    for (int ix = x0; ix <= x1; ix++)
                        for (int iz = z0; iz <= z1; iz++)
                        {
                            if (!g.main[ix, iz]) continue;
                            var p = g.Cell(ix, iz);
                            var eye = p + Vector3.up * cfg.eye;
                            if ((cb.ClosestPoint(eye) - eye).magnitude > cfg.reach) continue;
                            var flat = cb.ClosestPoint(p) - p;
                            flat.y = 0f;
                            cells.Add((p, flat.magnitude));
                        }
                }
                cells.Sort((a, b) => a.d.CompareTo(b.d));

                var stoppers = new Dictionary<string, int>();
                Vector3? spot = null;
                foreach (var (p, _) in cells)
                    if (CanAim(p + Vector3.up * cfg.eye, cb, box, cfg.reach, stoppers))
                    {
                        spot = p;
                        break;
                    }

                if (spot.HasValue)
                    log.AppendLine($"  {box.name}: 能开（最近站位 x {spot.Value.x:0.00}, z {spot.Value.z:0.00}）");
                else
                {
                    blocked.Add(box.name);
                    var top = stoppers.OrderByDescending(kv => kv.Value).Take(3).Select(kv => $"{kv.Key}×{kv.Value}");
                    log.AppendLine($"  {box.name}: 够不着！屋里走得到、{cfg.reach} m 以内的站位 {cells.Count} 个；挡住视线的：{string.Join("、", top)}");
                }
            }
            log.AppendLine($"  一共 {total} 个容器，够不着的 {blocked.Count} 个" + (blocked.Count > 0 ? "：" + string.Join(" ", blocked) : ""));
            return blocked;
        }

        static bool CanAim(Vector3 eye, Bounds cb, Transform box, float reach, Dictionary<string, int> stoppers)
        {
            for (int i = 0; i < 27; i++)
            {
                var t = new Vector3(Mathf.Lerp(cb.min.x, cb.max.x, AimAt[i % 3]), Mathf.Lerp(cb.min.y, cb.max.y, AimAt[i / 3 % 3]),
                    Mathf.Lerp(cb.min.z, cb.max.z, AimAt[i / 9]));
                var dir = t - eye;
                float len = dir.magnitude;
                if (len < 1e-3f) continue;
                if (!Physics.Raycast(eye, dir / len, out var hit, reach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                if (hit.transform.IsChildOf(box)) return true;
                stoppers.TryGetValue(hit.collider.name, out int k);
                stoppers[hit.collider.name] = k + 1;
            }
            return false;
        }

        // =====================================================================
        // 查：两组玻璃拉门
        // =====================================================================
        /// <summary>
        /// 和 PlayerDoorwayTests.ClosedEngawaGlassBlocksGardenExit 同一条路：锁着关着过不去；开锁、拉开以后从縁側走得到院子，
        /// 从院子也走得回来（门外斜坡）。各拍关着、开着（里面、院子里）三张。最后锁回去（场景已经存过，不再存）。
        /// </summary>
        static void GlassDoorChecks(Transform root, ReachConfig cfg, StringBuilder log, string shotDir)
        {
            var cases = new (string name, Vector3 inside, Vector3 outside)[]
            {
                ("GlassDoor_Engawa_1", new Vector3(30f, .55f, 2.3835f), new Vector3(30f, 0f, -2.24f)),
                ("GlassDoor_EngawaE_1", new Vector3(34.9264f, .55f, 9f), new Vector3(39.55f, 0f, 9f)),
            };
            var doors = root.Find("Doors");
            foreach (var (name, inside, outside) in cases)
            {
                var t = doors != null ? doors.Find(name) : null;
                if (t == null || !t.TryGetComponent<DoorVisual>(out var dv))
                {
                    log.AppendLine($"  找不到 {name}");
                    continue;
                }
                var center = dv.WorldOpening.center;
                var into = inside - center;
                into.y = 0f;
                into.Normalize();
                var eyeIn = new Vector3(center.x, .55f + 1.55f, center.z) + into * 2.6f;
                var eyeOut = new Vector3(center.x, 1.65f, center.z) - into * 3.2f;
                var lookAt = new Vector3(center.x, .55f + 1.0f, center.z);

                dv.SetLocked(true);
                Physics.SyncTransforms();
                bool shutPass = Walk(inside, outside, cfg);
                ShootView(shotDir, name + "_closed", eyeIn, lookAt, 62f);

                dv.SetLocked(false);
                dv.SetOpenImmediate(true);
                Physics.SyncTransforms();
                bool openPass = Walk(inside, outside, cfg);
                bool back = Walk(outside, inside, cfg);
                ShootView(shotDir, name + "_open", eyeIn, lookAt, 62f);
                ShootView(shotDir, name + "_open_garden", eyeOut, lookAt, 62f);

                dv.SetLocked(true);
                Physics.SyncTransforms();
                log.AppendLine($"  {name}: 锁着关着{(shutPass ? "过得去（不对！）" : "过不去")}；开了锁拉开{(openPass ? "走得到院子" : "还是走不出去（不对！）")}；" +
                               $"从院子{(back ? "走得回縁側" : "走不回来（不对！）")}");
            }
        }

        /// <summary>和 PlayerDoorwayTests.WalkRoute 一样走直线（每步 4 cm、往下贴地），到得了终点（8 cm 以内）返回 true。</summary>
        static bool Walk(Vector3 start, Vector3 end, ReachConfig cfg)
        {
            var go = new GameObject("PlaytestFixWalker");
            try
            {
                var cc = go.AddComponent<CharacterController>();
                cc.radius = cfg.radius;
                cc.height = cfg.height;
                cc.center = Vector3.up * (cfg.height / 2f);
                cc.stepOffset = .15f;
                cc.slopeLimit = 50f;
                cc.enabled = false;
                go.transform.position = start + Vector3.up * .04f;
                cc.enabled = true;
                Physics.SyncTransforms();
                var target = new Vector3(end.x, 0f, end.z);
                for (int i = 0; i < 400; i++)
                {
                    var pos = go.transform.position;
                    var delta = target - new Vector3(pos.x, 0f, pos.z);
                    if (delta.magnitude < .04f) break;
                    cc.Move(Vector3.ClampMagnitude(delta, .04f));
                    cc.Move(Vector3.down * .06f);
                }
                var at = go.transform.position;
                return Vector2.Distance(new Vector2(at.x, at.z), new Vector2(end.x, end.z)) < .08f;
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        // =====================================================================
        // 审图
        // =====================================================================
        /// <summary>
        /// 每件挪了的家具拍前后对比（场景已经存过；拍“之前”时在内存里挪回去，拍完挪回来，不再存）：
        /// 那间屋从天花板下面往下看（正交），和站在容器对面往容器看。
        /// </summary>
        static void ShootMovedProps(Transform root, List<MovedProp> moved, string dir)
        {
            var floors = RoomFloorBounds(root);
            foreach (var m in moved)
            {
                var b = m.prop.TryGetComponent<BoxCollider>(out var bc) ? BoxWorldBounds(bc) : new Bounds(m.prop.position, Vector3.one);
                var floor = FloorUnder(floors, b);
                var ip = m.container.Find("InteractPoint");
                for (int pass = 0; pass < 2; pass++)
                {
                    string tag = pass == 0 ? "before" : "after";
                    var undo = pass == 0 ? -m.shift : Vector3.zero;
                    m.prop.position += undo;
                    Physics.SyncTransforms();
                    if (floor.HasValue)
                    {
                        var f = floor.Value;
                        var top = new Vector3(f.center.x, f.max.y + 2.0f, f.center.z);
                        ShootView(dir, $"{m.prop.name}_{tag}_top", top, top + Vector3.down, 60f, Mathf.Max(f.size.z, f.size.x * 9f / 16f) * .55f);
                    }
                    if (ip != null)
                    {
                        var away = ip.position - m.container.position;
                        away.y = 0f;
                        away.Normalize();
                        ShootView(dir, $"{m.prop.name}_{tag}_view", ip.position + away * 2.0f + Vector3.up * 1.8f,
                            m.container.position + Vector3.up * .8f, 70f);
                    }
                    m.prop.position -= undo;
                }
                Physics.SyncTransforms();
            }
        }

        /// <summary>临时相机 + 一盏点光（像手电筒那样从眼睛这里照）。ortho &gt; 0 时用正交相机（从上往下看）。</summary>
        static void ShootView(string dir, string name, Vector3 eye, Vector3 look, float fov, float ortho = 0f)
        {
            var camGo = new GameObject("PlaytestFixCam");
            var lightGo = new GameObject("PlaytestFixLight");
            try
            {
                var cam = camGo.AddComponent<Camera>();
                cam.fieldOfView = fov;
                cam.nearClipPlane = .03f;
                cam.farClipPlane = 300f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                if (ortho > 0f)
                {
                    cam.orthographic = true;
                    cam.orthographicSize = ortho;
                }
                var key = lightGo.AddComponent<Light>();
                key.type = LightType.Point;
                key.range = 16f;
                key.intensity = ortho > 0f ? 9f : 6f;
                key.shadows = LightShadows.Soft;
                lightGo.transform.position = eye + Vector3.up * .05f;
                var forward = look - eye;
                var rot = Quaternion.LookRotation(forward, Mathf.Abs(Vector3.Dot(forward.normalized, Vector3.up)) > .95f ? Vector3.forward : Vector3.up);
                ExplorerSetup.Shoot(cam, key, eye, rot, Path.Combine(dir, name + ".png"), 1600, 900);
            }
            finally
            {
                Object.DestroyImmediate(camGo);
                Object.DestroyImmediate(lightGo);
            }
        }
    }
}
