using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace TouchGuard
{
    public partial class MainWindow : Window
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, int mods, int vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);

        static readonly (Act act, string title, string glyph, string color)[] Cards =
        {
            (Act.LockTouch, "Lock Touchscreen", "\uE72E", "#4CB4F5"),
            (Act.UnlockTouch, "Unlock Touchscreen", "\uE785", "#4FD39A"),
            (Act.FullLock, "Lock All Inputs", "\uE72E", "#F29B45"),
            (Act.UnlockAll, "Unlock All Inputs", "\uE785", "#4FD39A"),
            (Act.LockKeyboard, "Lock Keyboard", "\uE765", "#F29B45"),
            (Act.LockMouse, "Lock Mouse & Touchpad", "\uE962", "#F29B45")
        };

        readonly Settings settings = Settings.Load();
        readonly Hooks hooks = new();
        readonly DispatcherTimer timer = new();
        readonly Forms.NotifyIcon tray = new();
        bool touch, keyboard, mouse, exiting;

        public MainWindow()
        {
            InitializeComponent();
            MaxHeight = SystemParameters.WorkArea.Height;

            foreach (var m in new[] { 1, 2, 5, 10, 30, 60 }) Minutes.Items.Add(m);
            Notify.IsChecked = settings.Notify;
            Minutes.SelectedItem = settings.Minutes;

            hooks.Shortcut = OnShortcut;
            hooks.Emergency = () => Dispatcher.BeginInvoke(() => Run(Act.UnlockAll));
            timer.Tick += (_, _) => Run(Act.UnlockAll);

            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Open", null, (_, _) => Open());
            menu.Items.Add("Lock touchscreen", null, (_, _) => Run(Act.LockTouch));
            menu.Items.Add("Lock all", null, (_, _) => Run(Act.FullLock));
            menu.Items.Add("Unlock all", null, (_, _) => Run(Act.UnlockAll));
            menu.Items.Add("Exit", null, (_, _) => Exit());
            tray.Icon = System.Drawing.SystemIcons.Shield;
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += (_, _) => Open();
            tray.Visible = true;

            SystemEvents.SessionSwitch += OnSession;
            Application.Current.SessionEnding += (_, _) => Touch.Run(true);
            Application.Current.Exit += (_, _) => { hooks.Dispose(); tray.Dispose(); SystemEvents.SessionSwitch -= OnSession; };

            Deactivated += (_, _) => { if (hooks.Capture != null) { hooks.Capture = null; hooks.Reset(); Refresh(); } };

            Build();
            Refresh();
            _ = Touch.SetAsync(true);   // recover if a previous run ended while locked
        }

        void OnSession(object sender, SessionSwitchEventArgs e) => Dispatcher.BeginInvoke(() =>
        {
            hooks.Reset();
            if (e.Reason == SessionSwitchReason.SessionLock) Run(Act.UnlockAll);
        });

        bool OnShortcut(int[] pressed)
        {
            var hits = settings.Chords.Where(c => c.Value.Keys.OrderBy(k => k).SequenceEqual(pressed)).Select(c => c.Key).ToList();
            if (hits.Count == 0) return false;
            var act = hits.Contains(Act.UnlockAll) ? Act.UnlockAll : hits[0];
            Dispatcher.BeginInvoke(() => Run(act));   // the hook must return quickly
            return true;
        }

        void Run(Act act)
        {
            switch (act)
            {
                case Act.LockTouch: Apply(true, keyboard, mouse, act); break;
                case Act.UnlockTouch: Apply(false, keyboard, mouse, act); break;
                case Act.LockKeyboard: Apply(touch, true, mouse, act); break;
                case Act.LockMouse: Apply(touch, keyboard, true, act); break;
                case Act.FullLock: Apply(true, true, true, act); break;
                default: Apply(false, false, false, act); break;
            }
        }

        async void Apply(bool t, bool k, bool m, Act act, bool quiet = false)
        {
            bool was = touch;
            bool changeTouch = t != touch || act is Act.UnlockAll or Act.UnlockTouch;
            touch = t;
            keyboard = hooks.Keyboard = k;
            mouse = hooks.Mouse = m;

            timer.Stop();
            if (k || m) { timer.Interval = TimeSpan.FromMinutes(settings.Minutes); timer.Start(); }
            Refresh();

            if (changeTouch)
            {
                var error = await Touch.SetAsync(!t);
                if (error != null)
                {
                    touch = was; Refresh();
                    Toast.Pop("Touchscreen not changed", error, "\uE7BA", "#F26D6D");
                    return;
                }
                if (touch != t) return;   // a newer command replaced this one
            }

            if (quiet || !settings.Notify) return;
            var card = Cards.First(c => c.act == act);
            var title = act switch
            {
                Act.LockTouch => "Touchscreen Locked",
                Act.UnlockTouch => "Touchscreen Unlocked",
                Act.FullLock => "All Inputs Locked",
                Act.LockKeyboard => "Keyboard Locked",
                Act.LockMouse => "Mouse & Touchpad Locked",
                _ => "All Inputs Unlocked"
            };
            var unlocking = act is Act.UnlockAll or Act.UnlockTouch;
            var key = string.Join(" + ", settings.Chords[act].Parts());
            var hint = unlocking ? "Input enabled • " + key
                : "Unlock: " + string.Join(" + ", settings.Chords[Act.UnlockAll].Parts()) + " or hold Esc 5 s";
            Toast.Pop(title, hint, card.glyph, card.color);
        }

        void Refresh()
        {
            hooks.AnyLock = touch || keyboard || mouse;
            TouchSwitch.IsChecked = touch;
            KeySwitch.IsChecked = keyboard;
            MouseSwitch.IsChecked = mouse;
            Status.Text = hooks.AnyLock ? "Lock active" : "Tray icon active • All inputs enabled";
            tray.Text = hooks.AnyLock ? "TouchGuard: lock active" : "TouchGuard: unlocked";
        }

        void Build()
        {
            Rows.Children.Clear();
            foreach (var c in Cards)
            {
                var header = c.act switch
                {
                    Act.LockTouch => "Touchscreen Only",
                    Act.FullLock => "Full Input Lock (Touch, Keyboard, Touchpad & Mouse)",
                    Act.LockKeyboard => "Single Device",
                    _ => null
                };
                if (header != null) Rows.Children.Add(new TextBlock { Text = header, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 8) });

                var keys = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
                foreach (var part in settings.Chords[c.act].Parts())
                {
                    if (keys.Children.Count > 0) keys.Children.Add(new TextBlock { Text = "+", Margin = new Thickness(9, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center });
                    keys.Children.Add(new Border
                    {
                        Background = Toast.Hex("#46515C"), BorderBrush = Toast.Hex("#6A7580"), BorderThickness = new Thickness(1, 1, 1, 3),
                        CornerRadius = new CornerRadius(5), MinWidth = 40, Padding = new Thickness(9, 1, 9, 2),
                        Child = new TextBlock { Text = part, HorizontalAlignment = HorizontalAlignment.Center }
                    });
                }
                var text = new StackPanel();
                text.Children.Add(new TextBlock { Text = c.title, FontSize = 16, FontWeight = FontWeights.SemiBold });
                text.Children.Add(keys);

                var content = new StackPanel { Orientation = Orientation.Horizontal };
                var icon = Toast.Glyph(c.glyph, c.color, 30); icon.Margin = new Thickness(14, 0, 22, 0);
                content.Children.Add(icon);
                content.Children.Add(text);

                var main = new Button { Content = content, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(8) };
                main.Click += (_, _) => Run(c.act);
                var edit = new Button { Content = Toast.Glyph("\uE70F", "#C5CDD5", 18), Width = 52, Height = 44, ToolTip = "Change shortcut" };
                edit.Click += (_, _) => StartCapture(c.act);

                var row = new DockPanel();
                DockPanel.SetDock(edit, Dock.Right);
                row.Children.Add(edit);
                row.Children.Add(main);
                Rows.Children.Add(new Border
                {
                    Child = row, Background = Toast.Hex("#2A323B"), BorderBrush = Toast.Hex("#414A54"),
                    BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 0, 9)
                });
            }
        }

        void StartCapture(Act act)
        {
            if (hooks.AnyLock) return;
            Status.Text = "Hold 2-4 keys, then release (Esc cancels)";
            hooks.Capture = keys =>
            {
                hooks.Capture = null;
                Dispatcher.BeginInvoke(() => SetShortcut(act, keys));
            };
        }

        void SetShortcut(Act act, int[] keys)
        {
            Refresh();
            if (keys == null) return;
            if (keys.Length < 2) { Status.Text = "Use at least 2 keys together."; return; }

            bool unlock = act is Act.UnlockAll or Act.UnlockTouch;
            // one shortcut must not contain another, or the shorter one fires first
            bool used = settings.Chords.Any(c => c.Key != act
                && !(unlock && c.Key is Act.UnlockAll or Act.UnlockTouch && c.Value.Keys.Length == keys.Length && !keys.Except(c.Value.Keys).Any())
                && (!keys.Except(c.Value.Keys).Any() || !c.Value.Keys.Except(keys).Any()));
            bool reserved = keys.SequenceEqual(new[] { 17, 18, 46 }) || keys.SequenceEqual(new[] { 76, 91 });

            // ask Windows about ordinary Ctrl/Alt/Shift/Win + key shortcuts
            int mods = (keys.Contains(18) ? 1 : 0) | (keys.Contains(17) ? 2 : 0) | (keys.Contains(16) ? 4 : 0) | (keys.Contains(91) ? 8 : 0);
            var others = keys.Where(k => k is not (16 or 17 or 18 or 91)).ToArray();
            bool ours = settings.Chords.Values.Any(c => c.Keys.OrderBy(k => k).SequenceEqual(keys));
            bool taken = false;
            if (!ours && mods != 0 && others.Length == 1)
            {
                taken = !RegisterHotKey(IntPtr.Zero, 1, mods, others[0]);
                if (!taken) UnregisterHotKey(IntPtr.Zero, 1);
            }
            if (used || reserved || taken)
            {
                Status.Text = "That shortcut clashes with another one. Try again.";
                return;
            }
            settings.Chords[act] = new Hotkey { Keys = keys };
            settings.Save();
            Build();
        }

        void SwitchClick(object sender, RoutedEventArgs e)
        {
            var on = ((CheckBox)sender).IsChecked == true;
            if (sender == TouchSwitch) Apply(on, keyboard, mouse, on ? Act.LockTouch : Act.UnlockTouch);
            else if (sender == KeySwitch) Apply(touch, on, mouse, Act.LockKeyboard, !on);
            else Apply(touch, keyboard, on, Act.LockMouse, !on);
        }

        void SettingChanged(object sender, RoutedEventArgs e)
        {
            if (Minutes.SelectedItem is int m) settings.Minutes = m;
            settings.Notify = Notify.IsChecked == true;
            settings.Save();
        }

        void SettingsClick(object sender, RoutedEventArgs e) =>
            SettingsPanel.Visibility = SettingsPanel.IsVisible ? Visibility.Collapsed : Visibility.Visible;
        void Drag(object sender, MouseButtonEventArgs e) => DragMove();
        void HideClick(object sender, RoutedEventArgs e) { hooks.Capture = null; Hide(); }
        void ExitClick(object sender, RoutedEventArgs e) => Exit();
        void Open() { Show(); Activate(); }

        async void Exit()
        {
            if (exiting) return;
            exiting = true;
            hooks.Keyboard = hooks.Mouse = false;
            var error = await Touch.SetAsync(true);
            if (error != null && touch)
                MessageBox.Show(error + "\nEnable the touchscreen in Device Manager → Human Interface Devices.");
            Application.Current.Shutdown();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!exiting) { e.Cancel = true; Hide(); }
        }
    }
}
