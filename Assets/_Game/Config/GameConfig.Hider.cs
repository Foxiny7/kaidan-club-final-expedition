using UnityEngine;
using UnityEngine.InputSystem;

namespace HakoOnna
{
    // Her player's own keys and views while she hides (NetworkHider.Views.cs, NetworkHider.Peek.cs).
    public sealed partial class GameConfig
    {
        [Header("Hider views")]
        // Held while she hides (NetworkHider.Peek.cs; the user, 2026-12-05: “窥视改成蓄力，然后高亮最近的一个探索者”,
        // in place of 2026-12-04's view through their eyes): after peekChargeSeconds the nearest living explorer shows
        // through the walls for peekMarkSeconds. No cost and no cooldown 【建议】.
        public Key peekKey = Key.R;
        // Her arms on her own screen in the hunt (HuntView.FirstPerson.cs; the user, 2026-12-05, point 18). Look not
        // approved yet: off here brings back the view without them.
        public bool huntFirstPersonArms = true;
        [Min(.1f)] public float peekChargeSeconds = 1.5f;
        [Min(.5f)] public float peekMarkSeconds = 5f;
        // An explorer's pitch reaches the other screens in whole degrees (NetworkPlayer.Peeked.cs): how fast a
        // first-person spectator's camera settles on each new one, per second 【占位】.
        [Min(1f)] public float peekPitchRate = 18f;
    }
}
