using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace HakoOnna.Multiplayer
{
    // The studio logo, the first thing the game shows (Assets/_Game/Scenes/StudioLogo.unity, build scene 0, made by
    // Hako/Studio Logo/Create scene, StudioLogoSetup). The full cut the first time the game starts, the quick one every
    // time after (PlayerPrefs); a key, a mouse button or a pad button after the first 0.3 s goes straight to the fade.
    // Meanwhile the menu's scene (LocalMultiplayer, NGO and all) loads in the background without waking up; if it is
    // not ready when the logo ends, the logo holds its last frame until it is, then fades, and the scene comes in as if
    // it had been the first. The motion itself is StudioLogoTimeline's.
    //
    // Servers, batch runs and every test launch (any -hako… argument) go straight on to LocalMultiplayer without it, so
    // the dedicated rooms, the smoke checks and the shot runs start as they always have.
    //
    // The seven layers are full 1920×1080 canvases drawn in their final places (Assets/_Art/UI/Logo/Layers), one
    // canvas pixel to a world unit, each sprite's pivot where it turns (layers.json, set by the importer). The camera
    // fits the canvas the way a Canvas Scaler would (Scale With Screen Size, 1920×1080, match 0.5) and clears to the
    // background, so any shape of screen is filled. The eyes are drawn in the background colour over the head.
    public sealed partial class StudioLogo : MonoBehaviour
    {
        public const string SessionScene = "Assets/_Game/Scenes/LocalMultiplayer.unity";
        public const string SeenKey = "HakoOnna.StudioLogo.Seen";
        public static readonly Vector2 Canvas = new Vector2(1920f, 1080f);
        // #0B0B0C. The eyes are this colour in the art, so the screen has to be exactly it.
        public static readonly Color Background = new Color32(0x0B, 0x0B, 0x0C, 0xFF);
        private const float LongestFrame = 100f;
        private const float Depth = 10f;

        [SerializeField] private Camera view;
        [SerializeField] private Sprite head, earLeft, earRight, eyeLeft, eyeRight, titleName, titleStudio;

        [Header("Sounds (optional; times from the full cut's start)")]
        [SerializeField, Tooltip("0 ms: the head unfolds (paper).")] private AudioClip unfoldSound;
        [SerializeField, Tooltip("500 ms: the left ear clicks home.")] private AudioClip earLeftSound;
        [SerializeField, Tooltip("600 ms: the right ear clicks home.")] private AudioClip earRightSound;
        [SerializeField, Tooltip("1050 ms: the eyes open (the main note).")] private AudioClip eyesSound;
        [SerializeField, Range(0f, 1f)] private float soundVolume = 1f;

        private Transform root;
        private SpriteRenderer headLayer, earLeftLayer, earRightLayer, eyeLeftLayer, eyeRightLayer, nameLayer, studioLayer;
        private SpriteRenderer veil;
        private Vector3 earLeftHome, earRightHome, nameHome;
        private StudioLogoClock clock;
        private AsyncOperation loading;
        private AudioSource sound;
        private bool started, letIn;
        private float lastCue = -1f;

        private void Awake()
        {
            if (Bypass())
            {
                SceneManager.LoadScene(SessionScene);
                enabled = false;
                return;
            }
            // The player's window, frame rate and volume, before the first frame (LocalSession does the same again).
            GameSettings.ApplyAll();
            BeginCheck();
            bool quick = PlayerPrefs.GetInt(SeenKey, 0) != 0;
            PlayerPrefs.SetInt(SeenKey, 1);
            PlayerPrefs.Save();
            clock = new StudioLogoClock(quick);
            Build();
            Fit();
            Show(0f, quick, 0f);
            sound = GetComponent<AudioSource>();
            Trace("start " + (quick ? "quick" : "full"));
        }

        private void Update()
        {
            if (clock == null) return;
            // The clock starts on the first frame shown; a long stall moves it on by one ordinary frame's worth at most.
            float delta = started ? Mathf.Min(Time.unscaledDeltaTime * 1000f, LongestFrame) : 0f;
            started = true;
            if (loading == null)
            {
                // From the first frame on, not in Awake: a load begun while the first scene is still coming in is
                // finished with it, held activation or not. Low priority while the logo moves, so the loading's
                // main-thread slices stay small; high once it only waits.
                Application.backgroundLoadingPriority = ThreadPriority.Low;
                loading = SceneManager.LoadSceneAsync(SessionScene, LoadSceneMode.Single);
                loading.allowSceneActivation = false;
            }
            bool loaded = loading != null && loading.progress >= .9f && CheckLoaded(clock.Elapsed + delta);
            bool pressed = AnyPress() || CheckPress(clock.Elapsed + delta);
            bool wasSkipped = clock.Skipped, wasFading = clock.Fading, wasHolding = clock.Holding;
            clock.Step(delta, pressed, loaded);
            if (clock.Skipped && !wasSkipped) Trace("skip");
            if (clock.Holding && !wasHolding)
            {
                Application.backgroundLoadingPriority = ThreadPriority.High;
                Trace("hold (loading " + (loading != null ? loading.progress.ToString("0.00") : "-") + ")");
            }
            if (clock.Fading && !wasFading) Trace("fade from " + clock.FadeBegan.Value.ToString("0"));
            Cues(clock.AnimTime);
            Fit();
            Show(clock.AnimTime, clock.Quick, clock.FadeOut);
            TraceFrame(loaded);
            if (clock.Done && !letIn)
            {
                letIn = true;
                Application.backgroundLoadingPriority = ThreadPriority.Normal;
                Trace("activate");
                LetIn();
                loading.allowSceneActivation = true;
            }
        }

        private static bool Bypass()
        {
            if (CheckMode) return false;
            if (Application.isBatchMode) return true;
            foreach (var argument in Environment.GetCommandLineArgs())
                if (argument.StartsWith("-hako", StringComparison.Ordinal))
                    return true;
            return false;
        }

        // Any keyboard key, mouse button or pad button pressed this frame (not mouse movement, not a resting stick).
        private static bool AnyPress()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.anyKey.wasPressedThisFrame) return true;
            var mouse = Mouse.current;
            if (mouse != null && (mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame ||
                                  mouse.middleButton.wasPressedThisFrame || mouse.backButton.wasPressedThisFrame ||
                                  mouse.forwardButton.wasPressedThisFrame))
                return true;
            foreach (var pad in Gamepad.all)
            {
                if (pad.buttonSouth.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame ||
                    pad.buttonWest.wasPressedThisFrame || pad.buttonNorth.wasPressedThisFrame ||
                    pad.startButton.wasPressedThisFrame || pad.selectButton.wasPressedThisFrame ||
                    pad.leftShoulder.wasPressedThisFrame || pad.rightShoulder.wasPressedThisFrame ||
                    pad.leftTrigger.wasPressedThisFrame || pad.rightTrigger.wasPressedThisFrame ||
                    pad.leftStickButton.wasPressedThisFrame || pad.rightStickButton.wasPressedThisFrame ||
                    pad.dpad.up.wasPressedThisFrame || pad.dpad.down.wasPressedThisFrame ||
                    pad.dpad.left.wasPressedThisFrame || pad.dpad.right.wasPressedThisFrame)
                    return true;
            }
            return false;
        }

        // The sound cues of the full cut, each once, as the time passes it (none in the quick cut). No clip, no sound.
        private void Cues(float ms)
        {
            if (!clock.Quick && sound)
            {
                Cue(ms, StudioLogoTimeline.CueUnfold, unfoldSound);
                Cue(ms, StudioLogoTimeline.CueEarLeft, earLeftSound);
                Cue(ms, StudioLogoTimeline.CueEarRight, earRightSound);
                Cue(ms, StudioLogoTimeline.CueEyes, eyesSound);
            }
            lastCue = ms;
        }

        private void Cue(float ms, float at, AudioClip clip)
        {
            if (clip && lastCue < at && ms >= at) sound.PlayOneShot(clip, soundVolume);
        }

        // ---- The picture (also used by the editor's frame shots, StudioLogoSetup) ----

        public void Build()
        {
            if (root) return;
            root = new GameObject("Logo").transform;
            root.SetParent(transform, false);
            // In front of the camera, which is this object (the logo's z plays no part in the picture).
            root.localPosition = new Vector3(0f, 0f, Depth);
            headLayer = Layer("Head", head, 0);
            earLeftLayer = Layer("EarLeft", earLeft, 1);
            earRightLayer = Layer("EarRight", earRight, 2);
            eyeLeftLayer = Layer("EyeLeft", eyeLeft, 3);
            eyeRightLayer = Layer("EyeRight", eyeRight, 4);
            nameLayer = Layer("Name", titleName, 5);
            studioLayer = Layer("Studio", titleStudio, 6);
            earLeftHome = earLeftLayer.transform.localPosition;
            earRightHome = earRightLayer.transform.localPosition;
            nameHome = nameLayer.transform.localPosition;
            // The fade: the background drawn over everything, so the eyes stay holes all the way out.
            var white = new Texture2D(4, 4, TextureFormat.RGBA32, false) { name = "StudioLogoVeil" };
            var pixels = new Color32[16];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(255, 255, 255, 255);
            white.SetPixels32(pixels);
            white.Apply(false, true);
            veil = new GameObject("Veil").AddComponent<SpriteRenderer>();
            veil.transform.SetParent(transform, false);
            veil.sprite = Sprite.Create(white, new Rect(0, 0, 4, 4), new Vector2(.5f, .5f), 1f);
            veil.transform.localPosition = new Vector3(0f, 0f, Depth);
            veil.transform.localScale = new Vector3(100000f, 100000f, 1f);
            veil.sortingOrder = 100;
        }

        private SpriteRenderer Layer(string name, Sprite sprite, int order)
        {
            var layer = new GameObject(name).AddComponent<SpriteRenderer>();
            layer.transform.SetParent(root, false);
            layer.sprite = sprite;
            layer.sortingOrder = order;
            // Where the sprite's pivot sits on the canvas, from the canvas centre.
            if (sprite) layer.transform.localPosition = (Vector3)(sprite.pivot - Canvas * .5f);
            return layer;
        }

        // The camera sized as a Canvas Scaler (Scale With Screen Size, 1920×1080, match 0.5) would size the canvas.
        public void Fit()
        {
            if (!view) return;
            float width = Mathf.Max(1, view.pixelWidth), height = Mathf.Max(1, view.pixelHeight);
            float scale = Mathf.Sqrt(width / Canvas.x * (height / Canvas.y));
            view.orthographicSize = height / (2f * scale);
        }

        public void Show(float ms, bool quick, float fadeOut)
        {
            var pose = StudioLogoTimeline.Evaluate(ms, quick);
            root.localScale = new Vector3(pose.RootScale, pose.RootScale, 1f);
            Set(headLayer, pose.HeadAlpha, new Vector3(1f, pose.HeadScaleY, 1f));
            Set(earLeftLayer, pose.EarLeftAlpha, Vector3.one);
            earLeftLayer.transform.localPosition = earLeftHome + (Vector3)pose.EarLeftOffset;
            Set(earRightLayer, pose.EarRightAlpha, Vector3.one);
            earRightLayer.transform.localPosition = earRightHome + (Vector3)pose.EarRightOffset;
            Set(eyeLeftLayer, 1f, new Vector3(1f, pose.EyesScaleY, 1f));
            Set(eyeRightLayer, 1f, new Vector3(1f, pose.EyesScaleY, 1f));
            Set(nameLayer, pose.NameAlpha, Vector3.one);
            nameLayer.transform.localPosition = nameHome + new Vector3(0f, pose.NameOffsetY, 0f);
            Set(studioLayer, pose.StudioAlpha, new Vector3(pose.StudioScaleX, 1f, 1f));
            var veilColour = Background;
            veilColour.a = 1f - Blend(1f - fadeOut);
            veil.color = veilColour;
            veil.enabled = veilColour.a > 0f;
        }

        private static void Set(SpriteRenderer layer, float alpha, Vector3 scale)
        {
            layer.transform.localScale = scale;
            layer.color = new Color(1f, 1f, 1f, Blend(alpha));
            // A layer squashed to nothing draws nothing (and no sliver of its edge pixels).
            layer.enabled = alpha > 0f && scale.x > 0f && scale.y > 0f;
        }

        // The reference blends in the screen's own (sRGB) values; in a linear project the same alpha would look
        // brighter halfway. This alpha gives white over the background the reference's in-between value.
        internal static float Blend(float alpha)
        {
            alpha = Mathf.Clamp01(alpha);
            if (QualitySettings.activeColorSpace != ColorSpace.Linear || alpha <= 0f || alpha >= 1f) return alpha;
            float ground = Background.r;
            float wanted = Mathf.GammaToLinearSpace(ground + (1f - ground) * alpha);
            float groundLinear = Mathf.GammaToLinearSpace(ground);
            return Mathf.Clamp01((wanted - groundLinear) / (1f - groundLinear));
        }
    }
}
