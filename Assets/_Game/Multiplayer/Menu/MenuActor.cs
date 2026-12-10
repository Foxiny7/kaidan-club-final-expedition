using HakoOnna.Art;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // One of the five outside the gate in the main menu and the room (UI proposal 10.7; the user, 2026-11-30: not five
    // people standing alike in a huddle with a fighting-game idle; the plan was taken as recommended, "都按推荐"). Each has a pose of
    // their own from the menu-only controller (ExplorerMenuPoses), looks about with the humanoid look-at and now and then
    // does a small thing: Daisuke runs a flashlight over the gate, Yuka tells Kenta the story, Kenta shakes his head,
    // Miho kneels with a film camera and takes a picture of the gate every so often, Naoki leans on the car with his arms
    // folded. Picture only: nothing here is sent over the network. It sits on the explorer's model, next to the Animator,
    // which calls OnAnimatorIK here.
    [DefaultExecutionOrder(50)] // LateUpdate after ExplorerVisual's (-100), which lets go of last frame's grip first
    internal sealed class MenuActor : MonoBehaviour
    {
        internal enum Role { Torch, Photographer, Doubter, Talker, Leaner }

        // Animator.SetLookAtWeight: how far the look turns the body, the head and the eyes, and how far it may turn.
        private struct Gaze
        {
            public readonly float weight, body, head, eyes, clamp;

            public Gaze(float weight, float body, float head, float eyes, float clamp)
            {
                this.weight = weight;
                this.body = body;
                this.head = head;
                this.eyes = eyes;
                this.clamp = clamp;
            }
        }

        // 【建议】 Tuned on the menu shots.
        private static readonly Gaze AtCamera = new Gaze(1f, .35f, 1f, 1f, .5f);   // the room: the one on the card
        // Daisuke on the card: head and eyes only. His right arm stays on the gate with the flashlight, and a chest
        // turned to the camera behind him dragged that arm across his body (the user, 2026-12-04).
        private static readonly Gaze TorchAtCamera = new Gaze(1f, 0f, 1f, 1f, .5f);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal static bool ShotOldTorchGaze;   // the menu shots: the look before the fix, to compare
#endif
        private static readonly Gaze Glance = new Gaze(.9f, .25f, .9f, 1f, .5f);
        private static readonly Gaze TorchGaze = new Gaze(.75f, .3f, .8f, 1f, .5f);
        private static readonly Gaze TalkGaze = new Gaze(.6f, .1f, .6f, 1f, .5f);
        // Low on the head: the head shake is in the clip and would be undone.
        private static readonly Gaze DoubtGaze = new Gaze(.5f, .1f, .35f, 1f, .6f);
        // 【建议】 Kenta's clip hangs his head (the hood then hides his face): lifted this many degrees, except when he
        // looks at the camera in the room.
        private const float DoubterChinUp = 14f;
        private static readonly Gaze FiddleGaze = new Gaze(.8f, .1f, .8f, 1f, .5f);
        private static readonly Gaze PhotoGaze = new Gaze(1f, .35f, 1f, 1f, .4f);
        private static readonly Gaze LeanGaze = new Gaze(.6f, .1f, .7f, 1f, .5f);
        private const float LookEase = 4f, LookReach = 3f;

        // The flashlight, held like the one in the match (NetworkPlayer.Explorer) but in the right hand: the grip
        // there mirrored left to right. The lamp sits this far out from the shoulder toward the spot, and this far down.
        // (2026-12-01: the match's hold was redone, the barrel in the crease under the knuckles and the fingers wrapped
        // onto it; the same here.)
        private static readonly Quaternion TorchGrip = Quaternion.LookRotation(new Vector3(-.789f, -.433f, .436f), new Vector3(.5f, -.85f, .06f));
        private static readonly Vector3 TorchWrist = Vector3.forward * -.005f - TorchGrip * new Vector3(0f, -.0315f, .112f);
        private const float TorchReach = .5f, TorchDrop = .05f;
        // What he lights on the gate, from Gate_Main in world axes: the nameplate on the right post, where the leaves
        // meet, high and low on the right leaf, high on the left leaf (at head height there the main camera saw the
        // spot right behind Kenta's head).
        private static readonly Vector3[] GatePoints =
        {
            new Vector3(1.65f, 1.6f, -.25f), new Vector3(0f, 1.35f, -.05f), new Vector3(.8f, 2.25f, -.05f),
            new Vector3(.4f, 1f, -.05f), new Vector3(-.6f, 2.3f, -.05f),
        };

        // The kneel: ExplorerMenuPoses.KneelSpan played to and fro over this many seconds while she fiddles.
        private const float KneelPeriod = 7f;
        // 【建议】 The kneel (UAL1 Fixing_Kneeling, the match's KneelWork) bends her over the work on the ground, more at
        // some moments than others (45° at the deepest), and no kneel or crouch in either pack is upright. So her back is
        // set every frame to lean this far forward (degrees from upright, lower back to neck): over the camera in her
        // hands, and with it at her eye. The lower back takes SpineShare of the turn, the chest the rest. Her head is then
        // turned to what she looks at (AimHead): the humanoid look-at cannot lift it that far.
        private const float FiddleLean = 12f, PhotoLean = 4f, SpineShare = .55f;
        // How far below level her head may look (AimHead).
        private const float HeadDown = 42f;
        // 【建议】 The camera in her hands: this far in front of her shoulders and this far below them, its top tipped
        // this many degrees toward her so she sees it.
        private const float HeldAhead = .3f, HeldBelow = .28f, HeldTip = 15f;
        // 【建议】 Her picture is of what Daisuke lights on the gate, but never aimed steeper than this up or down: the spot
        // can be on the leaf right above her, and then the camera pointed at the sky and her hands went over her head.
        private const float PhotoPitchUp = 12f, PhotoPitchDown = 8f;
        // 【建议】 How far a wrist bends (back, forward, to the side) before the hand follows the forearm rather than the
        // camera, and how much of a hand's turn about the forearm the forearm takes (2026-12-01, the user on the r4
        // close-ups: "这哥们的手怎么跟骨折了一样"; the hands were set to the camera alone and the wrists bent and wrung;
        // the result approved the same day, "可以定").
        private const float WristBack = 65f, WristForward = 55f, WristSide = 25f, ForearmShare = .6f;
        // From the hand bone to the middle of the palm, in the grip's axes (+Z along the fingers, +Y the back of the hand).
        private static readonly Vector3 PalmOffset = new Vector3(0f, -.02f, .07f);
        // A picture: raised by .6 s, aimed for a second, the flash, held .3 s, lowered by 2.6 s. Every 10-14 s.
        private const float PhotoRaise = .6f, PhotoFlash = 1.6f, PhotoHold = 1.9f, PhotoEnd = 2.6f;

        // Naoki leans back on the car: his hips this far back and down (against the bumper's corner), his body tipped
        // back, his feet where they were.
        private const float LeanBack = .16f, LeanDrop = .05f, LeanTilt = 10f;

        private MenuStage stage;
        private ExplorerVisual visual;
        private Animator animator;
        private Role role;
        private Transform head, neck, spine, chest;
        private Vector3 lookDirection, lookPoint;
        private float weight, body, headWeight, eyes = 1f, clamp = .5f, chinUp;
        private float nextGlance, glanceEnd, nextNod;
        private float nodClock = -1f, nodAngle, nodTime = 1f;
        private int nodDips = 1;

        // Daisuke
        private Transform lamp;
        private Vector3 spotFrom, spotTo, spot;
        private int spotIndex;
        private float spotClock, spotMove = 1f, spotDwell;

        // Miho
        private FilmCameraVisual film;
        private int kneelHash;
        private float kneelClock, photoClock = -1f, nextPhoto;
        private bool flashed;
        private Vector3 eyepiece;
        private Quaternion leftRest = Quaternion.identity, rightRest = Quaternion.identity;

        internal bool Highlighted { get; set; }
        internal Vector3 Spot => spot;
        internal bool Flashing => film && film.Flashing;
        internal bool Photographing => photoClock >= 0f;

        // Puts the menu controller on the model and the actor next to it; null (and the model left alone) when either is missing.
        internal static MenuActor Add(ExplorerVisual visual, RuntimeAnimatorController controller, Role role, MenuStage stage)
        {
            var animator = visual ? visual.Animator : null;
            if (!animator || !controller) return null;
            animator.runtimeAnimatorController = controller;
            var actor = visual.gameObject.AddComponent<MenuActor>();
            actor.Begin(visual, animator, role, stage);
            return actor;
        }

        private void Begin(ExplorerVisual model, Animator modelAnimator, Role part, MenuStage owner)
        {
            visual = model;
            animator = modelAnimator;
            role = part;
            stage = owner;
            head = animator.GetBoneTransform(HumanBodyBones.Head);
            neck = animator.GetBoneTransform(HumanBodyBones.Neck);
            spine = animator.GetBoneTransform(HumanBodyBones.Spine);
            chest = animator.GetBoneTransform(HumanBodyBones.Chest);
            lookDirection = transform.forward;
            float now = Time.time;
            nextGlance = now + Random.Range(3f, 8f);
            nextNod = now + Random.Range(4f, 9f);
            switch (role)
            {
                case Role.Photographer:
                    // Her time in the kneel is set every frame (Update), so the animator itself stands still.
                    kneelHash = Animator.StringToHash(ExplorerMenuPoses.Kneel);
                    kneelClock = Random.value * KneelPeriod;
                    animator.speed = 0f;
                    animator.Play(kneelHash, 0, KneelTime());
                    film = FilmCameraVisual.Spawn(transform.parent);
                    if (film) eyepiece = film.transform.InverseTransformPoint(film.Eyepiece.position);
                    else Debug.LogWarning("[MenuActor] No film camera (Resources/" + FilmCameraVisual.ResourcePath + "): Miho's hands are empty.");
                    // The wrists as the model was made (the animator has not run yet): what "not turned" means (ShareTwist).
                    if (visual.LeftHand) leftRest = visual.LeftHand.localRotation;
                    if (visual.RightHand) rightRest = visual.RightHand.localRotation;
                    nextPhoto = now + Random.Range(4f, 7f);
                    break;
                case Role.Torch:
                    Play(ExplorerMenuPoses.Lantern);
                    var prefab = Resources.Load<GameObject>("Menu/Flashlight");
                    if (prefab) lamp = Instantiate(prefab, transform.parent, false).transform;
                    else Debug.LogWarning("[MenuActor] No flashlight (Resources/Menu/Flashlight): Daisuke's hand is empty.");
                    spotIndex = Random.Range(0, GatePoints.Length);
                    spotFrom = spotTo = spot = stage.Gate + GatePoints[spotIndex];
                    spotDwell = Random.Range(1f, 3f);
                    break;
                case Role.Talker: Play(ExplorerMenuPoses.Talk); break;
                case Role.Doubter: Play(ExplorerMenuPoses.No); break;
                case Role.Leaner: Play(ExplorerMenuPoses.FoldArms); break;
            }
        }

        // A loop from a point of its own, at a pace of its own, so no two breathe in step.
        private void Play(string state)
        {
            animator.Play(state, 0, Random.value);
            animator.speed = Random.Range(.9f, 1.1f);
        }

        // A nod: dips of the head (the neck takes a little of it), in degrees, over this many seconds.
        internal void Nod(float angle = 12f, int dips = 2, float seconds = .9f)
        {
            if (photoClock >= 0f) return;
            nodClock = 0f;
            nodAngle = angle;
            nodDips = Mathf.Max(1, dips);
            nodTime = Mathf.Max(.1f, seconds);
        }

        // Development: a picture now.
        internal void TakePhoto()
        {
            if (role != Role.Photographer || photoClock >= 0f) return;
            photoClock = 0f;
            flashed = false;
        }

        private void Update()
        {
            float dt = Time.deltaTime, now = Time.time;
            if (role == Role.Torch) MoveSpot(dt);
            if (role == Role.Photographer) Photograph(dt, now);
            if (role == Role.Leaner && now >= nextNod)
            {
                nextNod = now + Random.Range(7f, 12f);
                if (!Highlighted) Nod(8f, 1, .8f);
            }

            var target = LookTarget(now, out var gaze);
            var from = head ? head.position : transform.position + Vector3.up * 1.5f;
            var to = target - from;
            float k = 1f - Mathf.Exp(-dt * LookEase);
            if (to.sqrMagnitude > 1e-4f) lookDirection = Vector3.Slerp(lookDirection, to.normalized, k);
            lookPoint = from + lookDirection * LookReach;
            weight = Mathf.Lerp(weight, gaze.weight, k);
            body = Mathf.Lerp(body, gaze.body, k);
            headWeight = Mathf.Lerp(headWeight, gaze.head, k);
            eyes = Mathf.Lerp(eyes, gaze.eyes, k);
            clamp = Mathf.Lerp(clamp, gaze.clamp, k);
            chinUp = Mathf.Lerp(chinUp, role == Role.Doubter && !Highlighted ? DoubterChinUp : 0f, k);
        }

        private Vector3 LookTarget(float now, out Gaze gaze)
        {
            if (role == Role.Photographer && photoClock >= 0f)
            {
                gaze = PhotoGaze;
                return PhotoAim(head ? head.position : transform.position + Vector3.up);
            }
            if (Highlighted && stage.View)
            {
                gaze = role == Role.Torch ? TorchAtCamera : AtCamera;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (ShotOldTorchGaze) gaze = AtCamera;
#endif
                return stage.View.transform.position;
            }
            switch (role)
            {
                case Role.Torch:
                    if (Glancing(now, 10f, 15f, 1.8f))
                    {
                        gaze = Glance;
                        return stage.TalkPoint;
                    }
                    gaze = TorchGaze;
                    return spot;
                case Role.Talker:
                    if (Glancing(now, 9f, 14f, 1.6f))
                    {
                        gaze = Glance;
                        return stage.Gate + new Vector3(.3f, 4.5f, 6f); // up at the house beyond the gate
                    }
                    gaze = TalkGaze;
                    return stage.HeadPoint(MenuStage.KentaSeat);
                case Role.Doubter:
                    if (Glancing(now, 8f, 12f, 2f))
                    {
                        gaze = Glance;
                        return stage.Gate + new Vector3(-9f, 1.5f, -2.3f); // back along the dark road
                    }
                    gaze = DoubtGaze;
                    return stage.HeadPoint(MenuStage.YukaSeat);
                case Role.Photographer:
                    gaze = FiddleGaze;
                    return film ? film.transform.position : transform.position + transform.forward * .4f + Vector3.up * .6f;
                default:
                    if (Glancing(now, 11f, 16f, 1.5f))
                    {
                        gaze = Glance;
                        return stage.TorchSpot;
                    }
                    gaze = LeanGaze;
                    return stage.TalkPoint;
            }
        }

        // Every min-max seconds, a look elsewhere for this long.
        private bool Glancing(float now, float min, float max, float length)
        {
            if (now >= nextGlance)
            {
                glanceEnd = now + length;
                nextGlance = glanceEnd + Random.Range(min, max);
            }
            return now < glanceEnd;
        }

        private void OnAnimatorIK(int layerIndex)
        {
            animator.SetLookAtPosition(lookPoint);
            animator.SetLookAtWeight(weight, body, headWeight, eyes, clamp);
            if (role == Role.Leaner) Lean();
        }

        private void Lean()
        {
            var leftFoot = animator.GetIKPosition(AvatarIKGoal.LeftFoot);
            var leftTurn = animator.GetIKRotation(AvatarIKGoal.LeftFoot);
            var rightFoot = animator.GetIKPosition(AvatarIKGoal.RightFoot);
            var rightTurn = animator.GetIKRotation(AvatarIKGoal.RightFoot);
            animator.bodyPosition += -transform.forward * LeanBack + Vector3.down * LeanDrop;
            animator.bodyRotation = Quaternion.AngleAxis(-LeanTilt, transform.right) * animator.bodyRotation;
            Pin(AvatarIKGoal.LeftFoot, leftFoot, leftTurn);
            Pin(AvatarIKGoal.RightFoot, rightFoot, rightTurn);
        }

        private void Pin(AvatarIKGoal goal, Vector3 position, Quaternion rotation)
        {
            animator.SetIKPositionWeight(goal, 1f);
            animator.SetIKRotationWeight(goal, 1f);
            animator.SetIKPosition(goal, position);
            animator.SetIKRotation(goal, rotation);
        }

        private void LateUpdate()
        {
            if (role == Role.Photographer) KneelUp();
            if (chinUp > .01f) Tip(-chinUp);
            Nodding();
            if (role == Role.Torch) HoldTorch();
            else if (role == Role.Photographer) HoldCamera();
        }

        private void Nodding()
        {
            if (nodClock < 0f || !head) return;
            nodClock += Time.deltaTime;
            float k = nodClock / nodTime;
            if (k >= 1f)
            {
                nodClock = -1f;
                return;
            }
            float s = Mathf.Sin(k * Mathf.PI * nodDips);
            Tip(nodAngle * s * s);
        }

        // The head tipped forward (down) by this many degrees, or back for less than 0, about the way they look; the
        // neck takes a little of it.
        private void Tip(float angle)
        {
            if (!head) return;
            var flat = Vector3.ProjectOnPlane(lookDirection, Vector3.up);
            var right = Vector3.Cross(Vector3.up, flat.sqrMagnitude > 1e-4f ? flat.normalized : transform.forward);
            if (neck) neck.rotation = Quaternion.AngleAxis(angle * .3f, right) * neck.rotation;
            head.rotation = Quaternion.AngleAxis(angle * .7f, right) * head.rotation;
        }

        // ---- Daisuke: the flashlight over the gate ----

        private void MoveSpot(float dt)
        {
            spotClock += dt;
            if (spotClock >= spotMove + spotDwell)
            {
                int next = (spotIndex + Random.Range(1, GatePoints.Length)) % GatePoints.Length;
                spotIndex = next;
                spotFrom = spotTo;
                spotTo = stage.Gate + GatePoints[next];
                spotClock = 0f;
                spotMove = Random.Range(.7f, 1.2f);
                spotDwell = Random.Range(2.5f, 4.5f);
            }
            float t = Time.time, k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(spotClock / spotMove));
            // A hand never holds quite still.
            var shake = new Vector3(Mathf.PerlinNoise(t * .7f, 1.3f) - .5f, Mathf.PerlinNoise(4.1f, t * .6f) - .5f, 0f) * .08f;
            spot = Vector3.Lerp(spotFrom, spotTo, k) + shake;
        }

        private void HoldTorch()
        {
            if (!lamp || !visual.RightHand) return;
            var shoulder = visual.RightHand.parent.parent.position;
            var aim = spot - shoulder;
            if (aim.sqrMagnitude < 1e-4f) return;
            var at = shoulder + aim.normalized * TorchReach + Vector3.down * TorchDrop;
            var turn = Quaternion.LookRotation(spot - at, Vector3.up);
            lamp.SetPositionAndRotation(at, turn);
            visual.PlaceHand(false, at + turn * TorchWrist, turn * TorchGrip, turn * new Vector3(1f, -1f, -.5f));
            visual.WrapHand(false, at, turn * Vector3.forward, NetworkPlayer.LampRadius);
        }

        // ---- Miho: the camera ----

        // Her back set to FiddleLean (PhotoLean at the eye) whatever the clip's stoop is just then, then her head on what
        // she looks at. The lower back turns part of the way, the chest the rest, so the back stays a little curved.
        private void KneelUp()
        {
            if (spine && neck)
            {
                var up = Quaternion.AngleAxis(Mathf.Lerp(FiddleLean, PhotoLean, Raised()), transform.right) * Vector3.up;
                spine.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(neck.position - spine.position, up), SpineShare) *
                                 spine.rotation;
                var top = chest ? chest : spine;
                top.rotation = Quaternion.FromToRotation(neck.position - top.position, up) * top.rotation;
            }
            AimHead(lookPoint);
        }

        // Where her picture is aimed from `from`: what Daisuke lights, the aim no steeper than PhotoPitchUp / PhotoPitchDown.
        private Vector3 PhotoAim(Vector3 from)
        {
            var to = stage.TorchSpot - from;
            var flat = Vector3.ProjectOnPlane(to, Vector3.up);
            if (flat.sqrMagnitude < 1e-4f) flat = transform.forward;
            float pitch = Mathf.Clamp(Mathf.Atan2(to.y, flat.magnitude), -PhotoPitchDown * Mathf.Deg2Rad, PhotoPitchUp * Mathf.Deg2Rad);
            return from + (flat.normalized * Mathf.Cos(pitch) + Vector3.up * Mathf.Sin(pitch)) * Mathf.Max(to.magnitude, 1f);
        }

        // The head turned (upright) to look at a point; the neck takes a third of the turn.
        private void AimHead(Vector3 target)
        {
            if (!head || !visual.Eyes) return;
            var want = target - visual.Eyes.position;
            if (want.sqrMagnitude < 1e-4f) return;
            // No further down than HeadDown: the camera in her hands is 72 degrees below her eyes, and with the head
            // turned all that way on the neck and head bones alone her face was crushed into her collar (the user,
            // 2026-12-01: "低头的时候脸都缩成一团了"). The eyes are taken to do the rest.
            var level = Vector3.ProjectOnPlane(want, Vector3.up);
            if (level.sqrMagnitude > 1e-6f && -want.y > level.magnitude * Mathf.Tan(HeadDown * Mathf.Deg2Rad))
                want = level.normalized * Mathf.Cos(HeadDown * Mathf.Deg2Rad) + Vector3.down * Mathf.Sin(HeadDown * Mathf.Deg2Rad);
            else if (level.sqrMagnitude <= 1e-6f && want.y < 0f)
                want = transform.forward * Mathf.Cos(HeadDown * Mathf.Deg2Rad) + Vector3.down * Mathf.Sin(HeadDown * Mathf.Deg2Rad);
            var eyesInHead = Quaternion.Inverse(head.rotation) * visual.Eyes.rotation;
            var headWanted = Quaternion.LookRotation(want, Vector3.up) * Quaternion.Inverse(eyesInHead);
            if (neck) neck.rotation = Quaternion.Slerp(Quaternion.identity, headWanted * Quaternion.Inverse(head.rotation), .33f) * neck.rotation;
            head.rotation = headWanted;
        }

        private float KneelTime()
        {
            var span = ExplorerMenuPoses.KneelSpan;
            return (span.x + span.y) * .5f + (span.y - span.x) * .5f * Mathf.Sin(kneelClock * 2f * Mathf.PI / KneelPeriod);
        }

        private void Photograph(float dt, float now)
        {
            if (photoClock >= 0f)
            {
                photoClock += dt;
                if (!flashed && photoClock >= PhotoFlash)
                {
                    flashed = true;
                    if (film) film.Flash();
                }
                if (photoClock >= PhotoEnd)
                {
                    photoClock = -1f;
                    nextPhoto = now + Random.Range(10f, 14f);
                }
            }
            else if (now >= nextPhoto)
            {
                // Not while the player is looking at her on the card: then she looks back at them.
                if (Highlighted) nextPhoto = now + Random.Range(2f, 4f);
                else TakePhoto();
            }
            // She keeps still while she takes the picture.
            if (photoClock < 0f) kneelClock += dt;
            animator.Play(kneelHash, 0, KneelTime());
        }

        // How far the camera is up at her eye (0 in her hands, 1 at the eye).
        private float Raised()
        {
            if (photoClock < 0f) return 0f;
            if (photoClock < PhotoRaise) return Mathf.SmoothStep(0f, 1f, photoClock / PhotoRaise);
            if (photoClock < PhotoHold) return 1f;
            return 1f - Mathf.SmoothStep(0f, 1f, (photoClock - PhotoHold) / (PhotoEnd - PhotoHold));
        }

        private void HoldCamera()
        {
            if (!film || !visual.LeftHand || !visual.RightHand) return;
            var front = transform.forward;
            var side = transform.right;
            float t = Time.time;
            // In her hands in front of her chest, the top tipped toward her: she winds on and looks at the counter. It
            // turns a little in her hands.
            var shoulders = (visual.LeftHand.parent.parent.position + visual.RightHand.parent.parent.position) * .5f;
            var held = shoulders + front * HeldAhead + Vector3.down * HeldBelow +
                       new Vector3(Mathf.PerlinNoise(t * .5f, 7.1f) - .5f, Mathf.PerlinNoise(2.3f, t * .4f) - .5f, 0f) * .03f;
            var heldTurn = Quaternion.LookRotation(Quaternion.AngleAxis(-HeldTip, side) * front, Vector3.up) *
                           Quaternion.Euler(0f, (Mathf.PerlinNoise(t * .35f, 5.5f) - .5f) * 16f, (Mathf.PerlinNoise(8.8f, t * .3f) - .5f) * 12f);
            var position = held;
            var rotation = heldTurn;
            float raised = Raised();
            if (raised > 0f && visual.Eyes)
            {
                // At the eye: the right eye on the eyepiece, the lens on the picture.
                var eye = visual.Eyes.position + visual.Eyes.right * .032f;
                var aimTurn = Quaternion.LookRotation(PhotoAim(eye) - eye, Vector3.up);
                var atEye = eye - aimTurn * eyepiece - aimTurn * Vector3.forward * .012f;
                position = Vector3.Lerp(held, atEye, raised);
                rotation = Quaternion.Slerp(heldTurn, aimTurn, raised);
            }
            film.transform.SetPositionAndRotation(position, rotation);
            // The right hand on the right end of the body, the palm on the end, the fingers round the front. At her eye
            // the palm is low on the back corner of that end, the hand slanting up and forward with the fingers round the
            // front, the back of the hand toward her ear, and the elbow out to the side (with the elbow down, the arm came
            // up in front of her face; with the palm on the middle of the end, the hand rose above her eye and looked to
            // be on top of her head). The left on the left end in front of her chest, and at
            // her eye under the lens, palm up, the elbow tucked in, the way a camera is held for a picture (on the end, or
            // beside the lens, that hand covered her face). Each hand only as far as its wrist bends (HoldOn).
            Vector3 r = rotation * Vector3.right, f = rotation * Vector3.forward, u = rotation * Vector3.up;
            HoldOn(false, film.RightGrip.position - (u * .03f + f * .015f) * raised,
                Quaternion.Slerp(Quaternion.LookRotation(f, r), Quaternion.LookRotation((u * .6f + f * .6f + r * .3f).normalized, (r - f).normalized), raised),
                Vector3.Lerp(r * .7f + Vector3.down, r - f * .2f + Vector3.down * .5f, raised));
            var underLens = film.Lens.position - u * .035f - r * .01f - f * .03f;
            HoldOn(true, Vector3.Lerp(film.LeftGrip.position, underLens, raised),
                Quaternion.Slerp(Quaternion.LookRotation(f, -r), Quaternion.LookRotation((f + r * .3f).normalized, -u), raised),
                Vector3.Lerp(-r * .6f, -r * .1f, raised) + Vector3.down);
            visual.GripHand(false, .8f, .4f);
            visual.GripHand(true, Mathf.Lerp(.8f, .72f, raised), .45f);
        }

        // A hand on the camera: the middle of the palm on `palm`, the hand turned as `want` (+Z along the fingers, +Y the
        // back of the hand) as far as the wrist bends, beyond that after the forearm (WithinWrist; the arm is solved again
        // for the hand so turned). Then the forearm takes its share of the hand's turn about it (ShareTwist).
        private void HoldOn(bool left, Vector3 palm, Quaternion want, Vector3 elbowHint)
        {
            var hand = left ? visual.LeftHand : visual.RightHand;
            var frame = want;
            for (int i = 0; i < 3; i++)
            {
                visual.PlaceHand(left, palm - frame * PalmOffset, frame, elbowHint);
                frame = WithinWrist(want, hand.position - hand.parent.position);
            }
            visual.PlaceHand(left, palm - frame * PalmOffset, frame, elbowHint);
            ShareTwist(hand, left ? leftRest : rightRest);
        }

        // `want` turned toward the forearm (elbow to wrist) just enough that the wrist bends no more than WristBack back,
        // WristForward forward and WristSide to the side.
        private static Quaternion WithinWrist(Quaternion want, Vector3 forearm)
        {
            if (forearm.sqrMagnitude < 1e-8f) return want;
            forearm.Normalize();
            // The forearm in the hand's axes: straight on is +Z; bent back (toward the back of the hand), it comes from -Y.
            var d = Quaternion.Inverse(want) * forearm;
            float back = Mathf.Atan2(-d.y, d.z) * Mathf.Rad2Deg, aside = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            float backIn = Mathf.Clamp(back, -WristForward, WristBack), asideIn = Mathf.Clamp(aside, -WristSide, WristSide);
            if (Mathf.Abs(back - backIn) < .01f && Mathf.Abs(aside - asideIn) < .01f) return want;
            var allowed = new Vector3(Mathf.Tan(asideIn * Mathf.Deg2Rad), -Mathf.Tan(backIn * Mathf.Deg2Rad), 1f).normalized;
            return Quaternion.FromToRotation(want * allowed, forearm) * want;
        }

        // The forearm turned about itself by ForearmShare of the hand's turn about it (from the wrist as the model was
        // made), the hand left as it is: the turn shared along the forearm, not wrung at the wrist.
        private static void ShareTwist(Transform hand, Quaternion rest)
        {
            var lower = hand.parent;
            var axis = hand.localPosition;
            if (axis.sqrMagnitude < 1e-8f) return;
            axis.Normalize();
            var turn = hand.localRotation * Quaternion.Inverse(rest);
            float angle = Mathf.DeltaAngle(0f, 2f * Mathf.Atan2(Vector3.Dot(new Vector3(turn.x, turn.y, turn.z), axis), turn.w) * Mathf.Rad2Deg);
            var keep = hand.rotation;
            lower.localRotation *= Quaternion.AngleAxis(angle * ForearmShare, axis);
            hand.rotation = keep;
        }

        private void OnDestroy()
        {
            if (lamp) Destroy(lamp.gameObject);
            if (film) Destroy(film.gameObject);
        }
    }
}
