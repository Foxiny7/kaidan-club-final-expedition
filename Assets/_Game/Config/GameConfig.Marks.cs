using UnityEngine;

namespace HakoOnna
{
    // The guide markers on an explorer's own screen (NetworkPlayer.Marks.cs; the user, 2026-12-04: “持有火柴时会用图标
    // 标注最近的可点燃的灯”, “持有钥匙会标注最近可交互的容器或者房间”). All 【占位】.
    public sealed partial class GameConfig
    {
        // 【占位】 How often the nearest lamp, padlock or locked door is looked for again (seconds). One kind of marker
        // is worked out at a time, so with matches and all three keys in the bag each is redone every fourth time.
        [Min(.05f)] public float markRefreshSeconds = .3f;
        // 【占位】 How many of the candidates nearest in a straight line are then measured by the way on foot.
        [Range(1, 8)] public int markCandidates = 4;
        // 【占位】 Picking those candidates, one on another floor counts as this much farther (m): straight up through
        // the ceiling is near, the way there by the stairs is not.
        [Min(0f)] public float markFloorPenalty = 10f;
        // 【占位】 A marker fades out while its thing is within arm's reach and within this angle of the middle of the
        // view (degrees), so that it does not sit on the prompt.
        [Range(1f, 90f)] public float markFadeCone = 24f;
    }
}
