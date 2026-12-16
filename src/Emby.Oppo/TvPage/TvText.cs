using System;
using System.Collections.Generic;
using System.Text;

namespace Emby.Oppo.TvPage
{
    /// <summary>
    /// Text for the scene: one line per text, 199 bytes at most, and a width estimate (the plugin has no font engine:
    /// widths come from per-class average advances of the player's fonts, measured as Inter Tight sizes, with a margin;
    /// to be set right with the calibration scene on the TV).
    /// </summary>
    internal static class TvText
    {
        /// <summary>The player's fonts as pixel sizes measured on the TV (OPPO USB Music's notes).</summary>
        private static readonly Dictionary<string, int> Em = new Dictionary<string, int>
        {
            ["s0"] = 19, ["s1"] = 26, ["s2"] = 33, ["d0"] = 36, ["d1"] = 41, ["d2"] = 50, ["b0"] = 28, ["b1"] = 50, ["b2"] = 66
        };

        /// <summary>Safety margin on the estimate (no real measure without a font engine).</summary>
        internal const double Margin = 1.08;

        public static int EmSize(string font) => Em.TryGetValue(font, out int e) ? e : 30;

        private static double Advance(char c)
        {
            if (c == ' ') return 0.27;
            if ("il.,:;'|!".IndexOf(c) >= 0) return 0.27;
            if ("jtfr()[]{}-/\"".IndexOf(c) >= 0) return 0.36;
            if ("mwMW@%".IndexOf(c) >= 0) return 0.82;
            if (char.IsDigit(c)) return 0.56;
            if (char.IsUpper(c)) return 0.64;
            if (c >= 0x2E80) return 1.0;                // CJK: full width
            return 0.53;
        }

        /// <summary>Estimated width in pixels of <paramref name="text"/> in <paramref name="font"/>.</summary>
        public static int Width(string text, string font)
        {
            double w = 0;
            foreach (char c in text ?? "") w += Advance(c);
            return (int)Math.Ceiling(w * EmSize(font) * Margin);
        }

        /// <summary>One clean line: no emoji, no control, no braces (the page expands {e}, {r}, {d}), 190 bytes at most.</summary>
        public static string Clean(string text, int maxChars = 120)
        {
            string s = Normalize(text, maxChars);
            while (Encoding.UTF8.GetByteCount(s) > 190 && s.Length > 2) s = s.Substring(0, s.Length - 2).TrimEnd() + "\u2026";
            return s;
        }

        /// <summary>The text as one line without emoji, controls and braces, cut to <paramref name="maxChars"/> (no byte limit: for wrapping).</summary>
        public static string Normalize(string text, int maxChars = 4000)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) { i++; continue; }   // no emoji
                if (char.IsSurrogate(c) || c == '️' || c == '‍') continue;
                if (c == '{') c = '('; else if (c == '}') c = ')';
                sb.Append(char.IsControl(c) ? ' ' : c);
            }
            string s = System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
            if (s.Length > maxChars) s = s.Substring(0, maxChars - 1).TrimEnd() + "…";
            while (Encoding.UTF8.GetByteCount(s) > 190 && s.Length > 2) s = s.Substring(0, s.Length - 2).TrimEnd() + "…";
            return s;
        }

        /// <summary>The longest start of the text that fits <paramref name="maxWidth"/>, with an ellipsis when cut.</summary>
        public static string Fit(string text, string font, int maxWidth)
        {
            text = Clean(text);
            if (Width(text, font) <= maxWidth) return text;
            int n = text.Length;
            while (n > 1 && Width(text.Substring(0, n) + "…", font) > maxWidth) n--;
            return text.Substring(0, n).TrimEnd() + "…";
        }

        /// <summary>Wraps on spaces into at most <paramref name="maxLines"/> lines of <paramref name="maxWidth"/> (the last one cut with an ellipsis).</summary>
        public static List<string> Wrap(string text, string font, int maxWidth, int maxLines)
        {
            var lines = new List<string>();
            text = Normalize(text, 2000);
            if (text.Length == 0 || maxLines <= 0) return lines;
            var words = text.Split(' ');
            string line = "";
            for (int i = 0; i < words.Length; i++)
            {
                string tryLine = line.Length == 0 ? words[i] : line + " " + words[i];
                if (Width(tryLine, font) <= maxWidth) { line = tryLine; continue; }
                if (line.Length == 0) { line = Fit(words[i], font, maxWidth); continue; }   // one word wider than the line
                if (lines.Count == maxLines - 1)
                {
                    // last line: everything left, cut
                    lines.Add(Fit(string.Join(" ", words, i - CountWords(line), words.Length - i + CountWords(line)), font, maxWidth));
                    return lines;
                }
                lines.Add(line);
                line = words[i];
            }
            if (line.Length > 0) lines.Add(line);
            return lines;
        }

        private static int CountWords(string s) => s.Split(' ').Length;
    }
}
