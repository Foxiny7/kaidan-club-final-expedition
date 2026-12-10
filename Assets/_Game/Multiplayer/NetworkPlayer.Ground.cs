using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    public sealed partial class NetworkPlayer
    {
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        internal void DropGroundRpc()
        {
            if (searching >= 0 || !explorer.Inventory[selected.Value].HasValue) return;
            var origin = transform.position + Vector3.up * .65f;
            var forward = transform.forward;
            const float distance = .65f;
            if (Physics.SphereCast(origin, .15f, forward, out _, distance,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ||
                !Physics.Raycast(origin + forward * distance, Vector3.down, out var floor, 1.2f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ||
                floor.normal.y < .7f || floor.collider.GetComponentInParent<NetworkPlayer>()) return;

            if (!explorer.TryDrop(selected.Value, out var kind)) return;
            var item = Instantiate(session.GroundPrefab, floor.point + Vector3.up * .05f,
                transform.rotation).GetComponent<GroundItem>();
            item.DroppedKind = kind;
            item.DroppedByPlayer = true;   // highlighted on explorers' screens (DropHighlight)
            item.NetworkObject.Spawn();
            DroppedRpc(floor.point, kind);
            SyncGroundSlot(selected.Value);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        internal void TakeGroundRpc(ulong id, Vector3 direction)
        {
            if (searching >= 0 || !float.IsFinite(direction.sqrMagnitude) ||
                Mathf.Abs(direction.sqrMagnitude - 1) > .01f) return;
            if (!AimsAtGround(direction, id, out var ground)) return;   // aimed at, or near the aim (NetworkPlayer.Search.cs)
            var kind = ground.Kind.Value;
            int slot = explorer.Receive(kind, selected.Value);
            if (slot == -1) return;
            bool fromTable = ground.transform.position.y - transform.position.y > TableHeight;
            ground.NetworkObject.Despawn();
            // What stacks joins its pile (keys, batteries, and since 2026-12-04 matches and omamori), a bag is worn and
            // the house plan fills no place: what is in hand (the flashlight, mostly) stays there.
            if (slot >= 0 && !HakoOnna.Rules.MatchRules.Stacks(kind)) SyncGroundSlot(slot);
            else SyncBag();
            // The house plan is the whole team's the moment one of them picks it up (rework 7.10). Since 2026-12-04 this
            // is where it is found: on the floor by the yamabushi, once he is gone through (MatchRules.Corpse.cs).
            if (session.Rules.TeamHasMap && !session.TeamHasMap) session.Tell(LocalSession.HouseEvent.MapFound);
            PickedUpRpc(fromTable);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal void SeedExchangeTest(bool full)
        {
            var kind = full ? HakoOnna.Rules.ItemKind.Diary : HakoOnna.Rules.ItemKind.GateKey;
            int slot = explorer.Receive(kind, 1);
            SyncGroundSlot(slot);
            if (full)
                for (int i = 2; i < slots.Count; i++)
                {
                    explorer.Receive(HakoOnna.Rules.ItemKind.Pliers, i);
                    slots[i] = (int)HakoOnna.Rules.ItemKind.Pliers;
                }
            SyncBag();
        }

        internal int TestHeld => heldItem.Value;
        internal int TestOccupied
        {
            get
            {
                int count = 0;
                foreach (int item in slots) if (item >= 0) count++;
                return count;
            }
        }
#endif

        private void SyncGroundSlot(int slot)
        {
            if (slot >= 0 && slot < explorer.Capacity) selected.Value = slot;
            // The flashlight stays on in the left hand (2026-12-03); SyncBag puts it out if it was dropped. Nothing takes
            // both hands any more: the shotgun is held in one (2026-12-04).
            SyncBag();
        }
    }
}
