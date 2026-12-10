using HakoOnna.Art;
using HakoOnna.Localization;
using HakoOnna.Rules;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // The guide markers on an explorer's own screen (the user, 2026-12-04, after the first real playtest):
    //   “持有火柴时会用图标标注最近的可点燃的灯”: with a box of matches anywhere in the bag, the nearest oil lamp that
    //     is not lit is marked.
    //   “持有钥匙会标注最近可交互的容器或者房间”: with a key anywhere in the bag, the nearest thing it opens is marked:
    //     a box key the nearest container with its padlock still on, a room key the nearest room door still locked, a
    //     garden key the nearest glass door to the main garden still locked. One marker for each kind of key carried.
    //     The gate key has none: the gate is a task point already.
    // The owner's screen only. Nothing is sent and nothing is shown that the explorer could not see for themselves:
    // which lamps burn, which padlocks hang and which doors are locked is what every screen already shows.
    //
    // Nearest is by the way on foot (HouseNav) where there is one, else in a straight line (【建议】); a thing behind
    // another locked door is marked only when nothing else is left (【建议】, GuideMarks.Nearest). The search runs a few
    // times a second, one kind of marker at a time: the few candidates nearest in a straight line, then the way to
    // each. Whether a marker still stands (the thing still carried, the lamp still dark, the lock still on) is looked
    // at every frame, so it goes at once, and the next nearest takes its place in the same frame.
    //
    // A marker: a small dark plate with the thing's icon (the map's own, NetworkPlayer.Minimap.cs) and under it the
    // metres, over the thing's place on the screen through the walls, an arrowhead pointing at it; held on the edge of
    // the screen with the arrow towards it when the thing is off the screen or behind (as 郁子's edge markers are,
    // GhostSight.DrawMarkers). Kept off the minimap's corner, the task panel, the teammates' column and the bag's row,
    // and off each other. Once the team has the house plan the same things are points on the minimap and the Tab map.
    public sealed partial class NetworkPlayer
    {
        private const int MarkKinds = GuideMarks.Targets, MarkMost = 8;
        // How fast a marker fades out and in (per second), and how far up the stairs counts as another floor (m).
        private const float MarkFadeRate = 6f, MarkFloorStep = 1.8f;
        // The metres at which a marker is drawn largest and smallest, as her edge markers are sized.
        private const float MarkNear = 4f, MarkFar = 24f;
        private static readonly MapIcon[] MarkIcons = { MapIcon.Lamp, MapIcon.BoxLock, MapIcon.RoomDoor, MapIcon.GardenDoor };

        // What each marker points at now: on the screen (the wick, the middle of the container or of the doorway) and
        // on the maps and for the way on foot (where one stands at it, on the floor).
        private readonly bool[] markWanted = new bool[MarkKinds], markOn = new bool[MarkKinds];
        private readonly int[] markId = new int[MarkKinds], markMetres = new int[MarkKinds];
        private readonly Vector3[] markAt = new Vector3[MarkKinds], markGround = new Vector3[MarkKinds];
        private readonly string[] markWords = new string[MarkKinds];
        private readonly float[] markShown = new float[MarkKinds];
        private OilLampVisual markLamp;
        private float nextMark;
        private int markTurn, marksDrawn;

        // The search's candidates, nearest first in a straight line.
        private readonly int[] markCandidates = new int[MarkMost];
        private readonly float[] markOrder = new float[MarkMost], markStraight = new float[MarkMost], markWalk = new float[MarkMost];
        private readonly bool[] markBlocked = new bool[MarkMost];
        private readonly Vector3[] markStands = new Vector3[MarkMost];
        private int markCandidateCount;
        // Once a match, they never move: each container's middle and where one stands at it, and which of the doors
        // the room key and the garden key open.
        private Vector3[] markBoxMiddles, markBoxStands;
        private GuideMarks.Target?[] markDoorKinds;
        private readonly Rect[] markKeepOut = new Rect[3], markPlates = new Rect[MarkKinds + 1];   // + the detector's key

        // An explorer in the house: not her, not taken, not out of the gate, not after the match.
        private bool MarksLive => IsOwner && session && !session.MatchOver &&
            (!IsServer || (explorer != null && explorer.Role == Role.Explorer)) && !taken && !escaped;

        // LateUpdate, the owner (from UpdateMinimap).
        private void UpdateMarks()
        {
            bool live = MarksLive, due = Time.unscaledTime >= nextMark;
            for (int k = 0; k < MarkKinds; k++)
            {
                bool wanted = live && Carried(GuideMarks.Carried((GuideMarks.Target)k)) > 0;
                if (wanted != markWanted[k])
                {
                    markWanted[k] = wanted;
                    if (wanted)
                    {
                        // Just picked up: looked for now, not at its turn.
                        markTurn = k;
                        due = true;
                    }
                }
                if (!wanted) DropMark(k);
                else if (markOn[k] && !MarkStands(k))
                {
                    // Lit or unlocked this moment, by anyone: gone at once, and the next nearest is looked for now.
                    DropMark(k);
                    markTurn = k;
                    due = true;
                }
            }
            if (!due) return;
            nextMark = Time.unscaledTime + config.markRefreshSeconds;
            for (int step = 0; step < MarkKinds; step++)
            {
                int k = (markTurn + step) % MarkKinds;
                if (!markWanted[k]) continue;
                FindMark(k);
                markTurn = (k + 1) % MarkKinds;
                break;
            }
        }

        // From ReleaseMinimap.
        private void ReleaseMarks()
        {
            for (int k = 0; k < MarkKinds; k++)
            {
                markWanted[k] = false;
                DropMark(k);
            }
            markBoxMiddles = markBoxStands = null;
            markDoorKinds = null;
        }

        private void DropMark(int k)
        {
            markOn[k] = false;
            markShown[k] = 0f;
            if (k == (int)GuideMarks.Target.Lamp) markLamp = null;
        }

        // The thing a marker points at is still what it was: a lamp not lit, a padlock on, a door locked.
        private bool MarkStands(int k)
        {
            int id = markId[k];
            switch ((GuideMarks.Target)k)
            {
                case GuideMarks.Target.Lamp:
                    return markLamp && !markLamp.IsLit;
                case GuideMarks.Target.Padlock:
                    return session.Containers != null && id < session.Containers.Length && session.Containers[id] && session.Containers[id].IsLocked;
                default:
                    return session.Doors != null && id < session.Doors.Length && session.Doors[id] && session.Doors[id].Locked;
            }
        }

        // The nearest thing of one kind, or none.
        private void FindMark(int k)
        {
            var kind = (GuideMarks.Target)k;
            var feet = transform.position;
            var lamps = OilLampVisual.All;
            markCandidateCount = 0;
            if (kind == GuideMarks.Target.Lamp)
            {
                for (int i = 0; i < lamps.Count; i++)
                    if (lamps[i] && !lamps[i].IsLit) OfferMark(i, lamps[i].InteractPoint ? lamps[i].InteractPoint.position : lamps[i].transform.position, feet);
            }
            else if (kind == GuideMarks.Target.Padlock)
            {
                var boxes = session.Containers;
                MeasureMarkBoxes();
                for (int i = 0; i < markBoxStands.Length; i++)
                    if (boxes[i] && boxes[i].IsLocked) OfferMark(i, markBoxStands[i], feet);
            }
            else
            {
                var doors = session.Doors;
                SortMarkDoors();
                for (int i = 0; i < markDoorKinds.Length; i++)
                    if (markDoorKinds[i] == kind && doors[i] && doors[i].Locked) OfferMark(i, DoorStand(doors[i]), feet);
            }
            if (markCandidateCount == 0)
            {
                DropMark(k);
                return;
            }

            // The way on foot to each (the first call starts building the walking mesh; until it is there, and for a
            // thing no way leads to, the straight line). A locked door is itself walked up to, not through.
            var nav = session.Nav;
            bool door = kind == GuideMarks.Target.RoomDoor || kind == GuideMarks.Target.GardenDoor;
            for (int c = 0; c < markCandidateCount; c++)
                if (!nav.Ready || !nav.Walk(feet, markStands[c], door ? markCandidates[c] : -1, out markWalk[c], out markBlocked[c]))
                    markWalk[c] = -1f;
            int best = GuideMarks.Nearest(markWalk, markBlocked, markCandidateCount);
            float metres = best >= 0 ? markWalk[best] : markStraight[0];
            if (best < 0) best = 0;

            int id = markCandidates[best];
            markOn[k] = true;
            markGround[k] = markStands[best];
            if (kind == GuideMarks.Target.Lamp)
            {
                markLamp = lamps[id];
                markId[k] = markLamp.Id;
                markAt[k] = markLamp.Wick ? markLamp.Wick.position : markLamp.transform.position;
            }
            else
            {
                markId[k] = id;
                markAt[k] = kind == GuideMarks.Target.Padlock ? markBoxMiddles[id] : session.Doors[id].WorldOpening.center;
            }
            int whole = Mathf.RoundToInt(metres);
            if (markWords[k] == null || whole != markMetres[k])
            {
                // Written anew only when the number changes: nothing is made while it stands.
                markMetres[k] = whole;
                markWords[k] = GameText.Get("map.metres", whole);
            }
        }

        // A candidate, kept if it is among the config's few nearest in a straight line. One on another floor counts as
        // farther: straight up through the ceiling is near, the way there is not.
        private void OfferMark(int id, Vector3 stand, Vector3 feet)
        {
            int most = Mathf.Clamp(config.markCandidates, 1, MarkMost);
            float straight = Vector3.Distance(feet, stand);
            float far = straight + (Mathf.Abs(stand.y - feet.y) > MarkFloorStep ? config.markFloorPenalty : 0f);
            int at = markCandidateCount;
            while (at > 0 && markOrder[at - 1] > far) at--;
            if (at >= most) return;
            if (markCandidateCount < most) markCandidateCount++;
            for (int i = markCandidateCount - 1; i > at; i--)
            {
                markCandidates[i] = markCandidates[i - 1];
                markOrder[i] = markOrder[i - 1];
                markStraight[i] = markStraight[i - 1];
                markStands[i] = markStands[i - 1];
            }
            markCandidates[at] = id;
            markOrder[at] = far;
            markStraight[at] = straight;
            markStands[at] = stand;
        }

        // In front of the doorway's middle, on the floor.
        private static Vector3 DoorStand(DoorVisual door)
        {
            var opening = door.WorldOpening;
            return new Vector3(opening.center.x, opening.min.y + .1f, opening.center.z);
        }

        private void MeasureMarkBoxes()
        {
            var boxes = session.Containers;
            int count = boxes != null ? boxes.Length : 0;
            if (markBoxStands != null && markBoxStands.Length == count) return;
            markBoxMiddles = new Vector3[count];
            markBoxStands = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                if (!boxes[i]) continue;
                var shape = boxes[i].GetComponentInChildren<Collider>();
                markBoxMiddles[i] = shape ? shape.bounds.center : boxes[i].transform.position + Vector3.up * .4f;
                var holder = boxes[i].transform.parent;
                var stand = holder ? holder.Find("InteractPoint") : null;
                markBoxStands[i] = stand ? stand.position : boxes[i].transform.position;
            }
        }

        // Which doors a room key opens and which a garden key (LocalSession.DoorKey, asked once: it goes by the names).
        private void SortMarkDoors()
        {
            int count = session.Doors != null ? session.Doors.Length : 0;
            if (markDoorKinds != null && markDoorKinds.Length == count) return;
            markDoorKinds = new GuideMarks.Target?[count];
            for (int i = 0; i < count; i++)
            {
                var key = session.DoorKey(i);
                var marks = key.HasValue ? GuideMarks.Marks(key.Value) : null;
                if (marks == GuideMarks.Target.RoomDoor || marks == GuideMarks.Target.GardenDoor) markDoorKinds[i] = marks;
            }
        }

        // The thing is the one under the crosshair.
        private bool MarkAimed(int k) =>
            k == (int)GuideMarks.Target.Lamp ? aimedLamp && aimedLamp == markLamp :
            k == (int)GuideMarks.Target.Padlock ? aimed == markId[k] : aimedDoor == markId[k];

        // From DrawItemHud, beside the metal detector's mark. Not while she holds this explorer, in the dark of a grab,
        // at the safe's dial or with the Tab map open (the map shows the same things itself); the dead and those out
        // of the gate have none.
        private void DrawMarks()
        {
            if (Event.current.type != EventType.Repaint) return;
            marksDrawn = 0;
            if (!playerCamera || !MarksLive || Mapping || grabFace || IsBlackedOut || safePanel || heldInHunt) return;
            float width = Screen.width, height = Screen.height, margin = HudSkin.Px(18f);
            // The screen less a margin and the bag's row along the bottom; then what else is kept clear: the minimap's
            // corner with the plate under it, the task panel, the teammates' column.
            var room = Rect.MinMaxRect(margin, margin, width - margin, height - HudSkin.Px(116f) - margin);
            int kept = 0;
            var corner = MinimapSpace;
            if (planMaterial && Time.frameCount - minimapFrame <= 2)
                markKeepOut[kept++] = Rect.MinMaxRect(0f, 0f, corner.xMax + margin, corner.yMax + HudSkin.Px(32f) + margin);
            if (taskPanelBottom > 0f && session.TestBox < 0)
                markKeepOut[kept++] = Rect.MinMaxRect(0f, Mathf.Max(corner.yMax + HudSkin.Px(40f), height - taskPanelBottom) - margin,
                    HudSkin.Px(28f + PanelWidth) + margin, taskPanelBottom + margin);
            if (cardsDrawn.Count > 0)
                markKeepOut[kept++] = Rect.MinMaxRect(cardsDrawn[0].x - margin, cardsDrawn[0].y - margin, width,
                    cardsDrawn[cardsDrawn.Count - 1].yMax + HudSkin.Px(CardLabel) + margin);

            var eye = playerCamera.transform;
            for (int k = 0; k < MarkKinds; k++)
            {
                if (!markOn[k]) continue;
                // Right in front, within arm's reach and looked at: it fades, so as not to sit on the prompt.
                var to = markAt[k] - eye.position;
                bool atHand = to.magnitude <= config.SearchReach + .8f && (MarkAimed(k) || Vector3.Angle(eye.forward, to) <= config.markFadeCone);
                markShown[k] = Mathf.MoveTowards(markShown[k], atHand ? 0f : 1f, Time.unscaledDeltaTime * MarkFadeRate);
                if (markShown[k] <= .004f) continue;
                DrawMarkPlate(markAt[k], markMetres[k], markWords[k], Icon(MarkIcons[k]), true, markShown[k], room, kept);
            }
            DrawDetectedPlate(room, kept);   // the metal detector's key (NetworkPlayer.Detector.cs)
        }

        // One marker: a plate with `picture` (tinted the paper's colour, or as it is: a bag picture) and `words` under
        // it, over `at` on the screen with an arrowhead at it, or on the edge towards it. `shown`: 0–1, its fade.
        private void DrawMarkPlate(Vector3 at, int metres, string words, Texture2D picture, bool tint, float shown, Rect room, int kept)
        {
            float width = Screen.width, height = Screen.height;
            var eye = playerCamera.transform;
            {
                // Sized by the distance, as her edge markers are: larger near, smaller and a little fainter far off.
                float far = Mathf.InverseLerp(MarkNear, MarkFar, metres), size = Mathf.Lerp(1.15f, .85f, far);
                float alpha = shown * Mathf.Lerp(1f, .8f, far);
                float icon = HudSkin.Px(34f * size), head = HudSkin.Px(16f * size), tall = HudSkin.Px(66f * size);
                float wide = Mathf.Max(HudSkin.Px(52f * size), HudSkin.Size(words, 13f * size, HudSkin.Face.Sans).x + HudSkin.Px(12f * size));
                // From the plate's middle to the arrow's tip, straight down; and where the middle may be, so that the
                // arrow has room beside the plate.
                float reach = tall / 2f + head * 1.3f;
                float minX = room.xMin + wide / 2f + head, maxX = room.xMax - wide / 2f - head;
                float minY = room.yMin + tall / 2f + head, maxY = room.yMax - tall / 2f - head;

                var local = eye.InverseTransformPoint(at);
                var view = playerCamera.WorldToViewportPoint(at);
                var real = new Vector2(view.x * width, (1f - view.y) * height);
                bool ahead = local.z > .05f;
                Vector2 middle;
                if (ahead && real.x >= 0f && real.x <= width && real.y >= 0f && real.y <= height)
                {
                    // Over the thing, the arrow pointing down at it; under it where there is no room above.
                    middle = new Vector2(real.x, real.y - reach);
                    if (middle.y < minY && real.y + reach <= maxY) middle.y = real.y + reach;
                    middle.x = Mathf.Clamp(middle.x, minX, maxX);
                    middle.y = Mathf.Clamp(middle.y, minY, maxY);
                }
                else
                {
                    // Off the screen or behind: on the edge, the way one would turn to it (straight behind: the bottom).
                    var away = ahead ? real - room.center : new Vector2(local.x, -local.y);
                    if (away.sqrMagnitude < 1e-6f) away = Vector2.up;
                    float scale = Mathf.Min((maxX - minX) / 2f / Mathf.Max(1e-4f, Mathf.Abs(away.x)), (maxY - minY) / 2f / Mathf.Max(1e-4f, Mathf.Abs(away.y)));
                    middle = new Vector2((minX + maxX) / 2f, (minY + maxY) / 2f) + away * scale;
                }
                var plate = new Rect(middle.x - wide / 2f, middle.y - tall / 2f, wide, tall);
                // Off the panels, towards the middle of the screen (the minimap first: the task panel reaches farther in).
                for (int i = 0; i < kept; i++)
                    if (plate.Overlaps(markKeepOut[i]))
                        plate.x = markKeepOut[i].center.x < width / 2f ? markKeepOut[i].xMax + head : markKeepOut[i].xMin - head - wide;
                // Off the markers already drawn: up a row, or down where there is no room above (as hers do).
                float row = tall + head + HudSkin.Px(4f), from = plate.y;
                for (int tries = 0; tries < MarkKinds && MarkCovered(plate, head); tries++) plate.y -= row;
                if (plate.y < room.yMin || MarkCovered(plate, head))
                {
                    plate.y = from;
                    for (int tries = 0; tries < MarkKinds && MarkCovered(plate, head) && plate.yMax + row <= room.yMax; tries++) plate.y += row;
                }
                markPlates[marksDrawn++] = plate;
                middle = plate.center;

                var paper = HudSkin.Faded(HudSkin.Paper, alpha);
                HudSkin.Bar(plate, HudSkin.Faded(HudSkin.Ink, .8f * alpha));
                HudSkin.Frame(plate, HudSkin.Faded(HudSkin.Paper, .4f * alpha));
                HudSkin.Bar(new Rect(plate.x, plate.yMax - HudSkin.Px(2f), plate.width, HudSkin.Px(2f)), paper);
                var keep = GUI.color;
                GUI.color = tint ? paper : new Color(1f, 1f, 1f, alpha);
                if (picture)
                    GUI.DrawTexture(new Rect(middle.x - icon / 2f, plate.y + HudSkin.Px(6f * size), icon, icon), picture, ScaleMode.ScaleToFit);
                GUI.color = keep;
                HudSkin.Text(new Rect(plate.x, plate.yMax - HudSkin.Px(25f * size), plate.width, HudSkin.Px(21f * size)), words, 13f * size,
                    paper, TextAnchor.MiddleCenter, HudSkin.Face.Sans);

                // The arrowhead beside the plate, towards the thing; none while the thing is under the plate itself.
                var toward = ahead ? real - middle : new Vector2(local.x, -local.y);
                if (!ahead && toward.sqrMagnitude < 1e-6f) toward = Vector2.up;
                float length = toward.magnitude;
                if (length < 1e-3f) return;
                toward /= length;
                float edge = Mathf.Min(wide / 2f / Mathf.Max(1e-4f, Mathf.Abs(toward.x)), tall / 2f / Mathf.Max(1e-4f, Mathf.Abs(toward.y)));
                if (ahead && length < edge + head * .5f) return;
                HudSkin.Pointer(middle + toward * (edge + head * .7f), head, Mathf.Atan2(toward.y, toward.x) * Mathf.Rad2Deg, paper);
            }
        }

        // A plate would lie on one already drawn this frame, or on its arrow.
        private bool MarkCovered(Rect plate, float head)
        {
            for (int i = 0; i < marksDrawn; i++)
            {
                var other = markPlates[i];
                if (plate.xMin < other.xMax + head && plate.xMax > other.xMin - head && plate.yMin < other.yMax + head && plate.yMax > other.yMin - head)
                    return true;
            }
            return false;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // MinimapShots: marker `kind` (GuideMarks.Target) as it stands, and how many plates the last frame drew.
        internal bool ShotMark(int kind, out int id, out Vector3 at, out int metres)
        {
            id = markId[kind];
            at = markAt[kind];
            metres = markMetres[kind];
            return markOn[kind];
        }

        internal int ShotMarkPlates => marksDrawn;
#endif
    }
}
