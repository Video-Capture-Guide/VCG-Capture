using System;
using System.Collections.Generic;

namespace EasyTapeCapture.Core
{
    public sealed class LevelRange { public int Min, Max, Step = 1, Normal; public int Fit(double v) { int s = Math.Max(1, Step); return Math.Max(Min, Math.Min(Max, Min + (int)Math.Round((v - Min) / s) * s)); } }

    /// <summary>The device's own brightness and contrast, applied before the picture reaches this app.</summary>
    public interface ILevels { LevelRange Brightness { get; } LevelRange Contrast { get; } void Get(out int brightness, out int contrast); void Set(int brightness, int contrast); }

    /// <summary>Counts brightness values (0-255) inside the real picture area.</summary>
    public static class Histogram
    {
        public const int Black = 16, White = 235;
        public static void Count(byte[] yuy2, int[] h, PictureArea a)
        {
            Array.Clear(h, 0, 256);
            for (int y = a.Top; y < a.Bottom; y += 2) { int p = y * 1440 + a.Left * 2, e = y * 1440 + a.Right * 2; for (; p < e; p += 4) h[yuy2[p]]++; }
        }
        public static double Quantile(int[] h, double q)
        {
            long n = 0; foreach (int c in h) n += c; double want = n * q, seen = 0;
            for (int i = 0; i < 256; i++) { if (h[i] > 0 && seen + h[i] >= want) return i + (want - seen) / h[i]; seen += h[i]; }
            return 255;
        }
        /// <summary>Average brightness of the pixels ranked between two shares, for example the middle 80%. Steadier than one quantile.</summary>
        public static double Band(int[] h, double from, double to)
        {
            long n = 0; foreach (int c in h) n += c; double a = n * from, b = n * to, seen = 0, sum = 0;
            for (int i = 0; i < 256; i++) { double take = Math.Min(b, seen + h[i]) - Math.Max(a, seen); if (take > 0) sum += take * i; seen += h[i]; }
            return b > a ? sum / (b - a) : 0;
        }
        public static double Below(int[] h) { return Share(h, 0, Black); }
        public static double Above(int[] h) { return Share(h, White + 1, 256); }
        static double Share(int[] h, int a, int b) { long n = 0, s = 0; for (int i = 0; i < 256; i++) { n += h[i]; if (i >= a && i < b) s += h[i]; } return n == 0 ? 0 : (double)s / n; }
    }

    /// <summary>
    /// Watches about 30 seconds of tape and recommends brightness and contrast.
    /// 1. Learns what one step of each control does on this device, by flicking it while the tape plays.
    /// 2. Turns contrast down so nothing clips, and notes the darkest and brightest parts.
    /// 3. Applies the result and checks it.
    /// It never raises contrast above the device's normal setting: a later scene may be brighter than this one.
    /// </summary>
    public sealed class LevelCheck
    {
        const double Slot = 0.6, Settle = 0.3, Learn = 13 * Slot, Watch = 18, Verify = 4, DarkGoal = 22, BrightGoal = 228;
        readonly ILevels _d; readonly int _b0, _c0, _db, _dc, _oldB, _oldC; double _start = -1, _phaseStart; int _phase, _slot = -1, _retry;
        readonly List<double[]> _q = new List<double[]>(); readonly List<double[]>[] _slots = new List<double[]>[13]; readonly List<double> _lo = new List<double>(), _hi = new List<double>();
        double _kb, _a, _o, _openA, _openO; int _over, _under, _frames; double _seenLo, _seenHi;
        public bool Done, Ok; public string Message = ""; public double Progress; public int Brightness, Contrast;

        public LevelCheck(ILevels d)
        {
            _d = d; d.Get(out _oldB, out _oldC); _b0 = d.Brightness.Normal; _c0 = d.Contrast.Normal;
            _db = Pick(d.Brightness, _b0, 0.08); _dc = Pick(d.Contrast, _c0, -0.12);
            for (int i = 0; i < 13; i++) _slots[i] = new List<double[]>();
        }
        static int Pick(LevelRange r, int from, double part)
        { int s = (int)Math.Round((r.Max - r.Min) * part / Math.Max(1, r.Step)) * Math.Max(1, r.Step); if (s == 0) s = part > 0 ? r.Step : -r.Step; int to = r.Fit(from + s); return to != from ? to - from : r.Fit(from - s) - from; }
        public void Cancel() { if (!Done) { _d.Set(_oldB, _oldC); Done = true; Message = "Check cancelled. Your earlier settings are back."; } }
        void Fail(string m) { _d.Set(_oldB, _oldC); Done = true; Message = m; }
        static double Median(List<double> l) { l.Sort(); return l.Count == 0 ? 0 : l[l.Count / 2]; }

        /// <summary>Call for every frame shown. Blank frames should be passed as not usable.</summary>
        public void Feed(int[] h, double now, bool usable)
        {
            if (Done) return; if (_start < 0) { _start = _phaseStart = now; }
            double t = now - _phaseStart; Progress = Math.Min(1, (now - _start) / (Learn + Watch + Verify));
            if (now - _start > 60) { Fail("There was too little picture to judge. Play a part of the tape with a clear picture, then try again."); return; }
            if (_phase == 0)
            {
                Message = "Learning how your device responds...";
                int s = (int)(t / Slot);
                if (s != _slot && s < 13) { _slot = s; _d.Set(_b0 + (s % 4 == 1 ? _db : 0), _c0 + (s % 4 == 3 ? _dc : 0)); return; }
                if (s < 13) { if (usable && t - s * Slot > Settle) _slots[s].Add(new double[] { Histogram.Band(h, 0.05, 0.35), Histogram.Band(h, 0.05, 0.95), Histogram.Band(h, 0.65, 0.95) }); return; }
                if (!Solve()) return;
                _phase = 1; _phaseStart = now; return;
            }
            if (t < Settle * 2) return;
            if (_phase == 1)
            {
                Message = "Watching the tape for its darkest and brightest parts...";
                if (usable) { _lo.Add(Histogram.Quantile(h, 0.005)); _hi.Add(Histogram.Quantile(h, 0.995)); }
                if (t < Watch || _lo.Count < 60) return;
                Recommend(); _phase = 2; _phaseStart = now; return;
            }
            Message = "Checking the new settings...";
            if (usable) { _frames++; if (Histogram.Above(h) > 0.01) _over++; if (Histogram.Below(h) > 0.01) _under++; }
            if (t < Verify || _frames < 15) return;
            if ((_over > _frames / 10 || _under > _frames / 10) && _retry++ < 2)
            { // the control is not perfectly even: give a little more room and look again
                double extra = 0.05, keep = 1 - extra, shift = _over > _under ? 0 : 6; Contrast = _d.Contrast.Fit(Contrast - extra / _a); Brightness = _d.Brightness.Fit(Brightness + shift / _kb);
                _d.Set(Brightness, Contrast); _over = _under = _frames = 0; _phaseStart = now; return;
            }
            Done = true; Ok = true; Progress = 1;
            bool same = Brightness == _b0 && Contrast == _c0;
            Message = (same ? "The device's normal settings suit this tape." : "New settings are in use, with room to spare for brighter or darker scenes.")
                + (_over > _frames / 10 ? " Some highlights are still too bright; the tape itself may be overexposed." : "") + (_under > _frames / 10 ? " Some shadows are still very dark." : "")
                + (_seenHi < 170 ? " This part of the tape was dark. For a surer result, try a bright scene too." : "");
        }

        // Fits: picture = normal picture * (1 - a * steps) + o * steps, for contrast lowered by "steps".
        bool Solve()
        {
            List<double> kb = new List<double>(), al = new List<double>(), be = new List<double>();
            for (int s = 1; s < 13; s += 2)
            {
                double[] x = Mid(_slots[s]), p = Mid(_slots[s - 1]), n = Mid(_slots[s + 1]); if (x == null || p == null || n == null) continue;
                if (Math.Abs(p[1] - n[1]) > 12 || Math.Abs(p[2] - n[2]) > 16) continue; // the scene changed: not comparable
                double b0 = (p[0] + n[0]) / 2, b1 = (p[1] + n[1]) / 2, b2 = (p[2] + n[2]) / 2;
                if (s % 4 == 1) kb.Add((x[1] - b1) / _db);
                else if (b2 - b0 > 25) { double k = (x[2] - x[0]) / (b2 - b0); al.Add(k); be.Add((x[0] + x[1] + x[2]) / 3 - k * (b0 + b1 + b2) / 3); }
            }
            if (kb.Count == 0 || al.Count == 0) { Fail("The picture changed too much, or was too even, to learn from. Play a calmer part of the tape and try again."); return false; }
            _kb = Median(kb); _a = (1 - Median(al)) / -_dc; _o = Median(be) / -_dc;
            if (_kb < 0.02 || _a <= 0.0002) { Fail("This device did not react to its brightness and contrast controls, so nothing was changed."); return false; }
            int c = _d.Contrast.Fit(_c0 - 0.2 / _a), steps = _c0 - c; double g = 1 - _a * steps, off = _o * steps;
            int b = _d.Brightness.Fit(_b0 + (126 - (126 * g + off)) / _kb);
            _openA = g; _openO = off + (b - _b0) * _kb; _d.Set(b, c); return true;
        }
        static double[] Mid(List<double[]> l)
        { if (l.Count == 0) return null; double[] r = new double[3]; for (int i = 0; i < 3; i++) { List<double> v = new List<double>(); foreach (double[] x in l) v.Add(x[i]); r[i] = Median(v); } return r; }

        void Recommend()
        {
            _lo.Sort(); _hi.Sort();
            _seenLo = (_lo[_lo.Count / 50] - _openO) / _openA; _seenHi = (_hi[_hi.Count - 1 - _hi.Count / 50] - _openO) / _openA;
            // Allow for ordinary black and white even if this part of the tape showed neither.
            double lo = Math.Min(_seenLo, DarkGoal), hi = Math.Max(_seenHi, BrightGoal), g = Math.Max(0.7, Math.Min(1, (BrightGoal - DarkGoal) / (hi - lo)));
            int step = Math.Max(1, _d.Contrast.Step); Contrast = _c0; if (g < 0.995) Contrast = _d.Contrast.Fit(_c0 - Math.Ceiling((1 - g) / _a / step) * step);
            int n = _c0 - Contrast; double real = 1 - _a * n, off = _o * n, mid = (lo + hi) / 2, want = g < 0.995 ? (DarkGoal + BrightGoal) / 2 : mid;
            Brightness = _d.Brightness.Fit(_b0 + (want - (mid * real + off)) / _kb); _d.Set(Brightness, Contrast);
        }
    }
}
