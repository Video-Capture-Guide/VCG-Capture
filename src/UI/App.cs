using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EasyTapeCapture.Capture;
using EasyTapeCapture.Core;

namespace EasyTapeCapture.UI
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--combine") { Combine(args); return; }
            bool first; using (Mutex m = new Mutex(true, "EasyTapeCapture", out first))
            {
                if (!first) { MessageBox.Show("VCG Capture, or its older version Easy Tape Capture, is already open.", "VCG Capture"); return; }
                Application a = new Application();
                a.DispatcherUnhandledException += delegate (object s, DispatcherUnhandledExceptionEventArgs e) { MessageBox.Show("Something went wrong:\n\n" + e.Exception.Message + "\n\nA recording in progress continues.", "VCG Capture"); e.Handled = true; };
                a.Run(new Main().Window);
            }
        }
        // Combining runs as a separate, low-priority program, so it can neither slow down nor crash a recording.
        static void Combine(string[] args)
        {
            bool first; using (Mutex m = new Mutex(true, "EasyTapeCapture.Combine", out first))
            {
                if (!first) { Native.ShowOther("Combine Recordings"); return; }
                try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; } catch (System.ComponentModel.Win32Exception) { }
                Application a = new Application(); a.DispatcherUnhandledException += delegate (object s, DispatcherUnhandledExceptionEventArgs e) { MessageBox.Show("Something went wrong:\n\n" + e.Exception.Message, "VCG Capture"); e.Handled = true; };
                CombineWindow c = new CombineWindow(EasyTapeCapture.UI.Main.SavedFolder()); for (int i = 1; i < args.Length; i++) c.Put(args[i]); c.Refresh(); a.Run(c.Window);
            }
        }
    }

    sealed class Main
    {
        const string Practice = "Practice mode (no device)", NoSound = "No sound", FromVideo = "The capture device";
        const double BytesPerHour = 34e9; const long MinFree = 1L << 30;
        public readonly Window Window; RecordingFlag _flag;
        readonly Image _picture; readonly TextBlock _message, _folder, _status, _detail, _icon, _time1, _timeNote, _sync, _syncNote, _ins, _insNote, _drop, _dropNote, _loud, _detailLine, _note, _nameNote, _space; readonly Border _banner, _iconBack, _syncTile, _insTile, _dropTile, _soundTile; readonly ProgressBar _left, _right; readonly CheckBox _listen; readonly ListBox _log;
        readonly ComboBox _device, _sound, _stopAfter, _shift; readonly RadioButton _sVideo, _composite, _byApp, _byHand, _asIs, _plain, _timed; readonly TextBox _tape; readonly Button _record, _openReport, _props, _refresh, _browse, _again, _details; readonly StackPanel _settings, _expert; readonly FrameworkElement _side, _tiles, _detailsBox;
        readonly DispatcherTimer _fast = new DispatcherTimer(DispatcherPriority.Background), _slow = new DispatcherTimer();
        WriteableBitmap _bmp = NewBitmap(); static WriteableBitmap NewBitmap() { return new WriteableBitmap(720, Recorder.H / 2, 96, 96, PixelFormats.Bgr32, null); } readonly byte[] _rgb = new byte[720 * Recorder.MaxH / 2 * 4];
        readonly byte[] _shot = new byte[Recorder.MaxFrameBytes]; int _shotReady; // 0 = capture thread may fill it, 1 = window may show it
        readonly Dictionary<string, string> _set = new Dictionary<string, string>(); List<DeviceInfo> _videos = new List<DeviceInfo>(), _audios = new List<DeviceInfo>();
        readonly LevelsPanel _levels; readonly ScrollViewer _setupPage, _levelsPage; readonly PcWatch _time = PcWatch.StartNew();
        ISource _src; volatile Recorder _rec; volatile Speaker _speaker; volatile bool _signal = true; volatile int _pl, _pr; long _lastVideo; volatile bool _flat; bool _loading = true, _stopping; string _report, _folderPath;
        readonly AdvancedPanel _advanced; Timing _timing = Timing.Basic(); int _step = 1; bool _fixing; string _levelsBy = "", _hint = ""; // _step: 1 device, 2 brightness, 3 sync, 4 file name, 5 stop time, 6 record. _fixing: came back from step 6 to change one thing
        readonly InputFinder _find = new InputFinder(); bool _finished, _stalled, _sawPicture, _notFlat, _doneOk, _showDetails; double _pictureAt, _soundAt; int _loudest, _lateIns, _lateDrop; string _problem, _doneHead, _doneText, _doneFile;
        static string InAppData(string folder) { return Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), folder), "settings.txt"); }
        static string SettingsFile { get { return InAppData("VCG Capture"); } }
        /// <summary>The settings to read: until this version has saved its own, those of Easy Tape Capture, the app's name before 0.9.</summary>
        static string SettingsToRead { get { string old = InAppData("EasyTapeCapture"); return !File.Exists(SettingsFile) && File.Exists(old) ? old : SettingsFile; } }
        T F<T>(string n) where T : class { return (T)Window.FindName(n); }

        public Main()
        {
            using (Stream s = typeof(Main).Assembly.GetManifestResourceStream("Main.xaml")) Window = (Window)System.Windows.Markup.XamlReader.Load(s);
            _picture = F<Image>("Picture"); _message = F<TextBlock>("Message"); _folder = F<TextBlock>("Folder"); _status = F<TextBlock>("Status"); _detail = F<TextBlock>("Detail");
            _icon = F<TextBlock>("Icon"); _banner = F<Border>("Banner"); _iconBack = F<Border>("IconBack"); _again = F<Button>("Again"); _details = F<Button>("Details"); _side = F<FrameworkElement>("Side"); _tiles = F<FrameworkElement>("Tiles"); _detailsBox = F<FrameworkElement>("DetailsBox"); _expert = F<StackPanel>("ExpertSettings");
            _time1 = F<TextBlock>("Time"); _timeNote = F<TextBlock>("TimeNote"); _sync = F<TextBlock>("Sync"); _syncNote = F<TextBlock>("SyncNote"); _ins = F<TextBlock>("Inserted"); _insNote = F<TextBlock>("InsertedNote"); _drop = F<TextBlock>("Dropped"); _dropNote = F<TextBlock>("DroppedNote"); _loud = F<TextBlock>("Loud"); _detailLine = F<TextBlock>("DetailLine"); _note = F<TextBlock>("Note"); _nameNote = F<TextBlock>("NameNote"); _space = F<TextBlock>("SpaceLine"); _plain = F<RadioButton>("SyncPlain"); _timed = F<RadioButton>("StopTimed"); StepRow(); F<Image>("AboutLogo").Source = F<Image>("Logo").Source = Art("logo.png"); F<Image>("Splash").Source = Art("splash.png");
            _syncTile = F<Border>("SyncTile"); _insTile = F<Border>("InsertedTile"); _dropTile = F<Border>("DroppedTile"); _soundTile = F<Border>("SoundTile");
            _left = F<ProgressBar>("Left"); _right = F<ProgressBar>("Right"); _listen = F<CheckBox>("Listen"); _log = F<ListBox>("Log"); _device = F<ComboBox>("Device"); _sound = F<ComboBox>("Sound"); _stopAfter = F<ComboBox>("StopAfter"); _shift = F<ComboBox>("Shift");
            _sVideo = F<RadioButton>("SVideo"); _composite = F<RadioButton>("Composite"); _byApp = F<RadioButton>("LevelAuto"); _byHand = F<RadioButton>("LevelHand"); _asIs = F<RadioButton>("LevelNormal"); _advanced = new AdvancedPanel(Window); _advanced.BuiltIn = delegate { return BuiltInSound; }; _tape = F<TextBox>("Tape"); _record = F<Button>("Record"); _openReport = F<Button>("OpenReport"); _props = F<Button>("Props"); _refresh = F<Button>("Refresh"); _browse = F<Button>("Browse"); _settings = F<StackPanel>("Settings");
            // Small screens (an 800x600 capture PC, for example) get a window that fits.
            Window.Width = Math.Min(Window.Width, SystemParameters.WorkArea.Width); Window.Height = Math.Min(Window.Height, SystemParameters.WorkArea.Height);
            _picture.Source = _bmp;
            foreach (string t in new string[] { "After 30 minutes", "After 1 hour", "After 2 hours", "After 4 hours", "After 6 hours", "After 8 hours" }) _stopAfter.Items.Add(t);
            LoadSettings();
            _setupPage = F<ScrollViewer>("SetupPage"); _levelsPage = F<ScrollViewer>("LevelsPage"); _levels = new LevelsPanel(Window); Page(_setupPage);
            SetupClicks(); F<Button>("Expert").Click += delegate { _inTools = true; Stage(); F<Button>("ToolsDone").Focus(); }; F<Button>("ToolsDone").Click += delegate { _inTools = false; Stage(); };
            string version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString(3); Window.Title = "VCG Capture " + version; F<TextBlock>("AboutVersion").Text = "Version " + version;
            F<Button>("About").Click += delegate { _inAbout = true; Stage(); F<Button>("AboutDone").Focus(); }; F<Button>("AboutDone").Click += delegate { _inAbout = false; Stage(); };
            _again.Click += delegate { if (_src == null) { Scan(); Open(true); } else { _find.Reset(true); Stage(); } };
            _details.Click += delegate { _showDetails = !_showDetails; Stage(); };
            _levels.Changed = delegate { _set[_levelsKey] = _levels.Saved; }; F<Button>("Auto").Click += delegate { Stage(); }; // Record is off from the first moment of a check
            _tape.TextChanged += delegate { NameLine(); }; Window.Activated += delegate { NameLine(); };
            _device.SelectionChanged += delegate { if (!_loading) { MatchSound(); Open(true); } }; _sound.SelectionChanged += delegate { if (!_loading) Open(false); }; _shift.SelectionChanged += delegate { if (!_filling && _shift.SelectedIndex >= 0) { _set[ShiftKey] = _shift.SelectedIndex == 0 ? "auto" : Shifts[_shift.SelectedIndex - 1].ToString(CultureInfo.InvariantCulture); SaveSettings(); } };
            _sVideo.Checked += delegate { if (!_loading) Open(false); }; _composite.Checked += delegate { if (!_loading) Open(false); }; foreach (string n in Tv) F<RadioButton>("Tv" + n).Checked += delegate { if (!_loading) Open(true); }; _volume.ValueChanged += delegate { if (_fillVolume || _src == null || _src.SoundLevel == null) return; _src.SoundLevel.Volume = _volume.Value / 100; _volumeText.Text = _volume.Value.ToString("0") + "%"; };
            _refresh.Click += delegate { Scan(); Open(true); }; _props.Click += delegate { ShowProps(); }; _browse.Click += delegate { Browse(); };
            _record.Click += delegate { if (_rec != null) End("Stopped by you"); else if ((DateTime.Now - _ended).TotalSeconds > 1.5) { if (_finished) Another(); else if (_time.Elapsed.TotalSeconds - _movedAt > 1) Begin(); } /* a double-click on Next must not start a recording */ };
            F<Button>("Combine").Click += delegate { SaveSettings(); try { Process.Start(typeof(Main).Assembly.Location, "--combine"); } catch (System.ComponentModel.Win32Exception e) { MessageBox.Show(Window, "The Combine window could not open.\n\n" + e.Message, "VCG Capture"); } };
            _openReport.Click += delegate { if (_report != null) Process.Start(_report); }; _listen.Click += delegate { SetListen(); }; F<Button>("ShowFile").Click += delegate { ShowFile(); };
            _fast.Interval = TimeSpan.FromMilliseconds(RenderCapability.Tier >> 16 == 0 ? 66 : 33); _fast.Tick += delegate { Meters(); }; _draw = Draw; F<Grid>("PicBox").SizeChanged += delegate { Shape(); }; _slow.Interval = TimeSpan.FromMilliseconds(500); _slow.Tick += delegate { Tick(); }; Window.SizeChanged += delegate { Stage(); }; EmptyTiles(); NameLine();
            Window.Loaded += delegate
            {
#if UITEST
                if (Environment.GetEnvironmentVariable("ETC_SOFT") == "1") ((HwndSource)PresentationSource.FromVisual(Window)).CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
#endif
                Scan(); Open(true); _fast.Start(); _slow.Start(); };
            Window.Closing += delegate (object s, System.ComponentModel.CancelEventArgs e)
            {
                if (_rec != null && MessageBox.Show(Window, "A recording is in progress. Stop it and close?", "VCG Capture", MessageBoxButton.YesNo) != MessageBoxResult.Yes) { e.Cancel = true; return; }
                if (_rec != null) End("The app was closed"); _levels.Stop(); SaveSettings(); Close();
            };
        }

        static readonly string[] Tv = { "Ntsc", "Pal", "Secam" };
        TvStandard Chosen { get { for (int i = 1; i < 3; i++) if (F<RadioButton>("Tv" + Tv[i]).IsChecked == true) return (TvStandard)i; return TvStandard.Ntsc; } }
        bool _fillVolume; Slider _volume { get { return F<Slider>("Volume"); } } TextBlock _volumeText { get { return F<TextBlock>("VolumeText"); } }
        void ShowVolume()
        {
            ISoundLevel v = _src == null ? null : _src.SoundLevel; bool sound = _src != null && _src.AudioRate > 0; _fillVolume = true; Show(F<FrameworkElement>("VolumeRow"), v != null);
            if (v != null) { _volume.Value = Math.Round(v.Volume * 100); _volumeText.Text = _volume.Value.ToString("0") + "%"; } _fillVolume = false;
            F<TextBlock>("VolumeNote").Text = !sound ? "No sound is being recorded." : v != null ? "Set it on a loud part. Too loud cannot be repaired later; a little quiet can." : "This device has no volume control that Windows can change. If it is too loud, use a VCR output or adapter with its own volume. Quiet sound can be raised later in an editor.";
        }
        void Page(ScrollViewer p)
        { _levels.Visible = p == _levelsPage; foreach (ScrollViewer x in new ScrollViewer[] { _setupPage, _levelsPage }) x.Visibility = x == p ? Visibility.Visible : Visibility.Collapsed; }
        void Another() { _finished = false; NewTape(_src == null ? 1 : 2); }
        void NewTape(int step) { _levels.Stop(); _tape.Text = ""; NameLine(); _showDetails = false; _levels.Forget(); ClearLevels(); EmptyTiles(); _fixing = false; Go(step); }
        /// <summary>The brightness step has to be done again before recording.</summary>
        void ClearLevels() { _levelsBy = _hint = ""; _byApp.IsChecked = _byHand.IsChecked = _asIs.IsChecked = false; if (_step > 2) _step = 2; }
        /// <summary>The sound comes from the capture device itself, directly or as its own sound device.</summary>
        bool BuiltInSound { get { DeviceInfo v = _device.SelectedItem as DeviceInfo, a = _sound.SelectedItem as DeviceInfo; return (_sound.SelectedItem ?? "").ToString() != NoSound && (v == null || a == null || DeviceSource.MatchAudio(v, _audios) == a); } }
        void SetupClicks()
        {
            _byApp.Checked += delegate { _hint = ""; if (!_levels.Checking) _levels.Start(); Stage(); }; RoutedEventHandler byHand = delegate { _hint = ""; _levels.Stop(); Page(_levelsPage); Stage(); }; _byHand.Checked += byHand; _byHand.Click += byHand; /* a second press opens the sliders again */ _asIs.Checked += delegate { _hint = ""; _levels.UseNormal(); Stage(); };
            F<Button>("Next").Click += delegate { if (_time.Elapsed.TotalSeconds - _movedAt > 0.4) NextStep(); }; _tape.KeyDown += delegate (object s, System.Windows.Input.KeyEventArgs e) { if (e.Key == System.Windows.Input.Key.Enter) { e.Handled = true; NextStep(); } };
            F<Button>("Back").Click += delegate { if (_levels.Visible) { Page(_setupPage); Stage(); return; } if (_levels.Checking) { _levels.Stop(); _byApp.IsChecked = false; } Go(_step - 1); };
            for (int i = 1; i <= 5; i++) { int to = i; F<Button>("Change" + i).Click += delegate { _fixing = true; Go(to); }; }
            F<Button>("ToBasic").Click += delegate { _plain.IsChecked = true; _timing = Timing.Basic(); _inAdvanced = false; SaveSettings(); Stage(); }; F<Button>("AdvancedBack").Click += delegate { _inAdvanced = false; Stage(); }; F<Button>("AdvancedDone").Click += delegate { _timing = _advanced.Value; _inAdvanced = false; SaveSettings(); Forward(); };
            _stopAfter.DropDownOpened += delegate { _timed.IsChecked = true; }; _timed.Checked += delegate { _stopAfter.Opacity = 1; }; _timed.Unchecked += delegate { _stopAfter.Opacity = 0.5; };
            CheckBox never = F<CheckBox>("NoWelcome"); F<Button>("WelcomeNext").Click += delegate { if (never.IsChecked == true) { _set["welcome"] = "0"; SaveSettings(); } Show(F<FrameworkElement>("Welcome"), false); _movedAt = _time.Elapsed.TotalSeconds; }; Show(F<FrameworkElement>("Welcome"), Get("welcome", "1") != "0");
            FrameworkElement ask = F<FrameworkElement>("Ask"); F<Button>("StartOver").Click += delegate { Show(ask, true); F<Button>("AskNo").Focus(); }; F<Button>("AskNo").Click += delegate { Show(ask, false); }; F<Button>("AskYes").Click += delegate { Show(ask, false); NewTape(1); };
        }
        string _saved; /* the finished recording */ bool _inAdvanced, _inTools, _inAbout; int _shownStep = -1;
        void OpenAdvanced() { _advanced.Show(); _inAdvanced = true; Stage(); F<Button>("AdvancedDone").Focus(); }
        double _movedAt = -10;
        void Go(int step) { _step = step; _hint = ""; _movedAt = _time.Elapsed.TotalSeconds; if (step == 6) _fixing = false; Page(_setupPage); Stage(); if (step == 4) { _tape.Focus(); _tape.CaretIndex = _tape.Text.Length; } }
        /// <summary>The next step, or straight back to the Record page when only one thing had to be changed.</summary>
        void Forward() { Go(_fixing ? _levelsBy == "" ? 2 : 6 : _step + 1); }
        void NextStep()
        {
            if (_rec != null || _finished || _step > 5 || !F<Button>("Next").IsEnabled) return;
            if (_step == 2)
            {
                if (_byHand.IsChecked != true && _asIs.IsChecked != true && !(_byApp.IsChecked == true && _levels.IsSet)) { _hint = "Choose one to continue."; Stage(); return; }
                _levelsBy = _byApp.IsChecked == true ? "Set by the app" : _byHand.IsChecked == true ? "Adjusted by hand" : "Device's normal levels";
            }
            if (_step == 3) { if (_plain.IsChecked != true) { OpenAdvanced(); return; } _timing = Timing.Basic(); }
            SaveSettings(); Forward();
        }
        int StopPick { get { return _timed.IsChecked == true ? _stopAfter.SelectedIndex + 1 : 0; } }
        static BitmapSource Art(string name) { using (Stream s = typeof(Main).Assembly.GetManifestResourceStream(name)) return BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad); }
        static readonly string[] StepNames = { "Device", "Levels", "Sync", "File name", "Stop time", "Record" }, Titles = { "Select your capture device", "Set the picture and sound levels", "Select the sync settings", "Name your recording", "When should the recording stop?", "Ready to record" };
        readonly Border[] _dots = new Border[6]; readonly TextBlock[] _dotText = new TextBlock[6], _dotName = new TextBlock[6];
        void StepRow()
        {
            UniformGrid g = F<UniformGrid>("StepRow"); g.Columns = 6;
            for (int i = 0; i < 6; i++)
            {
                TextBlock n = _dotText[i] = new TextBlock(), t = _dotName[i] = new TextBlock(); n.FontFamily = new FontFamily("Segoe UI, Segoe UI Symbol"); n.FontWeight = FontWeights.SemiBold; n.HorizontalAlignment = HorizontalAlignment.Center; n.VerticalAlignment = t.VerticalAlignment = VerticalAlignment.Center; t.Text = StepNames[i]; t.Margin = new Thickness(7, 0, 0, 0);
                Border b = _dots[i] = new Border(); b.Width = b.Height = 26; b.CornerRadius = new CornerRadius(13); b.BorderThickness = new Thickness(2); b.Child = n; StackPanel p = new StackPanel(); p.Orientation = Orientation.Horizontal; p.Children.Add(b); p.Children.Add(t); g.Children.Add(p);
            }
        }
        /// <param name="now">1 to 6; 7 when everything is done.</param>
        void Mark(int now)
        {
            for (int i = 0; i < 6; i++)
            {
                bool done = i + 1 < now, here = i + 1 == now; _dotText[i].Text = done ? "\u2713" : (i + 1).ToString(); _dots[i].BorderBrush = Rgb(done || here ? 0x1F5FBF : 0xB4BDC9); _dots[i].Background = Rgb(here ? 0x1F5FBF : done ? 0xDCE8FA : 0xFFFFFF);
                _dotText[i].Foreground = Rgb(here ? 0xFFFFFF : done ? 0x1F5FBF : 0x5B6675); _dotName[i].Foreground = Rgb(here ? 0x1C2430 : done ? 0x1F5FBF : 0x5B6675); _dotName[i].FontWeight = here ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }
        void ShowSetup(bool idle, bool ready)
        {
            int page = _finished ? 7 : _rec != null ? -1 : _step; if (page != _shownStep) { _shownStep = page; _setupPage.ScrollToTop(); Mark(_finished ? 7 : _rec != null ? 6 : _step); } Button next = F<Button>("Next");
            Show(F<FrameworkElement>("StepSound"), _step == 2); string[] boxes = { "StepDevice", "StepOne", "StepSync", "StepName", "StepStop", "StepReady" }; for (int i = 0; i < 6; i++) Show(F<FrameworkElement>(boxes[i]), _step == i + 1);
            Show(_record, !idle || _step == 6); Show(next, idle && _step < 6); next.Content = _fixing && _levelsBy != "" ? "Done" : "Next"; next.IsEnabled = _step == 1 ? ready : _step != 2 || !_levels.Checking && (_byApp.IsChecked != true || _levels.IsSet); /* wait for the check */
            Show(F<Button>("Back"), idle && (_step > 1 && !_fixing || _levels.Visible)); Show(F<FrameworkElement>("AdvancedPage"), idle && _inAdvanced); F<Button>("AdvancedDone").Content = _fixing ? "Done" : "Next"; Show(F<FrameworkElement>("StartOver"), idle && _step > 1); Show(F<FrameworkElement>("ToolsPage"), idle && _inTools); Show(F<FrameworkElement>("AboutPage"), idle && _inAbout); Show(F<FrameworkElement>("About"), idle && _step == 1); Show(F<FrameworkElement>("Expert"), idle && _step == 1);
            F<TextBlock>("PageTitle").Text = _rec != null ? "Recording" : _finished ? "Recording finished" : _levels.Visible ? "Adjust the brightness and contrast" : Titles[_step - 1]; F<TextBlock>("HeadNote").Text = _rec != null ? Path.GetFileName(_rec.Options.Path) : _finished ? _doneFile : "";
            TextBlock hint = F<TextBlock>("StepHint"); hint.Text = _hint; Show(hint, idle && _step == 2 && _hint != ""); Show(F<Button>("Auto"), _byApp.IsChecked == true);
            _byApp.IsEnabled = _byHand.IsEnabled = ready && _levels.Adjustable; _asIs.IsEnabled = !_levels.Checking || _byApp.IsChecked == true;
            if (_step != 6) return; string name = FileNames.Clean(_tape.Text);
            string[] sum = { (_device.SelectedItem ?? "None") + ", " + InputName(_sVideo.IsChecked == true) + ", " + Recorder.StandardName, _levels.Adjustable || _src == null ? _levelsBy : "Not adjustable on this device", _timing.Advanced ? "Expert, " + _timing.Method : "Default settings", name == "" ? "Tape_ plus the date and time" : Path.GetFileName(FileNames.Stem(_folderPath, _tape.Text, false, DateTime.Now)), StopPick == 0 ? "When I press Stop" : _stopAfter.SelectedItem.ToString() };
            for (int i = 0; i < 5; i++) { TextBlock t = F<TextBlock>("Sum" + (i + 1)); if (t.Text != sum[i]) { t.Text = sum[i]; t.ToolTip = sum[i]; } }
        }
        DateTime _ended = DateTime.MinValue; // a double-click on Stop must not start a new recording
        /// <summary>An example until something is typed, then the exact file name.</summary>
        void NameLine() { _nameNote.Text = FileNames.Clean(_tape.Text) == "" ? "Example: 1994-06-12_Grandmas_Birthday\nIf left empty: Tape_ plus the date and time" : "Saves as " + Path.GetFileName(FileNames.Stem(_folderPath, _tape.Text, false, DateTime.Now)) + ".avi"; }
        string _levelsKey = "";
        string LevelsKey() { return "levels " + (_device.SelectedItem ?? "").ToString().Replace("=", "") + (_sVideo.IsChecked == true ? " svideo" : " composite") + (Chosen == TvStandard.Ntsc ? "" : " " + Chosen.ToString().ToLowerInvariant()); }
        string Get(string k, string d) { string v; return _set.TryGetValue(k, out v) ? v : d; }
        void LoadSettings()
        {
            try { foreach (string l in File.ReadAllLines(SettingsToRead)) { int i = l.IndexOf('='); if (i > 0) _set[l.Substring(0, i)] = l.Substring(i + 1); } } catch (IOException) { } catch (UnauthorizedAccessException) { }
            _folderPath = Get("folder", DefaultFolder); _folder.Text = _folderPath; _folder.ToolTip = _folderPath;
            _sVideo.IsChecked = Get("svideo", "0") == "1"; _composite.IsChecked = !_sVideo.IsChecked; foreach (string tv in Tv) F<RadioButton>("Tv" + tv).IsChecked = Get("standard", "Ntsc") == tv; if (Chosen == TvStandard.Ntsc) F<RadioButton>("TvNtsc").IsChecked = true; _advanced.ShowNames = Get("vdnames", "1") == "1";
            // "Do not correct timing" from before version 0.8 lives on as a custom Advanced choice.
            string old = Get("keepall", "0") == "1" ? Timing.Untouched().Save() : null; _set.Remove("keepall"); _set.Remove("stopblank"); _set.Remove("tbc"); /* no longer used */ Timing t = Timing.Load(Get("timing", old ?? "")); _advanced.Value = t; _timing = Get("mode", old == null ? "basic" : "advanced") == "advanced" ? t : Timing.Basic(); _plain.IsChecked = !_timing.Advanced; F<RadioButton>("SyncExpert").IsChecked = _timing.Advanced;
            int n; int.TryParse(Get("stopafter", "0"), out n); n = Math.Max(0, Math.Min(n, _stopAfter.Items.Count)); _stopAfter.SelectedIndex = n == 0 ? 2 : n - 1; /* 2 hours */ _stopAfter.Opacity = n == 0 ? 0.5 : 1; _timed.IsChecked = n > 0; F<RadioButton>("StopManual").IsChecked = n == 0;
        }
        static string DefaultFolder { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Tape captures"); } }
        public static string SavedFolder() { try { foreach (string l in File.ReadAllLines(SettingsToRead)) if (l.StartsWith("folder=")) return l.Substring(7); } catch (IOException) { } catch (UnauthorizedAccessException) { } return DefaultFolder; }
        void SaveSettings()
        {
            _set["folder"] = _folderPath; _set["standard"] = Chosen.ToString(); _set["svideo"] = _sVideo.IsChecked == true ? "1" : "0"; _set["mode"] = _timing.Advanced ? "advanced" : "basic"; _set["timing"] = _advanced.Value.Save(); _set["vdnames"] = _advanced.ShowNames ? "1" : "0"; _set["stopafter"] = StopPick.ToString();
            _set["device"] = _device.SelectedItem == null ? "" : _device.SelectedItem.ToString(); _set["sound"] = _sound.SelectedItem == null ? "" : _sound.SelectedItem.ToString();
            try { Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)); List<string> l = new List<string>(); foreach (KeyValuePair<string, string> k in _set) l.Add(k.Key + "=" + k.Value); File.WriteAllLines(SettingsFile, l.ToArray()); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        void Scan()
        {
            _loading = true; string want = _device.SelectedItem == null ? Get("device", "") : _device.SelectedItem.ToString(), sound = _sound.SelectedItem == null ? Get("sound", "") : _sound.SelectedItem.ToString(); if (sound == "From the capture device") sound = FromVideo; // its name before 0.8.2
            _videos = DeviceSource.List(true); _audios = DeviceSource.List(false); _device.Items.Clear(); _sound.Items.Clear();
            foreach (DeviceInfo d in _videos) _device.Items.Add(d); _device.Items.Add(Practice);
            foreach (DeviceInfo d in _audios) _sound.Items.Add(d); _sound.Items.Add(FromVideo); _sound.Items.Add(NoSound);
            _device.SelectedIndex = -1; bool found = false;
            foreach (object o in _device.Items) if (o.ToString() == want) { _device.SelectedItem = o; found = true; break; }
            if (!found) foreach (DeviceInfo d in _videos) { string n = d.Name.ToLowerInvariant(); if (n.Contains("gv-usb") || n.Contains("gvusb") || n.Contains("ati ") || n.Contains("600 usb") || n.Contains("polaris")) { _device.SelectedItem = d; break; } }
            MatchSound(); if (found) foreach (object o in _sound.Items) if (o.ToString() == sound) { _sound.SelectedItem = o; break; }
            _loading = false;
        }
        void MatchSound()
        {
            bool was = _loading; _loading = true; DeviceInfo v = _device.SelectedItem as DeviceInfo, a = v == null ? null : DeviceSource.MatchAudio(v, _audios);
            _sound.SelectedItem = a != null && !DeviceSource.IsAti600(v) ? (object)a : FromVideo; _loading = was;
        }

        // Milliseconds the sound is moved; below zero is earlier.
        static readonly int[] Shifts = { 0, -20, -40, -60, -80, -100, -120, -160, -200, 40, 80 }; bool _filling;
        string ShiftKey { get { return "soundtiming " + (_device.SelectedItem ?? "").ToString().Replace("=", "") + " / " + (_sound.SelectedItem ?? "").ToString().Replace("=", ""); } }
        int AutoShift()
        {
            DeviceInfo v = _device.SelectedItem as DeviceInfo, a = _sound.SelectedItem as DeviceInfo; if (v == null || _sound.SelectedItem == null || _sound.SelectedItem.ToString() == NoSound) return 0;
            return DeviceSource.SoundShift(v, a, _audios);
        }
        static string ShiftName(int ms) { return ms == 0 ? "no change" : Math.Abs(ms) + " ms " + (ms < 0 ? "earlier" : "later"); }
        void FillShift()
        {
            _filling = true; _shift.Items.Clear(); _shift.Items.Add("Automatic (" + ShiftName(AutoShift()) + ")"); foreach (int ms in Shifts) _shift.Items.Add(ms == 0 ? "No change" : ShiftName(ms));
            int want; _shift.SelectedIndex = int.TryParse(Get(ShiftKey, Get(ShiftKey.Replace(FromVideo, "From the capture device"), "auto")), NumberStyles.Integer, CultureInfo.InvariantCulture, out want) ? Array.IndexOf(Shifts, want) + 1 : 0; _filling = false;
        }
        int ShiftMs { get { return _shift.SelectedIndex <= 0 ? AutoShift() : Shifts[_shift.SelectedIndex - 1]; } }

        // A drive that went to sleep needs several seconds to wake up. A tiny write now and then keeps it ready while a device is connected.
        double _woke = -1000; int _waking;
        void KeepDriveAwake()
        {
            double now = _time.Elapsed.TotalSeconds; if (now - _woke < 60 || _waking != 0) return; _woke = now; Interlocked.Exchange(ref _waking, 1); string dir = _folderPath;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { while (dir != null && !Directory.Exists(dir)) dir = Path.GetDirectoryName(dir); if (dir != null) using (FileStream f = new FileStream(Path.Combine(dir, "~VCGCapture.tmp"), FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough | FileOptions.DeleteOnClose)) f.Write(new byte[4096], 0, 4096); }
                catch (Exception) { } // a drive that cannot be written to is reported when recording starts
                finally { Interlocked.Exchange(ref _waking, 0); }
            });
        }

        void Close()
        {
            _levels.Stop(); _levels.Attach(null, "");
            Speaker sp = _speaker; _speaker = null; if (sp != null) sp.Dispose();
            if (_src != null) { _src.Dispose(); _src = null; } _pl = _pr = 0; _lastVideo = 0; _signal = true; _flat = false;
        }
        /// <param name="look">Try the other input if this one has no signal.</param>
        void Open(bool look) { if (_rec != null) return; _find.Reset(look); Connect(); }
        /// <summary>Opens the device. When its sound will not open, tries the other place the same device may offer it.</summary>
        ISource OpenDevice(DeviceInfo v, string choice, bool s)
        {
            DeviceInfo a = _sound.SelectedItem as DeviceInfo;
            try { return new DeviceSource(v, a, choice == FromVideo, s); }
            catch (NoSoundException first)
            {
                DeviceInfo match = DeviceSource.MatchAudio(v, _audios); if (match == null || a != null && a != match) throw; // the person chose something unrelated, so leave it
                bool own = a != null; DeviceSource r;
                try { r = new DeviceSource(v, own ? null : match, own, s); }
                catch (NoSoundException second) { first.Details += "\r\n===== Then tried: " + (own ? FromVideo : match.Name) + "\r\n" + second.Details; throw first; }
                bool was = _loading; _loading = true; _sound.SelectedItem = own ? (object)FromVideo : match; _loading = was; FillShift(); return r;
            }
        }
        void Connect()
        {
            Close(); Recorder.Use(Chosen); if (_bmp.PixelHeight != Recorder.H / 2) { _bmp = NewBitmap(); _picture.Source = _bmp; } Array.Clear(_rgb, 0, _rgb.Length); _bmp.WritePixels(new Int32Rect(0, 0, 720, Recorder.H / 2), _rgb, 2880, 0); Thread.VolatileWrite(ref _shotReady, 0);
            _message.Text = ""; _problem = null; _pictureAt = _soundAt = _time.Elapsed.TotalSeconds; _stalled = false;
            if (_device.SelectedItem == null) { if (_step > 1 && !_finished) { _step = 1; Page(_setupPage); } _message.Text = "If your device is not in the list, its driver may be missing.\nTo look around without a device, choose Practice mode."; Stage(); return; }
            FillShift(); Window.Cursor = System.Windows.Input.Cursors.Wait;
            try
            {
                DeviceInfo v = _device.SelectedItem as DeviceInfo; string choice = _sound.SelectedItem == null ? NoSound : _sound.SelectedItem.ToString(); bool s = _sVideo.IsChecked == true;
                if (v == null) _src = new PracticeSource(s); else _src = OpenDevice(v, choice, s);
                _src.Video += OnVideo; _src.Audio += OnAudio; _src.Start(); SetListen(); string before = _levelsKey; _levelsKey = LevelsKey(); if (before != "" && before != _levelsKey) ClearLevels(); /* levels belong to one device and input */ _levels.Attach(_src.Levels, Get(_levelsKey, ""));
            }
            catch (NoSoundException e) { Close(); _message.Text = e.Message + SaveSoundDetails(e.Details); _problem = "The sound is not ready"; }
            catch (Exception e) { Close(); _message.Text = e.Message; _problem = "The device is not ready"; }
            finally { Window.Cursor = null; }
            ShowVolume(); Stage();
        }
        /// <summary>Writes what the sound device answered to a small text file, so the cause can be found. Returns the line that tells the person.</summary>
        string SaveSoundDetails(string details)
        {
            try
            {
                StringBuilder b = new StringBuilder("VCG Capture " + System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString(3) + ", sound problem, " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).AppendLine().AppendLine(Environment.OSVersion.VersionString)
                    .AppendLine("Picture: " + _device.SelectedItem).AppendLine("Sound: " + _sound.SelectedItem).AppendLine().AppendLine("Picture devices:");
                foreach (DeviceInfo d in _videos) b.AppendLine("  " + d.Name + "  [" + d.Id + "]"); b.AppendLine().AppendLine("Sound devices:"); foreach (DeviceInfo d in _audios) b.AppendLine("  " + d.Name + "  [" + d.Id + "]");
                string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "VCG Capture sound details.txt"); File.WriteAllText(f, b.AppendLine().Append(details).ToString()); return "\n\nThe details are on your desktop, in \"" + Path.GetFileName(f) + "\".";
            }
            catch (Exception) { return ""; } // the message itself matters more
        }
        string InputName(bool sVideo) { return sVideo ? "S-Video" : "Composite"; }
        /// <summary>Changes the input for the person, without treating it as their choice.</summary>
        void SwitchInput() { bool was = _loading, s = _sVideo.IsChecked == true; _loading = true; _sVideo.IsChecked = !s; _composite.IsChecked = s; _loading = was; Connect(); }

        static SolidColorBrush Rgb(int c) { return new SolidColorBrush(Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c)); }
        enum Mood { Info, Good, Warn, Bad } Mood _mood; readonly TimerCheck _timers = new TimerCheck(); bool _timerWrong;
        void Say(Mood m, string head, string sub)
        {
            int[] back = { 0xDCE8FA, 0xDDF3E6, 0xFFF1CC, 0xFBE3E1 }, ink = { 0x0B3C85, 0x12593A, 0x6B4700, 0x8A1C13 }, mark = { 0x1F5FBF, 0x1A7F4B, 0xB07A00, 0xB42318 }; int i = (int)m;
            _mood = m; _status.Text = head; _detail.Text = sub; _detail.Visibility = sub == "" ? Visibility.Collapsed : Visibility.Visible; _banner.Background = Rgb(back[i]); _status.Foreground = _detail.Foreground = Rgb(ink[i]); _iconBack.Background = Rgb(mark[i]); _icon.Text = m == Mood.Good ? "\u2713" : m == Mood.Info ? "i" : "!";
        }
        static void Mark(Border tile, bool warn) { tile.Background = warn ? Rgb(0xFFF1CC) : Brushes.White; tile.BorderBrush = Rgb(warn ? 0xD9A300 : 0xD5DBE4); }
        static void Show(FrameworkElement e, bool on) { e.Visibility = on ? Visibility.Visible : Visibility.Collapsed; }
        const string Check = "Is the VCR on and the tape playing? Check the cable.";

        /// <summary>Everything the person sees about where they are: one plain sentence, the boxes and the buttons.</summary>
        void Stage()
        {
            Recorder r = _rec; bool rec = r != null, idle = !rec && !_finished, trying = _find.State == InputFinder.Step.Trying, searching = trying || _find.State == InputFinder.Step.Watching && !_signal;
            Show(_side, idle); F<ColumnDefinition>("SideCol").Width = new GridLength(idle ? 1 : 0, GridUnitType.Star); Shape(); Show(_tiles, !idle); Show(_details, !idle); Show(_detailsBox, !idle && _showDetails); Show(_openReport, _finished && _report != null); Show(F<Button>("ShowFile"), _finished && _saved != null);
            _details.Content = _showDetails ? "Hide log" : "View log"; _record.Content = rec ? "Stop" : _finished ? "Record another" : "Record"; _levels.Hold(searching);
            _record.IsEnabled = rec || _finished || _src != null && !trying && !_levels.Checking; _props.IsEnabled = _src is DeviceSource; _settings.IsEnabled = _expert.IsEnabled = true;
            foreach (UIElement e in new UIElement[] { _device, _sVideo, _composite, _refresh, F<RadioButton>("TvNtsc"), F<RadioButton>("TvPal"), F<RadioButton>("TvSecam") }) e.IsEnabled = !_levels.Checking && !trying;
            _expert.IsEnabled = !_levels.Checking && !trying; ShowSetup(idle, _src != null && !searching);
            if (_step != 6) _record.IsEnabled = false; if (rec || _finished) _record.IsEnabled = true;
            Sound(rec); bool again = false; double blank = _time.Elapsed.TotalSeconds - _pictureAt; string here = InputName(_sVideo.IsChecked == true), other = InputName(_sVideo.IsChecked != true);
            if (_finished) { Say(_doneOk ? Mood.Good : Mood.Warn, _doneHead, _doneText); _note.Text = ""; }
            else if (rec)
            {
                string busy = r.BusyLostTotal > 0 ? r.BusyLostTotal + (r.BusyLostTotal == 1 ? " frame was" : " frames were") + " lost. Close other programs." : null;
                if (_stalled) Say(Mood.Bad, "The device stopped sending a picture", "Check its USB cable. Recording continues.");
                else if (busy != null) Say(Mood.Bad, "This PC is too busy", busy);
                else if (!_sawPicture) Say(Mood.Info, "Recording. Now press Play on the VCR.", "Waiting for the picture.");
                else if (!_signal) Say(Mood.Bad, "No picture from the VCR", "Is the tape still playing? Check the cable. Recording continues.");
                else if (blank > 10) Say(Mood.Warn, "The picture is blank", "If the tape has ended, press Stop. Recording continues.");
                else Say(Mood.Good, "Recording. Everything looks good.", "Leave the tape playing. You can stop at any time.");
            }
            else
            {
                string go = "Press " + F<Button>("Next").Content + " to continue.";
                if (_device.SelectedItem == null) Say(Mood.Info, "Choose your capture device", "Plug it in, press Refresh, then choose it on the right.");
                else if (_src == null) { Say(Mood.Bad, _problem ?? "The device is not ready", "See the message above."); again = true; }
                else if (_stalled) Say(Mood.Bad, "The device stopped sending a picture", "Unplug it, plug it in again, then press Refresh.");
                else if (trying) Say(Mood.Info, "No signal on " + other + ". Trying " + here + "...", "You do not need to do anything.");
                else if (searching) Say(Mood.Info, "Looking for a signal on " + here + "...", "You do not need to do anything.");
                else if (_levels.Waiting) Say(Mood.Info, "Before you record, let's set the brightness and contrast.", "Press Play on the VCR. The app will start by itself.");
                else if (_levels.TapeStopped) Say(Mood.Warn, "The tape stopped", "Press Play to continue.");
                else if (_levels.Checking) Say(Mood.Info, "Setting brightness and contrast. " + _levels.SecondsLeft + " seconds left.", "Keep the tape playing. The picture may flicker; this is normal.");
                else if (_timerWrong && _signal && (_step == 1 || _step == 6)) Say(Mood.Warn, "One of this PC's timers is running at the wrong speed", "Restart the PC before you capture. VCG Capture is built to cope, but other capture programs may drop frames.");
                else if (_step > 1 && _levels.IsSet) Say(Mood.Good, "The brightness and contrast are set.", go);
                else if (!_signal && _find.State == InputFinder.Step.Failed) { Say(Mood.Bad, "No signal on either input", Check); again = true; }
                else if (!_signal && !(_find.State >= InputFinder.Step.Found && _levels.FromBefore)) { Say(Mood.Bad, "No signal on " + here, Check); again = _src.CanSwitch; }
                else if (_levels.Failed) Say(Mood.Warn, "The brightness and contrast could not be set", _levels.Message);
                else if (blank > 2 && !_levels.FromBefore) Say(Mood.Info, "Connected. Press Play on the VCR.", _step == 1 ? "The picture is blank until then. " + go : "The picture is blank right now.");
                else if (_step == 1) Say(Mood.Good, _find.State == InputFinder.Step.Found ? "Found your VCR on " + here : "Your VCR is connected", go);
                else if (_byHand.IsChecked == true || _asIs.IsChecked == true) Say(Mood.Good, "Your choice is in use", go);
                else Say(Mood.Good, "The picture is ready", "Choose how to set the brightness and contrast.");
                double h = Math.Max(0, Free() - MinFree) / BytesPerHour; _space.Text = string.Format(CultureInfo.CurrentCulture, "Space for {0:0.0} hours of tape", h); _note.Text = _step == 6 && _src != null ? "Sound: " + _loud.Text.ToLowerInvariant() : "";
            }
            Show(_again, again); bool call = rec && !_sawPicture && !_stalled && r.BusyLostTotal == 0; Show(F<FrameworkElement>("PlayCall"), call); if (call) F<TextBlock>("PlayNote").Text = r.Seconds < 20 ? "This message goes away when the picture appears." : "No picture yet. Is the tape playing? Check the cable, and that " + here.Replace("-", "\u2011") + " is the right input and " + Recorder.StandardName + " the right TV standard.";
            Show(_banner, !call && (!idle || _step <= 2 || _mood >= Mood.Warn || searching)); // later steps say something only when there is a problem
        }
        void Sound(bool rec)
        {
            double now = _time.Elapsed.TotalSeconds; int p = _loudest; _loudest = p * 3 / 4; if (p >= 100) _soundAt = now; bool none = _src == null || _src.AudioRate == 0, silent = now - _soundAt > 3;
            _loud.Text = none ? "Off" : silent ? "Silent" : p >= 32000 ? "Too loud" : p < 700 ? "Quiet" : "Good"; TextBlock two = F<TextBlock>("Loud2"); two.Text = _loud.Text; two.Foreground = Rgb(_loud.Text == "Too loud" ? 0xB42318 : _loud.Text == "Good" ? 0x1A7F4B : 0x5B6675); Mark(_soundTile, !none && (p >= 32000 || rec && _sawPicture && now - _soundAt > 10));
        }
        void EmptyTiles()
        {
            _time1.Text = "0:00:00"; _timeNote.Text = "Not started"; _sync.Text = "Ready"; _syncNote.Text = "Starts with recording"; _ins.Text = _drop.Text = "0"; _insNote.Text = _dropNote.Text = "None yet"; Mark(_syncTile, false); Mark(_insTile, false); Mark(_dropTile, false);
        }
        /// <summary>Up to one correction a minute is ordinary. The first ten seconds do not count: tapes and devices need a moment to settle.</summary>
        static void Count(TextBlock t, TextBlock note, Border tile, long n, int late, double minutes) { bool many = late > Math.Max(3, minutes); t.Text = n.ToString("N0"); note.Text = n == 0 ? "None" : many ? "More than usual" : "Normal amount"; Mark(tile, many); }
        void Numbers(Recorder r, bool done)
        {
            SyncEngine s = r.Sync; double sec = done ? s.FramesWritten / Recorder.Fps : r.Seconds, off = s.CurrentOffsetMs; double stop = Stops[StopPick];
            _time1.Text = Report.Clock(sec).Split('.')[0]; _timeNote.Text = done ? "Total length" : StopPick == 0 ? "Until you press Stop" : "Stops at " + Report.Clock(stop * 3600).Split('.')[0];
            bool wait = !done && (!_signal || _stalled || !_sawPicture), ok = Math.Abs(off) <= 45; _sync.Text = wait ? "Waiting" : ok ? "In sync" : string.Format("Off {0:0} ms", Math.Abs(off)); _syncNote.Text = wait ? "No picture to match" : r.Options.AudioRate == 0 ? "No sound recorded" : ok ? "Voices match lips" : !s.Holds ? "Not corrected" : "Correcting it"; Mark(_syncTile, !wait && !ok);
            Count(_ins, _insNote, _insTile, s.InsertedFrames, _lateIns, sec / 60); Count(_drop, _dropNote, _dropTile, s.DroppedFrames, _lateDrop, sec / 60);
            double rate = sec > 20 ? r.FileBytes / sec : BytesPerHour / 3600, left = Math.Max(0, Free() - MinFree) / rate / 3600;
            _detailLine.Text = string.Format("{0:0.0} GB recorded.   Lost because this PC was busy: {1}.   Repeated by the device: {2}.", (done && File.Exists(r.Options.Path) ? new FileInfo(r.Options.Path).Length : r.FileBytes) / 1e9, r.BusyLostTotal, s.RepeatedFrames);
            if (!done) _note.Text = string.Format("Space for {0:0.0} more hours of tape", left);
        }
        static readonly double[] Stops = { 11, 0.5, 1, 2, 4, 6, 8 }; // 11 hours is the most one file can index

        void OnVideo(byte[] d, double t)
        {
            Recorder r = _rec; if (r != null) r.PushVideo(d, t, _signal); Interlocked.Exchange(ref _lastVideo, PcWatch.GetTimestamp());
            // Shown as soon as it arrives. A timer cannot keep step with the tape and skips frames. Recording goes first: when frames are waiting to be saved, the preview gives way.
            if ((r == null || r.Waiting < 10) && Thread.VolatileRead(ref _shotReady) == 0) { Buffer.BlockCopy(d, 0, _shot, 0, d.Length); Thread.VolatileWrite(ref _shotReady, 1); Window.Dispatcher.BeginInvoke(DispatcherPriority.Render, _draw); }
        }
        void OnAudio(byte[] d, int len, double t)
        {
            Recorder r = _rec; if (r != null) r.PushAudio(d, len, t); Speaker sp = _speaker; if (sp != null) sp.Play(d, len);
            int step = _src != null && _src.Channels == 1 ? 2 : 4, l = 0, q = 0; for (int i = 0; i + step <= len; i += step) { l = Math.Max(l, Math.Abs((int)BitConverter.ToInt16(d, i))); q = Math.Max(q, Math.Abs((int)BitConverter.ToInt16(d, i + step - 2))); }
            if (l > _pl) _pl = l; if (q > _pr) _pr = q; if (l > _loudest) _loudest = l; if (q > _loudest) _loudest = q;
        }
        static double Level(int p) { return p < 10 ? 0 : Math.Max(0, 100 + 20 * Math.Log10(p / 32768.0) * 100 / 60); }

        ThreadStart _draw;
        void Meters() { Meter(_left, _pl); Meter(_right, _pr); if (_step == 2) { Meter(F<ProgressBar>("Left2"), _pl); Meter(F<ProgressBar>("Right2"), _pr); } _pl = _pl * 3 / 4; _pr = _pr * 3 / 4; }
        /// <summary>Beside the settings the picture keeps its 4:3 shape; while recording it gets all the space.</summary>
        void Shape() { double w = F<Grid>("PicBox").ActualWidth, h = _side.Visibility == Visibility.Visible && w > 0 ? w * 0.75 : double.PositiveInfinity; RowDefinition p = F<RowDefinition>("PicRow"); if (p.MaxHeight != h) p.MaxHeight = h; }
#if UITEST
        readonly StringBuilder _drawn = new StringBuilder();
#endif
        unsafe void Draw()
        {
            if (Thread.VolatileRead(ref _shotReady) == 0) return;
            long sum = 0, sq = 0; int n = 0; bool zebra = _levels.Zebra; PictureArea area = _levels.Area; int half = Recorder.H / 2;
            fixed (byte* s0 = _shot, d0 = _rgb) // one field only, so moving pictures show no comb lines
                for (int y = 0; y < half; y++)
                {
                    byte* s = s0 + y * 2 * 1440, d = d0 + y * 2880;
                    for (int x = 0; x < 360; x++, s += 4, d += 8)
                    {
                        int u = s[1] - 128, v = s[3] - 128, r = 409 * v + 128, g = -100 * u - 208 * v + 128, b = 516 * u + 128, a = 298 * (s[0] - 16), c = 298 * (s[2] - 16);
                        d[0] = Clip((a + b) >> 8); d[1] = Clip((a + g) >> 8); d[2] = Clip((a + r) >> 8); d[4] = Clip((c + b) >> 8); d[5] = Clip((c + g) >> 8); d[6] = Clip((c + r) >> 8);
                        if (zebra && y * 2 >= area.Top && y * 2 < area.Bottom && x * 2 >= area.Left && x * 2 < area.Right) { if (s[0] > Histogram.White) { d[0] = 40; d[1] = 40; d[2] = 255; } else if (s[0] < Histogram.Black) { d[0] = 255; d[1] = 90; d[2] = 30; } if (s[2] > Histogram.White) { d[4] = 40; d[5] = 40; d[6] = 255; } else if (s[2] < Histogram.Black) { d[4] = 255; d[5] = 90; d[6] = 30; } }
                        if ((x & 15) == 8 && (y & 7) == 0 && y > 16 && y < half - 24 && x > 20 && x < 340) { sum += s[0]; sq += s[0] * s[0]; n++; }
                    }
                }
            double m = (double)sum / n; _flat = (double)sq / n - m * m < 16; if (!_flat && _rec != null) _notFlat = true; _levels.Frame(_shot, _time.Elapsed.TotalSeconds, _signal && !_flat); if (_signal && !_flat) { _pictureAt = _time.Elapsed.TotalSeconds; if (_rec != null) _sawPicture = true; } Thread.VolatileWrite(ref _shotReady, 0); // an even screen: blank tape or the VCR's blue picture
            if (_side.IsVisible && (_levels.Visible || _levels.Checking && !_levels.Waiting && !_levels.TapeStopped)) Outline();
            _bmp.WritePixels(new Int32Rect(0, 0, 720, half), _rgb, 2880, 0);
#if UITEST
            _drawn.Append(_time.Elapsed.TotalMilliseconds.ToString("0.0", CultureInfo.InvariantCulture)).Append(_rec == null ? " idle\n" : " rec\n"); if (_drawn.Length > 2000) { File.AppendAllText(Environment.GetEnvironmentVariable("ETC_SIM") + ".draw", _drawn.ToString()); _drawn.Length = 0; }
#endif
        }
        void Outline()
        {
            PictureArea a = _levels.Area; int t = a.Top / 2, b = a.Bottom / 2 - 1;
            for (int x = a.Left; x < a.Right; x++) { Dot(x, t, x / 6); Dot(x, b, x / 6); }
            for (int y = t; y <= b; y++) for (int i = 0; i < 2; i++) { Dot(a.Left + i, y, y / 3); Dot(a.Right - 1 - i, y, y / 3); }
        }
        void Dot(int x, int y, int k) { int p = y * 2880 + x * 4; byte v = (k & 1) == 0 ? (byte)255 : (byte)0; _rgb[p] = _rgb[p + 1] = _rgb[p + 2] = v; }
        static byte Clip(int v) { return v < 0 ? (byte)0 : v > 255 ? (byte)255 : (byte)v; }
        static readonly Brush Green = new SolidColorBrush(Color.FromRgb(46, 160, 87)), Red = new SolidColorBrush(Color.FromRgb(198, 40, 40));
        static void Meter(ProgressBar b, int p) { b.Value = Level(p); b.Foreground = p >= 32000 ? Red : Green; }

        void Tick()
        {
            if (_rec == null) _timerWrong = _timers.Wrong; if (_src == null) { Stage(); return; } double idle = _lastVideo == 0 ? 0 : (PcWatch.GetTimestamp() - Interlocked.Read(ref _lastVideo)) / (double)PcWatch.Frequency;
            bool? sig = _src.HasSignal(); _signal = sig ?? true; bool stalled = _stalled = idle > 2, lost = _src.Lost();
            Recorder r = _rec; if (lost && r == null) { Close(); _message.Text = "Plug it back in, then press Try again."; _problem = "The capture device was unplugged"; Stage(); return; }
            if (r == null)
            {
                if (_src is DeviceSource) KeepDriveAwake();
                if (!_finished && !_levels.Checking && _src.CanSwitch && _find.Look(sig, _time.Elapsed.TotalSeconds) != InputFinder.Do.Nothing) SwitchInput(); else Stage();
                return;
            }
            long free = Free(); Numbers(r, false); Stage();
            if (r.Error != null) End("Error while writing"); else if (lost) End("The capture device was unplugged"); else if (free < MinFree) End("The drive is almost full");
            else if ((DateTime.Now - r.Started).TotalHours >= Stops[StopPick]) End("The chosen time was reached");
        }
        long Free() { try { return new DriveInfo(Path.GetPathRoot(_folderPath)).AvailableFreeSpace; } catch (Exception) { return long.MaxValue / 4; } } // network folders cannot be measured

        void Begin()
        {
            if (_rec != null || _src == null || _levels.Checking || _step != 6) return; // a check changes the picture, so it never overlaps a recording
            try
            {
                Directory.CreateDirectory(_folderPath);
                try { string fs = new DriveInfo(Path.GetPathRoot(_folderPath)).DriveFormat; if (fs.StartsWith("FAT")) { MessageBox.Show(Window, "This drive uses " + fs + ", which cannot hold files over 4 GB (about 7 minutes). Choose a drive formatted as NTFS or exFAT.", "VCG Capture"); return; } } catch (ArgumentException) { }
                if (Free() < MinFree + (5L << 30)) { MessageBox.Show(Window, "This drive is almost full. One hour of tape needs about 34 GB.", "VCG Capture"); return; }
                string name = _tape.Text.Trim();
                string path = FileNames.Stem(_folderPath, name, false, DateTime.Now) + ".avi";
                RecordOptions o = new RecordOptions(); o.Path = path; o.TapeName = FileNames.Clean(name) == "" ? "Tape" : name; o.Device = _src.Name; o.Timing = _timing; o.BuiltInSound = BuiltInSound; o.AudioRate = _src.AudioRate; o.Channels = Math.Max(1, _src.Channels); o.Levels = _levels.Note; o.SoundLevel = o.AudioRate == 0 ? "No sound recorded" : _src.SoundLevel == null ? "Not adjustable on this device" + (_src.NoLevel == "" ? "" : ": " + _src.NoLevel) : (_src.SoundLevel.Volume * 100).ToString("0", CultureInfo.InvariantCulture) + "%"; o.AudioDelayMs = ShiftMs; o.SoundTiming = o.AudioRate == 0 ? "No sound recorded" : (ShiftMs == 0 ? "Not changed" : "Moved " + ShiftName(ShiftMs)) + (_shift.SelectedIndex <= 0 ? " (automatic for this device)" : " (chosen by you)");
                _flag = new RecordingFlag(); Recorder r = new Recorder(o); r.OnEvent = delegate (SyncEvent e) { Window.Dispatcher.BeginInvoke(DispatcherPriority.Background, new ThreadStart(delegate { if (e.Frame > 300) { if (e.Kind == EventKind.Inserted) _lateIns += e.Count; else if (e.Kind == EventKind.Dropped) _lateDrop += e.Count; } if (_log.Items.Count > 500) _log.Items.RemoveAt(500); _log.Items.Insert(0, Report.Clock(e.Frame / Recorder.Fps) + "   Frame " + Report.Range(e) + "   " + Report.ShortName(e) + ": " + e.Cause); })); };
                _log.Items.Clear(); _lateIns = _lateDrop = 0; _sawPicture = _notFlat = _finished = _showDetails = false; _report = _saved = null; if (_find.State == InputFinder.Step.Watching) _find.Reset(false); Native.SetThreadExecutionState(0x80000003); _rec = r; // keep the PC awake
                _levels.Lock(true); Page(_setupPage); SaveSettings(); Numbers(r, false); Stage();
            }
            catch (Exception e) { DropFlag(); MessageBox.Show(Window, "The recording could not start.\n\n" + e.Message, "VCG Capture"); }
        }
        void DropFlag() { RecordingFlag f = _flag; _flag = null; if (f != null) f.Dispose(); }
        void End(string why)
        {
            Recorder r = _rec; if (r == null || _stopping) return; _stopping = true;
            try
            {
                _rec = null; r.Blank = !_notFlat; r.StopReason = why; r.DeviceReportedDrops = _src == null ? -1 : _src.DriverDrops(); r.TimingNote = _src == null ? "" : _src.TimingNote; r.PathNote = _src == null ? "" : _src.PathNote; r.Stop(); Native.SetThreadExecutionState(0x80000000);
                int level; string v = Report.Verdict(r, out level), csv; bool fine = level == 0 || v.StartsWith("Good recording");
                try { Report.Save(r, out _report, out csv); } catch (Exception e) { v += " The report could not be saved: " + e.Message; }
                _finished = true; _saved = File.Exists(r.Options.Path) ? r.Options.Path : null; _doneOk = fine; _doneHead = fine ? "This is a good recording." : level == 1 ? "Finished, with a warning" : "Finished, but there is a problem";
                _doneFile = "Saved as " + Path.GetFileName(r.Options.Path); Numbers(r, true); _doneText = (v + (why == "Stopped by you" ? "" : " " + why + ".")).Replace("Excellent recording. ", "").Replace("Good recording, with a few corrected frames. ", "A few frames were corrected. ");
            }
            finally { DropFlag(); _ended = DateTime.Now; _stopping = false; _levels.Lock(false); Stage(); }
        }
        /// <summary>Opens the folder with the recording selected, or just the folder if the file was moved.</summary>
        void ShowFile()
        {
            if (_saved == null) return; bool there = File.Exists(_saved); string dir = Path.GetDirectoryName(_saved);
            if (!there && !Directory.Exists(dir)) { MessageBox.Show(Window, "The folder cannot be found:\n\n" + dir, "VCG Capture"); return; }
            try { Process.Start("explorer.exe", there ? "/select,\"" + _saved + "\"" : "\"" + dir + "\""); } catch (System.ComponentModel.Win32Exception e) { MessageBox.Show(Window, "The folder could not be opened.\n\n" + e.Message, "VCG Capture"); }
        }
        void SetListen()
        {
            Speaker sp = _speaker; _speaker = null; if (sp != null) sp.Dispose(); if (_listen.IsChecked != true || _src == null || _src.AudioRate == 0) return;
            try { _speaker = new Speaker(_src.AudioRate, _src.Channels); } catch (InvalidOperationException e) { _listen.IsChecked = false; MessageBox.Show(Window, e.Message, "VCG Capture"); }
        }
        void ShowProps()
        { DeviceSource d = _src as DeviceSource; if (d == null) return; try { d.ShowProperties(new WindowInteropHelper(Window).Handle); } catch (Exception e) { MessageBox.Show(Window, e.Message, "VCG Capture"); } }
        void Browse()
        {
            using (System.Windows.Forms.FolderBrowserDialog f = new System.Windows.Forms.FolderBrowserDialog()) { f.Description = "Where should captures be saved? One hour of tape needs about 34 GB."; f.SelectedPath = _folderPath; if (f.ShowDialog() == System.Windows.Forms.DialogResult.OK) { _folderPath = f.SelectedPath; _folder.Text = _folderPath; _folder.ToolTip = _folderPath; NameLine(); _woke = -1000; SaveSettings(); } }
        }
    }
}
