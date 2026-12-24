// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace SysWidget
{
    /// <summary>Одна точка доступа Wi-Fi, видимая адаптеру.</summary>
    public sealed class WifiRow
    {
        public string Ssid = "", Bssid = "", Band = "", Std = "", Security = "", Key = "";
        public int Signal, Rssi, Channel, FreqMHz, Load = -1, Stations = -1;      // Load — загрузка канала точкой, %, -1 — точка не сообщает
        public bool Connected, Open;
        public int RxMbps, TxMbps;                                               // только у подключённой точки
    }

    /// <summary>
    /// Wi-Fi вокруг: сети, каналы, уровень сигнала. Данные — из штатного API беспроводных сетей Windows (wlanapi),
    /// без запуска netsh и без драйверов, поэтому не зависят от языка системы. Подключение виджет не меняет.
    /// </summary>
    public static class WifiScan
    {
        [DllImport("wlanapi.dll")] static extern int WlanOpenHandle(uint clientVersion, IntPtr reserved, out uint negotiated, out IntPtr handle);
        [DllImport("wlanapi.dll")] static extern int WlanCloseHandle(IntPtr handle, IntPtr reserved);
        [DllImport("wlanapi.dll")] static extern int WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr list);
        [DllImport("wlanapi.dll")] static extern int WlanScan(IntPtr handle, ref Guid iface, IntPtr ssid, IntPtr ies, IntPtr reserved);
        [DllImport("wlanapi.dll")] static extern int WlanGetNetworkBssList(IntPtr handle, ref Guid iface, IntPtr ssid, int bssType, bool securityEnabled, IntPtr reserved, out IntPtr list);
        [DllImport("wlanapi.dll")] static extern int WlanQueryInterface(IntPtr handle, ref Guid iface, int opcode, IntPtr reserved, out int size, out IntPtr data, IntPtr type);
        [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr p);

        /// <summary>Пусто — всё хорошо, иначе причина, по которой список не получен (нет адаптера, служба WLAN не запущена…).</summary>
        public static string Error = "";
        public static string Adapter = "";

        public static List<WifiRow> Scan(bool rescan)
        {
            var rows = new List<WifiRow>();
            Error = "";
            IntPtr h = IntPtr.Zero;
            try
            {
                uint neg;
                int rc = WlanOpenHandle(2, IntPtr.Zero, out neg, out h);
                if (rc != 0) { Error = Lang.S("Служба беспроводной сети (WLAN AutoConfig) недоступна", "The WLAN AutoConfig service is unavailable"); return rows; }

                IntPtr list;
                rc = WlanEnumInterfaces(h, IntPtr.Zero, out list);
                if (rc != 0 || list == IntPtr.Zero) { Error = Lang.S("Не удалось получить список адаптеров Wi-Fi", "Could not list Wi-Fi adapters"); return rows; }
                var guids = new List<Guid>();
                var names = new List<string>();
                try
                {
                    int n = Marshal.ReadInt32(list, 0);
                    for (int i = 0; i < n; i++)
                    {
                        IntPtr e = new IntPtr(list.ToInt64() + 8 + i * 532);
                        var gb = new byte[16];
                        Marshal.Copy(e, gb, 0, 16);
                        guids.Add(new Guid(gb));
                        names.Add(Marshal.PtrToStringUni(new IntPtr(e.ToInt64() + 16), 256).TrimEnd('\0'));
                    }
                }
                finally { WlanFreeMemory(list); }
                if (guids.Count == 0) { Error = Lang.S("Адаптера Wi-Fi в этом компьютере нет", "This computer has no Wi-Fi adapter"); return rows; }
                Adapter = names[0];

                if (rescan)
                {
                    for (int i = 0; i < guids.Count; i++) { Guid g = guids[i]; WlanScan(h, ref g, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero); }
                    System.Threading.Thread.Sleep(3500);      // сканирование занимает несколько секунд
                }

                for (int gi = 0; gi < guids.Count; gi++)
                {
                    Guid g = guids[gi];
                    string curBssid = ""; int rx = 0, tx = 0;
                    IntPtr data; int size;
                    if (WlanQueryInterface(h, ref g, 7, IntPtr.Zero, out size, out data, IntPtr.Zero) == 0 && data != IntPtr.Zero)
                    {
                        try
                        {
                            if (Marshal.ReadInt32(data, 0) == 1)      // wlan_interface_state_connected
                            {
                                var mb = new byte[6];
                                Marshal.Copy(new IntPtr(data.ToInt64() + 560), mb, 0, 6);
                                curBssid = Mac(mb);
                                rx = Marshal.ReadInt32(data, 580) / 1000;
                                tx = Marshal.ReadInt32(data, 584) / 1000;
                            }
                        }
                        finally { WlanFreeMemory(data); }
                    }

                    IntPtr bl;
                    rc = WlanGetNetworkBssList(h, ref g, IntPtr.Zero, 3, false, IntPtr.Zero, out bl);      // 3 — любые сети
                    if (rc != 0 || bl == IntPtr.Zero) continue;
                    try
                    {
                        int count = Marshal.ReadInt32(bl, 4);
                        for (int i = 0; i < count; i++)
                        {
                            IntPtr e = new IntPtr(bl.ToInt64() + 8 + (long)i * 360);      // WLAN_BSS_ENTRY — 360 байт
                            var r = new WifiRow();
                            int sl = Math.Min(32, Marshal.ReadInt32(e, 0));
                            if (sl > 0)
                            {
                                var sb = new byte[sl];
                                Marshal.Copy(new IntPtr(e.ToInt64() + 4), sb, 0, sl);
                                r.Ssid = Encoding.UTF8.GetString(sb);
                            }
                            var mac = new byte[6];
                            Marshal.Copy(new IntPtr(e.ToInt64() + 40), mac, 0, 6);
                            r.Bssid = Mac(mac);
                            r.Key = r.Bssid;
                            int phy = Marshal.ReadInt32(e, 52);
                            r.Rssi = Marshal.ReadInt32(e, 56);
                            r.Signal = Math.Max(0, Math.Min(100, Marshal.ReadInt32(e, 60)));
                            int cap = Marshal.ReadInt16(e, 88) & 0xFFFF;
                            r.FreqMHz = Marshal.ReadInt32(e, 92) / 1000;
                            r.Channel = ChannelOf(r.FreqMHz);
                            r.Band = r.FreqMHz >= 5955 ? "6 " + Lang.S("ГГц", "GHz") : r.FreqMHz >= 4900 ? "5 " + Lang.S("ГГц", "GHz") : "2,4 " + Lang.S("ГГц", "GHz");
                            r.Std = PhyName(phy);
                            int ieOff = Marshal.ReadInt32(e, 352), ieSize = Marshal.ReadInt32(e, 356);
                            byte[] ies = null;
                            if (ieSize > 0 && ieSize < 8192 && ieOff > 0)
                            {
                                ies = new byte[ieSize];
                                Marshal.Copy(new IntPtr(e.ToInt64() + ieOff), ies, 0, ieSize);
                            }
                            r.Security = Security(cap, ies, out r.Open);
                            Elements(ies, r);
                            if (curBssid.Length > 0 && string.Equals(curBssid, r.Bssid, StringComparison.OrdinalIgnoreCase)) { r.Connected = true; r.RxMbps = rx; r.TxMbps = tx; }
                            rows.Add(r);
                        }
                    }
                    finally { WlanFreeMemory(bl); }
                }
                rows.Sort(delegate(WifiRow a, WifiRow b) { return b.Signal.CompareTo(a.Signal); });
            }
            catch (DllNotFoundException) { Error = Lang.S("В этой Windows нет беспроводного API", "This Windows has no wireless API"); }
            catch (Exception ex) { Error = ex.Message; ErrorLog.Write("wifi", ex); }
            finally { if (h != IntPtr.Zero) WlanCloseHandle(h, IntPtr.Zero); }
            return rows;
        }

        static string Mac(byte[] b)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < b.Length; i++) { if (i > 0) sb.Append(':'); sb.Append(b[i].ToString("x2", CultureInfo.InvariantCulture)); }
            return sb.ToString();
        }

        static int ChannelOf(int mhz)
        {
            if (mhz == 2484) return 14;
            if (mhz >= 2412 && mhz <= 2472) return (mhz - 2407) / 5;
            if (mhz >= 5955 && mhz <= 7115) return (mhz - 5950) / 5;      // 6 ГГц: канал 1 = 5955 МГц, шаг 5 МГц
            if (mhz >= 5000 && mhz <= 5925) return (mhz - 5000) / 5;      // 5 ГГц: каналы 32–185
            if (mhz >= 4910 && mhz < 5000) return (mhz - 4000) / 5;       // 5 ГГц: каналы 182–196
            return 0;
        }

        static string PhyName(int phy)
        {
            switch (phy)
            {
                case 4: return "802.11a";
                case 5: return "802.11b";
                case 6: return "802.11g";
                case 7: return "Wi-Fi 4 (n)";
                case 8: return "Wi-Fi 5 (ac)";
                case 9: return "802.11ad";
                case 10: return "Wi-Fi 6 (ax)";
                case 11: return "Wi-Fi 7 (be)";
                default: return "—";
            }
        }

        /// <summary>Защита сети по информационным элементам точки: RSN (WPA2/WPA3) и WPA, иначе по флагу «конфиденциальность».</summary>
        static string Security(int cap, byte[] ies, out bool open)
        {
            bool rsn = false, wpa = false, psk = false, sae = false, ent = false, owe = false;
            if (ies != null)
            {
                int p = 0;
                while (p + 2 <= ies.Length)
                {
                    int id = ies[p], len = ies[p + 1];
                    if (p + 2 + len > ies.Length) break;
                    if (id == 48 && len >= 8)      // RSN
                    {
                        rsn = true;
                        int q = p + 2 + 2 + 4;      // версия, групповой шифр
                        int pc = ies[q] | (ies[q + 1] << 8); q += 2 + pc * 4;
                        if (q + 2 <= p + 2 + len)
                        {
                            int ac = ies[q] | (ies[q + 1] << 8); q += 2;
                            for (int i = 0; i < ac && q + 4 <= p + 2 + len; i++, q += 4)
                            {
                                if (ies[q] != 0x00 || ies[q + 1] != 0x0F || ies[q + 2] != 0xAC) continue;
                                int s = ies[q + 3];
                                if (s == 2 || s == 4 || s == 6) psk = true;
                                else if (s == 8 || s == 9) sae = true;
                                else if (s == 1 || s == 3 || s == 5 || s == 11 || s == 12 || s == 13) ent = true;
                                else if (s == 18) owe = true;
                            }
                        }
                    }
                    else if (id == 221 && len >= 8 && ies[p + 2] == 0x00 && ies[p + 3] == 0x50 && ies[p + 4] == 0xF2 && ies[p + 5] == 0x01) wpa = true;
                    p += 2 + len;
                }
            }
            open = false;
            if (owe) return Lang.S("Открытая (шифрование OWE)", "Open (OWE encryption)");
            if (sae && psk) return "WPA2 / WPA3";
            if (sae) return "WPA3";
            if (ent) return rsn ? "WPA2/3-Enterprise" : "WPA-Enterprise";
            if (psk) return wpa ? "WPA / WPA2" : "WPA2";
            if (rsn) return "WPA2";
            if (wpa) return "WPA";
            if ((cap & 0x10) != 0) return Lang.S("WEP (устарела)", "WEP (obsolete)");
            open = true;
            return Lang.S("Открытая", "Open");
        }

        /// <summary>Из элементов точки берём «BSS Load»: число подключённых устройств и загрузку канала.</summary>
        static void Elements(byte[] ies, WifiRow r)
        {
            if (ies == null) return;
            int p = 0;
            while (p + 2 <= ies.Length)
            {
                int id = ies[p], len = ies[p + 1];
                if (p + 2 + len > ies.Length) break;
                if (id == 11 && len >= 5)
                {
                    r.Stations = ies[p + 2] | (ies[p + 3] << 8);
                    r.Load = (int)Math.Round(ies[p + 4] * 100.0 / 255.0);
                }
                p += 2 + len;
            }
        }

        // ------------------------------------------------------------ советы по каналам

        /// <summary>Сколько сетей мешают каналу: тот же канал (5 и 6 ГГц) или перекрывающиеся каналы (2,4 ГГц: ±4), точки подключённой сети не считаются помехой себе.</summary>
        public static int Crowd(List<WifiRow> rows, string band, int channel, string excludeBssid)
        {
            int n = 0;
            foreach (WifiRow r in rows)
            {
                if (r.Band != band || string.Equals(r.Bssid, excludeBssid, StringComparison.OrdinalIgnoreCase)) continue;
                if (band.StartsWith("2")) { if (Math.Abs(r.Channel - channel) <= 4) n++; }
                else if (r.Channel == channel) n++;
            }
            return n;
        }

        /// <summary>Наименее занятый из обычных каналов диапазона (2,4 ГГц: 1, 6, 11; 5 ГГц: 36–48 и 149–161) и сколько сетей на нём.</summary>
        public static int BestChannel(List<WifiRow> rows, string band, out int crowd)
        {
            // для 6 ГГц — предпочтительные каналы 20 МГц (PSC): 5, 21, 37, 53, 69, 85, 101, 117, 133, 149, 165, 181, 197, 213, 229
            int[] cands = band.StartsWith("2") ? new[] { 1, 6, 11 }
                : band.StartsWith("5") ? new[] { 36, 40, 44, 48, 149, 153, 157, 161 }
                : new[] { 5, 21, 37, 53, 69, 85, 101, 117, 133, 149, 165, 181, 197, 213, 229 };
            int best = 0; crowd = 0;
            foreach (int c in cands)
            {
                int k = Crowd(rows, band, c, "");
                if (best == 0 || k < crowd) { best = c; crowd = k; }
            }
            return best;
        }
    }
}
