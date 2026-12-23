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

        /// <summary>Прочитать пакеты устройства. Ошибки — в error, список всегда не null.</summary>
        public static List<AndroidPackage> Load(string serial, out string error, out string info)
        {
            error = "";
            info = "";
            var list = new List<AndroidPackage>();

            HashSet<string> installed = Packages(serial, "", out error);
            if (installed.Count == 0 && error.Length > 0) return list;

            HashSet<string> system = Packages(serial, "-s", out error);
            HashSet<string> enabled = Packages(serial, "-e", out error);
            HashSet<string> all = Packages(serial, "-u", out error);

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

        static HashSet<string> Packages(string serial, string args, out string error)
        {
            error = "";
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int code;
            string outp = AdbClient.Shell(serial, "pm list packages " + args, out code);
            if (outp.Length == 0) { error = Lang.S("устройство не ответило", "the device did not respond"); return set; }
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
        /// Если устройство такого не отдаёт — размеры остаются неизвестными, это не ошибка.
        /// </summary>
        static void Sizes(string serial, List<AndroidPackage> list)
        {
            int code;
            string outp = AdbClient.Shell(serial, "dumpsys diskstats", out code);
            if (outp.Length == 0) return;

            var map = new Dictionary<string, AndroidPackage>(StringComparer.OrdinalIgnoreCase);
            foreach (AndroidPackage p in list) map[p.Name] = p;

            var re = new Regex(@"package:([^,\s]+),appSize:(\d+),dataSize:(\d+),cacheSize:(\d+)",
                               RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            foreach (Match m in re.Matches(outp))
            {
                AndroidPackage p;
                if (!map.TryGetValue(m.Groups[1].Value, out p)) continue;
                long v;
                if (long.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) p.ApkBytes = v;
                if (long.TryParse(m.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) p.DataBytes = v;
                if (long.TryParse(m.Groups[4].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) p.CacheBytes = v;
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
            string df = AdbClient.Shell(serial, "df /data", out code);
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
            string v = AdbClient.Shell(serial, "getprop " + name, out code);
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
            return AdbClient.Shell(serial, "am kill-all", out code);
        }

        public static string ForceStop(string serial, string package, out int code)
        {
            return AdbClient.Shell(serial, "am force-stop " + package, out code);
        }

        public static string Disable(string serial, string package, out int code)
        {
            return AdbClient.Shell(serial, "pm disable-user --user 0 " + package, out code);
        }

        public static string Enable(string serial, string package, out int code)
        {
            return AdbClient.Shell(serial, "pm enable " + package, out code);
        }

        public static string UninstallUser(string serial, string package, out int code)
        {
            return AdbClient.Shell(serial, "pm uninstall --user 0 " + package, out code);
        }

        public static string Restore(string serial, string package, out int code)
        {
            return AdbClient.Shell(serial, "cmd package install-existing --user 0 " + package, out code);
        }

        /// <summary>Пакет лаунчера (главный экран) — его удалять нельзя.</summary>
        public static string LauncherPackage(string serial)
        {
            int code;
            string outp = AdbClient.Shell(serial, "cmd package resolve-activity --brief -a android.intent.action.MAIN -c android.intent.category.HOME", out code);
            return ComponentPackage(outp);
        }

        /// <summary>Пакет текущей клавиатуры — её удалять нельзя.</summary>
        public static string KeyboardPackage(string serial)
        {
            int code;
            string outp = AdbClient.Shell(serial, "settings get secure default_input_method", out code);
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
