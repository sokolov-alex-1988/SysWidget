// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Text.RegularExpressions;

namespace SysWidget
{
    /// <summary>Одна служба Windows.</summary>
    public sealed class SvcRow
    {
        public string Name = "";
        public string Display = "";
        public string State = "";           // Running, Stopped, Paused, Start Pending, Stop Pending, Continue Pending, Pause Pending
        public string StartMode = "";       // Auto, Manual, Disabled, Boot, System
        public bool Delayed;                // автоматически (отложенный запуск)
        public string Account = "";
        public int Pid;
        public string Description = "";
        public string PathName = "";
        public string Exe = "";             // путь к файлу, выделенный из PathName
        public string Company = "";
        public bool AcceptStop = true;
        public bool IsMicrosoft;            // файл в папке Windows или от Microsoft

        public bool Running { get { return State == "Running"; } }
    }

    /// <summary>
    /// Список служб Windows через WMI (Win32_Service): состояние, тип запуска, учётная запись, процесс, файл и компания.
    /// Читается и без прав администратора; управлять службами (запуск, остановка, тип запуска) без прав нельзя.
    /// </summary>
    public sealed class SvcCollector
    {
        readonly Dictionary<string, string[]> _meta = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);   // путь → {компания, описание файла}
        static readonly string WinDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        static readonly Regex Quoted = new Regex("^\\s*\"([^\"]+)\"", RegexOptions.Compiled);
        static readonly Regex Plain = new Regex("^\\s*(.+?\\.(?:exe|sys|dll))(?:\\s|$)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>Путь к файлу из командной строки службы: в кавычках или до расширения .exe.</summary>
        public static string ExeOf(string pathName)
        {
            if (string.IsNullOrEmpty(pathName)) return "";
            Match m = Quoted.Match(pathName);
            if (m.Success) return m.Groups[1].Value;
            m = Plain.Match(pathName);
            return m.Success ? m.Groups[1].Value : pathName.Trim();
        }

        public List<SvcRow> Sample()
        {
            var rows = new List<SvcRow>();
            try
            {
                using (var q = new ManagementObjectSearcher(
                    "SELECT Name, DisplayName, State, StartMode, DelayedAutoStart, StartName, ProcessId, Description, PathName, AcceptStop FROM Win32_Service"))
                using (var found = q.Get())
                {
                    foreach (ManagementObject o in found)
                    {
                        var r = new SvcRow();
                        r.Name = Convert.ToString(o["Name"]) ?? "";
                        r.Display = Convert.ToString(o["DisplayName"]) ?? r.Name;
                        r.State = Convert.ToString(o["State"]) ?? "";
                        r.StartMode = Convert.ToString(o["StartMode"]) ?? "";
                        try { r.Delayed = o["DelayedAutoStart"] != null && Convert.ToBoolean(o["DelayedAutoStart"]); } catch { }
                        r.Account = Convert.ToString(o["StartName"]) ?? "";
                        try { r.Pid = Convert.ToInt32(o["ProcessId"]); } catch { }
                        r.Description = (Convert.ToString(o["Description"]) ?? "").Replace('\r', ' ').Replace('\n', ' ');
                        r.PathName = Convert.ToString(o["PathName"]) ?? "";
                        try { r.AcceptStop = o["AcceptStop"] == null || Convert.ToBoolean(o["AcceptStop"]); } catch { }
                        r.Exe = ExeOf(r.PathName);
                        if (r.Exe.Length > 0)
                        {
                            string[] m = MetaOf(r.Exe);
                            r.Company = m[0];
                            r.IsMicrosoft = r.Exe.StartsWith(WinDir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)
                                            || m[0].IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0;
                        }
                        rows.Add(r);
                    }
                }
            }
            catch (Exception ex) { ErrorLog.Write("services sample", ex); }
            return rows;
        }

        string[] MetaOf(string path)
        {
            string[] m;
            if (_meta.TryGetValue(path, out m)) return m;
            m = new string[] { "", "" };
            try
            {
                if (File.Exists(path))
                {
                    FileVersionInfo v = FileVersionInfo.GetVersionInfo(path);
                    m[0] = (v.CompanyName ?? "").Trim();
                    m[1] = (v.FileDescription ?? "").Trim();
                }
            }
            catch { }
            _meta[path] = m;
            return m;
        }
    }
}
