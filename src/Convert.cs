using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Threading;

namespace SOURDOH
{
    public class AudioTrack { public string Codec = "", Profile = ""; public int Rate, Channels, Bits; public double Bitrate; }
    public class SubTrack { public int Index; public string Codec = ""; }

    public class ProbeInfo
    {
        public string Path, Format, Kind = "unknown";   // video | audio | image
        public long Size; public double Duration, Bitrate;
        public string VCodec = "", PixFmt = "", Transfer = "", Primaries = "", Matrix = "", Profile = ""; public int W, H, BitDepth = 8; public double Fps, Sar = 1; public long Frames;
        public bool HasVideo, HasAudio, HasAlpha, Hdr, Animated, Rgb, HasExif, HasIcc; public int VIndex, CoverIndex = -1; public string CoverCodec = "";
        public string SteadyFps;            // variable frame rate: the constant rate it should become when an editor needs one ("30000/1001"), else null
        public int Group = -1;              // HEIC tiles and AVIF transparency: the stream group that makes up the picture
        public bool Interlaced;             // two half pictures in one frame (TV, DVD, camcorders)
        public string Location = "";        // where an iPhone filmed it: Apple's own tag, which FFmpeg doesn't carry over
        public bool AlphaTrack;             // WebM transparency only the libvpx decoder reads
        public string ACodec = ""; public int ARate, AChannels, AStreams, ABits; public double ABitrate;
        public List<AudioTrack> Audio = new List<AudioTrack>(); public List<SubTrack> Subs = new List<SubTrack>();
        public int Rotation;

        public string Summary
        {
            get
            {
                List<string> p = new List<string>();
                if (Kind == "image") { p.Add(Codecs.Nice(VCodec)); p.Add(W + "×" + H); if (HasAlpha) p.Add("alpha"); }
                else
                {
                    if (HasVideo) { p.Add(Codecs.Nice(VCodec)); p.Add(W + "×" + H); if (Fps > 0) p.Add(U.F(Fps, "0.##") + " fps"); if (BitDepth > 8) p.Add(BitDepth + "-bit"); if (Hdr) p.Add("HDR"); }
                    if (HasAudio) p.Add(Codecs.Nice(ACodec) + (ABitrate > 0 ? " " + U.F(ABitrate / 1000, "0") + "k" : "") + (AStreams > 1 ? " (" + AStreams + " tracks)" : ""));
                    if (Duration > 0) p.Add(Duration < 1 ? U.F(Duration, "0.0#") + " s" : Fmt.Clock(Duration));
                }
                p.Add(U.FormatBytes(Size));
                return string.Join("  ·  ", p);
            }
        }
    }

    public static class Codecs
    {
        public static string Nice(string c)
        {
            switch ((c ?? "").ToLowerInvariant())
            {
                case "h264": return "H.264"; case "hevc": return "HEVC"; case "av1": return "AV1"; case "vp9": return "VP9"; case "vp8": return "VP8";
                case "prores": return "ProRes"; case "dnxhd": return "DNxHR"; case "mpeg4": return "MPEG-4"; case "mpeg2video": return "MPEG-2";
                case "aac": return "AAC"; case "mp3": return "MP3"; case "opus": return "Opus"; case "vorbis": return "Vorbis"; case "flac": return "FLAC";
                case "ac3": return "AC3"; case "eac3": return "E-AC3"; case "alac": return "ALAC"; case "mjpeg": case "jpg": return "JPEG"; case "png": return "PNG";
                case "webp": return "WebP"; case "jpegxl": return "JPEG XL"; case "targa": return "TGA"; case "wmav2": case "wmav1": case "wmapro": return "WMA";
            }
            if ((c ?? "").StartsWith("pcm_")) return "PCM";
            return (c ?? "").ToUpperInvariant();
        }
        static readonly HashSet<string> Lossy = new HashSet<string> { "aac", "aac_latm", "mp3", "mp2", "mp1", "opus", "vorbis", "ac3", "eac3", "ac4", "wmav1", "wmav2", "wmapro", "wmavoice", "amr_nb", "amr_wb", "speex", "cook", "atrac3", "atrac3p", "gsm", "gsm_ms", "qdm2", "sbc" };
        public static bool LossyAudio(string c) { return Lossy.Contains(c ?? "") || (c ?? "").StartsWith("adpcm"); }
        // DTS is only lossless in its Master Audio form
        public static bool LossyAudio(AudioTrack t) { return LossyAudio(t.Codec) || (t.Codec == "dts" && t.Profile.IndexOf("MA", StringComparison.Ordinal) < 0); }
        public static bool LossyImage(string c) { return c == "mjpeg" || c == "webp" || c == "av1" || c == "hevc"; }
        static readonly HashSet<string> Text = new HashSet<string> { "subrip", "srt", "ass", "ssa", "mov_text", "webvtt", "text" };
        public static bool TextSubs(string c) { return Text.Contains(c ?? ""); }
    }

    public static class Probe
    {
        static readonly string[] ImageExt = { ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".tif", ".tiff", ".avif", ".heic", ".heif", ".jxl", ".gif", ".ico", ".jfif", ".tga" };
        static readonly string[] FrameExt = { ".jpg", ".jpeg", ".jfif", ".png", ".tif", ".tiff", ".webp" };   // these say in the frame, not the stream, how the photo is turned

        static Hash Ask(string path, int timeoutMs, out string error, params string[] what)
        {
            error = null;
            List<string> a = new List<string> { "-v", "error", "-print_format", "json" }; a.AddRange(what); a.Add("-i"); a.Add(path);
            RunResult r = ChildProc.Run(Tools.Ffprobe, a, timeoutMs);
            if (r.TimedOut) { error = "Reading this file took too long. Is the drive or network responding?"; return null; }
            if (r.ExitCode != 0) { error = "Not a media file FFmpeg can read" + (r.StdErr.Trim().Length > 0 ? ": " + U.Trunc(Converter.CleanLine(r.StdErr.Trim().Split('\n').Last()).Replace(path + ": ", ""), 160) : "."); return null; }
            try { Hash h = Json.Parse(r.StdOut) as Hash; if (h != null) return h; } catch { }
            error = "FFprobe returned unreadable data."; return null;
        }

        static IEnumerable<Hash> List(Hash h, string key) { return ((h[key] as List<object>) ?? new List<object>()).OfType<Hash>(); }

        public static ProbeInfo Run(string path, out string error)
        {
            error = null;
            if (Tools.Ffprobe == null) { error = "FFprobe is missing. Open SOURDOHSetup again, or install FFmpeg in Settings › Updates & tools."; return null; }
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            Hash j = FrameExt.Contains(ext) ? Ask(path, 30000, out error, "-show_format", "-show_streams", "-show_frames", "-read_intervals", "%+#1") : Ask(path, 30000, out error, "-show_format", "-show_streams");
            if (j == null) return null;
            ProbeInfo p = new ProbeInfo { Path = path };
            try { p.Size = new FileInfo(path).Length; } catch { }
            Hash f = j.H("format");
            p.Format = f.S("format_name"); p.Duration = f.D("duration"); p.Bitrate = f.D("bit_rate");
            string place = f.H("tags").S("location").Length > 0 ? "" : f.H("tags").S("com.apple.quicktime.location.ISO6709").Trim();
            if (Regex.IsMatch(place, @"^[+-][\d.]+[+-][\d.]+([+-][\d.]+)?/?$")) p.Location = place;
            double r = 0; string rs = "";
            foreach (Hash s in List(j, "streams"))
            {
                string type = s.S("codec_type");
                if (type == "video")
                {
                    if (s.H("disposition").I("attached_pic") == 1) { if (p.CoverIndex < 0) { p.CoverIndex = s.I("index"); p.CoverCodec = s.S("codec_name"); } continue; }
                    if (p.HasVideo) continue;
                    p.HasVideo = true; p.VIndex = s.I("index"); p.VCodec = s.S("codec_name"); p.W = s.I("width"); p.H = s.I("height"); p.PixFmt = s.S("pix_fmt"); p.Profile = s.S("profile");
                    if (p.VCodec == "webp_anim") p.VCodec = "webp";
                    p.Transfer = s.S("color_transfer"); p.Primaries = s.S("color_primaries"); p.Matrix = s.S("color_space");
                    rs = s.S("r_frame_rate"); r = Rate(rs);
                    p.Fps = Rate(s.S("avg_frame_rate")); if (p.Fps <= 0 || p.Fps > 1000) p.Fps = r;
                    string[] sar = s.S("sample_aspect_ratio").Split(':');
                    if (sar.Length == 2 && U.ToNum(sar[0]) > 0 && U.ToNum(sar[1]) > 0) { p.Sar = U.ToNum(sar[0]) / U.ToNum(sar[1]); if (Math.Abs(p.Sar - 1) < 0.005 || p.Sar > 10 || p.Sar < 0.1) p.Sar = 1; }
                    p.Frames = (long)s.D("nb_frames");
                    if (p.Duration <= 0) p.Duration = s.D("duration");
                    if (s.H("tags").S("alpha_mode") == "1") { p.AlphaTrack = p.HasAlpha = true; }
                    Look(p);
                    p.Interlaced = Array.IndexOf(new[] { "tt", "bb", "tb", "bt" }, s.S("field_order")) >= 0;
                    foreach (Hash sd in List(s, "side_data_list")) SideData(p, sd);
                }
                else if (type == "audio")
                {
                    AudioTrack t = new AudioTrack { Codec = s.S("codec_name"), Profile = s.S("profile"), Rate = s.I("sample_rate"), Channels = s.I("channels"), Bitrate = s.D("bit_rate") };
                    if (t.Bitrate <= 0) foreach (var kv in s.H("tags")) if (kv.Key.StartsWith("BPS", StringComparison.OrdinalIgnoreCase) && U.ToNum(kv.Value) > 0) { t.Bitrate = U.ToNum(kv.Value); break; }
                    t.Bits = s.I("bits_per_raw_sample");
                    if (Codecs.LossyAudio(t)) t.Bits = 16; else if (t.Bits == 0) { string sf = s.S("sample_fmt"); t.Bits = sf.StartsWith("s32") || sf.StartsWith("flt") || sf.StartsWith("dbl") ? 24 : 16; }
                    p.Audio.Add(t);
                }
                else if (type == "subtitle") p.Subs.Add(new SubTrack { Index = s.I("index"), Codec = s.S("codec_name") });
            }
            p.AStreams = p.Audio.Count;
            if (p.AStreams > 0) { AudioTrack t = p.Audio[0]; p.HasAudio = true; p.ACodec = t.Codec; p.ARate = t.Rate; p.AChannels = t.Channels; p.ABitrate = t.Bitrate; p.ABits = t.Bits; }

            foreach (Hash fr in List(j, "frames"))
            {
                if (fr.S("media_type") != "video") continue;
                foreach (Hash sd in List(fr, "side_data_list")) SideData(p, sd);
                break;
            }
            if (p.HasVideo && (ext == ".heic" || ext == ".heif" || ext == ".avif")) ReadGroup(p);

            bool still = p.Format.EndsWith("_pipe") || p.Format == "image2" || p.Format == "ico" || p.Format == "gif" || p.Format.StartsWith("webp") || p.Format.StartsWith("jpegxl");
            bool image = p.HasVideo && (still || (ImageExt.Contains(ext) && p.Frames <= 1));
            bool moving = p.VCodec == "gif" || p.Format == "webp_anim" || p.Format == "jpegxl_anim";
            // recordings that were never finalised (browser recorders, raw streams) don't say how long they are: count
            if (p.Duration <= 0 && ((p.HasVideo && !image) || (!p.HasVideo && p.HasAudio) || moving)) { long n; p.Duration = Count(path, out n); if (p.Frames <= 0) p.Frames = n; if (p.Duration <= 0 && n > 0 && p.Fps > 0) p.Duration = n / p.Fps; }
            if (image)
            {
                p.Animated = p.Frames > 1 || (p.Format == "gif" && p.Duration > 0.15);
                p.Kind = p.Animated ? "video" : "image";
                if (p.W <= 0 || p.H <= 0) { error = "This picture can't be read by the installed FFmpeg."; return null; }
            }
            else if (p.HasVideo) p.Kind = "video";
            else if (p.HasAudio) p.Kind = "audio";
            else { error = p.CoverIndex >= 0 ? "This file only holds a cover picture." : "There is no video, audio or picture in this file."; return null; }
            if (p.Kind == "video")
            {
                if (p.Fps <= 0) p.Fps = 30;
                // variable frame rate (phones, screen recorders). Interlaced video reports the field rate, twice the frame rate: that's steady
                if (r > 0 && !p.Animated && p.Frames != 1 && Math.Abs(r - p.Fps) / p.Fps > 0.005 && Math.Abs(r / p.Fps - 2) > 0.02) p.SteadyFps = r <= 121 && r <= p.Fps * 2.5 && r >= p.Fps ? rs : Standard(p.Fps);
            }
            p.Interlaced &= p.Kind == "video" && !p.Animated && p.Frames != 1 && !LooksProgressive(p);
            if (p.Bitrate <= 0 && p.Duration > 0) p.Bitrate = p.Size * 8.0 / p.Duration;
            if (p.HasAudio && p.ABitrate <= 0 && p.Kind == "audio" && p.Duration > 0) p.ABitrate = p.Size * 8.0 / p.Duration;
            if (Math.Abs(p.Rotation) % 180 == 90) { int t = p.W; p.W = p.H; p.H = t; p.Sar = 1 / p.Sar; }
            return p;
        }

        static void SideData(ProbeInfo p, Hash sd)
        {
            string type = sd.S("side_data_type");
            if (sd.ContainsKey("rotation")) p.Rotation = sd.I("rotation");
            if (type.StartsWith("EXIF", StringComparison.OrdinalIgnoreCase)) p.HasExif = true;
            if (type.StartsWith("ICC", StringComparison.OrdinalIgnoreCase)) p.HasIcc = true;
        }

        // many DVDs hold a film, with whole pictures, in a file marked as interlaced: look at three places before believing the mark
        static bool LooksProgressive(ProbeInfo p)
        {
            if (Tools.Ffmpeg == null || !Encoders.HasFilter("idet")) return false;
            double whole = 0, half = 0;
            foreach (double at in p.Duration > 12 ? new[] { 0.2, 0.5, 0.8 } : new[] { 0.0 })
            {
                RunResult r = ChildProc.Run(Tools.Ffmpeg, new[] { "-hide_banner", "-nostdin", "-nostats", "-ss", U.F(p.Duration * at, "0.###"), "-i", p.Path, "-map", "0:" + p.VIndex, "-frames:v", "40", "-vf", "idet", "-f", "null", "-" }, 15000);
                foreach (Match m in Regex.Matches(r.StdErr, @"Multi frame detection: TFF:\s*(\d+) BFF:\s*(\d+) Progressive:\s*(\d+)"))
                { half += U.ToNum(m.Groups[1].Value) + U.ToNum(m.Groups[2].Value); whole += U.ToNum(m.Groups[3].Value); }
            }
            return whole >= 20 && whole > half * 5;
        }

        // what the pixel format and colour tags mean
        static void Look(ProbeInfo p)
        {
            string pf = p.PixFmt;
            Match m = Regex.Match(pf, @"(9|10|12|14|16)(le|be)$");
            p.BitDepth = m.Success ? (int)U.ToNum(m.Groups[1].Value) : Regex.IsMatch(pf, @"^(rgb|bgr)48|^(rgba|bgra)64|f32(le|be)$|f16(le|be)$") ? 16 : 8;
            p.Rgb = Regex.IsMatch(pf, "rgb|bgr|gbr|pal8");
            bool alpha = pf.StartsWith("yuva") || pf.StartsWith("gbrap") || Regex.IsMatch(pf, "rgba|bgra|argb|abgr") || pf.StartsWith("ya") || (pf == "pal8" && (p.VCodec == "gif" || (p.VCodec == "png" && PngHasTransparency(p.Path))));
            if (p.VCodec == "mjpeg") alpha = false;   // a CMYK JPEG's black plate looks like alpha
            p.HasAlpha |= alpha;
            p.Hdr = p.Transfer == "smpte2084" || p.Transfer == "arib-std-b67";
        }

        // HEIC photos are stored as tiles and AVIF transparency as a second picture; FFmpeg puts them together as a "stream group"
        static void ReadGroup(ProbeInfo p)
        {
            string e; Hash j = Ask(p.Path, 15000, out e, "-show_stream_groups");
            if (j == null) return;   // FFmpeg before 7.0
            foreach (Hash g in List(j, "stream_groups"))
            {
                string type = g.S("type");
                if (type.StartsWith("Alpha")) { p.Group = g.I("index"); p.HasAlpha = true; return; }
                if (!type.StartsWith("Tile")) continue;
                foreach (Hash c in List(g, "components")) if (c.I("width") > 0) { p.Group = g.I("index"); p.W = c.I("width"); p.H = c.I("height"); break; }
                foreach (Hash sd in List(g, "side_data_list")) if (sd.ContainsKey("rotation")) p.Rotation = sd.I("rotation");
                if (p.Group >= 0) return;
            }
        }

        // reads through the file without decoding: length in seconds (0 = unknown) and number of pictures
        static double Count(string path, out long frames)
        {
            frames = 0;
            if (Tools.Ffmpeg == null) return 0;
            RunResult r = ChildProc.Run(Tools.Ffmpeg, new[] { "-hide_banner", "-nostdin", "-v", "error", "-i", path, "-map", "0:v:0?", "-map", "0:a:0?", "-c", "copy", "-f", "null", "-progress", "pipe:1", "-nostats", "-" }, 60000);
            if (r.TimedOut || r.ExitCode != 0) return 0;
            double t = 0;
            foreach (string l in r.StdOut.Split('\n'))
            {
                if (l.StartsWith("out_time_us=")) t = Math.Max(t, U.ToNum(l.Substring(12), 0) / 1e6);
                else if (l.StartsWith("frame=")) frames = Math.Max(frames, (long)U.ToNum(l.Substring(6), 0));
            }
            return t;
        }

        // a palette PNG is only transparent when it has a tRNS chunk (always before the pixels)
        static bool PngHasTransparency(string path)
        {
            try
            {
                using (FileStream s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    byte[] b = new byte[8]; s.Position = 8;
                    while (s.Read(b, 0, 8) == 8)
                    {
                        string type = Encoding.ASCII.GetString(b, 4, 4);
                        if (type == "tRNS") return true;
                        if (type == "IDAT" || type == "IEND") return false;
                        s.Position += ((long)b[0] << 24 | (long)b[1] << 16 | (long)b[2] << 8 | b[3]) + 4;
                    }
                }
            }
            catch { }
            return true;
        }

        static string Standard(double fps)
        {
            string[] s = { "24000/1001", "24", "25", "30000/1001", "30", "48", "50", "60000/1001", "60", "120" };
            return s.FirstOrDefault(x => Rate(x) >= fps * 0.995) ?? "120";
        }

        internal static double Rate(string r)
        {
            if (string.IsNullOrEmpty(r)) return 0;
            string[] x = r.Split('/');
            if (x.Length == 2) { double a = U.ToNum(x[0], 0), b = U.ToNum(x[1], 0); return b > 0 ? a / b : 0; }
            return U.ToNum(r, 0);
        }
    }

    public class ConvTarget
    {
        public string Id, Group, Label, Ext, Kind, Family;
        public override string ToString() { return Label; }
    }

    public static class Targets
    {
        public static readonly List<ConvTarget> All = new List<ConvTarget> {
            T("v-h264", "Video", "H.264 · MP4 (plays everywhere, editor-friendly)", "mp4", "video", "h264"),
            T("v-hevc", "Video", "H.265 / HEVC · MP4 (half the size of H.264)", "mp4", "video", "hevc"),
            T("v-av1", "Video", "AV1 · MP4 (smallest files, newer devices)", "mp4", "video", "av1"),
            T("v-vp9", "Video", "VP9 · WebM (web)", "webm", "video", "vp9"),
            T("v-prores", "Video", "ProRes · MOV (editing intermediate, huge)", "mov", "video", "prores"),
            T("v-dnxhr", "Video", "DNxHR HQ · MOV (editing intermediate, huge)", "mov", "video", "dnxhr"),
            T("r-mp4", "Video", "Remux to MP4 (change container, no re-encode)", "mp4", "remux", "copy"),
            T("r-mkv", "Video", "Remux to MKV (change container, no re-encode)", "mkv", "remux", "copy"),
            T("r-mov", "Video", "Remux to MOV (change container, no re-encode)", "mov", "remux", "copy"),
            T("g-gif", "Video", "Animated GIF", "gif", "gif", "gif"),
            T("a-mp3", "Audio", "MP3", "mp3", "audio", "mp3"),
            T("a-aac", "Audio", "AAC · M4A", "m4a", "audio", "aac"),
            T("a-opus", "Audio", "Opus", "opus", "audio", "opus"),
            T("a-flac", "Audio", "FLAC (lossless)", "flac", "audio", "flac"),
            T("a-wav", "Audio", "WAV (uncompressed)", "wav", "audio", "wav"),
            T("i-jpg", "Image", "JPEG", "jpg", "image", "jpg"),
            T("i-png", "Image", "PNG (lossless)", "png", "image", "png"),
            T("i-webp", "Image", "WebP", "webp", "image", "webp"),
            T("i-avif", "Image", "AVIF", "avif", "image", "avif"),
            T("i-bmp", "Image", "BMP (uncompressed)", "bmp", "image", "bmp"),
            T("i-tiff", "Image", "TIFF (lossless)", "tiff", "image", "tiff") };

        static ConvTarget T(string id, string g, string l, string e, string k, string f) { return new ConvTarget { Id = id, Group = g, Label = l, Ext = e, Kind = k, Family = f }; }
        public static ConvTarget Get(string id) { return All.FirstOrDefault(t => t.Id == id) ?? All[0]; }

        public static bool Applies(ConvTarget t, ProbeInfo p)
        {
            if (p == null) return true;
            if (t.Kind == "image") return p.Kind == "image" || (p.Kind == "video" && p.Animated);
            if (t.Kind == "audio") return p.HasAudio;
            return p.Kind == "video";
        }
    }

    // GPU and CPU encoders this FFmpeg build actually has (GPU ones are test-encoded once)
    public static class Encoders
    {
        static HashSet<string> _names, _hwOk = new HashSet<string>(), _filters;
        static int _state; // 0 none, 1 running, 2 done
        public static event Action Ready;
        static int _gen;
        public static bool Detected { get { return _state == 2; } }

        public static void DetectAsync()
        {
            if (Interlocked.CompareExchange(ref _state, 1, 0) != 0) return;
            int gen = Thread.VolatileRead(ref _gen);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { Detect(gen); } catch (Exception ex) { Log.Write("Encoder detection failed: " + ex.Message, "warn"); }
                if (gen != Thread.VolatileRead(ref _gen)) return;   // FFmpeg was changed meanwhile
                _state = 2;
                UiThread.Post(() => { Action a = Ready; if (a != null) a(); });
            });
        }

        // for work that must not start before the encoders are known; never call it on the UI thread
        public static void EnsureDetected(int timeoutMs)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (_state != 2 && sw.ElapsedMilliseconds < timeoutMs) { DetectAsync(); Thread.Sleep(50); }
        }

        public static void Reset() { Interlocked.Increment(ref _gen); _names = null; _hwOk = new HashSet<string>(); _filters = null; _state = 0; }

        static void Detect(int gen)
        {
            HashSet<string> names = new HashSet<string>(), filters = new HashSet<string>();
            if (Tools.Ffmpeg == null) return;
            foreach (string l in ChildProc.Run(Tools.Ffmpeg, new[] { "-hide_banner", "-encoders" }, 20000).StdOut.Split('\n'))
            {
                Match m = Regex.Match(l, @"^\s*[VAS][\.FSXBD]{5}\s+(\S+)"); if (m.Success) names.Add(m.Groups[1].Value);
            }
            foreach (string l in ChildProc.Run(Tools.Ffmpeg, new[] { "-hide_banner", "-filters" }, 20000).StdOut.Split('\n'))
            {
                Match m = Regex.Match(l, @"^\s*[\.TSC]{2,3}\s+(\S+)\s"); if (m.Success) filters.Add(m.Groups[1].Value);
            }
            if (gen != _gen || names.Count == 0) return;
            _names = names; _filters = filters;
            List<string> hw = new List<string>();
            foreach (string fam in new[] { "h264", "hevc", "av1" }) foreach (string v in new[] { "nvenc", "qsv", "amf" }) { string n = fam + "_" + v; if (names.Contains(n)) hw.Add(n); }
            HashSet<string> ok = new HashSet<string>();
            List<Thread> ts = new List<Thread>();
            foreach (string enc in hw)
            {
                string e = enc;
                Thread t = new Thread(() =>
                {
                    RunResult r = ChildProc.Run(Tools.Ffmpeg, new[] { "-hide_banner", "-v", "error", "-f", "lavfi", "-i", "color=black:s=320x240:d=0.2", "-frames:v", "2", "-c:v", e, "-f", "null", "-" }, 20000);
                    if (r.ExitCode == 0) lock (ok) ok.Add(e);
                }) { IsBackground = true };
                t.Start(); ts.Add(t);
            }
            foreach (Thread t in ts) t.Join(25000);
            if (gen != _gen) return;
            lock (ok) _hwOk = new HashSet<string>(ok);
            ok = _hwOk;
            Log.Write("Encoders: GPU " + (ok.Count == 0 ? "none" : string.Join(", ", ok.OrderBy(x => x))));
        }

        public static bool Has(string name) { return _names != null && _names.Contains(name); }
        public static bool HwOk(string name) { return _hwOk.Contains(name); }
        public static bool HasFilter(string f) { return _filters == null || _filters.Contains(f); }
        public static IEnumerable<string> GpuVendors { get { return new[] { "nvenc", "qsv", "amf" }.Where(v => _hwOk.Any(x => x.EndsWith("_" + v))); } }

        public static bool HasGpu(string family) { return _hwOk.Any(x => x.StartsWith(family + "_")); }

        // the sizes GPU encoders accept (tiny videos take the CPU a moment anyway)
        public static bool GpuFits(string family, double w, double h) { return Math.Min(w, h) >= 128 && Math.Max(w, h) >= 256 && Math.Max(w, h) <= (family == "h264" ? 4096 : 8192) && (family != "av1" || w >= 256); }

        // the first encoder of a command that this FFmpeg doesn't have, or null
        public static string Missing(List<string> args)
        {
            HashSet<string> names = _names; if (names == null) return null;
            for (int i = 0; i + 1 < args.Count; i++) if ((args[i].StartsWith("-c:") || args[i] == "-c") && args[i + 1] != "copy" && i > args.IndexOf("-i") && !names.Contains(args[i + 1])) return args[i + 1];
            return null;
        }

        internal static void Pretend(string gpuEncoder) { _hwOk = new HashSet<string>(_hwOk) { gpuEncoder }; }   // tests: a GPU encoder that fails

        public static string VendorLabel(string v) { return v == "nvenc" ? "NVIDIA" : v == "qsv" ? "Intel" : v == "amf" ? "AMD" : "CPU"; }

        // picks the encoder for a codec family; note explains a fallback
        public static string Pick(string family, string pref, out string note)
        {
            note = null;
            string cpu = family == "h264" ? "libx264" : family == "hevc" ? "libx265" : family == "av1" ? (Has("libsvtav1") || _names == null ? "libsvtav1" : "libaom-av1")
                       : family == "vp9" ? "libvpx-vp9" : family == "prores" ? "prores_ks" : family == "dnxhr" ? "dnxhd" : null;
            if (family != "h264" && family != "hevc" && family != "av1") { if (pref != "auto" && pref != "cpu") note = Codecs.Nice(family == "dnxhr" ? "dnxhd" : family) + " has no GPU encoder; the CPU is used."; return cpu; }
            if (pref == "cpu") return cpu;
            if (pref == "auto")
            {
                foreach (string v in new[] { "nvenc", "qsv", "amf" }) if (HwOk(family + "_" + v)) return family + "_" + v;
                return cpu;
            }
            string want = family + "_" + pref;
            if (HwOk(want)) return want;
            note = VendorLabel(pref) + " " + Codecs.Nice(family) + " encoding isn't available on this PC" + (Detected ? "" : " (still checking)") + "; the CPU is used instead.";
            return cpu;
        }

        public static bool IsGpu(string enc) { return enc != null && (enc.EndsWith("_nvenc") || enc.EndsWith("_qsv") || enc.EndsWith("_amf")); }
    }

    public class ConvPlan
    {
        public List<string> Args = new List<string>(), Pass1;
        public string Encoder, EncoderNote, AudioNote, Output, Temp; public bool TwoPass, Tonemap, Flatten;
        public double EffDuration, VKbps, AKbps, OutW, OutH, OutFps;
        // target size: the limit in bytes, the audio bitrate the budget allows, and what was adjusted to fit
        public double FitBytes, SizeAudioK, QualityRatio; public bool AutoScaled, AutoFps, AudioReduced, SourceIsLimit;
        public bool AudioEncoded, FirstTrackOnly, SteadyFps, SubsLost, Deinterlaced;
        internal int VideoEnd;   // Args up to here are the picture (all that the first of two passes needs)
        public string Command { get { return "ffmpeg " + U.ArgString((Pass1 != null ? Pass1.Concat(new[] { "&&", "ffmpeg" }) : Enumerable.Empty<string>()).Concat(Args)); } }
    }

    public static class ConvBuild
    {
        static readonly int[][] Q = {
            new[] { 16, 19, 22, 26, 30 },   // x264
            new[] { 18, 21, 24, 28, 32 },   // x265
            new[] { 20, 27, 32, 39, 46 },   // svt-av1 / aom
            new[] { 20, 27, 32, 38, 45 },   // vp9
            new[] { 18, 21, 24, 28, 32 },   // h264 gpu
            new[] { 20, 23, 26, 30, 34 },   // hevc gpu
            new[] { 22, 28, 33, 39, 45 } }; // av1 gpu

        static int Qv(int table, int level) { return Q[table][Math.Max(1, Math.Min(5, level)) - 1]; }
        static string Pick(int level, params string[] v) { return v[Math.Max(1, Math.Min(5, level)) - 1]; }

        public static bool Editing(ConvTarget t) { return t.Family == "prores" || t.Family == "dnxhr"; }
        // editing formats have a fixed quality: a size or bitrate chosen for another format doesn't apply to them
        public static string RateMode(Hash o, ConvTarget t) { string m = o.S("RateMode"); return t.Kind != "video" || Editing(t) || (m != "size" && m != "kbps") ? "quality" : m; }

        public static double EffStart(ProbeInfo p, Hash o) { double s = Fmt.ParseTime(o.S("TrimStart")); return double.IsNaN(s) || s < 0 || (p.Duration > 0 && s >= p.Duration) ? 0 : s; }
        public static double EffDuration(ProbeInfo p, Hash o)
        {
            double s = EffStart(p, o), e = Fmt.ParseTime(o.S("TrimEnd"));
            double end = double.IsNaN(e) || e <= s || (p.Duration > 0 && e > p.Duration) ? p.Duration : e;
            return Math.Max(0, end - s);
        }

        // why the chosen start or end can't be used for this file, or null
        public static string TrimProblem(ProbeInfo p, Hash o)
        {
            if (p.Kind == "image") return null;
            string a = o.S("TrimStart").Trim(), b = o.S("TrimEnd").Trim();
            double s = Fmt.ParseTime(a), e = Fmt.ParseTime(b);
            if (a.Length > 0 && double.IsNaN(s)) return "The start time “" + a + "” isn't a time, so it's ignored. Use 1:30 or 90.";
            if (b.Length > 0 && double.IsNaN(e)) return "The end time “" + b + "” isn't a time, so it's ignored. Use 1:30 or 90.";
            if (a.Length > 0 && p.Duration > 0 && s >= p.Duration) return "The start time is past the end of this file (" + Fmt.Clock(p.Duration) + "), so the start isn't trimmed.";
            if (b.Length > 0 && e <= EffStart(p, o)) return "The end time is before the start, so the end isn't trimmed.";
            return null;
        }

        // HDR to normal colours. Files that only say "HDR curve" get the BT.2020 colours that always go with it, else zscale refuses.
        static string TonemapFilter(ProbeInfo p)
        {
            string tags = "";
            if (p.Primaries.Length == 0 || p.Primaries == "unknown") tags += ":color_primaries=bt2020";
            if (p.Matrix.Length == 0 || p.Matrix == "unknown" || p.Matrix == "reserved") tags += ":colorspace=bt2020nc";
            return (tags.Length > 0 ? "setparams=" + tags.Substring(1) + "," : "") + "zscale=t=linear:npl=100,format=gbrpf32le,zscale=p=bt709,tonemap=tonemap=hable:desat=0,zscale=t=bt709:m=bt709:r=tv";
        }
        static bool WantTonemap(ProbeInfo p, Hash o, bool keepsHdr) { string tm = o.S("Tonemap"); return p.Hdr && tm != "off" && (tm == "on" || !keepsHdr) && Encoders.HasFilter("zscale"); }

        // one picture from two halves, at the same frame rate; pictures that aren't marked as halves stay as they are
        static string DeinterlaceFilter(ProbeInfo p, Hash o, ConvPlan plan)
        {
            string f = !p.Interlaced || !o.B("Deinterlace") ? null : Encoders.HasFilter("bwdif") ? "bwdif" : Encoders.HasFilter("yadif") ? "yadif" : null;
            if (f == null) return null;
            plan.Deinterlaced = true;
            return f + "=mode=send_frame:deint=interlaced";
        }

        static void Location(ProbeInfo p, Hash o, List<string> a) { if (p.Location.Length > 0 && o.B("KeepMeta")) a.AddRange(new[] { "-metadata", "location=" + p.Location }); }

        // sampleStart/sampleLen >= 0 build a short measurement run instead of the full conversion
        public static ConvPlan Build(ProbeInfo p, Hash o, ConvTarget t, string output, string temp, double sampleStart = -1, double sampleLen = -1, bool noAudio = false)
        {
            ConvPlan plan = new ConvPlan { Output = output, Temp = temp };
            bool sample = sampleLen > 0;
            double start = sample ? sampleStart : EffStart(p, o);
            double dur = sample ? sampleLen : EffDuration(p, o);
            plan.EffDuration = dur;
            List<string> pre = new List<string> { "-hide_banner", "-nostdin", "-y", "-v", "error" };
            if (o.B("HwDecode") && t.Kind != "image" && t.Kind != "remux" && t.Kind != "audio" && p.Kind == "video") { pre.Add("-hwaccel"); pre.Add("auto"); }
            if (t.Kind == "remux") { pre.Add("-fflags"); pre.Add("+genpts"); }
            if (p.AlphaTrack && (t.Kind == "gif" || (t.Family == "prores" && o.S("Prores") == "4444"))) { pre.Add("-c:v"); pre.Add(p.VCodec == "vp8" ? "libvpx" : "libvpx-vp9"); }
            if (p.Kind != "image" && start > 0.001) { pre.Add("-ss"); pre.Add(U.F(start, "0.###")); }
            pre.Add("-i"); pre.Add(p.Path);
            List<string> a = new List<string>();
            bool trimmed = p.Kind != "image" && t.Kind != "image" && dur > 0 && (sample || p.Duration <= 0 || dur < p.Duration - 0.05);
            if (trimmed) { a.Add("-t"); a.Add(U.F(dur, "0.###")); }
            int thr = Conf.S.H("Performance").I("FfThreads");

            if (t.Kind == "remux") BuildRemux(p, o, t, a, plan);
            else if (t.Kind == "audio") BuildAudioTarget(p, o, t, a, plan);
            else if (t.Kind == "image") BuildImage(p, o, t, a, plan);
            else if (t.Kind == "gif") BuildGif(p, o, a, plan);
            else BuildVideo(p, o, t, a, plan, sample, noAudio);

            List<string> extra = new List<string>();
            if (t.Kind != "image" && thr > 0 && t.Kind != "remux") { extra.Add("-threads"); extra.Add(thr.ToString()); }
            extra.AddRange(U.SplitArgs(Conf.S.H("Advanced").S("ExtraFfmpeg")));
            string[] progress = { "-progress", "pipe:1", "-stats_period", "0.5", "-nostats" };
            if (plan.TwoPass && !sample)
            {
                string log = System.IO.Path.Combine(AppPaths.Temp, "pass-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                plan.Pass1 = new List<string>(pre); plan.Pass1.AddRange(a.Take(plan.VideoEnd)); plan.Pass1.AddRange(extra);
                plan.Pass1.AddRange(new[] { "-pass", "1", "-passlogfile", log, "-an", "-sn", "-dn", "-f", "null" }); plan.Pass1.AddRange(progress); plan.Pass1.Add("NUL");
                extra.AddRange(new[] { "-pass", "2", "-passlogfile", log });
            }
            plan.Args = new List<string>(pre); plan.Args.AddRange(a); plan.Args.AddRange(extra); plan.Args.AddRange(progress); plan.Args.Add(temp);
            return plan;
        }

        static void BuildRemux(ProbeInfo p, Hash o, ConvTarget t, List<string> a, ConvPlan plan)
        {
            // camera data tracks (timecode, GPS) have no place in the new container and make FFmpeg give up, so they're left out
            if (t.Ext == "mkv") a.AddRange(new[] { "-map", "0:v?", "-map", "0:a?" });
            else
            {
                a.AddRange(new[] { "-map", "0:V?" });
                if (t.Ext == "mp4" && p.CoverIndex >= 0 && (p.CoverCodec == "mjpeg" || p.CoverCodec == "png")) a.AddRange(new[] { "-map", "0:" + p.CoverIndex });
                a.AddRange(new[] { "-map", "0:a?" });
            }
            a.AddRange(new[] { "-c", "copy" });
            if (o.B("Normalize") && p.HasAudio)
            {
                for (int i = 0; i < p.Audio.Count; i++) plan.AKbps += EncodeAudio(p.Audio[i], Spec(p, i), "aac", AacAuto(p.Audio[i]), true, a);
                plan.AudioEncoded = true;
            }
            Subtitles(p, t, a, plan);
            if (t.Ext == "mkv") { if (p.Format.Contains("matroska")) a.AddRange(new[] { "-map", "0:t?" }); }
            else { a.AddRange(new[] { "-movflags", "+faststart" }); if (p.VCodec == "hevc") a.AddRange(new[] { "-tag:v:0", "hvc1" }); }
            a.AddRange(new[] { "-map_metadata", o.B("KeepMeta") ? "0" : "-1", "-map_chapters", o.B("KeepMeta") ? "0" : "-1" });
            if (t.Ext != "mkv") Location(p, o, a);
            plan.Encoder = "copy";
        }

        static readonly string[] MkvSubs = { "subrip", "ass", "ssa", "webvtt", "hdmv_pgs_subtitle", "hdmv_text_subtitle", "dvd_subtitle", "dvb_subtitle" };
        // keeps every subtitle track the container can hold (text ones are converted)
        static void Subtitles(ProbeInfo p, ConvTarget t, List<string> a, ConvPlan plan)
        {
            int n = 0;
            foreach (SubTrack s in p.Subs)
            {
                bool text = Codecs.TextSubs(s.Codec);
                string c = t.Ext == "mkv" ? (MkvSubs.Contains(s.Codec) ? "copy" : text ? "srt" : null) : !text ? null : t.Ext == "webm" ? "webvtt" : "mov_text";
                if (c == null) { plan.SubsLost = true; continue; }
                a.AddRange(new[] { "-map", "0:" + s.Index, "-c:s:" + n, c }); n++;
            }
        }

        static void BuildGif(ProbeInfo p, Hash o, List<string> a, ConvPlan plan)
        {
            // never more pictures than the source has
            double src = p.SteadyFps != null ? Math.Max(p.Fps, Probe.Rate(p.SteadyFps)) : p.Fps, fps = Math.Max(1, Math.Min(50, o.I("GifFps", 15)));
            if (src > 0) fps = Math.Min(fps, src);
            double w = p.W * p.Sar, h = p.H, want = U.ToNum(o.S("GifWidth"), 0);   // GIF pixels are square
            if (want > 0 && want < w) { h = h * want / w; w = want; }
            plan.OutW = Math.Max(1, Math.Round(w)); plan.OutH = Math.Max(1, Math.Round(h)); plan.OutFps = fps; plan.Tonemap = WantTonemap(p, o, false);
            string de = DeinterlaceFilter(p, o, plan), f = "[0:" + p.VIndex + "]" + (de == null ? "" : de + ",") + "fps=" + U.F(fps) + (plan.OutW != p.W || plan.OutH != p.H ? ",scale=" + plan.OutW + ":" + plan.OutH + ":flags=lanczos,setsar=1" : "") + (plan.Tonemap ? "," + TonemapFilter(p) + ",format=rgb24" : "") + ",split[s0][s1];";
            // one palette for the whole clip looks best but holds every picture in memory; long clips get a palette per picture
            bool longClip = plan.EffDuration <= 0 || plan.EffDuration * fps * plan.OutW * plan.OutH * 4 > 800e6;
            f += longClip ? "[s0]palettegen=stats_mode=single[p];[s1][p]paletteuse=new=1:dither=bayer:bayer_scale=5"
                          : "[s0]palettegen=stats_mode=diff[p];[s1][p]paletteuse=dither=bayer:bayer_scale=5:diff_mode=rectangle";
            a.AddRange(new[] { "-filter_complex", f, "-an", "-loop", o.B("GifLoop") ? "0" : "-1" });
            plan.Encoder = "gif";
        }

        static void BuildVideo(ProbeInfo p, Hash o, ConvTarget t, List<string> a, ConvPlan plan, bool sample, bool noAudio)
        {
            string note;
            string enc = Encoders.Pick(t.Family, o.S("Encoder"), out note);
            bool gpu = Encoders.IsGpu(enc);
            int q = o.I("Quality", 3), sp = o.I("Speed", 3);
            bool tenBit = o.B("TenBit") && p.BitDepth >= 10 && (t.Family == "hevc" || t.Family == "av1" || t.Family == "vp9");
            // tone-mapping: HDR source going to an 8-bit target (or forced)
            bool doTm = WantTonemap(p, o, tenBit);
            plan.Tonemap = doTm;
            if (doTm) tenBit = false;
            string mode = RateMode(o, t);
            // target size: the budget decides the audio bitrate and, unless a resolution is chosen, how far to scale down
            bool sizeMode = mode == "size";
            double sizeVideoK = 0, fpsCap = 0;
            if (sizeMode)
            {
                double d0 = p.Duration > 0 ? Math.Max(0.1, EffDuration(p, o)) : 600;
                double fudge = o.D("SizeFudge", 1); if (fudge <= 0 || fudge > 2) fudge = 1;
                double raw = o.D("TargetMB") * 8388.608 / d0;   // MB -> kbit/s; the container takes 3%, at least 6 kbit/s
                double total = Math.Min(raw * 0.97, raw - 6) * fudge;
                plan.FitBytes = o.D("TargetMB") * 1048576;
                // a bigger target than the source needs would only blow the file up
                double limit = SourceVideoK(p) * 1.05 * Math.Max(1, GoodBpp(t.Family, gpu) / GoodBpp(p.VCodec, false));
                plan.SizeAudioK = SizeAudio(p, o, t, limit > 0 && total - limit > 320 ? 1e6 : total);
                sizeVideoK = Math.Max(20, total - plan.SizeAudioK);
                if (enc != "libx264" && enc != "libvpx-vp9") sizeVideoK *= 0.96;   // one pass aims less exactly: leave room rather than encode twice
                if (limit > 0 && sizeVideoK > limit) { sizeVideoK = Math.Max(100, limit); plan.SourceIsLimit = true; }
            }
            double w = p.W, h = p.H;
            int target = (int)U.ToNum(o.S("Res"), 0);
            if (sizeMode && o.B("SizeAutoScale") && target <= 0 && p.W > 0 && p.H > 0 && !plan.SourceIsLimit)
            {
                double f0 = p.Fps > 0 ? p.Fps : 30, uf = U.ToNum(o.S("Fps"), 0); if (uf > 0 && uf < f0) f0 = uf;
                int pick = FitResolution(p, t.Family, gpu, sizeVideoK, f0, out fpsCap);
                if (pick > 0 && pick < Math.Min(p.W, p.H)) { target = pick; plan.AutoScaled = true; }
            }
            List<string> vf = new List<string>();
            string de = DeinterlaceFilter(p, o, plan); if (de != null) vf.Add(de);
            // then the frame rate: the other steps have less to do
            double fps = p.Fps, tf = U.ToNum(o.S("Fps"), 0);
            if (fpsCap > 0 && (tf <= 0 || tf > fpsCap) && fps > fpsCap + 0.01) { tf = fpsCap; plan.AutoFps = true; }
            if (tf > 0 && tf < p.Fps - 0.05)
            {
                // 59.94 fps becomes 29.97, not 30: an even step, so motion stays smooth
                bool ntsc = Math.Abs(p.Fps * 1.001 - Math.Round(p.Fps * 1.001)) < 0.004 && Math.Abs(p.Fps - Math.Round(p.Fps)) > 0.01 && (tf == 24 || tf == 30 || tf == 60);
                vf.Add("fps=" + (ntsc ? tf * 1000 + "/1001" : U.F(tf))); fps = ntsc ? tf / 1.001 : tf;
            }
            else if (Editing(t) && p.SteadyFps != null) { vf.Add("fps=" + p.SteadyFps); fps = Probe.Rate(p.SteadyFps); plan.SteadyFps = true; }
            if (target > 0 && Math.Min(p.W, p.H) > target)
            {
                double k = target / (double)Math.Min(p.W, p.H);
                w = p.W <= p.H ? target : Math.Round(p.W * k / 2) * 2; h = p.W <= p.H ? Math.Round(p.H * k / 2) * 2 : target;
                w = Math.Max(2, w); h = Math.Max(2, h);
                vf.Add("scale=" + w + ":" + h + ":flags=lanczos" + (p.Sar == 1 ? ",setsar=1" : ""));
            }
            else if ((p.W % 2 == 1 || p.H % 2 == 1) && t.Family != "prores")
            {
                // these codecs need even sizes: cut the last row or column instead of blurring the whole picture
                w = Math.Max(2, p.W - p.W % 2); h = Math.Max(2, p.H - p.H % 2);
                vf.Add(p.W < 2 || p.H < 2 ? "scale=" + w + ":" + h + ",setsar=1" : "crop=" + w + ":" + h + ":0:0");
            }
            if (doTm) vf.Add(TonemapFilter(p));
            else if (p.Rgb) vf.Add("scale=out_color_matrix=bt709:out_range=tv");   // GIFs and some screen recordings; players expect BT.709
            plan.OutW = w; plan.OutH = h; plan.OutFps = fps;
            if (gpu && !Encoders.GpuFits(t.Family, w, h))
            {
                string cpu = Encoders.Pick(t.Family, "cpu", out note); note = null;
                if (o.S("Encoder") != "auto" || Math.Max(w, h) > 4096) note = "The GPU can't encode " + Codecs.Nice(t.Family) + " at " + w + "×" + h + ", so the CPU is used.";
                enc = cpu; gpu = false;
            }
            plan.Encoder = enc; plan.EncoderNote = note;
            string pix;
            if (t.Family == "prores") pix = o.S("Prores") == "4444" ? (p.HasAlpha ? "yuva444p10le" : "yuv444p10le") : "yuv422p10le";
            else if (t.Family == "dnxhr") pix = "yuv422p";
            else if (enc.EndsWith("_qsv") || enc.EndsWith("_amf")) pix = tenBit ? "p010le" : "nv12";
            else if (enc.EndsWith("_nvenc")) pix = tenBit ? "p010le" : "yuv420p";
            else pix = tenBit ? "yuv420p10le" : "yuv420p";
            vf.Add("format=" + pix);
            a.Add("-map"); a.Add("0:" + p.VIndex);
            a.Add("-vf"); a.Add(string.Join(",", vf));
            a.Add("-c:v"); a.Add(enc);
            // rate control
            double kbps = 0;
            if (mode != "quality")
            {
                kbps = sizeMode ? sizeVideoK : Math.Max(50, o.D("Kbps"));
                plan.VKbps = kbps;
                plan.QualityRatio = kbps * 1000 / Math.Max(1, w * h * Math.Max(1, fps)) / GoodBpp(t.Family, gpu);
            }
            switch (enc)
            {
                case "libx264":
                    a.AddRange(new[] { "-preset", Pick(sp, "veryfast", "faster", "medium", "slow", "slower") });
                    if (kbps > 0) { a.AddRange(new[] { "-b:v", (int)kbps + "k" }); if (mode == "size") plan.TwoPass = true; else a.AddRange(new[] { "-maxrate", (int)(kbps * 1.5) + "k", "-bufsize", (int)(kbps * 2) + "k" }); }
                    else a.AddRange(new[] { "-crf", Qv(0, q).ToString() });
                    a.AddRange(new[] { "-profile:v", "high" });
                    break;
                case "libx265":
                    a.AddRange(new[] { "-preset", Pick(sp, "veryfast", "faster", "medium", "slow", "slower"), "-tag:v", "hvc1" });
                    if (kbps > 0) a.AddRange(new[] { "-b:v", (int)kbps + "k", "-maxrate", (int)(kbps * 1.5) + "k", "-bufsize", (int)(kbps * 2) + "k" });
                    else a.AddRange(new[] { "-crf", Qv(1, q).ToString() });
                    a.AddRange(new[] { "-x265-params", "log-level=error" });
                    break;
                case "libsvtav1":
                    a.AddRange(new[] { "-preset", Pick(sp, "12", "10", "8", "6", "4") });
                    if (kbps > 0) a.AddRange(new[] { "-b:v", (int)kbps + "k" }); else a.AddRange(new[] { "-crf", Qv(2, q).ToString() });
                    a.AddRange(new[] { "-svtav1-params", "tune=0" });
                    break;
                case "libaom-av1":
                    a.AddRange(new[] { "-cpu-used", Pick(sp, "8", "6", "4", "3", "2"), "-row-mt", "1" });
                    if (kbps > 0) a.AddRange(new[] { "-b:v", (int)kbps + "k" }); else a.AddRange(new[] { "-crf", Qv(2, q).ToString(), "-b:v", "0" });
                    break;
                case "libvpx-vp9":
                    a.AddRange(new[] { "-deadline", "good", "-cpu-used", Pick(sp, "5", "4", "3", "2", "1"), "-row-mt", "1" });
                    if (kbps > 0) { a.AddRange(new[] { "-b:v", (int)kbps + "k" }); if (mode == "size") plan.TwoPass = true; }
                    else a.AddRange(new[] { "-crf", Qv(3, q).ToString(), "-b:v", "0" });
                    if (tenBit) a.AddRange(new[] { "-profile:v", "2" });
                    break;
                case "prores_ks":
                    {
                        string pr = o.S("Prores");
                        a.AddRange(new[] { "-profile:v", pr == "proxy" ? "0" : pr == "lt" ? "1" : pr == "422" ? "2" : pr == "4444" ? "4" : "3", "-vendor", "apl0" });
                        break;
                    }
                case "dnxhd":
                    a.AddRange(new[] { "-profile:v", "dnxhr_hq" });
                    break;
                default:
                    if (enc.EndsWith("_nvenc"))
                    {
                        a.AddRange(new[] { "-preset", Pick(sp, "p1", "p3", "p5", "p6", "p7"), "-tune", "hq" });
                        int tbl = t.Family == "h264" ? 4 : t.Family == "hevc" ? 5 : 6;
                        if (kbps > 0) a.AddRange(new[] { "-rc", "vbr", "-b:v", (int)kbps + "k", "-maxrate", (int)(kbps * 1.5) + "k", "-bufsize", (int)(kbps * 2) + "k", "-multipass", "fullres" });
                        else a.AddRange(new[] { "-rc", "vbr", "-cq", Qv(tbl, q).ToString(), "-b:v", "0" });
                        if (t.Family == "hevc") a.AddRange(new[] { "-tag:v", "hvc1" });
                        if (t.Family == "h264") a.AddRange(new[] { "-profile:v", "high" });
                    }
                    else if (enc.EndsWith("_qsv"))
                    {
                        a.AddRange(new[] { "-preset", Pick(sp, "veryfast", "faster", "medium", "slow", "veryslow") });
                        if (kbps > 0) a.AddRange(new[] { "-b:v", (int)kbps + "k", "-maxrate", (int)(kbps * 1.5) + "k" });
                        else a.AddRange(new[] { "-global_quality", Qv(t.Family == "av1" ? 6 : 4, q).ToString() });
                        if (t.Family == "hevc") a.AddRange(new[] { "-tag:v", "hvc1" });
                    }
                    else if (enc.EndsWith("_amf"))
                    {
                        a.AddRange(new[] { "-quality", Pick(sp, "speed", "speed", "balanced", "quality", "quality") });
                        if (kbps > 0) a.AddRange(new[] { "-rc", "vbr_peak", "-b:v", (int)kbps + "k", "-maxrate", (int)(kbps * 1.5) + "k" });
                        else { string qp = Qv(t.Family == "av1" ? 6 : 4, q).ToString(); a.AddRange(new[] { "-rc", "cqp", "-qp_i", qp, "-qp_p", qp }); }
                        if (t.Family == "hevc") a.AddRange(new[] { "-tag:v", "hvc1" });
                    }
                    break;
            }
            if (doTm || p.Rgb) a.AddRange(new[] { "-color_primaries", "bt709", "-color_trc", "bt709", "-colorspace", "bt709" });
            plan.VideoEnd = a.Count;
            List<string> aud = new List<string>();
            BuildAudioForVideo(p, o, t, aud, plan);
            if (noAudio) a.Add("-an"); else a.AddRange(aud);
            if (sample || Editing(t)) { a.Add("-sn"); plan.SubsLost = Editing(t) && p.Subs.Count > 0; } else if (p.Subs.Count > 0) Subtitles(p, t, a, plan); else a.Add("-sn");
            a.AddRange(new[] { "-map_metadata", o.B("KeepMeta") ? "0" : "-1", "-map_chapters", o.B("KeepMeta") ? "0" : "-1" });
            if (t.Ext == "mp4" || t.Ext == "mov") { if (o.B("Faststart")) a.AddRange(new[] { "-movflags", "+faststart" }); Location(p, o, a); }
            a.Add("-dn");
        }

        static readonly string[] Mp4Audio = { "aac", "mp3", "ac3", "eac3", "alac" };

        // bits per pixel per frame that look good for each codec (GPU encoders need about a quarter more)
        public static double GoodBpp(string family, bool gpu)
        {
            double b = family == "h264" ? 0.06 : family == "hevc" ? 0.04 : family == "vp9" ? 0.045 : family == "av1" ? 0.033 : 0.06;
            return gpu ? b * 1.25 : b;
        }

        // the source's own picture bitrate in kbit/s, 0 when unknown
        static double SourceVideoK(ProbeInfo p)
        {
            if (p.Duration <= 0 || p.Size <= 0) return 0;
            return Math.Max(0, p.Size * 8 / p.Duration / 1000 - p.Audio.Sum(x => x.Bitrate) / 1000);
        }

        // the largest resolution whose picture still holds up at this bitrate (never below 360p; 30 fps when even that is tight)
        static int FitResolution(ProbeInfo p, string family, bool gpu, double vk, double fps, out double fpsCap)
        {
            fpsCap = 0;
            int src = (int)Math.Min(p.W, p.H);
            double aspect = Math.Max(p.W, p.H) / (double)Math.Max(1, src);
            List<int> cands = new List<int> { src };
            cands.AddRange(new[] { 2160, 1440, 1080, 720, 540, 480, 360 }.Where(s => s < src));
            double good = GoodBpp(family, gpu);
            foreach (int c in cands) if (vk * 1000 / (c * (double)c * aspect * fps) / good >= 0.7) return c;
            if (fps > 31) fpsCap = 30;
            return cands.Last();
        }

        // audio for a size target: what the settings ask for, but at most ~15% of the budget
        static double SizeAudio(ProbeInfo p, Hash o, ConvTarget t, double totalK)
        {
            if (!p.HasAudio || o.S("Audio") == "none") return 0;
            double want = AudioKbpsGuess(p, o), cap = Math.Max(32, totalK * 0.15);
            if (o.S("Audio") == "auto" || o.S("Audio") == "copy")
            {
                AudioTrack a = p.Audio[0];   // already small enough: copied as it is
                if (!o.B("Normalize") && a.Bitrate > 0 && a.Bitrate / 1000 <= Math.Min(200, cap * 1.1) && Fits(a, t.Ext == "webm", false)) return a.Bitrate / 1000;
                want = Math.Min(want, 160);
            }
            foreach (double k in new double[] { 320, 256, 192, 160, 128, 96, 64, 48 }) if (k <= want + 0.5 && k <= cap) return k;
            return totalK < 60 ? 24 : 32;
        }

        static double AudioKbpsGuess(ProbeInfo p, Hash o)
        {
            if (!p.HasAudio || o.S("Audio") == "none") return 0;
            Match m = Regex.Match(o.S("Audio"), @"(\d+)$");
            if (m.Success) return U.ToNum(m.Groups[1].Value, 192);
            return p.ABitrate > 0 ? Math.Min(320, p.ABitrate / 1000) : 192;
        }

        static string Spec(ProbeInfo p, int i) { return p.AStreams > 1 ? ":a:" + i : ":a"; }
        static int AacAuto(AudioTrack t) { bool rich = !Codecs.LossyAudio(t) || t.Bitrate > 250000; return t.Channels > 2 ? (rich ? 448 : 384) : rich ? 256 : 192; }

        // EBU R128 loudness. The filter works at 192 kHz, so the sound has to be brought back to a normal rate afterwards.
        static string LoudFilter(int rate) { return "loudnorm=I=-14:TP=-1.5:LRA=11,aresample=" + rate; }
        static int OutRate(string codec, int src)
        {
            if (codec == "libopus") return 48000;
            if (src <= 0) return 48000;
            if (codec == "libmp3lame") return src > 48000 ? (src % 44100 == 0 ? 44100 : 48000) : src;
            if (codec == "aac") return Math.Min(96000, src);
            return src;
        }

        // adds one encoded audio track and returns its bitrate. loud = even out the loudness
        static double EncodeAudio(AudioTrack t, string spec, string codec, double kbps, bool loud, List<string> a)
        {
            a.Add("-c" + spec); a.Add(codec);
            if (kbps > 0) { a.Add("-b" + spec); a.Add((int)kbps + "k"); }
            List<string> f = new List<string>();
            if (loud) f.Add(LoudFilter(OutRate(codec, t.Rate)));
            // Opus only takes these speaker layouts; "5.1(side)" from AC3 and DTS isn't one of them
            if (codec == "libopus" && t.Channels > 2) f.Add("aformat=channel_layouts=stereo|3.0|quad|5.0|5.1|6.1|7.1");
            if (f.Count > 0) { a.Add("-filter" + spec); a.Add(string.Join(",", f)); }
            return kbps > 0 ? kbps : Math.Max(1, t.Rate) * Math.Max(1, t.Channels) * (codec.Contains("24") ? 24 : codec.Contains("32") ? 32 : 16) / 1000.0;
        }

        static bool Fits(AudioTrack t, bool webm, bool mov) { return webm ? t.Codec == "opus" || t.Codec == "vorbis" : mov ? t.Codec.StartsWith("pcm_") || t.Codec == "aac" : Mp4Audio.Contains(t.Codec); }

        static void BuildAudioForVideo(ProbeInfo p, Hash o, ConvTarget t, List<string> a, ConvPlan plan)
        {
            string au = o.S("Audio");
            if (!p.HasAudio || au == "none") { a.Add("-an"); return; }
            bool mov = Editing(t), webm = t.Ext == "webm", loud = o.B("Normalize");
            AudioTrack first = p.Audio[0];
            if (plan.SizeAudioK > 0)
            {
                // one track: more would eat the budget, and the places that limit file size only play the first
                plan.FirstTrackOnly = p.AStreams > 1; plan.AKbps = plan.SizeAudioK;
                a.Add("-map"); a.Add("0:a:0");
                if ((au == "copy" || au == "auto") && !loud && Fits(first, webm, mov) && first.Bitrate > 0 && first.Bitrate / 1000 <= plan.SizeAudioK + 1) { a.AddRange(new[] { "-c:a", "copy" }); return; }
                string codec = webm || au.StartsWith("opus") ? "libopus" : "aac";
                EncodeAudio(first, ":a", codec, plan.SizeAudioK, loud, a); plan.AudioEncoded = true;
                if (plan.SizeAudioK <= 32) a.AddRange(new[] { "-ac", "1" }); else if (first.Channels > 2) a.AddRange(new[] { "-ac", "2" });
                plan.AudioReduced = plan.SizeAudioK < Math.Min(AudioKbpsGuess(p, o), au == "auto" || au == "copy" ? 160 : 1e9) * 0.85;
                return;
            }
            a.Add("-map"); a.Add("0:a");
            Match m = Regex.Match(au, @"^(aac|opus)(\d+)$");
            for (int i = 0; i < p.Audio.Count; i++)
            {
                AudioTrack s = p.Audio[i]; string spec = Spec(p, i); bool fits = Fits(s, webm, mov);
                if (!loud && fits && (au == "copy" || (au == "auto" && !mov))) { a.Add("-c" + spec); a.Add("copy"); plan.AKbps += s.Bitrate > 0 ? s.Bitrate / 1000 : s.Codec.StartsWith("pcm_") ? s.Rate * s.Channels * s.Bits / 1000.0 : 192; continue; }
                if (au == "copy" && !fits) plan.AudioNote = Codecs.Nice(s.Codec) + " audio can't be copied into " + t.Ext.ToUpperInvariant() + ", so it is converted.";
                plan.AudioEncoded = true;
                if (m.Success)
                {
                    string codec = m.Groups[1].Value == "opus" ? "libopus" : "aac";
                    if (webm && codec == "aac") { codec = "libopus"; plan.AudioNote = "WebM can't hold AAC, so Opus is used."; }
                    else if (!webm && codec == "libopus") plan.AudioNote = "Opus audio in " + t.Ext.ToUpperInvariant() + " doesn't play in some editors and older players.";
                    plan.AKbps += EncodeAudio(s, spec, codec, U.ToNum(m.Groups[2].Value, 192), loud, a);
                }
                else if (mov) plan.AKbps += EncodeAudio(s, spec, s.Bits >= 24 ? "pcm_s24le" : "pcm_s16le", 0, loud, a);
                else if (webm) plan.AKbps += EncodeAudio(s, spec, "libopus", s.Channels > 2 ? 320 : 128, loud, a);
                else plan.AKbps += EncodeAudio(s, spec, "aac", AacAuto(s), loud, a);
            }
        }

        static void BuildAudioTarget(ProbeInfo p, Hash o, ConvTarget t, List<string> a, ConvPlan plan)
        {
            a.Add("-map"); a.Add("0:a:0");
            bool cover = p.CoverIndex >= 0 && (t.Family == "mp3" || t.Family == "aac" || t.Family == "flac");
            if (cover)
            {
                a.AddRange(new[] { "-map", "0:" + p.CoverIndex, "-disposition:v:0", "attached_pic" });
                a.AddRange(p.CoverCodec == "mjpeg" || p.CoverCodec == "png" ? new[] { "-c:v", "copy" } : new[] { "-c:v", "mjpeg", "-q:v", "3", "-pix_fmt", "yuvj420p" });
            }
            else a.Add("-vn");
            AudioTrack s = p.Audio.Count > 0 ? p.Audio[0] : new AudioTrack(); bool loud = o.B("Normalize");
            double raw = Math.Max(1, s.Rate) * Math.Max(1, s.Channels) / 1000.0;
            switch (t.Family)
            {
                case "mp3":
                    {
                        string m = o.S("Mp3"); bool vbr = m == "v0" || m == "v2"; double max = Math.Min(2, Math.Max(1, s.Channels)) / 2.0;
                        EncodeAudio(s, ":a", "libmp3lame", vbr ? 0 : U.ToNum(m, 320), loud, a);
                        if (vbr) { a.Add("-q:a"); a.Add(m.Substring(1)); plan.AKbps = (m == "v0" ? 245 : 190) * (max < 1 ? 0.6 : 1); } else plan.AKbps = U.ToNum(m, 320);
                        if (s.Rate > 0 && s.Rate <= 12000) plan.AKbps = Math.Min(plan.AKbps, 64); else if (s.Rate > 0 && s.Rate <= 24000) plan.AKbps = Math.Min(plan.AKbps, 160);   // the most MP3 allows at these rates
                        a.AddRange(new[] { "-id3v2_version", "3" });
                        break;
                    }
                case "aac": plan.AKbps = EncodeAudio(s, ":a", "aac", U.ToNum(o.S("Aac"), 256), loud, a); a.AddRange(new[] { "-movflags", "+faststart" }); if (s.Rate > 0) plan.AKbps = Math.Min(plan.AKbps, s.Rate * 6.0 * Math.Max(1, s.Channels) / 1000); break;
                case "opus": plan.AKbps = EncodeAudio(s, ":a", "libopus", U.ToNum(o.S("Opus"), 160), loud, a); break;
                case "flac": EncodeAudio(s, ":a", "flac", 0, loud, a); a.AddRange(new[] { "-compression_level", Math.Max(0, Math.Min(12, o.I("Flac", 5))).ToString() }); plan.AKbps = raw * Math.Min(24, Math.Max(16, s.Bits)) * 0.58; if (loud && s.Bits <= 16) a.AddRange(new[] { "-sample_fmt", "s16" }); break;
                case "wav":
                    {
                        string d = o.S("Wav");
                        plan.AKbps = EncodeAudio(s, ":a", d == "24" ? "pcm_s24le" : d == "32f" ? "pcm_f32le" : "pcm_s16le", 0, loud, a); break;
                    }
            }
            plan.AudioEncoded = true;
            a.AddRange(new[] { "-map_metadata", o.B("KeepMeta") ? "0" : "-1", "-map_chapters", o.B("KeepMeta") ? "0" : "-1" });
            plan.Encoder = t.Family;
        }

        static void BuildImage(ProbeInfo p, Hash o, ConvTarget t, List<string> a, ConvPlan plan)
        {
            int w = p.W, h = p.H;
            string rs = o.S("ImgResize");
            double rv = U.ToNum(rs, 0), k = 1;
            if (rs.EndsWith("%")) k = U.ToNum(rs.TrimEnd('%'), 100) / 100.0; else if (rv > 0 && Math.Max(p.W, p.H) > rv) k = rv / Math.Max(p.W, p.H);
            if (k > 0 && k < 1) { w = (int)Math.Max(1, Math.Round(p.W * k)); h = (int)Math.Max(1, Math.Round(p.H * k)); }
            bool resize = w != p.W || h != p.H, deep = p.BitDepth > 8, gray = p.PixFmt.StartsWith("gray");
            bool keepsAlpha = t.Family != "jpg";
            bool flatten = p.HasAlpha && !keepsAlpha;
            plan.Flatten = flatten; plan.OutW = w; plan.OutH = h; plan.Tonemap = t.Family != "avif" && WantTonemap(p, o, false);
            string fmt;
            switch (t.Family)
            {
                case "jpg": fmt = o.I("ImgQuality", 90) >= 90 ? "yuvj444p" : "yuvj420p"; break;
                case "png": fmt = p.HasAlpha ? (deep ? "rgba64be" : "rgba") : gray ? (deep ? "gray16be" : "gray") : deep ? "rgb48be" : "rgb24"; break;
                case "webp": fmt = p.HasAlpha ? "yuva420p" : "yuv420p"; if (o.B("WebpLossless")) fmt = p.HasAlpha ? "bgra" : "bgr24"; break;
                case "avif": fmt = p.HasAlpha ? "yuva420p" : deep ? "yuv420p10le" : "yuv420p"; break;
                case "bmp": fmt = p.HasAlpha ? "bgra" : "bgr24"; break;
                default: fmt = p.HasAlpha ? (deep ? "rgba64le" : "rgba") : deep ? "rgb48le" : "rgb24"; break;
            }
            string src = p.Group >= 0 ? "[0:g:" + p.Group + "]" : "[0:" + p.VIndex + "]";
            // AVIF says with two tags what its colours mean: read them from the photo's own colour profile, which FFmpeg would drop
            string chain = (t.Family == "avif" && p.HasIcc && Encoders.HasFilter("iccdetect") ? "iccdetect," : "") + (o.B("KeepMeta") || (t.Family == "tiff" && p.HasIcc) ? "" : "sidedata=mode=delete,") + (resize ? "scale=" + w + ":" + h + ":flags=lanczos," : "") + (plan.Tonemap ? TonemapFilter(p) + "," : "");
            bool two = t.Family == "avif" && p.HasAlpha;   // AVIF keeps transparency as a second picture
            if (flatten)
            {
                string bg = Background(o);
                chain = src + chain + "format=rgba[fg];color=c=0x" + bg + ":s=" + w + "x" + h + ",format=rgba[bg];[bg][fg]overlay=shortest=1:format=rgb,format=" + fmt + "[o]";
            }
            else if (two) chain = src + chain + "format=yuva420p,split[c][t];[c]format=yuv420p[o];[t]alphaextract,format=gray[o2]";
            else chain = src + chain + "format=" + fmt + "[o]";
            a.AddRange(new[] { "-filter_complex", chain, "-map", "[o]" });
            if (two) a.AddRange(new[] { "-map", "[o2]" });
            a.AddRange(new[] { "-frames:v", "1" });
            if (!two) a.AddRange(new[] { "-update", "1" });
            int iq = Math.Max(1, Math.Min(100, o.I("ImgQuality", 90)));
            switch (t.Family)
            {
                case "jpg": a.AddRange(new[] { "-c:v", "mjpeg", "-q:v", ((int)Math.Round(2 + (100 - iq) * 29 / 99.0)).ToString() }); break;
                case "png": a.AddRange(new[] { "-c:v", "png", "-compression_level", Math.Max(0, Math.Min(9, o.I("PngLevel", 6))).ToString(), "-pred", "mixed" }); break;
                case "webp": if (o.B("WebpLossless")) a.AddRange(new[] { "-c:v", "libwebp", "-lossless", "1", "-compression_level", "6" }); else a.AddRange(new[] { "-c:v", "libwebp", "-quality", iq.ToString(), "-compression_level", "4" }); break;   // 6 takes twice as long for 1% less
                case "avif": a.AddRange(new[] { "-c:v", "libaom-av1", "-still-picture", "1", "-cpu-used", "6", "-crf", ((int)Math.Round(10 + (100 - iq) * 0.45)).ToString(), "-b:v", "0" }); break;
                case "bmp": a.AddRange(new[] { "-c:v", "bmp" }); break;
                case "tiff": a.AddRange(new[] { "-c:v", "tiff", "-compression_algo", "lzw" }); break;
            }
            a.AddRange(new[] { "-map_metadata", o.B("KeepMeta") ? "0" : "-1" });
            plan.Encoder = t.Family;
        }

        // the colour behind transparent areas, as RRGGBB (white when the box holds something else)
        public static string Background(Hash o) { string c = o.S("Background").Trim().TrimStart('#'); return Regex.IsMatch(c, "^([0-9a-fA-F]{6}|[0-9a-fA-F]{3})$") ? U.NormalizeColor(c) : "FFFFFF"; }
    }

    // ---------------------------------------------------------------------------------------------
    //  Before-you-convert analysis: is it worth it, how long, how big
    // ---------------------------------------------------------------------------------------------
    public class Note { public string Level { get; set; } public string Text { get; set; } public Note(string l, string t) { Level = l; Text = t; } }   // ok | info | warn | pointless | bad

    public class Measurement { public double Kbps, Speed, Wall, ExactSize = -1; public bool Ok, VideoOnly, CpuFallback; public string Error; public string Sig; }

    public class Analysis
    {
        public string Verdict = "good", Headline = "", OutPath = "";
        public List<Note> Notes = new List<Note>();
        public double EstSize = -1, EstTime = -1; public bool Measured, Applicable = true; public ConvPlan Plan;
        public string SizeText { get { return EstSize < 0 ? "—" : "≈ " + U.FormatBytes(EstSize); } }
        public string TimeText { get { return EstTime < 0 ? "—" : EstTime < 1 ? "under a second" : "≈ " + U.FormatDur(EstTime); } }
        public void Add(string lvl, string text) { Notes.Add(new Note(lvl, text)); }
    }

    public static class ConvAnalyze
    {
        public static string Signature(ProbeInfo p, Hash o)
        {
            Hash c = o.Copy();
            foreach (string k in new[] { "OutMode", "OutFolder", "Suffix", "Conflict", "AutoMeasure", "DeleteSource" }) c.Remove(k);
            return U.Sha1Hex(p.Path + "|" + p.Size + "|" + Json.Write(c), 16);
        }

        // the folder for results, or null with a reason when the chosen one can't be used
        public static string OutputDir(ProbeInfo p, Hash o, out string problem)
        {
            problem = null;
            string own = System.IO.Path.GetDirectoryName(p.Path), d = o.S("OutFolder").Trim().Trim('"');
            if (o.S("OutMode") != "custom" || d.Length == 0) return own;
            try
            {
                d = Environment.ExpandEnvironmentVariables(d);
                if (d.IndexOfAny(System.IO.Path.GetInvalidPathChars()) < 0 && d.IndexOfAny(new[] { '*', '?' }) < 0 && Regex.IsMatch(d, @"^([A-Za-z]:([\\/]|$)|\\\\[^\\]+\\[^\\]+)") && d.IndexOf(':', 2) < 0)
                    return System.IO.Path.GetFullPath(d.Length == 2 ? d + "\\" : d);
            }
            catch { }
            problem = "The output folder “" + U.Trunc(d, 80) + "” isn't a valid folder path.";
            return null;
        }

        public static string OutputPath(ProbeInfo p, Hash o, ConvTarget t, HashSet<string> reserved)
        {
            string src = p.Path, bad;
            string dir = OutputDir(p, o, out bad) ?? System.IO.Path.GetDirectoryName(src);
            string suffix = o.S("Suffix"); foreach (char c in System.IO.Path.GetInvalidFileNameChars()) suffix = suffix.Replace(c, '_');
            string bas = System.IO.Path.GetFileNameWithoutExtension(src);
            // Windows stops at 259 characters: shorten the name rather than fail
            int room = 245 - dir.Length - suffix.Length - t.Ext.Length;
            if (bas.Length > room && room >= 12) bas = bas.Substring(0, room);
            bas = (bas + suffix).TrimEnd(' ', '.'); if (bas.Length == 0) bas = "output";
            string path = System.IO.Path.Combine(dir, bas + "." + t.Ext);
            if (string.Equals(path, src, StringComparison.OrdinalIgnoreCase)) path = System.IO.Path.Combine(dir, bas + " (" + t.Ext.ToUpperInvariant() + ")." + t.Ext);
            // two files of one batch never share a result, and a file still waiting in the list is never overwritten
            bool rename = o.S("Conflict") == "rename";
            Func<string, bool> taken = x => (reserved != null && reserved.Contains(x.ToLowerInvariant())) || (File.Exists(x) && (rename || (o.S("Conflict") == "overwrite" && Converter.IsPendingSource(x))));
            string free = path; int i = 2;
            while (taken(free)) free = System.IO.Path.Combine(dir, System.IO.Path.GetFileNameWithoutExtension(path) + " (" + (i++) + ")." + t.Ext);
            if (reserved != null) reserved.Add(free.ToLowerInvariant());
            return free;
        }

        // free space per drive, remembered for a moment: hundreds of files are analysed at once
        static readonly Dictionary<string, KeyValuePair<DateTime, long>> _free = new Dictionary<string, KeyValuePair<DateTime, long>>(StringComparer.OrdinalIgnoreCase);
        static long Free(string root)
        {
            KeyValuePair<DateTime, long> v;
            lock (_free) if (_free.TryGetValue(root, out v) && (DateTime.UtcNow - v.Key).TotalSeconds < 3) return v.Value;
            long f = Native.FreeSpace(root);
            lock (_free) _free[root] = new KeyValuePair<DateTime, long>(DateTime.UtcNow, f);
            return f;
        }

        // rough bits-per-pixel at "Balanced" quality and pixel throughput on a 16-thread CPU, refined by measuring
        static double Bpp(string family, bool gpu) { double b = family == "h264" ? 0.075 : family == "hevc" ? 0.05 : family == "av1" ? 0.038 : family == "vp9" ? 0.048 : family == "prores" ? 3.2 : family == "dnxhr" ? 3.5 : 0.08; return gpu && b < 1 ? b * 1.25 : b; }
        static double PxRate(string enc)
        {
            double cores = Math.Max(1, Environment.ProcessorCount) / 16.0;
            switch (enc)
            {
                case "libx264": return 260e6 * cores; case "libx265": return 55e6 * cores; case "libsvtav1": return 110e6 * cores; case "libaom-av1": return 12e6 * cores;
                case "libvpx-vp9": return 30e6 * cores; case "prores_ks": return 170e6 * cores; case "dnxhd": return 200e6 * cores; case "gif": return 25e6 * cores;
            }
            return Encoders.IsGpu(enc) ? 600e6 : 100e6 * cores;
        }

        // why this kind of file can't become the target, or null
        public static string WhyNot(ProbeInfo p, ConvTarget t)
        {
            if (Targets.Applies(t, p)) return null;
            if (p.Kind == "audio") return "An audio file can't become a " + (t.Kind == "image" ? "picture" : "video") + ".";
            if (p.Kind == "image") return "A picture can only become another picture format.";
            return t.Kind == "image" ? "A video can't become a picture." : "This file has no sound.";
        }

        // the same format again only pays off when the source spends far more data than the chosen quality needs
        static bool MuchSmaller(Analysis an, ProbeInfo p, double size) { return size > 0 && p.Size > 0 && size < p.Size * (an.Measured ? 0.7 : 0.4); }
        const string Again = "It's already {0}, but with far more data than this quality needs. Encoding it again makes it much smaller and loses a little quality.";

        static string Kb(double k) { return U.F(k, "0") + " kbps"; }

        public static Analysis Analyze(ProbeInfo p, Hash o, ConvTarget t, Measurement m, HashSet<string> reserved)
        {
            Analysis an = new Analysis();
            string no = WhyNot(p, t);
            if (no != null) { an.Applicable = false; an.Verdict = "bad"; an.Headline = no; an.Add("bad", no); return an; }
            string badDir; OutputDir(p, o, out badDir); if (badDir != null) an.Add("bad", badDir);
            an.OutPath = OutputPath(p, o, t, reserved);
            Hash used = o; if (m != null && m.CpuFallback) { used = o.Copy(); used["Encoder"] = "cpu"; }
            ConvPlan plan = ConvBuild.Build(p, used, t, an.OutPath, an.OutPath);
            an.Plan = plan;
            double dur = plan.EffDuration;
            bool timed = t.Kind != "image", known = !timed || dur > 0, gpu = Encoders.IsGpu(plan.Encoder), editing = ConvBuild.Editing(t);
            string conflict = o.S("Conflict"), mode = ConvBuild.RateMode(o, t);
            if (File.Exists(an.OutPath)) { if (conflict == "skip") an.Add("warn", "A file with this name already exists, so this file will be skipped."); else if (conflict == "overwrite") an.Add("warn", "An existing file with this name will be overwritten."); }

            // ---- size and time
            double size = -1, time = -1;
            string enc = plan.Encoder;
            if (t.Kind == "remux") { size = p.Size * (p.Duration > 0 && dur > 0 ? Math.Min(1, dur / p.Duration) : 1); time = size / 350e6 + 0.5 + (plan.AudioEncoded ? dur / 60 : 0); an.Measured = true; }
            else if (!known) { }
            else if (m != null && m.Ok)
            {
                an.Measured = true;
                if (m.ExactSize >= 0) { size = m.ExactSize; time = m.Wall; }
                else
                {
                    double vk = m.Kbps;
                    if (mode == "size") vk = m.Kbps > 0 && m.Kbps < plan.VKbps * 0.8 ? m.Kbps : plan.VKbps;   // simple pictures need less than they're allowed
                    size = (vk + (m.VideoOnly ? plan.AKbps : 0)) * 1000 / 8 * dur * 1.005;
                    time = m.Speed > 0 ? dur / m.Speed * (plan.TwoPass ? 1.65 : 1) + 0.5 : -1;
                }
            }
            else
            {
                if (t.Kind == "video")
                {
                    double qm = new[] { 2.2, 1.5, 1.0, 0.65, 0.42 }[Math.Max(1, Math.Min(5, o.I("Quality", 3))) - 1];
                    double pr = t.Family != "prores" ? 1 : o.S("Prores") == "proxy" ? 0.2 : o.S("Prores") == "lt" ? 0.46 : o.S("Prores") == "422" ? 0.67 : o.S("Prores") == "4444" ? 1.5 : 1;
                    double vk = plan.VKbps > 0 ? plan.VKbps * 1000 : Bpp(t.Family, gpu) * (editing ? pr : qm) * plan.OutW * plan.OutH * plan.OutFps;
                    size = (vk + plan.AKbps * 1000) / 8 * dur;
                    double sm = editing ? 1 : new[] { 3.0, 1.8, 1.0, 0.55, 0.3 }[Math.Max(1, Math.Min(5, o.I("Speed", 3))) - 1], px = dur * plan.OutW * plan.OutH * plan.OutFps;
                    time = px / (PxRate(enc) * (gpu ? 1 : sm)) * (plan.TwoPass ? 1.5 : 1) + (plan.Tonemap ? px / (40e6 * Math.Max(1, Environment.ProcessorCount) / 16.0) : 0) + 1;
                }
                else if (t.Kind == "audio") { size = plan.AKbps * 1000 / 8 * dur; time = dur / (o.B("Normalize") ? 60 : 150) + 0.5; }
                else if (t.Kind == "gif") { size = 0.9 * plan.OutW * plan.OutH * plan.OutFps / 8 * dur; time = dur * plan.OutW * plan.OutH * plan.OutFps / PxRate("gif") + 1; }
                else if (t.Kind == "image") { size = ImageGuess(p, o, t, plan); time = 0.4; }
            }
            if (m != null && !m.Ok && m.Error != null) an.Add("warn", "A test encode failed: " + m.Error);
            if (m != null && m.CpuFallback) an.Add("warn", "The GPU encoder doesn't work with this file, so the CPU is used.");
            an.EstSize = size; an.EstTime = time;

            // ---- viability
            string src = p.Kind == "audio" || t.Kind == "audio" ? p.ACodec : p.VCodec;
            bool sameCodec = t.Kind == "video" && (src == t.Family || (src == "dnxhd" && t.Family == "dnxhr"));
            bool trimmed = timed && p.Duration > 0 && dur < p.Duration - 0.1;
            bool changesPicture = plan.OutW < p.W - 1 || plan.OutH < p.H - 1 || plan.OutFps < p.Fps - 0.05 || plan.Tonemap || plan.SteadyFps || plan.Deinterlaced || trimmed || (mode != "quality" && !plan.SourceIsLimit);
            string trim = ConvBuild.TrimProblem(p, o); if (trim != null) an.Add("warn", trim);
            if (!known) an.Add("info", "This file doesn't say how long it is, so size and time can't be estimated.");
            if (plan.EncoderNote != null) an.Add("warn", plan.EncoderNote);
            string missing = Encoders.Missing(plan.Args); if (missing != null) an.Add("bad", "This FFmpeg can't encode " + t.Ext.ToUpperInvariant() + " (" + missing + " is missing). Install the full version from Settings › Updates & tools.");
            if (plan.AudioNote != null) an.Add("info", plan.AudioNote);
            if (t.Kind == "remux")
            {
                string ext = System.IO.Path.GetExtension(p.Path).TrimStart('.').ToLowerInvariant();
                bool already = ext == t.Ext || (ext == "m4v" && t.Ext == "mp4");
                string why = RemuxProblem(p, t.Ext, plan.AudioEncoded);
                if (why != null) an.Add("bad", why);
                else if (already && !trimmed && !plan.AudioEncoded) an.Add("pointless", "It's already " + t.Ext.ToUpperInvariant() + ", so nothing would change.");
                else if (plan.AudioEncoded) an.Add("ok", "The picture is copied untouched. The sound is re-encoded to even out the loudness.");
                else an.Add("ok", "Quick and lossless: picture and sound are copied untouched.");
                if (trimmed) an.Add("info", "Without re-encoding, a cut can only start at a keyframe, so the start may shift by a second or two.");
            }
            else if (t.Kind == "video")
            {
                bool small = mode == "size" && p.Size > 0 && p.Size <= plan.FitBytes && !trimmed;
                if (sameCodec && !changesPicture && !small && MuchSmaller(an, p, size)) an.Add("info", string.Format(Again, Codecs.Nice(src)));
                else if (sameCodec && !changesPicture && !small) an.Add("pointless", "It's already " + Codecs.Nice(src) + ". Encoding it again only loses quality. Use Remux to change just the container" + (o.B("Normalize") && p.HasAudio ? " or the loudness" : "") + ", or pick a lower resolution to make it smaller.");
                else if (sameCodec && !small) an.Add("info", "Same format as the source, but the picture, size or length changes, so encoding it again makes sense.");
                int rank = Rank(src), trank = Rank(t.Family);
                if (mode == "quality" && !sameCodec && rank > 0 && trank > 0 && trank < rank) an.Add("info", Codecs.Nice(t.Family) + " needs about " + (trank == 1 && rank >= 3 ? "1.5–2×" : "1.3×") + " the data of " + Codecs.Nice(src) + " for the same quality, so expect a bigger file. In return it plays almost everywhere.");
                if (!sameCodec && trank > rank && rank > 0) an.Add("ok", Codecs.Nice(t.Family) + " compresses better than " + Codecs.Nice(src) + ": similar quality in a smaller file.");
                if (!gpu && time > 60 && Encoders.HasGpu(t.Family) && plan.EncoderNote == null && (m == null || !m.CpuFallback)) an.Add("info", "Your GPU can do this much faster: set the encoder to Automatic.");
                if (editing && !sameCodec) an.Add("info", "Editing formats play back smoothly on a timeline, but the files are 10–30× bigger. Use them for editing only.");
                if (plan.SteadyFps) an.Add("info", "The frame rate varies in the source. It becomes a steady " + U.F(plan.OutFps, "0.##") + " fps, so picture and sound stay in sync in editors.");
                if (plan.Deinterlaced) an.Add("info", "Interlaced source (TV, DVD or camcorder): the stripes in moving parts are removed.");
                else if (p.Interlaced) an.Add("warn", "Interlaced source (TV, DVD or camcorder): moving parts will show stripes. “Remove interlacing stripes” under Picture prevents that.");
                double target = U.ToNum(o.S("Res"), 0);
                if (target > 0 && Math.Min(p.W, p.H) < target) an.Add("info", "The source is " + Math.Min(p.W, p.H) + "p, so it isn't scaled up (that adds no detail).");
                if (plan.Tonemap) an.Add("info", "HDR source: colors are tone-mapped to standard (SDR), so they don't look washed out.");
                else if (p.Hdr && o.S("Tonemap") == "off") an.Add("warn", "HDR source without tone-mapping: most SDR screens and editors will show it grey and washed out.");
                else if (p.Hdr && !Encoders.HasFilter("zscale")) an.Add("warn", "HDR source, but this FFmpeg can't tone-map (no zscale filter). Colours may look washed out.");
                if (p.BitDepth > 8 && t.Family == "h264" && !plan.Tonemap) an.Add("info", "The " + p.BitDepth + "-bit source becomes 8-bit, which every player supports. Smooth gradients may show faint bands.");
                if (p.HasAlpha && p.VCodec != "gif" && !(t.Family == "prores" && o.S("Prores") == "4444")) an.Add("warn", "The source has transparency, and it's lost here." + (t.Family == "prores" ? " Pick ProRes 4444 to keep it." : " ProRes 4444 or GIF can keep it."));
                if (t.Family == "dnxhr" && (plan.OutW < 256 || plan.OutH < 120)) an.Add("bad", "DNxHR needs a picture of at least 256×120. Use ProRes instead.");
                if (p.HasAudio && o.S("Audio") != "none")
                {
                    if (plan.FirstTrackOnly) an.Add("info", "Only the first of " + p.AStreams + " audio tracks is kept, to save space.");
                    else if (p.AStreams > 1) an.Add("info", (p.AStreams == 2 ? "Both" : "All " + p.AStreams) + " audio tracks are kept.");
                    if (o.B("Normalize")) an.Add("info", "The loudness is evened out, so the sound is re-encoded.");
                }
                if (gpu) an.Add("info", "Encoded on the GPU (" + Encoders.VendorLabel(enc.Substring(enc.LastIndexOf('_') + 1)) + "): much faster, but files are about 15–25% bigger than from the CPU at the same quality.");
                if (mode == "size" && plan.FitBytes > 0)
                {
                    double r = plan.QualityRatio; string hs = (int)Math.Min(plan.OutW, plan.OutH) + "p", mb = U.F(o.D("TargetMB"), "0.###") + " MB";
                    if (small) an.Add(sameCodec ? "pointless" : "info", "It's already " + U.FormatBytes(p.Size) + ", under " + mb + (sameCodec ? ": there's nothing to compress." : "."));
                    if (plan.AutoScaled || plan.AutoFps) an.Add("info", "Scaled to " + hs + (plan.AutoFps ? " at " + U.F(plan.OutFps, "0") + " fps" : "") + " so the picture holds up at " + Kb(plan.VKbps) + ". Untick “Lower the resolution” to keep " + (int)Math.Min(p.W, p.H) + "p.");
                    if (plan.AudioReduced) an.Add("info", "Sound at " + Kb(plan.AKbps) + (plan.SizeAudioK <= 32 ? " mono" : "") + ", to leave room for the picture.");
                    string at = " (" + hs + ", " + Kb(plan.VKbps) + ")";
                    if (plan.SourceIsLimit) an.Add("ok", "The limit is higher than this file needs, so the quality of the source is kept.");
                    else if (r >= 1.5) an.Add("ok", "Quality at this size: very good" + at + ".");
                    else if (r >= 1) an.Add("ok", "Quality at this size: good" + at + ".");
                    else if (r >= 0.6) an.Add("info", "Quality at this size: fair" + at + ". Fine on a phone, softer in fast motion.");
                    else if (r >= 0.35) an.Add("warn", "Quality at this size: low" + at + ". Blocky in fast motion; trim the clip or allow a bigger file.");
                    else an.Add("bad", "Too small for this length: even at " + hs + " the picture would break up (" + Kb(plan.VKbps) + "). Trim the clip or allow a bigger file.");
                    if (!plan.SourceIsLimit) an.Add("info", "If the result is over " + mb + ", it's encoded again a little smaller until it fits.");
                }
                else if (plan.VKbps > 0)
                {
                    double r = plan.QualityRatio;
                    if (r < 0.2) an.Add("bad", Kb(plan.VKbps) + " is far too little for " + plan.OutW + "×" + plan.OutH + ": the picture will break up. Raise the bitrate or lower the resolution.");
                    else if (r < 0.5) an.Add("warn", Kb(plan.VKbps) + " is tight for " + plan.OutW + "×" + plan.OutH + ": fast motion will look blocky.");
                }
            }
            else if (t.Kind == "gif")
            {
                if (dur > 30 || size > 60e6) an.Add("bad", "GIFs get huge: " + Fmt.Clock(dur) + " at " + plan.OutW + " px wide would be about " + U.FormatBytes(Math.Max(0, size)) + ". Trim it to a few seconds, or use MP4 instead.");
                else if (dur > 12 || size > 15e6) an.Add("warn", "Long for a GIF: many sites only take 10–15 MB.");
                else if (known) an.Add("ok", "Short enough for a good GIF.");
                if (plan.Tonemap) an.Add("info", "HDR source: colors are tone-mapped to standard (SDR), so they don't look washed out.");
                if (p.HasAudio) an.Add("info", "GIFs have no sound.");
            }
            else if (t.Kind == "audio")
            {
                if (p.Kind == "video") an.Add("info", "Only the " + (p.AStreams > 1 ? "first audio track" : "sound") + " is kept, without the picture.");
                AudioTrack a0 = p.Audio.Count > 0 ? p.Audio[0] : new AudioTrack();
                bool srcLossy = Codecs.LossyAudio(a0), loud = o.B("Normalize");
                bool tgtLossless = t.Family == "flac" || t.Family == "wav", same = p.ACodec == t.Family || (t.Family == "wav" && p.ACodec.StartsWith("pcm_") && p.Kind == "audio" && System.IO.Path.GetExtension(p.Path).ToLowerInvariant() == ".wav");
                bool shallower = t.Family == "wav" && o.S("Wav") == "16" && a0.Bits > 16;
                if (srcLossy && tgtLossless) an.Add("warn", "The source is already lossy (" + Codecs.Nice(p.ACodec) + "). " + t.Family.ToUpperInvariant() + " makes a far bigger file that sounds no better.");
                else if (same && !loud && !trimmed && !shallower && !tgtLossless && p.Kind == "audio" && MuchSmaller(an, p, size)) an.Add("info", string.Format(Again, Codecs.Nice(p.ACodec)));
                else if (same && !loud && !trimmed && !shallower) an.Add("pointless", "It's already " + (t.Family == "wav" ? "WAV" : Codecs.Nice(p.ACodec)) + ". " + (tgtLossless ? "Nothing would change." : "Encoding it again only loses quality."));
                else if (srcLossy) an.Add("info", "The source is already compressed (" + Codecs.Nice(p.ACodec) + "), so encoding it again loses a little quality. Keep the bitrate high.");
                else if (!tgtLossless) an.Add("ok", "Lossless source: a much smaller file that sounds nearly the same.");
                else if (shallower) an.Add("info", "The source has 24-bit sound. 16-bit is CD quality; pick 24-bit to keep everything.");
                else an.Add("ok", loud ? "Lossless in, lossless out." : "Lossless in, lossless out: no quality is lost.");
                if (loud) an.Add("info", "Quiet and loud parts are evened out to a normal listening level.");
                if (t.Family == "mp3" && p.AChannels > 2) an.Add("info", "MP3 has no surround sound, so it becomes stereo.");
                if (p.CoverIndex >= 0 && (t.Family == "opus" || t.Family == "wav")) an.Add("info", "The cover picture isn't kept in " + (t.Family == "wav" ? "WAV" : "Opus") + ".");
            }
            else if (t.Kind == "image")
            {
                string srcName = p.VCodec == "mjpeg" ? "jpg" : p.VCodec, nice = Codecs.Nice(t.Family);
                bool avif = System.IO.Path.GetExtension(p.Path).ToLowerInvariant() == ".avif"; if (avif) srcName = "avif";
                bool srcLossy = Codecs.LossyImage(p.VCodec) && !(p.VCodec == "webp" && !p.PixFmt.StartsWith("yuv"));   // lossless WebP is stored as RGB
                bool tgtLossless = t.Family == "png" || t.Family == "bmp" || t.Family == "tiff" || (t.Family == "webp" && o.B("WebpLossless"));
                string from = p.VCodec == "hevc" ? "HEIC" : avif ? "AVIF" : Codecs.Nice(p.VCodec);
                if (srcName == t.Family && plan.OutW == p.W && !tgtLossless && MuchSmaller(an, p, size)) an.Add("info", string.Format(Again, nice));
                else if (srcName == t.Family && plan.OutW == p.W) an.Add("pointless", "It's already " + nice + ". " + (tgtLossless ? "Nothing would change, unless you resize it." : "Saving it again only loses quality, unless you resize it."));
                else if (srcLossy && tgtLossless) an.Add("warn", "The source is already lossy (" + from + "), so " + nice + " makes a bigger file that looks no better. Fine if an app needs it.");
                else if (!srcLossy && !tgtLossless) an.Add("ok", "Lossless source: a much smaller file with little visible change at quality " + o.I("ImgQuality", 90) + ".");
                else an.Add("ok", tgtLossless ? "Lossless: every detail is kept." : "Works well.");
                if (plan.Flatten) an.Add("info", "Transparent areas are filled with #" + ConvBuild.Background(o) + ", because JPEG has no transparency.");
                if (p.Animated) an.Add("info", "Only the first picture of the animation is kept.");
                if (t.Family == "avif") an.Add("info", "AVIF makes the smallest files, but it's slow to encode and some older apps can't open it.");
                if (t.Family == "webp" && Math.Max(plan.OutW, plan.OutH) > 16383) an.Add("bad", "WebP pictures can't be larger than 16383 pixels. Resize it or pick another format.");
                if (p.HasIcc && t.Family == "bmp") an.Add("warn", "This photo has its own color profile, and BMP can't hold one, so colors may look different. PNG keeps them.");
                if (p.HasExif && o.B("KeepMeta") && t.Family != "png" && t.Family != "jpg" && t.Family != "webp") an.Add("info", "Camera details (date, place, lens) aren't carried over to " + nice + ".");
            }
            if (plan.SubsLost) an.Add("info", editing ? "Subtitles aren't kept in editing formats." : "Some subtitles are left out: " + t.Ext.ToUpperInvariant() + " can't hold that kind.");

            // ---- resources
            if (an.OutPath.Length > 259) an.Add("bad", "The path of the result is too long for Windows. Pick an output folder with a shorter path.");
            if (size > 0)
            {
                string root = System.IO.Path.GetPathRoot(an.OutPath);
                long free = Free(root);
                if (free < 0) an.Add("bad", "The drive " + root + " isn't available.");
                else if (size * 1.1 > free) an.Add("bad", "Not enough free space on " + root + " (about " + U.FormatBytes(size) + " needed, " + U.FormatBytes(free) + " free).");
                bool sure = an.Measured && t.Kind != "remux";   // a rough guess isn't good enough to promise anything
                if (sure && p.Size > 0 && size > p.Size * 3 && size > 1048576 && t.Kind != "image" && t.Family != "wav" && !editing) an.Add("warn", "The result will be about " + U.F(size / p.Size, "0.#") + "× the size of the source.");
                else if (sure && p.Size > 0 && size < p.Size * 0.95 && !trimmed) an.Add("ok", "About " + U.F(Math.Min(99, 100 - size * 100.0 / p.Size), "0") + "% smaller than the source.");
            }
            if (time > 3600) an.Add("warn", "This will take a long time (" + U.FormatDur(time) + ")." + (gpu ? " A lower resolution would help." : " A faster speed setting" + (Encoders.HasGpu(t.Family) ? " or the GPU" : "") + " would help."));

            int worst = 0;
            foreach (Note n in an.Notes) worst = Math.Max(worst, n.Level == "bad" ? 3 : n.Level == "pointless" ? 2 : n.Level == "warn" ? 1 : 0);
            an.Verdict = worst == 3 ? "bad" : worst == 2 ? "pointless" : worst == 1 ? "caution" : "good";
            an.Headline = worst == 3 ? "Not recommended" : worst == 2 ? "Not worth it" : worst == 1 ? "Works, with caveats" : "Good to go";
            return an;
        }

        static int Rank(string c) { return c == "h264" ? 1 : c == "vp9" ? 2 : c == "hevc" ? 2 : c == "av1" ? 3 : c == "mpeg4" || c == "mpeg2video" || c == "wmv3" || c == "vp8" ? 0 : -1; }

        static readonly string[] Mp4V = { "h264", "hevc", "av1", "vp9", "mpeg4", "mpeg2video" }, Mp4A = { "aac", "mp3", "ac3", "eac3", "alac", "opus", "flac" },
                                 MovV = { "h264", "hevc", "prores", "mjpeg", "dnxhd", "mpeg4" }, MovA = { "aac", "mp3", "alac", "ac3" };

        static string RemuxProblem(ProbeInfo p, string ext, bool audioEncoded)
        {
            if (ext == "mkv") return null;
            string name = ext.ToUpperInvariant();
            if (p.HasVideo && !(ext == "mp4" ? Mp4V : MovV).Contains(p.VCodec)) return Codecs.Nice(p.VCodec) + " video doesn't belong in " + name + ". Remux to MKV, or convert to H.264.";
            foreach (AudioTrack t in p.Audio)
                if (!audioEncoded && !(ext == "mp4" ? Mp4A : MovA).Contains(t.Codec) && !(ext == "mov" && t.Codec.StartsWith("pcm_"))) return Codecs.Nice(t.Codec) + " sound doesn't belong in " + name + ". Remux to MKV, or convert to H.264.";
            return null;
        }

        static double ImageGuess(ProbeInfo p, Hash o, ConvTarget t, ConvPlan plan)
        {
            double px = Math.Max(1, plan.OutW * plan.OutH), q = o.I("ImgQuality", 90) / 100.0;
            double b = p.HasAlpha ? 4 : p.PixFmt.StartsWith("gray") ? 1 : 3; if (p.BitDepth > 8 && t.Family != "bmp") b *= 2;
            switch (t.Family)
            {
                case "jpg": return 600 + px * (0.4 + 2.6 * q * q) / 8;
                case "png": return 100 + px * b * 0.45;
                case "webp": return 100 + (o.B("WebpLossless") ? px * 3 * 0.32 : px * (0.25 + 1.6 * q * q) / 8);
                case "avif": return 300 + px * (0.15 + 1.1 * q * q) / 8;
                case "bmp": return px * (p.HasAlpha ? 4 : 3) + 54;
                default: return 200 + px * b * 0.6;
            }
        }

        // one test encode at a time: changing settings quickly must not pile them up
        static readonly object MeasureGate = new object();

        // Runs the real settings on a short slice (or the whole image) and measures speed and bitrate.
        public static Measurement Measure(ProbeInfo p, Hash o, ConvTarget t, Func<bool> cancelled)
        {
            Func<bool> stop = cancelled ?? (() => false);
            Measurement m = new Measurement { Sig = Signature(p, o) };
            if (t.Kind == "remux" || !Targets.Applies(t, p) || Tools.Ffmpeg == null) return m;
            while (!Monitor.TryEnter(MeasureGate, 50)) if (stop()) return m;
            try
            {
                if (stop()) return m;
                bool gpu = Slice(p, o, t, stop, m);
                if (m.Error != null && gpu && !stop())
                {
                    // the GPU can refuse one file (size, driver): the conversion falls back to the CPU, so measure that
                    Hash cpu = o.Copy(); cpu["Encoder"] = "cpu";
                    Measurement c = new Measurement { Sig = m.Sig, CpuFallback = true };
                    Slice(p, cpu, t, stop, c);
                    if (c.Ok) return c;
                }
                return m;
            }
            finally { Monitor.Exit(MeasureGate); }
        }

        // returns true when a GPU encoder was used
        static bool Slice(ProbeInfo p, Hash o, ConvTarget t, Func<bool> stop, Measurement m)
        {
            string dir = System.IO.Path.Combine(AppPaths.Temp, "measure");
            string tmp = System.IO.Path.Combine(dir, "sample-" + Guid.NewGuid().ToString("N").Substring(0, 8) + "." + t.Ext);
            bool gpu = false;
            try
            {
                Directory.CreateDirectory(dir);
                bool image = t.Kind == "image";
                double start = 0, len = 0;
                if (!image)
                {
                    double dur = ConvBuild.EffDuration(p, o);
                    start = ConvBuild.EffStart(p, o); len = Math.Min(dur, 20);
                    if (dur > 30) start += dur * 0.35;
                    if (len <= 0.02) return false;
                }
                ConvPlan plan = image ? ConvBuild.Build(p, o, t, tmp, tmp) : ConvBuild.Build(p, o, t, tmp, tmp, start, len, t.Kind == "video");
                gpu = Encoders.IsGpu(plan.Encoder);
                m.VideoOnly = t.Kind == "video";
                bool finished = false;
                List<double[]> samples = new List<double[]>(); // wall, out_time, size
                Stopwatch clock = Stopwatch.StartNew();
                double curT = 0, curS = 0;
                object lk = new object(); StringBuilder err = new StringBuilder();
                using (ChildProc cp = ChildProc.Start(Tools.Ffmpeg, plan.Args, null, Limits.From(Conf.S.H("Performance"), "Cv"), null, line =>
                {
                    int eq = line.IndexOf('='); if (eq <= 0) return;
                    string k = line.Substring(0, eq), v = line.Substring(eq + 1).Trim();
                    lock (lk)
                    {
                        if (k == "out_time_us" || k == "out_time_ms") { double us = U.ToNum(v, -1); if (us >= 0) curT = us / 1e6; }
                        else if (k == "total_size") curS = U.ToNum(v, curS);
                        else if (k == "progress") samples.Add(new[] { clock.Elapsed.TotalSeconds, curT, curS });
                    }
                }, l => { lock (err) if (err.Length < 20000) err.AppendLine(l); }))
                {
                    while (!cp.WaitForExit(50))
                    {
                        double el = clock.Elapsed.TotalSeconds, ot; lock (lk) ot = curT;
                        if (stop()) { cp.Kill(); break; }
                        if (el > (image ? 120 : 25)) { cp.Kill(); if (image || ot <= 0) m.Error = "it took too long"; break; }
                        if (!image && el > 4 && ot >= 1.0) { cp.Kill(); break; }
                    }
                    cp.WaitForExit(3000); cp.WaitForOutput(2000);
                    if (stop() || m.Error != null) return gpu;
                    m.Wall = clock.Elapsed.TotalSeconds;
                    long now = File.Exists(tmp) ? new FileInfo(tmp).Length : 0;
                    lock (lk) samples.Add(new[] { m.Wall, curT, Math.Max(curS, now) });
                    if (!cp.Killed && cp.ExitCode != 0) { string e; lock (err) e = err.ToString(); m.Error = Converter.Explain(e, p.Path, null) ?? "FFmpeg stopped with exit code " + cp.ExitCode + "."; return gpu; }
                    finished = !cp.Killed;
                    if (image) { if (now > 0) { m.ExactSize = now; m.Ok = true; } else m.Error = "no picture came out"; return gpu; }
                }
                List<double[]> good = samples.Where(s => s[1] > 0).ToList();
                if (good.Count == 0) { m.Error = "no picture or sound came out"; return gpu; }
                double[] last = good[good.Count - 1];
                double[] first = good.FirstOrDefault(s => s[1] >= Math.Min(1.0, last[1] * 0.3) && s[0] <= last[0] - 0.8) ?? good[0];
                if (last[1] - first[1] > 0.5 && last[0] - first[0] > 0.3) m.Speed = (last[1] - first[1]) / (last[0] - first[0]);
                else m.Speed = last[1] / Math.Max(0.05, last[0] - 0.35);
                long fileSize = File.Exists(tmp) ? new FileInfo(tmp).Length : 0;
                if (finished && fileSize > 0) m.Kbps = fileSize * 8.0 / Math.Max(0.04, Math.Min(len, Math.Max(last[1], len * 0.98))) / 1000;
                else
                {
                    double[] sfirst = good.FirstOrDefault(s => s[1] >= Math.Min(2.0, last[1] * 0.4) && s[2] > 0 && last[1] - s[1] >= 1.0);
                    if (sfirst != null && last[2] > sfirst[2]) m.Kbps = (last[2] - sfirst[2]) * 8 / (last[1] - sfirst[1]) / 1000;
                    else m.Kbps = last[2] * 8 / Math.Max(0.04, last[1]) / 1000;
                }
                m.Ok = m.Speed > 0;
                return gpu;
            }
            catch (Exception ex) { m.Error = ex.Message; return gpu; }
            finally { U.TryDelete(tmp); }
        }
    }

    // ---------------------------------------------------------------------------------------------
    //  Saved converter setups: a few built-in ones plus the user's own (Settings.ConvSetups)
    // ---------------------------------------------------------------------------------------------
    public class ConvSetup
    {
        public string Id, Name; public bool BuiltIn; public Hash Options;   // Options holds every key that belongs to a setup
        public override string ToString() { return Name; }
    }

    public static class ConvSetups
    {
        // about this file or this folder, not about how to convert
        static readonly string[] NotSaved = { "TrimStart", "TrimEnd", "OutMode", "OutFolder", "Suffix", "Conflict", "DeleteSource", "AutoMeasure" };

        // the setup part of a set of options; unknown keys are dropped, missing ones get their default
        static Hash Clean(Hash options)
        {
            Hash d = Conf.Defaults().H("Convert"), r = new Hash();
            foreach (var kv in d) if (!NotSaved.Contains(kv.Key, StringComparer.OrdinalIgnoreCase)) r[kv.Key] = options != null && options[kv.Key] != null && !(options[kv.Key] is Hash) && !(options[kv.Key] is List<object>) ? options[kv.Key] : kv.Value;
            return r;
        }

        static ConvSetup B(string id, string name, params object[] kv)
        {
            Hash o = new Hash(); for (int i = 0; i + 1 < kv.Length; i += 2) o[(string)kv[i]] = kv[i + 1];
            return new ConvSetup { Id = id, Name = name, BuiltIn = true, Options = Clean(o) };
        }

        static List<ConvSetup> BuiltIns()
        {
            return new List<ConvSetup> {
                B("discord10", "Discord · 10 MB", "Target", "v-h264", "RateMode", "size", "TargetMB", 10),
                B("editor", "Editor-ready H.264", "Target", "v-h264", "Quality", 2),
                B("small", "Small file · H.265 1080p", "Target", "v-hevc", "Res", "1080"),
                B("phonemp3", "Phone audio · MP3", "Target", "a-mp3", "Mp3", "v2"),
                B("webphoto", "Web photo · WebP 1920 px", "Target", "i-webp", "ImgResize", "1920", "ImgQuality", 82) };
        }

        static List<object> Stored { get { List<object> l = Conf.S["ConvSetups"] as List<object>; if (l == null) { l = new List<object>(); Conf.S["ConvSetups"] = l; } return l; } }

        // built-in ones first, then the user's own in the order they were made
        public static List<ConvSetup> All()
        {
            List<ConvSetup> l = BuiltIns();
            foreach (Hash h in Stored.OfType<Hash>())
                if (h.S("Id").Length > 0 && h.S("Name").Length > 0) l.Add(new ConvSetup { Id = h.S("Id"), Name = h.S("Name"), Options = Clean(h["Options"] as Hash) });
            return l;
        }

        public static ConvSetup Get(string id) { return All().FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase)); }
        public static bool Builtin(string id) { return BuiltIns().Any(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase)); }

        // saves the current options under a name; the same name again replaces the user's earlier setup. null = no name given
        public static ConvSetup Save(string name, Hash options)
        {
            name = U.Trunc(Regex.Replace(name ?? "", @"\s+", " ").Trim(), 60);
            if (name.Length == 0) return null;
            int i = Stored.FindIndex(x => x is Hash && string.Equals(((Hash)x).S("Name"), name, StringComparison.OrdinalIgnoreCase));
            string id = i >= 0 ? ((Hash)Stored[i]).S("Id") : ""; if (id.Length == 0) id = "c-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            Hash e = new Hash { { "Id", id }, { "Name", name }, { "Options", Clean(options) } };
            if (i >= 0) Stored[i] = e; else Stored.Add(e);
            Conf.Save();
            return Get(id);
        }

        public static void Delete(string id) { if (Stored.RemoveAll(x => x is Hash && ((Hash)x).S("Id") == id) > 0) Conf.Save(); }

        // puts a setup into a set of convert options; trimming, folder and naming stay as they are
        public static void Apply(ConvSetup s, Hash options) { foreach (var kv in s.Options) options[kv.Key] = kv.Value; }

        // the setup these options are the same as (only what matters for its target is compared), or null
        public static ConvSetup Match(Hash options)
        {
            string now = Key(Clean(options));
            return All().FirstOrDefault(s => Key(s.Options) == now);
        }
        static string Key(Hash o) { return string.Join("|", o.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase).Select(k => { double d = U.ToNum(k.Value, double.NaN); return k.Key.ToLowerInvariant() + "=" + (k.Value is bool ? ((bool)k.Value ? "1" : "0") : double.IsNaN(d) ? U.Str(k.Value) : U.F(d)); })); }
    }

    // ---------------------------------------------------------------------------------------------
    //  Converter file list and queue
    // ---------------------------------------------------------------------------------------------
    public class ConvItem : Bindable
    {
        public string Path { get; set; }
        public string Name { get { return System.IO.Path.GetFileName(Path); } }
        public ProbeInfo Probe; public string ProbeError;
        public Hash Options; public ConvTarget Target; public string Output; internal ChildProc Proc; internal volatile string StopReason; internal bool DeleteSource, Removed;
        internal string DoneNote;   // something the user should know about a finished file
        public Measurement Measured; public Analysis LastAnalysis;
        string _status = "probing", _statusText = "Reading…", _info = "", _kindIcon = "\uE8A5"; double _progress; bool _indet = true; bool _suspended;
        public string Status { get { return _status; } set { if (Set(ref _status, value, "Status")) { Raise("IsRunning"); Raise("CanRemove"); } } }
        public string StatusText { get { return _statusText; } set { Set(ref _statusText, value, "StatusText"); } }
        public string Info { get { return _info; } set { Set(ref _info, value, "Info"); } }
        public string KindIcon { get { return _kindIcon; } set { Set(ref _kindIcon, value, "KindIcon"); } }
        public double Progress { get { return _progress; } set { Set(ref _progress, value, "Progress"); } }
        public bool Indeterminate { get { return _indet; } set { Set(ref _indet, value, "Indeterminate"); } }
        public bool Suspended { get { return _suspended; } set { Set(ref _suspended, value, "Suspended"); } }
        public bool IsRunning { get { return _status == "running"; } }
        public bool CanRemove { get { return _status != "running"; } }
        internal readonly object Sync = new object(); internal bool Dirty; internal double NProgress; internal string NInfo;
    }

    public static class Converter
    {
        public static readonly ObservableCollection<ConvItem> Items = new ObservableCollection<ConvItem>();
        public static event Action Changed;
        public static event Action<ConvItem> Probed, Finished;
        static DispatcherTimer _ticker;
        static int _threads;   // conversions still working or cleaning up
        // how an original is removed after its conversion (tests replace this)
        internal static Action<string> Discard = f => Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(f, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        static extern bool GetVolumeNameForVolumeMountPoint(string mount, StringBuilder volume, uint length);

        // Windows deletes for good, without asking, where a file doesn't fit the Recycle Bin or there is none: true only when it can be brought back
        internal static bool CanRecycle(string path)
        {
            try
            {
                string root = System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(path));
                if (root.StartsWith("\\\\") || new DriveInfo(root).DriveType != DriveType.Fixed) return false;
                const string pol = @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";
                foreach (Microsoft.Win32.RegistryKey hive in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
                    using (var k = hive.OpenSubKey(pol)) if (k != null && Convert.ToInt32(k.GetValue("NoRecycleFiles") ?? 0) != 0) return false;
                StringBuilder vol = new StringBuilder(64);
                if (!GetVolumeNameForVolumeMountPoint(root, vol, 64)) return false;   // a folder mapped with subst
                string id = Regex.Match(vol.ToString(), @"\{[^}]+\}").Value;
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\" + id))
                {
                    if (k == null) return true;   // never opened: Windows' own size applies
                    if (Convert.ToInt32(k.GetValue("NukeOnDelete") ?? 0) != 0) return false;
                    long max = Convert.ToInt64(k.GetValue("MaxCapacity") ?? 0) & 0xFFFFFFFFL;   // MB
                    return max == 0 || new FileInfo(path).Length < max << 20;
                }
            }
            catch { return false; }
        }

        public static void Init()
        {
            _ticker = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
            _ticker.Tick += (s, e) => Tick();
            // leftovers of test encodes and two-pass logs from a run that was cut off
            ThreadPool.QueueUserWorkItem(_ => { Sweep(System.IO.Path.Combine(AppPaths.Temp, "measure"), "sample-*"); Sweep(AppPaths.Temp, "pass-*"); });
        }

        // ---- the list is kept: files that aren't converted yet are there again after a restart or a power cut
        static bool _keep; static DispatcherTimer _save;

        static void SaveSoon()
        {
            if (!_keep) return;
            if (_save == null) { _save = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) }; _save.Tick += (s, e) => Save(); }
            if (!_save.IsEnabled) _save.Start();
        }

        // files one by one; the options of those under way come first, each set once (a folder of 2,000 files shares one)
        internal static void Save()
        {
            if (_save != null) _save.Stop();
            if (!_keep) return;
            List<Hash> sets = new List<Hash>(); List<object> files = new List<object>();
            foreach (ConvItem it in Items)
            {
                if (it.Status == "done" || it.Status == "skipped" || it.Status == "cancelled" || it.Status == "failed" || it.Status == "error") continue;
                Hash h = new Hash { { "Path", it.Path } };
                if (it.Options != null && it.Target != null && it.Status != "ready")
                {
                    int n = sets.FindIndex(x => ReferenceEquals(x, it.Options)); if (n < 0) { n = sets.Count; sets.Add(it.Options); }
                    h["Set"] = n; h["Target"] = it.Target.Id; h["DeleteSource"] = it.DeleteSource;
                }
                files.Add(h);
            }
            try
            {
                if (files.Count == 0 && !JsonStore.Unread(AppPaths.ConvertQueueFile)) { U.TryDelete(AppPaths.ConvertQueueFile); JsonStore.Forget(AppPaths.ConvertQueueFile); }
                else JsonStore.Write(AppPaths.ConvertQueueFile, Json.Write(sets.Select((x, i) => (object)new Hash { { "Options", x }, { "Set", i } }).Concat(files).ToList()));
            }
            catch (Exception ex) { Log.Write("The convert list could not be saved: " + ex.Message, "warn"); }
        }

        public static void Load(bool resume)
        {
            _keep = true;
            try
            {
                Dictionary<int, Hash> sets = new Dictionary<int, Hash>();
                foreach (Hash h in JsonStore.Read(AppPaths.ConvertQueueFile).OfType<Hash>())
                {
                    Hash o = h["Options"] as Hash;
                    if (o != null) { Hash all = Conf.Defaults().H("Convert"); foreach (var kv in o) all[kv.Key] = kv.Value; sets[h.I("Set")] = all; continue; }
                    string path = h.S("Path");
                    // a network drive that isn't there yet would hold up the start: reading the file tells, in the background
                    bool far = true; try { string root = System.IO.Path.GetPathRoot(path); far = root.StartsWith("\\\\") || new DriveInfo(root).DriveType == DriveType.Network; } catch { }
                    if (path.Length == 0 || !far && !File.Exists(path)) continue;
                    if (!resume || h.S("Target").Length == 0 || !sets.TryGetValue(h.I("Set"), out o)) { Add(path, far); continue; }
                    ConvItem it = new ConvItem { Path = path, Options = o, Target = Targets.Get(h.S("Target")), DeleteSource = h.B("DeleteSource") };
                    Items.Add(it);
                    ProbeAsync(it, () => Requeue(it));
                }
            }
            catch (Exception ex) { Log.Write("The convert list could not be read: " + ex.Message, "warn"); }
        }

        static void Requeue(ConvItem it)
        {
            string no = ConvAnalyze.WhyNot(it.Probe, it.Target), bad; ConvAnalyze.OutputDir(it.Probe, it.Options, out bad);
            if (no != null || bad != null) { Skip(it, no ?? bad); return; }
            it.Output = ConvAnalyze.OutputPath(it.Probe, it.Options, it.Target, Reserved());
            if (File.Exists(it.Output) && it.Options.S("Conflict") == "skip") { Skip(it, "“" + System.IO.Path.GetFileName(it.Output) + "” already exists"); return; }
            it.Status = "queued"; it.StatusText = "Queued"; it.Info = "→ " + System.IO.Path.GetFileName(it.Output);
        }

        static void Sweep(string dir, string mask)
        {
            try { if (Directory.Exists(dir)) foreach (string f in Directory.GetFiles(dir, mask)) if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-1)) U.TryDelete(f); } catch { }
        }

        static void Tick()
        {
            bool any = false;
            foreach (ConvItem it in Items)
            {
                if (it.Status != "running") continue;
                any = true;
                lock (it.Sync) { if (!it.Dirty) continue; it.Dirty = false; it.Progress = it.NProgress; it.Indeterminate = it.NProgress < 0; if (it.NInfo != null) it.Info = it.NInfo; }
            }
            Raise();
            if (!any) _ticker.Stop();
        }

        static void Raise() { Action a = Changed; if (a != null) a(); }

        public static int Running { get { return Items.Count(i => i.Status == "running"); } }

        // a file of the list that hasn't been converted yet: another conversion must not write over it
        internal static bool IsPendingSource(string path) { return UiThread.IsUi && Items.Any(i => i.Status != "done" && string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase)); }

        public static ConvItem Add(string path, bool unseen = false)
        {
            if (string.IsNullOrEmpty(path) || !unseen && !File.Exists(path)) return null;
            ConvItem dup = Items.FirstOrDefault(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase) && i.Status != "done");
            if (dup != null) return dup;
            ConvItem it = new ConvItem { Path = path };
            Items.Add(it);
            ProbeAsync(it, () => { if (it.Status == "probing") { it.Status = "ready"; it.StatusText = "Ready"; } });
            SaveSoon(); Raise();
            return it;
        }

        // reading a file is mostly waiting for FFprobe to start: many at once, but not one process per file added
        internal static int ProbeLimit = Math.Max(4, Math.Min(12, Environment.ProcessorCount * 3 / 4));
        static readonly Queue<Action> _toProbe = new Queue<Action>(); static int _probing;

        static void ProbeAsync(ConvItem it, Action ready)
        {
            lock (_toProbe)
            {
                _toProbe.Enqueue(() =>
                {
                    if (it.Removed) return;
                    string err; ProbeInfo p = null;
                    try { p = Probe.Run(it.Path, out err); } catch (Exception ex) { err = ex.Message; }
                    UiThread.Post(() =>
                    {
                        if (it.Removed) return;
                        it.Probe = p; it.ProbeError = err; it.Indeterminate = false;
                        if (p == null) { it.Status = "error"; it.StatusText = "Can't read"; it.Info = err; it.KindIcon = "\uE783"; }
                        else { it.KindIcon = p.Kind == "image" ? "\uEB9F" : p.Kind == "audio" ? "\uE8D6" : "\uE714"; it.Info = p.Summary; ready(); }
                        Action<ConvItem> h = Probed; if (h != null) h(it);
                        if (it.Status == "queued") Pump();
                        Raise();
                    });
                });
                if (_probing >= ProbeLimit) return;
                _probing++;
            }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                while (true)
                {
                    Action a;
                    lock (_toProbe) { if (_toProbe.Count == 0) { _probing--; return; } a = _toProbe.Dequeue(); }
                    try { a(); } catch (Exception ex) { Log.Write("Reading a file failed: " + ex.Message, "warn"); }
                }
            });
        }

        public static void Remove(ConvItem it) { it.Removed = true; if (it.Status == "running") Cancel(it); Items.Remove(it); SaveSoon(); Raise(); }

        public static void ClearDone() { foreach (ConvItem i in Items.Where(x => x.Status == "done" || x.Status == "skipped" || x.Status == "cancelled" || x.Status == "error" || x.Status == "failed").ToList()) { i.Removed = true; Items.Remove(i); } SaveSoon(); Raise(); }

        static HashSet<string> Reserved() { return new HashSet<string>(Items.Where(i => (i.Status == "queued" || i.Status == "running") && i.Output != null).Select(i => i.Output.ToLowerInvariant())); }

        static void Skip(ConvItem it, string why) { it.Status = "skipped"; it.StatusText = "Skipped"; it.Info = why; it.Indeterminate = false; }

        // queue a set of items with a snapshot of the options
        public static int Queue(IEnumerable<ConvItem> items, Hash options)
        {
            int n = 0;
            HashSet<string> reserved = Reserved();
            Hash o = options.Copy();   // nobody changes it from here on, so all files can share it
            ConvTarget t = Targets.Get(options.S("Target"));
            foreach (ConvItem it in items.ToList())
            {
                if (it.Status == "running" || it.Status == "queued" || it.Probe == null) continue;
                string no = ConvAnalyze.WhyNot(it.Probe, t), bad;
                if (no != null) { Skip(it, no); continue; }
                ConvAnalyze.OutputDir(it.Probe, options, out bad);
                if (bad != null) { it.Status = "failed"; it.StatusText = "Failed"; it.Info = bad; continue; }
                it.Options = o; it.Target = t;
                it.Output = ConvAnalyze.OutputPath(it.Probe, it.Options, t, reserved);
                if (File.Exists(it.Output) && options.S("Conflict") == "skip") { Skip(it, "“" + System.IO.Path.GetFileName(it.Output) + "” already exists"); continue; }
                it.DeleteSource = options.B("DeleteSource");
                it.Status = "queued"; it.StatusText = "Queued"; it.Progress = 0; it.Info = "→ " + System.IO.Path.GetFileName(it.Output);
                n++;
            }
            SaveSoon();
            Pump();
            return n;
        }

        public static void EnqueueAfterDownload(string file, string targetId, bool deleteSource)
        {
            ConvItem it = new ConvItem { Path = file };
            Hash o = Conf.S.H("Convert").Copy();
            o["Target"] = targetId; o["OutMode"] = "same"; o["Suffix"] = ""; o["Conflict"] = "rename"; o["TrimStart"] = ""; o["TrimEnd"] = ""; o["RateMode"] = "quality";
            it.Options = o; it.Target = Targets.Get(targetId); it.DeleteSource = deleteSource;
            Items.Add(it);
            ProbeAsync(it, () =>
            {
                string no = ConvAnalyze.WhyNot(it.Probe, it.Target);
                if (no == null && it.Target.Kind == "remux" && string.Equals(System.IO.Path.GetExtension(file), "." + it.Target.Ext, StringComparison.OrdinalIgnoreCase) && !(o.B("Normalize") && it.Probe.HasAudio)) no = "It's already " + it.Target.Ext.ToUpperInvariant();
                if (no != null) { Skip(it, no); return; }
                it.Output = ConvAnalyze.OutputPath(it.Probe, o, it.Target, Reserved());
                it.Status = "queued"; it.StatusText = "Queued (after download)"; it.Info = "→ " + System.IO.Path.GetFileName(it.Output);
            });
            SaveSoon(); Raise();
        }

        // A video keeps every core busy, a photo only one for a moment: several at once finish a folder of photos many times sooner.
        // With a CPU limit, which counts for each FFmpeg, only as many as the user set.
        internal static int AtOnce(bool photos)
        {
            Hash perf = Conf.S.H("Performance");
            int max = Math.Max(1, Math.Min(8, perf.I("CvParallel", 1)));
            Limits l = Limits.From(perf, "Cv");
            return !photos || l.CpuCap > 0 ? max : Math.Max(max, Math.Min(8, (l.Cores > 0 ? l.Cores : Environment.ProcessorCount) / 2));
        }

        // how many places a photo takes (big ones need a lot of memory); 0 = not a photo
        static int Weight(ConvItem it) { return it.Target == null || it.Target.Kind != "image" || it.Probe == null ? 0 : (int)Math.Max(1, Math.Min(8, Math.Ceiling(it.Probe.W * (double)it.Probe.H / 25e6))); }

        public static void Pump()
        {
            int max = AtOnce(false), slots = AtOnce(true), running = 0, photos = 0;
            foreach (ConvItem it in Items) if (it.Status == "running") { running++; photos += Weight(it); }
            bool mixed = Items.Any(i => i.Status == "running" && Weight(i) == 0);
            foreach (ConvItem it in Items.ToList())
            {
                if (it.Status != "queued" || it.Probe == null) continue;
                int w = Weight(it);
                // strictly in order: a video behind photos waits for them, or it would never get its turn
                if (w > 0 && !mixed ? photos > 0 && photos + w > slots : running >= max) break;
                Start(it); running++; photos += w; mixed |= w == 0;
            }
            Raise();
        }

        public static void Cancel(ConvItem it)
        {
            if (it.Status == "running") { it.StopReason = "cancel"; Kill(it); return; }
            if (it.Status == "queued") { it.Status = "cancelled"; it.StatusText = "Cancelled"; it.Info = ""; SaveSoon(); Raise(); }
        }

        static void Kill(ConvItem it) { ChildProc p = it.Proc; if (p == null) return; try { p.Kill(); } catch (Exception ex) { Log.Write("Convert: " + ex.Message, "warn"); } }

        public static void TogglePause(ConvItem it)
        {
            ChildProc p = it.Proc;
            if (it.Status != "running" || p == null || it.StopReason != null) return;
            if (it.Suspended) { p.Resume(); it.Suspended = false; it.StatusText = "Converting"; }
            else { p.Suspend(); it.Suspended = true; it.StatusText = "Paused"; }
            Raise();
        }

        public static void PauseAll(bool pause) { foreach (ConvItem it in Items.Where(i => i.Status == "running").ToList()) if (it.Suspended != pause) TogglePause(it); }

        // stops everything and waits a moment, so that no unfinished files stay behind
        public static void StopAllForExit()
        {
            Save(); _keep = false;   // as the list is now: what gets stopped here is offered again the next time
            foreach (ConvItem it in Items.Where(i => i.Status == "queued").ToList()) it.Status = "cancelled";
            foreach (ConvItem it in Items.Where(i => i.Status == "running").ToList()) { it.StopReason = "cancel"; Kill(it); }
            for (int i = 0; i < 60 && Thread.VolatileRead(ref _threads) > 0; i++) Thread.Sleep(50);
        }

        static void Start(ConvItem it)
        {
            it.Status = "running"; it.StatusText = "Converting"; it.Indeterminate = true; it.Suspended = false; it.StopReason = null; it.DoneNote = null; it.Progress = 0;
            lock (it.Sync) { it.Dirty = false; it.NInfo = null; }
            if (_ticker != null && !_ticker.IsEnabled) _ticker.Start();
            Interlocked.Increment(ref _threads);
            Thread th = new Thread(() =>
            {
                string fail = null;
                try { fail = Run(it); }
                catch (Exception ex) { fail = ex.Message; Log.Write("Convert: " + ex, "warn"); }
                finally { Interlocked.Decrement(ref _threads); }
                bool stopped = it.StopReason != null;
                UiThread.Post(() => Done(it, stopped ? "cancelled" : fail != null ? "failed" : "done", fail));
            }) { IsBackground = true, Name = "convert" };
            th.Start();
        }

        // converts one file on its own thread; returns what went wrong, or null
        static string Run(ConvItem it)
        {
            if (Tools.Ffmpeg == null) return "FFmpeg was not found. Install it from Settings › Updates & tools.";
            if (!File.Exists(it.Path)) return "The source file was moved or deleted.";
            string dir = System.IO.Path.GetDirectoryName(it.Output);
            try { Directory.CreateDirectory(dir); } catch (Exception ex) { return "Can't create the output folder: " + ex.Message; }
            Sweep(dir, "sourdoh-????????.part.*");
            if (it.Target.Kind == "video" && it.Options.S("Encoder") != "cpu") Encoders.EnsureDetected(30000);
            if (it.StopReason != null) return null;

            // a short name of its own: long titles keep room, and two conversions never share a file
            string id = Guid.NewGuid().ToString("N").Substring(0, 8), temp = System.IO.Path.Combine(dir, "sourdoh-" + id + ".part." + it.Target.Ext);
            string log = System.IO.Path.Combine(AppPaths.Logs, "convert-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + id + ".log");
            Hash o = it.Options; bool cpu = false;
            try
            {
                for (int attempt = 1; ; )
                {
                    ConvPlan plan = ConvBuild.Build(it.Probe, o, it.Target, it.Output, temp);
                    double reached; string err;
                    string fail = Encode(it, plan, log, attempt, out reached, out err);
                    if (it.StopReason != null) return null;
                    if (fail != null)
                    {
                        // the GPU may refuse a file or run out of memory: the CPU always works
                        if (cpu || !Encoders.IsGpu(plan.Encoder) || err.Contains("No space left") || !File.Exists(it.Path)) return fail;
                        cpu = true; o = o.Copy(); o["Encoder"] = "cpu"; it.DoneNote = "used the CPU, the GPU encoder failed";
                        Log.Write("Convert: " + plan.Encoder + " failed (" + fail + "); trying again on the CPU", "warn");
                        continue;
                    }
                    long got = File.Exists(temp) ? new FileInfo(temp).Length : 0;
                    if (got == 0) return "FFmpeg didn't produce a file.";
                    if (plan.FitBytes > 0 && got > plan.FitBytes)
                    {
                        string mb = U.F(o.D("TargetMB"), "0.###") + " MB";
                        if (attempt >= 5) return "Can't get it under " + mb + " (smallest: " + U.FormatBytes(got) + "). Trim it or allow a bigger file.";
                        Hash o2 = o.Copy();
                        o2["SizeFudge"] = Math.Max(0.02, o.D("SizeFudge", 1) * plan.FitBytes / got * 0.97);
                        if (attempt >= 3 && o.B("SizeAutoScale")) { o2["Res"] = attempt == 3 ? "240" : "144"; if (it.Probe.Fps > 15) o2["Fps"] = "15"; }
                        Log.Write("Convert: " + U.FormatBytes(got) + " is over the " + U.FormatBytes(plan.FitBytes) + " target; encoding once more at " + U.F(o2.D("SizeFudge"), "0.###") + "x");
                        o = o2; attempt++; continue;
                    }
                    double dur = plan.EffDuration;
                    bool cut = it.Target.Kind != "image" && it.Probe.Duration > 0 && reached > 0 && reached < dur * 0.9 - 1;
                    if (cut) it.DoneNote = "only " + Fmt.Clock(reached) + " of " + Fmt.Clock(dur) + " could be read";
                    return Finish(it, o, temp, cut);
                }
            }
            finally { U.TryDelete(temp); }
        }

        // runs FFmpeg once or twice (two-pass); returns the error or null
        static string Encode(ConvItem it, ConvPlan plan, string log, int attempt, out double reached, out string errText)
        {
            StringBuilder err = new StringBuilder(); double dur = plan.EffDuration, at = 0; string fail = null;
            AppendLog(log, plan.Command + "\r\n\r\n");
            List<List<string>> passes = new List<List<string>>();
            if (plan.Pass1 != null) passes.Add(plan.Pass1);
            passes.Add(plan.Args);
            Limits lim = Limits.From(Conf.S.H("Performance"), "Cv");
            try
            {
                for (int pi = 0; pi < passes.Count && fail == null && it.StopReason == null; pi++)
                {
                    int passNo = pi, passCount = passes.Count;
                    double speed = 0; at = 0;
                    using (ChildProc cp = ChildProc.Start(Tools.Ffmpeg, passes[pi], null, lim, null, line =>
                    {
                        int eq = line.IndexOf('='); if (eq <= 0) return;
                        string k = line.Substring(0, eq), v = line.Substring(eq + 1).Trim();
                        if (k == "speed") { speed = U.ToNum(v.TrimEnd('x'), 0); return; }
                        if (k != "out_time_us") return;
                        double t = U.ToNum(v, -1) / 1e6; if (t < 0) return;
                        at = Math.Max(at, t);
                        bool known = dur > 0 && it.Target.Kind != "image";
                        double frac = known ? Math.Min(1, t / dur) : 0.5;
                        double eta = speed > 0 && known ? ((1 - frac) * dur + (passCount - passNo - 1) * dur) / speed : double.NaN;
                        List<string> s = new List<string>();
                        if (attempt > 1) s.Add("Try " + attempt + " to fit the size"); if (passCount > 1) s.Add("Pass " + (passNo + 1) + " of " + passCount);
                        if (speed > 0) s.Add(U.F(speed, "0.##") + "× real time"); if (!known && it.Target.Kind != "image") s.Add(Fmt.Clock(t) + " done");
                        if (Fmt.Eta(eta).Length > 0) s.Add(Fmt.Eta(eta) + " left");
                        lock (it.Sync) { it.NProgress = known ? Math.Min(99.5, (passNo + frac) / passCount * 100) : -1; it.NInfo = string.Join("  ·  ", s); it.Dirty = true; }
                    }, line => { lock (err) if (err.Length < 200000) err.AppendLine(line); }))
                    {
                        it.Proc = cp;
                        if (it.StopReason != null) cp.Kill();
                        cp.WaitForExit(-1); cp.WaitForOutput(5000);
                        it.Proc = null;
                        if (plan.Pass1 != null && pi == 0 && cp.ExitCode == 0) SharePassLogs(plan);
                        if (it.StopReason == null && cp.ExitCode != 0)
                        {
                            string e; lock (err) e = err.ToString();
                            fail = Explain(e, it.Path, System.IO.Path.GetDirectoryName(it.Output)) ?? "FFmpeg stopped with exit code " + cp.ExitCode + ".";
                        }
                    }
                }
            }
            catch (Exception ex) { fail = ex.Message; }
            CleanPassLogs(plan);
            lock (err) errText = err.ToString();
            AppendLog(log, errText);
            reached = at;
            return fail;
        }

        static void AppendLog(string log, string text) { try { File.AppendAllText(log, text); } catch { } }

        // gives the finished file its name and removes the original when asked to
        static string Finish(ConvItem it, Hash o, string temp, bool cut)
        {
            if (it.Target.Kind == "image") PhotoDetails.Carry(it.Probe, o, it.Target, temp);
            string want = it.Output;
            try
            {
                if (!File.Exists(want)) File.Move(temp, want);
                else if (it.Options.S("Conflict") == "overwrite") { try { File.Replace(temp, want, null, true); } catch { File.Delete(want); File.Move(temp, want); } }
                else { it.Output = Unique(want); File.Move(temp, it.Output); }
            }
            catch (Exception ex)
            {
                // the old file is open somewhere: keep the result under another name
                try { it.Output = Unique(want); File.Move(temp, it.Output); it.DoneNote = "“" + System.IO.Path.GetFileName(want) + "” was in use"; }
                catch { return "Converted, but the file couldn't be saved: " + ex.Message; }
            }
            if (it.DeleteSource && !string.Equals(it.Output, it.Path, StringComparison.OrdinalIgnoreCase))
            {
                string e;
                if (cut || Probe.Run(it.Output, out e) == null) Log.Write("Convert: the original is kept, the result looks incomplete: " + it.Path, "warn");
                else if (!CanRecycle(it.Path)) { it.DoneNote = "the original was kept, it can't go to the Recycle Bin"; Log.Write("Convert: the original is kept, the Recycle Bin can't take it: " + it.Path, "warn"); }
                else
                {
                    try { using (new FileStream(it.Path, FileMode.Open, FileAccess.Read, FileShare.None)) { } Discard(it.Path); }
                    catch (Exception ex) { it.DoneNote = "the original is in use and was kept"; Log.Write("Convert: the original couldn't be deleted: " + ex.Message, "warn"); }
                }
            }
            return null;
        }

        static string Unique(string path)
        {
            string stem = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path), System.IO.Path.GetFileNameWithoutExtension(path)), ext = System.IO.Path.GetExtension(path), r = path;
            for (int i = 2; File.Exists(r); i++) r = stem + " (" + i + ")" + ext;
            return r;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        static extern bool CreateHardLink(string link, string file, IntPtr security);

        // The first pass has only the picture and writes "…-0.log". Which number the second pass asks for depends on the FFmpeg: some count the sound too.
        // So the log is there under every number; links take no space.
        internal static void SharePassLogs(ConvPlan plan)
        {
            int i = plan.Args.IndexOf("-passlogfile"); if (i < 0) return;
            string name = plan.Args[i + 1];
            foreach (string f in Directory.GetFiles(System.IO.Path.GetDirectoryName(name), System.IO.Path.GetFileName(name) + "-0.log*"))
                for (int n = 1; n < 10; n++)
                {
                    string to = name + "-" + n + f.Substring(name.Length + 2);
                    if (File.Exists(to) || CreateHardLink(to, f, IntPtr.Zero)) continue;
                    try { File.Copy(f, to); } catch (Exception ex) { Log.Write("Pass log: " + ex.Message, "warn"); }     // a drive without links
                }
        }

        internal static void CleanPassLogs(ConvPlan plan)
        {
            if (plan.Pass1 == null) return;
            try { int i = plan.Args.IndexOf("-passlogfile"); if (i >= 0) foreach (string f in Directory.GetFiles(AppPaths.Temp, System.IO.Path.GetFileName(plan.Args[i + 1]) + "*")) U.TryDelete(f); } catch { }
        }

        // FFmpeg's "[out#0/mp4 @ 000001ca38]" and similar prefixes mean nothing to people
        internal static string CleanLine(string l) { return Regex.Replace(l.Trim(), @"^(\[[^\]]*@ ?[0-9a-fA-Fx]+\]\s*)+(\[[a-z:_0-9]+\]\s*)?", ""); }

        // the reason behind FFmpeg's error output in plain words, or null when it said nothing
        internal static string Explain(string err, string source, string outDir)
        {
            if (string.IsNullOrEmpty(err) || err.Trim().Length == 0) return null;
            if (err.Contains("No space left on device")) return "The disk is full" + (outDir != null ? " (" + System.IO.Path.GetPathRoot(outDir) + ")." : ".");
            if (source != null && !File.Exists(source)) return "The source file was moved or deleted.";
            // the AV1 encoder tells its version and settings there, whatever happens
            List<string> lines = err.Split('\n').Select(CleanLine).Where(l => l.Length > 0 && !Regex.IsMatch(l, @"^Svt\[(info|warn)\]")).ToList();
            if (lines.Count == 0) return null;
            if (lines.Any(l => l.Contains("Permission denied"))) return outDir != null ? "SOURDOH isn't allowed to write to " + outDir + ". Pick another output folder." : "Access was denied.";
            if (lines.Any(l => l.Contains("moov atom not found")) || (lines.Any(l => l.StartsWith("Error opening input")) && lines.Any(l => l.Contains("Invalid data found")))) return "The source file is damaged or incomplete.";
            // the first line says what happened, later ones only that everything stopped
            string[] empty = { "Nothing was written", "Conversion failed", "Terminating thread", "Task finished", "Error sending frames", "Error while filtering", "Error opening output file", "Could not open encoder before EOF", "Last message repeated" };
            return U.Trunc(lines.FirstOrDefault(l => !empty.Any(e => l.StartsWith(e))) ?? lines.Last(), 300);
        }

        static void Done(ConvItem it, string status, string error)
        {
            it.Proc = null; it.Suspended = false; it.StopReason = null; it.Indeterminate = false;
            lock (it.Sync) it.Dirty = false;
            it.Status = status;
            if (status == "done")
            {
                it.Progress = 100; it.StatusText = "Done";
                long sz = 0; try { sz = new FileInfo(it.Output).Length; } catch { }
                it.Info = "→ " + System.IO.Path.GetFileName(it.Output) + "  ·  " + U.FormatBytes(sz) + Compare(sz, it.Probe == null ? 0 : it.Probe.Size) + (it.DoneNote == null ? "" : "  ·  " + it.DoneNote);
            }
            else if (status == "cancelled") { it.StatusText = "Cancelled"; it.Progress = 0; it.Info = ""; }
            else { it.StatusText = "Failed"; it.Progress = 0; it.Info = error; }
            SaveSoon(); Raise();
            Action<ConvItem> f = Finished; if (f != null) f(it);
            Pump();
        }

        static string Compare(double now, double before)
        {
            if (now <= 0 || before <= 0) return "";
            double r = now / before;
            return r < 0.98 ? " (" + U.F(Math.Max(1, 100 - r * 100), "0") + "% smaller)" : r <= 1.02 ? " (same size)" : r < 2 ? " (" + U.F(r * 100 - 100, "0") + "% bigger)" : " (" + U.F(r, "0.#") + "× the original)";
        }
    }

    // What FFmpeg drops when it writes a photo: the camera details (date, place, lens) in JPEG and WebP, and the colour profile in WebP.
    // Without its profile, a wide-gamut photo (every recent iPhone takes them) is shown with dull colours.
    static class PhotoDetails
    {
        public static void Carry(ProbeInfo p, Hash o, ConvTarget t, string file)
        {
            bool keep = o.B("KeepMeta"), jpg = t.Family == "jpg", png = t.Family == "png", webp = t.Family == "webp";
            bool exif = keep && p.HasExif && (jpg || webp), icc = p.HasIcc && !(p.Hdr && o.S("Tonemap") != "off") && (webp || (!keep && (jpg || png)));   // leaving out the details takes the profile with them
            if (!exif && !icc) return;
            string side = file + ".side.png";
            try
            {
                // as a PNG of one pixel, FFmpeg hands over both from any kind of photo in the same form
                string src = p.Group >= 0 ? "[0:g:" + p.Group + "]" : "[0:" + p.VIndex + "]";
                RunResult r = ChildProc.Run(Tools.Ffmpeg, new[] { "-v", "error", "-nostdin", "-y", "-i", p.Path, "-filter_complex", src + "scale=1:1,format=rgb24[o]", "-map", "[o]", "-frames:v", "1", "-update", "1", side }, 60000);
                if (r.ExitCode != 0 || !File.Exists(side)) { Log.Write("Photo details of " + p.Path + " couldn't be read: " + U.Trunc(r.StdErr.Trim(), 200), "warn"); return; }
                byte[] e = exif ? Upright(PngChunk(side, "eXIf")) : null, c = icc ? Profile(PngChunk(side, "iCCP")) : null;
                if (e == null && c == null) return;
                byte[] d = File.ReadAllBytes(file), n = webp ? WebP(d, c, e) : png ? Png(d, c) : Jpeg(d, c, e);
                if (n != null) File.WriteAllBytes(file, n);
            }
            catch (Exception ex) { Log.Write("Photo details weren't carried over: " + ex.Message, "warn"); }
            finally { U.TryDelete(side); }
        }

        static long Get(byte[] b, int at, int size, bool le) { long v = 0; for (int i = 0; i < size; i++) v = v << 8 | b[le ? at + size - 1 - i : at + i]; return v; }
        static void Put(Stream s, long v, int size, bool le) { for (int i = 0; i < size; i++) s.WriteByte((byte)(v >> 8 * (le ? i : size - 1 - i))); }

        internal static byte[] PngChunk(string file, string type)
        {
            byte[] d = File.ReadAllBytes(file);
            for (int i = 8; i + 12 <= d.Length; )
            {
                int n = (int)Get(d, i, 4, false); if (n < 0 || n > d.Length - i - 12) return null;
                if (Encoding.ASCII.GetString(d, i + 4, 4) == type) return d.Skip(i + 8).Take(n).ToArray();
                i += n + 12;
            }
            return null;
        }

        // iCCP is a name, a zero, the method and the packed profile
        static byte[] Profile(byte[] b)
        {
            int z = b == null ? -1 : Array.IndexOf(b, (byte)0); if (z < 0 || z + 8 > b.Length) return null;
            using (MemoryStream to = new MemoryStream())
            {
                using (var un = new System.IO.Compression.DeflateStream(new MemoryStream(b, z + 4, b.Length - z - 4), System.IO.Compression.CompressionMode.Decompress)) un.CopyTo(to);
                return to.Length < 128 ? null : to.ToArray();
            }
        }

        // the Exif block, with the picture marked upright (FFmpeg already turned it) and without the old thumbnail; null when it makes no sense
        internal static byte[] Upright(byte[] b)
        {
            if (b == null || b.Length < 14 || (b[0] != 'I' && b[0] != 'M')) return null;
            bool le = b[0] == 'I'; long ifd = Get(b, 4, 4, le); if (ifd < 8 || ifd + 2 > b.Length) return null;
            int at = (int)ifd, count = (int)Get(b, at, 2, le), next = at + 2 + count * 12; if (next + 4 > b.Length) return null;
            for (int i = 0; i < count; i++) { int t = at + 2 + i * 12; if (Get(b, t, 2, le) == 0x112) { b[t + 8] = (byte)(le ? 1 : 0); b[t + 9] = (byte)(le ? 0 : 1); } }
            for (int i = 0; i < 4; i++) b[next + i] = 0;
            return b;
        }

        internal static byte[] Jpeg(byte[] d, byte[] icc, byte[] exif)
        {
            if (d.Length < 4 || d[0] != 0xFF || d[1] != 0xD8) return null;
            using (MemoryStream s = new MemoryStream())
            {
                s.Write(d, 0, 2);
                if (exif != null && exif.Length + 8 <= 65535) Segment(s, 0xE1, "Exif\0\0", exif, 0, exif.Length);
                // a segment holds 64 KB: bigger profiles are cut into numbered parts
                const int part = 65519; int parts = icc == null ? 0 : (icc.Length + part - 1) / part;
                for (int i = 0; i < parts && parts < 256; i++) Segment(s, 0xE2, "ICC_PROFILE\0" + (char)(i + 1) + (char)parts, icc, i * part, Math.Min(part, icc.Length - i * part));
                s.Write(d, 2, d.Length - 2);
                return s.ToArray();
            }
        }

        static void Segment(Stream s, byte marker, string head, byte[] b, int from, int n)
        {
            s.WriteByte(0xFF); s.WriteByte(marker); Put(s, head.Length + n + 2, 2, false);
            foreach (char c in head) s.WriteByte((byte)c);
            s.Write(b, from, n);
        }

        // the profile goes right behind the header
        internal static byte[] Png(byte[] d, byte[] icc)
        {
            if (icc == null || d.Length < 33 || d[0] != 0x89) return null;
            using (MemoryStream body = new MemoryStream())
            {
                foreach (char c in "iCCPicc\0\0") body.WriteByte((byte)c);
                body.WriteByte(0x78); body.WriteByte(0x9C);
                using (var z = new System.IO.Compression.DeflateStream(body, System.IO.Compression.CompressionMode.Compress, true)) z.Write(icc, 0, icc.Length);
                uint x = 1, y = 0; foreach (byte b in icc) { x = (x + b) % 65521; y = (y + x) % 65521; }
                Put(body, y << 16 | x, 4, false);
                byte[] chunk = body.ToArray(); uint crc = 0xFFFFFFFF;
                foreach (byte b in chunk) { crc ^= b; for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320 : crc >> 1; }
                using (MemoryStream s = new MemoryStream())
                {
                    s.Write(d, 0, 33); Put(s, chunk.Length - 4, 4, false); s.Write(chunk, 0, chunk.Length); Put(s, crc ^ 0xFFFFFFFF, 4, false); s.Write(d, 33, d.Length - 33);
                    return s.ToArray();
                }
            }
        }

        // WebP is a list of parts; extra ones need the long form, which starts with the size and says what is inside
        internal static byte[] WebP(byte[] d, byte[] icc, byte[] exif)
        {
            if (d.Length < 20 || Encoding.ASCII.GetString(d, 0, 4) != "RIFF" || Encoding.ASCII.GetString(d, 8, 4) != "WEBP") return null;
            long w = 0, h = 0; int flags = 0;
            List<int[]> parts = new List<int[]>();
            for (int i = 12; i + 8 <= d.Length; )
            {
                string id = Encoding.ASCII.GetString(d, i, 4); int n = (int)Get(d, i + 4, 4, true), at = i + 8; if (n < 0 || n > d.Length - at) return null;
                if (id == "VP8X") { flags = d[at] & 0x12; w = Get(d, at + 4, 3, true) + 1; h = Get(d, at + 7, 3, true) + 1; }
                else
                {
                    if (id == "VP8 " && w == 0) { w = Get(d, at + 6, 2, true) & 0x3FFF; h = Get(d, at + 8, 2, true) & 0x3FFF; }
                    if (id == "VP8L") { long b = Get(d, at + 1, 4, true); if (w == 0) { w = (b & 0x3FFF) + 1; h = (b >> 14 & 0x3FFF) + 1; } if ((b >> 28 & 1) != 0) flags |= 0x10; }
                    if (id != "ICCP" && id != "EXIF") parts.Add(new[] { i, Math.Min(8 + n + (n & 1), d.Length - i) });
                }
                i = at + n + (n & 1);
            }
            if (w < 1 || h < 1) return null;
            using (MemoryStream s = new MemoryStream())
            {
                s.Write(d, 0, 12);
                byte[] head = new byte[10]; head[0] = (byte)(flags | (icc != null ? 0x20 : 0) | (exif != null ? 8 : 0));
                for (int i = 0; i < 3; i++) { head[4 + i] = (byte)(w - 1 >> 8 * i); head[7 + i] = (byte)(h - 1 >> 8 * i); }
                Part(s, "VP8X", head);
                if (icc != null) Part(s, "ICCP", icc);
                foreach (int[] x in parts) { s.Write(d, x[0], x[1]); if ((s.Length & 1) != 0) s.WriteByte(0); }
                if (exif != null) Part(s, "EXIF", exif);
                byte[] r = s.ToArray();
                for (int i = 0; i < 4; i++) r[4 + i] = (byte)(r.Length - 8 >> 8 * i);
                return r;
            }
        }

        static void Part(Stream s, string id, byte[] b) { foreach (char c in id) s.WriteByte((byte)c); Put(s, b.Length, 4, true); s.Write(b, 0, b.Length); if ((b.Length & 1) != 0) s.WriteByte(0); }
    }
}
