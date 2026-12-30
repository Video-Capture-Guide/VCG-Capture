using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EasyTapeCapture.Core;

namespace EasyTapeCapture.UI
{
    /// <summary>The Expert sync settings page: VirtualDub's timing choices, with what they do together shown beside them.</summary>
    sealed class AdvancedPanel
    {
        readonly Window _w; readonly RadioButton _lord, _san, _custom, _stretch, _frames, _alone; readonly CheckBox _follow, _repeat, _leave, _own, _names; readonly TextBox _most; readonly TextBlock _about, _resync, _why, _ownWhy, _choose; readonly StackPanel _result, _page; readonly FrameworkElement _drift;
        bool _loading; int _max = 10;
        /// <summary>Asked each time, because the sound device can change.</summary>
        public Func<bool> BuiltIn = delegate { return true; };
        T F<T>(string n) where T : class { return (T)_w.FindName(n); }

        public AdvancedPanel(Window w)
        {
            _w = w; _lord = F<RadioButton>("Lord"); _san = F<RadioButton>("Sanlyn"); _custom = F<RadioButton>("Custom"); _stretch = F<RadioButton>("DriftSound"); _frames = F<RadioButton>("DriftFrames"); _alone = F<RadioButton>("DriftNone"); _drift = F<FrameworkElement>("DriftBox");
            _follow = F<CheckBox>("Follow"); _repeat = F<CheckBox>("Repeat"); _leave = F<CheckBox>("LeaveOut"); _own = F<CheckBox>("OwnSync"); _names = F<CheckBox>("Names"); _most = F<TextBox>("Most"); _about = F<TextBlock>("MethodText"); _resync = F<TextBlock>("ResyncName"); _why = F<TextBlock>("FollowWhy"); _ownWhy = F<TextBlock>("OwnWhy"); _choose = F<TextBlock>("ChooseText"); _result = F<StackPanel>("Results"); _page = F<StackPanel>("AdvancedBody");
            // Checked rather than Click, so choosing with a screen reader works too.
            _lord.Checked += delegate { if (!_loading) Value = Timing.Defaults(); }; _san.Checked += delegate { if (!_loading) Value = Timing.KeepAll(); }; _custom.Checked += delegate { if (!_loading) _about.Text = About(true); };
            foreach (System.Windows.Controls.Primitives.ToggleButton b in new System.Windows.Controls.Primitives.ToggleButton[] { _stretch, _frames, _alone, _follow, _repeat, _leave, _own }) { b.Checked += delegate { if (!_loading) Show(); }; if (b is CheckBox) b.Unchecked += delegate { if (!_loading) Show(); }; }
            _most.TextChanged += delegate { int n; if (!_loading && int.TryParse(_most.Text, NumberStyles.None, CultureInfo.InvariantCulture, out n) && n >= 1) { _max = Math.Min(n, 999); Show(); } }; _most.LostFocus += delegate { Fill(); };
            _names.Checked += delegate { Names(); }; _names.Unchecked += delegate { Names(); }; F<Button>("Choose").Click += delegate { _choose.Visibility = _choose.IsVisible ? Visibility.Collapsed : Visibility.Visible; };
        }

        public Timing Value
        {
            get { Timing t = Timing.Defaults(); t.Drift = _stretch.IsChecked == true ? Drift.Sound : _frames.IsChecked == true ? Drift.Frames : Drift.None; t.Follow = _follow.IsChecked == true; t.Repeat = _repeat.IsChecked == true; t.LeaveOut = _leave.IsChecked == true; t.DeviceOwn = _own.IsChecked == true; t.MaxRepeat = _max; return t; }
            set { _loading = true; _stretch.IsChecked = value.Drift == Drift.Sound; _frames.IsChecked = value.Drift == Drift.Frames; _alone.IsChecked = value.Drift == Drift.None; _follow.IsChecked = value.Follow; _repeat.IsChecked = value.Repeat; _leave.IsChecked = value.LeaveOut; _own.IsChecked = value.DeviceOwn; _max = Math.Min(999, value.MaxRepeat); _loading = false; Fill(); Show(); }
        }
        public bool ShowNames { get { return _names.IsChecked == true; } set { _names.IsChecked = value; Names(); } }
        void Fill() { _loading = true; _most.Text = _max.ToString(CultureInfo.InvariantCulture); _loading = false; }
        void Names() { Names(_page, ShowNames ? Visibility.Visible : Visibility.Collapsed); }
        static void Names(DependencyObject o, Visibility v) { foreach (object c in LogicalTreeHelper.GetChildren(o)) { FrameworkElement e = c as FrameworkElement; if (e == null) continue; if ("vd".Equals(e.Tag)) e.Visibility = v; Names(e, v); } }
        static string Credit(string who) { return "To the best of our knowledge, these are the settings " + who + " has suggested for VirtualDub 1.9.11. " + who + " has not used, reviewed or endorsed this app."; }
        string About(bool custom)
        {
            return custom ? "Your own choices. Change anything below." : _lord.IsChecked == true ? "Keeps every frame when the picture is steady and repairs glitches. " + Credit("lordsmurf")
                : "Never adds or removes a frame; counts on a frame TBC to prevent glitches. " + Credit("sanlyn");
        }

        /// <summary>Greys out what has no effect, and says in plain words what the choices do together.</summary>
        public void Show()
        {
            Timing t = Value; bool builtIn = BuiltIn(), own = t.DeviceOwn && builtIn; string m = t.Method; _loading = true; _lord.IsChecked = m == "lordsmurf method"; _san.IsChecked = m == "sanlyn method"; _custom.IsChecked = m == "Custom"; _loading = false; _about.Text = About(m == "Custom");
            _resync.Text = t.Drift == Drift.Sound ? "[Sync audio to video by resampling the audio]" : t.Drift == Drift.Frames ? "[Sync video to audio by adjusting video timing]" : "[Do not resync between audio and video streams]";
            _drift.IsEnabled = !own; _drift.Opacity = own ? 0.5 : 1; bool follow = !own && t.Drift != Drift.Frames; _follow.IsEnabled = follow; _follow.Opacity = follow ? 1 : 0.5; _most.IsEnabled = t.Repeat;
            Say(_why, own ? "Not used while the device keeps its own sync." : t.Drift == Drift.Frames ? "Not needed: the picture already follows the sound." : ""); Say(_ownWhy, t.DeviceOwn && !builtIn ? "No effect now: your sound comes from another device." : "");
            _result.Children.Clear(); Brush grey = new SolidColorBrush(Color.FromRgb(0x5B, 0x66, 0x75)), amber = new SolidColorBrush(Color.FromRgb(0x8A, 0x4B, 0));
            foreach (Timing.Line l in t.Outcome(builtIn))
            {
                TextBlock name = new TextBlock(), text = new TextBlock(); name.Text = l.Name; name.FontSize = 11.5; name.Foreground = l.Warn ? amber : grey; text.Text = (l.Warn ? "! " : "") + l.Text; text.TextWrapping = TextWrapping.Wrap; if (l.Warn) text.Foreground = amber;
                StackPanel p = new StackPanel(); p.Children.Add(name); p.Children.Add(text); Border b = new Border(); b.BorderBrush = new SolidColorBrush(Color.FromRgb(0xD5, 0xDB, 0xE4)); b.BorderThickness = new Thickness(0, 1, 0, 0); b.Padding = new Thickness(0, 5, 0, 5); b.Child = p; _result.Children.Add(b);
            }
        }
        static void Say(TextBlock t, string s) { t.Text = s; t.Visibility = s == "" ? Visibility.Collapsed : Visibility.Visible; }
    }
}
