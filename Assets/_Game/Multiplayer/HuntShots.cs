#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using HakoOnna.Art;
using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace HakoOnna.Multiplayer
{
    // Development builds: -hakoHuntShot <folder> -hakoHunt <hold|kill|hider|victim> saves pictures of a hunt and quits.
    //   hold    the solo test with a staged Ikuko (nobody plays her): she comes out upright, catches the explorer, a
    //           talisman frees them and she goes back; she comes out again on all fours, catches them and the
    //           execution runs its course. Seen from beside (an extra camera) and through the explorer's eyes.
    //   kill    the solo test: she comes out, is beaten down, and the kill ending plays.
    //   hider   with -hakoMode hider: this player is Ikuko. The energy bar, a hunt and the way back, then the final
    //           hunt (everyone through the walls) and, if an explorer has joined, a grab seen through her eyes.
    //   victim  with -hakoMode client: an explorer who waits to be caught and saves what they see.
    //   onlooker  with -hakoMode client: a second explorer who watches it happen to the first.
    //           Start the hider with -hakoHuntExplorers 2 so that she waits for both; she takes whoever joined first.
    //   qte     the solo test: the key rows on the victim's screen, in her hands and at her opened container
    //           (HuntShots.Rescue.cs; the user, 2026-12-04).
    // Run it in a window, for example
    //   HakoOnna.exe -screen-fullscreen 0 -screen-width 1600 -screen-height 900 -hakoHuntShot D:\shots -hakoHunt hold
    internal sealed partial class HuntShots : MonoBehaviour
    {
        private LocalSession session;
        private string folder;
        private Camera beside;
        private ExplorerVisual staged;
        private Renderer[] stagedParts;
        private uint[] stagedMasks;

        internal static void TryBegin(LocalSession session)
        {
            string folder = LocalSession.Argument("-hakoHuntShot");
            if (folder.Length == 0 || Application.isBatchMode) return;
            var shots = new GameObject("HuntShots").AddComponent<HuntShots>();
            DontDestroyOnLoad(shots.gameObject);
            shots.session = session;
            shots.folder = folder;
            Directory.CreateDirectory(folder);
            HuntView.TestLogSounds = true;
            string mode = LocalSession.Argument("-hakoHunt");
            shots.StartCoroutine(mode == "kill" ? shots.Solo(true) : mode == "hider" ? shots.Hider() : mode == "victim" ? shots.Victim(false) :
                mode == "onlooker" ? shots.Victim(true) : mode == "qte" ? shots.Rescue() : shots.Solo(false));
        }

        private static IEnumerator Wait(float seconds)
        {
            var until = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < until) yield return null;
        }

        private static IEnumerator Until(Func<bool> done, float most)
        {
            var until = Time.realtimeSinceStartup + most;
            while (!done() && Time.realtimeSinceStartup < until) yield return null;
        }

        // The screen as the player has it.
        private IEnumerator Capture(string name)
        {
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, name + ".png"));
            yield return null;
        }

        // The same moment from beside: an extra camera over the player's for two frames.
        private IEnumerator CaptureBeside(string name, Vector3 eye, Vector3 at)
        {
            if (!beside)
            {
                beside = new GameObject("HuntShots camera", typeof(Camera)).GetComponent<Camera>();
                DontDestroyOnLoad(beside.gameObject);
                if (Camera.main) beside.CopyFrom(Camera.main);
                beside.depth = 70;
                beside.fieldOfView = 50f;
                beside.nearClipPlane = .08f;
                beside.rect = new Rect(0, 0, 1, 1);
                beside.targetTexture = null;
                beside.GetUniversalAdditionalCameraData().renderPostProcessing = true;
                var lamp = new GameObject("HuntShots light").AddComponent<Light>();
                lamp.transform.SetParent(beside.transform, false);
                lamp.type = LightType.Point;
                lamp.range = 9f;
                lamp.intensity = 2.2f;
                lamp.color = new Color(.75f, .82f, 1f);
                lamp.shadows = LightShadows.None;
            }
            beside.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(at - eye, Vector3.up));
            ShowOwnBody(true);
            beside.gameObject.SetActive(true);
            yield return null;
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, name + ".png"));
            yield return null;
            yield return null;
            beside.gameObject.SetActive(false);
            ShowOwnBody(false);
        }

        // The owner's own body only casts a shadow, on a layer their flashlight leaves alone. The pictures from beside
        // need to see it; the player's own view must not (their hair across the lens, their shadow in their own beam),
        // so it is shown for those frames only and put back as it was.
        private void ShowOwnBody(bool shown)
        {
            if (!staged) return;
            if (shown)
            {
                stagedParts = staged.GetComponentsInChildren<Renderer>(true);
                stagedMasks = System.Array.ConvertAll(stagedParts, part => part.renderingLayerMask);
                staged.SetFirstPerson(false);
                foreach (var part in stagedParts) part.renderingLayerMask = 1;
                return;
            }
            staged.SetFirstPerson(true);
            staged.SetArmsHidden(true);
            for (int i = 0; stagedParts != null && i < stagedParts.Length; i++)
                if (stagedParts[i]) stagedParts[i].renderingLayerMask = stagedMasks[i];
        }

        private static NetworkPlayer Pawn()
        {
            var manager = NetworkManager.Singleton;
            var pawn = manager && manager.IsListening && manager.LocalClient != null ? manager.LocalClient.PlayerObject : null;
            return pawn ? pawn.GetComponent<NetworkPlayer>() : null;
        }

        private static float Clear(Vector3 from, Vector3 way, float most) =>
            Physics.Raycast(from, way, out var hit, most, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ? hit.distance : most;

        private void Quit(string why)
        {
            Debug.Log("[HuntShots] " + why);
            Application.Quit();
        }

        // ---- hold and kill: the solo test, a staged Ikuko ----

        private IEnumerator Solo(bool kill)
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

            // Her container: one she can burst out of (no padlock, not a chest of drawers), with room in front.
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
            Debug.Log("[HuntShots] container " + session.Containers[box].transform.parent.name + ", " + depth.ToString("F1", CultureInfo.InvariantCulture) + " m clear in front");
            // From the side with more room.
            var middle = marker.position + front * (depth * .5f) + Vector3.up * .9f;
            float right = Clear(middle, across, 3.2f), left = Clear(middle, -across, 3.2f);
            var sideEye = middle + (right >= left ? across * (right - .3f) : -across * (left - .3f)) + Vector3.up * .5f;

            rules.PlaceHakoOnna(-1, box);
            rules.Hunt.CooldownSeconds = 0;
            pawn.TestStandAt(stand, toBox);
            pawn.TestLook(4f, toBox);
            staged = pawn.BodyShadow;
            yield return Wait(1.2f);
            yield return Capture("000_before");

            if (kill)
            {
                rules.GainEnergy(1000);
                Debug.Log("[HuntShots] hunt started: " + hunt.StartHunt(-1));
                hunt.TestGait(HuntGait.Upright);
                yield return Until(() => rules.Phase == HuntPhase.Hunting, 4f);
                yield return Chase(hunt, pawn, 1.9f, null);
                yield return Capture("010_she_comes");
                int me = checked((int)NetworkManager.Singleton.LocalClientId);
                hunt.Strike(me, rules.Hunt.Health * .5);
                yield return Wait(.3f);
                hunt.Strike(me, rules.Hunt.Health);
                Debug.Log("[HuntShots] struck down: " + rules.Phase + ", ending " + rules.Ending + ", fell " + hunt.Fell);
                yield return Capture("020_struck");
                yield return Wait(.3f);
                yield return Capture("021_falling");
                yield return Until(() => session.MatchOver, 5f);
                float started = Time.realtimeSinceStartup, next = 0f;
                while (!ResultsScreen.Current && Time.realtimeSinceStartup - started < 20f)
                {
                    float shown = Time.realtimeSinceStartup - started;
                    if (shown >= next)
                    {
                        yield return Capture("1" + Mathf.RoundToInt(shown * 10f).ToString("000", CultureInfo.InvariantCulture));
                        next += .5f;
                        continue;
                    }
                    yield return null;
                }
                yield return Wait(1.6f);
                yield return Capture("900_results");
                Quit("saved in " + folder);
                yield break;
            }

            // First hunt: upright, ended by a talisman.
            rules.GainEnergy(1000);
            Debug.Log("[HuntShots] hunt 1 started: " + hunt.StartHunt(-1));
            hunt.TestGait(HuntGait.Upright);
            float hunted = Time.realtimeSinceStartup;
            foreach (float at in new[] { .12f, .3f, .5f, .8f, 1.2f })
            {
                yield return Until(() => Time.realtimeSinceStartup - hunted >= at, 3f);
                yield return CaptureBeside("10" + Mathf.RoundToInt(at * 10f).ToString("00") + "_emerge_beside", sideEye,
                    marker.position + front * (depth * .25f) + Vector3.up * .8f);
            }
            yield return Until(() => rules.Phase == HuntPhase.Hunting, 4f);
            yield return Capture("120_out_victim_view");
            yield return Chase(hunt, pawn, 1.05f, "13");
            hunt.Grab();
            yield return Until(() => rules.Phase != HuntPhase.Hunting, 1f);   // the pounce reaches them (2026-12-05)
            Debug.Log("[HuntShots] grab 1: " + rules.Phase + ", held " + rules.Held + ", energy " + rules.Energy.ToString("F1", CultureInfo.InvariantCulture));
            Vector3 Pair() => (hunt.Position + pawn.transform.position) * .5f + Vector3.up * .8f;
            Vector3 PairEye() => Pair() + (sideEye - middle).normalized * 2.1f + Vector3.up * .35f;
            yield return Wait(.25f);
            yield return CaptureBeside("140_grab_beside", PairEye(), Pair());
            yield return Wait(.8f);
            yield return Capture("141_hold_victim_view");
            yield return CaptureBeside("142_hold_beside", PairEye(), Pair());
            yield return Wait(1.6f);
            yield return Capture("143_hold_victim_view");
            Debug.Log("[HuntShots] talisman: " + hunt.Repel() + ", phase " + rules.Phase + ", held " + rules.Held);
            yield return Wait(.12f);
            yield return CaptureBeside("150_repel_beside", PairEye(), Pair());
            yield return Wait(.5f);
            yield return Capture("151_freed_victim_view");
            yield return Until(() => !rules.Staggered, 3f);
            // A door (the user, 2026-12-03: "加上开关门"): set before the nearest unlocked one she opens it and shuts it;
            // out of reach nothing happens. Then back where she stood.
            {
                var dStood = hunt.ServerPosition;
                int nearDoor = -1;
                float nearDoorAt = float.PositiveInfinity;
                for (int dI = 0; dI < session.Doors.Length; dI++)
                {
                    var dEach = session.Doors[dI];
                    float dGap = (dEach.WorldOpening.center - dStood).sqrMagnitude;
                    if (dEach.Locked || dEach.IsMoving || Mathf.Abs(dEach.WorldOpening.min.y - dStood.y) > .8f || dGap >= nearDoorAt) continue;
                    nearDoor = dI;
                    nearDoorAt = dGap;
                }
                if (nearDoor < 0) Debug.LogError("[HuntShots] door FAILED: no unlocked door on her floor");
                else
                {
                    var dDoor = session.Doors[nearDoor];
                    bool dFar = nearDoorAt > 16f && hunt.UseDoor(nearDoor);
                    var dOpening = dDoor.WorldOpening;
                    var dAcross = dOpening.size.x < dOpening.size.z ? Vector3.right : Vector3.forward;
                    var dSpot = new Vector3(dOpening.center.x, dStood.y + .05f, dOpening.center.z) + dAcross * .9f;
                    hunt.TestPlace(dSpot, Quaternion.LookRotation(-dAcross).eulerAngles.y);
                    yield return Wait(.1f);
                    bool dWas = dDoor.IsOpen;
                    bool dFirst = hunt.UseDoor(nearDoor) && dDoor.IsOpen != dWas;
                    yield return Until(() => !dDoor.IsMoving, 3f);
                    yield return Capture("155_door_victim_view");
                    bool dSecond = hunt.UseDoor(nearDoor) && dDoor.IsOpen == dWas;
                    yield return Until(() => !dDoor.IsMoving, 3f);
                    bool dOk = dFirst && dSecond && !dFar;
                    string dLine = "[HuntShots] door " + (dOk ? "OK" : "FAILED") + ": " + dDoor.name + ", first " + dFirst + ", second " + dSecond +
                        ", from afar " + dFar + ", energy " + rules.Energy.ToString("F1", CultureInfo.InvariantCulture);
                    if (dOk) Debug.Log(dLine);
                    else Debug.LogError(dLine);
                    hunt.TestPlace(dStood, Quaternion.LookRotation(-front).eulerAngles.y);
                    yield return Wait(.1f);
                }
            }
            // Back to her container and in.
            float away = Quaternion.LookRotation(-front).eulerAngles.y;
            var until = Time.realtimeSinceStartup + 4f;
            while (Time.realtimeSinceStartup < until && Vector3.ProjectOnPlane(hunt.Position - marker.position, Vector3.up).magnitude > .9f)
            {
                var to = Vector3.ProjectOnPlane(marker.position - hunt.Position, Vector3.up);
                hunt.TestSteer(new Vector2(0f, 1f), Quaternion.LookRotation(to).eulerAngles.y);
                yield return null;
            }
            hunt.TestSteer(Vector2.zero, away);
            Debug.Log("[HuntShots] back in: " + hunt.Return() + ", phase " + rules.Phase + ", container " + rules.HakoOnnaContainer + ", energy " + rules.Energy.ToString("F1", CultureInfo.InvariantCulture));
            yield return Wait(.15f);
            yield return CaptureBeside("160_return_beside", sideEye, middle);
            // She no longer vanishes where she stands (2026-12-04): she runs the last steps to the container and
            // climbs in, and only then is she hidden (HuntView.Return.cs).
            yield return Until(() => rules.Phase == HuntPhase.Hidden, 8f);
            Debug.Log("[HuntShots] climbed in: phase " + rules.Phase + ", container " + rules.HakoOnnaContainer);
            yield return Wait(1f);

            // Second hunt: on all fours, to the end.
            pawn.TestStandAt(stand, toBox);
            pawn.TestLook(4f, toBox);
            yield return Wait(.6f);
            rules.GainEnergy(1000);
            Debug.Log("[HuntShots] hunt 2 started: " + hunt.StartHunt(-1) + " (cooldown left " + rules.CooldownLeft.ToString("F1", CultureInfo.InvariantCulture) + ")");
            hunt.TestGait(HuntGait.AllFours);
            yield return Until(() => rules.Phase == HuntPhase.Hunting, 4f);
            yield return Chase(hunt, pawn, 1.05f, "21");
            hunt.Grab();
            yield return Until(() => rules.Phase != HuntPhase.Hunting, 1f);   // the pounce reaches them (2026-12-05)
            Debug.Log("[HuntShots] grab 2: " + rules.Phase + ", held " + rules.Held);
            double grabbed = session.ServerNow;
            IEnumerator At(float second) => Until(() => session.ServerNow - grabbed >= second, 12f);
            yield return At(.5f);
            yield return CaptureBeside("220_hold_beside", PairEye(), Pair());
            yield return At(2.5f);
            yield return Capture("221_hold_victim_view");
            yield return At(4.6f);
            yield return CaptureBeside("222_hold_beside", PairEye(), Pair());
            yield return At(5.5f);
            yield return Capture("223_mouth_victim_view");
            var deathEye = PairEye();
            var deathAt = Pair() - Vector3.up * .3f;
            yield return At(5.82f);
            yield return CaptureBeside("230_wring_beside", deathEye, deathAt);
            yield return At(6.12f);
            yield return CaptureBeside("231_dropped_beside", deathEye, deathAt);
            Debug.Log("[HuntShots] executed: executions " + rules.Executions + ", phase " + rules.Phase + ", corpses " +
                FindObjectsByType<ExplorerCorpse>(FindObjectsSortMode.None).Length);
            yield return At(6.5f);
            yield return CaptureBeside("232_falling_beside", deathEye, deathAt);
            yield return At(7.1f);
            yield return CaptureBeside("233_corpse_beside", deathEye, deathAt);
            yield return At(9f);
            yield return CaptureBeside("234_corpse_beside", deathEye, deathAt);
            yield return Capture("240_after_own_view");
            yield return At(12.2f);
            yield return CaptureBeside("235_corpse_fading_beside", deathEye, deathAt);
            Quit("saved in " + folder);
        }

        // She runs at the explorer until she is `reach` away. `shots`: a picture from beside on the way.
        private IEnumerator Chase(HuntView hunt, NetworkPlayer pawn, float reach, string shots)
        {
            var until = Time.realtimeSinceStartup + 6f;
            bool taken = shots == null;
            float begun = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup < until)
            {
                var to = Vector3.ProjectOnPlane(pawn.transform.position - hunt.Position, Vector3.up);
                if (to.magnitude <= reach) break;
                hunt.TestSteer(new Vector2(0f, 1f), Quaternion.LookRotation(to).eulerAngles.y);
                if (!taken && Time.realtimeSinceStartup - begun > .22f)
                {
                    taken = true;
                    var mid = hunt.Position + Vector3.up * .7f;
                    var eye = mid + Vector3.Cross(Vector3.up, to.normalized) * 2.2f + to.normalized * .8f + Vector3.up * .3f;
                    // Keep her running while the picture is taken.
                    var picture = CaptureBeside(shots + "0_chase_beside", eye, mid);
                    while (picture.MoveNext())
                    {
                        to = Vector3.ProjectOnPlane(pawn.transform.position - hunt.Position, Vector3.up);
                        if (to.magnitude > reach) hunt.TestSteer(new Vector2(0f, 1f), Quaternion.LookRotation(to).eulerAngles.y);
                        yield return picture.Current;
                    }
                    continue;
                }
                yield return null;
            }
            var last = Vector3.ProjectOnPlane(pawn.transform.position - hunt.Position, Vector3.up);
            if (last.sqrMagnitude > 1e-4f) hunt.TestSteer(Vector2.zero, Quaternion.LookRotation(last).eulerAngles.y);
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
        }

        // ---- hider: this player is her ----

        private IEnumerator Hider()
        {
            var manager = NetworkManager.Singleton;
            yield return Until(() => manager && manager.IsListening && manager.LocalClient != null && manager.LocalClient.PlayerObject &&
                manager.LocalClient.PlayerObject.GetComponent<NetworkHider>(), 30f);
            var mine = manager && manager.LocalClient != null && manager.LocalClient.PlayerObject
                ? manager.LocalClient.PlayerObject.GetComponent<NetworkHider>() : null;
            if (!mine || !session.Hunt)
            {
                Quit("Not playing her (start with -hakoMode hider).");
                yield break;
            }
            var rules = session.Rules;
            var hunt = session.Hunt;
            int me = checked((int)manager.LocalClientId);
            // An explorer may join (a second window, -hakoMode client -hakoHunt victim).
            NetworkPlayer Explorer() => FindObjectsByType<NetworkPlayer>(FindObjectsSortMode.None).Where(pawn => pawn.IsSpawned && !pawn.Taken)
                .OrderBy(pawn => pawn.OwnerClientId).FirstOrDefault();
            int expected = int.TryParse(LocalSession.Argument("-hakoHuntExplorers"), out int asked) ? asked : 1;
            yield return Until(() => FindObjectsByType<NetworkPlayer>(FindObjectsSortMode.None).Length >= expected,
                LocalSession.Argument("-hakoHuntAlone") != "" ? 0f : 60f);
            Debug.Log("[HuntShots] explorers " + FindObjectsByType<NetworkPlayer>(FindObjectsSortMode.None).Length);
            yield return Wait(2.5f);
            yield return Capture("h000_hidden");
            rules.GainEnergy(70);
            yield return Wait(.7f);
            yield return Capture("h010_ready");

            // An ordinary hunt and the way back.
            rules.Hunt.CooldownSeconds = 8;
            Debug.Log("[HuntShots] hunt started: " + hunt.StartHunt(me));
            yield return Wait(.35f);
            yield return Capture("h020_coming_out");
            yield return Wait(.6f);
            yield return Capture("h021_coming_out");
            yield return Until(() => rules.Phase == HuntPhase.Hunting, 4f);
            yield return Wait(.4f);
            yield return Capture("h030_out");
            hunt.TestDriven = true;
            for (float t = 0f; t < .7f; t += Time.deltaTime)
            {
                hunt.TestSteer(new Vector2(0f, 1f), HerYaw(hunt));
                yield return null;
            }
            yield return Capture("h031_running");
            hunt.TestSteer(Vector2.zero, HerYaw(hunt));
            Debug.Log("[HuntShots] whiff");
            hunt.Grab();
            yield return Wait(.25f);
            yield return Capture("h032_whiff");
            yield return Wait(1f);
            Debug.Log("[HuntShots] back in: " + hunt.Return() + ", energy " + rules.Energy.ToString("F1", CultureInfo.InvariantCulture));
            yield return Until(() => rules.Phase == HuntPhase.Hidden, 8f);   // the walk back and the climb in (2026-12-04)
            yield return Wait(.8f);
            yield return Capture("h040_back_cooling");

            // The final hunt, as the lit fire starts it.
            typeof(MatchRules).GetMethod("BeginFinalHunt", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(rules, null);
            yield return Wait(.5f);
            yield return Capture("h050_final_coming_out");
            yield return Until(() => rules.Phase == HuntPhase.Hunting, 4f);
            yield return Wait(.5f);
            var explorer = Explorer();
            if (!explorer)
            {
                yield return Capture("h051_final_out");
                Quit("saved in " + folder + " (no explorer joined)");
                yield break;
            }
            // Look at them from where she is: through whatever is between.
            LookAt(mine, hunt, explorer.transform.position + Vector3.up * 1.1f);
            yield return Wait(.4f);
            yield return Capture("h051_final_seen_through_walls");
            // Then from a few metres, on the side where nothing stands between them, and run them down.
            var around = explorer.transform.position + Vector3.up * .6f;
            var inward = Vector3.forward;
            float open = -1f;
            for (int i = 0; i < 12; i++)
            {
                var way = Quaternion.Euler(0f, i * 30f, 0f) * Vector3.forward;
                float clear = Physics.SphereCast(around, .3f, way, out var wall, 5.5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                    ? wall.distance : 5.5f;
                if (clear <= open) continue;
                open = clear;
                inward = way;
            }
            var from = explorer.transform.position + inward * Mathf.Clamp(open - .3f, 1.3f, 4f);
            Debug.Log("[HuntShots] set down " + Mathf.Clamp(open - .3f, 1.3f, 4f).ToString("F1", CultureInfo.InvariantCulture) + " m from the explorer");
            hunt.TestPlace(from + Vector3.up * .1f, Quaternion.LookRotation(-inward).eulerAngles.y);
            yield return Wait(.5f);
            LookAt(mine, hunt, explorer.transform.position + Vector3.up * 1.1f);
            yield return Wait(.3f);
            yield return Capture("h060_final_near");
            var until = Time.realtimeSinceStartup + 6f;
            bool pictured = false;
            float begun = Time.realtimeSinceStartup, towards = Quaternion.LookRotation(-inward).eulerAngles.y;
            while (Time.realtimeSinceStartup < until)
            {
                var to = Vector3.ProjectOnPlane(explorer.transform.position - hunt.Position, Vector3.up);
                if (to.magnitude <= 1.05f) break;
                float facing = towards = Quaternion.LookRotation(to).eulerAngles.y;
                hunt.TestSteer(new Vector2(0f, 1f), facing);
                mine.TestHuntLook(8f, facing);
                if (!pictured && Time.realtimeSinceStartup - begun > .3f)
                {
                    pictured = true;
                    var picture = Capture("h061_final_running");
                    while (picture.MoveNext())
                    {
                        hunt.TestSteer(new Vector2(0f, 1f), facing);
                        yield return picture.Current;
                    }
                    continue;
                }
                yield return null;
            }
            // Facing them when she stops (her own camera is not Camera.main: HerYaw would turn her away).
            hunt.TestSteer(Vector2.zero, towards);
            yield return new WaitForFixedUpdate();
            yield return null;
            Debug.Log("[HuntShots] grabbing from " + Vector3.ProjectOnPlane(explorer.transform.position - hunt.Position, Vector3.up).magnitude
                .ToString("F2", CultureInfo.InvariantCulture) + " m");
            hunt.Grab();
            yield return Until(() => rules.Phase != HuntPhase.Hunting, 1f);   // the pounce reaches them (2026-12-05)
            Debug.Log("[HuntShots] grab: " + rules.Phase + ", held " + rules.Held + ", energy " + rules.Energy.ToString("F1", CultureInfo.InvariantCulture));
            double grabbed = session.ServerNow;
            foreach (float second in new[] { .6f, 2.5f, 5f, 5.85f, 6.15f, 6.6f, 7.3f, 8.2f, 9.5f })
            {
                yield return Until(() => session.ServerNow - grabbed >= second, 12f);
                yield return Capture("h07" + Mathf.RoundToInt(second * 10f).ToString("00", CultureInfo.InvariantCulture) + "_hold_her_view");
            }
            Debug.Log("[HuntShots] executions " + rules.Executions + ", ending " + rules.Ending + ", over " + session.MatchOver);
            yield return Wait(2.5f);
            yield return Capture("h090_after");
            Quit("saved in " + folder);
        }

        private static float HerYaw(HuntView hunt)
        {
            var view = Camera.main;
            return view ? view.transform.eulerAngles.y : 0f;
        }

        private static void LookAt(NetworkHider mine, HuntView hunt, Vector3 at)
        {
            var view = Camera.main;
            var eye = view ? view.transform.position : hunt.Position + Vector3.up;
            var look = Quaternion.LookRotation(at - eye).eulerAngles;
            mine.TestHuntLook(Mathf.DeltaAngle(0f, look.x), look.y);
        }

        // ---- victim: an explorer on another machine ----

        private IEnumerator Victim(bool onlooker)
        {
            yield return Until(() => Pawn(), 40f);
            var pawn = Pawn();
            if (!pawn || !session.Hunt)
            {
                Quit("No pawn (start with -hakoMode client).");
                yield break;
            }
            yield return Wait(2f);
            if (!pawn.TestLampOn) pawn.TestToggleLamp();
            var hunt = session.Hunt;
            var heldAt = pawn.transform.position;
            yield return Wait(1f);
            yield return Capture("v000_waiting");
            yield return Until(() => hunt.Final, 120f);
            yield return Wait(.3f);
            yield return Capture("v010_final_begun");
            yield return Until(() => hunt.Phase == HuntPhase.Holding, 120f);
            float started = Time.realtimeSinceStartup;
            int shot = 0;
            while (Time.realtimeSinceStartup - started < 11f)
            {
                if (onlooker && Pawn())
                {
                    // Turn to where it is happening (the body she leaves, once she has moved on).
                    if (hunt.Phase == HuntPhase.Holding) heldAt = hunt.Position;
                    var eye = Pawn().transform.position + Vector3.up * 1.5f;
                    var look = Quaternion.LookRotation(heldAt + Vector3.up * .7f - eye).eulerAngles;
                    Pawn().TestLook(Mathf.DeltaAngle(0f, look.x), look.y);
                    yield return Wait(.12f);
                }
                yield return Capture("v1" + (shot++).ToString("00") + "_" + Mathf.RoundToInt((Time.realtimeSinceStartup - started) * 10f).ToString("000", CultureInfo.InvariantCulture));
                yield return Wait(.38f);
            }
            Quit("saved in " + folder);
        }
    }
}
#endif
