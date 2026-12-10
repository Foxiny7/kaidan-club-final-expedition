using System.Collections.Generic;
using HakoOnna.Rules;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Rework 2.5: the yamabushi's body in the Genkan, set in by the art's scene patch 2c
    // (HouseBlockoutGenerator.Yamabushi.cs). E on him throws what lies on him onto the floor (NetworkPlayer.Corpse.cs,
    // the user 2026-12-03); this finds the parts of the model that needs and the free floor around him.
    public sealed partial class LocalSession
    {
        internal const string CorpseName = "Yamabushi_Corpse";

        internal sealed class YamabushiCorpse
        {
            public Transform Root;
            public Collider Collider;      // the body only: the legs and the trunk block the way, the staff does not
            public Transform Stand;        // where the searcher stands, its forward away from him (like InteractPoint)
            public Transform[] Places;     // Slot_0–2: on the right thigh, on the floor by the left knee and by the right hand
            public Transform Focus;        // the middle of the three: his lap, where the things fly out from
        }

        private YamabushiCorpse corpse;
        private bool corpseLooked;

        // Everyone, from NetworkPlayer.CorpseSpilledRpc: someone has gone through him, nothing is left on him.
        internal bool CorpseEmptied { get; set; }

        // Null in a house without him (an old scene, or the quick tests' rooms).
        internal YamabushiCorpse Corpse
        {
            get
            {
                if (corpseLooked) return corpse;
                corpseLooked = true;
                var root = GameObject.Find(CorpseName);
                if (!root) return null;
                var collider = root.transform.Find("Collider")?.GetComponent<Collider>();
                var stand = root.transform.Find("InteractPoint");
                var places = new Transform[MatchRules.ContainerCapacity];
                foreach (var part in root.GetComponentsInChildren<Transform>(true))
                    for (int i = 0; i < places.Length; i++)
                        if (part.name == "Slot_" + i) places[i] = part;
                if (!collider || !stand || System.Array.IndexOf(places, null) >= 0)
                {
                    Debug.LogError("[HakoOnna] The yamabushi's body lacks its Collider, InteractPoint or Slot_0–2; it cannot be searched.");
                    return null;
                }
                var focus = new GameObject("SearchFocus").transform;
                focus.SetParent(root.transform, false);
                focus.position = (places[0].position + places[1].position + places[2].position) / 3f;
                corpse = new YamabushiCorpse { Root = root.transform, Collider = collider, Stand = stand, Places = places, Focus = focus };
                return corpse;
            }
        }

        // Server, match start, after the containers: what lies on him, from the match's own seed (none in the quick
        // tests, which place nothing). Since 2026-12-04 the house plan is always among it (MatchRules.RollCorpse).
        private void PlaceCorpse()
        {
            Rules.AddCorpse(LootSeed == 0 ? System.Array.Empty<ItemKind>() : MatchRules.RollCorpse(new System.Random(LootSeed ^ 0x5A3B1)));
        }

        // How far the things land clear of him and his staff (the user: “不要和他的尸体重合”), and from each other.
        private const float SpillClear = .22f, SpillApart = .32f;

        // Server: up to `count` places on the floor around him where a thing thrown off him may land: never on him or
        // his staff, on his own floor level, with room for the thing, nothing between his lap and it, and apart from
        // each other. A ring close round him first (in front, then fanning round the sides), then a ring further out.
        // Fewer when the floor is crowded.
        internal List<Vector3> SpillSpots(int count)
        {
            var spots = new List<Vector3>();
            var body = Corpse;
            if (body == null) return spots;
            var parts = CorpseParts(body);
            var trunk = body.Collider.bounds;
            var middle = new Vector3(trunk.center.x, body.Root.position.y, trunk.center.z);
            var front = body.Stand.position - middle;
            front.y = 0f;
            front = front.sqrMagnitude > .01f ? front.normalized : body.Root.forward;
            var lap = body.Focus.position + Vector3.up * .1f;
            var turns = new[] { 0f, -22f, 22f, -45f, 45f, -68f, 68f, -90f, 90f, -115f, 115f };
            var ways = new Vector3[turns.Length];
            var edges = new float[turns.Length];
            for (int i = 0; i < turns.Length; i++)
            {
                ways[i] = Quaternion.Euler(0f, turns[i], 0f) * front;
                // From his middle out to where the floor is clear of him and his staff.
                while (edges[i] < 3f && OnCorpse(parts, middle + ways[i] * edges[i], SpillClear))
                    edges[i] += .04f;
            }
            foreach (float beyond in new[] { .04f, .28f, .52f })
                for (int i = 0; i < turns.Length; i++)
                {
                    if (!SpillFits(middle + ways[i] * (edges[i] + beyond), lap, body, spots, out var floor)) continue;
                    spots.Add(floor);
                    if (spots.Count == count) return spots;
                }
            return spots;
        }

        // His drawn parts (the body, the staff's wood and iron), each as a box turned with it. The staff lies across his
        // legs on a slant: one box square to the house round all of him reached a metre out in front, and the things
        // thrown off him landed by the searcher's feet instead of round him.
        private static List<(Transform part, Bounds local, Renderer drawn)> CorpseParts(YamabushiCorpse body)
        {
            var parts = new List<(Transform, Bounds, Renderer)>();
            foreach (var filter in body.Root.GetComponentsInChildren<MeshFilter>())
                if (filter.sharedMesh && filter.TryGetComponent<Renderer>(out var drawn) && drawn.enabled)
                    parts.Add((filter.transform, filter.sharedMesh.bounds, drawn));
            return parts;
        }

        // Whether a point on the floor lies under any part of him or within `clear` of it, at any height up to its top.
        internal bool OnCorpse(Vector3 point, float clear)
        {
            var body = Corpse;
            return body != null && OnCorpse(CorpseParts(body), point, clear);
        }

        private static bool OnCorpse(List<(Transform part, Bounds local, Renderer drawn)> parts, Vector3 point, float clear)
        {
            const int Heights = 8;
            foreach (var (part, local, drawn) in parts)
            {
                var scale = part.lossyScale;
                var grown = local;
                grown.Expand(2f * new Vector3(clear / Mathf.Max(Mathf.Abs(scale.x), 1e-4f),
                    clear / Mathf.Max(Mathf.Abs(scale.y), 1e-4f), clear / Mathf.Max(Mathf.Abs(scale.z), 1e-4f)));
                float low = Mathf.Min(point.y, drawn.bounds.min.y), high = drawn.bounds.max.y;
                for (int i = 0; i <= Heights; i++)
                {
                    var at = new Vector3(point.x, Mathf.Lerp(low, high, i / (float)Heights), point.z);
                    if (grown.Contains(part.InverseTransformPoint(at))) return true;
                }
            }
            return false;
        }

        private static bool SpillFits(Vector3 spot, Vector3 lap, YamabushiCorpse body, List<Vector3> taken, out Vector3 floor)
        {
            floor = default;
            const int mask = Physics.DefaultRaycastLayers;
            if (!Physics.Raycast(spot + Vector3.up * 1.2f, Vector3.down, out var hit, 2f, mask, QueryTriggerInteraction.Ignore) ||
                hit.normal.y < .7f || hit.collider == body.Collider || Mathf.Abs(hit.point.y - body.Root.position.y) > .2f)
                return false;
            floor = hit.point;
            foreach (var other in taken)
                if ((other - floor).sqrMagnitude < SpillApart * SpillApart) return false;
            // Room for the thing: no wall, furniture, body or explorer standing there.
            if (Physics.CheckSphere(floor + Vector3.up * .2f, .14f, mask, QueryTriggerInteraction.Ignore)) return false;
            // Thrown from his lap, so nothing may stand between (a wall, the screen beside him).
            return !Physics.Linecast(lap, floor + Vector3.up * .15f, out var block, mask, QueryTriggerInteraction.Ignore) ||
                block.collider == body.Collider;
        }
    }
}
