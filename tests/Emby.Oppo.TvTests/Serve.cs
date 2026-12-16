using System;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using Emby.Oppo.TvPage;

namespace Emby.Oppo.TvTests
{
    /// <summary>
    /// The page over HTTP with sample data, for the player's helper (dac71.sh watch, as player/omenu/tvtest.sh) or curl:
    /// GET /api/tv/scene?lang=fr&amp;scene=V (200 or 204), POST /api/tv/key. Posters are not served (the scene names Emby
    /// URLs; the helper keeps the scene when they fail). Local use only.
    /// </summary>
    internal static class Serve
    {
        public static int Run(int port, SampleCatalog catalog)
        {
            var engine = new TvPageEngine(catalog, new FakeLauncher());
            var listener = new HttpListener();
            listener.Prefixes.Add("http://127.0.0.1:" + port + "/");
            listener.Start();
            Console.WriteLine("serving the TV page on http://127.0.0.1:" + port + " (Ctrl-C to stop)");
            while (true)
            {
                var ctx = listener.GetContext();
                try
                {
                    string player = "127.0.0.1";
                    string path = ctx.Request.Url.AbsolutePath;
                    byte[] body = null; int status = 200;
                    if (path.EndsWith("/api/tv/scene"))
                    {
                        var q = System.Web.HttpUtility.ParseQueryString(ctx.Request.Url.Query);
                        string s = engine.Scene(player, q["lang"] == "fr", q["scene"], "http://127.0.0.1:" + port + "/emby");
                        if (s == null) status = 204; else body = Encoding.UTF8.GetBytes(s);
                    }
                    else if (path.EndsWith("/api/tv/key") && ctx.Request.HttpMethod == "POST")
                    {
                        string text = new StreamReader(ctx.Request.InputStream, Encoding.UTF8).ReadToEnd();
                        using var doc = JsonDocument.Parse(text);
                        string G(string n) => doc.RootElement.TryGetProperty(n, out var v) ? v.GetString() : "";
                        engine.Key(player, G("key"), G("item"), G("section"));
                        Console.WriteLine("key " + G("key") + " " + G("item"));
                        body = Encoding.UTF8.GetBytes("ok\n");
                    }
                    else status = path.EndsWith("/api/tv/reopen") || path.EndsWith("/api/tv/nowplaying") ? 204 : 404;
                    ctx.Response.StatusCode = status;
                    if (body != null) { ctx.Response.ContentType = "text/plain; charset=utf-8"; ctx.Response.OutputStream.Write(body, 0, body.Length); }
                }
                catch (Exception ex) { Console.WriteLine(ex.Message); ctx.Response.StatusCode = 500; }
                ctx.Response.Close();
            }
        }
    }
}
