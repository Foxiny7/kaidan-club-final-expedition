using HakoOnna.Art;
using HakoOnna.Rules;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace HakoOnna.Multiplayer
{
    // Point 18 of the second playtest (the user, 2026-12-05: her hunt gets first-person hands and the pounce). On her
    // own screen her body only casts its shadow (SetShadowOnly: the camera is where her head is), so a second copy of
    // her hunt model shows her arms there, and only there:
    // - its eyes ride her camera and it faces where she looks, but does not tip up or down with the view, so looking
    //   down shows more of her arms, as a body would;
    // - always the upright gait whatever this hunt's gait (her camera stays at standing height either way): her
    //   clawed hands bob low at the edges as she runs (Hunt_Run), and both are thrown ahead in the pounce (Hunt_Grab);
    // - it does what her body does once: the pounce, the talisman's knockback; while she holds someone it stands where
    //   her body stands, so her hands are on their head and the execution is hers to watch;
    // - its head and hair are folded away (the Head bone scaled to nothing) and it casts no shadow (the body does);
    // - it is on its own rendering layer only: her sight's night-vision light sits on the camera (GhostSight) and burnt
    //   the hands white half a metre from it (first hunt shots, 2026-12-05), so they take her sight's bright ambient
    //   and one weak fill of their own, as the explorers' arms have handFill;
    // - not while she comes out of her container, climbs back in, is beaten down, or once the match is over.
    // Previews made in Blender before it was in the game: Docs/screenshots/playtest_1205/her_arms_preview_*.png.
    // Look not approved yet; GameConfig.huntFirstPersonArms turns it off.
    internal sealed partial class HuntView
    {
        private const uint ArmsLayer = 1u << 1;   // NetworkPlayer's FirstPersonLayer: the light only first-person arms get
        // The fill sits above and just behind the lens, as the explorers' handFill does.
        private const float ArmsFillIntensity = .3f, ArmsToBodySeconds = .25f;
        private static readonly Vector3 ArmsFillAt = new Vector3(0f, .12f, -.05f);
        private HakoOnnaHunter arms;
        private Transform armsHead;
        private Vector3 armsEyes;   // her eyes from the head bone, in its turn, in metres at her size
        private Light armsFill;
        private float armsOnBody;   // 0: eyes on the lens; 1: standing where her body stands (holding someone)

        // LateUpdate, once her camera is placed for this frame (NetworkHider.HuntCamera).
        private void PoseOwnArms(NetworkHider own, bool climbing)
        {
            var lens = own ? own.HuntLens : null;
            bool show = lens && her && !climbing && session.Config.huntFirstPersonArms && hasState && !session.MatchOver &&
                her.Action != HuntClip.Death && (state.Phase == HuntPhase.Hunting || state.Phase == HuntPhase.Holding ||
                state.Phase == HuntPhase.Returning);
            if (!show)
            {
                DropOwnArms();
                return;
            }
            if (!arms) BuildOwnArms();

            // What her body does, upright.
            arms.Gait = HuntGait.Upright;
            arms.Speed = her.Speed;
            var act = her.Action;
            if (act == HuntClip.Hold) arms.Hold(her.ActionTime / Mathf.Max(.01f, her.Length(HuntClip.Hold)));
            else if (act == HuntClip.Grab || act == HuntClip.Knockback || act == HuntClip.Execute)
            {
                if (arms.Action != act || arms.ActionTime > her.ActionTime + .15f)
                {
                    if (act == HuntClip.Grab) arms.Grab();
                    else if (act == HuntClip.Knockback) arms.Knockback();
                    else arms.Execute();
                }
            }
            else if (arms.Action == HuntClip.Hold) arms.Release();

            // Where it stands: eyes on the lens, or where her body is while she holds someone (and a moment after).
            bool onBody = act == HuntClip.Hold || act == HuntClip.Execute || state.Phase == HuntPhase.Holding;
            armsOnBody = Mathf.MoveTowards(armsOnBody, onBody ? 1f : 0f, Time.deltaTime / ArmsToBodySeconds);
            float yaw = Mathf.LerpAngle(lens.eulerAngles.y, her.transform.eulerAngles.y, armsOnBody);
            arms.transform.SetPositionAndRotation(her.transform.position, Quaternion.Euler(0f, yaw, 0f));
            if (armsOnBody < 1f)
            {
                var eyes = armsHead.position + armsHead.rotation * armsEyes;
                arms.transform.position += (lens.position - eyes) * (1f - armsOnBody);
            }
            armsHead.localScale = Vector3.one * .001f;   // after the clip, every frame (its curves write the scale back)

            armsFill.transform.SetPositionAndRotation(lens.position + lens.rotation * ArmsFillAt, lens.rotation);
        }

        private void BuildOwnArms()
        {
            arms = HakoOnnaHunter.Spawn();
            arms.name = "Her first-person arms";
            arms.Gait = HuntGait.Upright;
            arms.Pose(HuntClip.Stand, 0f);
            armsHead = FindBone(arms.transform, "Head");
            var face = arms.Face;
            armsEyes = armsHead && face ? Quaternion.Inverse(armsHead.rotation) * (face.position - armsHead.position) : Vector3.zero;
            if (!armsHead) armsHead = arms.transform;
            foreach (var part in arms.GetComponentsInChildren<Renderer>(true))
            {
                part.shadowCastingMode = ShadowCastingMode.Off;
                part.renderingLayerMask = ArmsLayer;
            }
            armsFill = new GameObject("Her arms' fill").AddComponent<Light>();
            armsFill.type = LightType.Point;
            armsFill.range = 1.6f;
            armsFill.intensity = ArmsFillIntensity;
            armsFill.color = new Color(.78f, .84f, 1f);
            armsFill.shadows = LightShadows.None;
            armsFill.GetUniversalAdditionalLightData().renderingLayers = ArmsLayer;
            armsOnBody = 0f;
        }

        private static Transform FindBone(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        private void DropOwnArms()
        {
            if (arms) Destroy(arms.gameObject);
            if (armsFill) Destroy(armsFill.gameObject);
            arms = null;
            armsHead = null;
            armsFill = null;
            armsOnBody = 0f;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal HakoOnnaHunter TestOwnArms => arms;
#endif
    }
}
