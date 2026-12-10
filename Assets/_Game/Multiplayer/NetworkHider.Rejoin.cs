using Unity.Netcode;

namespace HakoOnna.Multiplayer
{
    // Her pawn through a lost connection (the user, 2026-12-04: “掉线中途重连加入”; LocalSession.Rejoin.cs). In a
    // room's match the pawn stays on the server while her seat is held, seen by nobody, and her player's next
    // connection is made its owner. Her number in the rules is her player's number in the match, not the pawn's
    // owner.
    public sealed partial class NetworkHider
    {
        private ulong boundId;
        private bool bound;

        // Server, before the pawn is spawned: whose it is.
        internal void Bind(ulong id)
        {
            boundId = id;
            bound = true;
        }

        // Server: her player's number in the match (the quick launches have no rooms: the owner).
        internal ulong MatchId => bound ? boundId : OwnerClientId;
        internal int RulesId => checked((int)MatchId);

        // This machine plays her. Never the server for a pawn it only keeps for a player whose connection is lost.
        internal new bool IsOwner => base.IsOwner && (!IsServer || MatchId == OwnerClientId);

        // First thing in OnNetworkSpawn: on a connection she came back on, the network does not count this pawn as
        // that client's "player object"; the game looks its own pawn up there (HuntView, the voice, the menu).
        private void InitializeRejoin()
        {
            var local = NetworkManager.LocalClient;
            if (IsOwner && local != null && local.PlayerObject != NetworkObject) local.PlayerObject = NetworkObject;
        }
    }
}
