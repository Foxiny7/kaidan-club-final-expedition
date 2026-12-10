#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections;
using System.IO;
using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Development builds: -hakoRemainsShot <folder> starts the solo test and walks the diaries and the whole remains
    // route through the same server calls a player's keys make (NetworkPlayer.Remains.cs), saving a picture at each
    // step and writing "[RemainsShots] OK / FAIL" lines to the log, then lets the fire burn out and saves the ending
    // and the results page. The things themselves are put in the bag by the test (finding them is the loot's job).
    //   HakoOnna.exe -screen-fullscreen 0 -screen-width 1600 -screen-height 900 -hakoRemainsShot D:\shots
    internal sealed class RemainsShots : MonoBehaviour
    {
        private string folder;
        private int failed;

        internal static void TryBegin(LocalSession session)
        {
            string folder = LocalSession.Argument("-hakoRemainsShot");
            if (folder.Length == 0 || Application.isBatchMode) return;
            var shots = new GameObject("RemainsShots").AddComponent<RemainsShots>();
            DontDestroyOnLoad(shots.gameObject);
            shots.folder = folder;
            shots.StartCoroutine(shots.Run(session));
        }

        private static IEnumerator Wait(float seconds)
        {
            var until = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < until) yield return null;
        }

        private IEnumerator Capture(string name)
        {
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, name + ".png"));
            yield return null;
        }

        private static NetworkPlayer Pawn()
        {
            var manager = NetworkManager.Singleton;
            var pawn = manager && manager.IsListening && manager.LocalClient != null ? manager.LocalClient.PlayerObject : null;
            return pawn ? pawn.GetComponent<NetworkPlayer>() : null;
        }

        private void Check(bool ok, string what)
        {
            if (!ok) failed++;
            Debug.Log("[RemainsShots] " + (ok ? "OK   " : "FAIL ") + what);
        }

        // Stands the pawn `back` metres from the point, on the side `from` (flat), looking at it. The aim it has there.
        private static Vector3 Face(NetworkPlayer pawn, Vector3 point, Vector3 from, float back)
        {
            from.y = 0f;
            var feet = new Vector3(point.x, 0f, point.z) + from.normalized * back;
            if (Physics.Raycast(feet + Vector3.up * 2f, Vector3.down, out var floor, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                feet = floor.point;
            var look = Quaternion.LookRotation(point - (feet + Vector3.up * 1.5f)).eulerAngles;
            pawn.TestStandAt(feet, look.y);
            pawn.TestLook(Mathf.DeltaAngle(0f, look.x), look.y);
            return (point - pawn.TestEye).normalized;
        }

        private IEnumerator Run(LocalSession session)
        {
            Directory.CreateDirectory(folder);
            while (!session.Ready) yield return null;
            yield return Wait(3f);
            if (!session.StartSolo("Kenji", LocalSession.Port))
            {
                Debug.LogWarning("[RemainsShots] The solo test did not start.");
                Application.Quit();
                yield break;
            }
            var until = Time.realtimeSinceStartup + 15f;
            while (!Pawn() && Time.realtimeSinceStartup < until) yield return null;
            var pawn = Pawn();
            if (!pawn || !session.Well || !session.Incinerator)
            {
                Debug.LogWarning("[RemainsShots] No pawn, well or incinerator.");
                Application.Quit();
                yield break;
            }
            yield return Wait(2f);
            pawn.TestToggleLamp();
            int startItems = pawn.TestOccupied; // what the explorer starts with (flashlight, walkie-talkie)
            var rules = session.Rules;
            string code = rules.SafeCode.ToString("0000");
            Check(rules.SafeCode >= 0 && new System.Collections.Generic.HashSet<char>(code).Count == 4, "the safe's code has four different digits: " + code);

            // ---- the diaries: each read names a digit that is not in the code
            for (int i = 0; i < 6; i++)
            {
                Check(pawn.TestGive(ItemKind.Diary), "diary " + (i + 1) + " in the bag");
                yield return Wait(.2f);
                if (i == 0)
                {
                    // The first one: in hand (the read hint on the right), then held up while it is read (2026-12-03)
                    yield return Wait(.8f);
                    yield return Capture("004_diary_in_hand");
                }
                pawn.TestRead();
                yield return Wait(.3f);
                if (i == 0)
                {
                    yield return Wait(.5f);
                    Check(session.RouteOpen(Ending.Escape), "reading a diary opens the escape route");
                    yield return Capture("005_diary_reading");
                    yield return Wait(1.6f);
                }
            }
            var ruled = session.RuledOutDigits;
            bool clean = ruled.Length == 6;
            foreach (int digit in ruled) clean &= code.IndexOf((char)('0' + digit)) < 0;
            Check(clean, "six digits ruled out, none of them in the code: " + string.Join(" ", ruled));
            Check(!pawn.TestHas(ItemKind.Diary), "the read diaries are used up");
            // ---- the calendar page (rework 7.16): which place holds the largest digit
            Check(pawn.TestGive(ItemKind.CalendarPage), "calendar page in the bag");
            yield return Wait(.2f);
            pawn.TestRead();
            yield return Wait(.3f);
            int place = session.LargestPlace;
            char largest = '0';
            foreach (char c in code) if (c > largest) largest = c;
            Check(place >= 1 && place <= 4 && code[place - 1] == largest && !pawn.TestHas(ItemKind.CalendarPage),
                "the calendar page names place " + place + " for the largest digit and is used up");
            yield return Capture("010_diaries_read");

            // ---- the well: bare, then the three parts one at a time
            var well = session.Well;
            var stand = well.ActionStand ? well.ActionStand.position : well.transform.position + Vector3.back * 1.4f;
            var side = stand - well.transform.position;
            var aim = Face(pawn, session.WellPoint, side, 1.5f);
            yield return Wait(1f);
            yield return Capture("020_well_bare");
            Check(!pawn.TestSalvage(aim), "no salvage on a bare well");
            foreach (var part in new[] { ItemKind.Pulley, ItemKind.Rope, ItemKind.Bucket })
            {
                Check(pawn.TestGive(part), part + " in the bag");
                yield return Wait(.2f);
                pawn.TestUse(0, aim);
                yield return Wait(.6f);
                Check(rules.Installed(part) && !pawn.TestHas(part), part + " fitted on the well and gone from the bag");
                yield return Capture("03" + (int)part % 10 + "_well_" + part);
            }
            Check(well.AllInstalled, "the well shows all three parts");

            // ---- the salvage: ten seconds (no well clue since 2026-12-05)
            aim = Face(pawn, session.WellPoint, side, 1.5f);
            yield return Wait(.5f);
            Check(pawn.TestSalvage(aim), "the salvage starts");
            float began = Time.realtimeSinceStartup;
            bool shot = false;
            while (!session.RemainsRaised && Time.realtimeSinceStartup - began < 14f)
            {
                float done = (Time.realtimeSinceStartup - began) / 10f;
                session.ShowSalvage(done);
                if (!shot && done >= .5f)
                {
                    shot = true;
                    yield return Capture("050_salvage_half");
                }
                yield return null;
            }
            float took = Time.realtimeSinceStartup - began;
            Check(session.RemainsRaised && pawn.TestHas(ItemKind.Remains), "the remains came up into the bag after " + took.ToString("0.0") + " s");
            Check(took > 9.5f && took < 11.5f, "the salvage took about ten seconds");
            yield return Wait(.5f);
            yield return Capture("060_remains_raised");

            // ---- the woodshed: an armful, and no second one while carrying
            aim = Face(pawn, session.ShedPoint, Vector3.left, 1.3f);
            yield return Wait(1f);
            yield return Capture("070_woodshed");
            pawn.TestUse(1, aim);
            yield return Wait(.4f);
            Check(pawn.TestHas(ItemKind.Firewood), "an armful of firewood from the shed");
            int carried = pawn.TestOccupied;
            pawn.TestUse(1, aim);
            yield return Wait(.4f);
            Check(pawn.TestOccupied == carried, "no second armful while carrying one");
            Check(session.WoodTaken == 1, "the shed has given one armful of its two");

            // ---- the incinerator: remains, wood, gasoline, a match, in that order
            var fire = session.Incinerator;
            var fireSide = (fire.InteractPoint ? fire.InteractPoint.position : fire.transform.position + Vector3.forward) - fire.transform.position;
            aim = Face(pawn, session.FirePoint, fireSide, 1.3f);
            Check(pawn.TestGive(ItemKind.Gasoline) && pawn.TestGive(ItemKind.Matches), "gasoline and matches in the bag");
            yield return Wait(1f);
            yield return Capture("080_incinerator_empty");
            var stages = new[] { FireStage.Remains, FireStage.Wood, FireStage.Gasoline, FireStage.Burning };
            for (int i = 0; i < stages.Length; i++)
            {
                pawn.TestUse(2, aim);
                yield return Wait(.8f);
                Check(rules.Fire == stages[i] && session.FireStage == stages[i], "the incinerator took step " + (i + 1) + ": " + stages[i]);
                yield return Capture("09" + i + "_fire_" + stages[i]);
            }
            Check(fire.HasRemains && fire.HasWood && fire.HasGasoline && fire.IsBurning, "the incinerator shows remains, wood, gasoline and fire");
            Check(pawn.TestOccupied == startItems, "the bag is back to what the explorer started with (" + startItems + ")");

            // ---- thirty seconds of fire, then everyone alive wins
            began = Time.realtimeSinceStartup;
            float next = 5f;
            while (!session.MatchOver && Time.realtimeSinceStartup - began < 40f)
            {
                float burned = Time.realtimeSinceStartup - began;
                if (burned >= next)
                {
                    yield return Capture("1" + Mathf.RoundToInt(burned).ToString("00") + "_burning");
                    next += 10f;
                    continue;
                }
                yield return null;
            }
            took = Time.realtimeSinceStartup - began;
            Check(session.MatchOver && rules.Ending == Ending.Burn, "the match ended by the fire after " + took.ToString("0.0") + " s");
            Check(took > 28f && took < 33f, "the fire burned about thirty seconds");
            for (int i = 0; i < 6 && !ResultsScreen.Current; i++)
            {
                yield return Wait(2.5f);
                yield return Capture("20" + i + "_ending");
            }
            until = Time.realtimeSinceStartup + 20f;
            while (!ResultsScreen.Current && Time.realtimeSinceStartup < until) yield return null;
            yield return Wait(1.6f);
            yield return Capture("900_results");
            Debug.Log("[RemainsShots] done, " + (failed == 0 ? "all checks passed" : failed + " checks FAILED") + ", pictures in " + folder);
            Application.Quit();
        }
    }
}
#endif
