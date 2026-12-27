// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Management;
using System.Threading;

namespace SysWidget
{
    /// <summary>Состояние накопителя по данным SMART (читается только с правами администратора).</summary>
    public sealed class DiskReliability
    {
        public int Index;
        public int TempC = -1;          // −1 — диск не отдаёт
        public int TempMaxC = -1;
        public int WearPct = -1;        // израсходованный ресурс SSD, %; −1 — неизвестно
        public long Hours = -1;         // наработка, часов
        public long ReadErrors = -1, WriteErrors = -1;
    }

    /// <summary>
    /// Температура, износ и наработка накопителей из MSFT_StorageReliabilityCounter (WMI, только администратор).
    /// Данные обновляются в фоне раз в 30 секунд; GetDisk не блокирует интерфейс.
    /// </summary>
    public static class DiskSmart
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly object Gate = new object();
        static readonly Dictionary<int, DiskReliability> _disks = new Dictionary<int, DiskReliability>();
        static DateTime _disksAt = DateTime.MinValue;
        static bool _disksBusy;

        /// <summary>Данные SMART диска (по номеру PhysicalDisk) или null. Обновляются в фоне раз в 30 секунд.</summary>
        public static DiskReliability GetDisk(int index)
        {
            RefreshDisks();
            lock (Gate)
            {
                DiskReliability d;
                return _disks.TryGetValue(index, out d) ? d : null;
            }
        }

        static void RefreshDisks()
        {
            lock (Gate)
            {
                if (_disksBusy || (DateTime.Now - _disksAt).TotalSeconds < 30) return;
                _disksBusy = true;
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                string reply = DisksReply();
                var fresh = new Dictionary<int, DiskReliability>();
                foreach (string line in reply.Split('\n'))
                {
                    string[] p = line.Trim().Split('|');
                    if (p.Length < 8 || p[0] != "D") continue;
                    long idx = L(p[1]);
                    if (idx < 0) continue;
                    fresh[(int)idx] = new DiskReliability
                    {
                        Index = (int)idx, TempC = (int)L(p[2]), TempMaxC = (int)L(p[3]), WearPct = (int)L(p[4]),
                        Hours = L(p[5]), ReadErrors = L(p[6]), WriteErrors = L(p[7])
                    };
                }
                lock (Gate)
                {
                    if (fresh.Count > 0) { _disks.Clear(); foreach (var kv in fresh) _disks[kv.Key] = kv.Value; }
                    _disksAt = DateTime.Now;      // и при неудаче — не опрашиваем каждую секунду
                    _disksBusy = false;
                }
            });
        }

        /// <summary>
        /// Строки «D|номер|темп|макс.темп|износ|часы|ошибки чтения|ошибки записи» по каждому диску.
        /// Класс MSFT_StorageReliabilityCounter читается только администратором.
        /// </summary>
        static string DisksReply()
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
                scope.Connect();
                // счётчики надёжности отдаются через связь «диск → счётчик» (как у Get-StorageReliabilityCounter);
                // прямой перебор класса на многих машинах пуст
                using (var disks = new ManagementObjectSearcher(scope, new ObjectQuery(
                    "SELECT * FROM MSFT_PhysicalDisk")))
                using (var found = disks.Get())
                {
                    foreach (ManagementObject disk in found)
                    {
                        string id = Convert.ToString(disk["DeviceId"], Inv);
                        using (ManagementObjectCollection rel = disk.GetRelated("MSFT_StorageReliabilityCounter"))
                        {
                            foreach (ManagementBaseObject o in rel)
                            {
                                sb.Append("D|").Append(id).Append('|')
                                  .Append(Num(o, "Temperature")).Append('|').Append(Num(o, "TemperatureMax")).Append('|')
                                  .Append(Num(o, "Wear")).Append('|').Append(Num(o, "PowerOnHours")).Append('|')
                                  .Append(Num(o, "ReadErrorsTotal")).Append('|').Append(Num(o, "WriteErrorsTotal")).Append('\n');
                                break;
                            }
                        }
                    }
                }
                if (sb.Length == 0) sb.Append("E|no reliability data\n");
            }
            catch (Exception ex) { sb.Append("E|").Append(ex.Message.Replace('\n', ' ').Replace('|', '/')).Append('\n'); }
            return sb.ToString();
        }

        static string Num(ManagementBaseObject o, string name)
        {
            try
            {
                object v = o[name];
                if (v == null) return "-1";
                return Convert.ToInt64(v, Inv).ToString(Inv);
            }
            catch { return "-1"; }
        }

        static long L(string s)
        {
            long v;
            return long.TryParse(s, NumberStyles.Integer, Inv, out v) ? v : -1;
        }
    }
}
