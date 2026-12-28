// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Management;
using System.Net.NetworkInformation;
using System.Text;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SysWidget
{
    /// <summary>
    /// Паспорт компьютера (железо, система, диски, сеть) и проверка безопасности (светофор по каждому пункту).
    /// Источники: WMI, реестр, таблица сокетов. Ничего не меняет в системе. Вызывать из фонового потока: WMI занимает 1–4 секунды.
    /// </summary>
    public static class PcInfo
    {
        // ------------------------------------------------------------ помощники

        static List<ManagementBaseObject> Wmi(string scope, string query)
        {
            var res = new List<ManagementBaseObject>();
            try
            {
                using (var s = new ManagementObjectSearcher(scope, query))
                using (var found = s.Get())
                    foreach (ManagementBaseObject o in found) res.Add(o);
            }
            catch { }
            return res;
        }

        static string Str(ManagementBaseObject o, string prop)
        {
            try { object v = o[prop]; return v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture).Trim(); }
            catch { return ""; }
        }

        static double Num(ManagementBaseObject o, string prop)
        {
            double d;
            return double.TryParse(Str(o, prop), NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : 0;
        }

        static object RegVal(string key, string name)
        {
            try
            {
                using (RegistryKey b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = b.OpenSubKey(key))
                    return k == null ? null : k.GetValue(name);
            }
            catch { return null; }
        }

        static bool RegKeyExists(string key)
        {
            try
            {
                using (RegistryKey b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = b.OpenSubKey(key)) return k != null;
            }
            catch { return false; }
        }

        static object RegValCu(string key, string name)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(key))
                    return k == null ? null : k.GetValue(name);
            }
            catch { return null; }
        }

        /// <summary>Активные (не закомментированные) строки файла hosts, пробелы схлопнуты.</summary>
        public static List<string> HostsActive(string text)
        {
            var res = new List<string>();
            if (string.IsNullOrEmpty(text)) return res;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw;
                int hash = line.IndexOf('#');
                if (hash >= 0) line = line.Substring(0, hash);
                string[] parts = line.Split(new char[] { ' ', '\t', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) continue;
                res.Add(string.Join(" ", parts));
            }
            return res;
        }

        static long RegInt(string key, string name, long def)
        {
            object v = RegVal(key, name);
            if (v == null) return def;
            try { return Convert.ToInt64(v, CultureInfo.InvariantCulture); } catch { return def; }
        }

        static string WmiDate(string s)
        {
            try { return ManagementDateTimeConverter.ToDateTime(s).ToString("dd.MM.yyyy", CultureInfo.CurrentCulture); } catch { return ""; }
        }

        [DllImport("netapi32.dll")]
        static extern int NetUserEnum([MarshalAs(UnmanagedType.LPWStr)] string server, int level, int filter, out IntPtr buf, int prefMax, out int read, out int total, ref int resume);
        [DllImport("netapi32.dll")]
        static extern int NetApiBufferFree(IntPtr buf);

        /// <summary>Краткая защита для чек-листа «Состояние ПК»: брандмауэр и антивирус одной строкой.</summary>
        public static int ProtectionBrief(out string detail)
        {
            var parts = new List<string>();
            int sev = 0;
            string fw = "SYSTEM\\CurrentControlSet\\Services\\SharedAccess\\Parameters\\FirewallPolicy\\";
            string[] prof = { "DomainProfile", "StandardProfile", "PublicProfile" };
            int offProf = 0; bool known = false;
            for (int i = 0; i < 3; i++)
            {
                long v = RegInt(fw + prof[i], "EnableFirewall", -1);
                if (v >= 0) known = true;
                if (v == 0) offProf++;
            }
            if (!known) parts.Add(Lang.S("брандмауэр: не удалось прочитать", "firewall: could not read"));
            else if (offProf == 0) parts.Add(Lang.S("брандмауэр включён", "firewall on"));
            else { parts.Add(Lang.S("брандмауэр выключен", "firewall off")); sev = Math.Max(sev, offProf >= 2 ? 2 : 1); }

            var av = Wmi("root\\SecurityCenter2", "SELECT displayName,productState FROM AntiVirusProduct");
            if (av.Count == 0) parts.Add(Lang.S("антивирус: не сообщён", "antivirus: not reported"));
            else
            {
                bool anyOn = false, outdated = false;
                var names = new List<string>();
                foreach (ManagementBaseObject o in av)
                {
                    long st = (long)Num(o, "productState");
                    bool on = ((st >> 12) & 0xF) == 1;
                    bool old = ((st >> 4) & 0xF) != 0;
                    if (on) { anyOn = true; if (old) outdated = true; }
                    names.Add(Str(o, "displayName") + (on ? "" : Lang.S(" (выкл.)", " (off)")));
                }
                parts.Add(string.Join(", ", names.ToArray()) + (outdated ? Lang.S(" (базы устарели)", " (definitions outdated)") : ""));
                if (!anyOn) sev = 2; else if (outdated) sev = Math.Max(sev, 1);
            }
            detail = string.Join(" · ", parts.ToArray());
            return sev;
        }

        /// <summary>Ожидает ли система перезагрузки (обновления, обслуживание компонентов, переименование файлов).</summary>
        public static bool PendingReboot()
        {
            if (RegKeyExists("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\WindowsUpdate\\Auto Update\\RebootRequired")) return true;
            if (RegKeyExists("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Component Based Servicing\\RebootPending")) return true;
            if (RegKeyExists("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\WindowsUpdate\\Auto Update\\PostRebootReporting")) return true;
            object p = RegVal("SYSTEM\\CurrentControlSet\\Control\\Session Manager", "PendingFileRenameOperations");
            string[] arr = p as string[];
            if (arr != null) { foreach (string s in arr) if (!string.IsNullOrEmpty(s)) return true; }
            else if (p != null) return true;
            return false;
        }

        /// <summary>Гостевая учётная запись (RID 501) отключена? null — не удалось определить. Быстрее WMI Win32_UserAccount.</summary>
        static bool? GuestDisabled()
        {
            IntPtr buf = IntPtr.Zero;
            try
            {
                int read, total, resume = 0;
                if (NetUserEnum(null, 20, 0, out buf, -1, out read, out total, ref resume) != 0) return null;
                int size = IntPtr.Size * 3 + 8;     // USER_INFO_20: три указателя, flags, user_id
                for (int i = 0; i < read; i++)
                {
                    IntPtr p = new IntPtr(buf.ToInt64() + (long)i * size);
                    uint flags = (uint)Marshal.ReadInt32(p, IntPtr.Size * 3);
                    uint rid = (uint)Marshal.ReadInt32(p, IntPtr.Size * 3 + 4);
                    if (rid == 501) return (flags & 2) != 0;
                }
                return null;
            }
            catch { return null; }
            finally { if (buf != IntPtr.Zero) NetApiBufferFree(buf); }
        }

        // ------------------------------------------------------------ паспорт

        static void P(List<PcRow> l, string section, string name, string value, bool priv)
        {
            if (string.IsNullOrEmpty(value)) return;
            var r = new PcRow();
            r.Kind = section; r.Name = name; r.Detail = value; r.Private = priv; r.Count = l.Count;
            l.Add(r);
        }

        public static List<PcRow> Passport()
        {
            var l = new List<PcRow>();
            string sys = Lang.S("Система", "System"), pc = Lang.S("Компьютер", "Computer"), cpu = Lang.S("Процессор", "Processor"),
                   mem = Lang.S("Память", "Memory"), vid = Lang.S("Видео", "Video"), dsk = Lang.S("Диски", "Disks"),
                   net = Lang.S("Сеть", "Network"), dev = Lang.S("Устройства", "Devices");

            P(l, sys, Lang.S("Имя компьютера", "Computer name"), Environment.MachineName, true);
            P(l, sys, Lang.S("Пользователь", "User"), Environment.UserName, true);
            foreach (ManagementBaseObject o in Wmi("root\\CIMV2", "SELECT Caption,Version,BuildNumber,OSArchitecture,InstallDate,LastBootUpTime FROM Win32_OperatingSystem"))
            {
                P(l, sys, Lang.S("Windows", "Windows"), Str(o, "Caption") + ", " + Str(o, "OSArchitecture"), false);
                string disp = Convert.ToString(RegVal("SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion", "DisplayVersion"), CultureInfo.InvariantCulture);
                string ubr = Convert.ToString(RegVal("SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion", "UBR"), CultureInfo.InvariantCulture);
                P(l, sys, Lang.S("Версия", "Version"), (disp ?? "") + " (" + Lang.S("сборка ", "build ") + Str(o, "BuildNumber") + (string.IsNullOrEmpty(ubr) ? "" : "." + ubr) + ")", false);
                P(l, sys, Lang.S("Установлена", "Installed"), WmiDate(Str(o, "InstallDate")), false);
                try
                {
                    DateTime boot = ManagementDateTimeConverter.ToDateTime(Str(o, "LastBootUpTime"));
                    TimeSpan up = DateTime.Now - boot;
                    P(l, sys, Lang.S("Последняя загрузка", "Last boot"), boot.ToString("dd.MM.yyyy HH:mm") + Lang.S(" (работает ", " (up ") + (int)up.TotalDays + Lang.S(" дн. ", " d ") + up.Hours + Lang.S(" ч)", " h)"), false);
                }
                catch { }
            }
            P(l, sys, Lang.S("Режим загрузки", "Boot mode"), RegKeyExists("SYSTEM\\CurrentControlSet\\Control\\SecureBoot\\State") ? "UEFI" : "Legacy BIOS", false);
            long fast = RegInt("SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Power", "HiberbootEnabled", -1);
            if (fast >= 0) P(l, sys, Lang.S("Быстрый запуск", "Fast startup"), fast == 1 ? Lang.S("включён (выключение — не полное; для чистой загрузки используйте «Перезагрузка»)", "on (shutdown is not a full one; use “Restart” for a clean boot)") : Lang.S("выключен", "off"), false);

            foreach (ManagementBaseObject o in Wmi("root\\CIMV2", "SELECT Manufacturer,Model FROM Win32_ComputerSystem"))
                P(l, pc, Lang.S("Модель", "Model"), (Str(o, "Manufacturer") + " " + Str(o, "Model")).Trim(), false);
            foreach (ManagementBaseObject o in Wmi("root\\CIMV2", "SELECT Manufacturer,Product FROM Win32_BaseBoard"))
                P(l, pc, Lang.S("Системная плата", "Motherboard"), (Str(o, "Manufacturer") + " " + Str(o, "Product")).Trim(), false);
            foreach (ManagementBaseObject o in Wmi("root\\CIMV2", "SELECT SMBIOSBIOSVersion,Manufacturer,ReleaseDate,SerialNumber FROM Win32_BIOS"))
            {
                P(l, pc, "BIOS", (Str(o, "Manufacturer") + " " + Str(o, "SMBIOSBIOSVersion") + " " + WmiDate(Str(o, "ReleaseDate"))).Trim(), false);
                string sn = Str(o, "SerialNumber");
                if (sn.Length > 0 && sn.ToLowerInvariant().IndexOf("default") < 0 && sn.ToLowerInvariant().IndexOf("o.e.m") < 0) P(l, pc, Lang.S("Серийный номер", "Serial number"), sn, true);
            }
            foreach (ManagementBaseObject o in Wmi("root\\CIMV2", "SELECT Name,NumberOfCores,NumberOfLogicalProcessors,MaxClockSpeed FROM Win32_Processor"))
                P(l, cpu, Lang.S("Модель", "Model"), Regex1(Str(o, "Name")) + ", " + Str(o, "NumberOfCores") + Lang.S(" ядер, ", " cores, ") + Str(o, "NumberOfLogicalProcessors") + Lang.S(" потоков, ", " threads, ") + (Num(o, "MaxClockSpeed") / 1000.0).ToString("0.0#", CultureInfo.CurrentCulture) + " GHz", false);

            double total = 0;
            foreach (ManagementBaseObject o in Wmi("root\\CIMV2", "SELECT TotalPhysicalMemory FROM Win32_ComputerSystem")) total = Num(o, "TotalPhysicalMemory");
            if (total > 0) P(l, mem, Lang.S("Всего", "Total"), Utils.Gb(total), false);
            int slots = 0;
            foreach (ManagementBaseObject o in Wmi("root\\CIMV2", "SELECT MemoryDevices FROM Win32_PhysicalMemoryArray")) slots += (int)Num(o, "MemoryDevices");
            var mods = Wmi("root\\CIMV2", "SELECT Capacity,Speed,ConfiguredClockSpeed,Manufacturer,DeviceLocator,SMBIOSMemoryType FROM Win32_PhysicalMemory");
            if (mods.Count > 0) P(l, mem, Lang.S("Слоты", "Slots"), Lang.S("занято ", "used ") + mods.Count + (slots > 0 ? Lang.S(" из ", " of ") + slots : ""), false);
            foreach (ManagementBaseObject o in mods)
            {
                double sp = Num(o, "ConfiguredClockSpeed"); if (sp <= 0) sp = Num(o, "Speed");
                string type = Num(o, "SMBIOSMemoryType") == 26 ? "DDR4" : Num(o, "SMBIOSMemoryType") == 34 ? "DDR5" : Num(o, "SMBIOSMemoryType") == 24 ? "DDR3" : "";
                P(l, mem, Str(o, "DeviceLocator"), Utils.Gb(Num(o, "Capacity")) + (type.Length > 0 ? ", " + type : "") + (sp > 0 ? ", " + sp + " MHz" : "") + (Str(o, "Manufacturer").Length > 0 && Str(o, "Manufacturer") != "Unknown" ? ", " + Str(o, "Manufacturer") : ""), false);
            }

            foreach (ManagementBaseObject o in Wmi("root\\CIMV2", "SELECT Name,DriverVersion,DriverDate FROM Win32_VideoController"))
                P(l, vid, Str(o, "Name"), Lang.S("драйвер ", "driver ") + Str(o, "DriverVersion") + (WmiDate(Str(o, "DriverDate")).Length > 0 ? " (" + WmiDate(Str(o, "DriverDate")) + ")" : ""), false);

            foreach (ManagementBaseObject o in Wmi("root\\CIMV2", "SELECT Model,Size,InterfaceType,Status,SerialNumber,MediaType FROM Win32_DiskDrive"))
            {
                string st = Str(o, "Status");
                P(l, dsk, Str(o, "Model"), Utils.Gb(Num(o, "Size")) + ", " + Str(o, "InterfaceType") + Lang.S(", состояние: ", ", status: ") + (st == "OK" ? "OK" : st.Length > 0 ? st : "?"), false);
            }
            foreach (ManagementBaseObject o in Wmi("root\\CIMV2", "SELECT DeviceID,FileSystem,Size,FreeSpace FROM Win32_LogicalDisk WHERE DriveType=3"))
            {
                double size = Num(o, "Size"), free = Num(o, "FreeSpace");
                P(l, dsk, Str(o, "DeviceID"), Str(o, "FileSystem") + ", " + Utils.Gb(size) + Lang.S(", свободно ", ", free ") + Utils.Gb(free) + " (" + (size > 0 ? (free * 100 / size).ToString("0") : "?") + "%)", false);
            }

            try
            {
                foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback || n.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    string ip = "";
                    foreach (UnicastIPAddressInformation u in n.GetIPProperties().UnicastAddresses)
                        if (u.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork) { ip = u.Address.ToString(); break; }
                    string mac = n.GetPhysicalAddress().ToString();
                    if (mac.Length == 12) mac = string.Join(":", new string[] { mac.Substring(0, 2), mac.Substring(2, 2), mac.Substring(4, 2), mac.Substring(6, 2), mac.Substring(8, 2), mac.Substring(10, 2) });
                    P(l, net, n.Name, n.Description + (ip.Length > 0 ? ", IP " + ip : "") + (mac.Length > 0 ? ", MAC " + mac : ""), true);
                }
            }
            catch { }

            int bad = 0;
            foreach (ManagementBaseObject o in Wmi("root\\CIMV2", "SELECT Name,ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0"))
            {
                bad++;
                if (bad <= 12) P(l, dev, Lang.S("Устройство с ошибкой", "Device with an error"), Str(o, "Name") + Lang.S(" (код ", " (code ") + Str(o, "ConfigManagerErrorCode") + ")", false);
            }
            if (bad == 0) P(l, dev, Lang.S("Устройства с ошибками", "Devices with errors"), Lang.S("нет", "none"), false);
            foreach (ManagementBaseObject o in Wmi("root\\CIMV2", "SELECT EstimatedChargeRemaining,BatteryStatus FROM Win32_Battery"))
                P(l, dev, Lang.S("Батарея", "Battery"), Str(o, "EstimatedChargeRemaining") + "%", false);
            return l;
        }

        static string Regex1(string s) { return System.Text.RegularExpressions.Regex.Replace(s ?? "", "\\s+", " ").Trim(); }

        // ------------------------------------------------------------ безопасность

        static void S(List<PcRow> l, int sev, string check, string detail, string hint)
        {
            var r = new PcRow();
            r.Severity = sev;
            r.Kind = sev == 0 ? Lang.S("ОК", "OK") : sev == 1 ? Lang.S("Внимание", "Attention") : sev == 2 ? Lang.S("Опасно", "Danger") : Lang.S("Не проверено", "Not checked");
            r.Name = check; r.Detail = detail; r.Hint = hint; r.Count = l.Count;
            l.Add(r);
        }

        public static List<PcRow> Security()
        {
            var l = new List<PcRow>();

            // брандмауэр
            string fw = "SYSTEM\\CurrentControlSet\\Services\\SharedAccess\\Parameters\\FirewallPolicy\\";
            string[] prof = { "DomainProfile", "StandardProfile", "PublicProfile" };
            string[] pname = { Lang.S("доменный", "domain"), Lang.S("частный", "private"), Lang.S("общий", "public") };
            var off = new List<string>();
            bool known = false;
            for (int i = 0; i < 3; i++)
            {
                long v = RegInt(fw + prof[i], "EnableFirewall", -1);
                if (v >= 0) known = true;
                if (v == 0) off.Add(pname[i]);
            }
            if (!known) S(l, 3, Lang.S("Брандмауэр Windows", "Windows Firewall"), Lang.S("настройки не прочитаны", "settings could not be read"), "");
            else if (off.Count == 0) S(l, 0, Lang.S("Брандмауэр Windows", "Windows Firewall"), Lang.S("включён во всех профилях", "on in all profiles"), "");
            else S(l, off.Count >= 2 ? 2 : 1, Lang.S("Брандмауэр Windows", "Windows Firewall"), Lang.S("выключен в профилях: ", "off in profiles: ") + string.Join(", ", off.ToArray()),
                Lang.S("Включите брандмауэр: Параметры → Конфиденциальность и защита → Безопасность Windows → Брандмауэр.", "Turn the firewall on: Settings → Privacy & security → Windows Security → Firewall."));

            // антивирус
            var av = Wmi("root\\SecurityCenter2", "SELECT displayName,productState FROM AntiVirusProduct");
            if (av.Count == 0) S(l, 3, Lang.S("Антивирус", "Antivirus"), Lang.S("Центр безопасности не сообщил об антивирусе", "Security Center reported no antivirus"), "");
            else
            {
                bool anyOn = false; var names = new List<string>(); bool outdated = false;
                foreach (ManagementBaseObject o in av)
                {
                    long st = (long)Num(o, "productState");
                    bool on = ((st >> 12) & 0xF) == 1;
                    bool old = ((st >> 4) & 0xF) != 0;
                    if (on) { anyOn = true; if (old) outdated = true; }
                    names.Add(Str(o, "displayName") + (on ? "" : Lang.S(" (выключен)", " (off)")));
                }
                string detail = string.Join(", ", names.ToArray()) + (outdated ? Lang.S("; базы устарели", "; definitions are out of date") : "");
                S(l, !anyOn ? 2 : outdated ? 1 : 0, Lang.S("Антивирус", "Antivirus"), detail,
                    !anyOn ? Lang.S("Ни один антивирус не включён. Включите Microsoft Defender или установленный антивирус.", "No antivirus is on. Turn on Microsoft Defender or your installed antivirus.")
                    : outdated ? Lang.S("Обновите антивирусные базы.", "Update the antivirus definitions.") : "");
            }

            // обновления Windows
            bool reboot = RegKeyExists("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\WindowsUpdate\\Auto Update\\RebootRequired")
                || RegKeyExists("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Component Based Servicing\\RebootPending");
            DateTime last = DateTime.MinValue;
            foreach (ManagementBaseObject o in Wmi("root\\CIMV2", "SELECT InstalledOn FROM Win32_QuickFixEngineering"))
            {
                DateTime d;
                if (DateTime.TryParse(Str(o, "InstalledOn"), CultureInfo.InvariantCulture, DateTimeStyles.None, out d) || DateTime.TryParse(Str(o, "InstalledOn"), CultureInfo.CurrentCulture, DateTimeStyles.None, out d))
                    if (d > last) last = d;
            }
            int age = last == DateTime.MinValue ? -1 : (int)(DateTime.Now - last).TotalDays;
            S(l, age < 0 ? 3 : age > 90 ? 2 : age > 45 ? 1 : 0, Lang.S("Обновления Windows", "Windows updates"),
                age < 0 ? Lang.S("дату последнего обновления определить не удалось", "the date of the last update could not be determined")
                        : Lang.S("последнее исправление установлено ", "last fix installed ") + last.ToString("dd.MM.yyyy") + " (" + age + Lang.S(" дн. назад)", " days ago)"),
                age > 45 ? Lang.S("Установите обновления: Параметры → Центр обновления Windows.", "Install updates: Settings → Windows Update.") : "");
            S(l, reboot ? 1 : 0, Lang.S("Перезагрузка после обновлений", "Restart after updates"), reboot ? Lang.S("ожидается перезагрузка", "a restart is pending") : Lang.S("не требуется", "not required"),
                reboot ? Lang.S("Перезагрузите компьютер, чтобы обновления вступили в силу.", "Restart the computer to finish the updates.") : "");

            // UAC
            long uac = RegInt("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Policies\\System", "EnableLUA", -1);
            S(l, uac == 1 ? 0 : uac == 0 ? 2 : 3, Lang.S("Контроль учётных записей (UAC)", "User Account Control (UAC)"),
                uac == 1 ? Lang.S("включён", "on") : uac == 0 ? Lang.S("выключен", "off") : Lang.S("не удалось прочитать", "could not be read"),
                uac == 0 ? Lang.S("Включите UAC: он спрашивает подтверждение перед действиями с правами администратора.", "Turn UAC on: it asks for confirmation before actions with administrator rights.") : "");

            // Secure Boot
            long sb = RegInt("SYSTEM\\CurrentControlSet\\Control\\SecureBoot\\State", "UEFISecureBootEnabled", -1);
            S(l, sb == 1 ? 0 : sb == 0 ? 1 : 3, Lang.S("Безопасная загрузка (Secure Boot)", "Secure Boot"),
                sb == 1 ? Lang.S("включена", "on") : sb == 0 ? Lang.S("выключена", "off") : Lang.S("не поддерживается или не определена (Legacy BIOS)", "not supported or unknown (Legacy BIOS)"),
                sb == 0 ? Lang.S("Включается в настройках UEFI; защищает от загрузочных вредоносных программ.", "Enabled in the UEFI settings; protects against boot-level malware.") : "");

            // TPM и BitLocker (нужны права администратора)
            var tpm = !AdminMode.IsElevated ? new List<ManagementBaseObject>() : Wmi("root\\CIMV2\\Security\\MicrosoftTpm", "SELECT IsEnabled_InitialValue,SpecVersion FROM Win32_Tpm");
            if (tpm.Count == 0) S(l, 3, "TPM", AdminMode.IsElevated ? Lang.S("модуль TPM не найден", "no TPM found") : Lang.S("нужны права администратора", "administrator rights are needed"), "");
            else S(l, Str(tpm[0], "IsEnabled_InitialValue").ToLowerInvariant() == "true" ? 0 : 1, "TPM", Lang.S("версия ", "version ") + Str(tpm[0], "SpecVersion").Split(',')[0], "");
            var bl = !AdminMode.IsElevated ? new List<ManagementBaseObject>() : Wmi("root\\CIMV2\\Security\\MicrosoftVolumeEncryption", "SELECT DriveLetter,ProtectionStatus FROM Win32_EncryptableVolume");
            if (bl.Count == 0) S(l, 3, Lang.S("Шифрование диска (BitLocker)", "Disk encryption (BitLocker)"), AdminMode.IsElevated ? Lang.S("не поддерживается в этой редакции или не настроено", "not supported in this edition or not set up") : Lang.S("нужны права администратора", "administrator rights are needed"), "");
            else
            {
                var parts = new List<string>(); bool sysOff = false;
                foreach (ManagementBaseObject o in bl)
                {
                    bool on = Str(o, "ProtectionStatus") == "1";
                    parts.Add(Str(o, "DriveLetter") + " " + (on ? Lang.S("защищён", "protected") : Lang.S("не защищён", "not protected")));
                    if (!on && Str(o, "DriveLetter").StartsWith(Environment.GetEnvironmentVariable("SystemDrive") ?? "C:", StringComparison.OrdinalIgnoreCase)) sysOff = true;
                }
                S(l, sysOff ? 1 : 0, Lang.S("Шифрование диска (BitLocker)", "Disk encryption (BitLocker)"), string.Join(", ", parts.ToArray()),
                    sysOff ? Lang.S("Системный диск не зашифрован: при краже ноутбука данные можно прочитать.", "The system drive is not encrypted: data can be read if the laptop is stolen.") : "");
            }

            // удалённый доступ
            long rdp = RegInt("SYSTEM\\CurrentControlSet\\Control\\Terminal Server", "fDenyTSConnections", -1);
            S(l, rdp == 0 ? 1 : rdp == 1 ? 0 : 3, Lang.S("Удалённый рабочий стол (RDP)", "Remote Desktop (RDP)"),
                rdp == 0 ? Lang.S("разрешён", "enabled") : rdp == 1 ? Lang.S("отключён", "disabled") : Lang.S("не удалось прочитать", "could not be read"),
                rdp == 0 ? Lang.S("Если удалённый доступ не нужен — отключите: Параметры → Система → Удалённый рабочий стол. Если нужен — используйте сложный пароль.", "If you do not need remote access, turn it off: Settings → System → Remote Desktop. If you do, use a strong password.") : "");

            // SMB1
            long smb1 = RegInt("SYSTEM\\CurrentControlSet\\Services\\LanmanServer\\Parameters", "SMB1", -1);
            S(l, smb1 == 1 ? 2 : 0, Lang.S("Устаревший протокол SMBv1", "Legacy SMBv1 protocol"),
                smb1 == 1 ? Lang.S("включён", "on") : smb1 == 0 ? Lang.S("выключен", "off") : Lang.S("не задан явно (в современных Windows выключен)", "not set explicitly (off in modern Windows)"),
                smb1 == 1 ? Lang.S("SMBv1 уязвим (через него шли WannaCry и подобные). Отключите в «Включение или отключение компонентов Windows».", "SMBv1 is vulnerable (WannaCry and alike used it). Turn it off in “Turn Windows features on or off”.") : "");

            // автоматический вход
            string auto = Convert.ToString(RegVal("SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Winlogon", "AutoAdminLogon"), CultureInfo.InvariantCulture);
            bool autoOn = auto == "1";
            bool pwd = RegVal("SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Winlogon", "DefaultPassword") != null;
            S(l, autoOn && pwd ? 2 : autoOn ? 1 : 0, Lang.S("Автоматический вход в Windows", "Automatic Windows logon"),
                autoOn ? (pwd ? Lang.S("включён, пароль хранится в реестре открытым текстом", "on, the password is stored in the registry in clear text") : Lang.S("включён (вход без ввода пароля)", "on (sign-in without a password)")) : Lang.S("выключен", "off"),
                autoOn ? Lang.S("Любой, кто включит компьютер, попадёт в вашу учётную запись.", "Anyone who turns the computer on gets into your account.") : "");

            // гостевая учётная запись
            bool? guestOff = GuestDisabled();
            if (guestOff.HasValue)
            {
                bool dis = guestOff.Value;
                S(l, dis ? 0 : 2, Lang.S("Гостевая учётная запись", "Guest account"), dis ? Lang.S("отключена", "disabled") : Lang.S("включена", "enabled"),
                    dis ? "" : Lang.S("Отключите гостевую запись: она не нужна и расширяет доступ к компьютеру.", "Disable the guest account: it is not needed and widens access to the computer."));
            }

            // открытые порты
            var risky = new List<string>(); int listen = 0;
            try
            {
                var seen = new Dictionary<int, bool>();
                foreach (NetRow r in NetTable.Read())
                {
                    if (r.Proto != "TCP" || r.State != 2) continue;
                    if (r.LocalAddr == "127.0.0.1" || r.LocalAddr == "::1") continue;
                    if (seen.ContainsKey(r.LocalPort)) continue;
                    seen[r.LocalPort] = true; listen++;
                    int p = r.LocalPort;
                    if (p == 21 || p == 23 || p == 5900 || p == 5800 || p == 69) risky.Add(p + " (" + r.Name + ")");
                }
            }
            catch { }
            S(l, risky.Count > 0 ? 1 : 0, Lang.S("Порты, слушающие снаружи", "Ports listening externally"),
                Lang.S("слушающих портов TCP: ", "listening TCP ports: ") + listen + (risky.Count > 0 ? Lang.S("; рискованные: ", "; risky: ") + string.Join(", ", risky.ToArray()) : ""),
                risky.Count > 0 ? Lang.S("Порты 21/23/5900 — FTP, Telnet и VNC без шифрования. Закройте программу, которая их слушает (вкладка «Сеть»).", "Ports 21/23/5900 are FTP, Telnet and VNC without encryption. Close the program that listens on them (“Network” tab).")
                                : Lang.S("Полный список — вкладка «Сеть».", "The full list is on the “Network” tab."));

            // файл hosts: активные (не закомментированные) записи — могут перенаправлять сайты или блокировать обновления
            try
            {
                string sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
                if (sys.Length == 0) sys = Path.Combine(Environment.GetEnvironmentVariable("SystemRoot") ?? "C:\\Windows", "System32");
                string hostsPath = Path.Combine(Path.Combine(sys, "drivers\\etc"), "hosts");
                if (!File.Exists(hostsPath)) S(l, 1, Lang.S("Файл hosts", "hosts file"), Lang.S("файл не найден", "file not found"), "");
                else
                {
                    List<string> act = HostsActive(File.ReadAllText(hostsPath));
                    if (act.Count == 0) S(l, 0, Lang.S("Файл hosts", "hosts file"), Lang.S("без изменений (только комментарии)", "unchanged (comments only)"), "");
                    else
                    {
                        var shown = new List<string>();
                        for (int i = 0; i < act.Count && i < 3; i++)
                        {
                            string e = act[i];
                            shown.Add(e.Length > 50 ? e.Substring(0, 50) + "…" : e);
                        }
                        string det = Lang.S("активных записей: ", "active entries: ") + act.Count + (act.Count > 0 ? " — " + string.Join("; ", shown.ToArray()) : "")
                            + (act.Count > 3 ? " …" : "");
                        if (det.Length > 220) det = det.Substring(0, 220) + "…";
                        S(l, 1, Lang.S("Файл hosts", "hosts file"), det,
                            Lang.S("Проверьте записи: они перенаправляют или блокируют сайты (могут отключать обновления и антивирус). Файл: ", "Check the entries: they redirect or block sites (they may disable updates and antivirus). File: ")
                            + hostsPath + Lang.S(" — открывается блокнотом от имени администратора.", " — open it in Notepad as administrator."));
                    }
                }
            }
            catch (Exception ex) { S(l, 3, Lang.S("Файл hosts", "hosts file"), Lang.S("не удалось прочитать: ", "could not read: ") + ex.Message, ""); }

            // системный прокси и сценарий настройки (PAC) текущего пользователя
            try
            {
                const string internet = "Software\\Microsoft\\Windows\\CurrentVersion\\Internet Settings";
                object pe = RegValCu(internet, "ProxyEnable");
                long proxyOn = 0;
                try { if (pe != null) proxyOn = Convert.ToInt64(pe, CultureInfo.InvariantCulture); } catch { }
                string proxy = Convert.ToString(RegValCu(internet, "ProxyServer") ?? "", CultureInfo.InvariantCulture);
                string pac = Convert.ToString(RegValCu(internet, "AutoConfigURL") ?? "", CultureInfo.InvariantCulture);
                var parts = new List<string>();
                if (proxyOn != 0 && proxy.Length > 0) parts.Add(Lang.S("прокси включён: ", "proxy is on: ") + (proxy.Length > 100 ? proxy.Substring(0, 100) + "…" : proxy));
                if (pac.Length > 0) parts.Add(Lang.S("сценарий настройки (PAC): ", "configuration script (PAC): ") + (pac.Length > 100 ? pac.Substring(0, 100) + "…" : pac));
                if (parts.Count == 0) S(l, 0, Lang.S("Системный прокси", "System proxy"), Lang.S("не используется", "not used"), "");
                else S(l, 1, Lang.S("Системный прокси", "System proxy"), string.Join("; ", parts.ToArray()),
                    Lang.S("Если прокси или PAC вы не настраивали — проверьте: Параметры → Сеть и Интернет → Прокси. Сброс системного прокси — «Действия → Исправления → Сбросить прокси WinHTTP».",
                        "If you did not set up the proxy or PAC — check: Settings → Network & Internet → Proxy. Reset the system proxy via “Actions → Fixes → Reset the WinHTTP proxy”."));
            }
            catch (Exception ex) { S(l, 3, Lang.S("Системный прокси", "System proxy"), Lang.S("не удалось прочитать: ", "could not read: ") + ex.Message, ""); }

            // DNS-серверы активных адаптеров (выдаёт роутер или заданы вручную)
            try
            {
                var dns = new List<string>();
                foreach (ManagementBaseObject o in Wmi("root\\CIMV2", "SELECT DNSServerSearchOrder FROM Win32_NetworkAdapterConfiguration WHERE IPEnabled=True"))
                {
                    string[] arr = null;
                    try { arr = o["DNSServerSearchOrder"] as string[]; } catch { }
                    if (arr == null) continue;
                    foreach (string d in arr) if (!string.IsNullOrEmpty(d) && !dns.Contains(d)) dns.Add(d);
                }
                if (dns.Count == 0) S(l, 3, Lang.S("DNS-серверы", "DNS servers"), Lang.S("не удалось определить", "could not determine"), "");
                else
                {
                    var shown = dns.GetRange(0, Math.Min(4, dns.Count));
                    S(l, 0, Lang.S("DNS-серверы", "DNS servers"), string.Join(", ", shown.ToArray()) + (dns.Count > 4 ? " …" : ""),
                        Lang.S("Если адреса незнакомы (не роутер и не ваш провайдер) — проверьте настройки DNS: Параметры → Сеть и Интернет → DNS-серверы.",
                            "If the addresses are unfamiliar (not your router or ISP) — check DNS settings: Settings → Network & Internet → DNS servers."));
                }
            }
            catch (Exception ex) { S(l, 3, Lang.S("DNS-серверы", "DNS servers"), Lang.S("не удалось определить: ", "could not determine: ") + ex.Message, ""); }

            // скрытые точки автозапуска (кроме обычного списка): IFEO, AppInit_DLLs, Winlogon, WMI-подписки, RunOnce, политики
            try
            {
                List<PcRow> hid = HiddenAutostart.Scan();
                var hidRisky = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (PcRow r in hid)
                {
                    if (HiddenAutostart.IsIgnored(r)) continue;
                    // в сводку идут только высокорисковые механизмы; RunOnce и надстройки — в подробном отчёте
                    if (r.Kind != "ifeo" && r.Kind != "appinit" && r.Kind != "winlogon" && r.Kind != "wmi" && r.Kind != "policy" && r.Kind != "shellexec") continue;
                    hidRisky.Add(r.Module + (r.Name.Length > 0 ? ": " + r.Name : ""));
                }
                if (hidRisky.Count == 0) S(l, 0, Lang.S("Скрытые точки автозапуска", "Hidden startup locations"), Lang.S("не найдено", "none found"),
                    Lang.S("Подробный список (включая надстройки Проводника) — в «Запуск → Автозагрузка → Скрытые места…».", "Detailed list (including Explorer add-ons) is in “Startup → Startup → Hidden places…”."));
                else
                {
                    var shown = new List<string>();
                    foreach (string x in hidRisky) { if (shown.Count < 3) shown.Add(x); }
                    string det = Lang.S("найдено: ", "found: ") + hidRisky.Count + " — " + string.Join("; ", shown.ToArray()) + (hidRisky.Count > 3 ? " …" : "");
                    if (det.Length > 220) det = det.Substring(0, 220) + "…";
                    S(l, 2, Lang.S("Скрытые точки автозапуска", "Hidden startup locations"), det,
                        Lang.S("Проверьте список в «Запуск → Автозагрузка → Скрытые места…»: перехват запуска, AppInit_DLLs, WMI-подписки и Policy Run часто используют вирусы. Если это не ваши отладчики и программы — разберитесь до перезагрузки.",
                            "Review the list in “Startup → Startup → Hidden places…”: launch hijacks, AppInit_DLLs, WMI subscriptions and Policy Run are often used by malware. If these are not your debuggers and programs, investigate before restarting."));
                }
            }
            catch (Exception ex) { S(l, 3, Lang.S("Скрытые точки автозапуска", "Hidden startup locations"), Lang.S("не удалось проверить: ", "could not check: ") + ex.Message, ""); }
            return l;
        }
    }
}
