using UnityEngine;

namespace HakoOnna
{
    // The hunt's own numbers added after the first playtest (2026-12-04). All 【占位】.
    public sealed partial class GameConfig
    {
        // Her way back into a container at the end of a hunt (HuntView.Return.cs; the user, 2026-12-04: she runs to
        // the container nearest on foot "然后才缩到箱子里，玩家可以看到").
        // 【占位】 How long she takes to climb in once she stands at it; only then is she hidden.
        [Min(.1f)] public float returnClimbSeconds = 1.2f;
        // 【占位】 The match must not hang on her walk: no progress for this long, or the whole way back taking
        // longer than returnMaxSeconds, and she is put straight into the nearest container.
        [Min(.5f)] public float returnStallSeconds = 2.5f;
        [Min(1f)] public float returnMaxSeconds = 25f;
    }
}
