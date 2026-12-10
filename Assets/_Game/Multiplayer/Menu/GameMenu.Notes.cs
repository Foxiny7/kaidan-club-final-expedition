using System.Collections.Generic;
using System.Globalization;
using HakoOnna.Localization;
using UnityEngine;
using UnityEngine.UIElements;

namespace HakoOnna.Multiplayer
{
    // 公告 (UpdateNotes; the user, 2026-12-04): the main menu's page of update notes, one release at a time, newest first,
    // 较新 / 较早 to turn. The first time a release comes to the main menu, the page opens by itself on that release's
    // notes; closing it remembers the release, so it does not open again (a new install too: its first start shows
    // them). A release with no notes of its own opens nothing. The notes are the server's copy if the check at launch
    // brought one, else the game's own.
    internal sealed partial class GameMenu
    {
        private const string NotesSeenKey = PrefsPrefix + "NotesSeen";

        private List<UpdateNotes.Release> notesShown = new List<UpdateNotes.Release>();
        private int notesAt;
        private Label notesVersion, notesEmpty;
        private VisualElement notesList;
        private ScrollView notesScroll;
        private Item notesNewer, notesOlder;
        private bool notesAuto;

        private static bool NotesWithNext =>
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            true;
#else
            false;
#endif

        private void BuildNotes()
        {
            var page = NewPage(PageId.Notes, "hako-notes-page");
            var panel = Box(page.root, "hako-notes");
            Text(panel, "notes.title", "hako-heading");
            notesVersion = Plain(panel, "hako-notes-version");
            notesScroll = new ScrollView(ScrollViewMode.Vertical);
            notesScroll.AddToClassList("hako-notes-scroll");
            notesScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            panel.Add(notesScroll);
            notesList = notesScroll.contentContainer;
            notesEmpty = Plain(panel, "hako-note");
            var buttons = Box(panel, "hako-buttons");
            notesNewer = Word(page, buttons, "notes.newer", () => TurnNotes(-1));
            notesOlder = Word(page, buttons, "notes.older", () => TurnNotes(1));
            Word(page, buttons, "menu.back", CloseNotes);
            page.back = CloseNotes;
            page.refresh.Add(FillNotes);
        }

        // 公告 on the main menu: the newest release first.
        private void OpenNotes() => OpenNotesAt(null, false);

        private void OpenNotesAt(string version, bool auto)
        {
            var notes = UpdateNotes.Merge(updater?.ServerNotes, UpdateNotes.Bundled());
            notesShown = notes.Shown(NotesWithNext);
            notesAt = 0;
            if (version != null)
            {
                int at = notesShown.FindIndex(release => release.version == version);
                if (at >= 0) notesAt = at;
            }
            notesAuto = auto;
            notesFilled = null;
            Push(PageId.Notes);
        }

        // HouseReady, after the main menu: this release's notes, once.
        private void ShowNewNotes()
        {
            var running = Application.version;
            if (PlayerPrefs.GetString(NotesSeenKey, "") == running) return;
            var notes = UpdateNotes.Merge(updater?.ServerNotes, UpdateNotes.Bundled());
            if (notes.Find(running) == null) return;
            OpenNotesAt(running, true);
        }

        private void CloseNotes()
        {
            if (notesAuto)
            {
                PlayerPrefs.SetString(NotesSeenKey, Application.version);
                PlayerPrefs.Save();
                notesAuto = false;
            }
            Pop();
        }

        private void TurnNotes(int step)
        {
            int at = notesAt + step;
            if (at < 0 || at >= notesShown.Count) return;
            notesAt = at;
        }

        // Chinese breaks between any two characters: a comma or a full stop alone at the start of a line (seen 2026-12-04).
        // Each run of closing punctuation stays with the character before it, an opening bracket or quote with the one
        // after it (rich text <nobr>; the notes have no '<' of their own).
        private static readonly System.Text.RegularExpressions.Regex Kinsoku = new System.Text.RegularExpressions.Regex(
            "[（“‘《]+[^（“‘《）”’》，。；：、！？]?[）”’》，。；：、！？]*|[^（“‘《）”’》，。；：、！？][）”’》，。；：、！？]+");

        private static string Glued(string line) => Kinsoku.Replace(line, match => "<nobr>" + match.Value + "</nobr>");

        // What the page shows now; filled again only when the release or the language changes.
        private (int, GameLanguage)? notesFilled;

        private void FillNotes()
        {
            var language = GameText.Current;
            if (notesFilled == (notesAt, language)) return;
            notesFilled = (notesAt, language);
            notesList.Clear();
            bool any = notesShown.Count > 0;
            notesEmpty.text = any ? "" : GameText.Get("notes.none");
            notesEmpty.style.display = any ? DisplayStyle.None : DisplayStyle.Flex;
            notesScroll.style.display = any ? DisplayStyle.Flex : DisplayStyle.None;
            notesNewer.element.SetEnabled(notesAt > 0);
            notesOlder.element.SetEnabled(notesAt < notesShown.Count - 1);
            if (!any)
            {
                notesVersion.text = "";
                return;
            }
            var release = notesShown[notesAt];
            notesVersion.text = release.IsNext ? GameText.Get("notes.unreleased")
                : GameText.Get("notes.version", release.version, UpdateNotes.DateText(release.date, language));
            var lines = release.Lines(language);
            for (int i = 0; i < lines.Count; i++)
            {
                var row = Box(notesList, "hako-notes-row");
                Plain(row, "hako-notes-number").text = (i + 1).ToString(CultureInfo.InvariantCulture) + ".";
                Plain(row, "hako-notes-line").text = Glued(lines[i]);
            }
            notesScroll.scrollOffset = Vector2.zero;
            // The chosen button stays a live one.
            var page = pages[PageId.Notes];
            if (page.selected >= 0 && page.selected < page.items.Count && !page.items[page.selected].element.enabledSelf)
                page.selected = FirstEnabled(page, 0);
        }
    }
}

#if UNITY_EDITOR || DEVELOPMENT_BUILD
namespace HakoOnna.Multiplayer
{
    // Development builds: -hakoNotesShot <folder> takes pictures of the 公告 page (the newest block, an older one, the
    // English) and quits.
    internal sealed partial class GameMenu
    {
        private System.Collections.IEnumerator NotesShots(string folder)
        {
            System.IO.Directory.CreateDirectory(folder);
            yield return Wait(3f);
            yield return Shot(folder, "notes_01_main");
            OpenNotes();
            yield return Shot(folder, "notes_02_newest");
            notesScroll.scrollOffset = new UnityEngine.Vector2(0, 100000);
            yield return Shot(folder, "notes_03_newest_end");
            TurnNotes(1);
            yield return Shot(folder, "notes_04_older");
            var language = GameText.Current;
            GameText.Set(language == GameLanguage.English ? GameLanguage.Chinese : GameLanguage.English);
            TurnNotes(-1);
            yield return Shot(folder, "notes_05_other_language");
            GameText.Set(language);
            UnityEngine.Application.Quit();
        }
    }
}
#endif
