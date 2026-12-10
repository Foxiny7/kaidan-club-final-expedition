using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Every key the HUD names sits on a keycap (the user, 2026-12-05, point 37: “屏幕右边的使用提示 把按钮也做成 QTE
    // 的那种提示，游戏里所有的按钮提示都要有QTE的那种边框 做高级一点”): a small dark key with a lighter top, a lip
    // under it, a soft shadow and a thin frame, the key's name on its top. The QTE row of a self-rescue uses the same
    // key, larger, red on the one to press next.
    //
    // The table writes its help lines in a few ways, and Keys reads them all, so no line had to be written again:
    //   "E  |  开门"                 a key, then what it does
    //   "Tab：地图" / "Tab: map"     the same with a colon
    //   "← →  切换队友"              keys, two spaces, what they do
    //   "郁子  |  瞄准 + E：转移"    a heading, a divider, then the rest
    //   groups three spaces (or one full-width space) apart; "   |   " a divider between groups; "  /  " a soft slash
    // Keys may be joined by " / ", " + ", "或" or " or "; a slash between two single keys (W/A/S/D, Z / X / C) is left
    // out, the caps side by side say it. In what a key does, a single capital letter standing alone (B–Z, not I) or
    // Tab, Esc, LMB, RMB, 左键, 右键, 空格 is a key as well ("手持探测仪时 F 只控制探测仪", "按住 R 发动猎杀").
    internal static partial class HudSkin
    {
        private enum Bit : byte { Key, Text, Soft, Rule }

        // gap: the space before the piece. 0 none, 1 between keys, 2 between a key and its words, 3 between groups.
        private readonly struct Piece
        {
            internal readonly Bit bit;
            internal readonly string text;
            internal readonly byte gap;

            internal Piece(Bit bit, string text, byte gap)
            {
                this.bit = bit;
                this.text = text;
                this.gap = gap;
            }
        }

        private static readonly Color KeySide = new Color(.035f, .037f, .045f);
        private static readonly Color KeyTop = new Color(.125f, .127f, .14f);
        private static readonly Color KeyLitSide = new Color(.3f, .04f, .03f);
        private static readonly Color KeyLitTop = new Color(.6f, .1f, .08f);

        private static readonly Dictionary<string, Piece[]> keyLines = new Dictionary<string, Piece[]>();
        private static readonly List<Piece> building = new List<Piece>(), trial = new List<Piece>();
        private static readonly StringBuilder wordsSoFar = new StringBuilder();
        private static readonly Regex KeyGroups = new Regex(@"\s{3,}|\s*　\s*", RegexOptions.Compiled);
        private static readonly Regex KeyJoins = new Regex(@"(\s*/\s*|\s*\+\s*|\s*或\s*|\s+or\s+)", RegexOptions.Compiled);
        private static readonly Regex FunctionKey = new Regex(@"^F([1-9]|1[0-2])$", RegexOptions.Compiled);
        private static readonly Regex KeyRange = new Regex(@"^\d[–-]\d$", RegexOptions.Compiled);
        private static readonly string[] SoftSlash = { "  /  " };
        private static readonly char[] Space = { ' ' };

        private static readonly HashSet<string> KeyWords = new HashSet<string>
        {
            "Tab", "Esc", "Escape", "Shift", "Ctrl", "Alt", "Space", "Enter", "LMB", "RMB", "MMB", "Wheel", "Mouse",
            "mouse buttons", "Mouse buttons", "WASD", "Left Shift", "Right Shift", "Left Ctrl", "Right Ctrl", "Left Alt",
            "左键", "右键", "中键", "空格", "滚轮", "鼠标", "鼠标左右键", "回车", "方向键",
        };

        private static readonly HashSet<string> InlineWords = new HashSet<string> { "Tab", "Esc", "LMB", "RMB", "左键", "右键", "空格" };

        // ---------------------------------------------------------------- one key

        // A keycap filling `rect`, its name on its top. Lit: the one to press now (the QTE row), red.
        internal static void Key(Rect rect, string label, float alpha = 1f, bool lit = false)
        {
            if (Event.current.type != EventType.Repaint || alpha <= .004f) return;
            float edge = Px(1.5f), lip = KeyLip(rect.height);
            // A soft shadow a little below the key, then its sides (what shows of them under the top), then the top.
            Bar(new Rect(rect.x - edge, rect.y + lip, rect.width + edge * 2f, rect.height + edge), Faded(Color.black, .38f * alpha));
            Bar(rect, Faded(lit ? KeyLitSide : KeySide, .95f * alpha));
            var top = KeyFace(rect);
            Bar(top, Faded(lit ? KeyLitTop : KeyTop, .97f * alpha));
            // Light along the top's upper edge and a darker line where it meets the lip.
            Bar(new Rect(top.x, top.y, top.width, Px(1f)), Faded(Paper, (lit ? .4f : .24f) * alpha));
            Bar(new Rect(top.x, top.yMax, top.width, Px(1f)), Faded(Color.black, .5f * alpha));
            Frame(rect, Faded(lit ? Red : Paper, (lit ? 1f : .72f) * alpha));
            Text(top, label, KeyPoints(label, rect.height), Faded(Paper, alpha), TextAnchor.MiddleCenter, KeyFont(label));
        }

        // How wide a keycap `cap` pixels tall is for `label`: square for one letter, wider for a word.
        internal static float KeyWidth(string label, float cap)
        {
            float words = Size(label, KeyPoints(label, cap), KeyFont(label)).x;
            return Mathf.Round(Mathf.Max(cap, words + cap * .5f));
        }

        private static float KeyLip(float cap) => Mathf.Max(Px(2f), Mathf.Round(cap * .1f));

        private static Rect KeyFace(Rect rect)
        {
            float edge = Px(1.5f);
            return new Rect(rect.x + edge * 2f, rect.y + edge * 2f, rect.width - edge * 4f, rect.height - edge * 3f - KeyLip(rect.height));
        }

        private static float KeyPoints(string label, float cap)
        {
            float top = cap - Px(1.5f) * 3f - KeyLip(cap);
            return top / Unit * (label.Length <= 1 ? .8f : .6f);
        }

        private static Face KeyFont(string label)
        {
            foreach (char c in label)
                if (c > 127) return Face.Sans;
            return Face.Mono;
        }

        // The cap's height for words of `size` beside it.
        private static float CapHigh(float size) => Mathf.Round(Px(size) * 1.42f);

        // ---------------------------------------------------------------- a line with keys

        // How wide Keys draws `line` at `size`. Expression: the line is only keys (the keys a row of help starts with).
        internal static float KeysWidth(string line, float size, Face face = Face.Serif, bool expression = false)
        {
            if (string.IsNullOrEmpty(line)) return 0f;
            var pieces = Parse(line, expression);
            float x = 0f;
            for (int i = 0; i < pieces.Length; i++)
            {
                if (i > 0) x += GapWidth(pieces[i].gap, size);
                x += PieceWidth(pieces[i], size, face);
            }
            return x;
        }

        // `line` in one row of `rect`, its keys on keycaps; set smaller until it fits the rect's width (like TextFit).
        // The anchor places the row left, centre or right; it is always in the middle of the rect's height.
        internal static void Keys(Rect rect, string line, float size, Color color, TextAnchor anchor = TextAnchor.MiddleLeft,
            Face face = Face.Serif, bool expression = false)
        {
            if (string.IsNullOrEmpty(line) || color.a <= .004f) return;
            float wide = KeysWidth(line, size, face, expression);
            if (wide > rect.width && wide > 0f)
            {
                size = Mathf.Max(11f, size * rect.width / wide);
                wide = KeysWidth(line, size, face, expression);
            }
            int column = (int)anchor % 3;
            float x = column == 0 ? rect.x : column == 1 ? rect.center.x - wide / 2f : rect.xMax - wide;
            float middle = rect.center.y, cap = CapHigh(size);
            var pieces = Parse(line, expression);
            for (int i = 0; i < pieces.Length; i++)
            {
                var piece = pieces[i];
                if (i > 0) x += GapWidth(piece.gap, size);
                float width = PieceWidth(piece, size, face);
                switch (piece.bit)
                {
                    case Bit.Key:
                        Key(new Rect(Mathf.Round(x), Mathf.Round(middle - cap / 2f), width, cap), piece.text, color.a);
                        break;
                    case Bit.Rule:
                        float tall = Mathf.Round(cap * .72f);
                        Bar(new Rect(Mathf.Round(x + width / 2f), Mathf.Round(middle - tall / 2f), Px(1.5f), tall), Faded(color, .42f));
                        break;
                    default:
                        Text(new Rect(x, rect.y, width + Px(4), rect.height), piece.text, size,
                            piece.bit == Bit.Soft ? Faded(color, .5f) : color, TextAnchor.MiddleLeft, face);
                        break;
                }
                x += width;
            }
        }

        // A row of help as the keys it starts with and what they do ("E  |  开门" → "E", "开门"). False: it starts with
        // no key (all of it is `rest`).
        internal static bool SplitLead(string group, out string lead, out string rest)
        {
            group = (group ?? "").Trim();
            lead = null;
            rest = group;
            int pipe = group.IndexOf("  |  ", StringComparison.Ordinal);
            if (pipe > 0 && Expression(group.Substring(0, pipe).Trim(), 0, true, false))
            {
                lead = group.Substring(0, pipe).Trim();
                rest = group.Substring(pipe + 5).Trim();
                return true;
            }
            if (pipe < 0 && Colon(group, out int colon, out int length) && Expression(group.Substring(0, colon).Trim(), 0, true, false))
            {
                lead = group.Substring(0, colon).Trim();
                rest = group.Substring(colon + length).Trim();
                return true;
            }
            int two = group.IndexOf("  ", StringComparison.Ordinal);
            if (pipe < 0 && two > 0 && Expression(group.Substring(0, two).Trim(), 0, false, false))
            {
                lead = group.Substring(0, two).Trim();
                rest = group.Substring(two).Trim();
                return true;
            }
            return false;
        }

        // The groups of a help line (three spaces or a full-width space apart), without the dividers between them.
        internal static List<string> HelpGroups(string line)
        {
            var groups = new List<string>();
            if (string.IsNullOrEmpty(line)) return groups;
            foreach (string raw in KeyGroups.Split(line))
            {
                string group = raw.Trim();
                if (group.Length > 0 && group != "|") groups.Add(group);
            }
            return groups;
        }

        private static float GapWidth(byte gap, float size) =>
            gap == 0 ? 0f : Mathf.Round(Px(size) * (gap == 1 ? .3f : gap == 2 ? .55f : 1.45f));

        private static float PieceWidth(in Piece piece, float size, Face face) =>
            piece.bit == Bit.Key ? KeyWidth(piece.text, CapHigh(size)) :
            piece.bit == Bit.Rule ? Mathf.Round(Px(size) * .35f) :
            Size(piece.text, size, face).x;

        // ---------------------------------------------------------------- reading a line

        // For the tests (HudKeysTests): how a line is read, keys in brackets, a divider as "|", soft words in brackets
        // of their own ("[E] 开门", "空 | [G] 放入 (/) [E] 关闭").
        internal static string KeysPlan(string line, bool expression = false)
        {
            var plan = new StringBuilder();
            foreach (var piece in Parse(line ?? "", expression))
            {
                if (plan.Length > 0) plan.Append(' ');
                plan.Append(piece.bit == Bit.Key ? "[" + piece.text + "]" : piece.bit == Bit.Rule ? "|" :
                    piece.bit == Bit.Soft ? "(" + piece.text + ")" : piece.text);
            }
            return plan.ToString();
        }

        private static Piece[] Parse(string line, bool expression)
        {
            string key = expression ? "\u0001" + line : line;
            if (keyLines.TryGetValue(key, out var known)) return known;
            if (keyLines.Count > 400) keyLines.Clear();
            building.Clear();
            if (expression)
            {
                if (!Expression(line.Trim(), 0, true, true)) Words(line.Trim(), 0);
            }
            else
            {
                bool afterRule = false;
                foreach (string raw in KeyGroups.Split(line))
                {
                    string group = raw.Trim();
                    if (group.Length == 0) continue;
                    if (group == "|")
                    {
                        if (building.Count > 0) building.Add(new Piece(Bit.Rule, null, 2));
                        afterRule = true;
                        continue;
                    }
                    string[] parts = group.Split(SoftSlash, StringSplitOptions.None);
                    for (int i = 0; i < parts.Length; i++)
                    {
                        if (i > 0) building.Add(new Piece(Bit.Soft, "/", 2));
                        byte gap = building.Count == 0 ? (byte)0 : i > 0 || afterRule ? (byte)2 : (byte)3;
                        Segment(parts[i].Trim(), gap);
                        afterRule = false;
                    }
                }
            }
            var pieces = building.ToArray();
            keyLines[key] = pieces;
            return pieces;
        }

        private static void Segment(string s, byte gap)
        {
            if (s.Length == 0) return;
            int pipe = s.IndexOf("  |  ", StringComparison.Ordinal);
            if (pipe > 0)
            {
                string left = s.Substring(0, pipe).Trim(), right = s.Substring(pipe + 5).Trim();
                if (Expression(left, gap, true, true)) Words(right, 2);
                else
                {
                    // A heading (郁子, 观战, 空), a divider, then the rest as a line of its own.
                    Words(left, gap);
                    building.Add(new Piece(Bit.Rule, null, 2));
                    Segment(right, 2);
                }
                return;
            }
            if (Colon(s, out int colon, out int length) && Expression(s.Substring(0, colon).Trim(), gap, true, true))
            {
                Words(s.Substring(colon + length).Trim(), 2);
                return;
            }
            int two = s.IndexOf("  ", StringComparison.Ordinal);
            if (two > 0 && Expression(s.Substring(0, two).Trim(), gap, false, true))
            {
                Words(s.Substring(two).Trim(), 2);
                return;
            }
            Words(s, gap);
        }

        // The first colon of a line: the full-width one, or ": ".
        private static bool Colon(string s, out int at, out int length)
        {
            at = s.IndexOf('：');
            length = 1;
            int ascii = s.IndexOf(": ", StringComparison.Ordinal);
            if (ascii > 0 && (at < 0 || ascii < at))
            {
                at = ascii;
                length = 2;
            }
            return at > 0;
        }

        // Keys joined by / + 或 or, perhaps with a word in front ("按住 R", "瞄准 + E"). False, and nothing added, when it
        // holds no key, or (words false) when anything in it is not a key.
        private static bool Expression(string expression, byte gap, bool words, bool commit)
        {
            trial.Clear();
            bool any = false;
            byte next = gap;
            foreach (string raw in KeyJoins.Split(expression))
            {
                string token = raw.Trim();
                if (token.Length == 0) continue;
                if (token == "/" || token == "+" || token == "或" || token == "or")
                {
                    trial.Add(new Piece(Bit.Soft, token, 1));
                    next = 1;
                    continue;
                }
                if (IsKey(token))
                {
                    AddKey(token, ref next);
                    any = true;
                    continue;
                }
                string[] parts = token.Split(Space, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 1 && Array.TrueForAll(parts, IsKey))
                {
                    foreach (string part in parts) AddKey(part, ref next);
                    any = true;
                    continue;
                }
                if (!words) return false;
                if (parts.Length > 1 && IsKey(parts[parts.Length - 1]))
                {
                    trial.Add(new Piece(Bit.Text, string.Join(" ", parts, 0, parts.Length - 1), next));
                    next = 1;
                    AddKey(parts[parts.Length - 1], ref next);
                    any = true;
                    continue;
                }
                trial.Add(new Piece(Bit.Text, token, next));
                next = 1;
            }
            if (!any) return false;
            if (!commit) return true;
            for (int i = 0; i < trial.Count; i++)
            {
                var piece = trial[i];
                bool between = piece.bit == Bit.Soft && piece.text == "/" && i > 0 && i + 1 < trial.Count &&
                               trial[i - 1].bit == Bit.Key && trial[i + 1].bit == Bit.Key &&
                               trial[i - 1].text.Length == 1 && trial[i + 1].text.Length == 1;
                if (!between) building.Add(piece);
            }
            return true;
        }

        private static void AddKey(string token, ref byte gap)
        {
            if (token == "WASD")
            {
                foreach (char c in token)
                {
                    trial.Add(new Piece(Bit.Key, c.ToString(), gap));
                    gap = 1;
                }
                return;
            }
            trial.Add(new Piece(Bit.Key, KeyLabel(token), gap));
            gap = 1;
        }

        // Words, with the keys standing alone in them on keycaps.
        private static void Words(string text, byte gap)
        {
            if (string.IsNullOrEmpty(text)) return;
            wordsSoFar.Clear();
            byte next = gap;
            foreach (string word in text.Split(' '))
            {
                if (word.Length > 0 && IsInlineKey(word))
                {
                    if (wordsSoFar.Length > 0)
                    {
                        building.Add(new Piece(Bit.Text, wordsSoFar.ToString().TrimEnd(), next));
                        next = 1;
                        wordsSoFar.Clear();
                    }
                    building.Add(new Piece(Bit.Key, KeyLabel(word), next));
                    next = 1;
                    continue;
                }
                if (wordsSoFar.Length > 0) wordsSoFar.Append(' ');
                wordsSoFar.Append(word);
            }
            if (wordsSoFar.Length > 0) building.Add(new Piece(Bit.Text, wordsSoFar.ToString().Trim(), next));
        }

        private static bool IsInlineKey(string word) =>
            (word.Length == 1 && word[0] >= 'B' && word[0] <= 'Z' && word[0] != 'I') || InlineWords.Contains(word);

        private static bool IsKey(string token)
        {
            if (token.Length == 1)
            {
                char c = token[0];
                return (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '←' || c == '→' || c == '↑' || c == '↓';
            }
            if (KeyWords.Contains(token) || FunctionKey.IsMatch(token) || KeyRange.IsMatch(token)) return true;
            // A key the config names (VoiceChat.KeyName, or the key itself: LeftShift, Backquote).
            if (token.Length > 12 || token[0] < 'A' || token[0] > 'Z') return false;
            foreach (char c in token)
                if (c > 127 || !char.IsLetterOrDigit(c)) return false;
            return Enum.TryParse<UnityEngine.InputSystem.Key>(token, false, out _);
        }

        private static string KeyLabel(string token)
        {
            switch (token)
            {
                case "Escape": return "Esc";
                case "LeftShift": case "RightShift": case "Left Shift": case "Right Shift": return "Shift";
                case "LeftCtrl": case "RightCtrl": case "Left Ctrl": case "Right Ctrl": return "Ctrl";
                case "LeftAlt": case "RightAlt": case "Left Alt": return "Alt";
                case "Backquote": return "`";
            }
            if (token.Length == 6 && token.StartsWith("Digit", StringComparison.Ordinal)) return token.Substring(5);
            return token;
        }
    }
}
