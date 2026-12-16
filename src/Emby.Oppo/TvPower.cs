using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using MediaBrowser.Model.Logging;

namespace Emby.Oppo
{
    /// <summary>
    /// Turns the TV on through an Unfolded Circle remote (Remote 2/3 REST API): a single
    /// "media_player.on" command on the TV entity, without starting an activity (an activity also replays
    /// its toggle keys, which may turn other devices off).
    /// </summary>
    internal static class TvPower
    {
        private static DateTime? _lastSent;
        private static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(60);

        /// <summary>
        /// Decision: should the power command be sent? The LG driver of the remote treats "on" as a toggle of the power
        /// key, so on a TV that is already on it would switch it off. Never when the TV answers; never twice within 60 s
        /// (a TV still starting does not answer yet, and each film start calls this).
        /// </summary>
        internal static bool ShouldSend(bool tvResponds, DateTime? lastSent, DateTime now)
        {
            if (tvResponds) return false;
            return !lastSent.HasValue || now - lastSent.Value >= MinInterval || now < lastSent.Value;
        }

        /// <summary>
        /// True when the TV (LG webOS address configured) accepts a TCP connection on 3000 or 3001. A TV in standby does not
        /// answer. Small residual risk: a TV that is shutting down may still answer for a moment, so no command is sent.
        /// </summary>
        internal static async Task<bool> TvResponds(string address)
        {
            if (string.IsNullOrWhiteSpace(address)) return false;   // unknown: behave as before
            foreach (int port in new[] { 3000, 3001 })
            {
                try
                {
                    using (var tcp = new TcpClient())
                    {
                        var connect = tcp.ConnectAsync(address.Trim(), port);
                        if (await Task.WhenAny(connect, Task.Delay(1500)).ConfigureAwait(false) == connect && !connect.IsFaulted && tcp.Connected)
                            return true;
                    }
                }
                catch { }
            }
            return false;
        }

        public static async Task<bool> TurnOn(ILogger logger)
        {
            var c = Plugin.Instance.Configuration;
            if (string.IsNullOrWhiteSpace(c.RemoteAddress) || string.IsNullOrWhiteSpace(c.RemoteApiKey) || string.IsNullOrWhiteSpace(c.RemoteTvEntity))
                return false;
            try
            {
                bool responds = await TvResponds(c.TvAddress).ConfigureAwait(false);
                DateTime now = DateTime.UtcNow;
                lock (typeof(TvPower))
                {
                    if (!ShouldSend(responds, _lastSent, now))
                    {
                        if (responds) logger.Info("OPPO: the TV is already on, no power command sent ({0})", Plugin.Instance.Configuration.TvAddress);
                        else logger.Info("OPPO: power command already sent less than 60 s ago, not repeated ({0})", Plugin.Instance.Configuration.TvAddress);
                        return false;
                    }
                    _lastSent = now;
                }
                string host = c.RemoteAddress.Trim();
                if (!host.StartsWith("http", StringComparison.OrdinalIgnoreCase)) host = "http://" + host;
                var request = (HttpWebRequest)WebRequest.Create(host.TrimEnd('/') + "/api/entities/" + Uri.EscapeDataString(c.RemoteTvEntity.Trim()) + "/command");
                request.Method = "PUT";
                request.ContentType = "application/json";
                request.Timeout = 8000;
                request.Headers["Authorization"] = "Bearer " + c.RemoteApiKey.Trim();
                var body = Encoding.UTF8.GetBytes("{\"cmd_id\":\"media_player.on\"}");
                using (var s = await request.GetRequestStreamAsync().ConfigureAwait(false))
                    await s.WriteAsync(body, 0, body.Length).ConfigureAwait(false);
                using (await request.GetResponseAsync().ConfigureAwait(false)) { }
                logger.Info("OPPO: TV turned on by the remote ({0})", c.RemoteAddress);
                return true;
            }
            catch (Exception ex)
            {
                logger.Info("OPPO: could not turn the TV on through the remote ({0})", ex.Message);
                return false;
            }
        }
    }
}
