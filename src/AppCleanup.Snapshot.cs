// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace SysWidget
{
    public static partial class AppCleanup
    {
        // ============================================================ снимок

        /// <summary>Собрать сведения о программе перед запуском деинсталлятора (вызывать в фоновом потоке).</summary>
        public static Snapshot TakeSnapshot(PcRow r)
        {
            var s = new Snapshot();
            s.Row = r;
            s.DisplayName = (r.Name ?? "").Trim();
            s.Publisher = (r.Module ?? "").Trim();
            s.Installed = r.Time;
            // общий компонент Office Click-to-Run (Word/Excel/Project/Visio): папка и службы общие с другими
            // продуктами Office, остатки после удаления не ищем и снимок не собираем
            if (InstalledApps.IsClickToRun(r)) return s;
            s.InstallDir = InstallDirOf(r);
            if (s.InstallDir.Length > 0 && IsProtectedPath(s.InstallDir)) s.InstallDir = "";

            BuildKeys(s);
            CollectExeStems(s);
            CollectShortcuts(s);
            CollectServices(s);
            CollectTasks(s);
            CollectFirewall(s);
            return s;
        }

        /// <summary>Папка установки: InstallLocation, папка деинсталлятора или папка из DisplayIcon.</summary>
        public static string InstallDirOf(PcRow r)
        {
            string d = (r.Detail ?? "").Trim().Trim('"');
            if (DirOk(d)) return TrimDir(d);
            string icon = (r.IconPath ?? "").Trim().Trim('"');
            int comma = icon.LastIndexOf(',');
            if (comma > 2) icon = icon.Substring(0, comma).Trim().Trim('"');
            if (icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                try { d = Path.GetDirectoryName(icon); } catch { d = ""; }
                if (DirOk(d)) return TrimDir(d);
            }
            string exe, args;
            InstalledApps.Split(r.Path ?? "", out exe, out args);
            if (exe.Length > 0 && !exe.EndsWith("msiexec.exe", StringComparison.OrdinalIgnoreCase))
            {
                try { d = Path.GetDirectoryName(exe); } catch { d = ""; }
                if (DirOk(d))
                {
                    // деинсталлятор часто лежит в подпапке («…\uninstall\helper.exe») — берём папку уровнем выше
                    string leaf = Path.GetFileName(d.TrimEnd('\\')).ToLowerInvariant();
                    if (leaf == "uninstall" || leaf == "uninstaller" || leaf == "uninst")
                    {
                        string up = "";
                        try { up = Path.GetDirectoryName(d.TrimEnd('\\')); } catch { }
                        if (DirOk(up)) return TrimDir(up);
                    }
                    return TrimDir(d);
                }
            }
            return "";
        }

        static bool DirOk(string d)
        {
            if (string.IsNullOrEmpty(d)) return false;
            try
            {
                string full = Path.GetFullPath(d);
                string rel = full.Substring(Path.GetPathRoot(full).Length).TrimEnd('\\');
                if (rel.Length == 0) return false;
                if (full.IndexOf("\\Windows\\Installer", StringComparison.OrdinalIgnoreCase) >= 0) return false;
                string leaf = Path.GetFileName(full.TrimEnd('\\')).ToLowerInvariant();
                if (Array.IndexOf(SharedInstallLeaves, leaf) >= 0) return false;
                return Directory.Exists(full);
            }
            catch { return false; }
        }

        internal static string TrimDir(string d)
        {
            try { return Path.GetFullPath(d).TrimEnd('\\'); }
            catch { return d.TrimEnd('\\'); }
        }

        /// <summary>Нормализованное имя: только строчные буквы и цифры.</summary>
        internal static string Norm(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = char.ToLowerInvariant(s[i]);
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || (c >= 'а' && c <= 'я') || c == 'ё') sb.Append(c);
            }
            return sb.ToString();
        }

        internal static List<string> Tokens(string name)
        {
            var l = new List<string>();
            string s = Regex.Replace(name ?? "", @"[\(\[\{].*?[\)\]\}]", " ");          // (x64), [RU] и т.п.
            s = Regex.Replace(s, @"\bv?\d+(\.\d+)+\b", " ");                             // версии 23.01, v1.2
            string[] parts = Regex.Split(s, @"[^0-9A-Za-zА-Яа-яЁё]+");
            foreach (string p in parts)
            {
                string t = p.Trim().ToLowerInvariant();
                if (t.Length == 0) continue;
                // числа в имени не отбрасываем: «7-Zip» → 7 + zip, иначе остаётся общий «zip»
                if (Array.IndexOf(Generic, t) >= 0) continue;
                l.Add(t);
            }
            return l;
        }

        static void BuildKeys(Snapshot s)
        {
            // только имя программы и имя её exe: издатель («Adobe», «Microsoft») слишком общий —
            // по нему можно было бы зацепить папки и ключи чужих программ
            AddKey(s, s.DisplayName);
        }

        static void AddKey(Snapshot s, string name)
        {
            List<string> t = Tokens(name);
            if (t.Count == 0) return;
            string all = Norm(string.Join("", t.ToArray()));
            // ключ — только всё имя целиком (без последнего слова): иначе «Adobe Photoshop 2024» давал
            // ключ «2024», «Visual Studio Code» — «code», и под них попадали чужие папки вроде
            // «Документы\2024» или «Документы\Code». Чисто числовые ключи тоже отбрасываем.
            if (all.Length >= 3 && !IsDigits(all)) AddUnique(s.Keys, all);
        }

        static bool IsDigits(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++) if (s[i] < '0' || s[i] > '9') return false;
            return true;
        }

        static void AddUnique(List<string> l, string v)
        {
            if (v.Length == 0) return;
            for (int i = 0; i < l.Count; i++) if (l[i] == v) return;
            l.Add(v);
        }

        static void AddExeStem(Snapshot s, string file)
        {
            string stem = Norm(Path.GetFileNameWithoutExtension(file));
            if (stem.Length >= 5 && Array.IndexOf(Generic, stem) < 0) AddUnique(s.ExeStems, stem);
        }

        static void CollectExeStems(Snapshot s)
        {
            if (s.InstallDir.Length > 0 && Directory.Exists(s.InstallDir))
            {
                try
                {
                    foreach (string f in Directory.GetFiles(s.InstallDir, "*.exe")) AddExeStem(s, f);
                    // exe из подпапок одного уровня (bin, app и т.п.)
                    foreach (string d in Directory.GetDirectories(s.InstallDir))
                    {
                        try
                        {
                            if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue;
                            foreach (string f in Directory.GetFiles(d, "*.exe")) AddExeStem(s, f);
                        }
                        catch { }
                    }
                }
                catch { }
            }
            string exe, args;
            InstalledApps.Split(s.Row.Path ?? "", out exe, out args);
            if (exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) AddExeStem(s, exe);
        }

        internal static bool MatchesKey(string normName, Snapshot s)
        {
            return MatchedKey(normName, s).Length > 0;
        }

        static string MatchedKey(string normName, Snapshot s)
        {
            if (normName.Length < 3) return "";
            for (int i = 0; i < s.Keys.Count; i++) if (s.Keys[i] == normName) return s.Keys[i];
            for (int i = 0; i < s.ExeStems.Count; i++) if (s.ExeStems[i] == normName) return s.ExeStems[i];
            return "";
        }

        /// <summary>
        /// Папка похожа на общий родитель версий (например, «Python» с папкой «Python312» внутри):
        /// такие папки не считаем остатком одной программы.
        /// </summary>
        static bool LooksLikeSharedParent(string dir, string key)
        {
            try
            {
                foreach (string sub in Directory.GetDirectories(dir))
                {
                    string n = Norm(Path.GetFileName(sub));
                    if (n.Length > key.Length && n.StartsWith(key, StringComparison.Ordinal)) return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Обход папки вглубь без перехода по ссылкам: onDir(подпапка, глубина) для каждой подпапки
        /// (false — внутрь не заходить), onFile(файл) для файлов; ошибки доступа пропускаются.
        /// </summary>
        internal static void WalkDir(string dir, int depth, int maxDepth, Func<string, int, bool> onDir, Action<string> onFile)
        {
            if (depth > maxDepth) return;
            try
            {
                foreach (string sub in Directory.GetDirectories(dir))
                {
                    try
                    {
                        if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                        if (onDir == null || onDir(sub, depth)) WalkDir(sub, depth + 1, maxDepth, onDir, onFile);
                    }
                    catch { }
                }
                if (onFile != null)
                    foreach (string f in Directory.GetFiles(dir))
                    {
                        try { onFile(f); } catch { }
                    }
            }
            catch { }
        }

        // ------------------------------------------------------------ ярлыки

        static void CollectShortcuts(Snapshot s)
        {
            var roots = new List<string>();
            AddExisting(roots, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            AddExisting(roots, Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));
            AddExisting(roots, Environment.GetFolderPath(Environment.SpecialFolder.StartMenu));
            AddExisting(roots, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu));
            string installDir = s.InstallDir;
            foreach (string root in roots)
            {
                string r = root;
                bool startMenu = r.IndexOf("Start Menu", StringComparison.OrdinalIgnoreCase) >= 0;
                WalkDir(r, 0, 5, delegate(string sub, int depth)
                {
                    // папка меню «Пуск» с именем программы (например, «7-Zip») — удаляется целиком
                    if (startMenu && MatchesKey(Norm(Path.GetFileName(sub)), s))
                    {
                        AddUnique(s.Shortcuts, sub);
                        return false;
                    }
                    return true;
                }, delegate(string f)
                {
                    if (!f.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return;
                    string target = Utils.LnkTarget(f);
                    bool match = false;
                    if (installDir.Length > 0 && target.Length > 0 && IsUnder(target, installDir)) match = true;
                    if (!match && MatchesKey(Norm(Path.GetFileNameWithoutExtension(f)), s)) match = true;
                    if (match) AddUnique(s.Shortcuts, f);
                });
            }
        }

        static void AddExisting(List<string> l, string p)
        {
            if (string.IsNullOrEmpty(p)) return;
            try { if (Directory.Exists(p)) l.Add(p); } catch { }
        }

        static bool IsUnder(string path, string dir)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(dir)) return false;
            string p = path.Trim().Trim('"').Replace('/', '\\');
            string d = dir.Trim().Trim('"').Replace('/', '\\').TrimEnd('\\');
            return p.Length > d.Length && p.StartsWith(d + "\\", StringComparison.OrdinalIgnoreCase);
        }

        // ------------------------------------------------------------ службы

        static void CollectServices(Snapshot s)
        {
            string exe, args;
            InstalledApps.Split(s.Row.Path ?? "", out exe, out args);
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey services = baseKey.OpenSubKey(@"SYSTEM\CurrentControlSet\Services"))
                {
                    if (services == null) return;
                    foreach (string name in services.GetSubKeyNames())
                    {
                        try
                        {
                            using (RegistryKey k = services.OpenSubKey(name))
                            {
                                if (k == null) continue;
                                object o = k.GetValue("ImagePath");
                                string img = o == null ? "" : o.ToString();
                                if (img.Length == 0) continue;
                                try { img = Environment.ExpandEnvironmentVariables(img.Trim().Trim('"')); } catch { }
                                bool match = s.InstallDir.Length > 0 && img.IndexOf(s.InstallDir, StringComparison.OrdinalIgnoreCase) >= 0;
                                if (!match)
                                {
                                    // служба запускает exe с тем же именем, что и у программы (без полного пути не угадать — пропускаем)
                                }
                                if (match) AddUnique(s.Services, name);
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        static bool ServiceExists(string name)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = baseKey.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name))
                    return k != null;
            }
            catch { return false; }
        }

        // ------------------------------------------------------------ задачи планировщика

        static void CollectTasks(Snapshot s)
        {
            if (s.InstallDir.Length == 0) return;
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"System32\Tasks");
            if (!Directory.Exists(root)) return;
            string installDir = s.InstallDir;
            WalkDir(root, 0, 6, null, delegate(string f)
            {
                var fi = new FileInfo(f);
                if (fi.Length > 2 * 1024 * 1024) return;
                string text = File.ReadAllText(f);      // UTF-16/UTF-8 — по BOM
                if (text.IndexOf(installDir, StringComparison.OrdinalIgnoreCase) < 0) return;
                string rel = f.Substring(root.Length).TrimStart('\\');
                string taskPath = "\\" + rel.Substring(0, rel.Length - ".xml".Length);
                // системные задачи Microsoft не трогаем никогда
                if (taskPath.StartsWith("\\Microsoft\\", StringComparison.OrdinalIgnoreCase)) return;
                AddUnique(s.Tasks, taskPath);
                AddUnique(s.TaskFiles, f);
            });
        }

        // ------------------------------------------------------------ брандмауэр

        static void CollectFirewall(Snapshot s)
        {
            if (s.InstallDir.Length == 0) return;
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = baseKey.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules"))
                {
                    if (k == null) return;
                    foreach (string val in k.GetValueNames())
                    {
                        string data = FirewallValueText(k.GetValue(val));
                        if (data.Length == 0) continue;
                        string app = FirewallApp(data);
                        if (app.Length > 0 && IsUnder(app, s.InstallDir)) AddUnique(s.Firewall, val);
                    }
                }
            }
            catch { }
        }

        static string FirewallValueText(object v)
        {
            if (v == null) return "";
            string s = v as string;
            if (s != null) return s;
            byte[] b = v as byte[];
            if (b != null)
            {
                try { return Encoding.Unicode.GetString(b).TrimEnd('\0'); } catch { return ""; }
            }
            return v.ToString();
        }

        static string FirewallApp(string data)
        {
            string[] parts = data.Split('|');
            foreach (string p in parts)
            {
                if (p.StartsWith("App=", StringComparison.OrdinalIgnoreCase)) return p.Substring(4).Trim().Trim('"');
            }
            return "";
        }

        static bool FirewallExists(string name)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = baseKey.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules"))
                {
                    if (k == null) return false;
                    return k.GetValue(name) != null;
                }
            }
            catch { return false; }
        }

        // ============================================================ ожидание деинсталлятора

        static bool RegKeyExists(PcRow r)
        {
            if (r == null || r.RegKey.Length == 0 || r.RegHive.Length == 0) return false;
            try
            {
                using (RegistryKey baseKey = OpenBase(r.RegHive, r.RegView))
                using (RegistryKey k = baseKey.OpenSubKey(r.RegKey))
                    return k != null;
            }
            catch { return false; }
        }

        static RegistryKey OpenBase(string hive, int view)
        {
            RegistryHive h = string.Equals(hive, "HKCU", StringComparison.OrdinalIgnoreCase) ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;
            RegistryView v = view == 1 ? RegistryView.Registry32 : RegistryView.Registry64;
            return RegistryKey.OpenBaseKey(h, v);
        }

        static bool DirHoldsProgram(string installDir, DateTime started, bool office)
        {
            if (installDir.Length == 0 && !office) return false;
            try
            {
                foreach (Process p in Process.GetProcesses())
                {
                    try
                    {
                        string path = "";
                        try { path = p.MainModule.FileName; } catch { }
                        if (installDir.Length > 0 && path.Length > 0 && IsUnder(path, installDir)) return true;
                        if (string.Equals(p.ProcessName, "msiexec", StringComparison.OrdinalIgnoreCase))
                        {
                            try { if (p.StartTime >= started.AddSeconds(-5)) return true; } catch { }
                        }
                        // Office Click-to-Run: деинсталлятор и его клиент живут в отдельной папке (Common Files\ClickToRun),
                        // а не в папке Office — считаем их «занятыми», пока они работают
                        if (office && (string.Equals(p.ProcessName, "OfficeClickToRun", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(p.ProcessName, "OfficeC2RClient", StringComparison.OrdinalIgnoreCase)))
                        {
                            try { if (p.StartTime >= started.AddSeconds(-5)) return true; } catch { }
                        }
                    }
                    catch { }
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Ждёт, пока деинсталлятор (и его дочерние процессы) закончит. true — программа удалена
        /// (ключ Uninstall или папка установки исчезли); false — похоже, удаление отменили.
        /// </summary>
        public static bool WaitUninstaller(PcRow r, Process proc, string installDir)
        {
            DateTime started = DateTime.Now;
            bool c2r = InstalledApps.IsClickToRun(r);
            try { if (proc != null) proc.WaitForExit(30 * 60 * 1000); } catch { }
            DateTime lastAlive = DateTime.Now;
            // у компонента Office Click-to-Run папка общая с другими продуктами Office и не исчезнет —
            // признак удаления только пропавшая запись Uninstall; удаление идёт через службу ClickToRun, поэтому ждём дольше
            int maxIter = c2r ? 1700 : 400;
            for (int i = 0; i < maxIter; i++)
            {
                bool keyGone = !RegKeyExists(r);
                bool dirGone = installDir.Length == 0 || !Directory.Exists(installDir);
                if (c2r ? keyGone : (keyGone && dirGone)) break;
                bool busy = DirHoldsProgram(installDir, started, c2r);
                if (busy) lastAlive = DateTime.Now;
                // без процесса-деинсталлятора (запуск через проводник) даём больше времени на запрос UAC
                int idleLimit = c2r ? 180 : (proc == null ? 180 : 20);
                if (!busy && (DateTime.Now - lastAlive).TotalSeconds > idleLimit) break;      // никто не работает и ничего не меняется
                Thread.Sleep(700);
            }
            Thread.Sleep(700);
            bool keyStill = RegKeyExists(r);
            bool dirStill = installDir.Length > 0 && Directory.Exists(installDir);
            if (c2r) return !keyStill;
            return !keyStill || !dirStill;
        }

    }
}
