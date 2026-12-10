#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections;
using System.IO;
using HakoOnna.Localization;
using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Development builds: -hakoTaskShot <folder> saves pictures of the task panel (rework 7.11 / 7.14,
    // NetworkPlayer.TaskPanel.cs) in the solo test and quits: nothing opened yet; two routes opened with the house plan
    // found; the gate key taken (the tick stamped, the rest of the route revealed); all four routes open, in Chinese and
    // in English (the long lines in two); a void route and the personal route done, in both. The house is set by its
    // own events, as the server would. No seal can be shown holding: the solo test has no 郁子, and the rules burn a
    // seal away at once when she is not in the container. Started from MinimapShots.TryBegin. "[TaskPanelShots] OK /
    // FAIL" lines go to the log.
    //   HakoOnna.exe -screen-fullscreen 0 -screen-width 1600 -screen-height 900 -hakoTaskShot D:\shots
    internal sealed class TaskPanelShots : MonoBehaviour
    {
        private string folder;
        private int failed;

        internal static bool TryBegin(LocalSession session)
        {
            string folder = LocalSession.Argument("-hakoTaskShot");
            if (folder.Length == 0 || Application.isBatchMode) return false;
            var shots = new GameObject("TaskPanelShots").AddComponent<TaskPanelShots>();
            DontDestroyOnLoad(shots.gameObject);
            shots.folder = folder;
            shots.StartCoroutine(shots.Run(session));
            return true;
        }

        private static IEnumerator Wait(float seconds)
        {
            var until = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < until) yield return null;
        }

        // `settle`: how long to let the panel's motion run first (a short one catches it on the way).
        private IEnumerator Capture(string name, float settle = .8f)
        {
            yield return Wait(settle);
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, name + ".png"));
            yield return null;
            yield return null;
        }

        private void Check(bool ok, string what)
        {
            if (!ok) failed++;
            Debug.Log("[TaskPanelShots] " + (ok ? "OK   " : "FAIL ") + what);
        }

        private static NetworkPlayer Pawn()
        {
            var manager = NetworkManager.Singleton;
            var pawn = manager && manager.IsListening && manager.LocalClient != null ? manager.LocalClient.PlayerObject : null;
            return pawn ? pawn.GetComponent<NetworkPlayer>() : null;
        }

        private void Report(NetworkPlayer pawn, string shot)
        {
            float bottom = pawn.ShotTaskPanelBottom;
            Check(bottom > 0f && bottom <= Screen.height, shot + ": the panel is drawn and ends on the screen (bottom " + bottom.ToString("0") +
                " of " + Screen.height + ", fold " + pawn.ShotTaskFold + ", set at " + pawn.ShotTaskFit.ToString("0.00") + ")");
            Debug.Log("[TaskPanelShots] " + shot + ": " + pawn.ShotTaskCards());
        }

        private bool Card(NetworkPlayer pawn, Ending route, bool open, bool gone, int known, int current)
        {
            pawn.ShotTaskCard(route, out bool isOpen, out bool isGone, out int isKnown, out int isCurrent);
            return isOpen == open && isGone == gone && (!open || gone || (isKnown == known && isCurrent == current));
        }

        private IEnumerator Run(LocalSession session)
        {
            Directory.CreateDirectory(folder);
            while (!session.Ready) yield return null;
            yield return Wait(3f);
            var language = GameText.Current;
            if (language != GameLanguage.Chinese) GameText.Set(GameLanguage.Chinese);
            if (!session.StartSolo("Kenji", LocalSession.Port))
            {
                Debug.LogWarning("[TaskPanelShots] The solo test did not start.");
                Application.Quit();
                yield break;
            }
            var until = Time.realtimeSinceStartup + 15f;
            while (!Pawn() && Time.realtimeSinceStartup < until) yield return null;
            var pawn = Pawn();
            if (!pawn || !session.Safe || !session.Gate || !session.Well)
            {
                Debug.LogWarning("[TaskPanelShots] No pawn, safe, gate or well.");
                Application.Quit();
                yield break;
            }
            yield return Wait(2.5f);
            pawn.TestToggleLamp();
            var spawn = GameObject.Find("House_Blockout/Gameplay/ExplorerSpawnPoints").transform.GetChild(0);
            pawn.TestStandAt(spawn.position, spawn.eulerAngles.y);

            // Nothing opened, no plan yet: “搜索宅子”, four “？？？” cards, the personal route.
            yield return Capture("t1_start", 1.2f);
            Report(pawn, "t1");
            Check(Card(pawn, Ending.Escape, false, false, 0, 0) && Card(pawn, Ending.Kill, false, false, 0, 0), "t1: no route open");

            // The plan found. The gate route at the open safe (the key next); the well's with a rope in the bag (the
            // parts next; no well clue since 2026-12-05).
            Check(pawn.TestGive(ItemKind.Map), "the house plan picked up");
            session.Tell(LocalSession.HouseEvent.MapFound);
            session.Tell(LocalSession.HouseEvent.RouteOpened, (int)Ending.Escape);
            session.Tell(LocalSession.HouseEvent.RouteOpened, (int)Ending.Burn);
            session.Safe.Apply(true, false, 0);
            Check(pawn.TestGive(ItemKind.Rope), "a rope picked up");
            var nav = session.Nav;
            until = Time.realtimeSinceStartup + 20f;
            while (!nav.Ready && Time.realtimeSinceStartup < until) yield return null;
            Check(nav.Ready, "the walking mesh is built");
            yield return Capture("t2_two_routes", 2f);
            Report(pawn, "t2");
            Check(Card(pawn, Ending.Escape, true, false, 2, 1), "t2: the gate route shows two steps, the key is next");
            Check(Card(pawn, Ending.Burn, true, false, 2, 0), "t2: the remains route shows two steps, the parts are next");

            // The gate key taken: its tick is stamped and the rest of the route comes out (caught on the way).
            Check(pawn.TestGive(ItemKind.GateKey), "the gate key picked up");
            session.Safe.Apply(true, true, 0);
            yield return Capture("t3_stamp", .16f);
            yield return Wait(1f);
            Check(Card(pawn, Ending.Escape, true, false, 4, 2), "t3: with the key taken, all four steps show, unlocking is next");

            // Every route open, in the zashiki (so the ways walk somewhere): two talismans; the remains raised and in the
            // incinerator, the wood next; the rope put away and a nata in hand.
            if (MinimapShots.Stand(session, "Zashiki_Tansu_02", -1, out var zashiki))
            {
                pawn.TestStandAt(zashiki, 0f);
                pawn.TestLook(10f, 200f);
            }
            else Check(false, "Zashiki_Tansu_02 found");
            Check(pawn.TestGive(ItemKind.Ofuda) && pawn.TestGive(ItemKind.Ofuda), "two talismans picked up");
            session.Tell(LocalSession.HouseEvent.RouteOpened, (int)Ending.Seal);
            session.Tell(LocalSession.HouseEvent.RemainsRaised);
            session.Tell(LocalSession.HouseEvent.FireFed, (int)FireStage.Remains);
            Check(pawn.TestTakeInHand(ItemKind.Rope) && pawn.TestTakeInHand(ItemKind.Nata), "the rope put away, a nata in hand");
            session.Tell(LocalSession.HouseEvent.RouteOpened, (int)Ending.Kill);
            yield return Capture("t4_all_open", 2.5f);
            Report(pawn, "t4");
            Check(Card(pawn, Ending.Seal, true, false, 2, 0), "t4: the seal route shows both steps, the first talisman is next");
            Check(Card(pawn, Ending.Burn, true, false, 8, 4), "t4: the remains route shows all eight steps, the wood is next");
            Check(Card(pawn, Ending.Kill, true, false, 1, 0), "t4: the slaying route is open");

            // The same in English: the long lines in two.
            GameText.Set(GameLanguage.English);
            yield return Capture("t5_all_open_english", 1.5f);
            Report(pawn, "t5");
            GameText.Set(GameLanguage.Chinese);

            // The seal route void; the personal route done; then in English.
            session.Tell(LocalSession.HouseEvent.RouteVoided, (int)Ending.Seal);
            pawn.ShotPersonalDone(true);
            yield return Capture("t6_void_done", 1.5f);
            Report(pawn, "t6");
            Check(Card(pawn, Ending.Seal, true, true, 0, 0), "t6: the seal route is void");
            GameText.Set(GameLanguage.English);
            yield return Capture("t7_void_done_english", 1f);
            Report(pawn, "t7");
            GameText.Set(language);

            Debug.Log("[TaskPanelShots] done, " + (failed == 0 ? "all checks passed" : failed + " checks FAILED") + ", pictures in " + folder);
            Application.Quit();
        }
    }
}
#endif
