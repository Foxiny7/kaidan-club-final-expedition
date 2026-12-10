using HakoOnna.Art;
using HakoOnna.Localization;
using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // An explorer's health (the user, 2026-12-09: “所有人的生命值都改成100HP”; rules: MatchRules.Health.cs) and
    // healing it with a bandage or the first-aid kit (MatchRules.Healing.cs): the left button held on oneself, the
    // right one on a teammate within reach.
    // Server: wounds (her claw; later the wandering spirits), and the fall where they stand when none is left.
    // Owner: the number at the bottom left, the edges bleeding when it is low, a flash of red on every wound.
    // Everyone: the body left lying (ExplorerCorpse.FallFrom). The teammates see the number in the column at the left
    // (LocalSession.Team.cs); she never sees it.
    public sealed partial class NetworkPlayer
    {
        // The owner's own number. Not for the others' screens (Team.cs carries it to the teammates, never to hers).
        private readonly NetworkVariable<byte> health = new(MatchRules.MaxHealth, NetworkVariableReadPermission.Owner);
        private float woundedAt = -10f, healthShown = MatchRules.MaxHealth;

        private const float WoundFlashSeconds = .6f;

        // Server, each fixed step: the rules' number to the owner (also after a heal, a rejoin, a death).
        private void TickHealth()
        {
            if (explorer == null || session.Rules == null) return;
            byte now = (byte)Mathf.Clamp(session.Rules.Health(PlayerId), 0, MatchRules.MaxHealth);
            if (explorer.Role == Role.Explorer && health.Value != now) health.Value = now;
        }

        // Server: something hurt this explorer (her claw; later the spirits, the bad mushrooms). `from`: where it came
        // from, for which way the body falls. `claw`: her claw; one who lives through it runs faster for a moment
        // (GameConfig.clawSpurFactor, clawSpurSeconds; the user, 2026-12-10).
        internal HurtOutcome Wound(int amount, Vector3 from, bool claw = false)
        {
            var rules = session.Rules;
            if (rules == null || !IsSpawned || explorer == null) return HurtOutcome.None;
            rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            var outcome = rules.Hurt(PlayerId, amount);
            if (outcome == HurtOutcome.None) return outcome;
            BreakHealing();
            var away = transform.position - from;
            away.y = 0f;
            away = away.sqrMagnitude > 1e-4f ? away.normalized : -transform.forward;
            if (outcome == HurtOutcome.Hurt)
            {
                health.Value = (byte)rules.Health(PlayerId);
                if (claw) spurredUntil = Time.fixedTime + config.clawSpurSeconds;
                WoundedRpc(claw);
                return outcome;
            }
            DiedOfWounds(away);
            return outcome;
        }

        // Server: their health ran out. As after an execution (ExecutedByHer): what they carried is already on the
        // floor (the rules' Died → LocalSession.SpillDeath); the body falls on every screen, and the pawn goes.
        private void DiedOfWounds(Vector3 away)
        {
            EndServerSearch();
            EndServerHold(true);
            SyncBag();
            heldItem.Value = -1;
            lampOn.Value = false;
            health.Value = 0;
            FellRpc(away * 1.2f + Vector3.up * .2f);
            if (session.TestBox < 0) session.StartCoroutine(RemoveAfterExecution());
            session.CheckEnding();
        }

        [Rpc(SendTo.Everyone)]
        private void FellRpc(Vector3 push)
        {
            // The flashlight hangs under the model and is placed by this script each frame: the body's copy would leave
            // it in the air (check 12-10). It drops to the floor with the rest of the bag instead.
            if (lampModel) lampModel.gameObject.SetActive(false);
            if (beam) beam.enabled = false;
            if (visual) ExplorerCorpse.FallFrom(visual, push);
            if (IsOwner)
            {
                executed = taken = true;
                if (Mapping) ShowExplorerMap(false);
                if (requested >= 0) LeaveInspection();
                if (safePanel) CloseSafe();
                BlackOut(3f);
                return;
            }
            HideTaken();
        }

        // The owner: the flash, and after her claw the same burst of speed on its own screen as on the server.
        [Rpc(SendTo.Owner)]
        private void WoundedRpc(bool claw)
        {
            woundedAt = Time.unscaledTime;
            if (claw && !IsServer) spurredUntil = Time.fixedTime + config.clawSpurSeconds;
        }

        // ---------------------------------------------------------------- the owner's screen

        // Under everything else: the edges bleed while health is low, and flash on every wound.
        private void DrawWounds()
        {
            float flash = 1f - Mathf.Clamp01((Time.unscaledTime - woundedAt) / WoundFlashSeconds);
            float low = health.Value < config.lowHealth ? Mathf.Lerp(.55f, .9f, 1f - health.Value / Mathf.Max(1f, config.lowHealth)) : 0f;
            // A slow beat while low (【建议】), never quite gone.
            if (low > 0f) low *= .8f + .2f * Mathf.Sin(Time.unscaledTime * 5f);
            float alpha = Mathf.Max(low, flash * .85f);
            if (alpha > 0f) HudSkin.Edges(HudSkin.Faded(new Color(.5f, 0f, .02f), alpha));
        }

        // Bottom left, under the stamina line: the word and the number, and a line as long as what is left.
        private void DrawHealth()
        {
            int now = health.Value;
            if (Event.current.type == EventType.Repaint)
                healthShown = Mathf.MoveTowards(healthShown, now, Time.unscaledDeltaTime * 60f);
            bool low = now < config.lowHealth;
            float left = HudSkin.Px(56), top = Screen.height - HudSkin.Px(26), width = HudSkin.Px(190);
            var colour = low ? HudSkin.Red : HudSkin.Paper;
            HudSkin.Bar(new Rect(left, top, width, HudSkin.Px(4)), HudSkin.Faded(Color.black, .55f));
            // What was just lost shows a moment longer, darker.
            HudSkin.Bar(new Rect(left, top, width * Mathf.Clamp01(healthShown / MatchRules.MaxHealth), HudSkin.Px(4)),
                HudSkin.Faded(HudSkin.Red, .45f));
            HudSkin.Bar(new Rect(left, top, width * Mathf.Clamp01(now / (float)MatchRules.MaxHealth), HudSkin.Px(4)), colour);
            // The number stays paper-coloured: red on the red edges below lowHealth could not be read (check 12-10).
            HudSkin.Text(new Rect(left, top - HudSkin.Px(28), width, HudSkin.Px(26)),
                GameText.Get("hud.health", now), 17f, HudSkin.Faded(HudSkin.Paper, low ? 1f : .75f), TextAnchor.MiddleLeft);
        }

        // ---------------------------------------------------------------- healing (MatchRules.Healing.cs)

        // The teammate this explorer aims at to heal: still in the match, within reach, the aim on them and nothing
        // between. `slack`: what the server allows on top (the owner's view is a moment ahead).
        private NetworkPlayer MateAt(Vector3 direction, float slack = 0f)
        {
            var eye = AimEye;
            float reach = config.healReach + slack, closest = float.MaxValue;
            NetworkPlayer found = null;
            foreach (var mate in All)
            {
                if (!mate || mate == this || !mate.IsSpawned || mate.Taken || mate.escaped || mate.leaving) continue;
                var feet = mate.transform.position;
                var flat = feet - transform.position;
                flat.y = 0f;
                if (flat.magnitude > reach + .3f || Mathf.Abs(feet.y - transform.position.y) > 1.2f) continue;
                // Five points up the body, from the knees to the head: the nearest one along the aim within reach.
                for (int i = 0; i < 5; i++)
                {
                    var point = Vector3.Lerp(feet + Vector3.up * .35f, mate.Head, i / 4f);
                    float along = Vector3.Dot(point - eye, direction);
                    if (along < 0f || along > reach + .3f) continue;
                    if ((point - (eye + direction * along)).magnitude > .35f + slack * .5f) continue;
                    if (along >= closest || !ClearTo(point)) continue;
                    closest = along;
                    found = mate;
                }
            }
            return found;
        }

        // Still close enough to go on (owner and server): the aim may wander while the hands are busy.
        private bool MateStillNear(NetworkPlayer mate, float slack) =>
            mate && mate.IsSpawned && !mate.Taken && !mate.escaped && !mate.leaving &&
            (mate.transform.position - transform.position).magnitude <= config.healReach + slack;

        // Owner: the right button pressed with a bandage or the kit in hand, on a teammate.
        private bool BeginHealMate(Vector3 direction)
        {
            var mate = MateAt(direction);
            if (!mate) return false;
            return BeginUse(Use.HealMate, false, direction, checked((int)mate.MatchId));
        }

        // Server, BeginUseRpc: how long the hold takes (0: refused).
        private float HealHold(Use what, int id, ItemKind held, Vector3 direction)
        {
            var rules = session.Rules;
            if (!rules.CanHeal(PlayerId, what == Use.HealMate ? id : PlayerId, held)) return 0f;
            if (what == Use.HealMate)
            {
                var mate = session.PawnOf(id);
                if (!mate || MateAt(direction, .5f) != mate) return 0f;
            }
            return (float)rules.HealSeconds(held);
        }

        // Server, TickUse: the hold goes on only while the teammate stays near and may still be healed.
        private bool KeepHealing()
        {
            if (serverUse == Use.Heal) return session.Rules.CanHeal(PlayerId, PlayerId, serverUseKind);
            var mate = session.PawnOf(serverUseId);
            return MateStillNear(mate, .75f) && session.Rules.CanHeal(PlayerId, serverUseId, serverUseKind);
        }

        // Server, TickUse: the hold is done.
        private void FinishHeal(Use what, int id)
        {
            int patient = what == Use.HealMate ? id : PlayerId;
            if (session.Rules.FinishHeal(PlayerId, patient, serverUseKind) <= 0) return;
            // 【建议】 Unwrapping is heard a little, like a container.
            if (config.healEnergy > 0f) session.Hear(transform.position, config.healEnergy, this);
            var pawn = session.PawnOf(patient);
            if (pawn) pawn.TickHealth();
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // HealthShots: the number as the owner has it, and a heal begun as the button would begin it and kept on as if
        // the button stayed down (UseItems).
        private bool testPressed;
        internal int TestHealth => health.Value;
        internal bool TestSpurred => SpurSpeed > 1f;
        internal bool TestHealing => use == Use.Heal || use == Use.HealMate;
        internal bool TestServerHealing => serverUse == Use.Heal || serverUse == Use.HealMate;
        internal bool TestBeginHeal(NetworkPlayer mate)
        {
            testPressed = true;
            var direction = Quaternion.Euler(pitch, yaw, 0f) * Vector3.forward;
            if (mate) BeginUse(Use.HealMate, false, direction, checked((int)mate.MatchId));
            else BeginUse(Use.Heal, false, direction);
            return serverUse == (mate ? Use.HealMate : Use.Heal);
        }
        internal void TestLetGo() => testPressed = false;
        internal NetworkPlayer TestMateAt() => MateAt(Quaternion.Euler(pitch, yaw, 0f) * Vector3.forward);
#endif

        // Server: a wound breaks off any healing this explorer was doing and any being done on them (【建议】).
        private void BreakHealing()
        {
            if (serverUse == Use.Heal || serverUse == Use.HealMate) EndServerUse(true);
            foreach (var other in All)
                if (other && other != this && other.serverUse == Use.HealMate && other.serverUseId == PlayerId) other.EndServerUse(true);
        }
    }
}
