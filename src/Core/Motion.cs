using System;
using System.Collections.Generic;

namespace EasyTapeCapture.Core
{
    public enum Jump { Unknown, None, Skipped }

    /// <summary>
    /// A gap in the time stamps does not prove that a picture is missing. This looks at the picture itself:
    /// when a frame was lost, moving things travel two steps at once instead of one.
    /// </summary>
    public static unsafe class Motion
    {
        const int BW = 10, BH = 6, C = 64; static int R { get { return Recorder.H == 480 ? 35 : 43; } } static int N { get { return C * R; } } // blocks of one field, away from the edges and the bottom strip
        static float[] Small(byte[] d, int field)
        { // averaging blocks removes tape noise
            float[] o = new float[N]; fixed (byte* p = d) for (int r = 0; r < R; r++) for (int c = 0; c < C; c++)
                    { int s = 0; for (int y = 0; y < BH; y++) { byte* q = p + (16 + field + (r * BH + y) * 2) * Recorder.W * 2 + (40 + c * BW) * 2; for (int x = 0; x < BW; x++) s += q[x * 2]; } o[r * C + c] = s / (float)(BW * BH); }
            return o;
        }
        static double Change(float[] a, float[] b)
        { float[] d = new float[N]; for (int i = 0; i < N; i++) d[i] = Math.Abs(a[i] - b[i]); Array.Sort(d); double s = 0; int n = N / 10; for (int i = N - n; i < N; i++) s += d[i]; return s / n; } // the tenth of the picture that moves most
#if TESTS
        public static string Why = "";
#endif
        static double Mid(List<double> l) { l.Sort(); return l[l.Count / 2]; }

        /// <param name="before">Frames up to the gap, oldest first.</param>
        /// <param name="after">Frames from the gap on.</param>
        public static Jump Look(List<byte[]> before, List<byte[]> after)
        {
            if (before.Count < 3 || after.Count < 3 || after[0].Length != Recorder.FrameBytes) return Jump.Unknown;
            // Film shown on TV repeats one field every fifth frame, which can hide a loss in that field. The other field never repeats at the same moment.
            Jump top = Field(before, after, 0), bottom = Field(before, after, 1); if (top == bottom) return top;
            return top != Jump.None && bottom != Jump.None ? Jump.Skipped : Jump.Unknown;
        }
        static Jump Field(List<byte[]> before, List<byte[]> after, int field)
        {
            List<double> one = new List<double>(), two = new List<double>(); List<float[]> a = new List<float[]>(), b = new List<float[]>(); foreach (byte[] d in before) a.Add(Small(d, field)); foreach (byte[] d in after) b.Add(Small(d, field));
            foreach (List<float[]> l in new List<float[]>[] { a, b }) for (int i = 1; i < l.Count; i++) { one.Add(Change(l[i], l[i - 1])); if (i > 1) two.Add(Change(l[i], l[i - 2])); }
            double s1 = Mid(one), s2 = Mid(two), across = Change(a[a.Count - 1], b[0]);
            // Mid sorts, so the ends are the smallest and largest steps nearby.
            double most1 = one[one.Count - 1], least2 = two[0];
#if TESTS
            Why = string.Format("across {0:0.0}; one-steps {1:0.0} [{2:0.0}-{3:0.0}]; two-steps {4:0.0} [{5:0.0}-{6:0.0}]", across, s1, one[0], most1, s2, least2, two[two.Count - 1]);
#endif
            if (s2 - s1 < 0.8 || s2 < s1 * 1.25 || across > s2 * 2.5) return Jump.Unknown; // too little movement, or a cut to another scene
            double at = (across - s1) / (s2 - s1);
            // Only a clear answer counts: the step must fit one case and lie outside everything seen nearby for the other.
            return at < 0.4 && across < least2 ? Jump.None : at > 0.6 && across > most1 ? Jump.Skipped : Jump.Unknown;
        }
    }
}
