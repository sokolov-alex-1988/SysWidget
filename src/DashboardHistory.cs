// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace SysWidget
{
    /// <summary>Строка раздела «Нагрузка»: сутки или час.</summary>
    sealed class HistRow
    {
        public HourRec H;
    }

    /// <summary>
    /// Вкладка «История»: нагрузка по суткам и по часам за последние 30 дней (ЦП, ОЗУ, ГП, диск, сеть — среднее и пик; значения выше
    /// порогов предупреждения подсвечены) Данные собирает LoadArchive, пока работает виджет.
    /// Прогноз места по дискам — в «Диагностика → Диски».
    /// </summary>
    public sealed partial class Dashboard
    {
        TableHost _hsHost;
        TableGrid _hs;
        DispatcherTimer _hsTimer;
        TextBlock _hsStatus, _hsHint, _hsEmpty;
        readonly List<Border> _hsModeChips = new List<Border>();
        readonly List<TextBlock> _hsModeTexts = new List<TextBlock>();
        Action _hsModeRefresh;
        int _hsMode;                        // 0 — по дням, 1 — по часам
        int _hsShownMode = -1;
        string _histTabName = "";

        FrameworkElement BuildHistView()
        {
            // окно собирается заново при каждом открытии — списки чипов не должны копить старые
            _hsModeChips.Clear();
            _hsModeTexts.Clear();
            _hsShownMode = -1;      // таблица новая и без столбцов: иначе после повторного открытия окна текст не рисуется
            var host = new Grid();
            host.Visibility = Visibility.Collapsed;
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var bar = new WrapPanel();
            bar.Margin = new Thickness(14, 8, 14, 2);
            string[] modes = { Lang.S("По дням", "By day"), Lang.S("По часам", "By hour") };
            foreach (string mn in modes) _hsModeTexts.Add(new TextBlock { Text = mn });     // названия — для строки состояния
            bar.Children.Add(DropPill(Lang.S("Вид", "View"), modes, delegate { return _hsMode; }, delegate(int i) { HistSetMode(i); }, out _hsModeRefresh));
            Grid.SetRow(bar, 0);
            host.Children.Add(bar);

            _hsHost = new TableHost();
            _hs = _hsHost.Table;
            _hsHost.Margin = new Thickness(14, 2, 10, 0);
            _hs.SelectionChanged += delegate { HistUpdateStatus(); };
            _hsEmpty = Small(11, cMid);
            _hsEmpty.HorizontalAlignment = HorizontalAlignment.Center;
            _hsEmpty.VerticalAlignment = VerticalAlignment.Top;
            _hsEmpty.Margin = new Thickness(0, 70, 0, 0);
            _hsEmpty.TextAlignment = TextAlignment.Center;
            _hsEmpty.TextWrapping = TextWrapping.Wrap;
            _hsEmpty.MaxWidth = 520;
            _hsEmpty.IsHitTestVisible = false;
            _hsEmpty.Visibility = Visibility.Collapsed;
            var area = new Grid();
            area.Children.Add(_hsHost);
            area.Children.Add(_hsEmpty);
            Grid.SetRow(area, 1);
            host.Children.Add(area);

            host.Children.Add(MakeStatusRow(2, out _hsStatus, out _hsHint));

            HistMarkModes();
            return host;
        }

        // ------------------------------------------------------------ столбцы

        static string Pct(double v) { return v.ToString("0", CultureInfo.CurrentCulture) + "%"; }

        string HistLoadColor(double v)
        {
            return v >= Prefs.CritAt ? Theme.WarnColor : v >= Prefs.WarnAt ? Theme.BattMidColor : Theme.TextHi;
        }

        static bool HistIsPercent(int s)
        {
            return s == HourRec.CpuI || s == HourRec.RamI || s == HourRec.GpuI || s == HourRec.DiskI || s == HourRec.ThrottleI;
        }

        static string HistFmt(int series, double v)
        {
            if (double.IsNaN(v)) return "—";
            if (series == HourRec.NetI) return v.ToString("0.0", CultureInfo.CurrentCulture) + Lang.S(" МБ/с", " MB/s");
            if (series == HourRec.LatencyI) return v.ToString("0.0", CultureInfo.CurrentCulture) + Lang.S(" мс", " ms");
            if (series == HourRec.MhzI) return v.ToString("0", CultureInfo.CurrentCulture) + Lang.S(" МГц", " MHz");
            if (series == HourRec.FaultsI) return v.ToString("N0", CultureInfo.CurrentCulture) + Lang.S(" /с", " /s");
            return Pct(v);
        }

        GridColumn LoadCol(string title, int series, bool max, double width)
        {
            return new GridColumn
            {
                Title = title, Width = width, Min = 50, Right = true,
                Text = delegate(object o)
                {
                    HourRec h = ((HistRow)o).H;
                    return HistFmt(series, max ? h.Max[series] : h.Avg[series]);
                },
                Color = delegate(object o)
                {
                    HourRec h = ((HistRow)o).H;
                    double v = max ? h.Max[series] : h.Avg[series];
                    return !double.IsNaN(v) && HistIsPercent(series) ? HistLoadColor(v) : Theme.TextHi;
                },
                Compare = delegate(object a, object b)
                {
                    HourRec x = ((HistRow)a).H, y = ((HistRow)b).H;
                    double xv = max ? x.Max[series] : x.Avg[series], yv = max ? y.Max[series] : y.Avg[series];
                    if (double.IsNaN(xv)) xv = -1;
                    if (double.IsNaN(yv)) yv = -1;
                    return xv.CompareTo(yv);
                }
            };
        }

        GridColumn[] HistColumns(int mode)
        {
            return new GridColumn[]
            {
                new GridColumn { Title = mode == 0 ? Lang.S("Дата", "Date") : Lang.S("Час", "Hour"), Width = 180, Min = 80,
                    Text = delegate(object o) { return HistPeriodText(((HistRow)o).H, mode == 0); },
                    Color = delegate(object o) { return ((HistRow)o).H.Partial ? Theme.Accent : Theme.TextHi; },
                    Compare = delegate(object a, object b) { return ((HistRow)a).H.Start.CompareTo(((HistRow)b).H.Start); } },
                LoadCol(Lang.S("ЦП средн.", "CPU avg"), HourRec.CpuI, false, 90),
                LoadCol(Lang.S("ЦП пик", "CPU peak"), HourRec.CpuI, true, 90),
                LoadCol(Lang.S("ОЗУ средн.", "RAM avg"), HourRec.RamI, false, 100),
                LoadCol(Lang.S("ОЗУ пик", "RAM peak"), HourRec.RamI, true, 90),
                LoadCol(Lang.S("ГП средн.", "GPU avg"), HourRec.GpuI, false, 90),
                LoadCol(Lang.S("ГП пик", "GPU peak"), HourRec.GpuI, true, 90),
                LoadCol(Lang.S("Диск средн.", "Disk avg"), HourRec.DiskI, false, 100),
                LoadCol(Lang.S("Диск пик", "Disk peak"), HourRec.DiskI, true, 100),
                LoadCol(Lang.S("Сеть средн.", "Net avg"), HourRec.NetI, false, 120),
                LoadCol(Lang.S("Сеть пик", "Net peak"), HourRec.NetI, true, 120),
                LoadCol(Lang.S("Задерж. диска", "Disk latency"), HourRec.LatencyI, false, 110),
                LoadCol(Lang.S("Задерж. пик", "Latency peak"), HourRec.LatencyI, true, 110),
                LoadCol(Lang.S("Частота ЦП", "CPU MHz"), HourRec.MhzI, false, 100),
                LoadCol(Lang.S("Частота пик", "MHz peak"), HourRec.MhzI, true, 100),
                LoadCol(Lang.S("Троттлинг", "Throttle"), HourRec.ThrottleI, false, 100),
                LoadCol(Lang.S("Троттлинг пик", "Throttle peak"), HourRec.ThrottleI, true, 110),
                LoadCol(Lang.S("Стр. ошибки", "Page faults"), HourRec.FaultsI, false, 110),
                LoadCol(Lang.S("Стр. ошибки пик", "Faults peak"), HourRec.FaultsI, true, 120),
                new GridColumn { Title = Lang.S("Данных", "Data"), Width = 90, Min = 50, Right = true, Flex = true,
                    Text = delegate(object o) { HourRec h = ((HistRow)o).H; return mode == 0 ? Math.Round(h.N / 3600.0, 1).ToString("0.0", CultureInfo.CurrentCulture) + Lang.S(" ч", " h") : Math.Round(h.N / 60.0).ToString("0", CultureInfo.CurrentCulture) + Lang.S(" мин", " min"); },
                    Compare = delegate(object a, object b) { return ((HistRow)a).H.N.CompareTo(((HistRow)b).H.N); } }
            };
        }

        static string HistPeriodText(HourRec h, bool day)
        {
            if (day)
            {
                string s = h.Start.ToString("dd.MM.yyyy  ddd", CultureInfo.CurrentCulture);
                return h.Partial ? s + Lang.S(" (идёт)", " (now)") : s;
            }
            string t = h.Start.ToString("dd.MM  HH:00", CultureInfo.CurrentCulture) + "–" + h.Start.AddHours(1).ToString("HH:00", CultureInfo.CurrentCulture);
            return h.Partial ? t + Lang.S(" (идёт)", " (now)") : t;
        }

        // ------------------------------------------------------------ данные

        void HistMarkModes()
        {
            if (_hsModeRefresh != null) _hsModeRefresh();
        }

        void HistSetMode(int mode)
        {
            _hsMode = mode;
            HistMarkModes();
            HistRefresh();
        }

        void HistActivate(bool on)
        {
            if (on)
            {
                if (_win == null || !_win.IsVisible) return;
                if (_hsTimer == null)
                {
                    _hsTimer = new DispatcherTimer();
                    _hsTimer.Interval = TimeSpan.FromSeconds(10);
                    _hsTimer.Tick += delegate { HistRefresh(); };
                }
                if (!_hsTimer.IsEnabled) { _hsTimer.Start(); HistRefresh(); }
            }
            else if (_hsTimer != null) _hsTimer.Stop();
        }

        void HistRefresh()
        {
            if (_hs == null || _win == null) return;
            if (_hsShownMode != _hsMode)
            {
                _hs.SetColumns(HistColumns(_hsMode), 0, true);
                _hsShownMode = _hsMode;
            }
            var items = new List<object>();
            _hs.KeyOf = delegate(object o) { return ((HistRow)o).H.Start.Ticks.ToString(CultureInfo.InvariantCulture); };
            List<HourRec> list = _hsMode == 0 ? LoadArchive.Days() : LoadArchive.Hours();
            int max = _hsMode == 0 ? 30 : 24 * 7;
            for (int i = 0; i < list.Count && i < max; i++) items.Add(new HistRow { H = list[i] });
            _hs.SetItems(items);
            HistUpdateStatus();
        }

        void HistUpdateStatus()
        {
            if (_hs == null || _hsStatus == null) return;
            int all = _hs.AllCount;
            if (_tabTexts[7] != null && _histTabName.Length > 0) SetText(_tabTexts[7], _histTabName);
            SetText(_hsStatus, _hsMode == 0 ? Lang.S("Суток: ", "Days: ") + all : Lang.S("Часов: ", "Hours: ") + all);
            SetText(_hsHint, Lang.S("Красное — выше порога тревоги, оранжевое — выше порога предупреждения (Настройки → Тревоги)", "Red is above the alert threshold, orange above the warning threshold (Settings → Alerts)"));
            if (all == 0)
            {
                SetText(_hsEmpty, Lang.S("История пока пуста. Час записывается, когда виджет проработал в нём не меньше получаса; текущий час показывается сразу.", "The history is empty. An hour is stored when the widget worked in it for at least half an hour; the current hour is shown at once."));
                _hsEmpty.Visibility = Visibility.Visible;
            }
            else _hsEmpty.Visibility = Visibility.Collapsed;
        }
    }
}
