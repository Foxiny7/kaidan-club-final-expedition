using System;

namespace HakoOnna.Rules
{
    // Her energy and her hunts (rework 7.1; numbers settled 2026-12-02, rework 7.17). Every number is a playtest
    // placeholder that GameConfig carries.
    // After the first playtest (the user, 2026-12-04): holding someone drains like the rest of the hunt and the grab
    // has no fixed price; out of energy she is not put back at once but runs back (HuntPhase.Returning); and a
    // teammate's talisman that frees the one she holds ends the hunt.
    public sealed class HuntSettings
    {
        // The energy itself.
        public double EnergyCap = 100;
        public double HuntThreshold = 60;         // the energy she needs to come out, the first time and every time
        public double DrainPerSecond = 4;         // while she is out, also while she holds someone (the user, 2026-12-04)
        public double ExecuteCost = 0;            // taken once as she grabs: nothing any more (the user, 2026-12-04)
        public double ExecuteSeconds = 6;         // from the grab to the execution: the others' time to free them
        public double EmergeSeconds = 1.5;        // climbing out of the container, which costs nothing
        public double CooldownSeconds = 30;       // back in a container: no new hunt for this long

        // Where it comes from while she hides. Sounds are scaled by Heard().
        public double TimePerSecond = .15;
        public double VoicePerSecond = .6;        // per explorer talking
        public double RunPerSecond = .15;         // per explorer running
        public double DoorEnergy = .5;            // a door opened or shut
        public double ContainerEnergy = 1;        // a container opened or shut
        public double SearchEnergy = 2;           // a search finished
        public double UnlockEnergy = 1;           // a padlock or a locked door undone
        public double SafeWrongEnergy = 10;       // a wrong code on the safe
        public double ProximityRange = 6;         // an explorer this close to her container
        public double ProximityPerSecond = .3;    // per such explorer
        // A crouching explorer that close gives her this much of it (the user, 2026-12-05: “蹲下给予范围内郁子的能量减半
        // 或者没有”; before, crouching changed nothing here). 【建议】 half, not none: none would make crouching beside
        // her container free.
        public double ProximityCrouchFactor = .5;

        // V1.3 7.3: how a sound reaches her.
        public double HearingRange = 12;
        public double WallFactor = .5;            // another room on the same floor
        public double FloorFactor = .25;          // another floor

        // After a pounce that caught nobody, and after a talisman threw her back: she can do nothing for this long.
        public double WhiffSeconds = .8;
        public double StunSeconds = 1.5;

        // The kill route (rework 2.6).
        public double Health = 300;

        // The crowd (the user, 2026-12-05: “郁子的能量获取根据发出声音的人数获取 人聚堆越容易引发猎杀”): a sound an
        // explorer makes is worth more when others close to them are making sounds too. Counted: the explorers who made
        // a sound she heard in the last CrowdWindow seconds and stand within CrowdRange metres of this one, this one
        // included. Their sounds are multiplied by CrowdFactors[count - 1] (the last one for more).
        public double CrowdRange = 8;
        public double CrowdWindow = 1;
        public double[] CrowdFactors = { 1, 1.5, 2, 2.5, 3 };

        public double Crowd(int makers)
        {
            if (makers <= 1 || CrowdFactors == null || CrowdFactors.Length == 0) return 1;
            return CrowdFactors[Math.Min(makers, CrowdFactors.Length) - 1];
        }

        // How much of a sound's energy reaches her from `distance` metres away.
        public double Heard(double amount, double distance, bool sameRoom, bool sameFloor)
        {
            if (!(distance >= 0) || !(HearingRange > 0)) return 0;
            double falloff = Math.Max(0, 1 - distance / HearingRange);
            return amount * falloff * (sameRoom ? 1 : sameFloor ? WallFactor : FloorFactor);
        }
    }

    // Hidden: in a container. Emerging: climbing out (no drain, cannot grab). Hunting: out and free. Holding: she has
    // someone and cannot move. Dead: beaten down (the kill route). Returning: the hunt is over and she is on her way
    // back into a container, where everyone can see her (the user, 2026-12-04): the game walks her there and then
    // calls ReturnTo; nothing drains, she cannot grab, weapons, traps and talismans still reach her.
    public enum HuntPhase { Hidden, Emerging, Hunting, Holding, Dead, Returning }

    public sealed partial class MatchRules
    {
        private HuntSettings hunt = new HuntSettings();
        private double energy, health = -1;
        private double? huntClock;          // the moment the energy and the hunt were last brought up to date
        private double phaseEndsAt, busyUntil, cooldownUntil;
        private int held = -1;
        private int heldHealth;             // the held explorer's health as she caught them (DrainHeld)

        public HuntSettings Hunt
        {
            get => hunt;
            set => hunt = value ?? throw new ArgumentNullException(nameof(value));
        }

        public HuntPhase Phase { get; private set; }

        // Only her own screen may ever be told this number.
        public double Energy => energy;

        public double GhostHealth => health < 0 ? hunt.Health : health;

        // The explorer she is holding (-1: nobody).
        public int Held => held;

        // The last explorer a hunt took, and how many it has taken so far: the game watches the count go up.
        public int Executions { get; private set; }
        public int LastExecuted { get; private set; } = -1;

        // Missed a grab or thrown back by a talisman: she can neither grab nor move yet (on her way back: she stands
        // dazed and then goes on).
        public bool Staggered => (Phase == HuntPhase.Hunting || Phase == HuntPhase.Returning) && now < busyUntil;

        public double CooldownLeft => Phase == HuntPhase.Hidden ? Math.Max(0, cooldownUntil - now) : 0;

        public bool CanHunt => hakoOnna != null && Phase == HuntPhase.Hidden && hakoOnna.ContainerId.HasValue &&
            energy >= hunt.HuntThreshold && now >= cooldownUntil && teamWin == Ending.None &&
            sealBox < 0 &&   // a talisman on her container keeps her in (MatchRules.Items.cs)
            OpenGrabVictim < 0;   // she has someone at her opened container (MatchRules.OpenRescue.cs)

        // A sound, a search, someone near: only while she hides (V1.2 2.5: nothing is gained during a hunt).
        public void GainEnergy(double amount)
        {
            if (hakoOnna == null || Phase != HuntPhase.Hidden || !(amount > 0) || GhostAway) return;   // GhostAway: MatchRules.Rejoin.cs
            energy = Math.Min(hunt.EnergyCap, energy + amount);
        }

        // The safe opened (the user, 2026-12-06: “当保险箱被成功打开时，郁子立刻获得最大值的能量”): her energy is full at
        // once, whatever she is doing. Out on a hunt, that hunt runs on it from here.
        public void FillEnergy()
        {
            if (hakoOnna == null || Phase == HuntPhase.Dead) return;
            energy = hunt.EnergyCap;
        }

        // She comes out of her container, by her own choice. Whoever is opening it finds it empty.
        public bool StartHunt(int playerId)
        {
            if (!CanHunt || !players.TryGetValue(playerId, out var player) || player != hakoOnna) return false;
            hakoOnna.ContainerId = null;
            Phase = HuntPhase.Emerging;
            phaseEndsAt = now + hunt.EmergeSeconds;
            busyUntil = 0;
            return true;
        }

        // She has caught someone. The six seconds drain like the rest of the hunt (AdvanceHunt); the fixed price is
        // nothing by default (HuntSettings.ExecuteCost). Not in the middle of a swing of her claw (ClawRecovering).
        public bool Grab(int playerId, int explorerId)
        {
            if (Phase != HuntPhase.Hunting || now < busyUntil || ClawRecovering || !players.TryGetValue(playerId, out var player) ||
                player != hakoOnna || !players.TryGetValue(explorerId, out var explorer) || explorer.Role != Role.Explorer)
                return false;
            if (explorer.SearchContainerId.HasValue)
                CloseSearch(explorer, containers[explorer.SearchContainerId.Value]);
            if (!FinalHunt) energy = Math.Max(0, energy - hunt.ExecuteCost);   // the final hunt costs nothing (MatchRules.FinalHunt.cs)
            held = explorerId;
            heldHealth = explorer.Health;
            Phase = HuntPhase.Holding;
            phaseEndsAt = now + hunt.ExecuteSeconds;
            return true;
        }

        // The hold takes the health the explorer had when she caught them, evenly over the six seconds (the user,
        // 2026-12-10: “处决改成每秒造成当前生命值的伤害，没处决成功可以爪击补刀这种玩法”; before, the hold took nothing and
        // the execution took everyone at once). The execution still comes at the end of the hold, and the last point
        // goes with it. Freed on the way (a talisman, the charm, the camera, her death), they keep what is left, and her
        // claw can finish them. `at`: the moment the hold has run to.
        private void DrainHeld(double at)
        {
            if (held < 0 || !players.TryGetValue(held, out var victim) || victim.Role != Role.Explorer) return;
            double left = Math.Max(0, phaseEndsAt - at) / Math.Max(1e-6, hunt.ExecuteSeconds);
            victim.Health = Math.Max(1, Math.Min(victim.Health, (int)Math.Ceiling(heldHealth * left - 1e-9)));
        }

        public bool IsHeld(int explorerId) => held >= 0 && held == explorerId;

        // A grab that caught nobody.
        public void Whiff()
        {
            if (Phase == HuntPhase.Hunting && now >= busyUntil) busyUntil = now + hunt.WhiffSeconds;
        }

        // A talisman stuck on her, or the held one's own charm (rework section 3): whoever she holds is free, and she is
        // thrown back and dazed. Returns the explorer freed (-1: she held nobody).
        // `talisman`: a talisman did it, stuck on her by an explorer or spent by the held one's own row of keys
        // (PressSelfRescue). The hunt is over and she goes back with the energy she has left (Returning); not in the
        // final hunt, where it only frees and dazes. The user, 2026-12-10: “改成主动使用符纸还是被动使用符纸都能结束她的
        // 猎杀” (since 2026-12-04, “还会直接打断箱女这次猎杀”, only a teammate's talisman that freed someone did). Without
        // it (the held one's charm) she is only thrown back and hunts on.
        public int Repel(bool talisman = false)
        {
            if (Phase != HuntPhase.Hunting && Phase != HuntPhase.Holding && Phase != HuntPhase.Returning) return -1;
            int freed = held;
            held = -1;
            if (Phase != HuntPhase.Returning) Phase = talisman && !FinalHunt ? HuntPhase.Returning : HuntPhase.Hunting;
            busyUntil = now + hunt.StunSeconds;
            return freed;
        }

        // Miho's camera (the user, 2026-12-06: “美穗的相机……拍摄到郁子可以直接结束她目前的猎杀”): a picture with her in
        // it ends the hunt. Whoever she holds is free and she goes back (Returning) with the energy she has left, as
        // after a teammate's talisman, but not thrown back or dazed. Only once she is all the way out (Hunting,
        // Holding); not in the final hunt, which runs to the end (MatchRules.FinalHunt.cs).
        // Returns the explorer freed (-1: she held nobody), or -2: no hunt was ended.
        public int EndHuntByPhoto()
        {
            if (FinalHunt || (Phase != HuntPhase.Hunting && Phase != HuntPhase.Holding)) return -2;
            int freed = held;
            held = -1;
            Phase = HuntPhase.Returning;
            return freed;
        }

        // A weapon hit her (rework 2.6): only while she is out. It never slows her and never frees the one she holds;
        // the last of her health ends the match for the team, and then whoever she holds lives.
        public bool Damage(int byExplorer, double amount)
        {
            if (hakoOnna == null || Phase == HuntPhase.Hidden || Phase == HuntPhase.Dead || !(amount > 0) ||
                !players.TryGetValue(byExplorer, out var striker) || striker.Role != Role.Explorer)
                return false;
            health = Math.Max(0, GhostHealth - amount);
            if (health > 0) return true;
            held = -1;
            Phase = HuntPhase.Dead;
            DeclareWin(Ending.Kill, byExplorer);
            return true;
        }

        // By her own choice: the hunt ends here and she goes back (Returning) with what energy is left. Not while she
        // holds someone, and not in the final hunt (MatchRules.FinalHunt.cs).
        public bool BeginReturn(int playerId)
        {
            if (FinalHunt || Phase != HuntPhase.Hunting || !players.TryGetValue(playerId, out var player) || player != hakoOnna)
                return false;
            Phase = HuntPhase.Returning;
            return true;
        }

        // Into a container, at the end of her way back (the game calls it once she has climbed in). What energy is
        // left stays.
        // `force`: the last resort when every container is being handled; whoever is at this one is pushed off it.
        public bool ReturnTo(int playerId, int containerId, bool force = false)
        {
            // No way back during the final hunt (MatchRules.FinalHunt.cs).
            if (FinalHunt || (Phase != HuntPhase.Hunting && Phase != HuntPhase.Returning) ||
                !players.TryGetValue(playerId, out var player) || player != hakoOnna ||
                IsCorpse(containerId) || !containers.TryGetValue(containerId, out var box))   // never the yamabushi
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

        // From AdvanceTo: the clock moved from `before` to `now`.
        private void AdvanceHunt()
        {
            if (hakoOnna == null || Phase == HuntPhase.Dead) return;
            // The first update after she arrived only starts the clock: the time before the match is not hers.
            double from = huntClock ?? now;
            huntClock = now;
            while (from < now)
            {
                switch (Phase)
                {
                    case HuntPhase.Hidden:
                        GainEnergy(hunt.TimePerSecond * (now - from));
                        from = now;
                        break;
                    case HuntPhase.Emerging:
                        if (now < phaseEndsAt) { from = now; break; }
                        from = Math.Max(from, phaseEndsAt);
                        Phase = HuntPhase.Hunting;
                        break;
                    case HuntPhase.Holding:
                        // The user, 2026-12-04 (over the rule of 2026-12-02 that nothing drained here): holding drains
                        // like the rest of the hunt, and at nothing the execution still runs to its end.
                        double until = Math.Min(now, phaseEndsAt);
                        if (!FinalHunt && until > from) energy = Math.Max(0, energy - hunt.DrainPerSecond * (until - from));
                        DrainHeld(until);
                        if (now < phaseEndsAt) { from = now; break; }
                        from = Math.Max(from, phaseEndsAt);
                        Execute();
                        break;
                    case HuntPhase.Hunting:
                        if (!FinalHunt) energy = Math.Max(0, energy - hunt.DrainPerSecond * (now - from));
                        from = now;
                        break;
                    default:
                        // Returning: nothing drains on the way back.
                        from = now;
                        break;
                }
            }
            // Out of energy in the open, or as the execution ended: the hunt is over and she goes back (the user,
            // 2026-12-04: “处决时能量耗尽完成处决再回最近的容器”). Never in the final hunt.
            if (Phase == HuntPhase.Hunting && energy <= 0 && !FinalHunt) Phase = HuntPhase.Returning;
        }

        private void Execute()
        {
            int victim = held;
            held = -1;
            Phase = HuntPhase.Hunting;
            if (!players.TryGetValue(victim, out var explorer) || explorer.Role != Role.Explorer) return;
            TakeExplorer(explorer);
            LastExecuted = victim;
            Executions++;
        }

        // The one she held is gone from the match (a lost connection): she is free again.
        private void ReleaseIfHeld(int playerId)
        {
            if (held != playerId) return;
            held = -1;
            if (Phase == HuntPhase.Holding) Phase = HuntPhase.Hunting;
        }
    }
}
