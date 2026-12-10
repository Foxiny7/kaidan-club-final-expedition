using System.Collections.Generic;
using HakoOnna.Art;
using HakoOnna.Localization;
using HakoOnna.Rules;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Rework 7.11, “右边的队友栏” (the user, 2026-12-03): the other explorers down the right edge, a round portrait of
    // each one's face (the user: “改成圆形的头像，不用半身照 主要脸部就可以了”), in seat order, as this explorer knows
    // them (LocalSession.Team.cs).
    //  - A portrait lights while that teammate is within voice range and so would hear you; reached only over the
    //    walkie-talkie (both carry a charged one, and too far apart to be muted), it lights cool 【建议】.
    //  - While they are heard talking, small bars move beside it, cool when it comes over the radio 【建议】.
    //  - The moment 郁子 takes or executes them, it turns over to a black-and-white funeral photo (遗影) and nothing
    //    else: no ribbons, no place written. On every screen at once (the user, 2026-12-04: everyone is told when
    //    someone is caught); until then it turned only for those who had found the body or met someone who had.
    //  - Under each, the character's name and in brackets the name the player typed for the room (the user,
    //    2026-12-04: “游戏内带上游戏ID”; UiText.Explorer).
    //  - Out of the gate: a paper slip “已逃出” across it; gone from the game: “已离线” 【建议】.
    // The portraits are rendered from the explorer models (Hako/Art/队友栏, Resources/Portraits), already cut round.
    public sealed partial class NetworkPlayer
    {
        private const float CardSize = 80f, CardLabel = 26f, CardGap = 16f, CardMargin = 30f;
        // How far a long name (character and player) may run to the left under a card before it is set smaller 【占位】.
        private const float NameWide = 260f;
        private const float FlipSeconds = .7f;
        // The glow is drawn this much (of the portrait's width) beyond it on every side.
        private const float HaloGrow = .15f;
        private static readonly Color RadioTint = new Color(.6f, .8f, 1f);
        private static readonly Dictionary<string, Texture2D> portraits = new Dictionary<string, Texture2D>();
        private static readonly Dictionary<int, Texture2D> circles = new Dictionary<int, Texture2D>();

        private sealed class CardLook
        {
            public float Lit, Cool, Talk, FlipAt = -1f;
            public LocalSession.MateState Shown;
        }

        private readonly Dictionary<ulong, CardLook> cardLooks = new Dictionary<ulong, CardLook>();
        private readonly List<Rect> cardsDrawn = new List<Rect>();

        // TeamWatch: what this explorer sees with.
        internal Camera ViewCamera => playerCamera;

        // Server, LocalSession.Team.cs: the container this explorer is at (-1: none).
        internal int ServerSearchBox => searching;

        // Resources/Portraits/Portrait_<name>(_Mourning). Null when not made yet.
        private static Texture2D Portrait(string name, bool mourning)
        {
            string key = "Portraits/Portrait_" + name + (mourning ? "_Mourning" : "");
            if (portraits.TryGetValue(key, out var picture)) return picture;
            picture = Resources.Load<Texture2D>(key);
            portraits[key] = picture;
            return picture;
        }

        // A white circle to tint: a disc (inner 0), a ring from `inner` (share of the radius) out to the edge, or the
        // soft glow drawn round a portrait (HaloGrow).
        private static Texture2D Circle(float inner, bool halo = false)
        {
            int key = halo ? -1 : Mathf.RoundToInt(inner * 1000f);
            if (circles.TryGetValue(key, out var made) && made) return made;
            const int size = 256;
            float edge = 1f / (1f + HaloGrow * 2f), pixel = 2f / size;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + .5f) / size * 2f - 1f, dy = (y + .5f) / size * 2f - 1f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy), a;
                    if (halo)
                    {
                        float k = Mathf.Clamp01(1f - (r - edge) / (1f - edge));
                        a = r < edge ? 1f : k * k;
                    }
                    else
                    {
                        float outside = Mathf.Clamp01((1f - r) / (pixel * 1.5f));
                        float hole = inner <= 0f ? 1f : Mathf.Clamp01((r - inner) / (pixel * 1.5f));
                        a = outside * hole;
                    }
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
                }
            made = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                name = halo ? "TeamHalo" : "TeamCircle", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };
            made.SetPixels32(pixels);
            made.Apply(true, true);
            circles[key] = made;
            return made;
        }

        private static void Draw(Rect rect, Texture texture, Color colour)
        {
            if (Event.current.type != EventType.Repaint || !texture) return;
            var before = GUI.color;
            GUI.color = colour;
            GUI.DrawTexture(rect, texture, ScaleMode.StretchToFill);
            GUI.color = before;
        }

        private static Rect Inset(Rect rect, float by) => new Rect(rect.x + by, rect.y + by, rect.width - by * 2f, rect.height - by * 2f);

        private void DrawTeammates()
        {
            cardsDrawn.Clear();
            var mates = session.Mates;
            int count = 0;
            foreach (var mate in mates)
                if (mate.Client != MatchId) count++;
            if (count == 0) return;
            float size = HudSkin.Px(CardSize), label = HudSkin.Px(CardLabel), gap = HudSkin.Px(CardGap);
            float height = count * (size + label) + (count - 1) * gap;
            float x = Screen.width - HudSkin.Px(CardMargin) - size, y = Mathf.Max(HudSkin.Px(24), (Screen.height - height) / 2f);
            bool repaint = Event.current.type == EventType.Repaint;
            foreach (var mate in mates)
            {
                if (mate.Client == MatchId) continue;
                var card = new Rect(x, y, size, size);
                cardsDrawn.Add(card);
                DrawMate(card, label, mate, repaint);
                y += size + label + gap;
            }
        }

        private void DrawMate(Rect card, float label, LocalSession.Mate mate, bool repaint)
        {
            if (!cardLooks.TryGetValue(mate.Client, out var look))
                cardLooks[mate.Client] = look = new CardLook { Shown = mate.State };
            string name = mate.Seat >= 0 && mate.Seat < ExplorerVisual.Names.Length ? ExplorerVisual.Names[mate.Seat] : ExplorerVisual.Names[0];
            var state = mate.State;

            // What lights it: within voice range of this one's mouth (the server's rule for passing a voice on), or the
            // two radios. Dead and not found, the pawn is gone and nothing lights it.
            bool hears = false, radio = false, talkRadio = false;
            float talk = 0f;
            if (state == LocalSession.MateState.Alive)
            {
                var pawn = session.PawnOf((long)mate.Client);
                if (pawn && pawn.IsSpawned && !pawn.Taken)
                {
                    float distance = Vector3.Distance(Mouth, pawn.Head);
                    hears = distance <= config.voiceRange;
                    radio = !hears && CarriesRadio && RadioLeft > 0f && pawn.RadioReady && distance > config.radioMuteRange;
                }
                if (session.Voice) talk = session.Voice.Hearing(mate.Client, out talkRadio);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                // TeamShots: nobody else is in the solo test.
                if (ShotLooks.TryGetValue(mate.Client, out var forced))
                {
                    hears = forced.hears;
                    radio = forced.radio;
                    talk = forced.talk;
                    talkRadio = forced.talkRadio;
                }
#endif
            }
            if (repaint)
            {
                float dt = Time.unscaledDeltaTime;
                look.Lit = Mathf.MoveTowards(look.Lit, hears ? 1f : 0f, dt * 4f);
                look.Cool = Mathf.MoveTowards(look.Cool, radio ? 1f : 0f, dt * 4f);
                look.Talk = Mathf.Lerp(look.Talk, Mathf.Clamp01(talk * 7f), 1f - Mathf.Exp(-dt * 16f));
                if (state != look.Shown)
                {
                    // Found dead: it turns over, with a low note 【建议】.
                    if (state == LocalSession.MateState.Dead)
                    {
                        look.FlipAt = Time.unscaledTime;
                        UiSound.Play(UiSound.Cue.Denied);
                    }
                    look.Shown = state;
                }
            }

            bool dead = state == LocalSession.MateState.Dead;
            float flip = look.FlipAt < 0f ? 1f : Mathf.Clamp01((Time.unscaledTime - look.FlipAt) / FlipSeconds);
            bool back = dead && flip >= .5f;
            // Turning over: it narrows to an edge and opens again on its back.
            float squeeze = dead && flip < 1f ? Mathf.Max(.02f, Mathf.Abs(Mathf.Cos(flip * Mathf.PI))) : 1f;
            var face = new Rect(card.center.x - card.width * squeeze / 2f, card.y, card.width * squeeze, card.height);
            var picture = Portrait(name, back);
            float lit = Mathf.Max(look.Lit, look.Cool);

            if (back)
            {
                // The funeral photo: black-and-white, in a black ring (a pale hairline round it, or the black is lost on
                // a dark screen).
                Draw(face, Circle(0f), new Color(0f, 0f, 0f, .96f));
                Draw(face, Circle(.965f), HudSkin.Faded(HudSkin.Paper, .42f));
                var inner = Inset(face, face.width * .085f);
                Picture(inner, picture, new Color(.94f, .94f, .94f, 1f), name);
                Draw(inner, Circle(.97f), HudSkin.Faded(HudSkin.Paper, .14f));
            }
            else
            {
                // Away (the connection lost, the seat held): as dim as one who left, under its own slip.
                bool away = state == LocalSession.MateState.Away;
                float bright = state == LocalSession.MateState.Escaped ? .72f : state == LocalSession.MateState.Left || away ? .35f :
                    Mathf.Lerp(.5f, 1f, lit);
                var tint = Color.Lerp(Color.white, new Color(.8f, .9f, 1f), look.Cool * (1f - look.Lit));
                var edge = Color.Lerp(HudSkin.Faded(HudSkin.Paper, .24f), HudSkin.Faded(HudSkin.Paper, .95f), look.Lit);
                edge = Color.Lerp(edge, HudSkin.Faded(RadioTint, .9f), look.Cool * (1f - look.Lit));
                // Lit: a soft glow round it.
                if (lit > .01f)
                {
                    float grow = face.width * HaloGrow;
                    Draw(new Rect(face.x - grow, face.y - grow, face.width + grow * 2f, face.height + grow * 2f), Circle(0f, true),
                        HudSkin.Faded(edge, .4f * lit));
                }
                Draw(face, Circle(0f), HudSkin.Faded(HudSkin.Ink, .85f));
                Picture(Inset(face, face.width * .03f), picture, new Color(tint.r * bright, tint.g * bright, tint.b * bright, 1f), name);
                Draw(face, Circle(Mathf.Lerp(.955f, .93f, lit)), edge);
                if (look.Talk > .02f && squeeze > .9f) Talking(card, look.Talk, talkRadio);
                if (state == LocalSession.MateState.Escaped) Slip(face, GameText.Get("hud.mateEscaped"), 1f);
                else if (state == LocalSession.MateState.Left) Slip(face, GameText.Get("hud.mateLeft"), .8f);
                else if (away)
                {
                    // 连接中断, and over it the seconds their seat is still held (LocalSession.Rejoin.cs).
                    Slip(face, GameText.Get("hud.mateAway"), .9f);
                    int left = Mathf.Max(0, Mathf.CeilToInt(mate.AwayUntil - Time.unscaledTime));
                    HudSkin.TextFit(new Rect(face.x, face.y + face.height * .14f, face.width, HudSkin.Px(24)),
                        GameText.Get("hud.mateAwayLeft", left), 17f, HudSkin.Faded(HudSkin.Paper, .9f));
                }
            }

            // Their health (2026-12-09), a thin line along the foot of the portrait: red when low. Not on her screen, which
            // is never told it (LocalSession.Team.cs).
            if (!back && mate.Health >= 0 && (state == LocalSession.MateState.Alive || state == LocalSession.MateState.Away))
            {
                var line = new Rect(card.x + card.width * .14f, card.yMax - HudSkin.Px(1), card.width * .72f, HudSkin.Px(4));
                bool low = mate.Health < config.lowHealth;
                HudSkin.Bar(line, HudSkin.Faded(Color.black, .7f));
                HudSkin.Bar(new Rect(line.x, line.y, line.width * Mathf.Clamp01(mate.Health / (float)MatchRules.MaxHealth), line.height),
                    low ? HudSkin.Red : HudSkin.Faded(HudSkin.Paper, .85f));
            }

            // The character and, in brackets, the player (the user, 2026-12-04: “游戏内带上游戏ID”). Centred under the
            // portrait while it fits there; a longer one runs out to the left from the card's right side 【建议】, and
            // only past NameWide is it set smaller.
            string shown = UiText.Explorer(System.Array.IndexOf(ExplorerVisual.Names, name), mate.Name);
            var under = new Rect(card.x - HudSkin.Px(14), card.yMax + HudSkin.Px(3), card.width + HudSkin.Px(28), label - HudSkin.Px(4));
            var ink = HudSkin.Faded(HudSkin.Paper, dead ? .5f : state == LocalSession.MateState.Alive ? Mathf.Lerp(.62f, 1f, lit) : .55f);
            if (HudSkin.Size(shown, 17f).x <= under.width) HudSkin.TextFit(under, shown, 17f, ink);
            else
                HudSkin.TextFit(new Rect(under.xMax - HudSkin.Px(NameWide), under.y, HudSkin.Px(NameWide), under.height), shown, 17f, ink,
                    TextAnchor.MiddleRight);
        }

        // The round portrait; the initial on a dark disc when there is none.
        private static void Picture(Rect rect, Texture2D picture, Color colour, string name)
        {
            if (!picture)
            {
                Draw(rect, Circle(0f), HudSkin.Faded(HudSkin.Ink, .95f));
                HudSkin.Text(rect, name.Substring(0, 1), 32f, HudSkin.Faded(HudSkin.Paper, colour.r));
                return;
            }
            Draw(rect, picture, colour);
        }

        // Five small bars to the left of the portrait, growing up and down from its middle with the voice.
        private static void Talking(Rect card, float level, bool overRadio)
        {
            var colour = overRadio ? RadioTint : HudSkin.Paper;
            float wide = HudSkin.Px(4), gap = HudSkin.Px(3), most = HudSkin.Px(26);
            float x = card.x - HudSkin.Px(12) - (wide * 5f + gap * 4f), middle = card.center.y;
            for (int i = 0; i < 5; i++)
            {
                float shape = i == 2 ? 1f : i == 1 || i == 3 ? .78f : .5f;
                float wobble = Mathf.PerlinNoise(Time.unscaledTime * 9f, i * 1.7f + .3f);
                float tall = Mathf.Max(HudSkin.Px(3), most * level * shape * Mathf.Lerp(.35f, 1f, wobble));
                HudSkin.Bar(new Rect(x + i * (wide + gap), middle - tall / 2f, wide, tall), HudSkin.Faded(colour, .92f));
            }
        }

        // A strip of paper stuck across the portrait, a little askew. Only the paper turns:
        // turned IMGUI text comes out jagged at this size, so the words stay level.
        private static void Slip(Rect face, string words, float alpha)
        {
            // The words as big as the name under the card, printed without the HUD's shadow (it doubled the strokes).
            var strip = new Rect(face.x - HudSkin.Px(7), face.center.y + HudSkin.Px(2), face.width + HudSkin.Px(14), HudSkin.Px(27));
            var before = GUI.matrix;
            GUIUtility.RotateAroundPivot(-2.5f, strip.center);
            HudSkin.Bar(strip, HudSkin.Faded(HudSkin.Paper, .93f * alpha));
            GUI.matrix = before;
            HudSkin.Printed(strip, words, 17f, HudSkin.Faded(HudSkin.Ink, alpha));
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // TeamShots: how each portrait is lit, set by hand (nobody else is in the solo test).
        internal readonly Dictionary<ulong, (bool hears, bool radio, float talk, bool talkRadio)> ShotLooks =
            new Dictionary<ulong, (bool, bool, float, bool)>();
        internal IReadOnlyList<Rect> ShotCards => cardsDrawn;
        // How far the talk bars reach left of a card (Talking).
        internal static float ShotTalkReach => HudSkin.Px(12) + HudSkin.Px(4) * 5f + HudSkin.Px(3) * 4f;
        internal bool ShotTurned(ulong client) => cardLooks.TryGetValue(client, out var look) && look.FlipAt >= 0f;
#endif
    }
}
