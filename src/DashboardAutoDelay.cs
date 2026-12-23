// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace SysWidget
{
    /// <summary>
    /// Отложенный запуск записей автозагрузки: кнопка «Отложить…» и «Без задержки» на вкладке «Автозагрузка». Реестр и папки откладывает
    /// сам виджет (он должен запускаться при входе), задачи — задержкой в триггере, службы — режимом «автоматически (отложенный запуск)».
    /// </summary>
    public sealed partial class Dashboard
    {
        string DelayText(StartupItem s)
        {
            switch (s.DelayMode)
            {
                case 1: return DelaySecText(s.DelaySec) + Lang.S(" (виджет)", " (widget)");
                case 2: return DelaySecText(s.DelaySec) + Lang.S(" (задача)", " (task)");
                case 3: return Lang.S("отложенная служба", "delayed service");
                default: return "";
            }
        }

        static string DelaySecText(int sec)
        {
            if (sec >= 60 && sec % 60 == 0) return sec / 60 + Lang.S(" мин", " min");
            return sec + Lang.S(" с", " s");
        }

        string DelayCaption { get { return Lang.S("SysWidget — отложенный запуск", "SysWidget — delayed start"); } }

        void AutoDelay(StartupItem s, bool remove)
        {
            if (s == null) { AutoMessage(Lang.S("Выберите запись в списке.", "Select an entry in the list.")); return; }
            if (s.IsSelf) { AutoMessage(s.Name + "\n\n" + Lang.S("Это сам виджет: он должен стартовать сразу.", "This is the widget itself: it must start at once.")); return; }
            if (remove)
            {
                if (s.DelayMode == 0) { AutoMessage(s.Name + "\n\n" + Lang.S("У записи нет задержки.", "The entry has no delay.")); return; }
                AutoApplyDelay(s, 0);
                return;
            }

            int sec;
            if (s.Kind == 5)
            {
                if (DarkDialog.Show(_win, Lang.S("Служба «", "Service “") + s.Name + Lang.S("» получит режим «Автоматически (отложенный запуск)»: она стартует после загрузки системы, когда Windows освободится (обычно через пару минут).\n\nПродолжить?",
                    "” will be set to “Automatic (delayed start)”: it starts after boot, when Windows is idle (usually in a couple of minutes).\n\nContinue?"),
                    DelayCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                sec = 1;
            }
            else
            {
                if (s.Kind <= 3 && !SelfInAutostart())
                {
                    if (DarkDialog.Show(_win, Lang.S("Отложенный запуск записей реестра и папок делает сам SysWidget, но сам он при входе в Windows не запускается.\n\nВключите «Запускать при входе» в меню значка, иначе отложенные программы не стартуют вовсе.\n\nВсё равно продолжить?",
                        "Delayed start of registry and folder entries is done by SysWidget itself, but it does not start at sign-in.\n\nTurn on “Run at sign-in” in the tray menu, otherwise delayed programs will not start at all.\n\nContinue anyway?"),
                        DelayCaption, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
                }
                sec = DelayDialog(s);
                if (sec <= 0) return;
            }
            AutoApplyDelay(s, sec);
        }

        static bool SelfInAutostart()
        {
            foreach (StartupItem it in Autostart.Items) if (it.IsSelf && it.Enabled) return true;
            return false;
        }

        void AutoApplyDelay(StartupItem s, int sec)
        {
            string err = null;
            int oldMode = s.DelayMode, oldSec = s.DelaySec;
            string oldArg = s.Kind + "|" + s.RegName + "|" + s.Ref;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                err = Autostart.SetDelay(s, sec);
                if (string.IsNullOrEmpty(err) && oldMode != s.DelayMode)
                    ChangeLog.Record("delay", Lang.S("Изменён отложенный запуск: ", "Delayed start changed: ") + s.Name,
                        sec > 0 ? Lang.S("Вернуть прежнюю задержку: ", "Restore previous delay: ") + sec + Lang.S(" с", " s") : Lang.S("Вернуть задержку ", "Restore delay ") + s.Name,
                        s.Name, oldMode + "|" + oldSec + "|" + oldArg);
                Window w = _win;
                if (w == null) return;
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    ActionLog.Add(0, (sec > 0 ? Lang.S("Отложен запуск: ", "Start delayed: ") + s.Name + (s.Kind == 5 ? "" : " (" + DelaySecText(sec) + ")") : Lang.S("Задержка снята: ", "Delay removed: ") + s.Name)
                        + (string.IsNullOrEmpty(err) ? "" : Lang.S(" (ошибка)", " (error)")));
                    if (!string.IsNullOrEmpty(err)) AutoMessage(s.Name + "\n\n" + err);
                    if (_at != null) _at.Refilter();
                    AutoUpdateStatus();
                    AutoShowDetails(SelectedAuto());
                    AutoRescan();
                });
            });
        }

        /// <summary>Выбор задержки чипами. 0 — отмена.</summary>
        int DelayDialog(StartupItem s)
        {
            int result = 0;
            int pick = s.DelayMode > 0 && s.DelaySec > 0 ? s.DelaySec : 30;
            int[] vals = { 10, 20, 30, 60, 120, 300 };

            var win = new Window();
            win.WindowStyle = WindowStyle.None;
            win.ResizeMode = ResizeMode.NoResize;
            win.SizeToContent = SizeToContent.WidthAndHeight;
            win.ShowInTaskbar = false;
            win.MinWidth = 460;
            win.MaxWidth = 560;
            win.Background = Theme.B(Theme.Bg);
            win.FontFamily = new FontFamily(Theme.FontUi);
            win.Foreground = Theme.B(Theme.TextHi);
            win.UseLayoutRounding = true;
            if (_win != null && _win.IsVisible) { win.Owner = _win; win.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
            else win.WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var frame = new Border { BorderBrush = Theme.B(Theme.Stroke), BorderThickness = new Thickness(1), Background = Theme.B(Theme.Bg) };
            var root = new StackPanel();
            var head = new Grid { Background = Theme.B(Theme.Surface), Height = 34 };
            head.MouseLeftButtonDown += delegate { try { win.DragMove(); } catch { } };
            head.Children.Add(new TextBlock { Text = DelayCaption, FontSize = Theme.Fs(11), FontWeight = FontWeights.SemiBold, Foreground = Theme.B(Theme.TextHi),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 14, 0) });
            root.Children.Add(head);

            var body = new StackPanel { Margin = new Thickness(18, 14, 18, 0) };
            TextBlock what = Small(11, cHi);
            what.TextWrapping = TextWrapping.Wrap;
            what.Text = s.Name;
            what.FontWeight = FontWeights.SemiBold;
            body.Children.Add(what);
            TextBlock how = Small(10.5, cMid);
            how.TextWrapping = TextWrapping.Wrap;
            how.Margin = new Thickness(0, 6, 0, 0);
            how.Text = s.Kind == 4
                ? Lang.S("Запуск задачи начнётся через выбранное время после входа или загрузки (задержка в триггере задачи).", "The task starts after the chosen time following sign-in or boot (a delay in the task trigger).")
                : Lang.S("Исходная запись отключится, а SysWidget сам запустит программу через выбранное время после входа в Windows.", "The original entry is turned off and SysWidget itself starts the program after the chosen time following sign-in.");
            body.Children.Add(how);
            TextBlock lab = Small(10.5, cLabel);
            lab.Text = Lang.S("Запустить через", "Start after");
            lab.Margin = new Thickness(0, 14, 0, 4);
            body.Children.Add(lab);

            var row = new WrapPanel();
            var chips = new List<Border>();
            var texts = new List<TextBlock>();
            Action mark = delegate { for (int i = 0; i < chips.Count; i++) Mark(chips[i], texts[i], vals[i] == pick); };
            for (int i = 0; i < vals.Length; i++)
            {
                int v = vals[i];
                TextBlock tt;
                Border c = Chip(DelaySecText(v), delegate { pick = v; mark(); }, out tt);
                c.Margin = new Thickness(0, 0, 6, 4);
                chips.Add(c); texts.Add(tt);
                row.Children.Add(c);
            }
            mark();
            body.Children.Add(row);
            root.Children.Add(body);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(18, 12, 18, 16) };
            Action<string, bool, Action> addBtn = delegate(string label, bool primary, Action click)
            {
                var t = new TextBlock { Text = label, FontSize = Theme.Fs(10.5), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                t.Foreground = Theme.B(primary ? Theme.Bg : Theme.TextHi);
                var b = new Border { Child = t, MinWidth = 96, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(8, 0, 0, 0),
                    CornerRadius = new CornerRadius(Theme.RadiusPill), BorderThickness = new Thickness(1), Cursor = Cursors.Hand };
                b.BorderBrush = Theme.B(primary ? Theme.Accent : Theme.Stroke);
                b.Background = primary ? Theme.B(Theme.Accent) : Theme.B(Theme.Surface);
                b.MouseEnter += delegate { b.Opacity = 0.9; };
                b.MouseLeave += delegate { b.Opacity = 1; };
                b.MouseLeftButtonUp += delegate { click(); };
                btns.Children.Add(b);
            };
            addBtn(Lang.S("Отмена", "Cancel"), false, delegate { win.Close(); });
            addBtn(Lang.S("Отложить", "Delay"), true, delegate { result = pick; win.Close(); });
            root.Children.Add(btns);

            frame.Child = root;
            win.Content = frame;
            win.KeyDown += delegate(object sk, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) win.Close();
                else if (e.Key == Key.Enter) { result = pick; win.Close(); }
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
            win.ShowDialog();
            return result;
        }
    }
}
