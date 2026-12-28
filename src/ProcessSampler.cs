// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace SysWidget
{
    /// <summary>Один процесс (или группа одноимённых) в списке «топ».</summary>
    public sealed class ProcessInfo
    {
        public string Name;
        public string Command = "";   // путь к exe («Command» в списке процессов)
        public string User = "";      // учётная запись («User» в списке процессов)
        public double Cpu;      // % от всего процессора
        public double RamMb;    // рабочий набор, МБ
        public double ReadMBs, WriteMBs;   // ввод-вывод процесса, МБ/с (со второго замера)
        public double GpuPct, GpuMb;       // ГП: загрузка и видеопамять (подставляет плашка из SysStats)
        public int Conns;                  // сеть: установленных TCP-соединений (подставляет плашка)
        public List<string> Remotes = new List<string>();   // с кем (адрес:порт), без повторов
        public int Count;       // сколько экземпляров с этим именем
        public List<int> Pids = new List<int>();
    }

    /// <summary>
    /// Быстрый замер процессов для фонового кольца «Чёрного ящика» и поминутного архива: один вызов
    /// NtQuerySystemInformation(SystemProcessInformation) вместо обхода каждого процесса через Process.
    /// Даёт имя, загрузку ЦП, рабочую память и ввод-вывод (те же числа, что ProcessSampler), но занимает
    /// миллисекунды вместо десятков: кольцо можно вести постоянно, не нагружая ядро.
    /// На 32-битной системе отдаёт null — вызывающий код тогда берёт обычный ProcessSampler.
    /// </summary>
    public sealed class FastProcSampler
    {
        [DllImport("ntdll.dll")]
        static extern int NtQuerySystemInformation(int infoClass, IntPtr buf, int len, out int ret);

        const int SystemProcessInformation = 5;
        const int STATUS_INFO_LENGTH_MISMATCH = unchecked((int)0xC0000004);

        // смещения полей SYSTEM_PROCESS_INFORMATION в 64-битной Windows
        const int OffThreads = 0x04;
        const int OffImageName = 0x38;       // UNICODE_STRING: Length, MaxLength, padding, Buffer
        const int OffNameBuffer = 0x40;
        const int OffPid = 0x50;
        const int OffUserTime = 0x28;
        const int OffKernelTime = 0x30;
        const int OffWorkingSet = 0x90;
        const int OffReadTransfer = 0xE8;
        const int OffWriteTransfer = 0xF0;

        readonly Dictionary<int, long[]> _last = new Dictionary<int, long[]>();
        DateTime _lastAt;

        /// <summary>Сколько замеров сделано. Загрузка ЦП и ввод-вывод осмысленны со второго.</summary>
        public int Samples { get; private set; }

        public static bool Supported { get { return IntPtr.Size == 8; } }

        public ProcessInfo[] Sample()
        {
            if (!Supported) return null;
            DateTime now = DateTime.Now;
            double elapsed = _lastAt == DateTime.MinValue ? 0 : (now - _lastAt).TotalSeconds;
            int cores = Environment.ProcessorCount;
            if (cores < 1) cores = 1;

            IntPtr buf = IntPtr.Zero;
            int size = 1 << 20;
            try
            {
                for (int attempt = 0; attempt < 6; attempt++)
                {
                    if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
                    buf = Marshal.AllocHGlobal(size);
                    int ret;
                    int st = NtQuerySystemInformation(SystemProcessInformation, buf, size, out ret);
                    if (st == 0) break;
                    if (st == STATUS_INFO_LENGTH_MISMATCH || ret > size)
                    {
                        size = Math.Max(size * 2, ret + 65536);
                        continue;
                    }
                    return new ProcessInfo[0];
                }
                if (buf == IntPtr.Zero) return new ProcessInfo[0];

                var groups = new Dictionary<string, ProcessInfo>(StringComparer.OrdinalIgnoreCase);
                var next = new Dictionary<int, long[]>();
                int off = 0;
                for (int guard = 0; guard < 20000; guard++)
                {
                    IntPtr p = IntPtr.Add(buf, off);
                    int nextOff = Marshal.ReadInt32(p, 0);
                    int threads = Marshal.ReadInt32(p, OffThreads);
                    int pid = Marshal.ReadInt32(p, OffPid);
                    if (threads > 0 && pid != 0)
                    {
                        int len = (ushort)Marshal.ReadInt16(p, OffImageName);
                        IntPtr nb = Marshal.ReadIntPtr(p, OffNameBuffer);
                        string name = len > 0 && nb != IntPtr.Zero ? Marshal.PtrToStringUni(nb, len / 2) : null;
                        if (string.IsNullOrEmpty(name)) name = pid == 4 ? "System" : "pid " + pid;
                        else if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);

                        long user = Marshal.ReadInt64(p, OffUserTime);
                        long kern = Marshal.ReadInt64(p, OffKernelTime);
                        long total = user + kern;
                        long ws = Marshal.ReadInt64(p, OffWorkingSet);
                        long rd = Marshal.ReadInt64(p, OffReadTransfer);
                        long wr = Marshal.ReadInt64(p, OffWriteTransfer);

                        double cpu = 0, rdMb = 0, wrMb = 0;
                        long[] prev;
                        if (elapsed > 0.05 && _last.TryGetValue(pid, out prev))
                        {
                            double dt = (total - prev[0]) / 10000000.0;
                            if (dt > 0) cpu = dt / elapsed / cores * 100.0;
                            if (rd >= prev[1]) rdMb = (rd - prev[1]) / elapsed / 1048576.0;
                            if (wr >= prev[2]) wrMb = (wr - prev[2]) / elapsed / 1048576.0;
                        }
                        next[pid] = new[] { total, rd, wr };

                        ProcessInfo g;
                        if (!groups.TryGetValue(name, out g))
                        {
                            g = new ProcessInfo { Name = name };
                            groups[name] = g;
                        }
                        g.Cpu += cpu;
                        g.RamMb += ws / 1048576.0;
                        g.ReadMBs += rdMb;
                        g.WriteMBs += wrMb;
                        g.Count++;
                        g.Pids.Add(pid);
                    }
                    if (nextOff <= 0) break;
                    off += nextOff;
                }
                _last.Clear();
                foreach (KeyValuePair<int, long[]> kv in next) _last[kv.Key] = kv.Value;
                _lastAt = now;
                Samples++;
                var res = new ProcessInfo[groups.Count];
                groups.Values.CopyTo(res, 0);
                return res;
            }
            catch { return new ProcessInfo[0]; }
            finally { if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf); }
        }
    }

    /// <summary>
    /// Замер списка процессов. Загрузка ЦП процессом — это прирост его
    /// процессорного времени между двумя замерами, поделённый на прошедшее
    /// время и число ядер: так же считает диспетчер задач. Драйверов не нужно,
    /// всё через обычные счётчики процесса; защищённые процессы просто
    /// пропускаются (доступ к ним запрещён без прав администратора).
    ///
    /// Класс не потокобезопасен: вызывать Sample по одному, из любого потока.
    /// </summary>
    public sealed class ProcessSampler
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetProcessIoCounters(IntPtr h, out Native.IO_COUNTERS c);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr h);

        const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        readonly Dictionary<int, TimeSpan> _last = new Dictionary<int, TimeSpan>();
        // накопленные байты чтения и записи процесса при прошлом замере
        readonly Dictionary<int, ulong[]> _lastIo = new Dictionary<int, ulong[]>();
        DateTime _lastAt;

        /// <summary>Сколько замеров сделано. Загрузка ЦП осмысленна со второго.</summary>
        public int Samples { get; private set; }

        /// <summary>
        /// Облегчённый замер для фонового кольца «Чёрного ящика»: не читаются путь к exe и учётная запись
        /// (это лишние открытия процессов и токенов на каждый процесс каждые 3 секунды).
        /// </summary>
        public bool Light;

        public ProcessInfo[] Sample()
        {
            DateTime now = DateTime.Now;
            double elapsed = _lastAt == DateTime.MinValue ? 0 : (now - _lastAt).TotalSeconds;
            int cores = Environment.ProcessorCount;
            if (cores < 1) cores = 1;

            var groups = new Dictionary<string, ProcessInfo>(StringComparer.OrdinalIgnoreCase);
            var next = new Dictionary<int, TimeSpan>();
            var nextIo = new Dictionary<int, ulong[]>();

            Process[] all;
            try { all = Process.GetProcesses(); }
            catch { return new ProcessInfo[0]; }

            for (int i = 0; i < all.Length; i++)
            {
                Process p = all[i];
                try
                {
                    int pid = p.Id;
                    if (pid == 0) continue;                  // «Простой» процесс

                    string name = p.ProcessName;
                    double mem = p.WorkingSet64 / 1048576.0;
                    // защищённые процессы (антивирусы, EDR) не открываем вообще: самозащита считает любое
                    // открытие процесса на запись подозрительным — путь и пользователя у них тоже не читаем
                    bool sec = SecurityProcs.IsProtected(name);
                    string cmdPath = Light || sec ? "" : ProcPath(pid);
                    string userName = Light || sec ? "" : ProcUser(pid);

                    double cpu = 0;
                    TimeSpan pt;
                    if (TryTotal(p, out pt))
                    {
                        next[pid] = pt;
                        TimeSpan prev;
                        // при первом замере прироста нет — показываем 0
                        if (elapsed > 0.05 && _last.TryGetValue(pid, out prev))
                        {
                            double s = (pt - prev).TotalSeconds;
                            if (s > 0) cpu = s / elapsed / cores * 100.0;
                        }
                    }

                    // ввод-вывод: прирост накопленных байтов между замерами. Считается ВЕСЬ
                    // ввод-вывод процесса (файлы, сеть, каналы): точный дисковый учёт по
                    // процессам без прав администратора недоступен.
                    double rd = 0, wr = 0;
                    ulong[] io;
                    // защищённые процессы не открываем: их самозащита считает это атакой,
                    // а I/O всё равно недоступен. PID 4 (System) тоже пропускаем.
                    if (pid > 4 && !sec && TryIo(pid, out io))
                    {
                        nextIo[pid] = io;
                        ulong[] prevIo;
                        if (elapsed > 0.05 && _lastIo.TryGetValue(pid, out prevIo))
                        {
                            if (io[0] >= prevIo[0]) rd = (io[0] - prevIo[0]) / elapsed / 1048576.0;
                            if (io[1] >= prevIo[1]) wr = (io[1] - prevIo[1]) / elapsed / 1048576.0;
                        }
                    }

                    ProcessInfo g;
                    if (!groups.TryGetValue(name, out g))
                    {
                        g = new ProcessInfo();
                        g.Name = name;
                        groups[name] = g;
                    }
                    g.Cpu += cpu;
                    g.RamMb += mem;
                    g.ReadMBs += rd;
                    g.WriteMBs += wr;
                    if (g.Command.Length == 0 && cmdPath.Length > 0) g.Command = cmdPath;
                    if (g.User.Length == 0 && userName.Length > 0) g.User = userName;
                    g.Count++;
                    g.Pids.Add(pid);
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }

            _lastIo.Clear();
            foreach (KeyValuePair<int, ulong[]> kv in nextIo) _lastIo[kv.Key] = kv.Value;
            _last.Clear();
            foreach (KeyValuePair<int, TimeSpan> kv in next) _last[kv.Key] = kv.Value;
            _lastAt = now;
            Samples++;

            var res = new ProcessInfo[groups.Count];
            groups.Values.CopyTo(res, 0);
            return res;
        }

        static bool TryIo(int pid, out ulong[] io)
        {
            io = null;
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return false;           // чужой защищённый процесс
            try
            {
                Native.IO_COUNTERS c;
                if (!GetProcessIoCounters(h, out c)) return false;
                io = new ulong[] { c.ReadTransferCount, c.WriteTransferCount };
                return true;
            }
            finally { CloseHandle(h); }
        }

        static bool TryTotal(Process p, out TimeSpan t)
        {
            t = TimeSpan.Zero;
            try { t = p.TotalProcessorTime; return true; }
            catch { return false; }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder sb, ref int size);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool OpenProcessToken(IntPtr h, uint access, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool GetTokenInformation(IntPtr token, int cls, IntPtr buf, int len, out int ret);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool LookupAccountSid(string sys, IntPtr sid, StringBuilder name, ref int nameLen, StringBuilder domain, ref int domLen, out int use);

        /// <summary>Полный путь к exe процесса; пусто — нет доступа (защищённый процесс).</summary>
        static string ProcPath(int pid)
        {
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return "";
            try
            {
                var sb = new StringBuilder(1024);
                int size = sb.Capacity;
                return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : "";
            }
            catch { return ""; }
            finally { CloseHandle(h); }
        }

        /// <summary>Имя учётной записи процесса (без домена); пусто — нет доступа.</summary>
        static string ProcUser(int pid)
        {
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return "";
            try
            {
                IntPtr tok;
                if (!OpenProcessToken(h, 0x0008, out tok)) return "";
                try
                {
                    int len = 0;
                    GetTokenInformation(tok, 1, IntPtr.Zero, 0, out len);
                    if (len <= 0) return "";
                    IntPtr buf = Marshal.AllocHGlobal(len);
                    try
                    {
                        if (!GetTokenInformation(tok, 1, buf, len, out len)) return "";
                        IntPtr sid = Marshal.ReadIntPtr(buf);
                        var name = new StringBuilder(256);
                        var dom = new StringBuilder(256);
                        int nl = name.Capacity, dl = dom.Capacity, use;
                        if (!LookupAccountSid(null, sid, name, ref nl, dom, ref dl, out use)) return "";
                        return name.ToString();
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
                finally { CloseHandle(tok); }
            }
            catch { return ""; }
            finally { CloseHandle(h); }
        }
    }
}
