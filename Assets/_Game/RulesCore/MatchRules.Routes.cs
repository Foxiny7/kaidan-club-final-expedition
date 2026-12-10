using System;
using System.Collections.Generic;

namespace HakoOnna.Rules
{
    // What lies in the incinerator: the order is fixed (rework 2.2): remains, firewood, gasoline, then a match.
    public enum FireStage { Empty, Remains, Wood, Gasoline, Burning }

    // The safe's code and its six clues (rework 第 3 节第 4 条), and the remains route (rework 2.2): the well's three
    // parts, the salvage, the firewood and the fire (the well clue was taken out on 2026-12-05). Who stands where, what is aimed at and how long E
    // is held belong to the network side; here is only what has been done and what may be done next.
    public sealed partial class MatchRules
    {
        private int[] clueDigits = Array.Empty<int>();
        private bool pulleyOn, ropeOn, bucketOn;
        private double burnEndsAt;

        // ---------------------------------------------------------------- the safe's code and the diaries

        // Four different digits (0123 reads as 123); -1 until the match has one.
        public int SafeCode { get; private set; } = -1;

        // How many of the six diaries the team has read.
        public int CluesRead { get; private set; }

        // The digits the diaries read so far have ruled out, in the order they were read.
        public IReadOnlyList<int> RuledOut => new ArraySegment<int>(clueDigits, 0, CluesRead);

        // A new code: four of the ten digits, each once, in a random order. The six left over are the clues.
        public void SetSafeCode(Random random)
        {
            if (random == null) throw new ArgumentNullException(nameof(random));
            var digits = new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 };
            for (int i = digits.Length - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (digits[i], digits[j]) = (digits[j], digits[i]);
            }
            SafeCode = digits[0] * 1000 + digits[1] * 100 + digits[2] * 10 + digits[3];
            clueDigits = new int[6];
            Array.Copy(digits, 4, clueDigits, 0, 6);
            CluesRead = 0;
            LargestPlace = 0;
        }

        public bool OpensSafe(int guess) => SafeCode >= 0 && guess == SafeCode;

        // The explorer reads a diary they carry: it names one digit that is not in the code, a different one each
        // time, and the diary is used up (noted down for the whole team). -1: nothing to read.
        public int ReadDiary(int playerId)
        {
            if (CluesRead >= clueDigits.Length || !Carrier(playerId, out var player) || !player.TryConsume(ItemKind.Diary))
                return -1;
            return clueDigits[CluesRead++];
        }

        // The seventh diary (rework 7.16): which place of the code, 1 to 4 from the left, holds its largest digit.
        // 0 until somebody has read the calendar page.
        public int LargestPlace { get; private set; }

        // The explorer reads the calendar page they carry; it is used up. The place, or 0: nothing to read.
        public int ReadCalendarPage(int playerId)
        {
            if (SafeCode < 0 || !Carrier(playerId, out var player) || !player.TryConsume(ItemKind.CalendarPage)) return 0;
            string code = SafeCode.ToString("0000");
            int best = 0;
            for (int i = 1; i < code.Length; i++)
                if (code[i] > code[best]) best = i;
            return LargestPlace = best + 1;
        }

        // ---------------------------------------------------------------- the well

        public bool Installed(ItemKind part) =>
            part == ItemKind.Pulley ? pulleyOn : part == ItemKind.Rope ? ropeOn : part == ItemKind.Bucket && bucketOn;

        public bool WellRigged => pulleyOn && ropeOn && bucketOn;

        // The remains have been brought up (and taken: they go straight onto the salvager's back).
        public bool RemainsRaised { get; private set; }

        // Fits one part the explorer carries onto the well; it stays there for good. Null: they carry none it lacks.
        public ItemKind? InstallWellPart(int playerId)
        {
            if (!Carrier(playerId, out var player)) return null;
            if (!pulleyOn && player.TryConsume(ItemKind.Pulley)) { pulleyOn = true; return ItemKind.Pulley; }
            if (!ropeOn && player.TryConsume(ItemKind.Rope)) { ropeOn = true; return ItemKind.Rope; }
            if (!bucketOn && player.TryConsume(ItemKind.Bucket)) { bucketOn = true; return ItemKind.Bucket; }
            return null;
        }

        // Which part of the three the explorer could fit now (null: none).
        public ItemKind? PartToInstall(int playerId)
        {
            if (!Carrier(playerId, out var player)) return null;
            if (!pulleyOn && player.Has(ItemKind.Pulley)) return ItemKind.Pulley;
            if (!ropeOn && player.Has(ItemKind.Rope)) return ItemKind.Rope;
            if (!bucketOn && player.Has(ItemKind.Bucket)) return ItemKind.Bucket;
            return null;
        }

        // The well clue is gone (the user, 2026-12-05): a rigged well can be salvaged straight away.
        public bool CanSalvage(int playerId) =>
            Carrier(playerId, out var player) && WellRigged && !RemainsRaised && player.PickupSlot(0, ItemKind.Remains) >= 0;

        // The held salvage is done: the remains go to the salvager. The place they took, or -1.
        public int Salvage(int playerId, int selected)
        {
            if (!CanSalvage(playerId)) return -1;
            int slot = players[playerId].Receive(ItemKind.Remains, selected);
            if (slot >= 0) RemainsRaised = true;
            return slot;
        }

        // The woodshed gives this many armfuls in a match, to the whole team (the user, 2026-12-05: “去拿只能拿俩次
        // 后续就拿不了了”); after that it gives nothing. Wood that was taken can still be dropped and picked up again.
        public int FirewoodPerMatch { get; set; } = 2;

        public int FirewoodTaken { get; private set; }

        public bool WoodshedEmpty => FirewoodTaken >= FirewoodPerMatch;

        // An armful from the woodshed; one armful at a time. The place it took, or -1.
        public int TakeFirewood(int playerId, int selected)
        {
            if (WoodshedEmpty || !Carrier(playerId, out var player) || player.Has(ItemKind.Firewood)) return -1;
            int slot = player.Receive(ItemKind.Firewood, selected);
            if (slot >= 0) FirewoodTaken++;
            return slot;
        }

        // ---------------------------------------------------------------- the fire

        public FireStage Fire { get; private set; }

        // How long the fire must burn before the living win (rework 2.2, the user's number).
        // 30 → 45 (the user, 2026-12-05: “火化路线的最终猎杀时间改成45秒”); LocalSession sets it from GameConfig.
        public double BurnSeconds { get; set; } = 45;

        // What the incinerator takes next (null: it is burning).
        public ItemKind? FireNeeds =>
            Fire == FireStage.Empty ? ItemKind.Remains : Fire == FireStage.Remains ? ItemKind.Firewood :
            Fire == FireStage.Wood ? ItemKind.Gasoline : Fire == FireStage.Gasoline ? ItemKind.Matches : (ItemKind?)null;

        // The explorer puts in what the fire needs next, if they carry it. The match lights it.
        public bool FeedFire(int playerId)
        {
            var need = FireNeeds;
            if (!need.HasValue || !Carrier(playerId, out var player) || !player.TryConsume(need.Value)) return false;
            Fire++;
            if (Fire == FireStage.Burning)
            {
                burnEndsAt = now + BurnSeconds;
                // The fire is lit: she hunts until the match ends (MatchRules.FinalHunt.cs; the user, 2026-12-02).
                BeginFinalHunt();
            }
            return true;
        }

        public double BurnLeft => Fire == FireStage.Burning ? Math.Max(0, burnEndsAt - now) : 0;

        // The fire has burned long enough: the network side declares Ending.Burn.
        public bool BurnedOut => Fire == FireStage.Burning && now >= burnEndsAt;

        private bool Carrier(int playerId, out Player player) =>
            players.TryGetValue(playerId, out player) && player.Role == Role.Explorer && teamWin == Ending.None;
    }
}
