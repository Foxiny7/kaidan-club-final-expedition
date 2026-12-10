using System.Collections.Generic;
using HakoOnna.Localization;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace HakoOnna.Multiplayer
{
    // Instantiated only for the owning hider's viewport.
    internal sealed class GhostSight
    {
        private readonly LocalSession session;
        private readonly Camera camera;
        private readonly List<Renderer> hidden = new();
        private readonly Material reachable, exit, otherRoom, selected, self;
        private readonly bool[] highlighted;
        private readonly Light nightLight;
        private readonly bool fog = RenderSettings.fog;
        private readonly AmbientMode ambientMode = RenderSettings.ambientMode;
        private readonly Color ambient = RenderSettings.ambientLight;
        private readonly SphericalHarmonicsL2 probe = RenderSettings.ambientProbe;
        private readonly List<GameObject> overlays = new();
        private readonly Texture2D peripheral;
        private readonly Renderer body;
        private readonly Material skin;
        private readonly Bounds[] boxes;
        private bool veiled;

        // The crossing boxes' outline (`exit`), set quieter for words: the bar's colour for the rooms that hold one, and
        // for the tag over the box itself (the user, 2026-12-04: “特别标注能上下楼和去土居的容器所在房间”).
        internal static readonly Color Crossing = new Color(.52f, .72f, 1f);

        internal GhostSight(Camera camera, Transform avatar, LocalSession session)
        {
            this.camera = camera;
            this.session = session;
            boxes = System.Array.ConvertAll(session.Containers, c => c.GetComponentInChildren<Collider>().bounds);
            highlighted = new bool[boxes.Length];
            camera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
            RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.66f, .92f, .84f);
            var nightProbe = new SphericalHarmonicsL2();
            nightProbe.AddAmbientLight(RenderSettings.ambientLight);
            RenderSettings.ambientProbe = nightProbe;
            nightLight = new GameObject("Night vision light").AddComponent<Light>();
            nightLight.transform.SetParent(camera.transform, false);
            nightLight.type = LightType.Point;
            nightLight.color = new Color(.67f, 1f, .86f);
            nightLight.range = 20;
            nightLight.intensity = 5;
            var shader = Resources.Load<Shader>("GhostSilhouette");
            reachable = Make(new Color(1f,.88f,.015f,.85f), 3110);
            exit = Make(new Color(.30f,.59f,1f,.90f), 3110);
            otherRoom = Make(new Color(.06f,1f,.15f,.90f), 3110);
            selected = Make(new Color(1f,.015f,.025f,1f), 3120);
            self = Make(new Color(1f,.08f,.16f,.91f), 3090);
            foreach (var mat in new[] { reachable, exit, otherRoom, selected })
            {
                mat.SetFloat("_DepthTest", (float)CompareFunction.Always);
                mat.SetFloat("_Solid", mat == selected ? .90f : .70f);
            }
            self.SetFloat("_Solid", .9f);
            peripheral = new Texture2D(128, 80, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color[128 * 80];
            for (int y = 0; y < 80; y++)
                for (int x = 0; x < 128; x++)
                {
                    float u = (x / 127f - .5f) * 2, v = (y / 79f - .5f) * 2;
                    float edge = Mathf.Clamp01((u*u + .82f*v*v - .62f) / .95f);
                    float vein = Mathf.PerlinNoise(u * 5 + v * 2, v * 10 + 12);
                    pixels[y * 128 + x] = new Color(.07f + .19f*vein, .23f, .26f + .12f*vein,
                        edge * edge * (.28f + .36f*vein));
                }
            peripheral.SetPixels(pixels);
            peripheral.Apply(false, true);
            body = avatar.GetComponent<Renderer>();
            skin = body.sharedMaterial;
            body.sharedMaterial = self;

            Material Make(Color color, int queue)
            {
                var mat = new Material(shader) { renderQueue = queue };
                mat.SetColor("_Tint", color);
                return mat;
            }
        }

        internal void DrawPeriphery()
        {
            if (Event.current.type == EventType.Repaint)
                GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), peripheral);
        }

        // A reachable box behind the camera still has a directional edge marker.
        private bool EdgeMarker(int id, out Vector2 pixel, out Vector2 dir)
        {
            Vector3 projected = camera.WorldToViewportPoint(boxes[id].center);
            dir = new Vector2(projected.x - .5f, projected.y - .5f);
            if (projected.z > 0 && Mathf.Abs(dir.x) < .46f && Mathf.Abs(dir.y) < .43f)
            {
                pixel = default;
                return false;
            }
            if (projected.z < 0) dir = -dir;
            if (dir.sqrMagnitude < .00001f) dir = Vector2.down;
            float scale = Mathf.Min(.46f / Mathf.Max(.0001f, Mathf.Abs(dir.x)),
                .43f / Mathf.Max(.0001f, Mathf.Abs(dir.y)));
            pixel = Vector2.Scale(Vector2.one * .5f + dir * scale, new Vector2(Screen.width, Screen.height));
            return true;
        }

        // Yellow in her room, green in a room beside it, red when chosen. Blue: either end of a crossing pair, on her
        // side as over there, so the way to another part of the house is told apart in any view (2026-12-04).
        private Material TargetMaterial(int current, int id, int choice)
        {
            if (id == choice) return selected;
            if (session.Routes.IsGate(id)) return exit;
            return session.Routes.TransferKind(current, id) switch { 0 => reachable, 1 => otherRoom, _ => exit };
        }

        private readonly System.Collections.Generic.List<Rect> placed = new();

        private bool Covers(Rect rect)
        {
            foreach (var other in placed) if (other.Overlaps(rect)) return true;
            return false;
        }

        internal void DrawMarkers(int current, int choice)
        {
            // Kept clear of her bar along the bottom, and of each other: a marker that would cover one already drawn
            // moves up a row (down when there is no room above).
            placed.Clear();
            float floor = Screen.height - HudSkin.Px(270);
            for (int i = 0; i < boxes.Length; i++)
            {
                if (!highlighted[i] || !EdgeMarker(i, out var pixel, out var dir)) continue;
                var tint = TargetMaterial(current, i, choice).GetColor("_Tint");
                float distance = Vector3.Distance(boxes[current].center, boxes[i].center);
                var metres = Mathf.RoundToInt(distance);
                var text = GameText.Get("hider.marker", UiText.Room(session.Routes, session.Routes.RoomOf(i)), metres);
                // The user, 2026-12-03: a plate with an arrow, sized by distance. A box 4 m away or nearer is drawn at
                // 1.25, one 24 m away or farther at .8 and a little fainter. The plate is as wide as its text (the
                // English room names run long), with the arrow at the end the box lies towards.
                float far = Mathf.InverseLerp(4f, 24f, distance), size = Mathf.Lerp(1.25f, .8f, far);
                tint.a = Mathf.Lerp(1f, .8f, far);
                float font = 19f * size, height = HudSkin.Px(36 * size), pad = HudSkin.Px(10 * size), head = HudSkin.Px(20 * size);
                float width = HudSkin.Size(text, font).x + head + pad * 3;
                var rect = new Rect(Mathf.Clamp(pixel.x - width / 2, 0, Screen.width - width),
                    Mathf.Clamp(Screen.height - pixel.y - height / 2, 0, floor - height), width, height);
                float step = height + HudSkin.Px(4), from = rect.y;
                for (int tries = 0; tries < 24 && Covers(rect); tries++) rect.y -= step;
                if (rect.y < 0 || Covers(rect))
                {
                    rect.y = from;
                    for (int tries = 0; tries < 24 && Covers(rect) && rect.y + step <= floor - height; tries++) rect.y += step;
                }
                placed.Add(rect);
                bool left = dir.x < 0;
                HudSkin.Bar(rect, HudSkin.Faded(HudSkin.Ink, .84f));
                HudSkin.Frame(rect, HudSkin.Faded(tint, .45f));
                HudSkin.Bar(new Rect(rect.x, rect.yMax - HudSkin.Px(2), rect.width, HudSkin.Px(2)), tint);
                HudSkin.Pointer(new Vector2(left ? rect.x + pad + head / 2 : rect.xMax - pad - head / 2, rect.center.y),
                    head, Mathf.Atan2(-dir.y, dir.x) * Mathf.Rad2Deg, tint);
                HudSkin.Text(new Rect(left ? rect.x + head + pad : rect.x, rect.y, rect.width - head - pad, rect.height),
                    text, font, tint);
            }
        }

        // Where a box's top is on her screen, in GUI pixels (y down); false when it is behind the camera.
        internal bool OnScreen(int box, out Vector2 pixel)
        {
            var point = camera.WorldToScreenPoint(boxes[box].center + Vector3.up * boxes[box].extents.y);
            pixel = new Vector2(point.x, Screen.height - point.y);
            return point.z > 0;
        }

        // The peek (NetworkHider.Peek.cs): through an explorer's eyes none of her own marks are drawn. The outlines go
        // and her own container is whole again; Show, or lifting the veil, brings them back.
        internal void Veil(bool on)
        {
            if (on == veiled) return;
            veiled = on;
            foreach (var overlay in overlays) if (overlay) overlay.SetActive(!on);
            foreach (var renderer in hidden) if (renderer) renderer.forceRenderingOff = !on;
        }

        internal void Show(int current, int target = -1, int room = -1)
        {
            Restore();

            if (room < 0) foreach (var renderer in session.Containers[current].transform.parent.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (renderer.forceRenderingOff) continue;
                renderer.forceRenderingOff = true;
                hidden.Add(renderer);
            }
            System.Array.Clear(highlighted, 0, highlighted.Length);
            for (int i = 0; i < boxes.Length; i++)
            {
                if ((room >= 0 && session.Routes.RoomOf(i) != room) || !session.Routes.CanTransfer(current, i)) continue;
                var material = TargetMaterial(current, i, target);
                foreach (var r in session.Containers[i].GetComponentsInChildren<MeshRenderer>())
                {
                    if (!r.enabled || r.forceRenderingOff || !r.TryGetComponent<MeshFilter>(out var filter) || !filter.sharedMesh) continue;
                    var overlay = new GameObject("Transfer highlight");
                    overlay.transform.SetParent(r.transform, false);
                    overlay.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                    var renderer = overlay.AddComponent<MeshRenderer>();
                    var tints = new Material[filter.sharedMesh.subMeshCount];
                    System.Array.Fill(tints, material);
                    renderer.sharedMaterials = tints;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.allowOcclusionWhenDynamic = false;
                    overlays.Add(overlay);
                    overlayTargets.Add((renderer, i));
                    highlighted[i] = true;
                }
            }
        }

        // The highlighted box under the crosshair; failing that, the one whose centre is nearest it on screen, within `snap`
        // pixels (the user, 2026-12-03: transfers without exact aiming). -1 with none that near.
        internal int Pick(Vector2 pointer, float snap)
        {
            var ray = camera.ScreenPointToRay(pointer);
            float closest = float.PositiveInfinity, nearest = snap * snap;
            int target = -1, near = -1;
            for (int i = 0; i < boxes.Length; i++)
            {
                if (!highlighted[i]) continue;
                if (boxes[i].IntersectRay(ray, out float depth) && depth < closest)
                {
                    closest = depth;
                    target = i;
                }
                var screen = camera.WorldToScreenPoint(boxes[i].center);
                if (screen.z <= 0) continue;
                float distance = ((Vector2)screen - pointer).sqrMagnitude;
                if (distance < nearest)
                {
                    nearest = distance;
                    near = i;
                }
            }
            return target >= 0 ? target : near;
        }

        internal Vector3 Centre(int box) => boxes[box].center;

        private readonly List<(MeshRenderer renderer, int box)> overlayTargets = new();

        internal void Aim(int current, int previous, int target)
        {
            foreach (var (renderer, box) in overlayTargets)
            {
                if (box != previous && box != target) continue;
                var materials = renderer.sharedMaterials;
                System.Array.Fill(materials, TargetMaterial(current, box, target));
                renderer.sharedMaterials = materials;
            }
        }

        private void Restore()
        {
            veiled = false;
            foreach (var renderer in hidden) if (renderer) renderer.forceRenderingOff = false;
            hidden.Clear();
            foreach (var overlay in overlays)
            {
                overlay.SetActive(false);
                Object.Destroy(overlay);
            }
            overlays.Clear();
            overlayTargets.Clear();
        }

        internal void Dispose()
        {
            Restore();
            if (body) body.sharedMaterial = skin;
            RenderSettings.fog = fog;
            RenderSettings.ambientMode = ambientMode;
            RenderSettings.ambientLight = ambient;
            RenderSettings.ambientProbe = probe;
            Object.Destroy(nightLight.gameObject);
            Object.Destroy(peripheral);
            foreach (var m in new[] { reachable, exit, otherRoom, selected, self }) Object.Destroy(m);
        }
    }
}
