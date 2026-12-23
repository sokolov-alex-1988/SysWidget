// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;

namespace SysWidget
{
    /// <summary>Одна строка таблицы соединений: сокет TCP или UDP и процесс-владелец.</summary>
    public sealed class NetRow
    {
        public string Proto = "TCP";        // TCP или UDP
        public int Family = 4;              // 4 или 6
        public string LocalAddr = "", RemoteAddr = "";
        public int LocalPort, RemotePort;
        public uint State;                  // состояние TCP (1–12); у UDP — 0
        public int Pid;
        public string Name = "", Path = "";
        public double Traffic = -1;         // трафик процесса, байт/с (ETW); −1 — недоступно
        // «сырые» значения нужны для закрытия соединения (SetTcpEntry принимает их как есть)
        public uint RawLocalAddr, RawRemoteAddr, RawLocalPort, RawRemotePort;

        public string Local { get { return Fmt(LocalAddr, LocalPort); } }
        public string Remote { get { return RemotePort == 0 && (RemoteAddr == "0.0.0.0" || RemoteAddr == "::" || RemoteAddr.Length == 0) ? "" : Fmt(RemoteAddr, RemotePort); } }
        public string Key { get { return Proto + "|" + Local + "|" + Remote + "|" + Pid; } }

        string Fmt(string a, int p)
        {
            return (Family == 6 ? "[" + a + "]" : a) + ":" + p;
        }

        public string StateText
        {
            get
            {
                if (Proto == "UDP") return Lang.S("Слушает", "Listening");
                switch (State)
                {
                    case 1: return Lang.S("Закрыто", "Closed");
                    case 2: return Lang.S("Слушает", "Listening");
                    case 3: return "SYN_SENT";
                    case 4: return "SYN_RCVD";
                    case 5: return Lang.S("Установлено", "Established");
                    case 6: return "FIN_WAIT1";
                    case 7: return "FIN_WAIT2";
                    case 8: return "CLOSE_WAIT";
                    case 9: return "CLOSING";
                    case 10: return "LAST_ACK";
                    case 11: return "TIME_WAIT";
                    default: return State.ToString();
                }
            }
        }

        public bool Listening { get { return Proto == "UDP" || State == 2; } }
        public bool Established { get { return Proto == "TCP" && State == 5; } }

        /// <summary>Удалённый адрес вне локальной сети и не петля — «настоящий интернет».</summary>
        public bool External
        {
            get
            {
                if (!Established && !(Proto == "UDP" && RemotePort != 0)) return false;
                return IsExternalAddr(RemoteAddr);
            }
        }

        /// <summary>Адрес вне локальной сети и не петля — «настоящий интернет».</summary>
        public static bool IsExternalAddr(string addr)
        {
            IPAddress ip;
            if (!IPAddress.TryParse(addr, out ip)) return false;
            if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)) return false;
            byte[] b = ip.GetAddressBytes();
            if (b.Length == 4)
            {
                if (b[0] == 10 || b[0] == 127 || (b[0] == 169 && b[1] == 254) || (b[0] == 192 && b[1] == 168)) return false;
                if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return false;
                if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return false;       // CGNAT: не внутренняя сеть, но и не «внешний сервер»
                if (b[0] >= 224) return false;                                    // многоадресные и широковещательные
                return true;
            }
            if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast) return false;
            return (b[0] & 0xFE) != 0xFC;                                         // fc00::/7 — локальные
        }
    }

    /// <summary>
    /// Полная таблица сокетов: TCP (все состояния) и UDP, IPv4 и IPv6, с процессом-владельцем (GetExtendedTcpTable /
    /// GetExtendedUdpTable). Читается без прав администратора. Закрыть можно только TCP-соединение IPv4 (SetTcpEntry,
    /// нужны права администратора): Windows не умеет закрывать чужие сокеты иначе без драйвера.
    /// </summary>
    public static class NetTable
    {
        [DllImport("iphlpapi.dll", SetLastError = true)]
        static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool sort, int family, int tableClass, uint reserved);
        [DllImport("iphlpapi.dll", SetLastError = true)]
        static extern uint GetExtendedUdpTable(IntPtr table, ref int size, bool sort, int family, int tableClass, uint reserved);
        [DllImport("iphlpapi.dll")]
        static extern uint SetTcpEntry(ref MibTcpRow row);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool QueryFullProcessImageNameW(IntPtr h, int flags, StringBuilder sb, ref int size);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr h);

        [StructLayout(LayoutKind.Sequential)]
        struct MibTcpRow { public uint State, LocalAddr, LocalPort, RemoteAddr, RemotePort; }

        const int AF_INET = 2, AF_INET6 = 23;
        const int TCP_TABLE_OWNER_PID_ALL = 5, UDP_TABLE_OWNER_PID = 1;
        const uint ERROR_INSUFFICIENT_BUFFER = 122;

        static readonly Dictionary<int, string[]> Info = new Dictionary<int, string[]>();     // pid → [имя, путь]
        static DateTime _infoAt = DateTime.MinValue;

        static IntPtr Fetch(bool udp, int family, out int count)
        {
            count = 0;
            int size = 0;
            int cls = udp ? UDP_TABLE_OWNER_PID : TCP_TABLE_OWNER_PID_ALL;
            uint r = udp ? GetExtendedUdpTable(IntPtr.Zero, ref size, false, family, cls, 0) : GetExtendedTcpTable(IntPtr.Zero, ref size, false, family, cls, 0);
            if (r != ERROR_INSUFFICIENT_BUFFER || size <= 0) return IntPtr.Zero;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                int sz = size + 8192;
                IntPtr buf = Marshal.AllocHGlobal(sz);
                r = udp ? GetExtendedUdpTable(buf, ref sz, false, family, cls, 0) : GetExtendedTcpTable(buf, ref sz, false, family, cls, 0);
                if (r == 0) { count = Marshal.ReadInt32(buf); return buf; }
                Marshal.FreeHGlobal(buf);
                if (r != ERROR_INSUFFICIENT_BUFFER) return IntPtr.Zero;
                size = sz;
            }
            return IntPtr.Zero;
        }

        static int Port(uint raw) { return (int)(((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF)); }

        public static List<NetRow> Read()
        {
            var res = new List<NetRow>();
            try { Tcp4(res); } catch (Exception ex) { ErrorLog.Write("net tcp4", ex); }
            try { Tcp6(res); } catch (Exception ex) { ErrorLog.Write("net tcp6", ex); }
            try { Udp4(res); } catch (Exception ex) { ErrorLog.Write("net udp4", ex); }
            try { Udp6(res); } catch (Exception ex) { ErrorLog.Write("net udp6", ex); }
            Fill(res);
            return res;
        }

        static void Tcp4(List<NetRow> res)
        {
            int n; IntPtr buf = Fetch(false, AF_INET, out n);
            if (buf == IntPtr.Zero) return;
            try
            {
                for (int i = 0; i < n; i++)    // state, localAddr, localPort, remoteAddr, remotePort, pid
                {
                    IntPtr row = new IntPtr(buf.ToInt64() + 4 + (long)i * 24);
                    var r = new NetRow();
                    r.State = (uint)Marshal.ReadInt32(row, 0);
                    r.RawLocalAddr = (uint)Marshal.ReadInt32(row, 4);
                    r.RawLocalPort = (uint)Marshal.ReadInt32(row, 8);
                    r.RawRemoteAddr = (uint)Marshal.ReadInt32(row, 12);
                    r.RawRemotePort = (uint)Marshal.ReadInt32(row, 16);
                    r.Pid = Marshal.ReadInt32(row, 20);
                    r.LocalAddr = new IPAddress(r.RawLocalAddr).ToString();
                    r.RemoteAddr = new IPAddress(r.RawRemoteAddr).ToString();
                    r.LocalPort = Port(r.RawLocalPort);
                    r.RemotePort = Port(r.RawRemotePort);
                    res.Add(r);
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        static void Tcp6(List<NetRow> res)
        {
            int n; IntPtr buf = Fetch(false, AF_INET6, out n);
            if (buf == IntPtr.Zero) return;
            try
            {
                for (int i = 0; i < n; i++)    // localAddr[16], scope, localPort, remoteAddr[16], scope, remotePort, state, pid
                {
                    IntPtr row = new IntPtr(buf.ToInt64() + 4 + (long)i * 56);
                    var r = new NetRow { Family = 6 };
                    var la = new byte[16]; var ra = new byte[16];
                    Marshal.Copy(row, la, 0, 16);
                    Marshal.Copy(new IntPtr(row.ToInt64() + 24), ra, 0, 16);
                    r.LocalAddr = new IPAddress(la).ToString();
                    r.RemoteAddr = new IPAddress(ra).ToString();
                    r.LocalPort = Port((uint)Marshal.ReadInt32(row, 20));
                    r.RemotePort = Port((uint)Marshal.ReadInt32(row, 44));
                    r.State = (uint)Marshal.ReadInt32(row, 48);
                    r.Pid = Marshal.ReadInt32(row, 52);
                    res.Add(r);
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        static void Udp4(List<NetRow> res)
        {
            int n; IntPtr buf = Fetch(true, AF_INET, out n);
            if (buf == IntPtr.Zero) return;
            try
            {
                for (int i = 0; i < n; i++)    // localAddr, localPort, pid
                {
                    IntPtr row = new IntPtr(buf.ToInt64() + 4 + (long)i * 12);
                    var r = new NetRow { Proto = "UDP" };
                    r.LocalAddr = new IPAddress((uint)Marshal.ReadInt32(row, 0)).ToString();
                    r.LocalPort = Port((uint)Marshal.ReadInt32(row, 4));
                    r.Pid = Marshal.ReadInt32(row, 8);
                    r.RemoteAddr = "";
                    res.Add(r);
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        static void Udp6(List<NetRow> res)
        {
            int n; IntPtr buf = Fetch(true, AF_INET6, out n);
            if (buf == IntPtr.Zero) return;
            try
            {
                for (int i = 0; i < n; i++)    // localAddr[16], scope, localPort, pid
                {
                    IntPtr row = new IntPtr(buf.ToInt64() + 4 + (long)i * 28);
                    var r = new NetRow { Proto = "UDP", Family = 6 };
                    var la = new byte[16];
                    Marshal.Copy(row, la, 0, 16);
                    r.LocalAddr = new IPAddress(la).ToString();
                    r.LocalPort = Port((uint)Marshal.ReadInt32(row, 20));
                    r.Pid = Marshal.ReadInt32(row, 24);
                    r.RemoteAddr = "";
                    res.Add(r);
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        /// <summary>Имя и путь процесса по номеру (кэш обновляется раз в 10 с).</summary>
        static void Fill(List<NetRow> rows)
        {
            if ((DateTime.Now - _infoAt).TotalSeconds > 10)
            {
                _infoAt = DateTime.Now;
                var live = new HashSet<int>();
                try
                {
                    foreach (Process p in Process.GetProcesses())
                    {
                        try { live.Add(p.Id); string[] cur; if (!Info.TryGetValue(p.Id, out cur)) Info[p.Id] = new string[] { p.ProcessName + ".exe", null }; }
                        catch { }
                        finally { p.Dispose(); }
                    }
                }
                catch { }
                var dead = new List<int>();
                foreach (int pid in Info.Keys) if (!live.Contains(pid)) dead.Add(pid);
                foreach (int pid in dead) Info.Remove(pid);
            }
            foreach (NetRow r in rows)
            {
                string[] inf;
                if (!Info.TryGetValue(r.Pid, out inf)) { inf = new string[] { r.Pid == 0 ? "System Idle Process" : r.Pid == 4 ? "System" : "?", null }; Info[r.Pid] = inf; }
                if (inf[1] == null) inf[1] = PathOf(r.Pid);
                r.Name = inf[0];
                r.Path = inf[1];
            }
        }

        static string PathOf(int pid)
        {
            if (pid <= 4) return "";
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return "";
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                return QueryFullProcessImageNameW(h, 0, sb, ref size) ? sb.ToString() : "";
            }
            finally { CloseHandle(h); }
        }

        /// <summary>Закрыть TCP-соединение IPv4 (нужны права администратора). Пустая строка — успех.</summary>
        public static string Close(NetRow r)
        {
            if (r.Proto != "TCP" || r.Family != 4) return Lang.S("Закрыть можно только TCP-соединение IPv4.", "Only an IPv4 TCP connection can be closed.");
            if (r.State != 5) return Lang.S("Соединение не установлено.", "The connection is not established.");
            var row = new MibTcpRow();
            row.State = 12;                    // MIB_TCP_STATE_DELETE_TCB
            row.LocalAddr = r.RawLocalAddr;
            row.LocalPort = r.RawLocalPort;
            row.RemoteAddr = r.RawRemoteAddr;
            row.RemotePort = r.RawRemotePort;
            uint rc = SetTcpEntry(ref row);
            if (rc == 0) return "";
            if (rc == 5) return Lang.S("Нужны права администратора (Настройки → Система → «Режим администратора»).", "Administrator rights are required (Settings → System → “Administrator mode”).");
            return Lang.S("Не удалось закрыть соединение, код ", "Could not close the connection, code ") + rc;
        }
    }
}
