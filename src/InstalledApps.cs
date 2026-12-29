// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SysWidget
{
    /// <summary>
    /// Установленные программы: список из реестра (раздел Uninstall — тот же, что у «Программ и компонентов»)
    /// и запуск штатного деинсталлятора. Магазинные приложения (UWP) и обновления Windows в список не входят.
    /// </summary>
    public static class InstalledApps
    {
        public static List<PcRow> Read()
        {
            var rows = new List<PcRow>();
            var seen = new HashSet<string>();
            Scan(RegistryHive.LocalMachine, RegistryView.Registry64, false, rows, seen);
            Scan(RegistryHive.LocalMachine, RegistryView.Registry32, false, rows, seen);
            Scan(RegistryHive.CurrentUser, RegistryView.Default, true, rows, seen);
            rows.Sort(delegate(PcRow a, PcRow b) { return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase); });
            for (int i = 0; i < rows.Count; i++) rows[i].Count = i;      // уникальный ключ строки
            return rows;
        }

        static void Scan(RegistryHive hive, RegistryView view, bool user, List<PcRow> rows, HashSet<string> seen)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view))
                using (RegistryKey root = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                {
                    if (root == null) return;
                    foreach (string sub in root.GetSubKeyNames())
                    {
                        try
                        {
                            using (RegistryKey k = root.OpenSubKey(sub))
                            {
                                if (k == null) continue;
                                string name = Str(k, "DisplayName");
                                if (name.Length == 0) continue;
                                if (Num(k, "SystemComponent") == 1) continue;
                                if (Str(k, "ParentKeyName").Length > 0 || Str(k, "ParentDisplayName").Length > 0) continue;
                                string rel = Str(k, "ReleaseType");
                                if (rel == "Update" || rel == "Hotfix" || rel == "Security Update" || rel == "Service Pack") continue;
                                string cmd = Str(k, "UninstallString");
                                if (cmd.Length == 0) cmd = Str(k, "QuietUninstallString");
                                if (cmd.Length == 0) continue;      // удалять нечем
                                if (cmd.IndexOf("msiexec", StringComparison.OrdinalIgnoreCase) >= 0)
                                    cmd = cmd.Replace("/I{", "/X{").Replace("/i{", "/X{").Replace("/I {", "/X {");      // «Изменить» → «Удалить»

                                string ver = Str(k, "DisplayVersion");
                                string pub = Str(k, "Publisher");
                                string key = name + "|" + ver + "|" + pub;
                                if (!seen.Add(key)) continue;      // та же программа видна и в 64-, и в 32-битной ветке

                                var r = new PcRow();
                                r.Name = name;
                                r.Ver = ver;
                                r.Module = pub;
                                r.Kind = user ? Lang.S("Только вы", "Current user") : Lang.S("Все пользователи", "All users");
                                long kb = Num(k, "EstimatedSize");
                                r.Ms = kb > 0 ? kb * 1024.0 : 0;
                                r.Time = ParseDate(Str(k, "InstallDate"));
                                r.Path = cmd;
                                r.Message = Str(k, "QuietUninstallString");
                                string loc = Str(k, "InstallLocation").Trim().Trim('"');
                                r.Detail = loc;
                                r.Hint = (Str(k, "URLInfoAbout").Length > 0 ? Str(k, "URLInfoAbout") : Str(k, "HelpLink"));
                                r.RegHive = hive == RegistryHive.CurrentUser ? "HKCU" : "HKLM";
                                r.RegKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + sub;
                                r.RegView = view == RegistryView.Registry32 ? 1 : 0;
                                r.IconPath = Str(k, "DisplayIcon");
                                r.Msi = Num(k, "WindowsInstaller") == 1;
                                Match gm = Regex.Match(cmd, @"\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}");
                                if (!gm.Success) gm = Regex.Match(sub, @"^\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}$");
                                r.ProdCode = gm.Success ? gm.Value : "";
                                rows.Add(r);
                            }
                        }
                        catch { }
                    }
                }
            }
            catch (Exception ex) { ErrorLog.Write("installedapps", ex); }
        }

        static string Str(RegistryKey k, string name)
        {
            try { object o = k.GetValue(name); return o == null ? "" : o.ToString().Trim(); }
            catch { return ""; }
        }

        static long Num(RegistryKey k, string name)
        {
            try
            {
                object o = k.GetValue(name);
                if (o == null) return 0;
                if (o is int) return (int)o;
                long v; return long.TryParse(o.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : 0;
            }
            catch { return 0; }
        }

        static DateTime ParseDate(string s)
        {
            DateTime d;
            return s.Length == 8 && DateTime.TryParseExact(s, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d : DateTime.MinValue;
        }

        /// <summary>Разбирает строку удаления на файл и аргументы (путь может быть в кавычках или с пробелами до «.exe»).</summary>
        public static void Split(string cmd, out string exe, out string args)
        {
            cmd = cmd.Trim();
            if (cmd.StartsWith("\""))
            {
                int j = cmd.IndexOf('"', 1);
                if (j > 0) { exe = cmd.Substring(1, j - 1); args = cmd.Substring(j + 1).Trim(); return; }
            }
            int e = cmd.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (e >= 0) { exe = cmd.Substring(0, e + 4); args = cmd.Substring(e + 4).Trim(); return; }
            int sp = cmd.IndexOf(' ');
            exe = sp < 0 ? cmd : cmd.Substring(0, sp);
            args = sp < 0 ? "" : cmd.Substring(sp + 1).Trim();
        }

        /// <summary>
        /// Запускает штатный деинсталлятор программы через проводник — с правами обычного пользователя:
        /// повышенный виджет иначе запустил бы его с админ-токеном без запроса UAC. Если деинсталлятору
        /// нужны права, Windows покажет обычный запрос UAC. null — запущен, иначе текст ошибки.
        /// </summary>
        /// <summary>
        /// Компонент общей установки Office Click-to-Run (Word, Excel, Project, Visio и др.): в реестре у него отдельная
        /// запись, но деинсталлятор — OfficeClickToRun.exe с ARP-аргументами. Запущенный без прав администратора, он
        /// молча ничего не делает (UAC не появляется), поэтому такие записи запускаем напрямую из виджета.
        /// </summary>
        public static bool IsClickToRun(PcRow r)
        {
            return r != null && (r.Path ?? "").IndexOf("OfficeClickToRun.exe", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static string Uninstall(PcRow r, out Process proc)
        {
            proc = null;
            try
            {
                string exe, args;
                Split(r.Path, out exe, out args);
                if (IsClickToRun(r))
                {
                    // виджет уже работает с правами администратора — запускаем напрямую и держим процесс,
                    // чтобы дождаться завершения; без прав (песочница) попросим UAC
                    var psi = new ProcessStartInfo(exe, args);
                    try { string wd = Path.GetDirectoryName(exe); if (!string.IsNullOrEmpty(wd) && Directory.Exists(wd)) psi.WorkingDirectory = wd; } catch { }
                    psi.UseShellExecute = true;
                    if (!AdminMode.IsElevated) psi.Verb = "runas";
                    proc = Process.Start(psi);
                    return null;
                }
                string err = Utils.StartProgram(exe, args, "");
                if (err.Length > 0)
                {
                    ErrorLog.Write("uninstall", new Exception(err + ": " + r.Path));
                    return err;
                }
                return null;
            }
            catch (Exception ex)
            {
                ErrorLog.Write("uninstall", ex);
                return ex.Message;
            }
        }

        /// <summary>Папка программы: из реестра или папка деинсталлятора; пустая строка — не нашли.</summary>
        public static string Folder(PcRow r)
        {
            try
            {
                if (r.Detail.Length > 0 && Directory.Exists(r.Detail)) return r.Detail;
                string exe, args;
                Split(r.Path, out exe, out args);
                string d = Path.GetDirectoryName(exe);
                if (!string.IsNullOrEmpty(d) && Directory.Exists(d) && d.IndexOf("Windows\\Installer", StringComparison.OrdinalIgnoreCase) < 0
                    && !string.Equals(Path.GetFileName(exe), "msiexec.exe", StringComparison.OrdinalIgnoreCase)) return d;
            }
            catch { }
            return "";
        }
    }
}
