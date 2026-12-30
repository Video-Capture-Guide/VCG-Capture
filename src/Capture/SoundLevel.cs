using System;
using System.Runtime.InteropServices;

namespace EasyTapeCapture.Capture
{
    /// <summary>A recording volume, 0 to 1.</summary>
    public interface ISoundLevel { double Volume { get; set; } }

    /// <summary>The recording volume Windows keeps for a sound device, the same one as on the Levels tab of its Windows sound settings.</summary>
    public sealed class EndpointLevel : ISoundLevel
    {
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEnumerator { [PreserveSig] int EnumAudioEndpoints(int flow, int states, out ICollection all); [PreserveSig] int GetDefault(int flow, int role, out IDevice d); [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice d); }
        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICollection { [PreserveSig] int GetCount(out int n); [PreserveSig] int Item(int i, out IDevice d); }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevice { [PreserveSig] int Activate(ref Guid iid, int context, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); [PreserveSig] int OpenPropertyStore(int access, out IStore s); }
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IStore { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetAt(int i, out Key k); [PreserveSig] int GetValue(ref Key k, out Value v); }
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IVolume
        {
            [PreserveSig] int Register(IntPtr n); [PreserveSig] int Unregister(IntPtr n); [PreserveSig] int GetChannelCount(out int n);
            [PreserveSig] int SetDb(float db, ref Guid why); [PreserveSig] int SetScalar(float v, ref Guid why); [PreserveSig] int GetDb(out float db); [PreserveSig] int GetScalar(out float v);
        }
        [StructLayout(LayoutKind.Sequential)] struct Key { public Guid Set; public int Id; }
        [StructLayout(LayoutKind.Sequential)] struct Value { public short Type; public short A, B, C; public IntPtr P; public IntPtr Q; }
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref Value v);
        [DllImport("winmm.dll", EntryPoint = "waveInMessage")] static extern int WaveSize(IntPtr id, int msg, ref int size, IntPtr zero);
        [DllImport("winmm.dll", EntryPoint = "waveInMessage", CharSet = CharSet.Unicode)] static extern int WaveText(IntPtr id, int msg, System.Text.StringBuilder text, IntPtr size);

        readonly IVolume _v; EndpointLevel(IVolume v) { _v = v; }
        public double Volume { get { float f; return _v.GetScalar(out f) == 0 ? f : 0; } set { Guid none = Guid.Empty; _v.SetScalar((float)Math.Max(0, Math.Min(1, value)), ref none); } }

        /// <summary>How the last search went, for the report.</summary>
        public static string Why = "";
        /// <summary>Windows' own id for a recording device, asked by its number, or null. Names can differ between the old and new sound systems; this cannot.</summary>
        static string IdOf(int wave)
        {
            if (wave < 0) return null; int size = 0; if (WaveSize((IntPtr)wave, 0x812, ref size, IntPtr.Zero) != 0 || size < 4 || size > 4096) return null;
            System.Text.StringBuilder b = new System.Text.StringBuilder(size / 2 + 1); return WaveText((IntPtr)wave, 0x811, b, (IntPtr)size) == 0 ? b.ToString() : null;
        }
        /// <summary>How well a Windows recording device fits a DirectShow name: 3 the same, 2 cut off after 31 letters, 1 the device part in brackets is the same, 0 no.</summary>
        public static int Fit(string windows, string device, string name)
        {
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(windows)) return 0; if (windows == name) return 3; if (name.Length >= 31 && windows.StartsWith(name, StringComparison.Ordinal)) return 2;
            return windows.EndsWith("(" + name + ")", StringComparison.OrdinalIgnoreCase) || string.Equals(device, name, StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        }
        /// <summary>The recording volume of a sound device, or null. Its number decides when Windows knows it; otherwise the name, and only when exactly one device fits best.</summary>
        public static ISoundLevel Find(string name, int wave)
        {
            try
            {
                Why = ""; ICollection all; int n; IDevice hit = null; int hits = 0, best = 0; string seen = "", id = IdOf(wave);
                IEnumerator e = (IEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));
                if (id != null && e.GetDevice(id, out hit) == 0 && hit != null) hits = 1;
                else
                {
                    if (e.EnumAudioEndpoints(1, 1, out all) != 0 || all.GetCount(out n) != 0) { Why = "Windows did not list its recording devices"; return null; } // recording devices that are in use
                    for (int i = 0; i < n; i++)
                    {
                        IDevice d; if (all.Item(i, out d) != 0) continue; string s = Text(d, "A45C254E-DF1C-4EFD-8020-67D146A850E0", 14); seen += (seen == "" ? "" : "; ") + s;
                        int fit = Fit(s, Text(d, "026E516E-B814-414B-83CD-856D6FEF4822", 2), name); if (fit > best) { best = fit; hit = d; hits = 1; } else if (fit > 0 && fit == best) hits++;
                    }
                }
                if (hits != 1) { Why = "\"" + name + "\" was not matched. Windows lists: " + (seen == "" ? "no recording devices" : seen); return null; }
                object o; Guid iid = typeof(IVolume).GUID; int r = hit.Activate(ref iid, 23, IntPtr.Zero, out o); if (r != 0) { Why = "\"" + name + "\" has no volume (" + r.ToString("X8") + ")"; return null; } return new EndpointLevel((IVolume)o);
            }
            catch (Exception x) { Why = "\"" + name + "\": " + x.Message; return null; } // no control is a small loss; never a reason not to capture
        }
        static string Text(IDevice d, string set, int id)
        {
            IStore s; if (d.OpenPropertyStore(0, out s) != 0) return ""; Key k; k.Set = new Guid(set); k.Id = id; Value v; if (s.GetValue(ref k, out v) != 0) return "";
            string r = v.Type == 31 ? Marshal.PtrToStringUni(v.P) : ""; PropVariantClear(ref v); return r ?? "";
        }
    }
}
