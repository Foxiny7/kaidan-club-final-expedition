using System;

namespace HakoOnna.Rules
{
    public sealed class RulesSettings
    {
        // `transferCooldownMin` (below 0: none, the cooldown is always `transferCooldownSeconds`) and `transferFullAt`:
        // see TransferCooldownFor.
        public RulesSettings(double searchSeconds, double transferCooldownSeconds, double unlockSeconds = 1.5,
            double transferCooldownMin = -1, double transferFullAt = .6)
        {
            if (!(searchSeconds > 0) || double.IsInfinity(searchSeconds * 2))
                throw new ArgumentOutOfRangeException(nameof(searchSeconds));
            if (!(transferCooldownSeconds >= 0) || double.IsInfinity(transferCooldownSeconds))
                throw new ArgumentOutOfRangeException(nameof(transferCooldownSeconds));
            if (!(unlockSeconds > 0) || double.IsInfinity(unlockSeconds))
                throw new ArgumentOutOfRangeException(nameof(unlockSeconds));

            SearchSeconds = searchSeconds;
            TransferCooldownSeconds = transferCooldownSeconds;
            UnlockSeconds = unlockSeconds;
            TransferCooldownMin = transferCooldownMin < 0 ? transferCooldownSeconds : Math.Min(transferCooldownMin, transferCooldownSeconds);
            TransferFullAt = transferFullAt > 0 ? transferFullAt : 1;
        }

        public double SearchSeconds { get; }
        // The longest wait between two of her transfers: at the start of a match.
        public double TransferCooldownSeconds { get; }
        // The user, 2026-12-05: “郁子转移的cd动态调整，最开始是25秒，随着解锁的容器越多冷却越低，最低降至12秒”. Down in a
        // straight line from TransferCooldownSeconds to TransferCooldownMin as the explorers open the padlocks, reached
        // once TransferFullAt of the padlocks placed this match are open 【建议】 0.6.
        public double TransferCooldownMin { get; }
        public double TransferFullAt { get; }

        public double TransferCooldownFor(int opened, int placed)
        {
            if (placed <= 0 || TransferCooldownMin >= TransferCooldownSeconds) return TransferCooldownSeconds;
            double share = Math.Min(1, Math.Max(0, opened) / (TransferFullAt * placed));
            return TransferCooldownSeconds - (TransferCooldownSeconds - TransferCooldownMin) * share;
        }
        // V1.4 3.1: how long E is held on a locked container before the box key is spent.
        public double UnlockSeconds { get; }
    }
}
