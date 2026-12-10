using Unity.Netcode.Transports.UTP;
using Unity.Networking.Transport;

namespace HakoOnna.Multiplayer
{
    // Every packet at most 1200 bytes (Unity Transport's own limit is 1400, 1428 on the wire). Playtest 2026-12-04:
    // on campus networks some players got into a room and could take no seat, and changing networks helped. A network
    // with a smaller packet limit on the way (a tunnel, a firewall that drops cut-up UDP) loses every full-size packet,
    // and the reliable channel then waits for the lost one for ever while the small ones (knocking, heartbeats) still
    // get through. 1200 bytes passes on every path (QUIC sends the same); the cost is a few more packets for the
    // large messages. Old and new builds can still read each other (the receive buffer is the full size), but a
    // release is one version on both ends anyway.
    internal sealed class SmallPackets : INetworkStreamDriverConstructor
    {
        internal const int MessageSize = 1200;

        // Before the first StartServer / StartClient (LocalSession).
        internal static void Use()
        {
            if (UnityTransport.s_DriverConstructor == null) UnityTransport.s_DriverConstructor = new SmallPackets();
        }

        // UnityTransport.CreateDriver with UDP and the smaller packets; everything else as the transport has it.
        public void CreateDriver(UnityTransport transport, out NetworkDriver driver,
            out NetworkPipeline unreliableFragmentedPipeline, out NetworkPipeline unreliableSequencedFragmentedPipeline,
            out NetworkPipeline reliableSequencedPipeline)
        {
            var settings = transport.GetDefaultNetworkSettings();
            var config = settings.GetNetworkConfigParameters();
            config.maxMessageSize = MessageSize;
            settings.AddRawParameterStruct(ref config);
            driver = NetworkDriver.Create(new UDPNetworkInterface(), settings);
            transport.GetDefaultPipelineConfigurations(out var unreliable, out var unreliableSequenced, out var reliable);
            unreliableFragmentedPipeline = driver.CreatePipeline(unreliable);
            unreliableSequencedFragmentedPipeline = driver.CreatePipeline(unreliableSequenced);
            reliableSequencedPipeline = driver.CreatePipeline(reliable);
        }
    }
}
