using System;
using System.Collections.Generic;

namespace EasyTapeCapture.Core
{
    /// <summary>A small fingerprint of every frame of one capture.</summary>
    public sealed unsafe class Prints
    {
        public const int TW = 16, TH = 12, N = TW * TH;
        public readonly short[] Data; public readonly bool[] Flat, Copy; public readonly float[] Mean, Std; public readonly int Frames; ulong _last;
        public Prints(int frames) { Frames = frames; Data = new short[frames * N]; Flat = new bool[frames]; Copy = new bool[frames]; Mean = new float[frames]; Std = new float[frames]; }
        public void Set(int i, byte[] f)
        {
            // An exact copy of the frame before is one the recorder inserted: two real analog frames are never identical.
            ulong hash = 14695981039346656037UL; fixed (byte* p = f) { ulong* q = (ulong*)p, e = (ulong*)(p + Recorder.FrameBytes); for (; q < e; q++) hash = (hash ^ *q) * 1099511628211UL; }
            Copy[i] = i > 0 && hash == _last; _last = hash;
            double* t = stackalloc double[N]; double sum = 0, sq = 0; int rh = Recorder.H == 480 ? 34 : 40;
            for (int r = 0; r < TH; r++) for (int c = 0; c < TW; c++)
                { // 40x34 pixel blocks (40x40 in PAL), away from the edges and the bottom strip
                    int s = 0, n = 0; for (int y = 24 + r * rh; y < 24 + rh + r * rh; y += 4) for (int x = 40 + c * 40, p = (y * Recorder.W + x) * 2, e = p + 80; p < e; p += 4) { s += f[p]; n++; }
                    double v = (double)s / n; t[r * TW + c] = v; sum += v; sq += v * v;
                }
            double m = sum / N, sd = Math.Sqrt(Math.Max(0, sq / N - m * m)); Mean[i] = (float)m; Std[i] = (float)sd; Flat[i] = sd < 3;
            for (int k = 0; k < N; k++) Data[i * N + k] = (short)Math.Max(-8000, Math.Min(8000, (t[k] - m) / Math.Max(sd, 3) * 1000)); // unaffected by brightness and contrast
        }
        /// <summary>A real picture: not a copy, not blank, and not snow (which has nothing in common with the frames around it).</summary>
        public bool Real(int i)
        {
            if (Copy[i] || Flat[i]) return false; int p = i - 1, n = i + 1; while (p > 0 && Copy[p]) p--; while (n < Frames - 1 && Copy[n]) n++;
            return p >= 0 && Distance(this, i, this, p) < 700 || n < Frames && Distance(this, i, this, n) < 700;
        }
        /// <summary>0 = same picture. Unrelated pictures score around 1000.</summary>
        public static int Distance(Prints a, int i, Prints b, int j)
        { int s = 0; fixed (short* p0 = a.Data, q0 = b.Data) { short* p = p0 + i * N, q = q0 + j * N; for (int k = 0; k < N; k += 4) { int d0 = p[k] - q[k], d1 = p[k + 1] - q[k + 1], d2 = p[k + 2] - q[k + 2], d3 = p[k + 3] - q[k + 3]; s += (d0 < 0 ? -d0 : d0) + (d1 < 0 ? -d1 : d1) + (d2 < 0 ? -d2 : d2) + (d3 < 0 ? -d3 : d3); } } return s / N; }
    }

    /// <summary>
    /// Finds which frame of capture B shows the same tape frame as each frame of capture A.
    /// Pictures decide, not time or file position, so different blank starts do not matter.
    /// </summary>
    public static class Matcher
    {
        const int WinFrames = 40, WinStep = 3, Span = WinFrames * WinStep;

        static double Window(Prints a, int at, Prints b, int off, double giveUp)
        {
            int s = 0, n = 0; for (int k = 0; k < WinFrames; k++) { int i = at + k * WinStep, j = i + off; if (j < 0 || j >= b.Frames || a.Copy[i] || b.Copy[j]) continue; s += b.Flat[j] ? 1000 : Prints.Distance(a, i, b, j); n++; if (n == 8 && (double)s / n > giveUp * 2 + 200) return 9999; }
            return n < WinFrames / 2 ? 9999 : (double)s / n;
        }
        /// <summary>Best offset for one window; sure is false when another place looks about as good.</summary>
        static int Search(Prints a, int at, Prints b, int from, int to, out bool sure)
        {
            int best = 0; double bs = 9999, second = 9999; double[] all = new double[to - from + 1];
            for (int o = from; o <= to; o++) { double s = all[o - from] = Window(a, at, b, o, bs); if (s < bs) { bs = s; best = o; } }
            for (int o = from; o <= to; o++) if (Math.Abs(o - best) > 30 && all[o - from] < second) second = all[o - from];
            sure = bs < 400 && second > bs * 1.3 + 40; return best;
        }

        /// <summary>For each frame of A, the matching frame of B, or -1. Null when the two do not show the same tape.</summary>
        public static int[] Match(Prints a, Prints b)
        {
            // 1. Pick the liveliest moments of A. Blank parts have no life, so they are never picked.
            List<KeyValuePair<double, int>> w = new List<KeyValuePair<double, int>>();
            int stride = Math.Max(Span / 2, a.Frames / 400);
            for (int at = 0; at + Span < a.Frames; at += stride)
            { double act = 0; int flat = 0; for (int k = 1; k < WinFrames; k++) { int i = at + k * WinStep; if (a.Flat[i]) flat++; act += Math.Min(500, Prints.Distance(a, i, a, i - WinStep)); } if (flat < 4) w.Add(new KeyValuePair<double, int>(-act, at)); }
            w.Sort(delegate (KeyValuePair<double, int> x, KeyValuePair<double, int> y) { return x.Key.CompareTo(y.Key); });
            // 2. Look for them anywhere in B until two agree.
            List<int> found = new List<int>(); int center = int.MinValue;
            for (int i = 0; i < w.Count && i < 16 && center == int.MinValue; i++)
            { bool sure; int o = Search(a, w[i].Value, b, -w[i].Value, b.Frames - w[i].Value - 1, out sure); if (!sure) continue; foreach (int f in found) if (Math.Abs(f - o) < 300) { center = o; break; } found.Add(o); }
            if (center == int.MinValue) { if (found.Count == 1 && w.Count < 4) center = found[0]; else return null; }
            // 3. See how far the offset wanders along the tape, then follow it frame by frame.
            int lo = center, hi = center; for (int i = 0; i < w.Count; i += Math.Max(1, w.Count / 40)) { bool sure; int o = Search(a, w[i].Value, b, center - 600, center + 600, out sure); if (sure) { lo = Math.Min(lo, o); hi = Math.Max(hi, o); } }
            return Follow(a, b, lo - 15, hi - lo + 31);
        }

        // Cheapest path through (frame, offset). Changing the offset has a price, so only real lost or extra frames do it.
        static int[] Follow(Prints a, Prints b, int first, int R)
        {
            const int Near = 8, Price = 400, Each = 40, Far = 2500; int n = a.Frames; short[] back = new short[(long)n * R]; int[] cost = new int[R], next = new int[R];
            for (int i = 0; i < n; i++)
            {
                int min = int.MaxValue, mi = 0; for (int o = 0; o < R; o++) if (cost[o] < min) { min = cost[o]; mi = o; }
                bool blind = a.Copy[i] || a.Flat[i];
                for (int o = 0; o < R; o++)
                {
                    int bc = cost[o], bo = o; if (min + Far < bc) { bc = min + Far; bo = mi; }
                    for (int k = Math.Max(0, o - Near), e = Math.Min(R - 1, o + Near); k <= e; k++) if (k != o) { int c = cost[k] + Price + Each * Math.Abs(k - o); if (c < bc) { bc = c; bo = k; } }
                    int j = i + first + o, d = blind ? 0 : j < 0 || j >= b.Frames ? 300 : b.Flat[j] ? 300 : b.Copy[j] ? 70 : Math.Min(600, Prints.Distance(a, i, b, j));
                    next[o] = bc + d; back[(long)i * R + o] = (short)bo;
                }
                int[] t = cost; cost = next; next = t; if (min > 1 << 29) for (int o = 0; o < R; o++) cost[o] -= min;
            }
            int[] map = new int[n]; int at = 0; for (int o = 1; o < R; o++) if (cost[o] < cost[at]) at = o;
            for (int i = n - 1; i >= 0; i--) { int j = i + first + at; map[i] = j < 0 || j >= b.Frames ? -1 : j; at = back[(long)i * R + at]; }
            return map;
        }

        /// <summary>For every inserted copy in A, the frame of B that was really there, or -1 if B cannot tell.</summary>
        public static int[] Repairs(Prints a, Prints b, int[] map)
        {
            int[] r = new int[a.Frames]; for (int i = 0; i < r.Length; i++) r[i] = -1;
            for (int i = 1; i < a.Frames; i++)
            {
                if (!a.Copy[i]) continue; int e = i; while (e < a.Frames && a.Copy[e]) e++;
                if (e < a.Frames && map[i - 1] >= 0 && map[e] >= 0)
                { // the frames B has between the neighbours are exactly the ones A missed
                    int between = map[e] - map[i - 1] - 1; for (int k = 0; k < e - i && k < between; k++) { int j = map[i - 1] + 1 + k; if (!b.Copy[j]) r[i + k] = j; }
                }
                i = e;
            }
            return r;
        }
    }
}
