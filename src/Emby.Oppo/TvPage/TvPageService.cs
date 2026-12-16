using System;
using System.Collections.Generic;
using System.Linq;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Services;

namespace Emby.Oppo.TvPage
{
    // ---- The Emby page on the player's TV. SERVER in the patch's server.conf is http://EMBY:PORT/emby/Oppo/Patch, so the
    // helper (dac71.sh watch) lands here with "$SERVER/api/tv/...". No Emby account (the player has none): the routes are
    // for the configured players' addresses only.

    [Route("/Oppo/Patch/api/tv/scene", "GET", Summary = "The player's TV page: its current scene (200) or nothing new (204)")]
    [Unauthenticated]
    public sealed class TvSceneRequest
    {
        public string Lang { get; set; }
        public string Scene { get; set; }
    }

    [Route("/Oppo/Patch/api/tv/key", "POST", Summary = "The player's TV page: a key pressed on the remote (JSON {key, item, section})")]
    [Unauthenticated]
    public sealed class TvKeyRequest
    {
        public string Key { get; set; }
        public string Item { get; set; }
        public string Section { get; set; }
    }

    [Route("/Oppo/Patch/api/tv/reopen", "GET", Summary = "The player's TV page: nothing to reopen (always 204)")]
    [Unauthenticated]
    public sealed class TvReopenRequest { public string V { get; set; } }

    [Route("/Oppo/Patch/api/tv/nowplaying", "GET", Summary = "The player's TV page: no stock now-playing page (always 204)")]
    [Unauthenticated]
    public sealed class TvNowPlayingRequest { }

    /// <summary>The engine of the page and its Emby parts, made once per Emby start.</summary>
    internal static class TvPageHost
    {
        private static readonly object Lock = new object();
        private static TvPageEngine _engine;

        public static TvPageEngine Engine(ILibraryManager library, IUserManager users, IUserDataManager userData, ISessionManager sessions,
            IUserViewManager views, ILogger logger)
        {
            lock (Lock)
            {
                if (_engine == null)
                {
                    var catalog = new EmbyCatalog(library, users, userData, views, logger);
                    _engine = new TvPageEngine(catalog, new EmbyLauncher(sessions, library, logger));
                }
                return _engine;
            }
        }

        /// <summary>The addresses of the configured players (main and additional).</summary>
        public static List<string> Players()
        {
            var config = Plugin.Instance?.Configuration;
            var list = new List<string>();
            if (config == null) return list;
            if (!string.IsNullOrWhiteSpace(config.OppoAddress)) list.Add(config.OppoAddress);
            foreach (var p in config.ExtraPlayers ?? Array.Empty<PlayerSettings>())
                if (p != null && !string.IsNullOrWhiteSpace(p.Address)) list.Add(p.Address);
            return list;
        }
    }

    public sealed class TvPageService : IService, IRequiresRequest
    {
        private readonly ILibraryManager _library;
        private readonly IUserManager _users;
        private readonly IUserDataManager _userData;
        private readonly ISessionManager _sessions;
        private readonly IUserViewManager _views;
        private readonly ILogger _logger;
        private readonly IHttpResultFactory _resultFactory;

        public TvPageService(ILibraryManager library, IUserManager users, IUserDataManager userData, ISessionManager sessions,
            IUserViewManager views, ILogManager logManager, IHttpResultFactory resultFactory)
        {
            _library = library; _users = users; _userData = userData; _sessions = sessions; _views = views;
            _logger = logManager.GetLogger("Oppo");
            _resultFactory = resultFactory;
        }

        public IRequest Request { get; set; }

        /// <summary>The configured player this request comes from, or throws (403 for the others).</summary>
        private string Player()
        {
            string player = TvPageAccess.Player(Request.RemoteIp?.ToString(), TvPageHost.Players());
            if (player == null)
            {
                _logger.Debug("OPPO TV page: refused {0}", Request.RemoteIp);
                throw new System.Security.SecurityException("not a configured player");
            }
            return player;
        }

        private TvPageEngine Engine => TvPageHost.Engine(_library, _users, _userData, _sessions, _views, _logger);

        public object Get(TvSceneRequest request)
        {
            string player = Player();
            bool fr = string.Equals((request.Lang ?? "").Trim(), "fr", StringComparison.OrdinalIgnoreCase);
            string scene = Engine.Scene(player, fr, request.Scene, EmbyBase());
            if (scene == null) return NoContent();
            return PatchResults.Text(_resultFactory, Request, scene);
        }

        public object Post(TvKeyRequest request)
        {
            string player = Player();
            Engine.Key(player, request.Key, request.Item, request.Section);
            return PatchResults.Text(_resultFactory, Request, "ok\n");
        }

        public object Get(TvReopenRequest request) { Player(); return NoContent(); }

        public object Get(TvNowPlayingRequest request) { Player(); return NoContent(); }

        /// <summary>"http://host:port/emby" as the player reached us (its Host header), else from the server's own address.</summary>
        private string EmbyBase()
        {
            string host = null;
            try { host = Request.Headers.Get("Host"); } catch (Exception) { }
            if (string.IsNullOrWhiteSpace(host))
            {
                int port = 8096;
                try { port = L10n.ServerConfig?.Configuration?.HttpServerPortNumber ?? 8096; } catch (Exception) { }
                host = (OppoEntryPoint.Current?.ServerAddress ?? "localhost") + ":" + port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            return "http://" + host.Trim() + "/emby";
        }

        private object NoContent()
        {
            try { Request.Response.StatusCode = 204; } catch (Exception) { }
            return null;
        }
    }
}
