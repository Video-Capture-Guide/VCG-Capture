namespace EasyTapeCapture.Core
{
    /// <summary>
    /// Before a recording: when the chosen input has no signal, tries the other one once.
    /// It never runs during a recording, and never acts when the device cannot tell whether there is a signal.
    /// </summary>
    public sealed class InputFinder
    {
        public enum Step { Off, Watching, Trying, Found, Failed, Seen }
        public enum Do { Nothing, Switch, GoBack }
        const double Patience = 3, TryFor = 4, Steady = 1;
        public Step State = Step.Off; double _bad = -1, _good = -1, _from = -1;

        /// <param name="look">False when the person chose the input: that choice is left alone.</param>
        public void Reset(bool look) { State = look ? Step.Watching : Step.Off; Clear(); }
        void Clear() { _bad = _good = _from = -1; }

        public Do Look(bool? signal, double now)
        {
            if (State == Step.Off || State == Step.Seen || State == Step.Found) return Do.Nothing;
            if (_from < 0) _from = now;
            if (signal == true) { _bad = -1; if (_good < 0) _good = now; } else { _good = -1; if (_bad < 0) _bad = now; }
            bool steady = _good >= 0 && now - _good >= Steady;
            if (State == Step.Trying)
            {
                if (steady) { State = Step.Found; return Do.Nothing; }
                if (_good < 0 && now - _from >= TryFor) { State = Step.Failed; Clear(); return Do.GoBack; }
                return Do.Nothing;
            }
            if (signal == null) { if (State == Step.Watching) State = Step.Off; return Do.Nothing; }
            if (steady) { State = Step.Seen; return Do.Nothing; }
            if (State == Step.Watching && _bad >= 0 && now - _bad >= Patience) { State = Step.Trying; Clear(); return Do.Switch; }
            return Do.Nothing;
        }
    }
}
