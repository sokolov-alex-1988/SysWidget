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
    /// <summary>Один час нагрузки: среднее и пик по рядам (ЦП, ОЗУ, ГП, диск, сеть + доп. метрики).</summary>
    public sealed class HourRec
    {
        public const int Series = 9;                 // 0 ЦП, 1 ОЗУ, 2 ГП, 3 диск, 4 сеть (МБ/с), 5 задержка диска (мс), 6 частота ЦП (МГц), 7 троттлинг (%), 8 страничные ошибки (/с)
        public const int LegacySeries = 5;           // первые пять рядов — старый формат loadhist.txt
        public const int CpuI = 0, RamI = 1, GpuI = 2, DiskI = 3, NetI = 4, LatencyI = 5, MhzI = 6, ThrottleI = 7, FaultsI = 8;
        public DateTime Start;                       // начало часа, местное время
        public int N;                                // сколько замеров вошло
        public double[] Avg = new double[Series];
        public double[] Max = new double[Series];
        public bool Partial;                         // текущий, ещё не законченный час
    }

    /// <summary>
    /// Недельная и месячная история нагрузки: по каждому часу среднее и пик ЦП, ОЗУ, ГП, диска и сети, 30 суток в loadhist.txt.
    /// Короткие истории (секунды, минуты) живут в History и хранят только сутки; здесь — «что тормозило вчера». Часы, когда виджет
    /// не работал, в файле отсутствуют. Запись раз в 10 минут и при смене часа.
    /// </summary>
    public static class LoadArchive
    {
        const int KeepHours = 24 * 30;
        static readonly object Gate = new object();
        static List<HourRec> _done;                  // законченные часы, старые первыми
        static HourRec _cur;
        static double[] _sum = new double[HourRec.Series];
        static int[] _nSeries = new int[HourRec.Series];
        static DateTime _saved = DateTime.MinValue;
        static bool _loadFailed;                     // файл не прочитался — не перезаписываем его пустым

        static string FilePath { get { return AppPaths.File_("loadhist.txt"); } }

        static DateTime HourOf(DateTime t) { return new DateTime(t.Year, t.Month, t.Day, t.Hour, 0, 0, t.Kind); }

        static double ParseCell(string s, ref bool ok)
        {
            if (s == "-") return double.NaN;
            double v;
            if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) { ok = false; return 0; }
            return v;
        }

        static string FmtCell(int i, double v)
        {
            if (double.IsNaN(v)) return "-";
            if (i == HourRec.MhzI || i == HourRec.FaultsI) return v.ToString("0", CultureInfo.InvariantCulture);
            return v.ToString("0.0", CultureInfo.InvariantCulture);
        }

        static void EnsureLoaded()
        {
            if (_done != null) return;
            _done = new List<HourRec>();
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    string[] f = line.Split('\t');
                    if (f.Length < 2 + 2 * HourRec.LegacySeries) continue;
                    long t; int n;
                    if (!long.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out t)) continue;
                    if (!int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) continue;
                    var r = new HourRec { Start = new DateTime(t), N = n };
                    bool ok = true;
                    for (int i = 0; i < HourRec.Series && ok; i++)
                    {
                        if (2 + i * 2 + 1 >= f.Length) { r.Avg[i] = double.NaN; r.Max[i] = double.NaN; continue; }   // старый файл без доп. метрик
                        r.Avg[i] = ParseCell(f[2 + i * 2], ref ok);
                        r.Max[i] = ParseCell(f[3 + i * 2], ref ok);
                    }
                    if (ok) _done.Add(r);
                }
            }
            catch (Exception ex) { _loadFailed = true; ErrorLog.Write("load archive read", ex); }
        }

        static double AvgCoreMhz(SysStats s)
        {
            if (s.CpuMHz > 0) return s.CpuMHz;
            if (s.CoreMHz == null || s.CoreMHz.Length == 0) return -1;
            double m = 0;
            foreach (double x in s.CoreMHz) m += x;
            m /= s.CoreMHz.Length;
            return m > 0 ? m : -1;
        }

        /// <summary>Добавить замер (раз в секунду из Widget).</summary>
        public static void Add(SysStats s)
        {
            try
            {
                lock (Gate)
                {
                    EnsureLoaded();
                    DateTime now = DateTime.Now;
                    DateTime hour = HourOf(now);
                    if (_cur != null && _cur.Start != hour) FlushHour();
                    if (_cur == null)
                    {
                        _cur = new HourRec { Start = hour };
                        for (int i = 0; i < HourRec.Series; i++) { _cur.Avg[i] = double.NaN; _cur.Max[i] = double.NaN; }
                        _sum = new double[HourRec.Series];
                        _nSeries = new int[HourRec.Series];
                    }
                    double throttle = s.CpuPerf > 0 ? Math.Max(0, 100 - s.CpuPerf) : -1;
                    double[] v = { s.Cpu, s.RamPct, s.HasGpu ? s.Gpu : 0, s.DiskPct, s.NetRxMBs + s.NetTxMBs,
                                   s.DiskLatencyMs, AvgCoreMhz(s), throttle, s.PageFaults };
                    for (int i = 0; i < v.Length; i++)
                    {
                        if (v[i] < 0 || double.IsNaN(v[i])) continue;
                        _sum[i] += v[i];
                        _nSeries[i]++;
                        if (double.IsNaN(_cur.Max[i]) || v[i] > _cur.Max[i]) _cur.Max[i] = v[i];
                    }
                    _cur.N++;
                    if ((now - _saved).TotalMinutes >= 10) { Persist(); }
                }
            }
            catch (Exception ex) { ErrorLog.Write("load archive add", ex); }
        }

        static void FlushHour()
        {
            if (_cur == null) return;
            if (_cur.N >= 30)                       // меньше получаса данных за час не сохраняем: среднее было бы случайным
            {
                for (int i = 0; i < HourRec.Series; i++) _cur.Avg[i] = _nSeries[i] > 0 ? _sum[i] / _nSeries[i] : double.NaN;
                _done.Add(_cur);
                while (_done.Count > KeepHours) _done.RemoveAt(0);
            }
            _cur = null;
            Persist();
        }

        /// <summary>Записать файл (вызывать под замком); текущий час при записи не включается — он дописывается в конце.</summary>
        static void Persist()
        {
            if (_loadFailed) { ErrorLog.Write("load archive save", "пропущено: прежний файл не прочитался, перезапись затёрла бы историю"); return; }
            try
            {
                var sb = new StringBuilder();
                foreach (HourRec r in _done)
                {
                    sb.Append(r.Start.Ticks.ToString(CultureInfo.InvariantCulture)).Append('\t').Append(r.N.ToString(CultureInfo.InvariantCulture));
                    for (int i = 0; i < HourRec.Series; i++)
                        sb.Append('\t').Append(FmtCell(i, r.Avg[i])).Append('\t').Append(FmtCell(i, r.Max[i]));
                    sb.Append('\n');
                }
                AtomicFile.WriteAllText(FilePath, sb.ToString());
                _saved = DateTime.Now;
            }
            catch (Exception ex) { ErrorLog.Write("load archive save", ex); }
        }

        /// <summary>Записать накопленное сейчас (при выходе): текущий час сохраняется, если в нём достаточно замеров.</summary>
        public static void Flush()
        {
            lock (Gate) { if (_done != null) FlushHour(); }
        }

        /// <summary>Часы нагрузки, новые первыми; текущий час — с пометкой Partial.</summary>
        public static List<HourRec> Hours()
        {
            lock (Gate)
            {
                EnsureLoaded();
                var res = new List<HourRec>();
                if (_cur != null && _cur.N > 0)
                {
                    var c = new HourRec { Start = _cur.Start, N = _cur.N, Partial = true };
                    for (int i = 0; i < HourRec.Series; i++)
                    {
                        c.Avg[i] = _nSeries[i] > 0 ? _sum[i] / _nSeries[i] : double.NaN;
                        c.Max[i] = _cur.Max[i];
                    }
                    res.Add(c);
                }
                for (int i = _done.Count - 1; i >= 0; i--) res.Add(_done[i]);
                return res;
            }
        }

        /// <summary>Сутки: среднее по часам (с весом числа замеров) и пик за день. Новые первыми.</summary>
        public static List<HourRec> Days()
        {
            var days = new SortedDictionary<DateTime, HourRec>();
            var sums = new Dictionary<DateTime, double[]>();
            var cnts = new Dictionary<DateTime, int[]>();
            foreach (HourRec h in Hours())
            {
                DateTime d = h.Start.Date;
                HourRec r;
                if (!days.TryGetValue(d, out r))
                {
                    r = new HourRec { Start = d };
                    for (int i = 0; i < HourRec.Series; i++) { r.Avg[i] = double.NaN; r.Max[i] = double.NaN; }
                    days[d] = r; sums[d] = new double[HourRec.Series]; cnts[d] = new int[HourRec.Series];
                }
                for (int i = 0; i < HourRec.Series; i++)
                {
                    if (!double.IsNaN(h.Avg[i])) { sums[d][i] += h.Avg[i] * h.N; cnts[d][i] += h.N; }
                    if (!double.IsNaN(h.Max[i]) && (double.IsNaN(r.Max[i]) || h.Max[i] > r.Max[i])) r.Max[i] = h.Max[i];
                }
                r.N += h.N;
                if (h.Partial) r.Partial = true;
            }
            var res = new List<HourRec>();
            foreach (KeyValuePair<DateTime, HourRec> kv in days)
            {
                for (int i = 0; i < HourRec.Series; i++)
                    kv.Value.Avg[i] = cnts[kv.Key][i] > 0 ? sums[kv.Key][i] / cnts[kv.Key][i] : double.NaN;
                res.Add(kv.Value);
            }
            res.Reverse();
            return res;
        }
    }

    /// <summary>Прогноз по одному диску.</summary>
    public sealed class DiskForecast
    {
        public string Drive = "";
        public long Total, Free;
        public double SlopePerDay = double.NaN;      // байт в сутки: меньше нуля — место убывает; NaN — мало данных
        public double SpanDays;                      // за сколько суток есть данные
        public double DaysLeft = double.NaN;         // через сколько суток кончится; +∞ — не убывает; NaN — мало данных
    }

    /// <summary>
    /// Свободное место по дискам: каждые 30 минут запоминается, по линии тренда за последние две недели считается, на сколько
    /// суток хватит места. Хранится в diskhist.txt: «время (тики UTC), диск, свободно, всего», 120 суток. Если места хватит меньше чем
    /// на 30 суток, раз в трое суток приходит тревога.
    /// </summary>
    public static class DiskHistory
    {
        sealed class Pt { public long T; public long Free, Total; }
        static readonly object Gate = new object();
        static Dictionary<string, List<Pt>> _data;
        static readonly Dictionary<string, DateTime> LastAlert = new Dictionary<string, DateTime>();

        static string FilePath { get { return AppPaths.File_("diskhist.txt"); } }

        static void EnsureLoaded()
        {
            if (_data != null) return;
            _data = new Dictionary<string, List<Pt>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(FilePath)) return;
                long cutoff = DateTime.UtcNow.AddDays(-120).Ticks;
                int dropped = 0;
                var kept = new StringBuilder();
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    string[] f = line.Split('\t');
                    long t, fr, tot;
                    if (f.Length < 4 || !long.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out t)) continue;
                    if (t < cutoff) { dropped++; continue; }
                    kept.Append(line).Append('\n');
                    if (!long.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out fr) || !long.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out tot)) continue;
                    List<Pt> l;
                    if (!_data.TryGetValue(f[1], out l)) { l = new List<Pt>(); _data[f[1]] = l; }
                    l.Add(new Pt { T = t, Free = fr, Total = tot });
                }
                if (dropped > 0) AtomicFile.WriteAllText(FilePath, kept.ToString());       // файл не растёт дольше 120 суток
            }
            catch (Exception ex) { ErrorLog.Write("disk history read", ex); }
        }

        /// <summary>Записать текущее свободное место всех фиксированных дисков.</summary>
        public static void Sample()
        {
            try
            {
                lock (Gate)
                {
                    EnsureLoaded();
                    long now = DateTime.UtcNow.Ticks;
                    var sb = new StringBuilder();
                    foreach (DriveInfo d in DriveInfo.GetDrives())
                    {
                        try
                        {
                            if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                            string name = d.Name.TrimEnd('\\');
                            long free = d.AvailableFreeSpace, total = d.TotalSize;
                            List<Pt> l;
                            if (!_data.TryGetValue(name, out l)) { l = new List<Pt>(); _data[name] = l; }
                            l.Add(new Pt { T = now, Free = free, Total = total });
                            sb.Append(now.ToString(CultureInfo.InvariantCulture)).Append('\t').Append(name).Append('\t')
                              .Append(free.ToString(CultureInfo.InvariantCulture)).Append('\t').Append(total.ToString(CultureInfo.InvariantCulture)).Append('\n');
                        }
                        catch { }
                    }
                    if (sb.Length > 0) File.AppendAllText(FilePath, sb.ToString(), Encoding.UTF8);
                }
            }
            catch (Exception ex) { ErrorLog.Write("disk history sample", ex); }
        }

        /// <summary>Прогноз по каждому диску (линейный тренд за последние 14 суток).</summary>
        public static List<DiskForecast> Forecasts()
        {
            var res = new List<DiskForecast>();
            lock (Gate)
            {
                EnsureLoaded();
                long from = DateTime.UtcNow.AddDays(-14).Ticks;
                foreach (KeyValuePair<string, List<Pt>> kv in _data)
                {
                    if (kv.Value.Count == 0) continue;
                    var f = new DiskForecast { Drive = kv.Key };
                    Pt last = kv.Value[kv.Value.Count - 1];
                    f.Total = last.Total; f.Free = last.Free;
                    var pts = new List<Pt>();
                    foreach (Pt p in kv.Value) if (p.T >= from) pts.Add(p);
                    if (pts.Count >= 4)
                    {
                        double span = (pts[pts.Count - 1].T - pts[0].T) / (double)TimeSpan.TicksPerDay;
                        f.SpanDays = span;
                        if (span >= 1.0)
                        {
                            // метод наименьших квадратов: x — сутки от первой точки, y — свободно, байт
                            double n = pts.Count, sx = 0, sy = 0, sxx = 0, sxy = 0;
                            long t0 = pts[0].T;
                            foreach (Pt p in pts)
                            {
                                double x = (p.T - t0) / (double)TimeSpan.TicksPerDay, y = p.Free;
                                sx += x; sy += y; sxx += x * x; sxy += x * y;
                            }
                            double den = n * sxx - sx * sx;
                            if (Math.Abs(den) > 1e-9)
                            {
                                f.SlopePerDay = (n * sxy - sx * sy) / den;
                                f.DaysLeft = f.SlopePerDay < -1024.0 * 1024 ? f.Free / -f.SlopePerDay : double.PositiveInfinity;
                            }
                        }
                    }
                    res.Add(f);
                }
            }
            res.Sort(delegate(DiskForecast a, DiskForecast b) { return string.Compare(a.Drive, b.Drive, StringComparison.OrdinalIgnoreCase); });
            return res;
        }

        /// <summary>Тревоги по прогнозу: места хватит меньше чем на 30 суток. Не чаще раза в трое суток на диск.</summary>
        public static List<string> Alerts()
        {
            var msgs = new List<string>();
            foreach (DiskForecast f in Forecasts())
            {
                if (double.IsNaN(f.DaysLeft) || double.IsInfinity(f.DaysLeft) || f.DaysLeft >= 30) continue;
                DateTime prev;
                if (LastAlert.TryGetValue(f.Drive, out prev) && (DateTime.Now - prev).TotalDays < 3) continue;
                LastAlert[f.Drive] = DateTime.Now;
                msgs.Add(Lang.S("Диск ", "Drive ") + f.Drive + Lang.S(": места хватит примерно на ", ": space will last about ") + Math.Max(1, (int)Math.Round(f.DaysLeft))
                    + Lang.S(" дн. (убывает ", " days (shrinking by ") + (-f.SlopePerDay / 1073741824.0).ToString("0.0", CultureInfo.CurrentCulture) + Lang.S(" ГБ в сутки)", " GB per day)"));
            }
            return msgs;
        }
    }
}
