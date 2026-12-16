using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Emby.Oppo.TvPage;

namespace Emby.Oppo.TvTests
{
    /// <summary>
    /// What the player's page and helper do, in the test: fetches the scene (the helper's GET with the version it has), moves
    /// the focus frame between the scene's items by itself (nearest item in the direction), and sends the server only what
    /// the patch sends (ok, colours, back when the scene says "return server", focus, and a direction when no item lies
    /// that way). Every scene it receives is linted.
    /// </summary>
    internal sealed class PlayerSim
    {
        public readonly TvPageEngine Engine;
        public readonly string Ip;
        public bool Fr;
        public string Scene = "", Version = "", Focus = "", Section = "";
        public bool ReturnServer, Closed;
        public string ExitToken = "", SeenExit = "";
        public int Changes;
        public readonly List<string> Errors = new List<string>();
        public List<Item> Items = new List<Item>();
        public Func<DateTime> Clock;
        public static int MaxImg, MaxBox, MaxTxt, MaxItem, MaxBytes, Scenes;

        public sealed class Item { public int X, Y, W, H; public string Name = "", Style = ""; public double Cx => X + W / 2.0; public double Cy => Y + H / 2.0; }

        public PlayerSim(TvPageEngine engine, string ip = "192.0.2.10", bool fr = true) { Engine = engine; Ip = ip; Fr = fr; Refresh(); }

        public void Refresh()
        {
            string s = Engine.Scene(Ip, Fr, Version, "http://emby.test:8096/emby");
            if (s == null) return;
            Scene = s;
            Changes++;
            Version = s.Split('\n')[0].Substring(6);
            foreach (var e in SceneLint.Check(s)) Errors.Add(e + " [" + Section + " " + Focus + "]");
            Items.Clear();
            string focus = null;
            ReturnServer = false; ExitToken = "";
            foreach (var l in s.Split('\n'))
            {
                var w = l.Split(' ');
                if (w[0] == "item") Items.Add(new Item { X = int.Parse(w[1]), Y = int.Parse(w[2]), W = int.Parse(w[3]), H = int.Parse(w[4]), Name = w[5], Style = w.Length > 6 ? w[6] : "" });
                else if (w[0] == "focus") focus = w[1];
                else if (w[0] == "section") Section = w[1];
                else if (w[0] == "exit") { ExitToken = w[1]; if (w[1] != SeenExit) { SeenExit = w[1]; Closed = true; } }
                else if (w[0] == "return") ReturnServer = w[1] == "server";
            }
            // the focus the scene names; else the item focused before (same name); else the first
            if (focus != null) Focus = focus;
            else if (!Items.Any(i => i.Name == Focus)) Focus = Items.Count > 0 ? Items[0].Name : "";
            Scenes++;
            MaxImg = Math.Max(MaxImg, s.Split('\n').Count(x => x.StartsWith("img ")));
            MaxBox = Math.Max(MaxBox, s.Split('\n').Count(x => x.StartsWith("box ")));
            MaxTxt = Math.Max(MaxTxt, s.Split('\n').Count(x => x.StartsWith("txt ")));
            MaxItem = Math.Max(MaxItem, Items.Count);
            MaxBytes = Math.Max(MaxBytes, System.Text.Encoding.UTF8.GetByteCount(s));
        }

        public void Press(string key)
        {
            if (Closed) return;
            switch (key)
            {
                case "up": case "down": case "left": case "right":
                {
                    var cur = Items.FirstOrDefault(i => i.Name == Focus);
                    Item best = null; double bestScore = double.MaxValue;
                    if (cur != null)
                        foreach (var i in Items)
                        {
                            if (i == cur) continue;
                            double dx = i.Cx - cur.Cx, dy = i.Cy - cur.Cy;
                            bool inDir = key == "down" ? dy > 1 : key == "up" ? dy < -1 : key == "right" ? dx > 1 : dx < -1;
                            if (!inDir) continue;
                            double along = key == "down" || key == "up" ? Math.Abs(dy) : Math.Abs(dx), across = key == "down" || key == "up" ? Math.Abs(dx) : Math.Abs(dy);
                            double score = along + 2 * across;
                            if (score < bestScore) { bestScore = score; best = i; }
                        }
                    if (best != null) { Focus = best.Name; Engine.Key(Ip, "focus", Focus, Section); }
                    else Engine.Key(Ip, key, Focus, Section);
                    break;
                }
                case "ok": Engine.Key(Ip, "ok", Focus, Section); break;
                case "back":
                    if (ReturnServer) Engine.Key(Ip, "back", Focus, Section); else Closed = true;
                    break;
                default: Engine.Key(Ip, key, Focus, Section); break;     // red green yellow blue
            }
            Refresh();
        }

        public void Press(params string[] keys) { foreach (var k in keys) Press(k); }

        /// <summary>Time passes (the helper polls every second): the page may follow a resting focus.</summary>
        public void Wait(int ms, Action<TimeSpan> advance) { advance(TimeSpan.FromMilliseconds(ms)); Refresh(); }

        public IEnumerable<string> Lines(string kind) => Scene.Split('\n').Where(l => l.StartsWith(kind + " ", StringComparison.Ordinal));
        public string Text(int slot) => Lines("txt").Select(l => l.Split(' ')).Where(w => w[1] == slot.ToString(CultureInfo.InvariantCulture)).Select(w => string.Join(" ", w.Skip(9))).FirstOrDefault();
        public string AllText => string.Join("\n", Lines("txt").Select(l => string.Join(" ", l.Split(' ').Skip(9))));
    }
}
