using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace EasyTapeCapture.Core
{
    /// <summary>Decodes HuffYUV 2.x left-predicted YUY2, which is what this app records.</summary>
    public sealed unsafe class HuffYuvDecoder
    {
        readonly int _bytes; readonly ushort[] _y, _u, _v; byte[] _pad = new byte[0];
        public HuffYuvDecoder(int w, int h, byte[] extra)
        {
            _bytes = w * h * 2; if (extra.Length < 8 || (extra[0] & 63) != 0 || extra[1] != 16) throw new InvalidDataException("This file was not recorded with VCG Capture.");
            int p = 4; _y = Table(extra, ref p); _u = Table(extra, ref p); _v = Table(extra, ref p);
        }
        static ushort[] Table(byte[] x, ref int p) // 16-bit lookup: length in the high byte, value in the low byte
        {
            int[] len = new int[256]; for (int i = 0; i < 256; ) { int v = x[p] & 31, n = x[p++] >> 5; if (n == 0) n = x[p++]; while (n-- > 0 && i < 256) len[i++] = v; }
            ushort[] t = new ushort[65536]; uint bits = 0;
            for (int l = 32; l > 0; l--)
            {
                for (int i = 0; i < 256; i++) if (len[i] == l) { if (l > 16) throw new InvalidDataException("This HuffYUV file uses an unsupported table."); int at = (int)(bits << (16 - l)), n = 1 << (16 - l); for (int k = 0; k < n; k++) t[at + k] = (ushort)((l << 8) | i); bits++; }
                bits >>= 1;
            }
            return t;
        }
        public void Decode(byte[] src, int len, byte[] dst)
        {
            if (_pad.Length < len + 16) _pad = new byte[len + 65536]; Buffer.BlockCopy(src, 0, _pad, 0, len); Array.Clear(_pad, len, 16);
            fixed (byte* s0 = _pad, d0 = dst) fixed (ushort* ty = _y, tu = _u, tv = _v)
            {
                uint* s = (uint*)s0, lim = (uint*)(s0 + len + 8); byte* d = d0, end = d0 + _bytes; uint f = *s++; d[0] = (byte)f; d[1] = (byte)(f >> 8); d[2] = (byte)(f >> 16); d[3] = (byte)(f >> 24);
                int y = d[2], u = d[1], v = d[3]; d += 4; ulong acc = (ulong)*s++ << 32; int have = 32; uint c;
                while (d < end)
                {
                    if (have < 32) { if (s > lim) throw new InvalidDataException("A damaged frame was found."); acc |= (ulong)*s++ << (32 - have); have += 32; }
                    c = ty[acc >> 48]; acc <<= (int)(c >> 8); have -= (int)(c >> 8); y += (byte)c; d[0] = (byte)y;
                    c = tu[acc >> 48]; acc <<= (int)(c >> 8); have -= (int)(c >> 8); u += (byte)c; d[1] = (byte)u;
                    if (have < 32) { acc |= (ulong)*s++ << (32 - have); have += 32; }
                    c = ty[acc >> 48]; acc <<= (int)(c >> 8); have -= (int)(c >> 8); y += (byte)c; d[2] = (byte)y;
                    c = tv[acc >> 48]; acc <<= (int)(c >> 8); have -= (int)(c >> 8); v += (byte)c; d[3] = (byte)v; d += 4;
                }
            }
        }
    }

    public sealed class AviReader : IDisposable
    {
        struct Chunk { public long Pos; public int Size; }
        readonly FileStream _f; readonly BinaryReader _r; readonly List<Chunk> _v = new List<Chunk>(), _a = new List<Chunk>(); readonly HuffYuvDecoder _dec; byte[] _buf = new byte[0];
        public readonly string Path; public readonly int AudioRate, Channels; public int Frames { get { return _v.Count; } } public int AudioChunks { get { return _a.Count; } } public long Length { get { return _f.Length; } }
        public AviReader(string path) : this(path, false) { }
        /// <param name="lead">The first file of a set decides the TV standard for all of them.</param>
        public AviReader(string path, bool lead)
        {
            Path = path; _f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16); _r = new BinaryReader(_f);
            try
            {
                if (Cc() != "RIFF") throw new InvalidDataException("This is not an AVI file."); _r.ReadInt32(); Cc(); bool video = false; byte[] extra = null;
                while (_f.Position < _f.Length - 12)
                {
                    string id = Cc(); int size = _r.ReadInt32(); long next = _f.Position + size + (size & 1);
                    if (id == "LIST") { string t = Cc(); if (t == "movi") break; if (t == "hdrl" || t == "strl") continue; }
                    else if (id == "strh") video = Cc() == "vids";
                    else if (id == "strf" && video)
                    {
                        byte[] b = _r.ReadBytes(size); int w = BitConverter.ToInt32(b, 4), h = Math.Abs(BitConverter.ToInt32(b, 8));
                        if (Encoding.ASCII.GetString(b, 16, 4) != "HFYU" || size <= 40) throw new InvalidDataException("Only HuffYUV files recorded with VCG Capture can be combined.");
                        if (w != Recorder.W || h != 480 && h != 576) throw new InvalidDataException("Only 720x480 and 720x576 recordings can be combined."); if (lead) Recorder.Use(h == 576 ? TvStandard.Pal : TvStandard.Ntsc); if (h != Recorder.H) throw new InvalidDataException("NTSC and PAL or SECAM recordings cannot be combined with each other."); extra = new byte[size - 40]; Array.Copy(b, 40, extra, 0, extra.Length);
                    }
                    else if (id == "strf") { byte[] b = _r.ReadBytes(size); Channels = BitConverter.ToInt16(b, 2); AudioRate = BitConverter.ToInt32(b, 4); if (BitConverter.ToInt16(b, 14) != 16) throw new InvalidDataException("Only 16-bit sound is supported."); }
                    else if (id == "indx") Index(video ? _v : _a);
                    _f.Position = next;
                }
                if (extra == null || _v.Count == 0) throw new InvalidDataException("No recorded frames were found in this file."); _dec = new HuffYuvDecoder(Recorder.W, Recorder.H, extra);
            }
            catch (EndOfStreamException) { _f.Close(); throw new InvalidDataException("This file is incomplete."); }
            catch { _f.Close(); throw; }
        }
        string Cc() { return Encoding.ASCII.GetString(_r.ReadBytes(4)); }
        void Index(List<Chunk> o)
        {
            _r.ReadInt32(); int n = _r.ReadInt32(); _r.ReadBytes(16); long[] at = new long[n]; for (int i = 0; i < n; i++) { at[i] = _r.ReadInt64(); _r.ReadInt64(); }
            foreach (long p in at) { _f.Position = p + 12; int m = _r.ReadInt32(); _r.ReadInt32(); long b = _r.ReadInt64(); _r.ReadInt32(); byte[] e = _r.ReadBytes(m * 8); for (int i = 0; i < m; i++) { Chunk c; c.Pos = b + BitConverter.ToUInt32(e, i * 8); c.Size = BitConverter.ToInt32(e, i * 8 + 4) & 0x7FFFFFFF; o.Add(c); } }
        }
        int Read(Chunk c) { if (_buf.Length < c.Size) _buf = new byte[c.Size + 65536]; _f.Position = c.Pos; int n = 0, k; while (n < c.Size && (k = _f.Read(_buf, n, c.Size - n)) > 0) n += k; return n; }
        /// <summary>Not thread safe: use one reader per thread.</summary>
        public void ReadFrame(int i, byte[] yuy2) { int n = Read(_v[i]); _dec.Decode(_buf, n, yuy2); }
        public byte[] ReadAudio(int chunk) { int n = Read(_a[chunk]); byte[] b = new byte[n]; Buffer.BlockCopy(_buf, 0, b, 0, n); return b; }
        public void Dispose() { _f.Close(); }
    }
}
