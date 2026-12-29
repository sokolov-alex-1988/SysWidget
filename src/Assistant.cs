// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Management;

namespace SysWidget
{
    /// <summary>Видеоадаптер для проверки «Помощника»: имя, версия и дата драйвера.</summary>
    public sealed class AsstVideo
    {
        public string Name = "";
        public string Version = "";
        public DateTime Date;
    }

    /// <summary>Устройство PnP: имя, служба (имя драйвера), идентификатор оборудования, класс и код ошибки.</summary>
    public sealed class PnpDevice
    {
        public string Name = "";
        public string Service = "";
        public string Id = "";
        public string Class = "";
        public int Error;
    }

    /// <summary>Данные, которые «Помощник» собирает в фоне (локально, без сети).</summary>
    public sealed class AsstParts
    {
        public List<PcRow> Security = new List<PcRow>();
        public List<DrvRow> Drivers = new List<DrvRow>();
        public List<string> DeviceErrors = new List<string>();
        public List<PnpDevice> Devices = new List<PnpDevice>();
        public List<AsstVideo> Video = new List<AsstVideo>();
    }

    /// <summary>
    /// Локальный сбор данных для «Диагностика → Проверки → Помощник»: проверка безопасности (PcInfo.Security),
    /// список драйверов (DrvCollector), устройства PnP и видеодрайверы. Только чтение, сеть не используется;
    /// сведения Центра обновления и winget берутся из уже заполненного кэша Updates (в интернет их запускает только
    /// кнопка «Проверить версии в интернете…» после предупреждения).
    /// </summary>
    public static class Assistant
    {
        /// <summary>Локальный сбор в фоне: четыре источника идут параллельно (медленнее всех — проверка безопасности).</summary>
        public static AsstParts Collect()
        {
            var p = new AsstParts();
            using (var done = new System.Threading.ManualResetEvent(false))
            {
                int left = 4;
                for (int i = 0; i < 4; i++)
                {
                    int k = i;
                    var t = new System.Threading.Thread((System.Threading.ThreadStart)delegate
                    {
                        try
                        {
                            if (k == 0) CollectSecurity(p);
                            else if (k == 1) CollectDrivers(p);
                            else if (k == 2) CollectDevices(p);
                            else CollectVideo(p);
                        }
                        catch (Exception ex) { ErrorLog.Write("assistant collect", ex); }
                        if (System.Threading.Interlocked.Decrement(ref left) == 0) done.Set();
                    });
                    t.IsBackground = true;
                    t.Start();
                }
                done.WaitOne(60000);
            }
            return p;
        }

        static void CollectSecurity(AsstParts p)
        {
            try { p.Security = PcInfo.Security() ?? new List<PcRow>(); }
            catch (Exception ex) { ErrorLog.Write("assistant security", ex); }
        }

        static void CollectDrivers(AsstParts p)
        {
            try { p.Drivers = new DrvCollector().Sample() ?? new List<DrvRow>(); }
            catch (Exception ex) { ErrorLog.Write("assistant drivers", ex); }
        }

        static void CollectDevices(AsstParts p)
        {
            try
            {
                using (var q = new ManagementObjectSearcher("root\\CIMV2", "SELECT Name,Service,PNPDeviceID,ConfigManagerErrorCode,PNPClass FROM Win32_PnPEntity"))
                using (var found = q.Get())
                {
                    foreach (ManagementBaseObject o in found)
                    {
                        string id = (Convert.ToString(o["PNPDeviceID"]) ?? "").Trim();
                        int err = 0;
                        try { err = Convert.ToInt32(o["ConfigManagerErrorCode"] ?? 0, CultureInfo.InvariantCulture); } catch { }
                        if (id.Length == 0 && err == 0) continue;
                        var d = new PnpDevice();
                        d.Name = (Convert.ToString(o["Name"]) ?? "").Trim();
                        d.Service = (Convert.ToString(o["Service"]) ?? "").Trim();
                        d.Id = id;
                        d.Class = (Convert.ToString(o["PNPClass"]) ?? "").Trim();
                        d.Error = err;
                        p.Devices.Add(d);
                        if (err != 0 && p.DeviceErrors.Count < 12)
                        {
                            string name = d.Name.Length > 0 ? d.Name : "?";
                            p.DeviceErrors.Add(name + " (" + err.ToString(CultureInfo.InvariantCulture) + ")");
                        }
                    }
                }
            }
            catch (Exception ex) { ErrorLog.Write("assistant devices", ex); }
        }

        static void CollectVideo(AsstParts p)
        {
            try
            {
                using (var q = new ManagementObjectSearcher("root\\CIMV2", "SELECT Name,DriverVersion,DriverDate FROM Win32_VideoController"))
                using (var found = q.Get())
                {
                    foreach (ManagementBaseObject o in found)
                    {
                        var v = new AsstVideo();
                        v.Name = (Convert.ToString(o["Name"]) ?? "").Trim();
                        v.Version = (Convert.ToString(o["DriverVersion"]) ?? "").Trim();
                        v.Date = WmiDate(Convert.ToString(o["DriverDate"]));
                        if (v.Name.Length > 0) p.Video.Add(v);
                    }
                }
            }
            catch (Exception ex) { ErrorLog.Write("assistant video", ex); }
        }

        static bool IsHex(char c) { return (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'); }

        /// <summary>Ключ оборудования из PnP-идентификатора: «ven_10ec&amp;dev_8168» или «vid_0bda&amp;pid_8153» (нижний регистр); пусто — если не разобрать.</summary>
        public static string HwKey(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            string s = id.ToLowerInvariant().Trim();
            foreach (string pair in new string[] { "ven_", "vid_" })
            {
                int v = s.IndexOf(pair, StringComparison.Ordinal);
                if (v < 0) continue;
                string dev = pair == "ven_" ? "dev_" : "pid_";
                int p = s.IndexOf(dev, v + pair.Length, StringComparison.Ordinal);
                if (p < 0) continue;
                int pend = p + dev.Length;
                while (pend < s.Length && IsHex(s[pend])) pend++;
                if (pend > p + dev.Length) return s.Substring(v, pend - v);
            }
            return "";
        }

        /// <summary>Совпадает ли идентификатор устройства с одним из идентификаторов драйвера Windows Update (VEN/DEV или VID/PID).</summary>
        public static bool SameHardware(string pnpId, string hwIds)
        {
            if (string.IsNullOrEmpty(pnpId) || string.IsNullOrEmpty(hwIds)) return false;
            string a = HwKey(pnpId);
            if (a.Length > 0)
            {
                foreach (string tok in hwIds.Split(new char[] { ';', ',', '|' }))
                    if (HwKey(tok) == a) return true;
                return false;
            }
            // устройства без VEN/DEV (ACPI, HID и т. п.): сравниваем начало идентификатора
            string pn = pnpId.Trim().ToLowerInvariant();
            if (pn.Length < 8) return false;
            foreach (string tok in hwIds.Split(new char[] { ';', ',', '|' }))
            {
                string t = tok.Trim().ToLowerInvariant();
                if (t.Length >= 8 && (pn.StartsWith(t, StringComparison.Ordinal) || t.StartsWith(pn, StringComparison.Ordinal))) return true;
            }
            return false;
        }

        /// <summary>Устройство PnP, обслуживаемое драйвером с таким именем службы.</summary>
        public static PnpDevice ByService(AsstParts p, string service)
        {
            if (p == null || string.IsNullOrEmpty(service)) return null;
            foreach (PnpDevice d in p.Devices) if (d.Service.Length > 0 && string.Equals(d.Service, service, StringComparison.OrdinalIgnoreCase)) return d;
            return null;
        }

        /// <summary>Устройство PnP класса Display с таким именем (для сопоставления видеодрайвера с обновлением Центра обновления).</summary>
        public static PnpDevice DisplayByVideoName(AsstParts p, string name)
        {
            if (p == null || string.IsNullOrEmpty(name)) return null;
            foreach (PnpDevice d in p.Devices)
                if (d.Class == "Display" && d.Id.Length > 0 && string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)) return d;
            return null;
        }

        /// <summary>Необязательный драйвер Центра обновления, подходящий устройству по идентификатору оборудования.</summary>
        public static WinDriverInfo UpdateFor(AsstParts p, string pnpId)
        {
            if (string.IsNullOrEmpty(pnpId)) return null;
            List<WinDriverInfo> list = Updates.WinDriverInfos;
            if (list == null) return null;
            foreach (WinDriverInfo d in list)
            {
                if (d == null || d.HardwareId.Length == 0) continue;
                if (SameHardware(pnpId, d.HardwareId)) return d;
            }
            return null;
        }

        /// <summary>Дата из WMI (CIM-формат «20240105000000.000000-000»); MinValue — если не разобрать.</summary>
        public static DateTime WmiDate(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length < 8) return DateTime.MinValue;
            DateTime d;
            if (DateTime.TryParseExact(s.Substring(0, 8), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) return d;
            return DateTime.MinValue;
        }
    }
}
