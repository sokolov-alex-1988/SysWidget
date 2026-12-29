// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace SysWidget
{
    /// <summary>Строка вкладки «Диагностика»: событие Windows, сбой, падающая программа или запись о медленном запуске.</summary>
    public sealed class PcRow
    {
        public DateTime Time, First;         // Time — последнее появление, First — первое (у сгруппированных)
        public int Level;                    // 1 — критическое, 2 — ошибка, 3 — предупреждение, 4 — сведения
        public int EventId, Count = 1, Hangs;
        public string Log = "", Provider = "", Kind = "", Name = "", Detail = "", Message = "", Hint = "", Ver = "", Module = "", Code = "", Path = "";
        public double Ms, Degr;              // длительность и замедление, мс (режим «Запуск»)
        public bool Private;                 // личные данные (имя ПК, пользователя, серийные номера и т. п.)
        public bool Checked;                 // галочка в таблице «Очистка диска»: входит в очистку
        public int Severity;                 // для цвета в режиме «Сбои»: 2 — серьёзно, 1 — предупреждение, 0 — обычная запись
        // оценка риска (как в процессах и обычной автозагрузке): заполняется для скрытых мест автозапуска
        public int Risk;                     // 0–100
        public string RiskWhy = "";          // объяснение оценки
        // откуда взята запись «Установленные программы» (для поиска и удаления остатков)
        public string RegHive = "";          // "HKLM" или "HKCU"
        public string RegKey = "";           // путь ключа от корня: SOFTWARE\...\Uninstall\<sub>
        public int RegView;                  // 1 — 32-битная ветка (WOW6432Node), 0 — 64-битная/обычная
        public string IconPath = "";         // DisplayIcon — откуда взять папку установки, если InstallLocation пуст
        public string ProdCode = "";         // {GUID} продукта MSI
        public bool Msi;                     // WindowsInstaller = 1
        // «Помощник»: куда ведёт двойной щелчок по строке (-1 — никуда; GoMode >= 0 — режим «Диагностики», иначе вкладка GoTab)
        public int GoTab = -1, GoMode = -1;
        // «Помощник»: действие кнопки «Обновить выбранное» ("win" — обновления Windows, "drv" — драйвер ActArg, "drvall" — все необязательные, "apps" — программы winget, "scan" — поиск драйверов устройств; пусто — открыть раздел)
        public string Act = "", ActArg = "";
        // «Скрытые точки автозапуска»: что это за запись (для совета и удаления) и где она лежит в реестре/WMI
        public string HideKind = "", Advice = "", RegName = "";
    }

    /// <summary>Одна загрузка Windows из журнала Diagnostics-Performance (событие 100), время в мс.</summary>
    public sealed class BootInfo
    {
        public DateTime Time;
        public double BootMs, PostMs, DriversMs, ServicesMs, ProfileMs, ExplorerMs;
        public int Apps;
    }

    /// <summary>Результат одного чтения журналов за выбранный период.</summary>
    public sealed class PcData
    {
        public List<PcRow> Events = new List<PcRow>();      // сгруппированные ошибки и предупреждения
        public List<PcRow> Crashes = new List<PcRow>();     // сбои системы и программ по одному
        public List<PcRow> Apps = new List<PcRow>();        // падающие программы (сводка)
        public List<PcRow> Boot = new List<PcRow>();        // замедления запуска и выключения
        public string Error = "";
        public bool BootDenied;
        public int Raw;                                     // сколько событий прочитано
        public DateTime LastBoot;
        public DateTime Stamp;
    }

    /// <summary>
    /// Чтение журналов событий Windows (System, Application, Diagnostics-Performance) без драйверов и без запуска внешних программ.
    /// Ошибки и предупреждения схлопываются по паре «источник + код», сбои разбираются по полям события.
    /// </summary>
    public static class PcDiag
    {
        const int MaxPerLog = 8000;

        static readonly Regex DataRe = new Regex("<Data(?: Name=['\"]([^'\"]*)['\"])?>([^<]*)</Data>", RegexOptions.Compiled);

        static Dictionary<string, string> DataOf(EventRecord ev)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string xml = ev.ToXml();
                int n = 0;
                foreach (Match m in DataRe.Matches(xml))
                {
                    string k = m.Groups[1].Success && m.Groups[1].Value.Length > 0 ? m.Groups[1].Value : "Data" + n;
                    n++;
                    d[k] = WebUtility.HtmlDecode(m.Groups[2].Value);
                }
            }
            catch { }
            return d;
        }

        static string Get(Dictionary<string, string> d, string key)
        {
            string v;
            return d.TryGetValue(key, out v) ? v : "";
        }

        static string Msg(EventRecord ev)
        {
            try
            {
                string s = ev.FormatDescription();
                if (!string.IsNullOrEmpty(s)) return Regex.Replace(s.Trim(), "\\s+", " ");
            }
            catch { }
            return "";
        }

        static string XpathTime(int hours)
        {
            return "TimeCreated[timediff(@SystemTime) &lt;= " + ((long)hours * 3600000L).ToString(CultureInfo.InvariantCulture) + "]";
        }

        /// <summary>Прочитать журнал; fn вызывается для каждого события (новые раньше старых). Возвращает текст ошибки или "".</summary>
        static string Each(string log, string xpath, int max, Func<EventRecord, bool> fn)
        {
            try
            {
                var q = new EventLogQuery(log, PathType.LogName, xpath.Replace("&lt;", "<"));
                q.ReverseDirection = true;
                using (var rd = new EventLogReader(q))
                {
                    int n = 0;
                    EventRecord ev;
                    while (n < max && (ev = rd.ReadEvent()) != null)
                    {
                        n++;
                        using (ev) { if (!fn(ev)) break; }
                    }
                }
                return "";
            }
            catch (UnauthorizedAccessException) { return "denied"; }
            catch (EventLogNotFoundException) { return "none"; }
            catch (EventLogException ex) { return ex.Message; }
            catch (Exception ex) { return ex.Message; }
        }

        public static string EachPublic(string log, string xpath, int max, Func<EventRecord, bool> fn) { return Each(log, xpath, max, fn); }

        /// <summary>
        /// История загрузок Windows: события 100 журнала Diagnostics-Performance (новые первыми): время загрузки,
        /// что было после входа, драйверы, службы, профиль и Проводник. Журнал доступен только администратору.
        /// error: "" — успех, "denied" — нужны права администратора, иначе текст ошибки.
        /// </summary>
        public static List<BootInfo> BootHistory(int max, out string error)
        {
            var list = new List<BootInfo>();
            error = "";
            if (max <= 0) max = 10;
            string e = Each("Microsoft-Windows-Diagnostics-Performance/Operational", "*[System[(EventID=100)]]", max, delegate(EventRecord ev)
            {
                Dictionary<string, string> d = DataOf(ev);
                var b = new BootInfo();
                b.Time = ev.TimeCreated.HasValue ? ev.TimeCreated.Value : DateTime.MinValue;
                b.BootMs = Ms(d, "BootTime");
                b.PostMs = Ms(d, "BootPostBootTime");
                b.DriversMs = Ms(d, "BootDriverInitTime");
                b.ServicesMs = Ms(d, "BootCriticalServicesInitTime");
                b.ProfileMs = Ms(d, "BootUserProfileProcessingTime");
                b.ExplorerMs = Ms(d, "BootExplorerInitTime");
                int apps;
                int.TryParse(Get(d, "BootNumStartupApps"), NumberStyles.Integer, CultureInfo.InvariantCulture, out apps);
                b.Apps = apps;
                list.Add(b);
                return true;
            });
            if (e == "denied") error = "denied";
            else if (e.Length > 0 && e != "none") error = e;
            return list;
        }

        /// <summary>Прочитать всё за период в часах. Вызывать из фонового потока.</summary>
        public static PcData Load(int hours)
        {
            var r = new PcData();
            r.Stamp = DateTime.Now;
            try { r.LastBoot = DateTime.Now - TimeSpan.FromMilliseconds(Environment.TickCount & int.MaxValue); } catch { }
            string t = XpathTime(hours);

            // ошибки и предупреждения: System и Application, сгруппированные
            var groups = new Dictionary<string, PcRow>();
            foreach (string log in new string[] { "System", "Application" })
            {
                string lg = log;
                string e = Each(lg, "*[System[(Level=1 or Level=2 or Level=3) and " + t + "]]", MaxPerLog, delegate(EventRecord ev)
                {
                    r.Raw++;
                    int lvl = ev.Level.HasValue ? ev.Level.Value : 4;
                    string key = lg + "|" + ev.ProviderName + "|" + ev.Id;
                    PcRow g;
                    DateTime tm = ev.TimeCreated.HasValue ? ev.TimeCreated.Value : DateTime.MinValue;
                    if (groups.TryGetValue(key, out g))
                    {
                        g.Count++;
                        if (tm < g.First) g.First = tm;
                        if (lvl < g.Level) g.Level = lvl;
                        return true;
                    }
                    g = new PcRow();
                    g.Time = tm; g.First = tm; g.Level = lvl; g.Log = lg;
                    g.Provider = ev.ProviderName ?? "";
                    g.EventId = ev.Id;
                    g.Message = Msg(ev);
                    g.Hint = PcHints.ForEvent(g.Provider, g.EventId);
                    groups[key] = g;
                    r.Events.Add(g);
                    return true;
                });
                if (e.Length > 0 && e != "none") r.Error = r.Error.Length > 0 ? r.Error + "; " + lg + ": " + e : lg + ": " + e;
            }

            // сбои системы
            Each("System", "*[System[(EventID=41 or EventID=6008 or EventID=1001 or EventID=1074) and " + t + "]]", MaxPerLog, delegate(EventRecord ev)
            {
                PcRow c = SystemCrash(ev);
                if (c != null) r.Crashes.Add(c);
                return true;
            });

            // сбои и зависания программ + сводка
            var apps = new Dictionary<string, PcRow>(StringComparer.OrdinalIgnoreCase);
            Each("Application", "*[System[(EventID=1000 or EventID=1002) and " + t + "]]", MaxPerLog, delegate(EventRecord ev)
            {
                string p = ev.ProviderName ?? "";
                bool crash = ev.Id == 1000 && p == "Application Error";
                bool hang = ev.Id == 1002 && p == "Application Hang";
                if (!crash && !hang) return true;
                Dictionary<string, string> d = DataOf(ev);
                var c = new PcRow();
                c.Time = ev.TimeCreated.HasValue ? ev.TimeCreated.Value : DateTime.MinValue;
                c.Provider = p; c.EventId = ev.Id; c.Log = "Application";
                c.Name = Get(d, "AppName"); c.Ver = Get(d, "AppVersion"); c.Path = Get(d, "ExeFileName");
                c.Severity = 1;
                if (crash)
                {
                    c.Kind = Lang.S("Сбой программы", "Application crash");
                    c.Module = Get(d, "ModuleName");
                    c.Code = Get(d, "ExceptionCode");
                    c.Detail = (c.Module.Length > 0 ? Lang.S("модуль ", "module ") + c.Module + "; " : "") + Lang.S("код ", "code ") + c.Code + " — " + PcHints.Exception(c.Code);
                    c.Hint = PcHints.CrashAdvice(c.Module, c.Code);
                }
                else
                {
                    c.Kind = Lang.S("Зависание программы", "Application hang");
                    c.Detail = Lang.S("программа перестала отвечать", "the program stopped responding");
                }
                r.Crashes.Add(c);
                if (c.Name.Length > 0)
                {
                    PcRow a;
                    if (!apps.TryGetValue(c.Name, out a))
                    {
                        a = new PcRow();
                        a.Name = c.Name; a.Time = c.Time; a.First = c.Time; a.Ver = c.Ver; a.Module = c.Module; a.Code = c.Code; a.Path = c.Path;
                        apps[c.Name] = a; r.Apps.Add(a);
                    }
                    if (crash) a.Count++; else a.Hangs++;
                    if (c.Time < a.First) a.First = c.Time;
                    if (a.Module.Length == 0 && c.Module.Length > 0) { a.Module = c.Module; a.Code = c.Code; }
                    if (a.Path.Length == 0 && c.Path.Length > 0) a.Path = c.Path;
                }
                return true;
            });
            foreach (PcRow a in r.Apps)
            {
                if (a.Count == 0 && a.Hangs > 0) { a.Count = 0; }
                a.Hint = PcHints.CrashAdvice(a.Module, a.Code);
            }
            r.Apps.Sort(delegate(PcRow x, PcRow y)
            {
                int c = (y.Count + y.Hangs).CompareTo(x.Count + x.Hangs);
                return c != 0 ? c : y.Time.CompareTo(x.Time);
            });

            // мини-дампы
            AddDumps(r);
            r.Crashes.Sort(delegate(PcRow x, PcRow y) { return y.Time.CompareTo(x.Time); });

            // что тормозило запуск
            string be = Each("Microsoft-Windows-Diagnostics-Performance/Operational", "*[System[(EventID=100 or EventID=101 or EventID=102 or EventID=103 or EventID=106 or EventID=109 or EventID=110 or EventID=200 or EventID=201 or EventID=202 or EventID=203) and " + t + "]]", 2000, delegate(EventRecord ev)
            {
                PcRow b = BootRow(ev);
                if (b != null) r.Boot.Add(b);
                return true;
            });
            if (be == "denied") r.BootDenied = true;
            else if (be.Length > 0 && be != "none") r.Error = r.Error.Length > 0 ? r.Error + "; boot: " + be : "boot: " + be;

            r.Events.Sort(delegate(PcRow x, PcRow y)
            {
                int c = x.Level.CompareTo(y.Level);
                if (c != 0) return c;
                c = y.Count.CompareTo(x.Count);
                return c != 0 ? c : y.Time.CompareTo(x.Time);
            });
            return r;
        }

        static PcRow SystemCrash(EventRecord ev)
        {
            string p = ev.ProviderName ?? "";
            var c = new PcRow();
            c.Time = ev.TimeCreated.HasValue ? ev.TimeCreated.Value : DateTime.MinValue;
            c.Provider = p; c.EventId = ev.Id; c.Log = "System";
            Dictionary<string, string> d = DataOf(ev);
            if (ev.Id == 41 && p == "Microsoft-Windows-Kernel-Power")
            {
                string bc = Get(d, "BugcheckCode");
                long code = 0;
                if (bc.Length > 0) long.TryParse(bc, NumberStyles.Integer, CultureInfo.InvariantCulture, out code);
                c.Severity = 2;
                if (code != 0)
                {
                    string hex = "0x" + code.ToString("X8", CultureInfo.InvariantCulture);
                    c.Kind = Lang.S("Синий экран (BSOD)", "Blue screen (BSOD)");
                    c.Name = hex + " " + PcHints.BugCheck(code);
                    c.Detail = Lang.S("Windows остановилась с ошибкой ", "Windows stopped with error ") + hex + ". " + PcHints.BugCheckAdvice(code);
                    c.Code = hex;
                }
                else
                {
                    c.Kind = Lang.S("Внезапная перезагрузка", "Unexpected restart");
                    c.Name = "Kernel-Power 41";
                    c.Detail = Lang.S("Компьютер выключился или перезагрузился без штатного завершения: пропало питание, сработала защита, система зависла или нажали кнопку питания.",
                                      "The computer shut down or restarted without a clean shutdown: power loss, protection tripped, system hang or the power button.");
                }
                return c;
            }
            if (ev.Id == 1001 && p == "Microsoft-Windows-WER-SystemErrorReporting")
            {
                string s = Msg(ev);
                c.Severity = 2;
                c.Kind = Lang.S("Отчёт о синем экране", "Blue screen report");
                c.Name = Get(d, "param1");
                if (c.Name.Length == 0) c.Name = Get(d, "Data0");
                c.Detail = s.Length > 0 ? s : "";
                string dump = Get(d, "param2");
                if (dump.Length > 0) c.Path = dump;
                return c;
            }
            if (ev.Id == 6008 && p == "EventLog")
            {
                c.Severity = 1;
                c.Kind = Lang.S("Нештатное завершение", "Unexpected shutdown");
                c.Name = Lang.S("предыдущее завершение было неожиданным", "the previous shutdown was unexpected");
                c.Detail = Msg(ev);
                return c;
            }
            if (ev.Id == 1074 && p == "User32")
            {
                c.Kind = Lang.S("Перезагрузка по команде", "Restart on request");
                string prog = Get(d, "param1");
                int sl = prog.LastIndexOfAny(new char[] { '\\', '/' });
                if (sl >= 0) prog = prog.Substring(sl + 1);
                string action = Get(d, "param5");
                string reason = Get(d, "param3");
                string user = Get(d, "param7");
                c.Name = prog;
                c.Detail = (action.Length > 0 ? action : "") + (reason.Length > 0 ? " — " + reason : "") + (user.Length > 0 ? " (" + user + ")" : "");
                return c;
            }
            return null;
        }

        static void AddDumps(PcData r)
        {
            try
            {
                string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                string dir = Path.Combine(win, "Minidump");
                if (Directory.Exists(dir))
                    foreach (string f in Directory.GetFiles(dir, "*.dmp"))
                        r.Crashes.Add(DumpRow(f, Lang.S("Мини-дамп", "Mini dump")));
                string full = Path.Combine(win, "MEMORY.DMP");
                if (File.Exists(full)) r.Crashes.Add(DumpRow(full, Lang.S("Полный дамп", "Full dump")));
            }
            catch { }
        }

        static PcRow DumpRow(string path, string kind)
        {
            var c = new PcRow();
            FileInfo fi = new FileInfo(path);
            c.Time = fi.LastWriteTime; c.Kind = kind; c.Name = fi.Name; c.Path = path; c.Provider = "dump";
            c.Detail = Lang.S("файл ", "file ") + path + ", " + (fi.Length >= 1048576 ? (fi.Length / 1048576.0).ToString("0.#", CultureInfo.CurrentCulture) + " MB" : (fi.Length / 1024) + " KB")
                + Lang.S(". Открывается в WinDbg или BlueScreenView — там видно, какой драйвер виноват.", ". Open it in WinDbg or BlueScreenView to see which driver is to blame.");
            return c;
        }

        static double Ms(Dictionary<string, string> d, string key)
        {
            double v;
            return double.TryParse(Get(d, key), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0;
        }

        static string Sec(double ms) { return (ms / 1000.0).ToString("0.#", CultureInfo.CurrentCulture) + Lang.S(" с", " s"); }

        static PcRow BootRow(EventRecord ev)
        {
            Dictionary<string, string> d = DataOf(ev);
            var b = new PcRow();
            b.Time = ev.TimeCreated.HasValue ? ev.TimeCreated.Value : DateTime.MinValue;
            b.EventId = ev.Id; b.Provider = ev.ProviderName ?? ""; b.Log = "Diagnostics-Performance";
            switch (ev.Id)
            {
                case 100:
                    b.Kind = Lang.S("Загрузка Windows", "Windows boot");
                    b.Name = Lang.S("загрузка заняла больше обычного", "boot took longer than usual");
                    b.Ms = Ms(d, "BootTime");
                    b.Degr = 0;
                    var parts = new List<string>();
                    AddPart(parts, Lang.S("ядро ", "kernel "), Ms(d, "BootKernelInitTime"));
                    AddPart(parts, Lang.S("драйверы ", "drivers "), Ms(d, "BootDriverInitTime"));
                    AddPart(parts, Lang.S("устройства ", "devices "), Ms(d, "BootDevicesInitTime"));
                    AddPart(parts, Lang.S("службы ", "services "), Ms(d, "BootCriticalServicesInitTime"));
                    AddPart(parts, Lang.S("профиль ", "profile "), Ms(d, "BootUserProfileProcessingTime"));
                    AddPart(parts, "Explorer ", Ms(d, "BootExplorerInitTime"));
                    AddPart(parts, Lang.S("после входа ", "after logon "), Ms(d, "BootPostBootTime"));
                    string apps = Get(d, "BootNumStartupApps");
                    b.Detail = string.Join(", ", parts.ToArray()) + (apps.Length > 0 && apps != "0" ? Lang.S("; программ в автозагрузке: ", "; startup programs: ") + apps : "");
                    b.Severity = 1;
                    break;
                case 101: b.Kind = Lang.S("Программа при запуске", "Program at startup"); Fill(b, d); break;
                case 102: b.Kind = Lang.S("Драйвер при запуске", "Driver at startup"); Fill(b, d); break;
                case 103: b.Kind = Lang.S("Служба при запуске", "Service at startup"); Fill(b, d); break;
                case 106: b.Kind = Lang.S("Служба/драйвер: сбой запуска", "Service/driver: start problem"); Fill(b, d); break;
                case 200:
                    b.Kind = Lang.S("Выключение Windows", "Windows shutdown");
                    b.Name = Lang.S("выключение заняло больше обычного", "shutdown took longer than usual");
                    b.Ms = Ms(d, "ShutdownTime");
                    b.Detail = "";
                    b.Severity = 1;
                    break;
                case 201: case 202: case 203:
                    b.Kind = Lang.S("Задержка выключения", "Shutdown delay"); Fill(b, d); break;
                default: b.Kind = Lang.S("Замедление запуска", "Startup slowdown") + " (" + ev.Id + ")"; Fill(b, d); break;
            }
            return b;
        }

        static void AddPart(List<string> parts, string label, double ms)
        {
            if (ms >= 500) parts.Add(label + Sec(ms));
        }

        static void Fill(PcRow b, Dictionary<string, string> d)
        {
            string n = Get(d, "FriendlyName");
            if (n.Length == 0) n = Get(d, "Name");
            if (n.Length == 0) n = Get(d, "FileName");
            b.Name = n;
            b.Ms = Ms(d, "TotalTime");
            b.Degr = Ms(d, "DegradationTime");
            string path = Get(d, "Path");
            string name2 = Get(d, "Name");
            b.Detail = (name2.Length > 0 && name2 != n ? name2 : "") + (path.Length > 0 ? (name2.Length > 0 && name2 != n ? "; " : "") + path : "");
            b.Path = path;
            b.Severity = b.Degr > 0 ? 1 : 0;
        }
    }

    /// <summary>Пояснения к известным событиям, кодам синего экрана и исключениям. Только то, в чём можно быть уверенным.</summary>
    public static class PcHints
    {
        static readonly Dictionary<string, string> Ev = Build();

        static Dictionary<string, string> Build()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            d["Microsoft-Windows-Kernel-Power|41"] = Lang.S("Компьютер перезагрузился без штатного выключения: питание, перегрев, синий экран или зависание. Смотрите режим «Сбои».", "The computer restarted without a clean shutdown: power, overheating, a blue screen or a hang. See the “Crashes” mode.");
            d["EventLog|6008"] = Lang.S("Предыдущее выключение было неожиданным (пропало питание или система упала).", "The previous shutdown was unexpected (power loss or a system crash).");
            d["Microsoft-Windows-WHEA-Logger|17"] = Lang.S("Аппаратная ошибка (PCIe/процессор/память), исправленная системой. Частые повторы — повод проверить железо и драйверы.", "A hardware error (PCIe/CPU/memory) corrected by the system. Frequent repeats are a reason to check hardware and drivers.");
            d["Microsoft-Windows-WHEA-Logger|18"] = Lang.S("Фатальная аппаратная ошибка процессора или шины. Проверьте температуру, разгон и питание.", "A fatal hardware error of the CPU or bus. Check temperature, overclocking and power.");
            d["Microsoft-Windows-WHEA-Logger|19"] = Lang.S("Исправленная аппаратная ошибка процессора. Единичные случаи безвредны.", "A corrected CPU hardware error. Isolated cases are harmless.");
            d["Microsoft-Windows-WHEA-Logger|20"] = Lang.S("Исправленная аппаратная ошибка PCIe. Единичные случаи безвредны.", "A corrected PCIe hardware error. Isolated cases are harmless.");
            d["disk|7"] = Lang.S("Ошибка чтения блока на диске (плохой сектор). Проверьте состояние диска и сделайте резервную копию.", "A bad block was read from the disk. Check the disk health and make a backup.");
            d["disk|11"] = Lang.S("Контроллер диска сообщил об ошибке. Проверьте кабель и диск, сделайте резервную копию.", "The disk controller reported an error. Check the cable and the disk, make a backup.");
            d["disk|15"] = Lang.S("Диск временно недоступен. Проверьте питание и кабель.", "The disk was temporarily unavailable. Check power and the cable.");
            d["disk|51"] = Lang.S("Ошибка во время обмена с диском. При повторах проверьте диск и кабель.", "An error during paging I/O. If it repeats, check the disk and the cable.");
            d["disk|153"] = Lang.S("Операция ввода-вывода диска была повторена: возможна неисправность диска или кабеля.", "A disk I/O operation was retried: the disk or cable may be faulty.");
            d["Ntfs|55"] = Lang.S("Файловая система тома повреждена. Запустите проверку диска (chkdsk).", "The volume file system is corrupted. Run a disk check (chkdsk).");
            d["Ntfs|98"] = Lang.S("Том был проверен и исправлен автоматически.", "The volume was checked and repaired automatically.");
            d["Ntfs|140"] = Lang.S("Не удалось записать данные: возможна проблема с диском.", "Failed to write data: a possible disk problem.");
            d["volmgr|161"] = Lang.S("Не удалось создать файл дампа памяти. Проверьте файл подкачки и свободное место на системном диске.", "Could not create a memory dump file. Check the page file and free space on the system drive.");
            d["volmgr|162"] = Lang.S("Не удалось создать файл дампа памяти (настройка дампа).", "Could not create a memory dump file (dump settings).");
            d["Display|4101"] = Lang.S("Видеодрайвер перестал отвечать и был восстановлен. Обновите драйвер видеокарты.", "The video driver stopped responding and was recovered. Update the graphics driver.");
            d["Service Control Manager|7000"] = Lang.S("Служба не запустилась. Название — в сообщении; откройте вкладку «Службы».", "A service failed to start. Its name is in the message; open the “Services” tab.");
            d["Service Control Manager|7001"] = Lang.S("Служба не запустилась из-за зависимости от другой службы.", "A service failed to start because of a dependency.");
            d["Service Control Manager|7009"] = Lang.S("Служба не успела запуститься за отведённое время (по умолчанию 30 секунд).", "A service did not start in the allotted time (30 seconds by default).");
            d["Service Control Manager|7011"] = Lang.S("Служба не ответила на запрос вовремя.", "A service did not respond to a request in time.");
            d["Service Control Manager|7023"] = Lang.S("Служба завершилась с ошибкой.", "A service terminated with an error.");
            d["Service Control Manager|7031"] = Lang.S("Служба неожиданно остановилась (Windows может её перезапустить).", "A service terminated unexpectedly (Windows may restart it).");
            d["Service Control Manager|7034"] = Lang.S("Служба неожиданно остановилась и не была перезапущена.", "A service terminated unexpectedly and was not restarted.");
            d["Microsoft-Windows-DistributedCOM|10016"] = Lang.S("Обычно безвредно: программа не получила разрешение на запуск компонента COM. Можно игнорировать.", "Usually harmless: an application was denied permission to start a COM component. Can be ignored.");
            d["DCOM|10016"] = d["Microsoft-Windows-DistributedCOM|10016"];
            d["Application Error|1000"] = Lang.S("Программа аварийно завершилась. Подробности — в режиме «Сбои».", "A program crashed. Details are in the “Crashes” mode.");
            d["Application Hang|1002"] = Lang.S("Программа перестала отвечать. Подробности — в режиме «Сбои».", "A program stopped responding. Details are in the “Crashes” mode.");
            d[".NET Runtime|1026"] = Lang.S("Приложение .NET завершилось с необработанным исключением.", "A .NET application ended with an unhandled exception.");
            d["Microsoft-Windows-Resource-Exhaustion-Detector|2004"] = Lang.S("Не хватало виртуальной памяти. Закройте тяжёлые программы или увеличьте файл подкачки.", "Virtual memory was running out. Close heavy programs or enlarge the page file.");
            d["Microsoft-Windows-WindowsUpdateClient|20"] = Lang.S("Обновление Windows не установилось. Код — в сообщении.", "A Windows update failed to install. The code is in the message.");
            d["Microsoft-Windows-WindowsUpdateClient|25"] = Lang.S("Не удалось выполнить поиск обновлений Windows.", "The Windows Update search failed.");
            d["Microsoft-Windows-DNS-Client|1014"] = Lang.S("DNS-сервер не ответил вовремя. Проверьте сеть и DNS (вкладка «Сеть»).", "The DNS server did not respond in time. Check the network and DNS (“Network” tab).");
            d["Tcpip|4227"] = Lang.S("Закончились локальные порты TCP: слишком много соединений у одной программы.", "Local TCP ports ran out: too many connections from one program.");
            d["Microsoft-Windows-Time-Service|134"] = Lang.S("Не удалось синхронизировать время с сервером.", "Time synchronization with the server failed.");
            d["Microsoft-Windows-Kernel-Power|137"] = Lang.S("Система не смогла перейти в нужное состояние питания.", "The system could not enter the requested power state.");
            d["Microsoft-Windows-Kernel-Processor-Power|37"] = Lang.S("Процессор работает на сниженной частоте: проверьте питание и температуру.", "The processor runs below its maximum frequency: check power and temperature.");
            d["Schannel|36887"] = Lang.S("Сервер прислал сообщение TLS-оповещения. Обычно безвредно.", "A TLS alert was received. Usually harmless.");
            d["Schannel|36871"] = Lang.S("Не удалось создать учётные данные TLS: проблема с сертификатом или настройкой шифрования.", "Failed to create TLS credentials: a certificate or cipher setup problem.");
            return d;
        }

        public static string ForEvent(string provider, int id)
        {
            string h;
            return Ev.TryGetValue(provider + "|" + id, out h) ? h : "";
        }

        static readonly Dictionary<long, string> Bug = new Dictionary<long, string>
        {
            { 0x0A, "IRQL_NOT_LESS_OR_EQUAL" }, { 0x1A, "MEMORY_MANAGEMENT" }, { 0x1E, "KMODE_EXCEPTION_NOT_HANDLED" },
            { 0x3B, "SYSTEM_SERVICE_EXCEPTION" }, { 0x50, "PAGE_FAULT_IN_NONPAGED_AREA" }, { 0x7A, "KERNEL_DATA_INPAGE_ERROR" },
            { 0x7B, "INACCESSIBLE_BOOT_DEVICE" }, { 0x7E, "SYSTEM_THREAD_EXCEPTION_NOT_HANDLED" }, { 0x9A, "SYSTEM_LICENSE_VIOLATION" },
            { 0x9C, "MACHINE_CHECK_EXCEPTION" }, { 0x9F, "DRIVER_POWER_STATE_FAILURE" }, { 0xC2, "BAD_POOL_CALLER" },
            { 0xD1, "DRIVER_IRQL_NOT_LESS_OR_EQUAL" }, { 0xEF, "CRITICAL_PROCESS_DIED" }, { 0xF4, "CRITICAL_OBJECT_TERMINATION" },
            { 0x101, "CLOCK_WATCHDOG_TIMEOUT" }, { 0x109, "CRITICAL_STRUCTURE_CORRUPTION" }, { 0x116, "VIDEO_TDR_FAILURE" },
            { 0x117, "VIDEO_TDR_TIMEOUT_DETECTED" }, { 0x124, "WHEA_UNCORRECTABLE_ERROR" }, { 0x133, "DPC_WATCHDOG_VIOLATION" },
            { 0x139, "KERNEL_SECURITY_CHECK_FAILURE" }, { 0x13A, "KERNEL_MODE_HEAP_CORRUPTION" }, { 0x154, "UNEXPECTED_STORE_EXCEPTION" },
            { 0x1CA, "SYNTHETIC_WATCHDOG_TIMEOUT" }
        };

        public static string BugCheck(long code)
        {
            string s;
            return Bug.TryGetValue(code, out s) ? s : "";
        }

        public static string BugCheckAdvice(long code)
        {
            switch (code)
            {
                case 0x1A: case 0x50: case 0x7A: case 0x154:
                    return Lang.S("Чаще всего виноваты оперативная память или диск: проверьте память (Средство проверки памяти Windows) и состояние диска.", "Most often RAM or the disk is to blame: run the Windows Memory Diagnostic and check the disk health.");
                case 0xD1: case 0x0A: case 0x1E: case 0x3B: case 0x7E: case 0xC2: case 0x139:
                    return Lang.S("Обычно ошибка драйвера: вспомните, какой драйвер или устройство установили незадолго до сбоя; откройте мини-дамп в WinDbg или BlueScreenView.", "Usually a driver error: recall which driver or device was installed shortly before; open the mini dump in WinDbg or BlueScreenView.");
                case 0x9F:
                    return Lang.S("Драйвер не успел перевести устройство в режим сна/пробуждения: обновите драйверы, проверьте настройки питания USB и сети.", "A driver failed to handle sleep/wake: update drivers and check USB and network power settings.");
                case 0x116: case 0x117:
                    return Lang.S("Видеодрайвер перестал отвечать: обновите или переустановите драйвер видеокарты, проверьте температуру.", "The video driver stopped responding: update or reinstall the graphics driver and check temperature.");
                case 0x124: case 0x9C:
                    return Lang.S("Аппаратная ошибка процессора или шины: проверьте температуру, питание, разгон; обновите BIOS.", "A hardware error of the CPU or bus: check temperature, power, overclocking; update the BIOS.");
                case 0x133: case 0x101: case 0x1CA:
                    return Lang.S("Процессор или драйвер завис: обновите драйверы (диск, сеть, видео) и BIOS.", "A CPU or driver hang: update drivers (disk, network, video) and the BIOS.");
                case 0xEF: case 0xF4:
                    return Lang.S("Завершился критический процесс Windows: возможны повреждение системных файлов (sfc /scannow) или проблема диска.", "A critical Windows process ended: system files may be corrupted (sfc /scannow) or the disk has a problem.");
                case 0x7B:
                    return Lang.S("Windows не нашла загрузочный диск: проверьте режим диска в BIOS (AHCI/RAID) и кабель.", "Windows could not find the boot disk: check the disk mode in the BIOS (AHCI/RAID) and the cable.");
            }
            return Lang.S("Код можно найти в справке Microsoft по «проверке ошибок» (bug check).", "Look the code up in Microsoft's bug check reference.");
        }

        public static string Exception(string code)
        {
            switch ((code ?? "").ToLowerInvariant().TrimStart('0', 'x'))
            {
                case "c0000005": return Lang.S("нарушение доступа к памяти", "memory access violation");
                case "c0000409": return Lang.S("повреждение стека / аварийное завершение", "stack corruption / fail-fast");
                case "c0000374": return Lang.S("повреждение кучи", "heap corruption");
                case "c0000142": return Lang.S("не удалось инициализировать библиотеку", "DLL initialization failed");
                case "c0000135": return Lang.S("не найдена библиотека (DLL)", "a DLL was not found");
                case "c000007b": return Lang.S("несовместимая разрядность библиотеки (32/64)", "incompatible DLL bitness (32/64)");
                case "c00000fd": return Lang.S("переполнение стека", "stack overflow");
                case "c0000094": return Lang.S("деление на ноль", "integer divide by zero");
                case "c000001d": return Lang.S("недопустимая инструкция процессора", "illegal CPU instruction");
                case "80000003": return Lang.S("точка останова", "breakpoint");
                case "e0434352": return Lang.S("необработанное исключение .NET", "unhandled .NET exception");
                case "e06d7363": return Lang.S("необработанное исключение C++", "unhandled C++ exception");
                case "c0000017": case "c000012d": return Lang.S("не хватило памяти", "out of memory");
            }
            return Lang.S("исключение", "exception");
        }

        public static string CrashAdvice(string module, string code)
        {
            string c = (code ?? "").ToLowerInvariant().TrimStart('0', 'x');
            if (c == "c0000135" || c == "c000007b") return Lang.S("Переустановите программу или пакеты Visual C++ Redistributable.", "Reinstall the program or the Visual C++ Redistributable packages.");
            if (c == "c0000017" || c == "c000012d") return Lang.S("Не хватало памяти: закройте лишние программы, проверьте файл подкачки.", "Memory ran out: close extra programs and check the page file.");
            if (c == "c0000005" || c == "c0000374" || c == "c0000409") return Lang.S("Если сбой повторяется у одной программы — обновите её или переустановите; если у разных — проверьте оперативную память.", "If it repeats in one program, update or reinstall it; if in different ones, check the RAM.");
            if (c == "e0434352") return Lang.S("Ошибка в самой программе (.NET). Обновите её; детали обычно в её собственном журнале.", "A bug in the program itself (.NET). Update it; details are usually in its own log.");
            return "";
        }
    }
}
