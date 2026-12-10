using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HakoOnna.Art;
using HakoOnna.Localization;
using HakoOnna.Rules;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HakoOnna.Multiplayer
{
    // Starts the house and the network. Games from the menu go through a room first (LocalSession.Room.cs); the quick
    // test launches (-hakoMode host|client|server|hider|occupied) start at once and keep the panel at the top left.
    [RequireComponent(typeof(NetworkManager), typeof(UnityTransport))]
    public sealed partial class LocalSession : MonoBehaviour
    {
        public const string HouseScene = "Assets/_Art/Scenes/House_Blockout.unity";
        public const ushort Port = 7777;

        [SerializeField, Tooltip("Use gray ambient lighting for movement tests when starting the scene.")]
        private bool debugAmbientFill;

        private readonly Dictionary<ulong, int> spawnSlots = new Dictionary<ulong, int>();
        // Server only: the clients of taken explorers, and the living explorer each is watching (null until it says).
        private readonly Dictionary<ulong, NetworkPlayer> spectators = new Dictionary<ulong, NetworkPlayer>();
        private NetworkManager manager;
        private Transform[] spawnPoints;
        private Camera previewCamera;
        private ulong? hiderClient;
        private bool playHider;
        internal int TestBox { get; private set; } = -1;
        internal bool CanReplayGrab { get; set; }
        internal GameConfig Config => manager.NetworkConfig.PlayerPrefab.GetComponent<NetworkPlayer>().Config;
        private bool ready;
        private Func<string> status = Line("session.loading");

        public bool Ready => ready;
        internal ContainerVisual[] Containers { get; private set; }
        internal GameObject GroundPrefab { get; private set; }
        internal HouseFoley Foley { get; private set; }
        internal HouseSafe Safe { get; private set; }
        internal HouseMapProxy Map { get; private set; }
        internal HouseGraph Routes { get; private set; }
        internal DoorVisual[] Doors { get; private set; }
        internal MatchRules Rules { get; private set; }

        private IEnumerator Start()
        {
            Application.runInBackground = true;
            Application.targetFrameRate = 60;
            // The window, frame rate, volume and brightness the player saved (first time: a full-screen window at the
            // display's size, 60 fps). Servers without a screen keep 60 fps.
            GameSettings.ApplyAll();
            manager = GetComponent<NetworkManager>();
            GroundPrefab = Resources.Load<GameObject>("GroundItem");
            manager.ConnectionApprovalCallback = ApproveConnection;
            manager.OnClientConnectedCallback += OnConnected;
            manager.OnClientDisconnectCallback += OnDisconnected;
            manager.OnTransportFailure += OnTransportFailure;
            manager.OnServerStopped += OnServerStopped;
            manager.OnClientStopped += OnClientStopped;
            GetComponent<UnityTransport>().SetConnectionData("127.0.0.1", Port, "127.0.0.1");
            SmallPackets.Use();
            quickLaunch = Argument("-hakoMode") != "";
            if (!Application.isBatchMode) GameMenu.Create(this, quickLaunch);

            yield return SceneManager.LoadSceneAsync(HouseScene, LoadSceneMode.Additive);
            var house = SceneManager.GetSceneByPath(HouseScene);
            SceneManager.SetActiveScene(house);
            var houseRoot = GameObject.Find("House_Blockout");
            Safe = houseRoot.transform.Find("Gameplay/Safe_Kinko").gameObject.AddComponent<HouseSafe>();
            Safe.Bind(GroundPrefab.transform.Find("Parcel"));
            BindLoot(houseRoot.transform);
            Routes = houseRoot.GetComponentInChildren<HouseGraph>();
            Map = houseRoot.GetComponentInChildren<HouseMapProxy>(true);
            Containers = Routes.containers;
            Doors = GameObject.Find("House_Blockout").GetComponentsInChildren<DoorVisual>();
            foreach (var door in Doors) DoorFoley.Bind(door);
            Foley = new HouseFoley(GameObject.Find("House_Blockout").transform);
            foreach (var container in Containers)
            {
                ConfigureDrawer(container);
                HouseFoley.Bind(container);
            }
            ZashikiArt.DressAlcove(GameObject.Find("House_Blockout/Props/Zashiki_Tokonoma").transform);
            if (debugAmbientFill)
            {
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = Color.gray;
            }
            var ambient = new UnityEngine.Rendering.SphericalHarmonicsL2();
            ambient.AddAmbientLight(RenderSettings.ambientLight);
            RenderSettings.ambientProbe = ambient;
            var spawns = GameObject.Find("House_Blockout/Gameplay/ExplorerSpawnPoints").transform;
            spawnPoints = new Transform[spawns.childCount];
            for (var index = 0; index < spawnPoints.Length; index++)
                spawnPoints[index] = spawns.GetChild(index);

            previewCamera = GameObject.Find("House_Blockout/Lighting/BlockoutPreviewCamera_DeleteLater").GetComponent<Camera>();
            previewCamera.gameObject.SetActive(false);
            ready = true;
            status = Line("session.ready", Port);
            playHider = Argument("-hakoRole") == "hider";
            var mode = Argument("-hakoMode");
            if (mode == "dedicated")
                StartDedicated();
            else if (!string.IsNullOrEmpty(mode))
                StartSession(mode);
            if (GameMenu.Current) GameMenu.Current.HouseReady();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            EndingShots.TryBegin(this);
            RemainsShots.TryBegin(this);
            HuntShots.TryBegin(this);
            HandsShots.TryBegin(this);
            ItemShots.TryBegin(this);
            MinimapShots.TryBegin(this);   // -hakoMapShot (rework 7.10)
            HealthShots.TryBegin(this);    // -hakoHealthShot (health, her claw, healing; 2026-12-09)
#endif
        }

        internal static void ConfigureDrawer(ContainerVisual visual)
        {
            var top = visual.transform.Find("Drawer_0");
            var bottom = visual.transform.Find("Drawer_2");
            if (!top || !bottom || !top.Find("ItemAnchor")) return;

            var closed = top.localPosition;
            visual.SetOpenImmediate(true);
            var travel = top.localPosition - closed;
            visual.SetOpenImmediate(false);
            for (int i = top.childCount - 1; i >= 0; i--)
            {
                var child = top.GetChild(i);
                if (child.name == "ItemAnchor" || child.name.StartsWith("Tray"))
                    child.SetParent(bottom, false);
            }
            visual.ConfigureParts(new[] { new ContainerVisual.MovingPart { part = bottom, openOffset = travel } });
            if (visual.transform.parent.name == "Zashiki_Tansu_02")
                ZashikiArt.DressChest(visual.transform, bottom);
            // The guest futon occupies the right side of this extended tray in the current house.
            if (visual.transform.parent.name == "Oku_Tansu_03")
            {
                var anchor = bottom.Find("ItemAnchor");
                anchor.localPosition += Vector3.left * (bottom.Find("TrayBottom").localScale.x * .30f);
            }
        }

        public void StartSession(string mode)
        {
            if (!ready || manager.IsListening || manager.ShutdownInProgress)
                return;

            CanReplayGrab = false;
            spectators.Clear();
            string occupiedBox = Argument("-hakoTestBox");
            if (occupiedBox.Length == 0) occupiedBox = "Zashiki_Tansu_02";
            TestBox = mode == "occupied" ? Array.FindIndex(Containers, c => c.transform.parent.name == occupiedBox) : -1;
            if (TestBox >= 0) { mode = "host"; playHider = false; }
            spawnSlots.Clear();
            hiderClient = null;
            bool asHider = playHider || mode == "hider";
            if (mode == "hider") mode = "host";
            Safe.ResetMatch(mode == "host" || mode == "server");
            ResetLoot();
            ResetEnding();
            manager.NetworkConfig.ConnectionData = new byte[] { (byte)(asHider ? 1 : 0) };
            status = Line(mode == "client" ? "session.starting.client" : mode == "server" ? "session.starting.server" : "session.starting.host");
            foreach (var door in Doors) door.SetOpenImmediate(false);
            if (mode == "host" || mode == "server")
            {
                // The quick launches keep every container empty and open (the smoke checks count on it) unless
                // -hakoLoot asks for a match's locks, things and keys.
                SetUpMatch(3, TestBox < 0 && Argument("-hakoLoot") != "");
                if (TestBox >= 0) Rules.PlaceHakoOnna(-1, TestBox);
            }
            bool started;
            switch (mode)
            {
                case "host": started = manager.StartHost(); break;
                case "server": started = manager.StartServer(); break;
                case "client": started = manager.StartClient(); break;
                default: throw new ArgumentException("Use host, server or client.", nameof(mode));
            }
            if (started)
            {
                ListenToLoot();
                if (manager.IsServer) SpawnKeys();
            }
            if (!started)
                status = Line(mode == "client" ? "session.failed.client" : mode == "server" ? "session.failed.server" : "session.failed.host");
            else if (mode == "server")
                status = Line("session.serverRunning");
        }

        // Server only. Which of the five explorer models a player shows (ExplorerVisual.Names): the seat they took in
        // the room, which is also their spawn point; in the quick launches, the join order. Never repeats.
        internal int CharacterFor(ulong clientId) => spawnSlots.TryGetValue(clientId, out int slot) ? slot : 0;

        // Server: a taken explorer's pawn is being removed; its client watches the living from now on (SpectatorView).
        // (By the player's number in the match, LocalSession.Rejoin.cs; not for one whose connection is lost.)
        internal void AddSpectator(ulong client)
        {
            if (!roomMode || Online(client, out _)) spectators[client] = null;
        }

        // Server: whom a spectator watches. Only clients made spectators here, and only a living explorer.
        internal void Watch(ulong client, NetworkPlayer target)
        {
            client = MatchOf(client);
            if (spectators.ContainsKey(client) && target && target.IsSpawned && target.MatchId != client)
                spectators[client] = target;
        }

        // Server: the spectators watching this explorer, who get what it hears (NetworkPlayer.HearRoll).
        internal List<ulong> SpectatorsOf(NetworkPlayer target)
        {
            var watching = new List<ulong>();
            foreach (var pair in spectators)
                if (pair.Value && pair.Value == target) watching.Add(ids.ClientOf(pair.Key));
            return watching;
        }

        // Server: the spectators whose explorer stands within `range` of a point, who see what happens there the
        // way that explorer does (the grab, NetworkPlayer.ShowOccupiedOpening).
        internal List<ulong> SpectatorsNear(Vector3 point, float range)
        {
            var watching = new List<ulong>();
            foreach (var pair in spectators)
                if (pair.Value && pair.Value.IsSpawned && Vector3.Distance(pair.Value.transform.position, point) < range)
                    watching.Add(ids.ClientOf(pair.Key));
            return watching;
        }

        internal IEnumerator PlayOccupied(int id, NetworkPlayer victim)
        {
            CanReplayGrab = false;
            bool hiderInside = FindObjectsByType<NetworkHider>(FindObjectsSortMode.None).Any(h => h.IsOwner && h.Current == id);
            // TakePeek: the container may stand open already, held while the explorer had a key to press (the user, 2026-12-04).
            yield return OccupiedOpening.Play(Containers[id], victim, hiderInside, victim.TakePeek(Containers[id]));
            CanReplayGrab = id == TestBox;
        }

        public void Disconnect()
        {
            manager.Shutdown();
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            status = Line("session.disconnected");
        }

        // The reasons are table keys: each client shows them in its own language (OnDisconnected).
        private void ApproveConnection(NetworkManager.ConnectionApprovalRequest request,
            NetworkManager.ConnectionApprovalResponse response)
        {
            if (roomMode)
            {
                ApproveForRoom(request, response);
                return;
            }
            if (TestBox >= 0 && request.ClientNetworkId != NetworkManager.ServerClientId)
            {
                response.Approved = false;
                response.Reason = "session.reject.solo";
                return;
            }
            if (request.Payload is { Length: 1 } && request.Payload[0] == 1)
            {
                response.Approved = !hiderClient.HasValue;
                response.CreatePlayerObject = false;
                response.Reason = response.Approved ? "" : "session.reject.hiderTaken";
                if (response.Approved) hiderClient = request.ClientNetworkId;
                return;
            }
            var slot = 0;
            while (slot < spawnPoints.Length && spawnSlots.ContainsValue(slot))
                slot++;

            response.Approved = slot < spawnPoints.Length;
            response.CreatePlayerObject = response.Approved;
            response.Reason = response.Approved ? "" : "session.reject.full";
            if (!response.Approved)
                return;

            spawnSlots.Add(request.ClientNetworkId, slot);
            response.Position = spawnPoints[slot].position + Vector3.up * 0.05f;
            response.Rotation = spawnPoints[slot].rotation;
            if (TestBox >= 0)
            {
                var marker = Containers[TestBox].transform.parent.Find("InteractPoint");
                response.Position = marker.position + marker.forward * .22f + Vector3.up * .05f;
                response.Rotation = Quaternion.LookRotation(-marker.forward);
            }
        }

        private void OnConnected(ulong clientId)
        {
            if (roomMode)
                RoomConnected(clientId);
            else if (manager.IsServer && hiderClient == clientId && !manager.ConnectedClients[clientId].PlayerObject)
                SpawnHider(clientId);
            if (manager.IsServer) SendLoot(clientId);
            status = Line(manager.IsHost ? "session.hostConnected" : manager.IsServer ? "session.serverRunning" : "session.connected");
        }

        // Her pawn, seen only by its own client (where she hides stays secret).
        private void SpawnHider(ulong clientId)
        {
            var pawn = Instantiate(Resources.Load<GameObject>("HakoOnnaPlayer")).GetComponent<NetworkObject>();
            pawn.CheckObjectVisibility = observer => observer == clientId;
            // A player object is otherwise shown to every player who already has a pawn, whatever the check says
            // (NetworkSpawnManager.AddPlayerObject). Without observers it is sent to nobody, its owner included, so
            // the owner is shown it by hand.
            pawn.SpawnWithObservers = false;
            pawn.SpawnAsPlayerObject(clientId);
            if (!pawn.IsNetworkVisibleTo(clientId)) pawn.NetworkShow(clientId);
        }

        private void OnDisconnected(ulong clientId)
        {
            // A seat held for a lost connection keeps its place, its pawn and its number (LocalSession.Rejoin.cs).
            if (!TryHoldSeat(clientId))
            {
                ulong id = MatchOf(clientId);
                ReleaseSeat(clientId);
                spawnSlots.Remove(id);
                spectators.Remove(id);
                if (roomMode) RoomDisconnected(id);
            }
            if (clientId == manager.LocalClientId)
            {
                var reason = manager.DisconnectReason;
                status = string.IsNullOrEmpty(reason) ? Line("session.disconnected")
                    : () => GameText.TryGet(reason, out var text) ? text : reason;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
        }

        private void OnTransportFailure()
        {
            status = Line("session.transportFailed", Port);
        }

        private void OnServerStopped(bool wasHost)
        {
            spawnSlots.Clear();
            spectators.Clear();
            status = Line("session.serverStopped");
            if (roomMode) RoomStopped();
        }

        private void OnClientStopped(bool wasHost)
        {
            if (roomMode && !wasHost) RoomStopped();
        }

        // A status line, read from the table every frame so that it follows a change of language.
        private static Func<string> Line(string key, params object[] args) =>
            () => args.Length == 0 ? GameText.Get(key) : GameText.Get(key, args);

        // The developers' panel. The quick launches show it; in the editor and development builds F1 on the main menu
        // shows it instead of the menu. Games from the menu never show it, and no menu page has it on top.
        // (The language option is on the settings page now.)
        private void OnGUI()
        {
            if (Application.isBatchMode || roomMode || !(quickLaunch || debugPanel) || GameMenu.Open)
                return;
            var pawn = manager != null ? manager.LocalClient?.PlayerObject : null;
            if (pawn && pawn.TryGetComponent<NetworkPlayer>(out var localPlayer) && localPlayer.Mapping) return;

            UiText.Begin();
            // The box is as tall as what it holds: English lines wrap more often.
            GUILayout.BeginArea(new Rect(16, 16, 380, Screen.height - 32));
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label(status());
            if (manager != null && manager.IsListening)
            {
                GUILayout.Label(GameText.Get("session.explorersVisible", FindObjectsByType<NetworkPlayer>(FindObjectsSortMode.None).Length));
                if (manager.LocalClient?.PlayerObject && manager.LocalClient.PlayerObject.GetComponent<NetworkHider>())
                    GUILayout.Label(GameText.Get("session.hiderHelp"));
                else if (SpectatorView.Current)
                {
                    GUILayout.Label(GameText.Get("session.spectatorHelp", VoiceChat.KeyName(Config.spectatorViewKey)));
                    if (Cursor.lockState == CursorLockMode.None && GUILayout.Button(GameText.Get("session.captureMouse")))
                    {
                        Cursor.lockState = CursorLockMode.Locked;
                        Cursor.visible = false;
                    }
                }
                else
                {
                    GUILayout.Label(GameText.Get("session.explorerHelp", Config.explorerMapKey));
                    GUILayout.Label(GameText.Get("session.itemHelp"));
                    if (Cursor.lockState == CursorLockMode.None && GUILayout.Button(GameText.Get("session.captureMouse")))
                    {
                        Cursor.lockState = CursorLockMode.Locked;
                        Cursor.visible = false;
                    }
                }
                if (TestBox >= 0)
                {
                    GUILayout.Label(GameText.Get("session.occupiedTest"));
                    if (CanReplayGrab && GUILayout.Button(GameText.Get("session.replayOccupied")))
                        StartCoroutine(PlayOccupied(TestBox, manager.LocalClient.PlayerObject.GetComponent<NetworkPlayer>()));
                }
                if (GUILayout.Button(GameText.Get("session.disconnect")))
                    Disconnect();
            }
            else
            {
                GUI.enabled = ready && manager != null && !manager.ShutdownInProgress;
                if (GUILayout.Button(GameText.Get("session.playHider")))
                    StartSession("hider");
                playHider = GUILayout.Toggle(playHider, GameText.Get("session.chooseHider"));
                if (GUILayout.Button(GameText.Get("session.testOccupied")))
                    StartSession("occupied");
                if (GUILayout.Button(GameText.Get("session.host")))
                    StartSession("host");
                if (GUILayout.Button(GameText.Get("session.join")))
                    StartSession("client");
                if (GUILayout.Button(GameText.Get("session.server")))
                    StartSession("server");
                GUI.enabled = true;
            }
            if (Cursor.lockState != CursorLockMode.Locked && GUILayout.Button(GameText.Get("session.quit")))
            {
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            }
            GUILayout.EndVertical();
            GUILayout.EndArea();
        }

        private void OnDestroy()
        {
            ReleaseNav();   // the explorers' routes (LocalSession.Map.cs)
            CloseRoomBeacon();   // a dedicated room's status port (LocalSession.Room.cs)
            if (manager == null)
                return;
            manager.ConnectionApprovalCallback = null;
            manager.OnClientConnectedCallback -= OnConnected;
            manager.OnClientDisconnectCallback -= OnDisconnected;
            manager.OnTransportFailure -= OnTransportFailure;
            manager.OnServerStopped -= OnServerStopped;
            manager.OnClientStopped -= OnClientStopped;
        }

        public static string Argument(string name)
        {
            var args = Environment.GetCommandLineArgs();
            var index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : "";
        }
    }
}
