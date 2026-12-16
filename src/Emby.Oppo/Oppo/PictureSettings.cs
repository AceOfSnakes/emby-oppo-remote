using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Emby.Oppo.Oppo
{
    /// <summary>
    /// The OPPO's picture settings (Setup › Video › Picture Adjustment and HDR Setting) as its phone-app interface
    /// gives them: the setup database (/getsetupmenu + /getsetupdbfile) to read, /setupsync to change one.
    /// Menu ids are the firmware's (bdpprog setup_remote_apply 0x89e04c and the values it pushes back):
    /// <list type="bullet">
    /// <item>picture mode: option list 0x1f9 under 0x1f7 row 0, value 0-2 (Mode 1-3);</item>
    /// <item>adjustments of mode N: menu 0x1fc + N, rows 0 brightness, 1 contrast, 2 hue, 3 saturation (-16..16),
    /// 4 sharpness (0..16), 5 noise reduction (0..3); sent with parent_id = that menu, parent_index = the row;</item>
    /// <item>HDR Setting 0xf1: row 0 HDR (options 0xf0), 1 target luminance (0xf2), 2 HDR to SDR mode (0xf5),
    /// 3 Dolby Vision processing (0xf7).</item>
    /// </list>
    /// Checked on a UDP-205 on 2026-12-15: read, and brightness of Mode 1 changed and read back.
    /// </summary>
    public static class PictureSettings
    {
        public const int ModeList = 0x1f9, ModeParent = 0x1f7, FirstProfileMenu = 0x1fc, Profiles = 3, Items = 6;
        public const int HdrParent = 0xf1;

        /// <summary>Row of noise reduction in a profile: never changed during playback (it freezes the player).</summary>
        public const int NoiseReductionItem = 5;

        /// <summary>
        /// The OPPO's picture mode (0-2) as last set or read by the plugin (automatic mode at a film's start, the Picture
        /// panel), -1 before any; given to the web remote with the playback state so its Picture tile is right at once.
        /// Not seen: a mode changed with the OPPO's own remote (PIC key) until the panel reads the settings again.
        /// </summary>
        public static volatile int CurrentMode = -1;

        /// <summary>A playback state (#QPL) in which a film is open: playing, paused, searching, loading or in a disc menu.</summary>
        public static bool IsPlaying(string state)
        {
            if (string.IsNullOrEmpty(state)) return false;
            string[] busy = { "PLAY", "PAUSE", "FFWD", "FREV", "SFWD", "SREV", "STEP", "LOADING", "DISC MENU" };
            foreach (var b in busy) if (state.StartsWith(b, System.StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>Adjustment rows of a picture mode: key for the page, firmware row, range.</summary>
        public static readonly (string Key, int Min, int Max)[] Adjustments =
        {
            ("brightness", -16, 16), ("contrast", -16, 16), ("hue", -16, 16), ("saturation", -16, 16), ("sharpness", 0, 16), ("noise", 0, 3)
        };

        /// <summary>HDR Setting rows: key for the page, option-list menu, row under 0xf1.</summary>
        public static readonly (string Key, int Menu, int Row)[] HdrRows =
        {
            ("hdr", 0xf0, 0), ("luminance", 0xf2, 1), ("sdr", 0xf5, 2), ("dv", 0xf7, 3)
        };

        /// <summary>Reads the picture settings from the setup database, or null if it does not hold them.</summary>
        public static PictureState Parse(byte[] file, bool fr)
        {
            var db = SetupDb.Open(file);
            if (db == null) return null;
            var info = db.Rows("setupInfo");
            var extra = db.Rows("extraInfo");
            var osd = new Dictionary<long, string>();
            foreach (var r in db.Rows("setupOSD"))
            {
                if (r.Length < 4 || !(r[0] is long id)) continue;
                string text = (fr ? r[3] as string : null) ?? r[1] as string;
                if (!string.IsNullOrEmpty(text)) osd[id] = text;
            }

            object[] Item(int menu, int row) => info.FirstOrDefault(r => r.Length >= 8 && Num(r[0]) == menu && Num(r[2]) == row);

            var mode = Item(ModeParent, 0);
            if (mode == null) return null;
            var state = new PictureState { Mode = (int)Num(mode[3]), Profiles = new List<PictureProfile>() };
            for (int p = 0; p < Profiles; p++)
            {
                int menu = FirstProfileMenu + p;
                var profile = new PictureProfile { Values = new List<int>() };
                for (int i = 0; i < Items; i++)
                {
                    var e = extra.FirstOrDefault(r => r.Length >= 5 && Num(r[0]) == menu && Num(r[1]) == i);
                    profile.Values.Add(e == null ? 0 : (int)Math.Round(Dbl(e[4])));
                }
                state.Profiles.Add(profile);
            }
            if (state.Mode < 0 || state.Mode >= Profiles) state.Mode = 0;

            state.Hdr = new List<PictureChoice>();
            foreach (var (key, menu, row) in HdrRows)
            {
                var it = Item(HdrParent, row);
                if (it == null) continue;
                var options = info.Where(r => r.Length >= 8 && Num(r[0]) == menu).OrderBy(r => Num(r[2]))
                    .Select(r => osd.TryGetValue(Num(r[4]), out var t) ? t : Convert.ToString(Num(r[2]) + 1, CultureInfo.InvariantCulture)).ToList();
                if (options.Count == 0) continue;
                state.Hdr.Add(new PictureChoice
                {
                    Key = key,
                    Name = osd.TryGetValue(Num(it[4]), out var n) ? n.Trim().TrimEnd('.') : key,
                    Value = (int)Num(it[3]),
                    Options = options,
                    Enabled = Num(it[5]) != 0 && Num(it[6]) != 0
                });
            }
            return state;
        }

        /// <summary>
        /// Kind of picture of a film for the automatic picture mode: "dv" (Dolby Vision), "hdr" (HDR10, HDR10+, HLG)
        /// or "sdr" (everything else: 1080p, DVD, the rare 4K SDR), from Emby's first video stream; null without one.
        /// </summary>
        public static string Kind(IEnumerable<MediaBrowser.Model.Entities.MediaStream> streams)
        {
            var video = streams?.FirstOrDefault(s => s.Type == MediaBrowser.Model.Entities.MediaStreamType.Video && !s.IsExternal);
            if (video == null) return null;
            switch (video.ExtendedVideoType)
            {
                case MediaBrowser.Model.Entities.ExtendedVideoTypes.DolbyVision: return "dv";
                case MediaBrowser.Model.Entities.ExtendedVideoTypes.Hdr10:
                case MediaBrowser.Model.Entities.ExtendedVideoTypes.Hdr10Plus:
                case MediaBrowser.Model.Entities.ExtendedVideoTypes.HyperLogGamma: return "hdr";
                default: return "sdr";
            }
        }

        /// <summary>The picture mode (0-2) set for a kind of picture, or -1 (off, unknown kind, or "leave it").</summary>
        public static int AutoMode(PluginConfiguration config, string kind)
        {
            if (config == null || !config.AutoPicture) return -1;
            int mode = kind == "dv" ? config.AutoPictureDv : kind == "hdr" ? config.AutoPictureHdr : kind == "sdr" ? config.AutoPictureSdr : -1;
            return mode >= 0 && mode < Profiles ? mode : -1;
        }

        private static long Num(object v) => v is long l ? l : v is double d ? (long)d : 0;
        private static double Dbl(object v) => v is double d ? d : v is long l ? l : 0;
    }

    public sealed class PictureState
    {
        /// <summary>Active picture mode, 0-2 (Mode 1-3).</summary>
        public int Mode { get; set; }
        public List<PictureProfile> Profiles { get; set; }
        public List<PictureChoice> Hdr { get; set; }
    }

    public sealed class PictureProfile
    {
        /// <summary>Brightness, contrast, hue, saturation, sharpness, noise reduction.</summary>
        public List<int> Values { get; set; }
    }

    public sealed class PictureChoice
    {
        public string Key { get; set; }
        public string Name { get; set; }
        public int Value { get; set; }
        public List<string> Options { get; set; }
        public bool Enabled { get; set; }
    }
}
