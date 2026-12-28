// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace SysWidget
{
    /// <summary>Здоровье дисков и томов, ошибки диска в журнале Windows, точки восстановления. Только чтение.</summary>
    public static class PcDisks
    {
        static PcRow R(List<PcRow> l, int sev, string group, string name, string detail, string hint)
        {
            var r = new PcRow();
            r.Severity = sev; r.Module = group; r.Name = name; r.Detail = detail; r.Hint = hint;
            r.Kind = sev == 0 ? Lang.S("ОК", "OK") : sev == 1 ? Lang.S("Внимание", "Attention") : sev == 2 ? Lang.S("Опасно", "Danger") : Lang.S("Нет данных", "No data");
            r.Count = l.Count;
            l.Add(r);
            return r;
        }

        /// <summary>Прогноз по тому одной строкой: на сколько суток хватит места, тренд и за какой срок есть замеры.</summary>
        static string ForecastLine(DiskForecast d)
        {
            string trend = "";
            if (!double.IsNaN(d.SlopePerDay))
            {
                double g = d.SlopePerDay / 1073741824.0;
                trend = Lang.S(", тренд ", ", trend ") + (g > 0 ? "+" : "") + g.ToString("0.0", CultureInfo.CurrentCulture) + Lang.S(" ГБ/сут", " GB/day");
            }
            string span = d.SpanDays > 0 ? Lang.S(" (данных за ", " (data for ") + d.SpanDays.ToString("0.0", CultureInfo.CurrentCulture) + Lang.S(" сут.)", " days)") : "";
            if (double.IsNaN(d.DaysLeft)) return Lang.S("прогноз: мало данных (нужны сутки замеров)", "forecast: not enough data (a day of samples is needed)") + span;
            if (double.IsInfinity(d.DaysLeft)) return Lang.S("место не убывает", "space is not shrinking") + trend + span;
            int days = (int)Math.Round(d.DaysLeft);
            string left = days >= 365 ? Lang.S("больше года", "over a year") : Lang.S("примерно ", "about ") + Math.Max(1, days) + Lang.S(" дн.", " days");
            return Lang.S("места хватит ", "space lasts ") + left + trend + span;
        }


        sealed class RelCounter
        {
            public int Temp = -1, Wear = -1;
            public long Hours = -1, ReadErr = -1;
        }

        static long ToLong(object v)
        {
            try { return v == null ? -1 : Convert.ToInt64(v, CultureInfo.InvariantCulture); }
            catch { return -1; }
        }

        public static List<PcRow> Health()
        {
            var l = new List<PcRow>();
            string gDisk = Lang.S("Диск", "Disk"), gVol = Lang.S("Том", "Volume"), gErr = Lang.S("Ошибки диска", "Disk errors"), gRp = Lang.S("Копии", "Backups");

            // физические диски
            var counters = new Dictionary<string, RelCounter>();
            try
            {
                using (var s = new ManagementObjectSearcher("root\\Microsoft\\Windows\\Storage", "SELECT * FROM MSFT_StorageReliabilityCounter"))
                using (ManagementObjectCollection col = s.Get())
                    foreach (ManagementBaseObject o in col)
                        using (o)
                        {
                            var rc = new RelCounter();
                            rc.Temp = (int)ToLong(o["Temperature"]); rc.Wear = (int)ToLong(o["Wear"]);
                            rc.Hours = ToLong(o["PowerOnHours"]); rc.ReadErr = ToLong(o["ReadErrorsUncorrected"]);
                            counters[Convert.ToString(o["DeviceId"], CultureInfo.InvariantCulture)] = rc;
                        }
            }
            catch { }
            bool any = false;
            try
            {
                using (var s = new ManagementObjectSearcher("root\\Microsoft\\Windows\\Storage", "SELECT DeviceId,FriendlyName,MediaType,BusType,Size,HealthStatus FROM MSFT_PhysicalDisk"))
                using (ManagementObjectCollection col = s.Get())
                    foreach (ManagementBaseObject o in col)
                    {
                        using (o)
                        {
                        any = true;
                        int hs = Convert.ToInt32(o["HealthStatus"] ?? 5, CultureInfo.InvariantCulture);
                        int mt = Convert.ToInt32(o["MediaType"] ?? 0, CultureInfo.InvariantCulture);
                        string type = mt == 4 ? "SSD" : mt == 3 ? "HDD" : mt == 5 ? "SCM" : Lang.S("тип неизвестен", "unknown type");
                        string id = Convert.ToString(o["DeviceId"], CultureInfo.InvariantCulture);
                        var parts = new List<string>();
                        parts.Add(type); parts.Add(Utils.Gb(Convert.ToDouble(o["Size"] ?? 0, CultureInfo.InvariantCulture)));
                        parts.Add(Lang.S("состояние: ", "health: ") + (hs == 0 ? Lang.S("исправен", "healthy") : hs == 1 ? Lang.S("предупреждение", "warning") : hs == 2 ? Lang.S("неисправен", "unhealthy") : "?"));
                        int sev = hs == 0 ? 0 : hs == 1 ? 1 : hs == 2 ? 2 : 3;
                        string hint = "";
                        RelCounter c;
                        if (counters.TryGetValue(id, out c) && c != null)
                        {
                            if (c.Temp > 0) { parts.Add(Lang.S("температура ", "temperature ") + c.Temp + " °C"); if (c.Temp >= 70 && sev < 1) { sev = 1; hint = Lang.S("Диск горячий: проверьте вентиляцию.", "The drive is hot: check ventilation."); } }
                            if (c.Wear > 0) { parts.Add(Lang.S("износ ", "wear ") + c.Wear + "%"); if (c.Wear >= 80 && sev < 1) { sev = 1; hint = Lang.S("Ресурс SSD почти выработан: планируйте замену и делайте резервные копии.", "The SSD endurance is nearly used up: plan a replacement and keep backups."); } }
                            if (c.Hours > 0) parts.Add(Lang.S("наработка ", "power-on ") + c.Hours + Lang.S(" ч", " h"));
                            if (c.ReadErr > 0) { parts.Add(Lang.S("неисправленных ошибок чтения: ", "uncorrected read errors: ") + c.ReadErr); sev = Math.Max(sev, 2); hint = Lang.S("Есть ошибки чтения: срочно сделайте резервную копию.", "There are read errors: make a backup right away."); }
                        }
                        if (sev == 2 && hint.Length == 0) hint = Lang.S("Диск сообщает о неисправности: сохраните данные и замените диск.", "The drive reports a fault: save your data and replace the drive.");
                        R(l, sev, gDisk, Convert.ToString(o["FriendlyName"], CultureInfo.InvariantCulture), string.Join(", ", parts.ToArray()), hint);
                        }
                    }
            }
            catch { }
            if (!any) R(l, 3, gDisk, Lang.S("Состояние физических дисков", "Physical disk health"), Lang.S("хранилище Windows не ответило", "Windows storage did not answer"), "");

            // тома и прогноз
            var forecast = new Dictionary<string, DiskForecast>(StringComparer.OrdinalIgnoreCase);
            try { foreach (DiskForecast f in DiskHistory.Forecasts()) forecast[f.Drive.TrimEnd('\\')] = f; } catch { }
            foreach (DriveInfo d in DriveInfo.GetDrives())
            {
                try
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                    double pct = d.TotalFreeSpace * 100.0 / d.TotalSize;
                    int sev = pct < 5 ? 2 : pct < 10 ? 1 : 0;
                    string detail = d.DriveFormat + ", " + Utils.Gb(d.TotalSize) + Lang.S(", свободно ", ", free ") + Utils.Gb(d.TotalFreeSpace) + " (" + pct.ToString("0") + "%)";
                    string hint = sev > 0 ? Lang.S("Мало места: освободите диск («Диагностика» → «Очистка диска» или «Что занимает место»).", "Low space: free up the drive (“Diagnostics” → “Disk cleanup” or “Disk usage”).") : "";
                    DiskForecast fc;
                    if (forecast.TryGetValue(d.Name.TrimEnd('\\'), out fc))
                    {
                        detail += "; " + ForecastLine(fc);
                        if (!double.IsNaN(fc.DaysLeft) && !double.IsInfinity(fc.DaysLeft) && fc.DaysLeft < 30 && sev < 1) { sev = 1; hint = Lang.S("Место убывает быстро — найдите, что его занимает.", "Space is shrinking fast — find out what takes it."); }
                    }
                    else detail += Lang.S("; прогноз появится после первых замеров (раз в 30 минут)", "; the forecast appears after the first samples (every 30 minutes)");
                    R(l, sev, gVol, d.Name.TrimEnd('\\'), detail, hint);
                }
                catch { }
            }

            // ошибки диска за 30 дней
            string xp = "*[System[(EventID=7 or EventID=11 or EventID=15 or EventID=51 or EventID=55 or EventID=129 or EventID=153 or EventID=157) and TimeCreated[timediff(@SystemTime) <= 2592000000]]]";
            var groups = new Dictionary<string, PcRow>();
            string err = PcDiag.EachPublic("System", xp, 5000, delegate(System.Diagnostics.Eventing.Reader.EventRecord ev)
            {
                string p = ev.ProviderName ?? "";
                string pl = p.ToLowerInvariant();
                if (pl != "disk" && pl != "ntfs" && pl != "microsoft-windows-ntfs" && pl != "storahci" && pl != "stornvme" && pl != "iastora" && pl != "iastorv" && pl != "storport" && pl != "microsoft-windows-storport") return true;
                string key = p + "|" + ev.Id;
                PcRow g;
                DateTime t = ev.TimeCreated.HasValue ? ev.TimeCreated.Value : DateTime.MinValue;
                if (groups.TryGetValue(key, out g)) { g.Count++; if (t < g.First) g.First = t; return true; }
                g = new PcRow(); g.Provider = p; g.EventId = ev.Id; g.Time = t; g.First = t; g.Count = 1;
                g.Hint = PcHints.ForEvent(p, ev.Id);
                groups[key] = g;
                return true;
            });
            if (groups.Count == 0) R(l, err.Length > 0 && err != "none" ? 3 : 0, gErr, Lang.S("за 30 дней", "last 30 days"), err.Length > 0 && err != "none" ? err : Lang.S("ошибок диска в журнале Windows нет", "no disk errors in the Windows log"), "");
            foreach (PcRow g in groups.Values)
            {
                int sev = (g.EventId == 7 || g.EventId == 11 || g.EventId == 55 || g.EventId == 153) ? 2 : 1;
                R(l, sev, gErr, g.Provider + " #" + g.EventId, g.Count + Lang.S(" раз(а), последний ", " time(s), last ") + g.Time.ToString("dd.MM.yyyy HH:mm"), g.Hint.Length > 0 ? g.Hint : Lang.S("Смотрите режим «События».", "See the “Events” mode."));
            }

            // точки восстановления
            try
            {
                int n = 0; DateTime last = DateTime.MinValue;
                using (var s = new ManagementObjectSearcher("SELECT InstallDate FROM Win32_ShadowCopy"))
                using (ManagementObjectCollection col = s.Get())
                    foreach (ManagementBaseObject o in col)
                    {
                        using (o)
                        {
                            n++;
                            try { DateTime d = ManagementDateTimeConverter.ToDateTime(Convert.ToString(o["InstallDate"], CultureInfo.InvariantCulture)); if (d > last) last = d; } catch { }
                        }
                    }
                if (n == 0) R(l, 1, gRp, Lang.S("Точки восстановления", "Restore points"), Lang.S("не найдены", "none found"),
                    Lang.S("Включите защиту системы, чтобы можно было откатить Windows после неудачного обновления.", "Turn on system protection so you can roll Windows back after a bad update."));
                else R(l, (DateTime.Now - last).TotalDays > 60 ? 1 : 0, gRp, Lang.S("Точки восстановления", "Restore points"), Lang.S("всего ", "total ") + n + Lang.S(", последняя ", ", last ") + last.ToString("dd.MM.yyyy"), "");
            }
            catch { R(l, 3, gRp, Lang.S("Точки восстановления", "Restore points"), Lang.S("не удалось прочитать", "could not be read"), ""); }
            return l;
        }
    }

    /// <summary>USB и устройства: подключено сейчас, устройства с ошибками, история подключений накопителей и USB-устройств (реестр).</summary>
    public static class PcUsb
    {
        [DllImport("advapi32.dll")]
        static extern int RegQueryInfoKey(SafeRegistryHandle h, IntPtr cls, IntPtr clsLen, IntPtr res, IntPtr subKeys, IntPtr maxSub, IntPtr maxCls, IntPtr vals, IntPtr maxValName, IntPtr maxValData, IntPtr secDesc, out long lastWrite);

        static DateTime LastWrite(RegistryKey k)
        {
            try
            {
                long ft;
                if (RegQueryInfoKey(k.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out ft) == 0 && ft > 0)
                    return DateTime.FromFileTime(ft);
            }
            catch { }
            return DateTime.MinValue;
        }

        static string ErrText(int code)
        {
            switch (code)
            {
                case 1: return Lang.S("устройство настроено неправильно", "the device is not configured correctly");
                case 3: return Lang.S("драйвер повреждён или не хватает памяти", "the driver may be corrupted or memory is low");
                case 10: return Lang.S("устройство не может запуститься", "the device cannot start");
                case 12: return Lang.S("конфликт ресурсов", "resource conflict");
                case 14: return Lang.S("нужна перезагрузка", "a restart is needed");
                case 18: return Lang.S("нужно переустановить драйверы", "drivers must be reinstalled");
                case 22: return Lang.S("устройство отключено", "the device is disabled");
                case 24: return Lang.S("устройство отсутствует или не работает", "the device is missing or not working");
                case 28: return Lang.S("драйверы не установлены", "drivers are not installed");
                case 31: return Lang.S("устройство не работает: Windows не может загрузить драйвер", "the device is not working: Windows cannot load the driver");
                case 39: return Lang.S("драйвер повреждён или отсутствует", "the driver is corrupted or missing");
                case 43: return Lang.S("устройство остановлено: оно сообщило о проблеме", "the device was stopped: it reported a problem");
                case 45: return Lang.S("устройство сейчас не подключено", "the device is not connected");
                case 52: return Lang.S("нет цифровой подписи драйвера", "the driver has no valid digital signature");
                default: return Lang.S("код ошибки ", "error code ") + code;
            }
        }

        static string Str(ManagementBaseObject o, string p) { try { object v = o[p]; return v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture).Trim(); } catch { return ""; } }

        public static List<PcRow> Read()
        {
            var res = new List<PcRow>();
            string stErr = Lang.S("С ошибкой", "Error"), stNow = Lang.S("Подключено", "Connected"), stOld = Lang.S("Было подключено", "Was connected");
            var presentStor = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

            // устройства с ошибками (все классы)
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT Name,PNPClass,ConfigManagerErrorCode,PNPDeviceID FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0"))
                using (ManagementObjectCollection col = s.Get())
                    foreach (ManagementBaseObject o in col)
                    {
                        using (o)
                        {
                        var r = new PcRow();
                        int code = Convert.ToInt32(o["ConfigManagerErrorCode"] ?? 0, CultureInfo.InvariantCulture);
                        r.Level = 0; r.Severity = 2; r.Kind = stErr; r.Module = Str(o, "PNPClass"); r.Name = Str(o, "Name");
                        r.Detail = ErrText(code) + " (" + Lang.S("код ", "code ") + code + ")";
                        r.Path = Str(o, "PNPDeviceID");
                        r.Hint = code == 28 || code == 18 || code == 39 || code == 52 ? Lang.S("Установите или переустановите драйвер устройства (сайт производителя, Центр обновления Windows).", "Install or reinstall the device driver (manufacturer site, Windows Update).")
                               : code == 22 ? Lang.S("Включите устройство в Диспетчере устройств.", "Enable the device in Device Manager.")
                               : Lang.S("Откройте Диспетчер устройств, найдите устройство со значком ошибки; попробуйте переподключить его или обновить драйвер.", "Open Device Manager, find the device with an error icon; try reconnecting it or updating the driver.");
                        res.Add(r);
                        }
                    }
            }
            catch { }

            // накопители, подключённые сейчас
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT PNPDeviceID FROM Win32_DiskDrive WHERE InterfaceType='USB'"))
                using (ManagementObjectCollection col = s.Get())
                    foreach (ManagementBaseObject o in col)
                        using (o) presentStor[Str(o, "PNPDeviceID")] = true;
            }
            catch { }

            // USB-устройства сейчас
            var nowIds = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT Name,PNPClass,PNPDeviceID,Status,Service FROM Win32_PnPEntity WHERE PNPDeviceID LIKE 'USB\\\\%'"))
                using (ManagementObjectCollection col = s.Get())
                    foreach (ManagementBaseObject o in col)
                    {
                        using (o)
                        {
                        string name = Str(o, "Name");
                        string low = name.ToLowerInvariant();
                        if (low.IndexOf("root hub") >= 0 || low.IndexOf("корневой") >= 0 || low.IndexOf("generic usb hub") >= 0 || low.IndexOf("composite") >= 0 || low.IndexOf("составное") >= 0) continue;
                        nowIds[Str(o, "PNPDeviceID")] = true;
                        var r = new PcRow();
                        r.Severity = 0; r.Level = 1; r.Kind = stNow; r.Module = Str(o, "PNPClass"); r.Name = name;
                        r.Detail = Lang.S("идентификатор ", "ID ") + Str(o, "PNPDeviceID") + (Str(o, "Service").Length > 0 ? Lang.S(", драйвер ", ", driver ") + Str(o, "Service") : "");
                        r.Path = Str(o, "PNPDeviceID");
                        res.Add(r);
                        }
                    }
            }
            catch { }

            // история накопителей (USBSTOR) и USB-устройств (USB)
            var hist = new List<PcRow>();
            try
            {
                using (RegistryKey b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                {
                    using (RegistryKey st = b.OpenSubKey("SYSTEM\\CurrentControlSet\\Enum\\USBSTOR"))
                        if (st != null)
                            foreach (string cls in st.GetSubKeyNames())
                                using (RegistryKey ck = st.OpenSubKey(cls))
                                    if (ck != null)
                                        foreach (string inst in ck.GetSubKeyNames())
                                            using (RegistryKey ik = ck.OpenSubKey(inst))
                                            {
                                                if (ik == null) continue;
                                                string id = "USBSTOR\\" + cls + "\\" + inst;
                                                if (presentStor.ContainsKey(id)) continue;
                                                var r = new PcRow();
                                                string fn = Convert.ToString(ik.GetValue("FriendlyName"), CultureInfo.InvariantCulture);
                                                if (string.IsNullOrEmpty(fn)) fn = cls.Replace("Disk&Ven_", "").Replace("&Prod_", " ").Replace("&Rev_", " ").Replace('_', ' ');
                                                r.Name = fn; r.Module = Lang.S("Накопитель", "Storage"); r.Kind = stOld; r.Severity = 3; r.Level = 3;
                                                r.Time = LastWrite(ik);
                                                int amp = inst.IndexOf('&');
                                                r.Detail = Lang.S("серийный номер ", "serial ") + (amp > 0 ? inst.Substring(0, amp) : inst);
                                                r.Path = id;
                                                hist.Add(r);
                                            }
                    using (RegistryKey u = b.OpenSubKey("SYSTEM\\CurrentControlSet\\Enum\\USB"))
                        if (u != null)
                            foreach (string vid in u.GetSubKeyNames())
                                using (RegistryKey vk = u.OpenSubKey(vid))
                                    if (vk != null)
                                        foreach (string inst in vk.GetSubKeyNames())
                                            using (RegistryKey ik = vk.OpenSubKey(inst))
                                            {
                                                if (ik == null) continue;
                                                string id = "USB\\" + vid + "\\" + inst;
                                                if (nowIds.ContainsKey(id)) continue;
                                                string desc = Convert.ToString(ik.GetValue("FriendlyName"), CultureInfo.InvariantCulture);
                                                if (string.IsNullOrEmpty(desc)) { desc = Convert.ToString(ik.GetValue("DeviceDesc"), CultureInfo.InvariantCulture) ?? ""; int sc = desc.LastIndexOf(';'); if (sc >= 0) desc = desc.Substring(sc + 1); }
                                                string low = (desc ?? "").ToLowerInvariant();
                                                if (low.IndexOf("hub") >= 0 || low.IndexOf("концентратор") >= 0 || low.IndexOf("composite") >= 0 || low.IndexOf("составное") >= 0) continue;
                                                var r = new PcRow();
                                                r.Name = string.IsNullOrEmpty(desc) ? vid : desc; r.Module = "USB"; r.Kind = stOld; r.Severity = 3; r.Level = 3;
                                                r.Time = LastWrite(ik);
                                                r.Detail = vid;
                                                r.Path = id;
                                                hist.Add(r);
                                            }
                }
            }
            catch { }
            hist.Sort(delegate(PcRow a, PcRow c) { return c.Time.CompareTo(a.Time); });
            if (hist.Count > 150) hist.RemoveRange(150, hist.Count - 150);
            res.AddRange(hist);
            for (int i = 0; i < res.Count; i++) res[i].Count = i;
            return res;
        }
    }
}
