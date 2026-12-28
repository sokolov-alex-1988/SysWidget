// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace SysWidget
{
    /// <summary>Группа одинаковых файлов: размер и пути (первый — оригинал, остальные — лишние копии).</summary>
    public sealed class DupGroup
    {
        public long Size;
        public List<string> Files = new List<string>();
    }

    /// <summary>
    /// Поиск дубликатов среди файлов, уже просмотренных «Крупными папками» (кандидаты одного размера
    /// от 1 МБ). Сначала сравнивается начало файла (64 КБ), потом для совпавших — SHA-256 целиком.
    /// Лишние копии (всё, кроме самой старой) можно отправить в корзину — оригинал остаётся.
    /// </summary>
    public static class DupFinder
    {
        public static volatile bool Busy;
        public static DateTime Checked = DateTime.MinValue;
        public static double Seconds;
        public static string Error = "";
        public static List<DupGroup> Groups = new List<DupGroup>();
        public static long Wasted;
        public static int ExtraFiles;
        public static int Scanned;
        public static volatile int Total, Done;
        public static volatile int Version;

        const int PartialBytes = 65536;

        static readonly object Gate = new object();

        public static void Reset()
        {
            lock (Gate)
            {
                Groups = new List<DupGroup>();
                Wasted = 0; ExtraFiles = 0; Scanned = 0; Error = ""; Checked = DateTime.MinValue;
                Version++;
            }
        }

        /// <summary>Запустить поиск в фоне по кандидатам из DiskMap.Candidates.</summary>
        public static void Run(Action done)
        {
            if (Busy) return;
            var paths = new List<string>();
            try
            {
                foreach (KeyValuePair<long, List<string>> kv in DiskMap.Candidates)
                    if (kv.Value != null && kv.Value.Count > 1) paths.AddRange(kv.Value);
            }
            catch (Exception ex) { ErrorLog.Write("duplicates candidates", ex); }
            if (paths.Count == 0)
            {
                lock (Gate) { Groups = new List<DupGroup>(); Wasted = 0; ExtraFiles = 0; Scanned = 0; Checked = DateTime.Now; Error = ""; Version++; }
                if (done != null) { try { done(); } catch { } }
                return;
            }
            Busy = true;
            Total = paths.Count; Done = 0;
            Thread t = new Thread((ThreadStart)delegate
            {
                List<DupGroup> res = null;
                string err = "";
                var sw = System.Diagnostics.Stopwatch.StartNew();
                try { res = FindGroups(paths); }
                catch (Exception ex) { ErrorLog.Write("duplicates scan", ex); err = ex.Message; }
                sw.Stop();
                lock (Gate)
                {
                    Groups = res ?? new List<DupGroup>();
                    Wasted = 0; ExtraFiles = 0;
                    foreach (DupGroup g in Groups) { ExtraFiles += g.Files.Count - 1; Wasted += g.Size * (g.Files.Count - 1); }
                    Scanned = paths.Count;
                    Seconds = sw.Elapsed.TotalSeconds;
                    Error = err;
                    Checked = DateTime.Now;
                    Version++;
                }
                Busy = false;
                if (done != null) { try { done(); } catch { } }
            });
            t.IsBackground = true;
            t.Priority = ThreadPriority.BelowNormal;
            t.Start();
        }

        /// <summary>Сгруппировать дубликаты среди указанных файлов (синхронно; используется и самотестом).</summary>
        public static List<DupGroup> FindGroups(List<string> paths)
        {
            var bySize = new Dictionary<long, List<string>>();
            if (paths != null)
                foreach (string p in paths)
                {
                    if (string.IsNullOrEmpty(p)) continue;
                    try
                    {
                        var fi = new FileInfo(p);
                        if (!fi.Exists || fi.Length < DiskMap.MinDupSize) continue;
                        List<string> l;
                        if (!bySize.TryGetValue(fi.Length, out l)) { l = new List<string>(); bySize[fi.Length] = l; }
                        l.Add(p);
                    }
                    catch { }
                }

            var result = new List<DupGroup>();
            foreach (KeyValuePair<long, List<string>> kv in bySize)
            {
                if (kv.Value.Count < 2) { Done += kv.Value.Count; continue; }
                long size = kv.Key;

                // 1) отпечаток первых 64 КБ
                var byPartial = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                foreach (string p in kv.Value)
                {
                    string h = PartialHash(p);
                    Done++;
                    if (h.Length == 0) continue;
                    List<string> l;
                    if (!byPartial.TryGetValue(h, out l)) { l = new List<string>(); byPartial[h] = l; }
                    l.Add(p);
                }

                // 2) полный SHA-256 только для совпавших по началу
                foreach (KeyValuePair<string, List<string>> pk in byPartial)
                {
                    if (pk.Value.Count < 2) continue;
                    var byFull = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                    foreach (string p in pk.Value)
                    {
                        string h = FullHash(p);
                        if (h.Length == 0) continue;
                        List<string> l;
                        if (!byFull.TryGetValue(h, out l)) { l = new List<string>(); byFull[h] = l; }
                        l.Add(p);
                    }
                    foreach (KeyValuePair<string, List<string>> fk in byFull)
                    {
                        if (fk.Value.Count < 2) continue;
                        List<string> files = fk.Value;
                        files.Sort(delegate(string a, string b)
                        {
                            DateTime ta = DateTime.MinValue, tb = DateTime.MinValue;
                            try { ta = File.GetCreationTime(a); } catch { }
                            try { tb = File.GetCreationTime(b); } catch { }
                            int c = ta.CompareTo(tb);
                            if (c != 0) return c;
                            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
                        });
                        result.Add(new DupGroup { Size = size, Files = files });
                    }
                }
            }
            result.Sort(delegate(DupGroup a, DupGroup b)
            {
                long wa = a.Size * (a.Files.Count - 1), wb = b.Size * (b.Files.Count - 1);
                int c = wb.CompareTo(wa);
                return c != 0 ? c : string.Compare(a.Files[0], b.Files[0], StringComparison.OrdinalIgnoreCase);
            });
            return result;
        }

        static string Hex(byte[] h)
        {
            var sb = new StringBuilder(h.Length * 2);
            for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        static string PartialHash(string path)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan))
                using (var sha = SHA256.Create())
                {
                    var buf = new byte[PartialBytes];
                    int n = 0, r;
                    while (n < buf.Length && (r = fs.Read(buf, n, buf.Length - n)) > 0) n += r;
                    if (n == 0) return "";
                    return Hex(sha.ComputeHash(buf, 0, n)) + ":" + n.ToString(CultureInfo.InvariantCulture);
                }
            }
            catch { return ""; }
        }

        static string FullHash(string path)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1024 * 1024, FileOptions.SequentialScan))
                using (var sha = SHA256.Create())
                {
                    var buf = new byte[1024 * 1024];
                    int r;
                    while ((r = fs.Read(buf, 0, buf.Length)) > 0) sha.TransformBlock(buf, 0, r, null, 0);
                    sha.TransformFinalBlock(new byte[0], 0, 0);
                    return Hex(sha.Hash);
                }
            }
            catch { return ""; }
        }

        // ------------------------------------------------------------ корзина

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEOPSTRUCT
        {
            public IntPtr hwnd;
            public uint wFunc;
            public string pFrom;
            public string pTo;
            public ushort fFlags;
            public int fAnyOperationsAborted;
            public IntPtr hNameMappings;
            public string lpszProgressTitle;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);

        [StructLayout(LayoutKind.Sequential)]
        struct SHQUERYRBINFO
        {
            public uint cbSize;
            public long i64Size;
            public long i64NumItems;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int SHQueryRecycleBin(string pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern bool GetVolumeNameForVolumeMountPoint(string lpszVolumeMountPoint, StringBuilder lpszVolumeName, uint cchBufferLength);

        /// <summary>GUID тома («{…}») для корня диска или пустая строка.</summary>
        static string VolumeGuid(string root)
        {
            try
            {
                var sb = new StringBuilder(64);
                if (!GetVolumeNameForVolumeMountPoint(root, sb, (uint)sb.Capacity)) return "";
                string s = sb.ToString();       // \\?\Volume{guid}\
                int a = s.IndexOf('{'), b = s.LastIndexOf('}');
                return a >= 0 && b > a ? s.Substring(a, b - a + 1) : "";
            }
            catch { return ""; }
        }

        /// <summary>
        /// Проверить, что файл действительно уйдёт в корзину, а не удалится молча навсегда
        /// (файл больше корзины, корзина отключена, диск не локальный). Пустая строка — можно.
        /// </summary>
        static string RecycleLimitError(string path, long size)
        {
            try
            {
                string root = Path.GetPathRoot(Path.GetFullPath(path));
                if (string.IsNullOrEmpty(root)) return Lang.S("Не удалось определить диск файла.", "Could not determine the drive of the file.");
                var di = new DriveInfo(root);
                if (di.DriveType != DriveType.Fixed)
                    return Lang.S("Корзина есть только на локальных дисках — файл был бы удалён навсегда.", "The Recycle Bin exists only on local drives — the file would be deleted permanently.");
                string guid = VolumeGuid(root);
                long maxBytes = 0;
                bool nuke = false;
                if (guid.Length > 0)
                {
                    using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\" + guid))
                    {
                        if (k != null)
                        {
                            object mc = k.GetValue("MaxCapacity");
                            if (mc != null)
                            {
                                long mb;
                                try { mb = Convert.ToInt64(mc, CultureInfo.InvariantCulture); } catch { mb = 0; }
                                if (mb > 0) maxBytes = mb * 1024L * 1024L;
                            }
                            object nk = k.GetValue("NukeOnDelete");
                            if (nk != null)
                            {
                                try { nuke = Convert.ToInt64(nk, CultureInfo.InvariantCulture) != 0; } catch { }
                            }
                        }
                    }
                }
                if (nuke) return Lang.S("Корзина для этого диска отключена — файл был бы удалён навсегда.", "The Recycle Bin is disabled for this drive — the file would be deleted permanently.");
                if (maxBytes <= 0)
                {
                    // размер корзины по умолчанию: 10 % первых 40 ГБ и 5 % остального объёма
                    double gb = di.TotalSize / 1073741824.0;
                    double maxGb = Math.Min(gb, 40.0) * 0.10 + Math.Max(0.0, gb - 40.0) * 0.05;
                    maxBytes = (long)(maxGb * 1073741824.0);
                }
                long used = 0;
                var qi = new SHQUERYRBINFO();
                qi.cbSize = (uint)Marshal.SizeOf(typeof(SHQUERYRBINFO));
                if (SHQueryRecycleBin(root, ref qi) == 0) used = qi.i64Size;
                if (size + used > maxBytes)
                    return Lang.S("Файл не поместится в корзину (она почти заполнена или мала для него) — безвозвратно удалите его в проводнике, если он точно не нужен.",
                                  "The file will not fit in the Recycle Bin (it is almost full or too small for it) — delete the file permanently in Explorer if you are sure it is not needed.");
                return "";
            }
            catch (Exception ex)
            {
                ErrorLog.Write("duplicates recycle limit", ex);
                return Lang.S("Не удалось проверить корзину — файл не тронут.", "Could not check the Recycle Bin — the file was not touched.");
            }
        }

        /// <summary>Переместить лишнюю копию в корзину и убрать её из результатов. Пустая строка — успех.</summary>
        public static string Recycle(string path)
        {
            if (string.IsNullOrEmpty(path)) return Lang.S("Файл не выбран.", "No file selected.");
            bool known = false;
            var others = new List<string>();
            long size = 0;
            lock (Gate)
            {
                foreach (DupGroup g in Groups)
                    foreach (string f in g.Files)
                        if (string.Equals(f, path, StringComparison.OrdinalIgnoreCase))
                        {
                            known = true;
                            size = g.Size;
                            foreach (string o in g.Files) if (!string.Equals(o, path, StringComparison.OrdinalIgnoreCase)) others.Add(o);
                            break;
                        }
            }
            if (!known) return Lang.S("Этот файл уже не в списке дубликатов — обновите поиск.", "This file is no longer in the duplicate list — run the search again.");
            if (!File.Exists(path)) return Lang.S("Файл уже удалён или перемещён.", "The file has already been deleted or moved.");
            // оригинал (другая копия) должен быть на месте и не изменён: иначе это была бы последняя копия файла
            DateTime targetMtime;
            try { targetMtime = File.GetLastWriteTimeUtc(path); }
            catch { targetMtime = DateTime.MinValue; }
            bool backup = false;
            foreach (string o in others)
            {
                try
                {
                    var fi = new FileInfo(o);
                    if (fi.Exists && fi.Length == size && targetMtime != DateTime.MinValue && fi.LastWriteTimeUtc == targetMtime) { backup = true; break; }
                }
                catch { }
            }
            if (!backup) return Lang.S("Оригинал не найден (другая копия удалена или изменена) — этот файл не удаляю.", "The original was not found (the other copy was deleted or changed) — this file will not be removed.");
            string limitErr = RecycleLimitError(path, size);
            if (limitErr.Length > 0) return limitErr;
            try
            {
                var op = new SHFILEOPSTRUCT();
                op.wFunc = 3;                                   // FO_DELETE
                op.pFrom = path + "\0";                         // список строк должен заканчиваться двойным нулём
                op.fFlags = 0x0040 | 0x0010 | 0x0004 | 0x0400;  // ALLOWUNDO | NOCONFIRMATION | SILENT | NOERRORUI
                int rc = SHFileOperation(ref op);
                if (rc != 0) return Lang.S("Windows не смогла переместить файл в корзину (код ", "Windows could not move the file to the Recycle Bin (code ") + rc + ").";
            }
            catch (Exception ex) { ErrorLog.Write("duplicates recycle", ex); return ex.Message; }
            lock (Gate)
            {
                for (int i = Groups.Count - 1; i >= 0; i--)
                {
                    DupGroup g = Groups[i];
                    int at = -1;
                    for (int k = 0; k < g.Files.Count; k++) if (string.Equals(g.Files[k], path, StringComparison.OrdinalIgnoreCase)) { at = k; break; }
                    if (at < 0) continue;
                    if (at == 0) g.Files.RemoveAt(0);      // на всякий случай: если удалили «оригинал», оригиналом становится следующий
                    else g.Files.RemoveAt(at);
                    if (g.Files.Count < 2) Groups.RemoveAt(i);
                    break;
                }
                Wasted = 0; ExtraFiles = 0;
                foreach (DupGroup g in Groups) { ExtraFiles += g.Files.Count - 1; Wasted += g.Size * (g.Files.Count - 1); }
                Version++;
            }
            return "";
        }
    }
}
