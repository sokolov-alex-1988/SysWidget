// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace SysWidget
{
    /// <summary>Одна позиция в чек-листе остатков удалённой программы.</summary>
    public sealed class LeftoverItem
    {
        public string Kind = "";          // folder, file, regkey, regval, shortcut, service, task, firewall, related
        public string KindText = "";      // «Папка», «Реестр», «Связанная программа»…
        public string Name = "";          // короткое имя (папка, ключ, служба, программа)
        public string Path = "";          // где находится (полный путь, ключ реестра, путь задачи)
        public long Bytes;
        public bool Checked = true;
        public bool NeedAdmin;
        public string Why = "";           // почему считаем «своим» (для подробностей)
        // для реестра:
        public string Hive = "";          // HKLM / HKCU
        public int View;                  // 1 — 32-битная ветка
        public string Key = "";           // подключ (для regkey) или имя службы
        public string ValueName = "";     // имя значения реестра / правила брандмауэра
        public string Extra = "";         // запасное поле (файл задачи и т.п.)
        public PcRow Prog;                // для related — сама программа

        public bool IsRelated { get { return Kind == "related" && Prog != null; } }
    }

    /// <summary>Итог очистки остатков.</summary>
    public sealed class CleanResult
    {
        public int Deleted, Failed;
        public long Freed;
        public readonly List<string> Errors = new List<string>();
        public readonly List<string> Done = new List<string>();
        public int RelatedDone, RelatedFailed;
    }

    /// <summary>
    /// Удаление программы с остатками. Снимок делается ДО запуска штатного деинсталлятора:
    /// ключ Uninstall, папка установки, ярлыки, службы, задачи, правила брандмауэра, связанные
    /// компоненты. После выхода деинсталлятора всё, что осталось и принадлежит программе
    /// (папки установки и данных, кэши и логи в AppData/ProgramData/Temp, ключи реестра,
    /// ярлыки, службы, задачи, правила), попадает в чек-лист и удаляется только по команде.
    /// </summary>
    public static class AppCleanup
    {
        internal sealed class RelInfo
        {
            public PcRow Row;
            public string Why = "";
            public bool Checked;
        }

        /// <summary>Что запомнили о программе до запуска её деинсталлятора.</summary>
        public sealed class Snapshot
        {
            public PcRow Row;
            public string InstallDir = "";
            public string DisplayName = "", Publisher = "";
            public DateTime Installed;
            public readonly List<string> Keys = new List<string>();          // нормализованные ключи имени
            public readonly List<string> ExeStems = new List<string>();      // нормализованные имена exe
            public readonly List<string> Shortcuts = new List<string>();     // .lnk или папки меню «Пуск»
            public readonly List<string> Services = new List<string>();
            public readonly List<string> Tasks = new List<string>();         // путь задачи «\…»
            public readonly List<string> TaskFiles = new List<string>();
            public readonly List<string> Firewall = new List<string>();      // имена значений FirewallRules
            internal readonly List<RelInfo> Related = new List<RelInfo>();
        }

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        static readonly string[] Generic =
        {
            "desktop", "browser", "manager", "studio", "runtime", "runtimes", "update", "updater", "updates",
            "viewer", "player", "editor", "driver", "drivers", "service", "services", "tool", "tools", "app", "apps",
            "client", "server", "agent", "suite", "pro", "premium", "free", "setup", "installer", "install",
            "x64", "x86", "64", "32", "bit", "version", "for", "the", "and", "new", "standard", "edition",
            "community", "enterprise", "professional", "home", "office", "launcher", "helper", "support",
            "center", "control", "device", "platform", "framework", "package", "module", "component",
            "components", "library", "libraries", "windows", "microsoft", "system", "software", "program",
            "programs", "uninstall", "unins000", "setup", "redist", "redistributable", "x", "v"
        };

        // папки-лаунчеры и общие корни: их нельзя считать «папкой программы» (иначе при удалении
        // игры/клиента под нож попал бы весь Steam или Program Files)
        static readonly string[] SharedInstallLeaves =
        {
            "steam", "steamapps", "epic games", "gog galaxy", "gog games", "ubisoft", "ubisoft game launcher",
            "battle.net", "origin", "ea games", "ea desktop", "xboxgames", "riot games",
            "program files", "program files (x86)", "programdata", "windows", "users", "common files",
            "appdata", "local", "roaming", "documents", "desktop", "downloads", "python", "java", "jdk", "nodejs", "node.js"
        };

        static readonly Regex RedistRe = new Regex(
            @"(visual c\+\+.*redistributable|vcredist|\.net (framework|runtime|desktop runtime)|windows desktop runtime|" +
            @"microsoft \.net|directx|physx|openal|xna framework|webview2 runtime|java.*runtime|jre|microsoft edge webview2)",
            RegexOptions.IgnoreCase);

        // ============================================================ снимок

        /// <summary>Собрать сведения о программе перед запуском деинсталлятора (вызывать в фоновом потоке).</summary>
        public static Snapshot TakeSnapshot(PcRow r)
        {
            var s = new Snapshot();
            s.Row = r;
            s.DisplayName = (r.Name ?? "").Trim();
            s.Publisher = (r.Module ?? "").Trim();
            s.Installed = r.Time;
            s.InstallDir = InstallDirOf(r);
            if (s.InstallDir.Length > 0 && IsProtectedPath(s.InstallDir)) s.InstallDir = "";

            BuildKeys(s);
            CollectExeStems(s);
            CollectShortcuts(s);
            CollectServices(s);
            CollectTasks(s);
            CollectFirewall(s);
            CollectRelated(s);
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

        static string TrimDir(string d)
        {
            try { return Path.GetFullPath(d).TrimEnd('\\'); }
            catch { return d.TrimEnd('\\'); }
        }

        /// <summary>Нормализованное имя: только строчные буквы и цифры.</summary>
        static string Norm(string s)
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

        static List<string> Tokens(string name)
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

        static void CollectExeStems(Snapshot s)
        {
            if (s.InstallDir.Length > 0 && Directory.Exists(s.InstallDir))
            {
                try
                {
                    foreach (string f in Directory.GetFiles(s.InstallDir, "*.exe"))
                    {
                        string stem = Norm(Path.GetFileNameWithoutExtension(f));
                        if (stem.Length >= 5 && Array.IndexOf(Generic, stem) < 0) AddUnique(s.ExeStems, stem);
                    }
                    // exe из подпапок одного уровня (bin, app и т.п.)
                    foreach (string d in Directory.GetDirectories(s.InstallDir))
                    {
                        try
                        {
                            if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue;
                            foreach (string f in Directory.GetFiles(d, "*.exe"))
                            {
                                string stem = Norm(Path.GetFileNameWithoutExtension(f));
                                if (stem.Length >= 5 && Array.IndexOf(Generic, stem) < 0) AddUnique(s.ExeStems, stem);
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }
            string exe, args;
            InstalledApps.Split(s.Row.Path ?? "", out exe, out args);
            if (exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                string stem = Norm(Path.GetFileNameWithoutExtension(exe));
                if (stem.Length >= 5 && Array.IndexOf(Generic, stem) < 0) AddUnique(s.ExeStems, stem);
            }
        }

        static bool MatchesKey(string normName, Snapshot s)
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

        // ------------------------------------------------------------ ярлыки

        static void CollectShortcuts(Snapshot s)
        {
            var roots = new List<string>();
            AddExisting(roots, Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            AddExisting(roots, Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));
            AddExisting(roots, Environment.GetFolderPath(Environment.SpecialFolder.StartMenu));
            AddExisting(roots, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu));
            string dir = s.InstallDir;
            foreach (string root in roots)
            {
                try { ScanShortcutDir(root, root, s, dir, 0); } catch { }
            }
        }

        static void ScanShortcutDir(string root, string dir, Snapshot s, string installDir, int depth)
        {
            if (depth > 5) return;
            foreach (string sub in Directory.GetDirectories(dir))
            {
                try
                {
                    if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                    bool nameMatch = MatchesKey(Norm(Path.GetFileName(sub)), s);
                    // папка меню «Пуск» с именем программы (например, «7-Zip») — удаляется целиком
                    if (nameMatch && (root.IndexOf("Start Menu", StringComparison.OrdinalIgnoreCase) >= 0 || dir == root))
                    {
                        // только подпапки меню «Пуск», не Рабочий стол
                        if (root.IndexOf("Start Menu", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            AddUnique(s.Shortcuts, sub);
                            continue;
                        }
                    }
                    ScanShortcutDir(root, sub, s, installDir, depth + 1);
                }
                catch { }
            }
            foreach (string f in Directory.GetFiles(dir, "*.lnk"))
            {
                try
                {
                    string target = Utils.LnkTarget(f);
                    bool match = false;
                    if (installDir.Length > 0 && target.Length > 0 && IsUnder(target, installDir)) match = true;
                    if (!match && MatchesKey(Norm(Path.GetFileNameWithoutExtension(f)), s)) match = true;
                    if (match) AddUnique(s.Shortcuts, f);
                }
                catch { }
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
            try { ScanTaskDir(root, root, s, 0); } catch { }
        }

        static void ScanTaskDir(string root, string dir, Snapshot s, int depth)
        {
            if (depth > 6) return;
            foreach (string f in Directory.GetFiles(dir))
            {
                try
                {
                    var fi = new FileInfo(f);
                    if (fi.Length > 2 * 1024 * 1024) continue;
                    string text = File.ReadAllText(f);      // UTF-16/UTF-8 — по BOM
                    if (text.IndexOf(s.InstallDir, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    string rel = f.Substring(root.Length).TrimStart('\\');
                    string taskPath = "\\" + rel.Substring(0, rel.Length - ".xml".Length).Replace('\\', '\\');
                    // системные задачи Microsoft не трогаем никогда
                    if (taskPath.StartsWith("\\Microsoft\\", StringComparison.OrdinalIgnoreCase)) continue;
                    AddUnique(s.Tasks, taskPath);
                    AddUnique(s.TaskFiles, f);
                }
                catch { }
            }
            foreach (string sub in Directory.GetDirectories(dir))
            {
                try
                {
                    if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                    ScanTaskDir(root, sub, s, depth + 1);
                }
                catch { }
            }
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

        // ------------------------------------------------------------ связанные программы

        static void CollectRelated(Snapshot s)
        {
            List<PcRow> all;
            try { all = InstalledApps.Read(); } catch { return; }
            PcRow self = null;
            for (int i = 0; i < all.Count; i++)
            {
                PcRow p = all[i];
                if (SameRecord(p, s.Row)) { self = p; continue; }
            }
            for (int i = 0; i < all.Count; i++)
            {
                PcRow p = all[i];
                if (SameRecord(p, s.Row)) continue;
                if (string.Equals(p.Name, "SysWidget", StringComparison.OrdinalIgnoreCase)) continue;
                string why = "";
                bool defChecked = true;
                string pdir = InstallDirOf(p);
                if (s.InstallDir.Length > 0 && ((pdir.Length > 0 && IsUnder(pdir, s.InstallDir)) || (pdir.Length > 0 && string.Equals(pdir, s.InstallDir, StringComparison.OrdinalIgnoreCase))))
                    why = Lang.S("установлена в папке программы", "installed inside the program's folder");
                else if (s.InstallDir.Length > 0 && (p.Path ?? "").IndexOf(s.InstallDir, StringComparison.OrdinalIgnoreCase) >= 0)
                    why = Lang.S("её деинсталлятор лежит в папке программы", "its uninstaller is inside the program's folder");
                else if (s.Installed.Ticks != 0 && p.Time.Ticks != 0 && p.Time.Date == s.Installed.Date && RedistRe.IsMatch(p.Name ?? ""))
                {
                    why = Lang.S("поставлена в тот же день, что и программа; общий компонент — может понадобиться другим программам",
                                 "installed on the same day as the program; a shared component — other programs may need it");
                    defChecked = false;
                }
                if (why.Length == 0) continue;
                var ri = new RelInfo();
                ri.Row = p; ri.Why = why; ri.Checked = defChecked;
                s.Related.Add(ri);
            }
        }

        static bool SameRecord(PcRow a, PcRow b)
        {
            if (a == null || b == null) return false;
            if (a.RegKey.Length > 0 && b.RegKey.Length > 0)
                return string.Equals(a.RegHive, b.RegHive, StringComparison.OrdinalIgnoreCase) && a.RegView == b.RegView
                    && string.Equals(a.RegKey, b.RegKey, StringComparison.OrdinalIgnoreCase);
            return string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase)
                && string.Equals(a.Ver, b.Ver, StringComparison.OrdinalIgnoreCase)
                && string.Equals(a.Module, b.Module, StringComparison.OrdinalIgnoreCase);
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

        static bool DirHoldsProgram(string installDir, DateTime started)
        {
            if (installDir.Length == 0) return false;
            try
            {
                foreach (Process p in Process.GetProcesses())
                {
                    try
                    {
                        string path = "";
                        try { path = p.MainModule.FileName; } catch { }
                        if (path.Length > 0 && IsUnder(path, installDir)) return true;
                        if (string.Equals(p.ProcessName, "msiexec", StringComparison.OrdinalIgnoreCase))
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
            try { if (proc != null) proc.WaitForExit(30 * 60 * 1000); } catch { }
            DateTime lastAlive = DateTime.Now;
            for (int i = 0; i < 400; i++)
            {
                bool keyGone = !RegKeyExists(r);
                bool dirGone = installDir.Length == 0 || !Directory.Exists(installDir);
                if (keyGone && dirGone) break;
                bool busy = DirHoldsProgram(installDir, started);
                if (busy) lastAlive = DateTime.Now;
                if (!busy && (DateTime.Now - lastAlive).TotalSeconds > 20) break;      // никто не работает и ничего не меняется
                Thread.Sleep(700);
            }
            Thread.Sleep(700);
            bool keyStill = RegKeyExists(r);
            bool dirStill = installDir.Length > 0 && Directory.Exists(installDir);
            return !keyStill || !dirStill;
        }

        // ============================================================ поиск остатков

        /// <summary>Найти всё, что осталось после деинсталлятора. Вызывать в фоновом потоке.</summary>
        public static List<LeftoverItem> Scan(PcRow r, Snapshot snap)
        {
            var res = new List<LeftoverItem>();
            if (snap == null) return res;
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. папка установки
            string dir = snap.InstallDir;
            if (dir.Length > 0 && Directory.Exists(dir) && !IsProtectedPath(dir))
            {
                AddFolder(res, found, dir, Lang.S("Папка программы", "Program folder"),
                    Lang.S("папка установки из реестра", "install folder from the registry"), true);
            }

            // 2. папки данных: AppData, ProgramData, Документы, Сохранения
            ScanDataRoots(snap, res, found);
            // 3. временные файлы и папки с именем программы
            ScanTemp(snap, res, found);
            // 4. реестр
            ScanRegistry(r, snap, res, found);
            // 5. ярлыки
            for (int i = 0; i < snap.Shortcuts.Count; i++)
            {
                string p = snap.Shortcuts[i];
                if (found.Contains(p)) continue;
                if (Directory.Exists(p))
                {
                    long sz = DirSize(p);
                    Add(res, found, "shortcut", Lang.S("Папка меню «Пуск»", "Start menu folder"), Path.GetFileName(p), p, sz,
                        Lang.S("ярлыки программы в меню «Пуск»", "the program's Start menu shortcuts"), true);
                }
                else if (File.Exists(p))
                {
                    long sz = 0; try { sz = new FileInfo(p).Length; } catch { }
                    Add(res, found, "shortcut", Lang.S("Ярлык", "Shortcut"), Path.GetFileNameWithoutExtension(p), p, sz,
                        Lang.S("ярлык ведёт в папку программы", "shortcut points to the program folder"), false);
                }
            }
            // 6. службы
            for (int i = 0; i < snap.Services.Count; i++)
            {
                string svc = snap.Services[i];
                if (!ServiceExists(svc)) continue;
                Add(res, found, "service", Lang.S("Служба", "Service"), svc, @"HKLM\SYSTEM\CurrentControlSet\Services\" + svc, 0,
                    Lang.S("запускает файл из папки программы", "starts a file from the program folder"), true);
            }
            // 7. задачи планировщика
            for (int i = 0; i < snap.Tasks.Count; i++)
            {
                string tf = i < snap.TaskFiles.Count ? snap.TaskFiles[i] : "";
                if (tf.Length > 0 && !File.Exists(tf)) continue;
                var it = Add(res, found, "task", Lang.S("Задача планировщика", "Scheduled task"), snap.Tasks[i], snap.Tasks[i], 0,
                    Lang.S("запускает файл из папки программы", "starts a file from the program folder"), true);
                it.Extra = tf;
            }
            // 8. правила брандмауэра
            for (int i = 0; i < snap.Firewall.Count; i++)
            {
                string fw = snap.Firewall[i];
                if (!FirewallExists(fw)) continue;
                Add(res, found, "firewall", Lang.S("Правило брандмауэра", "Firewall rule"), fw, fw, 0,
                    Lang.S("разрешает программе сеть", "allows the program through the firewall"), true);
            }
            // 9. связанные программы
            if (snap.Related.Count > 0)
            {
                List<PcRow> now = null;
                try { now = InstalledApps.Read(); } catch { }
                for (int i = 0; i < snap.Related.Count; i++)
                {
                    RelInfo ri = snap.Related[i];
                    PcRow cur = null;
                    if (now != null)
                        for (int j = 0; j < now.Count; j++) if (SameRecord(now[j], ri.Row)) { cur = now[j]; break; }
                    if (cur == null) continue;
                    var it = new LeftoverItem();
                    it.Kind = "related";
                    it.KindText = Lang.S("Связанная программа", "Related program");
                    it.Name = cur.Name;
                    it.Path = string.Join(" · ", new string[] { cur.Module, cur.Ver }.WhereNonEmpty());
                    it.Why = ri.Why;
                    it.Checked = ri.Checked;
                    it.Prog = cur;
                    it.Bytes = (long)cur.Ms;
                    res.Add(it);
                }
            }

            res.Sort(delegate(LeftoverItem a, LeftoverItem b)
            {
                int ka = KindOrder(a.Kind), kb = KindOrder(b.Kind);
                if (ka != kb) return ka.CompareTo(kb);
                if (a.Bytes != b.Bytes) return b.Bytes.CompareTo(a.Bytes);
                return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            });
            return res;
        }

        static int KindOrder(string k)
        {
            switch (k)
            {
                case "folder": return 0;
                case "file": return 1;
                case "shortcut": return 2;
                case "regkey": return 3;
                case "regval": return 4;
                case "service": return 5;
                case "task": return 6;
                case "firewall": return 7;
                case "related": return 8;
                default: return 9;
            }
        }

        static LeftoverItem Add(List<LeftoverItem> res, HashSet<string> found, string kind, string kindText, string name,
            string path, long bytes, string why, bool admin)
        {
            if (path.Length == 0) return null;
            string fk = kind + "|" + path;
            if (found != null && !found.Add(fk)) return null;
            var it = new LeftoverItem();
            it.Kind = kind; it.KindText = kindText; it.Name = name; it.Path = path; it.Bytes = bytes;
            it.Why = why; it.NeedAdmin = admin;
            res.Add(it);
            return it;
        }

        static void AddFolder(List<LeftoverItem> res, HashSet<string> found, string path, string name, string why, bool admin)
        {
            path = TrimDir(path);
            if (path.Length == 0 || IsProtectedPath(path)) return;
            long sz = DirSize(path);
            Add(res, found, "folder", Lang.S("Папка", "Folder"), name, path, sz, why, admin || IsAdminOnlyPath(path));
        }

        static bool IsAdminOnlyPath(string path)
        {
            string p = path;
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            return (pf.Length > 0 && IsUnder(p, pf)) || (pf86.Length > 0 && IsUnder(p, pf86))
                || (win.Length > 0 && (Utils.PathWithin(p, win) || string.Equals(p.TrimEnd('\\'), win.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)));
        }

        static void ScanDataRoots(Snapshot s, List<LeftoverItem> res, HashSet<string> found)
        {
            if (s.Keys.Count == 0 && s.ExeStems.Count == 0) return;
            var roots1 = new List<string>();
            // Program Files сюда не входит: папку установки берём из InstallDirOf, а поиск
            // «по имени» там задевал бы общие папки вроде Program Files\Python
            AddExisting(roots1, Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
            AddExisting(roots1, Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
            AddExisting(roots1, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
            AddExisting(roots1, Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string saved = Path.Combine(profile, "Saved Games");
            if (Directory.Exists(saved)) roots1.Add(saved);
            string low = Path.Combine(profile, @"AppData\LocalLow");
            string myGames = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games");
            foreach (string root in roots1)
            {
                try { ScanOneRoot(root, s, res, found, 2); } catch { }
            }
            if (Directory.Exists(low)) { try { ScanOneRoot(low, s, res, found, 2); } catch { } }
            if (Directory.Exists(myGames)) { try { ScanOneRoot(myGames, s, res, found, 1); } catch { } }
        }

        static void ScanOneRoot(string root, Snapshot s, List<LeftoverItem> res, HashSet<string> found, int depth)
        {
            string rootName = Path.GetFileName(root.TrimEnd('\\'));
            string why = Lang.S("папка данных с именем программы", "data folder named after the program");
            foreach (string sub in Directory.GetDirectories(root))
            {
                try
                {
                    if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                    string name = Path.GetFileName(sub);
                    string mk = MatchedKey(Norm(name), s);
                    if (mk.Length > 0)
                    {
                        if (LooksLikeSharedParent(sub, mk)) continue;
                        // не удаляем саму корневую папку профиля/Program Files, только её подпапки
                        AddFolder(res, found, sub, name, why, false);
                        continue;
                    }
                    if (depth > 1)
                    {
                        // вложенные: Publisher\App, My Games\Game, Documents\Vendor\App
                        foreach (string sub2 in Directory.GetDirectories(sub))
                        {
                            try
                            {
                                if ((File.GetAttributes(sub2) & FileAttributes.ReparsePoint) != 0) continue;
                                string name2 = Path.GetFileName(sub2);
                                string mk2 = MatchedKey(Norm(name2), s);
                                if (mk2.Length == 0 || LooksLikeSharedParent(sub2, mk2)) continue;
                                AddFolder(res, found, sub2, name2, why, false);
                                // родительская папка издателя могла остаться пустой — запомним для уборки
                                AddEmptyParentHint(res, sub, root);
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }
        }

        // список родителей-кандидатов на удаление, если опустеют (передаётся через статические данные в Extra нельзя — храним в конце списка)
        static void AddEmptyParentHint(List<LeftoverItem> res, string parent, string root)
        {
            // помечаем как папку с нулевым размером и особым видом «folder»? Нет: убирать родителя
            // будем при очистке, если после удаления вложенной папки он пуст — решение принимает Clean.
            // Здесь просто запоминаем путь в статическом словаре к текущему сканированию.
            string key = parent.ToLowerInvariant();
            lock (EmptyParents) EmptyParents[key] = root.TrimEnd('\\');
        }

        static readonly Dictionary<string, string> EmptyParents = new Dictionary<string, string>();
        static readonly object EmptyGate = new object();

        static void ScanTemp(Snapshot s, List<LeftoverItem> res, HashSet<string> found)
        {
            string tmp = "";
            try { tmp = Path.GetTempPath(); } catch { }
            if (tmp.Length == 0 || !Directory.Exists(tmp)) return;
            foreach (string sub in Directory.GetDirectories(tmp))
            {
                try
                {
                    string name = Norm(Path.GetFileName(sub));
                    if (name.Length < 4) continue;
                    bool match = false;
                    for (int i = 0; i < s.Keys.Count && !match; i++) if (s.Keys[i].Length >= 4 && name.StartsWith(s.Keys[i])) match = true;
                    for (int i = 0; i < s.ExeStems.Count && !match; i++) if (s.ExeStems[i].Length >= 5 && name.StartsWith(s.ExeStems[i])) match = true;
                    if (match) AddFolder(res, found, sub, Path.GetFileName(sub), Lang.S("временная папка программы", "the program's temporary folder"), false);
                }
                catch { }
            }
            foreach (string f in Directory.GetFiles(tmp))
            {
                try
                {
                    string fn = Path.GetFileNameWithoutExtension(f);
                    string name = Norm(fn);
                    if (name.Length < 4) continue;
                    bool match = false;
                    for (int i = 0; i < s.Keys.Count && !match; i++) if (s.Keys[i].Length >= 4 && name.StartsWith(s.Keys[i])) match = true;
                    if (!match) continue;
                    long sz = 0; try { sz = new FileInfo(f).Length; } catch { }
                    Add(res, found, "file", Lang.S("Файл", "File"), Path.GetFileName(f), f, sz,
                        Lang.S("временный файл программы", "the program's temporary file"), false);
                }
                catch { }
            }
        }

        // ------------------------------------------------------------ реестр

        static void ScanRegistry(PcRow r, Snapshot s, List<LeftoverItem> res, HashSet<string> found)
        {
            // 1. собственный ключ Uninstall (бывает, что деинсталлятор его оставляет)
            if (r.RegKey.Length > 0 && RegKeyExists(r))
            {
                AddRegKey(res, found, r.RegHive, r.RegView, r.RegKey, Lang.S("запись в «Установленных программах»", "the entry in Programs and Features"));
            }
            // 2. другие записи Uninstall, ведущие в папку программы
            if (s.InstallDir.Length > 0)
            {
                string[] hives = { "HKLM", "HKCU" };
                for (int hi = 0; hi < 2; hi++)
                {
                    for (int view = 0; view < (hi == 0 ? 2 : 1); view++)
                    {
                        try
                        {
                            using (RegistryKey baseKey = OpenBase(hives[hi], view))
                            using (RegistryKey root = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                            {
                                if (root == null) continue;
                                foreach (string sub in root.GetSubKeyNames())
                                {
                                    try
                                    {
                                        string keyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + sub;
                                        if (string.Equals(keyPath, r.RegKey, StringComparison.OrdinalIgnoreCase) && string.Equals(hives[hi], r.RegHive, StringComparison.OrdinalIgnoreCase) && view == r.RegView) continue;
                                        using (RegistryKey k = root.OpenSubKey(sub))
                                        {
                                            if (k == null) continue;
                                            string loc = Convert.ToString(k.GetValue("InstallLocation") ?? "").Trim().Trim('"');
                                            string un = Convert.ToString(k.GetValue("UninstallString") ?? "");
                                            bool hit = (loc.Length > 0 && (IsUnder(loc, s.InstallDir) || string.Equals(loc.TrimEnd('\\'), s.InstallDir, StringComparison.OrdinalIgnoreCase)))
                                                || (un.Length > 0 && un.IndexOf(s.InstallDir, StringComparison.OrdinalIgnoreCase) >= 0);
                                            if (hit) AddRegKey(res, found, hives[hi], view, keyPath, Lang.S("запись об установленном компоненте в папке программы", "an installed-component entry inside the program folder"));
                                        }
                                    }
                                    catch { }
                                }
                            }
                        }
                        catch { }
                    }
                }
            }
            // 3. ключи Software\<Имя> (HKCU, HKLM 64/32)
            ScanSoftwareBranch("HKCU", 0, s, res, found);
            ScanSoftwareBranch("HKLM", 0, s, res, found);
            ScanSoftwareBranch("HKLM", 1, s, res, found);
            // 4. App Paths
            ScanAppPaths("HKLM", 0, s, res, found);
            ScanAppPaths("HKLM", 1, s, res, found);
            ScanAppPaths("HKCU", 0, s, res, found);
            // 5. автозагрузка Run/RunOnce
            ScanRun("HKCU", 0, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", s, res, found);
            ScanRun("HKCU", 0, @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", s, res, found);
            ScanRun("HKCU", 0, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", s, res, found);
            ScanRun("HKCU", 0, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce", s, res, found);
            ScanRun("HKLM", 0, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", s, res, found);
            ScanRun("HKLM", 0, @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", s, res, found);
            ScanRun("HKLM", 1, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", s, res, found);
            ScanRun("HKLM", 1, @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", s, res, found);
        }

        static void AddRegKey(List<LeftoverItem> res, HashSet<string> found, string hive, int view, string key, string why)
        {
            if (IsProtectedRegPath(key)) return;
            string disp = DisplayRegPath(hive, view, key);
            var it = Add(res, found, "regkey", Lang.S("Ключ реестра", "Registry key"), key.Substring(key.LastIndexOf('\\') + 1), disp, 0, why,
                !string.Equals(hive, "HKCU", StringComparison.OrdinalIgnoreCase));
            if (it != null) { it.Hive = hive; it.View = view; it.Key = key; }
        }

        static void ScanSoftwareBranch(string hive, int view, Snapshot s, List<LeftoverItem> res, HashSet<string> found)
        {
            try
            {
                using (RegistryKey baseKey = OpenBase(hive, view))
                using (RegistryKey software = baseKey.OpenSubKey("SOFTWARE"))
                {
                    if (software == null) return;
                    foreach (string c in software.GetSubKeyNames())
                    {
                        try
                        {
                            if (IsSkipSoftware(c)) continue;
                            string ck = "SOFTWARE\\" + c;
                            if (MatchesKey(Norm(c), s))
                            {
                                AddRegKey(res, found, hive, view, ck, Lang.S("ключ настроек программы", "the program's settings key"));
                                continue;
                            }
                            using (RegistryKey k = software.OpenSubKey(c))
                            {
                                if (k == null) continue;
                                foreach (string g in k.GetSubKeyNames())
                                {
                                    try
                                    {
                                        if (!MatchesKey(Norm(g), s)) continue;
                                        AddRegKey(res, found, hive, view, ck + "\\" + g, Lang.S("ключ настроек программы", "the program's settings key"));
                                    }
                                    catch { }
                                }
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        static bool IsSkipSoftware(string c)
        {
            string n = c.ToLowerInvariant();
            return n == "classes" || n == "policies" || n == "clients" || n == "registeredapplications"
                || n == "wow6432node" || n == "microsoft" || n == "windows";
        }

        static void ScanAppPaths(string hive, int view, Snapshot s, List<LeftoverItem> res, HashSet<string> found)
        {
            if (s.ExeStems.Count == 0 && s.InstallDir.Length == 0) return;
            try
            {
                using (RegistryKey baseKey = OpenBase(hive, view))
                using (RegistryKey ap = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths"))
                {
                    if (ap == null) return;
                    foreach (string sub in ap.GetSubKeyNames())
                    {
                        try
                        {
                            string stem = Norm(Path.GetFileNameWithoutExtension(sub));
                            bool match = false;
                            if (stem.Length >= 3)
                                for (int i = 0; i < s.ExeStems.Count; i++) if (s.ExeStems[i] == stem) match = true;
                            if (!match && s.InstallDir.Length > 0)
                            {
                                using (RegistryKey k = ap.OpenSubKey(sub))
                                {
                                    if (k != null)
                                    {
                                        string def = Convert.ToString(k.GetValue("") ?? "").Trim().Trim('"');
                                        if (def.Length > 0 && IsUnder(def, s.InstallDir)) match = true;
                                    }
                                }
                            }
                            if (match) AddRegKey(res, found, hive, view, @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + sub,
                                Lang.S("запись App Paths программы", "the program's App Paths entry"));
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        static void ScanRun(string hive, int view, string keyPath, Snapshot s, List<LeftoverItem> res, HashSet<string> found)
        {
            if (s.InstallDir.Length == 0) return;
            try
            {
                using (RegistryKey baseKey = OpenBase(hive, view))
                using (RegistryKey k = baseKey.OpenSubKey(keyPath))
                {
                    if (k == null) return;
                    foreach (string name in k.GetValueNames())
                    {
                        try
                        {
                            string data = Convert.ToString(k.GetValue(name) ?? "");
                            if (data.Length == 0 || data.IndexOf(s.InstallDir, StringComparison.OrdinalIgnoreCase) < 0) continue;
                            string disp = DisplayRegPath(hive, view, keyPath) + " → " + name;
                            var it = Add(res, found, "regval", Lang.S("Автозагрузка (реестр)", "Startup (registry)"), name, disp, 0,
                                Lang.S("запускает файл из папки программы", "starts a file from the program folder"),
                                !string.Equals(hive, "HKCU", StringComparison.OrdinalIgnoreCase));
                            if (it != null) { it.Hive = hive; it.View = view; it.Key = keyPath; it.ValueName = name; }
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        public static string DisplayRegPath(string hive, int view, string key)
        {
            string k = key;
            if (view == 1 && string.Equals(hive, "HKLM", StringComparison.OrdinalIgnoreCase)
                && k.StartsWith("SOFTWARE\\", StringComparison.OrdinalIgnoreCase)
                && !k.StartsWith("SOFTWARE\\WOW6432Node\\", StringComparison.OrdinalIgnoreCase))
                k = "SOFTWARE\\WOW6432Node\\" + k.Substring(9);
            return hive + "\\" + k;
        }

        static bool IsProtectedRegPath(string key)
        {
            if (string.IsNullOrEmpty(key)) return true;
            string k = key.Trim().TrimEnd('\\').ToLowerInvariant();
            string[] exact =
            {
                "software", "software\\microsoft", "software\\microsoft\\windows", "software\\microsoft\\windows\\currentversion",
                "software\\wow6432node", "software\\wow6432node\\microsoft", "software\\wow6432node\\microsoft\\windows",
                "system", "system\\currentcontrolset", "system\\currentcontrolset\\services",
                "software\\classes", "software\\policies", "system\\currentcontrolset\\control"
            };
            if (Array.IndexOf(exact, k) >= 0) return true;
            if (k.StartsWith("software\\microsoft\\windows\\currentversion\\run", StringComparison.Ordinal)) return true;
            if (k.StartsWith("system\\", StringComparison.Ordinal)) return true;
            return false;
        }

        // ------------------------------------------------------------ размеры

        static long DirSize(string dir)
        {
            long total = 0;
            try { SizeWalk(dir, ref total, 0); } catch { }
            return total;
        }

        static void SizeWalk(string dir, ref long total, int depth)
        {
            if (depth > 40) return;
            try
            {
                foreach (string f in Directory.GetFiles(dir))
                {
                    try
                    {
                        FileInfo fi = new FileInfo(f);
                        if ((fi.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        total += fi.Length;
                    }
                    catch { }
                }
                foreach (string d in Directory.GetDirectories(dir))
                {
                    try
                    {
                        if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue;
                        SizeWalk(d, ref total, depth + 1);
                    }
                    catch { }
                }
            }
            catch { }
        }

        // ============================================================ защита путей

        /// <summary>Путь, который нельзя удалять ни при каких условиях (корни дисков, Windows, Program Files целиком, профиль, SysWidget).</summary>
        public static bool IsProtectedPath(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return true;
                string p = path.Trim().Trim('"');
                if (p.IndexOfAny(new[] { '*', '?', '<', '>', '|', '\t', '\r', '\n' }) >= 0) return true;
                p = Path.GetFullPath(p).TrimEnd('\\');
                string root = Path.GetPathRoot(p);
                if (string.IsNullOrEmpty(root)) return true;
                if (p.Length <= root.TrimEnd('\\').Length) return true;      // сам диск
                string[] forbid =
                {
                    Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                    Environment.GetFolderPath(Environment.SpecialFolder.System),
                    Environment.GetFolderPath(Environment.SpecialFolder.SystemX86),
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Saved Games"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"AppData\LocalLow"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
                    Path.GetTempPath().TrimEnd('\\'),
                    AppPaths.AppDir.TrimEnd('\\')
                };
                for (int i = 0; i < forbid.Length; i++)
                {
                    if (string.IsNullOrEmpty(forbid[i])) continue;
                    if (string.Equals(p, forbid[i].TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return true;
                }
                string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                if (win.Length > 0 && IsUnder(p, win)) return true;
                string app = AppPaths.AppDir.TrimEnd('\\');
                if (p.StartsWith(app, StringComparison.OrdinalIgnoreCase)) return true;      // сама программа и её папка
                string users = Path.Combine(Path.GetPathRoot(p), "Users");
                if (string.Equals(p, users, StringComparison.OrdinalIgnoreCase)) return true;
                // путь-предок нашей папки (например, весь Program Files — уже отсечён, но на всякий случай)
                if (app.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase)) return true;
                return false;
            }
            catch { return true; }
        }

        // ============================================================ удаление

        /// <summary>Удалить файл или папку (с содержимым). null — успех, иначе причина; "ACCESS" — нужны права администратора.</summary>
        public static string DeletePath(string path, ref long freed)
        {
            try
            {
                if (IsProtectedPath(path)) return Lang.S("защищённый путь", "protected path");
                if (Directory.Exists(path))
                {
                    bool access = false;
                    string other = null;
                    DeleteDirRec(path, ref freed, ref access, ref other, 0);
                    if (Directory.Exists(path)) return access ? "ACCESS" : (other ?? Lang.S("не удалось удалить папку", "could not delete the folder"));
                    return null;
                }
                if (File.Exists(path))
                {
                    try
                    {
                        FileAttributes a = File.GetAttributes(path);
                        if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, a & ~FileAttributes.ReadOnly);
                        long sz = 0; try { sz = new FileInfo(path).Length; } catch { }
                        File.Delete(path);
                        freed += sz;
                        return null;
                    }
                    catch (UnauthorizedAccessException) { return "ACCESS"; }
                    catch (Exception ex) { return ex.Message; }
                }
                return null;      // уже нет
            }
            catch (UnauthorizedAccessException) { return "ACCESS"; }
            catch (Exception ex) { return ex.Message; }
        }

        static void DeleteDirRec(string dir, ref long freed, ref bool access, ref string other, int depth)
        {
            if (depth > 60) return;
            try
            {
                if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0)
                {
                    // ссылка/точка соединения — удаляем только её саму, внутрь не ходим
                    try { Directory.Delete(dir, false); } catch (UnauthorizedAccessException) { access = true; } catch (Exception ex) { if (other == null) other = ex.Message; }
                    return;
                }
            }
            catch (UnauthorizedAccessException) { access = true; return; }
            catch { return; }
            foreach (string f in Directory.GetFiles(dir))
            {
                try
                {
                    FileAttributes a = File.GetAttributes(f);
                    if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(f, a & ~FileAttributes.ReadOnly);
                    long sz = 0; try { if ((a & FileAttributes.ReparsePoint) == 0) sz = new FileInfo(f).Length; } catch { }
                    File.Delete(f);
                    freed += sz;
                }
                catch (UnauthorizedAccessException) { access = true; }
                catch (Exception ex) { if (other == null) other = ex.Message; }
            }
            foreach (string d in Directory.GetDirectories(dir))
            {
                DeleteDirRec(d, ref freed, ref access, ref other, depth + 1);
                try { if (Directory.Exists(d) && Directory.GetFileSystemEntries(d).Length == 0) Directory.Delete(d, false); } catch { }
            }
            try { Directory.Delete(dir, false); }
            catch (UnauthorizedAccessException) { access = true; }
            catch (Exception ex) { if (other == null) other = ex.Message; }
        }

        public static string DeleteRegKey(string hive, int view, string key)
        {
            try
            {
                if (IsProtectedRegPath(key)) return Lang.S("защищённый ключ реестра", "protected registry key");
                int slash = key.LastIndexOf('\\');
                if (slash <= 0) return Lang.S("защищённый ключ реестра", "protected registry key");
                string parent = key.Substring(0, slash), leaf = key.Substring(slash + 1);
                using (RegistryKey baseKey = OpenBase(hive, view))
                using (RegistryKey p = baseKey.OpenSubKey(parent, true))
                {
                    if (p == null) return null;
                    p.DeleteSubKeyTree(leaf, false);
                }
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        public static string DeleteRegValue(string hive, int view, string key, string valueName)
        {
            try
            {
                using (RegistryKey baseKey = OpenBase(hive, view))
                using (RegistryKey k = baseKey.OpenSubKey(key, true))
                {
                    if (k == null) return null;
                    k.DeleteValue(valueName, false);
                }
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        public static string DeleteFirewallRule(string valueName)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = baseKey.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules", true))
                {
                    if (k == null) return null;
                    object v = k.GetValue(valueName);
                    if (v == null) return null;
                    string data = FirewallValueText(v);
                    if (FirewallApp(data).Length == 0) return Lang.S("правило не привязано к программе", "the rule is not bound to a program");
                    k.DeleteValue(valueName, false);
                }
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        public static bool BackupReg(string hive, int view, string key, string file)
        {
            try
            {
                string dir = Path.GetDirectoryName(file);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string full = DisplayRegPath(hive, view, key);
                var psi = new ProcessStartInfo("reg.exe", "export \"" + full + "\" \"" + file + "\" /y");
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                using (Process p = Process.Start(psi))
                {
                    if (p != null) p.WaitForExit(15000);
                }
                return File.Exists(file);
            }
            catch { return false; }
        }

        // ============================================================ очистка

        /// <summary>
        /// Удалить отмеченные остатки. Связанные программы удаляются их штатными деинсталляторами;
        /// файлы и ключи — сразу, а то, что требует прав администратора, — через помощника (один запрос UAC).
        /// </summary>
        public static CleanResult Clean(List<LeftoverItem> items, Action<string> progress)
        {
            var res = new CleanResult();
            var ops = new List<string>();
            var opRefs = new List<LeftoverItem>();
            string backupDir = Path.Combine(AppPaths.DataDir, "backup", "uninstall-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", Inv));
            var related = new List<LeftoverItem>();

            foreach (LeftoverItem it in items)
            {
                if (!it.Checked) continue;
                if (it.IsRelated) { related.Add(it); continue; }
                if (progress != null) progress(Lang.S("удаляю: ", "deleting: ") + it.Name);
                switch (it.Kind)
                {
                    case "folder":
                    case "file":
                    case "shortcut":
                        {
                            long freed = 0;
                            string err = DeletePath(it.Path, ref freed);
                            if (err == null)
                            {
                                res.Deleted++; res.Freed += freed; res.Done.Add(it.Path);
                                CleanEmptyParent(it.Path);
                            }
                            else if (err == "ACCESS")
                            {
                                ops.Add("DEL\t" + it.Path);
                                opRefs.Add(it);
                            }
                            else { res.Failed++; res.Errors.Add(it.Path + ": " + err); }
                        }
                        break;
                    case "regkey":
                        if (string.Equals(it.Hive, "HKCU", StringComparison.OrdinalIgnoreCase))
                        {
                            string bf = Path.Combine(backupDir, SafeName(it.Key) + ".reg");
                            BackupReg(it.Hive, it.View, it.Key, bf);
                            string err = DeleteRegKey(it.Hive, it.View, it.Key);
                            if (err == null) { res.Deleted++; res.Done.Add(it.Path); }
                            else { res.Failed++; res.Errors.Add(it.Path + ": " + err); }
                        }
                        else
                        {
                            ops.Add("REG\t" + it.Hive + "\t" + it.View.ToString(Inv) + "\t" + it.Key + "\t" + Path.Combine(backupDir, SafeName(it.Key) + ".reg"));
                            opRefs.Add(it);
                        }
                        break;
                    case "regval":
                        if (string.Equals(it.Hive, "HKCU", StringComparison.OrdinalIgnoreCase))
                        {
                            string err = DeleteRegValue(it.Hive, it.View, it.Key, it.ValueName);
                            if (err == null) { res.Deleted++; res.Done.Add(it.Path); }
                            else { res.Failed++; res.Errors.Add(it.Path + ": " + err); }
                        }
                        else
                        {
                            ops.Add("REGVAL\t" + it.Hive + "\t" + it.View.ToString(Inv) + "\t" + it.Key + "\t" + it.ValueName);
                            opRefs.Add(it);
                        }
                        break;
                    case "service":
                        ops.Add("SVC\t" + it.Key);
                        opRefs.Add(it);
                        break;
                    case "task":
                        ops.Add("TASK\t" + it.Path);
                        opRefs.Add(it);
                        break;
                    case "firewall":
                        ops.Add("FWVALUE\t" + it.ValueName);
                        opRefs.Add(it);
                        break;
                    default:
                        break;
                }
            }

            if (ops.Count > 0)
            {
                if (progress != null) progress(Lang.S("удаляю с правами администратора: ", "deleting with administrator rights: ") + ops.Count);
                List<string> results;
                string jerr = AdminHelper.RunCleanOps(ops, out results);
                if (jerr != null)
                {
                    for (int i = 0; i < opRefs.Count; i++) { res.Failed++; res.Errors.Add(Label(opRefs[i]) + ": " + jerr); }
                }
                else
                {
                    for (int i = 0; i < opRefs.Count; i++)
                    {
                        string rr = i < results.Count ? results[i] : "OK";
                        LeftoverItem it = opRefs[i];
                        if (rr == "OK" || rr.StartsWith("OK\t"))
                        {
                            res.Deleted++;
                            res.Freed += it.Bytes;
                            res.Done.Add(it.Path);
                            if (it.Kind == "folder") CleanEmptyParent(it.Path);
                        }
                        else
                        {
                            string msg = rr.StartsWith("ERR\t") ? rr.Substring(4) : rr;
                            res.Failed++;
                            res.Errors.Add(Label(it) + ": " + msg);
                        }
                    }
                }
            }

            // связанные программы — их собственными деинсталляторами, по очереди
            foreach (LeftoverItem it in related)
            {
                if (progress != null) progress(Lang.S("удаляю связанную программу: ", "uninstalling a related program: ") + it.Name);
                try
                {
                    Process proc;
                    string err = InstalledApps.Uninstall(it.Prog, out proc);
                    if (err != null) { res.RelatedFailed++; res.Failed++; res.Errors.Add(it.Name + ": " + err); continue; }
                    bool gone = WaitUninstaller(it.Prog, proc, InstallDirOf(it.Prog));
                    if (gone) { res.RelatedDone++; res.Deleted++; res.Done.Add(it.Name); }
                    else { res.RelatedFailed++; res.Failed++; res.Errors.Add(it.Name + ": " + Lang.S("деинсталлятор не завершил удаление (отменено?)", "the uninstaller did not finish (cancelled?)")); }
                }
                catch (Exception ex)
                {
                    res.RelatedFailed++; res.Failed++; res.Errors.Add(it.Name + ": " + ex.Message);
                }
            }
            return res;
        }

        static string Label(LeftoverItem it)
        {
            return it.Name.Length > 0 ? it.Name + " (" + it.Path + ")" : it.Path;
        }

        static string SafeName(string s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length && sb.Length < 60; i++)
            {
                char c = s[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-') sb.Append(c); else if (c == '\\') sb.Append('_');
            }
            return sb.Length == 0 ? "key" : sb.ToString();
        }

        /// <summary>Если после удаления вложенной папки родитель (например, издатель в AppData) опустел — убрать и его.</summary>
        static void CleanEmptyParent(string deletedPath)
        {
            try
            {
                string parent = Path.GetDirectoryName(deletedPath.TrimEnd('\\'));
                if (string.IsNullOrEmpty(parent) || IsProtectedPath(parent)) return;
                string root;
                lock (EmptyGate)
                {
                    if (!EmptyParents.TryGetValue(parent.ToLowerInvariant(), out root)) return;
                    EmptyParents.Remove(parent.ToLowerInvariant());
                }
                if (!Directory.Exists(parent)) return;
                if (Directory.GetFileSystemEntries(parent).Length == 0) Directory.Delete(parent, false);
            }
            catch { }
        }
    }

    static class StringArrayExt
    {
        /// <summary>Отбрасывает пустые строки (для Join).</summary>
        public static string[] WhereNonEmpty(this string[] a)
        {
            var l = new List<string>();
            for (int i = 0; i < a.Length; i++) if (!string.IsNullOrEmpty(a[i])) l.Add(a[i]);
            return l.ToArray();
        }
    }
}
