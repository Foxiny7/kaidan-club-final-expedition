using HakoOnna.Rules;

namespace HakoOnna.Multiplayer
{
    // The game's own server (Docs/HakoOnna_UI_Proposal.md 10.9): the user's Alibaba Cloud machine in Hong Kong, bought
    // 2026-12-03. Its rooms are dedicated servers (-hakoMode dedicated) on the game ports FirstPort, FirstPort + 1, … (at
    // most RoomStatus.MaxRooms of them), numbered from 1, each answering the room list on its game port +
    // RoomStatus.StatusOffset. -hakoServer <address> and -hakoServerPort <first port> point a build at other rooms, such as
    // ones run on this PC for a test.
    internal static class RoomServer
    {
        private const string DefaultAddress = "47.76.40.89";

        internal static string Address
        {
            get
            {
                var address = LocalSession.Argument("-hakoServer").Trim();
                return address.Length > 0 ? address : DefaultAddress;
            }
        }

        internal static ushort FirstPort =>
            ushort.TryParse(LocalSession.Argument("-hakoServerPort"), out var port) && port > 0 &&
            port <= ushort.MaxValue - RoomStatus.MaxRooms - RoomStatus.StatusOffset
                ? port : LocalSession.Port;

        internal static ushort GamePort(int room) => (ushort)(FirstPort + room - 1);

        internal static ushort StatusPort(int room) => (ushort)(GamePort(room) + RoomStatus.StatusOffset);
    }
}
