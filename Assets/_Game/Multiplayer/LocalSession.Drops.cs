using System.Collections.Generic;
using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // What a taken explorer leaves behind (the user, 2026-12-04; the rules: MatchRules.Death.cs). The rules say what
    // goes where the moment someone is taken; this side knows the house: which key spots are free, and where the floor
    // round a body is clear. What goes into her container stays in the rules like everything in a container, and
    // whoever opens it next is shown it (NetworkPlayer.Search.cs).
    public sealed partial class LocalSession
    {
        // A key spot counts as taken while anything lies this close to it (m, level and upright).
        private const float SpotTakenWithin = .15f, SpotTakenHeight = .3f;

        private readonly System.Random dropRandom = new System.Random();
        private readonly RaycastHit[] dropHits = new RaycastHit[16];

        // Server, with every new set of rules (SetUpMatch).
        private void SetUpDrops()
        {
            Rules.KeySpot = RespotKey;
            Rules.Died = SpillDeath;
        }

        // Server, from the rules as someone is taken (“玩家死亡身上所携带的钥匙会散落在地图各处”): one of their keys
        // goes back onto a free key spot, drawn as a match lays its keys out (ItemPlacement.RespotKey), and lies there
        // like any key of the match: its glint, the metal detector, and no highlight (it was not dropped). No sound:
        // nobody stands there 【建议】. False: no spot is free for it, and it goes the way of the other things.
        private bool RespotKey(ItemKind key)
        {
            if (!manager || !manager.IsServer || !manager.IsListening || keySpots.Length == 0 || !GroundPrefab) return false;
            var taken = new bool[keySpots.Length];
            foreach (var spawned in manager.SpawnManager.SpawnedObjectsList)
            {
                if (!spawned.TryGetComponent<GroundItem>(out _)) continue;
                var lies = spawned.transform.position;
                for (int i = 0; i < keySpots.Length; i++)
                {
                    var offset = lies - keySpots[i].position;
                    if (Mathf.Abs(offset.y) <= SpotTakenHeight && offset.x * offset.x + offset.z * offset.z <= SpotTakenWithin * SpotTakenWithin)
                        taken[i] = true;
                }
            }
            // The rooms whose door is still locked: no room or garden key goes behind it.
            var shut = new List<string>();
            foreach (var pair in LockableRooms)
                if (DoorIndex(pair.door) is int door && door >= 0 && Doors[door].Locked) shut.Add(pair.room);
            int spot = ItemPlacement.RespotKey(key, keySpotGroups, SpotsOnTop(Routes, keySpots, keySpotGroups), taken, shut,
                new ItemPlacement.Settings(), dropRandom);
            if (spot < 0) return false;
            var item = Instantiate(GroundPrefab, keySpots[spot].position + Vector3.up * GroundItem.DropHeight, keySpots[spot].rotation)
                .GetComponent<GroundItem>();
            item.DroppedKind = key;
            item.NetworkObject.Spawn();
            spawnedKeys.Add(item.NetworkObject);
            return true;
        }

        // Server, from the rules as someone is taken: executed in a hunt, what they carried falls round the body
        // (“玩家如果被处决身上的东西会爆出来”). Taken into her container, the rules have put the things in it already.
        private void SpillDeath(MatchRules.DeathDrop drop)
        {
            if (drop == null || drop.Floor.Length == 0 || !manager || !manager.IsServer || !manager.IsListening) return;
            var pawn = PawnOf(drop.PlayerId);
            if (pawn) pawn.SpillBag(drop.Floor);
            else Debug.LogWarning("[HakoOnna] An executed explorer's pawn is gone already: what they carried is lost.");
        }

        // Server: up to `count` places on the floor round a body at `feet` where its things may land: on its own
        // floor level, with room for the thing, nothing but people between the body (`from`, its chest) and it, and
        // apart from each other. Ring by ring outwards (GameConfig.dropSpillRadius, dropSpillStep), each ring started
        // at a random turn. Fewer when the floor is crowded.
        internal List<Vector3> DropSpots(Vector3 feet, Vector3 from, int count)
        {
            var spots = new List<Vector3>();
            const int mask = Physics.DefaultRaycastLayers;
            float apart = Config.dropSpillStep * .9f;
            for (int ring = 0; ring < 5 && spots.Count < count; ring++)
            {
                float radius = Config.dropSpillRadius + ring * Config.dropSpillStep;
                int steps = Mathf.Max(6, Mathf.FloorToInt(2f * Mathf.PI * radius / Mathf.Max(.1f, apart)));
                float start = Random.Range(0f, 360f);
                for (int i = 0; i < steps && spots.Count < count; i++)
                {
                    var way = Quaternion.Euler(0f, start + i * 360f / steps, 0f) * Vector3.forward;
                    var above = new Vector3(feet.x, from.y, feet.z) + way * radius;
                    if (!Physics.Raycast(above, Vector3.down, out var hit, from.y - feet.y + .6f, mask, QueryTriggerInteraction.Ignore) ||
                        hit.normal.y < .7f || hit.collider is CharacterController || Mathf.Abs(hit.point.y - feet.y) > .25f)
                        continue;
                    var floor = hit.point;
                    bool crowded = false;
                    foreach (var other in spots)
                        if ((other - floor).sqrMagnitude < apart * apart) { crowded = true; break; }
                    if (crowded || Physics.CheckSphere(floor + Vector3.up * .2f, .14f, mask, QueryTriggerInteraction.Ignore)) continue;
                    // Thrown from the body: no wall or furniture between (the dead one, her and the others do not count).
                    var to = floor + Vector3.up * .15f - from;
                    int found = Physics.RaycastNonAlloc(from, to.normalized, dropHits, to.magnitude, mask, QueryTriggerInteraction.Ignore);
                    bool blocked = false;
                    for (int h = 0; h < found; h++)
                        if (!(dropHits[h].collider is CharacterController)) { blocked = true; break; }
                    if (!blocked) spots.Add(floor);
                }
            }
            return spots;
        }
    }
}
