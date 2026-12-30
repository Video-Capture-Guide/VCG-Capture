using System;
using System.Globalization;
using System.IO;

namespace EasyTapeCapture.Core
{
    /// <summary>Turns what the person typed into a file name. The file is called exactly that, unless Windows does not allow it.</summary>
    public static class FileNames
    {
        static readonly string[] Reserved = { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };
        /// <summary>Empty if nothing usable was typed.</summary>
        public static string Clean(string typed)
        {
            string s = (typed ?? "").Trim(); if (s.EndsWith(".avi", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '-');
            if (s.Length > 80) s = s.Substring(0, 80); s = s.Trim().TrimEnd('.', ' ');
            string first = s.Split('.')[0].TrimEnd(); foreach (string r in Reserved) if (string.Equals(first, r, StringComparison.OrdinalIgnoreCase)) return "_" + s;
            return s;
        }
        /// <summary>Full path without an extension. Adds _2, _3 and so on rather than touch a video, report or frame list that is already there.</summary>
        public static string Stem(string folder, string typed, bool test, DateTime now)
        {
            string s = Clean(typed); if (s == "") s = "Tape_" + now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture); if (test) s += "_test";
            string stem = Path.Combine(folder, s), free = stem; for (int i = 2; File.Exists(free + ".avi") || File.Exists(free + "_report.html") || File.Exists(free + "_frames.csv"); i++) free = stem + "_" + i; return free;
        }
    }
}
