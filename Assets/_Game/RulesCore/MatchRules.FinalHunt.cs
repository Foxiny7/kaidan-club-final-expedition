namespace HakoOnna.Rules
{
    // The final hunt (rework 2.2, the user 2026-12-02). The moment the incinerator's fire is lit, and only then, she
    // goes straight into a hunt that lasts until the match ends, which is the thirty seconds the fire has to burn:
    //   - hidden, she comes out at once whatever her energy or her cooldown (the climb out takes its usual time);
    //     already out, she goes on; holding someone, the execution runs its course and then she goes on;
    //   - nothing drains her energy, a grab costs nothing, she is never sent back and cannot go back herself; on
    //     her way back when the fire is lit (HuntPhase.Returning, 2026-12-04), she turns round and hunts on;
    //   - she sees every explorer (SeesAllExplorers) and moves a fifth faster (HuntSpeedFactor): the game applies both;
    //   - the talisman seal route is void from then on (SealVoid): she is never in a container again;
    //   - should the last of her health and the last of the burn fall in the same update, the burn counts
    //     (MatchRules.DeclareWin).
    // Grabs, the six seconds before an execution, rescues and whatever slows her are as in any hunt; a teammate's
    // talisman frees the one she holds but does not end this hunt (MatchRules.Repel).
    // The hooks: MatchRules.Routes.FeedFire calls BeginFinalHunt; MatchRules.Hunt asks FinalHunt where it drains,
    // charges for a grab, sends her back or lets her go back.
    public sealed partial class MatchRules
    {
        // 【占位】 on her hunt speed (GameConfig.huntSpeed): 0.2 = a fifth faster.
        public double FinalHuntSpeedBonus { get; set; } = .2;

        public bool FinalHunt { get; private set; }

        // What her speed is multiplied by while she is out.
        // A trap she stepped in slows her in any hunt (MatchRules.Items.cs).
        public double HuntSpeedFactor => (FinalHunt ? 1 + FinalHuntSpeedBonus : 1) * TrapFactor;

        // Her screen shows every explorer still in the house, through walls, for as long as this holds. Hers alone.
        public bool SeesAllExplorers => FinalHunt && hakoOnna != null && Phase != HuntPhase.Dead && teamWin == Ending.None;

        // No sealing her any more (rework 2.1); talismans still rescue.
        public bool SealVoid => FinalHunt;

        // From FeedFire, as the fire catches. Once per match: the fire is lit once.
        private void BeginFinalHunt()
        {
            if (FinalHunt) return;
            FinalHunt = true;
            // On her way back into a container: there is no way back any more.
            if (hakoOnna != null && Phase == HuntPhase.Returning) Phase = HuntPhase.Hunting;
            if (hakoOnna == null || Phase != HuntPhase.Hidden || !hakoOnna.ContainerId.HasValue) return;
            // Out at once. Whoever is opening her container finds it empty, as in any hunt.
            hakoOnna.ContainerId = null;
            Phase = HuntPhase.Emerging;
            phaseEndsAt = now + hunt.EmergeSeconds;
            busyUntil = 0;
        }
    }
}
