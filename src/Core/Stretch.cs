using System;

namespace EasyTapeCapture.Core
{
    /// <summary>Changes the speed of 16-bit sound by a tiny, smoothly varying amount (windowed-sinc interpolation).</summary>
    public sealed class Stretch
    {
        const int Taps = 32, Half = Taps / 2, Phases = 512;
        static readonly float[] Kernel = Build();
        readonly int _ch; short[] _in; int _n; double _pos; byte[] _out = new byte[0]; float[] _k = new float[Taps];
#if TESTS
        public static bool Nearest; // simulated sound carries time stamps, which must not be blended
#endif
        /// <summary>Output samples for each input sample. Above 1 is slower.</summary>
        public double Ratio = 1;
        public byte[] Out { get { return _out; } }

        public Stretch(int channels) { _ch = channels; _in = new short[8192 * channels]; _n = Half - 1; _pos = Half - 1; } // starts with silence, so the first output sample is the first input sample

        static float[] Build()
        {
            float[] k = new float[(Phases + 1) * Taps];
            for (int p = 0; p <= Phases; p++)
            {
                double sum = 0; double[] v = new double[Taps];
                for (int i = 0; i < Taps; i++) { double x = i - (Half - 1) - (double)p / Phases, a = Math.PI * x, s = Math.Abs(x) < 1e-9 ? 1 : Math.Sin(a) / a, w = Math.Abs(x) >= Half ? 0 : Bessel(8 * Math.Sqrt(1 - x * x / (Half * Half))) / Bessel(8); v[i] = s * w; sum += v[i]; }
                for (int i = 0; i < Taps; i++) k[p * Taps + i] = (float)(v[i] / sum);
            }
            return k;
        }
        static double Bessel(double x) { double s = 1, t = 1; for (int i = 1; i < 40; i++) { t *= x * x / (4.0 * i * i); s += t; } return s; }

        /// <summary>Returns the number of bytes ready in Out.</summary>
        public int Run(byte[] pcm, int off, int len)
        {
            int add = len / (2 * _ch), need = (_n + add) * _ch; if (_in.Length < need) Array.Resize(ref _in, need * 2);
            Buffer.BlockCopy(pcm, off, _in, _n * _ch * 2, add * _ch * 2); _n += add;
            double step = 1 / Ratio; int room = (int)((_n - _pos) / step + 4) * _ch * 2, o = 0; if (_out.Length < room) _out = new byte[room];
            while ((int)_pos + Half < _n)
            {
                int b = (int)_pos; double f = (_pos - b) * Phases; int p = (int)f; float m = (float)(f - p); int at = (b - Half + 1) * _ch;
#if TESTS
                if (Nearest) { int q = (_pos - b >= 0.5 ? b + 1 : b) * _ch; for (int c = 0; c < _ch; c++) { short z = _in[q + c]; _out[o++] = (byte)z; _out[o++] = (byte)(z >> 8); } _pos += step; continue; }
#endif
                for (int i = 0; i < Taps; i++) { float a = Kernel[p * Taps + i]; _k[i] = a + (Kernel[(p + 1) * Taps + i] - a) * m; }
                for (int c = 0; c < _ch; c++)
                { float s = 0; for (int i = 0, j = at + c; i < Taps; i++, j += _ch) s += _in[j] * _k[i]; int v = (int)Math.Round(s); v = v > 32767 ? 32767 : v < -32768 ? -32768 : v; _out[o++] = (byte)v; _out[o++] = (byte)(v >> 8); }
                _pos += step;
            }
            int drop = (int)_pos - Half + 1; if (drop > 0) { Array.Copy(_in, drop * _ch, _in, 0, (_n - drop) * _ch); _n -= drop; _pos -= drop; }
            return o;
        }
        /// <summary>The last few samples, which were waiting for the ones after them.</summary>
        public int End() { return Run(new byte[Half * _ch * 2], 0, Half * _ch * 2); }
    }
}
