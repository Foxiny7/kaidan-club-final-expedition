using UnityEngine;

namespace HakoOnna
{
    // Health, healing and her claw (the user, 2026-12-09; rules: MatchRules.Health.cs, MatchRules.Healing.cs).
    // Every number not the user's own is 【建议】.
    public sealed partial class GameConfig
    {
        [Header("Health and healing (2026-12-09)")]
        [Min(1)] public int bandageHealth = 40;            // the user: “绷带回40滴血”
        [Min(.1f)] public float bandageSeconds = 3f;       // 【建议】 the hold
        [Min(.1f)] public float firstAidSeconds = 6f;      // 【建议】 the hold; it heals to full (the user)
        [Min(.5f)] public float healReach = 2f;            // 【建议】 a teammate this close, aimed at
        [Min(0f)] public float healEnergy = 1f;            // 【建议】 what a finished healing gives her, heard like a container
        [Range(0f, 100f)] public float lowHealth = 30f;    // 【建议】 below this the screen's edges bleed

        [Header("Her claw (2026-12-09)")]
        [Min(1)] public int clawDamage = 20;               // 【建议】
        [Min(.1f)] public float clawCooldownSeconds = 1f;  // 【建议】
        [Min(.1f)] public float clawRange = 1.5f;          // 【建议】 from her chest
        [Range(5f, 180f)] public float clawDegrees = 60f;  // 【建议】 the whole cone, ±30°
        [Min(0f)] public float clawWindupSeconds = .25f;   // 【建议】 from the press to the hit
        // The recovery is the rest of the cooldown: no swing and no pounce, full speed (the user, 2026-12-10).
        // Whoever the claw hits runs faster for a moment (the user, 2026-12-10: “被挠中的人在1秒内获得50％的移速”).
        [Min(1f)] public float clawSpurFactor = 1.5f;      // the user
        [Min(0f)] public float clawSpurSeconds = 1f;       // the user
    }
}
