using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Executed in a hunt, what the explorer carried falls onto the floor round the body (the user, 2026-12-04:
    // “玩家如果被处决身上的东西会爆出来”; the rules: MatchRules.Death.cs). The same way the yamabushi's things leave him
    // (NetworkPlayer.Corpse.cs): ground items anyone picks up, each flying out from the body and heard as it lands,
    // with the drop sound of its kind on that floor.
    public sealed partial class NetworkPlayer
    {
        // How high above the feet the things leave the body: the chest of someone forced to their knees.
        private const float BagSpillFrom = .7f;
        // Many things: closer together in time than the yamabushi's three.
        private const float BagSpillStagger = .06f;

        // Server, from the rules' update that took this explorer (LocalSession.SpillDeath): one ground item for each
        // thing, what was piled one by one, marked as dropped by a player (GroundItem.Dropped: highlighted).
        internal void SpillBag(ItemKind[] things)
        {
            if (!IsServer || !IsSpawned || things.Length == 0) return;
            var feet = transform.position;
            var from = feet + Vector3.up * BagSpillFrom;
            var spots = session.DropSpots(feet, from, things.Length);
            var ids = new ulong[things.Length];
            for (int i = 0; i < things.Length; i++)
            {
                // Short of free floor (a corner, a crowd): the rest land where the body is.
                var at = i < spots.Count ? spots[i] : feet;
                var item = Instantiate(session.GroundPrefab, at + Vector3.up * GroundItem.DropHeight,
                    Quaternion.Euler(0f, Random.Range(0f, 360f), 0f)).GetComponent<GroundItem>();
                item.DroppedKind = things[i];
                item.DroppedByPlayer = true;
                item.NetworkObject.Spawn();
                ids[i] = item.NetworkObjectId;
            }
            BagSpilledRpc(ids, from);
        }

        // Every screen: the things fly from the body to where they lie, each heard as it lands. The flights run on the
        // session, so they outlast this pawn, which goes a moment after the execution.
        [Rpc(SendTo.Everyone)]
        private void BagSpilledRpc(ulong[] ids, Vector3 from)
        {
            if (Application.isBatchMode) return;
            for (int i = 0; i < ids.Length; i++)
                session.StartCoroutine(FlyOffCorpse(ids[i], from, i * BagSpillStagger));
        }
    }
}
