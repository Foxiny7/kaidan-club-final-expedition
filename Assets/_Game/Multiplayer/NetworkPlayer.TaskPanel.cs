using System.Collections.Generic;
using HakoOnna.Localization;
using HakoOnna.Rules;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Rework 7.11 / 7.14, the task panel (the user, 2026-12-03: “改成任务框”; then “都做的太简单了，能不能做高级复杂一点？”;
    // then: every step of each route the team has opened, a later step that takes a thing an earlier one brings shown
    // only once that one is done, a colour of its own for each route, no backing). At the left edge, centred on the
    // middle of the height and never into the minimap's corner (the user, 2026-12-03, in the item session).
    // - Four places in the routes' order. A route not opened yet is a “？？？” card; opened, the card opens in place: the
    //   route's icon, name and a bar of one segment per step, then its steps. Done ones are ticked and struck; the
    //   current one is lit, with the things it takes under it (ticked when in this bag) and how far the way to it walks
    //   (the minimap's own number) or that a locked door stands in it; the later ones are dimmer; the hidden end of the
    //   route is one “？？？” line. A void route greys, its name struck, stamped 已作废.
    // - This explorer's own route under them (7.14), seen only by them.
    // - Motion: a card opening slides in, its name bleeding in like ink; a finished step's tick is stamped, its line
    //   struck and its segment wiped full; the step after it pops; the menus' own sounds (UiSound). Too tall for the
    //   screen, the done steps fold into one line, then the later ones, then each card keeps its current step alone,
    //   and last the whole panel is set smaller (down to PanelLeast). A step's words too long for one line take two.
    // - What the diaries have told sits in the escape card under its safe step, and her health in the kill card
    //   (IntelLines, 2026-12-04). How to use the thing in hand
    //   is on the right (NetworkPlayer.Items.cs, Side).
    public sealed partial class NetworkPlayer
    {
        // The four routes' steps as the task text names them (the keys RouteStep uses), in order.
        private static readonly string[][] TaskStepKeys =
        {
            new[] { "hud.taskGateSafe", "hud.taskGateKey", "hud.taskGateUnlock", "hud.taskGateLeave" },
            new[] { "hud.taskSealFirst", "hud.taskSealSecond" },
            new[]
            {
                // The well clue's step is gone (2026-12-05).
                "hud.taskBurnParts", "hud.taskBurnSalvage", "hud.taskBurnRemains", "hud.taskBurnWood",
                "hud.taskBurnGasoline", "hud.taskBurnLight", "hud.taskBurnWait",
            },
            new[] { "hud.taskKill" },
        };
        private static readonly string[] TaskRouteKeys = { "hud.routeEscape", "hud.routeSeal", "hud.routeBurn", "hud.routeKill" };
        // The step whose end brings the thing the next one takes (the gate key; the remains): the rest of the route
        // shows only once it is done (the user, 2026-12-03). -1: the whole route shows from the start.
        private static readonly int[] TaskRevealAfter = { 1, -1, 1, -1 };

        // Each route's own colour (the user, 2026-12-03: “每一条线路的颜色也做不一样”), on the panel and on the maps'
        // ways: 逃出 moonlight blue, 封印 the talismans' gold, 火化 ember orange, 讨伐 blood red (7.11 【建议】). Given
        // as sRGB, as HudSkin's are; the minimap's shader takes them as they are.
        internal static Color RouteColour(Ending route) => route switch
        {
            Ending.Escape => new Color(.56f, .76f, .98f),
            Ending.Seal => new Color(.95f, .8f, .36f),
            Ending.Burn => new Color(1f, .53f, .22f),
            Ending.Kill => new Color(.93f, .3f, .27f),
            _ => HudSkin.Paper,
        };

        // Lengths on a 1080-high screen: the panel's rows, and where things stand across a card from its left edge.
        // A step's second line (PanelLines) comes PanelPitch under its first (the current step's PanelPitchCurrent).
        private const float PanelWidth = 470f, PanelTitle = 32f, PanelSearch = 28f, PanelHeader = 28f, PanelBar = 10f,
            PanelStep = 22f, PanelCurrent = 26f, PanelDetail = 36f, PanelSlot = 30f, PanelFoot = 6f, PanelGap = 10f,
            PanelUnknown = 26f, PanelPersonal = 80f, PanelPitch = 18f, PanelPitchCurrent = 20f, PanelIntel = 22f;
        private const float PanelIconX = 23f, PanelNameX = 44f, PanelMarkX = 51f, PanelTextX = 64f;
        private const float StepSize = 14.5f, CurrentSize = 16.5f;
        // Smaller than this the whole panel is not set (the last way to make it fit, after the folds).
        private const float PanelLeast = .72f;

        // What one route's card shows, and when each of its changes came (for the motion).
        private sealed class TaskCard
        {
            public bool seen, open, gone, way;
            public int done, known;                 // done: a bit per step; known: how many steps show
            public float shown;                     // the card's height as drawn, easing toward its own
            public float openedAt = -99f, goneAt = -99f, revealedAt = -99f, wayAt = -99f;
            public int revealedFrom = 99;           // the first step the last reveal brought
            public readonly float[] doneAt = { -99f, -99f, -99f, -99f, -99f, -99f, -99f, -99f };
        }

        private enum StepLook : byte { Done, Current, Later, Hidden, DoneFolded, LaterFolded }

        private struct StepRow
        {
            public StepLook look;
            public int step, count;
        }

        private readonly TaskCard[] taskCards = { new TaskCard(), new TaskCard(), new TaskCard(), new TaskCard() };
        private readonly List<StepRow> stepRows = new List<StepRow>(10);
        private readonly List<ItemKind> stepNeeds = new List<ItemKind>(4);
        private int taskFrame = -1, panelFold;
        private bool personalSeen, personalWas;
        private float personalAt = -99f, taskPanelBottom = -1f, panelFit = 1f;
        // Where long steps' words break (PanelLines), by size, width and words.
        private static readonly Dictionary<string, string[]> panelLines = new Dictionary<string, string[]>();
        private static readonly List<int> lineCuts = new List<int>(64);

        // The panel's own marks, drawn here like the minimap's icons (the gate, the flame and the padlock are those).
        private enum PanelMark { Ofuda, Nata, Tick, Diamond, Hollow, Pin, Bookmark, Dashed, Glow }
        private static readonly Texture2D[] panelMarks = new Texture2D[9];

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal float ShotTaskPanelBottom => taskPanelBottom;
        internal int ShotTaskFold => panelFold;
        internal float ShotTaskFit => panelFit;
        internal void ShotPersonalDone(bool done) => personalDone = done;

        // What each card shows, for the shots' log.
        internal string ShotTaskCards()
        {
            var words = new System.Text.StringBuilder();
            for (int i = 0; i < taskCards.Length; i++)
            {
                var card = taskCards[i];
                if (i > 0) words.Append(" | ");
                words.Append((Ending)(i + 1)).Append(": ");
                if (!card.open)
                {
                    words.Append("not open");
                    continue;
                }
                if (card.gone)
                {
                    words.Append("void");
                    continue;
                }
                float metres = TaskWay((Ending)(i + 1), out bool blocked);
                words.Append(card.known).Append(" of ").Append(TaskStepKeys[i].Length).Append(" steps shown, current ")
                    .Append(CurrentStep(i)).Append(blocked ? ", way stops at a locked door" : metres >= 0f ? ", way " + metres + " m" : ", no way");
            }
            return words.ToString();
        }

        internal bool ShotTaskCard(Ending route, out bool open, out bool gone, out int known, out int current)
        {
            int i = (int)route - 1;
            open = gone = false;
            known = current = -1;
            if (i < 0 || i >= taskCards.Length) return false;
            var card = taskCards[i];
            open = card.open;
            gone = card.gone;
            known = card.known;
            current = CurrentStep(i);
            return card.seen;
        }
#endif

        // What the diaries have told (rework 7.16: the digits ruled out, the place of the largest one), under the escape
        // route's safe step while it is the current one (the user, 2026-12-03: “把这个情报放在对应路线的任务栏里面”).
        // The kill route's card carries her health the same way, under its one step (the user, 2026-12-04:
        // “在讨伐路线增加郁子的当前血量”): what the weapons have left her of what she began with, as the hunt's
        // snapshot last told this screen (HuntView.Health; the server writes it, every explorer may know it).
        // Into escapeIntel; how many lines.
        private int IntelLines(int i, int step)
        {
            escapeIntel.Clear();
            if (i == 3 && step == 0 && session.Hunt)
            {
                escapeIntel.Add(GameText.Get("hud.herHealth", Mathf.CeilToInt(Mathf.Max(0f, session.Hunt.Health)),
                    Mathf.CeilToInt(session.Hunt.HealthMax)));
                return 1;
            }
            if (i != 0 || step != 0) return 0;
            var digits = session.RuledOutDigits;
            if (digits.Length > 0) escapeIntel.Add(GameText.Get("hud.ruledOut", string.Join("  ", digits)));
            if (session.LargestPlace > 0) escapeIntel.Add(GameText.Get("hud.largestPlace", session.LargestPlace));
            return escapeIntel.Count;
        }

        private readonly List<string> escapeIntel = new List<string>(2);

        // The intel lines: a small open diamond and the words, in the route's ink.
        private void DrawStepIntel(float x, float y, float width, Color colour, float alpha)
        {
            float line = HudSkin.Px(PanelIntel);
            for (int k = 0; k < escapeIntel.Count; k++)
            {
                float top = y + line * k;
                PanelMarkAt(new Vector2(x + HudSkin.Px(PanelTextX + 5f), top + line / 2f), HudSkin.Px(8f), PanelTexture(PanelMark.Hollow), HudSkin.Faded(colour, .8f * alpha));
                HudSkin.TextFit(new Rect(x + HudSkin.Px(PanelTextX + 16f), top, width - HudSkin.Px(PanelTextX + 16f), line), escapeIntel[k], 15f,
                    HudSkin.Faded(RouteInk(colour), alpha), TextAnchor.MiddleLeft);
            }
        }

        private bool AnyRouteOpen
        {
            get
            {
                foreach (var card in taskCards)
                    if (card.open) return true;
                return false;
            }
        }

        // ---------------------------------------------------------------- what the house says

        // Each route's steps done, a bit each, as the house shows them (the same reading as RouteStep's).
        private int TaskDone(Ending route)
        {
            int done = 0;
            switch (route)
            {
                case Ending.Escape:
                    bool unlocked = session.Gate && session.Gate.Unlocked;
                    bool taken = unlocked || (session.Safe && session.Safe.KeyTaken);
                    if (taken || (session.Safe && session.Safe.Open)) done |= 1;
                    if (taken) done |= 2;
                    if (unlocked) done |= 4;
                    break;
                case Ending.Seal:
                    if (session.SealedBox >= 0) done |= 1;
                    break;
                case Ending.Burn:
                    bool raised = session.RemainsRaised;
                    if (raised || (session.Well && session.Well.AllInstalled)) done |= 1;
                    if (raised) done |= 2;
                    var stage = session.FireStage;
                    if (stage >= FireStage.Remains) done |= 4;
                    if (stage >= FireStage.Wood) done |= 8;
                    if (stage >= FireStage.Gasoline) done |= 16;
                    if (stage >= FireStage.Burning) done |= 32;
                    break;
            }
            return done;
        }

        // The first step of the shown ones not done yet (-1: none).
        private int CurrentStep(int i)
        {
            var card = taskCards[i];
            for (int s = 0; s < card.known; s++)
                if ((card.done & (1 << s)) == 0) return s;
            return -1;
        }

        // The way the maps draw for the route (to its current step's place): how far it walks in whole metres, or -1.
        // `blocked`: it stops at a locked door instead.
        private float TaskWay(Ending route, out bool blocked)
        {
            blocked = false;
            if (!ShowsMinimap || !MapSettings.Route) return -1f;
            for (int r = 0; r < routeCount; r++)
                if (routeKinds[r] == route)
                {
                    blocked = routeBlocked[r];
                    return blocked ? -1f : Mathf.Round(HouseNav.Length(routes[r]));
                }
            return -1f;
        }

        // The things a step takes, for its row of pictures (into stepNeeds).
        private void StepNeeds(int i, int step)
        {
            stepNeeds.Clear();
            switch ((Ending)(i + 1))
            {
                case Ending.Escape:
                    if (step == 2) stepNeeds.Add(ItemKind.GateKey);
                    break;
                case Ending.Seal:
                    stepNeeds.Add(ItemKind.Ofuda);
                    break;
                case Ending.Burn:
                    switch (step)
                    {
                        case 0:
                            // Only the parts the well still lacks.
                            var well = session.Well;
                            if (!well) break;
                            if (!well.IsInstalled(HakoOnna.Art.WellPart.Pulley)) stepNeeds.Add(ItemKind.Pulley);
                            if (!well.IsInstalled(HakoOnna.Art.WellPart.Rope)) stepNeeds.Add(ItemKind.Rope);
                            if (!well.IsInstalled(HakoOnna.Art.WellPart.Bucket)) stepNeeds.Add(ItemKind.Bucket);
                            break;
                        case 2: stepNeeds.Add(ItemKind.Remains); break;
                        case 3: stepNeeds.Add(ItemKind.Firewood); break;
                        case 4: stepNeeds.Add(ItemKind.Gasoline); break;
                        case 5: stepNeeds.Add(ItemKind.Matches); break;
                    }
                    break;
                case Ending.Kill:
                    stepNeeds.Add(ItemKind.Nata);
                    stepNeeds.Add(ItemKind.Kama);
                    stepNeeds.Add(ItemKind.Bokken);
                    stepNeeds.Add(ItemKind.Shotgun);
                    break;
            }
        }

        // How many of a kind the whole bag holds (Carried reads the first place only; each talisman takes its own).
        private int BagCount(ItemKind kind)
        {
            int count = 0;
            for (int s = 0; s < slots.Count; s++)
                if (slots[s] == (int)kind) count += s < counts.Count ? Mathf.Max(1, counts[s]) : 1;
            return count;
        }

        // Small figures written in a route's colour, taken a little towards the paper so they read as that colour.
        private static Color RouteInk(Color colour) => Color.Lerp(colour, HudSkin.Paper, .24f);

        // The current step has a line under it: what it takes, or the way to it.
        private bool HasDetail(int i, int step)
        {
            StepNeeds(i, step);
            return stepNeeds.Count > 0 || TaskWay((Ending)(i + 1), out bool blocked) >= 0f || blocked;
        }

        private string StepText(int i, int step)
        {
            string key = TaskStepKeys[i][step];
            if (key == "hud.taskSealSecond")
                return GameText.Get(key, Mathf.CeilToInt(session.SealedBox >= 0 ? session.SealLeft : config.sealSeconds));
            return GameText.Get(key);
        }

        // Once a frame: what changed since the last, for the motion and the sounds. What is already so the first time the
        // panel is drawn comes without either.
        private void UpdateTaskCards()
        {
            if (taskFrame == Time.frameCount) return;
            taskFrame = Time.frameCount;
            float now = Time.unscaledTime;
            bool opened = false, voided = false, stamped = false;
            for (int i = 0; i < taskCards.Length; i++)
            {
                var route = (Ending)(i + 1);
                var card = taskCards[i];
                bool open = session.RouteOpen(route);
                bool gone = open && (session.RouteIsVoid(route) || (route == Ending.Seal && session.FireStage == FireStage.Burning));
                int done = TaskDone(route), steps = TaskStepKeys[i].Length, after = TaskRevealAfter[i];
                int known = after < 0 || (done & (1 << after)) != 0 ? steps : after + 1;
                bool way = TaskWay(route, out bool blocked) >= 0f || blocked;
                if (card.seen)
                {
                    if (open && !card.open)
                    {
                        card.openedAt = now;
                        opened = true;
                    }
                    if (gone && !card.gone)
                    {
                        card.goneAt = now;
                        voided = true;
                    }
                    for (int s = 0; s < steps; s++)
                        if ((done & ~card.done & (1 << s)) != 0)
                        {
                            card.doneAt[s] = now;
                            stamped |= open && !gone;
                        }
                    if (known > card.known)
                    {
                        card.revealedAt = now;
                        card.revealedFrom = card.known;
                    }
                    if (way && !card.way) card.wayAt = now;
                }
                card.seen = true;
                card.open = open;
                card.gone = gone;
                card.done = done;
                card.known = known;
                card.way = way;
            }
            if (personalSeen && personalDone && !personalWas)
            {
                personalAt = now;
                stamped = true;
            }
            personalSeen = true;
            personalWas = personalDone;
            if (opened) UiSound.Play(UiSound.Cue.Notice);
            else if (voided) UiSound.Play(UiSound.Cue.Denied);
            else if (stamped) UiSound.Play(UiSound.Cue.Confirm);
        }

        // ---------------------------------------------------------------- layout

        // The rows of an open card's steps (into stepRows). `fold` 1: the done steps in one line; 2: the later ones too;
        // 3: the current step alone (the bar and the count still show the rest).
        private void CardRows(int i, int fold)
        {
            stepRows.Clear();
            var card = taskCards[i];
            int current = CurrentStep(i), doneCount = 0, laterCount = 0;
            if (fold >= 3)
            {
                if (current >= 0) stepRows.Add(new StepRow { look = StepLook.Current, step = current });
                return;
            }
            for (int s = 0; s < card.known; s++)
            {
                if ((card.done & (1 << s)) != 0) doneCount++;
                else if (s != current) laterCount++;
            }
            bool foldDone = fold >= 1 && doneCount > 1, foldLater = fold >= 2 && laterCount > 1;
            if (foldDone) stepRows.Add(new StepRow { look = StepLook.DoneFolded, step = -1, count = doneCount });
            for (int s = 0; s < card.known; s++)
            {
                if ((card.done & (1 << s)) != 0)
                {
                    if (!foldDone) stepRows.Add(new StepRow { look = StepLook.Done, step = s });
                }
                else if (s == current) stepRows.Add(new StepRow { look = StepLook.Current, step = s });
                else if (!foldLater) stepRows.Add(new StepRow { look = StepLook.Later, step = s });
            }
            if (foldLater) stepRows.Add(new StepRow { look = StepLook.LaterFolded, step = -1, count = laterCount });
            if (card.known < TaskStepKeys[i].Length) stepRows.Add(new StepRow { look = StepLook.Hidden, step = card.known });
        }

        private float CardHeight(int i, int fold)
        {
            var card = taskCards[i];
            if (!card.open) return HudSkin.Px(PanelUnknown);
            if (card.gone) return HudSkin.Px(PanelHeader) + HudSkin.Px(PanelFoot);
            float height = HudSkin.Px(PanelHeader) + HudSkin.Px(PanelBar) + HudSkin.Px(PanelFoot);
            CardRows(i, fold);
            foreach (var row in stepRows)
            {
                height += RowHeight(i, row);
                if (row.look == StepLook.Current && HasDetail(i, row.step)) height += HudSkin.Px(PanelDetail);
                if (row.look == StepLook.Current) height += HudSkin.Px(PanelIntel) * IntelLines(i, row.step);
            }
            return height;
        }

        // A step's row: one line, or two where its words run long (RowLines).
        private float RowHeight(int i, StepRow row)
        {
            bool current = row.look == StepLook.Current;
            float height = HudSkin.Px(current ? PanelCurrent : PanelStep);
            if (row.step >= 0 && row.look <= StepLook.Later && RowLines(i, row).Length > 1)
                height += HudSkin.Px(current ? PanelPitchCurrent : PanelPitch);
            return height;
        }

        private string[] RowLines(int i, StepRow row) =>
            PanelLines(StepText(i, row.step), row.look == StepLook.Current ? CurrentSize : StepSize, HudSkin.Px(PanelWidth) - HudSkin.Px(PanelTextX));

        // Words in one line, or in two where one line would have to be set more than a tenth smaller to fit (the English
        // run long): broken at the last space or mark that lets the first line fit, or at a clause's end a little
        // before it; never before a closing mark. The second line is set smaller if it still does not fit.
        private static string[] PanelLines(string words, float size, float width)
        {
            string key = size.ToString("0.0") + "|" + width.ToString("0") + "|" + words;
            if (panelLines.TryGetValue(key, out var lines)) return lines;
            if (panelLines.Count > 96) panelLines.Clear();
            lines = new[] { words };
            if (!string.IsNullOrEmpty(words) && HudSkin.Size(words, size).x * .9f > width)
            {
                lineCuts.Clear();
                for (int k = 1; k < words.Length; k++)
                {
                    char before = words[k - 1], after = words[k];
                    if (after == ' ' || ClosingMark(after) || before == '（' || before == '(' || before == '「' || before == '“') continue;
                    if (before == ' ' || ClauseMark(before) || (before >= '⺀' && after >= '⺀')) lineCuts.Add(k);
                }
                // The last cut whose first line fits (the first lines only grow).
                int low = 0, high = lineCuts.Count - 1, best = -1;
                while (low <= high)
                {
                    int middle = (low + high) / 2;
                    if (HudSkin.Size(words.Substring(0, lineCuts[middle]).TrimEnd(), size).x <= width)
                    {
                        best = middle;
                        low = middle + 1;
                    }
                    else high = middle - 1;
                }
                if (best >= 0)
                {
                    int cut = lineCuts[best];
                    for (int b = best; b >= 0 && lineCuts[b] >= cut * .55f; b--)
                    {
                        int end = lineCuts[b] - 1;
                        if (words[end] == ' ' && end > 0) end--;
                        if (!ClauseMark(words[end])) continue;
                        cut = lineCuts[b];
                        break;
                    }
                    lines = new[] { words.Substring(0, cut).TrimEnd(), words.Substring(cut).TrimStart() };
                }
            }
            panelLines[key] = lines;
            return lines;
        }

        private static bool ClauseMark(char c) => c == '，' || c == '；' || c == '、' || c == '：' || c == '。' || c == ',' || c == ';' || c == ':';

        private static bool ClosingMark(char c) => ClauseMark(c) || c == '）' || c == ')' || c == '」' || c == '』' || c == '”' || c == '！' || c == '？' || c == '.';

        private float PanelHeight(int fold)
        {
            float height = HudSkin.Px(PanelTitle) + (AnyRouteOpen ? 0f : HudSkin.Px(PanelSearch)) + HudSkin.Px(PanelPersonal);
            for (int i = 0; i < taskCards.Length; i++) height += CardHeight(i, fold) + HudSkin.Px(PanelGap);
            return height;
        }

        // ---------------------------------------------------------------- drawing

        // From DrawItemHud, in place of DrawTasks.
        private void DrawTaskPanel()
        {
            if (session.TestBox >= 0 || Event.current.type != EventType.Repaint) return;
            UpdateTaskCards();
            // Under the minimap's corner and its plate; room left for the column's lines under the panel. Too tall, the
            // panel folds (CardRows), and at the last fold is set smaller, down to PanelLeast.
            float corner = MinimapSpace.yMax + HudSkin.Px(40f);
            // Room is kept at the foot for the stamina gauge (bottom left).
            float room = Screen.height - HudSkin.Px(110f) - corner;
            panelFold = 0;
            while (panelFold < 3 && PanelHeight(panelFold) > room) panelFold++;
            float fit = Mathf.Clamp(room / PanelHeight(panelFold), PanelLeast, 1f);
            // Eased like the cards' heights, so a fold or a card opening does not jump it.
            panelFit = Mathf.Abs(panelFit - fit) < .002f ? fit : Mathf.Lerp(panelFit, fit, 1f - Mathf.Exp(-Mathf.Min(Time.unscaledDeltaTime, .1f) * 12f));

            // Each card eases to its own height (a route opening, a step revealed, a fold).
            float ease = 1f - Mathf.Exp(-Mathf.Min(Time.unscaledDeltaTime, .1f) * 12f);
            float total = HudSkin.Px(PanelTitle) + (AnyRouteOpen ? 0f : HudSkin.Px(PanelSearch)) + HudSkin.Px(PanelPersonal);
            for (int i = 0; i < taskCards.Length; i++)
            {
                var card = taskCards[i];
                float own = CardHeight(i, panelFold);
                card.shown = card.shown <= 0f ? own : Mathf.Lerp(card.shown, own, ease);
                if (Mathf.Abs(card.shown - own) < .5f) card.shown = own;
                total += card.shown + HudSkin.Px(PanelGap);
            }

            float x = HudSkin.Px(28f), width = HudSkin.Px(PanelWidth);
            float top = Mathf.Max(corner, Screen.height / 2f - total * panelFit / 2f), y = top;
            var keep = GUI.matrix;
            if (panelFit < .999f) GUIUtility.ScaleAroundPivot(new Vector2(panelFit, panelFit), new Vector2(x, top));
            HudSkin.Text(new Rect(x, y, width, HudSkin.Px(24f)), GameText.Get("hud.tasksTitle"), 15f, HudSkin.Faded(HudSkin.Paper, .74f), TextAnchor.MiddleLeft);
            HudSkin.Line(x, y + HudSkin.Px(26f), width, HudSkin.Faded(HudSkin.Paper, .3f));
            y += HudSkin.Px(PanelTitle);
            if (!AnyRouteOpen)
            {
                // Nothing opened yet (7.11).
                float line = HudSkin.Px(PanelSearch);
                PanelMarkAt(new Vector2(x + HudSkin.Px(PanelIconX), y + line / 2f), HudSkin.Px(11f), PanelTexture(PanelMark.Hollow), HudSkin.Faded(HudSkin.Paper, .7f));
                HudSkin.Text(new Rect(x + HudSkin.Px(PanelNameX), y, width - HudSkin.Px(PanelNameX), line), GameText.Get("hud.taskSearch"), 16f,
                    HudSkin.Faded(HudSkin.Paper, .9f), TextAnchor.MiddleLeft);
                y += line;
            }
            for (int i = 0; i < taskCards.Length; i++)
            {
                DrawTaskCard(i, x, y, width);
                y += taskCards[i].shown + HudSkin.Px(PanelGap);
            }
            DrawPersonalSlip(x, y, width);
            GUI.matrix = keep;
            taskPanelBottom = top + total * panelFit;
        }

        private void DrawTaskCard(int i, float x, float y, float width)
        {
            var card = taskCards[i];
            if (!card.open)
            {
                DrawUnknownCard(x, y, width, 1f);
                return;
            }
            float now = Time.unscaledTime, since = now - card.openedAt;
            // Opening: the “？？？” goes as the card slides in from the left.
            if (since < .3f) DrawUnknownCard(x, y, width, 1f - since / .3f);
            float alpha = Mathf.Clamp01(since / .35f);
            x -= HudSkin.Px(40f) * (1f - PanelEase(Mathf.Clamp01(since / .45f)));
            var route = (Ending)(i + 1);
            var colour = card.gone ? HudSkin.Faded(HudSkin.Paper, .4f) : RouteColour(route);
            float header = HudSkin.Px(PanelHeader), bottom = y + card.shown;

            // The spine down the card's left edge, the icon, the name.
            HudSkin.Bar(new Rect(x, y + HudSkin.Px(5f), HudSkin.Px(3f), Mathf.Max(0f, card.shown - HudSkin.Px(9f))), HudSkin.Faded(colour, .8f * alpha));
            PanelMarkAt(new Vector2(x + HudSkin.Px(PanelIconX), y + header / 2f), HudSkin.Px(22f), RouteMark(route), HudSkin.Faded(colour, alpha));
            string name = GameText.Get(TaskRouteKeys[i]);
            var nameRect = new Rect(x + HudSkin.Px(PanelNameX), y, width - HudSkin.Px(PanelNameX + 80f), header);
            // The name bleeds in like ink: a spread of faint copies drawing in onto it.
            float bleed = 1f - Mathf.Clamp01(since / .7f);
            if (bleed > 0f)
            {
                float spread = HudSkin.Px(4f) * bleed;
                for (int k = 0; k < 4; k++)
                {
                    float dx = k == 0 ? -spread : k == 1 ? spread : 0f, dy = k == 2 ? -spread : k == 3 ? spread : 0f;
                    HudSkin.TextFit(new Rect(nameRect.x + dx, nameRect.y + dy, nameRect.width, nameRect.height), name, 18f,
                        HudSkin.Faded(colour, .22f * bleed * alpha), TextAnchor.MiddleLeft);
                }
            }
            HudSkin.TextFit(nameRect, name, 18f, HudSkin.Faded(HudSkin.Paper, (card.gone ? .45f : 1f) * alpha), TextAnchor.MiddleLeft);
            if (card.gone)
            {
                DrawVoidMarks(card, nameRect, name, alpha);
                return;
            }

            // How far along: done of all (of what shows so far, the rest a “?”).
            int steps = TaskStepKeys[i].Length, doneCount = 0;
            for (int s = 0; s < steps; s++)
                if ((card.done & (1 << s)) != 0) doneCount++;
            string count = doneCount + " / " + (card.known < steps ? "?" : steps.ToString());
            HudSkin.Text(new Rect(x + width - HudSkin.Px(80f), y, HudSkin.Px(80f), header), count, 13f, HudSkin.Faded(RouteInk(colour), .9f * alpha),
                TextAnchor.MiddleRight, HudSkin.Face.Mono);
            DrawStepBar(i, card, new Rect(x + HudSkin.Px(PanelNameX), y + header + HudSkin.Px(1f), width - HudSkin.Px(PanelNameX), HudSkin.Px(4f)), colour, alpha);

            CardRows(i, panelFold);
            float rowY = y + header + HudSkin.Px(PanelBar);
            foreach (var row in stepRows)
            {
                float height = HudSkin.Px(row.look == StepLook.Current ? PanelCurrent : PanelStep), lines = RowHeight(i, row);
                bool detail = row.look == StepLook.Current && HasDetail(i, row.step);
                int intel = row.look == StepLook.Current ? IntelLines(i, row.step) : 0;
                float whole = lines + (detail ? HudSkin.Px(PanelDetail) : 0f) + HudSkin.Px(PanelIntel) * intel;
                // What lies below the card's height so far (it is still opening) is not out yet; a step just revealed
                // comes down into its place.
                float out01 = Mathf.Clamp01((bottom - rowY) / whole);
                float reveal = row.step >= card.revealedFrom ? PanelEase(Mathf.Clamp01((now - card.revealedAt) / .45f)) : 1f;
                float a = alpha * out01 * reveal, drop = -HudSkin.Px(8f) * (1f - reveal);
                if (a > .004f)
                {
                    DrawStepRow(i, card, row, x, rowY + drop, height, width, colour, a);
                    if (detail) DrawStepDetail(i, card, row.step, x, rowY + lines + drop, colour, a);
                    if (intel > 0) DrawStepIntel(x, rowY + lines + (detail ? HudSkin.Px(PanelDetail) : 0f) + drop, width, colour, a);
                }
                rowY += whole;
            }
        }

        // One segment a step: done ones full (wiped full as they are done), the current one breathing in the route's
        // colour, the later ones faint; the hidden end of the route one dim stretch.
        private void DrawStepBar(int i, TaskCard card, Rect bar, Color colour, float alpha)
        {
            int steps = TaskStepKeys[i].Length, known = card.known, current = CurrentStep(i);
            int parts = known + (known < steps ? 1 : 0);
            float gap = HudSkin.Px(3f), each = (bar.width - gap * (parts - 1)) / parts;
            float now = Time.unscaledTime, breath = .5f + .5f * Mathf.Sin(now * 2.6f);
            for (int k = 0; k < parts; k++)
            {
                var part = new Rect(bar.x + k * (each + gap), bar.y, each, bar.height);
                if (k >= known)
                {
                    HudSkin.Bar(part, HudSkin.Faded(HudSkin.Paper, .07f * alpha));
                    continue;
                }
                HudSkin.Bar(part, HudSkin.Faded(HudSkin.Paper, .13f * alpha));
                if ((card.done & (1 << k)) != 0)
                {
                    float wipe = PanelEase(Mathf.Clamp01((now - card.doneAt[k]) / .5f));
                    HudSkin.Bar(new Rect(part.x, part.y, part.width * wipe, part.height), HudSkin.Faded(colour, alpha));
                }
                else if (k == current) HudSkin.Bar(part, HudSkin.Faded(colour, (.3f + .35f * breath) * alpha));
            }
        }

        private void DrawStepRow(int i, TaskCard card, StepRow row, float x, float y, float height, float width, Color colour, float alpha)
        {
            float now = Time.unscaledTime;
            var mark = new Vector2(x + HudSkin.Px(PanelMarkX), y + height / 2f);
            var text = new Rect(x + HudSkin.Px(PanelTextX), y, width - HudSkin.Px(PanelTextX), height);
            switch (row.look)
            {
                case StepLook.Done:
                {
                    // The tick is stamped on, large and then down onto the paper, a ring going out from it; then the
                    // line is struck through.
                    float since = now - card.doneAt[row.step];
                    if (since < .5f)
                        PanelRing(mark, HudSkin.Px(14f) * (1f + 2.2f * Mathf.Clamp01(since / .5f)), HudSkin.Faded(colour, .55f * (1f - since / .5f) * alpha));
                    float size = HudSkin.Px(14f) * (1f + 1.3f * (1f - PanelEase(Mathf.Clamp01(since / .22f))));
                    PanelMarkAt(mark, size, PanelTexture(PanelMark.Tick), HudSkin.Faded(colour, .9f * alpha * Mathf.Clamp01(since / .08f + .2f)));
                    PanelWords(text, RowLines(i, row), StepSize, PanelPitch, HudSkin.Faded(HudSkin.Paper, .45f * alpha),
                        PanelEase(Mathf.Clamp01((since - .1f) / .35f)), HudSkin.Faded(HudSkin.Paper, .55f * alpha));
                    break;
                }
                case StepLook.Current:
                {
                    // Just come up (the step before it done a moment ago): its diamond pops in.
                    float after = row.step > 0 ? now - card.doneAt[row.step - 1] : 99f;
                    float pop = after < .6f ? PanelEase(Mathf.Clamp01((after - .15f) / .3f)) : 1f;
                    float breath = .5f + .5f * Mathf.Sin(now * 2.6f);
                    PanelMarkAt(mark, HudSkin.Px(30f), PanelTexture(PanelMark.Glow), HudSkin.Faded(colour, (.2f + .16f * breath) * alpha * pop), false);
                    float size = HudSkin.Px(13f) * (.4f + .6f * pop) * (1f + .3f * Mathf.Sin(pop * Mathf.PI));
                    PanelMarkAt(mark, size, PanelTexture(PanelMark.Diamond), HudSkin.Faded(colour, alpha));
                    PanelWords(text, RowLines(i, row), CurrentSize, PanelPitchCurrent, HudSkin.Faded(HudSkin.Paper, alpha));
                    break;
                }
                case StepLook.Later:
                    PanelMarkAt(mark, HudSkin.Px(11f), PanelTexture(PanelMark.Hollow), HudSkin.Faded(HudSkin.Paper, .42f * alpha));
                    PanelWords(text, RowLines(i, row), StepSize, PanelPitch, HudSkin.Faded(HudSkin.Paper, .6f * alpha));
                    break;
                case StepLook.Hidden:
                    PanelMarkAt(mark, HudSkin.Px(11f), PanelTexture(PanelMark.Hollow), HudSkin.Faded(HudSkin.Paper, .22f * alpha));
                    HudSkin.Text(text, GameText.Get("hud.routeUnknown"), StepSize, HudSkin.Faded(HudSkin.Paper, .34f * alpha), TextAnchor.MiddleLeft);
                    break;
                case StepLook.DoneFolded:
                    PanelMarkAt(mark, HudSkin.Px(14f), PanelTexture(PanelMark.Tick), HudSkin.Faded(colour, .75f * alpha));
                    HudSkin.Text(text, GameText.Get("hud.stepsDone", row.count), StepSize, HudSkin.Faded(HudSkin.Paper, .5f * alpha), TextAnchor.MiddleLeft);
                    break;
                default:
                    PanelMarkAt(mark, HudSkin.Px(11f), PanelTexture(PanelMark.Hollow), HudSkin.Faded(HudSkin.Paper, .42f * alpha));
                    HudSkin.Text(text, GameText.Get("hud.stepsLater", row.count), StepSize, HudSkin.Faded(HudSkin.Paper, .55f * alpha), TextAnchor.MiddleLeft);
                    break;
            }
        }

        // A step's words (PanelLines): the first line in `rect`, the second `pitch` under it; struck through as `strike`
        // goes 0 to 1.
        private static void PanelWords(Rect rect, string[] lines, float size, float pitch, Color colour, float strike = 0f, Color struck = default)
        {
            for (int k = 0; k < lines.Length; k++)
            {
                var line = new Rect(rect.x, rect.y + HudSkin.Px(pitch) * k, rect.width, rect.height);
                HudSkin.TextFit(line, lines[k], size, colour, TextAnchor.MiddleLeft);
                if (strike > 0f) PanelStrike(line, lines[k], size, strike, struck);
            }
        }

        // Under the current step: what it takes, each in a small place like the bag's (its dark ground, a line along its
        // foot), bright with a tick and the foot in the route's colour when this bag holds it (the talismans counted),
        // dim when not; then a pin and how far the way to it walks, or a padlock where a locked door stops it.
        private void DrawStepDetail(int i, TaskCard card, int step, float x, float y, Color colour, float alpha)
        {
            float at = x + HudSkin.Px(PanelTextX), middle = y + HudSkin.Px(PanelDetail) / 2f - HudSkin.Px(1f), side = HudSkin.Px(PanelSlot);
            float pad = HudSkin.Px(2f), foot = HudSkin.Px(1.5f);
            StepNeeds(i, step);
            foreach (var kind in stepNeeds)
            {
                int have = BagCount(kind);
                var slot = new Rect(at, middle - side / 2f, side, side);
                HudSkin.Bar(slot, HudSkin.Faded(HudSkin.Ink, (have > 0 ? .5f : .36f) * alpha));
                HudSkin.Bar(new Rect(slot.x, slot.yMax - foot, slot.width, foot),
                    have > 0 ? HudSkin.Faded(colour, .95f * alpha) : HudSkin.Faded(HudSkin.Paper, .2f * alpha));
                var picture = HudSkin.Icon(kind);
                var inner = new Rect(slot.x + pad, slot.y + pad, side - pad * 2f, side - pad * 2f - foot);
                if (picture) PanelPicture(inner, picture, (have > 0 ? 1f : .5f) * alpha);
                else HudSkin.TextFit(inner, UiText.Item(kind), 11f, HudSkin.Faded(HudSkin.Paper, (have > 0 ? 1f : .5f) * alpha), TextAnchor.MiddleCenter, HudSkin.Face.Sans);
                if (have > 0)
                {
                    var badge = new Vector2(slot.xMax - HudSkin.Px(1f), slot.yMax - HudSkin.Px(3f));
                    PanelMarkAt(badge, HudSkin.Px(16f), PanelTexture(PanelMark.Glow), HudSkin.Faded(HudSkin.Ink, .95f * alpha), false);
                    PanelMarkAt(badge, HudSkin.Px(11f), PanelTexture(PanelMark.Tick), HudSkin.Faded(colour, alpha));
                }
                at += side + HudSkin.Px(6f);
                if (kind == ItemKind.Ofuda && have > 0)
                {
                    string count = "×" + have;
                    float wide = HudSkin.Size(count, 14f, HudSkin.Face.Sans).x;
                    HudSkin.Text(new Rect(at, middle - HudSkin.Px(11f), wide, HudSkin.Px(22f)), count, 14f, HudSkin.Faded(RouteInk(colour), alpha), TextAnchor.MiddleLeft, HudSkin.Face.Sans);
                    at += wide + HudSkin.Px(6f);
                }
            }
            float metres = TaskWay((Ending)(i + 1), out bool blocked);
            if (metres < 0f && !blocked) return;
            if (stepNeeds.Count > 0) at += HudSkin.Px(8f);
            // The pin pops as the way comes (the same moment the minimap's place gets its halo).
            float since = Time.unscaledTime - card.wayAt;
            float pop = since < .35f ? 1f + .45f * Mathf.Sin(Mathf.PI * since / .35f) : 1f;
            var tint = blocked ? HudSkin.Pale : RouteInk(colour);
            PanelMarkAt(new Vector2(at + HudSkin.Px(8f), middle), HudSkin.Px(16f) * pop, blocked ? Icon(MapIcon.Locked) : PanelTexture(PanelMark.Pin), HudSkin.Faded(blocked ? tint : colour, alpha));
            HudSkin.Text(new Rect(at + HudSkin.Px(21f), middle - HudSkin.Px(11f), HudSkin.Px(200f), HudSkin.Px(22f)),
                blocked ? GameText.Get("map.locked") : GameText.Get("map.metres", metres), 14f, HudSkin.Faded(tint, alpha), TextAnchor.MiddleLeft, HudSkin.Face.Sans);
        }

        // A route not opened yet: a dashed ring with a question mark, “？？？”, no colour.
        private void DrawUnknownCard(float x, float y, float width, float alpha)
        {
            if (alpha <= .004f) return;
            float height = HudSkin.Px(PanelUnknown);
            HudSkin.Bar(new Rect(x, y + HudSkin.Px(5f), HudSkin.Px(3f), height - HudSkin.Px(10f)), HudSkin.Faded(HudSkin.Paper, .14f * alpha));
            var centre = new Vector2(x + HudSkin.Px(PanelIconX), y + height / 2f);
            PanelMarkAt(centre, HudSkin.Px(20f), PanelTexture(PanelMark.Dashed), HudSkin.Faded(HudSkin.Paper, .32f * alpha));
            HudSkin.Text(new Rect(centre.x - HudSkin.Px(10f), centre.y - HudSkin.Px(10f), HudSkin.Px(20f), HudSkin.Px(20f)), "?", 12f,
                HudSkin.Faded(HudSkin.Paper, .4f * alpha), TextAnchor.MiddleCenter, HudSkin.Face.Sans);
            HudSkin.Text(new Rect(x + HudSkin.Px(PanelNameX), y, width - HudSkin.Px(PanelNameX), height), GameText.Get("hud.routeUnknown"), 17f,
                HudSkin.Faded(HudSkin.Paper, .36f * alpha), TextAnchor.MiddleLeft);
        }

        // A void route: a red line through its name, and 已作废 stamped beside it at a slant.
        private static void DrawVoidMarks(TaskCard card, Rect nameRect, string name, float alpha)
        {
            float since = Time.unscaledTime - card.goneAt;
            float wide = Mathf.Min(HudSkin.Size(name, 18f).x, nameRect.width);
            float wipe = PanelEase(Mathf.Clamp01(since / .35f));
            HudSkin.Bar(new Rect(nameRect.x - HudSkin.Px(4f), nameRect.center.y, (wide + HudSkin.Px(8f)) * wipe, HudSkin.Px(2f)), HudSkin.Faded(HudSkin.Red, .95f * alpha));
            string words = GameText.Get("hud.taskVoid");
            var size = HudSkin.Size(words, 13f, HudSkin.Face.Sans);
            var box = new Rect(nameRect.x + wide + HudSkin.Px(16f), nameRect.center.y - size.y / 2f - HudSkin.Px(3f), size.x + HudSkin.Px(12f), size.y + HudSkin.Px(6f));
            float scale = 1f + .8f * (1f - PanelEase(Mathf.Clamp01(since / .25f)));
            float a = alpha * Mathf.Clamp01(since / .1f + .15f);
            var keep = GUI.matrix;
            GUIUtility.ScaleAroundPivot(new Vector2(scale, scale), box.center);
            GUIUtility.RotateAroundPivot(-7f, box.center);
            HudSkin.Frame(box, HudSkin.Faded(HudSkin.Red, .9f * a));
            HudSkin.Text(box, words, 13f, HudSkin.Faded(new Color(.95f, .32f, .27f), a), TextAnchor.MiddleCenter, HudSkin.Face.Sans);
            GUI.matrix = keep;
        }

        // This explorer's own route (7.14), under a hairline: its name, then what to do; done, ticked and struck, all in
        // the paper's white (the personal route's own colour: red would read as a failure).
        private void DrawPersonalSlip(float x, float y, float width)
        {
            int seat = Mathf.Clamp(character.Value, 0, PersonalKeys.Length - 1);
            SplitPersonal(GameText.Get(PersonalKeys[seat]), out string name, out string what);
            float since = Time.unscaledTime - personalAt;
            y += HudSkin.Px(PanelGap);
            HudSkin.Line(x, y, width, HudSkin.Faded(HudSkin.Paper, .22f));
            y += HudSkin.Px(6f);
            HudSkin.Text(new Rect(x + HudSkin.Px(PanelNameX), y, width - HudSkin.Px(PanelNameX), HudSkin.Px(18f)), GameText.Get("hud.personalTitle"), 12f,
                HudSkin.Faded(HudSkin.Paper, .5f), TextAnchor.MiddleLeft, HudSkin.Face.Sans);
            y += HudSkin.Px(18f);
            float line = HudSkin.Px(24f), below = HudSkin.Px(22f);
            HudSkin.Bar(new Rect(x, y + HudSkin.Px(3f), HudSkin.Px(3f), line + below - HudSkin.Px(6f)), HudSkin.Faded(HudSkin.Paper, personalDone ? .7f : .45f));
            var mark = new Vector2(x + HudSkin.Px(PanelIconX), y + line / 2f);
            if (personalDone)
            {
                if (since < .5f)
                    PanelRing(mark, HudSkin.Px(16f) * (1f + 2.2f * Mathf.Clamp01(since / .5f)), HudSkin.Faded(HudSkin.Paper, .55f * (1f - since / .5f)));
                float size = HudSkin.Px(16f) * (1f + 1.3f * (1f - PanelEase(Mathf.Clamp01(since / .22f))));
                PanelMarkAt(mark, size, PanelTexture(PanelMark.Tick), HudSkin.Faded(HudSkin.Paper, Mathf.Clamp01(since / .08f + .2f)));
            }
            else PanelMarkAt(mark, HudSkin.Px(18f), PanelTexture(PanelMark.Bookmark), HudSkin.Faded(HudSkin.Paper, .8f));
            string title = name ?? what;
            if (personalDone) title = GameText.Get("hud.personalFinished", title);
            HudSkin.TextFit(new Rect(x + HudSkin.Px(PanelNameX), y, width - HudSkin.Px(PanelNameX), line), title, 16f,
                HudSkin.Faded(HudSkin.Paper, .95f), TextAnchor.MiddleLeft);
            if (name == null) return;
            var words = new Rect(x + HudSkin.Px(PanelNameX), y + line, width - HudSkin.Px(PanelNameX), below);
            HudSkin.TextFit(words, what, StepSize, HudSkin.Faded(HudSkin.Paper, personalDone ? .45f : .68f), TextAnchor.MiddleLeft);
            if (personalDone) PanelStrike(words, what, StepSize, PanelEase(Mathf.Clamp01((since - .1f) / .35f)), HudSkin.Faded(HudSkin.Paper, .5f));
        }

        // The personal route's line is written “name：what to do” (“name: what to do” in English; the second part then
        // starts with a capital, as a line of its own).
        private static void SplitPersonal(string line, out string name, out string what)
        {
            int cut = line.IndexOf('：'), skip = 1;
            if (cut < 0)
            {
                cut = line.IndexOf(": ", System.StringComparison.Ordinal);
                skip = 2;
            }
            if (cut <= 0)
            {
                name = null;
                what = line;
                return;
            }
            name = line.Substring(0, cut).Trim();
            what = line.Substring(cut + skip).Trim();
            if (what.Length > 0 && what[0] >= 'a' && what[0] <= 'z') what = char.ToUpperInvariant(what[0]) + what.Substring(1);
        }

        private static float PanelEase(float k) => 1f - (1f - k) * (1f - k) * (1f - k);

        // A line through words drawn by TextFit at `size`, wiped across from the left as `wipe` goes 0 to 1.
        private static void PanelStrike(Rect rect, string words, float size, float wipe, Color colour)
        {
            if (wipe <= 0f) return;
            float wide = HudSkin.Size(words, size).x;
            if (wide > rect.width) wide = Mathf.Max(rect.width, wide * 11f / size);
            HudSkin.Bar(new Rect(rect.x - HudSkin.Px(2f), rect.center.y + HudSkin.Px(1f), (wide + HudSkin.Px(4f)) * wipe, HudSkin.Px(1.5f)), colour);
        }

        private static Texture2D RouteMark(Ending route) => route switch
        {
            Ending.Escape => Icon(MapIcon.Gate),
            Ending.Seal => PanelTexture(PanelMark.Ofuda),
            Ending.Burn => Icon(MapIcon.Fire),
            _ => PanelTexture(PanelMark.Nata),
        };

        // A mark `size` across centred on `centre`, with a shadow under it (as the HUD's words have).
        private static void PanelMarkAt(Vector2 centre, float size, Texture2D texture, Color tint, bool shadow = true)
        {
            if (Event.current.type != EventType.Repaint || !texture || tint.a <= .004f || size <= 0f) return;
            var keep = GUI.color;
            var rect = new Rect(centre.x - size / 2f, centre.y - size / 2f, size, size);
            if (shadow)
            {
                GUI.color = new Color(0f, 0f, 0f, tint.a * .75f);
                GUI.DrawTexture(new Rect(rect.x, rect.y + HudSkin.Px(1.5f), size, size), texture);
            }
            GUI.color = tint;
            GUI.DrawTexture(rect, texture);
            GUI.color = keep;
        }

        private static void PanelRing(Vector2 centre, float size, Color tint) => PanelMarkAt(centre, size, Ring(), tint, false);

        // A thing's picture (from the bag's), its shape's shadow under it.
        private static void PanelPicture(Rect rect, Texture2D picture, float alpha)
        {
            if (Event.current.type != EventType.Repaint || alpha <= .004f) return;
            var keep = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, .55f * alpha);
            GUI.DrawTexture(new Rect(rect.x, rect.y + HudSkin.Px(1.5f), rect.width, rect.height), picture);
            GUI.color = new Color(1f, 1f, 1f, alpha);
            GUI.DrawTexture(rect, picture);
            GUI.color = keep;
        }

        private static Texture2D PanelTexture(PanelMark mark)
        {
            int index = (int)mark;
            if (panelMarks[index]) return panelMarks[index];
            if (mark == PanelMark.Glow) return panelMarks[index] = SoftGlow();
            System.Func<float, float, bool> shape = mark switch
            {
                // A talisman: a tall strip, its seal and a few strokes of writing cut out of it.
                PanelMark.Ofuda => (x, y) =>
                {
                    bool strip = Mathf.Abs(x) <= .38f && Mathf.Abs(y) <= .95f;
                    float d = Mathf.Sqrt(x * x + (y - .58f) * (y - .58f));
                    bool seal = d >= .1f && d <= .2f;
                    bool strokes = (Mathf.Abs(x) <= .18f && (Mathf.Abs(y - .14f) <= .05f || Mathf.Abs(y + .16f) <= .05f || Mathf.Abs(y + .46f) <= .05f)) ||
                        (Mathf.Abs(x) <= .05f && y >= -.8f && y <= .3f);
                    return strip && !seal && !strokes;
                },
                // A nata, slanting: a broad blade with its squared tip, a riveted handle.
                PanelMark.Nata => (x, y) =>
                {
                    float u = (x + y) * .7071f, v = (y - x) * .7071f;
                    bool blade = u >= -.12f && u <= .96f && v >= -.14f && v <= .36f && !(u > .74f && v > .36f - (u - .74f) * 1.6f);
                    bool handle = u >= -.98f && u <= -.22f && Mathf.Abs(v - .03f) <= .12f;
                    bool rivet = (u + .55f) * (u + .55f) + (v - .03f) * (v - .03f) <= .0036f;
                    return blade || (handle && !rivet);
                },
                PanelMark.Tick => (x, y) => PanelSegment(x, y, -.68f, .02f, -.2f, -.48f) <= .15f || PanelSegment(x, y, -.2f, -.48f, .74f, .62f) <= .15f,
                PanelMark.Diamond => (x, y) => Mathf.Abs(x) + Mathf.Abs(y) <= .8f,
                PanelMark.Hollow => (x, y) =>
                {
                    float d = Mathf.Abs(x) + Mathf.Abs(y);
                    return d <= .8f && d >= .5f;
                },
                // A map pin with its hole.
                PanelMark.Pin => (x, y) =>
                {
                    float d = x * x + (y - .28f) * (y - .28f);
                    return (d <= .56f * .56f || Inside(x, y, -.47f, .02f, .47f, .02f, 0f, -.96f)) && d > .21f * .21f;
                },
                // A bookmark: a strip with a notch cut into its foot.
                PanelMark.Bookmark => (x, y) => Mathf.Abs(x) <= .5f && Mathf.Abs(y) <= .92f && !Inside(x, y, -.5f, -.93f, .5f, -.93f, 0f, -.42f),
                // A ring in ten dashes.
                _ => (x, y) =>
                {
                    float r = Mathf.Sqrt(x * x + y * y);
                    return r >= .64f && r <= .86f && Mathf.Repeat(Mathf.Atan2(y, x) / (2f * Mathf.PI) * 10f, 1f) < .6f;
                },
            };
            return panelMarks[index] = Mask(shape, 128, true);
        }

        private static float PanelSegment(float x, float y, float ax, float ay, float bx, float by)
        {
            float dx = bx - ax, dy = by - ay;
            float t = Mathf.Clamp01(((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy));
            float px = ax + dx * t - x, py = ay + dy * t - y;
            return Mathf.Sqrt(px * px + py * py);
        }

        // White, falling off softly from the middle to nothing at the edge: a glow under a mark.
        private static Texture2D SoftGlow()
        {
            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + .5f) / size * 2f - 1f, dy = (y + .5f) / size * 2f - 1f;
                    float fall = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(255f * fall * fall));
                }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }
    }
}
