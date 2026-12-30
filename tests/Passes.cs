using System; using System.Collections.Generic; using System.IO; using System.Threading; using EasyTapeCapture.Core;
/// <summary>One pretend tape, played three times. Every pass has its own noise, wobble, glitches, losses, levels and blank start.</summary>
static class Passes
{
    const int Tape = 700, W = 720; static int H { get { return Recorder.H; } }
    sealed class Pass { public int Lead, Seed; public bool Snow; public double Gain, Off; public List<int> Lost = new List<int>(); public int Drift, Skip; public int[] Truth; }
    static Pass[] All()
    {
        Pass a = new Pass(), b = new Pass(), c = new Pass(); a.Lead = 45; a.Seed = 1; a.Gain = 1; b.Lead = 160; b.Snow = true; b.Seed = 2; b.Gain = 0.9; b.Off = 14; c.Lead = 7; c.Seed = 3; c.Gain = 1.04; c.Off = -5;
        foreach (int i in new int[] { 60, 61, 62, 150, 233, 390, 391, 520, 640 }) a.Lost.Add(i); foreach (int i in new int[] { 33, 100, 151, 300, 301, 302, 303, 390, 455, 600, 601, 666 }) b.Lost.Add(i); foreach (int i in new int[] { 90, 91, 200, 201, 202, 203, 204, 390, 410, 500, 560, 561, 562, 680 }) c.Lost.Add(i);
        a.Drift = 350; b.Skip = 270; c.Drift = 480; b.Drift = 580; // one clock-drift copy or skipped frame each
        foreach (Pass p in new Pass[] { a, b, c })
        { // Truth: tape frame shown in each file frame; -1 blank; -2-n an inserted copy standing in for tape frame n; -99999 an extra copy
            List<int> t = new List<int>(); for (int i = 0; i < p.Lead; i++) t.Add(-1);
            for (int i = 0; i < Tape; i++) { if (i == p.Skip && p.Skip > 0) continue; t.Add(p.Lost.Contains(i) ? -2 - i : i); if (i == p.Drift) t.Add(-99999); } p.Truth = t.ToArray();
        }
        return new Pass[] { a, b, c };
    }
    static double Hash(int n) { n = (n << 13) ^ n; return ((n * (n * n * 15731 + 789221) + 1376312589) & 0x7fffffff) / 2147483648.0; }
    /// <summary>Clean picture of tape frame n, each line pushed sideways by jit[y].</summary>
    static void Clean(int n, double[] jit, byte[] f)
    {
        int sc = n / 88, k = sc * 977; double move = sc == 3 ? 0 : (n % 88) * (1 + Hash(k) * 3), f1 = 14 + Hash(k + 1) * 50, f2 = 9 + Hash(k + 2) * 40, f3 = 3 + Hash(k + 3) * 4, amp = 35 + 25 * Hash(k + 4), baseY = 90 + 50 * Hash(k + 5); bool dark = sc == 5 && n % 88 < 40;
        for (int y = 0; y < H; y++)
        {
            double cy = Math.Cos((y + move * 0.5) / f2), ph = y / f1; int p = y * W * 2; int bx = (int)(move * 3) % 500 + 80; bool row = y > 140 && y < 300;
            for (int x = 0; x < W; x += 2, p += 4)
            {
                for (int q = 0; q < 2; q++) { double X = x + q - jit[y]; double v = dark ? 18 : baseY + amp * Math.Sin((X + move) / f1 + ph) * cy + 14 * Math.Sin(X / f3) ; if (!dark && row && X > bx && X < bx + 90) v = 205; f[p + q * 2] = (byte)Math.Max(1, Math.Min(254, v)); }
                f[p + 1] = dark ? (byte)128 : (byte)(128 + 30 * cy); f[p + 3] = dark ? (byte)128 : (byte)(128 + 25 * Math.Sin((x - jit[y] + move) / 60));
            }
        }
    }
    static double[] Wobble(int seed, int frame) { Random r = new Random((seed * 1009 + frame) * 7368787 % 2000000011); double[] j = new double[H]; double v = 0; for (int y = 0; y < H; y += 2) { v = v * 0.93 + (r.NextDouble() - 0.5) * 1.1; j[y] = v; if (y + 1 < H) j[y + 1] = v + (r.NextDouble() - 0.5) * 0.4; } return j; }
    static double[] _gauss;
    static void Render(Pass p, int frame, int t, byte[] f)
    {
        Random r = new Random((p.Seed * 7919 + frame) * 104729 % 2000000011); int g = r.Next(_gauss.Length);
        if (t == -1) { for (int i = 0; i < f.Length; i += 2) { f[i] = p.Snow ? (byte)r.Next(20, 230) : (byte)(17 + r.Next(3)); f[i + 1] = 128; } return; }
        Clean(t, Wobble(p.Seed, frame), f);
        for (int i = 0; i < f.Length; i++) { double v = (i & 1) == 0 ? f[i] * p.Gain + p.Off : f[i]; v += _gauss[(g + i * 7) % _gauss.Length] * 5; f[i] = (byte)Math.Max(1, Math.Min(254, v)); }
        for (int d = r.Next(6); d > 0; d--) { int y = r.Next(H - 10), x = r.Next(W - 260), n = r.Next(40, 250); for (int k = 0; k < n; k++) f[(y * W + x + k) * 2] = 235; } // white streaks: tape dropouts
    }
    public static void Make(string dir)
    {
        Random r = new Random(9); _gauss = new double[65521]; for (int i = 0; i < _gauss.Length; i++) _gauss[i] = Math.Sqrt(-2 * Math.Log(1 - r.NextDouble())) * Math.Cos(6.2831853 * r.NextDouble());
        Pass[] all = All(); Par.For(3, delegate (int k)
        {
            Pass p = all[k]; HuffYuvEncoder e = new HuffYuvEncoder(W, H); byte[] o = new byte[e.MaxFrameBytes], f = new byte[Recorder.FrameBytes]; string path = Path.Combine(dir, "pass" + (k + 1) + ".avi"); File.Delete(path); int len = 0;
            using (AviWriter w = new AviWriter(path, W, H, Recorder.Rate, Recorder.Scale, e.ExtraData, 48000, 2, "INAM", "Pass " + (k + 1), "ICMT", "Levels: test"))
                for (int i = 0; i < p.Truth.Length; i++) { if (p.Truth[i] >= -1) { Render(p, i, p.Truth[i], f); len = e.Encode(f, o); } w.WriteVideo(o, len); byte[] s = new byte[1602 * 4]; s[0] = (byte)(k + 1); w.WriteAudio(s, 0, s.Length); if (i % 300 == 299) w.Checkpoint(); }
        });
    }
    static double Psnr(byte[] a, byte[] b) { double s = 0; int n = 0; for (int y = 8; y < H - 8; y++) for (int x = 16; x < W - 16; x++) { int d = a[(y * W + x) * 2] - b[(y * W + x) * 2]; s += d * d; n++; } return 10 * Math.Log10(65025 / Math.Max(0.01, s / n)); }
    /// <summary>Frame-by-frame matching on the full pictures, for every pair of passes, and how noisy the fingerprints are.</summary>
    public static void Pairs(string dir)
    {
        Pass[] all = All(); Prints[] p = new Prints[3]; Par.For(3, delegate (int k) { using (AviReader r = new AviReader(Path.Combine(dir, "pass" + (k + 1) + ".avi"))) { Prints q = new Prints(r.Frames); byte[] f = new byte[Recorder.FrameBytes]; for (int i = 0; i < q.Frames; i++) { r.ReadFrame(i, f); q.Set(i, f); } p[k] = q; } });
        for (int a = 0; a < 3; a++) for (int b = 0; b < 3; b++) if (a != b)
                {
                    int[] m = Matcher.Match(p[a], p[b]); int good = 0, bad = 0; List<int> noise = new List<int>(); if (m != null) for (int i = 0; i < m.Length; i++)
                        { int t = all[a].Truth[i]; if (t < 0 || t / 88 == 3 || t >= 440 && t <= 480 /* pure black: every frame is the same */ || p[a].Flat[i] || m[i] < 0) continue; int o = all[b].Truth[m[i]]; if (o == t || o == -2 - t) { good++; if (o == t) noise.Add(Prints.Distance(p[a], i, p[b], m[i])); } else { bad++; Console.Write(" " + t + ">" + o); } }
                    noise.Sort(); Tests.Check("full pictures, pass " + (a + 1) + " to " + (b + 1), m != null && good > 400 && bad <= 2, good + " right, " + bad + " off, fingerprint noise " + (noise.Count == 0 ? 0 : noise[noise.Count / 2]));
                }
    }
    /// <summary>Matching alone, on an hour of fingerprints, and on two different tapes.</summary>
    public static void Long()
    {
        const int N = 108000; System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew(); Prints[] p = new Prints[3]; int[][] truth = new int[3][]; Prints q0 = null;
        Par.For(3, delegate (int k)
        { // k = 0 and 1 are the same tape with 9 s and 5 min of blank first; 2 is another tape
            int lead = k == 1 ? 9000 : 270; Random r = new Random(k + 50); List<int> t = new List<int>(); for (int i = 0; i < lead; i++) t.Add(-1); for (int i = 0; t.Count < N; i++) { double u = r.NextDouble(); if (u < 0.002) t.Add(-2 - i); else if (u < 0.0025) { } else t.Add(i); }
            Prints q = new Prints(N); double[] ph = new double[Prints.N], sp = new double[Prints.N]; int scene = -1;
            for (int i = 0; i < N; i++)
            {
                if (t[i] == -1) { q.Flat[i] = true; continue; } if (t[i] < -1) { q.Copy[i] = true; q.Flat[i] = q.Flat[i - 1]; Array.Copy(q.Data, (i - 1) * Prints.N, q.Data, i * Prints.N, Prints.N); continue; }
                int s = t[i] / 150; if (s != scene) { scene = s; Random z = new Random(s * 31 + (k == 2 ? 7777777 : 0)); double speed = s % 5 == 0 ? 0 : 0.004 + z.NextDouble() * 0.05; for (int c = 0; c < Prints.N; c++) { ph[c] = z.NextDouble() * 6.28; sp[c] = speed * (0.5 + z.NextDouble()); } }
                for (int c = 0; c < Prints.N; c++) q.Data[i * Prints.N + c] = (short)(1300 * Math.Sin(ph[c] + (t[i] % 150) * sp[c]) + r.Next(-60, 60));
            }
            p[k] = q; truth[k] = t.ToArray();
        });
        double make = w.Elapsed.TotalSeconds; w.Reset(); w.Start(); int[] m = Matcher.Match(p[0], p[1]); double sec = w.Elapsed.TotalSeconds; int good = 0, bad = 0, slow = 0;
        if (m != null) for (int i = 0; i < N; i++) { int t = truth[0][i]; if (t < 0 || t / 150 % 5 == 0 || m[i] < 0) continue; int o = truth[1][m[i]]; if (o == t || o == -2 - t) good++; else if (o >= 0) { if (new Random(t / 150 * 31).NextDouble() < 0.12) slow++; else bad++; } } // still scenes cannot be judged
        Tests.Check("one hour, blank starts 9 s and 5 min", m != null && good > 60000 && bad < good / 100 /* one-frame doubt beside a loss, where motion is below the noise */, string.Format("{0} frames right, {1} off, {3} off in nearly still scenes, matched in {2:0} s", good, bad, sec, slow));
        int[] rep = m == null ? new int[N] : Matcher.Repairs(p[0], p[1], m); int ok = 0, no = 0; for (int i = 0; i < N; i++) if (rep[i] >= 0 && truth[0][i] < -1 && (-2 - truth[0][i]) / 150 % 5 != 0) { if (truth[1][rep[i]] == -2 - truth[0][i]) ok++; else no++; }
        Tests.Check("repairs over one hour", ok > 100 && no <= ok / 50, ok + " right, " + no + " wrong"); Tests.Check("different tapes are refused", Matcher.Match(p[0], p[2]) == null, "");
    }
    public static void Judge(string dir, string which)
    {
        Pass[] all = All(); List<string> files = new List<string>(); foreach (char c in which) if (c != 'r') files.Add(Path.Combine(dir, "pass" + c + ".avi")); string outp = Path.Combine(dir, "out" + which + ".avi"); File.Delete(outp);
        System.Diagnostics.Stopwatch w = System.Diagnostics.Stopwatch.StartNew(); Combiner m = new Combiner(); m.RepairOnly = which.EndsWith("r"); CombineResult r = m.Run(files.ToArray(), outp); double sec = w.Elapsed.TotalSeconds;
        foreach (string s in r.Notes) Console.WriteLine("   " + s); Console.WriteLine("   " + r.Verdict + string.Format("  ({0:0} frames/s)", r.Frames / sec));
        // which pass became the base?
        int b = -1; for (int i = 0; i < 3; i++) if (r.Notes[0].Contains("pass" + (i + 1))) b = i; Pass a = all[b];
        int possible = 0, right = 0, wrong = 0, dmg = 0; double before = 0, after = 0, worst = 99; int n = 0; byte[] src = new byte[Recorder.FrameBytes], res = new byte[Recorder.FrameBytes], tru = new byte[Recorder.FrameBytes]; double[] still = new double[H];
        using (AviReader ra = new AviReader(files[which.IndexOf((char)('1' + b))])) using (AviReader ro = new AviReader(outp))
        {
            Tests.Check("length and sound kept", ro.Frames == ra.Frames && ro.AudioChunks == ra.AudioChunks && ro.ReadAudio(5)[0] == b + 1, ro.Frames + " frames");
            for (int i = 0; i < a.Truth.Length; i++)
            {
                int t = a.Truth[i];
                if (t <= -2 && t > -99999)
                {
                    int tape = -2 - t; bool can = false; foreach (string f in files) { int k = f[f.Length - 5] - '1'; if (k != b && !all[k].Lost.Contains(tape) && all[k].Skip != tape) can = true; } if (!can || tape / 88 == 5 && tape % 88 < 40) continue; /* that scene is pure black */ possible++;
                    ro.ReadFrame(i, res); int best = -1; double bp = 0; for (int q = tape - 3; q <= tape + 3; q++) { Clean(q, still, tru); double d = Psnr(res, tru); if (d > bp) { bp = d; best = q; } } if (best == tape || tape / 88 == 3) right++; else wrong++;
                }
                else if (t >= 0 && (i % 23 == 0 || t > 435 && t < 445))
                {
                    Clean(t, Wobble(a.Seed, i), tru); for (int q = 0; q < tru.Length; q += 2) tru[q] = (byte)Math.Max(1, Math.Min(254, tru[q] * a.Gain + a.Off)); ra.ReadFrame(i, src); ro.ReadFrame(i, res);
                    double x = Psnr(src, tru), y = Psnr(res, tru); before += x; after += y; n++; if (y < x - 0.1) dmg++; if (y - x < worst) worst = y - x;
                }
            }
        }
        Tests.Check("restored frames are the right ones", right == possible && wrong == 0, right + " of " + possible + " possible");
        Tests.Check("picture against the truth", m.RepairOnly ? Math.Abs(after - before) < 0.01 : after > before + n && dmg == 0, string.Format("before {0:0.0} dB, after {1:0.0} dB; frames made worse {2} of {3}; least gain {4:0.0} dB", before / n, after / n, dmg, n, worst));
    }
}
