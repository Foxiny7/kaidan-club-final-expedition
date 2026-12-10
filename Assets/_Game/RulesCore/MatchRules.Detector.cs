using System;
using System.Collections.Generic;

namespace HakoOnna.Rules
{
    // The metal detector's battery and its switch (the user, 2026-12-04: “金属探测仪 改成最近的钥匙 同样加入电量系统
    // 可以更换电池 按F开关”). Built like the flashlight's charge (MatchRules.Items.cs) and the walkie-talkie's
    // (MatchRules.Radio.cs): the charge is each explorer's own, full at the start, and a battery from the bag fills it.
    //   - It starts switched off 【建议】 and only drains while it is switched on.
    //   - Flat, it goes off, does not switch on again and marks nothing.
    //   - Which key it marks (the box key nearest to its holder) is the game's to find: only the game knows where
    //     things lie. Nearest picks it from the distances.
    // Whether it is the thing in hand is the caller's to know (the rules do not know which place is selected): the
    // caller switches it off when it is put away (StopDetector) 【建议】, so it never drains unseen in the bag.
    public sealed partial class MatchRules
    {
        private readonly Dictionary<int, double> detectorLeft = new Dictionary<int, double>();
        private readonly HashSet<int> detectorOn = new HashSet<int>();

        // Seconds of searching on a full battery 【占位】 (GameConfig.detectorChargeSeconds). 0 or less: it never runs down.
        public double DetectorSeconds { get; set; } = 360;

        // 1 full, 0 flat.
        public double DetectorCharge(int playerId) =>
            DetectorSeconds <= 0 ? 1 : (detectorLeft.TryGetValue(playerId, out double left) ? left : DetectorSeconds) / DetectorSeconds;

        // Switched on, by an explorer who still carries it, with charge left: only then does it mark a key.
        public bool DetectorOn(int playerId) =>
            detectorOn.Contains(playerId) && Carrier(playerId, out var player) && player.Has(ItemKind.MetalDetector) &&
            DetectorCharge(playerId) > 0;

        // The switch. True: something was switched (the caller plays the click); `on` is what it is now. A flat one
        // stays off (the switch still clicks), like the flashlight.
        public bool SwitchDetector(int playerId, out bool on)
        {
            on = false;
            if (!Holder(playerId, ItemKind.MetalDetector, out _)) return false;
            if (detectorOn.Remove(playerId)) return true;
            if (DetectorCharge(playerId) > 0)
            {
                detectorOn.Add(playerId);
                on = true;
            }
            return true;
        }

        // Put away, dropped, its battery taken out, or its holder gone: it is off.
        public void StopDetector(int playerId) => detectorOn.Remove(playerId);

        // It searched for `seconds`. False: it is off, or flat and goes off.
        public bool BurnDetector(int playerId, double seconds)
        {
            if (!DetectorOn(playerId))
            {
                detectorOn.Remove(playerId);
                return false;
            }
            if (DetectorSeconds <= 0) return true;
            double left = Math.Max(0, (detectorLeft.TryGetValue(playerId, out double had) ? had : DetectorSeconds) - Math.Max(0, seconds));
            detectorLeft[playerId] = left;
            if (left <= 0) detectorOn.Remove(playerId);
            return left > 0;
        }

        // One battery from the bag: the detector is full again (the old one is thrown away).
        public bool SwapDetectorBattery(int playerId)
        {
            if (!Holder(playerId, ItemKind.MetalDetector, out var player) || DetectorCharge(playerId) >= 1 ||
                !player.TryConsume(ItemKind.Batteries)) return false;
            detectorLeft[playerId] = DetectorSeconds;
            return true;
        }

        // Which of these is nearest, in a straight line: the index of the smallest distance (the first of equals), or
        // -1 when there is none. A distance that is not a number is passed over.
        public static int Nearest(IReadOnlyList<double> distances)
        {
            int nearest = -1;
            if (distances == null) return nearest;
            for (int i = 0; i < distances.Count; i++)
            {
                if (double.IsNaN(distances[i])) continue;
                if (nearest < 0 || distances[i] < distances[nearest]) nearest = i;
            }
            return nearest;
        }
    }
}
