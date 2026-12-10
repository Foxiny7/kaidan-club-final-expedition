using System;
using System.Collections.Generic;

namespace HakoOnna.Rules
{
    // What becomes of the things a taken explorer carried (the user, 2026-12-04, after the first playtest). Until then
    // everything was gone with them.
    //   Executed in a hunt (“玩家如果被处决身上的东西会爆出来”): everything falls onto the floor around the body.
    //   Taken at the container she hides in (“如果被拉入击杀 会优先在此容器里面补充 该玩家携带对路线重要的道具”,
    //     “其余不够的就消失”): the things go into that container's free places, what a route needs first
    //     (DeathTiers, redone 2026-12-09: a thing of a tier may also push out what is of none); what finds no place
    //     is gone, and so are the flashlight, the radio and the personal route things (DeathVanish).
    //   Either way (“不管处决还是开箱被拉，玩家死亡身上所携带的钥匙会散落在地图各处”): the keys that a match lays out on
    //     key spots (box, room and garden keys) go back onto free key spots. Where they lie is the game's to know, so
    //     it is asked for each key (KeySpot); a key it finds no spot for goes the way of the other things, in a
    //     container before all of them 【建议】. The gate key and the car key are route things, not keys in this
    //     sense 【建议】.
    // What stacks counts one by one, as it is dropped and put into a container one at a time. A bag that is worn is
    // no thing in a place and stays with the dead 【建议】. The charges (flashlight, radio) are each explorer's own and
    // the loaded and loose shells are the match's (MatchRules.Items.cs), so nothing of them rides on a thing.
    public sealed partial class MatchRules
    {
        // What one death left, thing by thing.
        public sealed class DeathDrop
        {
            public int PlayerId;
            // The container she took them into; -1: executed in a hunt.
            public int ContainerId = -1;
            // Back on key spots: the game has put each of them out already (KeySpot said so).
            public ItemKind[] Keys = Array.Empty<ItemKind>();
            // Executed: onto the floor around the body, in the bag's order.
            public ItemKind[] Floor = Array.Empty<ItemKind>();
            // Taken at her container: now in it, most important first.
            public ItemKind[] Stored = Array.Empty<ItemKind>();
            // Taken at her container: found no place, or never go into one (DeathVanish), and are gone.
            public ItemKind[] Lost = Array.Empty<ItemKind>();
            // Taken at her container: what lay in it, of no priority, and gave its place to a thing of a tier.
            public ItemKind[] Replaced = Array.Empty<ItemKind>();
        }

        // What goes into her container first when it takes someone (the user, 2026-12-09), tier by tier: “大门优先 尸骨其次
        // 房间钥匙最后” (in that order), then the gasoline, the talismans (“符纸是优先的 放在次高优先级”) and the well's
        // three parts, then the diaries and the calendar
        // page, then the shotgun and the three melee weapons (each of these three tiers in a random order). The matches
        // and the shells are no priority (“火柴不优先散弹也不优先”). A thing of a tier takes a free place, or the place of
        // something in the container that is in no tier, which is gone (“如果原本容器内的物品没有这些物品优先则可以直接替换”).
        public static readonly ItemKind[][] DeathTiers =
        {
            new[] { ItemKind.GateKey, ItemKind.Remains, ItemKind.RoomKey },
            new[] { ItemKind.Gasoline, ItemKind.Ofuda, ItemKind.Pulley, ItemKind.Rope, ItemKind.Bucket },
            new[] { ItemKind.Diary, ItemKind.CalendarPage },
            new[] { ItemKind.Shotgun, ItemKind.Nata, ItemKind.Kama, ItemKind.Bokken },
        };

        // Never into her container: the flashlight, the radio and what serves one explorer's own route are gone with
        // them (the user, 2026-12-09: “手电对讲机个人路线道具不会被放在容器里直接消失”, Miho's film too).
        public static readonly ItemKind[] DeathVanish =
        {
            ItemKind.Flashlight, ItemKind.Radio, ItemKind.Camera, ItemKind.Film, ItemKind.CarKey,
        };

        // The tier of a thing (0 first), or -1: no priority.
        public static int DeathTier(ItemKind kind)
        {
            for (int tier = 0; tier < DeathTiers.Length; tier++)
                if (Array.IndexOf(DeathTiers[tier], kind) >= 0) return tier;
            return -1;
        }

        // Draws the order inside the random tiers. Settable for the tests.
        public Random DeathRandom { get; set; } = new Random();

        // The keys a match lays out on key spots (ItemPlacement, step 3).
        public static bool IsSpotKey(ItemKind kind) =>
            kind == ItemKind.BoxKey || kind == ItemKind.RoomKey || kind == ItemKind.GardenKey;

        // The game puts this key back onto a free key spot of its kind and says whether it could. Unset (the pure
        // tests, a house without key spots): no key finds a spot.
        public Func<ItemKind, bool> KeySpot { get; set; }

        // An explorer was taken, and this is where their things went. Raised from inside the rules' own update, after
        // the bag is emptied and the container filled: the game spills Floor around the body at once, so that nothing
        // is missing from the house when the routes are next looked over. It must not change the rules.
        public Action<DeathDrop> Died { get; set; }

        // The last death's things (null: nobody was taken yet).
        public DeathDrop LastDeath { get; private set; }

        // The order things go into her container (what vanishes left out): tier by tier, the first tier in its own
        // order and the others shuffled by `random`, then the rest as they came. Of a pile that is no priority, one goes
        // with the others and the rest of the pile after everything else, pile by pile again 【建议】.
        public static List<ItemKind> DeathOrder(IReadOnlyList<ItemKind> things, Random random)
        {
            if (things == null) throw new ArgumentNullException(nameof(things));
            if (random == null) throw new ArgumentNullException(nameof(random));
            var ordered = new List<ItemKind>(things.Count);
            for (int tier = 0; tier < DeathTiers.Length; tier++)
            {
                var kinds = new List<ItemKind>(DeathTiers[tier]);
                if (tier > 0)
                    for (int i = kinds.Count - 1; i > 0; i--)
                    {
                        int j = random.Next(i + 1);
                        (kinds[i], kinds[j]) = (kinds[j], kinds[i]);
                    }
                foreach (var kind in kinds)
                    foreach (var thing in things)
                        if (thing == kind) ordered.Add(thing);
            }
            var seen = new Dictionary<ItemKind, int>();
            var rest = new List<(int round, int index)>();
            for (int i = 0; i < things.Count; i++)
            {
                var kind = things[i];
                if (DeathTier(kind) >= 0 || Array.IndexOf(DeathVanish, kind) >= 0) continue;
                int round = 0;
                if (Stacks(kind))
                {
                    seen.TryGetValue(kind, out round);
                    seen[kind] = round + 1;
                }
                rest.Add((round, i));
            }
            rest.Sort();
            foreach (var entry in rest) ordered.Add(things[entry.index]);
            return ordered;
        }

        // From TakeExplorer, before the bag is cleared. `containerId`: the container she takes them into (-1: none,
        // an execution).
        private void LeaveThings(int playerId, Player explorer, int containerId)
        {
            var drop = new DeathDrop { PlayerId = playerId };
            var keys = new List<ItemKind>();
            var things = new List<ItemKind>();
            for (int slot = 0; slot < explorer.Items.Length; slot++)
            {
                if (!explorer.Items[slot].HasValue) continue;
                var kind = explorer.Items[slot].Value;
                for (int n = Math.Max(1, explorer.Count(slot)); n > 0; n--)
                {
                    if (IsSpotKey(kind) && KeySpot != null && KeySpot(kind)) keys.Add(kind);
                    else things.Add(kind);
                }
            }
            drop.Keys = keys.ToArray();
            if (containerId >= 0 && containers.TryGetValue(containerId, out var box))
            {
                drop.ContainerId = containerId;
                var stored = new List<ItemKind>();
                var lost = new List<ItemKind>();
                var replaced = new List<ItemKind>();
                foreach (var kind in things)
                    if (Array.IndexOf(DeathVanish, kind) >= 0) lost.Add(kind);
                // The places that held something of no priority before anything was put in: a thing of a tier may take
                // one of them, at random.
                var yielding = new List<int>();
                for (int place = 0; place < box.Slots.Length; place++)
                    if (box.Slots[place] is ItemKind held && DeathTier(held) < 0) yielding.Add(place);
                foreach (var kind in DeathOrder(things, DeathRandom))
                {
                    int place = Array.FindIndex(box.Slots, item => !item.HasValue);
                    if (place < 0 && DeathTier(kind) >= 0 && yielding.Count > 0)
                    {
                        int pick = DeathRandom.Next(yielding.Count);
                        place = yielding[pick];
                        yielding.RemoveAt(pick);
                        replaced.Add(box.Slots[place].Value);
                    }
                    if (place < 0) { lost.Add(kind); continue; }
                    box.Slots[place] = kind;
                    stored.Add(kind);
                }
                drop.Stored = stored.ToArray();
                drop.Lost = lost.ToArray();
                drop.Replaced = replaced.ToArray();
            }
            else drop.Floor = things.ToArray();
            LastDeath = drop;
        }
    }
}
