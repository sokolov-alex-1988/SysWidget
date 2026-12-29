// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    /// Окно «Скрытые точки автозапуска»: список с оценкой риска файла (как в «Автозагрузке»),
    /// советом «что делать» и действиями: удалить запись (с подтверждением; реестр/WMI/Winlogon/AppInit),
    /// открыть папку файла или игнорировать знакомую запись (список хранится в hidden-ignore.txt).
    /// </summary>
    public static class HiddenPlacesWindow
    {
        public static void Show(Window owner, List<PcRow> rows)
        {
            if (rows == null) rows = new List<PcRow>();
            int filter = 0;             // 0 — все, 1 — подозрительные
            bool showIgnored = false;

            var win = new Window();
            win.WindowStyle = WindowStyle.None;
            win.ResizeMode = ResizeMode.CanResize;
            win.ShowInTaskbar = false;
            win.Width = 860;
            win.Height = 600;
            win.MinWidth = 520;
            win.MinHeight = 380;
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
                    CaptionHeight = 0, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0),
                    CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false
                });
            }
            catch { }

            var frame = new Border();
            frame.BorderBrush = Theme.B(Theme.Stroke);
            frame.BorderThickness = new Thickness(1);
            frame.Background = Theme.B(Theme.Bg);

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // заголовок
            var head = new Grid();
            head.Background = Theme.B(Theme.Surface);
            head.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { try { win.DragMove(); } catch { } };
            var cap = new TextBlock
            {
                Text = Lang.S("Скрытые точки автозапуска", "Hidden startup locations"),
                FontSize = Theme.Fs(11.5), FontWeight = FontWeights.SemiBold,
                Foreground = Theme.B(Theme.TextHi), VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(14, 0, 50, 0), TextTrimming = TextTrimming.CharacterEllipsis
            };
            head.Children.Add(cap);
            var close = new Border
            {
                Width = 28, Height = 24, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0), CornerRadius = new CornerRadius(Theme.RadiusPill),
                Cursor = Cursors.Hand, Background = Brushes.Transparent
            };
            var closeText = new TextBlock
            {
                Text = "✕", FontSize = Theme.Fs(10.5), Foreground = Theme.B(Theme.TextMid),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            close.Child = closeText;
            close.MouseEnter += delegate { close.Background = Theme.B(Theme.SurfaceHover); closeText.Foreground = Theme.B(Theme.TextHi); };
            close.MouseLeave += delegate { close.Background = Brushes.Transparent; closeText.Foreground = Theme.B(Theme.TextMid); };
            close.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; };
            close.MouseLeftButtonUp += delegate { win.Close(); };
            head.Children.Add(close);
            Grid.SetRow(head, 0);
            grid.Children.Add(head);

            // панель фильтров
            var bar = new WrapPanel { Margin = new Thickness(14, 10, 14, 0) };
            var note = new TextBlock
            {
                FontSize = Theme.Fs(10), Foreground = Theme.B(Theme.TextMid), TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(14, 4, 14, 6)
            };
            note.Text = Lang.S("Риск — оценка по расположению файла, подписи и сведениям о программе; это повод присмотреться, а не диагноз. Под каждой записью — что делать: ненужную можно удалить (с подтверждением) или нажать «Игнорировать». Для Winlogon и AppInit удаление возвращает стандартные значения Windows.",
                               "Risk is an estimate from file location, signature and program details; a reason to look closer, not a verdict. Each entry says what to do: remove an unneeded one (with confirmation) or press “Ignore”. For Winlogon and AppInit removing restores the standard Windows values.");
            var topPanel = new StackPanel();
            topPanel.Children.Add(bar);
            topPanel.Children.Add(note);
            Grid.SetRow(topPanel, 1);
            grid.Children.Add(topPanel);

            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(10, 0, 10, 6)
            };
            var list = new StackPanel();
            scroll.Content = list;
            scroll.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), SettingsWindow.ScrollBarStyle());
            Grid.SetRow(scroll, 2);
            grid.Children.Add(scroll);

            var foot = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12, 6, 12, 10) };
            Grid.SetRow(foot, 3);
            grid.Children.Add(foot);

            Func<string, Action, Border> chip = delegate(string label, Action click)
            {
                var t = new TextBlock { Text = label, FontSize = Theme.Fs(10.5), VerticalAlignment = VerticalAlignment.Center };
                t.Foreground = Theme.B(Theme.TextHi);
                var b = new Border
                {
                    Child = t, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 4),
                    CornerRadius = new CornerRadius(Theme.RadiusPill), BorderThickness = new Thickness(1),
                    BorderBrush = Theme.B(Theme.Stroke), Background = Theme.B(Theme.Surface), Cursor = Cursors.Hand
                };
                b.MouseLeftButtonUp += delegate { click(); };
                return b;
            };
            Action<Border, bool> markChip = delegate(Border b, bool on)
            {
                var t = b.Child as TextBlock;
                if (t != null) t.Foreground = Theme.B(on ? Theme.Bg : Theme.TextHi);
                b.Background = Theme.B(on ? Theme.Accent : Theme.Surface);
                b.BorderBrush = Theme.B(on ? Theme.Accent : Theme.Stroke);
            };
            Action<string, Action> footBtn = delegate(string label, Action click)
            {
                var t = new TextBlock { Text = label, FontSize = Theme.Fs(10.5), Foreground = Theme.B(Theme.TextHi) };
                var b = new Border
                {
                    Child = t, MinWidth = 86, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(6, 0, 0, 0),
                    CornerRadius = new CornerRadius(Theme.RadiusPill), BorderThickness = new Thickness(1),
                    BorderBrush = Theme.B(Theme.Stroke), Background = Theme.B(Theme.Surface), Cursor = Cursors.Hand
                };
                b.MouseEnter += delegate { b.Background = Theme.B(Theme.SurfaceHover); };
                b.MouseLeave += delegate { b.Background = Theme.B(Theme.Surface); };
                b.MouseLeftButtonUp += delegate { click(); };
                foot.Children.Add(b);
            };

            Action refresh = null;
            refresh = delegate
            {
                int nonIgnored = 0, suspicious = 0, ignored = 0;
                foreach (PcRow r in rows)
                {
                    if (HiddenAutostart.IsIgnored(r)) { ignored++; continue; }
                    nonIgnored++;
                    if (HiddenAutostart.IsSuspicious(r)) suspicious++;
                }
                bar.Children.Clear();
                Border cAll = chip(Lang.S("Все (", "All (") + nonIgnored + ")", delegate { filter = 0; refresh(); });
                Border cBad = chip(Lang.S("Подозрительные (", "Suspicious (") + suspicious + ")", delegate { filter = 1; refresh(); });
                Border cIgn = chip((showIgnored ? Lang.S("Скрыть игнорируемые (", "Hide ignored (") : Lang.S("Показать игнорируемые (", "Show ignored (")) + ignored + ")",
                                   delegate { showIgnored = !showIgnored; refresh(); });
                markChip(cAll, filter == 0);
                markChip(cBad, filter == 1);
                markChip(cIgn, showIgnored);
                bar.Children.Add(cAll); bar.Children.Add(cBad); bar.Children.Add(cIgn);

                list.Children.Clear();
                int shown = 0;
                foreach (PcRow r in rows)
                {
                    bool ign = HiddenAutostart.IsIgnored(r);
                    bool bad = HiddenAutostart.IsSuspicious(r);
                    if (ign && !showIgnored) continue;
                    if (filter == 1 && !bad) continue;
                    shown++;

                    var card = new Border
                    {
                        Background = Theme.B(Theme.Surface), BorderBrush = Theme.B(ign ? Theme.StrokeSoft : bad ? Theme.BattMidColor : Theme.StrokeSoft),
                        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(Theme.GroupRadius),
                        Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 0, 6), Opacity = ign ? 0.65 : 1.0
                    };
                    var sp = new StackPanel();

                    var top = new Grid();
                    top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var name = new TextBlock
                    {
                        Text = (r.Severity >= 2 ? "! " : "") + r.Name + (r.Module.Length > 0 ? "  ·  " + r.Module : ""),
                        FontSize = Theme.Fs(11), FontWeight = FontWeights.SemiBold, Foreground = Theme.B(Theme.TextHi),
                        TextWrapping = TextWrapping.Wrap
                    };
                    Grid.SetColumn(name, 0);
                    top.Children.Add(name);
                    if (r.Risk > 0 || r.RiskWhy.Length > 0)
                    {
                        string col = r.Risk >= 50 ? Theme.WarnColor : r.Risk >= 25 ? Theme.BattMidColor : Theme.TextMid;
                        var badge = new TextBlock
                        {
                            Text = Lang.S("Риск ", "Risk ") + r.Risk + "%", FontSize = Theme.Fs(10.5), FontWeight = FontWeights.SemiBold,
                            Foreground = Theme.B(col), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top,
                            ToolTip = Theme.Tip(r.RiskWhy.Length > 0 ? r.RiskWhy : "")
                        };
                        Grid.SetColumn(badge, 1);
                        top.Children.Add(badge);
                    }
                    sp.Children.Add(top);

                    if (r.Detail.Length > 0)
                        sp.Children.Add(new TextBlock
                        {
                            Text = r.Detail, FontSize = Theme.Fs(10), Foreground = Theme.B(Theme.TextLabel),
                            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0)
                        });
                    if (r.Path.Length > 0 && r.Path != r.Detail && r.Path != r.Name)
                        sp.Children.Add(new TextBlock
                        {
                            Text = r.Path, FontSize = Theme.Fs(10), Foreground = Theme.B(Theme.TextMid),
                            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0)
                        });
                    if (r.RiskWhy.Length > 0)
                        sp.Children.Add(new TextBlock
                        {
                            Text = Lang.S("Почему: ", "Why: ") + r.RiskWhy, FontSize = Theme.Fs(10),
                            Foreground = Theme.B(r.Risk >= 25 ? Theme.BattMidColor : Theme.TextMid),
                            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0)
                        });
                    if (r.Hint.Length > 0)
                        sp.Children.Add(new TextBlock
                        {
                            Text = r.Hint, FontSize = Theme.Fs(10), Foreground = Theme.B(Theme.TextMid),
                            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0)
                        });

                    if (r.Advice.Length > 0)
                        sp.Children.Add(new TextBlock
                        {
                            Text = Lang.S("Что делать: ", "What to do: ") + r.Advice, FontSize = Theme.Fs(10),
                            Foreground = Theme.B(Theme.TextHi),
                            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0)
                        });

                    PcRow row = r;
                    var btns = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
                    Border del = chip(Lang.S("Удалить запись", "Remove entry"), delegate
                    {
                        string desc = HiddenAutostart.DescribeRemoval(row);
                        string msg = Lang.S("Удалить запись «", "Remove the entry “") + row.Name + Lang.S("»?", "”?")
                            + "\n\n" + (desc.Length > 0 ? desc + "\n\n" : "")
                            + Lang.S("Windows больше не будет её запускать. Кнопкой это не отменить — вернуть можно переустановкой программы или вручную (для Winlogon и AppInit кнопка уже возвращает стандартные значения).",
                                     "Windows will no longer run it. This cannot be undone with a button — restore it by reinstalling the program or manually (for Winlogon and AppInit the button already restores the standard values).");
                        if (DarkDialog.Show(win, msg, Lang.S("Скрытые точки автозапуска", "Hidden startup locations"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
                        string err = HiddenAutostart.Remove(row);
                        if (err.Length > 0)
                        {
                            DarkDialog.Show(win, err, Lang.S("Скрытые точки автозапуска", "Hidden startup locations"), MessageBoxButton.OK, MessageBoxImage.Warning);
                            return;
                        }
                        rows.Remove(row);
                        refresh();
                    });
                    var delText = del.Child as TextBlock;
                    if (delText != null) delText.Foreground = Theme.B(Theme.WarnColor);
                    del.BorderBrush = Theme.B(Theme.WarnColor);
                    btns.Children.Add(del);

                    Border act = chip(ign ? Lang.S("Вернуть", "Restore") : Lang.S("Игнорировать", "Ignore"),
                                      delegate { HiddenAutostart.SetIgnored(row, !HiddenAutostart.IsIgnored(row)); refresh(); });
                    btns.Children.Add(act);
                    string filePath = row.Path;
                    if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
                    {
                        Border open = chip(Lang.S("Открыть папку", "Open folder"), delegate
                        {
                            try { Process.Start("explorer.exe", "/select,\"" + filePath + "\""); }
                            catch (Exception ex) { ErrorLog.Write("hidden open folder", ex); }
                        });
                        btns.Children.Add(open);
                    }
                    sp.Children.Add(btns);
                    card.Child = sp;
                    list.Children.Add(card);
                }
                if (shown == 0)
                {
                    var empty = new TextBlock
                    {
                        Text = filter == 1 ? Lang.S("Подозрительных записей нет.", "No suspicious entries.")
                                           : Lang.S("Записей нет.", "No entries."),
                        FontSize = Theme.Fs(10.5), Foreground = Theme.B(Theme.TextMid), Margin = new Thickness(6, 8, 6, 8)
                    };
                    list.Children.Add(empty);
                }
                foot.Children.Clear();
                footBtn(Lang.S("Закрыть", "Close"), delegate { win.Close(); });
            };

            refresh();
            frame.Child = grid;
            win.Content = frame;
            win.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Escape) win.Close(); };
            win.Loaded += delegate { win.Activate(); };
            win.ShowDialog();
        }
    }
}
