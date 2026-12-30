using System;
using System.Threading;

namespace EasyTapeCapture.Core
{
    /// <summary>
    /// Tells the Combine window, which is a separate process, that a recording is running.
    /// Windows removes the flag if the recording program ends in any way, so it cannot get stuck.
    /// </summary>
    public sealed class RecordingFlag : IDisposable
    {
        const string Name = "EasyTapeCapture.Recording"; readonly EventWaitHandle _h = new EventWaitHandle(false, EventResetMode.ManualReset, Name);
        public void Dispose() { _h.Close(); }
        public static bool IsSet() { bool made; using (new EventWaitHandle(false, EventResetMode.ManualReset, Name, out made)) return !made; }
    }
}
