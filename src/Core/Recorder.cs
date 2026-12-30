using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace EasyTapeCapture.Core
{
    public sealed class RecordOptions
    {
        public string Path; public string TapeName = ""; public string Device = ""; public Timing Timing = Timing.Basic();
        /// <summary>The sound comes from the capture device itself, not from a separate sound card.</summary>
        public bool BuiltInSound = true;
        public int AudioRate = 48000, Channels = 2; public double AudioDelayMs; public string SoundTiming = "Not changed"; public string Levels = "Not adjustable on this device", SoundLevel = "Not adjustable on this device";
    }

    /// <summary>The colour system of the tape. PAL and SECAM have the same picture size and speed.</summary>
    public enum TvStandard { Ntsc, Pal, Secam }

    /// <summary>Takes frames from the capture threads, and encodes and writes them on its own thread.</summary>
    public sealed class Recorder : IFrameSink
    {
        public const int W = 720, MaxH = 576, MaxFrameBytes = W * MaxH * 2;
        /// <summary>One standard at a time for the whole program. Change it only while nothing is being captured or read.</summary>
        public static TvStandard Standard { get; private set; }
        public static int H = 480, FrameBytes = W * 480 * 2, Rate = 30000, Scale = 1001; public static double Fps = 30000.0 / 1001;
        public static void Use(TvStandard s) { Standard = s; bool n = s == TvStandard.Ntsc; H = n ? 480 : 576; FrameBytes = W * H * 2; Rate = n ? 30000 : 25; Scale = n ? 1001 : 1; Fps = (double)Rate / Scale; }
        public static string StandardName { get { return Standard == TvStandard.Ntsc ? "NTSC" : Standard == TvStandard.Pal ? "PAL" : "SECAM"; } }
        /// <summary>Frames that arrived but are not compressed yet.</summary>
        public int Waiting { get { return _queuedVideo; } }
        const int MaxQueued = 90; // three seconds, about 62 MB
        sealed class Item { public VideoFrame V; public byte[] A; public int Len; public double Time; }
        readonly Queue<Item> _q = new Queue<Item>(); readonly Stack<byte[]> _pool = new Stack<byte[]>();
        readonly object _lock = new object(); readonly Thread _t; bool _stop; int _queuedVideo, _busyLost;
        readonly HuffYuvEncoder _enc = new HuffYuvEncoder(W, H); readonly byte[] _buf; readonly AviWriter _avi;
        readonly PcWatch _clock = PcWatch.StartNew(); double _lastCheck; int _lastLen;
        public readonly SyncEngine Sync; public readonly RecordOptions Options; public readonly DateTime Started = DateTime.Now;
        readonly StreamWriter _live; public Action<SyncEvent> OnEvent;
        public Exception Error; public bool Blank; /* the screen was even from start to end */ public long BusyLostTotal; public int DeviceReportedDrops = -1; public string StopReason = "Stopped by you", TimingNote = "", PathNote = ""; readonly TimerCheck _timers = new TimerCheck(); public double TimerSpeed; /* of the PC's fast timer; 1 is right */
        int _peak; long _clipped, _audioSamples;
        public int Peak { get { return _peak; } }
        public double ClippedPercent { get { return _audioSamples == 0 ? 0 : 100.0 * _clipped / _audioSamples; } }
        public long FileBytes { get { try { return _avi.Length; } catch { return 0; } } }
        /// <summary>The longest time the drive took to accept data, in seconds.</summary>
        public double LongestWait { get { return _avi.LongestWait; } }
        public double Seconds { get { return Sync.FramesWritten / Fps; } }

        public Recorder(RecordOptions o)
        {
            Options = o; _buf = new byte[_enc.MaxFrameBytes];
            _avi = new AviWriter(o.Path, W, H, Rate, Scale, _enc.ExtraData, o.AudioRate, o.Channels,
                "INAM", o.TapeName, "ICRD", Started.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture), "ISFT", "VCG Capture 0.10.3", "ICMT", "Device: " + o.Device + ". TV standard: " + StandardName + ". Levels: " + o.Levels + ".");
            Sync = new SyncEngine(this, o.Timing.Effective(o.BuiltInSound), Fps, o.AudioRate, o.Channels, o.AudioDelayMs);
            // The frame log is also written live, so it survives a crash.
            _live = new StreamWriter(new DiskStream(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(o.Path), System.IO.Path.GetFileNameWithoutExtension(o.Path)) + "_frames.csv", FileMode.Create), new System.Text.UTF8Encoding(true));
            _live.AutoFlush = true; _live.WriteLine(Report.CsvHeader);
            Sync.OnEvent = delegate (SyncEvent e) { _live.WriteLine(Report.CsvLine(e)); Action<SyncEvent> h = OnEvent; if (h != null) h(e); };
            _t = new Thread(Run); _t.IsBackground = true; _t.Name = "Writer"; _t.Priority = ThreadPriority.AboveNormal; _t.Start();
        }

        public void PushVideo(byte[] yuy2, double time, bool signal)
        {
            lock (_lock)
            {
                if (_stop || Error != null) return;
                if (_queuedVideo >= MaxQueued) { _busyLost++; BusyLostTotal++; return; }
                byte[] b = _pool.Count > 0 ? _pool.Pop() : new byte[FrameBytes];
                Buffer.BlockCopy(yuy2, 0, b, 0, FrameBytes);
                VideoFrame f = new VideoFrame(); f.Data = b; f.Time = time; f.Signal = signal; f.LostToBusyPc = _busyLost; _busyLost = 0;
                Item i = new Item(); i.V = f; _q.Enqueue(i); _queuedVideo++; Monitor.Pulse(_lock);
            }
        }
        public void PushAudio(byte[] pcm, int len, double time)
        {
            byte[] c = new byte[len]; Buffer.BlockCopy(pcm, 0, c, 0, len);
            Item i = new Item(); i.A = c; i.Len = len; i.Time = time;
            lock (_lock) { if (_stop || Error != null) return; _q.Enqueue(i); Monitor.Pulse(_lock); }
        }

        void Run()
        {
            try
            {
                while (true)
                {
                    Item i;
                    lock (_lock)
                    {
                        while (_q.Count == 0 && !_stop) Monitor.Wait(_lock);
                        if (_q.Count == 0) break;
                        i = _q.Dequeue(); if (i.V != null) _queuedVideo--;
                    }
                    if (i.V != null) Sync.AddVideo(i.V); else { Measure(i.A, i.Len); Sync.AddAudio(i.A, i.Len, i.Time); }
                    double now = _clock.Elapsed.TotalSeconds;
                    if (now - _lastCheck >= 10) { _lastCheck = now; _avi.Checkpoint(); }
                }
                Sync.Finish();
            }
            catch (Exception e) { Error = e; }
            finally { try { _avi.Dispose(); } catch (Exception e) { if (Error == null) Error = e; } try { _live.Close(); } catch (IOException e) { if (Error == null) Error = e; } }
        }
        void Measure(byte[] a, int len)
        {
            for (int i = 0; i + 1 < len; i += 2)
            {
                int s = Math.Abs((int)(short)(a[i] | (a[i + 1] << 8))); if (s > _peak) _peak = s; if (s >= 32700) _clipped++; _audioSamples++;
            }
        }
        void IFrameSink.Video(byte[] d, int copies) { _lastLen = _enc.Encode(d, _buf); for (int i = 0; i < copies; i++) _avi.WriteVideo(_buf, _lastLen); }
        void IFrameSink.Audio(byte[] p, int off, int len) { _avi.WriteAudio(p, off, len); }
        void IFrameSink.Release(VideoFrame f) { lock (_lock) _pool.Push(f.Data); }

        public void Stop() { TimerSpeed = _timers.Speed; lock (_lock) { _stop = true; Monitor.PulseAll(_lock); } _t.Join(); }
    }
}
