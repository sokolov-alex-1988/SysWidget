// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SysWidget
{
    /// <summary>
    /// Тело окна мониторинга в консольном стиле: слева «Состояние ПК» на всю высоту, справа — панели
    /// с рамкой и заголовком на линии, как в консольном мониторе: ЦП (точечный график и ядра),
    /// ОЗУ и ДИСКИ рядом, СЕТЬ под ними, ГП — высокой панелью справа на два ряда.
    /// Все панели растягиваются на свободную площадь окна; графики — столбики во всю ширину
    /// с авто-шкалой слева. События Windows, тревоги и автозагрузка здесь не дублируются:
    /// у них свои вкладки.
    /// </summary>
    public sealed partial class Dashboard
    {
        sealed class BarRow
        {
            public FrameworkElement Root;
            public TextBlock Label, Value, Pct;
            public MeterBar Meter;
        }

        sealed class CoreRowUi
        {
            public TextBlock Label, Pct, Freq;
            public DotSpark Spark;            // «Консоль»: мини-график ядра вместо шкалы
            public MeterBar Meter;
        }

        sealed class DiskRowUi
        {
            public FrameworkElement Root, UsedLine, FreeLine;
            public TextBlock Name, Speed, Total, ModelText, IoLabel, UsedLabel, UsedValue, FreeLabel, FreeValue, Info;
            public MeterBar IoMeter, UsedMeter, FreeMeter;
            public DotSpark IoSpark;          // «Консоль»: мини-график активности диска
            public TermBorder Frame;          // «Консоль»: своя рамка накопителя внутри общей рамки ДИСКИ
            public TermSeg SegName, SegModel; // название и «производитель · модель» на верхней линии этой рамки
        }

        int _density;              // 0 — всё, 1–3 — всё меньше (ApplyDensity)
        readonly double[] _totAt = new double[6];      // полная высота окна, которая была нужна на каждом уровне плотности
        readonly double[] _totW = new double[6];       // ширина окна в момент этого замера
        double _escAvail;          // сколько места было, когда последний раз убрали лишнее
        int _builtSlots = -1;      // число плиток, под которое собрана раскладка

        RowDefinition _cpuRow, _midRow;
        DotGraph _cpuGraph, _gpuGraph, _netGraph;
        TextBlock _cpuName, _cpuFreq, _cpuTotalPct;
        MeterBar _cpuTotalMeter;
        Grid _coresHost;
        readonly List<CoreRowUi> _coreRows = new List<CoreRowUi>();
        int _coresBuilt = -1;

        BarRow _ramTotal, _ramUsed, _ramAvail, _ramCache, _ramFree, _ramCommit;
        TextBlock _ramSpec;
        readonly List<DiskRowUi> _diskRows = new List<DiskRowUi>();
        TextBlock _gpuName, _gpuLoadVal, _gpuVramVal, _gpuFreeVal;
        MeterBar _gpuLoadMeter, _gpuVramMeter, _gpuFreeMeter;
        FrameworkElement _gpuStats, _gpuFreeLine;
        TextBlock _cpuLoadAvg, _cpuUptime;
        double _la1, _la5, _la15;
        DateTime _laAt = DateTime.MinValue;
        TextBlock _netRx, _netTx, _netDay, _netMon, _netConn;

        /// <summary>Блок окна: заливка, одинарная рамка с заголовком на линии и скругление как у плашек и карточки виджета (Theme), без теней.</summary>
        static TermBorder CardBox(Thickness pad)
        {
            TermBorder b = new TermBorder();
            b.Background = Theme.B(cCard);
            b.BorderBrush = Theme.B(cEdge);
            b.BorderThickness = new Thickness(0);      // линию рисует TermBorder (одна, с разрывом под заголовок)
            b.CornerRadius = new CornerRadius(Theme.RadiusCard);
            // сверху запас под заголовок на линии (он внутри блока и не обрезается)
            b.Padding = new Thickness(pad.Left, pad.Top + 7, pad.Right, pad.Bottom);
            return b;
        }

        void BuildBodyDl()
        {
            BuildBodyStandard();
        }

        void BuildBodyStandard()
        {
            if (Theme.ConsoleStyle) { BuildBodyConsole(); return; }      // тема «Консоль» — своя раскладка (DashboardConsole)
            _builtSlots = _w.DashSlots;
            _coreRows.Clear();
            _coresBuilt = -1;
            _diskRows.Clear();
            if (_win != null) _win.MinWidth = Math.Min(960, SystemParameters.WorkArea.Width - 20);

            // консольная раскладка: сверху во всю ширину ЦП (график + ядра + ГП), ниже слева ОЗУ и ДИСКИ,
            // под ними СЕТЬ, справа на всю высоту — список процессов (proc).
            // Карточка «Состояние ПК» перенесена в «Диагностика → Состояние ПК».
            var host = new Grid();
            _cpuRow = new RowDefinition { Height = new GridLength(1.45, GridUnitType.Star), MinHeight = 250 };
            _midRow = new RowDefinition { Height = new GridLength(1.0, GridUnitType.Star), MinHeight = 445 };
            host.RowDefinitions.Add(_cpuRow);
            host.RowDefinitions.Add(_midRow);
            host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.08, GridUnitType.Star) });
            host.Margin = new Thickness(14, 10, 14, 10);
            _host = host;
            _scroll.Content = _host;

            // ЦП — широкая панель сверху
            FrameworkElement cpu = BuildCpuPanel();
            Grid.SetRow(cpu, 0);
            Grid.SetColumn(cpu, 0);
            Grid.SetColumnSpan(cpu, 3);
            host.Children.Add(cpu);

            // левая половина под ЦП: ОЗУ и ДИСКИ рядом, СЕТЬ под ними на обе колонки
            var left = new Grid();
            left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.0, GridUnitType.Star), MinHeight = 205 });
            left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(12) });
            left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0.85, GridUnitType.Star), MinHeight = 170 });
            left.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            left.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            left.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.12, GridUnitType.Star) });

            FrameworkElement ram = BuildRamPanel();
            Grid.SetRow(ram, 0);
            Grid.SetColumn(ram, 0);
            left.Children.Add(ram);

            FrameworkElement dks = BuildDisksPanel(_w.DashDiskCount);
            Grid.SetRow(dks, 0);
            Grid.SetColumn(dks, 2);
            left.Children.Add(dks);

            FrameworkElement net = BuildNetPanel();
            Grid.SetRow(net, 2);
            Grid.SetColumn(net, 0);
            Grid.SetColumnSpan(net, 3);
            left.Children.Add(net);

            left.Margin = new Thickness(0, 12, 0, 0);
            Grid.SetRow(left, 1);
            Grid.SetColumn(left, 0);
            host.Children.Add(left);

            // процессы — высокой панелью справа на всю нижнюю часть
            FrameworkElement proc = BuildProcPanel();
            proc.Margin = new Thickness(0, 12, 0, 0);
            Grid.SetRow(proc, 1);
            Grid.SetColumn(proc, 2);
            host.Children.Add(proc);

            _healthAt = DateTime.MinValue;
            ApplyDensity();
            StartHealthScans();
            ScheduleFit();
        }

        /// <summary>Панель процессов в консольном стиле на вкладке «Мониторинг»: заголовок, шапка столбцов и строки (BuildTopProcs).</summary>
        FrameworkElement BuildProcPanel()
        {
            TermBorder card = CardBox(new Thickness(12, 10, 12, 8));
            card.SetTitle(Lang.S("ПРОЦЕССЫ", "PROCESSES"));
            FrameworkElement list = BuildTopProcs();
            list.Margin = new Thickness(0);
            card.Child = list;
            return card;
        }

        /// <summary>
        /// Плотность окна под размер экрана: при нехватке места панели становятся чуть ниже.
        /// Если и на последнем уровне тесно, остаётся прокрутка.
        /// </summary>
        void ApplyDensity()
        {
            if (_cpuRow != null) _cpuRow.MinHeight = _density >= 3 ? 210 : _density == 2 ? 230 : _density == 1 ? 240 : 250;
            if (_midRow != null)
            {
                _midRow.MinHeight = _density >= 3 ? 340 : _density == 2 ? 375 : _density == 1 ? 410 : 445;
                if (_procScroll != null)
                {
                    double cap = Math.Max(120, _midRow.MinHeight - 70);
                    if (Math.Abs(_procScroll.Cap - cap) > 0.5) { _procScroll.Cap = cap; _procScroll.InvalidateMeasure(); }
                }
            }
            if (_ramCommit != null && _ramCommit.Root != null)
                _ramCommit.Root.Visibility = (_density < 2 && _lastStatsForDensity != null && _lastStatsForDensity.CommitLimitGB > 0)
                    ? Visibility.Visible : Visibility.Collapsed;
        }

        SysStats _lastStatsForDensity;

        // ------------------------------------------------------------ общие строки и шкалы

        static List<double[]> One(double[] a)
        {
            var l = new List<double[]>();
            l.Add(a ?? new double[0]);
            return l;
        }

        static List<string> OneStr(string s)
        {
            var l = new List<string>();
            l.Add(s ?? "");
            return l;
        }

        static string ShortCpu(string n)
        {
            if (string.IsNullOrEmpty(n)) return "";
            n = n.Replace("(R)", "").Replace("(TM)", "").Replace("CPU ", "").Replace("  ", " ").Trim();
            int g = n.IndexOf(" Gen ", StringComparison.Ordinal);
            if (g > 0 && g < 8) n = n.Substring(g + 5);
            return n;
        }

        /// <summary>
        /// Строка-шкала: подпись слева, сегментная шкала, значение справа.
        /// Возвращает строку и её части для обновления.
        /// </summary>
        FrameworkElement MeterLine(string label, double labelW, double valueW, out TextBlock lab, out MeterBar meter, out TextBlock val)
        {
            var g = new Grid();
            g.Margin = new Thickness(0, 1, 0, 1);
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelW) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(valueW > 0 ? 6 : 0) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, valueW)) });
            lab = Small(10, cLabel);
            lab.VerticalAlignment = VerticalAlignment.Center;
            lab.Text = label;
            lab.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(lab, 0);
            meter = new MeterBar();
            meter.Height = 8;
            Grid.SetColumn(meter, 2);
            val = Small(10, cHi);
            val.VerticalAlignment = VerticalAlignment.Center;
            val.TextAlignment = TextAlignment.Right;
            val.FontFamily = new FontFamily(Theme.FontNum);
            Grid.SetColumn(val, 4);
            g.Children.Add(lab);
            g.Children.Add(meter);
            g.Children.Add(val);
            return g;
        }

        /// <summary>Строка в консольном стиле: подпись и значение, под ними процент и шкала.</summary>
        BarRow StatLine(StackPanel sp, string label, bool withBar)
        {
            var r = new BarRow();
            var wrap = new StackPanel();
            wrap.Margin = new Thickness(0, 0, 0, 2);
            var line = new Grid();
            r.Label = Small(10.5, cLabel);
            r.Label.Text = label;
            r.Label.VerticalAlignment = VerticalAlignment.Center;
            r.Label.Margin = new Thickness(0, 0, 6, 0);
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(r.Label, 0);
            line.Children.Add(r.Label);
            int valueCol;
            if (withBar)
            {
                // «Used:» — шкала — значение справа, процент отдельной строкой под значением
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                r.Meter = new MeterBar();
                r.Meter.Height = 8;
                Grid.SetColumn(r.Meter, 1);
                line.Children.Add(r.Meter);
                valueCol = 3;
            }
            else
            {
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                valueCol = 1;
            }
            r.Value = Small(10.5, cHi);
            r.Value.FontFamily = new FontFamily(Theme.FontNum);
            r.Value.TextAlignment = TextAlignment.Right;
            r.Value.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(r.Value, valueCol);
            line.Children.Add(r.Value);
            wrap.Children.Add(line);
            if (withBar)
            {
                r.Pct = Small(10, cMid);
                r.Pct.HorizontalAlignment = HorizontalAlignment.Right;
                r.Pct.TextAlignment = TextAlignment.Right;
                r.Pct.Margin = new Thickness(0, -1, 0, 0);
                wrap.Children.Add(r.Pct);
            }
            r.Root = wrap;
            sp.Children.Add(wrap);
            return r;
        }

        // ------------------------------------------------------------ ЦП

        TermBorder BuildCpuPanel()
        {
            TermBorder card = CardBox(new Thickness(12, 10, 12, 8));
            card.SetTitle(Lang.S("ЦП", "CPU"));
            var g = new Grid();
            card.Child = g;
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(310) });

            var gl = new Grid();
            gl.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            gl.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _cpuGraph = new DotGraph();
            _cpuGraph.When = delegate(int back) { return When(back); };
            Grid.SetRow(_cpuGraph, 0);
            gl.Children.Add(_cpuGraph);
            _cpuUptime = Small(10, cMid);
            _cpuUptime.Margin = new Thickness(4, 2, 0, 0);
            Grid.SetRow(_cpuUptime, 1);
            gl.Children.Add(_cpuUptime);
            Grid.SetColumn(gl, 0);
            g.Children.Add(gl);

            var box = new Border();
            box.BorderThickness = new Thickness(1);
            box.BorderBrush = Theme.B(Theme.ConsoleStyle ? Theme.StrokeStrong : Theme.StrokeSoft);
            box.Padding = new Thickness(10, 6, 10, 6);
            Grid.SetColumn(box, 2);
            g.Children.Add(box);
            var sp = new StackPanel();
            box.Child = sp;

            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _cpuName = Small(10.5, cLabel);
            _cpuName.TextTrimming = TextTrimming.CharacterEllipsis;
            _cpuName.Margin = new Thickness(0, 0, 8, 0);
            _cpuFreq = Small(10.5, cHi);
            _cpuFreq.FontFamily = new FontFamily(Theme.FontNum);
            Grid.SetColumn(_cpuFreq, 1);
            head.Children.Add(_cpuName);
            head.Children.Add(_cpuFreq);
            sp.Children.Add(head);

            TextBlock tl;
            FrameworkElement total = MeterLine(Lang.S("ЦП", "CPU"), 30, 78, out tl, out _cpuTotalMeter, out _cpuTotalPct);
            tl.FontWeight = FontWeights.SemiBold;
            tl.Foreground = Theme.B(cAccent);
            total.Margin = new Thickness(0, 4, 0, 3);
            sp.Children.Add(total);

            _coresHost = new Grid();
            _coresHost.Margin = new Thickness(0, 1, 0, 0);
            sp.Children.Add(_coresHost);

            // ГП — строки под ядрами в том же правом блоке (раньше была отдельная высокая панель)
            var gsep = new Border();
            gsep.Height = 1;
            gsep.Background = Theme.B(Theme.StrokeSoft);
            gsep.Margin = new Thickness(0, 5, 0, 4);
            sp.Children.Add(gsep);

            _gpuName = Small(10.5, cLabel);
            _gpuName.TextTrimming = TextTrimming.CharacterEllipsis;
            _gpuName.Margin = new Thickness(0, 0, 0, 2);
            sp.Children.Add(_gpuName);

            var gs = new StackPanel();
            _gpuStats = gs;
            TextBlock tmp;
            gs.Children.Add(MeterLine(Lang.S("Загрузка", "Load"), 76, 46, out tmp, out _gpuLoadMeter, out _gpuLoadVal));
            gs.Children.Add(MeterLine(Lang.S("Видеопамять", "VRAM"), 76, 78, out tmp, out _gpuVramMeter, out _gpuVramVal));
            FrameworkElement gf = MeterLine(Lang.S("Свободно", "Free"), 76, 78, out tmp, out _gpuFreeMeter, out _gpuFreeVal);
            _gpuFreeLine = gf;
            gs.Children.Add(gf);
            sp.Children.Add(gs);

            // Load avg под блоками ядер/ГП
            _cpuLoadAvg = Small(10, cMid);
            _cpuLoadAvg.Margin = new Thickness(0, 4, 0, 0);
            _cpuLoadAvg.TextTrimming = TextTrimming.CharacterEllipsis;
            sp.Children.Add(_cpuLoadAvg);
            EnsureCores(0);
            return card;
        }

        void EnsureCores(int n)
        {
            if (_coresBuilt == n) return;
            _coresBuilt = n;
            if (Theme.ConsoleStyle) { EnsureCoresConsole(n); return; }
            _coresHost.Children.Clear();
            _coresHost.ColumnDefinitions.Clear();
            _coresHost.RowDefinitions.Clear();
            _coreRows.Clear();
            if (n <= 0) return;
            int cols = n > 4 ? 2 : 1;
            int rows = (n + cols - 1) / cols;
            for (int r = 0; r < rows; r++) _coresHost.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int c = 0; c < cols; c++)
            {
                if (c > 0) _coresHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
                _coresHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            }
            for (int c = 0; c < cols; c++)
            {
                for (int r = 0; r < rows; r++)
                {
                    int i = c * rows + r;
                    if (i >= n) break;
                    // строка ядра: C0 [точки-шкала] 8% 2.16 ГГц
                    var row = new Grid();
                    row.Margin = new Thickness(0, 0, 0, 1);
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54) });
                    TextBlock lab = Small(10, cLabel);
                    lab.Text = "C" + i;
                    lab.VerticalAlignment = VerticalAlignment.Center;
                    MeterBar meter = new MeterBar();
                    meter.Height = 8;
                    TextBlock pct = Small(10, cHi);
                    pct.FontFamily = new FontFamily(Theme.FontNum);
                    pct.TextAlignment = TextAlignment.Right;
                    pct.VerticalAlignment = VerticalAlignment.Center;
                    TextBlock freq = Small(9.5, cMid);
                    freq.FontFamily = new FontFamily(Theme.FontNum);
                    freq.TextAlignment = TextAlignment.Right;
                    freq.VerticalAlignment = VerticalAlignment.Center;
                    Grid.SetColumn(lab, 0); Grid.SetColumn(meter, 2); Grid.SetColumn(pct, 4); Grid.SetColumn(freq, 6);
                    row.Children.Add(lab); row.Children.Add(meter); row.Children.Add(pct); row.Children.Add(freq);
                    Grid.SetColumn(row, c * 2);
                    Grid.SetRow(row, r);
                    _coresHost.Children.Add(row);
                    var cu = new CoreRowUi();
                    cu.Label = lab;
                    cu.Meter = meter;
                    cu.Pct = pct;
                    cu.Freq = freq;
                    _coreRows.Add(cu);
                }
            }
        }

        void UpdateCpu(SysStats s)
        {
            DashTileData d = _w.DashTile(1, s, _period);
            _cpuGraph.Net = false;
            _cpuGraph.Points = Points;
            _cpuGraph.XLabels = AxisLabelsDl();
            _cpuGraph.Set(One(d.Series), OneStr(Lang.Cpu), OneStr(Theme.CpuColor));

            Hardware h = Hardware.Current;
            _cpuName.Text = ShortCpu(h == null ? "" : h.CpuName);
            string right = "";
            if (h != null && h.CpuMaxMHz > 0)
            {
                double mhz = s.CpuPerf > 1 ? h.CpuMaxMHz * s.CpuPerf / 100.0 : h.CpuMaxMHz;
                right = string.Format(Inv, "{0:0.00} {1}", mhz / 1000.0, Lang.S("ГГц", "GHz"));
            }
            if (s.CpuPowerW >= 0)
            {
                if (right.Length > 0) right += " · ";
                right += string.Format(Inv, "{0:0.0} {1}", s.CpuPowerW, Lang.S("Вт", "W"));
            }
            int cpuTemp = CpuTemp.Cached();
            _cpuFreq.Text = right;

            // Load average (1/5/15 мин): на Windows своего load avg нет, поэтому это экспоненциальное
            // среднее нагрузки (загрузка ЦП × число ядер), сходящееся к тому же смыслу «сколько ядер занято»
            double inst = Math.Max(0, Math.Min(100, s.Cpu)) / 100.0 * Math.Max(1, Environment.ProcessorCount);
            DateTime nowLa = DateTime.Now;
            if (_laAt == DateTime.MinValue) { _la1 = _la5 = _la15 = inst; }
            else
            {
                double dt = Math.Max(0.05, Math.Min(5.0, (nowLa - _laAt).TotalSeconds));
                _la1 += (inst - _la1) * (1 - Math.Exp(-dt / 60.0));
                _la5 += (inst - _la5) * (1 - Math.Exp(-dt / 300.0));
                _la15 += (inst - _la15) * (1 - Math.Exp(-dt / 900.0));
            }
            _laAt = nowLa;
            if (_cpuLoadAvg != null)
                _cpuLoadAvg.Text = string.Format(Inv, "Load avg: {0:0.00} {1:0.00} {2:0.00}", _la1, _la5, _la15);

            double cpu = Math.Max(0, Math.Min(100, s.Cpu));
            // в строке CPU рядом с процентом — температура пакета (если Windows её отдаёт)
            _cpuTotalPct.Text = string.Format(Inv, "{0:0}%", cpu) + (cpuTemp > 0 ? "  " + cpuTemp + " °C" : "");
            _cpuTotalMeter.Set(cpu / 100.0, BarTone(cpu, false));

            // аптайм внизу под графиком («up 1d 01:34»)
            if (_cpuUptime != null)
            {
                TimeSpan up = TimeSpan.FromMilliseconds((double)GetTickCount64());
                _cpuUptime.Text = up.Days > 0
                    ? string.Format(Inv, "up {0}d {1:00}:{2:00}", up.Days, up.Hours, up.Minutes)
                    : string.Format(Inv, "up {0:00}:{1:00}", up.Hours, up.Minutes);
            }

            double[] cores = s.CpuCores ?? new double[0];
            double[] coreMhz = s.CoreMHz ?? new double[0];
            EnsureCores(cores.Length);
            for (int i = 0; i < _coreRows.Count && i < cores.Length; i++)
            {
                double v = Math.Max(0, Math.Min(100, cores[i]));
                _coreRows[i].Pct.Text = string.Format(Inv, "{0:0}%", v);
                if (_coreRows[i].Meter != null) _coreRows[i].Meter.Set(v / 100.0, BarTone(v, false));
                if (_coreRows[i].Freq != null)
                    _coreRows[i].Freq.Text = i < coreMhz.Length && coreMhz[i] > 0
                        ? string.Format(Inv, "{0:0.00} {1}", coreMhz[i] / 1000.0, Lang.S("ГГц", "GHz")) : "";
            }
        }

        // ------------------------------------------------------------ ОЗУ

        TermBorder BuildRamPanel()
        {
            TermBorder card = CardBox(new Thickness(12, 10, 12, 8));
            card.SetTitle(Lang.S("ОЗУ", "RAM"));
            _ramCard = null;
            _segRamSpec = null;
            var sp = new StackPanel();
            card.Child = sp;
            _ramTotal = StatLine(sp, Lang.S("Всего:", "Total:"), false);
            _ramUsed = StatLine(sp, Lang.S("Занято:", "Used:"), true);
            _ramAvail = StatLine(sp, Lang.S("Доступно:", "Available:"), true);
            _ramCache = StatLine(sp, Lang.S("Кэш:", "Cached:"), true);
            _ramFree = StatLine(sp, Lang.S("Свободно:", "Free:"), true);
            _ramCommit = StatLine(sp, Lang.S("Выделено:", "Committed:"), true);

            // производитель памяти и тип с частотой: «SK Hynix · DDR4-3200»
            _ramSpec = Small(9.5, cMid);
            _ramSpec.TextTrimming = TextTrimming.CharacterEllipsis;
            _ramSpec.Margin = new Thickness(0, 3, 0, 0);
            _ramSpec.Visibility = Visibility.Collapsed;
            sp.Children.Add(_ramSpec);
            return card;
        }

        void UpdateRam(SysStats s)
        {
            double total = Math.Max(0.001, s.RamTotalGB);
            double used = Math.Max(0, s.RamUsedGB);
            double avail = Math.Max(0, total - used);
            double cache = Math.Max(0, Math.Min(s.CacheGB, total));
            double free = Math.Max(0, total - used - cache);
            string gb = Lang.S(" ГБ", " GB");
            _ramTotal.Value.Text = string.Format(Inv, "{0:0.0}{1}", total, gb);
            SetBarRow(_ramUsed, used / total, used / total * 100.0, string.Format(Inv, "{0:0.0}{1}", used, gb), false);
            SetBarRow(_ramAvail, avail / total, avail / total * 100.0, string.Format(Inv, "{0:0.0}{1}", avail, gb), true);
            SetBarRow(_ramCache, cache / total, cache / total * 100.0, string.Format(Inv, "{0:0.0}{1}", cache, gb), false);
            SetBarRow(_ramFree, free / total, free / total * 100.0, string.Format(Inv, "{0:0.0}{1}", free, gb), true);
            bool hasCommit = s.CommitLimitGB > 0;
            _ramCommit.Root.Visibility = (hasCommit && _density < 2) ? Visibility.Visible : Visibility.Collapsed;
            if (hasCommit)
                SetBarRow(_ramCommit, s.CommitUsedGB / s.CommitLimitGB, s.CommitLimitGB > 0 ? s.CommitUsedGB / s.CommitLimitGB * 100.0 : 0,
                    string.Format(Inv, "{0:0.0} / {1:0.0}{2}", s.CommitUsedGB, s.CommitLimitGB, gb), false);

            Hardware hw = Hardware.Current;
            string maker = hw == null ? "" : (hw.RamMaker ?? "").Trim();
            if (string.Equals(maker, "Unknown", StringComparison.OrdinalIgnoreCase)
                || string.Equals(maker, "Not Specified", StringComparison.OrdinalIgnoreCase)) maker = "";
            string spec = maker;
            if (hw != null)
            {
                if (hw.RamSpeedMHz > 0)
                {
                    string speed = hw.RamType.Length > 0
                        ? hw.RamType + "-" + hw.RamSpeedMHz.ToString(Inv)
                        : hw.RamSpeedMHz.ToString(Inv) + " " + Lang.S("МГц", "MHz");
                    spec = spec.Length > 0 ? spec + " · " + speed : speed;
                }
                else if (hw.RamType.Length > 0)
                    spec = spec.Length > 0 ? spec + " · " + hw.RamType : hw.RamType;
            }
            if (_ramSpec != null)
            {
                if (_ramSpec.Text != spec) _ramSpec.Text = spec;
                _ramSpec.Visibility = spec.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            // «Консоль»: производитель и тип памяти — на верхней линии рамки, как название ГП
            if (_segRamSpec != null) SetSegText(_ramCard, _segRamSpec, spec);
        }

        static void SetBarRow(BarRow r, double frac, double pct, string val, bool invert)
        {
            r.Value.Text = val;
            r.Pct.Text = string.Format(Inv, "{0:0}%", Math.Max(0, Math.Min(100, pct)));
            r.Meter.Set(frac, BarTone(pct, invert));
        }

        // ------------------------------------------------------------ ДИСКИ

        TermBorder BuildDisksPanel(int nd)
        {
            TermBorder card = CardBox(new Thickness(12, 10, 12, 8));
            card.SetTitle(Lang.S("ДИСКИ", "DISKS"));
            var sp = new StackPanel();
            card.Child = sp;
            _diskRows.Clear();
            for (int i = 0; i < nd; i++)
            {
                var ui = new DiskRowUi();
                if (i > 0)
                {
                    var gap = new Border();
                    gap.Height = 7;
                    sp.Children.Add(gap);
                }
                var wrap = new StackPanel();
                ui.Root = wrap;

                var head = new Grid();
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                ui.Name = Small(10.5, cHi);
                ui.Name.FontWeight = FontWeights.SemiBold;
                ui.Name.Margin = new Thickness(0, 0, 8, 0);
                ui.Speed = Small(9.5, cMid);
                ui.Speed.VerticalAlignment = VerticalAlignment.Center;
                ui.Speed.TextTrimming = TextTrimming.CharacterEllipsis;
                ui.Total = Small(10.5, cHi);
                ui.Total.FontFamily = new FontFamily(Theme.FontNum);
                ui.Total.TextAlignment = TextAlignment.Right;
                Grid.SetColumn(ui.Speed, 1);
                Grid.SetColumn(ui.Total, 2);
                head.Children.Add(ui.Name);
                head.Children.Add(ui.Speed);
                head.Children.Add(ui.Total);
                wrap.Children.Add(head);

                // модель накопителя строкой под шапкой (раньше была только в подсказке при наведении)
                ui.ModelText = Small(9.5, cMid);
                ui.ModelText.TextTrimming = TextTrimming.CharacterEllipsis;
                ui.ModelText.Margin = new Thickness(0, 0, 0, 2);
                ui.ModelText.Visibility = Visibility.Collapsed;
                wrap.Children.Add(ui.ModelText);

                TextBlock tmp;
                // колонка подписи 100 DIP: в моноширинном «Терминале» «Свободно 100%» — 13 знаков
                // по 6,9 DIP (≈ 90), при 82 подпись обрезалась до «Свободно 7…»
                FrameworkElement io = MeterLine("I/O", 100, 0, out ui.IoLabel, out ui.IoMeter, out tmp);
                io.Margin = new Thickness(0, 2, 0, 1);
                wrap.Children.Add(io);

                FrameworkElement used = MeterLine(Lang.S("Занято 0%", "Used 0%"), 100, 52, out ui.UsedLabel, out ui.UsedMeter, out ui.UsedValue);
                ui.UsedLine = used;
                wrap.Children.Add(used);

                FrameworkElement free = MeterLine(Lang.S("Свободно 0%", "Free 0%"), 100, 52, out ui.FreeLabel, out ui.FreeMeter, out ui.FreeValue);
                ui.FreeLine = free;
                wrap.Children.Add(free);

                // состояние накопителя: «исправен · 45 °C · износ 3%» (пусто — строка скрыта)
                ui.Info = Small(9.5, cMid);
                ui.Info.Margin = new Thickness(0, 3, 0, 0);
                ui.Info.TextTrimming = TextTrimming.CharacterEllipsis;
                ui.Info.Visibility = Visibility.Collapsed;
                wrap.Children.Add(ui.Info);

                sp.Children.Add(wrap);
                _diskRows.Add(ui);
            }
            return card;
        }

        void UpdateDisks(SysStats s)
        {
            if (_diskRows.Count > 0) DiskHealth.Ensure(null);      // состояние накопителей — в фоне, раз в 10 мин
            for (int i = 0; i < _diskRows.Count; i++)
            {
                DiskRowUi ui = _diskRows[i];
                DashDiskData dd = _w.DashDisk(i, s);
                string nameText = (dd.Letters.Length > 0 ? dd.Letters + " · " : "") + dd.Kind;
                if (ui.Name != null)
                {
                    ui.Name.Text = nameText;
                    ui.Name.Foreground = Theme.B(dd.Color);
                }
                if (ui.SegName != null)
                {
                    if (ui.SegName.Text != nameText || ui.SegName.Color != dd.Color)
                    {
                        ui.SegName.Text = nameText;
                        ui.SegName.Color = dd.Color;
                        if (ui.Frame != null) ui.Frame.RefreshSegs();
                    }
                }
                string modelText = DiskModelLine(dd);
                if (ui.ModelText != null)
                {
                    if (ui.ModelText.Text != modelText) ui.ModelText.Text = modelText;
                    ui.ModelText.Visibility = modelText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                }
                if (ui.SegModel != null && ui.SegModel.Text != modelText)
                {
                    ui.SegModel.Text = modelText;
                    if (ui.Frame != null) ui.Frame.RefreshSegs();
                }
                ui.Speed.Text = string.Format(Inv, "{0:0.0}/{1:0.0} {2}", dd.ReadMBs, dd.WriteMBs, Lang.S("МБ/с", "MB/s"));
                double pct = Math.Max(0, Math.Min(100, dd.Pct));
                ui.IoLabel.Text = string.Format(Inv, "I/O {0:0}%", pct);
                ui.IoMeter.Set(pct / 100.0, BarTone(pct, false));
                if (ui.IoSpark != null) ui.IoSpark.Set(_w.DashDiskSeries(i), dd.Color, 100);

                bool hasVol = dd.TotalGB > 0.05;
                ui.UsedLine.Visibility = hasVol ? Visibility.Visible : Visibility.Collapsed;
                ui.FreeLine.Visibility = hasVol ? Visibility.Visible : Visibility.Collapsed;
                string totalText = "";
                if (hasVol)
                {
                    double total = dd.TotalGB, free = Math.Max(0, Math.Min(total, dd.FreeGB));
                    double used = Math.Max(0, total - free);
                    double usedPct = used / total * 100.0, freePct = free / total * 100.0;
                    totalText = string.Format(Inv, "{0:0} {1}", total, Lang.S("ГБ", "GB"));
                    ui.UsedLabel.Text = string.Format(Inv, Lang.S("Занято {0:0}%", "Used {0:0}%"), usedPct);
                    ui.UsedValue.Text = string.Format(Inv, "{0:0} {1}", used, Lang.S("ГБ", "GB"));
                    ui.UsedMeter.Set(usedPct / 100.0, BarTone(usedPct, false));
                    ui.FreeLabel.Text = string.Format(Inv, Lang.S("Свободно {0:0}%", "Free {0:0}%"), freePct);
                    ui.FreeValue.Text = string.Format(Inv, "{0:0} {1}", free, Lang.S("ГБ", "GB"));
                    ui.FreeMeter.Set(freePct / 100.0, BarTone(freePct, true));
                }
                if (ui.Total != null) ui.Total.Text = totalText;

                // состояние и SMART: «исправен · 45 °C · износ 3%»
                string info = dd.Health;
                if (dd.TempC > 0)
                {
                    string t = string.Format(Inv, "{0} °C", dd.TempC);
                    info = info.Length > 0 ? info + " · " + t : t;
                }
                if (dd.WearPct >= 0)
                {
                    string w = string.Format(Inv, Lang.S("износ {0}%", "wear {0}%"), dd.WearPct);
                    info = info.Length > 0 ? info + " · " + w : w;
                }
                ui.Info.Text = info;
                ui.Info.Foreground = Theme.B(dd.Warn ? Theme.WarnColor : cMid);
                ui.Info.Visibility = info.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        /// <summary>
        /// Строка «производитель · модель»: «Micron · 2450 MTFDKBA512TFK», «Samsung · SSD 980 PRO 1TB».
        /// В «Консоли» стоит на верхней линии рамки диска, в «Терминале» — строкой внутри.
        /// </summary>
        static string DiskModelLine(DashDiskData dd)
        {
            string model = (dd.Model ?? "").Trim();
            string maker = (dd.Maker ?? "").Trim();
            if (maker.Length == 0) return model.Replace('_', ' ');
            if (model.Length == 0) return maker;
            if (model.StartsWith(maker, StringComparison.OrdinalIgnoreCase))
            {
                string rest = model.Substring(maker.Length).TrimStart('_', ' ', '-', '/', '·');
                rest = rest.Replace('_', ' ');
                return rest.Length > 0 ? maker + " · " + rest : maker;
            }
            return maker + " · " + model.Replace('_', ' ');
        }

        // ------------------------------------------------------------ СЕТЬ

        TermBorder BuildNetPanel()
        {
            TermBorder card = CardBox(new Thickness(12, 10, 12, 8));
            card.SetTitle(Lang.S("СЕТЬ", "NETWORK"));
            var g = new Grid();
            card.Child = g;
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(194) });

            _netGraph = new DotGraph();
            _netGraph.Net = true;
            _netGraph.When = delegate(int back) { return When(back); };
            Grid.SetColumn(_netGraph, 0);
            g.Children.Add(_netGraph);

            var stats = new Border();
            stats.BorderThickness = new Thickness(1);
            stats.BorderBrush = Theme.B(Theme.StrokeSoft);
            stats.Padding = new Thickness(8, 5, 8, 5);
            Grid.SetColumn(stats, 2);
            g.Children.Add(stats);
            var sp = new StackPanel();
            stats.Child = sp;

            TextBlock hd = Small(9.5, cLabel);
            hd.Text = Lang.S("ЗАГРУЗКА", "DOWNLOAD");
            hd.Margin = new Thickness(0, 0, 0, 1);
            sp.Children.Add(hd);
            _netRx = Small(11.5, cHi);
            _netRx.FontWeight = FontWeights.SemiBold;
            _netRx.FontFamily = new FontFamily(Theme.FontNum);
            _netRx.Margin = new Thickness(0, 0, 0, 4);
            sp.Children.Add(_netRx);

            hd = Small(9.5, cLabel);
            hd.Text = Lang.S("ОТДАЧА", "UPLOAD");
            hd.Margin = new Thickness(0, 0, 0, 1);
            sp.Children.Add(hd);
            _netTx = Small(11.5, cHi);
            _netTx.FontWeight = FontWeights.SemiBold;
            _netTx.FontFamily = new FontFamily(Theme.FontNum);
            _netTx.Margin = new Thickness(0, 0, 0, 4);
            sp.Children.Add(_netTx);

            _netDay = NetStatRow(sp, Lang.S("Сегодня", "Today"));
            _netMon = NetStatRow(sp, Lang.S("Месяц", "Month"));

            _netConn = Small(9.5, cMid);
            _netConn.TextTrimming = TextTrimming.CharacterEllipsis;
            _netConn.Margin = new Thickness(0, 3, 0, 0);
            sp.Children.Add(_netConn);
            return card;
        }

        static TextBlock NetStatRow(StackPanel sp, string label)
        {
            var line = new Grid();
            line.Margin = new Thickness(0, 0, 0, 1);
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var lab = new TextBlock();
            lab.FontFamily = new FontFamily(Theme.FontUi);
            lab.FontSize = Theme.Fs(10);
            lab.Foreground = Theme.B(Theme.TextMid);
            lab.Text = label;
            lab.Margin = new Thickness(0, 0, 8, 0);
            var val = new TextBlock();
            val.FontFamily = new FontFamily(Theme.FontUi);
            val.FontSize = Theme.Fs(10);
            val.Foreground = Theme.B(Theme.TextHi);
            val.TextAlignment = TextAlignment.Right;
            Grid.SetColumn(val, 1);
            line.Children.Add(lab);
            line.Children.Add(val);
            sp.Children.Add(line);
            return val;
        }

        void UpdateNet(SysStats s)
        {
            DashTileData d = _w.DashTile(_w.DashNetSlot, s, _period);
            _netGraph.Net = true;
            _netGraph.Points = Points;
            _netGraph.XLabels = AxisLabelsDl();
            _netGraph.Set(One(d.Series), OneStr(Lang.Net), OneStr(Theme.NetColor));
            _netRx.Text = string.Format(Inv, "↓ {0:0.0} {1}", s.NetRxMBs, Lang.S("МБ/с", "MB/s"));
            _netTx.Text = string.Format(Inv, "↑ {0:0.0} {1}", s.NetTxMBs, Lang.S("МБ/с", "MB/s"));
            NetSnapshot n = _w.DashNetInfo;
            if (n == null)
            {
                _netDay.Text = "";
                _netMon.Text = "";
                _netConn.Visibility = Visibility.Collapsed;
                return;
            }
            _netDay.Text = string.Format(Inv, "↓ {0}  ↑ {1}", _w.DashBytes(n.DayRx), _w.DashBytes(n.DayTx));
            _netMon.Text = string.Format(Inv, "↓ {0}  ↑ {1}", _w.DashBytes(n.MonRx), _w.DashBytes(n.MonTx));
            string conn = "";
            if (n.Kind.Length > 0)
            {
                conn = n.Kind;
                if (n.Ssid.Length > 0) conn += " «" + n.Ssid + "»";
                if (n.SpeedBps > 0) conn += " · " + _w.DashLink(n.SpeedBps);
                if (n.PingMs >= 0) conn += string.Format(Inv, Lang.S(" · {0:0} мс", " · {0:0} ms"), n.PingMs);
            }
            _netConn.Text = conn;
            _netConn.Visibility = conn.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        // ------------------------------------------------------------ ГП

        TermBorder BuildGpuPanel()
        {
            TermBorder card = CardBox(new Thickness(12, 10, 12, 8));
            card.SetTitle(Lang.S("ГП", "GPU"));
            var g = new Grid();
            card.Child = g;
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _gpuName = Small(10.5, cLabel);
            _gpuName.TextTrimming = TextTrimming.CharacterEllipsis;
            _gpuName.Margin = new Thickness(0, 0, 0, 2);
            Grid.SetRow(_gpuName, 0);
            g.Children.Add(_gpuName);

            _gpuGraph = new DotGraph();
            _gpuGraph.When = delegate(int back) { return When(back); };
            _gpuGraph.MinHeight = 64;
            _gpuGraph.Margin = new Thickness(0, 0, 0, 4);
            Grid.SetRow(_gpuGraph, 1);
            g.Children.Add(_gpuGraph);

            var st = new StackPanel();
            _gpuStats = st;
            Grid.SetRow(st, 2);
            g.Children.Add(st);

            TextBlock tmp;
            FrameworkElement l1 = MeterLine(Lang.S("Загрузка", "Load"), 76, 46, out tmp, out _gpuLoadMeter, out _gpuLoadVal);
            st.Children.Add(l1);
            FrameworkElement l2 = MeterLine(Lang.S("Видеопамять", "VRAM"), 76, 78, out tmp, out _gpuVramMeter, out _gpuVramVal);
            st.Children.Add(l2);
            FrameworkElement l3 = MeterLine(Lang.S("Свободно", "Free"), 76, 78, out tmp, out _gpuFreeMeter, out _gpuFreeVal);
            _gpuFreeLine = l3;
            st.Children.Add(l3);
            return card;
        }

        void UpdateGpu(SysStats s)
        {
            if (_gpuName == null) return;
            if (!s.HasGpu)
            {
                _gpuName.Text = Lang.S("Счётчики Windows недоступны", "Windows counters unavailable");
                if (_gpuStats != null) _gpuStats.Visibility = Visibility.Collapsed;
                return;
            }
            Hardware h = Hardware.Current;
            string name = h == null ? "" : h.GpuName;
            if (h != null && h.GpuMaker.Length > 0 && name.IndexOf(h.GpuMaker, StringComparison.OrdinalIgnoreCase) < 0)
                name = (h.GpuMaker + " " + name).Trim();
            _gpuName.Text = name.Length > 0 ? name : Lang.Gpu;
            if (_gpuStats != null) _gpuStats.Visibility = Visibility.Visible;

            double load = Math.Max(0, Math.Min(100, s.Gpu));
            _gpuLoadVal.Text = string.Format(Inv, "{0:0}%", load);
            _gpuLoadMeter.Set(load / 100.0, BarTone(load, false));

            double total = h == null ? 0 : h.GpuVramGB;
            double used = s.VramUsedGB >= 0.05 ? s.VramUsedGB : s.VramSharedGB;
            if (total > 0.05)
            {
                double free = Math.Max(0, total - used);
                _gpuVramVal.Text = string.Format(Inv, "{0:0.0} / {1:0.0} {2}", used, total, Lang.S("ГБ", "GB"));
                _gpuVramMeter.Set(used / total, BarTone(used / total * 100.0, false));
                _gpuFreeVal.Text = string.Format(Inv, "{0:0.0} {1}", free, Lang.S("ГБ", "GB"));
                _gpuFreeMeter.Set(free / total, BarTone(free / total * 100.0, true));
                _gpuFreeLine.Visibility = Visibility.Visible;
            }
            else
            {
                _gpuVramVal.Text = string.Format(Inv, "{0:0.0} {1}", used, Lang.S("ГБ", "GB"));
                _gpuVramMeter.Set(0, BarTone(0, false));
                _gpuFreeLine.Visibility = Visibility.Collapsed;
            }
        }

        // ------------------------------------------------------------ подписи времени и обновление

        /// <summary>Подписи оси времени графиков: пять равных отрезков периода.</summary>
        string[] AxisLabelsDl()
        {
            switch (_period)
            {
                case 0: return new[] { Lang.S("−1 мин", "−1 min"), Lang.S("−45 с", "−45 s"), Lang.S("−30 с", "−30 s"), Lang.S("−15 с", "−15 s"), Lang.S("сейчас", "now") };
                case 1: return new[] { Lang.S("−10 мин", "−10 min"), Lang.S("−7,5 мин", "−7.5 min"), Lang.S("−5 мин", "−5 min"), Lang.S("−2,5 мин", "−2.5 min"), Lang.S("сейчас", "now") };
                case 2: return new[] { Lang.S("−1 ч", "−1 h"), Lang.S("−45 мин", "−45 min"), Lang.S("−30 мин", "−30 min"), Lang.S("−15 мин", "−15 min"), Lang.S("сейчас", "now") };
                default: return new[] { Lang.S("−24 ч", "−24 h"), Lang.S("−18 ч", "−18 h"), Lang.S("−12 ч", "−12 h"), Lang.S("−6 ч", "−6 h"), Lang.S("сейчас", "now") };
            }
        }

        void RefreshDl(SysStats s)
        {
            RefreshStandard(s);
        }

        void RefreshStandard(SysStats s)
        {
            _lastStatsForDensity = s;
            if (_host == null || _cpuGraph == null || _builtSlots != _w.DashSlots) BuildBodyDl();      // накопитель подключили или отключили

            UpdateCpu(s);
            UpdateRam(s);
            UpdateDisks(s);
            UpdateGpu(s);
            UpdateNet(s);
            UpdateConsole(s);

            if ((DateTime.Now - _scanAt).TotalMinutes > 5) StartHealthScans();      // данные для «Диагностика → Состояние ПК»
            UpdateBell();
            UpdateTopProcs();
            UpdateMinHeight();
        }
    }
}
