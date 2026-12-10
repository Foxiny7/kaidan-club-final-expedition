using System.Collections.Generic;
using HakoOnna.Art;
using HakoOnna.Localization;
using HakoOnna.Rules;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Rework 7.10 (the user, 2026-12-01): once the team has the house plan, the top-left minimap and, on the Tab map,
    // the routes and the player's own sound range. Redrawn 2026-12-03 after "都做的太简单了，能不能做高级复杂一点？".
    // - The minimap: a disc showing the floor the player is on, from a drawn plan of the house (Resources/Map, painted
    //   by Tools~/minimap_plan.py from the generator's own rooms, walls, doors, tatami and the furniture's and garden's
    //   tops). The shader MinimapCompose turns it round the player and draws over it the room the player is in, the
    //   containers amber / jade as this player knows them (V1.4 3.7), the ways (their dashes run toward the place), how
    //   far the steps carry, the view cone and the compass ticks. On top: the task points' icons (a place the way leads
    //   to has a halo and its distance, and stays pinned on the rim when it is off the disc), the player's arrow, north,
    //   the floor and room under the disc and a scale. Never her, the things, the teammates.
    // - The way: the shortest walk (HouseNav), through doors that open; one a key opens is in the way only while it is
    //   locked, and then the way stops at it (7.10 【建议】). A way is drawn only once the step can be done there now
    //   (LocalSession.TaskPlace; the user, 2026-12-03).
    // - The sound range (7.10 【建议】: walking, running, crouching): her ears in the game are the footsteps' own
    //   sound, which carries as far for a walk as for a run (the run is louder, and feeds her energy within the same
    //   hearingRange), and crouching carries crouchStepRange of that.
    // Each player's own settings: MapSettings (the settings page's 地图).
    public sealed partial class NetworkPlayer
    {
        private const float RouteInterval = .4f, StepRangeFallback = 12f;
        private int minimapFrame = -10, minimapFloor;
        private float minimapTurn;
        private Vector3 minimapAt;
        private float nextRoute;
        private int routeCount;
        private readonly List<Vector3>[] routes = { new List<Vector3>(), new List<Vector3>() };
        private readonly List<int>[] routeFloors = { new List<int>(), new List<int>() };
        private readonly bool[] routeBlocked = new bool[2];
        private readonly Vector3[] routeEnds = new Vector3[2];
        private readonly Ending[] routeKinds = new Ending[2];   // whose way each is: its colour (RouteColour, NetworkPlayer.TaskPanel.cs)
        private static Texture2D mapDisc, mapArrow, mapRing;
        // The places' icons (drawn here, like the arrow): 金庫 a safe with its dial, 表門 a roofed gate, 井 the
        // character's own shape, 焚烧炉 a flame, 柴棚 logs under a roof, and a padlock where a way stops at a locked door.
        // The guide markers' four (NetworkPlayer.Marks.cs; the user, 2026-12-04): an oil lamp with its flame, a chest
        // with a padlock hanging on it, a door with a keyhole, a glass door with its panes.
        private enum MapIcon { Safe, Gate, Well, Fire, Shed, Locked, Lamp, BoxLock, RoomDoor, GardenDoor }
        private static readonly Texture2D[] mapIcons = new Texture2D[10];
        private readonly List<Vector2> placedIcons = new List<Vector2>();
        private readonly List<(Vector3 world, string name, MapIcon icon)> mapPlaces = new List<(Vector3, string, MapIcon)>();
        private readonly List<Vector2> wayPoints = new List<Vector2>();
        private int shotRing = -1;   // MinimapShots: the ring as if walking (0), running (1) or crouching (2); -1: as one moves

        // The plan: two pictures (1F with the yards and the storehouse, 2F) and where they lie (MinimapPlan.json).
        [System.Serializable]
        private sealed class PlanRoom
        {
            public string id;
            public int floor;
            public float minX, minZ, maxX, maxZ;
        }

        [System.Serializable]
        private sealed class PlanInfo
        {
            public float minX, minZ, sizeX, sizeZ, ppm;
            public string[] floors;
            public PlanRoom[] rooms;
        }

        private static PlanInfo planInfo;
        private static Texture2D[] planFloors;
        private static Material planMaterial;
        private static bool planTried;
        private static readonly Vector4[] planBoxes = new Vector4[64], planBoxStates = new Vector4[64];
        private static readonly Vector4[] planSegs = new Vector4[64], planSegInfo = new Vector4[64], planWayColours = new Vector4[2];
        private static readonly int WayColoursId = Shader.PropertyToID("_WayColors");
        private static readonly int PlanId = Shader.PropertyToID("_Plan"), ViewId = Shader.PropertyToID("_View"),
            TurnId = Shader.PropertyToID("_Turn"), LookId = Shader.PropertyToID("_Look"), HereId = Shader.PropertyToID("_Here"),
            SoundId = Shader.PropertyToID("_Sound"), BoxCountId = Shader.PropertyToID("_BoxCount"),
            BoxesId = Shader.PropertyToID("_Boxes"), BoxStateId = Shader.PropertyToID("_BoxState"),
            SegCountId = Shader.PropertyToID("_SegCount"), SegsId = Shader.PropertyToID("_Segs"), SegInfoId = Shader.PropertyToID("_SegInfo");
        private Vector4[] boxFootprints;   // each container: centre x, z and half its size, in the house's coordinates
        private int[] boxFloors;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal void ShotRing(int step) => shotRing = step;
        internal void ShotMap(bool open) => ShowExplorerMap(open);
        internal bool ShotMinimapDrawn => planMaterial && Time.frameCount - minimapFrame <= 2;
        internal int ShotRoutes => routeCount;
        internal bool ShotRouteBlocked(int route) => routeBlocked[route];
        internal float ShotRouteLength(int route) => HouseNav.Length(routes[route]);
        internal Vector3 ShotRouteEnd(int route) => routeEnds[route];
#endif

        private bool ShowsMinimap => IsOwner && session && session.Map && session.Routes && session.MapAvailable && !session.MatchOver &&
            (!IsServer || explorer.Role == Role.Explorer) && !Mapping && !taken && !escaped && !grabFace && !IsBlackedOut &&
            !safePanel && !heldInHunt;

        // LateUpdate, the owner: the ways, and where the minimap stands this frame.
        private void UpdateMinimap()
        {
            UpdateMarks();   // NetworkPlayer.Marks.cs: they stand with or without the house plan
            bool shown = ShowsMinimap;
            if (shown || Mapping) UpdateRoutes();
            if (!shown || Application.isBatchMode || !LoadPlan()) return;
            minimapAt = transform.position;
            minimapFloor = session.FloorAt(minimapAt + Vector3.up * .3f);
            minimapTurn = MapSettings.Turns ? yaw : 0f;
            minimapFrame = Time.frameCount;
        }

        // Nothing of this pawn's own to put away: the plan, its shader and the icons are shared.
        private void ReleaseMinimap()
        {
            boxFootprints = null;
            boxFloors = null;
            ReleaseMarks();   // NetworkPlayer.Marks.cs
        }

        private static bool LoadPlan()
        {
            if (planTried) return planMaterial;
            planTried = true;
            var text = Resources.Load<TextAsset>("Map/MinimapPlan");
            var shader = Resources.Load<Shader>("Shaders/MinimapCompose");
            if (!text || !shader || !shader.isSupported)
            {
                Debug.LogWarning("[Minimap] The plan (Resources/Map/MinimapPlan) or its shader is missing: no minimap.");
                return false;
            }
            planInfo = JsonUtility.FromJson<PlanInfo>(text.text);
            if (planInfo == null || planInfo.floors == null || planInfo.floors.Length == 0 || planInfo.sizeX <= 0f || planInfo.sizeZ <= 0f)
            {
                Debug.LogWarning("[Minimap] Resources/Map/MinimapPlan.json says nothing usable: no minimap.");
                return false;
            }
            planFloors = new Texture2D[planInfo.floors.Length];
            for (int i = 0; i < planFloors.Length; i++) planFloors[i] = Resources.Load<Texture2D>("Map/" + planInfo.floors[i]);
            planMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            return true;
        }

        // The way to each open route's place, a few times a second.
        private void UpdateRoutes()
        {
            var nav = session.Nav;   // the first call starts building the walking mesh
            if (Time.unscaledTime < nextRoute) return;
            nextRoute = Time.unscaledTime + RouteInterval;
            routeCount = 0;
            if (!MapSettings.Route) return;
            for (var route = Ending.Escape; route <= Ending.Kill && routeCount < routes.Length; route++)
            {
                if (!session.RouteOpen(route) || session.RouteIsVoid(route) ||
                    !session.TaskPlace(route, kind => Carried(kind) > 0, out var place)) continue;
                var corners = routes[routeCount];
                if (!nav.Route(transform.position, place, corners, out routeBlocked[routeCount])) continue;
                routeEnds[routeCount] = place;
                routeKinds[routeCount] = route;
                var floors = routeFloors[routeCount];
                floors.Clear();
                foreach (var corner in corners) floors.Add(session.FloorAt(corner + Vector3.up * .3f));
                routeCount++;
            }
        }

        // A point in the house's own coordinates (Gameplay's: the plan's and the generator's).
        private Vector3 House(Vector3 world)
        {
            var frame = session.Map ? session.Map.transform.parent : null;
            return frame ? frame.InverseTransformPoint(world) : world;
        }

        // A point of the house on the map model (the house's copy 300 m under it), upstairs lifted as the Tab map
        // lifts it.
        private Vector3 MapPoint(Vector3 world, int floor)
        {
            var map = session.Map;
            var house = map.transform.parent;
            var local = house ? house.InverseTransformPoint(world) : world;
            if (floor == 1 && map.groups.Length > 1 && map.groups[1]) local += map.groups[1].localPosition;
            return map.transform.TransformPoint(local);
        }

        // How far this explorer's steps carry (see the top of the file).
        private float StepRange(bool crouched)
        {
            float range = normalStepRange > 0f ? normalStepRange : StepRangeFallback;
            return crouched ? range * config.crouchStepRange : range;
        }

        // The containers' footprints, once a match (they never move).
        private void MeasureBoxes()
        {
            var boxes = session.Containers;
            int count = boxes != null ? boxes.Length : 0;
            if (boxFootprints != null && boxFootprints.Length == count) return;
            boxFootprints = new Vector4[count];
            boxFloors = new int[count];
            for (int i = 0; i < count; i++)
            {
                if (!boxes[i])
                {
                    boxFloors[i] = -1;
                    continue;
                }
                var shape = boxes[i].GetComponentInChildren<Collider>();
                var bounds = shape ? shape.bounds : new Bounds(boxes[i].transform.position, Vector3.one * .8f);
                var centre = House(bounds.center);
                boxFootprints[i] = new Vector4(centre.x, centre.z, Mathf.Max(.2f, bounds.extents.x * .85f), Mathf.Max(.2f, bounds.extents.z * .85f));
                boxFloors[i] = session.FloorAt(bounds.center);
            }
        }

        // The room the player is in, as a rectangle of the plan (all 0: in none).
        private Vector4 HereRect()
        {
            var graph = session.Routes;
            int room = graph ? graph.RoomAt(minimapAt) : -1;
            if (room < 0 || planInfo.rooms == null) return Vector4.zero;
            string id = graph.rooms[room].id;
            foreach (var r in planInfo.rooms)
                if (r.id == id) return new Vector4(r.minX, r.minZ, r.maxX, r.maxZ);
            return Vector4.zero;
        }

        // ---------------------------------------------------------------- the minimap on the HUD

        // From DrawPlayerHud.
        private void DrawMinimap()
        {
            if (Time.frameCount - minimapFrame > 2 || !ShowsMinimap || !planMaterial) return;
            var rect = MinimapSpace;
            float alpha = MapSettings.Opacity, metres = MapSettings.Metres;
            var centre = rect.center;
            float radius = rect.width / 2f, scale = radius / metres;
            var here = House(minimapAt);
            float turn = minimapTurn * Mathf.Deg2Rad, cos = Mathf.Cos(turn), sin = Mathf.Sin(turn);
            if (Event.current.type == EventType.Repaint) DrawPlanDisc(rect, here, metres, alpha);
            DrawMinimapDoors(centre, radius, here, cos, sin, scale, alpha);   // NetworkPlayer.MapDoors.cs
            Vector2 At(Vector3 world)
            {
                var p = House(world);
                float dx = p.x - here.x, dz = p.z - here.z;
                return new Vector2(centre.x + (dx * cos - dz * sin) * scale, centre.y - (dx * sin + dz * cos) * scale);
            }

            // North's letter, inside the rim; its place is taken first, so nothing is put over it.
            float rim = radius * .8f, northAngle = -turn;
            var mark = centre + RimDirection(northAngle) * rim;
            placedIcons.Clear();
            placedIcons.Add(centre);   // the player's arrow
            placedIcons.Add(mark);
            placedRects.Clear();
            placedRects.Add(Around(centre, HudSkin.Px(19f) * 1.3f));
            placedRects.Add(Around(mark, HudSkin.Px(17f) * 1.25f));

            // The places. The destinations first, so they stay where they are and the others step aside. Those off the
            // disc go on its rim; two pointing about the same way are pushed apart along it, and off north's letter.
            CollectPlaces(true);
            rimGoals.Clear();
            foreach (var (world, name, icon) in mapPlaces)
            {
                if (!IsGoal(world)) continue;
                bool onFloor = session.FloorAt(world + Vector3.up * .3f) == minimapFloor;
                var at = At(world);
                var off = at - centre;
                if (off.magnitude <= rim) MinimapPoint(rect, at, name, icon, true, onFloor, alpha, GoalDistance(world), GoalColour(world));
                else rimGoals.Add(new RimGoal
                {
                    angle = Mathf.Atan2(off.x, -off.y), name = name, icon = icon, onFloor = onFloor, distance = GoalDistance(world), colour = GoalColour(world),
                });
            }
            if (rimGoals.Count > 0)
            {
                rimGoals.Add(new RimGoal { angle = northAngle, fixedAngle = true });
                SpreadOnRim(rimGoals, HudSkin.Px(20f) * 2f / rim);
                foreach (var goal in rimGoals)
                    if (!goal.fixedAngle)
                    {
                        var direction = RimDirection(goal.angle);
                        MinimapPoint(rect, centre + direction * rim, goal.name, goal.icon, true, goal.onFloor, alpha, goal.distance, goal.colour, direction);
                    }
            }
            foreach (var (world, name, icon) in mapPlaces)
                if (!IsGoal(world))
                    MinimapPoint(rect, At(world), name, icon, false, session.FloorAt(world + Vector3.up * .3f) == minimapFloor, alpha, -1f, HudSkin.Paper);
            // What the guide markers point at (NetworkPlayer.Marks.cs; the user, 2026-12-04): the same icons, no words
            // (the marker on the screen has the metres).
            for (int k = 0; k < MarkKinds; k++)
                if (markOn[k])
                    MinimapPoint(rect, At(markGround[k]), null, MarkIcons[k], false, session.FloorAt(markGround[k] + Vector3.up * .3f) == minimapFloor,
                        alpha, -1f, HudSkin.Paper);
            if (MapSettings.Route)
                for (int r = 0; r < routeCount; r++)
                    if (routeBlocked[r] && routes[r].Count > 0)
                        MinimapPoint(rect, At(routes[r][routes[r].Count - 1]), GameText.Get("map.locked"), MapIcon.Locked, false, true, alpha, -1f, HudSkin.Pale);

            float markSize = HudSkin.Px(17f);
            Backing(mark, markSize * 1.25f, .75f * alpha);
            HudSkin.Text(new Rect(mark.x - markSize, mark.y - markSize / 2f - HudSkin.Px(1), markSize * 2f, markSize), GameText.Get("map.north"),
                12f, HudSkin.Faded(new Color(.92f, .3f, .24f), alpha), TextAnchor.MiddleCenter, HudSkin.Face.Sans);

            // The player, in the middle: facing up when the map turns, else turned as they face.
            if (Event.current.type == EventType.Repaint)
            {
                float size = HudSkin.Px(19f);
                var keepMatrix = GUI.matrix;
                var keepColor = GUI.color;
                GUI.color = HudSkin.Faded(HudSkin.Paper, .16f * alpha);
                GUI.DrawTexture(new Rect(centre.x - size * 1.3f, centre.y - size * 1.3f, size * 2.6f, size * 2.6f), Disc());
                GUIUtility.RotateAroundPivot(yaw - minimapTurn, centre);
                GUI.color = HudSkin.Faded(HudSkin.Ink, .9f * alpha);
                GUI.DrawTexture(new Rect(centre.x - size * .64f, centre.y - size * .64f, size * 1.28f, size * 1.28f), Arrow());
                GUI.color = HudSkin.Faded(HudSkin.Paper, alpha);
                GUI.DrawTexture(new Rect(centre.x - size / 2f, centre.y - size / 2f, size, size), Arrow());
                GUI.matrix = keepMatrix;
                GUI.color = keepColor;
            }

            DrawMinimapPlate(rect, alpha);
            DrawScale(rect, scale, alpha);
        }

        // The disc itself: the plan, turned and cut by the shader, with what it draws over it.
        private void DrawPlanDisc(Rect rect, Vector3 here, float metres, float alpha)
        {
            int floor = Mathf.Clamp(minimapFloor, 0, planFloors.Length - 1);
            var plan = planFloors[floor];
            if (!plan) return;
            var m = planMaterial;
            float turn = minimapTurn * Mathf.Deg2Rad, facing = (yaw - minimapTurn) * Mathf.Deg2Rad;
            m.SetVector(PlanId, new Vector4(planInfo.minX, planInfo.minZ, 1f / planInfo.sizeX, 1f / planInfo.sizeZ));
            m.SetVector(ViewId, new Vector4(here.x, here.z, metres, rect.width));
            m.SetVector(TurnId, new Vector4(Mathf.Cos(turn), Mathf.Sin(turn), -turn, Time.unscaledTime % 1000f));
            m.SetVector(LookId, new Vector4(Mathf.Sin(facing), Mathf.Cos(facing), 1f, alpha));
            m.SetVector(HereId, HereRect());

            // How far the steps carry, while moving: the ripples come quicker for a run, slower crouched.
            bool moving = MapSettings.Sound && ((move.sqrMagnitude > 0f && requested < 0) || shotRing >= 0);
            if (moving)
            {
                var step = shotRing >= 0 ? (Gait)shotRing : gait;
                bool crouched = step == Gait.Crouch, running = step == Gait.Run && !exhausted.Value;
                float rate = crouched ? .55f : running ? 1.3f : .85f;
                m.SetVector(SoundId, new Vector4(StepRange(crouched), Mathf.Repeat(Time.unscaledTime * rate, 1f), crouched ? .6f : running ? 1f : .8f, 0f));
            }
            else m.SetVector(SoundId, Vector4.zero);

            // The containers on this floor.
            MeasureBoxes();
            int boxes = 0;
            for (int i = 0; i < boxFootprints.Length && boxes < planBoxes.Length; i++)
            {
                if (boxFloors[i] != minimapFloor) continue;
                planBoxes[boxes] = boxFootprints[i];
                planBoxStates[boxes] = new Vector4(MapShowsOpened(i) ? session.BoxHolds(i) ? 3f : 2f : 1f, 0f, 0f, 0f);
                boxes++;
            }
            m.SetFloat(BoxCountId, boxes);
            m.SetVectorArray(BoxesId, planBoxes);
            m.SetVectorArray(BoxStateId, planBoxStates);

            // The ways, each in its route's colour (the user, 2026-12-03): what lies on another floor fainter.
            int segments = 0;
            if (MapSettings.Route)
                for (int r = 0; r < routeCount; r++)
                {
                    var corners = routes[r];
                    var floors = routeFloors[r];
                    var colour = RouteColour(routeKinds[r]);
                    planWayColours[r] = new Vector4(colour.r, colour.g, colour.b, 1f);
                    float along = 0f;
                    for (int i = 1; i < corners.Count && segments < planSegs.Length; i++)
                    {
                        Vector3 a = House(corners[i - 1]), b = House(corners[i]);
                        bool onFloor = floors[i - 1] == minimapFloor && floors[i] == minimapFloor;
                        planSegs[segments] = new Vector4(a.x, a.z, b.x, b.z);
                        planSegInfo[segments] = new Vector4(along, onFloor ? 1f : .35f, r, 0f);
                        along += Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
                        segments++;
                    }
                }
            m.SetFloat(SegCountId, segments);
            m.SetVectorArray(SegsId, planSegs);
            m.SetVectorArray(SegInfoId, planSegInfo);
            m.SetVectorArray(WayColoursId, planWayColours);
            Graphics.DrawTexture(rect, plan, m);
        }

        // Under the disc: the floor in a small box, then the room's name.
        private void DrawMinimapPlate(Rect rect, float alpha)
        {
            var graph = session.Routes;
            int room = graph ? graph.RoomAt(minimapAt) : -1;
            string floor = GameText.Get(minimapFloor == 1 ? "map.floor1" : "map.floor0");
            string name = room >= 0 ? UiText.Room(graph, room) : null;
            float pad = HudSkin.Px(8f), height = HudSkin.Px(24f);
            var floorSize = HudSkin.Size(floor, 12f, HudSkin.Face.Sans);
            var nameSize = name != null ? HudSkin.Size(name, 14f, HudSkin.Face.Sans) : Vector2.zero;
            float badge = floorSize.x + pad * 1.4f;
            float width = badge + (name != null ? pad + nameSize.x + pad : 0f);
            var plate = new Rect(rect.center.x - width / 2f, rect.yMax + HudSkin.Px(4f), width, height);
            HudSkin.Bar(plate, HudSkin.Faded(HudSkin.Ink, .72f * alpha));
            var box = new Rect(plate.x, plate.y, badge, height);
            HudSkin.Bar(box, HudSkin.Faded(HudSkin.Red, .55f * alpha));
            HudSkin.Bar(new Rect(box.x, box.yMax - HudSkin.Px(2f), box.width, HudSkin.Px(2f)), HudSkin.Faded(HudSkin.Pale, alpha));
            HudSkin.Text(box, floor, 12f, HudSkin.Faded(HudSkin.Paper, alpha), TextAnchor.MiddleCenter, HudSkin.Face.Sans);
            if (name != null)
                HudSkin.Text(new Rect(box.xMax + pad, plate.y, nameSize.x + pad, height), name, 14f, HudSkin.Faded(HudSkin.Paper, .92f * alpha),
                    TextAnchor.MiddleLeft, HudSkin.Face.Sans);
        }

        // A scale in the disc's lower right corner: 5 m (10 m when zoomed out far).
        private static void DrawScale(Rect rect, float scale, float alpha)
        {
            float metres = 5f * scale >= HudSkin.Px(22f) ? 5f : 10f;
            float length = metres * scale, line = HudSkin.Px(2f), tick = HudSkin.Px(6f);
            float x1 = rect.xMax - HudSkin.Px(2f), x0 = x1 - length, y = rect.yMax - HudSkin.Px(3f);
            var colour = HudSkin.Faded(HudSkin.Paper, .8f * alpha);
            HudSkin.Bar(new Rect(x0, y - line, length, line), colour);
            HudSkin.Bar(new Rect(x0, y - tick, line, tick), colour);
            HudSkin.Bar(new Rect(x1 - line, y - tick, line, tick), colour);
            HudSkin.Text(new Rect(x0 - HudSkin.Px(30f), y - tick - HudSkin.Px(17f), length + HudSkin.Px(30f), HudSkin.Px(16f)),
                GameText.Get("map.metres", metres), 11f, colour, TextAnchor.LowerRight, HudSkin.Face.Sans);
        }

        // The task places this explorer's maps mark (the woodshed only while a way leads there).
        private void CollectPlaces(bool withShed)
        {
            mapPlaces.Clear();
            if (session.Safe) mapPlaces.Add((session.Safe.transform.position, UiText.Landmark("金庫"), MapIcon.Safe));
            if (session.Gate) mapPlaces.Add((session.GatePoint, UiText.Landmark("表門"), MapIcon.Gate));
            if (session.Well) mapPlaces.Add((session.WellPoint, GameText.Get("hud.wellMark"), MapIcon.Well));
            if (session.Incinerator) mapPlaces.Add((session.FirePoint, GameText.Get("map.incinerator"), MapIcon.Fire));
            if (withShed && session.HasShed && IsGoal(session.ShedPoint)) mapPlaces.Add((session.ShedPoint, GameText.Get("map.shed"), MapIcon.Shed));
        }

        // Where an icon goes: its own place, or, when one already drawn this frame is in the way, a step below it (above,
        // where below would leave `keepIn`).
        private Vector2 Free(Vector2 at, float size, float step, Rect keepIn = default)
        {
            bool Clash(Vector2 spot)
            {
                foreach (var other in placedIcons)
                    if (Mathf.Abs(other.x - spot.x) < size * 1.55f && Mathf.Abs(other.y - spot.y) < size * 1.55f) return true;
                return false;
            }
            bool bounded = keepIn.width > 0f;
            var chosen = at;
            for (int k = 0; k < 7; k++)
            {
                // 0, +1, -1, +2, -2, … steps
                var spot = new Vector2(at.x, at.y + step * ((k + 1) / 2) * (k % 2 == 1 ? 1f : -1f));
                if (bounded && (spot.y < keepIn.yMin || spot.y > keepIn.yMax)) continue;
                if (Clash(spot)) continue;
                chosen = spot;
                break;
            }
            placedIcons.Add(chosen);
            return chosen;
        }

        // Where an open route's way ends (not at a locked door): its place is lit.
        private bool IsGoal(Vector3 world)
        {
            for (int r = 0; r < routeCount; r++)
                if (!routeBlocked[r] && (routeEnds[r] - world).sqrMagnitude < .01f) return true;
            return false;
        }

        // How far the way to this place walks, in whole metres (-1: no way leads there).
        private float GoalDistance(Vector3 world)
        {
            for (int r = 0; r < routeCount; r++)
                if (!routeBlocked[r] && (routeEnds[r] - world).sqrMagnitude < .01f) return Mathf.Round(HouseNav.Length(routes[r]));
            return -1f;
        }

        // The colour of the route whose way leads to this place (the user, 2026-12-03: a colour per route).
        private Color GoalColour(Vector3 world)
        {
            for (int r = 0; r < routeCount; r++)
                if (!routeBlocked[r] && (routeEnds[r] - world).sqrMagnitude < .01f) return RouteColour(routeKinds[r]);
            return HudSkin.Pale;
        }

        // A task point: its icon and its name, in `tint` (a destination's in its route's colour). A destination has a halo
        // and its distance under its name; one off the disc sits on the rim (`rim`: its direction from the middle) with a
        // pointer beyond it. The others only show inside the disc. Faded when on another floor.
        private void MinimapPoint(Rect rect, Vector2 at, string name, MapIcon icon, bool goal, bool onFloor, float alpha, float distance,
            Color tint, Vector2 rim = default)
        {
            var centre = rect.center;
            bool pinned = rim != Vector2.zero;
            if (!pinned && (at - centre).magnitude > rect.width / 2f * .8f) return;
            float a = alpha * (onFloor ? 1f : .45f), size = HudSkin.Px(goal ? 20f : 15f);
            if (pinned)
            {
                Pointer(at + rim * size * .95f, rim, size * .6f, HudSkin.Faded(tint, a));
                placedIcons.Add(at);
            }
            else at = Free(at, size, size * 1.6f, new Rect(rect.x + size, rect.y + size, rect.width - 2f * size, rect.height - 2f * size));
            if (goal) Halo(at, size, a, tint);
            DrawIcon(at, size, icon, tint, a);

            placedRects.Add(Around(at, size * 1.5f));
            if (name == null) return;   // an icon alone (the guide markers' things)

            // The words (the name, a destination's distance under it) go to the first clear one of four spots: toward the
            // middle, below, above, away from the middle (for one on the rim: inward first, then the two sides, then out).
            string far = distance >= 0f ? GameText.Get("map.metres", distance) : null;
            float line = HudSkin.Px(17f), step = HudSkin.Px(13f), clear = size * .9f;
            float width = Mathf.Max(HudSkin.Size(name, 13f, HudSkin.Face.Sans).x, far != null ? HudSkin.Size(far, 11f, HudSkin.Face.Sans).x : 0f) +
                HudSkin.Px(4f);
            float height = line + (far != null ? step : 0f);
            var inward = pinned ? -rim : new Vector2(at.x > centre.x ? -1f : 1f, 0f);
            int side = inward.x < 0f ? -1 : 1, vertical = inward.y > 0f ? 1 : -1;
            Rect Beside(int s) => new Rect(s < 0 ? at.x - clear - width : at.x + clear, at.y - height / 2f, width, height);
            Rect Over(int v) => new Rect(at.x - width / 2f, v > 0 ? at.y + clear : at.y - clear - height, width, height);
            bool sideways = Mathf.Abs(inward.x) >= Mathf.Abs(inward.y) * .7f;
            spots[0] = sideways ? Beside(side) : Over(vertical);
            spots[1] = sideways ? Over(1) : Beside(side);
            spots[2] = sideways ? Over(-1) : Beside(-side);
            spots[3] = sideways ? Beside(-side) : Over(-vertical);
            int chosen = 0;
            for (int k = 0; k < spots.Length; k++)
            {
                bool free = true;
                foreach (var taken in placedRects)
                    if (spots[k].Overlaps(taken))
                    {
                        free = false;
                        break;
                    }
                if (!free) continue;
                chosen = k;
                break;
            }
            var words = spots[chosen];
            placedRects.Add(words);
            bool besideIt = sideways ? chosen == 0 || chosen == 3 : chosen == 1 || chosen == 2;
            var anchor = !besideIt ? TextAnchor.MiddleCenter : words.center.x < at.x ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft;
            HudSkin.Text(new Rect(words.x, words.y, width, line), name, 13f, HudSkin.Faded(HudSkin.Paper, .92f * a), anchor, HudSkin.Face.Sans);
            if (far != null)
                HudSkin.Text(new Rect(words.x, words.y + step, width, line), far, 11f, HudSkin.Faded(tint, a), anchor, HudSkin.Face.Sans);
        }

        private readonly List<Rect> placedRects = new List<Rect>();   // what the minimap has drawn this frame, for the words to keep off
        private readonly Rect[] spots = new Rect[4];

        private static Rect Around(Vector2 at, float size) => new Rect(at.x - size / 2f, at.y - size / 2f, size, size);

        // A destination on the minimap's rim (or north's letter, which stays where it is).
        private struct RimGoal
        {
            public float angle;   // clockwise from up on the screen, radians
            public bool fixedAngle;
            public string name;
            public MapIcon icon;
            public bool onFloor;
            public float distance;
            public Color colour;
        }

        private readonly List<RimGoal> rimGoals = new List<RimGoal>();

        // Up the screen turned clockwise by `angle` (radians); y down.
        private static Vector2 RimDirection(float angle) => new Vector2(Mathf.Sin(angle), -Mathf.Cos(angle));

        // Pushes the marks on the rim apart until each is `gap` (radians) from the next; fixed ones stay.
        private static void SpreadOnRim(List<RimGoal> marks, float gap)
        {
            if (marks.Count < 2) return;
            marks.Sort((x, y) => x.angle.CompareTo(y.angle));
            for (int pass = 0; pass < 6; pass++)
                for (int i = 0; i < marks.Count; i++)
                {
                    int j = (i + 1) % marks.Count;
                    RimGoal a = marks[i], b = marks[j];
                    float between = Mathf.DeltaAngle(a.angle * Mathf.Rad2Deg, b.angle * Mathf.Rad2Deg) * Mathf.Deg2Rad;   // b clockwise of a
                    if (between < 0f || between >= gap || (a.fixedAngle && b.fixedAngle)) continue;
                    float push = gap - between;
                    if (a.fixedAngle) b.angle += push;
                    else if (b.fixedAngle) a.angle -= push;
                    else
                    {
                        a.angle -= push / 2f;
                        b.angle += push / 2f;
                    }
                    marks[i] = a;
                    marks[j] = b;
                }
        }

        // A dark round backing, for a mark that has to read on anything.
        private static void Backing(Vector2 at, float size, float alpha)
        {
            if (Event.current.type != EventType.Repaint) return;
            var keep = GUI.color;
            GUI.color = HudSkin.Faded(HudSkin.Ink, alpha);
            GUI.DrawTexture(new Rect(at.x - size / 2f, at.y - size / 2f, size, size), Disc());
            GUI.color = keep;
        }

        // A destination's halo, in its route's colour: a ring going out from it, once a second and a half.
        private static void Halo(Vector2 at, float size, float alpha, Color colour)
        {
            if (Event.current.type != EventType.Repaint) return;
            float t = Mathf.Repeat(Time.unscaledTime / 1.5f, 1f);
            float ring = size * (1.5f + 1.3f * t);
            var keep = GUI.color;
            GUI.color = HudSkin.Faded(colour, alpha * .7f * (1f - t) * (1f - t));
            GUI.DrawTexture(new Rect(at.x - ring / 2f, at.y - ring / 2f, ring, ring), Ring());
            GUI.color = HudSkin.Faded(colour, alpha * .22f);
            float glow = size * 2.1f;
            GUI.DrawTexture(new Rect(at.x - glow / 2f, at.y - glow / 2f, glow, glow), Disc());
            GUI.color = keep;
        }

        // A small arrow pointing along `direction` (screen space, y down).
        private static void Pointer(Vector2 at, Vector2 direction, float size, Color colour)
        {
            if (Event.current.type != EventType.Repaint) return;
            var keepMatrix = GUI.matrix;
            var keepColor = GUI.color;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(direction.x, -direction.y) * Mathf.Rad2Deg, at);
            GUI.color = HudSkin.Faded(HudSkin.Ink, colour.a * .8f);
            GUI.DrawTexture(new Rect(at.x - size * .62f, at.y - size * .62f, size * 1.24f, size * 1.24f), Arrow());
            GUI.color = colour;
            GUI.DrawTexture(new Rect(at.x - size / 2f, at.y - size / 2f, size, size), Arrow());
            GUI.matrix = keepMatrix;
            GUI.color = keepColor;
        }

        // ---------------------------------------------------------------- the Tab map's extras

        // From DrawExplorerMap: the places the model has no name for (the well, the incinerator; the safe and the gate
        // are its landmarks), the ways, and the sound range around the player.
        private void DrawMapExtras()
        {
            var map = session.Map;
            bool FloorShown(int floor)
            {
                int group = floor == 1 ? 1 : 0;
                return group < map.groups.Length && map.groups[group] && map.groups[group].gameObject.activeInHierarchy;
            }
            bool Screen(Vector3 world, int floor, out Vector2 at)
            {
                var p = mapCamera.WorldToScreenPoint(MapPoint(world, floor));
                at = new Vector2(p.x, UnityEngine.Screen.height - p.y);
                return p.z > 0f;
            }

            // The ways first, under the icons: a glow, a dark casing, the line, and dashes running toward the place; each in
            // its route's colour.
            if (MapSettings.Route)
                for (int r = 0; r < routeCount; r++)
                {
                    var corners = routes[r];
                    var floors = routeFloors[r];
                    var colour = RouteColour(routeKinds[r]);
                    wayPoints.Clear();
                    for (int i = 0; i < corners.Count; i++)
                    {
                        bool shown = FloorShown(floors[i]) && Screen(corners[i] + Vector3.up * .15f, floors[i], out var at);
                        if (shown)
                        {
                            Screen(corners[i] + Vector3.up * .15f, floors[i], out at);
                            wayPoints.Add(at);
                        }
                        if (!shown || i == corners.Count - 1)
                        {
                            DrawWay(wayPoints, 1f, colour);
                            wayPoints.Clear();
                        }
                    }
                }

            // The icon over the place, its name under it (as the model's own names are written), a destination's
            // distance under that.
            float iconSize = HudSkin.Px(30f), stack = iconSize * 2.1f;
            placedIcons.Clear();
            void Icon(Vector2 at, MapIcon icon, bool lit, string label, float distance, Color colour, string far = null)
            {
                var spot = Free(new Vector2(at.x, at.y - iconSize * .62f), iconSize, stack);
                if (lit) Halo(spot, iconSize, 1f, colour);
                DrawIcon(spot, iconSize, icon, lit ? colour : icon == MapIcon.Locked ? HudSkin.Pale : HudSkin.Paper, 1f);
                if (label != null) UiText.Tag(spot.x, spot.y + iconSize * .62f, label);
                // The distance under the name (the safe's and the gate's names are the model's own, written in the same place).
                if (distance >= 0f)
                {
                    far ??= GameText.Get("map.metres", distance);
                    var size = HudSkin.Size(far, 15f, HudSkin.Face.Sans);
                    HudSkin.Text(new Rect(spot.x - size.x / 2f, spot.y + iconSize * .62f + HudSkin.Px(22f), size.x, size.y),
                        far, 15f, colour, TextAnchor.MiddleCenter, HudSkin.Face.Sans);
                }
            }
            void Name(Vector3 world, string label, MapIcon icon)
            {
                int floor = session.FloorAt(world + Vector3.up * .3f);
                if (FloorShown(floor) && Screen(world + Vector3.up, floor, out var at))
                    Icon(at, icon, IsGoal(world), label, GoalDistance(world), GoalColour(world));
            }
            // The safe and the gate are named by the model (DrawExplorerMap): only their icons here, over the name.
            for (int i = 0; i < map.landmarks.Length && i < map.landmarkLabels.Length; i++)
            {
                bool safe = map.landmarkLabels[i] == "金庫", gate = map.landmarkLabels[i] == "表門";
                var anchor = map.landmarks[i];
                if ((!safe && !gate) || !anchor || !anchor.gameObject.activeInHierarchy) continue;
                var p = mapCamera.WorldToScreenPoint(anchor.position + Vector3.up);
                if (p.z <= 0f) continue;
                var place = safe ? (session.Safe ? session.Safe.transform.position : Vector3.zero) : session.GatePoint;
                bool goal = (safe ? (bool)session.Safe : (bool)session.Gate) && IsGoal(place);
                Icon(new Vector2(p.x, UnityEngine.Screen.height - p.y), safe ? MapIcon.Safe : MapIcon.Gate, goal, null, goal ? GoalDistance(place) : -1f,
                    GoalColour(place));
            }
            CollectPlaces(false);
            for (int pass = 0; pass < 2; pass++)
                foreach (var (world, name, icon) in mapPlaces)
                    if ((icon == MapIcon.Well || icon == MapIcon.Fire) && IsGoal(world) == (pass == 0)) Name(world, name, icon);

            if (MapSettings.Route)
                for (int r = 0; r < routeCount; r++)
                {
                    var corners = routes[r];
                    if (corners.Count == 0) continue;
                    if (routeBlocked[r]) Name(corners[corners.Count - 1], GameText.Get("map.locked"), MapIcon.Locked);
                    else if (session.HasShed && (routeEnds[r] - session.ShedPoint).sqrMagnitude < .01f)
                        Name(session.ShedPoint, GameText.Get("map.shed"), MapIcon.Shed);
                }

            // What the guide markers point at (NetworkPlayer.Marks.cs; the user, 2026-12-04): the icon and the metres,
            // which the screen's own markers do not show while the map is open.
            for (int k = 0; k < MarkKinds; k++)
            {
                if (!markOn[k]) continue;
                int floor = session.FloorAt(markGround[k] + Vector3.up * .3f);
                if (FloorShown(floor) && Screen(markGround[k] + Vector3.up, floor, out var at))
                    Icon(at, MarkIcons[k], false, null, markMetres[k], HudSkin.Paper, markWords[k]);
            }

            if (!MapSettings.Sound) return;
            int here = session.FloorAt(transform.position + Vector3.up * .3f);
            if (!FloorShown(here)) return;
            Ring(StepRange(false), GameText.Get("map.soundWalk", Mathf.Round(StepRange(false) * 10f) / 10f), .6f);
            Ring(StepRange(true), GameText.Get("map.soundCrouch", Mathf.Round(StepRange(true) * 10f) / 10f), .45f);

            // A dashed ring on the floor, named at its top (as the rooms are named).
            void Ring(float radius, string label, float strength)
            {
                const int sides = 96;
                var middle = transform.position + Vector3.up * .1f;
                var colour = HudSkin.Faded(HudSkin.Paper, strength);
                Vector2 last = default, top = default;
                float highest = float.MaxValue;
                bool had = false;
                for (int i = 0; i <= sides; i++)
                {
                    float angle = i * Mathf.PI * 2f / sides;
                    bool seen = Screen(middle + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius, here, out var at);
                    if (seen && had && i % 2 == 1) MapLine(last, at, HudSkin.Px(2.5f), colour);
                    if (seen && at.y < highest)
                    {
                        highest = at.y;
                        top = at;
                    }
                    last = at;
                    had = seen;
                }
                if (highest < float.MaxValue) UiText.Tag(top.x, top.y, label);
            }
        }

        // A way on the Tab map, through `points` (screen space), in its route's colour.
        private static void DrawWay(List<Vector2> points, float strength, Color colour)
        {
            if (points.Count < 2 || Event.current.type != EventType.Repaint) return;
            for (int i = 1; i < points.Count; i++) MapLine(points[i - 1], points[i], HudSkin.Px(20f), HudSkin.Faded(colour, .1f * strength));
            for (int i = 1; i < points.Count; i++) MapLine(points[i - 1], points[i], HudSkin.Px(10f), HudSkin.Faded(HudSkin.Ink, .75f * strength));
            for (int i = 1; i < points.Count; i++) MapLine(points[i - 1], points[i], HudSkin.Px(5f), HudSkin.Faded(colour, strength));
            float period = HudSkin.Px(36f), dash = HudSkin.Px(13f), offset = Mathf.Repeat(Time.unscaledTime * HudSkin.Px(70f), period);
            float walked = 0f;
            var bright = HudSkin.Faded(Color.Lerp(colour, Color.white, .72f), .85f * strength);
            for (int i = 1; i < points.Count; i++)
            {
                Vector2 a = points[i - 1], b = points[i];
                float length = Vector2.Distance(a, b);
                if (length < .5f) continue;
                var along = (b - a) / length;
                for (float t = Mathf.Repeat(offset - walked, period) - period; t < length; t += period)
                {
                    float s0 = Mathf.Max(0f, t), s1 = Mathf.Min(length, t + dash);
                    if (s1 > s0 + .5f) MapLine(a + along * s0, a + along * s1, HudSkin.Px(3f), bright);
                }
                walked += length;
            }
        }

        // ---------------------------------------------------------------- drawing

        private static void MapLine(Vector2 a, Vector2 b, float width, Color color)
        {
            var along = b - a;
            float length = along.magnitude;
            if (length < .5f || Event.current.type != EventType.Repaint) return;
            var keepMatrix = GUI.matrix;
            var keepColor = GUI.color;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(along.y, along.x) * Mathf.Rad2Deg, a);
            GUI.color = color;
            GUI.DrawTexture(new Rect(a.x, a.y - width / 2f, length, width), Texture2D.whiteTexture);
            GUI.matrix = keepMatrix;
            GUI.color = keepColor;
        }

        private static Texture2D Disc() => mapDisc ? mapDisc : mapDisc = Mask((x, y) => x * x + y * y <= .9f);

        private static Texture2D Ring() => mapRing ? mapRing : mapRing = Mask((x, y) =>
        {
            float d = x * x + y * y;
            return d <= .92f && d >= .72f;
        }, 128, true);

        // An icon on a dark round backing, `size` across, centred on `at`.
        private static void DrawIcon(Vector2 at, float size, MapIcon icon, Color tint, float alpha)
        {
            if (Event.current.type != EventType.Repaint) return;
            var keep = GUI.color;
            float back = size * 1.5f;
            GUI.color = HudSkin.Faded(HudSkin.Ink, .85f * alpha);
            GUI.DrawTexture(new Rect(at.x - back / 2f, at.y - back / 2f, back, back), Disc());
            GUI.color = HudSkin.Faded(tint, alpha);
            GUI.DrawTexture(new Rect(at.x - size / 2f, at.y - size / 2f, size, size), Icon(icon));
            GUI.color = keep;
        }

        private static Texture2D Icon(MapIcon icon)
        {
            int index = (int)icon;
            if (mapIcons[index]) return mapIcons[index];
            bool Circle(float x, float y, float cx, float cy, float r) => (x - cx) * (x - cx) + (y - cy) * (y - cy) <= r * r;
            System.Func<float, float, bool> shape = icon switch
            {
                // A squat safe on two feet, a groove round its dial.
                MapIcon.Safe => (x, y) =>
                {
                    bool body = Mathf.Abs(x) <= .74f && y >= -.6f && y <= .74f;
                    bool feet = y < -.6f && y >= -.86f && (Mathf.Abs(x + .5f) <= .13f || Mathf.Abs(x - .5f) <= .13f);
                    float d = Mathf.Sqrt(x * x + (y - .07f) * (y - .07f));
                    return (body && !(d > .19f && d < .34f)) || feet;
                },
                // Two posts, a beam, and the roof over them.
                MapIcon.Gate => (x, y) =>
                    (y >= .48f && y <= .82f && Mathf.Abs(x) <= Mathf.Lerp(.98f, .6f, (y - .48f) / .34f)) ||
                    (y >= .24f && y <= .38f && Mathf.Abs(x) <= .8f) ||
                    (y >= -.88f && y <= .48f && Mathf.Abs(Mathf.Abs(x) - .55f) <= .11f),
                // 井.
                MapIcon.Well => (x, y) =>
                    (Mathf.Abs(Mathf.Abs(x) - .34f) <= .11f && Mathf.Abs(y) <= .9f) ||
                    (Mathf.Abs(Mathf.Abs(y) - .34f) <= .11f && Mathf.Abs(x) <= .9f),
                // A flame with a hollow heart.
                MapIcon.Fire => (x, y) =>
                    (Circle(x, y, 0f, -.32f, .54f) || Inside(x, y, -.52f, -.22f, .52f, -.22f, .08f, .96f)) &&
                    !(Circle(x, y, 0f, -.44f, .21f) || Inside(x, y, -.2f, -.4f, .2f, -.4f, .02f, .1f)),
                // Three log ends under a roof.
                MapIcon.Shed => (x, y) =>
                {
                    bool Log(float cx, float cy) => Circle(x, y, cx, cy, .28f) && !Circle(x, y, cx, cy, .09f);
                    bool roof = Inside(x, y, -.98f, .44f, .98f, .44f, 0f, .96f) && !Inside(x, y, -.6f, .44f, .6f, .44f, 0f, .74f);
                    return roof || Log(-.3f, -.6f) || Log(.3f, -.6f) || Log(0f, -.08f);
                },
                // A hand lantern in solid shapes, so it still reads at 15 px: the ring it hangs by, the cap, the glass with
                // the flame cut out of it, the foot.
                MapIcon.Lamp => (x, y) =>
                {
                    bool ring = Circle(x, y, 0f, .76f, .2f) && !Circle(x, y, 0f, .76f, .1f);
                    bool cap = y >= .38f && y <= .58f && Mathf.Abs(x) <= Mathf.Lerp(.54f, .26f, (y - .38f) / .2f);
                    bool glass = Mathf.Abs(x) <= .46f && y >= -.5f && y <= .3f;
                    bool flame = Circle(x, y, 0f, -.22f, .17f) || Inside(x, y, -.16f, -.16f, .16f, -.16f, 0f, .2f);
                    bool foot = Mathf.Abs(x) <= .62f && y >= -.9f && y <= -.58f;
                    return ring || cap || (glass && !flame) || foot;
                },
                // A long chest in solid shapes: the lid overhanging the box, the gap under the lid, and a lock plate with
                // its keyhole across the gap.
                MapIcon.BoxLock => (x, y) =>
                {
                    bool lid = Mathf.Abs(x) <= .96f && y >= .2f && y <= .58f;
                    bool box = Mathf.Abs(x) <= .86f && y >= -.8f && y <= .1f;
                    bool plate = Mathf.Abs(x) <= .2f && y >= -.42f && y <= .34f;
                    bool moat = Mathf.Abs(x) <= .32f && y >= -.54f && y <= .46f;
                    bool hole = Circle(x, y, 0f, -.02f, .085f) || (Mathf.Abs(x) <= .04f && y <= -.02f && y >= -.28f);
                    return ((lid || box) && !moat) || (plate && !hole);
                },
                // A door in its frame, a keyhole in the middle of it.
                MapIcon.RoomDoor => (x, y) =>
                {
                    bool frame = Mathf.Abs(x) <= .76f && y >= -.9f && y <= .96f && !(Mathf.Abs(x) <= .62f && y <= .82f);
                    bool leaf = Mathf.Abs(x) <= .5f && y >= -.9f && y <= .7f;
                    bool hole = Circle(x, y, 0f, .02f, .16f) || (Mathf.Abs(x) <= .07f && y <= .02f && y >= -.42f);
                    return frame || (leaf && !hole);
                },
                // A glass door: two panes wide and three high over a wooden foot.
                MapIcon.GardenDoor => (x, y) =>
                {
                    bool leaf = Mathf.Abs(x) <= .7f && y >= -.92f && y <= .92f;
                    bool column = Mathf.Abs(Mathf.Abs(x) - .31f) <= .22f;
                    bool pane = column && ((y >= .46f && y <= .78f) || (y >= .02f && y <= .34f) || (y >= -.42f && y <= -.1f));
                    return leaf && !pane;
                },
                // A padlock with its keyhole.
                _ => (x, y) =>
                {
                    bool body = Mathf.Abs(x) <= .64f && y >= -.86f && y <= .08f;
                    float d = Mathf.Sqrt(x * x + (y - .14f) * (y - .14f));
                    bool shackle = y >= .08f && d >= .26f && d <= .43f;
                    bool hole = Circle(x, y, 0f, -.3f, .14f) || (Mathf.Abs(x) <= .06f && y <= -.3f && y >= -.64f);
                    return (body && !hole) || shackle;
                },
            };
            return mapIcons[index] = Mask(shape, 128, true);
        }

        // Pointing up: a tip, two wings and a notch at the back.
        private static Texture2D Arrow() => mapArrow ? mapArrow : mapArrow = Mask((x, y) =>
            Inside(x, y, 0f, .95f, -.75f, -.85f, 0f, -.45f) || Inside(x, y, 0f, .95f, 0f, -.45f, .75f, -.85f));

        private static bool Inside(float x, float y, float ax, float ay, float bx, float by, float cx, float cy)
        {
            float Side(float px, float py, float qx, float qy) => (qx - px) * (y - py) - (qy - py) * (x - px);
            float s1 = Side(ax, ay, bx, by), s2 = Side(bx, by, cx, cy), s3 = Side(cx, cy, ax, ay);
            return (s1 >= 0f && s2 >= 0f && s3 >= 0f) || (s1 <= 0f && s2 <= 0f && s3 <= 0f);
        }

        // A white shape on a clear ground, its edge smoothed by 4 × 4 samples; x and y run -1…1, y up. Icons, drawn small,
        // get mipmaps.
        private static Texture2D Mask(System.Func<float, float, bool> inside, int size = 64, bool mips = false)
        {
            const int samples = 4;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, mips)
            {
                hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int hits = 0;
                    for (int sy = 0; sy < samples; sy++)
                        for (int sx = 0; sx < samples; sx++)
                            if (inside((x + (sx + .5f) / samples) / size * 2f - 1f, (y + (sy + .5f) / samples) / size * 2f - 1f)) hits++;
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(255 * hits / (samples * samples)));
                }
            texture.SetPixels32(pixels);
            texture.Apply(mips, true);
            return texture;
        }
    }
}
