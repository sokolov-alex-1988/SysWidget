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
    /// Поля и общие обновления «Мониторинга» (BuildBodyConsole и раскладка лежат в DashboardConsole):
    /// карточки-рамки, подписи, графики, шкалы; сюда же смотрят UpdateCpu/Ram/Disks/Gpu/Net.
    /// События Windows, тревоги и автозагрузка здесь не дублируются: у них свои вкладки.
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
            public DotSpark Spark;            // мини-график ядра
        }

        sealed class DiskRowUi
        {
            public FrameworkElement Root, UsedLine, FreeLine;
            public TextBlock Speed, Total, IoLabel, UsedLabel, UsedValue, FreeLabel, FreeValue, Info;
            public MeterBar IoMeter, UsedMeter, FreeMeter;
            public DotSpark IoSpark;          // мини-график активности диска
            public TermBorder Frame;          // своя рамка накопителя внутри общей рамки ДИСКИ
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
        FrameworkElement _gpuStats, _gpuFreeLine, _gpuLoadLine, _gpuVramLine;
        // вендорские счётчики ГП (температура, частоты, кулер): строки видны, только когда данные есть
        FrameworkElement _gpuTempLine, _gpuCoreLine, _gpuMemLine, _gpuFanLine;
        MeterBar _gpuTempMeter, _gpuCoreMeter, _gpuMemMeter, _gpuFanMeter;
        TextBlock _gpuTempVal, _gpuCoreVal, _gpuMemVal, _gpuFanVal;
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
            BuildBodyConsole();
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
        // ------------------------------------------------------------ ЦП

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
            EnsureCoresConsole(cores.Length);
            for (int i = 0; i < _coreRows.Count && i < cores.Length; i++)
            {
                double v = Math.Max(0, Math.Min(100, cores[i]));
                _coreRows[i].Pct.Text = string.Format(Inv, "{0:0}%", v);
                if (_coreRows[i].Freq != null)
                    _coreRows[i].Freq.Text = i < coreMhz.Length && coreMhz[i] > 0
                        ? string.Format(Inv, "{0:0.00} {1}", coreMhz[i] / 1000.0, Lang.S("ГГц", "GHz")) : "";
            }
        }

        // ------------------------------------------------------------ ОЗУ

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

        void UpdateDisks(SysStats s)
        {
            if (_diskRows.Count > 0) DiskHealth.Ensure(null);      // состояние накопителей — в фоне, раз в 10 мин
            for (int i = 0; i < _diskRows.Count; i++)
            {
                DiskRowUi ui = _diskRows[i];
                DashDiskData dd = _w.DashDisk(i, s);
                string nameText = (dd.Letters.Length > 0 ? dd.Letters + " · " : "") + dd.Kind;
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

        void UpdateGpu(SysStats s)
        {
            if (_gpuName == null) return;
            if (!s.HasGpu)
            {
                _gpuName.Text = Lang.S("Счётчики Windows недоступны", "Windows counters unavailable");
                // счётчиков Windows нет, но температура/частоты/кулер могли прийти от NVML/ADL/WDDM — показываем их
                bool hasTel = s.GpuTempC > 0 || s.GpuCoreMHz > 0 || s.GpuMemMHz > 0 || (s.GpuFanPct >= 0 && s.GpuFanPct <= 100);
                if (_gpuStats != null) _gpuStats.Visibility = hasTel ? Visibility.Visible : Visibility.Collapsed;
                if (hasTel)
                {
                    if (_gpuLoadLine != null) _gpuLoadLine.Visibility = Visibility.Collapsed;
                    if (_gpuVramLine != null) _gpuVramLine.Visibility = Visibility.Collapsed;
                    if (_gpuFreeLine != null) _gpuFreeLine.Visibility = Visibility.Collapsed;
                    if (_gpuEngines != null) _gpuEngines.Visibility = Visibility.Collapsed;
                    if (_gpuEngRows != null)
                        foreach (GpuEngRowUi r in _gpuEngRows) r.Root.Visibility = Visibility.Collapsed;
                    UpdateGpuVendor(s);
                }
                return;
            }
            Hardware h = Hardware.Current;
            string name = h == null ? "" : h.GpuName;
            if (h != null && h.GpuMaker.Length > 0 && name.IndexOf(h.GpuMaker, StringComparison.OrdinalIgnoreCase) < 0)
                name = (h.GpuMaker + " " + name).Trim();
            _gpuName.Text = name.Length > 0 ? name : Lang.Gpu;
            if (_gpuStats != null) _gpuStats.Visibility = Visibility.Visible;
            if (_gpuLoadLine != null) _gpuLoadLine.Visibility = Visibility.Visible;
            if (_gpuVramLine != null) _gpuVramLine.Visibility = Visibility.Visible;
            if (_gpuEngines != null) _gpuEngines.Visibility = Visibility.Visible;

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
            UpdateGpuVendor(s);
        }

        /// <summary>
        /// Температура, частоты ядра и памяти, кулер ГП (NVML/ADL). Чего карта не отдаёт — строка скрыта;
        /// у встроенной графики (Intel) скрыты все четыре.
        /// </summary>
        void UpdateGpuVendor(SysStats s)
        {
            if (_gpuTempLine == null) return;

            bool hasTemp = s.GpuTempC > 0 && s.GpuTempC < 150;
            _gpuTempLine.Visibility = hasTemp ? Visibility.Visible : Visibility.Collapsed;
            if (hasTemp)
            {
                _gpuTempVal.Text = string.Format(Inv, "{0:0} °C", s.GpuTempC);
                _gpuTempMeter.Set(Math.Max(0, Math.Min(100, s.GpuTempC)) / 100.0, BarTone(s.GpuTempC, false));
            }

            bool hasCore = s.GpuCoreMHz > 0;
            _gpuCoreLine.Visibility = hasCore ? Visibility.Visible : Visibility.Collapsed;
            if (hasCore)
            {
                _gpuCoreVal.Text = string.Format(Inv, "{0:0} {1}", s.GpuCoreMHz, Lang.S("МГц", "MHz"));
                if (s.GpuCoreMaxMHz > 0)
                {
                    _gpuCoreMeter.Visibility = Visibility.Visible;
                    _gpuCoreMeter.Set(Math.Max(0, Math.Min(1, s.GpuCoreMHz / s.GpuCoreMaxMHz)), Theme.GpuColor);
                }
                else _gpuCoreMeter.Visibility = Visibility.Collapsed;
            }

            bool hasMem = s.GpuMemMHz > 0;
            _gpuMemLine.Visibility = hasMem ? Visibility.Visible : Visibility.Collapsed;
            if (hasMem)
            {
                _gpuMemVal.Text = string.Format(Inv, "{0:0} {1}", s.GpuMemMHz, Lang.S("МГц", "MHz"));
                if (s.GpuMemMaxMHz > 0)
                {
                    _gpuMemMeter.Visibility = Visibility.Visible;
                    _gpuMemMeter.Set(Math.Max(0, Math.Min(1, s.GpuMemMHz / s.GpuMemMaxMHz)), Theme.GpuColor);
                }
                else _gpuMemMeter.Visibility = Visibility.Collapsed;
            }

            bool hasFan = s.GpuFanPct >= 0 && s.GpuFanPct <= 100;
            _gpuFanLine.Visibility = hasFan ? Visibility.Visible : Visibility.Collapsed;
            if (hasFan)
            {
                _gpuFanVal.Text = string.Format(Inv, "{0:0}%", s.GpuFanPct);
                _gpuFanMeter.Set(s.GpuFanPct / 100.0, Theme.Accent);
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

            if ((DateTime.Now - _scanAt).TotalMinutes > 5) StartHealthScans();      // данные для «Диагностика → Проверки → Состояние ПК»
            UpdateBell();
            UpdateTopProcs();
            UpdateMinHeight();
        }
    }
}
