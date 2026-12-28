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

        static PcRow Add(List<PcRow> l, string type, string module, string name, string detail, string path, int sev, string hint)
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
                                        string where = (hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU") + (view == RegistryView.Registry32 ? "\\Wow6432Node" : "") + " · IFEO";
                                        Add(l, "ifeo", Lang.S("Перехват запуска (IFEO)", "Launch hijack (IFEO)"), sub,
                                            dbg + "  ·  " + where, ExeFromCommand(dbg), 2, hIfeoHint);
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
                                       "The DLL is loaded into every program that uses user32.dll. Modern Windows rarely needs this mechanism."));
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
                            Add(l, "winlogon", "Winlogon", "Shell", shell, ExeFromCommand(shell), 2, hWinlogonHint);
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
                                    extras.Count > 0 ? ExeFromCommand(extras[0]) : ExeFromCommand(userinit), 2, hWinlogonHint);
                        }
                    }
                }
            }
            catch { }

            // 4. Постоянные WMI-подписки (root\subscription); встроенная подписка Windows «SCM Event Log» пропускается
            try
            {
                foreach (string n in WmiNames("SELECT Name FROM __EventFilter", "Name"))
                    if (!IsBuiltinWmi(n)) Add(l, "wmi", Lang.S("WMI-подписка", "WMI subscription"), n, "__EventFilter", "", 2, hWmiHint);
                foreach (string n in WmiNames("SELECT Name FROM __EventConsumer", "Name"))
                    if (!IsBuiltinWmi(n)) Add(l, "wmi", Lang.S("WMI-подписка", "WMI subscription"), n, "__EventConsumer", "", 2, hWmiHint);
                foreach (string n in WmiNames("SELECT * FROM __FilterToConsumerBinding", "Consumer"))
                    if (!IsBuiltinWmi(n)) Add(l, "wmi", Lang.S("WMI-подписка", "WMI subscription"), "__FilterToConsumerBinding", n, "", 2, hWmiHint);
            }
            catch { }

            // 5. RunOnce и автозапуск через политики (Policies\Explorer\Run)
            RegistryView[] runViews = { RegistryView.Registry64, RegistryView.Registry32 };
            foreach (RegistryHive hive in ifeoHives)
            {
                foreach (RegistryView view in runViews)
                {
                    if (hive == RegistryHive.CurrentUser && view == RegistryView.Registry32) continue;
                    string prefix = (hive == RegistryHive.LocalMachine ? "HKLM" : "HKCU") + (view == RegistryView.Registry32 ? "\\Wow6432Node" : "");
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
                                        name, v + "  ·  " + prefix, ExeFromCommand(v), policy ? 2 : 1, policy ? hPolHint : hRunHint);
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
                                file.Length > 0 ? file : name, file, 2, hExecHint);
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
                            Add(l, "bho", "Browser Helper Objects", Path.GetFileName(file), file + "  ·  " + clsid, file, 1, hBhoHint);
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
                                    Add(l, "shellex", Lang.S("Расширение оболочки", "Shell extension"), sub, file + "  ·  " + mr.Split('\\')[0], file, 1, hShellHint);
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
                                    Add(l, "overlay", Lang.S("Значок-наложение", "Icon overlay"), sub.Trim(), file + "  ·  " + clsid, file, 1, hShellHint);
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
                if (p.Length == 0 || !File.Exists(p)) continue;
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
            }
        }

        /// <summary>Текст отчёта «Скрытые точки автозапуска»; count — сколько записей найдено.</summary>
        public static string Report(out int count)
        {
            List<PcRow> list = Scan();
            count = list.Count;
            var sb = new StringBuilder();
            sb.AppendLine(Lang.S("СКРЫТЫЕ ТОЧКИ АВТОЗАПУСКА — SysWidget", "HIDDEN STARTUP LOCATIONS — SysWidget"));
            sb.AppendLine(DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.CurrentCulture));
            sb.AppendLine(Lang.S("Только чтение: ничего не меняется и не отключается. Системные файлы из папки Windows не показываются.",
                "Read only: nothing is changed or disabled. System files from the Windows folder are not listed."));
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
                }
                sb.AppendLine();
            }
            sb.AppendLine(Lang.S("Всего записей: ", "Total entries: ") + shownList.Count);
            return sb.ToString();
        }
    }
}
