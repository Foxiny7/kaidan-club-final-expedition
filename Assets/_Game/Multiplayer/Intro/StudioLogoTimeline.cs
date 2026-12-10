using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // The studio logo's motion (Foxiny7's Studio, the 折纸 cut the user signed off on 2026-12-09), worked out from the
    // time alone, so the picture never drifts with the frame rate. Assets/_Art/UI/Logo/Source~/SPEC.md has the
    // table this follows and reference/fold.mp4 the look; nothing here is to be tuned (the user: the shapes, the
    // times and the easings are final). The eyes open once and stay open: no blink in either cut (the user).
    //
    // Times are milliseconds from the logo scene's first frame; distances are pixels of the 1920×1080 canvas, Unity's
    // way up (the spec's are y-down).
    internal struct StudioLogoPose
    {
        public float HeadScaleY, HeadAlpha;
        public float EarLeftAlpha, EarRightAlpha;
        public Vector2 EarLeftOffset, EarRightOffset;
        public float EyesScaleY;
        public float NameAlpha, NameOffsetY;
        public float StudioAlpha, StudioScaleX;
        public float RootScale;
    }

    public static class StudioLogoTimeline
    {
        // The full cut, played the first time the game starts (3.5 s), and the quick one every time after (1.7 s).
        public const float FullFadeAt = 3000f, QuickFadeAt = 1200f, FadeLength = 500f;
        public const float SkipAfter = 300f;

        // The sound cues (milliseconds, the full cut): the paper unfolding, the two ears clicking home, the eyes opening.
        public const float CueUnfold = 0f, CueEarLeft = 500f, CueEarRight = 600f, CueEyes = 1050f;

        // CSS cubic-bezier parameters, as the reference page has them.
        internal static readonly CubicBezier Out = new CubicBezier(.2f, .8f, .2f, 1f);
        internal static readonly CubicBezier Pop = new CubicBezier(.34f, 1.56f, .64f, 1f);
        internal static readonly CubicBezier InOut = new CubicBezier(.65f, 0f, .35f, 1f);

        // From the top left, along the 3:4 slope (layers.json motion_px, y flipped: they start above their places).
        private static readonly Vector2 EarLeftFrom = new Vector2(-109.8f, 82.4f), EarRightFrom = new Vector2(109.8f, 82.4f);
        private const float NameRiseFrom = 21f, StudioWideFrom = 1.18f, QuickScaleFrom = 1.03f;

        public static float FadeAt(bool quick) => quick ? QuickFadeAt : FullFadeAt;

        internal static StudioLogoPose Evaluate(float ms, bool quick) => quick ? Quick(ms) : Full(ms);

        private static StudioLogoPose Full(float ms)
        {
            var pose = new StudioLogoPose { HeadAlpha = 1f, RootScale = 1f };
            // The head unfolds downward from its top point like paper, opaque from the start.
            pose.HeadScaleY = InOut.Ease(Progress(ms, 0f, 650f));
            // The ears slide in and overshoot a touch before they settle (POP goes past 1; opacity stops at 1).
            float left = Pop.Ease(Progress(ms, 500f, 560f)), right = Pop.Ease(Progress(ms, 600f, 560f));
            pose.EarLeftAlpha = Mathf.Clamp01(left);
            pose.EarLeftOffset = EarLeftFrom * (1f - left);
            pose.EarRightAlpha = Mathf.Clamp01(right);
            pose.EarRightOffset = EarRightFrom * (1f - right);
            pose.EyesScaleY = Out.Ease(Progress(ms, 1050f, 260f));
            float name = Out.Ease(Progress(ms, 1300f, 650f));
            pose.NameAlpha = name;
            pose.NameOffsetY = -NameRiseFrom * (1f - name);
            float studio = Out.Ease(Progress(ms, 1480f, 800f));
            pose.StudioAlpha = studio;
            pose.StudioScaleX = Mathf.LerpUnclamped(StudioWideFrom, 1f, studio);
            return pose;
        }

        private static StudioLogoPose Quick(float ms)
        {
            var pose = new StudioLogoPose { HeadScaleY = 1f, StudioScaleX = 1f };
            float shape = Out.Ease(Progress(ms, 0f, 400f));
            pose.HeadAlpha = pose.EarLeftAlpha = pose.EarRightAlpha = shape;
            pose.RootScale = Mathf.LerpUnclamped(QuickScaleFrom, 1f, Out.Ease(Progress(ms, 0f, 700f)));
            pose.EyesScaleY = Out.Ease(Progress(ms, 0f, 260f));
            pose.NameAlpha = Out.Ease(Progress(ms, 150f, 400f));
            pose.StudioAlpha = Out.Ease(Progress(ms, 250f, 400f));
            return pose;
        }

        // Before its start a layer holds its first key and after its end its last (CSS fill: both).
        public static float Progress(float ms, float start, float length) => Mathf.Clamp01((ms - start) / length);

        // The fade's opacity at a moment of it (the INOUT curve over half a second).
        public static float Fade(float msIntoFade) => InOut.Ease(Progress(msIntoFade, 0f, FadeLength));
    }

    // CSS's cubic-bezier(x1, y1, x2, y2): x is the time, solved for the curve's parameter, y the eased value.
    internal readonly struct CubicBezier
    {
        private readonly float x1, y1, x2, y2;

        public CubicBezier(float x1, float y1, float x2, float y2)
        {
            this.x1 = x1;
            this.y1 = y1;
            this.x2 = x2;
            this.y2 = y2;
        }

        public float Ease(float x)
        {
            if (x <= 0f) return 0f;
            if (x >= 1f) return 1f;
            return Curve(y1, y2, Solve(x));
        }

        private float Solve(float x)
        {
            // Newton first, from x itself; bisection when the slope is too flat to trust.
            float t = x;
            for (int i = 0; i < 8; i++)
            {
                float error = Curve(x1, x2, t) - x;
                if (Mathf.Abs(error) < 1e-6f) return t;
                float slope = Slope(x1, x2, t);
                if (Mathf.Abs(slope) < 1e-6f) break;
                t -= error / slope;
            }
            float low = 0f, high = 1f;
            t = x;
            for (int i = 0; i < 40; i++)
            {
                float value = Curve(x1, x2, t);
                if (Mathf.Abs(value - x) < 1e-6f) break;
                if (value < x) low = t;
                else high = t;
                t = (low + high) * .5f;
            }
            return t;
        }

        // The Bézier from (0,0) to (1,1) through the two control points, one axis at a time.
        private static float Curve(float a, float b, float t)
        {
            float u = 1f - t;
            return 3f * u * u * t * a + 3f * u * t * t * b + t * t * t;
        }

        private static float Slope(float a, float b, float t)
        {
            float u = 1f - t;
            return 3f * u * u * a + 6f * u * t * (b - a) + 3f * t * t * (1f - b);
        }
    }

    // When the logo fades and lets the game in: at the end of its cut, or as soon as a key, a mouse button or a pad
    // button is pressed after the first 0.3 s; and never before the menu's scene has loaded in the background. Until
    // then the logo holds its last frame (the moment before the fade).
    internal sealed class StudioLogoClock
    {
        private readonly float fadeAt;
        private bool skipped;
        private float? fadeBegan;

        public StudioLogoClock(bool quick)
        {
            Quick = quick;
            fadeAt = StudioLogoTimeline.FadeAt(quick);
        }

        public bool Quick { get; }
        public float Elapsed { get; private set; }
        public float AnimTime => Mathf.Min(Elapsed, fadeAt);
        public bool Skipped => skipped;
        public bool Fading => fadeBegan.HasValue;
        public float? FadeBegan => fadeBegan;
        public bool Holding => !fadeBegan.HasValue && Elapsed >= fadeAt;
        // The logo's opacity going out: 0 while it plays, 1 once it is gone.
        public float FadeOut => fadeBegan.HasValue ? StudioLogoTimeline.Fade(Elapsed - fadeBegan.Value) : 0f;
        public bool Done => fadeBegan.HasValue && Elapsed - fadeBegan.Value >= StudioLogoTimeline.FadeLength;

        public void Step(float deltaMs, bool pressed, bool loaded)
        {
            float before = Elapsed;
            Elapsed += Mathf.Max(0f, deltaMs);
            if (fadeBegan.HasValue) return;
            if (pressed && Elapsed >= StudioLogoTimeline.SkipAfter) skipped = true;
            if (!loaded) return;
            if (skipped) fadeBegan = Elapsed;
            // On time the fade starts on the dot, even if this frame came a little after it; after a wait for the
            // loading, from the frame that found it done.
            else if (Elapsed >= fadeAt) fadeBegan = before < fadeAt ? fadeAt : Elapsed;
        }
    }
}
