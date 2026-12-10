using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;
using HakoOnna.Localization;
using HakoOnna.Rules;
using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HakoOnna.Multiplayer
{
    // The room before a match, for games started from the menu (Docs/HakoOnna_UI_Proposal.md 3.3, 8.5 and 10.9): open
    // or join one of the rooms on the game's own server (RoomServer), run one there (-hakoMode dedicated, -hakoPort to
    // change 7777), or, in development builds, host one on this PC or join one by address (an IP or a domain name).
    // The rules are LobbyRules; the server sends every client a copy after each change.
    // Nobody has a pawn until the owner starts; then each explorer appears at the spawn point of their seat and she in a
    // container. Leaving, being refused or losing the server loads the scenes again, so every room starts with a house
    // nobody has touched.
    public sealed partial class LocalSession
    {
        // Named messages (not table keys).
        private const string RoomStateMessage = "Hako/RoomState";
        private const string RoomAskMessage = "Hako/RoomAsk";
        // A client stops knocking after this many tries a second apart; the transport's own default is a minute.
        private const int ConnectAttempts = 10;

        // A table key for the menu to show once it is back after the reload.
        private static string pendingNotice;

        private bool roomMode, dedicated, quickLaunch, debugPanel, leaving, connected;
        private string lastReason = "";
        private LobbyRules lobby;
        // A dedicated room's answers to the room list (UI proposal 10.9).
        private RoomBeacon beacon;
        // A dedicated server with nobody in its room runs at this frame rate (it only waits), and at 60 once someone is in.
        private const int IdleServerFrameRate = 10;

        // On the server the room itself; on a client the server's last copy (null until the first arrives).
        internal LobbyRules Room => lobby;
        internal bool InRoom => roomMode;
        internal bool Connected => connected;
        internal bool IsRoomHost => roomMode && manager.IsHost;
        // This player's number in the room and its match (a connection that came back keeps the number it had,
        // LocalSession.Rejoin.cs).
        internal ulong LocalId => matchSelf ?? manager.LocalClientId;
        internal string RoomAddress { get; private set; } = "";
        internal ushort RoomPort { get; private set; } = Port;
        // The room's number on the game's own server (RoomServer) when joined from the room list or 开始游戏; 0 otherwise.
        internal int ServerRoom { get; private set; }
        internal event Action RoomChanged;
        // The session is ending and the scenes are about to load again.
        internal bool Leaving => leaving;
        // A quick session (the -hakoMode launches, or the developers' panel) is running.
        internal bool QuickRunning => !roomMode && manager != null && manager.IsListening;
        // The developers' panel at the top left, which the main menu shows on F1 in development builds.
        internal bool DebugPanel
        {
            get => debugPanel;
            set => debugPanel = value;
        }

        internal static string TakeNotice()
        {
            var notice = pendingNotice;
            pendingNotice = null;
            return notice;
        }

        // The menu's 开始游戏: a room on this PC. Friends join it at one of LocalAddresses() and the port.
        internal bool HostRoom(string playerName, ushort port)
        {
            if (!ready || roomMode || manager.IsListening || manager.ShutdownInProgress)
                return false;
            OpenRoom(port);
            RoomAddress = "127.0.0.1";
            manager.NetworkConfig.ConnectionData = LobbyRules.JoinPayload(Application.version, playerName);
            if (!manager.StartHost())
            {
                ReturnToMenu("dialog.cannotHost");
                return false;
            }
            ListenToRoom();
            return true;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // The explorer the solo test plays: the first seat (ExplorerVisual.Names order).
        private const int SoloSeat = 0;

        // The menu's 单人测试, editor and development builds only (the user, 2026-12-01): straight into the house alone and
        // without Ikuko, for testing by oneself. A room only this PC can reach, the first explorer's seat taken and the
        // match started at once under the development rules (NewRoom). Release builds have no such entry and keep the
        // line-up the room asks for.
        internal bool StartSolo(string playerName, ushort port)
        {
            if (!ready || roomMode || manager.IsListening || manager.ShutdownInProgress)
                return false;
            // The shot tools (-hako…Shot) with -hakoPort: beside a copy of the game someone is playing on 7777.
            if (ushort.TryParse(Argument("-hakoPort"), out var other) && other > 0) port = other;
            OpenRoom(port);
            GetComponent<UnityTransport>().SetConnectionData("127.0.0.1", port, "127.0.0.1");
            RoomAddress = "127.0.0.1";
            manager.NetworkConfig.ConnectionData = LobbyRules.JoinPayload(Application.version, playerName);
            if (!manager.StartHost())
            {
                ReturnToMenu("dialog.cannotHost");
                return false;
            }
            ListenToRoom();
            // Straight in: no gate intro (LocalSession.Intro.cs).
            solo = true;
            // The host's own approval runs inside StartHost, so it is in the room already.
            Ask(LobbyRules.Ask.Seat, SoloSeat);
            Ask(LobbyRules.Ask.Start);
            return true;
        }
#endif

        // The menu's 加入房间. A name is looked up first; then the client knocks for about ten seconds.
        // `rejoin`: back into a match that is running, for the seat held there (LocalSession.Rejoin.cs).
        internal void JoinRoom(string address, ushort port, string playerName, bool rejoin = false)
        {
            if (!ready || roomMode || manager.IsListening || manager.ShutdownInProgress)
                return;
            joinedName = playerName;
            joinedToRejoin = rejoin;
            roomMode = true;
            connected = false;
            lobby = null;
            RoomAddress = address;
            RoomPort = port;
            StartCoroutine(Join(address, port, playerName));
        }

        // The room list and 开始游戏: room `room` on the game's own server (RoomServer, UI proposal 10.9).
        internal void JoinServerRoom(int room, string playerName)
        {
            if (!ready || roomMode || manager.IsListening || manager.ShutdownInProgress)
                return;
            ServerRoom = room;
            JoinRoom(RoomServer.Address, RoomServer.GamePort(room), playerName);
        }

        private IEnumerator Join(string address, ushort port, string playerName)
        {
            string ip = null;
            if (IPAddress.TryParse(address, out var literal))
                ip = literal.ToString();
            else if (address.Length > 0)
            {
                Task<IPAddress[]> lookup = null;
                try { lookup = Dns.GetHostAddressesAsync(address); }
                catch (ArgumentException) { }
                catch (SocketException) { }
                while (lookup != null && !lookup.IsCompleted) yield return null;
                if (lookup != null && lookup.Status == TaskStatus.RanToCompletion && lookup.Result.Length > 0)
                    ip = (lookup.Result.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? lookup.Result[0]).ToString();
            }
            if (leaving)
                yield break;
            if (ip == null)
            {
                ReturnToMenu("dialog.noAddress");
                yield break;
            }
            var transport = GetComponent<UnityTransport>();
            transport.SetConnectionData(ip, port);
            // Longer when coming back after a match, while the room's server loads the house again (LocalSession.Again.cs).
            transport.MaxConnectAttempts = knocks;
            ClearMatch(false);
            manager.NetworkConfig.ConnectionData = LobbyRules.JoinPayload(Application.version, playerName, InstallId, joinedToRejoin);
            if (!manager.StartClient())
            {
                ReturnToMenu("dialog.cannotConnect");
                yield break;
            }
            ListenToRoom();
            BeginNetLog();
        }

        // -hakoMode dedicated: a room with no player on this machine; the first to join owns it. When a match has
        // emptied, the server loads again and opens a fresh room. The room list asks it how it is on its port +
        // RoomStatus.StatusOffset (RoomBeacon, UI proposal 10.9).
        private void StartDedicated()
        {
            var port = ushort.TryParse(Argument("-hakoPort"), out var chosen) && chosen > 0 ? chosen : Port;
            dedicated = true;
            OpenRoom(port);
            if (!manager.StartServer())
            {
                Debug.LogError("[Hako] The dedicated server could not open port " + port + ".");
                Application.Quit(1);
                return;
            }
            ListenToRoom();
            BeginNetLog();
            if (port <= ushort.MaxValue - RoomStatus.StatusOffset)
                beacon = RoomBeacon.Open(ListenAddress, (ushort)(port + RoomStatus.StatusOffset), Application.version);
            PublishRoom();
            Debug.Log("[Hako] Dedicated server " + Application.version + ": the room is open on port " + port +
                      (beacon != null ? ", its status on " + (port + RoomStatus.StatusOffset) : "") + ".");
        }

        // Where rooms listen: every network card (friends on the same network, or from outside with the port forwarded
        // to this PC), or only -hakoListen's address (127.0.0.1 for a test that stays on this PC).
        private static string ListenAddress
        {
            get
            {
                var only = Argument("-hakoListen").Trim();
                return IPAddress.TryParse(only, out _) ? only : "0.0.0.0";
            }
        }

        private void OpenRoom(ushort port)
        {
            roomMode = true;
            connected = false;
            RoomPort = port;
            lobby = NewRoom();
            ClearMatch(true);
            GetComponent<UnityTransport>().SetConnectionData("127.0.0.1", port, ListenAddress);
        }

        // Dedicated rooms: what the room list sees, and the frame rate (low while nobody is in).
        private void PublishRoom()
        {
            if (!dedicated || lobby == null)
                return;
            var owner = lobby.Owner.HasValue ? lobby.Find(lobby.Owner.Value) : null;
            beacon?.Publish(lobby.Members.Count, lobby.Started, owner?.Name);
            Application.targetFrameRate = lobby.Members.Count > 0 ? 60 : IdleServerFrameRate;
        }

        // OnDestroy: the status port closes with the room.
        private void CloseRoomBeacon()
        {
            beacon?.Dispose();
            beacon = null;
        }

        private void ClearMatch(bool server)
        {
            TestBox = -1;
            CanReplayGrab = false;
            spawnSlots.Clear();
            spectators.Clear();
            hiderClient = null;
            Safe.ResetMatch(server);
            foreach (var door in Doors) door.SetOpenImmediate(false);
            ResetLoot();
            ResetEnding();
            ClearIntro();
            ResetRejoin();
        }

        // Development builds and the editor start with whoever sits (UI proposal 8.5), so one person can test.
        private static LobbyRules NewRoom()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            return new LobbyRules(0, false);
#else
            return new LobbyRules(LobbyRules.DefaultMinExplorers, true);
#endif
        }

        private void ListenToRoom()
        {
            var messages = manager.CustomMessagingManager;
            messages.RegisterNamedMessageHandler(RoomStateMessage, ReceiveRoom);
            messages.RegisterNamedMessageHandler(RoomAskMessage, ReceiveAsk);
            ListenToIntro();
            ListenToLoot();
            ListenToRejoin();
            ListenToAgain();   // back to the room after the match (LocalSession.Again.cs)
            ListenToLastWords();   // the dead's last words (LocalSession.LastWords.cs)
        }

        // Server. Refusals are table keys: each client shows them in its own language.
        private void ApproveForRoom(NetworkManager.ConnectionApprovalRequest request,
            NetworkManager.ConnectionApprovalResponse response)
        {
            response.CreatePlayerObject = false;
            response.Approved = false;
            if (lobby == null || !LobbyRules.TryReadJoin(request.Payload, out var version, out var name, out var install, out bool rejoin) ||
                version != Application.version)
                response.Reason = "dialog.version";
            else if (rejoin || lobby.CanJoin() == LobbyRules.JoinCheck.Started)
                // Only the install whose seat is held comes into a match that runs (LocalSession.Rejoin.cs).
                ApproveRejoin(request.ClientNetworkId, install, rejoin, response);
            else if (!lobby.Join(request.ClientNetworkId, name, install))
                response.Reason = "dialog.full";
            else
            {
                response.Approved = true;
                OwnerBack(request.ClientNetworkId);   // back to the room after the match (LocalSession.Again.cs)
            }
        }

        private void RoomConnected(ulong clientId)
        {
            if (clientId == manager.LocalClientId) connected = true;
            if (manager.IsServer) WelcomeBack(clientId);   // a seat that was held (LocalSession.Rejoin.cs)
            if (manager.IsServer) SendRoom();
            else RoomChanged?.Invoke();
        }

        private void RoomDisconnected(ulong clientId)
        {
            if (!manager.IsServer)
            {
                lastReason = manager.DisconnectReason ?? "";
                return;
            }
            if (lobby == null || leaving || !lobby.Leave(clientId))
                return;
            IntroLeft(clientId);
            SendRoom();
            if (dedicated && lobby.Started && lobby.Members.Count == 0)
                ReturnToMenu(null);
            else CheckAgain();   // the others may all have asked to go back already (LocalSession.Again.cs)
        }

        // The network stopped without this player leaving: the host closed the room, the server went away, the
        // connection failed or was refused. Back to the menu, which says why.
        private void RoomStopped()
        {
            // The old match's server has gone to open the room again: this screen keeps its results (LocalSession.Again.cs).
            if (leaving || roomOpenAgain)
                return;
            var reason = string.IsNullOrEmpty(lastReason) ? manager.DisconnectReason : lastReason;
            NoteStopped(reason);   // LocalSession.Rejoin.cs: refused, or the room closed, and no seat waits there
            // A room from the list that can't be reached has most likely just closed (the address was never typed).
            var notice = !string.IsNullOrEmpty(reason) && GameText.Has(reason) ? reason
                : connected ? "dialog.lost" : ServerRoom > 0 ? "dialog.roomGone" : "dialog.cannotConnect";
            ReturnToMenu(dedicated ? null : notice);
        }

        // Server: everyone gets the room as it is now, the host's own menu included (and the room list, PublishRoom).
        private void SendRoom()
        {
            // Quitting: the network drops its clients one by one while its messaging is already gone.
            if (lobby == null || !manager.IsServer || !manager.IsListening
                || manager.ShutdownInProgress || manager.CustomMessagingManager == null)
                return;
            PublishRoom();
            var bytes = lobby.Write();
            using (var writer = new FastBufferWriter(bytes.Length + 16, Allocator.Temp))
            {
                writer.WriteValueSafe(bytes);
                foreach (var client in manager.ConnectedClientsIds)
                    if (client != manager.LocalClientId)
                        manager.CustomMessagingManager.SendNamedMessage(RoomStateMessage, client, writer);
            }
            RoomMoved();   // LocalSession.Again.cs
            RoomChanged?.Invoke();
        }

        private void ReceiveRoom(ulong sender, FastBufferReader reader)
        {
            if (manager.IsServer)
                return;
            try
            {
                reader.ReadValueSafe(out byte[] bytes);
                var copy = LobbyRules.Read(bytes);
                if (copy == null)
                    return;
                lobby = copy;
                roomArrivedAt = Time.realtimeSinceStartup;   // LocalSession.NetLog.cs
            }
            catch (OverflowException) { return; }
            RoomMoved();   // LocalSession.Again.cs
            RoomChanged?.Invoke();
        }

        // The menu: take a seat, stand up, ready, start. The server decides and sends the room back either way.
        internal void Ask(LobbyRules.Ask ask, int argument = 0)
        {
            if (!roomMode || lobby == null || !manager.IsListening)
            {
                if (roomMode) LogAsk(manager.LocalClientId, ask, argument, false);   // LocalSession.NetLog.cs
                return;
            }
            if (manager.IsServer)
            {
                ApplyAsk(manager.LocalClientId, ask, argument);
                return;
            }
            using (var writer = new FastBufferWriter(16, Allocator.Temp))
            {
                writer.WriteValueSafe((byte)ask);
                writer.WriteValueSafe(argument);
                manager.CustomMessagingManager.SendNamedMessage(RoomAskMessage, NetworkManager.ServerClientId, writer);
            }
            LogAsk(manager.LocalClientId, ask, argument, true);
        }

        private void ReceiveAsk(ulong sender, FastBufferReader reader)
        {
            if (!manager.IsServer || lobby == null)
                return;
            byte ask;
            int argument;
            try
            {
                reader.ReadValueSafe(out ask);
                reader.ReadValueSafe(out argument);
            }
            catch (OverflowException) { return; }
            LogAsk(sender, (LobbyRules.Ask)ask, argument, true);
            ApplyAsk(sender, (LobbyRules.Ask)ask, argument);
        }

        private void ApplyAsk(ulong from, LobbyRules.Ask ask, int argument)
        {
            // Back to the room: only once the match is over, by the player's number in it (LocalSession.Again.cs).
            if (ask == LobbyRules.Ask.Back)
            {
                if (MatchOver && lobby.GoBack(MatchOf(from)))
                {
                    SendRoom();
                    CheckAgain();
                }
                return;
            }
            if (lobby.Apply(from, ask, argument) && ask == LobbyRules.Ask.Start)
                BeginMatch();
            // A refused request too: the asker's screen goes back to what the room really is.
            SendRoom();
        }

        // Server: the line-up is final. Fresh match rules, then the gate intro (LocalSession.Intro.cs); the pawns come
        // when it is over, or at once in the solo test.
        private void BeginMatch()
        {
            SetUpMatch(lobby.ExplorerCount, true);
            SpawnKeys();
            matchStartedAt = ServerNow;
            spawnSlots.Clear();
            hiderClient = null;
            if (!StartIntro()) SpawnMatchPawns();
        }

        // Server: each explorer at the spawn point of their seat (which is also their character), her pawn in a
        // container (NetworkHider picks it).
        private void SpawnMatchPawns()
        {
            foreach (var member in lobby.Members)
            {
                if (member.IsGhost)
                {
                    hiderClient = member.Id;
                    SpawnHiderForSeat(member);
                }
                else if (member.IsWatcher)
                    AddSpectator(member.Id);   // no pawn: they watch the explorers (LocalSession.Again.cs)
                else if (member.IsExplorer && member.Seat < spawnPoints.Length)
                {
                    spawnSlots[member.Id] = member.Seat;
                    var point = spawnPoints[member.Seat];
                    var pawn = Instantiate(manager.NetworkConfig.PlayerPrefab, point.position + Vector3.up * 0.05f, point.rotation);
                    // Kept when the connection goes, and for a seat that is held already (LocalSession.Rejoin.cs).
                    SpawnForSeat(pawn.GetComponent<NetworkObject>(), member);
                }
            }
        }

        // The menu's 离开房间. The host's room closes for everyone, and they are told why.
        internal void LeaveRoom()
        {
            comeBack = null;   // the results page's 离开房间 after the room opened again: not back into it (LocalSession.Again.cs)
            if (!roomMode)
            {
                Disconnect();
                return;
            }
            SayGoodbye();   // a client that leaves by the menu keeps no seat (LocalSession.Rejoin.cs)
            if (manager.IsServer && manager.IsListening)
                foreach (var client in manager.ConnectedClientsIds.ToArray())
                    if (client != manager.LocalClientId)
                        manager.DisconnectClient(client, "dialog.hostLeft");
            ReturnToMenu(null);
        }

        // Back to the main menu: the session ends and both scenes load again. `notice`, a table key, is shown then.
        internal void ReturnToMenu(string notice)
        {
            if (leaving)
                return;
            leaving = true;
            pendingNotice = notice;
            StartCoroutine(Reload());
        }

        private IEnumerator Reload()
        {
            // A moment for the parting words (DisconnectClient's reason) to leave.
            var until = Time.realtimeSinceStartup + .25f;
            while (Time.realtimeSinceStartup < until) yield return null;
            if (manager.IsListening && !manager.ShutdownInProgress) manager.Shutdown();
            while (manager.ShutdownInProgress) yield return null;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            // This object came along from the first load (the NetworkManager keeps itself); the new scene brings its own.
            // By path: build scene 0 is the studio logo (StudioLogo), which only the game's start plays.
            SceneManager.LoadScene(StudioLogo.SessionScene);
            Destroy(gameObject);
        }

        // This PC's IPv4 addresses on its networks, for the host to tell friends. From outside a home network friends
        // need the router's public address and the port forwarded, which the game cannot see.
        internal static List<string> LocalAddresses()
        {
            var found = new List<string>();
            try
            {
                foreach (var card in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (card.OperationalStatus != OperationalStatus.Up || card.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                        continue;
                    foreach (var address in card.GetIPProperties().UnicastAddresses)
                        if (address.Address.AddressFamily == AddressFamily.InterNetwork && !found.Contains(address.Address.ToString()))
                            found.Add(address.Address.ToString());
                }
            }
            catch (NetworkInformationException) { }
            catch (NotSupportedException) { }
            return found;
        }
    }
}
