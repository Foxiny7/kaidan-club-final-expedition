using System;
using Unity.Collections;
using Unity.Netcode;

namespace HakoOnna.Multiplayer
{
    // The user, 2026-12-05 (point 22): on an explorer's map a container they searched that still holds something is
    // blue; once it is empty it turns green. The server tells every screen only when a container goes from holding
    // something to empty or back (HouseEvent.BoxEmptied / BoxFilled); the map shows it only for the containers that
    // player has searched (NetworkPlayer.Map.cs), so nothing is shown of a container nobody on that screen opened.
    public sealed partial class LocalSession
    {
        private const int HoldsTickEvery = 10;   // fixed steps: about five times a second

        // Every screen: what it was last told, per container. A match starts with every container counted full (the
        // server says so first, BoxFilled for container -1); the empty ones are told in the first checks. Messages
        // from the server keep their order, so a screen never loses an empty one to a late reset of its own.
        private bool[] boxHolds = Array.Empty<bool>();
        private int holdsTicks;

        // Whether this screen was last told that `box` holds something. Nothing told yet: no (the map's plain green).
        internal bool BoxHolds(int box) => box >= 0 && box < boxHolds.Length && boxHolds[box];

        private void FillBoxHolds()
        {
            int count = Containers != null ? Containers.Length : 0;
            boxHolds = new bool[count];
            for (int i = 0; i < count; i++) boxHolds[i] = true;
        }

        // From ResetItems. Only the server starts the count again, and tells every screen to.
        private void ResetBoxHolds()
        {
            holdsTicks = 0;
            if (!manager || !manager.IsServer) return;
            Tell(HouseEvent.BoxFilled, -1);
        }

        // Server, from TickItems: only in matches that placed things.
        private void TickBoxHolds()
        {
            if (LootSeed == 0 || Containers == null || ++holdsTicks % HoldsTickEvery != 0) return;
            if (boxHolds.Length != Containers.Length) FillBoxHolds();
            for (int box = 0; box < Containers.Length; box++)
            {
                bool holds = Holds(box);
                if (holds != boxHolds[box]) Tell(holds ? HouseEvent.BoxFilled : HouseEvent.BoxEmptied, box);
            }
        }

        private bool Holds(int box)
        {
            var items = Rules.ContainerItems(box);
            for (int i = 0; i < items.Count; i++)
                if (items[i].HasValue) return true;
            return false;
        }

        private bool ApplyHoldsEvent(HouseEvent what, int id)
        {
            if (what != HouseEvent.BoxEmptied && what != HouseEvent.BoxFilled) return false;
            if (Containers == null) return true;
            if (id == -1 && what == HouseEvent.BoxFilled)
            {
                // A new count: every container full again.
                FillBoxHolds();
                RetintOwnMap(-1);
                return true;
            }
            if (id < 0 || id >= Containers.Length) return true;
            if (boxHolds.Length != Containers.Length) FillBoxHolds();
            boxHolds[id] = what == HouseEvent.BoxFilled;
            RetintOwnMap(id);
            return true;
        }

        // The open map of this screen's explorer turns at once (-1: every container).
        private void RetintOwnMap(int box)
        {
            var own = manager && manager.LocalClient != null ? manager.LocalClient.PlayerObject : null;
            if (!own || !own.TryGetComponent<NetworkPlayer>(out var me)) return;
            if (box >= 0) me.RetintMapBox(box);
            else
                for (int i = 0; i < Containers.Length; i++) me.RetintMapBox(i);
        }

        // Server: a screen that comes back is told which containers are empty now (it counts them all full).
        private void SendBoxHolds(ulong client)
        {
            if (!manager.IsServer || client == manager.LocalClientId || Containers == null || boxHolds.Length != Containers.Length) return;
            using (var writer = new FastBufferWriter(16, Allocator.Temp))
                for (int box = -1; box < boxHolds.Length; box++)
                {
                    // First the new count (-1: every container full), then the empty ones.
                    if (box >= 0 && boxHolds[box]) continue;
                    writer.Seek(0);
                    writer.Truncate();
                    writer.WriteValueSafe((byte)(box < 0 ? HouseEvent.BoxFilled : HouseEvent.BoxEmptied));
                    writer.WriteValueSafe(box);
                    manager.CustomMessagingManager.SendNamedMessage(HouseEventMessage, client, writer);
                }
        }
    }
}
