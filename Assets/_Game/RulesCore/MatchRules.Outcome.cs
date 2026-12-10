using System.Collections.Generic;

namespace HakoOnna.Rules
{
    // What became of an explorer. Left: the connection went while they were still in the house.
    public enum Fate { Alive, Taken, Escaped, Left }

    // How a match ended (rework section 2). Escape: nobody is left in the house and at least one walked out of the
    // gate (each on their own account). Seal, Burn, Kill: the team's three ways of ending her. Taken: nobody is left
    // and nobody got out.
    public enum Ending { None, Escape, Seal, Burn, Kill, Taken }

    // Rework 7.14.
    public enum Rating { D, C, B, A, S }

    // How matches end and how each explorer is rated. The fates outlive the players themselves, whose entries go with
    // their pawns.
    public sealed partial class MatchRules
    {
        private readonly Dictionary<int, Fate> fates = new Dictionary<int, Fate>();
        private readonly HashSet<int> personalRoutes = new HashSet<int>();
        private Ending teamWin;
        private int finisher = -1;

        public Fate FateOf(int playerId) => fates.TryGetValue(playerId, out var fate) ? fate : Fate.Left;

        public IEnumerable<int> Explorers => fates.Keys;

        public int Living
        {
            get
            {
                int living = 0;
                foreach (var fate in fates.Values)
                    if (fate == Fate.Alive) living++;
                return living;
            }
        }

        // Out of the open gate (the safe route, each for themselves): what they carry leaves with them and they watch
        // the others from then on.
        public bool Escape(int playerId)
        {
            if (teamWin != Ending.None || !players.TryGetValue(playerId, out var player) || player.Role != Role.Explorer)
                return false;
            if (player.SearchContainerId.HasValue)
                CloseSearch(player, containers[player.SearchContainerId.Value]);
            player.Role = Role.Spectator;
            fates[playerId] = Fate.Escaped;
            return true;
        }

        // The talismans sealed her, the remains burned, or she was beaten down in a hunt: everyone still alive wins.
        // `by`: who stuck the second talisman or struck the last blow (-1 for the fire, which is the team's).
        public bool DeclareWin(Ending route, int by = -1)
        {
            if (Ending != Ending.None || (route != Ending.Seal && route != Ending.Burn && route != Ending.Kill) || Living == 0)
                return false;
            // The last of her health and the last of the burn in the same update: the burn counts (the user,
            // 2026-12-02), whichever of the two the game happens to report first.
            if (route == Ending.Kill && BurnedOut) route = Ending.Burn;
            teamWin = route;
            finisher = route == Ending.Burn ? -1 : by;
            return true;
        }

        // An explorer finished their own route (rework 7.14); only that explorer can.
        public void CompletePersonalRoute(int playerId)
        {
            if (fates.ContainsKey(playerId)) personalRoutes.Add(playerId);
        }

        public Ending Ending
        {
            get
            {
                if (teamWin != Ending.None) return teamWin;
                if (fates.Count == 0 || Living > 0) return Ending.None;
                foreach (var fate in fates.Values)
                    if (fate == Fate.Escaped) return Ending.Escape;
                return Ending.Taken;
            }
        }

        public bool PersonalRouteDone(int playerId) => personalRoutes.Contains(playerId);

        // The container she is in (null: no ghost in this match, or she is out of the containers).
        public int? HakoOnnaContainer => hakoOnna?.ContainerId;

        // Rework 7.14. S: they ended her themselves (the fire does not count), or their own route done and they did
        // not die. A: alive when the team won. B: alive and out of the gate. C: gone, but the team won. D: gone, and
        // the team did not win. Gone with their own route done: one grade above what dying gave (the user,
        // 2026-12-05: “个人路线完成但是死亡，会在死亡的评级上升一个评级而不是直接S”).
        public Rating RatingOf(int playerId)
        {
            if (teamWin != Ending.None && finisher == playerId) return Rating.S;
            var fate = FateOf(playerId);
            bool won = teamWin != Ending.None;
            bool own = personalRoutes.Contains(playerId);
            if (own && (fate == Fate.Alive || fate == Fate.Escaped)) return Rating.S;
            if (fate == Fate.Escaped) return Rating.B;
            if (fate == Fate.Alive) return won ? Rating.A : Rating.D;
            var gone = won ? Rating.C : Rating.D;
            return own ? gone + 1 : gone;
        }

        // Her side of the results (the user, 2026-12-05: “游戏结算新增一个郁子的评价”; plan answered “都按建议做”): the
        // outcome only. Counted: every explorer of the match but those whose connection went while still in the house
        // (Left). Taken: those she took, from her container or in a hunt.
        public int GhostCounted
        {
            get
            {
                int counted = 0;
                foreach (var fate in fates.Values)
                    if (fate != Fate.Left) counted++;
                return counted;
            }
        }

        public int GhostTaken
        {
            get
            {
                int taken = 0;
                foreach (var fate in fates.Values)
                    if (fate == Fate.Taken) taken++;
                return taken;
            }
        }

        // Not ended by the team (no seal, fire or kill): S everyone taken, A at least half, B at least one, C nobody.
        // Ended by the team: C at least half taken, D fewer.
        public Rating GhostRating
        {
            get
            {
                int counted = GhostCounted, taken = GhostTaken;
                bool half = counted > 0 && taken * 2 >= counted;
                if (teamWin != Ending.None) return half ? Rating.C : Rating.D;
                if (counted > 0 && taken == counted) return Rating.S;
                if (half) return Rating.A;
                return taken > 0 ? Rating.B : Rating.C;
            }
        }
    }
}
