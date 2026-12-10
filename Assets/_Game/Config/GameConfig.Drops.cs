using UnityEngine;

namespace HakoOnna
{
    // What a taken explorer leaves behind, and the highlight on things players have put on the floor (the user,
    // 2026-12-04: “玩家如果被处决身上的东西会爆出来”, “高亮被玩家丢在地上的道具，这个高亮不能透视，在旁边会特别高亮出来”;
    // rules: MatchRules.Death.cs, drawing: DropHighlight.cs). All 【占位】.
    public sealed partial class GameConfig
    {
        [Header("Dropped things: the highlight")]
        // 【占位】 Within this many metres of the eye the highlight is at its full strength.
        [Min(0f)] public float dropGlowNear = 3f;
        // 【占位】 Out to this many metres it is still drawn, faintly; beyond it not at all.
        [Min(.1f)] public float dropGlowFar = 10f;
        // 【占位】 How strong it is at the far end, as a share of the full strength.
        [Range(0f, 1f)] public float dropGlowFaint = .22f;
        // 【占位】 The colour: a warm paper white, apart from her red and the map's yellow and green.
        public Color dropGlowColour = new Color(1f, .86f, .55f);
        // 【占位】 At full strength: how opaque the glowing edge is, and how much of the thing's own face is covered.
        [Range(0f, 1f)] public float dropGlowEdge = .95f;
        [Range(0f, 1f)] public float dropGlowFace = .3f;
        // 【占位】 Near, it breathes: this share of its strength, this many times a second.
        [Range(0f, .5f)] public float dropGlowPulse = .18f;
        [Min(0f)] public float dropGlowPulseRate = .8f;
        // 【占位】 The glowing skin is the thing's own shape, this much larger.
        [Range(1f, 1.3f)] public float dropGlowSwell = 1.05f;

        [Header("Executed: where the bag's things land")]
        // 【占位】 The first ring round the body (m), and how much farther out each next ring lies.
        [Min(.2f)] public float dropSpillRadius = .5f;
        [Min(.1f)] public float dropSpillStep = .3f;
    }
}
