using System;
using System.Text;

namespace Emby.Oppo.TvPage
{
    /// <summary>Paths of Emby's own image endpoint (it resizes, converts and caches: the plugin has no image code).</summary>
    internal static class TvPageUrls
    {
        /// <summary>
        /// "/Items/{id}/Images/Primary?maxWidth=230&amp;maxHeight=345&amp;fillWidth=230&amp;fillHeight=345&amp;quality=80&amp;format=jpg&amp;tag=..":
        /// the player decodes it at its own size and never scales (fill* make Emby crop to the slot's aspect; blur on backdrops).
        /// Parameters to confirm on a real Emby (not tried: fillWidth / fillHeight, blur, baseline JPEG).
        /// </summary>
        public static string Image(string filmId, string kind, string tag, int width, int height, int blur)
        {
            var sb = new StringBuilder();
            sb.Append("/Items/").Append(Uri.EscapeDataString(filmId ?? "")).Append("/Images/").Append(kind)
              .Append("?maxWidth=").Append(width).Append("&maxHeight=").Append(height)
              .Append("&fillWidth=").Append(width).Append("&fillHeight=").Append(height)
              .Append("&quality=").Append(kind == "Backdrop" ? 60 : 80).Append("&format=jpg");
            if (blur > 0) sb.Append("&blur=").Append(blur);
            if (!string.IsNullOrEmpty(tag)) sb.Append("&tag=").Append(Uri.EscapeDataString(tag));
            return sb.ToString();
        }
    }
}
