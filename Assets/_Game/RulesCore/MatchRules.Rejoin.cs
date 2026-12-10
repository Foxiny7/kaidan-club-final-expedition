using System;

namespace HakoOnna.Rules
{
    // A lost connection during the match (the user, 2026-12-04: “掉线中途重连加入”). The seat is held for a while
    // (LobbyRules.Hold) and the rules go on as if the player were there:
    //   An explorer stays in the house where they stood. Nothing here changes for them: they are still an explorer,
    //     alive for the endings, with their bag, and she can catch them like anyone (otherwise pulling the plug would
    //     be the way out of a hunt). Only when the hold runs out do they leave the match (AbandonExplorer): gone like
    //     anyone whose connection went, but what they carried falls where they stood and their keys go back onto key
    //     spots, as at a death (MatchRules.Death.cs), so that nothing a route needs is lost with them.
    //   Her player away, she stays hidden and nothing feeds her (GhostAway); a hunt that was running ends at once
    //     (Recall): whoever she held is free and she is back in a container. Her energy, her cooldowns and her health
    //     wait for her.
    // Players keep their id for the whole match: the game maps a new connection onto it (LocalSession.Rejoin.cs).
    public sealed partial class MatchRules
    {
        // Her player's connection is lost: no energy comes in until it is back (GainEnergy).
        public bool GhostAway { get; set; }

        // The hold on an explorer's seat ran out. Out of the match as after any lost connection (Fate.Left), but
        // what they carried is left as at a death in the open: the keys back on key spots (KeySpot), the rest on
        // the floor where they stood (Died is raised with it, and LastDeath says what went where). Whatever they
        // were searching is shut, and if she held them she is free. False: no such explorer in the house.
        public bool AbandonExplorer(int playerId)
        {
            if (!players.TryGetValue(playerId, out var player) || player.Role != Role.Explorer)
                return false;
            if (player.SearchContainerId.HasValue)
                CloseSearch(player, containers[player.SearchContainerId.Value]);
            ReleaseIfHeld(playerId);
            LeaveThings(playerId, player, -1);
            player.Clear();
            players.Remove(playerId);
            fates[playerId] = Fate.Left;
            Died?.Invoke(LastDeath);
            return true;
        }

        // Her player's connection is lost while she is out: whoever she holds is free at once, and she is put
        // straight back into `containerId` (the game picks the nearest), where the usual cooldown starts.
        // `force`: whoever is handling that container is pushed off it, as in ReturnTo.
        // False: she is not out, or she could not be put there. In the final hunt there is no way back
        // (MatchRules.FinalHunt.cs): the one she held is still freed, and she stays out where she stood.
        public bool Recall(int containerId, bool force = false)
        {
            if (hakoOnna == null || Phase == HuntPhase.Hidden || Phase == HuntPhase.Dead)
                return false;
            if (held >= 0)
            {
                held = -1;
                if (Phase == HuntPhase.Holding) Phase = HuntPhase.Hunting;
            }
            if (FinalHunt || IsCorpse(containerId) || !containers.TryGetValue(containerId, out var box))
                return false;
            if (box.SearcherId.HasValue)
            {
                if (!force) return false;
                CloseSearch(players[box.SearcherId.Value], box);
            }
            hakoOnna.ContainerId = containerId;
            Phase = HuntPhase.Hidden;
            cooldownUntil = now + hunt.CooldownSeconds;
            busyUntil = 0;
            return true;
        }
    }
}
