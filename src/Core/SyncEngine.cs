using System;
using System.Collections.Generic;

namespace EasyTapeCapture.Core
{
    public enum EventKind { Inserted, Dropped, MissingNotReplaced, DriftNotCorrected, SilenceAdded, SignalLost, SignalBack, RepeatedByDevice, ExtraKept, SoundCut, TimingJump }

    public sealed class SyncEvent
    {
        public EventKind Kind; public long Frame; public int Count; public string Cause; public double OffsetMs; public double Milliseconds;
    }

    public sealed class VideoFrame
    {
        public byte[] Data; public double Time; public bool Signal = true; public int LostToBusyPc; public bool Repeat;
    }

    public interface IFrameSink
    {
        void Video(byte[] yuy2, int copies);
        void Audio(byte[] pcm, int offset, int length);
        void Release(VideoFrame f);
    }

    /// <summary>
    /// Places every frame where it belongs. In Basic the recorded sound is the ruler and is never changed.
    /// When the sound is stretched, the ruler is the clock (or the tape's own speed), and the sound is steered to the
    /// frames that were really written; the two never chase each other. Frames are looked at about one second
    /// ahead, so a frame that is merely late is told apart from one that was lost.
    /// </summary>
    public sealed class SyncEngine
    {
        const int Ahead = 30, Tail = 10;
        readonly IFrameSink _out; readonly Timing _t; readonly bool _stretching; Stretch _s; readonly double _fps; readonly int _rate, _align; readonly double _audioShift;
        readonly bool _hasAudio;
        struct Packet { public byte[] Data; public int Off, Len; public double Time; }
        readonly List<VideoFrame> _v = new List<VideoFrame>(); readonly List<Packet> _a = new List<Packet>();
        readonly List<double> _hist = new List<double>();
        bool _started, _signal = true; double _t0, _audioOff; int _offCount; long _slot, _written, _samples, _in, _cut; byte[] _last; double _tape, _headTime = double.MinValue, _told, _jump, _jumpSum; long _jumpFrom, _jumpAt = -1000; string _owed = "";
        public readonly List<SyncEvent> Events = new List<SyncEvent>();
        public Action<SyncEvent> OnEvent;
        public long SkippedAtStart, InsertedFrames, DroppedFrames, MissingFrames, FramesReceived, RepeatedFrames, LongestRepeat; long _repAt; int _rep; readonly List<byte[]> _past = new List<byte[]>();
        public double SilenceSeconds, MaxOffsetMs, SoundCutSeconds, SlowestSound = 1, FastestSound = 1; public int TimingJumps;
        public long FramesWritten { get { return _written; } }
        public long SamplesWritten { get { return _samples; } }
        /// <summary>Whether the choices keep sound and picture matched over a whole tape.</summary>
        public bool Holds { get { return !_hasAudio || _t.Drift == Drift.Sound && _t.Follow || _t.Drift != Drift.None && _t.Repeat && _t.LeaveOut; } }
        double Ruler { get { return _t.Drift == Drift.Frames ? _audioOff : _tape; } }
        double Basis { get { return _hist.Count == 0 ? 0 : Median(_hist, 0, _hist.Count); } }
        /// <summary>Seconds by which the sound in the file runs behind the clock it was recorded with.</summary>
        double SoundLag { get { return _audioOff + (double)(_in - _samples) / _rate; } }
        /// <summary>How far the picture in the file is ahead of the sound, whatever the choices are.</summary>
        public double CurrentOffsetMs { get { return _hasAudio ? (Ruler + (Basis + _slot - _written) / _fps - SoundLag) * 1000 : (Basis + _slot - _written) * 1000 / _fps; } }

        public SyncEngine(IFrameSink sink, Timing effective, double fps, int audioRate, int channels, double audioDelayMs)
        { _out = sink; _t = effective; _fps = fps; _rate = audioRate; _hasAudio = audioRate > 0; _stretching = _hasAudio && _t.Drift == Drift.Sound; if (_stretching) _s = new Stretch(channels); _align = channels * 2; _audioShift = audioDelayMs / 1000; }

        static double Median(List<double> l, int from, int n)
        { double[] t = new double[n]; l.CopyTo(from, t, 0, n); Array.Sort(t); return n % 2 == 1 ? t[n / 2] : (t[n / 2] + t[n / 2 - 1]) / 2; }

        void Log(EventKind k, int count, string cause, double offFrames, double ms)
        {
            FlushRepeats(); Add(k, _written, count, cause, offFrames, ms);
        }
        void Add(EventKind k, long frame, int count, string cause, double offFrames, double ms)
        {
            SyncEvent e = new SyncEvent(); e.Kind = k; e.Frame = frame; e.Count = count; e.Cause = cause; e.OffsetMs = offFrames * 1000 / _fps; e.Milliseconds = ms;
            Events.Add(e); if (OnEvent != null) OnEvent(e);
        }

        public void AddVideo(VideoFrame f)
        {
            FramesReceived++; // the newest queued frame is always the one received just before this one
            f.Repeat = f.Signal && _v.Count > 0 && Same(_v[_v.Count - 1].Data, f.Data) && !Plain(f.Data); _v.Add(f); Pump(false);
        }
        /// <summary>Tape noise makes every real frame different, so an exact match was made by the device or its driver. Stops at the first difference.</summary>
        static unsafe bool Same(byte[] a, byte[] b)
        {
            int n = a.Length; if (n != b.Length) return false;
            fixed (byte* p = a, q = b) { int i = 0; for (; i + 8 <= n; i += 8) if (*(ulong*)(p + i) != *(ulong*)(q + i)) return false; for (; i < n; i++) if (p[i] != q[i]) return false; }
            return true;
        }
        /// <summary>A blank or single-colour screen, which can repeat exactly without anything being wrong.</summary>
        static bool Plain(byte[] d)
        { double s = 0, q = 0; int n = 0; for (int i = 0; i < d.Length; i += 194) { s += d[i]; q += d[i] * d[i]; n++; } s /= n; return q / n - s * s < 16; }
        void FlushRepeats()
        {
            if (_rep == 0) return; int n = _rep; _rep = 0; RepeatedFrames += n; if (n > LongestRepeat) LongestRepeat = n;
            Add(EventKind.RepeatedByDevice, _repAt, n, n >= 30 ? "The device froze the picture, or sent a still picture of its own" : "The device sent the same frame again (exact copy)", 0, 0);
        }

        /// <param name="time">Clock time of the first sample in the packet.</param>
        public void AddAudio(byte[] data, int len, double time)
        {
            if (!_hasAudio) return;
            Packet p; p.Data = data; p.Off = 0; p.Len = len - len % _align; p.Time = time + _audioShift;
            if (p.Len > 0) { _a.Add(p); Pump(false); }
        }

        bool TryStart(bool final)
        {
            if (_v.Count == 0) return false;
            if (_v.Count < Ahead && !final) return false;
            bool sound = _hasAudio && _a.Count > 0;
            if (_hasAudio && !sound && !final && _v[_v.Count - 1].Time - _v[0].Time < 3) return false; // give the sound 3 s to appear
            if (sound)
            {
                while (_v.Count > 1 && _v[0].Time < _a[0].Time) { SkippedAtStart++; _out.Release(_v[0]); _v.RemoveAt(0); }
                if (_v.Count < Ahead && !final) return false;
            }
            int n = Math.Min(Ahead, _v.Count); List<double> s = new List<double>();
            for (int i = 0; i < n; i++) s.Add(_v[i].Time - i / _fps);
            s.Sort(); _t0 = s[n / 4]; // lower quartile: late frames are common, early ones are not
            _started = true; return true;
        }

        void Pump(bool final)
        {
            if (!_started && !TryStart(final)) return;
            if (!_stretching) PumpAudio(final);
            while (_v.Count > (final ? 0 : Ahead)) StepVideo();
            if (_stretching) PumpAudio(final);
        }

        void PumpAudio(bool final)
        {
            while (_a.Count > 0)
            {
                Packet p = _a[0]; double dur = (double)(p.Len / _align) / _rate;
                double newest = _a[_a.Count - 1].Time;
                if (!final && newest - p.Time < 0.5) return;
                // Stretched sound waits for the picture, so a gap in the picture is known before its sound is written.
                if (_stretching && !final && p.Time + dur > _headTime && newest - p.Time < 60) return;
                _a.RemoveAt(0);
                if (_in == 0 && _offCount == 0 && p.Time < _t0)
                { // trim sound recorded before the first frame
                    int cut = Math.Min(p.Len / _align, (int)Math.Round((_t0 - p.Time) * _rate));
                    p.Off += cut * _align; p.Len -= cut * _align; p.Time += (double)cut / _rate;
                    if (p.Len == 0) continue;
                    dur = (double)(p.Len / _align) / _rate;
                }
                // How far the clock is ahead of the sound written so far; the minimum over the queue ignores late packets.
                double ahead = p.Time - _t0 - (double)_in / _rate, min = ahead, sum = dur;
                foreach (Packet q in _a) { min = Math.Min(min, q.Time - _t0 - (double)_in / _rate - sum); sum += (double)(q.Len / _align) / _rate; }
                double gap = min - _audioOff;
                if (gap > 0.08)
                {
                    long add = (long)(gap * _rate); Silence(add); SilenceSeconds += (double)add / _rate;
                    Log(EventKind.SilenceAdded, 0, _in == add ? "The sound started late" : "The device stopped sending sound", 0, gap * 1000);
                    ahead -= (double)add / _rate;
                }
                if (Math.Abs(ahead - _audioOff) < 0.5) { _offCount = Math.Min(_offCount + 1, Math.Max(1, (int)(5 / Math.Max(dur, 0.001)))); _audioOff += (ahead - _audioOff) / _offCount; }
                if (_stretching && !Steer(ref p, dur)) continue;
                Put(p.Data, p.Off, p.Len);
            }
        }
        void Put(byte[] d, int off, int len)
        {
            _in += len / _align; if (_s == null) { _out.Audio(d, off, len); _samples += len / _align; return; }
            int n = _s.Run(d, off, len); if (n > 0) { _out.Audio(_s.Out, 0, n); _samples += n / _align; }
        }
        /// <summary>Sets the speed of the sound. Returns false when the whole packet belongs to a long gap in the picture and is left out.</summary>
        bool Steer(ref Packet p, double dur)
        {
            const double Most = 0.01, Jump = 0.2; long debt = _slot - _written; if (debt > 0 && _t.Repeat) debt = 0; // copies still to come
            double e = (_t.Follow ? _tape + (Basis + debt) / _fps : 0) - SoundLag; // above zero: the sound must hurry
            if (_cut == 0 && _written > 0 && e > Jump) { _cut = (long)(e * _rate); SoundCutSeconds += e; Log(EventKind.SoundCut, 0, "Many frames are missing here, so their sound was left out too", e * _fps, e * 1000); }
            else if (_cut == 0 && _written > 0 && e < -Jump) { long add = (long)(-e * _rate); byte[] z = new byte[add * _align]; _samples += add; _out.Audio(z, 0, z.Length); SilenceSeconds -= e; Log(EventKind.SilenceAdded, 0, "Many extra frames were kept here", e * _fps, -e * 1000); e = 0; }
            if (_cut > 0) { int n = (int)Math.Min(_cut, p.Len / _align); _cut -= n; _in += n; p.Off += n * _align; p.Len -= n * _align; if (p.Len == 0) return false; e = 0; }
            double want = 1 - Math.Max(-Most, Math.Min(Most, e * 0.1)), slew = dur * Most; // gentle: full speed change takes a second
            _s.Ratio += Math.Max(-slew, Math.Min(slew, want - _s.Ratio)); if (_s.Ratio > SlowestSound) SlowestSound = _s.Ratio; if (_s.Ratio < FastestSound) FastestSound = _s.Ratio;
            return true;
        }
        void Silence(long samples)
        {
            byte[] z = new byte[(int)Math.Min(samples, _rate / 10) * _align]; if (z.Length == 0) return;
            while (samples > 0) { int n = (int)Math.Min(samples, z.Length / _align); Put(z, 0, n * _align); samples -= n; }
        }

        double Error(int i) { return (_v[i].Time - _t0 - Ruler) * _fps - (_slot + i); }

        void StepVideo()
        {
            VideoFrame f = _v[0]; if (_slot > _written && _t.Repeat && _last != null) Insert(_owed, 0); // more was missing than may be repeated in a row
            if (f.Signal != _signal)
            {
                _signal = f.Signal;
                Log(_signal ? EventKind.SignalBack : EventKind.SignalLost, 0, _signal ? "The tape signal came back" : "The device lost the tape signal", 0, 0);
            }
            double head = Error(0), basis = Basis; _headTime = f.Time;
            int n = Math.Min(Tail, _v.Count); List<double> last = new List<double>();
            for (int i = _v.Count - n; i < _v.Count; i++) last.Add(Error(i));
            double tail = Median(last, 0, n), step = tail - basis, first = head - basis;

            if (_slot > 0 && first >= 0.5 && step >= 0.6)
            {
                int k = Math.Max(1, (int)Math.Round(Math.Min(step, first)));
                Jump j = f.LostToBusyPc > 0 || !_signal ? Jump.Unknown : LookAtGap();
                string why = f.LostToBusyPc > 0 ? "This PC was too busy to keep up" : !_signal ? "Tape signal lost" : j == Jump.Skipped ? "Lost before reaching this app (the movement jumps here)" : j == Jump.None ? "Timing correction only. No picture was lost here" : "Possibly lost before reaching this app (timing gap; the picture cannot confirm it)";
                if (j != Jump.None) MissingFrames += k; Fill(k, why, head, j == Jump.None); _jump = 0;
            }
            else if (_slot > 0 && first <= -0.5 && step <= -0.6) { _jump = 0; if (Skip(f, "Extra frame sent by the device", head, false)) return; }
            else if (!_t.Follow && _hist.Count >= Ahead / 2 && basis >= 0.75 && tail >= 0.75) { if (_t.Repeat) Fill(1, Slow(1), basis, true); else _slot++; Shift(-1); }
            else if (!_t.Follow && _hist.Count >= Ahead / 2 && basis <= -0.75 && tail <= -0.75) { if (_t.LeaveOut) { if (Skip(f, Slow(-1), basis, true)) return; } else { _slot--; Shift(1); } }
            LookForJump();

            _hist.Add(Error(0)); if (_hist.Count > Ahead) _hist.RemoveAt(0);
            if (!f.Repeat) FlushRepeats(); else if (_rep++ == 0) _repAt = _written;
            _out.Video(f.Data, 1); _written++; _slot++; Keep(f.Data);
            if (_t.Follow) { double by = Basis / 300; _tape += by / _fps; Shift(-by); } // ten seconds to settle, so a lost frame still stands out
            double now = CurrentOffsetMs, o = Math.Abs(now); if (o > MaxOffsetMs) MaxOffsetMs = o;
            if (!Holds) { double slip = now * _fps / 1000 - _told; if (Math.Abs(slip) >= 1) { int k = slip > 0 ? 1 : -1; _told += k; Log(EventKind.DriftNotCorrected, k, "Picture and sound slipped one frame further apart", now * _fps / 1000, 0); } }
            _out.Release(f); _v.RemoveAt(0);
        }
        void Keep(byte[] d)
        { // the last few frames, for repeating one and for judging movement
            byte[] b; if (_past.Count < 6) b = new byte[d.Length]; else { b = _past[0]; _past.RemoveAt(0); } Buffer.BlockCopy(d, 0, b, 0, d.Length); _past.Add(b); _last = b;
        }
        Jump LookAtGap() { List<byte[]> next = new List<byte[]>(); for (int i = 0; i < _v.Count && i < 6; i++) next.Add(_v[i].Data); return Motion.Look(_past, next); }
        void Shift(double by) { for (int i = 0; i < _hist.Count; i++) _hist[i] += by; }

        /// <summary>A sudden change in the timing that is too small to be a whole frame. Both sides are medians, so late frames do not count.</summary>
        void LookForJump()
        {
            double d = 0, limit = 1;
            if (_hist.Count == Ahead && _v.Count >= Ahead)
            {
                List<double> next = new List<double>(), off = new List<double>(); for (int i = 0; i < Ahead; i++) next.Add(Error(i)); double was = Basis; foreach (double h in _hist) off.Add(Math.Abs(h - was));
                d = Median(next, 0, Ahead) - was; limit = 0.25 + Median(off, 0, Ahead);
            }
            if (Math.Abs(d) >= (_jump == 0 ? limit : limit * 0.6)) { if (_jump == 0) _jumpFrom = _written; if (Math.Abs(d) > Math.Abs(_jump)) _jump = d; return; }
            if (_jump == 0) return; double j = _jump; _jump = 0; if (Math.Abs(j) >= 1) return; // whole frames are listed as missing or extra
            long at = (_jumpFrom + _written) / 2; _jumpSum += j; _jumpAt = at; TimingJumps++; FlushRepeats(); Add(EventKind.TimingJump, at, 0, "The tape's timing moved by part of a frame, usually at a channel change or a join between recordings", j, j * 1000 / _fps);
        }
        /// <summary>Why a frame is due although none was lost.</summary>
        string Slow(int sign)
        {
            double sum = (_jumpSum + _jump) * sign; bool near = _jump * sign > 0 || _written - _jumpAt < 90 && _jumpSum * sign > 0; _jumpSum = Math.Max(0, sum - 1) * sign - _jump;
            return near ? "Timing jump on the tape, usually a channel change or a join between recordings" : sum >= 0.5 ? "Timing jumps on the tape added up to one frame" : "Tape and sound clocks drifted apart";
        }
        void Insert(string why, double off)
        {
            int n = (int)Math.Min(_slot - _written, _t.MaxRepeat); Log(EventKind.Inserted, n, why, off, 0); _owed = why;
            if (_last != null) { _out.Video(_last, n); _written += n; InsertedFrames += n; }
        }
        void Fill(int k, string why, double off, bool nothingLost)
        {
            if (_t.Repeat) { _slot += k; if (_slot > _written) Insert(why, off); return; }
            Log(nothingLost ? EventKind.DriftNotCorrected : EventKind.MissingNotReplaced, k, why, off, 0); _told += k;
            if (_t.Follow) _tape += k / _fps; else _slot += k; // following the tape: the picture simply goes on from here
        }
        /// <summary>Returns true when the frame was left out.</summary>
        bool Skip(VideoFrame f, string why, double off, bool drift)
        {
            if (_t.LeaveOut && _slot <= _written)
            { if (drift) Shift(1); Log(EventKind.Dropped, 1, why, off, 0); DroppedFrames++; _out.Release(f); _v.RemoveAt(0); return true; }
            if (drift) Shift(1); Log(EventKind.ExtraKept, 1, why, off, 0); _told--;
            if (_t.Follow) _tape -= 1 / _fps; else _slot--;
            return false;
        }

        /// <summary>Writes what is still queued and makes picture and sound end together.</summary>
        public void Finish()
        {
            Pump(true); FlushRepeats();
            if (!_hasAudio || _written == 0) return;
            if (_s != null) { int n = _s.End(); if (n > 0) { _out.Audio(_s.Out, 0, n); _samples += n / _align; } _s = null; }
            double diff = _written / _fps - (double)_samples / _rate; if (!Holds && diff < 0) diff = Math.Min(0, diff + Math.Max(0, CurrentOffsetMs / 1000)); // a slip that was left alone is not a picture that stopped early
            if (diff > 0) { Silence((long)(diff * _rate)); if (diff > 0.2) { SilenceSeconds += diff; Log(EventKind.SilenceAdded, 0, "The sound ended before the picture", 0, diff * 1000); } }
            else if (diff < -0.2 && _t.Repeat) { int k = (int)Math.Round(-diff * _fps); MissingFrames += k; Fill(k, "The picture stopped before the sound", 0, false); }
        }
    }
}
