using System;
using System.Globalization;
using HakoOnna.Localization;
using HakoOnna.Rules;
using UnityEngine;
using UnityEngine.UIElements;

namespace HakoOnna.Multiplayer
{
    // The main menu (UI proposal 3.2 and 10.9): 开始游戏 opens a room on the game's own server and 加入房间 lists its
    // rooms (both GameMenu.Rooms.cs), then 公告 (GameMenu.Notes.cs), 设置, 制作人员 and 退出游戏. Development builds also host a room on this PC
    // (本机建房) or join one by address (按地址加入), and have 单人测试. The name, the address and the port typed last are
    // kept for next time.
    internal sealed partial class GameMenu
    {
        private TextField hostName, hostPort, joinName, joinAddress;
        private Label hostError, joinError;
        // The connecting page: its line (a table key) and what fills it in.
        private string connectingKey = "menu.connecting", connectingTo = "";

        private static string SavedName
        {
            get => PlayerPrefs.GetString(PrefsPrefix + "Name", "");
            set => PlayerPrefs.SetString(PrefsPrefix + "Name", value);
        }

        private static string SavedAddress
        {
            get => PlayerPrefs.GetString(PrefsPrefix + "Address", "");
            set => PlayerPrefs.SetString(PrefsPrefix + "Address", value);
        }

        private static int SavedPort
        {
            get => PlayerPrefs.GetInt(PrefsPrefix + "Port", LocalSession.Port);
            set => PlayerPrefs.SetInt(PrefsPrefix + "Port", value);
        }

        private void BuildLoading()
        {
            var page = NewPage(PageId.Loading, "hako-loading");
            var label = loadingLabel = Plain(page.root, "hako-loading-text");
            Bind(label, () => GameText.Get(loadingKey));
            page.shown = () => label.text = GameText.Get(loadingKey);
            // The update at launch says what it does here (GameMenu.Updater.cs).
            page.refresh.Add(() => label.text = UpdateLine() ?? GameText.Get(loadingKey));
            page.back = () => { };
        }

        private void BuildMain()
        {
            var page = NewPage(PageId.Main, "hako-main");
            // The Chinese title in both languages: it is the game's logo (language session, 2026-11-29). Since
            // 2026-12-01 a picture, not text: worn red print (Assets/_Art/Tools~/ui_logo.py, UI proposal 11.8).
            // The English interface shows the English logo, The Kaidan Club's Last Field Trip (user 2026-12-01).
            var title = Box(page.root, "hako-title");
            var logo = Box(title, "hako-logo");
            WearLogo(logo);
            page.refresh.Add(() => logo.EnableInClassList("hako-logo--en", GameText.Current == GameLanguage.English));
            var list = Box(page.root, "hako-menu");
            AddRejoin(page, list);   // 重新加入对局, only while a match is remembered (GameMenu.Rejoin.cs)
            Word(page, list, "menu.host", OpenCreate);
            Word(page, list, "menu.join", OpenRooms);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            // Editor and development builds: a room on this PC or one by its address, as before the server (the user,
            // 2026-12-04), and one person straight into the house (LocalSession.StartSolo).
            Word(page, list, "menu.hostLocal", OpenHost);
            Word(page, list, "menu.joinAddress", OpenJoin);
            Word(page, list, "menu.solo", StartSolo);
#endif
            Word(page, list, "menu.notes", OpenNotes);   // 公告 (GameMenu.Notes.cs)
            Word(page, list, "menu.settings", () => Push(PageId.Settings));
            Word(page, list, "menu.credits", () => Push(PageId.Credits));
            Word(page, list, "menu.quit", Quit);
            page.back = () => { };
        }

        private void BuildHost()
        {
            var page = NewPage(PageId.Host, "hako-form-page");
            var form = Box(page.root, "hako-form");
            Text(form, "menu.hostLocal", "hako-heading");
            Text(form, "menu.hostNote", "hako-note");
            hostName = Field(page, form, "menu.name", LobbyRules.MaxNameLength, CreateRoom);
            hostPort = Field(page, form, "menu.port", 5, CreateRoom);
            hostError = Plain(form, "hako-error");
            var buttons = Box(form, "hako-buttons");
            Word(page, buttons, "menu.create", CreateRoom);
            Word(page, buttons, "menu.back", Pop);
        }

        private void BuildJoin()
        {
            var page = NewPage(PageId.Join, "hako-form-page");
            var form = Box(page.root, "hako-form");
            Text(form, "menu.joinAddress", "hako-heading");
            Text(form, "menu.joinNote", "hako-note");
            joinName = Field(page, form, "menu.name", LobbyRules.MaxNameLength, JoinRoom);
            joinAddress = Field(page, form, "menu.address", 128, JoinRoom);
            joinAddress.textEdition.placeholder = GameText.Get("menu.addressHint");
            joinError = Plain(form, "hako-error");
            var buttons = Box(form, "hako-buttons");
            Word(page, buttons, "menu.joinGo", JoinRoom);
            Word(page, buttons, "menu.back", Pop);
        }

        private void BuildConnecting()
        {
            var page = NewPage(PageId.Connecting, "hako-form-page");
            var form = Box(page.root, "hako-form");
            var label = Plain(form, "hako-heading");
            Bind(label, () => GameText.Get(connectingKey, connectingTo));
            page.shown = () => label.text = GameText.Get(connectingKey, connectingTo);
            var buttons = Box(form, "hako-buttons");
            Word(page, buttons, "menu.cancel", CancelJoin);
            page.back = CancelJoin;
            // 开始游戏 picks its room while this page is up (GameMenu.Rooms.cs).
            page.update = UpdateCreate;
        }

        private void BuildCredits()
        {
            var page = NewPage(PageId.Credits, "hako-credits-page");
            var box = Box(page.root, "hako-credits");
            Text(box, "credits.title", "hako-heading");
            Text(box, "credits.assets", "hako-credits-head");
            Text(box, "credits.assetsList", "hako-credits-body");
            Text(box, "credits.fonts", "hako-credits-head");
            Text(box, "credits.fontsList", "hako-credits-body");
            Text(box, "credits.tools", "hako-credits-head");
            Text(box, "credits.toolsList", "hako-credits-body");
            Text(box, "credits.thanks", "hako-note");
            var buttons = Box(box, "hako-buttons");
            Word(page, buttons, "menu.back", Pop);
        }

        // A labelled text box. Enter in it does `submit`.
        private TextField Field(Page page, VisualElement parent, string labelKey, int maxLength, Action submit)
        {
            var row = new VisualElement();
            row.AddToClassList("hako-field-row");
            Text(row, labelKey, "hako-field-label");
            var field = new TextField { maxLength = maxLength };
            field.AddToClassList("hako-field");
            row.Add(field);
            parent.Add(row);
            Hook(page, new Item { element = row, field = field, activate = submit, line = true });
            return field;
        }

        private void OpenHost()
        {
            hostName.value = SavedName;
            hostPort.value = SavedPort.ToString(CultureInfo.InvariantCulture);
            hostError.text = "";
            Push(PageId.Host);
        }

        private void OpenJoin()
        {
            joinName.value = SavedName;
            joinAddress.value = SavedAddress;
            joinAddress.textEdition.placeholder = GameText.Get("menu.addressHint");
            joinError.text = "";
            Push(PageId.Join);
        }

        private void CreateRoom()
        {
            if (!LobbyRules.TryParsePort(hostPort.value, out var port))
            {
                hostError.text = GameText.Get("menu.badPort");
                UiSound.Play(UiSound.Cue.Denied);
                return;
            }
            var name = LobbyRules.CleanName(hostName.value);
            SavedName = name;
            SavedPort = port;
            PlayerPrefs.Save();
            if (session.HostRoom(name, port)) Reset(PageId.Lobby);
        }

        private void JoinRoom()
        {
            if (!LobbyRules.TryParseAddress(joinAddress.value, LocalSession.Port, out var host, out var port))
            {
                joinError.text = GameText.Get("menu.badAddress");
                UiSound.Play(UiSound.Cue.Denied);
                return;
            }
            var name = LobbyRules.CleanName(joinName.value);
            SavedName = name;
            SavedAddress = joinAddress.value.Trim();
            PlayerPrefs.Save();
            connectingKey = "menu.connecting";
            connectingTo = host.Contains(":") ? "[" + host + "]:" + port : host + ":" + port;
            session.JoinRoom(host, port, name);
            Reset(PageId.Connecting);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // 单人测试: the match has begun by the time this returns, and Sync closes the menu on the next frame with the mouse
        // left to the pawn (the room page here would free it). The room page only if the start was refused.
        private void StartSolo()
        {
            if (session.StartSolo(SavedName, (ushort)SavedPort) && session.Room is { Started: false })
                Reset(PageId.Lobby);
        }
#endif

        // Back to a fresh main menu (the scenes load again, as after any room); while 开始游戏 is still picking a room,
        // back to its page.
        private void CancelJoin()
        {
            if (!CancelCreate()) session.ReturnToMenu(null);
        }

        private static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
