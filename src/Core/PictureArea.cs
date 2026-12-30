using System;

namespace EasyTapeCapture.Core
{
    /// <summary>
    /// Finds the real picture inside the frame, so black sidebars, letterbox bars and the
    /// head-switching noise at the bottom of VHS does not affect brightness measurements.
    /// Leaving out a little too much is harmless; leaving in a bar or the strip is not.
    /// </summary>
    public sealed class PictureArea
    {
        const int W = Recorder.W, CW = 8, RH = 4, Cols = W / CW; int H = Recorder.H, Rows = Recorder.H / RH, D0 = Recorder.H * 5 / 8;
        const int SideMin = 20, TopMin = 10, BottomMin = 20, StripMax = 48;
        double[] _col = new double[Cols], _row = new double[Recorder.H / RH], _diff = new double[Recorder.H]; double _n, _nd;
        int[] _c = new int[Cols], _r = new int[Recorder.H / RH]; readonly int[] _h = new int[256];
        /// <summary>Measured area: left and top are inside it, right and bottom are just outside.</summary>
        public int Left = SideMin, Top = TopMin, Right = W - SideMin, Bottom = Recorder.H - BottomMin;
        public bool Ready { get { return _n >= 30; } }

        public void Reset() { H = Recorder.H; Rows = H / RH; D0 = H * 5 / 8; _row = new double[Rows]; _r = new int[Rows]; _diff = new double[H]; Array.Clear(_col, 0, Cols); _n = _nd = 0; Left = SideMin; Top = TopMin; Right = W - SideMin; Bottom = H - BottomMin; }

        public void Add(byte[] f)
        {
            // Strip: below the head-switching point, lines no longer line up with the ones above them.
            for (int y = D0; y < H; y++)
            {
                int p = y * W * 2 + 160, q = p - W * 4, s = 0, n = 0; // two lines up is the same field
                for (int x = 80; x < W - 80; x += 4, p += 8, q += 8) { s += Math.Abs(f[p] - f[q]); n++; }
                _diff[y] += (double)s / n;
            }
            _nd++;
            Array.Clear(_h, 0, 256); for (int y = TopMin; y < H - StripMax; y += 4) for (int p = y * W * 2, e = p + W * 2; p < e; p += 8) _h[f[p]]++;
            double dark = Histogram.Quantile(_h, 0.01);
            if (Histogram.Quantile(_h, 0.9) - dark > 40) // dark scenes cannot show where the bars end
            {
                int over = (int)dark + 14; Array.Clear(_c, 0, Cols); Array.Clear(_r, 0, Rows);
                for (int y = TopMin; y < H; y += 2)
                    for (int x = 0, p = y * W * 2; x < W; x += 4, p += 8) if (f[p] > over) { if (y < H - StripMax) _c[x / CW]++; _r[y / RH]++; }
                int perCol = (H - StripMax - TopMin) / 2 * (CW / 4), perRow = RH / 2 * (W / 4);
                for (int i = 0; i < Cols; i++) if (_c[i] > perCol / 10) _col[i]++;
                for (int i = 0; i < Rows; i++) if (_r[i] > perRow / 10) _row[i]++;
                _n++;
            }
            if (_n > 600) { _n /= 2; for (int i = 0; i < Cols; i++) _col[i] /= 2; for (int i = 0; i < Rows; i++) _row[i] /= 2; } // follow a change of tape
            if (_nd > 600) { _nd /= 2; for (int i = 0; i < H; i++) _diff[i] /= 2; }
            if (_n >= 10) Find();
        }

        void Find()
        {
            double[] d = new double[H - StripMax - D0]; Array.Copy(_diff, D0, d, 0, d.Length); Array.Sort(d);
            double limit = d[d.Length / 2] / _nd * 1.8 + 2; int b = H - BottomMin;
            for (int y = H - StripMax; y < H; y++) if (_diff[y] / _nd > limit) { b = Math.Min(b, y - 4); break; }
            double few = _n * 0.1; int l = 0, r = Cols, t = (TopMin + RH - 1) / RH;
            while (l < Cols / 5 && _col[l] < few) l++; while (r > Cols - Cols / 5 && _col[r - 1] < few) r--;
            while (t < Rows / 4 && _row[t] < few) t++;
            int br = b / RH; while (br > Rows * 3 / 4 && _row[br - 1] < few) br--;
            Left = Math.Max(SideMin, l == 0 ? 0 : l * CW + 8) & ~1; Right = Math.Min(W - SideMin, r == Cols ? W : r * CW - 8) & ~1; // 8 more pixels for soft edges
            Top = Math.Max(TopMin, t * RH <= TopMin + RH ? 0 : t * RH + 4); Bottom = br * RH < b - RH ? br * RH - 4 : b;
        }
    }
}
