using System;

namespace HakoOnna.Rules
{
    // Explorers' health (the user, 2026-12-09: “所有人的生命值都改成100HP”). Since 2026-12-10 her hold takes it too,
    // evenly over the six seconds, and the execution at its end the rest (MatchRules.Hunt.cs, DrainHeld); everything
    // else that hurts (her claw, later the wandering spirits and the bad mushrooms) takes health, and at none they
    // die where they stand: their things fall around the body as after an execution (LeaveThings with no
    // container) and the body stays. Nothing heals by itself; bandages and the first-aid kit do (MatchRules.Healing.cs).
    public enum HurtOutcome { None, Hurt, Killed }

    public sealed partial class MatchRules
    {
        public const int MaxHealth = 100;

        // Her claw (the user, 2026-12-09: the right mouse button in hunt form, after L4D2's special infected scratch; no
        // slowing on a hit, “不要减速吧 不然可以一直普通攻击到死”). 【建议】 20 a hit, one swing a second, no energy.
        public int ClawDamage { get; set; } = 20;
        public double ClawCooldownSeconds { get; set; } = 1;

        private double clawReadyAt;
        private readonly System.Collections.Generic.HashSet<int> fell = new System.Collections.Generic.HashSet<int>();

        // Died of their wounds, not at her hands or in a container: the body lies where they stood.
        public bool DiedOfWounds(int playerId) => fell.Contains(playerId);

        // Health of an explorer of the match (0 once they are out of it).
        public int Health(int playerId) =>
            players.TryGetValue(playerId, out var player) && player.Role == Role.Explorer ? player.Health : 0;

        // The explorers killed by health running out, as Executions counts hers: the game watches it go up.
        public int Killed { get; private set; }
        public int LastKilled { get; private set; } = -1;

        // Takes `amount` off an explorer. Never one she is holding or has at her opened container: they are hers
        // already. At none they are taken from the match where they stand.
        public HurtOutcome Hurt(int playerId, int amount)
        {
            if (amount <= 0 || !players.TryGetValue(playerId, out var player) || player.Role != Role.Explorer ||
                FateOf(playerId) != Fate.Alive || playerId == held || playerId == OpenGrabVictim)
                return HurtOutcome.None;
            player.Health = Math.Max(0, player.Health - amount);
            if (player.Health > 0) return HurtOutcome.Hurt;
            TakeExplorer(player, -1, true);   // on the floor, even at her container
            fell.Add(playerId);
            LastKilled = playerId;
            Killed++;
            return HurtOutcome.Killed;
        }

        // Gives back up to `amount`, never past the most; what was given.
        public int Heal(int playerId, int amount)
        {
            if (amount <= 0 || !players.TryGetValue(playerId, out var player) || player.Role != Role.Explorer) return 0;
            int before = player.Health;
            player.Health = Math.Min(MaxHealth, player.Health + amount);
            return player.Health - before;
        }

        // Out on the hunt, not holding anyone, not dazed, and the last swing long enough ago: a swing starts (its hit
        // comes a moment later, when the game has found whom it reached: Hurt with ClawDamage).
        public bool CanClaw => hakoOnna != null && Phase == HuntPhase.Hunting && !Staggered && now >= clawReadyAt;

        // A swing has its recovery (the user, 2026-12-10: “爪击直加后摇 移速不要减半”): from the press until the claw is
        // ready again (ClawCooldownSeconds: the game's windup, the hit, then the recovery) she can neither swing again
        // nor pounce (Grab), and she walks and runs at her full speed all through it.
        public bool ClawRecovering => hakoOnna != null && Phase == HuntPhase.Hunting && now < clawReadyAt;

        public bool BeginClaw()
        {
            if (!CanClaw) return false;
            clawReadyAt = now + ClawCooldownSeconds;
            return true;
        }
    }
}
