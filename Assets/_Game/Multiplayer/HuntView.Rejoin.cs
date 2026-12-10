using HakoOnna.Rules;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Her player's connection is lost (the user, 2026-12-04: “掉线中途重连加入”; LocalSession.Rejoin.cs, the rules:
    // MatchRules.Rejoin.cs). She stays hidden and gains nothing until her player is back. A hunt that was running
    // ends at once: whoever she held is free and she is put straight into the nearest container, without the walk
    // back (nobody is there to be watched walking 【建议】). In the final hunt there is no way back: she stays out
    // where she stood, and nothing moves her until her player returns.
    internal sealed partial class HuntView
    {
        // Server.
        internal void HerAway()
        {
            if (!Server) return;
            var rules = session.Rules;
            rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            rules.GhostAway = true;
            move = Vector2.zero;
            if (rules.Phase == HuntPhase.Hidden || rules.Phase == HuntPhase.Dead || !body)
            {
                Send();
                return;
            }
            if (!Recall(NearestBox(true)))
            {
                var from = body.transform.position;
                nearBoxes.Clear();
                for (int i = 0; i < session.Containers.Length; i++)
                    nearBoxes.Add((Vector3.Distance(from, session.Containers[i].transform.position), i));
                nearBoxes.Sort((a, b) => a.far.CompareTo(b.far));
                foreach (var (_, id) in nearBoxes)
                    if (Recall(id)) break;
            }
            // Not put away (the final hunt): whoever she held is free all the same, and every screen hears of it.
            Send();
        }

        // As PutBack, by the rule for a lost connection (MatchRules.Recall).
        private bool Recall(int target)
        {
            if (target < 0 || target >= session.Containers.Length || MatchRules.IsCorpse(target)) return false;
            var rules = session.Rules;
            if (rules.FinalHunt)
            {
                rules.Recall(target, true);   // frees the one she holds, no more
                return true;
            }
            if (!rules.CanHideIn(target)) session.PushOff(target);
            if (!rules.Recall(target, true)) return false;
            box = target;
            RemoveBody();
            EndReturn();
            if (hider) hider.PutIn(target);
            return true;
        }

        // Server: her player is back.
        internal void HerBack()
        {
            if (!Server) return;
            session.Rules.GhostAway = false;
            Send();
        }

        // Server: the hunt as it is now, to every screen (one of them has just come back and knows nothing).
        internal void Resend() => Send();
    }
}
