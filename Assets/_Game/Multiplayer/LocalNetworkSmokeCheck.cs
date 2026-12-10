#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using System.IO;
using HakoOnna.Art;
using System.Linq;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering.Universal;

namespace HakoOnna.Multiplayer
{
    // Development-build acceptance check. Activated explicitly with -hakoSmoke <report path>.
    [DefaultExecutionOrder(1000)]
    public sealed class LocalNetworkSmokeCheck : MonoBehaviour
    {
        [System.Serializable]
        private sealed class PlayerSnapshot
        {
            public ulong owner;
            public Vector3 position;
            public bool serverController;
        }

        [System.Serializable]
        private sealed class Report
        {
            public bool server;
            public bool client;
            public ulong localClient;
            public int peakPlayers;
            public float localDistance;
            public int activeCameras;
            public int hiderObjects, rolls, sector;
            public bool hiderOwner, transferChecks;
            public bool keptFull, swapped, contested;
            public int occupied, groundCount, held;
            public bool actor, sawOpen, sawClose, exchanged;
            public bool jumped, tired, recovered, doorClosed;
            public bool mapOpened, mapClosed, sawCrouch, sawStand, heardCrouchStep;
            public float lowestHeight, finalHeight;
            public bool firstTaken, spectating, pawnGone, spectatorSawGrab, sawVanish, sawDrag, watchSeen;
            public int spectatorRolls;
            public long watched = -1;
            public List<string> errors, shots;
            public List<PlayerSnapshot> players = new List<PlayerSnapshot>();
        }

        private readonly List<string> errors = new List<string>();
        private string reportPath;
        private int expectedPlayers;
        private float allConnectedAt = -1;
        private Vector3 localStart;
        private bool recordedStart;
        private bool reported;
        private bool hiderCheck, blockedTransfer, cooldownHeld, hiderPlaced;
        private int hiderStep, initialBox, expectedSector = -1;
        private float hiderWaitLogAt;
        private int[] nearby;
        private bool groundCheck, keptFull, swapped, contested;
        private int groundStep;
        private ulong raceId;
        private Vector3 raceDirection;
        private bool containerCheck, positioned, actor, sawOpen, sawClose, exchanged, mapLooked;
        private int searchStep;
        private bool sawFaceToFace, sawBlack, sawBlackEnd;
        private float blackStart;
        private (Transform part, Vector3 position, Quaternion rotation)[] closedParts;
        private bool jumped, tired, recovered, doorOpened, doorClosed, nearDoor, jumpSent;
        private bool mapCheck, mapOpened, mapClosed, mapCaptured;
        private Vector3 mapOpenedAt;
        private bool sawCrouch, sawStand, heardCrouchStep;
        private float lowestHeight = float.MaxValue, finalHeight;
        private Keyboard mapKeyboard;
        private Mouse mapMouse;
        private bool lookCheck, lookReady, lookLamp, lookWarm;
        private float lookZero = -1, lookYaw, lookSide = 1, lookClock = -1, lookOpen = -1, lookLitAt = -1;
        private float lookStepAt, filmSince = -1;
        private int lookStepFrame, filmSinceFrame;
        private Vector3 lookSpawn;
        private int lookStep, lookBox = -1;
        private float workShotFrom = -1;
        private bool spectateCheck, spectateReady, victimPlaced, survivorPlaced, victimSearching, survivorSearching;
        // -hakoDeadTyped (RunLocalNetwork.ps1 -Dead -Typed): A and B in windows, B's last words typed with the keyboard.
        private bool deadTyped;
        private bool firstTaken, spectatorSawGrab, sawVanish, sawDrag, watchSeen;
        private ulong victimId, survivorId;
        private long watched = -1;
        private int spectatePeak;
        private float vanishedAt = -1;
        private readonly List<string> shots = new List<string>();
        // Shots wait for LateUpdate: the arms, the lamp and the hands are placed in NetworkPlayer.LateUpdate.
        private readonly List<(Camera camera, string shot, System.Action check)> pendingShots =
            new List<(Camera, string, System.Action)>();
        // Client shots of the host's model: each in a window of seconds after the shared zero (the host moving the
        // client in front of it), taken once what it shows has held for `hold` seconds and a few frames, so a frame
        // hitch cannot catch a pose before it is applied. At the end of its window a shot is taken anyway and the
        // check says what is wrong.
        private static readonly (float from, float to, float hold, string shot)[] FilmShots =
        {
            (2f, 3.4f, .3f, "tp-stand"), (3.7f, 4.9f, .15f, "tp-walk"), (5.75f, 6.8f, .15f, "tp-strafe"),
            (7.4f, 8.7f, .4f, "tp-crouch"), (9f, 10.4f, .2f, "tp-crouchwalk"), (11.2f, 12.5f, .5f, "tp-lamp"),
            (13.1f, 14.1f, .4f, "tp-lampup")
        };
        // Then the host works for the client's camera (ActLook steps 3–13): kneeling at the Zashiki tansu while searching
        // it, a quick kneel for an item on the floor, reaching into the Butsuma tea cabinet. Each shot is taken once the
        // remote model shows it for `hold` seconds, or after `wait` seconds anyway (the check then says what is wrong).
        private static readonly (float wait, float hold, string shot)[] WorkShots =
        {
            (40f, .3f, "tp-search"), (25f, .1f, "tp-pickup"), (25f, .3f, "tp-cabinet")
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Initialize()
        {
            var shot = LocalSession.Argument("-hakoVisionShot");
            if (!string.IsNullOrEmpty(shot))
            {
                var review = new GameObject("Ghost vision capture").AddComponent<LocalNetworkSmokeCheck>();
                review.enabled = false;
                review.StartCoroutine(review.CaptureVision(shot));
                DontDestroyOnLoad(review);
                return;
            }
            var path = LocalSession.Argument("-hakoSmoke");
            if (string.IsNullOrEmpty(path))
                return;

            var check = new GameObject("LocalNetworkSmokeCheck").AddComponent<LocalNetworkSmokeCheck>();
            check.reportPath = path;
            check.mapCheck = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-hakoMapSmoke") >= 0;
            check.hiderCheck = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-hakoHiderSmoke") >= 0;
            check.groundCheck = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-hakoGroundSmoke") >= 0;
            check.containerCheck = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-hakoContainerSmoke") >= 0;
            check.lookCheck = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-hakoLookSmoke") >= 0;
            check.spectateCheck = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-hakoSpectateSmoke") >= 0;
            check.deadTyped = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-hakoDeadTyped") >= 0;
            check.expectedPlayers = int.Parse(LocalSession.Argument("-hakoSmokePlayers"));
            DontDestroyOnLoad(check);
            // -hakoRejoinSmoke <part>: the rejoin check (RunLocalNetwork.ps1 -Rejoin), rooms instead of the quick launches.
            var rejoin = LocalSession.Argument("-hakoRejoinSmoke");
            if (rejoin.Length > 0) check.BeginRejoin(rejoin);
        }

        private System.Collections.IEnumerator CaptureVision(string path)
        {
            Camera camera;
            while (!(camera = Camera.allCameras.FirstOrDefault(c => c.name == "HiderView" || c.name == "PlayerCamera")))
                yield return null;
            yield return new WaitForSeconds(1);
            string room = LocalSession.Argument("-hakoAimRoom");
            if (room.Length > 0)
            {
                var session = FindFirstObjectByType<LocalSession>();
                var hider = FindFirstObjectByType<NetworkHider>();
                int target = Enumerable.Range(0, session.Containers.Length).First(i => session.Routes.CanTransfer(hider.Current, i) &&
                    session.Containers[i].transform.parent.name.StartsWith(room + "_"));
                if (LocalSession.Argument("-hakoRouteFrom").Length > 0)
                {
                    int start = hider.Current;
                    string origin = session.Containers[start].transform.parent.name;
                    int roomId = session.Routes.RoomOf(target);
                    hider.ShowMap(true);
                    yield return null;
                    bool mapVisible = session.Map.gameObject.activeInHierarchy && !camera.enabled;
                    hider.EnterRoom(roomId);
                    yield return new WaitForSeconds(session.Config.viewBlendSeconds + .2f);
                    bool roomVisible = camera.enabled && !session.Map.gameObject.activeSelf && hider.Current == start &&
                        Vector3.Distance(camera.transform.position, session.Routes.rooms[roomId].vantage.position) < .02f;
                    hider.Transfer(target);
                    yield return new WaitForSeconds(1);
                    bool arrived = mapVisible && roomVisible && hider.Current == target;
                    Debug.Log($"[Hako] Route {origin} -> {session.Containers[target].transform.parent.name}: {arrived}");
                    Application.Quit(arrived ? 0 : 1);
                    yield break;
                }
                var point = session.Containers[target].GetComponentInChildren<Collider>().bounds.center;
                camera.transform.LookAt(point);
                var offset = point - camera.transform.position;
                var hits = Physics.RaycastAll(camera.transform.position, offset.normalized, offset.magnitude);
                Debug.Log("[Hako] Sight line to " + session.Containers[target].transform.parent.name + " crosses " +
                    string.Join(", ", hits.Select(hit => hit.collider.name)));
            }
            yield return new WaitForEndOfFrame();
            CaptureCamera(camera, path);
            Application.Quit();
        }

        private static void CaptureCamera(Camera camera, string path)
        {
            Debug.Log("[Hako] Capturing " + camera.name);
            var frame = RenderTexture.GetTemporary(1100, 700, 24, RenderTextureFormat.ARGB32);
            var previous = RenderTexture.active;
            var request = new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination = frame };
            UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera, request);
            RenderTexture.active = frame;
            var image = new Texture2D(frame.width, frame.height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, frame.width, frame.height), 0, 0);
            image.Apply();
            File.WriteAllBytes(path, image.EncodeToPNG());
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(frame);
            Destroy(image);
        }

        private System.Collections.IEnumerator CaptureAfterGrab(Camera camera)
        {
            yield return new WaitForEndOfFrame();
            CaptureCamera(camera, reportPath + ".after.png");
            var extra = new GameObject("Screen check").AddComponent<UnityEngine.Rendering.Volume>();
            extra.isGlobal = true;
            extra.priority = 1000;
            var profile = extra.profile;
            var bloom = profile.Add<Bloom>();
            bloom.intensity.Override(0f);
            var grain = profile.Add<FilmGrain>();
            grain.intensity.Override(0f);
            var tone = profile.Add<Tonemapping>();
            tone.mode.Override(TonemappingMode.None);
            var grade = profile.Add<ColorAdjustments>();
            grade.contrast.Override(0);
            var tint = profile.Add<ShadowsMidtonesHighlights>();
            tint.shadows.Override(Vector4.one - new Vector4(0,0,0,1));
            foreach (var effect in profile.components) effect.active = false;
            foreach (var effect in profile.components)
            {
                effect.active = true;
                yield return null;
                yield return new WaitForEndOfFrame();
                var screenshot = ScreenCapture.CaptureScreenshotAsTexture();
                File.WriteAllBytes(reportPath + "." + effect.GetType().Name + ".png", screenshot.EncodeToPNG());
                Destroy(screenshot);
                effect.active = false;
            }
            Destroy(extra.gameObject);
            var rotation = camera.transform.rotation;
            camera.transform.rotation = Quaternion.Euler(-8, rotation.eulerAngles.y + 140, 0);
            CaptureCamera(camera, reportPath + ".room.png");
            camera.transform.rotation = rotation;
        }

        private void Awake()
        {
            Application.logMessageReceived += RecordError;
        }

        private void OnDestroy()
        {
            Application.logMessageReceived -= RecordError;
        }

        private void RecordError(string message, string trace, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                errors.Add(message + "\n" + trace);
        }

        private void Update()
        {
            // The rejoin check runs as a coroutine of its own (RejoinRun).
            if (reported || rejoinRole != null)
                return;
            var manager = NetworkManager.Singleton;
            var players = FindObjectsByType<NetworkPlayer>(FindObjectsSortMode.None);
            var session = FindFirstObjectByType<LocalSession>();
            if (session && session.Ready && session.TestBox >= 0 && players.Length == 1)
            {
                if (allConnectedAt < 0) allConnectedAt = Time.unscaledTime;
                var box = session.Containers[session.TestBox];

                if (!positioned)
                {
                    closedParts = box.GetComponentsInChildren<Transform>()
                        .Select(t => (t, t.localPosition, t.localRotation)).ToArray();
                    box.GrabPlayed += () => exchanged = true;
                    positioned = true;
                }
                if (Time.unscaledTime - allConnectedAt > 1 && searchStep == 0)
                    players[0].CheckContainerExchange(box, session.TestBox, ref searchStep, ref actor);
                bool displaced = closedParts.Any(p => (p.part.localPosition - p.position).sqrMagnitude > .000025f ||
                    Quaternion.Angle(p.part.localRotation, p.rotation) > 1f);
                sawOpen |= exchanged && displaced;
                sawClose |= sawOpen && !displaced;
                if (!sawBlack && players[0].IsBlackedOut)
                {
                    sawBlack = true;
                    blackStart = Time.unscaledTime;
                    if (!Application.isBatchMode) ScreenCapture.CaptureScreenshot(reportPath + ".black.png");
                }
                if (sawBlack && !sawBlackEnd && !players[0].IsBlackedOut)
                {
                    sawBlackEnd = true;
                    if (!Application.isBatchMode)
                        StartCoroutine(CaptureAfterGrab(players[0].GetComponentInChildren<Camera>()));
                    if (Mathf.Abs(Time.unscaledTime - blackStart - 1.8f) > .15f)
                        errors.Add("Blackout duration outside 1.8 s tolerance.");
                }
                if (Time.unscaledTime - allConnectedAt > 9)
                {
                    if (!sawBlackEnd || !sawClose) errors.Add("Grab did not finish blackout and close the container.");
                    if (!sawFaceToFace) errors.Add("Grab did not bring the face to the centre of the victim camera.");
                    WriteReport(manager, players);
                }
                return;
            }
            if (hiderCheck)
            {
                CheckHider(manager, players);
                return;
            }
            if (allConnectedAt < 0 && players.Length == expectedPlayers)
                allConnectedAt = Time.unscaledTime;

            if (Time.unscaledTime > 50 && allConnectedAt < 0)
            {
                WriteReport(manager, players);
                return;
            }
            if (allConnectedAt < 0)
                return;

            var elapsed = Time.unscaledTime - allConnectedAt;
            if (spectateCheck)
            {
                // The pawn is removed during this check: test the object itself, not just the reference.
                var own = manager.LocalClient?.PlayerObject;
                CheckSpectate(manager, players, own ? own.GetComponent<NetworkPlayer>() : null, session, elapsed);
                return;
            }
            var local = manager.LocalClient?.PlayerObject?.GetComponent<NetworkPlayer>();
            if (lookCheck)
            {
                CheckLook(manager, players, local, session);
                return;
            }
            if (mapCheck)
            {
                var actorPawn = players.FirstOrDefault(p => p.OwnerClientId != NetworkManager.ServerClientId);
                if (actorPawn)
                {
                    finalHeight = actorPawn.transform.localScale.y * actorPawn.Config.PlayerHeight;
                    lowestHeight = Mathf.Min(lowestHeight, finalHeight);
                    sawCrouch |= Mathf.Abs(finalHeight - actorPawn.Config.crouchHeight) < .01f;
                    sawStand |= sawCrouch && Mathf.Abs(finalHeight - actorPawn.Config.PlayerHeight) < .01f;
                    var steps = actorPawn.GetComponent<AudioSource>();
                    heardCrouchStep |= steps && Mathf.Abs(steps.volume - .14f * actorPawn.Config.crouchStepVolume) < .001f
                        && Mathf.Abs(steps.maxDistance - 12 * actorPawn.Config.crouchStepRange) < .01f;
                }
                if (local && !manager.IsServer)
                {
                    if (mapKeyboard == null)
                    {
                        mapKeyboard = InputSystem.AddDevice<Keyboard>();
                        mapMouse = InputSystem.AddDevice<Mouse>();
                        // The flashlight is F since 2026-12-03 (T is the walkie-talkie).
                        MapFrame(local, new KeyboardState(Key.F));
                    }
                    if (!mapOpened && elapsed >= .7f)
                    {
                        MapFrame(local, new KeyboardState(local.Config.explorerMapKey));
                        mapOpened = true;
                        mapOpenedAt = local.transform.position;
                        if (!session.Map.ExplorerView || !session.Map.gameObject.activeSelf)
                            errors.Add("Owner failed to open explorer map.");
                        else CheckMapControls(local, session);
                    }
                    if (!Application.isBatchMode && !mapCaptured && local.Mapping && elapsed > 2)
                    {
                        mapCaptured = true;
                        ScreenCapture.CaptureScreenshot(reportPath + ".png");
                    }
                    // Since 2026-12-05 (second playtest, point 14) WASD moves the open map, not the explorer: it is
                    // closed after the walk north, which must not have moved them, and the crouch, the jump and the
                    // run are walked with it closed.
                    if (!mapClosed && elapsed >= 4)
                    {
                        if (Vector3.ProjectOnPlane(local.transform.position - mapOpenedAt, Vector3.up).magnitude > .15f)
                            errors.Add("The explorer moved while the map was open (WASD should move the map).");
                        MapFrame(local, new KeyboardState(Key.Escape));
                        mapClosed = true;
                        if (session.Map.gameObject.activeSelf || Cursor.lockState != CursorLockMode.None || !local.LampLit)
                            errors.Add("Escape did not restore the player view, cursor and lit lamp.");
                        MapFrame(local, new KeyboardState(local.Config.explorerMapKey));
                        MapFrame(local, default);
                        MapFrame(local, new KeyboardState(local.Config.explorerMapKey));
                        if (local.Mapping) errors.Add("Tab failed to close the map.");
                    }
                }
                else if (session.Map.gameObject.activeSelf && !errors.Contains("Remote explorer map became visible."))
                    errors.Add("Remote explorer map became visible.");
            }
            if (groundCheck)
            {
                CheckGround(manager, players, local, elapsed);
                return;
            }
            if (containerCheck)
            {
                var containers = FindFirstObjectByType<LocalSession>().Containers;
                var drawerId = System.Array.FindIndex(containers, box => box.transform.parent.name == "Zashiki_Tansu_02");
                var visual = containers[drawerId];
                var searcher = players.OrderByDescending(player => player.OwnerClientId).First();
                actor = local == searcher;
                if (manager.IsServer && !positioned)
                {
                    var character = searcher.GetComponent<CharacterController>();
                    character.enabled = false;
                    var marker = visual.transform.parent.Find("InteractPoint");
                    searcher.transform.position = marker.position + marker.forward * .35f + marker.right * .25f + Vector3.up * .05f;
                    character.enabled = true;
                    positioned = true;
                    // The host's own explorer looks away while the client searches the drawer (explorer map colours).
                    if (local && local != searcher)
                        local.TestLook(0, Quaternion.LookRotation(Vector3.ProjectOnPlane(
                            local.transform.position - visual.transform.position, Vector3.up)).eulerAngles.y);
                }
                if (visual.IsOpen)
                {
                    var marker = visual.transform.parent.Find("InteractPoint");
                    var delta = Vector3.ProjectOnPlane(searcher.transform.position - marker.position, Vector3.up);
                    var bottom = visual.transform.Find("Drawer_2");
                    var top = visual.transform.Find("Drawer_0");
                    sawOpen |= delta.magnitude < .07f && bottom.localPosition.z > top.localPosition.z + .01f;
                }
                if (sawOpen && !visual.IsOpen) sawClose = true;
                if (actor && elapsed > 2)
                    searcher.CheckContainerExchange(visual, drawerId, ref searchStep, ref exchanged);
                var door = FindFirstObjectByType<LocalSession>().Doors.First(d => d.name == "Door_Outside_Genkan");
                if (manager.IsServer && sawClose && !nearDoor)
                {
                    if (local && local != searcher) WalkUpToMapBox(local, visual, drawerId);
                    var frame = door.WorldOpening;
                    var outward = frame.size.z < frame.size.x ? Vector3.forward : Vector3.right;
                    var foot = new Vector3(frame.center.x, frame.min.y + .05f, frame.center.z);
                    var character = searcher.GetComponent<CharacterController>();
                    character.enabled = false;
                    searcher.transform.position = manager.IsHost ? foot + outward : foot - outward;
                    character.enabled = true;
                    nearDoor = true;
                }
                doorOpened |= door.IsOpen && !door.IsMoving;
                doorClosed |= doorOpened && !door.IsOpen && !door.IsMoving;
                if (actor && exchanged && sawClose && !doorClosed && !door.IsMoving)
                    searcher.TryTestDoor(door);
                if (elapsed > 12)
                {
                    if (actor && !local.MapShowsOpened(drawerId))
                        errors.Add("The searcher's own map did not show the drawer green.");
                    // Only the host walks its own explorer up to the drawer; a dedicated server has no explorer of its own.
                    if (manager.IsHost && local && !actor && (!mapLooked || !local.MapShowsOpened(drawerId)))
                        errors.Add("A teammate's opened drawer did not turn green on the map once seen.");
                    WriteReport(manager, players);
                }
                return;
            }
            if (local != null)
            {
                if (!recordedStart)
                {
                    localStart = local.transform.position;
                    recordedStart = true;
                }
                // First move within the room, then keep walking into the west wall.
                // Both steps enter through normal owner input and server collision.
                var direction = elapsed >= 1 && elapsed < 2 ? Vector2.up :
                    elapsed >= 3 && elapsed < 5 ? Vector2.left : Vector2.zero;
                bool running = elapsed >= 7 && elapsed < 16;
                if (running)
                    direction = Mathf.Repeat(elapsed - 7, 1f) < .5f ? Vector2.right : Vector2.left;
                bool jump = elapsed > (mapCheck ? 4.5f : 1f) && !jumpSent;
                jumpSent |= jump;
                bool crouch = mapCheck && !manager.IsServer && elapsed >= 5 && elapsed < 7;
                if (mapCheck && local.Mapping)
                {
                    var keys = new KeyboardState();
                    if (crouch) keys.Press(local.Config.crouchKey);
                    if (direction.x > 0 || crouch) keys.Press(Key.D);
                    if (direction.x < 0) keys.Press(Key.A);
                    if (direction.y > 0) keys.Press(Key.W);
                    if (running || crouch) keys.Press(Key.LeftShift);
                    if (jump || crouch) keys.Press(Key.Space);
                    MapFrame(local, keys);
                }
                else if (crouch) local.SupplyTestInput(Vector2.right, 0, true, true, true);   // crouch wins over run and jump
                else local.SupplyTestInput(direction, 0, running, jump);
                jumped |= local.transform.position.y - localStart.y > .35f;
                tired |= local.IsExhausted;
                recovered |= tired && !local.IsExhausted;
            }
            if (elapsed >= 21)
                WriteReport(manager, players);
        }

        // Batch players have no focused game window. Feed Input System devices through the owner input path.
        private void MapFrame(NetworkPlayer player, KeyboardState keys, MouseState mouse = default)
        {
            InputSystem.QueueStateEvent(mapKeyboard, keys);
            InputSystem.QueueStateEvent(mapMouse, mouse);
            InputSystem.Update();
            player.ReadOwnerInput(true);
        }

        private void CheckMapControls(NetworkPlayer player, LocalSession session)
        {
            var map = session.Map;
            int room = session.Routes.RoomAt(player.transform.position);
            bool upstairs = room >= 0 && session.Routes.rooms[room].floor == 1;
            if (map.groups[1].gameObject.activeSelf != upstairs || map.groups[0].gameObject.activeSelf == upstairs ||
                (room >= 0 && !map.roomHighlights[room].gameObject.activeSelf) || !player.LampLit)
                errors.Add("Incorrect opening floor, room highlight or lamp state.");
            var camera = map.transform.Find("Explorer map camera");
            var heading = Vector3.ProjectOnPlane(camera.forward, Vector3.up);
            if (Vector3.Angle(heading, player.transform.forward) > 1) errors.Add("Opening map heading is incorrect.");
            var rotation = camera.rotation;
            var target = room >= 0 ? map.roomAnchors[room].position :
                new Vector3(player.transform.position.x, map.transform.position.y, player.transform.position.z);
            if (Vector3.Distance(camera.position + camera.forward * player.Config.mapOrbitDistance, target) > .1f)
                errors.Add("Opening map camera is off target.");
            MapFrame(player, new KeyboardState(Key.X));
            if (map.groups[0].gameObject.activeSelf || !map.groups[1].gameObject.activeSelf) errors.Add("X floor filter failed.");
            MapFrame(player, new KeyboardState(Key.Z));
            if (!map.groups[0].gameObject.activeSelf || map.groups[1].gameObject.activeSelf) errors.Add("Z floor filter failed.");
            var gesture = new MouseState { delta = new Vector2(40, 12), scroll = new Vector2(0, 120) };
            MapFrame(player, new KeyboardState(Key.C, Key.E, Key.F, Key.G, Key.R), gesture.WithButton(MouseButton.Right));
            if (map.groups.Any(g => !g.gameObject.activeSelf) || Quaternion.Angle(rotation, camera.rotation) < 2 ||
                Vector3.Distance(camera.position, target) >= player.Config.mapOrbitDistance - .5f)
                errors.Add("All floors, orbit or wheel zoom failed.");
        }

        // Explorer map colours (V1.4 step 6). The host's own explorer looked away while the client searched the drawer,
        // so its map has to keep it yellow; now it stands at the drawer and looks at it, and the drawer has to turn green.
        private void WalkUpToMapBox(NetworkPlayer other, ContainerVisual visual, int box)
        {
            if (!other.MapHeardOpened(box) || other.MapShowsOpened(box))
                errors.Add("A teammate's drawer opened out of sight did not stay yellow and pending on the map.");
            var stand = visual.transform.parent.Find("InteractPoint");
            var character = other.GetComponent<CharacterController>();
            character.enabled = false;
            other.transform.position = stand.position + Vector3.up * .05f;
            character.enabled = true;
            var eye = stand.position + Vector3.up * other.Config.EyeHeight;
            var look = Quaternion.LookRotation(visual.GetComponentInChildren<Collider>().bounds.center - eye).eulerAngles;
            other.TestLook(Mathf.DeltaAngle(0, look.x), look.y);
            mapLooked = true;
        }

        private void LateUpdate()
        {
            if (pendingShots.Count > 0) FlushShots();
            if (!exchanged || !positioned || sawFaceToFace) return;
            var session = FindFirstObjectByType<LocalSession>();
            if (!session || session.TestBox < 0) return;
            var ghost = FindFirstObjectByType<HakoOnnaGhost>();
            if (!ghost || ghost.Lunge < .999f) return;
            var face = ghost.Face;
            var camera = session.GetComponent<NetworkManager>().LocalClient.PlayerObject.GetComponentInChildren<Camera>(true);
            var offset = face.position - camera.transform.position;
            sawFaceToFace = Mathf.Abs(offset.magnitude - .2f) < .02f &&
                Vector3.Angle(camera.transform.forward, offset) < 1f;
            if (sawFaceToFace && !Application.isBatchMode)
                CaptureCamera(camera, reportPath + ".face.png");
        }

        private void CheckHider(NetworkManager manager, NetworkPlayer[] players)
        {
            var hider = FindFirstObjectByType<NetworkHider>();
            bool ready = manager && manager.IsListening && players.Length == 1 &&
                (!manager.IsServer || manager.ConnectedClientsList.Count == 2) &&
                (!hider || hider.Current >= 0);
            if (!ready)
            {
                // What this peer is still waiting for, every few seconds (the log says why a peer never got ready).
                if (Time.unscaledTime >= hiderWaitLogAt)
                {
                    hiderWaitLogAt = Time.unscaledTime + 5f;
                    Debug.Log("[Hako smoke] hider check waiting: listening " + (manager && manager.IsListening) +
                        ", local client " + (manager ? manager.LocalClientId : 0) + ", explorers " + players.Length + " " +
                        string.Join(",", players.Select(p => p.OwnerClientId + (p.IsSpawned ? "" : "?"))) +
                        ", connected " + (manager && manager.IsServer ? manager.ConnectedClientsList.Count : -1) +
                        ", hider " + (hider ? hider.OwnerClientId + " box " + hider.Current : "none"));
                }
                if (Time.unscaledTime > 50) WriteReport(manager, players);
                return;
            }
            if (allConnectedAt < 0) allConnectedAt = Time.unscaledTime;
            float elapsed = Time.unscaledTime - allConnectedAt;
            if (hider)
            {
                var session = FindFirstObjectByType<LocalSession>();
                var explorer = players[0];
                // The explorers start out at the car since the gate intro (2026-12-01), past the 12 m a roll carries from
                // the entrance hall: the server stands this one by her first box, and every peer waits a second for that
                // to arrive before choosing the boxes by their distance from the explorer.
                if (manager.IsServer && !hiderPlaced)
                {
                    hiderPlaced = true;
                    var stand = session.Containers[hider.Current].transform.parent.Find("InteractPoint");
                    explorer.TestStandAt(stand ? stand.position : session.Containers[hider.Current].transform.position, 0f);
                }
                if (elapsed < 1) return;
                if (nearby == null)
                {
                    initialBox = hider.Current;
                    nearby = Enumerable.Range(0, session.Containers.Length).Where(i => session.Routes.CanTransfer(initialBox, i))
                        .OrderBy(i => (session.Containers[i].transform.position - explorer.transform.position).sqrMagnitude)
                        .Take(2).Append(initialBox).ToArray();
                    if (manager.IsServer)
                        session.Rules.ReserveSearch((int)explorer.OwnerClientId, nearby[0]);
                }
                if (hider.IsOwner)
                {
                    if (hiderStep == 0 && elapsed > 2)
                    {
                        int far = Enumerable.Range(0, session.Containers.Length).First(i => i != initialBox && !session.Routes.CanTransfer(initialBox, i));
                        hider.Transfer(far);
                        hider.Transfer(nearby[0]);
                        hiderStep++;
                    }
                    else if (hiderStep == 1 && elapsed > 4)
                    {
                        blockedTransfer = hider.Current == initialBox;
                        hider.Transfer(nearby[1]);
                        hider.Transfer(nearby[2]);
                        hiderStep++;
                    }
                    // After the cooldown the transfer from step 1 started (20 s since 2026-12-03, GameConfig).
                    else if (hiderStep == 2 && elapsed > 5 + Cooldown(session))
                    {
                        cooldownHeld = hider.Current == nearby[1];
                        hider.Transfer(nearby[2]);
                        hiderStep++;
                    }
                }
                if (manager.IsServer && hider.Current == nearby[2])
                {
                    var delta = session.Containers[hider.Current].transform.position - explorer.transform.position;
                    expectedSector = (Mathf.RoundToInt(Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg / 45) + 8) % 8;
                }
            }
            // Every peer waits out the cooldown: the explorer's client has no hider object (privacy) and must still be
            // there for the second roll.
            if (elapsed > 9 + Cooldown(FindFirstObjectByType<LocalSession>())) WriteReport(manager, players);
        }

        private static float Cooldown(LocalSession session) => (float)session.Config.ToRulesSettings().TransferCooldownSeconds;

        // -hakoSpectateSmoke (host, or a dedicated server and two clients): a ghost that exists only in the rules sits in
        // the Genkan shoe cabinet. The explorer with the higher client id opens it and is taken. Once that pawn is gone,
        // its client must watch the other explorer (and the server must know it), hear a roll that explorer hears, and
        // see that explorer taken at the same cabinet. Then nobody is left to watch.
        private void CheckSpectate(NetworkManager manager, NetworkPlayer[] players, NetworkPlayer local, LocalSession session,
            float elapsed)
        {
            spectatePeak = Mathf.Max(spectatePeak, players.Length);
            int boxId = System.Array.FindIndex(session.Containers, c => c.transform.parent.name == "Genkan_GetaBako_01");
            var box = session.Containers[boxId];
            var marker = box.transform.parent.Find("InteractPoint");
            if (!spectateReady)
            {
                var order = players.OrderBy(p => p.OwnerClientId).ToArray();
                survivorId = order[0].OwnerClientId;
                victimId = order[order.Length - 1].OwnerClientId;
                firstTaken = manager.IsClient && manager.LocalClientId == victimId;
                box.GrabPlayed += () =>
                {
                    if (SpectatorView.Current) spectatorSawGrab = true;
                };
                if (manager.IsServer) session.Rules.PlaceHakoOnna(-1, boxId);
                spectateReady = true;
            }
            var victim = players.FirstOrDefault(p => p.OwnerClientId == victimId);
            var survivor = players.FirstOrDefault(p => p.OwnerClientId == survivorId);
            if (!victim && vanishedAt < 0) vanishedAt = Time.unscaledTime;
            if (manager.IsServer)
            {
                if (!victimPlaced && elapsed > .5f && victim)
                {
                    PlaceAt(victim, marker);
                    // Since 2026-12-04 the explorers start at the car outside the gate, beyond the 12 m within which a
                    // grab is shown (NetworkPlayer.GrabWatchers): the other one waits behind the victim to see it.
                    if (survivor) PlaceAt(survivor, marker, 1.2f);
                    victimPlaced = true;
                }
                if (!survivorPlaced && !victim && survivor && session.SpectatorsOf(survivor).Contains(victimId))
                {
                    watchSeen = true;
                    // A roll 4 m east of the survivor, the way a transfer sends it (NetworkHider.TransferRpc).
                    survivor.HearRoll(survivor.transform.position + Vector3.right * 4f);
                    PlaceAt(survivor, marker);
                    survivorPlaced = true;
                }
            }
            if (local && local.OwnerClientId == victimId && !victimSearching && elapsed > 2f)
                victimSearching = local.TestBeginInspection(box, boxId);
            if (local && local.OwnerClientId == survivorId)
            {
                sawVanish |= !victim;
                var stand = marker.position + marker.forward * .22f;
                if (!survivorSearching && sawVanish && Time.unscaledTime - vanishedAt > 1.5f &&
                    Vector3.ProjectOnPlane(local.transform.position - stand, Vector3.up).magnitude < .3f)
                    survivorSearching = local.TestBeginInspection(box, boxId);
            }
            // Whoever saw a grab saw her drag the explorer in (ExplorerDragIn on that client's copy of the pawn).
            sawDrag |= players.Any(p => p && p.TestDragFrames > 2);
            var spectator = SpectatorView.Current;
            if (spectator && spectator.Target && watched < 0) watched = (long)spectator.Target.OwnerClientId;
            if (elapsed > 18f) WriteReport(manager, players);
        }

        // Server: in front of a container, facing it, as the solo grab test spawns.
        private static void PlaceAt(NetworkPlayer pawn, Transform marker, float back = 0f)
        {
            var character = pawn.GetComponent<CharacterController>();
            character.enabled = false;
            pawn.transform.SetPositionAndRotation(marker.position + marker.forward * (.22f + back) + Vector3.up * .05f,
                Quaternion.LookRotation(-marker.forward));
            character.enabled = true;
        }

        private void CheckGround(NetworkManager manager, NetworkPlayer[] players, NetworkPlayer local, float elapsed)
        {
            var first = players.OrderBy(p => p.OwnerClientId).First();
            if (manager.IsServer && !positioned)
            {
                var second = players.First(p => p != first);
                var controller = second.GetComponent<CharacterController>();
                controller.enabled = false;
                second.transform.position = first.transform.position + Vector3.right * .85f;
                controller.enabled = true;
                first.SeedExchangeTest(true);
                second.SeedExchangeTest(false);
                positioned = true;
            }
            if (elapsed > 16) { WriteReport(manager, players); return; }
            if (!local) return;
            bool fullPlayer = local == first;
            var items = FindObjectsByType<GroundItem>(FindObjectsSortMode.None);
            var key = items.FirstOrDefault(i => i.Kind.Value == HakoOnna.Rules.ItemKind.GateKey);
            var diary = items.FirstOrDefault(i => i.Kind.Value == HakoOnna.Rules.ItemKind.Diary);
            var eye = local.transform.position + Vector3.up * local.Config.EyeHeight;
            if (groundStep == 0 && elapsed > 2)
            {
                if (!fullPlayer) local.DropGroundRpc();
            }
            else if (groundStep == 1 && elapsed > 3 && key)
            {
                if (fullPlayer) local.TakeGroundRpc(key.NetworkObjectId, (key.transform.position - eye).normalized);
            }
            else if (groundStep == 2 && elapsed > 5 && key)
            {
                keptFull = !fullPlayer || local.TestOccupied == HakoOnna.Rules.MatchRules.InventorySize;
                if (fullPlayer) local.DropGroundRpc();
            }
            else if (groundStep == 3 && elapsed > 7 && (fullPlayer ? key : diary))
            {
                var target = fullPlayer ? key : diary;
                local.TakeGroundRpc(target.NetworkObjectId, (target.transform.position - eye).normalized);
            }
            else if (groundStep == 4 && elapsed > 9)
            {
                swapped = local.TestHeld == (int)(fullPlayer ? HakoOnna.Rules.ItemKind.GateKey : HakoOnna.Rules.ItemKind.Diary);
                local.DropGroundRpc();
            }
            else if (groundStep == 5 && elapsed > 11 && diary)
            {
                raceId = diary.NetworkObjectId;
                raceDirection = (diary.transform.position - eye).normalized;
            }
            else if (groundStep == 6 && elapsed > 13)
            {
                local.TakeGroundRpc(raceId, raceDirection);
                contested = true;
            }
            else return;
            groundStep++;
        }

        // -hakoLookSmoke (host mode, both peers rendering): the explorer models in play. The host acts while the client
        // films it through the remote path (replicated position only); then the host films its own first person.
        // Images: <report>.<shot>.png. The numbers catch a missing model, a squashed crouch, a model that does not walk,
        // a flashlight outside the left hand and a reach that misses the handle; the looks are judged from the images.
        private void CheckLook(NetworkManager manager, NetworkPlayer[] players, NetworkPlayer local, LocalSession session)
        {
            if (!local) return;
            var other = players.FirstOrDefault(p => p != local);
            float now = Time.unscaledTime;
            if (lookZero < 0)
            {
                if (!lookWarm)
                {
                    // Render once through the capture path before anything is timed: the first renders compile
                    // shaders, and a hitch of a few seconds would swallow part of the timeline.
                    if (now - allConnectedAt < 1) return;
                    Warm(local.TestCamera());
                    lookWarm = true;
                    return;
                }
                if (manager.IsServer)
                {
                    // The client lights its lamp once it is warm. Give both peers time to compile the beam's
                    // shaders, then move the client in front of the host.
                    if (!other || !other.LampLit) return;
                    if (lookLitAt < 0) lookLitAt = now;
                    if (now - lookLitAt < 2.5f) return;
                    PlaceLookSubject(local, other);
                }
                else
                {
                    if (other) AimAt(local, other);
                    if (!lookReady)
                    {
                        lookReady = true;
                        lookSpawn = local.transform.position;
                        local.TestToggleLamp();
                    }
                    bool timedOut = now - allConnectedAt >= 15;
                    if ((local.transform.position - lookSpawn).sqrMagnitude < .09f && !timedOut) return;
                    if (timedOut) errors.Add("Look check: the host never moved this client.");
                }
                lookZero = now;
            }
            float t = now - lookZero;
            if (manager.IsServer) ActLook(manager, players, local, other, session, t);
            else FilmLook(manager, players, local, other, t);
        }

        // Host: put the client 2–3 m in front where there is room; walk toward the side with more room.
        private void PlaceLookSubject(NetworkPlayer host, NetworkPlayer subject)
        {
            var origin = host.transform.position;
            float best = -1, distance = 2;
            for (int i = 0; i < 16; i++)
            {
                float yaw = i * 22.5f;
                float ahead = Mathf.Min(Clearance(origin, yaw), 3.8f);
                float left = Clearance(origin, yaw - 90), right = Clearance(origin, yaw + 90);
                float score = ahead + Mathf.Min(Mathf.Max(left, right), 2.5f);
                if (score <= best) continue;
                best = score;
                lookYaw = yaw;
                lookSide = right >= left ? 1 : -1;
                distance = Mathf.Clamp(ahead - .8f, 2, 3);
            }
            var controller = subject.GetComponent<CharacterController>();
            controller.enabled = false;
            subject.transform.position = origin + Quaternion.Euler(0, lookYaw, 0) * Vector3.forward * distance;
            controller.enabled = true;
        }

        // A step behind a container's interact point: the search walks the host onto it.
        private static void StandBehind(NetworkPlayer host, ContainerVisual box)
        {
            var marker = box.transform.parent.Find("InteractPoint");
            var controller = host.GetComponent<CharacterController>();
            controller.enabled = false;
            host.transform.position = marker.position + marker.forward * .35f + Vector3.up * .05f;
            controller.enabled = true;
        }

        // Put the client where its camera sees the host work at a container: out to the side of the interact point,
        // on free floor, with nothing between the two. Side views first.
        private static bool PlaceWatcher(NetworkPlayer subject, ContainerVisual box)
        {
            var marker = box.transform.parent.Find("InteractPoint");
            var work = marker.position + Vector3.up * .8f;
            foreach (float angle in new[] { 70f, -70f, 50f, -50f, 90f, -90f, 30f, -30f, 110f, -110f })
                foreach (float distance in new[] { 1.9f, 1.6f, 2.3f })
                {
                    var spot = marker.position + Quaternion.Euler(0, angle, 0) * marker.forward * distance;
                    if (!Physics.Raycast(spot + Vector3.up * .6f, Vector3.down, out var floor, 1.2f,
                            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) || floor.normal.y < .7f ||
                        floor.collider.GetComponentInParent<NetworkPlayer>())
                        continue;
                    spot = floor.point;
                    bool free = Physics.OverlapCapsule(spot + Vector3.up * .45f, spot + Vector3.up * 1.45f, .3f,
                            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                        .All(c => c.GetComponentInParent<NetworkPlayer>());
                    var eye = spot + Vector3.up * 1.5f;
                    bool seen = Physics.RaycastAll(eye, (work - eye).normalized, Vector3.Distance(eye, work),
                            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                        .All(h => h.collider.GetComponentInParent<NetworkPlayer>());
                    if (!free || !seen) continue;
                    var controller = subject.GetComponent<CharacterController>();
                    controller.enabled = false;
                    subject.transform.position = spot + Vector3.up * .03f;
                    controller.enabled = true;
                    return true;
                }
            return false;
        }

        // Free distance from a standing person along a heading, at chest and at knee height.
        private static float Clearance(Vector3 feet, float yaw)
        {
            var direction = Quaternion.Euler(0, yaw, 0) * Vector3.forward;
            float free = 6;
            foreach (var (height, radius) in new[] { (1.1f, .3f), (.45f, .25f) })
                foreach (var hit in Physics.SphereCastAll(feet + Vector3.up * height, radius, direction, 6,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    if (!hit.collider.GetComponentInParent<NetworkPlayer>()) free = Mathf.Min(free, hit.distance);
            return free;
        }

        private static float YawTo(Vector3 from, Vector3 to) => Mathf.Atan2(to.x - from.x, to.z - from.z) * Mathf.Rad2Deg;

        // Host: act for the client's camera (FilmShots), then film its own first person.
        private void ActLook(NetworkManager manager, NetworkPlayer[] players, NetworkPlayer host, NetworkPlayer subject,
            LocalSession session, float t)
        {
            if (t < 14.2f)
            {
                float toClient = subject ? YawTo(host.transform.position, subject.transform.position) : lookYaw;
                float side = toClient + 90 * lookSide, yaw = toClient, pitch = 0;
                var move = Vector2.zero;
                bool crouch = t >= 6.8f && t < 10.4f;
                if (t >= 3.5f && t < 4.2f || t >= 8.8f && t < 9.6f) { yaw = side; move = Vector2.up; }
                else if (t >= 4.2f && t < 4.9f || t >= 9.6f && t < 10.4f) { yaw = side + 180; move = Vector2.up; }
                else if (t >= 5.6f && t < 6.2f) move = new Vector2(lookSide, 0);
                else if (t >= 6.2f && t < 6.8f) move = new Vector2(-lookSide, 0);
                else if (t >= 10.6f) { yaw = toClient + 40 * lookSide; pitch = t >= 12.6f ? -30 : 0; }
                if (!lookLamp && t >= 10.5f) { host.TestToggleLamp(); lookLamp = true; }
                host.TestLook(pitch, yaw);
                host.SupplyTestInput(move, yaw, false, false, crouch);
                lookYaw = toClient;
                lookStepFrame = Time.frameCount;
                lookStepAt = t;
                return;
            }
            var camera = host.TestCamera();
            float aside = lookYaw + 90 * lookSide;
            switch (lookStep)
            {
                case 0:   // facing the client: own arms, flashlight in the left hand
                    host.TestLook(8, lookYaw);
                    host.SupplyTestInput(Vector2.zero, lookYaw, false);
                    if (t < 15 || !Settled(t, .3f)) return;
                    Shoot(camera, "fp-lamp", () => CheckOwnModel(host, camera, "fp-lamp"));
                    break;
                case 1:   // looking down at the feet
                    host.TestLook(62, lookYaw);
                    host.SupplyTestInput(Vector2.zero, lookYaw, false);
                    if (!Settled(t, .5f)) return;
                    Shoot(camera, "fp-down", () => CheckOwnModel(host, camera, "fp-down"));
                    break;
                case 2:   // walking with the flashlight, toward the side with room
                    host.TestLook(8, aside);
                    host.SupplyTestInput(Vector2.up, aside, false);
                    if (!Settled(t, .6f)) return;
                    Shoot(camera, "fp-walk", () => CheckOwnModel(host, camera, "fp-walk"));
                    break;
                case 3:   // a step behind the Zashiki tansu's interact point, the client watching from the side
                    lookBox = System.Array.FindIndex(session.Containers, b => b.transform.parent.name == "Zashiki_Tansu_02");
                    StandBehind(host, session.Containers[lookBox]);
                    if (subject && !PlaceWatcher(subject, session.Containers[lookBox]))
                        errors.Add("Look check: no free spot beside Zashiki_Tansu_02 for the client's camera.");
                    break;
                case 4:   // hold E on it
                    if (!Settled(t, .5f)) return;
                    if (!host.TestBeginInspection(session.Containers[lookBox], lookBox))
                    {
                        errors.Add("Look check: could not aim at Zashiki_Tansu_02 from its interact point.");
                        lookStep = 7;
                        return;
                    }
                    break;
                case 5:   // the search clock runs: the right hand is on the drawer handle
                    if (lookClock < 0 && host.TestSearchClockStarted) lookClock = t;
                    if (lookClock < 0 || t - lookClock < .6f || !Settled(t, 0))
                    {
                        if (lookClock < 0 && t - lookStepAt > 6) { errors.Add("Look check: the search clock never started."); lookStep = 7; }
                        return;
                    }
                    Shoot(camera, "fp-reach", () => CheckOwnModel(host, camera, "fp-reach"));
                    break;
                case 6:   // the drawer is out
                    if (lookOpen < 0 && host.TestObserving) lookOpen = t;
                    if (lookOpen < 0 || t - lookOpen < 1)
                    {
                        if (lookOpen < 0 && t - lookClock > 10) { errors.Add("Look check: the container never opened."); lookStep = 7; }
                        return;
                    }
                    Shoot(camera, "fp-open", () => CheckOwnModel(host, camera, "fp-open"));
                    break;
                case 7:
                    host.TestEndInspection();
                    break;
                case 8:   // stand up from the drawer, then face the client
                    if (!Settled(t, 1.6f)) return;
                    float facing = subject ? YawTo(host.transform.position, subject.transform.position) : lookYaw;
                    host.TestLook(40, facing);
                    host.SupplyTestInput(Vector2.zero, facing, false);
                    break;
                case 9:   // put the held item (the flashlight) on the floor between the two
                    if (!Settled(t, .4f)) return;
                    host.DropGroundRpc();
                    break;
                case 10:  // and pick it up again: the client sees a quick kneel
                {
                    var item = FindObjectsByType<GroundItem>(FindObjectsSortMode.None)
                        .OrderBy(g => Vector3.Distance(g.transform.position, host.transform.position)).FirstOrDefault();
                    if (!item || !Settled(t, .6f))
                    {
                        if (t - lookStepAt > 5) { errors.Add("Look check: the dropped item never reached the floor."); lookStep = 11; }
                        return;
                    }
                    var eye = host.transform.position + Vector3.up * host.Config.EyeHeight;
                    var shape = item.GetComponentInChildren<Collider>();
                    var target = shape ? shape.bounds.center : item.transform.position + Vector3.up * .05f;
                    host.TakeGroundRpc(item.NetworkObjectId, (target - eye).normalized);
                    break;
                }
                case 11:  // a step behind the Butsuma tea cabinet (doors at standing height), the client beside it
                    if (!Settled(t, 2.5f)) return;
                    lookBox = System.Array.FindIndex(session.Containers, b => b.transform.parent.name.StartsWith("Butsuma_ChaTansu"));
                    if (lookBox < 0) { errors.Add("Look check: no Butsuma_ChaTansu in the house."); lookStep = 14; return; }
                    StandBehind(host, session.Containers[lookBox]);
                    if (subject && !PlaceWatcher(subject, session.Containers[lookBox]))
                        errors.Add("Look check: no free spot beside the Butsuma tea cabinet for the client's camera.");
                    lookClock = -1;
                    break;
                case 12:
                    if (!Settled(t, .5f)) return;
                    if (!host.TestBeginInspection(session.Containers[lookBox], lookBox))
                    {
                        errors.Add("Look check: could not aim at the Butsuma tea cabinet from its interact point.");
                        lookStep = 14;
                        return;
                    }
                    break;
                case 13:  // the client films the reach while the clock runs and the doors open
                    if (lookClock < 0 && host.TestSearchClockStarted) lookClock = t;
                    if (lookClock < 0 || t - lookClock < 2.5f)
                    {
                        if (lookClock < 0 && t - lookStepAt > 6) { errors.Add("Look check: the tea cabinet's search clock never started."); lookStep = 14; }
                        return;
                    }
                    break;
                case 14:
                    host.TestEndInspection();
                    break;
                default:
                    if (t - lookStepAt > 1) WriteReport(manager, players);
                    return;
            }
            lookStep++;
            lookStepFrame = Time.frameCount;
            lookStepAt = t;
        }

        // A host step's pose has been applied for a few frames and held for `hold` seconds.
        private bool Settled(float t, float hold) => Time.frameCount - lookStepFrame >= 3 && t - lookStepAt >= hold;

        // Client: keep the camera on the host's model and take the FilmShots.
        private void FilmLook(NetworkManager manager, NetworkPlayer[] players, NetworkPlayer local, NetworkPlayer other, float t)
        {
            var camera = local.TestCamera();
            if (other) AimAt(local, other);
            if (lookStep >= FilmShots.Length)
            {
                FilmWork(manager, players, local, other, camera, t);
                return;
            }
            var (from, to, hold, shot) = FilmShots[lookStep];
            bool showing = other && Showing(other, shot);
            if (!showing) filmSince = -1;
            else if (filmSince < 0)
            {
                filmSince = t;
                filmSinceFrame = Time.frameCount;
            }
            bool held = showing && t - filmSince >= hold && Time.frameCount - filmSinceFrame >= 3;
            if (t < from || !held && t < to) return;
            Shoot(camera, shot, () =>
            {
                if (other) CheckRemoteModel(local, other, shot);
                else errors.Add(shot + ": the host's explorer is gone.");
            });
            lookStep++;
            filmSince = -1;
        }

        // The host's work, filmed while it happens (WorkShots); the client reports after the last one.
        private void FilmWork(NetworkManager manager, NetworkPlayer[] players, NetworkPlayer local, NetworkPlayer other,
            Camera camera, float t)
        {
            int index = lookStep - FilmShots.Length;
            if (index >= WorkShots.Length)
            {
                if (pendingShots.Count == 0) WriteReport(manager, players, 3);
                return;
            }
            var (wait, hold, shot) = WorkShots[index];
            if (workShotFrom < 0) workShotFrom = t;
            bool showing = other && Showing(other, shot);
            if (!showing) filmSince = -1;
            else if (filmSince < 0)
            {
                filmSince = t;
                filmSinceFrame = Time.frameCount;
            }
            bool held = showing && t - filmSince >= hold && Time.frameCount - filmSinceFrame >= 3;
            if (!held && t - workShotFrom < wait) return;
            Shoot(camera, shot, () =>
            {
                if (other) CheckRemoteModel(local, other, shot);
                else errors.Add(shot + ": the host's explorer is gone.");
            });
            lookStep++;
            filmSince = -1;
            workShotFrom = -1;
        }

        // What each client shot is waiting to see on the host's model.
        private static bool Showing(NetworkPlayer other, string shot)
        {
            var model = other.Visual;
            if (!model) return false;
            float speed = model.Animator.GetFloat(ExplorerVisual.ParamSpeed);
            bool crouched = model.Animator.GetBool(ExplorerVisual.ParamCrouch), lamp = other.TestLamp.gameObject.activeSelf;
            return shot switch
            {
                "tp-stand" => speed < .2f && !crouched,
                "tp-walk" or "tp-strafe" => speed > 2f,
                "tp-crouch" => crouched && speed < .2f && other.transform.localScale.y < .9f,
                "tp-crouchwalk" => crouched && speed > .5f,
                "tp-lamp" => lamp,
                "tp-lampup" => lamp && other.TestLamp.forward.y > .34f,
                "tp-search" or "tp-pickup" or "tp-cabinet" => ShowsWork(other, shot) == null,
                _ => true
            };
        }

        // Null when the host's model shows the work the shot is for, else what is wrong.
        private static string ShowsWork(NetworkPlayer other, string shot)
        {
            var model = other.Visual;
            bool kneel = model.InAction(ExplorerAction.KneelWork, out float kneelAt);
            bool reach = model.InAction(ExplorerAction.Interact, out float reachAt);
            // The flashlight goes down with the kneeling head instead of pulling the arm up over it.
            if (kneel && other.TestLamp.gameObject.activeSelf && other.TestLamp.position.y > model.Eyes.position.y)
                return "the flashlight is held above the kneeling host's head";
            return shot switch
            {
                "tp-search" => other.TestWork < 0 ? "the host's search is not replicated (workBox)" :
                    kneel && kneelAt > .2f && kneelAt < .8f ? null : "the host is not kneeling at the tansu's bottom drawer",
                // Not the end of the search: the kneel after the pickup itself.
                "tp-pickup" => other.TestWork >= 0 ? "the host is still searching" :
                    other.TestPickupsSeen == 0 ? "the host's pickup has not arrived" :
                    kneel && kneelAt > .17f && kneelAt < .8f ? null : "the host did not kneel for the item on the floor",
                "tp-cabinet" => other.TestWork < 0 ? "the host's search is not replicated (workBox)" :
                    reach && reachAt > .2f && reachAt < .6f ? null : "the host is not reaching into the tea cabinet",
                _ => null
            };
        }

        // Client camera on the middle of the host's body, standing or crouched.
        private static void AimAt(NetworkPlayer local, NetworkPlayer other)
        {
            var eye = local.transform.position + Vector3.up * local.Config.EyeHeight;
            var target = other.transform.position + Vector3.up * (other.transform.localScale.y < .9f ? .55f : .85f);
            float flat = new Vector2(target.x - eye.x, target.z - eye.z).magnitude;
            float yaw = YawTo(eye, target);
            local.TestLook(Mathf.Atan2(eye.y - target.y, flat) * Mathf.Rad2Deg, yaw);
            local.SupplyTestInput(Vector2.zero, yaw, false);
        }

        private void CheckRemoteModel(NetworkPlayer local, NetworkPlayer other, string shot)
        {
            var model = other.Visual;
            if (!model || model.FirstPerson || !model.Body.enabled ||
                model.Body.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.On ||
                !local.Visual || !local.Visual.FirstPerson || local.TestCharacter == other.TestCharacter)
            {
                errors.Add(shot + ": the explorer models are missing, in the wrong view or share a look.");
                return;
            }
            float speed = model.Animator.GetFloat(ExplorerVisual.ParamSpeed);
            bool crouched = model.Animator.GetBool(ExplorerVisual.ParamCrouch);
            if ((shot == "tp-walk" || shot == "tp-strafe") && speed < 1.5f)
                errors.Add(shot + ": the remote model did not walk (Speed " + speed + ").");
            if (shot == "tp-crouchwalk" && speed < .5f)
                errors.Add(shot + ": the remote model did not crouch-walk (Speed " + speed + ").");
            if (shot.StartsWith("tp-crouch") && (!crouched || other.transform.localScale.y > .9f ||
                Mathf.Abs(model.transform.lossyScale.y - 1) > .01f))
                errors.Add(shot + ": crouch not shown, or the model was squashed with the pawn.");
            if (shot.StartsWith("tp-lamp") && (!other.TestLamp.gameObject.activeSelf || LampGap(other) > .02f))
                errors.Add(shot + ": the remote flashlight is hidden or not in the left hand.");
            if ((shot == "tp-search" || shot == "tp-pickup" || shot == "tp-cabinet") && ShowsWork(other, shot) is string wrong)
                errors.Add(shot + ": " + wrong + ".");
        }

        // First person: arms only, riding with the camera (the model's eyes on the lens), and an upright copy under the
        // pawn that only casts the body's shadow.
        private void CheckOwnModel(NetworkPlayer host, Camera camera, string shot)
        {
            var arms = host.Visual;
            var shadow = host.BodyShadow;
            float eyeGap = arms ? Vector3.Distance(arms.Eyes.position, camera.transform.position) : 0;
            if (!arms || !arms.FirstPerson || !arms.Arms.enabled || arms.Body.enabled || arms.transform.IsChildOf(host.transform) ||
                !shadow || !shadow.Body.enabled || shadow.Arms.enabled || !shadow.transform.IsChildOf(host.transform) ||
                shadow.Body.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly)
                errors.Add(shot + ": the first-person arms or the body's shadow are missing or drawn wrong.");
            else if (eyeGap > .01f)
                errors.Add(shot + ": the first-person arms are " + eyeGap + " m off the camera.");
            else if ((shot == "fp-lamp" || shot == "fp-walk") && LampGap(host) > .02f)
                errors.Add(shot + ": the left hand is " + LampGap(host) + " m from the flashlight grip.");
            else if (shot == "fp-reach")
            {
                // The hand closes on the handle along the line of sight (NetworkPlayer.AlongSight).
                var eye = camera.transform.position;
                float aim = Vector3.Angle(host.TestReachSight - eye, host.TestReachGrip - eye);
                float slack = Mathf.Abs(Vector3.Distance(arms.RightHand.position, host.TestReachSight) - NetworkPlayer.ReachShort);
                if (host.TestReachWeight < .9f || aim > 1f || slack > .03f)
                    errors.Add(shot + ": the right hand is not on the line of sight to the drawer handle (weight " +
                        host.TestReachWeight + ", " + aim + "°, " + slack + " m short).");
            }
        }

        private static float LampGap(NetworkPlayer player) => Vector3.Distance(player.Visual.LeftHand.position,
            player.TestLamp.position + player.TestLamp.rotation * NetworkPlayer.LampWrist);

        // Checked and captured in LateUpdate, once the arms, the lamp and the hands are placed for the frame.
        private void Shoot(Camera camera, string shot, System.Action check) => pendingShots.Add((camera, shot, check));

        private void FlushShots()
        {
            foreach (var (camera, shot, check) in pendingShots)
            {
                check();
                CaptureCamera(camera, reportPath + "." + shot + ".png");
                shots.Add(shot);
            }
            pendingShots.Clear();
        }

        // One render through the capture path, thrown away.
        private static void Warm(Camera camera)
        {
            var frame = RenderTexture.GetTemporary(1100, 700, 24, RenderTextureFormat.ARGB32);
            UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera,
                new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination = frame });
            RenderTexture.ReleaseTemporary(frame);
        }

        private void WriteReport(NetworkManager manager, NetworkPlayer[] players, float linger = 5)
        {
            reported = true;
            if (mapCheck && (!sawCrouch || !sawStand || !heardCrouchStep))
                errors.Add("Crouch, stand or quiet footstep not observed.");
            var report = new Report
            {
                lowestHeight = mapCheck ? lowestHeight : 0, finalHeight = finalHeight,
                mapOpened = mapOpened, mapClosed = mapClosed, sawCrouch = sawCrouch,
                sawStand = sawStand, heardCrouchStep = heardCrouchStep,
                server = manager != null && manager.IsServer,
                client = manager != null && manager.IsClient,
                localClient = manager != null ? manager.LocalClientId : 0,
                peakPlayers = players.Length,
                activeCameras = FindObjectsByType<Camera>(FindObjectsSortMode.None).Length,
                errors = errors, shots = shots,
                actor = actor, sawOpen = sawOpen, sawClose = sawClose, exchanged = exchanged,
                jumped = jumped, tired = tired, recovered = recovered, doorClosed = doorClosed
            };
            var local = manager?.LocalClient?.PlayerObject;
            if (hiderCheck)
            {
                var hider = FindFirstObjectByType<NetworkHider>();
                report.hiderObjects = hider ? 1 : 0;
                report.hiderOwner = hider && hider.IsOwner;
                report.transferChecks = report.hiderOwner && nearby != null && blockedTransfer && cooldownHeld &&
                    hider.Current == nearby[2];
                report.sector = expectedSector;
                if (local && local.TryGetComponent<NetworkPlayer>(out var listener))
                {
                    report.rolls = listener.ReceivedRolls;
                    report.sector = listener.LastRollSector;
                }
            }
            if (groundCheck)
            {
                report.keptFull = keptFull;
                report.swapped = swapped;
                report.contested = contested;
                report.groundCount = FindObjectsByType<GroundItem>(FindObjectsSortMode.None).Length;
                if (local)
                {
                    var owner = local.GetComponent<NetworkPlayer>();
                    report.held = owner.TestHeld;
                    report.occupied = owner.TestOccupied;
                }
            }
            if (local != null)
                report.localDistance = Vector3.Distance(localStart, local.transform.position);
            if (spectateCheck)
            {
                var spectator = SpectatorView.Current;
                report.peakPlayers = spectatePeak;
                report.firstTaken = firstTaken;
                report.spectating = spectator;
                report.spectatorRolls = spectator ? spectator.HeardRolls : 0;
                report.spectatorSawGrab = spectatorSawGrab;
                report.watched = watched;
                report.watchSeen = watchSeen;
                report.sawVanish = sawVanish;
                report.sawDrag = sawDrag;
                report.pawnGone = local == null;
            }

            foreach (var player in players)
            {
                report.players.Add(new PlayerSnapshot
                {
                    owner = player.OwnerClientId,
                    position = player.transform.position,
                    serverController = player.GetComponent<CharacterController>().enabled
                });
            }
            File.WriteAllText(reportPath, JsonUtility.ToJson(report, true));
            Debug.Log("[Hako smoke] report " + reportPath);
            // Keep the peer alive long enough for all observers to sample before disconnecting.
            Invoke(nameof(Finish), linger);
        }

        private void Finish()
        {
            Application.Quit(errors.Count == 0 ? 0 : 1);
        }

        // ------------------------------------------------------------------ -hakoRejoinSmoke (RunLocalNetwork.ps1 -Rejoin)
        // Coming back into a match after a lost connection (LocalSession.Rejoin.cs). Rooms, not the quick launches: a
        // dedicated room (-hakoMode dedicated, part "server") or a room this PC hosts (part "host", explorer A as well).
        // The script starts every part as a process of its own and kills them hard; the parts meet through flag files in
        // -hakoRejoinDir, and each writes its CHECK lines to its log and its checks to its -hakoSmoke report.
        //   server     the dedicated room: gives B pliers, sees the seats held, kept, handed back and given up
        //   host, a    explorer A (seat 0, the room's owner): sees B away, back and given up
        //   b          explorer B (seat 1): walks, puts the pliers down and picks them up, and is killed
        //   b2         B started again with the same -hakoInstall: 重新加入对局 (LocalSession.Rejoin, the menu's own call)
        //   b3         B started again after the hold ran out: refused (dialog.rejoinGone)
        //   c          another install while B is away: neither a plain join nor a knock for a seat gets in
        //   g, g2      her player (seat 5), killed with B and back with B2
        // -hakoRejoinHold <s>: the hold the server uses for the expiry step only (GameConfig's for the first one).
        [System.Serializable]
        private sealed class RejoinSnap
        {
            public ulong matchId, client;
            public int character = -1, occupied = -1, held = -1, box = -1;
            public Vector3 position;
        }

        [System.Serializable]
        private sealed class RejoinCheck
        {
            public string id, detail;
            public bool pass;
        }

        [System.Serializable]
        private sealed class RejoinReport
        {
            public string role;
            public List<RejoinCheck> checks = new List<RejoinCheck>();
            public List<string> errors = new List<string>();
        }

        private const string RejoinA = "RjA", RejoinB = "RjB", RejoinG = "RjG", RejoinC = "RjC";
        private string rejoinRole, rejoinDir, rejoinNotice;
        private readonly List<RejoinCheck> rejoinChecks = new List<RejoinCheck>();

        private void BeginRejoin(string role)
        {
            rejoinRole = role;
            rejoinDir = LocalSession.Argument("-hakoRejoinDir");
            if (string.IsNullOrEmpty(rejoinDir)) rejoinDir = Path.GetDirectoryName(reportPath);
            if (deadTyped && !Application.isBatchMode) StartCoroutine(RjHush());
            StartCoroutine(RejoinRun());
        }

        private System.Collections.IEnumerator RejoinRun()
        {
            // -Full loads ten games at once on one PC: give the house longer.
            yield return RjUntil(() => RjSession && RjSession.Ready, rejoinRole.StartsWith("full-") ? 300f : 90f, "the house to load");
            if (!RjSession || !RjSession.Ready) RjCheck(rejoinRole + ".start", false, "the house never loaded");
            else
                switch (rejoinRole)
                {
                    case "server": yield return RejoinServer(); break;
                    case "host":
                    {
                        bool serverDone = false;
                        StartCoroutine(RjThen(RejoinServer(), () => serverDone = true));
                        yield return RejoinExplorerA();
                        yield return RjUntil(() => serverDone, 300f, "the server's part");
                        break;
                    }
                    case "a": yield return RejoinExplorerA(); break;
                    case "b": yield return RejoinFirstB(); break;
                    case "b2": yield return RejoinBackB(); break;
                    case "b3": yield return RejoinLateB(); break;
                    case "c": yield return RejoinIntruder(); break;
                    case "g": yield return RejoinGhost(); break;
                    case "g2": yield return RejoinBackGhost(); break;
                    case "again-server": yield return AgainServer(); break;
                    case "again-host":
                    case "again-a": yield return AgainOwner(); break;
                    case "again-w": yield return AgainWatcher(); break;
                    case "dead-server": yield return DeadServer(); break;
                    case "dead-a": yield return DeadLiving(); break;
                    case "dead-b": yield return DeadVictim(); break;
                    case "dead-g": yield return DeadGhost(); break;
                    case "full-server": yield return FullServer(); break;
                    case "full-a": yield return FullOwner(); break;
                    case "full-p": yield return FullSeat(); break;
                    case "full-x": yield return FullNinth(); break;
                    default: RjCheck("role", false, "unknown -hakoRejoinSmoke " + rejoinRole); break;
                }
            RejoinFinish();
        }

        private static System.Collections.IEnumerator RjThen(System.Collections.IEnumerator run, System.Action done)
        {
            yield return run;
            done();
        }

        // ---- the parts

        // Server (the dedicated room, or the host's room beside explorer A).
        private System.Collections.IEnumerator RejoinServer()
        {
            var session = RjSession;
            if (rejoinRole == "server")
            {
                yield return RjUntil(() => RjSession && RjSession.InRoom && RjManager(RjSession).IsListening, 30f, "the room to open");
                session = RjSession;
                if (!session || !session.InRoom) { RjCheck("a.room", false, "the dedicated room never opened"); yield break; }
                RjSetFlag("server.up");
            }
            var manager = RjManager(session);
            HakoOnna.Rules.LobbyRules.Member b = null;
            yield return RjUntil(() => session.Room != null && session.Room.Started && (b = RjMember(session, RejoinB)) != null &&
                session.PawnOf((long)b.Id), 200f, "the match with B's explorer");
            if (b == null || !session.PawnOf((long)b.Id)) { RjCheck("a.serverMatch", false, "no running match with B's explorer"); yield break; }
            ulong bId = b.Id;
            var g = RjMember(session, RejoinG);
            var bPawn = session.PawnOf((long)bId);
            bool given = bPawn.TestGive(HakoOnna.Rules.ItemKind.Pliers);
            RjCheck("a.serverMatch", given, "match running with " + session.Room.Members.Count + " players (B = player " + bId +
                (g != null ? ", her player = " + g.Id : "") + "); pliers put in B's bag and hand: " + given);
            yield return RjUntil(() => RjFlag("b.ready") && (g == null || RjFlag("g.ready")), 150f, "B and her to be ready");
            var snap = RjReadSnap("b.snap.json");
            if (snap == null) { RjCheck("a.serverB", false, "B never got ready"); yield break; }
            var before = bPawn.transform.position;
            RjCheck("a.serverB", Flat(before - snap.position) < .15f && bPawn.TestOccupied == snap.occupied &&
                bPawn.TestHeld == snap.held && bPawn.TestCharacter == snap.character,
                "the server has B where B's screen has it (" + Flat(before - snap.position).ToString("0.000") + " m), bag " +
                bPawn.TestOccupied + "/" + snap.occupied + ", in hand " + bPawn.TestHeld + "/" + snap.held + ", character " +
                bPawn.TestCharacter + "/" + snap.character);
            var hider = RjAnyHider();
            int hiderBox = hider ? hider.Current : -1;
            double energyReady = session.Rules.Energy;
            float readyAt = Time.realtimeSinceStartup;

            // (b) B and her player killed.
            yield return RjUntil(() => RjFlag("killed"), 90f, "the kill");
            float killedAt = Time.realtimeSinceStartup;
            double energyKilled = session.Rules.Energy;
            yield return RjUntil(() => session.SeatAway(bId, out _) && (g == null || session.SeatAway(g.Id, out _)), 90f, "the seats to be held");
            float detected = Time.realtimeSinceStartup - killedAt;
            session.SeatAway(bId, out float left);
            bPawn = session.PawnOf((long)bId);
            RjCheck("b.serverHolds", session.SeatAway(bId, out _), "B's seat held, noticed " + detected.ToString("0.0") +
                " s after the kill, " + left.ToString("0") + " s to come back (" + session.Room.Members.Count + " members)");
            RjCheck("b.serverPawn", bPawn && bPawn.IsSpawned && bPawn.Away && bPawn.OwnerClientId == NetworkManager.ServerClientId &&
                Flat(bPawn.transform.position - before) < .1f,
                "B's explorer kept: " + (bPawn ? "spawned " + bPawn.IsSpawned + ", Away " + bPawn.Away + ", owner " + bPawn.OwnerClientId +
                ", moved " + Flat(bPawn.transform.position - before).ToString("0.000") + " m" : "GONE"));
            if (g != null)
            {
                hider = RjAnyHider();
                double awayEnergy = session.Rules.Energy;
                yield return new WaitForSecondsRealtime(4f);
                double laterEnergy = session.Rules.Energy;
                RjCheck("g.serverHolds", session.SeatAway(g.Id, out float herLeft) && session.Rules.GhostAway && hider && hider.IsSpawned &&
                    hider.Current == hiderBox && laterEnergy - awayEnergy < .01,
                    "her seat held (" + herLeft.ToString("0") + " s), GhostAway " + session.Rules.GhostAway + ", pawn " +
                    (hider ? "in box " + hider.Current + " (was " + hiderBox + ")" : "GONE") + ", energy " + energyReady.ToString("0.00") +
                    " at ready → " + energyKilled.ToString("0.00") + " at the kill (" + (killedAt - readyAt).ToString("0") + " s) → " +
                    awayEnergy.ToString("0.00") + " away → " + laterEnergy.ToString("0.00") + " 4 s later");
            }
            RjSetFlag("s.away");

            // (e) Another install while the seats are held.
            int members = session.Room.Members.Count;
            yield return RjUntil(() => RjFlag("c.done"), 120f, "the other install");
            bPawn = session.PawnOf((long)bId);
            RjCheck("e.serverKeepsSeat", session.SeatAway(bId, out _) && (g == null || session.SeatAway(g.Id, out _)) &&
                session.Room.Members.Count == members && RjMember(session, RejoinC) == null && !session.Online(bId, out _) &&
                bPawn && bPawn.Away, "after the other install's two knocks: B away " + session.SeatAway(bId, out _) +
                ", members " + session.Room.Members.Count + "/" + members + ", other install in the room " +
                (RjMember(session, RejoinC) != null) + ", B's explorer still waiting " + (bPawn && bPawn.Away));

            // (d) B back.
            ulong bClient = 0;
            yield return RjUntil(() => session.Room.Find(bId) is { Away: false } && session.Online(bId, out bClient) && bClient != bId,
                150f, "B back");
            bPawn = session.PawnOf((long)bId);
            bool back = session.Online(bId, out bClient) && bClient != bId;
            bool playerObject = back && manager.ConnectedClients.TryGetValue(bClient, out var connection) && bPawn &&
                connection.PlayerObject == bPawn.NetworkObject;
            RjCheck("d.serverOwner", back && bPawn && bPawn.OwnerClientId == bClient && bPawn.MatchId == bId && !bPawn.Away &&
                playerObject, "B back on connection " + bClient + " (match number " + bId + "): pawn owner " +
                (bPawn ? bPawn.OwnerClientId + ", MatchId " + bPawn.MatchId + ", Away " + bPawn.Away : "GONE") +
                ", the connection's player object " + playerObject);
            var backAt = bPawn ? bPawn.transform.position : Vector3.zero;
            RjCheck("d.serverStill", bPawn && Flat(backAt - before) < .1f, "the explorer did not move while B was away (" +
                Flat(backAt - before).ToString("0.000") + " m)");
            if (g != null)
            {
                ulong gClient = 0;
                yield return RjUntil(() => session.Room.Find(g.Id) is { Away: false } && session.Online(g.Id, out gClient) && gClient != g.Id,
                    60f, "her back");
                hider = RjAnyHider();
                bool herBack = session.Online(g.Id, out gClient) && gClient != g.Id;
                double backEnergy = session.Rules.Energy;
                yield return new WaitForSecondsRealtime(4f);
                double laterEnergy = session.Rules.Energy;
                RjCheck("g.serverBack", herBack && hider && hider.OwnerClientId == gClient && !session.Rules.GhostAway &&
                    hider.Current == hiderBox && laterEnergy > backEnergy,
                    "her player back on connection " + gClient + ": pawn owner " + (hider ? hider.OwnerClientId + ", box " +
                    hider.Current + " (was " + hiderBox + ")" : "GONE") + ", GhostAway " + session.Rules.GhostAway + ", energy " +
                    backEnergy.ToString("0.00") + " → " + laterEnergy.ToString("0.00") + " 4 s later, phase " + session.Rules.Phase);
            }
            yield return RjUntil(() => RjFlag("b2.moved"), 120f, "B to walk after the rejoin");
            yield return new WaitForSecondsRealtime(.5f);
            var told = RjReadSnap("b2.moved");
            bPawn = session.PawnOf((long)bId);
            float moved = bPawn ? Flat(bPawn.transform.position - backAt) : -1f;
            float agree = bPawn && told != null ? Flat(bPawn.transform.position - told.position) : -1f;
            RjCheck("d.serverSeesMove", moved >= .5f && agree >= 0f && agree < .3f, "B's explorer walked " + moved.ToString("0.00") +
                " m on the server, " + agree.ToString("0.000") + " m from where B's own screen has it; match over " + session.MatchOver);
            RjSetFlag("s.back");

            // (f) The hold runs out.
            yield return RjUntil(() => RjFlag("b2.done"), 120f, "B's checks after the rejoin");
            float hold = float.TryParse(LocalSession.Argument("-hakoRejoinHold"), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out float wanted) && wanted > 0f ? wanted : 15f;
            session.Config.rejoinHoldSeconds = hold;
            RjNote("hold shortened to " + hold + " s for the expiry step (this process only)");
            RjSetFlag("s.short");
            yield return RjUntil(() => RjFlag("killed2"), 60f, "the second kill");
            yield return RjUntil(() => session.SeatAway(bId, out _) || session.Room.Find(bId) == null, 90f, "B away again");
            float awayAgain = Time.realtimeSinceStartup;
            bPawn = session.PawnOf((long)bId);
            var lastAt = bPawn ? bPawn.transform.position : Vector3.zero;
            int groundBefore = RjGroundNear(lastAt, 3f, out _);
            yield return RjUntil(() => session.Room.Find(bId) == null, hold + 30f, "the hold to run out");
            float expiredAfter = Time.realtimeSinceStartup - awayAgain;
            yield return new WaitForSecondsRealtime(1f);
            int near = RjGroundNear(lastAt, 3f, out bool pliers);
            RjCheck("f.serverExpires", session.Room.Find(bId) == null && Mathf.Abs(expiredAfter - hold) < 3f,
                "B's seat given up " + expiredAfter.ToString("0.0") + " s after it was held (hold " + hold + " s)");
            RjCheck("f.serverDrops", !session.PawnOf((long)bId) && session.Rules.FateOf(checked((int)bId)) == HakoOnna.Rules.Fate.Left &&
                near > groundBefore && pliers, "explorer gone " + !session.PawnOf((long)bId) + ", fate " +
                session.Rules.FateOf(checked((int)bId)) + ", things on the floor within 3 m " + groundBefore + " → " + near +
                ", the pliers among them " + pliers);
            RjSetFlag("s.expired");
            yield return RjUntil(() => RjFlag("b3.done"), 120f, "B's late knock");
            RjCheck("f.serverKeepsOut", session.Room.Find(bId) == null && RjMember(session, RejoinB) == null,
                "after the late knock B has no seat (" + session.Room.Members.Count + " members)");
            yield return RjUntil(() => RjFlag("done.flag"), 120f, "the end");
        }

        // Explorer A, the room's owner (a client of the dedicated room, or the host's own player).
        private System.Collections.IEnumerator RejoinExplorerA()
        {
            yield return RjEnterMatch(RejoinA, 0, true);
            var session = RjSession;
            yield return RjUntil(() => RjOwn(session), 40f, "A's explorer");
            var own = RjOwn(session);
            RjCheck("a.explorerA", own && own.IsOwner, "A plays its own explorer in the running match (player " + session.LocalId + ")");
            yield return RjUntil(() => RjFlag("b.ready"), 150f, "B to be ready");
            var b = RjMember(session, RejoinB);
            var snap = RjReadSnap("b.snap.json");
            if (b == null || snap == null) { RjCheck("a.aSeesB", false, "no B in the room"); yield break; }
            ulong bId = b.Id;
            var bPawn = session.PawnOf((long)bId);
            float gap = bPawn ? Flat(bPawn.transform.position - snap.position) : -1f;
            RjCheck("a.aSeesB", bPawn && gap < .2f, "A sees B's explorer where B's screen has it (" + gap.ToString("0.000") + " m)");
            // Her pawn is seen only by its own client (LocalSession.SpawnForSeat); the host is the server and keeps it.
            if (rejoinRole == "a") RjHiddenHere("p.hiddenFromA");

            // (b) After the kill: away on A's teammate column, the explorer where it stood.
            yield return RjUntil(() => RjFlag("killed"), 90f, "the kill");
            yield return RjUntil(() => RjMate(session, bId) is { State: LocalSession.MateState.Away }, 90f, "B shown away");
            var mate = RjMate(session, bId);
            bPawn = session.PawnOf((long)bId);
            gap = bPawn ? Flat(bPawn.transform.position - snap.position) : -1f;
            float left = mate != null ? mate.AwayUntil - Time.unscaledTime : -1f;
            RjCheck("b.aSeesAway", mate is { State: LocalSession.MateState.Away } && left > 0f, "B on A's teammate column: " +
                (mate != null ? mate.State + ", " + left.ToString("0") + " s left" : "no row"));
            RjCheck("b.aSeesPawn", bPawn && gap >= 0f && gap < .15f, "B's explorer still on A's screen: " +
                (bPawn ? gap.ToString("0.000") + " m from where B stood" : "GONE"));
            RjSetFlag("a.away");

            // (d) Back: alive again on the column, and walking.
            yield return RjUntil(() => RjMate(session, bId) is { State: LocalSession.MateState.Alive }, 180f, "B shown back");
            mate = RjMate(session, bId);
            RjCheck("d.aNotAway", mate is { State: LocalSession.MateState.Alive }, "B on A's teammate column after the rejoin: " +
                (mate != null ? mate.State.ToString() : "no row"));
            bPawn = session.PawnOf((long)bId);
            var backAt = bPawn ? bPawn.transform.position : Vector3.zero;
            yield return RjUntil(() => RjFlag("b2.moved"), 120f, "B to walk after the rejoin");
            yield return new WaitForSecondsRealtime(.5f);
            var told = RjReadSnap("b2.moved");
            bPawn = session.PawnOf((long)bId);
            float moved = bPawn ? Flat(bPawn.transform.position - backAt) : -1f;
            float agree = bPawn && told != null ? Flat(bPawn.transform.position - told.position) : -1f;
            RjCheck("d.aSeesMove", moved >= .5f && agree >= 0f && agree < .3f, "B's explorer walked " + moved.ToString("0.00") +
                " m on A's screen, " + agree.ToString("0.000") + " m from where B's own screen has it");
            RjSetFlag("a.back");

            // (f) Given up: gone from the column's living, the things on the floor where B stood.
            yield return RjUntil(() => RjFlag("killed2"), 150f, "the second kill");
            // Her player is back by now (g2.done comes before the second kill).
            if (rejoinRole == "a") RjHiddenHere("p.hiddenFromA2");
            bPawn = session.PawnOf((long)bId);
            var lastAt = bPawn ? bPawn.transform.position : Vector3.zero;
            yield return RjUntil(() => RjMate(session, bId) is not { State: LocalSession.MateState.Alive } and not { State: LocalSession.MateState.Away },
                150f, "B given up");
            yield return RjUntil(() => RjGroundNear(lastAt, 3f, out bool p) > 0 && p, 5f, "the things on the floor");
            mate = RjMate(session, bId);
            int near = RjGroundNear(lastAt, 3f, out bool pliers);
            RjCheck("f.aSeesLeft", mate is { State: LocalSession.MateState.Left } && !session.PawnOf((long)bId),
                "B on A's teammate column: " + (mate != null ? mate.State.ToString() : "no row") + ", explorer gone " +
                !session.PawnOf((long)bId));
            RjCheck("f.aSeesDrop", near > 0 && pliers, near + " things on the floor within 3 m of where B stood, the pliers among them " + pliers);
            RjSetFlag("a.expired");
            yield return RjUntil(() => RjFlag("done.flag"), 150f, "the end");
        }

        // B the first time: into the match, a few steps, the pliers down and up again, the state written; then killed.
        private System.Collections.IEnumerator RejoinFirstB()
        {
            yield return RjEnterMatch(RejoinB, 1, false);
            var session = RjSession;
            yield return RjUntil(() => RjOwn(session), 40f, "B's explorer");
            var pawn = RjOwn(session);
            if (!pawn) { RjCheck("a.explorerB", false, "B has no explorer of its own"); yield break; }
            float walked = 0f;
            yield return RjWalk(pawn, 1.5f, distance => walked = distance);
            RjCheck("a.bWalks", walked >= .5f, "B walked " + walked.ToString("0.00") + " m from the spawn point");
            yield return RjUntil(() => pawn.TestHeld == (int)HakoOnna.Rules.ItemKind.Pliers, 20f, "the server's pliers");
            bool picked = false;
            if (pawn.TestHeld == (int)HakoOnna.Rules.ItemKind.Pliers) yield return RjDropAndTake(pawn, ok => picked = ok);
            RjCheck("a.bPicksUp", picked, "B put the pliers on the floor and picked them up again (owner RPCs)");
            yield return new WaitForSecondsRealtime(1.5f);
            var manager = RjManager(session);
            var snap = new RejoinSnap
            {
                matchId = pawn.MatchId, client = manager.LocalClientId, character = pawn.TestCharacter,
                occupied = pawn.TestOccupied, held = pawn.TestHeld, position = pawn.transform.position
            };
            yield return RjUntil(() => session.RejoinLeft > 0f, 15f, "the remembered match");
            RjCheck("a.bRemembers", session.RejoinLeft > 0f, "B's install remembers the match (" + session.RejoinLeft.ToString("0") +
                " s left by this PC's clock); B: player " + snap.matchId + ", character " + snap.character + ", bag " + snap.occupied +
                ", in hand " + snap.held + ", at " + snap.position.ToString("F2"));
            RjHiddenHere("p.hiddenFromB");
            File.WriteAllText(Path.Combine(rejoinDir, "b.snap.json"), JsonUtility.ToJson(snap));
            RejoinWriteReport();
            RjSetFlag("b.ready");
            yield return RjUntil(() => RjFlag("done.flag"), 900f, "the kill");
        }

        // B again, same install: 重新加入对局 as the menu does it.
        private System.Collections.IEnumerator RejoinBackB()
        {
            var session = RjSession;
            var snap = RjReadSnap("b.snap.json");
            if (snap == null) { RjCheck("d.memory", false, "no b.snap.json"); yield break; }
            float left = session.RejoinLeft;
            RjCheck("d.memory", left > 0f, "started again with the same install id: the main menu would offer 重新加入对局 (" +
                left.ToString("0") + " s left)");
            bool knocked = session.Rejoin();
            RjCheck("d.knock", knocked, "LocalSession.Rejoin(), the menu's 重新加入对局, knocked on the remembered room");
            NetworkPlayer pawn = null;
            yield return RjUntil(() => (session = RjSession) && session.Connected && (pawn = session.PawnOf((long)snap.matchId)) &&
                RjOwn(session) == pawn, 40f, "the explorer handed back");
            session = RjSession;
            var manager = RjManager(session);
            pawn = session ? session.PawnOf((long)snap.matchId) : null;
            if (!session || !session.Connected || !pawn)
            {
                RjCheck("d.owner", false, "not back in the match: connected " + (session && session.Connected) + ", explorer " +
                    (pawn ? "there" : "not there") + ", notice " + (rejoinNotice ?? "none"));
                yield break;
            }
            bool baseOwner = ((NetworkBehaviour)pawn).IsOwner;
            RjCheck("d.owner", pawn.IsOwner && baseOwner && pawn.OwnerClientId == manager.LocalClientId && RjOwn(session) == pawn,
                "B's explorer on the new connection " + manager.LocalClientId + " (was " + snap.client + "): IsOwner " + pawn.IsOwner +
                ", the network's IsOwner " + baseOwner + ", owner " + pawn.OwnerClientId + ", its player object " + (RjOwn(session) == pawn));
            RjCheck("d.matchId", session.LocalId == snap.matchId && pawn.MatchId == snap.matchId,
                "match number " + session.LocalId + " / pawn " + pawn.MatchId + " (was " + snap.matchId + ")");
            RjCheck("d.character", pawn.TestCharacter == snap.character, "character " + pawn.TestCharacter + " (was " + snap.character + ")");
            float gap = Flat(pawn.transform.position - snap.position);
            RjCheck("d.position", gap < .3f && Mathf.Abs(pawn.transform.position.y - snap.position.y) < .3f,
                "back " + gap.ToString("0.000") + " m from where B was killed");
            yield return RjUntil(() => pawn.TestOccupied == snap.occupied && pawn.TestHeld == snap.held, 5f, "the bag");
            RjCheck("d.inventory", pawn.TestOccupied == snap.occupied && pawn.TestHeld == snap.held,
                "bag " + pawn.TestOccupied + " (was " + snap.occupied + "), in hand " + pawn.TestHeld + " (was " + snap.held + ")");
            yield return RjUntil(() => session.Mates.Any(m => m.State == LocalSession.MateState.Alive), 5f, "the teammate column");
            RjCheck("d.match", session.Room != null && session.Room.Started && !session.MatchOver && session.Intro == null &&
                session.Mates.Any(m => m.State == LocalSession.MateState.Alive),
                "the room's match is running (started " + (session.Room != null && session.Room.Started) + ", over " + session.MatchOver +
                "), teammate column " + string.Join(", ", session.Mates.Select(m => m.Client + ":" + m.State)));
            float walked = 0f;
            yield return RjWalk(pawn, 1.5f, distance => walked = distance);
            RjCheck("d.walks", walked >= .5f, "B walks again: " + walked.ToString("0.00") + " m");
            File.WriteAllText(Path.Combine(rejoinDir, "b2.moved"), JsonUtility.ToJson(new RejoinSnap { position = pawn.transform.position }));
            bool picked = false;
            yield return RjDropAndTake(pawn, ok => picked = ok);
            RjCheck("d.picksUp", picked, "B puts the pliers down and picks them up again on the new connection (owner RPCs)");
            yield return RjUntil(() => RjFlag("g2.done"), 30f, "her player back");
            RjHiddenHere("p.hiddenFromB2");
            RejoinWriteReport();
            RjSetFlag("b2.done");
            yield return RjUntil(() => RjFlag("done.flag"), 900f, "the second kill");
        }

        // B a third time, after the hold ran out: refused, and the memory forgotten.
        private System.Collections.IEnumerator RejoinLateB()
        {
            var session = RjSession;
            float left = session.RejoinLeft;
            bool connected = false;
            bool knocked = left > 0f && session.Rejoin();
            // The memory's own time is up already: knock as 重新加入对局 would, on the same address.
            if (!knocked) session.JoinRoom("127.0.0.1", LocalSession.Port, RejoinB, true);
            RjNote("remembered " + left.ToString("0") + " s; " + (knocked ? "LocalSession.Rejoin() knocked" : "knocked with JoinRoom(…, rejoin: true)"));
            yield return RjUntil(() =>
            {
                var now = RjSession;
                connected |= now && now.Connected;
                return rejoinNotice != null && now && now.Ready && !now.InRoom;
            }, 40f, "the answer");
            session = RjSession;
            float after = session ? session.RejoinLeft : -1f;
            RjCheck("f.lateRefused", !connected && rejoinNotice == "dialog.rejoinGone", "the late knock (" +
                (knocked ? "menu path" : "forced") + "): " + (rejoinNotice ?? "no answer") + (connected ? ", but it CONNECTED" : ""));
            RjCheck("f.memoryForgotten", after == 0f, "the main menu no longer offers 重新加入对局 (" + after + " s left)");
            RjSetFlag("b3.done");
        }

        // Another install while B's seat is held: a plain join and a knock for a seat back.
        private System.Collections.IEnumerator RejoinIntruder()
        {
            var session = RjSession;
            bool connected = false;
            System.Func<bool> answered = () =>
            {
                var now = RjSession;
                connected |= now && now.Connected;
                return rejoinNotice != null && now && now.Ready && !now.InRoom;
            };
            session.JoinRoom("127.0.0.1", LocalSession.Port, RejoinC);
            yield return RjUntil(answered, 40f, "the answer to a plain join");
            RjCheck("e.plainJoin", !connected && rejoinNotice == "dialog.started", "another install's plain join: " +
                (rejoinNotice ?? "no answer") + (connected ? ", but it CONNECTED" : ""));
            rejoinNotice = null;
            session = RjSession;
            if (!session) yield break;
            session.JoinRoom("127.0.0.1", LocalSession.Port, RejoinC, true);
            yield return RjUntil(answered, 40f, "the answer to a knock for a seat");
            RjCheck("e.forcedRejoin", !connected && rejoinNotice == "dialog.rejoinGone", "another install asking for a seat back: " +
                (rejoinNotice ?? "no answer") + (connected ? ", but it CONNECTED" : ""));
            RjSetFlag("c.done");
        }

        // Her player the first time: into the match and her box; then killed.
        private System.Collections.IEnumerator RejoinGhost()
        {
            yield return RjEnterMatch(RejoinG, HakoOnna.Rules.LobbyRules.GhostSeat, false);
            var session = RjSession;
            yield return RjUntil(() => RjHider(session) is { } h && h.Current >= 0, 40f, "her pawn");
            var hider = RjHider(session);
            var snap = new RejoinSnap { matchId = session.LocalId, client = RjManager(session).LocalClientId, box = hider ? hider.Current : -1 };
            yield return RjUntil(() => session.RejoinLeft > 0f, 15f, "the remembered match");
            RjCheck("g.in", hider && hider.IsOwner && snap.box >= 0 && session.RejoinLeft > 0f, "her player (player " + snap.matchId +
                ") in box " + snap.box + ", the match remembered " + session.RejoinLeft.ToString("0") + " s");
            File.WriteAllText(Path.Combine(rejoinDir, "g.snap.json"), JsonUtility.ToJson(snap));
            RejoinWriteReport();
            RjSetFlag("g.ready");
            yield return RjUntil(() => RjFlag("done.flag"), 900f, "the kill");
        }

        // Her player again, same install.
        private System.Collections.IEnumerator RejoinBackGhost()
        {
            var session = RjSession;
            var snap = RjReadSnap("g.snap.json");
            float left = session.RejoinLeft;
            bool knocked = left > 0f && session.Rejoin();
            RjCheck("g.knock", knocked, "her player started again: 重新加入对局 offered (" + left.ToString("0") + " s) and knocked");
            yield return RjUntil(() => (session = RjSession) && session.Connected && RjHider(session) is { } h && h.IsOwner, 40f, "her pawn handed back");
            session = RjSession;
            var hider = RjHider(session);
            var manager = RjManager(session);
            bool baseOwner = hider && ((NetworkBehaviour)hider).IsOwner;
            RjCheck("g.back", snap != null && hider && hider.IsOwner && baseOwner && hider.OwnerClientId == manager.LocalClientId &&
                session.LocalId == snap.matchId && hider.Current == snap.box,
                hider ? "her pawn on the new connection " + manager.LocalClientId + " (was " + snap?.client + "): IsOwner " + hider.IsOwner +
                    ", the network's IsOwner " + baseOwner + ", match number " + session.LocalId + " (was " + snap?.matchId + "), box " +
                    hider.Current + " (was " + snap?.box + ")"
                    : "no pawn of hers on this screen (connected " + (session && session.Connected) + ", notice " + (rejoinNotice ?? "none") + ")");
            RejoinWriteReport();
            RjSetFlag("g2.done");
            yield return RjUntil(() => RjFlag("done.flag"), 900f, "the end");
        }

        // ---- shared steps

        // Into the room (or open it, as the host), sit, be ready (the owner starts once everyone is), skip the intro.
        // `startWhen`: the owner also waits for this before starting (-Full: the ninth install answered first).
        private System.Collections.IEnumerator RjEnterMatch(string name, int seat, bool owner, System.Func<bool> startWhen = null)
        {
            var session = RjSession;
            if (rejoinRole == "host" || rejoinRole == "again-host")
            {
                if (!session.HostRoom(name, LocalSession.Port)) { RjCheck("a.lobby", false, "HostRoom refused"); yield break; }
            }
            else session.JoinRoom("127.0.0.1", LocalSession.Port, name);
            yield return RjUntil(() => RjSession is { } s && s.Connected && s.Room?.Find(s.LocalId) != null, 60f, "the room");
            session = RjSession;
            if (!session || !session.Connected || session.Room?.Find(session.LocalId) == null)
            {
                RjCheck("a.lobby", false, name + " never got into the room (notice " + (rejoinNotice ?? "none") + ")");
                yield break;
            }
            if (owner) RjSetFlag("a.joined");
            session.Ask(HakoOnna.Rules.LobbyRules.Ask.Seat, seat);
            yield return RjUntil(() => session.Room.Find(session.LocalId)?.Seat == seat, 15f, "seat " + seat);
            if (!owner) session.Ask(HakoOnna.Rules.LobbyRules.Ask.Ready, 1);
            else
            {
                int players = int.TryParse(LocalSession.Argument("-hakoRejoinPlayers"), out int count) ? count : 3;
                float until = Time.realtimeSinceStartup + (startWhen != null ? 360f : 150f);
                while (session && session.Room != null && !session.Room.Started && Time.realtimeSinceStartup < until)
                {
                    var room = session.Room;
                    if (room.Members.Count >= players && room.Members.All(m => m.Seated && (m.Id == session.LocalId || m.Ready)) &&
                        (startWhen == null || startWhen()))
                    {
                        session.Ask(HakoOnna.Rules.LobbyRules.Ask.Start);
                        yield return new WaitForSecondsRealtime(1f);
                    }
                    else yield return null;
                }
            }
            yield return RjUntil(() => session && session.Room != null && session.Room.Started,
                rejoinRole.StartsWith("full-") ? 400f : 160f, "the match to start");
            bool started = session && session.Room != null && session.Room.Started;
            RjCheck("a.lobby", started, name + " in seat " + seat + " as player " + (session ? session.LocalId.ToString() : "?") +
                ", match started " + started);
            // The gate intro: everyone asks to skip it (it ends 1.8 s after the last one asks).
            yield return RjUntil(() => session && (session.Intro != null || RjOwn(session) || RjHider(session)), 15f, "the intro");
            if (session && session.Intro != null) session.AskSkipIntro();
        }

        // A few steps ahead (or back, or aside if something is in the way), through the owner's input.
        private System.Collections.IEnumerator RjWalk(NetworkPlayer pawn, float seconds, System.Action<float> done)
        {
            var start = pawn.transform.position;
            float facing = pawn.transform.eulerAngles.y;
            foreach (var direction in new[] { Vector2.up, Vector2.down, Vector2.left, Vector2.right })
            {
                float until = Time.realtimeSinceStartup + seconds;
                while (pawn && Time.realtimeSinceStartup < until)
                {
                    pawn.SupplyTestInput(direction, facing, false);
                    yield return null;
                }
                yield return new WaitForSecondsRealtime(.8f);
                if (!pawn || Flat(pawn.transform.position - start) >= .5f) break;
            }
            done(pawn ? Flat(pawn.transform.position - start) : 0f);
        }

        // What is in hand down on the floor in front, then picked up again (turning until there is room to put it down).
        private System.Collections.IEnumerator RjDropAndTake(NetworkPlayer pawn, System.Action<bool> done)
        {
            int kind = pawn.TestHeld;
            float facing = pawn.transform.eulerAngles.y;
            GroundItem item = null;
            for (int turn = 0; turn < 4 && !item && pawn; turn++)
            {
                float yaw = facing + 90f * turn;
                float until = Time.realtimeSinceStartup + .6f;
                while (pawn && Time.realtimeSinceStartup < until)
                {
                    pawn.TestLook(0f, yaw);
                    pawn.SupplyTestInput(Vector2.zero, yaw, false);
                    yield return null;
                }
                if (!pawn) break;
                var known = new HashSet<ulong>(FindObjectsByType<GroundItem>(FindObjectsSortMode.None).Select(g => g.NetworkObjectId));
                pawn.DropGroundRpc();
                float wait = Time.realtimeSinceStartup + 2f;
                while (!item && Time.realtimeSinceStartup < wait)
                {
                    item = FindObjectsByType<GroundItem>(FindObjectsSortMode.None).FirstOrDefault(g => g.IsSpawned &&
                        !known.Contains(g.NetworkObjectId) && (int)g.Kind.Value == kind);
                    yield return null;
                }
            }
            if (!item || !pawn)
            {
                RjNote("nothing was put down (in hand " + kind + ")");
                done(false);
                yield break;
            }
            yield return new WaitForSecondsRealtime(.6f);
            var eye = pawn.transform.position + Vector3.up * pawn.Config.EyeHeight;
            var shape = item.GetComponentInChildren<Collider>();
            var target = shape ? shape.bounds.center : item.transform.position + Vector3.up * .05f;
            ulong id = item.NetworkObjectId;
            pawn.TakeGroundRpc(id, (target - eye).normalized);
            yield return RjUntil(() => pawn && pawn.TestHeld == kind && (!item || !item.IsSpawned), 5f, "the pickup");
            done(pawn && pawn.TestHeld == kind && (!item || !item.IsSpawned));
        }

        private System.Collections.IEnumerator RjUntil(System.Func<bool> done, float seconds, string what)
        {
            float until = Time.realtimeSinceStartup + seconds;
            while (true)
            {
                var notice = LocalSession.TakeNotice();
                if (notice != null)
                {
                    rejoinNotice = notice;
                    RjNote("the menu would say " + notice);
                }
                bool ok = false;
                try { ok = done(); }
                catch (System.Exception problem) { RjNote("while waiting for " + what + ": " + problem.GetType().Name + " " + problem.Message); }
                if (ok) yield break;
                if (Time.realtimeSinceStartup >= until)
                {
                    RjNote("timed out after " + seconds + " s waiting for " + what);
                    yield break;
                }
                yield return null;
            }
        }

        // ------------------------------------------------------------------ -Again (RunLocalNetwork.ps1 -Again)
        // Back to the room after the match (point 26 of the second playtest, LocalSession.Again.cs), and the watch seats.
        //   again-server   the dedicated room: the watcher has no pawn and is a spectator; both ask, the room opens again
        //                  well before AgainSeconds, and both come back to the seats they had
        //   again-host     explorer A hosting the room (-Mode host), or again-a in the dedicated room: seat 0, ends the
        //                  match (TestEnd "Kill"), asks 返回房间, comes back to seat 0 and starts the next match
        //   again-w        the watcher (LobbyRules.FirstWatchSeat): watches A without a pawn of its own, asks, comes back
        //                  to the watch seat and watches the next match too
        // Batch mode has no menu, so each part does what GameMenu.HouseReady does once the house is loaded again
        // (ComeBackNow).
        private const string AgainA = "AgA", AgainW = "AgW";

        private System.Collections.IEnumerator AgainServer()
        {
            yield return RjUntil(() => RjSession && RjSession.InRoom && RjManager(RjSession).IsListening, 30f, "the room to open");
            var session = RjSession;
            if (!session || !session.InRoom) { RjCheck("again.serverRoom", false, "the dedicated room never opened"); yield break; }
            RjSetFlag("server.up");
            HakoOnna.Rules.LobbyRules.Member a = null, w = null;
            yield return RjUntil(() => session.Room != null && session.Room.Started && (a = RjMember(session, AgainA)) != null &&
                (w = RjMember(session, AgainW)) != null && session.PawnOf((long)a.Id), 200f, "the match with A and the watcher");
            if (a == null || w == null || !session.Room.Started) { RjCheck("again.serverMatch", false, "no match with A and the watcher"); yield break; }
            yield return RjUntil(() => session.Spectating(w.Id), 10f, "the watcher among the spectators");
            bool noPawn = !session.PawnOf((long)w.Id) && FindObjectsByType<NetworkPlayer>(FindObjectsSortMode.None).Count(p => p.IsSpawned) == 1;
            RjCheck("again.serverMatch", a.Seat == 0 && w.Seat == HakoOnna.Rules.LobbyRules.FirstWatchSeat && noPawn &&
                session.Spectating(w.Id) && session.Room.ExplorerCount == 1,
                "A on seat " + a.Seat + ", the watcher on seat " + w.Seat + ", explorers " + session.Room.ExplorerCount +
                ", pawns " + FindObjectsByType<NetworkPlayer>(FindObjectsSortMode.None).Count(p => p.IsSpawned) +
                ", the watcher a spectator " + session.Spectating(w.Id) + ", the watcher's pawn " + (bool)session.PawnOf((long)w.Id));
            yield return RjUntil(() => session.MatchOver, 150f, "the match to end");
            float overAt = Time.realtimeSinceStartup;
            RjCheck("again.serverOver", session.MatchOver, "the match over " + session.MatchOver);
            yield return RjUntil(() => RjSession && RjSession != session && RjSession.InRoom && RjManager(RjSession).IsListening,
                LocalSession.AgainSeconds + 60f, "the room to open again");
            var again = RjSession;
            float reopened = Time.realtimeSinceStartup - overAt;
            RjCheck("again.serverReopened", again && again != session && again.InRoom && reopened < LocalSession.AgainSeconds - 10f,
                "the room opened again " + reopened.ToString("0.0") + " s after the ending (everyone asked; the clock alone is " +
                LocalSession.AgainSeconds + " s)");
            if (!again || again == session) yield break;
            yield return RjUntil(() => again.Room != null && RjMember(again, AgainA)?.Seat == 0 &&
                RjMember(again, AgainW)?.Seat == HakoOnna.Rules.LobbyRules.FirstWatchSeat, 120f, "both back on their seats");
            var a2 = RjMember(again, AgainA);
            var w2 = RjMember(again, AgainW);
            RjCheck("again.serverSeats", a2?.Seat == 0 && w2?.Seat == HakoOnna.Rules.LobbyRules.FirstWatchSeat && !again.Room.Started &&
                again.Room.Owner == a2.Id, "back in the room: A on seat " + (a2?.Seat.ToString() ?? "-") + ", the watcher on seat " +
                (w2?.Seat.ToString() ?? "-") + ", started " + again.Room.Started + ", owner " + (a2 != null && again.Room.Owner == a2.Id ? "A" : "not A") +
                ", members " + again.Room.Members.Count);
            yield return RjUntil(() => again.Room.Started, 120f, "the next match");
            RjCheck("again.serverNext", again.Room.Started, "the next match started " + again.Room.Started);
            RjSetFlag("s.done");
        }

        private System.Collections.IEnumerator AgainOwner()
        {
            yield return RjEnterMatch(AgainA, 0, true);
            var session = RjSession;
            if (!session || session.Room == null || !session.Room.Started) yield break;
            yield return RjUntil(() => RjOwn(session), 60f, "A's explorer");
            yield return RjUntil(() => RjFlag("w.watching"), 120f, "the watcher to watch");
            var own = RjOwn(session);
            if (!own) { RjCheck("again.aEnd", false, "A has no explorer"); yield break; }
            own.TestEnd("Kill");
            yield return RjUntil(() => session.MatchOver, 60f, "the ending");
            RjCheck("again.aEnd", session.MatchOver, "the match over on A's screen " + session.MatchOver);
            yield return AgainAsk(session, "a");
            var again = RjSession;
            if (!again || again == session) yield break;
            yield return AgainSeat(again, 0, "a");
            yield return RjUntil(() => again.Room != null && again.Room.Members.Count >= 2 &&
                again.Room.Members.All(m => m.Seated && (m.Id == again.LocalId || m.Ready)), 120f, "the watcher seated and ready");
            again.Ask(HakoOnna.Rules.LobbyRules.Ask.Start);
            yield return RjUntil(() => again.Room != null && again.Room.Started, 30f, "the next match");
            RjCheck("again.aNext", again.Room != null && again.Room.Started, "A started the next match: " + (again.Room?.Started ?? false));
            yield return RjUntil(() => again.Intro != null || RjOwn(again), 15f, "the intro");
            if (again.Intro != null) again.AskSkipIntro();
            yield return RjUntil(() => RjFlag("w.done"), 120f, "the watcher's last checks");
            RjSetFlag("a.done");
        }

        private System.Collections.IEnumerator AgainWatcher()
        {
            yield return RjEnterMatch(AgainW, HakoOnna.Rules.LobbyRules.FirstWatchSeat, false);
            var session = RjSession;
            if (!session || session.Room == null || !session.Room.Started) yield break;
            yield return RjUntil(() => SpectatorView.Current, 120f, "the watcher's view");
            RjCheck("again.wWatches", SpectatorView.Current && !RjOwn(session) && !RjHider(session) && session.Watcher,
                "watching " + (bool)SpectatorView.Current + ", own explorer " + (bool)RjOwn(session) + ", her pawn " +
                (bool)RjHider(session) + ", on a watch seat " + session.Watcher);
            // The connection lost while watching (the user, 2026-12-05: “重启游戏无法回到加入房间继续观战”): the seat is
            // held to watch, the memory offers the way back, and 重新加入对局 goes straight into watching again.
            yield return RjUntil(() => session.RejoinLeft > 0f && session.RejoinWatching, 15f, "the remembered match to watch");
            RjCheck("again.wRemembers", session.RejoinLeft > 0f && session.RejoinWatching,
                "the watcher's install remembers the match as one it watches (" + session.RejoinLeft.ToString("0") + " s)");
            RjManager(session).Shutdown();
            yield return RjUntil(() => RjSession && RjSession != session && RjSession.Ready, 60f, "the house after the lost connection");
            var back = RjSession;
            bool knocked = back && back != session && back.RejoinWatching && back.Rejoin();
            RjCheck("again.wKnock", knocked, "重新加入对局 knocked on the room to watch: " + knocked);
            yield return RjUntil(() => (back = RjSession) && back.Connected && SpectatorView.Current && back.Watcher, 40f, "watching again");
            RjCheck("again.wBackToWatch", back && back.Connected && SpectatorView.Current && back.Watcher && !RjOwn(back),
                "back in the match and watching: connected " + (back && back.Connected) + ", watching " + (bool)SpectatorView.Current +
                ", on the watch seat " + (back && back.Watcher));
            session = back;
            RjSetFlag("w.watching");
            yield return RjUntil(() => session.MatchOver, 120f, "the ending");
            RjCheck("again.wEnd", session.MatchOver, "the match over on the watcher's screen " + session.MatchOver);
            yield return AgainAsk(session, "w");
            var again = RjSession;
            if (!again || again == session) yield break;
            yield return AgainSeat(again, HakoOnna.Rules.LobbyRules.FirstWatchSeat, "w");
            again.Ask(HakoOnna.Rules.LobbyRules.Ask.Ready, 1);
            yield return RjUntil(() => again.Room != null && again.Room.Started, 120f, "the next match");
            yield return RjUntil(() => again.Intro != null || SpectatorView.Current, 15f, "the intro");
            if (again.Intro != null) again.AskSkipIntro();
            yield return RjUntil(() => SpectatorView.Current, 120f, "the watcher's view again");
            RjCheck("again.wNext", again.Room != null && again.Room.Started && SpectatorView.Current && !RjOwn(again),
                "the next match started " + (again.Room?.Started ?? false) + ", watching again " + (bool)SpectatorView.Current);
            RjSetFlag("w.done");
        }

        // The results page's 返回房间 (BackToRoom), then the reload and what the menu does after it. Since 2026-12-05 the
        // first ask opens the room again at once: A asks after 2 s and goes; the watcher, asking 10 s in, has kept its
        // results with the room already open again (RoomOpenAgain) and goes the moment it asks.
        private System.Collections.IEnumerator AgainAsk(LocalSession session, string who)
        {
            yield return new WaitForSecondsRealtime(who == "w" ? 10f : 2f);
            if (who == "w")
                RjCheck("again.wKeptResults", session && !session.Leaving && session.MatchOver && session.RoomOpenAgain,
                    "the room opened again by A's ask while the watcher still read the results: kept " +
                    (session && !session.Leaving) + ", told the room is open " + (session && session.RoomOpenAgain));
            session.BackToRoom();
            yield return RjUntil(() => session.Room?.Find(session.LocalId)?.Back == true || RjSession != session, 15f, "the ask");
            RjCheck("again." + who + "Asked", session.Room?.Find(session.LocalId)?.Back == true || RjSession != session,
                "返回房间 asked");
            RjSetFlag(who + ".asked");
            yield return RjUntil(() => RjSession && RjSession != session && RjSession.Ready, LocalSession.AgainSeconds + 60f, "the house again");
            var again = RjSession;
            bool going = again && again != session && again.ComeBackNow(out _);
            RjCheck("again." + who + "ComeBack", going, "the house loaded again and the session is on its way back to the room: " + going);
        }

        private System.Collections.IEnumerator AgainSeat(LocalSession again, int seat, string who)
        {
            yield return RjUntil(() => again && again.Connected && again.Room?.Find(again.LocalId)?.Seat == seat, 120f, "seat " + seat + " again");
            int now = again && again.Room?.Find(again.LocalId) is { } self ? self.Seat : -99;
            RjCheck("again." + who + "Seat", now == seat, "back in the room on seat " + now + " (had " + seat + ")" +
                (rejoinNotice != null ? ", the menu said " + rejoinNotice : ""));
        }


        // ------------------------------------------------------------------ -Full (RunLocalNetwork.ps1 -Full)
        // A full room (the user, 2026-12-08: “上限改成8人 但是观战的不能发亡语”): a dedicated room with the five
        // explorers, her player and both watchers, eight connections, and a ninth install turned away.
        //   full-server  the room: eight members, Full, the ninth kept out; once the match runs, the five explorers'
        //                pawns, her pawn, both watchers spectators without pawns; then waits for everyone's checks
        //   full-a       explorer A (seat 0, the owner): starts once all eight sit and the ninth has had its answer
        //   full-p       one more seat (-hakoFullSeat 1–7): 1–4 explorers, 5 her player, 6–7 the watchers
        //   full-x       the ninth: asks the room list how full the room is, then a plain join, refused (dialog.full)
        private const string FullPrefix = "Fu", FullNinthName = "FuX";

        private System.Collections.IEnumerator FullServer()
        {
            yield return RjUntil(() => RjSession && RjSession.InRoom && RjManager(RjSession).IsListening, 30f, "the room to open");
            var session = RjSession;
            if (!session || !session.InRoom) { RjCheck("full.serverRoom", false, "the dedicated room never opened"); yield break; }
            RjSetFlag("server.up");
            int capacity = HakoOnna.Rules.LobbyRules.Capacity;
            yield return RjUntil(() => session.Room != null && session.Room.Members.Count >= capacity &&
                session.Room.Members.All(m => m.Seated), 420f, "all eight seated");
            var room = session.Room;
            int members = room?.Members.Count ?? 0;
            RjCheck("full.serverEight", capacity == 8 && members == 8 && room.Members.All(m => m.Seated) &&
                room.CanJoin() == HakoOnna.Rules.LobbyRules.JoinCheck.Full,
                members + " in the room (capacity " + capacity + "), seats " +
                string.Join(",", room != null ? room.Members.Select(m => m.Seat.ToString()) : new string[0]) + ", CanJoin " + room?.CanJoin());
            RjSetFlag("s.eight");
            yield return RjUntil(() => RjFlag("x.done"), 180f, "the ninth's answer");
            RjCheck("full.serverNinthOut", room.Members.Count == 8 && RjMember(session, FullNinthName) == null,
                "after the ninth's join: " + room.Members.Count + " in the room, the ninth among them " + (RjMember(session, FullNinthName) != null));
            yield return RjUntil(() => room.Started, 120f, "the match");
            var explorers = room.Members.Where(m => m.IsExplorer).ToArray();
            var watchers = room.Members.Where(m => m.IsWatcher).ToArray();
            yield return RjUntil(() => explorers.All(m => session.PawnOf((long)m.Id)) && RjAnyHider() &&
                watchers.All(m => session.Spectating(m.Id)), 90f, "every pawn and both watchers");
            int pawns = FindObjectsByType<NetworkPlayer>(FindObjectsSortMode.None).Count(p => p.IsSpawned);
            RjCheck("full.serverMatch", room.Started && explorers.Length == 5 && explorers.All(m => session.PawnOf((long)m.Id)) &&
                pawns == 5 && RjAnyHider() && watchers.Length == 2 && watchers.All(m => session.Spectating(m.Id) && !session.PawnOf((long)m.Id)),
                "match running: explorers " + explorers.Length + ", explorer pawns " + pawns + ", her pawn " + (bool)RjAnyHider() +
                ", watchers " + watchers.Length + " spectating " + watchers.Count(m => session.Spectating(m.Id)) +
                ", connections " + RjManager(session).ConnectedClientsIds.Count);
            var names = Enumerable.Range(0, HakoOnna.Rules.LobbyRules.SeatCount).Select(seat => "p" + seat + ".done").ToArray();
            yield return RjUntil(() => names.All(RjFlag), 240f, "everyone's checks");
            RjCheck("full.serverAllDone", names.All(RjFlag), "every seat's checks written: " + names.Count(RjFlag) + "/" + names.Length +
                ", connections still " + RjManager(session).ConnectedClientsIds.Count);
            RjSetFlag("s.done");
        }

        private System.Collections.IEnumerator FullOwner()
        {
            yield return RjEnterMatch(FullPrefix + "0", 0, true, () => RjFlag("x.done"));
            yield return FullPlayer(0);
        }

        private System.Collections.IEnumerator FullSeat()
        {
            int seat = int.TryParse(LocalSession.Argument("-hakoFullSeat"), out int given) ? given : -1;
            if (seat < 1 || seat >= HakoOnna.Rules.LobbyRules.SeatCount)
            {
                RjCheck("full.seat", false, "-hakoFullSeat must be 1 to " + (HakoOnna.Rules.LobbyRules.SeatCount - 1));
                yield break;
            }
            yield return RjEnterMatch(FullPrefix + seat, seat, false);
            yield return FullPlayer(seat);
        }

        // Each seat once the match runs: an explorer has its own pawn, sees the five and walks; her player has her pawn
        // in a box; a watcher watches without a pawn and may not write last words.
        private System.Collections.IEnumerator FullPlayer(int seat)
        {
            var session = RjSession;
            string id = "full.p" + seat;
            if (!session || session.Room == null || !session.Room.Started) { RjSetFlag("p" + seat + ".done"); yield break; }
            if (seat < HakoOnna.Rules.LobbyRules.ExplorerSeats)
            {
                yield return RjUntil(() => RjOwn(session) && FindObjectsByType<NetworkPlayer>(FindObjectsSortMode.None).Count(p => p.IsSpawned) >= 5,
                    90f, "own explorer and the other four");
                var own = RjOwn(session);
                int seen = FindObjectsByType<NetworkPlayer>(FindObjectsSortMode.None).Count(p => p.IsSpawned);
                float moved = 0f;
                if (own) yield return RjWalk(own, 1f, metres => moved = metres);
                RjCheck(id, own && seen == 5 && moved >= .3f, "explorer on seat " + seat + ": own pawn " + (bool)own + ", explorers seen " + seen +
                    ", walked " + moved.ToString("0.00") + " m");
            }
            else if (seat == HakoOnna.Rules.LobbyRules.GhostSeat)
            {
                yield return RjUntil(() => RjHider(session) is { } h && h.Current >= 0, 90f, "her pawn");
                var hider = RjHider(session);
                RjCheck(id, hider && hider.IsOwner && hider.Current >= 0, "her player: pawn " + (bool)hider + (hider ? " in box " + hider.Current : ""));
            }
            else
            {
                yield return RjUntil(() => SpectatorView.Current && SpectatorView.Current.Target, 120f, "the watcher's view");
                var view = SpectatorView.Current;
                RjCheck(id, view && view.Target && !view.Dead && session.Watcher && !RjOwn(session) && !RjHider(session) && !session.MayWriteLastWords,
                    "watcher on seat " + seat + ": watching " + (bool)view + ", one of the dead " + (view && view.Dead) + ", on a watch seat " +
                    session.Watcher + ", own pawn " + (bool)RjOwn(session) + ", may write last words " + session.MayWriteLastWords);
            }
            RjSetFlag("p" + seat + ".done");
            yield return RjUntil(() => RjFlag("s.done"), 300f, "the server's last checks");
        }

        // The ninth install: the room list's answer for the full room, then a plain join, refused.
        private System.Collections.IEnumerator FullNinth()
        {
            yield return RjUntil(() => RjFlag("s.eight"), 420f, "the room to be full");
            if (!RjFlag("s.eight")) { RjCheck("full.xRefused", false, "the room never filled"); RjSetFlag("x.done"); yield break; }
            HakoOnna.Rules.RoomStatus.Info status = default;
            bool heard = false;
            using (var socket = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Dgram,
                       System.Net.Sockets.ProtocolType.Udp))
            {
                socket.ReceiveTimeout = 2000;
                var room = new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, LocalSession.Port + HakoOnna.Rules.RoomStatus.StatusOffset);
                var buffer = new byte[HakoOnna.Rules.RoomStatus.PacketSize * 2];
                for (int tries = 0; tries < 3 && !heard; tries++)
                {
                    try
                    {
                        socket.SendTo(HakoOnna.Rules.RoomStatus.Request(HakoOnna.Rules.RoomStatus.Kind.Query, 4821), room);
                        int length = socket.Receive(buffer);
                        heard = HakoOnna.Rules.RoomStatus.TryReadReply(buffer, length, out _, out status);
                    }
                    catch (System.Net.Sockets.SocketException) { }
                }
            }
            RjCheck("full.xListed", heard && status.Players == 8 && status.Full,
                heard ? "the room list hears " + status.Players + " players, full " + status.Full : "no answer from the room's status port");
            var session = RjSession;
            bool connected = false;
            session.JoinRoom("127.0.0.1", LocalSession.Port, FullNinthName);
            yield return RjUntil(() =>
            {
                var now = RjSession;
                connected |= now && now.Connected;
                return rejoinNotice != null && now && now.Ready && !now.InRoom;
            }, 60f, "the answer to the join");
            RjCheck("full.xRefused", !connected && rejoinNotice == "dialog.full",
                "the ninth's join: " + (rejoinNotice ?? "no answer") + (connected ? ", but it CONNECTED" : ""));
            RjSetFlag("x.done");
        }


        // ------------------------------------------------------------------ -Dead (RunLocalNetwork.ps1 -Dead)
        // The dead and her (the user, 2026-12-05): last words (亡语), the dead talking with her, and on the way two
        // things of the same round, crouching by her container and picking things up near the aim. A dedicated room
        // with explorer A (seat 0, the owner), explorer B (seat 1) and her player (GhostSeat).
        //   dead-server  gives A pliers; stands B in front of her container and measures her energy with B standing,
        //                then crouched (proximity × ProximityCrouchFactor); gives B a box key if that container is
        //                locked; sees B taken and watching A
        //   dead-a       puts the pliers down and picks them up aiming 0.25 m beside them (taken), 0.8 m beside (not),
        //                and straight at them; reads B's last words; hears no voice at all from the dead or her
        //   dead-b       crouches when told; unlocks and opens her container and is taken; watches A; writes last
        //                words (one, one too soon, one too long); talks with the check's tone and hears hers
        //   dead-g       her: reads no last words; talks with the tone and hears B's
        private const string DeadA = "DdA", DeadB = "DdB", DeadG = "DdG";
        // Typed in B's window by the Windows keyboard (-Typed): Chinese, with a full-width comma.
        private const string DeadTyped = "快跑，她在二楼";
        private static readonly string[] DeadTypedMore = { "别开那个箱子", "她就在你身后" };
        private const string DeadWords = "这是亡语测试", DeadTooSoon = "太快的第二句", DeadTooLong = "一二三四五六七八九十一二三四五六七八九十一二三四五六七八九十";

        [System.Serializable]
        private sealed class DeadSpot
        {
            public int box = -1;
            public bool locked;
            public Vector3 position;
            public float facing;
        }

        private System.Collections.IEnumerator DeadServer()
        {
            yield return RjUntil(() => RjSession && RjSession.InRoom && RjManager(RjSession).IsListening, 30f, "the room to open");
            var session = RjSession;
            if (!session || !session.InRoom) { RjCheck("dead.serverRoom", false, "the dedicated room never opened"); yield break; }
            RjSetFlag("server.up");
            HakoOnna.Rules.LobbyRules.Member a = null, b = null, g = null;
            yield return RjUntil(() => session.Room != null && session.Room.Started && (a = RjMember(session, DeadA)) != null &&
                (b = RjMember(session, DeadB)) != null && (g = RjMember(session, DeadG)) != null && session.PawnOf((long)a.Id) &&
                session.PawnOf((long)b.Id) && RjAnyHider() is { } h && h.Current >= 0 && session.Intro == null, 200f,
                "the match with A, B and her");
            var hider = RjAnyHider();
            if (a == null || b == null || g == null || !hider || hider.Current < 0)
            {
                RjCheck("dead.serverMatch", false, "no match with A, B and her");
                yield break;
            }
            var aPawn = session.PawnOf((long)a.Id);
            var bPawn = session.PawnOf((long)b.Id);
            bool given = aPawn.TestGive(HakoOnna.Rules.ItemKind.Pliers);
            int box = hider.Current;
            bool locked = session.Rules.IsLocked(box);
            bool key = !locked || bPawn.TestGive(HakoOnna.Rules.ItemKind.BoxKey);
            var marker = session.Containers[box].transform.parent.Find("InteractPoint");
            var at = marker ? marker.position + marker.forward * .22f : session.Containers[box].transform.position;
            float facing = marker ? Quaternion.LookRotation(-marker.forward).eulerAngles.y : 0f;
            bPawn.TestStandAt(at, facing);
            RjCheck("dead.serverMatch", given && key && marker, "match with A (" + a.Id + "), B (" + b.Id + ") and her (" + g.Id +
                ") in box " + box + " (" + session.Containers[box].transform.parent.name + (locked ? ", locked: B gets a box key" : "") +
                "); pliers for A " + given + "; B stood at its front");
            File.WriteAllText(Path.Combine(rejoinDir, "s.spot.json"), JsonUtility.ToJson(new DeadSpot
            {
                box = box, locked = locked, position = bPawn.transform.position, facing = facing
            }));
            RjSetFlag("s.placed");

            // Her energy beside her container: B standing, then crouched. Time adds the same to both.
            yield return RjUntil(() => RjFlag("b.standing"), 60f, "B to stand still at the box");
            yield return new WaitForSecondsRealtime(.5f);
            double standing = 0, crouched = 0;
            yield return DeadEnergy(session, 4f, rate => standing = rate);
            RjSetFlag("s.stood");
            yield return RjUntil(() => RjFlag("b.crouched"), 20f, "B to crouch");
            yield return new WaitForSecondsRealtime(.5f);
            bPawn = session.PawnOf((long)b.Id);
            bool down = bPawn && bPawn.IsCrouched;
            yield return DeadEnergy(session, 4f, rate => crouched = rate);
            RjSetFlag("s.crouchMeasured");
            var hunt = session.Rules.Hunt;
            double lost = standing - crouched, expected = hunt.ProximityPerSecond * (1.0 - hunt.ProximityCrouchFactor);
            RjCheck("dead.crouchEnergy", down && standing > crouched && System.Math.Abs(lost - expected) < .05,
                "her energy beside her box: " + standing.ToString("0.000") + "/s with B standing, " + crouched.ToString("0.000") +
                "/s with B crouched (crouched on the server " + down + "); " + lost.ToString("0.000") + "/s less, expected " +
                expected.ToString("0.000") + " (proximity " + hunt.ProximityPerSecond + " × " + (1.0 - hunt.ProximityCrouchFactor) + ")");

            yield return RjUntil(() => session.Rules.FateOf(checked((int)b.Id)) == HakoOnna.Rules.Fate.Taken, 90f, "B to be taken");
            yield return RjUntil(() => session.Spectating(b.Id), 15f, "B among the spectators");
            // B's screen picks whom it watches and tells the server: a moment after the fate.
            yield return RjUntil(() => { var on = session.PawnOf((long)a.Id); return on && session.SpectatorsOf(on).Contains(b.Id); },
                15f, "B to watch A on the server");
            aPawn = session.PawnOf((long)a.Id);
            bool watchesA = aPawn && session.SpectatorsOf(aPawn).Contains(b.Id);
            RjCheck("dead.serverTaken", session.Rules.FateOf(checked((int)b.Id)) == HakoOnna.Rules.Fate.Taken && watchesA,
                "B taken at her box (" + session.Rules.FateOf(checked((int)b.Id)) + "), watching A on the server " + watchesA);
            RjSetFlag("s.taken");
            yield return RjUntil(() => RjFlag("a.done") && RjFlag("b.done") && RjFlag("g.done"), 240f, "everyone's checks");
            RjSetFlag("s.done");
        }

        // Server: her energy's rise per second over `seconds` (nothing else may feed it meanwhile).
        private static System.Collections.IEnumerator DeadEnergy(LocalSession session, float seconds, System.Action<double> done)
        {
            session.Rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            double from = session.Rules.Energy;
            float start = Time.realtimeSinceStartup;
            yield return new WaitForSecondsRealtime(seconds);
            session.Rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            done((session.Rules.Energy - from) / (Time.realtimeSinceStartup - start));
        }

        private System.Collections.IEnumerator DeadLiving()
        {
            yield return RjEnterMatch(DeadA, 0, true);
            var session = RjSession;
            if (!session || session.Room == null || !session.Room.Started) yield break;
            yield return RjUntil(() => RjOwn(session), 60f, "A's explorer");
            var pawn = RjOwn(session);
            if (!pawn) { RjCheck("dead.aPawn", false, "A has no explorer"); yield break; }
            yield return RjUntil(() => pawn.TestHeld == (int)HakoOnna.Rules.ItemKind.Pliers, 60f, "the server's pliers");
            int before = LocalSession.LastWordsHeard;
            // Nothing of A's may reach her ears while the server weighs B's crouch.
            yield return RjUntil(() => RjFlag("s.crouchMeasured"), 200f, "the crouch measure");

            // Picking up near the aim (the user, 2026-12-05: “指针在物品附近就可以”): 0.25 m beside, 0.8 m beside, straight.
            GroundItem item = null;
            yield return DeadDrop(pawn, dropped => item = dropped);
            bool near = false;
            if (item) yield return DeadTake(pawn, item, .25f, 5f, ok => near = ok);
            RjCheck("ground.nearAim", near, "the pliers picked up with the aim 0.25 m beside them: " + near);
            item = null;
            if (near) yield return DeadDrop(pawn, dropped => item = dropped);
            bool far = true;
            if (item) yield return DeadTake(pawn, item, .8f, 2f, ok => far = ok);
            RjCheck("ground.farAim", item && !far, "the aim 0.8 m beside them took nothing: " + (item ? (!far).ToString() : "nothing put down"));
            bool straight = false;
            if (item) yield return DeadTake(pawn, item, 0f, 5f, ok => straight = ok);
            RjCheck("ground.straightAim", straight, "picked up aiming straight at them: " + straight);

            // B's last words on A's screen.
            yield return RjUntil(() => RjFlag("s.taken"), 200f, "B to be taken");
            yield return RjUntil(() => RjFlag("b.lw1"), 60f, "B's first line");
            yield return RjUntil(() => LocalSession.LastWordsHeard > before, 5f, "the line");
            RjCheck("lastWords.toLiving", LocalSession.LastWordsHeard == before + 1 && LocalSession.LastWordsLast == DeadWords,
                "the watched explorer got " + (LocalSession.LastWordsHeard - before) + " line(s): \"" + LocalSession.LastWordsLast + "\"");
            RjSetFlag("a.lw1");
            yield return RjUntil(() => RjFlag("b.lw2"), 30f, "B's second line");
            yield return new WaitForSecondsRealtime(2f);
            RjCheck("lastWords.waits", LocalSession.LastWordsHeard == before + 1, "a second line within " + 4 + " s got through: " +
                (LocalSession.LastWordsHeard > before + 1));
            yield return RjUntil(() => RjFlag("b.lw3"), 30f, "B's third line");
            yield return RjUntil(() => LocalSession.LastWordsHeard > before + 1, 5f, "the long line");
            RjCheck("lastWords.clipped", LocalSession.LastWordsHeard == before + 2 && LocalSession.LastWordsLast.Length == LocalSession.LastWordsChars &&
                DeadTooLong.StartsWith(LocalSession.LastWordsLast),
                "the long line came cut to " + LocalSession.LastWordsLast.Length + " characters (" + DeadTooLong.Length + " written, " +
                LocalSession.LastWordsChars + " the most)");
            RjSetFlag("a.lw3");
            bool mayWrite = session.MayWriteLastWords;
            RjCheck("lastWords.notTheLiving", !mayWrite, "the living explorer may not write last words: " + !mayWrite);

            // The dead and her talking: nothing of it on the living's screen.
            yield return RjUntil(() => RjFlag("b.toned"), 60f, "B's voice");
            int heard = session.Voice ? session.Voice.FramesIn : 0;
            yield return RjUntil(() => RjFlag("b.voice") && RjFlag("g.voice"), 60f, "the dead and her talking");
            int after = session.Voice ? session.Voice.FramesIn : 0;
            RjCheck("voice.livingHearNeither", session.Voice && after == heard, "voice frames that reached the living explorer while " +
                "B and she talked: " + (after - heard));
            if (deadTyped) yield return DeadTypedReader();
            RjSetFlag("a.done");
        }

        private System.Collections.IEnumerator DeadVictim()
        {
            yield return RjEnterMatch(DeadB, 1, false);
            var session = RjSession;
            if (!session || session.Room == null || !session.Room.Started) yield break;
            yield return RjUntil(() => RjOwn(session), 60f, "B's explorer");
            var pawn = RjOwn(session);
            if (!pawn) { RjCheck("dead.bPawn", false, "B has no explorer"); yield break; }
            yield return RjUntil(() => RjFlag("s.placed"), 200f, "the server to stand B at her box");
            var spot = File.Exists(Path.Combine(rejoinDir, "s.spot.json"))
                ? JsonUtility.FromJson<DeadSpot>(File.ReadAllText(Path.Combine(rejoinDir, "s.spot.json"))) : null;
            if (spot == null || spot.box < 0) { RjCheck("dead.bAtBox", false, "no spot from the server"); yield break; }
            pawn.SupplyTestInput(Vector2.zero, spot.facing, false);
            yield return RjUntil(() => pawn && Flat(pawn.transform.position - spot.position) < .3f, 10f, "B's screen to agree");
            RjCheck("dead.bAtBox", pawn && Flat(pawn.transform.position - spot.position) < .3f,
                "B at her box on its own screen (" + Flat(pawn.transform.position - spot.position).ToString("0.000") + " m off)");
            yield return new WaitForSecondsRealtime(.5f);
            RjSetFlag("b.standing");
            yield return RjUntil(() => RjFlag("s.stood"), 30f, "the standing measure");
            // The crouch is held, as a key is: each frame's input starts standing (ReadOwnerInput), so it is given
            // again every frame until the server has measured it.
            float held = 0;
            while (pawn && !pawn.IsCrouched && held < 5f)
            {
                pawn.SupplyTestInput(Vector2.zero, spot.facing, false, false, true);
                held += Time.unscaledDeltaTime;
                yield return null;
            }
            RjSetFlag("b.crouched");
            held = 0;
            while (pawn && !RjFlag("s.crouchMeasured") && held < 30f)
            {
                pawn.SupplyTestInput(Vector2.zero, spot.facing, false, false, true);
                held += Time.unscaledDeltaTime;
                yield return null;
            }
            if (!pawn) yield break;
            pawn.SupplyTestInput(Vector2.zero, spot.facing, false);
            yield return RjUntil(() => !pawn.IsCrouched, 5f, "standing up");

            // Her box: unlocked first if it has a padlock, then opened.
            var box = session.Containers[spot.box];
            var shape = box.GetComponentInChildren<Collider>();
            var direction = (shape.bounds.center - pawn.TestEye).normalized;
            if (spot.locked)
            {
                yield return RjUntil(() => pawn.TestCarried(HakoOnna.Rules.ItemKind.BoxKey) > 0, 10f, "the box key");
                pawn.TestUnlockBox(spot.box, direction);
                yield return RjUntil(() => !box.IsLocked, 20f, "the padlock");
                RjCheck("dead.bUnlocks", !box.IsLocked, "her box unlocked with the box key: " + !box.IsLocked);
                yield return new WaitForSecondsRealtime(1.5f);
            }
            bool opened = false;
            for (int tries = 0; tries < 20 && !opened && pawn; tries++)
            {
                opened = pawn.TestBeginInspection(box, spot.box);
                if (!opened) yield return new WaitForSecondsRealtime(.25f);
            }
            RjCheck("dead.bOpens", opened, "B opened her box: " + opened);
            yield return RjUntil(() => SpectatorView.Current && SpectatorView.Current.Dead && SpectatorView.Current.Target, 40f, "B watching");
            var view = SpectatorView.Current;
            var a = RjMember(session, DeadA);
            bool watchesA = view && a != null && view.Target && view.Target == session.PawnOf((long)a.Id);
            RjCheck("dead.bWatches", view && view.Dead && watchesA && session.MayWriteLastWords,
                "B taken and watching A: dead " + (view && view.Dead) + ", watching A " + watchesA + ", may write last words " +
                session.MayWriteLastWords);
            RjSetFlag("b.dead");

            // Last words: one; one too soon; one too long once the wait is over. None of them on the writer's own screen
            // (the user, 2026-12-06: only the watched explorer sees them).
            yield return RjUntil(() => RjFlag("s.taken"), 30f, "the server to see B taken");
            int before = LocalSession.LastWordsHeard;
            session.SayLastWords(DeadWords);
            float wroteAt = Time.realtimeSinceStartup;
            RjSetFlag("b.lw1");
            yield return RjUntil(() => RjFlag("a.lw1"), 5f, "A to get the first line");
            session.SayLastWords(DeadTooSoon);
            RjSetFlag("b.lw2");
            yield return new WaitForSecondsRealtime(Mathf.Max(.5f, 4.5f - (Time.realtimeSinceStartup - wroteAt)));
            session.SayLastWords(DeadTooLong);
            RjSetFlag("b.lw3");
            yield return RjUntil(() => RjFlag("a.lw3"), 10f, "A to get the long line");
            yield return new WaitForSecondsRealtime(1f);
            RjCheck("lastWords.notToWriter", LocalSession.LastWordsHeard == before,
                "lines that came back to the writer's own screen: " + (LocalSession.LastWordsHeard - before));

            // Talking with her: the check's tone instead of a microphone.
            int dead = session.Voice ? session.Voice.DeadFramesIn : 0;
            if (session.Voice) session.Voice.TestTone(true);
            RjSetFlag("b.toned");
            yield return RjUntil(() => RjFlag("g.toned"), 60f, "her voice");
            yield return new WaitForSecondsRealtime(4f);
            int got = session.Voice ? session.Voice.DeadFramesIn - dead : 0;
            RjCheck("voice.deadHearHer", got > 20, "frames of her voice that reached B (one of the dead) in about 4 s: " + got);
            if (session.Voice) session.Voice.TestTone(false);
            RjSetFlag("b.voice");
            yield return RjUntil(() => RjFlag("g.voice"), 30f, "her checks");
            if (deadTyped) yield return DeadTypedWriter(session);
            RjSetFlag("b.done");
        }

        // -Typed, B: the keys themselves. RunLocalNetwork.ps1 brings this window to the front and, with the Windows
        // keyboard as a player's gives them, clicks in it, presses Enter, types DeadTyped a character at a time, waits
        // and presses Enter. The box must open on the first Enter, hold the line as typed, send it on the second and go.
        private System.Collections.IEnumerator DeadTypedWriter(LocalSession session)
        {
            if (Application.isBatchMode)
            {
                RjCheck("lastWords.typedWindow", false, "B runs without a window: there is no box to type in");
                yield break;
            }
            yield return new WaitForSecondsRealtime(4.5f);   // past the wait after the last line
            int before = LocalSession.LastWordsHeard;
            bool sawBox = false, sawText = false;
            int openShot = -1;
            bool onScreen = false;
            string seen = "", where = "";
            // The keyboard as this window got it, beside the box's own trace (LastWordsBox.TestTrace).
            var keys = new List<string>();
            System.Action<char> typed = c => keys.Add(Time.frameCount + " " + Time.unscaledTime.ToString("0.000") + " text U+" + ((int)c).ToString("X4"));
            var keyboard = Keyboard.current;
            if (keyboard != null) keyboard.onTextInput += typed;
            LastWordsBox.TestTrace.Clear();
            RjSetFlag("b.typeNow", DeadTyped);   // what RunLocalNetwork.ps1 types
            float start = Time.realtimeSinceStartup;
            // Until the box has held the line and gone (the second Enter): nothing comes back to the writer's screen.
            while (session && Time.realtimeSinceStartup - start < 90f && !(sawText && !LastWordsBox.TestOpen))
            {
                if (Keyboard.current != null && Keyboard.current != keyboard)
                {
                    if (keyboard != null) keyboard.onTextInput -= typed;
                    keyboard = Keyboard.current;
                    keyboard.onTextInput += typed;
                }
                if (keyboard != null)
                    foreach (var key in keyboard.allKeys)
                        if (key.wasPressedThisFrame) keys.Add(Time.frameCount + " " + Time.unscaledTime.ToString("0.000") + " down " + key.name);
                if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
                    keys.Add(Time.frameCount + " " + Time.unscaledTime.ToString("0.000") + " click (focused " + Application.isFocused +
                        ", cursor " + Cursor.lockState + ", menu " + GameMenu.Open + ")");
                if (LastWordsBox.TestOpen)
                {
                    if (!sawBox)
                    {
                        RjSetFlag("b.boxOpen");   // RunLocalNetwork.ps1 types only now
                        openShot = Time.frameCount + 3;
                    }
                    sawBox = true;
                    if (Time.frameCount == openShot)
                    {
                        onScreen = LastWordsBox.TestOnScreen;
                        where = LastWordsBox.TestWhere;
                        if ((LastWordsBox.TestText ?? "").Length == 0)
                            ScreenCapture.CaptureScreenshot(Path.Combine(rejoinDir, "typed-b-open.png"));
                    }
                    string text = LastWordsBox.TestText ?? "";
                    if (text.Length > 0) seen = text;
                    if (text == DeadTyped && !sawText)
                    {
                        sawText = true;
                        ScreenCapture.CaptureScreenshot(Path.Combine(rejoinDir, "typed-b-box.png"));
                    }
                }
                yield return null;
            }
            if (keyboard != null) keyboard.onTextInput -= typed;
            bool shut = sawText && !LastWordsBox.TestOpen;
            // A has it, then a moment for anything that might wrongly come back here.
            if (shut) yield return RjUntil(() => RjFlag("a.typed"), 10f, "A to get the typed line");
            yield return new WaitForSecondsRealtime(1f);
            bool back = LocalSession.LastWordsHeard > before;
            var trace = new List<string> { "the keyboard:" };
            trace.AddRange(keys);
            trace.Add("the box:");
            trace.AddRange(LastWordsBox.TestTrace);
            trace.Add("came back to the writer: " + (back ? LocalSession.LastWordsLast : "nothing"));
            File.WriteAllLines(Path.Combine(rejoinDir, "typed-b-trace.txt"), trace);
            foreach (var line in trace) RjNote("typed: " + line);
            RjCheck("lastWords.typedBoxSeen", sawBox && onScreen, "Enter opened the box: " + sawBox + "; inside the screen: " + onScreen +
                " (the field at " + where + ")");
            RjCheck("lastWords.typedBox", sawBox && sawText, "it held the typed line: " + sawText + " (\"" + seen + "\")");
            RjCheck("lastWords.typedNotToWriter", !back, "lines that came back to the writer's own screen: " +
                (LocalSession.LastWordsHeard - before));
            RjCheck("lastWords.typedClosed", shut && !LastWordsBox.TestOpen, "the second Enter put the box away with the line: " +
                shut + ", still shut: " + !LastWordsBox.TestOpen);
            if (shut)
            {
                // The writer's own picture after sending: the spectator's view and no line on it.
                ScreenCapture.CaptureScreenshot(Path.Combine(rejoinDir, "typed-b-sent.png"));
                yield return null;
            }
            RjSetFlag("b.typed");
        }

        // -Typed, A: the line typed in B's window on A's screen, and a picture of it there.
        private System.Collections.IEnumerator DeadTypedReader()
        {
            int before = LocalSession.LastWordsHeard;
            RjNote("typed: A's menu open before B types: " + GameMenu.Open);
            yield return RjUntil(() => RjFlag("b.typeNow"), 60f, "B ready to type");
            yield return RjUntil(() => LocalSession.LastWordsHeard > before, 90f, "the typed line");
            bool got = LocalSession.LastWordsHeard > before;
            RjCheck("lastWords.typedToLiving", LocalSession.LastWordsHeard == before + 1 && LocalSession.LastWordsLast == DeadTyped,
                "the line typed in B's window reached A: \"" + (got ? LocalSession.LastWordsLast : "") + "\"");
            RjSetFlag("a.typed");
            if (got && !Application.isBatchMode)
            {
                // Two more of the dead writing to A, on A's screen alone (the look for several lines at once: random
                // places, tilts, none over another).
                yield return new WaitForSecondsRealtime(.5f);
                LastWordsView.Show(DeadTypedMore[0]);
                yield return new WaitForSecondsRealtime(.6f);
                LastWordsView.Show(DeadTypedMore[1]);
                yield return new WaitForSecondsRealtime(1.2f);
                RjNote("typed: A's menu open at the picture: " + GameMenu.Open);
                RjCheck("lastWords.typedInked", LastWordsView.TestShowing == 3 && LastWordsView.TestInked,
                    "lines in blood on A's screen: " + LastWordsView.TestShowing + " of 3, every one inked: " + LastWordsView.TestInked);
                RjCheck("lastWords.typedApart", LastWordsView.TestApart, "no line over another: " + LastWordsView.TestApart);
                ScreenCapture.CaptureScreenshot(Path.Combine(rejoinDir, "typed-a-words.png"));
                yield return null;
                yield return new WaitForSecondsRealtime(1.1f);
                ScreenCapture.CaptureScreenshot(Path.Combine(rejoinDir, "typed-a-words2.png"));
                yield return null;
            }
        }

        // -Typed: the windowed parts make no sound (menu music, the voices' tone).
        private System.Collections.IEnumerator RjHush()
        {
            while (true)
            {
                AudioListener.volume = 0f;
                yield return null;
            }
        }

        private System.Collections.IEnumerator DeadGhost()
        {
            yield return RjEnterMatch(DeadG, HakoOnna.Rules.LobbyRules.GhostSeat, false);
            var session = RjSession;
            if (!session || session.Room == null || !session.Room.Started) yield break;
            yield return RjUntil(() => RjHider(session) is { } h && h.Current >= 0, 60f, "her pawn");
            RjCheck("dead.gIn", RjHider(session), "her player in her box " + (RjHider(session) ? RjHider(session).Current : -1));
            int before = LocalSession.LastWordsHeard;
            yield return RjUntil(() => RjFlag("b.lw3"), 300f, "B's last words");
            yield return new WaitForSecondsRealtime(2f);
            RjCheck("lastWords.notHer", LocalSession.LastWordsHeard == before, "last words that reached her screen: " +
                (LocalSession.LastWordsHeard - before));
            yield return RjUntil(() => RjFlag("b.toned"), 60f, "B's voice");
            int dead = session.Voice ? session.Voice.DeadFramesIn : 0;
            if (session.Voice) session.Voice.TestTone(true);
            RjSetFlag("g.toned");
            yield return new WaitForSecondsRealtime(4f);
            int got = session.Voice ? session.Voice.DeadFramesIn - dead : 0;
            RjCheck("voice.herHearsDead", got > 20, "frames of B's voice (the dead's channel) that reached her in about 4 s: " + got);
            yield return RjUntil(() => RjFlag("b.voice"), 30f, "B's checks");
            if (session.Voice) session.Voice.TestTone(false);
            RjSetFlag("g.voice");
            RjSetFlag("g.done");
        }

        // What is in hand put down in front (turning until there is room), as RjDropAndTake does.
        private System.Collections.IEnumerator DeadDrop(NetworkPlayer pawn, System.Action<GroundItem> done)
        {
            int kind = pawn.TestHeld;
            float facing = pawn.transform.eulerAngles.y;
            GroundItem item = null;
            for (int turn = 0; turn < 4 && !item && pawn; turn++)
            {
                float yaw = facing + 90f * turn;
                float until = Time.realtimeSinceStartup + .6f;
                while (pawn && Time.realtimeSinceStartup < until)
                {
                    pawn.TestLook(0f, yaw);
                    pawn.SupplyTestInput(Vector2.zero, yaw, false);
                    yield return null;
                }
                if (!pawn) break;
                var known = new HashSet<ulong>(FindObjectsByType<GroundItem>(FindObjectsSortMode.None).Select(g => g.NetworkObjectId));
                pawn.DropGroundRpc();
                float wait = Time.realtimeSinceStartup + 2f;
                while (!item && Time.realtimeSinceStartup < wait)
                {
                    item = FindObjectsByType<GroundItem>(FindObjectsSortMode.None).FirstOrDefault(g => g.IsSpawned &&
                        !known.Contains(g.NetworkObjectId) && (int)g.Kind.Value == kind);
                    yield return null;
                }
            }
            if (item) yield return new WaitForSecondsRealtime(.6f);
            done(item);
        }

        // Owner: E on the ground with the aim `beside` metres to the side of the thing; true when it came into the bag.
        private System.Collections.IEnumerator DeadTake(NetworkPlayer pawn, GroundItem item, float beside, float seconds,
            System.Action<bool> done)
        {
            int kind = (int)item.Kind.Value;
            var eye = pawn.TestEye;
            var shape = item.GetComponentInChildren<Collider>();
            var target = shape ? shape.bounds.center : item.transform.position + Vector3.up * .05f;
            var across = Vector3.Cross(Vector3.up, target - eye).normalized;
            pawn.TakeGroundRpc(item.NetworkObjectId, (target + across * beside - eye).normalized);
            // A pickup that should happen is done once it is in the hand too (the held item follows the despawn);
            // one that should not is only waited out.
            if (beside > .5f)
                yield return RjUntil(() => !pawn || !item || !item.IsSpawned, seconds, "the pickup that should not happen");
            else
                yield return RjUntil(() => !pawn || pawn.TestHeld == kind && (!item || !item.IsSpawned), seconds, "the pickup");
            done(pawn && pawn.TestHeld == kind && (!item || !item.IsSpawned));
        }

        // ---- small things

        private LocalSession RjSession
        {
            get
            {
                foreach (var session in FindObjectsByType<LocalSession>(FindObjectsSortMode.None))
                    if (session && !session.Leaving) return session;
                return null;
            }
        }

        private static NetworkManager RjManager(LocalSession session) => session ? session.GetComponent<NetworkManager>() : null;

        // This screen's own explorer: the network's player object here (LocalSession.Rejoin sets it for a pawn handed back).
        private static NetworkPlayer RjOwn(LocalSession session)
        {
            var manager = RjManager(session);
            var own = manager && manager.LocalClient != null ? manager.LocalClient.PlayerObject : null;
            return own && own.IsSpawned && own.TryGetComponent<NetworkPlayer>(out var pawn) ? pawn : null;
        }

        private static NetworkHider RjHider(LocalSession session)
        {
            var manager = RjManager(session);
            var own = manager && manager.LocalClient != null ? manager.LocalClient.PlayerObject : null;
            return own && own.IsSpawned && own.TryGetComponent<NetworkHider>(out var hider) ? hider : null;
        }

        private static NetworkHider RjAnyHider() =>
            FindObjectsByType<NetworkHider>(FindObjectsSortMode.None).FirstOrDefault(hider => hider.IsSpawned);

        private static HakoOnna.Rules.LobbyRules.Member RjMember(LocalSession session, string name) =>
            session && session.Room != null ? session.Room.Members.FirstOrDefault(member => member.Name == name) : null;

        private static LocalSession.Mate RjMate(LocalSession session, ulong id) =>
            session ? session.Mates.FirstOrDefault(mate => mate.Client == id) : null;

        private static int RjGroundNear(Vector3 at, float range, out bool pliers)
        {
            var near = FindObjectsByType<GroundItem>(FindObjectsSortMode.None)
                .Where(item => item.IsSpawned && Flat(item.transform.position - at) < range).ToArray();
            pliers = near.Any(item => item.Kind.Value == HakoOnna.Rules.ItemKind.Pliers);
            return near.Length;
        }

        private static float Flat(Vector3 offset) => new Vector2(offset.x, offset.z).magnitude;

        private RejoinSnap RjReadSnap(string name)
        {
            var path = Path.Combine(rejoinDir, name);
            return File.Exists(path) ? JsonUtility.FromJson<RejoinSnap>(File.ReadAllText(path)) : null;
        }

        private bool RjFlag(string name) => File.Exists(Path.Combine(rejoinDir, name));

        private void RjSetFlag(string name, string text = "") => File.WriteAllText(Path.Combine(rejoinDir, name), text);

        private void RjCheck(string id, bool pass, string detail)
        {
            rejoinChecks.Add(new RejoinCheck { id = id, pass = pass, detail = detail });
            Debug.Log("[Rejoin smoke] " + rejoinRole + " CHECK " + id + " " + (pass ? "PASS" : "FAIL") + ": " + detail);
            // Written after every check, so a run cut short still shows how far each part got.
            RejoinWriteReport();
        }

        private void RjNote(string text) => Debug.Log("[Rejoin smoke] " + rejoinRole + ": " + text);

        // An explorer's screen (not the server's): her pawn must not be there.
        private void RjHiddenHere(string id)
        {
            var her = RjAnyHider();
            RjCheck(id, !her, her ? "her pawn IS on this explorer's screen (owner " + her.OwnerClientId + ", players joined " +
                string.Join(",", RjSession && RjSession.Room != null ? RjSession.Room.Members.Select(m => m.Name + "=" + m.Id) : new string[0]) + ")"
                : "her pawn is not on this explorer's screen");
        }

        private void RejoinWriteReport() =>
            File.WriteAllText(reportPath, JsonUtility.ToJson(new RejoinReport { role = rejoinRole, checks = rejoinChecks, errors = errors }, true));

        private void RejoinFinish()
        {
            // The test's installs leave nothing for the real game's menu (PlayerPrefs are this PC's).
            var session = RjSession;
            if (session && rejoinRole != "server") session.ForgetMatch();
            RejoinWriteReport();
            reported = true;
            Debug.Log("[Hako smoke] report " + reportPath);
            Invoke(nameof(Finish), 2f);
        }
    }
}
#endif
