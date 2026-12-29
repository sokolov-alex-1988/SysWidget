// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace SysWidget
{
    /// <summary>Необязательный драйвер из Центра обновления: название и сведения для сопоставления с установленным устройством.</summary>
    public sealed class WinDriverInfo
    {
        public string Title = "", HardwareId = "", Provider = "", Version = "";
        public DateTime Date;
    }

    /// <summary>Доступное обновление программы (из winget).</summary>
    public sealed class AppUpdate
    {
        public string Name, Id, Version, Available;
    }

    /// <summary>
    /// Проверка обновлений без прав администратора: Windows — через встроенный Windows
    /// Update Agent (COM, поиск доступен обычному пользователю), программы — через winget.
    /// Установку не делаем: Windows ставит обновления только с правами администратора,
    /// а программы обновляет сам пользователь в видимом окне winget.
    /// Результат запоминается, чтобы окно настроек не гоняло проверку при каждом открытии.
    /// </summary>
    public static class Updates
    {
        // volatile: списки пишутся фоновым потоком и читаются интерфейсом без блокировки
        /// <summary>Программные обновления Windows (без драйверов): то, что Центр обновления показывает в основном списке.</summary>
        public static volatile List<string> WinTitles = new List<string>();
        /// <summary>Необязательные драйверы: Центр обновления прячет их в «Дополнительных параметрах».</summary>
        public static volatile List<string> WinDrivers = new List<string>();
        /// <summary>Те же необязательные драйверы с идентификатором оборудования (для «Помощника»), по тем же индексам.</summary>
        public static volatile List<WinDriverInfo> WinDriverInfos = new List<WinDriverInfo>();
        public static volatile List<AppUpdate> Apps = new List<AppUpdate>();
        /// <summary>Размер загрузки в байтах по тем же индексам, что WinTitles и WinDrivers (0 — Windows не сообщила). У программ (winget) размера нет.</summary>
        public static volatile List<long> WinSizes = new List<long>(), WinDriverSizes = new List<long>();
        public static volatile string WinError = "", AppError = "";
        public static DateTime Checked = DateTime.MinValue;
        public static volatile bool Busy;

        // ---------------------------------------------------------------- Windows

        /// <summary>
        /// Неустановленные обновления: программные и драйверы раздельно. Драйверы Центр
        /// обновления в основной список не включает, поэтому в «есть обновления» их не считаем.
        /// Медленно (десятки секунд) — только из фона.
        /// </summary>
        /// <summary>
        /// Правдоподобный предел размера загрузки. Для обновлений, доставляемых через UUP
        /// (полные сборки Windows), Windows Update Agent в MaxDownloadSize возвращает сумму
        /// всех файлов пакета — всех редакций и языков. Наблюдали 90,7 ГБ для ежемесячного
        /// обновления KB5135566 (13 426 файлов), хотя реально скачивается в разы меньше.
        /// Такие числа не показываем: лучше «—», чем ложные 90 ГБ.
        /// </summary>
        const long MaxPlausibleDownload = 10L * 1024 * 1024 * 1024;

        static void CheckWindows(out List<string> software, out List<string> drivers, out string error, out List<long> softwareSizes, out List<long> driverSizes, out List<WinDriverInfo> driverInfos)
        {
            error = "";
            software = new List<string>();
            drivers = new List<string>();
            softwareSizes = new List<long>();
            driverSizes = new List<long>();
            driverInfos = new List<WinDriverInfo>();
            try
            {
                Type t = Type.GetTypeFromProgID("Microsoft.Update.Session");
                if (t == null) { error = Lang.S("Windows Update Agent недоступен", "Windows Update Agent unavailable"); return; }
                dynamic session = Activator.CreateInstance(t);
                dynamic searcher = session.CreateUpdateSearcher();
                dynamic result = searcher.Search("IsInstalled=0 and IsHidden=0");
                int n = result.Updates.Count;
                for (int i = 0; i < n; i++)
                {
                    dynamic u = result.Updates.Item(i);
                    int type = (int)u.Type;                    // 1 — программное, 2 — драйвер
                    long size = 0;
                    try { size = (long)Convert.ToDecimal(u.MaxDownloadSize); } catch { }
                    if (size < 0 || size > MaxPlausibleDownload) size = 0;      // см. MaxPlausibleDownload
                    if (type == 2)
                    {
                        string title = (string)u.Title;
                        drivers.Add(title); driverSizes.Add(size);
                        var di = new WinDriverInfo();
                        di.Title = title;
                        try { di.HardwareId = Convert.ToString(u.DriverHardwareID) ?? ""; } catch { }
                        try { di.Provider = Convert.ToString(u.DriverProvider) ?? ""; } catch { }
                        try { di.Version = Convert.ToString(u.DriverVerVersion) ?? ""; } catch { }
                        try { di.Date = Convert.ToDateTime(u.DriverVerDate); } catch { }
                        driverInfos.Add(di);
                    }
                    else { software.Add((string)u.Title); softwareSizes.Add(size); }
                }
            }
            catch (Exception ex)
            {
                ErrorLog.Write("check windows updates", ex);
                error = Lang.S("не удалось проверить (", "check failed (") + ex.Message.Trim() + ")";
            }
        }

        // ----------------------------------------------------------------- winget

        const string WingetArgs = "upgrade --include-unknown --disable-interactivity --accept-source-agreements";

        /// <summary>
        /// Одна попытка: запуск winget, ожидание с настоящим таймаутом (чтение вывода идёт
        /// в фоне, иначе зависший winget завесил бы и ReadToEnd).
        /// </summary>
        static bool RunWinget(out string text, out int exitCode)
        {
            text = ""; exitCode = -1;
            var psi = new ProcessStartInfo("winget.exe", WingetArgs);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.StandardOutputEncoding = Encoding.UTF8;

            using (Process p = Process.Start(psi))
            {
                string captured = "";
                var reader = new System.Threading.Thread((System.Threading.ThreadStart)delegate
                {
                    try { captured = p.StandardOutput.ReadToEnd(); } catch { }
                });
                reader.IsBackground = true;
                reader.Start();

                if (!p.WaitForExit(90000))
                {
                    try { p.Kill(); } catch { }
                    return false;
                }
                reader.Join(5000);
                text = captured;
                exitCode = p.ExitCode;
                return true;
            }
        }

        /// <summary>
        /// Надёжность: таблица есть и разобрана — список; таблицы нет, winget завершился
        /// кодом 0 — обновлений нет; любой другой исход (код ≠ 0, таймаут, таблица не
        /// распознана) — ошибка, а не «всё актуально». Один повтор при сбое.
        /// </summary>
        static List<AppUpdate> CheckApps(out string error)
        {
            error = "";
            try
            {
                for (int attempt = 1; attempt <= 2; attempt++)
                {
                    string text; int code;
                    if (!RunWinget(out text, out code))
                    {
                        error = Lang.S("winget не ответил за 90 с", "winget did not answer in 90 s");
                        continue;
                    }

                    List<AppUpdate> rows = ParseWinget(text);
                    if (rows != null && rows.Count > 0) { error = ""; return rows; }   // нашли
                    if (rows == null)
                    {
                        error = Lang.S("не удалось разобрать ответ winget", "could not parse winget output");
                        continue;
                    }
                    if (code == 0) { error = ""; return rows; }                         // таблицы нет, код 0 — обновлений нет
                    error = Lang.S("winget завершился с кодом 0x", "winget exited with code 0x") + code.ToString("X");
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                error = Lang.S("winget не установлен", "winget is not installed");
            }
            catch (Exception ex)
            {
                ErrorLog.Write("check app updates", ex);
                error = Lang.S("не удалось проверить (", "check failed (") + ex.Message.Trim() + ")";
            }
            return new List<AppUpdate>();
        }

        /// <summary>
        /// Таблица winget: заголовок, строка из дефисов, затем строки. Колонки режем по
        /// позициям слов заголовка — так не зависит от языка и пробелов в названиях программ.
        /// </summary>
        public static List<AppUpdate> ParseWinget(string text)
        {
            var res = new List<AppUpdate>();
            var lines = new List<string>();
            foreach (string raw in text.Split('\n'))
            {
                // индикатор «- \ | /» winget рисует через \r: берём последнюю часть
                string[] parts = raw.Split('\r');
                string line = "";
                for (int i = parts.Length - 1; i >= 0; i--)
                    if (parts[i].Trim().Length > 0) { line = parts[i]; break; }
                lines.Add(line.TrimEnd());
            }

            int dash = -1;
            for (int i = 1; i < lines.Count; i++)
                if (Regex.IsMatch(lines[i], "^-{10,}$") && lines[i - 1].Trim().Length > 0) { dash = i; break; }
            if (dash < 0) return res;

            var cols = new List<int>();
            foreach (Match m in Regex.Matches(lines[dash - 1], @"\S+")) cols.Add(m.Index);
            if (cols.Count < 4) return null;                // таблица есть, но формат незнакомый

            for (int i = dash + 1; i < lines.Count; i++)
            {
                string l = lines[i];
                if (l.Length <= cols[2]) break;          // пустая строка или итоговая надпись
                string name = Cut(l, cols[0], cols[1]);
                string id = Cut(l, cols[1], cols[2]);
                string ver = Cut(l, cols[2], cols[3]);
                string avail = Cut(l, cols[3], cols.Count > 4 ? cols[4] : l.Length);
                if (id.Length == 0 || id.IndexOf(' ') >= 0) break;
                res.Add(new AppUpdate { Name = name, Id = id, Version = ver, Available = avail });
            }
            return res.Count > 0 ? res : null;              // заголовок есть, а строк разобрать не удалось
        }

        static string Cut(string s, int from, int to)
        {
            if (from >= s.Length) return "";
            if (to > s.Length) to = s.Length;
            return s.Substring(from, to - from).Trim();
        }

        /// <summary>Обновить одну программу: видимое окно winget, чтобы пользователь видел запрос UAC.</summary>
        public static void UpgradeApp(string id)
        {
            if (!Regex.IsMatch(id ?? "", @"^[A-Za-z0-9._+\-]+$")) return;   // id идёт в командную строку
            try
            {
                StartWingetWindow("upgrade --id " + id + " --accept-source-agreements --accept-package-agreements");
            }
            catch (Exception ex) { ErrorLog.Write("upgrade app", ex); }
        }

        /// <summary>Обновить выбранные программы: одно видимое окно winget, команды идут по очереди (cmd через проводник — с обычными правами пользователя).</summary>
        public static void UpgradeApps(List<string> ids)
        {
            if (ids == null || ids.Count == 0) return;
            var sb = new StringBuilder("@echo off\r\n");
            int n = 0;
            foreach (string id in ids)
            {
                if (!Regex.IsMatch(id ?? "", @"^[A-Za-z0-9._+\-]+$")) continue;   // id идёт в командную строку
                sb.Append("winget upgrade --id ").Append(id).Append(" --accept-source-agreements --accept-package-agreements\r\n");
                n++;
            }
            if (n == 0) return;
            sb.Append("pause\r\n");
            try
            {
                string file = AppPaths.File_("winget-update.cmd");
                File.WriteAllText(file, sb.ToString(), Encoding.Default);
                var psi = new ProcessStartInfo("explorer.exe", "\"" + file + "\"");
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                ErrorLog.Write("upgrade apps", ex);
                foreach (string id in ids) UpgradeApp(id);
            }
        }

        /// <summary>Обновить все программы из списка: видимое окно winget (запрос UAC виден пользователю). Драйверы и Windows сюда не входят.</summary>
        public static void UpgradeAll()
        {
            try
            {
                StartWingetWindow("upgrade --all --include-unknown --accept-source-agreements --accept-package-agreements");
            }
            catch (Exception ex) { ErrorLog.Write("upgrade all", ex); }
        }

        /// <summary>
        /// Видимое окно winget в паузе (чтобы прочитать итог). Виджет работает с правами администратора,
        /// поэтому дочерний winget тоже был бы повышенным — а MSI-пакеты, установленные в пользовательской области
        /// (например, GitHub CLI, GitLab CLI), из повышенного контекста не обновляются: «Запрошенная операция
        /// не разрешена из контекста администратора для пакетов, установленных в пользовательской области».
        /// Поэтому команда пишется в .cmd-файл и открывается через проводник
        /// (explorer.exe) — он запускает её с обычным токеном пользователя (проверено 26.12.2026:
        /// explorer.exe даёт admin=False, Shell.Application — admin=True, не подходит). Пакеты для всей
        /// машины winget сам поставит с запросом UAC. Не вышло через проводник — обычный запуск, как раньше.
        /// </summary>
        static void StartWingetWindow(string wingetArgs)
        {
            if (StartViaExplorer(wingetArgs)) return;
            var psi = new ProcessStartInfo("cmd.exe",
                "/c \"winget " + wingetArgs + " & pause\"");
            psi.UseShellExecute = true;
            Process.Start(psi);
        }

        /// <summary>Открыть окно winget с обычными правами: .cmd в папке данных → explorer.exe.</summary>
        static bool StartViaExplorer(string wingetArgs)
        {
            try
            {
                string file = AppPaths.File_("winget-update.cmd");
                File.WriteAllText(file, "@echo off\r\nwinget " + wingetArgs + "\r\npause\r\n", Encoding.Default);
                var psi = new ProcessStartInfo("explorer.exe", "\"" + file + "\"");
                psi.UseShellExecute = true;
                Process.Start(psi);
                return true;
            }
            catch (Exception ex) { ErrorLog.Write("winget via explorer", ex); return false; }
        }

        /// <summary>Итог установки обновлений Windows.</summary>
        public sealed class InstallResult
        {
            public int Installed, Failed;
            public bool RebootRequired;
            public string Error = "";
            public List<string> Lines = new List<string>();
        }

        /// <summary>Идёт скачивание и установка обновлений Windows.</summary>
        public static volatile bool Installing;

        /// <summary>
        /// Скачать и установить программные обновления Windows через Windows Update Agent. Драйверы и обновления, которым нужно
        /// участие пользователя, пропускаются. Нужны права администратора (проверяет вызывающий). Работает в фоне, done зовётся
        /// из фонового потока; после установки список обновлений перепроверяется сам.
        /// </summary>
        public static void InstallWindows(Action<InstallResult> done)
        {
            InstallStart("IsInstalled=0 and IsHidden=0 and Type='Software'", null, null, "install windows updates", done);
        }

        /// <summary>Установить только выбранные обновления Windows (по точным названиям); остальные не трогает.</summary>
        public static void InstallWindowsSelected(List<string> titles, Action<InstallResult> done)
        {
            if (titles == null || titles.Count == 0) return;
            InstallStart("IsInstalled=0 and IsHidden=0 and Type='Software'", titles, null, "install selected windows updates", done);
        }

        /// <summary>
        /// Скачать и установить один необязательный драйвер из списка (по точному названию строки) через Windows Update Agent.
        /// Остальные драйверы не трогает; после установки список перепроверяется сам.
        /// </summary>
        public static void InstallDriver(string title, Action<InstallResult> done)
        {
            InstallStart("IsInstalled=0 and IsHidden=0 and Type='Driver'", new List<string>(new string[] { title }), title, "install windows driver", done);
        }

        static void InstallStart(string search, List<string> onlyTitles, string driverTitle, string logTag, Action<InstallResult> done)
        {
            if (Busy || Installing) return;
            Installing = true;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                var res = new InstallResult();
                try { InstallCore(search, onlyTitles, driverTitle, res); }
                catch (Exception ex)
                {
                    ErrorLog.Write(logTag, ex);
                    res.Error = ex.Message.Trim();
                }
                finally { Installing = false; }
                Checked = DateTime.MinValue;        // список устарел
                Run(null);                          // и сразу пересчитывается
                if (done != null) done(res);
            });
        }

        /// <summary>driverTitle == null — все программные обновления; иначе только драйвер с этим названием.</summary>
        static void InstallCore(string search, List<string> onlyTitles, string driverTitle, InstallResult res)
        {
            bool explicitPick = onlyTitles != null;
            Type t = Type.GetTypeFromProgID("Microsoft.Update.Session");
            if (t == null) { res.Error = Lang.S("Windows Update Agent недоступен", "Windows Update Agent unavailable"); return; }
            dynamic session = Activator.CreateInstance(t);
            dynamic searcher = session.CreateUpdateSearcher();
            dynamic found = searcher.Search(search);
            Type ct = Type.GetTypeFromProgID("Microsoft.Update.UpdateColl");
            dynamic pick = Activator.CreateInstance(ct);
            int n = found.Updates.Count;
            bool matched = false;
            var pickedTitles = new List<string>();
            for (int i = 0; i < n; i++)
            {
                dynamic u = found.Updates.Item(i);
                string title = (string)u.Title;
                if (onlyTitles != null && !onlyTitles.Contains(title)) continue;
                if (driverTitle != null && !string.Equals(title, driverTitle, StringComparison.Ordinal)) continue;
                matched = true;
                bool needInput = false;
                try { needInput = (bool)u.InstallationBehavior.CanRequestUserInput; } catch { }
                // при массовой установке программных обновлений пропускаем те, что могут спросить пользователя;
                // выбранные пользователем обновления и драйвер ставим по явному подтверждению из диалога — даже если
                // Windows помечает их «может запросить ввод» (в Центре обновления такой драйвер может и не показываться)
                if (needInput && !explicitPick) { res.Lines.Add(Lang.S("пропущено, нужно ваше участие: ", "skipped, needs your input: ") + title); continue; }
                try { if (!(bool)u.EulaAccepted) u.AcceptEula(); } catch { }
                pick.Add(u);
                pickedTitles.Add(title);
                if (driverTitle != null) break;
            }
            if (driverTitle != null && (int)pick.Count == 0)
            {
                res.Error = matched
                    ? Lang.S("не удалось подготовить драйвер к установке — нажмите «Обновить» и попробуйте снова", "could not prepare the driver for installation — press Refresh and try again")
                    : Lang.S("необязательный драйвер не найден в списке обновлений Windows (возможно, уже установлен) — нажмите «Обновить»", "the optional driver was not found in Windows Update (it may already be installed) — press Refresh");
                return;
            }
            if (onlyTitles != null && driverTitle == null)
                foreach (string tn in onlyTitles) if (!pickedTitles.Contains(tn)) res.Lines.Add(Lang.S("не найдено (возможно, уже установлено): ", "not found (maybe already installed): ") + tn);
            if ((int)pick.Count == 0) return;

            dynamic downloader = session.CreateUpdateDownloader();
            downloader.Updates = pick;
            dynamic dr = downloader.Download();
            int dcode = (int)dr.ResultCode;                  // 2 — успешно, 3 — с ошибками, 4 — не удалось, 5 — прервано
            if (dcode == 4 || dcode == 5)
            {
                res.Error = Lang.S("не удалось скачать обновления (код 0x", "could not download the updates (code 0x") + ((int)dr.HResult).ToString("X") + ")";
                return;
            }

            dynamic ready = Activator.CreateInstance(ct);
            int pc = (int)pick.Count;
            for (int i = 0; i < pc; i++)
            {
                dynamic u = pick.Item(i);
                if ((bool)u.IsDownloaded) ready.Add(u);
            }
            int rc = (int)ready.Count;
            if (rc == 0) { res.Error = Lang.S("обновления не скачались", "the updates were not downloaded"); return; }

            dynamic installer = session.CreateUpdateInstaller();
            installer.Updates = ready;
            installer.AllowSourcePrompts = false;
            try { installer.ForceQuiet = true; } catch { }
            dynamic ir = installer.Install();
            res.RebootRequired = (bool)ir.RebootRequired;
            for (int k = 0; k < rc; k++)
            {
                dynamic ur = ir.GetUpdateResult(k);
                int code = (int)ur.ResultCode;
                string title = (string)ready.Item(k).Title;
                if (code == 2 || code == 3) res.Installed++;
                else { res.Failed++; res.Lines.Add(title + Lang.S(" — ошибка 0x", " — error 0x") + ((int)ur.HResult).ToString("X")); }
            }
        }

        public static void OpenWindowsUpdate()
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:windowsupdate") { UseShellExecute = true }); }
            catch (Exception ex) { ErrorLog.Write("open windows update", ex); }
        }

        // ----------------------------------------------------------------- запуск

        /// <summary>Проверить всё в фоне и позвать done в этом же потоке по окончании.</summary>
        public static void Run(Action done)
        {
            if (Busy || Installing) return;
            Busy = true;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                List<string> sw = new List<string>(), dr = new List<string>();
                List<long> sws = new List<long>(), drs = new List<long>();
                List<WinDriverInfo> dri = new List<WinDriverInfo>();
                string we = "", ae = "";
                List<AppUpdate> a = new List<AppUpdate>();
                try
                {
                    // Windows ищется долго, winget — быстро: идут параллельно
                    var tw = new System.Threading.Thread((System.Threading.ThreadStart)delegate
                    {
                        List<string> s2, d2; string e2; List<long> z2, y2; List<WinDriverInfo> i2;
                        CheckWindows(out s2, out d2, out e2, out z2, out y2, out i2);
                        sw = s2; dr = d2; we = e2; sws = z2; drs = y2; dri = i2;
                    });
                    tw.IsBackground = true;
                    tw.Start();
                    a = CheckApps(out ae);
                    tw.Join();
                }
                catch (Exception ex) { ErrorLog.Write("check updates", ex); }
                finally
                {
                    WinTitles = sw; WinDrivers = dr; WinDriverInfos = dri; WinError = we; WinSizes = sws; WinDriverSizes = drs;
                    Apps = a; AppError = ae;
                    System.Threading.Thread.MemoryBarrier();      // списки — до отметки «проверено»: UI не увидит новые заголовки со старыми размерами
                    Checked = DateTime.Now;
                    Busy = false;
                }
                try { if (done != null) done(); } catch (Exception ex) { ErrorLog.Write("check updates done", ex); }
            });
        }
    }
}
