using HakoOnna.Rules;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HakoOnna
{
    [CreateAssetMenu(menuName = "Hako Onna/Game Config", fileName = "GameConfig")]
    public sealed partial class GameConfig : ScriptableObject
    {
        [SerializeField, Min(0.01f)] private float searchSeconds = 2f;
        // Her wait between two transfers (the user, 2026-12-03: 20 s; it was a 3 s test value). Since 2026-12-05 the wait
        // at the start of a match (25 since 2026-12-05; the asset holds it), falling to
        // transferCooldownMin as the padlocks are opened, reached at transferCooldownFullAt of them (RulesSettings).
        [SerializeField, Min(0f)] private float transferCooldownSeconds = 25f;
        [SerializeField, Min(0.01f)] private float walkSpeed = 3f;
        [SerializeField, Min(0.01f)] private float runSpeed = 5f;
        [SerializeField, Min(0.001f)] private float mouseSensitivity = 0.1f;
        [SerializeField, Min(0.1f)] private float playerHeight = 1.65f;
        [SerializeField, Min(0.01f)] private float playerRadius = 0.22f;
        [SerializeField, Min(0.1f)] private float eyeHeight = 1.58f;

        [SerializeField, Min(0.1f)] private float searchReach = 2.5f;
        [SerializeField, Min(.1f)] private float rollHearingRange = 12f;
        [SerializeField] private Vector3 rollVolumes = new(.6f, .8f, 1f);
        public float RollVolume(int level) => rollVolumes[level - 1];
        [Min(.1f)] public float mapOrbitDistance = 28f;
        [Min(0f)] public float mapFloorGap = 5f;
        public Key explorerMapKey = Key.Tab;
        // V1.4 3.7: a container a teammate opened turns green on my map once I have seen it from at most this far.
        [Min(0f)] public float mapSeenRange = 10f;
        public Key crouchKey = Key.LeftCtrl;
        [Min(.01f)] public float crouchSpeed = 1.5f;
        [Min(.1f)] public float crouchEyeHeight = .95f;
        [Min(.1f)] public float crouchHeight = 1.1f;
        [Range(0, 1)] public float crouchStepVolume = .3f;
        [Range(0, 1)] public float crouchStepRange = .4f;
        [Min(.01f)] public float crouchStepDistance = .8f;
        [Min(0f)] public float viewBlendSeconds = .25f;
        // Her room views show the explorers in the room (the user, 2026-12-05: “郁子查看房间的时候要能看到人物模型”).
        public bool showExplorersInRoomView = true;
        public bool quickHopEnabled;
        [Min(.1f)] public float quickHopHoldSeconds = .35f;
        [SerializeField, Min(0f)] private float safeLockSeconds = 20f;
        // V1.4 3.1 / 3.3 【占位】: holding E with the right key in the bag, on a container's padlock and on a locked door.
        [Min(.1f)] public float unlockSeconds = 1.5f;
        // Her transfer cooldown's floor, and the share of the match's padlocks open when it is reached (2026-12-05).
        [Min(0f)] public float transferCooldownMin = 12f;
        [Range(.05f, 1f)] public float transferCooldownFullAt = .6f;
        [Min(.1f)] public float doorUnlockSeconds = 2f;
        public float SafeLockSeconds => safeLockSeconds;
        public float RollHearingRange => rollHearingRange;
        public float SearchReach => searchReach;
        public float WalkSpeed => walkSpeed;
        public float RunSpeed => runSpeed;
        [SerializeField, Min(.1f)] private float jumpHeight = .65f;
        // 【占位】 Gravity times this while falling (the user, 2026-12-03: land sooner, more like real life). The rise is
        // untouched, so the jump is still jumpHeight high: 0.36 s up, 0.26 s down (0.36 at 1), 0.62 s in the air (0.73).
        [SerializeField, Min(1f)] private float fallGravityScale = 2f;
        [SerializeField, Min(.1f)] private float sprintSeconds = 6;
        [SerializeField, Min(.1f)] private float recoverySeconds = 8;
        [SerializeField, Min(0)] private float recoveryDelay = 1;
        [SerializeField, Range(.01f, 1)] private float resumeStamina = .3f;
        public float JumpHeight => jumpHeight;
        public float FallGravityScale => fallGravityScale;
        public float SprintSeconds => sprintSeconds;
        public float RecoverySeconds => recoverySeconds;
        public float RecoveryDelay => recoveryDelay;
        public float ResumeStamina => resumeStamina;
        public float MouseSensitivity => mouseSensitivity;
        public float PlayerHeight => playerHeight;
        public float PlayerRadius => playerRadius;
        public float EyeHeight => eyeHeight;

        // Her energy and her hunts (rework 7.17, 2026-12-02). All 【占位】 until playtests.
        [Header("Hunt energy")]
        [Min(1f)] public float energyCap = 100f;
        [Min(0f)] public float huntThreshold = 60f;
        [Min(0f)] public float huntDrainPerSecond = 4f;
        // Grabbing someone costs her nothing (the user, 2026-12-04, after the first playtest; it was 10).
        [Min(0f)] public float executeCost = 0f;
        [Min(.1f)] public float executeSeconds = 6f;
        [Min(0f)] public float emergeSeconds = 1.5f;
        [Min(0f)] public float huntCooldownSeconds = 30f;
        [Min(0f)] public float energyPerSecond = .15f;
        [Min(0f)] public float voicePerSecond = .6f;
        [Min(0f)] public float runEnergyPerSecond = .15f;
        [Min(0f)] public float doorEnergy = .5f;
        [Min(0f)] public float containerEnergy = 1f;
        [Min(0f)] public float searchEnergy = 2f;
        [Min(0f)] public float unlockEnergy = 1f;
        [Min(0f)] public float safeWrongEnergy = 10f;
        [Min(0f)] public float proximityRange = 6f;
        [Min(0f)] public float proximityPerSecond = .3f;
        // Crouched within proximityRange: this much of proximityPerSecond (HuntSettings.ProximityCrouchFactor).
        [Range(0f, 1f)] public float proximityCrouchFactor = .5f;
        [Min(.1f)] public float hearingRange = 12f;
        [Range(0, 1)] public float wallFactor = .5f;
        [Range(0, 1)] public float floorFactor = .25f;
        // The crowd (the user, 2026-12-05; HuntSettings.Crowd): sound makers within crowdRange of each other in the last
        // crowdWindowSeconds multiply their sounds by crowdFactors[count - 1].
        [Min(0f)] public float crowdRange = 8f;
        [Min(.05f)] public float crowdWindowSeconds = 1f;
        public float[] crowdFactors = { 1f, 1.5f, 2f, 2.5f, 3f };
        // After a pounce that caught nobody (the user, 2026-12-05: catching was too hard, .8 → .5; the same day, after
        // the third playtest: “僵直改成0.8s”).
        [Min(0f)] public float whiffSeconds = .8f;
        [Min(0f)] public float stunSeconds = 1.5f;
        [Min(1f)] public float ghostHealth = 300f;
        // Hauling at the well (rework 2.2): the whole haul is worth this much right beside her, falling to the least
        // at `salvageEnergyRange` metres and beyond; walls and floors do not count.
        [Min(0f)] public float salvageEnergyMax = 10f;
        [Min(0f)] public float salvageEnergyMin = 3f;
        [Min(.1f)] public float salvageEnergyRange = 30f;
        // The final hunt (rework 2.2): this much faster than `huntSpeed`.
        [Min(0f)] public float finalHuntSpeedBonus = .2f;
        [Header("Hunt movement")]
        // A little faster than an explorer's run (the user, 2026-12-02).
        [Min(.1f)] public float huntSpeed = 5.5f;
        // Her catch (the user, 2026-12-05: “重做郁子的抓人，太难抓了”): the left button is a pounce, pounceDistance
        // metres straight ahead over pounceSeconds, no steering and no jump in it. At every step of it (the first one
        // included) an explorer whose middle is within grabRange of hers, not behind her and not behind a wall, is
        // caught. 1.2 m from a standstill before; the dash makes up for the shorter reach. 【建议】 numbers.
        // After the third playtest (the user, 2026-12-05: “郁子扑击的范围改成原来的80％”): 3.5 → 2.8 m, over .35 → .28 s
        // so that she springs as fast as before and only stops sooner.
        [Min(.1f)] public float grabRange = .9f;
        [Min(0f)] public float pounceDistance = 2.8f;
        [Min(.05f)] public float pounceSeconds = .28f;
        [Min(0f)] public float knockbackDistance = 4f;
        [Min(.1f)] public float returnRange = 3f;
        // Her eyes when she is out: an ordinary first-person height whichever way she moves (the user, 2026-12-02).
        // Both follow her size (HakoOnnaHunter.Stature = 1.4: she stands 1.68 m; the user, 2026-12-02).
        [Min(.1f)] public float huntEyeHeight = 1.54f;
        [Min(.1f)] public float huntHeight = 1.68f;
        public Key huntKey = Key.H;
        [Min(0f)] public float huntHoldSeconds = 1f;

        // What the things in the bag do (rework 2.1, 2.6, section 3, 7.6–7.15; rules: MatchRules.Items.cs). The user's
        // values: sealSeconds, selfRescueSeconds, flashlightChargeSeconds, the trap's 60 % and 5 s, and since the first
        // playtest (2026-12-04) the weapons' damage, two shells to a box, one picture to a roll and the one minute of
        // the blood mirror, the photo frame and the kokkuri sheet. Everything else is 【占位】 until playtests.
        [Header("Items")]
        [Min(.1f)] public float sealSeconds = 20f;
        [Min(.1f)] public float ofudaStickSeconds = 1.5f;
        // How close to her a talisman can be stuck on her.
        [Min(.1f)] public float ofudaReach = 2.5f;
        // A talisman wasted on an empty container burns loudly: this much energy right beside her.
        [Min(0f)] public float ofudaBurnEnergy = 5f;
        // The user, 2026-12-04: 3 s (it was 2); 2026-12-09: 60 % of that (“QTE的输入时间改成原来的60％”).
        [Min(.1f)] public float selfRescueSeconds = 1.8f;
        [Min(0f)] public float selfRescueGraceSeconds = .25f;
        [Range(1, 6)] public int selfRescueKeyCount = 3;
        [Min(.1f)] public float tonicHoldSeconds = 1f;
        [Min(0f)] public float tonicSeconds = 15f;
        [Min(0f)] public float dipNeedleCooldown = 60f;
        // The user, 2026-12-04: 60 s each (they were 180).
        [Min(0f)] public float bloodMirrorCooldown = 60f;
        [Min(0f)] public float photoFrameCooldown = 60f;
        [Min(0f)] public float kokkuriCooldown = 60f;
        [Min(0f)] public float mirrorNearRange = 6f;
        [Min(0f)] public float mirrorMidRange = 15f;
        // The photo frame and the kokkuri sheet used with her within `hearingRange`.
        [Min(0f)] public float intelEnergy = 10f;
        // The thermometer's middle step: enough for the special transfer, which is not built yet.
        [Min(0f)] public float transferThreshold = 30f;
        // The user, 2026-12-04: sickle 20, wooden sword 20, nata 30, a shell 50, against her ghostHealth (they were 2,
        // 2, 3 and 10).
        [Min(0f)] public float kamaDamage = 20f;
        [Min(.05f)] public float kamaSeconds = 1f;      // the approved swings: sickle .99 s, wooden sword 1.53, nata 1.32, shot .63 (ExplorerHands)
        [Min(.1f)] public float kamaReach = 1.4f;
        [Min(0f)] public float bokkenDamage = 20f;
        [Min(.05f)] public float bokkenSeconds = 1.55f;
        [Min(.1f)] public float bokkenReach = 2.1f;
        [Min(0f)] public float nataDamage = 30f;
        [Min(.05f)] public float nataSeconds = 1.35f;
        [Min(.1f)] public float nataReach = 1.7f;
        [Min(0f)] public float shellDamage = 50f;
        [Min(.05f)] public float shotSeconds = .65f;
        [Min(.1f)] public float shotgunRange = 12f;
        // Half the angle of the shot's spread, and of a blade's swing (degrees).
        [Range(1, 45)] public float shotgunSpread = 6f;
        [Range(5, 80)] public float meleeArc = 35f;
        // The user, 2026-12-04: two shells to a box (it was 4).
        [Min(1)] public int shellsPerBox = 2;
        [Min(1f)] public float flashlightChargeSeconds = 360f;
        // Under this share of the charge the beam dims and flickers.
        [Range(0, 1)] public float flashlightLowCharge = .2f;
        [Min(.1f)] public float batterySwapSeconds = 2f;
        // Rework 7.4: walkie-talkies handed out at the start, first to the explorers who bring no thing of their own
        // (the user, 2026-12-04: “对讲机固定俩台 优先给没自带道具的”). Rework 7.9: seconds of talking on a full battery
        // (the user's value).
        [Min(0)] public int radiosPerMatch = 2;
        // 180 → 45: it runs down four times as fast (the user, 2026-12-05, with T made a switch).
        [Min(1f)] public float radioChargeSeconds = 45f;
        // The woodshed's armfuls in a match, for the whole team (the user, 2026-12-05: “去拿只能拿俩次”).
        [Min(1)] public int firewoodPerMatch = 2;
        // How long the lit fire burns before the living win, the final hunt with it (the user, 2026-12-05: 30 → 45).
        [Min(1f)] public float burnSeconds = 45f;

        // The voice (V1.3 phase 10; VoiceChat). All 【占位】 until playtests. The push-to-talk key is V1.3 10.2's; the
        // radio's is T (the user, 2026-12-03: “步话机按T 说话不要B”; T has been free since the flashlight went to the
        // right mouse button).
        [Header("Voice")]
        public Key voiceKey = Key.V;
        public Key radioKey = Key.T;
        // 【建议】 Two explorers this close get nothing from each other over the radio (the user, 2026-12-03).
        [Min(0f)] public float radioMuteRange = 10f;
        // How far a voice carries; beyond it nothing is sent. Walls and floors are weighed with wallFactor / floorFactor.
        [Min(1f)] public float voiceRange = 20f;
        // She hears further while she is out (V1.3 10.1, phase 8).
        [Min(1f)] public float huntVoiceRangeScale = 1.5f;
        // The open microphone opens above this level (root mean square) and stays open a moment after.
        [Range(0, .5f)] public float openMicLevel = .02f;
        [Min(0f)] public float openMicHoldSeconds = .4f;
        [Min(.1f)] public float trapSetSeconds = 2f;
        [Range(.05f, 1)] public float trapSpeed = .4f;
        [Min(0f)] public float trapSeconds = 5f;
        [Min(.05f)] public float trapRadius = .35f;
        [Min(.1f)] public float filmLoadSeconds = 2f;
        // The user, 2026-12-04: one picture to a roll (it was 3).
        [Min(1)] public int shotsPerRoll = 1;
        // Rework 7.14: how close and how near the middle of the picture she must be for Miho's photograph, and how
        // close she must have come to Kenta in a hunt he lives through.
        [Min(.1f)] public float photoRange = 8f;
        [Range(5, 60)] public float photoAngle = 30f;
        [Min(.1f)] public float narrowEscapeRange = 6f;
        // Rework 7.11: this close to the safe opens the gate route's tasks.
        [Min(.1f)] public float taskSafeRange = 3f;

        public ItemSettings ToItemSettings() => new ItemSettings
        {
            // GameConfig.OpenRescue.cs.
            OpenRescueSeconds = openRescueSeconds, OpenRescueGrace = openRescueGraceSeconds, OpenRescueNeedsCharm = openRescueNeedsCharm,
            SealSeconds = sealSeconds, SelfRescueSeconds = selfRescueSeconds, SelfRescueGrace = selfRescueGraceSeconds,
            SelfRescueKeyCount = selfRescueKeyCount, TonicSeconds = tonicSeconds, DipNeedleCooldown = dipNeedleCooldown,
            BloodMirrorCooldown = bloodMirrorCooldown, PhotoFrameCooldown = photoFrameCooldown, KokkuriCooldown = kokkuriCooldown,
            TransferThreshold = transferThreshold, KamaDamage = kamaDamage, KamaSeconds = kamaSeconds,
            BokkenDamage = bokkenDamage, BokkenSeconds = bokkenSeconds, NataDamage = nataDamage, NataSeconds = nataSeconds,
            ShellDamage = shellDamage, ShotSeconds = shotSeconds, ShellsPerBox = shellsPerBox,
            BandageHealth = bandageHealth, BandageSeconds = bandageSeconds, FirstAidSeconds = firstAidSeconds, HealReach = healReach,
            LampSeconds = flashlightChargeSeconds, Radios = radiosPerMatch, RadioSeconds = radioChargeSeconds, TrapSpeed = trapSpeed, TrapSeconds = trapSeconds, ShotsPerRoll = shotsPerRoll,
        };

        public HuntSettings ToHuntSettings() => new HuntSettings
        {
            EnergyCap = energyCap, HuntThreshold = huntThreshold, DrainPerSecond = huntDrainPerSecond,
            ExecuteCost = executeCost, ExecuteSeconds = executeSeconds, EmergeSeconds = emergeSeconds,
            CooldownSeconds = huntCooldownSeconds, TimePerSecond = energyPerSecond, VoicePerSecond = voicePerSecond,
            RunPerSecond = runEnergyPerSecond, DoorEnergy = doorEnergy, ContainerEnergy = containerEnergy,
            SearchEnergy = searchEnergy, UnlockEnergy = unlockEnergy, SafeWrongEnergy = safeWrongEnergy,
            ProximityRange = proximityRange, ProximityPerSecond = proximityPerSecond, HearingRange = hearingRange,
            ProximityCrouchFactor = proximityCrouchFactor,
            WallFactor = wallFactor, FloorFactor = floorFactor, WhiffSeconds = whiffSeconds, StunSeconds = stunSeconds,
            Health = ghostHealth,
            CrowdRange = crowdRange, CrowdWindow = crowdWindowSeconds,
            CrowdFactors = crowdFactors != null && crowdFactors.Length > 0 ? System.Array.ConvertAll(crowdFactors, f => (double)f) : new double[] { 1 },
        };

        public RulesSettings ToRulesSettings()
        {
            return new RulesSettings(searchSeconds, transferCooldownSeconds, unlockSeconds, transferCooldownMin, transferCooldownFullAt);
        }
    }
}
