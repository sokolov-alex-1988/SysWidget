// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace SysWidget
{
    /// <summary>
    /// Единые действия над системой для всех вкладок: службы, автозагрузка, план питания, процессы.
    /// Каждое изменение записывается в журнал действий и откат (ChangeLog), чтобы «Правила», трей и «Разгон»
    /// работали одинаково и всё можно было вернуть.
    /// </summary>
    public static class SysActions
    {
        const uint PROCESS_SUSPEND_RESUME = 0x0800;
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("ntdll.dll")] static extern int NtSuspendProcess(IntPtr h);
        [DllImport("ntdll.dll")] static extern int NtResumeProcess(IntPtr h);

        // ------------------------------------------------------------ план питания

        /// <summary>Переключить план питания и записать откат. donePrefix + имя нового плана, undoPrefix + имя старого.</summary>
        public static string SetPowerPlan(Guid id, string donePrefix, string undoPrefix)
        {
            Guid prev = PowerPlan.Active();
            if (prev == id) return "";
            if (!PowerPlan.Set(id)) return Lang.S("Windows не приняла план питания.", "Windows did not accept the power plan.");
            if (!string.IsNullOrEmpty(donePrefix) && prev != Guid.Empty)
            {
                string prevName = prev.ToString(), newName = id.ToString();
                foreach (PowerScheme x in PowerPlan.List())
                {
                    if (x.Id == prev) prevName = x.Name;
                    if (x.Id == id) newName = x.Name;
                }
                ChangeLog.Record("power", donePrefix + newName, undoPrefix + prevName, prev.ToString(), "");
            }
            return "";
        }

        // ------------------------------------------------------------ службы

        /// <summary>Запуск sc.exe с ожиданием; код выхода, −1 — не запустился, −2 — не дождались.</summary>
        public static int RunSc(string args, int timeoutMs)
        {
            try
            {
                var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "sc.exe"), args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    p.StandardOutput.ReadToEnd();
                    p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } return -2; }
                    return p.ExitCode;
                }
            }
            catch (Exception ex)
            {
                ErrorLog.Write("sc " + args, ex);
                return -1;
            }
        }

        public static int StopService(string name) { return RunSc("stop \"" + name + "\"", 20000); }
        public static int SetServiceStart(string name, string mode) { return RunSc("config \"" + name + "\" start= " + mode, 20000); }

        /// <summary>Записать успешную остановку службы в журнал и откат; key — ключ для предложений правил (пусто — без него).</summary>
        public static void RecordServiceStopped(string name, string display, string actionKey)
        {
            ActionLog.Add(0, Lang.S("Остановлена служба: ", "Service stopped: ") + display, actionKey ?? "");
            ChangeLog.Record("svc", Lang.S("Остановлена служба: ", "Service stopped: ") + display,
                Lang.S("Запустить службу ", "Start the service ") + name, name, "start");
        }

        // ------------------------------------------------------------ автозагрузка

        /// <summary>Отключить запись автозагрузки, записав в откат. changeText — строка журнала действий.</summary>
        public static string DisableStartup(StartupItem s, string changeText, string actionKey, bool logAction)
        {
            if (s == null) return "";
            string err = Autostart.SetEnabled(s, false);
            if (err.Length > 0) return err;
            if (logAction && !string.IsNullOrEmpty(changeText)) ActionLog.Add(0, changeText, actionKey ?? "");
            ChangeLog.Record("autostart", changeText, Lang.S("Включить автозагрузку ", "Enable startup ") + s.Name, s.Name,
                s.Kind + "|" + s.RegName + "|" + s.Ref + "|1");
            return "";
        }

        // ------------------------------------------------------------ процессы

        public static int SuspendPid(int pid, bool suspend)
        {
            if (pid <= 4) return 1;
            IntPtr h = OpenProcess(PROCESS_SUSPEND_RESUME, false, pid);
            if (h == IntPtr.Zero) return 1;
            try { return (suspend ? NtSuspendProcess(h) : NtResumeProcess(h)) == 0 ? 0 : 1; }
            finally { CloseHandle(h); }
        }

        /// <summary>Приостановить или возобновить процессы. Возвращает число неудач.</summary>
        public static int SuspendPids(IList<int> pids, bool suspend)
        {
            int failed = 0;
            if (pids == null) return 0;
            foreach (int pid in pids) if (SuspendPid(pid, suspend) != 0) failed++;
            return failed;
        }

        public static bool KillPid(int pid)
        {
            if (pid <= 4) return false;
            try { using (Process p = Process.GetProcessById(pid)) p.Kill(); return true; }
            catch (ArgumentException) { return true; }             // уже завершился
            catch (Exception ex) { ErrorLog.Write("kill " + pid, ex); return false; }
        }

        /// <summary>Завершить процессы. Возвращает число неудач.</summary>
        public static int KillPids(IList<int> pids)
        {
            int failed = 0;
            if (pids == null) return 0;
            foreach (int pid in pids) if (!KillPid(pid)) failed++;
            return failed;
        }
    }
}
