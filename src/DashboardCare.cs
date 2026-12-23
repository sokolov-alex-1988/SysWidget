// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SysWidget
{
    /// <summary>
    /// Вкладки групп «Действия» и «Диагностика»: «Регламент обслуживания», «Точки и откат» (чекпоинты,
    /// наблюдение за установкой и системой, откат), «Питание» (отчёт по батарее ноутбука).
    /// Рядом, в своих группах: «Зависания» — в «Процессах», «Веб-панель» — в «Сети».
    /// </summary>
    public sealed partial class Dashboard
    {
        const int TabMaint = 13, TabCheck = 14, TabEnergy = 16, TabWatchdog = 17, TabWeb = 18;

        // --- обслуживание
        sealed class MaintRow
        {
            public MaintTask Task;
            public string State = "", Title = "", Every = "", Last = "", Desc = "";
        }
        FrameworkElement _maintHost;
        TableHost _maintTableHost;
        TableGrid _maintTable;
        TextBlock _maintStatus, _maintHint, _maintSummary;
        bool _maintCols;

        // --- точки, снимки и откат
        sealed class CheckRow
        {
            public object Tag;
            public string A = "", B = "", C = "", D = "";
            public int Change;
        }
        FrameworkElement _checkHost;
        TableHost _checkTableHost;
        TableGrid _checkTable;
        TextBlock _checkStatus, _checkHint, _checkEmpty;
        WrapPanel _checkBar;
        readonly List<Border> _checkModeChips = new List<Border>();
        readonly List<TextBlock> _checkModeTexts = new List<TextBlock>();
        DispatcherTimer _checkTimer;
        int _checkColsMode = -1;
        int _checkMode;                     // 0 — точки, 1 — различия точки, 2 — изменения системы, 3 — наблюдение за установкой, 4 — откат
        CheckpointInfo _checkDiffCp;
        List<CpDiff> _checkDiffs = new List<CpDiff>();
        TextBlock _checkInstAutoText;
        bool _checkInstWasBusy;
        string _checkInstNote = "";

        // --- изменения системы (режим «Изменения системы» вкладки «Точки и откат»)
        bool _syschHooked;

        // --- питание
        FrameworkElement _energyHost;
        TableHost _enTableHost;
        TableGrid _enTable;
        TextBlock _enSummary, _enStatus, _enHint, _enAutoText;
        bool _enCols;
        string _enKey = "";
        DateTime _enBuilt = DateTime.MinValue;

        // --- наблюдение за изменениями
        FrameworkElement _wdHost;
        TableHost _wdTableHost;
        TableGrid _wdTable;
        TextBlock _wdStatus, _wdHint, _wdAutoText, _wdFsQuietText, _wdFsGameText;
        bool _wdCols;
        string _wdKey = "";

        // --- веб-панель
        FrameworkElement _webHost;
        TextBlock _webStatus, _webUrl, _webHint, _webAutoText;
        DateTime _webBuilt = DateTime.MinValue;

        // ============================================================ обслуживание

        FrameworkElement BuildMaintView()
        {
            _maintCols = false;     // таблица новая и без столбцов: иначе после повторного открытия окна список не рисуется
            var host = new Grid();
            host.Visibility = Visibility.Collapsed;
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var top = new WrapPanel();
            top.Margin = new Thickness(14, 8, 14, 4);
            _maintSummary = Small(11, cAccent);
            _maintSummary.FontWeight = FontWeights.SemiBold;
            _maintSummary.VerticalAlignment = VerticalAlignment.Center;
            _maintSummary.Margin = new Thickness(0, 0, 12, 4);
            top.Children.Add(_maintSummary);
            TextBlock t;
            top.Children.Add(PillBtn(Lang.S("Выполнить сейчас", "Run now"), delegate { MaintRunSelected(); }, out t));
            top.Children.Add(PillBtn(Lang.S("Отметить сделанным", "Mark done"), delegate { MaintDoneSelected(); }, out t));
            top.Children.Add(PillBtn(Lang.S("Отложить на 7 дней", "Snooze 7 days"), delegate { MaintSnoozeSelected(); }, out t));
            top.Children.Add(PillBtn(Lang.S("Сводка за сутки", "Daily brief"), delegate { MaintBrief(); }, out t));
            top.Children.Add(PillBtn(Lang.S("Дайджест за неделю", "Weekly digest"), delegate { MaintDigest(); }, out t));
            top.Children.Add(PillBtn(Lang.S("Обновить", "Refresh"), delegate { MaintRefresh(); }, out t));
            Grid.SetRow(top, 0);
            host.Children.Add(top);

            _maintTableHost = new TableHost();
            _maintTable = _maintTableHost.Table;
            _maintTableHost.Margin = new Thickness(14, 2, 10, 0);
            Grid.SetRow(_maintTableHost, 1);
            host.Children.Add(_maintTableHost);

            var note = Small(10, cMid);
            note.Margin = new Thickness(14, 2, 14, 2);
            note.TextWrapping = TextWrapping.Wrap;
            note.Text = Lang.S("Виджет помнит, когда что делалось, и напоминает (не чаще раза в сутки) о просроченных пунктах. «Выполнить сейчас» запускает действие: очистку, чекпоинт, переход к проверке SMART или обновлениям. «Сводка за сутки» — короткий отчёт за последние 24 часа, «Дайджест за неделю» — отчёт за 7 дней.",
                "The widget remembers when each task was done and reminds you (at most once a day) about overdue ones. “Run now” performs the action: cleanup, checkpoint, opening the SMART check or updates. “Daily brief” is a short report for the last 24 hours, “Weekly digest” covers 7 days.");
            Grid.SetRow(note, 2);
            host.Children.Add(note);

            host.Children.Add(MakeStatusRow(3, out _maintStatus, out _maintHint));
            return host;
        }

        GridColumn[] MaintColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Статус", "Status"), Width = 90, Min = 50,
                    Text = delegate(object o) { return ((MaintRow)o).State; },
                    Color = delegate(object o) { return ((MaintRow)o).Task != null && MaintenanceStore.IsDue(((MaintRow)o).Task, DateTime.Now) ? Theme.WarnColor : Theme.BarGood; },
                    Compare = delegate(object a, object b) { return string.Compare(((MaintRow)a).State, ((MaintRow)b).State, StringComparison.CurrentCulture); } },
                new GridColumn { Title = Lang.S("Пункт", "Task"), Width = 300, Min = 140, Flex = true,
                    Text = delegate(object o) { return ((MaintRow)o).Title; },
                    Color = delegate(object o) { return Theme.TextHi; } },
                new GridColumn { Title = Lang.S("Как часто", "Every"), Width = 100, Min = 60,
                    Text = delegate(object o) { return ((MaintRow)o).Every; } },
                new GridColumn { Title = Lang.S("Последний раз", "Last time"), Width = 130, Min = 70,
                    Text = delegate(object o) { return ((MaintRow)o).Last; },
                    Compare = delegate(object a, object b) { return ((MaintRow)a).Task.Last.CompareTo(((MaintRow)b).Task.Last); } },
                new GridColumn { Title = Lang.S("Что делать", "What it is"), Width = 420, Min = 150, Flex = true,
                    Text = delegate(object o) { return ((MaintRow)o).Desc; },
                    Color = delegate(object o) { return Theme.TextMid; } }
            };
        }

        void MaintActivate(bool on)
        {
            if (!on) return;
            if (_win == null || !_win.IsVisible) return;
            MaintRefresh();
        }

        void MaintRefresh()
        {
            if (_maintTable == null || _win == null) return;
            if (!_maintCols) { _maintTable.SetColumns(MaintColumns(), 0, true); _maintCols = true; }
            DateTime now = DateTime.Now;
            var items = new List<object>();
            int due = 0;
            foreach (MaintTask t in MaintenanceStore.All())
            {
                bool d = MaintenanceStore.IsDue(t, now);
                if (d) due++;
                string last;
                if (t.Id == "reboot") last = Lang.S("не важно", "n/a");
                else if (t.Last == DateTime.MinValue) last = Lang.S("никогда", "never");
                else
                {
                    int days = (int)(now.Date - t.Last.Date).TotalDays;
                    last = days <= 0 ? Lang.S("сегодня", "today") : days == 1 ? Lang.S("вчера", "yesterday") : days + Lang.S(" дн. назад", " days ago");
                }
                items.Add(new MaintRow
                {
                    Task = t, State = d ? Lang.S("пора", "due") : Lang.S("в порядке", "ok"),
                    Title = MaintenanceStore.Title(t.Id), Every = Lang.S("раз в ", "every ") + MaintenanceStore.EveryOf(t.Id) + Lang.S(" дн.", " d"),
                    Last = last, Desc = MaintenanceStore.Desc(t.Id)
                });
            }
            _maintTable.KeyOf = delegate(object o) { return ((MaintRow)o).Task.Id; };
            _maintTable.SetItems(items);
            SetText(_maintSummary, Lang.S("ПК ", "PC ") + MaintenanceStore.Summary() + (due > 0 ? Lang.S(" · пора выполнить: ", " · due: ") + due : ""));
            SetText(_maintStatus, Lang.S("Пунктов: ", "Tasks: ") + items.Count + Lang.S(" · пора: ", " · due: ") + due);
            SetText(_maintHint, Lang.S("Выберите пункт и нажмите «Выполнить сейчас» или «Отметить сделанным»; напоминание приходит один раз в сутки", "Select a task and press “Run now” or “Mark done”; the reminder comes once a day"));
        }

        MaintRow MaintSelected() { return _maintTable == null ? null : _maintTable.Selected as MaintRow; }

        void MaintDigest()
        {
            try
            {
                Digest.BuildAndSave();
                Process.Start("notepad.exe", "\"" + Digest.ReportPath + "\"");
            }
            catch (Exception ex) { ErrorLog.Write("maint digest", ex); }
        }

        void MaintDoneSelected()
        {
            MaintRow r = MaintSelected();
            if (r == null) { DarkDialog.Show(_win, Lang.S("Выберите пункт в списке.", "Select a task in the list."), Lang.S("Регламент обслуживания", "Maintenance"), MessageBoxButton.OK, MessageBoxImage.Information); return; }
            MaintenanceStore.MarkDone(r.Task.Id);
            MaintRefresh();
        }

        void MaintSnoozeSelected()
        {
            MaintRow r = MaintSelected();
            if (r == null) { DarkDialog.Show(_win, Lang.S("Выберите пункт в списке.", "Select a task in the list."), Lang.S("Регламент обслуживания", "Maintenance"), MessageBoxButton.OK, MessageBoxImage.Information); return; }
            MaintenanceStore.Snooze(r.Task.Id, 7);
            MaintRefresh();
        }

        void MaintRunSelected()
        {
            MaintRow r = MaintSelected();
            if (r == null) { DarkDialog.Show(_win, Lang.S("Выберите пункт в списке.", "Select a task in the list."), Lang.S("Регламент обслуживания", "Maintenance"), MessageBoxButton.OK, MessageBoxImage.Information); return; }
            MaintRun(r.Task.Id);
        }

        void MaintRun(string id)
        {
            if (id == "cleanup")
            {
                DarkDialog.Show(_win, Lang.S("Начинаю очистку кэшей и мусора (стандартный набор без корзины и загрузок). Результат появится уведомлением.", "Starting cleanup of caches and junk (the standard set without recycle bin and downloads). The result will appear as a notification."), Lang.S("Регламент обслуживания", "Maintenance"), MessageBoxButton.OK, MessageBoxImage.Information);
                ThreadPool.QueueUserWorkItem(delegate
                {
                    long freed = 0; int deleted = 0;
                    try { DiskCleaner.Result res = DiskCleaner.CleanSafe(); freed = res.Freed; deleted = res.Deleted; }
                    catch (Exception ex) { ErrorLog.Write("maint cleanup", ex); }
                    try
                    {
                        if (_win != null) _win.Dispatcher.BeginInvoke((Action)delegate
                        {
                            MaintenanceStore.MarkDone("cleanup");
                            if (_win != null) _w.NotifyUser(Lang.S("Регламент: очистка — удалено ", "Schedule: cleanup — deleted ") + deleted + Lang.S(", освобождено ", ", freed ") + DiskCleaner.Size(freed));
                            MaintRefresh();
                        });
                    }
                    catch { }
                });
            }
            else if (id == "smart")
            {
                MaintenanceStore.MarkDone("smart");
                SetTab(9);
                DxSetMode(9);
            }
            else if (id == "updates")
            {
                MaintenanceStore.MarkDone("updates");
                SetTab(9);
                DxSetMode(12);
            }
            else if (id == "checkpoint")
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        CheckpointInfo ci = CheckpointStore.Take(Lang.S("Регламент: плановая точка", "Schedule: routine checkpoint"), false);
                        MaintenanceStore.MarkDone("checkpoint");
                        if (_win != null) _win.Dispatcher.BeginInvoke((Action)delegate
                        {
                            if (_win != null) _w.NotifyUser(Lang.S("Чекпоинт создан: записей ", "Checkpoint taken: entries ") + ci.Count);
                            MaintRefresh();
                            if (_tab == TabCheck) CheckRefresh();
                        });
                    }
                    catch (Exception ex) { ErrorLog.Write("maint checkpoint", ex); }
                });
            }
            else if (id == "backup")
            {
                try
                {
                    var psi = new ProcessStartInfo("SystemPropertiesProtection.exe");
                    psi.UseShellExecute = true;
                    Process.Start(psi);
                    DarkDialog.Show(_win, Lang.S("Открыто «Защита системы» Windows: создайте точку восстановления или сделайте копию важных файлов. После этого нажмите «Отметить сделанным».", "Windows System Protection is open: create a restore point or back up important files. Then press “Mark done”."), Lang.S("Регламент обслуживания", "Maintenance"), MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex) { ErrorLog.Write("maint backup", ex); DarkDialog.Show(_win, ex.Message, Lang.S("Регламент обслуживания", "Maintenance"), MessageBoxButton.OK, MessageBoxImage.Warning); }
            }
            else if (id == "reboot")
            {
                if (DarkDialog.Show(_win, Lang.S("Перезагрузить компьютер сейчас? Несохранённые данные будут потеряны.", "Restart the computer now? Unsaved data will be lost."), Lang.S("Регламент обслуживания", "Maintenance"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
                try
                {
                    var psi = new ProcessStartInfo("shutdown.exe", "/r /t 5 /c \"SysWidget: плановая перезагрузка\"");
                    psi.CreateNoWindow = true;
                    psi.UseShellExecute = false;
                    Process.Start(psi);
                }
                catch (Exception ex) { ErrorLog.Write("maint reboot", ex); DarkDialog.Show(_win, ex.Message, Lang.S("Регламент обслуживания", "Maintenance"), MessageBoxButton.OK, MessageBoxImage.Warning); }
            }
        }

        // ============================================================ точки, снимки и откат

        FrameworkElement BuildCheckView()
        {
            _checkModeChips.Clear();
            _checkModeTexts.Clear();
            _checkColsMode = -1;
            _checkMode = 0;
            _checkDiffCp = null;
            _checkDiffs = new List<CpDiff>();
            _checkInstNote = "";
            _checkInstWasBusy = false;

            var host = new Grid();
            host.Visibility = Visibility.Collapsed;
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var mbar = new WrapPanel();
            mbar.Margin = new Thickness(14, 8, 14, 2);
            string[] modeNames = { Lang.S("Точки", "Checkpoints"), Lang.S("Изменения системы", "System changes"), Lang.S("Наблюдение за установкой", "Install watch"), Lang.S("Откат", "Undo") };
            int[] modeIds = { 0, 2, 3, 4 };
            for (int i = 0; i < modeNames.Length; i++)
            {
                int mi = modeIds[i];
                TextBlock mt;
                Border mc = Chip(modeNames[i], delegate { CheckSetMode(mi); }, out mt);
                mc.Margin = new Thickness(0, 0, 6, 4);
                _checkModeChips.Add(mc); _checkModeTexts.Add(mt);
                mbar.Children.Add(mc);
            }
            Grid.SetRow(mbar, 0);
            host.Children.Add(mbar);

            _checkBar = new WrapPanel();
            _checkBar.Margin = new Thickness(14, 2, 14, 4);
            Grid.SetRow(_checkBar, 1);
            host.Children.Add(_checkBar);

            _checkTableHost = new TableHost();
            _checkTable = _checkTableHost.Table;
            _checkTableHost.Margin = new Thickness(14, 2, 10, 0);
            _checkTable.RowActivated += delegate(object o)
            {
                CheckRow r = o as CheckRow;
                if (r == null) return;
                CheckpointInfo ci = r.Tag as CheckpointInfo;
                if (ci != null) { CheckCompare(ci); return; }
                ChangeEntry ce = r.Tag as ChangeEntry;
                if (ce != null && _checkMode == 4) CheckUndoEntry(ce);
            };
            _checkEmpty = Small(11, cMid);
            _checkEmpty.HorizontalAlignment = HorizontalAlignment.Center;
            _checkEmpty.VerticalAlignment = VerticalAlignment.Top;
            _checkEmpty.Margin = new Thickness(0, 70, 0, 0);
            _checkEmpty.TextAlignment = TextAlignment.Center;
            _checkEmpty.TextWrapping = TextWrapping.Wrap;
            _checkEmpty.MaxWidth = 560;
            _checkEmpty.IsHitTestVisible = false;
            _checkEmpty.Visibility = Visibility.Collapsed;
            var area = new Grid();
            area.Children.Add(_checkTableHost);
            area.Children.Add(_checkEmpty);
            Grid.SetRow(area, 2);
            host.Children.Add(area);

            host.Children.Add(MakeStatusRow(3, out _checkStatus, out _checkHint));

            _checkHost = host;
            CheckMarkModes();
            CheckRebuildBar();
            return host;
        }

        void CheckMarkModes()
        {
            int chipForMode = _checkMode == 0 || _checkMode == 1 ? 0 : _checkMode == 2 ? 1 : _checkMode == 3 ? 2 : _checkMode == 4 ? 3 : -1;
            for (int i = 0; i < _checkModeChips.Count; i++) Mark(_checkModeChips[i], _checkModeTexts[i], i == chipForMode);
        }

        void CheckSetMode(int mode)
        {
            if (mode < 0 || mode > 4) return;
            if (mode == 0) { _checkDiffCp = null; _checkDiffs = new List<CpDiff>(); }
            _checkMode = mode;
            CheckMarkModes();
            CheckRebuildBar();
            if (mode == 2) HookSysCh();
            CheckRefresh();
        }

        void HookSysCh()
        {
            if (_syschHooked) return;
            _syschHooked = true;
            SystemWatch.Changed += delegate
            {
                try
                {
                    if (_win != null) _win.Dispatcher.BeginInvoke((Action)delegate { if (_tab == TabCheck && _checkMode == 2) CheckRefresh(); });
                }
                catch { }
            };
        }

        void CheckRebuildBar()
        {
            if (_checkBar == null) return;
            _checkBar.Children.Clear();
            TextBlock t;
            if (_checkMode == 1)
            {
                _checkBar.Children.Add(PillBtn(Lang.S("Откатить выбранное", "Restore selected"), delegate { CheckRestoreSelected(false); }, out t));
                _checkBar.Children.Add(PillBtn(Lang.S("Откатить всё (безопасное)", "Restore all (safe)"), delegate { CheckRestoreSelected(true); }, out t));
                _checkBar.Children.Add(PillBtn(Lang.S("К списку", "Back to list"), delegate { _checkMode = 0; _checkDiffCp = null; _checkDiffs = new List<CpDiff>(); CheckMarkModes(); CheckRebuildBar(); CheckRefresh(); }, out t));
                _checkBar.Children.Add(PillBtn(Lang.S("Обновить", "Refresh"), delegate { CheckRefresh(); }, out t));
            }
            else if (_checkMode == 0)
            {
                _checkBar.Children.Add(PillBtn(Lang.S("Создать чекпоинт", "Take checkpoint"), delegate { CheckTake(); }, out t));
                _checkBar.Children.Add(PillBtn(Lang.S("Сравнить с текущим", "Compare with now"), delegate { CheckCompareSelected(); }, out t));
                _checkBar.Children.Add(PillBtn(Lang.S("Удалить точку", "Delete checkpoint"), delegate { CheckDeleteSelected(); }, out t));
                _checkBar.Children.Add(PillBtn(Lang.S("Обновить", "Refresh"), delegate { CheckRefresh(); }, out t));
            }
            else if (_checkMode == 2)
            {
                _checkBar.Children.Add(PillBtn(Lang.S("После обновления Windows", "After Windows update"), delegate { SysChUpdateReport(); }, out t));
                _checkBar.Children.Add(PillBtn(Lang.S("Проверить сейчас", "Check now"), delegate { SystemWatch.Run(true); SetText(_checkHint, Lang.S("Проверяю службы, автозагрузку, задачи, брандмауэр и драйверы…", "Checking services, startup, tasks, firewall and drivers…")); }, out t));
                _checkBar.Children.Add(PillBtn(Lang.S("Оставить", "Keep"), delegate { SysChKeep(); }, out t));
                _checkBar.Children.Add(PillBtn(Lang.S("Отключить", "Disable"), delegate { SysChDisable(); }, out t));
                _checkBar.Children.Add(PillBtn(Lang.S("В карантин", "Quarantine"), delegate { SysChQuarantine(); }, out t));
                _checkBar.Children.Add(PillBtn(Lang.S("Сбросить базу", "Reset baseline"), delegate
                {
                    if (DarkDialog.Show(_win, Lang.S("Сбросить базовую линию? Следующая проверка запомнит текущее состояние как исходное и не будет считать его новым.", "Reset the baseline? The next check will remember the current state as the initial one and will not treat it as new."), Lang.S("Наблюдение за изменениями", "Change monitor"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                    SystemWatch.ResetBaseline();
                    SystemWatch.Run(true);
                    CheckRefresh();
                }, out t));
                _checkBar.Children.Add(PillBtn(Lang.S("Обновить", "Refresh"), delegate { CheckRefresh(); }, out t));
                _checkBar.Children.Add(PillBtn(Lang.S("Найти в интернете", "Search the web"), delegate { SysChWebSearch(); }, out t));
            }
            else if (_checkMode == 3)
            {
                _checkBar.Children.Add(PillBtn(Lang.S("Снимок до установки", "Snapshot before install"), delegate { CheckInstBefore(); }, out t));
                _checkBar.Children.Add(PillBtn(Lang.S("Запустить установщик…", "Run installer…"), delegate { CheckInstRun(); }, out t));
                _checkBar.Children.Add(PillBtn(Lang.S("Сравнить и показать", "Compare and show"), delegate { CheckInstCompare(); }, out t));
                _checkBar.Children.Add(PillBtn(Lang.S("Отключить выбранное", "Disable selected"), delegate { CheckInstDisable(); }, out t));
                _checkBar.Children.Add(PillBtn(Lang.S("Авто-снимок: вкл", "Auto snapshot: on"), delegate { CheckInstAutoToggle(); }, out _checkInstAutoText));
                CheckInstAutoText();
            }
            else if (_checkMode == 4)
            {
                _checkBar.Children.Add(PillBtn(Lang.S("Вернуть выбранное", "Undo selected"), delegate { CheckUndoSelected(); }, out t));
                _checkBar.Children.Add(PillBtn(Lang.S("Откатить сессию", "Undo session"), delegate { CheckUndoSession(); }, out t));
                _checkBar.Children.Add(PillBtn(Lang.S("Обновить", "Refresh"), delegate { CheckRefresh(); }, out t));
            }
        }

        GridColumn[] CheckColumnsFor(int mode)
        {
            if (mode == 2)
                return new GridColumn[]
                {
                    new GridColumn { Title = Lang.S("Время", "Time"), Width = 110, Min = 60, Text = delegate(object o) { SysChange c = (SysChange)o; return c.Time.ToString("dd.MM HH:mm", CultureInfo.CurrentCulture); },
                        Compare = delegate(object a, object b) { return ((SysChange)a).Time.CompareTo(((SysChange)b).Time); } },
                    new GridColumn { Title = Lang.S("Вид", "Kind"), Width = 110, Min = 60, Text = delegate(object o) { return ((SysChange)o).Kind; },
                        Color = delegate(object o) { return Theme.Accent; } },
                    new GridColumn { Title = Lang.S("Что появилось", "What appeared"), Width = 300, Min = 120, Flex = true, Text = delegate(object o) { return ((SysChange)o).Name; },
                        Color = delegate(object o) { return Theme.TextHi; } },
                    new GridColumn { Title = Lang.S("Подробности", "Details"), Width = 460, Min = 140, Flex = true, Text = delegate(object o) { return ((SysChange)o).Detail; },
                        Color = delegate(object o) { return Theme.TextMid; } },
                    new GridColumn { Title = Lang.S("Статус", "Status"), Width = 100, Min = 60, Text = delegate(object o) { return ((SysChange)o).Handled ? Lang.S("оставлено", "kept") : Lang.S("новое", "new"); },
                        Color = delegate(object o) { return ((SysChange)o).Handled ? Theme.TextMid : Theme.WarnColor; } }
                };
            if (mode == 3)
                return new GridColumn[]
                {
                    new GridColumn { Title = Lang.S("Состояние", "Status"), Width = 120, Min = 60, Text = delegate(object o) { return ((CheckRow)o).A; }, Color = delegate(object o) { return Theme.OkColor; } },
                    new GridColumn { Title = Lang.S("Вид", "Kind"), Width = 120, Min = 50, Text = delegate(object o) { return ((CheckRow)o).B; } },
                    new GridColumn { Title = Lang.S("Название", "Name"), Width = 320, Min = 100, Text = delegate(object o) { return ((CheckRow)o).C; }, Color = delegate(object o) { return Theme.TextHi; } },
                    new GridColumn { Title = Lang.S("Подробности", "Details"), Width = 600, Min = 120, Flex = true, Text = delegate(object o) { return ((CheckRow)o).D; } }
                };
            if (mode == 4)
                return new GridColumn[]
                {
                    new GridColumn { Title = Lang.S("Время", "Time"), Width = 130, Min = 60, Text = delegate(object o) { return ((CheckRow)o).A; } },
                    new GridColumn { Title = Lang.S("Что сделано", "Change"), Width = 420, Min = 120, Flex = true, Text = delegate(object o) { return ((CheckRow)o).B; },
                        Color = delegate(object o) { ChangeEntry e = ((CheckRow)o).Tag as ChangeEntry; return e != null && e.Undone ? Theme.TextMid : Theme.TextHi; } },
                    new GridColumn { Title = Lang.S("Как вернуть", "Undo"), Width = 320, Min = 100, Text = delegate(object o) { return ((CheckRow)o).C; },
                        Color = delegate(object o) { ChangeEntry e = ((CheckRow)o).Tag as ChangeEntry; return e != null && e.Undone ? Theme.TextMid : Theme.Accent; } },
                    new GridColumn { Title = Lang.S("Сессия", "Session"), Width = 90, Min = 50, Text = delegate(object o) { return ((CheckRow)o).D; } }
                };
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Что", "Kind"), Width = 120, Min = 70, Text = delegate(object o) { return ((CheckRow)o).A; },
                    Color = delegate(object o) { CheckRow r = (CheckRow)o; return r.Change == 2 ? Theme.WarnColor : r.Change == 1 ? Theme.Accent : Theme.TextMid; } },
                new GridColumn { Title = Lang.S("Точка / запись", "Checkpoint / entry"), Width = 340, Min = 150, Flex = true, Text = delegate(object o) { return ((CheckRow)o).B; },
                    Color = delegate(object o) { return Theme.TextHi; } },
                new GridColumn { Title = Lang.S("Было", "Before"), Width = 220, Min = 80, Text = delegate(object o) { return ((CheckRow)o).C; } },
                new GridColumn { Title = Lang.S("Стало / записей", "After / entries"), Width = 360, Min = 100, Flex = true, Text = delegate(object o) { return ((CheckRow)o).D; },
                    Color = delegate(object o) { return Theme.TextMid; } }
            };
        }

        void CheckActivate(bool on)
        {
            if (on)
            {
                if (_win == null || !_win.IsVisible) return;
                if (_checkTimer == null)
                {
                    _checkTimer = new DispatcherTimer();
                    _checkTimer.Interval = TimeSpan.FromSeconds(1);
                    _checkTimer.Tick += delegate
                    {
                        if (_checkMode == 2)
                        {
                            if (SystemWatch.Busy && DateTime.Now.Second % 3 == 0) CheckRefresh();
                            return;
                        }
                        if (_checkMode != 3) return;
                        bool busy = InstallWatch.Busy;
                        string note = InstallWatch.Note ?? "";
                        if (busy != _checkInstWasBusy || note != _checkInstNote)
                        {
                            _checkInstWasBusy = busy; _checkInstNote = note;
                            CheckRefresh();
                        }
                    };
                }
                if (!_checkTimer.IsEnabled) _checkTimer.Start();
                if (_checkMode == 2) HookSysCh();
                CheckRefresh();
            }
            else if (_checkTimer != null) _checkTimer.Stop();
        }

        void CheckRefresh()
        {
            if (_checkTable == null || _win == null) return;
            int mode = _checkMode;
            if (_checkColsMode != mode)
            {
                _checkTable.SetColumns(CheckColumnsFor(mode), 0, true);
                _checkColsMode = mode;
            }
            var items = new List<object>();
            string status = "", hint = "", empty = "";
            if (mode == 1)
            {
                foreach (CpDiff d in _checkDiffs)
                {
                    string kind = d.Change == 1 ? Lang.S("новое", "new") : d.Change == 2 ? Lang.S("исчезло", "gone") : Lang.S("изменено", "changed");
                    items.Add(new CheckRow
                    {
                        Tag = d, Change = d.Change,
                        A = kind + " · " + CheckpointStore.TypeTitle(d.Type),
                        B = d.Name, C = d.Before, D = d.After
                    });
                }
                _checkTable.KeyOf = delegate(object o) { CpDiff d = ((CheckRow)o).Tag as CpDiff; return d == null ? "" : d.Type + "|" + d.Key + "|" + d.Change; };
                status = (_checkDiffCp != null ? Lang.S("Точка «", "Checkpoint “") + _checkDiffCp.Name + Lang.S("»: ", "”: ") : "") + Lang.S("различий с текущим состоянием: ", "differences from now: ") + _checkDiffs.Count;
                hint = Lang.S("Выберите строку и «Откатить выбранное». Откатываются тип запуска служб, автозагрузка, задачи и план питания; каждое изменение попадает в «Откат»",
                    "Select a row and press “Restore selected”. Service startup types, startup items, tasks and the power plan are restored; every change goes to Undo");
                if (_checkDiffs.Count == 0) empty = Lang.S("Различий с текущим состоянием нет — точка совпадает с ПК.", "No differences from the current state — the checkpoint matches the PC.");
            }
            else if (mode == 2)
            {
                List<SysChange> evs = SystemWatch.Events();
                foreach (SysChange c in evs) items.Add(c);
                _checkTable.KeyOf = delegate(object o) { return ((SysChange)o).Id; };
                int active = 0;
                foreach (SysChange c in evs) if (!c.Handled) active++;
                status = Lang.S("Новых: ", "New: ") + active + Lang.S(" · всего в журнале: ", " · total in log: ") + evs.Count + " · " + SystemWatch.BaselineText()
                    + (SystemWatch.LastCheck > DateTime.MinValue ? Lang.S(" · проверка: ", " · checked: ") + SystemWatch.LastCheck.ToString("HH:mm", CultureInfo.CurrentCulture) : "");
                hint = Lang.S("Наблюдение за изменениями сверяет службы, автозагрузку, задачи, правила брандмауэра и драйверы раз в 10 минут; выберите строку и «Оставить», «Отключить» или «В карантин». «После обновления Windows» сравнит чекпоинт до обновления с состоянием после и покажет сбои следующих 48 часов.",
                    "The change monitor compares services, startup, tasks, firewall rules and drivers every 10 minutes; select a row and choose Keep, Disable or Quarantine. “After Windows update” compares the checkpoint before an update with the state after and shows failures in the next 48 hours.");
                if (evs.Count == 0) empty = Lang.S("Новых системных изменений нет.", "No new system changes.");
            }
            else if (mode == 3)
            {
                List<PcRow> rows = InstallWatch.Rows();
                foreach (PcRow r in rows)
                    items.Add(new CheckRow { Tag = r.Count, A = r.Kind, B = r.Module, C = r.Name, D = r.Detail });
                _checkTable.KeyOf = delegate(object o) { CheckRow c = (CheckRow)o; return Convert.ToString(c.Tag, CultureInfo.InvariantCulture) + "|" + c.C; };
                status = InstallWatch.Note ?? "";
                hint = Lang.S("«Снимок до установки» → установка → «Сравнить и показать»: новые службы, автозагрузка, задачи, программы, правила брандмауэра, точки восстановления, папки данных и соединения новых процессов; лишнее отключается кнопкой «Отключить выбранное»",
                    "“Snapshot before install” → install → “Compare and show”: new services, startup items, tasks, programs, firewall rules, restore points, data folders and new process connections; unwanted ones are disabled with “Disable selected”");
                if (items.Count == 0)
                    empty = InstallWatch.Busy
                        ? Lang.S("Идёт сбор данных…", "Collecting data…")
                        : InstallWatch.Before == null
                        ? Lang.S("Нажмите «Снимок до установки»: виджет запомнит службы, автозагрузку, задачи, программы, правила брандмауэра, точки восстановления и папки данных. Затем запустите установщик (или просто запустите его — при включённом «Авто-снимке» виджет сам снимет состояние «до» и сравнит после завершения) — здесь появится всё новое.", "Press “Snapshot before install”: the widget remembers services, startup items, tasks, programs, firewall rules, restore points and data folders. Then run the installer (or just start it — with “Auto snapshot” on, the widget takes the before state and compares after it finishes) — everything new appears here.")
                        : InstallWatch.AfterAt == DateTime.MinValue
                        ? Lang.S("Снимок до установки сделан. Запустите установщик и нажмите «Сравнить и показать».", "The before snapshot is taken. Run the installer and press “Compare and show”.")
                        : Lang.S("Новых служб, записей автозагрузки, задач, программ, правил брандмауэра, точек восстановления, папок и соединений не появилось.", "No new services, startup entries, tasks, programs, firewall rules, restore points, folders or connections appeared.");
            }
            else if (mode == 4)
            {
                List<ChangeEntry> all = ChangeLog.All();
                foreach (ChangeEntry e in all)
                    items.Add(new CheckRow
                    {
                        Tag = e, A = FmtTime(e.Time),
                        B = e.Text + (e.Undone ? Lang.S("  (откачено)", "  (reverted)") : ""),
                        C = e.UndoText,
                        D = e.ThisSession ? Lang.S("эта", "this") : e.Time.ToString("dd.MM", CultureInfo.CurrentCulture)
                    });
                _checkTable.KeyOf = delegate(object o) { ChangeEntry e = ((CheckRow)o).Tag as ChangeEntry; return e == null ? "" : e.Time.Ticks + "|" + e.Kind + "|" + e.Text; };
                status = Lang.S("Изменений: ", "Changes: ") + all.Count;
                hint = Lang.S("Двойной клик — вернуть как было; «Вернуть выбранное» — один пункт, «Откатить сессию» — все изменения этого запуска", "Double-click to revert; “Undo selected” reverts one item, “Undo session” reverts all changes of this run");
                if (all.Count == 0)
                    empty = Lang.S("Обратимых изменений пока нет. Сюда попадают остановленные службы, отключённая автозагрузка и задачи, правила, карантин, план питания и действия с Android — любое можно вернуть как было.",
                        "No reversible changes yet. Stopped services, disabled startup items and tasks, rules, quarantine, power plan and Android actions appear here — any can be reverted.");
            }
            else
            {
                List<CheckpointInfo> all = CheckpointStore.All();
                foreach (CheckpointInfo ci in all)
                    items.Add(new CheckRow
                    {
                        Tag = ci, A = ci.Time.ToString("dd.MM HH:mm", CultureInfo.CurrentCulture),
                        B = ci.Name.Length > 0 ? ci.Name : Lang.S("Без имени", "Unnamed"),
                        C = ci.Count.ToString(CultureInfo.InvariantCulture) + Lang.S(" записей", " entries"),
                        D = ci.Auto ? Lang.S("автоматически", "automatic") : Lang.S("вручную", "manual")
                    });
                _checkTable.KeyOf = delegate(object o) { CheckpointInfo ci = ((CheckRow)o).Tag as CheckpointInfo; return ci == null ? "" : ci.File; };
                status = all.Count == 0 ? Lang.S("Чекпоинтов ещё нет", "No checkpoints yet") : Lang.S("Чекпоинтов: ", "Checkpoints: ") + all.Count;
                hint = Lang.S("Чекпоинт хранит службы, автозагрузку, задачи, правила процессов, карантин, план питания и установленные программы; двойной клик — сравнить с текущим состоянием",
                    "A checkpoint stores services, startup, tasks, process rules, quarantine, power plan and installed programs; double-click to compare with the current state");
                if (all.Count == 0) empty = Lang.S("Точек ещё нет. Нажмите «Создать чекпоинт» или дождитесь автоматической точки перед изменениями.", "No checkpoints yet. Press “Take checkpoint” or wait for an automatic one before changes.");
            }
            _checkTable.SetItems(items);
            SetText(_checkStatus, status);
            SetText(_checkHint, hint);
            if (items.Count == 0 && empty.Length > 0) { SetText(_checkEmpty, empty); _checkEmpty.Visibility = Visibility.Visible; }
            else _checkEmpty.Visibility = Visibility.Collapsed;
        }

        // ------------------------------------------------------------ наблюдение за установкой

        string CheckCaption { get { return Lang.S("Точки и откат", "Checkpoints & undo"); } }

        void CheckInstAutoText()
        {
            if (_checkInstAutoText == null) return;
            bool on = InstallWatch.AutoEnabled;
            _checkInstAutoText.Text = on ? Lang.S("Авто-снимок: вкл", "Auto snapshot: on") : Lang.S("Авто-снимок: выкл", "Auto snapshot: off");
            _checkInstAutoText.Foreground = Theme.B(on ? Theme.BarGood : Theme.TextMid);
        }

        void CheckInstAutoToggle()
        {
            InstallWatch.SetAutoEnabled(!InstallWatch.AutoEnabled);
            CheckInstAutoText();
            InstallWatch.Note = InstallWatch.AutoEnabled
                ? Lang.S("Авто-снимок включён: при запуске установщика (setup/install/msiexec) виджет сам снимет состояние «до» и после завершения покажет дельту в «Точках и откат».", "Auto snapshot is on: when an installer (setup/install/msiexec) starts, the widget takes the before state itself and shows the delta in Checkpoints & undo after it finishes.")
                : Lang.S("Авто-снимок выключен: снимок делается только кнопкой.", "Auto snapshot is off: a snapshot is taken only by the button.");
            CheckRefresh();
        }

        void CheckInstDone()
        {
            Window w = _win;
            if (w == null) return;
            try
            {
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    if (_win == null) return;
                    if (_tab == TabCheck && _checkMode == 3) CheckRefresh();
                });
            }
            catch { }
        }

        void CheckInstBefore()
        {
            if (InstallWatch.Busy) return;
            InstallWatch.TakeBefore(CheckInstDone);
            CheckRefresh();
        }

        void CheckInstCompare()
        {
            if (InstallWatch.Before == null)
            {
                DarkDialog.Show(_win, Lang.S("Сначала нажмите «Снимок до установки» — запомним состояние системы, затем запустите установщик и нажмите «Сравнить и показать».",
                    "Press “Snapshot before install” first — the system state will be remembered, then run the installer and press “Compare and show”."),
                    CheckCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (InstallWatch.Busy) return;
            InstallWatch.Compare(CheckInstDone);
            CheckRefresh();
        }

        void CheckInstRun()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog();
            dlg.Title = Lang.S("Выберите установщик программы", "Choose the program installer");
            dlg.Filter = Lang.S("Установщики (*.exe;*.msi)|*.exe;*.msi|Все файлы (*.*)|*.*", "Installers (*.exe;*.msi)|*.exe;*.msi|All files (*.*)|*.*");
            if (dlg.ShowDialog(_win) != true) return;
            if (InstallWatch.Before == null)
            {
                DarkDialog.Show(_win, Lang.S("Сначала нажмите «Снимок до установки» — иначе сравнить будет не с чем.", "Press “Snapshot before install” first — otherwise there is nothing to compare with."),
                    CheckCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            try
            {
                var psi = new ProcessStartInfo(dlg.FileName);
                psi.UseShellExecute = true;
                psi.WorkingDirectory = Path.GetDirectoryName(dlg.FileName);
                Process.Start(psi);
                InstallWatch.Note = Lang.S("Установщик запущен: ", "Installer started: ") + Path.GetFileName(dlg.FileName)
                    + Lang.S(". После установки нажмите «Сравнить и показать».", ". After installation press “Compare and show”.");
            }
            catch (Exception ex)
            {
                ErrorLog.Write("installwatch run", ex);
                DarkDialog.Show(_win, ex.Message, CheckCaption, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            CheckRefresh();
        }

        void CheckInstDisable()
        {
            CheckRow row = _checkTable == null ? null : _checkTable.Selected as CheckRow;
            if (row == null)
            {
                DarkDialog.Show(_win, Lang.S("Выберите строку в таблице — что отключить.", "Select a row in the table to disable."),
                    CheckCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            int idx;
            if (!(row.Tag is int) || (idx = (int)row.Tag) < 0) return;
            WatchItem it = InstallWatch.ItemAt(idx);
            if (it == null) return;
            if (it.Type == "prog")
            {
                DarkDialog.Show(_win, it.Name + "\n\n" + Lang.S("Программы удаляются в разделе «Диагностика → Установленные программы»: выберите программу и нажмите «Удалить…».",
                    "Programs are removed in Diagnostics → Installed programs: select the program and press “Uninstall…”."),
                    CheckCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (DarkDialog.Show(_win, Lang.S("Отключить «", "Disable “") + it.Name + Lang.S("»?\n\n", "”?\n\n") + it.Detail
                + "\n\n" + Lang.S("Изменение можно вернуть в «Точки и откат → Откат».", "The change can be reverted in Checkpoints & undo → Undo."),
                CheckCaption, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

            WatchItem item = it;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err = InstallWatch.Disable(item);
                Window w = _win;
                if (w == null) return;
                try
                {
                    w.Dispatcher.BeginInvoke((Action)delegate
                    {
                        if (_win == null) return;
                        if (err.Length > 0)
                            DarkDialog.Show(_win, Lang.S("Не удалось отключить:\n\n", "Could not disable:\n\n") + err,
                                CheckCaption, MessageBoxButton.OK, MessageBoxImage.Warning);
                        else
                        {
                            InstallWatch.RemoveFromDelta(item);
                            ActionLog.Add(0, Lang.S("Наблюдение за установкой: отключено — ", "Install watch: disabled — ") + item.Name);
                            InstallWatch.Note = Lang.S("Отключено: ", "Disabled: ") + item.Name + Lang.S(". Откат — в «Точки и откат → Откат».", ". Undo is in Checkpoints & undo → Undo.");
                        }
                        if (_tab == TabCheck && _checkMode == 3) CheckRefresh();
                    });
                }
                catch { }
            });
        }

        // ------------------------------------------------------------ откат изменений

        ChangeEntry CheckSelectedChange()
        {
            CheckRow r = _checkTable == null ? null : _checkTable.Selected as CheckRow;
            return r == null ? null : r.Tag as ChangeEntry;
        }

        void CheckUndoSelected()
        {
            ChangeEntry e = CheckSelectedChange();
            if (e == null)
            {
                DarkDialog.Show(_win, Lang.S("Выберите изменение в списке.", "Select a change in the list."), CheckCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            CheckUndoEntry(e);
        }

        void CheckUndoEntry(ChangeEntry e)
        {
            if (e.Undone) { DarkDialog.Show(_win, Lang.S("Это изменение уже откачено.", "This change has already been reverted."), CheckCaption, MessageBoxButton.OK, MessageBoxImage.Information); return; }
            if (DarkDialog.Show(_win, Lang.S("Вернуть как было?\n\n", "Revert this change?\n\n") + e.UndoText + Lang.S("\n\nСейчас: ", "\n\nCurrently: ") + e.Text, CheckCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            var list = new List<ChangeEntry>();
            list.Add(e);
            CheckUndoMany(list);
        }

        void CheckUndoSession()
        {
            List<ChangeEntry> list = ChangeLog.SessionUndoable();
            if (list.Count == 0)
            {
                DarkDialog.Show(_win, Lang.S("В этой сессии нет неоткаченных обратимых изменений.", "There are no un-reverted reversible changes in this session."), CheckCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string preview = "";
            for (int i = 0; i < list.Count && i < 8; i++) preview += "\n• " + list[i].UndoText;
            if (list.Count > 8) preview += "\n…" + Lang.S(" и ещё ", " and ") + (list.Count - 8);
            if (DarkDialog.Show(_win, Lang.S("Откатить все изменения этой сессии (", "Revert all changes of this session (") + list.Count + Lang.S(") в обратном порядке?", ") in reverse order?") + preview, CheckCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            CheckUndoMany(list);
        }

        void CheckUndoMany(List<ChangeEntry> list)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                var errs = new List<string>();
                foreach (ChangeEntry e in list)
                {
                    string err = ChangeLog.Undo(e);
                    if (!string.IsNullOrEmpty(err)) errs.Add(e.UndoText + ": " + err);
                }
                Window w = _win;
                if (w == null) return;
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    if (_win != null && errs.Count > 0)
                        DarkDialog.Show(_win, Lang.S("Не удалось вернуть часть изменений:\n\n", "Could not revert some changes:\n\n") + string.Join("\n", errs.ToArray()), CheckCaption, MessageBoxButton.OK, MessageBoxImage.Warning);
                    if (_tab == TabCheck && _checkMode == 4) CheckRefresh();
                });
            });
        }

        // ------------------------------------------------------------ точки

        void CheckTake()
        {
            DarkDialog.Show(_win, Lang.S("Снимаю чекпоинт состояния в фоне (несколько секунд). Когда будет готов — появится в списке.", "Taking a state checkpoint in the background (a few seconds). It will appear in the list when ready."), CheckCaption, MessageBoxButton.OK, MessageBoxImage.Information);
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    CheckpointInfo ci = CheckpointStore.Take(Lang.S("Вручную", "Manual"), false);
                    if (_win != null) _win.Dispatcher.BeginInvoke((Action)delegate
                    {
                        if (_win != null) _w.NotifyUser(Lang.S("Чекпоинт создан: записей ", "Checkpoint taken: entries ") + ci.Count);
                        if (_tab == TabCheck) CheckRefresh();
                    });
                }
                catch (Exception ex) { ErrorLog.Write("checkpoint take", ex); }
            });
        }

        CheckpointInfo CheckSelectedCp()
        {
            if (_checkMode == 1) return _checkDiffCp;
            CheckRow r = _checkTable == null ? null : _checkTable.Selected as CheckRow;
            return r == null ? null : r.Tag as CheckpointInfo;
        }

        void CheckCompareSelected()
        {
            CheckpointInfo ci = CheckSelectedCp();
            if (ci == null) { DarkDialog.Show(_win, Lang.S("Выберите чекпоинт в списке.", "Select a checkpoint in the list."), CheckCaption, MessageBoxButton.OK, MessageBoxImage.Information); return; }
            CheckCompare(ci);
        }

        void CheckCompare(CheckpointInfo ci)
        {
            if (ci == null) return;
            SetText(_checkHint, Lang.S("Сравниваю с текущим состоянием…", "Comparing with the current state…"));
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    List<CpDiff> diffs = CheckpointStore.DiffWithNow(ci);
                    if (_win != null) _win.Dispatcher.BeginInvoke((Action)delegate
                    {
                        _checkMode = 1; _checkDiffCp = ci; _checkDiffs = diffs;
                        CheckMarkModes();
                        CheckRebuildBar();
                        if (_tab == TabCheck) CheckRefresh();
                    });
                }
                catch (Exception ex) { ErrorLog.Write("checkpoint diff", ex); }
            });
        }

        void CheckDeleteSelected()
        {
            if (_checkMode == 1) { _checkMode = 0; _checkDiffCp = null; _checkDiffs = new List<CpDiff>(); CheckMarkModes(); CheckRebuildBar(); CheckRefresh(); return; }
            CheckRow r = _checkTable == null ? null : _checkTable.Selected as CheckRow;
            CheckpointInfo ci = r == null ? null : r.Tag as CheckpointInfo;
            if (ci == null) { DarkDialog.Show(_win, Lang.S("Выберите чекпоинт в списке.", "Select a checkpoint in the list."), CheckCaption, MessageBoxButton.OK, MessageBoxImage.Information); return; }
            if (DarkDialog.Show(_win, Lang.S("Удалить чекпоинт «", "Delete checkpoint “") + ci.Name + Lang.S("» от ", "” from ") + ci.Time.ToString("dd.MM HH:mm") + "?", CheckCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            try { File.Delete(ci.File); } catch (Exception ex) { ErrorLog.Write("checkpoint delete", ex); }
            CheckRefresh();
        }

        void CheckRestoreSelected(bool all)
        {
            if (_checkMode != 1 || _checkDiffCp == null)
            {
                DarkDialog.Show(_win, Lang.S("Сначала выберите чекпоинт и нажмите «Сравнить с текущим» — появится список различий, из него и откатываем.", "First select a checkpoint and press “Compare with now” — the list of differences appears and is restored from there."), CheckCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var sel = new List<CpDiff>();
            if (all) sel.AddRange(_checkDiffs);
            else
            {
                CheckRow r = _checkTable == null ? null : _checkTable.Selected as CheckRow;
                CpDiff d = r == null ? null : r.Tag as CpDiff;
                if (d == null) { DarkDialog.Show(_win, Lang.S("Выберите различие в списке (или нажмите «Откатить всё (безопасное)»).", "Select a difference in the list (or press “Restore all (safe)”)."), CheckCaption, MessageBoxButton.OK, MessageBoxImage.Information); return; }
                sel.Add(d);
            }
            if (sel.Count == 0) return;
            string q = Lang.S("Вернуть состояние к точке «", "Restore the state to checkpoint “") + _checkDiffCp.Name + Lang.S("»?\n\nБудут изменены: тип запуска служб, автозагрузка, задачи и план питания (только безопасное; правила, карантин и программы не откатываются). Каждое действие можно вернуть в «Точки и откат → Откат».", "”?\n\nService startup types, startup items, tasks and the power plan will be changed (safe items only; rules, quarantine and programs are not restored). Every action can be undone in Checkpoints & undo → Undo.");
            if (DarkDialog.Show(_win, q, CheckCaption, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            CheckpointInfo cp = _checkDiffCp;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err = CheckpointStore.Restore(cp, sel);
                int skipped = CheckpointStore.LastSkipped;
                if (_win != null) _win.Dispatcher.BeginInvoke((Action)delegate
                {
                    if (_win == null) return;
                    if (err.Length > 0) DarkDialog.Show(_win, Lang.S("Не всё удалось вернуть:\n\n", "Not everything could be restored:\n\n") + err, CheckCaption, MessageBoxButton.OK, MessageBoxImage.Warning);
                    else DarkDialog.Show(_win, Lang.S("Готово: состояние приведено к точке.", "Done: the state is restored to the checkpoint.") + (skipped > 0 ? "\n\n" + Lang.S("Пропущено записей (не откатываются чекпоинтом): ", "Entries skipped (not restored by a checkpoint): ") + skipped : ""), CheckCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                    CheckCompare(cp);
                });
            });
        }

        // ============================================================ изменения системы

        GridColumn[] SysChColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Время", "Time"), Width = 110, Min = 60, Text = delegate(object o) { SysChange c = (SysChange)o; return c.Time.ToString("dd.MM HH:mm", CultureInfo.CurrentCulture); },
                    Compare = delegate(object a, object b) { return ((SysChange)a).Time.CompareTo(((SysChange)b).Time); } },
                new GridColumn { Title = Lang.S("Вид", "Kind"), Width = 110, Min = 60, Text = delegate(object o) { return ((SysChange)o).Kind; },
                    Color = delegate(object o) { return Theme.Accent; } },
                new GridColumn { Title = Lang.S("Что появилось", "What appeared"), Width = 300, Min = 120, Flex = true, Text = delegate(object o) { return ((SysChange)o).Name; },
                    Color = delegate(object o) { return Theme.TextHi; } },
                new GridColumn { Title = Lang.S("Подробности", "Details"), Width = 460, Min = 140, Flex = true, Text = delegate(object o) { return ((SysChange)o).Detail; },
                    Color = delegate(object o) { return Theme.TextMid; } },
                new GridColumn { Title = Lang.S("Статус", "Status"), Width = 100, Min = 60, Text = delegate(object o) { return ((SysChange)o).Handled ? Lang.S("оставлено", "kept") : Lang.S("новое", "new"); },
                    Color = delegate(object o) { return ((SysChange)o).Handled ? Theme.TextMid : Theme.WarnColor; } }
            };
        }

        /// <summary>Отчёт «После обновления Windows»: сравнить состояние до и после установленных обновлений.</summary>
        void SysChUpdateReport()
        {
            if (_win == null) return;
            SetText(_checkHint, Lang.S("Смотрю журнал обновлений и сравниваю состояние…", "Reading the update log and comparing the state…"));
            ThreadPool.QueueUserWorkItem(delegate
            {
                string text = "";
                try
                {
                    UpdateImpact.RefreshSync();
                    text = UpdateImpact.AnalyzeRecent(14, 3);
                }
                catch (Exception ex) { ErrorLog.Write("update impact", ex); text = ex.Message; }
                Window w = _win;
                if (w == null) return;
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    if (_win == null) return;
                    CheckRefresh();
                    ReportWindow.Show(_win, Lang.S("После обновления Windows", "After Windows update"), text,
                        Lang.S("SysWidget-обновления-", "SysWidget-updates-") + DateTime.Now.ToString("yyyy-MM-dd") + ".txt");
                });
            });
        }

        /// <summary>Полный текст «Сводки за сутки» в окне отчёта.</summary>
        void MaintBrief()
        {
            try
            {
                string text = DailyBrief.BuildAndSave();
                ReportWindow.Show(_win, Lang.S("Сводка за сутки", "Daily brief"), text,
                    Lang.S("SysWidget-сводка-", "SysWidget-brief-") + DateTime.Now.ToString("yyyy-MM-dd") + ".txt");
            }
            catch (Exception ex)
            {
                ErrorLog.Write("daily brief", ex);
                DarkDialog.Show(_win, ex.Message, Lang.S("Сводка за сутки", "Daily brief"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        SysChange SysChSelected()
        {
            return _checkTable == null ? null : _checkTable.Selected as SysChange;
        }

        void SysChWebSearch()
        {
            SysChange c = SysChSelected();
            if (c == null) { DarkDialog.Show(_win, Lang.S("Выберите строку в списке.", "Select a row in the list."), Lang.S("Наблюдение за изменениями", "Change monitor"), MessageBoxButton.OK, MessageBoxImage.Information); return; }
            string q = WebSearch.ChangeQuery(c.Type, c.Name, c.Ref);
            if (q.Length == 0) return;
            WebSearchGo(q, Lang.S("Наблюдение за изменениями", "Change monitor"));
        }

        void SysChKeep()
        {
            SysChange c = SysChSelected();
            if (c == null) { DarkDialog.Show(_win, Lang.S("Выберите строку в списке.", "Select a row in the list."), Lang.S("Наблюдение за изменениями", "Change monitor"), MessageBoxButton.OK, MessageBoxImage.Information); return; }
            SystemWatch.Keep(c);
            CheckRefresh();
        }

        void SysChDisable()
        {
            SysChange c = SysChSelected();
            if (c == null) { DarkDialog.Show(_win, Lang.S("Выберите строку в списке.", "Select a row in the list."), Lang.S("Наблюдение за изменениями", "Change monitor"), MessageBoxButton.OK, MessageBoxImage.Information); return; }
            if (DarkDialog.Show(_win, Lang.S("Отключить «", "Disable “") + c.Name + Lang.S("» (", "” (") + c.Kind + ")?\n\n" + c.Detail, Lang.S("Наблюдение за изменениями", "Change monitor"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            string err = SystemWatch.Disable(c);
            if (err.Length > 0) DarkDialog.Show(_win, err, Lang.S("Наблюдение за изменениями", "Change monitor"), MessageBoxButton.OK, MessageBoxImage.Warning);
            CheckRefresh();
        }

        void SysChQuarantine()
        {
            SysChange c = SysChSelected();
            if (c == null) { DarkDialog.Show(_win, Lang.S("Выберите строку в списке.", "Select a row in the list."), Lang.S("Наблюдение за изменениями", "Change monitor"), MessageBoxButton.OK, MessageBoxImage.Information); return; }
            string exe = "";
            int at = c.Detail == null ? -1 : c.Detail.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (at >= 0)
            {
                int end = at + 4, start = at;
                while (start > 0 && c.Detail[start - 1] != ' ' && c.Detail[start - 1] != '"' && c.Detail[start - 1] != '·') start--;
                exe = c.Detail.Substring(start, end - start).Trim('"');
            }
            string q = Lang.S("Добавить «", "Add “") + (exe.Length > 0 ? exe : c.Name) + Lang.S("» в карантин?\n\nПрограмма будет завершаться при каждом запуске (это не удаление файла; правило можно убрать в «Действия → Правила → Карантин»).", "” to quarantine?\n\nThe program will be ended every time it starts (the file is not deleted; the rule can be removed in Actions → Rules → Quarantine).");
            if (DarkDialog.Show(_win, q, Lang.S("Наблюдение за изменениями", "Change monitor"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            string err = SystemWatch.QuarantineEvent(c);
            if (err.Length > 0) DarkDialog.Show(_win, err, Lang.S("Наблюдение за изменениями", "Change monitor"), MessageBoxButton.OK, MessageBoxImage.Warning);
            CheckRefresh();
        }

        // ============================================================ питание

        FrameworkElement BuildEnergyView()
        {
            _enCols = false;        // таблица новая и без столбцов: иначе после повторного открытия окна список не рисуется
            _enKey = "";
            _enBuilt = DateTime.MinValue;
            var host = new Grid();
            host.Visibility = Visibility.Collapsed;
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var bar = new WrapPanel();
            bar.Margin = new Thickness(14, 8, 14, 2);
            TextBlock t;
            bar.Children.Add(PillBtn(Lang.S("Обновить", "Refresh"), delegate { _enBuilt = DateTime.MinValue; EnergyLiveTick(_w.LastStats); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Авто-профиль при питании: вкл", "Auto profile on power: on"), delegate
            {
                EnergyReport.SetAutoProfiles(!EnergyReport.AutoProfiles);
                EnergyLiveTick(_w.LastStats);
            }, out _enAutoText));
            Grid.SetRow(bar, 0);
            host.Children.Add(bar);

            _enSummary = Small(11, cLabel);
            _enSummary.Margin = new Thickness(16, 2, 14, 4);
            _enSummary.TextWrapping = TextWrapping.Wrap;
            _enSummary.LineHeight = 18;
            Grid.SetRow(_enSummary, 1);
            host.Children.Add(_enSummary);

            _enTableHost = new TableHost();
            _enTable = _enTableHost.Table;
            _enTableHost.Margin = new Thickness(14, 2, 10, 0);
            Grid.SetRow(_enTableHost, 2);
            host.Children.Add(_enTableHost);

            host.Children.Add(MakeStatusRow(3, out _enStatus, out _enHint));
            return host;
        }

        GridColumn[] EnergyColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Процесс", "Process"), Width = 320, Min = 120, Flex = true, Text = delegate(object o) { return ((EnergyProc)o).Name; },
                    Color = delegate(object o) { return Theme.TextHi; } },
                new GridColumn { Title = Lang.S("ЦП, %", "CPU, %"), Width = 90, Min = 50, Right = true,
                    Text = delegate(object o) { return ((EnergyProc)o).Cpu.ToString("0.0", CultureInfo.CurrentCulture); },
                    Compare = delegate(object a, object b) { return ((EnergyProc)a).Cpu.CompareTo(((EnergyProc)b).Cpu); } },
                new GridColumn { Title = Lang.S("Оценка, Вт", "Estimate, W"), Width = 110, Min = 60, Right = true,
                    Text = delegate(object o) { return ((EnergyProc)o).Watts.ToString("0.00", CultureInfo.CurrentCulture); },
                    Color = delegate(object o) { return Theme.Accent; },
                    Compare = delegate(object a, object b) { return ((EnergyProc)a).Watts.CompareTo(((EnergyProc)b).Watts); } },
                new GridColumn { Title = Lang.S("Доля ЦП, %", "CPU share, %"), Width = 110, Min = 60, Right = true,
                    Text = delegate(object o) { return ((EnergyProc)o).SharePct.ToString("0.0", CultureInfo.CurrentCulture); } }
            };
        }

        void EnergyActivate(bool on)
        {
            if (!on) return;
            if (_win == null || !_win.IsVisible) return;
            EnergyReport.WarmUp();
            _enBuilt = DateTime.MinValue;
            EnergyLiveTick(_w.LastStats);
        }

        void EnergyLiveTick(SysStats s)
        {
            if (_enSummary == null || _win == null) return;
            DateTime now = DateTime.Now;
            if ((now - _enBuilt).TotalMilliseconds < 1500) return;
            _enBuilt = now;
            if (!_enCols) { _enTable.SetColumns(EnergyColumns(), 0, true); _enCols = true; }
            EnergyData d = EnergyReport.Build(s);
            string txt = d.Verdict;
            if (d.Hint.Length > 0) txt += "\n" + d.Hint;
            if (d.HasBattery)
                txt += "\n" + Lang.S("Оценка потребления сейчас: ", "Estimated power now: ") + d.TotalW.ToString("0.0", CultureInfo.CurrentCulture) + Lang.S(" Вт (ЦП ", " W (CPU ") + d.CpuW.ToString("0.0", CultureInfo.CurrentCulture) + Lang.S(" Вт", " W") + (d.HasWh ? Lang.S(" · заряд ", " · charge ") + d.CurrentWh.ToString("0.0", CultureInfo.CurrentCulture) + Lang.S(" из ", " of ") + d.FullWh.ToString("0.0", CultureInfo.CurrentCulture) + Lang.S(" Вт·ч", " Wh") : "") + ")";
            SetText(_enSummary, txt);
            if (_enAutoText != null)
            {
                bool auto = EnergyReport.AutoProfiles;
                _enAutoText.Text = auto ? Lang.S("Авто-профиль при питании: вкл", "Auto profile on power: on") : Lang.S("Авто-профиль при питании: выкл", "Auto profile on power: off");
                _enAutoText.Foreground = Theme.B(auto ? Theme.BarGood : Theme.TextMid);
            }
            var items = new List<object>();
            foreach (EnergyProc p in d.Procs) items.Add(p);
            string key = items.Count + "|" + (d.Procs.Count > 0 ? d.Procs[0].Name + d.Procs[0].Watts.ToString("0.0") : "");
            if (key != _enKey)
            {
                _enKey = key;
                _enTable.KeyOf = delegate(object o) { return ((EnergyProc)o).Name; };
                _enTable.SetItems(items);
            }
            SetText(_enStatus, d.StatusText + (d.Procs.Count > 0 ? Lang.S(" · процессов в оценке: ", " · processes estimated: ") + d.Procs.Count : ""));
            SetText(_enHint, Lang.S("Данные RAPL (CpuPowerW) — точные; без них мощность ЦП оценивается по загрузке. «Кто ест батарею» — доля процессорного времени процессов в общей оценке.",
                "RAPL data (CpuPowerW) is exact; without it CPU power is estimated from load. “Who drains the battery” is each process's share of CPU time in the total estimate."));
        }

        // ============================================================ зависания

        FrameworkElement BuildWatchdogView()
        {
            _wdCols = false;        // таблица новая и без столбцов: иначе после повторного открытия окна список не рисуется
            _wdKey = "";
            var host = new Grid();
            host.Visibility = Visibility.Collapsed;
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var bar = new WrapPanel();
            bar.Margin = new Thickness(14, 8, 14, 4);
            TextBlock t;
            bar.Children.Add(PillBtn(Lang.S("Починить (перезапустить)", "Fix (restart)"), delegate { WdFix(); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Завершить", "End"), delegate { WdKill(); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Игнорировать 10 мин", "Ignore 10 min"), delegate { WdIgnore(); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Найти в интернете", "Search the web"), delegate { WdWebSearch(); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Проверить сейчас", "Check now"), delegate { Watchdog.CheckNow(); _wdKey = ""; WatchdogLiveTick(); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Автоперезапуск: выкл", "Auto restart: off"), delegate
            {
                Watchdog.SetAutoRestart(!Watchdog.AutoRestart);
                WatchdogLiveTick();
            }, out _wdAutoText));
            bar.Children.Add(PillBtn(Lang.S("Тишина в полном экране: вкл", "Quiet in fullscreen: on"), delegate
            {
                FullscreenAuto.SetQuiet(!FullscreenAuto.QuietEnabled);
                WatchdogLiveTick();
            }, out _wdFsQuietText));
            bar.Children.Add(PillBtn(Lang.S("Профиль «Игра» в полном экране: выкл", "Game profile in fullscreen: off"), delegate
            {
                FullscreenAuto.SetGame(!FullscreenAuto.GameEnabled);
                WatchdogLiveTick();
            }, out _wdFsGameText));
            Grid.SetRow(bar, 0);
            host.Children.Add(bar);

            _wdTableHost = new TableHost();
            _wdTable = _wdTableHost.Table;
            _wdTableHost.Margin = new Thickness(14, 2, 10, 0);
            Grid.SetRow(_wdTableHost, 1);
            host.Children.Add(_wdTableHost);

            host.Children.Add(MakeStatusRow(2, out _wdStatus, out _wdHint));
            return host;
        }

        GridColumn[] WdColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Что", "What"), Width = 110, Min = 60,
                    Text = delegate(object o) { WatchIssue i = (WatchIssue)o; return i.Kind == "hang" ? Lang.S("Зависло", "Hung") : Lang.S("Утечка", "Leak"); },
                    Color = delegate(object o) { return ((WatchIssue)o).Kind == "hang" ? Theme.WarnColor : Theme.BattMidColor; } },
                new GridColumn { Title = Lang.S("Приложение", "Application"), Width = 220, Min = 100, Flex = true,
                    Text = delegate(object o) { WatchIssue i = (WatchIssue)o; return i.Name + (i.Pid > 0 ? " (PID " + i.Pid + ")" : ""); },
                    Color = delegate(object o) { return Theme.TextHi; } },
                new GridColumn { Title = Lang.S("Подробности", "Details"), Width = 520, Min = 160, Flex = true, Text = delegate(object o) { return ((WatchIssue)o).Detail; },
                    Color = delegate(object o) { return Theme.TextMid; } }
            };
        }

        void WatchdogActivate(bool on)
        {
            if (!on) return;
            if (_win == null || !_win.IsVisible) return;
            _wdKey = "";
            WatchdogLiveTick();
        }

        void WatchdogLiveTick()
        {
            if (_wdTable == null || _win == null) return;
            if (!_wdCols) { _wdTable.SetColumns(WdColumns(), 0, true); _wdCols = true; }
            List<WatchIssue> list = Watchdog.Current();
            var items = new List<object>();
            string key = "";
            foreach (WatchIssue i in list)
            {
                items.Add(i);
                key += i.Kind + "|" + i.Name + "|" + i.Pid + "|" + i.Detail + ";";
            }
            if (_wdAutoText != null)
            {
                bool auto = Watchdog.AutoRestart;
                _wdAutoText.Text = auto ? Lang.S("Автоперезапуск: вкл", "Auto restart: on") : Lang.S("Автоперезапуск: выкл", "Auto restart: off");
                _wdAutoText.Foreground = Theme.B(auto ? Theme.BarGood : Theme.TextMid);
            }
            if (_wdFsQuietText != null)
            {
                bool q = FullscreenAuto.QuietEnabled;
                _wdFsQuietText.Text = q ? Lang.S("Тишина в полном экране: вкл", "Quiet in fullscreen: on") : Lang.S("Тишина в полном экране: выкл", "Quiet in fullscreen: off");
                _wdFsQuietText.Foreground = Theme.B(q ? Theme.BarGood : Theme.TextMid);
            }
            if (_wdFsGameText != null)
            {
                bool g = FullscreenAuto.GameEnabled;
                _wdFsGameText.Text = g ? Lang.S("Профиль «Игра» в полном экране: вкл", "Game profile in fullscreen: on") : Lang.S("Профиль «Игра» в полном экране: выкл", "Game profile in fullscreen: off");
                _wdFsGameText.Foreground = Theme.B(g ? Theme.BarGood : Theme.TextMid);
            }
            SetText(_wdStatus, list.Count == 0 ? Lang.S("Зависаний и утечек не замечено", "No hangs or leaks detected") : Lang.S("Проблем: ", "Issues: ") + list.Count);
            SetText(_wdHint, Lang.S("Проверка раз в 3 секунды: окна, не отвечающие дольше 6 с, и рост памяти по MemoryWatch; «Починить» завершает и снова запускает приложение, «Автоперезапуск» делает это сам после 25 с зависания",
                "Checked every 3 seconds: windows not responding for over 6 s and memory growth from MemoryWatch; “Fix” ends and restarts the app, “Auto restart” does it after 25 s of hang"));
            if (key == _wdKey) return;
            _wdKey = key;
            _wdTable.KeyOf = delegate(object o) { WatchIssue i = (WatchIssue)o; return i.Kind + "|" + i.Name + "|" + i.Pid + "|" + i.Detail; };
            _wdTable.SetItems(items);
        }

        WatchIssue WdSelected()
        {
            return _wdTable == null ? null : _wdTable.Selected as WatchIssue;
        }

        void WdWebSearch()
        {
            WatchIssue it = WdSelected();
            if (it == null) { DarkDialog.Show(_win, Lang.S("Выберите проблему в списке.", "Select an issue in the list."), Lang.S("Зависания", "Hangs"), MessageBoxButton.OK, MessageBoxImage.Information); return; }
            WebSearchGo(WebSearch.HangQuery(it.Name, it.Kind, it.Detail), Lang.S("Зависания", "Hangs"));
        }

        void WdFix()
        {
            WatchIssue it = WdSelected();
            if (it == null) { DarkDialog.Show(_win, Lang.S("Выберите проблему в списке.", "Select an issue in the list."), Lang.S("Зависания", "Hangs"), MessageBoxButton.OK, MessageBoxImage.Information); return; }
            string err = Watchdog.Fix(it);
            if (err.Length > 0) DarkDialog.Show(_win, err, Lang.S("Зависания", "Hangs"), MessageBoxButton.OK, MessageBoxImage.Warning);
            _wdKey = "";
            WatchdogLiveTick();
        }

        void WdKill()
        {
            WatchIssue it = WdSelected();
            if (it == null) { DarkDialog.Show(_win, Lang.S("Выберите проблему в списке.", "Select an issue in the list."), Lang.S("Зависания", "Hangs"), MessageBoxButton.OK, MessageBoxImage.Information); return; }
            string err = Watchdog.Kill(it);
            if (err.Length > 0) DarkDialog.Show(_win, err, Lang.S("Зависания", "Hangs"), MessageBoxButton.OK, MessageBoxImage.Warning);
            _wdKey = "";
            WatchdogLiveTick();
        }

        void WdIgnore()
        {
            WatchIssue it = WdSelected();
            if (it == null) return;
            Watchdog.Dismiss(it.Name);
            _wdKey = "";
            WatchdogLiveTick();
        }

        // ============================================================ веб-панель

        FrameworkElement BuildWebView()
        {
            var host = new StackPanel();
            host.Visibility = Visibility.Collapsed;
            host.Margin = new Thickness(14, 8, 14, 4);

            var bar = new WrapPanel();
            bar.Margin = new Thickness(0, 0, 0, 8);
            TextBlock t;
            bar.Children.Add(PillBtn(Lang.S("Запустить", "Start"), delegate { string e = WebPanel.Start(); if (e.Length > 0) DarkDialog.Show(_win, e, Lang.S("Веб-панель", "Web panel"), MessageBoxButton.OK, MessageBoxImage.Warning); WebLiveTick(); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Остановить", "Stop"), delegate { WebPanel.Stop(); WebLiveTick(); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Новый токен", "New token"), delegate { WebPanel.RegenToken(); if (WebPanel.Running) { WebPanel.Stop(); WebPanel.Start(); } WebLiveTick(); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Открыть в браузере", "Open in browser"), delegate
            {
                try { Process.Start(WebPanel.Url()); } catch (Exception ex) { ErrorLog.Write("webpanel open", ex); }
            }, out t));
            bar.Children.Add(PillBtn(Lang.S("Скопировать ссылку", "Copy link"), delegate
            {
                try { Clipboard.SetText(WebPanel.Url()); } catch { }
                _w.NotifyUser(Lang.S("Ссылка на веб-панель скопирована", "Web panel link copied"));
            }, out t));
            bar.Children.Add(PillBtn(Lang.S("Автозапуск при старте: выкл", "Start with widget: off"), delegate
            {
                WebPanel.SetAutoStart(!WebPanel.AutoStart);
                WebLiveTick();
            }, out _webAutoText));
            host.Children.Add(bar);

            _webStatus = Small(12, cHi);
            _webStatus.FontWeight = FontWeights.SemiBold;
            _webStatus.Margin = new Thickness(2, 2, 0, 4);
            host.Children.Add(_webStatus);

            _webUrl = Small(11, cAccent);
            _webUrl.TextWrapping = TextWrapping.Wrap;
            _webUrl.Margin = new Thickness(2, 0, 0, 8);
            host.Children.Add(_webUrl);

            _webHint = Small(10.5, cMid);
            _webHint.TextWrapping = TextWrapping.Wrap;
            _webHint.LineHeight = 18;
            _webHint.Text = Lang.S("Откройте ссылку на телефоне или другом ПК в той же сети — увидите загрузку ЦП, ОЗУ, диска, ГП, сеть, вердикт разбора инцидентов, тревоги и топ процессов. Сервер работает только локально: без облака, аккаунтов и выхода в интернет; доступ — только по ссылке с токеном, управлять ПК с панели нельзя. При первом запуске Windows может спросить разрешение брандмауэра для частных сетей — разрешите. Порт по умолчанию 8765 (если занят, берётся следующий).",
                "Open the link on a phone or another PC in the same network to see CPU, RAM, disk and GPU load, network, the incident verdict, alerts and top processes. The server is local only: no cloud, accounts or internet access; access is only via the link with the token, and the PC cannot be controlled from the panel. On first start Windows may ask for firewall permission for private networks — allow it. Default port is 8765 (the next one if busy).");
            host.Children.Add(_webHint);
            return host;
        }

        void WebActivate(bool on)
        {
            if (!on) return;
            if (_win == null || !_win.IsVisible) return;
            _webBuilt = DateTime.MinValue;
            WebLiveTick();
        }

        void WebLiveTick()
        {
            if (_webStatus == null || _win == null) return;
            DateTime now = DateTime.Now;
            if ((now - _webBuilt).TotalMilliseconds < 700 && _webBuilt != DateTime.MinValue) return;
            _webBuilt = now;
            bool run = WebPanel.Running;
            SetText(_webStatus, run ? Lang.S("Веб-панель работает — ", "Web panel is running — ") + WebPanel.LocalIp() + ":" + WebPanel.Port : Lang.S("Веб-панель остановлена", "Web panel is stopped"));
            _webStatus.Foreground = Theme.B(run ? Theme.BarGood : Theme.TextMid);
            SetText(_webUrl, run ? WebPanel.Url() : Lang.S("Ссылка появится после запуска (содержит секретный токен — не пересылайте её посторонним).", "The link appears after starting (it contains a secret token — do not share it with strangers)."));
            if (_webAutoText != null)
            {
                bool auto = WebPanel.AutoStart;
                _webAutoText.Text = auto ? Lang.S("Автозапуск при старте: вкл", "Start with widget: on") : Lang.S("Автозапуск при старте: выкл", "Start with widget: off");
                _webAutoText.Foreground = Theme.B(auto ? Theme.BarGood : Theme.TextMid);
            }
        }
    }
}
