using UnityEngine;
using UnityEngine.InputSystem;

namespace HakoOnna
{
    // The keys of an explorer who watches after being taken or walking out of the gate (SpectatorView).
    public sealed partial class GameConfig
    {
        [Header("Spectating")]
        // Changes between the view from behind the watched teammate and the view from their eyes (the user,
        // 2026-12-04: “死亡后可选第一人称或第三人称视角”). 【占位】 C: V, the first thought, is the talk key (voiceKey),
        // which the dead use now to talk to each other.
        public Key spectatorViewKey = Key.C;
    }
}
