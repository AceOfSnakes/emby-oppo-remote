using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Emby.Oppo.TvPage;

namespace Emby.Oppo.TvTests
{
    /// <summary>A catalog from sample data (no Emby), and a launcher that only records what it was asked.</summary>
    internal sealed class SampleCatalog : ITvCatalog
    {
        public TvSnapshot Data = new TvSnapshot();
        public TvSnapshot Snapshot() => Data;
        public string ImageUrl(string filmId, string kind, string tag, int w, int h, int blur) => TvPageUrls.Image(filmId, kind, tag, w, h, blur);

        private static string Str(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : "";
        private static double Num(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;
        private static List<string> Strs(JsonElement e, string n) =>
            e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Select(x => x.GetString() ?? "").ToList() : new List<string>();

        private static TvFilm Film(JsonElement e)
        {
            var f = new TvFilm
            {
                Id = Str(e, "id"), Title = Str(e, "title"),
                Year = e.TryGetProperty("year", out var y) && y.ValueKind == JsonValueKind.Number ? (int?)y.GetInt32() : null,
                Minutes = (int)Num(e, "min"),
                Rating = e.TryGetProperty("rating", out var r) && r.ValueKind == JsonValueKind.Number ? (double?)r.GetDouble() : null,
                Cert = Str(e, "cert"), Overview = Str(e, "overview"), Container = Str(e, "container"), SizeGb = Num(e, "size"),
                Video = Str(e, "video"), Range = Str(e, "range") ?? "", Audio = Str(e, "audio"),
                PositionTicks = (long)(Num(e, "pos") * TimeSpan.TicksPerMinute),
                Disc = e.TryGetProperty("disc", out var d) && d.ValueKind == JsonValueKind.True,
                Genres = Strs(e, "genres"), Audios = Strs(e, "audios"), Subs = Strs(e, "subs"),
                PosterTag = Str(e, "img").Length > 0 ? "t" + Str(e, "id") : null,
                BackdropTag = Str(e, "img").Length > 0 ? "b" + Str(e, "id") : null,
            };
            if (f.Disc) f.FormatLabel = f.Video.StartsWith("4K", StringComparison.Ordinal) ? "UHD Blu-ray" : "Blu-ray";
            return f;
        }

        /// <summary>The mock-up's data.js (window.EMBYDATA = {...}).</summary>
        public static SampleCatalog FromDataJs(string path)
        {
            string text = File.ReadAllText(path);
            using var doc = JsonDocument.Parse(text.Substring(text.IndexOf('=') + 1).Trim().TrimEnd(';'));
            var root = doc.RootElement;
            var snap = new TvSnapshot();
            List<TvFilm> List(string n) => root.GetProperty(n).EnumerateArray().Select(Film).ToList();
            snap.Resume = List("resume"); snap.Latest = List("latest"); snap.Rated = List("rated");
            snap.MovieCount = root.GetProperty("counts").GetProperty("movies").GetInt32();
            snap.History = snap.Resume.Concat(snap.Rated.Take(8)).ToList();     // as the mock-up's History
            var all = List("all");
            foreach (var l in root.GetProperty("libs").EnumerateArray())
            {
                var lib = new TvLibrary { Name = Str(l, "name"), Type = Str(l, "type"), Count = (int)Num(l, "count"), Items = l.GetProperty("items").EnumerateArray().Select(Film).ToList() };
                if (lib.Type == "boxsets")
                    foreach (var c in lib.Items) { c.IsCollection = true; c.Members = all.Skip(Math.Abs(c.Id.GetHashCode()) % 10).Take(2 + Math.Abs(c.Id.GetHashCode()) % 5).ToList(); }
                snap.Libraries.Add(lib);
            }
            string[] order = { "Films", "Films 3D", "Concerts", "Collections" };        // as the mock-up
            snap.Libraries = snap.Libraries.OrderBy(l => Array.IndexOf(order, l.Name)).ToList();
            return new SampleCatalog { Data = snap };
        }

        /// <summary>Synthetic data (no file needed): enough films for several windows, and awkward titles.</summary>
        public static SampleCatalog Synthetic(int films = 60, int libraries = 3)
        {
            var snap = new TvSnapshot();
            var rnd = new Random(7);
            string[] ranges = { "DolbyVision", "HDR 10", "", "HDR 10+" };
            string[] audios = { "English TRUEHD 7.1", "French DTS-HD MA 5.1", "English AC3 5.1", "English DTS:X 7.1" };
            TvFilm Make(int i, string prefix)
            {
                var f = new TvFilm
                {
                    Id = (1000 + i).ToString(), Title = prefix + " " + i + (i % 5 == 0 ? " : un titre vraiment très long qui ne tient pas sous l'affiche" : ""),
                    Year = i % 7 == 0 ? (int?)null : 1980 + i % 44, Minutes = 80 + i % 90, Rating = i % 4 == 0 ? (double?)null : 5 + (i % 50) / 10.0,
                    Cert = i % 3 == 0 ? "US:PG-13 / US:Rated PG-13" : null, Overview = string.Join(" ", Enumerable.Repeat("Un résumé assez long pour passer sur plusieurs lignes de la fiche.", 1 + i % 9)),
                    Genres = new List<string> { "Drame", "Action", "Thriller", "Aventure", "Fantastique", "Crime" }.Take(i % 7).ToList(),
                    PosterTag = i % 11 == 0 ? null : "t" + i, BackdropTag = i % 3 == 0 ? "b" + i : null, Container = i % 2 == 0 ? "iso" : "mkv", Disc = i % 2 == 0, SizeGb = 20 + i,
                    Range = ranges[i % 4], Audio = audios[i % 4], Audios = audios.Take(1 + i % 4).ToList(), Subs = new List<string> { "English", "French", "English", "Arabic", "Chinese" }.Take(i % 6).ToList(),
                    Video = "4K HEVC", PositionTicks = i % 6 == 0 ? (50 + i) * TimeSpan.TicksPerMinute : 0
                };
                if (f.Disc) f.FormatLabel = i % 4 == 0 ? "UHD Blu-ray" : "Blu-ray";
                return f;
            }
            var all = Enumerable.Range(0, films).Select(i => Make(i, "Film")).ToList();
            snap.MovieCount = films;
            snap.Resume = all.Where(f => f.PositionTicks > 0).Take(7).ToList();
            snap.Latest = all.Skip(3).Take(7).ToList();
            snap.Rated = all.Where(f => f.Rating >= 7).Take(7).ToList();
            snap.History = all.Skip(10).Take(30).ToList();
            snap.Libraries.Add(new TvLibrary { Name = "Films", Type = "movies", Items = all, Count = all.Count });
            if (libraries > 1) snap.Libraries.Add(new TvLibrary { Name = "Concerts", Type = "musicvideos", Items = all.Take(11).Select(f => { var c = Make(int.Parse(f.Id) + 500, "Concert"); return c; }).ToList(), Count = 11 });
            if (libraries > 2)
            {
                var coll = all.Take(5).Select((f, i) => { var c = Make(900 + i, "Saga"); c.IsCollection = true; c.Members = all.Skip(i * 3).Take(4 + i).ToList(); return c; }).ToList();
                snap.Libraries.Add(new TvLibrary { Name = "Collections", Type = "boxsets", Items = coll, Count = coll.Count });
            }
            for (int i = 3; i < libraries; i++) snap.Libraries.Add(new TvLibrary { Name = "Bibliothèque numéro " + i, Type = "movies", Items = all.Skip(i).Take(9).ToList(), Count = 9 });
            return new SampleCatalog { Data = snap };
        }
    }

    internal static class MultiSample
    {
        /// <summary>One library: a simple film (m1), a film in 2 versions (m2), one on 2 discs (m3), one resumed on disc 2 (m4), one with 2 versions and 2 discs (m5), one with 6 versions (m6).</summary>
        public static SampleCatalog Make()
        {
            TvFilm Base(string id, string title, string video, string range, bool disc)
            {
                var f = new TvFilm { Id = id, Title = title, Year = 2019, Minutes = 140, Rating = 7.9, Overview = "Un film d'exemple pour les versions et les disques.", Container = disc ? "iso" : "mkv", SizeGb = 58,
                    Video = video, Range = range, Audio = "English TRUEHD 7.1", Audios = { "English TRUEHD 7.1", "French DTS-HD MA 5.1" }, Subs = { "English", "French" }, Disc = disc, PosterTag = "t" + id, BackdropTag = "b" + id, Genres = { "Drame", "Science-fiction" } };
                if (disc) f.FormatLabel = video.StartsWith("4K", StringComparison.Ordinal) ? "UHD Blu-ray" : "Blu-ray";
                return f;
            }
            TvVersion V(string id, string name, string video, string range, bool disc, double gb, int min) => new TvVersion { Id = id, Name = name, Video = video, Range = range, Container = disc ? "iso" : "mkv", SizeGb = gb, Minutes = min, Disc = disc, FormatLabel = disc ? (video.StartsWith("4K", StringComparison.Ordinal) ? "UHD Blu-ray" : "Blu-ray") : "", Audios = { "English TRUEHD 7.1" } };
            var m1 = Base("m1", "Film simple", "4K HEVC", "HDR 10", false);
            var m2 = Base("m2", "Film en deux versions", "4K HEVC", "DolbyVision", true);
            m2.Versions.Add(V("mediasource_21", "Version 4K Dolby Vision", "4K HEVC", "DolbyVision", true, 61.4, 148));
            m2.Versions.Add(V("mediasource_22", "Director's Cut 1080p", "1080p AVC", "", false, 14.2, 163));
            var m3 = Base("m3", "Concert sur deux disques", "1080p AVC", "", true);
            m3.Parts.Add(new TvPart { Id = "m3", Minutes = 95, RunTicks = 95 * TimeSpan.TicksPerMinute });
            m3.Parts.Add(new TvPart { Id = "m3b", Minutes = 70, RunTicks = 70 * TimeSpan.TicksPerMinute });
            var m4 = Base("m4", "Film repris au disque deux", "1080p AVC", "", true);
            m4.Parts.AddRange(m3.Parts);
            m4.PositionTicks = (95 + 32) * TimeSpan.TicksPerMinute;     // 2 h 07 over both discs = 0:32 into disc 2
            var m5 = Base("m5", "Versions et disques ensemble avec un titre vraiment très long qui ne tient pas sur une seule ligne de la fiche", "4K HEVC", "HDR 10+", true);
            m5.Versions.Add(V("mediasource_51", "Édition cinéma", "4K HEVC", "HDR 10+", true, 70, 190));
            m5.Versions.Add(V("mediasource_52", "Édition longue, version restaurée avec bonus", "1080p AVC", "", true, 30, 220));
            m5.Versions.Add(V("mediasource_53", "Version web 720p", "720p AVC", "", false, 4.5, 190));
            m5.Parts.AddRange(m3.Parts);
            var m6 = Base("m6", "Six versions du même film", "4K HEVC", "DolbyVision", true);
            string[] six = { "4K Dolby Vision Remux", "4K HDR10 Remux", "Édition longue 1080p", "Director's Cut 1080p x265", "WEB-DL 1080p", "Version 720p pour tablette" };
            for (int i = 0; i < six.Length; i++) m6.Versions.Add(V("mediasource_6" + (i + 1), six[i], i < 2 ? "4K HEVC" : "1080p AVC", i == 0 ? "DolbyVision" : "", i < 3, 60 - i * 9, 150 + i));
            var all = new List<TvFilm> { m1, m2, m3, m4, m5, m6 };
            var snap = new TvSnapshot { MovieCount = all.Count, Latest = all, Resume = new List<TvFilm> { m4 }, History = all };
            snap.Libraries.Add(new TvLibrary { Name = "Films", Type = "movies", Items = all, Count = all.Count });
            return new SampleCatalog { Data = snap };
        }
    }

    internal sealed class FakeLauncher : ITvLauncher
    {
        public readonly List<(string Player, string Film, LaunchMode Mode, long Ticks, string Source, int? Part)> Calls = new List<(string, string, LaunchMode, long, string, int?)>();
        public bool Result = true;
        public bool Launch(string playerAddress, string filmId, LaunchMode mode, long startTicks, string mediaSourceId = null, int? part = null)
        {
            Calls.Add((playerAddress, filmId, mode, startTicks, mediaSourceId, part));
            return Result;
        }
    }
}
