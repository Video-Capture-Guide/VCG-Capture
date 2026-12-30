using System;
using System.Collections.Generic;

namespace EasyTapeCapture.Core
{
    /// <summary>
    /// Writes HuffYUV 2.x (FOURCC HFYU) frames from packed YUY2 using left prediction.
    /// Independent implementation of the bitstream; contains no code from the original codec.
    /// </summary>
    public sealed unsafe class HuffYuvEncoder
    {
        readonly int _w, _h;
        readonly uint[] _yc = new uint[256], _cc = new uint[256];
        readonly byte[] _yl, _cl;
        public readonly byte[] ExtraData;
        public int MaxFrameBytes { get { return _w * _h * 2 * 2 + 64; } }  // longest code is 15 bits

        public HuffYuvEncoder(int width, int height)
        {
            if ((width & 3) != 0) throw new ArgumentException("Width must be a multiple of 4");
            _w = width; _h = height;
            _yl = BuildLengths(3.2); _cl = BuildLengths(1.6);
            BuildCodes(_yl, _yc); BuildCodes(_cl, _cc);
            List<byte> x = new List<byte>();
            x.Add(0);                                // left prediction
            x.Add(16);                               // source bits per pixel
            x.Add((byte)(height > 288 ? 0x10 : 0x20)); // interlaced / progressive
            x.Add(0);
            WriteLengths(_yl, x); WriteLengths(_cl, x); WriteLengths(_cl, x);
            while ((x.Count & 3) != 0) x.Add(0);
            ExtraData = x.ToArray();
        }

        // Huffman code lengths (max 15) for a two-sided distribution typical of noisy tape.
        static byte[] BuildLengths(double scale)
        {
            for (double floor = 1e-5; ; floor *= 2)
            {
                double[] weight = new double[511]; int[] parent = new int[511];
                for (int i = 0; i < 256; i++)
                {
                    int d = Math.Min(i, 256 - i);
                    weight[i] = Math.Exp(-d / scale) + 0.12 * Math.Exp(-d / (scale * 5)) + floor;
                }
                bool[] used = new bool[511];
                for (int n = 256; n < 511; n++)
                {
                    int a = -1, b = -1;
                    for (int i = 0; i < n; i++)
                    {
                        if (used[i]) continue;
                        if (a < 0 || weight[i] < weight[a]) { b = a; a = i; }
                        else if (b < 0 || weight[i] < weight[b]) b = i;
                    }
                    used[a] = used[b] = true; parent[a] = parent[b] = n; weight[n] = weight[a] + weight[b];
                }
                byte[] len = new byte[256]; int max = 0;
                for (int i = 0; i < 256; i++)
                {
                    int l = 0; for (int p = i; p != 510; p = parent[p]) l++;
                    len[i] = (byte)l; if (l > max) max = l;
                }
                if (max <= 15) return len;
            }
        }

        static void BuildCodes(byte[] len, uint[] code)
        {
            uint bits = 0;
            for (int l = 32; l > 0; l--)
            {
                for (int i = 0; i < 256; i++) if (len[i] == l) code[i] = bits++;
                if ((bits & 1) != 0) throw new InvalidOperationException("Bad Huffman table");
                bits >>= 1;
            }
        }

        static void WriteLengths(byte[] len, List<byte> o)
        {
            for (int i = 0; i < 256; )
            {
                int v = len[i], n = 1;
                while (i + n < 256 && len[i + n] == v && n < 255) n++;
                if (n < 8) o.Add((byte)(v | (n << 5))); else { o.Add((byte)v); o.Add((byte)n); }
                i += n;
            }
        }

        /// <summary>Encodes one top-down YUY2 frame. Returns the number of bytes written.</summary>
        public int Encode(byte[] src, byte[] dst)
        {
            if (src.Length < _w * _h * 2 || dst.Length < MaxFrameBytes) throw new ArgumentException("Buffer too small");
            fixed (byte* s0 = src, d0 = dst, yl = _yl, cl = _cl)
            fixed (uint* yc = _yc, cc = _cc)
            {
                byte* s = s0, end = s0 + _w * _h * 2;
                uint* d = (uint*)d0;
                *d++ = ((uint)s[3] << 24) | ((uint)s[2] << 16) | ((uint)s[1] << 8) | s[0];
                int y = s[2], u = s[1], v = s[3];
                s += 4;
                uint acc = 0; int free = 32;
                while (s < end)
                {
                    int a = s[0], cu = s[1], b = s[2], cv = s[3];
                    int i0 = (a - y) & 255, i1 = (cu - u) & 255, i2 = (b - a) & 255, i3 = (cv - v) & 255;
                    y = b; u = cu; v = cv; s += 4;
                    uint c = (yc[i0] << cl[i1]) | cc[i1]; int n = yl[i0] + cl[i1];
                    if (n <= free) { free -= n; if (free < 32) acc |= c << free; }
                    else { int r = n - free; *d++ = acc | (c >> r); free = 32 - r; acc = c << free; }
                    c = (yc[i2] << cl[i3]) | cc[i3]; n = yl[i2] + cl[i3];
                    if (n <= free) { free -= n; acc |= c << free; }
                    else { int r = n - free; *d++ = acc | (c >> r); free = 32 - r; acc = c << free; }
                }
                *d++ = acc;
                return (int)((byte*)d - d0);
            }
        }
    }
}
