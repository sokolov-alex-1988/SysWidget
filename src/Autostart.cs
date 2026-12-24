// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace SysWidget
{
    /// <summary>Одна запись автозагрузки.</summary>
    public sealed class StartupItem
    {
        public string Name = "";
        public string Command = "";
        public string Exe = "";
        public string Company = "";
        public string Source = "";          // человекочитаемый источник
        public int Kind;                    // 0 — реестр HKCU, 1 — реестр HKLM, 2 — папка пользователя, 3 — общая папка, 4 — задача планировщика, 5 — служба
        public string Approval = "";        // подраздел StartupApproved (Run, Run32, StartupFolder)
        public string RegName = "";         // имя значения или файла для StartupApproved
        public bool Enabled = true;
        public bool CanToggle;
        public string Lock = "";            // почему нельзя переключить
        public bool IsSelf;                 // это сам виджет
        public string Ref = "";           // для задач и служб: имя задачи/службы
        public int DelayMode;               // 0 — без задержки, 1 — запуск отложен виджетом, 2 — задержка в триггере задачи, 3 — служба с отложенным запуском
        public int DelaySec;                // задержка, с (у службы 0 — решает Windows)
        public bool Running;
        public double CpuPct;               // средняя загрузка ЦП за время жизни процессов, % одного ядра
        public double MemMB;
        public int Impact;                  // 0 — не запущено, 1 — низкое, 2 — среднее, 3 — высокое
    }

    /// <summary>
    /// Что запускается при входе в Windows. Читает автозагрузку без прав администратора:
    /// реестр Run (HKCU и HKLM) и папки «Автозагрузка». Отключение своей записи — как в диспетчере
    /// задач: запись остаётся на месте, в StartupApproved (HKCU) ставится флаг «выключено»;
    /// включение возвращает флаг обратно. Записи «для всех пользователей» только показываются.
    /// «Влияние» — оценка по тому, сколько сейчас потребляют запущенные процессы этой записи
    /// (память и средняя загрузка ЦП за время жизни), а не замер времени загрузки Windows.
    /// </summary>
    public static class Autostart
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string AppKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

        public static List<StartupItem> Items = new List<StartupItem>();
        public static DateTime Checked = DateTime.MinValue;
        public static volatile bool Busy;

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool QueryFullProcessImageNameW(IntPtr h, int flags, StringBuilder sb, ref int size);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr h);

        /// <summary>Найдены записи, которых не было при прошлых проверках (вызывается из фонового потока).</summary>
        public static event Action<List<StartupItem>> NewFound;

        static readonly object KnownLock = new object();

        static string KeyOf(StartupItem s) { return s.Kind + "|" + s.Name + "|" + s.Command; }

        /// <summary>
        /// Сравнить с запомненным списком (autostart-known.txt). Первый запуск только запоминает всё как есть,
        /// без уведомлений. Запись, пропавшая и вернувшаяся, считается новой.
        /// </summary>
        static void DetectNew(List<StartupItem> list)
        {
            if (list.Count == 0) return;
            lock (KnownLock)
            {
                string file = AppPaths.File_("autostart-known.txt");
                bool first = !File.Exists(file);
                var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!first)
                    foreach (string line in File.ReadAllLines(file, Encoding.UTF8))
                        if (line.Length > 0) known.Add(line);

                var fresh = new List<StartupItem>();
                var now = new List<string>();
                foreach (StartupItem it in list)
                {
                    string k = KeyOf(it).Replace("\r", " ").Replace("\n", " ");
                    now.Add(k);
                    if (!first && !it.IsSelf && !known.Contains(k)) fresh.Add(it);
                }
                // список накопительный: сканы идут и с правами администратора, и без них (задачи планировщика обычному
                // процессу видны не все), и запись, которой при очередном скане не видно, не должна позже стать «новой»
                foreach (string k in now) known.Add(k);
                string[] keep = new string[known.Count];
                known.CopyTo(keep);
                AtomicFile.WriteAllText(file, keep.Length == 0 ? "" : string.Join("\r\n", keep) + "\r\n");
                if (fresh.Count > 0)
                {
                    Action<List<StartupItem>> h = NewFound;
                    if (h != null) h(fresh);
                }
            }
        }

        /// <summary>Просканировать в фоне; по готовности вызвать done (из фонового потока).</summary>
        static readonly List<Action> Waiters = new List<Action>();

        public static void Run(Action done)
        {
            // скан уже идёт (его мог запустить другой экран): не запускаем второй, а ждём конца этого и сообщаем всем ожидающим
            lock (Waiters)
            {
                if (Busy) { if (done != null) Waiters.Add(done); return; }
                Busy = true;
            }
            Thread t = new Thread((ThreadStart)delegate
            {
                try
                {
                    List<StartupItem> list = Scan();
                    Items = list;
                    Checked = DateTime.Now;
                    try { DetectNew(list); } catch (Exception ex) { ErrorLog.Write("autostart new", ex); }
                }
                catch (Exception ex) { ErrorLog.Write("autostart scan", ex); }
                finally
                {
                    lock (Waiters) { Busy = false; }
                }
                var all = new List<Action>();
                if (done != null) all.Add(done);
                lock (Waiters) { all.AddRange(Waiters); Waiters.Clear(); }
                foreach (Action a in all) { try { a(); } catch (Exception ex) { ErrorLog.Write("autostart waiter", ex); } }
            });
            t.IsBackground = true;
            t.Start();
        }

        static List<StartupItem> Scan()
        {
            var list = new List<StartupItem>();
            var seen = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

            // реестр: HKCU
            ReadRun(list, seen, Registry.CurrentUser, RegistryView.Default, 0, "Run", Lang.S("Реестр, пользователь", "Registry, current user"));

            // реестр: HKLM (64- и 32-битный разделы)
            foreach (RegistryView view in new RegistryView[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using (RegistryKey lm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                        ReadRun(list, seen, lm, view, 1, view == RegistryView.Registry32 ? "Run32" : "Run",
                            Lang.S("Реестр, все пользователи", "Registry, all users"));
                }
                catch { }
            }

            // папки «Автозагрузка»
            ReadFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.Startup), 2,
                Lang.S("Папка «Автозагрузка»", "Startup folder"));
            ReadFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), 3,
                Lang.S("Папка «Автозагрузка», все пользователи", "Startup folder, all users"));

            ReadTasks(list);
            ReadServices(list);

            string self = "";
            try { self = System.Reflection.Assembly.GetExecutingAssembly().Location; } catch { }

            // процессы: путь → сумма
            var usage = ProcessUsage();

            foreach (StartupItem it in list)
            {
                it.IsSelf = self.Length > 0 && string.Equals(it.Exe, self, StringComparison.OrdinalIgnoreCase);
                it.CanToggle = !it.IsSelf && (it.Kind == 0 || it.Kind == 2 || AdminMode.IsElevated);
                if (it.Kind <= 3)
                {
                    DelayedEntry de = DelayedStart.Find(it);
                    if (de != null) { it.DelayMode = 1; it.DelaySec = de.Sec; it.Enabled = true; }     // исходная запись отключена нами, запуск — через виджет
                }
                if (it.IsSelf) it.Lock = Lang.S("это виджет — «Запускать при входе» в меню", "this widget — use “Run at sign-in” in the menu");
                else if (!it.CanToggle) it.Lock = Lang.S("нужны права администратора — включите режим администратора в Настройки → Система", "administrator rights are required — turn on administrator mode in Settings → System");

                it.Company = CompanyOf(it.Exe);

                double[] u = FindUsage(usage, it.Exe);
                if (u != null)
                {
                    it.Running = true;
                    it.MemMB = u[1] / (1024.0 * 1024.0);
                    double life = Math.Max(30, u[2]);
                    it.CpuPct = u[0] / life * 100.0;
                    it.Impact = it.MemMB >= 300 || it.CpuPct >= 3 ? 3
                              : it.MemMB >= 100 || it.CpuPct >= 0.5 ? 2 : 1;
                }
            }

            list.Sort(delegate(StartupItem a, StartupItem b)
            {
                int ea = a.Enabled ? 1 : 0, eb = b.Enabled ? 1 : 0;
                if (ea != eb) return eb.CompareTo(ea);
                if (a.Impact != b.Impact) return b.Impact.CompareTo(a.Impact);
                return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            });
            return list;
        }

        static void ReadRun(List<StartupItem> list, Dictionary<string, bool> seen, RegistryKey root,
                            RegistryView view, int kind, string approvalSub, string source)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(RunKey))
                {
                    if (k == null) return;
                    foreach (string name in k.GetValueNames())
                    {
                        string cmd = Convert.ToString(k.GetValue(name));
                        if (string.IsNullOrEmpty(name) || cmd == null || cmd.Trim().Length == 0) continue;
                        string key = name + "|" + cmd;
                        if (seen.ContainsKey(key)) continue;
                        seen[key] = true;

                        var it = new StartupItem();
                        it.Name = name;
                        it.Command = cmd;
                        it.Exe = ExeOf(cmd);
                        it.Source = source;
                        it.Kind = kind;
                        it.RegName = name;
                        it.Approval = approvalSub;
                        it.Enabled = IsEnabled(approvalSub, name);
                        list.Add(it);
                    }
                }
            }
            catch (Exception ex) { ErrorLog.Write("autostart registry", ex); }
        }

        static void ReadFolder(List<StartupItem> list, string dir, int kind, string source)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
                foreach (string f in Directory.GetFiles(dir))
                {
                    string file = Path.GetFileName(f);
                    if (string.Equals(file, "desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    var it = new StartupItem();
                    it.Name = Path.GetFileNameWithoutExtension(f);
                    it.RegName = file;
                    it.Kind = kind;
                    it.Source = source;
                    string target = f, args = "";
                    if (f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) Utils.LnkInfo(f, out target, out args);
                    if (target.Length == 0) target = f;
                    it.Exe = target;
                    it.Command = args.Length > 0 ? "\"" + target + "\" " + args : target;
                    it.Approval = "StartupFolder";
                    it.Enabled = IsEnabled("StartupFolder", file);
                    list.Add(it);
                }
            }
            catch (Exception ex) { ErrorLog.Write("autostart folder", ex); }
        }

        /// <summary>Флаг из StartupApproved: первый байт, младший бит — «выключено». Приоритет у пользователя.</summary>
        static bool IsEnabled(string sub, string name)
        {
            bool? v = Approved(Registry.CurrentUser, sub, name);
            if (v == null) v = Approved(Registry.LocalMachine, sub, name);
            return v == null || v.Value;
        }

        static bool? Approved(RegistryKey root, string sub, string name)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(AppKey + sub))
                {
                    if (k == null) return null;
                    byte[] b = k.GetValue(name) as byte[];
                    if (b == null || b.Length == 0) return null;
                    return (b[0] & 1) == 0;
                }
            }
            catch { return null; }
        }

        /// <summary>Включить или выключить запись. Пустая строка — успех, иначе текст ошибки.</summary>
        public static string SetEnabled(StartupItem it, bool enable)
        {
            if (!it.CanToggle) return it.Lock;
            if (it.DelayMode == 1) { DelayedStart.Forget(it); it.DelayMode = 0; it.DelaySec = 0; }
            try
            {
                if (it.Kind == 4) SetTask(it.Ref, enable);
                else if (it.Kind == 5) SetService(it.Ref, enable);
                else
                {
                    bool machine = it.Kind == 1 || it.Kind == 3;
                    RegistryKey root = machine ? Registry.LocalMachine : Registry.CurrentUser;
                    string sub = it.Approval.Length > 0 ? it.Approval : (it.Kind == 0 ? "Run" : "StartupFolder");
                    using (RegistryKey k = root.CreateSubKey(AppKey + sub))
                    {
                        byte[] b = new byte[12];
                        if (enable) b[0] = 2;
                        else
                        {
                            b[0] = 3;
                            BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(b, 4);
                        }
                        k.SetValue(it.RegName, b, RegistryValueKind.Binary);
                    }
                    // значение пользователя в HKCU перекрывает общее: убираем его, чтобы не мешало
                    if (machine)
                    {
                        try
                        {
                            using (RegistryKey u = Registry.CurrentUser.OpenSubKey(AppKey + sub, true))
                                if (u != null) u.DeleteValue(it.RegName, false);
                        }
                        catch { }
                    }
                }
                it.Enabled = enable;
                return "";
            }
            catch (Exception ex)
            {
                ErrorLog.Write("autostart toggle", ex);
                return ex.Message;
            }
        }

        // ------------------------------------------------------------ задачи планировщика

        static void ReadTasks(List<StartupItem> list)
        {
            try
            {
                Type st = Type.GetTypeFromProgID("Schedule.Service");
                if (st == null) return;
                dynamic svc = Activator.CreateInstance(st);
                svc.Connect();
                WalkFolder(svc.GetFolder("\\"), list);
            }
            catch (Exception ex) { ErrorLog.Write("autostart tasks", ex); }
        }

        static void WalkFolder(dynamic folder, List<StartupItem> list)
        {
            string fp = "";
            try { fp = (string)folder.Path; } catch { }
            if (fp.StartsWith("\\Microsoft", StringComparison.OrdinalIgnoreCase)) return;   // встроенные задачи Windows
            try
            {
                foreach (dynamic task in folder.GetTasks(1))      // 1 — включая скрытые
                {
                    try
                    {
                        dynamic def = task.Definition;
                        bool logon = false, boot = false;
                        int delay = 0;
                        foreach (dynamic trg in def.Triggers)
                        {
                            int ty = (int)trg.Type;
                            if (ty == 9 || ty == 8)
                            {
                                if (ty == 9) logon = true;            // TASK_TRIGGER_LOGON
                                else boot = true;                     // TASK_TRIGGER_BOOT
                                int d = IsoSeconds(Convert.ToString(trg.Delay));
                                if (d > delay) delay = d;
                            }
                        }
                        if (!logon && !boot) continue;
                        string cmd = "", args = "";
                        foreach (dynamic a in def.Actions)
                        {
                            if ((int)a.Type != 0) continue;       // только запуск программы
                            cmd = Convert.ToString(a.Path);
                            args = Convert.ToString(a.Arguments);
                            break;
                        }
                        if (string.IsNullOrEmpty(cmd)) continue;
                        var it = new StartupItem();
                        it.Name = Convert.ToString(task.Name);
                        it.Ref = Convert.ToString(task.Path);
                        it.Command = (cmd + " " + args).Trim();
                        it.Exe = ExeOf(cmd);
                        it.Kind = 4;
                        it.Source = Lang.S("Планировщик, ", "Task Scheduler, ") + (logon ? Lang.S("при входе", "at sign-in") : Lang.S("при загрузке", "at startup"));
                        it.Enabled = (bool)task.Enabled;
                        if (delay > 0) { it.DelayMode = 2; it.DelaySec = delay; }
                        list.Add(it);
                    }
                    catch { }
                }
                foreach (dynamic sub in folder.GetFolders(0)) WalkFolder(sub, list);
            }
            catch { }
        }

        static void SetTask(string path, bool enable)
        {
            Type st = Type.GetTypeFromProgID("Schedule.Service");
            dynamic svc = Activator.CreateInstance(st);
            svc.Connect();
            dynamic task = svc.GetFolder("\\").GetTask(path);
            task.Enabled = enable;
        }

        // ------------------------------------------------------------ службы

        static void ReadServices(List<StartupItem> list)
        {
            try
            {
                string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                using (var s = new System.Management.ManagementObjectSearcher("SELECT Name,DisplayName,PathName,StartMode,DelayedAutoStart FROM Win32_Service WHERE StartMode='Auto' OR StartMode='Disabled'"))
                using (var c = s.Get())
                    foreach (System.Management.ManagementObject o in c)
                    {
                        using (o)
                        {
                            string cmd = Convert.ToString(o["PathName"]) ?? "";
                            string exe = ExeOf(cmd);
                            if (exe.Length == 0 || exe.StartsWith(win, StringComparison.OrdinalIgnoreCase)) continue;    // только сторонние
                            string co = CompanyOf(exe);
                            if (co.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            var it = new StartupItem();
                            it.Ref = Convert.ToString(o["Name"]);
                            it.Name = Convert.ToString(o["DisplayName"]);
                            if (string.IsNullOrEmpty(it.Name)) it.Name = it.Ref;
                            it.Command = cmd;
                            it.Exe = exe;
                            it.Kind = 5;
                            it.Source = Lang.S("Служба, автозапуск", "Service, automatic");
                            it.Enabled = !string.Equals(Convert.ToString(o["StartMode"]), "Disabled", StringComparison.OrdinalIgnoreCase);
                            try { if (o["DelayedAutoStart"] != null && Convert.ToBoolean(o["DelayedAutoStart"])) it.DelayMode = 3; } catch { }
                            list.Add(it);
                        }
                    }
            }
            catch (Exception ex) { ErrorLog.Write("autostart services", ex); }
        }

        /// <summary>Длительность ISO 8601 из триггера задачи («PT30S», «PT1M30S», «PT2H») в секундах; 0 — нет.</summary>
        static int IsoSeconds(string iso)
        {
            if (string.IsNullOrEmpty(iso) || !iso.StartsWith("P", StringComparison.OrdinalIgnoreCase)) return 0;
            int total = 0, num = 0;
            bool time = false;
            foreach (char ch in iso.Substring(1))
            {
                if (ch == 'T' || ch == 't') { time = true; continue; }
                if (ch >= '0' && ch <= '9') { num = num * 10 + (ch - '0'); continue; }
                char u = char.ToUpperInvariant(ch);
                if (u == 'D') total += num * 86400;
                else if (u == 'H' && time) total += num * 3600;
                else if (u == 'M' && time) total += num * 60;
                else if (u == 'S' && time) total += num;
                num = 0;
            }
            return total;
        }

        /// <summary>
        /// Задать задержку запуска. sec &gt; 0 — отложить, 0 — вернуть обычный запуск. Реестр и папки — силами виджета (DelayedStart),
        /// задача — задержка в триггере «при входе» или «при загрузке», служба — «автоматически (отложенный запуск)».
        /// Пустая строка — успех, иначе причина.
        /// </summary>
        public static string SetDelay(StartupItem it, int sec)
        {
            try
            {
                if (it.Kind <= 3)
                {
                    if (sec > 0) { string err = DelayedStart.Add(it, sec); if (err.Length == 0) { it.DelayMode = 1; it.DelaySec = sec; it.Enabled = true; } return err; }
                    if (it.DelayMode == 1) return SetEnabled(it, true);
                    return "";
                }
                if (it.Kind == 4)
                {
                    string err = AdminMode.IsElevated ? TaskDelayOp(it.Ref, sec) : AdminHelper.RunTaskDelay(it.Ref, sec);
                    if (err.Length > 0) return err;
                    it.DelayMode = sec > 0 ? 2 : 0; it.DelaySec = sec;
                    return "";
                }
                if (it.Kind == 5)
                {
                    string mode = sec > 0 ? "delayed-auto" : "auto";
                    string err = AdminMode.IsElevated ? ServiceModeOp(it.Ref, mode) : AdminHelper.RunServiceMode(it.Ref, mode);
                    if (err.Length > 0) return err;
                    it.DelayMode = sec > 0 ? 3 : 0; it.DelaySec = 0;
                    return "";
                }
                return "";
            }
            catch (Exception ex)
            {
                ErrorLog.Write("autostart delay", ex);
                return ex.Message;
            }
        }

        /// <summary>Задержка триггера задачи для помощника: пустая строка — успех, иначе причина.</summary>
        internal static string TaskDelayOp(string path, int sec)
        {
            try { SetTaskDelay(path, sec); return ""; }
            catch (Exception ex) { ErrorLog.Write("task delay " + path, ex); return ex.Message; }
        }

        /// <summary>Режим запуска службы (auto / delayed-auto) для помощника: пустая строка — успех, иначе причина.</summary>
        internal static string ServiceModeOp(string name, string mode)
        {
            if (mode != "auto" && mode != "delayed-auto") return Lang.S("Неверный режим службы.", "Bad service mode.");
            try { SetServiceMode(name, mode); return ""; }
            catch (Exception ex) { ErrorLog.Write("service mode " + name, ex); return ex.Message; }
        }

        static void SetTaskDelay(string path, int sec)
        {
            Type st = Type.GetTypeFromProgID("Schedule.Service");
            dynamic svc = Activator.CreateInstance(st);
            svc.Connect();
            dynamic root = svc.GetFolder("\\");
            dynamic task = root.GetTask(path);
            dynamic def = task.Definition;
            bool any = false;
            foreach (dynamic trg in def.Triggers)
            {
                int ty = (int)trg.Type;
                if (ty != 8 && ty != 9) continue;
                trg.Delay = sec > 0 ? "PT" + sec + "S" : "";
                any = true;
            }
            if (!any) throw new Exception(Lang.S("У задачи нет триггера «при входе» или «при загрузке».", "The task has no sign-in or startup trigger."));
            int slash = path.LastIndexOf('\\');
            string dir = slash > 0 ? path.Substring(0, slash) : "\\";
            string name = slash >= 0 ? path.Substring(slash + 1) : path;
            int logon = (int)def.Principal.LogonType;
            string user = logon == 5 ? Convert.ToString(def.Principal.UserId) : null;       // служебная учётная запись: пользователь обязателен
            dynamic folder = svc.GetFolder(dir);
            folder.RegisterTaskDefinition(name, def, 4, user, null, logon, null);           // 4 — создать или обновить
        }

        static void SetServiceMode(string name, string mode)
        {
            var psi = new ProcessStartInfo("sc.exe", "config \"" + name + "\" start= " + mode);
            psi.CreateNoWindow = true;
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            using (Process p = Process.Start(psi))
            {
                string o = p.StandardOutput.ReadToEnd();
                p.WaitForExit(10000);
                if (p.ExitCode != 0) throw new Exception(o.Trim());
            }
        }

        static void SetService(string name, bool enable)
        {
            var psi = new ProcessStartInfo("sc.exe", "config \"" + name + "\" start= " + (enable ? "auto" : "disabled"));
            psi.CreateNoWindow = true;
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            using (Process p = Process.Start(psi))
            {
                string o = p.StandardOutput.ReadToEnd();
                p.WaitForExit(10000);
                if (p.ExitCode != 0) throw new Exception(o.Trim());
            }
        }

        // ------------------------------------------------------------ вспомогательное

        static string ExeOf(string cmd)
        {
            if (cmd == null) return "";
            cmd = Environment.ExpandEnvironmentVariables(cmd.Trim());
            if (cmd.Length == 0) return "";
            if (cmd[0] == '"')
            {
                int e = cmd.IndexOf('"', 1);
                return e > 1 ? cmd.Substring(1, e - 1) : cmd.Substring(1);
            }
            int i = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (i > 0) return cmd.Substring(0, i + 4);
            int sp = cmd.IndexOf(' ');
            return sp > 0 ? cmd.Substring(0, sp) : cmd;
        }

        static string CompanyOf(string exe)
        {
            try
            {
                if (exe.Length == 0 || !Path.IsPathRooted(exe) || !File.Exists(exe)) return "";
                string c = FileVersionInfo.GetVersionInfo(exe).CompanyName;
                return c == null ? "" : c.Trim();
            }
            catch { return ""; }
        }

        /// <summary>Путь exe (в нижнем регистре) → [секунд ЦП, байт памяти, возраст самого старого процесса, с].</summary>
        static Dictionary<string, double[]> ProcessUsage()
        {
            var map = new Dictionary<string, double[]>();
            DateTime now = DateTime.Now;
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    string path = ImagePath(p.Id);
                    if (path.Length == 0) continue;
                    string key = path.ToLowerInvariant();
                    double cpu = 0, mem = 0, age = 0;
                    try { cpu = p.TotalProcessorTime.TotalSeconds; } catch { }
                    try { mem = p.WorkingSet64; } catch { }
                    try { age = (now - p.StartTime).TotalSeconds; } catch { }
                    double[] a;
                    if (!map.TryGetValue(key, out a)) { a = new double[3]; map[key] = a; }
                    a[0] += cpu; a[1] += mem; if (age > a[2]) a[2] = age;
                }
                catch { }
                finally { p.Dispose(); }
            }
            return map;
        }

        static string ImagePath(int pid)
        {
            IntPtr h = OpenProcess(0x1000, false, pid);       // PROCESS_QUERY_LIMITED_INFORMATION
            if (h == IntPtr.Zero) return "";
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                return QueryFullProcessImageNameW(h, 0, sb, ref size) ? sb.ToString() : "";
            }
            finally { CloseHandle(h); }
        }

        static double[] FindUsage(Dictionary<string, double[]> map, string exe)
        {
            if (string.IsNullOrEmpty(exe)) return null;
            double[] a;
            if (Path.IsPathRooted(exe))
                return map.TryGetValue(exe.ToLowerInvariant(), out a) ? a : null;

            // команда без пути (rundll32, cmd) — по имени файла
            string name = Path.GetFileName(exe).ToLowerInvariant();
            double[] sum = null;
            foreach (KeyValuePair<string, double[]> kv in map)
            {
                if (!kv.Key.EndsWith("\\" + name)) continue;
                if (sum == null) sum = new double[3];
                sum[0] += kv.Value[0]; sum[1] += kv.Value[1]; if (kv.Value[2] > sum[2]) sum[2] = kv.Value[2];
            }
            return sum;
        }
    }
}
