namespace HakoOnna.Rules
{
    // Bandages and the first-aid kit (the user, 2026-12-09: “绷带回40滴血 急救箱回满 … 同时也能为队友疗伤，手持道具鼠
    // 标右键就可以对队友使用”). Held in the hand: the left button held on oneself, the right one on a teammate aimed at
    // within reach. The hold and its breaking off are the game's (NetworkPlayer.Healing.cs); this is what is spent and
    // given when it is done.
    public sealed partial class MatchRules
    {
        public static bool Heals(ItemKind kind) => kind == ItemKind.Bandage || kind == ItemKind.FirstAidKit;

        // How long the hold takes.
        public double HealSeconds(ItemKind kind) =>
            kind == ItemKind.FirstAidKit ? items.FirstAidSeconds : kind == ItemKind.Bandage ? items.BandageSeconds : 0;

        // Can `healer` start on `patient` with this thing: both explorers still in the match, the healer carrying it
        // and not at a container, the patient (who may be the healer) not at full health and not hers.
        public bool CanHeal(int healer, int patient, ItemKind kind) =>
            Heals(kind) && Holder(healer, kind, out _) &&
            players.TryGetValue(patient, out var them) && them.Role == Role.Explorer && FateOf(patient) == Fate.Alive &&
            them.Health < MaxHealth && patient != held && patient != OpenGrabVictim;

        // The hold is done: one is spent and the health given. The health given (0: nothing happened, nothing spent).
        public int FinishHeal(int healer, int patient, ItemKind kind)
        {
            if (!CanHeal(healer, patient, kind) || !players[healer].TryConsume(kind)) return 0;
            return Heal(patient, kind == ItemKind.FirstAidKit ? MaxHealth : items.BandageHealth);
        }
    }
}
