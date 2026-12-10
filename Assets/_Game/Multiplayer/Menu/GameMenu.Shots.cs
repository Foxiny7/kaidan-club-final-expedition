#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections;
using System.IO;
using HakoOnna.Art;
using HakoOnna.Rules;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Development builds: -hakoMenuShot <folder> goes through every page once, saves a picture of each and quits, so
    // the look can be checked without clicking through by hand. It hosts a room on the default port and starts a match
    // alone (development rooms start with anyone). Run it in a window, for example
    //   HakoOnna.exe -screen-fullscreen 0 -screen-width 1600 -screen-height 900 -hakoMenuShot D:\shots -hakoLanguage en
    internal sealed partial class GameMenu
    {
        private static readonly float[] ProbeLevels =
            { .006f, .008f, .01f, .013f, .016f, .02f, .025f, .032f, .04f, .05f, .065f, .08f };

        private IEnumerator Shots(string folder)
        {
            Directory.CreateDirectory(folder);
            yield return Wait(3f);
            yield return Shot(folder, "01_main");
            yield return StageShots(folder);
            Move(TopPage, 1);
            yield return Shot(folder, "02_main_join");
            OpenHost();
            yield return Shot(folder, "03_host");
            Pop();
            OpenJoin();
            joinAddress.value = "192.168.1.20:7777";
            yield return Shot(folder, "04_join");
            Pop();
            Push(PageId.Settings);
            Move(TopPage, 1);
            Move(TopPage, 1);
            yield return Shot(folder, "05_settings");
            // The sound page, and the music following its slider (MenuMusic reads the setting every frame).
            Push(PageId.Sound);
            yield return Shot(folder, "05b_sound");
            Debug.Log("[GameMenu] Music: " + MenuMusic.Describe());
            float music = GameSettings.MusicVolume;
            GameSettings.MusicVolume = music * .5f;
            yield return null;
            yield return null;
            Debug.Log("[GameMenu] Music at half its volume: " + MenuMusic.Describe());
            GameSettings.MusicVolume = music;
            Pop();
            Push(PageId.Brightness);
            yield return Shot(folder, "06_brightness");
            // The grading read off the dots: four more pictures, three linear values each (left, middle, right).
            for (int i = 0; i < ProbeLevels.Length; i += 3)
            {
                if (chart) chart.ShowLevels(ProbeLevels[i], ProbeLevels[i + 1], ProbeLevels[i + 2]);
                yield return Shot(folder, "06_probe_" + (i / 3 + 1));
            }
            Pop();
            Pop();
            Push(PageId.Credits);
            yield return Shot(folder, "07_credits");
            Pop();

            if (!session.HostRoom("Kenji", LocalSession.Port)) yield break;
            Reset(PageId.Lobby);
            // The camera glides over to the room's framing first.
            yield return Wait(2.2f);
            yield return Shot(folder, "08_lobby_empty");
            // Each of the five on the card in turn, looking at the camera (Daisuke first with the look he had before
            // 2026-12-04, to compare).
            MenuActor.ShotOldTorchGaze = true;
            session.Ask(LobbyRules.Ask.Seat, 0);
            yield return Wait(2.5f);
            yield return Shot(folder, "08a_card_0_before");
            MenuActor.ShotOldTorchGaze = false;
            for (int seat = 0; seat < LobbyRules.ExplorerSeats; seat++)
            {
                session.Ask(LobbyRules.Ask.Seat, seat);
                yield return Wait(2.5f);
                yield return Shot(folder, "08b_card_" + seat);
            }
            session.Ask(LobbyRules.Ask.Seat, 1);
            yield return Wait(.5f);
            Select(lobby, 3, true);
            yield return Shot(folder, "09_lobby_seated");
            // Four made-up players in the host's own room, to see the names over the heads side by side; gone again
            // before anything is sent or started.
            var others = new (ulong id, string name, int seat)[]
                { (9001, "Ayaka", 0), (9002, "MidnightRambler7", 2), (9003, "小林", 3), (9004, "Tetsuya", 4) };
            foreach (var other in others)
            {
                session.Room.Join(other.id, other.name);
                session.Room.TakeSeat(other.id, other.seat);
            }
            yield return Shot(folder, "09b_lobby_names");
            foreach (var other in others) session.Room.Leave(other.id);
            Select(lobby, LobbyRules.GhostSeat, true);
            yield return Shot(folder, "10_lobby_ghost");
            // The two watch seats (2026-12-05): one taken by a made-up player, the card of the other.
            session.Room.Join(9005, "Watcher");
            session.Room.TakeSeat(9005, LobbyRules.FirstWatchSeat);
            Select(lobby, LobbyRules.FirstWatchSeat + 1, true);
            yield return Shot(folder, "10b_lobby_watch");
            session.Room.Leave(9005);
            ConfirmLeaveRoom();
            yield return Shot(folder, "11_lobby_leave");
            Pop();
            Select(lobby, LobbyRules.SeatCount, true);
            session.Ask(LobbyRules.Ask.Start);
            // Through the gate intro first (GameMenu.Intro.cs; its own pictures are -hakoIntroShot's).
            yield return Wait(1f);
            var through = Time.realtimeSinceStartup + 40f;
            while (intro && Time.realtimeSinceStartup < through) yield return null;
            yield return Wait(3f);
            Debug.Log("[GameMenu] Music in the match: " + MenuMusic.Describe());
            Pause();
            yield return Shot(folder, "12_pause");
            Push(PageId.Settings);
            yield return Shot(folder, "13_settings_in_match");
            Push(PageId.Brightness);
            yield return Shot(folder, "14_brightness_in_match");
            Reset();
            yield return Wait(1f);
            Debug.Log("[GameMenu] Menu shots saved in " + folder);
            Application.Quit();
        }

        // Miho close from three sides (the gate wall is on her left): her side as the main camera sees it, her front and
        // her back, each with the camera in her hands and at her eye.
        private static readonly (float orbit, string name)[] MihoSides = { (0f, "side"), (-60f, "front"), (70f, "back") };

        // The five at the gate (UI proposal 10.7): the main menu a little later, Miho's flash, and each of them close
        // from the main camera's side, the others hidden (Miho from three sides, with the camera at her eye too).
        private IEnumerator StageShots(string folder)
        {
            if (!stage) yield break;
            yield return Wait(4f);
            yield return Shot(folder, "01b_main_later");
            if (stage.HasPhotographer)
            {
                stage.TakePhoto();
                var until = Time.realtimeSinceStartup + 5f;
                while (stage && !stage.Flashing && Time.realtimeSinceStartup < until) yield return null;
                yield return new WaitForEndOfFrame();
                ScreenCapture.CaptureScreenshot(Path.Combine(folder, "01c_main_flash.png"));
                yield return null;
                yield return Wait(2f);
            }
            for (int seat = 0; seat < ExplorerVisual.Names.Length && stage; seat++)
            {
                if (seat == MenuStage.MihoSeat && stage.HasPhotographer)
                {
                    foreach (var (orbit, side) in MihoSides)
                    {
                        // Between her own pictures (every 10-14 s), then one now, shot once the camera is at her eye.
                        stage.CloseUp(seat, orbit);
                        var until = Time.realtimeSinceStartup + 4f;
                        while (stage && stage.Photographing && Time.realtimeSinceStartup < until) yield return null;
                        yield return Shot(folder, $"01d_close_{seat}_{ExplorerVisual.Names[seat]}_{side}");
                        if (!stage) break;
                        stage.TakePhoto();
                        yield return Wait(.3f);
                        yield return Shot(folder, $"01e_close_{seat}_{ExplorerVisual.Names[seat]}_{side}_photo");
                        yield return Wait(1.8f);
                    }
                    continue;
                }
                stage.CloseUp(seat);
                yield return Shot(folder, $"01d_close_{seat}_{ExplorerVisual.Names[seat]}");
            }
            if (stage) stage.CloseUp(-1);
        }

        private static IEnumerator Wait(float seconds)
        {
            var until = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < until) yield return null;
        }

        // Long enough for the pen mark to finish, then the frame as the player sees it, the menu included.
        private static IEnumerator Shot(string folder, string name)
        {
            yield return Wait(.6f);
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(folder, name + ".png"));
            yield return null;
            yield return null;
        }
    }
}
#endif
