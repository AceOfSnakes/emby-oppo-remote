using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Session;

namespace Emby.Oppo.TvPage
{
    /// <summary>
    /// Starts a movie on a player the way "Play on…" does: a PlayRequest handed to the player's own session controller
    /// (OppoSessionController), so the DLNA / disc / resume paths are exactly the existing ones. "Main movie only" asks for
    /// it first (valid 60 s, as the web remote does).
    /// </summary>
    internal sealed class EmbyLauncher : ITvLauncher
    {
        private readonly ISessionManager _sessions;
        private readonly ILibraryManager _library;
        private readonly ILogger _logger;

        public EmbyLauncher(ISessionManager sessions, ILibraryManager library, ILogger logger)
        {
            _sessions = sessions; _library = library; _logger = logger;
        }

        public bool Launch(string playerAddress, string filmId, LaunchMode mode, long startTicks, string mediaSourceId = null, int? part = null)
        {
            try
            {
                if (!long.TryParse(filmId, NumberStyles.Integer, CultureInfo.InvariantCulture, out long id)) return false;
                OppoSessionController controller = null;
                foreach (var session in _sessions.Sessions)
                {
                    controller = session.SessionControllers.OfType<OppoSessionController>()
                        .FirstOrDefault(c => string.Equals(c.PlayerAddress, playerAddress, StringComparison.OrdinalIgnoreCase));
                    if (controller != null) break;
                }
                if (controller == null) { _logger.Info("OPPO TV page: no player session for {0}", playerAddress); return false; }
                if (mode == LaunchMode.MainMovie)
                {
                    // as the web remote's /MainMovie: the pending request names the version's own item as well as the main one
                    OppoSessionController.RequestMainMovie(id);
                    if (!string.IsNullOrEmpty(mediaSourceId))
                    {
                        var version = _library.GetItemById(id.ToString(CultureInfo.InvariantCulture), mediaSourceId);
                        if (version != null && version.InternalId != id) OppoSessionController.RequestMainMovie(version.InternalId);
                    }
                }
                var user = EmbyCatalog.PageUser;
                var request = new PlayRequest
                {
                    ItemIds = new[] { id },
                    PlayCommand = PlayCommand.PlayNow,
                    StartPositionTicks = mode == LaunchMode.Resume && startTicks > 0 ? (long?)startTicks : null,
                    MediaSourceId = string.IsNullOrEmpty(mediaSourceId) ? null : mediaSourceId,
                    StartIndex = part,
                    ControllingUserId = user != null ? user.Id.ToString("N") : null
                };
                _logger.Info("OPPO TV page: {0} on {1} ({2}, version {3}, disc {4})", mode, playerAddress, filmId, mediaSourceId ?? "default", part.HasValue ? (part.Value + 1).ToString(CultureInfo.InvariantCulture) : "from the resume point");
                // StartPlayback runs for the whole start-up of the film: not awaited here (the page shows "playback started")
                Task.Run(async () =>
                {
                    try { await controller.SendMessage("Play", Guid.NewGuid().ToString("N"), request, CancellationToken.None).ConfigureAwait(false); }
                    catch (Exception ex) { _logger.ErrorException("OPPO TV page: the play request failed", ex); }
                });
                return true;
            }
            catch (Exception ex)
            {
                _logger.ErrorException("OPPO TV page: could not start " + filmId, ex);
                return false;
            }
        }
    }
}
