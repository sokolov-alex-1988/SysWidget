// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace SysWidget
{
    public static partial class AppCleanup
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetLongPathName(string shortPath, StringBuilder longPath, uint bufferLength);

        /// <summary>Раскрыть короткие 8.3-имена (C:\PROGRA~1) в полные; не вышло — вернуть как есть.</summary>
        static string ExpandLong(string p)
        {
            try
            {
                var sb = new StringBuilder(1024);
                uint n = GetLongPathName(p, sb, (uint)sb.Capacity);
                if (n > 0 && n < sb.Capacity) return sb.ToString();
            }
            catch { }
            return p;
        }

        // ============================================================ защита путей

        /// <summary>Путь, который нельзя удалять ни при каких условиях (корни дисков, Windows, Program Files целиком, профиль, SysWidget).</summary>
        public static bool IsProtectedPath(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return true;
                string p = path.Trim().Trim('"');
                if (p.IndexOfAny(new[] { '*', '?', '<', '>', '|', '\t', '\r', '\n' }) >= 0) return true;
                p = Path.GetFullPath(p).TrimEnd('\\');
                p = ExpandLong(p).TrimEnd('\\');      // короткое имя C:\PROGRA~1 не должно обходить защиту
                string root = Path.GetPathRoot(p);
                if (string.IsNullOrEmpty(root)) return true;
                if (p.Length <= root.TrimEnd('\\').Length) return true;      // сам диск
                string[] forbid =
                {
                    Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                    Environment.GetFolderPath(Environment.SpecialFolder.System),
                    Environment.GetFolderPath(Environment.SpecialFolder.SystemX86),
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Saved Games"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"AppData\LocalLow"),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
                    Path.GetTempPath().TrimEnd('\\'),
                    AppPaths.AppDir.TrimEnd('\\')
                };
                for (int i = 0; i < forbid.Length; i++)
                {
                    if (string.IsNullOrEmpty(forbid[i])) continue;
                    if (string.Equals(p, forbid[i].TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return true;
                }
                string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                if (win.Length > 0 && IsUnder(p, win)) return true;
                string app = AppPaths.AppDir.TrimEnd('\\');
                if (Utils.PathWithin(p, app)) return true;      // сама программа и её папка (по границе папки)
                string users = Path.Combine(Path.GetPathRoot(p), "Users");
                if (string.Equals(p, users, StringComparison.OrdinalIgnoreCase)) return true;
                // путь-предок нашей папки (например, весь Program Files — уже отсечён, но на всякий случай)
                if (app.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase)) return true;
                return false;
            }
            catch { return true; }
        }

        // ============================================================ удаление

        /// <summary>Удалить файл или папку (с содержимым). null — успех, иначе причина; "ACCESS" — нужны права администратора.</summary>
        public static string DeletePath(string path, ref long freed)
        {
            try
            {
                if (IsProtectedPath(path)) return Lang.S("защищённый путь", "protected path");
                if (Directory.Exists(path))
                {
                    bool access = false;
                    string other = null;
                    DeleteDirRec(path, ref freed, ref access, ref other, 0);
                    if (Directory.Exists(path)) return access ? "ACCESS" : (other ?? Lang.S("не удалось удалить папку", "could not delete the folder"));
                    return null;
                }
                if (File.Exists(path))
                {
                    try
                    {
                        FileAttributes a = File.GetAttributes(path);
                        if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(path, a & ~FileAttributes.ReadOnly);
                        long sz = 0; try { sz = new FileInfo(path).Length; } catch { }
                        File.Delete(path);
                        freed += sz;
                        return null;
                    }
                    catch (UnauthorizedAccessException) { return "ACCESS"; }
                    catch (Exception ex) { return ex.Message; }
                }
                return null;      // уже нет
            }
            catch (UnauthorizedAccessException) { return "ACCESS"; }
            catch (Exception ex) { return ex.Message; }
        }

        static void DeleteDirRec(string dir, ref long freed, ref bool access, ref string other, int depth)
        {
            if (depth > 60) return;
            try
            {
                if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0)
                {
                    // ссылка/точка соединения — удаляем только её саму, внутрь не ходим
                    try { Directory.Delete(dir, false); } catch (UnauthorizedAccessException) { access = true; } catch (Exception ex) { if (other == null) other = ex.Message; }
                    return;
                }
            }
            catch (UnauthorizedAccessException) { access = true; return; }
            catch { return; }
            foreach (string f in Directory.GetFiles(dir))
            {
                try
                {
                    FileAttributes a = File.GetAttributes(f);
                    if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(f, a & ~FileAttributes.ReadOnly);
                    long sz = 0; try { if ((a & FileAttributes.ReparsePoint) == 0) sz = new FileInfo(f).Length; } catch { }
                    File.Delete(f);
                    freed += sz;
                }
                catch (UnauthorizedAccessException) { access = true; }
                catch (Exception ex) { if (other == null) other = ex.Message; }
            }
            foreach (string d in Directory.GetDirectories(dir))
            {
                DeleteDirRec(d, ref freed, ref access, ref other, depth + 1);
                try { if (Directory.Exists(d) && Directory.GetFileSystemEntries(d).Length == 0) Directory.Delete(d, false); } catch { }
            }
            try { Directory.Delete(dir, false); }
            catch (UnauthorizedAccessException) { access = true; }
            catch (Exception ex) { if (other == null) other = ex.Message; }
        }

        public static string DeleteRegKey(string hive, int view, string key)
        {
            try
            {
                if (IsProtectedRegPath(key)) return Lang.S("защищённый ключ реестра", "protected registry key");
                int slash = key.LastIndexOf('\\');
                if (slash <= 0) return Lang.S("защищённый ключ реестра", "protected registry key");
                string parent = key.Substring(0, slash), leaf = key.Substring(slash + 1);
                using (RegistryKey baseKey = OpenBase(hive, view))
                using (RegistryKey p = baseKey.OpenSubKey(parent, true))
                {
                    if (p == null) return null;
                    p.DeleteSubKeyTree(leaf, false);
                }
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        public static string DeleteRegValue(string hive, int view, string key, string valueName)
        {
            try
            {
                using (RegistryKey baseKey = OpenBase(hive, view))
                using (RegistryKey k = baseKey.OpenSubKey(key, true))
                {
                    if (k == null) return null;
                    k.DeleteValue(valueName, false);
                }
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        public static string DeleteFirewallRule(string valueName)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = baseKey.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules", true))
                {
                    if (k == null) return null;
                    object v = k.GetValue(valueName);
                    if (v == null) return null;
                    string data = FirewallValueText(v);
                    if (FirewallApp(data).Length == 0) return Lang.S("правило не привязано к программе", "the rule is not bound to a program");
                    k.DeleteValue(valueName, false);
                }
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        public static bool BackupReg(string hive, int view, string key, string file)
        {
            try
            {
                string dir = Path.GetDirectoryName(file);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string full = DisplayRegPath(hive, view, key);
                // reg.exe не умеет экранировать кавычку в пути ключа — с ней экспорт нельзя выполнить безопасно
                if (full.IndexOf('"') >= 0 || file.IndexOf('"') >= 0) return false;
                var psi = new ProcessStartInfo("reg.exe", "export \"" + full + "\" \"" + file + "\" /y");
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                using (Process p = Process.Start(psi))
                {
                    if (p != null) p.WaitForExit(15000);
                }
                return File.Exists(file);
            }
            catch { return false; }
        }

    }
}
