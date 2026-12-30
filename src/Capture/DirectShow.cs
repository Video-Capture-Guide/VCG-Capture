using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace EasyTapeCapture.Capture
{
    // Minimal DirectShow declarations. Method order matters: it is the COM vtable order.
    [StructLayout(LayoutKind.Sequential)] public sealed class GuidRef { public Guid G; public GuidRef(string s) { G = new Guid(s); } }

    [StructLayout(LayoutKind.Sequential)]
    public sealed class MediaType
    {
        public Guid Major, Sub; [MarshalAs(UnmanagedType.Bool)] public bool Fixed, Temporal; public int SampleSize; public Guid Format; public IntPtr Unk; public int CbFormat; public IntPtr PbFormat;
        public void Free() { if (PbFormat != IntPtr.Zero) { Marshal.FreeCoTaskMem(PbFormat); PbFormat = IntPtr.Zero; CbFormat = 0; } }
    }
    [StructLayout(LayoutKind.Sequential)] public sealed class AllocatorProps { public int Buffers, Size, Align, Prefix; }

    static class Ids
    {
        public static readonly Guid VideoDevices = new Guid("860BB310-5D01-11d0-BD3B-00A0C911CE86"), AudioDevices = new Guid("33D9A762-90C8-11d0-BD43-00A0C911CE86");
        public static readonly Guid DevEnum = new Guid("62BE5D10-60EB-11d0-BD3B-00A0C911CE86"), Graph = new Guid("e436ebb3-524f-11ce-9f53-0020af0ba770"), CaptureBuilder = new Guid("BF87B6E1-8C27-11d0-B3F0-00AA003761C5");
        public static readonly Guid Grabber = new Guid("C1F400A0-3F08-11d3-9F0B-006008039E37"), NullRenderer = new Guid("C1F400A4-3F08-11d3-9F0B-006008039E37"), SystemClock = new Guid("e436ebb1-524f-11ce-9f53-0020af0ba770");
        public static readonly GuidRef PinCapture = new GuidRef("fb6c4281-0353-11d1-905f-0000c0cc16ba"), Upstream = new GuidRef("AC798BE0-98E3-11d1-B3F1-00AA003761C5");
        public static readonly GuidRef Video = new GuidRef("73646976-0000-0010-8000-00aa00389b71"), Audio = new GuidRef("73647561-0000-0010-8000-00aa00389b71");
        public static readonly Guid Yuy2 = new Guid("32595559-0000-0010-8000-00aa00389b71"), Uyvy = new Guid("59565955-0000-0010-8000-00aa00389b71"), Pcm = new Guid("00000001-0000-0010-8000-00aa00389b71");
        public static readonly Guid VideoInfo = new Guid("05589f80-c356-11ce-bf01-00aa0055595a"), VideoInfo2 = new Guid("f72a76a0-eb0a-11d0-ace4-0000c0cc16ba"), WaveFormat = new Guid("05589f81-c356-11ce-bf01-00aa0055595a");
        public static object Create(Guid clsid) { return Activator.CreateInstance(Type.GetTypeFromCLSID(clsid, true)); }
    }

    [ComImport, Guid("29840822-5B84-11D0-BD3B-00A0C911CE86"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICreateDevEnum { [PreserveSig] int CreateClassEnumerator(ref Guid type, out IEnumMoniker e, int flags); }

    [ComImport, Guid("55272A00-42CB-11CE-8135-00AA004BB851"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyBag { [PreserveSig] int Read([MarshalAs(UnmanagedType.LPWStr)] string name, ref object v, IntPtr log); [PreserveSig] int Write([MarshalAs(UnmanagedType.LPWStr)] string name, ref object v); }

    [ComImport, Guid("56a86897-0ad4-11ce-b03a-0020af0ba770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IReferenceClock { [PreserveSig] int GetTime(out long t); }

    [ComImport, Guid("56a86899-0ad4-11ce-b03a-0020af0ba770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMediaFilter
    {
        [PreserveSig] int GetClassID(out Guid id); [PreserveSig] int Stop(); [PreserveSig] int Pause(); [PreserveSig] int Run(long start); [PreserveSig] int GetState(int ms, out int s);
        [PreserveSig] int SetSyncSource(IReferenceClock c); [PreserveSig] int GetSyncSource(out IReferenceClock c);
    }

    [ComImport, Guid("56a86895-0ad4-11ce-b03a-0020af0ba770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IBaseFilter
    {
        [PreserveSig] int GetClassID(out Guid id); [PreserveSig] int Stop(); [PreserveSig] int Pause(); [PreserveSig] int Run(long start); [PreserveSig] int GetState(int ms, out int s);
        [PreserveSig] int SetSyncSource(IReferenceClock c); [PreserveSig] int GetSyncSource(out IReferenceClock c);
        [PreserveSig] int EnumPins(out IntPtr e); [PreserveSig] int FindPin([MarshalAs(UnmanagedType.LPWStr)] string id, out IntPtr pin);
        [PreserveSig] int QueryFilterInfo(IntPtr i); [PreserveSig] int JoinFilterGraph(IntPtr g, [MarshalAs(UnmanagedType.LPWStr)] string n); [PreserveSig] int QueryVendorInfo(out IntPtr s);
    }

    [ComImport, Guid("56a868a9-0ad4-11ce-b03a-0020af0ba770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IGraphBuilder { [PreserveSig] int AddFilter(IBaseFilter f, [MarshalAs(UnmanagedType.LPWStr)] string name); [PreserveSig] int RemoveFilter(IBaseFilter f); }

    [ComImport, Guid("56a868b1-0ad4-11ce-b03a-0020af0ba770"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    interface IMediaControl { [PreserveSig] int Run(); [PreserveSig] int Pause(); [PreserveSig] int Stop(); [PreserveSig] int GetState(int ms, out int s); }

    [ComImport, Guid("56a868b6-0ad4-11ce-b03a-0020af0ba770"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    interface IMediaEvent
    {
        [PreserveSig] int GetEventHandle(out IntPtr h); [PreserveSig] int GetEvent(out int code, out IntPtr a, out IntPtr b, int ms); [PreserveSig] int WaitForCompletion(int ms, out int code);
        [PreserveSig] int CancelDefaultHandling(int c); [PreserveSig] int RestoreDefaultHandling(int c); [PreserveSig] int FreeEventParams(int code, IntPtr a, IntPtr b);
    }

    [ComImport, Guid("93E5A4E0-2D50-11d2-ABFA-00A0C9C6E38D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICaptureGraphBuilder2
    {
        [PreserveSig] int SetFiltergraph(IGraphBuilder g); [PreserveSig] int GetFiltergraph(out IGraphBuilder g); [PreserveSig] int SetOutputFileName(IntPtr type, [MarshalAs(UnmanagedType.LPWStr)] string f, out IntPtr mux, out IntPtr sink);
        [PreserveSig] int FindInterface([In] GuidRef cat, [In] GuidRef type, IBaseFilter f, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        [PreserveSig] int RenderStream([In] GuidRef cat, [In] GuidRef type, [MarshalAs(UnmanagedType.IUnknown)] object src, IBaseFilter mid, IBaseFilter sink);
    }

    [ComImport, Guid("C6E13340-30AC-11d0-A18C-00A0C9118956"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAMStreamConfig
    {
        [PreserveSig] int SetFormat([In] MediaType t); [PreserveSig] int GetFormat(out IntPtr t); [PreserveSig] int GetNumberOfCapabilities(out int count, out int size); [PreserveSig] int GetStreamCaps(int i, out IntPtr t, IntPtr caps);
    }
    [ComImport, Guid("56ED71A0-AF5F-11D0-B3F0-00AA003761C5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAMBufferNegotiation { [PreserveSig] int SuggestAllocatorProperties([In] AllocatorProps p); }
    [ComImport, Guid("C6E13344-30AC-11d0-A18C-00A0C9118956"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAMDroppedFrames { [PreserveSig] int GetNumDropped(out int n); }

    [ComImport, Guid("C6E13380-30AC-11d0-A18C-00A0C9118956"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAMCrossbar
    {
        [PreserveSig] int get_PinCounts(out int outputs, out int inputs); [PreserveSig] int CanRoute(int o, int i); [PreserveSig] int Route(int o, int i); [PreserveSig] int get_IsRoutedTo(int o, out int i);
        [PreserveSig] int get_CrossbarPinInfo([MarshalAs(UnmanagedType.Bool)] bool input, int pin, out int related, out int type);
    }
    [ComImport, Guid("C6E13350-30AC-11d0-A18C-00A0C9118956"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAMAnalogVideoDecoder
    {
        [PreserveSig] int get_AvailableTVFormats(out int f); [PreserveSig] int put_TVFormat(int f); [PreserveSig] int get_TVFormat(out int f); [PreserveSig] int get_HorizontalLocked(out int l);
        [PreserveSig] int put_VCRHorizontalLocking(int l); [PreserveSig] int get_VCRHorizontalLocking(out int l);
    }

    [ComImport, Guid("C6E13360-30AC-11d0-A18C-00A0C9118956"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAMVideoProcAmp
    {
        [PreserveSig] int GetRange(int prop, out int min, out int max, out int step, out int normal, out int flags); [PreserveSig] int Set(int prop, int value, int flags); [PreserveSig] int Get(int prop, out int value, out int flags);
    }
    [ComImport, Guid("56a8689a-0ad4-11ce-b03a-0020af0ba770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMediaSample
    {
        [PreserveSig] int GetPointer(out IntPtr p); [PreserveSig] int GetSize(); [PreserveSig] int GetTime(out long a, out long b); [PreserveSig] int SetTime(IntPtr a, IntPtr b);
        [PreserveSig] int IsSyncPoint(); [PreserveSig] int SetSyncPoint(int b); [PreserveSig] int IsPreroll(); [PreserveSig] int SetPreroll(int b); [PreserveSig] int GetActualDataLength();
    }
    [ComImport, Guid("0579154A-2B53-4994-B0D0-E773148EFF85"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ISampleGrabberCB { [PreserveSig] int SampleCB(double t, IMediaSample s); [PreserveSig] int BufferCB(double t, IntPtr b, int len); }
    [ComImport, Guid("6B652FFF-11FE-4fce-92AD-0266B5D7C78F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISampleGrabber
    {
        [PreserveSig] int SetOneShot(int b); [PreserveSig] int SetMediaType([In] MediaType t); [PreserveSig] int GetConnectedMediaType([In, Out] MediaType t); [PreserveSig] int SetBufferSamples(int b);
        [PreserveSig] int GetCurrentBuffer(IntPtr size, IntPtr b); [PreserveSig] int GetCurrentSample(IntPtr s); [PreserveSig] int SetCallback(ISampleGrabberCB cb, int which);
    }
    [StructLayout(LayoutKind.Sequential)] struct CaUuid { public int Count; public IntPtr Elems; }
    [ComImport, Guid("B196B28B-BAB4-101A-B69C-00AA00341D07"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISpecifyPropertyPages { [PreserveSig] int GetPages(out CaUuid p); }
#if TESTS
    [ComImport, Guid("56a868a6-0ad4-11ce-b03a-0020af0ba770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileSourceFilter { [PreserveSig] int Load([MarshalAs(UnmanagedType.LPWStr)] string f, MediaType t); }
#endif
    [ComImport, Guid("56a86892-0ad4-11ce-b03a-0020af0ba770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnumPins { [PreserveSig] int Next(int n, out IPin p, IntPtr got); }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PinInfo { public IntPtr Filter; public int Dir; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Name; }
    [ComImport, Guid("56a86891-0ad4-11ce-b03a-0020af0ba770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPin
    {
        [PreserveSig] int Connect(IntPtr p, IntPtr t); [PreserveSig] int ReceiveConnection(IntPtr p, IntPtr t); [PreserveSig] int Disconnect();
        [PreserveSig] int ConnectedTo(out IPin p); [PreserveSig] int ConnectionMediaType(IntPtr t); [PreserveSig] int QueryPinInfo(out PinInfo i);
        [PreserveSig] int QueryDirection(out int d); [PreserveSig] int QueryId(out IntPtr id); [PreserveSig] int QueryAccept(IntPtr t); [PreserveSig] int EnumMediaTypes(out IntPtr e);
    }
    [ComImport, Guid("89c31040-846b-11ce-97d3-00aa0055595a"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnumMediaTypes { [PreserveSig] int Next(int n, out IntPtr t, IntPtr got); }
    static class Native
    {
        [DllImport("oleaut32.dll", CharSet = CharSet.Unicode)] public static extern int OleCreatePropertyFrame(IntPtr owner, int x, int y, string caption, int n, [MarshalAs(UnmanagedType.IUnknown)] ref object o, int pages, IntPtr ids, int lcid, int r, IntPtr r2);
        [DllImport("kernel32.dll")] public static extern uint SetThreadExecutionState(uint f);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title); [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int how); [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h); [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        public static void ShowOther(string title) { IntPtr h = FindWindow(null, title); if (h == IntPtr.Zero) return; if (IsIconic(h)) ShowWindow(h, 9); SetForegroundWindow(h); }
    }
}
