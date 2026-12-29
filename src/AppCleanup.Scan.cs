// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;

namespace SysWidget
{
    public static partial class AppCleanup
    {
        // ============================================================ поиск остатков

        /// <summary>Найти всё, что осталось после деинсталлятора. Вызывать в фоновом потоке.</summary>
        public static List<LeftoverItem> Scan(PcRow r, Snapshot snap)
        {
            var res = new List<LeftoverItem>();
            if (snap == null) return res;
            // компонент общей установки Office Click-to-Run: папка (Program Files\Microsoft Office), службы и ключи
            // общие с Word/Excel — «остатки» удалять нельзя, иначе снесём соседние продукты Office
            if (InstalledApps.IsClickToRun(r)) return res;
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. папка установки
            string dir = snap.InstallDir;
            if (dir.Length > 0 && Directory.Exists(dir) && !IsProtectedPath(dir))
            {
                AddFolder(res, found, dir, Lang.S("Папка программы", "Program folder"),
                    Lang.S("папка установки из реестра", "install folder from the registry"));
            }

            // 2. папки данных: AppData, ProgramData, Документы, Сохранения
            ScanDataRoots(snap, res, found);
            // 3. реестр
            ScanRegistry(r, snap, res, found);
            // 4. ярлыки
            for (int i = 0; i < snap.Shortcuts.Count; i++)
            {
                string p = snap.Shortcuts[i];
                if (found.Contains(p)) continue;
                if (Directory.Exists(p))
                {
                    long sz = DirSize(p);
                    Add(res, found, "shortcut", Lang.S("Папка меню «Пуск»", "Start menu folder"), Path.GetFileName(p), p, sz,
                        Lang.S("ярлыки программы в меню «Пуск»", "the program's Start menu shortcuts"));
                }
                else if (File.Exists(p))
                {
                    long sz = 0; try { sz = new FileInfo(p).Length; } catch { }
                    Add(res, found, "shortcut", Lang.S("Ярлык", "Shortcut"), Path.GetFileNameWithoutExtension(p), p, sz,
                        Lang.S("ярлык ведёт в папку программы", "shortcut points to the program folder"));
                }
            }
            // 5. службы
            for (int i = 0; i < snap.Services.Count; i++)
            {
                string svc = snap.Services[i];
                if (!ServiceExists(svc)) continue;
                Add(res, found, "service", Lang.S("Служба", "Service"), svc, @"HKLM\SYSTEM\CurrentControlSet\Services\" + svc, 0,
                    Lang.S("запускает файл из папки программы", "starts a file from the program folder"));
            }
            // 6. задачи планировщика
            for (int i = 0; i < snap.Tasks.Count; i++)
            {
                string tf = i < snap.TaskFiles.Count ? snap.TaskFiles[i] : "";
                if (tf.Length > 0 && !File.Exists(tf)) continue;
                var it = Add(res, found, "task", Lang.S("Задача планировщика", "Scheduled task"), snap.Tasks[i], snap.Tasks[i], 0,
                    Lang.S("запускает файл из папки программы", "starts a file from the program folder"));
                it.Extra = tf;
            }
            // 7. правила брандмауэра
            for (int i = 0; i < snap.Firewall.Count; i++)
            {
                string fw = snap.Firewall[i];
                if (!FirewallExists(fw)) continue;
                Add(res, found, "firewall", Lang.S("Правило брандмауэра", "Firewall rule"), fw, fw, 0,
                    Lang.S("разрешает программе сеть", "allows the program through the firewall"));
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
                default: return 9;
            }
        }

        static LeftoverItem Add(List<LeftoverItem> res, HashSet<string> found, string kind, string kindText, string name,
            string path, long bytes, string why)
        {
            if (path.Length == 0) return null;
            string fk = kind + "|" + path;
            if (found != null && !found.Add(fk)) return null;
            var it = new LeftoverItem();
            it.Kind = kind; it.KindText = kindText; it.Name = name; it.Path = path; it.Bytes = bytes;
            it.Why = why;
            res.Add(it);
            return it;
        }

        static void AddFolder(List<LeftoverItem> res, HashSet<string> found, string path, string name, string why)
        {
            path = TrimDir(path);
            if (path.Length == 0 || IsProtectedPath(path)) return;
            long sz = DirSize(path);
            Add(res, found, "folder", Lang.S("Папка", "Folder"), name, path, sz, why);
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
            string why = Lang.S("папка данных с именем программы", "data folder named after the program");
            WalkDir(root, 0, depth - 1, delegate(string sub, int d)
            {
                string name = Path.GetFileName(sub);
                string mk = MatchedKey(Norm(name), s);
                if (mk.Length == 0) return true;
                if (LooksLikeSharedParent(sub, mk)) return false;
                // не удаляем саму корневую папку профиля/Program Files, только её подпапки
                AddFolder(res, found, sub, name, why);
                // родительская папка издателя могла остаться пустой — запомним для уборки
                if (d > 0) AddEmptyParentHint(res, Path.GetDirectoryName(sub), root);
                return false;
            }, null);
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
            // 4. автозагрузка Run/RunOnce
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
            var it = Add(res, found, "regkey", Lang.S("Ключ реестра", "Registry key"), key.Substring(key.LastIndexOf('\\') + 1), disp, 0, why);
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
                                Lang.S("запускает файл из папки программы", "starts a file from the program folder"));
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

        internal static bool IsProtectedRegPath(string key)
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

    }
}
