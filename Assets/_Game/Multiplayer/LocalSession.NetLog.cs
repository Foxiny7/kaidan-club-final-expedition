using System.Collections;
using System.Linq;
using System.Net.NetworkInformation;
using HakoOnna.Rules;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Lines in Player.log (and the rooms' logs on the server) to tell a bad connection from a bug (playtest 2026-12-04:
    // in a room and no seat could be taken, on campus networks). A client: every 10 s whether the room has come and
    // how long ago, and the round trip; each seat / ready / start it asks for. The server: every 30 s each player's
    // round trip, and each request it gets.
    // Since 2026-12-05 (the user: “10M是否不够用 要升级到20M吗”): the server's line also says how much the whole
    // machine sent in those 30 s, in kbit/s (every room on it together, which is what the line's cap is about).
    public sealed partial class LocalSession
    {
        private const float ClientLogEvery = 10f, ServerLogEvery = 30f;
        private float roomArrivedAt = -1f;
        private Coroutine netLog;

        private void BeginNetLog()
        {
            if (netLog != null) StopCoroutine(netLog);
            roomArrivedAt = -1f;
            netLog = StartCoroutine(NetLog());
        }

        private IEnumerator NetLog()
        {
            var transport = GetComponent<UnityTransport>();
            float began = Time.realtimeSinceStartup;
            while (manager && (manager.IsListening || Time.realtimeSinceStartup - began < 15f))
            {
                yield return new WaitForSecondsRealtime(manager.IsServer ? ServerLogEvery : ClientLogEvery);
                if (!manager || !manager.IsListening) continue;
                if (manager.IsServer)
                {
                    var players = manager.ConnectedClientsIds.Where(id => id != manager.LocalClientId).ToList();
                    if (players.Count == 0) continue;
                    Debug.Log("[Hako] Net: " + string.Join(", ", players.Select(id =>
                        "player " + id + " " + transport.GetCurrentRtt(id) + " ms")) + MachineUpload());
                }
                else
                {
                    string room = roomArrivedAt < 0f ? "no room yet"
                        : "room " + (Time.realtimeSinceStartup - roomArrivedAt).ToString("0.0") + " s ago";
                    string trip = connected ? transport.GetCurrentRtt(NetworkManager.ServerClientId) + " ms" : "not connected";
                    Debug.Log("[Hako] Net " + (Time.realtimeSinceStartup - began).ToString("0") + " s: " + room +
                              ", round trip " + trip + ", in a match " + (lobby != null && lobby.Started));
                }
            }
            netLog = null;
        }

        private long machineSent = -1;
        private float machineSentAt;

        // "; machine upload N kbit/s" since the last call (nothing the first time, or where the system will not say).
        private string MachineUpload()
        {
            long sent = 0;
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                    if (nic.OperationalStatus == OperationalStatus.Up && nic.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                        sent += nic.GetIPStatistics().BytesSent;
            }
            catch (System.Exception)
            {
                return "";
            }
            float now = Time.realtimeSinceStartup;
            string line = machineSent >= 0 && sent >= machineSent && now > machineSentAt
                ? "; machine upload " + ((sent - machineSent) * 8f / 1000f / (now - machineSentAt)).ToString("0") + " kbit/s"
                : "";
            machineSent = sent;
            machineSentAt = now;
            return line;
        }

        private void LogAsk(ulong from, LobbyRules.Ask ask, int argument, bool sent)
        {
            if (manager.IsServer && from == manager.LocalClientId) return;
            Debug.Log(manager.IsServer ? "[Hako] Player " + from + " asks " + ask + " " + argument
                : sent ? "[Hako] Asked " + ask + " " + argument
                : "[Hako] Could not ask " + ask + " " + argument + ": " + (lobby == null ? "no room yet" : "not connected"));
        }
    }
}
