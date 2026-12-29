// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace SysWidget
{
    /// <summary>
    /// Предупреждение перед интернет-проверкой версий в «Помощнике»: что и куда уйдёт, что не передаётся.
    /// Три кнопки: «Проверить» (0), «Только локально» (1), «Отмена» (2); галочка «Запомнить выбор».
    /// </summary>
    public static class AssistantNetDialog
    {
        public static int Show(Window owner, out bool remember)
        {
            remember = false;
            int result = 2;

            var win = new Window();
            win.WindowStyle = WindowStyle.None;
            win.ResizeMode = ResizeMode.NoResize;
            win.SizeToContent = SizeToContent.WidthAndHeight;
            win.ShowInTaskbar = false;
            win.MinWidth = 420;
            win.MaxWidth = 560;
            win.Background = Theme.B(Theme.Bg);
            win.FontFamily = new FontFamily(Theme.FontUi);
            win.Foreground = Theme.B(Theme.TextHi);
            win.UseLayoutRounding = true;
            win.SnapsToDevicePixels = true;
            if (owner != null && owner.IsVisible) { win.Owner = owner; win.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
            else win.WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var frame = new Border();
            frame.BorderBrush = Theme.B(Theme.Stroke);
            frame.BorderThickness = new Thickness(1);
            frame.Background = Theme.B(Theme.Bg);

            var root = new StackPanel();

            var head = new Grid();
            head.Background = Theme.B(Theme.Surface);
            head.Height = 34;
            head.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { try { win.DragMove(); } catch { } };
            var title = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 14, 0) };
            var dot = new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Margin = new Thickness(0, 1, 9, 0) };
            dot.Fill = Theme.B(Theme.BattMidColor);
            title.Children.Add(dot);
            title.Children.Add(new TextBlock { Text = Lang.S("Проверка версий в интернете", "Checking versions online"), FontSize = Theme.Fs(11), FontWeight = FontWeights.SemiBold, Foreground = Theme.B(Theme.TextHi), VerticalAlignment = VerticalAlignment.Center });
            head.Children.Add(title);
            root.Children.Add(head);

            var body = new TextBlock();
            body.TextWrapping = TextWrapping.Wrap;
            body.FontSize = Theme.Fs(11);
            body.Foreground = Theme.B(Theme.TextHi);
            body.LineHeight = Theme.Fs(11) * 1.45;
            body.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            body.Margin = new Thickness(18, 16, 18, 10);
            body.Text = Lang.S(
                "Чтобы точно узнать версии обновлений, Помощник отправит запросы в интернет:\n"
                + "• Центр обновления Windows (Microsoft) — какие обновления Windows и необязательные драйверы доступны;\n"
                + "• winget (Microsoft) — какие программы установлены и есть ли для них новые версии.\n\n"
                + "Передаются только версия Windows, названия и версии установленных программ и драйверов. Логины, серийные номера, имена файлов и имя пользователя не передаются. Как и на любом сайте, принимающий сервер видит IP-адрес.\n\n"
                + "Ничего не устанавливается — только проверка.",
                "To find the exact versions of updates, the Assistant will send requests to the internet:\n"
                + "• Windows Update (Microsoft) — which Windows updates and optional drivers are available;\n"
                + "• winget (Microsoft) — which apps are installed and whether newer versions exist.\n\n"
                + "Only the Windows version and the names and versions of installed programs and drivers are sent. Logins, serial numbers, file names and the user name are not sent. As with any website, the receiving server sees the IP address.\n\n"
                + "Nothing is installed — this is a check only.");
            root.Children.Add(body);

            // галочка «Запомнить выбор» — своя, в цветах темы (системный CheckBox светлый)
            bool rem = false;
            var checkRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 0, 18, 12), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            var boxBorder = new Border { Width = 15, Height = 15, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1), BorderBrush = Theme.B(Theme.Stroke), Background = Theme.B(Theme.Surface), VerticalAlignment = VerticalAlignment.Center };
            var tick = new TextBlock { Text = "✓", FontSize = Theme.Fs(9.5), FontWeight = FontWeights.Bold, Foreground = Theme.B(Theme.Bg), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            boxBorder.Child = tick;
            var checkText = new TextBlock { Text = Lang.S("Запомнить выбор — больше не спрашивать (включить можно в настройках)", "Remember — do not ask again (can be turned on in Settings)"), FontSize = Theme.Fs(10), Foreground = Theme.B(Theme.TextLabel), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            checkRow.Children.Add(boxBorder);
            checkRow.Children.Add(checkText);
            Action toggle = delegate
            {
                rem = !rem;
                tick.Visibility = rem ? Visibility.Visible : Visibility.Collapsed;
                boxBorder.Background = Theme.B(rem ? Theme.Accent : Theme.Surface);
                boxBorder.BorderBrush = Theme.B(rem ? Theme.Accent : Theme.Stroke);
            };
            checkRow.MouseLeftButtonUp += delegate { toggle(); };
            root.Children.Add(checkRow);

            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(18, 0, 18, 16) };
            Action<string, int, bool> add = delegate(string label, int res, bool primary)
            {
                var t = new TextBlock { Text = label, FontSize = Theme.Fs(10.5), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                t.Foreground = Theme.B(primary ? Theme.Bg : Theme.TextHi);
                var b = new Border();
                b.Child = t;
                b.MinWidth = 72;
                b.Padding = new Thickness(14, 6, 14, 6);
                b.Margin = new Thickness(8, 0, 0, 0);
                b.CornerRadius = new CornerRadius(Theme.RadiusPill);
                b.BorderThickness = new Thickness(1);
                b.BorderBrush = Theme.B(primary ? Theme.Accent : Theme.Stroke);
                b.Background = primary ? Theme.B(Theme.Accent) : Theme.B(Theme.Surface);
                b.Cursor = Cursors.Hand;
                b.MouseEnter += delegate { b.Background = primary ? Theme.B(Theme.Accent) : Theme.B(Theme.SurfaceHover); b.Opacity = primary ? 0.9 : 1; };
                b.MouseLeave += delegate { b.Background = primary ? Theme.B(Theme.Accent) : Theme.B(Theme.Surface); b.Opacity = 1; };
                b.MouseLeftButtonUp += delegate { result = res; win.Close(); };
                row.Children.Add(b);
            };
            add(Lang.S("Отмена", "Cancel"), 2, false);
            add(Lang.S("Только локально", "Local only"), 1, false);
            add(Lang.S("Проверить", "Check"), 0, true);
            root.Children.Add(row);

            frame.Child = root;
            win.Content = frame;

            Action<int> close = delegate(int res) { result = res; win.Close(); };
            win.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) close(2);
                else if (e.Key == Key.Enter) close(0);
            };
            win.SourceInitialized += delegate
            {
                try
                {
                    Color c = (Color)ColorConverter.ConvertFromString(Theme.Stroke);
                    Color bg = (Color)ColorConverter.ConvertFromString(Theme.Bg);
                    double a = c.A / 255.0;
                    int r = (int)Math.Round(c.R * a + bg.R * (1 - a));
                    int g = (int)Math.Round(c.G * a + bg.G * (1 - a));
                    int bl = (int)Math.Round(c.B * a + bg.B * (1 - a));
                    Native.RoundCorners(new WindowInteropHelper(win).Handle, r | (g << 8) | (bl << 16));
                }
                catch { }
            };
            win.Loaded += delegate { win.Activate(); win.Focus(); };

            win.ShowDialog();
            remember = rem;
            return result;
        }
    }
}
