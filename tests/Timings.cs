using System; using System.Collections.Generic; using EasyTapeCapture.Core;
/// <summary>The Advanced timing choices: what the page promises is checked against what the engine does.</summary>
static class TimingTests
{
    public static void Golden(string unused) { global::Golden.Run(delegate (IFrameSink s, int r) { return new SyncEngine(s, Timing.Basic(), Recorder.Fps, r, 2, -80); }); }
    const int SR = 2400, PK = 96;
    sealed class Sink : IFrameSink
    {
        public List<int> Ids = new List<int>(), Heard = new List<int>(); // sound samples hold the time they were heard, in 0.1 ms
        public void Video(byte[] d, int c) { for (int i = 0; i < c; i++) Ids.Add(BitConverter.ToInt32(d, 0)); }
        public void Audio(byte[] p, int o, int l) { for (int i = 0; i < l; i += 4) Heard.Add(BitConverter.ToInt32(p, o + i)); }
        public void Release(VideoFrame f) { }
    }
    public sealed class Result { public SyncEngine E; public double End, Mid, Worst; public int Copies, Frames; public List<double> Off = new List<double>(); }
    /// <param name="lost">Frames missing at 60 s; below zero means extra frames.</param>
    /// <param name="part">Timing jump at 60 s, in frames, with nothing missing.</param>
    public static Result Play(Timing t, double seconds, double tape, double snd, int lost, double part, int every)
    {
        Sink s = new Sink(); SyncEngine e = new SyncEngine(s, t, Recorder.Fps, SR, 2, 0); Random r = new Random(3); List<double> key = new List<double>(); List<object> val = new List<object>(); List<double> when = new List<double>();
        double fd = 1 / Recorder.Fps / (1 + tape), sr = SR * (1 + snd), c = 10, end = 10 + seconds; bool hit = false; int sinceHit = 0;
        for (int i = 0; c < end; i++)
        {
            if (c >= 70 && !hit || hit && every > 0 && ++sinceHit % every == 0) { hit = true; if (lost > 0) c += lost * fd; c += part * fd; if (lost < 0) for (int k = 0; k < -lost; k++) AddV(key, val, when, c - fd + (k + 1) * 0.004, r); }
            AddV(key, val, when, c, r); c += fd;
        }
        long n = 0; double end2 = c;
        for (double a = 9.7; a < end2; a = 9.7 + n / sr) { byte[] b = new byte[PK * 4]; for (int i = 0; i < PK; i++) BitConverter.GetBytes((int)((a + i / sr) * 10000)).CopyTo(b, i * 4); key.Add(a + 0.04); val.Add(new object[] { b, a + r.NextDouble() * 0.003 }); n += PK; }
        double[] ks = key.ToArray(); object[] vs = val.ToArray(); Array.Sort(ks, vs); foreach (object o in vs) { VideoFrame f = o as VideoFrame; if (f != null) e.AddVideo(f); else { object[] p = (object[])o; e.AddAudio((byte[])p[0], PK * 4, (double)p[1]); } } e.Finish();
        Result q = new Result(); q.E = e; q.Frames = s.Ids.Count; int prev = -1;
        for (int i = 0; i < s.Ids.Count; i++)
        {
            bool copy = s.Ids[i] == prev; prev = s.Ids[i]; if (copy) { q.Copies++; q.Off.Add(double.NaN); continue; } int at = (int)Math.Round(i / Recorder.Fps * SR); if (at >= s.Heard.Count || s.Heard[at] == 0) { q.Off.Add(double.NaN); continue; }
            double d = (when[s.Ids[i]] - s.Heard[at] / 10000.0) * 1000; q.Off.Add(d); if (Math.Abs(d) > Math.Abs(q.Worst)) q.Worst = d; // above zero: the picture is ahead in time
        }
        q.End = Near(q.Off, q.Off.Count - 120); q.Mid = Near(q.Off, (int)(63 * Recorder.Fps)); return q;
    }
    static double Near(List<double> l, int at) { List<double> v = new List<double>(); for (int i = Math.Max(0, at - 60); i < Math.Min(l.Count, at + 60); i++) if (!double.IsNaN(l[i])) v.Add(l[i]); v.Sort(); return v.Count == 0 ? double.NaN : v[v.Count / 2]; }
    static void AddV(List<double> key, List<object> val, List<double> when, double c, Random r) { VideoFrame f = new VideoFrame(); f.Data = BitConverter.GetBytes(when.Count); f.Time = c + r.NextDouble() * 0.003; when.Add(c); key.Add(c + 0.02); val.Add(f); }
    static string Find(List<Timing.Line> l, string n) { foreach (Timing.Line x in l) if (x.Name == n) return x.Text; return ""; }

    /// <summary>All 48 combinations of the choices: the promises on the page against the finished file.</summary>
    public static void All(int part)
    {
        Stretch.Nearest = true; int no = 0;
        foreach (Drift d in new Drift[] { Drift.Sound, Drift.Frames, Drift.None }) for (int m = 0; m < 16; m++)
            {
                if (no++ % 4 != part) continue; Timing t = new Timing(); t.Advanced = true; t.Drift = d; t.Follow = (m & 1) != 0; t.Repeat = (m & 2) != 0; t.LeaveOut = (m & 4) != 0; t.DeviceOwn = (m & 8) != 0; t.MaxRepeat = 10;
                Timing e = t.Effective(true); List<Timing.Line> say = t.Outcome(true); string pic = Find(say, "Picture"), snd = Find(say, "Sound"), lng = Find(say, "Long tapes"), gl = Find(say, "Tape glitches"), bad = "";
                bool both = e.Repeat && e.LeaveOut, stays = lng == "Stay in sync"; double most = 0;
                foreach (double sign in new double[] { 1, -1 })
                {   // 600 parts in a million, so six minutes stand in for a six-hour tape
                    Result q = Play(e, 420, sign * 400e-6, sign * -200e-6, 0, 0, 0); long ch = q.E.InsertedFrames + q.E.DroppedFrames; most = Math.Max(most, Math.Abs(q.End));
                    if (stays && Math.Abs(q.Worst) > 50) bad += " drift " + q.Worst.ToString("0"); if (pic.StartsWith("Every frame") && ch > 0) bad += " changed frames " + ch;
                    if (snd == "Never changed" && (q.E.SlowestSound != 1 || q.E.FastestSound != 1)) bad += " sound changed"; if (snd != "Never changed" && q.E.SlowestSound == 1 && q.E.FastestSound == 1) bad += " sound not changed";
                    if (!stays && q.E.Holds) bad += " Holds is wrong"; if (Math.Abs(q.E.CurrentOffsetMs - q.End) > 12) bad += string.Format(" says {0:0} is {1:0}", q.E.CurrentOffsetMs, q.End);
                }
                if (stays != (most < 50)) bad += " long tape off " + most.ToString("0");
                Result miss = Play(e, 120, 0, 0, 3, 0, 0), extra = Play(e, 120, 0, 0, -3, 0, 0); bool mFix = Math.Abs(miss.End) < 15, xFix = Math.Abs(extra.End) < 15, mNow = Math.Abs(miss.Mid) < 15, xNow = Math.Abs(extra.Mid) < 15; double top = Math.Max(1 - Math.Min(miss.E.FastestSound, extra.E.FastestSound), Math.Max(miss.E.SlowestSound, extra.E.SlowestSound) - 1);
                bool catches = e.Drift == Drift.Sound && e.Follow; if (mNow != e.Repeat || xNow != e.LeaveOut) bad += string.Format(" at once {0:0} {1:0}", miss.Mid, extra.Mid); if (mFix != (e.Repeat || catches) || xFix != (e.LeaveOut || catches)) bad += string.Format(" in the end {0:0} {1:0}", miss.End, extra.End);
                if (both != (gl == "Missing and extra frames are fixed and listed") || gl.Contains("catches up") != (catches && !both)) bad += " words: " + gl; if (top > 0.0101) bad += " speed " + top; if (miss.E.MissingFrames != 3) bad += " missing " + miss.E.MissingFrames;
                foreach (Result g in new Result[] { miss, extra }) if (Math.Abs(g.E.CurrentOffsetMs - g.End) > 12) bad += string.Format(" says {0:0} is {1:0}", g.E.CurrentOffsetMs, g.End);
                // A 20 second hole, and a join of 10 frames
                Result hole = Play(e, 160, 0, 0, 600, 0, 0), join = Play(e, 160, 0, 0, 10, 0, 0); bool hold = e.Repeat || catches; if ((Math.Abs(hole.End) < 25) != hold || (Math.Abs(join.End) < 25) != hold) bad += string.Format(" hole {0:0} join {1:0}", hole.End, join.End);
                Tests.Check(string.Format("{0,-6} follow {1} repeat {2} leave {3} device {4}", d, t.Follow ? 1 : 0, t.Repeat ? 1 : 0, t.LeaveOut ? 1 : 0, t.DeviceOwn ? 1 : 0), bad == "", bad == "" ? string.Format("long {0:0} ms, 3 missing {1:0} then {2:0}, 3 extra {3:0} then {4:0}, sound speed {5:0.00}%", most, miss.Mid, miss.End, extra.Mid, extra.End, top * 100) : bad);
            }
    }
    /// <summary>Real sound quality: a tone whose speed keeps changing must stay a clean tone, across packets of any size.</summary>
    public static void Tone()
    {
        foreach (double hz in new double[] { 440, 3000, 12000 })
        {
            Stretch s = new Stretch(2); Random r = new Random(1); List<short> o = new List<short>(); const int rate = 48000; int n = 0; double maxStep = 0; List<double> at = new List<double>(); double pos = 0;
            while (n < rate * 6)
            {
                int k = 1 + r.Next(3000); byte[] b = new byte[k * 4]; for (int i = 0; i < k; i++) { BitConverter.GetBytes((short)(20000 * Math.Sin(2 * Math.PI * hz * (n + i) / rate))).CopyTo(b, i * 4); BitConverter.GetBytes((short)(-9000 * Math.Sin(2 * Math.PI * hz * (n + i) / rate))).CopyTo(b, i * 4 + 2); }
                s.Ratio = 1 + 0.01 * Math.Sin(n / 30000.0); int len = s.Run(b, 0, b.Length); for (int i = 0; i < len; i += 4) { o.Add(BitConverter.ToInt16(s.Out, i)); at.Add(pos); pos += 1 / s.Ratio; if (Math.Abs(BitConverter.ToInt16(s.Out, i + 2) + 0.45 * BitConverter.ToInt16(s.Out, i)) > 2) maxStep++; } n += k;
            }
            double err = 0, sig = 0; for (int i = 100; i < o.Count - 100; i++) { double w = 20000 * Math.Sin(2 * Math.PI * hz * at[i] / rate); err += (o[i] - w) * (o[i] - w); sig += w * w; }
            double db = 10 * Math.Log10(sig / err); Tests.Check("Stretched tone " + hz + " Hz", db > 80 && maxStep == 0, string.Format("noise {0:0.0} dB below the tone, channels mixed up {1} times", db, maxStep));
        }
        System.Diagnostics.Stopwatch c = System.Diagnostics.Stopwatch.StartNew(); Stretch q = new Stretch(2); q.Ratio = 1.0001; byte[] z = new byte[48000 * 4]; for (int i = 0; i < 20; i++) q.Run(z, 0, z.Length); Tests.Check("Stretching is quick enough", c.Elapsed.TotalSeconds < 2, string.Format("{0:0.0}% of one processor core here", c.Elapsed.TotalSeconds / 20 * 100));
        Stretch same = new Stretch(1); byte[] raw = new byte[20000]; new Random(2).NextBytes(raw); int got = same.Run(raw, 0, raw.Length); int bad = 0; for (int i = 0; i < got; i++) if (raw[i] != same.Out[i]) bad++; got += same.End(); Tests.Check("Speed 1 changes nothing", bad == 0 && got == raw.Length, bad + " bytes differ, length " + got + " of " + raw.Length);
    }
    public static void Jumps()
    {
        foreach (double p in new double[] { 0.3, 0.4, -0.3, -0.45 })
        {
            Result q = Play(Timing.Basic(), 420, 0, 0, 0, p, 1800); int wrong = 0, named = 0, clocks = 0; int times = 0; List<long> want = new List<long>(); for (double f = 60 * Recorder.Fps; f < 420 * Recorder.Fps - 60; f += 1800) { want.Add((long)f); times++; }
            foreach (SyncEvent e in q.E.Events) { if (e.Kind == EventKind.TimingJump) { bool ok = false; foreach (long w in want) if (Math.Abs(e.Frame - w) < 8) ok = true; if (!ok) wrong++; if (Math.Abs(e.Milliseconds - p * 33.37) > 4) wrong++; } else if (e.Cause.StartsWith("Timing jump")) named++; else if (e.Cause.Contains("clocks")) clocks++; }
            Tests.Check("Part-frame jumps of " + p, q.E.TimingJumps == times && wrong == 0 && named > 0 && clocks == 0 && Math.Abs(q.Worst) < 45, string.Format("{0} of {1} found, {2} misplaced, {3} corrections named after them, {4} blamed on clocks, worst {5:0} ms", q.E.TimingJumps, times, wrong, named, clocks, q.Worst));
        }
        Result clean = Play(Timing.Basic(), 1800, 300e-6, 0, 0, 0, 0); int c2 = 0; foreach (SyncEvent e in clean.E.Events) if (e.Cause.Contains("clocks drifted")) c2++; Tests.Check("Plain drift is still called drift", clean.E.TimingJumps == 0 && c2 == clean.E.Events.Count && c2 > 10, c2 + " corrections, jumps " + clean.E.TimingJumps);
        Result lost = Play(Timing.Basic(), 420, 0, 0, 2, 0.35, 1800); int lostNo = 0; foreach (SyncEvent e in lost.E.Events) if (e.Kind == EventKind.Inserted) lostNo += e.Count; Tests.Check("Lost frames together with a jump", lost.E.MissingFrames >= (Recorder.H == 480 ? 12 : 10) && Math.Abs(lost.Worst) < 45, "missing " + lost.E.MissingFrames + ", inserted " + lostNo + ", jumps " + lost.E.TimingJumps + ", worst " + lost.Worst.ToString("0") + " ms");
    }
}
