using System.Collections.Generic;
using UnityEngine;

namespace HakoOnna.Art
{
    /// <summary>
    /// 能用火柴点着的煤油提灯（廊灯；2026-11-29，Docs/HakoOnna_Originality_Rework.md 7.7）的表现层。
    /// 美术负责，纯表现，不同步：哪盏点着由程序同步，每个客户端自己调 <see cref="SetLit"/>。
    /// 场景里在 Gameplay/OilLamps/OilLamp_NN_房间 上，一共 12 盏，挂在柱子上的铁钩上。
    /// <list type="bullet">
    /// <item><c>SetLit(true)</c>：点着。火苗从灯芯上窜起来（0.8 秒），玻璃罩透出暖光，照亮周围 3 m 左右。</item>
    /// <item><c>SetLit(false)</c>：灭掉（她开始猎杀的那一刻，她所在房间里的灯）。火苗乱抖几下灭了，灯在钩子上晃一晃，罩子顶上冒一缕烟。</item>
    /// <item><c>SetLit(x, instant: true)</c>：直接到最后的样子，不播过程（迟加入的人、开局）。</item>
    /// </list>
    /// 找灯：<see cref="All"/>（运行时按 <see cref="Id"/> 排好）。Id 0–11 是同步用的编号，场景重新生成也不变。
    /// <see cref="RoomId"/> 和 HouseGraph 的房间 id 一样；<see cref="InCorridor"/> = 走廊、縁側、楼梯上的灯（猎杀时不灭）。
    /// 准星：灯身上一个 BoxCollider 触发器，在 Ignore Raycast 层（不挡路、不挡视线、不影响钥匙点），
    /// 和地上的物品（GroundItem）一样用 Ignore Raycast 层、碰触发器的第二条射线找到，再 GetComponentInParent&lt;OilLampVisual&gt;()。
    /// <see cref="InteractPoint"/>：站的地方（地面上，+Z 朝灯）；<see cref="Wick"/>：点火时手伸到的地方（IK 目标）。
    /// 灯光名额：只有离镜头最近的 <see cref="LightBudget"/> 盏点着的灯（<see cref="CullDistance"/> 以内）照亮周围、投软阴影，
    /// 别的点着的灯只剩火苗和玻璃罩的光（每帧自己挑，不用程序管）。声音不在这里放。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class OilLampVisual : MonoBehaviour
    {
        const float IgniteTime = .8f;   // 火苗从灯芯上窜到正常大小（秒）
        const float GutterTime = .5f;   // 被吹灭：火苗乱抖到灭（秒）
        const float SwingTime = 2.6f;   // 被吹灭以后灯在钩子上晃到停（秒）
        const float SwingDeg = 6f;
        /// <summary>离镜头这么远的灯不画光：雾（Exp² 0.17）10 m 外只剩 5%，灯照到的地方离镜头更远；也省掉它的 6 张阴影图。
        /// 2026-12-04：照亮范围 8 → 16 m（用户：范围和亮度翻倍），这个距离跟着 16 → 24 m，不然 16 m 外的灯照到镜头跟前的那一片会突然亮起 / 灭掉。</summary>
        public const float CullDistance = 24f;
        /// <summary>
        /// 同时照亮周围的灯最多几盏：离镜头最近的几盏点着的灯（别的楼层的排在后面）。一盏是一个带软阴影的点光源（6 张 256² 阴影图），
        /// 费的是把周围 5 m 的东西画 6 遍。2026-11-29 审图机器（批处理编辑器、1080p）12 盏全点着时：名额 4 盏 +3.7 ms、3 盏 +2.75 ms、2 盏 +1.7 ms、不限 +6.5 ms；
        /// 14 个审图机位里 2、3、4 盏拍出来一模一样（再远的灯隔着墙，或者在雾里），留 3 盏是给同时看得见三盏灯的地方。
        /// 名额外的灯不照周围：不带阴影的灯光会穿过墙照到隔壁，所以干脆不照。
        /// </summary>
        public const int LightBudget = 3;
        const float BudgetFade = .4f;   // 进出名额时灯光慢慢亮起 / 暗下（秒）
        const float BudgetKeep = 1f;    // 已经在名额里的灯，别的灯要近这么多（米）才能挤掉它：免得两盏差不多远的灯来回换
        // 别的楼层的灯（和镜头高度差超过 3 m；两处楼梯上的灯从楼上楼下看都不算）排名时当作远 8 m：
        // 隔着楼板照不到这边，不然站在一楼时楼上的灯会占掉名额，门洞里看得见的那间亮着的房间反而黑了
        const float OtherFloorDy = 3f, OtherFloorPenalty = 8f;

        static readonly List<OilLampVisual> all = new List<OilLampVisual>();
        static readonly List<OilLampVisual> rank = new List<OilLampVisual>();
        static readonly System.Comparison<OilLampVisual> byRank = (a, b) => a.rankDist.CompareTo(b.rankDist);
        static Camera[] cams = new Camera[8];
        static int budgetFrame = -1;
        /// <summary>场景里的灯，按 Id 排好（运行时 OnEnable 时登记）。下标不一定等于 Id，按编号找用 <see cref="ById"/>。</summary>
        public static IReadOnlyList<OilLampVisual> All => all;

        /// <summary>按同步编号找灯；没有这盏返回 null。</summary>
        public static OilLampVisual ById(int id)
        {
            foreach (var l in all) if (l.id == id) return l;
            return null;
        }

        [SerializeField] int id;
        [SerializeField] string roomId;
        [SerializeField] bool inCorridor;
        [Tooltip("挂在钩子上、会晃的部分（原点 = 钩子）")] [SerializeField] Transform body;
        [Tooltip("火苗（原点 = 灯芯，按它缩放）")] [SerializeField] Transform flame;
        [SerializeField] Light glow;
        [SerializeField] float glowPeak = 3.2f;
        [SerializeField] Renderer glass;
        [SerializeField] Material glassUnlit, glassLit;
        [SerializeField] ParticleSystem smoke;
        [SerializeField] Transform interactPoint, wick;

        bool lit;
        bool blown;          // 这次灭是从点着的状态灭的：火苗乱抖、灯晃、冒烟
        bool smoked;
        bool inBudget;       // 这一帧在灯光名额里
        float share;         // 灯光现在有几成（0–1）：进了名额往 1 走，出了往 0 走
        float rankDist;
        float since = 99f;   // 上次点着 / 灭掉到现在多少秒

        public int Id => id;
        public string RoomId => roomId;
        public bool InCorridor => inCorridor;
        public bool IsLit => lit;
        /// <summary>站的地方（地面上，+Z 朝灯）。</summary>
        public Transform InteractPoint => interactPoint;
        /// <summary>灯芯：点火时手伸到这里（IK 目标）。</summary>
        public Transform Wick => wick;

        /// <summary>点着 / 灭掉。instant = 直接到最后的样子（迟加入的人、开局）。</summary>
        public void SetLit(bool on, bool instant = false)
        {
            if (on == lit && !instant) return;
            blown = !on && lit && !instant;
            lit = on;
            since = instant ? 99f : 0f;
            smoked = !blown;
            if (instant && smoke != null) smoke.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            Apply();
        }

        void OnEnable()
        {
            if (!Application.isPlaying) return;
            int i = 0;
            while (i < all.Count && all[i].id < id) i++;
            all.Insert(i, this);
        }

        void OnDisable() => all.Remove(this);

        void Update()
        {
            since += Time.deltaTime;
            if (budgetFrame != Time.frameCount)
            {
                budgetFrame = Time.frameCount;
                var cam = Viewer();
                if (cam != null) Budget(cam.transform.position, all);
            }
            share = Mathf.MoveTowards(share, inBudget ? 1f : 0f, Time.deltaTime / BudgetFade);
            if (blown && !smoked && since >= GutterTime * .8f)
            {
                smoked = true;
                if (smoke != null) smoke.Play(true);
            }
            Apply();
        }

        /// <summary>火苗还看得见（点着的，或者正在被吹灭的）。</summary>
        bool Glowing => lit || (blown && since < GutterTime);

        /// <summary>
        /// 按看的人的位置挑出照亮周围的灯：<see cref="CullDistance"/> 以内、最近的 <paramref name="budget"/> 盏还亮着的灯。
        /// 运行时每帧自动跑一次（第一盏灯的 Update 里），灯光进出名额时 0.4 秒淡入淡出；
        /// instant = true 时直接设好、不淡入（编辑器里审图用，没有 Update）。
        /// </summary>
        public static void Budget(Vector3 viewer, IReadOnlyList<OilLampVisual> lamps, bool instant = false, int budget = LightBudget, float cull = CullDistance)
        {
            rank.Clear();
            foreach (var l in lamps)
            {
                if (l == null) continue;
                bool keep = l.inBudget && !instant;
                l.inBudget = false;
                if (!l.Glowing || l.glow == null) continue;
                var at = l.glow.transform.position;
                float d = Vector3.Distance(viewer, at);
                if (d > cull) continue;
                if (Mathf.Abs(viewer.y - at.y) > OtherFloorDy) d += OtherFloorPenalty;
                l.rankDist = keep ? d - BudgetKeep : d;
                rank.Add(l);
            }
            rank.Sort(byRank);
            for (int i = 0; i < rank.Count && i < budget; i++) rank[i].inBudget = true;
            rank.Clear();
            if (!instant) return;
            foreach (var l in lamps)
            {
                if (l == null) continue;
                l.share = l.inBudget ? 1f : 0f;
                l.Apply();
            }
        }

        /// <summary>看的人的镜头：有 MainCamera 标签的那台；没有就挑直接画到屏幕上的透视镜头里 depth 最大的（地图镜头画到贴图上，不算）。</summary>
        static Camera Viewer()
        {
            var main = Camera.main;
            if (main != null) return main;
            int n = Camera.allCamerasCount;
            if (cams.Length < n) cams = new Camera[n * 2];
            n = Camera.GetAllCameras(cams);
            Camera best = null;
            for (int i = 0; i < n; i++)
            {
                var c = cams[i];
                if (c.targetTexture == null && !c.orthographic && (best == null || c.depth > best.depth)) best = c;
                cams[i] = null;
            }
            return best;
        }

        /// <summary>火苗大小（0 = 灭，1 = 正常）。</summary>
        float Level()
        {
            if (lit)
            {
                if (since >= IgniteTime) return 1f;
                float t = since / IgniteTime;
                // 火柴碰到灯芯：先是一小点，然后窜高一下再落回正常大小
                return t < .15f ? .25f : Mathf.Lerp(.25f, 1f, Mathf.SmoothStep(0f, 1f, (t - .15f) / .85f)) + .2f * Mathf.Sin(Mathf.PI * (t - .15f) / .85f);
            }
            if (!blown || since >= GutterTime) return 0f;
            float g = since / GutterTime;
            // 被风吹：大小乱跳，越来越小
            return (1f - g) * (.55f + .6f * Mathf.PerlinNoise(since * 26f, id * 1.7f));
        }

        void Apply()
        {
            float time = Application.isPlaying ? Time.time : 0f;
            float level = Level();
            // 煤油灯的火苗很稳：只有很小的起伏
            float wob = 1f + .1f * (Mathf.PerlinNoise(time * 2.7f, id * 3.1f) - .5f) + .015f * Mathf.Sin(time * 21f + id);
            bool on = level > .01f;
            if (flame != null)
            {
                flame.gameObject.SetActive(on);
                if (on)
                {
                    float h = level * wob;
                    flame.localScale = new Vector3(Mathf.Sqrt(level), h, Mathf.Sqrt(level));
                }
            }
            if (glow != null)
            {
                glow.intensity = glowPeak * level * Mathf.Lerp(1f, wob, .6f) * share;
                glow.enabled = on && share > 0f;
            }
            if (glass != null)
            {
                var m = level > .05f ? glassLit : glassUnlit;
                if (m != null && glass.sharedMaterial != m) glass.sharedMaterial = m;
            }
            if (body != null)
            {
                float swing = blown && since < SwingTime ? SwingDeg * Mathf.Exp(-since * 1.7f) * Mathf.Sin(since * Mathf.PI * 2.3f) : 0f;
                body.localRotation = Quaternion.Euler(0f, 0f, swing);
            }
        }

#if UNITY_EDITOR
        /// <summary>生成场景时用。开局是灭的。</summary>
        public void EditorConfigure(int id, string roomId, bool inCorridor, Transform body, Transform flame, Light glow, float glowPeak,
            Renderer glass, Material glassUnlit, Material glassLit, ParticleSystem smoke, Transform interactPoint, Transform wick)
        {
            this.id = id; this.roomId = roomId; this.inCorridor = inCorridor;
            this.body = body; this.flame = flame; this.glow = glow; this.glowPeak = glowPeak;
            this.glass = glass; this.glassUnlit = glassUnlit; this.glassLit = glassLit;
            this.smoke = smoke; this.interactPoint = interactPoint; this.wick = wick;
            lit = blown = false;
            since = 99f;
            Apply();
        }
#endif
    }
}
