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
    /// Правила для программ (ProcRules): диалог создания и правки и вход со вкладки «Процессы» («Правило…»).
    /// Правило держит приоритет программы навсегда и/или следит за её нагрузкой (ЦП, ОЗУ) с действием при превышении.
    /// </summary>
    public sealed partial class Dashboard
    {
        /// <summary>Правило для выбранного на вкладке «Процессы» процесса (у группы — по имени первого процесса).</summary>
        void ProcRuleFor(ProcRow r)
        {
            if (r == null) { ProcMessage(Lang.S("Выберите процесс в списке.", "Select a process in the list.")); return; }
            string name = r.Name;
            if (r.Members > 0 && _pg != null)
            {
                List<ProcRow> m = _pg.SelectedMembers();
                if (m.Count > 0) name = m[0].Name;
            }
            string why = ProcProtected(r);
            if (why != null) { ProcMessage(name + "\n\n" + why); return; }
            RuleEdit(name);
        }

        /// <summary>Открыть диалог правила для программы (имя может быть пустым — тогда вводится вручную).</summary>
        void RuleEdit(string name)
        {
            ProcRule existing = (name ?? "").Length > 0 ? ProcRules.Find(name) : null;
            ProcRule rule = RuleDialog(name ?? "", existing);
            if (rule == null) return;
            string err = ProcRules.Save(rule, Critical);
            if (err.Length > 0) { DarkDialog.Show(_win, rule.Name + "\n\n" + err, RuleCaption, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            try { ProcRules.Tick(); } catch (Exception ex) { ErrorLog.Write("rule apply", ex); }    // приоритет применяется сразу
            if (_apProgTable != null) ApProgRefresh(true);
        }

        /// <summary>Поставить выбранный на вкладке «Процессы» процесс в карантин (с подтверждением).</summary>
        void ProcQuarantine(ProcRow r)
        {
            if (r == null) { ProcMessage(Lang.S("Выберите процесс в списке.", "Select a process in the list.")); return; }
            string name = r.Name;
            string path = r.Path;
            if (r.Members > 0 && _pg != null)
            {
                List<ProcRow> m = _pg.SelectedMembers();
                if (m.Count > 0) { name = m[0].Name; path = m[0].Path; }
            }
            string why = ProcProtected(r);
            if (why != null) { ProcMessage(name + "\n\n" + why); return; }
            if (Quarantine.Contains(name)) { ProcMessage(name + "\n\n" + Lang.S("Программа уже в карантине.", "The program is already quarantined.")); return; }
            if (DarkDialog.Show(_win, Lang.S("Поместить «", "Quarantine “") + name + Lang.S("» в карантин?\n\nПрограмма будет завершаться автоматически при каждом запуске, пока вы не уберёте её из списка («Действия» → «Правила» → «Карантин»). Файл не удаляется.",
                "”?\n\nThe program will be ended automatically every time it starts until you remove it from the list (“Actions” → “Rules” → “Quarantine”). The file is not deleted."),
                ProcCaption, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            string err = Quarantine.Add(name, path, Critical);
            if (err.Length > 0) { ProcMessage(name + "\n\n" + err); return; }
            Quarantine.Tick();
            if (_apQuarTable != null) ApQuarRefresh(true);
            ProcRefreshSoon();
        }

        string RuleCaption { get { return Lang.S("SysWidget — правило для программы", "SysWidget — program rule"); } }

        TextBox RuleBox(string text, double width)
        {
            var tb = new TextBox();
            tb.Text = text;
            tb.Width = width;
            tb.Padding = new Thickness(6, 3, 6, 3);
            tb.FontFamily = new FontFamily(Theme.FontUi);
            tb.FontSize = Theme.Fs(10.5);
            tb.Background = Theme.B(cCard);
            tb.Foreground = Theme.B(cHi);
            tb.CaretBrush = Theme.B(cHi);
            tb.BorderBrush = Theme.B(cEdge);
            tb.BorderThickness = new Thickness(1);
            tb.VerticalContentAlignment = VerticalAlignment.Center;
            tb.HorizontalAlignment = HorizontalAlignment.Left;
            return tb;
        }

        TextBlock RuleLabel(string text)
        {
            TextBlock l = Small(10.5, cLabel);
            l.Text = text;
            l.Margin = new Thickness(0, 12, 0, 4);
            return l;
        }

        /// <summary>Диалог правила. null — отмена. Значения проверяются при нажатии «Сохранить».</summary>
        ProcRule RuleDialog(string name, ProcRule ex)
        {
            ProcRule result = null;
            int prio = ex != null ? ex.Priority : -1;
            int action = ex != null ? ex.Action : 0;

            var win = new Window();
            win.WindowStyle = WindowStyle.None;
            win.ResizeMode = ResizeMode.NoResize;
            win.SizeToContent = SizeToContent.WidthAndHeight;
            win.ShowInTaskbar = false;
            win.MinWidth = 500;
            win.MaxWidth = 620;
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
            var cap = new TextBlock { Text = RuleCaption, FontSize = Theme.Fs(11), FontWeight = FontWeights.SemiBold, Foreground = Theme.B(Theme.TextHi),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 14, 0) };
            head.Children.Add(cap);
            root.Children.Add(head);

            var body = new StackPanel { Margin = new Thickness(18, 4, 18, 0) };

            body.Children.Add(RuleLabel(Lang.S("Программа (имя файла)", "Program (file name)")));
            TextBox nameBox = RuleBox(name, 280);
            body.Children.Add(nameBox);

            body.Children.Add(RuleLabel(Lang.S("Приоритет: выставляется каждому запущенному экземпляру", "Priority: applied to every running instance")));
            var prioRow = new WrapPanel();
            var prioChips = new List<Border>();
            var prioTexts = new List<TextBlock>();
            int[] prioVals = { -1, 0, 1, 2, 3, 4 };
            string[] prioNames = { Lang.S("Не менять", "Keep"), ProcRule.PriorityName(0), ProcRule.PriorityName(1), ProcRule.PriorityName(2), ProcRule.PriorityName(3), ProcRule.PriorityName(4) };
            Action markPrio = delegate { for (int i = 0; i < prioChips.Count; i++) Mark(prioChips[i], prioTexts[i], prioVals[i] == prio); };
            for (int i = 0; i < prioVals.Length; i++)
            {
                int v = prioVals[i];
                TextBlock tt;
                Border c = Chip(prioNames[i], delegate { prio = v; markPrio(); }, out tt);
                c.Margin = new Thickness(0, 0, 6, 4);
                prioChips.Add(c); prioTexts.Add(tt);
                prioRow.Children.Add(c);
            }
            markPrio();
            body.Children.Add(prioRow);

            body.Children.Add(RuleLabel(Lang.S("Лимиты нагрузки (0 — не проверять)", "Load limits (0 — do not check)")));
            var limRow = new WrapPanel();
            TextBox cpuBox = RuleBox(ex != null && ex.CpuLimit > 0 ? ex.CpuLimit.ToString("0", CultureInfo.InvariantCulture) : "0", 60);
            TextBox secBox = RuleBox(ex != null ? ex.OverSec.ToString(CultureInfo.InvariantCulture) : "30", 60);
            TextBox memBox = RuleBox(ex != null && ex.MemLimitMB > 0 ? ex.MemLimitMB.ToString("0", CultureInfo.InvariantCulture) : "0", 80);
            Action<string, FrameworkElement> addLim = delegate(string lab, FrameworkElement box)
            {
                TextBlock l = Small(10.5, cMid);
                l.Text = lab;
                l.VerticalAlignment = VerticalAlignment.Center;
                l.Margin = new Thickness(0, 0, 6, 0);
                limRow.Children.Add(l);
                box.Margin = new Thickness(0, 0, 14, 4);
                limRow.Children.Add(box);
            };
            addLim(Lang.S("ЦП больше, %", "CPU above, %"), cpuBox);
            addLim(Lang.S("дольше, с", "for, s"), secBox);
            addLim(Lang.S("ОЗУ больше, МБ", "RAM above, MB"), memBox);
            body.Children.Add(limRow);

            body.Children.Add(RuleLabel(Lang.S("Что делать при превышении", "What to do when a limit is exceeded")));
            var actRow = new WrapPanel();
            var actChips = new List<Border>();
            var actTexts = new List<TextBlock>();
            Action markAct = delegate { for (int i = 0; i < actChips.Count; i++) Mark(actChips[i], actTexts[i], action == i); };
            for (int i = 0; i < 3; i++)
            {
                int v = i;
                TextBlock tt;
                Border c = Chip(ProcRule.ActionName(i), delegate { action = v; markAct(); }, out tt);
                c.Margin = new Thickness(0, 0, 6, 4);
                actChips.Add(c); actTexts.Add(tt);
                actRow.Children.Add(c);
            }
            markAct();
            body.Children.Add(actRow);

            TextBlock error = Small(10.5, Theme.WarnColor);
            error.Margin = new Thickness(0, 10, 0, 0);
            error.TextWrapping = TextWrapping.Wrap;
            body.Children.Add(error);
            root.Children.Add(body);

            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(18, 10, 18, 16) };
            Action save = delegate
            {
                double cpu, mem; int sec;
                if (!TryNum(cpuBox.Text, out cpu) || cpu < 0 || cpu > 100) { error.Text = Lang.S("Лимит ЦП — число от 0 до 100.", "The CPU limit is a number from 0 to 100."); return; }
                if (!int.TryParse(secBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out sec) || sec < 5 || sec > 86400) { error.Text = Lang.S("«Дольше, с» — число секунд от 5 до 86400.", "“For, s” is a number of seconds from 5 to 86400."); return; }
                if (!TryNum(memBox.Text, out mem) || mem < 0) { error.Text = Lang.S("Лимит ОЗУ — число мегабайт (0 — не проверять).", "The RAM limit is a number of megabytes (0 — do not check)."); return; }
                if (nameBox.Text.Trim().Length == 0) { error.Text = Lang.S("Укажите имя программы, например chrome.exe.", "Enter a program name, for example chrome.exe."); return; }
                var r = new ProcRule();
                r.Name = nameBox.Text.Trim();
                r.Priority = prio;
                r.CpuLimit = cpu;
                r.OverSec = sec;
                r.MemLimitMB = mem;
                r.Action = action;
                result = r;
                win.Close();
            };
            Action<string, bool, Action> addBtn = delegate(string label, bool primary, Action click)
            {
                var t = new TextBlock { Text = label, FontSize = Theme.Fs(10.5), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                t.Foreground = Theme.B(primary ? Theme.Bg : Theme.TextHi);
                var b = new Border { Child = t, MinWidth = 96, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(8, 0, 0, 0),
                    CornerRadius = new CornerRadius(Theme.RadiusPill), BorderThickness = new Thickness(1), Cursor = Cursors.Hand };
                b.BorderBrush = Theme.B(primary ? Theme.Accent : Theme.Stroke);
                b.Background = primary ? Theme.B(Theme.Accent) : Theme.B(Theme.Surface);
                b.MouseEnter += delegate { b.Background = primary ? Theme.B(Theme.Accent) : Theme.B(Theme.SurfaceHover); b.Opacity = primary ? 0.9 : 1; };
                b.MouseLeave += delegate { b.Background = primary ? Theme.B(Theme.Accent) : Theme.B(Theme.Surface); b.Opacity = 1; };
                b.MouseLeftButtonUp += delegate { click(); };
                row.Children.Add(b);
            };
            addBtn(Lang.S("Отмена", "Cancel"), false, delegate { win.Close(); });
            addBtn(Lang.S("Сохранить", "Save"), true, save);
            root.Children.Add(row);

            frame.Child = root;
            win.Content = frame;
            win.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) win.Close();
                else if (e.Key == Key.Enter) { save(); e.Handled = true; }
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
            win.Loaded += delegate { win.Activate(); if (nameBox.Text.Length == 0) nameBox.Focus(); };
            win.ShowDialog();
            return result;
        }

        static bool TryNum(string s, out double v)
        {
            s = (s ?? "").Trim().Replace(',', '.');
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        }
    }
}
