// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SysWidget
{
    /// <summary>
    /// Вкладки окна: «Мониторинг» (прежнее содержимое) и «Процессы». Вкладки стоят в шапке слева,
    /// периоды графика видны только на «Мониторинге». Содержимое скрытой вкладки не обновляется.
    /// </summary>
    public sealed partial class Dashboard
    {
        const int TabCount = 20;
        const int TabAndroid = 10;             // вкладка «Android»: телефон, ТВ, приставки по ADB
        int _tab;                              // 0 — мониторинг, 1 — процессы, 2 — службы, 3 — автозагрузка
        readonly Border[] _tabBtns = new Border[TabCount];
        readonly TextBlock[] _tabTexts = new TextBlock[TabCount];
        StackPanel _chipsBox;                  // периоды графика: только на вкладке «Мониторинг»
        FrameworkElement _procHost;            // содержимое вкладки «Процессы»
        FrameworkElement _schedHost;           // содержимое вкладки «Планировщик»
        FrameworkElement _histHost;            // содержимое вкладки «История»
        FrameworkElement _drvHost7;            // содержимое вкладки «Драйверы»
        FrameworkElement _netHost;             // содержимое вкладки «Сеть»
        FrameworkElement _logHost;             // содержимое вкладки «Лог»
        FrameworkElement _autoHost;            // содержимое вкладки «Автозагрузка»
        FrameworkElement _svcHost;             // содержимое вкладки «Службы»
        FrameworkElement _androidHost;         // содержимое вкладки «Android»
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

        /// <summary>Вкладка верхнего уровня: одна или несколько внутренних вкладок (разделов). Нумерация внутренних вкладок (0–9) не меняется.</summary>
        sealed class TabGroup
        {
            public string Name;
            public int[] Tabs;
            public bool Multi { get { return Tabs.Length > 1; } }
        }

        TabGroup[] _tabGroups;
        readonly string[] _tabNames = new string[TabCount];
        Border[] _groupBtns;
        TextBlock[] _groupTexts;
        StackPanel[] _groupSections;           // ряд разделов для каждой составной вкладки (null у простых)
        int[] _groupLast;                      // какой раздел группы был открыт последним
        Border _sectionBox;

        int GroupOf(int tab)
        {
            if (_tabGroups == null) return 0;
            for (int g = 0; g < _tabGroups.Length; g++) if (Array.IndexOf(_tabGroups[g].Tabs, tab) >= 0) return g;
            return 0;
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
            if (k >= Key.D1 && k <= Key.D8) return k - Key.D1;
            if (k >= Key.NumPad1 && k <= Key.NumPad8) return k - Key.NumPad1;
            return -1;
        }

        FrameworkElement BuildTabs()
        {
            var strip = new StackPanel();
            strip.Orientation = Orientation.Horizontal;
            strip.VerticalAlignment = VerticalAlignment.Center;
            strip.HorizontalAlignment = HorizontalAlignment.Left;
            string[] names = { Lang.S("Мониторинг", "Monitor"), Lang.S("Процессы", "Processes"), Lang.S("Службы", "Services"), Lang.S("Автозагрузка", "Startup"), Lang.S("Тревоги и действия", "Alerts and actions"), Lang.S("Сеть", "Network"), Lang.S("Драйверы", "Drivers"), Lang.S("Нагрузка", "Load"), Lang.S("Планировщик", "Scheduler"), Lang.S("Диагностика", "Diagnostics"), Lang.S("Android", "Android"), Lang.S("Хронограф", "Timeline"), Lang.S("Правила", "Rules"), Lang.S("Обслуживание", "Maintenance"), Lang.S("Точки и откат", "Checkpoints & undo"), Lang.S("Игры", "Games"), Lang.S("Питание", "Power"), Lang.S("Зависания", "Hangs"), Lang.S("Веб-панель", "Web panel"), Lang.S("Разгон", "Tune-up") };
            for (int i = 0; i < names.Length; i++) names[i] = names[i].ToUpper(System.Globalization.CultureInfo.CurrentUICulture);      // «Терминал»: заглавными, как в консоли
            for (int i = 0; i < TabCount; i++) _tabNames[i] = names[i];
            _procTabName = names[1];
            _svcTabName = names[2];
            _autoTabName = names[3];
            _logTabName = names[4];
            _netTabName = names[5];
            _drvTabName = names[6];
            _histTabName = names[7];
            _schedTabName = names[8];


            // Составные группы: рядом с названием раздела стоят соседние по смыслу экраны.
            // Порядок групп — по полезности: ежедневные сверху, редкие снизу.
            _tabGroups = new TabGroup[]
            {
                new TabGroup { Name = names[0], Tabs = new[] { 0 } },
                new TabGroup { Name = names[1], Tabs = new[] { 1, TabWatchdog } },
                new TabGroup { Name = Lang.S("ЗАПУСК", "STARTUP"), Tabs = new[] { 3, 2, 8 } },
                new TabGroup { Name = Lang.S("ДЕЙСТВИЯ", "ACTIONS"), Tabs = new[] { TabOptimize, TabGames, TabAutoPilot, TabMaint, TabCheck } },
                new TabGroup { Name = names[9], Tabs = new[] { 9, 6, TabEnergy } },
                new TabGroup { Name = names[5], Tabs = new[] { 5, TabWeb } },
                new TabGroup { Name = Lang.S("ИСТОРИЯ", "HISTORY"), Tabs = new[] { 7, TabChrono, 4 } },
                new TabGroup { Name = names[TabAndroid], Tabs = new[] { TabAndroid } }
            };
            int n = _tabGroups.Length;
            _groupBtns = new Border[n];
            _groupTexts = new TextBlock[n];
            _groupSections = new StackPanel[n];
            _groupLast = new int[n];
            for (int g = 0; g < n; g++)
            {
                int gi = g;
                TabGroup grp = _tabGroups[g];
                _groupLast[g] = grp.Tabs[0];
                TextBlock gt;
                Border gb;
                if (!grp.Multi)
                {
                    int tab = grp.Tabs[0];
                    gb = MakeTabButton(grp.Name, 13, 16, delegate { SetTab(tab); }, delegate { return _tab == tab; }, out gt);
                    _tabBtns[tab] = gb;
                    _tabTexts[tab] = gt;
                }
                else
                {
                    gb = MakeTabButton(grp.Name, 13, 16, delegate { SetTab(_groupLast[gi]); }, delegate { return GroupOf(_tab) == gi; }, out gt);
                    var sec = new StackPanel();
                    sec.Orientation = Orientation.Horizontal;
                    sec.Visibility = Visibility.Collapsed;
                    foreach (int tab0 in grp.Tabs)
                    {
                        int tab = tab0;
                        TextBlock st;
                        Border sb = MakeTabButton(names[tab], 12, 14, delegate { SetTab(tab); }, delegate { return _tab == tab; }, out st);
                        _tabBtns[tab] = sb;
                        _tabTexts[tab] = st;
                        sec.Children.Add(sb);
                    }
                    _groupSections[g] = sec;
                }
                _groupBtns[g] = gb;
                _groupTexts[g] = gt;
                strip.Children.Add(gb);
            }
            MarkTabs();
            return strip;
        }

        /// <summary>Ряд разделов под меню: показывается только у составных вкладок («Запуск», «История»).</summary>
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
            for (int i = 0; i < TabCount; i++)
            {
                if (_tabBtns[i] == null) continue;
                bool on = i == _tab;
                _tabTexts[i].Foreground = Theme.B(on ? Theme.OnText : cMid);
                _tabBtns[i].BorderBrush = Brushes.Transparent;
                _tabBtns[i].Background = on ? Theme.B(cAccent) : Brushes.Transparent;      // «Терминал»: инверсная вкладка
            }
            if (_tabGroups == null) return;
            int cg = GroupOf(_tab);
            _groupLast[cg] = _tab;
            for (int g = 0; g < _tabGroups.Length; g++)
            {
                if (!_tabGroups[g].Multi) continue;
                bool on = g == cg;
                _groupTexts[g].Foreground = Theme.B(on ? Theme.OnText : cMid);
                _groupBtns[g].BorderBrush = Brushes.Transparent;
                _groupBtns[g].Background = on ? Theme.B(cAccent) : Brushes.Transparent;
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
                foreach (int tab in _tabGroups[g].Tabs) if (_tabTexts[tab] != null) sum += BracketCount(_tabTexts[tab].Text);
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
            if (_androidHost != null) _androidHost.Visibility = _tab == TabAndroid ? Visibility.Visible : Visibility.Collapsed;
            if (_chronoHost != null) _chronoHost.Visibility = _tab == TabChrono ? Visibility.Visible : Visibility.Collapsed;
            if (_apHost != null) _apHost.Visibility = _tab == TabAutoPilot ? Visibility.Visible : Visibility.Collapsed;
            if (_maintHost != null) _maintHost.Visibility = _tab == TabMaint ? Visibility.Visible : Visibility.Collapsed;
            if (_checkHost != null) _checkHost.Visibility = _tab == TabCheck ? Visibility.Visible : Visibility.Collapsed;
            if (_energyHost != null) _energyHost.Visibility = _tab == TabEnergy ? Visibility.Visible : Visibility.Collapsed;
            if (_wdHost != null) _wdHost.Visibility = _tab == TabWatchdog ? Visibility.Visible : Visibility.Collapsed;
            if (_webHost != null) _webHost.Visibility = _tab == TabWeb ? Visibility.Visible : Visibility.Collapsed;
            if (_optHost != null) _optHost.Visibility = _tab == TabOptimize ? Visibility.Visible : Visibility.Collapsed;
            if (_gamesHost != null) _gamesHost.Visibility = _tab == TabGames ? Visibility.Visible : Visibility.Collapsed;
            if (_chipsBox != null) _chipsBox.Visibility = mon && !Theme.ConsoleStyle ? Visibility.Visible : Visibility.Collapsed;      // в теме «Консоль» период — на рамке ЦП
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
            AdbActivate(_tab == TabAndroid);
            ChronoActivate(_tab == TabChrono);
            AutoPilotActivate(_tab == TabAutoPilot);
            MaintActivate(_tab == TabMaint);
            CheckActivate(_tab == TabCheck);
            EnergyActivate(_tab == TabEnergy);
            WatchdogActivate(_tab == TabWatchdog);
            WebActivate(_tab == TabWeb);
            OptimizeActivate(_tab == TabOptimize);
            GamesActivate(_tab == TabGames);
        }

        void SetTab(int tab)
        {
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
