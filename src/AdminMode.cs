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
    /// Запуск с правами администратора. Виджет всегда работает с правами (манифест asInvoker, чтобы повышенный экземпляр
    /// мог запускаться из задачи планировщика без UAC). Из защищённой папки (Program Files) один раз с запросом UAC
    /// создаётся задача планировщика «SysWidget Elevation» с высшими правами, и дальше обычный запуск (ярлык «Пуск»,
    /// автозапуск) сам запускает эту задачу и закрывается — запрос UAC на каждый старт не нужен. Из папки, доступной
    /// на запись, задача небезопасна — там запрос UAC показывается при каждом запуске.
    ///
    /// Устройство: у задачи нет триггеров, только «запустить по требованию»; автозапуск остаётся прежним (ярлык в папке
    /// автозагрузки). Экземпляр без прав при старте поднимает повышенный и выходит, а экземпляр с правами ждёт
    /// освобождения мьютекса (аргумент --restart).
    ///
    /// ВАЖНО: повышенный процесс запускается из exe-файла, поэтому задача планировщика допустима только в папке,
    /// недоступной для записи чужим программам, иначе подмена файла получила бы права администратора.
    /// </summary>
    public static class AdminMode
    {
        // 08.12.2026: задача под именем «SysWidget Elevated» на одной машине оказалась испорченной — видна и включена,
        // но запуск падает с «Параметр задан неверно» (0x80070057), и пересоздание под тем же именем не помогает:
        // сбой закреплён за именем. Задача «SysWidget Elevation» создаётся и запускается нормально.
        // Если имя снова начнёт падать — брать новое имя задачи.
        public const string TaskName = "SysWidget Elevation";

        /// <summary>Процесс запущен с правами администратора (повышенный токен).</summary>
        public static readonly bool IsElevated = CheckElevated();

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
            return Lang.S("Папка программы доступна для записи обычным программам, поэтому запускать из неё виджет с правами администратора без запроса UAC небезопасно. Установите SysWidget в Program Files — оттуда он запускается без запросов UAC.",
                          "The program folder is writable by ordinary programs, so running the widget as administrator from it without a UAC prompt is unsafe. Install SysWidget into Program Files — task-based silent start works there.");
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

        /// <summary>
        /// Поднять экземпляр с правами администратора и выйти: из защищённой папки — задачей планировщика без UAC
        /// (при первом запуске задача создаётся с одним запросом UAC), из папки, доступной на запись, — прямым
        /// запросом UAC. true — повышенный экземпляр запущен, этот должен закрыться; false — отказ UAC или ошибка.
        /// </summary>
        public static bool RedirectElevated()
        {
            string exe = Assembly.GetExecutingAssembly().Location;
            if (IsExeDirProtected(exe))
            {
                // задача есть, но файла, на который она указывает, уже нет (программу перенесли) — пересоздаём её под этот exe;
                // если файл на месте (другая копия), чужую задачу не трогаем и просто запускаем её.
                bool ready = TaskExists();
                if (ready)
                {
                    string target = TaskTarget();
                    if (target == null || !File.Exists(target)) ready = Enable().Length == 0;
                }
                else ready = Enable().Length == 0;
                if (ready && RunTask()) return true;
                ErrorLog.Write("elevate", new Exception("task redirect failed"));
                return false;
            }
            try
            {
                var psi = new ProcessStartInfo(exe, "--restart");
                psi.UseShellExecute = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.WorkingDirectory = Path.GetDirectoryName(exe) ?? "";
                psi.Verb = "runas";
                Process.Start(psi);
                return true;
            }
            catch (Win32Exception ex)
            {
                if (ex.NativeErrorCode != 1223) ErrorLog.Write("elevate", ex);
                return false;
            }
            catch (Exception ex)
            {
                ErrorLog.Write("elevate", ex);
                return false;
            }
        }
    }
}
