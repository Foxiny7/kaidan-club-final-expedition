using UnityEngine;

namespace HakoOnna
{
    // Freeing oneself at the container she hides in (the user, 2026-12-04: “开箱开到郁子有QTE 改成1.5秒内的 按一个按键”;
    // rules: MatchRules.OpenRescue.cs). ToItemSettings carries these to the rules.
    public sealed partial class GameConfig
    {
        [Header("Her opened container: the key to break free")]
        // The user's value: one key within 1.5 s; 2026-12-09: 60 % of that, .9 s (“QTE的输入时间改成原来的60％”).
        [Min(.1f)] public float openRescueSeconds = .9f;
        // 【占位】 On top, for the network's delay, like selfRescueGraceSeconds.
        [Min(0f)] public float openRescueGraceSeconds = .25f;
        // 【建议】 Only an explorer who carries a charm or a talisman gets the key, and it is spent on success, as in a
        // hunt. Off: everyone gets the key and nothing is spent.
        public bool openRescueNeedsCharm = true;
    }
}
