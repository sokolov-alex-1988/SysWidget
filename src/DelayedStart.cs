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
using System.Threading;

namespace SysWidget
{
    /// <summary>Запись, запуск которой отложен силами SysWidget.</summary>
    public sealed class DelayedEntry
    {
        public string Key = "";         // «вид|имя значения или файла|название» — по нему запись находится при сканировании
        public int Sec;                 // через сколько секунд после входа запускать
        public string Exe = "";
        public string Args = "";
        public string Name = "";
    }

    /// <summary>
    /// Отложенный запуск записей автозагрузки (реестр и папки «Автозагрузка»). Исходная запись отключается (флаг StartupApproved),
    /// а SysWidget при входе в Windows сам запускает программу через заданное время; так программы стартуют не разом. SysWidget
    /// сам должен запускаться при входе. Если виджет работает с правами администратора, программа запускается через проводник,
    /// чтобы не унаследовать повышенные права. За один сеанс входа запуск делается один раз (повторный запуск виджета ничего не запускает).
    /// Список — delayed.txt: «ключ, секунд, файл, аргументы, название» через табуляцию.
    /// </summary>
    public static class DelayedStart
    {
        static readonly object Gate = new object();
        static List<DelayedEntry> _items;

        [DllImport("kernel32.dll")]
        static extern ulong GetTickCount64();

        static string FilePath { get { return AppPaths.File_("delayed.txt"); } }
        static string StatePath { get { return AppPaths.File_("delayed-session.txt"); } }

        public static string KeyOf(StartupItem it) { return it.Kind + "|" + it.RegName + "|" + it.Name; }

        static void EnsureLoaded()
        {
            if (_items != null) return;
            _items = new List<DelayedEntry>();
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    string[] f = line.Split('\t');
                    int sec;
                    if (f.Length < 5 || !int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out sec)) continue;
                    _items.Add(new DelayedEntry { Key = f[0], Sec = sec, Exe = f[2], Args = f[3], Name = f[4] });
                }
            }
            catch (Exception ex) { ErrorLog.Write("delayed load", ex); }
        }

        static void Save()
        {
            var sb = new StringBuilder();
            foreach (DelayedEntry e in _items)
                sb.Append(e.Key.Replace('\t', ' ')).Append('\t').Append(e.Sec.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(e.Exe.Replace('\t', ' ')).Append('\t').Append(e.Args.Replace('\t', ' ')).Append('\t').Append(e.Name.Replace('\t', ' ')).Append('\n');
            AtomicFile.WriteAllText(FilePath, sb.ToString());
        }

        public static DelayedEntry Find(StartupItem it)
        {
            string key = KeyOf(it);
            lock (Gate)
            {
                EnsureLoaded();
                foreach (DelayedEntry e in _items) if (e.Key == key) return e;
            }
            return null;
        }

        public static List<DelayedEntry> All()
        {
            lock (Gate) { EnsureLoaded(); return new List<DelayedEntry>(_items); }
        }

        /// <summary>Разобрать команду на файл и аргументы: в кавычках или до «.exe».</summary>
        public static void Split(string command, out string exe, out string args)
        {
            string c = Environment.ExpandEnvironmentVariables((command ?? "").Trim());
            exe = c; args = "";
            if (c.Length == 0) return;
            if (c[0] == '"')
            {
                int e = c.IndexOf('"', 1);
                if (e > 1) { exe = c.Substring(1, e - 1); args = c.Substring(e + 1).Trim(); }
                else exe = c.Substring(1);
                return;
            }
            int i = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (i > 0) { exe = c.Substring(0, i + 4); args = c.Substring(i + 4).Trim(); return; }
            int sp = c.IndexOf(' ');
            if (sp > 0) { exe = c.Substring(0, sp); args = c.Substring(sp + 1).Trim(); }
        }

        /// <summary>Отложить запись: отключает исходную и запоминает. Пустая строка — успех, иначе причина.</summary>
        public static string Add(StartupItem it, int sec)
        {
            if (it.Kind > 3) return Lang.S("Для задач и служб задержка задаётся в самой задаче или службе.", "For tasks and services the delay is set in the task or service itself.");
            if (it.IsSelf) return Lang.S("Это сам виджет: он должен стартовать сразу.", "This is the widget itself: it must start at once.");
            if (!it.CanToggle) return it.Lock;
            string exe, args;
            Split(it.Command, out exe, out args);
            if (exe.Length == 0) return Lang.S("Не удалось определить программу.", "Could not determine the program.");
            if (it.Enabled)
            {
                string err = Autostart.SetEnabled(it, false);
                if (err.Length > 0) return err;
            }
            lock (Gate)
            {
                EnsureLoaded();
                string key = KeyOf(it);
                _items.RemoveAll(delegate(DelayedEntry e) { return e.Key == key; });
                _items.Add(new DelayedEntry { Key = key, Sec = sec, Exe = exe, Args = args, Name = it.Name });
                Save();
            }
            return "";
        }

        /// <summary>Забыть запись (исходная остаётся как есть).</summary>
        public static void Forget(StartupItem it)
        {
            string key = KeyOf(it);
            lock (Gate)
            {
                EnsureLoaded();
                if (_items.RemoveAll(delegate(DelayedEntry e) { return e.Key == key; }) > 0) Save();
            }
        }

        // ------------------------------------------------------------ запуск при входе

        /// <summary>Метка сеанса входа: время старта проводника (он стартует один раз за вход), с точностью до минуты.</summary>
        static string SessionId()
        {
            try
            {
                DateTime best = DateTime.MaxValue;
                foreach (Process p in Process.GetProcessesByName("explorer"))
                {
                    try { if (p.StartTime < best) best = p.StartTime; } catch { }
                    finally { p.Dispose(); }
                }
                if (best != DateTime.MaxValue) return best.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);
            }
            catch { }
            return DateTime.Now.AddMilliseconds(-(double)GetTickCount64()).ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture);
        }

        /// <summary>Вызывается при старте виджета: если в этом сеансе входа ещё не запускали, ставит таймеры на запуск отложенных программ.</summary>
        public static void RunSession()
        {
            try
            {
                List<DelayedEntry> list = All();
                if (list.Count == 0) return;
                string sid = SessionId();
                // запуск вручную посреди сеанса не должен перезапускать программы: считаем только виджет, стартовавший вскоре после входа
                string last = File.Exists(StatePath) ? File.ReadAllText(StatePath).Trim() : "";
                if (last == sid) return;
                AtomicFile.WriteAllText(StatePath, sid);
                DateTime login = DateTime.Now;
                try
                {
                    DateTime ex = DateTime.MaxValue;
                    foreach (Process p in Process.GetProcessesByName("explorer")) { try { if (p.StartTime < ex) ex = p.StartTime; } catch { } finally { p.Dispose(); } }
                    if (ex != DateTime.MaxValue) login = ex;
                }
                catch { }
                foreach (DelayedEntry e in list)
                {
                    DelayedEntry entry = e;
                    // отсчёт от входа, а не от старта виджета: если виджет поднялся позже, часть времени уже прошла
                    double wait = entry.Sec - (DateTime.Now - login).TotalSeconds;
                    if (wait < 1) wait = 1;
                    var timer = new System.Threading.Timer(delegate { Launch(entry); }, null, (int)(wait * 1000), Timeout.Infinite);
                    lock (Gate) Timers.Add(timer);
                }
                ActionLog.Add(0, Lang.S("Отложенный запуск автозагрузки: программ ", "Delayed startup: programs ") + list.Count);
            }
            catch (Exception ex) { ErrorLog.Write("delayed run", ex); }
        }

        static readonly List<System.Threading.Timer> Timers = new List<System.Threading.Timer>();      // чтобы таймеры не собрал сборщик мусора

        static void Launch(DelayedEntry e)
        {
            try
            {
                if (!File.Exists(e.Exe)) { ErrorLog.Write("delayed launch", "no file: " + e.Exe); return; }
                string workDir = "";
                try { workDir = Path.GetDirectoryName(e.Exe); } catch { }
                if (AdminMode.IsElevated)
                {
                    // из повышенного процесса программа запустилась бы с правами администратора: просим проводник (он без повышения)
                    string lnk = Path.Combine(Path.GetTempPath(), "swd-" + Guid.NewGuid().ToString("N") + ".lnk");
                    Type t = Type.GetTypeFromProgID("WScript.Shell");
                    dynamic sh = Activator.CreateInstance(t);
                    dynamic sc = sh.CreateShortcut(lnk);
                    sc.TargetPath = e.Exe;
                    sc.Arguments = e.Args;
                    sc.WorkingDirectory = workDir;
                    sc.Save();
                    Process.Start("explorer.exe", "\"" + lnk + "\"");
                    var del = new System.Threading.Timer(delegate { try { File.Delete(lnk); } catch { } }, null, 20000, Timeout.Infinite);
                    lock (Gate) Timers.Add(del);
                }
                else
                {
                    var psi = new ProcessStartInfo(e.Exe, e.Args);
                    psi.UseShellExecute = true;
                    psi.WorkingDirectory = workDir;
                    Process.Start(psi);
                }
                ActionLog.Add(0, Lang.S("Отложенный запуск: ", "Delayed start: ") + e.Name);
            }
            catch (Exception ex) { ErrorLog.Write("delayed launch " + e.Name, ex); }
        }
    }
}
