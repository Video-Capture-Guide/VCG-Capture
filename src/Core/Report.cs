using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace EasyTapeCapture.Core
{
    public static class Report
    {
        static readonly CultureInfo C = CultureInfo.InvariantCulture;
        public static string Clock(double s) { TimeSpan t = TimeSpan.FromSeconds(Math.Max(0, s)); return string.Format(C, "{0}:{1:00}:{2:00}.{3:000}", (int)t.TotalHours, t.Minutes, t.Seconds, t.Milliseconds); }
        public static string KindName(EventKind k)
        {
            switch (k)
            {
                case EventKind.Inserted: return "Frame inserted (copy of the one before)";
                case EventKind.Dropped: return "Frame dropped";
                case EventKind.MissingNotReplaced: return "Frame missing and not replaced";
                case EventKind.DriftNotCorrected: return "Timing off by one more frame, not corrected";
                case EventKind.SilenceAdded: return "Silence added";
                case EventKind.SignalLost: return "Tape signal lost";
                case EventKind.RepeatedByDevice: return "Frame repeated by the device";
                case EventKind.ExtraKept: return "Extra frame kept";
                case EventKind.SoundCut: return "Sound left out";
                case EventKind.TimingJump: return "Small timing jump (no frame changed)";
                default: return "Tape signal back";
            }
        }
        public static string ShortName(SyncEvent e)
        { return e.Kind == EventKind.Inserted ? "Inserted" : e.Kind == EventKind.Dropped ? "Dropped" : e.Kind == EventKind.MissingNotReplaced ? "Missing" : e.Kind == EventKind.DriftNotCorrected ? "Drift" : e.Kind == EventKind.SilenceAdded ? "Silence" : e.Kind == EventKind.RepeatedByDevice ? "Repeated by device" : e.Kind == EventKind.ExtraKept ? "Extra" : e.Kind == EventKind.SoundCut ? "Sound left out" : e.Kind == EventKind.TimingJump ? "Timing jump" : "Signal"; }
        public const string CsvHeader = "Time in file,First frame number (from 0),Event,Frames,Milliseconds,Cause,Sync offset before correction ms";
        public static string CsvLine(SyncEvent e) { return string.Join(",", new string[] { Clock(e.Frame / Recorder.Fps), e.Frame.ToString(C), KindName(e.Kind), Math.Abs(e.Count).ToString(C), e.Milliseconds.ToString("0", C), "\"" + e.Cause + "\"", e.OffsetMs.ToString("0.0", C) }); }
        public static string Range(SyncEvent e)
        { return (e.Kind == EventKind.Inserted || e.Kind == EventKind.RepeatedByDevice) && e.Count > 1 ? e.Frame + " to " + (e.Frame + e.Count - 1) : e.Frame.ToString(C); }
        static string Amount(SyncEvent e) { return e.Kind == EventKind.SilenceAdded || e.Kind == EventKind.SoundCut || e.Kind == EventKind.TimingJump ? e.Milliseconds.ToString("0", C) + " ms" : e.Count == 0 ? "" : Math.Abs(e.Count) + (Math.Abs(e.Count) == 1 ? " frame" : " frames"); }

        /// <summary>Times the picture vanished and came back while the tape played. The first ten seconds do not count.</summary>
        static int Dropouts(SyncEngine s) { int n = 0; bool lost = false; foreach (SyncEvent e in s.Events) { if (e.Kind == EventKind.SignalLost) lost = e.Frame > 300; else if (e.Kind == EventKind.SignalBack && lost) { n++; lost = false; } } return n; }
        /// <summary>One plain sentence, and a level: 0 good, 1 fair, 2 problem.</summary>
        public static string Verdict(Recorder r, out int level)
        {
            string v = Judge(r, out level); long n = r.Sync.RepeatedFrames; int gone = level == 2 ? 0 : Dropouts(r.Sync);
            if (gone > 0) { if (level == 0) v = "Good recording. Sound and picture are in sync."; level = 1; v += " The tape signal was lost " + (gone == 1 ? "once" : gone + " times") + ", often at joins between recordings; the report shows where."; }
            if (level == 2 || n == 0) return v;
            if (r.Sync.LongestRepeat >= 30 || 100.0 * n / r.Sync.FramesWritten > 0.02) { if (level == 0) v = "Good recording. Sound and picture are in sync."; level = 1; }
            return v + " The device itself repeated " + n + (n == 1 ? " frame" : " frames") + "; the report shows where.";
        }
        static string Judge(Recorder r, out int level)
        {
            SyncEngine s = r.Sync;
            if (r.Error != null) { level = 2; return "Recording stopped because of an error: " + r.Error.Message; }
            if (s.FramesWritten == 0) { level = 2; return "No picture was recorded. Check the cable, the input choice and that the tape is playing."; }
            if (r.Blank) { level = 2; return "The picture was blank from start to end. Check the cable, the input choice and that the tape is playing."; }
            if (r.BusyLostTotal > 0) { level = 2; return (r.LongestWait >= 2 ? string.Format(C, "The drive stopped for {0:0} seconds and ", r.LongestWait) : "This PC could not keep up and ") + r.BusyLostTotal + " frames were lost. " + (r.LongestWait >= 2 ? "Record to another drive, or stop this one from going to sleep." : "Close other programs or record to a faster drive."); }
            double pct = 100.0 * (s.MissingFrames + s.DroppedFrames) / s.FramesWritten;
            if (r.Options.AudioRate > 0 && r.Peak < 100) { level = 2; return "The recording has no sound. Check the audio cables and the sound device."; }
            if (r.Options.AudioRate > 0 && Math.Abs(s.CurrentOffsetMs) > 60) { level = 1; return string.Format(C, s.Holds ? "Sound and picture were {0:0} ms apart at the end, while a glitch was being corrected." : "Timing was not fully corrected, as you chose. Sound and picture are {0:0} ms apart at the end.", Math.Abs(s.CurrentOffsetMs)); }
            // Extra frames by the dozen are a timing fault; a worn tape loses frames, it does not make them.
            if (s.DroppedFrames >= 8 && 100.0 * s.DroppedFrames / s.FramesWritten > 2) { level = 2; return "Far too many frames were dropped. This is usually a timing fault in this PC or the capture device, not the tape. Restart the PC, make a short test, then record the tape again."; }
            if (pct > 0.5 && s.MissingFrames + s.DroppedFrames >= 8) { level = 2; return "Many frames were missing. Clean the VCR heads, try another VCR, or place a TBC or DVD recorder between the VCR and the device."; }
            if (r.ClippedPercent > 0.05) { level = 1; return "The picture is fine, but the sound is too loud and distorts in places."; }
            if (s.SilenceSeconds > 0.2) { level = 1; return "The device stopped sending sound for a moment. Silence was added there to stay in sync."; }
            if (pct > 0.02) { level = 1; return "Good recording, with a few corrected frames. Sound and picture are in sync."; }
            level = 0; return "Excellent recording. Sound and picture are in sync.";
        }

        public static void Save(Recorder r, out string html, out string csv)
        {
            string stem = Path.Combine(Path.GetDirectoryName(r.Options.Path), Path.GetFileNameWithoutExtension(r.Options.Path));
            html = stem + "_report.html"; csv = stem + "_frames.csv";
            SyncEngine s = r.Sync; double fps = Recorder.Fps, total = Math.Max(0.001, s.FramesWritten / fps); int level; string verdict = Verdict(r, out level);
            // A timing jump is only recognised a moment later, so the list is put in order here.
            List<SyncEvent> list = new List<SyncEvent>(); foreach (SyncEvent e in s.Events) { int at = list.Count; while (at > 0 && list[at - 1].Frame > e.Frame) at--; list.Insert(at, e); }
            using (StreamWriter w = new StreamWriter(csv, false, new UTF8Encoding(true)))
            {
                w.WriteLine(CsvHeader);
                foreach (SyncEvent e in list)
                    w.WriteLine(CsvLine(e));
            }
            using (StreamWriter w = new StreamWriter(html, false, new UTF8Encoding(true)))
            {
                string color = level == 0 ? "#1a7f4b" : level == 1 ? "#9a6700" : "#b42318";
                w.Write("<!DOCTYPE html><html lang=en><meta charset=utf-8><title>Capture report</title><style>body{font:15px 'Segoe UI',Arial,sans-serif;color:#1c2430;max-width:900px;margin:32px auto;padding:0 20px}h1{font-size:24px;margin-bottom:4px}.v{color:#fff;padding:14px 18px;font-size:17px;border-radius:6px;background:" + color + "}table{border-collapse:collapse;width:100%;margin:14px 0}td,th{text-align:left;padding:7px 10px;border-bottom:1px solid #dde2e8;vertical-align:top}th{background:#f3f5f8}small{color:#5b6675}</style>");
                w.Write("<h1>" + H(r.Options.TapeName) + "</h1><small>" + H(Path.GetFileName(r.Options.Path)) + "</small><p class=v>" + H(verdict) + "</p><table>");
                Row(w, "Recorded", r.Started.ToString("yyyy-MM-dd HH:mm", C)); Row(w, "Length", Clock(total)); Row(w, "Device", r.Options.Device); Row(w, "TV standard", Recorder.StandardName + ", 720x" + Recorder.H + ", " + fps.ToString("0.##", C) + " frames a second");
                Row(w, "Timing", r.Options.Timing.Describe(r.Options.BuiltInSound)); if (s.FastestSound < 1 || s.SlowestSound > 1) Row(w, "Speed of the sound", string.Format(C, "Changed by up to {0:0.000}%", 100 * Math.Max(s.SlowestSound - 1, 1 - s.FastestSound))); Row(w, "Why it ended", r.StopReason); Row(w, "Time stamps", r.TimingNote); Row(w, "PC timer check", TimerCheck.Describe(r.TimerSpeed)); Row(w, "Sound timing", r.Options.SoundTiming); Row(w, "Picture path", r.PathNote); Row(w, "Picture levels", r.Options.Levels); Row(w, "Sound level control", r.Options.SoundLevel);
                Row(w, "Frames received from the device", s.FramesReceived.ToString("N0", C)); Row(w, "Left out before the sound started", s.SkippedAtStart.ToString("N0", C)); Row(w, "Frames in the file", s.FramesWritten.ToString("N0", C));
                Row(w, "Frames inserted", s.InsertedFrames.ToString("N0", C)); Row(w, "Frames dropped", s.DroppedFrames.ToString("N0", C));
                Row(w, "Frames lost or possibly lost", s.MissingFrames.ToString("N0", C)); Row(w, "Lost because this PC was busy", r.BusyLostTotal.ToString("N0", C));
                Row(w, "Longest wait for the drive", r.LongestWait.ToString("0.0", C) + " s"); Row(w, "Frames repeated by the device", s.RepeatedFrames.ToString("N0", C)); Row(w, "Drops reported by the device driver", r.DeviceReportedDrops < 0 ? "Not available" : r.DeviceReportedDrops.ToString("N0", C));
                Row(w, "Silence added", s.SilenceSeconds.ToString("0.00", C) + " s"); if (s.SoundCutSeconds > 0) Row(w, "Sound left out", s.SoundCutSeconds.ToString("0.00", C) + " s"); Row(w, "Small timing jumps on the tape", s.TimingJumps.ToString("N0", C)); Row(w, "Largest measured sync offset", s.MaxOffsetMs.ToString("0", C) + " ms");
                w.Write("</table><h2>Where it happened</h2><svg viewBox='0 0 900 40' width=100%><rect y=14 width=900 height=12 fill=#dde2e8 />");
                int marks = 0;
                foreach (SyncEvent e in s.Events) { if (e.Kind == EventKind.SignalBack || marks++ > 3000) continue; w.Write(string.Format(C, "<rect x={0:0.0} y=4 width=2 height=32 fill={1} />", Math.Min(898, 900 * e.Frame / fps / total), e.Kind == EventKind.Dropped ? "#b42318" : e.Kind == EventKind.Inserted ? "#1f6feb" : e.Kind == EventKind.RepeatedByDevice ? "#8250df" : "#9a6700")); }
                w.Write("</svg><small>Blue: inserted. Red: dropped. Purple: repeated by the device. Amber: other.</small>");
                if (s.Events.Count == 0) w.Write("<p>Nothing to report: no frames were inserted, dropped or repeated.</p>");
                else
                {
                    w.Write("<table><tr><th>Time in file<th>Frame<th>What happened<th>Amount<th>Cause</tr>"); int n = 0;
                    foreach (SyncEvent e in list) { if (n++ == 2000) break; w.Write("<tr><td>" + Clock(e.Frame / fps) + "<td>" + Range(e) + "<td>" + KindName(e.Kind) + "<td>" + Amount(e) + "<td>" + H(e.Cause) + "</tr>"); }
                    w.Write("</table>"); if (s.Events.Count > 2000) w.Write("<p>Only the first 2,000 events are shown. The CSV file has them all.</p>");
                }
                w.Write("<p><small>Frame numbers start at 0. Frames lost inside the capture device cannot be seen directly; they are inferred from gaps in the timing, then checked against the movement in the picture where there is enough of it. &quot;Timing correction only&quot; means a frame was repeated to keep the sound matched, but nothing was missing. A small timing jump is a moment where the timing on the tape itself moved by less than one frame. This is usual where one recording ends and another begins, or where the channel was changed. Nothing was changed there, but a few of them can add up to one inserted or dropped frame. A frame repeated by the device is one it sent twice, often to cover a frame it missed. The app left these as they were, and can spot them only when both copies are exactly the same.</small></p></html>");
            }
        }
        static void Row(StreamWriter w, string a, string b) { w.Write("<tr><td>" + a + "<td>" + H(b) + "</tr>"); }
        public static string Html(string s) { return H(s); }
        static string H(string s) { return (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;"); }
    }
}
