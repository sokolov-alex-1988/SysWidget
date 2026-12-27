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
    /// <summary>Правило вкладки «Правила»: условие (или два условия И/ИЛИ) → действие, без скриптов.</summary>
    public sealed class AutoRule
    {
        public string Id = "";
        public bool Enabled = true;
        public string Cond = "cpu";          // см. AutoPilotStore.CondIds
        public string CondArg = "";          // порог, имя процесса, HH:mm, минуты, вид события
        public int Sec;                      // сколько секунд держится порог
        public string Action = "notify";     // см. AutoPilotStore.ActionIds
        public string ActionArg = "";        // GUID плана, имя процесса, путь, мс, имя профиля
        public int Cooldown = 300;           // пауза перед повтором, с
        public int Fired;
        public DateTime Last;
        // второе условие и расписание (APR2)
        public string Cond2 = "";            // пусто — одно условие
        public string CondArg2 = "";
        public string Join = "and";          // and / or
        public int Sec2;
        public string Days = "";             // пусто — всегда; wd — будни; we — выходные; иначе битовая маска Пн=1..Вс=64
        public int MaxDay;                   // не более N срабатываний за сутки; 0 — без ограничения
        public int DayCount;
        public int Day;                      // yyyymmdd последнего сброса счётчика

        public string Name { get { return AutoPilotStore.Describe(this); } }
    }

    /// <summary>Активный профиль и снимок состояния до него — чтобы вернуть всё как было.</summary>
    public sealed class AutoProfileState
    {
        public string Active = "";
        public bool HasSnap;
        public string PlanGuid = "";
        public bool Quiet;
        public bool Alerts = true;
        public int UpdateMs = 1000;
    }

    /// <summary>Хранилище «Правил»: правила и активный профиль в autopilot.txt.</summary>
    public static class AutoPilotStore
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly object Gate = new object();
        static bool _loaded;
        static List<AutoRule> _rules;
        static AutoProfileState _profile;
        public static volatile int Version;

        public static readonly string[] CondIds = { "cpu", "ram", "disk", "gpu", "net", "free_ram", "proc_start", "proc_end", "time", "idle", "battery", "win_event", "wifi", "smart_temp", "smart_wear", "ac" };
        public static readonly string[] ActionIds = { "notify", "power", "kill", "blackbox", "cleanup", "run", "quiet_on", "quiet_off", "alerts_on", "alerts_off", "freq", "profile", "prio_low", "suspend", "resume", "close_conn", "snapshot", "fw_block", "svc_stop", "auto_off" };
        public static readonly string[] ProfileIds = { "work", "game", "quiet", "economy" };
        public static readonly string[] EventKinds = { "any", "crash", "reboot", "disk", "service", "hardware" };

        static string FilePath { get { return AppPaths.File_("autopilot.txt"); } }

        public static bool IsMetricCond(string c)
        {
            return c == "cpu" || c == "ram" || c == "disk" || c == "gpu" || c == "net" || c == "free_ram";
        }

        public static string CondTitle(string id)
        {
            switch (id)
            {
                case "cpu": return Lang.S("ЦП не ниже порога", "CPU at or above");
                case "ram": return Lang.S("ОЗУ не ниже порога", "RAM at or above");
                case "disk": return Lang.S("Диск не ниже порога", "Disk at or above");
                case "gpu": return Lang.S("ГП не ниже порога", "GPU at or above");
                case "net": return Lang.S("Сеть не ниже порога", "Network at or above");
                case "free_ram": return Lang.S("Свободно ОЗУ меньше", "Free RAM below");
                case "proc_start": return Lang.S("Запущен процесс", "Process started");
                case "proc_end": return Lang.S("Закрыт процесс", "Process ended");
                case "time": return Lang.S("Время дня (HH:mm)", "Time of day (HH:mm)");
                case "idle": return Lang.S("Нет действий пользователя, мин", "User idle for, min");
                case "battery": return Lang.S("Батарея не выше, %", "Battery at or below, %");
                case "win_event": return Lang.S("Событие Windows", "Windows event");
                case "wifi": return Lang.S("Сеть: подключена/отключена", "Network: connected/disconnected");
                case "smart_temp": return Lang.S("SMART: температура не ниже, °C", "SMART: temperature at or above, °C");
                case "smart_wear": return Lang.S("SMART: износ SSD не ниже, %", "SMART: SSD wear at or above, %");
                case "ac": return Lang.S("Питание от сети (on/off)", "On AC power (on/off)");
            }
            return id;
        }

        public static string EventTitle(string id)
        {
            switch (id)
            {
                case "any": return Lang.S("любое", "any");
                case "crash": return Lang.S("сбой программы", "application crash");
                case "reboot": return Lang.S("сброс/BSOD", "reset/BSOD");
                case "disk": return Lang.S("ошибки диска", "disk errors");
                case "service": return Lang.S("авария службы", "service failure");
                case "hardware": return Lang.S("железо/видеодрайвер", "hardware/video driver");
            }
            return id;
        }

        public static string ActionTitle(string id)
        {
            switch (id)
            {
                case "notify": return Lang.S("Показать уведомление", "Show notification");
                case "power": return Lang.S("План питания", "Power plan");
                case "kill": return Lang.S("Завершить процесс", "End process");
                case "blackbox": return Lang.S("Снять отчёт «Чёрного ящика»", "Capture black box report");
                case "cleanup": return Lang.S("Очистить кэши и мусор", "Clean caches and junk");
                case "run": return Lang.S("Запустить программу", "Run a program");
                case "quiet_on": return Lang.S("Тихие часы: включить", "Quiet hours: on");
                case "quiet_off": return Lang.S("Тихие часы: выключить", "Quiet hours: off");
                case "alerts_on": return Lang.S("Уведомления: включить", "Alerts: on");
                case "alerts_off": return Lang.S("Уведомления: выключить", "Alerts: off");
                case "freq": return Lang.S("Частота обновления, мс", "Update interval, ms");
                case "profile": return Lang.S("Включить профиль", "Apply profile");
                case "prio_low": return Lang.S("Снизить приоритет процесса", "Lower process priority");
                case "suspend": return Lang.S("Приостановить процесс", "Suspend process");
                case "resume": return Lang.S("Возобновить процесс", "Resume process");
                case "close_conn": return Lang.S("Закрыть соединения процесса", "Close process connections");
                case "snapshot": return Lang.S("Снимок «Наблюдения за установкой»", "Install-watch snapshot");
                case "fw_block": return Lang.S("Заблокировать в брандмауэре", "Block in Windows Firewall");
                case "svc_stop": return Lang.S("Остановить службу", "Stop a service");
                case "auto_off": return Lang.S("Отключить автозагрузку", "Disable a startup entry");
            }
            return id;
        }

        public static string ProfileTitle(string id)
        {
            switch (id)
            {
                case "work": return Lang.S("Работа", "Work");
                case "game": return Lang.S("Игра", "Game");
                case "quiet": return Lang.S("Тишина", "Quiet");
                case "economy": return Lang.S("Экономия", "Economy");
            }
            return id;
        }

        public static string ProfileDesc(string id)
        {
            switch (id)
            {
                case "work": return Lang.S("сбалансированный план, уведомления включены", "balanced power plan, alerts on");
                case "game": return Lang.S("высокая производительность, тихие часы", "high performance, quiet hours");
                case "quiet": return Lang.S("только тихие часы, систему не трогает", "quiet hours only, does not touch the system");
                case "economy": return Lang.S("план экономии энергии", "power saver plan");
            }
            return "";
        }

        static string FeatOne(string cond, string arg, int sec)
        {
            string a = arg ?? "";
            switch (cond)
            {
                case "cpu": case "ram": case "disk": case "gpu":
                    return (cond == "cpu" ? Lang.S("ЦП", "CPU") : cond == "ram" ? Lang.S("ОЗУ", "RAM") : cond == "disk" ? Lang.S("Диск", "Disk") : Lang.S("ГП", "GPU"))
                        + " ≥ " + a + "%" + (sec > 0 ? Lang.S(" дольше ", " for ") + sec + Lang.S(" с", " s") : "");
                case "net": return Lang.S("Сеть ≥ ", "Network ≥ ") + a + Lang.S(" МБ/с", " MB/s") + (sec > 0 ? Lang.S(" дольше ", " for ") + sec + Lang.S(" с", " s") : "");
                case "free_ram": return Lang.S("Свободно ОЗУ < ", "Free RAM < ") + a + "%";
                case "proc_start": return Lang.S("Запущен процесс ", "Process started: ") + a;
                case "proc_end": return Lang.S("Закрыт процесс ", "Process ended: ") + a;
                case "time": return Lang.S("Каждый день в ", "Every day at ") + a;
                case "idle": return Lang.S("Нет действий пользователя ", "User idle for ") + a + Lang.S(" мин", " min");
                case "battery": return Lang.S("Батарея ≤ ", "Battery ≤ ") + a + "%";
                case "win_event": return Lang.S("Событие Windows: ", "Windows event: ") + EventTitle(a.Length == 0 ? "any" : a);
                case "wifi":
                    if (a.Length == 0 || string.Equals(a, "on", StringComparison.OrdinalIgnoreCase)) return Lang.S("Сеть подключена", "Network connected");
                    if (string.Equals(a, "off", StringComparison.OrdinalIgnoreCase)) return Lang.S("Сеть отключена", "Network disconnected");
                    return Lang.S("Сеть «", "Network “") + a + "»";
                case "smart_temp": return Lang.S("Температура диска ≥ ", "Disk temperature ≥ ") + a + " °C";
                case "smart_wear": return Lang.S("Износ SSD ≥ ", "SSD wear ≥ ") + a + "%";
                case "ac": return (string.Equals(a, "off", StringComparison.OrdinalIgnoreCase) || a.ToLowerInvariant().IndexOf("бат") >= 0)
                    ? Lang.S("Питание от батареи", "Running on battery") : Lang.S("Питание от сети", "Running on AC power");
            }
            return CondTitle(cond);
        }

        static string DaysText(string days)
        {
            if (string.IsNullOrEmpty(days)) return "";
            if (days == "wd") return Lang.S("будни", "weekdays");
            if (days == "we") return Lang.S("выходные", "weekends");
            return days;
        }

        static string FeatAction(AutoRule r)
        {
            string a = r.ActionArg ?? "";
            switch (r.Action)
            {
                case "power":
                {
                    Guid g; string nm = a;
                    if (Guid.TryParse(a, out g)) nm = AutoPilotPlanName(g);
                    return Lang.S("План питания: ", "Power plan: ") + nm;
                }
                case "kill": return Lang.S("Завершить процесс ", "End process ") + a;
                case "run": return Lang.S("Запустить ", "Run ") + a;
                case "freq": return Lang.S("Частота обновления ", "Update interval ") + a + Lang.S(" мс", " ms");
                case "profile": return Lang.S("Профиль «", "Profile “") + ProfileTitle(a) + "»";
                case "blackbox": return Lang.S("Снять отчёт «Чёрного ящика»", "Capture a black box report");
                case "cleanup": return Lang.S("Очистить кэши и мусор", "Clean caches and junk");
                case "prio_low": return Lang.S("Снизить приоритет процесса ", "Lower priority of ") + a;
                case "suspend": return Lang.S("Приостановить процесс ", "Suspend process ") + a;
                case "resume": return Lang.S("Возобновить процесс ", "Resume process ") + a;
                case "close_conn": return Lang.S("Закрыть соединения процесса ", "Close connections of ") + a;
                case "snapshot": return Lang.S("Снимок «Наблюдения за установкой»", "Install-watch snapshot");
                case "fw_block": return Lang.S("Брандмауэр: заблокировать ", "Firewall: block ") + a;
                case "svc_stop": return Lang.S("Остановить службу ", "Stop the service ") + a;
                case "auto_off":
                {
                    string nm = a;
                    int p = nm.LastIndexOf('|');
                    if (p >= 0 && p + 1 < nm.Length) nm = nm.Substring(p + 1);
                    return Lang.S("Отключить автозагрузку ", "Disable startup ") + nm;
                }
                default: return ActionTitle(r.Action);
            }
        }

        static string AutoPilotPlanName(Guid g)
        {
            try
            {
                foreach (PowerScheme s in PowerPlan.List()) if (s.Id == g) return s.Name;
            }
            catch { }
            return g.ToString();
        }

        public static string Describe(AutoRule r)
        {
            string s = FeatOne(r.Cond, r.CondArg, r.Sec);
            if (!string.IsNullOrEmpty(r.Cond2))
                s += (r.Join == "or" ? Lang.S(" ИЛИ ", " OR ") : Lang.S(" И ", " AND ")) + FeatOne(r.Cond2, r.CondArg2, r.Sec2);
            s += " → " + FeatAction(r);
            string dt = DaysText(r.Days);
            if (dt.Length > 0) s += " · " + dt;
            if (r.MaxDay > 0) s += Lang.S(" · не более ", " · at most ") + r.MaxDay + Lang.S(" раз в день", " times a day");
            return s;
        }

        // ------------------------------------------------------------ данные

        static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            _rules = new List<AutoRule>();
            _profile = new AutoProfileState();
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    string[] f = line.Split('\t');
                    if (f.Length >= 2 && f[0] == "PROFILE")
                    {
                        _profile.Active = f.Length > 1 ? f[1] : "";
                        _profile.HasSnap = f.Length > 2 && f[2] == "1";
                        _profile.PlanGuid = f.Length > 3 ? f[3] : "";
                        _profile.Quiet = f.Length > 4 && f[4] == "1";
                        _profile.Alerts = f.Length <= 5 || f[5] != "0";
                        int ms; if (f.Length > 6 && int.TryParse(f[6], NumberStyles.Integer, Inv, out ms) && ms >= 100 && ms <= 5000) _profile.UpdateMs = ms;
                        continue;
                    }
                    if (f.Length < 11 || f[0] != "R") continue;
                    var r = new AutoRule();
                    r.Enabled = f[1] == "1";
                    r.Id = f[2]; r.Cond = f[3]; r.CondArg = f[4];
                    int sec; int.TryParse(f[5], NumberStyles.Integer, Inv, out sec); r.Sec = sec;
                    r.Action = f[6]; r.ActionArg = f[7];
                    int cool; int.TryParse(f[8], NumberStyles.Integer, Inv, out cool); r.Cooldown = cool > 0 ? cool : 300;
                    int fired; int.TryParse(f[9], NumberStyles.Integer, Inv, out fired); r.Fired = fired;
                    long lt; long.TryParse(f[10], NumberStyles.Integer, Inv, out lt); r.Last = lt > 0 ? new DateTime(lt) : DateTime.MinValue;
                    if (f.Length > 11) r.Cond2 = f[11] ?? "";
                    if (f.Length > 12) r.CondArg2 = f[12] ?? "";
                    if (f.Length > 13) r.Join = f[13] == "or" ? "or" : "and";
                    if (f.Length > 14) { int.TryParse(f[14], NumberStyles.Integer, Inv, out r.Sec2); }
                    if (f.Length > 15) r.Days = f[15] ?? "";
                    if (f.Length > 16) { int.TryParse(f[16], NumberStyles.Integer, Inv, out r.MaxDay); }
                    if (f.Length > 17) { int.TryParse(f[17], NumberStyles.Integer, Inv, out r.DayCount); }
                    if (f.Length > 18) { int.TryParse(f[18], NumberStyles.Integer, Inv, out r.Day); }
                    if (string.IsNullOrEmpty(r.Id)) r.Id = Guid.NewGuid().ToString("N");
                    _rules.Add(r);
                }
            }
            catch (Exception ex) { ErrorLog.Write("autopilot load", ex); }
            if (_profile == null) _profile = new AutoProfileState();
        }

        static string Clean(string s)
        {
            return (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
        }

        static void Save()
        {
            try
            {
                var sb = new StringBuilder();
                sb.Append("APR2\n");
                AutoProfileState st = _profile ?? new AutoProfileState();
                sb.Append("PROFILE\t").Append(Clean(st.Active)).Append('\t').Append(st.HasSnap ? "1" : "0").Append('\t')
                  .Append(Clean(st.PlanGuid)).Append('\t').Append(st.Quiet ? "1" : "0").Append('\t').Append(st.Alerts ? "1" : "0").Append('\t')
                  .Append(st.UpdateMs.ToString(Inv)).Append('\n');
                if (_rules != null)
                    foreach (AutoRule r in _rules)
                        sb.Append("R\t").Append(r.Enabled ? "1" : "0").Append('\t')
                          .Append(Clean(r.Id)).Append('\t').Append(Clean(r.Cond)).Append('\t').Append(Clean(r.CondArg)).Append('\t')
                          .Append(r.Sec.ToString(Inv)).Append('\t').Append(Clean(r.Action)).Append('\t').Append(Clean(r.ActionArg)).Append('\t')
                          .Append(r.Cooldown.ToString(Inv)).Append('\t').Append(r.Fired.ToString(Inv)).Append('\t')
                          .Append(r.Last > DateTime.MinValue ? r.Last.Ticks.ToString(Inv) : "0").Append('\t')
                          .Append(Clean(r.Cond2)).Append('\t').Append(Clean(r.CondArg2)).Append('\t').Append(r.Join == "or" ? "or" : "and").Append('\t')
                          .Append(r.Sec2.ToString(Inv)).Append('\t').Append(Clean(r.Days)).Append('\t')
                          .Append(r.MaxDay.ToString(Inv)).Append('\t').Append(r.DayCount.ToString(Inv)).Append('\t').Append(r.Day.ToString(Inv)).Append('\n');
                AtomicFile.WriteAllText(FilePath, sb.ToString());
            }
            catch (Exception ex) { ErrorLog.Write("autopilot save", ex); }
        }

        public static void Load()
        {
            lock (Gate) { EnsureLoaded(); }
        }

        /// <summary>Копия правил для обхода в движке (живые объекты, меняются только счётчики).</summary>
        public static List<AutoRule> Snapshot()
        {
            lock (Gate) { EnsureLoaded(); return new List<AutoRule>(_rules); }
        }

        public static List<AutoRule> Rules()
        {
            lock (Gate) { EnsureLoaded(); return new List<AutoRule>(_rules); }
        }

        public static AutoRule Find(string id)
        {
            lock (Gate)
            {
                EnsureLoaded();
                foreach (AutoRule r in _rules) if (r.Id == id) return r;
                return null;
            }
        }

        public static void SaveRule(AutoRule r)
        {
            if (r == null) return;
            lock (Gate)
            {
                EnsureLoaded();
                if (string.IsNullOrEmpty(r.Id)) r.Id = Guid.NewGuid().ToString("N");
                int at = _rules.FindIndex(delegate(AutoRule x) { return x.Id == r.Id; });
                if (at >= 0) _rules[at] = r; else _rules.Add(r);
                Save();
                Version++;
            }
        }

        public static AutoRule RemoveRule(string id)
        {
            AutoRule old = null;
            lock (Gate)
            {
                EnsureLoaded();
                int at = _rules.FindIndex(delegate(AutoRule x) { return x.Id == id; });
                if (at >= 0) { old = _rules[at]; _rules.RemoveAt(at); Save(); Version++; }
            }
            return old;
        }

        public static void Touch(AutoRule r)
        {
            lock (Gate)
            {
                EnsureLoaded();
                Save();
                Version++;
            }
        }

        public static AutoProfileState Profile
        {
            get { lock (Gate) { EnsureLoaded(); return _profile; } }
        }

        public static void SaveProfile(AutoProfileState st)
        {
            lock (Gate)
            {
                EnsureLoaded();
                _profile = st;
                Save();
                Version++;
            }
        }
    }
}
