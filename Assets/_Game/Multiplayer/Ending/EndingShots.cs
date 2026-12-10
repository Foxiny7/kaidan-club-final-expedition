#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Development builds: -hakoEndingShot <folder> -hakoEnding <Escape|Seal|Burn|Kill|Taken> starts the solo test
    // (alone, no ghost, a real match's locks, things and keys), saves a picture of the first moment of play and of an
    // opened container, ends the match that way, saves a picture of the ending every half second and one of the results
    // page, and quits. Escape goes the real way: the gate key is put in the bag, the gate unlocked, and the explorer
    // set down beyond its line. Run it in a window, for example
    //   HakoOnna.exe -screen-fullscreen 0 -screen-width 1600 -screen-height 900 -hakoEndingShot D:\shots -hakoEnding Seal
    internal sealed class EndingShots : MonoBehaviour
    {
        internal static void TryBegin(LocalSession session)
        {
            string folder = LocalSession.Argument("-hakoEndingShot");
            if (folder.Length == 0 || Application.isBatchMode) return;
            var shots = new GameObject("EndingShots").AddComponent<EndingShots>();
            DontDestroyOnLoad(shots.gameObject);
            shots.StartCoroutine(shots.Run(session, folder));
        }

        private static IEnumerator Wait(float seconds)
        {
            var until = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < until) yield return null;
        }

        private static IEnumerator Capture(string folder, string name)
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

        private IEnumerator Run(LocalSession session, string folder)
        {
            Directory.CreateDirectory(folder);
            string ending = LocalSession.Argument("-hakoEnding");
            while (!session.Ready) yield return null;
            yield return Wait(3f);
            if (!session.StartSolo("Kenji", LocalSession.Port))
            {
                Debug.LogWarning("[EndingShots] The solo test did not start.");
                Application.Quit();
                yield break;
            }
            var until = Time.realtimeSinceStartup + 15f;
            while (!Pawn() && Time.realtimeSinceStartup < until) yield return null;
            var pawn = Pawn();
            if (!pawn)
            {
                Debug.LogWarning("[EndingShots] No pawn.");
                Application.Quit();
                yield break;
            }
            yield return Wait(2f);
            pawn.TestToggleLamp();
            yield return Wait(.5f);
            yield return Capture(folder, "000_play");
            Debug.Log("[EndingShots] locked containers " + session.Containers.Count(box => box.IsLocked) + " of " +
                session.Containers.Length + ", locked doors " + session.Doors.Count(door => door.Locked) + ", keys out " +
                FindObjectsByType<GroundItem>(FindObjectsSortMode.None).Length);

            // An unlocked container with the most things in it, opened the way a held E opens it.
            int box = Enumerable.Range(0, session.Containers.Length).Where(id => !session.Rules.IsLocked(id))
                .OrderByDescending(id => session.Rules.ContainerItems(id).Count(item => item.HasValue)).FirstOrDefault();
            var marker = session.Containers[box].transform.parent.Find("InteractPoint");
            if (marker)
            {
                pawn.TestStandAt(marker.position + marker.forward * .22f, Quaternion.LookRotation(-marker.forward).eulerAngles.y);
                yield return Wait(.6f);
                bool began = pawn.TestBeginInspection(session.Containers[box], box);
                Debug.Log("[EndingShots] container " + session.Containers[box].transform.parent.name + ": " +
                    string.Join(", ", session.Rules.ContainerItems(box).Where(item => item.HasValue).Select(item => item.Value)) +
                    (began ? "" : " (the search did not begin)"));
                yield return Wait(4.5f);
                yield return Capture(folder, "010_container");
                pawn.TestEndInspection();
                yield return Wait(.8f);
            }

            // A locked one, from in front (the padlock).
            int locked = System.Array.FindIndex(session.Containers, container => container.IsLocked);
            if (locked >= 0)
            {
                var lockedMarker = session.Containers[locked].transform.parent.Find("InteractPoint");
                if (lockedMarker)
                {
                    pawn.TestStandAt(lockedMarker.position + lockedMarker.forward * .9f, Quaternion.LookRotation(-lockedMarker.forward).eulerAngles.y);
                    pawn.TestLook(18f, Quaternion.LookRotation(-lockedMarker.forward).eulerAngles.y);
                    yield return Wait(1.2f);
                    yield return Capture(folder, "020_padlock");
                }
            }

            // A mirror and the largest water surface, as the explorer sees them (art: PlanarReflections).
            var reflections = HakoOnna.Art.PlanarReflections.Current;
            if (reflections)
            {
                Debug.Log("[EndingShots] reflecting surfaces: " + reflections.Surfaces.Count(surface => !surface.water) + " mirrors, " +
                    reflections.Surfaces.Count(surface => surface.water) + " water");
                int shot = 0, mirrors = 0, waters = 0;
                foreach (var surface in reflections.Surfaces.OrderByDescending(surface => surface.area))
                {
                    if (surface.water ? waters >= 2 : mirrors >= 3 || Mathf.Abs(surface.Normal.y) > .3f) continue;
                    // Straight on, and from one side (a mirror then shows the room, not the one looking into it).
                    bool taken = false;
                    foreach (float turn in surface.water ? new[] { 0f } : new[] { 0f, 40f })
                    {
                        var flat = surface.water ? new Vector3(.6f, 0f, .8f)
                            : Quaternion.AngleAxis(turn, Vector3.up) * Vector3.ProjectOnPlane(surface.Normal, Vector3.up).normalized;
                        var from = surface.Centre + flat * (surface.water ? Mathf.Max(2.2f, surface.radius + .8f) : 1.7f);
                        if (!Physics.Raycast(from + Vector3.up * (surface.water ? 1.5f : .3f), Vector3.down, out var floor, 4f,
                            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                        var eye = floor.point + Vector3.up * session.Config.EyeHeight;
                        // In the same room as the mirror (the back of a wall mirror faces into the wall, and 1.7 m
                        // that way is the next room or the yard), and the surface in plain view from there.
                        if (!surface.water && (session.Routes.RoomAt(floor.point) < 0 ||
                            session.Routes.RoomAt(floor.point) != session.Routes.RoomAt(surface.Centre))) continue;
                        var to = surface.Centre + surface.Normal * .08f - eye;
                        if (Physics.Raycast(eye, to.normalized, to.magnitude - .15f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) continue;
                        var look = Quaternion.LookRotation(surface.Centre - eye).eulerAngles;
                        pawn.TestStandAt(floor.point, look.y);
                        pawn.TestLook(Mathf.DeltaAngle(0f, look.x), look.y);
                        yield return Wait(1.2f);
                        yield return Capture(folder, "02" + (shot++).ToString("00") + (surface.water ? "_water" : "_mirror") +
                            "_" + surface.owner.name + (turn > 0f ? "_side" : ""));
                        taken = true;
                    }
                    if (!taken) continue;
                    if (surface.water) waters++;
                    else mirrors++;
                }
            }

            // In front of the shut gate, then the ending.
            if (session.Gate)
            {
                var gate = session.Gate;
                float toGate = Quaternion.LookRotation(gate.Outward).eulerAngles.y;
                pawn.TestStandAt(gate.Threshold - gate.Outward * 1.6f, toGate);
                pawn.TestLook(0f, toGate);
                yield return Wait(1f);
                yield return Capture(folder, "030_gate");
            }
            pawn.TestEnd(ending);
            if (ending == "Escape")
            {
                yield return Wait(3.2f);
                yield return Capture(folder, "040_gate_open");
                var gate = session.Gate;
                if (Pawn()) Pawn().TestStandAt(gate.Threshold + gate.Outward * 1.2f, Quaternion.LookRotation(gate.Outward).eulerAngles.y);
            }
            until = Time.realtimeSinceStartup + 10f;
            while (!session.MatchOver && Time.realtimeSinceStartup < until) yield return null;
            if (!session.MatchOver)
            {
                Debug.LogWarning("[EndingShots] The match did not end.");
                yield return Capture(folder, "099_not_over");
                Application.Quit();
                yield break;
            }
            float started = Time.realtimeSinceStartup, next = 0f;
            while (!ResultsScreen.Current && Time.realtimeSinceStartup - started < 20f)
            {
                float shown = Time.realtimeSinceStartup - started;
                if (shown >= next)
                {
                    yield return Capture(folder, "1" + Mathf.RoundToInt(shown * 10f).ToString("000", CultureInfo.InvariantCulture));
                    next += .5f;
                    continue;
                }
                yield return null;
            }
            yield return Wait(1.6f);
            yield return Capture(folder, "900_results");
            // Her row (MatchRules.GhostRating), which the solo test has none of: an A, two of four taken.
            if (ResultsScreen.Current)
            {
                ResultsScreen.Current.TestGhostRow("Foxiny7", 2, 4, Rating.A);
                yield return Wait(.3f);
                yield return Capture(folder, "900b_results_ghost");
            }
            // A room's two ways on (返回房间 / 离开房间), then the page once 返回房间 is pressed (LocalSession.Again.cs).
            if (ResultsScreen.Current)
            {
                ResultsScreen.Current.TestRoom = true;
                yield return Wait(.3f);
                yield return Capture(folder, "901_results_room");
                ResultsScreen.Current.TestAsk();
                yield return Wait(.3f);
                yield return Capture(folder, "902_results_waiting");
            }
            Debug.Log("[EndingShots] saved in " + folder);
            Application.Quit();
        }
    }
}
#endif
