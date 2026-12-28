// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace SysWidget
{
    /// <summary>
    /// Поиск ошибок в интернете: короткий запрос из кода события или сбоя открывается в браузере по умолчанию
    /// с выбранным поисковиком (<see cref="Prefs.SearchEngine"/>). Сам виджет в сеть не ходит — только переход
    /// по нажатию кнопки. Из текста сообщения вычищаются пути, имя пользователя и e-mail.
    /// </summary>
    public static class WebSearch
    {
        static readonly Regex UserPath = new Regex(@"[A-Za-z]:\\Users\\[^\s""']+", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex DrivePath = new Regex(@"[A-Za-z]:\\[^\s""']*", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex BackslashPath = new Regex(@"\b(?:[\w.-]+\\)+[\w.-]+\b", RegexOptions.Compiled);
        static readonly Regex Email = new Regex(@"\b[\w.+-]+@[\w-]+(?:\.[\w-]+)+\b", RegexOptions.Compiled);
        static readonly Regex Spaces = new Regex(@"\s+", RegexOptions.Compiled);

        public static string EngineName(int i)
        {
            switch (i)
            {
                case 1: return "Google";
                case 2: return "Bing";
                case 3: return "DuckDuckGo";
                default: return Lang.S("Яндекс", "Yandex");
            }
        }

        /// <summary>Адрес страницы выдачи для запроса и выбранного поисковика (0 — Яндекс, 1 — Google, 2 — Bing, 3 — DuckDuckGo).</summary>
        public static string Url(string query, int engine)
        {
            string q = Uri.EscapeDataString((query ?? "").Trim());
            switch (engine)
            {
                case 1: return "https://www.google.com/search?q=" + q;
                case 2: return "https://www.bing.com/search?q=" + q;
                case 3: return "https://duckduckgo.com/?q=" + q;
                default: return "https://yandex.ru/search/?text=" + q;
            }
        }

        public static string Url(string query) { return Url(query, Prefs.SearchEngine); }

        /// <summary>Открыть браузер по умолчанию с поиском. false — пустой запрос или браузер не запустился.</summary>
        public static bool Open(string query)
        {
            query = (query ?? "").Trim();
            if (query.Length == 0) return false;
            return OpenUrl(Url(query, Prefs.SearchEngine));
        }

        /// <summary>Открыть произвольный адрес (https) в браузере по умолчанию.</summary>
        public static bool OpenUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            // открываем только https-адреса: file:, случайные схемы и прочие «ссылки» не запускаем
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                return false;
            try
            {
                Process.Start(url);
                return true;
            }
            catch (Exception ex)
            {
                ErrorLog.Write("open url", ex);
                return false;
            }
        }

        /// <summary>Страница отчёта VirusTotal по хешу SHA-256.</summary>
        public static string VirusTotalUrl(string sha256)
        {
            string h = (sha256 ?? "").Trim().ToLowerInvariant();
            // в адрес идут только шестнадцатеричные символы хеша (без /, ?, # и прочего)
            if (h.Length == 0 || h.Length > 128 || !Regex.IsMatch(h, "^[0-9a-f]+$")) return "";
            return "https://www.virustotal.com/gui/file/" + h;
        }

        /// <summary>Убрать из текста личное (пути, имя пользователя, e-mail), схлопнуть пробелы и обрезать до max символов.</summary>
        public static string Scrub(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string t = s.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
            t = UserPath.Replace(t, "…");
            t = DrivePath.Replace(t, "…");
            t = BackslashPath.Replace(t, "…");
            t = Email.Replace(t, "…");
            t = Spaces.Replace(t, " ").Trim().Trim('"');
            if (max > 0 && t.Length > max)
            {
                t = t.Substring(0, max);
                int sp = t.LastIndexOf(' ');
                if (sp > max / 2) t = t.Substring(0, sp);
                t = t.Trim() + "…";
            }
            return t;
        }

        static void Add(List<string> parts, string part)
        {
            part = (part ?? "").Replace("\"", " ").Trim();
            if (part.Length == 0) return;
            if (part.IndexOf(' ') >= 0) part = "\"" + part + "\"";
            if (!parts.Contains(part)) parts.Add(part);
        }

        static string Join(List<string> parts, int max)
        {
            string q = string.Join(" ", parts.ToArray()).Trim();
            if (max > 0 && q.Length > max)
            {
                q = q.Substring(0, max);
                int sp = q.LastIndexOf(' ');
                if (sp > max / 2) q = q.Substring(0, sp);
                q = q.Trim().TrimEnd('"') + "…";
            }
            return q;
        }

        /// <summary>Запрос для строки «Диагностики»: 0 — ошибки и предупреждения, 1 — синие экраны и сбои, 2 — падающие программы, 14 — установленные программы. Пустая строка — искать нечего.</summary>
        public static string RowQuery(int mode, PcRow r)
        {
            if (r == null) return "";
            var p = new List<string>();
            if (mode == 0)
            {
                Add(p, r.Provider);
                if (r.EventId > 0) p.Add("Event ID " + r.EventId);
                string msg = Scrub(r.Message, 140);
                if (msg.Length > 0) p.Add(msg);
                else if (r.Hint.Length > 0) p.Add(Scrub(r.Hint, 100));
                return Join(p, 260);
            }
            if (mode == 1)
            {
                if (r.Provider == "dump") return "";      // имя дампа для поиска бесполезно
                if (r.Provider == "EventLog" && r.EventId == 6008)
                {
                    Add(p, "Event ID 6008");
                    Add(p, "unexpected shutdown");
                    return Join(p, 200);
                }
                if (r.Code.Length > 0 && r.Code.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                    && r.Name.IndexOf(r.Code, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Add(p, r.Name);                       // например «0x0000007E SYSTEM_THREAD_EXCEPTION_NOT_HANDLED»
                    Add(p, "BSOD");
                    return Join(p, 200);
                }
                if (r.Provider == "Application Error" || r.Provider == "Application Hang")
                {
                    Add(p, r.Name);
                    Add(p, r.Module);
                    if (r.Code.Length > 0) p.Add(r.Code);
                    Add(p, r.Provider);
                    return Join(p, 260);
                }
                Add(p, r.Name);
                Add(p, r.Provider);
                if (r.EventId > 0) p.Add("Event ID " + r.EventId);
                return Join(p, 220);
            }
            if (mode == 2)
            {
                Add(p, r.Name);
                Add(p, r.Module);
                if (r.Code.Length > 0) p.Add(r.Code);
                Add(p, r.Count > 0 || r.Code.Length > 0 ? "Application Error" : "Application Hang");
                return Join(p, 260);
            }
            if (mode == 14) return ProgramQuery(r.Name, r.Module);
            return "";
        }

        static string ExeName(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            try
            {
                string n = Path.GetFileName(path.Trim().Trim('"'));
                return n ?? "";
            }
            catch { return ""; }
        }

        /// <summary>Что это за процесс: «"имя.exe" что за процесс».</summary>
        public static string ProcessQuery(string name)
        {
            var p = new List<string>();
            string exe = ExeName(name);
            Add(p, exe.Length > 0 ? exe : name);
            return (Join(p, 120) + " " + Lang.S("что за процесс", "what is this process")).Trim();
        }

        /// <summary>Что это за служба: имя, отображаемое имя и «служба Windows».</summary>
        public static string ServiceQuery(string name, string display)
        {
            var p = new List<string>();
            Add(p, name);
            StringComparison cmp = StringComparison.OrdinalIgnoreCase;
            if (!string.IsNullOrEmpty(display) && !string.Equals(display, name, cmp)) Add(p, display);
            return (Join(p, 200) + " " + Lang.S("служба Windows", "Windows service")).Trim();
        }

        /// <summary>Что это за запись автозагрузки: имя, файл и «автозагрузка Windows».</summary>
        public static string StartupQuery(string name, string exe)
        {
            var p = new List<string>();
            Add(p, name);
            Add(p, ExeName(exe));
            return (Join(p, 200) + " " + Lang.S("автозагрузка Windows", "Windows startup")).Trim();
        }

        /// <summary>Что это за установленная программа: название, издатель и «что за программа».</summary>
        public static string ProgramQuery(string name, string publisher)
        {
            var p = new List<string>();
            Add(p, name);
            Add(p, publisher);
            return (Join(p, 200) + " " + Lang.S("что за программа", "what program is this")).Trim();
        }

        /// <summary>Что это за новая запись в «Наблюдении за изменениями» (тип: svc, auto, task, fw, drv).</summary>
        public static string ChangeQuery(string type, string name, string refName)
        {
            var p = new List<string>();
            Add(p, name);
            if (!string.IsNullOrEmpty(refName) && !string.Equals(refName, name, StringComparison.OrdinalIgnoreCase)) Add(p, refName);
            string suffix;
            switch (type)
            {
                case "svc": suffix = Lang.S("служба Windows", "Windows service"); break;
                case "auto": suffix = Lang.S("автозагрузка Windows", "Windows startup"); break;
                case "task": suffix = Lang.S("задача планировщика", "Task Scheduler"); break;
                case "fw": suffix = Lang.S("правило брандмауэра", "Windows Firewall rule"); break;
                case "drv": suffix = Lang.S("драйвер", "driver"); break;
                default: suffix = ""; break;
            }
            return (Join(p, 200) + (suffix.Length > 0 ? " " + suffix : "")).Trim();
        }
    }
}
