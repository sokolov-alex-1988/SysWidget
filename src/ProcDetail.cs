// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;

namespace SysWidget
{
    /// <summary>Подробности о процессе, которые дорого собирать на каждом такте: читаются при выборе строки, в фоне.</summary>
    public sealed class ProcDetail
    {
        public int Pid;
        public string CommandLine = "";
        public string Owner = "";
        public string FileVersion = "";
        public string FileSize = "";
        public int Threads = -1, Handles = -1;
        public double PrivateMb = -1;

        /// <summary>Собрать подробности процесса (медленно: WMI; вызывать из фонового потока). Что недоступно — остаётся пустым.</summary>
        public static ProcDetail Query(int pid, string path)
        {
            var d = new ProcDetail();
            d.Pid = pid;
            try
            {
                using (Process p = Process.GetProcessById(pid))
                {
                    try { d.Threads = p.Threads.Count; } catch { }
                    try { d.Handles = p.HandleCount; } catch { }
                    try { d.PrivateMb = p.PrivateMemorySize64 / 1048576.0; } catch { }
                }
            }
            catch { }

            if (!string.IsNullOrEmpty(path))
            {
                try
                {
                    FileVersionInfo v = FileVersionInfo.GetVersionInfo(path);
                    d.FileVersion = (v.FileVersion ?? "").Trim();
                    d.FileSize = new FileInfo(path).Length / 1048576.0 >= 1
                        ? (new FileInfo(path).Length / 1048576.0).ToString("0.0", CultureInfo.CurrentCulture) + Lang.S(" МБ", " MB")
                        : (new FileInfo(path).Length / 1024.0).ToString("0", CultureInfo.CurrentCulture) + Lang.S(" КБ", " KB");
                }
                catch { }
            }

            try
            {
                using (var q = new ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE ProcessId = " + pid.ToString(CultureInfo.InvariantCulture)))
                using (var found = q.Get())
                {
                    foreach (ManagementObject o in found)
                    {
                        d.CommandLine = Convert.ToString(o["CommandLine"]) ?? "";
                        if (d.CommandLine.Length > 2000) d.CommandLine = d.CommandLine.Substring(0, 2000) + "…";
                        try
                        {
                            var args = new object[2];
                            object rc = o.InvokeMethod("GetOwner", args);
                            if (Convert.ToInt32(rc) == 0) d.Owner = Convert.ToString(args[1]) + "\\" + Convert.ToString(args[0]);
                        }
                        catch { }
                        break;
                    }
                }
            }
            catch (Exception ex) { ErrorLog.Write("proc detail", ex); }
            return d;
        }
    }
}
