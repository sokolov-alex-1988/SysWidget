// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace SysWidget
{
    /// <summary>
    /// Диалог в цветах темы вместо системного MessageBox (светлого, не в тон окну). Те же аргументы и результат,
    /// так что вызовы заменяются один в один: «Да / Нет», «ОК», «ОК / Отмена». Enter — кнопка по умолчанию, Esc — «Нет» или «Отмена».
    /// </summary>
    public static class DarkDialog
    {
        public static MessageBoxResult Show(Window owner, string text, string caption, MessageBoxButton buttons, MessageBoxImage icon)
        {
            MessageBoxResult result = buttons == MessageBoxButton.OK ? MessageBoxResult.OK : MessageBoxResult.None;
            MessageBoxResult cancelResult = buttons == MessageBoxButton.YesNo ? MessageBoxResult.No
                : buttons == MessageBoxButton.OK ? MessageBoxResult.OK : MessageBoxResult.Cancel;

            var win = new Window();
            win.WindowStyle = WindowStyle.None;
            win.ResizeMode = ResizeMode.NoResize;
            win.SizeToContent = SizeToContent.WidthAndHeight;
            win.ShowInTaskbar = false;
            win.MinWidth = 340;
            win.MaxWidth = 520;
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

            // заголовок: иконка-точка по виду сообщения и название
            var head = new Grid();
            head.Background = Theme.B(Theme.Surface);
            head.Height = 34;
            head.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { try { win.DragMove(); } catch { } };
            var title = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 14, 0) };
            var dot = new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Margin = new Thickness(0, 1, 9, 0) };
            string dotColor = icon == MessageBoxImage.Warning || icon == MessageBoxImage.Exclamation ? Theme.BattMidColor
                : icon == MessageBoxImage.Error ? Theme.WarnColor
                : icon == MessageBoxImage.Question ? Theme.Accent : Theme.OkColor;
            dot.Fill = Theme.B(dotColor);
            title.Children.Add(dot);
            var cap = new TextBlock { Text = caption ?? "", FontSize = Theme.Fs(11), FontWeight = FontWeights.SemiBold, Foreground = Theme.B(Theme.TextHi), VerticalAlignment = VerticalAlignment.Center };
            title.Children.Add(cap);
            head.Children.Add(title);
            root.Children.Add(head);

            var body = new TextBlock();
            body.Text = text ?? "";
            body.TextWrapping = TextWrapping.Wrap;
            body.FontSize = Theme.Fs(11);
            body.Foreground = Theme.B(Theme.TextHi);
            body.LineHeight = Theme.Fs(11) * 1.45;
            body.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            body.Margin = new Thickness(18, 16, 18, 14);
            root.Children.Add(body);

            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(18, 0, 18, 16) };
            Action<string, MessageBoxResult, bool> add = delegate(string label, MessageBoxResult res, bool primary)
            {
                var t = new TextBlock { Text = label, FontSize = Theme.Fs(10.5), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                t.Foreground = Theme.B(primary ? Theme.Bg : Theme.TextHi);
                var b = new Border();
                b.Child = t;
                b.MinWidth = 84;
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
            if (buttons == MessageBoxButton.YesNo) { add(Lang.S("Нет", "No"), MessageBoxResult.No, false); add(Lang.S("Да", "Yes"), MessageBoxResult.Yes, true); }
            else if (buttons == MessageBoxButton.OKCancel) { add(Lang.S("Отмена", "Cancel"), MessageBoxResult.Cancel, false); add(Lang.S("ОК", "OK"), MessageBoxResult.OK, true); }
            else add(Lang.S("ОК", "OK"), MessageBoxResult.OK, true);
            root.Children.Add(row);

            frame.Child = root;
            win.Content = frame;

            MessageBoxResult primaryResult = buttons == MessageBoxButton.YesNo ? MessageBoxResult.Yes : MessageBoxResult.OK;
            win.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { result = cancelResult; win.Close(); }
                else if (e.Key == Key.Enter) { result = primaryResult; win.Close(); }
                else if (e.Key == Key.Y && buttons == MessageBoxButton.YesNo) { result = MessageBoxResult.Yes; win.Close(); }
                else if (e.Key == Key.N && buttons == MessageBoxButton.YesNo) { result = MessageBoxResult.No; win.Close(); }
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
            return result == MessageBoxResult.None ? cancelResult : result;
        }
    }
}
