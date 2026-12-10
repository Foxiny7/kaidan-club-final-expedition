using System.Collections.Generic;
using HakoOnna.Art;
using HakoOnna.Localization;
using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace HakoOnna.Multiplayer
{
    // The gate intro (Docs/HakoOnna_UI_Proposal.md 4.1 and 10.8, after Left 4 Dead 2's openings). The room fades to
    // black; the explorers picked in the room walk from the car through the gate, which Daisuke pushes open, into the
    // forecourt, switching their flashlights on one after another, Kenta last; a gust, and the gate slams shut behind
    // them, and the car's lamps go out with it (the user, 2026-12-01); everyone turns round; Daisuke tries the ring and
    // it will not give, Naoki lights the gap; they turn to the house, the camcorder's date comes up in the corner, and
    // the camera flies into each player's own eyes, where their pawn appears and play begins (control is handed over
    // in the forecourt, the user, 2026-12-01). Her player watches the same, then her camera rises over the roof toward
    // her container (her client alone knows which) and she opens her eyes inside it. No lines (the user, 2026-12-01).
    //
    // Every screen plays it by itself from the server's times (LocalSession.Intro.cs): nothing here is sent and nothing
    // here decides anything. The picture is worked out from the time alone, so a late start or a skip only jumps ahead,
    // behind a moment of black. Places are from the front gate (Gate_Main) in world axes, +Z into the forecourt (north,
    // toward the house), as MenuStage has them; the explorers end on the spawn points of their seats.
    // 【建议】 Every place, time and light here, tuned on the intro shots (GameMenu.Intro.cs, -hakoIntroShot).
    internal sealed class GateIntro : MonoBehaviour
    {
        // ---- When (seconds from the start; IntroClock.Length = 20) ----
        private const float FadeOut = .45f, FadeIn = .45f, DipTime = .4f, LeaveFade = .5f;
        private const float BarsIn = .5f, BarsInEnd = 1.1f, BarsOut = 18.6f, BarsOutEnd = 19.6f;
        private const float StampIn = 17f, StampInEnd = 17.4f, StampOut = 19.4f, StampOutEnd = 20f;
        private const float SkipShown = 1.2f;
        private const float CarDoor = .9f, Creak = 1.2f;
        // Daisuke's push: his hand on the right leaf, then off it; the leaves swing open by themselves after it.
        private const float PushStart = 1f, PushGrip = 1.25f, PushLetGo = 1.6f, PushEnd = 1.85f;
        private const float RightOpen = 1.2f, RightOpened = 3.2f, LeftOpen = 1.35f, LeftOpened = 3.3f;
        private const float RightWide = 82f, LeftWide = 76f, Sway = 1.2f;
        // The gust, the slam and the bounce off the posts.
        private const float Gust = 10.2f, SlamStart = 10.6f, SlamHit = 10.95f, BounceEnd = 11.25f;
        private const float GustDrift = 9f, BounceRight = 3.5f, BounceLeft = 2.5f;
        // Everyone turns round to the gate, each a moment apart; the turn is a startled one.
        private const float TurnRound = 11.1f;
        private static readonly float[] RoundLag = { 0f, .08f, .16f, .04f, .12f };
        // The ring: he walks back to it, takes hold, pulls three times, lets go and goes back to his place.
        private const float ToRing = 11.75f, RingGrip = 13.85f, RingGripped = 14.15f, LetGo = 15.9f, LetGoEnd = 16.2f, Return = 16.2f;
        private static readonly float[] Rattles = { 14.3f, 14.85f, 15.4f };
        private const float RattleTime = .16f, RattleRight = 1.6f, RattleLeft = .8f;
        private const float BeamOnGap = 13.4f, BeamOffGap = 16f, BeamEase = .4f;
        // Then all turn to the house, one after another (their beams sweep onto it as the last shot begins).
        private const float TurnHome = 16.25f, TurnHomeLag = .1f;
        // The menu's look (lighter fog, the glow, more exposure, the moonlight fill) gives way to the match's.
        private const float LookShift = 9.5f, LookShifted = 18.6f;
        private const float FlyIn = 18.6f, HideNear = .8f;
        private const float GhostRise = 17.2f, GhostDark = 18.9f, GhostDarkEnd = 19.4f;
        // The hand-over: this long after the pawn appears at the latest; others' figures go when their pawns are there,
        // or this long after the end; without a pawn the intro gives up this long after the end.
        private const float HandOverWait = .6f, OthersWait = 2f, GiveUp = 10f;

        // ---- Where (from the gate, world axes: x east, y north into the forecourt) ----
        private struct Part
        {
            public readonly Vector2 start;
            public readonly float facing, setOff, pace, lane, lampOn;

            public Part(float x, float y, float facing, float setOff, float pace, float lane, float lampOn)
            {
                start = new Vector2(x, y);
                this.facing = facing;
                this.setOff = setOff;
                this.pace = pace;
                this.lane = lane;
                this.lampOn = lampOn;
            }
        }

        // In ExplorerVisual.Names order (= seats): where each waits by the car and which way they face, when they set off
        // and how fast, where across the gate they go through, and when their flashlight comes on.
        private static readonly Part[] Parts =
        {
            new Part(.05f, -.55f, 0f, 3f, 1.25f, .1f, 2.4f),          // Daisuke, at the gate: he opens it
            new Part(-1.35f, -1.75f, 25f, 3.6f, 1.25f, -.75f, 3.3f),  // Miho
            new Part(.75f, -3.15f, -30f, 3.9f, 1.1f, .6f, 4.6f),      // Kenta, last and slowest; his flashlight flickers
            new Part(-.45f, -2.95f, 20f, 3.4f, 1.25f, -.4f, 2.8f),    // Yuka
            new Part(2.45f, -2.9f, -60f, 3.3f, 1.25f, .9f, 3.7f),     // Naoki, from the car
        };
        private const int OpenerSeat = 0, BeamSeat = 4, FlickerSeat = 2;
        private const float FlickerOff = .12f, FlickerBack = .35f;
        // Where the lanes run straight, either side of the gate line.
        private const float LaneHalf = .6f;
        // The opener: a step in while he pushes, his place before the slam, where he stands at the ring.
        private static readonly Vector2 OpenerPushes = new Vector2(.1f, -.3f), OpenerWaits = new Vector2(.2f, 3f),
            OpenerAtRing = new Vector2(.42f, .62f);
        private const float StepInPace = .3f, RingPace = 1.25f, ReturnPace = 1.1f;
        // Points on the gate when it is shut: his palm on the right leaf's road side, the right leaf's inside ring,
        // where the leaves meet.
        private static readonly Vector3 PushPoint = new Vector3(.3f, 1.25f, -.065f), RingPoint = new Vector3(.22f, 1.25f, .09f),
            GapPoint = new Vector3(0f, 1.35f, .06f);
        // From the hand bone to the middle of the palm, in the hand's axes (+Z along the fingers, +Y the back of the hand).
        private static readonly Vector3 PalmOffset = new Vector3(0f, -.02f, .07f);
        // What they look at: the front of the house, then its upper floor.
        private static readonly Vector3 HouseFront = new Vector3(0f, 2.6f, 9.5f), Upstairs = new Vector3(0f, 4.4f, 10.5f);
        // Without spawn points in the scene: the forecourt spots (as HouseBlockoutGenerator.Spawns places them).
        private static readonly Vector2[] EndSpots =
            { new Vector2(.3f, 1.8f), new Vector2(-1.45f, 2.7f), new Vector2(1.75f, 2.6f), new Vector2(-.55f, 3.6f), new Vector2(.85f, 3.7f) };
        private static readonly float[] EndYaw = { 0f, 8f, -10f, 4f, -6f };

        // ---- The camera: shots one after another, each a slow move ----
        private struct Shot
        {
            public readonly float from, to, fov, drift;
            public readonly Vector3 at, atEnd, look, lookEnd;

            public Shot(float from, float to, Vector3 at, Vector3 atEnd, Vector3 look, Vector3 lookEnd, float fov, float drift)
            {
                this.from = from;
                this.to = to;
                this.at = at;
                this.atEnd = atEnd;
                this.look = look;
                this.lookEnd = lookEnd;
                this.fov = fov;
                this.drift = drift;
            }
        }

        private static readonly Shot[] Shots =
        {
            // From the room's framing (MenuStage) on the road: Daisuke opens the gate and they set off.
            new Shot(0f, 5.5f, new Vector3(5f, 1.6f, -7.5f), new Vector3(3.3f, 1.45f, -5.6f),
                new Vector3(.1f, 1.2f, -1.2f), new Vector3(0f, 1.3f, .6f), 40f, .5f),
            // Behind them through the gate into the forecourt, the house ahead.
            new Shot(5.5f, 10f, new Vector3(-.2f, 1.65f, -1.6f), new Vector3(-.1f, 1.7f, 1.2f),
                new Vector3(.1f, 1.5f, 4f), new Vector3(0f, 1.8f, 9f), 50f, .9f),
            // From the house side: the gate slams behind them; they turn round.
            new Shot(10f, 13f, new Vector3(-.7f, 1.45f, 7.6f), new Vector3(-.6f, 1.4f, 7.1f),
                new Vector3(.1f, 1.3f, 1.5f), new Vector3(.1f, 1.3f, 1f), 42f, .5f),
            // Close at the side: the ring, the beam on the gap.
            new Shot(13f, 16.6f, new Vector3(2.4f, 1.45f, 2.3f), new Vector3(2.15f, 1.42f, 2f),
                new Vector3(.1f, 1.15f, .5f), new Vector3(.15f, 1.2f, .6f), 38f, .4f),
            // Over their shoulders from just inside the gate, the house ahead in their beams. (Higher and narrower, the
            // nearest were cut off and the frame above them was black: the first intro shots, 2026-12-01.)
            new Shot(16.6f, FlyIn, new Vector3(.95f, 1.95f, .3f), new Vector3(.85f, 1.88f, .8f),
                new Vector3(-.2f, 1.7f, 8f), new Vector3(0f, 2.1f, 10f), 56f, .5f),
        };
        private const float SlamShake = 1.2f, SlamShakeTime = .5f;

        // ---- The menu's look, as MenuStage has it ----
        private const float MenuFog = .06f;
        private static readonly Vector3 FillFrom = new Vector3(-5f, 5.5f, -9f), FillAtRoad = new Vector3(.3f, .8f, -1.8f),
            FillAtYard = new Vector3(.3f, .8f, 2.6f);
        private static readonly Color FillColour = new Color(.55f, .65f, 1f);
        private const float FillIntensity = 40f, FillRange = 22f, FillAngle = 60f;
        private const float GlowThreshold = .8f, GlowIntensity = 1.6f, GlowScatter = .7f, MenuExposure = .7f, LookPriority = 50f;
        private const float CameraDepth = 100f;

        private LocalSession session;
        private GameMenu menu;
        private MenuStage stage;
        private Vector3 gate;
        private Transform leftLeaf, rightLeaf;
        private Vector3 leftClosed, rightClosed, leftHinge, rightHinge, pushLocal, ringLocal;
        private Quaternion leftRest, rightRest;
        private Camera view;
        private AudioListener ear;
        private Light fill;
        private VolumeProfile lookProfile;
        private Volume lookVolume;
        private CarVisual car;
        private float matchFog;
        private readonly IntroActor[] actors = new IntroActor[ExplorerVisual.Names.Length];
        private readonly ulong?[] owners = new ulong?[ExplorerVisual.Names.Length];
        private readonly List<IntroWalk>[] walks = new List<IntroWalk>[ExplorerVisual.Names.Length];
        private readonly Vector3[] starts = new Vector3[ExplorerVisual.Names.Length], ends = new Vector3[ExplorerVisual.Names.Length];
        private readonly float[] homeYaw = new float[ExplorerVisual.Names.Length], yaws = new float[ExplorerVisual.Names.Length],
            grounds = new float[ExplorerVisual.Names.Length];
        private readonly bool[] lit = new bool[ExplorerVisual.Names.Length];
        private int ownSeat = -1, opener = -1, beamer = -1, hiderBox = -1;
        private bool isGhost, built, leaving, dipping, snap, fresh, carLit, menuWasOpen;
        private double shown;
        private float black, lastT, pawnSince = -1f, endSince = -1f, leftAt, nextPawnCheck;
        private readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();

        // The time on screen, and whether the intro still has the picture (the shots wait on these).
        internal float Shown => (float)shown;
        internal bool Playing => !leaving;

        internal static GateIntro Create(LocalSession session, GameMenu menu, MenuStage stage)
        {
            var gateObject = GameObject.Find("Gate_Main");
            if (!gateObject || session.Room == null || session.Intro == null)
            {
                Debug.LogWarning("[GateIntro] No Gate_Main or no room: the match starts without the intro.");
                return null;
            }
            var intro = new GameObject("GateIntro").AddComponent<GateIntro>();
            intro.Begin(session, menu, stage, gateObject.transform);
            return intro;
        }

        private void Begin(LocalSession owner, GameMenu screen, MenuStage lobbyStage, Transform gateTransform)
        {
            session = owner;
            menu = screen;
            stage = lobbyStage;
            gate = gateTransform.position;
            leftLeaf = gateTransform.Find("GateDoor_L");
            rightLeaf = gateTransform.Find("GateDoor_R");
            if (leftLeaf) Hinge(leftLeaf, -1f, out leftClosed, out leftRest, out leftHinge);
            if (rightLeaf)
            {
                Hinge(rightLeaf, 1f, out rightClosed, out rightRest, out rightHinge);
                pushLocal = rightLeaf.InverseTransformPoint(gate + PushPoint);
                ringLocal = rightLeaf.InverseTransformPoint(gate + RingPoint);
            }

            foreach (var member in session.Room.Members)
            {
                if (member.IsGhost)
                {
                    if (member.Id == session.LocalId) isGhost = true;
                    continue;
                }
                if (!member.Seated || member.Seat < 0 || member.Seat >= owners.Length) continue;
                owners[member.Seat] = member.Id;
                if (member.Id == session.LocalId) ownSeat = member.Seat;
            }
            opener = owners[OpenerSeat].HasValue ? OpenerSeat : FirstSeated(-1);
            beamer = owners[BeamSeat].HasValue && BeamSeat != opener ? BeamSeat : FirstSeated(opener);

            var spawnRoot = GameObject.Find("House_Blockout/Gameplay/ExplorerSpawnPoints");
            for (int seat = 0; seat < ends.Length; seat++)
            {
                var spawn = spawnRoot && seat < spawnRoot.transform.childCount ? spawnRoot.transform.GetChild(seat) : null;
                ends[seat] = spawn ? spawn.position : At(EndSpots[seat]);
                homeYaw[seat] = spawn ? spawn.eulerAngles.y : EndYaw[seat];
            }
        }

        private int FirstSeated(int besides)
        {
            for (int seat = 0; seat < owners.Length; seat++)
                if (owners[seat].HasValue && seat != besides) return seat;
            return -1;
        }

        private Vector3 At(Vector2 fromGate) => gate + new Vector3(fromGate.x, 0f, fromGate.y);

        // ---- Every frame ----

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (!session || session.Leaving || !menu)
            {
                Destroy(gameObject);
                return;
            }
            if (leaving)
            {
                Leave();
                return;
            }
            var state = session.Intro;
            if (state == null)
            {
                Destroy(gameObject);
                return;
            }
            double target = IntroClock.Length - (state.End - session.ServerNow);
            if (!built)
            {
                // The room fades to black first; then the stage outside the gate becomes the intro's.
                black = Mathf.MoveTowards(black, 1f, dt / FadeOut);
                shown = target;
                if (black >= 1f) Swap();
                menu.ShowIntro(black, 0f, 0f, "");
                return;
            }

            // A skip (the server moved the end up) or a screen that fell behind: through black to where it should be.
            // The first frame after the swap places everything where it is at once too.
            snap = fresh;
            fresh = false;
            if (dipping)
            {
                shown += dt;
                black = Mathf.MoveTowards(black, 1f, dt / DipTime);
                if (black >= 1f)
                {
                    shown = target;
                    dipping = false;
                    snap = true;
                }
            }
            else if (target - shown > .6)
            {
                dipping = true;
                shown += dt;
            }
            else shown = System.Math.Max(shown, target);
            float t = Mathf.Clamp((float)shown, 0f, (float)IntroClock.Length);

            Drive(t, dt);
            PlaceCamera(t);
            Cues(t);
            ReadKeys();
            lastT = t;

            if (!dipping)
            {
                float dark = isGhost ? Ramp(t, GhostDark, GhostDarkEnd) : 0f;
                black = dark > black ? Mathf.Max(black, dark) : Mathf.MoveTowards(black, dark, dt / FadeIn);
            }
            float bars = Ramp(t, BarsIn, BarsInEnd) * (1f - Ramp(t, BarsOut, BarsOutEnd));
            float stamp = isGhost ? 0f : Ramp(t, StampIn, StampInEnd) * (1f - Ramp(t, StampOut, StampOutEnd));
            menu.ShowIntro(black, bars, stamp, session.Watcher ? "" : SkipLine(t, state));   // a watch seat has no say
            HandOver(t, dt);
        }

        // ---- The swap at black ----

        private void Swap()
        {
            built = true;
            matchFog = RenderSettings.fogDensity;
            if (stage) stage.EndForIntro(out matchFog);
            stage = null;
            car = CarVisual.Find();
            if (car) car.SetLights(true);
            carLit = true;
            hiderBox = session.Intro.HiderBox;

            var cameraObject = new GameObject("IntroCamera", typeof(Camera));
            cameraObject.transform.SetParent(transform, false);
            view = cameraObject.GetComponent<Camera>();
            var template = PlayerCamera();
            if (template) view.CopyFrom(template);
            view.depth = CameraDepth;   // over the pawn's camera until the hand-over
            view.allowHDR = false;
            view.GetUniversalAdditionalCameraData().renderPostProcessing = true;
            ear = cameraObject.AddComponent<AudioListener>();
            if (session.Foley != null) cameraObject.AddComponent<HouseAmbience>().Begin(session.Foley);

            fill = new GameObject("IntroFill").AddComponent<Light>();
            fill.transform.SetParent(transform, false);
            fill.type = LightType.Spot;
            fill.color = FillColour;
            fill.range = FillRange;
            fill.spotAngle = FillAngle;
            fill.innerSpotAngle = FillAngle * .55f;
            fill.shadows = LightShadows.None;
            lookProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            var bloom = lookProfile.Add<Bloom>();
            bloom.threshold.Override(GlowThreshold);
            bloom.intensity.Override(GlowIntensity);
            bloom.scatter.Override(GlowScatter);
            lookProfile.Add<ColorAdjustments>().postExposure.Override(MenuExposure);
            lookVolume = gameObject.AddComponent<Volume>();
            lookVolume.isGlobal = true;
            lookVolume.priority = LookPriority;
            lookVolume.sharedProfile = lookProfile;

            for (int seat = 0; seat < actors.Length; seat++)
            {
                if (!owners[seat].HasValue) continue;
                actors[seat] = IntroActor.Spawn(seat, transform, session.Foley);
                walks[seat] = Walks(seat);
                yaws[seat] = seat == opener ? Parts[OpenerSeat].facing : Parts[seat].facing;
                grounds[seat] = Ground(starts[seat]);
            }
            fresh = true;
            if (!GameMenu.Open)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        private static Camera PlayerCamera()
        {
            var manager = NetworkManager.Singleton;
            var prefab = manager ? manager.NetworkConfig.PlayerPrefab : null;
            return prefab ? prefab.GetComponentInChildren<Camera>(true) : null;
        }

        // The opener goes first, steps in while he pushes, waits deep in the forecourt, goes back to the ring after the
        // slam and then to his place. The others go through their lane to their place.
        private List<IntroWalk> Walks(int seat)
        {
            var list = new List<IntroWalk>();
            if (seat == opener)
            {
                var part = Parts[OpenerSeat];
                starts[seat] = At(part.start);
                list.Add(new IntroWalk(PushStart, StepInPace, starts[seat], At(OpenerPushes)));
                list.Add(new IntroWalk(part.setOff, part.pace, At(OpenerPushes), At(new Vector2(part.lane, LaneHalf)), At(OpenerWaits)));
                list.Add(new IntroWalk(ToRing, RingPace, At(OpenerWaits), At(OpenerAtRing)));
                list.Add(new IntroWalk(Return, ReturnPace, At(OpenerAtRing), Flat(ends[seat])));
                return list;
            }
            var own = Parts[seat];
            starts[seat] = At(own.start);
            list.Add(new IntroWalk(own.setOff, own.pace, starts[seat], At(new Vector2(own.lane, -LaneHalf)),
                At(new Vector2(own.lane, LaneHalf)), Flat(ends[seat])));
            return list;
        }

        private Vector3 Flat(Vector3 point) => new Vector3(point.x, gate.y, point.z);

        // ---- The explorers ----

        private void Drive(float t, float dt)
        {
            for (int seat = 0; seat < actors.Length; seat++)
            {
                var actor = actors[seat];
                if (!actor) continue;
                var at = Where(seat, t, out bool moving, out var heading);
                float ground = Ground(at);
                grounds[seat] = snap ? ground : Mathf.MoveTowards(grounds[seat], ground, dt * 1.2f);
                at.y = grounds[seat];
                float face = Facing(seat, t, at, moving, heading);
                float round = TurnRound + RoundLag[seat];
                float rate = t >= round && t < round + .6f ? 420f : 220f;
                yaws[seat] = snap ? face : Mathf.MoveTowardsAngle(yaws[seat], face, rate * dt);
                actor.Place(at, yaws[seat], snap, dt);
                actor.LookAt = LookTarget(seat, t, at, moving, heading);
                bool on = LampLit(seat, t);
                if (on && !lit[seat] && !snap && t - lastT < .3f) Play("TorchClick", actor.LampPosition, .35f, 8f);
                lit[seat] = on;
                actor.LampOn = on;
                Aim(seat, t, actor);
                if (seat == opener) Hands(actor, t);
                if (seat == ownSeat && view)
                    actor.Hidden = t >= FlyIn && Vector3.Distance(view.transform.position, actor.EyePosition) < HideNear;
            }
            Leaves(t);
            bool carOn = t < SlamHit;
            if (car && carOn != carLit)
            {
                car.SetLights(carOn);
                carLit = carOn;
            }
            float shift = Ramp(t, LookShift, LookShifted);
            RenderSettings.fogDensity = Mathf.Lerp(MenuFog, matchFog, shift);
            if (lookVolume) lookVolume.weight = 1f - shift;
            if (fill)
            {
                var aim = gate + Vector3.Lerp(FillAtRoad, FillAtYard, Ramp(t, 3f, 8f));
                fill.transform.position = gate + FillFrom;
                fill.transform.rotation = Quaternion.LookRotation(aim - fill.transform.position);
                fill.intensity = FillIntensity * (1f - shift);
                fill.enabled = fill.intensity > .01f;
            }
        }

        private Vector3 Where(int seat, float t, out bool moving, out Vector3 heading)
        {
            var position = starts[seat];
            moving = false;
            heading = Vector3.zero;
            foreach (var walk in walks[seat])
            {
                if (t < walk.From) break;
                position = walk.At(t, out heading, out moving);
            }
            return position;
        }

        private float Facing(int seat, float t, Vector3 at, bool moving, Vector3 heading)
        {
            if (moving && heading.sqrMagnitude > 1e-4f) return Yaw(heading);
            var first = walks[seat][0];
            float initial = seat == opener ? Parts[OpenerSeat].facing : Parts[seat].facing;
            if (t < first.From) return t < first.From - .5f || seat == opener ? initial : Yaw(first.Leaving);
            var toGate = Yaw(gate - at);
            float round = TurnRound + RoundLag[seat], home = TurnHome + seat * TurnHomeLag;
            if (seat == opener)
            {
                if (t >= Return) return homeYaw[seat];
                if (t >= round) return toGate;
                if (t < Parts[OpenerSeat].setOff) return initial;
                return 0f;
            }
            if (t >= home) return homeYaw[seat];
            if (t >= round) return toGate;
            return homeYaw[seat];
        }

        private Vector3 LookTarget(int seat, float t, Vector3 at, bool moving, Vector3 heading)
        {
            var wander = new Vector3((Mathf.PerlinNoise(seat * 3.1f, t * .23f) - .5f) * 1.2f,
                (Mathf.PerlinNoise(t * .19f, seat * 5.3f) - .5f) * .5f, 0f);
            var across = new Vector3((at.x - gate.x) * .3f, 0f, 0f);
            float round = TurnRound + RoundLag[seat], home = TurnHome + seat * TurnHomeLag;
            if (seat == opener)
            {
                if (t >= PushStart - .4f && t < PushEnd && rightLeaf) return rightLeaf.TransformPoint(pushLocal);
                if (t >= RingGrip - .6f && t < LetGoEnd && rightLeaf) return rightLeaf.TransformPoint(ringLocal);
            }
            if (seat == beamer && t >= BeamOnGap && t < BeamOffGap) return gate + GapPoint;
            if (t >= home) return gate + Upstairs + across + wander;
            if (t >= round)
            {
                if (t >= RingGrip - .6f && t < LetGoEnd && rightLeaf) return rightLeaf.TransformPoint(ringLocal) + wander * .3f;
                return gate + GapPoint + wander * .5f;
            }
            if (moving && heading.sqrMagnitude > 1e-4f) return at + heading * 4f + Vector3.up * 1.35f + wander;
            if (t < walks[seat][0].From) return gate + new Vector3(0f, 1.6f, 0f) + wander;
            return gate + HouseFront + across + wander;
        }

        private bool LampLit(int seat, float t)
        {
            float on = Parts[seat].lampOn;
            if (seat == FlickerSeat) return t >= on && !(t >= on + FlickerOff && t < on + FlickerBack);
            return t >= on;
        }

        // The beam: Naoki's on the gap while Daisuke pulls, Daisuke's on the ring he pulls.
        private void Aim(int seat, float t, IntroActor actor)
        {
            actor.AimWeight = 0f;
            if (seat == beamer)
            {
                actor.AimAt = gate + GapPoint;
                actor.AimWeight = Ramp(t, BeamOnGap, BeamOnGap + BeamEase) * (1f - Ramp(t, BeamOffGap - BeamEase, BeamOffGap));
            }
            else if (seat == opener && rightLeaf)
            {
                actor.AimAt = rightLeaf.TransformPoint(ringLocal);
                actor.AimWeight = Ramp(t, RingGrip - .6f, RingGrip) * (1f - Ramp(t, LetGo, LetGoEnd));
            }
        }

        // The opener's right hand: flat on the leaf while he pushes, then round the ring.
        private void Hands(IntroActor actor, float t)
        {
            actor.RightWeight = 0f;
            if (!rightLeaf) return;
            float push = Ramp(t, PushStart, PushGrip) * (1f - Ramp(t, PushLetGo, PushEnd));
            float ring = Ramp(t, RingGrip, RingGripped) * (1f - Ramp(t, LetGo, LetGoEnd));
            var side = actor.transform.right;
            if (push > 0f)
            {
                // Fingers up, palm on the wood, the back of the hand toward him.
                var turn = Quaternion.LookRotation(rightLeaf.up, -rightLeaf.forward);
                actor.RightTurn = turn;
                actor.RightWrist = rightLeaf.TransformPoint(pushLocal) - turn * PalmOffset;
                actor.RightElbow = side - Vector3.up * .8f;
                actor.RightWeight = push;
                actor.RightCurl = 0f;
            }
            else if (ring > 0f)
            {
                // Over the ring from above, the fingers through it toward the leaf.
                var leaf = -rightLeaf.forward;
                var turn = Quaternion.LookRotation(leaf * .94f + Vector3.down * .35f, Vector3.up * .94f - leaf * .35f);
                actor.RightTurn = turn;
                actor.RightWrist = rightLeaf.TransformPoint(ringLocal) - turn * PalmOffset;
                actor.RightElbow = side - Vector3.up;
                actor.RightWeight = ring;
                actor.RightCurl = 1f;
            }
        }

        private float Ground(Vector3 at)
        {
            float best = gate.y;
            bool found = false;
            var hits = Physics.RaycastAll(new Vector3(at.x, gate.y + 1.2f, at.z), Vector3.down, 2.5f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            foreach (var hit in hits)
            {
                // Ground and stepping stones, not the top of something they would walk round.
                if (hit.point.y > gate.y + .35f || found && hit.point.y <= best) continue;
                best = hit.point.y;
                found = true;
            }
            return best;
        }

        // ---- The gate ----

        private static void Hinge(Transform leaf, float side, out Vector3 closed, out Quaternion rest, out Vector3 hinge)
        {
            closed = leaf.localPosition;
            rest = leaf.localRotation;
            // The leaves are scaled boxes (HouseBlockoutGenerator.BuildGameplayMarkers) that swing in to the forecourt
            // about their outer edge on the inside face.
            var size = leaf.localScale;
            hinge = closed + new Vector3(side * size.x * .5f, 0f, size.z * .5f);
        }

        private void Leaves(float t)
        {
            float rattle = 0f;
            foreach (float at in Rattles)
                if (t >= at && t < at + RattleTime) rattle += Mathf.Sin(Mathf.PI * (t - at) / RattleTime);
            float sway = (Mathf.PerlinNoise(t * .6f, 1.7f) - .5f) * 2f * Sway * Ramp(t, RightOpened, RightOpened + 1f);
            float right = Swing(t, RightOpen, RightOpened, RightWide, sway, BounceRight) + RattleRight * rattle;
            float left = Swing(t, LeftOpen, LeftOpened, LeftWide, -sway * .7f, BounceLeft) + RattleLeft * rattle;
            if (rightLeaf) Turn(rightLeaf, rightClosed, rightRest, rightHinge, right);
            if (leftLeaf) Turn(leftLeaf, leftClosed, leftRest, leftHinge, -left);
        }

        // How far a leaf stands open (degrees, inward): pushed open and swinging wide, a little sway in the wind, a gust
        // starting it back, the slam, a bounce off the post.
        private static float Swing(float t, float open, float opened, float wide, float sway, float bounce)
        {
            if (t < open) return 0f;
            if (t < SlamStart)
            {
                float angle = wide * Mathf.SmoothStep(0f, 1f, (t - open) / (opened - open)) + sway;
                return angle - GustDrift * Ramp(t, Gust, SlamStart);
            }
            if (t < SlamHit)
            {
                float u = (t - SlamStart) / (SlamHit - SlamStart);
                return (wide - GustDrift) * (1f - u * u);
            }
            if (t < BounceEnd) return bounce * Mathf.Sin(Mathf.PI * (t - SlamHit) / (BounceEnd - SlamHit));
            return 0f;
        }

        private static void Turn(Transform leaf, Vector3 closed, Quaternion rest, Vector3 hinge, float degrees)
        {
            var turn = Quaternion.Euler(0f, degrees, 0f);
            leaf.localPosition = hinge + turn * (closed - hinge);
            leaf.localRotation = turn * rest;
        }

        private void ShutGate()
        {
            if (leftLeaf) Turn(leftLeaf, leftClosed, leftRest, leftHinge, 0f);
            if (rightLeaf) Turn(rightLeaf, rightClosed, rightRest, rightHinge, 0f);
        }

        // ---- The camera ----

        private void PlaceCamera(float t)
        {
            if (!view) return;
            Vector3 position;
            Quaternion rotation;
            float fov;
            if (isGhost && t >= GhostRise) GhostView(t, out position, out rotation, out fov);
            else if (t >= FlyIn && ownSeat >= 0) FlyInto(t, out position, out rotation, out fov);
            else ShotAt(t, true, out position, out rotation, out fov);
            view.transform.SetPositionAndRotation(position, rotation);
            view.fieldOfView = fov;
        }

        private void ShotAt(float t, bool drift, out Vector3 position, out Quaternion rotation, out float fov)
        {
            int index = 0;
            while (index < Shots.Length - 1 && t >= Shots[index].to) index++;
            var shot = Shots[index];
            float u = Mathf.Clamp01((t - shot.from) / (shot.to - shot.from));
            u = .7f * u + .3f * Mathf.SmoothStep(0f, 1f, u);
            position = gate + Vector3.Lerp(shot.at, shot.atEnd, u);
            var look = gate + Vector3.Lerp(shot.look, shot.lookEnd, u);
            rotation = Quaternion.LookRotation(look - position);
            fov = shot.fov;
            if (!drift) return;
            // A hand-held camera: a slow drift of under a degree, and a jolt when the gate slams.
            float wobble = shot.drift;
            var turn = new Vector3((Mathf.PerlinNoise(t * .31f, 3.7f) - .5f) * wobble, (Mathf.PerlinNoise(9.2f, t * .27f) - .5f) * wobble * 1.4f, 0f);
            if (t >= SlamHit && t < SlamHit + SlamShakeTime)
            {
                float k = 1f - (t - SlamHit) / SlamShakeTime;
                k *= k * SlamShake;
                turn += new Vector3((Mathf.PerlinNoise(t * 40f, .5f) - .5f) * 2f * k, (Mathf.PerlinNoise(.9f, t * 37f) - .5f) * 2f * k, 0f);
            }
            rotation *= Quaternion.Euler(turn);
        }

        // From the last shot into this player's own eyes: where their pawn's camera will be, looking where it will look.
        private void FlyInto(float t, out Vector3 position, out Quaternion rotation, out float fov)
        {
            ShotAt(FlyIn, false, out var from, out var turn, out float wide);
            var eye = ends[ownSeat] + Vector3.up * (.05f + session.Config.EyeHeight);
            var look = Quaternion.Euler(0f, homeYaw[ownSeat], 0f);
            float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - FlyIn) / ((float)IntroClock.Length - FlyIn)));
            position = Vector3.Lerp(from, eye, u);
            rotation = Quaternion.Slerp(turn, look, u);
            fov = Mathf.Lerp(wide, GameSettings.FieldOfView, u);
        }

        // Hers: up from behind the group, over the forecourt and the roof toward her container, into black.
        private void GhostView(float t, out Vector3 position, out Quaternion rotation, out float fov)
        {
            ShotAt(GhostRise, false, out var from, out var turn, out float wide);
            var box = hiderBox >= 0 && session.Containers != null && hiderBox < session.Containers.Length
                ? session.Containers[hiderBox].transform.position : gate + new Vector3(0f, 4f, 14f);
            var high = gate + new Vector3(0f, 8.5f, 5f);
            var over = new Vector3(box.x, Mathf.Max(box.y + 7f, gate.y + 11f), box.z - 4f);
            float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - GhostRise) / (GhostDarkEnd - GhostRise)));
            position = Vector3.Lerp(Vector3.Lerp(from, high, u), Vector3.Lerp(high, over, u), u);
            rotation = Quaternion.Slerp(turn, Quaternion.LookRotation(box - position), u);
            fov = Mathf.Lerp(wide, 50f, u);
        }

        // ---- Sound (Resources/Intro; a missing clip is left out) ----

        private void Cues(float t)
        {
            if (snap) return;
            Cue(t, CarDoor, "CarDoor", car ? car.transform.position + Vector3.up : gate + new Vector3(3.5f, 1f, -2.2f), .7f, 40f);
            Cue(t, Creak, "GateCreak", gate + new Vector3(0f, 1.5f, 0f), .8f, 30f);
            Cue(t, Gust, "GateGust", gate + new Vector3(0f, 2f, 2f), .8f, 40f);
            Cue(t, SlamHit - .05f, "GateSlam", gate + new Vector3(0f, 1.5f, 0f), 1f, 50f);
            foreach (float at in Rattles)
                Cue(t, at, "GateRattle", gate + RingPoint, .8f, 30f);
        }

        private void Cue(float t, float at, string clip, Vector3 where, float volume, float reach)
        {
            if (lastT < at && t >= at && t - at < .3f) Play(clip, where, volume, reach);
        }

        private void Play(string name, Vector3 where, float volume, float reach)
        {
            if (!clips.TryGetValue(name, out var clip)) clips[name] = clip = Resources.Load<AudioClip>("Intro/" + name);
            if (!clip) return;
            var emitter = new GameObject("IntroSound_" + name);
            emitter.transform.SetParent(transform, false);
            emitter.transform.position = where;
            var source = emitter.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = .85f;
            source.dopplerLevel = 0f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = 2f;
            source.maxDistance = reach;
            source.volume = volume;
            source.clip = clip;
            source.Play();
            Destroy(emitter, clip.length + .1f);
        }

        // ---- Keys: Esc for the pause menu (there are no pawns yet to open it), Space to ask to skip ----

        private void ReadKeys()
        {
            // The key that closed the pause menu (Space on 继续) is the menu's, not a vote.
            bool menuOpen = GameMenu.Open, closedNow = menuWasOpen;
            menuWasOpen = menuOpen;
            var keyboard = Keyboard.current;
            if (keyboard == null) return;
            if (keyboard.escapeKey.wasPressedThisFrame && !GameMenu.TakesEscape) GameMenu.Pause();
            else if (!menuOpen && !closedNow && keyboard.spaceKey.wasPressedThisFrame) session.AskSkipIntro();
        }

        private static string SkipLine(float t, LocalSession.IntroState state)
        {
            if (t < SkipShown || t >= FlyIn || state.Skipped) return "";
            return state.Asked ? GameText.Get("intro.waiting", state.Votes, state.Needed) : GameText.Get("intro.skip");
        }

        // ---- The hand-over ----

        private void HandOver(float t, float dt)
        {
            // A watcher has no pawn: their spectator camera takes over instead (LocalSession.Again.cs).
            bool pawn = LocalPawn() || SpectatorView.Current;
            if (pawn)
            {
                if (ear) ear.enabled = false;   // the pawn's camera hears from now on
                if (pawnSince < 0f) pawnSince = Time.unscaledTime;
            }
            if (t >= (float)IntroClock.Length && endSince < 0f) endSince = Time.unscaledTime;
            bool giveUp = endSince >= 0f && Time.unscaledTime - endSince > GiveUp;
            if (isGhost)
            {
                // Her screen is black when her pawn opens her eyes in the container.
                if (pawn) black = Mathf.MoveTowards(black, 1f, dt / DipTime);
                if (pawn && black >= 1f || giveUp) Finish();
                return;
            }
            if (pawn && (t >= (float)IntroClock.Length - .02f || Time.unscaledTime - pawnSince > HandOverWait) || giveUp) Finish();
        }

        private static NetworkObject LocalPawn()
        {
            var manager = NetworkManager.Singleton;
            return manager != null && manager.IsListening && manager.LocalClient != null ? manager.LocalClient.PlayerObject : null;
        }

        // The pawn's camera takes over; the others' figures stay until their own pawns are there.
        private void Finish()
        {
            leaving = true;
            leftAt = Time.unscaledTime;
            if (view) Destroy(view.gameObject);
            view = null;
            if (ownSeat >= 0 && actors[ownSeat]) Destroy(actors[ownSeat].gameObject);
            if (ownSeat >= 0) actors[ownSeat] = null;
            ShutGate();
            if (car) car.SetLights(false);
            carLit = false;
            RenderSettings.fogDensity = matchFog;
            if (lookVolume) Destroy(lookVolume);
            if (fill) Destroy(fill.gameObject);
        }

        private void Leave()
        {
            float since = Time.unscaledTime - leftAt;
            bool waiting = false;
            if (Time.unscaledTime >= nextPawnCheck)
            {
                nextPawnCheck = Time.unscaledTime + .1f;
                var pawns = FindObjectsByType<NetworkPlayer>(FindObjectsSortMode.None);
                for (int seat = 0; seat < actors.Length; seat++)
                {
                    if (!actors[seat]) continue;
                    bool there = since > OthersWait;
                    foreach (var pawn in pawns)
                        if (pawn.IsSpawned && pawn.MatchId == owners[seat]) there = true;
                    if (there)
                    {
                        Destroy(actors[seat].gameObject);
                        actors[seat] = null;
                    }
                }
            }
            for (int seat = 0; seat < actors.Length; seat++)
                if (actors[seat])
                {
                    // Still standing as they were, breathing.
                    actors[seat].Place(actors[seat].transform.position, actors[seat].transform.eulerAngles.y, false, Time.unscaledDeltaTime);
                    waiting = true;
                }
            black = Mathf.MoveTowards(black, 0f, Time.unscaledDeltaTime / LeaveFade);
            if (menu) menu.ShowIntro(black, 0f, 0f, "");
            if (!waiting && black <= 0f) Destroy(gameObject);
        }

        private void OnDestroy()
        {
            if (stage) stage.End();
            if (built && !leaving)
            {
                ShutGate();
                if (car) car.SetLights(false);
                RenderSettings.fogDensity = matchFog;
            }
            if (lookProfile) Destroy(lookProfile);
            if (menu) menu.EndIntro(this);
        }

        private static float Ramp(float t, float from, float to) =>
            Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - from) / Mathf.Max(1e-4f, to - from)));

        private static float Yaw(Vector3 direction) => Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
    }
}
