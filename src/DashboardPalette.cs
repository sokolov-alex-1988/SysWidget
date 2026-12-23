// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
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
    /// Командная палитра (Ctrl+K): одно поле по разделам окна, действиям, процессам, службам,
    /// автозагрузке, событиям Windows и инцидентам. «chrome завершить» — завершить процесс (с подтверждением),
    /// «очистка» — открыть очистку диска, «служба …» — перейти к службе с фильтром. Всё локально.
    /// </summary>
    public sealed partial class Dashboard
    {
        sealed class PalEntry
        {
            public string Title = "", Sub = "", Group = "", SearchLower = "", TitleLower = "";
            public Action Run;
            public bool Danger;
        }

        Grid _palOverlay;
        TextBox _palInput;
        StackPanel _palList;
        ScrollViewer _palScroll;
        readonly List<Border> _palRows = new List<Border>();
        List<PalEntry> _palCandidates;
        readonly List<PalEntry> _palShown = new List<PalEntry>();
        int _palSel;
        bool _palOpen;
        bool _palDynDirty = true;

        static readonly object PalSvcGate = new object();
        static List<SvcRow> _palSvcCache;
        static DateTime _palSvcAt = DateTime.MinValue;
        static bool _palSvcLoading;
        static List<SchedRow> _palSchedCache;
        static DateTime _palSchedAt = DateTime.MinValue;
        static bool _palSchedLoading;
        List<ProcessInfo> _palProcs;
        List<string> _palHistory;
        const int PalHistoryMax = 12;

        FrameworkElement BuildPaletteOverlay()
        {
            _palOverlay = new Grid();
            _palOverlay.Background = new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0));
            _palOverlay.Visibility = Visibility.Collapsed;
            _palOverlay.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.OriginalSource == _palOverlay) ClosePalette();
            };

            var box = new Border();
            box.Width = 640;
            box.MaxHeight = 500;
            box.HorizontalAlignment = HorizontalAlignment.Center;
            box.VerticalAlignment = VerticalAlignment.Top;
            box.Margin = new Thickness(0, 70, 0, 0);
            box.Background = Theme.B(Theme.Surface);
            box.BorderBrush = Theme.B(Theme.StrokeStrong);
            box.BorderThickness = new Thickness(1);
            box.CornerRadius = new CornerRadius(4);
            box.Padding = new Thickness(12, 10, 12, 10);

            var sp = new StackPanel();
            _palInput = new TextBox();
            _palInput.FontFamily = new FontFamily(Theme.FontUi);
            _palInput.FontSize = Theme.Fs(13);
            _palInput.Padding = new Thickness(8, 6, 8, 6);
            _palInput.Background = Theme.B(Theme.Bg);
            _palInput.Foreground = Theme.B(Theme.TextHi);
            _palInput.CaretBrush = Theme.B(Theme.TextHi);
            _palInput.BorderBrush = Theme.B(Theme.StrokeStrong);
            _palInput.BorderThickness = new Thickness(1);
            _palInput.VerticalContentAlignment = VerticalAlignment.Center;
            _palInput.TextChanged += delegate { PalRefresh(); };
            _palInput.PreviewKeyDown += PalKey;
            sp.Children.Add(_palInput);

            TextBlock hint = Small(10, cMid);
            hint.Margin = new Thickness(2, 5, 0, 5);
            hint.Text = Lang.S("↑↓ — выбор · Enter — выполнить · Esc — закрыть · Ctrl+K — палитра   ·   примеры: «chrome завершить», «очистка», «служба update»",
                "↑↓ — select · Enter — run · Esc — close · Ctrl+K — palette   ·   examples: “chrome end”, “cleanup”, “service update”");
            hint.TextWrapping = TextWrapping.Wrap;
            sp.Children.Add(hint);

            _palScroll = new ScrollViewer();
            _palScroll.MaxHeight = 390;
            _palScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _palScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            _palScroll.Focusable = false;
            _palScroll.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), SettingsWindow.ScrollBarStyle());
            _palList = new StackPanel();
            _palScroll.Content = _palList;
            sp.Children.Add(_palScroll);

            box.Child = sp;
            _palOverlay.Children.Add(box);
            return _palOverlay;
        }

        void OpenPalette()
        {
            if (_palOverlay == null) return;
            _palOpen = true;
            _palOverlay.Visibility = Visibility.Visible;
            if (_palInput.Text.Length > 0) _palInput.Text = "";      // TextChanged сам обновит список
            PalLoadDynamic();
            _palInput.Focus();
            Keyboard.Focus(_palInput);
            PalRefresh();
        }

        void ClosePalette()
        {
            _palOpen = false;
            if (_palOverlay != null) _palOverlay.Visibility = Visibility.Collapsed;
        }

        void PalKey(object sender, KeyEventArgs e)
        {
            if (!_palOpen) return;
            if (e.Key == Key.Escape) { e.Handled = true; ClosePalette(); return; }
            if (e.Key == Key.Enter) { e.Handled = true; PalRun(_palSel); return; }
            if (e.Key == Key.Down) { e.Handled = true; PalMove(1); return; }
            if (e.Key == Key.Up) { e.Handled = true; PalMove(-1); return; }
            if (e.Key == Key.K && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { e.Handled = true; ClosePalette(); return; }
        }

        void PalMove(int d)
        {
            if (_palShown.Count == 0) return;
            _palSel += d;
            if (_palSel < 0) _palSel = _palShown.Count - 1;
            if (_palSel >= _palShown.Count) _palSel = 0;
            PalMarkSel();
        }

        void PalLoadDynamic()
        {
            _palDynDirty = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                List<ProcessInfo> list = null;
                try
                {
                    var fs = new FastProcSampler();
                    ProcessInfo[] res = fs.Sample();
                    if (res != null)
                    {
                        list = new List<ProcessInfo>(res);
                        list.Sort(delegate(ProcessInfo a, ProcessInfo b) { return b.RamMb.CompareTo(a.RamMb); });
                    }
                }
                catch { }
                Window win = _win;
                if (win == null) return;
                try
                {
                    win.Dispatcher.BeginInvoke((Action)delegate
                    {
                        if (list != null) _palProcs = list;
                        _palDynDirty = true;
                        if (_palOpen) PalRefresh();
                    });
                }
                catch { }
            });

            List<SvcRow> cached;
            lock (PalSvcGate) cached = _palSvcCache;
            if ((cached == null || (DateTime.Now - _palSvcAt).TotalMinutes > 2) && !_palSvcLoading)
            {
                _palSvcLoading = true;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    List<SvcRow> rows = null;
                    try { rows = new SvcCollector().Sample(); } catch { }
                    if (rows != null) { lock (PalSvcGate) { _palSvcCache = rows; _palSvcAt = DateTime.Now; } }
                    Window win2 = _win;
                    if (win2 == null) return;
                    try
                    {
                        win2.Dispatcher.BeginInvoke((Action)delegate
                        {
                            _palSvcLoading = false;
                            _palDynDirty = true;
                            if (_palOpen) PalRefresh();
                        });
                    }
                    catch { }
                });
            }

            // задачи планировщика — тоже в фоне и с кэшем
            List<SchedRow> scached;
            lock (PalSvcGate) scached = _palSchedCache;
            if ((scached == null || (DateTime.Now - _palSchedAt).TotalMinutes > 3) && !_palSchedLoading)
            {
                _palSchedLoading = true;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    List<SchedRow> rows = null;
                    try { rows = new SchedCollector().Sample(); } catch { }
                    if (rows != null) { lock (PalSvcGate) { _palSchedCache = rows; _palSchedAt = DateTime.Now; } }
                    Window win4 = _win;
                    if (win4 == null) return;
                    try
                    {
                        win4.Dispatcher.BeginInvoke((Action)delegate
                        {
                            _palSchedLoading = false;
                            _palDynDirty = true;
                            if (_palOpen) PalRefresh();
                        });
                    }
                    catch { }
                });
            }

            if (Autostart.Items == null || Autostart.Items.Count == 0)
            {
                try
                {
                    Autostart.Run(delegate
                    {
                        Window win3 = _win;
                        if (win3 == null) return;
                        try
                        {
                            win3.Dispatcher.BeginInvoke((Action)delegate
                            {
                                _palDynDirty = true;
                                if (_palOpen) PalRefresh();
                            });
                        }
                        catch { }
                    });
                }
                catch { }
            }
        }

        static string PalLower(string s) { return (s ?? "").ToLowerInvariant(); }

        // ------------------------------------------------------------ история запросов

        static string PalHistPath { get { return AppPaths.File_("palette.txt"); } }

        void PalLoadHistory()
        {
            if (_palHistory != null) return;
            _palHistory = new List<string>();
            try
            {
                if (File.Exists(PalHistPath))
                    foreach (string line in File.ReadAllLines(PalHistPath, System.Text.Encoding.UTF8))
                        if (line.Trim().Length > 0) _palHistory.Add(line.Trim());
            }
            catch (Exception ex) { ErrorLog.Write("palette history load", ex); }
        }

        void PalRemember(string query)
        {
            query = (query ?? "").Trim();
            if (query.Length < 2) return;
            PalLoadHistory();
            _palHistory.RemoveAll(delegate(string x) { return string.Equals(x, query, StringComparison.OrdinalIgnoreCase); });
            _palHistory.Insert(0, query);
            while (_palHistory.Count > PalHistoryMax) _palHistory.RemoveAt(_palHistory.Count - 1);
            try
            {
                var sb = new System.Text.StringBuilder();
                foreach (string h in _palHistory) sb.Append(h.Replace('\r', ' ').Replace('\n', ' ')).Append('\n');
                AtomicFile.WriteAllText(PalHistPath, sb.ToString());
            }
            catch (Exception ex) { ErrorLog.Write("palette history save", ex); }
        }

        /// <summary>Нечёткий поиск: буквы запроса идут по порядку, подряд идущие и начало дают больше очков. −1 — не подходит.</summary>
        static int PalFuzzy(string hay, string needle)
        {
            if (string.IsNullOrEmpty(needle) || string.IsNullOrEmpty(hay)) return -1;
            int hi = 0, score = 0, run = 0, first = -1;
            foreach (char c in needle)
            {
                if (c == ' ') continue;
                int at = hay.IndexOf(c, hi);
                if (at < 0) return -1;
                if (first < 0) first = at;
                if (at == hi) { run++; score += 2 + run; } else { run = 0; score += 1; }
                hi = at + 1;
            }
            return score + (first == 0 ? 12 : first < 4 ? 6 : 0);
        }

        PalEntry PalMake(string group, string title, string sub, string search, Action run, bool danger)
        {
            return new PalEntry
            {
                Group = group, Title = title, Sub = sub ?? "",
                SearchLower = PalLower(title + " " + sub + " " + group + " " + search),
                TitleLower = PalLower(title), Run = run, Danger = danger
            };
        }

        void PalOpenCheck(int mode)
        {
            ClosePalette();
            SetTab(TabCheck);
            CheckSetMode(mode);
        }

        void PalOpenDiag(int mode)
        {
            ClosePalette();
            if (mode == 17) { SetTab(TabCheck); CheckSetMode(3); return; }
            if (mode == 8) return;
            SetTab(9);
            DxSetMode(mode);
        }

        List<PalEntry> PalBuildCandidates()
        {
            var list = new List<PalEntry>();
            string gCmd = Lang.S("Действие", "Action");

            // разделы окна
            for (int i = 0; i < TabCount; i++)
            {
                int tab = i;
                string nm = _tabNames[i] ?? "";
                if (nm.Length == 0) continue;
                list.Add(PalMake(Lang.S("Раздел", "Section"), nm, Lang.S("открыть раздел окна", "open window tab"),
                    nm + " раздел вкладка tab open открыть", delegate { ClosePalette(); SetTab(tab); }, false));
            }

            // действия
            list.Add(PalMake(gCmd, Lang.S("Чёрный ящик — отчёт за последнюю минуту (Ctrl+Alt+B)", "Black box — report for the last minute (Ctrl+Alt+B)"),
                Lang.S("что мешало и кто виноват за прошедшую минуту", "what got in the way and who to blame in the past minute"),
                "чёрный ящик черный blackbox отчёт отчет минута ctrl alt b снять сейчас",
                delegate
                {
                    ClosePalette();
                    string sum = BlackBox.CaptureRecent();
                    if (sum == null)
                    {
                        DarkDialog.Show(_win, Lang.S("Данных пока мало: подождите пару секунд после запуска.", "Not enough data yet: wait a couple of seconds after startup."), Lang.S("Чёрный ящик", "Black box"), MessageBoxButton.OK, MessageBoxImage.Information);
                        return;
                    }
                    ShowBlackBoxReport();
                }, false));
            list.Add(PalMake(gCmd, Lang.S("Чёрный ящик — записать 60 секунд", "Black box — record 60 seconds"),
                Lang.S("запись вперёд, отчёт через минуту", "record forward, report in a minute"),
                "чёрный ящик черный blackbox записать 60 секунд record",
                delegate { ClosePalette(); if (!BlackBox.Running) BlackBox.Start(); ShowBlackBoxReport(); }, false));
            list.Add(PalMake(gCmd, Lang.S("Дайджест здоровья за неделю — собрать и открыть", "Weekly health digest — build and open"),
                Lang.S("инциденты, тревоги, сбои, диски и SMART, автозагрузка", "incidents, alerts, crashes, disks and SMART, startup"),
                "дайджест digest здоровье health неделя week отчёт отчет сводка",
                delegate
                {
                    ClosePalette();
                    try
                    {
                        Digest.BuildAndSave();
                        Process.Start("notepad.exe", "\"" + Digest.ReportPath + "\"");
                    }
                    catch (Exception ex) { ErrorLog.Write("digest open", ex); }
                }, false));
            list.Add(PalMake(gCmd, Lang.S("Сводка за сутки — открыть", "Daily brief — open"),
                Lang.S("что было за последние 24 часа: инциденты, тревоги, изменения, диски", "what happened in the last 24 hours: incidents, alerts, changes, disks"),
                "сводка за сутки daily brief утро утренний отчёт отчет итоги 24 часа",
                delegate { ClosePalette(); MaintBrief(); }, false));
            list.Add(PalMake(gCmd, Lang.S("После обновления Windows — что изменилось", "After Windows update — what changed"),
                Lang.S("сравнить чекпоинт до обновления с состоянием после и показать сбои", "compare the checkpoint before an update with the state after and show failures"),
                "обновление windows update kb после обновления что изменилось impact сравнить",
                delegate { ClosePalette(); SetTab(TabCheck); CheckSetMode(2); SysChUpdateReport(); }, false));
            list.Add(PalMake(gCmd, Lang.S("Проверить обновление виджета", "Check widget updates"), Lang.S("новый релиз на GitHub и обновление", "new GitHub release and update"),
                "обновление обновить update версия release github апдейт", delegate { ClosePalette(); _w.OpenSettingsAt(4, true); }, false));
            list.Add(PalMake(gCmd, Lang.S("Настройки…", "Settings…"), Lang.S("окно настроек", "settings window"),
                "настройки settings параметры options preferences", delegate { ClosePalette(); _w.OpenSettings(); }, false));
            foreach (string pid0 in AutoPilotStore.ProfileIds)
            {
                string pid = pid0;
                string ptitle = AutoPilotStore.ProfileTitle(pid);
                list.Add(PalMake(gCmd, Lang.S("Профиль: ", "Profile: ") + ptitle, AutoPilotStore.ProfileDesc(pid),
                    "профиль profile автопилот autopilot " + pid + " " + ptitle + " план питания",
                    delegate { ClosePalette(); _w.ApplyAutoProfile(pid); }, false));
            }
            list.Add(PalMake(gCmd, Lang.S("Выйти из профиля — вернуть всё как было", "Exit profile — restore everything"),
                Lang.S("план питания, тихие часы, уведомления", "power plan, quiet hours, alerts"),
                "профиль profile выйти выход exit обычный default вернуть restore автопилот",
                delegate { ClosePalette(); _w.ExitAutoProfile(); }, false));
            list.Add(PalMake(gCmd, Lang.S("Правила и профили", "Rules and profiles"),
                Lang.S("открыть вкладку «Правила»", "open the Rules tab"),
                "правила rules автопилот autopilot профили профиль", delegate { ClosePalette(); SetTab(TabAutoPilot); }, false));
            list.Add(PalMake(gCmd, Lang.S("Разгон ПК — оценка и ускорение", "PC tune-up — score and boost"),
                Lang.S("«мёртвый → летит»: кэши, память, план питания, автозагрузка", "“dead → flies”: caches, RAM, power plan, startup"),
                "разгон ускорить оптимизация tuneup boost optimize тормозит мёртвый летать",
                delegate { ClosePalette(); SetTab(TabOptimize); }, false));
            list.Add(PalMake(gCmd, Lang.S("Ускорить ПК (безопасно)", "Boost PC (safe)"),
                Lang.S("очистка кэшей, освобождение памяти, план высокой производительности", "clean caches, free memory, high performance plan"),
                "ускорить boost оптимизировать разгон одним нажатием ускорить пк",
                delegate { ClosePalette(); SetTab(TabOptimize); OptBoost(); }, false));
            list.Add(PalMake(gCmd, Lang.S("Подготовить к игре", "Prepare for game"), Lang.S("профиль «Игра», память, экран, фоновые программы", "Game profile, memory, display, background programs"),
                "игры игра подготовить к игре game prepare fps буст boost ускорить", delegate { ClosePalette(); SetTab(TabGames); GamesPrepare(); }, false));
            list.Add(PalMake(gCmd, Lang.S("Отчёт после игры", "Post-game report"), Lang.S("что мешало во время последней игры", "what got in the way during the last game"),
                "отчёт отчет после игры game report мешало тормозило", delegate { ClosePalette(); SetTab(TabGames); GamesShowReport(); }, false));
            list.Add(PalMake(gCmd, Lang.S("Очистка диска", "Disk cleanup"), Lang.S("кэши, временные файлы, корзина", "caches, temp files, recycle bin"),
                "очистка диска cleanup мусор кэш кеш временные файлы корзина", delegate { PalOpenDiag(13); }, false));
            list.Add(PalMake(gCmd, Lang.S("Шредер — безвозвратно удалить файлы", "Shred files permanently"),
                Lang.S("перезапись случайными данными и удаление без восстановления", "overwrite with random data and delete with no recovery"),
                "шредер shred стереть безвозвратно удалить файлы перезапись secure delete",
                delegate { ClosePalette(); ShredDialog.Show(_win); }, false));
            list.Add(PalMake(gCmd, Lang.S("Установленные программы", "Installed programs"), Lang.S("удаление и размер программ", "uninstall and program sizes"),
                "установленные программы installed apps удаление uninstall", delegate { PalOpenDiag(14); }, false));
            list.Add(PalMake(gCmd, Lang.S("Обновления", "Updates"), Lang.S("Windows, драйверы, программы", "Windows, drivers, programs"),
                "обновления updates windows драйверы программы winget", delegate { PalOpenDiag(12); }, false));
            list.Add(PalMake(gCmd, Lang.S("Состояние ПК", "PC health"), Lang.S("защита, перезагрузка, питание, батарея", "security, reboot, power, battery"),
                "состояние пк health защита батарея план питания", delegate { PalOpenDiag(DxModeHealth); }, false));
            list.Add(PalMake(gCmd, Lang.S("Проверка безопасности", "Security check"), Lang.S("чек-лист защиты Windows", "Windows security checklist"),
                "проверка безопасности security защита брандмауэр firewall", delegate { PalOpenDiag(5); }, false));
            list.Add(PalMake(gCmd, Lang.S("Паспорт ПК", "PC passport"), Lang.S("отчёт о железе и системе", "hardware and system report"),
                "паспорт пк passport отчёт железо система html", delegate { PalOpenDiag(4); }, false));
            list.Add(PalMake(gCmd, Lang.S("Здоровье дисков", "Disk health"), Lang.S("SMART, износ, прогноз места", "SMART, wear, space forecast"),
                "здоровье дисков disk health smart износ прогноз", delegate { PalOpenDiag(9); }, false));
            list.Add(PalMake(gCmd, Lang.S("Изменения системы", "System changes"), Lang.S("наблюдение: службы, автозагрузка, задачи, брандмауэр, драйверы", "monitor: services, startup, tasks, firewall, drivers"),
                "изменения системы наблюдатель сторож новые службы автозагрузка брандмауэр драйверы changes system watch",
                delegate { PalOpenCheck(2); }, false));
            list.Add(PalMake(gCmd, Lang.S("Наблюдение за установкой", "Install watch"), Lang.S("снимок до установки и что появилось нового", "snapshot before install and what appeared"),
                "наблюдение установка install watch снимок установщик службы автозагрузка",
                delegate { PalOpenCheck(3); }, false));
            list.Add(PalMake(gCmd, Lang.S("Откат изменений", "Undo changes"), Lang.S("вернуть службы, автозагрузку, план питания", "revert services, startup, power plan"),
                "откат undo вернуть отменить изменения журнал",
                delegate { PalOpenCheck(4); }, false));
            list.Add(PalMake(gCmd, Lang.S("Быстрые исправления", "Quick fixes"), Lang.S("sfc, DISM, проверка диска, DNS", "sfc, DISM, chkdsk, DNS"),
                "быстрые исправления fixes sfc dism chkdsk dns winsock", delegate { PalOpenDiag(7); }, false));
            list.Add(PalMake(gCmd, Lang.S("События Windows", "Windows events"), Lang.S("ошибки и предупреждения журналов", "errors and warnings of event logs"),
                "события windows events журнал ошибки предупреждения", delegate { PalOpenDiag(0); }, false));
            list.Add(PalMake(gCmd, Lang.S("Синие экраны и сбои", "Blue screens and crashes"), Lang.S("перезагрузки, падения приложений, дампы", "reboots, app crashes, dumps"),
                "синие экраны сбои bsod краши дампы перезагрузки", delegate { PalOpenDiag(1); }, false));
            list.Add(PalMake(gCmd, Lang.S("Медленный запуск Windows", "Slow Windows startup"), Lang.S("что тормозит загрузку", "what slows the boot"),
                "медленный запуск slow startup загрузка boot", delegate { PalOpenDiag(3); }, false));
            list.Add(PalMake(gCmd, Lang.S("Ускорить загрузку Windows", "Speed up Windows boot"),
                Lang.S("отложить лишнее, службы, быстрый запуск, история загрузки", "delay extras, services, fast startup, boot history"),
                "ускорить загрузку boot startup медленный запуск автозагрузка отложить службы быстрый запуск fast startup",
                delegate { ClosePalette(); BootWizardDialog.Show(_win); AutoRescan(); }, false));
            list.Add(PalMake(gCmd, Lang.S("Экспорт текущей вкладки в CSV (Ctrl+S)", "Export current tab to CSV (Ctrl+S)"), Lang.S("сохранить таблицу в файл", "save the table to a file"),
                "экспорт export csv сохранить таблицу файл", delegate { ClosePalette(); ExportCsv(); }, false));
            list.Add(PalMake(gCmd, Lang.S("Обновить текущую вкладку (F5)", "Refresh current tab (F5)"), "", "обновить refresh f5 перечитать",
                delegate { ClosePalette(); ChromeRefresh(); }, false));

            // процессы
            List<ProcessInfo> procs = _palProcs;
            if (procs != null)
            {
                string gProc = Lang.S("Процесс", "Process");
                foreach (ProcessInfo p in procs)
                {
                    if (p == null || string.IsNullOrEmpty(p.Name)) continue;
                    ProcessInfo x = p;
                    string ttl = p.Name + (p.Count > 1 ? " ×" + p.Count : "");
                    string sub = ShortRamText(p.RamMb) + (p.Command.Length > 0 ? " · " + p.Command : "");
                    list.Add(PalMake(gProc, ttl, sub,
                        "процесс process завершить убить kill end закрыть stop " + p.Name + " " + p.Command,
                        delegate
                        {
                            ClosePalette();
                            SetTab(1);
                            if (_procFilter != null) { _procFilter.Text = x.Name; _procFilter.Focus(); }
                        }, false));
                    list.Add(PalMake(gProc, Lang.S("Завершить: ", "End: ") + ttl, Lang.S("закрыть процесс с подтверждением", "close the process with confirmation"),
                        "завершить убить kill end закрыть stop процесс process " + p.Name + " " + p.Command,
                        delegate { ClosePalette(); PalKillProcess(x); }, true));
                }
            }

            // инциденты
            List<Incident> incs = IncidentAnalyzer.Recent(20);
            foreach (Incident inc in incs)
            {
                Incident it = inc;
                string sub = inc.Start.ToString("HH:mm") + (inc.Active ? Lang.S(" · идёт сейчас", " · ongoing")
                    : (inc.End > inc.Start ? " · " + Math.Max(1, Math.Round((inc.End - inc.Start).TotalSeconds / 60.0)) + Lang.S(" мин", " min") : ""));
                list.Add(PalMake(Lang.S("Инцидент", "Incident"), inc.Verdict, sub,
                    "инцидент разбор verdict incident " + inc.Kind + " " + inc.Culprit,
                    delegate { ClosePalette(); SetTab(TabChrono); }, inc.Severity >= 2));
            }

            // службы (из кэша; тяжёлый WMI-опрос идёт в фоне при открытии палитры)
            List<SvcRow> svcs;
            lock (PalSvcGate) svcs = _palSvcCache;
            if (svcs != null)
            {
                string gSvc = Lang.S("Служба", "Service");
                foreach (SvcRow r in svcs)
                {
                    SvcRow x = r;
                    string sub = r.Name + " · " + r.State + " · " + r.StartMode + (r.Company.Length > 0 ? " · " + r.Company : "");
                    list.Add(PalMake(gSvc, r.Display, sub,
                        "служба service службы services " + r.Name + " " + r.Display + " " + r.Description + " " + r.Company,
                        delegate
                        {
                            ClosePalette();
                            SetTab(2);
                            if (_svcFilter != null) { _svcFilter.Text = x.Name; }
                        }, false));
                    string svcSearch = "служба service " + r.Name + " " + r.Display + " " + r.Company;
                    if (r.Running)
                        list.Add(PalMake(gSvc, Lang.S("Остановить службу: ", "Stop service: ") + r.Display, r.Name + " · " + r.State + " · " + r.StartMode,
                            "остановить стоп stop служба service " + svcSearch,
                            delegate { ClosePalette(); SvcAction(x, "stop"); }, true));
                    else
                        list.Add(PalMake(gSvc, Lang.S("Запустить службу: ", "Start service: ") + r.Display, r.Name + " · " + r.State + " · " + r.StartMode,
                            "запустить start служба service " + svcSearch,
                            delegate { ClosePalette(); SvcAction(x, "start"); }, false));
                    if (string.Equals(r.StartMode, "Disabled", StringComparison.OrdinalIgnoreCase))
                        list.Add(PalMake(gSvc, Lang.S("Включить автозапуск службы: ", "Enable autostart of service: ") + r.Display, r.Name + " · " + r.StartMode,
                            "включить автозапуск auto автоматически служба service " + svcSearch,
                            delegate { ClosePalette(); SvcSetStartType(x, "auto", Lang.S("автоматически", "automatic")); }, false));
                    else
                        list.Add(PalMake(gSvc, Lang.S("Отключить службу: ", "Disable service: ") + r.Display, r.Name + " · " + r.State + " · " + r.StartMode,
                            "отключить disable служба service " + svcSearch,
                            delegate { ClosePalette(); SvcSetStartType(x, "disabled", Lang.S("отключена", "disabled")); }, true));
                }
            }

            // задачи планировщика (из кэша)
            List<SchedRow> scheds;
            lock (PalSvcGate) scheds = _palSchedCache;
            if (scheds != null)
            {
                string gTask = Lang.S("Задача", "Task");
                foreach (SchedRow r in scheds)
                {
                    SchedRow x = r;
                    string sub = r.Path + (r.Action.Length > 0 ? " · " + r.Action : "");
                    list.Add(PalMake(gTask, r.Name, sub,
                        "задача task планировщик scheduler " + r.Name + " " + r.Path + " " + r.Action + " " + r.Description,
                        delegate { ClosePalette(); SetTab(8); if (_scFilter != null) { _scFilter.Text = x.Name; } }, false));
                    string taskSearch = "задача task планировщик scheduler " + r.Name + " " + r.Path;
                    if (r.Enabled)
                        list.Add(PalMake(gTask, Lang.S("Отключить задачу: ", "Disable task: ") + r.Name, sub,
                            "отключить disable задача task планировщик " + taskSearch,
                            delegate { ClosePalette(); SchedAction(x, "disable"); }, true));
                    else
                        list.Add(PalMake(gTask, Lang.S("Включить задачу: ", "Enable task: ") + r.Name, sub,
                            "включить enable задача task планировщик " + taskSearch,
                            delegate { ClosePalette(); SchedAction(x, "enable"); }, false));
                }
            }

            // автозагрузка
            List<StartupItem> autos = Autostart.Items;
            if (autos != null)
            {
                string gAuto = Lang.S("Автозагрузка", "Startup");
                for (int i = 0; i < autos.Count; i++)
                {
                    StartupItem it = autos[i];
                    string sub = it.Source + " · " + (it.Enabled ? Lang.S("включено", "enabled") : Lang.S("отключено", "disabled")) + (it.Company.Length > 0 ? " · " + it.Company : "");
                    list.Add(PalMake(gAuto, it.Name, sub,
                        "автозагрузка startup запуск " + it.Name + " " + it.Command + " " + it.Company + " " + it.Source,
                        delegate
                        {
                            ClosePalette();
                            SetTab(3);
                            if (_auFilter != null) { _auFilter.Text = it.Name; }
                        }, false));
                    if (it.CanToggle && !it.IsSelf)
                    {
                        StartupItem sx = it;
                        bool enable = !it.Enabled;
                        list.Add(PalMake(gAuto, (enable ? Lang.S("Включить автозагрузку: ", "Enable startup: ") : Lang.S("Отключить автозагрузку: ", "Disable startup: ")) + it.Name, sub,
                            "автозагрузка startup " + (enable ? "включить enable " : "отключить disable ") + it.Name + " " + it.Command,
                            delegate { ClosePalette(); AutoToggle(sx, enable); }, !enable));
                    }
                }
            }

            // события Windows
            List<WinEvent> evs = WinEvents.Items;
            if (evs != null)
            {
                string gEv = Lang.S("Событие Windows", "Windows event");
                int taken = 0;
                for (int i = 0; i < evs.Count && taken < 80; i++)
                {
                    WinEvent ev = evs[i];
                    taken++;
                    string sub = ev.Time.ToString("dd.MM HH:mm") + (ev.Detail.Length > 0 ? " · " + ev.Detail : "");
                    list.Add(PalMake(gEv, ev.Title, sub,
                        "событие event журнал windows " + ev.Title + " " + ev.Detail,
                        delegate { PalOpenDiag(0); }, false));
                }
            }
            return list;
        }

        void PalRefresh()
        {
            if (!_palOpen || _palInput == null || _palList == null) return;
            if (_palDynDirty || _palCandidates == null) { _palCandidates = PalBuildCandidates(); _palDynDirty = false; }

            string q = (_palInput.Text ?? "").Trim().ToLowerInvariant();
            string[] tokens = q.Length == 0 ? new string[0] : q.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

            PalLoadHistory();
            var scored = new List<KeyValuePair<int, PalEntry>>();
            int idx = 0;
            if (tokens.Length == 0)
            {
                // история запросов — первой строкой, пока поле пустое
                foreach (string h0 in _palHistory)
                {
                    string h = h0;
                    PalEntry he = new PalEntry
                    {
                        Group = Lang.S("История", "History"), Title = h, Sub = Lang.S("нажмите Enter, чтобы повторить запрос", "press Enter to repeat the query"),
                        SearchLower = PalLower(h), TitleLower = PalLower(h),
                        Run = delegate { if (_palInput != null) { _palInput.Text = h; _palInput.CaretIndex = h.Length; } }
                    };
                    scored.Add(new KeyValuePair<int, PalEntry>(idx, he));
                    idx++;
                }
            }
            foreach (PalEntry e in _palCandidates)
            {
                idx++;
                if (tokens.Length == 0)
                {
                    scored.Add(new KeyValuePair<int, PalEntry>(1 * 100000 + idx, e));
                    continue;
                }
                int score = 0; bool ok = true;
                foreach (string t in tokens)
                {
                    int at = e.SearchLower.IndexOf(t, StringComparison.Ordinal);
                    if (at < 0) { ok = false; break; }
                    if (at == 0) score += 2;
                }
                if (ok)
                {
                    if (e.TitleLower.StartsWith(q, StringComparison.Ordinal)) score += 5;
                    else if (e.TitleLower.IndexOf(q, StringComparison.Ordinal) >= 0) score += 2;
                    int total = score * 10 + 100;
                    scored.Add(new KeyValuePair<int, PalEntry>(-total * 100000 + idx, e));
                    continue;
                }
                // нечёткий поиск: буквы запроса по порядку в названии и разделе
                string fuzzyHay = e.TitleLower + " " + PalLower(e.Group);
                int fscore = 0; bool fok = true;
                foreach (string t in tokens)
                {
                    int fs = PalFuzzy(fuzzyHay, t);
                    if (fs < 0) { fok = false; break; }
                    fscore += fs;
                }
                if (!fok) continue;
                scored.Add(new KeyValuePair<int, PalEntry>(-(fscore + 10) * 100000 + idx + 500, e));
            }
            scored.Sort(delegate(KeyValuePair<int, PalEntry> a, KeyValuePair<int, PalEntry> b) { return a.Key.CompareTo(b.Key); });

            _palShown.Clear();
            _palList.Children.Clear();
            _palRows.Clear();
            for (int i = 0; i < scored.Count && _palShown.Count < 70; i++) _palShown.Add(scored[i].Value);
            if (_palShown.Count == 0)
            {
                TextBlock none = Small(11, cMid);
                none.Text = Lang.S("Ничего не найдено. Попробуйте «процессы», «очистка», «служба» или имя программы.", "Nothing found. Try “processes”, “cleanup”, “service” or a program name.");
                none.Margin = new Thickness(4, 10, 4, 10);
                _palList.Children.Add(none);
                _palSel = -1;
                return;
            }
            if (_palSel >= _palShown.Count) _palSel = 0;
            if (_palSel < 0) _palSel = 0;

            for (int i = 0; i < _palShown.Count; i++)
            {
                PalEntry e = _palShown[i];
                int num = i;
                var row = new Border();
                row.Padding = new Thickness(6, 4, 6, 4);
                row.CornerRadius = new CornerRadius(2);
                row.Cursor = Cursors.Hand;
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var top = new StackPanel();
                top.Orientation = Orientation.Horizontal;
                var tt = Small(11, e.Danger ? Theme.WarnColor : cHi);
                tt.Text = e.Title;
                tt.TextTrimming = TextTrimming.CharacterEllipsis;
                tt.MaxWidth = 460;
                top.Children.Add(tt);
                g.Children.Add(top);
                var gt = Small(9.5, cMid);
                gt.Text = e.Group;
                gt.Margin = new Thickness(8, 0, 0, 0);
                gt.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(gt, 1);
                g.Children.Add(gt);
                var sp = new StackPanel();
                sp.Children.Add(g);
                if (e.Sub.Length > 0)
                {
                    var st = Small(9.5, cMid);
                    st.Text = e.Sub;
                    st.TextTrimming = TextTrimming.CharacterEllipsis;
                    st.Margin = new Thickness(0, 1, 0, 0);
                    sp.Children.Add(st);
                }
                row.Child = sp;
                row.MouseEnter += delegate { if (_palSel != num) { _palSel = num; PalMarkSel(); } };
                row.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs ev) { ev.Handled = true; PalRun(num); };
                _palRows.Add(row);
                _palList.Children.Add(row);
            }
            PalMarkSel();
        }

        void PalMarkSel()
        {
            for (int i = 0; i < _palRows.Count; i++)
            {
                bool on = i == _palSel;
                _palRows[i].Background = on ? Theme.B(Theme.BtnHover) : Brushes.Transparent;
            }
            if (_palSel >= 0 && _palSel < _palRows.Count)
            {
                try { _palRows[_palSel].BringIntoView(); } catch { }
            }
        }

        void PalRun(int i)
        {
            if (i < 0 || i >= _palShown.Count) return;
            PalEntry e = _palShown[i];
            string query = _palInput == null ? "" : (_palInput.Text ?? "").Trim();
            if (query.Length > 0 && e.Group != Lang.S("История", "History")) PalRemember(query);
            ClosePalette();
            try { if (e.Run != null) e.Run(); }
            catch (Exception ex) { ErrorLog.Write("palette run", ex); }
        }

        /// <summary>Завершить процесс из палитры: те же защиты и подтверждение, что на вкладке «Процессы».</summary>
        void PalKillProcess(ProcessInfo x)
        {
            if (x == null || x.Pids == null || x.Pids.Count == 0) return;
            string exe = x.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? x.Name : x.Name + ".exe";
            int self = Process.GetCurrentProcess().Id;
            if (Critical.Contains(x.Name) || Critical.Contains(exe) || x.Pids.Contains(4))
            {
                ProcMessage(x.Name + "\n\n" + Lang.S("Это системный процесс Windows: его остановка приведёт к сбою или остановке системы.",
                                                     "This is a Windows system process: stopping it would crash or halt the system."));
                return;
            }
            if (SecurityProcs.IsProtected(exe))
            {
                ProcMessage(x.Name + "\n\n" + Lang.S("Это процесс защитной программы (антивирус или EDR): виджет такие процессы не останавливает.",
                                                     "This belongs to a security product (antivirus or EDR): the widget does not stop such processes."));
                return;
            }
            if (x.Pids.Contains(self))
            {
                ProcMessage(Lang.S("Это сам SysWidget. Закройте его из меню значка в трее.", "This is SysWidget itself. Close it from the tray menu."));
                return;
            }
            string q2 = x.Pids.Count > 1
                ? Lang.S("Завершить все процессы «", "End all ") + x.Name + Lang.S("» (", " processes (") + x.Pids.Count + Lang.S(" шт.)?", ")?")
                : Lang.S("Завершить процесс ", "End process ") + x.Name + " (PID " + x.Pids[0] + ")?";
            q2 += "\n\n" + Lang.S("Несохранённые данные программы будут потеряны.", "Unsaved data of the program will be lost.");
            if (DarkDialog.Show(_win, q2, ProcCaption, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            int failed = 0;
            string lastError = "";
            string bare = exe.Substring(0, exe.Length - 4);
            foreach (int pid in x.Pids)
            {
                try
                {
                    using (Process pr = Process.GetProcessById(pid))
                        if (string.Equals(pr.ProcessName, bare, StringComparison.OrdinalIgnoreCase)) pr.Kill();
                }
                catch (ArgumentException) { }
                catch (Exception ex) { failed++; lastError = ex.Message; ErrorLog.Write("proc kill " + x.Name, ex); }
            }
            ActionLog.Add(0, Lang.S("Завершён процесс: ", "Ended process: ") + x.Name + (x.Pids.Count > 1 ? " ×" + x.Pids.Count : "")
                + (failed > 0 ? Lang.S(" (не удалось: ", " (failed: ") + failed + ")" : ""), failed == 0 ? "kill|" + bare.ToLowerInvariant() : "");
            if (failed > 0)
                ProcMessage(Lang.S("Не удалось завершить процессов: ", "Could not end processes: ") + failed + "\n" + lastError + ProcRightsHint());
            _topAt = DateTime.MinValue;
            _palDynDirty = true;
        }
    }
}
