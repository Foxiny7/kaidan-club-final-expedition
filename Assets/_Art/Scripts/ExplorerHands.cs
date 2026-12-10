using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace HakoOnna.Art
{
    /// <summary>
    /// 拿法（美术设定 5.2 的表，数字一样）。2 伸手、3 跪下是 ExplorerVisual 的动作加程序的 IK，不在这里。
    /// 7 两只手（倒汽油、拉桶）不是拿着的东西，用 <see cref="ExplorerHands.Pour"/>、<see cref="ExplorerHands.Haul"/>。
    /// </summary>
    public enum HoldStyle
    {
        /// <summary>0 不拿在手上（寒暖計、包、尸骨布包）：Hold 这种物品等于收起来</summary>
        None = 0,
        /// <summary>1 拿着：金属探测仪。右手握着，探头贴地左右扫</summary>
        Carry = 1,
        /// <summary>4 举到眼前：血银镜、伏角计（SetRaised）</summary>
        HoldUp = 4,
        /// <summary>5 往嘴边：提神药（Use）</summary>
        Drink = 5,
        /// <summary>6 推向她：御守、符纸（Use）</summary>
        Push = 6,
        /// <summary>8 近战挥：柴刀、镰刀、木刀（Use）</summary>
        Melee = 8,
        /// <summary>9 猎枪：右手一只手拿（2026-12-04 起；左手留给手电），SetRaised 抵肩瞄准，Use 开枪，Reload 装弹（只有这时左手过来）</summary>
        Gun = 9,
    }

    /// <summary>
    /// 控制器 Hands 层（第 1 层，只管上半身）里的片段：Explorer_&lt;名字&gt;.anim，状态 Hands_&lt;名字&gt;。
    /// 都来自 Quaternius Universal Animation Library 1、2（CC0），对应表在编辑器脚本 ExplorerAnimSetup.Hands.cs。
    /// </summary>
    public enum HandsClip
    {
        None,
        /// <summary>举在胸前（Idle_Torch_Loop 镜像成右手，循环）</summary>
        HoldUp,
        /// <summary>喝（Consume 镜像成右手）</summary>
        Drink,
        /// <summary>整条胳膊往前推（Spell_Simple_Shoot 镜像成右手）</summary>
        Push,
        /// <summary>柴刀往下劈（Sword_Regular_A），控制器里自动接 NataRecover</summary>
        NataChop,
        /// <summary>柴刀收回来（Sword_Regular_A_Rec）</summary>
        NataRecover,
        /// <summary>镰刀横挥、刀尖在前，打中后往回一勾（Kama_Strike，Tools~/explorer_kama.py，2026-12-03），控制器里自动接 KamaRecover</summary>
        KamaHook,
        /// <summary>镰刀收回来（Kama_Strike_Rec）</summary>
        KamaRecover,
        /// <summary>木刀举过头劈（Sword_Attack）</summary>
        BokkenSwing,
        /// <summary>猎枪端着（Pistol_Idle_Loop 的身体，循环）</summary>
        GunReady,
        /// <summary>猎枪抵肩瞄准（Pistol_Aim_Neutral 的身体）；上下看由 ExplorerVisual 的抬头低头管，不另外混</summary>
        GunAim,
        /// <summary>开枪（Pistol_Shoot 的身体）</summary>
        GunShoot,
        /// <summary>装弹（Pistol_Reload 的身体）</summary>
        GunReload,
        /// <summary>拿法 7 倒汽油（Farm_Watering，3.8 秒：提起来、往前左右浇、放下来）</summary>
        Pour,
    }

    /// <summary>
    /// 手握在物品上的地方，在物品自己的坐标里（预制体根节点；猎枪的前托在枪管的坐标里），米。
    /// 手的朝向和 ExplorerVisual.PlaceHand 一样：+Z 沿手指、+Y 手背；右手 +X 是小指那边。
    /// </summary>
    [Serializable]
    public struct ItemGrip
    {
        [Tooltip("拳心")] public Vector3 point;
        [Tooltip("沿握柄，朝拇指那头（刀身、瓶口、镜面那头）")] public Vector3 axis;
        [Tooltip("指节朝哪（刃口、枪口、御守的正面）")] public Vector3 face;
        [Tooltip("握柄半径（米）：拳心离手心多深")] public float radius;
        [Tooltip("手指握多紧（ExplorerVisual.GripHand 的 curl）")] public float curl;
        [Tooltip("捏纸（日记、日历页、信）：纸在握点那里的厚度，米；0 = 不是纸，照 curl 握拳")] public float sheet;
        [Tooltip("捏纸：纸的厚度中间的一点（物品坐标）")] public Vector3 sheetPoint;
        [Tooltip("捏纸：纸的正面朝哪（物品坐标），拇指压在这一面")] public Vector3 sheetNormal;

        public ItemGrip(Vector3 point, Vector3 axis, Vector3 face, float radius, float curl)
        {
            this.point = point;
            this.axis = axis.normalized;
            this.face = face.normalized;
            this.radius = radius;
            this.curl = curl;
            sheet = 0f;
            sheetPoint = sheetNormal = Vector3.zero;
        }

        /// <summary>填过（axis 不是 0）。</summary>
        public bool IsSet => axis.sqrMagnitude > .5f;
    }

    /// <summary>
    /// 第一人称：握点在镜头坐标里的样子（x 右、y 上、z 前，米）。物品跟着镜头摆，像 FPS 里拿在手上的模型（美术设定 5.2，用户 2026-11-29 定）。
    /// </summary>
    [Serializable]
    public struct ViewPose
    {
        [Tooltip("握点（拳心）在哪")] public Vector3 at;
        [Tooltip("握柄朝哪（朝拇指那头）")] public Vector3 axis;
        [Tooltip("指节朝哪")] public Vector3 face;
        [Tooltip("右肘往哪边弯（镜头坐标）；0 = 默认的右下后方。镰刀横挥时肘抬到接近肩高（2026-12-03）")] public Vector3 elbow;

        public ViewPose(Vector3 at, Vector3 axis, Vector3 face) : this(at, axis, face, Vector3.zero) { }

        public ViewPose(Vector3 at, Vector3 axis, Vector3 face, Vector3 elbow)
        {
            this.at = at;
            this.axis = axis.normalized;
            this.face = face.normalized;
            this.elbow = elbow;
        }

        public bool IsSet => axis.sqrMagnitude > .5f;

        /// <summary>手的朝向（镜头坐标里）。</summary>
        public Quaternion Frame => ExplorerHands.Frame(axis, face, false);
    }

    /// <summary>第一人称用一次时经过的一个姿势。</summary>
    [Serializable]
    public struct ViewKey
    {
        [Tooltip("在整个动作里的时刻（0–1）")] [Range(0f, 1f)] public float time;
        public ViewPose pose;
        [Tooltip("不停，顺着弧线过去（前后两个姿势定方向）；不勾 = 在这里停一下（缓入缓出），和以前一样")] public bool through;

        public ViewKey(float time, ViewPose pose, bool through = false)
        {
            this.time = time;
            this.pose = pose;
            this.through = through;
        }
    }

    /// <summary>
    /// 探索者手上拿的物品（美术设定 5.2）：生成物品模型，放进右手（猎枪也是右手一只手，装弹时左手过来），举起来、用一次、装弹时手和物品怎么动。
    /// 加在探索者根节点（ExplorerVisual 那个物体）上：<c>var hands = ExplorerHands.For(visual);</c>
    /// <list type="bullet">
    /// <item>别人看到的（View = null）：控制器 Hands 层播上半身的片段，物品跟着片段里的右手。
    ///   站着不动（不蹲、在地上、没在做 ExplorerVisual 的动作）时 HandsLegs 层让腿和胯也播同一个片段，整个人和审核图一样；
    ///   走着、蹲着时腿照常走，上半身按片段里胯的朝向拧过去（ExplorerHandsTracks；片段做的时候整个人是转着身的），转身、弯腰各有上限。
    ///   探测仪和猎枪不跟片段：物品按身体摆，手用 IK 握上去。</item>
    /// <item>自己看到的（View = 镜头）：不用片段（Hands 层权重一直是 0），物品按镜头摆（目录里的 view、viewRaised、viewMotion、viewReload），
    ///   右手用 IK 握上去（猎枪装弹时加左手）；换东西时旧的往下出画面，新的再从下面上来。</item>
    /// <item>手上没东西时什么骨头都不碰，Hands 层权重是 0。被抓、死了的时候用 <see cref="Clear"/>：马上收起来，不做过渡。</item>
    /// <item>每帧：Update 里 <see cref="Tick"/>（层的权重、动作计时），LateUpdate 里 <see cref="Place"/>（物品和手）。执行顺序 1000：
    ///   在 ExplorerVisual（-100）和程序摆手电、伸手（0）之后。编辑器里出图时自己调这两个。</item>
    /// <item>纯表现，不同步：别人那边由程序按同步来的数据调同样的方法。物品自己的样子（镜子上的血、伏角计的针）由程序拿
    ///   <see cref="Item"/> 上的 BloodMirrorVisual / DipNeedleVisual 去设；猎枪的掰开、塞弹由这里管（<see cref="Reload"/>）。</item>
    /// <item>拿法 7 两只手（倒汽油、拉桶）在 ExplorerHands.TwoHands.cs：<see cref="Pour"/>、<see cref="Haul"/>、<see cref="EndTwoHands"/>。</item>
    /// </list>
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(1000)]
    public sealed partial class ExplorerHands : MonoBehaviour
    {
        // ------------------------------------------------------------------ 控制器里的名字（编辑器 ExplorerAnimSetup 用同一组）

        public const string LayerName = "Hands";
        /// <summary>第 2 层：和 Hands 一样的状态，只管根（身体的位置和朝向）和两条腿；站着不动时 ExplorerHands 把它调上来。</summary>
        public const string LegsLayerName = "HandsLegs";
        public const string EmptyState = "Hands_Empty";
        public static string StateName(HandsClip clip) => "Hands_" + clip;
        public static string ClipName(HandsClip clip) => "Explorer_" + clip;
        /// <summary>劈 → 收、勾 → 收：控制器里自动接上，过渡这么多秒。</summary>
        public const float ChainFade = .08f;

        /// <summary>挥完自动接着播的“收”；没有就是 None。</summary>
        public static HandsClip Chain(HandsClip clip) => clip switch
        {
            HandsClip.NataChop => HandsClip.NataRecover,
            HandsClip.KamaHook => HandsClip.KamaRecover,
            _ => HandsClip.None,
        };

        // ------------------------------------------------------------------ 握法

        /// <summary>拳心离 Hand 骨头：沿手指 9.2 cm、往手心 1.7 cm + 握柄半径（和握手电一样）。</summary>
        public const float FistAlong = .092f, FistPalm = .017f;

        /// <summary>拳心在手的坐标里（+Z 沿手指、+Y 手背）。</summary>
        public static Vector3 Fist(float radius) => new Vector3(0f, -(FistPalm + radius), FistAlong);

        /// <summary>握在 axis（朝拇指那头）上、指节朝 face 时手的朝向（+Z 指节、+Y 手背），在给出 axis、face 的那个坐标里。</summary>
        public static Quaternion Frame(Vector3 axis, Vector3 face, bool left)
        {
            var x = (left ? axis : -axis).normalized;
            var z = Vector3.ProjectOnPlane(face, x);
            if (z.sqrMagnitude < 1e-8f) z = Vector3.Cross(x, Mathf.Abs(x.y) < .9f ? Vector3.up : Vector3.right);
            z.Normalize();
            return Quaternion.LookRotation(z, Vector3.Cross(z, x));
        }

        // ------------------------------------------------------------------ 时间和摆位

        const float FadeIn = .12f, FadeOut = .2f;                 // Hands 层权重
        const float RaiseSeconds = .2f;                            // 举起来、放下（第一人称、猎枪的摆位）
        const float EquipSeconds = .2f, EquipDrop = .25f;          // 第一人称换东西：往下 25 cm 出画面
        // 探测仪：探头左右扫；第三人称右手离右肩（身体的水平坐标：右、上、前），探头离地
        const float SweepDegrees = 22f, SweepDegreesView = 20f, SweepPeriod = 2.4f, DetectorClear = .04f;
        static readonly Vector3 DetectorHand = new Vector3(.03f, -.46f, .30f);
        // 猎枪装弹：掰开（打过的退出来）、每塞一发、合上；摆到装弹的姿势和回来
        const float GunOpen = .4f, GunShell = .55f, GunClose = .3f, GunBlend = .2f;
        const float LeftFollow = 18f;                              // 左手在前托和散弹之间换的快慢（1/秒）
        // 开枪：枪口往上跳的角度（度）随时间；第一人称每度往后坐 3 mm
        static readonly float[] KickAt = { 0f, .05f, .16f, .40f, .55f }, KickDeg = { 0f, 10f, 5f, 1f, 0f };
        const float RecoilPerDegree = .003f;
        // 第三人称走着用：上半身拧到片段里胯的朝向（Turn）。腿不跟着转，所以转身、弯腰各有个上限（度）；
        // 片段自己也拧着腰（木刀劈的时候胸比胯多转 60° 多），走着时胸和胯之间总共最多 MaxTotalTwist
        const float MaxTwist = 60f, MaxLean = 20f, MaxTotalTwist = 60f;
        // 站着不动算法（米/秒）：低于 StillSpeed 腿全播片段，高于 MoveSpeed 腿全照常走；腿换过去要 LegsFade 秒
        const float StillSpeed = .2f, MoveSpeed = .6f, LegsFade = .2f;
        // 第一人称肘往哪边弯（镜头坐标）
        static readonly Vector3 ViewElbowRight = new Vector3(1f, -1f, -.5f), ViewElbowLeft = new Vector3(-.4f, -1f, 0f),
            ViewElbowLoad = new Vector3(-.5f, -1f, -.3f);
        // 第一人称跟着身体晃（ViewSway）：换成用、装弹时多久淡掉 / 回来；每米偏移物品绕拳心偏多少度；重的（近战、猎枪）多晃多少
        const float SwayFade = .15f, SwayTilt = 150f, SwayHeavy = 1.2f;

        // ------------------------------------------------------------------ 状态

        enum Act { None, Use, Reload }

        ExplorerVisual visual;
        Animator animator;
        bool ready, layerChecked, hasParams;
        int layer = -1, legsLayer = -1;
        Quaternion rightGrip = Quaternion.identity, leftGrip = Quaternion.identity;
        Transform[] spine = Array.Empty<Transform>();   // 脊柱、胸、上胸：Turn 分着转
        Transform hipsBone, spineBone, leftLeg, rightLeg; // 量胯的朝向（ExplorerHandsTracks.Frame）
        Transform leftChest, rightChest;                  // 量胸的朝向：两边锁骨的根（没有锁骨就用上臂）
        Transform view;

        ItemArtCatalog.Entry entry, pending;        // 手上的；第一人称换东西时等旧的收完再拿出来的
        bool hasPending;
        Transform item;
        ShotgunVisual gun;
        bool spawnedForView, shown = true, gunIdle;
        float equip = 1f;                           // 第一人称拿出来：0 在下面 → 1 到位

        Transform leaving;                          // 第一人称正往下收的那件
        ItemGrip leavingGrip;
        Vector3 leavingAt;
        Quaternion leavingRot;                      // 开始收的时候在镜头坐标里的样子（物品根节点）
        float leaveClock;

        bool raised;
        float raise01;
        Act act;
        float actClock, actSeconds;
        int reloadShells, loadingShell = -1;
        HandsClip current = HandsClip.None;
        float weight, appliedWeight;
        float still, appliedLegs;                   // 站着不动的程度（0–1，平滑过的）；HandsLegs 层设了的权重
        float twistPrev;                            // 上一帧要拧的角度（连续的，过了 ±180° 也不翻）
        bool twistKnown;
        float sweepClock, lastDt;
        Vector3 leftAt;
        Quaternion leftRot;
        bool leftKnown;
        float swayWeight = 1f;                      // ViewSway 现在用多少（0–1.2，平滑过的）

        static readonly Dictionary<string, float> Lengths = new Dictionary<string, float>();
        static readonly int SpeedId = Animator.StringToHash(ExplorerVisual.ParamSpeed), CrouchId = Animator.StringToHash(ExplorerVisual.ParamCrouch),
            GroundedId = Animator.StringToHash(ExplorerVisual.ParamGrounded);

        // ------------------------------------------------------------------ 给程序用的

        /// <summary>拿到（没有就加上）这个探索者的 ExplorerHands。</summary>
        public static ExplorerHands For(ExplorerVisual visual)
        {
            if (visual == null) return null;
            var hands = visual.GetComponent<ExplorerHands>();
            return hands != null ? hands : visual.gameObject.AddComponent<ExplorerHands>();
        }

        /// <summary>第一人称：镜头（或者正好跟着镜头的节点），物品跟着它摆；null（默认）= 别人看到的。</summary>
        public Transform View
        {
            get => view;
            set
            {
                if (view == value) return;
                view = value;
                if (leaving != null) FinishLeaving();
                else if (item != null && (view != null) != spawnedForView) Respawn();
                if (can != null) RespawnCan();
            }
        }

        /// <summary>
        /// 程序用右手伸向门把、容器（拿法 2，NetworkPlayer 的 reach）时设 true：物品跟着右手走，手由程序的 PlaceHand 摆；
        /// 伸完设回 false。
        /// </summary>
        public bool Reaching { get; set; }

        /// <summary>
        /// 第一人称：右手这一帧跟着身体晃多少（镜头坐标，米），程序每帧设：走路的步子（和左手的手电同一个步子，稍晚一点）加呼吸
        /// （用户 2026-12-03：右手拿的东西不要一直僵着一个姿势，参考左手）。物品绕拳心跟着偏一点点。
        /// 用（挥、喝、推、开枪）和装弹时不加（淡出 0.15 秒）；猎枪抵肩不加；举到眼前看加一半；近战和猎枪多 20%。别人看到的不用。
        /// </summary>
        public Vector3 ViewSway { get; set; }

        /// <summary>手上拿的物品（目录里的 id）；没拿是 null。第一人称换东西的那 0.4 秒里已经是新的了。</summary>
        public string Holding => Held?.id;

        /// <summary>手上那件的拿法。</summary>
        public HoldStyle Style => Held?.hold ?? HoldStyle.None;

        /// <summary>手上那件物品的模型；没有（或者还在等旧的收完）时 null。设镜子上的血、伏角计的针时用。</summary>
        public Transform Item => item;

        /// <summary>举着（拿法 4 举到眼前、猎枪抵肩）。</summary>
        public bool Raised => raised;

        /// <summary>正在用（喝、推、挥、开枪）或者装弹。</summary>
        public bool Busy => act != Act.None;

        /// <summary>手上这件用一次要多久（秒）：喝、推、挥完收回来、开枪。别的拿法是 0。</summary>
        public float UseSeconds => UseSecondsFor(Held);

        /// <summary>装 shells 发（1 或 2）要多久（秒）：掰开、塞弹、合上。</summary>
        public static float ReloadSeconds(int shells) => GunOpen + Mathf.Clamp(shells, 1, 2) * GunShell + GunClose;

        ItemArtCatalog.Entry Held => hasPending ? pending : readBase ?? entry;

        // 举起来读时换上的那件（目录的 readAs，例如日记本换成翻开的本子）：entry 是换上的，readBase 是原来拿着的（Holding 照样报它）
        ItemArtCatalog.Entry readBase;

        /// <summary>
        /// 拿出这件物品（目录里的 id，例如 "Item_Nata"）；null 收起来。拿法 0 的（寒暖計）等于收起来。
        /// 正在用、装弹时直接换（打断）。第一人称：旧的往下出画面（0.2 秒），新的再从下面上来（0.2 秒）。
        /// </summary>
        public void Hold(string id)
        {
            Init();
            if (two != Two.None) ClearTwo();   // 两只手的动作（倒汽油、拉桶）还没收完时拿东西：马上结束
            var next = Find(id);
            if (next == Held) return;
            act = Act.None;
            raised = false;
            if (view != null && (item != null || leaving != null))
            {
                // 第一人称手臂藏起来的时候（被抓的演出）不做过渡
                if (visual != null && visual.Arms != null && !visual.Arms.enabled)
                {
                    Clear();
                    entry = next;
                    Spawn();
                    return;
                }
                if (item != null) BeginLeaving();
                pending = next;
                hasPending = true;
                return;
            }
            Drop();
            entry = next;
            Spawn();
        }

        /// <summary>
        /// 马上收起来：物品删掉，Hands 层权重马上归 0，不做往下收的过渡。被抓、死了的时候用（拖进去的演出要接管整个骨架）。
        /// 正在倒汽油、拉桶的也马上停（模型回到原地）。之后手上没东西，这个脚本就不碰骨头。
        /// </summary>
        public void Clear()
        {
            ClearTwo();
            Drop();
            if (leaving != null) Kill(leaving.gameObject);
            leaving = null;
            entry = pending = null;
            hasPending = false;
            act = Act.None;
            raised = false;
            raise01 = 0f;
            Reaching = false;
            weight = still = 0f;
            twistKnown = false;
            if (layer >= 0 && animator != null)
            {
                animator.SetLayerWeight(layer, 0f);
                appliedWeight = 0f;
                if (legsLayer >= 0) animator.SetLayerWeight(legsLayer, 0f);
                appliedLegs = 0f;
                if (current != HandsClip.None) PlayBoth(EmptyState);
            }
            current = HandsClip.None;
        }

        /// <summary>举起来（拿法 4 举到眼前看、猎枪抵肩瞄准）或放下。别的拿法不管。</summary>
        public void SetRaised(bool on) => raised = on;

        /// <summary>
        /// 用一次：喝（5）、推（6）、挥（8）、开枪（9；抵肩时身体也播开枪的片段，不抵肩就只往上跳）。
        /// 没拿东西、正在用或装弹时不理，返回 false。动作长 <see cref="UseSeconds"/>；效果什么时候算（喝下去、砍中）由玩法定。
        /// </summary>
        public bool Use()
        {
            if (entry == null || item == null || act != Act.None) return false;
            HandsClip clip;
            switch (entry.hold)
            {
                case HoldStyle.Drink:
                case HoldStyle.Push:
                case HoldStyle.Melee:
                    clip = entry.useClip;
                    break;
                case HoldStyle.Gun:
                    clip = raised ? HandsClip.GunShoot : HandsClip.None;
                    break;
                default:
                    return false;
            }
            Begin(Act.Use, UseSecondsFor(entry));
            if (view == null && clip != HandsClip.None) Cue(clip, true);
            return true;
        }

        /// <summary>猎枪装弹：掰开、塞 shells 发（1 或 2）、合上，长 <see cref="ReloadSeconds"/>。不是猎枪、正在用时返回 false。</summary>
        public bool Reload(int shells)
        {
            if (gun == null || act != Act.None) return false;
            reloadShells = Mathf.Clamp(shells, 1, 2);
            Begin(Act.Reload, ReloadSeconds(reloadShells));
            if (view == null) Cue(HandsClip.GunReload, true);
            return true;
        }

        // ------------------------------------------------------------------ 每帧

        void Update() => Tick(Time.deltaTime);

        void LateUpdate() => Place();

        void OnDisable()
        {
            if (two != Two.None) ClearTwo();
            if (layer < 0 || animator == null) return;
            weight = appliedWeight = still = appliedLegs = 0f;
            animator.SetLayerWeight(layer, 0f);
            if (legsLayer >= 0) animator.SetLayerWeight(legsLayer, 0f);
        }

        void OnDestroy()
        {
            if (!Application.isPlaying) return;   // 编辑器里跟着探索者一起删
            if (item != null) Destroy(item.gameObject);
            if (leaving != null) Destroy(leaving.gameObject);
        }

        /// <summary>每帧调一次：Update 里自动调；编辑器里出图时自己调，在 Animator.Update 之前。</summary>
        public void Tick(float dt)
        {
            Init();
            if (visual == null) return;
            dt = Mathf.Max(0f, dt);
            lastDt = dt;
            sweepClock += dt;
            if (leaving != null)
            {
                leaveClock += dt;
                if (leaveClock >= EquipSeconds) FinishLeaving();
            }
            if (item != null && equip < 1f) equip = Mathf.MoveTowards(equip, 1f, dt / EquipSeconds);
            if (act != Act.None)
            {
                actClock += dt;
                if (actClock >= actSeconds) act = Act.None;
            }
            bool up = item != null && raised && act != Act.Reload && (entry.hold == HoldStyle.HoldUp || entry.hold == HoldStyle.Gun);
            raise01 = Mathf.MoveTowards(raise01, up ? 1f : 0f, dt / RaiseSeconds);
            if (item != null) ReadSwap();
            swayWeight = Mathf.MoveTowards(swayWeight, SwayTarget(), dt / SwayFade);
            if (gun != null) GunTick();
            TickTwo(dt);
            Layer(dt);
        }

        /// <summary>
        /// 每帧 <see cref="Place"/> 摆完以后调（第三人称上半身已经按片段拧过去了）。程序在这里把左手再握回手电上：
        /// 左手拿手电、右手拿单手的物品（用户 2026-12-03），程序自己的 LateUpdate 比这里早，拧腰会把左手带走。
        /// </summary>
        public Action AfterPlace;

        /// <summary>
        /// 每帧调一次：LateUpdate 里自动调；编辑器里出图时在 Animator.Update、ExplorerVisual.ApplyPose 之后自己调。
        /// 摆物品，手握上去。手上没东西时什么都不做（<see cref="AfterPlace"/> 照样调）。
        /// </summary>
        public void Place()
        {
            PlaceItem();
            AfterPlace?.Invoke();
        }

        void PlaceItem()
        {
            if (visual == null) return;
            if (two != Two.None)
            {
                PlaceTwo();
                return;
            }
            if (view != null && leaving != null) PlaceLeaving();
            if (item == null || entry == null) return;
            bool show = view == null || visual.Arms == null || visual.Arms.enabled;   // 第一人称手臂藏起来时物品也藏
            if (show != shown)
            {
                shown = show;
                item.gameObject.SetActive(show);
            }
            if (!show) return;
            if (view == null && !Reaching) Turn();
            if (Reaching || view == null && entry.hold != HoldStyle.Carry && entry.hold != HoldStyle.Gun) InHand();
            else if (view != null) PlaceInView();
            else if (entry.hold == HoldStyle.Carry) DetectorOnBody();
            else GunOnBody();
        }

        // ------------------------------------------------------------------ 物品

        void Init()
        {
            if (ready) return;
            visual = GetComponent<ExplorerVisual>();
            if (visual == null) return;
            ready = true;
            animator = visual.Animator;
            rightGrip = ProbeGrip(visual, false);
            leftGrip = ProbeGrip(visual, true);
            spine = SpineBones(animator);
            if (animator != null && animator.isHuman)
            {
                hipsBone = animator.GetBoneTransform(HumanBodyBones.Hips);
                spineBone = animator.GetBoneTransform(HumanBodyBones.Spine);
                leftLeg = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                rightLeg = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                leftChest = animator.GetBoneTransform(HumanBodyBones.LeftShoulder);
                rightChest = animator.GetBoneTransform(HumanBodyBones.RightShoulder);
                if (leftChest == null || rightChest == null)
                {
                    leftChest = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                    rightChest = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
                }
            }
        }

        static Transform[] SpineBones(Animator a)
        {
            if (a == null || !a.isHuman) return Array.Empty<Transform>();
            var list = new List<Transform>(3);
            foreach (var b in new[] { HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest })
            {
                var t = a.GetBoneTransform(b);
                if (t != null) list.Add(t);
            }
            return list.ToArray();
        }

        // ExplorerVisual 的握法（手的骨头 → 手的朝向）是私有的：让 PlaceHand 把手摆成单位朝向，读出来，再把手臂放回去
        static Quaternion ProbeGrip(ExplorerVisual v, bool left)
        {
            var hand = left ? v.LeftHand : v.RightHand;
            if (hand == null || hand.parent == null || hand.parent.parent == null) return Quaternion.identity;
            Transform lower = hand.parent, upper = lower.parent;
            Quaternion u = upper.localRotation, l = lower.localRotation, h = hand.localRotation;
            v.PlaceHand(left, hand.position, Quaternion.identity, Vector3.down);
            var grip = Quaternion.Inverse(hand.rotation);
            upper.localRotation = u;
            lower.localRotation = l;
            hand.localRotation = h;
            return grip;
        }

        static ItemArtCatalog.Entry Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            var catalog = ItemArtCatalog.Load();
            var e = catalog != null ? catalog.Find(id) : null;
            if (e == null || e.prefab == null)
            {
                Debug.LogWarning("[ExplorerHands] 物品目录里没有 " + id);
                return null;
            }
            return e.hold == HoldStyle.None ? null : e;
        }

        void Spawn()
        {
            hasPending = false;
            pending = null;
            if (entry == null || visual == null) return;
            var go = Instantiate(entry.prefab, transform, false);
            go.name = entry.prefab.name;
            item = go.transform;
            gun = go.GetComponent<ShotgunVisual>();
            spawnedForView = view != null;
            Dress(go, spawnedForView);
            shown = true;
            equip = spawnedForView ? 0f : 1f;
            raise01 = 0f;
            gunIdle = leftKnown = false;
            loadingShell = -1;
        }

        // 第一人称（跟着镜头的手臂）：不投影子（影子由站直的那份身体投），和手臂一样收程序的补光（渲染层）。
        // 自己那份站直、只投影子的身体（SetFirstPerson(true)、没有 View）：物品也只投影子，不然低头会看到第二件。
        // 预制体里本来就不投影子的零件（玻璃、相框里的照片）在这份上整个不画（forceRenderingOff）：它们照常画出来的话，
        // 自己的画面里会有一张照片飘在空中（用户 2026-12-03 截图：相框举起来时照片悬在头前面）
        void Dress(GameObject go, bool forView)
        {
            var like = forView ? visual.Arms : visual.Body;
            uint layers = like != null ? like.renderingLayerMask : 0u;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (forView) r.shadowCastingMode = ShadowCastingMode.Off;
                else if (visual.FirstPerson && r.shadowCastingMode == ShadowCastingMode.Off) r.forceRenderingOff = true;
                else if (visual.FirstPerson) r.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
                // 只投影子的那份：渲染层和身体完全一样（游戏把这份身体单放一层，自己的手电不给它投影）
                if (!forView && visual.FirstPerson && like != null) r.renderingLayerMask = layers;
                else r.renderingLayerMask |= layers;
            }
        }

        void Drop()
        {
            if (item != null) Kill(item.gameObject);
            item = null;
            gun = null;
            entry = null;
            readBase = null;
        }

        /// <summary>
        /// 举起来读（拿法 4）时手上换成目录里 readAs 那件（日记本 → 翻开的本子，2026-12-03），一开始举就换；
        /// 放下、回到拿着的位置以后换回来。换的时候举到哪、拿出来到哪都接着走，不重新从画面下面上来。
        /// </summary>
        void ReadSwap()
        {
            if (readBase == null)
            {
                if (!raised || entry.hold != HoldStyle.HoldUp || string.IsNullOrEmpty(entry.readAs)) return;
                var open = Find(entry.readAs);
                if (open == null) return;
                var held = entry;
                SwapModel(open);
                readBase = held;
            }
            else if (!raised && raise01 <= 0f)
            {
                var back = readBase;
                readBase = null;
                SwapModel(back);
            }
        }

        void SwapModel(ItemArtCatalog.Entry e)
        {
            float r = raise01, eq = equip;
            if (item != null) Kill(item.gameObject);
            item = null;
            gun = null;
            entry = e;
            Spawn();
            raise01 = r;
            equip = eq;
        }

        void Respawn()
        {
            var e = entry;
            var b = readBase;
            Drop();
            entry = e;
            Spawn();
            readBase = b;   // 举着读的时候换了镜头：还是翻开的那件
        }

        void BeginLeaving()
        {
            if (leaving != null) Kill(leaving.gameObject);
            leaving = item;
            leavingGrip = entry.grip;
            var inv = Quaternion.Inverse(view.rotation);
            leavingAt = inv * (item.position - view.position);
            leavingRot = inv * item.rotation;
            leaveClock = 0f;
            item = null;
            gun = null;
            entry = null;
            readBase = null;
        }

        void FinishLeaving()
        {
            if (leaving != null) Kill(leaving.gameObject);
            leaving = null;
            if (!hasPending) return;
            entry = pending;
            Spawn();
        }

        static void Kill(GameObject go)
        {
            if (go == null) return;
            if (Application.isPlaying) Destroy(go);
            else DestroyImmediate(go);
        }

        void Begin(Act a, float seconds)
        {
            act = a;
            actClock = 0f;
            actSeconds = Mathf.Max(.05f, seconds);
        }

        float UseSecondsFor(ItemArtCatalog.Entry e)
        {
            if (e == null) return 0f;
            switch (e.hold)
            {
                case HoldStyle.Drink:
                case HoldStyle.Push:
                case HoldStyle.Melee:
                    var next = Chain(e.useClip);
                    return Length(e.useClip) + (next != HandsClip.None ? Length(next) - ChainFade : 0f);
                case HoldStyle.Gun:
                    return Mathf.Max(KickAt[KickAt.Length - 1], Length(HandsClip.GunShoot));
                default:
                    return 0f;
            }
        }

        // 片段长度从控制器里读（五个人共用一个控制器）；读不到时当 1 秒
        float Length(HandsClip clip)
        {
            if (clip == HandsClip.None) return 0f;
            string name = ClipName(clip);
            if (Lengths.TryGetValue(name, out float seconds)) return seconds;
            var ctrl = animator != null ? animator.runtimeAnimatorController : null;
            if (ctrl != null)
                foreach (var c in ctrl.animationClips)
                    if (c != null) Lengths[c.name] = c.length;
            if (!Lengths.TryGetValue(name, out seconds)) Lengths[name] = seconds = 1f;
            return seconds;
        }

        // ------------------------------------------------------------------ Hands 层（第三人称）

        HandsClip Steady()
        {
            if (view != null || item == null || entry == null) return HandsClip.None;
            if (entry.hold == HoldStyle.Gun) return raised ? HandsClip.GunAim : HandsClip.GunReady;
            if (entry.hold == HoldStyle.HoldUp && raised) return entry.useClip != HandsClip.None ? entry.useClip : HandsClip.HoldUp;
            return HandsClip.None;
        }

        bool FindLayer()
        {
            if (layer >= 0) return true;
            if (layerChecked || animator == null || animator.runtimeAnimatorController == null || !animator.isInitialized) return false;
            layerChecked = true;
            layer = animator.GetLayerIndex(LayerName);
            legsLayer = animator.GetLayerIndex(LegsLayerName);   // 旧的控制器没有：那就一直只播上半身
            int found = 0;
            foreach (var p in animator.parameters)
                if (p.nameHash == SpeedId || p.nameHash == CrouchId || p.nameHash == GroundedId) found++;
            hasParams = found == 3;
            return layer >= 0;
        }

        // Hands、HandsLegs 两层一起切（两层的状态和过渡一模一样，一起切就一直对得上）
        void PlayBoth(string state)
        {
            animator.Play(state, layer, 0f);
            if (legsLayer >= 0) animator.Play(state, legsLayer, 0f);
        }

        void Cue(HandsClip clip, bool restart)
        {
            if (clip == HandsClip.None || !FindLayer()) return;
            if (!restart && clip == current) return;
            if (weight <= .001f) PlayBoth(StateName(clip));
            else
            {
                animator.CrossFadeInFixedTime(StateName(clip), FadeIn, layer, 0f);
                if (legsLayer >= 0) animator.CrossFadeInFixedTime(StateName(clip), FadeIn, legsLayer, 0f);
            }
            current = clip;
        }

        void Layer(float dt)
        {
            if (!FindLayer()) return;
            var steady = Steady();
            if (act == Act.None && steady != HandsClip.None) Cue(steady, false);
            bool on = view == null && (act != Act.None ? current != HandsClip.None : steady != HandsClip.None);
            // 用完回到“什么都不播”的：最后 FadeOut 秒就开始淡出，片段放完时正好没了
            if (on && act == Act.Use && steady == HandsClip.None && actClock >= actSeconds - FadeOut) on = false;
            // 倒汽油：片段播完前 FadeOut 秒开始淡出；提前停（EndTwoHands）也淡出
            if (two == Two.Pour) on = view == null && current == HandsClip.Pour && !twoEnding && twoClock < PourSeconds - FadeOut;
            if (view != null) weight = 0f;   // 第一人称不用片段
            else weight = Mathf.MoveTowards(weight, on ? 1f : 0f, dt / (on ? FadeIn : FadeOut));
            if (!Mathf.Approximately(weight, appliedWeight))
            {
                animator.SetLayerWeight(layer, weight);
                appliedWeight = weight;
            }
            // 站着不动：腿和胯也播片段（HandsLegs）。蹲着、在空中、ExplorerVisual 在做动作（跪下、伸手）时不播，腿照常
            float target = 0f;
            if (legsLayer >= 0 && hasParams && view == null && (UsesLegs(entry) || two == Two.Pour) && animator.GetBool(GroundedId) &&
                !animator.GetBool(CrouchId) && !visual.Acting)
                target = 1f - Mathf.InverseLerp(StillSpeed, MoveSpeed, animator.GetFloat(SpeedId));
            still = Mathf.MoveTowards(still, target, dt / LegsFade);
            float legs = legsLayer >= 0 ? weight * still : 0f;
            if (legsLayer >= 0 && !Mathf.Approximately(legs, appliedLegs))
            {
                animator.SetLayerWeight(legsLayer, legs);
                appliedLegs = legs;
            }
            if (weight <= 0f && current != HandsClip.None && act == Act.None)
            {
                PlayBoth(EmptyState);
                current = HandsClip.None;
            }
        }

        // 跟片段的拿法（举到眼前、喝、推、挥）站着时腿也播；探测仪、猎枪不跟片段
        static bool UsesLegs(ItemArtCatalog.Entry e) =>
            e != null && (e.hold == HoldStyle.HoldUp || e.hold == HoldStyle.Drink || e.hold == HoldStyle.Push || e.hold == HoldStyle.Melee);

        // ------------------------------------------------------------------ 第三人称（别人看到的）

        // Hands 层只管上半身，胯来自底下那层（站着不动时是 HandsLegs，和片段一样；走着、蹲着时是走、蹲的动作）。
        // 可喝、推、挥的片段做的时候整个人是转着身、弯着腰的，胯不对的话上半身跟着歪，胳膊冲着旁边。
        // 这里把上半身拧到“胯在片段里的朝向”上：片段里胯该朝的方向 ÷ 胯现在的朝向，分到脊柱、胸、上胸（腰慢慢拧过去，不在一个关节上折）。
        // 腿不跟着转：转身最多 MaxTwist、弯腰侧倾最多 MaxLean。站着不动时胯本来就对，算出来差不多是 0。
        // 根节点用模型自己的（ExplorerVisual 横移时转开身体，再把上身转回看的方向；这里在它上面接着拧）。猎枪、探测仪按身体摆，不拧
        void Turn()
        {
            if (weight <= 0f || layer < 0 || spine.Length == 0 || hipsBone == null || spineBone == null || leftLeg == null || rightLeg == null ||
                entry.hold == HoldStyle.Gun || entry.hold == HoldStyle.Carry || animator == null || !animator.isInitialized)
            {
                twistKnown = false;
                return;
            }
            var tracks = ExplorerHandsTracks.Load();
            if (tracks == null) return;
            var root = animator.transform.rotation;
            var now = ExplorerHandsTracks.Frame(hipsBone.position, spineBone.position, leftLeg.position, rightLeg.position);
            var want = root * ClipHips(tracks, Quaternion.Inverse(root) * now);
            var turn = want * Quaternion.Inverse(now);
            // 拆成绕“上”转（转身）和剩下的（弯腰、侧倾）。转身的角度接着上一帧算（劈的时候转过 180° 也不会突然翻到另一边）
            var up = animator.transform.up;
            float twist = Mathf.DeltaAngle(0f, 2f * Mathf.Atan2(Vector3.Dot(new Vector3(turn.x, turn.y, turn.z), up), turn.w) * Mathf.Rad2Deg);
            var lean = turn * Quaternion.Inverse(Quaternion.AngleAxis(twist, up));
            if (twistKnown) twist = twistPrev + Mathf.DeltaAngle(twistPrev, twist);
            if (Mathf.Abs(twist) > 270f) twist -= 360f * Mathf.Sign(twist);
            twistPrev = twist;
            twistKnown = true;
            float t = Mathf.Clamp(twist, -MaxTwist, MaxTwist);
            // 走着：胸已经比胯多拧了 own（片段自己的），加上 t 以后胸和胯之间总共不超过 MaxTotalTwist。站着不动时胯也跟着片段，不限
            float own = ChestOverHips(now, up);
            t = Mathf.Lerp(Mathf.Clamp(t, -MaxTotalTwist - own, MaxTotalTwist - own), t, still);
            var limited = Cap(lean, MaxLean) * Quaternion.AngleAxis(t, up);
            var step = Quaternion.Slerp(Quaternion.identity, limited, weight / spine.Length);
            foreach (var b in spine) b.rotation = step * b.rotation;
        }

        // 胸（两边锁骨根的连线）比胯（hips 的朝向）多往右转了多少度（绕 up，往右为正，和 AngleAxis(+, up) 一样）
        float ChestOverHips(Quaternion hips, Vector3 up)
        {
            if (leftChest == null || rightChest == null) return 0f;
            var chest = Vector3.ProjectOnPlane(Vector3.Cross(rightChest.position - leftChest.position, up), up);
            var front = Vector3.ProjectOnPlane(hips * Vector3.forward, up);
            if (chest.sqrMagnitude < 1e-8f || front.sqrMagnitude < 1e-8f) return 0f;
            return Vector3.SignedAngle(front, chest, up);
        }

        // 片段里胯该朝哪（模型根节点的坐标里）：Hands 层现在的状态播到哪；过渡中按过渡的进度混。
        // 没有记录的状态（空状态）当作“不用拧”，也就是现在的朝向 now
        Quaternion ClipHips(ExplorerHandsTracks tracks, Quaternion now)
        {
            var a = animator.GetCurrentAnimatorStateInfo(layer);
            var ta = tracks.Find(StateClip(a.shortNameHash));
            var qa = ta != null ? ta.At(a.normalizedTime) : now;
            if (!animator.IsInTransition(layer)) return qa;
            var b = animator.GetNextAnimatorStateInfo(layer);
            var tb = tracks.Find(StateClip(b.shortNameHash));
            var qb = tb != null ? tb.At(b.normalizedTime) : now;
            return Quaternion.Slerp(qa, qb, animator.GetAnimatorTransitionInfo(layer).normalizedTime);
        }

        static Dictionary<int, HandsClip> stateClips;

        static HandsClip StateClip(int stateHash)
        {
            if (stateClips == null)
            {
                stateClips = new Dictionary<int, HandsClip>();
                foreach (HandsClip c in Enum.GetValues(typeof(HandsClip)))
                    if (c != HandsClip.None) stateClips[Animator.StringToHash(StateName(c))] = c;
            }
            return stateClips.TryGetValue(stateHash, out var clip) ? clip : HandsClip.None;
        }

        // 转的角度最多 maxDegrees（轴不变）
        static Quaternion Cap(Quaternion q, float maxDegrees)
        {
            q.ToAngleAxis(out float angle, out var axis);
            if (angle > 180f)
            {
                angle = 360f - angle;
                axis = -axis;
            }
            if (angle <= maxDegrees || axis.sqrMagnitude < .5f || float.IsNaN(axis.x)) return q;
            return Quaternion.AngleAxis(maxDegrees, axis);
        }

        // 物品跟着动作里（或程序的 IK 摆好）的右手
        void InHand()
        {
            var hand = visual.RightHand;
            if (hand == null) return;
            var g = entry.grip;
            var frame = hand.rotation * rightGrip;
            var rot = frame * Quaternion.Inverse(Frame(g.axis, g.face, false));
            item.SetPositionAndRotation(hand.position + frame * Fist(g.radius) - rot * g.point, rot);
            Fingers(visual, false, g, item);
        }

        // 身体的坐标：右肩、朝前、朝右（水平）。“前”是玩家朝的方向（父节点），横移时身体转开也不变
        void Body(out Vector3 shoulder, out Vector3 fwd, out Vector3 right)
        {
            shoulder = visual.RightHand.parent.parent.position;
            var t = transform.parent != null ? transform.parent : transform;
            fwd = Vector3.ProjectOnPlane(t.forward, Vector3.up);
            if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.ProjectOnPlane(t.up, Vector3.up);
            fwd.Normalize();
            right = Vector3.Cross(Vector3.up, fwd);
        }

        float Sweep() => Mathf.Sin(sweepClock * (2f * Mathf.PI / SweepPeriod));

        // 拿法 1：探测仪往前低下去，探头最低那点离脚底 4 cm，左右扫；右手 IK 握上去
        void DetectorOnBody()
        {
            var g = entry.grip;
            Body(out var shoulder, out var fwd, out var right);
            var turn = Quaternion.AngleAxis(SweepDegrees * Sweep(), Vector3.up);
            var f = turn * fwd;
            var at = shoulder + turn * (right * DetectorHand.x + Vector3.up * DetectorHand.y + fwd * DetectorHand.z);
            var side = Vector3.Cross(Vector3.up, f);
            var level = Frame(Vector3.up, f, false) * Quaternion.Inverse(Frame(g.axis, g.face, false));
            var arm = level * (entry.tip - g.point);
            float ground = transform.position.y + DetectorClear, best = 45f, err = float.MaxValue;
            for (float a = 5f; a <= 85f; a += 1f)
            {
                float e = Mathf.Abs(at.y + (Quaternion.AngleAxis(a, side) * arm).y - ground);
                if (e < err)
                {
                    err = e;
                    best = a;
                }
            }
            var rot = Quaternion.AngleAxis(best, side) * level;
            item.SetPositionAndRotation(at - rot * g.point, rot);
            HandOnto(false, g, item, right - Vector3.up - fwd * .4f);
        }

        // 拿法 9：枪按身体摆（端着 / 抵肩 / 装弹之间过渡），右手 IK 握上去，装弹时加左手
        void GunOnBody()
        {
            Body(out var shoulder, out var fwd, out var right);
            var up = Vector3.up;
            // 端着：枪托夹在腋下前面，枪口朝前下 35°
            GunAt(gun.Butt, shoulder + fwd * .10f - up * .12f - right * .02f, Quaternion.AngleAxis(35f, right) * fwd, out var pos, out var rot);
            float aim = Smooth01(raise01);
            if (aim > 0f)
            {
                // 抵肩：枪托在右肩窝，枪管指向眼睛前方 3 m、低 6 cm 的地方
                var eye = visual.Eyes;
                var butt = shoulder - right * .05f + fwd * .06f - up * .03f;
                var bore = (eye.position + eye.forward * 3f - up * .06f - butt).normalized;
                GunAt(gun.Butt, butt, bore, out var p, out var r);
                pos = Vector3.Lerp(pos, p, aim);
                rot = Quaternion.Slerp(rot, r, aim);
            }
            float load = act == Act.Reload ? ReloadBlend() : 0f;
            if (load > 0f)
            {
                // 装弹：枪口朝前下、往里偏 15°，弹膛在胸前
                var bore = Quaternion.AngleAxis(-15f, up) * Quaternion.AngleAxis(48f, right) * fwd;
                GunAt(gun.Breech, shoulder + fwd * .34f - up * .28f - right * .14f, bore, out var p, out var r);
                pos = Vector3.Lerp(pos, p, load);
                rot = Quaternion.Slerp(rot, r, load);
            }
            float kick = act == Act.Use ? Kick(actClock) : 0f;
            if (kick > 0f)
            {
                // 枪口绕右手往上跳
                var pivot = pos + rot * entry.grip.point;
                var q = Quaternion.AngleAxis(-kick, Vector3.Cross(up, rot * gun.Bore).normalized);
                pos = pivot + q * (pos - pivot);
                rot = q * rot;
            }
            item.SetPositionAndRotation(pos, rot);
            HandOnto(false, entry.grip, item, right - up - fwd * (.3f * aim));
            LeftOnGun(-right * .4f - up, -right * .3f - up);
            // 左手不上枪的时候垂在身侧（用户 2026-12-04 单手持枪；端枪的动作本来是两只手的，左手会停在半空）。
            // 拿着手电时游戏那边随后会把左手摆到手电上，盖过这里。
            float free = 1f - (act == Act.Reload ? ReloadBlend() : 0f);
            if (free > 0f && visual.LeftHand)
            {
                var top = visual.LeftHand.parent.parent.position;
                visual.PlaceHand(true, top - up * .52f + fwd * .05f - right * .05f,
                    Quaternion.LookRotation(-up + fwd * .15f, -right), -fwd - right * .3f, free);
            }
        }

        void GunAt(Vector3 point, Vector3 at, Vector3 bore, out Vector3 pos, out Quaternion rot)
        {
            rot = Quaternion.LookRotation(bore, Vector3.up) * Quaternion.Inverse(Quaternion.LookRotation(gun.Bore, gun.Top));
            pos = at - rot * point;
        }

        // ------------------------------------------------------------------ 第一人称（自己看到的）

        void PlaceInView()
        {
            var g = entry.grip;
            var e = entry;
            var at = e.view.at;
            var frame = e.view.Frame;
            var elbow = ElbowOf(e.view);
            if (raise01 > 0f && e.viewRaised.IsSet) Blend(ref at, ref frame, ref elbow, e.viewRaised, Smooth01(raise01));
            if (act == Act.Use && e.viewMotion != null && e.viewMotion.Length > 0)
                Motion(e.viewMotion, actClock / actSeconds, ref at, ref frame, ref elbow);
            if (act == Act.Reload && e.viewReload.IsSet) Blend(ref at, ref frame, ref elbow, e.viewReload, ReloadBlend());
            if (e.hold == HoldStyle.Carry) frame = Quaternion.AngleAxis(SweepDegreesView * Sweep(), Vector3.up) * frame;   // 探头左右扫，绕握点
            if (e.hold == HoldStyle.Gun && act == Act.Use)
            {
                float kick = Kick(actClock);
                frame = Quaternion.AngleAxis(-kick, Vector3.right) * frame;   // 枪口绕右手往上跳
                at -= Vector3.forward * (kick * RecoilPerDegree);
            }
            if (equip < 1f) at.y -= EquipDrop * (1f - Smooth01(equip));
            // 跟着身体晃（步子、呼吸）：拳心挪一点，物品绕拳心偏一点
            var sway = ViewSway * swayWeight;
            if (sway.sqrMagnitude > 1e-12f)
            {
                at += sway;
                frame = Quaternion.Euler(sway.y * SwayTilt, 0f, -sway.x * SwayTilt) * frame;
            }
            var vr = view.rotation;
            var hand = vr * frame;
            var rot = hand * Quaternion.Inverse(Frame(g.axis, g.face, false));
            var grip = view.position + vr * at;
            item.SetPositionAndRotation(grip - rot * g.point, rot);
            visual.PlaceHand(false, grip - hand * Fist(g.radius), hand, vr * elbow);
            Fingers(visual, false, g, item);
            if (gun != null) LeftOnGun(vr * ViewElbowLeft, vr * ViewElbowLoad);
        }

        // 收起来的那件往下出画面，右手跟着
        void PlaceLeaving()
        {
            float s = Smooth01(leaveClock / EquipSeconds);
            var vr = view.rotation;
            leaving.SetPositionAndRotation(view.position + vr * (leavingAt - Vector3.up * (EquipDrop * s) + ViewSway * swayWeight), vr * leavingRot);
            var g = leavingGrip;
            var hand = leaving.rotation * Frame(g.axis, g.face, false);
            visual.PlaceHand(false, leaving.TransformPoint(g.point) - hand * Fist(g.radius), hand, vr * ViewElbowRight);
            Fingers(visual, false, g, leaving);
        }

        // 第一人称右肘往哪边弯：姿势里没填（0）就是默认的
        static Vector3 ElbowOf(ViewPose p) => p.elbow.sqrMagnitude > 1e-4f ? p.elbow.normalized : ViewElbowRight.normalized;

        static void Blend(ref Vector3 at, ref Quaternion frame, ref Vector3 elbow, ViewPose to, float t)
        {
            at = Vector3.Lerp(at, to.at, t);
            frame = Quaternion.Slerp(frame, to.Frame, t);
            elbow = Vector3.Slerp(elbow, ElbowOf(to), t);
        }

        // 按时刻在 keys 之间走，开头和结尾是传进来的姿势。在姿势上停一下（缓入缓出）；勾了 through 的不停，
        // 握点顺着前后两个姿势定的方向过去（Hermite，Catmull-Rom 的速度），转动和肘也不在那里减速。都不勾时和以前一模一样
        static void Motion(ViewKey[] keys, float t, ref Vector3 at, ref Quaternion frame, ref Vector3 elbow)
        {
            t = Mathf.Clamp01(t);
            int n = keys.Length;
            Vector3 baseAt = at, baseElbow = elbow;
            Quaternion baseFrame = frame;
            // 0 = 传进来的姿势（时刻 0），1..n = keys，n + 1 = 又回到传进来的姿势（时刻 1）
            float T(int i) => i <= 0 ? 0f : i > n ? 1f : keys[i - 1].time;
            Vector3 A(int i) => i <= 0 || i > n ? baseAt : keys[i - 1].pose.at;
            bool Through(int i) => i >= 1 && i <= n && keys[i - 1].through;
            Vector3 V(int i) => Through(i) ? (A(i + 1) - A(i - 1)) / Mathf.Max(1e-4f, T(i + 1) - T(i - 1)) : Vector3.zero;
            int s = 0;
            while (s < n && t > T(s + 1)) s++;
            float span = T(s + 1) - T(s);
            float u = span > 1e-5f ? Mathf.Clamp01((t - T(s)) / span) : 1f;
            float u2 = u * u, u3 = u2 * u;
            float h10 = u3 - 2f * u2 + u, h01 = 3f * u2 - 2f * u3, h11 = u3 - u2;
            at = Vector3.Lerp(A(s), A(s + 1), h01) + span * (h10 * V(s) + h11 * V(s + 1));
            float k = h01 + (Through(s) ? h10 : 0f) + (Through(s + 1) ? h11 : 0f);
            var f0 = s == 0 ? baseFrame : keys[s - 1].pose.Frame;
            var f1 = s + 1 > n ? baseFrame : keys[s].pose.Frame;
            var e0 = s == 0 ? baseElbow : ElbowOf(keys[s - 1].pose);
            var e1 = s + 1 > n ? baseElbow : ElbowOf(keys[s].pose);
            frame = Quaternion.Slerp(f0, f1, k);
            elbow = Vector3.Slerp(e0, e1, k);
        }

        // 第一人称跟着身体晃多少（ViewSway）
        float SwayTarget()
        {
            var e = Held;
            if (e == null || act != Act.None || two != Two.None) return 0f;
            float k = e.hold == HoldStyle.Melee || e.hold == HoldStyle.Gun ? SwayHeavy : 1f;
            if (e.hold == HoldStyle.Gun) k *= 1f - raise01;
            else if (e.hold == HoldStyle.HoldUp) k *= 1f - .5f * raise01;
            return k;
        }

        // ------------------------------------------------------------------ 两种都用

        /// <summary>
        /// 手已经摆到物品上以后手指怎么握：纸类（grip.sheet 大于 0）捏住，四指贴背面、拇指压正面，不穿过纸（用户 2026-12-03：“不要穿模”）；
        /// 别的照 curl 握拳。
        /// </summary>
        public static void Fingers(ExplorerVisual v, bool left, ItemGrip g, Transform on)
        {
            if (g.sheet > 0f && on != null) v.PinchHand(left, on.TransformPoint(g.sheetPoint), on.TransformDirection(g.sheetNormal), g.sheet);
            else v.GripHand(left, g.curl, 1f);
        }

        void HandOnto(bool left, ItemGrip g, Transform on, Vector3 elbow)
        {
            var frame = on.rotation * Frame(g.axis, g.face, left);
            visual.PlaceHand(left, on.TransformPoint(g.point) - frame * Fist(g.radius), frame, elbow);
            Fingers(visual, left, g, on);
        }

        // 猎枪的左手（用户 2026-12-04：“现在单手使用猎枪，左手也可以用手电筒”）：平时不上枪——空着，或者由程序摆成拿手电的样子；
        // 只有装弹时过来（跟着 ReloadBlend 过去、回来）：托着前托（跟着枪管转），捏着那一发的底火那头往里推；两个位置之间平滑地换（在枪的坐标里）
        void LeftOnGun(Vector3 elbowForend, Vector3 elbowLoad)
        {
            float on = act == Act.Reload ? ReloadBlend() : 0f;
            if (on <= 0f)
            {
                leftKnown = false;
                return;
            }
            Vector3 wrist;
            Quaternion frame;
            float curl, thumb;
            if (loadingShell >= 0)
            {
                frame = Quaternion.LookRotation(gun.BoreNow, gun.TopNow);   // 手背朝上、手指顺着枪管
                wrist = gun.Rim(loadingShell) - frame * new Vector3(0f, -.03f, .08f);
                curl = .7f;
                thumb = .8f;
            }
            else
            {
                var f = gun.Forend;
                frame = gun.Barrels.rotation * Frame(f.axis, f.face, true);
                wrist = gun.Barrels.TransformPoint(f.point) - frame * Fist(f.radius);
                curl = f.curl;
                thumb = 1f;
            }
            var localAt = item.InverseTransformPoint(wrist);
            var localRot = Quaternion.Inverse(item.rotation) * frame;
            if (!leftKnown)
            {
                leftAt = localAt;
                leftRot = localRot;
                leftKnown = true;
            }
            else
            {
                float k = 1f - Mathf.Exp(-LeftFollow * lastDt);
                leftAt = Vector3.Lerp(leftAt, localAt, k);
                leftRot = Quaternion.Slerp(leftRot, localRot, k);
            }
            visual.PlaceHand(true, item.TransformPoint(leftAt), item.rotation * leftRot, loadingShell >= 0 ? elbowLoad : elbowForend, on);
            if (on > .5f) visual.GripHand(true, curl, thumb);
        }

        // 装弹的样子跟着时间走：掰开（打过的退出来、拿掉）、一发一发塞进去、合上
        void GunTick()
        {
            if (act != Act.Reload)
            {
                loadingShell = -1;
                if (gunIdle) return;
                gun.SetLoaded(2);
                gun.SetPose(0f);
                gunIdle = true;
                return;
            }
            gunIdle = false;
            float t = actClock;
            int n = reloadShells, first = 2 - n;
            float close = GunOpen + n * GunShell;
            float open = t < close ? Smooth01((t - .1f) / .22f) : 1f - Smooth01((t - close) / .22f);
            loadingShell = -1;
            if (t < GunOpen)
            {
                float pull = .05f * Smooth01((t - .22f) / .14f);
                gun.SetLoaded(t >= GunOpen - .04f ? first : 2);
                gun.SetPose(open, first <= 0 ? pull : 0f, pull);
            }
            else if (t < close)
            {
                int j = Mathf.Min(n - 1, (int)((t - GunOpen) / GunShell));
                float u = (t - GunOpen) / GunShell - j;
                int k = first + j;
                float pull = .035f * (1f - Smooth01((u - .3f) / .45f));
                gun.SetLoaded(k + 1);
                gun.SetPose(open, k == 0 ? pull : 0f, k == 1 ? pull : 0f);
                loadingShell = k;
            }
            else
            {
                gun.SetLoaded(2);
                gun.SetPose(open);
            }
        }

        float ReloadBlend() => Smooth01(actClock / GunBlend) * Smooth01((actSeconds - actClock) / GunBlend);

        static float Kick(float t)
        {
            for (int i = 1; i < KickAt.Length; i++)
                if (t < KickAt[i]) return Mathf.Lerp(KickDeg[i - 1], KickDeg[i], (t - KickAt[i - 1]) / (KickAt[i] - KickAt[i - 1]));
            return 0f;
        }

        static float Smooth01(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * (3f - 2f * x);
        }
    }
}
