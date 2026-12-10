using System;
using HakoOnna.Art;
using HakoOnna.Localization;
using HakoOnna.Rules;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;

namespace HakoOnna.Multiplayer
{
    public sealed partial class NetworkPlayer
    {
        // V1.4 3.7 (user 2026-11-29): this explorer's own record of the containers shown green on their map. Only what
        // this player knows: the ones they searched open themselves, and the ones a teammate opened that they have seen
        // since. Built from openBox, which every peer already receives; nothing new goes over the network.
        private bool[] openedOnMap = Array.Empty<bool>();
        private bool[] teammateOpened = Array.Empty<bool>();
        private int unseenTeammateBoxes;
        private float nextMapSight;
        private static readonly RaycastHit[] mapSightHits = new RaycastHit[16];
        private const float MapSightInterval = .2f;
        private Camera mapCamera;
        private Vector3 mapCenter;
        private float mapOrbit, mapElevation, mapZoom;
        // The user, 2026-12-05: WASD moves the open map (the explorer stands still); Space brings it back over them.
        private Vector3 mapPan;
        private const float MapPanReach = 45f;
        internal bool Mapping => mapCamera && mapCamera.enabled;
        // Rework 7.10: no map until someone has found the house plan (LocalSession.MapAvailable).
        private bool CanOpenMap => !taken && session.MapAvailable && (!IsServer || explorer.Role == Role.Explorer)
            && !grabFace && !IsBlackedOut && searching < 0 && requested < 0 && !safePanel;

        internal void ShowExplorerMap(bool open)
        {
            if (open && (!IsOwner || !CanOpenMap)) return;
            var map = session.Map;
            if (open)
            {
                if (!mapCamera)
                {
                    mapCamera = new GameObject("Explorer map camera").AddComponent<Camera>();
                    // The pawn changes height when crouching. Keep the map camera in map space.
                    mapCamera.transform.SetParent(map.transform, false);
                    mapCamera.clearFlags = CameraClearFlags.SolidColor;
                    mapCamera.backgroundColor = new Color(.025f, .032f, .04f);
                    mapCamera.farClipPlane = 100;
                    mapCamera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
                }
                map.SetExplorerView(true);
                map.Show(true);
                map.Explode(config.mapFloorGap, 0);
                for (int box = 0, count = SizeMapRecord(); box < count; box++)
                    if (openedOnMap[box]) map.Tint(box, OpenedColour(box));
                int room = session.Routes.RoomAt(transform.position);
                FilterExplorerMap(room >= 0 && session.Routes.rooms[room].floor == 1 ? 1 : 0);
                mapOrbit = yaw;
                mapElevation = 55;
                mapZoom = config.mapOrbitDistance;
                mapCenter = MapTarget(room);
                mapPan = Vector3.zero;
            }
            else
            {
                map.Highlight(-1);
                map.Show(false);
            }
            // Closed without ever having been open (no map camera yet): nothing to switch back.
            if (mapCamera) mapCamera.enabled = open;
            playerCamera.enabled = !open;
        }

        private void FilterExplorerMap(int floor)
        {
            var map = session.Map;
            map.ShowGroup(0, floor != 1);
            map.ShowGroup(1, floor != 0);
            map.ShowGroup(2, floor != 1);
        }

        private Vector3 MapTarget(int room)
        {
            var map = session.Map;
            var anchor = room >= 0 ? map.roomAnchors[room] : null;
            return anchor && anchor.gameObject.activeInHierarchy ? anchor.position
                : new Vector3(transform.position.x, map.transform.position.y, transform.position.z);
        }

        private void UpdateExplorerMap(Keyboard keyboard, Mouse mouse)
        {
            if (keyboard != null)
            {
                if (keyboard.zKey.wasPressedThisFrame) FilterExplorerMap(0);
                if (keyboard.xKey.wasPressedThisFrame) FilterExplorerMap(1);
                if (keyboard.cKey.wasPressedThisFrame) FilterExplorerMap(2);
                var pan = new Vector2(
                    (keyboard.dKey.isPressed ? 1 : 0) - (keyboard.aKey.isPressed ? 1 : 0),
                    (keyboard.wKey.isPressed ? 1 : 0) - (keyboard.sKey.isPressed ? 1 : 0));
                if (pan.sqrMagnitude > 0f)
                {
                    // Along the ground as the map is turned: W is up the screen.
                    float speed = mapZoom * (keyboard.leftShiftKey.isPressed ? 1.6f : .8f);
                    var step = Quaternion.Euler(0f, mapOrbit, 0f) * new Vector3(pan.x, 0f, pan.y).normalized;
                    mapPan = Vector3.ClampMagnitude(mapPan + step * speed * Time.unscaledDeltaTime, MapPanReach);
                }
                if (keyboard.spaceKey.wasPressedThisFrame) mapPan = Vector3.zero;
            }
            if (mouse != null)
            {
                if (mouse.rightButton.isPressed)
                {
                    var delta = mouse.delta.ReadValue();
                    mapOrbit += delta.x * .35f;
                    mapElevation = Mathf.Clamp(mapElevation - delta.y * .35f, 15, 85);
                }
                mapZoom = Mathf.Clamp(mapZoom - mouse.scroll.ReadValue().y * .025f, 10, 70);
            }
            int room = session.Routes.RoomAt(transform.position);
            session.Map.Highlight(room);
            mapCenter = Vector3.Lerp(mapCenter, MapTarget(room) + mapPan, 1 - Mathf.Exp(-6 * Time.unscaledDeltaTime));
            var rotation = Quaternion.Euler(mapElevation, mapOrbit, 0);
            mapCamera.transform.SetPositionAndRotation(mapCenter - rotation * Vector3.forward * mapZoom, rotation);
        }

        private void DrawExplorerMap()
        {
            var map = session.Map;
            DrawMapDoors();   // NetworkPlayer.MapDoors.cs
            for (int i = 0; i < map.roomAnchors.Length; i++)
                if (map.roomHighlights[i]) DrawMapLabel(map.roomAnchors[i], UiText.Room(session.Routes, i));
            for (int i = 0; i < map.landmarks.Length; i++)
                DrawMapLabel(map.landmarks[i], UiText.Landmark(map.landmarkLabels[i]));
            DrawMapExtras();   // NetworkPlayer.Minimap.cs: the well, the incinerator, the ways, the sound range
            DrawMapSelf();
            DrawMapLegend();
            HudSkin.Fall(new Rect(0, Screen.height - HudSkin.Px(130), Screen.width, HudSkin.Px(130)), .7f);
            HudSkin.Line(HudSkin.Px(56), Screen.height - HudSkin.Px(62), Screen.width - HudSkin.Px(112), HudSkin.Faded(HudSkin.Paper, .25f));
            HudSkin.Keys(new Rect(HudSkin.Px(56), Screen.height - HudSkin.Px(54), Screen.width - HudSkin.Px(112), HudSkin.Px(32)),
                GameText.Get("map.help", config.explorerMapKey), 17f, HudSkin.Faded(HudSkin.Paper, .72f),
                TextAnchor.MiddleCenter, HudSkin.Face.Sans);
        }

        private void DrawMapLabel(Transform anchor, string label)
        {
            if (!anchor || !anchor.gameObject.activeInHierarchy) return;
            var p = mapCamera.WorldToScreenPoint(anchor.position + Vector3.up);
            if (p.z > 0) UiText.Tag(p.x, Screen.height - p.y, label);
        }

        private void ResetMapRecord()
        {
            openedOnMap = Array.Empty<bool>();
            teammateOpened = Array.Empty<bool>();
            unseenTeammateBoxes = 0;
        }

        // Sized on first use, once the session knows its containers.
        private int SizeMapRecord()
        {
            int count = session && session.Containers != null ? session.Containers.Length : 0;
            if (openedOnMap.Length != count)
            {
                openedOnMap = new bool[count];
                teammateOpened = new bool[count];
                unseenTeammateBoxes = 0;
            }
            return count;
        }

        // Every peer runs this for every explorer whose open container changes (ShowOpenBox). openBox only names a
        // container once a search has finished and it opened: unlocking it, or being pulled into an occupied one,
        // never gets here.
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // The shot tool's map keys (ItemShots): the map moved by `by` metres, as W A S D move it.
        internal void TestPanMap(Vector3 by) => mapPan = Vector3.ClampMagnitude(mapPan + by, MapPanReach);
#endif

        internal void RecordOpenedOnMap(int box)
        {
            // The server keeps who opened what, for a player who comes back (LocalSession.Rejoin.cs).
            if (IsServer && session) session.NoteOpened(MatchId, box);
            if (IsOwner)
            {
                MarkOpenedOnMap(box);
                return;
            }
            var client = NetworkManager ? NetworkManager.LocalClient : null;
            var own = client != null ? client.PlayerObject : null;
            if (own && own.TryGetComponent<NetworkPlayer>(out var me) && me != this) me.NoteTeammateOpened(box);
        }

        private void MarkOpenedOnMap(int box)
        {
            if (box < 0 || box >= SizeMapRecord() || openedOnMap[box]) return;
            openedOnMap[box] = true;
            if (teammateOpened[box])
            {
                teammateOpened[box] = false;
                unseenTeammateBoxes--;
            }
            if (Mapping) session.Map.Tint(box, OpenedColour(box));
        }

        // A container this player searched: blue while it still holds something, green once empty (the user,
        // 2026-12-05; LocalSession.BoxHolds.cs).
        private Color OpenedColour(int box) => session.BoxHolds(box) ? HouseMapProxy.ExplorerLeft : HouseMapProxy.ExplorerOpened;

        // Every screen's own explorer, as the server tells that a container went empty or holds something again.
        internal void RetintMapBox(int box)
        {
            if (IsOwner && Mapping && box >= 0 && box < openedOnMap.Length && openedOnMap[box]) session.Map.Tint(box, OpenedColour(box));
        }

        // A teammate opened it: it stays yellow until this player sees it, then or later.
        internal void NoteTeammateOpened(int box)
        {
            if (box < 0 || box >= SizeMapRecord() || openedOnMap[box] || teammateOpened[box]) return;
            teammateOpened[box] = true;
            unseenTeammateBoxes++;
        }

        // Owner, right after the camera is placed (LateUpdate). The open map covers the screen, so nothing is seen
        // while it is up, nor while grabbed or blacked out.
        private void UpdateMapSight()
        {
            if (unseenTeammateBoxes == 0 || Mapping || taken || grabFace || IsBlackedOut ||
                Time.unscaledTime < nextMapSight) return;
            nextMapSight = Time.unscaledTime + MapSightInterval;
            CheckMapSight();
        }

        internal void CheckMapSight()
        {
            var sight = playerCamera.transform;
            var physics = gameObject.scene.GetPhysicsScene();
            for (int box = 0; box < teammateOpened.Length; box++)
                if (teammateOpened[box] && SeesContainer(physics, sight, box)) MarkOpenedOnMap(box);
        }

        // Seen: within mapSeenRange of the eye, on screen and not behind anything, checked at its middle and, failing
        // that, near its top (a low chest behind a low table).
        private bool SeesContainer(PhysicsScene physics, Transform sight, int box)
        {
            var visual = session.Containers[box];
            var shape = visual ? visual.GetComponentInChildren<Collider>() : null;
            if (!shape) return false;
            var bounds = shape.bounds;
            if (Vector3.Distance(sight.position, bounds.ClosestPoint(sight.position)) > config.mapSeenRange) return false;
            var top = new Vector3(bounds.center.x, bounds.max.y - Mathf.Min(.05f, bounds.extents.y), bounds.center.z);
            return SeesPoint(physics, sight, bounds.center, visual) || SeesPoint(physics, sight, top, visual);
        }

        private bool SeesPoint(PhysicsScene physics, Transform sight, Vector3 point, ContainerVisual visual)
        {
            // On screen: inside the player camera's view, worked out without rendering (batch players have no window).
            var inView = Quaternion.Inverse(sight.rotation) * (point - sight.position);
            float aspect = playerCamera.aspect;
            if (!(aspect > .5f && aspect < 4f)) aspect = 16f / 9f;
            float slope = Mathf.Tan(playerCamera.fieldOfView * .5f * Mathf.Deg2Rad);
            if (inView.z <= .05f || Mathf.Abs(inView.y) > inView.z * slope || Mathf.Abs(inView.x) > inView.z * slope * aspect)
                return false;
            // Not behind anything: the first thing on the line is the container. People don't count, so a teammate
            // kneeling at it doesn't hide it (on the host every player's controller is solid).
            float distance = inView.magnitude;
            int count = physics.Raycast(sight.position, (point - sight.position) / distance, mapSightHits, distance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            Collider first = null;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                var hit = mapSightHits[i];
                if (hit.distance >= nearest || hit.collider is CharacterController) continue;
                nearest = hit.distance;
                first = hit.collider;
            }
            return first && first.GetComponentInParent<ContainerVisual>() == visual;
        }

        // The minimap draws from this too (NetworkPlayer.Minimap.cs), so it has to exist in release players.
        internal bool MapShowsOpened(int box) => box >= 0 && box < openedOnMap.Length && openedOnMap[box];

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal bool MapHeardOpened(int box) => box >= 0 && box < teammateOpened.Length && teammateOpened[box];
#endif
    }
}
