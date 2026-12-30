using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using EasyTapeCapture.Capture;
using EasyTapeCapture.Core;

namespace EasyTapeCapture.UI
{
    sealed class CombineWindow
    {
        readonly Window _w; readonly ListBox _files; readonly Button _start, _add, _remove, _open; readonly ProgressBar _bar; readonly TextBlock _text; readonly RadioButton _repair; readonly StackPanel _options, _buttons; readonly List<string> _paths = new List<string>(); string _folder, _report; Combiner _job; readonly System.Windows.Threading.DispatcherTimer _watch = new System.Windows.Threading.DispatcherTimer(); public Window Window { get { return _w; } }
        T F<T>(string n) where T : class { return (T)_w.FindName(n); }
        public CombineWindow(string folder)
        {
            using (Stream s = typeof(CombineWindow).Assembly.GetManifestResourceStream("Combine.xaml")) _w = (Window)System.Windows.Markup.XamlReader.Load(s);
            _folder = folder; _w.Height = Math.Min(_w.Height, SystemParameters.WorkArea.Height);
            _files = F<ListBox>("Files"); _start = F<Button>("Start"); _add = F<Button>("Add"); _remove = F<Button>("Remove"); _open = F<Button>("OpenReport"); _bar = F<ProgressBar>("Bar"); _text = F<TextBlock>("Text"); _repair = F<RadioButton>("Repair"); _options = F<StackPanel>("Options"); _buttons = F<StackPanel>("Buttons");
            _add.Click += delegate { Add(); }; _remove.Click += delegate { int i = _files.SelectedIndex; if (i >= 0) { _paths.RemoveAt(i); Refresh(); } }; _start.Click += delegate { if (_job != null) { _job.Cancel = true; _text.Text = "Stopping..."; } else Go(); };
            _open.Click += delegate { if (_report != null) Process.Start(_report); }; _files.SelectionChanged += delegate { Buttons(); };
            _w.Closing += delegate (object s, System.ComponentModel.CancelEventArgs e) { if (_job != null) { e.Cancel = true; if (MessageBox.Show(_w, "Stop combining? The unfinished file will be deleted.", "VCG Capture", MessageBoxButton.YesNo) == MessageBoxResult.Yes && _job != null) _job.Cancel = true; } };
            _watch.Interval = TimeSpan.FromMilliseconds(250); _watch.Tick += delegate
            { // capturing always comes first
                Combiner j = _job; if (j == null || j.Cancel) return; bool on = RecordingFlag.IsSet(); if (on == j.Pause) return; j.Pause = on; _text.Text = on ? Waiting : "Continuing...";
            }; _watch.Start(); Refresh();
        }
        const string Waiting = "Paused while a tape is being recorded. This continues by itself when the recording ends.";
        public void Refresh() { _files.Items.Clear(); foreach (string p in _paths) _files.Items.Add(Path.GetFileName(p)); Buttons(); }
        void Buttons() { _start.IsEnabled = _paths.Count >= 2; _add.IsEnabled = _paths.Count < 3; _remove.IsEnabled = _files.SelectedIndex >= 0; }
        public void Put(string f) { if (_paths.Count < 3 && !_paths.Contains(f)) _paths.Add(f); }
        void Add()
        {
            Microsoft.Win32.OpenFileDialog d = new Microsoft.Win32.OpenFileDialog(); d.Title = "Choose recordings of the same tape"; d.Filter = "Recordings (*.avi)|*.avi"; d.Multiselect = true; if (Directory.Exists(_folder)) d.InitialDirectory = _folder;
            if (d.ShowDialog(_w) == true) { foreach (string f in d.FileNames) Put(f); Refresh(); }
        }
        void Go()
        {
            string dir = Path.GetDirectoryName(_paths[0]), stem = Path.Combine(dir, Path.GetFileNameWithoutExtension(_paths[0]) + "_combined"), output = stem + ".avi"; for (int i = 2; File.Exists(output); i++) output = stem + "_" + i + ".avi";
            long need = 1L << 30; foreach (string p in _paths) if (File.Exists(p)) need = Math.Max(need, new FileInfo(p).Length + (1L << 30));
            try { if (new DriveInfo(Path.GetPathRoot(dir)).AvailableFreeSpace < need) { MessageBox.Show(_w, "There is not enough room on this drive. The combined file needs about " + (need / 1000000000) + " GB.", "VCG Capture"); return; } } catch (ArgumentException) { }
            Combiner job = new Combiner(); job.Pause = RecordingFlag.IsSet(); _job = job; job.RepairOnly = _repair.IsChecked == true; string[] files = _paths.ToArray(); _options.IsEnabled = _buttons.IsEnabled = false; _start.Content = "Cancel"; _bar.Value = 0; _bar.Visibility = Visibility.Visible; _open.Visibility = Visibility.Collapsed; _text.Text = job.Pause ? Waiting : "Starting..."; Native.SetThreadExecutionState(0x80000001);
            job.Progress = delegate (double p, string s) { _w.Dispatcher.BeginInvoke(new ThreadStart(delegate { if (_job == job && !job.Cancel && !job.Pause) { _bar.Value = p; _text.Text = s; } })); };
            Thread t = new Thread(delegate ()
            {
                string text; CombineResult r = null; try { r = job.Run(files, output); text = "Finished: " + Path.GetFileName(output) + "\n" + r.Verdict; } catch (OperationCanceledException) { text = "Stopped. Nothing was saved."; } catch (OutOfMemoryException) { text = "These recordings are too long for this PC to combine at once."; } catch (Exception e) { text = "The captures could not be combined.\n" + e.Message; }
                _w.Dispatcher.BeginInvoke(new ThreadStart(delegate { _job = null; Native.SetThreadExecutionState(0x80000000); _text.Text = text; _bar.Visibility = Visibility.Hidden; _options.IsEnabled = _buttons.IsEnabled = true; _start.Content = "Combine"; if (r != null) { _report = r.Report; _open.Visibility = Visibility.Visible; System.Media.SystemSounds.Asterisk.Play(); } }));
            }); t.IsBackground = true; t.Start();
        }
    }
}
