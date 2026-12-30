using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Threading;
using EasyTapeCapture.Core;

namespace EasyTapeCapture.Capture
{
    public sealed class DeviceInfo { public string Name; public string Id; /* Windows' number for a recording device, or -1 */ public int Wave = -1; internal IMoniker Moniker; public override string ToString() { return Name; } }
    /// <summary>YUY2 frame, 720x480 or 720x576. The buffer is only valid during the call.</summary>
    public delegate void VideoArrived(byte[] yuy2, double time);
    public delegate void AudioArrived(byte[] pcm, int length, double time);

    public interface ISource : IDisposable
    {
        event VideoArrived Video; event AudioArrived Audio;
        string Name { get; } int AudioRate { get; } int Channels { get; }
        /// <summary>True, false, or null when the device cannot tell.</summary>
        bool? HasSignal(); int DriverDrops(); bool Lost(); string TimingNote { get; } /// <summary>How the picture reached the app, for the report.</summary>
        string PathNote { get; }
        /// <summary>True when the device offers both S-Video and Composite.</summary>
        bool CanSwitch { get; }
        /// <summary>Null when the device has no adjustable brightness and contrast.</summary>
        ILevels Levels { get; }
        /// <summary>The device's recording volume, or null when it has none.</summary>
        ISoundLevel SoundLevel { get; } /// <summary>Why there is no volume, for the report.</summary>
        string NoLevel { get; }
        void Start();
    }

    /// <summary>The sound would not open. Details says what was tried and what the device answered.</summary>
    public sealed class NoSoundException : InvalidOperationException { public string Details = ""; public NoSoundException(string m) : base(m) { } }

    public sealed class DeviceSource : ISource
    {
        public event VideoArrived Video; public event AudioArrived Audio;
        readonly List<object> _com = new List<object>(); readonly PcWatch _clock = new PcWatch();
        IMediaControl _control; IMediaEvent _events; IBaseFilter _filter; ICaptureGraphBuilder2 _builder; IGraphBuilder _graph; IAMAnalogVideoDecoder _decoder; IAMDroppedFrames _drops; IAMCrossbar _xbar;
        Grab _vg, _ag; StartDelay _start = new StartDelay(); bool _lost; string _name; int _rate, _channels;
        public string Name { get { return _name; } } public int AudioRate { get { return _rate; } } public int Channels { get { return _channels; } }
        public string TimingNote { get { return (_vg.UseArrival ? "Picture: timed by this PC. " : "Picture: timed by the device. ") + (_ag == null ? "" : _ag.UseArrival ? "Sound: timed by this PC." : "Sound: timed by the device.") + string.Format(System.Globalization.CultureInfo.InvariantCulture, " Average delay after the time stamp: picture {0:0} ms", _vg.Delay * 1000) + (_ag == null ? "." : string.Format(System.Globalization.CultureInfo.InvariantCulture, ", sound {0:0} ms in blocks of {1:0} ms.", _ag.Delay * 1000, _ag.Span * 1000)) + (_start.Seconds == 0 ? "" : string.Format(System.Globalization.CultureInfo.InvariantCulture, " The device started {0:0.0} s late, which was allowed for.", _start.Seconds)) + (_vg.Overruled || _ag != null && _ag.Overruled ? " This PC's clock disagreed with the device. The device's time stamps proved right and were kept." : "") + _soundNote; } }

        string _path = ""; public string PathNote { get { return _path; } }
        /// <summary>Walks back from our grabber to the device and names whatever is in between.</summary>
        string Trace(IBaseFilter grabber, bool uyvy)
        {
            try
            {
                string between = "", pin = ""; IntPtr at = Marshal.GetIUnknownForObject(grabber), dev = Marshal.GetIUnknownForObject(_filter);
                try
                {
                    for (int hop = 0; hop < 10; hop++)
                    {
                        IntPtr next = Upstream(at, out pin); if (next == IntPtr.Zero) return ""; Marshal.Release(at); at = next;
                        if (at == dev) return "Directly from the device's \"" + pin + "\" output, 720x" + Recorder.H + " " + (uyvy ? "UYVY (same values, reordered to YUY2)" : "YUY2") + (between == "" ? ", with no conversion in between." : ", through" + between + ".");
                        IntPtr info = Marshal.AllocCoTaskMem(272); string name = "another filter"; try { IBaseFilter f = (IBaseFilter)Marshal.GetObjectForIUnknown(at); if (f.QueryFilterInfo(info) == 0) { name = Marshal.PtrToStringUni(info); IntPtr g = Marshal.ReadIntPtr(info, 256); if (g != IntPtr.Zero) Marshal.Release(g); } } finally { Marshal.FreeCoTaskMem(info); }
                        between = " " + name + (between == "" ? "" : " and" + between);
                    }
                    return "";
                }
                finally { Marshal.Release(at); Marshal.Release(dev); }
            }
            catch (Exception) { return ""; } // only a note for the report; never a reason to stop
        }
        static IntPtr Upstream(IntPtr filter, out string pin)
        {
            pin = ""; IntPtr e; if (((IBaseFilter)Marshal.GetObjectForIUnknown(filter)).EnumPins(out e) != 0) return IntPtr.Zero; IPin p, q; PinInfo i;
            IEnumPins pins = (IEnumPins)Marshal.GetObjectForIUnknown(e); Marshal.Release(e);
            while (pins.Next(1, out p, IntPtr.Zero) == 0)
            {
                if (p.QueryPinInfo(out i) != 0) continue; if (i.Filter != IntPtr.Zero) Marshal.Release(i.Filter); if (i.Dir != 0 || p.ConnectedTo(out q) != 0) continue; // inputs only
                if (q.QueryPinInfo(out i) != 0) return IntPtr.Zero; pin = i.Name; IntPtr u; Guid id = new Guid("00000000-0000-0000-C000-000000000046"); Marshal.QueryInterface(i.Filter, ref id, out u); Marshal.Release(i.Filter); return u;
            }
            return IntPtr.Zero;
        }
        ILevels _levels; public ILevels Levels { get { return _levels; } } bool _both; public bool CanSwitch { get { return _both; } }
        sealed class ProcAmp : ILevels
        {
            readonly IAMVideoProcAmp _p; readonly LevelRange _b, _c; public LevelRange Brightness { get { return _b; } } public LevelRange Contrast { get { return _c; } }
            ProcAmp(IAMVideoProcAmp p, LevelRange b, LevelRange c) { _p = p; _b = b; _c = c; }
            public static ProcAmp From(object filter)
            { IAMVideoProcAmp p = filter as IAMVideoProcAmp; if (p == null) return null; LevelRange b = Range(p, 0), c = Range(p, 1); return b == null || c == null ? null : new ProcAmp(p, b, c); }
            static LevelRange Range(IAMVideoProcAmp p, int prop)
            { int f; LevelRange r = new LevelRange(); if (p.GetRange(prop, out r.Min, out r.Max, out r.Step, out r.Normal, out f) != 0 || r.Max <= r.Min) return null; if (r.Step < 1) r.Step = 1; return r; }
            public void Get(out int b, out int c) { int f; if (_p.Get(0, out b, out f) != 0) b = _b.Normal; if (_p.Get(1, out c, out f) != 0) c = _c.Normal; }
            public void Set(int b, int c) { _p.Set(0, _b.Fit(b), 2); _p.Set(1, _c.Fit(c), 2); }
        }

        public static List<DeviceInfo> List(bool video)
        {
            List<DeviceInfo> r = new List<DeviceInfo>(); Guid cat = video ? Ids.VideoDevices : Ids.AudioDevices; IEnumMoniker e;
            ICreateDevEnum d = (ICreateDevEnum)Ids.Create(Ids.DevEnum);
            if (d.CreateClassEnumerator(ref cat, out e, 0) != 0 || e == null) return r;
            IMoniker[] m = new IMoniker[1];
            while (e.Next(1, m, IntPtr.Zero) == 0)
            {
                try
                {
                    object o; Guid iid = typeof(IPropertyBag).GUID; m[0].BindToStorage(null, null, ref iid, out o); object v = null; ((IPropertyBag)o).Read("FriendlyName", ref v, IntPtr.Zero);
                    DeviceInfo i = new DeviceInfo(); i.Name = v as string ?? "Unknown device"; i.Moniker = m[0]; m[0].GetDisplayName(null, null, out i.Id); if (!video) { object w = null; if (((IPropertyBag)o).Read("WaveInID", ref w, IntPtr.Zero) == 0 && w is int) i.Wave = (int)w; } r.Add(i);
                }
                catch (Exception) { } // a device that cannot be described cannot be used either
            }
            return r;
        }

        static string Key(string s) { return s.ToLowerInvariant().Replace("-", "").Replace(" ", ""); }
        /// <summary>The ATI 600 sends its sound from the picture device itself, which is what VirtualDub uses.</summary>
        public static bool IsAti600(DeviceInfo v) { string k = Key(v.Name); return k.Contains("wonder600") || k.Contains("2883"); }
        /// <summary>Milliseconds to move the sound; below zero is earlier. Two clap tests filmed live (spoon on a board) put the GV-USB2's own sound 105 to 107 ms late. The ATI 600 was within 6 ms and needs none. Others have not been measured.</summary>
        public static int SoundShift(DeviceInfo video, DeviceInfo sound, List<DeviceInfo> sounds)
        {
            bool own = sound == null || sound.Name.ToLowerInvariant().Contains("gv-usb2") || MatchAudio(video, sounds) == sound;
            return own && video.Name.ToLowerInvariant().Contains("gv-usb2") ? -105 : 0;
        }

        /// <summary>Picks the sound device that belongs to a video device, by name.</summary>
        public static DeviceInfo MatchAudio(DeviceInfo v, List<DeviceInfo> audio)
        {
            DeviceInfo best = null; int score = 0; if (IsAti600(v)) foreach (DeviceInfo a in audio) if (a.Name.Contains("2883")) return a; // its sound is listed under the name of its chip
            string[] skip = { "capture", "video", "audio", "analog", "device", "usb", "tv" };
            foreach (DeviceInfo a in audio)
            {
                int s = 0; foreach (string w in v.Name.ToLowerInvariant().Split(' ', ',', '(', ')')) if (w.Length > 1 && Array.IndexOf(skip, w) < 0 && Key(a.Name).Contains(Key(w))) s += w.Length;
                if (Key(v.Name).Contains("gvusb") && Key(a.Name).Contains("gvusb")) s += 20;
                if (s > score) { score = s; best = a; }
            }
            return best;
        }

        static void Ok(int hr, string plain) { if (hr < 0) throw new InvalidOperationException(plain + " (code 0x" + hr.ToString("X8") + ")"); }
        T New<T>(Guid id) where T : class { object o = Ids.Create(id); _com.Add(o); return (T)o; }
        IBaseFilter Bind(DeviceInfo d) { object o; Guid iid = typeof(IBaseFilter).GUID; d.Moniker.BindToObject(null, null, ref iid, out o); _com.Add(o); return (IBaseFilter)o; }

        /// <param name="soundFromVideoDevice">Use the sound pin of the video device when there is no separate sound device.</param>
        public DeviceSource(DeviceInfo video, DeviceInfo audio, bool soundFromVideoDevice, bool sVideo)
        {
            _name = video.Name;
            try
            {
                try { Build(video, audio, soundFromVideoDevice, sVideo, false); }
                catch (NoSoundException)
                {
                    // Some drivers only give out the sound when it is opened before the picture, or before anything asked for another format. Start over that way.
                    Dispose(); _ag = _vg = null; _start = new StartDelay(); _log.AppendLine().AppendLine("Second round: sound opened before the picture");
                    Build(video, audio, soundFromVideoDevice, sVideo, true);
                }
            }
            catch (NoSoundException e) { Dispose(); e.Details = _log.ToString(); throw; }
            catch { Dispose(); throw; }
        }

#if TESTS
        /// <summary>Test hook: an AVI file stands in for the device.</summary>
        internal DeviceSource(string file, bool tee)
        {
            _name = "file"; _graph = New<IGraphBuilder>(Ids.Graph); _builder = New<ICaptureGraphBuilder2>(Ids.CaptureBuilder); Ok(_builder.SetFiltergraph(_graph), "graph");
            _filter = New<IBaseFilter>(new Guid("e436ebb5-524f-11ce-9f53-0020af0ba770")); Ok(((IFileSourceFilter)_filter).Load(file, null), "load"); Ok(_graph.AddFilter(_filter, "File"), "add");
            IBaseFilter split = New<IBaseFilter>(new Guid("1b544c20-fd0b-11ce-8c63-00aa0044b51e")); _graph.AddFilter(split, "Split"); Ok(_builder.RenderStream(null, null, _filter, null, split), "split"); _filter = split;
            if (tee) { IBaseFilter t = New<IBaseFilter>(new Guid("cc58e280-8aa1-11d1-b3f1-00aa003761c5")); Ok(_graph.AddFilter(t, "Smart Tee"), "tee"); Ok(_builder.RenderStream(null, Ids.Video, split, null, t), "to tee"); _filter = t; }
            _vg = AddGrabber(Ids.Video, Ids.Yuy2, _filter, "Video"); if (_vg == null) throw new InvalidOperationException("no video"); _vg.CheckVideo(); _vg.Owner = this; _path = Trace((IBaseFilter)_vg.Grabber, false); Console.WriteLine("path: " + _path);
            if (!tee) OpenSound(null, "file", OwnFormatFirst);
            Ok(((IMediaFilter)_graph).SetSyncSource(New<IReferenceClock>(Ids.SystemClock)), "clock"); _vg.Sink.SetSyncSource(null); if (_ag != null) _ag.Sink.SetSyncSource(null);
            _control = (IMediaControl)_graph; _events = (IMediaEvent)_graph;
        }
#endif
        readonly System.Text.StringBuilder _log = new System.Text.StringBuilder(); int _hr; string _soundNote = "";
#if TESTS
        internal static int SkipWays; internal static bool OwnFormatFirst; internal string SoundNote { get { return _soundNote; } } internal string Log { get { return _log.ToString(); } }
#endif
        static string Hex(int hr) { return "0x" + hr.ToString("X8"); }
        static readonly string[] Ways = { "48 kHz stereo, short blocks", "48 kHz stereo, the device's own block size", "the device's own format", "each output in turn" };
        /// <summary>Opens the sound. Drivers differ in what they accept, so this goes from what suits us best to what the device prefers.</summary>
        void OpenSound(DeviceInfo audio, string name, bool ownFormatFirst)
        {
            for (int turn = 0; turn < Ways.Length && _ag == null; turn++)
            {
                int way = ownFormatFirst ? (turn + 2) % 4 : turn;
                IBaseFilter af = _filter;
                if (audio != null)
                {
                    try { af = Bind(audio); } catch (Exception e) { _log.AppendLine("The sound device could not be opened: " + e.Message); throw new NoSoundException("The sound device \"" + name + "\" could not be opened. Close any other capture program, then unplug the device and plug it in again."); }
                    int add = _graph.AddFilter(af, "Sound"); if (add < 0) { _log.AppendLine("Adding the sound device failed: " + Hex(add)); Let(af); continue; }
                }
                if (turn == 0) Describe(af);
#if TESTS
                if (way < SkipWays) { if (audio != null) { _graph.RemoveFilter(af); Let(af); } continue; }
#endif
                if (way < 2) SetAudioFormat(af, way == 0);
                if (way < 3) _ag = AddGrabber(Ids.Audio, Ids.Pcm, af, "Sound");
                else foreach (IPin p in OpenOutputs(af)) { _ag = AddGrabber(Ids.Audio, Ids.Pcm, p, "Sound"); if (_ag != null) break; }
                _log.AppendLine("Tried " + Ways[way] + ": " + (_ag != null ? "worked" : "failed, " + Hex(_hr)));
                if (_ag != null) { _soundNote = way == 0 ? "" : " Sound opened with " + Ways[way] + "."; break; }
                if (audio != null) { _graph.RemoveFilter(af); Let(af); } // a fresh start for the next way
            }
            if (_ag == null) throw new NoSoundException(audio == null ? "The sound from \"" + name + "\" would not open (code " + Hex(_hr) + ").\nClose any other capture program and try again,\nor choose another device under \"Use sound from\"." : "The sound device \"" + name + "\" would not open (code " + Hex(_hr) + ").\nClose any other capture program and try again.");
            _ag.CheckAudio(out _rate, out _channels); _ag.Owner = this;
        }
        void Let(object o) { _com.Remove(o); try { Marshal.ReleaseComObject(o); } catch (Exception) { } }

        /// <summary>Outputs of a filter that are not connected to anything yet.</summary>
        List<IPin> OpenOutputs(IBaseFilter f)
        {
            List<IPin> r = new List<IPin>(); IntPtr e; if (f.EnumPins(out e) != 0) return r; IEnumPins pins = (IEnumPins)Marshal.GetObjectForIUnknown(e); Marshal.Release(e); IPin p, q; int d;
            while (pins.Next(1, out p, IntPtr.Zero) == 0) if (p.QueryDirection(out d) == 0 && d == 1 && p.ConnectedTo(out q) != 0) r.Add(p);
            return r;
        }
        /// <summary>Lists what the sound device offers, for the details file.</summary>
        void Describe(IBaseFilter f)
        {
            try
            {
                IntPtr e; if (f.EnumPins(out e) != 0) { _log.AppendLine("The device does not list its connections."); return; } IEnumPins pins = (IEnumPins)Marshal.GetObjectForIUnknown(e); Marshal.Release(e); IPin p; int count = 0;
                while (pins.Next(1, out p, IntPtr.Zero) == 0)
                {
                    count++; PinInfo i; if (p.QueryPinInfo(out i) != 0) continue; if (i.Filter != IntPtr.Zero) Marshal.Release(i.Filter); IPin q;
                    _log.AppendLine((i.Dir == 0 ? "Input \"" : "Output \"") + i.Name + "\"" + (p.ConnectedTo(out q) == 0 ? " (in use)" : ""));
                    IntPtr te; int hr = p.EnumMediaTypes(out te); if (hr != 0) { _log.AppendLine("    formats not listed: " + Hex(hr)); continue; } IEnumMediaTypes types = (IEnumMediaTypes)Marshal.GetObjectForIUnknown(te); Marshal.Release(te); IntPtr m;
                    for (int n = 0; n < 40 && types.Next(1, out m, IntPtr.Zero) == 0; n++)
                    {
                        MediaType t = (MediaType)Marshal.PtrToStructure(m, typeof(MediaType)); Marshal.FreeCoTaskMem(m);
                        _log.AppendLine("    " + (t.Format == Ids.WaveFormat && t.CbFormat >= 16 ? "sound, tag " + Marshal.ReadInt16(t.PbFormat, 0) + ", " + Marshal.ReadInt16(t.PbFormat, 2) + " channels, " + Marshal.ReadInt32(t.PbFormat, 4) + " Hz, " + Marshal.ReadInt16(t.PbFormat, 14) + " bits" : "type " + t.Major + ", format " + t.Sub)); t.Free();
                    }
                }
                if (count == 0) _log.AppendLine("The device has no connections.");
            }
            catch (Exception e) { _log.AppendLine("Listing stopped: " + e.Message); }
        }

        void Build(DeviceInfo video, DeviceInfo audio, bool own, bool sVideo, bool soundFirst)
        {
            _graph = New<IGraphBuilder>(Ids.Graph); _builder = New<ICaptureGraphBuilder2>(Ids.CaptureBuilder); Ok(_builder.SetFiltergraph(_graph), "Windows video capture is not available.");
            try { _filter = Bind(video); } catch (Exception) { throw new InvalidOperationException("The capture device could not be opened. Close any other capture program, then unplug the device and plug it in again."); }
            Ok(_graph.AddFilter(_filter, "Video"), "The capture device could not be opened. Is another program using it?");
            _decoder = _filter as IAMAnalogVideoDecoder;
            bool set = SetStandard(); if (_decoder != null) _decoder.put_VCRHorizontalLocking(1); // VCR timing
            RouteInput(sVideo);
            _levels = ProcAmp.From(_filter);
            if (soundFirst && (audio != null || own)) OpenSound(audio, audio == null ? video.Name : audio.Name, true);
            SetVideoFormat();
            if (!set) { set = SetStandard(); SetVideoFormat(); } // some drivers offer PAL only once the picture is 576 lines tall
            if (!set) throw new InvalidOperationException("This device's driver does not accept " + Recorder.StandardName + ". Check the TV standard in step 1. If it is right, the device or its driver may not support it.");
            _vg = AddGrabber(Ids.Video, Ids.Yuy2, _filter, "Video");
            if (_vg == null) _vg = AddGrabber(Ids.Video, Ids.Uyvy, _filter, "Video UYVY");
            if (_vg == null) throw new InvalidOperationException("The device did not offer a picture format this app can record. Close any other capture program and try again.");
            _vg.CheckVideo(); _vg.Owner = this; _path = Trace((IBaseFilter)_vg.Grabber, _vg.Swap);
            if (_ag == null && (audio != null || own)) OpenSound(audio, audio == null ? video.Name : audio.Name, false);
            // One shared clock for picture and sound, which is what keeps them comparable.
            Ok(((IMediaFilter)_graph).SetSyncSource(New<IReferenceClock>(Ids.SystemClock)), "The capture clock could not be set.");
            _vg.Sink.SetSyncSource(null); if (_ag != null) _ag.Sink.SetSyncSource(null); // never hold frames back for display
            _control = (IMediaControl)_graph; _events = (IMediaEvent)_graph; if (_ag != null) { if (audio == null) _noLevel = "the sound comes from the capture device itself"; else { _soundLevel = EndpointLevel.Find(audio.Name, audio.Wave); _noLevel = EndpointLevel.Why; } } _drops = Find<IAMDroppedFrames>(Ids.PinCapture, Ids.Video, _filter);
        }

        /// <summary>Tells the device which TV standard to expect. NTSC is never refused here: every device this was tested with starts in it.</summary>
        bool SetStandard()
        {
            if (_decoder == null) return true; if (Recorder.Standard == TvStandard.Ntsc) { _decoder.put_TVFormat(1); return true; }
            // The letters differ in how the sound is broadcast. From a cable they mean the same, so any one the driver takes will do.
            int[] any = Recorder.Standard == TvStandard.Pal ? new int[] { 0x10, 0x100, 0x40, 0x80, 0x20 } : new int[] { 0x40000, 0x20000, 0x2000, 0x1000, 0x4000, 0x8000, 0x10000, 0x80000 };
            foreach (int f in any) { int now; if (_decoder.put_TVFormat(f) >= 0 && (_decoder.get_TVFormat(out now) != 0 || now == f)) return true; } return false;
        }
        ISoundLevel _soundLevel; public ISoundLevel SoundLevel { get { return _soundLevel; } } string _noLevel = ""; public string NoLevel { get { return _noLevel; } }

        T Find<T>(GuidRef cat, GuidRef type, IBaseFilter f) where T : class
        { object o; Guid iid = typeof(T).GUID; if (_builder.FindInterface(cat, type, f, ref iid, out o) < 0 || o == null) return null; _com.Add(o); return o as T; }

        void RouteInput(bool sVideo)
        {
            _xbar = Find<IAMCrossbar>(Ids.Upstream, null, _filter); if (_xbar == null) return;
            int outs, ins, rel, type, want = sVideo ? 3 : 2; _xbar.get_PinCounts(out outs, out ins); bool hasS = false, hasC = false;
            for (int i = 0; i < ins; i++) { _xbar.get_CrossbarPinInfo(true, i, out rel, out type); hasS |= type == 3; hasC |= type == 2; }
            _both = hasS && hasC;
            for (int o = 0; o < outs; o++)
            {
                _xbar.get_CrossbarPinInfo(false, o, out rel, out type); bool vid = type < 4096;
                for (int i = 0; i < ins; i++)
                {
                    int r2, t2; _xbar.get_CrossbarPinInfo(true, i, out r2, out t2);
                    if ((vid && t2 == want || !vid && t2 == 4097) && _xbar.CanRoute(o, i) == 0) { _xbar.Route(o, i); break; }
                }
            }
        }

        void SetVideoFormat()
        {
            IAMStreamConfig c = Find<IAMStreamConfig>(Ids.PinCapture, Ids.Video, _filter); if (c == null) return;
            int n, size; if (c.GetNumberOfCapabilities(out n, out size) < 0) return;
            IntPtr caps = Marshal.AllocCoTaskMem(Math.Max(size, 256)); bool done = false;
            try
            {
                foreach (Guid want in new Guid[] { Ids.Yuy2, Ids.Uyvy })
                    for (int i = 0; i < n && !done; i++)
                    {
                        IntPtr p; if (c.GetStreamCaps(i, out p, caps) != 0) continue;
                        MediaType t = (MediaType)Marshal.PtrToStructure(p, typeof(MediaType)); Marshal.FreeCoTaskMem(p);
                        if (t.Sub == want && t.Format == Ids.VideoInfo && Marshal.ReadInt32(t.PbFormat, 52) == Recorder.W && Math.Abs(Marshal.ReadInt32(t.PbFormat, 56)) == Recorder.H)
                        { Marshal.WriteInt64(t.PbFormat, 40, Recorder.Standard == TvStandard.Ntsc ? 333667 : 400000); done = c.SetFormat(t) >= 0; }
                        t.Free();
                    }
            }
            finally { Marshal.FreeCoTaskMem(caps); }
        }

        void SetAudioFormat(IBaseFilter f, bool shortBlocks)
        {
            IAMStreamConfig c = Find<IAMStreamConfig>(Ids.PinCapture, Ids.Audio, f);
            if (c != null)
            {
                MediaType t = new MediaType(); t.Major = Ids.Audio.G; t.Sub = Ids.Pcm; t.Fixed = true; t.SampleSize = 4; t.Format = Ids.WaveFormat; t.CbFormat = 18; t.PbFormat = Marshal.AllocCoTaskMem(18);
                byte[] w = new byte[18]; w[0] = 1; w[2] = 2; BitConverter.GetBytes(48000).CopyTo(w, 4); BitConverter.GetBytes(192000).CopyTo(w, 8); w[12] = 4; w[14] = 16; Marshal.Copy(w, 0, t.PbFormat, 18);
                int hr = c.SetFormat(t); if (hr < 0) _log.AppendLine("48 kHz stereo refused: " + Hex(hr)); t.Free();
            }
            if (!shortBlocks) return;
            // Default sound buffers are half a second long, too coarse to time against the picture.
            IAMBufferNegotiation b = Find<IAMBufferNegotiation>(Ids.PinCapture, Ids.Audio, f);
            if (b != null) { AllocatorProps p = new AllocatorProps(); p.Buffers = 16; p.Size = 48000 * 4 / 25; p.Align = -1; p.Prefix = -1; b.SuggestAllocatorProperties(p); }
        }

        Grab AddGrabber(GuidRef major, Guid sub, object src, string name)
        {
            IBaseFilter g = New<IBaseFilter>(Ids.Grabber), sink = New<IBaseFilter>(Ids.NullRenderer); ISampleGrabber sg = (ISampleGrabber)g;
            MediaType t = new MediaType(); t.Major = major.G; t.Sub = sub; sg.SetMediaType(t);
            _graph.AddFilter(g, name + " grabber"); _graph.AddFilter(sink, name + " sink");
            int hr = src is IPin ? -1 : _builder.RenderStream(Ids.PinCapture, major, src, g, sink);
            if (hr < 0) hr = _builder.RenderStream(null, major, src, g, sink);
#if TESTS
            Console.WriteLine(name + " render {0:X8}", hr);
#endif
            MediaType got = new MediaType(); if (hr >= 0) hr = sg.GetConnectedMediaType(got); got.Free(); // "success" does not always mean connected
            _hr = hr; if (hr < 0) { _graph.RemoveFilter(g); _graph.RemoveFilter(sink); return null; }
            Grab r = new Grab(); r.Grabber = sg; r.Sink = sink; r.Swap = sub == Ids.Uyvy; r.IsVideo = major == Ids.Video; r.Timer = new StampTimer(_start, r.IsVideo); sg.SetBufferSamples(0); sg.SetCallback(r, 0);
            return r;
        }

        public void Start() { _clock.Start(); int hr = _control.Run(); Ok(hr, "The device did not start. Close any other capture program and try again."); }

        public bool? HasSignal() { int l; if (_decoder == null || _decoder.get_HorizontalLocked(out l) != 0) return null; return l != 0; }
        public int DriverDrops() { int n; return _drops != null && _drops.GetNumDropped(out n) == 0 ? n : -1; }
        public bool Lost()
        {
            int c; IntPtr a, b; while (_events != null && _events.GetEvent(out c, out a, out b, 0) == 0) { if (c == 0x1F && b == IntPtr.Zero || c == 3) _lost = true; _events.FreeEventParams(c, a, b); }
            return _lost;
        }
        public void ShowProperties(IntPtr owner)
        {
            ISpecifyPropertyPages s = _filter as ISpecifyPropertyPages; CaUuid p; if (s == null || s.GetPages(out p) != 0) throw new InvalidOperationException("This device has no settings window.");
            object o = _filter; try { Native.OleCreatePropertyFrame(owner, 0, 0, _name, 1, ref o, p.Count, p.Elems, 0, 0, IntPtr.Zero); } finally { Marshal.FreeCoTaskMem(p.Elems); }
        }
        public void Dispose()
        {
            if (_control != null) _control.Stop();
            if (_vg != null) _vg.Grabber.SetCallback(null, 0); if (_ag != null) _ag.Grabber.SetCallback(null, 0);
            for (int i = _com.Count - 1; i >= 0; i--) try { while (Marshal.ReleaseComObject(_com[i]) > 0) { } } catch (Exception) { }
            _com.Clear(); _control = null; _events = null; _decoder = null; _drops = null; _filter = null; _levels = null;
        }

        sealed class Grab : ISampleGrabberCB
        {
            public ISampleGrabber Grabber; public IBaseFilter Sink; public DeviceSource Owner; public bool Swap, IsVideo; public StampTimer Timer; public bool UseArrival { get { return Timer.UseArrival; } } public bool Overruled { get { return Timer.Overruled; } } public double Delay, Span; int _seen; byte[] _buf = new byte[0]; int _bytesPerSec = 1;
            public void CheckVideo()
            {
                MediaType t = new MediaType(); Ok(Grabber.GetConnectedMediaType(t), "The picture format could not be read."); int o = t.Format == Ids.VideoInfo2 ? 72 : 48;
                int w = Marshal.ReadInt32(t.PbFormat, o + 4), h = Math.Abs(Marshal.ReadInt32(t.PbFormat, o + 8)); t.Free();
                if (w != Recorder.W || h != Recorder.H) throw new InvalidOperationException("This device is sending " + w + "x" + h + ", but " + Recorder.StandardName + " tapes are recorded at 720x" + Recorder.H + ". Check the TV standard in step 1. If it is right, this device cannot be used.");
                _buf = new byte[Recorder.FrameBytes];
            }
            public void CheckAudio(out int rate, out int ch)
            {
                MediaType t = new MediaType(); Ok(Grabber.GetConnectedMediaType(t), "The sound format could not be read."); ch = Marshal.ReadInt16(t.PbFormat, 2); rate = Marshal.ReadInt32(t.PbFormat, 4); int bits = Marshal.ReadInt16(t.PbFormat, 14); t.Free();
                if (bits != 16) throw new InvalidOperationException("The sound device is not sending 16-bit sound."); _bytesPerSec = rate * ch * 2;
            }
            public int BufferCB(double t, IntPtr b, int len) { return 0; }
            public int SampleCB(double t, IMediaSample s)
            {
                double now = Owner._clock.Elapsed.TotalSeconds;
                try
                {
                    IntPtr p; int len = s.GetActualDataLength(); long a, b; bool ok = s.GetTime(out a, out b) >= 0; if (s.GetPointer(out p) < 0 || len <= 0) return 0;
                    double arrival = IsVideo ? now : now - (double)len / _bytesPerSec, time = a / 1e7;
                    if (ok) { _seen = Math.Min(_seen + 1, 300); Delay += (now - time - Delay) / _seen; if (!IsVideo) Span += ((double)len / _bytesPerSec - Span) / _seen; } // for the report only
                    time = Timer.Time(ok, time, arrival, IsVideo ? 0 : (double)len / _bytesPerSec);
                    if (IsVideo)
                    {
                        if (len < Recorder.FrameBytes) return 0;
                        Marshal.Copy(p, _buf, 0, Recorder.FrameBytes);
                        if (Swap) for (int i = 0; i < _buf.Length; i += 2) { byte x = _buf[i]; _buf[i] = _buf[i + 1]; _buf[i + 1] = x; }
                        VideoArrived h = Owner.Video; if (h != null) h(_buf, time);
                    }
                    else
                    {
                        if (_buf.Length < len) _buf = new byte[len]; Marshal.Copy(p, _buf, 0, len);
                        AudioArrived h = Owner.Audio; if (h != null) h(_buf, len, time);
                    }
                }
                finally { Marshal.ReleaseComObject(s); }
                return 0;
            }
        }
    }

    /// <summary>A pretend VCR, so people can learn the app (and we can test it) without hardware.</summary>
    public sealed class PracticeSource : ISource, ILevels, ISoundLevel
    {
        double _volume = 0.5; public double Volume { get { return _volume; } set { _volume = value; } } public ISoundLevel SoundLevel { get { return this; } } public string NoLevel { get { return ""; } }
        // Pretend controls. This tape's white box is recorded too bright, so there is something to correct.
        readonly LevelRange _br = new LevelRange(), _co = new LevelRange(); int _bv = 128, _cv = 128; volatile byte[] _map; readonly bool _s;
        public ILevels Levels { get { return this; } } public LevelRange Brightness { get { return _br; } } public LevelRange Contrast { get { return _co; } }
        public PracticeSource(bool sVideo) { _s = sVideo; _br.Max = _co.Max = 255; _br.Normal = _co.Normal = 128; Set(128, 128); }
        public void Get(out int b, out int c) { b = _bv; c = _cv; }
        public void Set(int b, int c) { _bv = b; _cv = c; byte[] m = new byte[320]; for (int i = 0; i < 320; i++) m[i] = (byte)Math.Max(1, Math.Min(254, i * (1 + (c - 128) * 0.0078) + b - 128)); _map = m; }
        public event VideoArrived Video; public event AudioArrived Audio; volatile bool _stop; Thread _t;
        public string Name { get { return "Practice mode"; } } public int AudioRate { get { return 48000; } } public int Channels { get { return 2; } } public string PathNote { get { return "Practice picture made by the app"; } } public string TimingNote { get { return "Simulated tape. It loses a frame now and then on purpose."; } }
#if UITEST
        // Screen tests only: a small text file says what the pretend VCR does. "play" or "stop", then "s", "c" or "none" for the connected input.
        static string[] Sim() { try { return System.IO.File.ReadAllText(Environment.GetEnvironmentVariable("ETC_SIM")).Trim().Split(' '); } catch (Exception) { return new string[] { "play", "s" }; } }
        volatile bool _blank; public bool CanSwitch { get { return true; } } public bool? HasSignal() { string[] m = Sim(); bool on = m[1] == (_s ? "s" : "c"); _blank = !on || m[0] == "stop"; return on; }
#else
        public bool CanSwitch { get { return false; } } public bool? HasSignal() { return true; }
#endif
        public int DriverDrops() { return -1; } public bool Lost() { return false; }
        public void Start() { _t = new Thread(Run); _t.IsBackground = true; _t.Start(); }
        void Run()
        {
            PcWatch w = PcWatch.StartNew(); byte[] v = new byte[Recorder.FrameBytes], a = new byte[1920 * 4]; int f = 0; long n = 0; int tall = Recorder.H; Random r = new Random(); byte[] noise = new byte[4096]; r.NextBytes(noise);
            byte[] bars = { 180, 162, 131, 112, 84, 65, 45, 38 }, cb = { 128, 44, 156, 72, 184, 100, 212, 128 }, cr = { 128, 142, 44, 58, 198, 212, 114, 128 };
            while (!_stop)
            {
                double now = w.Elapsed.TotalSeconds;
                if (now >= f / Recorder.Fps)
                {
                    byte[] map = _map; int bx = (f * 4) % 620, q = r.Next(4096); // a white box crosses the screen; one full pass is 155 frames
                    for (int y = 0, p = 0; y < tall; y++) for (int x = 0; x < 720; x += 2)
                        {
                            int b = x / 90; bool box = y > 200 && y < 280 && x > bx && x < bx + 80; int ns = noise[(q + p) & 4095] & 7;
                            byte lum = map[(box ? 262 : bars[b]) + ns]; v[p++] = lum; v[p++] = box ? (byte)128 : cb[b]; v[p++] = lum; v[p++] = box ? (byte)128 : cr[b];
                        }
                    // Black sides and head-switching noise at the bottom, as on real VHS.
                    for (int y = 0; y < tall; y++)
                    {
                        bool strip = y >= tall - 26; int off = strip ? r.Next(20, 90) * 4 : 0;
                        for (int x = 0, p = y * 1440; x < 720; x += 2, p += 4)
                            if (strip) { int s = (y - 60) * 1440 + (x * 2 + off) % 1440 / 4 * 4; v[p] = (byte)Math.Min(254, v[s] + r.Next(60)); v[p + 2] = v[p]; v[p + 1] = v[p + 3] = 128; }
                            else if (x < 34 || x >= 676) { v[p] = v[p + 2] = (byte)(14 + (noise[(q + p) & 4095] & 3)); v[p + 1] = v[p + 3] = 128; }
                    }
#if UITEST
                    if (_blank) for (int i = 0; i < v.Length; i += 2) { v[i] = 41; v[i + 1] = (byte)((i & 2) == 0 ? 220 : 110); }
#endif
                    if (f % 700 != 699 && f % 5000 > 2) { VideoArrived h = Video; if (h != null) h(v, f / Recorder.Fps); }
                    f++;
                }
                if (now >= (n + 1920) / 48000.0)
                {
                    for (int i = 0; i < 1920; i++) { short s = (short)(12000 * _volume * Math.Sin((n + i) * 2 * Math.PI * 440 / 48000)); a[i * 4] = a[i * 4 + 2] = (byte)s; a[i * 4 + 1] = a[i * 4 + 3] = (byte)(s >> 8); }
                    AudioArrived h = Audio; if (h != null) h(a, a.Length, n / 48000.0); n += 1920;
                }
                Thread.Sleep(2);
            }
        }
        public void Dispose() { _stop = true; if (_t != null) _t.Join(1000); }
    }
}
