using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace TouchGuard
{
    public class Toast : Window
    {
        static readonly List<Toast> open = new();
        public static Brush Hex(string c) => (Brush)new BrushConverter().ConvertFromString(c);
        public static TextBlock Glyph(string g, string color, double size) => new()
        {
            Text = g, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = size, Foreground = Hex(color), VerticalAlignment = VerticalAlignment.Center
        };

        public static void Pop(string title, string text, string glyph, string color)
        {
            if (open.Count >= 3) open[0].Close();
            var t = new Toast
            {
                Width = 460, Height = 86, WindowStyle = WindowStyle.None, AllowsTransparency = true,
                Background = Brushes.Transparent, Topmost = true, ShowActivated = false, ShowInTaskbar = false
            };
            var row = new DockPanel { Margin = new Thickness(20, 0, 10, 0) };
            var close = new Button { Content = "✕", Width = 30, Height = 30, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 0, 0) };
            close.Click += (_, _) => t.Close();
            DockPanel.SetDock(close, Dock.Right);
            row.Children.Add(close);
            var icon = Glyph(glyph, color, 36); icon.Margin = new Thickness(0, 0, 20, 0);
            row.Children.Add(icon);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(new TextBlock { Text = title, Foreground = Brushes.White, FontSize = 16, FontWeight = FontWeights.SemiBold });
            words.Children.Add(new TextBlock { Text = text, Foreground = Hex("#BAC3CC"), FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
            row.Children.Add(words);
            t.Content = new Border { Background = Hex("#F2222A33"), BorderBrush = Hex("#414A54"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Child = row };
            open.Add(t);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            timer.Tick += (_, _) => { timer.Stop(); t.Close(); };
            t.Closed += (_, _) => { timer.Stop(); open.Remove(t); Arrange(); };
            t.Show(); Arrange(); timer.Start();
        }

        static void Arrange()
        {
            var area = SystemParameters.WorkArea;
            for (int i = 0; i < open.Count; i++)
            {
                open[i].Left = area.Right - 472;
                open[i].Top = area.Bottom - 98 * (open.Count - i);
            }
        }
    }
}
