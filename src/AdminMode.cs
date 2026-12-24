// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace SysWidget
{
    /// <summary>
    /// Режим администратора. Основной exe по-прежнему запускается без прав (манифест asInvoker), но по желанию
    /// пользователя работает с правами администратора постоянно — как AnVir Task Manager: один раз (с запросом UAC)
    /// создаётся задача планировщика «SysWidget Elevation» с высшими правами, и дальше обычный запуск (ярлык «Пуск»,
    /// автозапуск) сам запускает эту задачу и закрывается — запрос UAC на каждый старт не нужен.
    ///
    /// Устройство: у задачи нет триггеров, только «запустить по требованию»; автозапуск остаётся прежним (ярлык в папке
    /// автозагрузки). Экземпляр без прав при старте видит Prefs.RunAsAdmin, запускает задачу и выходит, а экземпляр с
    /// правами ждёт освобождения мьютекса (аргумент --restart).
    ///
    /// ВАЖНО: повышенный процесс запускается из exe-файла, поэтому папка с программой должна быть недоступна для записи
    /// чужим программам, иначе подмена файла получила бы права администратора.
    /// </summary>
    public static class AdminMode
    {
        // 08.12.2026: задача под именем «SysWidget Elevated» на одной машине оказалась испорченной — видна и включена,
        // но запуск падает с «Параметр задан неверно» (0x80070057), и пересоздание под тем же именем не помогает:
        // сбой закреплён за именем. Задача «SysWidget Elevation» создаётся и запускается нормально.
        // Если имя снова начнёт падать — брать новое, а прежнее добавлять в LegacyTaskNames.
        public const string TaskName = "SysWidget Elevation";
        // прежние имена: Disable удаляет их, если они есть (под ними планировщик на части машин хранит неработающую задачу)
        static readonly string[] LegacyTaskNames = { "SysWidget Elevated", "SysWidget Admin", "SysWidget (admin)" };

        /// <summary>Процесс запущен с правами администратора (повышенный токен).</summary>
        public static readonly bool IsElevated = CheckElevated();

        /// <summary>Закрыть виджет (ставит Program): после запуска экземпляра с другими правами этот закрывается.</summary>
        public static Action ExitHook;

        static bool CheckElevated()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        static string Schtasks { get { return Path.Combine(Environment.SystemDirectory, "schtasks.exe"); } }

        /// <summary>Запустить schtasks.exe и вернуть код выхода: 1223 — запрос UAC отклонён, −1 — не удалось запустить, −2 — не дождались.</summary>
        static int RunSchtasks(string args, bool elevate)
        {
            try
            {
                var psi = new ProcessStartInfo(Schtasks, args);
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                if (elevate && !IsElevated)
                {
                    psi.UseShellExecute = true;
                    psi.Verb = "runas";
                }
                else
                {
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                }
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return -1;
                    if (!p.WaitForExit(30000)) return -2;
                    return p.ExitCode;
                }
            }
            catch (Win32Exception ex)
            {
                if (ex.NativeErrorCode == 1223) return 1223;
                ErrorLog.Write("schtasks", ex);
                return -1;
            }
            catch (Exception ex)
            {
                ErrorLog.Write("schtasks", ex);
                return -1;
            }
        }

        static string Reason(int code)
        {
            if (code == 1223) return Lang.S("запрос UAC отклонён", "UAC prompt declined");
            if (code == -2) return Lang.S("планировщик не ответил", "task scheduler did not answer");
            return Lang.S("планировщик вернул код ", "task scheduler returned code ") + code;
        }

        /// <summary>Задача уже создана (проверка не требует прав).</summary>
        public static bool TaskExists()
        {
            return RunSchtasks("/Query /TN \"" + TaskName + "\"", false) == 0;
        }

        /// <summary>
        /// Файл, который запускает задача (путь из её описания), или null, если задачи нет или путь не прочитан.
        /// Если файла уже нет (программу перенесли в другую папку), задачу надо пересоздать — иначе перенаправление
        /// в экземпляр с правами не сработало бы, и программа не запустилась бы вовсе. А если файл есть (например,
        /// рядом лежит копия для разработки), чужую задачу не трогаем.
        /// </summary>
        public static string TaskTarget()
        {
            try
            {
                var psi = new ProcessStartInfo(Schtasks, "/Query /TN \"" + TaskName + "\" /XML");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                using (Process p = Process.Start(psi))
                {
                    string xml = p.StandardOutput.ReadToEnd();
                    if (!p.WaitForExit(15000)) return null;
                    int a = xml.IndexOf("<Command>", StringComparison.OrdinalIgnoreCase);
                    int b = xml.IndexOf("</Command>", StringComparison.OrdinalIgnoreCase);
                    if (a < 0 || b <= a) return null;
                    string raw = xml.Substring(a + 9, b - a - 9).Trim();
                    return System.Net.WebUtility.HtmlDecode(raw);
                }
            }
            catch (Exception ex)
            {
                ErrorLog.Write("task target", ex);
                return null;
            }
        }

        /// <summary>Запустить задачу: появится экземпляр с правами администратора, без запроса UAC.</summary>
        public static bool RunTask()
        {
            return RunSchtasks("/Run /TN \"" + TaskName + "\"", false) == 0;
        }

        static string TaskXml(string exe)
        {
            string user = SecurityElement.Escape(WindowsIdentity.GetCurrent().Name);
            string cmd = SecurityElement.Escape(exe);
            string dir = SecurityElement.Escape(Path.GetDirectoryName(exe));
            return "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n"
                + "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n"
                + "  <RegistrationInfo><Description>SysWidget с правами администратора: запуск по требованию без запроса UAC</Description></RegistrationInfo>\r\n"
                + "  <Triggers />\r\n"
                + "  <Principals><Principal id=\"Author\"><UserId>" + user + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>\r\n"
                + "  <Settings>\r\n"
                + "    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n"
                + "    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n"
                + "    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n"
                + "    <AllowHardTerminate>true</AllowHardTerminate>\r\n"
                + "    <StartWhenAvailable>false</StartWhenAvailable>\r\n"
                + "    <AllowStartOnDemand>true</AllowStartOnDemand>\r\n"
                + "    <Enabled>true</Enabled>\r\n"
                + "    <Hidden>false</Hidden>\r\n"
                + "    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\r\n"
                + "    <Priority>7</Priority>\r\n"
                + "  </Settings>\r\n"
                + "  <Actions Context=\"Author\"><Exec><Command>" + cmd + "</Command><Arguments>--restart</Arguments><WorkingDirectory>" + dir + "</WorkingDirectory></Exec></Actions>\r\n"
                + "</Task>\r\n";
        }

        /// <summary>
        /// Папка программы защищена от записи обычных программ: задача планировщика запускает exe с правами
        /// администратора, поэтому подмена файла в доступной для записи папке дала бы права администратора.
        /// Program Files и Windows считаются защищёнными; для других мест смотрим права доступа папки.
        /// </summary>
        public static bool IsExeDirProtected(string exe)
        {
            try
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(exe));
                if (string.IsNullOrEmpty(dir)) return false;
                string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                if (Utils.PathWithin(dir, pf) || Utils.PathWithin(dir, pf86) || Utils.PathWithin(dir, win)) return true;

                var sec = new DirectoryInfo(dir).GetAccessControl();
                SecurityIdentifier userSid = WindowsIdentity.GetCurrent().User;
                var everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
                var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
                var auth = new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null);
                var inter = new SecurityIdentifier(WellKnownSidType.InteractiveSid, null);
                const int writeBits = (int)(FileSystemRights.CreateFiles | FileSystemRights.WriteData | FileSystemRights.AppendData
                    | FileSystemRights.CreateDirectories | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles
                    | FileSystemRights.Modify | FileSystemRights.FullControl | FileSystemRights.TakeOwnership | FileSystemRights.ChangePermissions);
                foreach (FileSystemAccessRule r in sec.GetAccessRules(true, true, typeof(SecurityIdentifier)))
                {
                    if (r.AccessControlType != AccessControlType.Allow) continue;
                    if (((int)r.FileSystemRights & writeBits) == 0) continue;
                    SecurityIdentifier sid = r.IdentityReference as SecurityIdentifier;
                    if (sid == null) continue;
                    if (sid.Equals(userSid) || sid.Equals(everyone) || sid.Equals(users) || sid.Equals(auth) || sid.Equals(inter)) return false;
                }
                return true;
            }
            catch { return false; }
        }

        /// <summary>Причина отказа включать режим администратора для exe из доступной на запись папки; пустая строка — можно.</summary>
        public static string ExeDirError(string exe)
        {
            if (IsExeDirProtected(exe)) return "";
            return Lang.S("Папка программы доступна для записи обычным программам, поэтому запускать из неё виджет с правами администратора небезопасно. Установите SysWidget в Program Files — там режим администратора включается.",
                          "The program folder is writable by ordinary programs, so running the widget as administrator from it is unsafe. Install SysWidget into Program Files — administrator mode works there.");
        }

        /// <summary>Аргумент повышенного экземпляра, который создаёт задачу (см. TaskCli).</summary>
        public const string TaskCliArg = "--admin-task";

        /// <summary>Создать задачу (покажет запрос UAC). Пустая строка — успех, иначе причина. Вызывать из фонового потока.</summary>
        public static string Enable()
        {
            string dirErr = ExeDirError(Assembly.GetExecutingAssembly().Location);
            if (dirErr.Length > 0) return dirErr;
            if (IsElevated) return CreateTask();
            try
            {
                // запрос прав поднимает наш же exe: так XML задачи не лежит во временной папке,
                // куда может писать другой процесс пользователя (раньше его можно было подменить)
                string exe = Assembly.GetExecutingAssembly().Location;
                var psi = new ProcessStartInfo(exe, TaskCliArg);
                psi.UseShellExecute = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.Verb = "runas";
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return Lang.S("не удалось показать запрос прав", "could not show the elevation prompt");
                    if (!p.WaitForExit(120000)) return Lang.S("запрос прав не завершился", "the elevation prompt did not finish");
                    if (p.ExitCode != 0) return Lang.S("не удалось создать задачу планировщика", "could not create the scheduled task");
                    return "";
                }
            }
            catch (Win32Exception ex)
            {
                if (ex.NativeErrorCode == 1223) return Lang.S("запрос UAC отклонён", "UAC prompt declined");
                ErrorLog.Write("admin mode enable", ex);
                return ex.Message;
            }
            catch (Exception ex)
            {
                ErrorLog.Write("admin mode enable", ex);
                return ex.Message;
            }
        }

        /// <summary>Точка входа «--admin-task» (запускается с правами): создать задачу и выйти.</summary>
        public static int TaskCli()
        {
            try { ErrorLog.Init(AppPaths.DataDir); } catch { }
            string err = CreateTask();
            if (err.Length > 0) ErrorLog.Write("admin task create", err);
            return err.Length == 0 ? 0 : 1;
        }

        /// <summary>Создать задачу напрямую через COM-планировщик из XML в памяти (нужны права администратора).</summary>
        static string CreateTask()
        {
            try
            {
                string exe = Assembly.GetExecutingAssembly().Location;
                string dirErr = ExeDirError(exe);
                if (dirErr.Length > 0) return dirErr;
                Type st = Type.GetTypeFromProgID("Schedule.Service");
                if (st == null) return Lang.S("планировщик заданий недоступен", "Task Scheduler is not available");
                dynamic svc = Activator.CreateInstance(st);
                svc.Connect();
                dynamic folder = svc.GetFolder("\\");
                folder.RegisterTask(TaskName, TaskXml(exe), 6, WindowsIdentity.GetCurrent().Name, null, 3, null);
                return "";
            }
            catch (Exception ex)
            {
                ErrorLog.Write("admin task create", ex);
                return ex.Message;
            }
        }

        /// <summary>Удалить задачу (без прав покажет запрос UAC). Пустая строка — успех, иначе причина.</summary>
        public static string Disable()
        {
            try
            {
                int code = 0;
                if (TaskExists()) code = RunSchtasks("/Delete /TN \"" + TaskName + "\" /F", true);
                foreach (string old in LegacyTaskNames)
                    if (RunSchtasks("/Query /TN \"" + old + "\"", false) == 0) RunSchtasks("/Delete /TN \"" + old + "\" /F", true);
                return code == 0 ? "" : Reason(code);
            }
            catch (Exception ex)
            {
                ErrorLog.Write("admin mode disable", ex);
                return ex.Message;
            }
        }

        /// <summary>
        /// Перезапустить виджет с другими правами и закрыть этот экземпляр: elevated = true — запуск задачи
        /// (с правами администратора), false — обычный запуск через проводник (без прав).
        /// </summary>
        public static void Relaunch(bool elevated)
        {
            bool ok;
            if (elevated) ok = RunTask();
            else ok = StartNormal();
            if (ok && ExitHook != null) ExitHook();
        }

        /// <summary>
        /// Запустить exe обычным пользователем, а не с наследованием повышения: проводник сам запускает программу
        /// с обычным токеном. Небольшая пауза нужна, чтобы этот экземпляр успел закрыться и отдать мьютекс.
        /// </summary>
        static bool StartNormal()
        {
            try
            {
                string exe = Assembly.GetExecutingAssembly().Location;
                string cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
                string explorer = Path.Combine(Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows", "explorer.exe");
                var psi = new ProcessStartInfo(cmd, "/c ping -n 4 127.0.0.1 >nul & \"" + explorer + "\" \"" + exe + "\"");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                ErrorLog.Write("start normal", ex);
                return false;
            }
        }

        /// <summary>
        /// Режимы командной строки «--admin-on» / «--admin-off»: включить или выключить режим без окон (для проверки и
        /// сценариев). Включение создаёт задачу и ставит флаг в prefs.json; возвращает код выхода (0 — успех).
        /// </summary>
        public static int CliMain(string arg)
        {
            try { ErrorLog.Init(AppPaths.DataDir); } catch { }
            bool on = arg == "--admin-on";
            string err = on ? Enable() : Disable();
            if (err.Length > 0)
            {
                ErrorLog.Write("admin cli", err);
                return 1;
            }
            Prefs.Load(AppPaths.File_("prefs.json"));
            Prefs.RunAsAdmin = on;
            Prefs.Save();
            return 0;
        }
    }
}
