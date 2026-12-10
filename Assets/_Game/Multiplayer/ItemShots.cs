#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections;
using System.IO;
using System.Linq;
using HakoOnna.Art;
using HakoOnna.Localization;
using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Development builds: -hakoItemShot <folder> starts the solo test (no 郁子) and uses the items through the same
    // server calls a player's keys make (NetworkPlayer.Items.cs): an oil lamp lit with matches, the tonic, the three
    // blades and the shotgun at their pace, the batteries, a trap, the film, and the four intel items, then the
    // sounds of a thing dropped, a door, a garden door's lock and a padlock. It saves a
    // picture at each step and writes "[ItemShots] OK / FAIL" lines to the log. What needs her out (a hit, the
    // ofuda on her, a reading that finds her) is the hunt walk's to check; here the intel items can only say
    // that she is nowhere.
    //   HakoOnna.exe -screen-fullscreen 0 -screen-width 1600 -screen-height 900 -hakoItemShot D:\shots
    internal sealed class ItemShots : MonoBehaviour
    {
        private string folder;
        private int failed;

        internal static void TryBegin(LocalSession session)
        {
            string folder = LocalSession.Argument("-hakoItemShot");
            if (folder.Length == 0 || Application.isBatchMode) return;
            var shots = new GameObject("ItemShots").AddComponent<ItemShots>();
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
            Debug.Log("[ItemShots] " + (ok ? "OK   " : "FAIL ") + what);
        }

        // A file whose name starts so was played since entry `from` of ItemFoley.Played.
        private static bool HeardSince(int from, string prefix)
        {
            for (int i = from; i < ItemFoley.Played.Count; i++)
                if (ItemFoley.Played[i].StartsWith(prefix)) return true;
            return false;
        }

        private static string HeardAfter(int from) =>
            from >= ItemFoley.Played.Count ? "nothing" : string.Join(" ", ItemFoley.Played.GetRange(from, ItemFoley.Played.Count - from));

        // Stands the pawn on `feet` looking at the point. The aim it has there.
        private static Vector3 StandAndLook(NetworkPlayer pawn, Vector3 feet, Vector3 point)
        {
            var look = Quaternion.LookRotation(point - (feet + Vector3.up * 1.5f)).eulerAngles;
            pawn.TestStandAt(feet, look.y);
            pawn.TestLook(Mathf.DeltaAngle(0f, look.x), look.y);
            return (point - pawn.TestEye).normalized;
        }

        // A hold (the left button or R kept down) left to run its whole time, as the server times it. False: refused.
        private static IEnumerator Hold(NetworkPlayer pawn, NetworkPlayer.Use what, Vector3 aim, bool[] started)
        {
            started[0] = pawn.TestBeginUse(what, aim);
            var until = Time.realtimeSinceStartup + 6f;
            while (pawn.TestUsing && Time.realtimeSinceStartup < until) yield return null;
            yield return Wait(.5f);
        }

        private IEnumerator Run(LocalSession session)
        {
            Directory.CreateDirectory(folder);
            while (!session.Ready) yield return null;
            yield return Wait(3f);
            if (!session.StartSolo("Daisuke", LocalSession.Port))
            {
                Debug.LogWarning("[ItemShots] The solo test did not start.");
                Application.Quit();
                yield break;
            }
            var until = Time.realtimeSinceStartup + 15f;
            while (!Pawn() && Time.realtimeSinceStartup < until) yield return null;
            var pawn = Pawn();
            if (!pawn)
            {
                Debug.LogWarning("[ItemShots] No pawn.");
                Application.Quit();
                yield break;
            }
            yield return Wait(2f);
            pawn.TestToggleLamp();
            var rules = session.Rules;
            var started = new bool[1];

            // ---- an oil lamp: the nearest unlit one, lit with a box of matches
            OilLampVisual lamp = null;
            float best = float.MaxValue;
            foreach (var each in OilLampVisual.All)
            {
                if (!each || each.IsLit || !each.InteractPoint) continue;
                float far = Vector3.Distance(each.InteractPoint.position, pawn.transform.position);
                if (far < best) { best = far; lamp = each; }
            }
            Check(lamp, "an unlit oil lamp to light (" + OilLampVisual.All.Count + " in the house)");
            if (lamp)
            {
                var wick = lamp.Wick ? lamp.Wick.position : lamp.transform.position;
                var aim = StandAndLook(pawn, lamp.InteractPoint.position, wick);
                yield return Wait(1f);
                yield return Capture("010_lamp_unlit");
                pawn.TestLightLamp(lamp.Id, aim);
                yield return Wait(.5f);
                Check(!lamp.IsLit, "no lamp lit without matches");
                Check(pawn.TestTakeInHand(ItemKind.Matches), "matches in the bag");
                yield return Wait(.2f);
                pawn.TestLightLamp(lamp.Id, aim);
                yield return Wait(1.5f);
                Check(lamp.IsLit && !pawn.TestHas(ItemKind.Matches), "lamp " + lamp.Id + " lit and the box of matches used up");
                yield return Capture("011_lamp_lit");
            }
            var ahead = pawn.transform.forward;

            // ---- the tonic: drunk to the end, gone from the bag
            Check(pawn.TestTakeInHand(ItemKind.Tonic), "tonic in hand");
            yield return Wait(.3f);
            yield return Hold(pawn, NetworkPlayer.Use.Tonic, ahead, started);
            Check(started[0] && !pawn.TestHas(ItemKind.Tonic), "the tonic was drunk and is gone");

            // ---- the blades: each swings once, and not again before its pace is up
            foreach (var blade in new[] { ItemKind.Kama, ItemKind.Bokken, ItemKind.Nata })
            {
                Check(pawn.TestTakeInHand(blade), blade + " in hand");
                yield return Wait(.6f);
                pawn.TestSwing(ahead);
                yield return Wait(.15f);
                yield return Capture("02" + (int)blade % 10 + "_swing_" + blade);
                yield return Wait(.8f);
            }

            // ---- the shotgun: reloaded from a box, two shots at its pace, then empty
            Check(pawn.TestTakeInHand(ItemKind.Shotgun), "shotgun in hand");
            Check(pawn.TestGive(ItemKind.ShellBox) && pawn.TestTakeInHand(ItemKind.Shotgun), "a box of shells in the bag, the shotgun back in hand");
            yield return Wait(.3f);
            Check(rules.Loaded == 0, "the shotgun starts empty");
            pawn.TestSwing(ahead);
            yield return Wait(.3f);
            Check(pawn.TestItemNote == GameText.Get("hud.gunEmpty"), "an empty shotgun says so");
            yield return Hold(pawn, NetworkPlayer.Use.Reload, ahead, started);
            Check(started[0] && rules.Loaded == rules.Items.Chambers && !pawn.TestHas(ItemKind.ShellBox),
                "reloaded: " + rules.Loaded + " in the barrels, " + rules.LooseShells + " loose, the box opened");
            pawn.TestSwing(ahead);
            pawn.TestSwing(ahead);
            yield return Wait(.1f);
            Check(rules.Loaded == rules.Items.Chambers - 1, "two shots at once fire only one");
            yield return Capture("030_shot");
            yield return Wait((float)rules.Items.ShotSeconds + .2f);
            pawn.TestSwing(ahead);
            yield return Wait(.1f);
            Check(rules.Loaded == rules.Items.Chambers - 2, "the second shot after " + rules.Items.ShotSeconds + " s");

            // ---- a trap set down ahead
            Check(pawn.TestTakeInHand(ItemKind.Trap), "trap in hand");
            yield return Wait(.3f);
            yield return Hold(pawn, NetworkPlayer.Use.Trap, ahead, started);
            yield return Wait(.3f);
            Check(started[0] && !pawn.TestHas(ItemKind.Trap) && GameObject.Find("Trap"), "the trap lies on the floor");
            var down = Quaternion.LookRotation(Vector3.down + ahead * .6f).eulerAngles;
            pawn.TestLook(Mathf.DeltaAngle(0f, down.x), pawn.transform.eulerAngles.y);
            yield return Wait(.5f);
            yield return Capture("040_trap_set");

            // ---- the camera: a roll of film into the empty camera
            Check(pawn.TestGive(ItemKind.Film) && pawn.TestTakeInHand(ItemKind.Camera), "film in the bag, the camera in hand");
            yield return Wait(.3f);
            int before = rules.Shots;
            yield return Hold(pawn, NetworkPlayer.Use.Film, ahead, started);
            Check(started[0] && before == 0 && rules.Shots == rules.Items.ShotsPerRoll && !pawn.TestHas(ItemKind.Film),
                "the film is in: " + rules.Shots + " pictures");

            // ---- the intel items: she is not in this match, so each says she is nowhere, then waits without a word,
            //      the seconds counting down on its place in the bag (the user, 2026-12-03)
            foreach (var kind in new[] { ItemKind.DipNeedle, ItemKind.BloodMirror, ItemKind.PhotoFrame, ItemKind.Kokkuri })
            {
                Check(pawn.TestTakeInHand(kind), kind + " in hand");
                yield return Wait(.4f);
                pawn.TestIntel(kind);
                yield return Wait(.4f);
                Check(pawn.TestItemNote == GameText.Get("hud.intelNothing"), kind + " finds nothing: " + pawn.TestItemNote);
                yield return Capture("05" + (int)kind % 10 + "_intel_" + kind);
                pawn.TestIntel(kind);
                yield return Wait(.4f);
                Check(pawn.TestItemNote == GameText.Get("hud.intelNothing"), kind + " says nothing while it waits: " + pawn.TestItemNote);
                Check(pawn.TestWaitOf(kind, out float left, out float span) && left > 0f && span >= 30f,
                    kind + ": its wait turns on its place in the bag (" + left.ToString("0") + " of " + span.ToString("0") + " s)");
                yield return Wait(.8f);
            }

            // ---- the batteries (last: the test hands put the flashlight away when the next thing is taken in hand): the flashlight has burned since the start, so a swap fills it; a second one right
            //      after is refused (the light is off while the battery is out, so it is still full)
            Check(pawn.TestGive(ItemKind.Batteries) && pawn.TestGive(ItemKind.Batteries) && pawn.TestTakeInHand(ItemKind.Flashlight),
                "two batteries in the bag, the flashlight in hand");
            yield return Wait(.3f);
            int id = (int)pawn.OwnerClientId;
            double charge = rules.LampCharge(id);
            yield return Hold(pawn, NetworkPlayer.Use.Battery, ahead, started);
            Check(started[0] && charge < 1 && rules.LampCharge(id) >= 1 && pawn.TestCarried(ItemKind.Batteries) == 1,
                "a battery swapped in at " + (charge * 100).ToString("0.0") + "%: full again, one battery left");
            Check(!pawn.TestHold(NetworkPlayer.Use.Battery, -1, ahead) && pawn.TestCarried(ItemKind.Batteries) == 1,
                "no second swap while the flashlight is full");

            // ---- the sounds of all that (the user, 2026-12-03: "没有声音的部分都做一下声音"; whether they sound right is
            //      for the ear)
            foreach (var file in new[] { "TorchClick", "Item_LampLight", "Item_Tonic", "Item_TrapSet", "Item_Film", "Item_Battery",
                         "Item_Needle", "Item_Mirror", "Item_Photo", "Item_Kokkuri" })
                Check(ItemFoley.Played.Contains(file), file + " heard");

            // ---- the yamabushi (rework 2.5; the user 2026-12-03): E throws what lies on him onto the floor clear of him,
            //      then his notes are read while he is looked at
            var corpse = session.Corpse;
            Check(corpse != null, "the yamabushi's body is in the Genkan");
            if (corpse != null)
            {
                // What the match put on him; a launch that places no loot gets two things for the walk.
                string onHim = "";
                foreach (var item in rules.ContainerItems(MatchRules.CorpseId)) if (item.HasValue) onHim += item.Value + " ";
                if (onHim.Length == 0)
                {
                    rules.PutInContainer(MatchRules.CorpseId, 0, ItemKind.Omamori);
                    rules.PutInContainer(MatchRules.CorpseId, 1, ItemKind.Tonic);
                    onHim = "(none placed; Omamori and Tonic put there)";
                }
                Debug.Log("[ItemShots] on the yamabushi: " + onHim);
                int onHimCount = rules.ContainerItems(MatchRules.CorpseId).Count(item => item.HasValue);
                if (!pawn.TestLampOn) pawn.TestToggleLamp();   // off since the battery swap
                StandAndLook(pawn, corpse.Stand.position, corpse.Collider.bounds.center);
                yield return Wait(.8f);
                Debug.Log("[ItemShots] aim ring on the body (needs the window focused): " + pawn.TestAimedCorpse);
                yield return Capture("060_corpse_aimed");
                var lying = new System.Collections.Generic.HashSet<GroundItem>(FindObjectsByType<GroundItem>(FindObjectsSortMode.None));
                Check(pawn.TestSpillCorpse(), "E on the body");
                yield return Wait(.15f);
                yield return Capture("061_corpse_spilling");
                yield return Wait(1f);
                var spilled = FindObjectsByType<GroundItem>(FindObjectsSortMode.None).Where(item => !lying.Contains(item)).ToList();
                Check(rules.CorpseSpilled && session.CorpseEmptied, "he is emptied, for everyone");
                Check(spilled.Count == onHimCount, onHimCount + " things on the floor");
                // Clear of him and his staff: no thing's middle under any drawn part of him or within 10 cm of it; and
                // round him, not out by the searcher's feet.
                var middle = corpse.Collider.bounds.center;
                var landed = Vector3.zero;
                foreach (var item in spilled)
                {
                    var at = item.transform.position;
                    float away = Vector2.Distance(new Vector2(at.x, at.z), new Vector2(middle.x, middle.z));
                    Debug.Log("[ItemShots] off him: " + item.Kind.Value + " at " + at.ToString("F2") + ", " +
                        away.ToString("F2") + " m from his middle");
                    Check(!session.OnCorpse(at, .1f), item.Kind.Value + " lies clear of him and his staff");
                    Check(session.OnCorpse(at, .8f), item.Kind.Value + " lies round him (within 80 cm of him or his staff)");
                    landed += at / Mathf.Max(1, spilled.Count);
                }
                Check(rules.ContainerItems(MatchRules.CorpseId).All(item => !item.HasValue), "nothing is left on him");
                Check(!rules.CanHideIn(MatchRules.CorpseId), "she can never hide in him");
                // From a step back, to see where they landed: between his lap and the things.
                var focus = corpse.Collider.bounds.center + Vector3.down * .35f;
                StandAndLook(pawn, corpse.Stand.position + (corpse.Stand.position - corpse.Collider.bounds.center).normalized * .6f,
                    spilled.Count > 0 ? Vector3.Lerp(focus, landed, .5f) : focus);
                yield return Wait(.6f);
                Check(pawn.TestReadingCorpse, "his notes are read while he is looked at");
                yield return Capture("062_corpse_spilled");
            }

            // ---- a thing dropped, the doors, the padlocks (the user, 2026-12-03: "做"; whether they sound right is for the
            //      ear): a diary put down is heard where it lands, the nearest door slid open and shut, a garden glass door
            //      yanked while locked and opened by a key, a container's padlock yanked, opened and fallen
            Check(pawn.TestTakeInHand(ItemKind.Diary), "a diary in hand");
            int heard = ItemFoley.Played.Count;
            var here = pawn.transform.position;
            for (int turn = 0; turn < 8 && pawn.TestHas(ItemKind.Diary); turn++)
            {
                pawn.TestStandAt(here, turn * 45f);
                yield return Wait(.2f);
                pawn.TestDrop();
                yield return Wait(.4f);
            }
            Check(!pawn.TestHas(ItemKind.Diary) && HeardSince(heard, "Drop_Paper_"), "the diary put down and heard landing: " +
                HeardAfter(heard));

            DoorVisual door = null;
            best = float.MaxValue;
            foreach (var each in session.Doors)
            {
                string kind = DoorFoley.KindOf(each);
                if (each.Locked || kind == "Glass" || kind == "Kura") continue;
                float far = Vector3.Distance(each.WorldOpening.center, pawn.transform.position);
                if (far < best) { best = far; door = each; }
            }
            Check(door, "a door to open and shut");
            if (door)
            {
                var frame = door.WorldOpening;
                var across = frame.size.z < frame.size.x ? Vector3.forward : Vector3.right;
                var sill = new Vector3(frame.center.x, frame.min.y + .05f, frame.center.z);
                var side = Vector3.Dot(pawn.transform.position - sill, across) >= 0f ? across : -across;
                StandAndLook(pawn, sill + side, frame.center);
                yield return Wait(.3f);
                string kind = DoorFoley.KindOf(door);
                for (int twice = 0; twice < 2; twice++)
                {
                    bool was = door.IsOpen;
                    heard = ItemFoley.Played.Count;
                    pawn.TryTestDoor(door);
                    yield return Wait(1.8f);
                    string file = (was ? "DoorClose_" : "DoorOpen_") + kind;
                    Check(door.IsOpen != was && HeardSince(heard, file), door.name + (was ? " shut: " : " opened: ") + file +
                        " (heard " + HeardAfter(heard) + ")");
                }
            }

            int glass = System.Array.FindIndex(session.Doors, d => d.name == "GlassDoor_Engawa_1");
            Check(glass >= 0, "the garden glass door GlassDoor_Engawa_1");
            if (glass >= 0)
            {
                var pane = session.Doors[glass];
                if (!pane.Locked) pane.SetLocked(true);
                heard = ItemFoley.Played.Count;
                pane.Rattle();
                yield return Wait(.5f);
                session.Tell(LocalSession.HouseEvent.DoorUnlocked, glass);
                yield return Wait(.5f);
                Check(!pane.Locked && HeardSince(heard, "DoorRattle_Glass") && HeardSince(heard, "Door_Unlock"),
                    "the garden glass door yanked, then opened by a key: " + HeardAfter(heard));
            }

            var box = session.Containers.Length > 0 ? session.Containers[0] : null;
            if (box)
            {
                box.SetLockedImmediate(true);
                heard = ItemFoley.Played.Count;
                box.RattleLock();
                yield return Wait(.6f);
                box.SetLocked(false);
                yield return Wait(2f);
                Check(HeardSince(heard, "Padlock_Rattle") && HeardSince(heard, "Padlock_Unlock") && HeardSince(heard, "Padlock_Drop"),
                    box.transform.parent.name + "'s padlock yanked, opened, fallen: " + HeardAfter(heard));
            }

            // ---- the held thing's card and the Tab map (the user, 2026-12-05, points 14, 21, 22, 34, 37): the walkie-talkie
            //      in hand (its card, keys on keycaps, its switch bottom right), then the map with the doors coloured, the
            //      player's arrow, the legend and the help line, two containers searched (blue: something left in it;
            //      green: empty), and the map panned as W / D would
            Check(pawn.TestTakeInHand(ItemKind.Radio), "a walkie-talkie in hand");
            yield return Wait(1f);
            yield return Capture("070_held_radio");
            Check(pawn.TestTakeInHand(ItemKind.MetalDetector), "the metal detector in hand");
            yield return Wait(1f);
            yield return Capture("071_held_detector");
            // Switched on (F, the detector's while it is in hand): the nearest loose key of the three kinds, marked with
            // its own bag picture on a plate (the user, 2026-12-06).
            pawn.TestToggleLamp();
            yield return Wait(1.5f);
            Check(pawn.TestDetectedKind(out var markedKind), "the detector marks the nearest key: " + markedKind);
            yield return Capture("071b_detector_on");
            for (int searched = 0; searched < 2 && searched < session.Containers.Length; searched++) pawn.RecordOpenedOnMap(searched);
            // The map is a thing the team finds (LocalSession.Loot.cs, MapAvailable): found, as when it is taken out.
            if (!session.MapAvailable) session.Tell(LocalSession.HouseEvent.MapFound);
            yield return Wait(.3f);
            pawn.ShowExplorerMap(true);
            Check(pawn.Mapping, "the Tab map open");
            yield return Wait(2f);
            yield return Capture("072_map");
            pawn.TestPanMap(new Vector3(10f, 0f, 6f));
            yield return Wait(1.5f);
            yield return Capture("073_map_panned");
            pawn.ShowExplorerMap(false);
            yield return Wait(.5f);

            Debug.Log("[ItemShots] done, " + (failed == 0 ? "all checks passed" : failed + " checks FAILED") + ", pictures in " + folder);
            Application.Quit();
        }
    }
}
#endif
