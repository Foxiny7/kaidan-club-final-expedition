using System.Collections.Generic;
using HakoOnna.Localization;
using HakoOnna.Rules;
using UnityEngine;
using UnityEngine.UIElements;

namespace HakoOnna.Multiplayer
{
    // The room before a match (UI proposal 3.3 and 8.5): the same camera at the gate. On the right the seats, five
    // explorers, hers, and under them the two that only watch (the user, 2026-12-05: “观战位 2 个”), first come first served; ← → (or the mouse) look along them and the one looked at turns to
    // the camera with their name card below; Enter (a click) takes the seat. The owner starts once everyone sits and the
    // others are ready; the others press 准备. Over each explorer someone took, that player's name.
    internal sealed partial class GameMenu
    {
        // The seats in LobbyRules order: the five explorers (ExplorerVisual.Names), hers, then the two watch seats.
        private static readonly string[] SeatNames =
            { "explorer.Daisuke", "explorer.Miho", "explorer.Kenta", "explorer.Yuka", "explorer.Naoki", "ghost.name",
              "lobby.watch1", "lobby.watch2" };
        private static readonly string[] CardTitles =
            { "lobby.card.Daisuke", "lobby.card.Miho", "lobby.card.Kenta", "lobby.card.Yuka", "lobby.card.Naoki", "lobby.card.ghost",
              "lobby.card.watch", "lobby.card.watch" };
        private static readonly string[] CardLines =
            { "lobby.bio.Daisuke", "lobby.bio.Miho", "lobby.bio.Kenta", "lobby.bio.Yuka", "lobby.bio.Naoki", "lobby.bio.ghost",
              "lobby.bio.watch", "lobby.bio.watch" };

        private Page lobby;
        private readonly Label[] seatWho = new Label[LobbyRules.SeatCount];
        private readonly Label[] seatState = new Label[LobbyRules.SeatCount];
        // A small microphone beside the name of whoever is talking (the user, 2026-12-04, 【建议】).
        private readonly VisualElement[] seatMic = new VisualElement[LobbyRules.SeatCount];
        private static Texture2D micTexture;

        // The lobby is the page in front: the talk key works on it (VoiceChat).
        internal static bool LobbyOnTop => Current && Current.TopPage != null && Current.TopPage.id == PageId.Lobby;
        private readonly List<Label> tags = new List<Label>();
        private readonly List<TagSpot> tagSpots = new List<TagSpot>();
        private VisualElement lobbyLeft, lobbyRoster;
        private Label lobbyAddress, lobbyNote, lobbyStatus, readyLabel, cardTitle, cardLine;
        private Item readyItem;
        private int cardSeat;
        private string roomAddresses = "";

        private void BuildLobby()
        {
            lobby = NewPage(PageId.Lobby, "hako-lobby");

            var left = lobbyLeft = Box(lobby.root, "hako-lobby-left");
            Text(left, "lobby.title", "hako-heading");
            lobbyAddress = Plain(left, "hako-note");
            lobbyNote = Plain(left, "hako-note");
            lobbyStatus = Plain(left, "hako-status");
            var buttons = Box(left, "hako-menu");

            var roster = lobbyRoster = Box(lobby.root, "hako-roster");
            Text(roster, "lobby.roster", "hako-roster-head");
            for (int seat = 0; seat < LobbyRules.SeatCount; seat++)
            {
                int at = seat;
                var row = new VisualElement();
                row.AddToClassList("hako-seat");
                if (seat == LobbyRules.GhostSeat) row.AddToClassList("hako-seat--ghost");
                if (seat >= LobbyRules.FirstWatchSeat) row.AddToClassList("hako-seat--watch");
                if (seat == LobbyRules.FirstWatchSeat) row.AddToClassList("hako-seat--watch-first");
                Text(row, SeatNames[seat], "hako-seat-name");
                seatWho[seat] = Plain(row, "hako-seat-who");
                var mic = seatMic[seat] = new VisualElement { pickingMode = PickingMode.Ignore };
                mic.AddToClassList("hako-seat-mic");
                mic.style.backgroundImage = new StyleBackground(MicTexture());
                mic.style.display = DisplayStyle.None;
                row.Add(mic);
                seatState[seat] = Plain(row, "hako-seat-state");
                roster.Add(row);
                Hook(lobby, new Item { element = row, line = true, activate = () => TakeSeat(at), adjust = step => MoveAlongSeats(at, step) });
            }

            readyItem = Word(lobby, buttons, "lobby.ready", ReadyOrStart);
            readyLabel = (Label)readyItem.element;
            Word(lobby, buttons, "menu.settings", () => Push(PageId.Settings));
            Word(lobby, buttons, "lobby.leave", ConfirmLeaveRoom);

            var card = Box(lobby.root, "hako-card");
            cardTitle = Plain(card, "hako-card-title");
            cardLine = Plain(card, "hako-card-line");

            for (int seat = 0; seat < LobbyRules.ExplorerSeats; seat++)
            {
                var tag = new Label { pickingMode = PickingMode.Ignore };
                tag.AddToClassList("hako-tag");
                tag.style.display = DisplayStyle.None;
                tagLayer.Add(tag);
                tags.Add(tag);
            }

            lobby.back = ConfirmLeaveRoom;
            lobby.shown = () =>
            {
                var me = session.Room?.Find(session.LocalId);
                if (me != null && me.Seated) Select(lobby, me.Seat, false);
                ShowAddress();
            };
            lobby.update = RefreshLobby;
        }

        // Where the others join: the host's addresses on its networks; a client's server.
        private void ShowAddress()
        {
            var list = new List<string>();
            if (session.IsRoomHost)
                foreach (var address in LocalSession.LocalAddresses()) list.Add(address + ":" + session.RoomPort);
            else
                list.Add((session.RoomAddress.Contains(":") ? "[" + session.RoomAddress + "]" : session.RoomAddress) + ":" + session.RoomPort);
            if (list.Count == 0) list.Add("127.0.0.1:" + session.RoomPort);
            roomAddresses = string.Join("  /  ", list);
        }

        private string Who(LobbyRules.Member member)
        {
            var name = member.Name.Length > 0 ? member.Name : GameText.Get("lobby.noName", member.Id);
            return member.Id == session.LocalId ? GameText.Get("lobby.you", name) : name;
        }

        private void RefreshLobby()
        {
            var room = session.Room;
            int chosen = lobby.selected >= 0 && lobby.selected < LobbyRules.SeatCount ? lobby.selected : -1;
            var me = room?.Find(session.LocalId);
            if (chosen >= 0) cardSeat = chosen;
            else if (me != null && me.Seated) cardSeat = me.Seat;
            if (stage) stage.Highlight(cardSeat < LobbyRules.ExplorerSeats ? cardSeat : -1);
            lobbyAddress.text = session.ServerRoom > 0 ? GameText.Get("lobby.serverRoom", session.ServerRoom)
                : GameText.Get(session.IsRoomHost ? "lobby.hostAddress" : "lobby.joined", roomAddresses);
            lobbyNote.text = session.IsRoomHost ? GameText.Get("lobby.portNote", session.RoomPort) : "";
            cardTitle.text = GameText.Get(CardTitles[cardSeat]);
            cardLine.text = GameText.Get(CardLines[cardSeat]);
            cardTitle.EnableInClassList("hako-card-title--ghost", cardSeat == LobbyRules.GhostSeat);

            for (int seat = 0; seat < LobbyRules.SeatCount; seat++)
            {
                var member = room?.SeatedAt(seat);
                // The explorer nods when someone takes them.
                if (stage && seat < LobbyRules.ExplorerSeats) stage.Taken(seat, member != null);
                seatWho[seat].text = member != null ? Who(member) : GameText.Get("lobby.empty");
                seatWho[seat].EnableInClassList("hako-seat-who--empty", member == null);
                seatWho[seat].EnableInClassList("hako-seat-who--you", member != null && member.Id == session.LocalId);
                seatMic[seat].style.display = member != null && session.Speaking(member.Id) ? DisplayStyle.Flex : DisplayStyle.None;
                seatState[seat].text = member == null ? "" : room.Owner == member.Id ? GameText.Get("lobby.owner")
                    : member.Ready ? GameText.Get("lobby.isReady") : "";
            }

            if (room == null || me == null)
            {
                lobbyStatus.text = GameText.Get("lobby.waiting");
                readyItem.element.SetEnabled(false);
                return;
            }
            if (room.Owner == session.LocalId)
            {
                readyLabel.text = GameText.Get("lobby.start");
                var check = room.CanStart(session.LocalId);
                readyItem.element.SetEnabled(check == LobbyRules.StartCheck.Ok);
                switch (check)
                {
                    case LobbyRules.StartCheck.Unseated: lobbyStatus.text = GameText.Get("lobby.blocked.unseated"); break;
                    case LobbyRules.StartCheck.NotReady: lobbyStatus.text = GameText.Get("lobby.blocked.notReady"); break;
                    case LobbyRules.StartCheck.NoGhost: lobbyStatus.text = GameText.Get("lobby.blocked.noGhost"); break;
                    case LobbyRules.StartCheck.TooFewExplorers:
                        lobbyStatus.text = GameText.Get("lobby.blocked.fewExplorers", room.MinExplorers);
                        break;
                    default: lobbyStatus.text = GameText.Get("lobby.canStart"); break;
                }
            }
            else
            {
                readyLabel.text = GameText.Get(me.Ready ? "lobby.unready" : "lobby.ready");
                readyItem.element.SetEnabled(me.Seated);
                lobbyStatus.text = GameText.Get(!me.Seated ? "lobby.pickSeat" : me.Ready ? "lobby.waitOwner" : "lobby.pressReady");
            }
            // Development builds start with whoever sits (UI proposal 8.5), so one person can test.
            if (room.MinExplorers == 0 && !room.NeedsGhost)
                lobbyStatus.text += "\n" + GameText.Get("lobby.devRules");
        }

        // A microphone drawn in code, white on clear (tinted by the style): a capsule head, the cradle under it, a stem
        // and a foot. Also the mark by the dead who talk to each other (SpectatorView.DrawTalkers).
        internal static Texture2D MicTexture()
        {
            if (micTexture) return micTexture;
            const int size = 64;
            micTexture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "LobbyMic", wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float px = x + .5f, py = size - (y + .5f);   // py from the top
                    // The head: a capsule from (32, 14) to (32, 30), radius 10.
                    float head = Capsule(px, py, 32f, 14f, 30f, 10f);
                    // The cradle: the lower half of a ring round the head, radius 16, 3 thick.
                    float ring = Mathf.Abs(Vector2.Distance(new Vector2(px, py), new Vector2(32f, 30f)) - 16f) - 1.6f;
                    if (py < 30f) ring = Mathf.Max(ring, 30f - py);
                    float stem = BoxDistance(px, py, 32f, 52f, 1.6f, 6f);
                    float foot = BoxDistance(px, py, 32f, 57.5f, 10f, 1.6f);
                    float d = Mathf.Min(Mathf.Min(head, ring), Mathf.Min(stem, foot));
                    byte alpha = (byte)(Mathf.Clamp01(.5f - d) * 255f);
                    pixels[y * size + x] = new Color32(255, 255, 255, alpha);
                }
            micTexture.SetPixels32(pixels);
            micTexture.Apply(false, true);
            return micTexture;
        }

        private static float Capsule(float x, float y, float cx, float top, float bottom, float radius) =>
            Vector2.Distance(new Vector2(x, y), new Vector2(cx, Mathf.Clamp(y, top, bottom))) - radius;

        private static float BoxDistance(float x, float y, float cx, float cy, float halfWidth, float halfHeight)
        {
            float dx = Mathf.Abs(x - cx) - halfWidth, dy = Mathf.Abs(y - cy) - halfHeight;
            return Mathf.Max(dx, dy);
        }

        private void TakeSeat(int seat) => session.Ask(LobbyRules.Ask.Seat, seat);

        private void MoveAlongSeats(int from, int step) =>
            Select(lobby, (from + step + LobbyRules.SeatCount) % LobbyRules.SeatCount, true);

        private void ReadyOrStart()
        {
            var room = session.Room;
            var me = room?.Find(session.LocalId);
            if (me == null) return;
            if (room.Owner == session.LocalId) session.Ask(LobbyRules.Ask.Start);
            else session.Ask(LobbyRules.Ask.Ready, me.Ready ? 0 : 1);
        }

        private void ConfirmLeaveRoom()
        {
            ShowDialog(GameText.Get(session.IsRoomHost ? "lobby.leaveHost" : "lobby.leaveAsk"),
                ("lobby.leaveYes", (System.Action)session.LeaveRoom), ("dialog.cancel", (System.Action)null));
        }

        // Where a name goes: x is its middle, y its bottom edge (the tag hangs up and to both sides from there).
        private struct TagSpot
        {
            public Label tag;
            public int seat;
            public float x, y, width, height;
        }

        private const float TagGap = 6f;

        // The player names over the explorers they took, kept over their heads as the camera drifts. They stay
        // between the texts on the left and the seat list, and one that would cover another goes up above it.
        private void PlaceTags()
        {
            var room = session ? session.Room : null;
            var view = stage ? stage.View : null;
            tagSpots.Clear();
            for (int seat = 0; seat < tags.Count; seat++)
            {
                var tag = tags[seat];
                var member = room?.SeatedAt(seat);
                if (member == null || view == null || root.panel == null || !stage.Head(seat, out var head) ||
                    view.WorldToViewportPoint(head).z <= 0f)
                {
                    tag.style.display = DisplayStyle.None;
                    continue;
                }
                var at = RuntimePanelUtils.CameraTransformWorldToPanel(root.panel, head, view);
                tag.text = Who(member);
                tag.EnableInClassList("hako-tag--you", member.Id == session.LocalId);
                tag.style.display = DisplayStyle.Flex;
                // A tag shown this frame has no size until the next layout: 0 lets it be placed as a point for a frame.
                tagSpots.Add(new TagSpot
                {
                    tag = tag, seat = seat, x = at.x, y = at.y,
                    width = Sized(tag.resolvedStyle.width), height = Sized(tag.resolvedStyle.height),
                });
            }
            tagSpots.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.seat.CompareTo(b.seat));
            float from = lobbyLeft.worldBound.xMax + TagGap, to = lobbyRoster.worldBound.xMin - TagGap;
            for (int i = 0; i < tagSpots.Count; i++)
            {
                var spot = tagSpots[i];
                if (to - from >= spot.width) spot.x = Mathf.Clamp(spot.x, from + spot.width * .5f, to - spot.width * .5f);
                // Up past every name already placed that it would cover; a move can uncover the next clash, so again.
                for (int pass = 0; pass < i; pass++)
                {
                    bool moved = false;
                    for (int j = 0; j < i; j++)
                    {
                        var other = tagSpots[j];
                        if (Mathf.Abs(spot.x - other.x) < (spot.width + other.width) * .5f + TagGap &&
                            spot.y - spot.height < other.y + TagGap && other.y - other.height < spot.y + TagGap)
                        {
                            spot.y = other.y - other.height - TagGap;
                            moved = true;
                        }
                    }
                    if (!moved) break;
                }
                tagSpots[i] = spot;
                spot.tag.style.left = spot.x;
                spot.tag.style.top = spot.y;
            }
        }

        private static float Sized(float length) => float.IsNaN(length) ? 0f : length;
    }
}
