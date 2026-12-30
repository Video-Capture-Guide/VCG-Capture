using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Runtime.InteropServices;
using EasyTapeCapture.Core;
static class Tests
{
    const int SR = 2400, PK = 96; static string _only; static int _no; static int _fail; public static void Check(string n, bool ok, string d) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + n + "  " + d); if (!ok) _fail++; }
    // Each simulated frame carries its true tape-frame number, so the output can be compared with the truth.
    sealed class Sink : IFrameSink
    {
        public List<int> Ids = new List<int>(); public long Samples; public List<int> AudioT = new List<int>();
        public void Video(byte[] d, int c) { for (int i = 0; i < c; i++) Ids.Add(BitConverter.ToInt32(d, 0)); }
        public void Audio(byte[] p, int o, int l) { for (int i = 0; i < l; i += 4) AudioT.Add(BitConverter.ToInt32(p, o + i)); Samples += l / 4; }
        public void Release(VideoFrame f) { }
    }
    delegate bool Lost(int frame); static double _late, _fix, _worst; static bool _quiet;
    /// <summary>A drive that stops for a while, in real time, just after recording starts. Every frame must still be in the file.</summary>
    static void Stall(string dir, double seconds, int megabytes, bool wantLoss)
    {
        RecordOptions o = new RecordOptions(); o.Path = Path.Combine(dir, "stall.avi"); File.Delete(o.Path); if (megabytes > 0) DiskStream.MaxQueued = (long)megabytes << 20; int writes = 0;
        DiskStream.BeforeWrite = delegate (long at) { if (System.Threading.Interlocked.Increment(ref writes) == 3) System.Threading.Thread.Sleep((int)(seconds * 1000)); };
        Random r = new Random(9); byte[][] pics = new byte[40][]; for (int i = 0; i < 40; i++) pics[i] = Picture(i * 7, r); Recorder rec = new Recorder(o); int n = (int)((seconds + 5) * Recorder.Fps); Stopwatch w = Stopwatch.StartNew(); byte[] pcm = new byte[7680]; int a = 0; double latePush = 0;
        for (int i = 0; i < n; i++)
        {
            double t = i / Recorder.Fps; while (w.Elapsed.TotalSeconds < t) System.Threading.Thread.Sleep(1); double b = w.Elapsed.TotalSeconds; byte[] d = pics[i % 40]; BitConverter.GetBytes(i).CopyTo(d, 0); rec.PushVideo(d, 5 + t, true);
            for (; a * 0.04 < t; a++) rec.PushAudio(pcm, pcm.Length, 5 + a * 0.04); latePush = Math.Max(latePush, w.Elapsed.TotalSeconds - b);
        }
        rec.Stop(); int bad = 0; using (AviReader v = new AviReader(o.Path)) { byte[] b = new byte[Recorder.FrameBytes]; for (int i = 0; i < v.Frames; i++) { v.ReadFrame(i, b); if (BitConverter.ToInt32(b, 0) != i) bad++; } if (v.Frames != n) bad += Math.Abs(v.Frames - n) + 1; }
        int level; string text = Report.Verdict(rec, out level); string d2 = string.Format("lost {0}, wrong {1} of {2}, inserted {3}, longest wait {4:0.0} s; {5}", rec.BusyLostTotal, bad, n, rec.Sync.InsertedFrames, rec.LongestWait, text);
        Check(wantLoss ? "Old small buffer does lose frames in a " + seconds + " s stall" : "Drive stalls for " + seconds + " s", rec.Error == null && Math.Abs(rec.LongestWait - seconds) < 0.5 && (wantLoss ? rec.BusyLostTotal > 50 && text.StartsWith("The drive stopped") : rec.BusyLostTotal == 0 && bad == 0 && rec.Sync.InsertedFrames == 0), d2); File.Delete(o.Path);
    }
    static void Disk(string dir)
    {
        string p = Path.Combine(dir, "disk.bin"); Random r = new Random(2); MemoryStream m = new MemoryStream(); // random writes and jumps must give the same bytes as an ordinary file
        using (DiskStream d = new DiskStream(p, FileMode.Create)) for (int i = 0; i < 4000; i++)
            { byte[] b = new byte[r.Next(10) == 0 ? r.Next(300000) : r.Next(200)]; r.NextBytes(b); if (r.Next(4) == 0) { long at = r.Next((int)Math.Min(int.MaxValue, m.Length + 1)); d.Position = at; m.Position = at; } if (r.Next(50) == 0) d.Flush(); d.Write(b, 0, b.Length); m.Write(b, 0, b.Length); if (d.Position != m.Position || d.Length != m.Length) { Check("Buffered file position", false, "step " + i); return; } if (r.Next(3) == 0) { d.Position = d.Length; m.Position = m.Length; } }
        byte[] x = File.ReadAllBytes(p), y = m.ToArray(); bool same = x.Length == y.Length; for (int i = 0; same && i < x.Length; i++) same = x[i] == y[i]; Check("Buffered file equals an ordinary file", same, x.Length + " bytes"); File.Delete(p);
        RecordOptions o = new RecordOptions(); o.Path = Path.Combine(dir, "fail.avi"); o.AudioRate = 0; File.Delete(o.Path); int k = 0; DiskStream.BeforeWrite = delegate (long at) { if (System.Threading.Interlocked.Increment(ref k) > 12) throw new IOException("The drive was removed."); };
        Recorder rec = new Recorder(o); for (int i = 0; i < 200 && rec.Error == null; i++) { rec.PushVideo(Picture(i, r), 5 + i / Recorder.Fps, true); System.Threading.Thread.Sleep(5); } rec.Stop(); int level; DiskStream.BeforeWrite = null;
        Check("Drive removed while recording is reported", rec.Error != null && Report.Verdict(rec, out level).Contains("The drive was removed"), Report.Verdict(rec, out level)); File.Delete(o.Path);
    }
    static void Shift()
    {
        Lost some = delegate (int i) { return i > 100 && i % 1777 == 5; }; _quiet = true; _only = "s0"; double[] w = new double[3];
        for (int i = 0; i < 3; i++) { _late = i == 0 ? 0 : 105; _fix = i == 2 ? -105 : 0; _no = 0; Sim("", 10, 40, 0, 3, some, 0, 0, 0, 99, Timing.Basic()); w[i] = _worst; }
        Check("Sound that arrives 105 ms late is moved back", w[0] < 45 && w[1] > 75 && Math.Abs(w[2] - w[0]) < 5, string.Format("worst error: normal {0:0} ms, late {1:0} ms, late and corrected {2:0} ms", w[0], w[1], w[2]));
    }
    static void Sim(string name, double minutes, double vPpm, double aPpm, double jitterMs, Lost lost, int stallAt, double audioGapAt, int wantMissing, int maxCorrections, Timing mode)
    {
        if (_only[0] != 's' || _no++ % 3 != _only[1] - '0') return;
        Random rnd = new Random(5); Sink s = new Sink(); SyncEngine e = new SyncEngine(s, mode, Recorder.Fps, SR, 2, _fix);
        double fd = 1 / Recorder.Fps / (1 + vPpm * 1e-6), sr = SR * (1 + aPpm * 1e-6); int frames = (int)(minutes * 60 / fd);
        List<KeyValuePair<double, object>> ev = new List<KeyValuePair<double, object>>(); int realLost = 0;
        for (int i = 0; i < frames; i++)
        {
            if (lost(i)) { realLost++; continue; }
            double t = 10 + i * fd, jit = rnd.NextDouble() * jitterMs / 1000; if (stallAt > 0 && i >= stallAt && i < stallAt + 12) { t = 10 + (stallAt + 11) * fd + (i - stallAt) * 1e-3; jit = 0; }
            VideoFrame f = new VideoFrame(); f.Data = BitConverter.GetBytes(i); f.Time = t + jit; ev.Add(new KeyValuePair<double, object>(f.Time, f));
        }
        long n = 0; for (double t = 9.7; t < 10 + frames * fd; )
        { // samples hold the clock time (in 0.1 ms) at which they were heard
            byte[] b = new byte[PK * 4]; for (int i = 0; i < PK; i++) BitConverter.GetBytes((int)((t + i / sr) * 10000)).CopyTo(b, i * 4);
            if (!(audioGapAt > 0 && t > audioGapAt && t < audioGapAt + 0.6)) ev.Add(new KeyValuePair<double, object>(t + 0.04, new object[] { b, t + _late / 1000 + rnd.NextDouble() * jitterMs / 1000 }));
            n += PK; t = 9.7 + n / sr;
        }
        ev.Sort(delegate (KeyValuePair<double, object> a, KeyValuePair<double, object> b) { return a.Key.CompareTo(b.Key); });
        foreach (KeyValuePair<double, object> k in ev) { VideoFrame f = k.Value as VideoFrame; if (f != null) e.AddVideo(f); else { object[] o = (object[])k.Value; e.AddAudio((byte[])o[0], ((byte[])o[0]).Length, (double)o[1]); } }
        e.Finish();
        double worst = 0; int at = 0; // true A/V error at every output frame
        for (int i = 0; i < s.Ids.Count; i++)
        {
            long a = (long)(i / Recorder.Fps * SR); if (a >= s.AudioT.Count || s.AudioT[(int)a] == 0) continue;
            double heard = s.AudioT[(int)a] / 10000.0, seen = 10 + s.Ids[i] * fd; bool dup = i > 0 && s.Ids[i] == s.Ids[i - 1];
            if (dup) continue; double d = Math.Abs(heard - seen) * 1000; if (d > worst) { worst = d; at = i; }
        }
        bool sync = mode.Advanced || worst < 55; if (Recorder.H == 576 && wantMissing > 0) wantMissing = realLost; // the fixed counts are for 29.97 frames a second
        long corr = e.InsertedFrames + e.DroppedFrames; _worst = worst; if (_quiet) return;
        Check(name, sync && e.MissingFrames == wantMissing && realLost == wantMissing && corr <= maxCorrections,
            string.Format("lost {0}, found {1}, inserted {2}, dropped {3}, worst A/V error {4:0} ms at frame {5}, silence {6:0.00}s", realLost, e.MissingFrames, e.InsertedFrames, e.DroppedFrames, worst, at, e.SilenceSeconds));
    }
    static byte[] Picture(int n, Random r)
    {
        byte[] b = new byte[Recorder.FrameBytes]; int p = 0;
        for (int y = 0; y < Recorder.H; y++) for (int x = 0; x < 720; x += 2)
            { int box = (x > (n * 4) % 640 && x < (n * 4) % 640 + 80 && y > 200 && y < 280) ? 90 : 0; b[p++] = (byte)(40 + x / 6 + box + r.Next(7)); b[p++] = (byte)(110 + y / 16 + r.Next(3)); b[p++] = (byte)(40 + x / 6 + box + r.Next(7)); b[p++] = (byte)(128 + x / 30 + r.Next(3)); }
        return b;
    }
    /// <summary>Through the real recorder: exact repeats are logged where they are, look-alikes are not, and the video is untouched.</summary>
    static void Repeats(string dir, Timing mode)
    {
        const int N = 560; Random r = new Random(4); byte[][] f = new byte[N][]; byte[] blank = new byte[Recorder.FrameBytes]; for (int i = 0; i < blank.Length; i += 2) { blank[i] = 41; blank[i + 1] = 200; }
        RecordOptions o = new RecordOptions(); o.Path = Path.Combine(dir, "rep.avi"); o.AudioRate = 0; o.Timing = mode; File.Delete(o.Path); Recorder rec = new Recorder(o); List<int> sent = new List<int>(); byte[] prev = null; List<uint> want = new List<uint>();
        for (int i = 0; i < N; i++)
        {
            byte[] d; bool signal = !(i >= 380 && i < 390);
            if (i == 100 || i >= 200 && i < 203 || i == 351 || i >= 381 && i < 390 || i >= 515) d = prev; // exact copies: single, three in a row, after a loss, without signal, frozen to the end
            else if (i >= 250 && i < 280) d = blank; else if (i == 300) { d = (byte[])prev.Clone(); d[500000] ^= 1; } else d = Picture(i, r); // blue screen, and a copy that differs by one step in one pixel
            if (i == 350) continue; prev = d; while (rec.Sync.FramesReceived < sent.Count - 60) System.Threading.Thread.Sleep(2); rec.PushVideo(d, 5 + i / Recorder.Fps, signal); sent.Add(i); want.Add(Sum(d));
        }
        rec.Stop(); string got = "", html, csv; int level; foreach (SyncEvent e in rec.Sync.Events) if (e.Kind == EventKind.RepeatedByDevice) got += Report.Range(e) + " ";
        int gap = !mode.Advanced ? 0 : -1; string expect = "100 200 to 202 " + (351 + gap) + " " + (515 + gap) + " to " + (559 + gap) + " "; int bad = 0;
        using (AviReader a = new AviReader(o.Path))
        {
            byte[] b = new byte[Recorder.FrameBytes]; for (int i = 0; i < sent.Count; i++) { int at = sent[i] + (sent[i] > 350 ? gap : 0); a.ReadFrame(at, b); if (Sum(b) != want[i]) bad++; }
            Check("Repeats by device, " + mode.Method, got == expect && rec.Sync.RepeatedFrames == 50 && bad == 0 && a.Frames == N + gap && rec.Error == null && rec.BusyLostTotal == 0, "found " + got + "; frames changed in the file: " + bad + "; inserted " + rec.Sync.InsertedFrames);
        }
        string v = Report.Verdict(rec, out level); Report.Save(rec, out html, out csv); Check("  report and CSV", File.ReadAllText(html).Contains("Frame repeated by the device") && File.ReadAllText(csv).Contains(",200,Frame repeated by the device,3,") && level == 1, v);
    }
    static uint Sum(byte[] b) { uint h = 2166136261; for (int i = 0; i < b.Length; i++) h = (h ^ b[i]) * 16777619; return h; }
    sealed class Nowhere : IFrameSink { public Stack<byte[]> Free = new Stack<byte[]>(); public void Video(byte[] d, int c) { } public void Audio(byte[] p, int o, int l) { } public void Release(VideoFrame f) { Free.Push(f.Data); } }
    /// <summary>The input search, step by step, against pretend cables. Signals: S-Video, Composite; null = the device cannot tell.</summary>
    static int Finder()
    {
        int bad = 0; string[] names = { "signal on the chosen input", "signal on the other input", "no signal anywhere", "device cannot tell", "person chose the input", "signal appears after 2 s", "VCR switched on after giving up", "tape stopped after a good signal", "flickering signal on the other input" };
        for (int k = 0; k < names.Length; k++)
        {
            InputFinder f = new InputFinder(); f.Reset(k != 4); bool other = false; int moves = 0;
            for (double t = 0; t < 40; t += 0.5)
            {
                bool? sig = k == 0 ? !other : k == 1 ? other : k == 3 ? (bool?)null : k == 5 ? !other && t >= 2 : k == 6 ? !other && t > 20 : k == 7 ? !other && t < 10 : k == 8 ? other && (int)(t * 2) % 2 == 0 : false;
                InputFinder.Do d = f.Look(sig, t); if (d != InputFinder.Do.Nothing) { other = !other; moves++; }
            }
            InputFinder.Step[] want = { InputFinder.Step.Seen, InputFinder.Step.Found, InputFinder.Step.Failed, InputFinder.Step.Off, InputFinder.Step.Off, InputFinder.Step.Seen, InputFinder.Step.Seen, InputFinder.Step.Seen, InputFinder.Step.Failed }; int[] times = { 0, 1, 2, 0, 0, 0, 2, 0, 2 };
            bool ok = f.State == want[k] && moves == times[k] && other == (k == 1); if (!ok) bad++; Console.WriteLine((ok ? "PASS  " : "FAIL  ") + "Input search: " + names[k] + "  (" + f.State + ", " + moves + " switches)");
        }
        return bad;
    }
    /// <summary>Real footage, known answers: at some places a frame is really taken out, at others only the time stamps jump.</summary>
    static void Gaps(string file, int first)
    {
        int[] tally = new int[6]; int wrongMissing = 0; using (AviReader a = new AviReader(file)) foreach (int start in first == 0 ? new int[] { 1200, 4500, 9200, 12000, 16500, 21500, 26000, 30500, 33500 } : new int[] { first, first + 3100, first + 6200, first + 9300, first + 12400, first + 15500, first + 18600, first + 21700, first + 24800 })
            {
                Nowhere s = new Nowhere(); SyncEngine e = new SyncEngine(s, Timing.Basic(), Recorder.Fps, 0, 2, 0); List<string> whys = new List<string>(); e.OnEvent = delegate (SyncEvent v) { if (v.Kind == EventKind.Inserted) whys.Add(Motion.Why); }; List<bool> truth = new List<bool>(); double t = 0; int n = 0;
                for (int i = 0; i < 700; i++)
                {
                    if (i % 80 == 79) { bool lost = (i / 80) % 2 == 0; truth.Add(lost); if (lost) { t += 1 / Recorder.Fps; continue; } t += 1 / Recorder.Fps; } // the clock jumps by one frame either way
                    VideoFrame f = new VideoFrame(); f.Data = s.Free.Count > 0 ? s.Free.Pop() : new byte[Recorder.FrameBytes]; a.ReadFrame(start + i, f.Data); f.Time = t; t += 1 / Recorder.Fps; e.AddVideo(f); n++;
                }
                e.Finish(); int k = 0; foreach (SyncEvent v in e.Events) if (v.Kind == EventKind.Inserted && k < truth.Count) { int say = v.Cause.StartsWith("Lost") ? 0 : v.Cause.StartsWith("Timing") ? 1 : 2; if (say < 2 && say != (truth[k] ? 0 : 1)) Console.WriteLine("  WRONG at file frame about " + (start + 79 + 80 * k) + ", truth " + (truth[k] ? "lost" : "nothing lost") + ": " + whys[k]); tally[(truth[k++] ? 0 : 3) + say]++; }
                if (k != truth.Count) wrongMissing++;
            }
        Console.WriteLine("really lost: {0} said lost, {1} said nothing lost, {2} unsure", tally[0], tally[1], tally[2]); Console.WriteLine("nothing lost: {0} said lost, {1} said nothing lost, {2} unsure; clips with a miscount: {3}", tally[3], tally[4], tally[5], wrongMissing);
    }
    /// <summary>Takes each copy the app once inserted back out, and asks the new check what happened there.</summary>
    static void Spots(string file, string list)
    {
        using (AviReader a = new AviReader(file)) foreach (string p in list.Split(','))
            {
                int g = int.Parse(p); Nowhere s = new Nowhere(); SyncEngine e = new SyncEngine(s, Timing.Basic(), Recorder.Fps, 0, 2, 0);
                for (int i = g - 45; i < g + 45; i++) { if (i == g) continue; VideoFrame f = new VideoFrame(); f.Data = s.Free.Count > 0 ? s.Free.Pop() : new byte[Recorder.FrameBytes]; a.ReadFrame(i, f.Data); f.Time = i / Recorder.Fps; e.AddVideo(f); }
                e.Finish(); foreach (SyncEvent v in e.Events) if (v.Kind == EventKind.Inserted) Console.WriteLine("frame " + g + ": " + v.Cause);
            }
    }
    /// <summary>Plays a real recording into the engine as if a device were sending it. The copies the app once inserted must now be found as repeats.</summary>
    static void Replay(string file)
    {
        using (AviReader a = new AviReader(file))
        {
            Nowhere s = new Nowhere(); SyncEngine e = new SyncEngine(s, Timing.Basic(), Recorder.Fps, 0, 2, 0);
            for (int i = 0; i < a.Frames; i++) { VideoFrame f = new VideoFrame(); f.Data = s.Free.Count > 0 ? s.Free.Pop() : new byte[Recorder.FrameBytes]; a.ReadFrame(i, f.Data); f.Time = i / Recorder.Fps; e.AddVideo(f); }
            e.Finish(); Console.WriteLine(a.Frames + " frames read; repeats found: " + e.RepeatedFrames); foreach (SyncEvent v in e.Events) Console.WriteLine("  frame " + Report.Range(v) + "  " + Report.KindName(v.Kind));
        }
    }
    static void DirectShow(string dir, bool tee)
    {
        foreach (bool v in new bool[] { true, false }) foreach (EasyTapeCapture.Capture.DeviceInfo d in EasyTapeCapture.Capture.DeviceSource.List(v)) Console.WriteLine((v ? "video: " : "sound: ") + d.Name);
        byte[] raw = File.ReadAllBytes(Path.Combine(dir, "exact.yuv")); int n = 0, bad = 0, audio = 0; double lastT = 0;
        using (EasyTapeCapture.Capture.DeviceSource s = new EasyTapeCapture.Capture.DeviceSource(Path.Combine(dir, "exact.avi"), tee))
        {
            s.Video += delegate (byte[] b, double t) { int o = n * Recorder.FrameBytes; for (int i = 0; i < b.Length; i++) if (raw[o + i] != b[i]) { bad++; break; } n++; lastT = t; };
            s.Audio += delegate (byte[] b, int len, double t) { audio += len; };
            s.Start(); for (int i = 0; i < 100 && n < 90; i++) System.Threading.Thread.Sleep(50); System.Threading.Thread.Sleep(300);
            Check("DirectShow path (file in place of a device)" + (tee ? " through Smart Tee" : ""), n == 90 && bad == 0, string.Format("{0} frames, {1} wrong, sound bytes {2} at {3} Hz, last time {4:0.00}; {5}", n, bad, audio, s.AudioRate, lastT, s.TimingNote)); if (!tee) Check("Sound arrived", audio > 100000, audio + " bytes"); Console.WriteLine(s.Log);
        }
    }
    // A device whose controls behave in a way the app is not told about.
    sealed class FakeLevels : ILevels
    {
        public double Kb, Gain, Pivot, Curve; public int B, C; LevelRange _b = new LevelRange(), _c = new LevelRange();
        public FakeLevels(int max, double kb, double gain, double pivot, double curve) { _b.Max = _c.Max = max; _b.Normal = _c.Normal = B = C = (max + 1) / 2; Kb = kb; Gain = gain; Pivot = pivot; Curve = curve; }
        public LevelRange Brightness { get { return _b; } } public LevelRange Contrast { get { return _c; } }
        public void Get(out int b, out int c) { b = B; c = C; } public void Set(int b, int c) { B = b; C = c; }
        public double Map(double y) { double d = C - _c.Normal; return (y - Pivot) * (1 + Gain * d + Curve * d * d) + Pivot + (B - _b.Normal) * Kb; }
    }
    /// <summary>lo/hi: the tape's true extremes at normal settings during the check; laterLo/laterHi: elsewhere on the tape.</summary>
    static void Lev(string name, FakeLevels d, double lo, double hi, double laterLo, double laterHi, bool wantOk, bool wantNormal, bool blocks)
    {
        Random r = new Random(7); LevelCheck c = new LevelCheck(d); int[] h = new int[256]; int b0 = d.B, c0 = d.C; double t = 0; List<double[]> pipe = new List<double[]>();
        for (; !c.Done && t < 90; t += 0.066)
        {
            double sway = 0.5 + 0.5 * Math.Sin(t / 5), top = hi - (hi - lo) * 0.25 * sway; pipe.Add(new double[] { d.B, d.C }); int keepB = d.B, keepC = d.C;
            double[] late = pipe[Math.Max(0, pipe.Count - 3)]; d.B = (int)late[0]; d.C = (int)late[1]; Array.Clear(h, 0, 256); // controls act two frames late
            for (int i = 0; i < 4000; i++) { double u = r.NextDouble(); if (blocks) u = u < 0.02 + 0.02 * sway ? 1 : (int)(r.NextDouble() * 8) / 9.0; double y = lo + (top - lo) * u + r.NextDouble() * 3; h[(int)Math.Max(0, Math.Min(255, d.Map(y)))]++; }
            d.B = keepB; d.C = keepC; c.Feed(h, t, true);
        }
        double ol = d.Map(laterLo), oh = d.Map(laterHi); bool good = c.Done && c.Ok == wantOk && (!wantOk ? d.B == b0 && d.C == c0 : ol >= 14 && oh <= 240 && d.C <= c0 && (!wantNormal || Math.Abs(d.B - b0) <= 2 && d.C == c0));
        Check("Levels: " + name, good, string.Format("{0:0}s, brightness {1}->{2}, contrast {3}->{4}, whole tape now {5:0}-{6:0}. {7}", t, b0, d.B, c0, d.C, ol, oh, c.Message));
    }
    static void Area(string name, int left, int right, int bar, int strip, bool darkScene)
    {
        PictureArea a = new PictureArea(); Random r = new Random(3); byte[] f = new byte[Recorder.FrameBytes]; int[] h = new int[256]; int bad = 0;
        for (int n = 0; n < 60; n++)
        {
            for (int y = 0; y < Recorder.H; y++)
            {
                bool st = y >= Recorder.H - strip; int off = st ? r.Next(20, 200) : 0;
                for (int x = 0; x < 720; x++)
                {
                    int xx = x + off, v = (int)(darkScene && n < 40 ? 40 + 20 * Math.Sin(xx / 50.0) : 125 + 85 * Math.Sin((xx + n * 7) / 60.0) * Math.Cos(y / 70.0)) + r.Next(6);
                    if (st) v = r.Next(3) == 0 ? 254 : v + 30; else if (x < left || x >= 720 - right || y < bar || y >= Recorder.H - strip - bar) v = 3 + r.Next(3);
                    f[(y * 720 + x) * 2] = (byte)Math.Min(254, v);
                }
            }
            a.Add(f);
        }
        Histogram.Count(f, h, a); if (Histogram.Below(h) > 0 || Histogram.Above(h) > 0) bad++;
        int kept = (a.Right - a.Left) * (a.Bottom - a.Top) * 100 / ((720 - left - right) * (Recorder.H - strip - 2 * bar));
        Check("Picture area: " + name, bad == 0 && a.Left >= left && a.Right <= 720 - right && a.Bottom <= Recorder.H - strip - bar && a.Top >= bar && kept >= 75, string.Format("x {0}-{1}, y {2}-{3}, {4}% of the picture kept", a.Left, a.Right, a.Top, a.Bottom, kept));
    }
    static void LevelTests()
    {
        Area("clean frame", 0, 0, 0, 0, false); Area("sidebars and strip", 40, 56, 0, 14, false); Area("tall strip", 12, 20, 0, 34, false); Area("wide sidebars", 96, 96, 0, 12, false); Area("letterbox and strip", 10, 10, 60, 12, false); Area("mostly dark tape", 40, 30, 0, 16, true);
        Lev("flat blocks of colour, too bright", new FakeLevels(255, 1, 0.0078, 0, 0), 20, 262, 20, 264, true, false, true);
        Lev("good tape is left alone", new FakeLevels(255, 1, 0.0078, 0, 0), 24, 222, 20, 230, true, true, false);
        Lev("dark scene only, bright later", new FakeLevels(255, 1, 0.0078, 0, 0), 24, 120, 18, 235, true, true, false);
        Lev("too bright, clipping", new FakeLevels(255, 1, 0.0078, 0, 0), 25, 268, 20, 272, true, false, false);
        Lev("shadows crushed", new FakeLevels(255, 0.8, 0.006, 128, 0), -4, 215, -6, 222, true, false, false);
        Lev("both ends clip, uneven control", new FakeLevels(255, 0.7, 0.007, 16, 0.00001), 2, 262, 0, 265, true, false, false);
        Lev("coarse 0-100 controls", new FakeLevels(100, 2.2, 0.017, 128, 0), 5, 255, 3, 258, true, false, false);
        Lev("controls do nothing", new FakeLevels(255, 0, 0, 0, 0), 20, 250, 20, 250, false, false, false);
        Lev("flat picture", new FakeLevels(255, 1, 0.0078, 0, 0), 100, 106, 20, 230, false, false, false);
    }
    /// <summary>Picture and sound that happen together, seen through a device that starts late. Returns how far the sound ends up from the picture, in ms.</summary>
    static double Stamp(double start, double picDelay, double soundDelay, double block, double jitter, int kind, out bool pc, out bool same)
    {
        EasyTapeCapture.Capture.StartDelay d = new EasyTapeCapture.Capture.StartDelay(); EasyTapeCapture.Capture.StampTimer v = new EasyTapeCapture.Capture.StampTimer(d, true), a = new EasyTapeCapture.Capture.StampTimer(d, false);
        Random r = new Random(4); double worst = 0, sv = 0, sa = 0, lo = 1e9, hi = -1e9; int nv = 0, na = 0, iv = 0, ia = 0;
        while (iv < 3000)
        {
            double tv = iv / Recorder.Fps, ta = ia * block; bool pic = tv + picDelay <= ta + soundDelay; double ev = pic ? tv : ta;
            double now = start + ev + (pic ? picDelay : soundDelay) + r.NextDouble() * jitter; if (ev < 0.3 && kind == 1) now = Math.Max(now, start + 0.35); // the first ones arrive in a bunch
            if (kind == 4 || kind == 6 || kind == 7) now *= 0.636; else if (kind == 5) now *= 1.5; else if (kind == 8 && ev > 60) now += 5; // this PC's clock is wrong, or jumps
            bool ok = kind != 2; double stamp = kind == 3 || kind == 6 || kind == 7 && pic ? 0 : ev, arrival = pic ? now : now - block, t = pic ? v.Time(ok, stamp, arrival, 0) : a.Time(ok, stamp, arrival, block); worst = Math.Max(worst, Math.Abs(t - ev));
            if (pic) iv++; else ia++;
            if (ev > (kind == 4 || kind == 5 ? 1 : 10)) { double e = t - ev; if (pic) { sv += e; nv++; } else { sa += e; na++; } if (kind < 2 || kind == 4 || kind == 5 || kind == 8) { lo = Math.Min(lo, e); hi = Math.Max(hi, e); } }
        }
        pc = v.UseArrival; same = hi - lo < 1e-6; return (sa / na - sv / nv) * 1000;
    }
    static void Stamps()
    {
        bool pc, same; double x = Stamp(1.6, 0.023, 0.017 + 0.032, 0.032, 0.004, 0, out pc, out same); Check("Slow start like the ATI 600: its own time stamps are used", !pc && same && Math.Abs(x) < 0.01, x.ToString("0.0") + " ms");
        x = Stamp(1.6, 0.023, 0.049, 0.032, 0.004, 1, out pc, out same); Check("First frames arriving in a bunch do no harm", !pc && same && Math.Abs(x) < 0.01, x.ToString("0.0") + " ms");
        x = Stamp(4, 0.023, 0.049, 0.032, 0.004, 0, out pc, out same); Check("A 4 second start", !pc && same && Math.Abs(x) < 0.01, x.ToString("0.0") + " ms");
        x = Stamp(0, 0.02, 0.068, 0.05, 0.004, 0, out pc, out same); Check("Quick start like the GV-USB2: nothing changes", !pc && same && Math.Abs(x) < 0.01, x.ToString("0.0") + " ms");
        x = Stamp(1.6, 0.023, 0.049, 0.032, 0.004, 2, out pc, out same); Check("No time stamps: timed by this PC", pc && Math.Abs(x) < 40, x.ToString("0.0") + " ms");
        x = Stamp(1.6, 0.023, 0.049, 0.032, 0.004, 3, out pc, out same); Check("Stamps that stand still: timed by this PC", pc && Math.Abs(x) < 40, x.ToString("0.0") + " ms");
        // The real fault of 29 December 2026: the PC's timer ran at 64% and good frames were dropped.
        x = Stamp(0, 0.02, 0.068, 0.05, 0.004, 4, out pc, out same); Check("PC clock at 64%: the device's time stamps are kept", !pc && same && Math.Abs(x) < 0.01, x.ToString("0.0") + " ms");
        x = Stamp(1.6, 0.023, 0.049, 0.032, 0.004, 4, out pc, out same); Check("PC clock at 64%, slow start like the ATI 600", !pc && same && Math.Abs(x) < 0.01, x.ToString("0.0") + " ms");
        x = Stamp(0, 0.02, 0.068, 0.05, 0.004, 5, out pc, out same); Check("PC clock at 150%: the device's time stamps are kept", !pc && same && Math.Abs(x) < 0.01, x.ToString("0.0") + " ms");
        x = Stamp(0, 0.02, 0.068, 0.05, 0.004, 8, out pc, out same); Check("PC clock jumps 5 seconds: nothing changes", !pc && same && Math.Abs(x) < 0.01, x.ToString("0.0") + " ms");
        Stamp(0, 0.02, 0.068, 0.05, 0.004, 6, out pc, out same); Check("PC clock at 64% and stamps that stand still: the stamps are not trusted", pc, "");
        Stamp(0, 0.02, 0.068, 0.05, 0.004, 7, out pc, out same); Check("Only the picture's stamps stand still: they are not trusted", pc, "");
        PcWatch w = PcWatch.StartNew(); Stopwatch fast = Stopwatch.StartNew(); TimerCheck c = new TimerCheck(); System.Threading.Thread.Sleep(3200); double p = w.Elapsed.TotalSeconds, f = fast.Elapsed.TotalSeconds;
        Check("The app's clock keeps time with this PC's fast timer", Math.Abs(p - f) < 0.03 && !TimerCheck.IsWrong(c.Speed), p.ToString("0.000") + " s and " + f.ToString("0.000") + " s");
        Check("A timer at 64% is reported, 1% is not, too short is not", TimerCheck.IsWrong(0.636) && !TimerCheck.IsWrong(1.01) && !TimerCheck.IsWrong(0) && TimerCheck.Describe(0.636).Contains("64%"), "");
    }
    [STAThread] static int Main(string[] args)
    { if (Environment.GetEnvironmentVariable("ETC_STD") == "pal") Recorder.Use(TvStandard.Pal);
        if (args[1] == "passes") { Passes.Make(args[0]); return 0; }
        if (args[1] == "pairs") { Passes.Pairs(args[0]); return _fail; }
        if (args[1] == "long") { Passes.Long(); return _fail; }
        if (args[1] == "comb") { Passes.Judge(args[0], args[2]); return _fail; }
        if (args[1] == "rep") { Repeats(args[0], Timing.Basic()); Repeats(args[0], Timing.Untouched()); return _fail; }
        if (args[1] == "golden") { TimingTests.Golden(args[2]); return 0; }
        if (args[1] == "ways48") { TimingTests.All(int.Parse(args[2])); return _fail; }
        if (args[1] == "tone") { TimingTests.Tone(); return _fail; }
        if (args[1] == "jump") { TimingTests.Jumps(); return _fail; }
        if (args[1] == "lev") { LevelTests(); return _fail; }
        if (args[1] == "ds") { DirectShow(args[0], args.Length > 2); return _fail; }
        if (args[1] == "ways")
        {
            for (int k = 0; k < 5; k++) { EasyTapeCapture.Capture.DeviceSource.SkipWays = k % 4; EasyTapeCapture.Capture.DeviceSource.OwnFormatFirst = k == 4; Console.WriteLine("-- sound way " + k); DirectShow(args[0], false); }
            EasyTapeCapture.Capture.DeviceSource.SkipWays = 4; string got = "opened", det = ""; try { using (new EasyTapeCapture.Capture.DeviceSource(Path.Combine(args[0], "exact.avi"), false)) { } } catch (EasyTapeCapture.Capture.NoSoundException e) { got = e.Message; }
            Check("When nothing works the person is told", got.Contains("Sound from"), got.Replace("\n", " ") + det);
            System.Collections.Generic.List<EasyTapeCapture.Capture.DeviceInfo> l = new System.Collections.Generic.List<EasyTapeCapture.Capture.DeviceInfo>(); foreach (string s in new string[] { "Line In (High Definition Audio", "Unknown device", "WDM 2883 Audio", "GV-USB2, Analog WaveIn" }) { EasyTapeCapture.Capture.DeviceInfo i = new EasyTapeCapture.Capture.DeviceInfo(); i.Name = s; l.Add(i); }
            EasyTapeCapture.Capture.DeviceInfo v = new EasyTapeCapture.Capture.DeviceInfo(); v.Name = "ATI TV Wonder 600 USB 2.0"; Check("ATI finds its separate sound device", EasyTapeCapture.Capture.DeviceSource.MatchAudio(v, l).Name == "WDM 2883 Audio", ""); v.Name = "GV-USB2, Analog Capture"; Check("GV-USB2 still picks its own sound", EasyTapeCapture.Capture.DeviceSource.MatchAudio(v, l).Name == "GV-USB2, Analog WaveIn", "");
            return _fail;
        }
        if (args[1] == "level")
        { // reads only; never changes this PC's own levels
            string[,] c = { { "Line (GV-USB2, Analog WaveIn)", "GV-USB2, Analog WaveIn", "Line (GV-USB2, Analog WaveIn)", "3" }, { "Line (GV-USB2, Analog WaveIn)", "GV-USB2, Analog WaveIn", "GV-USB2, Analog WaveIn", "1" }, { "Digital Audio Interface (GV-USB2, Analog WaveIn)", "x", "Digital Audio Interface (GV-USB", "2" }, { "My tapes", "GV-USB2, Analog WaveIn", "GV-USB2, Analog WaveIn", "1" }, { "Line In (High Definition Audio Device)", "High Definition Audio Device", "GV-USB2, Analog WaveIn", "0" }, { "Line (GV-USB2, Analog WaveIn)", "GV-USB2, Analog WaveIn", "GV-USB2", "0" } };
            for (int i = 0; i < c.GetLength(0); i++) { int f = EasyTapeCapture.Capture.EndpointLevel.Fit(c[i, 0], c[i, 1], c[i, 2]); Check("'" + c[i, 2] + "' against '" + c[i, 0] + "'", f.ToString() == c[i, 3], "fit " + f); }
            foreach (EasyTapeCapture.Capture.DeviceInfo d in EasyTapeCapture.Capture.DeviceSource.List(false)) { EasyTapeCapture.Capture.ISoundLevel byId = EasyTapeCapture.Capture.EndpointLevel.Find("(wrong name on purpose)", d.Wave), byName = EasyTapeCapture.Capture.EndpointLevel.Find(d.Name, -1); Check(d.Name + ", number " + d.Wave, byId != null && byName != null && byId.Volume == byName.Volume, byId == null ? "not found by number" : "volume " + byId.Volume.ToString("0.00")); }
            Check("An unknown device has none and says why", EasyTapeCapture.Capture.EndpointLevel.Find("No such device", -1) == null && EasyTapeCapture.Capture.EndpointLevel.Why.Contains("Windows lists"), EasyTapeCapture.Capture.EndpointLevel.Why); return _fail;
        }
        if (args[1] == "stamp") { Stamps(); return _fail; }
        if (args[1] == "find") return Finder();
        if (args[1] == "stall") { Stall(args[0], double.Parse(args[2]), int.Parse(args[3]), args.Length > 4); return _fail; }
        if (args[1] == "disk") { Disk(args[0]); return _fail; }
        if (args[1] == "shift")
        {
            Shift(); System.Collections.Generic.List<EasyTapeCapture.Capture.DeviceInfo> l = new System.Collections.Generic.List<EasyTapeCapture.Capture.DeviceInfo>(); foreach (string s in new string[] { "GV-USB2, Analog Capture", "ATI TV Wonder 600 USB 2.0", "Some other device", "GV-USB2, Analog WaveIn", "WDM 2883 Audio", "Line In (High Definition Audio" }) { EasyTapeCapture.Capture.DeviceInfo i = new EasyTapeCapture.Capture.DeviceInfo(); i.Name = s; l.Add(i); }
            System.Collections.Generic.List<EasyTapeCapture.Capture.DeviceInfo> snd = l.GetRange(3, 3); int[,] want = { { 0, 3, -105 }, { 0, -1, -105 }, { 0, 5, 0 }, { 1, -1, 0 }, { 1, 4, 0 }, { 2, -1, 0 }, { 2, 5, 0 } };
            for (int k = 0; k < want.GetLength(0); k++) { EasyTapeCapture.Capture.DeviceInfo a = want[k, 1] < 0 ? null : l[want[k, 1]]; int got = EasyTapeCapture.Capture.DeviceSource.SoundShift(l[want[k, 0]], a, snd); Check(l[want[k, 0]].Name + " with sound from " + (a == null ? "itself" : a.Name), got == want[k, 2], got + " ms"); }
            return _fail;
        }
        if (args[1] == "name")
        {
            string[] t = { "1994-06-12_Grandmas_Birthday", " Party.AVI ", "a/b:c?", "...", "", "con", "Trip.", "Mom's 50th" }, clean = { "1994-06-12_Grandmas_Birthday", "Party", "a-b-c-", "", "", "_con", "Trip", "Mom's 50th" };
            for (int i = 0; i < t.Length; i++) Check("File name '" + t[i] + "'", EasyTapeCapture.Core.FileNames.Clean(t[i]) == clean[i], EasyTapeCapture.Core.FileNames.Clean(t[i]));
            string d = System.IO.Path.Combine(args[0], "names"); System.IO.Directory.CreateDirectory(d); foreach (string f in System.IO.Directory.GetFiles(d)) System.IO.File.Delete(f);
            string x = System.IO.Path.Combine(d, "x"); DateTime n = new DateTime(2026, 1, 2, 3, 4, 5);
            Check("New name is used as typed", EasyTapeCapture.Core.FileNames.Stem(d, "x", false, n) == x, ""); System.IO.File.WriteAllText(x + ".avi", ""); Check("Second capture gets _2", EasyTapeCapture.Core.FileNames.Stem(d, "x", false, n) == x + "_2", "");
            System.IO.File.WriteAllText(x + "_2_report.html", ""); Check("An old report is never replaced", EasyTapeCapture.Core.FileNames.Stem(d, "x", false, n) == x + "_3", ""); Check("Empty name gets the date", EasyTapeCapture.Core.FileNames.Stem(d, " ", true, n) == System.IO.Path.Combine(d, "Tape_2026-01-02_03-04-05_test"), "");
            return _fail;
        }
        if (args[1] == "gaps") { Gaps(args[2], args.Length > 3 ? int.Parse(args[3]) : 0); return 0; }
        if (args[1] == "spots") { Spots(args[2], args[3]); return 0; }
        if (args[1] == "replay") { Replay(args[2]); return 0; }
        Console.WriteLine("Runtime " + Environment.Version);
        string dir = args[0]; _only = args[1]; Lost none = delegate { return false; };
        Sim("Clean tape, 60 min", 60, 0, 0, 2, none, 0, 0, 0, 0, Timing.Basic());
        Sim("Late burst is not a loss", 5, 0, 0, 2, none, 3000, 0, 0, 0, Timing.Basic());
        Sim("Single lost frames", 20, 0, 0, 3, delegate (int i) { return i > 100 && i % 1777 == 5; }, 0, 0, 20, 20, Timing.Basic());
        Sim("Bursts of 7 lost", 10, 0, 0, 3, delegate (int i) { return i > 100 && i % 3000 < 7; }, 0, 0, 35, 35, Timing.Basic());
        Sim("20 s with no frames", 5, 0, 0, 2, delegate (int i) { return i >= 3000 && i < 3600; }, 0, 0, 600, 600, Timing.Basic());
        Sim("Fast tape +200 ppm, 1 h", 60, 400, 0, 3, none, 0, 0, 0, 46, Timing.Basic());
        Sim("Slow sound clock -150 ppm, 1 h", 60, 0, -300, 3, none, 0, 0, 0, 36, Timing.Basic());
        Sim("Heavy timing jitter 15 ms", 20, 0, 0, 15, delegate (int i) { return i > 100 && i % 1777 == 5; }, 0, 0, 20, 24, Timing.Basic());
        Sim("Sound gap 0.6 s", 5, 0, 0, 3, none, 0, 100, 0, 1, Timing.Basic());
        Sim("Losses + drift + jitter, 1 h", 60, 240, -120, 6, delegate (int i) { return i > 100 && i % 2503 < 2; }, 0, 0, 86, 130, Timing.Basic());
        Sim("Keep every frame", 20, 0, 0, 3, delegate (int i) { return i > 100 && i % 1777 == 5; }, 0, 0, 20, 0, Timing.Untouched());

        if (_only[0] == 's') return _fail;
        Random r = new Random(1); HuffYuvEncoder enc = new HuffYuvEncoder(720, Recorder.H); byte[] o2 = new byte[enc.MaxFrameBytes]; byte[] pic = Picture(3, r);
        int len = 0; Stopwatch w = Stopwatch.StartNew(); for (int i = 0; i < 300; i++) len = enc.Encode(pic, o2);
        Check("Encoder speed", w.Elapsed.TotalSeconds < 5, string.Format("{0:0} fps, {1:0.00}:1", 300 / w.Elapsed.TotalSeconds, (double)pic.Length / len));
        // Exactness: gradient + noise + pure random frames, raw copy kept for ffmpeg to compare
        string avi = Path.Combine(dir, "exact.avi"), raw = Path.Combine(dir, "exact.yuv"); File.Delete(avi); File.Delete(raw);
        using (AviWriter a = new AviWriter(avi, 720, Recorder.H, Recorder.Rate, Recorder.Scale, enc.ExtraData, 48000, 2)) using (FileStream fs = File.Create(raw))
            for (int i = 0; i < 90; i++) { byte[] p = i % 10 == 9 ? new byte[Recorder.FrameBytes] : Picture(i, r); if (i % 20 == 9) r.NextBytes(p); fs.Write(p, 0, p.Length); len = enc.Encode(p, o2); a.WriteVideo(o2, len); a.WriteAudio(new byte[6408], 0, 6408 - 6408 % 4); if (i == 40) a.Checkpoint(); }
        if (_only == "big")
        { // > 2 GB file, and a copy taken mid-recording to imitate a crash
            string big = Path.Combine(dir, "big.avi"), crash = Path.Combine(dir, "crash.avi"); File.Delete(big); byte[] rp = new byte[Recorder.FrameBytes]; r.NextBytes(rp); len = enc.Encode(rp, o2);
            using (AviWriter a = new AviWriter(big, 720, Recorder.H, Recorder.Rate, Recorder.Scale, enc.ExtraData, 48000, 2))
                for (int i = 0; i < 2500; i++) { a.WriteVideo(o2, len); a.WriteAudio(new byte[6404], 0, 6404); if (i % 300 == 299) a.Checkpoint(); if (i == 1000) { File.Copy(big, crash, true); } }
            Console.WriteLine("big file " + new FileInfo(big).Length);
        }
        Console.WriteLine(_fail == 0 ? "ALL PASSED" : _fail + " FAILED"); return _fail;
    }
}
