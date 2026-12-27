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
    /// Тревоги про открытые порты: раз в 15 секунд проверяет TCP-сокеты в состоянии «слушает»
    /// на всех интерфейсах, кроме loopback, и сообщает о новых портах или новых программах на порту.
    /// Известные пары «порт + программа» хранятся в ports-known.txt — после перезапуска повторов нет.
    /// При первом запуске текущие порты запоминаются как норма, без тревог. UDP не отслеживается:
    /// у него нет состояния «слушает», а эфемерные порты дали бы много шума.
    /// </summary>
    public static class PortWatch
    {
        const int IntervalSec = 15;
        static DateTime _last = DateTime.MinValue;
        static HashSet<string> _known;
        static readonly object Gate = new object();

        static string FilePath { get { return AppPaths.File_("ports-known.txt"); } }

        static void Load()
        {
            _known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (string l in File.ReadAllLines(FilePath, Encoding.UTF8))
                    if (l.Trim().Length > 0) _known.Add(l.Trim());
            }
            catch (Exception ex) { ErrorLog.Write("ports load", ex); }
        }

        static void Save()
        {
            try
            {
                var l = new List<string>(_known);
                l.Sort(StringComparer.OrdinalIgnoreCase);
                AtomicFile.WriteAllText(FilePath, string.Join("\n", l.ToArray()) + "\n");
            }
            catch (Exception ex) { ErrorLog.Write("ports save", ex); }
        }

        static bool Exposed(string addr)
        {
            if (string.IsNullOrEmpty(addr)) return false;
            return addr != "127.0.0.1" && addr != "::1" && !addr.StartsWith("127.", StringComparison.Ordinal);
        }

        static string ProcName(NetRow r)
        {
            return string.IsNullOrEmpty(r.Name) ? "PID " + r.Pid.ToString(CultureInfo.InvariantCulture) : r.Name;
        }

        static string Key(NetRow r)
        {
            return r.LocalPort.ToString(CultureInfo.InvariantCulture) + "|" + ProcName(r).ToLowerInvariant();
        }

        /// <summary>Проверить порты (не чаще раза в 15 секунд); вернуть сообщения о новых открытых портах.</summary>
        public static List<string> Tick(DateTime now)
        {
            var msgs = new List<string>();
            lock (Gate)
            {
                if ((now - _last).TotalSeconds < IntervalSec) return msgs;
                if (_known == null) Load();
                List<NetRow> rows;
                try { rows = NetTable.Read(); } catch (Exception ex) { ErrorLog.Write("ports read", ex); return msgs; }
                bool baseline = !File.Exists(FilePath);
                _last = now;

                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var added = new List<string>();
                foreach (NetRow r in rows)
                {
                    if (r.Proto != "TCP" || r.State != 2 || !Exposed(r.LocalAddr)) continue;
                    string key = Key(r);
                    if (!seen.Add(key) || _known.Contains(key)) continue;
                    added.Add(key);
                    if (baseline) continue;
                    bool portKnown = false;
                    foreach (string k in _known)
                        if (k.StartsWith(r.LocalPort.ToString(CultureInfo.InvariantCulture) + "|", StringComparison.Ordinal)) { portKnown = true; break; }
                    msgs.Add(portKnown
                        ? Lang.S("Порт TCP ", "Port TCP ") + r.LocalPort + Lang.S(" теперь слушает: ", " is now listened by: ") + ProcName(r)
                        : Lang.S("Открыт новый порт: TCP ", "New listening port: TCP ") + r.LocalPort + " — " + ProcName(r)
                          + (r.LocalAddr == "0.0.0.0" || r.LocalAddr == "::" ? "" : " (" + r.LocalAddr + ")"));
                }
                if (baseline)
                {
                    foreach (NetRow r in rows)
                        if (r.Proto == "TCP" && r.State == 2 && Exposed(r.LocalAddr)) _known.Add(Key(r));
                    Save();
                }
                else if (added.Count > 0)
                {
                    foreach (string k in added) _known.Add(k);
                    Save();
                }
            }
            return msgs;
        }
    }
}
