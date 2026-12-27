// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;

namespace SysWidget
{
    /// <summary>Устройство из таблицы соседей Windows (кэш ARP для IPv4 и соседи IPv6).</summary>
    public sealed class ArpRow
    {
        public string Ip = "", Mac = "", Vendor = "", Kind = "", State = "", IfName = "";
        public int Family = 4, IfIndex;
        public string Key { get { return Ip + "|" + IfIndex; } }
    }

    /// <summary>
    /// Производитель по MAC-адресу. Свой набор — только то, в чём можно быть уверенным (виртуальные адаптеры и несколько
    /// частых плат); случайные (приватные) адреса телефонов и ноутбуков распознаются по признаку «локально назначенный».
    /// Полный список IEEE подключается файлом <c>oui.txt</c> в папке данных или рядом с программой (форматы «00-00-0C   (hex)  Cisco»
    /// или «00:00:0C&lt;tab&gt;Cisco&lt;tab&gt;Cisco Systems»).
    /// </summary>
    public static class NetOui
    {
        static Dictionary<string, string> _db;
        static readonly object Gate = new object();
        public static int FileEntries;

        static readonly string[][] Builtin = new string[][]
        {
            new string[] { "005056", "VMware" }, new string[] { "000C29", "VMware" }, new string[] { "000569", "VMware" },
            new string[] { "080027", "VirtualBox" }, new string[] { "00155D", "Microsoft Hyper-V" }, new string[] { "525400", "QEMU / KVM" },
            new string[] { "00163E", "Xen" }, new string[] { "B827EB", "Raspberry Pi" }, new string[] { "DCA632", "Raspberry Pi" },
            new string[] { "E45F01", "Raspberry Pi" }, new string[] { "D83ADD", "Raspberry Pi" }, new string[] { "00000C", "Cisco" },
            new string[] { "0003FF", "Microsoft" }
        };

        static void Load()
        {
            if (_db != null) return;
            lock (Gate)
            {
                if (_db != null) return;
                var db = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string[] b in Builtin) db[b[0]] = b[1];
                foreach (string path in new string[] { AppPaths.File_("oui.txt"), Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "oui.txt") })
                {
                    FileEntries += ParseFile(path, db);
                }
                _db = db;
            }
        }

        /// <summary>Прочитать файл списка (форматы IEEE «(hex)» и manuf Wireshark) в словарь; возвращает число записей.</summary>
        public static int ParseFile(string path, Dictionary<string, string> db)
        {
            int count = 0;
            try
            {
                if (!File.Exists(path)) return 0;
                foreach (string line in File.ReadLines(path))
                {
                    string key = null, name = null;
                    int hx = line.IndexOf("(hex)", StringComparison.Ordinal);
                    if (hx >= 6 && line.IndexOf("(base 16)", StringComparison.Ordinal) < 0)
                    {
                        key = line.Substring(0, hx).Trim().Replace("-", "").Replace(":", "");
                        name = line.Substring(hx + 5).Trim();
                    }
                    else if (line.Length > 9 && line[2] == ':' && line[5] == ':' && line[8] == '	')
                    {
                        key = line.Substring(0, 8).Replace(":", "");
                        string[] f = line.Split('	');
                        name = f.Length >= 3 ? f[2].Trim() : f[1].Trim();
                    }
                    if (key == null || key.Length != 6 || string.IsNullOrEmpty(name)) continue;
                    db[key] = name;
                    count++;
                }
            }
            catch (Exception ex) { ErrorLog.Write("oui load", ex); }
            return count;
        }

        /// <summary>Производитель или пометка: «случайный адрес», «групповой», либо пустая строка, если не знаем.</summary>
        public static string Lookup(string mac)
        {
            if (string.IsNullOrEmpty(mac)) return "";
            string hex = mac.Replace(":", "").Replace("-", "");
            if (hex.Length < 6) return "";
            Load();
            string v;
            if (_db.TryGetValue(hex.Substring(0, 6), out v)) return v;
            int first;
            if (int.TryParse(hex.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out first))
            {
                if ((first & 1) != 0) return Lang.S("групповой адрес", "group address");
                if ((first & 2) != 0) return Lang.S("случайный (приватный) адрес", "random (private) address");
            }
            return "";
        }

        public static bool HasFile { get { Load(); return FileEntries > 0; } }

        /// <summary>Адрес официального списка IEEE; скачивается только по нажатию кнопки и подтверждению.</summary>
        public const string ListUrl = "https://standards-oui.ieee.org/oui/oui.txt";

        /// <summary>Скачать список в файл. Пустая строка — успех, иначе причина. Вызывать из фонового потока.</summary>
        public static string Download(string target)
        {
            string tmp = target + ".part";
            try
            {
                try { System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12; } catch { }
                using (var wc = new System.Net.WebClient())
                {
                    wc.Headers[System.Net.HttpRequestHeader.UserAgent] = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";
                    wc.DownloadFile(ListUrl, tmp);
                }
                int n = 0;
                foreach (string line in File.ReadLines(tmp)) if (line.IndexOf("(hex)", StringComparison.Ordinal) > 0 && ++n >= 100) break;
                if (n < 100) { try { File.Delete(tmp); } catch { } return Lang.S("файл не похож на список IEEE", "the file does not look like the IEEE list"); }
                if (File.Exists(target)) File.Delete(target);
                File.Move(tmp, target);
                Reload();
                return "";
            }
            catch (Exception ex)
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                ErrorLog.Write("oui download", ex);
                return ex.Message;
            }
        }

        /// <summary>Прочитать файлы списка заново (после скачивания).</summary>
        public static void Reload()
        {
            lock (Gate) { _db = null; FileEntries = 0; }
            Load();
        }
    }

    /// <summary>
    /// Таблица соседей без сканирования сети: кэш ARP (GetIpNetTable) и соседи IPv6 (GetIpNetTable2). В ней только устройства,
    /// с которыми компьютер недавно обменивался пакетами.
    /// </summary>
    public static class NetArp
    {
        [DllImport("iphlpapi.dll")]
        static extern int GetIpNetTable(IntPtr table, ref int size, bool order);
        [DllImport("iphlpapi.dll")]
        static extern int GetIpNetTable2(int family, out IntPtr table);
        [DllImport("iphlpapi.dll")]
        static extern void FreeMibTable(IntPtr table);

        static string MacText(byte[] b, int len)
        {
            if (len <= 0) return "";
            var sb = new StringBuilder();
            for (int i = 0; i < len && i < b.Length; i++) { if (i > 0) sb.Append(':'); sb.Append(b[i].ToString("X2", CultureInfo.InvariantCulture)); }
            return sb.ToString();
        }

        /// <summary>MAC из одних одинаковых байтов (FF — широковещание, 00 — адрес ещё не определён) устройством не является.</summary>
        static bool Blank(byte[] b, int len)
        {
            bool ff = true, zero = true;
            for (int i = 0; i < len && i < b.Length; i++) { if (b[i] != 0xFF) ff = false; if (b[i] != 0) zero = false; }
            return ff || zero;
        }

        static Dictionary<int, string> IfNames()
        {
            var d = new Dictionary<int, string>();
            try
            {
                foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    IPInterfaceProperties p = n.GetIPProperties();
                    try { d[p.GetIPv4Properties().Index] = n.Name; } catch { }
                    try { d[p.GetIPv6Properties().Index] = n.Name; } catch { }
                }
            }
            catch (Exception ex) { ErrorLog.Write("arp ifnames", ex); }
            return d;
        }

        public static List<ArpRow> Read()
        {
            var res = new List<ArpRow>();
            Dictionary<int, string> names = IfNames();
            try { Read4(res, names); } catch (Exception ex) { ErrorLog.Write("arp v4", ex); }
            try { Read6(res, names); } catch (Exception ex) { ErrorLog.Write("arp v6", ex); }
            foreach (ArpRow r in res) r.Vendor = NetOui.Lookup(r.Mac);
            return res;
        }

        static void Read4(List<ArpRow> res, Dictionary<int, string> names)
        {
            int size = 0;
            GetIpNetTable(IntPtr.Zero, ref size, false);
            if (size <= 0) return;
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                if (GetIpNetTable(buf, ref size, false) != 0) return;
                int n = Marshal.ReadInt32(buf, 0);
                for (int i = 0; i < n; i++)
                {
                    IntPtr row = new IntPtr(buf.ToInt64() + 4 + (long)i * 24);      // индекс, длина MAC, MAC[8], адрес, тип
                    int idx = Marshal.ReadInt32(row, 0);
                    int len = Marshal.ReadInt32(row, 4);
                    uint addr = (uint)Marshal.ReadInt32(row, 16);
                    int type = Marshal.ReadInt32(row, 20);
                    if (type == 2 || len != 6) continue;                            // 2 — недействительная запись
                    var mac = new byte[8];
                    Marshal.Copy(new IntPtr(row.ToInt64() + 8), mac, 0, 8);
                    if (Blank(mac, len)) continue;
                    byte first = (byte)(addr & 0xFF);                               // адрес в сетевом порядке: первый октет — младший байт
                    if (first >= 224) continue;                                     // групповые и широковещательные
                    var r = new ArpRow();
                    r.Family = 4; r.IfIndex = idx;
                    r.Ip = new IPAddress(addr).ToString();
                    r.Mac = MacText(mac, len);
                    r.Kind = type == 4 ? Lang.S("статическая", "static") : type == 3 ? Lang.S("динамическая", "dynamic") : Lang.S("другая", "other");
                    string nm; r.IfName = names.TryGetValue(idx, out nm) ? nm : "#" + idx;
                    res.Add(r);
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        static string State6(int s)
        {
            switch (s)
            {
                case 0: return Lang.S("недоступен", "unreachable");
                case 1: return Lang.S("определяется", "incomplete");
                case 2: return Lang.S("проверка", "probe");
                case 3: return Lang.S("ожидание", "delay");
                case 4: return Lang.S("устарел", "stale");
                case 5: return Lang.S("достижим", "reachable");
                case 6: return Lang.S("постоянный", "permanent");
                default: return s.ToString(CultureInfo.InvariantCulture);
            }
        }

        static void Read6(List<ArpRow> res, Dictionary<int, string> names)
        {
            IntPtr tab;
            if (GetIpNetTable2(23, out tab) != 0 || tab == IntPtr.Zero) return;
            try
            {
                int n = Marshal.ReadInt32(tab, 0);
                for (int i = 0; i < n; i++)
                {
                    IntPtr row = new IntPtr(tab.ToInt64() + 8 + (long)i * 88);
                    int len = Marshal.ReadInt32(row, 72);
                    if (len != 6) continue;
                    var ip = new byte[16];
                    Marshal.Copy(new IntPtr(row.ToInt64() + 8), ip, 0, 16);
                    if (ip[0] == 0xFF) continue;                                    // многоадресные
                    int idx = Marshal.ReadInt32(row, 28);
                    var mac = new byte[32];
                    Marshal.Copy(new IntPtr(row.ToInt64() + 40), mac, 0, 32);
                    if (Blank(mac, len)) continue;
                    int state = Marshal.ReadInt32(row, 76);
                    var r = new ArpRow();
                    r.Family = 6; r.IfIndex = idx;
                    r.Ip = new IPAddress(ip).ToString();
                    r.Mac = MacText(mac, len);
                    r.State = State6(state);
                    r.Kind = "IPv6";
                    string nm; r.IfName = names.TryGetValue(idx, out nm) ? nm : "#" + idx;
                    res.Add(r);
                }
            }
            finally { FreeMibTable(tab); }
        }
    }
}
