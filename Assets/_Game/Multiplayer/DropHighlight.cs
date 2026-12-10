using System.Collections.Generic;
using HakoOnna.Art;
using UnityEngine;
using UnityEngine.Rendering;

namespace HakoOnna.Multiplayer
{
    // The highlight on a thing a player put on the floor (the user, 2026-12-04: “高亮被玩家丢在地上的道具，这个高亮不能
    // 透视，在旁边会特别高亮出来”). On a ground item whose Dropped flag is set (GroundItem), on every screen but a
    // server's: a second skin of the thing's own shape, a little larger, in one glowing colour (the GhostSilhouette
    // shader, as the outlines of the hunt use it, but with the normal depth test: a wall, a door or a piece of
    // furniture in front hides it like the thing itself). Faint from GameConfig.dropGlowFar inwards, at its full
    // strength and breathing within dropGlowNear of the eye. The shader takes no fog, so the faint one still shows in
    // the house's fog. Nothing here is sent: each screen works it out from its own eye.
    // 【建议】 Ikuko's own screen never shows it (as with the keys' glint: KeyGlint.ShownToLocalPlayer is false there);
    // the dead, who watch through the living, do.
    internal sealed class DropHighlight : MonoBehaviour
    {
        private const string SkinName = "DropGlow";
        private const float ViewerRefresh = .5f;

        private static readonly int TintId = Shader.PropertyToID("_Tint");
        private static readonly int SolidId = Shader.PropertyToID("_Solid");
        private static Material shared;
        private static GameConfig config;
        private static Transform viewer;
        private static float viewerAt = -99f;

        private readonly List<MeshRenderer> skins = new List<MeshRenderer>();
        private MaterialPropertyBlock block;
        private float shown = -1f, phase;

        // How strong the highlight is at that distance from the eye: 1 within `near`, falling to `faint` at `far`
        // (and to nothing over the last tenth of the way, so that it does not pop), 0 beyond.
        internal static float Strength(float distance, float near, float far, float faint)
        {
            if (!(distance < far)) return 0f;
            if (distance <= near || far <= near) return 1f;
            float k = (distance - near) / (far - near);
            return Mathf.Lerp(1f, faint, k) * Mathf.Clamp01((1f - k) / .1f);
        }

        private void Start()
        {
            if (!shared)
            {
                var shader = Resources.Load<Shader>("GhostSilhouette");
                if (!shader)
                {
                    Debug.LogWarning("[HakoOnna] No GhostSilhouette shader: dropped things are not highlighted.");
                    enabled = false;
                    return;
                }
                // The shader's own depth test (less or equal): never through anything.
                shared = new Material(shader) { name = "DropGlow (runtime)", hideFlags = HideFlags.DontSave };
            }
            if (!config)
            {
                var session = FindFirstObjectByType<LocalSession>();
                config = session ? session.Config : null;
            }
            if (!config)
            {
                enabled = false;
                return;
            }
            block = new MaterialPropertyBlock();
            phase = Random.value * 10f;
            float swell = config.dropGlowSwell;
            foreach (var filter in GetComponentsInChildren<MeshFilter>(false))
            {
                // Not the keys' star (KeyGlint), and only what is drawn.
                if (!filter.sharedMesh || filter.name == KeyGlint.StarName || filter.name == SkinName ||
                    !filter.TryGetComponent<MeshRenderer>(out var drawn) || !drawn.enabled) continue;
                var made = new GameObject(SkinName);
                made.layer = filter.gameObject.layer;
                made.transform.SetParent(filter.transform, false);
                // Larger about the mesh's own middle, so that the skin lies just outside the thing all round.
                made.transform.localPosition = filter.sharedMesh.bounds.center * (1f - swell);
                made.transform.localScale = Vector3.one * swell;
                made.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                var skin = made.AddComponent<MeshRenderer>();
                var materials = new Material[filter.sharedMesh.subMeshCount];
                System.Array.Fill(materials, shared);
                skin.sharedMaterials = materials;
                skin.shadowCastingMode = ShadowCastingMode.Off;
                skin.receiveShadows = false;
                skin.lightProbeUsage = LightProbeUsage.Off;
                skin.reflectionProbeUsage = ReflectionProbeUsage.Off;
                skin.enabled = false;
                skins.Add(skin);
            }
        }

        private void LateUpdate()
        {
            float strength = 0f;
            var eye = KeyGlint.ShownToLocalPlayer ? Viewer() : null;
            if (eye)
            {
                float distance = Vector3.Distance(eye.position, transform.position);
                strength = Strength(distance, config.dropGlowNear, config.dropGlowFar, config.dropGlowFaint);
                if (distance <= config.dropGlowNear)
                    strength *= 1f - config.dropGlowPulse * (.5f + .5f * Mathf.Sin((Time.time + phase) * config.dropGlowPulseRate * 2f * Mathf.PI));
            }
            if (Mathf.Abs(strength - shown) < .004f) return;
            shown = strength;
            bool on = strength > .01f;
            if (on)
            {
                var colour = config.dropGlowColour;
                colour.a = config.dropGlowEdge * strength;
                block.SetColor(TintId, colour);
                // The thing's own face is covered only near: from far it is a rim of light.
                block.SetFloat(SolidId, config.dropGlowFace * strength * strength);
            }
            foreach (var skin in skins)
            {
                if (!skin) continue;
                skin.enabled = on;
                if (on) skin.SetPropertyBlock(block);
            }
        }

        // The eye of this screen: the main camera, else the one drawn last onto the screen (as KeyGlint finds it).
        private static Transform Viewer()
        {
            if (viewer && viewer.gameObject.activeInHierarchy && Time.unscaledTime - viewerAt < ViewerRefresh && Time.unscaledTime >= viewerAt)
                return viewer;
            viewerAt = Time.unscaledTime;
            var main = Camera.main;
            if (main && main.isActiveAndEnabled) return viewer = main.transform;
            viewer = null;
            float best = float.NegativeInfinity;
            foreach (var camera in Camera.allCameras)
                if (!camera.targetTexture && camera.depth > best) { best = camera.depth; viewer = camera.transform; }
            return viewer;
        }
    }
}
