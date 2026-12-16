using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace Emby.Oppo.TvPage
{
    /// <summary>
    /// Who may ask for the TV page: the players configured in the plugin (main + additional), by address. The page's
    /// routes need no Emby account (the player has none) and can start a movie, so any other address is refused.
    /// </summary>
    internal static class TvPageAccess
    {
        private static readonly ConcurrentDictionary<string, (DateTime At, IPAddress[] Ips)> Names =
            new ConcurrentDictionary<string, (DateTime, IPAddress[])>(StringComparer.OrdinalIgnoreCase);

        private static IPAddress Normal(IPAddress ip) => ip != null && ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;

        private static IPAddress[] Resolve(string address)
        {
            if (IPAddress.TryParse(address, out var ip)) return new[] { Normal(ip) };
            if (Names.TryGetValue(address, out var hit) && DateTime.UtcNow - hit.At < TimeSpan.FromMinutes(5)) return hit.Ips;
            IPAddress[] found;
            try { found = Dns.GetHostAddresses(address).Select(Normal).ToArray(); }
            catch (Exception) { found = Array.Empty<IPAddress>(); }
            Names[address] = (DateTime.UtcNow, found);
            return found;
        }

        /// <summary>The player's address as the page's key (the same text for the same machine), or null if the remote is not a configured player.</summary>
        public static string Player(string remote, IEnumerable<string> configured)
        {
            if (string.IsNullOrWhiteSpace(remote) || !IPAddress.TryParse(remote.Trim(), out var r)) return null;
            r = Normal(r);
            foreach (var a in configured ?? Enumerable.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(a)) continue;
                string address = a.Trim();
                if (Resolve(address).Any(i => i.Equals(r))) return address;
            }
            return null;
        }
    }
}
