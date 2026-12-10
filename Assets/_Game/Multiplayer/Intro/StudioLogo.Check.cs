using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // The logo's own check (editor and development builds only), driven by StudioLogoSetup.RunCheck or by hand:
    //   -hakoLogoCheck <report.txt>   play the logo even in batch mode and write what happened, frame by frame, until
    //                                 LocalSession is ready in the scene that follows (then a player quits by itself)
    //   -hakoLogoReset                forget that the logo has been seen (so this start plays the full cut)
    //   -hakoLogoPress <ms,ms,…>      a press at each of these times, as if a key had been hit
    //   -hakoLogoLoadDelay <ms>       treat the menu's scene as still loading until this time
    public sealed partial class StudioLogo
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private static string reportPath;
        private static StringBuilder report;
        private static float[] presses = Array.Empty<float>();
        private static float loadDelay;
        private float lastFrameTrace = -1f;

        private static bool CheckMode => !string.IsNullOrEmpty(LocalSession.Argument("-hakoLogoCheck"));

        private static void BeginCheck()
        {
            if (!CheckMode) return;
            reportPath = LocalSession.Argument("-hakoLogoCheck");
            report = new StringBuilder();
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-hakoLogoReset") >= 0) PlayerPrefs.DeleteKey(SeenKey);
            var pressList = LocalSession.Argument("-hakoLogoPress");
            presses = pressList.Length == 0
                ? Array.Empty<float>()
                : Array.ConvertAll(pressList.Split(','), p => float.Parse(p, CultureInfo.InvariantCulture));
            float.TryParse(LocalSession.Argument("-hakoLogoLoadDelay"), NumberStyles.Float, CultureInfo.InvariantCulture, out loadDelay);
            Line("check: presses [" + pressList + "], load delay " + loadDelay + " ms, seen before: " +
                 PlayerPrefs.GetInt(SeenKey, 0));
        }

        private static bool CheckLoaded(float ms) => report == null || ms >= loadDelay;

        // A press on the first frame at or after each listed time.
        private bool CheckPress(float ms)
        {
            if (report == null) return false;
            foreach (float at in presses)
                if (clock.Elapsed < at && ms >= at)
                {
                    Trace("press at " + at.ToString("0", CultureInfo.InvariantCulture));
                    return true;
                }
            return false;
        }

        private void Trace(string what)
        {
            if (report == null) return;
            Line(string.Format(CultureInfo.InvariantCulture, "{0,7:0.0} ms  anim {1,7:0.0}  {2}",
                clock != null ? clock.Elapsed : 0f, clock != null ? clock.AnimTime : 0f, what));
        }

        // Every ~100 ms of the logo: where the timeline is, the fade, the loading.
        private void TraceFrame(bool loaded)
        {
            if (report == null || clock.Elapsed - lastFrameTrace < 100f) return;
            lastFrameTrace = clock.Elapsed;
            Trace(string.Format(CultureInfo.InvariantCulture, "fade {0:0.000}  loading {1:0.00}{2}  fps {3:0}",
                clock.FadeOut, loading != null ? loading.progress : 0f, loaded ? " (ready)" : "",
                1f / Mathf.Max(1e-4f, Time.unscaledDeltaTime)));
        }

        // After the logo: wait in the next scene for the session to be ready, write it all out, and (a player) quit.
        private void LetIn()
        {
            if (report == null) return;
            var watcher = new GameObject("StudioLogoCheck").AddComponent<Watcher>();
            DontDestroyOnLoad(watcher.gameObject);
            watcher.StartCoroutine(watcher.Watch(Time.realtimeSinceStartup));
        }

        private static void Line(string text)
        {
            report.AppendLine(text);
            File.WriteAllText(reportPath, report.ToString(), new UTF8Encoding(false));
        }

        private sealed class Watcher : MonoBehaviour
        {
            public IEnumerator Watch(float since)
            {
                LocalSession session = null;
                float until = Time.realtimeSinceStartup + 120f;
                while (Time.realtimeSinceStartup < until && !(session && session.Ready))
                {
                    if (!session) session = FindFirstObjectByType<LocalSession>();
                    yield return null;
                }
                var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                Line(string.Format(CultureInfo.InvariantCulture, "next scene: {0} loaded; LocalSession {1} after {2:0.0} s; logo scene still loaded: {3}",
                    UnityEngine.SceneManagement.SceneManager.GetSceneByPath(SessionScene).isLoaded,
                    session && session.Ready ? "ready" : session ? "NOT ready" : "MISSING",
                    Time.realtimeSinceStartup - since,
                    UnityEngine.SceneManagement.SceneManager.GetSceneByName("StudioLogo").isLoaded));
                Line("active scene: " + active.path);
                Line("END");
                if (!Application.isEditor) Application.Quit();
            }
        }
#else
        private static bool CheckMode => false;
        private static void BeginCheck() { }
        private static bool CheckLoaded(float ms) => true;
        private bool CheckPress(float ms) => false;
        private void Trace(string what) { }
        private void TraceFrame(bool loaded) { }
        private void LetIn() { }
#endif
    }
}
