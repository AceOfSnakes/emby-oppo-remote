using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Emby.Oppo.TvPage
{
    /// <summary>One page on the player's screen: the tab's list, a collection, or a film's page.</summary>
    internal sealed class TvFrame
    {
        public string Kind = "list";        // list, coll, film
        public string Id = "";              // film / collection id
        public int Tab;                     // list: 0 home, 1..n libraries, n+1 history
        public int Filter;                  // list: the library's filter
        public int Off;                     // first visible row of the grid
        public string Focus = "";           // the item the player's focus frame is on (it tells us)
        public int Ver;                     // film: the chosen version (index in TvFilm.Versions, 0 = Emby's first)
        public int Part;                    // film: the chosen disc (index in TvFilm.Parts, 0 = first)
        public int VerOff, DiscOff;         // film: first version / disc pill shown in its row (long rows scroll)
        public string Pick = "";            // fpick (the choice list opened from a filter chip): "gen" or "dec"
        public string Genre = "";           // list: the genre chosen with the Genre chip ("" = all)
        public int Decade;                  // list: the decade chosen with the Decade chip (1980, 1990...; 0 = all)
    }

    /// <summary>What the page remembers of one player (by address): where it is, and the scene it last sent.</summary>
    internal sealed class TvPlayerState
    {
        public TvFrame Root = new TvFrame();
        public readonly List<TvFrame> Stack = new List<TvFrame>();
        public TvFrame Top => Stack.Count > 0 ? Stack[Stack.Count - 1] : Root;
        // A focus that rests on a tab or a filter chip changes the section after TabRest (moving along the tabs must not
        // rebuild the page at each step).
        public int PendingTab = -1, PendingFilter = -1;
        public DateTime PendingAt;
        public string PlayingTitle, PlayingNote;
        public DateTime PlayingUntil;
        /// <summary>"exit &lt;token&gt;" in the scene until ExitUntil: RETURN pressed on the tab bar closes the page.</summary>
        public string ExitToken;
        public DateTime ExitUntil;
        public string Version = "";
        public string LastBody = "";
        public int Counter;
        public DateTime Seen;
        /// <summary>"http://host:port/emby": where the player reaches Emby (the address of its own request).</summary>
        public string ImageBase = "";
    }

    /// <summary>
    /// The Emby page on the player's TV: per player (by its address), the state, the keys and the scene to show. No
    /// Emby type in here: the data comes through <see cref="ITvCatalog"/>, a movie starts through <see cref="ITvLauncher"/>.
    /// Scenes: <see cref="TvPageViews"/>.
    /// </summary>
    internal sealed partial class TvPageEngine
    {
        private readonly ITvCatalog _catalog;
        private readonly ITvLauncher _launcher;
        private readonly Func<DateTime> _now;
        private readonly object _lock = new object();
        private readonly Dictionary<string, TvPlayerState> _states = new Dictionary<string, TvPlayerState>(StringComparer.Ordinal);
        private readonly string _epoch = Guid.NewGuid().ToString("N").Substring(0, 5);

        /// <summary>How long a focus rests on a tab or a filter before the page follows.</summary>
        public TimeSpan TabRest = TimeSpan.FromMilliseconds(300);
        /// <summary>How long "playback started" stays on screen before the film's page is back.</summary>
        public TimeSpan PlayingShown = TimeSpan.FromSeconds(12);

        public TvPageEngine(ITvCatalog catalog, ITvLauncher launcher, Func<DateTime> clock = null)
        {
            _catalog = catalog;
            _launcher = launcher;
            _now = clock ?? (() => DateTime.UtcNow);
        }

        /// <summary>The state of one player (tests).</summary>
        internal TvPlayerState StateOf(string player)
        {
            lock (_lock) return Get(player);
        }

        private TvPlayerState Get(string player)
        {
            if (!_states.TryGetValue(player ?? "", out var s))
            {
                if (_states.Count > 16) foreach (var k in _states.Where(kv => _now() - kv.Value.Seen > TimeSpan.FromHours(6)).Select(kv => kv.Key).ToList()) _states.Remove(k);
                s = new TvPlayerState { Root = new TvFrame { Focus = "r0c0" } };
                _states[player ?? ""] = s;
            }
            s.Seen = _now();
            return s;
        }

        // ---------------------------------------------------------------- scene

        /// <summary>
        /// The scene for a player, or null when it did not change since <paramref name="haveVersion"/> (the helper's 204).
        /// </summary>
        public string Scene(string player, bool fr, string haveVersion, string imageBase = "")
        {
            HoldForRest(player);
            lock (_lock)
            {
                var s = Get(player);
                s.ImageBase = (imageBase ?? "").TrimEnd('/');
                Settle(s);
                Normalize(s);
                var snap = _catalog.Snapshot();
                var writer = new SceneWriter();
                TvPageViews.Build(writer, s, snap, _catalog, fr, _now());
                string body = writer.Body();
                // the language is part of the body (texts), so a change of language is a new version too
                if (body != s.LastBody || string.IsNullOrEmpty(s.Version))
                {
                    s.LastBody = body;
                    s.Counter++;
                    s.Version = _epoch + "-" + s.Counter.ToString(CultureInfo.InvariantCulture);
                }
                if (!string.IsNullOrEmpty(haveVersion) && haveVersion == s.Version) return null;
                return writer.Build(s.Version);
            }
        }

        /// <summary>
        /// The helper fetches the scene at once after each key and then only every second. A focus resting on a tab or chip
        /// would so show its page a full second later: the request is held (at most <see cref="TabRest"/> + a little) until the
        /// rest is over, then answers with the new page. Off in tests (their clock is fake).
        /// </summary>
        public bool HoldScene = true;

        private void HoldForRest(string player)
        {
            if (!HoldScene) return;
            var limit = DateTime.UtcNow + TabRest + TimeSpan.FromMilliseconds(100);
            while (DateTime.UtcNow < limit)
            {
                TimeSpan left;
                lock (_lock)
                {
                    var s = Get(player);
                    if (s.PendingTab < 0 && s.PendingFilter < 0) return;
                    left = TabRest - (_now() - s.PendingAt);
                }
                if (left <= TimeSpan.Zero) return;
                System.Threading.Thread.Sleep((int)Math.Min(left.TotalMilliseconds + 2, 40));
            }
        }

        /// <summary>Applies what a resting focus asked, and ends "playback started".</summary>
        private void Settle(TvPlayerState s)
        {
            var now = _now();
            if ((s.PendingTab >= 0 || s.PendingFilter >= 0) && now - s.PendingAt >= TabRest)
            {
                if (s.PendingTab >= 0) GoTab(s, s.PendingTab, true);
                else if (s.PendingFilter >= 0 && s.Stack.Count == 0) SetFilter(s, s.PendingFilter);
                s.PendingTab = s.PendingFilter = -1;
            }
            if (s.PlayingTitle != null && now >= s.PlayingUntil) s.PlayingTitle = null;
            if (s.ExitToken != null && now >= s.ExitUntil) s.ExitToken = null;
        }

        // ---------------------------------------------------------------- keys

        /// <summary>A key from the player (POST /api/tv/key): <paramref name="item"/> is the focused item's name, or empty.</summary>
        public void Key(string player, string key, string item, string section)
        {
            lock (_lock)
            {
                var s = Get(player);
                Settle(s);
                Normalize(s);
                key = (key ?? "").ToLowerInvariant();
                item = item ?? "";
                if (key != "focus") s.ExitToken = null;
                var snap = _catalog.Snapshot();
                if (s.PlayingTitle != null && key != "red" && key != "green" && key != "yellow")
                {
                    if (key == "back" || key == "ok") s.PlayingTitle = null;      // back to the film's page
                    return;
                }
                switch (key)
                {
                    case "red": Reset(s); GoTab(s, 0); return;
                    case "green": Reset(s); GoTab(s, snap.Libraries.Count > 0 ? 1 : 0); return;
                    case "yellow": Reset(s); GoTab(s, snap.Libraries.Count + 1); return;
                    case "back": Back(s); return;
                    case "focus": OnFocus(s, item); return;
                    case "ok": OnOk(s, snap, player, item); return;
                    case "down": case "up": if (Vertical(s, snap, key, item)) return; Scroll(s, snap, key, item); return;
                    case "left": case "right": Sideways(s, snap, key, item); return;
                    default: return;        // blue, transport keys: nothing to do
                }
            }
        }

        private static void Reset(TvPlayerState s)
        {
            s.Stack.Clear();
            s.PendingTab = s.PendingFilter = -1;
            s.PlayingTitle = null;
        }

        private void GoTab(TvPlayerState s, int tab, bool focusTab = false)
        {
            s.Stack.Clear();
            s.Root = new TvFrame { Kind = "list", Tab = tab, Focus = focusTab ? "tab-" + tab.ToString(CultureInfo.InvariantCulture) : "r0c0" };
        }

        private static void SetFilter(TvPlayerState s, int filter)
        {
            s.Root.Filter = filter;
            s.Root.Off = 0;
            s.Root.Focus = "flt-" + filter.ToString(CultureInfo.InvariantCulture);
        }

        private static long _exitSeq = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        /// <summary>
        /// RETURN: a film or collection goes back to the list it came from; on a list, the focus goes to the current tab
        /// of the tab bar; RETURN on the tab bar closes the page ("exit" in the scene).
        /// </summary>
        private void Back(TvPlayerState s)
        {
            if (s.Stack.Count > 0) { s.Stack.RemoveAt(s.Stack.Count - 1); return; }
            if (s.Root.Kind != "list") return;
            string tab = "tab-" + s.Root.Tab.ToString(CultureInfo.InvariantCulture);
            if (s.Root.Focus != null && s.Root.Focus.StartsWith("tab-", StringComparison.Ordinal))
            {
                s.PendingTab = s.PendingFilter = -1;
                s.ExitToken = (++_exitSeq).ToString(CultureInfo.InvariantCulture);
                s.ExitUntil = _now() + TimeSpan.FromSeconds(5);
                return;
            }
            s.PendingTab = s.PendingFilter = -1;
            s.Root.Focus = tab;
            s.Root.Off = 0;                  // the tabs are items only at the top of the grid: scrolled, no item at all was left
        }

        /// <summary>
        /// A state that offers no item (the focus on a tab or a chip while the grid is scrolled: the tabs are items only at the
        /// top and the posters none while the focus is up there) would leave the player with nothing to move on. Back to the top.
        /// </summary>
        private static void Normalize(TvPlayerState s)
        {
            if (s.Stack.Count == 0 && s.Root.Kind == "list" && s.Root.Off != 0 && s.Root.Focus != null
                && (s.Root.Focus.StartsWith("tab-", StringComparison.Ordinal) || s.Root.Focus.StartsWith("flt-", StringComparison.Ordinal)))
                s.Root.Off = 0;
        }

        private static bool Num(string s, string prefix, out int n)
        {
            n = 0;
            return s.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(s.Substring(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out n);
        }

        private void OnFocus(TvPlayerState s, string item)
        {
            if (item.Length == 0) return;
            var top = s.Top;
            top.Focus = item;
            if (top.Kind == "film" && ChoiceItem(item, out bool isVer, out int pick))
            {
                // the version / disc row: moving along it chooses (the scene holds this row's items only, so a focus event is
                // always a move within the row)
                if (isVer) top.Ver = pick; else top.Part = pick;
                s.PendingTab = s.PendingFilter = -1;
                return;
            }
            if (s.Stack.Count == 0 && Num(item, "tab-", out int tab))
            {
                if (tab != s.Root.Tab) { s.PendingTab = tab; s.PendingFilter = -1; s.PendingAt = _now(); }
                else s.PendingTab = -1;
            }
            else if (s.Stack.Count == 0 && Num(item, "flt-", out int flt))
            {
                if (flt != s.Root.Filter) { s.PendingFilter = flt; s.PendingTab = -1; s.PendingAt = _now(); }
                else s.PendingFilter = -1;
            }
            else { s.PendingTab = s.PendingFilter = -1; }
        }

        private void OnOk(TvPlayerState s, TvSnapshot snap, string player, string item)
        {
            if (Num(item, "tab-", out int tab) && s.Stack.Count == 0) { s.PendingTab = s.PendingFilter = -1; GoTab(s, tab, true); return; }
            if (Num(item, "flt-", out int flt) && s.Stack.Count == 0)
            {
                s.PendingTab = s.PendingFilter = -1;
                SetFilter(s, flt);
                var lib0 = TvPageViews.LibraryOfRoot(s.Root, snap);
                var fl = lib0 == null ? null : TvPageViews.Filters(lib0.Type, false);
                string key = fl != null && flt >= 0 && flt < fl.Count ? fl[flt].Key : "all";
                if (key == "genre" || key == "decade")      // these two open a list to choose from
                    s.Stack.Add(new TvFrame { Kind = "fpick", Pick = key == "genre" ? "gen" : "dec", Focus = "o-0" });
                return;
            }
            var top = s.Top;
            if (top.Kind != "film" && TvPageViews.ParseCard(item, out int row, out int col))
            {
                var film = TvPageViews.CardFilm(s, snap, row, col);
                if (film == null) return;
                top.Focus = item;
                s.Stack.Add(new TvFrame { Kind = film.IsCollection ? "coll" : "film", Id = film.Id, Focus = film.IsCollection ? "r0c0" : "b-0" });
                return;
            }
            if (top.Kind == "fpick" && Num(item, "o-", out int fo))
            {
                var lib1 = TvPageViews.LibraryOfRoot(s.Root, snap);
                var options = lib1 == null ? new List<KeyValuePair<string, string>>() : TvPageViews.FilterOptions(lib1, top.Pick, false);
                int abs = top.Off + fo;
                if (abs >= 0 && abs < options.Count)
                {
                    if (top.Pick == "gen") s.Root.Genre = options[abs].Key;
                    else s.Root.Decade = int.TryParse(options[abs].Key, NumberStyles.None, CultureInfo.InvariantCulture, out int dec) ? dec : 0;
                    s.Root.Off = 0;
                }
                s.Stack.RemoveAt(s.Stack.Count - 1);
                return;
            }
            // the version / disc row: OK on a pill chooses it (the page shows it at once; the focus stays)
            if (top.Kind == "film" && ChoiceItem(item, out bool vOk, out int pk))
            {
                var film = snap.Find(top.Id);
                if (film == null || pk >= (vOk ? film.Versions.Count : film.Parts.Count)) return;
                if (vOk) top.Ver = pk; else top.Part = pk;
                top.Focus = item;
                return;
            }
            if (top.Kind == "film" && Num(item, "b-", out int b))
            {
                var film = snap.Find(top.Id);
                if (film == null) return;
                int ver = TvPageViews.Clamp(top.Ver, film.Versions.Count), part = TvPageViews.Clamp(top.Part, film.Parts.Count);
                var buttons = TvPageViews.Buttons(film.WithVersion(ver), film.Parts.Count);
                if (b < 0 || b >= buttons.Count) return;
                var mode = buttons[b].Mode;
                long ticks = mode == LaunchMode.Resume ? film.PositionTicks : 0;
                // as the web remote: the chosen version's MediaSourceId always; a fresh start of a multi-disc movie names the disc,
                // a resume leaves it to the plugin (it finds the disc from the resume point)
                string source = film.Versions.Count > 1 ? film.Versions[ver].Id : null;
                int? disc = film.Parts.Count > 1 && mode != LaunchMode.Resume ? (int?)part : null;
                bool ok = _launcher != null && _launcher.Launch(player, film.Id, mode, ticks, source, disc);
                s.PlayingTitle = film.Title;
                s.PlayingNote = ok ? (mode == LaunchMode.Resume ? "resume" : mode == LaunchMode.MainMovie ? "main" : "play") : "failed";
                s.PlayingUntil = _now() + PlayingShown;
            }
        }

        /// <summary>"v-3" / "d-1": a pill of the film page's version / disc row.</summary>
        private static bool ChoiceItem(string item, out bool version, out int index)
        {
            version = item.StartsWith("v-", StringComparison.Ordinal);
            index = 0;
            return (version || item.StartsWith("d-", StringComparison.Ordinal)) && Num(item, version ? "v-" : "d-", out index);
        }

        /// <summary>
        /// Left / right reached the end of what the scene shows (the player had no item that way): in a long version / disc row
        /// the window slides, the next pill is chosen and takes the focus.
        /// </summary>
        private void Sideways(TvPlayerState s, TvSnapshot snap, string key, string item)
        {
            var top = s.Top;
            if (top.Kind != "film" || !ChoiceItem(item, out bool ver, out int k)) return;
            var film = snap.Find(top.Id);
            if (film == null) return;
            int n = ver ? film.Versions.Count : film.Parts.Count;
            int next = key == "right" ? k + 1 : k - 1;
            if (next < 0 || next >= n) return;
            if (ver) top.Ver = next; else top.Part = next;
            top.Focus = (ver ? "v-" : "d-") + next.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Up / down between the tab bar, the filter chips and the first poster row: the scene holds one row's items at a
        /// time (TvPageViews.Group), so the player sends the key and the focus moves here. True when it was handled.
        /// </summary>
        private bool Vertical(TvPlayerState s, TvSnapshot snap, string key, string item)
        {
            if (s.Top.Kind == "film") return FilmVertical(s, snap, key, item);
            if (TvPageViews.Group(s) == "" ) return false;
            bool pills = TvPageViews.HasPills(s, snap);
            string flt = "flt-" + s.Root.Filter.ToString(CultureInfo.InvariantCulture);
            if (key == "up" && Num(item, "flt-", out _))
            {
                if (s.PendingFilter >= 0) { SetFilter(s, s.PendingFilter); s.PendingFilter = -1; }
                s.PendingTab = -1;
                s.Root.Focus = "tab-" + s.Root.Tab.ToString(CultureInfo.InvariantCulture);
                return true;
            }
            if (key == "up" && TvPageViews.ParseCard(item, out int r, out _) && r == 0 && s.Root.Off == 0)
            {
                s.Root.Focus = pills ? "flt-" + s.Root.Filter.ToString(CultureInfo.InvariantCulture) : "tab-" + s.Root.Tab.ToString(CultureInfo.InvariantCulture);
                return true;
            }
            if (key == "down" && (Num(item, "tab-", out _) || Num(item, "flt-", out _)))
            {
                if (s.PendingTab >= 0) { GoTab(s, s.PendingTab); s.PendingTab = -1; }
                else if (s.PendingFilter >= 0) { SetFilter(s, s.PendingFilter); s.PendingFilter = -1; }
                bool onTab = Num(item, "tab-", out _);
                pills = TvPageViews.HasPills(s, snap);
                flt = "flt-" + s.Root.Filter.ToString(CultureInfo.InvariantCulture);
                if (onTab && pills) { s.Root.Focus = flt; return true; }
                if (TvPageViews.RowCount(s, snap) == 0) return true;       // nothing below: stay
                s.Root.Focus = "r0c0";
                return true;
            }
            return false;
        }

        /// <summary>
        /// Film page: up / down between the version row, the disc row and the buttons (each row alone holds the player's items).
        /// Entering a row lands on its chosen pill (or the first button), so passing through changes nothing.
        /// </summary>
        private bool FilmVertical(TvPlayerState s, TvSnapshot snap, string key, string item)
        {
            var top = s.Top;
            var film = snap.Find(top.Id);
            if (film == null) return false;
            var rows = new List<string>();
            if (film.Versions.Count > 1) rows.Add("v");
            if (film.Parts.Count > 1) rows.Add("d");
            rows.Add("b");
            int at = rows.IndexOf(TvPageViews.FilmGroup(item, film.Versions.Count > 1, film.Parts.Count > 1));
            int to = at + (key == "down" ? 1 : -1);
            if (at < 0 || to < 0 || to >= rows.Count) return true;
            top.Focus = rows[to] == "v" ? "v-" + TvPageViews.Clamp(top.Ver, film.Versions.Count).ToString(CultureInfo.InvariantCulture)
                : rows[to] == "d" ? "d-" + TvPageViews.Clamp(top.Part, film.Parts.Count).ToString(CultureInfo.InvariantCulture) : "b-0";
            return true;
        }

        /// <summary>The player moved off the grid's top or bottom row: shift the window by a row.</summary>
        private void Scroll(TvPlayerState s, TvSnapshot snap, string key, string item)
        {
            var top = s.Top;
            if (top.Kind == "film") return;
            if (top.Kind == "fpick")             // the window of a long choice list
            {
                var libp = TvPageViews.LibraryOfRoot(s.Root, snap);
                int total = libp == null ? 0 : TvPageViews.FilterOptions(libp, top.Pick, false).Count;
                if (!Num(item, "o-", out int k)) return;
                int shown = Math.Min(total, TvPageViews.FPickRows);
                if (key == "down" && k == shown - 1 && top.Off + k < total - 1) top.Off++;
                else if (key == "up" && k == 0 && top.Off > 0) top.Off--;
                return;
            }
            if (!TvPageViews.ParseCard(item, out int vr, out int vc)) return;
            int rows = TvPageViews.RowCount(s, snap);
            int visible = TvPageViews.VisibleRows;
            if (key == "down" && vr == visible - 1 && top.Off + vr < rows - 1) top.Off++;
            else if (key == "up" && vr == 0 && top.Off > 0) top.Off--;
            else return;
            // keep the focus on the same screen row, at the nearest column that has a film
            int abs = top.Off + vr;
            int count = TvPageViews.RowItems(s, snap, abs)?.Count ?? 0;
            if (count > 0) top.Focus = "r" + vr.ToString(CultureInfo.InvariantCulture) + "c" + Math.Min(vc, count - 1).ToString(CultureInfo.InvariantCulture);
        }
    }
}
