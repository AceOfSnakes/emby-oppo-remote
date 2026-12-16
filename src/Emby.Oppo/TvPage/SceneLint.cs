using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Emby.Oppo.TvPage
{
    /// <summary>
    /// Checks a scene text against what the player patch accepts (scene.md): the slot counts, the 16 KB, 199 bytes a text,
    /// name syntax, rectangles on the screen, and that every picture used has a download line. An empty list = valid.
    /// </summary>
    internal static class SceneLint
    {
        private static readonly string[] Fonts = { "s0", "s1", "s2", "d0", "d1", "d2", "b0", "b1", "b2" };

        private static bool NameOk(string s, int max)
        {
            if (string.IsNullOrEmpty(s) || s.Length > max) return false;
            foreach (char c in s) if (!(c < 128 && (char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '-'))) return false;
            return true;
        }

        private static bool ColourOk(string s)
        {
            if (s == null || s.Length != 8) return false;
            foreach (char c in s) if (!Uri.IsHexDigit(c)) return false;
            return true;
        }

        public static List<string> Check(string scene)
        {
            var errors = new List<string>();
            int bytes = Encoding.UTF8.GetByteCount(scene);
            if (bytes > SceneLimits.Bytes) errors.Add("scene is " + bytes + " bytes (max " + SceneLimits.Bytes + ")");
            var lines = scene.Split('\n');
            if (lines.Length == 0 || !lines[0].StartsWith("scene ", StringComparison.Ordinal)) { errors.Add("first line is not 'scene <version>'"); return errors; }
            string version = lines[0].Substring(6);
            if (!NameOk(version, 39) && !(version.Length > 0 && version.Length <= 39 && version.IndexOf(' ') < 0)) errors.Add("bad version token '" + version + "'");

            var gets = new Dictionary<string, string>(StringComparer.Ordinal);
            var imgSlots = new HashSet<int>(); var boxSlots = new HashSet<int>(); var txtSlots = new HashSet<int>();
            var imgFiles = new List<string>(); var items = new HashSet<string>(StringComparer.Ordinal);
            int nItems = 0; string focus = null;
            for (int ln = 1; ln < lines.Length; ln++)
            {
                string l = lines[ln];
                if (l.Length == 0) continue;
                string at = "line " + (ln + 1) + ": ";
                var w = l.Split(' ');
                int I(int i) => i < w.Length && int.TryParse(w[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : int.MinValue;
                switch (w[0])
                {
                    case "get":
                        if (w.Length != 3 || !NameOk(w[1], SceneLimits.FileName)) errors.Add(at + "bad get line");
                        else if (!(w[2].StartsWith("http://", StringComparison.Ordinal) || w[2].StartsWith("/api/", StringComparison.Ordinal))) errors.Add(at + "get url must be http:// or /api/...");
                        else if (!gets.ContainsKey(w[1])) gets[w[1]] = w[2];
                        break;
                    case "img":
                    {
                        int n = I(1), x = I(2), y = I(3), ww = I(4), hh = I(5);
                        if (w.Length < 7 || n < 0 || n >= SceneLimits.Images) errors.Add(at + "bad image slot");
                        else if (!imgSlots.Add(n)) errors.Add(at + "image slot " + n + " twice");
                        if (w.Length >= 7)
                        {
                            if (ww <= 0 || hh <= 0 || ww > 1920 || hh > 1080) errors.Add(at + "image size out of 1..1920 x 1..1080");
                            if (x < 0 || y < 0 || x + ww > SceneLimits.Width || y + hh > SceneLimits.Height) errors.Add(at + "image outside the screen");
                            imgFiles.Add(w[6]);
                        }
                        break;
                    }
                    case "box":
                    case "bar":
                    {
                        int n = I(1), x = I(2), y = I(3), ww = I(4), hh = I(5);
                        if (w.Length < 7 || n < 0 || n >= SceneLimits.Boxes) errors.Add(at + "bad box slot");
                        else if (!boxSlots.Add(n)) errors.Add(at + "box slot " + n + " twice");
                        if (w.Length >= 7)
                        {
                            if (!ColourOk(w[6])) errors.Add(at + "bad colour");
                            if (ww <= 0 || hh <= 0 || x < 0 || y < 0 || x + ww > SceneLimits.Width || y + hh > SceneLimits.Height) errors.Add(at + "box outside the screen");
                        }
                        break;
                    }
                    case "txt":
                    {
                        int n = I(1), x = I(2), y = I(3), ww = I(4), hh = I(5);
                        if (w.Length < 10 || n < 0 || n >= SceneLimits.Texts) { errors.Add(at + "bad text line"); break; }
                        if (!txtSlots.Add(n)) errors.Add(at + "text slot " + n + " twice");
                        if (Array.IndexOf(Fonts, w[6]) < 0) errors.Add(at + "unknown font " + w[6]);
                        if (!ColourOk(w[7])) errors.Add(at + "bad colour");
                        if (w[8] != "l" && w[8] != "c" && w[8] != "r") errors.Add(at + "bad alignment");
                        if (ww <= 0 || hh <= 0 || x < 0 || y < 0 || x + ww > SceneLimits.Width || y + hh > SceneLimits.Height) errors.Add(at + "text box outside the screen");
                        int start = 0; for (int k = 0; k < 9; k++) start = l.IndexOf(' ', start) + 1;
                        string text = l.Substring(start);
                        if (Encoding.UTF8.GetByteCount(text) > SceneLimits.TextBytes) errors.Add(at + "text over 199 bytes");
                        break;
                    }
                    case "item":
                        nItems++;
                        if (w.Length < 6 || !NameOk(w[5], SceneLimits.ItemName)) errors.Add(at + "bad item line");
                        else
                        {
                            if (!items.Add(w[5])) errors.Add(at + "item name '" + w[5] + "' twice");
                            if (w.Length > 6 && w[6] != "f" && w[6] != "n" && w[6] != "o") errors.Add(at + "bad item style");
                            int x = I(1), y = I(2), ww = I(3), hh = I(4);
                            if (ww <= 0 || hh <= 0 || x < 0 || y < 0 || x + ww > SceneLimits.Width || y + hh > SceneLimits.Height) errors.Add(at + "item outside the screen");
                        }
                        break;
                    case "focus": focus = w.Length > 1 ? w[1] : null; break;
                    case "section": if (w.Length != 2) errors.Add(at + "bad section"); break;
                    case "return": if (w.Length != 2 || (w[1] != "close" && w[1] != "server")) errors.Add(at + "bad return"); break;
                    case "exit": if (w.Length != 2 || w[1].Length == 0 || w[1].Length > 39) errors.Add(at + "bad exit"); break;
                    case "hl": case "hlfill": case "hlround": case "hlring": break;
                    default: errors.Add(at + "line the page does not use: '" + w[0] + "'"); break;
                }
            }
            if (imgSlots.Count > SceneLimits.Images) errors.Add(imgSlots.Count + " images (max 24)");
            if (boxSlots.Count > SceneLimits.Boxes) errors.Add(boxSlots.Count + " boxes (max 16)");
            if (txtSlots.Count > SceneLimits.Texts) errors.Add(txtSlots.Count + " texts (max 64)");
            if (nItems > SceneLimits.Items) errors.Add(nItems + " items (max 64)");
            foreach (var f in imgFiles) if (!gets.ContainsKey(f)) errors.Add("image '" + f + "' has no get line");
            foreach (var kv in gets) if (!imgFiles.Contains(kv.Key)) errors.Add("get '" + kv.Key + "' is not used");
            if (focus != null && !items.Contains(focus)) errors.Add("focus '" + focus + "' is not an item");
            return errors;
        }

        /// <summary>The slot counts of a scene (images, boxes, texts, items), for reports.</summary>
        public static string Counts(string scene)
        {
            int i = 0, b = 0, t = 0, it = 0;
            foreach (var l in scene.Split('\n'))
            {
                if (l.StartsWith("img ", StringComparison.Ordinal)) i++;
                else if (l.StartsWith("box ", StringComparison.Ordinal) || l.StartsWith("bar ", StringComparison.Ordinal)) b++;
                else if (l.StartsWith("txt ", StringComparison.Ordinal)) t++;
                else if (l.StartsWith("item ", StringComparison.Ordinal)) it++;
            }
            return i + " img, " + b + " box, " + t + " txt, " + it + " item, " + Encoding.UTF8.GetByteCount(scene) + " bytes";
        }
    }
}
