using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HakoOnna.Art;
using HakoOnna.Localization;
using HakoOnna.Multiplayer;
using HakoOnna.Rules;
using NUnit.Framework;
using UnityEngine;

namespace HakoOnna.Tests
{
    // The zh / en table (Docs/HakoOnna_Localization.md): well formed and complete in both languages, covering every
    // name the game builds a key for and every key the code names, and drawable with the font the game ships.
    public sealed class GameTextTests
    {
        private const string TablePath = "Assets/_Game/Localization/Resources/GameText.txt";
        private const string FontPath = "Assets/_Art/UI/Fonts/NotoSansSC-Regular.otf";
        private static readonly Regex Placeholder = new Regex(@"\{(\d+)(:[^{}]*)?\}");

        private static Dictionary<string, string[]> Table(List<string> problems = null) =>
            GameText.Parse(File.ReadAllText(TablePath), problems ?? new List<string>());

        private static List<string> Placeholders(string text) =>
            Placeholder.Matches(text).Cast<Match>().Select(m => m.Value).ToList();

        [Test]
        public void TableIsWellFormedAndBothLanguagesAreWritten()
        {
            var problems = new List<string>();
            var table = Table(problems);
            Assert.IsEmpty(problems, string.Join("\n", problems));
            Assert.Greater(table.Count, 100);
            foreach (var pair in table)
                for (int language = 0; language < 2; language++)
                {
                    string text = pair.Value[language], which = language == 0 ? "Chinese" : "English";
                    Assert.IsFalse(string.IsNullOrWhiteSpace(text), $"{pair.Key}: no {which}");
                    Assert.AreEqual(text.Trim(), text, $"{pair.Key}: spaces at the ends of the {which}");
                    // Braces only as placeholders: Get(key) without arguments shows the text as it stands.
                    Assert.AreEqual(-1, Placeholder.Replace(text, "").IndexOfAny(new[] { '{', '}' }),
                        $"{pair.Key}: a brace that is not a placeholder in the {which}");
                }
        }

        [Test]
        public void BothLanguagesHaveTheSamePlaceholders()
        {
            foreach (var pair in Table())
            {
                var chinese = Placeholders(pair.Value[0]);
                CollectionAssert.AreEquivalent(chinese, Placeholders(pair.Value[1]), pair.Key);
                // Numbered from 0 without a gap, so that Get(key, a, b…) fills every one.
                var numbers = chinese.Select(p => int.Parse(Placeholder.Match(p).Groups[1].Value)).Distinct().OrderBy(n => n);
                CollectionAssert.AreEqual(Enumerable.Range(0, numbers.Count()), numbers, pair.Key);
            }
        }

        [Test]
        public void EveryNameTheGameLooksUpIsInTheTable()
        {
            var table = Table();
            var missing = new List<string>();
            void Need(string key)
            {
                if (!table.ContainsKey(key)) missing.Add(key);
            }
            foreach (ItemKind kind in System.Enum.GetValues(typeof(ItemKind))) Need("item." + kind);
            foreach (var name in ExplorerVisual.Names) Need("explorer." + name);
            Need("ghost.name");
            // Her screen names a container by the middle of its scene name (UiText.Box, 2026-12-03).
            foreach (var kind in HakoOnnaGhost.Kinds) Need("box." + kind);
            var house = UnityEditor.SceneManagement.EditorSceneManager.OpenPreviewScene(LocalSession.HouseScene);
            try
            {
                var root = System.Array.Find(house.GetRootGameObjects(), obj => obj.name == "House_Blockout");
                var rooms = root.GetComponentInChildren<HouseGraph>(true).rooms;
                Assert.Greater(rooms.Length, 20);
                foreach (var room in rooms) Need("room." + room.id);
                var landmarks = root.GetComponentInChildren<HouseMapProxy>(true).landmarkLabels;
                Assert.Greater(landmarks.Length, 0);
                foreach (var label in landmarks) Need("landmark." + label);
            }
            finally
            {
                UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(house);
            }
            Assert.IsEmpty(missing, "Not in GameText.txt: " + string.Join(", ", missing));
        }

        // Every key the code writes out ("hud.take"), so that a typo fails here instead of showing the key in game.
        // Keys put together in code ("item." + kind) are covered by the test above.
        [Test]
        public void EveryKeyTheCodeNamesIsInTheTable()
        {
            var table = Table();
            // The prefixes the table uses (Docs/HakoOnna_Localization.md §7); menu. to dialog. are the menus the UI session
            // is building. A new prefix goes in here too, or a key misspelt under it goes unnoticed.
            var literal = new Regex("\"((?:ghost|explorer|item|room|box|landmark|session|hud|safe|map|hider|spectator" +
                "|menu|lobby|settings|pause|credits|dialog|intro)\\.[^\"\\s]*[^.\"\\s])\"");
            var missing = new List<string>();
            int named = 0;
            foreach (var folder in new[] { "Assets/_Game", "Assets/_Art/Scripts" })
                foreach (var file in Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories))
                {
                    if (file.Replace('\\', '/').Contains("/Tests/")) continue;
                    foreach (Match match in literal.Matches(File.ReadAllText(file)))
                    {
                        named++;
                        if (!table.ContainsKey(match.Groups[1].Value)) missing.Add(Path.GetFileName(file) + ": " + match.Groups[1].Value);
                    }
                }
            Assert.Greater(named, 30, "the HUD names its keys in the code (or this pattern no longer finds them)");
            Assert.IsEmpty(missing, string.Join("\n", missing));
        }

        // Every character of both columns is in Noto Sans SC, so none falls back to a Windows font (other glyph shapes,
        // or boxes on a PC without Chinese fonts).
        [Test]
        public void TheShippedFontHasEveryCharacter()
        {
            var font = UnityEditor.AssetDatabase.LoadAssetAtPath<Font>(FontPath);
            Assert.IsNotNull(font, FontPath);
            Assert.IsTrue(font.dynamic, "a dynamic font: the Chinese is drawn as it is needed");
            var holder = Resources.Load<GameTextFont>(GameText.FontResource);
            Assert.IsNotNull(holder, "Resources/GameTextFont.asset: HakoOnna → Localization → Set Up Font");
            Assert.AreEqual(font, holder.font);
            var lacking = new SortedSet<char>();
            foreach (var row in Table().Values)
                foreach (var text in row)
                    foreach (char c in text)
                        if (!char.IsWhiteSpace(c) && !font.HasCharacter(c)) lacking.Add(c);
            Assert.IsEmpty(lacking, "Not in Noto Sans SC: " + new string(lacking.ToArray()));
        }

        [Test]
        public void ChineseWindowsStartsInChineseAndAnyOtherInEnglish()
        {
            Assert.AreEqual(GameLanguage.Chinese, GameText.FromSystem(SystemLanguage.ChineseSimplified));
            Assert.AreEqual(GameLanguage.Chinese, GameText.FromSystem(SystemLanguage.ChineseTraditional));
            Assert.AreEqual(GameLanguage.Chinese, GameText.FromSystem(SystemLanguage.Chinese));
            Assert.AreEqual(GameLanguage.English, GameText.FromSystem(SystemLanguage.English));
            Assert.AreEqual(GameLanguage.English, GameText.FromSystem(SystemLanguage.Japanese));
            Assert.IsTrue(GameText.TryParse("zh", out var chinese) && chinese == GameLanguage.Chinese);
            Assert.IsTrue(GameText.TryParse(" EN ", out var english) && english == GameLanguage.English);
            Assert.IsFalse(GameText.TryParse("ja", out _));
            Assert.AreEqual("zh", GameText.Code(GameLanguage.Chinese));
            Assert.AreEqual("en", GameText.Code(GameLanguage.English));
        }

        [Test]
        public void SwitchingChangesTheTextAndTellsListeners()
        {
            var before = GameText.Current;
            int heard = 0;
            void Listen() => heard++;
            GameText.Changed += Listen;
            try
            {
                GameText.Reload();
                GameText.Use(GameLanguage.Chinese);
                heard = 0;
                Assert.AreEqual("手电筒", UiText.Item(ItemKind.Flashlight));
                Assert.AreEqual("大辅", UiText.Explorer(0));
                // The player's name goes with the character's (the user, 2026-12-04: “游戏内带上游戏ID”); none, none.
                Assert.AreEqual("大辅（阿狐）", UiText.Explorer(0, "阿狐"));
                Assert.AreEqual("大辅", UiText.Explorer(0, ""));
                Assert.AreEqual("大辅", UiText.Explorer(0, null));
                Assert.AreEqual("搜索中 45%", GameText.Get("hud.searching", 45));
                Assert.AreEqual("恢复中 2.5 秒", GameText.Get("hider.recovering", 2.46));
                GameText.Use(GameLanguage.English);
                Assert.AreEqual(1, heard);
                Assert.AreEqual("Flashlight", UiText.Item(ItemKind.Flashlight));
                Assert.AreEqual("Naoki", UiText.Explorer(4));
                Assert.AreEqual("Naoki (Fox)", UiText.Explorer(4, " Fox "));
                Assert.AreEqual("Recovering 2.5s", GameText.Get("hider.recovering", 2.46));
                Assert.AreEqual("Locked  15s", GameText.Get("safe.locked", 14.7));
                Assert.AreEqual("Gate", UiText.Landmark("表門"));
                Assert.AreEqual("未知の札", UiText.Landmark("未知の札"), "a landmark the table lacks keeps its scene name");
                GameText.Use(GameLanguage.English);
                Assert.AreEqual(1, heard, "the same language again is no change");
                Assert.AreEqual(ExplorerVisual.Names.Length, SpectatorView.DisplayNames.Length);
                CollectionAssert.AreEqual(ExplorerVisual.Names, SpectatorView.DisplayNames);
            }
            finally
            {
                GameText.Changed -= Listen;
                GameText.Use(before);
            }
        }

        // The choice is saved, and the next launch (Reload reads it the same way) starts in it.
        [Test]
        public void TheChoiceIsRememberedForTheNextLaunch()
        {
            bool had = PlayerPrefs.HasKey(GameText.PrefsKey);
            string saved = PlayerPrefs.GetString(GameText.PrefsKey, "");
            var before = GameText.Current;
            try
            {
                GameText.Set(GameLanguage.English);
                Assert.AreEqual("en", PlayerPrefs.GetString(GameText.PrefsKey));
                GameText.Reload();
                Assert.AreEqual(GameLanguage.English, GameText.Current);
                GameText.Set(GameLanguage.Chinese);
                GameText.Reload();
                Assert.AreEqual(GameLanguage.Chinese, GameText.Current);
            }
            finally
            {
                if (had) PlayerPrefs.SetString(GameText.PrefsKey, saved);
                else PlayerPrefs.DeleteKey(GameText.PrefsKey);
                PlayerPrefs.Save();
                GameText.Reload();
                GameText.Use(before);
            }
        }

        [Test]
        public void ParserReadsTabsAndEscapesAndReportsMistakes()
        {
            var problems = new List<string>();
            var rows = GameText.Parse("\uFEFF# a comment\r\nkey\tzh\ten\tnote\r\na.b\t一\\n二\tone\\ntwo\r\n\r\n" +
                "c.d\t三\tthree\ta note\tone cell too many\r\na.b\t又一次\tagain\r\ne.f\t四\r\n", problems);
            Assert.AreEqual(new[] { "一\n二", "one\ntwo" }, rows["a.b"]);
            Assert.AreEqual(1, rows.Count, "the bad lines are left out");
            Assert.AreEqual(3, problems.Count, string.Join("\n", problems));
        }
    }
}
