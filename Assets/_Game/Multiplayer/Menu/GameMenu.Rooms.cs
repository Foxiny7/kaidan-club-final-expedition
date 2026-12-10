using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HakoOnna.Localization;
using HakoOnna.Rules;
using UnityEngine;
using UnityEngine.UIElements;

namespace HakoOnna.Multiplayer
{
    // The rooms on the game's own server (RoomServer, UI proposal 10.9), so that nobody types an address: 开始游戏 opens
    // an empty room there with the player as its owner, and 加入房间 lists the rooms with people in them, joined with a
    // click. The rooms are dedicated servers; RoomBrowser asks them how they are, twice a second while a page needs it.
    internal sealed partial class GameMenu
    {
        // 开始游戏 hears the rooms this long before it picks one (an answer comes back in about a quarter of a second,
        // from America to the server in Hong Kong).
        private const float AnswersWait = .8f;
        // A room that has not answered a claim this long is passed over for the next.
        private const float ClaimWait = 1.5f;

        // Row n of the list is always room n + 1, so a chosen row stays on its room as others come and go.
        private sealed class RoomRow
        {
            internal VisualElement element;
            internal Label owner, count, state, ping;
            internal bool shown;
        }

        private readonly RoomRow[] roomRows = new RoomRow[RoomStatus.MaxRooms];
        private TextField createName, roomsName;
        private Label roomsStatus;
        private RoomBrowser browser;
        // 开始游戏 while it picks a room: the name to join with, when it began, the free rooms still to try, the one
        // asked for (0 = none) and since when.
        private bool creating, roomsPicked;
        private string creatingName = "";
        private float creatingSince, claimSince;
        private readonly List<int> freeRooms = new List<int>();
        private int claiming;

        private void BuildCreate()
        {
            var page = NewPage(PageId.Create, "hako-form-page");
            var form = Box(page.root, "hako-form");
            Text(form, "menu.host", "hako-heading");
            Text(form, "menu.createNote", "hako-note");
            createName = Field(page, form, "menu.name", LobbyRules.MaxNameLength, CreateServerRoom);
            var buttons = Box(form, "hako-buttons");
            Word(page, buttons, "menu.create", CreateServerRoom);
            Word(page, buttons, "menu.back", Pop);
        }

        private void BuildRooms()
        {
            var page = NewPage(PageId.Rooms, "hako-rooms-page");
            var panel = Box(page.root, "hako-rooms");
            Text(panel, "menu.join", "hako-heading");
            // Enter in the name goes on down to the rooms.
            roomsName = Field(page, panel, "menu.name", LobbyRules.MaxNameLength, () => Move(page, 1));
            var head = Box(panel, "hako-room-head");
            Text(head, "menu.roomsNumber", "hako-col-room");
            Text(head, "menu.roomsOwner", "hako-col-owner");
            Text(head, "menu.roomsCount", "hako-col-count");
            Text(head, "menu.roomsState", "hako-col-state");
            Text(head, "menu.roomsPing", "hako-col-ping");
            for (int i = 0; i < roomRows.Length; i++)
            {
                var row = roomRows[i] = new RoomRow { element = new VisualElement() };
                row.element.AddToClassList("hako-room");
                Plain(row.element, "hako-col-room").text = (i + 1).ToString(CultureInfo.InvariantCulture);
                row.owner = Plain(row.element, "hako-col-owner");
                row.owner.AddToClassList("hako-room-owner");
                row.count = Plain(row.element, "hako-col-count");
                row.state = Plain(row.element, "hako-col-state");
                row.ping = Plain(row.element, "hako-col-ping");
                row.element.style.display = DisplayStyle.None;
                row.element.SetEnabled(false);
                panel.Add(row.element);
                int room = i + 1;
                Hook(page, new Item { element = row.element, line = true, activate = () => JoinListed(room) });
            }
            roomsStatus = Plain(panel, "hako-note");
            roomsStatus.AddToClassList("hako-rooms-status");
            var buttons = Box(panel, "hako-buttons");
            Word(page, buttons, "menu.back", Pop);
            page.shown = () =>
            {
                OpenBrowser();
                RefreshRooms();
            };
            page.hidden = CloseBrowser;
            page.update = RefreshRooms;
        }

        private void OpenCreate()
        {
            createName.value = SavedName;
            Push(PageId.Create);
        }

        private void OpenRooms()
        {
            roomsName.value = SavedName;
            Push(PageId.Rooms);
        }

        private void OpenBrowser()
        {
            if (browser == null) browser = new RoomBrowser();
        }

        private void CloseBrowser()
        {
            browser?.Dispose();
            browser = null;
        }

        // The rooms as they last answered: a row for each room with someone in it, in number order. One that can't be
        // joined (full, in a match, another version of the game) stays on the list but can't be chosen.
        private void RefreshRooms()
        {
            if (browser == null) return;
            browser.Tick();
            foreach (var row in roomRows) row.shown = false;
            int listed = 0;
            foreach (var room in browser.Rooms)
            {
                if (!room.Info.Listed || room.Number > roomRows.Length) continue;
                listed++;
                ShowRoom(roomRows[room.Number - 1], room);
            }
            foreach (var row in roomRows)
            {
                if (row.shown) continue;
                row.element.style.display = DisplayStyle.None;
                row.element.SetEnabled(false);
            }
            roomsStatus.text = browser.Unreachable ? GameText.Get("menu.roomsDown")
                : !browser.HeardAny ? GameText.Get("menu.roomsAsking")
                : listed == 0 ? GameText.Get("menu.roomsNone") : "";
            roomsStatus.style.display = roomsStatus.text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void ShowRoom(RoomRow row, RoomBrowser.Room room)
        {
            var info = room.Info;
            bool sameVersion = info.Version == Application.version;
            row.shown = true;
            row.owner.text = string.IsNullOrEmpty(info.Owner) ? GameText.Get("menu.roomNoName") : info.Owner;
            row.count.text = info.Players.ToString(CultureInfo.InvariantCulture) + "/" +
                             LobbyRules.Capacity.ToString(CultureInfo.InvariantCulture);
            row.state.text = GameText.Get(!sameVersion ? "menu.roomVersion" : info.Started ? "menu.roomStarted"
                : info.Full ? "menu.roomFull" : "menu.roomWaiting");
            row.ping.text = room.Ping.ToString(CultureInfo.InvariantCulture) + " ms";
            row.element.style.display = DisplayStyle.Flex;
            // The room of the match this player was in, while it runs: chosen, it takes them back in (to watch, if
            // they were taken or out of the gate; the user, 2026-12-05: “我希望能直接进入游戏观战”).
            bool mine = sameVersion && info.Started && session && session.RejoinRoom == room.Number;
            row.element.SetEnabled(mine || (sameVersion && !info.Started && !info.Full));
        }

        private void JoinListed(int room)
        {
            if (session && session.RejoinRoom == room)
            {
                CloseBrowser();
                Rejoin();
                return;
            }
            var name = LobbyRules.CleanName(roomsName.value);
            SavedName = name;
            PlayerPrefs.Save();
            JoinServer(room, name);
        }

        private void JoinServer(int room, string playerName)
        {
            creating = false;
            CloseBrowser();
            connectingKey = "menu.entering";
            connectingTo = room.ToString(CultureInfo.InvariantCulture);
            session.JoinServerRoom(room, playerName);
            Reset(PageId.Connecting);
        }

        // 开始游戏: hear the rooms, hold the first empty one for this player (RoomStatus.Hold) and join it, which makes
        // them its owner. Two people starting at the same moment get different rooms: the slower one is refused and
        // asks for the next.
        private void CreateServerRoom()
        {
            creatingName = LobbyRules.CleanName(createName.value);
            SavedName = creatingName;
            PlayerPrefs.Save();
            CloseBrowser();
            OpenBrowser();
            creating = true;
            roomsPicked = false;
            claiming = 0;
            freeRooms.Clear();
            creatingSince = Time.realtimeSinceStartup;
            connectingKey = "menu.creating";
            connectingTo = "";
            Reset(PageId.Connecting);
        }

        // Each frame on the connecting page while 开始游戏 picks a room.
        private void UpdateCreate()
        {
            if (!creating || browser == null) return;
            browser.Tick();
            if (browser.Unreachable)
            {
                FailCreate("dialog.serverDown");
                return;
            }
            float now = Time.realtimeSinceStartup;
            if (claiming > 0)
            {
                if (browser.ClaimAnswer == true)
                {
                    JoinServer(claiming, creatingName);
                    return;
                }
                // Refused (someone was quicker) or not answered: the next one.
                if (browser.ClaimAnswer == null && now - claimSince < ClaimWait) return;
                claiming = 0;
            }
            if (!roomsPicked)
            {
                if (now - creatingSince < AnswersWait || !browser.HeardAny) return;
                var same = browser.Rooms.Where(room => room.Info.Version == Application.version).ToList();
                if (same.Count == 0)
                {
                    FailCreate("dialog.serverVersion");
                    return;
                }
                freeRooms.AddRange(same.Where(room => room.Info.Free).Select(room => room.Number));
                roomsPicked = true;
            }
            if (freeRooms.Count == 0)
            {
                FailCreate("dialog.serverFull");
                return;
            }
            claiming = freeRooms[0];
            freeRooms.RemoveAt(0);
            claimSince = now;
            browser.Claim(claiming);
        }

        // Back to 开始游戏's page with the reason (nothing was joined, so the scenes stay as they are).
        private void FailCreate(string key)
        {
            StopCreate();
            Reset(PageId.Main);
            OpenCreate();
            Notice(key);
        }

        // 取消 while 开始游戏 is still picking a room: straight back to its page. False once a room is being joined.
        private bool CancelCreate()
        {
            if (!creating) return false;
            StopCreate();
            Reset(PageId.Main);
            OpenCreate();
            return true;
        }

        private void StopCreate()
        {
            creating = false;
            claiming = 0;
            freeRooms.Clear();
            CloseBrowser();
        }
    }
}
