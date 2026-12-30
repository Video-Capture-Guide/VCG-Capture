using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace EasyTapeCapture.Core
{
    /// <summary>
    /// OpenDML AVI writer (HuffYUV video + PCM audio) with no 2/4 GB limit.
    /// Checkpoint() rewrites the headers, so a crash costs only what came after the last one.
    /// </summary>
    public sealed class AviWriter : IDisposable
    {
        const int MaxSuper = 4096;                 // index blocks per stream
        const long SegmentLimit = 1000L << 20;     // new RIFF part about every 1 GB
        sealed class Track
        {
            public string Tag, IxTag; public long SuperPos, HeaderLenPos; public int SuperCount;
            public List<long> Pos = new List<long>(); public List<int> Size = new List<int>();
            public long Total; public int Max;
        }
        struct Old { public bool Video; public long Pos; public int Size; }

        readonly DiskStream _f; readonly BinaryWriter _w;
        readonly Track _v = new Track(), _a = new Track();
        readonly bool _hasAudio; readonly int _align;
        long _riff, _movi, _avihFrames, _dmlhFrames, _firstFrames; bool _first = true, _closed;
        List<Old> _idx1 = new List<Old>();
        public long VideoFrames { get { return _v.Total; } }
        public long AudioFrames { get { return _a.Total; } }
        public long Length { get { return _f.Length; } } public double LongestWait { get { return _f.LongestWait; } }
        public bool IndexNearlyFull { get { return _v.SuperCount > MaxSuper - 8; } }

        public AviWriter(string path, int w, int h, int rate, int scale, byte[] extra, int audioRate, int channels, params string[] info)
        {
            _hasAudio = audioRate > 0; _align = channels * 2;
            _f = new DiskStream(path, FileMode.CreateNew);
            _w = new BinaryWriter(_f);
            _v.Tag = "00dc"; _v.IxTag = "ix00"; _a.Tag = "01wb"; _a.IxTag = "ix01";
            _riff = 0; Cc("RIFF"); _w.Write(0); Cc("AVI ");
            long hdrl = BeginList("hdrl");
            Cc("avih"); _w.Write(56);
            _w.Write((int)(1000000L * scale / rate)); _w.Write(0); _w.Write(0);
            _w.Write(0x10 | 0x100); _avihFrames = _f.Position; _w.Write(0); _w.Write(0);
            _w.Write(_hasAudio ? 2 : 1); _w.Write(w * h * 2); _w.Write(w); _w.Write(h);
            for (int i = 0; i < 4; i++) _w.Write(0);

            long strl = BeginList("strl");
            Strh(_v, "vids", "HFYU", scale, rate, w * h * 2, 0, w, h);
            Cc("strf"); _w.Write(40 + extra.Length); _w.Write(40 + extra.Length); _w.Write(w); _w.Write(h);
            _w.Write((short)1); _w.Write((short)16); Cc("HFYU"); _w.Write(w * h * 2);
            _w.Write(0); _w.Write(0); _w.Write(0); _w.Write(0); _w.Write(extra);
            Super(_v);
            Cc("vprp"); _w.Write(68 + 32); // 4:3 display shape, interlaced; 525 lines with the bottom field first, or 625 with the top field first
            bool tall = h == 576; _w.Write(0); _w.Write(tall ? 1 : 2); _w.Write((int)Math.Round((double)rate / scale)); _w.Write(tall ? 864 : 858); _w.Write(tall ? 625 : 525);
            _w.Write((4 << 16) | 3); _w.Write(w); _w.Write(h); _w.Write(2);
            for (int fld = 0; fld < 2; fld++)
            { _w.Write(h / 2); _w.Write(w); _w.Write(h / 2); _w.Write(w); _w.Write(0); _w.Write(0); _w.Write((fld == 0) != tall ? 1 : 0); _w.Write(0); }
            EndList(strl);
            if (_hasAudio)
            {
                strl = BeginList("strl");
                Strh(_a, "auds", null, _align, audioRate * _align, audioRate * _align, _align, 0, 0);
                Cc("strf"); _w.Write(18); _w.Write((short)1); _w.Write((short)channels); _w.Write(audioRate);
                _w.Write(audioRate * _align); _w.Write((short)_align); _w.Write((short)16); _w.Write((short)0);
                Super(_a); EndList(strl);
            }
            long odml = BeginList("odml"); Cc("dmlh"); _w.Write(4); _dmlhFrames = _f.Position; _w.Write(0); EndList(odml);
            EndList(hdrl);
            if (info.Length > 1)
            { // pairs of tag and text, shown by MediaInfo, VLC and file properties
                long inf = BeginList("INFO");
                for (int i = 0; i + 1 < info.Length; i += 2)
                { byte[] t = Encoding.UTF8.GetBytes((info[i + 1] ?? "") + "\0"); Cc(info[i]); _w.Write(t.Length); _w.Write(t); if ((t.Length & 1) != 0) _w.Write((byte)0); }
                EndList(inf);
            }
            _movi = BeginList("movi");
        }

        void Cc(string s) { _w.Write(Encoding.ASCII.GetBytes(s)); }
        long BeginList(string t) { Cc("LIST"); long p = _f.Position; _w.Write(0); Cc(t); return p; }
        void EndList(long p) { Patch(p, (int)(_f.Position - p - 4)); }
        void Patch(long p, int v) { long c = _f.Position; _f.Position = p; _w.Write(v); _f.Position = c; }
        void Strh(Track t, string type, string h, int scale, int rate, int buf, int ss, int w, int ht)
        {
            Cc("strh"); _w.Write(56); Cc(type); if (h == null) _w.Write(0); else Cc(h);
            _w.Write(0); _w.Write(0); _w.Write(0); _w.Write(scale); _w.Write(rate); _w.Write(0);
            t.HeaderLenPos = _f.Position; _w.Write(0); _w.Write(buf); _w.Write(-1); _w.Write(ss);
            _w.Write((short)0); _w.Write((short)0); _w.Write((short)w); _w.Write((short)ht);
        }
        void Super(Track t)
        {
            Cc("indx"); _w.Write(24 + MaxSuper * 16); t.SuperPos = _f.Position;
            _w.Write((short)4); _w.Write((byte)0); _w.Write((byte)0); _w.Write(0); Cc(t.Tag);
            _w.Write(new byte[12 + MaxSuper * 16]);
        }

        void Chunk(Track t, byte[] data, int off, int len, int units)
        {
            if (_f.Position - _riff > SegmentLimit) NextSegment();
            long p = _f.Position;
            Cc(t.Tag); _w.Write(len); _w.Write(data, off, len); if ((len & 1) != 0) _w.Write((byte)0);
            t.Pos.Add(p + 8); t.Size.Add(len); t.Total += units; if (len > t.Max) t.Max = len;
            if (_first) { Old o; o.Video = t == _v; o.Pos = p; o.Size = len; _idx1.Add(o); if (o.Video) _firstFrames++; }
        }
        public void WriteVideo(byte[] data, int len) { Chunk(_v, data, 0, len, 1); }
        public void WriteAudio(byte[] data, int off, int len) { if (_hasAudio && len > 0) Chunk(_a, data, off, len, len / _align); }

        void FlushIndex(Track t)
        {
            if (t.Pos.Count == 0) return;
            if (t.SuperCount >= MaxSuper) throw new IOException("The recording reached its maximum length.");
            long p = _f.Position, b = t.Pos[0]; int n = t.Pos.Count, size = 24 + n * 8, dur = 0;
            Cc(t.IxTag); _w.Write(size); _w.Write((short)2); _w.Write((byte)0); _w.Write((byte)1);
            _w.Write(n); Cc(t.Tag); _w.Write(b); _w.Write(0);
            for (int i = 0; i < n; i++)
            { _w.Write((int)(t.Pos[i] - b)); _w.Write(t.Size[i]); dur += t == _v ? 1 : t.Size[i] / _align; }
            long c = _f.Position;
            _f.Position = t.SuperPos + 24 + t.SuperCount * 16; _w.Write(p); _w.Write(size + 8); _w.Write(dur);
            t.SuperCount++; Patch(t.SuperPos + 4, t.SuperCount);
            _f.Position = c; t.Pos.Clear(); t.Size.Clear();
        }

        /// <summary>Makes the file on disk complete and playable up to this point.</summary>
        public void Checkpoint()
        {
            FlushIndex(_v); if (_hasAudio) FlushIndex(_a);
            Patch(_movi, (int)(_f.Position - _movi - 4)); Patch(_riff + 4, (int)(_f.Position - _riff - 8));
            Patch(_avihFrames, (int)_firstFrames); Patch(_dmlhFrames, (int)_v.Total);
            Patch(_v.HeaderLenPos, (int)_v.Total); Patch(_v.HeaderLenPos + 4, _v.Max);
            if (_hasAudio) { Patch(_a.HeaderLenPos, (int)_a.Total); Patch(_a.HeaderLenPos + 4, _a.Max); }
            _f.Flush();
        }
        void EndSegment()
        {
            Checkpoint();
            if (!_first) return;
            Cc("idx1"); _w.Write(_idx1.Count * 16);
            foreach (Old o in _idx1) { Cc(o.Video ? _v.Tag : _a.Tag); _w.Write(0x10); _w.Write((int)(o.Pos - _movi - 4)); _w.Write(o.Size); }
            Patch(_riff + 4, (int)(_f.Position - _riff - 8)); _idx1 = null; _first = false;
        }
        void NextSegment()
        {
            EndSegment();
            _riff = _f.Position; Cc("RIFF"); _w.Write(0); Cc("AVIX"); _movi = BeginList("movi");
        }
        public void Dispose()
        {
            if (_closed) return; _closed = true;
            try { EndSegment(); _w.Flush(); } finally { _f.Close(); }
        }
    }
}
