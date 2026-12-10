using System.Collections;
using System.Linq;
using HakoOnna.Art;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // What every watching screen shows when a search ends on the container she hides in.
    //   Play: she lunges out and drags the explorer in (2.4 s to the hand-over). Without a wait before it, it is the
    //     whole presentation, as it always was.
    //   Wait: the explorer has a key to press first (the user, 2026-12-04; MatchRules.OpenRescue.cs). The start of
    //     Play, held: the container comes open and she is in the dark of it, not lunging yet, and the explorer's view
    //     is fixed on it. Then either Play takes the same stage over, from its start but with the container open
    //     already, or the explorer broke free: the container slams shut and their view is their own again.
    internal static class OccupiedOpening
    {
        // When the server removes the taken explorer's pawn, counted from the grab (NetworkPlayer.RemoveWhenTaken):
        // after the lid has shut (1.7 s) and while the victim's screen is still black (1.1 s to 2.9 s), so that their
        // camera passes to SpectatorView unseen. V1.3 5.2 called this grabPresentationSeconds. The wait for a key
        // comes before the grab and is not part of it.
        internal const float HandOverSeconds = 2.4f;

        // 【占位】 The light on her face while she waits in the opened container (3 once she lunges), and how fast the
        // container slams shut when the explorer breaks free. Neither has been seen in the game yet.
        private const float WaitLight = .9f, SlamSeconds = .14f;

        // One opening of her container on one screen: the container's moving parts with where they are shut and open,
        // her model inside, the light on her face.
        internal sealed class Stage
        {
            internal readonly ContainerVisual Box;
            internal readonly HakoOnnaGhost Ghost;
            internal readonly Transform Face, Root;
            internal readonly Vector3 LungeEyes;
            internal readonly Vector3? ReferenceEye;
            internal readonly bool LowerDrawer, Chest;
            internal readonly Light FaceLight;
            internal readonly ContainerFoley Foley;
            // Wait: the grab has the stage now (Play ends it); the explorer broke free (the container slams shut).
            internal bool Taken, Slammed;
            // How far the container stands open, 0–1.
            internal float Open { get; private set; }
            internal bool Ended { get; private set; }

            private readonly Transform[] parts;
            private readonly Vector3[] closedPos, openPos;
            private readonly Quaternion[] closedRot, openRot;
            private readonly Transform bottom, hips, spine;
            private readonly Vector3 tuckedHip, raisedHip;
            private readonly (Transform leg, Quaternion rotation)[] foldedLegs;

            // Capture the authored hinge/slide endpoints, then animate locally without exposing inventory.
            internal Stage(ContainerVisual box, bool hiderInside)
            {
                Box = box;
                parts = box.GetComponentsInChildren<Transform>();
                box.SetOpenImmediate(false);
                closedPos = parts.Select(t => t.localPosition).ToArray();
                closedRot = parts.Select(t => t.localRotation).ToArray();
                box.SetOpenImmediate(true);
                openPos = parts.Select(t => t.localPosition).ToArray();
                openRot = parts.Select(t => t.localRotation).ToArray();
                Ghost = HakoOnnaGhost.Spawn(box);
                bottom = box.transform.Find("Drawer_2");
                LowerDrawer = Ghost.Kind == "Tansu" && bottom;
                if (LowerDrawer)
                {
                    var bones = Ghost.GetComponentsInChildren<Transform>();
                    hips = bones.First(b => b.name == "Hips");
                    spine = bones.First(b => b.name == "Spine");
                    // Keep the drawer pose's folded legs while the torso uses the upright reach.
                    foldedLegs = bones.Where(b => b.name.EndsWith("_UpperLeg") ||
                        b.name.EndsWith("_LowerLeg") || b.name.EndsWith("_Foot"))
                        .Select(b => (b, Quaternion.Inverse(bottom.rotation) * b.rotation)).ToArray();
                    var floor = bottom.Find("ItemAnchor").localPosition;
                    var handle = bottom.Find("Handle").localPosition;
                    float height = (handle.y - floor.y) * 2f;
                    tuckedHip = new Vector3(floor.x, floor.y + height * .29f, floor.z - .08f);
                    raisedHip = new Vector3(floor.x, floor.y + height * .57f, floor.z + .02f);
                    Ghost.AttachTo(bottom, System.Array.IndexOf(HakoOnnaGhost.Kinds, "ChaTansu"));
                }
                Pose(1f);
                Face = Ghost.Face;
                LungeEyes = Face.position;
                Root = box.transform.parent;
                // These poses were composed from the open drawer, the open lid, or the wardrobe shelf.
                // The explorer is still leaning toward the closed handle when the grab starts.
                if (LowerDrawer)
                    ReferenceEye = LungeEyes + Root.forward + Root.up * .14f;
                else if (Ghost.Kind == "YofukuTansu")
                {
                    var standingEye = Root.Find("InteractPoint").position + Root.up * 1.58f;
                    var shelf = Root.position + Root.up * .13f;
                    ReferenceEye = Vector3.MoveTowards(standingEye, shelf, .48f) - Root.up * .14f;
                }
                else if (Ghost.Kind is "Nagamochi" or "Tsuzura" or "Komebitsu")
                    ReferenceEye = Root.position + Root.up * 1.58f + Root.forward * .17f;
                Pose(0f);
                box.SetOpenImmediate(false);
                if (hiderInside)
                    foreach (var renderer in Ghost.GetComponentsInChildren<Renderer>(true))
                        renderer.enabled = false;

                FaceLight = new GameObject("Face light").AddComponent<Light>();
                FaceLight.transform.SetParent(Face, false);
                FaceLight.transform.localPosition = new Vector3(0, -.12f, .45f);
                FaceLight.transform.localRotation = Quaternion.LookRotation(new Vector3(0, .12f, -.45f));
                FaceLight.type = LightType.Spot;
                FaceLight.spotAngle = 70;
                FaceLight.innerSpotAngle = 35;
                FaceLight.range = 2;
                FaceLight.color = new Color(.82f, .88f, 1);
                FaceLight.shadows = LightShadows.None;
                FaceLight.intensity = 0;
                Chest = Ghost.Kind is "Nagamochi" or "Tsuzura" or "Komebitsu";
                Foley = box.GetComponent<ContainerFoley>();
            }

            // 0: as she hides; 1: the end of her lunge.
            internal void Pose(float reach)
            {
                Ghost.Lunge = reach;
                if (!LowerDrawer) return;
                hips.position = bottom.TransformPoint(Vector3.Lerp(tuckedHip, raisedHip, reach));
                foreach (var (leg, rotation) in foldedLegs) leg.rotation = bottom.rotation * rotation;
                // Uncurl from behind the drawer front before reaching across its lip.
                spine.rotation = Quaternion.AngleAxis(-65f * (1f - reach), bottom.right) * spine.rotation;
            }

            internal void SetOpen(float open)
            {
                Open = open;
                for (int i = 0; i < parts.Length; i++)
                {
                    if (closedPos[i] != openPos[i]) parts[i].localPosition = Vector3.Lerp(closedPos[i], openPos[i], open);
                    if (closedRot[i] != openRot[i]) parts[i].localRotation = Quaternion.Slerp(closedRot[i], openRot[i], open);
                }
            }

            // The container as it was (unless a search has it open by now), and she is gone from it.
            internal void End()
            {
                if (Ended) return;
                Ended = true;
                if (Box && !Box.IsOpen) Box.SetOpenImmediate(false);
                if (Ghost) Object.Destroy(Ghost.gameObject);
            }
        }

        // `held`: the stage Wait has kept open for this explorer (null: none, the grab came with the opening).
        internal static IEnumerator Play(ContainerVisual box, NetworkPlayer victim, bool hiderInside, Stage held = null)
        {
            var stage = held;
            if (stage == null)
            {
                box.PlayGrab();
                stage = new Stage(box, hiderInside);
            }
            else stage.Taken = true;
            // Open already while the key was awaited: it does not open a second time.
            float ajar = stage.Open;
            var ghost = stage.Ghost;
            var face = stage.Face;
            var lungeEyes = stage.LungeEyes;
            var root = stage.Root;
            // After a wait the view is fixed on her already (Wait), where the bottom drawer shows her.
            if (held == null) victim.TrackGrab(face, lungeEyes, stage.ReferenceEye, root.forward, stage.LowerDrawer);
            // Everyone else who sees it (onlookers, the dead watching nearby): she pulls the explorer in by the head,
            // through the top of a chest or the bottom drawer head first, a kneeling explorer at a chest yanked up first
            // (her lunge there ends at a standing explorer's eyes). The hider inside keeps the plain vanish at 1.1 s;
            // what she should see of it is still open (待定).
            bool dragging = !hiderInside &&
                victim.BeginDragIn(ghost, lungeEyes, stage.Chest || stage.LowerDrawer ? root.up : Vector3.zero, stage.Chest);
            var foley = stage.Foley;
            Transform shriek = null;
            bool lunged = false, blackedOut = false, closing = false;
            try
            {
                for (float t = 0; t < 1.7f && box && victim && victim.IsSpawned && !box.IsOpen; t += Time.deltaTime)
                {
                    if (!lunged && t >= .12f)
                    {
                        lunged = true;
                        shriek = foley?.Shriek(face);
                    }
                    if (!blackedOut && t >= 1.1f)
                    {
                        blackedOut = true;
                        victim.BlackOut(1.8f);
                        if (!dragging) victim.HideTaken();
                    }
                    if (!closing && t >= 1.25f)
                    {
                        closing = true;
                        foley?.Close();
                    }
                    float open = Mathf.Max(ajar, Mathf.SmoothStep(0, 1, t / .22f)) * (1 - Mathf.SmoothStep(0, 1, (t - 1.25f) / .45f));
                    stage.SetOpen(open);
                    float rise = Mathf.SmoothStep(0, 1, (t - .12f) / .24f);
                    stage.Pose(rise * (1 - Mathf.SmoothStep(0, 1, (t - 1.1f) / .3f)));
                    victim.SetGrabPull(rise, held == null ? Mathf.SmoothStep(0, 1, t / .12f) : 1f);
                    // The head goes with her face as she lunges; the body follows it in as she pulls back (1.15–1.45 s).
                    if (dragging) victim.DragIn(rise, Mathf.SmoothStep(0, 1, (t - 1.15f) / .3f));
                    // From the dim of the wait to the full light before she lunges.
                    stage.FaceLight.intensity = (held == null ? 3f : Mathf.Lerp(WaitLight, 3f, Mathf.SmoothStep(0, 1, t / .12f))) * open;
                    yield return null;
                }
            }
            finally
            {
                if (victim) victim.ReleaseGrabFace(face);
                if (victim && dragging) victim.EndDragIn();
                if (shriek) shriek.SetParent(null, true);
                stage.End();
            }
        }

        // The explorer has a key to press (the user, 2026-12-04). The container comes open as in Play and stays so,
        // with her in it as she hides; the explorer's view is held as Play holds it at its start (no keys of the pawn
        // are read meanwhile, NetworkPlayer.ReadOwnerInput). It ends when the grab takes the stage (Play goes on with
        // it), when the explorer broke free (the container slams shut, with its own closing sound), or by itself: the
        // explorer gone, the container opened by a search after all (she left it: the final hunt), `most` seconds
        // without word.
        internal static IEnumerator Wait(Stage stage, NetworkPlayer victim, float most)
        {
            var box = stage.Box;
            victim.TrackGrab(stage.Face, stage.LungeEyes, stage.ReferenceEye, stage.Root.forward, stage.LowerDrawer);
            for (float t = 0; t < most && !stage.Taken && !stage.Slammed && box && victim && victim.IsSpawned && !box.IsOpen; t += Time.deltaTime)
            {
                stage.SetOpen(Mathf.SmoothStep(0, 1, t / .22f));
                stage.Pose(0f);
                victim.SetGrabPull(0f, Mathf.SmoothStep(0, 1, t / .12f));
                stage.FaceLight.intensity = WaitLight * stage.Open;
                yield return null;
            }
            if (stage.Taken) yield break;
            if (stage.Slammed && box && !box.IsOpen)
            {
                stage.Foley?.Close();
                float from = stage.Open;
                for (float t = 0; t < SlamSeconds && box && !box.IsOpen; t += Time.deltaTime)
                {
                    stage.SetOpen(from * (1 - t / SlamSeconds));
                    stage.Pose(0f);
                    stage.FaceLight.intensity = WaitLight * stage.Open;
                    yield return null;
                }
            }
            if (victim) victim.EndPeek(stage);
            stage.End();
        }
    }
}
