using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Emby.Oppo.Oppo;
using Emby.Oppo.TvPage;

namespace Emby.Oppo.TvTests
{
    /// <summary>
    /// What the player patch (dac71.sh, install.sh, update.sh of the patch with the Emby tile) expects of the plugin:
    /// emby.conf, the criterion for the tile, and the routes the helper calls under EMBY= (= the update base, SERVER).
    /// </summary>
    internal static class PatchChecks
    {
        private static void Check(bool ok, string what) => Program.Check(ok, what);

        private static Dictionary<string, byte[]> Patch(bool tile, string installText = "VERSION=1.6.0\n# emby.conf\n")
        {
            var files = new Dictionary<string, byte[]>
            {
                ["install.sh"] = Encoding.UTF8.GetBytes(installText),
                ["oppo-dac71/dac71.sh"] = new byte[] { 1 },
            };
            if (tile) files["oppo-dac71/tile-emby.png"] = new byte[] { 2 };
            return files;
        }

        public static void Run(TvPageEngine engine)
        {
            const string server = "http://192.0.2.5:8096/emby/Oppo/Patch";

            // emby.conf: one http line EMBY=<the update base>, as dac71.sh reads it (last EMBY= line, CR and blanks removed)
            string conf = PlayerPatch.EmbyConf(server);
            var lines = conf.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Check(lines.Last() == "EMBY=" + server && lines.Count(l => l.StartsWith("EMBY=")) == 1 && conf.EndsWith("\n"), "emby.conf: a single EMBY= line with the update base");
            Check(server.StartsWith("http://") && !conf.Contains("https"), "emby.conf: http only");

            // the criterion: the icon in the bundle and an installer that knows emby.conf (not the version)
            Check(PlayerPatch.HasTile(Patch(true)), "tile: icon + installer that names emby.conf");
            Check(!PlayerPatch.HasTile(Patch(false)), "no tile: no icon");
            Check(!PlayerPatch.HasTile(Patch(true, "VERSION=1.6.0\n")), "no tile: an installer that does not know emby.conf");
            Check(!PlayerPatch.HasTile(Patch(false, "VERSION=1.5.9\napp=emby\n")) && !PlayerPatch.HasTile(null), "no tile: older patch, nothing");
            Check(PlayerPatch.HasTile(Patch(true, "VERSION=1.6.0\n# emby.conf\n")) == PlayerPatch.HasTile(Patch(true, "VERSION=9.9.9\n# emby.conf\n")), "tile: the version does not decide");

            // the stick
            var stick = PlayerPatch.StickFiles(Patch(true), server);
            Check(Encoding.ASCII.GetString(stick["oppo-dac71/emby.conf"]) == conf, "stick (tile): emby.conf next to server.conf");
            Check(Encoding.ASCII.GetString(stick["oppo-dac71/server.conf"]).Contains("SERVER=" + server) && stick.ContainsKey("oppo-dac71/menu.conf") && stick.ContainsKey("oppo-dac71/menu.off") && stick.ContainsKey("oppo-dac71/mch.off"), "stick: server.conf, menu.conf, menu.off, mch.off as before");
            Check(!PlayerPatch.StickFiles(Patch(false), server).ContainsKey("oppo-dac71/emby.conf"), "stick (no tile): no emby.conf");
            var withAll = Patch(true); withAll["all.sh"] = new byte[] { 3 };
            Check(!PlayerPatch.StickFiles(withAll, server).ContainsKey("all.sh"), "stick: no all.sh");

            // the SSH install script
            string withTile = PlayerPatch.InstallScript(server + "/api/oppo-patch/bundle.tar.gz", "d41d8cd98f00b204e9800998ecf8427e", server, true);
            string without = PlayerPatch.InstallScript(server + "/api/oppo-patch/bundle.tar.gz", "d41d8cd98f00b204e9800998ecf8427e", server, false);
            Check(withTile.Contains("EMBY=" + server) && withTile.Contains("> AutoScript/oppo-dac71/emby.conf"), "install script (tile): writes emby.conf");
            Check(!without.Contains("emby.conf") && !without.Contains("EMBY="), "install script (no tile): nothing about emby.conf");
            Check(withTile.IndexOf("emby.conf", StringComparison.Ordinal) < withTile.IndexOf("install.sh\n", withTile.IndexOf("DAC71_SRC", StringComparison.Ordinal), StringComparison.Ordinal), "install script: emby.conf written before the installer runs");

            // the routes the helper calls: $EMBY + /api/tv/... with EMBY = <host>/emby/Oppo/Patch
            Route("/Oppo/Patch/api/tv/scene", "GET", typeof(TvSceneRequest));
            Route("/Oppo/Patch/api/tv/key", "POST", typeof(TvKeyRequest));
            Route("/Oppo/Patch/api/tv/reopen", "GET", typeof(TvReopenRequest));
            Route("/Oppo/Patch/api/tv/nowplaying", "GET", typeof(TvNowPlayingRequest));
            Check(typeof(TvSceneRequest).GetProperty("Lang") != null && typeof(TvSceneRequest).GetProperty("Scene") != null, "scene route: query parameters lang and scene");
            Check(new[] { "Key", "Item", "Section" }.All(n => typeof(TvKeyRequest).GetProperty(n) != null), "key route: JSON body {key, item, section}");

            // what the helper does with a scene: version line, get lines with full http:// URLs, no "src" line (it adds its own)
            string scene = engine.Scene("192.0.2.10", true, null, "http://192.0.2.5:8096/emby");
            var all = scene.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Check(all[0].StartsWith("scene ") && all[0].Substring(6).All(c => char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '-'), "scene: first line 'scene <version>', characters the helper keeps");
            Check(!all.Any(l => l.StartsWith("src ")), "scene: no src line (the helper writes it)");
            var gets = all.Where(l => l.StartsWith("get ")).Select(l => l.Split(' ')).ToList();
            Check(gets.Count > 0 && gets.All(g => g.Length >= 3 && g[2].StartsWith("http://192.0.2.5:8096/emby/")), "scene: every get has a full http:// URL (a /path would go under the patch's route, not Emby's)");
            Check(gets.All(g => g[1].All(c => char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '-') && g[1].Length <= 39), "scene: get file names within what the helper keeps (A-Za-z0-9._-, 39)");
            string version = all[0].Substring(6);
            Check(engine.Scene("192.0.2.10", true, version, "http://192.0.2.5:8096/emby") == null, "scene: the version the helper sends back gives 204");
        }

        // Emby's assemblies are not loadable in the bench: the route attributes are read from the source of the service
        private static string _source;
        private static string Source()
        {
            if (_source != null) return _source;
            for (var d = new System.IO.DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            {
                string f = System.IO.Path.Combine(d.FullName, "src", "Emby.Oppo", "TvPage", "TvPageService.cs");
                if (System.IO.File.Exists(f)) return _source = System.IO.File.ReadAllText(f);
            }
            return _source = "";
        }

        private static void Route(string path, string verb, Type type)
        {
            var m = System.Text.RegularExpressions.Regex.Match(Source(), "\\[Route\\(\"" + System.Text.RegularExpressions.Regex.Escape(path) + "\", \"" + verb + "\"[^\\]]*\\]\\s*\\[Unauthenticated\\]\\s*public sealed class " + type.Name + @"\b");
            Check(m.Success, "route " + verb + " " + path + " (" + type.Name + ", no Emby account: the player has none; refused unless from a configured player)");
        }
    }
}
