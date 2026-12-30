using System;
using System.Runtime.InteropServices;

namespace EasyTapeCapture.Capture
{
    /// <summary>Plays the incoming sound. Only for listening; it never touches the recording.</summary>
    public sealed class Speaker : IDisposable
    {
        [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h, int dev, byte[] fmt, IntPtr cb, IntPtr inst, int flags);
        [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, int size);
        [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr h);
        [StructLayout(LayoutKind.Sequential)] struct Hdr { public IntPtr Data; public int Len, Rec; public IntPtr User; public int Flags, Loops; public IntPtr Next, Res; }
        const int N = 8, Max = 38400; static readonly int HS = Marshal.SizeOf(typeof(Hdr));
        IntPtr _h; readonly IntPtr[] _hdr = new IntPtr[N]; int _next; readonly object _lock = new object();
        public Speaker(int rate, int ch)
        {
            byte[] w = new byte[18]; w[0] = 1; w[2] = (byte)ch; BitConverter.GetBytes(rate).CopyTo(w, 4); BitConverter.GetBytes(rate * ch * 2).CopyTo(w, 8); w[12] = (byte)(ch * 2); w[14] = 16;
            if (waveOutOpen(out _h, -1, w, IntPtr.Zero, IntPtr.Zero, 0) != 0) { _h = IntPtr.Zero; throw new InvalidOperationException("This PC has no speakers or headphones available."); }
            for (int i = 0; i < N; i++) { _hdr[i] = Marshal.AllocHGlobal(HS + Max); Hdr h = new Hdr(); h.Data = new IntPtr(_hdr[i].ToInt64() + HS); h.Len = Max; Marshal.StructureToPtr(h, _hdr[i], false); waveOutPrepareHeader(_h, _hdr[i], HS); }
        }
        public void Play(byte[] pcm, int len)
        {
            lock (_lock)
            {
                if (_h == IntPtr.Zero || len > Max) return; IntPtr p = _hdr[_next]; Hdr h = (Hdr)Marshal.PtrToStructure(p, typeof(Hdr));
                if ((h.Flags & 0x10) != 0) return; // still queued: skip rather than fall behind
                Marshal.Copy(pcm, 0, h.Data, len); h.Len = len; Marshal.StructureToPtr(h, p, false); waveOutWrite(_h, p, HS); _next = (_next + 1) % N;
            }
        }
        public void Dispose() { lock (_lock) { if (_h == IntPtr.Zero) return; waveOutReset(_h); foreach (IntPtr p in _hdr) { waveOutUnprepareHeader(_h, p, HS); Marshal.FreeHGlobal(p); } waveOutClose(_h); _h = IntPtr.Zero; } }
    }
}
