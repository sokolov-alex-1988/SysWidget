// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace SysWidget
{
    /// <summary>Проблема, найденная вкладкой «Зависания»: зависшее приложение или растущая память.</summary>
    public sealed class WatchIssue
    {
        public string Name = "";
        public string Path = "";
        public string Kind = "hang";     // hang / leak
        public string Detail = "";
        public int Pid;
        public DateTime Since;
        public double Mb;
    }

    /// <summary>
    /// «Зависания и утечки памяти»: раз в 3 секунды проверяет окна программ (IsHungAppWindow — мгновенно,
    /// без ожидания ответа) и подозрения MemoryWatch на рост памяти. При зависании дольше 6 секунд —
    /// уведомление; при включённом автоперезапуске после 25 секунд зависания программа перезапускается
    /// с отчётом «Чёрного ящика». Кнопка «Починить» перезапускает приложение, «Завершить» — закрывает.
    /// </summary>
    public static class Watchdog
    {
        [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr hWnd);
        delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int pid);

        static readonly object Gate = new object();
        static Timer _timer;
        static readonly Dictionary<string, DateTime> _hungSince = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, DateTime> _notified = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, DateTime> _restarted = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, DateTime> _ignore = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        static List<WatchIssue> _issues = new List<WatchIssue>();
        static int _tick;
        static int _busy;
        static bool _cfgLoaded;
        static bool _autoRestart;
        static volatile bool _paused;
        public static event Action<string> Notified;

        /// <summary>Временная пауза вкладки «Зависания» (полноэкранная игра или презентация): не уведомляет и не перезапускает.</summary>
        public static void SetPaused(bool on)
        {
            if (on && !_paused) { lock (Gate) { _hungSince.Clear(); } }
            _paused = on;
        }

        static readonly HashSet<string> Skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SysWidget", "explorer", "dwm", "csrss", "wininit", "winlogon", "services", "lsass", "smss", "System", "Idle",
            "Registry", "Memory Compression", "Secure System", "SearchHost", "StartMenuExperienceHost", "ShellExperienceHost",
            "TextInputHost", "ApplicationFrameHost", "LockApp", "LogonUI", "Taskmgr"
        };

        static string CfgPath { get { return AppPaths.File_("watchdog.txt"); } }

        static void EnsureCfg()
        {
            if (_cfgLoaded) return;
            _cfgLoaded = true;
            try { if (File.Exists(CfgPath)) _autoRestart = File.ReadAllText(CfgPath).Trim() == "1"; }
            catch { }
        }

        public static bool AutoRestart
        {
            get { lock (Gate) { EnsureCfg(); return _autoRestart; } }
        }

        public static void SetAutoRestart(bool on)
        {
            lock (Gate) { EnsureCfg(); _autoRestart = on; }
            try { AtomicFile.WriteAllText(CfgPath, on ? "1" : "0"); } catch { }
        }

        public static void Start()
        {
            if (_timer != null) return;
            try { MemoryWatch.Start(); } catch { }
            _timer = new Timer(delegate { Tick(); }, null, 5000, 3000);
        }

        static void Notify(string key, string msg)
        {
            DateTime now = DateTime.Now, last;
            lock (Gate)
            {
                if (_notified.TryGetValue(key, out last) && (now - last).TotalMinutes < 10) return;
                _notified[key] = now;
                if (_ignore.TryGetValue(key, out last) && last > now) return;
            }
            try { AlertLog.Add(1, msg); } catch { }
            Action<string> h = Notified;
            if (h != null) { try { h(msg); } catch { } }
        }

        static void Tick()
        {
            // один проход за раз: таймер (раз в 3 с) и кнопка «Проверить сейчас» не должны идти
            // одновременно и менять словари наперегонки
            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return;
            try
            {
                if (_paused) return;
                _tick++;
                DateTime now = DateTime.Now;
                var found = new List<WatchIssue>();
                var alive = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // зависшие окна: один быстрый обход EnumWindows (доли миллисекунды) вместо
                // Process.MainWindowHandle по всем процессам (перебор окон для каждого — ~15 мс)
                var hungPids = new List<int>();
                int selfPid = Process.GetCurrentProcess().Id;
                try
                {
                    EnumWindows(delegate(IntPtr h, IntPtr l)
                    {
                        try
                        {
                            if (!IsWindowVisible(h)) return true;
                            if (GetWindow(h, 4) != IntPtr.Zero) return true;      // GW_OWNER: пропускаем дочерние окна и подсказки
                            int pid;
                            GetWindowThreadProcessId(h, out pid);
                            if (pid <= 4 || pid == selfPid) return true;
                            if (IsHungAppWindow(h) && !hungPids.Contains(pid)) hungPids.Add(pid);
                        }
                        catch { }
                        return true;
                    }, IntPtr.Zero);
                }
                catch (Exception ex) { ErrorLog.Write("watchdog enum", ex); }

                foreach (int hpid in hungPids)
                {
                    Process p = null;
                    try
                    {
                        try { p = Process.GetProcessById(hpid); } catch { continue; }
                        string nm = p.ProcessName;
                        if (Skip.Contains(nm) || SecurityProcs.IsProtected(nm + ".exe")) continue;
                        string key = hpid + "|" + nm;
                        alive.Add(key);
                        DateTime since;
                        lock (Gate)
                        {
                            if (!_hungSince.TryGetValue(key, out since)) { since = now; _hungSince[key] = now; }
                        }
                        double sec = (now - since).TotalSeconds;
                        if (sec < 6) continue;
                        string path = "";
                        try { path = p.MainModule.FileName; } catch { }
                        var issue = new WatchIssue
                        {
                            Name = nm, Path = path, Kind = "hang", Pid = hpid, Since = since,
                            Detail = Lang.S("не отвечает ", "not responding for ") + Math.Round(sec).ToString("0", CultureInfo.CurrentCulture) + Lang.S(" с", " s")
                        };
                        found.Add(issue);
                        Notify("hang|" + nm, Lang.S("Приложение не отвечает: ", "Application is not responding: ") + nm + Lang.S(" — откройте «Процессы → Зависания»", " — open Processes → Hangs"));
                        bool auto;
                        lock (Gate) { EnsureCfg(); auto = _autoRestart; }
                        if (auto && sec >= 25)
                        {
                            // проверка и отметка о перезапуске — под одной блокировкой, чтобы не запустить дважды
                            bool mayRestart = false;
                            lock (Gate)
                            {
                                DateTime lastR;
                                _restarted.TryGetValue(nm, out lastR);
                                if (lastR == default(DateTime) || (now - lastR).TotalMinutes >= 10)
                                {
                                    _restarted[nm] = now;
                                    mayRestart = true;
                                }
                            }
                            if (mayRestart)
                            {
                                string err = Restart(hpid, nm, path);
                                Notify("auto|" + nm, err.Length == 0
                                    ? Lang.S("Зависания: ", "Hangs: ") + nm + Lang.S(" зависло и перезапущено (отчёт «Чёрного ящика» снят)", " hung and was restarted (black box report captured)")
                                    : Lang.S("Зависания: не удалось перезапустить ", "Hangs: could not restart ") + nm + ": " + err);
                            }
                        }
                    }
                    catch { }
                    finally { try { if (p != null) p.Dispose(); } catch { } }
                }

                // подозрения на утечку памяти
                try
                {
                    foreach (MemoryGrowth g in MemoryWatch.Suspects())
                    {
                        if (g == null || string.IsNullOrEmpty(g.Name) || Skip.Contains(g.Name)) continue;
                        string key = "leak|" + g.Name;
                        alive.Add(key);
                        found.Add(new WatchIssue
                        {
                            Name = g.Name, Path = "", Kind = "leak", Pid = 0, Since = DateTime.Now, Mb = g.NowMb,
                            Detail = Lang.S("память растёт: +", "memory growing: +") + Math.Round(g.GrowthMb).ToString("0", CultureInfo.CurrentCulture)
                                + Lang.S(" МБ за ", " MB in ") + Math.Round(g.Minutes).ToString("0", CultureInfo.CurrentCulture)
                                + Lang.S(" мин (сейчас ", " min (now ") + Math.Round(g.NowMb).ToString("0", CultureInfo.CurrentCulture) + Lang.S(" МБ)", " MB)")
                        });
                        Notify("leak|" + g.Name, Lang.S("Возможна утечка памяти: ", "Possible memory leak: ") + g.Name + " (+"
                            + Math.Round(g.GrowthMb).ToString("0", CultureInfo.CurrentCulture) + Lang.S(" МБ) — «Процессы → Зависания»", " MB) — Processes → Hangs"));
                    }
                }
                catch { }

                // забыть завершившиеся зависания
                lock (Gate)
                {
                    var gone = new List<string>();
                    foreach (string k in _hungSince.Keys) if (!alive.Contains(k)) gone.Add(k);
                    foreach (string k in gone) _hungSince.Remove(k);
                    if (_tick % 100 == 0)
                    {
                        foreach (string k in new List<string>(_ignore.Keys)) if (_ignore[k] < now) _ignore.Remove(k);
                        foreach (string k in new List<string>(_notified.Keys)) if ((now - _notified[k]).TotalMinutes > 120) _notified.Remove(k);
                    }
                }

                lock (Gate)
                {
                    if (found.Count > 0 || _issues.Count > 0) _issues = found;
                    else _issues = new List<WatchIssue>();
                }
            }
            catch (Exception ex) { ErrorLog.Write("watchdog tick", ex); }
            finally { Interlocked.Exchange(ref _busy, 0); }
        }

        public static void CheckNow()
        {
            ThreadPool.QueueUserWorkItem(delegate { Tick(); });
        }

        public static List<WatchIssue> Current()
        {
            lock (Gate)
            {
                var res = new List<WatchIssue>();
                DateTime now = DateTime.Now;
                foreach (WatchIssue i in _issues)
                {
                    DateTime ig;
                    if (_ignore.TryGetValue((i.Kind == "hang" ? "hang|" : "leak|") + i.Name, out ig) && ig > now) continue;
                    res.Add(i);
                }
                return res;
            }
        }

        public static void Dismiss(string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            lock (Gate)
            {
                _ignore["hang|" + name] = DateTime.Now.AddMinutes(10);
                _ignore["leak|" + name] = DateTime.Now.AddMinutes(10);
            }
        }

        static string FindPath(string name, int pid)
        {
            try
            {
                if (pid > 0)
                {
                    using (Process p = Process.GetProcessById(pid))
                    {
                        try { return p.MainModule.FileName; } catch { }
                    }
                }
                foreach (Process p in Process.GetProcessesByName(name))
                {
                    try { string f = p.MainModule.FileName; if (!string.IsNullOrEmpty(f)) return f; } catch { }
                    finally { try { p.Dispose(); } catch { } }
                }
            }
            catch { }
            return "";
        }

        static string KillProc(string name, int pid, bool byPidOnly)
        {
            string bare = name;
            if (bare.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) bare = bare.Substring(0, bare.Length - 4);
            string self = Process.GetCurrentProcess().ProcessName;
            if (string.Equals(bare, self, StringComparison.OrdinalIgnoreCase)) return Lang.S("Это сам SysWidget.", "This is SysWidget itself.");
            if (Skip.Contains(bare) || AutoProtectedName(bare)) return Lang.S("Системный процесс не трогаем.", "A system process is not touched.");
            int killed = 0;
            if (pid > 0)
            {
                try
                {
                    using (Process p = Process.GetProcessById(pid)) { p.Kill(); killed++; }
                }
                catch { }
                return killed > 0 ? "" : Lang.S("Процесс уже завершён или недоступен.", "The process has already ended or is not accessible.");
            }
            try
            {
                foreach (Process p in Process.GetProcessesByName(bare))
                {
                    try { p.Kill(); killed++; }
                    catch { }
                    finally { try { p.Dispose(); } catch { } }
                }
            }
            catch (Exception ex) { return ex.Message; }
            return killed > 0 ? "" : Lang.S("Процесс уже завершён или недоступен.", "The process has already ended or is not accessible.");
        }

        static bool AutoProtectedName(string bare)
        {
            return bare == "System" || bare == "Idle" || bare == "Registry" || bare == "csrss" || bare == "wininit" || bare == "winlogon"
                || bare == "services" || bare == "lsass" || bare == "smss" || bare == "svchost" || bare == "Memory Compression";
        }

        static string Restart(int pid, string name, string path)
        {
            if (string.IsNullOrEmpty(path)) path = FindPath(name, pid);
            string err = KillProc(name, pid > 0 ? pid : 0, pid > 0);
            if (err.Length > 0) return err;
            try { BlackBox.CaptureRecent(); } catch { }      // отчёт «что было» до перезапуска
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return Lang.S("программа завершена, но путь к exe неизвестен — запустите её вручную", "the program was ended, but the exe path is unknown — start it manually");
            string derr = Utils.StartProgram(path, "", Path.GetDirectoryName(path));
            return derr;
        }

        /// <summary>«Починить приложение»: перезапустить (завершить и снова запустить по известному пути).</summary>
        public static string Fix(WatchIssue it)
        {
            if (it == null) return "";
            string err = Restart(it.Pid, it.Name, it.Path);
            if (err.Length == 0)
            {
                ActionLog.Add(0, Lang.S("Зависания: перезапущено ", "Hangs: restarted ") + it.Name);
                Dismiss(it.Name);
            }
            return err;
        }

        /// <summary>Завершить зависший процесс.</summary>
        public static string Kill(WatchIssue it)
        {
            if (it == null) return "";
            string err = KillProc(it.Name, it.Pid, it.Pid > 0);
            if (err.Length == 0)
            {
                ActionLog.Add(0, Lang.S("Зависания: завершено ", "Hangs: ended ") + it.Name);
                Dismiss(it.Name);
            }
            return err;
        }
    }
}
