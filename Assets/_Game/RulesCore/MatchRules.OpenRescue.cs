using System;

namespace HakoOnna.Rules
{
    // Freeing oneself at the container she hides in (the user, 2026-12-04, after the first playtest:
    // “开箱开到郁子有QTE 改成1.5秒内的 按一个按键”). A search that ends on her container used to take the explorer on the
    // spot. Now, if they carry a charm or a talisman (【建议】 the same condition as freeing oneself in a hunt, so that
    // her container is not safe to open for anyone; ItemSettings.OpenRescueNeedsCharm turns the condition off), she
    // has them but has not taken them yet: one key, drawn from the four of the hunt's row, within
    // ItemSettings.OpenRescueSeconds.
    //   The right key in time: the charm (or, without one, a talisman) is spent, the search is over, the container is
    //     shut, the explorer lives and she stays where she is.
    //   A wrong key, or the time running out: taken, exactly as without the wait.
    // While the key is awaited the explorer cannot let go of the container (EndSearch), she can neither move to
    // another container (TryTransfer) nor start a hunt (CanHunt), nobody else can handle that container (it is still
    // being searched) and no talisman can be stuck on it (StickOfuda). The wait is the container's (Container.Caught)
    // and ends with the search however that ends (CloseSearch): the explorer gone from the match, for one.
    // An explorer without a charm or a talisman is taken at once, as before.
    public sealed partial class MatchRules
    {
        // The explorer she has at her opened container, whose key is awaited (-1: nobody).
        public int OpenGrabVictim =>
            hakoOnna?.ContainerId is int id && containers.TryGetValue(id, out var box) && box.Caught && box.SearcherId.HasValue
                ? box.SearcherId.Value : -1;

        // She has this explorer at her opened container and their key is awaited.
        public bool OpenGrabPending(int playerId) => CaughtAtHers(playerId, out _, out _);

        private bool CaughtAtHers(int playerId, out Player explorer, out Container box)
        {
            box = null;
            return players.TryGetValue(playerId, out explorer) && explorer.Role == Role.Explorer &&
                explorer.SearchContainerId is int id && hakoOnna?.ContainerId == id && (box = containers[id]).Caught;
        }

        // From AdvanceTo: a search has ended on the container she is in. Called again on every update while the key
        // is awaited.
        private void OpenedOnHer(Player explorer, Container container)
        {
            if (!container.Caught)
            {
                if (items.OpenRescueNeedsCharm && !explorer.Has(ItemKind.Omamori) && !explorer.Has(ItemKind.Ofuda))
                {
                    TakeExplorer(explorer);
                    return;
                }
                container.Caught = true;
                container.RescueKey = -1;
                container.CaughtUntil = now + items.OpenRescueSeconds + items.OpenRescueGrace;
                return;
            }
            // The match was won meanwhile: nobody is taken any more.
            if (teamWin != Ending.None) CloseSearch(explorer, container);
            else if (now >= container.CaughtUntil) TakeExplorer(explorer);
        }

        // The key this explorer must press (0 .. SelfRescueKeys - 1), or -1: nothing is awaited from them, or their
        // key is drawn already. One key, one try.
        public int OfferOpenRescue(int playerId, Random random)
        {
            if (random == null) throw new ArgumentNullException(nameof(random));
            if (!CaughtAtHers(playerId, out _, out var box) || box.RescueKey >= 0) return -1;
            return box.RescueKey = random.Next(Math.Max(1, items.SelfRescueKeys));
        }

        // The explorer at her opened container pressed a key. True: free; what was needed is spent (the charm first,
        // as in a hunt: the talismans are the team's way of sealing her), the search is over and the container shut.
        // False with a key awaited from them: wrong, or too late, and she takes them now. False otherwise (nothing
        // awaited, or the key not drawn yet): nothing happens.
        public bool PressOpenRescue(int playerId, int key)
        {
            if (!CaughtAtHers(playerId, out var explorer, out var box) || box.RescueKey < 0) return false;
            bool free = key == box.RescueKey && now < box.CaughtUntil && teamWin == Ending.None &&
                (!items.OpenRescueNeedsCharm || explorer.TryConsume(ItemKind.Omamori) || explorer.TryConsume(ItemKind.Ofuda));
            if (free) CloseSearch(explorer, box);
            else if (teamWin == Ending.None) TakeExplorer(explorer);
            return free;
        }
    }
}
