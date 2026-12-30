using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace EasyTapeCapture.Core
{
    /// <summary>
    /// Does the job of .NET's Stopwatch, but counts with Windows' ordinary millisecond clock.
    /// Stopwatch uses a faster timer whose speed Windows measures once, at start-up. On a real PC it got that wrong: the timer
    /// ran at 64% and the app dropped a third of the frames. The names match Stopwatch, so one can stand in for the other.
    /// </summary>
    public sealed class PcWatch
    {
        [DllImport("winmm.dll")] static extern uint timeGetTime();
        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
        static readonly object Gate = new object(); static readonly uint Precise = timeBeginPeriod(1); static uint _last = timeGetTime(); static long _total = 1;
        /// <summary>Milliseconds; never 0. Windows' own counter starts again every 49 days, this does not.</summary>
        public static long GetTimestamp() { lock (Gate) { uint n = timeGetTime(); _total += unchecked(n - _last); _last = n; return _total; } }
        public const long Frequency = 1000;
        long _from, _before; public static PcWatch StartNew() { PcWatch w = new PcWatch(); w.Start(); return w; }
        public void Start() { if (_from == 0) _from = GetTimestamp(); }
        public void Stop() { if (_from != 0) _before += GetTimestamp() - _from; _from = 0; }
        public TimeSpan Elapsed { get { return TimeSpan.FromMilliseconds(_before + (_from == 0 ? 0 : GetTimestamp() - _from)); } }
    }

    /// <summary>Compares the PC's fast timer with its ordinary clock. They should agree; when they do not, other capture programs may lose sync or frames.</summary>
    public sealed class TimerCheck
    {
        long _fast, _plain; int _bad;
        public TimerCheck() { Mark(); }
        void Mark() { _plain = PcWatch.GetTimestamp(); _fast = Fast(); }
        static long Fast()
        {
            long t = Stopwatch.GetTimestamp();
#if UITEST
            double x; if (double.TryParse(Environment.GetEnvironmentVariable("ETC_TIMER"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out x)) t = (long)(t * x);
#endif
            return t;
        }
        /// <summary>Speed of the fast timer since the start: 1 is right, 0 means it is too soon to say.</summary>
        public double Speed { get { double p = (PcWatch.GetTimestamp() - _plain) / (double)PcWatch.Frequency; return p < 3 ? 0 : (Fast() - _fast) / (double)Stopwatch.Frequency / p; } }
        public static bool IsWrong(double speed) { return speed != 0 && Math.Abs(speed - 1) > 0.02; }
        /// <summary>Call now and then. True once two stretches in a row were wrong, so waking from sleep does not raise a false alarm.</summary>
        public bool Wrong { get { double s = Speed; if (s != 0) { _bad = IsWrong(s) ? Math.Min(2, _bad + 1) : 0; Mark(); } return _bad == 2; } }
        public static string Describe(double speed)
        {
            return speed == 0 ? "Not checked, the recording was too short" : !IsWrong(speed) ? "Normal" : string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "This PC's fast timer ran at {0:0}% of its normal speed. VCG Capture does not use it, but other capture programs may lose frames or sync. Restarting the PC usually clears this.", speed * 100);
        }
    }
}
