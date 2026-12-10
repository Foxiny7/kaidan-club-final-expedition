using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HakoOnna.Localization;
using HakoOnna.Multiplayer;
using NUnit.Framework;
using UnityEngine;

namespace HakoOnna.Tests
{
    // The update notes (UpdateNotes, GameMenu.Notes.cs): the file reads, every entry is written in both languages and in
    // the game's font, and a release build stamps the [next] block.
    public sealed class UpdateNotesTests
    {
        private const string NotesPath = "Assets/_Game/Localization/Resources/UpdateNotes.txt";
        private const string FontPath = "Assets/_Art/UI/Fonts/NotoSansSC-Regular.otf";

        private static UpdateNotes FileNotes() => UpdateNotes.Parse(File.ReadAllText(NotesPath));

        [Test]
        public void EveryReleaseHasItsEntriesInBothLanguages()
        {
            var notes = FileNotes();
            Assert.IsNotEmpty(notes.releases);
            Assert.AreEqual(notes.releases.Count, notes.releases.Select(r => r.version).Distinct().Count(), "a version twice");
            foreach (var release in notes.releases)
            {
                Assert.IsNotEmpty(release.zh, release.version);
                Assert.AreEqual(release.zh.Count, release.en.Count, release.version + ": as many English entries as Chinese");
                if (!release.IsNext)
                    Assert.IsTrue(DateTime.TryParseExact(release.date, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out _),
                        release.version + ": a date yyyy-MM-dd");
                foreach (var line in release.zh.Concat(release.en))
                    Assert.IsFalse(line.Contains("·"), "no interpunct (game text style): " + line);
            }
            Assert.AreEqual(notes.releases.Count(r => r.IsNext), notes.Find(UpdateNotes.Next) == null ? 0 : 1);
            Assert.IsTrue(notes.Find(UpdateNotes.Next) == null || notes.releases[0].IsNext, "[next] on top");
        }

        [Test]
        public void TheShippedFontHasEveryCharacter()
        {
            var font = UnityEditor.AssetDatabase.LoadAssetAtPath<Font>(FontPath);
            Assert.IsNotNull(font, FontPath);
            var lacking = new SortedSet<char>();
            foreach (var release in FileNotes().releases)
                foreach (var line in release.zh.Concat(release.en))
                    foreach (char c in line)
                        if (!char.IsWhiteSpace(c) && !font.HasCharacter(c)) lacking.Add(c);
            Assert.IsEmpty(lacking, "Not in Noto Sans SC: " + new string(lacking.ToArray()));
        }

        [Test]
        public void ReadsBlocksAndSkipsWhatItCannotRead()
        {
            var notes = UpdateNotes.Parse("// a note\r\n[next]\nzh\t新的\nen\tNew\n\n[1.0-1\t2026-12-05]\nzh\t一\nen\tOne\nbad line\nfr\tUn\n" +
                                          "[1.0-1\t2026-12-06]\nzh\t重复\n[]\nzh\t无主\n");
            Assert.AreEqual(2, notes.releases.Count);
            Assert.IsTrue(notes.releases[0].IsNext);
            var one = notes.Find("1.0-1");
            Assert.AreEqual("2026-12-05", one.date);
            CollectionAssert.AreEqual(new[] { "一" }, one.zh);
            CollectionAssert.AreEqual(new[] { "One" }, one.en);
            CollectionAssert.AreEqual(new[] { "One" }, one.Lines(GameLanguage.English));
            CollectionAssert.AreEqual(new[] { "一" }, one.Lines(GameLanguage.Chinese));
            Assert.IsEmpty(UpdateNotes.Parse(null).releases);
        }

        [Test]
        public void ReleaseBuildStampsTheNextBlock()
        {
            var text = "// x\n[next]\nzh\t新\nen\tNew\n\n[1.0-1\t2026-12-05]\nzh\t一\nen\tOne";
            var stamped = UpdateNotes.Stamp(text, "1.0-2", new DateTime(2026, 12, 6));
            var notes = UpdateNotes.Parse(stamped);
            Assert.IsNull(notes.Find(UpdateNotes.Next));
            Assert.AreEqual("2026-12-06", notes.Find("1.0-2").date);
            Assert.AreEqual("1.0-2", notes.releases[0].version);
            Assert.IsNull(UpdateNotes.Stamp(stamped, "1.0-3", DateTime.Now), "nothing new: no stamp");
        }

        [Test]
        public void TheServersCopyWinsAndTheGamesOwnFillsIn()
        {
            var server = UpdateNotes.Parse("[1.0-2\t2026-12-06]\nzh\t改过的\nen\tCorrected\n[1.0-1\t2026-12-05]\nzh\t一\nen\tOne");
            var bundled = UpdateNotes.Parse("[next]\nzh\t新\nen\tNew\n[1.0-2\t2026-12-06]\nzh\t原来的\nen\tFirst\n" +
                                            "[1.0-0\t2026-12-04]\nzh\t零\nen\tZero");
            var merged = UpdateNotes.Merge(server, bundled);
            CollectionAssert.AreEqual(new[] { UpdateNotes.Next, "1.0-2", "1.0-1", "1.0-0" }, merged.releases.Select(r => r.version));
            CollectionAssert.AreEqual(new[] { "改过的" }, merged.Find("1.0-2").zh);
            CollectionAssert.AreEqual(new[] { "1.0-2", "1.0-1", "1.0-0" }, merged.Shown(false).Select(r => r.version));
            Assert.AreSame(bundled, UpdateNotes.Merge(null, bundled));
            Assert.AreEqual("2026年12月5日", UpdateNotes.DateText("2026-12-05", GameLanguage.Chinese));
            Assert.AreEqual("December 5, 2026", UpdateNotes.DateText("2026-12-05", GameLanguage.English));
        }
    }
}
