// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace SysWidget
{
    /// <summary>
    /// Очистка следов работы пользователя (без прав администратора, только текущий пользователь):
    /// недавние документы и пути, Jump List, буфер обмена, список последних программ.
    /// Всё безвозвратно и только по отдельной галочке в «Очистке диска» (по умолчанию выключены).
    /// Сами документы и программы не удаляются; закреплённые на панели задач ярлыки остаются.
    /// В тестах те же операции выполняются над временной папкой и временной веткой реестра (ScanAt/CleanAt).
    /// </summary>
    public static class RecentPrivacy
    {
        public const int KindRecent = 3;        // недавние документы и пути
        public const int KindJump = 4;          // Jump List
        public const int KindClipboard = 5;     // буфер обмена
        public const int KindPrograms = 6;      // список последних программ

        const string ExplorerPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer";

        public sealed class Stat
        {
            public long Bytes;
            public int Files;           // файлов + записей реестра (для буфера — 1, если не пуст)
        }

        public sealed class Result
        {
            public long Freed;
            public int Deleted;         // файлов + записей реестра (для буфера — 1)
            public int Skipped;
            public string Note = "";
        }

        public static string Describe(int kind)
        {
            switch (kind)
            {
                case KindRecent:
                    return Lang.S("папка «Недавние документы» и списки недавних файлов и путей в реестре (RecentDocs, ComDlg32, TypedPaths) — безвозвратно; сами документы не удаляются.",
                        "the Recent Items folder and the recent file/path lists in the registry (RecentDocs, ComDlg32, TypedPaths) — permanently; the documents themselves are not deleted.");
                case KindJump:
                    return Lang.S("списки переходов (AutomaticDestinations и CustomDestinations) — безвозвратно; закреплённые на панели задач ярлыки остаются, но их списки переходов очищаются.",
                        "jump lists (AutomaticDestinations and CustomDestinations) — permanently; pinned taskbar icons stay, but their jump lists are cleared.");
                case KindClipboard:
                    return Lang.S("содержимое буфера обмена — безвозвратно; скопированные данные пропадут.",
                        "clipboard contents — permanently; the copied data will be lost.");
                case KindPrograms:
                    return Lang.S("история запусков программ (UserAssist, FeatureUsage: AppSwitched и AppLaunch, история Win+R) — безвозвратно; сами программы не удаляются.",
                        "recent program history (UserAssist, FeatureUsage: AppSwitched and AppLaunch, Win+R history) — permanently; the programs themselves are not deleted.");
                default:
                    return "";
            }
        }

        static string RecentDir()
        {
            try { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Recent"); }
            catch { return ""; }
        }

        static RegistryKey OpenExplorer(bool write)
        {
            try { return Registry.CurrentUser.OpenSubKey(ExplorerPath, write); }
            catch (Exception ex) { ErrorLog.Write("privacy explorer key", ex); return null; }
        }

        /// <summary>Посчитать, что будет очищено (ничего не меняет).</summary>
        public static Stat Scan(int kind)
        {
            if (kind == KindClipboard) return new Stat { Bytes = 0, Files = ClipboardHasData() ? 1 : 0 };
            RegistryKey ex = null;
            try
            {
                ex = OpenExplorer(false);
                return ScanAt(kind, RecentDir(), ex);
            }
            catch (Exception e) { ErrorLog.Write("privacy scan " + kind, e); return new Stat(); }
            finally { if (ex != null) try { ex.Close(); } catch { } }
        }

        /// <summary>Очистить следы выбранного вида. Пустая строка Note — без пояснений.</summary>
        public static Result Clean(int kind)
        {
            if (kind == KindClipboard) return CleanClipboard();
            RegistryKey ex = null;
            try
            {
                ex = OpenExplorer(true);
                Result r = CleanAt(kind, RecentDir(), ex);
                if (ex == null && RegKeysFor(kind).Length > 0) { r.Skipped++; r.Note = Lang.S("не удалось открыть раздел реестра", "could not open the registry key"); }
                return r;
            }
            catch (Exception e) { ErrorLog.Write("privacy clean " + kind, e); return new Result { Skipped = 1, Note = e.Message }; }
            finally { if (ex != null) try { ex.Close(); } catch { } }
        }

        /// <summary>Те же подсчёты над заданной папкой «Recent» и веткой реестра (для тестов).</summary>
        public static Stat ScanAt(int kind, string recentDir, RegistryKey explorer)
        {
            var st = new Stat();
            if (kind == KindClipboard) { st.Files = ClipboardHasData() ? 1 : 0; return st; }
            foreach (string f in FilesFor(kind, recentDir))
            {
                try { st.Bytes += new FileInfo(f).Length; st.Files++; } catch { }
            }
            if (explorer != null)
                foreach (string sub in RegKeysFor(kind)) st.Files += CountValues(explorer, sub);
            return st;
        }

        /// <summary>Та же очистка над заданной папкой «Recent» и веткой реестра (для тестов).</summary>
        public static Result CleanAt(int kind, string recentDir, RegistryKey explorer)
        {
            var r = new Result();
            if (kind == KindClipboard) return CleanClipboard();
            foreach (string f in FilesFor(kind, recentDir))
            {
                try
                {
                    long len = new FileInfo(f).Length;
                    FileAttributes a = File.GetAttributes(f);
                    if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(f, a & ~FileAttributes.ReadOnly);
                    File.Delete(f);
                    r.Freed += len; r.Deleted++;
                }
                catch (Exception ex) { ErrorLog.Write("privacy delete " + f, ex); r.Skipped++; }
            }
            if (explorer != null)
                foreach (string sub in RegKeysFor(kind))
                {
                    int n = CountValues(explorer, sub);
                    if (n == 0 && !KeyExists(explorer, sub)) continue;
                    try { explorer.DeleteSubKeyTree(sub, false); r.Deleted += n; }
                    catch (Exception ex) { ErrorLog.Write("privacy reg delete " + sub, ex); r.Skipped++; }
                }
            return r;
        }

        // ------------------------------------------------------------ файлы

        static List<string> FilesFor(int kind, string recentDir)
        {
            var list = new List<string>();
            if (kind != KindRecent && kind != KindJump) return list;
            if (string.IsNullOrEmpty(recentDir)) return list;
            if (kind == KindRecent)
            {
                AddDir(list, recentDir);
            }
            else
            {
                AddDir(list, Path.Combine(recentDir, "AutomaticDestinations"));
                AddDir(list, Path.Combine(recentDir, "CustomDestinations"));
            }
            return list;
        }

        static void AddDir(List<string> list, string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return;
                foreach (string f in Directory.GetFiles(dir))
                {
                    string name = Path.GetFileName(f);
                    if (string.Equals(name, "desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    try { if ((File.GetAttributes(f) & FileAttributes.ReparsePoint) != 0) continue; }
                    catch { continue; }
                    list.Add(f);
                }
            }
            catch (Exception ex) { ErrorLog.Write("privacy list " + dir, ex); }
        }

        // ------------------------------------------------------------ реестр

        static string[] RegKeysFor(int kind)
        {
            if (kind == KindRecent)
                return new[]
                {
                    "RecentDocs",
                    @"ComDlg32\OpenSavePidlMRU",
                    @"ComDlg32\LastVisitedPidlMRU",
                    @"ComDlg32\LastVisitedPidlMRULegacy",
                    @"ComDlg32\OpenSaveMRU",
                    @"ComDlg32\FirstFolder",
                    "TypedPaths"
                };
            if (kind == KindPrograms)
                return new[]
                {
                    "UserAssist",
                    @"FeatureUsage\AppSwitched",
                    @"FeatureUsage\AppLaunch",
                    "RunMRU"
                };
            return new string[0];
        }

        static bool KeyExists(RegistryKey root, string sub)
        {
            try { using (RegistryKey k = root.OpenSubKey(sub, false)) return k != null; }
            catch { return false; }
        }

        static int CountValues(RegistryKey root, string sub)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(sub, false))
                    return k == null ? 0 : CountValuesRec(k);
            }
            catch { return 0; }
        }

        static int CountValuesRec(RegistryKey k)
        {
            int n = 0;
            try
            {
                foreach (string name in k.GetValueNames()) if (!string.IsNullOrEmpty(name)) n++;
                foreach (string sub in k.GetSubKeyNames())
                {
                    try { using (RegistryKey c = k.OpenSubKey(sub, false)) { if (c != null) n += CountValuesRec(c); } }
                    catch { }
                }
            }
            catch { }
            return n;
        }

        // ------------------------------------------------------------ буфер обмена

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool OpenClipboard(IntPtr hWndNewOwner);
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool CloseClipboard();
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool EmptyClipboard();
        [DllImport("user32.dll")]
        static extern uint CountClipboardFormats();

        static bool OpenClipRetry()
        {
            for (int i = 0; i < 6; i++)
            {
                if (OpenClipboard(IntPtr.Zero)) return true;
                Thread.Sleep(30);
            }
            return false;
        }

        /// <summary>В буфере обмена есть данные (только проверка, буфер не меняется).</summary>
        public static bool ClipboardHasData()
        {
            if (!OpenClipRetry()) return false;
            try { return CountClipboardFormats() > 0; }
            catch { return false; }
            finally { try { CloseClipboard(); } catch { } }
        }

        static Result CleanClipboard()
        {
            var r = new Result();
            if (!OpenClipRetry())
            {
                r.Skipped = 1;
                r.Note = Lang.S("буфер обмена занят другой программой — повторите", "the clipboard is busy in another program — try again");
                return r;
            }
            try
            {
                bool had = CountClipboardFormats() > 0;
                if (!EmptyClipboard())
                {
                    r.Skipped = 1;
                    r.Note = Lang.S("не удалось очистить буфер обмена", "could not clear the clipboard");
                    return r;
                }
                if (had) r.Deleted = 1;
                r.Note = Lang.S("буфер обмена очищен", "clipboard cleared");
                return r;
            }
            catch (Exception ex) { r.Skipped = 1; r.Note = ex.Message; return r; }
            finally { try { CloseClipboard(); } catch { } }
        }
    }
}
