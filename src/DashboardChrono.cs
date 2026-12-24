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
using System.Windows.Threading;

namespace SysWidget
{
    /// <summary>Отметка на ленте «Хронографа»: тревога или событие Windows.</summary>
    public sealed class ChronoMark
    {
        public DateTime Time;
        public int Sev;      // 0 — событие, 1 — предупреждение, 2 — тревога
    }

    /// <summary>
    /// Лента времени «Хронографа»: график выбранной метрики (или всех) по минутам, отметки аномалий
    /// (оранжевые — выше порога предупреждения, красные — тревоги), маркеры тревог и событий Windows
    /// и ползунок выбранной минуты. Клик или перетаскивание выбирает минуту; колесо мыши меняет масштаб.
    /// </summary>
    public sealed class ChronoStrip : FrameworkElement
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        DateTime _from, _to, _sel;
        List<ChronoMinute> _items = new List<ChronoMinute>();
        List<ChronoMark> _marks = new List<ChronoMark>();
        int _metric;
        bool _hasSel;

        /// <summary>Пользователь выбрал минуту на ленте.</summary>
        public event Action<DateTime> Picked;
        /// <summary>Колесо мыши: +1 — приблизить, −1 — отдалить.</summary>
        public event Action<int> Zoomed;

        public ChronoStrip()
        {
            Cursor = Cursors.Hand;
            ClipToBounds = true;
        }

        public void SetData(DateTime from, DateTime to, List<ChronoMinute> items, DateTime sel)
        {
            _from = from;
            _to = to;
            _items = items ?? new List<ChronoMinute>();
            _sel = sel;
            _hasSel = sel != DateTime.MinValue;
            InvalidateVisual();
        }

        public void SetExtras(List<ChronoMark> marks, int metric)
        {
            _marks = marks ?? new List<ChronoMark>();
            _metric = metric;
            InvalidateVisual();
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            Action<int> h = Zoomed;
            if (h != null) { h(e.Delta > 0 ? 1 : -1); e.Handled = true; }
        }

        protected override HitTestResult HitTestCore(PointHitTestParameters hitTestParameters)
        {
            return new PointHitTestResult(this, hitTestParameters.HitPoint);
        }

        const double PadL = 4, PadR = 4, TopPad = 14, BotPad = 18;

        double XOf(DateTime t, double w)
        {
            double span = Math.Max(1.0, (_to - _from).TotalSeconds);
            double f = (t - _from).TotalSeconds / span;
            if (f < 0) f = 0;
            if (f > 1) f = 1;
            return PadL + f * Math.Max(0, w - PadL - PadR);
        }

        DateTime TimeAt(double x, double w)
        {
            double plot = Math.Max(1, w - PadL - PadR);
            double f = (x - PadL) / plot;
            if (f < 0) f = 0;
            if (f > 1) f = 1;
            DateTime t = _from.AddSeconds(f * (_to - _from).TotalSeconds);
            return ChronoArchive.TruncMin(t);
        }

        void Pick(double x)
        {
            if (_to <= _from) return;
            double w = ActualWidth;
            DateTime t = TimeAt(x, w);
            DateTime lo = ChronoArchive.TruncMin(_from), hi = ChronoArchive.TruncMin(_to);
            if (t < lo) t = lo;
            if (t > hi) t = hi;
            Action<DateTime> h = Picked;
            if (h != null) h(t);
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            CaptureMouse();
            Pick(e.GetPosition(this).X);
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed) Pick(e.GetPosition(this).X);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (IsMouseCaptured) ReleaseMouseCapture();
            e.Handled = true;
        }

        FormattedText Ft(string text, double size, string color)
        {
            return new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily(Theme.FontNum), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                size, Theme.B(color), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }

        static double MetricVal(ChronoMinute cm, int metric)
        {
            switch (metric)
            {
                case 1: return cm.RamAvg;
                case 2: return cm.GpuAvg;
                case 3: return cm.DiskAvg;
                case 4: return cm.NetAvg;
                default: return cm.CpuAvg;
            }
        }

        void DrawSeries(DrawingContext dc, int metric, double netMax, string color, double width, double w, double y0, double y1, double ph)
        {
            Brush br = Theme.B(color);
            var pen = new Pen(br, width);
            pen.Freeze();
            var geo = new StreamGeometry();
            bool any = false;
            using (StreamGeometryContext g = geo.Open())
            {
                bool open = false;
                DateTime last = DateTime.MinValue;
                foreach (ChronoMinute cm in _items)
                {
                    if (cm.Start < _from.AddMinutes(-1) || cm.Start > _to) continue;
                    any = true;
                    if (open && (cm.Start - last).TotalMinutes > 2.5) { open = false; }
                    double x = XOf(cm.Start.AddSeconds(30), w);
                    double v = MetricVal(cm, metric);
                    if (metric == 4) v = v / netMax * 100.0;
                    if (v < 0) v = 0;
                    if (v > 100) v = 100;
                    double y = y1 - v / 100.0 * ph;
                    if (!open) { g.BeginFigure(new Point(x, y), false, false); open = true; }
                    else g.LineTo(new Point(x, y), true, true);
                    last = cm.Start;
                }
            }
            if (any)
            {
                geo.Freeze();
                dc.DrawGeometry(null, pen, geo);
            }
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 20 || h < 20) return;

            // фон и рамка
            Brush bg = Theme.B(Theme.Surface);
            Brush soft = Theme.B(Theme.StrokeSoft);
            dc.DrawRoundedRectangle(bg, new Pen(soft, 1), new Rect(0.5, 0.5, w - 1, h - 1), 3, 3);

            double plotL = PadL, plotR = w - PadR;
            double y0 = TopPad + 2, y1 = h - BotPad;
            double ph = Math.Max(4, y1 - y0);

            // горизонтальная сетка 25 / 50 / 75 %
            var gridPen = new Pen(soft, 1);
            for (int i = 1; i <= 3; i++)
            {
                double y = Math.Round(y0 + ph * i / 4.0) + 0.5;
                dc.DrawLine(gridPen, new Point(plotL, y), new Point(plotR, y));
            }

            if (_to <= _from) return;
            double spanSec = (_to - _from).TotalSeconds;
            double minW = Math.Max(1, (w - PadL - PadR) * 60.0 / spanSec);

            // отметки аномалий по верхней кромке
            double crit = Prefs.CritAt, warn = Prefs.WarnAt;
            Brush brWarn = Theme.B(Theme.WarnColor);
            Brush brAtt = Theme.B(Theme.BattMidColor);
            foreach (ChronoMinute cm in _items)
            {
                if (cm.Start < _from || cm.Start > _to) continue;
                double worst = Math.Max(Math.Max(cm.CpuMax, cm.RamMax), Math.Max(cm.DiskMax, cm.GpuMax));
                int sev = worst >= crit ? 2 : worst >= warn ? 1 : 0;
                if (cm.NetMax >= 30 && sev < 1) sev = 1;
                if (sev == 0) continue;
                double x = XOf(cm.Start.AddSeconds(30), w);
                double tw = Math.Max(2, Math.Min(6, minW * 0.8));
                dc.DrawRectangle(sev >= 2 ? brWarn : brAtt, null, new Rect(Math.Round(x - tw / 2), 2, tw, 7));
            }

            // линии метрик: одна выбранная или все сразу
            Brush accent = Theme.B(Theme.Accent);
            double netMax = 1.0;
            foreach (ChronoMinute cm in _items) if (cm.NetMax > netMax) netMax = cm.NetMax;
            netMax *= 1.15;

            if (_metric == 5)
            {
                DrawSeries(dc, 0, netMax, Theme.TextHi, 1.0, w, y0, y1, ph);
                DrawSeries(dc, 1, netMax, Theme.BattMidColor, 1.0, w, y0, y1, ph);
                DrawSeries(dc, 2, netMax, Theme.WarnColor, 1.0, w, y0, y1, ph);
                DrawSeries(dc, 3, netMax, Theme.BarGood, 1.0, w, y0, y1, ph);
                DrawSeries(dc, 4, netMax, Theme.TextMid, 1.0, w, y0, y1, ph);
                DrawSeries(dc, 0, netMax, Theme.Accent, 1.7, w, y0, y1, ph);
            }
            else
            {
                string col = _metric == 1 ? Theme.BattMidColor : _metric == 2 ? Theme.WarnColor : _metric == 3 ? Theme.BarGood : _metric == 4 ? Theme.TextMid : Theme.Accent;
                DrawSeries(dc, _metric, netMax, col, 1.4, w, y0, y1, ph);
            }

            // маркеры тревог и событий Windows по нижней кромке графика
            Brush brEv = Theme.B(Theme.Accent), brWarnM = Theme.B(Theme.BattMidColor), brCritM = Theme.B(Theme.WarnColor);
            foreach (ChronoMark mk in _marks)
            {
                if (mk.Time < _from || mk.Time > _to) continue;
                double x = XOf(mk.Time, w);
                Brush b = mk.Sev >= 2 ? brCritM : mk.Sev == 1 ? brWarnM : brEv;
                dc.DrawRectangle(b, null, new Rect(Math.Round(x) - 1, y1 + 3, 2, 6));
            }

            // выбранная минута: вертикальная линия и метка
            if (_hasSel && _sel >= _from && _sel <= _to)
            {
                double sx = XOf(_sel.AddSeconds(30), w);
                var selPen = new Pen(accent, 1.5);
                selPen.Freeze();
                dc.DrawLine(selPen, new Point(Math.Round(sx) + 0.5, TopPad - 4), new Point(Math.Round(sx) + 0.5, h - BotPad + 2));
                var tri = new StreamGeometry();
                using (StreamGeometryContext g = tri.Open())
                {
                    g.BeginFigure(new Point(sx - 4, TopPad - 8), true, true);
                    g.LineTo(new Point(sx + 4, TopPad - 8), true, true);
                    g.LineTo(new Point(sx, TopPad - 2), true, true);
                }
                tri.Freeze();
                dc.DrawGeometry(accent, null, tri);
            }

            // подписи времени по нижнему краю
            for (int i = 0; i <= 4; i++)
            {
                DateTime t = _from.AddSeconds(spanSec * i / 4.0);
                string label = t.ToString("HH:mm", Inv);
                if (spanSec > 12 * 3600 && (i == 0 || i == 4))
                    label = t.ToString("dd.MM HH:mm", Inv);
                FormattedText ft = Ft(label, 9.5, Theme.TextMid);
                double x = XOf(t, w) - ft.Width / 2;
                if (x < PadL) x = PadL;
                if (x + ft.Width > w - PadR) x = w - PadR - ft.Width;
                dc.DrawText(ft, new Point(x, h - BotPad + 2));
            }
        }
    }

    /// <summary>
    /// Вкладка «Хронограф»: лента времени за 15 минут, час или сутки и разбор выбранной минуты —
    /// метрики, топ процессов, тревоги и события Windows. Последние 15 минут — по секундам из кольца
    /// «Чёрного ящика», более старые — из поминутного архива ChronoArchive.
    /// </summary>
    public sealed partial class Dashboard
    {
        const int TabChrono = 11;

        FrameworkElement _chronoHost;
        ChronoStrip _chStrip;
        TextBlock _chTime, _chSum, _chMetrics, _chEmpty, _chStatus, _chHint, _chVerdict, _chCmpText;
        StackPanel _chNotesList, _chIncList;
        TableHost _chProcHost;
        TableGrid _chProcTable;
        TextBlock _chProcEmpty;
        DispatcherTimer _chTimer;
        int _chRange = 1;                    // индекс масштаба в ChSpans (1 — 15 минут)
        DateTime _chSel = DateTime.MinValue;
        bool _chLive = true;
        bool _chCompare;
        int _chMetric;
        TextBlock _chCmpBtnText;
        Action _chRangeRefresh, _chMetricRefresh;
        readonly List<ChronoMark> _chMarks = new List<ChronoMark>();
        static readonly int[] ChSpans = { 5, 15, 30, 60, 180, 360, 720, 1440 };
        static string ChSpanName(int i)
        {
            int m = ChSpans[Math.Max(0, Math.Min(ChSpans.Length - 1, i))];
            if (m < 60) return m + Lang.S(" мин", " min");
            return (m / 60) + Lang.S(" ч", " h");
        }
        DateTime _chBuiltMinute = DateTime.MinValue;
        DateTime _chBuiltAt = DateTime.MinValue;

        FrameworkElement BuildChronoView()
        {
            var host = new Grid();
            host.Visibility = Visibility.Collapsed;
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var bar = new WrapPanel();
            bar.Margin = new Thickness(14, 8, 14, 2);
            string[] ranges = new string[ChSpans.Length];
            for (int i = 0; i < ranges.Length; i++) ranges[i] = ChSpanName(i);
            bar.Children.Add(DropPill(Lang.S("Период", "Range"), ranges, delegate { return _chRange; },
                delegate(int i) { ChronoSetRange(i); }, out _chRangeRefresh));
            string[] metrics = { Lang.S("ЦП", "CPU"), Lang.S("ОЗУ", "RAM"), Lang.S("ГП", "GPU"), Lang.S("Диск", "Disk"), Lang.S("Сеть", "Net"), Lang.S("Все линии", "All lines") };
            bar.Children.Add(DropPill(Lang.S("График", "Graph"), metrics, delegate { return _chMetric; },
                delegate(int i) { _chMetric = i; ChronoBuild(); }, out _chMetricRefresh));
            TextBlock nowText;
            bar.Children.Add(PillBtn(Lang.S("Сейчас", "Now"), delegate
            {
                _chLive = true;
                _chSel = ChronoArchive.TruncMin(DateTime.Now);
                ChronoBuild();
            }, out nowText));
            bar.Children.Add(PillBtn(Lang.S("Сравнить со вчера", "Compare with yesterday"), delegate
            {
                _chCompare = !_chCompare;
                ChronoBuild();
            }, out _chCmpBtnText));
            TextBlock note = Small(10, cMid);
            note.Text = Lang.S("Кликните или потяните по ленте — выбранная минута; колесо мыши — масштаб", "Click or drag along the strip to pick a minute; mouse wheel zooms");
            note.VerticalAlignment = VerticalAlignment.Center;
            note.Margin = new Thickness(8, 0, 0, 4);
            bar.Children.Add(note);
            Grid.SetRow(bar, 0);
            host.Children.Add(bar);

            // живой разбор инцидента и сравнение со вчера
            var vbox = new StackPanel();
            _chVerdict = Small(11, cLabel);
            _chVerdict.FontWeight = FontWeights.SemiBold;
            _chVerdict.Margin = new Thickness(16, 0, 14, 2);
            _chVerdict.TextWrapping = TextWrapping.Wrap;
            vbox.Children.Add(_chVerdict);
            _chCmpText = Small(10.5, cAccent);
            _chCmpText.Margin = new Thickness(16, 0, 14, 2);
            _chCmpText.TextWrapping = TextWrapping.Wrap;
            _chCmpText.Visibility = Visibility.Collapsed;
            vbox.Children.Add(_chCmpText);
            Grid.SetRow(vbox, 1);
            host.Children.Add(vbox);

            _chStrip = new ChronoStrip();
            _chStrip.Height = 104;
            _chStrip.Margin = new Thickness(14, 2, 14, 2);
            _chStrip.Picked += delegate(DateTime t)
            {
                _chLive = false;
                _chSel = ChronoArchive.TruncMin(t);
                ChronoBuild();
            };
            _chStrip.Zoomed += delegate(int dir)
            {
                int next = _chRange - dir;       // колесо вверх — ближе (меньше период)
                if (next < 0) next = 0;
                if (next >= ChSpans.Length) next = ChSpans.Length - 1;
                if (next != _chRange) ChronoSetRange(next);
            };
            Grid.SetRow(_chStrip, 2);
            host.Children.Add(_chStrip);

            // Заголовок выбранной минуты — во всю ширину (раньше жил в колонке 350 px и обрезался).
            var details = new StackPanel();
            details.Margin = new Thickness(14, 6, 14, 4);

            _chTime = Small(12, cHi);
            _chTime.FontWeight = FontWeights.SemiBold;
            _chTime.TextWrapping = TextWrapping.Wrap;
            details.Children.Add(_chTime);
            _chSum = Small(11, cAccent);
            _chSum.Margin = new Thickness(0, 3, 0, 4);
            _chSum.TextWrapping = TextWrapping.Wrap;
            details.Children.Add(_chSum);
            _chMetrics = Small(10.5, cLabel);
            _chMetrics.TextWrapping = TextWrapping.Wrap;
            _chMetrics.LineHeight = 17;
            details.Children.Add(_chMetrics);

            var cols = new Grid();
            cols.Margin = new Thickness(0, 10, 0, 0);
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(360) });
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            details.Children.Add(cols);

            var left = new StackPanel();
            TextBlock it = Small(10, cMid);
            it.FontWeight = FontWeights.SemiBold;
            it.Margin = new Thickness(0, 0, 0, 3);
            it.Text = Lang.S("ИНЦИДЕНТЫ", "INCIDENTS");
            left.Children.Add(it);
            _chIncList = new StackPanel();
            left.Children.Add(_chIncList);
            TextBlock nt = Small(10, cMid);
            nt.FontWeight = FontWeights.SemiBold;
            nt.Margin = new Thickness(0, 10, 0, 3);
            nt.Text = Lang.S("ТРЕВОГИ И СОБЫТИЯ", "ALERTS AND EVENTS");
            left.Children.Add(nt);
            _chNotesList = new StackPanel();
            left.Children.Add(_chNotesList);
            Grid.SetColumn(left, 0);
            cols.Children.Add(left);

            var right = new StackPanel();
            TextBlock pt = Small(10, cMid);
            pt.FontWeight = FontWeights.SemiBold;
            pt.Margin = new Thickness(0, 0, 0, 4);
            pt.Text = Lang.S("ТОП ПРОЦЕССОВ В ЭТУ МИНУТУ", "TOP PROCESSES IN THIS MINUTE");
            right.Children.Add(pt);
            var procArea = new Grid();
            _chProcHost = new TableHost();
            _chProcHost.Height = 204;       // шапка 24 + 8 строк по 20 + запас под полосу прокрутки
            _chProcTable = _chProcHost.Table;
            _chProcTable.KeyOf = delegate(object o) { return ((ChronoProc)o).Name; };
            _chProcTable.SetColumns(ChronoProcColumns(), 1, true);
            procArea.Children.Add(_chProcHost);
            _chProcEmpty = Small(10.5, cMid);
            _chProcEmpty.Margin = new Thickness(0, 6, 0, 0);
            _chProcEmpty.TextWrapping = TextWrapping.Wrap;
            _chProcEmpty.Visibility = Visibility.Collapsed;
            procArea.Children.Add(_chProcEmpty);
            right.Children.Add(procArea);
            Grid.SetColumn(right, 2);
            cols.Children.Add(right);

            var detArea = new Grid();
            var sc = new ScrollViewer();
            sc.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sc.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            sc.Focusable = false;
            sc.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), SettingsWindow.ScrollBarStyle());
            sc.Content = details;
            detArea.Children.Add(sc);
            _chEmpty = Small(11, cMid);
            _chEmpty.HorizontalAlignment = HorizontalAlignment.Center;
            _chEmpty.VerticalAlignment = VerticalAlignment.Center;
            _chEmpty.TextAlignment = TextAlignment.Center;
            _chEmpty.TextWrapping = TextWrapping.Wrap;
            _chEmpty.MaxWidth = 480;
            _chEmpty.IsHitTestVisible = false;
            _chEmpty.Visibility = Visibility.Collapsed;
            detArea.Children.Add(_chEmpty);
            Grid.SetRow(detArea, 3);
            host.Children.Add(detArea);

            host.Children.Add(MakeStatusRow(4, out _chStatus, out _chHint));

            return host;
        }

        void ChronoSetRange(int r)
        {
            _chRange = r;
            if (_chRangeRefresh != null) _chRangeRefresh();
            _chLive = true;
            _chBuiltAt = DateTime.MinValue;
            ChronoBuild();
        }

        void ChronoActivate(bool on)
        {
            if (on)
            {
                if (_win == null || !_win.IsVisible) return;
                try { if ((DateTime.Now - WinEvents.Checked).TotalMinutes > 5) WinEvents.Run(null); } catch { }
                if (_chTimer == null)
                {
                    _chTimer = new DispatcherTimer();
                    _chTimer.Interval = TimeSpan.FromSeconds(1);
                    _chTimer.Tick += delegate { ChronoLiveTick(); };
                }
                if (!_chTimer.IsEnabled) _chTimer.Start();
                _chBuiltAt = DateTime.MinValue;
                _chLive = true;
                ChronoBuild();
            }
            else if (_chTimer != null) _chTimer.Stop();
        }

        void ChronoLiveTick()
        {
            if (_chStrip == null) return;
            DateTime now = DateTime.Now;
            double wait = _chLive ? 900 : 4500;
            if ((now - _chBuiltAt).TotalMilliseconds < wait) return;
            if (_chLive) _chSel = ChronoArchive.TruncMin(now);
            ChronoBuild();
        }

        static double ChronoSpanMin(int range) { return ChSpans[Math.Max(0, Math.Min(ChSpans.Length - 1, range))]; }

        string ChronoRangeText()
        {
            int m = ChSpans[Math.Max(0, Math.Min(ChSpans.Length - 1, _chRange))];
            if (m < 60) return m + Lang.S(" минут", " minutes");
            return (m / 60) + Lang.S(" ч", " h");
        }

        void ChronoBuild()
        {
            if (_chStrip == null) return;
            DateTime now = DateTime.Now;
            DateTime to = ChronoArchive.TruncMin(now).AddMinutes(1);
            DateTime from = to.AddMinutes(-ChronoSpanMin(_chRange));
            DateTime lo = ChronoArchive.TruncMin(from), hi = ChronoArchive.TruncMin(now);

            if (_chLive || _chSel == DateTime.MinValue) _chSel = hi;
            if (_chSel < lo) _chSel = lo;
            if (_chSel > hi) _chSel = hi;

            List<ChronoMinute> all = ChronoArchive.Minutes();
            var items = new List<ChronoMinute>();
            foreach (ChronoMinute cm in all)
                if (cm.Start >= lo && cm.Start <= to) items.Add(cm);

            // маркеры тревог и событий Windows
            _chMarks.Clear();
            try
            {
                foreach (AlertEntry e in AlertLog.Recent(100))
                    if (e.Time >= from && e.Time <= now.AddMinutes(1))
                        _chMarks.Add(new ChronoMark { Time = e.Time, Sev = e.Level >= 2 ? 2 : 1 });
                List<WinEvent> evs = WinEvents.Items;
                if (evs != null)
                {
                    int n = 0;
                    foreach (WinEvent ev in evs)
                    {
                        if (ev.Time < from || ev.Time > now.AddMinutes(1)) continue;
                        _chMarks.Add(new ChronoMark { Time = ev.Time, Sev = 0 });
                        if (++n >= 150) break;
                    }
                }
                try
                {
                    foreach (WinUpdate wu in UpdateImpact.Items())
                        if (wu.Time >= from && wu.Time <= now.AddMinutes(1))
                            _chMarks.Add(new ChronoMark { Time = wu.Time, Sev = 0 });
                }
                catch { }
            }
            catch { }

            _chStrip.SetData(from, to, items, _chSel);
            _chStrip.SetExtras(_chMarks, _chMetric);
            if (_chRangeRefresh != null) _chRangeRefresh();
            if (_chMetricRefresh != null) _chMetricRefresh();
            if (_chCmpBtnText != null) _chCmpBtnText.Text = _chCompare ? Lang.S("Скрыть сравнение", "Hide comparison") : Lang.S("Сравнить со вчера", "Compare with yesterday");
            if (_chVerdict != null)
            {
                string v = IncidentAnalyzer.LiveVerdict;
                if (string.IsNullOrEmpty(v))
                    SetText(_chVerdict, Lang.S("Сейчас: собираю данные…", "Now: collecting data…"));
                else
                    SetText(_chVerdict, Lang.S("Сейчас: ", "Now: ") + v);
                string vc = IncidentAnalyzer.LiveSev >= 2 ? Theme.WarnColor : IncidentAnalyzer.LiveSev == 1 ? Theme.BattMidColor : Theme.TextMid;
                _chVerdict.Foreground = Theme.B(vc);
            }
            ChronoShow(_chSel, items.Count);
            ChronoCompareUpdate(from, to, all);
        }

        void ChronoCompareUpdate(DateTime from, DateTime to, List<ChronoMinute> all)
        {
            if (_chCmpText == null) return;
            if (!_chCompare) { _chCmpText.Visibility = Visibility.Collapsed; return; }
            _chCmpText.Visibility = Visibility.Visible;

            DateTime yFrom = from.AddDays(-1), yTo = to.AddDays(-1);
            int nNow = 0, nY = 0;
            double cpuN = 0, ramN = 0, cpuY = 0, ramY = 0, cpuMaxN = 0, cpuMaxY = 0;
            foreach (ChronoMinute cm in all)
            {
                if (cm.Start >= from && cm.Start <= to)
                {
                    nNow++; cpuN += cm.CpuAvg; ramN += cm.RamAvg; if (cm.CpuMax > cpuMaxN) cpuMaxN = cm.CpuMax;
                }
                if (cm.Start >= yFrom && cm.Start <= yTo)
                {
                    nY++; cpuY += cm.CpuAvg; ramY += cm.RamAvg; if (cm.CpuMax > cpuMaxY) cpuMaxY = cm.CpuMax;
                }
            }
            if (nNow == 0)
            {
                SetText(_chCmpText, Lang.S("Сравнение: за текущий период ещё нет данных.", "Comparison: no data for the current period yet."));
                return;
            }
            if (nY == 0)
            {
                SetText(_chCmpText, Lang.S("Вчера в этот же период данных нет: архив хранит последние двое суток, пока виджет работал.", "No data for yesterday at the same time: the archive keeps the last two days while the widget was running."));
                return;
            }
            double cN = cpuN / nNow, cY = cpuY / nY, rN = ramN / nNow, rY = ramY / nY;
            string s = Lang.S("Вчера в этот же период: ЦП ср ", "Yesterday, same period: CPU avg ") + ChNum(cY, "0") + "%"
                + Lang.S(" (сегодня ", " (today ") + ChNum(cN, "0") + "%, " + ChNum(cN - cY, "+0;-0;0") + ")"
                + Lang.S(" · ОЗУ ср ", " · RAM avg ") + ChNum(rY, "0") + "% (" + Lang.S("сегодня ", "today ") + ChNum(rN, "0") + "%, " + ChNum(rN - rY, "+0;-0;0") + ")"
                + Lang.S(" · пик ЦП ", " · CPU peak ") + ChNum(cpuMaxY, "0") + "% (" + Lang.S("сегодня ", "today ") + ChNum(cpuMaxN, "0") + "%)";
            try
            {
                ChronoPoint yp = ChronoArchive.PointAt(_chSel.AddDays(-1));
                if (yp != null)
                {
                    ChronoPoint cp = ChronoArchive.PointAt(_chSel);
                    if (cp != null)
                        s += "\n" + _chSel.ToString("HH:mm", CultureInfo.CurrentCulture) + Lang.S(": ЦП ", ": CPU ") + ChNum(cp.CpuAvg, "0") + "% / "
                            + Lang.S("вчера ", "yesterday ") + ChNum(yp.CpuAvg, "0") + "%, " + Lang.S("ОЗУ ", "RAM ") + ChNum(cp.RamAvg, "0") + "% / "
                            + Lang.S("вчера ", "yesterday ") + ChNum(yp.RamAvg, "0") + "%";
                }
            }
            catch { }
            SetText(_chCmpText, s);
        }

        static string ChNum(double v, string fmt) { return v.ToString(fmt, CultureInfo.CurrentCulture); }

        void ChronoShow(DateTime sel, int minutesInRange)
        {
            _chBuiltMinute = sel;
            _chBuiltAt = DateTime.Now;
            ChronoPoint cp = ChronoArchive.PointAt(sel);

            if (_chStatus != null)
            {
                SetText(_chStatus, Lang.S("Выбрано: ", "Selected: ") + sel.ToString("HH:mm", CultureInfo.CurrentCulture) + "   ·   " + ChronoRangeText() + "   ·   " + (_chLive ? Lang.S("идёт сейчас", "live") : Lang.S("остановлено", "paused")));
            }
            if (_chHint != null)
            {
                SetText(_chHint, _chRange <= 1
                    ? Lang.S("Короткие периоды — по секундам из кольца; красные и оранжевые отметки вверху — минуты выше порога, цветные штрихи внизу — тревоги и события Windows", "Short ranges are per second from the ring; red and orange marks on top are minutes above thresholds, coloured ticks at the bottom are alerts and Windows events")
                    : Lang.S("Новые минуты накапливаются, пока работает виджет; последние 15 минут — по секундам, остальное — по минутам; колесо мыши меняет масштаб", "New minutes are collected while the widget runs; the last 15 minutes are per second, the rest per minute; the mouse wheel zooms"));
            }

            if (cp == null)
            {
                _chEmpty.Text = minutesInRange == 0 && _chRange <= 1 && BlackBox.RingSpanSec < 5
                    ? Lang.S("Данных ещё нет: подождите пару секунд после запуска.", "No data yet: wait a couple of seconds after startup.")
                    : Lang.S("За эту минуту виджет не работал или данных нет. Выберите минуту с данными на ленте.", "The widget was not running in this minute or there is no data. Pick a minute with data on the strip.");
                _chEmpty.Visibility = Visibility.Visible;
                SetText(_chTime, sel.ToString("HH:mm · dd.MM.yyyy", CultureInfo.CurrentCulture));
                SetText(_chSum, Lang.S("Данных нет", "No data"));
                SetText(_chMetrics, "");
                _chProcTable.SetItems(new object[0]);
                _chProcHost.Visibility = Visibility.Collapsed;
                _chProcEmpty.Visibility = Visibility.Collapsed;
                _chNotesList.Children.Clear();
                ChronoShowIncidents();
                return;
            }
            _chEmpty.Visibility = Visibility.Collapsed;

            SetText(_chTime, sel.ToString("HH:mm", CultureInfo.CurrentCulture) + " · " + sel.ToString("dd.MM.yyyy", CultureInfo.CurrentCulture) + "   ·   "
                + (cp.Precise ? Lang.S("по секундам, замеров: ", "per second, samples: ") : Lang.S("по минуте, замеров: ", "per minute, samples: ")) + cp.Samples);
            SetText(_chSum, Lang.S("ЦП ", "CPU ") + ChNum(cp.CpuAvg, "0") + "%  ·  " + Lang.S("ОЗУ ", "RAM ") + ChNum(cp.RamAvg, "0") + "%  ·  "
                + Lang.S("диск ", "disk ") + ChNum(cp.DiskAvg, "0") + "%  ·  " + Lang.S("сеть ", "net ") + ChNum(cp.NetAvg, "0.0") + Lang.S(" МБ/с", " MB/s"));

            string m = "";
            m += Lang.S("ЦП: среднее ", "CPU: avg ") + ChNum(cp.CpuAvg, "0") + "%, " + Lang.S("пик ", "peak ") + ChNum(cp.CpuMax, "0") + "%\n";
            m += Lang.S("ОЗУ: среднее ", "RAM: avg ") + ChNum(cp.RamAvg, "0") + "%, " + Lang.S("пик ", "peak ") + ChNum(cp.RamMax, "0") + "%\n";
            m += cp.GpuMax > 0
                ? Lang.S("ГП: среднее ", "GPU: avg ") + ChNum(cp.GpuAvg, "0") + "%, " + Lang.S("пик ", "peak ") + ChNum(cp.GpuMax, "0") + "%\n"
                : Lang.S("ГП: нет данных", "GPU: no data") + "\n";
            m += Lang.S("Диск: среднее ", "Disk: avg ") + ChNum(cp.DiskAvg, "0") + "%, " + Lang.S("пик ", "peak ") + ChNum(cp.DiskMax, "0") + "%\n";
            m += Lang.S("Сеть: среднее ", "Net: avg ") + ChNum(cp.NetAvg, "0.0") + Lang.S(" МБ/с, пик ", " MB/s, peak ") + ChNum(cp.NetMax, "0.0") + Lang.S(" МБ/с", " MB/s") + "\n";
            if (cp.Mhz > 0) m += Lang.S("Частота ЦП: ", "CPU clock: ") + ChNum(cp.Mhz / 1000.0, "0.00") + Lang.S(" ГГц", " GHz");
            SetText(_chMetrics, m);

            // процессы: сначала по загрузке ЦП, если её нет — по памяти
            var procs = new List<ChronoProc>(cp.Procs);
            bool anyCpu = false;
            foreach (ChronoProc p in procs) if (p.Cpu >= 0.3) { anyCpu = true; break; }
            if (anyCpu) procs.Sort(delegate(ChronoProc a, ChronoProc b) { return b.Cpu.CompareTo(a.Cpu); });
            else procs.Sort(delegate(ChronoProc a, ChronoProc b) { return b.RamMb.CompareTo(a.RamMb); });
            if (procs.Count > 8) procs.RemoveRange(8, procs.Count - 8);

            if (procs.Count == 0)
            {
                _chProcTable.SetItems(new object[0]);
                _chProcHost.Visibility = Visibility.Collapsed;
                _chProcEmpty.Text = Lang.S("Нет данных о процессах за эту минуту", "No process data for this minute");
                _chProcEmpty.Visibility = Visibility.Visible;
            }
            else
            {
                var rows = new List<object>();
                foreach (ChronoProc p in procs) rows.Add(p);
                _chProcHost.Visibility = Visibility.Visible;
                _chProcEmpty.Visibility = Visibility.Collapsed;
                _chProcTable.SetItems(rows);
            }

            ChronoShowIncidents();

            // тревоги и события
            _chNotesList.Children.Clear();
            if (cp.Notes.Count == 0)
            {
                TextBlock none = Small(10.5, cMid);
                none.Text = Lang.S("Тревог и событий Windows в эту минуту нет", "No alerts or Windows events in this minute");
                none.TextWrapping = TextWrapping.Wrap;
                _chNotesList.Children.Add(none);
            }
            else
            {
                foreach (string note in cp.Notes)
                {
                    TextBlock tb = Small(10.5, cLabel);
                    tb.Text = note;
                    tb.TextWrapping = TextWrapping.Wrap;
                    tb.Margin = new Thickness(0, 0, 0, 3);
                    _chNotesList.Children.Add(tb);
                }
            }
        }

        void ChronoShowIncidents()
        {
            if (_chIncList == null) return;
            _chIncList.Children.Clear();
            List<Incident> list = IncidentAnalyzer.Recent(6);
            if (list.Count == 0)
            {
                TextBlock none = Small(10.5, cMid);
                none.Text = Lang.S("Подтверждённых инцидентов пока не было", "No confirmed incidents yet");
                none.TextWrapping = TextWrapping.Wrap;
                _chIncList.Children.Add(none);
                return;
            }
            foreach (Incident inc in list)
            {
                string time = inc.Start.ToString("HH:mm", CultureInfo.CurrentCulture);
                string dur;
                if (inc.Active) dur = Lang.S("идёт сейчас", "now");
                else
                {
                    double sec = Math.Max(1, (inc.End - inc.Start).TotalSeconds);
                    dur = sec >= 60 ? Math.Round(sec / 60.0).ToString("0", CultureInfo.CurrentCulture) + Lang.S(" мин", " min")
                                    : Math.Round(sec).ToString("0", CultureInfo.CurrentCulture) + Lang.S(" с", " s");
                }
                TextBlock tb = Small(10.5, inc.Severity >= 2 ? Theme.WarnColor : Theme.BattMidColor);
                tb.Text = time + " · " + dur + " · " + inc.Verdict;
                tb.TextWrapping = TextWrapping.Wrap;
                tb.Margin = new Thickness(0, 0, 0, 4);
                _chIncList.Children.Add(tb);
            }
        }

        GridColumn[] ChronoProcColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Процесс", "Process"), Width = 180, Min = 90, Flex = true,
                    Text = delegate(object o) { ChronoProc p = (ChronoProc)o; return p.Name + (p.Count > 1 ? " ×" + p.Count : ""); },
                    Color = delegate(object o) { return Theme.TextHi; } },
                new GridColumn { Title = Lang.S("ЦП", "CPU"), Width = 66, Min = 44, Right = true,
                    Text = delegate(object o) { ChronoProc p = (ChronoProc)o; return p.Cpu >= 0.05 ? ChNum(p.Cpu, "0.#") + "%" : "—"; },
                    Compare = delegate(object a, object b) { return ((ChronoProc)a).Cpu.CompareTo(((ChronoProc)b).Cpu); } },
                new GridColumn { Title = Lang.S("ОЗУ", "RAM"), Width = 82, Min = 50, Right = true,
                    Text = delegate(object o) { ChronoProc p = (ChronoProc)o; return p.RamMb >= 1024 ? ChNum(p.RamMb / 1024.0, "0.0") + Lang.S(" ГБ", " GB") : ChNum(p.RamMb, "0") + Lang.S(" МБ", " MB"); },
                    Compare = delegate(object a, object b) { return ((ChronoProc)a).RamMb.CompareTo(((ChronoProc)b).RamMb); } },
                new GridColumn { Title = Lang.S("Диск", "Disk"), Width = 92, Min = 50, Right = true,
                    Text = delegate(object o) { ChronoProc p = (ChronoProc)o; return p.IoMBs >= 0.05 ? ChNum(p.IoMBs, "0.0") + Lang.S(" МБ/с", " MB/s") : "—"; },
                    Compare = delegate(object a, object b) { return ((ChronoProc)a).IoMBs.CompareTo(((ChronoProc)b).IoMBs); } }
            };
        }
    }
}
