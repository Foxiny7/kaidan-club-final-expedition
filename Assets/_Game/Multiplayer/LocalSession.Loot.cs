using System;
using System.Collections.Generic;
using System.Linq;
using HakoOnna.Art;
using HakoOnna.Rules;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // What a match puts in the house when it starts (V1.4 3.6; the rules are ItemPlacement): locked rooms and
    // containers, the things in the containers, the keys on the key spots. The server decides once per match and tells
    // every client what everyone may know: the seed the things are laid out by, which padlocks hang, which doors are
    // locked. What lies in a container stays on the server until someone opens it (NetworkPlayer.Search.cs).
    // Later changes (a lock opened, a rattle, the map found) go to everyone as they happen.
    public sealed partial class LocalSession
    {
        private const string LootMessage = "Hako/Loot";
        private const string HouseEventMessage = "Hako/HouseEvent";

        internal enum HouseEvent : byte
        {
            BoxUnlocked, DoorUnlocked, GateUnlocked, MapFound, BoxRattled, GateRattled,
            // The diaries and the remains route (LocalSession.Remains.cs).
            // WoodTaken took the old WellRevealed's place (the well clue is gone, 2026-12-05): id = armfuls taken so far.
            DigitRuledOut, WoodTaken, WellPartFitted, RemainsRaised, FireFed, LargestPlaceKnown,
            // The talismans, the lamps, the routes' tasks and the traps (LocalSession.Items.cs).
            OfudaWasted, OfudaSealed, SealBroken, OfudaBanished, LampLit, LampOut, RouteOpened, TrapSprung, RouteVoided,
            // A container went empty / holds something again (LocalSession.BoxHolds.cs, the user 2026-12-05).
            BoxEmptied, BoxFilled,
        }

        // V1.4 3.3: the rooms a match may lock, each with its one door to the corridor.
        private static readonly (string room, string door)[] LockableRooms =
        {
            ("Nando", "Door_Nando_Rouka"), ("Benjo", "Door_Rouka_Benjo"), ("Furo", "Door_Rouka_Furo"),
        };
        // V1.4 3.4: the glass doors a garden key opens. The other locked doors of the house only rattle.
        // The user, 2026-12-05: the east engawa's north door to the back yard (GlassDoor_EngawaE_0) takes one too.
        private static readonly string[] GardenDoors = { "GlassDoor_Engawa_1", "GlassDoor_EngawaE_1", "GlassDoor_EngawaE_0" };
        // The two of them that open on the main garden, where the well is (the remains route).
        private static readonly string[] MainGardenDoors = { "GlassDoor_Engawa_1", "GlassDoor_EngawaE_1" };

        private Transform[] keySpots = Array.Empty<Transform>();
        private string[] keySpotGroups = Array.Empty<string>();
        private readonly List<NetworkObject> spawnedKeys = new List<NetworkObject>();
        private bool lootPlaced;
        private ItemKind?[] spotKeys;

        // The seed every screen lays a container's things out by (ContainerVisual.ShuffleItemSlots).
        internal int LootSeed { get; private set; }
        internal HouseGate Gate { get; private set; }
        // Rework 7.10: the house plan was found, so everyone's map works. It lies on the yamabushi (2026-12-04), not in
        // a container, and is picked up off the floor (NetworkPlayer.Ground.cs).
        internal bool TeamHasMap { get; private set; }
        // The map works once the plan is found; in the quick launches, which place nothing, from the start.
        internal bool MapAvailable => LootSeed == 0 || TeamHasMap;

        // Start, once the house is loaded.
        private void BindLoot(Transform houseRoot)
        {
            var gate = houseRoot.Find("Gameplay/Gate_Main");
            if (gate) Gate = gate.gameObject.AddComponent<HouseGate>();
            BindRemains(houseRoot);
            var spawns = houseRoot.Find("Gameplay/KeySpawns");
            if (!spawns) return;
            var spots = new List<Transform>();
            var groups = new List<string>();
            foreach (Transform group in spawns)
                foreach (Transform spot in group)
                {
                    spots.Add(spot);
                    groups.Add(group.name);
                }
            keySpots = spots.ToArray();
            keySpotGroups = groups.ToArray();
        }

        private int DoorIndex(string name) => Array.FindIndex(Doors, door => door.name == name);

        // The key that opens a locked door, or null for the doors that only rattle.
        internal ItemKind? DoorKey(int door)
        {
            if (door < 0 || door >= Doors.Length) return null;
            string name = Doors[door].name;
            if (Array.IndexOf(GardenDoors, name) >= 0) return ItemKind.GardenKey;
            foreach (var pair in LockableRooms)
                if (pair.door == name) return ItemKind.RoomKey;
            return null;
        }

        // Every match starts from the house as the scene has it: no padlocks, the three room doors unlocked, the
        // garden doors locked, the gate shut.
        private void ResetLoot()
        {
            lootPlaced = false;
            spotKeys = null;
            TeamHasMap = false;
            LootSeed = 0;
            ResetRemains();
            ResetItems();
            foreach (var key in spawnedKeys)
                if (key && key.IsSpawned) key.Despawn();
            spawnedKeys.Clear();
            if (Containers != null)
                foreach (var container in Containers) container.SetLockedImmediate(false);
            if (Doors != null)
            {
                foreach (var pair in LockableRooms) SetDoorLocked(DoorIndex(pair.door), false);
                foreach (string door in GardenDoors) SetDoorLocked(DoorIndex(door), true);
            }
            if (Gate) Gate.ResetMatch();
        }

        private void SetDoorLocked(int door, bool locked)
        {
            if (door >= 0 && Doors[door].Locked != locked) Doors[door].SetLocked(locked);
        }

        // Server, before any pawn exists: fresh rules with every container in them. `place`: lock and fill them and
        // pick the key spots as a match does (SpawnKeys puts the keys out); otherwise the containers are empty and
        // open, as the quick test launches expect.
        private void SetUpMatch(int explorers, bool place)
        {
            Rules = new MatchRules(Config.ToRulesSettings(), ItemKind.Gasoline);
            SetUpHunt();
            SetUpItems();
            SetUpDrops();   // what the taken leave behind (LocalSession.Drops.cs)
            // The safe's code: four different digits; the six diaries name the other six (MatchRules.Routes.cs).
            Rules.SetSafeCode(new System.Random(UnityEngine.Random.Range(1, int.MaxValue)));
            if (!place)
            {
                for (var i = 0; i < Containers.Length; i++) Rules.AddContainer(i);
                PlaceCorpse();   // the yamabushi (LocalSession.Corpse.cs)
                return;
            }
            LootSeed = UnityEngine.Random.Range(1, int.MaxValue);
            var placed = ItemPlacement.Generate(DescribeHouse(Routes, Doors, keySpotGroups, SpotsOnTop(Routes, keySpots, keySpotGroups), explorers), LootSeed);
            for (var i = 0; i < Containers.Length; i++)
            {
                var box = Rules.AddContainer(i);
                for (int place2 = 0; place2 < placed.ContainerItems[i].Length; place2++)
                    Rules.PutInContainer(i, place2, placed.ContainerItems[i][place2]);
                if (placed.ContainerLocked[i]) Rules.LockContainer(i);
                Containers[i].SetLockedImmediate(placed.ContainerLocked[i]);
            }
            PlaceCorpse();   // the yamabushi, apart from the containers' loot (LocalSession.Corpse.cs)
            foreach (string room in placed.LockedRooms)
                SetDoorLocked(DoorIndex(LockableRooms.First(pair => pair.room == room).door), true);
            spotKeys = placed.SpotKeys;
            lootPlaced = true;
        }

        // Server, once the network runs (the keys are network objects, lying on their spots like anything dropped):
        // the keys go out, and everyone already connected learns the locks.
        private void SpawnKeys()
        {
            if (!lootPlaced || spotKeys == null) return;
            for (int i = 0; i < keySpots.Length && i < spotKeys.Length; i++)
            {
                if (!spotKeys[i].HasValue) continue;
                var spot = keySpots[i];
                var key = Instantiate(GroundPrefab, spot.position + Vector3.up * GroundItem.DropHeight, spot.rotation).GetComponent<GroundItem>();
                key.DroppedKind = spotKeys[i].Value;
                key.NetworkObject.Spawn();
                spawnedKeys.Add(key.NetworkObject);
            }
            spotKeys = null;
            foreach (ulong client in manager.ConnectedClientsIds) SendLoot(client);
        }

        // Which key spots lie on a tabletop: more than 15 cm above the floor of their room (HouseGraph rooms[].center is
        // on the floor) or above the ground in the yards. The art puts floor spots within 2 cm of the floor and
        // tabletop spots 32 cm or more above it.
        internal static bool[] SpotsOnTop(HouseGraph routes, Transform[] spots, string[] groups)
        {
            var onTop = new bool[spots.Length];
            for (int i = 0; i < spots.Length && i < groups.Length; i++)
            {
                int room = routes ? routes.RoomIndex(groups[i]) : -1;
                float floor = room >= 0 ? routes.rooms[room].center.y : 0f;
                onTop[i] = spots[i].position.y - floor > TabletopAbove;
            }
            return onTop;
        }

        private const float TabletopAbove = .15f;

        // The house as the placement needs it: each container's room, floor and size, the key spots' groups and
        // tabletops, and the lockable rooms whose doors the scene has.
        internal static ItemPlacement.Input DescribeHouse(HouseGraph routes, DoorVisual[] doors, string[] spotGroups, bool[] spotOnTop, int explorers)
        {
            return new ItemPlacement.Input
            {
                Explorers = Mathf.Max(1, explorers),
                Containers = routes.containers.Select((container, index) => new ItemPlacement.ContainerInfo
                {
                    Room = routes.RoomOf(index) >= 0 ? routes.rooms[routes.RoomOf(index)].id : "",
                    GroundFloor = routes.RoomOf(index) < 0 || routes.rooms[routes.RoomOf(index)].floor == 0,
                    Long = IsLong(container),
                    NoGasoline = container.transform.parent.name == "Oku_Tansu_03",
                }).ToArray(),
                SpotGroups = spotGroups,
                SpotOnTop = spotOnTop,
                LockableRooms = LockableRooms.Where(pair => doors.Any(door => door.name == pair.door)).Select(pair => pair.room).ToArray(),
            };
        }

        // Room for the wooden sword and the shotgun (1.0 and 1.1 m) lying along the container.
        internal static bool IsLong(ContainerVisual container) =>
            Mathf.Max(container.ItemArea.width, container.ItemArea.height) >= 1.3f;

        internal static readonly string[] GardenDoorNames = GardenDoors;
        internal static string[] LockableDoorNames => LockableRooms.Select(pair => pair.door).ToArray();

        private void ListenToLoot()
        {
            var messages = manager.CustomMessagingManager;
            messages.RegisterNamedMessageHandler(LootMessage, ReceiveLoot);
            messages.RegisterNamedMessageHandler(HouseEventMessage, ReceiveHouseEvent);
            ListenToEnding();
            ListenToHunt();
            ListenToItems();
            ListenToVoice();
        }

        // Server: the locks as they are now, to one client (at match start, and to whoever connects later).
        private void SendLoot(ulong client)
        {
            if (!lootPlaced || !manager.IsServer || client == manager.LocalClientId) return;
            var boxes = Array.ConvertAll(Containers, container => (byte)(container.IsLocked ? 1 : 0));
            var doors = Array.ConvertAll(Doors, door => (byte)(door.Locked ? 1 : 0));
            using (var writer = new FastBufferWriter(boxes.Length + doors.Length + 64, Allocator.Temp))
            {
                writer.WriteValueSafe(LootSeed);
                writer.WriteValueSafe(boxes);
                writer.WriteValueSafe(doors);
                writer.WriteValueSafe(Gate && Gate.Unlocked);
                writer.WriteValueSafe(TeamHasMap);
                manager.CustomMessagingManager.SendNamedMessage(LootMessage, client, writer);
            }
        }

        private void ReceiveLoot(ulong sender, FastBufferReader reader)
        {
            if (manager.IsServer) return;
            try
            {
                reader.ReadValueSafe(out int seed);
                reader.ReadValueSafe(out byte[] boxes);
                reader.ReadValueSafe(out byte[] doors);
                reader.ReadValueSafe(out bool gateOpen);
                reader.ReadValueSafe(out bool map);
                LootSeed = seed;
                TeamHasMap = map;
                for (int i = 0; i < boxes.Length && i < Containers.Length; i++) Containers[i].SetLockedImmediate(boxes[i] != 0);
                for (int i = 0; i < doors.Length && i < Doors.Length; i++) SetDoorLocked(i, doors[i] != 0);
                if (Gate) Gate.SetUnlockedImmediate(gateOpen);
            }
            catch (OverflowException) { }
        }

        // Server: something about the house changed that everyone sees or hears.
        internal void Tell(HouseEvent what, int id = 0)
        {
            if (!manager.IsServer) return;
            HearHouseEvent(what, id);
            ApplyHouseEvent(what, id);
            using (var writer = new FastBufferWriter(16, Allocator.Temp))
            {
                writer.WriteValueSafe((byte)what);
                writer.WriteValueSafe(id);
                foreach (ulong client in manager.ConnectedClientsIds)
                    if (client != manager.LocalClientId)
                        manager.CustomMessagingManager.SendNamedMessage(HouseEventMessage, client, writer);
            }
        }

        private void ReceiveHouseEvent(ulong sender, FastBufferReader reader)
        {
            if (manager.IsServer) return;
            try
            {
                reader.ReadValueSafe(out byte what);
                reader.ReadValueSafe(out int id);
                ApplyHouseEvent((HouseEvent)what, id);
            }
            catch (OverflowException) { }
        }

        private void ApplyHouseEvent(HouseEvent what, int id)
        {
            if (ApplyRemainsEvent(what, id) || ApplyItemEvent(what, id) || ApplyHoldsEvent(what, id)) return;
            switch (what)
            {
                case HouseEvent.BoxUnlocked:
                    if (id >= 0 && id < Containers.Length) Containers[id].SetLocked(false);
                    break;
                case HouseEvent.BoxRattled:
                    if (id >= 0 && id < Containers.Length) Containers[id].RattleLock();
                    break;
                case HouseEvent.DoorUnlocked:
                    if (id >= 0 && id < Doors.Length)
                    {
                        Doors[id].SetLocked(false);
                        DoorFoley.Unlock(Doors[id]);
                    }
                    break;
                case HouseEvent.GateUnlocked:
                    if (Gate) Gate.Unlock();
                    break;
                case HouseEvent.GateRattled:
                    if (Gate) Gate.Rattle();
                    break;
                case HouseEvent.MapFound:
                    TeamHasMap = true;
                    break;
            }
        }

        // The model of a thing, lying down (Resources/Items), and the room it takes in a container.
        internal static GameObject ItemModel(ItemKind kind)
        {
            string model = GroundItem.Model(kind);
            return model == null ? null : Resources.Load<GameObject>("Items/" + model);
        }

        internal static Vector2 ItemFootprint(ItemKind kind)
        {
            var catalog = ItemArtCatalog.Load();
            var entry = catalog ? catalog.Find(GroundItem.Model(kind)) : null;
            return entry != null && entry.footprint.sqrMagnitude > 0f ? entry.footprint : ContainerVisual.DefaultItemSize;
        }
    }
}
