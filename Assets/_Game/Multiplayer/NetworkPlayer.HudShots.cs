#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections;
using System.IO;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Development builds: -hakoHudShot <folder> saves pictures of the HUD and quits, so its look can be checked
    // without playing (UI proposal 11.2). With -hakoMode host: the plain HUD, the first prompt found by turning on
    // the spot, the unlock ring part way round, the safe's dial and the map. With -hakoMode hider: her bar in the box and on the map.
    public sealed partial class NetworkPlayer
    {
        internal bool ShotAimsAtSomething => aimed >= 0 || aimedDoor >= 0 || aimedGround || aimedSafe;

        internal void ShotLook(float toYaw, float toPitch)
        {
            yaw = toYaw;
            pitch = toPitch;
        }

        internal void ShotSafe(bool open, string typed = "")
        {
            if (open) OpenSafe();
            else CloseSafe();
            digits = typed;
        }

        // As if E were held on a lock this far (0 to 1); below 0, let go. The owner's own view only.
        internal void ShotUnlock(float progress)
        {
            hold = progress < 0f ? Hold.None : Hold.Box;
            holdId = aimed;
            holdSeconds = 1f;
            holdStart = NetworkManager.ServerTime.Time - Mathf.Max(0f, progress);
        }
    }

    internal sealed class HudShots : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Begin()
        {
            if (Application.isBatchMode) return;
            var folder = LocalSession.Argument("-hakoHudShot");
            var clip = LocalSession.Argument("-hakoMenuClip");
            if (folder.Length == 0 && clip.Length == 0) return;
            var holder = new GameObject("HudShots");
            DontDestroyOnLoad(holder);
            var shots = holder.AddComponent<HudShots>();
            shots.StartCoroutine(clip.Length > 0 ? Clip(clip) : Run(folder));
        }

        // -hakoMenuClip <folder>: 180 frames one after the other from the moment a menu page is up (about fourteen
        // seconds: the loading page, the main menu coming up, then what moves on it). Then quits.
        private static IEnumerator Clip(string folder)
        {
            Directory.CreateDirectory(folder);
            float until = Time.realtimeSinceStartup + 90f;
            while (!GameMenu.Open && Time.realtimeSinceStartup < until) yield return null;
            for (int i = 0; i < 180; i++)
            {
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(folder, "f" + i.ToString("000") + ".png"));
                yield return Wait(.075f);
            }
            yield return Wait(.5f);
            Debug.Log("[HudShots] clip saved in " + folder);
            Application.Quit();
        }

        private static IEnumerator Run(string folder)
        {
            Directory.CreateDirectory(folder);
            NetworkPlayer player = null;
            NetworkHider hider = null;
            float until = Time.realtimeSinceStartup + 60f;
            while (!player && !hider && Time.realtimeSinceStartup < until)
            {
                foreach (var each in FindObjectsByType<NetworkPlayer>(FindObjectsSortMode.None))
                    if (each.IsOwner) player = each;
                foreach (var each in FindObjectsByType<NetworkHider>(FindObjectsSortMode.None))
                    if (each.IsOwner) hider = each;
                yield return null;
            }
            yield return Wait(4f);
            yield return Shot(folder, hider ? "h1_hider" : "e1_plain");
            if (player)
            {
                bool found = false;
                for (int pitch = 10; pitch <= 40 && !found; pitch += 15)
                    for (int yaw = 0; yaw < 360 && !found; yaw += 10)
                    {
                        player.ShotLook(yaw, pitch);
                        yield return null;
                        yield return null;
                        found = player.ShotAimsAtSomething;
                    }
                yield return Shot(folder, found ? "e2_prompt" : "e2_no_prompt");
                yield return UnlockShot(folder, player, .35f);
                yield return UnlockShot(folder, player, .8f);
                // Three wrong codes on the sheet beside the dial (2026-12-04, NetworkPlayer.Safe.cs).
                player.ShotSafeTries(1234, 9051, 3380);
                player.ShotSafe(true, "47");
                yield return Shot(folder, "e3_safe");
                player.ShotSafe(false);
            }
            Debug.Log("[HudShots] saved in " + folder);
            Application.Quit();
        }

        // The unlock ring part way round (the user, 2026-12-03). No key is down, so the owner's Update lets go of the
        // lock every frame; it is set again after each Update, and the picture read straight off the finished frame.
        private static IEnumerator UnlockShot(string folder, NetworkPlayer player, float progress)
        {
            float until = Time.realtimeSinceStartup + .5f;
            while (Time.realtimeSinceStartup < until)
            {
                player.ShotUnlock(progress);
                yield return null;
            }
            player.ShotUnlock(progress);
            yield return new WaitForEndOfFrame();
            var picture = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(folder, "e4_unlock_" + Mathf.RoundToInt(progress * 100) + ".png"), picture.EncodeToPNG());
            Destroy(picture);
            yield return null;
            player.ShotUnlock(-1f);
        }

        private static IEnumerator Wait(float seconds)
        {
            float until = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < until) yield return null;
        }

        private static IEnumerator Shot(string folder, string name)
        {
            yield return Wait(.5f);
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, name + ".png"));
            yield return null;
            yield return null;
        }
    }
}
#endif
