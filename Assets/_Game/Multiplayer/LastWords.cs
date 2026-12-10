using System.Collections.Generic;
using HakoOnna.Localization;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace HakoOnna.Multiplayer
{
    // The dead's last words on screen (the user, 2026-12-05; the network side is LocalSession.LastWords.cs), written in
    // blood since 2026-12-06 (the user: “根本不像用血写的字，并且字体也换一些”, “并且有血液往下掉的特效”, “字小一点
    // 同时位置要随机并且可以倾斜0~30°”, “志莽但是字体要小一点，更细一点”). In 志莽行书 (Zhi Mang Xing), a character at
    // a time: wet red letters with a dark rim, a gloss and rough edges; blood runs straight down from a few strokes and a
    // drop falls from each run's tip; the line dries darker and is gone five seconds after it came. Each line somewhere
    // round the middle of the screen, tilted up to 30° either way, never over another one still showing.
    // The letters are baked once per line: the glyphs drawn white into a render texture, read back and coloured here,
    // then drawn turned with IMGUI. Over the HUD and the spectators' card, under the menus. 【建议】 the look and times.
    internal sealed class LastWordsView : MonoBehaviour
    {
        private const string FontResource = "LastWordsFont";
        // Five seconds in all (the user, 2026-12-05: “亡语持续5s淡出吧”): written, held, dried darker, gone.
        private const float Life = 5f, WriteEach = .12f, WriteMost = 1.8f, DryFrom = 2.9f, FadeFrom = 3.6f;
        // A character, as a part of the screen's width (≈ 46 px at 1920); the most tilt either way.
        private const float Size = .024f, Tilt = 30f;
        // How the blood runs: how long a run grows, how long a drop falls, how many runs a line.
        private const float RunGrows = 1.6f, DropFalls = .9f;
        private const int Showing = 4, Runs = 3;

        private sealed class Line
        {
            public Texture2D Letters;
            public int Pad, Inked, Px;
            public float Born, Each, Angle;
            public Vector2 Centre;                    // on the screen, in pixels
            public float[] Edges;                     // each character's right edge in the texture, from the left
            public int[] Feet;                        // each column's lowest inked row in the texture (y up), or -1
            public Rect Box;                          // what it covers on the screen, its runs included
            public readonly List<Run> Bleeding = new List<Run>();
        }

        private sealed class Run
        {
            public Vector2 From;                      // the foot of the stroke, on the screen
            public float Long, Width, Start, DropAt;
        }

        private struct Glyph
        {
            public CharacterInfo Info;
            public Font From;
            public float X;
        }

        private static LastWordsView current;
        private static Font font, fallback;
        private static Texture2D runTexture, dropTexture;
        private readonly List<Line> lines = new List<Line>();

        internal static void Show(string words)
        {
            if (string.IsNullOrEmpty(words)) return;
            if (!current) current = new GameObject("LastWords").AddComponent<LastWordsView>();
            current.Add(words);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // RunLocalNetwork.ps1 -Dead -Typed: the lines on this screen, inked, and none over another.
        internal static int TestShowing => current ? current.lines.Count : 0;
        internal static bool TestInked
        {
            get
            {
                if (!current || current.lines.Count == 0) return false;
                foreach (var line in current.lines) if (!line.Letters || line.Inked < 50) return false;
                return true;
            }
        }
        internal static bool TestApart
        {
            get
            {
                if (!current) return true;
                for (int i = 0; i < current.lines.Count; i++)
                    for (int j = i + 1; j < current.lines.Count; j++)
                        if (current.lines[i].Box.Overlaps(current.lines[j].Box)) return false;
                return true;
            }
        }
#endif

        private void Add(string words)
        {
            var line = Bake(words, Mathf.Max(18, Mathf.RoundToInt(Screen.width * Size)));
            if (line == null) return;
            line.Born = Time.unscaledTime;
            line.Angle = Random.Range(0f, Tilt) * (Random.value < .5f ? -1f : 1f);
            // Somewhere round the middle that no line still showing covers; the oldest makes room if none is free.
            for (int round = 0; round <= Showing; round++)
            {
                if (lines.Count >= Showing) Forget(0);
                if (Place(line)) break;
                if (lines.Count == 0) break;
                Forget(0);
            }
            Bleed(line);
            lines.Add(line);
        }

        private bool Place(Line line)
        {
            // The runs reach about 1.6 characters below the letters, their beads a little more.
            float w = line.Letters.width, h = line.Letters.height, reach = line.Px * 1.8f;
            for (int tries = 0; tries < 40; tries++)
            {
                var centre = new Vector2(Random.Range(.25f, .75f) * Screen.width, Random.Range(.3f, .7f) * Screen.height);
                var box = Covers(centre, w, h, line.Angle, reach);
                // Kept on the screen.
                centre.x += Mathf.Max(0f, -box.xMin) - Mathf.Max(0f, box.xMax - Screen.width);
                centre.y += Mathf.Max(0f, -box.yMin) - Mathf.Max(0f, box.yMax - Screen.height);
                box = Covers(centre, w, h, line.Angle, reach);
                bool clear = true;
                foreach (var other in lines) if (other.Box.Overlaps(box)) clear = false;
                line.Centre = centre;
                line.Box = box;
                if (clear) return true;
            }
            return false;
        }

        // The screen's box round the turned letters, and the runs below them.
        private static Rect Covers(Vector2 centre, float w, float h, float angle, float reach)
        {
            float xMin = float.MaxValue, xMax = float.MinValue, yMin = float.MaxValue, yMax = float.MinValue;
            for (int corner = 0; corner < 4; corner++)
            {
                var p = centre + Turn(new Vector2((corner & 1) == 0 ? -w / 2f : w / 2f, corner < 2 ? -h / 2f : h / 2f), angle);
                xMin = Mathf.Min(xMin, p.x);
                xMax = Mathf.Max(xMax, p.x);
                yMin = Mathf.Min(yMin, p.y);
                yMax = Mathf.Max(yMax, p.y);
            }
            return Rect.MinMaxRect(xMin - 6f, yMin - 6f, xMax + 6f, yMax + reach);
        }

        // A screen offset (y down) turned as GUIUtility.RotateAroundPivot turns the picture.
        private static Vector2 Turn(Vector2 offset, float angle)
        {
            float r = angle * Mathf.Deg2Rad, c = Mathf.Cos(r), s = Mathf.Sin(r);
            return new Vector2(offset.x * c - offset.y * s, offset.x * s + offset.y * c);
        }

        private void Forget(int index)
        {
            if (lines[index].Letters) Destroy(lines[index].Letters);
            lines.RemoveAt(index);
        }

        // A few runs of blood, each from the foot of a stroke of a character, straight down the screen.
        private static void Bleed(Line line)
        {
            int w = line.Letters.width, h = line.Letters.height;
            int chars = line.Edges.Length;
            var tried = new HashSet<int>();
            for (int attempt = 0; attempt < 12 && line.Bleeding.Count < Mathf.Min(Runs, chars); attempt++)
            {
                int index = Random.Range(0, chars);
                if (!tried.Add(index) && attempt < 8) continue;
                float left = line.Pad + (index == 0 ? 0f : line.Edges[index - 1]), right = line.Pad + line.Edges[index];
                int x = Mathf.Clamp(Mathf.RoundToInt(Mathf.Lerp(left, right, Random.Range(.25f, .75f))), 0, w - 1);
                int foot = line.Feet[x];
                if (foot < 0) continue;
                var offset = new Vector2(x - w / 2f, h / 2f - foot);   // the texture's y goes up, the screen's down
                float px = line.Px;
                line.Bleeding.Add(new Run
                {
                    From = line.Centre + Turn(offset, line.Angle),
                    Long = px * Random.Range(.6f, 1.6f),
                    Width = Mathf.Max(2f, px * .07f),
                    Start = index * line.Each + .2f + Random.Range(0f, .3f),
                });
                var run = line.Bleeding[line.Bleeding.Count - 1];
                run.DropAt = run.Start + RunGrows + Random.Range(.1f, .7f);
            }
        }

        // The letters, baked: drawn white into a render texture with the font's own material, read back, then coloured.
        private static Line Bake(string words, int px)
        {
            if (!font)
            {
                var holder = Resources.Load<GameTextFont>(FontResource);
                fallback = GameText.UiFont;
                font = holder && holder.font ? holder.font : fallback;
            }
            if (!font) return null;
            string mine = "", others = "";
            foreach (char c in words)
            {
                if (char.IsWhiteSpace(c)) continue;
                if (font.HasCharacter(c)) mine += c;
                else if (fallback && fallback.HasCharacter(c)) others += c;
            }
            font.RequestCharactersInTexture(mine, px);
            if (fallback && others.Length > 0) fallback.RequestCharactersInTexture(others, px);

            var glyphs = new List<Glyph>();
            var edges = new float[words.Length];
            float x = 0f;
            int top = int.MinValue, bottom = int.MaxValue;
            for (int i = 0; i < words.Length; i++)
            {
                char c = words[i];
                Font from = font.HasCharacter(c) ? font : fallback && fallback.HasCharacter(c) ? fallback : null;
                if (char.IsWhiteSpace(c) || !from || !from.GetCharacterInfo(c, out var info, px))
                {
                    x += px * .35f;
                    edges[i] = x;
                    continue;
                }
                glyphs.Add(new Glyph { Info = info, From = from, X = x });
                top = Mathf.Max(top, info.maxY);
                bottom = Mathf.Min(bottom, info.minY);
                x += info.advance;
                edges[i] = x;
            }
            if (glyphs.Count == 0) return null;
            int pad = Mathf.CeilToInt(px * .3f);
            int w = Mathf.CeilToInt(x) + pad * 2, h = top - bottom + pad * 2;
            float baseline = pad - bottom;

            var target = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var before = RenderTexture.active;
            RenderTexture.active = target;
            GL.Clear(true, true, Color.clear);
            GL.PushMatrix();
            GL.LoadPixelMatrix(0, w, 0, h);
            var groups = new List<Font> { font };
            if (fallback && fallback != font) groups.Add(fallback);
            foreach (var group in groups)
            {
                bool any = false;
                foreach (var g in glyphs) if (g.From == group) any = true;
                if (!any) continue;
                group.material.SetPass(0);
                GL.Begin(GL.QUADS);
                GL.Color(Color.white);
                foreach (var g in glyphs)
                {
                    if (g.From != group) continue;
                    var i = g.Info;
                    float left = pad + g.X + i.minX, right = pad + g.X + i.maxX, low = baseline + i.minY, high = baseline + i.maxY;
                    GL.TexCoord(i.uvBottomLeft);
                    GL.Vertex3(left, low, 0f);
                    GL.TexCoord(i.uvTopLeft);
                    GL.Vertex3(left, high, 0f);
                    GL.TexCoord(i.uvTopRight);
                    GL.Vertex3(right, high, 0f);
                    GL.TexCoord(i.uvBottomRight);
                    GL.Vertex3(right, low, 0f);
                }
                GL.End();
            }
            GL.PopMatrix();
            var read = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
            read.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(target);
            var ink = read.GetPixels32();
            Destroy(read);

            var mask = new float[w * h];
            for (int k = 0; k < mask.Length; k++) mask[k] = ink[k].r / 255f;
            var letters = new Texture2D(w, h, TextureFormat.RGBA32, false, false)
            {
                name = "LastWords", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave
            };
            int inked = Colour(mask, w, h, px, letters, out var feet);
            int count = words.Length;
            return new Line
            {
                Letters = letters, Pad = pad, Inked = inked, Px = px, Edges = edges, Feet = feet,
                Each = Mathf.Min(WriteEach, WriteMost / Mathf.Max(1, count)),
            };
        }

        // Blood out of the white letters: rough edges a little inside the strokes (thinner), a wet body of uneven red,
        // darker where it pools at the foot of a stroke, a gloss on the edges facing the light (up and to the left), a
        // thin dark rim, and a soft shadow under it all so it reads on a black wall and a lit one.
        // Each column's lowest inked row comes back in `feet` (the texture is not kept readable).
        private static int Colour(float[] mask, int w, int h, int px, Texture2D into, out int[] feet)
        {
            feet = new int[w];
            for (int x = 0; x < w; x++) feet[x] = -1;
            var soft = Blur(mask, w, h, 1);
            var wide = Blur(mask, w, h, Mathf.Max(1, px / 24));
            var shadow = Blur(Blur(mask, w, h, Mathf.Max(2, px / 9)), w, h, Mathf.Max(2, px / 9));
            float seedX = Random.Range(0f, 500f), seedY = Random.Range(0f, 500f);
            float grain = 1f / Mathf.Max(4f, px * .2f), mottle = 1f / Mathf.Max(6f, px * .45f);
            var body = new float[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int k = y * w + x;
                    float rough = (Noise((x + seedX) * grain, (y + seedY) * grain) - .5f) * .34f;
                    body[k] = Mathf.Clamp01((soft[k] - .56f + rough) * 3.2f + .5f);
                }
            var pixels = new Color32[w * h];
            var deep = new Color(.30f, .005f, .015f);
            var wet = new Color(.72f, .03f, .05f);
            var rimColour = new Color(.13f, .0f, .01f);
            var light = new Vector2(-.6f, .8f);
            int inked = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int k = y * w + x;
                    float m = body[k];
                    float around = Mathf.Max(Mathf.Max(At(body, w, h, x - 1, y), At(body, w, h, x + 1, y)),
                        Mathf.Max(At(body, w, h, x, y - 1), At(body, w, h, x, y + 1)));
                    float rim = Mathf.Clamp01(around - m) * .9f;
                    var grad = new Vector2(At(wide, w, h, x + 1, y) - At(wide, w, h, x - 1, y), At(wide, w, h, x, y + 1) - At(wide, w, h, x, y - 1));
                    float gloss = 0f, pool = 0f;
                    if (grad.sqrMagnitude > 1e-5f)
                    {
                        var n = grad.normalized;
                        float edge = 4f * wide[k] * (1f - wide[k]);
                        gloss = Mathf.Pow(Mathf.Clamp01(Vector2.Dot(-n, light)), 3f) * edge;
                        pool = Mathf.Clamp01(n.y) * edge;     // the mask grows upwards: the foot of a stroke
                    }
                    float tone = Noise((x + seedY) * mottle, (y + seedX) * mottle);
                    var colour = Color.Lerp(deep, wet, Mathf.Clamp01(.3f + .7f * tone - .45f * pool));
                    colour += new Color(1f, .55f, .55f) * (gloss * .55f);
                    // Under it all the shadow, then the rim, then the body (straight alpha, one over another).
                    float a = shadow[k] * .55f;
                    var c = Color.black;
                    Over(ref c, ref a, rimColour, rim);
                    Over(ref c, ref a, colour, m);
                    if (m > .5f)
                    {
                        inked++;
                        if (feet[x] < 0) feet[x] = y;
                    }
                    pixels[k] = new Color(c.r, c.g, c.b, a);
                }
            into.SetPixels32(pixels);
            into.Apply(false, true);
            return inked;
        }

        private static void Over(ref Color under, ref float underAlpha, Color top, float topAlpha)
        {
            float a = topAlpha + underAlpha * (1f - topAlpha);
            if (a <= 1e-4f) return;
            under = (top * topAlpha + under * underAlpha * (1f - topAlpha)) / a;
            underAlpha = a;
        }

        private static float At(float[] values, int w, int h, int x, int y) =>
            x < 0 || y < 0 || x >= w || y >= h ? 0f : values[y * w + x];

        // A box blur of the given radius, across then down.
        private static float[] Blur(float[] source, int w, int h, int radius)
        {
            var across = new float[source.Length];
            var down = new float[source.Length];
            float span = radius * 2 + 1;
            for (int y = 0; y < h; y++)
            {
                float sum = 0f;
                for (int x = -radius; x <= radius; x++) sum += At(source, w, h, x, y);
                for (int x = 0; x < w; x++)
                {
                    across[y * w + x] = sum / span;
                    sum += At(source, w, h, x + radius + 1, y) - At(source, w, h, x - radius, y);
                }
            }
            for (int x = 0; x < w; x++)
            {
                float sum = 0f;
                for (int y = -radius; y <= radius; y++) sum += At(across, w, h, x, y);
                for (int y = 0; y < h; y++)
                {
                    down[y * w + x] = sum / span;
                    sum += At(across, w, h, x, y + radius + 1) - At(across, w, h, x, y - radius);
                }
            }
            return down;
        }

        // Smooth value noise, 0–1.
        private static float Noise(float x, float y)
        {
            int xi = Mathf.FloorToInt(x), yi = Mathf.FloorToInt(y);
            float fx = x - xi, fy = y - yi;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            float a = Hash(xi, yi), b = Hash(xi + 1, yi), c = Hash(xi, yi + 1), d = Hash(xi + 1, yi + 1);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        private static float Hash(int x, int y)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263);
                h = (h ^ (h >> 13)) * 1274126177u;
                return ((h ^ (h >> 16)) & 0xffffff) / 16777215f;
            }
        }

        private void OnGUI()
        {
            if (lines.Count == 0 || Event.current.type != EventType.Repaint) return;
            float now = Time.unscaledTime;
            for (int i = lines.Count - 1; i >= 0; i--)
                if (now - lines[i].Born >= Life) Forget(i);
            if (lines.Count == 0 || GameMenu.Open) return;
            GUI.depth = -1010;
            Textures();
            var matrix = GUI.matrix;
            var tint = GUI.color;
            foreach (var line in lines)
            {
                float age = now - line.Born;
                float alpha = age < FadeFrom ? 1f : 1f - Mathf.SmoothStep(0f, 1f, (age - FadeFrom) / (Life - FadeFrom));
                float dry = Mathf.Lerp(1f, .55f, Mathf.SmoothStep(0f, 1f, (age - DryFrom) / (FadeFrom + .4f - DryFrom)));
                var colour = new Color(dry, dry, dry, alpha);
                DrawLetters(line, age, colour);
                GUI.matrix = matrix;
                DrawRuns(line, age, colour);
            }
            GUI.matrix = matrix;
            GUI.color = tint;
        }

        // Written a character at a time: those done whole, the one being written coming in.
        private static void DrawLetters(Line line, float age, Color colour)
        {
            var tex = line.Letters;
            float w = tex.width, h = tex.height;
            var rect = new Rect(line.Centre.x - w / 2f, line.Centre.y - h / 2f, w, h);
            GUIUtility.RotateAroundPivot(line.Angle, line.Centre);
            int count = line.Edges.Length;
            int done = Mathf.Min(count, Mathf.FloorToInt(age / line.Each));
            if (done >= count)
            {
                GUI.color = colour;
                GUI.DrawTexture(rect, tex);
                return;
            }
            float shown = done == 0 ? 0f : line.Pad + line.Edges[done - 1];
            float next = done == count - 1 ? w : line.Pad + line.Edges[done];
            if (shown > 0f)
            {
                GUI.color = colour;
                GUI.DrawTextureWithTexCoords(new Rect(rect.x, rect.y, shown, h), tex, new Rect(0f, 0f, shown / w, 1f));
            }
            float coming = Mathf.SmoothStep(0f, 1f, (age - done * line.Each) / line.Each);
            GUI.color = new Color(colour.r, colour.g, colour.b, colour.a * coming);
            GUI.DrawTextureWithTexCoords(new Rect(rect.x + shown, rect.y, next - shown, h), tex, new Rect(shown / w, 0f, (next - shown) / w, 1f));
        }

        // The runs, straight down the screen whatever the tilt, a bead at each tip, then the drop that falls from it.
        private static void DrawRuns(Line line, float age, Color colour)
        {
            GUI.color = colour;
            foreach (var run in line.Bleeding)
            {
                if (age < run.Start) continue;
                float t = Mathf.Clamp01((age - run.Start) / RunGrows);
                float length = run.Long * (1f - (1f - t) * (1f - t) * (1f - t));
                float top = run.From.y - run.Width;
                GUI.DrawTexture(new Rect(run.From.x - run.Width / 2f, top, run.Width, length + run.Width), runTexture);
                float bead = run.Width * Mathf.Lerp(1.2f, 1.9f, t);
                GUI.DrawTexture(new Rect(run.From.x - bead / 2f, top + length + run.Width - bead * .55f, bead, bead * 1.1f), dropTexture);
                float falling = age - run.DropAt;
                if (falling < 0f || falling > DropFalls) continue;
                float drop = run.Width * 1.5f, fall = .5f * Screen.height * 1.2f * falling * falling;
                GUI.color = new Color(colour.r, colour.g, colour.b, colour.a * (1f - Mathf.SmoothStep(.6f, 1f, falling / DropFalls)));
                GUI.DrawTexture(new Rect(run.From.x - drop / 2f, top + length + run.Width + fall, drop, drop * 1.2f), dropTexture);
                GUI.color = colour;
            }
        }

        // The run's strip (soft sides, darker at the top) and the round drop with its glint, made once.
        private static void Textures()
        {
            if (runTexture && dropTexture) return;
            runTexture = new Texture2D(16, 64, TextureFormat.RGBA32, false)
            {
                name = "LastWordsRun", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave
            };
            var strip = new Color32[16 * 64];
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 16; x++)
                {
                    float u = (x + .5f) / 16f, v = (y + .5f) / 64f;
                    float side = Mathf.SmoothStep(0f, .35f, u) * Mathf.SmoothStep(1f, .65f, u);
                    var c = Color.Lerp(new Color(.62f, .03f, .05f), new Color(.36f, .01f, .02f), v);
                    c += new Color(1f, .55f, .55f) * (.18f * Mathf.Clamp01(1f - Mathf.Abs(u - .36f) * 8f));
                    c.a = side;
                    strip[y * 16 + x] = c;
                }
            runTexture.SetPixels32(strip);
            runTexture.Apply(false, true);
            dropTexture = new Texture2D(32, 32, TextureFormat.RGBA32, false)
            {
                name = "LastWordsDrop", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave
            };
            var round = new Color32[32 * 32];
            for (int y = 0; y < 32; y++)
                for (int x = 0; x < 32; x++)
                {
                    float u = (x + .5f) / 16f - 1f, v = (y + .5f) / 16f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    var c = Color.Lerp(new Color(.6f, .03f, .05f), new Color(.28f, .005f, .015f), Mathf.Clamp01(r));
                    float glint = 1f - Mathf.SmoothStep(0f, .3f, Vector2.Distance(new Vector2(u, v), new Vector2(-.3f, .35f)));
                    c += new Color(1f, .6f, .6f) * (.6f * glint);
                    c.a = 1f - Mathf.SmoothStep(.8f, 1f, r);
                    round[y * 32 + x] = c;
                }
            dropTexture.SetPixels32(round);
            dropTexture.Apply(false, true);
        }

        private void OnDestroy()
        {
            foreach (var line in lines) if (line.Letters) Destroy(line.Letters);
            lines.Clear();
            if (current == this) current = null;
        }
    }

    // Where one of the dead types their last words (SpectatorView: Enter opens it, Enter sends, Esc puts it away). A
    // text field of the menus' kind (UI Toolkit, which takes Chinese through the input method), low in the picture.
    internal sealed class LastWordsBox : MonoBehaviour
    {
        private const string ThemeResource = "HakoMenuTheme";

        private static LastWordsBox current;
        private LocalSession session;
        private UIDocument document;
        private TextField field;
        private Label hint;
        private bool open;
        private float composedAt = -10f;
        private int closedFrame = -10, openedFrame = -10;

        // A line is being typed (and the frame its Enter or Esc put the box away): the spectator's keys, the talk key
        // and Esc's pause menu wait.
        internal static bool Typing => current && (current.open || Time.frameCount - current.closedFrame <= 1);

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // RunLocalNetwork.ps1 -Dead -Typed: the box as the Windows keyboard left it.
        internal static bool TestOpen => current && current.open;
        internal static string TestText => current && current.field != null ? current.field.value : null;
        // The field inside the screen, where a player sees it (the box once sat above the top of the screen).
        internal static string TestWhere => current && current.field != null && current.field.panel != null
            ? current.field.worldBound + " on " + current.field.panel.visualTree.layout : "no panel";
        internal static bool TestOnScreen
        {
            get
            {
                if (!current || current.field == null || current.field.panel == null) return false;
                var screen = current.field.panel.visualTree.layout;
                var at = current.field.worldBound;
                return at.width > 1 && at.height > 1 && at.xMin >= screen.xMin && at.yMin >= screen.yMin &&
                       at.xMax <= screen.xMax && at.yMax <= screen.yMax;
            }
        }
        // What the box went through, frame by frame: opened, shut, each key and value, the input method's words.
        internal static readonly List<string> TestTrace = new List<string>();
#endif

        [System.Diagnostics.Conditional("UNITY_EDITOR"), System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
        private static void Trace(string what)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            TestTrace.Add(Time.frameCount + " " + Time.unscaledTime.ToString("0.000") + " " + what);
#endif
        }

        internal static void Open(LocalSession session)
        {
            if (Application.isBatchMode || !session) return;
            if (!current)
            {
                var holder = new GameObject("LastWordsBox");
                holder.SetActive(false);
                current = holder.AddComponent<LastWordsBox>();
                current.document = holder.AddComponent<UIDocument>();
                current.document.panelSettings = Panel();   // before the document wakes, as GameMenu.Create does
                holder.SetActive(true);
                current.Build();
            }
            current.session = session;
            current.Show(true);
        }

        internal static void Close()
        {
            if (current) current.Show(false);
        }

        private static PanelSettings Panel()
        {
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.name = "LastWordsPanel";
            settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>(ThemeResource);
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(1920, 1080);
            settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            settings.match = 1f;
            settings.sortingOrder = 90;   // under the menus (GameMenu: 100)
            return settings;
        }

        private void Build()
        {
            var root = document.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            // A layer of its own over the whole screen, as the menus have (.hako-root). The document's root has no
            // height of its own: a box set from its bottom sat above the top of the screen, unseen but taking the keys
            // (the user, 2026-12-06: “聊天框也没有”).
            var layer = new VisualElement { pickingMode = PickingMode.Ignore };
            layer.style.position = Position.Absolute;
            layer.style.left = 0;
            layer.style.top = 0;
            layer.style.right = 0;
            layer.style.bottom = 0;
            root.Add(layer);
            var font = GameText.UiFont;
            var box = new VisualElement { pickingMode = PickingMode.Ignore };
            box.style.position = Position.Absolute;
            box.style.left = 0;
            box.style.right = 0;
            box.style.bottom = 270;
            box.style.alignItems = Align.Center;
            layer.Add(box);

            hint = new Label();
            hint.style.color = new Color(.91f, .88f, .82f, .7f);
            hint.style.fontSize = 22;
            hint.style.marginBottom = 8;
            if (font) hint.style.unityFontDefinition = FontDefinition.FromFont(font);
            box.Add(hint);

            field = new TextField { maxLength = LocalSession.LastWordsChars };
            field.style.width = 900;
            field.style.fontSize = 36;
            if (font) field.style.unityFontDefinition = FontDefinition.FromFont(font);
            var input = field.Q(className: TextField.inputUssClassName);
            if (input != null)
            {
                input.style.backgroundColor = new Color(0f, 0f, 0f, .55f);
                input.style.color = new Color(.78f, .1f, .09f);
                input.style.borderTopWidth = input.style.borderBottomWidth = input.style.borderLeftWidth = input.style.borderRightWidth = 1;
                var edge = new Color(.58f, .02f, .03f, .8f);
                input.style.borderTopColor = input.style.borderBottomColor = input.style.borderLeftColor = input.style.borderRightColor = edge;
                if (font) input.style.unityFontDefinition = FontDefinition.FromFont(font);
            }
            field.RegisterCallback<KeyDownEvent>(OnKey, TrickleDown.TrickleDown);
            field.RegisterValueChangedCallback(change => Trace("value \"" + change.newValue + "\""));
            box.Add(field);
            if (Keyboard.current != null) Keyboard.current.onIMECompositionChange += Composing;
            Show(false);
        }

        private void Show(bool on)
        {
            if (open != on) Trace(on ? "box open" : "box shut");
            if (open && !on) closedFrame = Time.frameCount;
            if (!open && on) openedFrame = Time.frameCount;
            open = on;
            if (!document || document.rootVisualElement == null) return;
            document.rootVisualElement.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (Keyboard.current != null) Keyboard.current.SetIMEEnabled(on);
            if (!on)
            {
                field?.Blur();
                return;
            }
            hint.text = GameText.Get("lastWords.hint");
            field.value = "";
            field.schedule.Execute(() => field.Focus());
        }

        // The input method is still putting a word together: its Enter is the word's, not the line's.
        private void Composing(IMECompositionString composition)
        {
            if (composition.Count > 0) composedAt = Time.unscaledTime;
            Trace("input method \"" + composition + "\"");
        }

        private void OnKey(KeyDownEvent key)
        {
            Trace("key " + key.keyCode + " char " + (int)key.character + (open ? "" : " (shut)") + " value \"" + (field != null ? field.value : "") + "\"");
            if (!open) return;
            // The Enter that opened the box reaches the field in the same frame (the test's trace, 2026-12-06: the box
            // opened and shut at once, and nothing could be typed): that Enter, and its newline, are the box's opening.
            if (Time.frameCount - openedFrame <= 1 &&
                (key.keyCode == KeyCode.Return || key.keyCode == KeyCode.KeypadEnter || key.character == (char)10 || key.character == (char)13))
            {
                key.StopPropagation();
                return;
            }
            if (key.keyCode == KeyCode.Escape)
            {
                key.StopPropagation();
                Show(false);
                return;
            }
            if (key.keyCode != KeyCode.Return && key.keyCode != KeyCode.KeypadEnter) return;
            key.StopPropagation();
            if (Time.unscaledTime - composedAt < .15f) return;
            string words = field.value;
            Show(false);
            if (session) session.SayLastWords(words);
        }

        private void Update()
        {
            // Not one of the dead watching any more (the match is over, the view went), or a menu came up.
            if (open && (!session || !session.MayWriteLastWords || GameMenu.Open)) Show(false);
        }

        private void OnDestroy()
        {
            if (Keyboard.current != null) Keyboard.current.onIMECompositionChange -= Composing;
            if (document && document.panelSettings) Destroy(document.panelSettings);
            if (current == this) current = null;
        }
    }
}
