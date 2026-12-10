#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections;
using System.Globalization;
using HakoOnna.Art;
using HakoOnna.Rules;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // -hakoHunt qte (the user, 2026-12-04: “给我看一下QTE的界面”): the two key rows on the victim's own screen, in the
    // solo test with a staged Ikuko and a charm put in the explorer's bag.
    //   q2..  her container is opened: the one key and its 1.5 s (q20), the same moment from beside (q21), the right
    //         key pressed: the container slams shut and the explorer goes on (q22, q23).
    //   q1..  she comes out and catches the explorer: the three keys and their 3 s (q10), after the first right key
    //         (q11), after the third: free (q12).
    //   q4..  (2026-12-10) a talisman pushed on her while she holds nobody ends the hunt and she walks back; then a
    //         new hunt, the explorer caught with only a talisman, the three keys: free and the hunt over (q40). Logged
    //         "[HuntShots] qte OK|FAILED".
    //   q3..  her container is opened once more and no key is pressed: the wait from beside (q30), then the grab as
    //         it always was (q31, q32). The explorer is gone after this, so it comes last.
    // The pictures are numbered by what they show, not by the order they are taken in (q2, q1, q3).
    //   HakoOnna.exe -screen-fullscreen 0 -screen-width 1600 -screen-height 900 -hakoHuntShot D:\shots -hakoHunt qte
    internal sealed partial class HuntShots
    {
        private IEnumerator Rescue()
        {
            while (!session.Ready) yield return null;
            yield return Wait(3f);
            if (!session.StartSolo("Kenji", LocalSession.Port))
            {
                Quit("The solo test did not start.");
                yield break;
            }
            yield return Until(() => Pawn(), 15f);
            var pawn = Pawn();
            if (!pawn || !session.Hunt)
            {
                Quit("No pawn, or no hunt.");
                yield break;
            }
            yield return Wait(2f);
            if (!pawn.TestLampOn) pawn.TestToggleLamp();
            var rules = session.Rules;
            var hunt = session.Hunt;
            hunt.TestDriven = true;
            hunt.TestKeepMatch = true;

            // Her container, chosen as the hold pictures choose it: one she can burst out of, with room in front.
            string wanted = LocalSession.Argument("-hakoHuntBox");
            int box = -1;
            float roomiest = -1f;
            for (int i = 0; i < session.Containers.Length; i++)
            {
                var visual = session.Containers[i];
                int kind = HakoOnnaGhost.KindIndex(visual.transform);
                var point = visual.transform.parent.Find("InteractPoint");
                if (!point || visual.IsLocked || kind < 0 || HakoOnnaGhost.Kinds[kind] == "Tansu" || !rules.CanHideIn(i)) continue;
                var forward = Vector3.ProjectOnPlane(point.forward, Vector3.up).normalized;
                float room = Clear(point.position + Vector3.up * 1f, forward, 5f) + (wanted.Length > 0 && visual.transform.parent.name.StartsWith(wanted) ? 100f : 0f);
                if (room <= roomiest) continue;
                roomiest = room;
                box = i;
            }
            if (box < 0)
            {
                Quit("No container she can burst out of.");
                yield break;
            }
            var marker = session.Containers[box].transform.parent.Find("InteractPoint");
            var front = Vector3.ProjectOnPlane(marker.forward, Vector3.up).normalized;
            var across = Vector3.Cross(Vector3.up, front);
            float depth = Mathf.Min(3.2f, Clear(marker.position + Vector3.up, front, 4f) - .5f);
            var stand = marker.position + front * depth;
            float toBox = Quaternion.LookRotation(-front).eulerAngles.y;
            Debug.Log("[HuntShots] qte: container " + session.Containers[box].transform.parent.name + ", the key for " +
                rules.Items.OpenRescueSeconds.ToString("F1", CultureInfo.InvariantCulture) + " s at her container and " +
                rules.Items.SelfRescueSeconds.ToString("F1", CultureInfo.InvariantCulture) + " s in a hunt");
            rules.PlaceHakoOnna(-1, box);
            rules.Hunt.CooldownSeconds = 0;
            staged = pawn.BodyShadow;

            // ---- q2: her container is opened, the right key is pressed ----
            if (!pawn.TestGive(ItemKind.Omamori)) Debug.LogError("[HuntShots] qte FAILED: no room for the charm");
            yield return Open(pawn, box);
            if (!pawn.TestCaughtAtBox)
            {
                Quit("qte FAILED: no key at her opened container (her container " + rules.HakoOnnaContainer + ", pending for " + rules.OpenGrabVictim + ")");
                yield break;
            }
            yield return Wait(.35f);
            yield return Capture("q20_open_key_victim_view");
            yield return CaptureBeside("q21_open_wait_beside", BesideEye(box, front, across, depth), BoxCentre(box));
            bool inTime = pawn.TestCaughtAtBox && pawn.TestRescueShown;
            pawn.TestPressRescue();
            yield return null;
            yield return null;
            yield return Capture("q22_open_slam_victim_view");
            yield return Wait(.5f);
            yield return Capture("q23_open_freed_victim_view");
            LogStep("at her container, the right key", inTime && !pawn.Taken && rules.OpenGrabVictim < 0 && rules.HakoOnnaContainer == box &&
                pawn.TestCarried(ItemKind.Omamori) == 0, pawn, rules);

            // ---- q1: a hunt, the three keys ----
            pawn.TestStandAt(stand, toBox);
            pawn.TestLook(4f, toBox);
            if (!pawn.TestGive(ItemKind.Omamori)) Debug.LogError("[HuntShots] qte FAILED: no room for the charm");
            yield return Wait(.6f);
            rules.GainEnergy(1000);
            Debug.Log("[HuntShots] qte: hunt started: " + hunt.StartHunt(-1));
            hunt.TestGait(HuntGait.Upright);
            yield return Until(() => rules.Phase == HuntPhase.Hunting, 4f);
            yield return Chase(hunt, pawn, 1.05f, null);
            hunt.Grab();
            yield return Until(() => pawn.TestRescueShown, 2f);
            if (!pawn.TestRescueShown)
            {
                Quit("qte FAILED: no keys in her hands (phase " + rules.Phase + ", held " + rules.Held + ")");
                yield break;
            }
            yield return Wait(.4f);
            yield return Capture("q10_hunt_keys_victim_view");
            pawn.TestPressRescue();
            yield return null;
            yield return null;
            yield return Capture("q11_hunt_second_key_victim_view");
            for (int i = 0; i < 2; i++)
            {
                pawn.TestPressRescue();
                yield return null;
                yield return null;
            }
            yield return Wait(.3f);
            yield return Capture("q12_hunt_freed_victim_view");
            LogStep("in her hands, the three keys", !pawn.Taken && rules.Held < 0 && rules.Phase == HuntPhase.Hunting &&
                pawn.TestCarried(ItemKind.Omamori) == 0, pawn, rules);

            // ---- q4 (the user, 2026-12-10: “改成主动使用符纸还是被动使用符纸都能结束她的猎杀”) ----
            // A talisman pushed on her while she holds nobody: the hunt is over and she walks back.
            yield return Until(() => !rules.Staggered, 3f);
            yield return Chase(hunt, pawn, 2.4f, null);   // she walks on a moment after: about a metre off
            if (!pawn.TestGive(ItemKind.Ofuda) || !pawn.TestTakeInHand(ItemKind.Ofuda)) Debug.LogError("[HuntShots] qte FAILED: no talisman in hand");
            yield return Wait(.2f);
            pawn.TestOfudaOnHer((hunt.Position + Vector3.up * 1.1f - pawn.Head).normalized);
            yield return Wait(.3f);
            LogStep("a talisman pushed on her, nobody held: the hunt is over", !pawn.Taken && rules.Phase == HuntPhase.Returning &&
                pawn.TestCarried(ItemKind.Ofuda) == 0, pawn, rules);
            yield return Until(() => rules.Phase == HuntPhase.Hidden, 15f);
            LogStep("she walked back after the talisman", rules.Phase == HuntPhase.Hidden, pawn, rules);

            // Freed by their own row of keys with a talisman (no charm): the hunt is over too.
            pawn.TestStandAt(stand, toBox);
            pawn.TestLook(4f, toBox);
            if (!pawn.TestGive(ItemKind.Ofuda)) Debug.LogError("[HuntShots] qte FAILED: no room for the talisman");
            yield return Wait(.6f);
            rules.GainEnergy(1000);
            Debug.Log("[HuntShots] qte: hunt started again: " + hunt.StartHunt(-1));
            yield return Until(() => rules.Phase == HuntPhase.Hunting, 4f);
            yield return Chase(hunt, pawn, 1.05f, null);
            hunt.Grab();
            yield return Until(() => pawn.TestRescueShown, 2f);
            for (int i = 0; i < 3 && pawn.TestRescueShown; i++)
            {
                pawn.TestPressRescue();
                yield return null;
                yield return null;
            }
            yield return Wait(.3f);
            yield return Capture("q40_talisman_freed_victim_view");
            LogStep("in her hands, the keys with a talisman: free and the hunt is over", !pawn.Taken && rules.Held < 0 &&
                rules.Phase == HuntPhase.Returning && pawn.TestCarried(ItemKind.Ofuda) == 0, pawn, rules);

            // ---- q3: back in her container; it is opened again and no key is pressed ----
            yield return Until(() => !rules.Staggered, 3f);
            bool back = rules.Phase == HuntPhase.Returning;
            if (rules.Phase == HuntPhase.Hunting)
            {
                hunt.TestPlace(marker.position + front * .5f, toBox);
                yield return Wait(.15f);
                back = hunt.Return();
            }
            // She walks back and climbs in now (2026-12-04): wait until she is hidden, in whichever container.
            yield return Until(() => rules.Phase == HuntPhase.Hidden, 15f);
            int hers = rules.HakoOnnaContainer ?? -1;
            Debug.Log("[HuntShots] qte: back in: " + back + ", container " + hers + " (wanted " + box + ")");
            if (hers < 0 || session.Containers[hers].IsLocked)
            {
                Quit("saved in " + folder + " (q3 left out: she is not back in a container that can be opened)");
                yield break;
            }
            yield return Wait(.8f);
            if (!pawn.TestGive(ItemKind.Omamori)) Debug.LogError("[HuntShots] qte FAILED: no room for the charm");
            yield return Open(pawn, hers);
            if (!pawn.TestCaughtAtBox)
            {
                Quit("qte FAILED: no key the second time (her container " + rules.HakoOnnaContainer + ", pending for " + rules.OpenGrabVictim + ")");
                yield break;
            }
            yield return Wait(.3f);
            yield return CaptureBeside("q30_open_wait_beside", BesideEye(hers, front, across, depth), BoxCentre(hers));
            float waited = Time.realtimeSinceStartup;
            yield return Until(() => pawn.Taken, 4f);
            Debug.Log("[HuntShots] qte: taken " + pawn.Taken + " after " + (Time.realtimeSinceStartup - waited).ToString("F2", CultureInfo.InvariantCulture) +
                " more seconds without a key");
            yield return Wait(.3f);
            yield return Capture("q31_open_late_grab_victim_view");
            yield return Wait(.5f);
            yield return Capture("q32_open_late_grab_victim_view");
            Quit("saved in " + folder);
        }

        // The explorer goes to the container and searches it, as E held on it would; back when the key is on their
        // screen, or the search is over some other way.
        private IEnumerator Open(NetworkPlayer pawn, int box)
        {
            var visual = session.Containers[box];
            var marker = visual.transform.parent.Find("InteractPoint");
            var front = Vector3.ProjectOnPlane(marker.forward, Vector3.up).normalized;
            float toBox = Quaternion.LookRotation(-front).eulerAngles.y;
            bool begun = false;
            foreach (float away in new[] { .1f, .35f, .6f, .9f })
            {
                pawn.TestStandAt(marker.position + front * away, toBox);
                yield return new WaitForFixedUpdate();
                yield return null;
                begun = pawn.TestBeginInspection(visual, box);
                if (begun) break;
            }
            if (!begun)
            {
                Debug.LogError("[HuntShots] qte FAILED: the container is not in reach of the explorer");
                yield break;
            }
            // The walk to the container (4 s at most), the search, and a little over.
            float most = 6f + (float)session.Config.ToRulesSettings().SearchSeconds;
            yield return Until(() => pawn.TestCaughtAtBox || pawn.Taken || pawn.TestObserving, most);
        }

        private Vector3 BoxCentre(int box) => session.Containers[box].GetComponentInChildren<Collider>().bounds.center;

        // Off to the side with more room, a little in front of the container: the explorer at it and the opening.
        private Vector3 BesideEye(int box, Vector3 front, Vector3 across, float depth)
        {
            var centre = BoxCentre(box);
            var from = centre + front * Mathf.Clamp(depth, 1f, 1.9f);
            float right = Clear(from, across, 2f), left = Clear(from, -across, 2f);
            return from + (right >= left ? across * Mathf.Max(.2f, right - .3f) : -across * Mathf.Max(.2f, left - .3f)) + Vector3.up * .45f;
        }

        private static void LogStep(string what, bool ok, NetworkPlayer pawn, MatchRules rules)
        {
            string line = "[HuntShots] qte " + (ok ? "OK" : "FAILED") + ": " + what + "; taken " + pawn.Taken + ", charms " +
                pawn.TestCarried(ItemKind.Omamori) + ", her container " + rules.HakoOnnaContainer + ", phase " + rules.Phase;
            if (ok) Debug.Log(line);
            else Debug.LogError(line);
        }
    }
}
#endif
