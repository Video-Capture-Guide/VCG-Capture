using System;
using System.Collections.Generic;

namespace EasyTapeCapture.Capture
{
    /// <summary>How long the device took to start. Its time stamps count from then, ours from when we asked. Measured once, on the picture, and used for picture and sound alike, so it can never move one against the other.</summary>
    public sealed class StartDelay
    {
        const int Frames = 10; readonly List<double> _seen = new List<double>(); volatile bool _known; double _seconds;
        public bool Known { get { return _known; } } public double Seconds { get { return _known ? _seconds : 0; } }
        public void Learn(double behind)
        {
            if (_known) return; _seen.Add(behind); if (_seen.Count < Frames) return;
            _seen.Sort(); double m = _seen[Frames / 2]; _seconds = Math.Abs(m) > 1 ? m : 0; // a small delay needs no help
            _known = true;
        }
    }

    /// <summary>Decides when a frame or a piece of sound happened: the device's own time stamp, or our clock when the stamps cannot be trusted.</summary>
    public sealed class StampTimer
    {
        readonly StartDelay _start; readonly bool _picture; int _bad; bool _useArrival; public bool UseArrival { get { return _useArrival; } }
        public StampTimer(StartDelay start, bool picture) { _start = start; _picture = picture; }
        /// <param name="ok">False when the device sent no time stamp.</param><param name="arrival">When it reached us, less its own length for sound.</param>
        public double Time(bool ok, double stamp, double arrival)
        {
            if (_picture) _start.Learn(ok ? arrival - stamp : 0);
            if (!_start.Known || _useArrival) return arrival;
            double t = stamp + _start.Seconds; if (ok && Math.Abs(arrival - t) <= 1.5) return t;
            // Some drivers send no time stamps, or wrong ones. Switch to our own clock for good if that keeps happening.
            if (++_bad > 10) _useArrival = true; return arrival;
        }
    }
}
