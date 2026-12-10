using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    public sealed partial class NetworkPlayer
    {
        // Only a coarse bearing and loudness leave the server. No destination or world position is sent.
        internal void HearRoll(Vector3 origin)
        {
            var delta = origin - transform.position;
            float distanceFraction = delta.magnitude / config.RollHearingRange;
            if (distanceFraction > 1f) return;
            int sector = Mathf.RoundToInt(Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg / 45f);
            byte bearing = (byte)((sector + 8) % 8), level = (byte)(distanceFraction < 1f / 3 ? 3 : distanceFraction < 2f / 3 ? 2 : 1);
            PlayRollRpc(bearing, level);
            // The dead watching this explorer hear the same roll from the same side (SpectatorView).
            foreach (ulong spectator in session.SpectatorsOf(this))
                WatchedRollRpc(bearing, level, RpcTarget.Single(spectator, RpcTargetUse.Temp));
        }

        [Rpc(SendTo.Owner)]
        private void PlayRollRpc(byte sector, byte level)
        {
            if (!IsOwner) return;   // a pawn the server keeps for a lost connection (NetworkPlayer.Rejoin.cs)
            PlayRollCue(config, playerCamera.transform.position, sector, level);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            ReceivedRolls++;
            LastRollSector = sector;
#endif
        }

        internal static void PlayRollCue(GameConfig config, Vector3 listener, byte sector, byte level)
        {
            var bearing = Quaternion.Euler(0, sector * 45, 0) * Vector3.forward;
            var range = level == 3 ? "Near" : level == 2 ? "Mid" : "Far";
            var variant = (char)('A' + Random.Range(0, 3));
            var clip = Resources.Load<AudioClip>($"Foley/Roll_{range}_{variant}") ?? Resources.Load<AudioClip>("HiderRoll");
            AudioSource.PlayClipAtPoint(clip, listener + bearing, config.RollVolume(level));
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal int ReceivedRolls { get; private set; }
        internal byte LastRollSector { get; private set; }
#endif
    }
}
