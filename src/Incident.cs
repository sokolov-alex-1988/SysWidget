// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace SysWidget
{
    /// <summary>Зафиксированный инцидент нагрузки: что было, кто виноват, сколько длилось.</summary>
    public sealed class Incident
    {
        public DateTime Start, End;
        public bool Active;
        public int Severity;          // 1 — внимание, 2 — серьёзно
        public string Kind = "";      // cpu, ram, disk, gpu, net, throttle
        public double Peak;
        public string Verdict = "";
        public string Culprit = "";
    }

    /// <summary>
    /// Непрерывный «Разбор инцидента»: каждую секунду смотрит на последние секунды кольца «Чёрного ящика»
    /// и отвечает не «что высоко», а «что случилось и кто виноват». Подтверждённые эпизоды (среднее выше
    /// порога тревоги) копятся в истории incidents.txt; лёгкие («выше порога предупреждения») показываются
    /// как наблюдение. Подсказка «кто грузит» подмешивается в обычные тревоги (Alerts).
    /// </summary>
    public static class IncidentAnalyzer
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        const double NetLimit = 25.0;       // МБ/с — сеть считаем загруженной
        const double Hyst = 5.0;
        static readonly object Gate = new object();

        static readonly List<Incident> _recent = new List<Incident>();     // старые первыми
        static readonly Dictionary<string, Incident> _active = new Dictionary<string, Incident>();
        static bool _loaded;
        static long _lastTickMs;
        static long _lastSaveMs;
        static long _lastGrowthMs;
        static string _growthCache = "";
        static bool _dirty;

        public static volatile int Version;
        public static string LiveVerdict = "";      // строка для окна: «Сейчас всё спокойно…» или инцидент
        public static int LiveSev;                  // 0 — спокойно, 1 — внимание, 2 — проблема
        public static DateTime LiveAt = DateTime.MinValue;

        static string _briefCpu = "", _briefRam = "", _briefDisk = "", _briefGpu = "";

        static string FilePath { get { return AppPaths.File_("incidents.txt"); } }

        public static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    string[] f = line.Split('\t');
                    if (f.Length < 9) continue;
                    Incident inc = new Incident();
                    long a, b;
                    int active, sev; double peak;
                    if (!long.TryParse(f[0], NumberStyles.Integer, Inv, out a)) continue;
                    if (!long.TryParse(f[1], NumberStyles.Integer, Inv, out b)) b = a;
                    if (!int.TryParse(f[2], NumberStyles.Integer, Inv, out active)) active = 0;
                    if (!int.TryParse(f[3], NumberStyles.Integer, Inv, out sev)) sev = 1;
                    double.TryParse(f[5], NumberStyles.Float, Inv, out peak);
                    inc.Start = new DateTime(a);
                    inc.End = new DateTime(b == 0 ? a : b);
                    inc.Active = false;       // в прошлом запуске инцидент не мог остаться активным
                    inc.Severity = sev; inc.Kind = f[4]; inc.Peak = peak; inc.Verdict = f[6]; inc.Culprit = f[7];
                    // последнее поле f[8] — запас под будущее
                    _recent.Add(inc);
                }
                if (_recent.Count > 250) _recent.RemoveRange(0, _recent.Count - 250);
            }
            catch (Exception ex) { ErrorLog.Write("incidents load", ex); }
        }

        static string F(double v) { return v.ToString("0.###", Inv); }

        public static void Save()
        {
            lock (Gate)
            {
                try
                {
                    var sb = new StringBuilder();
                    // активный сейчас инцидент ещё не закончился: при сохранении/закрытии пишем длительность до сейчас
                    DateTime nowSave = DateTime.Now;
                    foreach (Incident inc in _recent)
                    {
                        if (inc.Active && inc.End < nowSave) inc.End = nowSave;
                        sb.Append(inc.Start.Ticks.ToString(Inv)).Append('\t')
                          .Append(inc.End.Ticks.ToString(Inv)).Append('\t')
                          .Append(inc.Active ? "1" : "0").Append('\t')
                          .Append(inc.Severity.ToString(Inv)).Append('\t')
                          .Append(inc.Kind).Append('\t')
                          .Append(F(inc.Peak)).Append('\t')
                          .Append((inc.Verdict ?? "").Replace('\t', ' ').Replace('\n', ' ')).Append('\t')
                          .Append((inc.Culprit ?? "").Replace('\t', ' ')).Append('\t')
                          .Append('\n');
                    }
                    AtomicFile.WriteAllText(FilePath, sb.ToString());
                    _lastSaveMs = Utils.MonoMs;
                    _dirty = false;
                }
                catch (Exception ex) { ErrorLog.Write("incidents save", ex); }
            }
        }

        /// <summary>Последние инциденты, новые первыми.</summary>
        public static List<Incident> Recent(int n)
        {
            lock (Gate)
            {
                var res = new List<Incident>();
                for (int i = _recent.Count - 1; i >= 0 && res.Count < n; i--) res.Add(_recent[i]);
                return res;
            }
        }

        /// <summary>Короткая подсказка «кто грузит» для тревоги Alerts (пусто — неизвестно).</summary>
        public static string BriefFor(AlertKind kind)
        {
            if (kind == AlertKind.Cpu) return _briefCpu;
            if (kind == AlertKind.Ram) return _briefRam;
            if (kind == AlertKind.Disk) return _briefDisk;
            if (kind == AlertKind.Gpu) return _briefGpu;
            return "";
        }

        // ------------------------------------------------------------ анализ

        sealed class PS
        {
            public string Name = "";
            public int N;
            public double SumCpu, SumIo, MaxRam, FirstRam = -1, LastRam;
        }

        static List<PS> AggProcs(DateTime from, DateTime to)
        {
            var map = new Dictionary<string, PS>(StringComparer.OrdinalIgnoreCase);
            List<ProcSnap> snaps = BlackBox.SnapsRange(from, to);
            foreach (ProcSnap sn in snaps)
            {
                if (!sn.Valid || sn.Top == null) continue;
                foreach (ProcPoint p in sn.Top)
                {
                    PS a;
                    if (!map.TryGetValue(p.Name, out a)) { a = new PS { Name = p.Name }; map[p.Name] = a; }
                    a.N++;
                    a.SumCpu += p.Cpu;
                    a.SumIo += p.IoMBs;
                    if (p.RamMb > a.MaxRam) a.MaxRam = p.RamMb;
                    if (a.FirstRam < 0) a.FirstRam = p.RamMb;
                    a.LastRam = p.RamMb;
                }
            }
            return new List<PS>(map.Values);
        }

        static List<PS> TopBy(List<PS> all, Func<PS, double> key, int n, double min)
        {
            var copy = new List<PS>(all);
            copy.Sort(delegate(PS a, PS b) { return key(b).CompareTo(key(a)); });
            var res = new List<PS>();
            foreach (PS p in copy)
            {
                if (res.Count >= n) break;
                if (key(p) < min) break;
                res.Add(p);
            }
            return res;
        }

        static string Names(List<PS> top, Func<PS, string> fmt)
        {
            var parts = new List<string>();
            foreach (PS p in top) parts.Add(p.Name + (p.N > 0 ? "" : "") + " " + fmt(p));
            return string.Join(", ", parts.ToArray());
        }

        static string RamShort(double mb)
        {
            return mb >= 1024 ? (mb / 1024.0).ToString("0.0", CultureInfo.CurrentCulture) + Lang.S(" ГБ", " GB")
                : mb.ToString("0", CultureInfo.CurrentCulture) + Lang.S(" МБ", " MB");
        }

        /// <summary>Вызывается каждый замер из Widget.Update (до Alerts.Update, чтобы подсказка успела попасть в тревогу).</summary>
        public static void Tick(SysStats s, Alerts alerts)
        {
            if (s == null) return;
            DateTime now = DateTime.Now;
            // интервал между замерами — по монотонным часам: перевод часов назад не должен «замораживать» инциденты
            long mono = Utils.MonoMs;
            if (_lastTickMs != 0 && mono - _lastTickMs < 900) return;
            _lastTickMs = mono;
            if (!_loaded) { lock (Gate) { if (!_loaded) Load(); } }

            int sustain = alerts != null ? Math.Max(6, Math.Min(30, alerts.Sustain)) : 10;
            DateTime from = now.AddSeconds(-sustain);
            List<RingPoint> pts = BlackBox.RingRange(from, now);
            if (pts.Count < 2) return;

            double cpuA = 0, cpuM = 0, perfA = 0, ramA = 0, ramM = 0, diskA = 0, diskM = 0, gpuA = 0, gpuM = 0, netA = 0, netM = 0;
            bool hasGpu = false;
            foreach (RingPoint p in pts)
            {
                cpuA += p.Cpu; if (p.Cpu > cpuM) cpuM = p.Cpu;
                perfA += p.CpuPerf;
                ramA += p.RamPct; if (p.RamPct > ramM) ramM = p.RamPct;
                diskA += p.DiskPct; if (p.DiskPct > diskM) diskM = p.DiskPct;
                if (p.HasGpu) hasGpu = true;
                if (p.HasGpu || p.Gpu > 0) { gpuA += p.Gpu; if (p.Gpu > gpuM) gpuM = p.Gpu; }
                double net = p.NetRx + p.NetTx;
                netA += net; if (net > netM) netM = net;
            }
            int n = pts.Count;
            cpuA /= n; perfA /= n; ramA /= n; diskA /= n; gpuA /= n; netA /= n;

            // процессы за окно и рост памяти за 10 минут
            List<PS> procs = AggProcs(from, now);
            Func<PS, double> cpuOf = delegate(PS p) { return p.N > 0 ? p.SumCpu / p.N : 0; };
            Func<PS, double> ioOf = delegate(PS p) { return p.N > 0 ? p.SumIo / p.N : 0; };
            List<PS> topCpu = TopBy(procs, cpuOf, 2, 2.0);
            List<PS> topIo = TopBy(procs, ioOf, 2, 0.5);
            List<PS> topRam = TopBy(procs, delegate(PS p) { return p.MaxRam; }, 2, 200.0);

            string pcpu = Names(topCpu, delegate(PS p) { return "(" + P(cpuOf(p)) + ")"; });
            string pio = Names(topIo, delegate(PS p) { return "(" + F1(ioOf(p)) + Lang.S(" МБ/с", " MB/s") + ")"; });
            string pram = Names(topRam, delegate(PS p) { return "(" + RamShort(p.MaxRam) + ")"; });
            _briefCpu = pcpu;
            _briefRam = pram;
            _briefDisk = pio;
            _briefGpu = "";

            // рост памяти (пересчёт по 10-минутному окну — раз в 5 секунд, не каждую секунду)
            string growth = _growthCache;
            if (mono - _lastGrowthMs >= 5000)
            {
                _lastGrowthMs = mono;
                growth = "";
                List<PS> grow = AggProcs(now.AddMinutes(-10), now);
                double bestGrow = 0; PS growP = null;
                foreach (PS p in grow)
                {
                    if (p.FirstRam < 0) continue;
                    double g = p.LastRam - p.FirstRam;
                    if (g > bestGrow) { bestGrow = g; growP = p; }
                }
                if (growP != null && bestGrow >= 300 && growP.LastRam > growP.FirstRam * 1.25)
                    growth = growP.Name + " (+" + RamShort(bestGrow) + Lang.S(" за 10 мин", " in 10 min") + ")";
                _growthCache = growth;
            }

            double limCpu = alerts != null ? alerts.CpuLimit : 90;
            double limRam = alerts != null ? alerts.RamLimit : 90;
            double limDisk = alerts != null ? alerts.DiskLimit : 90;
            double limGpu = alerts != null ? alerts.GpuLimit : 90;

            bool changed = false;

            // ЦП: строку вердикта собираем, только когда метрика у порога или инцидент уже открыт
            if (cpuA >= limCpu || _active.ContainsKey("cpu"))
            {
                string vCpu = Lang.S("ЦП занят на " + P(cpuA) + " (пик " + P(cpuM) + ")", "CPU is " + P(cpuA) + " busy (peak " + P(cpuM) + ")")
                    + (pcpu.Length > 0 ? Lang.S(" — больше всего грузит ", " — heaviest: ") + pcpu : "") + ".";
                changed |= Step("cpu", cpuA, cpuM, limCpu, vCpu, pcpu, now);
            }

            // ОЗУ
            if (ramA >= limRam || _active.ContainsKey("ram"))
            {
                string vRam = Lang.S("Память занята на " + P(ramA) + " (пик " + P(ramM) + ")", "Memory is " + P(ramA) + " used (peak " + P(ramM) + ")")
                    + (pram.Length > 0 ? Lang.S(" — больше всего держат ", " — biggest: ") + pram : "")
                    + (growth.Length > 0 ? Lang.S(", растёт ", ", growing: ") + growth : "") + ".";
                changed |= Step("ram", ramA, ramM, limRam, vRam, pram, now);
            }

            // Диск
            if (diskA >= limDisk || _active.ContainsKey("disk"))
            {
                string vDisk = Lang.S("Диск занят на " + P(diskA) + " (пик " + P(diskM) + ")", "Disk is " + P(diskA) + " busy (peak " + P(diskM) + ")")
                    + (pio.Length > 0 ? Lang.S(" — больше всего обращается ", " — busiest: ") + pio : "") + ".";
                changed |= Step("disk", diskA, diskM, limDisk, vDisk, pio, now);
            }

            // ГП
            if (hasGpu && (gpuA >= limGpu || _active.ContainsKey("gpu")))
            {
                string vGpu = Lang.S("Видеокарта загружена на " + P(gpuA) + " (пик " + P(gpuM) + ") — тяжёлая графика: игра, браузер или видео.",
                                    "GPU is " + P(gpuA) + " busy (peak " + P(gpuM) + ") — heavy graphics: a game, a browser or video.");
                changed |= Step("gpu", gpuA, gpuM, limGpu, vGpu, "", now);
            }

            // Сеть
            if (netA >= NetLimit || _active.ContainsKey("net"))
            {
                string vNet = Lang.S("Сеть загружена: " + F1(netA) + " МБ/с (пик " + F1(netM) + " МБ/с)",
                                    "Network is busy: " + F1(netA) + " MB/s (peak " + F1(netM) + " MB/s)")
                    + (pio.Length > 0 ? Lang.S(" — активнее всего по вводу-выводу ", " — most I/O activity: ") + pio : "")
                    + Lang.S(". Точный трафик по программам — «Сеть → Трафик».", ". Exact per-program traffic: Network → Traffic.");
                changed |= Step("net", netA, netM, NetLimit, vNet, pio, now);
            }

            // Троттлинг: ЦП занят, а частота низкая
            bool throttled = cpuA >= 50 && perfA > 0 && perfA < 60;
            Incident thAct;
            if (_active.TryGetValue("throttle", out thAct))
            {
                if (throttled)
                {
                    if (cpuA > thAct.Peak) thAct.Peak = cpuA;
                    string vTh = ThrottleText(cpuA, perfA);
                    if (thAct.Verdict != vTh) { thAct.Verdict = vTh; _dirty = true; }
                }
                else if (cpuA < 40 || perfA >= 65)
                {
                    thAct.Active = false;
                    thAct.End = now;
                    _active.Remove("throttle");
                    _dirty = true; changed = true; Version++;
                }
            }
            else if (throttled)
            {
                var inc = new Incident { Start = now, End = now, Active = true, Severity = 1, Kind = "throttle", Peak = cpuA, Verdict = ThrottleText(cpuA, perfA), Culprit = "" };
                _active["throttle"] = inc;
                lock (Gate)
                {
                    _recent.Add(inc);
                    if (_recent.Count > 250) _recent.RemoveRange(0, _recent.Count - 250);
                }
                _dirty = true; changed = true; Version++;
            }

            // Живой вердикт
            string live = "";
            int liveSev = 0;
            Incident bestAct = null;
            foreach (Incident inc in _active.Values)
            {
                if (bestAct == null || inc.Severity > bestAct.Severity || (inc.Severity == bestAct.Severity && inc.Peak > bestAct.Peak)) bestAct = inc;
            }
            if (bestAct != null)
            {
                live = bestAct.Verdict;
                liveSev = bestAct.Severity;
            }
            else
            {
                // наблюдение: выше порога предупреждения, но ниже порога тревоги
                double worst = 0; string watch = "";
                if (cpuA >= Prefs.WarnAt && cpuA > worst) { worst = cpuA; watch = Lang.S("ЦП " + P(cpuA) + " — выше порога предупреждения", "CPU " + P(cpuA) + " — above the warning threshold") + (pcpu.Length > 0 ? Lang.S(", грузит ", ", heaviest: ") + pcpu : "") + "."; }
                if (ramA >= Prefs.WarnAt && ramA > worst) { worst = ramA; watch = Lang.S("ОЗУ " + P(ramA) + " — выше порога предупреждения", "RAM " + P(ramA) + " — above the warning threshold") + (pram.Length > 0 ? Lang.S(", держат ", ", biggest: ") + pram : "") + (growth.Length > 0 ? Lang.S(", растёт ", ", growing: ") + growth : "") + "."; }
                if (diskA >= Prefs.WarnAt && diskA > worst) { worst = diskA; watch = Lang.S("Диск " + P(diskA) + " — выше порога предупреждения", "Disk " + P(diskA) + " — above the warning threshold") + (pio.Length > 0 ? Lang.S(", обращается ", ", busiest: ") + pio : "") + "."; }
                if (hasGpu && gpuA >= Prefs.WarnAt && gpuA > worst) { worst = gpuA; watch = Lang.S("ГП " + P(gpuA) + " — выше порога предупреждения.", "GPU " + P(gpuA) + " — above the warning threshold."); }
                if (watch.Length > 0) { live = watch; liveSev = 1; }
                else
                {
                    live = Lang.S("Сейчас всё спокойно: ЦП " + P(cpuA) + " · ОЗУ " + P(ramA) + " · диск " + P(diskA) + " · сеть " + F1(netA) + " МБ/с" + (hasGpu ? " · ГП " + P(gpuA) : ""),
                                  "All calm right now: CPU " + P(cpuA) + " · RAM " + P(ramA) + " · disk " + P(diskA) + " · net " + F1(netA) + " MB/s" + (hasGpu ? " · GPU " + P(gpuA) : ""));
                    liveSev = 0;
                }
            }
            LiveVerdict = live;
            LiveSev = liveSev;
            LiveAt = now;
            Version++;

            if (changed || (_dirty && mono - _lastSaveMs >= 15000)) Save();
        }

        static string ThrottleText(double cpuA, double perfA)
        {
            return Lang.S("ЦП занят на " + P(cpuA) + "%, но работает лишь на " + P(perfA) + " от номинала — вероятно, ограничение питания или перегрев.",
                          "CPU is " + P(cpuA) + " busy but runs at only " + P(perfA) + " of nominal — power limits or overheating are likely.");
        }

        static bool Step(string kind, double avg, double peak, double limit, string verdict, string culprit, DateTime now)
        {
            return StepRaw(kind, limit, peak, avg, avg >= limit ? (peak >= Prefs.CritAt ? 2 : 1) : 0, verdict, culprit, now, avg >= limit);
        }

        static bool StepRaw(string kind, double limit, double peak, double avg, int sev, string verdict, string culprit, DateTime now, bool over)
        {
            bool changed = false;
            Incident act;
            if (_active.TryGetValue(kind, out act))
            {
                if (over)
                {
                    if (peak > act.Peak) act.Peak = peak;
                    if (act.Verdict != verdict) { act.Verdict = verdict; _dirty = true; }
                    act.Culprit = culprit ?? "";
                }
                else if (avg < limit - Hyst)
                {
                    act.Active = false;
                    act.End = now;
                    _active.Remove(kind);
                    _dirty = true;
                    changed = true;
                    Version++;
                }
                return changed;
            }
            if (!over) return false;
            var inc = new Incident
            {
                Start = now, End = now, Active = true, Severity = sev,
                Kind = kind, Peak = peak, Verdict = verdict, Culprit = culprit ?? ""
            };
            _active[kind] = inc;
            lock (Gate)
            {
                _recent.Add(inc);
                if (_recent.Count > 250) _recent.RemoveRange(0, _recent.Count - 250);
            }
            _dirty = true;
            Version++;
            return true;
        }

        static string P(double v) { return v.ToString("0", Inv) + "%"; }
        static string F1(double v) { return v.ToString("0.0", Inv); }
    }
}
