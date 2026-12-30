using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace EasyTapeCapture.Core
{
    /// <summary>
    /// A file that is written on its own thread. Writers never wait for the drive until MaxQueued bytes are held in
    /// memory, so a drive that is waking up, or busy for a while, does not cost any frames.
    /// </summary>
    public sealed class DiskStream : Stream
    {
        const int Block = 1 << 20, Small = 1 << 16;
        public static long MaxQueued = 300L << 20; // about 30 seconds of video
#if TESTS
        public static Action<long> BeforeWrite; // lets a test imitate a stalled or failing drive
#endif
        sealed class Op { public long Pos; public byte[] Data; public int Len; public bool Flush; }
        readonly Stream _f; readonly Queue<Op> _q = new Queue<Op>(); readonly Stack<byte[]> _pool = new Stack<byte[]>(); readonly object _lock = new object(); readonly Thread _t;
        byte[] _cur = new byte[Block]; int _n; long _start, _length, _queued, _peak; bool _end, _closed; Exception _error; double _longest; long _busySince; // 0 = idle

        public DiskStream(string path, FileMode mode)
        { _f = new FileStream(path, mode, FileAccess.Write, FileShare.Read, 4096); _t = new Thread(Run); _t.IsBackground = true; _t.Name = "Drive"; _t.Priority = ThreadPriority.AboveNormal; _t.Start(); }

        /// <summary>The longest single wait for the drive, in seconds, including one still going on.</summary>
        public double LongestWait { get { lock (_lock) return Math.Max(_longest, _busySince == 0 ? 0 : (Stopwatch.GetTimestamp() - _busySince) / (double)Stopwatch.Frequency); } }
        public long PeakQueued { get { lock (_lock) return _peak; } }
        public override bool CanRead { get { return false; } } public override bool CanSeek { get { return true; } } public override bool CanWrite { get { return true; } }
        public override long Length { get { return _length; } }
        public override long Position { get { return _start + _n; } set { if (value == _start + _n) return; Seal(); _start = value; } }
        public override long Seek(long o, SeekOrigin from) { Position = from == SeekOrigin.Begin ? o : from == SeekOrigin.Current ? Position + o : _length + o; return Position; }
        public override int Read(byte[] b, int o, int c) { throw new NotSupportedException(); } public override void SetLength(long v) { throw new NotSupportedException(); }

        public override void Write(byte[] b, int off, int count)
        {
            while (count > 0)
            {
                int k = Math.Min(count, Block - _n); Buffer.BlockCopy(b, off, _cur, _n, k); _n += k; off += k; count -= k;
                if (_start + _n > _length) _length = _start + _n; if (_n == Block) Seal();
            }
        }
        /// <summary>Hands what was written so far to the drive thread.</summary>
        void Seal()
        {
            if (_n == 0) return; Op o = new Op(); o.Pos = _start; o.Len = _n;
            if (_n <= Small) { o.Data = new byte[_n]; Buffer.BlockCopy(_cur, 0, o.Data, 0, _n); } else { o.Data = _cur; _cur = null; }
            _start += _n; _n = 0; Add(o); if (_cur == null) _cur = Fresh();
        }
        void Add(Op o)
        {
            lock (_lock)
            {
                while (_error == null && _queued > 0 && _queued + o.Len > MaxQueued) Monitor.Wait(_lock);
                if (_error != null) throw new IOException(_error.Message, _error);
                _q.Enqueue(o); _queued += o.Len; if (_queued > _peak) _peak = _queued; Monitor.PulseAll(_lock);
            }
        }
        byte[] Fresh()
        {
            while (true)
            {
                lock (_lock) if (_pool.Count > 0) return _pool.Pop();
                try { return new byte[Block]; } catch (OutOfMemoryException) { }
                lock (_lock) { if (_pool.Count == 0) { if (_queued == 0) throw new IOException("This PC ran out of memory."); Monitor.Wait(_lock, 100); } } // wait for a block to come back
            }
        }
        /// <summary>Asks for everything so far to reach Windows. Does not wait.</summary>
        public override void Flush() { Seal(); Op o = new Op(); o.Flush = true; Add(o); }

        void Run()
        {
            while (true)
            {
                Op o; lock (_lock) { while (_q.Count == 0 && !_end) Monitor.Wait(_lock); if (_q.Count == 0) return; o = _q.Dequeue(); _busySince = Stopwatch.GetTimestamp(); }
                Exception bad = null;
                try
                {
#if TESTS
                    Action<long> h = BeforeWrite; if (h != null) h(o.Pos);
#endif
                    if (o.Flush) _f.Flush(); else { _f.Position = o.Pos; _f.Write(o.Data, 0, o.Len); }
                }
                catch (Exception e) { bad = e; }
                lock (_lock)
                {
                    _longest = Math.Max(_longest, (Stopwatch.GetTimestamp() - _busySince) / (double)Stopwatch.Frequency); _busySince = 0; _queued -= o.Len;
                    if (o.Data != null && o.Data.Length == Block && _pool.Count < 8) _pool.Push(o.Data);
                    if (bad != null) { _error = bad; _q.Clear(); _queued = 0; } Monitor.PulseAll(_lock); if (bad != null) return;
                }
            }
        }
        /// <summary>Waits until everything is written, then closes the file.</summary>
        protected override void Dispose(bool disposing)
        {
            if (_closed || !disposing) return; _closed = true; Exception e = null;
            try { Seal(); } catch (IOException x) { e = x; }
            lock (_lock) { _end = true; Monitor.PulseAll(_lock); } _t.Join();
            try { _f.Close(); } catch (IOException x) { if (e == null) e = x; }
            if (e == null && _error != null) e = new IOException(_error.Message, _error); if (e != null) throw e;
        }
    }
}
