using System; using System.Collections.Generic; using EasyTapeCapture.Core;
// The same made-up tapes go through 0.7.4 and 0.8; everything written must be identical.
static class Golden
{
    public sealed class Hash : IFrameSink
    { public ulong V = 1469598103934665603, A = 1469598103934665603; public long Nv, Na;
      public void Video(byte[] d, int c) { for (int k = 0; k < c; k++) { V = (V ^ BitConverter.ToUInt32(d, 0)) * 1099511628211; Nv++; } }
      public void Audio(byte[] p, int o, int l) { for (int i = 0; i < l; i++) A = (A ^ p[o + i]) * 1099511628211; Na += l; } public void Release(VideoFrame f) { } }
    public static void Run(Func<IFrameSink, int, SyncEngine> make)
    {
        for (int seed = 1; seed <= 60; seed++)
        {
            Random r = new Random(seed); Hash h = new Hash(); int SR = 2400; bool sound = seed % 9 != 0; SyncEngine e = make(h, sound ? SR : 0);
            double vp = (r.NextDouble() - .5) * 800e-6, ap = (r.NextDouble() - .5) * 400e-6, jit = r.NextDouble() * .012, t = 5, off = 0; List<KeyValuePair<double, object>> ev = new List<KeyValuePair<double, object>>(); int n = 9000 + r.Next(9000); bool sig = true;
            for (int i = 0; i < n; i++)
            {
                double x = r.NextDouble(); if (x < .001) { i += r.Next(1, 12); } else if (x < .0015) off -= 1 / Recorder.Fps; else if (x < .002) off += (r.NextDouble() - .5) / Recorder.Fps; else if (x < .0023) sig = !sig; else if (x < .00235) i += 400;
                VideoFrame f = new VideoFrame(); f.Data = BitConverter.GetBytes(i); f.Signal = sig; f.Time = t + i / Recorder.Fps / (1 + vp) + off + r.NextDouble() * jit; if (r.Next(3000) == 0) f.LostToBusyPc = 2; ev.Add(new KeyValuePair<double, object>(f.Time, f));
            }
            double end = t + n / Recorder.Fps; long s = 0; for (double a = 4.7; a < end; a = 4.7 + s / (SR * (1 + ap))) { byte[] b = new byte[96 * 4]; r.NextBytes(b); if (r.Next(4000) != 0) ev.Add(new KeyValuePair<double, object>(a + .04 + r.NextDouble() * jit, b)); else s += SR; s += 96; }
            object[] o = new object[ev.Count]; double[] k = new double[ev.Count]; for (int i = 0; i < o.Length; i++) { k[i] = ev[i].Key; o[i] = ev[i].Value; } Array.Sort(k, o);
            for (int i = 0; i < o.Length; i++) { VideoFrame f = o[i] as VideoFrame; if (f != null) e.AddVideo(f); else e.AddAudio((byte[])o[i], ((byte[])o[i]).Length, k[i] - .04); } e.Finish();
            ulong q = 14695981039346656037; int c = 0; foreach (SyncEvent v in e.Events) { if (v.Kind.ToString() == "TimingJump") continue; c++; foreach (char z in v.Kind + "|" + v.Frame + "|" + v.Count + "|" + v.OffsetMs.ToString("R") + "|" + v.Milliseconds.ToString("R")) q = (q ^ z) * 1099511628211; }
            Console.WriteLine(seed + " v" + h.Nv + ":" + h.V + " a" + h.Na + ":" + h.A + " e" + c + ":" + q + " i" + e.InsertedFrames + " d" + e.DroppedFrames + " m" + e.MissingFrames + " max" + e.MaxOffsetMs.ToString("0.0000"));
        }
    }
}
