using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace SOURDOH
{
    // The programs SOURDOH works with (yt-dlp, FFmpeg, FFprobe, Deno) and their licenses travel behind the program in the setup file:
    //   SOURDOH.exe | "SDP1", files, pieces, blocks (LZMS, up to 64 MB each) | length of SOURDOH.exe, length of the payload, "SOURDOH1"
    // tools\PayloadPacker.cs writes it. The installed SOURDOH.exe is the first part alone.
    public sealed class Payload
    {
        public sealed class Item { public string Name, Version; public long Size; public byte[] Sha; }
        struct Piece { public int File; public long Off; public int Len; }
        struct Block { public int Raw, Packed; public long At; }

        public const int BlockSize = 64 << 20;
        const int Footer = 24;
        static readonly byte[] End = Encoding.ASCII.GetBytes("SOURDOH1");

        public readonly List<Item> Items = new List<Item>();
        readonly List<Piece> _pieces = new List<Piece>();
        readonly List<Block> _blocks = new List<Block>();
        string _file;

        // the length of the program itself, without what travels behind it
        public static long ProgramLength(string exe)
        {
            using (FileStream f = Read(exe)) { long program, payload; return Tail(f, out program, out payload) ? program : f.Length; }
        }

        // a setup that wasn't downloaded completely: there is something behind the program, but it has no end
        public static bool Broken(string exe)
        {
            try
            {
                using (FileStream f = Read(exe))
                {
                    long program, payload;
                    if (Tail(f, out program, out payload)) return false;
                    return f.Length != ImageLength(f);
                }
            }
            catch { return true; }
        }

        // null when the program travels alone
        public static Payload Open(string exe)
        {
            using (FileStream f = Read(exe))
            {
                long program, length;
                if (!Tail(f, out program, out length)) return null;
                Payload p = new Payload { _file = exe };
                f.Position = program;
                BinaryReader r = new BinaryReader(f, Encoding.UTF8);
                if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "SDP1") throw new InvalidDataException("the setup file is damaged");
                int files = r.ReadInt32(), pieces = r.ReadInt32(), blocks = r.ReadInt32();
                if (files < 0 || files > 500 || pieces < 0 || pieces > 5000 || blocks < 0 || blocks > 500) throw new InvalidDataException("the setup file is damaged");
                for (int i = 0; i < files; i++)
                {
                    Item it = new Item { Name = r.ReadString(), Version = r.ReadString(), Size = r.ReadInt64(), Sha = r.ReadBytes(32) };
                    if (it.Name.Length == 0 || it.Name.Contains("..") || it.Name.IndexOf(':') >= 0 || Path.IsPathRooted(it.Name)) throw new InvalidDataException("the setup file is damaged");
                    p.Items.Add(it);
                }
                for (int i = 0; i < pieces; i++) p._pieces.Add(new Piece { File = r.ReadInt32(), Off = r.ReadInt64(), Len = r.ReadInt32() });
                List<Block> b = new List<Block>();
                for (int i = 0; i < blocks; i++) b.Add(new Block { Raw = r.ReadInt32(), Packed = r.ReadInt32() });
                long at = f.Position;
                foreach (Block x in b)
                {
                    if (x.Raw <= 0 || x.Raw > BlockSize || x.Packed <= 0 || x.Packed > BlockSize + (1 << 20)) throw new InvalidDataException("the setup file is damaged");
                    p._blocks.Add(new Block { Raw = x.Raw, Packed = x.Packed, At = at }); at += x.Packed;
                }
                if (at != program + length || p._pieces.Any(x => x.File < 0 || x.File >= files || x.Off < 0 || x.Len <= 0) || p._pieces.Sum(x => (long)x.Len) != p._blocks.Sum(x => (long)x.Raw)) throw new InvalidDataException("the setup file is damaged");
                return p;
            }
        }

        // Writes the chosen files into a folder as "<name>.new", checked against their SHA-256. The caller swaps them in.
        public void Unpack(string dir, ICollection<Item> wanted, Action<double> progress)
        {
            if (wanted.Count == 0) return;
            Dictionary<int, FileStream> open = new Dictionary<int, FileStream>();
            bool ok = false;
            try
            {
                for (int i = 0; i < Items.Count; i++)
                    if (wanted.Contains(Items[i]))
                    {
                        string to = Path.Combine(dir, Items[i].Name) + ".new";
                        Directory.CreateDirectory(Path.GetDirectoryName(to));
                        open[i] = new FileStream(to, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 16);
                    }
                // which parts of which blocks are needed
                List<int> need = new List<int>();
                Dictionary<int, List<Piece>> parts = new Dictionary<int, List<Piece>>();    // Piece.Off: place in the file; order: place in the block
                Dictionary<int, List<int>> starts = new Dictionary<int, List<int>>();
                int b = 0, used = 0;
                foreach (Piece p in _pieces)
                    for (int done = 0; done < p.Len; )
                    {
                        int n = Math.Min(p.Len - done, _blocks[b].Raw - used);
                        if (open.ContainsKey(p.File))
                        {
                            if (!parts.ContainsKey(b)) { parts[b] = new List<Piece>(); starts[b] = new List<int>(); need.Add(b); }
                            parts[b].Add(new Piece { File = p.File, Off = p.Off + done, Len = n }); starts[b].Add(used);
                        }
                        done += n; used += n;
                        if (used == _blocks[b].Raw) { b++; used = 0; }
                    }
                // one block is written while the next is unpacked
                Task<byte[]> next = null;
                for (int i = 0; i < need.Count; i++)
                {
                    byte[] raw = next != null ? Wait(next) : Unpack(need[i]);
                    int following = i + 1 < need.Count ? need[i + 1] : -1;
                    next = following >= 0 ? Task.Factory.StartNew(() => Unpack(following)) : null;
                    for (int k = 0; k < parts[need[i]].Count; k++)
                    {
                        Piece p = parts[need[i]][k];
                        FileStream f = open[p.File];
                        f.Position = p.Off; f.Write(raw, starts[need[i]][k], p.Len);
                    }
                    if (progress != null) progress(0.95 * (i + 1) / need.Count);
                }
                foreach (var kv in open)
                {
                    kv.Value.Flush(true); kv.Value.Position = 0;
                    using (SHA256 sha = SHA256.Create())
                        if (kv.Value.Length != Items[kv.Key].Size || !sha.ComputeHash(kv.Value).SequenceEqual(Items[kv.Key].Sha)) throw new InvalidDataException("the setup file is damaged. Download it again.");
                }
                if (progress != null) progress(1);
                ok = true;
            }
            finally
            {
                foreach (FileStream f in open.Values) f.Dispose();
                if (!ok) foreach (int i in open.Keys) U.TryDelete(Path.Combine(dir, Items[i].Name) + ".new");
            }
        }

        static byte[] Wait(Task<byte[]> t) { try { return t.Result; } catch (AggregateException ex) { throw ex.InnerException; } }

        byte[] Unpack(int block)
        {
            Block b = _blocks[block];
            byte[] packed = new byte[b.Packed], raw = new byte[b.Raw];
            using (FileStream f = Read(_file))
            {
                f.Position = b.At;
                for (int got = 0; got < packed.Length; ) { int n = f.Read(packed, got, packed.Length - got); if (n <= 0) throw new InvalidDataException("the setup file is damaged. Download it again."); got += n; }
            }
            IntPtr h, written;
            if (!CreateDecompressor(5, IntPtr.Zero, out h)) throw new IOException("Windows couldn't unpack the setup file (" + Marshal.GetLastWin32Error() + ").");
            try { if (!Decompress(h, packed, (IntPtr)packed.Length, raw, (IntPtr)raw.Length, out written) || written.ToInt64() != raw.Length) throw new InvalidDataException("the setup file is damaged. Download it again."); }
            finally { CloseDecompressor(h); }
            return raw;
        }

        public static bool Same(string file, Item it)
        {
            try { using (FileStream f = Read(file)) using (SHA256 sha = SHA256.Create()) return f.Length == it.Size && sha.ComputeHash(f).SequenceEqual(it.Sha); }
            catch { return false; }
        }

        static FileStream Read(string file) { return new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16); }

        static bool Tail(FileStream f, out long program, out long payload)
        {
            program = payload = 0;
            if (f.Length < Footer) return false;
            f.Position = f.Length - Footer;
            byte[] b = new BinaryReader(f).ReadBytes(Footer);
            if (!b.Skip(16).SequenceEqual(End)) return false;
            program = BitConverter.ToInt64(b, 0); payload = BitConverter.ToInt64(b, 8);
            return program > 0 && payload > 0 && program + payload + Footer == f.Length;
        }

        // where the last section of the program ends
        static long ImageLength(FileStream f)
        {
            BinaryReader r = new BinaryReader(f);
            f.Position = 0x3C; int pe = r.ReadInt32();
            f.Position = pe + 6; int sections = r.ReadUInt16();
            f.Position = pe + 20; int optional = r.ReadUInt16();
            long end = 0;
            for (int i = 0; i < sections; i++) { f.Position = pe + 24 + optional + i * 40 + 16; long size = r.ReadUInt32(), at = r.ReadUInt32(); end = Math.Max(end, at + size); }
            return end;
        }

        [DllImport("cabinet.dll", SetLastError = true)] static extern bool CreateDecompressor(uint algorithm, IntPtr routines, out IntPtr handle);
        [DllImport("cabinet.dll", SetLastError = true)] static extern bool Decompress(IntPtr handle, byte[] input, IntPtr inputSize, byte[] output, IntPtr outputSize, out IntPtr written);
        [DllImport("cabinet.dll")] static extern bool CloseDecompressor(IntPtr handle);
    }
}
