using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace EasyTapeCapture.Core
{
    public static class Par
    {
        /// <summary>Runs job(0..n-1) on several threads and waits. The first error is rethrown.</summary>
        public static void For(int n, Action<int> job)
        {
            if (n == 1) { job(0); return; } Exception err = null; int left = n; using (ManualResetEvent done = new ManualResetEvent(false))
            {
                for (int i = 0; i < n; i++) { int k = i; ThreadPool.QueueUserWorkItem(delegate { try { job(k); } catch (Exception e) { err = e; } finally { if (Interlocked.Decrement(ref left) == 0) done.Set(); } }); }
                done.WaitOne();
            }
            if (err != null) throw new InvalidOperationException(err.Message, err);
        }
    }

    /// <summary>Joins matching frames from two or three captures.</summary>
    public sealed unsafe class FrameMixer
    {
        const int W = Recorder.W, S = 7, Bands = 4; static int H { get { return Recorder.H; } } readonly byte[][] _al = { new byte[Recorder.FrameBytes], new byte[Recorder.FrameBytes] }; readonly int[][] _sad = { new int[Recorder.MaxH * (2 * S + 1)], new int[Recorder.MaxH * (2 * S + 1)] };
        readonly bool[] _use = new bool[2]; public double LastDifference;

        /// <summary>Lines up each line of b with a, sideways, because VHS lines wobble differently on every pass.</summary>
        void Align(byte[] a, byte[] b, byte[] o, int[] sad, int y0, int y1)
        {
            fixed (byte* pa = a, pb = b, po = o)
                for (int y = y0; y < y1; y++)
                {
                    int bs = int.MaxValue, bi = S; long[] v = new long[2 * S + 1];
                    for (int s = 0; s <= 2 * S; s++)
                    {
                        long t = 2L * sad[y * (2 * S + 1) + s] + (y > 1 ? sad[(y - 2) * (2 * S + 1) + s] : 0) + (y < H - 2 ? sad[(y + 2) * (2 * S + 1) + s] : 0); v[s] = t + Math.Abs(s - S) * 60; if (v[s] < bs) { bs = (int)v[s]; bi = s; }
                    }
                    double sub = 0; if (bi > 0 && bi < 2 * S) { double l = v[bi - 1], r = v[bi + 1], m = v[bi], den = Math.Max(l, r) - m; if (den > 0) sub = (l - r) / (2 * den); } // V-shaped minimum
                    int q = (int)Math.Round((bi - S + sub) * 4), whole = q >> 2, fr = q & 3; byte* d = po + y * W * 2, src = pb + y * W * 2;
                    int c0 = 0, c1 = 64, c2 = 0, c3 = 0; if (fr == 1) { c0 = -4; c1 = 55; c2 = 15; c3 = -2; } else if (fr == 2) { c0 = -4; c1 = 36; c2 = 36; c3 = -4; } else if (fr == 3) { c0 = -2; c1 = 15; c2 = 55; c3 = -4; }
                    for (int x = 0; x < W; x++)
                    {
                        int i = x + whole; if (i < 1 || i > W - 3) { int j = Math.Max(0, Math.Min(W - 1, i)); d[x * 2] = src[j * 2]; }
                        else { int t = (src[(i - 1) * 2] * c0 + src[i * 2] * c1 + src[(i + 1) * 2] * c2 + src[(i + 2) * 2] * c3 + 32) >> 6; d[x * 2] = t < 0 ? (byte)0 : t > 255 ? (byte)255 : (byte)t; }
                        int cx = Math.Max(0, Math.Min(W / 2 - 1, (x + whole) >> 1)); d[x * 2 + 1] = src[cx * 4 + 1 + (x & 1) * 2];
                    }
                }
        }
        void Measure(byte[] a, byte[] b, int[] sad, int y0, int y1)
        {
            fixed (byte* pa = a, pb = b) for (int y = y0; y < y1; y++) for (int s = -S; s <= S; s++)
                    { byte* p = pa + (y * W + 24) * 2, q = pb + (y * W + 24 + s) * 2; int t = 0; for (int x = 24; x < W - 24; x += 3, p += 6, q += 6) { int d = *p - *q; t += d < 0 ? -d : d; } sad[y * (2 * S + 1) + s + S] = t; }
        }
        static int Mid(int a, int b, int c) { return a > b ? (b > c ? b : a > c ? c : a) : (a > c ? a : b > c ? c : b); }

        /// <summary>a is the base; b and c may be null. The result goes to o. Returns how many captures were used.</summary>
        public int Mix(byte[] a, byte[] b, byte[] c, byte[] o)
        {
            byte[][] x = { b, c }; double worst = 0;
            for (int k = 0; k < 2; k++)
            {
                _use[k] = x[k] != null; if (!_use[k]) continue; int kk = k; Par.For(Bands, delegate (int i) { Measure(a, x[kk], _sad[kk], i * H / Bands, (i + 1) * H / Bands); });
                Par.For(Bands, delegate (int i) { Align(a, x[kk], _al[kk], _sad[kk], i * H / Bands, (i + 1) * H / Bands); });
                long s = 0; int n = 0; for (int y = 24; y < H - 40; y += 4) for (int p = (y * W + 40) * 2; p < (y * W + 680) * 2; p += 8) { s += Math.Abs(a[p] - _al[k][p]); n++; }
                double diff = (double)s / n; worst = Math.Max(worst, diff); if (diff > 22) _use[k] = false; // not the same picture after all: leave it out
            }
            LastDifference = worst; int limit = (int)(10 + Math.Min(12, worst) * 2);
            if (!_use[0] && !_use[1]) { Buffer.BlockCopy(a, 0, o, 0, a.Length); return 1; }
            if (_use[0] && _use[1]) { Par.For(Bands, delegate (int i) { Three(a, _al[0], _al[1], o, limit, i * H / Bands * W * 2, (i + 1) * H / Bands * W * 2); }); return 3; }
            byte[] only = _use[0] ? _al[0] : _al[1]; Par.For(Bands, delegate (int i) { Two(a, only, o, limit, i * H / Bands, (i + 1) * H / Bands); }); return 2;
        }
        static void Three(byte[] a, byte[] b, byte[] c, byte[] o, int limit, int from, int to)
        {
            for (int i = from; i < to; i++)
            {
                int x = a[i], y = b[i], z = c[i], max = Math.Max(x, Math.Max(y, z)), min = Math.Min(x, Math.Min(y, z));
                if (max - min <= limit) o[i] = (byte)((x + y + z + 1) / 3); else { int m = Mid(x, y, z); o[i] = (byte)(max - m < m - min ? (max + m + 1) / 2 : (min + m + 1) / 2); } // outvote the odd one
            }
        }
        static void Two(byte[] a, byte[] b, byte[] o, int limit, int y0, int y1)
        {
            const int L = W * 2; for (int y = y0; y < y1; y++) for (int i = y * L, e = i + L; i < e; i++)
                {
                    int x = a[i], z = b[i]; if (Math.Abs(x - z) <= limit || y < 2 || y >= H - 2) { o[i] = (byte)((x + z + 1) / 2); continue; }
                    // They disagree, so one has a glitch: keep the one that fits the lines above and below.
                    int near = (Mid(a[i - 2 * L], b[i - 2 * L], a[i + 2 * L]) + Mid(b[i - 2 * L], b[i + 2 * L], a[i + 2 * L]) + 1) / 2; o[i] = (byte)(Math.Abs(x - near) <= Math.Abs(z - near) ? x : z);
                }
        }
    }

    public sealed class CombineResult { public string Path, Report; public int Frames, Missing, Repaired, Mixed; public string Verdict; public List<string> Notes = new List<string>(); }

    public sealed class Combiner
    {
        public Action<double, string> Progress; public volatile bool Cancel; public bool RepairOnly; public volatile bool Pause;
        void Hold() { while (Pause && !Cancel) Thread.Sleep(100); }
        void Say(double p, string s) { if (Cancel) throw new OperationCanceledException(); if (Progress != null) Progress(p, s); }
        static string Short(string p) { return System.IO.Path.GetFileName(p); }

        public CombineResult Run(string[] files, string output)
        {
            Hold(); if (Cancel) throw new OperationCanceledException(); int n = files.Length; AviReader[] r = new AviReader[n]; CombineResult res = new CombineResult(); res.Path = output;
            try
            {
                for (int i = 0; i < n; i++) try { r[i] = new AviReader(files[i], i == 0); } catch (InvalidDataException e) { throw new InvalidDataException(Short(files[i]) + ": " + e.Message); }
                Prints[] p = new Prints[n]; int total = 0, done = 0; foreach (AviReader x in r) total += x.Frames; int running = n; Exception err = null; object gate = new object();
                for (int i = 0; i < n; i++)
                {
                    int k = i; Thread t = new Thread(delegate ()
                    {
                        try { Prints q = new Prints(r[k].Frames); byte[] f = new byte[Recorder.FrameBytes]; for (int j = 0; j < q.Frames && !Cancel; j++) { Hold(); r[k].ReadFrame(j, f); q.Set(j, f); Interlocked.Increment(ref done); } p[k] = q; }
                        catch (Exception e) { err = e; } lock (gate) { running--; Monitor.Pulse(gate); }
                    }); t.IsBackground = true; t.Start();
                }
                lock (gate) while (running > 0) { Monitor.Wait(gate, 250); if (Progress != null && !Cancel) Progress(0.4 * done / total, "Looking at every frame..."); }
                Say(0.4, "Finding the same moments in each capture..."); if (err != null) throw new InvalidOperationException(err.Message, err);

                // The base gives the timeline and the sound: take the capture with the most real, non-blank frames.
                int b = 0; int[] real = new int[n]; for (int i = 0; i < n; i++) { for (int j = 0; j < p[i].Frames; j++) if (p[i].Real(j)) real[i]++; if (real[i] > real[b]) b = i; }
                List<int> others = new List<int>(); List<int[]> maps = new List<int[]>(), fixes = new List<int[]>(); List<byte[]> luts = new List<byte[]>(); res.Notes.Add("Timeline and sound: " + Short(files[b]));
                for (int i = 0; i < n; i++)
                {
                    if (i == b) continue; int[] m = Matcher.Match(p[b], p[i]); Say(0.42, "Finding the same moments in each capture...");
                    if (m == null) { res.Notes.Add(Short(files[i]) + ": left out. It does not seem to show the same tape."); continue; }
                    others.Add(i); maps.Add(m); fixes.Add(Matcher.Repairs(p[b], p[i], m)); double off; luts.Add(Levels(p[b], p[i], m, out off));
                    int half = m[m.Length / 2]; if (half >= 0) { double sec = (half - m.Length / 2) / Recorder.Fps; res.Notes.Add(string.Format(CultureInfo.InvariantCulture, "{0}: the tape begins {1:0.0} seconds {2} in this file. Brightness difference corrected: {3:0}.", Short(files[i]), Math.Abs(sec), sec >= 0 ? "later" : "earlier", off)); }
                }
                if (others.Count == 0) throw new InvalidDataException("These captures do not seem to show the same tape, so nothing was combined.");
                Mix(r, p[b], b, others, maps, fixes, luts, p, output, res); return res;
            }
            finally { foreach (AviReader x in r) if (x != null) x.Dispose(); }
        }

        // Table that gives another capture the same brightness and contrast as the base.
        static byte[] Levels(Prints a, Prints b, int[] m, out double shift)
        {
            List<double> g = new List<double>(), o = new List<double>(); int step = Math.Max(1, a.Frames / 5000);
            for (int i = 0; i < a.Frames; i += step) { int j = m[i]; if (j < 0 || a.Flat[i] || b.Flat[j] || a.Copy[i] || b.Copy[j] || a.Std[i] < 8 || Prints.Distance(a, i, b, j) > 250) continue; g.Add(a.Std[i] / b.Std[j]); }
            double gain = 1; if (g.Count > 10) { g.Sort(); gain = Math.Max(0.6, Math.Min(1.6, g[g.Count / 2])); }
            for (int i = 0; i < a.Frames; i += step) { int j = m[i]; if (j >= 0 && !a.Flat[i] && !b.Flat[j] && !b.Copy[j] && !a.Copy[i] && Prints.Distance(a, i, b, j) <= 250) o.Add(a.Mean[i] - gain * b.Mean[j]); }
            o.Sort(); double off = o.Count > 10 ? o[o.Count / 2] : 0; byte[] t = new byte[256]; for (int i = 0; i < 256; i++) t[i] = (byte)Math.Max(1, Math.Min(254, Math.Round(i * gain + off))); shift = Math.Abs(128 * gain + off - 128); return t;
        }
        static void Apply(byte[] f, byte[] t) { for (int i = 0; i < f.Length; i += 2) f[i] = t[f[i]]; }

        void Mix(AviReader[] r, Prints pa, int b, List<int> others, List<int[]> maps, List<int[]> fixes, List<byte[]> luts, Prints[] p, string output, CombineResult res)
        {
            AviReader ra = r[b]; HuffYuvEncoder enc = new HuffYuvEncoder(Recorder.W, Recorder.H); byte[] buf = new byte[enc.MaxFrameBytes], o = new byte[Recorder.FrameBytes]; byte[][] f = { new byte[Recorder.FrameBytes], new byte[Recorder.FrameBytes], new byte[Recorder.FrameBytes] };
            FrameMixer mix = new FrameMixer(); int frames = ra.Frames, align = Math.Max(1, ra.Channels * 2); StringBuilder csv = new StringBuilder("Time in file,Frame number (from 0),What was done,Taken from\r\n"); res.Frames = frames; List<int> marks = new List<int>(), left = new List<int>(); bool complete = false;
            string names = ""; foreach (AviReader x in r) names += (names == "" ? "" : ", ") + Short(x.Path);
            try
            {
                using (AviWriter w = new AviWriter(output, Recorder.W, Recorder.H, Recorder.Rate, Recorder.Scale, enc.ExtraData, ra.AudioRate, Math.Max(1, ra.Channels), "INAM", System.IO.Path.GetFileNameWithoutExtension(output), "ISFT", "VCG Capture 0.10.2", "ICMT", "Combined from: " + names))
                {
                    int ac = 0; long sent = 0; System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew(); int checkpoint = 0;
                    for (int i = 0; i < frames; i++)
                    {
                        if (Pause) { clock.Stop(); Hold(); clock.Start(); }
                        List<int> src = new List<int>(), idx = new List<int>(); bool copy = pa.Copy[i] && !pa.Flat[i]; if (copy) res.Missing++;
                        for (int k = 0; k < others.Count; k++) { int j = copy ? fixes[k][i] : RepairOnly || pa.Flat[i] ? -1 : maps[k][i]; if (j >= 0 && (copy || !p[others[k]].Copy[j] && !p[others[k]].Flat[j])) { src.Add(k); idx.Add(j); } }
                        int ii = i; Par.For(src.Count + 1, delegate (int t)
                        { if (t == src.Count) { if (!copy || src.Count == 0) ra.ReadFrame(ii, f[2]); } else { r[others[src[t]]].ReadFrame(idx[t], f[t]); Apply(f[t], luts[src[t]]); } });
                        byte[] outp = f[2];
                        if (copy && src.Count > 0)
                        {
                            res.Repaired++; marks.Add(i); if (src.Count == 1 || RepairOnly) outp = f[0]; else { mix.Mix(f[0], f[1], null, o); outp = o; }
                            csv.Append(Report.Clock(i / Recorder.Fps)).Append(',').Append(i).Append(",Real frame restored,\"").Append(Short(r[others[src[0]]].Path)).Append("\"\r\n");
                        }
                        else if (copy) { left.Add(i); csv.Append(Report.Clock(i / Recorder.Fps)).Append(',').Append(i).Append(",Still a repeated frame,\r\n"); }
                        else if (src.Count > 0) { if (mix.Mix(f[2], f[0], src.Count > 1 ? f[1] : null, o) > 1) res.Mixed++; outp = o; }
                        w.WriteVideo(buf, enc.Encode(outp, buf));
                        while (ac < ra.AudioChunks && sent <= (long)((i + 1) / Recorder.Fps * ra.AudioRate)) { byte[] a = ra.ReadAudio(ac++); w.WriteAudio(a, 0, a.Length); sent += a.Length / align; }
                        if (i % 15 == 0) { double fps = (i + 1) / Math.Max(0.1, clock.Elapsed.TotalSeconds); Say(0.45 + 0.55 * i / frames, string.Format("Combining... about {0:0} min left", Math.Ceiling((frames - i) / fps / 60))); }
                        if (++checkpoint == 3000) { checkpoint = 0; w.Checkpoint(); }
                    }
                    while (ac < ra.AudioChunks) { byte[] a = ra.ReadAudio(ac++); w.WriteAudio(a, 0, a.Length); }
                }
                complete = true;
            }
            finally { if (!complete) try { File.Delete(output); } catch (IOException) { } } // only the unfinished file created above
            string stem = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(output), System.IO.Path.GetFileNameWithoutExtension(output)); File.WriteAllText(stem + "_frames.csv", csv.ToString(), new UTF8Encoding(true));
            res.Verdict = (res.Missing == 0 ? "The best capture had no missing frames." : res.Repaired + " of " + res.Missing + " missing frames were restored with the real ones.") + (RepairOnly ? "" : string.Format(CultureInfo.InvariantCulture, " {0:0}% of frames were cleaned using more than one capture.", 100.0 * res.Mixed / Math.Max(1, frames - res.Missing)));
            res.Report = stem + "_report.html"; WriteReport(res, marks, left);
        }
        static void WriteReport(CombineResult r, List<int> marks, List<int> left)
        {
            CultureInfo c = CultureInfo.InvariantCulture; StringBuilder h = new StringBuilder("<!DOCTYPE html><html lang=en><meta charset=utf-8><title>Combined capture</title><style>body{font:15px 'Segoe UI',Arial,sans-serif;color:#1c2430;max-width:900px;margin:32px auto;padding:0 20px}.v{color:#fff;background:#1a7f4b;padding:14px 18px;font-size:17px;border-radius:6px}li{margin:6px 0}small{color:#5b6675}</style><h1>Combined capture</h1><small>");
            h.Append(Report.Html(Short(r.Path))).Append("</small><p class=v>").Append(Report.Html(r.Verdict)).Append("</p><ul>"); foreach (string s in r.Notes) h.Append("<li>").Append(Report.Html(s)).Append("</li>");
            h.Append("</ul><h2>Where frames were restored</h2><svg viewBox='0 0 900 40' width=100%><rect y=14 width=900 height=12 fill=#dde2e8 />"); int k = 0;
            foreach (int m in marks) if (k++ < 3000) h.AppendFormat(c, "<rect x={0:0.0} y=4 width=2 height=32 fill=#1a7f4b />", Math.Min(898, 900.0 * m / r.Frames)); foreach (int m in left) if (k++ < 6000) h.AppendFormat(c, "<rect x={0:0.0} y=4 width=2 height=32 fill=#b42318 />", Math.Min(898, 900.0 * m / r.Frames));
            h.Append("</svg><small>Green: restored. Red: missing from every capture, so still a repeated frame. The CSV file lists each one.</small></html>"); File.WriteAllText(r.Report, h.ToString(), new UTF8Encoding(true));
        }
    }
}
