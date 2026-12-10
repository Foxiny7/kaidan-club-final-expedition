using UnityEngine;

namespace HakoOnna
{
    // Coming back into a match after a lost connection (the user, 2026-12-04: “掉线中途重连加入”;
    // LocalSession.Rejoin.cs).
    public sealed partial class GameConfig
    {
        // 【占位】 How long a seat is held for a player whose connection is lost, explorer or her (seconds). The pawn
        // stays in the house meanwhile; when the time is up the explorer leaves the match and what they carried
        // falls where they stood.
        [Min(1f)] public float rejoinHoldSeconds = 180f;
    }
}
