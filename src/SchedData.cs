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
    /// <summary>Одна задача планировщика заданий.</summary>
    public sealed class SchedRow
    {
        public string Name = "";
        public string Path = "";            // полный путь задачи, например «\Microsoft\Windows\Defrag\ScheduledDefrag»
        public string Folder = "";
        public int State;                   // 0 — неизвестно, 1 — отключена, 2 — в очереди, 3 — готова, 4 — выполняется
        public bool Enabled = true;
        public DateTime Last, Next;         // DateTime.MinValue — нет
        public int Result;                  // код последнего запуска (HRESULT)
        public string Triggers = "";
        public string Action = "";          // что запускает: команда или обработчик
        public string Author = "";
        public string Description = "";
        public bool IsMicrosoft;

        public bool Running { get { return State == 4; } }

        /// <summary>Код последнего запуска — настоящая ошибка (а не «ещё не запускалась», «остановлена» и подобное).</summary>
        public bool Failed
        {
            get
            {
                uint r = unchecked((uint)Result);
                if (r == 0) return false;
                if (r >= 0x41300 && r <= 0x41307) return false;
                if (r == 0x41325) return false;
                return true;
            }
        }
    }

    /// <summary>
    /// Все задачи планировщика заданий (Schedule.Service через COM), включая встроенные задачи Windows: состояние, триггеры,
    /// последний и следующий запуск, код результата, команда. Неизменяемые сведения (триггеры, команда, автор) читаются один раз
    /// на задачу и запоминаются, при обновлении читаются только состояние и времена.
    /// </summary>
    public sealed class SchedCollector
    {
        sealed class Static { public string Triggers = "", Action = "", Author = "", Description = ""; }
        readonly Dictionary<string, Static> _static = new Dictionary<string, Static>(StringComparer.OrdinalIgnoreCase);

        public List<SchedRow> Sample()
        {
            var rows = new List<SchedRow>();
            try
            {
                Type st = Type.GetTypeFromProgID("Schedule.Service");
                if (st == null) return rows;
                dynamic svc = Activator.CreateInstance(st);
                svc.Connect();
                Walk(svc.GetFolder("\\"), rows);
            }
            catch (Exception ex) { ErrorLog.Write("scheduler sample", ex); }
            return rows;
        }

        void Walk(dynamic folder, List<SchedRow> rows)
        {
            try
            {
                foreach (dynamic task in folder.GetTasks(1))      // 1 — включая скрытые
                {
                    try
                    {
                        var r = new SchedRow();
                        r.Name = Convert.ToString(task.Name);
                        r.Path = Convert.ToString(task.Path);
                        int slash = r.Path.LastIndexOf('\\');
                        r.Folder = slash > 0 ? r.Path.Substring(0, slash) : "\\";
                        r.State = (int)task.State;
                        r.Enabled = (bool)task.Enabled;
                        r.Last = Fix((DateTime)task.LastRunTime);
                        r.Next = Fix((DateTime)task.NextRunTime);
                        r.Result = (int)task.LastTaskResult;
                        r.IsMicrosoft = r.Path.StartsWith("\\Microsoft\\", StringComparison.OrdinalIgnoreCase);
                        Static s;
                        if (!_static.TryGetValue(r.Path, out s)) { s = ReadStatic(task); _static[r.Path] = s; }
                        r.Triggers = s.Triggers; r.Action = s.Action; r.Author = s.Author; r.Description = s.Description;
                        rows.Add(r);
                    }
                    catch { }
                }
                foreach (dynamic sub in folder.GetFolders(0)) Walk(sub, rows);
            }
            catch { }
        }

        /// <summary>Планировщик отдаёт «никогда» как 30.12.1899: превращаем в пустое значение.</summary>
        static DateTime Fix(DateTime d) { return d.Year < 2000 ? DateTime.MinValue : d; }

        static Static ReadStatic(dynamic task)
        {
            var s = new Static();
            try
            {
                dynamic def = task.Definition;
                try { s.Author = Convert.ToString(def.RegistrationInfo.Author) ?? ""; } catch { }
                try { s.Description = (Convert.ToString(def.RegistrationInfo.Description) ?? "").Replace('\r', ' ').Replace('\n', ' '); } catch { }
                var trg = new List<string>();
                try
                {
                    foreach (dynamic t in def.Triggers)
                    {
                        string txt = TriggerText((int)t.Type, Convert.ToString(t.StartBoundary));
                        if (txt.Length > 0 && !trg.Contains(txt)) trg.Add(txt);
                    }
                }
                catch { }
                s.Triggers = string.Join(", ", trg.ToArray());
                try
                {
                    foreach (dynamic a in def.Actions)
                    {
                        int ty = (int)a.Type;
                        if (ty == 0) s.Action = (Convert.ToString(a.Path) + " " + Convert.ToString(a.Arguments)).Trim();
                        else if (ty == 5) s.Action = Lang.S("COM-обработчик ", "COM handler ") + Convert.ToString(a.ClassId);
                        else if (ty == 6) s.Action = Lang.S("письмо", "e-mail");
                        else s.Action = Lang.S("сообщение", "message");
                        break;
                    }
                }
                catch { }
            }
            catch { }
            return s;
        }

        static string TriggerText(int type, string start)
        {
            string time = "";
            DateTime dt;
            if (!string.IsNullOrEmpty(start) && DateTime.TryParse(start, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt)) time = " " + dt.ToString("HH:mm", CultureInfo.CurrentCulture);
            switch (type)
            {
                case 0: return Lang.S("По событию", "On event");
                case 1: return Lang.S("Однократно", "Once") + time;
                case 2: return Lang.S("Ежедневно", "Daily") + time;
                case 3: return Lang.S("Еженедельно", "Weekly") + time;
                case 4: return Lang.S("Ежемесячно", "Monthly") + time;
                case 5: return Lang.S("Ежемесячно (день недели)", "Monthly (weekday)") + time;
                case 6: return Lang.S("При простое", "On idle");
                case 7: return Lang.S("При создании", "On creation");
                case 8: return Lang.S("При загрузке", "At startup");
                case 9: return Lang.S("При входе", "At sign-in");
                case 11: return Lang.S("При смене сеанса", "On session change");
                default: return "";
            }
        }

        /// <summary>Запустить задачу сейчас.</summary>
        public static void RunNow(string path)
        {
            dynamic task = Open(path);
            task.Run(null);
        }

        /// <summary>Остановить выполняющуюся задачу.</summary>
        public static void StopNow(string path)
        {
            dynamic task = Open(path);
            task.Stop(0);
        }

        public static void SetEnabled(string path, bool enabled)
        {
            dynamic task = Open(path);
            task.Enabled = enabled;
        }

        static dynamic Open(string path)
        {
            Type st = Type.GetTypeFromProgID("Schedule.Service");
            dynamic svc = Activator.CreateInstance(st);
            svc.Connect();
            return svc.GetFolder("\\").GetTask(path);
        }

        /// <summary>Расшифровка кода результата для столбца.</summary>
        public static string ResultText(int result)
        {
            uint r = unchecked((uint)result);
            switch (r)
            {
                case 0: return Lang.S("ОК", "OK");
                case 0x41300: return Lang.S("готова", "ready");
                case 0x41301: return Lang.S("выполняется", "running");
                case 0x41302: return Lang.S("отключена", "disabled");
                case 0x41303: return Lang.S("ещё не запускалась", "has not run yet");
                case 0x41304: return Lang.S("больше нет запусков", "no more runs");
                case 0x41305: return Lang.S("нет расписания", "not scheduled");
                case 0x41306: return Lang.S("остановлена", "terminated");
                case 0x41307: return Lang.S("нет подходящих триггеров", "no valid triggers");
                case 0x41325: return Lang.S("запуск пропущен", "run missed");
                case 0x80070002: return Lang.S("файл не найден", "file not found");
                case 0x8007010B: return Lang.S("папка не найдена", "directory not found");
                case 0x800710E0: return Lang.S("отказ оператора или системы", "refused by operator or system");
                case 0x8004131F: return Lang.S("уже выполняется", "already running");
                case 0xC000013A: return Lang.S("прервана (Ctrl+C)", "interrupted");
                default: return "0x" + r.ToString("X8", CultureInfo.InvariantCulture);
            }
        }
    }
}
