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
    /// <summary>Мелкие общие помощники, которые раньше повторялись в разных файлах почти слово в слово.</summary>
    public static class Utils
    {
        /// <summary>Монотонные миллисекунды с запуска процесса: не зависят от перевода часов (таймеры, паузы, интервалы).</summary>
        static readonly Stopwatch MonoClock = Stopwatch.StartNew();
        public static long MonoMs { get { return MonoClock.ElapsedMilliseconds; } }

        /// <summary>Объём в гигабайтах: «12.5 ГБ», а от 100 ГБ — без дроби («128 ГБ»).</summary>
        public static string Gb(double bytes)
        {
            return (bytes / 1073741824.0).ToString(bytes >= 107374182400.0 ? "0" : "0.#", CultureInfo.CurrentCulture) + " " + Lang.S("ГБ", "GB");
        }

        /// <summary>Куда ведёт ярлык (.lnk) и его аргументы; пустой target, если прочитать не удалось.</summary>
        public static void LnkInfo(string lnkPath, out string target, out string args)
        {
            target = ""; args = "";
            try
            {
                Type shType = Type.GetTypeFromProgID("WScript.Shell");
                if (shType == null) return;
                object sh = Activator.CreateInstance(shType);
                object lnk = shType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { lnkPath });
                object t = lnk.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, lnk, null);
                object a = lnk.GetType().InvokeMember("Arguments", BindingFlags.GetProperty, null, lnk, null);
                string s = Convert.ToString(t) ?? "";
                target = s.Length > 0 ? Environment.ExpandEnvironmentVariables(s) : "";
                args = Convert.ToString(a) ?? "";
            }
            catch { target = ""; args = ""; }
        }

        /// <summary>Куда ведёт ярлык (.lnk); пустая строка, если прочитать не удалось. Переменные среды раскрываются.</summary>
        public static string LnkTarget(string lnkPath)
        {
            string target, args;
            LnkInfo(lnkPath, out target, out args);
            return target;
        }

        /// <summary>Путь лежит внутри папки (или совпадает с ней). Сравнение по границе папки: C:\WindowsTools не внутри C:\Windows.</summary>
        public static bool PathWithin(string path, string dir)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(dir)) return false;
            string p = path.TrimEnd('\\', '/');
            string d = dir.TrimEnd('\\', '/');
            if (p.Length == 0 || d.Length == 0) return false;
            if (string.Equals(p, d, StringComparison.OrdinalIgnoreCase)) return true;
            return p.Length > d.Length && p.StartsWith(d + "\\", StringComparison.OrdinalIgnoreCase);
        }

        static string ResolveExe(string exe)
        {
            if (string.IsNullOrEmpty(exe)) return "";
            try
            {
                string direct = Environment.ExpandEnvironmentVariables(exe.Trim().Trim('"'));
                if (File.Exists(direct)) return direct;
                string name = Path.HasExtension(direct) ? direct : direct + ".exe";
                string path = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (string d in path.Split(';'))
                {
                    if (d.Trim().Length == 0) continue;
                    try
                    {
                        string f = Path.Combine(d.Trim().Trim('"'), name);
                        if (File.Exists(f)) return f;
                    }
                    catch { }
                }
            }
            catch { }
            return "";
        }

        /// <summary>
        /// Запустить программу от имени обычного пользователя, даже если виджет работает с правами администратора
        /// (повышенный процесс запустил бы её тоже с правами). Пустая строка — успех, иначе причина.
        /// </summary>
        public static string StartProgram(string exe, string args, string workDir)
        {
            string lnk = Path.Combine(Path.GetTempPath(), "swrun-" + Guid.NewGuid().ToString("N") + ".lnk");
            try
            {
                string full = ResolveExe(exe);
                if (full.Length == 0) return Lang.S("программа не найдена: ", "program not found: ") + exe;
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                if (t == null) return Lang.S("не удалось запустить без прав администратора", "could not start without administrator rights");
                dynamic sh = Activator.CreateInstance(t);
                dynamic sc = sh.CreateShortcut(lnk);
                sc.TargetPath = full;
                sc.Arguments = args ?? "";
                sc.WorkingDirectory = string.IsNullOrEmpty(workDir) ? Path.GetDirectoryName(full) : workDir;
                sc.Save();
                Process.Start("explorer.exe", "\"" + lnk + "\"");
                string tmp = lnk;
                var th = new System.Threading.Thread(delegate() { System.Threading.Thread.Sleep(10000); try { File.Delete(tmp); } catch { } });
                th.IsBackground = true;
                th.Start();
                return "";
            }
            catch (Exception ex)
            {
                try { File.Delete(lnk); } catch { }
                ErrorLog.Write("start program unelevated", ex);
                return ex.Message;
            }
        }

        /// <summary>
        /// Запустить консольную программу и дождаться её выхода: вывод и ошибки читаются в фоновых
        /// потоках, поэтому большой вывод не блокирует WaitForExit и таймаут настоящий.
        /// Возвращает код выхода; −1 — не запустилась, −2 — не дождались за timeoutMs (процесс завершён).
        /// </summary>
        public static int RunProcess(string exe, string args, int timeoutMs, out string stdout, out string stderr)
        {
            stdout = ""; stderr = "";
            try
            {
                var psi = new ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return -1;
                    string o = "", e = "";
                    var r1 = new System.Threading.Thread(delegate() { try { o = p.StandardOutput.ReadToEnd(); } catch { } });
                    var r2 = new System.Threading.Thread(delegate() { try { e = p.StandardError.ReadToEnd(); } catch { } });
                    r1.IsBackground = true; r2.IsBackground = true;
                    r1.Start(); r2.Start();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        r1.Join(1000); r2.Join(1000);
                        stdout = o; stderr = e;
                        return -2;
                    }
                    r1.Join(3000); r2.Join(3000);
                    stdout = o; stderr = e;
                    return p.ExitCode;
                }
            }
            catch (Exception ex) { ErrorLog.Write("run " + exe, ex); return -1; }
        }

        /// <summary>
        /// Открыть файл (exe, msi) через проводник: он работает с правами обычного пользователя,
        /// поэтому программа не унаследует права администратора виджета. Пустая строка — успех.
        /// </summary>
        public static string OpenViaExplorer(string file)
        {
            try
            {
                if (string.IsNullOrEmpty(file) || !File.Exists(file)) return Lang.S("файл не найден: ", "file not found: ") + file;
                Process.Start("explorer.exe", "\"" + file + "\"");
                return "";
            }
            catch (Exception ex)
            {
                ErrorLog.Write("open via explorer", ex);
                return ex.Message;
            }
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
