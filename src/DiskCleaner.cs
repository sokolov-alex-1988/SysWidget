// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace SysWidget
{
    /// <summary>
    /// Очистка мусора и безопасных кэшей без прав администратора и драйверов.
    ///
    /// Что считается безопасным: только то, что Windows и программы пересоздают сами —
    /// временные файлы, отчёты об ошибках, кэш значков и эскизов, шейдерный кэш,
    /// кэш браузеров. Корзина — отдельная категория, по умолчанию выключена: очищается
    /// безвозвратно, поэтому включается только галочкой. История и куки браузеров — тоже
    /// отдельная выключенная по умолчанию категория (<see cref="BrowserPrivacy"/>): обычные
    /// проходы (CleanSafe, «Ускорить ПК», «Регламент», правила) её не трогают.
    /// Не трогаем в обычной очистке: «Загрузки», куки, пароли, историю, папки Windows, требующие администратора (SoftwareDistribution, Prefetch);
    /// Windows.old — в «Глубокой очистке», там же, где WinSxS.
    ///
    /// Защита: ссылки и точки соединения (junction) не раскрываются; файлы, занятые
    /// программами, пропускаются; временные файлы моложе суток не удаляются —
    /// их может использовать работающий установщик.
    /// </summary>
    public static class DiskCleaner
    {
        /// <summary>Одно место для очистки: папка, маска файлов, вглубь ли, минимальный возраст.</summary>
        internal sealed class Spot
        {
            public string Dir;
            public string Pattern;
            public bool Deep;
            public int MinAgeHours;
        }

        public sealed class Category
        {
            public string NameRu, NameEn;
            public string Name { get { return Lang.S(NameRu, NameEn); } }
            internal Func<List<Spot>> Spots;

            /// <summary>Найдено при последней проверке, байт.</summary>
            public long Bytes;
            /// <summary>Файлов при последней проверке.</summary>
            public int Files;
            /// <summary>Входит в очистку.</summary>
            public bool On = true;
            /// <summary>0 — обычная папка/маска, 1 — корзина (считается и чистится через оболочку),
            /// 2 — история и куки браузеров (<see cref="BrowserPrivacy"/>, безвозвратно, только по галочке),
            /// 3–6 — следы работы пользователя (<see cref="RecentPrivacy"/>: недавние документы и пути, Jump List,
            /// буфер обмена, список последних программ; безвозвратно, только по галочке).</summary>
            public int Special;
        }

        public sealed class Result
        {
            public long Freed;
            public int Deleted;
            public int Skipped;     // занятые или защищённые файлы
            public string Note = ""; // пояснение к итогу (например, какие браузеры были запущены)
        }

        public static readonly Category[] Categories = new Category[]
        {
            new Category { NameRu = "Временные файлы пользователя", NameEn = "User temp files", Spots = UserTemp },
            new Category { NameRu = "Временные файлы Windows", NameEn = "Windows temp files", Spots = WinTemp },
            new Category { NameRu = "Отчёты об ошибках и дампы", NameEn = "Error reports and dumps", Spots = Reports },
            new Category { NameRu = "Кэш значков, эскизов и шейдеров", NameEn = "Icon, thumbnail and shader cache", Spots = ShellCache },
            new Category { NameRu = "Кэш браузеров", NameEn = "Browser cache", Spots = Browsers },
            // история и куки: безвозвратно, по умолчанию выключена; пароли и закладки не затрагиваются
            new Category { NameRu = "История и куки браузеров", NameEn = "Browser history and cookies", Special = 2, On = false },
            // следы работы пользователя: безвозвратно, по умолчанию выключены; документы и программы не удаляются
            new Category { NameRu = "Недавние документы и пути", NameEn = "Recent documents and paths", Special = RecentPrivacy.KindRecent, On = false },
            new Category { NameRu = "Jump List (список переходов)", NameEn = "Jump lists", Special = RecentPrivacy.KindJump, On = false },
            new Category { NameRu = "Буфер обмена", NameEn = "Clipboard", Special = RecentPrivacy.KindClipboard, On = false },
            new Category { NameRu = "Список последних программ", NameEn = "Recent programs list", Special = RecentPrivacy.KindPrograms, On = false },
            // корзина: места бывает много, но удаление безвозвратное — по умолчанию выключена
            new Category { NameRu = "Корзина (удалённые файлы)", NameEn = "Recycle Bin (deleted files)", Special = 1, On = false }
        };

        // ---------------------------------------------------------- корзина

        [StructLayout(LayoutKind.Sequential)]
        struct SHQUERYRBINFO
        {
            public int cbSize;
            public long i64Size;
            public long i64NumItems;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHQueryRecycleBinW(string root, ref SHQUERYRBINFO info);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHEmptyRecycleBinW(IntPtr hwnd, string root, uint flags);

        /// <summary>Размер и число объектов в корзине текущего пользователя (все диски).</summary>
        static bool RecycleInfo(out long bytes, out int files)
        {
            bytes = 0; files = 0;
            try
            {
                var info = new SHQUERYRBINFO();
                info.cbSize = Marshal.SizeOf(typeof(SHQUERYRBINFO));
                if (SHQueryRecycleBinW(null, ref info) != 0) return false;
                bytes = info.i64Size;
                if (info.i64NumItems > int.MaxValue) files = int.MaxValue;
                else files = (int)info.i64NumItems;
                return true;
            }
            catch (Exception ex) { ErrorLog.Write("recycle query", ex); return false; }
        }

        /// <summary>Очистить корзину без диалогов оболочки: свои подтверждения виджет уже показал.</summary>
        static bool EmptyRecycle()
        {
            try
            {
                // SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND
                int hr = SHEmptyRecycleBinW(IntPtr.Zero, null, 1 | 2 | 4);
                return hr == 0 || hr == 1;      // S_FALSE — корзина уже пуста
            }
            catch (Exception ex) { ErrorLog.Write("recycle empty", ex); return false; }
        }

        // ------------------------------------------------------------ места

        static string Env(Environment.SpecialFolder f)
        {
            try { return Environment.GetFolderPath(f); } catch { return ""; }
        }

        static void Add(List<Spot> l, string dir, string pattern, bool deep, int hours)
        {
            if (string.IsNullOrEmpty(dir)) return;
            l.Add(new Spot { Dir = dir, Pattern = pattern, Deep = deep, MinAgeHours = hours });
        }

        static List<Spot> UserTemp()
        {
            var l = new List<Spot>();
            Add(l, Path.GetTempPath(), "*", true, 24);
            return l;
        }

        static List<Spot> WinTemp()
        {
            var l = new List<Spot>();
            string win = Environment.GetEnvironmentVariable("WINDIR");
            if (!string.IsNullOrEmpty(win)) Add(l, Path.Combine(win, "Temp"), "*", true, 24);
            return l;
        }

        static List<Spot> Reports()
        {
            var l = new List<Spot>();
            string local = Env(Environment.SpecialFolder.LocalApplicationData);
            Add(l, Path.Combine(local, "CrashDumps"), "*", true, 24);
            Add(l, Path.Combine(local, @"Microsoft\Windows\WER\ReportArchive"), "*", true, 24);
            Add(l, Path.Combine(local, @"Microsoft\Windows\WER\ReportQueue"), "*", true, 24);
            return l;
        }

        static List<Spot> ShellCache()
        {
            var l = new List<Spot>();
            string local = Env(Environment.SpecialFolder.LocalApplicationData);
            string explorer = Path.Combine(local, @"Microsoft\Windows\Explorer");
            Add(l, explorer, "thumbcache_*.db", false, 0);
            Add(l, explorer, "iconcache_*.db", false, 0);
            Add(l, Path.Combine(local, "D3DSCache"), "*", true, 0);
            Add(l, Path.Combine(local, @"Microsoft\Windows\INetCache"), "*", true, 0);
            return l;
        }

        static List<Spot> Browsers()
        {
            var l = new List<Spot>();
            string local = Env(Environment.SpecialFolder.LocalApplicationData);

            // Chromium: Chrome, Edge, Brave, Vivaldi — в каждом профиле только каш-папки
            string[] chromium =
            {
                @"Google\Chrome\User Data", @"Microsoft\Edge\User Data",
                @"BraveSoftware\Brave-Browser\User Data", @"Vivaldi\User Data"
            };
            string[] caches = { "Cache", "Code Cache", "GPUCache", @"Service Worker\CacheStorage" };
            foreach (string rel in chromium)
            {
                string root = Path.Combine(local, rel);
                if (!Directory.Exists(root)) continue;
                try
                {
                    foreach (string profile in Directory.GetDirectories(root))
                    {
                        string name = Path.GetFileName(profile);
                        if (name != "Default" && !name.StartsWith("Profile ", StringComparison.Ordinal)) continue;
                        foreach (string c in caches) Add(l, Path.Combine(profile, c), "*", true, 0);
                    }
                    Add(l, Path.Combine(root, "ShaderCache"), "*", true, 0);
                    Add(l, Path.Combine(root, "GrShaderCache"), "*", true, 0);
                }
                catch { }
            }

            // Firefox: cache2 лежит в Local, профили — в Roaming (куки и пароли там, их не трогаем)
            string ff = Path.Combine(local, @"Mozilla\Firefox\Profiles");
            if (Directory.Exists(ff))
            {
                try
                {
                    foreach (string p in Directory.GetDirectories(ff))
                        Add(l, Path.Combine(p, "cache2"), "*", true, 0);
                }
                catch { }
            }
            return l;
        }

        // ---------------------------------------------------------- обход

        static bool IsLink(FileSystemInfo fi)
        {
            return (fi.Attributes & FileAttributes.ReparsePoint) != 0;
        }

        static bool Eligible(FileInfo f, int minAgeHours)
        {
            if (IsLink(f)) return false;
            if (minAgeHours <= 0) return true;
            return f.LastWriteTime < DateTime.Now.AddHours(-minAgeHours)
                && f.LastAccessTime < DateTime.Now.AddHours(-minAgeHours);
        }

        static void Walk(Spot s, Action<FileInfo> onFile, Action<DirectoryInfo> onDirDone)
        {
            DirectoryInfo root;
            try
            {
                root = new DirectoryInfo(s.Dir);
                if (!root.Exists || IsLink(root)) return;
            }
            catch { return; }
            WalkDir(root, s, onFile, onDirDone, true);
        }

        static void WalkDir(DirectoryInfo d, Spot s, Action<FileInfo> onFile,
                            Action<DirectoryInfo> onDirDone, bool isRoot)
        {
            try
            {
                foreach (FileInfo f in d.GetFiles(s.Pattern))
                    onFile(f);

                if (s.Deep)
                {
                    foreach (DirectoryInfo sub in d.GetDirectories())
                    {
                        if (IsLink(sub)) continue;
                        WalkDir(sub, s, onFile, onDirDone, false);
                    }
                    if (!isRoot && onDirDone != null) onDirDone(d);
                }
            }
            catch { }
        }

        // ---------------------------------------------------- проверка и очистка

        /// <summary>Посчитать, сколько можно освободить. Ничего не удаляет.</summary>
        public static long Scan()
        {
            long rb; int jf;
            return ScanCore(null, out rb, out jf);
        }

        /// <summary>Посчитать безопасный мусор (без корзины), не меняя галочки в «Диагностике». Корзина — отдельно.</summary>
        public static long ScanSafe(out long recycleBytes, out int junkFiles)
        {
            return ScanCore(delegate(Category c) { return c.Special == 0; }, out recycleBytes, out junkFiles);
        }

        // use == null — как в окне очистки (по галочкам On), иначе — какие категории учитывать
        static long ScanCore(Predicate<Category> use, out long recycleBytes, out int junkFiles)
        {
            long total = 0;
            recycleBytes = 0; junkFiles = 0;
            foreach (Category c in Categories)
            {
                if (c.Special == 1)
                {
                    long rb; int rf;
                    if (RecycleInfo(out rb, out rf)) { c.Bytes = rb; c.Files = rf; }
                    else { c.Bytes = 0; c.Files = 0; }
                    recycleBytes = c.Bytes;
                    if (use == null ? c.On : use(c)) total += c.Bytes;
                    continue;
                }
                if (c.Special == 2)
                {
                    long pb = 0; int pf = 0;
                    try
                    {
                        foreach (BrowserPrivacy.Target t in BrowserPrivacy.Scan()) { pb += t.HistoryBytes + t.CookiesBytes; pf += t.Files; }
                    }
                    catch (Exception ex) { ErrorLog.Write("privacy scan", ex); }
                    c.Bytes = pb; c.Files = pf;
                    if (use == null ? c.On : use(c)) { total += pb; junkFiles += pf; }
                    continue;
                }
                if (c.Special >= 3)
                {
                    RecentPrivacy.Stat ps = null;
                    try { ps = RecentPrivacy.Scan(c.Special); }
                    catch (Exception ex) { ErrorLog.Write("recent privacy scan", ex); ps = new RecentPrivacy.Stat(); }
                    c.Bytes = ps.Bytes; c.Files = ps.Files;
                    if (use == null ? c.On : use(c)) { total += ps.Bytes; junkFiles += ps.Files; }
                    continue;
                }
                long bytes = 0; int files = 0;
                List<Spot> spots;
                try { spots = c.Spots(); } catch { spots = new List<Spot>(); }
                foreach (Spot s in spots)
                {
                    Spot sp = s;
                    Walk(sp, delegate(FileInfo f)
                    {
                        try
                        {
                            if (!Eligible(f, sp.MinAgeHours)) return;
                            bytes += f.Length; files++;
                        }
                        catch { }
                    }, null);
                }
                c.Bytes = bytes; c.Files = files;
                if (use == null ? c.On : use(c)) { total += bytes; junkFiles += files; }
            }
            return total;
        }

        /// <summary>Удалить выбранные категории. Занятые файлы пропускаются.</summary>
        public static Result Clean()
        {
            return CleanCore(null);
        }

        /// <summary>Очистить только безопасный мусор (без корзины), не меняя галочки в «Диагностике».</summary>
        public static Result CleanSafe()
        {
            return CleanCore(delegate(Category c) { return c.Special == 0; });
        }

        /// <summary>Очистить только корзину (безвозвратно — только после подтверждения в окне).</summary>
        public static Result CleanRecycle()
        {
            return CleanCore(delegate(Category c) { return c.Special == 1; });
        }

        // use == null — по галочкам On, иначе — какие категории чистить
        static Result CleanCore(Predicate<Category> use)
        {
            var r = new Result();
            foreach (Category c in Categories)
            {
                if (!(use == null ? c.On : use(c))) continue;
                if (c.Special == 1)
                {
                    long beforeB, afterB; int beforeN, afterN;
                    bool had = RecycleInfo(out beforeB, out beforeN);
                    bool ok = EmptyRecycle();
                    RecycleInfo(out afterB, out afterN);
                    if (had) r.Freed += Math.Max(0, beforeB - afterB);
                    if (had) r.Deleted += Math.Max(0, beforeN - afterN);
                    if (!ok) r.Skipped += had ? beforeN : 0;
                    else if (afterN > 0) r.Skipped += afterN;
                    c.Bytes = 0; c.Files = 0;
                    continue;
                }
                if (c.Special == 2)
                {
                    try
                    {
                        BrowserPrivacy.Result pr = BrowserPrivacy.CleanAll();
                        r.Freed += pr.Freed; r.Deleted += pr.Deleted; r.Skipped += pr.Skipped;
                        if (pr.Running.Count > 0)
                            r.Note = Lang.S("запущены: ", "running: ") + string.Join(", ", pr.Running.ToArray())
                                + Lang.S(" — их история и куки не удалены; закройте браузер", " — their history and cookies were not removed; close the browser");
                    }
                    catch (Exception ex) { ErrorLog.Write("privacy clean", ex); r.Skipped++; }
                    c.Bytes = 0; c.Files = 0;
                    continue;
                }
                if (c.Special >= 3)
                {
                    try
                    {
                        RecentPrivacy.Result rr = RecentPrivacy.Clean(c.Special);
                        r.Freed += rr.Freed; r.Deleted += rr.Deleted; r.Skipped += rr.Skipped;
                        if (rr.Note.Length > 0) r.Note = r.Note.Length > 0 ? r.Note + "; " + rr.Note : rr.Note;
                    }
                    catch (Exception ex) { ErrorLog.Write("recent privacy clean", ex); r.Skipped++; }
                    c.Bytes = 0; c.Files = 0;
                    continue;
                }
                List<Spot> spots;
                try { spots = c.Spots(); } catch { spots = new List<Spot>(); }
                foreach (Spot s in spots)
                {
                    Spot sp = s;
                    Walk(sp, delegate(FileInfo f)
                    {
                        try
                        {
                            if (!Eligible(f, sp.MinAgeHours)) return;
                            long len = f.Length;
                            if ((f.Attributes & FileAttributes.ReadOnly) != 0)
                                f.Attributes = FileAttributes.Normal;
                            f.Delete();
                            r.Freed += len; r.Deleted++;
                        }
                        catch { r.Skipped++; }
                    }, delegate(DirectoryInfo d)
                    {
                        // пустую подпапку убираем; непустая или занятая — остаётся
                        try
                        {
                            if (d.GetFileSystemInfos().Length == 0) d.Delete();
                        }
                        catch { }
                    });
                }
                c.Bytes = 0; c.Files = 0;
            }
            return r;
        }

        public static string Size(long bytes)
        {
            double mb = bytes / 1048576.0;
            if (mb >= 1024) return (mb / 1024.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + Lang.S(" ГБ", " GB");
            return mb.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + Lang.S(" МБ", " MB");
        }
    }
}
