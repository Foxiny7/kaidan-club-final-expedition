using System;
using System.Collections.Generic;

namespace HakoOnna.Rules
{
    // The codes the team has tried on the safe and that were wrong (the user, 2026-12-04: “试过的保险箱组合会在保险箱界面
    // 显示”): every explorer's tries, kept for the match, newest first. The server keeps the list and every screen
    // keeps a copy built the same way (HouseSafe), so the safe's panel shows the same to everyone.
    // A code tried again is not listed twice: it moves to the top 【建议】.
    public sealed class SafeTries
    {
        private readonly List<int> codes = new List<int>();

        // Newest first.
        public IReadOnlyList<int> Codes => codes;

        public void Clear() => codes.Clear();

        // A wrong code was tried. False: not a four-digit code.
        public bool Add(int code)
        {
            if (code < 0 || code > 9999) return false;
            codes.Remove(code);
            codes.Insert(0, code);
            return true;
        }

        // The whole list at once, newest first (a screen that joined late).
        public void Set(IReadOnlyList<int> newestFirst)
        {
            codes.Clear();
            if (newestFirst == null) return;
            foreach (int code in newestFirst)
                if (code >= 0 && code <= 9999 && !codes.Contains(code)) codes.Add(code);
        }

        // A code as the dial shows it: four digits, 0123 for 123.
        public static string Written(int code) => code.ToString("0000", System.Globalization.CultureInfo.InvariantCulture);

        // What a column of `rows` lines shows: all of them if they fit, else the newest with the last line left for
        // "and n earlier". `shown`: how many codes are listed; the return value: how many earlier ones are not.
        public int Fit(int rows, out int shown)
        {
            rows = Math.Max(1, rows);
            shown = codes.Count <= rows ? codes.Count : rows - 1;
            return codes.Count - shown;
        }
    }
}
