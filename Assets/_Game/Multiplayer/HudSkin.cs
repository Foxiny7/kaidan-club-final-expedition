using System.Collections.Generic;
using HakoOnna.Art;
using HakoOnna.Localization;
using HakoOnna.Rules;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // How the HUD is drawn during a match (Docs/HakoOnna_UI_Proposal.md 5 and 11): no boxes. Serif words in the menus'
    // paper white straight on the picture, with a soft shadow; hairlines that taper out at both ends; a key in a thin
    // square; red only for what is chosen or dangerous. Sizes are given for a 1080-high screen and follow its height.
    // Still IMGUI: each OnGUI calls UiText.Begin first, which sets this up.
    internal static partial class HudSkin
    {
        internal enum Face { Serif, Sans, Mono }

        internal static readonly Color Paper = new Color32(232, 225, 210, 255);
        internal static readonly Color Red = new Color(.78f, .12f, .1f);
        // Her second colour (the ways that are not through a wall): a red washed out towards the paper.
        internal static readonly Color Pale = new Color(.87f, .5f, .43f);
        internal static readonly Color Ink = new Color(.016f, .018f, .026f);

        private const string SerifResource = "HudSerifFont", MonoResource = "HudMonoFont";
        private static Font serif, mono;
        private static bool loaded;
        private static GUIStyle text, hidden;
        private static Texture2D taper, dot, ring, fall, arrow;
        // The menus' baked backings (Assets/_Art/UI/Resources/UI, Tools~/ui_textures.py): damp dark paper, the stain
        // of blood under what is chosen, ink run into wet paper under words on the picture. Null if missing.
        private static Texture2D paper, blood, wash;
        private static readonly Dictionary<int, Texture2D> icons = new Dictionary<int, Texture2D>();
        private static readonly GUIContent content = new GUIContent();

        internal static float Unit => Screen.height / 1080f;

        // A 1080-high length in whole pixels of this screen (never less than one).
        internal static float Px(float length) => Mathf.Max(1f, Mathf.Round(length * Unit));

        internal static Color Faded(Color color, float alpha) => new Color(color.r, color.g, color.b, color.a * alpha);

        internal static void Begin()
        {
            if (!loaded)
            {
                loaded = true;
                var holder = Resources.Load<GameTextFont>(SerifResource);
                serif = holder ? holder.font : null;
                holder = Resources.Load<GameTextFont>(MonoResource);
                mono = holder ? holder.font : null;
                paper = Resources.Load<Texture2D>("UI/ui_panel");
                blood = Resources.Load<Texture2D>("UI/ui_chosen");
                wash = Resources.Load<Texture2D>("UI/ui_wash");
            }
            text ??= new GUIStyle { wordWrap = false, richText = false, clipping = TextClipping.Overflow };
            text.normal.textColor = Color.white;
            if (!taper) MakeTextures();
        }

        private static void MakeTextures()
        {
            // A line that fades out over its last fifth at both ends.
            taper = New(128, 1);
            for (int x = 0; x < 128; x++)
            {
                float t = x / 127f;
                taper.SetPixel(x, 0, new Color(1, 1, 1, Mathf.SmoothStep(0, 1, Mathf.Min(t, 1 - t) / .2f)));
            }
            taper.Apply(false, true);

            dot = New(32, 32);
            ring = New(64, 64);
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                {
                    float r = Vector2.Distance(new Vector2(x + .5f, y + .5f), new Vector2(32, 32));
                    ring.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01(1.6f - Mathf.Abs(r - 28f))));
                    if (x < 32 && y < 32)
                    {
                        float d = Vector2.Distance(new Vector2(x + .5f, y + .5f), new Vector2(16, 16));
                        dot.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01((14f - d) / 3f)));
                    }
                }
            dot.Apply(false, true);
            ring.Apply(false, true);

            // Darkness that falls off upwards, under what is written along the bottom.
            fall = New(1, 64);
            for (int y = 0; y < 64; y++)
                fall.SetPixel(0, y, new Color(1, 1, 1, Mathf.SmoothStep(1, 0, y / 63f)));
            fall.Apply(false, true);

            // An arrowhead pointing right, notched at the back (her edge markers), each pixel sampled 4 x 4.
            arrow = New(64, 64);
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                {
                    int inside = 0;
                    for (int sy = 0; sy < 4; sy++)
                        for (int sx = 0; sx < 4; sx++)
                        {
                            float px = x + (sx + .5f) / 4f, up = Mathf.Abs(y + (sy + .5f) / 4f - 32f);
                            if (px >= 8f && up <= 26f * (1f - (px - 8f) / 50f) && px >= 8f + 16f * (1f - up / 26f)) inside++;
                        }
                    arrow.SetPixel(x, y, new Color(1, 1, 1, inside / 16f));
                }
            arrow.Apply(false, true);
        }

        // An arrowhead of `size` pixels centred on `centre`, turned `degrees` clockwise from pointing right.
        internal static void Pointer(Vector2 centre, float size, float degrees, Color color)
        {
            if (Event.current.type != EventType.Repaint || color.a <= .004f) return;
            var matrix = GUI.matrix;
            GUIUtility.RotateAroundPivot(degrees, centre);
            Draw(arrow, new Rect(centre.x - size / 2, centre.y - size / 2, size, size), color);
            GUI.matrix = matrix;
        }

        private static Texture2D New(int width, int height) =>
            new Texture2D(width, height, TextureFormat.RGBA32, false)
                { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave, name = "HudSkin" };

        // `pixels` above 0: that many pixels of this screen, whatever `size` says (SlotName).
        private static void Use(float size, Face face, TextAnchor anchor, int pixels = 0)
        {
            text.font = face == Face.Serif && serif ? serif : face == Face.Mono && mono ? mono : GameText.UiFont;
            text.fontSize = pixels > 0 ? pixels : Mathf.Max(10, Mathf.RoundToInt(size * Unit));
            text.alignment = anchor;
        }

        internal static Vector2 Size(string words, float size, Face face = Face.Serif)
        {
            Use(size, face, TextAnchor.MiddleLeft);
            content.text = words;
            return text.CalcSize(content);
        }

        // Words on the picture, with a shadow under them so they read on a lit wall as well.
        internal static void Text(Rect rect, string words, float size, Color color,
            TextAnchor anchor = TextAnchor.MiddleCenter, Face face = Face.Serif, int pixels = 0)
        {
            if (string.IsNullOrEmpty(words) || color.a <= .004f) return;
            Use(size, face, anchor, pixels);
            var before = GUI.color;
            float drop = Px(2);
            GUI.color = new Color(0, 0, 0, color.a * .85f);
            GUI.Label(new Rect(rect.x, rect.y + drop, rect.width, rect.height), words, text);
            GUI.color = new Color(0, 0, 0, color.a * .4f);
            GUI.Label(new Rect(rect.x + drop, rect.y, rect.width, rect.height), words, text);
            GUI.color = color;
            GUI.Label(rect, words, text);
            GUI.color = before;
        }

        // The same, set smaller until it fits the rect's width (the English names run long).
        internal static void TextFit(Rect rect, string words, float size, Color color,
            TextAnchor anchor = TextAnchor.MiddleCenter, Face face = Face.Serif)
        {
            if (string.IsNullOrEmpty(words)) return;
            float width = Size(words, size, face).x;
            if (width > rect.width && width > 0) size = Mathf.Max(11f, size * rect.width / width);
            Text(rect, words, size, color, anchor, face);
        }

        // Words printed on paper, dark on light: no shadow (under dark strokes on a pale ground it only doubles them),
        // set smaller until they fit like TextFit.
        internal static void Printed(Rect rect, string words, float size, Color color,
            TextAnchor anchor = TextAnchor.MiddleCenter, Face face = Face.Serif)
        {
            if (string.IsNullOrEmpty(words) || color.a <= .004f) return;
            float width = Size(words, size, face).x;
            if (width > rect.width && width > 0) size = Mathf.Max(11f, size * rect.width / width);
            Use(size, face, anchor);
            var before = GUI.color;
            GUI.color = color;
            GUI.Label(rect, words, text);
            GUI.color = before;
        }

        internal static void Bar(Rect rect, Color color)
        {
            if (Event.current.type != EventType.Repaint || color.a <= .004f) return;
            var before = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = before;
        }

        // A hairline from x over `width`, fading out at both ends.
        internal static void Line(float x, float y, float width, Color color, float thickness = 0f)
        {
            Draw(taper, new Rect(x, y, width, thickness > 0 ? thickness : Px(1.5f)), color);
        }

        // Darkness rising from the rect's bottom edge and gone at its top.
        internal static void Fall(Rect rect, float alpha = .82f) => Draw(fall, rect, Faded(Color.black, alpha));

        // The whole screen's edges in `color`, clear in the middle (wounds, 2026-12-09; later the danger sense).
        private static Texture2D edges;

        internal static void Edges(Color color)
        {
            if (Event.current.type != EventType.Repaint || color.a <= .004f) return;
            if (!edges)
            {
                const int Size = 128;
                edges = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "HakoHudEdges" };
                for (int y = 0; y < Size; y++)
                    for (int x = 0; x < Size; x++)
                    {
                        float r = new Vector2(x / (Size - 1f) - .5f, y / (Size - 1f) - .5f).magnitude * 2f;
                        edges.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.55f, 1.35f, r))));
                    }
                edges.Apply(false, true);
            }
            Draw(edges, new Rect(0, 0, Screen.width, Screen.height), color);
        }

        private static void Draw(Texture2D texture, Rect rect, Color color)
        {
            if (Event.current.type != EventType.Repaint || color.a <= .004f) return;
            var before = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, texture);
            GUI.color = before;
        }

        internal static void Frame(Rect rect, Color color)
        {
            float line = Px(1.5f);
            Bar(new Rect(rect.x, rect.y, rect.width, line), color);
            Bar(new Rect(rect.x, rect.yMax - line, rect.width, line), color);
            Bar(new Rect(rect.x, rect.y + line, line, rect.height - line * 2), color);
            Bar(new Rect(rect.xMax - line, rect.y + line, line, rect.height - line * 2), color);
        }

        // A small padlock, `size` pixels tall, standing on `centre` (her marks on locked containers, 2026-12-05): a
        // shackle over a body with a keyhole, over a dark edge so it reads on any wall.
        internal static void Padlock(Vector2 centre, float size, Color color)
        {
            float w = size * .72f, bodyHigh = size * .55f, thick = Mathf.Max(Px(1.5f), size * .13f);
            float shackle = w * .62f, rise = size - bodyHigh;
            var body = new Rect(centre.x - w / 2, centre.y + size / 2 - bodyHigh, w, bodyHigh);
            var shade = Faded(Ink, color.a * .8f);
            float edge = Px(1.5f);
            Bar(new Rect(body.x - edge, body.y - edge, body.width + edge * 2, body.height + edge * 2), shade);
            Bar(new Rect(centre.x - shackle / 2 - edge, body.y - rise - edge, shackle + edge * 2, thick + edge * 2), shade);
            Bar(body, color);
            Bar(new Rect(centre.x - shackle / 2, body.y - rise, thick, rise), color);
            Bar(new Rect(centre.x + shackle / 2 - thick, body.y - rise, thick, rise), color);
            Bar(new Rect(centre.x - shackle / 2, body.y - rise, shackle, thick), color);
            Bar(new Rect(centre.x - thick * .45f, body.y + bodyHigh * .3f, thick * .9f, bodyHigh * .4f), Faded(Ink, color.a));
        }

        // A dark sheet with a hairline along its top and bottom (the safe's dial).
        internal static void Panel(Rect rect)
        {
            if (paper)
            {
                // The sheet of damp paper the menus' panels use, stretched whole over a little more than the rect (cut
                // in nine it showed streaks at this size: its middle was squeezed far more one way than the other).
                Draw(paper, new Rect(rect.x - Px(56), rect.y - Px(56), rect.width + Px(112), rect.height + Px(112)), Color.white);
                return;
            }
            Bar(rect, Faded(Ink, .86f));
            Line(rect.x, rect.y, rect.width, Faded(Paper, .5f));
            Line(rect.x, rect.yMax - Px(1.5f), rect.width, Faded(Paper, .5f));
        }

        // Ink run into wet paper, behind words written straight on the picture, so they read on a lit wall.
        private static void Wash(Rect words, float alpha = .9f)
        {
            if (!wash) return;
            float padX = words.height * 1.6f, padY = words.height * .9f;
            Draw(wash, new Rect(words.x - padX, words.y - padY, words.width + padX * 2, words.height + padY * 2), new Color(1, 1, 1, alpha));
        }

        // The stain of blood under what is chosen or in hand.
        private static void Blood(Rect words, float alpha = 1f)
        {
            if (blood) Draw(blood, new Rect(words.x - Px(18), words.y - Px(2), words.width + Px(46), words.height + Px(4)), new Color(1, 1, 1, alpha));
        }

        // The aim: a small dot, and a thin ring around it on something the player can use. While a key is being held
        // the hold ring (Hold) takes the thin ring's place. Prompts are drawn after the aim, so the aim goes by whether
        // one was drawn in the frame before (a frame's overlap at either end does not show).
        internal static void Aim(bool onSomething)
        {
            var centre = new Vector2(Screen.width / 2f, Screen.height / 2f);
            float size = Px(6);
            bool holding = Time.frameCount - wheelFrame <= 1;
            Draw(dot, new Rect(centre.x - size / 2, centre.y - size / 2, size, size), Faded(Paper, onSomething || holding ? .95f : .7f));
            if (!onSomething || holding) return;
            size = Px(26);
            Draw(ring, new Rect(centre.x - size / 2, centre.y - size / 2, size, size), Faded(Paper, .55f));
        }

        // ---------------------------------------------------------------- holding a key (the user, 2026-12-03:
        // "开锁读条改成圆圈型", then for the other bars "都改成圆环")

        // Across the wheel's square, its line, how much of the paper the part still to go shows, how far its shade reaches.
        private const float WheelAcross = 68f, WheelLine = 3f, WheelTrack = .22f, WheelShade = 5f;
        // Made at the size drawn, one texel to a pixel, so the ring stays sharp at any screen height: the soft dark band
        // under it (so it reads on a lit wall), and the ring itself, filled again whenever the share done changes.
        private static Texture2D wheelShade, wheel;
        private static float[] wheelTurn, wheelCover, wheelRound;
        private static Color32[] wheelPixels;
        private static int wheelSize, wheelFrame = -100;
        private static float wheelShown = -1f;

        // How far a held key has got, 0 to 1 (unlocking, searching, salvaging, using a thing; her execution and her
        // hold to hunt): a ring around the aim, filling clockwise from twelve o'clock over a faint track.
        internal static void Hold(float progress)
        {
            if (Event.current.type != EventType.Repaint) return;
            wheelFrame = Time.frameCount;
            var centre = new Vector2(Screen.width / 2f, Screen.height / 2f);
            int size = Mathf.RoundToInt(Px(WheelAcross) / 2f) * 2;
            if (size != wheelSize || !wheel || !wheelShade) MakeWheel(size);
            float shown = Mathf.Round(Mathf.Clamp01(progress) * 1024f) / 1024f;
            if (shown != wheelShown) FillWheel(shown);
            var rect = new Rect(centre.x - size / 2f, centre.y - size / 2f, size, size);
            Draw(wheelShade, rect, Faded(Color.black, .5f));
            Draw(wheel, rect, Paper);
        }

        private static void MakeWheel(int size)
        {
            if (wheel) Object.Destroy(wheel);
            if (wheelShade) Object.Destroy(wheelShade);
            wheel = New(size, size);
            wheelShade = New(size, size);
            wheelSize = size;
            int count = size * size;
            wheelTurn = new float[count];
            wheelCover = new float[count];
            wheelRound = new float[count];
            wheelPixels = new Color32[count];
            var shade = new Color32[count];
            float half = size / 2f, line = Px(WheelLine), soft = Px(WheelShade);
            float radius = half - Px(WheelShade + 1f) - line / 2f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int i = y * size + x;
                    // Texture rows run bottom to top: dy > 0 is above the middle.
                    float dx = x + .5f - half, dy = y + .5f - half, r = Mathf.Sqrt(dx * dx + dy * dy);
                    // How far outside the line this pixel's middle lies (negative inside it).
                    float off = Mathf.Abs(r - radius) - line / 2f;
                    wheelCover[i] = Mathf.Clamp01(.5f - off);
                    // Clockwise from twelve o'clock, 0–1 of a turn; and how many pixels one whole turn is at this radius.
                    wheelTurn[i] = Mathf.Repeat(Mathf.Atan2(dx, dy) / (2f * Mathf.PI), 1f);
                    wheelRound[i] = 2f * Mathf.PI * r;
                    float dark = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(1f - off / soft));
                    shade[i] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * dark));
                }
            wheelShade.SetPixels32(shade);
            wheelShade.Apply(false, true);
            wheelShown = -1f;
        }

        // The share done in full paper, the rest faint; the moving end smoothed over a pixel.
        private static void FillWheel(float shown)
        {
            wheelShown = shown;
            for (int i = 0; i < wheelPixels.Length; i++)
            {
                float lit = shown <= 0f ? 0f : shown >= 1f ? 1f : Mathf.Clamp01(.5f + (shown - wheelTurn[i]) * wheelRound[i]);
                float alpha = wheelCover[i] * (WheelTrack + (1f - WheelTrack) * lit);
                wheelPixels[i] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * alpha));
            }
            wheel.SetPixels32(wheelPixels);
            wheel.Apply(false);
        }

        // What a key does here, under the aim. The table writes these as "E  |  开门": the key goes on a keycap
        // (HudSkin.Keys.cs, since 2026-12-05; a thin square before). With `progress` (0 to 1: a key being held) the hold
        // ring goes round the aim (Hold).
        internal static void Prompt(string words, float progress = -1f)
        {
            if (progress >= 0f) Hold(progress);
            if (string.IsNullOrEmpty(words)) return;
            const float size = 24f;
            float centre = Screen.width / 2f, top = Screen.height / 2f + Px(58), height = Px(42);
            float total = Mathf.Min(KeysWidth(words, size), Screen.width - Px(80)), left = centre - total / 2;
            Wash(new Rect(left, top, total, height));
            Keys(new Rect(left, top, total + Px(2), height), words, size, Paper, TextAnchor.MiddleCenter);
            float line = Mathf.Max(total + Px(120), Px(320));
            Line(centre - line / 2, top + height + Px(6), line, Faded(Paper, .42f));
        }

        // A line of words low in the middle with a hairline under it (what is in the open container); keys on keycaps.
        internal static void Note(float top, string words, float size = 22f)
        {
            float wide = Mathf.Min(KeysWidth(words, size), Screen.width - Px(80)), centre = Screen.width / 2f, height = Px(40);
            Wash(new Rect(centre - wide / 2, top, wide, height));
            Keys(new Rect(centre - wide / 2, top, wide + Px(2), height), words, size, Paper, TextAnchor.MiddleCenter);
            float line = Mathf.Max(wide + Px(120), Px(320));
            Line(centre - line / 2, top + height + Px(4), line, Faded(Paper, .42f));
        }

        // The held thing's card (the user, 2026-12-05, point 34: “手持物品的那个说明做一个高级的底板”): the menus' sheet
        // of damp paper, a red edge down its left side and hairlines along its top and bottom.
        internal static void Card(Rect rect, float alpha = 1f)
        {
            if (paper) Draw(paper, new Rect(rect.x - Px(44), rect.y - Px(44), rect.width + Px(88), rect.height + Px(88)), new Color(1, 1, 1, alpha));
            else Bar(rect, Faded(Ink, .86f * alpha));
            Bar(new Rect(rect.x, rect.y + Px(8), Px(3), rect.height - Px(16)), Faded(Red, .85f * alpha));
            Line(rect.x + Px(12), rect.y, rect.width - Px(12), Faded(Paper, .4f * alpha));
            Line(rect.x + Px(12), rect.yMax - Px(1.5f), rect.width - Px(12), Faded(Paper, .22f * alpha));
        }

        // A word to click: dimmer until the mouse is on it, then underlined in red. True when clicked.
        internal static bool Word(Rect rect, string words, float size = 24f)
        {
            bool over = rect.Contains(Event.current.mousePosition);
            bool clicked = GUI.Button(rect, GUIContent.none, GUIStyle.none);
            if (over)
            {
                float wide = Size(words, size).x;
                var under = new Rect(rect.center.x - wide / 2, rect.y + Px(4), wide, rect.height - Px(8));
                if (blood) Blood(under);
                else Bar(new Rect(under.x - Px(8), rect.yMax - Px(5), wide + Px(16), Px(2)), Red);
            }
            Text(rect, words, size, Faded(Paper, over ? 1f : .72f));
            return clicked;
        }

        // A name in a thin frame to click, on the thing it names (the item lying in an open container).
        internal static bool Tag(Rect rect, string words, float size = 22f)
        {
            bool over = rect.Contains(Event.current.mousePosition);
            bool clicked = GUI.Button(rect, GUIContent.none, GUIStyle.none);
            Bar(rect, Faded(Ink, over ? .78f : .6f));
            Frame(rect, over ? Red : Faded(Paper, .6f));
            Text(rect, words, size, Paper);
            return clicked;
        }

        // The small picture of a thing for the bag: the ones made for the HUD (flashlight, gate key, diary:
        // Assets/_Art/UI/Resources/UI/Items), else the item catalog's own. Null when it has none (the name alone shows).
        internal static Texture2D Icon(ItemKind kind)
        {
            if (icons.TryGetValue((int)kind, out var icon)) return icon;
            icon = Resources.Load<Texture2D>("UI/Items/Icon_" + kind);
            if (!icon)
            {
                var catalog = ItemArtCatalog.Load();
                var entry = catalog ? catalog.Find(GroundItem.Model(kind)) : null;
                if (entry != null && entry.icon) icon = entry.icon.texture;
            }
            icons[(int)kind] = icon;
            return icon;
        }

        // One place in the bag: its number in the corner, the thing's picture, its name under it, a line along the foot.
        // The one in hand lies on blood; `rest` dims the others once the bag has been still for a while.
        internal static void Slot(Rect rect, int number, string item, Texture2D icon, bool inHand, float rest)
        {
            float alpha = inHand ? 1f : rest * (item == null ? .4f : .8f);
            var name = new Rect(rect.x + Px(4), rect.yMax - Px(28), rect.width - Px(8), Px(26));
            Bar(new Rect(rect.x + Px(3), rect.y, rect.width - Px(6), rect.height), Faded(Ink, inHand ? .5f : .26f * rest));
            if (inHand && item != null) Blood(new Rect(name.x + Px(14), name.y + Px(1), name.width - Px(40), name.height - Px(2)));
            if (icon)
            {
                Draw(icon, SlotPicture(rect), new Color(1, 1, 1, inHand ? 1f : alpha * .85f));
                SlotName(name, item, 15f, Faded(Paper, alpha));
            }
            else if (item != null)
                SlotName(new Rect(rect.x + Px(6), rect.y, rect.width - Px(12), rect.height), item, 17f, Faded(Paper, alpha));
            Text(new Rect(rect.x + Px(9), rect.y + Px(2), Px(20), Px(22)), number.ToString(), 14f,
                Faded(Paper, alpha * .6f), TextAnchor.MiddleLeft, Face.Mono);
            if (inHand) Bar(new Rect(rect.x + Px(3), rect.yMax, rect.width - Px(6), Px(2)), Red);
            else Line(rect.x + Px(4), rect.yMax, rect.width - Px(8), Faded(Paper, alpha * .45f));
        }

        // A thing's name in the bag, with how many lie there ("电池 ×2"): set smaller until it fits its place. Unlike
        // TextFit it may go under the HUD's smallest size (10 pixels of the screen), down to 7: at 1280×720 a place is
        // 69 pixels wide, the size asked for is 10 pixels already, and the long English names ran into the next place.
        private static void SlotName(Rect rect, string words, float size, Color color)
        {
            if (string.IsNullOrEmpty(words)) return;
            int pixels = Mathf.Max(10, Mathf.RoundToInt(size * Unit));
            float width = Size(words, size).x;
            if (width > rect.width && width > 0) pixels = Mathf.Max(7, Mathf.FloorToInt(pixels * rect.width / width));
            Text(rect, words, size, color, TextAnchor.MiddleCenter, Face.Serif, pixels);
        }

        // Where a place in the bag shows the thing's picture: a square over the name.
        internal static Rect SlotPicture(Rect rect)
        {
            float side = rect.height - Px(34);
            return new Rect(rect.center.x - side / 2, rect.y + Px(4), side, side);
        }

        // ---------------------------------------------------------------- a thing's wait and charge (the user, 2026-12-03)

        private const int SweepSteps = 72, SweepSize = 64;
        private static Texture2D[] sweeps;

        // A thing that cannot be used yet, like a skill bar's: its picture darkened over the share of the wait still
        // to go, the lit part growing clockwise from twelve o'clock, and the seconds left in the middle (`count`).
        internal static void Sweep(Rect slot, float left01, float seconds, bool count)
        {
            if (left01 <= 0f || Event.current.type != EventType.Repaint) return;
            int step = Mathf.Clamp(Mathf.CeilToInt(Mathf.Clamp01(left01) * SweepSteps), 1, SweepSteps);
            sweeps ??= new Texture2D[SweepSteps + 1];
            if (!sweeps[step]) sweeps[step] = MakeSweep(step / (float)SweepSteps);
            var picture = SlotPicture(slot);
            float pad = Px(6);
            var shade = new Rect(picture.x - pad, picture.y - pad / 2, picture.width + pad * 2, picture.height + pad);
            Draw(sweeps[step], shade, Faded(Ink, .78f));
            if (count && seconds >= 1f)
                Text(shade, Mathf.CeilToInt(seconds).ToString(), 26f, Paper, TextAnchor.MiddleCenter, Face.Mono);
        }

        // White where the wait still covers the square, clear where it has passed; the edge smoothed (4 x 4 samples).
        private static Texture2D MakeSweep(float left)
        {
            var made = New(SweepSize, SweepSize);
            float from = 1f - left;
            var pixels = new Color32[SweepSize * SweepSize];
            for (int y = 0; y < SweepSize; y++)
                for (int x = 0; x < SweepSize; x++)
                {
                    int inside = 0;
                    for (int sy = 0; sy < 4; sy++)
                        for (int sx = 0; sx < 4; sx++)
                        {
                            // Clockwise from twelve o'clock, 0–1 of a turn (texture rows run bottom to top).
                            float dx = x + (sx + .5f) / 4f - SweepSize / 2f, dy = y + (sy + .5f) / 4f - SweepSize / 2f;
                            float turn = Mathf.Repeat(Mathf.Atan2(dx, dy) / (2f * Mathf.PI), 1f);
                            if (turn >= from) inside++;
                        }
                    pixels[y * SweepSize + x] = new Color32(255, 255, 255, (byte)(inside * 255 / 16));
                }
            made.SetPixels32(pixels);
            made.Apply(false, true);
            return made;
        }

        // How much a flashlight has left: a small battery in the top right corner of its place, filled from the
        // bottom, red when it runs low; the percentage beside it.
        internal static void Charge(Rect slot, float charge, bool low, float alpha)
        {
            charge = Mathf.Clamp01(charge);
            var colour = Faded(low ? Red : Paper, alpha);
            float w = Px(8), h = Px(20), line = Mathf.Max(1f, Px(1.5f));
            var body = new Rect(slot.xMax - Px(10) - w, slot.y + Px(7), w, h);
            Bar(new Rect(body.center.x - Px(2), body.y - Px(2), Px(4), Px(2)), colour);
            Frame(body, colour);
            float inner = body.height - line * 2 - Px(2);
            float fill = Mathf.Round(inner * charge);
            if (fill > 0f) Bar(new Rect(body.x + line + Px(1), body.yMax - line - Px(1) - fill, body.width - line * 2 - Px(2), fill), colour);
            Text(new Rect(body.x - Px(52), body.y - Px(1), Px(48), h), Mathf.RoundToInt(charge * 100f) + "%", 13f, colour,
                TextAnchor.MiddleRight, Face.Mono);
        }

        // One digit of a code: a tall cell with a line under it, brighter where the next digit goes.
        internal static void Cell(Rect rect, string digit, bool next)
        {
            Bar(rect, Faded(Ink, .6f));
            Text(rect, digit, 56f, Paper, TextAnchor.MiddleCenter, Face.Mono);
            Bar(new Rect(rect.x, rect.yMax - Px(2), rect.width, Px(2)), next ? Red : Faded(Paper, .5f));
        }

        // A text box nobody sees: it takes the typing, the caller draws what was typed.
        internal static string HiddenField(Rect rect, string value, int maxLength)
        {
            hidden ??= new GUIStyle { clipping = TextClipping.Clip };
            hidden.normal.textColor = hidden.focused.textColor = Color.clear;
            var settings = GUI.skin.settings;
            Color cursor = settings.cursorColor, selection = settings.selectionColor;
            settings.cursorColor = settings.selectionColor = Color.clear;
            value = GUI.TextField(rect, value, maxLength, hidden);
            settings.cursorColor = cursor;
            settings.selectionColor = selection;
            return value;
        }
    }
}
