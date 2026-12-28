// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace SysWidget
{
    /// <summary>
    /// Кто прямо сейчас активнее всего в сети: прирост байт по PID из ETW (NetEtw) за секунду,
    /// сложенный по имени процесса. Нужен для подсказки сети и заголовка сетевой панели на карточке;
    /// без запущенного сеанса ETW (не администратор или 32-битная система) молча ничего не показывает.
    /// </summary>
    public static class NetTop
    {
        static readonly object Gate = new object();
        static Dictionary<int, long[]> _prev;
        static DateTime _prevAt;
        static readonly Dictionary<int, string> _names = new Dictionary<int, string>();
        static string _name = "";
        static double _bps;
        static DateTime _at = DateTime.MinValue;

        /// <summary>Снять очередной срез счётчиков (вызывать раз в секунду из UI-таймера).</summary>
        public static void Tick()
        {
            if (!NetEtw.Running) return;
            Dictionary<int, long[]> now;
            try { now = NetEtw.Snapshot(); } catch { return; }
            DateTime t = DateTime.UtcNow;
            lock (Gate)
            {
                if (_prev != null)
                {
                    double elapsed = (t - _prevAt).TotalSeconds;
                    if (elapsed > 0.05)
                    {
                        var byName = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                        foreach (KeyValuePair<int, long[]> kv in now)
                        {
                            long[] old;
                            if (!_prev.TryGetValue(kv.Key, out old)) continue;
                            double d = (kv.Value[0] - old[0]) + (kv.Value[1] - old[1]);
                            if (d <= 0) continue;
                            string nm = NameOf(kv.Key);
                            if (nm.Length == 0) continue;
                            double b;
                            byName.TryGetValue(nm, out b);
                            byName[nm] = b + d / elapsed;
                        }
                        string best = "";
                        double bestBps = 0;
                        foreach (KeyValuePair<string, double> kv in byName)
                            if (kv.Value > bestBps) { bestBps = kv.Value; best = kv.Key; }
                        _name = best; _bps = bestBps; _at = t;
                    }
                }
                _prev = now;
                _prevAt = t;
                if (_names.Count > 4096) _names.Clear();
            }
        }

        static string NameOf(int pid)
        {
            if (pid <= 4) return "";
            string n;
            if (_names.TryGetValue(pid, out n)) return n;
            try
            {
                using (Process p = Process.GetProcessById(pid)) n = p.ProcessName + ".exe";
            }
            catch { n = ""; }
            _names[pid] = n;
            return n;
        }

        /// <summary>Самый активный процесс, если замер свежий и трафик заметен (≥ 1 КБ/с).</summary>
        public static bool GetTop(out string name, out double bytesPerSec)
        {
            lock (Gate)
            {
                name = _name; bytesPerSec = _bps;
                if (_at == DateTime.MinValue || (DateTime.UtcNow - _at).TotalSeconds > 5) return false;
                return name.Length > 0 && bytesPerSec >= 1024;
            }
        }
    }
}
