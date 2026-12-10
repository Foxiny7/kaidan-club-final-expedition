#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections;
using System.IO;
using HakoOnna.Art;
using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace HakoOnna.Multiplayer
{
    // Development builds: -hakoHandsShot <folder> starts the solo test, puts each thing that is held in the hands in
    // turn (NetworkPlayer.Hands.cs), uses it through the same server calls the keys make, and saves the player's own
    // view and the same moment from beside, then quits. "[HandsShots] OK / FAIL" lines go to the log, among them that
    // the weapons' sounds were played (NetworkPlayer.WeaponSounds.cs; whether they sound right is for the ear).
    // From beside it is the owner's upright copy, shown for those frames: the hands on it run exactly as on everyone
    // else's copy of this player (ExplorerHands with no View). A light rides with that camera; the player's view has
    // none added.
    //   HakoOnna.exe -screen-fullscreen 0 -screen-width 1600 -screen-height 900 -hakoHandsShot D:\shots
    internal sealed class HandsShots : MonoBehaviour
    {
        private string folder;
        private int failed;
        private Camera beside;
        private NetworkPlayer pawn;
        private Renderer[] shownParts;
        private uint[] shownMasks;
        private ShadowCastingMode[] shownModes;
        private bool[] shownEnabled, shownOff;
        private Renderer[] armsParts;
        private Light handLight;

        internal static void TryBegin(LocalSession session)
        {
            string folder = LocalSession.Argument("-hakoHandsShot");
            if (folder.Length == 0 || Application.isBatchMode) return;
            var shots = new GameObject("HandsShots").AddComponent<HandsShots>();
            DontDestroyOnLoad(shots.gameObject);
            shots.folder = folder;
            shots.StartCoroutine(shots.Run(session));
        }

        private static IEnumerator Wait(float seconds)
        {
            var until = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < until) yield return null;
        }

        private void Check(bool ok, string what)
        {
            if (!ok) failed++;
            Debug.Log("[HandsShots] " + (ok ? "OK   " : "FAIL ") + what);
        }

        // The player's own view, as the game draws it; then the same with a light on the hands only (name_fl): with the
        // flashlight put away for the thing in hand there is nothing else to see the hands by at night. That light is a
        // suggestion shown for comparison (the one the flashlight already brings, NetworkPlayer.Explorer.cs handFill);
        // the game has none.
        private IEnumerator Capture(string name)
        {
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, name + ".png"));
            yield return null;
            if (!name.EndsWith("_fp")) yield break;
            HandLight(true);
            yield return null;
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, name.Substring(0, name.Length - 3) + "_fl.png"));
            yield return null;
            HandLight(false);
        }

        private void HandLight(bool on)
        {
            if (!handLight)
            {
                // Where the flashlight's fill for the hands hangs (NetworkPlayer.Explorer.cs).
                var eye = pawn.TestView;
                if (!eye) return;
                handLight = new GameObject("HandsShots hand light").AddComponent<Light>();
                handLight.transform.SetParent(eye, false);
                handLight.transform.localPosition = new Vector3(0f, .12f, -.05f);
                handLight.type = LightType.Point;
                handLight.range = 1.2f;
                handLight.intensity = .6f;
                handLight.color = new Color(1f, .92f, .8f);
                handLight.shadows = LightShadows.None;
                // URP rendering layer 1: the first-person arms and what they hold, nothing else.
                handLight.GetUniversalAdditionalLightData().renderingLayers = 1u << 1;
            }
            handLight.enabled = on;
        }

        // From beside: front-right of the player (the side of the hand things are held in), chest high, looking at the
        // hands.
        private IEnumerator CaptureBeside(string name, float side = 1f, float ahead = 1.15f)
        {
            if (!beside)
            {
                beside = new GameObject("HandsShots camera", typeof(Camera)).GetComponent<Camera>();
                DontDestroyOnLoad(beside.gameObject);
                if (Camera.main) beside.CopyFrom(Camera.main);
                beside.depth = 70;
                beside.fieldOfView = 45f;
                beside.nearClipPlane = .05f;
                beside.rect = new Rect(0, 0, 1, 1);
                beside.targetTexture = null;
                beside.GetUniversalAdditionalCameraData().renderPostProcessing = true;
                var lamp = new GameObject("HandsShots light").AddComponent<Light>();
                lamp.transform.SetParent(beside.transform, false);
                lamp.transform.localPosition = new Vector3(.4f, .5f, 0f);
                lamp.type = LightType.Point;
                lamp.range = 8f;
                lamp.intensity = 2.4f;
                lamp.color = new Color(.85f, .88f, 1f);
                lamp.shadows = LightShadows.None;
            }
            var body = pawn.transform;
            var chest = body.position + Vector3.up * 1.15f;
            var eye = chest + body.forward * ahead + body.right * (side * 1.1f) + Vector3.up * .15f;
            beside.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(chest + body.forward * .25f - eye, Vector3.up));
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

        // The owner's upright copy only casts a shadow (NetworkPlayer.Explorer.cs). For the pictures from beside it is
        // drawn, with what is in its hands and on its back, and put back as it was after; the first-person arms, which
        // hang from the player's eye, are left out of those pictures (as in a mirror, NetworkPlayer.Mirror.cs).
        private void ShowOwnBody(bool shown)
        {
            var staged = pawn.BodyShadow;
            if (!staged) return;
            if (pawn.Visual)
            {
                if (shown) armsParts = pawn.Visual.GetComponentsInChildren<Renderer>(true);
                foreach (var part in armsParts ?? new Renderer[0]) if (part) part.forceRenderingOff = shown;
                if (!shown) armsParts = null;
            }
            if (shown)
            {
                // As they are now, before SetFirstPerson(false) changes them: put back exactly so afterwards (taken
                // after it, the upright copy stayed drawn in the player's own view from then on).
                var parts = new System.Collections.Generic.List<Renderer>(staged.GetComponentsInChildren<Renderer>(true));
                var hands = pawn.TestShadowHands;
                if (hands && hands.Item) parts.AddRange(hands.Item.GetComponentsInChildren<Renderer>(true));
                shownParts = parts.ToArray();
                shownMasks = System.Array.ConvertAll(shownParts, part => part.renderingLayerMask);
                shownModes = System.Array.ConvertAll(shownParts, part => part.shadowCastingMode);
                shownEnabled = System.Array.ConvertAll(shownParts, part => part.enabled);
                shownOff = System.Array.ConvertAll(shownParts, part => part.forceRenderingOff);
                staged.SetFirstPerson(false);
                foreach (var part in shownParts)
                {
                    // The thing in hand's glass and photo: not drawn on the shadow copy at all (ExplorerHands.Dress).
                    part.forceRenderingOff = false;
                    part.renderingLayerMask = 1;
                    if (part.shadowCastingMode == ShadowCastingMode.ShadowsOnly) part.shadowCastingMode = ShadowCastingMode.On;
                }
                return;
            }
            staged.SetFirstPerson(true);
            staged.SetArmsHidden(true);
            for (int i = 0; shownParts != null && i < shownParts.Length; i++)
            {
                if (!shownParts[i]) continue;
                shownParts[i].renderingLayerMask = shownMasks[i];
                shownParts[i].shadowCastingMode = shownModes[i];
                shownParts[i].enabled = shownEnabled[i];
                shownParts[i].forceRenderingOff = shownOff[i];
            }
            shownParts = null;
        }

        private static NetworkPlayer Pawn()
        {
            var manager = NetworkManager.Singleton;
            var player = manager && manager.IsListening && manager.LocalClient != null ? manager.LocalClient.PlayerObject : null;
            return player ? player.GetComponent<NetworkPlayer>() : null;
        }

        private Vector3 Ahead => pawn.transform.forward;

        // How far the left hand is from where it grips the flashlight (NetworkPlayer.Explorer.cs HoldLamp).
        private float LampGap(ExplorerVisual model) => !model || !pawn.TestLamp ? 1f :
            Vector3.Distance(model.LeftHand.position, pawn.TestLamp.position + pawn.TestLamp.rotation * NetworkPlayer.LampWrist);

        // How many times this copy has played the weapon sound `file` (NetworkPlayer.WeaponSounds.cs).
        private int Heard(string file) => pawn.TestWeaponSounds.FindAll(name => name == file).Count;

        // In hand on both copies, as the catalog names it.
        private void CheckHeld(ItemKind kind)
        {
            string id = GroundItem.Model(kind);
            var hands = pawn.TestHands;
            var shadow = pawn.TestShadowHands;
            Check(((pawn.TestHandsShown & 255) - 1) == (int)kind, kind + ": the server shows it in hand");
            Check(hands && hands.Holding == id && hands.Item, kind + ": in the first-person hand (" + (hands ? hands.Holding : "no hands") + ")");
            Check(shadow && shadow.Holding == id && shadow.Item, kind + ": in the upright copy's hand, as others see it");
            Check(hands && shadow && pawn.TestMirrorHolds(hands.Item, false) && pawn.TestMirrorHolds(shadow.Item, true),
                kind + ": in one's own reflection on the body's hand, not the arms'");
            // The user, 2026-12-03: the photo frame's picture hung in the air in front of the face. The upright copy's
            // thing must cast a shadow and nothing else in one's own view.
            bool unseen = shadow && shadow.Item;
            if (unseen)
                foreach (var part in shadow.Item.GetComponentsInChildren<Renderer>(true))
                    unseen &= part.forceRenderingOff || part.shadowCastingMode == ShadowCastingMode.ShadowsOnly;
            Check(unseen, kind + ": the upright copy's one is only a shadow in one's own view (nothing floats)");
        }

        private IEnumerator Held(ItemKind kind, string tag)
        {
            Check(pawn.TestTakeInHand(kind), kind + ": put in the bag and selected");
            yield return Wait(1f);
            CheckHeld(kind);
            yield return Capture(tag + "_fp");
            yield return CaptureBeside(tag + "_tp");
        }

        private IEnumerator Run(LocalSession session)
        {
            Directory.CreateDirectory(folder);
            while (!session.Ready) yield return null;
            yield return Wait(3f);
            if (!session.StartSolo("Kenji", LocalSession.Port))
            {
                Debug.LogWarning("[HandsShots] The solo test did not start.");
                Application.Quit();
                yield break;
            }
            var until = Time.realtimeSinceStartup + 15f;
            while (!Pawn() && Time.realtimeSinceStartup < until) yield return null;
            pawn = Pawn();
            if (!pawn)
            {
                Debug.LogWarning("[HandsShots] No pawn.");
                Application.Quit();
                yield break;
            }
            yield return Wait(2.5f);
            pawn.TestLook(8f, pawn.transform.eulerAngles.y);
            yield return Wait(.5f);

            // ---- held up to the eyes (拿法 4): the dip needle, the blood mirror, her photo frame
            var intel = new[] { (ItemKind.DipNeedle, 2), (ItemKind.BloodMirror, 2), (ItemKind.PhotoFrame, 3) };
            int n = 10;
            foreach (var (kind, value) in intel)
            {
                string tag = n.ToString("000") + "_" + kind;
                yield return Held(kind, tag + "_held");
                // What the server sends after a use (HandsActRpc Raise to all, IntelReplyRpc to the owner), with a
                // reading forced so the needle, the blood and the picture show (the solo test has nobody hiding).
                pawn.TestShowIntel(kind, value);
                yield return Wait(1.8f);
                Check(pawn.TestHands.Raised && pawn.TestShadowHands.Raised, kind + ": held up on both copies");
                yield return Capture(tag + "_raised_fp");
                yield return CaptureBeside(tag + "_raised_tp");
                yield return Wait(2f);
                Check(!pawn.TestHands.Raised, kind + ": lowered again after the use");
                n += 10;
            }

            // ---- the tonic (5): drunk, through the hold the left button starts
            yield return Held(ItemKind.Tonic, "040_Tonic_held");
            Check(pawn.TestHold(NetworkPlayer.Use.Tonic, -1, Ahead), "Tonic: the server takes the drink");
            yield return Wait(.55f);
            Check(pawn.TestHands.Busy, "Tonic: the drink plays");
            yield return Capture("040_Tonic_drink_fp");
            yield return CaptureBeside("040_Tonic_drink_tp");
            yield return Wait(1.5f);

            // ---- the talisman (6): pushed out, as onto a container or at her
            yield return Held(ItemKind.Ofuda, "050_Ofuda_held");
            pawn.TestPlayHands(NetworkPlayer.HandsAct.Use);
            yield return Wait(.22f);
            Check(pawn.TestHands.Busy && pawn.TestShadowHands.Busy, "Ofuda: the push plays on both copies");
            yield return Capture("050_Ofuda_push_fp");
            yield return CaptureBeside("050_Ofuda_push_tp");
            yield return Wait(.8f);
            yield return Held(ItemKind.Omamori, "055_Omamori_held");

            // ---- the metal detector (1): low and sweeping
            yield return Held(ItemKind.MetalDetector, "060_MetalDetector_held");

            // ---- the blades (8): a swing each, through the swing the left button sends
            n = 70;
            foreach (var kind in new[] { ItemKind.Nata, ItemKind.Kama, ItemKind.Bokken })
            {
                string tag = n.ToString("000") + "_" + kind;
                yield return Held(kind, tag + "_held");
                int swished = Heard("Weapon_" + kind);
                pawn.TestSwing(Ahead);
                yield return Wait(.35f);
                Check(pawn.TestHands.Busy && pawn.TestShadowHands.Busy, kind + ": the swing plays on both copies");
                Check(pawn.TestWaitOf(kind, out float swingLeft, out float swingSpan) && swingLeft > 0f,
                    kind + ": the wait for the next swing turns on its place in the bag (" + swingLeft.ToString("0.00") + " of " + swingSpan.ToString("0.00") + " s)");
                yield return Capture(tag + "_swing_fp");
                yield return CaptureBeside(tag + "_swing_tp");
                yield return Wait(1.6f);
                Check(Heard("Weapon_" + kind) == swished + 1, kind + ": its swish heard once");
                n += 10;
            }

            // ---- the shotgun (9): found empty, reloaded from a box, fired
            yield return Held(ItemKind.Shotgun, "100_Shotgun_held");
            pawn.TestSwing(Ahead);
            yield return Wait(.5f);
            Check(Heard("Weapon_Empty") == 1 && Heard("Weapon_Shot") == 0, "Shotgun: found empty, the trigger only clicks");
            Check(pawn.TestGive(ItemKind.ShellBox), "Shotgun: a box of shells in the bag");
            Check(pawn.TestTakeInHand(ItemKind.Shotgun), "Shotgun: back in hand");
            yield return Wait(.8f);
            // One press of R, left to run its whole time as the server times it; the trigger pulled halfway does
            // nothing (the user, 2026-12-03: no shot before the reload's animation is over).
            Check(pawn.TestBeginUse(NetworkPlayer.Use.Reload, Ahead), "Shotgun: the server takes the reload");
            yield return Wait(.9f);
            Check(pawn.TestHands.Busy && pawn.TestUsing, "Shotgun: the reload plays");
            Check(pawn.TestWaitOf(ItemKind.Shotgun, out float reloadLeft, out float reloadSpan) && reloadLeft > 0f && reloadSpan > 1f,
                "Shotgun: the reload's wait turns on its place in the bag (" + reloadLeft.ToString("0.00") + " of " + reloadSpan.ToString("0.00") + " s)");
            pawn.TestSwing(Ahead);
            yield return Capture("100_Shotgun_reload_fp");
            yield return CaptureBeside("100_Shotgun_reload_tp");
            yield return Wait(1.6f);
            var rules = session.Rules;
            Check(!pawn.TestUsing && Heard("Weapon_Shot") == 0 && Heard("Weapon_Empty") == 1 && rules.Loaded == rules.Items.Chambers,
                "Shotgun: the trigger pulled during the reload does nothing (" + rules.Loaded + " loaded after it)");
            Check(Heard("Weapon_Open") == 1 && Heard("Weapon_Shell") == 2 && Heard("Weapon_Close") == 1,
                "Shotgun: the reload heard: opened, two shells, shut (" + Heard("Weapon_Shell") + " shells)");
            pawn.TestSwing(Ahead);
            yield return Wait(.12f);
            Check(pawn.TestHands.Raised, "Shotgun: up at the shoulder for the shot");
            yield return Wait(.25f);
            yield return Capture("100_Shotgun_shot_fp");
            yield return CaptureBeside("100_Shotgun_shot_tp");
            yield return Wait(1.6f);
            Check(Heard("Weapon_Shot") == 1, "Shotgun: the shot heard");

            // ---- nothing in hand (0): the thermometer; then the bags and the remains bundle worn on the back
            Check(pawn.TestTakeInHand(ItemKind.Thermometer), "Thermometer: selected");
            yield return Wait(1f);
            var hands = pawn.TestHands;
            Check(hands && hands.Holding == null && !hands.Item, "Thermometer: nothing in the hands");
            Check(pawn.TestGive(ItemKind.Bag) && pawn.TestGive(ItemKind.Bag) && pawn.TestGive(ItemKind.Remains), "two bags and the remains bundle given");
            yield return Wait(1f);
            var carry = pawn.TestCarry;
            Check(carry && carry.Bags == 2 && carry.Remains, "two bags and the remains bundle worn (" + (carry ? carry.Bags + ", " + carry.Remains : "no carry") + ")");
            Check(pawn.TestMirrorHolds(pawn.BodyShadow.transform, true), "the bags and the bundle in one's own reflection");
            yield return CaptureBeside("110_carry_back_tp", -1f, -1.2f);
            yield return CaptureBeside("110_carry_front_tp");

            // ---- the flashlight (the user, 2026-12-03): switched on F, held in the left hand beside a one-handed thing in
            //      the right, the shotgun too (the user, 2026-12-04: “现在单手使用猎枪，左手也可以用手电筒”; it used to be
            //      put out by the shotgun); its charge, and the radio's, on their places in the bag
            Check(pawn.TestTakeInHand(ItemKind.Nata), "Flashlight: the machete in the right hand");
            int clicks = ItemFoley.Played.FindAll(name => name == "TorchClick").Count;
            if (!pawn.TestLampOn) pawn.TestToggleLamp();
            yield return Wait(1f);
            Check(pawn.TestLampOn && pawn.TestLamp && pawn.TestLamp.gameObject.activeSelf, "Flashlight: on beside the machete");
            Check(ItemFoley.Played.FindAll(name => name == "TorchClick").Count == clicks + 1, "Flashlight: its switch heard");
            Check(LampGap(pawn.Visual) < .03f && LampGap(pawn.BodyShadow) < .03f, "Flashlight: in the left hand on both copies (" +
                LampGap(pawn.Visual).ToString("0.000") + ", " + LampGap(pawn.BodyShadow).ToString("0.000") + " m from the grip)");
            float charge = pawn.TestChargeOf(ItemKind.Flashlight);
            Check(charge > 0f && charge <= 1f && pawn.TestChargeOf(ItemKind.Nata) < 0f,
                "Flashlight: its charge on its place in the bag (" + (charge * 100f).ToString("0") + "%), none on the machete");
            yield return Capture("120_Flashlight_Nata_fp");
            yield return CaptureBeside("120_Flashlight_Nata_tp", -1f);
            // (Given this way, the radio is taken in hand too.)
            Check(pawn.TestGive(ItemKind.Radio), "Radio: in the bag");
            yield return Wait(.5f);
            Check(pawn.TestChargeOf(ItemKind.Radio) >= .99f, "Radio: its charge on its place in the bag (" +
                (pawn.TestChargeOf(ItemKind.Radio) * 100f).ToString("0") + "%)");
            Check(pawn.TestTakeInHand(ItemKind.Shotgun), "Flashlight: the shotgun in hand");
            yield return Wait(.6f);
            Check(pawn.TestLampOn && pawn.TestLamp.gameObject.activeSelf, "Flashlight: still on with the shotgun in hand");
            pawn.TestToggleLamp();
            yield return Wait(.5f);
            Check(!pawn.TestLampOn, "Flashlight: F switches it off while the shotgun is held");
            pawn.TestToggleLamp();
            yield return Wait(.5f);
            Check(pawn.TestLampOn && pawn.TestLamp.gameObject.activeSelf, "Flashlight: and on again");
            yield return Capture("130_Flashlight_Shotgun_fp");

            // ---- the sounds of the things used above (the user, 2026-12-03: "没有声音的部分都做一下声音"; whether they
            //      sound right is for the ear)
            foreach (var file in new[] { "Item_Needle", "Item_Mirror", "Item_Photo", "Item_Tonic", "Ofuda_Stick" })
                Check(ItemFoley.Played.Contains(file), file + ": heard");

            Debug.Log("[HandsShots] " + (failed == 0 ? "ALL OK" : failed + " FAILED"));
            yield return Wait(.5f);
            Application.Quit();
        }
    }
}
#endif
