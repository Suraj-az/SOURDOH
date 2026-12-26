using System;
using System.Collections.Generic;
using System.Linq;

namespace SOURDOH
{
    // The pages as the pictures in the README show them (tools\readme-pictures). Films by the Blender Foundation (CC BY) and invented files, nothing runs.
    public partial class MainUi
    {
        internal void TestReadme(string what)
        {
            const string bunny = "https://www.youtube.com/watch?v=aqz-KE-bpKQ";
            lstQueue.UnselectAll();
            switch (what)
            {
                case "download":
                    GoTo("download");
                    History.Items.Clear();
                    MediaInfo mi = TestInfo(bunny, 0);
                    mi.HasPlaylistParam = false; mi.Views = 0;
                    txtUrl.Text = bunny; _fetchUrl = bunny; ShowInfo(mi);
                    // the line yt-dlp works out for this film with the default preset
                    _resolveTimer.Stop(); _resolveId++;
                    UpdateSelectionText("2160p60 · AV1 + AAC → MP4", 678.8 * 1024 * 1024);
                    break;
                case "playlist":
                    GoTo("download");
                    string list = "https://www.youtube.com/playlist?list=PLopenmovies";
                    MediaInfo pl = new MediaInfo { Url = list, IsPlaylist = true, PlaylistTitle = "Blender Open Movies", Title = "", Channel = "Blender", Uploader = "Blender" };
                    int n = 0;
                    foreach (string f in new[] { "Charge|264", "Sprite Fright|629", "Coffee Run|184", "Spring|464", "Cosmos Laundromat|730", "Tears of Steel|734", "Sintel|888", "Big Buck Bunny|635", "Elephants Dream|654" })
                    {
                        string[] x = f.Split('|');
                        pl.Entries.Add(new PlaylistEntry { Index = ++n, Url = "https://www.youtube.com/watch?v=" + n, Title = x[0], Duration = double.Parse(x[1], U.Inv), Selected = n != 3 && n != 6 });
                    }
                    txtUrl.Text = list; _fetchUrl = list; ShowInfo(pl);
                    break;
                case "queue":
                    Downloads.Jobs.Clear(); QueueRun.Update();
                    Func<string, string, string, double, string, DlJob> add = (title, id, st, prog, preset) =>
                    {
                        Preset p = Presets.Get(preset);
                        DlJob j = Downloads.Add("https://www.youtube.com/watch?v=" + id, p.Options, p.Name, null, null, null, false);
                        j.Title = title; j.Channel = "Blender"; j.Status = st; j.Progress = prog; j.Info = ""; j.StatusText = Downloads.StatusLabel(st, "");
                        j.LoadThumb();
                        return j;
                    };
                    add("Sintel", "eRsGyueVLvQ", "done", 100, "mp4").SizeText = "214 MB";
                    add("Tears of Steel", "R6MlUcmOul8", "done", 100, "h264").SizeText = "341 MB";
                    add("Cosmos Laundromat", "Y-rmzh0PI3c", "paused", 31, "mp4").Info = "Will continue where it stopped";
                    DlJob a = add("Big Buck Bunny", "aqz-KE-bpKQ", "running", 47, "best");
                    a.StatusText = "Downloading"; a.Info = "Downloading video (1 of 2)  ·  412 MB of 868 MB"; a.SpeedText = "18.4 MB/s"; a.EtaText = "0:25"; a.SizeText = "903 MB";
                    DlJob b = add("Sprite Fright", "_cMxraX_5RE", "running", 78, "mp4");
                    b.StatusText = "Downloading"; b.Info = "Downloading video (1 of 2)  ·  301 MB of 386 MB"; b.SpeedText = "12.1 MB/s"; b.EtaText = "0:07"; b.SizeText = "402 MB";
                    add("Spring", "WhWc3b3KhnY", "queued", 0, "audio");
                    add("Charge", "UXqq0ZvbOnk", "queued", 0, "best");
                    GoTo("queue");
                    lstQueue.SelectedItem = a; QueueRun.Update(); UpdateQueueHeader(); UpdateStatus();
                    break;
                case "convert":
                case "size":
                    Converter.Items.Clear();
                    if (what == "convert")
                    {
                        Converter.Items.Add(DemoConv(@"D:\Films\Sintel master.mov", "video", "prores", 1920, 1080, 888, 13400, "pcm_s16le"));
                        Converter.Items.Add(DemoConv(@"D:\Films\Tears of Steel master.mov", "video", "prores", 1920, 1080, 734, 11050, "pcm_s16le"));
                        Converter.Items.Add(DemoConv(@"D:\Films\Spring master.mov", "video", "prores", 1920, 1080, 464, 7010, "pcm_s16le"));
                        Converter.Items.Add(DemoConv(@"D:\Films\Charge master.mov", "video", "prores", 1920, 1080, 264, 3980, "pcm_s16le"));
                    }
                    else Converter.Items.Add(DemoConv(@"D:\Films\Sintel trailer.mov", "video", "h264", 1920, 1080, 52, 96, "aac"));
                    Cv["RateMode"] = what == "size" ? "size" : "quality"; if (what == "size") Cv["TargetMB"] = 10; Cv["AutoMeasure"] = false;
                    GoTo("convert"); LoadCvToUi(); CvChanged();
                    break;
            }
        }
    }
}
