using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace SOURDOH
{
    public static partial class Tests
    {
        class C2 { public string Name, File; public Hash O; public ConvItem It; public Func<ProbeInfo, string> Verify; public string Fails; public ProbeInfo Out; }

        static ConvItem C2Item(string file)
        {
            string e; ProbeInfo p = Probe.Run(file, out e);
            ConvItem it = new ConvItem { Path = file, Probe = p, ProbeError = e, Status = "ready" };
            Converter.Items.Add(it);
            return it;
        }

        static bool C2Ended(ConvItem i) { return i.Status != "queued" && i.Status != "running"; }

        // "" when everything asked for is true, else what isn't
        static string C2All(ProbeInfo p, params object[] kv)
        {
            List<string> bad = new List<string>();
            for (int i = 0; i + 1 < kv.Length; i += 2) if (!(bool)kv[i + 1]) bad.Add((string)kv[i]);
            return bad.Count == 0 ? "" : string.Join(", ", bad) + " wrong: " + p.Summary;
        }

        static string C2Pixel(string file)
        {
            string raw = file + ".rgb";
            ChildProc.Run(Tools.Ffmpeg, new[] { "-v", "error", "-y", "-i", file, "-vf", "scale=in_color_matrix=bt709,crop=1:1:40:40", "-frames:v", "1", "-pix_fmt", "rgb24", "-f", "rawvideo", raw }, 20000);
            byte[] b = File.Exists(raw) ? File.ReadAllBytes(raw) : new byte[0]; U.TryDelete(raw);
            return b.Length < 3 ? "?" : b[0] + "," + b[1] + "," + b[2];
        }

        static bool C2Near(string px, int r, int g, int b, int tol) { string[] x = px.Split(','); return x.Length == 3 && Math.Abs(int.Parse(x[0]) - r) <= tol && Math.Abs(int.Parse(x[1]) - g) <= tol && Math.Abs(int.Parse(x[2]) - b) <= tol; }

        static double C2Lufs(string file)
        {
            MatchCollection m = Regex.Matches(ChildProc.Run(Tools.Ffmpeg, new[] { "-hide_banner", "-nostats", "-i", file, "-af", "ebur128", "-f", "null", "-" }, 30000).StdErr, @"I:\s+(-?[\d.]+) LUFS");
            return m.Count == 0 ? -99 : U.ToNum(m[m.Count - 1].Groups[1].Value, -99);
        }

        // converter additions   (SOURDOH_TEST_ONLY=converter2)
        static void TestConverter2(string work)
        {
            Section("converter2");
            TestSetups();
            if (Tools.Ffmpeg == null || Tools.Ffprobe == null) { Check("ffmpeg + ffprobe present", false); return; }
            Stopwatch total = Stopwatch.StartNew();
            Encoders.DetectAsync(); PumpUntil(() => Encoders.Detected, 60000);
            Converter.Init(); Converter.Items.Clear();
            Action<string> discard = Converter.Discard; List<string> discarded = new List<string>(); Converter.Discard = f => { lock (discarded) discarded.Add(f); File.Delete(f); };
            object par = Conf.S.H("Performance")["CvParallel"]; Conf.S.H("Performance")["CvParallel"] = 4;
            string src = Path.Combine(work, "src2"), dst = Path.Combine(work, "out2"); Directory.CreateDirectory(src); Directory.CreateDirectory(dst);
            try { C2Run(src, dst, discarded); }
            finally { Converter.Discard = discard; Conf.S.H("Performance")["CvParallel"] = par; Converter.Items.Clear(); }
            Note("converter2: " + U.F(total.Elapsed.TotalSeconds, "0") + " s");
        }

        static void C2Run(string src, string dst, List<string> discarded)
        {
            Func<string, string> S = n => Path.Combine(src, n);
            const string sine = "sine=f=440:d=2";
            List<string[]> make = new List<string[]> {
                new[] { "base.mp4", "-f", "lavfi", "-i", "testsrc2=s=640x360:r=30:d=2", "-f", "lavfi", "-i", sine, "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p", "-c:a", "aac" },
                new[] { "odd.mkv", "-f", "lavfi", "-i", "testsrc=s=641x361:r=30:d=1", "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv444p" },
                new[] { "ntsc60.mp4", "-f", "lavfi", "-i", "testsrc2=s=640x360:r=60000/1001:d=1", "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p" },
                new[] { "vfr.mp4", "-f", "lavfi", "-i", "testsrc2=s=640x360:r=30:d=2", "-vf", "select='not(mod(n,3))+lt(n,20)'", "-fps_mode", "vfr", "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p" },
                new[] { "barehdr.mkv", "-f", "lavfi", "-i", "testsrc2=s=640x360:r=30:d=1", "-vf", "setparams=color_trc=smpte2084,format=yuv420p10le", "-c:v", "libx265", "-preset", "ultrafast", "-x265-params", "log-level=error" },
                new[] { "rgb.mkv", "-f", "lavfi", "-i", "color=c=0xE03010:s=1280x720:r=10:d=0.5,format=rgb24", "-c:v", "libx264rgb", "-preset", "ultrafast" },
                new[] { "cam.avi", "-f", "lavfi", "-i", "testsrc2=s=320x240:r=10:d=1", "-c:v", "mjpeg", "-q:v", "3" },
                new[] { "dts.mkv", "-f", "lavfi", "-i", "testsrc2=s=320x240:r=10:d=2", "-f", "lavfi", "-i", sine, "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p", "-c:a", "dca", "-strict", "-2", "-ac", "6", "-ar", "48000" },
                new[] { "mix.mkv", "-f", "lavfi", "-i", "testsrc2=s=320x240:r=10:d=2", "-f", "lavfi", "-i", sine, "-map", "0", "-map", "1", "-map", "1", "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p", "-c:a:0", "aac", "-c:a:1", "libopus" },
                new[] { "quiet.wav", "-f", "lavfi", "-i", "sine=f=440:d=6:r=44100,volume=-20dB", "-ac", "2" },
                new[] { "cover.jpg", "-f", "lavfi", "-i", "testsrc2=s=300x300", "-frames:v", "1", "-update", "1" },
                new[] { "alpha.png", "-f", "lavfi", "-i", "color=c=0x000000@0.0:s=641x481,format=rgba", "-frames:v", "1", "-update", "1" },
                new[] { "deep.png", "-f", "lavfi", "-i", "testsrc2=s=300x200,format=rgb48be", "-frames:v", "1", "-update", "1" },
                new[] { "p3.jpg", "-f", "lavfi", "-i", "color=c=0xE62828:s=300x300", "-vf", "format=gbrp,setparams=color_primaries=smpte432:color_trc=iec61966-2-1,iccgen,format=yuvj444p", "-frames:v", "1", "-update", "1" },
                new[] { "tv.mpg", "-f", "lavfi", "-i", "testsrc2=s=720x576:r=50:d=2", "-vf", "interlace=scan=tff:lowpass=0,setfield=tff", "-c:v", "mpeg2video", "-flags", "+ildct+ilme", "-b:v", "6M" },
                new[] { "film.mpg", "-f", "lavfi", "-i", "testsrc2=s=720x576:r=50:d=2", "-vf", "interlace=scan=tff:lowpass=0,bwdif=mode=send_frame:deint=all,setfield=tff", "-c:v", "mpeg2video", "-flags", "+ildct+ilme", "-b:v", "6M" },
                new[] { "apple.mov", "-f", "lavfi", "-i", "testsrc2=s=320x240:r=10:d=1", "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p", "-movflags", "use_metadata_tags", "-metadata", "com.apple.quicktime.location.ISO6709=+41.9+012.4/" },
                new[] { "anim.gif", "-f", "lavfi", "-i", "testsrc2=s=160x120:r=10:d=1" },
                new[] { "short.mp4", "-f", "lavfi", "-i", "testsrc2=s=640x360:r=30:d=0.1", "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p" },
                new[] { "long.mp4", "-f", "lavfi", "-i", "testsrc2=s=1280x720:r=30:d=60", "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p" } };
            Parallel.ForEach(make, new ParallelOptions { MaxDegreeOfParallelism = 4 }, m => ChildProc.Run(Tools.Ffmpeg, new[] { "-v", "error", "-y" }.Concat(m.Skip(1)).Concat(new[] { S(m[0]) }).ToList(), 60000));
            Func<string[], bool> ff = a => ChildProc.Run(Tools.Ffmpeg, new[] { "-v", "error", "-y" }.Concat(a).ToList(), 60000).ExitCode == 0;
            File.WriteAllText(S("s.srt"), "1\n00:00:00,100 --> 00:00:01,500\nHello\n");
            ff(new[] { "-display_rotation", "90", "-i", S("base.mp4"), "-c", "copy", S("turned.mp4") });
            ff(new[] { "-i", S("base.mp4"), "-i", S("s.srt"), "-map", "0", "-map", "1", "-c", "copy", "-c:s", "mov_text", "-timecode", "01:00:00:00", S("camera.mov") });
            ff(new[] { "-i", S("quiet.wav"), "-i", S("cover.jpg"), "-map", "0", "-map", "1", "-c:a", "flac", "-c:v", "copy", "-disposition:v", "attached_pic", "-metadata", "title=Söng", S("cover.flac") });
            RunResult piped = ChildProc.Run(Tools.Ffmpeg, new[] { "-v", "error", "-y", "-i", S("base.mp4"), "-c:v", "libvpx", "-deadline", "realtime", "-c:a", "libopus", "-live", "1", "-f", "webm", S("rec.webm") }, 30000);
            C2Exif(S("cover.jpg"), S("photo.jpg")); C2Exif(S("p3.jpg"), S("phone.jpg"));
            File.Copy(S("base.mp4"), S("50% off 'q' 日本 %03d.mp4"), true);
            File.Copy(S("cover.jpg"), S("it's [1] %d é.jpg"), true);
            File.WriteAllBytes(S("broken.mp4"), File.ReadAllBytes(S("base.mp4")).Take(3000).ToArray());
            Check("sample files made", make.All(m => File.Exists(S(m[0])) && new FileInfo(S(m[0])).Length > 0) && piped.ExitCode == 0, piped.StdErr.Trim());

            Func<object[], Hash> O = kv =>
            {
                Hash o = Conf.Defaults().H("Convert").Copy(); o["Encoder"] = "cpu"; o["Speed"] = 1; o["OutMode"] = "custom"; o["OutFolder"] = dst;
                for (int i = 0; i + 1 < kv.Length; i += 2) o[(string)kv[i]] = kv[i + 1];
                return o;
            };
            List<C2> cs = new List<C2>();
            Action<string, string, object[], Func<ProbeInfo, string>, string> add = (name, file, kv, v, fails) => { Hash o = O(kv); if (o.S("Suffix").Length == 0) o["Suffix"] = " t" + cs.Count; cs.Add(new C2 { Name = name, File = S(file), O = o, Verify = v, Fails = fails }); };

            add("odd size is cut to an even one, not blurred", "odd.mkv", new object[] { "Target", "v-h264" }, p => C2All(p, "size", p.W == 640 && p.H == 360, "shape", p.Sar == 1), null);
            add("turned phone video, scaled", "turned.mp4", new object[] { "Target", "v-h264", "Res", "240" }, p => C2All(p, "size", p.W == 240 && p.H == 426, "square pixels", p.Sar == 1, "rotation", p.Rotation == 0), null);
            add("59.94 fps halves to 29.97", "ntsc60.mp4", new object[] { "Target", "v-h264", "Fps", "30" }, p => C2All(p, "fps", Math.Abs(p.Fps - 29.97) < 0.01), null);
            add("varying frame rate becomes steady for editing", "vfr.mp4", new object[] { "Target", "v-dnxhr" }, p => C2All(p, "fps", Math.Abs(p.Fps - 30) < 0.01 && p.SteadyFps == null), null);
            add("HDR that only names its curve", "barehdr.mkv", new object[] { "Target", "v-h264" }, p => C2All(p, "tags", p.Transfer == "bt709" && p.Matrix == "bt709", "depth", p.BitDepth == 8), null);
            add("HDR to GIF", "barehdr.mkv", new object[] { "Target", "g-gif" }, p => C2All(p, "gif", p.VCodec == "gif"), null);
            add("RGB video keeps its colours", "rgb.mkv", new object[] { "Target", "v-h264" }, p => { string px = C2Pixel(p.Path); return C2Near(px, 0xE0, 0x30, 0x10, 6) && p.Matrix == "bt709" ? "" : px + " " + p.Matrix; }, null);
            add("MJPEG camera video is a video", "cam.avi", new object[] { "Target", "v-h264" }, p => C2All(p, "length", Math.Abs(p.Duration - 1) < 0.15), null);
            add("5.1 sound to WebM", "dts.mkv", new object[] { "Target", "v-vp9" }, p => C2All(p, "sound", p.ACodec == "opus" && p.AChannels == 6), null);
            add("5.1 sound to Opus, evened out", "dts.mkv", new object[] { "Target", "a-opus", "Normalize", true }, p => C2All(p, "sound", p.ACodec == "opus" && p.AChannels == 6), null);
            add("only the track that has to be is converted", "mix.mkv", new object[] { "Target", "v-h264" }, p => C2All(p, "tracks", p.AStreams == 2 && p.Audio.All(a => a.Codec == "aac")), null);
            add("size target keeps one audio track and fits", "mix.mkv", new object[] { "Target", "v-h264", "RateMode", "size", "TargetMB", 0.1 }, p => C2All(p, "tracks", p.AStreams == 1, "size", p.Size <= 104858), null);
            add("camera file with timecode and subtitles to MKV", "camera.mov", new object[] { "Target", "r-mkv" }, p => C2All(p, "subtitles", p.Subs.Count == 1, "streams", p.HasVideo && p.HasAudio), null);
            add("subtitles are kept in MP4", "camera.mov", new object[] { "Target", "v-h264" }, p => C2All(p, "subtitles", p.Subs.Count == 1 && p.Subs[0].Codec == "mov_text"), null);
            add("remux with even loudness copies the picture", "base.mp4", new object[] { "Target", "r-mkv", "Normalize", true }, p => C2All(p, "picture", p.VCodec == "h264" && p.Profile.Contains("Baseline"), "sound", p.ACodec == "aac" && p.ARate == 44100), null);
            add("loudness: MP3", "quiet.wav", new object[] { "Target", "a-mp3", "Normalize", true }, p => { double l = C2Lufs(p.Path); return p.ARate == 44100 && Math.Abs(l + 14) < 1.5 ? "" : l + " LUFS, " + p.ARate; }, null);
            add("loudness: WAV keeps its rate", "quiet.wav", new object[] { "Target", "a-wav", "Normalize", true }, p => { double l = C2Lufs(p.Path); return p.ARate == 44100 && p.ACodec == "pcm_s16le" && Math.Abs(l + 14) < 1.5 ? "" : l + " LUFS, " + p.ARate; }, null);
            add("loudness: video", "base.mp4", new object[] { "Target", "v-h264", "Normalize", true }, p => C2All(p, "sound", p.ARate == 44100 && p.ACodec == "aac"), null);
            add("cover, title and trim to M4A", "cover.flac", new object[] { "Target", "a-aac", "TrimStart", "1", "TrimEnd", "3" }, p => C2All(p, "cover", p.CoverIndex >= 0, "length", Math.Abs(p.Duration - 2) < 0.1), null);
            add("a recording without a length", "rec.webm", new object[] { "Target", "v-h264" }, p => C2All(p, "length", Math.Abs(p.Duration - 2) < 0.2), null);
            add("very short clip", "short.mp4", new object[] { "Target", "v-hevc" }, p => C2All(p, "length", p.Duration > 0.05 && p.Duration < 0.2), null);
            add("odd names", "50% off 'q' 日本 %03d.mp4", new object[] { "Target", "v-h264", "RateMode", "size", "TargetMB", 0.2 }, p => C2All(p, "size", p.Size <= 209716 && p.Size > 100000), null);
            add("odd picture names", "it's [1] %d é.jpg", new object[] { "Target", "i-png" }, p => C2All(p, "size", p.W == 300), null);
            add("a turned photo keeps its shape", "photo.jpg", new object[] { "Target", "i-jpg", "ImgResize", "50%" }, p => C2All(p, "size", p.W == 75 && p.H == 150, "rotation", p.Rotation == 0, "camera details", p.HasExif), null);
            add("camera details are removed when asked", "photo.jpg", new object[] { "Target", "i-png", "KeepMeta", false }, p => C2All(p, "camera details", !p.HasExif, "size", p.W == 150 && p.H == 300), null);
            foreach (string f in new[] { "jpg", "webp", "png" })
            {
                add("a phone photo keeps its colour profile and details: " + f, "phone.jpg", new object[] { "Target", "i-" + f }, p => C2All(p, "profile", p.HasIcc, "details", p.HasExif, "size", p.W == 150 && p.H == 300, "readable", C2Pixel(p.Path) != "?"), null);
                add("without its details, a photo still keeps its colour profile: " + f, "phone.jpg", new object[] { "Target", "i-" + f, "KeepMeta", false }, p => C2All(p, "profile", p.HasIcc, "details", !p.HasExif, "size", p.W == 150 && p.H == 300), null);
            }
            add("lossless WebP with a profile", "phone.jpg", new object[] { "Target", "i-webp", "WebpLossless", true, "ImgResize", "50%" }, p => C2All(p, "profile", p.HasIcc, "details", p.HasExif, "size", p.W == 75 && p.H == 150), null);
            add("WebP keeps transparency", "alpha.png", new object[] { "Target", "i-webp" }, p => C2All(p, "alpha", p.HasAlpha, "size", p.W == 641 && p.H == 481), null);
            add("AVIF says which colours it has", "phone.jpg", new object[] { "Target", "i-avif" }, p => C2All(p, "tags", p.Primaries == "smpte432" && p.Transfer == "iec61966-2-1", "size", p.W == 150 && p.H == 300), null);
            add("TV recording loses its stripes", "tv.mpg", new object[] { "Target", "v-h264" }, p => { double s = C2Striped(p.Path); return s < 0.1 && Math.Abs(p.Fps - 25) < 0.01 ? "" : U.F(s * 100) + "% striped, " + U.F(p.Fps) + " fps"; }, null);
            add("TV recording to ProRes, smaller", "tv.mpg", new object[] { "Target", "v-prores", "Res", "480" }, p => { double s = C2Striped(p.Path); return s < 0.1 ? "" : U.F(s * 100) + "% striped"; }, null);
            add("stripes stay when asked", "tv.mpg", new object[] { "Target", "v-h264", "Deinterlace", false }, p => { double s = C2Striped(p.Path); return s > 0.9 ? "" : U.F(s * 100) + "% striped"; }, null);
            foreach (string f in new[] { "v-h264", "r-mp4" }) add("an iPhone video keeps its place: " + f, "apple.mov", new object[] { "Target", f }, p => C2Place(p.Path), null);
            add("the place goes when asked", "apple.mov", new object[] { "Target", "v-h264", "KeepMeta", false }, p => C2Place(p.Path) != "" ? "" : "still there", null);
            add("AVIF keeps transparency", "alpha.png", new object[] { "Target", "i-avif" }, p => C2All(p, "alpha", p.HasAlpha, "size", p.W == 641 && p.H == 481), null);
            add("transparency is filled with the colour", "alpha.png", new object[] { "Target", "i-bmp", "Background", "#30A050" }, p => C2All(p, "alpha", p.HasAlpha), null);
            add("fill colour in JPEG", "alpha.png", new object[] { "Target", "i-jpg", "Background", "#FFFFFF" }, p => { string px = C2Pixel(p.Path); return C2Near(px, 255, 255, 255, 2) ? "" : px; }, null);
            add("16-bit PNG stays 16-bit", "deep.png", new object[] { "Target", "i-tiff" }, p => C2All(p, "depth", p.BitDepth == 16), null);
            add("GIF never gets more pictures than the source", "anim.gif", new object[] { "Target", "g-gif", "GifWidth", "80" }, p => C2All(p, "frames", p.Frames == 10, "size", p.W == 80 && p.H == 60), null);
            add("an editing format ignores a size target", "short.mp4", new object[] { "Target", "v-prores", "RateMode", "size", "TargetMB", 0.01 }, p => C2All(p, "codec", p.VCodec == "prores"), null);
            add("an impossible size fails honestly", "base.mp4", new object[] { "Target", "v-h264", "RateMode", "size", "TargetMB", 0.002 }, null, "Can't get it under");
            add("a tiny size still fits", "base.mp4", new object[] { "Target", "v-vp9", "RateMode", "size", "TargetMB", 0.03 }, p => C2All(p, "size", p.Size <= 31457), null);
            add("a big size doesn't blow the file up", "base.mp4", new object[] { "Target", "v-h264", "RateMode", "size", "TargetMB", 50 }, p => C2All(p, "size", p.Size < 900000), null);
            add("a source that is gone", "long.mp4", new object[] { "Target", "v-h264" }, null, "moved or deleted");
            add("a folder that can't be made", "short.mp4", new object[] { "Target", "v-h264", "OutFolder", S("s.srt") + "\\x" }, null, "Can't create the output folder");

            foreach (C2 c in cs) c.It = C2Item(c.File);
            cs.First(c => c.Fails == "moved or deleted").It.Path = S("gone.mp4");
            foreach (C2 c in cs) { if (c.It.Probe != null) Converter.Queue(new[] { c.It }, c.O); }
            PumpUntil(() => cs.All(c => c.It.Probe == null || C2Ended(c.It)), 110000);
            Parallel.ForEach(cs.Where(c => c.It.Status == "done"), new ParallelOptions { MaxDegreeOfParallelism = 4 }, c => { string e; c.Out = Probe.Run(c.It.Output, out e); });
            foreach (C2 c in cs)
            {
                string got = c.It.Probe == null ? "unreadable: " + c.It.ProbeError : c.It.Status + " · " + c.It.Info, why = "";
                bool ok = c.Fails != null ? c.It.Status == "failed" && c.It.Info.Contains(c.Fails) : c.Out != null && (why = c.Verify(c.Out)).Length == 0;
                Check(c.Name, ok, ok ? got : why + " · " + got);
            }
            Check("no unfinished files are left", Directory.GetFiles(dst, "sourdoh-*").Length == 0 && Directory.GetFiles(AppPaths.Temp, "pass-*").Length == 0);

            // cancel, pause and resume, and a file that fails between two good ones
            {
                Converter.Items.Clear();
                string[] err = new string[1]; ProbeInfo bp = Probe.Run(S("broken.mp4"), out err[0]);
                Check("a damaged file is refused in plain words", bp == null && err[0].Contains("Not a media file") && !err[0].Contains("@ 0"), err[0]);
                ConvItem a = C2Item(S("long.mp4")), b = C2Item(S("base.mp4")), c = C2Item(S("short.mp4")), d = C2Item(S("long.mp4"));
                File.Copy(S("long.mp4"), S("other.mp4"), true); b.Path = S("missing.mp4");
                Hash slow = O(new object[] { "Target", "v-hevc", "Speed", 5, "Suffix", " c" });
                Conf.S.H("Performance")["CvParallel"] = 2;
                Converter.Queue(new[] { a, d }, slow); Converter.Queue(new[] { b, c }, O(new object[] { "Target", "v-h264", "Suffix", " q" }));
                PumpUntil(() => a.Info.Contains("real time") && d.Info.Contains("real time"), 20000);
                bool two = a.Status == "running" && d.Status == "running" && a.Output != d.Output && c.Status == "queued";
                Converter.TogglePause(a); PumpUntil(() => false, 700); double p1 = a.Progress; PumpUntil(() => false, 900); double p2 = a.Progress;
                bool paused = a.Suspended && a.StatusText == "Paused" && p1 == p2;
                Converter.TogglePause(a); PumpUntil(() => a.Progress > p2, 15000);
                Check("two at once, pause and resume", two && paused && !a.Suspended && a.Progress > p2, a.Status + " " + U.F(p1) + " " + U.F(p2) + " " + U.F(a.Progress));
                Converter.TogglePause(a); Converter.Cancel(a); Converter.Cancel(d);
                PumpUntil(() => new[] { a, b, c, d }.All(C2Ended), 20000);
                Check("cancel also works while paused and leaves nothing behind", a.Status == "cancelled" && d.Status == "cancelled" && !File.Exists(a.Output) && Directory.GetFiles(dst, "sourdoh-*").Length == 0);
                Check("one failing file doesn't stop the queue", b.Status == "failed" && c.Status == "done", b.Info + " / " + c.Info);
                // closing the app in the middle
                Converter.Items.Clear(); a = C2Item(S("long.mp4")); Converter.Queue(new[] { a }, slow); PumpUntil(() => a.Info.Contains("real time"), 20000);
                Stopwatch sw = Stopwatch.StartNew(); Converter.StopAllForExit();
                Check("closing the app removes the unfinished file", Directory.GetFiles(dst, "sourdoh-*").Length == 0 && sw.ElapsedMilliseconds < 3000, sw.ElapsedMilliseconds + " ms");
                PumpUntil(() => C2Ended(a), 5000);
            }

            // names: output = input, two sources with one result, a waiting source is never overwritten, long titles
            {
                Converter.Items.Clear();
                string w = Path.Combine(src, "same"); Directory.CreateDirectory(w);
                foreach (string n in new[] { "x.mp4", "x.mkv", "x.mov" }) File.Copy(S("short.mp4"), Path.Combine(w, n), true);
                List<ConvItem> l = new[] { "x.mkv", "x.mov", "x.mp4" }.Select(n => C2Item(Path.Combine(w, n))).ToList();
                Converter.Queue(l, O(new object[] { "Target", "v-h264", "OutMode", "same", "Conflict", "overwrite" }));
                PumpUntil(() => l.All(C2Ended), 20000);
                Check("sources and results never overwrite each other", l.All(i => i.Status == "done") && l.Select(i => i.Output).Distinct().Count() == 3 && !l.Any(i => l.Any(k => k.Path == i.Output)) && File.ReadAllBytes(l[2].Path).SequenceEqual(File.ReadAllBytes(S("short.mp4"))), string.Join(" | ", l.Select(i => Path.GetFileName(i.Output))));
                ProbeInfo lp = new ProbeInfo { Path = "C:\\v\\" + new string('t', 240) + ".mkv", Kind = "video", HasVideo = true };
                string o1 = ConvAnalyze.OutputPath(lp, O(new object[] { "Suffix", " end" }), Targets.Get("v-h264"), null);
                Check("long titles are shortened", (dst + "\\").Length > 200 || (o1.Length < 256 && o1.EndsWith(" end.mp4")), o1.Length + "");
                bool safe = true; string bad;
                foreach (string f in new[] { "C:\\a|b", "D:\\x\"y", "abc", "C:rel", "?:", "\\\\srv", "C:\\a*" }) { Hash bo = O(new object[] { "OutFolder", f }); try { ConvAnalyze.OutputDir(l[0].Probe, bo, out bad); Analysis ba = ConvAnalyze.Analyze(l[0].Probe, bo, Targets.Get("v-h264"), null, null); safe &= f == "D:\\x\"y" || (bad != null && ba.Verdict == "bad"); } catch (Exception ex) { safe = false; Note(f + ": " + ex.Message); } }
                Check("half-typed output folders are explained, never a crash", safe);
            }

            // many files at once: read side by side, but with a limit
            {
                Converter.Items.Clear();
                string many = Path.Combine(src, "many"); Directory.CreateDirectory(many);
                for (int i = 0; i < 60; i++) File.Copy(S("short.mp4"), Path.Combine(many, i + ".mp4"), true);
                int most = 0; bool watch = true; string exe = Path.GetFileNameWithoutExtension(Tools.Ffprobe); int me = Process.GetCurrentProcess().Id;
                Thread w = new Thread(() => { while (watch) { most = Math.Max(most, ChildCount(me, exe + ".exe")); Thread.Sleep(20); } }) { IsBackground = true }; w.Start();
                Stopwatch t = Stopwatch.StartNew();
                List<ConvItem> l = Directory.GetFiles(many).Select(f => Converter.Add(f)).ToList();
                PumpUntil(() => l.All(i => i.Status != "probing"), 30000); watch = false; w.Join();
                Check("many files are read side by side, within the limit", l.All(i => i.Status == "ready") && most <= Converter.ProbeLimit && Converter.ProbeLimit <= 12, "60 files in " + t.ElapsedMilliseconds + " ms, at most " + most + " FFprobe at once, limit " + Converter.ProbeLimit);
                Converter.Items.Clear();
            }
            Check("originals are only removed where the Recycle Bin takes them", !Converter.CanRecycle("\\\\server\\share\\a.mp4") && !Converter.CanRecycle("?:\\a.mp4"), "this drive: " + Converter.CanRecycle(S("short.mp4")));

            // the original goes only after a good result; the GPU giving up falls back to the CPU
            {
                Converter.Items.Clear();
                string del = S("delete me.mp4"); File.Copy(S("short.mp4"), del, true);
                ConvItem a = C2Item(del), g = C2Item(S("base.mp4"));
                Converter.Queue(new[] { a }, O(new object[] { "Target", "v-hevc", "DeleteSource", true }));
                Encoders.Pretend("h264_amf"); Encoders.Pretend("h264_qsv");
                string dead = new[] { "amf", "qsv" }.First(v => ChildProc.Run(Tools.Ffmpeg, new[] { "-v", "error", "-f", "lavfi", "-i", "color=s=640x360:d=0.1", "-c:v", "h264_" + v, "-f", "null", "-" }, 20000).ExitCode != 0);
                Hash go = O(new object[] { "Target", "v-h264", "Encoder", dead, "Suffix", " gpu" });
                Measurement m = ConvAnalyze.Measure(g.Probe, go, Targets.Get("v-h264"), null);
                Analysis an = ConvAnalyze.Analyze(g.Probe, go, Targets.Get("v-h264"), m, null);
                Check("a GPU encoder that fails is measured on the CPU", m.Ok && m.CpuFallback && an.Plan.Encoder == "libx264" && an.Notes.Any(n => n.Text.Contains("so the CPU is used")), m.Error);
                Converter.Queue(new[] { g }, go);
                PumpUntil(() => C2Ended(a) && C2Ended(g), 30000);
                Check("the original is removed after a good conversion", a.Status == "done" && !File.Exists(del) && discarded.Contains(del), a.Info);
                Check("a GPU encoder that fails falls back to the CPU", g.Status == "done" && g.Info.Contains("used the CPU"), g.Info);
                Encoders.Reset();
            }
            C2Texts(S, O);
            C2Lists(S, O);
        }

        // the share of pictures made of two halves
        static double C2Striped(string file)
        {
            MatchCollection m = Regex.Matches(ChildProc.Run(Tools.Ffmpeg, new[] { "-hide_banner", "-nostats", "-i", file, "-vf", "idet", "-f", "null", "-" }, 30000).StdErr, @"Multi frame detection: TFF:\s*(\d+) BFF:\s*(\d+) Progressive:\s*(\d+)");
            if (m.Count == 0) return -1;
            GroupCollection g = m[m.Count - 1].Groups; double half = U.ToNum(g[1].Value) + U.ToNum(g[2].Value);
            return half / Math.Max(1, half + U.ToNum(g[3].Value));
        }

        static string C2Place(string file)
        {
            string r = ChildProc.Run(Tools.Ffprobe, new[] { "-v", "error", "-show_entries", "format_tags=location", "-of", "csv=p=0", file }, 20000).StdOut.Trim();
            return r.StartsWith("+41.9") ? "" : "place: " + r;
        }

        // photos side by side, in order, and the list after a restart
        static void C2Lists(Func<string, string> S, Func<object[], Hash> O)
        {
            string e; Hash perf = Conf.S.H("Performance"); object par = perf["CvParallel"], cap = perf["CvCpuCap"], file = AppPaths.ConvertQueueFile;
            try
            {
                Check("a film in a file marked as interlaced is left alone", !Probe.Run(S("film.mpg"), out e).Interlaced && Probe.Run(S("tv.mpg"), out e).Interlaced);
                perf["CvParallel"] = 1; perf["CvCpuCap"] = 0; Converter.Items.Clear();
                int slots = Converter.AtOnce(true);
                List<ConvItem> ph = Enumerable.Range(0, 12).Select(i => C2Item(S("deep.png"))).ToList(); ConvItem v = C2Item(S("base.mp4")), after = C2Item(S("deep.png"));
                int most = 0; bool mixed = false; Action look = () => { most = Math.Max(most, Converter.Running); mixed |= Converter.Running > 1 && v.Status == "running"; };
                Converter.Changed += look;
                Converter.Queue(ph, O(new object[] { "Target", "i-avif", "Suffix", " many" })); Converter.Queue(new[] { v }, O(new object[] { "Target", "v-h264", "Suffix", " behind" })); Converter.Queue(new[] { after }, O(new object[] { "Target", "i-avif", "Suffix", " last" }));
                PumpUntil(() => Converter.Items.All(C2Ended), 60000); Converter.Changed -= look;
                Check("photos are converted several at once, a video never beside them", most == Math.Min(12, slots) && (slots > 1 || Environment.ProcessorCount < 4) && !mixed && Converter.Items.All(i => i.Status == "done"), "at most " + most + " of " + slots + ", mixed: " + mixed);
                perf["CvCpuCap"] = 50; Check("with a CPU limit, only as many as the user chose", Converter.AtOnce(true) == 1); perf["CvCpuCap"] = 0;

                // the list after a restart
                AppPaths.ConvertQueueFile = Path.Combine(AppPaths.Data, "convert-test.json");
                Converter.Items.Clear(); Converter.Load(false);
                Hash o = O(new object[] { "Target", "v-hevc", "Suffix", " again", "Res", "240" });
                ConvItem wait = C2Item(S("base.mp4")), idle = C2Item(S("short.mp4")), done = C2Item(S("odd.mkv")), gone = C2Item(S("ntsc60.mp4")); gone.Path = S("not there.mp4");
                wait.Options = o; wait.Target = Targets.Get("v-hevc"); wait.Status = "queued"; done.Status = "done";
                Converter.Save(); Converter.Items.Clear(); Converter.Load(false);
                PumpUntil(() => Converter.Items.All(i => i.Status != "probing"), 20000);
                Check("the list is there again after a restart", Converter.Items.Count == 2 && Converter.Items.All(i => i.Status == "ready") && Converter.Items[0].Path == wait.Path && Converter.Items[1].Path == idle.Path, string.Join(", ", Converter.Items.Select(i => i.Name + " " + i.Status)));
                Converter.Items.Clear(); wait.Status = "queued"; Converter.Items.Add(wait); Converter.Items.Add(idle); Converter.Save(); Converter.Items.Clear(); Converter.Load(true);
                PumpUntil(() => C2Ended(Converter.Items[0]) && Converter.Items[0].Status != "probing", 30000);
                ConvItem went = Converter.Items[0]; ProbeInfo wp = went.Status == "done" ? Probe.Run(went.Output, out e) : null;
                Check("and goes on with its own options when that is wanted", wp != null && wp.VCodec == "hevc" && wp.H == 240 && went.Output.EndsWith(" again.mp4") && Converter.Items[1].Status == "ready", went.Status + " " + went.Info);
                Converter.Items.Clear(); Converter.Save();
                Check("an empty list leaves no file", !File.Exists(AppPaths.ConvertQueueFile) && !File.Exists(AppPaths.ConvertQueueFile + ".bak"));

                ConvItem r = new ConvItem { Path = S("base.mp4"), Status = "running" }; Converter.Items.Add(r);
                bool on = AppCore.WantAwake; r.Suspended = true; bool off = !AppCore.WantAwake; r.Suspended = false; Conf.S.H("General")["KeepAwake"] = false; bool no = !AppCore.WantAwake; Conf.S.H("General")["KeepAwake"] = true;
                Check("the PC stays awake while something runs, not while it is paused or unwanted", on && off && no);
            }
            finally { Converter.Items.Clear(); Converter.Save(); Converter.StopAllForExit(); AppPaths.ConvertQueueFile = (string)file; perf["CvParallel"] = par; perf["CvCpuCap"] = cap; }
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        struct ProcEntry { public uint Size, Usage, Id; public IntPtr Heap; public uint Module, Threads, Parent; public int Prio; public uint Flags; [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 260)] public string Exe; }
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, EntryPoint = "Process32FirstW")] static extern bool ProcFirst(IntPtr snap, ref ProcEntry e);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, EntryPoint = "Process32NextW")] static extern bool ProcNext(IntPtr snap, ref ProcEntry e);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "CloseHandle")] static extern bool CloseSnap(IntPtr h);

        // running programs of that name started by this process
        static int ChildCount(int parent, string exe)
        {
            IntPtr h = CreateToolhelp32Snapshot(2, 0); int n = 0;
            ProcEntry e = new ProcEntry(); e.Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf(typeof(ProcEntry));
            for (bool ok = ProcFirst(h, ref e); ok; ok = ProcNext(h, ref e)) if (e.Parent == parent && string.Equals(e.Exe, exe, StringComparison.OrdinalIgnoreCase)) n++;
            CloseSnap(h); return n;
        }

        static void C2Texts(Func<string, string> S, Func<object[], Hash> O)
        {
            string e; ProbeInfo v = Probe.Run(S("base.mp4"), out e), wav = Probe.Run(S("quiet.wav"), out e), png = Probe.Run(S("alpha.png"), out e), mix = Probe.Run(S("mix.mkv"), out e), gif = Probe.Run(S("anim.gif"), out e);
            Func<ProbeInfo, object[], Analysis> A = (p, kv) => { Hash o = O(kv); return ConvAnalyze.Analyze(p, o, Targets.Get(o.S("Target")), null, null); };
            Func<Analysis, string, bool> has = (a, t) => a.Notes.Any(n => n.Text.Contains(t));
            Check("video → picture says why not", A(v, new object[] { "Target", "i-jpg" }).Headline == "A video can't become a picture.");
            Check("remux with a track that doesn't fit is refused", A(mix, new object[] { "Target", "r-mov" }).Verdict == "bad" && A(mix, new object[] { "Target", "r-mkv" }).Verdict == "pointless");
            Check("even loudness is explained", has(A(v, new object[] { "Target", "r-mp4", "Normalize", true }), "re-encoded to even out the loudness") && A(v, new object[] { "Target", "r-mp4", "Normalize", true }).Verdict == "good" && has(A(v, new object[] { "Target", "v-hevc", "Normalize", true }), "so the sound is re-encoded"));
            Check("a trim outside the file is explained", has(A(v, new object[] { "Target", "v-hevc", "TrimStart", "50" }), "past the end") && has(A(v, new object[] { "Target", "v-hevc", "TrimEnd", "x" }), "isn't a time") && !has(A(v, new object[] { "Target", "v-hevc", "TrimEnd", "50" }), "isn't"));
            Analysis big = A(v, new object[] { "Target", "v-h264", "RateMode", "size", "TargetMB", 25 });
            Check("a target above the source: one clear answer", big.Verdict == "pointless" && has(big, "nothing to compress") && !has(big, "encoding it again makes sense") && big.EstSize < v.Size * 1.2, string.Join(" | ", big.Notes.Select(n => n.Text)));
            Analysis pr = A(v, new object[] { "Target", "v-prores", "RateMode", "size", "TargetMB", 1 });
            Check("editing formats have no size target", pr.Plan.FitBytes == 0 && !has(pr, "Quality at this size") && !pr.Notes.Any(n => n.Text.Contains("under 1 MB")));
            ProbeInfo fat = new ProbeInfo { Path = S("fat.mkv"), Kind = "video", HasVideo = true, VCodec = "h264", PixFmt = "yuv420p", W = 1920, H = 1080, Fps = 30, Duration = 10, Size = 125000000 }; Hash fo = O(new object[] { "Target", "v-h264" }); Measurement fm = new Measurement { Ok = true, Kbps = 12000, Speed = 5, VideoOnly = true };
            Analysis f1 = ConvAnalyze.Analyze(fat, fo, Targets.Get("v-h264"), fm, null); fat.Size = 16000000; Analysis f2 = ConvAnalyze.Analyze(fat, fo, Targets.Get("v-h264"), fm, null);
            Check("the same format again: worth it when it gets much smaller, pointless when not", f1.Verdict == "good" && has(f1, "much smaller") && f2.Verdict == "pointless", f1.Verdict + " / " + f2.Verdict);
            Check("GIF → MP4 has no false warning", A(gif, new object[] { "Target", "v-h264" }).Verdict == "good");
            Check("same audio format is pointless, unless something changes", A(wav, new object[] { "Target", "a-wav" }).Verdict == "pointless" && A(wav, new object[] { "Target", "a-wav", "Normalize", true }).Verdict == "good");
            Check("FFmpeg errors in plain words", Converter.Explain("[out#0/mp4 @ 000001] Error writing trailer: No space left on device\n", null, "C:\\x").StartsWith("The disk is full (C:")
                && Converter.Explain("[libopus @ 0000026] Invalid channel layout 5.1(side)\n[out#0/webm @ 00001] Nothing was written into output file\n", null, null) == "Invalid channel layout 5.1(side)"
                && Converter.Explain("Svt[info]: -------------------------------------------\nSvt[info]: SVT [version]:\tSVT-AV1\n[libsvtav1 @ 00001] Bad parameter\n", null, null) == "Bad parameter" && Converter.Explain("Svt[info]: ----\n", null, null) == null
                && Converter.Explain("[out#0/mp4 @ 000001] Error opening output D:\\x\\a.mp4: Permission denied\n", null, "D:\\x").Contains("isn't allowed to write to D:\\x"));

            // hundreds of files at once must not freeze the window: the UI thread analyses them all after each change
            Hash big2 = O(new object[] { "Target", "v-h264" }); HashSet<string> res = new HashSet<string>(); Stopwatch sw = Stopwatch.StartNew();
            for (int i = 0; i < 500; i++) { ConvAnalyze.Signature(v, big2); ConvAnalyze.Analyze(v, big2, Targets.Get("v-h264"), null, res); }
            Check("500 files are analysed quickly", sw.ElapsedMilliseconds < 1500, sw.ElapsedMilliseconds + " ms");

            // changed settings stop a test encode at once, pictures too
            sw.Restart(); Measurement cm = ConvAnalyze.Measure(Probe.Run(S("long.mp4"), out e), O(new object[] { "Target", "v-hevc", "Speed", 5 }), Targets.Get("v-hevc"), () => sw.ElapsedMilliseconds > 500);
            Check("a test encode stops when settings change", !cm.Ok && cm.Error == null && sw.ElapsedMilliseconds < 2500, sw.ElapsedMilliseconds + " ms");
            Check("test encodes leave no files", Directory.GetFiles(Path.Combine(AppPaths.Temp, "measure")).Length == 0);
        }

        // a JPEG with camera details that says "turned by 90°"
        static void C2Exif(string from, string to)
        {
            string half = to + ".half.jpg";
            ChildProc.Run(Tools.Ffmpeg, new[] { "-v", "error", "-y", "-i", from, "-vf", "crop=300:150", half }, 20000);
            byte[] d = File.ReadAllBytes(half); U.TryDelete(half);
            List<byte> x = new List<byte>(Encoding.ASCII.GetBytes("Exif\0\0II*\0")); x.AddRange(new byte[] { 8, 0, 0, 0, 2, 0 });
            x.AddRange(new byte[] { 0x0F, 1, 2, 0, 4, 0, 0, 0, (byte)'C', (byte)'a', (byte)'m', 0 });   // Make
            x.AddRange(new byte[] { 0x12, 1, 3, 0, 1, 0, 0, 0, 6, 0, 0, 0 });                           // Orientation 6
            x.AddRange(new byte[4]);
            List<byte> r = new List<byte> { 0xFF, 0xD8, 0xFF, 0xE1, (byte)((x.Count + 2) >> 8), (byte)(x.Count + 2) }; r.AddRange(x); r.AddRange(d.Skip(2));
            File.WriteAllBytes(to, r.ToArray());
        }

        static void TestSetups()
        {
            object keep = Conf.S["ConvSetups"]; Conf.S["ConvSetups"] = new List<object>();
            try
            {
                List<ConvSetup> all = ConvSetups.All();
                Check("built-in setups", all.Count >= 3 && all.All(s => s.BuiltIn && ConvSetups.Builtin(s.Id) && Targets.All.Any(t => t.Id == s.Options.S("Target"))) && all.Select(s => s.Id).Distinct().Count() == all.Count, string.Join(", ", all.Select(s => s.Name)));
                Hash o = Conf.Defaults().H("Convert"); o["Target"] = "v-av1"; o["Res"] = "720"; o["Normalize"] = true; o["TrimStart"] = "5"; o["OutFolder"] = "D:\\x"; o["Junk"] = 1;
                ConvSetup s1 = ConvSetups.Save("  My   setup ", o);
                Check("a setup is saved without file and folder settings", s1 != null && s1.Name == "My setup" && !s1.BuiltIn && !ConvSetups.Builtin(s1.Id) && s1.Options.S("Res") == "720" && s1.Options.B("Normalize") && !new[] { "TrimStart", "TrimEnd", "OutFolder", "OutMode", "Suffix", "Conflict", "DeleteSource", "Junk" }.Any(s1.Options.ContainsKey));
                o["Res"] = "480"; ConvSetup s2 = ConvSetups.Save("my setup", o);
                Check("the same name replaces the setup", s2.Id == s1.Id && ConvSetups.All().Count == all.Count + 1 && ConvSetups.Get(s1.Id).Options.S("Res") == "480");
                Conf.Load();
                Hash cur = Conf.Defaults().H("Convert"); cur["TrimStart"] = "7"; ConvSetup back = ConvSetups.Get(s1.Id);
                if (back != null) ConvSetups.Apply(back, cur);
                Check("setups survive a restart and are applied", back != null && cur.S("Target") == "v-av1" && cur.S("TrimStart") == "7" && ConvSetups.Match(cur) != null && ConvSetups.Match(cur).Id == s1.Id);
                ConvSetups.Delete(s1.Id); ConvSetups.Delete("discord10");
                Check("a setup can be deleted, built-in ones stay", ConvSetups.All().Count == all.Count && ConvSetups.Save(" ", o) == null);
                Conf.S["ConvSetups"] = new List<object> { 1, "x", new Hash(), new Hash { { "Id", "u" }, { "Name", "Old" } } };
                Check("damaged setups are ignored, missing options get defaults", ConvSetups.All().Count == all.Count + 1 && ConvSetups.All().Last().Options.S("Target") == "v-h264");
            }
            finally { Conf.S["ConvSetups"] = keep ?? new List<object>(); Conf.Save(); }
        }
    }
}
