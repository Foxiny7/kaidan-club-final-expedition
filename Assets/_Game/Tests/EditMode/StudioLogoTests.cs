using HakoOnna.Multiplayer;
using NUnit.Framework;
using UnityEngine;

namespace HakoOnna.Tests
{
    // The studio logo's timeline and clock (StudioLogoTimeline.cs; the 折纸 cut the user signed off on 2026-12-09):
    // the spec's times, no blink in either cut, the skip after 0.3 s, and the hold until the menu's scene has loaded.
    public sealed class StudioLogoTests
    {
        private const float Frame = 1000f / 60f;

        [Test]
        public void EasingsMatchCss()
        {
            Assert.AreEqual(.5f, StudioLogoTimeline.InOut.Ease(.5f), 1e-4f, "INOUT is symmetric");
            // Values from the CSS definition (x solved for t, then y), to 3 places.
            Assert.AreEqual(.8276f, StudioLogoTimeline.Out.Ease(.3f), 1e-3f, "OUT at .3");
            float peak = 0f;
            for (float x = 0f; x <= 1f; x += .01f) peak = Mathf.Max(peak, StudioLogoTimeline.Pop.Ease(x));
            Assert.Greater(peak, 1.05f, "POP overshoots");
            Assert.AreEqual(1f, StudioLogoTimeline.Pop.Ease(1f));
            Assert.AreEqual(0f, StudioLogoTimeline.Out.Ease(0f));
        }

        [Test]
        public void FullCutFollowsTheSpec()
        {
            var start = StudioLogoTimeline.Evaluate(0f, false);
            Assert.AreEqual(0f, start.HeadScaleY);
            Assert.AreEqual(1f, start.HeadAlpha, "the head is opaque from the start");
            Assert.AreEqual(0f, start.EarLeftAlpha);
            Assert.AreEqual(new Vector2(-109.8f, 82.4f), start.EarLeftOffset, "the left ear starts up and to the left");
            Assert.AreEqual(new Vector2(109.8f, 82.4f), start.EarRightOffset);
            Assert.AreEqual(0f, start.EyesScaleY);
            Assert.AreEqual(-21f, start.NameOffsetY, 1e-4f, "FOXINY7'S rises from 21 px below");
            Assert.AreEqual(1.18f, start.StudioScaleX, 1e-4f);

            Assert.AreEqual(1f, StudioLogoTimeline.Evaluate(650f, false).HeadScaleY, 1e-4f);
            Assert.AreEqual(0f, StudioLogoTimeline.Evaluate(500f, false).EarLeftAlpha, "the left ear starts at 500 ms");
            Assert.AreEqual(0f, StudioLogoTimeline.Evaluate(600f, false).EarRightAlpha, "the right ear at 600 ms");
            var settled = StudioLogoTimeline.Evaluate(1160f, false);
            Assert.AreEqual(Vector2.zero, settled.EarLeftOffset);
            Assert.AreEqual(Vector2.zero, settled.EarRightOffset);
            Assert.AreEqual(0f, StudioLogoTimeline.Evaluate(1050f, false).EyesScaleY, "the eyes open at 1050 ms");
            Assert.AreEqual(1f, StudioLogoTimeline.Evaluate(1310f, false).EyesScaleY, 1e-4f);
            Assert.AreEqual(0f, StudioLogoTimeline.Evaluate(1300f, false).NameAlpha);
            Assert.AreEqual(0f, StudioLogoTimeline.Evaluate(1480f, false).StudioAlpha);
            var end = StudioLogoTimeline.Evaluate(2280f, false);
            Assert.AreEqual(1f, end.NameAlpha, 1e-4f);
            Assert.AreEqual(0f, end.NameOffsetY, 1e-4f);
            Assert.AreEqual(1f, end.StudioAlpha, 1e-4f);
            Assert.AreEqual(1f, end.StudioScaleX, 1e-4f);
            // The ears overshoot their places a little (POP) on the way in.
            bool overshot = false;
            for (float ms = 500f; ms <= 1060f; ms += 5f)
                overshot |= StudioLogoTimeline.Evaluate(ms, false).EarLeftOffset.x > 0f;
            Assert.IsTrue(overshot, "the left ear goes past its place before settling");
        }

        [Test]
        public void TheEyesNeverBlink()
        {
            foreach (bool quick in new[] { false, true })
            {
                float open = quick ? 260f : 1310f, last = 0f;
                for (float ms = 0f; ms <= StudioLogoTimeline.FadeAt(quick); ms += 5f)
                {
                    float eyes = StudioLogoTimeline.Evaluate(ms, quick).EyesScaleY;
                    Assert.GreaterOrEqual(eyes, last - 1e-5f, (quick ? "quick" : "full") + " at " + ms + " ms: the eyes only open");
                    if (ms >= open) Assert.AreEqual(1f, eyes, 1e-4f, "open and staying open at " + ms);
                    last = eyes;
                }
            }
        }

        [Test]
        public void QuickCutFollowsTheSpec()
        {
            var start = StudioLogoTimeline.Evaluate(0f, true);
            Assert.AreEqual(0f, start.HeadAlpha);
            Assert.AreEqual(1f, start.HeadScaleY, "no unfolding in the quick cut");
            Assert.AreEqual(1.03f, start.RootScale, 1e-4f);
            Assert.AreEqual(Vector2.zero, start.EarLeftOffset, "no slide in the quick cut");
            Assert.AreEqual(1f, StudioLogoTimeline.Evaluate(400f, true).HeadAlpha, 1e-4f);
            Assert.AreEqual(1f, StudioLogoTimeline.Evaluate(400f, true).EarRightAlpha, 1e-4f);
            Assert.AreEqual(1f, StudioLogoTimeline.Evaluate(700f, true).RootScale, 1e-4f);
            Assert.AreEqual(0f, StudioLogoTimeline.Evaluate(150f, true).NameAlpha);
            Assert.AreEqual(1f, StudioLogoTimeline.Evaluate(550f, true).NameAlpha, 1e-4f);
            Assert.AreEqual(0f, StudioLogoTimeline.Evaluate(250f, true).StudioAlpha);
            Assert.AreEqual(1f, StudioLogoTimeline.Evaluate(650f, true).StudioAlpha, 1e-4f);
            Assert.AreEqual(0f, StudioLogoTimeline.Evaluate(650f, true).NameOffsetY);
            Assert.AreEqual(1f, StudioLogoTimeline.Evaluate(650f, true).StudioScaleX);
        }

        private static StudioLogoClock Run(bool quick, float until, System.Func<float, bool> loaded, float pressAt = -1f)
        {
            var clock = new StudioLogoClock(quick);
            bool pressed = false;
            clock.Step(0f, false, loaded(0f));
            while (clock.Elapsed < until && !clock.Done)
            {
                bool press = pressAt >= 0f && !pressed && clock.Elapsed + Frame >= pressAt;
                pressed |= press;
                clock.Step(Frame, press, loaded(clock.Elapsed + Frame));
            }
            return clock;
        }

        [Test]
        public void PlaysThroughAndFadesOnTime()
        {
            var full = Run(false, 10000f, _ => true);
            Assert.IsTrue(full.Done);
            Assert.AreEqual(3000f, full.FadeBegan.Value, 1e-3f, "the full cut fades at 3000 ms");
            Assert.AreEqual(3500f, full.Elapsed, Frame, "and is gone at 3500 ms");
            var quick = Run(true, 10000f, _ => true);
            Assert.AreEqual(1200f, quick.FadeBegan.Value, 1e-3f, "the quick cut fades at 1200 ms");
            Assert.AreEqual(1700f, quick.Elapsed, Frame, "and is gone at 1700 ms");
        }

        [Test]
        public void SkipWorksOnlyAfterAFewTenthsOfASecond()
        {
            var early = Run(false, 1000f, _ => true, pressAt: 200f);
            Assert.IsFalse(early.Skipped, "a press in the first 0.3 s is not a skip");
            Assert.IsFalse(early.Fading);
            var skipped = Run(false, 10000f, _ => true, pressAt: 800f);
            Assert.IsTrue(skipped.Skipped);
            Assert.AreEqual(800f, skipped.FadeBegan.Value, Frame, "the fade starts at the press");
            Assert.AreEqual(1300f, skipped.Elapsed, 2f * Frame, "and the logo is gone half a second later");
        }

        [Test]
        public void HoldsTheLastFrameUntilLoaded()
        {
            var clock = Run(false, 4500f, ms => ms >= 5000f);
            Assert.IsTrue(clock.Holding, "still loading at 4.5 s: holding");
            Assert.AreEqual(3000f, clock.AnimTime, "on the last frame before the fade");
            Assert.AreEqual(0f, clock.FadeOut, "not fading");
            clock = Run(false, 10000f, ms => ms >= 5000f);
            Assert.IsTrue(clock.Done);
            Assert.AreEqual(5000f, clock.FadeBegan.Value, Frame + 1e-3f, "fades once loaded");

            var skippedEarly = Run(false, 10000f, ms => ms >= 2000f, pressAt: 1000f);
            Assert.AreEqual(2000f, skippedEarly.FadeBegan.Value, Frame + 1e-3f, "a skip still waits for the loading");
        }

        [Test]
        public void BlendMatchesTheScreenValues()
        {
            Assert.AreEqual(0f, StudioLogo.Blend(0f));
            Assert.AreEqual(1f, StudioLogo.Blend(1f));
            if (QualitySettings.activeColorSpace != ColorSpace.Linear) return;
            // White at half opacity over #0B0B0C shows as the sRGB halfway value, as in the reference.
            float ground = StudioLogo.Background.r, alpha = StudioLogo.Blend(.5f);
            float groundLinear = Mathf.GammaToLinearSpace(ground);
            float shown = Mathf.LinearToGammaSpace(groundLinear + (1f - groundLinear) * alpha);
            Assert.AreEqual(ground + (1f - ground) * .5f, shown, 1e-3f);
        }
    }
}
