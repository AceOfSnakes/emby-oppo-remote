using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Emby.Oppo.TvPage
{
    /// <summary>The player's limits on one scene (player patch, scene.md "Limits and costs").</summary>
    internal static class SceneLimits
    {
        public const int Images = 24, Boxes = 16, Texts = 64, Items = 64, Bytes = 16 * 1024, TextBytes = 199, FileName = 39, ItemName = 23, Hls = 8;
        public const int Width = 1920, Height = 1080;
    }

    /// <summary>
    /// Builds one scene: hands out the image / box / text slots and refuses (silently, counting) what would not fit,
    /// so a page can never produce a scene the player would reject. Lines come out in the order the player reads them.
    /// </summary>
    internal sealed class SceneWriter
    {
        private readonly List<string> _gets = new List<string>(), _imgs = new List<string>(), _boxes = new List<string>(),
            _txts = new List<string>(), _items = new List<string>();
        private readonly HashSet<string> _files = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _names = new HashSet<string>(StringComparer.Ordinal);

        public string Section = "home";
        public bool ReturnServer;
        public string Focus;
        /// <summary>"exit &lt;token&gt;": the page closes (digits; once per new token).</summary>
        public string ExitToken;
        /// <summary>The fill under a focused item of style "f" and its corner radius (default: a light veil, as the lists want).</summary>
        public uint HlFill = 0x40ffffff;
        public int HlRound = 40;
        /// <summary>Slots or lines that did not fit (a page that drops things shows it in tests).</summary>
        public int Dropped { get; private set; }

        public int ImageCount => _imgs.Count;
        public int BoxCount => _boxes.Count;
        public int TextCount => _txts.Count;
        public int ItemCount => _items.Count;
        public string FirstItem { get; private set; }
        public bool HasItem(string name) => _names.Contains(name);

        private static string Argb(uint c) => c.ToString("x8", CultureInfo.InvariantCulture);

        /// <summary>A picture at x, y, w x h. <paramref name="file"/> must be named by content; <paramref name="url"/> is a full http:// URL.</summary>
        public bool Img(int x, int y, int w, int h, string file, string url)
        {
            file = SafeFile(file);
            if (_imgs.Count >= SceneLimits.Images || string.IsNullOrEmpty(url)) { Dropped++; return false; }
            if (_files.Add(file)) _gets.Add("get " + file + " " + url);
            _imgs.Add(string.Format(CultureInfo.InvariantCulture, "img {0} {1} {2} {3} {4} {5}", _imgs.Count, x, y, w, h, file));
            return true;
        }

        public bool Box(int x, int y, int w, int h, uint argb, int radius = 0)
        {
            if (_boxes.Count >= SceneLimits.Boxes) { Dropped++; return false; }
            _boxes.Add(string.Format(CultureInfo.InvariantCulture, "box {0} {1} {2} {3} {4} {5}{6}", _boxes.Count, x, y, w, h, Argb(argb),
                radius > 0 ? " " + radius.ToString(CultureInfo.InvariantCulture) : ""));
            return true;
        }

        /// <summary>One line of text. <paramref name="align"/> l, c or r.</summary>
        public bool Txt(int x, int y, int w, int h, string font, uint argb, string text, char align = 'l')
        {
            text = TvText.Clean(text);
            if (text.Length == 0) return false;
            if (_txts.Count >= SceneLimits.Texts) { Dropped++; return false; }
            _txts.Add(string.Format(CultureInfo.InvariantCulture, "txt {0} {1} {2} {3} {4} {5} {6} {7} {8}", _txts.Count, x, y, w, h, font, Argb(argb), align, text));
            return true;
        }

        /// <summary>A place the focus goes. style "", "f" (fill), "n" (nothing) or "o" (capsule ring).</summary>
        public bool Item(int x, int y, int w, int h, string name, string style = "")
        {
            if (_items.Count >= SceneLimits.Items || name.Length > SceneLimits.ItemName || !_names.Add(name)) { Dropped++; return false; }
            if (FirstItem == null) FirstItem = name;
            _items.Add(string.Format(CultureInfo.InvariantCulture, "item {0} {1} {2} {3} {4}{5}", x, y, w, h, name, style.Length > 0 ? " " + style : ""));
            return true;
        }

        /// <summary>The scene text (version line included). Texts are dropped from the end if the 16 KB would be passed.</summary>
        public string Build(string version)
        {
            var sb = new StringBuilder();
            string body = Body(_txts.Count);
            int n = _txts.Count;
            while (Encoding.UTF8.GetByteCount(body) + version.Length + 8 > SceneLimits.Bytes && n > 0) { n--; Dropped++; body = Body(n); }
            sb.Append("scene ").Append(version).Append('\n').Append(body);
            return sb.ToString();
        }

        /// <summary>Everything after the version line (to tell whether a page changed).</summary>
        public string Body(int maxTexts = int.MaxValue)
        {
            var sb = new StringBuilder();
            sb.Append("section ").Append(Section).Append('\n');
            sb.Append(ReturnServer ? "return server\n" : "return close\n");
            if (!string.IsNullOrEmpty(ExitToken)) sb.Append("exit ").Append(ExitToken).Append('\n');
            sb.Append("hl ffffffff 5\nhlfill ").Append(Argb(HlFill)).Append("\nhlround ").Append(HlRound.ToString(CultureInfo.InvariantCulture)).Append("\nhlring 14\n");
            foreach (var l in _gets) sb.Append(l).Append('\n');
            foreach (var l in _imgs) sb.Append(l).Append('\n');
            foreach (var l in _boxes) sb.Append(l).Append('\n');
            for (int i = 0; i < _txts.Count && i < maxTexts; i++) sb.Append(_txts[i]).Append('\n');
            foreach (var l in _items) sb.Append(l).Append('\n');
            if (!string.IsNullOrEmpty(Focus) && _names.Contains(Focus)) sb.Append("focus ").Append(Focus).Append('\n');
            return sb.ToString();
        }

        /// <summary>Keeps A-Za-z0-9._- and cuts to 39 characters (keeping the tail: the content hash).</summary>
        public static string SafeFile(string file)
        {
            var sb = new StringBuilder();
            foreach (char c in file ?? "") sb.Append(c < 128 && (char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '-') ? c : '_');
            string s = sb.ToString();
            return s.Length <= SceneLimits.FileName ? s : s.Substring(s.Length - SceneLimits.FileName);
        }

        /// <summary>Keeps A-Za-z0-9._- (item names).</summary>
        public static string SafeName(string name)
        {
            var sb = new StringBuilder();
            foreach (char c in name ?? "") sb.Append(c < 128 && (char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '-') ? c : '_');
            string s = sb.ToString();
            return s.Length <= SceneLimits.ItemName ? s : s.Substring(0, SceneLimits.ItemName);
        }
    }
}
