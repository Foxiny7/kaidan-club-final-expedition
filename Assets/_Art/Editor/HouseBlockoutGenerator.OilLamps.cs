using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace HakoOnna.Art.EditorTools
{
    /// <summary>
    /// 廊灯（2026-11-29，Docs/HakoOnna_Originality_Rework.md 7.7）：12 盏挂在柱子上的煤油提灯，玩家用火柴点着，一直亮到这局结束；
    /// 她开始猎杀的那一刻，她所在房间里的灯灭掉（走廊、縁側、楼梯上的不灭）。表现在 <see cref="OilLampVisual"/>，规则和同步是程序的事。
    /// <para>位置（用户 2026-11-29 定）：一楼廊下 2、縁側 2、東縁側 1、两处楼梯各 1、二楼中廊下 1，
    /// 加上 4 间完全没有光的房间各 1（居間、納戸、奥の間、子供部屋）。Id 就是 <see cref="LampSpecs"/> 里的顺序，重新生成也不变。</para>
    /// <para>2026-12-03 用户：火柴 8 → 12 盒，灯多加一些，走廊以外特殊房间也要有；亮度不变，照亮范围 5 → 8 m。
    /// 加了 8 盏（12–19）：二楼北廊下两头各 1（两处楼梯上来的地方），玄関、仏間、座敷、土蔵、風呂、物置各 1。
    /// 房间里的灯照旧：猎杀开始时她所在房间的灯灭。已经生成好的场景用补丁加（OilLampsPatch.cs），不用重新生成。</para>
    /// <para>挑柱子：只用 WallDetails 真的立了柱子的地方（<see cref="WallPosts"/>），离墙角至少 0.4 m，不挨着门窗；
    /// 和第三遍补家具一样避开门口、窗、门扇停靠处、容器正面（FurnishByRoom 存下来的 FillCtx），不压交互站位（按原来的大小）和已经摆好的家具；
    /// 灯前要有站人点火的地方（<see cref="StandTries"/>，正前方站不下就往两边、往外试）；最后用碰撞体再查一遍：灯的位置是空的、站的地方站得下、眼睛看得到灯芯。
    /// 走廊、楼梯挑离指定位置最近的柱子（楼梯只挂西墙：扶手在东墙）；房间挑 3.2 m 内容器最多的柱子。</para>
    /// <para>不用场景生成的随机数，不改别的东西的摆放。灯身的碰撞体是 Ignore Raycast 层的触发器：不挡路、不挡视线，钥匙点不变。
    /// 灯本身（铜壳、玻璃、火苗）不投影，不然灯头会在灯下的地上投一大块影子；灯光投软阴影，不然光会穿过墙照到隔壁。</para>
    /// <para>摆设用的同款提灯（玄関、土蔵墙上挂的，油罐旁边放的）这次撤掉了，免得玩家去点它（Props3.cs）。</para>
    /// </summary>
    public static partial class HouseBlockoutGenerator
    {
        sealed class LampSpec
        {
            public readonly string room;
            /// <summary>走廊、楼梯：挑离这里（世界 x, z）最近的柱子。null = 房间：挑附近容器最多的柱子。</summary>
            public readonly Vector2? at;
            public LampSpec(string room) { this.room = room; }
            public LampSpec(string room, float x, float z) { this.room = room; at = new Vector2(x, z); }
        }

        /// <summary>20 盏灯；下标 = <see cref="OilLampVisual.Id"/>（同步用的编号，只能往后加，不能改顺序）。</summary>
        static readonly LampSpec[] LampSpecs =
        {
            new LampSpec("Rouka", 17.5f, 18.65f),     // 00 一楼廊下（西半）
            new LampSpec("Rouka", 26.5f, 18.65f),     // 01 一楼廊下（东半）
            new LampSpec("Engawa", 15.5f, 1.4f),      // 02 縁側（西）
            new LampSpec("Engawa", 26.5f, 1.4f),      // 03 縁側（东）
            new LampSpec("EngawaE", 36f, 11f),        // 04 東縁側
            new LampSpec("Kaidan", 25.6f, 21.9f),     // 05 主楼梯：西墙，楼梯脚往上第一根柱子
            new LampSpec("UraKaidan", 7.4f, 21.9f),   // 06 后楼梯：同上
            new LampSpec("Rouka2F", 17.5f, 18.65f),   // 07 二楼中廊下
            new LampSpec("Ima"),                      // 08 居間
            new LampSpec("Nando"),                    // 09 納戸
            new LampSpec("Oku"),                      // 10 奥の間
            new LampSpec("Kodomo"),                   // 11 子供部屋
            // 2026-12-03 加的 8 盏
            new LampSpec("Rouka2FN", 9.1f, 29.1f),    // 12 二楼北廊下西头：后楼梯上来的地方，北墙
            new LampSpec("Rouka2FN", 27.3f, 29.1f),   // 13 二楼北廊下东头：主楼梯上来的地方，北墙
            new LampSpec("Genkan"),                   // 14 玄関（山伏）
            new LampSpec("Butsuma"),                  // 15 仏間
            new LampSpec("Zashiki"),                  // 16 座敷
            new LampSpec("Kura"),                     // 17 土蔵
            new LampSpec("Furo"),                     // 18 風呂
            new LampSpec("Monooki"),                  // 19 物置
        };

        // ---------- 尺寸（世界米） ----------
        const float LampScale = 1.25f;      // 和以前摆设的提灯一样（FurnitureScale）
        const float HookAbove = 1.95f;      // 钉子离地面：火苗约 1.70 m，比眼睛（1.58 m）高一点，灯底 1.55 m
        const float BodyOut = .075f;        // 提梁挂在钉子上的地方离柱面多远（灯身半径 .061）
        const float LanternTopGap = .004f;  // 提梁顶比 Body 原点（钉子上沿）高一点：铁丝压在钉子上
        const float WickModelY = .070f;     // 灯芯在模型里的高度（模型单位，从底算；玻璃罩 .061–.130，灯芯在罩子底）
        const float VentModelY = .208f;     // 烟囱顶
        const float CornerClear = .4f;      // 离墙角至少
        const float LampHalfW = .13f, LampDepth = .30f, LampDrop = .42f; // 查空位用的灯的范围（含晃动）
        const float LampFloorOut = .4f;     // 量灯下地面高度的地方离墙线（楼梯上每级不一样高）
        const float StandR = .24f, StandH = 1.65f, EyeY = 1.55f;
        /// <summary>点灯时站的地方（沿墙挪多少, 离墙线多远），按顺序试，用第一个站得下、看得到灯芯的。</summary>
        static readonly Vector2[] StandTries =
        {
            new Vector2(0f, .75f), new Vector2(-.45f, .75f), new Vector2(.45f, .75f),
            new Vector2(0f, 1.1f), new Vector2(-.45f, 1.1f), new Vector2(.45f, 1.1f),
        };
        const float BoxReach = 3.2f;        // 房间灯：这个距离内的容器算“照得到”
        // 照亮范围 2026-12-03 用户 5 → 8 m（亮度不变）；2026-12-04 用户（第一次实际游玩后）：“灯的照明范围和亮度全部翻倍”→ 16 m、8
        const float LampRange = 16f, LampPeak = 8f;
        static readonly Color LampColor = new Color(1f, .58f, .26f);
        // 游戏镜头不开 HDR（PhaseOneSetup：allowHDR = false），超过 1 的通道直接截掉、颜色发白：火苗和玻璃罩的颜色都不超过 1
        static readonly Color LampGlassGlow = new Color(.9f, .45f, .14f);
        static readonly Color LampFlameColor = new Color(1f, .86f, .5f, 1f);
        /// <summary>阴影图档位：低档一盏 6 × 256²。2026-11-29 审图比较过中档（512）：看不出差别，也不省时间（费时间的是画 6 面的投影物），用低档。
        /// 同时投影的灯最多 <see cref="OilLampVisual.LightBudget"/> 盏。</summary>
        static int LampShadowTier => UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierLow;
        const string LampMatDir = "Assets/_Art/Materials/Lamps";

        /// <summary>火苗剖面（半径, 高度），原点 = 灯芯。正常大小约 1.7 cm 宽、4.5 cm 高。</summary>
        static readonly Vector2[] FlameProfile =
        {
            new Vector2(0f, 0f), new Vector2(.0035f, .002f), new Vector2(.0072f, .008f), new Vector2(.0085f, .015f),
            new Vector2(.0078f, .022f), new Vector2(.0058f, .030f), new Vector2(.0028f, .038f), new Vector2(0f, .045f),
        };

        /// <summary>FurnishByRoom 摆完一间房以后存下来的 FillCtx（门窗禁区、旧家具、新摆的家具），挑柱子用。</summary>
        static readonly Dictionary<string, FillCtx> LampCtx = new Dictionary<string, FillCtx>();

        static void KeepLampCtx(FillCtx c)
        {
            foreach (var s in LampSpecs)
                if (s.room == c.room.id) { LampCtx[c.room.id] = c; return; }
        }

        sealed class LampPost
        {
            public Edge e;
            public float s, hookY;
            public Vector3 stand;
            public float score, dist;
            public int boxes;
        }

        /// <summary>Containers、Props 下所有 BoxCollider 的包围盒：点灯站的地方不能碰（见 FindStand）。挑灯的时候才有。</summary>
        static List<Bounds> LampStandBlockers;

        static List<Bounds> StandBlockersOf(Transform root)
        {
            var list = new List<Bounds>();
            foreach (var name in new[] { "Containers", "Props" })
            {
                var t = root.Find(name);
                if (t != null) list.AddRange(t.GetComponentsInChildren<BoxCollider>().Select(c => c.bounds));
            }
            return list;
        }

        static void BuildOilLamps(Transform root)
        {
            var gameplay = root.Find("Gameplay");
            if (gameplay == null) return;
            Physics.SyncTransforms();
            LampStandBlockers = StandBlockersOf(root);
            try { BuildOilLampsCore(root, gameplay); }
            finally { LampStandBlockers = null; }
        }

        static void BuildOilLampsCore(Transform root, Transform gameplay)
        {
            var parent = ArtKit.Empty(gameplay, "OilLamps", Vector3.zero);
            var flameMat = LampFlameMat();
            var smokeMat = AssetDatabase.LoadAssetAtPath<Material>(OfudaSealSetup.AshMat);
            if (smokeMat == null) Debug.LogWarning("[Hako Art] 廊灯：缺少烟的粒子材质（先跑“符纸：贴上和烧掉”），这次灭灯不冒烟");
            var boxes = ContainerCentres(root);
            Material glassLit = null;
            var report = new List<string>();
            var fails = new List<string>();
            for (int id = 0; id < LampSpecs.Length; id++)
            {
                var spec = LampSpecs[id];
                var room = RoomById(spec.room);
                if (room == null) { fails.Add($"{id:00} 找不到房间 {spec.room}"); continue; }
                LampCtx.TryGetValue(room.id, out var ctx);
                if (ctx != null && ctx.room != room) ctx = null; // 上一次生成留下的
                bool stair = room.id == "Kaidan" || room.id == "UraKaidan";
                if (ctx == null && !stair) Debug.LogWarning($"[Hako Art] 廊灯 {id:00}：{room.id} 没有补家具的记录，只按碰撞体查");
                var post = PickLampPost(spec, room, ctx, boxes, out string why);
                if (post == null) { fails.Add($"{id:00} {room.id}：没有合适的柱子（{why}）"); continue; }
                BuildLamp(parent, id, room, post, flameMat, smokeMat, ref glassLit);
                string where = $"{SideName(post.e.side)}墙 {(post.e.alongX ? "x" : "z")} {post.s:0.00}";
                report.Add(spec.at != null
                    ? $"{id:00} {room.id} {where}（离指定处 {post.dist:0.0} m），钉子 {post.hookY:0.00}"
                    : $"{id:00} {room.id} {where}，{BoxReach:0.0} m 内容器 {post.boxes} 个，钉子 {post.hookY:0.00}");
            }
            LampCtx.Clear();
            Debug.Log($"[Hako Art] 廊灯 {report.Count} 盏（Gameplay/OilLamps，开局都是灭的）：{string.Join("；", report)}");
            if (fails.Count > 0) Debug.LogWarning($"[Hako Art] 廊灯少了 {fails.Count} 盏：{string.Join("；", fails)}");
        }

        static string SideName(int side) => side switch { 0 => "南", 1 => "北", 2 => "西", _ => "东" };

        /// <summary>每个容器的中心（世界坐标）。</summary>
        static List<Vector3> ContainerCentres(Transform root)
        {
            var list = new List<Vector3>();
            var cont = root.Find("Containers");
            if (cont == null) return list;
            foreach (Transform t in cont)
            {
                var b = WorldBounds(t);
                if (b != null) list.Add(b.Value.center);
            }
            return list;
        }

        static bool FloorAt(Vector3 p, float fromY, out float y)
        {
            y = 0f;
            if (!Physics.Raycast(new Vector3(p.x, fromY, p.z), Vector3.down, out var hit, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                return false;
            y = hit.point.y;
            return true;
        }

        /// <summary>灯挂的位置和 FillCtx 里的东西冲突时返回原因。</summary>
        static string LampBlocked(FillCtx c, Bounds lamp)
        {
            if (c == null) return null;
            for (int i = 0; i < c.hard.Count; i++)
            {
                var z = c.hard[i];
                // hardFixed 以后是交互站位、暗门候选：补家具时各边放大了 0.25 m（给落地家具留走道）；挂在墙上的灯只要不压原来的范围
                if (i >= c.hardFixed) z.Expand(-.5f);
                if (lamp.Intersects(z)) return i < c.hardFixed ? "门窗、门扇或容器正面" : "交互站位";
            }
            var pad = lamp;
            pad.Expand(.1f);
            foreach (var o in c.occ) if (pad.Intersects(o)) return "挨着旧家具";
            foreach (var o in c.placed) if (pad.Intersects(o)) return "挨着补的家具";
            return null;
        }

        /// <summary>补丁时钉子高度的候选（相对 HookAbove，按顺序试）：火苗 1.40–2.00 m。整场景生成只用 0。</summary>
        static readonly float[] HookLifts = { 0f, -.15f, .15f, -.3f, .3f };
        static readonly float[] NoLift = { 0f };

        /// <summary>补丁时灯底下要空出来的高度（m）：不让灯贴着柜顶、像放在家具上。</summary>
        const float UnderLampClear = .3f;

        /// <summary>记录用：上一次 FindStand 没找到站的地方时，每一处的原因。</summary>
        static string LastStandDetail;

        /// <summary>挑柱子的逐根记录（补丁时打开，写进日志）；null = 不记。</summary>
        static List<string> LampTrace;

        /// <summary>记录用：灯压到的那块禁区（第几块、中心、大小）。</summary>
        static string HardDetail(FillCtx c, Bounds lamp)
        {
            if (c == null) return null;
            for (int i = 0; i < c.hard.Count; i++)
            {
                var z = c.hard[i];
                if (i >= c.hardFixed) z.Expand(-.5f);
                if (lamp.Intersects(z))
                    return $"第 {i} 块{(i < c.hardFixed ? "" : "（站位）")}，中心 {z.center.x:0.00},{z.center.y:0.00},{z.center.z:0.00}，大小 {z.size.x:0.00}×{z.size.y:0.00}×{z.size.z:0.00}";
            }
            return null;
        }

        /// <summary>点灯时站的地方和 FillCtx 里的家具冲突时返回原因（没有碰撞体的矮东西不算）。</summary>
        static string StandBlocked(FillCtx c, Bounds stand)
        {
            if (c == null) return null;
            for (int i = 0; i < c.occ.Count; i++)
                if (!(i < c.occSoft.Count && c.occSoft[i]) && stand.Intersects(c.occ[i])) return "站的地方有旧家具";
            foreach (var o in c.placed) if (stand.Intersects(o)) return "站的地方有补的家具";
            return null;
        }

        static LampPost PickLampPost(LampSpec spec, Room room, FillCtx ctx, List<Vector3> boxes, out string why)
        {
            bool stair = room.id == "Kaidan" || room.id == "UraKaidan";
            float fl = FloorY(room), ceil = CeilY(room), pf = T + PostDepth(room);
            var rejects = new Dictionary<string, int>();
            string at = "";
            void Reject(string r, string detail = null)
            {
                rejects[r] = rejects.TryGetValue(r, out int n) ? n + 1 : 1;
                LampTrace?.Add($"{room.id} {at}：{r}" + (detail != null ? $"（{detail}）" : ""));
            }
            LampPost best = null;
            foreach (var e in EdgesOf(room))
            {
                if (!HasWall(room, e)) continue;
                if (stair && e.side != 2) continue; // 楼梯：扶手在东墙，灯挂西墙
                InnerSpan(room, e, out float lo, out float hi);
                var gaps = GapsOn(room, e);
                foreach (float s in WallPosts(room, e))
                {
                    at = $"{SideName(e.side)}墙 {(e.alongX ? "x" : "z")} {s:0.00}";
                    if (s - lo < CornerClear || hi - s < CornerClear) { Reject("离墙角太近"); continue; }
                    if (gaps.Any(g => s + LampHalfW > g.a - .12f && s - LampHalfW < g.b + .12f)) { Reject("挨着门窗"); continue; }
                    // 灯下的地面（楼梯：柱子跟前那一级）
                    bool floorHit = FloorAt(OnWall(e, s, 0f, T + LampFloorOut), stair ? ceil - .05f : fl + 1f, out float floorY);
                    if (!floorHit
                        || (!stair && Mathf.Abs(floorY - fl) > .08f)
                        || (stair && (floorY < fl - .05f || floorY > ceil - 2f)))
                    { Reject("灯下不是地面", floorHit ? $"地面 {floorY:0.00}，房间地面 {fl:0.00}" : "往下打不到东西"); continue; }
                    // 钉子的高度：整场景生成只用 HookAbove；补丁（LampMeshes 不是 null）在默认高度挂不下时再试上下挪一点
                    float hookY = 0f, lift = 0f;
                    Vector3 standP = default;
                    bool ok = false;
                    foreach (float tryLift in LampMeshes != null ? HookLifts : NoLift)
                    {
                        hookY = floorY + HookAbove + tryLift;
                        lift = tryLift;
                        string bad, detail = null;
                        var lamp = BoxOnWall(e, s - LampHalfW, s + LampHalfW, hookY - LampDrop, hookY + .06f, pf + .005f, T + LampDepth);
                        var under = BoxOnWall(e, s - LampHalfW, s + LampHalfW, hookY - LampDrop - UnderLampClear, hookY - LampDrop, pf + .005f, T + LampDepth);
                        if (hookY + .06f > ceil - .1f || (ctx != null && hookY + .06f > ctx.top))
                        {
                            bad = "钉子太高（柱子到顶、長押）";
                            detail = $"灯顶 {hookY + .06f:0.00}，顶 {ceil:0.00}，長押 {(ctx != null ? ctx.top : 0f):0.00}";
                        }
                        else if ((bad = LampBlocked(ctx, lamp)) != null)
                            detail = LampTrace != null ? HardDetail(ctx, lamp) : null;
                        else if (Physics.CheckBox(lamp.center, lamp.extents, Quaternion.identity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                        {
                            bad = "灯的位置有碰撞体";
                            detail = LampTrace == null ? null : string.Join("、",
                                Physics.OverlapBox(lamp.center, lamp.extents, Quaternion.identity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                                    .Take(3).Select(c => (c.transform.parent != null ? c.transform.parent.name + "/" : "") + c.name));
                        }
                        // 补丁：灯底下 30 cm 内不能有家具的碰撞体（2026-12-03 土蔵那盏挂在高柜顶上，灯底贴着柜面，看着像放在柜子上）
                        else if (LampMeshes != null && Physics.CheckBox(under.center, under.extents, Quaternion.identity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                        {
                            bad = "灯底下贴着家具";
                            detail = string.Join("、", Physics.OverlapBox(under.center, under.extents, Quaternion.identity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                                .Take(3).Select(c => (c.transform.parent != null ? c.transform.parent.name + "/" : "") + c.name));
                        }
                        // 补丁（OilLampsPatch.cs）：没有补家具的记录，直接查灯四周 5 cm 内（不往墙里，底下 30 cm）有没有陈设的三角面
                        else if (LampMeshHit(BoxOnWall(e, s - LampHalfW - .05f, s + LampHalfW + .05f, hookY - LampDrop - UnderLampClear, hookY + .11f, pf + .005f, T + LampDepth + .05f), out string hitBy, out detail))
                            bad = "挨着 " + hitBy;
                        else
                        {
                            var wick = OnWall(e, s, hookY + .0045f + WickBelowBody, pf + BodyOut);
                            // 成败看返回值：正前方站不下、旁边站得下时 bad 里还是正前方的原因
                            if (FindStand(e, s, fl, ceil, floorY, stair, ctx, wick, out standP, out bad)) bad = null;
                            else detail = LastStandDetail;
                        }
                        if (bad == null) { ok = true; break; }
                        if (tryLift == 0f) Reject(bad, detail); // 数原因只数默认高度的
                        else LampTrace?.Add($"{room.id} {at} 钉子挪 {tryLift:+0.00;-0.00} m：{bad}" + (detail != null ? $"（{detail}）" : ""));
                    }
                    if (!ok) continue;
                    if (lift != 0f) LampTrace?.Add($"{room.id} {at}：钉子挪 {lift:+0.00;-0.00} m 挂得下");

                    var p = new LampPost { e = e, s = s, hookY = hookY, stand = standP };
                    var w = new Vector2(OnWall(e, s, 0f, pf).x, OnWall(e, s, 0f, pf).z);
                    if (spec.at != null)
                    {
                        p.dist = Vector2.Distance(w, spec.at.Value);
                        p.score = -p.dist;
                    }
                    else
                    {
                        float sum = 0f;
                        foreach (var b in boxes)
                        {
                            if (Mathf.Abs(b.y - fl) > 1.6f || !room.r.Contains(new Vector2(b.x, b.z))) continue;
                            float d = Vector2.Distance(w, new Vector2(b.x, b.z));
                            if (d > BoxReach) continue;
                            p.boxes++;
                            sum += d;
                        }
                        p.score = 100f * p.boxes - sum - .3f * Mathf.Abs(s - (lo + hi) / 2f);
                    }
                    p.score -= 2f * Mathf.Abs(lift); // 挪过高度的柱子排在后面
                    if (best == null || p.score > best.score) best = p;
                }
            }
            why = string.Join("，", rejects.Select(kv => $"{kv.Key} {kv.Value}"));
            return best;
        }

        /// <summary>
        /// 点灯时站的地方：按 <see cref="StandTries"/> 的顺序试，要求是地面（楼梯上和灯下那一级差不多高）、没有家具、
        /// 站得下一个人、眼睛看得到灯芯。都不行时 why = 正前方那一处不行的原因。
        /// </summary>
        static bool FindStand(Edge e, float s, float fl, float ceil, float lampFloor, bool stair, FillCtx ctx, Vector3 wick, out Vector3 stand, out string why)
        {
            stand = default;
            why = null;
            LastStandDetail = null;
            var tries = LampTrace != null ? new List<string>() : null; // 记录用：每一处为什么不行
            string Names(Collider[] cs) => string.Join("、", cs.Take(3).Select(c => (c.transform.parent != null ? c.transform.parent.name + "/" : "") + c.name));
            foreach (var t in StandTries)
            {
                string bad = null, detail = null;
                var sp = OnWall(e, s + t.x, 0f, T + t.y);
                if (!FloorAt(sp, stair ? ceil - .05f : fl + 1f, out float y)
                    || (!stair && Mathf.Abs(y - fl) > .08f)
                    || (stair && Mathf.Abs(y - lampFloor) > .45f))
                    bad = "站的地方不是地面";
                if (bad == null)
                    bad = StandBlocked(ctx, BoxOnWall(e, s + t.x - .3f, s + t.x + .3f, y + .05f, y + 1.6f, T + t.y - .4f, T + t.y + .25f));
                var p = new Vector3(sp.x, y, sp.z);
                float lift = stair ? .5f : .06f; // 楼梯：前面一级更高，胶囊下端抬高
                if (bad == null && Physics.CheckCapsule(p + Vector3.up * (StandR + lift), p + Vector3.up * (StandH - StandR), StandR,
                        Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    bad = "站不下";
                    if (tries != null) detail = Names(Physics.OverlapCapsule(p + Vector3.up * (StandR + lift), p + Vector3.up * (StandH - StandR), StandR,
                        Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore));
                }
                if (bad == null && Physics.Linecast(p + Vector3.up * EyeY, wick, out var seen, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    bad = "看不到灯芯";
                    detail = (seen.collider.transform.parent != null ? seen.collider.transform.parent.name + "/" : "") + seen.collider.name;
                }
                // 2026-12-03：和 PlayerDoorwayTests.FurnitureLeavesInteractionPointsAndOtherFurnitureClear 一样的站人方块，
                // 碰 Containers、Props 下所有 BoxCollider 的包围盒（触发器也算）就不站这里
                if (bad == null && LampStandBlockers != null)
                {
                    var standing = new Bounds(p + Vector3.up * .83f, new Vector3(.48f, 1.64f, .48f));
                    foreach (var b in LampStandBlockers)
                        if (standing.Intersects(b)) { bad = "站的地方挨着家具的碰撞盒"; detail = $"中心 {b.center.x:0.00},{b.center.y:0.00},{b.center.z:0.00}"; break; }
                }
                if (bad == null)
                {
                    stand = p;
                    return true;
                }
                if (why == null) why = bad;
                tries?.Add($"({t.x:0.00},{t.y:0.00}) {bad}" + (detail != null ? $" {detail}" : ""));
            }
            LastStandDetail = tries != null ? string.Join("；", tries) : null;
            return false;
        }

        // ---------- 灯的几何（相对 Body：原点 = 钉子上沿、提梁挂的地方） ----------
        static float LanternH => ExternalModels.LocalBounds("Lantern_01").size.y * LampScale;
        static float LanternBottom => LanternTopGap - LanternH;
        static float WickBelowBody => LanternBottom + WickModelY * LampScale;

        static void BuildLamp(Transform parent, int id, Room room, LampPost post, Material flameMat, Material smokeMat, ref Material glassLit)
        {
            var e = post.e;
            float pf = T + PostDepth(room);
            var go = new GameObject($"OilLamp_{id:00}_{room.id}");
            var rt = go.transform;
            rt.SetParent(parent, false);
            rt.SetPositionAndRotation(OnWall(e, post.s, post.hookY, pf), Quaternion.LookRotation(Inward(e)));
            var lamp = go.AddComponent<OilLampVisual>();

            // 钉在柱子上的铁钩：伸出 9 cm，头往上翘（不动，不投影）
            var hb = new MeshBatch();
            Tube(hb, D.Iron, new List<Vector3> { new Vector3(0f, 0f, -.01f), new Vector3(0f, 0f, .088f), new Vector3(0f, .012f, .103f), new Vector3(0f, .027f, .107f) }, .0045f, 8);
            hb.Box(D.Iron, new Vector3(0f, 0f, .003f), new Vector3(.02f, .02f, .006f));
            hb.Build(rt, "Hook", false);

            // 挂在钩子上、会晃的部分
            var body = ArtKit.Empty(rt, "Body", new Vector3(0f, .0045f, BodyOut));
            var m = ExternalModels.Place("Lantern_01", null, new Vector3(0f, LanternBottom, 0f), Quaternion.Euler(0f, id % 2 == 0 ? 0f : 180f, 0f), LampScale);
            var lantern = ExternalModels.Spawn("Lantern_01", body, m, null, false); // 提梁在模型的 XY 平面里：和墙平行，正好挂在钩子上
            Renderer glass = null;
            if (lantern != null)
            {
                foreach (var t in lantern.GetComponentsInChildren<Transform>(true)) GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
                glass = lantern.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => r.name.ToLowerInvariant().Contains("glass"));
            }
            else Debug.LogWarning("[Hako Art] 廊灯：缺少模型 Lantern_01");
            var glassUnlit = glass != null ? glass.sharedMaterial : null;
            if (glassUnlit != null && glassLit == null) glassLit = LampGlassLitMat(glassUnlit);

            float wickY = WickBelowBody;
            var flame = ArtKit.Empty(body, "Flame", new Vector3(0f, wickY, 0f));
            var fb = new MeshBatch();
            Lathe(fb, flameMat, Vector3.zero, Quaternion.identity, FlameProfile, 12);
            var flameGo = fb.Build(flame, "FlameMesh", false);
            if (flameGo != null) GameObjectUtility.SetStaticEditorFlags(flameGo, 0);
            var wick = ArtKit.Empty(body, "Wick", new Vector3(0f, wickY, 0f));

            // 光源：火苗中间，往屋里挪 2 cm（还在玻璃罩里）。2026-11-29 比过 0.02 / 0.045 / 0.12 m：越往外，墙上过曝的那一圈越大
            var lg = ArtKit.Empty(body, "Glow", new Vector3(0f, wickY + .025f, .02f)).gameObject;
            var light = lg.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = LampColor;
            light.range = LampRange;
            light.intensity = 0f;
            light.shadows = LightShadows.Soft;
            light.shadowNearPlane = .1f; // 墙离光源约 16 cm：近平面再远墙就不挡光了
            light.lightmapBakeType = LightmapBakeType.Realtime;
            light.enabled = false;
            var lightData = light.GetUniversalAdditionalLightData();
            // 软阴影只用 4 次采样（项目默认是高档 16 次）：近处的几盏灯铺满半个画面，逐像素的采样比画阴影图还费
            lightData.softShadowQuality = SoftShadowQuality.Low;
            var data = new SerializedObject(lightData);
            data.FindProperty("m_AdditionalLightsShadowResolutionTier").intValue = LampShadowTier;
            data.ApplyModifiedPropertiesWithoutUndo();

            ParticleSystem smoke = null;
            if (smokeMat != null)
            {
                smoke = OfudaSealSetup.Fx(body, "Smoke", smokeMat, 40);
                smoke.transform.localPosition = new Vector3(0f, LanternBottom + VentModelY * LampScale + .01f, 0f);
                var main = smoke.main;
                main.loop = false;
                main.duration = 1.4f;
                main.startLifetime = new ParticleSystem.MinMaxCurve(1.6f, 2.4f);
                main.startSpeed = 0f;
                main.startSize = new ParticleSystem.MinMaxCurve(.025f, .05f);
                main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                main.startColor = new ParticleSystem.MinMaxGradient(new Color(.16f, .15f, .14f, .5f), new Color(.26f, .25f, .24f, .35f));
                var em = smoke.emission;
                em.rateOverTime = new ParticleSystem.MinMaxCurve(18f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0f)));
                var sh = smoke.shape;
                sh.shapeType = ParticleSystemShapeType.Circle;
                sh.radius = .012f;
                sh.rotation = new Vector3(90f, 0f, 0f);
                OfudaSealSetup.World(smoke, new Vector2(-.02f, .02f), new Vector2(.1f, .22f), new Vector2(-.02f, .02f));
                OfudaSealSetup.Colors(smoke, new[] { (0f, Color.white), (1f, Color.white) }, new[] { (0f, 0f), (.1f, 1f), (.6f, .5f), (1f, 0f) });
                var sol = smoke.sizeOverLifetime;
                sol.enabled = true;
                sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, .6f), new Keyframe(1f, 3.5f)));
                var noise = smoke.noise;
                noise.enabled = true;
                noise.strength = .05f;
                noise.frequency = 2f;
            }

            // 准星：Ignore Raycast 层的触发器（和地上的物品一样用第二条射线找）
            var aim = ArtKit.Empty(rt, "Aim", new Vector3(0f, -.17f, BodyOut));
            aim.gameObject.layer = 2;
            var bc = aim.gameObject.AddComponent<BoxCollider>();
            bc.isTrigger = true;
            bc.size = new Vector3(.2f, .44f, .2f);

            var ip = new GameObject("InteractPoint").transform;
            ip.SetParent(rt, false);
            ip.SetPositionAndRotation(post.stand, Quaternion.LookRotation(-Inward(e)));

            foreach (var t in go.GetComponentsInChildren<Transform>(true))
                if (t.name != "Hook") GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
            bool inCorridor = IsCorridor(room) || room.id == "UraKaidan";
            lamp.EditorConfigure(id, room.id, inCorridor, body, flame, light, LampPeak, glass, glassUnlit, glassLit, smoke, ip, wick);
        }

        /// <summary>
        /// 火苗：不受光，排在玻璃罩后面画（透明队列 +1、不写深度），不然隔着玻璃罩会被罩子的颜色压成灰的。
        /// 灯后面那一小块墙在不开 HDR 的游戏镜头里是白的，火苗颜色太深反而显得比墙暗、发褐，所以用接近白的暖黄。
        /// </summary>
        static Material LampFlameMat()
        {
            ArtKit.EnsureFolder(LampMatDir);
            var sh = Shader.Find("Universal Render Pipeline/Unlit");
            var m = OfudaSealSetup.Upsert(LampMatDir + "/MX_LampFlame.mat", () => new Material(sh));
            m.shader = sh;
            m.SetColor("_BaseColor", LampFlameColor);
            m.SetFloat("_Surface", 1f);   // Transparent
            m.SetFloat("_Blend", 0f);     // Alpha（颜色的 alpha = 1，就是直接盖上去）
            m.SetFloat("_AlphaClip", 0f);
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            m.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + 1;
            m.SetShaderPassEnabled("ShadowCaster", false);
            m.SetShaderPassEnabled("DepthOnly", false);
            EditorUtility.SetDirty(m);
            return m;
        }

        /// <summary>点着时的玻璃罩：原来的玻璃材质（Alpha 混合、保留高光、不投影）加一层暖色自发光。</summary>
        static Material LampGlassLitMat(Material unlit)
        {
            ArtKit.EnsureFolder(LampMatDir);
            var m = OfudaSealSetup.Upsert(LampMatDir + "/MX_LampGlass_Lit.mat", () => new Material(unlit));
            m.shader = unlit.shader;
            m.CopyPropertiesFromMaterial(unlit);
            m.SetOverrideTag("RenderType", "Transparent");
            m.renderQueue = unlit.renderQueue;
            m.SetShaderPassEnabled("ShadowCaster", false);
            m.SetShaderPassEnabled("DepthOnly", false);
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", LampGlassGlow);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            EditorUtility.SetDirty(m);
            return m;
        }
    }
}
