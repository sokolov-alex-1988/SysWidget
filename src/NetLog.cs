// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;

namespace SysWidget
{
    /// <summary>Один «разговор» процесса с удалённым адресом: TCP-соединение или поток UDP, с суммой байтов и состоянием.</summary>
    public sealed class FlowRow
    {
        public long Id;
        public DateTime Start, Last;
        public int Pid;
        public string Name = "", Path = "";
        public string Proto = "TCP";
        public int Family = 4;
        public string LocalAddr = "", RemoteAddr = "";
        public int LocalPort, RemotePort;
        public bool Inbound;              // соединение принято (accept), а не открыто самим процессом
        public long Tx, Rx;               // отправлено / принято байт
        public int Status;                // 0 — идёт, 1 — закрыто
        public bool Earlier;              // соединение открыто до начала записи (открытия мы не видели)
        public bool NewProc;              // процесс впервые вышел в сеть с начала записи
        public string Domain = "";        // имя, которое процессы запрашивали у DNS для этого адреса (заполняется при снимке)

        public string Remote { get { return (Family == 6 ? "[" + RemoteAddr + "]" : RemoteAddr) + ":" + RemotePort; } }
        public string Local { get { return (Family == 6 ? "[" + LocalAddr + "]" : LocalAddr) + ":" + LocalPort; } }
        public bool External { get { return NetRow.IsExternalAddr(RemoteAddr); } }
    }

    /// <summary>Запрос имени к DNS (одинаковые запросы одного процесса складываются в одну строку со счётчиком).</summary>
    public sealed class DnsRow
    {
        public long Id;
        public DateTime First, Last;
        public int Pid;
        public string Name = "", Path = "";
        public string Domain = "";
        public int Type;
        public uint Status;
        public string Answer = "";
        public int Count = 1;

        public string TypeText
        {
            get
            {
                switch (Type)
                {
                    case 1: return "A";
                    case 2: return "NS";
                    case 5: return "CNAME";
                    case 6: return "SOA";
                    case 12: return "PTR";
                    case 15: return "MX";
                    case 16: return "TXT";
                    case 28: return "AAAA";
                    case 33: return "SRV";
                    case 65: return "HTTPS";
                    default: return Type.ToString(CultureInfo.InvariantCulture);
                }
            }
        }

        public bool Failed { get { return Status == 9003 || Status == 1460 || Status == 9705; } }       // не найдено или нет ответа

        public string StatusText
        {
            get
            {
                if (Status == 0) return Lang.S("ответ получен", "answered");
                if (Status == 9003) return Lang.S("имя не найдено", "name not found");
                if (Status == 9501) return Lang.S("записей нет", "no records");
                if (Status == 1460 || Status == 9705) return Lang.S("нет ответа", "timeout");
                return Lang.S("ошибка ", "error ") + Status;
            }
        }
    }

    /// <summary>
    /// Журнал сети: что процессы открывали, принимали и закрывали (события ETW Microsoft-Windows-Kernel-Network) и какие имена
    /// они запрашивали у DNS (Microsoft-Windows-DNS-Client). Хранится только в памяти (последние события), на диск не пишется.
    /// Запись идёт, пока работает сеанс ETW (открыта вкладка «Сеть» или «Процессы», нужны права администратора).
    /// Разбор по смещениям структур x64 (как в NetEtw); порты в событиях лежат в сетевом порядке байтов.
    /// </summary>
    public static class NetLog
    {
        const int MaxFlows = 20000, MaxDns = 5000, MaxDomains = 30000;

        static readonly object Gate = new object();
        static readonly List<FlowRow> Flows = new List<FlowRow>();
        static readonly Dictionary<string, FlowRow> Active = new Dictionary<string, FlowRow>();
        static readonly List<DnsRow> Dns = new List<DnsRow>();
        static readonly Dictionary<string, DnsRow> DnsKey = new Dictionary<string, DnsRow>();
        static readonly Dictionary<string, string> IpDomain = new Dictionary<string, string>();   // адрес → имя из ответов DNS
        static readonly HashSet<string> Seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<int, string[]> Procs = new Dictionary<int, string[]>();      // pid → [имя, путь]
        static long _next = 1;
        static bool _seeded;

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool QueryFullProcessImageNameW(IntPtr h, int flags, StringBuilder sb, ref int size);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr h);

        // ------------------------------------------------------------ процессы

        static string[] ProcOf(int pid)
        {
            string[] r;
            lock (Procs) { if (Procs.TryGetValue(pid, out r)) return r; }
            string name = null, path = null;
            if (pid == 0) name = "System Idle Process";
            else if (pid == 4) name = "System";
            else
            {
                IntPtr h = OpenProcess(0x1000, false, pid);       // PROCESS_QUERY_LIMITED_INFORMATION
                if (h != IntPtr.Zero)
                {
                    try
                    {
                        var sb = new StringBuilder(1024);
                        int size = sb.Capacity;
                        if (QueryFullProcessImageNameW(h, 0, sb, ref size)) path = sb.ToString();
                    }
                    finally { CloseHandle(h); }
                }
                if (path != null) name = System.IO.Path.GetFileName(path);
                else
                {
                    try { using (Process p = Process.GetProcessById(pid)) name = p.ProcessName + ".exe"; } catch { }
                }
            }
            if (name == null) name = "PID " + pid;
            r = new string[] { name, path ?? "" };
            lock (Procs)
            {
                if (Procs.Count > 4000) Procs.Clear();
                Procs[pid] = r;
            }
            return r;
        }

        static Dictionary<string, string> _devices;

        /// <summary>«\Device\HarddiskVolume3\…» → «C:\…»</summary>
        static string DosPath(string nt)
        {
            if (nt.Length > 0 && nt[0] != '\\') return nt;
            if (_devices == null)
            {
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (char c = 'A'; c <= 'Z'; c++)
                {
                    var sb = new StringBuilder(512);
                    if (QueryDosDeviceW(c + ":", sb, sb.Capacity) != 0) map[sb.ToString()] = c + ":";
                }
                _devices = map;
            }
            foreach (KeyValuePair<string, string> kv in _devices)
                if (nt.StartsWith(kv.Key + "\\", StringComparison.OrdinalIgnoreCase)) return kv.Value + nt.Substring(kv.Key.Length);
            return nt;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern uint QueryDosDeviceW(string name, StringBuilder target, int max);

        /// <summary>Событие Kernel-Process «процесс запущен»: PID, время, родитель, сеанс, флаги, повышение, SID, путь к файлу.</summary>
        public static void OnProcStart(IntPtr data, int len)
        {
            if (len < 64) return;
            int pid = Marshal.ReadInt32(data, 0);
            int off = 60;                       // после PID, номеров последовательности, времён, родителя, сеанса, флагов, повышения и SID уровня целостности
            string img = WStr(data, ref off, len);
            if (img.Length == 0) return;
            string path = DosPath(img);
            string name = System.IO.Path.GetFileName(path);
            if (name.Length == 0) return;
            lock (Procs)
            {
                if (Procs.Count > 4000) Procs.Clear();
                Procs[pid] = new string[] { name, path };
            }
        }

        /// <summary>Запомнить, какие процессы уже были в сети к началу записи, — «новыми» считаются только появившиеся позже.</summary>
        public static void Seed(IEnumerable<string> keys)
        {
            lock (Gate)
            {
                foreach (string k in keys) if (!string.IsNullOrEmpty(k)) Seen.Add(k);
                _seeded = true;
            }
        }

        // ------------------------------------------------------------ события ядра

        static int Port(int raw) { return ((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF); }

        static string Addr(IntPtr data, int off, bool v6)
        {
            var b = new byte[v6 ? 16 : 4];
            Marshal.Copy(new IntPtr(data.ToInt64() + off), b, 0, b.Length);
            return new IPAddress(b).ToString();
        }

        /// <summary>Событие Kernel-Network: id — номер события, data — его данные (PID, размер, адреса, порты).</summary>
        public static void OnNet(int id, IntPtr data, int len)
        {
            bool udp, v6, tx = false, rx = false, connect = false, accept = false, close = false;
            switch (id)
            {
                case 10: udp = false; v6 = false; tx = true; break;
                case 11: udp = false; v6 = false; rx = true; break;
                case 12: udp = false; v6 = false; connect = true; break;
                case 13: udp = false; v6 = false; close = true; break;
                case 15: udp = false; v6 = false; accept = true; break;
                case 26: udp = false; v6 = true; tx = true; break;
                case 27: udp = false; v6 = true; rx = true; break;
                case 28: udp = false; v6 = true; connect = true; break;
                case 29: udp = false; v6 = true; close = true; break;
                case 31: udp = false; v6 = true; accept = true; break;
                case 42: udp = true; v6 = false; tx = true; break;
                case 43: udp = true; v6 = false; rx = true; break;
                case 58: udp = true; v6 = true; tx = true; break;
                case 59: udp = true; v6 = true; rx = true; break;
                default: return;
            }
            int need = v6 ? 44 : 20;
            if (len < need || data == IntPtr.Zero) return;

            int pid = Marshal.ReadInt32(data, 0);
            long size = (uint)Marshal.ReadInt32(data, 4);
            string raddr, laddr;
            int rport, lport;
            if (v6)
            {
                raddr = Addr(data, 8, true); laddr = Addr(data, 24, true);
                rport = Port((ushort)Marshal.ReadInt16(data, 40)); lport = Port((ushort)Marshal.ReadInt16(data, 42));
            }
            else
            {
                raddr = Addr(data, 8, false); laddr = Addr(data, 12, false);
                rport = Port((ushort)Marshal.ReadInt16(data, 16)); lport = Port((ushort)Marshal.ReadInt16(data, 18));
            }
            if (udp && rx)
            {
                // у принятых UDP-пакетов адреса записаны «как в пакете»: отправитель — это удалённая сторона
                string ta = raddr; raddr = laddr; laddr = ta;
                int tp = rport; rport = lport; lport = tp;
            }
            string proto = udp ? "UDP" : "TCP";
            string key = proto + "|" + pid + "|" + raddr + "|" + rport + "|" + lport;
            DateTime now = DateTime.Now;

            lock (Gate)
            {
                FlowRow f;
                Active.TryGetValue(key, out f);
                if (close)
                {
                    if (f != null) { f.Status = 1; f.Last = now; Active.Remove(key); }
                    return;
                }
                if (connect || accept)
                {
                    if (f != null) { f.Status = 1; Active.Remove(key); }
                    f = NewFlow(pid, proto, v6, laddr, lport, raddr, rport, accept, now);
                    Active[key] = f;
                    return;
                }
                if (f == null)
                {
                    f = NewFlow(pid, proto, v6, laddr, lport, raddr, rport, false, now);
                    f.Earlier = !udp;
                    if (udp) f.Inbound = rx;
                    Active[key] = f;
                }
                if (rx) f.Rx += size; else if (tx) f.Tx += size;
                f.Last = now;
            }
        }

        static FlowRow NewFlow(int pid, string proto, bool v6, string laddr, int lport, string raddr, int rport, bool inbound, DateTime now)
        {
            string[] p = ProcOf(pid);
            var f = new FlowRow();
            f.Id = _next++;
            f.Start = now; f.Last = now;
            f.Pid = pid; f.Name = p[0]; f.Path = p[1];
            f.Proto = proto; f.Family = v6 ? 6 : 4;
            f.LocalAddr = laddr; f.LocalPort = lport; f.RemoteAddr = raddr; f.RemotePort = rport;
            f.Inbound = inbound;
            if (_seeded && pid > 4)
            {
                string who = p[1].Length > 0 ? p[1] : p[0];
                if (Seen.Add(who)) f.NewProc = true;
            }
            Flows.Add(f);
            if (Flows.Count > MaxFlows + 2000)
            {
                int cut = Flows.Count - MaxFlows;
                for (int i = 0; i < cut; i++) { FlowRow o = Flows[i]; if (o.Status == 0) Active.Remove(KeyOf(o)); }
                Flows.RemoveRange(0, cut);
            }
            return f;
        }

        static string KeyOf(FlowRow f) { return f.Proto + "|" + f.Pid + "|" + f.RemoteAddr + "|" + f.RemotePort + "|" + f.LocalPort; }

        // ------------------------------------------------------------ DNS

        static string WStr(IntPtr data, ref int off, int len)
        {
            int start = off;
            while (off + 1 < len && Marshal.ReadInt16(data, off) != 0) off += 2;
            string s = Marshal.PtrToStringUni(new IntPtr(data.ToInt64() + start), (off - start) / 2);
            off += 2;
            return s ?? "";
        }

        /// <summary>Событие DNS-клиента 3008 «запрос завершён»: имя, тип, параметры, код результата, строка ответов.</summary>
        public static void OnDns(int pid, IntPtr data, int len)
        {
            if (data == IntPtr.Zero || len < 24) return;
            int off = 0;
            string name = WStr(data, ref off, len);
            if (name.Length == 0 || off + 16 > len) return;
            int type = Marshal.ReadInt32(data, off); off += 4;
            off += 8;                                                    // QueryOptions
            uint status = (uint)Marshal.ReadInt32(data, off); off += 4;
            string results = off < len ? WStr(data, ref off, len) : "";
            name = name.TrimEnd('.');

            var ips = new List<string>();
            var shown = new StringBuilder();
            foreach (string part in results.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string t = part.Trim();
                int sp = t.LastIndexOf(' ');
                string tok = sp >= 0 ? t.Substring(sp + 1) : t;
                IPAddress ip;
                if (IPAddress.TryParse(tok, out ip)) ips.Add(ip.ToString());
                if (shown.Length > 0) shown.Append("; ");
                shown.Append(t.StartsWith("type:", StringComparison.OrdinalIgnoreCase) ? tok : t);
            }
            DateTime now = DateTime.Now;
            string[] p = ProcOf(pid);
            string key = pid + "|" + name.ToLowerInvariant() + "|" + type;
            lock (Gate)
            {
                if (type != 12)                       // для PTR имя — это сам адрес, в домены не заносим
                    foreach (string ip in ips)
                    {
                        if (IpDomain.Count > MaxDomains) IpDomain.Clear();
                        IpDomain[ip] = name;
                    }
                DnsRow d;
                if (DnsKey.TryGetValue(key, out d))
                {
                    d.Count++; d.Last = now; d.Status = status;
                    if (shown.Length > 0) d.Answer = shown.ToString();
                    return;
                }
                d = new DnsRow();
                d.Id = _next++;
                d.First = now; d.Last = now; d.Pid = pid; d.Name = p[0]; d.Path = p[1];
                d.Domain = name; d.Type = type; d.Status = status; d.Answer = shown.ToString();
                Dns.Add(d);
                DnsKey[key] = d;
                if (Dns.Count > MaxDns + 500)
                {
                    int cut = Dns.Count - MaxDns;
                    for (int i = 0; i < cut; i++) DnsKey.Remove(Dns[i].Pid + "|" + Dns[i].Domain.ToLowerInvariant() + "|" + Dns[i].Type);
                    Dns.RemoveRange(0, cut);
                }
            }
        }

        /// <summary>Сколько записей журнала помечено как новые процессы (без копирования всего списка).</summary>
        public static int CountNewProcs()
        {
            lock (Gate)
            {
                int n = 0;
                for (int i = 0; i < Flows.Count; i++) if (Flows[i].NewProc) n++;
                return n;
            }
        }

        // ------------------------------------------------------------ чтение

        /// <summary>Копия журнала соединений; UDP-потоки без обмена дольше 30 с считаются закрытыми. Имена доменов подставляются из ответов DNS.</summary>
        public static List<FlowRow> FlowSnapshot()
        {
            lock (Gate)
            {
                DateTime now = DateTime.Now;
                var idle = new List<string>();
                foreach (KeyValuePair<string, FlowRow> kv in Active)
                {
                    FlowRow f = kv.Value;
                    double age = (now - f.Last).TotalSeconds;
                    if ((f.Proto == "UDP" && age > 30) || age > 900) { f.Status = 1; idle.Add(kv.Key); }
                }
                foreach (string k in idle) Active.Remove(k);
                foreach (FlowRow f in Flows)
                {
                    if (f.Domain.Length > 0) continue;
                    string dom;
                    if (IpDomain.TryGetValue(f.RemoteAddr, out dom)) f.Domain = dom;
                }
                return new List<FlowRow>(Flows);
            }
        }

        public static List<DnsRow> DnsSnapshot()
        {
            lock (Gate) return new List<DnsRow>(Dns);
        }

        public static void Clear()
        {
            lock (Gate)
            {
                Flows.Clear(); Active.Clear(); Dns.Clear(); DnsKey.Clear();
            }
        }
    }
}
