using HakoOnna.Art;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace HakoOnna.Multiplayer
{
    // Point 16 of the second playtest (the user, 2026-12-05): one who watches a teammate through their eyes
    // (SpectatorView, first person) sees that teammate's arms as the teammate sees them: a first-person copy of the arms
    // carried by the lens, the flashlight low on the left while its beam shines, and the thing in the right hand, raised,
    // used and reloaded on the same events everyone gets already (handsShown, HandsActRpc, SwungRpc). Built on the
    // watching screen only, for as long as it watches this way; nothing more is sent.
    // What only the teammate's own screen knows stays theirs: the dip needle's reading, the blood in the mirror, the
    // picture in the frame, and the flashlight held switched off (which place of the bag is selected is the owner's
    // alone): there the left hand is empty.
    public sealed partial class NetworkPlayer
    {
        // The node that follows the lens (the arms hang from it, as the owner's do from `view`), the arms, the hands on
        // them, the flashlight in the left hand, and the weak light only these receive (as handFill does for the owner).
        private Transform watchView, watchLamp;
        private ExplorerVisual watchVisual;
        private ExplorerHands watchHands;
        private Light watchFill;
        private int watchKind = -1;
        private bool watchAway;
        // The stride, shown on the flashlight as on the owner's screen (LampBob), from the pace every client sees.
        private float watchStride, watchSway;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal ExplorerHands TestWatchHands => watchHands;
        internal Transform TestWatchLamp => watchLamp;
#endif

        // SpectatorView.LateUpdate, through this teammate's eyes, once the lens is at their eyes. The arms' pose is
        // ExplorerVisual's (earlier this frame); ExplorerHands places the thing in hand after this (its LateUpdate runs
        // last), then the left hand closes on the flashlight again (AfterPlace).
        internal void PoseWatchArms(Transform lens)
        {
            if (!visual || !lens)
            {
                DropWatchArms();
                return;
            }
            if (!watchVisual) BuildWatchArms();
            var rotation = lens.rotation;
            watchView.SetPositionAndRotation(lens.position, rotation);
            watchVisual.transform.position += lens.position - watchVisual.Eyes.position;
            // The standing pose whatever the pawn does, as the owner's arms (AnimateVisual).
            watchVisual.Animate(Vector3.zero, false, true, 0f);

            float dt = Time.deltaTime;
            float pace = new Vector2(visualVelocity.x, visualVelocity.z).magnitude;
            watchSway = Mathf.MoveTowards(watchSway, Mathf.Clamp01(pace / config.WalkSpeed), dt * 4f);
            watchStride = Mathf.Repeat(watchStride + (1.6f + .25f * pace) * Mathf.PI * dt, Mathf.PI * 2f);

            // The flashlight: while it shines (others see it only then, UpdateEquipmentPose).
            bool lamp = lampModel && lampModel.gameObject.activeSelf;
            if (watchLamp.gameObject.activeSelf != lamp) watchLamp.gameObject.SetActive(lamp);
            if (lamp)
                watchLamp.SetPositionAndRotation(lens.position + rotation * (OwnLampHeld + WatchBob(watchStride) + Breath(0f)),
                    rotation * OwnLampTilt);
            watchFill.intensity = lamp ? HandFillIntensity : 0f;
            watchFill.enabled = lamp;

            // The thing in the right hand: what this copy's hands hold (UpdateHands), put away at once when those are.
            if (handsAway)
            {
                if (!watchAway)
                {
                    watchHands.Clear();
                    watchKind = -1;
                    watchAway = true;
                }
            }
            else
            {
                watchAway = false;
                if (handsKind != watchKind)
                {
                    watchHands.Hold(HandsId(handsKind));
                    watchKind = handsKind;
                }
            }
            bool raised = hands && hands.Raised;
            if (watchHands.Raised != raised) watchHands.SetRaised(raised);
            watchHands.ViewSway = WatchBob(watchStride - RightHandLag) + Breath(RightHandBreath);
        }

        private Vector3 WatchBob(float stride) =>
            new Vector3(Mathf.Sin(stride) * .004f, -Mathf.Abs(Mathf.Sin(stride)) * .007f, 0f) * watchSway;

        private void BuildWatchArms()
        {
            string look = ExplorerVisual.Names[character.Value % ExplorerVisual.Names.Length];
            watchView = new GameObject("Watched first-person view").transform;
            watchVisual = ExplorerVisual.Spawn(look, watchView);
            watchVisual.SetFirstPerson(true, keepShadow: false);
            foreach (var part in watchVisual.GetComponentsInChildren<Renderer>(true)) part.renderingLayerMask |= FirstPersonLayer;

            watchLamp = new GameObject("Watched flashlight").transform;
            watchLamp.SetParent(watchView, false);
            var held = Resources.Load<GameObject>(HeldLampResource);
            if (held) Instantiate(held, watchLamp, false).name = "Model";
            foreach (var light in watchLamp.GetComponentsInChildren<Light>(true)) Destroy(light);
            foreach (var part in watchLamp.GetComponentsInChildren<Renderer>(true))
            {
                part.renderingLayerMask |= FirstPersonLayer;
                part.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            watchLamp.gameObject.SetActive(false);

            watchFill = new GameObject("Hand fill").AddComponent<Light>();
            watchFill.transform.SetParent(watchView, false);
            watchFill.transform.localPosition = new Vector3(0f, .12f, -.05f);
            watchFill.type = LightType.Point;
            watchFill.range = 1.2f;
            watchFill.color = new Color(1f, .92f, .8f);
            watchFill.shadows = LightShadows.None;
            watchFill.GetUniversalAdditionalLightData().renderingLayers = FirstPersonLayer;
            watchFill.enabled = false;

            watchHands = ExplorerHands.For(watchVisual);
            watchHands.View = watchView;
            var model = watchVisual;
            var lamp = watchLamp;
            watchHands.AfterPlace = () => GripLamp(model, lamp);
            watchKind = -1;
            watchAway = false;
            watchSway = 0f;
        }

        // The left hand closed around the flashlight, as HoldLamp does with the pawn's own.
        private static void GripLamp(ExplorerVisual model, Transform lamp)
        {
            if (!model || !lamp || !lamp.gameObject.activeSelf) return;
            var turn = lamp.rotation;
            model.PlaceHand(true, lamp.position + turn * LampWrist, turn * LampGrip, turn * new Vector3(-1f, -1f, -.5f));
            model.WrapHand(true, lamp.position, turn * Vector3.forward, LampRadius);
        }

        // SpectatorView: no longer through these eyes (another teammate, from behind, the match over); DestroyVisual.
        internal void DropWatchArms()
        {
            if (watchView) Destroy(watchView.gameObject);
            watchView = watchLamp = null;
            watchVisual = null;
            watchHands = null;
            watchFill = null;
            watchKind = -1;
            watchAway = false;
        }
    }
}
