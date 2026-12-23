// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Management;
using System.Text;
using System.Threading;

namespace SysWidget
{
    public sealed class EnergyProc
    {
        public string Name = "";
        public double Watts;
        public double SharePct;     // доля потребления процессора, %
        public double Cpu;          // загрузка ЦП процессом, %
    }

    public sealed class EnergyData
    {
        public bool HasBattery;
        public bool OnAc;
        public bool Charging;
        public double BatteryPct;
        public string StatusText = "";
        public double DesignWh, FullWh, CurrentWh;
        public bool HasWh;
        public double DrainPctPerHour;      // расход батареи, %/ч
        public double DrainW;               // оценка мощности разряда, Вт
        public double HoursLeft;            // оценка остатка, ч; −1 — неизвестно
        public double CpuW;                 // потребление процессора, Вт
        public double TotalW;               // оценка общего потребления, Вт
        public string Verdict = "";
        public string Hint = "";
        public List<EnergyProc> Procs = new List<EnergyProc>();
    }

    /// <summary>
    /// «Питание» — отчёт для ноутбуков: заряд и состояние батареи, ёмкость (мА·ч из WMI), скорость разряда
    /// по истории наблюдений, прогноз времени работы и оценка «кто ест батарею» — распределение
    /// потребления процессора (RAPL CpuPowerW, если Windows его отдаёт, иначе оценка) по процессам.
    /// При переходе на батарею и обратно может сам включать/выключать профиль «Экономия».
    /// </summary>
    public static class EnergyReport
    {
        struct Sample { public DateTime At; public double Pct; }

        static readonly object Gate = new object();
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly List<Sample> _hist = new List<Sample>();
        static bool _loaded;
        static bool _autoProfiles = true;
        static DateTime _lastSample = DateTime.MinValue;
        static bool? _wasAc;
        static int _saves;

        static bool _whLoaded, _whLoading;
        static double _designWh, _fullWh;
        static int _cycles = -1;

        static string CfgPath { get { return AppPaths.File_("energy.txt"); } }

        public static bool AutoProfiles
        {
            get { lock (Gate) { EnsureLoaded(); return _autoProfiles; } }
        }

        public static void SetAutoProfiles(bool on)
        {
            lock (Gate) { EnsureLoaded(); _autoProfiles = on; }
            Save();
        }

        static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                if (!File.Exists(CfgPath)) return;
                foreach (string line in File.ReadAllLines(CfgPath, Encoding.UTF8))
                {
                    string[] f = line.Split('\t');
                    if (f.Length >= 2 && f[0] == "AUTO") _autoProfiles = f[1] != "0";
                    else if (f.Length >= 3 && f[0] == "E")
                    {
                        long ticks; double pct;
                        if (long.TryParse(f[1], NumberStyles.Integer, Inv, out ticks) && double.TryParse(f[2], NumberStyles.Float, Inv, out pct))
                        {
                            DateTime at = new DateTime(ticks);
                            if ((DateTime.Now - at).TotalHours <= 24) _hist.Add(new Sample { At = at, Pct = pct });
                        }
                    }
                }
            }
            catch (Exception ex) { ErrorLog.Write("energy load", ex); }
        }

        static void Save()
        {
            try
            {
                var sb = new StringBuilder();
                lock (Gate)
                {
                    sb.Append("AUTO\t").Append(_autoProfiles ? "1" : "0").Append('\n');
                    DateTime cut = DateTime.Now.AddHours(-24);
                    foreach (Sample s in _hist)
                        if (s.At >= cut) sb.Append("E\t").Append(s.At.Ticks.ToString(Inv)).Append('\t').Append(s.Pct.ToString("0.0", Inv)).Append('\n');
                }
                AtomicFile.WriteAllText(CfgPath, sb.ToString());
            }
            catch (Exception ex) { ErrorLog.Write("energy save", ex); }
        }

        /// <summary>Прочитать ёмкость батареи из WMI (в фоне, один раз).</summary>
        public static void WarmUp()
        {
            lock (Gate)
            {
                if (_whLoaded || _whLoading) return;
                _whLoading = true;
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                double design = 0, full = 0; int cycles = -1;
                try
                {
                    using (var s = new ManagementObjectSearcher("root\\wmi", "SELECT DesignedCapacity FROM BatteryStaticData"))
                        foreach (ManagementBaseObject o in s.Get())
                        {
                            try { design = Convert.ToDouble(o["DesignedCapacity"], Inv); } catch { }
                            break;
                        }
                }
                catch { }
                try
                {
                    using (var s = new ManagementObjectSearcher("root\\wmi", "SELECT FullChargedCapacity, CycleCount FROM BatteryFullChargedCapacity"))
                        foreach (ManagementBaseObject o in s.Get())
                        {
                            try { full = Convert.ToDouble(o["FullChargedCapacity"], Inv); } catch { }
                            try { cycles = Convert.ToInt32(o["CycleCount"], Inv); } catch { }
                            break;
                        }
                }
                catch { }
                if (full <= 0 || design <= 0)
                {
                    try
                    {
                        using (var s = new ManagementObjectSearcher("SELECT DesignCapacity, FullChargeCapacity FROM Win32_Battery"))
                            foreach (ManagementBaseObject o in s.Get())
                            {
                                try { if (design <= 0) design = Convert.ToDouble(o["DesignCapacity"], Inv); } catch { }
                                try { if (full <= 0) full = Convert.ToDouble(o["FullChargeCapacity"], Inv); } catch { }
                                break;
                            }
                    }
                    catch { }
                }
                lock (Gate)
                {
                    // WMI отдаёт мВт·ч; переводим в Вт·ч
                    if (design > 0) _designWh = design / 1000.0;
                    if (full > 0) _fullWh = full / 1000.0;
                    if (_fullWh <= 0 && _designWh > 0) _fullWh = _designWh;
                    _cycles = cycles;
                    _whLoaded = true;
                    _whLoading = false;
                }
            });
        }

        public static int Cycles
        {
            get { lock (Gate) return _cycles; }
        }

        static bool ReadPower(out bool hasBattery, out bool onAc, out bool charging, out double pct, out int osRemainSec)
        {
            hasBattery = false; onAc = true; charging = false; pct = -1; osRemainSec = -1;
            try
            {
                System.Windows.Forms.PowerStatus ps = System.Windows.Forms.SystemInformation.PowerStatus;
                onAc = ps.PowerLineStatus != System.Windows.Forms.PowerLineStatus.Offline;
                bool noBat = (ps.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) != 0;
                float pc = ps.BatteryLifePercent;
                hasBattery = !noBat && pc >= 0 && pc <= 1.0f;
                if (hasBattery) pct = pc * 100.0;
                charging = (ps.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.Charging) != 0;
                osRemainSec = ps.BatteryLifeRemaining;
                return hasBattery;
            }
            catch { return false; }
        }

        /// <summary>Вызывается из Widget.Update на каждом замере. transition: 1 — перешли на сеть, 0 — на батарею.</summary>
        public static void Tick(SysStats s, Action<int> transition)
        {
            bool hasBat, onAc, charging; double pct; int osRem;
            ReadPower(out hasBat, out onAc, out charging, out pct, out osRem);
            bool changed = false;
            if (_wasAc.HasValue && _wasAc.Value != onAc)
            {
                if (transition != null) { try { transition(onAc ? 1 : 0); } catch (Exception ex) { ErrorLog.Write("energy transition", ex); } }
            }
            _wasAc = onAc;
            if (!hasBat) return;
            DateTime now = DateTime.Now;
            lock (Gate)
            {
                EnsureLoaded();
                if (_lastSample == DateTime.MinValue || (now - _lastSample).TotalSeconds >= 30)
                {
                    _lastSample = now;
                    if (!onAc && pct >= 0)
                    {
                        _hist.Add(new Sample { At = now, Pct = pct });
                        while (_hist.Count > 0 && (now - _hist[0].At).TotalHours > 24) _hist.RemoveAt(0);
                        changed = true;
                    }
                }
            }
            if (changed && (++_saves % 20 == 0)) Save();
        }

        static double EstimateCpuW(SysStats s)
        {
            if (s != null && s.CpuPowerW > 0) return s.CpuPowerW;
            double load = s == null ? 0 : Math.Max(0, Math.Min(100, s.Cpu));
            return 2.0 + load / 100.0 * 22.0;      // грубая оценка, когда RAPL недоступен
        }

        public static EnergyData Build(SysStats s)
        {
            bool hasBat, onAc, charging; double pct; int osRem;
            ReadPower(out hasBat, out onAc, out charging, out pct, out osRem);
            WarmUp();
            var d = new EnergyData { HasBattery = hasBat, OnAc = onAc, Charging = charging, BatteryPct = pct < 0 ? 0 : pct };
            double design, full; int cycles;
            lock (Gate)
            {
                EnsureLoaded();
                design = _designWh; full = _fullWh; cycles = _cycles;
                DateTime now = DateTime.Now;
                // оценка разряда по истории за последний час (только пока на батарее)
                if (hasBat && !onAc && pct >= 0)
                {
                    Sample first = new Sample(); bool have = false;
                    for (int i = _hist.Count - 1; i >= 0; i--)
                    {
                        if ((now - _hist[i].At).TotalHours > 1) break;
                        first = _hist[i]; have = true;
                    }
                    if (have && (now - first.At).TotalMinutes >= 2 && first.Pct - pct > 0.05)
                        d.DrainPctPerHour = (first.Pct - pct) / (now - first.At).TotalMinutes * 60.0;
                }
            }
            d.DesignWh = design; d.FullWh = full; d.HasWh = full > 0;
            if (hasBat && pct >= 0)
            {
                d.CurrentWh = full > 0 ? full * pct / 100.0 : 0;
                if (d.DrainPctPerHour > 0)
                {
                    if (full > 0) d.DrainW = d.DrainPctPerHour / 100.0 * full;
                    d.HoursLeft = pct / d.DrainPctPerHour;
                }
                if (d.HoursLeft <= 0 && osRem > 0) d.HoursLeft = osRem / 3600.0;
            }
            d.CpuW = EstimateCpuW(s);
            double gpuW = s != null && s.HasGpu ? s.Gpu / 100.0 * 12.0 : 0;
            d.TotalW = d.CpuW + gpuW + 4.0;

            // кто ест батарею: распределяем потребление ЦП по процессам (топ по ЦП из кольца)
            ProcSnap snap = BlackBox.LastProcSnap();
            if (snap != null && snap.Valid && snap.Top != null)
            {
                double sum = 0;
                foreach (ProcPoint pp in snap.Top) if (pp.Cpu > 0.05) sum += pp.Cpu;
                if (sum > 0)
                {
                    var list = new List<EnergyProc>();
                    foreach (ProcPoint pp in snap.Top)
                    {
                        if (pp.Cpu < 0.05) continue;
                        double share = pp.Cpu / sum;
                        list.Add(new EnergyProc { Name = pp.Name, Cpu = pp.Cpu, SharePct = share * 100.0, Watts = d.CpuW * share });
                    }
                    list.Sort(delegate(EnergyProc a, EnergyProc b) { return b.Watts.CompareTo(a.Watts); });
                    if (list.Count > 10) list.RemoveRange(10, list.Count - 10);
                    d.Procs = list;
                }
            }

            // тексты
            if (!hasBat)
            {
                d.StatusText = Lang.S("Батарея не найдена", "No battery found");
                d.Verdict = Lang.S("Это настольный ПК или у ноутбука нет батареи: отчёт о питании с прогнозом доступен на ноутбуках. Оценка потребления процессора сейчас — ",
                    "This is a desktop or the laptop has no battery: the power report with forecast is for laptops. Estimated CPU power now — ")
                    + d.CpuW.ToString("0.0", CultureInfo.CurrentCulture) + Lang.S(" Вт.", " W.");
                d.Hint = Lang.S("Здесь видно, кто из процессов тратит больше всего процессорного времени — это и есть основной вклад в расход батареи.",
                    "This shows which processes use the most CPU time — that is the main contribution to battery drain.");
                return d;
            }
            string bat = d.BatteryPct.ToString("0", CultureInfo.CurrentCulture) + "%";
            if (onAc)
            {
                d.StatusText = charging ? Lang.S("от сети, идёт зарядка · ", "on AC, charging · ") + bat : Lang.S("от сети · ", "on AC · ") + bat;
                d.Verdict = Lang.S("Питание от сети, заряд ", "Running on AC power, battery ") + bat
                    + (charging ? Lang.S(" (заряжается)", " (charging)") : "")
                    + (full > 0 ? Lang.S(" · ёмкость ", " · full charge ") + full.ToString("0.0", CultureInfo.CurrentCulture) + Lang.S(" Вт·ч", " Wh") : "")
                    + (design > 0 ? Lang.S(" из ", " of ") + design.ToString("0.0", CultureInfo.CurrentCulture) + Lang.S(" Вт·ч расчётной", " Wh design") : "")
                    + (cycles >= 0 ? Lang.S(" · циклов: ", " · cycles: ") + cycles : "");
                if (design > 0 && full > 0)
                {
                    double health = full / design * 100.0;
                    d.Verdict += Lang.S(" · износ ", " · wear ") + (100.0 - health).ToString("0", CultureInfo.CurrentCulture) + "%";
                }
            }
            else
            {
                d.StatusText = Lang.S("от батареи · ", "on battery · ") + bat;
                string left = "";
                if (d.HoursLeft > 0)
                {
                    int totalMin = (int)Math.Round(d.HoursLeft * 60);
                    left = totalMin >= 60 ? (totalMin / 60) + Lang.S(" ч ", " h ") + (totalMin % 60) + Lang.S(" мин", " min") : totalMin + Lang.S(" мин", " min");
                }
                d.Verdict = Lang.S("От батареи: ", "On battery: ") + bat
                    + (d.DrainPctPerHour > 0 ? Lang.S(", расход ", ", drain ") + d.DrainPctPerHour.ToString("0.0", CultureInfo.CurrentCulture) + Lang.S(" %/ч", " %/h") : "")
                    + (d.DrainW > 0 ? " (~" + d.DrainW.ToString("0.0", CultureInfo.CurrentCulture) + Lang.S(" Вт)", " W)") : "")
                    + (left.Length > 0 ? Lang.S(" · осталось примерно ", " · about ") + left : Lang.S(" · прогноз появится после пары минут наблюдения", " · forecast appears after a couple of minutes of observation"));
                d.Hint = Lang.S("Расход считается по истории заряда за последний час; «кто ест батарею» — оценка по доле процессорного времени процессов.",
                    "Drain is computed from the last hour of battery history; “who drains the battery” is estimated from each process's share of CPU time.");
            }
            if (cycles >= 0 || (design > 0 && full > 0))
            {
                // примечание про износ оставляем в строке состояния
            }
            return d;
        }
    }
}
