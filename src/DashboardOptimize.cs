// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SysWidget
{
    /// <summary>
    /// Вкладка «Разгон»: оценка состояния ПК для скорости («Еле дышит» … «Летит»), список того,
    /// что мешает, и действия: «Ускорить ПК» (безопасный проход — кэши, память, план питания),
    /// точечные исправления по строке, управление заметными процессами и отчёт «было → стало».
    /// Сами измерения и оценка — в Optimizer.cs; здесь только окно и подтверждения.
    /// </summary>
    public sealed partial class Dashboard
    {
        const int TabOptimize = 19;

        FrameworkElement _optHost;
        TableHost _optTableHost;
        TableGrid _optTable;
        TextBlock _optScoreText, _optGradeText, _optLive, _optStatus, _optHint, _optEmpty;
        WrapPanel _optHogsPanel;
        OptSnapshot _optSnap;
        string _optLastReport = "";
        bool _optScanning, _optBusy, _optCols, _optBoostAfterScan;
        int _optGen;

        static readonly CultureInfo OptInv = CultureInfo.CurrentCulture;

        FrameworkElement BuildOptimizeView()
        {
            _optCols = false;
            _optScanning = false;
            _optBusy = false;
            _optBoostAfterScan = false;
            _optGen++;
            var host = new Grid();
            host.Visibility = Visibility.Collapsed;
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // верхняя строка: оценка, кнопки
            var top = new StackPanel();
            top.Margin = new Thickness(14, 8, 14, 2);

            var hdr = new WrapPanel();
            _optScoreText = Small(23, cAccent);
            _optScoreText.FontWeight = FontWeights.SemiBold;
            _optScoreText.VerticalAlignment = VerticalAlignment.Center;
            _optScoreText.Margin = new Thickness(0, 0, 10, 4);
            _optScoreText.Text = "— / 100";
            hdr.Children.Add(_optScoreText);

            _optGradeText = Small(14, cHi);
            _optGradeText.FontWeight = FontWeights.SemiBold;
            _optGradeText.VerticalAlignment = VerticalAlignment.Center;
            _optGradeText.Margin = new Thickness(0, 0, 16, 4);
            hdr.Children.Add(_optGradeText);

            TextBlock bt;
            Border boost = PillBtn(Lang.S("Ускорить ПК", "Boost PC"), delegate { OptBoost(); }, out bt);
            bt.FontWeight = FontWeights.SemiBold;
            bt.Foreground = Theme.B(cAccent);
            boost.ToolTip = Theme.Tip(Lang.S("Безопасный проход: очистить кэши и мусор, освободить память, включить план высокой производительности. Автозагрузка и программы не трогаются.",
                "Safe pass: clean caches and junk, free memory, switch to high performance. Startup and apps are not touched."));
            hdr.Children.Add(boost);
            hdr.Children.Add(PillBtn(Lang.S("Исправить выбранное", "Fix selected"), delegate { OptFixSelected(); }, out bt));
            hdr.Children.Add(PillBtn(Lang.S("Обновить", "Refresh"), delegate { OptScan(false); }, out bt));
            hdr.Children.Add(PillBtn(Lang.S("Отчёт", "Report"), delegate { OptShowReport(); }, out bt));
            top.Children.Add(hdr);

            _optLive = Small(10.5, cMid);
            _optLive.TextWrapping = TextWrapping.Wrap;
            _optLive.Margin = new Thickness(2, 0, 0, 4);
            top.Children.Add(_optLive);
            Grid.SetRow(top, 0);
            host.Children.Add(top);

            // «Сейчас грузит»: чипы процессов, по нажатию — меню действий
            var hogBox = new StackPanel();
            hogBox.Margin = new Thickness(14, 4, 14, 2);
            var hogLine = new WrapPanel();
            TextBlock hl = Small(10.5, cLabel);
            hl.Text = Lang.S("Сейчас грузит:", "Running now:");
            hl.VerticalAlignment = VerticalAlignment.Center;
            hl.Margin = new Thickness(0, 0, 8, 4);
            hogLine.Children.Add(hl);
            _optHogsPanel = new WrapPanel();
            hogLine.Children.Add(_optHogsPanel);
            hogBox.Children.Add(hogLine);
            TextBlock hh = Small(9.5, cMid);
            hh.Text = Lang.S("нажмите на программу: приостановить, возобновить или завершить", "click a program: suspend, resume or end it");
            hh.Margin = new Thickness(0, 0, 0, 2);
            hogBox.Children.Add(hh);
            Grid.SetRow(hogBox, 1);
            host.Children.Add(hogBox);

            // таблица проблем
            _optTableHost = new TableHost();
            _optTable = _optTableHost.Table;
            _optTableHost.Margin = new Thickness(14, 2, 10, 0);
            _optTable.KeyOf = delegate(object o) { return ((OptFinding)o).Id; };
            _optTable.SelectionChanged += delegate { OptUpdateStatus(); };
            _optTable.RowActivated += delegate(object o) { OptFix(o as OptFinding); };

            _optEmpty = Small(12, cAccent);
            _optEmpty.HorizontalAlignment = HorizontalAlignment.Center;
            _optEmpty.VerticalAlignment = VerticalAlignment.Top;
            _optEmpty.Margin = new Thickness(0, 60, 0, 0);
            _optEmpty.TextAlignment = TextAlignment.Center;
            _optEmpty.TextWrapping = TextWrapping.Wrap;
            _optEmpty.MaxWidth = 560;
            _optEmpty.IsHitTestVisible = false;
            _optEmpty.Visibility = Visibility.Collapsed;
            var area = new Grid();
            area.Children.Add(_optTableHost);
            area.Children.Add(_optEmpty);
            Grid.SetRow(area, 2);
            host.Children.Add(area);

            host.Children.Add(MakeStatusRow(3, out _optStatus, out _optHint));
            return host;
        }

        // ------------------------------------------------------------ активация и живая строка

        void OptimizeActivate(bool on)
        {
            if (!on) return;
            if (_win == null || !_win.IsVisible) return;
            if (_optSnap == null || (DateTime.Now - _optSnap.At).TotalSeconds > 30) OptScan(true);
            else { OptFill(); if (_w.LastStats != null) OptLiveText(_w.LastStats); }
        }

        void OptimizeLiveTick(SysStats s)
        {
            if (_optLive == null || s == null) return;
            OptLiveText(s);
            if (_optSnap != null && !_optBusy && !_optScanning && (DateTime.Now - _optSnap.At).TotalSeconds > 120)
                OptScan(true);
        }

        void OptLiveText(SysStats s)
        {
            if (_optLive == null) return;
            var sb = new StringBuilder();
            sb.Append(Lang.S("Сейчас: ", "Now: "));
            if (s != null)
            {
                sb.Append(Lang.S("ЦП ", "CPU ")).Append(s.Cpu.ToString("0", OptInv)).Append("% · ")
                  .Append(Lang.S("ОЗУ ", "RAM ")).Append(s.RamPct.ToString("0", OptInv)).Append("%");
            }
            OptSnapshot snap = _optSnap;
            if (snap != null)
            {
                OptMetrics m = snap.Metrics;
                if (m.SysTotalBytes > 0)
                {
                    double fp = m.SysFreeBytes * 100.0 / m.SysTotalBytes;
                    sb.Append(" · C: ").Append(DiskCleaner.Size(m.SysFreeBytes)).Append(Lang.S(" свободно (", " free (")).Append(fp.ToString("0", OptInv)).Append("%)");
                }
                if (m.PowerName.Length > 0)
                    sb.Append(" · ").Append(Lang.S("план: ", "plan: ")).Append(m.PowerName);
                if (m.JunkBytes > 0)
                    sb.Append(" · ").Append(Lang.S("мусор: ", "junk: ")).Append(DiskCleaner.Size(m.JunkBytes));
            }
            SetText(_optLive, sb.ToString());
        }

        // ------------------------------------------------------------ сканирование

        void OptScan(bool quiet)
        {
            if (_optScanning || _optBusy) return;
            _optScanning = true;
            int gen = ++_optGen;
            OptUpdateStatus();
            SysStats st = _w != null ? _w.LastStats : null;
            ThreadPool.QueueUserWorkItem(delegate
            {
                OptSnapshot snap = null;
                try { snap = Optimizer.Scan(st); }
                catch (Exception ex) { ErrorLog.Write("optimizer scan", ex); }
                var win = _win;
                if (win == null) return;
                try
                {
                    win.Dispatcher.BeginInvoke((Action)delegate
                    {
                        if (gen != _optGen) return;
                        _optScanning = false;
                        if (_win == null) return;
                        if (snap != null)
                        {
                            _optSnap = snap;
                            OptFill();
                            if (_optBoostAfterScan) { _optBoostAfterScan = false; OptBoost(); }
                        }
                        else
                        {
                            _optBoostAfterScan = false;
                            OptUpdateStatus();
                        }
                    });
                }
                catch { }
            });
        }

        // ------------------------------------------------------------ заполнение таблицы

        GridColumn[] OptColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Баллы", "Points"), Width = 64, Min = 40, Right = true,
                    Text = delegate(object o) { return "-" + ((OptFinding)o).Penalty.ToString(OptInv); },
                    Color = delegate(object o) { OptFinding f = (OptFinding)o; return f.Severity >= 2 ? Theme.WarnColor : f.Severity == 1 ? Theme.BattMidColor : Theme.TextMid; },
                    Compare = delegate(object a, object b) { return ((OptFinding)b).Penalty.CompareTo(((OptFinding)a).Penalty); } },
                new GridColumn { Title = Lang.S("Что мешает", "What is wrong"), Width = 250, Min = 80,
                    Text = delegate(object o) { return ((OptFinding)o).Title; },
                    Color = delegate(object o) { OptFinding f = (OptFinding)o; return f.Severity >= 2 ? Theme.WarnColor : Theme.TextHi; } },
                new GridColumn { Title = Lang.S("Подробности", "Details"), Width = 520, Min = 120, Flex = true,
                    Text = delegate(object o) { return ((OptFinding)o).Detail; } },
                new GridColumn { Title = Lang.S("Как исправить", "How to fix"), Width = 220, Min = 60,
                    Text = delegate(object o) { OptFinding f = (OptFinding)o; return f.FixLabel.Length > 0 ? f.FixLabel : "—"; },
                    Color = delegate(object o) { OptFinding f = (OptFinding)o; return f.FixLabel.Length > 0 ? Theme.Accent : Theme.TextMid; } }
            };
        }

        OptFinding OptSelected() { return _optTable == null ? null : _optTable.Selected as OptFinding; }

        void OptFill()
        {
            if (_optTable == null) return;
            if (!_optCols) { _optTable.SetColumns(OptColumns(), 0, true); _optCols = true; }
            OptSnapshot snap = _optSnap;
            if (snap == null) { OptUpdateStatus(); return; }
            var items = new List<object>();
            foreach (OptFinding f in snap.Findings) items.Add(f);
            _optTable.SetItems(items);

            string col = snap.GradeKey == "fast" ? Theme.BarGood : snap.GradeKey == "good" ? Theme.OkColor : snap.GradeKey == "slow" ? Theme.BattMidColor : Theme.WarnColor;
            SetText(_optScoreText, snap.Score + " / 100");
            _optScoreText.Foreground = Theme.B(col);
            SetText(_optGradeText, Optimizer.GradeTitle(snap.GradeKey).ToUpper(CultureInfo.CurrentUICulture));
            _optGradeText.Foreground = Theme.B(col);
            _optEmpty.Visibility = snap.Findings.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (snap.Findings.Count == 0)
                SetText(_optEmpty, Lang.S("Проблем не найдено — ПК летит!", "No problems found — the PC flies!"));
            OptUpdateHogs(snap);
            OptUpdateStatus();
            if (_w != null && _w.LastStats != null) OptLiveText(_w.LastStats);
        }

        void OptUpdateStatus()
        {
            if (_optStatus == null) return;
            if (_optBusy) { SetText(_optStatus, Lang.S("Выполняю…", "Working…")); return; }
            if (_optScanning) { SetText(_optStatus, Lang.S("Сканирую ПК…", "Scanning the PC…")); return; }
            OptSnapshot snap = _optSnap;
            if (snap == null)
            {
                SetText(_optStatus, Lang.S("Нет данных — нажмите «Обновить»", "No data — press Refresh"));
                SetText(_optHint, "");
                return;
            }
            // Оценка и звание уже наверху крупно — в строке состояния только то, чего там нет.
            string st = snap.Findings.Count == 0
                ? Lang.S("Проблем не найдено", "No problems found")
                : Lang.S("Проблем: ", "Problems: ") + snap.Findings.Count;
            if (snap.Potential > 0) st += Lang.S(" · можно вернуть +", " · can regain +") + snap.Potential + Lang.S(" баллов", " points");
            SetText(_optStatus, st);
            SetText(_optHint, Lang.S("Двойной клик по строке — исправить. «Ускорить ПК» чистит кэши, освобождает память и включает план высокой производительности.",
                "Double-click a row to fix it. “Boost PC” cleans caches, frees memory and switches to high performance."));
        }

        void OptUpdateHogs(OptSnapshot snap)
        {
            if (_optHogsPanel == null) return;
            _optHogsPanel.Children.Clear();
            List<OptHog> hogs = snap != null ? snap.Hogs : null;
            if (hogs == null || hogs.Count == 0)
            {
                TextBlock none = Small(10.5, cMid);
                none.Text = snap == null ? "…" : Lang.S("ничего заметного", "nothing notable");
                none.Margin = new Thickness(0, 0, 0, 4);
                _optHogsPanel.Children.Add(none);
                return;
            }
            foreach (OptHog h0 in hogs)
            {
                OptHog h = h0;
                TextBlock t = Small(10.5, cLabel);
                t.Text = h.Name + "  " + h.Cpu.ToString("0", OptInv) + Lang.S("% ЦП · ", "% CPU · ")
                    + (h.RamMb >= 1024 ? (h.RamMb / 1024.0).ToString("0.0", OptInv) + Lang.S(" ГБ", " GB") : h.RamMb.ToString("0", OptInv) + Lang.S(" МБ", " MB"));
                t.VerticalAlignment = VerticalAlignment.Center;
                t.Padding = new Thickness(0, 0, 2, 0);
                Border b = new Border();
                b.Child = t;
                b.CornerRadius = new CornerRadius(Theme.RadiusPill);
                b.Padding = new Thickness(Theme.PillPadX, 3, Theme.PillPadX, 3);
                b.Margin = new Thickness(0, 0, 6, 4);
                b.BorderThickness = new Thickness(1);
                b.BorderBrush = Theme.B(cEdge);
                b.Background = Theme.B(Theme.StrokeSoft);
                b.Cursor = Cursors.Hand;
                b.ToolTip = Theme.Tip(Lang.S("Нажмите: приостановить, возобновить или завершить", "Click: suspend, resume or end it"));
                b.MouseEnter += delegate { b.Background = Theme.B(Theme.BtnHover); t.Foreground = Theme.B(cHi); };
                b.MouseLeave += delegate { b.Background = Theme.B(Theme.StrokeSoft); t.Foreground = Theme.B(cLabel); };
                b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; OptHogMenu(h, b); };
                _optHogsPanel.Children.Add(b);
            }
        }

        // ------------------------------------------------------------ меню процесса

        void OptHogMenu(OptHog h, UIElement target)
        {
            if (h == null) return;
            ContextMenu m = DarkMenu.Create();
            m.Items.Add(MenuEntry(Lang.S("Приостановить", "Suspend"), delegate { OptHogAct(h, "suspend"); }));
            m.Items.Add(MenuEntry(Lang.S("Возобновить", "Resume"), delegate { OptHogAct(h, "resume"); }));
            m.Items.Add(new Separator());
            m.Items.Add(MenuEntry(Lang.S("Завершить процесс", "End process"), delegate { OptHogAct(h, "kill"); }));
            m.PlacementTarget = target;
            m.Placement = PlacementMode.Bottom;
            m.IsOpen = true;
        }

        void OptHogAct(OptHog h, string act)
        {
            if (h == null || _optBusy) return;
            if (!ProcessPanel.CanClose(h.Name) || SecurityProcs.IsProtected(h.Name)) return;
            string cap = Lang.S("Разгон", "Tune-up");
            if (act == "kill")
            {
                string q = Lang.S("Завершить «", "End “") + h.Name + Lang.S("»", "”") + (h.Pids.Count > 1 ? Lang.S(" (процессов: ", " (processes: ") + h.Pids.Count + ")" : "")
                    + Lang.S("?\n\nНесохранённые данные программы могут потеряться.", "?\n\nUnsaved data in the program may be lost.");
                if (DarkDialog.Show(_win, q, cap, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            }
            int failed = act == "kill" ? SysActions.KillPids(h.Pids) : SysActions.SuspendPids(h.Pids, act == "suspend");
            string msg;
            if (failed > 0)
                msg = (act == "kill" ? Lang.S("Не удалось завершить: ", "Could not end: ") : Lang.S("Не удалось выполнить действие: ", "Action failed: ")) + failed;
            else if (act == "kill") msg = Lang.S("Завершён процесс: ", "Process ended: ") + h.Name;
            else if (act == "suspend") msg = Lang.S("Приостановлен процесс: ", "Process suspended: ") + h.Name;
            else msg = Lang.S("Возобновлён процесс: ", "Process resumed: ") + h.Name;
            if (failed == 0)
            {
                string keyName = h.Name.ToLowerInvariant();
                if (keyName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) keyName = keyName.Substring(0, keyName.Length - 4);
                ActionLog.Add(0, msg, act == "kill" ? "kill|" + keyName : act == "suspend" ? "suspend|" + keyName : "");
            }
            if (_w != null) _w.NotifyUser(msg);
            OptScan(false);
        }

        // ------------------------------------------------------------ точечные исправления

        void OptFixSelected()
        {
            OptFinding f = OptSelected();
            if (f == null)
            {
                DarkDialog.Show(_win, Lang.S("Выберите строку в списке.", "Select a row in the list."), Lang.S("Разгон", "Tune-up"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            OptFix(f);
        }

        void OptFix(OptFinding f)
        {
            if (f == null) return;
            if (_optBusy || _optScanning) return;
            switch (f.Fix)
            {
                case "power": OptDoPower(); break;
                case "clean": OptDoClean(false); break;
                case "recycle": OptDoClean(true); break;
                case "trim": OptDoTrim(); break;
                case "startup": OptDoStartup(); break;
                case "diag_clean": SetTab(9); DxSetMode(13); break;
                case "open_hangs": SetTab(TabWatchdog); break;
                default:
                    DarkDialog.Show(_win, Lang.S("Для этого пункта нет отдельной кнопки: посмотрите подробности и подсказку в строке.", "This item has no separate button: see the details in the row."),
                        Lang.S("Разгон", "Tune-up"), MessageBoxButton.OK, MessageBoxImage.Information);
                    break;
            }
        }

        void OptDoClean(bool recycle)
        {
            OptSnapshot before = _optSnap;
            if (before == null) { OptScan(true); return; }
            long bytes = recycle ? before.Metrics.RecycleBytes : before.Metrics.JunkBytes;
            if (bytes <= 0) { if (_w != null) _w.NotifyUser(Lang.S("Чистить нечего", "Nothing to clean")); OptScan(false); return; }
            string cap = Lang.S("Разгон", "Tune-up");
            string q = recycle
                ? Lang.S("Очистить корзину (", "Empty the Recycle Bin (") + DiskCleaner.Size(bytes) + Lang.S(") безвозвратно?", ") permanently?")
                : Lang.S("Очистить кэши и мусор (", "Clean caches and junk (") + DiskCleaner.Size(bytes) + Lang.S(")?\n\nУдаляется только то, что Windows и программы создают заново; «Загрузки», пароли и куки не затрагиваются.",
                    ")?\n\nOnly what Windows and apps recreate on their own is deleted; Downloads, passwords and cookies are untouched.");
            if (DarkDialog.Show(_win, q, cap, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            _optBusy = true;
            OptUpdateStatus();
            var actions = new List<string>();
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    DiskCleaner.Result res = recycle ? DiskCleaner.CleanRecycle() : DiskCleaner.CleanSafe();
                    string line = (recycle ? Lang.S("Очищена корзина: ", "Recycle Bin emptied: ") : Lang.S("Очищены кэши и мусор: ", "Caches and junk cleaned: "))
                        + DiskCleaner.Size(res.Freed) + Lang.S(" (файлов: ", " (files: ") + res.Deleted
                        + (res.Skipped > 0 ? Lang.S(", пропущено занятых: ", ", in use skipped: ") + res.Skipped : "") + ")";
                    actions.Add(line);
                    ActionLog.Add(0, Lang.S("Разгон: ", "Tune-up: ") + line);
                }
                catch (Exception ex) { ErrorLog.Write("optimizer clean", ex); actions.Add(Lang.S("Очистка не удалась: ", "Cleanup failed: ") + ex.Message); }
                OptComplete(before, actions, null, false);
            });
        }

        void OptDoPower()
        {
            OptSnapshot before = _optSnap;
            if (before == null) { OptScan(true); return; }
            Guid prev; string prevName, newName;
            string err = Optimizer.EnableHighPerformance(out prev, out prevName, out newName);
            if (err.Length > 0)
            {
                DarkDialog.Show(_win, Lang.S("Не удалось переключить план питания: ", "Could not switch the power plan: ") + err,
                    Lang.S("Разгон", "Tune-up"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var actions = new List<string>();
            string line = Lang.S("План питания: «", "Power plan: “") + prevName + "» → «" + newName + "»";
            if (prev != Guid.Empty)
                ChangeLog.Record("power", Lang.S("Разгон: план питания ", "Tune-up: power plan ") + newName,
                    Lang.S("Вернуть план питания ", "Restore power plan ") + prevName, prev.ToString(), "");
            actions.Add(line);
            ActionLog.Add(0, Lang.S("Разгон: ", "Tune-up: ") + line);
            _optBusy = true;
            OptUpdateStatus();
            ThreadPool.QueueUserWorkItem(delegate { OptComplete(before, actions, line, false); });
        }

        void OptDoTrim()
        {
            OptSnapshot before = _optSnap;
            if (before == null) { OptScan(true); return; }
            _optBusy = true;
            OptUpdateStatus();
            var actions = new List<string>();
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool needed; long moved; int procs;
                bool ok = Optimizer.TrimAndWait(_w != null ? _w.Metrics : null, 12000, out needed, out moved, out procs);
                string line;
                if (!ok) line = Lang.S("Освобождение памяти не запустилось (уже идёт сброс)", "Memory trim did not start (a trim is already running)");
                else if (!needed) line = Lang.S("Памяти и так достаточно — сброс не понадобился", "Memory is fine — no trim needed");
                else if (procs == 0) line = Lang.S("Простаивающих фоновых программ для сброса нет", "No idle background programs to trim");
                else line = Lang.S("Освобождено ", "Freed ") + DiskCleaner.Size(moved) + Lang.S(" у фоновых программ: ", " from background programs: ") + procs;
                actions.Add(line);
                ActionLog.Add(0, Lang.S("Разгон: ", "Tune-up: ") + line);
                OptComplete(before, actions, line, false);
            });
        }

        void OptDoStartup()
        {
            OptSnapshot before = _optSnap;
            if (before == null) { OptScan(true); return; }
            var recs = new List<StartupItem>();
            foreach (StartupItem it in before.StartupRecs) if (it != null && it.Enabled && it.CanToggle) recs.Add(it);
            if (recs.Count == 0)
            {
                DarkDialog.Show(_win, Lang.S("Личных записей автозагрузки для отключения нет — откройте вкладку «Загрузка → Автозагрузка» для полного списка.",
                    "There are no personal startup entries to disable — open “Startup → Startup” for the full list."),
                    Lang.S("Разгон", "Tune-up"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var sb = new StringBuilder();
            int shown = 0;
            foreach (StartupItem it in recs)
            {
                if (shown >= 14) break;
                sb.AppendLine("  • " + it.Name + (it.Impact >= 3 ? Lang.S("  (работает, тяжёлая)", "  (running, heavy)") : it.Impact == 2 ? Lang.S("  (работает)", "  (running)") : ""));
                shown++;
            }
            if (recs.Count > shown) sb.AppendLine(Lang.S("  … и ещё ", "  … and ") + (recs.Count - shown));
            string q = Lang.S("Отключить записей автозагрузки: ", "Disable startup entries: ") + recs.Count + "?\n\n" + sb
                + Lang.S("\nОни перестанут запускаться при входе в Windows. Вернуть можно в «Автозагрузке» или в «Точки и откат → Откат».",
                    "\nThey will stop starting at Windows sign-in. You can bring them back in “Startup” or “Checkpoints & undo → Undo”.");
            if (DarkDialog.Show(_win, q, Lang.S("Разгон", "Tune-up"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            _optBusy = true;
            OptUpdateStatus();
            var actions = new List<string>();
            ThreadPool.QueueUserWorkItem(delegate
            {
                int done = 0, failed = 0; string err = "";
                try { err = Optimizer.DisableStartupEntries(recs, out done, out failed); }
                catch (Exception ex) { ErrorLog.Write("optimizer startup disable", ex); err = ex.Message; }
                string line = Lang.S("Отключено записей автозагрузки: ", "Startup entries disabled: ") + done
                    + (failed > 0 ? Lang.S(", не удалось: ", ", failed: ") + failed + (err.Length > 0 ? " (" + err + ")" : "") : "");
                actions.Add(line);
                OptComplete(before, actions, null, false);
            });
        }

        // ------------------------------------------------------------ «Ускорить ПК» (безопасный проход)

        void OptBoost()
        {
            if (_optBusy || _optScanning)
            {
                if (_optScanning && _optSnap == null) _optBoostAfterScan = true;
                return;
            }
            OptSnapshot snap = _optSnap;
            if (snap == null) { _optBoostAfterScan = true; OptScan(true); return; }
            OptMetrics m = snap.Metrics;
            bool doClean = m.JunkBytes > 0;
            bool doPower = m.OnAc && m.PowerWarn;
            bool doTrim = true;
            if (!doClean && !doPower && !doTrim)
            {
                DarkDialog.Show(_win, Lang.S("ПК уже в порядке — безопасных действий не осталось.", "The PC is already fine — no safe actions left."),
                    Lang.S("Разгон", "Tune-up"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var q = new StringBuilder();
            q.AppendLine(Lang.S("Ускорить ПК? Будут выполнены безопасные действия:", "Boost the PC? These safe actions will run:"));
            if (doClean)
                q.AppendLine("  • " + Lang.S("Очистить кэши и мусор (", "Clean caches and junk (") + DiskCleaner.Size(m.JunkBytes)
                    + (m.JunkFiles > 0 ? Lang.S(", файлов: ", ", files: ") + m.JunkFiles : "") + ")");
            if (doPower)
                q.AppendLine("  • " + Lang.S("Включить план высокой производительности (сейчас «", "Switch to high performance (now “") + m.PowerName + "»: " + m.PowerHint + ")");
            if (doTrim)
                q.AppendLine("  • " + Lang.S("Освободить память: сбросить неиспользуемые фоновые программы", "Free memory: trim idle background programs"));
            q.AppendLine();
            q.AppendLine(Lang.S("«Загрузки», пароли и куки не трогаются; автозагрузка и программы — отдельными кнопками в списке. Всё можно вернуть: план питания — в «Откате».",
                "Downloads, passwords and cookies are untouched; startup and apps are handled by separate buttons. Everything can be undone: the power plan in “Undo”."));
            if (DarkDialog.Show(_win, q.ToString(), Lang.S("Разгон", "Tune-up"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

            _optBusy = true;
            OptUpdateStatus();
            OptSnapshot before = snap;
            var actions = new List<string>();
            ThreadPool.QueueUserWorkItem(delegate
            {
                if (doClean)
                {
                    try
                    {
                        DiskCleaner.Result res = DiskCleaner.CleanSafe();
                        string line = Lang.S("Очищены кэши и мусор: ", "Caches and junk cleaned: ") + DiskCleaner.Size(res.Freed)
                            + Lang.S(" (файлов: ", " (files: ") + res.Deleted + (res.Skipped > 0 ? Lang.S(", пропущено занятых: ", ", in use skipped: ") + res.Skipped : "") + ")";
                        actions.Add(line);
                        ActionLog.Add(0, Lang.S("Разгон: ", "Tune-up: ") + line);
                    }
                    catch (Exception ex) { ErrorLog.Write("optimizer boost clean", ex); actions.Add(Lang.S("Очистка не удалась: ", "Cleanup failed: ") + ex.Message); }
                }
                if (doPower)
                {
                    Guid prev; string prevName, newName;
                    string err = Optimizer.EnableHighPerformance(out prev, out prevName, out newName);
                    if (err.Length == 0)
                    {
                        string line = Lang.S("План питания: «", "Power plan: “") + prevName + "» → «" + newName + "»";
                        if (prev != Guid.Empty)
                            ChangeLog.Record("power", Lang.S("Разгон: план питания ", "Tune-up: power plan ") + newName,
                                Lang.S("Вернуть план питания ", "Restore power plan ") + prevName, prev.ToString(), "");
                        actions.Add(line);
                        ActionLog.Add(0, Lang.S("Разгон: ", "Tune-up: ") + line);
                    }
                    else actions.Add(Lang.S("План питания не переключён: ", "Power plan not switched: ") + err);
                }
                if (doTrim)
                {
                    bool needed; long moved; int procs;
                    bool ok = Optimizer.TrimAndWait(_w != null ? _w.Metrics : null, 12000, out needed, out moved, out procs);
                    string line;
                    if (!ok) line = Lang.S("Освобождение памяти не запустилось (уже идёт сброс)", "Memory trim did not start (a trim is already running)");
                    else if (!needed) line = Lang.S("Памяти и так достаточно — сброс не понадобился", "Memory is fine — no trim needed");
                    else if (procs == 0) line = Lang.S("Простаивающих фоновых программ для сброса нет", "No idle background programs to trim");
                    else line = Lang.S("Освобождено ", "Freed ") + DiskCleaner.Size(moved) + Lang.S(" у фоновых программ: ", " from background programs: ") + procs;
                    actions.Add(line);
                    ActionLog.Add(0, Lang.S("Разгон: ", "Tune-up: ") + line);
                }
                OptComplete(before, actions, null, true);
            });
        }

        // ------------------------------------------------------------ завершение действия и отчёт

        /// <summary>Вызывается из фонового потока: пересканировать ПК, сохранить отчёт и обновить окно.</summary>
        void OptComplete(OptSnapshot before, List<string> actions, string notify, bool showReport)
        {
            OptSnapshot after = null;
            try { after = Optimizer.Scan(_w != null ? _w.LastStats : null); }
            catch (Exception ex) { ErrorLog.Write("optimizer rescan", ex); }
            string report = "";
            try
            {
                report = Optimizer.BuildReport(before, after, actions);
                AtomicFile.WriteAllText(AppPaths.File_("optimizer-last.txt"), report);
            }
            catch (Exception ex) { ErrorLog.Write("optimizer report", ex); }
            var win = _win;
            if (win == null) return;
            try
            {
                win.Dispatcher.BeginInvoke((Action)delegate
                {
                    _optBusy = false;
                    if (_win == null) return;
                    if (after != null) _optSnap = after;
                    if (report.Length > 0) _optLastReport = report;
                    OptFill();
                    string msg = notify;
                    if (msg == null && after != null && before != null)
                        msg = Lang.S("Разгон: оценка ", "Tune-up: score ") + before.Score + " → " + after.Score + "/100 (" + Optimizer.GradeTitle(after.GradeKey) + ")";
                    if (msg != null && _w != null) { try { _w.NotifyUser(msg); } catch { } }
                    if (showReport && _optLastReport.Length > 0) OptShowReport();
                });
            }
            catch { }
        }

        void OptShowReport()
        {
            if (_optLastReport.Length == 0)
            {
                try { string f = AppPaths.File_("optimizer-last.txt"); if (File.Exists(f)) _optLastReport = File.ReadAllText(f, Encoding.UTF8); }
                catch { }
            }
            if (_optLastReport.Length == 0)
            {
                DarkDialog.Show(_win, Lang.S("Отчёта ещё нет — нажмите «Ускорить ПК» или исправьте что-нибудь в списке.", "No report yet — press “Boost PC” or fix something in the list."),
                    Lang.S("Разгон", "Tune-up"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            ReportWindow.Show(_win, Lang.S("Отчёт об оптимизации", "Optimization report"), _optLastReport, "optimizer-last.txt");
        }
    }
}
