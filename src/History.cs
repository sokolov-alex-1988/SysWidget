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
    /// <summary>
    /// Замеры нагрузки. Короткая история — кольцо по секундам (15 минут): из него берутся
    /// графики плашек и окна мониторинга за 2 и 15 минут. Длинная — кольцо по минутам
    /// (двое суток — чтобы работало «Сравнить со вчера»): каждая минута хранится как среднее
    /// и пик, сохраняется в history.txt в папке данных, поэтому после перезапуска виджета
    /// графики за час и сутки не пустые.
    /// Минуты, когда виджет не работал, остаются пустыми (NaN) — график рвётся, а не врёт.
    /// </summary>
    public sealed class History
    {
        public const int Capacity = 7200;
        public const int LongMinutes = 2880;

        // ключи рядов
        public const int Cpu = 0;
        public const int Ram = 1;
        public const int Gpu = 2;
        public const int Net = 3;          // приём + передача, МБ/с
        public const int DiskAll = 4;      // сводка по всем дискам
        public const int NetRx = 5;        // приём, МБ/с (зеркальный график сети в теме «Консоль»)
        public const int NetTx = 6;        // передача, МБ/с
        public const int Mhz = 7;          // средняя частота процессора, МГц (для «Хронографа»)

        /// <summary>Ряд конкретного физического диска по его номеру в системе.</summary>
        public static int DiskKey(int index) { return 10 + index; }

        /// <summary>Общий экземпляр виджета: из него «Хронограф» берёт поминутные сводки (одно хранилище вместо двух).</summary>
        public static History Shared;

        static readonly object Gate = new object();

        readonly Dictionary<int, double[]> _buf = new Dictionary<int, double[]>();
        int _head, _count;

        // --- длинная история: по минутам ---
        sealed class Acc { public double Sum, Max; public int N; }
        readonly Dictionary<int, Acc> _acc = new Dictionary<int, Acc>();      // накопление текущей минуты
        readonly Dictionary<int, float[]> _lAvg = new Dictionary<int, float[]>();
        readonly Dictionary<int, float[]> _lMax = new Dictionary<int, float[]>();
        readonly long[] _stamp = new long[LongMinutes];   // какая абсолютная минута лежит в ячейке (0 — пусто)
        readonly int[] _lN = new int[LongMinutes];        // число замеров в минуте
        readonly ChronoProc[][] _lTop = new ChronoProc[LongMinutes][];      // топ-процессы минуты
        long _curMin;                                     // абсолютная минута (UTC), которую сейчас накапливаем
        int _curN;                                        // замеров в текущей минуте
        readonly Dictionary<string, ProcAcc> _curProcs = new Dictionary<string, ProcAcc>(StringComparer.OrdinalIgnoreCase);

        sealed class ProcAcc
        {
            public string Name = "";
            public int Seen, Count;
            public double CpuSum, RamMax, IoSum;
        }

        public History() { Shared = this; }

        public int Count { get { return _count; } }

        static long NowMinute() { return DateTime.UtcNow.Ticks / TimeSpan.TicksPerMinute; }

        double[] Buf(int key)
        {
            double[] b;
            if (!_buf.TryGetValue(key, out b))
            {
                b = new double[Capacity];     // раньше диска не было — нули
                _buf[key] = b;
            }
            return b;
        }

        float[] LongBuf(Dictionary<int, float[]> map, int key)
        {
            float[] b;
            if (!map.TryGetValue(key, out b))
            {
                b = new float[LongMinutes];
                for (int i = 0; i < b.Length; i++) b[i] = float.NaN;
                map[key] = b;
            }
            return b;
        }

        void Put(int key, double v)
        {
            Buf(key)[_head] = v;
            Acc a;
            if (!_acc.TryGetValue(key, out a)) { a = new Acc(); _acc[key] = a; }
            a.Sum += v;
            if (v > a.Max) a.Max = v;
            a.N++;
        }

        public void Add(SysStats s)
        {
            long m = NowMinute();
            if (_curMin == 0) _curMin = m;
            else if (m != _curMin) { FlushMinute(); _curMin = m; }
            _curN++;

            Put(Cpu, s.Cpu);
            Put(Ram, s.RamPct);
            Put(Gpu, s.HasGpu ? s.Gpu : 0);
            Put(Net, s.NetRxMBs + s.NetTxMBs);
            Put(DiskAll, s.DiskPct);
            Put(NetRx, s.NetRxMBs);
            Put(NetTx, s.NetTxMBs);
            double mhz = 0;
            if (s.CoreMHz != null && s.CoreMHz.Length > 0) { foreach (double x in s.CoreMHz) mhz += x; mhz /= s.CoreMHz.Length; }
            Put(Mhz, mhz);

            // диски, которых в этом замере нет (отключили), пишем нулём,
            // чтобы в кольце не осталось чужих значений; в длинную историю они не идут
            var seen = new HashSet<int>();
            for (int i = 0; i < s.Disks.Count; i++)
            {
                int key = DiskKey(s.Disks[i].Index);
                seen.Add(key);
                Put(key, s.Disks[i].Pct);
            }
            foreach (KeyValuePair<int, double[]> kv in _buf)
                if (kv.Key >= 10 && !seen.Contains(kv.Key)) kv.Value[_head] = 0;

            _head = (_head + 1) % Capacity;
            if (_count < Capacity) _count++;
        }

        /// <summary>Законченную минуту — в длинное кольцо (среднее и пик по каждому ряду, топ-процессы).</summary>
        void FlushMinute()
        {
            if (_curMin == 0 || _acc.Count == 0) { _acc.Clear(); _curN = 0; lock (Gate) { _curProcs.Clear(); } return; }
            int idx = (int)(_curMin % LongMinutes);
            foreach (float[] b in _lAvg.Values) b[idx] = float.NaN;
            foreach (float[] b in _lMax.Values) b[idx] = float.NaN;
            foreach (KeyValuePair<int, Acc> kv in _acc)
            {
                if (kv.Value.N == 0) continue;
                LongBuf(_lAvg, kv.Key)[idx] = (float)(kv.Value.Sum / kv.Value.N);
                LongBuf(_lMax, kv.Key)[idx] = (float)kv.Value.Max;
            }
            _stamp[idx] = _curMin;
            _lN[idx] = _curN;
            _curN = 0;
            lock (Gate)
            {
                _lTop[idx] = PickTop(_curProcs);
                _curProcs.Clear();
            }
            _acc.Clear();
        }

        /// <summary>Топ-процессы из фонового кольца «Чёрного ящика»: копятся в текущей минуте (фоновый поток).</summary>
        public void AddSnap(ProcSnap s)
        {
            if (s == null || !s.Valid || s.Top == null || s.Top.Length == 0) return;
            lock (Gate)
            {
                if (_curMin == 0 || s.At.ToUniversalTime().Ticks / TimeSpan.TicksPerMinute != _curMin) return;
                foreach (ProcPoint pp in s.Top)
                {
                    ProcAcc a;
                    if (!_curProcs.TryGetValue(pp.Name, out a)) { a = new ProcAcc { Name = pp.Name }; _curProcs[pp.Name] = a; }
                    a.Seen++;
                    a.CpuSum += pp.Cpu;
                    if (pp.RamMb > a.RamMax) a.RamMax = pp.RamMb;
                    a.IoSum += pp.IoMBs;
                    if (pp.Count > a.Count) a.Count = pp.Count;
                }
            }
        }

        static ChronoProc[] PickTop(Dictionary<string, ProcAcc> src)
        {
            if (src == null || src.Count == 0) return new ChronoProc[0];
            var all = new List<ProcAcc>(src.Values);
            var chosen = new Dictionary<string, ChronoProc>(StringComparer.OrdinalIgnoreCase);
            PickTopBy(chosen, all, delegate(ProcAcc a) { return a.Seen > 0 ? a.CpuSum / a.Seen : 0; }, delegate(ProcAcc a) { return a.Seen > 0 && a.CpuSum / a.Seen > 0.3; }, 4);
            PickTopBy(chosen, all, delegate(ProcAcc a) { return a.RamMax; }, delegate(ProcAcc a) { return a.RamMax > 30; }, 4);
            PickTopBy(chosen, all, delegate(ProcAcc a) { return a.Seen > 0 ? a.IoSum / a.Seen : 0; }, delegate(ProcAcc a) { return a.Seen > 0 && a.IoSum / a.Seen > 0.05; }, 3);
            return new List<ChronoProc>(chosen.Values).ToArray();
        }

        static void PickTopBy(Dictionary<string, ChronoProc> chosen, List<ProcAcc> all, Func<ProcAcc, double> key, Func<ProcAcc, bool> min, int n)
        {
            var copy = new List<ProcAcc>(all);
            copy.Sort(delegate(ProcAcc x, ProcAcc y) { return key(y).CompareTo(key(x)); });
            int added = 0;
            for (int i = 0; i < copy.Count && added < n; i++)
            {
                if (!min(copy[i])) break;
                ProcAcc a = copy[i];
                if (chosen.ContainsKey(a.Name)) continue;
                chosen[a.Name] = new ChronoProc
                {
                    Name = a.Name,
                    Cpu = a.Seen > 0 ? a.CpuSum / a.Seen : 0,
                    RamMb = a.RamMax,
                    IoMBs = a.Seen > 0 ? a.IoSum / a.Seen : 0,
                    Count = a.Count
                };
                added++;
            }
        }

        ChronoMinute BuildChrono(long mm, int idx, bool live)
        {
            var cm = new ChronoMinute { Start = new DateTime(mm * TimeSpan.TicksPerMinute, DateTimeKind.Utc).ToLocalTime() };
            if (live)
            {
                cm.Samples = _curN;
                if (_acc.Count > 0)
                {
                    Acc a;
                    if (_acc.TryGetValue(Cpu, out a)) { cm.CpuAvg = a.N > 0 ? a.Sum / a.N : 0; cm.CpuMax = a.Max; }
                    if (_acc.TryGetValue(Ram, out a)) { cm.RamAvg = a.N > 0 ? a.Sum / a.N : 0; cm.RamMax = a.Max; }
                    if (_acc.TryGetValue(Gpu, out a)) { cm.GpuAvg = a.N > 0 ? a.Sum / a.N : 0; cm.GpuMax = a.Max; }
                    if (_acc.TryGetValue(DiskAll, out a)) { cm.DiskAvg = a.N > 0 ? a.Sum / a.N : 0; cm.DiskMax = a.Max; }
                    if (_acc.TryGetValue(Net, out a)) { cm.NetAvg = a.N > 0 ? a.Sum / a.N : 0; cm.NetMax = a.Max; }
                    if (_acc.TryGetValue(Mhz, out a)) cm.Mhz = a.N > 0 ? a.Sum / a.N : 0;
                }
                lock (Gate) { cm.Top = PickTop(_curProcs); }
                return cm;
            }
            cm.Samples = _lN[idx];
            cm.CpuAvg = LAvg(Cpu, idx); cm.CpuMax = LMax(Cpu, idx);
            cm.RamAvg = LAvg(Ram, idx); cm.RamMax = LMax(Ram, idx);
            cm.GpuAvg = LAvg(Gpu, idx); cm.GpuMax = LMax(Gpu, idx);
            cm.DiskAvg = LAvg(DiskAll, idx); cm.DiskMax = LMax(DiskAll, idx);
            cm.NetAvg = LAvg(Net, idx); cm.NetMax = LMax(Net, idx);
            cm.Mhz = LAvg(Mhz, idx);
            ChronoProc[] top;
            lock (Gate) { top = _lTop[idx]; }
            cm.Top = top ?? new ChronoProc[0];
            return cm;
        }

        double LAvg(int key, int idx)
        {
            float[] b;
            return _lAvg.TryGetValue(key, out b) && !float.IsNaN(b[idx]) ? b[idx] : 0;
        }

        double LMax(int key, int idx)
        {
            float[] b;
            if (!_lMax.TryGetValue(key, out b) || float.IsNaN(b[idx])) return LAvg(key, idx);
            return b[idx];
        }

        /// <summary>Поминутные сводки для «Хронографа» и сводок: законченные минуты и текущая, по возрастанию времени.</summary>
        public List<ChronoMinute> ChronoMinutes()
        {
            var res = new List<ChronoMinute>();
            long now = Math.Max(_curMin, NowMinute());
            for (long mm = now - (LongMinutes - 1); mm < now; mm++)
            {
                if (mm <= 0) continue;
                int idx = (int)(mm % LongMinutes);
                if (_stamp[idx] != mm) continue;
                res.Add(BuildChrono(mm, idx, false));
            }
            if (_curMin > 0 && _curN > 0) res.Add(BuildChrono(_curMin, (int)(_curMin % LongMinutes), true));
            return res;
        }

        /// <summary>Сводка за конкретную минуту (локальное время); null — данных нет.</summary>
        public ChronoMinute ChronoMinuteAt(DateTime t)
        {
            long mm = t.ToUniversalTime().Ticks / TimeSpan.TicksPerMinute;
            if (_curMin > 0 && mm == _curMin && _curN > 0) return BuildChrono(_curMin, (int)(_curMin % LongMinutes), true);
            int idx = (int)(mm % LongMinutes);
            if (mm > 0 && _stamp[idx] == mm && _lAvg.Count > 0)
            {
                float[] cpu;
                if (_lAvg.TryGetValue(Cpu, out cpu) && !float.IsNaN(cpu[idx])) return BuildChrono(mm, idx, false);
            }
            return null;
        }

        /// <summary>Последние n замеров ряда, от старого к новому.</summary>
        public double[] Series(int key, int n)
        {
            int take = Math.Min(n, _count);
            var res = new double[take];
            double[] b;
            if (!_buf.TryGetValue(key, out b)) return res;
            for (int i = 0; i < take; i++)
                res[i] = b[(_head - take + i + Capacity * 2) % Capacity];
            return res;
        }

        /// <summary>
        /// Последние minutes минут ряда, от старой к новой: среднее по минуте и пик.
        /// Минуты без данных — NaN. Последняя точка — текущая, ещё не законченная минута.
        /// </summary>
        public double[] LongSeries(int key, int minutes, out double[] peaks)
        {
            int n = Math.Max(1, Math.Min(minutes, LongMinutes));
            var avg = new double[n];
            peaks = new double[n];
            long now = Math.Max(_curMin, NowMinute());
            float[] a, p;
            _lAvg.TryGetValue(key, out a);
            _lMax.TryGetValue(key, out p);
            Acc cur;
            bool hasCur = _acc.TryGetValue(key, out cur) && cur.N > 0;
            for (int i = 0; i < n; i++)
            {
                long mm = now - (n - 1 - i);
                avg[i] = double.NaN;
                peaks[i] = double.NaN;
                if (mm == _curMin && hasCur)
                {
                    avg[i] = cur.Sum / cur.N;
                    peaks[i] = cur.Max;
                }
                else if (mm > 0 && a != null)
                {
                    int idx = (int)(mm % LongMinutes);
                    if (_stamp[idx] == mm && !float.IsNaN(a[idx]))
                    {
                        avg[i] = a[idx];
                        peaks[i] = p != null && !float.IsNaN(p[idx]) ? p[idx] : a[idx];
                    }
                }
            }
            return avg;
        }

        // ------------------------------------------------------------ файл

        static string Num(double v)
        {
            if (double.IsNaN(v)) return "-";
            if (v < 0) return "-" + Num(-v);
            double x = Math.Round(v, 2, MidpointRounding.AwayFromZero);
            long ip = (long)Math.Floor(x);
            int frac = (int)Math.Round((x - ip) * 100.0);
            if (frac >= 100) { ip++; frac = 0; }
            string head = ip.ToString(CultureInfo.InvariantCulture);
            if (frac == 0) return head;
            if (frac % 10 == 0) return head + "." + (frac / 10).ToString(CultureInfo.InvariantCulture);
            return head + "." + (frac < 10 ? "0" : "") + frac.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Собрать текст истории; вызывать на UI-потоке — читает рабочие массивы.</summary>
        public string Serialize()
        {
            long now = Math.Max(_curMin, NowMinute());
            long first = now - (LongMinutes - 1);
            var sb = new StringBuilder(600000);
            sb.Append("SWH1\n");
            string firstName = first.ToString(CultureInfo.InvariantCulture);
            foreach (KeyValuePair<int, float[]> kv in _lAvg)
            {
                float[] p;
                _lMax.TryGetValue(kv.Key, out p);
                var avg = new StringBuilder(LongMinutes * 5);
                var mx = new StringBuilder(LongMinutes * 4);
                int have = 0;
                for (int i = 0; i < LongMinutes; i++)
                {
                    long mm = first + i;
                    int idx = (int)(mm % LongMinutes);
                    bool ok = mm > 0 && _stamp[idx] == mm && !float.IsNaN(kv.Value[idx]);
                    if (i > 0) { avg.Append(','); mx.Append(','); }
                    if (ok)
                    {
                        have++;
                        avg.Append(Num(kv.Value[idx]));
                        mx.Append(Num(p != null ? p[idx] : kv.Value[idx]));
                    }
                    else { avg.Append('-'); mx.Append('-'); }
                }
                if (have == 0) continue;
                sb.Append("K|").Append(kv.Key.ToString(CultureInfo.InvariantCulture)).Append('|')
                  .Append(firstName).Append('|')
                  .Append(avg).Append('|').Append(mx).Append('\n');
            }
            // та же история: число замеров и топ-процессы каждой минуты (для «Хронографа»)
            for (int i = 0; i < LongMinutes; i++)
            {
                long mm = first + i;
                int idx = (int)(mm % LongMinutes);
                if (mm <= 0 || _stamp[idx] != mm) continue;
                string mms = mm.ToString(CultureInfo.InvariantCulture);
                sb.Append("T|").Append(mms).Append('|').Append(_lN[idx].ToString(CultureInfo.InvariantCulture)).Append('\n');
                ChronoProc[] top;
                lock (Gate) { top = _lTop[idx]; }
                if (top == null) continue;
                foreach (ChronoProc p in top)
                    sb.Append("P|").Append(mms).Append('|')
                      .Append((p.Name ?? "").Replace('|', ' ')).Append('|')
                      .Append(Num(p.Cpu)).Append('|')
                      .Append(Num(p.RamMb)).Append('|')
                      .Append(Num(p.IoMBs)).Append('|')
                      .Append(p.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>Прочитать сохранённую историю; всё старше двух суток и испорченное отбрасывается.</summary>
        public void Load(string path)
        {
            if (!File.Exists(path)) return;
            string[] lines = File.ReadAllLines(path);
            if (lines.Length == 0 || lines[0].Trim() != "SWH1") return;
            long now = NowMinute();
            long oldest = now - (LongMinutes - 1);
            var loadedTop = new Dictionary<long, List<ChronoProc>>();
            for (int li = 1; li < lines.Length; li++)
            {
                string[] f = lines[li].Split('|');
                if (f.Length == 3 && f[0] == "T")
                {
                    long mm; int n;
                    if (!long.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out mm)) continue;
                    if (!int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) continue;
                    if (mm < oldest || mm > now) continue;
                    int idx = (int)(mm % LongMinutes);
                    if (_stamp[idx] == mm) _lN[idx] = n;
                    continue;
                }
                if (f.Length >= 7 && f[0] == "P")
                {
                    long mm;
                    if (!long.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out mm)) continue;
                    if (mm < oldest || mm > now) continue;
                    double cpu, ram, io; int cnt;
                    if (!double.TryParse(f[3], NumberStyles.Float, CultureInfo.InvariantCulture, out cpu)) cpu = 0;
                    if (!double.TryParse(f[4], NumberStyles.Float, CultureInfo.InvariantCulture, out ram)) ram = 0;
                    if (!double.TryParse(f[5], NumberStyles.Float, CultureInfo.InvariantCulture, out io)) io = 0;
                    if (!int.TryParse(f[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out cnt)) cnt = 0;
                    List<ChronoProc> list;
                    if (!loadedTop.TryGetValue(mm, out list)) { list = new List<ChronoProc>(); loadedTop[mm] = list; }
                    list.Add(new ChronoProc { Name = f[2], Cpu = cpu, RamMb = ram, IoMBs = io, Count = cnt });
                    continue;
                }
                if (f.Length != 5 || f[0] != "K") continue;
                int key;
                long first;
                if (!int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out key)) continue;
                if (!long.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out first)) continue;
                string[] av = f[3].Split(',');
                string[] mx = f[4].Split(',');
                if (av.Length != mx.Length) continue;
                float[] a = LongBuf(_lAvg, key), p = LongBuf(_lMax, key);
                for (int i = 0; i < av.Length; i++)
                {
                    long mm = first + i;
                    if (mm < oldest || mm > now || av[i] == "-") continue;
                    float va, vm;
                    if (!float.TryParse(av[i], NumberStyles.Float, CultureInfo.InvariantCulture, out va)) continue;
                    if (!float.TryParse(mx[i], NumberStyles.Float, CultureInfo.InvariantCulture, out vm)) vm = va;
                    int idx = (int)(mm % LongMinutes);
                    if (_stamp[idx] != mm)
                    {
                        // ячейка занята другой минутой — освобождаем её у всех рядов
                        foreach (float[] b in _lAvg.Values) b[idx] = float.NaN;
                        foreach (float[] b in _lMax.Values) b[idx] = float.NaN;
                        _lN[idx] = 0;
                        lock (Gate) { _lTop[idx] = null; }
                        _stamp[idx] = mm;
                    }
                    a[idx] = va;
                    p[idx] = vm;
                }
            }
            foreach (KeyValuePair<long, List<ChronoProc>> kv in loadedTop)
            {
                int idx = (int)(kv.Key % LongMinutes);
                if (_stamp[idx] == kv.Key) lock (Gate) { _lTop[idx] = kv.Value.ToArray(); }
            }
            SeedShort();
        }

        /// <summary>
        /// После перезапуска заполняет секундное кольцо (графики за 2 и 15 минут) сохранёнными минутами: каждая минута —
        /// 60 точек её среднего значения. Только если виджет не работал не дольше двух минут — иначе график показал бы
        /// старую картину как свежую. Последняя сохранённая минута — законченная; недописанная при выходе теряется.
        /// </summary>
        void SeedShort()
        {
            if (_count > 0) return;
            long now = NowMinute(), last = 0;
            for (int i = 0; i < LongMinutes; i++)
                if (_stamp[i] > last && _stamp[i] <= now) last = _stamp[i];
            if (last == 0 || now - last > 2) return;
            var mins = new List<long>();
            int perMin = Math.Max(1, (int)Math.Round(60000.0 / Math.Max(100, Prefs.UpdateMs)));
            for (long mm = last; mins.Count < Capacity / perMin && _stamp[(int)(mm % LongMinutes)] == mm; mm--) mins.Insert(0, mm);
            if (mins.Count == 0) return;
            foreach (KeyValuePair<int, float[]> kv in _lAvg)
            {
                double[] b = Buf(kv.Key);
                int pos = 0;
                foreach (long mm in mins)
                {
                    float v = kv.Value[(int)(mm % LongMinutes)];
                    for (int k = 0; k < perMin; k++) b[pos++] = float.IsNaN(v) ? 0 : v;
                }
            }
            _count = mins.Count * perMin;
            _head = _count % Capacity;
        }

        public static double Max(double[] v)
        {
            double m = 0;
            for (int i = 0; i < v.Length; i++) if (!double.IsNaN(v[i]) && v[i] > m) m = v[i];
            return m;
        }

        public static double Avg(double[] v)
        {
            double s = 0;
            int n = 0;
            for (int i = 0; i < v.Length; i++) if (!double.IsNaN(v[i])) { s += v[i]; n++; }
            return n == 0 ? 0 : s / n;
        }

        /// <summary>Сколько точек ряда не пустые.</summary>
        public static int Valid(double[] v)
        {
            int n = 0;
            for (int i = 0; i < v.Length; i++) if (!double.IsNaN(v[i])) n++;
            return n;
        }
    }
}
