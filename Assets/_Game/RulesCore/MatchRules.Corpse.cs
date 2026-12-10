using System;
using System.Collections.Generic;

namespace HakoOnna.Rules
{
    // Rework 2.5: the yamabushi's body in the Genkan. Since 2026-12-03 he is no container to search (the user:
    // “山伏就不用触发探索界面了，直接爆东西出来在地上”): E on him throws what lies on him onto the floor at once, the
    // first time only, and the things are picked up from there like any dropped one. She never hides in him and he
    // never takes a lock. What lies on him is made apart from the containers' loot and counts against nothing.
    // Since 2026-12-04 (the user, after the first playtest) he always carries the house plan, and what he spills is
    // 2–3 things in all: the plan and one or two from the pool. The plan lies on the floor like the rest and is the
    // whole team's the moment one of them picks it up (Player.Receive: Absorbed).
    public sealed partial class MatchRules
    {
        // Far past any container number of the house (HouseGraph.containers), so the two never meet.
        public const int CorpseId = 1 << 20;
        // Counting the plan.
        public const int CorpseMin = 2, CorpseMax = ContainerCapacity;

        // User 2026-11-29 (rework 7.6) and 2026-12-01 (7.9): tonic, omamori and batteries only.
        public static readonly ItemKind[] CorpsePool = { ItemKind.Tonic, ItemKind.Omamori, ItemKind.Batteries };

        private bool corpseSpilled;

        public static bool IsCorpse(int containerId) => containerId == CorpseId;

        // Match start: the body and what lies on it.
        public Container AddCorpse(params ItemKind[] items) => AddContainer(CorpseId, items);

        // Someone has already gone through him: nothing is left on him.
        public bool CorpseSpilled => corpseSpilled;

        // A living explorer at the body: everything on him, in place order, now off him. Empty when he was gone
        // through before, when there is no body, or for anyone but a living explorer.
        public ItemKind[] SpillCorpse(int playerId)
        {
            if (corpseSpilled || !players.TryGetValue(playerId, out var player) || player.Role != Role.Explorer ||
                !containers.TryGetValue(CorpseId, out var body))
                return Array.Empty<ItemKind>();
            corpseSpilled = true;
            var items = new List<ItemKind>();
            for (int place = 0; place < body.Slots.Length; place++)
            {
                if (!body.Slots[place].HasValue) continue;
                items.Add(body.Slots[place].Value);
                body.Slots[place] = null;
            }
            return items.ToArray();
        }

        // The house plan first, then one or two more, evenly, each drawn from the pool by itself (two of a kind may
        // lie on him). 【建议】
        public static ItemKind[] RollCorpse(Random random)
        {
            if (random == null) throw new ArgumentNullException(nameof(random));
            var items = new ItemKind[random.Next(CorpseMin, CorpseMax + 1)];
            items[0] = ItemKind.Map;
            for (int i = 1; i < items.Length; i++) items[i] = CorpsePool[random.Next(CorpsePool.Length)];
            return items;
        }
    }
}
