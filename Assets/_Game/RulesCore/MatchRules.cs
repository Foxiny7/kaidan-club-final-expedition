using System;
using System.Collections.Generic;

namespace HakoOnna.Rules
{
    public enum Role { Explorer, HakoOnna, Spectator }
    // New kinds go at the end: the numbers travel over the network and sit in the text table.
    public enum ItemKind
    {
        Gasoline, WhiteWoodenStake, RustyChain, Diary, GateKey, MaryDoll, Remains, Pliers, Flashlight,
        // V1.4 3.2: the keys.
        BoxKey, RoomKey, GardenKey,
        // Rework 2.4: what a match puts in the containers.
        Ofuda, WellClue, Bucket, Rope, Pulley, Matches, Tonic, Omamori, DipNeedle, BloodMirror, Thermometer,
        MetalDetector, Nata, Kama, Bokken, Shotgun, ShellBox, PhotoFrame, Batteries, Bag, Map, Trap, Film,
        // Rework 2.2: an armful from the woodshed (never in a container).
        Firewood,
        // Rework 7.16: the seventh diary, a torn calendar page.
        CalendarPage,
        // Rework 7.15: the kokkuri sheet. 7.13 / 7.14: what Miho and Naoki start with.
        Kokkuri, Camera, CarKey,
        // Rework 7.4: the walkie-talkie (MatchRules.Radio.cs).
        Radio,
        // 2026-12-09: what heals (MatchRules.Healing.cs).
        Bandage, FirstAidKit,
    }
    public enum WeaknessOutcome { Rejected, Consumed, HakoOnnaDefeated, ExplorerTaken }

    // Server-only state. Dispatch all commands and clock updates serially.
    public sealed partial class MatchRules
    {
        private readonly RulesSettings settings;
        private readonly ItemKind weakness;
        private readonly Dictionary<int, Player> players = new Dictionary<int, Player>();
        private readonly Dictionary<int, Container> containers = new Dictionary<int, Container>();
        private Player hakoOnna;
        private double now;

        public MatchRules(RulesSettings settings, ItemKind weakness)
        {
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
            if (!IsWeakness(weakness))
                throw new ArgumentOutOfRangeException(nameof(weakness));
            this.weakness = weakness;
        }

        // Seven places, the flashlight in one of them (V1.4 3.8 had six). Two bags at most (rework 7.3): the first one
        // carried adds two places, the second only one, so ten is the most and the number keys 1–9 and 0 reach every
        // place (the user, 2026-12-04, after the first playtest: “背满俩个信玄袋也改成10格，第二个袋子只加一个格”).
        public const int InventorySize = 7;
        public const int MaxBags = 2;
        public const int FirstBagSlots = 2, SecondBagSlots = 1;
        public const int MaxInventory = InventorySize + FirstBagSlots + SecondBagSlots;

        // How many places the bag has with that many bags carried: 7, 9, 10.
        public static int PlacesWith(int bags) =>
            InventorySize + (bags >= 1 ? FirstBagSlots : 0) + (bags >= 2 ? SecondBagSlots : 0);
        // V1.4 3.5: a container holds this many things, each in a place of its own.
        public const int ContainerCapacity = 3;
        // Player.Receive: taken without filling a place (a bag is worn, the map is the whole team's).
        public const int Absorbed = -2;

        // The team has the house plan (rework 7.10): one explorer took it, everyone may use the map.
        public bool TeamHasMap { get; private set; }

        // Any number of these lie in one place: the keys (V1.4 3.8), the batteries (rework 7.9), and since 2026-12-04
        // the matches and the omamori (the user: “火柴和电池的格子可堆叠，御守的格子可堆叠”). They are spent, dropped and
        // put into a container one at a time.
        public static bool Stacks(ItemKind kind) =>
            kind == ItemKind.BoxKey || kind == ItemKind.RoomKey || kind == ItemKind.GardenKey || kind == ItemKind.Batteries ||
            kind == ItemKind.Matches || kind == ItemKind.Omamori || kind == ItemKind.Bandage;

        public Player AddExplorer(int playerId, params ItemKind?[] items)
        {
            if (items.Length >= InventorySize)
                throw new ArgumentException("Leave room for the starting flashlight.", nameof(items));
            var slots = new ItemKind?[MaxInventory];
            items.CopyTo(slots, 0);
            slots[items.Length] = ItemKind.Flashlight;
            var player = new Player(this, Role.Explorer, slots);
            players.Add(playerId, player);
            fates[playerId] = Fate.Alive;
            return player;
        }

        public bool CanHideIn(int containerId) => !IsCorpse(containerId) &&   // never in the yamabushi (MatchRules.Corpse.cs)
            containers.TryGetValue(containerId, out var box) && !box.SearcherId.HasValue;

        public Player PlaceHakoOnna(int playerId, int containerId)
        {
            if (hakoOnna != null || !CanHideIn(containerId))
                throw new InvalidOperationException("Invalid initial Hako Onna placement.");

            var player = new Player(this, Role.HakoOnna, Array.Empty<ItemKind?>()) { ContainerId = containerId };
            players.Add(playerId, player);
            hakoOnna = player;
            return player;
        }

        public Container AddContainer(int containerId, params ItemKind[] items)
        {
            if (items.Length > ContainerCapacity)
                throw new ArgumentException("A container holds " + ContainerCapacity + " things.", nameof(items));
            var container = new Container();
            for (int i = 0; i < items.Length; i++) container.Slots[i] = items[i];
            containers.Add(containerId, container);
            return container;
        }

        // Match start: what the placement put in one of a container's places (ItemPlacement).
        public void PutInContainer(int containerId, int place, ItemKind? item) => containers[containerId].Slots[place] = item;

        // Match start (V1.4 3.1): a padlock hangs on it until someone spends a box key.
        public void LockContainer(int containerId)
        {
            if (!containers[containerId].Locked) LocksPlaced++;
            containers[containerId].Locked = true;
        }

        // The padlocks of this match: hung at the start, and opened since (her transfer cooldown goes by them).
        public int LocksPlaced { get; private set; }
        public int LocksOpened { get; private set; }

        // Her wait after a transfer now (RulesSettings.TransferCooldownFor).
        public double TransferCooldown => settings.TransferCooldownFor(LocksOpened, LocksPlaced);

        public bool IsLocked(int containerId) => containers.TryGetValue(containerId, out var box) && box.Locked;

        public bool BeginSearch(int playerId, int containerId)
        {
            if (!ReserveSearch(playerId, containerId)) return false;
            StartSearchClock(playerId, containerId);
            return true;
        }

        public bool ReserveSearch(int playerId, int containerId)
        {
            if (!players.TryGetValue(playerId, out var player) || player.Role != Role.Explorer ||
                player.SearchContainerId.HasValue || !containers.TryGetValue(containerId, out var container) ||
                container.SearcherId.HasValue || container.Locked || containerId == sealBox ||   // a sealed one stays shut (MatchRules.Items.cs)
                IsCorpse(containerId))   // the yamabushi is not searched, his things fall out (MatchRules.Corpse.cs)
                return false;

            player.SearchContainerId = containerId;
            container.SearcherId = playerId;
            container.SearchEndsAt = double.PositiveInfinity;
            return true;
        }

        public void StartSearchClock(int playerId, int containerId)
        {
            var container = containers[containerId];
            if (container.SearcherId != playerId || container.Unlocking || !double.IsPositiveInfinity(container.SearchEndsAt)) return;
            container.SearchStartedAt = now;
            container.SearchEndsAt = now + SearchSecondsOf(playerId);
        }

        // How long this explorer takes over a search and a padlock: the shared time over their own factor
        // (ExplorerStats, the user, 2026-12-09).
        public double SearchSecondsOf(int playerId) =>
            settings.SearchSeconds / (players.TryGetValue(playerId, out var player) ? player.Stats.Search : 1);

        public double UnlockSecondsOf(int playerId) =>
            settings.UnlockSeconds / (players.TryGetValue(playerId, out var player) ? player.Stats.Unlock : 1);

        // V1.4 3.1: holding E on a locked container with a box key in the bag. Not a search: nothing opens and she
        // takes nobody, but the container counts as being handled (no one else at it, she cannot move in) until the
        // lock is off or the explorer lets go (EndSearch). The key is spent when the time is up (AdvanceTo).
        public bool BeginUnlock(int playerId, int containerId)
        {
            if (!players.TryGetValue(playerId, out var player) || player.Role != Role.Explorer ||
                player.SearchContainerId.HasValue || !containers.TryGetValue(containerId, out var container) ||
                container.SearcherId.HasValue || !container.Locked || !player.Has(ItemKind.BoxKey))
                return false;

            player.SearchContainerId = containerId;
            container.SearcherId = playerId;
            container.Unlocking = true;
            container.SearchStartedAt = now;
            container.SearchEndsAt = now + UnlockSecondsOf(playerId);
            return true;
        }

        public bool EndSearch(int playerId, int containerId)
        {
            if (!players.TryGetValue(playerId, out var player) || player.SearchContainerId != containerId ||
                OpenGrabPending(playerId))   // she has them at it: there is no letting go (MatchRules.OpenRescue.cs)
                return false;

            CloseSearch(player, containers[containerId]);
            return true;
        }

        // The first thing in it, for callers that only ask whether it holds anything.
        public ItemKind? ContainerItem(int containerId) => containers[containerId].Item;

        public IReadOnlyList<ItemKind?> ContainerItems(int containerId) => containers[containerId].Items;

        public bool ExchangeWithContainer(int playerId, int containerId, int slot, bool take) =>
            ExchangeWithContainer(playerId, containerId, slot, take, -1) >= 0;

        // take: the thing in the container's place `place` (-1: the first there is) goes to the bag, into `slot` unless
        // it stacks or is absorbed. Otherwise one of what `slot` holds goes into the container's place `place` (-1: the
        // first free one). Returns the container's place that changed, or -1 when nothing moved.
        public int ExchangeWithContainer(int playerId, int containerId, int slot, bool take, int place)
        {
            if (!players.TryGetValue(playerId, out var player) || player.SearchContainerId != containerId ||
                !containers.TryGetValue(containerId, out var box) || !box.IsOpen ||
                slot < 0 || slot >= player.Capacity || place < -1 || place >= ContainerCapacity)
                return -1;

            if (take)
            {
                if (place < 0) place = Array.FindIndex(box.Slots, item => item.HasValue);
                if (place < 0 || !box.Slots[place].HasValue) return -1;
                var kind = box.Slots[place].Value;
                bool pending = player.SearchContainerId.HasValue;
                // Receive refuses while a search is on; this is the search's own exchange.
                player.SearchContainerId = null;
                int into = player.Receive(kind, slot, true);
                if (pending) player.SearchContainerId = containerId;
                if (into == -1) return -1;
                box.Slots[place] = null;
                return place;
            }

            if (place < 0) place = Array.FindIndex(box.Slots, item => !item.HasValue);
            if (place < 0 || box.Slots[place].HasValue || !player.Items[slot].HasValue) return -1;
            box.Slots[place] = player.Items[slot];
            player.Remove(slot);
            return place;
        }

        public void RemoveExplorer(int playerId)
        {
            if (!players.TryGetValue(playerId, out var player) || player.Role == Role.HakoOnna)
                return;
            // Not EndSearch: gone is gone, also while she has them at her opened container (MatchRules.OpenRescue.cs).
            if (player.SearchContainerId.HasValue)
                CloseSearch(player, containers[player.SearchContainerId.Value]);
            ReleaseIfHeld(playerId);
            players.Remove(playerId);
            // Still in the house when they went (a lost connection): out of the match.
            if (fates.TryGetValue(playerId, out var fate) && fate == Fate.Alive) fates[playerId] = Fate.Left;
        }

        public double SearchProgress(int containerId)
        {
            var container = containers[containerId];
            if (container.IsOpen)
                return 1;
            if (!container.SearcherId.HasValue || container.Unlocking)
                return 0;

            return (now - container.SearchStartedAt) / (container.SearchEndsAt - container.SearchStartedAt);
        }

        public void AdvanceTo(double serverSeconds)
        {
            if (!(serverSeconds >= now) || double.IsInfinity(serverSeconds))
                throw new ArgumentOutOfRangeException(nameof(serverSeconds));

            now = serverSeconds;
            foreach (var pair in containers)
            {
                var container = pair.Value;
                if (!container.SearcherId.HasValue || container.IsOpen || container.SearchEndsAt > now)
                    continue;

                var explorer = players[container.SearcherId.Value];
                if (container.Unlocking)
                {
                    // The key may have gone meanwhile only through a bug; the lock stays on then.
                    if (explorer.TryConsume(ItemKind.BoxKey))
                    {
                        container.Locked = false;
                        LocksOpened++;
                    }
                    CloseSearch(explorer, container);
                }
                else if (hakoOnna?.ContainerId == pair.Key)
                    OpenedOnHer(explorer, container);   // taken, unless a key can still free them (MatchRules.OpenRescue.cs)
                else
                {
                    container.Caught = false;   // she was in it and is gone (the final hunt): it opens like any other
                    container.IsOpen = true;
                }
            }
            AdvanceHunt();
            AdvanceItems();
        }

        public bool TryTransfer(int playerId, int destinationId)
        {
            if (!players.TryGetValue(playerId, out var player) || !player.ContainerId.HasValue ||
                player.ContainerId == destinationId || now < player.NextTransferAt ||
                sealBox >= 0 || !CanHideIn(destinationId) ||   // a talisman holds her where she is (MatchRules.Items.cs)
                OpenGrabVictim >= 0)   // she has someone at her opened container (MatchRules.OpenRescue.cs)
                return false;

            player.ContainerId = destinationId;
            player.NextTransferAt = now + TransferCooldown;
            return true;
        }

        public WeaknessOutcome UseWeakness(int explorerId, int itemIndex, int containerId)
        {
            if (!players.TryGetValue(explorerId, out var explorer) || explorer.Role != Role.Explorer ||
                itemIndex < 0 || itemIndex >= explorer.Inventory.Count || !containers.ContainsKey(containerId))
                return WeaknessOutcome.Rejected;

            var item = explorer.Inventory[itemIndex];
            if (!IsWeakness(item))
                return WeaknessOutcome.Rejected;

            explorer.Remove(itemIndex);
            if (hakoOnna?.ContainerId != containerId)
                return WeaknessOutcome.Consumed;

            if (item == weakness)
            {
                hakoOnna.ContainerId = null;
                return WeaknessOutcome.HakoOnnaDefeated;
            }

            TakeExplorer(explorer, containerId);
            return WeaknessOutcome.ExplorerTaken;
        }

        // Taken by her: any search ends and the player only watches from then on. Nobody stays behind in the
        // container: only she makes one deadly. What they carried is not gone with them any more (the user,
        // 2026-12-04; MatchRules.Death.cs): it falls around the body, or fills the container she took them into,
        // and their keys go back onto key spots. `containerId`: the container she takes them into when they are not
        // searching it (-1: wherever they are searching, if that is hers; otherwise none, an execution).
        // `floor`: their health ran out (MatchRules.Health.cs): everything falls where they stand, wherever that is.
        private void TakeExplorer(Player explorer, int containerId = -1, bool floor = false)
        {
            if (!floor && containerId < 0 && explorer.SearchContainerId is int at && hakoOnna?.ContainerId == at) containerId = at;
            if (explorer.SearchContainerId.HasValue)
                CloseSearch(explorer, containers[explorer.SearchContainerId.Value]);

            int playerId = -1;
            bool known = false;
            foreach (var pair in players)
                if (pair.Value == explorer) { playerId = pair.Key; known = true; break; }
            LeaveThings(playerId, explorer, containerId);
            explorer.Clear();
            explorer.Health = 0;
            explorer.Role = Role.Spectator;
            if (known) fates[playerId] = Fate.Taken;
            Died?.Invoke(LastDeath);
        }

        private static void CloseSearch(Player explorer, Container container)
        {
            explorer.SearchContainerId = null;
            container.SearcherId = null;
            container.IsOpen = false;
            container.Unlocking = false;
            container.Caught = false;
        }

        private static bool IsWeakness(ItemKind? item)
        {
            return item == ItemKind.Gasoline || item == ItemKind.WhiteWoodenStake || item == ItemKind.RustyChain;
        }

        public sealed class Player
        {
            private readonly MatchRules rules;
            private readonly int[] counts;

            internal Player(MatchRules rules, Role role, ItemKind?[] items)
            {
                this.rules = rules;
                Role = role;
                Items = (ItemKind?[])items.Clone();
                counts = new int[Items.Length];
                for (int i = 0; i < Items.Length; i++) counts[i] = Items[i].HasValue ? 1 : 0;
                Inventory = Array.AsReadOnly(Items);
                Capacity = Math.Min(InventorySize, Items.Length);
            }

            public Role Role { get; internal set; }
            public int? ContainerId { get; internal set; }
            // This explorer's own base numbers (ExplorerStats); everyone's until the game says whose seat it is.
            public ExplorerStats Stats { get; set; } = ExplorerStats.Plain;
            // Health (MatchRules.Health.cs): full at the start, none once taken.
            public int Health { get; internal set; } = MaxHealth;
            // Every place there could ever be (MaxInventory); the ones past Capacity stay empty.
            public IReadOnlyList<ItemKind?> Inventory { get; }
            // How many places the bag has now: seven, nine with one bag carried, ten with two (PlacesWith).
            public int Capacity { get; private set; }
            public int Bags { get; private set; }

            internal ItemKind?[] Items { get; }

            // How many lie in that place: more than one only for what stacks.
            public int Count(int slot) => slot >= 0 && slot < counts.Length ? counts[slot] : 0;

            public bool Has(ItemKind kind) => Array.IndexOf(Items, kind) >= 0;

            public int CountOf(ItemKind kind)
            {
                int index = Array.IndexOf(Items, kind);
                return index < 0 ? 0 : counts[index];
            }

            // Where a thing picked up would go: onto its own pile if it stacks, else the selected place if empty,
            // else the first empty one; -1 when the bag is full.
            public int PickupSlot(int selected, ItemKind kind)
            {
                if (Stacks(kind))
                {
                    int pile = Array.IndexOf(Items, kind);
                    if (pile >= 0) return pile;
                }
                return PickupSlot(selected);
            }

            public int PickupSlot(int selected)
            {
                if (selected >= 0 && selected < Capacity && !Items[selected].HasValue) return selected;
                for (int i = 0; i < Capacity; i++)
                    if (!Items[i].HasValue) return i;
                return -1;
            }

            // One of what that place holds (what stacks goes one at a time, V1.4 3.8).
            public bool TryDrop(int slot, out ItemKind kind)
            {
                kind = default;
                if (Role != Role.Explorer || SearchContainerId.HasValue ||
                    slot < 0 || slot >= Capacity || !Items[slot].HasValue) return false;
                kind = Items[slot].Value;
                Remove(slot);
                return true;
            }

            public int Receive(ItemKind kind, int selected) => Receive(kind, selected, false);

            // The place it went to; Absorbed for a bag (worn: more places) and the map (the team's from then on);
            // -1 when it cannot be taken.
            internal int Receive(ItemKind kind, int selected, bool fromSearch)
            {
                if (Role != Role.Explorer || (SearchContainerId.HasValue && !fromSearch) ||
                    selected < 0 || selected >= Capacity) return -1;
                if (kind == ItemKind.Bag)
                {
                    if (Bags >= MaxBags) return -1;
                    Bags++;
                    Capacity = Math.Min(Items.Length, PlacesWith(Bags));
                    return Absorbed;
                }
                if (kind == ItemKind.Map)
                {
                    rules.TeamHasMap = true;
                    return Absorbed;
                }
                int slot = PickupSlot(selected, kind);
                if (slot < 0) return -1;
                Items[slot] = kind;
                counts[slot]++;
                return slot;
            }

            // Spends one (a key on a lock, a match on a lamp). False when there is none.
            public bool TryConsume(ItemKind kind)
            {
                int slot = Array.IndexOf(Items, kind);
                if (slot < 0) return false;
                Remove(slot);
                return true;
            }

            internal void Remove(int slot)
            {
                if (--counts[slot] > 0) return;
                counts[slot] = 0;
                Items[slot] = null;
            }

            internal void Clear()
            {
                Array.Clear(Items, 0, Items.Length);
                Array.Clear(counts, 0, counts.Length);
            }

            internal int? SearchContainerId { get; set; }
            internal double NextTransferAt { get; set; }
        }

        public sealed class Container
        {
            internal Container()
            {
                Slots = new ItemKind?[ContainerCapacity];
                Items = Array.AsReadOnly(Slots);
            }

            // Place by place (the art's ItemSlot_0..2); a place taken from stays empty until something is put back.
            public IReadOnlyList<ItemKind?> Items { get; }
            public ItemKind? Item
            {
                get
                {
                    foreach (var item in Slots)
                        if (item.HasValue) return item;
                    return null;
                }
            }
            public int? SearcherId { get; internal set; }
            public bool IsOpen { get; internal set; }
            public bool Locked { get; internal set; }
            // The one at it is working the lock, not searching.
            public bool Unlocking { get; internal set; }
            // The search ended on her: the one at it has a key to press, until then (MatchRules.OpenRescue.cs).
            public bool Caught { get; internal set; }
            internal int RescueKey { get; set; }
            internal double CaughtUntil { get; set; }

            internal ItemKind?[] Slots { get; }
            internal double SearchStartedAt { get; set; }
            internal double SearchEndsAt { get; set; }
        }
    }
}
