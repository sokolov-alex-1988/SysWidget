// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SysWidget
{
    /// <summary>
    /// Вкладки окна: группы разделов в шапке слева и ряд подразделов под меню. Содержимое скрытой вкладки не обновляется.
    /// </summary>
    public sealed partial class Dashboard
    {
        const int TabCount = 20;
        int _tab;                              // текущая вкладка окна (0 — мониторинг, 1 — процессы, 2 — службы…)
        readonly TextBlock[] _tabTexts = new TextBlock[TabCount];
        readonly string[] _tabNames = new string[TabCount];
        StackPanel _chipsBox;                  // периоды графика: только на вкладке «Мониторинг»
        FrameworkElement _procHost;            // содержимое вкладки «Процессы»
        FrameworkElement _schedHost;           // содержимое вкладки «Планировщик»
        FrameworkElement _histHost;            // содержимое вкладки «История»
        FrameworkElement _drvHost7;            // содержимое вкладки «Драйверы»
        FrameworkElement _netHost;             // содержимое вкладки «Сеть»
        FrameworkElement _logHost;             // содержимое вкладки «Журнал»
        FrameworkElement _autoHost;            // содержимое вкладки «Автозагрузка»
        FrameworkElement _svcHost;             // содержимое вкладки «Службы»
        FrameworkElement _fade;                // затухание верхнего края области прокрутки (вкладка «Мониторинг»)

        /// <summary>Открыть окно сразу на нужной вкладке (0 — мониторинг, 1 — процессы, 2 — службы).</summary>
        public void Show(int tab)
        {
            if (tab >= 0 && tab < TabCount)
            {
                if (_win == null) _tab = tab;
                else SetTab(tab);
            }
            Show();
        }

        /// <summary>
        /// Раздел окна. Обычно это целая вкладка; у «Диагностики» несколько разделов живут на одной вкладке (9)
        /// и различаются набором режимов <see cref="Modes"/>.
        /// </summary>
        sealed class Section
        {
            public string Name;
            public int Tab;
            public int[] Modes;        // null — раздел занимает вкладку целиком
            public Border Btn;
            public TextBlock Text;
        }

        /// <summary>Группа верхнего уровня: одна или несколько подвкладок (разделов).</summary>
        sealed class TabGroup
        {
            public string Name;
            public Section[] Sections;
            public bool Multi { get { return Sections.Length > 1; } }
        }

        TabGroup[] _tabGroups;
        Border[] _groupBtns;
        TextBlock[] _groupTexts;
        StackPanel[] _groupSections;           // ряд разделов для каждой составной вкладки (null у простых)
        int[] _groupLast;                      // индекс последнего открытого раздела группы
        Border _sectionBox;

        static string TabUp(string ru, string en)
        {
            return Lang.S(ru, en).ToUpper(CultureInfo.CurrentUICulture);
        }

        /// <summary>Активен ли раздел прямо сейчас.</summary>
        bool SectionOn(Section s)
        {
            if (s.Tab != _tab) return false;
            if (s.Modes == null) return true;
            return _tab == 9 && Array.IndexOf(s.Modes, _dxMode) >= 0;
        }

        int CurrentGroup()
        {
            if (_tabGroups == null) return 0;
            for (int g = 0; g < _tabGroups.Length; g++)
                foreach (Section s in _tabGroups[g].Sections)
                    if (SectionOn(s)) return g;
            return 0;
        }

        int CurrentSection(int g)
        {
            TabGroup grp = _tabGroups[g];
            for (int i = 0; i < grp.Sections.Length; i++) if (SectionOn(grp.Sections[i])) return i;
            return 0;
        }

        /// <summary>Открыть раздел «Диагностики» с нужным режимом (например, из строки чек-листа).</summary>
        void OpenDiagMode(int mode)
        {
            if (_tabGroups == null) return;
            foreach (TabGroup grp in _tabGroups)
                foreach (Section s in grp.Sections)
                    if (s.Tab == 9 && s.Modes != null && Array.IndexOf(s.Modes, mode) >= 0)
                    {
                        OpenSection(s);
                        if (_dxMode != mode) DxSetMode(mode);
                        return;
                    }
        }

        /// <summary>Открыть раздел: вкладку целиком или конкретный режим «Диагностики».</summary>
        void OpenSection(Section s)
        {
            if (s == null) return;
            bool sameTab = s.Tab == _tab;
            if (s.Tab == 9 && s.Modes != null) { SetTab(9); DxSetMode(s.Modes[0]); }
            else SetTab(s.Tab);
            if (sameTab) MarkTabs();
            Save();
        }

        /// <summary>Кнопка вкладки или раздела: подчёркивание у выбранной, подсветка при наведении.</summary>
        Border MakeTabButton(string label, double size, double rightMargin, Action click, Func<bool> isOn, out TextBlock text)
        {
            var t = new TextBlock();
            t.Text = label;
            t.FontFamily = new FontFamily(Theme.FontUi);
            t.FontSize = Theme.Fs(size);
            t.FontWeight = FontWeights.SemiBold;
            t.VerticalAlignment = VerticalAlignment.Center;
            text = t;
            TermFx.Glow(t);

            var b = new Border();
            b.Child = t;
            b.Padding = new Thickness(6, 2, 6, 3);      // «Терминал»: выбранная вкладка залита целиком — нужны поля
            b.Margin = new Thickness(0, 0, rightMargin, 0);
            b.CornerRadius = new CornerRadius(Theme.RadiusPill);      // скруглённые, как кнопки карточки
            b.BorderThickness = new Thickness(0, 0, 0, 2);
            b.BorderBrush = Brushes.Transparent;
            b.Background = Brushes.Transparent;
            b.Cursor = Cursors.Hand;
            b.MouseEnter += delegate { if (!isOn()) t.Foreground = Theme.B(cHi); };
            b.MouseLeave += delegate { MarkTabs(); };
            b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; click(); };
            return b;
        }

        static int HotGroup(Key k)
        {
            if (k >= Key.D1 && k <= Key.D7) return k - Key.D1;
            if (k >= Key.NumPad1 && k <= Key.NumPad7) return k - Key.NumPad1;
            return -1;
        }

        FrameworkElement BuildTabs()
        {
            var strip = new StackPanel();
            strip.Orientation = Orientation.Horizontal;
            strip.VerticalAlignment = VerticalAlignment.Center;
            strip.HorizontalAlignment = HorizontalAlignment.Left;

            // Подписи разделов — по одному слову: имя говорит, что внутри.
            string nMonitor = TabUp("Мониторинг", "Monitor");
            string nProc = TabUp("Процессы", "Processes");
            string nStartup = TabUp("Запуск", "Startup");
            string nAuto = TabUp("Автозагрузка", "Startup");
            string nSvc = TabUp("Службы", "Services");
            string nSched = TabUp("Планировщик", "Scheduler");
            string nActions = TabUp("Действия", "Actions");
            string nOpt = TabUp("Ускорение", "Boost");
            string nFixes = TabUp("Исправления", "Fixes");
            string nGames = TabUp("Игры", "Games");
            string nPilot = TabUp("Автопилот", "Autopilot");
            string nUndo = TabUp("Откат", "Undo");
            string nDiag = TabUp("Диагностика", "Diagnostics");
            string nLogs = TabUp("Журналы", "Logs");
            string nChecks = TabUp("Проверки", "Checks");
            string nDisks = TabUp("Диски", "Disks");
            string nUpd = TabUp("Обновления", "Updates");
            string nProg = TabUp("Программы", "Apps");
            string nDrv = TabUp("Драйверы", "Drivers");
            string nDev = TabUp("Устройства", "Devices");
            string nBat = TabUp("Батарея", "Battery");
            string nTools = TabUp("Инструменты", "Tools");
            string nNet = TabUp("Сеть", "Network");
            string nHist = TabUp("История", "History");
            string nLoad = TabUp("Нагрузка", "Load");
            string nJournal = TabUp("Журнал", "Journal");

            Section mon = new Section { Name = nMonitor, Tab = 0 };
            Section proc = new Section { Name = nProc, Tab = 1 };
            Section auto = new Section { Name = nAuto, Tab = 3 };
            Section svc = new Section { Name = nSvc, Tab = 2 };
            Section sched = new Section { Name = nSched, Tab = 8 };
            Section opt = new Section { Name = nOpt, Tab = TabOptimize };
            Section fixes = new Section { Name = nFixes, Tab = 9, Modes = DxSubFixes };
            Section games = new Section { Name = nGames, Tab = TabGames };
            Section pilot = new Section { Name = nPilot, Tab = TabAutoPilot };
            Section undo = new Section { Name = nUndo, Tab = TabCheck };
            Section dxLogs = new Section { Name = nLogs, Tab = 9, Modes = DxSubLogs };
            Section dxChecks = new Section { Name = nChecks, Tab = 9, Modes = DxSubChecks };
            Section dxDisks = new Section { Name = nDisks, Tab = 9, Modes = DxSubDisks };
            Section dxUpd = new Section { Name = nUpd, Tab = 9, Modes = DxSubUpdates };
            Section dxProg = new Section { Name = nProg, Tab = 9, Modes = DxSubPrograms };
            Section dxDrv = new Section { Name = nDrv, Tab = 6 };
            Section dxDev = new Section { Name = nDev, Tab = 9, Modes = DxSubDevices };
            Section dxBat = new Section { Name = nBat, Tab = TabEnergy };
            Section dxTools = new Section { Name = nTools, Tab = 9, Modes = DxSubTools };
            Section net = new Section { Name = nNet, Tab = 5 };
            Section hist = new Section { Name = nLoad, Tab = 7 };
            Section journal = new Section { Name = nJournal, Tab = 4 };

            // Порядок групп — по полезности: ежедневные сверху, редкие снизу.
            _tabGroups = new TabGroup[]
            {
                new TabGroup { Name = nMonitor, Sections = new[] { mon } },
                new TabGroup { Name = nProc, Sections = new[] { proc } },
                new TabGroup { Name = nStartup, Sections = new[] { auto, svc, sched } },
                new TabGroup { Name = nActions, Sections = new[] { opt, fixes, games, pilot, undo } },
                new TabGroup { Name = nDiag, Sections = new[] { dxLogs, dxChecks, dxDisks, dxUpd, dxProg, dxDrv, dxDev, dxBat, dxTools } },
                new TabGroup { Name = nNet, Sections = new[] { net } },
                new TabGroup { Name = nHist, Sections = new[] { hist, journal } }
            };

            // имена вкладок для строки состояния, дымового прогона и подписей со счётчиками
            _procTabName = proc.Name;
            _svcTabName = svc.Name;
            _autoTabName = auto.Name;
            _logTabName = journal.Name;
            _netTabName = net.Name;
            _drvTabName = dxDrv.Name;
            _histTabName = hist.Name;
            _schedTabName = sched.Name;
            _tabNames[9] = nDiag;               // у «Диагностики» разделов много: для строки состояния — имя вкладки

            int n = _tabGroups.Length;
            _groupBtns = new Border[n];
            _groupTexts = new TextBlock[n];
            _groupSections = new StackPanel[n];
            _groupLast = new int[n];
            for (int g = 0; g < n; g++)
            {
                int gi = g;
                TabGroup grp = _tabGroups[g];
                _groupLast[g] = 0;
                TextBlock gt;
                Border gb;
                if (!grp.Multi)
                {
                    Section sec0 = grp.Sections[0];
                    gb = MakeTabButton(grp.Name, 13, 16, delegate { OpenSection(sec0); }, delegate { return CurrentGroup() == gi; }, out gt);
                    sec0.Btn = gb;
                    sec0.Text = gt;
                    _tabTexts[sec0.Tab] = gt;
                    _tabNames[sec0.Tab] = sec0.Name;
                }
                else
                {
                    gb = MakeTabButton(grp.Name, 13, 16, delegate { OpenSection(grp.Sections[_groupLast[gi]]); }, delegate { return CurrentGroup() == gi; }, out gt);
                    var sec = new StackPanel();
                    sec.Orientation = Orientation.Horizontal;
                    sec.Visibility = Visibility.Collapsed;
                    foreach (Section s0 in grp.Sections)
                    {
                        Section s = s0;
                        TextBlock st;
                        Border sb = MakeTabButton(s.Name, 12, 14, delegate { OpenSection(s); }, delegate { return SectionOn(s); }, out st);
                        s.Btn = sb;
                        s.Text = st;
                        if (_tabTexts[s.Tab] == null) { _tabTexts[s.Tab] = st; _tabNames[s.Tab] = s.Name; }
                        sec.Children.Add(sb);
                    }
                    _groupSections[g] = sec;
                }
                _groupBtns[g] = gb;
                _groupTexts[g] = gt;
                strip.Children.Add(gb);
            }
            MarkTabs();
            ValidateTabs();
            return strip;
        }

        /// <summary>Проверка целостности разделов окна: ошибки пишутся в error.log (ловит мёртвые вкладки и режимы).</summary>
        void ValidateTabs()
        {
            string err = null;
            try
            {
                var seenTabs = new HashSet<int>();
                var seenModes = new HashSet<int>();
                foreach (TabGroup grp in _tabGroups)
                {
                    if (string.IsNullOrEmpty(grp.Name)) { err = "group without a name"; break; }
                    foreach (Section s in grp.Sections)
                    {
                        if (string.IsNullOrEmpty(s.Name)) { err = "section without a name in " + grp.Name; break; }
                        if (s.Tab < 0 || s.Tab >= TabCount || s.Tab == 10 || s.Tab == 11 || s.Tab == 13 || s.Tab == 17 || s.Tab == 18) { err = "bad tab " + s.Tab + " in " + grp.Name + " / " + s.Name; break; }
                        if (s.Tab == 9)
                        {
                            if (s.Modes == null || s.Modes.Length == 0) { err = "diagnostics section without modes: " + s.Name; break; }
                            foreach (int m in s.Modes)
                            {
                                if (m < 0 || m > DxMode.Assistant || m == 8) { err = "bad mode " + m + " in " + s.Name; break; }
                                if (!seenModes.Add(m)) { err = "mode " + m + " is in two sections: " + s.Name; break; }
                                if (DxModeName(m).Length == 0) { err = "mode " + m + " has no name"; break; }
                                int di = m == DxMode.Health ? 15 : m == DxMode.Assistant ? 16 : m;
                                if (m != DxMode.Box && (di >= DxDescRu.Length || string.IsNullOrEmpty(DxDescRu[di]))) { err = "mode " + m + " has no description"; break; }
                            }
                        }
                        else
                        {
                            if (s.Modes != null) { err = "modes on a non-diagnostics tab " + s.Tab; break; }
                            if (!seenTabs.Add(s.Tab)) { err = "tab " + s.Tab + " is in two sections: " + s.Name; break; }
                        }
                        if (err != null) break;
                    }
                    if (err != null) break;
                }
                if (err == null)
                    foreach (int[] sub in DxSubtabs)
                        foreach (int m in sub)
                            if (!seenModes.Contains(m)) { err = "mode " + m + " is not in any section"; break; }
            }
            catch (Exception ex) { err = ex.Message; }
            if (err != null) { try { ErrorLog.Write("tabs", new Exception(err)); } catch { } }
        }

        /// <summary>Ряд разделов под меню: показывается только у составных вкладок («Запуск», «Диагностика»).</summary>
        FrameworkElement BuildSectionBar()
        {
            var host = new Grid();
            for (int g = 0; g < _groupSections.Length; g++) if (_groupSections[g] != null) host.Children.Add(_groupSections[g]);
            var box = new Border();
            box.Child = host;
            box.Padding = new Thickness(14, 5, 14, 0);
            box.BorderBrush = Theme.B(Theme.StrokeSoft);
            box.BorderThickness = new Thickness(0, 0, 0, 1);
            box.Visibility = Visibility.Collapsed;
            _sectionBox = box;
            MarkTabs();
            return box;
        }

        void MarkTabs()
        {
            if (_tabGroups == null || _groupBtns == null) return;
            int cg = CurrentGroup();
            _groupLast[cg] = CurrentSection(cg);
            for (int g = 0; g < _tabGroups.Length; g++)
            {
                TabGroup grp = _tabGroups[g];
                bool on = g == cg;
                _groupTexts[g].Foreground = Theme.B(on ? Theme.OnText : cMid);
                _groupBtns[g].BorderBrush = Brushes.Transparent;
                _groupBtns[g].Background = on ? Theme.B(cAccent) : Brushes.Transparent;      // «Терминал»: инверсная вкладка
                if (!grp.Multi) continue;
                foreach (Section s in grp.Sections)
                {
                    bool son = on && SectionOn(s);
                    s.Text.Foreground = Theme.B(son ? Theme.OnText : cMid);
                    s.Btn.BorderBrush = Brushes.Transparent;
                    s.Btn.Background = son ? Theme.B(cAccent) : Brushes.Transparent;
                }
                if (_groupSections[g] != null) _groupSections[g].Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            }
            if (_sectionBox != null) _sectionBox.Visibility = _tabGroups[cg].Multi ? Visibility.Visible : Visibility.Collapsed;
            UpdateGroupLabels();
        }

        /// <summary>Число в квадратных скобках в конце подписи раздела («Службы [182]»); 0, если его нет.</summary>
        static int BracketCount(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int a = s.LastIndexOf('['), b = s.LastIndexOf(']');
            int n;
            return a >= 0 && b > a && int.TryParse(s.Substring(a + 1, b - a - 1), out n) ? n : 0;
        }

        /// <summary>
        /// Составные вкладки («Запуск») показывают рядом с названием сумму записей своих разделов, как «Процессы»:
        /// сами числа ведут разделы в своих подписях, здесь они только складываются.
        /// </summary>
        void UpdateGroupLabels()
        {
            if (_tabGroups == null || _groupTexts == null) return;
            for (int g = 0; g < _tabGroups.Length; g++)
            {
                if (!_tabGroups[g].Multi) continue;
                int sum = 0;
                foreach (Section s in _tabGroups[g].Sections) if (s.Text != null) sum += BracketCount(s.Text.Text);
                string want = sum > 0 ? _tabGroups[g].Name + " [" + sum + "]" : _tabGroups[g].Name;
                if (_groupTexts[g].Text != want) _groupTexts[g].Text = want;
            }
        }

        /// <summary>Показать содержимое выбранной вкладки (без обновления данных и сохранения).</summary>
        void ApplyTab()
        {
            bool mon = _tab == 0;
            if (_scroll != null) _scroll.Visibility = mon ? Visibility.Visible : Visibility.Collapsed;
            if (_fade != null) _fade.Visibility = mon ? Visibility.Visible : Visibility.Collapsed;
            if (_procHost != null) _procHost.Visibility = _tab == 1 ? Visibility.Visible : Visibility.Collapsed;
            if (_svcHost != null) _svcHost.Visibility = _tab == 2 ? Visibility.Visible : Visibility.Collapsed;
            if (_autoHost != null) _autoHost.Visibility = _tab == 3 ? Visibility.Visible : Visibility.Collapsed;
            if (_logHost != null) _logHost.Visibility = _tab == 4 ? Visibility.Visible : Visibility.Collapsed;
            if (_netHost != null) _netHost.Visibility = _tab == 5 ? Visibility.Visible : Visibility.Collapsed;
            if (_drvHost7 != null) _drvHost7.Visibility = _tab == 6 ? Visibility.Visible : Visibility.Collapsed;
            if (_histHost != null) _histHost.Visibility = _tab == 7 ? Visibility.Visible : Visibility.Collapsed;
            if (_schedHost != null) _schedHost.Visibility = _tab == 8 ? Visibility.Visible : Visibility.Collapsed;
            if (_dxHost != null) _dxHost.Visibility = _tab == 9 ? Visibility.Visible : Visibility.Collapsed;
            if (_apHost != null) _apHost.Visibility = _tab == TabAutoPilot ? Visibility.Visible : Visibility.Collapsed;
            if (_checkHost != null) _checkHost.Visibility = _tab == TabCheck ? Visibility.Visible : Visibility.Collapsed;
            if (_energyHost != null) _energyHost.Visibility = _tab == TabEnergy ? Visibility.Visible : Visibility.Collapsed;
            if (_optHost != null) _optHost.Visibility = _tab == TabOptimize ? Visibility.Visible : Visibility.Collapsed;
            if (_gamesHost != null) _gamesHost.Visibility = _tab == TabGames ? Visibility.Visible : Visibility.Collapsed;
            if (_chipsBox != null) _chipsBox.Visibility = mon ? Visibility.Visible : Visibility.Collapsed;      // период графика — только на «Мониторинге»
            if (_resizeGrip != null) _resizeGrip.Margin = new Thickness(0, 0, 4, 4);      // насечка всегда в правом нижнем углу окна — в зоне ресайза
            Visibility chrome = mon ? Visibility.Collapsed : Visibility.Visible;
            if (_menuBar != null) _menuBar.Visibility = Visibility.Visible;      // меню есть и на «Мониторинге»
            if (_statusBar != null) _statusBar.Visibility = chrome;
            ChromeUpdate(null);
            MarkTabs();
            ProcActivate(_tab == 1);      // данные вкладок собираются, только пока вкладка на экране
            SvcActivate(_tab == 2);
            AutoActivate(_tab == 3);
            LogActivate(_tab == 4);
            NetActivate(_tab == 5);
            DrvActivate(_tab == 6);
            HistActivate(_tab == 7);
            SchedActivate(_tab == 8);
            DxActivate(_tab == 9);
            AutoPilotActivate(_tab == TabAutoPilot);
            CheckActivate(_tab == TabCheck);
            EnergyActivate(_tab == TabEnergy);
            OptimizeActivate(_tab == TabOptimize);
            GamesActivate(_tab == TabGames);
        }

        void SetTab(int tab)
        {
            if (tab == 11) tab = 7;                 // вкладка «Хронограф» убрана — открываем «Нагрузку»
            if (tab == 10 || tab == 13 || tab == 17 || tab == 18) return;     // вкладки «Android», «Регламент», «Сторож» и «Веб-панель» убраны
            if (tab < 0 || tab >= TabCount || tab == _tab) return;
            _tab = tab;
            ApplyTab();
            if (tab == 0)
            {
                SysStats s = _w.LastStats;
                if (s != null) Refresh(s);
                ScheduleFit();
            }
            Save();
        }
    }
}
