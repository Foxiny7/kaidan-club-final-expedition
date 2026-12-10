using System.Collections.Generic;
using HakoOnna.Art;
using HakoOnna.Localization;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;

namespace HakoOnna.Multiplayer
{
    public sealed partial class NetworkHider
    {
        // The crosshair takes the nearest highlighted box within this share of the screen's height (GhostSight.Pick;
        // the user, 2026-12-03: transfers without exact aiming).
        private const float SnapShare = .4f;
        // How far the mouse moves, in pixels, before the crosshair takes over from the box a number key chose.
        private const float StickyPixels = 12f;

        // The number keys' rooms, nine to a page (the mouse wheel turns it).
        private const int PerPage = 9;
        // The bottom bar (OnGUI): its top line this far above the screen's foot, and the room rows under it.
        internal const float BarTop = 210f;
        private const float RowHigh = 32f;
        private static readonly int[] BarAreas = { HouseGraph.GroundFloor, HouseGraph.UpperFloor, HouseGraph.Storehouse };
        private static readonly string[] AreaLabels = { "hider.rowGround", "hider.rowUpper", "hider.rowKura" };
        private static readonly Color Grey = new Color(.62f, .62f, .62f);

        // The rooms on the bottom bar in the order of their keys (HiderRoutes.ViewRooms; the user, 2026-12-04:
        // “同时开启所有有容器地方的视角（1,9），不可以移动的话就不高亮了，特别标注能上下楼和去土居的容器所在房间”): every
        // other room that holds containers, the first `within` of them one transfer away. Before each name the arrows of
        // the crossings that room holds (also before her own room's, `homeBadge`), and at the right end of the bar's top
        // line the way to each other part of the house: where it leads and the crossing box to go by. Worked out per container.
        private readonly List<int> ways = new();
        private readonly List<string> badges = new();
        private string homeBadge = "";
        private int within, page;
        private float pageTurnedAt;
        private int Pages => Mathf.Max(1, (ways.Count + PerPage - 1) / PerPage);
        private readonly List<(int area, int gate)> exits = new();
        private readonly List<int> areas = new(), leads = new();
        private readonly HashSet<NetworkPlayer> hiddenOwners = new();
        private readonly List<Renderer> hiddenPlayers = new();
        private readonly List<Renderer> scannedParts = new();
        private NetworkList<int> busy;
        private int room = -1, held = -1, suggested = -1;
        private int[] steps, toward;
        private float pressedAt, suggestionUntil, orbit = -140, elevation = 48, zoom, moved, refusedUntil;
        private bool sticky;
        private Camera mapCamera;
        private Vector3 mapCenter;
        private AudioSource cues;
        private bool recovering;
        private Coroutine blend;
        private HouseGraph Graph => session.Routes;
        private HouseMapProxy Map => session.Map;
        private int Home => Graph.RoomOf(Current);
        private bool Mapping => mapCamera && mapCamera.enabled;

        private void Awake() => busy = new NetworkList<int>(null, NetworkVariableReadPermission.Owner);

        private void PlayCue(string cue)
        {
            if (!view || Application.isBatchMode) return;
            if (!cues) cues = view.gameObject.AddComponent<AudioSource>();
            cues.clip = Resources.Load<AudioClip>("Foley/Transfer_" + cue);
            cues.Play();
        }

        private void ResetViews(int next)
        {
            if (blend != null) { StopCoroutine(blend); blend = null; }
            if (Mapping) ShowMap(false);
            HideExplorers(false);
            room = held = -1;
            sticky = false;
            Plan(next);
        }

        // Once per container: the rooms on the bar and what goes before each name, and the chips, one for each other
        // part of the house with the nearest crossing box towards it (the user, 2026-12-03). In that box itself there is
        // no chip: the far end is one of the rooms she can go to then.
        // The arrows changed their meaning on 2026-12-04: a room carries the arrows of the crossings it holds, whether she
        // can go there or not. (Until then a room beside hers carried a chip's arrow when it brought her closer to the
        // chip's box; one sign cannot say both, and every room is on the bar now, the nearer ones first.)
        private void Plan(int box)
        {
            int count = Graph.containers.Length;
            if (steps == null || steps.Length != count) { steps = new int[count]; toward = new int[count]; }
            Graph.Transfers(box, steps);
            within = Graph.ViewRooms(box, steps, ways);
            page = 0;
            badges.Clear();
            foreach (int n in ways) badges.Add(Badge(n));
            homeBadge = Badge(Graph.RoomOf(box));
            exits.Clear();
            Graph.AreasAcross(box, areas);
            foreach (int there in areas)
            {
                int gate = Graph.NearestGate(box, there, steps);
                if (gate >= 0 && gate != box) exits.Add((there, gate));
            }
        }

        // The arrows of the crossings a room holds: where each leads from there ("" for a room without one).
        private string Badge(int r)
        {
            Graph.RoomLeads(r, leads);
            string arrows = "";
            foreach (int area in leads) arrows += Arrow(AreaOfRoom(r), area);
            return arrows;
        }

        // Is `targetRoom` one transfer away (whether or not its box is free just now)?
        private bool Reaches(int targetRoom)
        {
            int at = ways.IndexOf(targetRoom);
            return at >= 0 && at < within;
        }

        private int AreaOfRoom(int r) =>
            Graph.rooms[r].building == 1 ? HouseGraph.Storehouse : Graph.rooms[r].floor == 1 ? HouseGraph.UpperFloor : HouseGraph.GroundFloor;

        // ↑ upstairs, ↓ down to the ground floor, ⌂ out to the storehouse, ↩ back into the house (the old bar's symbols;
        // Noto Sans SC lacks ⌂ and ↩, Windows' system font draws them, see HakoOnna_Localization.md section 6).
        private static string Arrow(int from, int to) => to switch
        {
            HouseGraph.UpperFloor => "↑",
            HouseGraph.Storehouse => "⌂",
            _ => from == HouseGraph.Storehouse ? "↩" : "↓",
        };

        // Another part of the house in words: "前往二楼" on a chip and after a box over there, "通往二楼" after a
        // crossing box on her side (`leads`).
        private static string Towards(int from, int to, bool leads) => GameText.Get(to switch
        {
            HouseGraph.UpperFloor => leads ? "hider.leadsUp" : "hider.toUp",
            HouseGraph.Storehouse => leads ? "hider.leadsKura" : "hider.toKura",
            _ when from == HouseGraph.Storehouse => leads ? "hider.leadsMain" : "hider.toMain",
            _ => leads ? "hider.leadsDown" : "hider.toDown",
        });

        private void HideExplorers(bool hide)
        {
            if (!hide)
            {
                foreach (var renderer in hiddenPlayers) if (renderer) renderer.forceRenderingOff = false;
                hiddenPlayers.Clear();
                hiddenOwners.Clear();
                return;
            }
            // Every frame, not once per explorer: what an explorer takes into the hands or puts on the back while the view
            // is open is made then (NetworkPlayer.Hands.cs), and would float in the room on its own.
            foreach (var obj in NetworkManager.SpawnManager.SpawnedObjectsList)
                if (obj.TryGetComponent<NetworkPlayer>(out var explorer))
                {
                    hiddenOwners.Add(explorer);
                    explorer.GetComponentsInChildren(true, scannedParts);
                    foreach (var renderer in scannedParts)
                        if (!renderer.forceRenderingOff) { renderer.forceRenderingOff = true; hiddenPlayers.Add(renderer); }
                }
        }

        private void Update()
        {
            if (!IsSpawned) return;
            if (IsServer)
                for (int i = 0; i < Graph.containers.Length; i++)
                {
                    bool available = session.Rules.CanHideIn(i);
                    if (available && busy.Contains(i)) busy.Remove(i);
                    else if (!available && !busy.Contains(i)) busy.Add(i);
                }
            if (!IsOwner || sight == null || Current < 0) return;
            if (room >= 0 && !session.Config.showExplorersInRoomView) HideExplorers(true);
            bool wait = readyAt.Value > NetworkManager.ServerTime.Time;
            if (recovering && !wait) PlayCue("Ready");
            recovering = wait;
            var kb = Keyboard.current;
            var mouse = Mouse.current;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            bool watched = Application.isFocused || Unattended;   // -hakoHiderShot (NetworkHider.Shots.cs)
#else
            bool watched = Application.isFocused;
#endif
            if (!watched || kb == null || mouse == null) { held = -1; EndPeek(false); return; }
            // Esc opens the pause menu (GameMenu) over her view; while it is up the keys are the menu's.
            if (kb.escapeKey.wasPressedThisFrame && !GameMenu.TakesEscape) { held = -1; EndPeek(false); GameMenu.Pause(SetCursor); return; }
            if (GameMenu.Open) { held = -1; EndPeek(false); return; }
            if (UpdateHunt(kb, mouse))
            {
                EndPeek(true);
                return;
            }
            // The peek's charge and mark (NetworkHider.Peek.cs): nothing else is held up by it.
            UpdatePeek(kb);
            if (kb.tabKey.wasPressedThisFrame) ShowMap(!Mapping);
            // The number keys: the rooms of the page that is up. On the map the wheel is the zoom, the page stays.
            if (!Mapping) TurnPage(mouse.scroll.ReadValue().y);
            for (int i = 0; i < PerPage && page * PerPage + i < ways.Count; i++)
            {
                var key = kb[(Key)((int)Key.Digit1 + i)];
                int n = ways[page * PerPage + i];
                if (key.wasPressedThisFrame) { held = n; pressedAt = Time.unscaledTime; }
                if (held != n) continue;
                if (session.Config.quickHopEnabled && key.isPressed && Time.unscaledTime - pressedAt >= session.Config.quickHopHoldSeconds)
                {
                    Available(n,out int nearest);
                    if (nearest >= 0 || Reaches(n)) Request(nearest);
                    else feedback = "hider.notAdjacent";
                    held = -1;
                }
                else if (key.wasReleasedThisFrame) { LookInto(n); held = -1; }
            }
            if (Mapping) { MapInput(kb,mouse); return; }
            // S or the right button: back to the view from her container (W/A/D went on 2026-12-03, the number keys do that).
            if (kb.sKey.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame) MoveView(Current,Current);
            if (blend != null) return;
            var look = mouse.delta.ReadValue();
            var delta = GameSettings.Look(look, session.Config);
            yaw += delta.x;
            pitch = Mathf.Clamp(pitch - delta.y,-85,85);
            view.rotation = Quaternion.Euler(pitch,yaw,0);
            if (sticky && (moved += look.magnitude) > StickyPixels) sticky = false;
            if (!sticky)
            {
                int target = sight.Pick(new Vector2(Screen.width,Screen.height) * .5f, Screen.height * SnapShare);
                if (target != hovered) { sight.Aim(Current,hovered,target); hovered = target; feedback = ""; }
            }
            if (!kb.eKey.wasPressedThisFrame) return;
            if (hovered >= 0) Request(hovered);
            // A room she can only look into (2026-12-04): nothing there is highlighted, and E says why.
            else if (room >= 0 && room != Home && !Reaches(room)) feedback = "hider.notAdjacent";
        }

        // The mouse wheel: the next nine rooms on the number keys (down), or the nine before (up), round and round.
        private void TurnPage(float wheel)
        {
            if (Pages < 2 || Mathf.Abs(wheel) < .01f || Time.unscaledTime - pageTurnedAt < .15f) return;
            pageTurnedAt = Time.unscaledTime;
            page = (page + (wheel < 0f ? 1 : Pages - 1)) % Pages;
            held = -1;
        }

        // Free boxes in a room that one transfer reaches, and the nearest of them. In her own room any of the others; in
        // a room beside hers at most one, the box nearest to her own (HouseGraph.CanTransfer, 2026-12-04).
        private int Available(int targetRoom, out int nearest)
        {
            nearest = -1;
            int count = 0;
            float best = float.PositiveInfinity;
            for (int i = 0; i < Graph.containers.Length; i++)
            {
                if (i == Current || busy.Contains(i) || Graph.RoomOf(i) != targetRoom || !Graph.CanTransfer(Current,i)) continue;
                count++;
                float distance = (Graph.containers[i].transform.position - Graph.containers[Current].transform.position).sqrMagnitude;
                if (distance < best) { best = distance; nearest = i; }
            }
            return count;
        }

        private void Request(int target)
        {
            if (target < 0 || busy.Contains(target)) feedback = "hider.occupied";
            else if (recovering)
            {
                // E during the cooldown used to do nothing; the countdown under the crosshair flares instead (2026-12-03).
                refusedUntil = Time.unscaledTime + .6f;
                PlayCue("Denied");
            }
            else Transfer(target);
        }

        // A number key (the user, 2026-12-03, option A): the room's view with the free box there nearest her already
        // chosen, so E takes her there. Moving the mouse hands the choice back to the crosshair. Since 2026-12-04 the
        // keys open every room that holds containers: in one she cannot go to, nothing is chosen or highlighted.
        private void LookInto(int target)
        {
            EnterRoom(target);
            if (room != target) return;
            Available(target, out int nearest);
            if (nearest < 0) return;
            sight.Aim(Current, hovered, nearest);
            hovered = nearest;
            sticky = true;
            moved = 0f;
            feedback = "";
        }

        internal void EnterRoom(int target)
        {
            if (target != Home && !ways.Contains(target)) return;
            if (Mapping) ShowMap(false);
            var info = Graph.rooms[target];
            bool stairs = info.floor != Graph.rooms[room < 0 ? Home : room].floor;
            room = target;
            hovered = -1;
            sticky = false;
            HideExplorers(!session.Config.showExplorersInRoomView);
            sight.Show(Current,-1,room);
            if (blend != null) StopCoroutine(blend);
            var pos = info.vantage ? info.vantage.position : info.center + Vector3.up * 2.2f;
            var rot = info.vantage ? info.vantage.rotation : Quaternion.Euler(40,0,0);
            blend = StartCoroutine(BlendView(pos,rot,stairs));
        }

        private System.Collections.IEnumerator BlendView(Vector3 pos, Quaternion rot, bool stairs)
        {
            var start = view.position;
            var initial = view.rotation;
            float duration = session.Config.viewBlendSeconds;
            for (float elapsed = 0; elapsed < duration; elapsed += Time.unscaledDeltaTime)
            {
                float t = Mathf.SmoothStep(0,1,elapsed / duration);
                view.SetPositionAndRotation(Vector3.Lerp(start,pos,t) + Vector3.up * (stairs ? Mathf.Sin(Mathf.PI*t) : 0),
                    Quaternion.Slerp(initial,rot,t));
                yield return null;
            }
            view.SetPositionAndRotation(pos,rot);
            yaw = rot.eulerAngles.y;
            pitch = Mathf.DeltaAngle(0,rot.eulerAngles.x);
            yield return null;
            blend = null;
        }

        private void SetCursor()
        {
            bool free = GameMenu.Open || Mapping;
            Cursor.lockState = free ? CursorLockMode.None : CursorLockMode.Locked;
            Cursor.visible = free;
        }

        internal void ShowMap(bool open)
        {
            if (!mapCamera)
            {
                mapCamera = new GameObject("Hider map camera").AddComponent<Camera>();
                mapCamera.transform.SetParent(transform,false);
                mapCamera.clearFlags = CameraClearFlags.SolidColor;
                mapCamera.backgroundColor = new Color(.025f,.032f,.04f);
                mapCamera.farClipPlane = 100;
                mapCamera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
                zoom = session.Config.mapOrbitDistance;
            }
            if (open && hovered >= 0) sight.Aim(Current,hovered,-1);
            if (open) Map.SetExplorerView(false);
            Map.Show(open);
            mapCamera.enabled = open;
            view.GetComponent<Camera>().enabled = !open;
            if (open)
            {
                Map.Explode(session.Config.mapFloorGap,session.Config.mapFloorGap);
                // Her own floor (the ground floor with the storehouse), turned about her room (2026-12-03); Z/X/C still switch.
                Filter(Graph.rooms[Home].floor == 1 ? 1 : 0);
                var here = Map.roomAnchors[Home];
                if (here && here.gameObject.activeInHierarchy) mapCenter = here.position;
            }
            hovered = -1;
            sticky = false;
            SetCursor();
        }

        private void Filter(int floor)
        {
            Map.ShowGroup(0,floor != 1);
            Map.ShowGroup(1,floor != 0);
            Map.ShowGroup(2,floor != 1);
            Bounds bounds = default;
            bool first = true;
            foreach (var anchor in Map.roomAnchors)
                if (anchor && anchor.gameObject.activeInHierarchy)
                {
                    if (first) bounds = new Bounds(anchor.position,Vector3.zero);
                    else bounds.Encapsulate(anchor.position);
                    first = false;
                }
            mapCenter = bounds.center;
        }

        private void MapInput(Keyboard kb, Mouse mouse)
        {
            if (kb.zKey.wasPressedThisFrame) Filter(0);
            if (kb.xKey.wasPressedThisFrame) Filter(1);
            if (kb.cKey.wasPressedThisFrame) Filter(2);
            if (mouse.rightButton.isPressed)
            {
                var delta = mouse.delta.ReadValue();
                orbit += delta.x * .35f;
                elevation = Mathf.Clamp(elevation - delta.y * .35f,15,85);
            }
            zoom = Mathf.Clamp(zoom - mouse.scroll.ReadValue().y * .025f,10,70);
            var rot = Quaternion.Euler(elevation,orbit,0);
            mapCamera.transform.SetPositionAndRotation(mapCenter - rot * Vector3.forward * zoom,rot);
            var ray = mapCamera.ScreenPointToRay(mouse.position.ReadValue());
            hovered = -1;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < Map.containerMarkers.Length; i++)
            {
                var marker = Map.containerMarkers[i];
                if (!marker.gameObject.activeInHierarchy) continue;
                bool reachable = Graph.CanTransfer(Current,i) && !busy.Contains(i);
                // As in her sight: a crossing box she can go to is the blue one, on her side as over there.
                Map.Tint(i,i == Current ? Color.red : !reachable ? Color.gray : Graph.IsGate(i) ? Color.cyan :
                    Graph.TransferKind(Current,i) switch { 0 => Color.yellow, 1 => Color.green, _ => Color.cyan });
                if (marker.bounds.IntersectRay(ray,out float d) && d < nearest) { nearest = d; hovered = i; }
            }
            // The middle button's room view went with W/A/D on 2026-12-03: the number keys do that.
            if (mouse.leftButton.wasPressedThisFrame && hovered >= 0 && hovered != Current)
            {
                if (Graph.CanTransfer(Current,hovered)) Request(hovered);
                else
                {
                    feedback = "hider.notAdjacent";
                    suggested = Toward(hovered);
                    suggestionUntil = Time.unscaledTime + 1;
                }
            }
        }

        // A padlock over each locked container (the user, 2026-12-05: “郁子的视角和地图上要标注上锁的容器”): in her view
        // the ones in the room she looks into and the ones she could go to; on the map every one shown. Every client
        // knows which are locked (ContainerVisual.IsLocked: the padlock hangs on it for all to see).
        private const float LockMarkRange = 26f;

        private void DrawLocks(bool onMap)
        {
            if (Event.current.type != EventType.Repaint) return;
            int looking = room >= 0 ? room : Home;
            var colour = new Color(1f, .84f, .42f, .95f);
            for (int i = 0; i < session.Containers.Length; i++)
            {
                var box = session.Containers[i];
                if (!box || !box.IsLocked) continue;
                Vector2 pixel;
                if (onMap)
                {
                    if (i >= Map.containerMarkers.Length || !Map.containerMarkers[i] || !Map.containerMarkers[i].gameObject.activeInHierarchy) continue;
                    var bounds = Map.containerMarkers[i].bounds;
                    var point = mapCamera.WorldToScreenPoint(bounds.center + Vector3.up * (bounds.extents.y + .25f));
                    if (point.z <= 0) continue;
                    pixel = new Vector2(point.x, Screen.height - point.y);
                }
                else
                {
                    if (Graph.RoomOf(i) != looking && !Graph.CanTransfer(Current, i)) continue;
                    if ((sight.Centre(i) - view.position).sqrMagnitude > LockMarkRange * LockMarkRange) continue;
                    if (!sight.OnScreen(i, out pixel)) continue;
                    pixel.y -= HudSkin.Px(14);
                }
                HudSkin.Padlock(pixel, HudSkin.Px(onMap ? 16 : 20), colour);
            }
        }

        // For a box out of reach on the map: the room (her own, or one she can go to) holding a box she can go to that is
        // a transfer closer to it. Its name lights up on the map for a second. Counted towards the box: since 2026-12-04
        // the way there and the way back are not the same.
        private int Toward(int target)
        {
            if (toward == null || toward.Length != Graph.containers.Length) toward = new int[Graph.containers.Length];
            Graph.TransfersTo(target, toward);
            int best = -1, fewest = toward[Current];
            for (int j = 0; j < Graph.containers.Length; j++)
                if (toward[j] >= 0 && toward[j] < fewest && Graph.CanTransfer(Current,j))
                {
                    fewest = toward[j];
                    best = Graph.RoomOf(j);
                }
            return best;
        }

        // In the room she looks at (her own from her container): a crossing box says where it leads, whether or not she
        // can go to it from here 【建议】. The chosen one says so under the crosshair already (DrawChoice).
        private void DrawGates()
        {
            int shown = room >= 0 ? room : Home;
            for (int i = 0; i < Graph.containers.Length; i++)
            {
                if (i == Current || i == hovered || Graph.RoomOf(i) != shown || !Graph.IsGate(i) || !sight.OnScreen(i, out var pixel)) continue;
                Graph.GateLeads(i, leads);
                string words = "";
                foreach (int area in leads)
                    words += (words.Length > 0 ? "　" : "") + Arrow(Graph.AreaOf(i), area) + " " + Towards(Graph.AreaOf(i), area, true);
                var size = HudSkin.Size(words, 18f);
                var plate = new Rect(pixel.x - size.x / 2 - HudSkin.Px(10), pixel.y - size.y - HudSkin.Px(14), size.x + HudSkin.Px(20), size.y + HudSkin.Px(6));
                HudSkin.Bar(plate, HudSkin.Faded(HudSkin.Ink, .6f));
                HudSkin.Text(plate, words, 18f, GhostSight.Crossing);
            }
        }

        // Under the crosshair: the chosen box (room, kind, metres; a crossing box also says where it leads, a box over
        // there says where she would be), then the cooldown, which flares red when E is pressed during it (2026-12-03).
        private void DrawChoice()
        {
            float y = Screen.height * .5f + HudSkin.Px(30);
            if (hovered >= 0)
            {
                int metres = Mathf.RoundToInt(Vector3.Distance(sight.Centre(Current), sight.Centre(hovered)));
                string words = GameText.Get("hider.target", UiText.Box(Graph, hovered), metres);
                int here = Graph.AreaOf(Current), there = Graph.AreaOf(hovered);
                if (there != here) words = GameText.Get("hider.targetMore", words, Towards(here, there, false));
                else
                {
                    Graph.GateLeads(hovered, leads);
                    foreach (int area in leads) words = GameText.Get("hider.targetMore", words, Towards(here, area, true));
                }
                // On a dark strip like the edge markers: over a lit wall or a highlighted box the words were hard to read.
                var size = HudSkin.Size(words, 20f);
                var strip = new Rect((Screen.width - size.x) / 2 - HudSkin.Px(14), y, size.x + HudSkin.Px(28), size.y + HudSkin.Px(8));
                HudSkin.Bar(strip, HudSkin.Faded(HudSkin.Ink, .6f));
                HudSkin.Text(strip, words, 20f, HudSkin.Paper);
                y = strip.yMax + HudSkin.Px(4);
            }
            if (!recovering) return;
            string wait = GameText.Get("hider.wait", Mathf.CeilToInt((float)(readyAt.Value - NetworkManager.ServerTime.Time)));
            bool refused = Time.unscaledTime < refusedUntil;
            float large = refused ? 22f : 18f;
            var block = HudSkin.Size(wait, large);
            var under = new Rect((Screen.width - block.x) / 2 - HudSkin.Px(14), y, block.x + HudSkin.Px(28), block.y + HudSkin.Px(8));
            HudSkin.Bar(under, HudSkin.Faded(HudSkin.Ink, .6f));
            HudSkin.Text(under, wait, large, refused ? HudSkin.Red : HudSkin.Faded(HudSkin.Paper, .8f));
        }

        private void OnGUI()
        {
            // Under the pause menu (GameMenu) the HUD goes: drawn with OnGUI it would land on top of the menu.
            if (!IsSpawned || !IsOwner || sight == null || Current < 0 || GameMenu.Open || (session && session.MatchOver)) return;
            UiText.Begin();
            if (DrawHunt()) return;
            if (Mapping)
            {
                DrawLocks(true);
                for (int i = 0; i < Map.roomAnchors.Length; i++)
                {
                    var anchor = Map.roomAnchors[i];
                    if (!anchor || !anchor.gameObject.activeInHierarchy) continue;
                    var p = mapCamera.WorldToScreenPoint(anchor.position + Vector3.up);
                    if (p.z <= 0) continue;
                    GUI.color = suggested == i && Time.unscaledTime < suggestionUntil ? Color.yellow : Color.white;
                    UiText.Tag(p.x, Screen.height - p.y, UiText.Room(Graph, i));
                }
                GUI.color = Color.white;
            }
            else
            {
                sight.DrawPeriphery();
                sight.DrawMarkers(Current,hovered);
                if (blend == null) DrawGates();
                if (blend == null) DrawLocks(false);
                HudSkin.Aim(hovered >= 0);
                DrawChoice();
            }
            DrawPeek();   // the peek's ring and mark, over any view (NetworkHider.Peek.cs)
            // Black and dark red, along the bottom (UI proposal 5.2). The top line: where she is, what she was just told,
            // and at its right end the way to each other part of the house. Under the rule: every other room that holds
            // containers with its key, nine to a page, in three rows (BarTop); then the keys. No box: the picture darkens
            // towards the bottom edge.
            float left = HudSkin.Px(56), wide = Screen.width - left * 2, top = Screen.height - HudSkin.Px(BarTop);
            float space = HudSkin.Px(40);
            HudSkin.Fall(new Rect(0, Screen.height - HudSkin.Px(BarTop + 100), Screen.width, HudSkin.Px(BarTop + 100)), .9f);
            string here = homeBadge + UiText.Room(Graph, Home) + "  (" + Available(Home,out _) + ")";
            var row = new Rect(left, top, wide, HudSkin.Px(40));
            HudSkin.Text(row, here, 28f, homeBadge.Length > 0 ? GhostSight.Crossing : HudSkin.Paper, TextAnchor.MiddleLeft);
            row.x += HudSkin.Size(here, 28f).x + HudSkin.Px(36);
            if (feedback.Length > 0)
            {
                string said = GameText.Get(feedback);
                HudSkin.Text(row, said, 22f, HudSkin.Red, TextAnchor.MiddleLeft);
                row.x += HudSkin.Size(said, 22f).x + HudSkin.Px(36);
            }
            // A talisman holds her in this container (rework 2.1): no transfer and no hunt until it burns away.
            if (session && session.SealedBox >= 0)
            {
                string held = GameText.Get("hider.sealed", Mathf.CeilToInt(session.SealLeft));
                HudSkin.Text(row, held, 22f, HudSkin.Red, TextAnchor.MiddleLeft);
                row.x += HudSkin.Size(held, 22f).x + HudSkin.Px(36);
            }
            // The countdown sits under the crosshair (DrawChoice); the map has no crosshair, so there it stays on this line.
            if (recovering && Mapping)
            {
                string wait = GameText.Get("hider.recovering", readyAt.Value - NetworkManager.ServerTime.Time);
                HudSkin.Text(row, wait, 20f, HudSkin.Faded(HudSkin.Paper, .7f), TextAnchor.MiddleLeft);
                row.x += HudSkin.Size(wait, 20f).x + HudSkin.Px(36);
            }
            // The chips from the right end inwards, quieter than the rooms: no key, they say which box to go by. (They
            // were on the rooms' line until 2026-12-04; that line now holds nine rooms and the page.) The line's own
            // words come first: a chip that would run into them is left out.
            float end = left + wide;
            for (int i = exits.Count - 1; i >= 0; i--)
            {
                string chip = GameText.Get("hider.via", Towards(Graph.AreaOf(Current), exits[i].area, false), UiText.Box(Graph, exits[i].gate));
                float width = HudSkin.Size(chip, 20f).x;
                end -= width;
                if (end < row.x) break;
                HudSkin.Text(new Rect(end, top, width + HudSkin.Px(8), row.height), chip, 20f,
                    HudSkin.Faded(GhostSight.Crossing, .8f), TextAnchor.MiddleLeft);
                end -= space;
            }
            float rule = top + HudSkin.Px(46);
            HudSkin.Bar(new Rect(left, rule, wide, HudSkin.Px(1)), HudSkin.Faded(HudSkin.Paper, .16f));
            if (recovering)
                HudSkin.Bar(new Rect(left, rule - HudSkin.Px(1), wide * (1f - Mathf.Clamp01((float)((readyAt.Value - NetworkManager.ServerTime.Time) /
                    Mathf.Max(.1f, readyLength.Value)))), HudSkin.Px(3)), HudSkin.Red);

            // The page that is up, in three rows: the ground floor, upstairs, the storehouse (the user, 2026-12-05:
            // “房间列表分成三行，一楼、二楼、土仓，能转移的房间在前面并高亮，其他的灰色”). The keys go to the rooms one
            // transfer away first (ViewRooms), so in each row those come first, in full; the rooms she can only look
            // into follow, grey. A room that holds a crossing box is in the crossing's colour with its arrows. The room
            // she is looking into is underlined. At the right end of the first row: the page and the wheel that turns it.
            int first = page * PerPage, last = Mathf.Min(ways.Count, first + PerPage);
            float key = HudSkin.Px(24), rowHigh = HudSkin.Px(RowHigh), label = HudSkin.Px(74);
            string paged = Pages > 1 ? GameText.Get("hider.page", page + 1, Pages) : "";
            float pagedWide = paged.Length > 0 ? HudSkin.KeysWidth(paged, 17f, HudSkin.Face.Sans) + space : 0f;
            for (int line = 0; line < BarAreas.Length; line++)
            {
                int area = BarAreas[line];
                row = new Rect(left, rule + HudSkin.Px(8) + rowHigh * line, wide, rowHigh);
                HudSkin.Text(new Rect(left, row.y, label, row.height), GameText.Get(AreaLabels[line]), 17f,
                    HudSkin.Faded(HudSkin.Paper, area == Graph.AreaOf(Current) ? .75f : .45f), TextAnchor.MiddleLeft, HudSkin.Face.Sans);
                float all = 0f, span = wide - label - (line == 0 ? pagedWide : 0f);
                for (int i = first; i < last; i++)
                    if (AreaOfRoom(ways[i]) == area) all += key + HudSkin.Size(badges[i] + UiText.Room(Graph, ways[i]), 21f).x + space;
                // All of this row's rooms on the page on one line: set smaller when there are many.
                float fit = all > span ? span / all : 1f, at = left + label;
                bool any = false;
                for (int i = first; i < last; i++)
                {
                    int n = ways[i];
                    if (AreaOfRoom(n) != area) continue;
                    any = true;
                    string name = badges[i] + UiText.Room(Graph, n);
                    bool reach = i < within, open = reach && !recovering && Available(n, out _) > 0;
                    var colour = badges[i].Length > 0 ? GhostSight.Crossing : HudSkin.Paper;
                    float named = HudSkin.Size(name, 21f).x;
                    HudSkin.Text(new Rect(at, row.y, key, row.height), (i - first + 1).ToString(), 19f * fit,
                        HudSkin.Faded(HudSkin.Pale, open ? 1f : reach ? .55f : .3f), TextAnchor.MiddleLeft, HudSkin.Face.Mono);
                    HudSkin.Text(new Rect(at + key * fit, row.y, wide, row.height), name, 21f * fit,
                        reach ? HudSkin.Faded(colour, open ? 1f : .55f) : HudSkin.Faded(Grey, .55f), TextAnchor.MiddleLeft);
                    if (n == room)
                        HudSkin.Bar(new Rect(at + key * fit, row.yMax - HudSkin.Px(4), named * fit, HudSkin.Px(2)), HudSkin.Faded(colour, .8f));
                    at += (key + named + space) * fit;
                }
                if (!any)
                    HudSkin.Text(new Rect(at, row.y, wide, row.height), "—", 18f, HudSkin.Faded(Grey, .35f), TextAnchor.MiddleLeft);
            }
            if (paged.Length > 0)
                HudSkin.Keys(new Rect(left + wide - pagedWide, rule + HudSkin.Px(8), pagedWide, rowHigh), paged, 17f,
                    HudSkin.Faded(HudSkin.Paper, .6f), TextAnchor.MiddleRight, HudSkin.Face.Sans);
            // With the talk key, when it is one (the user, 2026-12-05: she talks with the dead; VoiceChat).
            string help = GameText.Get(Mapping ? "hider.mapHelp" : "hider.help", session.Config.peekKey);
            if (!VoiceSettings.OpenMic) help += "   " + GameText.Get("hider.talk", VoiceChat.KeyName(session.Config.voiceKey));
            HudSkin.Keys(new Rect(left, Screen.height - HudSkin.Px(46), wide, HudSkin.Px(30)), help, 16f,
                HudSkin.Faded(HudSkin.Paper, .62f), TextAnchor.MiddleLeft, HudSkin.Face.Sans);
        }
    }
}
