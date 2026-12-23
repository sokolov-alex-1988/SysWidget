// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Globalization;
using System.Reflection;

namespace SysWidget
{
    /// <summary>Мелкие общие помощники, которые раньше повторялись в разных файлах почти слово в слово.</summary>
    public static class Utils
    {
        /// <summary>Объём в гигабайтах: «12.5 ГБ», а от 100 ГБ — без дроби («128 ГБ»).</summary>
        public static string Gb(double bytes)
        {
            return (bytes / 1073741824.0).ToString(bytes >= 107374182400.0 ? "0" : "0.#", CultureInfo.CurrentCulture) + " " + Lang.S("ГБ", "GB");
        }

        /// <summary>Куда ведёт ярлык (.lnk); пустая строка, если прочитать не удалось. Переменные среды раскрываются.</summary>
        public static string LnkTarget(string lnkPath)
        {
            try
            {
                Type shType = Type.GetTypeFromProgID("WScript.Shell");
                if (shType == null) return "";
                object sh = Activator.CreateInstance(shType);
                object lnk = shType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { lnkPath });
                object target = lnk.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, lnk, null);
                string s = Convert.ToString(target) ?? "";
                return s.Length > 0 ? Environment.ExpandEnvironmentVariables(s) : "";
            }
            catch { return ""; }
        }

        /// <summary>Имя процесса для правил: в нижнем регистре и с расширением .exe.</summary>
        public static string NormProcessName(string name)
        {
            name = (name ?? "").Trim().ToLowerInvariant();
            if (name.Length > 0 && !name.EndsWith(".exe")) name += ".exe";
            return name;
        }
    }
}
