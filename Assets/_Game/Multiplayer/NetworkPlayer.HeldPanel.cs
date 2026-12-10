using HakoOnna.Rules;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // The thing in hand, bottom right (the user, 2026-12-05, point 34: “手持物品的那个说明做一个高级的底板”): one card
    // (HudSkin.Card) in place of the three dark strips. Top to bottom: its picture and name with what it says about
    // itself just now (shells, pictures left, the detector), a hairline, what it is for, and a row per key with the
    // keys on keycaps (HudSkin.Keys.cs) in a column and what they do beside them. Drawn by DrawItemStatus as the lowest
    // of the right side's things; the other notes (Side) stack above it.
    public sealed partial class NetworkPlayer
    {
        private const float HeldWide = 540f, HeldPad = 18f, HeldName = 24f, HeldNameRow = 42f, HeldIcon = 34f;
        private const float HeldState = 17f, HeldStateRow = 26f, HeldAbout = 17f, HeldAboutLine = 25f;
        private const float HeldKeys = 17f, HeldKeyLine = 31f, HeldKeyGap = 6f;

        private void DrawHeldPanel(ItemKind kind, string about, string keys, string state)
        {
            if (sideRow++ == 0) sideUsed = 0f;
            float pad = HudSkin.Px(HeldPad), wide = HudSkin.Px(HeldWide), inner = wide - pad * 2f;
            var aboutLines = string.IsNullOrEmpty(about) ? System.Array.Empty<string>() : SideLines(about, HeldAbout, inner, HudSkin.Face.Sans);
            var groups = HudSkin.HelpGroups(keys);

            // The keys in a column as wide as the widest of them; what they do wraps beside it.
            float column = 0f;
            var leads = new string[groups.Count];
            var rests = new string[groups.Count];
            for (int i = 0; i < groups.Count; i++)
            {
                HudSkin.SplitLead(groups[i], out leads[i], out rests[i]);
                if (leads[i] != null) column = Mathf.Max(column, HudSkin.KeysWidth(leads[i], HeldKeys, HudSkin.Face.Sans, true));
            }
            float gap = column > 0f ? HudSkin.Px(14) : 0f, room = inner - column - gap;
            var rows = new string[groups.Count][];
            int keyLines = 0;
            for (int i = 0; i < groups.Count; i++)
            {
                rows[i] = SideLines(rests[i], HeldKeys, leads[i] != null ? room : inner, HudSkin.Face.Sans, true);
                keyLines += rows[i].Length;
            }

            float nameRow = HudSkin.Px(HeldNameRow), stateRow = string.IsNullOrEmpty(state) ? 0f : HudSkin.Px(HeldStateRow);
            float aboutLine = HudSkin.Px(HeldAboutLine), keyLine = HudSkin.Px(HeldKeyLine), keyGap = HudSkin.Px(HeldKeyGap);
            float rule = HudSkin.Px(12);
            float height = pad + nameRow + stateRow + rule + aboutLines.Length * aboutLine +
                           (groups.Count > 0 ? HudSkin.Px(10) + keyLines * keyLine + (groups.Count - 1) * keyGap : 0f) + pad;
            var rect = new Rect(Screen.width - HudSkin.Px(28) - wide, Screen.height - HudSkin.Px(136) - sideUsed - height, wide, height);
            // The teammates' pictures and the names under them (NetworkPlayer.Teammates.cs) keep the right edge.
            float names = HudSkin.Px(CardLabel);
            foreach (var card in cardsDrawn)
                if (card.y < rect.yMax && card.yMax + names > rect.y) rect.x = Mathf.Min(rect.x, card.x - HudSkin.Px(14) - wide);
            sideUsed += height + HudSkin.Px(SideGap) + HudSkin.Px(10);

            HudSkin.Card(rect);
            float x = rect.x + pad, y = rect.y + pad;

            // The picture and the name.
            var icon = HudSkin.Icon(kind);
            float iconSize = HudSkin.Px(HeldIcon), nameX = x;
            if (icon && Event.current.type == EventType.Repaint)
            {
                var picture = new Rect(x, y + (nameRow - iconSize) / 2f, iconSize, iconSize);
                GUI.DrawTexture(picture, icon, ScaleMode.ScaleToFit);
                nameX += iconSize + HudSkin.Px(12);
            }
            HudSkin.TextFit(new Rect(nameX, y, rect.xMax - pad - nameX, nameRow), UiText.Item(kind), HeldName, HudSkin.Paper, TextAnchor.MiddleLeft);
            y += nameRow;
            if (stateRow > 0f)
            {
                HudSkin.Keys(new Rect(nameX, y, rect.xMax - pad - nameX, stateRow), state, HeldState, HudSkin.Pale, TextAnchor.MiddleLeft, HudSkin.Face.Sans);
                y += stateRow;
            }
            HudSkin.Line(x, y + rule / 2f, inner, HudSkin.Faded(HudSkin.Paper, .32f));
            y += rule;

            // What it is for.
            foreach (string line in aboutLines)
            {
                HudSkin.TextFit(new Rect(x, y, inner, aboutLine), line, HeldAbout, HudSkin.Faded(HudSkin.Paper, .8f), TextAnchor.MiddleLeft, HudSkin.Face.Sans);
                y += aboutLine;
            }

            // The keys.
            if (groups.Count > 0) y += HudSkin.Px(10);
            for (int i = 0; i < groups.Count; i++)
            {
                if (i > 0) y += keyGap;
                bool led = leads[i] != null;
                if (led) HudSkin.Keys(new Rect(x, y, column, keyLine), leads[i], HeldKeys, HudSkin.Paper, TextAnchor.MiddleLeft, HudSkin.Face.Sans, true);
                float textX = led ? x + column + gap : x, textWide = led ? room : inner;
                foreach (string line in rows[i])
                {
                    HudSkin.Keys(new Rect(textX, y, textWide, keyLine), line, HeldKeys, HudSkin.Paper, TextAnchor.MiddleLeft, HudSkin.Face.Sans);
                    y += keyLine;
                }
            }
        }
    }
}
