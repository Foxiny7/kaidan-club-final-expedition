#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using HakoOnna.Localization;
using HakoOnna.Rules;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Development builds: -hakoRoomShot <folder> -hakoRoomShotRole <role> plays one part of a test of the game's own
    // server (UI proposal 10.9), saves pictures of what it sees and quits. The rooms run on this PC for it, e.g.
    //   HakoOnna.exe -batchmode -nographics -hakoMode dedicated -hakoPort 7781 -hakoListen 127.0.0.1
    // and the players are pointed at them with -hakoServer 127.0.0.1 -hakoServerPort 7781. They wait for each other
    // through files in the folder (<role>.ready, <role>.lobby, done.flag). The parts:
    //   create, second  开始游戏 at the same moment: each must end up the owner of a room of its own
    //   join            once both are in, the first room on the list
    //   full            then 开始游戏 with every room taken, and the list; writes done.flag for the others to quit
    //   down            no server there: the list and 开始游戏 both say so
    //   states          rooms of its own on the status ports (RoomBeacon), one in each state the list shows; then
    //                   开始游戏 takes the empty one, where no game runs, and the menu comes back saying it has gone
    //   version         rooms of its own, all of another version: 开始游戏 says so
    //   voicehost, voicejoin  the lobby's voice (the user, 2026-12-04): one creates a room, the other joins it from
    //                   the list, each takes a seat; both run with -hakoVoiceTone -hakoVoiceLog, so each must hear the
    //                   other in the lobby and see the microphone by the other's name
    internal sealed partial class GameMenu
    {
        private static bool roomShotsRan, roomShotsGone;
        // The name this PC's player had saved: the test's own names are put back to it before quitting.
        private static string roomShotsName;
        private static readonly List<RoomBeacon> fakeRooms = new List<RoomBeacon>();
        private bool roomWaitFailed;

        // Made-up rooms in order from room 1: players, in a match, owner, of another version.
        private static readonly (int players, bool started, string owner, bool other)[] StateRooms =
        {
            (3, false, "Ayaka", false),
            (6, false, "MidnightRambler7", false),
            (4, true, "小林", false),
            (2, false, "Tetsuya", true),
            (1, false, "", false),
            (0, false, "", false),
        };

        private static readonly (int players, bool started, string owner, bool other)[] OtherVersionRooms =
        {
            (0, false, "", true),
            (0, false, "", true),
            (2, false, "Ayaka", true),
        };

        private IEnumerator RoomShots(string folder)
        {
            var role = LocalSession.Argument("-hakoRoomShotRole");
            var prefix = role + "_" + GameText.Code(GameText.Current) + "_";
            if (roomShotsRan)
            {
                // states: the scenes have loaded again after the room it was entering went away.
                if (roomShotsGone)
                {
                    yield return Wait(1.5f);
                    yield return Shot(folder, prefix + "04_room_gone");
                    QuitRoomShots(folder, role);
                }
                yield break;
            }
            roomShotsRan = true;
            roomShotsName = SavedName;
            Directory.CreateDirectory(folder);
            yield return Wait(2f);
            IEnumerator part = null;
            switch (role)
            {
                case "create":
                case "second": part = CreatorShots(folder, role, prefix); break;
                case "join": part = JoinerShots(folder, prefix); break;
                case "full": part = FullShots(folder, prefix); break;
                case "down": part = DownShots(folder, prefix); break;
                case "states": part = StateShots(folder, prefix); break;
                case "version": part = VersionShots(folder, prefix); break;
                case "voicehost": part = VoiceHostShots(folder, prefix); break;
                case "voicejoin": part = VoiceJoinShots(folder, prefix); break;
                default: Debug.LogError("[RoomShots] Unknown -hakoRoomShotRole '" + role + "'."); break;
            }
            if (part != null) yield return part;
            if (!roomShotsGone) QuitRoomShots(folder, role);
        }

        private IEnumerator CreatorShots(string folder, string role, string prefix)
        {
            OpenCreate();
            createName.value = role == "create" ? "Kenji" : "小林";
            yield return Shot(folder, prefix + "01_create");
            // Both press 开始游戏 at the same moment: one second after the later of the two was ready.
            SetFlag(folder, role + ".ready");
            yield return Until(() => Flag(folder, "create.ready") && Flag(folder, "second.ready"), 180f, "both creators");
            if (roomWaitFailed) yield break;
            var first = File.GetLastWriteTimeUtc(Path.Combine(folder, "create.ready"));
            var second = File.GetLastWriteTimeUtc(Path.Combine(folder, "second.ready"));
            var go = (first > second ? first : second).AddSeconds(1);
            while (DateTime.UtcNow < go) yield return null;
            Debug.Log("[RoomShots] " + role + ": 开始游戏 at " + DateTime.UtcNow.ToString("HH:mm:ss.fff"));
            CreateServerRoom();
            yield return Shot(folder, prefix + "02_creating");
            yield return Until(() => TopPage != null && TopPage.id == PageId.Lobby, 30f, "the room");
            if (roomWaitFailed) yield break;
            yield return Wait(2.5f);
            yield return Shot(folder, prefix + "03_lobby");
            var room = session.Room;
            bool owner = room != null && room.Owner == session.LocalId;
            Debug.Log("[RoomShots] " + role + ": in room " + session.ServerRoom + (owner ? " as its owner" : ", NOT its owner"));
            SetFlag(folder, role + ".lobby", session.ServerRoom + (owner ? " owner" : " member"));
            yield return Until(() => Flag(folder, "done.flag"), 300f, "done.flag");
        }

        private IEnumerator JoinerShots(string folder, string prefix)
        {
            yield return Until(() => Flag(folder, "create.lobby") && Flag(folder, "second.lobby"), 300f, "both rooms");
            if (roomWaitFailed) yield break;
            OpenRooms();
            roomsName.value = "Ayaka";
            yield return Wait(1.5f);
            yield return Shot(folder, prefix + "01_rooms");
            Move(TopPage, 1);
            yield return Shot(folder, prefix + "02_rooms_chosen");
            Activate(TopPage);
            yield return Until(() => TopPage != null && TopPage.id == PageId.Lobby, 30f, "the room");
            if (roomWaitFailed) yield break;
            yield return Wait(2.5f);
            yield return Shot(folder, prefix + "03_lobby");
            Debug.Log("[RoomShots] join: in room " + session.ServerRoom + " with " + (session.Room?.Members.Count ?? 0) + " players");
            SetFlag(folder, "join.lobby", session.ServerRoom.ToString());
            yield return Until(() => Flag(folder, "done.flag"), 300f, "done.flag");
        }

        private IEnumerator FullShots(string folder, string prefix)
        {
            yield return Until(() => Flag(folder, "join.lobby"), 400f, "the joiner");
            if (roomWaitFailed) yield break;
            OpenCreate();
            createName.value = "Tetsuya";
            CreateServerRoom();
            yield return Until(() => TopPage != null && TopPage.id == PageId.Dialog, 15f, "the notice");
            yield return Shot(folder, prefix + "01_create_full");
            Pop();
            Pop();
            OpenRooms();
            roomsName.value = "Tetsuya";
            yield return Wait(1.5f);
            yield return Shot(folder, prefix + "02_rooms");
            SetFlag(folder, "done.flag");
        }

        private IEnumerator DownShots(string folder, string prefix)
        {
            OpenRooms();
            yield return Shot(folder, prefix + "01_rooms_asking");
            yield return Wait(3f);
            yield return Shot(folder, prefix + "02_rooms_down");
            Pop();
            OpenCreate();
            CreateServerRoom();
            yield return Until(() => TopPage != null && TopPage.id == PageId.Dialog, 10f, "the notice");
            yield return Shot(folder, prefix + "03_create_down");
        }

        private IEnumerator StateShots(string folder, string prefix)
        {
            OpenFakeRooms(StateRooms);
            OpenRooms();
            roomsName.value = "Kenji";
            yield return Wait(1.5f);
            yield return Shot(folder, prefix + "01_rooms");
            Move(TopPage, 1);
            yield return Shot(folder, prefix + "02_rooms_chosen");
            Pop();
            OpenCreate();
            createName.value = "Kenji";
            CreateServerRoom();
            yield return Until(() => connectingKey == "menu.entering", 10f, "the claim");
            if (roomWaitFailed) yield break;
            yield return Shot(folder, prefix + "03_entering");
            Debug.Log("[RoomShots] states: 开始游戏 took room " + connectingTo);
            // Nothing plays there: after about ten seconds of knocking the scenes load again, and RoomShots goes on
            // with the notice then (above).
            roomShotsGone = true;
            yield return Until(() => session.Leaving, 30f, "the room to give up");
            if (roomWaitFailed) roomShotsGone = false;
        }

        private IEnumerator VoiceHostShots(string folder, string prefix)
        {
            OpenCreate();
            createName.value = "Kenji";
            CreateServerRoom();
            yield return Until(() => TopPage != null && TopPage.id == PageId.Lobby, 30f, "the room");
            if (roomWaitFailed) yield break;
            session.Ask(LobbyRules.Ask.Seat, 0);
            SetFlag(folder, "voicehost.lobby", session.ServerRoom.ToString());
            yield return Until(() => Flag(folder, "voicejoin.lobby"), 120f, "the joiner");
            if (roomWaitFailed) yield break;
            yield return VoiceCheck(folder, prefix, "voicehost");
            yield return Until(() => Flag(folder, "voicejoin.heard"), 60f, "the joiner's check");
            SetFlag(folder, "done.flag");
        }

        private IEnumerator VoiceJoinShots(string folder, string prefix)
        {
            yield return Until(() => Flag(folder, "voicehost.lobby"), 120f, "the host's room");
            if (roomWaitFailed) yield break;
            OpenRooms();
            roomsName.value = "Ayaka";
            yield return Wait(1.5f);
            Move(TopPage, 1);
            Activate(TopPage);
            yield return Until(() => TopPage != null && TopPage.id == PageId.Lobby, 30f, "the room");
            if (roomWaitFailed) yield break;
            session.Ask(LobbyRules.Ask.Seat, 1);
            SetFlag(folder, "voicejoin.lobby", session.ServerRoom.ToString());
            yield return VoiceCheck(folder, prefix, "voicejoin");
            yield return Until(() => Flag(folder, "done.flag"), 60f, "done.flag");
        }

        // Both talk the whole time (-hakoVoiceTone): after a few seconds each has heard the other and sees the mark.
        private IEnumerator VoiceCheck(string folder, string prefix, string role)
        {
            yield return Wait(4f);
            yield return Shot(folder, prefix + "01_lobby_voice");
            var room = session.Room;
            int heard = 0, marks = 0;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            heard = session.Voice ? session.Voice.FramesHeard : 0;
#endif
            if (room != null)
                foreach (var member in room.Members)
                    if (member.Id != session.LocalId && session.Speaking(member.Id)) marks++;
            Debug.Log("[RoomShots] " + role + ": lobby voice frames heard " + heard + ", others marked talking " + marks +
                      ", talking myself " + (session.Voice && session.Voice.Talking));
            SetFlag(folder, role + ".heard", heard + " " + marks);
        }

        private IEnumerator VersionShots(string folder, string prefix)
        {
            OpenFakeRooms(OtherVersionRooms);
            OpenCreate();
            createName.value = "Kenji";
            CreateServerRoom();
            yield return Until(() => TopPage != null && TopPage.id == PageId.Dialog, 10f, "the notice");
            yield return Shot(folder, prefix + "01_create_version");
            Pop();
            Pop();
            OpenRooms();
            yield return Wait(1.5f);
            yield return Shot(folder, prefix + "02_rooms_version");
        }

        private static void OpenFakeRooms((int players, bool started, string owner, bool other)[] rooms)
        {
            for (int i = 0; i < rooms.Length; i++)
            {
                var made = rooms[i];
                var beacon = RoomBeacon.Open(RoomServer.Address, RoomServer.StatusPort(i + 1),
                    made.other ? "0.0.9" : Application.version);
                if (beacon == null) continue;
                beacon.Publish(made.players, made.started, made.owner);
                fakeRooms.Add(beacon);
            }
        }

        private IEnumerator Until(Func<bool> done, float seconds, string what)
        {
            var until = Time.realtimeSinceStartup + seconds;
            while (!done() && Time.realtimeSinceStartup < until) yield return null;
            roomWaitFailed = !done();
            if (roomWaitFailed) Debug.LogError("[RoomShots] Timed out waiting for " + what + ".");
        }

        private static bool Flag(string folder, string name) => File.Exists(Path.Combine(folder, name));

        private static void SetFlag(string folder, string name, string text = "") =>
            File.WriteAllText(Path.Combine(folder, name), text);

        private static void QuitRoomShots(string folder, string role)
        {
            foreach (var room in fakeRooms) room.Dispose();
            fakeRooms.Clear();
            if (roomShotsName != null)
            {
                SavedName = roomShotsName;
                PlayerPrefs.Save();
            }
            Debug.Log("[RoomShots] " + role + ": done, pictures in " + folder);
            Application.Quit();
        }
    }
}
#endif
