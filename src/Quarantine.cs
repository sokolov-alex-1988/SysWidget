// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace SysWidget
{
    /// <summary>Правило карантина: имя файла программы, которую нужно завершать, как только она запустится.</summary>
    public sealed class QuarantineRule
    {
        public string Name = "";        // имя exe в нижнем регистре, например «updater.exe»
        public string Path = "";        // полный путь, если известен: правило не трогает одноимённые программы из других папок
        public DateTime Added;
        public int Count;               // сколько процессов завершено
        public DateTime Last;           // когда в последний раз
    }

    /// <summary>
    /// Карантин: список программ пользователя, которые завершаются автоматически при каждом запуске. Это не удаление и не
    /// блокировка файла — только быстрое завершение процесса (проверка раз в несколько секунд), правило можно убрать в любой момент.
    /// Если известен полный путь exe, правило завершает только этот файл, а не одноимённые программы из других папок.
    /// Системные процессы и сам SysWidget добавить нельзя. Хранится в quarantine.txt: имя, добавлено, раз, последний раз, путь
    /// через табуляцию; старые файлы без последнего поля читаются как правила «только по имени».
    /// </summary>
    public static class Quarantine
    {
        static readonly object Gate = new object();
        static List<QuarantineRule> _rules;
        static readonly Dictionary<string, DateTime> LastLog = new Dictionary<string, DateTime>();
        static readonly Dictionary<string, DateTime> LastErr = new Dictionary<string, DateTime>();
        public static volatile int Version;

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool QueryFullProcessImageNameW(IntPtr h, int flags, StringBuilder sb, ref int size);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr h);

        /// <summary>Путь exe процесса; пусто — нет доступа (такой процесс правилом с путём не завершается).</summary>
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

        static string FilePath { get { return AppPaths.File_("quarantine.txt"); } }

        static void EnsureLoaded()
        {
            if (_rules != null) return;
            _rules = new List<QuarantineRule>();
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    string[] f = line.Split('\t');
                    if (f.Length < 1 || f[0].Trim().Length == 0) continue;
                    var r = new QuarantineRule();
                    r.Name = f[0].Trim().ToLowerInvariant();
                    long t;
                    if (f.Length > 1 && long.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out t)) r.Added = new DateTime(t);
                    int c;
                    if (f.Length > 2 && int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out c)) r.Count = c;
                    if (f.Length > 3 && long.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out t)) r.Last = new DateTime(t);
                    if (f.Length > 4) r.Path = f[4].Trim();
                    _rules.Add(r);
                }
            }
            catch (Exception ex) { ErrorLog.Write("quarantine load", ex); }
        }

        static void Save()
        {
            var sb = new StringBuilder();
            foreach (QuarantineRule r in _rules)
                sb.Append(r.Name).Append('\t')
                  .Append(r.Added.Ticks.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(r.Count.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(r.Last.Ticks.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(r.Path ?? "").Append('\n');
            AtomicFile.WriteAllText(FilePath, sb.ToString());
        }

        /// <summary>Сколько программ в карантине.</summary>
        public static int Count
        {
            get { lock (Gate) { EnsureLoaded(); return _rules.Count; } }
        }

        /// <summary>Копия списка правил.</summary>
        public static List<QuarantineRule> Rules()
        {
            lock (Gate) { EnsureLoaded(); return new List<QuarantineRule>(_rules); }
        }

        public static bool Contains(string name)
        {
            name = ProcRules.Norm(name);
            lock (Gate)
            {
                EnsureLoaded();
                foreach (QuarantineRule r in _rules) if (r.Name == name) return true;
            }
            return false;
        }

        /// <summary>Полный путь правила (сравнение — без учёта регистра); пусто, если путь неизвестен.</summary>
        static string NormPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            try { return Path.GetFullPath(path.Trim()); }
            catch { return path.Trim(); }
        }

        /// <summary>Добавить правило. path — полный путь exe, если известен (иначе правило только по имени). Пустая строка — успех, иначе причина отказа.</summary>
        public static string Add(string name, string path, ICollection<string> protectedNames)
        {
            name = ProcRules.Norm(name);
            path = NormPath(path);
            if (name.Length == 0) return Lang.S("Нет имени программы.", "No program name.");
            string self = "";
            try { self = Process.GetCurrentProcess().ProcessName.ToLowerInvariant() + ".exe"; } catch { }
            if (name == self) return Lang.S("Это сам SysWidget.", "This is SysWidget itself.");
            if (protectedNames != null)
                foreach (string p in protectedNames)
                    if (string.Equals(ProcRules.Norm(p), name, StringComparison.OrdinalIgnoreCase))
                        return Lang.S("Это системный процесс Windows: его завершение приведёт к сбою.", "This is a Windows system process: ending it would crash the system.");
            lock (Gate)
            {
                EnsureLoaded();
                foreach (QuarantineRule r in _rules) if (r.Name == name) return Lang.S("Программа уже в карантине.", "The program is already quarantined.");
                _rules.Add(new QuarantineRule { Name = name, Path = path, Added = DateTime.Now });
                Save();
                Version++;
            }
            ActionLog.Add(1, Lang.S("В карантин добавлено: ", "Quarantined: ") + name);
            ChangeLog.Record("quarantine", Lang.S("В карантин добавлено: ", "Quarantined: ") + name,
                Lang.S("Убрать из карантина ", "Remove from quarantine ") + name, name, "");
            return "";
        }

        public static void Remove(string name)
        {
            name = ProcRules.Norm(name);
            lock (Gate)
            {
                EnsureLoaded();
                int n = _rules.RemoveAll(delegate(QuarantineRule r) { return r.Name == name; });
                if (n == 0) return;
                Save();
                Version++;
            }
            ActionLog.Add(1, Lang.S("Из карантина убрано: ", "Removed from quarantine: ") + name);
        }

        /// <summary>Убрать из карантина, сохранив правило в журнале отката (можно вернуть).</summary>
        public static void RemoveAndRemember(string name)
        {
            name = ProcRules.Norm(name);
            QuarantineRule old = null;
            lock (Gate)
            {
                EnsureLoaded();
                foreach (QuarantineRule r in _rules) if (r.Name == name) { old = r; break; }
            }
            if (old == null) return;
            string packed = (old.Path ?? "") + "|" + old.Added.Ticks.ToString(CultureInfo.InvariantCulture) + "|"
                + old.Count.ToString(CultureInfo.InvariantCulture) + "|" + old.Last.Ticks.ToString(CultureInfo.InvariantCulture);
            Remove(name);
            ChangeLog.Record("quarantine_restore", Lang.S("Из карантина убрано: ", "Removed from quarantine: ") + name,
                Lang.S("Вернуть в карантин ", "Restore to quarantine ") + name, name, packed);
        }

        /// <summary>Вернуть правило карантина из журнала отката.</summary>
        public static string RestorePacked(string name, string packed)
        {
            string[] f = (packed ?? "").Split('|');
            name = ProcRules.Norm(name);
            if (name.Length == 0) return Lang.S("Повреждённая запись.", "Corrupted entry.");
            long added, last; int count;
            if (f.Length < 4 || !long.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out added)) return Lang.S("Повреждённая запись.", "Corrupted entry.");
            if (!int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out count)) count = 0;
            if (!long.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out last)) last = 0;
            lock (Gate)
            {
                EnsureLoaded();
                foreach (QuarantineRule r in _rules) if (r.Name == name) return "";
                _rules.Add(new QuarantineRule
                {
                    Name = name, Path = f[0], Added = added > 0 ? new DateTime(added) : DateTime.Now,
                    Count = count, Last = last > 0 ? new DateTime(last) : DateTime.MinValue
                });
                Save();
                Version++;
            }
            ActionLog.Add(1, Lang.S("В карантин возвращено: ", "Restored to quarantine: ") + name);
            return "";
        }

        /// <summary>Завершить запущенные процессы из списка. Вызывается по таймеру; без правил почти ничего не стоит.</summary>
        public static void Tick()
        {
            List<QuarantineRule> list;
            lock (Gate)
            {
                EnsureLoaded();
                if (_rules.Count == 0) return;
                list = new List<QuarantineRule>(_rules);
            }
            bool changed = false;
            foreach (QuarantineRule rule in list)
            {
                string pn = rule.Name.EndsWith(".exe") ? rule.Name.Substring(0, rule.Name.Length - 4) : rule.Name;
                // системные и защитные процессы не завершаем даже старым правилом (см. ProcRules.Tick)
                if (!ProcessPanel.CanClose(pn)) continue;
                Process[] ps;
                try { ps = Process.GetProcessesByName(pn); } catch { continue; }
                int killed = 0;
                foreach (Process p in ps)
                {
                    try
                    {
                        // правило с путём завершает только тот же файл: одноимённая программа из другой папки остаётся
                        if (rule.Path.Length > 0 &&
                            !string.Equals(NormPath(ImagePath(p.Id)), rule.Path, StringComparison.OrdinalIgnoreCase)) continue;
                        p.Kill(); killed++;
                    }
                    catch (Exception ex)
                    {
                        // Tick идёт каждые 3 с: ошибку одного правила пишем в error.log не чаще раза в 10 минут
                        DateTime prevErr;
                        bool log;
                        lock (Gate)
                        {
                            log = !LastErr.TryGetValue(rule.Name, out prevErr) || (DateTime.Now - prevErr).TotalSeconds > 600;
                            if (log) LastErr[rule.Name] = DateTime.Now;
                        }
                        if (log) ErrorLog.Write("quarantine kill " + rule.Name, ex);
                    }
                    finally { p.Dispose(); }
                }
                if (killed == 0) continue;
                lock (Gate) { rule.Count += killed; rule.Last = DateTime.Now; changed = true; }
                DateTime prev;
                if (!LastLog.TryGetValue(rule.Name, out prev) || (DateTime.Now - prev).TotalSeconds > 30)
                {
                    LastLog[rule.Name] = DateTime.Now;
                    ActionLog.Add(1, Lang.S("Карантин завершил: ", "Quarantine ended: ") + rule.Name + (killed > 1 ? " ×" + killed : ""));
                }
            }
            if (changed)
            {
                lock (Gate) { try { Save(); } catch { } Version++; }
            }
        }
    }
}
