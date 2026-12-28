// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace SysWidget
{
    /// <summary>
    /// «Кто держит файл»: Restart Manager (rstrtmgr.dll) — тот же механизм, которым установщики Windows узнают, какие программы
    /// мешают заменить файл. Показывает программы и службы, у которых файл открыт. Ничего не завершает и не меняет.
    /// </summary>
    public static class PcLock
    {
        [StructLayout(LayoutKind.Sequential)]
        struct RM_UNIQUE_PROCESS { public int dwProcessId; public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct RM_PROCESS_INFO
        {
            public RM_UNIQUE_PROCESS Process;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string strAppName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string strServiceShortName;
            public int ApplicationType;
            public uint AppStatus;
            public uint TSSessionId;
            [MarshalAs(UnmanagedType.Bool)] public bool bRestartable;
        }

        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        static extern int RmStartSession(out uint handle, int flags, StringBuilder key);
        [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
        static extern int RmRegisterResources(uint handle, uint nFiles, string[] files, uint nApps, RM_UNIQUE_PROCESS[] apps, uint nServices, string[] services);
        [DllImport("rstrtmgr.dll")]
        static extern int RmGetList(uint handle, out uint needed, ref uint count, [In, Out] RM_PROCESS_INFO[] info, out uint reasons);
        [DllImport("rstrtmgr.dll")]
        static extern int RmEndSession(uint handle);

        const int MaxFiles = 3000;

        /// <summary>Кто держит файл или файлы папки. Возвращает строки (процесс, PID, тип, служба, путь) и текст ошибки в err.</summary>
        public static List<PcRow> Find(string path, out string err, out int files)
        {
            err = "";
            files = 0;
            var res = new List<PcRow>();
            var list = new List<string>();
            try
            {
                if (Directory.Exists(path))
                {
                    foreach (string f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                    {
                        list.Add(f);
                        if (list.Count >= MaxFiles) break;
                    }
                }
                else if (File.Exists(path)) list.Add(path);
                else { err = Lang.S("Файл или папка не найдены.", "The file or folder was not found."); return res; }
            }
            catch (Exception ex)
            {
                // папка с закрытыми для чтения подпапками: берём то, что успели перечислить
                if (list.Count == 0) { err = ex.Message; return res; }
            }
            files = list.Count;
            if (list.Count == 0) return res;

            uint h;
            var key = new StringBuilder(33);
            int rc = RmStartSession(out h, 0, key);
            if (rc != 0) { err = Lang.S("Не удалось открыть сеанс Restart Manager, код ", "Could not open a Restart Manager session, code ") + rc; return res; }
            try
            {
                rc = RmRegisterResources(h, (uint)list.Count, list.ToArray(), 0, null, 0, null);
                if (rc != 0) { err = Lang.S("Не удалось проверить файлы, код ", "Could not check the files, code ") + rc; return res; }
                uint needed = 0, count = 0, reasons;
                rc = RmGetList(h, out needed, ref count, null, out reasons);
                if (rc == 0 && needed == 0) return res;
                if (rc != 234 && rc != 0) { err = Lang.S("Restart Manager вернул код ", "Restart Manager returned code ") + rc; return res; }
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    count = needed + 4;
                    var info = new RM_PROCESS_INFO[count];
                    rc = RmGetList(h, out needed, ref count, info, out reasons);
                    if (rc == 234) continue;
                    if (rc != 0) { err = Lang.S("Restart Manager вернул код ", "Restart Manager returned code ") + rc; return res; }
                    for (int i = 0; i < count; i++)
                    {
                        RM_PROCESS_INFO p = info[i];
                        var r = new PcRow();
                        r.Count = p.Process.dwProcessId;            // PID
                        r.Name = p.strAppName ?? "";
                        r.Detail = p.strServiceShortName ?? "";     // имя службы
                        r.Kind = TypeText(p.ApplicationType);
                        r.Level = p.ApplicationType;
                        try
                        {
                            using (Process pr = Process.GetProcessById(p.Process.dwProcessId))
                            {
                                r.Module = pr.ProcessName + ".exe";
                                try { r.Path = pr.MainModule.FileName; } catch { }
                            }
                        }
                        catch { }
                        res.Add(r);
                    }
                    break;
                }
            }
            finally { RmEndSession(h); }
            return res;
        }

        static string TypeText(int t)
        {
            switch (t)
            {
                case 1: return Lang.S("Программа (окно)", "Application (window)");
                case 2: return Lang.S("Программа", "Application");
                case 3: return Lang.S("Служба", "Service");
                case 4: return Lang.S("Проводник", "Explorer");
                case 5: return Lang.S("Консоль", "Console");
                case 1000: return Lang.S("Фоновый процесс", "Background process");
                default: return Lang.S("Процесс", "Process");
            }
        }
    }

    /// <summary>Готовые исправления: команды Windows, которые запускаются в видимом окне консоли после подтверждения.</summary>
    public static class PcFixes
    {
        static PcRow F(string group, string title, string what, string cmd, bool admin, string note, int sev)
        {
            var r = new PcRow();
            r.Kind = group; r.Name = title; r.Detail = what; r.Path = cmd; r.Code = admin ? "admin" : ""; r.Hint = note; r.Severity = sev;
            return r;
        }

        /// <summary>Категории исправлений в порядке показа (кнопки фильтра и столбец «Группа»).</summary>
        public static string[] Groups()
        {
            return new string[]
            {
                Lang.S("Сеть", "Network"),
                Lang.S("Интернет", "Internet"),
                Lang.S("Система", "System"),
                Lang.S("Диски", "Disks"),
                Lang.S("Память", "Memory"),
                Lang.S("Окружение", "Shell"),
                Lang.S("Звук и устройства", "Sound and devices")
            };
        }

        public static List<PcRow> List()
        {
            string net = Lang.S("Сеть", "Network"), inet = Lang.S("Интернет", "Internet"), sys = Lang.S("Система", "System"),
                dsk = Lang.S("Диски", "Disks"), mem = Lang.S("Память", "Memory"), shell = Lang.S("Окружение", "Shell"),
                snd = Lang.S("Звук и устройства", "Sound and devices");
            var l = new List<PcRow>();
            l.Add(F(inet, Lang.S("Сбросить кэш DNS", "Flush the DNS cache"),
                Lang.S("Очищает сохранённые ответы DNS. Помогает, когда сайт не открывается после смены адреса или DNS.", "Clears saved DNS answers. Helps when a site does not open after an address or DNS change."),
                "ipconfig /flushdns", true, Lang.S("Безопасно, перезагрузка не нужна.", "Safe, no restart needed."), 0));
            l.Add(F(net, Lang.S("Обновить IP-адрес", "Renew the IP address"),
                Lang.S("Отдаёт и заново получает адрес от роутера. Сеть пропадёт на несколько секунд.", "Releases and re-requests the address from the router. The network drops for a few seconds."),
                "ipconfig /release & ipconfig /renew", true, Lang.S("Соединения на секунды оборвутся.", "Connections drop for a few seconds."), 1));
            l.Add(F(net, Lang.S("Сбросить Winsock", "Reset Winsock"),
                Lang.S("Возвращает сетевой каталог Windows к исходному. Помогает при «сеть есть, а программы не подключаются», после удаления VPN или антивируса.", "Returns the Windows network catalog to default. Helps when the network is up but programs cannot connect, after removing a VPN or antivirus."),
                "netsh winsock reset", true, Lang.S("Нужна перезагрузка. Пользовательские сетевые надстройки (некоторые VPN) придётся поставить заново.", "A restart is needed. Custom network layers (some VPNs) must be reinstalled."), 1));
            l.Add(F(net, Lang.S("Сбросить стек TCP/IP", "Reset the TCP/IP stack"),
                Lang.S("Сбрасывает настройки TCP/IP до заводских.", "Resets TCP/IP settings to defaults."),
                "netsh int ip reset", true, Lang.S("Нужна перезагрузка. Статические IP-адреса придётся ввести заново.", "A restart is needed. Static IP addresses must be entered again."), 1));
            l.Add(F(net, Lang.S("Сбросить кэш ARP", "Clear the ARP cache"),
                Lang.S("Удаляет сохранённые соответствия IP-адресов и MAC-адресов в локальной сети. Помогает, когда после смены оборудования или адреса компьютер «видит» старый роутер, принтер или другой компьютер.", "Deletes saved IP-to-MAC mappings on the local network. Helps when the PC still sees an old router, printer or another computer after hardware or address changes."),
                "netsh interface ip delete arpcache", true, Lang.S("Безопасно, перезагрузка не нужна. Кэш заполнится заново сам.", "Safe, no restart needed. The cache refills by itself."), 0));
            l.Add(F(inet, Lang.S("Сбросить прокси WinHTTP", "Reset the WinHTTP proxy"),
                Lang.S("Убирает системный прокси, через который программы Windows выходят в интернет. Помогает, когда после удаления VPN или антивируса интернет есть, а программы не подключаются.", "Removes the system proxy that Windows programs use to reach the internet. Helps when the internet works but programs cannot connect after a VPN or antivirus was removed."),
                "netsh winhttp reset proxy", true, Lang.S("Браузер не меняется — у него свой прокси. Корпоративный прокси придётся ввести заново.", "The browser is unchanged — it has its own proxy. A corporate proxy must be entered again."), 1));
            l.Add(F(net, Lang.S("Перезапустить сетевой адаптер", "Restart the network adapter"),
                Lang.S("Кратко отключает и снова включает активные сетевые адаптеры (Ethernet, Wi-Fi). Помогает, когда интернет пропал после сна, VPN или смены настроек и не возвращается.", "Briefly disables and re-enables the active network adapters (Ethernet, Wi-Fi). Helps when the internet is gone after sleep, a VPN or a settings change and does not come back."),
                "powershell -NoProfile -Command \"$a = Get-NetAdapter -Physical; foreach ($x in $a) { if ($x.Status -eq 'Up') { Restart-NetAdapter -Name $x.Name -Confirm:$false } }\"", true, Lang.S("Сеть пропадёт на 5–10 секунд, соединения оборвутся. Нужны права администратора.", "The network drops for 5–10 seconds, connections break. Administrator rights are needed."), 1));
            l.Add(F(inet, Lang.S("Сбросить прокси браузеров", "Reset the browser proxy"),
                Lang.S("Выключает системный прокси и удаляет адрес прокси-сервера и PAC-файла для браузеров и приложений (настройки пользователя). Помогает, когда после удаления VPN или антивируса браузер пишет «прокси-сервер не отвечает».", "Turns off the system proxy and removes the proxy server and PAC address used by browsers and apps (per-user settings). Helps when the browser says the proxy server is not responding after a VPN or antivirus was removed."),
                "powershell -NoProfile -Command \"$k='HKCU:\\Software\\Microsoft\\Windows\\CurrentVersion\\Internet Settings'; Set-ItemProperty -Path $k -Name ProxyEnable -Value 0 -Type DWord; Remove-ItemProperty -Path $k -Name ProxyServer -ErrorAction SilentlyContinue; Remove-ItemProperty -Path $k -Name AutoConfigURL -ErrorAction SilentlyContinue\"", false, Lang.S("Безопасно. Браузер нужно перезапустить. Если прокси настраивал администратор сети, его придётся включить заново.", "Safe. Restart the browser. If the proxy was set by a network administrator, it must be enabled again."), 0));
            l.Add(F(inet, Lang.S("Сбросить DNS к автоматическому", "Reset DNS to automatic"),
                Lang.S("Возвращает всем сетевым адаптерам автоматическое получение DNS-серверов от роутера или DHCP. Помогает, когда после VPN или смены сети пропал интернет, а сайты не открываются по имени.", "Returns all network adapters to automatic DNS servers from the router or DHCP. Helps when the internet is gone after a VPN or network change and sites do not open by name."),
                "powershell -NoProfile -Command \"Get-NetAdapter -Physical | ForEach-Object { Set-DnsClientServerAddress -InterfaceIndex $_.ifIndex -ResetServerAddresses -ErrorAction SilentlyContinue }\"", true, Lang.S("Безопасно. Вручную заданные DNS-серверы (например, 1.1.1.1) придётся ввести снова.", "Safe. Manually set DNS servers (for example 1.1.1.1) must be entered again."), 1));
            l.Add(F(inet, Lang.S("Перезапустить DNS-клиент", "Restart the DNS Client"),
                Lang.S("Перезапускает службу DNS-клиента. Помогает, если сброс кэша DNS не помог и сайты по-прежнему не находятся или открываются по старому адресу.", "Restarts the DNS Client service. Helps when flushing the DNS cache did not help and sites are still not found or open at an old address."),
                "net stop dnscache & net start dnscache", true, Lang.S("Безопасно, занимает пару секунд; сеть не прерывается.", "Safe, takes a couple of seconds; the network stays up."), 0));
            l.Add(F(net, Lang.S("Сбросить брандмауэр Windows", "Reset Windows Firewall"),
                Lang.S("Возвращает брандмауэр Windows к стандартным настройкам и удаляет все добавленные правила. Помогает, когда брандмауэр блокирует программы или его настройки сбиты.", "Restores Windows Firewall to defaults and deletes all custom rules. Helps when the firewall blocks programs or its settings are broken."),
                "netsh advfirewall reset", true, Lang.S("Все правила брандмауэра будут удалены, в том числе блокировки программ из вкладки «Сеть → Блокировки»; брандмауэр включится со стандартными настройками. После этого проверьте «Блокировки» и при необходимости создайте их заново.", "All firewall rules are deleted, including program blocks from the Network → Blocks tab; the firewall is enabled with default settings. Check Blocks afterwards and recreate them if needed."), 1));
            l.Add(F(sys, Lang.S("Проверить системные файлы (sfc)", "Check system files (sfc)"),
                Lang.S("Сверяет защищённые файлы Windows с эталоном и восстанавливает повреждённые.", "Compares protected Windows files with the reference and repairs damaged ones."),
                "sfc /scannow", true, Lang.S("Занимает 5–15 минут. Окно закрывать нельзя.", "Takes 5–15 minutes. Do not close the window."), 0));
            l.Add(F(sys, Lang.S("Восстановить образ Windows (DISM)", "Repair the Windows image (DISM)"),
                Lang.S("Чинит хранилище компонентов Windows, из которого sfc берёт эталон. Запускайте, если sfc не справился.", "Repairs the Windows component store that sfc takes its reference from. Run it if sfc could not fix problems."),
                "DISM /Online /Cleanup-Image /RestoreHealth", true, Lang.S("Занимает 10–30 минут, нужен интернет. Окно закрывать нельзя.", "Takes 10–30 minutes, needs the internet. Do not close the window."), 0));
            l.Add(F(sys, Lang.S("Синхронизировать время", "Sync the clock"),
                Lang.S("Запускает службу времени и сверяет часы с сервером времени Windows. Лечит ошибки сертификатов и HTTPS, когда «часы отстают» или после долгого простоя без питания.", "Starts the time service and compares the clock with a Windows time server. Fixes certificate and HTTPS errors when the clock is behind or after a long time without power."),
                "net start w32time & w32tm /resync", true, Lang.S("Безопасно. Если службу времени отключили вручную, команда не сработает — её нужно включить в «Службах».", "Safe. If the time service was disabled manually, the command fails — enable it in “Services”."), 0));
            l.Add(F(sys, Lang.S("Сбросить Центр обновления", "Reset Windows Update"),
                Lang.S("Останавливает службы обновления и переименовывает папку с загруженными обновлениями — Windows скачивает их заново. Помогает, когда обновления висят или заканчиваются ошибкой.", "Stops the update services and renames the folder with downloaded updates — Windows downloads them again. Helps when updates hang or fail with an error."),
                "net stop wuauserv & net stop bits & rd /s /q %systemroot%\\SoftwareDistribution.old & ren %systemroot%\\SoftwareDistribution SoftwareDistribution.old & net start bits & net start wuauserv", true, Lang.S("История обновлений и очередь загрузки пропадут, Windows скачает заново. Занимает пару минут.", "Update history and the download queue are lost; Windows downloads again. Takes a couple of minutes."), 1));
            l.Add(F(sys, Lang.S("Восстановить схемы электропитания", "Restore default power plans"),
                Lang.S("Возвращает стандартные схемы электропитания Windows. Помогает, когда схемы пропали, исказились или перестал меняться режим питания.", "Restores the default Windows power plans. Helps when plans are missing, broken or the power mode no longer changes."),
                "powercfg -restoredefaultschemes", true, Lang.S("Собственные схемы и изменения стандартных схем будут удалены; активной станет стандартная схема. Настройки сна и яркости экрана не меняются.", "Custom plans and changes to the standard plans are removed; a standard plan becomes active. Sleep and screen brightness settings are unchanged."), 1));
            l.Add(F(dsk, Lang.S("Проверить диск C: (только чтение)", "Check drive C: (read only)"),
                Lang.S("Ищет ошибки файловой системы, ничего не исправляя.", "Looks for file system errors without fixing anything."),
                "chkdsk C:", true, Lang.S("Безопасно. Чтобы исправить ошибки, используйте пункт ниже — проверка с chkdsk /f пройдёт при перезагрузке.", "Safe. To fix errors, use the item below — the chkdsk /f check runs at the next restart."), 0));
            l.Add(F(dsk, Lang.S("Исправить ошибки диска C: (chkdsk /f)", "Fix drive C: errors (chkdsk /f)"),
                Lang.S("Ищет и исправляет ошибки файловой системы. Системный диск занят, поэтому Windows предложит проверить его при следующей перезагрузке — ответьте Y.", "Finds and fixes file system errors. The system drive is busy, so Windows will offer to check it at the next restart — answer Y."),
                "chkdsk C: /f", true, Lang.S("Проверка пройдёт при перезагрузке и может занять от 10 минут до часа. Окно закрывать нельзя.", "The check runs at the next restart and may take from 10 minutes to an hour. Do not close the window."), 1));
            l.Add(F(dsk, Lang.S("Оптимизировать диск C: (TRIM)", "Optimize drive C: (TRIM)"),
                Lang.S("На твёрдотельном диске отправляет команду TRIM, на обычном — устраняет фрагментацию. Windows делает это по расписанию; ручной запуск помогает после больших удалений или если автоматическая оптимизация отключена.", "Sends the TRIM command on an SSD and defragments a hard drive. Windows does this on a schedule; running it manually helps after large deletions or if automatic optimization is off."),
                "defrag C: /O", true, Lang.S("Безопасно, но долго: от нескольких минут до часа. Окно закрывать нельзя.", "Safe but slow: from a few minutes to an hour. Do not close the window."), 0));
            l.Add(F(mem, Lang.S("Проверить оперативную память", "Check the RAM"),
                Lang.S("Открывает «Средство проверки памяти Windows»: оно перезагрузит компьютер и протестирует память.", "Opens Windows Memory Diagnostic: it restarts the computer and tests the memory."),
                "mdsched.exe", true, Lang.S("Компьютер перезагрузится по вашему выбору в окне средства.", "The computer restarts by your choice in the tool window."), 1));
            l.Add(F(mem, Lang.S("Вернуть автоматический файл подкачки", "Restore the automatic page file"),
                Lang.S("Включает автоматический размер файла подкачки. Помогает при ошибках «недостаточно памяти», сбоях программ из-за маленького или повреждённого файла подкачки.", "Enables the automatic page file size. Helps with “out of memory” errors and program crashes caused by a too small or damaged page file."),
                "powershell -NoProfile -Command \"$c=Get-CimInstance Win32_ComputerSystem; if(-not $c.AutomaticManagedPagefile){ Set-CimInstance -InputObject $c -Property @{AutomaticManagedPagefile=$true} }; 'Automatic page file: ' + (Get-CimInstance Win32_ComputerSystem).AutomaticManagedPagefile\"", true, Lang.S("Изменение вступит в силу после перезагрузки. Вручную заданный размер файла подкачки будет заменён автоматическим.", "The change takes effect after a restart. A manually set page file size is replaced by the automatic one."), 1));
            l.Add(F(dsk, Lang.S("Очистить кэш доставки обновлений", "Clear the Delivery Optimization cache"),
                Lang.S("Удаляет файлы, которые Windows хранит для раздачи обновлений другим компьютерам. После крупных обновлений может освободить несколько гигабайт.", "Deletes the files Windows keeps to share updates with other computers. After large updates it can free several gigabytes."),
                "powershell -NoProfile -Command \"Delete-DeliveryOptimizationCache -Force -ErrorAction SilentlyContinue\"", true, Lang.S("Безопасно. Уже установленные обновления не затрагиваются.", "Safe. Installed updates are not affected."), 0));
            l.Add(F(dsk, Lang.S("Очистить папку временных файлов", "Clear the Temp folder"),
                Lang.S("Удаляет временные файлы пользователя из папки %TEMP%. Помогает, когда установщики и программы падают из-за нехватки места или мусора во временной папке.", "Deletes the user's temporary files from the %TEMP% folder. Helps when installers and programs fail because of low disk space or junk in the temp folder."),
                "del /q /f /s \"%TEMP%\\*\" >nul 2>&1 & for /d %d in (\"%TEMP%\\*\") do @rd /s /q \"%d\" >nul 2>&1", false, Lang.S("Безопасно: занятые файлы пропустятся. Сохраните работу в открытых программах — они могут лишиться своих временных файлов.", "Safe: files in use are skipped. Save your work in open programs — they may lose their temporary files."), 0));
            l.Add(F(shell, Lang.S("Перезапустить Проводник", "Restart Explorer"),
                Lang.S("Закрывает и снова запускает explorer.exe: помогает, когда зависли панель задач, меню «Пуск» или значки, а также когда перестали работать копирование и вставка (буфер обмена).", "Closes and restarts explorer.exe: helps when the taskbar, Start menu or icons hang, or when copy and paste (the clipboard) stops working."),
                "taskkill /f /im explorer.exe & start explorer.exe", false, Lang.S("Окна папок закроются, панель задач мигнёт. Буфер обмена обычно снова начинает работать.", "Folder windows close, the taskbar flickers. The clipboard usually starts working again."), 1));
            l.Add(F(shell, Lang.S("Перезапустить службу печати", "Restart the Print Spooler"),
                Lang.S("Останавливает службу печати, чистит застрявшую очередь и запускает снова.", "Stops the Print Spooler, clears the stuck queue and starts it again."),
                "net stop spooler & del /q /f %systemroot%\\System32\\spool\\PRINTERS\\* & net start spooler", true, Lang.S("Очередь печати будет очищена: задания придётся отправить заново.", "The print queue is cleared: jobs must be sent again."), 1));
            l.Add(F(shell, Lang.S("Перестроить кэш значков и миниатюр", "Rebuild icon and thumbnail caches"),
                Lang.S("Удаляет кэши значков и миниатюр и перезапускает Проводник: лечит «белые» и неверные значки, битые превью картинок и видео.", "Deletes the icon and thumbnail caches and restarts Explorer: fixes blank and wrong icons, broken previews of pictures and videos."),
                "taskkill /f /im explorer.exe & del /a /f /q \"%localappdata%\\IconCache.db\" & del /a /f /q \"%localappdata%\\Microsoft\\Windows\\Explorer\\iconcache*\" & del /a /f /q \"%localappdata%\\Microsoft\\Windows\\Explorer\\thumbcache_*.db\" & start explorer.exe", false, Lang.S("Окна папок закроются.", "Folder windows close."), 1));
            l.Add(F(shell, Lang.S("Очистить кэш Microsoft Store", "Clear the Microsoft Store cache"),
                Lang.S("Сбрасывает кэш Магазина Windows. Помогает, когда Магазин или приложения из него не открываются, зависают при загрузке или выдают ошибку.", "Resets the Windows Store cache. Helps when the Store or its apps do not open, hang on loading or show an error."),
                "wsreset.exe", false, Lang.S("Безопасно. После очистки Магазин откроется сам; установленные приложения не затрагиваются.", "Safe. The Store opens by itself after the reset; installed apps are not affected."), 0));
            l.Add(F(shell, Lang.S("Перестроить кэш шрифтов", "Rebuild the font cache"),
                Lang.S("Останавливает службу кэша шрифтов, удаляет кэш и запускает службу снова. Лечит «кривые», пропавшие или чужие шрифты в программах.", "Stops the font cache service, deletes the cache and starts the service again. Fixes garbled, missing or wrong fonts in programs."),
                "net stop FontCache & del /f /q \"%WinDir%\\ServiceProfiles\\LocalService\\AppData\\Local\\FontCache\\*\" & net start FontCache", true, Lang.S("Открытые программы могут показать шрифты неправильно до перезапуска. Занятые файлы кэша удалятся после перезагрузки.", "Open programs may show wrong fonts until restarted. Locked cache files are removed after a restart."), 1));
            l.Add(F(shell, Lang.S("Перезапустить поиск Windows", "Restart Windows Search"),
                Lang.S("Перезапускает службу поиска, которая обслуживает поиск в «Пуске», Проводнике и почте. Помогает, когда поиск ничего не находит или зависает.", "Restarts the search service behind Start, File Explorer and Mail search. Helps when search finds nothing or hangs."),
                "net stop wsearch & net start wsearch", true, Lang.S("Поиск будет недоступен несколько секунд, построенный индекс сохраняется.", "Search is unavailable for a few seconds; the existing index is kept."), 0));
            l.Add(F(shell, Lang.S("Перезапустить меню «Пуск» и поиск", "Restart the Start menu and search"),
                Lang.S("Перезапускает процессы меню «Пуск» и поиска. Помогает, когда «Пуск» или поиск не открываются, а перезапускать Проводник не хочется.", "Restarts the Start menu and search processes. Helps when Start or search do not open and you do not want to restart Explorer."),
                "taskkill /f /im StartMenuExperienceHost.exe >nul 2>&1 & taskkill /f /im SearchHost.exe >nul 2>&1 & taskkill /f /im SearchApp.exe >nul 2>&1", false, Lang.S("Безопасно: процессы перезапустятся сами через пару секунд; окна программ не закроются.", "Safe: the processes restart by themselves in a couple of seconds; program windows stay open."), 0));
            l.Add(F(snd, Lang.S("Перезапустить звук", "Restart the audio"),
                Lang.S("Перезапускает службы звука Windows (Windows Audio и построитель конечных точек). Помогает, когда после сна или обновления пропал звук, не видны колонки или наушники.", "Restarts the Windows audio services (Windows Audio and the Audio Endpoint Builder). Helps when sound disappears, or speakers and headphones are missing after sleep or an update."),
                "net stop audiosrv & net stop AudioEndpointBuilder & net start AudioEndpointBuilder & net start audiosrv", true, Lang.S("Звук пропадёт на секунду; открытые плееры могут потребовать перезапуска.", "Sound drops for a second; open players may need a restart."), 1));
            l.Add(F(snd, Lang.S("Перезапустить Bluetooth", "Restart Bluetooth"),
                Lang.S("Перезапускает службу поддержки Bluetooth. Помогает, когда пропали Bluetooth-наушники, мышь или адаптер перестал находить устройства.", "Restarts the Bluetooth support service. Helps when Bluetooth headphones or a mouse disappear or the adapter stops finding devices."),
                "net stop bthserv & net start bthserv", true, Lang.S("Bluetooth пропадёт на пару секунд; подключённые устройства переподключатся сами.", "Bluetooth drops for a couple of seconds; connected devices reconnect by themselves."), 1));
            l.Add(F(snd, Lang.S("Найти изменения оборудования", "Scan for hardware changes"),
                Lang.S("Просит Windows заново найти подключённые и изменённые устройства. Помогает, когда после подключения новое устройство не появилось в Диспетчере устройств.", "Asks Windows to scan for connected and changed devices again. Helps when a newly connected device does not appear in Device Manager."),
                "pnputil /scan-devices", true, Lang.S("Безопасно. Нужна Windows 10 версии 2004 или новее.", "Safe. Requires Windows 10 version 2004 or newer."), 0));
            string[] order = Groups();
            l.Sort(delegate(PcRow a, PcRow b)
            {
                int ga = Array.IndexOf(order, a.Kind), gb = Array.IndexOf(order, b.Kind);
                return ga != gb ? ga.CompareTo(gb) : a.Count.CompareTo(b.Count);
            });
            for (int i = 0; i < l.Count; i++) l[i].Count = i;
            return l;
        }

        /// <summary>Запустить команду в видимом окне консоли; окно остаётся открытым до нажатия клавиши. Возвращает текст ошибки или "".</summary>
        public static string Run(PcRow fix)
        {
            try
            {
                string args = "/c \"title SysWidget: " + fix.Name.Replace("\"", "") + " & " + fix.Path + " & echo. & echo " + Lang.S("Готово. Нажмите любую клавишу, чтобы закрыть окно.", "Done. Press any key to close this window.") + " & pause >nul\"";
                var psi = new ProcessStartInfo("cmd.exe", args);
                psi.UseShellExecute = true;
                Process.Start(psi);
                return "";
            }
            catch (Exception ex) { return ex.Message; }
        }
    }
}
