namespace HakoOnna.Rules
{
    // Each explorer's own base numbers, by sex and persona (the user, 2026-12-09: “按性别和人设来做”, every gap at
    // least 10 %, the table set by the user). Factors on the shared values in GameConfig / RulesSettings:
    //   Run      the running speed (walking and crouching are everyone's);
    //   Stamina  the stamina bar: a sprint lasts this many times as long (the refill takes as long as anyone's);
    //   Unlock   padlocks, room doors and the gate open this many times as fast;
    //   Search   a container is searched this many times as fast;
    //   Steps    how loud the footsteps are: her energy from running, and the step sound.
    // Seats in the order of ExplorerVisual.Names: 大辅 0, 美穗 1, 健太 2, 由香 3, 直树 4.
    public readonly struct ExplorerStats
    {
        public readonly double Run, Stamina, Unlock, Search, Steps;

        public ExplorerStats(double run, double stamina, double unlock, double search, double steps)
        {
            Run = run;
            Stamina = stamina;
            Unlock = unlock;
            Search = search;
            Steps = steps;
        }

        // Anyone else (the tests, a seat out of range): the shared values unchanged.
        public static readonly ExplorerStats Plain = new ExplorerStats(1, 1, 1, 1, 1);

        private static readonly ExplorerStats[] Seats =
        {
            new ExplorerStats(1.10, 1.10, 0.90, 0.90, 1.00),   // 大輔
            new ExplorerStats(0.90, 0.85, 1.00, 1.25, 0.90),   // 美穂
            new ExplorerStats(1.20, 1.05, 0.80, 0.90, 1.00),   // 健太
            new ExplorerStats(0.95, 0.80, 1.25, 1.05, 0.90),   // 由香
            new ExplorerStats(0.95, 1.05, 1.15, 1.05, 1.10),   // 直樹
        };

        public static int SeatCount => Seats.Length;

        public static ExplorerStats ForSeat(int seat) => seat >= 0 && seat < Seats.Length ? Seats[seat] : Plain;
    }
}
