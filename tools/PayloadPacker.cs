// Puts the programs that come with SOURDOH behind SOURDOH.exe and so makes the setup file (format: src\Payload.cs).
// Compiled by build-setup.ps1 (C# 5).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

public static class SourdohPayload
{
    [DllImport("cabinet.dll", SetLastError = true)] static extern bool CreateCompressor(uint a, IntPtr r, out IntPtr h);
    [DllImport("cabinet.dll", SetLastError = true)] static extern bool SetCompressorInformation(IntPtr h, int c, ref uint v, IntPtr n);
    [DllImport("cabinet.dll", SetLastError = true)] static extern bool Compress(IntPtr h, byte[] i, IntPtr n, byte[] o, IntPtr on, out IntPtr w);
    [DllImport("cabinet.dll")] static extern bool CloseCompressor(IntPtr h);
    [DllImport("cabinet.dll", SetLastError = true)] static extern bool CreateDecompressor(uint a, IntPtr r, out IntPtr h);
    [DllImport("cabinet.dll", SetLastError = true)] static extern bool Decompress(IntPtr h, byte[] i, IntPtr n, byte[] o, IntPtr on, out IntPtr w);
    [DllImport("cabinet.dll")] static extern bool CloseDecompressor(IntPtr h);

    const int Block = 64 << 20, Turn = 4 << 20;
    class P { public int File; public long Off; public int Len; }

    static bool Matches(byte[] packed, byte[] raw)
    {
        IntPtr h, w;
        if (!CreateDecompressor(5, IntPtr.Zero, out h)) throw new IOException("CreateDecompressor");
        try { var o = new byte[raw.Length]; return Decompress(h, packed, (IntPtr)packed.Length, o, (IntPtr)o.Length, out w) && w.ToInt64() == raw.Length && o.SequenceEqual(raw); }
        finally { CloseDecompressor(h); }
    }

    static byte[] PackBlock(byte[] d)
    {
        IntPtr h, w;
        if (!CreateCompressor(5, IntPtr.Zero, out h)) throw new IOException("CreateCompressor " + Marshal.GetLastWin32Error());
        try
        {
            uint size = Block;
            if (!SetCompressorInformation(h, 1, ref size, (IntPtr)4)) throw new IOException("block size " + Marshal.GetLastWin32Error());
            var o = new byte[d.Length + (1 << 20)];
            if (!Compress(h, d, (IntPtr)d.Length, o, (IntPtr)o.Length, out w)) throw new IOException("Compress " + Marshal.GetLastWin32Error());
            Array.Resize(ref o, (int)w);
            return o;
        }
        finally { CloseCompressor(h); }
    }

    static string Sha(byte[] d) { using (var s = SHA256.Create()) return BitConverter.ToString(s.ComputeHash(d)).Replace("-", ""); }

    public static string Pack(string exe, string dir, string outFile, string cache)
    {
        Directory.CreateDirectory(cache);
        dir = dir.TrimEnd('\\');
        // ffmpeg.exe and ffprobe.exe share most of their code: pieces of both take turns, so each block holds the same parts of both
        string[] first = { @"bin\ffmpeg.exe", @"bin\ffprobe.exe", @"bin\deno.exe", @"bin\yt-dlp.exe" };
        var names = Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Select(x => x.Substring(dir.Length + 1))
            .OrderBy(x => { int i = Array.IndexOf(first, x); return i < 0 ? 99 : i; }).ThenBy(x => x, StringComparer.Ordinal).ToList();
        var data = names.Select(x => File.ReadAllBytes(Path.Combine(dir, x))).ToList();
        if (data.Any(x => x.Length == 0)) throw new IOException("An empty file can't be packed");
        var pieces = new List<P>();
        int a = names.IndexOf(first[0]), b = names.IndexOf(first[1]);
        bool pair = a >= 0 && b >= 0;
        if (pair)
            for (long o = 0; o < Math.Max(data[a].Length, data[b].Length); o += Turn)
                foreach (int f in new[] { a, b })
                    if (o < data[f].Length) pieces.Add(new P { File = f, Off = o, Len = (int)Math.Min(Turn, data[f].Length - o) });
        for (int f = 0; f < names.Count; ++f) if (!pair || f != a && f != b) pieces.Add(new P { File = f, Off = 0, Len = data[f].Length });
        var raw = new List<byte[]>();
        var cur = new MemoryStream();
        foreach (var p in pieces)
            for (int at = 0; at < p.Len; )
            {
                int k = (int)Math.Min(p.Len - at, Block - cur.Length);
                cur.Write(data[p.File], (int)p.Off + at, k); at += k;
                if (cur.Length == Block) { raw.Add(cur.ToArray()); cur = new MemoryStream(); }
            }
        if (cur.Length > 0) raw.Add(cur.ToArray());
        var packed = new byte[raw.Count][];
        int fresh = 0;
        Parallel.For(0, raw.Count, new ParallelOptions { MaxDegreeOfParallelism = 3 }, i =>
        {
            string c = Path.Combine(cache, Sha(raw[i]) + ".lzms");
            if (File.Exists(c)) { var old = File.ReadAllBytes(c); if (Matches(old, raw[i])) { packed[i] = old; File.SetLastWriteTimeUtc(c, DateTime.UtcNow); return; } }
            packed[i] = PackBlock(raw[i]);
            if (!Matches(packed[i], raw[i])) throw new IOException("A packed block can't be unpacked again");
            string t = c + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllBytes(t, packed[i]);
            try { if (File.Exists(c)) File.Delete(c); File.Move(t, c); } catch (IOException) { File.Delete(t); }
            System.Threading.Interlocked.Increment(ref fresh);
        });
        foreach (var old in new DirectoryInfo(cache).GetFiles("*.lzms").OrderByDescending(x => x.LastWriteTimeUtc).Skip(16)) try { old.Delete(); } catch (IOException) { }

        byte[] program = File.ReadAllBytes(exe);
        using (var fs = File.Create(outFile))
        using (var w = new BinaryWriter(fs, new UTF8Encoding(false)))
        {
            w.Write(program);
            w.Write(Encoding.ASCII.GetBytes("SDP1"));
            w.Write(names.Count); w.Write(pieces.Count); w.Write(raw.Count);
            for (int f = 0; f < names.Count; ++f)
            {
                w.Write(names[f]);
                string v = names[f].EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? FileVersionInfo.GetVersionInfo(Path.Combine(dir, names[f])).FileVersion : null;
                w.Write((v ?? "").Trim()); w.Write((long)data[f].Length);
                using (var s = SHA256.Create()) w.Write(s.ComputeHash(data[f]));
            }
            foreach (var p in pieces) { w.Write(p.File); w.Write(p.Off); w.Write(p.Len); }
            for (int i = 0; i < raw.Count; ++i) { w.Write(raw[i].Length); w.Write(packed[i].Length); }
            foreach (var x in packed) w.Write(x);
            w.Flush();
            long payload = fs.Position - program.Length;
            w.Write((long)program.Length); w.Write(payload); w.Write(Encoding.ASCII.GetBytes("SOURDOH1"));
        }
        return string.Format("{0} files, {1:n0} MB packed to {2:n0} MB ({3} of {4} blocks packed now)", names.Count, data.Sum(x => (long)x.Length) / 1048576.0, packed.Sum(x => (long)x.Length) / 1048576.0, fresh, raw.Count);
    }
}
