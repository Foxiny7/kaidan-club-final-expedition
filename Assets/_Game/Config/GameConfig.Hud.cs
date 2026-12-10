using UnityEngine;

namespace HakoOnna
{
    // The numbers of the "hud" slice of the 2026-12-04 playtest changes (the things in the bag).
    public sealed partial class GameConfig
    {
        // The metal detector's battery (the user, 2026-12-04: “金属探测仪 … 同样加入电量系统”): seconds of searching on a
        // full one, spent only while it is switched on (MatchRules.Detector.cs). 【占位】 the flashlight's 360.
        [Header("Metal detector")]
        // 360 → 120: it runs down three times as fast (the user, 2026-12-05: “金属探测仪的电量消耗改成原来的3倍”).
        // 120 → 80: 1.5 times the drain again (the user, 2026-12-06: “金属探测仪的电量消耗增加到目前的1.5倍”).
        [Min(1f)] public float detectorChargeSeconds = 80f;
    }
}
