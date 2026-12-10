using System;
using System.Collections.Generic;

namespace HakoOnna.Rules
{
    // What the things in the bag do (rework 2.1, 2.6, section 3, 7.6–7.15). Every number is a playtest placeholder
    // that GameConfig carries (ToItemSettings).
    public sealed class ItemSettings
    {
        // The talisman on her container (rework 2.1).
        public double SealSeconds = 20;

        // Freeing oneself while she holds one (rework section 3): the keys, in order, within the time
        // (the user, 2026-12-04: “改成按顺序在3秒内按完”; it was 2; 2026-12-09: 60 % of it, “QTE的输入时间改成原来的60％”).
        public double SelfRescueSeconds = 1.8;
        public double SelfRescueGrace = .25;      // on top, for the network's delay
        public int SelfRescueKeyCount = 3;
        public int SelfRescueKeys = 4;            // how many different keys the row is drawn from (Q, E, R, F)

        // Freeing oneself at the container she hides in (MatchRules.OpenRescue.cs; the user, 2026-12-04:
        // “开箱开到郁子有QTE 改成1.5秒内的 按一个按键”): one of the same keys within the time.
        public double OpenRescueSeconds = .9;     // 2026-12-09: 60 % of the 1.5 s
        public double OpenRescueGrace = .25;      // 【占位】 on top, for the network's delay
        // 【建议】 Only with a charm or a talisman in the bag, and it is spent, as in a hunt. Off: anyone gets the
        // key, and nothing is spent.
        public bool OpenRescueNeedsCharm = true;

        // The tonic (rework 7.6): running costs nothing for this long.
        public double TonicSeconds = 15;

        // Healing (MatchRules.Healing.cs; the user, 2026-12-09: “绷带回40滴血 急救箱回满”). The holds are 【建议】.
        public int BandageHealth = 40;
        public double BandageSeconds = 3;
        public double FirstAidSeconds = 6;
        public double HealReach = 2;              // a teammate this close, aimed at

        // The things that tell something about her (rework 7.6, 7.8, 7.15): how long before each can be used again.
        // The mirror, the frame and the sheet waited three minutes until the first playtest (the user, 2026-12-04: one).
        public double DipNeedleCooldown = 60;
        public double BloodMirrorCooldown = 60;
        public double PhotoFrameCooldown = 60;
        public double KokkuriCooldown = 60;
        // The thermometer's middle step (rework 7.6): enough for the special transfer, which is not built yet.
        public double TransferThreshold = 30;

        // The weapons (rework 2.6): what a blow takes off her, and how soon the next one comes. The damage is the
        // user's of 2026-12-04, after the first playtest (it was 2, 2, 3 and 10 a shell, against her 300).
        public double KamaDamage = 20, KamaSeconds = 1;    // no faster than the approved swings (ExplorerHands)
        public double BokkenDamage = 20, BokkenSeconds = 1.55;
        public double NataDamage = 30, NataSeconds = 1.35;
        public double ShellDamage = 50, ShotSeconds = .65;
        public int Chambers = 2;                  // the shotgun's two barrels
        public int ShellsPerBox = 2;              // the user, 2026-12-04 (it was 4)

        // The flashlight's charge (rework 7.9): seconds of light on a full battery.
        public double LampSeconds = 360;

        // The walkie-talkies (rework 7.4, 7.9): how many a match hands out at the start (MatchRules.PickRadioSeats;
        // the user, 2026-12-04: a fixed two), and the seconds of talking on a full battery.
        public int Radios = 2;
        public double RadioSeconds = 180;

        // The trap (rework 7.12): whoever steps in it moves at this share of their speed for this long.
        public double TrapSpeed = .4;
        public double TrapSeconds = 5;

        // Miho's camera (rework 7.14): pictures on one roll of film (the user, 2026-12-04: one; it was three).
        public int ShotsPerRoll = 1;
    }

    public enum OfudaResult { Rejected, Wasted, Sealed, Banished }

    public sealed partial class MatchRules
    {
        private ItemSettings items = new ItemSettings();
        private readonly Dictionary<ItemKind, double> usableAt = new Dictionary<ItemKind, double>();
        private readonly Dictionary<int, double> swingAt = new Dictionary<int, double>();
        private readonly Dictionary<int, double> lampLeft = new Dictionary<int, double>();
        private readonly Dictionary<int, double> tonicUntil = new Dictionary<int, double>();
        private int sealBox = -1;
        private double sealUntil, snaredUntil;
        private int[] rescueKeys;
        private int rescueFor = -1, rescueNext;
        private double rescueEndsAt, rescueGrab = double.NaN;
        private int looseShells;

        public ItemSettings Items
        {
            get => items;
            set => items = value ?? throw new ArgumentNullException(nameof(value));
        }

        // From AdvanceTo.
        private void AdvanceItems()
        {
            // The first talisman burns away when its time is up, and whenever she is no longer in there (the final
            // hunt takes her out of any seal).
            if (sealBox >= 0 && (now >= sealUntil || hakoOnna == null || hakoOnna.ContainerId != sealBox)) sealBox = -1;
            if (rescueFor >= 0 && (held != rescueFor || now > rescueEndsAt)) rescueFor = -1;
        }

        private bool Holder(int playerId, ItemKind kind, out Player player) =>
            Carrier(playerId, out player) && !player.SearchContainerId.HasValue && player.Has(kind);

        // ---------------------------------------------------------------- the talisman on her container (2.1)

        // The container a first talisman holds her in (-1: none). She cannot move, cannot come out, and nobody can
        // open it, until the time runs out or a second one is stuck on.
        public int SealedContainer => sealBox;

        public double SealLeft => sealBox >= 0 ? Math.Max(0, sealUntil - now) : 0;

        // A talisman carried is stuck on a container, unopened. Wasted: she is not in it and the talisman burns.
        // Sealed: the first one on her container. Banished: the second one while the first still holds, and everyone
        // alive has won (the caller checks the ending).
        public OfudaResult StickOfuda(int playerId, int containerId)
        {
            if (SealVoid || !Holder(playerId, ItemKind.Ofuda, out var player) ||
                !containers.TryGetValue(containerId, out var box) || box.IsOpen ||
                box.Caught)   // she has someone at it and their key is awaited (MatchRules.OpenRescue.cs)
                return OfudaResult.Rejected;
            player.TryConsume(ItemKind.Ofuda);
            if (sealBox == containerId)
            {
                sealBox = -1;
                DeclareWin(Ending.Seal, playerId);
                return OfudaResult.Banished;
            }
            if (hakoOnna == null || Phase != HuntPhase.Hidden || hakoOnna.ContainerId != containerId)
                return OfudaResult.Wasted;
            // Whoever was at the container is pushed off it: nobody opens a sealed one.
            if (box.SearcherId.HasValue && players.TryGetValue(box.SearcherId.Value, out var searcher)) CloseSearch(searcher, box);
            sealBox = containerId;
            sealUntil = now + items.SealSeconds;
            return OfudaResult.Sealed;
        }

        // ---------------------------------------------------------------- talismans and charms against her hands

        // A talisman carried is stuck on her while she is out (rework section 3). True: it is spent, and the caller
        // throws her back (Repel), which frees whoever she holds. On her way back (Returning) it still dazes her.
        public bool SpendOfudaOnHer(int playerId)
        {
            if ((Phase != HuntPhase.Hunting && Phase != HuntPhase.Holding && Phase != HuntPhase.Returning) || IsHeld(playerId) ||
                !Holder(playerId, ItemKind.Ofuda, out var player)) return false;
            return player.TryConsume(ItemKind.Ofuda);
        }

        // She has just taken hold of someone. If they carry a charm or a talisman they get one try at freeing
        // themselves: the keys to press, in order (0 .. SelfRescueKeys - 1), or null. Once per grab.
        public int[] OfferSelfRescue(Random random)
        {
            if (random == null) throw new ArgumentNullException(nameof(random));
            if (Phase != HuntPhase.Holding || held < 0 || rescueGrab == phaseEndsAt ||
                !players.TryGetValue(held, out var player) || (!player.Has(ItemKind.Omamori) && !player.Has(ItemKind.Ofuda)))
                return null;
            rescueGrab = phaseEndsAt;
            rescueFor = held;
            rescueNext = 0;
            rescueEndsAt = now + items.SelfRescueSeconds + items.SelfRescueGrace;
            rescueKeys = new int[Math.Max(1, items.SelfRescueKeyCount)];
            for (int i = 0; i < rescueKeys.Length; i++) rescueKeys[i] = random.Next(Math.Max(1, items.SelfRescueKeys));
            return (int[])rescueKeys.Clone();
        }

        // The one she holds pressed a key. -1: wrong or too late, and this grab has no second try (nothing is spent);
        // 0: right so far; 1: the row is done: the charm (or, without one, a talisman) is spent and the caller throws
        // her back (Repel, with SelfRescueSpentOfuda: a talisman spent so ends the hunt, the user, 2026-12-10).
        public int PressSelfRescue(int playerId, int key)
        {
            if (rescueFor < 0 || rescueFor != playerId || held != playerId) return -1;
            if (now > rescueEndsAt || key != rescueKeys[rescueNext])
            {
                rescueFor = -1;
                return -1;
            }
            if (++rescueNext < rescueKeys.Length) return 0;
            rescueFor = -1;
            var player = players[playerId];
            // The charm first: the talismans are the team's way of sealing her (rework 7.6).
            if (player.TryConsume(ItemKind.Omamori)) SelfRescueSpentOfuda = false;
            else if (player.TryConsume(ItemKind.Ofuda)) SelfRescueSpentOfuda = true;
            else return -1;
            return 1;
        }

        // What the last row of keys that freed someone spent: a talisman (true) or a charm (false).
        public bool SelfRescueSpentOfuda { get; private set; }

        // ---------------------------------------------------------------- the tonic (7.6)

        public bool DrinkTonic(int playerId)
        {
            if (!Holder(playerId, ItemKind.Tonic, out var player) || !player.TryConsume(ItemKind.Tonic)) return false;
            tonicUntil[playerId] = now + items.TonicSeconds;
            return true;
        }

        // Running costs this explorer nothing just now.
        public bool Tireless(int playerId) => tonicUntil.TryGetValue(playerId, out double until) && now < until;

        // ---------------------------------------------------------------- the things that tell about her

        private double CooldownOf(ItemKind kind) =>
            kind == ItemKind.DipNeedle ? items.DipNeedleCooldown : kind == ItemKind.BloodMirror ? items.BloodMirrorCooldown :
            kind == ItemKind.PhotoFrame ? items.PhotoFrameCooldown : kind == ItemKind.Kokkuri ? items.KokkuriCooldown : -1;

        // Seconds until the thing can be used again. It goes with the thing, whoever carries it: there is one of each.
        public double UseLeft(ItemKind kind) => usableAt.TryGetValue(kind, out double at) ? Math.Max(0, at - now) : 0;

        // The dip needle, the blood mirror, her photo frame or the kokkuri sheet is used by someone carrying it.
        // True: its wait starts now and the caller works out what it shows.
        public bool UseIntel(int playerId, ItemKind kind)
        {
            double wait = CooldownOf(kind);
            if (wait < 0 || UseLeft(kind) > 0 || !Holder(playerId, kind, out _)) return false;
            usableAt[kind] = now + wait;
            return true;
        }

        // The thermometer (rework 7.6): 0 not enough for the special transfer, 1 enough for that but not for a hunt,
        // 2 enough for a hunt. Never the number itself.
        public int EnergyStep => energy >= hunt.HuntThreshold ? 2 : energy >= items.TransferThreshold ? 1 : 0;

        // ---------------------------------------------------------------- the weapons (2.6)

        public static bool IsMelee(ItemKind kind) => kind == ItemKind.Nata || kind == ItemKind.Kama || kind == ItemKind.Bokken;

        public double DamageOf(ItemKind kind) =>
            kind == ItemKind.Kama ? items.KamaDamage : kind == ItemKind.Bokken ? items.BokkenDamage :
            kind == ItemKind.Nata ? items.NataDamage : kind == ItemKind.Shotgun ? items.ShellDamage : 0;

        private double PaceOf(ItemKind kind) =>
            kind == ItemKind.Kama ? items.KamaSeconds : kind == ItemKind.Bokken ? items.BokkenSeconds :
            kind == ItemKind.Nata ? items.NataSeconds : items.ShotSeconds;

        // The shells in the shotgun's two barrels. There is one shotgun in a match, so they are the match's.
        public int Loaded { get; private set; }

        // Shells out of an opened box, kept with the gun.
        public int LooseShells => looseShells;

        // A swing of a blade or the sword, or a shot: true when it happens now (not sooner than the weapon's pace).
        // A shot takes a shell out of the barrels. Whether it hits her is the caller's to find out (Damage).
        public bool Swing(int playerId, ItemKind weapon)
        {
            if ((!IsMelee(weapon) && weapon != ItemKind.Shotgun) || !Holder(playerId, weapon, out _) || IsHeld(playerId) ||
                (swingAt.TryGetValue(playerId, out double at) && now < at)) return false;
            if (weapon == ItemKind.Shotgun)
            {
                if (Loaded <= 0) return false;
                Loaded--;
            }
            swingAt[playerId] = now + PaceOf(weapon);
            return true;
        }

        public bool CanReload(int playerId) =>
            Holder(playerId, ItemKind.Shotgun, out var player) && Loaded < items.Chambers &&
            (looseShells > 0 || player.Has(ItemKind.ShellBox));

        // The barrels are filled from the loose shells; a box carried is opened when those run short.
        public bool Reload(int playerId)
        {
            if (!CanReload(playerId)) return false;
            var player = players[playerId];
            while (Loaded < items.Chambers)
            {
                if (looseShells <= 0)
                {
                    if (!player.TryConsume(ItemKind.ShellBox)) break;
                    looseShells += Math.Max(1, items.ShellsPerBox);
                }
                looseShells--;
                Loaded++;
            }
            return true;
        }

        // ---------------------------------------------------------------- the flashlight's charge (7.9)

        // 1 full, 0 flat. Each explorer's own: the charge stays with the explorer, not with the flashlight.
        public double LampCharge(int playerId) =>
            items.LampSeconds <= 0 ? 1 : (lampLeft.TryGetValue(playerId, out double left) ? left : items.LampSeconds) / items.LampSeconds;

        // The flashlight burned for `seconds`. False: it is flat and goes out.
        public bool BurnLamp(int playerId, double seconds)
        {
            if (items.LampSeconds <= 0) return true;
            double left = Math.Max(0, (lampLeft.TryGetValue(playerId, out double had) ? had : items.LampSeconds) - Math.Max(0, seconds));
            lampLeft[playerId] = left;
            return left > 0;
        }

        // One battery from the bag: the flashlight is full again (the old one is thrown away).
        public bool SwapBattery(int playerId)
        {
            if (!Holder(playerId, ItemKind.Flashlight, out var player) || LampCharge(playerId) >= 1 ||
                !player.TryConsume(ItemKind.Batteries)) return false;
            lampLeft[playerId] = items.LampSeconds;
            return true;
        }

        // ---------------------------------------------------------------- the trap (7.12)

        // The explorer sets down the trap they carry. Where it lies and who steps in it is the caller's.
        public bool SetTrap(int playerId) => Holder(playerId, ItemKind.Trap, out var player) && player.TryConsume(ItemKind.Trap);

        // She stepped in a trap: slow for a while (HuntSpeedFactor), also on her way back (Returning).
        public void SnareHer()
        {
            if (Phase == HuntPhase.Hunting || Phase == HuntPhase.Emerging || Phase == HuntPhase.Returning)
                snaredUntil = now + items.TrapSeconds;
        }

        public bool Snared => now < snaredUntil;

        private double TrapFactor => Snared ? items.TrapSpeed : 1;

        // ---------------------------------------------------------------- Miho's camera (7.14)

        // Pictures left on the roll in the camera. There is one camera in a match.
        public int Shots { get; private set; }

        // A roll of film from the bag goes into the empty camera.
        public bool LoadFilm(int playerId)
        {
            if (Shots > 0 || !Holder(playerId, ItemKind.Camera, out var player) || !player.TryConsume(ItemKind.Film)) return false;
            Shots = Math.Max(1, items.ShotsPerRoll);
            return true;
        }

        // The shutter: one picture off the roll. What is in it is the caller's to find out.
        public bool TakePicture(int playerId)
        {
            if (Shots <= 0 || !Holder(playerId, ItemKind.Camera, out _) || IsHeld(playerId)) return false;
            Shots--;
            return true;
        }

        // ---------------------------------------------------------------- routes that can no longer be finished

        // How many of a kind are left in the house: in the containers and in the bags of the explorers still inside
        // (what the escaped carried is gone; of what the taken carried, only what found no place in her container,
        // MatchRules.Death.cs). What lies on the floor is the caller's to add.
        public int CountInHouse(ItemKind kind)
        {
            int count = 0;
            foreach (var box in containers.Values)
                foreach (var item in box.Slots)
                    if (item == kind) count++;
            foreach (var player in players.Values)
            {
                if (player.Role != Role.Explorer) continue;
                // Place by place: what does not stack lies in several (CountOf only reads the first).
                for (int i = 0; i < player.Items.Length; i++)
                    if (player.Items[i] == kind) count += player.Count(i);
            }
            return count;
        }

        // A route is void once what it still needs no longer exists (rework 2.1, 2.2, 2.6). `loose`: how many of a
        // kind lie on the floor (null: none). `gateVoid`: the gate is still locked and its key is gone for good, which
        // only the game knows (the safe and the gate are not in the rules). `gardenShut`: every door to the main garden
        // is still locked, which again only the game knows; the well is in there (rework 2.2, 2026-12-03).
        public bool RouteVoid(Ending route, Func<ItemKind, int> loose = null, bool gateVoid = false, bool gardenShut = false)
        {
            int Left(ItemKind kind) => CountInHouse(kind) + (loose != null ? loose(kind) : 0);
            switch (route)
            {
                case Ending.Escape:
                    return gateVoid;
                case Ending.Seal:
                    // Two talismans for a seal not begun, one while the first holds; none at all once the fire is lit.
                    return SealVoid || Left(ItemKind.Ofuda) < (sealBox >= 0 ? 1 : 2);
                case Ending.Burn:
                    if (Fire == FireStage.Burning) return false;
                    if (!RemainsRaised)
                    {
                        // Nobody can reach the well any more: the garden's doors are locked and their keys are gone.
                        if (gardenShut && Left(ItemKind.GardenKey) == 0) return true;
                        if ((!pulleyOn && Left(ItemKind.Pulley) == 0) || (!ropeOn && Left(ItemKind.Rope) == 0) ||
                            (!bucketOn && Left(ItemKind.Bucket) == 0)) return true;
                    }
                    else if (Fire == FireStage.Empty && Left(ItemKind.Remains) == 0) return true;
                    // The woodshed has given its two armfuls and none is left (2026-12-05).
                    if (Fire < FireStage.Wood && WoodshedEmpty && Left(ItemKind.Firewood) == 0) return true;
                    if (Fire < FireStage.Gasoline && Left(ItemKind.Gasoline) == 0) return true;
                    return Left(ItemKind.Matches) == 0;
                case Ending.Kill:
                    // No weapon left, or every other route is void (the shotgun without shells still counts: 2.6).
                    if (Left(ItemKind.Nata) + Left(ItemKind.Kama) + Left(ItemKind.Bokken) + Left(ItemKind.Shotgun) == 0) return true;
                    return gateVoid && RouteVoid(Ending.Seal, loose) && RouteVoid(Ending.Burn, loose, false, gardenShut);
                default:
                    return false;
            }
        }

        // ---------------------------------------------------------------- the routes' tasks (7.11)

        // Has anyone still in the house got one of these? The first talisman, well part or weapon opens its route's
        // tasks for the whole team.
        public bool AnyoneCarries(params ItemKind[] kinds)
        {
            foreach (var player in players.Values)
            {
                if (player.Role != Role.Explorer) continue;
                foreach (var kind in kinds)
                    if (player.Has(kind)) return true;
            }
            return false;
        }
    }
}
