using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EasyTapeCapture.Capture;
using EasyTapeCapture.Core;

namespace EasyTapeCapture.UI
{
    /// <summary>Histogram, brightness and contrast, and the 30-second check.</summary>
    sealed class LevelsPanel
    {
        const int HW = 256, HH = 104;
        readonly Window _w; readonly WriteableBitmap _bmp = new WriteableBitmap(HW, HH, 96, 96, PixelFormats.Bgr32, null); readonly int[] _px = new int[HW * HH], _h = new int[256]; readonly double[] _smooth = new double[256], _peak = new double[256];
        readonly Slider _bright, _contrast; readonly TextBlock _bv, _cv, _shadows, _highlights, _text, _head, _sub; readonly Button _auto, _undo, _normal; readonly ProgressBar _bar; readonly CheckBox _zebra; readonly StackPanel _sliders;
        ILevels _dev; LevelCheck _check; bool _loading, _locked; int _undoB, _undoC; double _dark, _light; long _lastText;
        public Action Changed; public bool Visible, IsSet, Failed, FromBefore; bool _began, _hold; double _last = -1, _run, _off, _tape, _find; public readonly PictureArea Area = new PictureArea();
        public bool Adjustable { get { return _dev != null; } }
        /// <summary>The check was asked for, but the tape is not playing yet.</summary>
        public bool Waiting { get { return _check != null && !_began && _off > 0.3; } }
        public bool TapeStopped { get { return _check != null && _began && _off > 2; } }
        public int SecondsLeft { get { return _check == null ? 0 : Math.Max(1, (int)Math.Ceiling((1 - _check.Progress) * 30)); } }
        public string Message { get { return _text.Text; } }
        public bool Zebra { get { return Visible && _zebra.IsChecked == true; } }
        public bool Checking { get { return _check != null; } }
        T F<T>(string n) where T : class { return (T)_w.FindName(n); }

        public LevelsPanel(Window w)
        {
            _w = w; F<Image>("Hist").Source = _bmp; _bright = F<Slider>("Bright"); _contrast = F<Slider>("Contrast"); _bv = F<TextBlock>("BrightValue"); _cv = F<TextBlock>("ContrastValue"); _shadows = F<TextBlock>("Shadows"); _highlights = F<TextBlock>("Highlights"); _text = F<TextBlock>("AutoText");
            _auto = F<Button>("Auto"); _undo = F<Button>("Undo"); _normal = F<Button>("Normal"); _bar = F<ProgressBar>("AutoBar"); _zebra = F<CheckBox>("Zebra"); _sliders = F<StackPanel>("Sliders"); _head = F<TextBlock>("AutoHead"); _sub = F<TextBlock>("AutoSub");
            _bright.ValueChanged += delegate { Slide(); }; _contrast.ValueChanged += delegate { Slide(); };
            _normal.Click += delegate { UseNormal(); }; _undo.Click += delegate { Apply(_undoB, _undoC); _undo.IsEnabled = false; Forget(); _text.Text = "Your earlier settings are back."; };
            _auto.Click += delegate { if (_check != null) { _check.Cancel(); Finish(); } else Start(); };
        }
        public void UseNormal() { Stop(); if (_dev == null || _locked) return; Apply(_dev.Brightness.Normal, _dev.Contrast.Normal); Forget(); _text.Text = "The device's normal settings are in use."; }

        /// <param name="saved">"brightness,contrast" from last time, or empty.</param>
        public void Attach(ILevels d, string saved)
        {
            Area.Reset(); _dev = d; _check = null; IsSet = Failed = FromBefore = _hold = false; Array.Clear(_smooth, 0, 256); Array.Clear(_peak, 0, 256); _undo.IsEnabled = false; _bar.Visibility = Visibility.Collapsed;
            if (d != null)
            {
                string[] p = saved.Split(','); int b, c; if (p.Length == 2 && int.TryParse(p[0], out b) && int.TryParse(p[1], out c)) { d.Set(b, c); FromBefore = b != d.Brightness.Normal || c != d.Contrast.Normal; }
                _loading = true; Setup(_bright, d.Brightness); Setup(_contrast, d.Contrast); _loading = false; Show();
            }
            else _text.Text = "This device has no brightness and contrast controls.";
            if (d != null) _text.Text = ""; Enable();
        }
        static void Setup(Slider s, LevelRange r) { s.Minimum = r.Min; s.Maximum = r.Max; s.TickFrequency = r.Step; s.SmallChange = r.Step; s.LargeChange = r.Step * 5; }
        void Show() { int b, c; _dev.Get(out b, out c); _loading = true; _bright.Value = b; _contrast.Value = c; _loading = false; _bv.Text = b + "  (normal " + _dev.Brightness.Normal + ")"; _cv.Text = c + "  (normal " + _dev.Contrast.Normal + ")"; }
        void Slide() { if (!_loading && _dev != null) Apply((int)Math.Round(_bright.Value), (int)Math.Round(_contrast.Value)); }
        void Apply(int b, int c) { _dev.Set(b, c); Show(); Array.Clear(_peak, 0, 256); if (Changed != null) Changed(); }
        void Enable() { _auto.IsEnabled = _dev != null && !_locked && !_hold; _sliders.IsEnabled = _dev != null && !_locked && _check == null;
            _head.Text = _check != null ? "Checking the picture..." : IsSet ? "\u2713 Brightness and contrast are set" : "Set brightness and contrast for me";
            bool quiet = IsSet && _check == null; _auto.Background = new SolidColorBrush(quiet ? Color.FromRgb(221, 243, 230) : Color.FromRgb(31, 95, 191)); _auto.BorderBrush = new SolidColorBrush(quiet ? Color.FromRgb(26, 127, 75) : Color.FromRgb(26, 79, 159)); _auto.Foreground = quiet ? new SolidColorBrush(Color.FromRgb(18, 89, 58)) : Brushes.White;
            _sub.Text = _check != null ? "Press here to cancel." : _dev == null ? "Not available on this device." : IsSet ? "Press here to check again." : FromBefore ? "Using your last settings. For a new tape, press here again." : "Play the tape for 30 seconds. The app does the rest.";
        }
        /// <summary>No check while the app is still looking for the VCR.</summary>
        public void Hold(bool on) { if (on != _hold) { _hold = on; Enable(); } }
        /// <summary>The settings stay, but they were not measured on the tape that comes next.</summary>
        public void Forget() { FromBefore |= IsSet; IsSet = false; Enable(); }
        /// <summary>Levels stay fixed during a recording, so the whole tape matches.</summary>
        public void Lock(bool on) { _locked = on; Enable(); }
        public string Saved { get { if (_dev == null) return ""; int b, c; _dev.Get(out b, out c); return b + "," + c; } }
        public string Note { get { if (_dev == null) return "Not adjustable on this device"; int b, c; _dev.Get(out b, out c); return "Brightness " + b + " (normal " + _dev.Brightness.Normal + "), contrast " + c + " (normal " + _dev.Contrast.Normal + ")"; } }

        public void Start() { if (_dev == null || _locked || _hold) return; _dev.Get(out _undoB, out _undoC); _check = new LevelCheck(_dev); _began = IsSet = Failed = false; _run = _off = _tape = _find = 0; _bar.Value = 0; _bar.Visibility = Visibility.Visible; _text.Text = ""; Enable(); }
        void Finish()
        { LevelCheck c = _check; bool cancelled = c.Message.StartsWith("Check cancelled"); _check = null; _bar.Visibility = Visibility.Collapsed; IsSet = c.Ok; Failed = !c.Ok && !cancelled; if (c.Ok) System.Media.SystemSounds.Asterisk.Play(); _text.Text = c.Message; _undo.IsEnabled = c.Ok; Array.Clear(_peak, 0, 256); Show(); Enable(); if (Changed != null) Changed(); }
        public void Stop() { if (_check != null) { _check.Cancel(); Finish(); } }

        public void Frame(byte[] yuy2, double now, bool usable)
        {
            double dt = _last < 0 ? 0 : Math.Max(0, Math.Min(0.25, now - _last)); _last = now; bool finding = false;
            if (_check != null)
            { // time only counts while the tape plays, so someone can press the button first and then walk to the VCR
                if (usable) { _off = 0; _run += dt; if (_run >= 1) _began = true; } else { _off += dt; if (!_began) _run = 0; }
                finding = _began && !Area.Ready && _find < 10; if (usable && finding) _find += dt; else if (usable && _began) _tape += dt;
            }
            if (usable && (_check == null || finding)) Area.Add(yuy2); // the area stays put during a check
            if (!Visible && _check == null) return; Histogram.Count(yuy2, _h, Area);
            if (_check != null && _began && !finding && usable) { _check.Feed(_h, _tape, true); _bar.Value = _check.Progress; if (_check.Done) Finish(); }
            _dark += (Histogram.Below(_h) - _dark) * 0.2; _light += (Histogram.Above(_h) - _light) * 0.2;
            double max = 1; for (int i = 0; i < 256; i++) { _smooth[i] += (_h[i] - _smooth[i]) * 0.35; _peak[i] = Math.Max(_peak[i], _smooth[i]); max = Math.Max(max, _peak[i]); }
            max = Math.Sqrt(max); // square root scale: small amounts at the ends stay visible
            for (int x = 0; x < HW; x++)
            {
                bool outside = x < Histogram.Black || x > Histogram.White; int bar = (int)(Math.Sqrt(_smooth[x]) / max * (HH - 6)), top = (int)(Math.Sqrt(_peak[x]) / max * (HH - 6)), back = outside ? 0x2A1719 : 0x11151B;
                int col = x > Histogram.White ? 0xF0564A : x < Histogram.Black ? 0x4A8DF0 : 0xC9D3E0, ghost = outside ? 0x6B3238 : 0x3A4555;
                for (int y = 0; y < HH; y++) { int up = HH - 1 - y; _px[y * HW + x] = up < bar ? col : up < top ? ghost : (x == Histogram.Black || x == Histogram.White) && (y & 3) < 2 ? 0x8793A3 : back; }
            }
            _bmp.WritePixels(new Int32Rect(0, 0, HW, HH), _px, HW * 4, 0);
            if (Environment.TickCount - _lastText > 400 || _lastText > Environment.TickCount) { _lastText = Environment.TickCount; Tell(_shadows, "Shadows", _dark, "too dark"); Tell(_highlights, "Highlights", _light, "too bright"); }
        }
        static void Tell(TextBlock t, string what, double part, string bad)
        { bool ok = part < 0.005; t.Text = what + ": " + (ok ? "good" : (part * 100).ToString("0.0") + "% " + bad); t.Foreground = ok ? Good : Bad; }
        static readonly Brush Good = new SolidColorBrush(Color.FromRgb(26, 127, 75)), Bad = new SolidColorBrush(Color.FromRgb(180, 35, 24));
    }
}
