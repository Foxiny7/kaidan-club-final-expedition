using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // What her peek reads of an explorer (NetworkHider.Peek.cs; the user, 2026-12-04: “郁子新增能力，按住R 可以窥视最近的
    // 一个探索者的第一人称视角”). The pawn's place, crouch and yaw are on every client already (NetworkTransform); the
    // view's pitch used to go out only with the flashlight on or the shotgun in hand (lampAngles). It now goes out at
    // all times, apart from those: in whole degrees, one byte, written by the server from the owner's input and sent
    // only when the degree changes. Nothing secret: it is where an explorer looks, as the flashlight already showed.
    public sealed partial class NetworkPlayer
    {
        private readonly NetworkVariable<sbyte> lookPitch = new();

        // Positive looks down, like the camera's own angle.
        internal float SharedPitch => lookPitch.Value;

        // Server, SubmitInputRpc: the owner's camera pitch (0–360 as Unity gives it).
        private void ShareLook(float cameraPitch)
        {
            if (!float.IsFinite(cameraPitch)) return;
            var degrees = (sbyte)Mathf.RoundToInt(Mathf.Clamp(Mathf.DeltaAngle(0f, cameraPitch), -90f, 90f));
            if (degrees != lookPitch.Value) lookPitch.Value = degrees;
        }
    }
}
