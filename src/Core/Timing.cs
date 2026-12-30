using System;
using System.Collections.Generic;
using System.Globalization;

namespace EasyTapeCapture.Core
{
    /// <summary>What to do when the picture and sound clocks slowly drift apart.</summary>
    public enum Drift { Frames, Sound, None }

    /// <summary>The choices on the Expert sync settings page. The meanings follow VirtualDub's capture timing dialog.</summary>
    public sealed class Timing
    {
        public Drift Drift = Drift.Frames;
        /// <summary>Accept the speed the tape really plays at, instead of holding exactly the standard's frame rate.</summary>
        public bool Follow;
        public bool Repeat = true, LeaveOut = true; public int MaxRepeat = int.MaxValue;
        /// <summary>Correct no drift when the capture device records both sound and picture.</summary>
        public bool DeviceOwn;
        public bool Advanced;

        public static Timing Basic() { return new Timing(); }
        /// <summary>Nothing is corrected.</summary>
        public static Timing Untouched() { Timing t = new Timing(); t.Drift = Drift.None; t.Follow = true; t.Repeat = t.LeaveOut = false; t.Advanced = true; return t; }
        public static Timing Defaults() { return Make(Drift.Sound, true, true, true, false); }
        public static Timing KeepAll() { return Make(Drift.Sound, true, false, false, true); }
        static Timing Make(Drift d, bool follow, bool repeat, bool leave, bool own) { Timing t = new Timing(); t.Drift = d; t.Follow = follow; t.Repeat = repeat; t.LeaveOut = leave; t.DeviceOwn = own; t.MaxRepeat = 10; t.Advanced = true; return t; }
        public bool Same(Timing t) { return Drift == t.Drift && Follow == t.Follow && Repeat == t.Repeat && LeaveOut == t.LeaveOut && DeviceOwn == t.DeviceOwn && MaxRepeat == t.MaxRepeat; }
        public string Method { get { return !Advanced ? "Basic" : Same(Defaults()) ? "lordsmurf method" : Same(KeepAll()) ? "sanlyn method" : "Custom"; } }

        public string Save() { return string.Join(",", new string[] { ((int)Drift).ToString(), Follow ? "1" : "0", Repeat ? "1" : "0", LeaveOut ? "1" : "0", DeviceOwn ? "1" : "0", MaxRepeat.ToString(CultureInfo.InvariantCulture) }); }
        public static Timing Load(string s)
        {
            string[] p = (s ?? "").Split(','); int[] n = new int[6]; if (p.Length != 6) return Defaults(); for (int i = 0; i < 6; i++) if (!int.TryParse(p[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out n[i])) return Defaults();
            if (n[0] < 0 || n[0] > 2) return Defaults(); Timing t = Make((Drift)n[0], n[1] == 1, n[2] == 1, n[3] == 1, n[4] == 1); t.MaxRepeat = Math.Max(1, Math.Min(999, n[5])); return t;
        }

        /// <summary>What is really used, after one choice has switched off another.</summary>
        /// <param name="builtIn">The sound comes from the capture device itself.</param>
        public Timing Effective(bool builtIn)
        {
            Timing t = (Timing)MemberwiseClone(); if (DeviceOwn && builtIn) { t.Drift = Drift.None; t.Follow = false; } if (t.Drift == Drift.Frames) t.Follow = false; return t;
        }

        public sealed class Line { public string Name, Text; public bool Warn; public Line(string n, string t, bool w) { Name = n; Text = t; Warn = w; } }
        /// <summary>Plain words for what the choices do together.</summary>
        public List<Line> Outcome(bool builtIn)
        {
            Timing t = Effective(builtIn); bool both = t.Repeat && t.LeaveOut, any = t.Repeat || t.LeaveOut, sound = t.Drift == Drift.Sound, catches = sound && t.Follow, sync = sound && (t.Follow || both) || t.Drift == Drift.Frames && both; List<Line> l = new List<Line>();
            l.Add(new Line("Picture", !any ? "Every frame kept" : t.Follow ? "Every frame kept, except to repair a glitch" : "A frame " + (both ? "repeated or left out" : t.Repeat ? "repeated" : "left out") + " now and then", false));
            l.Add(new Line("Sound", sound ? "Speed changed very slightly" : "Never changed", false));
            l.Add(new Line("Long tapes", sync ? "Stay in sync" : t.Drift == Drift.None ? "Can slowly slip out of sync" : t.Drift == Drift.Frames ? "Can slip: tick both boxes in part 2" : "Can slip: tick Follow the tape's own speed, or both boxes in part 2", !sync));
            l.Add(new Line("Tape glitches", both ? "Missing and extra frames are fixed and listed"
                : catches ? (t.Repeat ? "Missing frames are fixed. For an extra one, the sound" : t.LeaveOut ? "Extra frames are fixed. For a missing one, the sound" : "The sound") + " catches up, so its pitch may change for a moment"
                : any && !t.Follow ? "Only partly fixed: tick both boxes in part 2" : t.Repeat ? "Missing frames are fixed, but an extra one shifts the sync" : t.LeaveOut ? "Extra frames are fixed, but a missing one shifts the sync" : "Each missing or extra frame shifts the sync", !both));
            return l;
        }
        public string Describe(bool builtIn)
        {
            if (!Advanced) return "Default: sound and picture kept matched by repeating or leaving out a frame. The sound is not changed.";
            Timing t = Effective(builtIn); return "Expert, " + Method + ": " + (t.Drift == Drift.Sound ? "sound stretched slightly to stay matched" : t.Drift == Drift.Frames ? "frames repeated or left out to stay matched" : "drift not corrected") + (DeviceOwn && builtIn ? " (left to the device)" : "") + (t.Follow ? "; follows the tape's own speed" : "")
                + "; missing frames " + (t.Repeat ? "repeated, up to " + t.MaxRepeat + " in a row" : "not replaced") + "; extra frames " + (t.LeaveOut ? "left out" : "kept") + ".";
        }
    }
}
