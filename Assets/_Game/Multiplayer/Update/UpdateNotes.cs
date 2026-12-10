using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using HakoOnna.Localization;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // The update notes (the user, 2026-12-04: "增加更新公告，把更新的内容在每一版都自动发布在游戏的公告里面", "刚更新的玩家
    // 第一次会自动收到这个更新公告"). One file, Localization/Resources/UpdateNotes.txt: a block per release, newest first,
    // headed [<version><Tab><yyyy-MM-dd>], then its lines, each "zh<Tab>…" or "en<Tab>…" (one entry in each language,
    // in the same order). Lines starting with // are notes for whoever writes it.
    // The changes for the release still to come go in a block headed [next]; RoomServerBuild.BuildRelease writes the
    // release's version and date over that header before it builds (Stamp), so each release carries its own notes.
    // Deploy~ puts the same file on the download server (notes.txt beside latest.json), where it can still be corrected
    // after a release; the game reads it while it checks for an update and falls back to its own copy.
    // A [next] block shows only in the editor and in development builds (as 未发布).
    internal sealed class UpdateNotes
    {
        internal const string Resource = "UpdateNotes";
        internal const string FileName = "notes.txt";
        internal const string Next = "next";

        internal sealed class Release
        {
            internal string version, date;
            internal readonly List<string> zh = new List<string>(), en = new List<string>();
            internal bool IsNext => version == Next;
            internal List<string> Lines(GameLanguage language) =>
                language == GameLanguage.English && en.Count > 0 ? en : zh.Count > 0 ? zh : en;
        }

        internal readonly List<Release> releases = new List<Release>();

        // The game's own copy.
        internal static UpdateNotes Bundled()
        {
            var asset = Resources.Load<TextAsset>(Resource);
            return asset ? Parse(asset.text) : new UpdateNotes();
        }

        // Never throws: a line it can't read is left out.
        internal static UpdateNotes Parse(string text)
        {
            var notes = new UpdateNotes();
            Release release = null;
            foreach (var raw in (text ?? "").Replace("\r\n", "\n").Split('\n'))
            {
                var line = raw.TrimEnd();
                if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal)) continue;
                if (line.StartsWith("[", StringComparison.Ordinal) && line.EndsWith("]", StringComparison.Ordinal))
                {
                    var head = line.Substring(1, line.Length - 2).Split('\t');
                    var version = head[0].Trim();
                    release = null;
                    if (version.Length == 0 || notes.Find(version) != null) continue;
                    release = new Release { version = version, date = head.Length > 1 ? head[1].Trim() : "" };
                    notes.releases.Add(release);
                    continue;
                }
                if (release == null) continue;
                int tab = line.IndexOf('\t');
                if (tab <= 0) continue;
                var language = line.Substring(0, tab).Trim();
                var entry = line.Substring(tab + 1).Trim();
                if (entry.Length == 0) continue;
                if (language == "zh") release.zh.Add(entry);
                else if (language == "en") release.en.Add(entry);
            }
            return notes;
        }

        internal Release Find(string version) => releases.Find(release => release.version == version);

        // The server's copy where it has a release, this game's own for the rest; newest first as each lists them, the
        // [next] block on top.
        internal static UpdateNotes Merge(UpdateNotes server, UpdateNotes bundled)
        {
            if (server == null || server.releases.Count == 0) return bundled ?? new UpdateNotes();
            var merged = new UpdateNotes();
            var next = bundled?.Find(Next);
            if (next != null) merged.releases.Add(next);
            foreach (var release in server.releases)
                if (!release.IsNext) merged.releases.Add(release);
            if (bundled != null)
                foreach (var release in bundled.releases)
                    if (!release.IsNext && merged.Find(release.version) == null)
                    {
                        // Where it belongs by date (the version's own number sorts the same way within a day).
                        int at = merged.releases.FindIndex(other => !other.IsNext &&
                            string.CompareOrdinal(other.date + other.version, release.date + release.version) < 0);
                        if (at < 0) merged.releases.Add(release);
                        else merged.releases.Insert(at, release);
                    }
            return merged;
        }

        // What a page shows: no [next] in a release.
        internal List<Release> Shown(bool withNext)
        {
            var shown = new List<Release>();
            foreach (var release in releases)
                if (withNext || !release.IsNext) shown.Add(release);
            return shown;
        }

        // RoomServerBuild.BuildRelease: the [next] header becomes [version<Tab>date]. Null if there is no [next] block
        // (a release with nothing new to tell).
        internal static string Stamp(string text, string version, DateTime date)
        {
            var lines = (text ?? "").Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
                if (lines[i].Trim() == "[" + Next + "]")
                {
                    lines[i] = "[" + version + "\t" + date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "]";
                    var stamped = new StringBuilder();
                    for (int j = 0; j < lines.Length; j++)
                    {
                        stamped.Append(lines[j]);
                        if (j < lines.Length - 1) stamped.Append('\n');
                    }
                    return stamped.ToString();
                }
            return null;
        }

        // 2026年12月5日 / December 5, 2026; the text as it is if it is not a date.
        internal static string DateText(string date, GameLanguage language)
        {
            if (!DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                return date ?? "";
            return language == GameLanguage.English
                ? day.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture)
                : day.Year + "年" + day.Month + "月" + day.Day + "日";
        }
    }
}
