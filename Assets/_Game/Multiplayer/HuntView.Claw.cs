using HakoOnna.Rules;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Her claw (the user, 2026-12-09: “另一个键改成普通攻击 攻击到人掉血吧 … 参考一下L4D2”; rules:
    // MatchRules.Health.cs). The right button in hunt form: a moment after the press (GameConfig.clawWindupSeconds) the
    // nearest explorer in a cone in front of her chest loses ClawDamage. One swing a second, nothing spent, and no
    // slowing on a hit (“不要减速吧 不然可以一直普通攻击到死”). Only while she is free on the hunt: not holding anyone,
    // not dazed, not in a pounce. Since 2026-12-10 (the user: “爪击直加后摇 移速不要减半，被挠中的人在1秒内获得50％的
    // 移速”) the rest of the second after the hit is a recovery in which she cannot pounce either, at full speed
    // (MatchRules.ClawRecovering), and whoever was hit runs half as fast again for a second (NetworkPlayer.SpurSpeed). No animation of its own yet (Fable, 2026-12-10); the sounds are 【占位】.
    internal sealed partial class HuntView
    {
        private bool clawAsked;
        private int seenClaws = -1;
        private float clawLeft;
        private byte claws, clawHits;

        // TakeHerInput: her player's running count of right-button presses.
        private void TakeClaws(byte count)
        {
            if (seenClaws >= 0 && count != seenClaws) clawAsked = true;
            seenClaws = count;
        }

        // Step, each fixed step of her hunt, after the pounce has had its turn. `free`: out, not dazed, the match on.
        private void StepClaw(MatchRules rules, bool free, float dt)
        {
            if (!free || pounceLeft > 0f)
            {
                // A grab, a talisman or a pounce in the middle of the swing: it lands on nothing.
                if (rules.Phase != HuntPhase.Hunting || rules.Staggered) clawLeft = 0f;
                clawAsked = false;
                if (clawLeft <= 0f) return;
            }
            if (clawAsked && clawLeft <= 0f && rules.BeginClaw())
            {
                clawLeft = Mathf.Max(Time.fixedDeltaTime * .5f, session.Config.clawWindupSeconds);
                claws++;
                Send();
            }
            clawAsked = false;
            if (clawLeft <= 0f) return;
            clawLeft -= dt;
            if (clawLeft > 0f) return;
            clawLeft = 0f;
            Strike(rules);
        }

        // The swing reaches: the nearest explorer within reach of her chest, inside the cone, nothing between.
        private void Strike(MatchRules rules)
        {
            if (rules.Phase != HuntPhase.Hunting || !body) return;
            var config = session.Config;
            Vector3 at = body.transform.position, forward = body.transform.forward;
            NetworkPlayer struck = null;
            float nearest = config.clawRange;
            foreach (var pawn in NetworkPlayer.All)
            {
                if (!pawn || !pawn.CanBeGrabbed) continue;
                var to = pawn.transform.position - at;
                float rise = Mathf.Abs(to.y);
                to.y = 0f;
                float distance = to.magnitude;
                if (distance > nearest || rise > 1.2f || (distance > .3f && Vector3.Angle(forward, to) > config.clawDegrees / 2f)) continue;
                if (Physics.Linecast(at + Vector3.up * 1.1f, pawn.transform.position + Vector3.up * 1.1f, out var hit,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && !hit.collider.transform.IsChildOf(pawn.transform)) continue;
                struck = pawn;
                nearest = distance;
            }
            if (!struck) return;
            if (struck.Wound(rules.ClawDamage, at, true) == HurtOutcome.None) return;
            clawHits++;
            Send();
        }

        private void ForgetClaws()
        {
            clawAsked = false;
            seenClaws = -1;
            clawLeft = 0f;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // HealthShots: the right button, as if her player pressed it.
        internal void TestClaw() => clawAsked = true;
        internal int TestClawHits => clawHits;
#endif
    }
}
