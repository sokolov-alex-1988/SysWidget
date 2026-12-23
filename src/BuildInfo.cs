// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;

namespace SysWidget
{
    /// <summary>
    /// Версия и время сборки запущенной программы. Номер берётся из AssemblyInfo.cs (там его и поднимают), а время сборки —
    /// это время записи exe: работающий exe заменить нельзя, поэтому это время именно той сборки, с которой запущен процесс.
    /// Версия остаётся прежней между выпусками, и по времени сборки видно, какая именно сборка работает.
    /// </summary>
    public static class BuildInfo
    {
        public static readonly string Version = ReadVersion();
        public static readonly DateTime Built = ReadBuilt();
        public static readonly DateTime Started = ReadStarted();

        static string ReadVersion()
        {
            try
            {
                object[] a = Assembly.GetExecutingAssembly().GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), false);
                if (a.Length > 0) return ((AssemblyInformationalVersionAttribute)a[0]).InformationalVersion;
                return Assembly.GetExecutingAssembly().GetName().Version.ToString();
            }
            catch { return "?"; }
        }

        static DateTime ReadBuilt()
        {
            try { return File.GetLastWriteTime(Assembly.GetExecutingAssembly().Location); }
            catch { return DateTime.MinValue; }
        }

        static DateTime ReadStarted()
        {
            try { return Process.GetCurrentProcess().StartTime; }
            catch { return DateTime.Now; }
        }

        /// <summary>«v1.0.0» — для строки состояния.</summary>
        public static string Short { get { return "v" + Version; } }

        /// <summary>Подробный текст для окна «О программе».</summary>
        public static string Details()
        {
            string built = Built == DateTime.MinValue ? "?" : Built.ToString("dd.MM.yyyy HH:mm", CultureInfo.CurrentCulture);
            string path = "";
            try { path = Assembly.GetExecutingAssembly().Location; } catch { }
            return "SysWidget " + Short + "\n\n"
                + Lang.S("Сборка: ", "Built: ") + built + "\n"
                + Lang.S("Запущен: ", "Started: ") + Started.ToString("dd.MM.yyyy HH:mm", CultureInfo.CurrentCulture) + "\n"
                + Lang.S("Режим: ", "Mode: ") + (AdminMode.IsElevated ? Lang.S("администратор", "administrator") : Lang.S("обычный", "standard")) + "\n"
                + Lang.S("Программа: ", "Program: ") + path + "\n"
                + Lang.S("Данные: ", "Data: ") + AppPaths.DataDir + "\n\n"
                + "Copyright (c) 2026 Aleksey Sokolov\n"
                + Lang.S("Лицензия: GNU GPL v3 (GPL-3.0-or-later) — https://www.gnu.org/licenses/gpl-3.0.html", "License: GNU GPL v3 (GPL-3.0-or-later) — https://www.gnu.org/licenses/gpl-3.0.html") + "\n"
                + Lang.S("Исходный код: ", "Source code: ") + "https://github.com/sokolov-alex-1988/SysWidget";
        }
    }
}
