using System;
using System.Collections.Generic;

namespace EasyTapeCapture.Capture
{
    /// <summary>
    /// What picture and sound share about the device's time stamps.
    /// 1. How long the device took to start. Its time stamps count from then, ours from when we asked. Measured once, on the picture, and used for both alike, so it can never move one against the other.
    /// 2. Whether the stamps prove themselves without this PC's clock: the sound's stamps advance by the length of the sound, and picture and sound are equally far from our clock.
    /// </summary>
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

        readonly object _lock = new object(); double _pic = double.NaN, _snd = double.NaN, _from, _length; bool _running, _steady;
        /// <summary>Picture and sound arrive on different threads.</summary>
        public void Note(bool picture, bool ok, double stamp, double arrival, double length)
        {
            lock (_lock)
            {
                if (!ok) { if (picture) _pic = double.NaN; else { _snd = double.NaN; _running = _steady = false; } return; }
                if (picture) { _pic = arrival - stamp; return; }
                _snd = arrival - stamp; if (!_running) { _running = true; _from = stamp; _length = 0; }
                else if (_length >= 1) { _steady = Math.Abs(stamp - _from - _length) <= 0.2 * _length; _from = stamp; _length = 0; }
                _length += length;
            }
        }
        public bool Proven { get { lock (_lock) return _steady && Math.Abs(_pic - _snd) <= 1.5; } } // not a number is never close
    }

    /// <summary>Decides when a frame or a piece of sound happened: the device's own time stamp, or our clock when the stamps cannot be trusted.</summary>
    public sealed class StampTimer
    {
        readonly StartDelay _start; readonly bool _picture; int _bad; double _last = double.NaN; bool _useArrival, _overruled; public bool UseArrival { get { return _useArrival; } }
        /// <summary>This PC's clock disagreed with the device, but the device was right.</summary>
        public bool Overruled { get { return _overruled; } }
        public StampTimer(StartDelay start, bool picture) { _start = start; _picture = picture; }
        /// <param name="ok">False when the device sent no time stamp.</param><param name="arrival">When it reached us, less its own length for sound.</param><param name="length">Seconds of sound; 0 for a picture.</param>
        public double Time(bool ok, double stamp, double arrival, double length)
        {
            if (_picture) _start.Learn(ok ? arrival - stamp : 0); _start.Note(_picture, ok, stamp, arrival, length);
            if (!_start.Known || _useArrival) return arrival;
            bool follows = ok && stamp > _last && stamp - _last < 1; _last = ok ? stamp : double.NaN; // the next one in line
            double t = stamp + _start.Seconds; if (ok && Math.Abs(arrival - t) <= 1.5) { _bad = 0; return t; }
            if (ok && _start.Proven) { _overruled = true; _bad = 0; return t; }
            // Some drivers send no time stamps, or wrong ones. Switch to our own clock for good if that keeps happening.
            if (++_bad > 10) _useArrival = true; return follows && !_useArrival ? t : arrival; // a sudden jump of our own clock must not move a frame
        }
    }
}
