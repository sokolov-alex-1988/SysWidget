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
    /// Вкладки групп «Действия» и «Диагностика»: «Точки и откат» (чекпоинты,
    /// наблюдение за установкой и системой, откат), «Питание» (отчёт по батарее ноутбука).
    /// </summary>
    public sealed partial class Dashboard
    {
        const int TabCheck = 14, TabEnergy = 16;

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
                    empty = Lang.S("Обратимых изменений пока нет. Сюда попадают остановленные службы, отключённая автозагрузка и задачи, правила, карантин и план питания — любое можно вернуть как было.",
                        "No reversible changes yet. Stopped services, disabled startup items and tasks, rules, quarantine and power plan appear here — any can be reverted.");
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

        string CheckCaption { get { return Lang.S("Откат", "Undo"); } }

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
                // установщик открывается через проводник — с правами обычного пользователя; если ему нужны права,
                // Windows покажет свой запрос UAC (иначе он унаследовал бы админ-токен виджета молча)
                string err = Utils.OpenViaExplorer(dlg.FileName);
                if (err.Length > 0)
                {
                    DarkDialog.Show(_win, err, CheckCaption, MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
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
                DarkDialog.Show(_win, it.Name + "\n\n" + Lang.S("Программы удаляются в разделе «Диагностика → Программы»: выберите программу и нажмите «Удалить…».",
                    "Programs are removed in Diagnostics → Installed programs: select the program and press “Uninstall…”."),
                    CheckCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (DarkDialog.Show(_win, Lang.S("Отключить «", "Disable “") + it.Name + Lang.S("»?\n\n", "”?\n\n") + it.Detail
                + "\n\n" + Lang.S("Изменение можно вернуть в «Откат».", "The change can be reverted in Checkpoints & undo → Undo."),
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
                            InstallWatch.Note = Lang.S("Отключено: ", "Disabled: ") + item.Name + Lang.S(". Откат — в «Откат».", ". Undo is in Checkpoints & undo → Undo.");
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
            string q = Lang.S("Вернуть состояние к точке «", "Restore the state to checkpoint “") + _checkDiffCp.Name + Lang.S("»?\n\nБудут изменены: тип запуска служб, автозагрузка, задачи и план питания (только безопасное; правила, карантин и программы не откатываются). Каждое действие можно вернуть в «Откат».", "”?\n\nService startup types, startup items, tasks and the power plan will be changed (safe items only; rules, quarantine and programs are not restored). Every action can be undone in Checkpoints & undo → Undo.");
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

    }
}
