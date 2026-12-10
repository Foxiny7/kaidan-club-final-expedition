using System;
using System.Collections.Generic;

namespace HakoOnna.Rules
{
    // What a match puts where when it starts (V1.4 3.6, with the list of rework 2.4): which rooms and containers are
    // locked, what lies in each container, and which key spots carry a key. Made once per match on the server, from a
    // seed, and never again: what is taken is gone. Knows nothing of the scene: the house is described by PlacementInput.
    public static class ItemPlacement
    {
        public sealed class ContainerInfo
        {
            public string Room = "";          // HouseGraph room id
            public bool GroundFloor = true;   // a house plan lies only downstairs (rework 7.10); none is placed since 2026-12-04
            public bool Long;                 // takes the wooden sword, the shotgun and the metal detector, about 1.1 m (rework 2.6)
            public bool NoGasoline;           // the can does not fit (V1.4 3.6: Oku_Tansu_03 for now)
        }

        public sealed class Input
        {
            public int Explorers = 3;
            public ContainerInfo[] Containers = Array.Empty<ContainerInfo>();
            // One name per key spot: the room id it is in, or a yard's name.
            public string[] SpotGroups = Array.Empty<string>();
            // Per key spot: on a tabletop rather than the floor or the ground (missing = the floor).
            public bool[] SpotOnTop = Array.Empty<bool>();
            // Rooms with one door and containers inside, which a match may lock (V1.4 3.3).
            public string[] LockableRooms = Array.Empty<string>();
            public Settings Settings = new Settings();
        }

        // 【占位】 numbers of V1.4 3.1–3.6.
        public sealed class Settings
        {
            public double LockedShareMin = .7, LockedShareMax = .9;
            public int LockedRoomsMin = 1, LockedRoomsMax = 2;
            // The user, 2026-12-01: as many keys as locks, plus three. A box key per padlock, a room key per locked
            // room, a garden key per glass door to the main garden (GardenKeys), and the three spares are box keys.
            public int SpareBoxKeys = 3;
            // 2 → 3 (the user, 2026-12-05: the east engawa's north door to the back yard takes a garden key too).
            public int GardenKeys = 3;
            public int MinFreeBoxKeys = 6;
            // The user, 2026-12-01: indoors : yards = 8 : 2, and indoors favour the tabletops. Weights per spot, so where
            // each key lies is still drawn anew every match. A tabletop spot weighs 4 floor spots: about half the keys on
            // indoor spots lie on tabletops, and no spot gets a key in more than half the matches (the user, 2026-12-02,
            // kept that rule over "about six in ten on tabletops", which needs weight 6 and fills one spot in 55%).
            public double OutdoorKeyShare = .2;
            // 4 → 3.75 (2026-12-05): with the third garden key, 4 put one tabletop spot over half the matches.
            public double TabletopWeight = 3.75;
            // The yards (key spot groups that are not rooms; HouseBlockoutGenerator.KeyAreas).
            public string[] Yards = { "Forecourt", "BackYard", "MainGarden" };
            // The yard that only a garden key opens: no garden key lies there, and its box keys are not "free".
            public string MainGarden = "MainGarden";
        }

        public sealed class Result
        {
            public string[] LockedRooms = Array.Empty<string>();
            public bool[] ContainerLocked = Array.Empty<bool>();
            // Per container, place by place (null = empty), MatchRules.ContainerCapacity long.
            public ItemKind?[][] ContainerItems = Array.Empty<ItemKind?[]>();
            // Per key spot: the key lying there, or null.
            public ItemKind?[] SpotKeys = Array.Empty<ItemKind?>();
        }

        // Rework 2.4: how many of each go into the containers. `perExplorer` on top of `count`.
        // The user, 2026-12-04, after the first playtest: four talismans (three before), two omamori fewer than there
        // are explorers (“御守的数量改成人数-2个”: one with three explorers, three with five; first said as one each the
        // same day, two in all before), three batteries for each explorer (two before), and no house plan: the
        // yamabushi carries it (MatchRules.Corpse.cs). A count below zero places none.
        private static readonly (ItemKind kind, int count, int perExplorer)[] List =
        {
            (ItemKind.Bokken, 1, 0), (ItemKind.Shotgun, 1, 0), (ItemKind.MetalDetector, 1, 0), (ItemKind.Nata, 1, 0), (ItemKind.Kama, 1, 0),
            (ItemKind.ShellBox, 3, 0),
            (ItemKind.Gasoline, 1, 0),
            // No well clue any more (the user, 2026-12-05: “移除井的线索”); the well needs only its three parts.
            (ItemKind.Diary, 6, 0), (ItemKind.CalendarPage, 1, 0), (ItemKind.Ofuda, 4, 0),
            (ItemKind.Bucket, 1, 0), (ItemKind.Rope, 1, 0), (ItemKind.Pulley, 1, 0),
            (ItemKind.Matches, 12, 0), // 8 → 12 (user 2026-12-03, with the lamps going from 12 to 20)
            (ItemKind.Tonic, 4, 0), (ItemKind.Omamori, -2, 1),
            (ItemKind.DipNeedle, 1, 0), (ItemKind.BloodMirror, 1, 0), (ItemKind.Thermometer, 1, 0),
            (ItemKind.PhotoFrame, 1, 0), (ItemKind.Kokkuri, 1, 0),
            (ItemKind.Trap, 2, 0), (ItemKind.Film, 2, 0),
            // Batteries: two per explorer again (the user, 2026-12-05: “电池数量改回人数x2”).
            (ItemKind.Batteries, 0, 2), (ItemKind.Bag, 0, 2),
            // Healing (the user, 2026-12-09): one bandage more than there are explorers; the first-aid kit is
            // FirstAidKits, below.
            (ItemKind.Bandage, 1, 1),
        };

        // One first-aid kit, two from four explorers on (the user, 2026-12-09: “急救箱 1–2 个”).
        public static int FirstAidKits(int explorers) => explorers >= 4 ? 2 : 1;

        // Everything a match of that many explorers puts into containers, the hard-to-place things first.
        public static List<ItemKind> ItemsFor(int explorers)
        {
            var items = new List<ItemKind>();
            foreach (var (kind, count, perExplorer) in List)
                for (int i = 0; i < count + perExplorer * Math.Max(1, explorers); i++)
                    items.Add(kind);
            for (int i = 0; i < FirstAidKits(explorers); i++) items.Add(ItemKind.FirstAidKit);
            return items;
        }

        // About a metre long: only where they can lie flat (the art checks sizes; these three fit nowhere else).
        public static bool IsLong(ItemKind kind) =>
            kind == ItemKind.Bokken || kind == ItemKind.Shotgun || kind == ItemKind.MetalDetector;

        public static bool IsWeapon(ItemKind kind) =>
            kind == ItemKind.Nata || kind == ItemKind.Kama || kind == ItemKind.Bokken || kind == ItemKind.Shotgun;

        // At most one of these per container (V1.4 3.6 step 4).
        private static bool OnePerContainer(ItemKind kind) =>
            kind == ItemKind.Bag || kind == ItemKind.Matches || kind == ItemKind.Batteries || kind == ItemKind.ShellBox;

        // May this thing join what the container already holds?
        public static bool Fits(ItemKind kind, ContainerInfo container, IReadOnlyList<ItemKind?> held)
        {
            if (kind == ItemKind.Map && !container.GroundFloor) return false;
            if (IsLong(kind) && !container.Long) return false;
            if (kind == ItemKind.Gasoline && container.NoGasoline) return false;
            int free = 0;
            foreach (var other in held)
            {
                if (!other.HasValue) { free++; continue; }
                if (OnePerContainer(kind) && other == kind) return false;
                if (IsWeapon(kind) && IsWeapon(other.Value)) return false;
                if (IsLong(kind) && IsLong(other.Value)) return false;
                // Gun and shells apart, as the law has it (rework 2.6).
                if ((kind == ItemKind.ShellBox && other == ItemKind.Shotgun) || (kind == ItemKind.Shotgun && other == ItemKind.ShellBox))
                    return false;
            }
            return free > 0;
        }

        public static Result Generate(Input input, int seed)
        {
            var random = new Random(seed);
            var settings = input.Settings;
            int boxes = input.Containers.Length, spots = input.SpotGroups.Length;
            var result = new Result
            {
                ContainerLocked = new bool[boxes],
                ContainerItems = new ItemKind?[boxes][],
                SpotKeys = new ItemKind?[spots],
            };
            for (int i = 0; i < boxes; i++) result.ContainerItems[i] = new ItemKind?[MatchRules.ContainerCapacity];

            // 1. The locks: rooms first, then containers.
            var rooms = new List<string>(input.LockableRooms);
            Shuffle(rooms, random);
            int lockedRooms = Math.Min(rooms.Count, random.Next(settings.LockedRoomsMin, settings.LockedRoomsMax + 1));
            rooms.RemoveRange(lockedRooms, rooms.Count - lockedRooms);
            result.LockedRooms = rooms.ToArray();
            var shut = new HashSet<string>(rooms);

            double share = settings.LockedShareMin + random.NextDouble() * (settings.LockedShareMax - settings.LockedShareMin);
            int lockedBoxes = Math.Min(boxes, (int)Math.Round(boxes * share));
            var order = Indices(boxes);
            Shuffle(order, random);
            for (int i = 0; i < lockedBoxes; i++) result.ContainerLocked[order[i]] = true;

            // 2. The things. The ones that fit few containers go first (the list's order); the rest in random order.
            //    While any container is still empty the next thing goes to an empty one, so none stays empty when there
            //    are at least as many things as containers (V1.4 3.6 step 5).
            var items = ItemsFor(input.Explorers);
            int ordered = 0;
            while (ordered < items.Count && (IsWeapon(items[ordered]) || IsLong(items[ordered]) ||
                items[ordered] == ItemKind.ShellBox || items[ordered] == ItemKind.Gasoline)) ordered++;
            Shuffle(items, random, ordered);
            var candidates = new List<int>();
            foreach (var kind in items)
            {
                candidates.Clear();
                bool emptyOnly = false;
                for (int i = 0; i < boxes; i++)
                {
                    if (!Fits(kind, input.Containers[i], result.ContainerItems[i])) continue;
                    bool empty = Count(result.ContainerItems[i]) == 0;
                    if (empty && !emptyOnly)
                    {
                        emptyOnly = true;
                        candidates.Clear();
                    }
                    if (empty || !emptyOnly) candidates.Add(i);
                }
                if (candidates.Count > 0) Put(result.ContainerItems[candidates[random.Next(candidates.Count)]], kind, random);
            }

            // 3. The keys (the user, 2026-12-01): one per lock (padlock, locked room, garden glass door) and three spare
            //    box keys. Two in ten lie in the yards, the rest indoors, where a tabletop is favoured over the floor;
            //    which spots is drawn anew every match. Room and garden keys never lie behind the doors they open, and
            //    indoors half of them go into a container instead (rework 7.5). Box keys lie on spots only, enough of
            //    them where no key is needed to get at them.
            var keys = new List<ItemKind>();
            for (int i = 0; i < result.LockedRooms.Length; i++) keys.Add(ItemKind.RoomKey);
            for (int i = 0; i < settings.GardenKeys; i++) keys.Add(ItemKind.GardenKey);
            int boxKeys = lockedBoxes + settings.SpareBoxKeys;
            for (int i = 0; i < boxKeys; i++) keys.Add(ItemKind.BoxKey);
            int outdoorKeys = Math.Min(keys.Count, (int)Math.Round(keys.Count * settings.OutdoorKeyShare, MidpointRounding.AwayFromZero));
            var outdoors = new List<bool>(keys.Count);
            for (int i = 0; i < keys.Count; i++) outdoors.Add(i < outdoorKeys);
            Shuffle(outdoors, random);

            // Spots by side (0 = indoors, 1 = the yards) and by who may lie there: Reachable = not behind a locked
            // door (room keys; one may lie in the main garden), Free = nor in the main garden (garden keys, the box
            // keys that need no key), Any = every spot of that side.
            var yards = new HashSet<string>(settings.Yards);
            var weight = new double[spots];
            var pools = new List<int>[2, 3];
            for (int side = 0; side < 2; side++)
                for (int pool = 0; pool < 3; pool++) pools[side, pool] = new List<int>();
            for (int i = 0; i < spots; i++)
            {
                string group = input.SpotGroups[i];
                int side = yards.Contains(group) ? 1 : 0;
                // Only indoors: the yards have hardly any tabletop spots, and favouring those few would fix them.
                weight[i] = side == 0 && i < input.SpotOnTop.Length && input.SpotOnTop[i] ? settings.TabletopWeight : 1;
                pools[side, Any].Add(i);
                if (shut.Contains(group)) continue;
                pools[side, Reachable].Add(i);
                if (group != settings.MainGarden) pools[side, Free].Add(i);
            }
            var openBoxes = new List<int>();
            for (int i = 0; i < boxes; i++)
                if (!shut.Contains(input.Containers[i].Room)) openBoxes.Add(i);

            int freeBoxKeys = 0;
            for (int k = 0; k < keys.Count; k++)
            {
                var key = keys[k];
                int side = outdoors[k] ? 1 : 0;
                if (key == ItemKind.BoxKey)
                {
                    bool needFree = freeBoxKeys < settings.MinFreeBoxKeys;
                    if (needFree && PlaceOnSide(key, pools, side, Free, weight, result, random)) { freeBoxKeys++; continue; }
                    PlaceOnSide(key, pools, side, Any, weight, result, random);
                    continue;
                }
                int where = key == ItemKind.RoomKey ? Reachable : Free;
                if (side == 0 && random.Next(2) == 0 && PlaceInBox(key, openBoxes, result, random)) continue;
                if (PlaceOnSide(key, pools, side, where, weight, result, random)) continue;
                PlaceInBox(key, openBoxes, result, random);
            }
            return result;
        }

        private const int Reachable = 0, Free = 1, Any = 2;

        // A dead explorer's key goes back onto a key spot (the user, 2026-12-04: “玩家死亡身上所携带的钥匙会散落在地图
        // 各处”; MatchRules.Death.cs). Drawn as a match lays its keys out (step 3 above): two in ten in the yards, the
        // rest indoors, a tabletop indoors weighing more than the floor; a room key never behind a door that is still
        // locked, a garden key neither there nor in the main garden, a box key anywhere; and on the other side when
        // its own has no spot left. `taken`: the spots something lies on now. `shutRooms`: the rooms still locked.
        // The spot, or -1: there is none for this key.
        public static int RespotKey(ItemKind key, IReadOnlyList<string> spotGroups, IReadOnlyList<bool> spotOnTop,
            IReadOnlyList<bool> taken, ICollection<string> shutRooms, Settings settings, Random random)
        {
            if (spotGroups == null) throw new ArgumentNullException(nameof(spotGroups));
            if (random == null) throw new ArgumentNullException(nameof(random));
            settings = settings ?? new Settings();
            int first = random.NextDouble() < settings.OutdoorKeyShare ? 1 : 0;
            for (int turn = 0; turn < 2; turn++)
            {
                int side = turn == 0 ? first : 1 - first;
                double total = 0;
                for (int pass = 0; pass < 2; pass++)
                {
                    // First the weights are added up, then the spot is drawn among them.
                    double pick = pass == 0 ? 0 : random.NextDouble() * total;
                    int chosen = -1;
                    for (int i = 0; i < spotGroups.Count; i++)
                    {
                        string group = spotGroups[i];
                        bool yard = Array.IndexOf(settings.Yards, group) >= 0;
                        if ((yard ? 1 : 0) != side || (taken != null && i < taken.Count && taken[i])) continue;
                        if (key != ItemKind.BoxKey && shutRooms != null && shutRooms.Contains(group)) continue;
                        if (key == ItemKind.GardenKey && group == settings.MainGarden) continue;
                        double weight = !yard && spotOnTop != null && i < spotOnTop.Count && spotOnTop[i] ? settings.TabletopWeight : 1;
                        if (pass == 0) { total += weight; continue; }
                        chosen = i;
                        pick -= weight;
                        if (pick < 0) break;
                    }
                    if (pass == 1 && chosen >= 0) return chosen;
                    if (total <= 0) break;
                }
            }
            return -1;
        }

        // On a spot of that side, or of the other side if that one is full.
        private static bool PlaceOnSide(ItemKind key, List<int>[,] pools, int side, int pool, double[] weight, Result result, Random random) =>
            PlaceOnSpot(key, pools[side, pool], weight, result, random) || PlaceOnSpot(key, pools[1 - side, pool], weight, result, random);

        // On one of the free spots, drawn by weight.
        private static bool PlaceOnSpot(ItemKind key, List<int> spots, double[] weight, Result result, Random random)
        {
            double total = 0;
            foreach (int spot in spots)
                if (!result.SpotKeys[spot].HasValue) total += weight[spot];
            if (total <= 0) return false;
            double pick = random.NextDouble() * total;
            int chosen = -1;
            foreach (int spot in spots)
            {
                if (result.SpotKeys[spot].HasValue) continue;
                chosen = spot;
                pick -= weight[spot];
                if (pick < 0) break;
            }
            result.SpotKeys[chosen] = key;
            return true;
        }

        private static bool PlaceInBox(ItemKind key, List<int> boxes, Result result, Random random)
        {
            var free = new List<int>();
            foreach (int box in boxes)
                if (Count(result.ContainerItems[box]) < MatchRules.ContainerCapacity) free.Add(box);
            if (free.Count == 0) return false;
            Put(result.ContainerItems[free[random.Next(free.Count)]], key, random);
            return true;
        }

        // Into a random free place of the three, so that things do not always sit on the left.
        private static void Put(ItemKind?[] places, ItemKind kind, Random random)
        {
            var free = new List<int>();
            for (int i = 0; i < places.Length; i++)
                if (!places[i].HasValue) free.Add(i);
            places[free[random.Next(free.Count)]] = kind;
        }

        private static int Count(ItemKind?[] places)
        {
            int count = 0;
            foreach (var item in places)
                if (item.HasValue) count++;
            return count;
        }

        private static List<int> Indices(int count)
        {
            var list = new List<int>(count);
            for (int i = 0; i < count; i++) list.Add(i);
            return list;
        }

        private static void Shuffle<T>(List<T> list, Random random, int from = 0)
        {
            for (int i = list.Count - 1; i > from; i--)
            {
                int j = random.Next(from, i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }
    }
}
