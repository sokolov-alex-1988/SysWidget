// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;

namespace SysWidget
{
    /// <summary>Один драйвер Windows (Win32_SystemDriver).</summary>
    public sealed class DrvRow
    {
        public string Name = "";
        public string Display = "";
        public string State = "";           // Running, Stopped
        public string StartMode = "";       // Boot, System, Auto, Manual, Disabled
        public string Description = "";
        public string PathName = "";
        public string File = "";            // нормализованный путь к .sys
        public string Kind = "";            // Kernel Driver, File System Driver, Recognizer Driver
        public string Company = "";
        public string Version = "";
        public DateTime Date;               // дата изменения файла
        public bool IsMicrosoft;

        public bool Running { get { return State == "Running"; } }
    }

    /// <summary>
    /// Список драйверов через WMI (Win32_SystemDriver): состояние, тип запуска, файл, компания, версия и дата файла.
    /// Подпись файла проверяет SigCheck (WinVerifyTrust, в фоне с кэшем). Только просмотр: драйверы отсюда не запускаются,
    /// не останавливаются и не удаляются.
    /// </summary>
    public sealed class DrvCollector
    {
        readonly Dictionary<string, string[]> _meta = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);   // путь → {компания, версия, дата в тиках}
        static readonly string WinDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        /// <summary>Путь к файлу драйвера из PathName: бывают «\SystemRoot\…», «\??\C:\…», «System32\drivers\…» и обычные.</summary>
        public static string FileOf(string pathName)
        {
            string p = (pathName ?? "").Trim().Trim('"');
            if (p.Length == 0) return "";
            if (p.StartsWith("\\??\\", StringComparison.Ordinal)) p = p.Substring(4);
            if (p.StartsWith("\\SystemRoot\\", StringComparison.OrdinalIgnoreCase)) p = Path.Combine(WinDir, p.Substring(12));
            else if (p.StartsWith("system32\\", StringComparison.OrdinalIgnoreCase)) p = Path.Combine(WinDir, p);
            else if (!Path.IsPathRooted(p)) p = Path.Combine(WinDir, "System32", "drivers", p);
            return Environment.ExpandEnvironmentVariables(p);
        }

        public List<DrvRow> Sample()
        {
            var rows = new List<DrvRow>();
            try
            {
                using (var q = new ManagementObjectSearcher("SELECT Name, DisplayName, State, StartMode, Description, PathName, ServiceType FROM Win32_SystemDriver"))
                using (var found = q.Get())
                {
                    foreach (ManagementObject o in found)
                    {
                        var r = new DrvRow();
                        r.Name = Convert.ToString(o["Name"]) ?? "";
                        r.Display = Convert.ToString(o["DisplayName"]) ?? r.Name;
                        r.State = Convert.ToString(o["State"]) ?? "";
                        r.StartMode = Convert.ToString(o["StartMode"]) ?? "";
                        r.Description = (Convert.ToString(o["Description"]) ?? "").Replace('\r', ' ').Replace('\n', ' ');
                        r.PathName = Convert.ToString(o["PathName"]) ?? "";
                        r.Kind = Convert.ToString(o["ServiceType"]) ?? "";
                        r.File = FileOf(r.PathName);
                        if (r.File.Length > 0)
                        {
                            string[] m = MetaOf(r.File);
                            r.Company = m[0];
                            r.Version = m[1];
                            long t;
                            if (long.TryParse(m[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out t) && t > 0) r.Date = new DateTime(t);
                            r.IsMicrosoft = r.Company.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0;
                        }
                        rows.Add(r);
                    }
                }
            }
            catch (Exception ex) { ErrorLog.Write("drivers sample", ex); }
            return rows;
        }

        string[] MetaOf(string path)
        {
            string[] m;
            if (_meta.TryGetValue(path, out m)) return m;
            m = new string[] { "", "", "0" };
            try
            {
                if (System.IO.File.Exists(path))
                {
                    FileVersionInfo v = FileVersionInfo.GetVersionInfo(path);
                    m[0] = (v.CompanyName ?? "").Trim();
                    m[1] = (v.FileVersion ?? "").Trim();
                    m[2] = System.IO.File.GetLastWriteTime(path).Ticks.ToString(CultureInfo.InvariantCulture);
                }
            }
            catch { }
            _meta[path] = m;
            return m;
        }
    }
}
