using UnityEngine;

namespace HakoOnna.Art
{
    /// <summary>
    /// 猎杀时被她抓住的探索者（2026-12-02）：被按得跪下、头被她两只手捧住往上扳，两只手抓着她的手腕掰；
    /// 处决 = 脖子被拧断，人软下去。和 ExplorerDragIn 一样不用动作片段，每帧把骨头重新摆一遍。
    ///
    /// 程序这样用（HuntView）：
    ///   var held = new ExplorerExecution(visual, her);   // 抓住的那一刻
    ///   held.Apply(settle, wring, time);                 // 每帧 LateUpdate 里、别的摆手摆灯之后
    ///   held.End();                                      // 被救下（护身符、她被打倒）：放回原处
    ///   var corpse = held.Leave();                       // 处决完：留下一具尸体（独立的物体，自己倒下，一直躺到对局结束），原来的模型由程序藏起来
    /// settle 0..1 = 从被抓那一刻的姿势到跪好；wring 0..1 = 脖子拧到头；time 只给挣扎的抖动用（秒）。
    /// 跪着时两眼在她本地坐标的 HakoOnnaHunter.VictimEyes，人面朝她。
    /// </summary>
    public sealed class ExplorerExecution
    {
        const float Lean = 20f, HeadBack = 34f, Splay = 24f, ShinBack = 88f, FootBack = 162f;   // 度
        const float KneeRadius = .055f, FootRadius = .04f;
        const float WristUp = .07f, GripShort = .08f, ClutchJitter = .02f, ClutchRate = 7f;
        const float Twist = 9f, TwistRate = 2.6f, Shake = 6f, ShakeRate = 8f;
        const float WringNeck = 35f, WringHead = 75f, WringTilt = 28f, Sag = 16f, SagDrop = .11f;

        readonly ExplorerVisual model;
        readonly HakoOnnaHunter her;
        readonly Transform root, eyes, herLeft, herRight;
        readonly Transform spine, chest, neck, head;
        readonly Transform hips;
        readonly Transform[] bones;
        readonly Vector3[] restPosition, kneelPosition;
        readonly Quaternion[] restRotation, kneelRotation;
        Quaternion[] standRotation;
        readonly Vector3 startPosition, startLocalPosition, startScale, kneelRoot;
        readonly Quaternion startRotation, startLocalRotation;
        readonly float side, sunk;
        float lastSettle, lastWring, lastTime;
        bool posed;
        static readonly Quaternion Facing = Quaternion.Euler(0f, 180f, 0f);

        public ExplorerExecution(ExplorerVisual model, HakoOnnaHunter her)
        {
            this.model = model;
            this.her = her;
            root = model.transform;
            eyes = model.Eyes != null ? model.Eyes : root;
            startPosition = root.position;
            startRotation = root.rotation;
            startLocalPosition = root.localPosition;
            startLocalRotation = root.localRotation;
            startScale = root.localScale;
            side = Vector3.Dot(startPosition - her.transform.position, her.transform.right) >= 0f ? 1f : -1f;

            var animator = model.Animator;
            bool human = animator != null && animator.isHuman;
            Transform Bone(HumanBodyBones b) => human ? animator.GetBoneTransform(b) : null;
            hips = Bone(HumanBodyBones.Hips);
            bones = hips != null ? hips.GetComponentsInChildren<Transform>(true) : new Transform[0];
            spine = Bone(HumanBodyBones.Spine);
            chest = Bone(HumanBodyBones.UpperChest) ?? Bone(HumanBodyBones.Chest);
            neck = Bone(HumanBodyBones.Neck);
            head = Bone(HumanBodyBones.Head);
            foreach (var t in her.GetComponentsInChildren<Transform>(true))
            {
                if (t.name.EndsWith("Left_Hand", System.StringComparison.Ordinal)) herLeft = t;
                else if (t.name.EndsWith("Right_Hand", System.StringComparison.Ordinal)) herRight = t;
            }

            int n = bones.Length;
            restPosition = new Vector3[n];
            restRotation = new Quaternion[n];
            kneelPosition = new Vector3[n];
            kneelRotation = new Quaternion[n];
            for (int i = 0; i < n; i++)
            {
                restPosition[i] = bones[i].localPosition;
                restRotation[i] = bones[i].localRotation;
            }
            if (n == 0) return;

            // 跪姿从站姿（控制器的站着不动第一帧）摆出来：大腿往前放、小腿折到身后平放在地上，上身前倾，头往后仰看着她
            if (animator.runtimeAnimatorController != null)
            {
                animator.Play(ExplorerVisual.StateStand, 0, 0f);
                animator.Update(0f);
            }
            var standPosition = new Vector3[n];
            standRotation = new Quaternion[n];
            for (int i = 0; i < n; i++)
            {
                standPosition[i] = bones[i].localPosition;
                standRotation[i] = bones[i].localRotation;
            }
            Transform[] upper = { Bone(HumanBodyBones.LeftUpperLeg), Bone(HumanBodyBones.RightUpperLeg) },
                lower = { Bone(HumanBodyBones.LeftLowerLeg), Bone(HumanBodyBones.RightLowerLeg) },
                foot = { Bone(HumanBodyBones.LeftFoot), Bone(HumanBodyBones.RightFoot) },
                toes = { Bone(HumanBodyBones.LeftToes), Bone(HumanBodyBones.RightToes) };
            var floor = root.position;
            float Kneel(float thigh, float lean)
            {
                root.SetPositionAndRotation(floor, startRotation);
                for (int i = 0; i < n; i++) bones[i].SetLocalPositionAndRotation(standPosition[i], standRotation[i]);
                Vector3 right = root.right, up = root.up;
                // 站姿时各骨头相对根节点的朝向：小腿和脚直接按“朝下的骨头转到朝后”来摆
                var lowerStand = new Quaternion[2];
                var footStand = new Quaternion[2];
                for (int s = 0; s < 2; s++)
                {
                    lowerStand[s] = lower[s] != null ? lower[s].rotation : Quaternion.identity;
                    footStand[s] = foot[s] != null ? foot[s].rotation : Quaternion.identity;
                }
                Turn(spine, Quaternion.AngleAxis(lean * .6f, right));
                Turn(chest, Quaternion.AngleAxis(lean * .4f, right));
                Turn(neck, Quaternion.AngleAxis(-HeadBack * .4f, right));
                Turn(head, Quaternion.AngleAxis(-HeadBack * .6f, right));
                for (int s = 0; s < 2; s++)
                {
                    var splay = Quaternion.AngleAxis((s == 0 ? -1f : 1f) * Splay, up);
                    Turn(upper[s], splay * Quaternion.AngleAxis(-thigh, right));
                    if (lower[s] != null) lower[s].rotation = splay * Quaternion.AngleAxis(ShinBack, right) * lowerStand[s];
                    if (foot[s] != null) foot[s].rotation = splay * Quaternion.AngleAxis(FootBack, right) * footStand[s];
                }
                float lowest = float.MaxValue;
                for (int s = 0; s < 2; s++)
                {
                    if (lower[s] != null) lowest = Mathf.Min(lowest, lower[s].position.y - KneeRadius);
                    if (foot[s] != null) lowest = Mathf.Min(lowest, foot[s].position.y - FootRadius);
                    if (toes[s] != null) lowest = Mathf.Min(lowest, toes[s].position.y - FootRadius * .5f);
                }
                if (lowest < float.MaxValue) root.position += Vector3.up * (floor.y - lowest);
                return eyes.position.y - floor.y;
            }
            // 大腿放得越平人越矮：二分到两眼的高度正好；个子高、放平了还不够矮的再多弯腰
            // 她放大以后可能比跪直的人还高：先把腰挺直，再不够的差多少记下来（人留在地上，不悬空）
            float want = HakoOnnaHunter.VictimEyes.y * her.transform.lossyScale.y, lo = 5f, hi = 88f, bend = Lean;
            if (Kneel(lo, Lean) < want)
            {
                float a = -6f, b = Lean;
                for (int i = 0; i < 12; i++)
                {
                    bend = (a + b) * .5f;
                    if (Kneel(lo, bend) < want) b = bend;
                    else a = bend;
                }
                hi = lo;
            }
            else if (Kneel(hi, Lean) > want)
            {
                float a = Lean, b = 70f;
                for (int i = 0; i < 12; i++)
                {
                    bend = (a + b) * .5f;
                    if (Kneel(hi, bend) > want) a = bend;
                    else b = bend;
                }
                lo = hi;
            }
            for (int i = 0; i < 12 && hi - lo > .05f; i++)
            {
                float mid = (lo + hi) * .5f;
                if (Kneel(mid, bend) > want) lo = mid;
                else hi = mid;
            }
            sunk = Mathf.Max(0f, want - Kneel((lo + hi) * .5f, bend));
            for (int i = 0; i < n; i++)
            {
                kneelPosition[i] = bones[i].localPosition;
                kneelRotation[i] = bones[i].localRotation;
            }
            // 根节点放哪，两眼才在她面前那个点：记成“根节点相对两眼”的偏移（面朝她的那个朝向里）
            kneelRoot = Quaternion.Inverse(root.rotation) * (root.position - eyes.position);
            root.SetPositionAndRotation(startPosition, startRotation);
            for (int i = 0; i < n; i++) bones[i].SetLocalPositionAndRotation(restPosition[i], restRotation[i]);
        }

        static void Turn(Transform bone, Quaternion by)
        {
            if (bone != null) bone.rotation = by * bone.rotation;
        }

        /// <summary>每帧调一次（LateUpdate 里，别的摆手、摆灯之后）。模型或她已经被删掉时什么都不做。</summary>
        public void Apply(float settle, float wring, float time)
        {
            if (root == null || her == null || bones.Length == 0) return;
            lastSettle = settle;
            lastWring = wring;
            lastTime = time;
            posed = true;
            float w = Mathf.SmoothStep(0f, 1f, settle), snap = Mathf.Clamp01(wring), limp = Mathf.SmoothStep(0f, 1f, snap);
            var hers = her.transform;
            var facing = hers.rotation * Facing;
            var kneelAt = hers.TransformPoint(HakoOnnaHunter.VictimEyes) + facing * kneelRoot + Vector3.down * sunk;
            root.SetPositionAndRotation(Vector3.Lerp(startPosition, kneelAt, w), Quaternion.Slerp(startRotation, facing, w));
            root.localScale = startScale;
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] == null) continue;
                bones[i].SetLocalPositionAndRotation(Vector3.Lerp(restPosition[i], kneelPosition[i], w),
                    Quaternion.Slerp(restRotation[i], kneelRotation[i], w));
            }

            // 挣扎：上身来回拧，肩膀跟着晃；脖子断了就不动了
            float struggle = w * (1f - limp);
            Vector3 up = root.up, right = root.right, forward = root.forward;
            if (struggle > 0f)
            {
                float twist = (Mathf.PerlinNoise(time * TwistRate, 1.3f) * 2f - 1f) * Twist * struggle;
                float shake = (Mathf.PerlinNoise(time * ShakeRate, 7.9f) * 2f - 1f) * Shake * struggle;
                Turn(spine, Quaternion.AngleAxis(twist, up));
                Turn(chest, Quaternion.AngleAxis(twist * .6f + shake, up) * Quaternion.AngleAxis(shake * .5f, forward));
            }
            // 人软下去：腰和胸往前塌。头还在她手里，她的手往下放多少才塌多少（她拧断以后才慢慢松，ghost_hunt.py 的 wring）
            if (limp > 0f)
            {
                float slack = limp;
                if (herLeft != null && herRight != null)
                {
                    float lowered = hers.TransformPoint(HakoOnnaHunter.VictimHead).y - (herLeft.position.y + herRight.position.y) * .5f;
                    slack *= Mathf.Clamp01(lowered / SagDrop);
                }
                Turn(spine, Quaternion.AngleAxis(Sag * slack, right));
                Turn(chest, Quaternion.AngleAxis(Sag * .6f * slack, right));
            }
            // 脖子：绕脖子自己的轴拧过去，头歪向一边
            if (snap > 0f && neck != null && head != null)
            {
                var axis = (head.position - neck.position).normalized;
                Turn(neck, Quaternion.AngleAxis(side * WringNeck * snap, axis));
                Turn(head, Quaternion.AngleAxis(side * WringHead * snap, axis) * Quaternion.AngleAxis(-side * WringTilt * snap, forward));
            }
            Clutch(struggle, time);
        }

        // 两只手抓住她的手腕往外掰（同 ExplorerDragIn.Clutch）
        void Clutch(float pull, float time)
        {
            if (pull <= 0f || herLeft == null || herRight == null) return;
            bool crossed = Vector3.Dot(herLeft.position - herRight.position, root.right) > 0f;
            for (int s = 0; s < 2; s++)
            {
                bool left = s == 0;
                var hers = crossed == left ? herRight : herLeft;
                var hand = left ? model.LeftHand : model.RightHand;
                if (hand == null || hand.parent == null || hand.parent.parent == null) continue;
                var arm = hers.parent != null ? hers.parent.position - hers.position : Vector3.zero;
                var jitter = new Vector3(Mathf.PerlinNoise(time * ClutchRate, 11f + s * 7f) - .5f,
                    Mathf.PerlinNoise(time * ClutchRate + 31.7f, 16f + s * 7f) - .5f,
                    Mathf.PerlinNoise(time * ClutchRate + 63.1f, 21f + s * 7f) - .5f) * (2f * ClutchJitter);
                var grip = hers.position + (arm.sqrMagnitude > 1e-6f ? arm.normalized * WristUp : Vector3.zero) + jitter;
                var toGrip = grip - hand.parent.parent.position;
                if (toGrip.sqrMagnitude < 1e-6f) continue;
                var fingers = toGrip.normalized;
                var back = Vector3.ProjectOnPlane(Vector3.up, fingers);
                if (back.sqrMagnitude < 1e-6f) back = Vector3.ProjectOnPlane(-root.forward, fingers);
                model.PlaceHand(left, grip - fingers * GripShort, Quaternion.LookRotation(fingers, back),
                    Vector3.down + root.right * (left ? -.5f : .5f), pull);
                model.GripHand(left, .9f * pull, .8f * pull);
            }
        }

        /// <summary>跪直了两眼还差多少够不到 VictimEyes（米；0 = 够得到）。检查用。</summary>
        public float Sunk => sunk;

        /// <summary>被救下：根节点放回原处，姿势交还给动作。</summary>
        public void End()
        {
            if (root == null) return;
            root.localPosition = startLocalPosition;
            root.localRotation = startLocalRotation;
            root.localScale = startScale;
        }

        /// <summary>
        /// 处决完：照现在的姿势复制出一具尸体留在原地（布娃娃：按物理自己瘫下去，一直躺到对局结束），再把原来的模型放回原处。
        /// 原来的模型藏不藏由程序决定（NetworkPlayer.HideTaken）。
        /// </summary>
        public ExplorerCorpse Leave()
        {
            if (root == null) return null;
            // 这一帧动作系统可能已经把骨头摆回站姿了（Leave 在 LateUpdate 之前被调）：先摆回被抓着的样子再复制
            if (posed) Apply(lastSettle, lastWring, lastTime);
            var copy = Object.Instantiate(root.gameObject, root.position, root.rotation);
            copy.name = root.name + "_Corpse";
            copy.transform.localScale = root.lossyScale;
            var visual = copy.GetComponent<ExplorerVisual>();
            if (visual != null) visual.SetFirstPerson(false);   // 被抓的人自己的客户端上模型只投影子
            foreach (var b in copy.GetComponentsInChildren<Behaviour>(true)) b.enabled = false;
            foreach (var r in copy.GetComponentsInChildren<Renderer>(true))
                if (visual == null || r != visual.Arms) r.enabled = true;
            var corpse = copy.AddComponent<ExplorerCorpse>();
            // 复制品里的同一副骨架（顺序和 bones 一样）
            Transform sameHips = null;
            if (hips != null)
            {
                string path = "";
                for (var t = hips; t != null && t != root; t = t.parent) path = path.Length == 0 ? t.name : t.name + "/" + path;
                sameHips = copy.transform.Find(path);
            }
            var sameBones = sameHips != null ? sameHips.GetComponentsInChildren<Transform>(true) : new Transform[0];
            var animator = model.Animator;
            bool human = animator != null && animator.isHuman && sameBones.Length == bones.Length;
            Transform Same(HumanBodyBones bone)
            {
                int i = human ? System.Array.IndexOf(bones, animator.GetBoneTransform(bone)) : -1;
                return i >= 0 ? sameBones[i] : null;
            }
            // 往被抓时来的那一边、离她远一点的方向轻轻带一下
            var push = her != null ? her.transform.right * (side * .5f) + her.transform.forward * .35f : Vector3.zero;
            corpse.Begin(Same(HumanBodyBones.Hips), Same(HumanBodyBones.Spine), Same(HumanBodyBones.UpperChest) ?? Same(HumanBodyBones.Chest),
                Same(HumanBodyBones.Head),
                new[] { Same(HumanBodyBones.LeftUpperArm), Same(HumanBodyBones.LeftLowerArm), Same(HumanBodyBones.LeftHand),
                        Same(HumanBodyBones.RightUpperArm), Same(HumanBodyBones.RightLowerArm), Same(HumanBodyBones.RightHand) },
                new[] { Same(HumanBodyBones.LeftUpperLeg), Same(HumanBodyBones.LeftLowerLeg), Same(HumanBodyBones.LeftFoot),
                        Same(HumanBodyBones.RightUpperLeg), Same(HumanBodyBones.RightLowerLeg), Same(HumanBodyBones.RightFoot) }, push);
            End();
            return corpse;
        }
    }

    /// <summary>
    /// 处决后留在地上的尸体（ExplorerExecution.Leave 生成）：布娃娃（2026-12-02 用户：“不要直接播放奇怪的动画 我想要布娃娃的效果”）。
    /// 从被她松手那一刻的姿势开始，身体各段是刚体，用关节连着，自己按物理瘫到地上；拧断的脖子从拧断的角度开始晃。
    /// 一直躺到对局结束，不淡掉、不自己销毁（2026-12-03 用户定“处决的尸体留到对局结束”，返工 7.11：队友看到尸体才算发现遗体）。
    /// 对局结束回主菜单时整个场景重新加载（LocalSession.ReturnToMenu），尸体跟着清掉。
    /// 没有“被带走”（2026-12-02，用户）：人就留在被杀的地方。
    /// 只是画面：每个客户端各算各的，躺的样子不保证一样；不挡人（和所有 CharacterController 互相忽略），不挡准星（Ignore Raycast 层）。
    /// </summary>
    public sealed class ExplorerCorpse : MonoBehaviour
    {
        /// <summary>大约多久着地（倒地的音效按它对）。之后一直躺着。</summary>
        public const float FallSeconds = .75f;
        const float FreezeAfter = 3.5f;

        RagdollRig rig;
        float clock;
        bool frozen;

        /// <summary>
        /// 不经处决、直接倒下（2026-12-09 生命值归零：被她爪伤、以后的游魂和坏蘑菇）：照模型这一帧的姿势复制一具尸体留在原地，
        /// 按物理瘫下去，和处决的尸体一样躺到对局结束。原来的模型藏不藏由程序决定。push：开始时的速度（米每秒）。
        /// </summary>
        public static ExplorerCorpse FallFrom(ExplorerVisual model, Vector3 push)
        {
            if (model == null) return null;
            var root = model.transform;
            var copy = Object.Instantiate(root.gameObject, root.position, root.rotation);
            copy.name = root.name + "_Corpse";
            copy.transform.localScale = root.lossyScale;
            var visual = copy.GetComponent<ExplorerVisual>();
            if (visual != null) visual.SetFirstPerson(false);   // 倒下的人自己的客户端上模型只投影子
            foreach (var b in copy.GetComponentsInChildren<Behaviour>(true)) b.enabled = false;
            foreach (var r in copy.GetComponentsInChildren<Renderer>(true))
                if (visual == null || r != visual.Arms) r.enabled = true;
            var corpse = copy.AddComponent<ExplorerCorpse>();
            var animator = model.Animator;
            bool human = animator != null && animator.isHuman;
            // 原模型的骨头 → 复制品里同一路径的骨头
            Transform Same(HumanBodyBones bone)
            {
                var t = human ? animator.GetBoneTransform(bone) : null;
                if (t == null) return null;
                string path = t.name;
                for (var p = t.parent; p != null && p != root; p = p.parent) path = p.name + "/" + path;
                return copy.transform.Find(path);
            }
            corpse.Begin(Same(HumanBodyBones.Hips), Same(HumanBodyBones.Spine), Same(HumanBodyBones.UpperChest) ?? Same(HumanBodyBones.Chest),
                Same(HumanBodyBones.Head),
                new[] { Same(HumanBodyBones.LeftUpperArm), Same(HumanBodyBones.LeftLowerArm), Same(HumanBodyBones.LeftHand),
                        Same(HumanBodyBones.RightUpperArm), Same(HumanBodyBones.RightLowerArm), Same(HumanBodyBones.RightHand) },
                new[] { Same(HumanBodyBones.LeftUpperLeg), Same(HumanBodyBones.LeftLowerLeg), Same(HumanBodyBones.LeftFoot),
                        Same(HumanBodyBones.RightUpperLeg), Same(HumanBodyBones.RightLowerLeg), Same(HumanBodyBones.RightFoot) }, push);
            return corpse;
        }

        /// <summary>arms：左上臂、左前臂、左手、右上臂、右前臂、右手；legs：左大腿、左小腿、左脚、右大腿、右小腿、右脚（没有的给 null）。push：开始时的速度（米每秒）。</summary>
        internal void Begin(Transform hips, Transform spine, Transform chest, Transform head, Transform[] arms, Transform[] legs, Vector3 push)
        {
            rig = RagdollRig.Build(transform, hips, spine, chest, head, arms, legs, 1f, push);
        }

        void Update()
        {
            Advance(Time.deltaTime);
            if (frozen) enabled = false;   // 躺稳以后这个组件就没事做了，尸体留着
        }

        /// <summary>往前走这么多秒（Update 里自动调）。编辑器里出检查图时自己调：那时物理也由这里一步一步算。</summary>
        public void Advance(float seconds)
        {
            if (frozen) return;
            if (rig != null) rig.SimulateInEditor(seconds);
            clock += seconds;
            // 躺稳以后不再算（不淡掉、不销毁：留到对局结束）
            if (clock >= FreezeAfter)
            {
                frozen = true;
                rig?.Freeze();
            }
        }
    }
}
