// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace SysWidget
{
    /// <summary>Сетевой адаптер: состояние, адреса и скорость обмена «сейчас» и всего.</summary>
    public sealed class AdapterRow
    {
        public string Id = "", Name = "", Desc = "", Kind = "", Status = "", Ip = "", Mac = "";
        public long LinkSpeed;                  // бит/с
        public double Down, Up;                 // байт/с сейчас
        public long Rx, Tx;                     // всего с момента включения адаптера
        public bool IsUp;
    }

    /// <summary>
    /// Скорость по сетевым адаптерам: счётчики байтов системы (без прав администратора и без драйверов), раз в секунду разность
    /// даёт скорость; последние ~10 минут по каждому адаптеру хранятся в памяти для графика.
    /// </summary>
    public static class NetAdapters
    {
        public const int Keep = 600;

        sealed class St
        {
            public long Rx, Tx;
            public DateTime At;
            public bool Has;
            public double[] D = new double[Keep];
            public double[] U = new double[Keep];
            public int N;
        }

        static readonly Dictionary<string, St> S = new Dictionary<string, St>();
        static readonly object Gate = new object();

        static string KindOf(NetworkInterface n)
        {
            string d = (n.Description ?? "") + " " + (n.Name ?? "");
            if (d.IndexOf("TAP", StringComparison.OrdinalIgnoreCase) >= 0 || d.IndexOf("VPN", StringComparison.OrdinalIgnoreCase) >= 0
                || d.IndexOf("WireGuard", StringComparison.OrdinalIgnoreCase) >= 0 || d.IndexOf("Wintun", StringComparison.OrdinalIgnoreCase) >= 0
                || d.IndexOf("TUN", StringComparison.Ordinal) >= 0 || d.IndexOf("Fortinet", StringComparison.OrdinalIgnoreCase) >= 0
                || d.IndexOf("Cisco AnyConnect", StringComparison.OrdinalIgnoreCase) >= 0)
                return "VPN";
            if (d.IndexOf("Hyper-V", StringComparison.OrdinalIgnoreCase) >= 0 || d.IndexOf("VMware", StringComparison.OrdinalIgnoreCase) >= 0
                || d.IndexOf("VirtualBox", StringComparison.OrdinalIgnoreCase) >= 0 || d.IndexOf("vEthernet", StringComparison.OrdinalIgnoreCase) >= 0)
                return Lang.S("Виртуальный", "Virtual");
            switch (n.NetworkInterfaceType)
            {
                case NetworkInterfaceType.Ethernet:
                case NetworkInterfaceType.GigabitEthernet:
                case NetworkInterfaceType.FastEthernetT:
                case NetworkInterfaceType.FastEthernetFx: return "Ethernet";
                case NetworkInterfaceType.Wireless80211: return "Wi-Fi";
                case NetworkInterfaceType.Ppp: return "VPN / PPP";
                case NetworkInterfaceType.Tunnel: return Lang.S("Туннель", "Tunnel");
                case NetworkInterfaceType.Wman:
                case NetworkInterfaceType.Wwanpp:
                case NetworkInterfaceType.Wwanpp2: return Lang.S("Мобильная", "Mobile");
                default: return Lang.S("Другой", "Other");
            }
        }

        static string StatusOf(OperationalStatus s)
        {
            switch (s)
            {
                case OperationalStatus.Up: return Lang.S("работает", "up");
                case OperationalStatus.Down: return Lang.S("отключён", "down");
                case OperationalStatus.Dormant: return Lang.S("ожидание", "dormant");
                case OperationalStatus.NotPresent: return Lang.S("нет устройства", "not present");
                case OperationalStatus.LowerLayerDown: return Lang.S("нет связи", "lower layer down");
                default: return s.ToString();
            }
        }

        /// <summary>Снять показания всех адаптеров (кроме петли и неработающих служебных туннелей); обновляет историю.</summary>
        public static List<AdapterRow> Sample()
        {
            var res = new List<AdapterRow>();
            NetworkInterface[] all;
            try { all = NetworkInterface.GetAllNetworkInterfaces(); }
            catch (Exception ex) { ErrorLog.Write("adapters list", ex); return res; }
            DateTime now = DateTime.Now;
            lock (Gate)
            {
                foreach (NetworkInterface n in all)
                {
                    try
                    {
                        if (n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                        if (n.NetworkInterfaceType == NetworkInterfaceType.Tunnel && n.OperationalStatus != OperationalStatus.Up) continue;
                        var r = new AdapterRow();
                        r.Id = n.Id; r.Name = n.Name; r.Desc = n.Description;
                        r.IsUp = n.OperationalStatus == OperationalStatus.Up;
                        r.Status = StatusOf(n.OperationalStatus);
                        r.Kind = KindOf(n);
                        try { r.LinkSpeed = n.Speed; } catch { }
                        try
                        {
                            byte[] mac = n.GetPhysicalAddress().GetAddressBytes();
                            r.Mac = mac.Length == 0 ? "" : BitConverter.ToString(mac).Replace('-', ':');
                        }
                        catch { }
                        try
                        {
                            string v6 = "";
                            foreach (UnicastIPAddressInformation u in n.GetIPProperties().UnicastAddresses)
                            {
                                if (u.Address.AddressFamily == AddressFamily.InterNetwork) { r.Ip = u.Address.ToString(); break; }
                                if (v6.Length == 0 && u.Address.AddressFamily == AddressFamily.InterNetworkV6 && !u.Address.IsIPv6LinkLocal) v6 = u.Address.ToString();
                            }
                            if (r.Ip.Length == 0) r.Ip = v6;
                        }
                        catch { }

                        long rx = 0, tx = 0;
                        try { IPInterfaceStatistics st = n.GetIPStatistics(); rx = st.BytesReceived; tx = st.BytesSent; }
                        catch { try { IPv4InterfaceStatistics s4 = n.GetIPv4Statistics(); rx = s4.BytesReceived; tx = s4.BytesSent; } catch { } }
                        r.Rx = rx; r.Tx = tx;

                        St s;
                        if (!S.TryGetValue(r.Id, out s)) { s = new St(); S[r.Id] = s; }
                        double down = 0, up = 0;
                        if (s.Has)
                        {
                            double dt = (now - s.At).TotalSeconds;
                            if (dt > 0.2)
                            {
                                down = Math.Max(0, rx - s.Rx) / dt;
                                up = Math.Max(0, tx - s.Tx) / dt;
                            }
                        }
                        if (!s.Has || (now - s.At).TotalSeconds > 0.2)
                        {
                            if (s.N == Keep)
                            {
                                Array.Copy(s.D, 1, s.D, 0, Keep - 1);
                                Array.Copy(s.U, 1, s.U, 0, Keep - 1);
                                s.N--;
                            }
                            s.D[s.N] = down; s.U[s.N] = up; s.N++;
                            s.Rx = rx; s.Tx = tx; s.At = now; s.Has = true;
                        }
                        r.Down = s.N > 0 ? s.D[s.N - 1] : 0;
                        r.Up = s.N > 0 ? s.U[s.N - 1] : 0;
                        res.Add(r);
                    }
                    catch (Exception ex) { ErrorLog.Write("adapter " + n.Name, ex); }
                }
            }
            return res;
        }

        /// <summary>История скорости адаптера: принято и отправлено, байт/с, новое — в конце.</summary>
        public static void History(string id, out double[] down, out double[] up)
        {
            lock (Gate)
            {
                St s;
                if (!S.TryGetValue(id, out s)) { down = new double[0]; up = new double[0]; return; }
                down = new double[s.N]; up = new double[s.N];
                Array.Copy(s.D, down, s.N);
                Array.Copy(s.U, up, s.N);
            }
        }
    }
}
