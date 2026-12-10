using HakoOnna.Localization;
using HakoOnna.Rules;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // The results page (rework 7.14, UI proposal 5.4), after the ending's picture (EndingCinematic): how the match
    // ended, how long it ran, and for each explorer who they played, what became of them and their rating, D to S;
    // under them, once a player played her, her row: how many she took of those counted, and her rating (the user,
    // 2026-12-05: “游戏结算新增一个郁子的评价”; MatchRules.GhostRating).
    // Drawn with the HUD's own skin (HudSkin), over what is left of the ending's last frame.
    // In a room (the user, 2026-12-05, point 26 of the second playtest: “结束对局后所有人都留在房间”) two ways on: 返回房间,
    // which waits for the others and then takes everyone back to the room on their seats (LocalSession.Again.cs; the
    // house loads again either way), and 离开房间, back to the main menu. Under them, how many have chosen and the
    // seconds left before everyone goes back by themselves. Elsewhere (the solo test, the quick launches): the main menu.
    internal sealed class ResultsScreen : MonoBehaviour
    {
        private const float FadeSeconds = .8f;

        private LocalSession session;
        private LocalSession.EndingInfo info;
        private float shown;
        private bool asked;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // EndingShots: the room's two ways on, also in the solo test it runs in, and the page once 返回房间 is pressed.
        internal bool TestRoom;
        internal void TestAsk() => asked = true;
#endif

        private bool RoomWays
        {
            get
            {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                if (TestRoom) return true;
#endif
                return session.InRoom && !session.Solo;
            }
        }

        internal static ResultsScreen Current { get; private set; }

        internal static ResultsScreen Show(LocalSession session, LocalSession.EndingInfo info)
        {
            if (Application.isBatchMode) return null;
            if (Current) Destroy(Current.gameObject);
            var screen = new GameObject("ResultsScreen").AddComponent<ResultsScreen>();
            screen.session = session;
            screen.info = info;
            Current = screen;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            return screen;
        }

        private void Update()
        {
            if (!session || session.Leaving)
            {
                Destroy(gameObject);
                return;
            }
            // The room opened again while this screen read on: it follows when the countdown runs out (LocalSession.Again.cs).
            if (session.RoomOpenAgain && session.AgainLeft <= 0f) session.BackToRoom();
            shown = Mathf.MoveTowards(shown, 1f, Time.unscaledDeltaTime / FadeSeconds);
        }

        private static string Clock(float seconds)
        {
            int whole = Mathf.Max(0, Mathf.RoundToInt(seconds));
            return (whole / 60).ToString("00") + ":" + (whole % 60).ToString("00");
        }

        private void OnGUI()
        {
            if (GameMenu.Open) return;
            UiText.Begin();
            GUI.depth = -950;
            var paper = HudSkin.Faded(HudSkin.Paper, shown);
            float centre = Screen.width / 2f;
            float wide = Mathf.Min(HudSkin.Px(1040), Screen.width - HudSkin.Px(80));
            float left = centre - wide / 2f;
            float y = Screen.height * .1f;

            // How it ended.
            HudSkin.Text(new Rect(0, y, Screen.width, HudSkin.Px(96)), GameText.Get("result.title." + info.Ending), 64f, paper);
            y += HudSkin.Px(100);
            HudSkin.Line(centre - HudSkin.Px(260), y, HudSkin.Px(520), HudSkin.Faded(HudSkin.Red, .9f * shown));
            y += HudSkin.Px(18);
            HudSkin.Text(new Rect(0, y, Screen.width, HudSkin.Px(36)), GameText.Get("result.line." + info.Ending), 22f,
                HudSkin.Faded(HudSkin.Paper, .8f * shown));
            y += HudSkin.Px(40);
            HudSkin.Text(new Rect(0, y, Screen.width, HudSkin.Px(30)), GameText.Get("result.time", Clock(info.Seconds)), 18f,
                HudSkin.Faded(HudSkin.Paper, .55f * shown));
            y += HudSkin.Px(64);

            // One line per explorer: who, what became of them, the rating; then hers under a thin red rule.
            int lines = info.Rows.Length + (info.HasGhost ? 1 : 0);
            float rule = info.HasGhost ? HudSkin.Px(16) : 0f;
            float row = Mathf.Min(HudSkin.Px(84), (Screen.height * .86f - y - HudSkin.Px(90) - rule) / Mathf.Max(1, lines));
            HudSkin.Text(new Rect(left + wide - HudSkin.Px(160), y - HudSkin.Px(34), HudSkin.Px(160), HudSkin.Px(28)),
                GameText.Get("result.rating"), 17f, HudSkin.Faded(HudSkin.Paper, .5f * shown));
            foreach (var entry in info.Rows)
            {
                bool gone = entry.Fate == Fate.Taken || entry.Fate == Fate.Left;
                Row(new Rect(left, y, wide, row - HudSkin.Px(8)), entry.Client == session.LocalId, UiText.Explorer(entry.Seat), entry.Name,
                    GameText.Get("result.fate." + entry.Fate), gone, entry.PersonalRoute ? GameText.Get("result.personal") : null,
                    entry.Rating);
                y += row;
            }
            if (info.HasGhost)
            {
                HudSkin.Line(left, y + HudSkin.Px(2), wide, HudSkin.Faded(HudSkin.Red, .55f * shown));
                y += rule;
                Row(new Rect(left, y, wide, row - HudSkin.Px(8)), info.GhostClient == session.LocalId, GameText.Get("ghost.name"),
                    info.GhostName, GameText.Get("result.ghostTaken", info.GhostTaken, info.GhostCounted), false, null, info.GhostRating, true);
                y += row;
            }

            if (shown < 1f) return;
            if (!RoomWays)
            {
                var button = new Rect(centre - HudSkin.Px(150), Screen.height * .88f, HudSkin.Px(300), HudSkin.Px(52));
                if (HudSkin.Word(button, GameText.Get("result.menu"), 26f)) Leave();
                return;
            }
            DrawWaysOn(centre);
        }

        // One player's line: who they played and their name, what became of them (or, for her, how many she took),
        // anything extra, the rating. This screen's own line on red.
        private void Row(Rect line, bool own, string who, string name, string what, bool pale, string extra, Rating rating, bool hers = false)
        {
            var paper = HudSkin.Faded(HudSkin.Paper, shown);
            float wide = line.width, pad = HudSkin.Px(26);
            HudSkin.Bar(line, own ? HudSkin.Faded(HudSkin.Red, .2f * shown) : HudSkin.Faded(Color.black, .35f * shown));
            // Her name in blood red (the user, 2026-12-05: “郁子的名字改成红色吧”).
            HudSkin.Text(new Rect(line.x + pad, line.y, wide * .3f, line.height), who, 30f,
                hers ? HudSkin.Faded(HudSkin.Red, shown) : paper, TextAnchor.MiddleLeft);
            if (!string.IsNullOrEmpty(name))
                HudSkin.Text(new Rect(line.x + pad + wide * .2f, line.y, wide * .24f, line.height), name, 19f,
                    HudSkin.Faded(HudSkin.Paper, .6f * shown), TextAnchor.MiddleLeft);
            HudSkin.Text(new Rect(line.x + wide * .46f, line.y, wide * .2f, line.height), what, 24f,
                HudSkin.Faded(pale ? HudSkin.Pale : HudSkin.Paper, shown), TextAnchor.MiddleLeft);
            if (extra != null)
                HudSkin.Text(new Rect(line.x + wide * .62f, line.y, wide * .22f, line.height), extra, 18f,
                    HudSkin.Faded(HudSkin.Paper, .75f * shown), TextAnchor.MiddleLeft);
            HudSkin.Text(new Rect(line.xMax - HudSkin.Px(160), line.y, HudSkin.Px(160), line.height), rating.ToString(), 46f,
                HudSkin.Faded(rating == Rating.S ? HudSkin.Red : HudSkin.Paper, shown));
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // EndingShots: her row on the page of the solo test, which has no her.
        internal void TestGhostRow(string name, int taken, int counted, Rating rating)
        {
            info.HasGhost = true;
            info.GhostName = name;
            info.GhostTaken = taken;
            info.GhostCounted = counted;
            info.GhostRating = rating;
        }
#endif

        // 返回房间 and 离开房间, side by side; once asked, the first is the count of those who have.
        private void DrawWaysOn(float centre)
        {
            float top = Screen.height * .86f, wide = HudSkin.Px(300), high = HudSkin.Px(52), gap = HudSkin.Px(40);
            var back = new Rect(centre - gap / 2f - wide, top, wide, high);
            var leave = new Rect(centre + gap / 2f, top, wide, high);
            if (!asked)
            {
                if (HudSkin.Word(back, GameText.Get("result.again"), 26f))
                {
                    UiSound.Play(UiSound.Cue.Slot);
                    asked = true;
                    session.BackToRoom();   // the room may be open again already (LocalSession.Again.cs)
                }
            }
            else
            {
                var room = session.Room;
                int all = 0, done = 0;
                if (room != null)
                    foreach (var member in room.Members)
                    {
                        if (member.Away) continue;
                        all++;
                        if (member.Back) done++;
                    }
                HudSkin.Text(back, GameText.Get("result.waiting", done, Mathf.Max(all, 1)), 22f, HudSkin.Faded(HudSkin.Paper, .75f));
            }
            if (HudSkin.Word(leave, GameText.Get("result.leave"), 26f)) Leave();
            var note = new Rect(0, top + high + HudSkin.Px(10), Screen.width, HudSkin.Px(28));
            HudSkin.Text(note, GameText.Get("result.againNote", Mathf.CeilToInt(session.AgainLeft)), 17f,
                HudSkin.Faded(HudSkin.Paper, .5f));
        }

        private void Leave()
        {
            UiSound.Play(UiSound.Cue.Slot);
            session.LeaveRoom();
            Destroy(gameObject);
        }

        private void OnDestroy()
        {
            if (Current == this) Current = null;
        }
    }
}
