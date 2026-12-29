// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SysWidget
{
    /// <summary>
    /// «Мониторинг»: пункты прямо на линиях рамок («ЦП», «‹ 1 мин ›»,
    /// «фильтр», «‹ ЦП ›», «завершить»), графики из точек во всю ширину без осей (ЦП ▲ / ГП ▼, загрузка ▲ /
    /// отдача ▼), ядра с мини-графиками в своей рамке, ОЗУ и диски в отдельных рамках рядом,
    /// шкалы из квадратов с градиентом, список процессов с мини-графиком ЦП и выбором строки.
    /// Поля и обновление значений — в DashboardBody.
    /// </summary>
    public sealed partial class Dashboard
    {
        TermBorder _cpuCard, _coresCard, _gpuCard, _netCard, _procCard, _ramCard;
        TermSeg _segPeriod, _segUptime, _segCoresName, _segCoresFreq, _segGpuName, _segNetConn, _segFilter, _segSort, _segRev, _segCount, _segInfo, _segKill, _segRamSpec;
        readonly List<SparkRing> _coreHist = new List<SparkRing>();
        FrameworkElement _topCtl;
        readonly Dictionary<string, SparkRing> _topHist = new Dictionary<string, SparkRing>(StringComparer.OrdinalIgnoreCase);
        string _topSel;
        int _topTotal;
        TextBlock _netRxTop, _netTxTop, _netRxDay, _netTxDay;
        sealed class GpuEngRowUi { public FrameworkElement Root; public TextBlock Val; public MeterBar Meter; }
        readonly List<GpuEngRowUi> _gpuEngRows = new List<GpuEngRowUi>();
        TextBlock _gpuEngines, _cpuTopo;

        const double BGap = 4;      // зазор между рамками: рамки стоят почти вплотную

        static TermSeg Seg(string text, bool bold)
        {
            var s = new TermSeg(text);
            s.Bold = bold;
            return s;
        }

        static TermSeg Btn(string text, int align, bool bottom, Action click)
        {
            var s = new TermSeg(text);
            s.Align = align;
            s.Bottom = bottom;
            s.Click = click;
            return s;
        }

        static TermBorder InnerBox(Thickness pad)
        {
            var b = new TermBorder();
            b.Background = Theme.B(cCard);
            b.BorderBrush = Theme.B(Theme.StrokeStrong);
            b.BorderThickness = new Thickness(0);
            b.CornerRadius = new CornerRadius(Theme.RadiusCard);
            b.Padding = pad;
            return b;
        }

        static void SetSegText(TermBorder card, TermSeg seg, string text)
        {
            text = text ?? "";
            if (seg == null || seg.Text == text) return;
            seg.Text = text;
            if (card != null) card.RefreshSegs();
        }

        void BuildBodyConsole()
        {
            _builtSlots = _w.DashSlots;
            _coreRows.Clear();
            _coresBuilt = -1;
            _coreHist.Clear();
            _diskRows.Clear();
            if (_win != null) _win.MinWidth = Math.Min(960, SystemParameters.WorkArea.Width - 20);

            var host = new Grid();
            _cpuRow = new RowDefinition { Height = GridLength.Auto, MinHeight = 250 };      // по содержимому: графики не растягиваются на лишнюю высоту
            _midRow = new RowDefinition { Height = new GridLength(1.0, GridUnitType.Star), MinHeight = 445 };
            host.RowDefinitions.Add(_cpuRow);
            host.RowDefinitions.Add(_midRow);
            host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(BGap) });
            host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.08, GridUnitType.Star) });
            host.Margin = new Thickness(10, 8, 10, 8);
            _host = host;
            _scroll.Content = _host;

            // сверху два блока: слева ЦП (график + ядра), справа ГП (график + видеопамять)
            FrameworkElement cpu = BuildCpuPanelConsole();
            Grid.SetRow(cpu, 0);
            Grid.SetColumn(cpu, 0);
            host.Children.Add(cpu);
            FrameworkElement gpu = BuildGpuPanelConsole();
            Grid.SetRow(gpu, 0);
            Grid.SetColumn(gpu, 2);
            host.Children.Add(gpu);

            var left = new Grid();
            left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.0, GridUnitType.Star), MinHeight = 205 });
            left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(BGap) });
            left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0.85, GridUnitType.Star), MinHeight = 170 });
            // ОЗУ и ДИСКИ — две отдельные рамки рядом, как ЦП и ГП
            var md = new Grid();
            md.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            md.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(BGap) });
            md.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.12, GridUnitType.Star) });
            FrameworkElement ram = BuildRamPanelConsole();
            md.Children.Add(ram);
            FrameworkElement disks = BuildDisksPanelConsole(_w.DashDiskCount);
            Grid.SetColumn(disks, 2);
            md.Children.Add(disks);
            Grid.SetRow(md, 0);
            left.Children.Add(md);
            FrameworkElement net = BuildNetPanelConsole();
            Grid.SetRow(net, 2);
            left.Children.Add(net);
            left.Margin = new Thickness(0, BGap, 0, 0);
            Grid.SetRow(left, 1);
            host.Children.Add(left);

            FrameworkElement proc = BuildProcPanelConsole();
            proc.Margin = new Thickness(0, BGap, 0, 0);
            Grid.SetRow(proc, 1);
            Grid.SetColumn(proc, 2);
            host.Children.Add(proc);

            _healthAt = DateTime.MinValue;
            ApplyDensity();
            StartHealthScans();
            ScheduleFit();
        }

        // ------------------------------------------------------------ ЦП

        static readonly int[] UpdateMsChoices = { 100, 250, 500, 1000, 2000, 5000 };

        string PeriodSegText()
        {
            return "‹ " + Prefs.UpdateMs.ToString(Inv) + " " + Lang.S("МС", "MS") + " ›";
        }

        /// <summary>Следующее значение частоты обновления по кругу: метрики, графики и список процессов.</summary>
        void CycleUpdateMs()
        {
            int cur = Prefs.UpdateMs, at = 0, best = int.MaxValue;
            for (int i = 0; i < UpdateMsChoices.Length; i++)
            {
                int d = Math.Abs(UpdateMsChoices[i] - cur);
                if (d < best) { best = d; at = i; }
            }
            int next = UpdateMsChoices[(at + 1) % UpdateMsChoices.Length];
            _w.SetUpdateMs(next);
            if (_cpuCard != null) SetSegText(_cpuCard, _segPeriod, PeriodSegText());
            if (_w.LastStats != null) Refresh(_w.LastStats);
        }

        /// <summary>Частота обновления изменилась: сбросить таймеры списка процессов, чтобы он обновился на ближайшем тике.</summary>
        public void UpdateMsChanged()
        {
            _topAt = DateTime.MinValue;
            if (_procTimer != null) _procTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(100, Prefs.UpdateMs));
            if (_cpuCard != null) SetSegText(_cpuCard, _segPeriod, PeriodSegText());
        }

        TermBorder BuildCpuPanelConsole()
        {
            TermBorder card = CardBox(new Thickness(10, 8, 10, 6));
            _cpuCard = card;
            _segPeriod = Btn(PeriodSegText(), 2, false, delegate { CycleUpdateMs(); });
            _segUptime = new TermSeg("") { Bottom = true };
            card.SetSegs(new[] { Seg(Lang.S("ЦП", "CPU"), true), _segPeriod, _segUptime });

            var g = new Grid();
            card.Child = g;
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(400) });

            _cpuGraph = new DotGraph();
            _cpuGraph.Mirror = true;
            _cpuGraph.When = delegate(int back) { return When(back); };
            g.Children.Add(_cpuGraph);
            _cpuUptime = null;

            // блок ядер — своя рамка: модель на линии слева, частота и мощность справа (как «i5-8250U … 900 MHz»)
            TermBorder box = InnerBox(new Thickness(10, 15, 10, 5));
            _coresCard = box;
            _segCoresName = Seg("", true);
            _segCoresFreq = Seg("", false);
            _segCoresFreq.Align = 2;
            box.SetSegs(new[] { _segCoresName, _segCoresFreq });
            box.VerticalAlignment = VerticalAlignment.Stretch;
            Grid.SetColumn(box, 2);
            g.Children.Add(box);
            var sp = new StackPanel();
            box.Child = sp;
            _cpuName = Small(10.5, cLabel);       // текст уходит на линию рамки (UpdateConsole)
            _cpuFreq = Small(10.5, cHi);

            TextBlock tl;
            FrameworkElement total = MeterLine(Lang.S("ЦП", "CPU"), 30, 92, out tl, out _cpuTotalMeter, out _cpuTotalPct);
            tl.FontWeight = FontWeights.SemiBold;
            tl.Foreground = Theme.B(cAccent);
            total.Margin = new Thickness(0, 0, 0, 3);
            sp.Children.Add(total);

            _coresHost = new Grid();
            sp.Children.Add(_coresHost);

            // состав процессора слева, Load avg справа — одной строкой под ядрами
            var lo = new Grid();
            lo.Margin = new Thickness(0, 3, 0, 0);
            lo.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            lo.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _cpuTopo = Small(9.5, cMid);
            _cpuTopo.VerticalAlignment = VerticalAlignment.Center;
            _cpuTopo.TextTrimming = TextTrimming.CharacterEllipsis;
            lo.Children.Add(_cpuTopo);
            _cpuLoadAvg = Small(10, cMid);
            _cpuLoadAvg.TextAlignment = TextAlignment.Right;
            _cpuLoadAvg.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_cpuLoadAvg, 1);
            lo.Children.Add(_cpuLoadAvg);
            sp.Children.Add(lo);
            EnsureCoresConsole(0);
            return card;
        }

        /// <summary>
        /// Блок ГП: слева график загрузки, справа рамка «загрузка / видеопамять / свободно», движки и процессы ГП;
        /// на верхней линии — название адаптера.
        /// </summary>
        TermBorder BuildGpuPanelConsole()
        {
            TermBorder card = CardBox(new Thickness(10, 8, 10, 6));
            _gpuCard = card;
            _segGpuName = Seg("", false);
            _segGpuName.Align = 2;
            _segGpuName.Color = Theme.TextMid;
            card.SetSegs(new[] { Seg(Lang.S("ГП", "GPU"), true), _segGpuName });

            var g = new Grid();
            card.Child = g;
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(360) });

            _gpuGraph = new DotGraph();
            _gpuGraph.Mirror = true;
            _gpuGraph.When = delegate(int back) { return When(back); };
            g.Children.Add(_gpuGraph);

            TermBorder box = InnerBox(new Thickness(10, 15, 10, 5));
            box.VerticalAlignment = VerticalAlignment.Stretch;
            Grid.SetColumn(box, 2);
            g.Children.Add(box);
            var root = new StackPanel();
            box.Child = root;
            _gpuStats = root;
            _gpuName = Small(10.5, cLabel);       // текст уходит на линию рамки (UpdateConsole)

            TextBlock gl;
            FrameworkElement load = MeterLine(Lang.S("ГП", "GPU"), 30, 90, out gl, out _gpuLoadMeter, out _gpuLoadVal);
            gl.FontWeight = FontWeights.SemiBold;
            gl.Foreground = Theme.B(cAccent);
            load.Margin = new Thickness(0, 0, 0, 3);
            _gpuLoadLine = load;
            root.Children.Add(load);

            TextBlock vl;
            FrameworkElement vram = MeterLine(Lang.S("Видеопамять", "VRAM"), 110, 90, out vl, out _gpuVramMeter, out _gpuVramVal);
            vram.Margin = new Thickness(0, 4, 0, 2);
            _gpuVramLine = vram;
            root.Children.Add(vram);

            TextBlock fl;
            FrameworkElement free = MeterLine(Lang.S("Свободно", "Free"), 110, 90, out fl, out _gpuFreeMeter, out _gpuFreeVal);
            _gpuFreeLine = free;
            root.Children.Add(free);

            // вендорские счётчики ГП (NVML у NVIDIA, ADL у AMD, WDDM): строки появляются, когда карта их отдаёт;
            // подпись шире (110), чтобы «Частота памяти» влезала целиком
            TextBlock tpl, ckl, mkl, fnl;
            _gpuTempLine = MeterLine(Lang.S("Температура", "Temperature"), 110, 90, out tpl, out _gpuTempMeter, out _gpuTempVal);
            _gpuTempLine.Margin = new Thickness(0, 4, 0, 1);
            _gpuTempLine.Visibility = Visibility.Collapsed;
            root.Children.Add(_gpuTempLine);

            _gpuCoreLine = MeterLine(Lang.S("Частота ядра", "Core clock"), 110, 90, out ckl, out _gpuCoreMeter, out _gpuCoreVal);
            _gpuCoreLine.Margin = new Thickness(0, 1, 0, 1);
            _gpuCoreLine.Visibility = Visibility.Collapsed;
            root.Children.Add(_gpuCoreLine);

            _gpuMemLine = MeterLine(Lang.S("Частота памяти", "Mem clock"), 110, 90, out mkl, out _gpuMemMeter, out _gpuMemVal);
            _gpuMemLine.Margin = new Thickness(0, 1, 0, 1);
            _gpuMemLine.Visibility = Visibility.Collapsed;
            root.Children.Add(_gpuMemLine);

            _gpuFanLine = MeterLine(Lang.S("Кулер", "Fan"), 110, 90, out fnl, out _gpuFanMeter, out _gpuFanVal);
            _gpuFanLine.Margin = new Thickness(0, 1, 0, 4);
            _gpuFanLine.Visibility = Visibility.Collapsed;
            root.Children.Add(_gpuFanLine);

            _gpuEngines = Small(9.5, cMid);
            _gpuEngines.Margin = new Thickness(0, 5, 0, 1);
            _gpuEngines.Text = Lang.S("Движки:", "Engines:");
            root.Children.Add(_gpuEngines);
            // шкалы по типам движков ГП: 3D, копирование, декод/кодек видео, вычисления
            _gpuEngRows.Clear();
            for (int i = 0; i < 5; i++)
            {
                TextBlock el, ev;
                MeterBar em;
                FrameworkElement line = MeterLine(GpuEngineLabel(i), 90, 90, out el, out em, out ev);
                line.Margin = new Thickness(0, 1, 0, 1);
                root.Children.Add(line);
                _gpuEngRows.Add(new GpuEngRowUi { Root = line, Val = ev, Meter = em });
            }
            return card;
        }

        static string GpuEngineLabel(int i)
        {
            switch (i)
            {
                case 0: return "3D";
                case 1: return Lang.S("Копирование", "Copy");
                case 2: return Lang.S("Декод видео", "Video decode");
                case 3: return Lang.S("Кодек видео", "Video encode");
                default: return Lang.S("Вычисления", "Compute");
            }
        }

        /// <summary>Загрузка ГП по типам движков (максимум по адаптерам) в порядке шкал GpuEngineLabel.</summary>
        static void EngineValues(SysStats s, double[] v)
        {
            for (int i = 0; i < v.Length; i++) v[i] = 0;
            foreach (KeyValuePair<string, double> kv in s.GpuEngines)
            {
                string u = kv.Key.ToUpperInvariant();
                int k = -1;
                if (u == "3D") k = 0;
                else if (u.IndexOf("VIDEODECODE") >= 0) k = 2;
                else if (u.IndexOf("VIDEOENCODE") >= 0) k = 3;
                else if (u.IndexOf("COMPUTE") >= 0) k = 4;
                else if (u.IndexOf("COPY") >= 0) k = 1;
                if (k < 0) continue;
                double val = Math.Max(0, Math.Min(100.0, kv.Value));
                if (val > v[k]) v[k] = val;
            }
        }

        /// <summary>Ядра: «C0 ⣀⣠⣤ 8% 2.30 ГГц» в две колонки с чертой между ними.</summary>
        void EnsureCoresConsole(int n)
        {
            if (_coresBuilt == n) return;
            _coresBuilt = n;
            _coresHost.Children.Clear();
            _coresHost.ColumnDefinitions.Clear();
            _coresHost.RowDefinitions.Clear();
            _coreRows.Clear();
            _coreHist.Clear();
            if (n <= 0) return;
            int cols = n > 4 ? 2 : 1;
            int rows = (n + cols - 1) / cols;
            for (int r = 0; r < rows; r++) _coresHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int c = 0; c < cols; c++)
            {
                if (c > 0) _coresHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(13) });
                _coresHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            }
            if (cols > 1)
            {
                var sep = new Border();
                sep.Width = 1;
                sep.Background = Theme.B(Theme.StrokeStrong);
                sep.HorizontalAlignment = HorizontalAlignment.Center;
                Grid.SetColumn(sep, 1);
                Grid.SetRowSpan(sep, rows);
                _coresHost.Children.Add(sep);
            }
            for (int c = 0; c < cols; c++)
            {
                for (int r = 0; r < rows; r++)
                {
                    int i = c * rows + r;
                    if (i >= n) break;
                    var row = new Grid();
                    row.Margin = new Thickness(0, 0, 0, 1);
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
                    TextBlock lab = Small(10, cLabel);
                    lab.Text = "C" + i;
                    lab.VerticalAlignment = VerticalAlignment.Center;
                    var spark = new DotSpark();
                    spark.Height = 10;
                    spark.Margin = new Thickness(0, 0, 2, 0);
                    TextBlock pct = Small(10, cHi);
                    pct.FontFamily = new FontFamily(Theme.FontNum);
                    pct.TextAlignment = TextAlignment.Right;
                    pct.VerticalAlignment = VerticalAlignment.Center;
                    TextBlock freq = Small(9.5, cMid);
                    freq.FontFamily = new FontFamily(Theme.FontNum);
                    freq.TextAlignment = TextAlignment.Right;
                    freq.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(lab, 0); Grid.SetColumn(spark, 1); Grid.SetColumn(pct, 2); Grid.SetColumn(freq, 3);
                    row.Children.Add(lab); row.Children.Add(spark); row.Children.Add(pct); row.Children.Add(freq);
                    Grid.SetColumn(row, c * 2);
                    Grid.SetRow(row, r);
                    _coresHost.Children.Add(row);
                    var cu = new CoreRowUi();
                    cu.Label = lab;
                    cu.Pct = pct;
                    cu.Freq = freq;
                    cu.Spark = spark;
                    _coreRows.Add(cu);
                }
            }
            for (int i = 0; i < n; i++) _coreHist.Add(new SparkRing(60));
        }

        // ------------------------------------------------------------ ОЗУ + ДИСКИ

        // ------------------------------------------------------------ ОЗУ и ДИСКИ (отдельные рамки)

        TermBorder BuildRamPanelConsole()
        {
            TermBorder card = CardBox(new Thickness(10, 8, 10, 6));
            _ramCard = card;
            _ramSpec = null;
            _segRamSpec = Seg("", false);
            _segRamSpec.Align = 2;
            _segRamSpec.Color = Theme.TextMid;
            card.SetSegs(new[] { Seg(Lang.S("ОЗУ", "MEM"), true), _segRamSpec });
            var ram = new StackPanel();
            card.Child = ram;

            _ramTotal = StatLineConsole(ram, Lang.S("Всего:", "Total:"), false, false);
            _ramTotal.Label.FontWeight = FontWeights.SemiBold;
            _ramUsed = StatLineConsole(ram, Lang.S("Занято:", "Used:"), true, false);
            _ramAvail = StatLineConsole(ram, Lang.S("Доступно:", "Available:"), true, false);
            _ramCache = StatLineConsole(ram, Lang.S("Кэш:", "Cached:"), true, false);
            _ramFree = StatLineConsole(ram, Lang.S("Свободно:", "Free:"), true, false);
            _ramCommit = StatLineConsole(ram, Lang.S("Выделено:", "Committed:"), true, false);
            return card;
        }

        TermBorder BuildDisksPanelConsole(int nd)
        {
            TermBorder card = CardBox(new Thickness(10, 8, 10, 6));
            card.SetSegs(new[] { Seg(Lang.S("ДИСКИ", "DISKS"), true) });
            var dk = new StackPanel();
            card.Child = dk;
            BuildDiskRowsConsole(dk, nd);
            return card;
        }

        /// <summary>Строка ОЗУ: «Used:──────── 6.08 GiB», под ней шкала во всю ширину и процент справа.</summary>
        BarRow StatLineConsole(StackPanel sp, string label, bool withBar, bool invert)
        {
            var r = new BarRow();
            var wrap = new StackPanel();
            wrap.Margin = new Thickness(0, 0, 0, 1);
            var line = new Grid();
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            r.Label = Small(10.5, cLabel);
            r.Label.Text = label;
            r.Label.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(r.Label);
            var leader = new Border();
            leader.Height = 1;
            leader.Background = Theme.B(Theme.Stroke);
            leader.VerticalAlignment = VerticalAlignment.Center;
            leader.Margin = new Thickness(5, 1, 5, 0);
            Grid.SetColumn(leader, 1);
            line.Children.Add(leader);
            r.Value = Small(10.5, cHi);
            r.Value.FontFamily = new FontFamily(Theme.FontNum);
            r.Value.TextAlignment = TextAlignment.Right;
            r.Value.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(r.Value, 2);
            line.Children.Add(r.Value);
            wrap.Children.Add(line);
            if (withBar)
            {
                var bar = new Grid();
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
                r.Meter = new MeterBar();
                r.Meter.Height = 8;
                r.Meter.Invert = invert;
                bar.Children.Add(r.Meter);
                r.Pct = Small(10, cMid);
                r.Pct.TextAlignment = TextAlignment.Right;
                r.Pct.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(r.Pct, 1);
                bar.Children.Add(r.Pct);
                wrap.Children.Add(bar);
            }
            r.Root = wrap;
            sp.Children.Add(wrap);
            return r;
        }

        /// <summary>
        /// Диски: внутри общей рамки «ДИСКИ» каждый накопитель — в своей рамке, как блок ядер у ЦП.
        /// На верхней линии рамки накопителя: название («C: · SSD») слева и «производитель · модель»
        /// справа; объём («476 ГБ») — первой строкой внутри.
        /// </summary>
        void BuildDiskRowsConsole(StackPanel sp, int nd)
        {
            _diskRows.Clear();
            for (int i = 0; i < nd; i++)
            {
                var ui = new DiskRowUi();
                if (i > 0)
                {
                    var gap = new Border();
                    gap.Height = BGap;
                    sp.Children.Add(gap);
                }
                TermBorder box = InnerBox(new Thickness(10, 15, 10, 5));
                ui.Frame = box;
                ui.SegName = Seg("", true);
                ui.SegModel = Seg("", false);
                ui.SegModel.Align = 2;
                ui.SegModel.Color = Theme.TextMid;
                box.SetSegs(new[] { ui.SegName, ui.SegModel });
                var wrap = new StackPanel();
                box.Child = wrap;
                ui.Root = box;

                // объём: «──────── 476 ГБ» (название диска ушло на линию рамки)
                var totalRow = new Grid();
                totalRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                totalRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var leader = new Border();
                leader.Height = 1;
                leader.Background = Theme.B(Theme.Stroke);
                leader.VerticalAlignment = VerticalAlignment.Center;
                leader.Margin = new Thickness(0, 1, 6, 0);
                totalRow.Children.Add(leader);
                ui.Total = Small(10.5, cHi);
                ui.Total.FontFamily = new FontFamily(Theme.FontNum);
                ui.Total.TextAlignment = TextAlignment.Right;
                ui.Total.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(ui.Total, 1);
                totalRow.Children.Add(ui.Total);
                wrap.Children.Add(totalRow);

                var io = new Grid();
                io.Margin = new Thickness(0, 1, 0, 1);
                io.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
                io.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                io.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                ui.IoLabel = Small(10, cLabel);
                ui.IoLabel.VerticalAlignment = VerticalAlignment.Center;
                ui.IoSpark = new DotSpark();
                ui.IoSpark.Height = 10;
                ui.IoSpark.Margin = new Thickness(0, 0, 6, 0);
                Grid.SetColumn(ui.IoSpark, 1);
                ui.Speed = Small(9.5, cMid);
                ui.Speed.VerticalAlignment = VerticalAlignment.Center;
                ui.Speed.TextAlignment = TextAlignment.Right;
                Grid.SetColumn(ui.Speed, 2);
                io.Children.Add(ui.IoLabel);
                io.Children.Add(ui.IoSpark);
                io.Children.Add(ui.Speed);
                wrap.Children.Add(io);
                ui.IoMeter = new MeterBar();      // шкала активности здесь не нужна — её место у мини-графика

                FrameworkElement used = MeterLine(Lang.S("Занято: 0%", "Used: 0%"), 100, 52, out ui.UsedLabel, out ui.UsedMeter, out ui.UsedValue);
                ui.UsedLine = used;
                wrap.Children.Add(used);
                FrameworkElement free = MeterLine(Lang.S("Свободно: 0%", "Free: 0%"), 100, 52, out ui.FreeLabel, out ui.FreeMeter, out ui.FreeValue);
                ui.FreeLine = free;
                wrap.Children.Add(free);

                ui.Info = Small(9.5, cMid);
                ui.Info.Margin = new Thickness(0, 2, 0, 0);
                ui.Info.TextTrimming = TextTrimming.CharacterEllipsis;
                ui.Info.Visibility = Visibility.Collapsed;
                wrap.Children.Add(ui.Info);

                sp.Children.Add(box);
                _diskRows.Add(ui);
            }
        }

        // ------------------------------------------------------------ СЕТЬ

        TermBorder BuildNetPanelConsole()
        {
            TermBorder card = CardBox(new Thickness(10, 8, 10, 6));
            _netCard = card;
            _segNetConn = Seg("", false);
            _segNetConn.Align = 2;
            _segNetConn.Color = Theme.TextMid;
            card.SetSegs(new[] { Seg(Lang.S("СЕТЬ", "NET"), true), _segNetConn });

            var g = new Grid();
            card.Child = g;
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });

            _netGraph = new DotGraph();
            _netGraph.Net = true;
            _netGraph.Mirror = true;
            _netGraph.When = delegate(int back) { return When(back); };
            g.Children.Add(_netGraph);

            // блок скоростей: «загрузка» на верхней линии рамки, «отдача» — на нижней
            TermBorder stats = InnerBox(new Thickness(8, 15, 8, 15));
            stats.SetSegs(new[] { Seg(Lang.S("ЗАГРУЗКА", "DOWNLOAD"), true), new TermSeg(Lang.S("ОТДАЧА", "UPLOAD")) { Bold = true, Bottom = true } });
            stats.VerticalAlignment = VerticalAlignment.Stretch;
            Grid.SetColumn(stats, 2);
            g.Children.Add(stats);
            var dock = new Grid();
            dock.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            dock.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            dock.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            stats.Child = dock;
            var up = new StackPanel();
            var down = new StackPanel();
            Grid.SetRow(down, 2);
            dock.Children.Add(up);
            dock.Children.Add(down);

            _netRx = Small(10.5, cHi);
            _netRx.FontFamily = new FontFamily(Theme.FontNum);
            up.Children.Add(_netRx);
            _netRxTop = NetStatRow(up, Lang.S("▼ Пик:", "▼ Top:"));
            _netRxDay = NetStatRow(up, Lang.S("▼ Сегодня:", "▼ Today:"));

            _netTx = Small(10.5, cHi);
            _netTx.FontFamily = new FontFamily(Theme.FontNum);
            down.Children.Add(_netTx);
            _netTxTop = NetStatRow(down, Lang.S("▲ Пик:", "▲ Top:"));
            _netTxDay = NetStatRow(down, Lang.S("▲ Сегодня:", "▲ Today:"));

            _netDay = Small(10, cHi);      // общие поля UpdateNet; в раскладке «Консоль» не показываются
            _netMon = Small(10, cHi);
            _netConn = Small(10, cMid);
            return card;
        }

        /// <summary>Скорость: «454 Б/с (3.5 Кбит/с)».</summary>
        static string FmtBps(double mbs)
        {
            double b = Math.Max(0, mbs) * 1048576.0;
            string bytes = b < 1024 ? string.Format(Inv, "{0:0} {1}", b, Lang.S("Б/с", "B/s"))
                : b < 1048576 ? string.Format(Inv, "{0:0.0} {1}", b / 1024, Lang.S("КБ/с", "KB/s"))
                : string.Format(Inv, "{0:0.00} {1}", b / 1048576, Lang.S("МБ/с", "MB/s"));
            double bits = b * 8;
            string bs = bits < 1000 ? string.Format(Inv, "{0:0} {1}", bits, Lang.S("бит/с", "bps"))
                : bits < 1e6 ? string.Format(Inv, "{0:0.0} {1}", bits / 1e3, Lang.S("Кбит/с", "Kbps"))
                : string.Format(Inv, "{0:0.0} {1}", bits / 1e6, Lang.S("Мбит/с", "Mbps"));
            return bytes + " (" + bs + ")";
        }

        static string FmtBpsShort(double mbs)
        {
            double b = Math.Max(0, mbs) * 1048576.0;
            return b < 1024 ? string.Format(Inv, "{0:0} {1}", b, Lang.S("Б/с", "B/s"))
                : b < 1048576 ? string.Format(Inv, "{0:0.0} {1}", b / 1024, Lang.S("КБ/с", "KB/s"))
                : string.Format(Inv, "{0:0.00} {1}", b / 1048576, Lang.S("МБ/с", "MB/s"));
        }

        static double MaxOf(double[] v)
        {
            double m = 0;
            if (v != null) foreach (double x in v) if (!double.IsNaN(x) && x > m) m = x;
            return m;
        }

        // ------------------------------------------------------------ ПРОЦЕССЫ

        static string[] TopSortNames()
        {
            return new[] { Lang.S("ЦП", "CPU"), Lang.S("ОЗУ", "MEM"), Lang.S("ИМЯ", "NAME"), "PID" };
        }

        TermBorder BuildProcPanelConsole()
        {
            TermBorder card = CardBox(new Thickness(10, 8, 10, 6));
            card.Padding = new Thickness(10, 15, 10, 15);
            _procCard = card;
            FrameworkElement list = BuildTopProcs(true);
            list.Margin = new Thickness(0);
            card.Child = list;

            _segFilter = Btn(Lang.S("ФИЛЬТР", "FILTER"), 0, false, TopToggleFilter);
            _segSort = Btn("", 2, false, delegate
            {
                _topSort = (_topSort + 1) % TopSortNames().Length;
                MarkTopSort();
                RefreshTopProcs();
                TopSegsRefresh();
            });
            var tree = Btn(Lang.S("ДЕРЕВО", "TREE"), 2, false, delegate { SetTab(1); ProcSetStyle(2); });
            _segRev = Btn(Lang.S("ОБРАТНО", "REVERSE"), 2, false, delegate
            {
                _topReverse = !_topReverse;
                MarkTopSort();
                RefreshTopProcs();
                TopSegsRefresh();
            });
            _segInfo = Btn(Lang.S("↵ ПОДРОБНЕЕ", "↵ INFO"), 0, true, TopOpenSel);
            _segKill = Btn(Lang.S("ЗАВЕРШИТЬ", "TERMINATE"), 0, true, TopKillSel);
            _segCount = Seg("", false);
            _segCount.Align = 2;
            _segCount.Bottom = true;
            _segCount.Color = Theme.TextMid;
            card.SetSegs(new[] { Seg(Lang.S("ПРОЦЕССЫ", "PROC"), true), _segFilter, _segSort, tree, _segRev, _segInfo, _segKill, _segCount });
            TopSegsRefresh();
            return card;
        }

        void TopToggleFilter()
        {
            if (_topCtl == null) return;
            bool show = _topCtl.Visibility != Visibility.Visible;
            _topCtl.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show && _topFilter != null) _topFilter.Focus();
            if (!show && _topFilter != null && _topFilter.Text.Length > 0) _topFilter.Text = "";
            TopSegsRefresh();
        }

        /// <summary>Подписи пунктов на рамке процессов: фильтр, сортировка, обратный порядок, «показано/всего».</summary>
        void TopSegsRefresh()
        {
            if (_procCard == null || _segSort == null) return;
            string f = _topFilter != null ? (_topFilter.Text ?? "").Trim() : "";
            _segFilter.Text = f.Length > 0 ? Lang.S("ФИЛЬТР: ", "FILTER: ") + f : Lang.S("ФИЛЬТР", "FILTER");
            _segFilter.Color = f.Length > 0 ? Theme.Accent : null;
            _segSort.Text = "‹ " + TopSortNames()[Math.Max(0, Math.Min(3, _topSort))] + " ›";
            _segSort.Color = Theme.TextHi;
            _segRev.Color = _topReverse ? Theme.Accent : null;
            bool sel = !string.IsNullOrEmpty(_topSel);
            _segInfo.Color = sel ? null : Theme.StrokeStrong;
            _segKill.Color = sel ? null : Theme.StrokeStrong;
            _segCount.Text = string.Format(Inv, "{0}/{1}", _topShownCount, _topTotal);
            _procCard.RefreshSegs();
        }

        /// <summary>Подсветка выбранной строки (курсор выбора).</summary>
        void MarkTopSel()
        {
            for (int i = 0; i < _topPool.Count; i++)
            {
                TopRowUi r = _topPool[i];
                if (r.Line.Visibility != Visibility.Visible) continue;
                string name = r.Cells[1].Tag as string;
                bool on = !string.IsNullOrEmpty(_topSel) && string.Equals(name, _topSel, StringComparison.OrdinalIgnoreCase);
                r.Line.Background = on ? Theme.B(Theme.SurfaceActive) : Brushes.Transparent;
                r.Line.Tag = on ? "sel" : null;
            }
        }

        void TopOpenSel()
        {
            if (string.IsNullOrEmpty(_topSel)) { ProcMessage(Lang.S("Выберите процесс в списке.", "Select a process in the list.")); return; }
            string name = _topSel;
            SetTab(1);
            if (_procFilter != null) _procFilter.Text = name;
        }

        /// <summary>Завершить выбранный процесс (все экземпляры с этим именем) — с подтверждением и теми же защитами, что на вкладке «Процессы».</summary>
        void TopKillSel()
        {
            if (string.IsNullOrEmpty(_topSel)) { ProcMessage(Lang.S("Выберите процесс в списке.", "Select a process in the list.")); return; }
            ProcessInfo x = null;
            ProcessInfo[] p = _topShown;
            if (p != null) foreach (ProcessInfo q in p) if (string.Equals(q.Name, _topSel, StringComparison.OrdinalIgnoreCase)) { x = q; break; }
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
                        if (string.Equals(pr.ProcessName, bare, StringComparison.OrdinalIgnoreCase)) pr.Kill();      // номер мог достаться другому процессу
                }
                catch (ArgumentException) { }
                catch (Exception ex) { failed++; lastError = ex.Message; ErrorLog.Write("proc kill " + x.Name, ex); }
            }
            ActionLog.Add(0, Lang.S("Завершён процесс: ", "Ended process: ") + x.Name + (x.Pids.Count > 1 ? " ×" + x.Pids.Count : "")
                + (failed > 0 ? Lang.S(" (не удалось: ", " (failed: ") + failed + ")" : ""), failed == 0 ? "kill|" + bare.ToLowerInvariant() : "");
            if (failed > 0)
                ProcMessage(Lang.S("Не удалось завершить процессов: ", "Could not end processes: ") + failed + "\n" + lastError + ProcRightsHint());
            _topSel = null;
            _topAt = DateTime.MinValue;      // обновить список при следующем тике
            MarkTopSel();
            TopSegsRefresh();
        }

        /// <summary>Сколько точек истории нужно, чтобы заполнить столбец мини-графика ЦП при ширине w.</summary>
        static int SparkCapacityForWidth(double w)
        {
            return Math.Max(16, DotSpark.ColumnsFor(w));
        }

        int TopSparkCapacity()
        {
            double w = 0;
            if (_topHeadGrid != null && _topHeadGrid.ColumnDefinitions.Count > 5)
                w = _topHeadGrid.ColumnDefinitions[5].ActualWidth;
            if (w <= 10)
                w = _topColW != null && _topColW.Length > 5 ? _topColW[5]
                    : (_topDefW != null && _topDefW.Length > 5 ? _topDefW[5] : 50);
            return SparkCapacityForWidth(w - 6);      // 6 — левый отступ DotSpark в строке
        }

        /// <summary>История ЦП процессов для мини-графиков: по новому замеру (раз в 5 с).</summary>
        void TopHistAdd(ProcessInfo[] p)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int cap = TopSparkCapacity();
            foreach (ProcessInfo x in p)
            {
                if (x == null || string.IsNullOrEmpty(x.Name) || !seen.Add(x.Name)) continue;
                SparkRing r;
                if (!_topHist.TryGetValue(x.Name, out r)) { r = new SparkRing(cap); _topHist[x.Name] = r; }
                else r.EnsureCapacity(cap);
                r.Add(x.Cpu);
            }
            var gone = new List<string>();
            foreach (string k in _topHist.Keys) if (!seen.Contains(k)) gone.Add(k);
            foreach (string k in gone) _topHist.Remove(k);
        }

        void TopSparkSet(DotSpark sp, string name)
        {
            if (sp == null) return;
            SparkRing r;
            if (name == null || !_topHist.TryGetValue(name, out r)) { sp.Set(null, Theme.CpuColor, 100); return; }
            double[] v = r.ToArray();
            sp.Set(v, Theme.CpuColor, Math.Max(2.0, MaxOf(v)));
        }

        // ------------------------------------------------------------ обновление

        static string UptimeText()
        {
            TimeSpan up = TimeSpan.FromMilliseconds((double)GetTickCount64());
            return up.Days > 0
                ? string.Format(Inv, "UP {0}D {1:00}:{2:00}", up.Days, up.Hours, up.Minutes)
                : string.Format(Inv, "UP {0:00}:{1:00}", up.Hours, up.Minutes);
        }

        /// <summary>Добавки «Консоли» поверх общих UpdateCpu/UpdateNet/…: зеркальные графики, мини-графики, пункты на рамках.</summary>
        void UpdateConsole(SysStats s)
        {
            if (_cpuCard == null) return;

            // ЦП — свой график во всю высоту блока
            _cpuGraph.Mirror = true;
            _cpuGraph.Net = false;
            _cpuGraph.Points = Points;
            _cpuGraph.Overlay = null;
            var vals = new List<double[]>();
            var names = new List<string>();
            var cols = new List<string>();
            vals.Add(_w.DashSeries(History.Cpu, _period)); names.Add(Lang.Cpu); cols.Add(Theme.CpuColor);
            _cpuGraph.Set(vals, names, cols);

            SetSegText(_cpuCard, _segPeriod, PeriodSegText());
            SetSegText(_cpuCard, _segUptime, UptimeText());
            SetSegText(_coresCard, _segCoresName, _cpuName.Text);
            SetSegText(_coresCard, _segCoresFreq, _cpuFreq.Text);

            double[] cores = s.CpuCores ?? new double[0];
            for (int i = 0; i < _coreRows.Count && i < cores.Length && i < _coreHist.Count; i++)
            {
                _coreHist[i].Add(cores[i]);
                if (_coreRows[i].Spark != null) _coreRows[i].Spark.Set(_coreHist[i].ToArray(), Theme.CpuColor, 100);
            }
            Hardware hw = Hardware.Current;
            if (_cpuTopo != null)
                _cpuTopo.Text = hw != null && hw.CpuCores > 0
                    ? string.Format(Inv, Lang.S("ЯДРА {0} · ПОТОКИ {1}", "CORES {0} · THREADS {1}"), hw.CpuCores, hw.CpuThreads)
                    : "";

            // ГП — отдельный блок и график; название на линии рамки, значения и шкалы обновляет UpdateGpu
            if (_gpuGraph != null)
            {
                _gpuGraph.Mirror = true;
                _gpuGraph.Net = false;
                _gpuGraph.Points = Points;
                _gpuGraph.Visibility = s.HasGpu ? Visibility.Visible : Visibility.Collapsed;
                if (s.HasGpu)
                {
                    var gv = new List<double[]>();
                    var gn = new List<string>();
                    var gc = new List<string>();
                    gv.Add(_w.DashSeries(History.Gpu, _period)); gn.Add(Lang.Gpu); gc.Add(Theme.GpuColor);
                    _gpuGraph.Set(gv, gn, gc);
                }
                if (_gpuEngines != null)
                {
                    if (s.HasGpu)
                    {
                        double[] ev = new double[_gpuEngRows.Count];
                        EngineValues(s, ev);
                        for (int i = 0; i < _gpuEngRows.Count; i++)
                        {
                            GpuEngRowUi r = _gpuEngRows[i];
                            r.Val.Text = ev[i].ToString("0", Inv) + "%";
                            r.Meter.Set(ev[i] / 100.0, BarTone(ev[i], false));
                            if (r.Root.Visibility != Visibility.Visible) r.Root.Visibility = Visibility.Visible;
                        }
                    }
                    else
                    {
                        foreach (GpuEngRowUi r in _gpuEngRows) r.Root.Visibility = Visibility.Collapsed;
                    }
                }
            }
            SetSegText(_gpuCard, _segGpuName, _gpuName != null ? _gpuName.Text : "");

            // сеть: загрузка ▲ / отдача ▼
            double[] rx = _w.DashSeries(History.NetRx, _period), tx = _w.DashSeries(History.NetTx, _period);
            var nv = new List<double[]>();
            nv.Add(rx); nv.Add(tx);
            var nn = new List<string>();
            nn.Add(Lang.S("Загрузка", "Download")); nn.Add(Lang.S("Отдача", "Upload"));
            var nc = new List<string>();
            nc.Add(Theme.NetColor); nc.Add(Theme.NetColor);
            _netGraph.Net = true;
            _netGraph.Mirror = true;
            _netGraph.Points = Points;
            _netGraph.Set(nv, nn, nc);
            _netRx.Text = "▼ " + FmtBps(s.NetRxMBs);
            _netTx.Text = "▲ " + FmtBps(s.NetTxMBs);
            _netRxTop.Text = FmtBpsShort(MaxOf(rx));
            _netTxTop.Text = FmtBpsShort(MaxOf(tx));
            NetSnapshot n = _w.DashNetInfo;
            if (n != null)
            {
                _netRxDay.Text = _w.DashBytes(n.DayRx);
                _netTxDay.Text = _w.DashBytes(n.DayTx);
                string tr = Lang.S("За месяц: ", "This month: ") + _w.DashBytes(n.MonRx);
                string tt = Lang.S("За месяц: ", "This month: ") + _w.DashBytes(n.MonTx);
                if ((_netRxDay.Tag as string) != tr) { _netRxDay.Tag = tr; Theme.SetTip(_netRxDay, tr); }
                if ((_netTxDay.Tag as string) != tt) { _netTxDay.Tag = tt; Theme.SetTip(_netTxDay, tt); }
            }
            SetSegText(_netCard, _segNetConn, _netConn.Text);
        }
    }
}
