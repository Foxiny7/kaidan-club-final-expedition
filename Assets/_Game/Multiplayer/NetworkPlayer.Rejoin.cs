using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // An explorer's pawn through a lost connection (the user, 2026-12-04: “掉线中途重连加入”; the session's side is
    // LocalSession.Rejoin.cs). In a room's match the pawn is not removed with its connection: the server owns it
    // for as long as the seat is held, it stands where it stood, and the player's next connection is made its
    // owner again. So a pawn's owner is no longer who it is: MatchId is, the number its player has for the whole
    // match (MatchIds), and the rules know it by that.
    public sealed partial class NetworkPlayer
    {
        // Every explorer's pawn on this machine, the ones without a connection behind them too (the server's loops
        // over the connected clients' pawns would miss those).
        internal static readonly List<NetworkPlayer> All = new List<NetworkPlayer>();

        private readonly NetworkVariable<ulong> matchId = new(ulong.MaxValue);
        private ulong boundId;
        private bool bound;

        // The player's number in the match, on every screen. The quick launches have no rooms: there it is the owner.
        internal ulong MatchId => matchId.Value != ulong.MaxValue ? matchId.Value : OwnerClientId;

        // This machine plays this pawn. The server owns the pawn of a player whose connection is lost, and must not
        // take it for its own player's: not the host's screen, and not a server that would send it input.
        internal new bool IsOwner => base.IsOwner && (!IsServer || MatchId == OwnerClientId);

        // Server: the connection is lost and the seat is held (the pawn waits for its player).
        internal bool Away => IsSpawned && IsServer && base.IsOwner && MatchId != OwnerClientId;

        // Server, before the pawn is spawned: whose it is.
        internal void Bind(ulong id)
        {
            boundId = id;
            bound = true;
        }

        // First thing in OnNetworkSpawn.
        private void InitializeRejoin()
        {
            if (IsServer) matchId.Value = bound ? boundId : OwnerClientId;
            All.RemoveAll(pawn => !pawn);   // left over from a session that ended without despawning
            if (!All.Contains(this)) All.Add(this);
            // A pawn handed to a new connection is not its "player object" as the network sees it on that client;
            // the game looks its own pawn up there (the HUD, the voice, the hunt's view).
            var local = NetworkManager.LocalClient;
            if (IsOwner && local != null && local.PlayerObject != NetworkObject) local.PlayerObject = NetworkObject;
        }

        // In OnNetworkDespawn.
        private void ReleaseRejoin() => All.Remove(this);

        // Server: the connection is lost. Whatever was being held down or searched stops; the flashlight stays as
        // it was. If she holds them, that goes on (no key comes from nobody).
        internal void WentAway()
        {
            EndServerSearch();
            EndServerHold(false);
            EndServerUse(false);
            serverMove = Vector2.zero;
            serverGait = Gait.Walk;
            serverJump = false;
            inputQueue.Clear();
        }

        // Server: the player is back on a new connection, whose input counts start again.
        internal void CameBack()
        {
            serverHasInput = false;
            serverMove = Vector2.zero;
            serverJump = false;
            inputQueue.Clear();
            lastInputAt = 0f;
            claimedEyeAt = -1f;   // NetworkPlayer.Predict.cs: aimed from the pawn until the new connection says
        }

        // Owner, from the session's snapshot for a player who came back (LocalSession.Rejoin.cs): the containers this
        // player had opened (green on the map again) and the ones the others opened (yellow until seen again
        // 【建议】: whether this player had seen them before is not kept), and their own route if it was done.
        internal void RestoreKnown(int[] own, int[] others, bool personal)
        {
            if (own != null)
                foreach (int box in own) MarkOpenedOnMap(box);
            if (others != null)
                foreach (int box in others) NoteTeammateOpened(box);
            if (personal) personalDone = true;
        }
    }
}
