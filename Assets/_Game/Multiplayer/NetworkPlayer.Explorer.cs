using HakoOnna.Art;
using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace HakoOnna.Multiplayer
{
    // The explorer model (art: ExplorerVisual, Assets/_Art/README_美术接入说明.md "探索者模型").
    // Presentation only: every client builds its own copy and drives it from data it already has
    // (replicated position, crouch scale, lamp state and angles). Rules never read it.
    public sealed partial class NetworkPlayer
    {
        // Index into ExplorerVisual.Names. Everyone may read it: the five looks are public.
        private readonly NetworkVariable<byte> character = new();
        // This explorer's own base numbers (ExplorerStats, the user, 2026-12-09), by the seat everyone can read.
        internal ExplorerStats Stats => ExplorerStats.ForSeat(character.Value);
        // What this client draws of the player. Everyone else: the whole person, standing where the pawn stands.
        // The owner: only the arms, carried by the camera like a first-person view model, so that looking down or
        // leaning into a container keeps them in the same place on screen instead of hanging off an upright body.
        private ExplorerVisual visual;
        // Owner only: an upright copy under the pawn that draws nothing but the body's shadow.
        private ExplorerVisual bodyShadow;
        // Owner only: follows the camera. Outside the pawn, so the crouch squash cannot skew the turned arms.
        private Transform view;
        // Owner only: a weak light that only the first-person arms and the flashlight model receive, standing in for
        // the beam's light coming back off the room. The beam starts 30 cm ahead of the eye (PlaceBeam), so the hand
        // holding the flashlight is behind it and would be black.
        private Light handFill;
        private Vector3 visualPosition, visualVelocity;
        private float reachWeight;
        private Vector3 reachGrip, reachSight;
        // The container this explorer is working at, for how others see them: set by the server when the search clock
        // starts, cleared when the search ends (NetworkPlayer.Search.cs). Presentation only; rules never read it.
        private readonly NetworkVariable<int> workBox = new(-1);
        private int shownWork = -1;
        // Others' view: how far the flashlight has gone from the pawn's eye down to the model's eyes (0–1). While the
        // model kneels or bends over in an action, the lamp and the hand on it go down with the head; left at standing
        // height they pulled the arm straight up over the kneeling body (look check, 2026-11-29).
        private float lampOnHead;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private int pickupsSeen;
#endif

        // URP rendering layer 1 ("Light Layer 1"): the first-person arms and flashlight, lit by handFill only.
        private const uint FirstPersonLayer = 1u << 1;
        private const float HandFillIntensity = .6f;
        // URP rendering layer 2: the owner's shadow-only body, and nothing else. A light casts a renderer's shadow
        // only when their layers overlap, so the body is taken off the default layer and every light but the owner's
        // own beam is given this one (CastOwnBody). The beam starts below and ahead of the eye (PlaceBeam): looking
        // down that is inside the chest, and the body's own outline filled the lit circle (the user, 2026-12-01).
        private const uint OwnBodyLayer = 1u << 2;

        // This light casts the local player's body shadow. Harmless on clients that have no such body.
        internal static void CastOwnBody(Light light)
        {
            var data = light.GetUniversalAdditionalLightData();
            uint lit = data.renderingLayers;
            data.shadowRenderingLayers = lit | OwnBodyLayer;
            data.customShadowLayers = true;
        }

        // How the flashlight is held (the user, 2026-11-29: the first hold looked odd; the barrel lay on an open hand
        // and teammates carried it in front of the face, over the head when they looked up). Now the left hand is
        // closed around the barrel with the thumb on top, and the beam is placed apart as before (PlaceBeam).
        // First person: low on the left in the view's frame, the model turned a little toward the middle of the screen.
        // 36 cm ahead: the arm must reach the wrist, which the hold puts some 12 cm behind and left of the barrel.
        // (At 44 with the first hold it fell 0.6 cm short on the men and 2 cm on the women; at 41 with this one, 2 and 3 cm.)
        // (34 since the art's flashlight: its origin is 2 cm further back along the barrel from the hand.)
        private static readonly Vector3 OwnLampHeld = new(-.18f, -.22f, .34f);
        private static readonly Quaternion OwnLampTilt = Quaternion.Euler(-4f, 7f, 0f);
        // Owner only: the stride, shown on the flashlight model (the beam is placed apart and does not shake): a dip
        // on each step and a little side to side, in the view's frame. lampSway fades it in with the pace.
        private float lampStride, lampSway;
        private Vector3 LampBob => StepBob(lampStride) + Breath(0f);
        private Vector3 StepBob(float stride) =>
            new Vector3(Mathf.Sin(stride) * .004f, -Mathf.Abs(Mathf.Sin(stride)) * .007f, 0f) * lampSway;
        // The user, 2026-12-03: the thing in the right hand must not hold one pose stiffly, like the flashlight. It takes
        // the same step a tenth of a step later (ExplorerHands.ViewSway), and both hands breathe: a rise and fall of
        // 2.5 mm every 4 s (the standing idle's breath), with a slow drift. 【占位】 amounts.
        private const float BreathSeconds = 4f, RightHandLag = .1f * Mathf.PI, RightHandBreath = .35f;
        private static Vector3 Breath(float phase)
        {
            float a = Time.time * (2f * Mathf.PI / BreathSeconds) + phase;
            return new Vector3(Mathf.Sin(a * .5f) * .0008f, Mathf.Sin(a) * .0025f, Mathf.Sin(a + .6f) * .001f);
        }
        // Others: the forearm swings with the view pitch about the left elbow, which stays at the ribs (below the eye,
        // in the body's level frame), so the lamp is carried in front of the belly, the forearm across it, and rises to the chest, not over
        // the head, when its holder looks up.
        private static readonly Vector3 LampElbow = new(-.08f, -.46f, .08f);
        private const float LampForearm = .22f;
        // The hand around the barrel, in the lamp's own frame (+Z along the beam): held from below, the barrel lying
        // across the palm in the crease under the knuckles, 64 degrees off the fingers, which come up over its right
        // side while the thumb lies over the top from the left. (A hold from above was tried first: in first person
        // the sleeve filled the corner and the hand hid the barrel.)
        // The user, 2026-12-01: the fingers looked odd. The barrel used to lie 42 degrees off the fingers and 9 cm
        // from the Hand bone, which sits above the wrist, 13 cm from the knuckles: it was on the heel of the hand and
        // the fingers closed into a fist in front of it. Now they are wrapped onto the barrel (ExplorerVisual.WrapHand).
        private static readonly Vector3 GripFingers = new(.789f, -.433f, .436f), GripBack = new(-.5f, -.85f, .06f);
        // Where the barrel's axis passes under the middle finger: this far along the beam from the lamp's origin, this
        // far along the fingers from the Hand bone and this far under it (palm side).
        // (The art's flashlight since 2026-12-01: the lamp's origin is the middle of the straight barrel, which runs
        // 6.9 cm either way, so the hand sits on it with the forefinger short of the flare and the thumb by the switch.)
        private const float GripAt = -.005f, GripAlong = .112f, GripUnder = .0315f;
        // The barrel where it is held (the art's flashlight, 4.1 cm across).
        internal const float LampRadius = .0205f;

        internal static Quaternion LampGrip => Quaternion.LookRotation(GripFingers, GripBack);
        // The Hand bone in the lamp's frame.
        internal static Vector3 LampWrist => Vector3.forward * GripAt - LampGrip * new Vector3(0f, -GripUnder, GripAlong);

        // UpdateEquipmentPose: the model's place for this frame, from the eye and the view rotation.
        private void PlaceLamp(Vector3 eye, Quaternion rotation)
        {
            if (IsOwner)
            {
                lampModel.SetPositionAndRotation(eye + rotation * (OwnLampHeld + LampBob), rotation * OwnLampTilt);
                return;
            }
            var elbow = LampElbow;
            elbow.y *= CurrentEyeHeight / config.EyeHeight;
            lampModel.SetPositionAndRotation(eye + Quaternion.Euler(0f, rotation.eulerAngles.y, 0f) * elbow +
                rotation * (Vector3.forward * LampForearm), rotation);
        }

        internal ExplorerVisual Visual => visual;
        internal ExplorerVisual BodyShadow => bodyShadow;

        private void InitializeVisual()
        {
            if (IsServer)
                character.Value = (byte)Mathf.Clamp(session.CharacterFor(MatchId), 0, ExplorerVisual.Names.Length - 1);
            character.OnValueChanged += RebuildVisual;
            BuildVisual();
        }

        private void ReleaseVisual()
        {
            character.OnValueChanged -= RebuildVisual;
            DestroyVisual();
        }

        private void RebuildVisual(byte previous, byte next) => BuildVisual();

        private void DestroyVisual()
        {
            UnhookMirror();
            DropWatchArms();
            if (lampModel) lampModel.SetParent(transform, false);
            if (visual) Destroy(visual.gameObject);
            if (bodyShadow) Destroy(bodyShadow.gameObject);
            if (view) Destroy(view.gameObject);
            visual = bodyShadow = null;
            view = null;
            handFill = null;
            dragIn = null;
        }

        private void BuildVisual()
        {
            DestroyVisual();
            // A dedicated server has nobody to show the model to.
            if (!NetworkManager.IsClient) return;
            string look = ExplorerVisual.Names[character.Value % ExplorerVisual.Names.Length];
            if (IsOwner)
            {
                view = new GameObject("First-person view").transform;
                visual = ExplorerVisual.Spawn(look, view);
                visual.SetFirstPerson(true, keepShadow: false);
                if (grabFace) visual.SetArmsHidden(true);
                bodyShadow = ExplorerVisual.Spawn(look, transform);
                bodyShadow.SetFirstPerson(true);
                bodyShadow.SetArmsHidden(true);
                foreach (var part in bodyShadow.GetComponentsInChildren<Renderer>(true)) part.renderingLayerMask = OwnBodyLayer;
                foreach (var light in FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (light != beam && light.shadows != LightShadows.None) CastOwnBody(light);
                foreach (var part in visual.GetComponentsInChildren<Renderer>(true)) part.renderingLayerMask |= FirstPersonLayer;
                foreach (var part in lampModel.GetComponentsInChildren<Renderer>(true)) part.renderingLayerMask |= FirstPersonLayer;
                handFill = new GameObject("Hand fill").AddComponent<Light>();
                handFill.transform.SetParent(view, false);
                handFill.transform.localPosition = new Vector3(0f, .12f, -.05f);
                handFill.type = LightType.Point;
                handFill.range = 1.2f;
                handFill.color = new Color(1f, .92f, .8f);
                handFill.shadows = LightShadows.None;
                handFill.GetUniversalAdditionalLightData().renderingLayers = FirstPersonLayer;
                handFill.enabled = false;
            }
            else
            {
                visual = ExplorerVisual.Spawn(look, transform);
                visual.SetFirstPerson(false);
            }
            // The capsule nodes stay (Body is looked up by name); the model draws the person and casts the shadow.
            body.enabled = false;
            foreach (var part in arms.GetComponentsInChildren<Renderer>(true)) part.enabled = false;
            // The flashlight hangs under the model, which cancels the pawn's crouch squash: it is not squashed either.
            lampModel.SetParent(visual.transform, false);
            visualPosition = transform.position;
            visualVelocity = Vector3.zero;
            shownWork = -1;
            lampOnHead = 0f;
            // Mirrors and still water show the whole person, not the first-person arms (NetworkPlayer.Mirror.cs).
            HookMirror();
        }

        // Update, for every pawn on every client.
        private void AnimateVisual()
        {
            float dt = Time.deltaTime;
            if (!visual || dt <= 0f) return;
            Vector3 velocity;
            bool grounded;
            if (controller && controller.enabled)
            {
                velocity = controller.velocity;
                grounded = controller.isGrounded;
            }
            else
            {
                // Clients only receive the server's position (NetworkTransform). Jumps are not replicated:
                // treat the feet as off the ground when there is no floor within 20 cm below them.
                visualVelocity = Vector3.Lerp(visualVelocity, (transform.position - visualPosition) / dt, 1f - Mathf.Exp(-12f * dt));
                velocity = visualVelocity;
                grounded = Physics.Raycast(transform.position + Vector3.up * .1f, Vector3.down, .3f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            }
            visualPosition = transform.position;
            // Looking up is positive here. Other clients know the view pitch only while the lamp is on, or while the
            // shotgun is in hand (NetworkPlayer.Hands.cs).
            float lookUp = IsOwner ? -pitch : lampOn.Value || AimShown ? -Mathf.DeltaAngle(0f, lampAngles.Value.x) : 0f;
            if (!view)
            {
                visual.Animate(velocity, IsCrouched, grounded, lookUp);
                ShowWork(velocity);
                return;
            }
            // The first-person arms keep the standing pose whatever the pawn does (the camera moves instead), like the
            // arms in a first-person game. They used to play the walk and the run: the shoulders swung away from the
            // lens with the torso while the flashlight stayed put on screen, so the left hand fell 15 cm short of it
            // walking and 21 cm running, and the barrel came out through the palm (the user, 2026-12-01). The stride
            // shows as a small bob of the flashlight instead (LampBob).
            visual.Animate(Vector3.zero, false, true, 0f);
            // On a client the owner walks on its own screen first (NetworkPlayer.Predict.cs): its shadow crouches and
            // the hands bob with that, not a round trip later with the server's position.
            bool crouched = IsCrouched;
            if (OwnMotion(dt, out var ownVelocity, out var ownCrouched, out var ownGrounded))
            {
                velocity = ownVelocity;
                crouched = ownCrouched;
                grounded = ownGrounded;
            }
            bodyShadow.Animate(velocity, crouched, grounded, lookUp);
            float pace = grounded ? new Vector2(velocity.x, velocity.z).magnitude : 0f;
            lampSway = Mathf.MoveTowards(lampSway, Mathf.Clamp01(pace / config.WalkSpeed), dt * 4f);
            lampStride = Mathf.Repeat(lampStride + (1.6f + .25f * pace) * Mathf.PI * dt, Mathf.PI * 2f);
            if (hands) hands.ViewSway = StepBob(lampStride - RightHandLag) + Breath(RightHandBreath);
        }

        // Others see the explorer work at a container for as long as the search runs: kneeling at low drawers and
        // lidded chests, reaching into cabinets and closets (the user, 2026-11-29: teammates searching and picking things
        // up must not just stand there). Walking ends any action, so the model never slides along in a kneeling pose.
        private void ShowWork(Vector3 velocity)
        {
            int box = workBox.Value;
            if (box != shownWork)
            {
                if (box >= 0 && box < session.Containers.Length) visual.HoldAction(WorkAt(session.Containers[box]));
                else if (IsCorpse(box)) visual.HoldAction(ExplorerAction.KneelWork);   // going through the yamabushi's things
                else visual.ReleaseAction();
                shownWork = box;
            }
            if (box < 0 && velocity.sqrMagnitude > WalkAway * WalkAway && visual.Acting) visual.StopAction();
            lampOnHead = Mathf.MoveTowards(lampOnHead, visual.Acting ? 1f : 0f, Time.deltaTime * LampFollowRate);
        }

        // Others' view: the eye the flashlight hangs from, the pawn's own eye moved onto the model's eyes during actions.
        private Vector3 ActingEye(Vector3 eye) =>
            visual && !view && lampOnHead > 0f ? Vector3.Lerp(eye, visual.Eyes.position, lampOnHead) : eye;

        // The Tansu's items are in its bottom drawer, and chests open at the top: both are worked kneeling.
        internal static ExplorerAction WorkAt(HakoOnna.Art.ContainerVisual container) =>
            container.transform.Find("Drawer_2/ItemAnchor") || container.transform.Find("Lid_Pivot")
                ? ExplorerAction.KneelWork : ExplorerAction.Interact;

        // Server, after a ground pickup: others see a quick kneel for the floor, the table pickup above TableHeight.
        [Rpc(SendTo.NotOwner)]
        private void PickedUpRpc(bool fromTable)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            pickupsSeen++;
#endif
            if (!visual || view) return;
            if (fromTable)
            {
                visual.PlayAction(ExplorerAction.PickUp);
                return;
            }
            visual.HoldAction(ExplorerAction.KneelWork);
            visual.ReleaseAction();
        }

        // Ground items higher than this above the feet are on a table.
        internal const float TableHeight = .35f;
        // Faster than this (m/s) ends a teammate's action on others' screens.
        private const float WalkAway = .6f;
        // The flashlight goes onto the kneeling head, and back up after the action, in a quarter of a second.
        private const float LampFollowRate = 4f;

        // LateUpdate, after the camera is placed (mouse look, inspection lean, grab) and before the lamp is
        // (the lamp hangs under the model). The arms ride with the camera, with the model's eyes on the lens.
        private void FollowCamera()
        {
            if (!view) return;
            var lens = playerCamera.transform;
            view.SetPositionAndRotation(lens.position, lens.rotation);
            visual.transform.position += lens.position - visual.Eyes.position;
        }

        // LateUpdate, after the lamp and the inspection camera are placed. ExplorerVisual has already posed the body.
        private void PlaceVisualHands()
        {
            if (handFill)
            {
                handFill.intensity = lampOn.Value && lampModel.gameObject.activeSelf ? HandFillIntensity : 0f;
                handFill.enabled = handFill.intensity > 0f;
            }
            PlaceHands(visual, IsOwner);
            // The body's shadow holds the flashlight and reaches too, from where the body stands.
            PlaceHands(bodyShadow, false);
        }

        private void PlaceHands(ExplorerVisual model, bool alongSight)
        {
            if (!model) return;
            HoldLamp(model);
            if (reachWeight <= 0f) return;
            var look = playerCamera.transform.rotation;
            var shoulder = model.RightHand.parent.parent.position;
            var grip = alongSight ? AlongSight(model, shoulder) : reachGrip;
            if (alongSight) reachSight = grip;
            var toGrip = grip - shoulder;
            if (toGrip.sqrMagnitude < 1e-6f) return;
            toGrip.Normalize();
            var back = Vector3.ProjectOnPlane(look * new Vector3(.6f, 1f, 0f), toGrip);
            if (back.sqrMagnitude < 1e-6f) back = look * Vector3.up;
            model.PlaceHand(false, grip - toGrip * ReachShort, Quaternion.LookRotation(toGrip, back),
                look * new Vector3(1f, -1f, -.5f), reachWeight);
        }

        // The left hand closed around the flashlight. Again after ExplorerHands has posed the thing in the right hand
        // (its AfterPlace, NetworkPlayer.Hands.cs): there the upper body is turned to the hands' clip, which takes the
        // left hand off the barrel (the user, 2026-12-03: the flashlight in the left hand beside a one-handed thing).
        private void HoldLamp(ExplorerVisual model)
        {
            if (!model || !lampModel || !lampModel.gameObject.activeSelf) return;
            var lamp = lampModel.rotation;
            model.PlaceHand(true, lampModel.position + lamp * LampWrist, lamp * LampGrip, lamp * new Vector3(-1f, -1f, -.5f));
            model.WrapHand(true, lampModel.position, lamp * Vector3.forward, LampRadius);
        }

        // The inspection camera stops up to about a metre short of a handle (InspectionPosition), beyond an arm's
        // reach from shoulders that ride with the camera. The first-person hand goes along the line of sight to the
        // handle instead, as far as the arm reaches, so that on screen it closes on the handle.
        private Vector3 AlongSight(ExplorerVisual model, Vector3 shoulder)
        {
            var eye = playerCamera.transform.position;
            var sight = reachGrip - eye;
            float far = sight.magnitude;
            if (far < 1e-3f) return reachGrip;
            sight /= far;
            var hand = model.RightHand;
            float reach = (Vector3.Distance(hand.parent.parent.position, hand.parent.position) +
                Vector3.Distance(hand.parent.position, hand.position)) * .97f + ReachShort;
            // The farthest point of the sight line within reach of the shoulder; the nearest one if it never comes in.
            var toShoulder = shoulder - eye;
            float along = Vector3.Dot(toShoulder, sight), miss = toShoulder.sqrMagnitude - along * along;
            float distance = miss < reach * reach ? along + Mathf.Sqrt(reach * reach - miss) : along;
            return eye + sight * Mathf.Clamp(distance, 0f, far);
        }

        // The Hand bone stops this far short of the grip, so the fingers close around it.
        internal const float ReachShort = .13f;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal Vector3 TestReachSight => reachSight;
        internal int TestWork => workBox.Value;
        internal int TestPickupsSeen => pickupsSeen;
#endif
    }
}
