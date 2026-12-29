// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Text;
using Microsoft.Win32;

namespace SysWidget
{
    /// <summary>
    /// Расширенный аудит автозапуска (только чтение): места, которых нет в обычном списке «Автозагрузка», —
    /// перехват отладчиком (IFEO), AppInit_DLLs, Winlogon Shell/Userinit, WMI-подписки, RunOnce и политики Run,
    /// ShellExecuteHooks, Browser Helper Objects и сторонние расширения контекстного меню. Ничего не меняет.
    /// </summary>
    public static class HiddenAutostart
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        static PcRow Add(List<PcRow> l, string type, string module, string name, string detail, string path, int sev, string hint,
            string hideKind = "", string regHive = "", string regKey = "", int regView = 0, string regName = "")
        {
            var r = new PcRow();
            r.Kind = type;
            r.Module = module;
            r.Name = name ?? "";
            r.Detail = detail ?? "";
            r.Path = path ?? "";
            r.Severity = sev;
            r.Hint = hint ?? "";
            r.Time = DateTime.Now;
            r.HideKind = hideKind;
            r.RegHive = regHive;
            r.RegKey = regKey;
            r.RegView = regView;
            r.RegName = regName;
            l.Add(r);
            return r;
        }

        static string Str(object o)
        {
            return o == null ? "" : Convert.ToString(o, Inv).Trim();
        }

        static int Dword(object o)
        {
            if (o == null) return 0;
            try { return Convert.ToInt32(o, Inv); } catch { return 0; }
        }

        static string ExeFromCommand(string cmd)
        {
            if (string.IsNullOrEmpty(cmd)) return "";
            string s = cmd.Trim();
            if (s.StartsWith("\"", StringComparison.Ordinal))
            {
                int q = s.IndexOf('"', 1);
                if (q > 1) return s.Substring(1, q - 1);
            }
            int sp = s.IndexOf(' ');
            string first = sp > 0 ? s.Substring(0, sp) : s;
            try { first = Environment.ExpandEnvironmentVariables(first); } catch { }
            return first;
        }

        static bool UnderWindows(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (win.Length == 0) return false;
            try { return Utils.PathWithin(Path.GetFullPath(path), win); }
            catch { return Utils.PathWithin(path, win); }
        }

        static string ClsidFile(string clsid)
        {
            if (string.IsNullOrEmpty(clsid)) return "";
            try
            {
                using (RegistryKey k = Registry.ClassesRoot.OpenSubKey("CLSID\\" + clsid + "\\InprocServer32"))
                {
                    if (k == null) return "";
                    string p = Str(k.GetValue(""));
                    if (p.Length == 0) return "";
                    try { p = Environment.ExpandEnvironmentVariables(p); } catch { }
                    return p.Trim('"');
                }
            }
            catch { return ""; }
        }

        static bool IsBuiltinWmi(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            return s.IndexOf("SCM Event Log", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static List<string> WmiNames(string query, string field)
        {
            var res = new List<string>();
            try
            {
                using (var s = new ManagementObjectSearcher(@"root\subscription", query))
                using (ManagementObjectCollection found = s.Get())
                {
                    foreach (ManagementBaseObject o in found)
                    {
                        try
                        {
                            string n = Str(o[field]);
                            if (n.Length == 0 && field != "Name") n = Str(o["Name"]);
                            if (n.Length > 0) res.Add(n);
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return res;
        }

        public static List<PcRow> Scan()
        {
            var l = new List<PcRow>();
            string hIfeoHint = Lang.S("Перехват запуска: вместо программы Windows запускает указанный отладчик. Бывает у отладчиков, но часто так маскируются вирусы.",
                "Launch hijack: Windows starts the listed debugger instead of the program. Debuggers do this, but malware often hides this way.");
            string hWinlogonHint = Lang.S("Стандартное значение Windows изменено. Проверьте, что это не чужое действие.", "The standard Windows value was changed. Check that this was not done by someone else.");
            string hWmiHint = Lang.S("Постоянная WMI-подписка запускается по событию Windows и часто используется для скрытого автозапуска.", "A permanent WMI subscription runs on a Windows event and is often used for stealthy persistence.");
            string hRunHint = Lang.S("Разовый запуск при входе. Нормально, если это установщик или обновление известной программы; удалите лишние значения.", "One-time run at sign-in. Fine if it is an installer or update of a known program; remove unknown values.");
            string hPolHint = Lang.S("Автозапуск через групповые политики — так делают редко; проверьте значение.", "Startup via group policies is rare; check the value.");
            string hBhoHint = Lang.S("Надстройка Internet Explorer / Проводника. Если программа незнакома — отключите её или удалите.", "An Internet Explorer / Explorer add-on. If the program is unfamiliar, disable or remove it.");
            string hShellHint = Lang.S("Пункт контекстного меню от сторонней программы. Незнакомую программу стоит проверить.", "A third-party context menu item. An unfamiliar program is worth checking.");
            string hExecHint = Lang.S("Хук запуска программ Проводника — редкий механизм, обычно у malware.", "An Explorer shell execute hook — a rare mechanism, usually malware.");

            // 1. Image File Execution Options: значение Debugger
            RegistryHive[] ifeoHives = { RegistryHive.LocalMachine, RegistryHive.CurrentUser };
            RegistryView[] ifeoViews = { RegistryView.Registry64, RegistryView.Registry32 };
            foreach (RegistryHive hive in ifeoHives)
            {
                foreach (RegistryView view in ifeoViews)
                {
                    if (hive == RegistryHive.CurrentUser && view == RegistryView.Registry32) continue;
                    try
                    {
                        using (RegistryKey b = RegistryKey.OpenBaseKey(hive, view))
                        using (RegistryKey root = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options"))
                        {
                            if (root == null) continue;
                            foreach (string sub in root.GetSubKeyNames())
                            {
                                try
                                {
                                    using (RegistryKey k = root.OpenSubKey(sub))
                                    {
                                        if (k == null) continue;
                                        string dbg = Str(k.GetValue("Debugger"));
                                        if (dbg.Length == 0) continue;
                                        string hiveStr = hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU";
                                        string where = hiveStr + (view == RegistryView.Registry32 ? "\\Wow6432Node" : "") + " · IFEO";
                                        string ifeoKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\" + sub;
                                        Add(l, "ifeo", Lang.S("Перехват запуска (IFEO)", "Launch hijack (IFEO)"), sub,
                                            dbg + "  ·  " + where, ExeFromCommand(dbg), 2, hIfeoHint,
                                            "ifeo", hiveStr, ifeoKey, view == RegistryView.Registry32 ? 1 : 0, "Debugger");
                                    }
                                }
                                catch { }
                            }
                        }
                    }
                    catch { }
                }
            }

            // 2. AppInit_DLLs (32- и 64-битный)
            foreach (RegistryView view in ifeoViews)
            {
                try
                {
                    using (RegistryKey b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (RegistryKey k = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Windows"))
                    {
                        if (k == null) continue;
                        string dlls = Str(k.GetValue("AppInit_DLLs"));
                        int load = Dword(k.GetValue("LoadAppInit_DLLs"));
                        if (dlls.Length == 0) continue;
                        foreach (string dll in dlls.Split(new char[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            string p = dll.Trim();
                            try { p = Environment.ExpandEnvironmentVariables(p); } catch { }
                            Add(l, "appinit", Lang.S("AppInit_DLLs", "AppInit_DLLs"), Path.GetFileName(p),
                                p + "  ·  LoadAppInit_DLLs=" + load + (view == RegistryView.Registry32 ? " (32 бит)" : " (64 бит)"), p,
                                load != 0 ? 2 : 1,
                                Lang.S("Библиотека загружается в каждую программу, использующую user32.dll. В современных Windows этот механизм почти не нужен.",
                                       "The DLL is loaded into every program that uses user32.dll. Modern Windows rarely needs this mechanism."),
                                "appinit", "HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Windows", view == RegistryView.Registry32 ? 1 : 0, "AppInit_DLLs");
                        }
                    }
                }
                catch { }
            }

            // 3. Winlogon: Shell и Userinit
            try
            {
                using (RegistryKey b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon"))
                {
                    if (k != null)
                    {
                        string shell = Str(k.GetValue("Shell"));
                        if (shell.Length > 0 && !string.Equals(shell.Trim().Trim('"'), "explorer.exe", StringComparison.OrdinalIgnoreCase))
                            Add(l, "winlogon", "Winlogon", "Shell", shell, ExeFromCommand(shell), 2, hWinlogonHint,
                                "winlogon", "HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon", 0, "Shell");
                        string userinit = Str(k.GetValue("Userinit"));
                        if (userinit.Length > 0)
                        {
                            string[] parts = userinit.Split(',');
                            bool ok = false;
                            var extras = new List<string>();
                            foreach (string part in parts)
                            {
                                string p = part.Trim().Trim('"');
                                if (p.Length == 0) continue;
                                if (!ok && string.Equals(Path.GetFileName(p), "userinit.exe", StringComparison.OrdinalIgnoreCase)) { ok = true; continue; }
                                extras.Add(p);
                            }
                            if (!ok || extras.Count > 0)
                                Add(l, "winlogon", "Winlogon", "Userinit", userinit + (extras.Count > 0 ? "  ·  лишнее: " + string.Join("; ", extras.ToArray()) : ""),
                                    extras.Count > 0 ? ExeFromCommand(extras[0]) : ExeFromCommand(userinit), 2, hWinlogonHint,
                                    "winlogon", "HKLM", @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon", 0, "Userinit");
                        }
                    }
                }
            }
            catch { }

            // 4. Постоянные WMI-подписки (root\subscription); встроенная подписка Windows «SCM Event Log» пропускается
            try
            {
                foreach (string n in WmiNames("SELECT Name FROM __EventFilter", "Name"))
                    if (!IsBuiltinWmi(n)) Add(l, "wmi", Lang.S("WMI-подписка", "WMI subscription"), n, "__EventFilter", "", 2, hWmiHint, "wmi", "", "__EventFilter", 0, n);
                foreach (string n in WmiNames("SELECT Name FROM __EventConsumer", "Name"))
                    if (!IsBuiltinWmi(n)) Add(l, "wmi", Lang.S("WMI-подписка", "WMI subscription"), n, "__EventConsumer", "", 2, hWmiHint, "wmi", "", "__EventConsumer", 0, n);
                foreach (string n in WmiNames("SELECT * FROM __FilterToConsumerBinding", "Consumer"))
                    if (!IsBuiltinWmi(n)) Add(l, "wmi", Lang.S("WMI-подписка", "WMI subscription"), "__FilterToConsumerBinding", n, "", 2, hWmiHint, "wmi", "", "__FilterToConsumerBinding", 0, n);
            }
            catch { }

            // 5. RunOnce и автозапуск через политики (Policies\Explorer\Run)
            RegistryView[] runViews = { RegistryView.Registry64, RegistryView.Registry32 };
            foreach (RegistryHive hive in ifeoHives)
            {
                foreach (RegistryView view in runViews)
                {
                    if (hive == RegistryHive.CurrentUser && view == RegistryView.Registry32) continue;
                    string runHive = hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU";
                    string prefix = runHive + (view == RegistryView.Registry32 ? "\\Wow6432Node" : "");
                    string[] subs =
                    {
                        @"Software\Microsoft\Windows\CurrentVersion\RunOnce",
                        @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer\Run"
                    };
                    for (int si = 0; si < subs.Length; si++)
                    {
                        bool policy = si == 1;
                        try
                        {
                            using (RegistryKey b = RegistryKey.OpenBaseKey(hive, view))
                            using (RegistryKey k = b.OpenSubKey(subs[si]))
                            {
                                if (k == null) continue;
                                foreach (string name in k.GetValueNames())
                                {
                                    string v = Str(k.GetValue(name));
                                    if (v.Length == 0) continue;
                                    Add(l, policy ? "policy" : "runonce", policy ? Lang.S("Политики: Run", "Policies: Run") : "RunOnce",
                                        name, v + "  ·  " + prefix, ExeFromCommand(v), policy ? 2 : 1, policy ? hPolHint : hRunHint,
                                        policy ? "policy" : "runonce", runHive, subs[si], view == RegistryView.Registry32 ? 1 : 0, name);
                                }
                            }
                        }
                        catch { }
                    }
                }
            }

            // 6. ShellExecuteHooks
            foreach (RegistryHive hive in ifeoHives)
            {
                try
                {
                    using (RegistryKey b = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64))
                    using (RegistryKey k = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\ShellExecuteHooks"))
                    {
                        if (k == null) continue;
                        foreach (string name in k.GetValueNames())
                        {
                            if (name.Length == 0) continue;
                            string file = ClsidFile(name);
                            if (underWindowsOrEmpty(file)) continue;
                            Add(l, "shellexec", Lang.S("Хук запуска (ShellExecuteHooks)", "Shell execute hook"), file.Length > 0 ? Path.GetFileName(file) : name,
                                file.Length > 0 ? file : name, file, 2, hExecHint,
                                "shellexec", hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\ShellExecuteHooks", 0, name);
                        }
                    }
                }
                catch { }
            }

            // 7. Browser Helper Objects
            var seenClsid = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (RegistryView view in runViews)
            {
                try
                {
                    using (RegistryKey b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (RegistryKey root = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Browser Helper Objects"))
                    {
                        if (root == null) continue;
                        foreach (string clsid in root.GetSubKeyNames())
                        {
                            if (!seenClsid.Add(clsid)) continue;
                            string file = ClsidFile(clsid);
                            if (underWindowsOrEmpty(file)) continue;
                            Add(l, "bho", "Browser Helper Objects", Path.GetFileName(file), file + "  ·  " + clsid, file, 1, hBhoHint,
                                "bho", "HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Browser Helper Objects\" + clsid, view == RegistryView.Registry32 ? 1 : 0, "");
                        }
                    }
                }
                catch { }
            }

            // 8. Сторонние расширения контекстного меню (ContextMenuHandlers)
            string[] menuRoots =
            {
                @"*\shellex\ContextMenuHandlers",
                @"Directory\shellex\ContextMenuHandlers",
                @"Directory\Background\shellex\ContextMenuHandlers",
                @"AllFilesystemObjects\shellex\ContextMenuHandlers",
                @"Drive\shellex\ContextMenuHandlers",
                @"Folder\shellex\ContextMenuHandlers"
            };
            foreach (string mr in menuRoots)
            {
                try
                {
                    using (RegistryKey root = Registry.ClassesRoot.OpenSubKey(mr))
                    {
                        if (root == null) continue;
                        foreach (string sub in root.GetSubKeyNames())
                        {
                            try
                            {
                                using (RegistryKey k = root.OpenSubKey(sub))
                                {
                                    if (k == null) continue;
                                    string clsid = Str(k.GetValue(""));
                                    if (clsid.Length == 0) clsid = sub;
                                    if (!seenClsid.Add(clsid)) continue;
                                    string file = ClsidFile(clsid);
                                    if (underWindowsOrEmpty(file)) continue;
                                    Add(l, "shellex", Lang.S("Расширение оболочки", "Shell extension"), sub, file + "  ·  " + mr.Split('\\')[0], file, 1, hShellHint,
                                        "shellex", "HKCR", mr + "\\" + sub, 0, "");
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }

            // 9. Значки-наложения (ShellIconOverlayIdentifiers)
            try
            {
                using (RegistryKey b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey root = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\ShellIconOverlayIdentifiers"))
                {
                    if (root != null)
                    {
                        foreach (string sub in root.GetSubKeyNames())
                        {
                            try
                            {
                                using (RegistryKey k = root.OpenSubKey(sub))
                                {
                                    if (k == null) continue;
                                    string clsid = Str(k.GetValue(""));
                                    if (clsid.Length == 0) continue;
                                    if (!seenClsid.Add(clsid)) continue;
                                    string file = ClsidFile(clsid);
                                    if (underWindowsOrEmpty(file)) continue;
                                    Add(l, "overlay", Lang.S("Значок-наложение", "Icon overlay"), sub.Trim(), file + "  ·  " + clsid, file, 1, hShellHint,
                                        "overlay", "HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\ShellIconOverlayIdentifiers\" + sub, 0, "");
                                }
                            }
                            catch { }
                        }
                    }
                }
            }
            catch { }

            Annotate(l);
            return l;
        }

        static bool underWindowsOrEmpty(string file)
        {
            return string.IsNullOrEmpty(file) || UnderWindows(file);
        }

        // ------------------------------------------------------------ оценка риска и игнорирование

        static readonly object IgnoreGate = new object();
        static HashSet<string> _ignored;
        static string IgnorePath { get { return AppPaths.File_("hidden-ignore.txt"); } }

        static void EnsureIgnore()
        {
            if (_ignored != null) return;
            _ignored = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(IgnorePath)) return;
                foreach (string line in File.ReadAllLines(IgnorePath, Encoding.UTF8))
                    if (line.Trim().Length > 0) _ignored.Add(line.Trim());
            }
            catch (Exception ex) { ErrorLog.Write("hidden ignore load", ex); }
        }

        static void SaveIgnore()
        {
            try
            {
                var sb = new StringBuilder();
                foreach (string k in _ignored) sb.Append(k).Append('\n');
                AtomicFile.WriteAllText(IgnorePath, sb.ToString());
            }
            catch (Exception ex) { ErrorLog.Write("hidden ignore save", ex); }
        }

        /// <summary>Ключ записи для списка игнорирования (место, модуль, имя, файл).</summary>
        public static string KeyOf(PcRow r)
        {
            return (r.Kind ?? "") + "|" + (r.Module ?? "") + "|" + (r.Name ?? "") + "|" + (r.Path ?? "");
        }

        public static bool IsIgnored(PcRow r)
        {
            lock (IgnoreGate)
            {
                EnsureIgnore();
                return _ignored.Contains(KeyOf(r));
            }
        }

        public static void SetIgnored(PcRow r, bool on)
        {
            lock (IgnoreGate)
            {
                EnsureIgnore();
                string k = KeyOf(r);
                if (on) _ignored.Add(k); else _ignored.Remove(k);
                SaveIgnore();
            }
        }

        /// <summary>Подозрительная запись: опасный механизм или оценка риска файла ≥ 25 %.</summary>
        public static bool IsSuspicious(PcRow r)
        {
            return r.Severity >= 2 || r.Risk >= 25;
        }

        /// <summary>Оценка риска файла записи той же эвристикой, что в процессах и автозагрузке.</summary>
        static void Annotate(List<PcRow> l)
        {
            foreach (PcRow r in l)
            {
                string p = (r.Path ?? "").Trim().Trim('"');
                if (p.Length == 0 || !File.Exists(p)) { r.Advice = AdviceFor(r); continue; }
                try
                {
                    var pr = new ProcRow { Path = p, Name = Path.GetFileName(p) };
                    try
                    {
                        FileVersionInfo vi = FileVersionInfo.GetVersionInfo(p);
                        pr.Company = (vi.CompanyName ?? "").Trim();
                        pr.Product = (vi.FileDescription ?? "").Trim();
                    }
                    catch { }
                    SigInfo sig = SigCheck.Check(p);
                    if (sig != null) { pr.Signed = sig.Status; pr.Publisher = sig.Publisher; pr.SigNote = sig.Note; }
                    ProcCollector.Score(pr);
                    r.Risk = pr.Risk;
                    r.RiskWhy = pr.RiskWhy;
                }
                catch (Exception ex) { ErrorLog.Write("hidden risk " + p, ex); }
                r.Advice = AdviceFor(r);
            }
        }

        /// <summary>Что делать с записью: простыми словами, с учётом типа, подписи и известных программ.</summary>
        static string AdviceFor(PcRow r)
        {
            string file = (r.Path ?? "").Trim().Trim('"');
            string fn = file.Length > 0 ? Path.GetFileName(file).ToLowerInvariant() : "";
            string kind = r.HideKind ?? "";
            bool missing = file.Length > 0 && !File.Exists(file);
            if (kind == "runonce" && fn == "onedrivesetup.exe")
                return Lang.S("OneDriveSetup.exe — установщик OneDrive (Microsoft). Запись RunOnce запускает его один раз при входе, чтобы завершить установку. Это не вирус: если OneDrive уже установлен или не нужен — запись можно спокойно удалить кнопкой «Удалить запись».",
                    "OneDriveSetup.exe is the OneDrive installer (Microsoft). A RunOnce entry runs it once at sign-in to finish the installation. This is not a virus: if OneDrive is already installed or not needed, remove the entry with “Remove entry”.");
            if (missing && kind != "wmi" && kind != "winlogon")
                return Lang.S("Файл по этому пути не найден — запись, скорее всего, осталась от удалённой программы. Её можно удалить кнопкой «Удалить запись».",
                    "The file at this path was not found — the entry is probably left over from a removed program. Remove it with “Remove entry”.");
            bool signedOk = r.Risk == 0 && r.RiskWhy.IndexOf(Lang.S("подпись действительна", "valid signature"), StringComparison.OrdinalIgnoreCase) >= 0;
            if (kind == "ifeo")
                return Lang.S("Если вы не отлаживаете эту программу и не узнаёте файл отладчика — удалите запись: Windows перестанет запускать отладчик вместо программы. Настраивали отладку сами — нажмите «Игнорировать».",
                    "If you are not debugging this program and do not recognise the debugger file, remove the entry: Windows will stop starting the debugger instead of the program. If you set the debugger up yourself, press “Ignore”.");
            if (kind == "winlogon" && r.RegName == "Shell")
                return Lang.S("Кнопка «Удалить запись» вернёт стандартное значение Windows — Shell = explorer.exe (рабочий стол загрузится как обычно; действует после перезагрузки).",
                    "“Remove entry” restores the standard Windows value — Shell = explorer.exe (the desktop loads as usual; effective after a restart).");
            if (kind == "winlogon")
                return Lang.S("Кнопка «Удалить запись» уберёт лишние программы из Userinit и вернёт стандартное значение C:\\Windows\\system32\\userinit.exe (действует после перезагрузки).",
                    "“Remove entry” removes the extra programs from Userinit and restores the standard value C:\\Windows\\system32\\userinit.exe (effective after a restart).");
            if (kind == "appinit")
                return Lang.S("Механизм AppInit_DLLs современным Windows почти не нужен. Если это не ваш корпоративный или антивирусный компонент — нажмите «Удалить запись»: DLL уберётся из списка, а если она была последней, загрузка AppInit отключится.",
                    "Modern Windows rarely needs AppInit_DLLs. If this is not your corporate or antivirus component, press “Remove entry”: the DLL is removed from the list and, if it was the last one, AppInit loading is turned off.");
            if (kind == "runonce")
                return Lang.S("RunOnce выполняется один раз при входе. Если это установщик или обновление знакомой программы — удаление безопасно (программа уже установлена). Незнакомую запись удалите кнопкой «Удалить запись».",
                    "RunOnce runs once at sign-in. If it is an installer or update of a known program, removing it is safe (the program is already installed). If you do not recognise it, remove the entry with “Remove entry”.");
            if (kind == "policy")
                return Lang.S("Автозапуск через групповые политики (Policies\\Explorer\\Run) ставят редко. Если это не настройка вашей организации — удалите запись кнопкой «Удалить запись»; в рабочей сети сначала уточните у администратора.",
                    "Startup via group policies (Policies\\Explorer\\Run) is rare. If this is not your organisation's setting, remove the entry; on a corporate network, ask your administrator first.");
            if (kind == "wmi")
                return Lang.S("Постоянная WMI-подписка. Если её не создавала ваша программа мониторинга или управления — нажмите «Удалить запись»: подписка и её привязки удалятся, запуск по событию прекратится.",
                    "A permanent WMI subscription. If it was not created by your monitoring or management software, press “Remove entry”: the subscription and its bindings are deleted and the event-driven launch stops.");
            if (kind == "shellexec")
                return Lang.S("Редкий хук запуска Проводника. Если не узнаёте программу — удалите запись кнопкой «Удалить запись»; подписанную знакомую программу можно нажать «Игнорировать».",
                    "A rare Explorer shell execute hook. If you do not recognise the program, remove the entry; a signed known program can be left with “Ignore”.");
            if (kind == "bho")
                return signedOk
                    ? Lang.S("Надстройка Internet Explorer от подписанной установленной программы (например, Edge или Office). Если вы ею пользуетесь — ничего делать не нужно, можно нажать «Игнорировать»; ненужную удалите кнопкой «Удалить запись».",
                        "An Internet Explorer add-on from a signed installed program (e.g. Edge or Office). If you use it, do nothing — press “Ignore”; an unneeded one can be removed with “Remove entry”.")
                    : Lang.S("Надстройка Internet Explorer. Если программа незнакома — удалите запись: она перестанет загружаться в IE и Проводнике. Подписанную знакомую можно нажать «Игнорировать».",
                        "An Internet Explorer add-on. If the program is unfamiliar, remove the entry: it will stop loading in IE and Explorer. A signed known one can be left with “Ignore”.");
            if (kind == "shellex")
                return signedOk
                    ? Lang.S("Пункт контекстного меню от установленной программы (например, 7-Zip, антивирус). Если пользуетесь — ничего делать не нужно, можно нажать «Игнорировать»; удаление записи уберёт пункт меню (вернётся при переустановке программы), может понадобиться перезапуск Проводника.",
                        "A context-menu item of an installed program (e.g. 7-Zip, antivirus). If you use it, do nothing — press “Ignore”; removing the entry drops the menu item (it returns when the program is reinstalled), Explorer restart may be needed.")
                    : Lang.S("Пункт контекстного меню от программы без действительной подписи. Удалите запись кнопкой «Удалить запись», если не узнаёте программу; подписанную знакомую можно нажать «Игнорировать».",
                        "A context-menu item from a program without a valid signature. Remove the entry if you do not recognise the program; a signed known one can be left with “Ignore”.");
            if (kind == "overlay")
                return signedOk
                    ? Lang.S("Значок-наложение Проводника (например, статус синхронизации или бэкапа) от установленной программы. Если программа нужна — ничего делать не нужно, можно нажать «Игнорировать»; ненужную удалите кнопкой «Удалить запись».",
                        "An Explorer icon overlay (e.g. sync or backup status) from an installed program. If you need the program, do nothing — press “Ignore”; an unneeded one can be removed with “Remove entry”.")
                    : Lang.S("Значок-наложение Проводника от программы без действительной подписи. Если не узнаёте — удалите запись кнопкой «Удалить запись»: значок исчезнет.",
                        "An Explorer icon overlay from a program without a valid signature. If you do not recognise it, remove the entry: the overlay will disappear.");
            return Lang.S("Если не узнаёте программу — удалите запись кнопкой «Удалить запись» или нажмите «Игнорировать», если она вам знакома.",
                "If you do not recognise the program, remove the entry; press “Ignore” if it is familiar to you.");
        }

        // ------------------------------------------------------------ удаление записи

        const string AdminNeedRu = "Нужны права администратора: перезапустите SysWidget от имени администратора и повторите.";
        const string AdminNeedEn = "Administrator rights are required: restart SysWidget as administrator and try again.";

        /// <summary>Что именно изменится при удалении записи — для окна подтверждения.</summary>
        public static string DescribeRemoval(PcRow r)
        {
            if (r == null) return "";
            string kind = r.HideKind ?? "";
            string hivePath = (r.RegHive ?? "") + (r.RegKey.Length > 0 ? "\\" + r.RegKey : "");
            if (kind == "wmi")
                return Lang.S("Будет удалена WMI-подписка «", "The WMI subscription “") + r.RegName + Lang.S("» (объект ", "” (object ") + r.RegKey + Lang.S(" и привязки к нему).", " and its bindings).");
            if (kind == "winlogon" && r.RegName == "Shell")
                return Lang.S("Будет возвращено стандартное значение: HKLM\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Winlogon → Shell = explorer.exe.", "The standard value will be restored: HKLM\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Winlogon → Shell = explorer.exe.");
            if (kind == "winlogon")
                return Lang.S("Будет возвращено стандартное значение: HKLM\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Winlogon → Userinit = C:\\Windows\\system32\\userinit.exe.", "The standard value will be restored: HKLM\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Winlogon → Userinit = C:\\Windows\\system32\\userinit.exe.");
            if (kind == "appinit")
                return Lang.S("Библиотека «", "The DLL “") + r.Name + Lang.S("» будет убрана из AppInit_DLLs; если она последняя — LoadAppInit_DLLs = 0.", "” will be removed from AppInit_DLLs; if it is the last one — LoadAppInit_DLLs = 0.");
            if (Array.IndexOf(new string[] { "bho", "overlay", "shellex" }, kind) >= 0 && (r.RegName ?? "").Length == 0)
                return Lang.S("Будет удалён раздел реестра: ", "The registry key will be removed: ") + hivePath + ".";
            return Lang.S("Будет удалено значение «", "The value “") + r.RegName + Lang.S("» из раздела ", "” will be removed from ") + hivePath + ".";
        }

        static void DeleteWmiObjects(string query)
        {
            using (var s = new ManagementObjectSearcher(@"root\subscription", query))
            using (ManagementObjectCollection found = s.Get())
            {
                var objs = new List<ManagementObject>();
                foreach (ManagementBaseObject o in found) { var m = o as ManagementObject; if (m != null) objs.Add(m); }
                foreach (ManagementObject m in objs)
                {
                    try { m.Delete(); } catch { } finally { m.Dispose(); }
                }
            }
        }

        static string RemoveWmi(PcRow r)
        {
            string cls = r.RegKey ?? "";
            string name = r.RegName ?? "";
            if (name.Length == 0) return Lang.S("Не указано имя подписки.", "The subscription name is missing.");
            string q = name.Replace("'", "\'");
            if (cls == "__EventFilter")
            {
                DeleteWmiObjects("SELECT * FROM __FilterToConsumerBinding WHERE Filter LIKE '%" + q + "%'");
                DeleteWmiObjects("SELECT * FROM __EventFilter WHERE Name='" + q + "'");
            }
            else if (cls == "__EventConsumer")
            {
                DeleteWmiObjects("SELECT * FROM __FilterToConsumerBinding WHERE Consumer LIKE '%" + q + "%'");
                DeleteWmiObjects("SELECT * FROM __EventConsumer WHERE Name='" + q + "'");
            }
            else
                DeleteWmiObjects("SELECT * FROM __FilterToConsumerBinding WHERE Consumer='" + q + "'");
            // проверка: осталось ли
            string check = cls == "__EventFilter" ? "SELECT Name FROM __EventFilter WHERE Name='" + q + "'"
                : cls == "__EventConsumer" ? "SELECT Name FROM __EventConsumer WHERE Name='" + q + "'"
                : "SELECT * FROM __FilterToConsumerBinding WHERE Consumer='" + q + "'";
            bool left = false;
            try
            {
                using (var s = new ManagementObjectSearcher(@"root\subscription", check))
                using (ManagementObjectCollection found = s.Get()) left = found.Count > 0;
            }
            catch { }
            if (left) return Lang.S(AdminNeedRu, AdminNeedEn);
            ActionLog.Add(0, Lang.S("Скрытые места: удалена WMI-подписка — ", "Hidden places: WMI subscription removed — ") + name);
            return "";
        }

        static string RemoveAppInit(PcRow r)
        {
            RegistryView view = r.RegView == 1 ? RegistryView.Registry32 : RegistryView.Registry64;
            using (RegistryKey b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
            using (RegistryKey k = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Windows", true))
            {
                if (k == null) return Lang.S("Ключ реестра не найден — возможно, запись уже удалена.", "Registry key not found — the entry may already be removed.");
                string cur = Str(k.GetValue("AppInit_DLLs"));
                string targetName = (r.Name ?? "").Trim();
                string targetPath = (r.Path ?? "").Trim().Trim('"');
                var keep = new List<string>();
                string[] parts = cur.Split(new char[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (string part in parts)
                {
                    string p0 = part.Trim();
                    string expanded = p0;
                    try { expanded = Environment.ExpandEnvironmentVariables(p0); } catch { }
                    bool same = string.Equals(p0, targetName, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(Path.GetFileName(p0), targetName, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(expanded, targetPath, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(Path.GetFileName(expanded), targetName, StringComparison.OrdinalIgnoreCase);
                    if (!same) keep.Add(p0);
                }
                if (keep.Count == parts.Length) return Lang.S("Библиотека не найдена в AppInit_DLLs — возможно, уже удалена.", "The DLL was not found in AppInit_DLLs — it may already be removed.");
                k.SetValue("AppInit_DLLs", string.Join(",", keep.ToArray()), RegistryValueKind.String);
                if (keep.Count == 0) { try { k.SetValue("LoadAppInit_DLLs", 0, RegistryValueKind.DWord); } catch { } }
            }
            ActionLog.Add(0, Lang.S("Скрытые места: удалено из AppInit_DLLs — ", "Hidden places: removed from AppInit_DLLs — ") + r.Name);
            return "";
        }

        static string RemoveWinlogon(PcRow r)
        {
            using (RegistryKey b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (RegistryKey k = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon", true))
            {
                if (k == null) return Lang.S("Ключ Winlogon не найден.", "The Winlogon key was not found.");
                if (r.RegName == "Shell")
                    k.SetValue("Shell", "explorer.exe", RegistryValueKind.String);
                else
                    k.SetValue("Userinit", Path.Combine(Environment.SystemDirectory, "userinit.exe") + ",", RegistryValueKind.String);
            }
            ActionLog.Add(0, Lang.S("Скрытые места: Winlogon ", "Hidden places: Winlogon ") + r.RegName + Lang.S(" возвращено стандартное значение", " restored to the standard value"));
            return "";
        }

        /// <summary>Удалить запись (значение/раздел реестра, WMI-подписку, лишнюю DLL) или вернуть стандартное значение Winlogon. Пустая строка — успех.</summary>
        public static string Remove(PcRow r)
        {
            if (r == null) return Lang.S("Запись не выбрана.", "No entry selected.");
            string kind = r.HideKind ?? "";
            try
            {
                if (kind == "wmi") return RemoveWmi(r);
                if (kind == "appinit") return RemoveAppInit(r);
                if (kind == "winlogon") return RemoveWinlogon(r);
                if (r.RegHive == "HKCR")
                {
                    using (RegistryKey hk = Registry.ClassesRoot)
                    {
                        if ((r.RegName ?? "").Length == 0) hk.DeleteSubKeyTree(r.RegKey, false);
                        else using (RegistryKey k = hk.OpenSubKey(r.RegKey, true)) { if (k != null) k.DeleteValue(r.RegName, false); }
                    }
                    ActionLog.Add(0, Lang.S("Скрытые места: удалено — ", "Hidden places: removed — ") + r.Name + (r.Module.Length > 0 ? " (" + r.Module + ")" : ""));
                    return "";
                }
                RegistryHive hive = r.RegHive == "HKCU" ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
                RegistryView view = r.RegView == 1 ? RegistryView.Registry32 : RegistryView.Registry64;
                using (RegistryKey b = RegistryKey.OpenBaseKey(hive, view))
                {
                    if ((r.RegName ?? "").Length == 0)
                    {
                        b.DeleteSubKeyTree(r.RegKey, false);
                        using (RegistryKey gone = b.OpenSubKey(r.RegKey)) if (gone != null) return Lang.S(AdminNeedRu, AdminNeedEn);
                    }
                    else
                    {
                        using (RegistryKey k = b.OpenSubKey(r.RegKey, true))
                        {
                            if (k == null) return "";
                            k.DeleteValue(r.RegName, false);
                        }
                        using (RegistryKey k2 = b.OpenSubKey(r.RegKey))
                        {
                            if (k2 != null && k2.GetValue(r.RegName) != null) return Lang.S(AdminNeedRu, AdminNeedEn);
                        }
                    }
                }
            }
            catch (UnauthorizedAccessException) { return Lang.S(AdminNeedRu, AdminNeedEn); }
            catch (System.Security.SecurityException) { return Lang.S(AdminNeedRu, AdminNeedEn); }
            catch (Exception ex) { ErrorLog.Write("hidden remove", ex); return ex.Message.Trim(); }
            ActionLog.Add(0, Lang.S("Скрытые места: удалено — ", "Hidden places: removed — ") + r.Name + (r.Module.Length > 0 ? " (" + r.Module + ")" : ""));
            return "";
        }

        /// <summary>Текст отчёта «Скрытые точки автозапуска»; count — сколько записей найдено.</summary>
        public static string Report(out int count)
        {
            List<PcRow> list = Scan();
            count = list.Count;
            var sb = new StringBuilder();
            sb.AppendLine(Lang.S("СКРЫТЫЕ ТОЧКИ АВТОЗАПУСКА — SysWidget", "HIDDEN STARTUP LOCATIONS — SysWidget"));
            sb.AppendLine(DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.CurrentCulture));
            sb.AppendLine(Lang.S("Просмотр без изменений. Системные файлы из папки Windows не показываются.",
                "View only. System files from the Windows folder are not listed."));
            sb.AppendLine();
            if (list.Count == 0)
            {
                sb.AppendLine(Lang.S("Ничего не найдено: перехват запуска, AppInit_DLLs, WMI-подписки, RunOnce и сторонние надстройки не обнаружены.",
                    "Nothing found: no launch hijacks, AppInit_DLLs, WMI subscriptions, RunOnce entries or third-party add-ons detected."));
                return sb.ToString();
            }
            int wild = 0, ignored = 0;
            var shownList = new List<PcRow>();
            foreach (PcRow r in list)
            {
                if (IsIgnored(r)) { ignored++; continue; }
                shownList.Add(r);
                if (IsSuspicious(r)) wild++;
            }
            if (wild > 0)
                sb.AppendLine(Lang.S("Подозрительных: ", "Suspicious: ") + wild + Lang.S(" из ", " of ") + shownList.Count);
            if (ignored > 0)
                sb.AppendLine(Lang.S("Игнорируется: ", "Ignored: ") + ignored);
            if (wild > 0 || ignored > 0) sb.AppendLine();
            var order = new List<string>();
            var groups = new Dictionary<string, List<PcRow>>();
            foreach (PcRow r in shownList)
            {
                string g = r.Module ?? "";
                if (!groups.ContainsKey(g)) { groups[g] = new List<PcRow>(); order.Add(g); }
                groups[g].Add(r);
            }
            foreach (string g in order)
            {
                List<PcRow> rows = groups[g];
                sb.AppendLine("=== " + g + " (" + rows.Count + ") ===");
                foreach (PcRow r in rows)
                {
                    sb.AppendLine((r.Severity >= 2 ? "! " : "- ") + r.Name + (r.Detail.Length > 0 ? ": " + r.Detail : ""));
                    if (r.Risk > 0 || r.RiskWhy.Length > 0)
                        sb.AppendLine("    " + Lang.S("Риск: ", "Risk: ") + r.Risk + "%" + (r.RiskWhy.Length > 0 ? " — " + r.RiskWhy : ""));
                    if (r.Hint.Length > 0) sb.AppendLine("    " + r.Hint);
                    if (r.Advice.Length > 0) sb.AppendLine("    " + Lang.S("Что делать: ", "What to do: ") + r.Advice);
                }
                sb.AppendLine();
            }
            sb.AppendLine(Lang.S("Всего записей: ", "Total entries: ") + shownList.Count);
            return sb.ToString();
        }
    }
}
