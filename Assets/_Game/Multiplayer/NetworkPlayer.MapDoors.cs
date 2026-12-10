using HakoOnna.Localization;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // The user, 2026-12-05 (second playtest, points 14 and 21): on the Tab map and the minimap every door is marked by
    // whether this explorer can go through it now: green, it opens; yellow, locked and a key opens it (a room key, a
    // garden key); grey, locked for good (it only rattles, 【建议】). The Tab map also shows the player's own arrow and,
    // under the map, what its colours mean.
    public sealed partial class NetworkPlayer
    {
        internal static readonly Color DoorOpenColour = new Color(.42f, .86f, .5f);
        internal static readonly Color DoorKeyColour = new Color(.98f, .8f, .28f);
        internal static readonly Color DoorShutColour = new Color(.56f, .56f, .6f);
        // The map's container colours as the legend shows them (HouseMapProxy's, a little lighter on the dark band).
        private static readonly Color LegendUnsearched = new Color(.95f, .8f, .25f);
        private static readonly Color LegendLeft = new Color(.36f, .6f, 1f);
        private static readonly Color LegendEmpty = new Color(.3f, .72f, .4f);

        // Two ends per door across its opening, a little over the floor (world), and the floor it is on. Doors never move.
        private Vector3[] doorEnds;
        private int[] doorFloors;

        private void MeasureDoors()
        {
            var doors = session.Doors;
            int count = doors != null ? doors.Length : 0;
            if (doorFloors != null && doorFloors.Length == count) return;
            doorEnds = new Vector3[count * 2];
            doorFloors = new int[count];
            for (int i = 0; i < count; i++)
            {
                if (!doors[i])
                {
                    doorFloors[i] = -1;
                    continue;
                }
                var opening = doors[i].WorldOpening;
                bool alongX = opening.size.x >= opening.size.z;
                var half = alongX ? new Vector3(opening.extents.x * .9f, 0f, 0f) : new Vector3(0f, 0f, opening.extents.z * .9f);
                var foot = new Vector3(opening.center.x, opening.min.y + .3f, opening.center.z);
                doorEnds[i * 2] = foot - half;
                doorEnds[i * 2 + 1] = foot + half;
                doorFloors[i] = session.FloorAt(foot);
            }
        }

        private Color DoorColour(int door)
        {
            if (!session.Doors[door].Locked) return DoorOpenColour;
            return session.DoorKey(door).HasValue ? DoorKeyColour : DoorShutColour;
        }

        // The Tab map's floors as Z / X / C show them (the storehouse goes with the ground floor).
        private bool MapFloorShown(int floor)
        {
            var map = session.Map;
            int group = floor == 1 ? 1 : 0;
            return group < map.groups.Length && map.groups[group] && map.groups[group].gameObject.activeInHierarchy;
        }

        private bool MapScreen(Vector3 world, int floor, out Vector2 at)
        {
            var p = mapCamera.WorldToScreenPoint(MapPoint(world, floor));
            at = new Vector2(p.x, Screen.height - p.y);
            return p.z > 0f;
        }

        // From DrawExplorerMap, under everything else: a coloured bar across each doorway.
        private void DrawMapDoors()
        {
            if (Event.current.type != EventType.Repaint || session.Doors == null) return;
            MeasureDoors();
            for (int i = 0; i < doorFloors.Length; i++)
            {
                int floor = doorFloors[i];
                if (floor < 0 || !MapFloorShown(floor)) continue;
                if (!MapScreen(doorEnds[i * 2], floor, out var a) || !MapScreen(doorEnds[i * 2 + 1], floor, out var b)) continue;
                MapLine(a, b, HudSkin.Px(9f), HudSkin.Faded(HudSkin.Ink, .8f));
                MapLine(a, b, HudSkin.Px(5f), DoorColour(i));
            }
        }

        // From DrawExplorerMap, over everything else: where the player is and which way they face.
        private void DrawMapSelf()
        {
            if (Event.current.type != EventType.Repaint) return;
            var feet = ViewFeet + Vector3.up * .2f;
            int floor = session.FloorAt(feet + Vector3.up * .1f);
            if (!MapFloorShown(floor)) return;
            var facing = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            if (!MapScreen(feet, floor, out var at) || !MapScreen(feet + facing, floor, out var ahead)) return;
            var d = ahead - at;
            float angle = d.sqrMagnitude > .01f ? Mathf.Atan2(d.x, -d.y) * Mathf.Rad2Deg : 0f;
            float size = HudSkin.Px(26f), pulse = .5f + .5f * Mathf.Sin(Time.unscaledTime * 4f);
            var keepMatrix = GUI.matrix;
            var keepColor = GUI.color;
            GUI.color = HudSkin.Faded(HudSkin.Paper, .12f + .12f * pulse);
            float halo = size * (1.5f + .25f * pulse);
            GUI.DrawTexture(new Rect(at.x - halo, at.y - halo, halo * 2f, halo * 2f), Disc());
            GUIUtility.RotateAroundPivot(angle, at);
            GUI.color = HudSkin.Faded(HudSkin.Ink, .9f);
            GUI.DrawTexture(new Rect(at.x - size * .64f, at.y - size * .64f, size * 1.28f, size * 1.28f), Arrow());
            GUI.color = HudSkin.Paper;
            GUI.DrawTexture(new Rect(at.x - size / 2f, at.y - size / 2f, size, size), Arrow());
            GUI.matrix = keepMatrix;
            GUI.color = keepColor;
            UiText.Tag(at.x, at.y + size * 1.1f, GameText.Get("map.you"));
        }

        // Over the help line: what the containers' and the doors' colours mean.
        private void DrawMapLegend()
        {
            (Color colour, string key)[] items =
            {
                (LegendUnsearched, "map.keyUnsearched"), (LegendLeft, "map.keyLeft"), (LegendEmpty, "map.keyEmpty"),
                (DoorOpenColour, "map.keyDoorOpen"), (DoorKeyColour, "map.keyDoorKey"), (DoorShutColour, "map.keyDoorShut"),
            };
            float swatch = HudSkin.Px(13f), gap = HudSkin.Px(7f), space = HudSkin.Px(26f), height = HudSkin.Px(22f);
            float total = 0f;
            var widths = new float[items.Length];
            for (int i = 0; i < items.Length; i++)
            {
                widths[i] = HudSkin.Size(GameText.Get(items[i].key), 15f, HudSkin.Face.Sans).x;
                total += swatch + gap + widths[i] + (i > 0 ? space : 0f);
            }
            float x = (Screen.width - total) / 2f, y = Screen.height - HudSkin.Px(100f);
            for (int i = 0; i < items.Length; i++)
            {
                if (i > 0) x += space;
                bool door = i >= 3;
                // The containers as small squares, the doors as short bars, as the map draws them.
                var mark = door
                    ? new Rect(x, y + height / 2f - HudSkin.Px(2.5f), swatch, HudSkin.Px(5f))
                    : new Rect(x, y + (height - swatch) / 2f, swatch, swatch);
                HudSkin.Bar(new Rect(mark.x - 1f, mark.y - 1f, mark.width + 2f, mark.height + 2f), HudSkin.Faded(HudSkin.Ink, .85f));
                HudSkin.Bar(mark, items[i].colour);
                x += swatch + gap;
                HudSkin.Text(new Rect(x, y, widths[i] + HudSkin.Px(4f), height), GameText.Get(items[i].key), 15f,
                    HudSkin.Faded(HudSkin.Paper, .78f), TextAnchor.MiddleLeft, HudSkin.Face.Sans);
                x += widths[i];
            }
        }

        // From DrawMinimap, right after the disc: the doors on this floor as short bars, only well inside the rim.
        private void DrawMinimapDoors(Vector2 centre, float radius, Vector3 here, float cos, float sin, float scale, float alpha)
        {
            if (Event.current.type != EventType.Repaint || session.Doors == null) return;
            MeasureDoors();
            float limit = radius - HudSkin.Px(6f);
            for (int i = 0; i < doorFloors.Length; i++)
            {
                if (doorFloors[i] != minimapFloor) continue;
                Vector2 a = OnDisc(doorEnds[i * 2]), b = OnDisc(doorEnds[i * 2 + 1]);
                if ((a - centre).magnitude > limit || (b - centre).magnitude > limit) continue;
                MapLine(a, b, HudSkin.Px(5f), HudSkin.Faded(HudSkin.Ink, .7f * alpha));
                MapLine(a, b, HudSkin.Px(2.5f), HudSkin.Faded(DoorColour(i), alpha));
            }

            Vector2 OnDisc(Vector3 world)
            {
                var p = House(world);
                float dx = p.x - here.x, dz = p.z - here.z;
                return new Vector2(centre.x + (dx * cos - dz * sin) * scale, centre.y - (dx * sin + dz * cos) * scale);
            }
        }
    }
}
