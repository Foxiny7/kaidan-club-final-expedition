using System.Collections.Generic;
using HakoOnna.Art;
using HakoOnna.Rules;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // What the things in the bag leave in the house, on every screen (rework 2.1, 7.7, 7.11, 7.12; the rules are
    // MatchRules.Items.cs, the explorer's side NetworkPlayer.Items.cs): the talisman on her container, the oil lamps,
    // the traps on the floor, and which routes' tasks are open. The server decides; HouseEvents tell the clients,
    // which only show it.
    // A player who comes back after a lost connection is sent this state as it stands (LocalSession.Rejoin.cs).
    public sealed partial class LocalSession
    {
        private const string TrapMessage = "Hako/Trap";

        private sealed class Trap
        {
            public Vector3 At;
            public float Yaw;
            public bool Sprung;
            public GameObject Model;
        }

        private readonly List<Trap> traps = new List<Trap>();
        // Escape, Seal, Burn, Kill (Ending 1–4).
        private readonly bool[] routeOpen = new bool[4];
        private readonly bool[] routeVoid = new bool[4];
        private readonly Dictionary<ItemKind, int> looseItems = new Dictionary<ItemKind, int>();
        private OfudaSeal sealPaper;
        private float itemsTickedAt = -1f, sealShownUntil;
        private int itemTicks, lastHiddenBox = -1;
        private HuntPhase lastPhase;

        internal System.Random ItemRandom { get; } = new System.Random();
        // The container the first talisman holds her in (-1: none), as every screen knows it.
        internal int SealedBox { get; private set; } = -1;
        internal float SealLeft => SealedBox >= 0 ? Mathf.Max(0f, sealShownUntil - Time.unscaledTime) : 0f;
        // Rework 7.11: a route's tasks show once the team has opened it.
        internal bool RouteOpen(Ending route) => route >= Ending.Escape && route <= Ending.Kill && routeOpen[(int)route - 1];
        // A route that can no longer be finished (MatchRules.RouteVoid), as every screen knows it.
        internal bool RouteIsVoid(Ending route) => route >= Ending.Escape && route <= Ending.Kill && routeVoid[(int)route - 1];

        // Server, as a match's rules are made (SetUpMatch): the items' numbers from the config.
        private void SetUpItems()
        {
            Rules.Items = Config.ToItemSettings();
            Rules.DetectorSeconds = Config.detectorChargeSeconds;   // MatchRules.Detector.cs
            Rules.FirewoodPerMatch = Config.firewoodPerMatch;        // MatchRules.Routes.cs
            Rules.BurnSeconds = Config.burnSeconds;
        }

        // StartSession, once the network runs (from ListenToLoot).
        private void ListenToItems() =>
            manager.CustomMessagingManager.RegisterNamedMessageHandler(TrapMessage, ReceiveTrap);

        // A new match, on every machine (from ResetLoot): no talisman, no traps, every lamp out, no route open.
        private void ResetItems()
        {
            ResetBoxHolds();
            SealedBox = -1;
            if (sealPaper) Destroy(sealPaper.gameObject);
            sealPaper = null;
            StopSealPounding();
            foreach (var trap in traps)
                if (trap != null && trap.Model) Destroy(trap.Model);
            traps.Clear();
            for (int i = 0; i < routeOpen.Length; i++) routeOpen[i] = routeVoid[i] = false;
            foreach (var lamp in OilLampVisual.All) lamp.SetLit(false, true);
            lastPhase = HuntPhase.Hidden;
            lastHiddenBox = -1;
            itemTicks = 0;
        }

        private bool IsBox(int id) => Containers != null && id >= 0 && id < Containers.Length;

        private bool ApplyItemEvent(HouseEvent what, int id)
        {
            switch (what)
            {
                case HouseEvent.OfudaWasted:
                    // She is not in there: the talisman burns at once, and loudly (rework 2.1).
                    if (IsBox(id))
                    {
                        var wasted = OfudaSeal.Stick(Containers[id], 0);
                        if (wasted) wasted.Burn();
                        if (manager.IsServer) Hear(Containers[id].transform.position, Config.ofudaBurnEnergy);
                        ItemFoley.At(BoxFront(id), "Foley/Ofuda_Burn", .9f, 2f, 18f);
                    }
                    return true;
                case HouseEvent.OfudaSealed:
                    SealedBox = id;
                    sealShownUntil = Time.unscaledTime + Config.sealSeconds;
                    if (sealPaper) Destroy(sealPaper.gameObject);
                    sealPaper = IsBox(id) ? OfudaSeal.Stick(Containers[id], 0) : null;
                    // Her scream from inside (rework 2.1), then her fists on the inside for as long as it holds (the
                    // audio brief 8.2). The grab's shriek if the seal's own scream is missing.
                    if (IsBox(id))
                    {
                        if (!ItemFoley.At(BoxFront(id), "Foley/Seal_Scream", .9f, 2f, 22f))
                            ItemFoley.At(BoxFront(id), "Foley/HiderShriek", .9f, 2f, 22f);
                        StopSealPounding();
                        sealPounding = ItemFoley.Loop(BoxFront(id), "Foley/Seal_Pound_Loop", .7f, 1.5f, 14f);
                    }
                    return true;
                case HouseEvent.SealBroken:
                    if (IsBox(SealedBox)) ItemFoley.At(BoxFront(SealedBox), "Foley/Ofuda_Burn", .8f, 2f, 18f);
                    SealedBox = -1;
                    if (sealPaper) sealPaper.Burn();
                    sealPaper = null;
                    StopSealPounding();
                    return true;
                case HouseEvent.OfudaBanished:
                    // The ending shows both talismans on the container itself (EndingCinematic).
                    if (IsBox(id)) ItemFoley.At(BoxFront(id), "Foley/Seal_Finish", 1f, 2f, 26f);
                    SealedBox = -1;
                    if (sealPaper) Destroy(sealPaper.gameObject);
                    sealPaper = null;
                    StopSealPounding();
                    return true;
                case HouseEvent.LampLit:
                case HouseEvent.LampOut:
                    var lamp = OilLampVisual.ById(id);
                    if (!lamp) return true;
                    lamp.SetLit(what == HouseEvent.LampLit);
                    // A match struck and the wick catching; or, as she comes out, the flame guttering out.
                    ItemFoley.At(lamp.Wick ? lamp.Wick.position : lamp.transform.position,
                        what == HouseEvent.LampLit ? "Foley/Item_LampLight" : "Foley/Item_LampOut", .7f, 1.2f, 12f);
                    return true;
                case HouseEvent.RouteOpened:
                    if (id >= 1 && id <= routeOpen.Length) routeOpen[id - 1] = true;
                    return true;
                case HouseEvent.RouteVoided:
                    if (id >= 1 && id <= routeVoid.Length) routeVoid[id - 1] = true;
                    return true;
                case HouseEvent.TrapSprung:
                    if (id >= 0 && id < traps.Count && traps[id] != null)
                    {
                        ShowTrap(traps[id], true);
                        ItemFoley.At(traps[id].At + Vector3.up * .1f, "Foley/Item_TrapSnap", 1f, 2f, 20f);
                    }
                    return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- server, once per fixed update

        // Called by every explorer's pawn (NetworkPlayer.Items.cs); the first call of a fixed update does the work.
        internal void TickItems()
        {
            if (!manager || !manager.IsServer || Rules == null || Time.fixedTime == itemsTickedAt) return;
            itemsTickedAt = Time.fixedTime;
            if (MatchOver) return;
            Rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            // The first talisman's time ran out, or she was taken out of it (the final hunt): it burns away.
            if (SealedBox >= 0 && Rules.SealedContainer != SealedBox) Tell(HouseEvent.SealBroken, SealedBox);
            var phase = Rules.Phase;
            if (phase == HuntPhase.Hidden) lastHiddenBox = Rules.HakoOnnaContainer ?? lastHiddenBox;
            else if (lastPhase == HuntPhase.Hidden) DouseLamps(lastHiddenBox);
            lastPhase = phase;
            TickTraps(phase);
            if (++itemTicks % 25 == 0) OpenRoutes();
            if (itemTicks % 50 == 0) VoidRoutes();
            TickBoxHolds();
        }

        // Rework 2.1, 2.2, 2.6: a route whose things are gone is void, for good. Only in matches that placed things.
        private void VoidRoutes()
        {
            if (LootSeed == 0) return;
            looseItems.Clear();
            foreach (var spawned in manager.SpawnManager.SpawnedObjectsList)
                if (spawned.TryGetComponent<GroundItem>(out var item))
                    looseItems[item.Kind.Value] = (looseItems.TryGetValue(item.Kind.Value, out int had) ? had : 0) + 1;
            int Loose(ItemKind kind) => looseItems.TryGetValue(kind, out int lying) ? lying : 0;
            // The gate route: the key was taken out of the safe and nobody has it any more, with the gate still locked.
            bool gateVoid = Gate && !Gate.Unlocked && Safe && Safe.KeyTaken && Rules.CountInHouse(ItemKind.GateKey) + Loose(ItemKind.GateKey) == 0;
            // The remains route: the well is in the main garden; with both its doors still locked it takes a garden key
            // (the east engawa's north door opens on the back yard, not the garden: not counted).
            bool gardenShut = Doors != null && System.Array.TrueForAll(MainGardenDoors, name => DoorIndex(name) is int door && door >= 0 && Doors[door].Locked);
            for (var route = Ending.Escape; route <= Ending.Kill; route++)
                if (!routeVoid[(int)route - 1] && Rules.RouteVoid(route, Loose, gateVoid, gardenShut)) Tell(HouseEvent.RouteVoided, (int)route);
        }

        // Rework 7.7: as she comes out, the lit lamps of the room her container stands in go out. The corridors' stay.
        private void DouseLamps(int box)
        {
            int room = Routes ? Routes.RoomOf(box) : -1;
            if (room < 0) return;
            string id = Routes.rooms[room].id;
            foreach (var lamp in OilLampVisual.All)
                if (lamp.IsLit && !lamp.InCorridor && lamp.RoomId == id) Tell(HouseEvent.LampOut, lamp.Id);
        }

        internal bool LampLit(int id)
        {
            var lamp = OilLampVisual.ById(id);
            return lamp && lamp.IsLit;
        }

        // Rework 7.14 (Yuka): no door that a key opens is still locked. The doors that only rattle do not count.
        internal bool AllDoorsUnlocked()
        {
            for (int i = 0; i < Doors.Length; i++)
                if (Doors[i].Locked && DoorKey(i).HasValue) return false;
            return true;
        }

        // Rework 7.11: who opens which route's tasks. The gate route: someone comes up to the safe.
        private void OpenRoutes()
        {
            if (!routeOpen[0] && Safe)
            {
                var safe = Safe.transform.position;
                foreach (var pawn in NetworkPlayer.All)
                    if (pawn && pawn.CanBeGrabbed &&
                        Vector3.Distance(pawn.transform.position, safe) <= Config.taskSafeRange + 1f &&
                        Mathf.Abs(pawn.transform.position.y - safe.y) < 2f)
                    {
                        Tell(HouseEvent.RouteOpened, (int)Ending.Escape);
                        break;
                    }
            }
            if (!routeOpen[1] && Rules.AnyoneCarries(ItemKind.Ofuda)) Tell(HouseEvent.RouteOpened, (int)Ending.Seal);
            if (!routeOpen[2] && (Rules.AnyoneCarries(ItemKind.Bucket, ItemKind.Rope, ItemKind.Pulley) ||
                Rules.Installed(ItemKind.Bucket) || Rules.Installed(ItemKind.Rope) || Rules.Installed(ItemKind.Pulley)))
                Tell(HouseEvent.RouteOpened, (int)Ending.Burn);
            if (!routeOpen[3] && Rules.AnyoneCarries(ItemKind.Nata, ItemKind.Kama, ItemKind.Bokken, ItemKind.Shotgun))
                Tell(HouseEvent.RouteOpened, (int)Ending.Kill);
        }

        // 0 the ground floor, 1 upstairs; the storehouse counts as the ground floor (rework 7.6, the dip needle).
        internal int FloorAt(Vector3 point)
        {
            int room = Routes ? Routes.RoomAt(point) : -1;
            if (room >= 0) return FloorOfRoom(room);
            // Outside every room: against the lowest upstairs floor of the main house.
            float upstairs = float.MaxValue;
            if (Routes)
                foreach (var other in Routes.rooms)
                    if (other.building == 0 && other.floor > 0) upstairs = Mathf.Min(upstairs, other.center.y);
            return point.y > upstairs - .6f ? 1 : 0;
        }

        private int FloorOfRoom(int room) => Routes.rooms[room].building == 0 ? Routes.rooms[room].floor : 0;

        internal int FloorOfBox(int box)
        {
            int room = Routes ? Routes.RoomOf(box) : -1;
            return room >= 0 ? FloorOfRoom(room) : FloorAt(Containers[box].transform.position);
        }

        // Rework 7.15, the kokkuri sheet: the living explorer nearest to her in a straight line (-1: nobody).
        internal int NearestSeat(Vector3 hers)
        {
            int seat = -1;
            float best = float.MaxValue;
            foreach (var pawn in NetworkPlayer.All)   // also one whose connection is lost (NetworkPlayer.Rejoin.cs)
            {
                if (!pawn || !pawn.CanBeGrabbed) continue;
                float far = Vector3.Distance(pawn.transform.position, hers);
                if (far >= best) continue;
                best = far;
                seat = CharacterFor(pawn.MatchId);
            }
            return seat;
        }

        // Nobody opens a sealed container: whoever was working at it is pushed off.
        internal void PushOff(int box)
        {
            foreach (var pawn in NetworkPlayer.All.ToArray())
                if (pawn && pawn.IsSpawned) pawn.PushedOff(box);
        }

        private readonly List<ulong> detectorKeys = new List<ulong>();
        private readonly List<double> detectorFar = new List<double>();

        // The metal detector (rework 7.6; the user, 2026-12-04: “金属探测仪 改成最近的钥匙”, it was a random one): of the
        // keys lying loose in the house, the one nearest to `from` in a straight line (a ground item's network id; 0:
        // there is none). Box keys, room keys and garden keys (the user, 2026-12-06: “现在也能探测房间钥匙和户外钥匙”;
        // before, box keys only); not the gate key, whose gate is a task point already.
        internal ulong NearestKey(Vector3 from)
        {
            detectorKeys.Clear();
            detectorFar.Clear();
            foreach (var key in spawnedKeys)
            {
                if (!key || !key.IsSpawned || !key.TryGetComponent<GroundItem>(out var item) || !Detectable(item.Kind.Value)) continue;
                detectorKeys.Add(key.NetworkObjectId);
                detectorFar.Add(Vector3.Distance(key.transform.position, from));
            }
            int nearest = MatchRules.Nearest(detectorFar);
            return nearest < 0 ? 0 : detectorKeys[nearest];
        }

        private static bool Detectable(ItemKind kind) =>
            kind == ItemKind.BoxKey || kind == ItemKind.RoomKey || kind == ItemKind.GardenKey;

        // A screen that joined after diaries were read (NetworkPlayer.Safe.cs, the safe's snapshot): what the team
        // knows about the safe's code, so that its panel shows the same as everyone's (2026-12-04).
        internal void KnowSafeClues(int[] ruledOutDigits, int largestPlace)
        {
            if (manager.IsServer) return;
            if (ruledOutDigits != null)
                foreach (int digit in ruledOutDigits) ApplyRemainsEvent(HouseEvent.DigitRuledOut, digit);
            if (largestPlace > 0) ApplyRemainsEvent(HouseEvent.LargestPlaceKnown, largestPlace);
        }

        // ---------------------------------------------------------------- the traps (rework 7.12)

        // Server: a trap set down on the floor, for everyone to see (her too).
        internal void SetTrap(Vector3 at, float yaw)
        {
            int index = traps.Count;
            PutTrap(index, at, yaw);
            using (var writer = new FastBufferWriter(32, Allocator.Temp))
            {
                writer.WriteValueSafe(index);
                writer.WriteValueSafe(at);
                writer.WriteValueSafe(yaw);
                foreach (ulong client in manager.ConnectedClientsIds)
                    if (client != manager.LocalClientId)
                        manager.CustomMessagingManager.SendNamedMessage(TrapMessage, client, writer);
            }
        }

        private void ReceiveTrap(ulong sender, FastBufferReader reader)
        {
            if (manager.IsServer) return;
            try
            {
                reader.ReadValueSafe(out int index);
                reader.ReadValueSafe(out Vector3 at);
                reader.ReadValueSafe(out float yaw);
                if (index >= 0 && index < 64) PutTrap(index, at, yaw);
            }
            catch (System.OverflowException) { }
        }

        private void PutTrap(int index, Vector3 at, float yaw)
        {
            while (traps.Count <= index) traps.Add(null);
            if (traps[index] != null && traps[index].Model) Destroy(traps[index].Model);
            traps[index] = new Trap { At = at, Yaw = yaw };
            ShowTrap(traps[index], false);
            // The jaws pulled open until the catch holds them.
            ItemFoley.At(at + Vector3.up * .1f, "Foley/Item_TrapSet", .7f, 1.2f, 10f);
        }

        // Where a container's sounds come from: its middle, a little up.
        private Vector3 BoxFront(int id) => Containers[id].transform.position + Vector3.up * .6f;

        private AudioSource sealPounding;

        private void StopSealPounding()
        {
            if (sealPounding) Destroy(sealPounding.gameObject);
            sealPounding = null;
        }

        private static void ShowTrap(Trap trap, bool sprung)
        {
            trap.Sprung = sprung;
            if (trap.Model) Destroy(trap.Model);
            var prefab = Resources.Load<GameObject>(sprung ? "Items/Item_TrapSprung" : "Items/Item_Trap");
            if (!prefab) return;
            trap.Model = Instantiate(prefab, trap.At, Quaternion.Euler(0f, trap.Yaw, 0f));
            trap.Model.name = sprung ? "Trap (sprung)" : "Trap";
            foreach (var collider in trap.Model.GetComponentsInChildren<Collider>()) collider.enabled = false;
        }

        // Only she sets an open trap off now (the user, 2026-12-05: “捕兽夹改成只对郁子生效”): on a hunt, coming out or on
        // her way back. Explorers walk over them. The trap is spent once it has caught her.
        private void TickTraps(HuntPhase phase)
        {
            if (!(phase == HuntPhase.Emerging || phase == HuntPhase.Hunting || phase == HuntPhase.Returning) || !Hunt || !Hunt.Out)
                return;
            for (int i = 0; i < traps.Count; i++)
            {
                var trap = traps[i];
                if (trap == null || trap.Sprung) continue;
                var from = Hunt.ServerPosition - trap.At;
                if (Mathf.Abs(from.y) >= .8f || new Vector2(from.x, from.z).magnitude > Config.trapRadius + .2f) continue;
                Rules.SnareHer();
                Tell(HouseEvent.TrapSprung, i);
            }
        }
    }
}
