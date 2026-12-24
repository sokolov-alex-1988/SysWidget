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
    public sealed class MaintTask
    {
        public string Id = "";
        public DateTime Last = DateTime.MinValue;
        public DateTime SnoozeUntil = DateTime.MinValue;
        public int DoneCount;
    }

    /// <summary>
    /// «Регламент обслуживания» — личный сисадмин: календарь профилактики ПК. Виджет помнит, когда
    /// делалась очистка, проверка SMART, чекпоинт, обновления, резервная копия, и напоминает, что пора.
    /// Состояние в maint.txt; напоминание — не чаще раза в сутки (AlertLog + уведомление).
    /// </summary>
    public static class MaintenanceStore
    {
        static readonly object Gate = new object();
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static List<MaintTask> _items;
        static DateTime _lastNotify = DateTime.MinValue;
        static bool _loadFailed;                     // файл не прочитался — не перезаписываем его пустым

        public static readonly string[] Ids = { "cleanup", "smart", "checkpoint", "updates", "backup", "reboot" };
        public static readonly int[] EveryDays = { 14, 7, 7, 7, 30, 7 };

        static string FilePath { get { return AppPaths.File_("maint.txt"); } }

        public static string Title(string id)
        {
            switch (id)
            {
                case "cleanup": return Lang.S("Очистка дисков от мусора", "Disk cleanup");
                case "smart": return Lang.S("Проверка SMART: температура и износ", "SMART check: temperature and wear");
                case "checkpoint": return Lang.S("Чекпоинт состояния ПК", "PC state checkpoint");
                case "updates": return Lang.S("Проверка обновлений Windows и программ", "Check updates: Windows and apps");
                case "backup": return Lang.S("Резервная копия / точка восстановления", "Backup / system restore point");
                case "reboot": return Lang.S("Перезагрузка ПК", "PC restart");
            }
            return id;
        }

        public static string Desc(string id)
        {
            switch (id)
            {
                case "cleanup": return Lang.S("временные файлы, кэши браузеров и программ, корзина", "temp files, browser and app caches, recycle bin");
                case "smart": return Lang.S("посмотреть температуру и износ SSD в «Диагностика → Здоровье дисков»", "check disk temperature and SSD wear in Diagnostics → Disk health");
                case "checkpoint": return Lang.S("лёгкий снимок служб, автозагрузки, задач, правил и плана питания", "light snapshot of services, startup, tasks, rules and power plan");
                case "updates": return Lang.S("Windows, драйверы и программы в «Диагностика → Обновления»", "Windows, drivers and apps in Diagnostics → Updates");
                case "backup": return Lang.S("точка восстановления Windows или копия важных файлов", "Windows restore point or a copy of important files");
                case "reboot": return Lang.S("система работает без перезагрузки больше недели", "the system has been up for over a week");
            }
            return "";
        }

        public static int EveryOf(string id)
        {
            int i = Array.IndexOf(Ids, id);
            return i >= 0 ? EveryDays[i] : 7;
        }

        static void EnsureLoaded()
        {
            if (_items != null) return;
            _items = new List<MaintTask>();
            foreach (string id in Ids) _items.Add(new MaintTask { Id = id });
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    string[] f = line.Split('\t');
                    if (f.Length >= 3 && f[0] == "M")
                    {
                        MaintTask t = FindRaw(f[1]);
                        if (t == null) continue;
                        long last, snooze; int cnt;
                        if (long.TryParse(f[2], NumberStyles.Integer, Inv, out last) && last > 0) t.Last = new DateTime(last);
                        if (f.Length > 3 && long.TryParse(f[3], NumberStyles.Integer, Inv, out snooze) && snooze > 0) t.SnoozeUntil = new DateTime(snooze);
                        if (f.Length > 4 && int.TryParse(f[4], NumberStyles.Integer, Inv, out cnt)) t.DoneCount = cnt;
                    }
                    else if (f.Length >= 2 && f[0] == "NOTIFY")
                    {
                        long n; if (long.TryParse(f[1], NumberStyles.Integer, Inv, out n) && n > 0) _lastNotify = new DateTime(n);
                    }
                }
            }
            catch (Exception ex) { _loadFailed = true; ErrorLog.Write("maintenance load", ex); }
        }

        static MaintTask FindRaw(string id)
        {
            if (_items == null) return null;
            foreach (MaintTask t in _items) if (t.Id == id) return t;
            return null;
        }

        static void Save()
        {
            if (_loadFailed) { ErrorLog.Write("maintenance save", "пропущено: прежний файл не прочитался, перезапись затёрла бы регламент"); return; }
            var sb = new StringBuilder();
            sb.Append("NOTIFY\t").Append(_lastNotify > DateTime.MinValue ? _lastNotify.Ticks.ToString(Inv) : "0").Append('\n');
            if (_items != null)
                foreach (MaintTask t in _items)
                    sb.Append("M\t").Append(t.Id).Append('\t').Append(t.Last > DateTime.MinValue ? t.Last.Ticks.ToString(Inv) : "0").Append('\t')
                      .Append(t.SnoozeUntil > DateTime.MinValue ? t.SnoozeUntil.Ticks.ToString(Inv) : "0").Append('\t')
                      .Append(t.DoneCount.ToString(Inv)).Append('\n');
            try { AtomicFile.WriteAllText(FilePath, sb.ToString()); }
            catch (Exception ex) { ErrorLog.Write("maintenance save", ex); }
        }

        public static List<MaintTask> All()
        {
            lock (Gate)
            {
                EnsureLoaded();
                var res = new List<MaintTask>();
                foreach (MaintTask t in _items) res.Add(new MaintTask { Id = t.Id, Last = t.Last, SnoozeUntil = t.SnoozeUntil, DoneCount = t.DoneCount });
                return res;
            }
        }

        public static MaintTask Get(string id)
        {
            lock (Gate) { EnsureLoaded(); return FindRaw(id); }
        }

        static double UptimeDays()
        {
            try
            {
                // Environment.TickCount переполняется через 24,8 суток — для «больше недели» этого достаточно
                double ms = unchecked((uint)Environment.TickCount);
                return ms / 86400000.0;
            }
            catch { return 0; }
        }

        public static bool IsDue(MaintTask t, DateTime now)
        {
            if (t == null) return false;
            if (t.Id == "reboot") return UptimeDays() >= EveryOf("reboot");
            if (t.SnoozeUntil > now) return false;
            if (t.Last == DateTime.MinValue) return true;
            return (now - t.Last).TotalDays >= EveryOf(t.Id);
        }

        public static List<MaintTask> Due()
        {
            var res = new List<MaintTask>();
            DateTime now = DateTime.Now;
            foreach (MaintTask t in All()) if (IsDue(t, now)) res.Add(t);
            return res;
        }

        public static void MarkDone(string id)
        {
            lock (Gate)
            {
                EnsureLoaded();
                MaintTask t = FindRaw(id);
                if (t == null) return;
                t.Last = DateTime.Now;
                t.SnoozeUntil = DateTime.MinValue;
                t.DoneCount++;
                // перезагрузка: отмечаем факт, что пользователь выполнил/подтвердил
                Save();
            }
            ActionLog.Add(0, Lang.S("Регламент: выполнено — ", "Schedule: done — ") + Title(id));
        }

        public static void Snooze(string id, int days)
        {
            lock (Gate)
            {
                EnsureLoaded();
                MaintTask t = FindRaw(id);
                if (t == null) return;
                t.SnoozeUntil = DateTime.Now.AddDays(Math.Max(1, days));
                Save();
            }
        }

        /// <summary>Сводка «ПК обслужен N дней назад» / «сегодня» / «ещё не отмечали».</summary>
        public static string Summary()
        {
            DateTime latest = DateTime.MinValue;
            foreach (MaintTask t in All())
                if (t.Id != "reboot" && t.Last > latest) latest = t.Last;
            if (latest == DateTime.MinValue) return Lang.S("обслуживание ещё не отмечалось", "maintenance has never been marked");
            int days = (int)(DateTime.Now.Date - latest.Date).TotalDays;
            if (days <= 0) return Lang.S("обслужен сегодня", "serviced today");
            if (days == 1) return Lang.S("обслужен вчера", "serviced yesterday");
            return Lang.S("обслужен ", "serviced ") + days + Lang.S(" дн. назад", " days ago");
        }

        /// <summary>Напомнить о просроченных пунктах (не чаще раза в сутки). Возвращает текст напоминания или null.</summary>
        public static string NotifyDue(Action<string> notify)
        {
            List<MaintTask> due = Due();
            if (due.Count == 0) return null;
            DateTime now = DateTime.Now;
            bool fresh = false;
            lock (Gate)
            {
                EnsureLoaded();
                if (_lastNotify.Date != now.Date) { _lastNotify = now; Save(); fresh = true; }
            }
            if (!fresh) return null;
            var names = new List<string>();
            foreach (MaintTask t in due) names.Add(Title(t.Id));
            string msg = Lang.S("Регламент обслуживания: пора — ", "Maintenance schedule: due — ") + string.Join(", ", names.ToArray());
            try { AlertLog.Add(1, msg); } catch { }
            if (notify != null) { try { notify(msg); } catch { } }
            return msg;
        }
    }
}
