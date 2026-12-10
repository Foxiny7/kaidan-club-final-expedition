using System.Collections;
using System.Collections.Generic;
using HakoOnna.Localization;
using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Rework 2.5: the yamabushi's body in the Genkan. No search view on him (the user, 2026-12-03: “山伏就不用触发
    // 探索界面了，直接爆东西出来在地上，不要和他的尸体重合”): E on him throws what lies on him out onto the floor around
    // him at once, the first time only, where it is picked up like anything dropped. It is heard like a container opening.
    // Once he is emptied, looking at him reads his notes in the middle of the screen; they are only intel.
    public sealed partial class NetworkPlayer
    {
        // How long a thing is in the air, and how far apart they leave his lap.
        private const float SpillFlight = .42f, SpillStagger = .09f;

        private bool aimedCorpse, readingCorpse;

        private static bool IsCorpse(int id) => MatchRules.IsCorpse(id);

        // The body is what the aim stops on, within reach.
        private bool AimsAtCorpse(Vector3 direction)
        {
            var corpse = session.Corpse;
            if (corpse == null) return false;
            var eye = AimEye;
            return SightRay(eye, direction, out var hit, config.SearchReach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) &&
                hit.collider == corpse.Collider;
        }

        // Owner, every frame (NetworkPlayer.Search.cs): on him before he is emptied, E goes through him; after, his
        // notes are read while he is looked at.
        private void AimCorpse(bool may, Vector3 direction)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            // The shot tools: still only when the aim stops on him, but with another window in front as well.
            if (ShotAimUnfocused) may = true;
#endif
            bool onHim = may && AimsAtCorpse(direction);
            aimedCorpse = onHim && !session.CorpseEmptied;
            readingCorpse = onHim && session.CorpseEmptied;
        }

        // Still at the container or the body: the aim from the eye stops on it.
        private bool AimsAtSearched(int id, Vector3 direction) => IsCorpse(id) ? AimsAtCorpse(direction) : LookTarget(direction) == id;

        private Transform SearchStand(int id) =>
            IsCorpse(id) ? session.Corpse.Stand : session.Containers[id].transform.parent.Find("InteractPoint");

        private Collider SearchCollider(int id) =>
            IsCorpse(id) ? session.Corpse.Collider : session.Containers[id].GetComponentInChildren<Collider>();

        private Transform[] SearchPlaces(int id) => IsCorpse(id) ? session.Corpse.Places : session.Containers[id].ItemSlots;

        // Owner, E on him.
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void SpillCorpseRpc(Vector3 direction)
        {
            var body = session.Corpse;
            if (body == null || searching >= 0 || !float.IsFinite(direction.sqrMagnitude) ||
                Mathf.Abs(direction.sqrMagnitude - 1) > .01f || !AimsAtCorpse(direction))
                return;
            var items = session.Rules.SpillCorpse(PlayerId);
            if (items.Length == 0)
            {
                // Nothing was put on him (the quick tests): he is still gone through, for everyone.
                if (session.Rules.CorpseSpilled && !session.CorpseEmptied) CorpseSpilledRpc(System.Array.Empty<ulong>(), body.Focus.position);
                return;
            }
            // 【建议】 As loud as a container opening.
            session.Hear(body.Focus.position, session.Rules.Hunt.ContainerEnergy, this);
            var spots = session.SpillSpots(items.Length);
            var ids = new ulong[items.Length];
            for (int i = 0; i < items.Length; i++)
            {
                // Short of free floor (an explorer crowding him), the rest land where the searcher stands.
                var at = i < spots.Count ? spots[i] : body.Stand.position;
                var item = Instantiate(session.GroundPrefab, at + Vector3.up * GroundItem.DropHeight,
                    Quaternion.Euler(0f, Random.Range(0f, 360f), 0f)).GetComponent<GroundItem>();
                item.DroppedKind = items[i];
                item.NetworkObject.Spawn();
                ids[i] = item.NetworkObjectId;
            }
            CorpseSpilledRpc(ids, body.Focus.position);
        }

        // Everyone: he is emptied, and the things fly from his lap to where they lie, each heard as it lands.
        [Rpc(SendTo.Everyone)]
        private void CorpseSpilledRpc(ulong[] ids, Vector3 from)
        {
            session.CorpseEmptied = true;
            for (int i = 0; i < ids.Length; i++)
                session.StartCoroutine(FlyOffCorpse(ids[i], from, i * SpillStagger));
        }

        private IEnumerator FlyOffCorpse(ulong id, Vector3 from, float delay)
        {
            // The thing's spawn may come a moment after this message.
            NetworkObject thing = null;
            float giveUp = Time.unscaledTime + 2f;
            while (Time.unscaledTime < giveUp &&
                   !(NetworkManager.Singleton && NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(id, out thing)))
                yield return null;
            if (!thing || !thing.TryGetComponent<GroundItem>(out var ground)) yield break;
            var art = thing.transform.Find("Art");
            if (!art) yield break;
            var rest = art.localPosition;
            var restTurn = art.localRotation;
            var tumble = Quaternion.Euler(Random.Range(-160f, 160f), Random.Range(-180f, 180f), Random.Range(-160f, 160f));
            float clock = -delay;
            while (clock < SpillFlight)
            {
                if (!art) yield break;   // picked up already
                float k = Mathf.Clamp01(clock / SpillFlight);
                var end = art.parent.TransformPoint(rest);
                // A low throw: up a little, out and down onto the floor.
                art.position = Vector3.Lerp(from, end, k) + Vector3.up * (k * (1f - k));
                art.localRotation = Quaternion.Slerp(tumble, restTurn, Mathf.SmoothStep(0f, 1f, k));
                clock += Time.deltaTime;
                yield return null;
            }
            if (!art) yield break;
            art.localPosition = rest;
            art.localRotation = restTurn;
            var landed = art.position;
            ItemFoley.At(landed, "Foley/Drop_" + DropSound(ground.Kind.Value) + "_" + DropFloor(landed), .75f,
                pitch: Random.Range(.95f, 1.05f));
        }

        // The prompt on him; his notes once he is emptied. False: not looking at him.
        private bool DrawCorpsePrompt()
        {
            if (aimedCorpse)
            {
                HudSkin.Prompt(GameText.Get("corpse.search"));
                return true;
            }
            if (!readingCorpse) return false;
            DrawCorpseNotes();
            return true;
        }

        // His notes, while he is looked at (rework 2.5). Intel only: what he scrawled in a hurry for whoever came after
        // him, in his own words (the user's own draft, settled 2026-12-03: "按这版定"). On a sheet in the middle of the
        // screen, between the task panel on the left and the teammate column on the right ("放屏幕中间并改一下布局 不挡住任务
        // 或者队友UI"): the title over a hairline, the paragraphs set like an essay (a Chinese one starts two characters
        // in), and his last cry on a line of its own, larger, over the dried blood of his hand. Lengths on a 1080-high
        // screen.
        private const float NotesSize = 19f, NotesCry = 23f, NotesTitle = 26f, NotesPadX = 44f, NotesPadY = 30f,
            NotesTitleRow = 36f, NotesLeading = 4f, NotesParagraph = 12f, NotesBelowCry = 36f, NotesMost = 700f,
            NotesClear = 16f, NotesPaperEdge = 56f, NotesTalkBars = 52f, NotesStain = 236f;

        // Marks a line may not begin with, and marks it may not end with.
        private const string NoLineStart = "，。、；：！？）」』》〉”’…,.;:!?)";
        private const string NoLineEnd = "（「『《〈“‘(";

        // The dried blood (Assets/_Art/UI/Resources/UI/ui_bloodmark, Tools~/ui_textures.py --bloodmark). Null if missing.
        private static Texture2D notesBlood;
        private static bool notesBloodLoaded;

        // The paragraphs broken into lines, kept until the words, the room or the screen change.
        private string notesWrappedFor;
        private float notesWrappedWide, notesWrappedHigh;
        private string[][] notesLines;
        private float[] notesIndents;

        private static bool IsWide(char c) => c >= '⺀';

        // Whether a line may end just before words[k]: at a space, or between two characters where one is Chinese, but
        // never before a closing mark nor after an opening one.
        private static bool MayBreak(string words, int k)
        {
            char before = words[k - 1], at = words[k];
            if (at == ' ') return false;
            if (before == ' ') return true;
            if (!IsWide(before) && !IsWide(at)) return false;
            return NoLineStart.IndexOf(at) < 0 && NoLineEnd.IndexOf(before) < 0;
        }

        // One paragraph, greedily: as much on each line as fits the room, the first line `indent` less.
        private static List<string> Wrap(string words, float size, float room, float indent)
        {
            var lines = new List<string>();
            int start = 0;
            while (start < words.Length)
            {
                float wide = room - (lines.Count == 0 ? indent : 0f);
                int end = words.Length;
                if (HudSkin.Size(words.Substring(start), size).x > wide)
                {
                    int fits = -1, first = -1;
                    for (int k = start + 1; k < words.Length; k++)
                    {
                        if (!MayBreak(words, k)) continue;
                        if (first < 0) first = k;
                        if (HudSkin.Size(words.Substring(start, k - start).TrimEnd(), size).x > wide) break;
                        fits = k;
                    }
                    // A word longer than the whole line goes on it anyway.
                    end = fits > 0 ? fits : first > 0 ? first : words.Length;
                }
                lines.Add(words.Substring(start, end - start).Trim());
                start = end;
                while (start < words.Length && words[start] == ' ') start++;
            }
            return lines;
        }

        // A Chinese paragraph starts two characters in, the way an essay is written; an English one does not.
        private static float Indent(string paragraph, float size) =>
            paragraph.Length > 0 && IsWide(paragraph[0]) ? HudSkin.Size("符符", size).x : 0f;

        private static void DrawNotesBlood(Rect rect)
        {
            if (!notesBloodLoaded)
            {
                notesBloodLoaded = true;
                notesBlood = Resources.Load<Texture2D>("UI/ui_bloodmark");
            }
            if (notesBlood && Event.current.type == EventType.Repaint) GUI.DrawTexture(rect, notesBlood);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // Where the notes' paper last lay, and in which frame (TeamShots checks it against the task panel and the cards).
        private Rect notesDrawn;
        private int notesFrame = -100;
#endif

        private void DrawCorpseNotes()
        {
            string title = GameText.Get("corpse.notesTitle");
            // {0}: how long a first talisman holds her, from the config (the user's 20 s, rework 2.1).
            string body = GameText.Get("corpse.notes", Mathf.RoundToInt(config.sealSeconds));
            string cry = GameText.Get("corpse.notesCry");
            // As wide as the room allows, but on both sides of the middle clear of the task panel and of the teammate
            // column with its talk bars, counting the damp paper's edge that HudSkin.Panel lays round the sheet; never
            // wider than a line can comfortably be read.
            float edge = HudSkin.Px(NotesPaperEdge) + HudSkin.Px(NotesClear);
            float leftFree = HudSkin.Px(28f) + HudSkin.Px(PanelWidth) + edge;
            float rightFree = Screen.width - HudSkin.Px(CardMargin) - HudSkin.Px(CardSize) - HudSkin.Px(NotesTalkBars) - edge;
            float half = Mathf.Min(Screen.width / 2f - leftFree, rightFree - Screen.width / 2f);
            float padX = HudSkin.Px(NotesPadX), padY = HudSkin.Px(NotesPadY);
            float textWide = Mathf.Clamp(half * 2f - padX * 2f, HudSkin.Px(260f), HudSkin.Px(NotesMost));
            if (notesLines == null || notesWrappedFor != body || notesWrappedWide != textWide || notesWrappedHigh != Screen.height)
            {
                notesWrappedFor = body;
                notesWrappedWide = textWide;
                notesWrappedHigh = Screen.height;
                var paragraphs = body.Split('\n');
                notesLines = new string[paragraphs.Length][];
                notesIndents = new float[paragraphs.Length];
                for (int i = 0; i < paragraphs.Length; i++)
                {
                    string paragraph = paragraphs[i].Trim();
                    notesIndents[i] = Indent(paragraph, NotesSize);
                    notesLines[i] = Wrap(paragraph, NotesSize, textWide, notesIndents[i]).ToArray();
                }
            }

            float pitch = HudSkin.Size("符", NotesSize).y, step = pitch + HudSkin.Px(NotesLeading);
            float gap = HudSkin.Px(NotesParagraph), cryPitch = HudSkin.Size(cry, NotesCry).y;
            float rows = 0f;
            foreach (var lines in notesLines) rows += lines.Length * step + gap;
            float titleRow = HudSkin.Px(NotesTitleRow);
            float width = textWide + padX * 2f;
            float height = padY + titleRow + HudSkin.Px(18f) + rows + gap * .5f + cryPitch + HudSkin.Px(NotesBelowCry) + padY;
            var sheet = new Rect(Mathf.Round((Screen.width - width) / 2f), Mathf.Round((Screen.height - height) / 2f), width, height);

            // Twice: once, its ragged edge lets the flashlit floor show through the bottom of the sheet.
            HudSkin.Panel(sheet);
            HudSkin.Panel(sheet);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            float paperEdge = HudSkin.Px(NotesPaperEdge);
            notesDrawn = new Rect(sheet.x - paperEdge, sheet.y - paperEdge, sheet.width + paperEdge * 2f, sheet.height + paperEdge * 2f);
            notesFrame = Time.frameCount;
#endif
            float y = sheet.y + padY;
            HudSkin.Text(new Rect(sheet.x, y, sheet.width, titleRow), title, NotesTitle, HudSkin.Paper);
            HudSkin.Line(sheet.x + padX, y + titleRow + HudSkin.Px(6f), sheet.width - padX * 2f, HudSkin.Faded(HudSkin.Paper, .42f));
            y += titleRow + HudSkin.Px(18f);
            float x = sheet.x + padX;
            var ink = HudSkin.Faded(HudSkin.Paper, .92f);
            for (int i = 0; i < notesLines.Length; i++)
            {
                for (int j = 0; j < notesLines[i].Length; j++)
                {
                    float indent = j == 0 ? notesIndents[i] : 0f;
                    HudSkin.Text(new Rect(x + indent, y, textWide - indent, pitch), notesLines[i][j], NotesSize, ink, TextAnchor.MiddleLeft);
                    y += step;
                }
                y += gap;
            }
            y += gap * .5f;

            // His last cry, written over the blood of his hand: the palm (about a third in from the picture's top left)
            // lies on its last two or three characters, and the fingers' wipe and the drops run off down to the right.
            float cryIndent = Indent(cry, NotesCry);
            float cryEnd = x + cryIndent + Mathf.Min(HudSkin.Size(cry, NotesCry).x, textWide - cryIndent);
            float stain = HudSkin.Px(NotesStain);
            DrawNotesBlood(new Rect(cryEnd - stain * .58f, y + cryPitch * .5f - stain * .3f, stain, stain));
            HudSkin.TextFit(new Rect(x + cryIndent, y, textWide - cryIndent, cryPitch), cry, NotesCry,
                HudSkin.Faded(HudSkin.Paper, .96f), TextAnchor.MiddleLeft);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        internal bool TestAimedCorpse => aimedCorpse;
        internal bool TestReadingCorpse => readingCorpse;

        // TeamShots: the aim on him counts with the window out of focus (the owner's aim is read only while it is
        // focused, and any other window in front, another session's game or the user's own, takes the focus away).
        internal static bool ShotAimUnfocused;

        // TeamShots: the notes' paper with its ragged edge, if drawn in the last few frames; the task panel's right edge
        // at full size.
        internal bool ShotNotes(out Rect paper)
        {
            paper = notesDrawn;
            return Time.frameCount - notesFrame < 5;
        }
        internal float ShotTaskPanelRight => HudSkin.Px(28f) + HudSkin.Px(PanelWidth);

        // TeamShots: the dried blood under his last cry was found (Resources/UI/ui_bloodmark).
        internal static bool ShotNotesBlood => notesBlood;

        // Same as E on him, aimed at his middle (ItemShots).
        internal bool TestSpillCorpse()
        {
            var corpse = session.Corpse;
            if (corpse == null) return false;
            var eye = AimEye;
            var direction = (corpse.Collider.bounds.center - eye).normalized;
            if (!AimsAtCorpse(direction)) return false;
            var look = Quaternion.LookRotation(direction).eulerAngles;
            TestLook(Mathf.DeltaAngle(0, look.x), look.y);
            SpillCorpseRpc(direction);
            return true;
        }
#endif
    }
}
