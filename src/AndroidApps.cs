// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SysWidget
{
    /// <summary>Приложение на Android-устройстве (то, что отдаёт `pm list packages`).</summary>
    public sealed class AndroidPackage
    {
        public string Name = "";          // имя пакета
        public string Label = "";         // понятное имя, если известно, иначе пусто
        public bool System;               // системное (предустановленное)
        public bool Enabled = true;       // включено
        public bool Installed = true;     // установлено для пользователя 0
        public long ApkBytes = -1, DataBytes = -1, CacheBytes = -1;

        public string Title { get { return Label.Length > 0 ? Label : Name; } }

        public string TypeText
        {
            get { return System ? Lang.S("системное", "system") : Lang.S("обычное", "user"); }
        }

        public string StateText
        {
            get
            {
                if (!Installed) return Lang.S("удалено для пользователя", "removed for user");
                if (!Enabled) return Lang.S("отключено", "disabled");
                return Lang.S("включено", "enabled");
            }
        }
    }

    /// <summary>
    /// Данные устройства и его приложений через adb shell. Только чтение и команды,
    /// доступные оболочке adb (root не нужен).
    /// </summary>
    public static class AndroidApps
    {
        /// <summary>Пакеты, которые нельзя отключать или удалять: интерфейс, настройки, установщик, телефон.</summary>
        static readonly string[] Critical =
        {
            "android",
            "com.android.systemui",
            "com.android.settings",
            "com.android.shell",
            "com.android.packageinstaller",
            "com.google.android.packageinstaller",
            "com.android.permissioncontroller",
            "com.google.android.permissioncontroller",
            "com.android.phone",
            "com.android.providers.telephony",
            "com.android.providers.settings",
            "com.android.providers.media",
            "com.android.providers.media.module",
            "com.android.providers.downloads",
            "com.android.bluetooth",
            "com.android.nfc",
            "com.android.tv.settings",
            "com.google.android.tvlauncher",
            "com.google.android.apps.tv.launcherx",
            "com.google.android.leanbacklauncher",
            "com.google.android.tungsten.setupwraith"
        };

        /// <summary>Пакеты, которые отключать можно, но с предупреждением: ломают работу магазина и приложений.</summary>
        static readonly string[] Risky =
        {
            "com.google.android.gms",
            "com.android.vending",
            "com.google.android.gsf",
            "com.google.android.webview",
            "com.android.webview"
        };

        static readonly Dictionary<string, string> Known = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "com.google.android.youtube", "YouTube" },
            { "com.google.android.youtube.tv", "YouTube (TV)" },
            { "com.netflix.ninja", "Netflix" },
            { "com.google.android.tvlauncher", "Google TV (лаунчер)" },
            { "com.google.android.apps.tv.launcherx", "Google TV (лаунчер)" },
            { "com.android.vending", "Google Play" },
            { "com.google.android.gms", "Сервисы Google Play" },
            { "com.google.android.gsf", "Сервисы Google (GSF)" },
            { "com.android.chrome", "Chrome" },
            { "com.google.android.apps.maps", "Google Карты" },
            { "com.google.android.gm", "Gmail" },
            { "com.google.android.apps.photos", "Google Фото" },
            { "com.google.android.music", "Google Музыка" },
            { "com.google.android.videos", "Google Видео" },
            { "com.google.android.tv", "Google TV" },
            { "com.amazon.amazonvideo.livingroom", "Prime Video" },
            { "com.disney.disneyplus", "Disney+" },
            { "com.spotify.tv.android", "Spotify (TV)" },
            { "com.android.settings", "Настройки" },
            { "com.android.systemui", "Системный интерфейс" },
            { "com.android.packageinstaller", "Установщик пакетов" },
            { "com.google.android.packageinstaller", "Установщик пакетов" },
            { "com.android.tv.settings", "Настройки ТВ" },
            { "com.google.android.tv.remote.service", "Пульт Google TV" }
        };

        public static bool IsCritical(string name)
        {
            foreach (string c in Critical) if (string.Equals(c, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static bool IsRisky(string name)
        {
            foreach (string c in Risky) if (string.Equals(c, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>Понятное имя пакета, если оно известно.</summary>
        public static string KnownName(string name)
        {
            string v;
            return Known.TryGetValue(name, out v) ? v : "";
        }

        // ------------------------------------------------------------ чтение

        // ограничение времени на одну shell-команду: если телефон отключился, вкладка не ждёт минутами
        const int ShellTimeout = 12000;

        /// <summary>Прочитать пакеты устройства. Ошибки — в error, список всегда не null (пустой при ошибке).</summary>
        public static List<AndroidPackage> Load(string serial, out string error, out string info)
        {
            error = "";
            info = "";
            var list = new List<AndroidPackage>();
            string err;

            HashSet<string> installed = Packages(serial, "", out err);
            if (installed == null) { error = err; return list; }

            HashSet<string> system = Packages(serial, "-s", out err);
            if (system == null) { error = err; return list; }
            HashSet<string> enabled = Packages(serial, "-e", out err);
            if (enabled == null) { error = err; return list; }
            HashSet<string> all = Packages(serial, "-u", out err);
            if (all == null) { error = err; return list; }

            // «все известные» шире установленных: -u включает удалённые для пользователя
            var names = new HashSet<string>(installed, StringComparer.OrdinalIgnoreCase);
            foreach (string n in all) names.Add(n);

            foreach (string n in names)
            {
                var p = new AndroidPackage();
                p.Name = n;
                p.Installed = installed.Contains(n);
                p.System = system.Contains(n);
                p.Enabled = enabled.Contains(n);
                p.Label = KnownName(n);
                list.Add(p);
            }
            list.Sort(delegate(AndroidPackage a, AndroidPackage b)
            {
                // обычные приложения выше системных, внутри — по имени
                if (a.System != b.System) return a.System ? 1 : -1;
                return string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase);
            });

            Sizes(serial, list);
            info = DeviceInfo(serial);
            return list;
        }

        /// <summary>Ответ adb — ошибка, а не список пакетов? (отключённое устройство, нет прав, таймаут).</summary>
        static bool AdbError(string outp, int code)
        {
            if (string.IsNullOrEmpty(outp)) return true;
            if (outp.IndexOf("package:", StringComparison.Ordinal) >= 0) return false;
            if (code != 0) return true;
            string low = outp.ToLowerInvariant();
            return low.IndexOf("error", StringComparison.Ordinal) >= 0 || low.IndexOf("not found", StringComparison.Ordinal) >= 0
                || low.IndexOf("offline", StringComparison.Ordinal) >= 0 || low.IndexOf("unauthorized", StringComparison.Ordinal) >= 0
                || low.IndexOf("no devices", StringComparison.Ordinal) >= 0 || low.IndexOf("timeout", StringComparison.Ordinal) >= 0
                || low.IndexOf("adb:", StringComparison.Ordinal) >= 0;
        }

        static string AdbErrText(string outp)
        {
            string s = (outp ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            if (s.Length == 0) return Lang.S("устройство не ответило", "the device did not respond");
            if (s.Length > 120) s = s.Substring(0, 120) + "…";
            return s;
        }

        /// <summary>Список пакетов или null при ошибке связи (тогда error — причина, а не пустой список).</summary>
        static HashSet<string> Packages(string serial, string args, out string error)
        {
            error = "";
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int code;
            string outp = AdbClient.Shell(serial, "pm list packages " + args, ShellTimeout, out code);
            if (AdbError(outp, code)) { error = AdbErrText(outp); return null; }
            foreach (string raw in outp.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = raw.Trim();
                if (!line.StartsWith("package:", StringComparison.OrdinalIgnoreCase)) continue;
                string n = line.Substring(8).Trim();
                if (n.Length > 0) set.Add(n);
            }
            return set;
        }

        /// <summary>
        /// Размеры по пакетам из `dumpsys diskstats` (Android 8+ отдаёт appSize/dataSize/cacheSize).
        /// Формат вывода отличается между версиями Android: понимаем и «package:имя,appSize:N,...»,
        /// и «имя: appSize=N, dataSize=N, cacheSize=N», и «имя: appSize, dataSize, cacheSize» (три числа).
        /// Если устройство такого не отдаёт — размеры остаются неизвестными, это не ошибка.
        /// </summary>
        static void Sizes(string serial, List<AndroidPackage> list)
        {
            int code;
            string outp = AdbClient.Shell(serial, "dumpsys diskstats", ShellTimeout, out code);
            if (outp.Length == 0) return;

            var map = new Dictionary<string, AndroidPackage>(StringComparer.OrdinalIgnoreCase);
            foreach (AndroidPackage p in list) map[p.Name] = p;

            var keyed = new Regex(@"(appSize|dataSize|cacheSize)\s*[:=]\s*(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            var lineRe = new Regex(@"^\s*(?:package:)?([A-Za-z][A-Za-z0-9_]*(?:\.[A-Za-z0-9_]+)+)\s*[,:]\s*(.+)$", RegexOptions.CultureInvariant);
            var numRe = new Regex(@"\d+", RegexOptions.CultureInvariant);
            foreach (string raw in outp.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                Match m = lineRe.Match(raw);
                if (!m.Success) continue;
                AndroidPackage p;
                if (!map.TryGetValue(m.Groups[1].Value, out p)) continue;
                string rest = m.Groups[2].Value;
                bool any = false;
                foreach (Match km in keyed.Matches(rest))
                {
                    long v;
                    if (!long.TryParse(km.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) continue;
                    string k = km.Groups[1].Value.ToLowerInvariant();
                    if (k == "appsize") p.ApkBytes = v;
                    else if (k == "datasize") p.DataBytes = v;
                    else if (k == "cachesize") p.CacheBytes = v;
                    any = true;
                }
                if (any) continue;
                MatchCollection nums = numRe.Matches(rest);
                if (nums.Count >= 3)
                {
                    long v0, v1, v2;
                    if (long.TryParse(nums[0].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out v0)
                        && long.TryParse(nums[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out v1)
                        && long.TryParse(nums[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out v2))
                    {
                        p.ApkBytes = v0; p.DataBytes = v1; p.CacheBytes = v2;
                    }
                }
            }
        }

        /// <summary>Строка сведения об устройстве: тип, модель, версия Android, свободное место.</summary>
        public static string DeviceInfo(string serial)
        {
            string model = Prop(serial, "ro.product.model");
            string rel = Prop(serial, "ro.build.version.release");
            string ch = Prop(serial, "ro.build.characteristics");
            string kind = ch.IndexOf("tv", StringComparison.OrdinalIgnoreCase) >= 0
                ? Lang.S("телевизор", "TV")
                : Lang.S("устройство", "device");

            string free = "";
            int code;
            string df = AdbClient.Shell(serial, "df /data", ShellTimeout, out code);
            foreach (string raw in df.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = raw.Trim();
                if (!line.StartsWith("/data", StringComparison.OrdinalIgnoreCase) &&
                    line.IndexOf(" /data", StringComparison.OrdinalIgnoreCase) < 0) continue;
                string[] parts = line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 5) continue;
                // формат toybox: Filesystem 1K-blocks Used Available Use% Mounted
                string avail = parts[3];
                long kb;
                if (long.TryParse(avail, NumberStyles.Integer, CultureInfo.InvariantCulture, out kb))
                    free = Lang.S(" · свободно ", " · free ") + Size(kb * 1024);
                break;
            }
            return kind + " · " + model + " · Android " + rel + free;
        }

        static string Prop(string serial, string name)
        {
            int code;
            string v = AdbClient.Shell(serial, "getprop " + name, ShellTimeout, out code);
            return v.Replace("\r", "").Replace("\n", "").Trim();
        }

        public static string Size(long bytes)
        {
            if (bytes < 0) return "—";
            double v = bytes;
            if (v >= 1073741824.0) return (v / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture) + " " + Lang.S("ГБ", "GB");
            if (v >= 1048576.0) return (v / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " " + Lang.S("МБ", "MB");
            return (v / 1024.0).ToString("0", CultureInfo.InvariantCulture) + " " + Lang.S("КБ", "KB");
        }

        // ------------------------------------------------------------ действия

        public static string TrimCaches(string serial, out int code)
        {
            return AdbClient.Shell(serial, "pm trim-caches 100G", out code);
        }

        public static string KillBackground(string serial, out int code)
        {
            return AdbClient.Shell(serial, "am kill-all", ShellTimeout, out code);
        }

        public static string ForceStop(string serial, string package, out int code)
        {
            if (!ValidPackage(package)) { code = -1; return BadPackage(code); }
            return AdbClient.Shell(serial, "am force-stop " + package, ShellTimeout, out code);
        }

        public static string Disable(string serial, string package, out int code)
        {
            if (!ValidPackage(package)) { code = -1; return BadPackage(code); }
            return AdbClient.Shell(serial, "pm disable-user --user 0 " + package, ShellTimeout, out code);
        }

        public static string Enable(string serial, string package, out int code)
        {
            if (!ValidPackage(package)) { code = -1; return BadPackage(code); }
            return AdbClient.Shell(serial, "pm enable " + package, ShellTimeout, out code);
        }

        public static string UninstallUser(string serial, string package, out int code)
        {
            if (!ValidPackage(package)) { code = -1; return BadPackage(code); }
            return AdbClient.Shell(serial, "pm uninstall --user 0 " + package, ShellTimeout, out code);
        }

        public static string Restore(string serial, string package, out int code)
        {
            if (!ValidPackage(package)) { code = -1; return BadPackage(code); }
            return AdbClient.Shell(serial, "cmd package install-existing --user 0 " + package, ShellTimeout, out code);
        }

        /// <summary>Имя пакета Android: латинские буквы, цифры, подчёркивания через точку (защита от подстановки в adb shell).</summary>
        static readonly Regex PkgNameRe = new Regex(@"^[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z0-9_]+)+$", RegexOptions.CultureInvariant);

        public static bool ValidPackage(string package)
        {
            return !string.IsNullOrEmpty(package) && package.Length <= 255 && PkgNameRe.IsMatch(package);
        }

        static string BadPackage(int code) { return Lang.S("недопустимое имя пакета", "invalid package name"); }

        /// <summary>Пакет лаунчера (главный экран) — его удалять нельзя.</summary>
        public static string LauncherPackage(string serial)
        {
            int code;
            string outp = AdbClient.Shell(serial, "cmd package resolve-activity --brief -a android.intent.action.MAIN -c android.intent.category.HOME", ShellTimeout, out code);
            return ComponentPackage(outp);
        }

        /// <summary>Пакет текущей клавиатуры — её удалять нельзя.</summary>
        public static string KeyboardPackage(string serial)
        {
            int code;
            string outp = AdbClient.Shell(serial, "settings get secure default_input_method", ShellTimeout, out code);
            return ComponentPackage(outp);
        }

        static string ComponentPackage(string output)
        {
            string last = "";
            foreach (string raw in output.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = raw.Trim();
                if (line.Length > 0 && line.IndexOf(' ') < 0) last = line;
            }
            int slash = last.IndexOf('/');
            if (slash > 0) return last.Substring(0, slash);
            return "";
        }
    }
}
