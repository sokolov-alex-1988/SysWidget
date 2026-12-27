// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace SysWidget
{
    /// <summary>Точка фонового кольца «Чёрного ящика»: метрики одного замера.</summary>
    public sealed class RingPoint
    {
        public DateTime At;
        public double Cpu, CpuPerf, MHz, RamPct, CommitPct, DiskPct, DiskMBs, NetRx, NetTx, Gpu;
        public bool HasGpu;
    }

    /// <summary>Процесс в снимке фонового кольца.</summary>
    public sealed class ProcPoint
    {
        public string Name = "";
        public double Cpu, RamMb, IoMBs;
        public int Count;
    }

    /// <summary>Снимок топ-процессов (раз в несколько секунд).</summary>
    public sealed class ProcSnap
    {
        public DateTime At;
        public bool Valid;         // загрузка ЦП и ввод-вывод осмысленны со второго замера
        public ProcPoint[] Top = new ProcPoint[0];
        public HashSet<string> Names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // все имена процессов на этот момент (без .exe)
    }

    /// <summary>
    /// «Чёрный ящик»: запись нагрузки в момент, когда ПК тормозит. Всегда работает кольцо последних 15 минут
    /// (метрики каждого замера и раз в 3 секунды — топ-процессы по ЦП, памяти и диску) без записи на диск.
    /// Отчёт можно снять в любой момент за последнюю минуту (Ctrl+Alt+B) или записать 60 секунд вперёд кнопкой.
    /// По окончании строится короткий отчёт: что именно мешало и кто виноват.
    /// Ничего не меняется в системе и не требуются права администратора. Отчёт сохраняется текстом в папку данных (последние 10).
    /// </summary>
    public static class BlackBox
    {
        public const int Seconds = 60;
        public const int RingSeconds = 900;      // кольцо последних 15 минут
        public const int RecentSeconds = 60;     // отчёт по горячей клавише — за последнюю минуту
        const int ProcEverySec = 3;
        const int RingProcEverySec = 5;          // снимок процессов в фоновом кольце — раз в 5 секунд
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly object Lock = new object();

        sealed class Agg
        {
            public string Name = "";
            public int Count;
            public int Seen;                      // сколько осмысленных замеров процесс попал в выборку
            public double SumCpu, MaxCpu, SumIo, MaxIo, RamFirst = -1, RamLast, RamMax;
        }

        public static bool Running;
        public static int Elapsed;
        public static DateTime StartedAt;
        /// <summary>Готовый отчёт последней записи (строки таблицы «Чёрный ящик»); null — записи ещё не было.</summary>
        public static List<PcRow> Report;
        public static string ReportPath = "";
        public static string Summary = "";
        /// <summary>Номер записи: окно сравнивает его с показанным и перерисовывает таблицу, когда пришёл новый отчёт.</summary>
        public static int Version;

        static readonly List<double[]> Sec = new List<double[]>();      // по секунде: ЦП, производительность ЦП, МГц, ОЗУ %, подтверждённая %, диск %, диск МБ/с, сеть МБ/с, ГП %
        static Dictionary<string, Agg> _procs = new Dictionary<string, Agg>(StringComparer.OrdinalIgnoreCase);
        static ProcessSampler _sampler;
        static int _busy;
        static int _validProcSamples;
        static bool _hasGpu;

        // --- фоновое кольцо (ведётся всегда) ---
        static readonly List<RingPoint> _ring = new List<RingPoint>();
        static readonly List<ProcSnap> _snaps = new List<ProcSnap>();
        static FastProcSampler _ringFast;
        static ProcessSampler _ringSampler;
        static int _ringBusy;
        static DateTime _lastRingProcUtc = DateTime.MinValue;
        static SysStats _lastFed;

        public static void Start()
        {
            lock (Lock)
            {
                if (Running) return;
                Sec.Clear();
                _procs = new Dictionary<string, Agg>(StringComparer.OrdinalIgnoreCase);
                _validProcSamples = 0;
                _hasGpu = false;
                _sampler = new ProcessSampler();
                Elapsed = 0;
                StartedAt = DateTime.Now;
                Running = true;
            }
            QueueProcSample();      // первый замер нужен для базы: ЦП процессов считается со второго
        }

        /// <summary>Остановить запись; если секунд уже достаточно (больше 10), отчёт всё равно строится.</summary>
        public static void Stop()
        {
            bool build;
            lock (Lock)
            {
                if (!Running) return;
                Running = false;
                build = Sec.Count >= 10;
            }
            if (build) Finish();
        }

        /// <summary>Вызывается при каждом новом замере (раз в UpdateMs). Всегда пишет в кольцо; при записи вперёд — ещё и в отчёт.</summary>
        public static void Feed(SysStats s)
        {
            if (s == null) return;
            if (ReferenceEquals(s, _lastFed)) return;      // один и тот же замер дважды (Update вызвали повторно)
            _lastFed = s;

            double mhz = 0;
            if (s.CoreMHz != null && s.CoreMHz.Length > 0) { foreach (double m in s.CoreMHz) mhz += m; mhz /= s.CoreMHz.Length; }
            double commit = s.CommitLimitGB > 0 ? s.CommitUsedGB / s.CommitLimitGB * 100.0 : 0;

            var rp = new RingPoint
            {
                At = DateTime.Now, Cpu = s.Cpu, CpuPerf = s.CpuPerf, MHz = mhz,
                RamPct = s.RamPct, CommitPct = commit, DiskPct = s.DiskPct,
                DiskMBs = s.DiskReadMBs + s.DiskWriteMBs,
                NetRx = s.NetRxMBs, NetTx = s.NetTxMBs,
                Gpu = s.Gpu, HasGpu = s.HasGpu
            };
            lock (Lock)
            {
                _ring.Add(rp);
                DateTime cut = rp.At.AddSeconds(-RingSeconds);
                int over = 0;
                while (over < _ring.Count && _ring[over].At < cut) over++;
                if (over > 0) _ring.RemoveRange(0, over);
                if (_ring.Count > 40000) _ring.RemoveRange(0, _ring.Count - 40000);      // страховка от перевода часов
            }
            if ((DateTime.UtcNow - _lastRingProcUtc).TotalMilliseconds >= RingProcEverySec * 1000) QueueRingProcs();

            if (!Running) return;
            bool done = false;
            lock (Lock)
            {
                if (s.HasGpu) _hasGpu = true;
                Sec.Add(new[] { s.Cpu, s.CpuPerf, mhz, s.RamPct, commit, s.DiskPct, s.DiskReadMBs + s.DiskWriteMBs, s.NetRxMBs + s.NetTxMBs, s.Gpu });
                Elapsed = Sec.Count;
                if (Elapsed >= Seconds) { Running = false; done = true; }
            }
            if (!done && Elapsed % ProcEverySec == 0) QueueProcSample();
            if (done) Finish();
        }

        static void QueueProcSample()
        {
            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return;
            ProcessSampler sm = _sampler;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    ProcessInfo[] res = sm.Sample();
                    bool valid = sm.Samples >= 2;
                    lock (Lock)
                    {
                        if (!ReferenceEquals(sm, _sampler)) return;
                        if (valid) _validProcSamples++;
                        foreach (ProcessInfo p in res)
                        {
                            Agg a;
                            if (!_procs.TryGetValue(p.Name, out a)) { a = new Agg { Name = p.Name }; _procs[p.Name] = a; }
                            a.Count = Math.Max(a.Count, p.Count);
                            if (a.RamFirst < 0) a.RamFirst = p.RamMb;
                            a.RamLast = p.RamMb;
                            a.RamMax = Math.Max(a.RamMax, p.RamMb);
                            if (valid)
                            {
                                double io = p.ReadMBs + p.WriteMBs;
                                a.Seen++;
                                a.SumCpu += p.Cpu; a.MaxCpu = Math.Max(a.MaxCpu, p.Cpu);
                                a.SumIo += io; a.MaxIo = Math.Max(a.MaxIo, io);
                            }
                        }
                    }
                }
                catch (Exception ex) { ErrorLog.Write("blackbox sample", ex); }
                finally { Interlocked.Exchange(ref _busy, 0); }
            });
        }

        // ------------------------------------------------------------ фоновое кольцо

        static void QueueRingProcs()
        {
            if (Interlocked.CompareExchange(ref _ringBusy, 1, 0) != 0) return;
            _lastRingProcUtc = DateTime.UtcNow;
            FastProcSampler fast = null;
            ProcessSampler sm = null;
            if (FastProcSampler.Supported)
            {
                fast = _ringFast;
                if (fast == null) { fast = new FastProcSampler(); _ringFast = fast; }
            }
            else
            {
                sm = _ringSampler;
                if (sm == null) { sm = new ProcessSampler(); sm.Light = true; _ringSampler = sm; }
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    ProcessInfo[] res; bool valid;
                    if (fast != null) { res = fast.Sample(); valid = fast.Samples >= 2; }
                    else { res = sm.Sample(); valid = sm.Samples >= 2; }
                    var snap = new ProcSnap { At = DateTime.Now, Valid = valid, Top = PickTop(res, valid) };
                    if (res != null)
                    {
                        foreach (ProcessInfo p in res)
                        {
                            string nm = p == null ? null : p.Name;
                            if (string.IsNullOrEmpty(nm)) continue;
                            if (nm.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) nm = nm.Substring(0, nm.Length - 4);
                            snap.Names.Add(nm);
                        }
                    }
                    lock (Lock)
                    {
                        _snaps.Add(snap);
                        DateTime cut = snap.At.AddSeconds(-RingSeconds);
                        int over = 0;
                        while (over < _snaps.Count && _snaps[over].At < cut) over++;
                        if (over > 0) _snaps.RemoveRange(0, over);
                        if (_snaps.Count > 2000) _snaps.RemoveRange(0, _snaps.Count - 2000);
                    }
                    try { MinuteArchive.OnSnap(snap); } catch (Exception ex) { ErrorLog.Write("minute snap", ex); }
                }
                catch (Exception ex) { ErrorLog.Write("blackbox ring sample", ex); }
                finally { Interlocked.Exchange(ref _ringBusy, 0); }
            });
        }

        static ProcPoint[] PickTop(ProcessInfo[] res, bool valid)
        {
            var list = new List<ProcPoint>();
            if (res != null)
            {
                for (int i = 0; i < res.Length; i++)
                {
                    ProcessInfo p = res[i];
                    if (string.IsNullOrEmpty(p.Name) || string.Equals(p.Name, "Idle", StringComparison.OrdinalIgnoreCase)) continue;
                    list.Add(new ProcPoint
                    {
                        Name = p.Name,
                        Cpu = valid ? p.Cpu : 0,
                        RamMb = p.RamMb,
                        IoMBs = valid ? p.ReadMBs + p.WriteMBs : 0,
                        Count = p.Count
                    });
                }
            }
            var chosen = new Dictionary<string, ProcPoint>(StringComparer.OrdinalIgnoreCase);
            AddTop(chosen, list, delegate(ProcPoint a, ProcPoint b) { return b.Cpu.CompareTo(a.Cpu); }, 4,
                delegate(ProcPoint p) { return p.Cpu > 0.2; });
            AddTop(chosen, list, delegate(ProcPoint a, ProcPoint b) { return b.RamMb.CompareTo(a.RamMb); }, 4,
                delegate(ProcPoint p) { return p.RamMb > 20; });
            AddTop(chosen, list, delegate(ProcPoint a, ProcPoint b) { return b.IoMBs.CompareTo(a.IoMBs); }, 3,
                delegate(ProcPoint p) { return p.IoMBs > 0.05; });
            return new List<ProcPoint>(chosen.Values).ToArray();
        }

        static void AddTop(Dictionary<string, ProcPoint> chosen, List<ProcPoint> list, Comparison<ProcPoint> cmp, int n, Func<ProcPoint, bool> min)
        {
            if (list.Count == 0) return;
            var copy = new List<ProcPoint>(list);
            copy.Sort(cmp);
            int added = 0;
            for (int i = 0; i < copy.Count && added < n; i++)
            {
                if (!min(copy[i])) break;
                if (chosen.ContainsKey(copy[i].Name)) continue;
                chosen[copy[i].Name] = copy[i];
                added++;
            }
        }

        /// <summary>Последний снимок процессов из кольца (или null).</summary>
        public static ProcSnap LastProcSnap()
        {
            lock (Lock) { return _snaps.Count > 0 ? _snaps[_snaps.Count - 1] : null; }
        }

        /// <summary>Точки кольца за отрезок [from, to] (для поминутного архива и разбора).</summary>
        public static List<RingPoint> RingRange(DateTime from, DateTime to)
        {
            var res = new List<RingPoint>();
            lock (Lock)
            {
                foreach (RingPoint p in _ring) if (p.At >= from && p.At <= to) res.Add(p);
            }
            return res;
        }

        /// <summary>Снимки процессов за отрезок [from, to].</summary>
        public static List<ProcSnap> SnapsRange(DateTime from, DateTime to)
        {
            var res = new List<ProcSnap>();
            lock (Lock)
            {
                foreach (ProcSnap s in _snaps) if (s.At >= from && s.At <= to) res.Add(s);
            }
            return res;
        }

        /// <summary>Сколько секунд покрыто кольцом сейчас (0 — данных ещё нет).</summary>
        public static int RingSpanSec
        {
            get
            {
                lock (Lock)
                {
                    if (_ring.Count < 2) return 0;
                    return (int)Math.Round((_ring[_ring.Count - 1].At - _ring[0].At).TotalSeconds);
                }
            }
        }

        /// <summary>
        /// Снять отчёт за последнюю минуту по данным фонового кольца (горячая клавиша Ctrl+Alt+B).
        /// Возвращает итоговую строку или null, если данных ещё нет.
        /// </summary>
        public static string CaptureRecent()
        {
            return CaptureRecent(RecentSeconds, DateTime.Now);
        }

        /// <summary>Отчёт за отрезок [end - seconds, end] по фоновому кольцу.</summary>
        public static string CaptureRecent(int seconds, DateTime end)
        {
            try
            {
                DateTime start = end.AddSeconds(-seconds);
                List<RingPoint> pts = RingRange(start, end);
                List<ProcSnap> snaps = SnapsRange(start, end);
                if (pts.Count == 0) return null;

                var secList = new List<double[]>(pts.Count);
                bool hasGpu = false;
                foreach (RingPoint p in pts)
                {
                    if (p.HasGpu) hasGpu = true;
                    secList.Add(new[] { p.Cpu, p.CpuPerf, p.MHz, p.RamPct, p.CommitPct, p.DiskPct, p.DiskMBs, p.NetRx + p.NetTx, p.Gpu });
                }

                var procs = new Dictionary<string, Agg>(StringComparer.OrdinalIgnoreCase);
                int valid = 0;
                foreach (ProcSnap sn in snaps)
                {
                    if (!sn.Valid || sn.Top == null || sn.Top.Length == 0) continue;
                    valid++;
                    foreach (ProcPoint pp in sn.Top)
                    {
                        Agg a;
                        if (!procs.TryGetValue(pp.Name, out a)) { a = new Agg { Name = pp.Name }; procs[pp.Name] = a; }
                        a.Seen++;
                        a.Count = Math.Max(a.Count, pp.Count);
                        if (a.RamFirst < 0) a.RamFirst = pp.RamMb;
                        a.RamLast = pp.RamMb;
                        a.RamMax = Math.Max(a.RamMax, pp.RamMb);
                        a.SumCpu += pp.Cpu; a.MaxCpu = Math.Max(a.MaxCpu, pp.Cpu);
                        a.SumIo += pp.IoMBs; a.MaxIo = Math.Max(a.MaxIo, pp.IoMBs);
                    }
                }

                var rows = new List<PcRow>();
                BuildReport(rows, secList, procs, valid, hasGpu);
                DateTime startedAt = end.AddSeconds(-secList.Count);
                string path = Save(rows, startedAt, secList.Count, end);
                lock (Lock)
                {
                    Report = rows;
                    ReportPath = path;
                    StartedAt = startedAt;
                    Version++;
                }
                return Summary;
            }
            catch (Exception ex) { ErrorLog.Write("blackbox capture", ex); return null; }
        }

        // ------------------------------------------------------------ разбор

        static double Avg(List<double[]> sec, int col) { double s = 0; foreach (double[] r in sec) s += r[col]; return sec.Count > 0 ? s / sec.Count : 0; }
        static double Max(List<double[]> sec, int col) { double m = 0; foreach (double[] r in sec) if (r[col] > m) m = r[col]; return m; }
        static string P(double v) { return v.ToString("0", Inv) + "%"; }
        static string F1(double v) { return v.ToString("0.0", Inv); }

        static int Sev(double v)
        {
            return v >= Prefs.CritAt ? 2 : v >= Prefs.WarnAt ? 1 : 0;
        }

        static string KindText(int sev)
        {
            return sev == 2 ? Lang.S("Проблема", "Problem") : sev == 1 ? Lang.S("Внимание", "Attention") : sev == 0 ? Lang.S("В порядке", "OK") : Lang.S("Сведения", "Info");
        }

        static void Finish()
        {
            try
            {
                var rows = new List<PcRow>();
                DateTime started;
                int seconds;
                lock (Lock)
                {
                    started = StartedAt;
                    seconds = Sec.Count;
                    BuildReport(rows, Sec, _procs, _validProcSamples, _hasGpu);
                }
                string path = Save(rows, started, seconds, started);
                lock (Lock)
                {
                    Report = rows;
                    ReportPath = path;
                    Version++;
                }
            }
            catch (Exception ex) { ErrorLog.Write("blackbox finish", ex); }
        }

        static PcRow Row(List<PcRow> rows, int sev, string module, string name, string detail, string hint)
        {
            var r = new PcRow { Severity = sev, Kind = KindText(sev), Module = module, Name = name, Detail = detail, Hint = hint, Count = rows.Count };
            rows.Add(r);
            return r;
        }

        static List<Agg> Top(Dictionary<string, Agg> procs, Func<Agg, double> key, double min, int n)
        {
            var l = new List<Agg>();
            foreach (Agg a in procs.Values) if (key(a) >= min) l.Add(a);
            l.Sort(delegate(Agg x, Agg y) { return key(y).CompareTo(key(x)); });
            if (l.Count > n) l.RemoveRange(n, l.Count - n);
            return l;
        }

        static string Names(List<Agg> l, Func<Agg, string> fmt)
        {
            var p = new List<string>();
            foreach (Agg a in l) p.Add(a.Name + " — " + fmt(a));
            return string.Join(", ", p.ToArray());
        }

        static void BuildReport(List<PcRow> rows, List<double[]> sec, Dictionary<string, Agg> procs, int validProcSamples, bool hasGpu)
        {
            int n = Math.Max(1, sec.Count);
            double cpuA = Avg(sec, 0), cpuM = Max(sec, 0), perfA = Avg(sec, 1), mhzA = Avg(sec, 2);
            double ramA = Avg(sec, 3), ramM = Max(sec, 3), comM = Max(sec, 4);
            double dskA = Avg(sec, 5), dskM = Max(sec, 5), dskMb = Max(sec, 6), dskMbA = Avg(sec, 6);
            double netA = Avg(sec, 7), netM = Max(sec, 7), gpuA = Avg(sec, 8), gpuM = Max(sec, 8);

            Func<Agg, double> cpuOf = delegate(Agg a) { return a.SumCpu / Math.Max(1, a.Seen); };
            Func<Agg, double> ioOf = delegate(Agg a) { return a.SumIo / Math.Max(1, a.Seen); };
            Func<Agg, double> growOf = delegate(Agg a) { return a.RamFirst < 0 ? 0 : a.RamLast - a.RamFirst; };
            List<Agg> topCpu = Top(procs, cpuOf, 3.0, 3);
            List<Agg> topIo = Top(procs, ioOf, 1.0, 3);
            List<Agg> topGrow = Top(procs, growOf, 150.0, 2);
            List<Agg> topRam = Top(procs, delegate(Agg a) { return a.RamMax; }, 300.0, 3);

            // главная причина: метрика, дальше всего ушедшая за порог «внимание»
            double warn = Math.Max(1, Prefs.WarnAt);
            double rCpu = cpuA / warn, rRam = ramA / warn, rDsk = dskA / warn, rNet = netA / 30.0, rGpu = hasGpu ? gpuA / warn : 0;
            double best = Math.Max(Math.Max(rCpu, rRam), Math.Max(Math.Max(rDsk, rNet), rGpu));
            bool throttled = cpuA >= 50 && perfA > 0 && perfA < 60;
            string main, mainHint;
            int mainSev;
            if (best < 1 && !throttled)
            {
                bool spike = cpuM >= Prefs.CritAt || dskM >= Prefs.CritAt || ramM >= Prefs.CritAt;
                mainSev = spike ? 1 : 0;
                main = spike
                    ? Lang.S("Постоянной перегрузки не было, но были короткие пики (ЦП до " + P(cpuM) + ", диск до " + P(dskM) + "). Они бывают, например, при запуске программ или проверке антивируса.",
                             "No constant overload, but there were short peaks (CPU up to " + P(cpuM) + ", disk up to " + P(dskM) + "). They happen when programs start or an antivirus scans.")
                    : Lang.S("За эти секунды серьёзной нагрузки не было. Если тормоза бывают не всегда, нажмите Ctrl+Alt+B прямо в момент торможения или запишите ещё раз.",
                             "There was no serious load during these seconds. If the slowdown comes and goes, press Ctrl+Alt+B right when it happens or record again.");
                mainHint = Lang.S("«Чёрный ящик» полезен, когда отчёт снимается во время тормозов.", "The black box is most useful when the report is taken during a slowdown.");
            }
            else if (throttled && best < 1)
            {
                mainSev = 1;
                main = Lang.S("Процессор был занят на " + P(cpuA) + ", но работал лишь на " + P(perfA) + " от номинальной производительности: вероятно, его сдерживают питание или перегрев.",
                              "The CPU was " + P(cpuA) + " busy but ran at only " + P(perfA) + " of its nominal performance: power limits or overheating are likely.");
                mainHint = Lang.S("Включите план питания «Высокая производительность» (карточка «Состояние ПК»), очистите вентиляцию, подключите зарядку.", "Switch to a high-performance power plan (“PC health” card), clean the vents, plug in the charger.");
            }
            else if (best == rCpu)
            {
                mainSev = Sev(cpuA);
                main = Lang.S("Больше всего мешал процессор: в среднем " + P(cpuA) + ", пик " + P(cpuM) + ".", "The CPU was the main problem: " + P(cpuA) + " on average, peak " + P(cpuM) + ".")
                       + (topCpu.Count > 0 ? Lang.S(" Грузили: ", " Heaviest: ") + Names(topCpu, delegate(Agg a) { return P(cpuOf(a)); }) + "." : "");
                mainHint = topCpu.Count > 0
                    ? Lang.S("Закройте или перезапустите «" + topCpu[0].Name + "»; если он нужен — понизьте приоритет в «Процессы» (правило «навсегда»).", "Close or restart “" + topCpu[0].Name + "”; if you need it, lower its priority in Processes (an “always” rule).")
                    : Lang.S("Нагрузка распределена между многими процессами: проверьте автозагрузку и «Медленный запуск».", "The load is spread across many processes: check startup items and Slow startup.");
            }
            else if (best == rRam)
            {
                mainSev = Sev(Math.Max(ramA, comM));
                main = Lang.S("Больше всего мешала память: занято в среднем " + P(ramA) + ", пик " + P(ramM) + ".", "Memory was the main problem: " + P(ramA) + " used on average, peak " + P(ramM) + ".")
                       + (topRam.Count > 0 ? Lang.S(" Больше всего держат: ", " Biggest: ") + Names(topRam, delegate(Agg a) { return RamText(a.RamMax); }) + "." : "")
                       + (topGrow.Count > 0 ? Lang.S(" Растёт: ", " Growing: ") + Names(topGrow, delegate(Agg a) { return "+" + RamText(growOf(a)); }) + "." : "");
                mainHint = Lang.S("Закройте лишнее или перезапустите растущую программу; «Освободить память» на значке сбросит простаивающие.", "Close what you do not need or restart the growing program; “Free memory” on the tray icon trims idle ones.");
            }
            else if (best == rDsk)
            {
                mainSev = Sev(dskA);
                main = Lang.S("Больше всего мешал диск: занят в среднем на " + P(dskA) + ", пик " + P(dskM) + ", до " + F1(dskMb) + " МБ/с.", "The disk was the main problem: " + P(dskA) + " busy on average, peak " + P(dskM) + ", up to " + F1(dskMb) + " MB/s.")
                       + (topIo.Count > 0 ? Lang.S(" Обращались к диску: ", " Disk users: ") + Names(topIo, delegate(Agg a) { return F1(ioOf(a)) + " " + Lang.S("МБ/с", "MB/s"); }) + "." : "");
                mainHint = Lang.S("Дождитесь окончания фоновой работы или закройте программу-виновника; проверьте «Здоровье дисков» и свободное место.", "Wait for the background work to end or close the culprit; check Disk health and free space.");
            }
            else if (best == rGpu)
            {
                mainSev = Sev(gpuA);
                main = Lang.S("Больше всего мешала видеокарта: в среднем " + P(gpuA) + ", пик " + P(gpuM) + ".", "The GPU was the main problem: " + P(gpuA) + " on average, peak " + P(gpuM) + ".");
                mainHint = Lang.S("Закройте тяжёлые окна, игры и видео; проверьте «Процессы» → столбцы ГП.", "Close heavy windows, games and video; check Processes → the GPU columns.");
            }
            else
            {
                mainSev = 1;
                main = Lang.S("Сеть была сильно загружена: в среднем " + F1(netA) + " МБ/с, пик " + F1(netM) + " МБ/с.", "The network was very busy: " + F1(netA) + " MB/s on average, peak " + F1(netM) + " MB/s.");
                mainHint = Lang.S("Откройте «Сеть → Соединения»: кто сейчас передаёт данные.", "Open Network → Connections to see who is transferring data.");
            }
            Summary = main;
            Row(rows, mainSev, Lang.S("Итог", "Result"), Lang.S("Что мешало за " + sec.Count + " с", "What got in the way in " + sec.Count + " s"), main, mainHint);

            Row(rows, Sev(cpuA), Lang.S("ЦП", "CPU"), Lang.S("Загрузка процессора", "CPU load"),
                Lang.S("среднее " + P(cpuA) + ", пик " + P(cpuM), "average " + P(cpuA) + ", peak " + P(cpuM)) + (topCpu.Count > 0 ? "  ·  " + Names(topCpu, delegate(Agg a) { return P(cpuOf(a)); }) : ""), "");
            if (mhzA > 0 || perfA > 0)
                Row(rows, throttled ? 1 : 3, Lang.S("ЦП", "CPU"), Lang.S("Частота и производительность", "Clock and performance"),
                    (mhzA > 0 ? Lang.S("средняя частота ", "average clock ") + F1(mhzA / 1000.0) + " " + Lang.S("ГГц", "GHz") + "; " : "") + Lang.S("производительность ", "performance ") + P(perfA) + Lang.S(" от номинала", " of nominal"),
                    throttled ? Lang.S("Процессор нагружен, а частота низкая: это признак ограничения питанием или перегрева.", "The CPU is busy but the clock is low: a sign of power limits or overheating.") : "");
            Row(rows, Sev(Math.Max(ramA, comM)), Lang.S("ОЗУ", "RAM"), Lang.S("Оперативная память", "Memory"),
                Lang.S("занято в среднем " + P(ramA) + ", пик " + P(ramM) + "; с файлом подкачки до " + P(comM), "used " + P(ramA) + " on average, peak " + P(ramM) + "; with the page file up to " + P(comM))
                + (topRam.Count > 0 ? "  ·  " + Names(topRam, delegate(Agg a) { return RamText(a.RamMax); }) : ""), "");
            Row(rows, Sev(dskA), Lang.S("Диск", "Disk"), Lang.S("Занятость диска", "Disk activity"),
                Lang.S("занят в среднем " + P(dskA) + ", пик " + P(dskM) + "; скорость в среднем " + F1(dskMbA) + ", до " + F1(dskMb) + " МБ/с", "busy " + P(dskA) + " on average, peak " + P(dskM) + "; speed " + F1(dskMbA) + " on average, up to " + F1(dskMb) + " MB/s")
                + (topIo.Count > 0 ? "  ·  " + Names(topIo, delegate(Agg a) { return F1(ioOf(a)) + " " + Lang.S("МБ/с", "MB/s"); }) : ""), "");
            Row(rows, netA >= 30 ? 1 : 0, Lang.S("Сеть", "Network"), Lang.S("Сетевой трафик", "Network traffic"),
                Lang.S("в среднем " + F1(netA) + " МБ/с, пик " + F1(netM) + " МБ/с", "average " + F1(netA) + " MB/s, peak " + F1(netM) + " MB/s"), "");
            if (hasGpu)
                Row(rows, Sev(gpuA), Lang.S("ГП", "GPU"), Lang.S("Видеокарта", "Graphics"), Lang.S("в среднем " + P(gpuA) + ", пик " + P(gpuM), "average " + P(gpuA) + ", peak " + P(gpuM)), "");
            Row(rows, 3, Lang.S("Нагрев", "Heat"), Lang.S("Температура", "Temperature"),
                Lang.S("Windows без драйвера температуру процессора не отдаёт. Косвенный признак перегрева — низкая частота при высокой загрузке (строка выше).",
                       "Windows does not expose CPU temperature without a driver. An indirect sign of overheating is a low clock under high load (the row above)."), "");

            foreach (Agg a in Top(procs, delegate(Agg x) { return cpuOf(x) + ioOf(x) * 2; }, 2.0, 6))
            {
                string d = Lang.S("ЦП ср " + P(cpuOf(a)) + ", пик " + P(a.MaxCpu) + "; ОЗУ пик " + RamText(a.RamMax), "CPU avg " + P(cpuOf(a)) + ", peak " + P(a.MaxCpu) + "; RAM peak " + RamText(a.RamMax))
                         + (growOf(a) >= 150 ? " (+" + RamText(growOf(a)) + ")" : "")
                         + (ioOf(a) >= 0.5 ? Lang.S("; диск ср " + F1(ioOf(a)) + " МБ/с", "; disk avg " + F1(ioOf(a)) + " MB/s") : "");
                Row(rows, cpuOf(a) >= 20 || ioOf(a) >= 5 ? 1 : 3, Lang.S("Программа", "Program"), a.Name + (a.Count > 1 ? " ×" + a.Count : ""), d,
                    cpuOf(a) >= 15 ? Lang.S("Откройте «Процессы» и найдите её по имени.", "Open Processes and find it by name.") : "");
            }
        }

        static string RamText(double mb)
        {
            return mb >= 1024 ? F1(mb / 1024.0) + " " + Lang.S("ГБ", "GB") : mb.ToString("0", Inv) + " " + Lang.S("МБ", "MB");
        }

        static string Save(List<PcRow> rows, DateTime startedAt, int seconds, DateTime stamp)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("SysWidget — " + Lang.S("чёрный ящик", "black box"));
                sb.AppendLine(Lang.S("Запись: ", "Recorded: ") + startedAt.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.CurrentCulture) + ", " + seconds + " " + Lang.S("с", "s"));
                sb.AppendLine();
                foreach (PcRow r in rows)
                {
                    sb.AppendLine("[" + r.Kind + "] " + r.Module + " — " + r.Name);
                    sb.AppendLine("    " + r.Detail);
                    if (r.Hint.Length > 0) sb.AppendLine("    > " + r.Hint);
                }
                string dir = AppPaths.DataDir;
                string path = Path.Combine(dir, "blackbox-" + stamp.ToString("yyyyMMdd-HHmmss", Inv) + ".txt");
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
                // храним последние 10 отчётов
                string[] old = Directory.GetFiles(dir, "blackbox-*.txt");
                Array.Sort(old, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < old.Length - 10; i++) { try { File.Delete(old[i]); } catch { } }
                return path;
            }
            catch (Exception ex) { ErrorLog.Write("blackbox save", ex); return ""; }
        }
    }
}
