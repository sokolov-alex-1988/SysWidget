// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace SysWidget
{
    /// <summary>
    /// История и куки браузеров — отдельная, необратимая очистка (только по галочке и после подтверждения).
    ///
    /// Chromium-браузеры (Chrome, Edge, Brave, Vivaldi, Яндекс Браузер, Opera, Chromium): удаляются файлы профиля
    /// History (история посещений и список загрузок) и Cookies (в Network\Cookies или в корне профиля) вместе с
    /// журналами -journal/-wal/-shm. Пароли (Login Data), закладки (Bookmarks), автозаполнение (Web Data) не трогаются.
    ///
    /// Firefox: cookies.sqlite удаляется, а places.sqlite (там же лежат закладки) чистится через встроенную
    /// winsqlite3.dll: удаляются посещения и места, не входящие в закладки; затем VACUUM.
    ///
    /// Запущенный браузер держит файлы открытыми — его профили пропускаются целиком с пояснением,
    /// закрывать браузер программа не пытается.
    /// </summary>
    public static class BrowserPrivacy
    {
        /// <summary>Один профиль браузера: какие файлы истории и куков найдены и запущен ли браузер.</summary>
        public sealed class Target
        {
            public string Browser = "";       // отображаемое имя (по языку интерфейса)
            public string Profile = "";       // Default, Profile 1, имя профиля Firefox
            public string Proc = "";          // имя процесса без .exe
            public string HistoryPath = "";   // файл истории (пусто — не найден)
            public string CookiesPath = "";
            public long HistoryBytes, CookiesBytes;
            public int Files;                 // сколько основных файлов найдено (1 или 2)
            public bool Running;              // браузер запущен: профиль пропускается
            public bool IsFirefox;            // история в places.sqlite: SQL, закладки остаются
        }

        /// <summary>Итог очистки: освобождено, удалено файлов, пропущено (занято или ошибка), запущенные браузеры.</summary>
        public sealed class Result
        {
            public long Freed;
            public int Deleted;
            public int Skipped;
            public List<string> Running = new List<string>();
        }

        struct ChromiumInfo
        {
            public string Ru, En, Proc, Rel;
            public bool Roaming;
            public ChromiumInfo(string ru, string en, string proc, string rel, bool roaming)
            { Ru = ru; En = en; Proc = proc; Rel = rel; Roaming = roaming; }
        }

        static readonly ChromiumInfo[] Chromium = new ChromiumInfo[]
        {
            new ChromiumInfo("Google Chrome", "Google Chrome", "chrome", @"Google\Chrome\User Data", false),
            new ChromiumInfo("Microsoft Edge", "Microsoft Edge", "msedge", @"Microsoft\Edge\User Data", false),
            new ChromiumInfo("Яндекс Браузер", "Yandex Browser", "browser", @"Yandex\YandexBrowser\User Data", false),
            new ChromiumInfo("Brave", "Brave", "brave", @"BraveSoftware\Brave-Browser\User Data", false),
            new ChromiumInfo("Vivaldi", "Vivaldi", "vivaldi", @"Vivaldi\User Data", false),
            new ChromiumInfo("Opera", "Opera", "opera", @"Opera Software\Opera Stable", true),
            new ChromiumInfo("Opera GX", "Opera GX", "opera", @"Opera Software\Opera GX Stable", true),
            new ChromiumInfo("Chromium", "Chromium", "chrome", @"Chromium\User Data", false)
        };

        /// <summary>Результат последнего сканирования (для панели подробностей «Очистки диска»).</summary>
        public static List<Target> LastScan = new List<Target>();

        static string LocalDir() { try { return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData); } catch { return ""; } }
        static string RoamingDir() { try { return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData); } catch { return ""; } }

        /// <summary>Имена процессов известных браузеров, которые сейчас запущены (в нижнем регистре).</summary>
        internal static HashSet<string> RunningProcs()
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                Process[] ps = Process.GetProcesses();
                foreach (Process p in ps)
                {
                    try { set.Add(p.ProcessName.ToLowerInvariant()); } catch { }
                    try { p.Dispose(); } catch { }
                }
            }
            catch (Exception ex) { ErrorLog.Write("privacy procs", ex); }
            return set;
        }

        static long FileLen(string path)
        {
            try { FileInfo fi = new FileInfo(path); return fi.Exists ? fi.Length : 0; } catch { return 0; }
        }

        static void AddSidecarBytes(string main, ref long bytes, ref int files)
        {
            // основной файл уже посчитан вызывающим; здесь только журналы рядом с ним
            bytes += FileLen(main + "-journal") + FileLen(main + "-wal") + FileLen(main + "-shm");
        }

        /// <summary>Посчитать все профили (ничего не меняет).</summary>
        public static List<Target> Scan()
        {
            var l = ScanAt(LocalDir(), RoamingDir(), RunningProcs());
            LastScan = l;
            return l;
        }

        internal static List<Target> ScanAt(string local, string roaming, HashSet<string> running)
        {
            var l = new List<Target>();
            if (string.IsNullOrEmpty(local)) local = "";
            if (string.IsNullOrEmpty(roaming)) roaming = "";
            if (running == null) running = new HashSet<string>();

            foreach (ChromiumInfo info in Chromium)
            {
                string root = Path.Combine(info.Roaming ? roaming : local, info.Rel);
                if (!Directory.Exists(root)) continue;
                var profiles = new List<string>();
                try
                {
                    // Opera хранит файлы профиля прямо в корне (старые версии) или в Default/Profile N
                    if (File.Exists(Path.Combine(root, "History")) || Directory.Exists(Path.Combine(root, "Network")))
                        profiles.Add(root);
                    else
                        foreach (string d in Directory.GetDirectories(root))
                        {
                            string name = Path.GetFileName(d);
                            if (name == "Default" || name.StartsWith("Profile ", StringComparison.Ordinal)) profiles.Add(d);
                        }
                }
                catch { }
                bool run = running.Contains(info.Proc);
                foreach (string prof in profiles)
                {
                    string hist = Path.Combine(prof, "History");
                    if (!File.Exists(hist)) hist = "";
                    string ck = Path.Combine(prof, "Network", "Cookies");
                    if (!File.Exists(ck)) ck = Path.Combine(prof, "Cookies");
                    if (!File.Exists(ck)) ck = "";
                    if (hist.Length == 0 && ck.Length == 0) continue;

                    var t = new Target();
                    t.Browser = Lang.S(info.Ru, info.En);
                    t.Profile = Path.GetFileName(prof);
                    t.Proc = info.Proc;
                    t.Running = run;
                    t.HistoryPath = hist;
                    t.CookiesPath = ck;
                    if (hist.Length > 0)
                    {
                        t.HistoryBytes = FileLen(hist); t.Files++;
                        long extra = 0; int dummy = 0;
                        AddSidecarBytes(hist, ref extra, ref dummy);
                        t.HistoryBytes += extra;
                    }
                    if (ck.Length > 0)
                    {
                        t.CookiesBytes = FileLen(ck); t.Files++;
                        long extra = 0; int dummy = 0;
                        AddSidecarBytes(ck, ref extra, ref dummy);
                        t.CookiesBytes += extra;
                    }
                    l.Add(t);
                }
            }

            // Firefox: профили в Roaming\Mozilla\Firefox\Profiles\<имя>
            try
            {
                string ff = Path.Combine(roaming, @"Mozilla\Firefox\Profiles");
                if (Directory.Exists(ff))
                {
                    bool run = running.Contains("firefox");
                    foreach (string prof in Directory.GetDirectories(ff))
                    {
                        string places = Path.Combine(prof, "places.sqlite");
                        string cookies = Path.Combine(prof, "cookies.sqlite");
                        bool hasPlaces = File.Exists(places), hasCookies = File.Exists(cookies);
                        if (!hasPlaces && !hasCookies) continue;
                        var t = new Target();
                        t.Browser = Lang.S("Mozilla Firefox", "Mozilla Firefox");
                        t.Profile = Path.GetFileName(prof);
                        t.Proc = "firefox";
                        t.Running = run;
                        t.IsFirefox = true;
                        if (hasPlaces)
                        {
                            t.HistoryPath = places; t.Files++;
                            long extra = 0; int dummy = 0;
                            AddSidecarBytes(places, ref extra, ref dummy);
                            t.HistoryBytes = FileLen(places) + extra;
                        }
                        if (hasCookies)
                        {
                            t.CookiesPath = cookies; t.Files++;
                            long extra = 0; int dummy = 0;
                            AddSidecarBytes(cookies, ref extra, ref dummy);
                            t.CookiesBytes = FileLen(cookies) + extra;
                        }
                        l.Add(t);
                    }
                }
            }
            catch (Exception ex) { ErrorLog.Write("privacy ff scan", ex); }

            return l;
        }

        /// <summary>Имена запущенных сейчас браузеров через запятую (пусто — ни один не запущен).</summary>
        public static string RunningBrowserNames()
        {
            var seen = new List<string>();
            foreach (Target t in Scan())
                if (t.Running && !seen.Contains(t.Browser)) seen.Add(t.Browser);
            return string.Join(", ", seen.ToArray());
        }

        /// <summary>Удалить историю и куки во всех профилях, кроме запущенных браузеров.</summary>
        public static Result CleanAll()
        {
            return CleanAt(LocalDir(), RoamingDir(), RunningProcs());
        }

        internal static Result CleanAt(string local, string roaming, HashSet<string> running)
        {
            var r = new Result();
            List<Target> list = ScanAt(local, roaming, running);
            foreach (Target t in list)
            {
                if (t.Running)
                {
                    r.Skipped += t.Files;
                    if (!r.Running.Contains(t.Browser)) r.Running.Add(t.Browser);
                    continue;
                }
                if (t.IsFirefox)
                {
                    if (t.CookiesPath.Length > 0) DeleteSet(t.CookiesPath, r);
                    if (t.HistoryPath.Length > 0) ClearFirefoxHistory(t.HistoryPath, r);
                    continue;
                }
                if (t.HistoryPath.Length > 0) DeleteSet(t.HistoryPath, r);
                if (t.CookiesPath.Length > 0) DeleteSet(t.CookiesPath, r);
            }
            return r;
        }

        static bool DeleteOne(string path, Result r)
        {
            try
            {
                FileInfo fi = new FileInfo(path);
                if (!fi.Exists) return false;
                long len = fi.Length;
                if ((fi.Attributes & FileAttributes.ReadOnly) != 0)
                    fi.Attributes = fi.Attributes & ~FileAttributes.ReadOnly;
                fi.Delete();
                r.Freed += len; r.Deleted++;
                return true;
            }
            catch { r.Skipped++; return false; }
        }

        /// <summary>Удалить основной файл; журналы рядом (-journal/-wal/-shm) — только если основной удалился.</summary>
        static void DeleteSet(string main, Result r)
        {
            if (!DeleteOne(main, r)) return;
            DeleteOne(main + "-journal", r);
            DeleteOne(main + "-wal", r);
            DeleteOne(main + "-shm", r);
        }

        const string FirefoxClearSql =
            "PRAGMA secure_delete=ON;" +
            "DELETE FROM moz_historyvisits;" +
            "DELETE FROM moz_places WHERE id NOT IN (SELECT fk FROM moz_bookmarks WHERE fk IS NOT NULL);" +
            "VACUUM;";

        static void ClearFirefoxHistory(string places, Result r)
        {
            long before = FileLen(places) + FileLen(places + "-wal") + FileLen(places + "-shm");
            string err;
            bool ok = SqliteExec(places, FirefoxClearSql, out err);
            if (!ok)
            {
                ErrorLog.Write("privacy ff places", err ?? "");
                r.Skipped++;
                return;
            }
            long after = FileLen(places) + FileLen(places + "-wal") + FileLen(places + "-shm");
            r.Freed += Math.Max(0, before - after);
            r.Deleted++;
        }

        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string filename, out IntPtr db, int flags, IntPtr vfs);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int sqlite3_exec(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, IntPtr callback, IntPtr arg, out IntPtr errmsg);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int sqlite3_close(IntPtr db);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern void sqlite3_free(IntPtr p);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int sqlite3_prepare_v2(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int nByte, out IntPtr stmt, IntPtr tail);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int sqlite3_step(IntPtr stmt);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr sqlite3_column_text(IntPtr stmt, int iCol);
        [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int sqlite3_finalize(IntPtr stmt);

        /// <summary>Первое значение первого столбца первой строки запроса (для самопроверки). null — ошибка.</summary>
        internal static string SqliteScalar(string path, string sql, out string err)
        {
            err = "";
            IntPtr db = IntPtr.Zero, stmt = IntPtr.Zero;
            try
            {
                int rc = sqlite3_open_v2(path, out db, 0x2 | 0x10000, IntPtr.Zero);
                if (rc != 0)
                {
                    err = "open rc=" + rc;
                    if (db != IntPtr.Zero) sqlite3_close(db);
                    return null;
                }
                rc = sqlite3_prepare_v2(db, sql, -1, out stmt, IntPtr.Zero);
                if (rc != 0) { err = "prepare rc=" + rc; sqlite3_close(db); return null; }
                string res = "";
                if (sqlite3_step(stmt) == 100)     // SQLITE_ROW
                {
                    IntPtr p = sqlite3_column_text(stmt, 0);
                    if (p != IntPtr.Zero) res = Marshal.PtrToStringAnsi(p) ?? "";
                }
                sqlite3_finalize(stmt);
                sqlite3_close(db);
                return res;
            }
            catch (Exception ex)
            {
                err = ex.Message;
                try { if (stmt != IntPtr.Zero) sqlite3_finalize(stmt); } catch { }
                try { if (db != IntPtr.Zero) sqlite3_close(db); } catch { }
                return null;
            }
        }

        /// <summary>Выполнить SQL над готовым файлом SQLite (без создания нового). false — ошибка, текст в err.</summary>
        internal static bool SqliteExec(string path, string sql, out string err)
        {
            err = "";
            IntPtr db = IntPtr.Zero, msg = IntPtr.Zero;
            try
            {
                // SQLITE_OPEN_READWRITE | SQLITE_OPEN_FULLMUTEX
                int rc = sqlite3_open_v2(path, out db, 0x2 | 0x10000, IntPtr.Zero);
                if (rc != 0)
                {
                    err = "open rc=" + rc;
                    if (db != IntPtr.Zero) sqlite3_close(db);
                    return false;
                }
                rc = sqlite3_exec(db, sql, IntPtr.Zero, IntPtr.Zero, out msg);
                if (msg != IntPtr.Zero)
                {
                    try { err = Marshal.PtrToStringAnsi(msg) ?? ""; } catch { }
                    sqlite3_free(msg);
                }
                if (rc != 0) { if (err.Length == 0) err = "exec rc=" + rc; sqlite3_close(db); return false; }
                sqlite3_close(db);
                return true;
            }
            catch (Exception ex)
            {
                err = ex.Message;
                try { if (db != IntPtr.Zero) sqlite3_close(db); } catch { }
                return false;
            }
        }

        /// <summary>Краткая строка для теста: браузер, профиль, размеры, запущен.</summary>
        internal static string Describe(Target t)
        {
            return t.Browser + " / " + t.Profile + " hist=" + t.HistoryBytes + " cook=" + t.CookiesBytes + " files=" + t.Files
                + (t.Running ? " running=1" : "") + (t.IsFirefox ? " firefox=1" : "");
        }
    }
}
