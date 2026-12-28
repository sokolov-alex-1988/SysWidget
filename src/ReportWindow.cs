// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;

namespace SysWidget
{
    /// <summary>
    /// Окно просмотра текстового отчёта в цветах темы: прокручиваемый моноширинный текст,
    /// кнопки «Копировать», «Сохранить…» и «Закрыть». Используется для «Сводки за сутки»
    /// и отчёта «После обновления Windows».
    /// </summary>
    public static class ReportWindow
    {
        public static void Show(Window owner, string title, string text, string defaultFileName)
        {
            var win = new Window();
            win.WindowStyle = WindowStyle.None;
            win.ResizeMode = ResizeMode.CanResize;
            win.ShowInTaskbar = false;
            win.Width = 760;
            win.Height = 560;
            win.MinWidth = 480;
            win.MinHeight = 340;
            win.Background = Theme.B(Theme.Bg);
            win.FontFamily = new FontFamily(Theme.FontUi);
            win.Foreground = Theme.B(Theme.TextHi);
            win.UseLayoutRounding = true;
            win.SnapsToDevicePixels = true;
            if (owner != null && owner.IsVisible) { win.Owner = owner; win.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
            else win.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            try
            {
                WindowChrome.SetWindowChrome(win, new WindowChrome
                {
                    CaptionHeight = 0,
                    ResizeBorderThickness = new Thickness(6),
                    GlassFrameThickness = new Thickness(0),
                    CornerRadius = new CornerRadius(0),
                    UseAeroCaptionButtons = false
                });
            }
            catch { }

            var frame = new Border();
            frame.BorderBrush = Theme.B(Theme.Stroke);
            frame.BorderThickness = new Thickness(1);
            frame.Background = Theme.B(Theme.Bg);
            frame.Padding = new Thickness(1);

            var grid = new Grid();
            grid.Margin = new Thickness(1);
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var head = new Grid();
            head.Background = Theme.B(Theme.Surface);
            head.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { try { win.DragMove(); } catch { } };
            var cap = new TextBlock();
            cap.Text = title ?? "";
            cap.FontSize = Theme.Fs(11.5);
            cap.FontWeight = FontWeights.SemiBold;
            cap.Foreground = Theme.B(Theme.TextHi);
            cap.VerticalAlignment = VerticalAlignment.Center;
            cap.Margin = new Thickness(14, 0, 50, 0);
            cap.TextTrimming = TextTrimming.CharacterEllipsis;
            head.Children.Add(cap);

            var close = new Border();
            close.Width = 28;
            close.Height = 24;
            close.HorizontalAlignment = HorizontalAlignment.Right;
            close.VerticalAlignment = VerticalAlignment.Center;
            close.Margin = new Thickness(0, 0, 8, 0);
            close.CornerRadius = new CornerRadius(Theme.RadiusPill);
            close.Cursor = Cursors.Hand;
            close.Background = Brushes.Transparent;
            var closeText = new TextBlock();
            closeText.Text = "✕";
            closeText.FontSize = Theme.Fs(10.5);
            closeText.Foreground = Theme.B(Theme.TextMid);
            closeText.HorizontalAlignment = HorizontalAlignment.Center;
            closeText.VerticalAlignment = VerticalAlignment.Center;
            close.Child = closeText;
            close.MouseEnter += delegate { close.Background = Theme.B(Theme.SurfaceHover); closeText.Foreground = Theme.B(Theme.TextHi); };
            close.MouseLeave += delegate { close.Background = Brushes.Transparent; closeText.Foreground = Theme.B(Theme.TextMid); };
            close.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; };
            close.MouseLeftButtonUp += delegate { win.Close(); };
            head.Children.Add(close);
            Grid.SetRow(head, 0);
            grid.Children.Add(head);

            var box = new TextBox();
            box.Text = text ?? "";
            box.IsReadOnly = true;
            box.IsReadOnlyCaretVisible = false;
            box.AcceptsReturn = true;
            box.AcceptsTab = true;
            box.IsUndoEnabled = false;
            box.TextWrapping = TextWrapping.Wrap;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            box.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            box.BorderThickness = new Thickness(0);
            box.Background = Theme.B(Theme.Bg);
            box.Foreground = Theme.B(Theme.TextHi);
            box.SelectionBrush = Theme.B(Theme.Accent);
            box.FontFamily = new FontFamily("Consolas, " + Theme.FontUi);
            box.FontSize = Theme.Fs(11);
            box.Padding = new Thickness(12, 10, 12, 10);
            box.Margin = new Thickness(2, 2, 2, 0);
            box.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), SettingsWindow.ScrollBarStyle());
            Grid.SetRow(box, 1);
            grid.Children.Add(box);

            var row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            row.HorizontalAlignment = HorizontalAlignment.Right;
            row.Margin = new Thickness(12, 8, 12, 10);

            Action<string, bool, Action> addBtn = delegate(string label, bool primary, Action click)
            {
                var t = new TextBlock();
                t.Text = label;
                t.FontSize = Theme.Fs(10.5);
                t.VerticalAlignment = VerticalAlignment.Center;
                t.HorizontalAlignment = HorizontalAlignment.Center;
                t.Foreground = Theme.B(primary ? Theme.Bg : Theme.TextHi);
                var b = new Border();
                b.Child = t;
                b.MinWidth = 90;
                b.Padding = new Thickness(14, 6, 14, 6);
                b.Margin = new Thickness(8, 0, 0, 0);
                b.CornerRadius = new CornerRadius(Theme.RadiusPill);
                b.BorderThickness = new Thickness(1);
                b.Cursor = Cursors.Hand;
                b.BorderBrush = Theme.B(primary ? Theme.Accent : Theme.Stroke);
                b.Background = primary ? Theme.B(Theme.Accent) : Theme.B(Theme.Surface);
                b.MouseEnter += delegate { b.Background = primary ? Theme.B(Theme.Accent) : Theme.B(Theme.SurfaceHover); b.Opacity = primary ? 0.9 : 1; };
                b.MouseLeave += delegate { b.Background = primary ? Theme.B(Theme.Accent) : Theme.B(Theme.Surface); b.Opacity = 1; };
                b.MouseLeftButtonUp += delegate { click(); };
                row.Children.Add(b);
            };

            addBtn(Lang.S("Копировать", "Copy"), false, delegate
            {
                try { Clipboard.SetText(text ?? ""); } catch { }
            });
            addBtn(Lang.S("Сохранить…", "Save…"), false, delegate
            {
                var dlg = new Microsoft.Win32.SaveFileDialog();
                dlg.Title = Lang.S("Сохранить отчёт", "Save report");
                dlg.Filter = Lang.S("Текст (*.txt)|*.txt", "Text (*.txt)|*.txt");
                dlg.DefaultExt = ".txt";
                dlg.FileName = string.IsNullOrEmpty(defaultFileName) ? "SysWidget-report.txt" : defaultFileName;
                try { dlg.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments); } catch { }
                if (dlg.ShowDialog(win) != true) return;
                try { File.WriteAllText(dlg.FileName, text ?? "", new UTF8Encoding(true)); }
                catch (Exception ex) { ErrorLog.Write("report save", ex); DarkDialog.Show(win, ex.Message, title, MessageBoxButton.OK, MessageBoxImage.Warning); }
            });
            addBtn(Lang.S("Закрыть", "Close"), true, delegate { win.Close(); });
            Grid.SetRow(row, 2);
            grid.Children.Add(row);

            frame.Child = grid;
            win.Content = frame;
            win.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Escape) win.Close(); };
            win.Loaded += delegate { try { win.Activate(); box.Focus(); } catch { } };
            win.ShowDialog();
        }
    }
}
