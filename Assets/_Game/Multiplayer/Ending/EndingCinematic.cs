using System.Collections.Generic;
using System.Linq;
using HakoOnna.Art;
using HakoOnna.Localization;
using HakoOnna.Rules;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;

namespace HakoOnna.Multiplayer
{
    // The picture a match ends on (LocalSession.Ending.cs), one for each way it can end, then the results page
    // (ResultsScreen). Every screen plays it by itself from what the server said: how it ended, what became of whom,
    // which container she was in. Picture and sound only. The explorers in it are stand-ins built like the gate
    // intro's (IntroActor); the pawns still in the house are hidden for as long as it runs.
    //   Escape: seen from the road, those who got out run through the open gate to where they stood by the car, turn
    //           round, and the gate slams shut behind them.
    //   Seal:   her container with the two talismans on it shakes harder and harder, then is still.
    //   Burn:   the incinerator in the back yard burns, the living stand round it, and the camera follows the smoke up.
    //   Kill:   where she was beaten down she falls on her face among the living and fades away (EndingCinematic.Kill.cs).
    //   Taken:  the shut gate from the road; nobody comes out.
    // 【建议】 Every place, time and light here.
    internal sealed partial class EndingCinematic : MonoBehaviour
    {
        private const float FadeOut = .6f, FadeIn = .7f, EndFade = 1f, SkipAfter = .8f;
        private const int CameraDepth = 60;
        // What the results page leaves of the last frame.
        private const float ResultsDark = .86f;
        private const float RunPace = 4.2f;
        // Outdoors the match's fog (exp2 .17) swallows everything a few metres off, and the night has no light of its
        // own: the endings in the open thin the fog to the menu's and light the scene from high on one side, as the
        // gate intro does (GateIntro.MenuFog, its fill).
        private const float OpenFog = .06f;
        private static readonly Color MoonColour = new Color(.55f, .65f, 1f);

        // Where each explorer waited by the car in the gate intro (GateIntro.Parts), a step further from the gate:
        // from the gate, x east, y toward the house.
        private static readonly Vector2[] RoadSpots =
        {
            new Vector2(.05f, -1.9f), new Vector2(-1.35f, -2.6f), new Vector2(.75f, -3.6f),
            new Vector2(-.45f, -3.4f), new Vector2(2.45f, -3.3f),
        };

        private LocalSession session;
        private LocalSession.EndingInfo info;
        private Camera view;
        private Light fill;
        private float clock, black, length = 9f;
        private float matchFog = -1f;
        private Light moon;
        private bool built, done;
        private readonly List<IntroActor> actors = new List<IntroActor>();
        private readonly List<IntroWalk> walks = new List<IntroWalk>();
        private readonly List<Vector3> looks = new List<Vector3>();
        private readonly HashSet<string> cued = new HashSet<string>();

        // The shot's own things.
        private Vector3 gate, east, north, focus, stand, side;
        private ContainerVisual box;
        private IncineratorVisual fire;
        private int rattles;

        internal static EndingCinematic Play(LocalSession session, LocalSession.EndingInfo info)
        {
            if (Application.isBatchMode) return null;
            var cinematic = new GameObject("EndingCinematic").AddComponent<EndingCinematic>();
            cinematic.session = session;
            cinematic.info = info;
            return cinematic;
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (!session || session.Leaving)
            {
                Destroy(gameObject);
                return;
            }
            if (!built)
            {
                // The match's own view goes to black first; the swap happens behind it.
                black = Mathf.MoveTowards(black, 1f, dt / FadeOut);
                if (black < 1f) return;
                Build();
                return;
            }
            if (done)
            {
                black = Mathf.MoveTowards(black, ResultsDark, dt / EndFade);
                PlaceActors(dt);
                return;
            }
            clock += dt;
            var keyboard = Keyboard.current;
            if (clock > SkipAfter && keyboard != null && keyboard.spaceKey.wasPressedThisFrame) clock = Mathf.Max(clock, length - .05f);
            Drive(clock, dt);
            PlaceActors(dt);
            float target = clock > length - EndFade ? 1f : 0f;
            black = Mathf.MoveTowards(black, target, dt / (target > 0f ? EndFade : FadeIn));
            if (clock >= length) Finish();
        }

        // ---- Setting up, at black ----

        private void Build()
        {
            built = true;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            var template = Camera.main;
            foreach (var other in Camera.allCameras) other.enabled = false;
            foreach (var ear in FindObjectsByType<AudioListener>(FindObjectsSortMode.None)) ear.enabled = false;
            // The pawns stand wherever the end found them, their owners' first-person arms beside them: out of the picture.
            foreach (var pawn in FindObjectsByType<NetworkPlayer>(FindObjectsSortMode.None))
            {
                Hide(pawn.gameObject);
                if (pawn.Visual) Hide(pawn.Visual.gameObject);
                if (pawn.BodyShadow) Hide(pawn.BodyShadow.gameObject);
            }

            var cameraObject = new GameObject("EndingCamera", typeof(Camera));
            cameraObject.transform.SetParent(transform, false);
            view = cameraObject.GetComponent<Camera>();
            if (template) view.CopyFrom(template);
            view.enabled = true;
            view.depth = CameraDepth;
            view.fieldOfView = 46f;
            view.nearClipPlane = .08f;
            view.rect = new Rect(0, 0, 1, 1);
            view.targetTexture = null;
            view.GetUniversalAdditionalCameraData().renderPostProcessing = true;
            cameraObject.AddComponent<AudioListener>();
            if (session.Foley != null) cameraObject.AddComponent<HouseAmbience>().Begin(session.Foley);

            fill = new GameObject("EndingFill").AddComponent<Light>();
            fill.transform.SetParent(transform, false);
            fill.type = LightType.Point;
            fill.color = new Color(.62f, .72f, 1f);
            fill.shadows = LightShadows.None;
            fill.range = 16f;
            fill.intensity = 3f;

            var gateObject = session.Gate ? session.Gate.transform : null;
            gate = gateObject ? gateObject.position : Vector3.zero;
            east = gateObject ? gateObject.right : Vector3.right;
            north = gateObject ? gateObject.forward : Vector3.forward;

            switch (info.Ending)
            {
                case Ending.Escape: BuildEscape(); break;
                case Ending.Seal: BuildBox(); break;
                case Ending.Kill: BuildKill(); break;
                case Ending.Burn: BuildBurn(); break;
                default: BuildTaken(); break;
            }
            Drive(0f, 0f);
            PlaceActors(0f, true);
        }

        private static void Hide(GameObject root)
        {
            foreach (var part in root.GetComponentsInChildren<Renderer>(true)) part.enabled = false;
            foreach (var lamp in root.GetComponentsInChildren<Light>(true)) lamp.enabled = false;
        }

        private Vector3 FromGate(float x, float y, float up = 0f) => gate + east * x + north * y + Vector3.up * up;

        private IEnumerable<int> Seats(Fate fate) =>
            info.Rows.Where(row => row.Fate == fate && row.Seat >= 0 && row.Seat < ExplorerVisual.Names.Length).Select(row => row.Seat).Distinct();

        private IntroActor Add(int seat, IntroWalk walk, Vector3 lookAt, bool lamp)
        {
            var actor = IntroActor.Spawn(seat, transform, session.Foley);
            actor.LampOn = lamp;
            actors.Add(actor);
            walks.Add(walk);
            looks.Add(lookAt);
            return actor;
        }

        // The endings in the open: thinner fog, and a cool light from high up on `from` onto `at`.
        private void OpenAir(Vector3 from, Vector3 at, float intensity)
        {
            matchFog = RenderSettings.fogDensity;
            RenderSettings.fogDensity = Mathf.Min(matchFog, OpenFog);
            moon = new GameObject("EndingMoon").AddComponent<Light>();
            moon.transform.SetParent(transform, false);
            moon.type = LightType.Spot;
            moon.color = MoonColour;
            moon.range = 26f;
            moon.spotAngle = 70f;
            moon.innerSpotAngle = 40f;
            moon.shadows = LightShadows.None;
            moon.intensity = intensity;
            moon.transform.SetPositionAndRotation(from, Quaternion.LookRotation(at - from));
        }

        // ---- Escape ----

        private void BuildEscape()
        {
            length = 10f;
            OpenAir(FromGate(-5f, -9f, 5.5f), FromGate(.3f, -1.8f, .8f), 40f);
            int index = 0;
            foreach (int seat in Seats(Fate.Escaped))
            {
                var spot = RoadSpots[seat];
                float lane = Mathf.Clamp(spot.x * .45f, -.75f, .75f);
                var walk = new IntroWalk(.9f + index * .28f, RunPace,
                    FromGate(lane, 6.5f + index * .5f), FromGate(lane, .9f), FromGate(lane, -.9f), FromGate(spot.x, spot.y));
                Add(seat, walk, FromGate(0f, 0f, 1.3f), true);
                index++;
            }
            focus = FromGate(0f, -.6f, 1.25f);
        }

        // ---- Seal: her container ----

        private void BuildBox()
        {
            length = 9.5f;
            // Without a ghost in the match (the development keys): any container without a padlock.
            int id = info.Box >= 0 && info.Box < session.Containers.Length ? info.Box
                : Mathf.Max(0, System.Array.FindIndex(session.Containers, container => !container.IsLocked));
            box = session.Containers[id];
            var marker = box.transform.parent.Find("InteractPoint");
            var front = marker ? marker.forward : box.transform.forward;
            stand = marker ? marker.position : box.transform.position + front;
            side = Vector3.Cross(Vector3.up, front).normalized;
            var hold = box.GetComponentInChildren<Collider>();
            focus = hold ? hold.bounds.center : box.transform.position + Vector3.up * .6f;
            north = front;   // out of the container, for the camera
            int index = 0;
            foreach (int seat in Seats(Fate.Alive).Take(3))
            {
                // Back from it and to the sides, so that the camera behind them sees the container between them.
                float across = index == 0 ? -.75f : index == 1 ? .8f : .05f;
                var at = stand + front * (index == 2 ? 2.5f : 1.7f) + side * across;
                Add(seat, new IntroWalk(0f, 1f, at, at), focus, true).AimWeight = 1f;
                index++;
            }
            box.SetOpenImmediate(false);
            OfudaSeal.Stick(box, 0);
        }

        // ---- Burn ----

        private void BuildBurn()
        {
            length = 10.5f;
            fire = FindFirstObjectByType<IncineratorVisual>(FindObjectsInactive.Include);
            if (!fire)
            {
                BuildTaken();
                return;
            }
            fire.gameObject.SetActive(true);
            fire.SetRemains(true);
            fire.SetWood(true);
            fire.SetGasoline(true);
            if (!fire.IsBurning) fire.Ignite();   // the route may have lit it already
            focus = fire.transform.position + Vector3.up * .8f;
            OpenAir(focus + new Vector3(-6f, 7f, -5f), focus, 14f);
            var point = fire.InteractPoint ? fire.InteractPoint.position - fire.transform.position : Vector3.forward;
            point.y = 0f;
            north = point.sqrMagnitude > .01f ? point.normalized : Vector3.forward;
            side = Vector3.Cross(Vector3.up, north).normalized;
            var living = Seats(Fate.Alive).ToList();
            for (int i = 0; i < living.Count; i++)
            {
                float angle = living.Count == 1 ? 0f : Mathf.Lerp(-58f, 58f, i / (living.Count - 1f));
                var at = fire.transform.position + Quaternion.AngleAxis(angle, Vector3.up) * north * 2.1f;
                Add(living[i], new IntroWalk(0f, 1f, at, at), focus, false);
            }
        }

        // ---- Taken (and the fallback) ----

        private void BuildTaken()
        {
            length = 6.5f;
            fire = null;
            focus = FromGate(0f, 0f, 1.5f);
            if (!moon) OpenAir(FromGate(-5f, -9f, 5.5f), FromGate(.3f, -1.8f, .8f), 32f);
        }

        // ---- Every frame ----

        private void Drive(float t, float dt)
        {
            switch (info.Ending)
            {
                case Ending.Escape: DriveEscape(t); break;
                case Ending.Seal: DriveSeal(t); break;
                case Ending.Kill: DriveKill(t); break;
                case Ending.Burn when fire: DriveBurn(t); break;
                default: DriveTaken(t); break;
            }
            if (fill && view) fill.transform.position = Vector3.Lerp(view.transform.position, focus, .6f) + Vector3.up * 2.2f;
        }

        private void DriveEscape(float t)
        {
            const float slam = 6.4f, slamHit = 6.75f;
            float open = t < slam ? 1f : t < slamHit ? 1f - Mathf.Pow((t - slam) / (slamHit - slam), 2f) : 0f;
            if (session.Gate) session.Gate.Show(open);
            Cue(t, slamHit - .05f, "GateSlam", FromGate(0f, 0f, 1.5f), 1f);
            // From the road, east of the gate; it closes in a little on the shut gate at the end.
            float push = Ramp(t, slamHit + .4f, length);
            var eye = Vector3.Lerp(FromGate(4.6f, -7.2f, 1.45f), FromGate(3.2f, -5.6f, 1.5f), push) + east * (.25f * Mathf.Sin(t * .35f));
            Look(eye, Vector3.Lerp(focus, FromGate(0f, 0f, 1.6f), push), Mathf.Lerp(46f, 38f, push));
            for (int i = 0; i < actors.Count; i++)
                looks[i] = t < walks[i].Until ? walks[i].End + Vector3.up * 1.3f : FromGate(0f, 0f, 1.4f);
        }

        private void DriveSeal(float t)
        {
            // The second talisman goes on, she rages, and then nothing moves.
            if (t >= 1.1f && cued.Add("second")) OfudaSeal.Stick(box, 1);
            const float rage = 1.6f, still = 6.4f;
            if (t >= rage && t < still)
            {
                // Faster and faster: every .55 s at first, every .16 s at the end.
                float every = Mathf.Lerp(.55f, .16f, Ramp(t, rage, still - .8f));
                int due = Mathf.FloorToInt((t - rage) / Mathf.Max(.05f, every));
                if (due > rattles)
                {
                    rattles = due;
                    box.RattleLock();
                }
            }
            float shake = t >= rage && t < still ? .012f * Ramp(t, rage, still - 1f) : 0f;
            BoxCamera(t, 3.7f, 3.2f, shake);
        }

        // In front of the container and a little to one side, closing in.
        private void BoxCamera(float t, float from, float to, float shake)
        {
            float distance = Mathf.Lerp(from, to, Ramp(t, 0f, length));
            var eye = stand + north * distance + side * .3f + Vector3.up * 1.5f;
            if (shake > 0f) eye += new Vector3(Mathf.PerlinNoise(t * 23f, 0f) - .5f, Mathf.PerlinNoise(0f, t * 23f) - .5f, 0f) * shake * 2f;
            Look(eye, focus, 44f);
        }

        private void DriveBurn(float t)
        {
            // Low beside the living, then up with the smoke.
            float rise = Ramp(t, 5.2f, length - .4f);
            var eye = focus + north * Mathf.Lerp(4.4f, 5.4f, rise) + side * 2.3f + Vector3.up * Mathf.Lerp(.5f, 1.6f, rise);
            Look(eye, focus + Vector3.up * Mathf.Lerp(.1f, 5.5f, rise), Mathf.Lerp(44f, 50f, rise));
        }

        private void DriveTaken(float t)
        {
            if (session.Gate) session.Gate.Show(0f);
            float back = Ramp(t, 0f, length);
            Look(Vector3.Lerp(FromGate(1.2f, -4.2f, 1.5f), FromGate(2.2f, -8.5f, 1.7f), back), focus, 44f);
        }

        private void Look(Vector3 eye, Vector3 at, float fov)
        {
            if (!view) return;
            view.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(at - eye, Vector3.up));
            view.fieldOfView = fov;
        }

        private void PlaceActors(float dt, bool snap = false)
        {
            for (int i = 0; i < actors.Count; i++)
            {
                var actor = actors[i];
                if (!actor) continue;
                var at = walks[i].At(clock, out var heading, out bool moving);
                float facing = actor.transform.eulerAngles.y;
                var toward = moving && heading.sqrMagnitude > 0f ? heading : Vector3.ProjectOnPlane(looks[i] - at, Vector3.up);
                if (toward.sqrMagnitude > 1e-4f)
                {
                    float want = Mathf.Atan2(toward.x, toward.z) * Mathf.Rad2Deg;
                    facing = snap ? want : Mathf.MoveTowardsAngle(facing, want, 420f * dt);
                }
                actor.LookAt = looks[i];
                actor.AimAt = looks[i];
                actor.Place(at, facing, snap, dt);
            }
        }

        private void Cue(float t, float at, string clip, Vector3 where, float volume)
        {
            if (t < at || !cued.Add(clip)) return;
            var sound = Resources.Load<AudioClip>("Intro/" + clip);
            if (sound) AudioSource.PlayClipAtPoint(sound, where, volume);
        }

        private void Finish()
        {
            done = true;
            black = 1f;
            ResultsScreen.Show(session, info);
        }

        private void OnGUI()
        {
            GUI.depth = -900;
            if (black > 0f)
            {
                GUI.color = new Color(0f, 0f, 0f, black);
                GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
                GUI.color = Color.white;
            }
            if (!built || done) return;
            UiText.Begin();
            // The intro's black bars, and the way past.
            float bar = Screen.height * .085f;
            HudSkin.Bar(new Rect(0, 0, Screen.width, bar), Color.black);
            HudSkin.Bar(new Rect(0, Screen.height - bar, Screen.width, bar), Color.black);
            if (clock > SkipAfter)
                HudSkin.Keys(new Rect(0, Screen.height - bar, Screen.width - HudSkin.Px(40), bar), GameText.Get("result.skip"), 18f,
                    HudSkin.Faded(HudSkin.Paper, .62f), TextAnchor.MiddleRight);
        }

        private void OnDestroy()
        {
            if (matchFog >= 0f) RenderSettings.fogDensity = matchFog;
        }

        private static float Ramp(float t, float from, float to) =>
            Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - from) / Mathf.Max(1e-4f, to - from)));
    }
}
