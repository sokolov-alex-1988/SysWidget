// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;

namespace SysWidget
{
    /// <summary>Процесс в поминутной сводке.</summary>
    public sealed class MinuteProc
    {
        public string Name = "";
        public double Cpu;     // средняя загрузка ЦП за минуту, %
        public double RamMb;   // максимум памяти, МБ
        public double IoMBs;   // средняя скорость ввода-вывода, МБ/с
        public int Count;
    }

    /// <summary>Поминутная сводка: усреднённые и пиковые метрики и топ-процессы.</summary>
    public sealed class MinuteRec
    {
        public DateTime Start;
        public int Samples;
        public double CpuAvg, CpuMax, RamAvg, RamMax, GpuAvg, GpuMax, DiskAvg, DiskMax, NetAvg, NetMax, Mhz;
        public MinuteProc[] Top = new MinuteProc[0];
    }

    /// <summary>Что показывает поминутный архив для выбранной минуты.</summary>
    public sealed class MinutePoint
    {
        public DateTime Minute;
        public bool Precise;        // true — по секундам из кольца, false — из сохранённой сводки
        public int Samples;
        public double CpuAvg, CpuMax, RamAvg, RamMax, GpuAvg, GpuMax, DiskAvg, DiskMax, NetAvg, NetMax, Mhz;
        public List<MinuteProc> Procs = new List<MinuteProc>();
        public List<string> Notes = new List<string>();      // тревоги и события этой минуты
    }

    /// <summary>
    /// Поминутный архив: последние 15 минут — посекундно из кольца «Чёрного ящика», более старые —
    /// из поминутной сводки <see cref="History"/> (history.txt: там же метрики, число замеров и топ-процессы;
    /// отдельного файла chrono.txt больше нет).
    /// </summary>
    public static class MinuteArchive
    {
        public static DateTime TruncMin(DateTime t)
        {
            return new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0, t.Kind);
        }

        /// <summary>Топ-процессы из фонового кольца «Чёрного ящика» — в общее поминутное хранилище.</summary>
        public static void OnSnap(ProcSnap s)
        {
            History h = History.Shared;
            if (h != null) h.AddSnap(s);
        }

        /// <summary>Все минуты (законченные и текущая), по возрастанию времени.</summary>
        public static List<MinuteRec> Minutes()
        {
            History h = History.Shared;
            return h == null ? new List<MinuteRec>() : h.MinuteList();
        }

        /// <summary>Сводка за выбранную минуту; null — данных за неё нет.</summary>
        public static MinutePoint PointAt(DateTime t)
        {
            DateTime m = TruncMin(t);
            DateTime end = m.AddMinutes(1);
            var cp = new MinutePoint { Minute = m };

            List<RingPoint> pts = BlackBox.RingRange(m, end.AddTicks(-1));
            if (pts.Count > 0)
            {
                cp.Precise = true;
                cp.Samples = pts.Count;
                double cpuSum = 0, ramSum = 0, gpuSum = 0, diskSum = 0, netSum = 0, mhzSum = 0;
                bool hasGpu = false;
                foreach (RingPoint p in pts)
                {
                    cpuSum += p.Cpu; if (p.Cpu > cp.CpuMax) cp.CpuMax = p.Cpu;
                    ramSum += p.RamPct; if (p.RamPct > cp.RamMax) cp.RamMax = p.RamPct;
                    if (p.HasGpu) hasGpu = true;
                    if (p.HasGpu || p.Gpu > 0) { gpuSum += p.Gpu; if (p.Gpu > cp.GpuMax) cp.GpuMax = p.Gpu; }
                    diskSum += p.DiskPct; if (p.DiskPct > cp.DiskMax) cp.DiskMax = p.DiskPct;
                    double net = p.NetRx + p.NetTx;
                    netSum += net; if (net > cp.NetMax) cp.NetMax = net;
                    mhzSum += p.MHz;
                }
                int n = pts.Count;
                cp.CpuAvg = cpuSum / n; cp.RamAvg = ramSum / n;
                cp.GpuAvg = hasGpu ? gpuSum / n : 0;
                cp.DiskAvg = diskSum / n; cp.NetAvg = netSum / n; cp.Mhz = mhzSum / n;

                List<ProcSnap> snaps = BlackBox.SnapsRange(m, end.AddTicks(-1));
                var acc = new Dictionary<string, ProcAcc>(StringComparer.OrdinalIgnoreCase);
                foreach (ProcSnap sn in snaps)
                {
                    if (!sn.Valid || sn.Top == null) continue;
                    foreach (ProcPoint pp in sn.Top)
                    {
                        ProcAcc a;
                        if (!acc.TryGetValue(pp.Name, out a)) { a = new ProcAcc { Name = pp.Name }; acc[pp.Name] = a; }
                        a.N++;
                        a.CpuSum += pp.Cpu; if (pp.Cpu > a.CpuMax) a.CpuMax = pp.Cpu;
                        if (pp.RamMb > a.RamMax) a.RamMax = pp.RamMb;
                        a.IoSum += pp.IoMBs; if (pp.IoMBs > a.IoMax) a.IoMax = pp.IoMBs;
                        if (pp.Count > a.Count) a.Count = pp.Count;
                    }
                }
                var list = new List<MinuteProc>();
                foreach (ProcAcc a in acc.Values)
                    list.Add(new MinuteProc { Name = a.Name, Cpu = a.N > 0 ? a.CpuSum / a.N : 0, RamMb = a.RamMax, IoMBs = a.N > 0 ? a.IoSum / a.N : 0, Count = a.Count });
                cp.Procs = list;
            }
            else
            {
                History h = History.Shared;
                MinuteRec cm = h == null ? null : h.MinuteAt(m);
                if (cm == null) return null;
                cp.Samples = cm.Samples;
                cp.CpuAvg = cm.CpuAvg; cp.CpuMax = cm.CpuMax;
                cp.RamAvg = cm.RamAvg; cp.RamMax = cm.RamMax;
                cp.GpuAvg = cm.GpuAvg; cp.GpuMax = cm.GpuMax;
                cp.DiskAvg = cm.DiskAvg; cp.DiskMax = cm.DiskMax;
                cp.NetAvg = cm.NetAvg; cp.NetMax = cm.NetMax;
                cp.Mhz = cm.Mhz;
                if (cm.Top != null) cp.Procs = new List<MinuteProc>(cm.Top);
            }

            // тревоги и события Windows за эту минуту
            try
            {
                foreach (AlertEntry e in AlertLog.Recent(100))
                    if (e.Time >= m && e.Time < end)
                        cp.Notes.Add(e.Time.ToString("HH:mm:ss", CultureInfo.CurrentCulture) + "   " + e.Text);
                List<WinEvent> evs = WinEvents.Items;
                if (evs != null)
                {
                    foreach (WinEvent ev in evs)
                    {
                        if (ev.Time < m) continue;
                        if (ev.Time >= end) break;
                        cp.Notes.Add(ev.Time.ToString("HH:mm:ss", CultureInfo.CurrentCulture) + "   " + ev.Title + (ev.Detail.Length > 0 ? " — " + ev.Detail : ""));
                        if (cp.Notes.Count > 14) break;
                    }
                }
                foreach (WinUpdate wu in UpdateImpact.Items())
                {
                    if (wu.Time < m || wu.Time >= end) continue;
                    cp.Notes.Add(wu.Time.ToString("HH:mm:ss", CultureInfo.CurrentCulture) + "   " + Lang.S("Обновление Windows: ", "Windows update: ") + wu.Title);
                    if (cp.Notes.Count > 14) break;
                }
            }
            catch { }
            return cp;
        }

        sealed class ProcAcc
        {
            public string Name = "";
            public int N, Count;
            public double CpuSum, CpuMax, RamMax, IoSum, IoMax;
        }
    }
}
