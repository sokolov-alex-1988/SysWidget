// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace SysWidget
{
    /// <summary>
    /// Сеть по процессам: подписка на события ETW провайдера Microsoft-Windows-Kernel-Network (отправка и приём TCP/UDP,
    /// IPv4 и IPv6) и подсчёт байтов на каждый PID. Работает без драйверов, но создание сеанса ETW требует прав
    /// администратора, поэтому в обычном режиме счётчики недоступны (Running = false). Сеанс запускается, пока открыта вкладка
    /// «Процессы», и обязательно останавливается при закрытии (сеансы реального времени сами не исчезают).
    /// Только для 64-разрядного процесса: структуры ETW разобраны по смещениям x64.
    /// </summary>
    public static class NetEtw
    {
        const string SessionName = "SysWidgetNet";
        static readonly Guid KernelNetwork = new Guid("7DD42A49-5329-4832-8DFD-43D979153A88");
        static readonly Guid DnsClient = new Guid("1C95126E-7EEA-49A9-A3FE-A378B03DDB4D");
        static readonly Guid KernelProcess = new Guid("22FB2CD6-0E7B-422B-A0C7-2FAD1FD0E716");
        static readonly long KpA = BitConverter.ToInt64(new Guid("22FB2CD6-0E7B-422B-A0C7-2FAD1FD0E716").ToByteArray(), 0);
        static readonly long KpB = BitConverter.ToInt64(new Guid("22FB2CD6-0E7B-422B-A0C7-2FAD1FD0E716").ToByteArray(), 8);
        static readonly long KnA = BitConverter.ToInt64(new Guid("7DD42A49-5329-4832-8DFD-43D979153A88").ToByteArray(), 0);
        static readonly long KnB = BitConverter.ToInt64(new Guid("7DD42A49-5329-4832-8DFD-43D979153A88").ToByteArray(), 8);
        static readonly long DnsA = BitConverter.ToInt64(new Guid("1C95126E-7EEA-49A9-A3FE-A378B03DDB4D").ToByteArray(), 0);
        static readonly long DnsB = BitConverter.ToInt64(new Guid("1C95126E-7EEA-49A9-A3FE-A378B03DDB4D").ToByteArray(), 8);

        static readonly object Gate = new object();
        static Dictionary<int, long[]> _tot = new Dictionary<int, long[]>();   // pid → [принято, отправлено]
        static ulong _session;
        static ulong _consumer;
        static Thread _thread;
        static EventCb _cb;                  // ссылка на делегат — иначе его соберёт сборщик мусора
        static bool _exitHooked;
        public static volatile bool Running;
        public static string LastError = "";

        delegate void EventCb(IntPtr eventRecord);

        // ------------------------------------------------------------ WinAPI

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        static extern uint StartTraceW(out ulong handle, string name, IntPtr props);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        static extern uint ControlTraceW(ulong handle, string name, IntPtr props, uint code);
        [DllImport("advapi32.dll")]
        static extern uint EnableTraceEx2(ulong handle, ref Guid provider, uint control, byte level, ulong anyKw, ulong allKw, uint timeout, IntPtr parms);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        static extern ulong OpenTraceW(ref LOGFILE lf);
        [DllImport("advapi32.dll")]
        static extern uint ProcessTrace(ulong[] handles, uint count, IntPtr start, IntPtr end);
        [DllImport("advapi32.dll")]
        static extern uint CloseTrace(ulong handle);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct TZI
        {
            public int Bias;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string StandardName;
            public ushort s1, s2, s3, s4, s5, s6, s7, s8;
            public int StandardBias;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DaylightName;
            public ushort d1, d2, d3, d4, d5, d6, d7, d8;
            public int DaylightBias;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct LOGHEADER
        {
            public uint BufferSize, Version, ProviderVersion, NumberOfProcessors;
            public long EndTime;
            public uint TimerResolution, MaximumFileSize, LogFileMode, BuffersWritten;
            public Guid LogInstanceGuid;
            public IntPtr LoggerName, LogFileName;
            public TZI TimeZone;
            public long BootTime, PerfFreq, StartTime;
            public uint ReservedFlags, BuffersLost;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct TRACEHEADER
        {
            public ushort Size, FieldTypeFlags;
            public uint Version, ThreadId, ProcessId;
            public long TimeStamp;
            public Guid Guid;
            public uint KernelTime, UserTime;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct EVTRACE
        {
            public TRACEHEADER Header;
            public uint InstanceId, ParentInstanceId;
            public Guid ParentGuid;
            public IntPtr MofData;
            public uint MofLength, ClientContext;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct LOGFILE
        {
            [MarshalAs(UnmanagedType.LPWStr)] public string LogFileName;
            [MarshalAs(UnmanagedType.LPWStr)] public string LoggerName;
            public long CurrentTime;
            public uint BuffersRead;
            public uint ProcessTraceMode;
            public EVTRACE CurrentEvent;
            public LOGHEADER LogfileHeader;
            public IntPtr BufferCallback;
            public uint BufferSize, Filled, EventsLost;
            public IntPtr EventCallback;
            public uint IsKernelTrace;
            public IntPtr Context;
        }

        // смещения EVENT_TRACE_PROPERTIES (x64)
        const int PropSize = 120;
        const int OffBufferSize = 0, OffGuid = 24, OffClient = 40, OffFlags = 44, OffBufSize = 48, OffMinBuf = 52, OffMaxBuf = 56,
                  OffMode = 64, OffLoggerName = 116;

        static IntPtr MakeProps(out int total)
        {
            total = PropSize + (SessionName.Length + 1) * 2;
            IntPtr p = Marshal.AllocHGlobal(total);
            for (int i = 0; i < total; i++) Marshal.WriteByte(p, i, 0);
            Marshal.WriteInt32(p, OffBufferSize, total);
            Marshal.WriteInt32(p, OffClient, 1);                 // метки времени QPC
            Marshal.WriteInt32(p, OffFlags, 0x00020000);         // WNODE_FLAG_TRACED_GUID
            Marshal.WriteInt32(p, OffBufSize, 64);               // КБ на буфер
            Marshal.WriteInt32(p, OffMinBuf, 2);
            Marshal.WriteInt32(p, OffMaxBuf, 8);
            Marshal.WriteInt32(p, OffMode, 0x100);               // EVENT_TRACE_REAL_TIME_MODE
            Marshal.WriteInt32(p, OffLoggerName, PropSize);
            return p;
        }

        // ------------------------------------------------------------ запуск и остановка

        static readonly HashSet<string> Owners = new HashSet<string>();

        /// <summary>
        /// Сбор нужен нескольким вкладкам («Процессы», «Сеть»): каждая заявляет о себе по имени, сеанс идёт, пока есть хоть одна
        /// заявка, и останавливается, когда не осталось ни одной. Повторные вызовы с тем же значением безвредны.
        /// </summary>
        public static string Use(string owner, bool on)
        {
            bool any;
            lock (Owners)
            {
                if (on) Owners.Add(owner); else Owners.Remove(owner);
                any = Owners.Count > 0;
            }
            if (any) return Start();
            Stop();
            return "";
        }

        /// <summary>Запустить сбор. Пустая строка — успех (или уже запущено), иначе причина.</summary>
        public static string Start()
        {
            lock (Gate)
            {
                if (Running) return "";
                if (!Environment.Is64BitProcess) return LastError = "32-bit process";
                if (!AdminMode.IsElevated) return LastError = Lang.S("нужны права администратора", "administrator rights are required");
                IntPtr props = IntPtr.Zero;
                try
                {
                    int total;
                    props = MakeProps(out total);
                    uint rc = StartTraceW(out _session, SessionName, props);
                    if (rc == 183)      // сеанс остался от упавшего процесса — останавливаем и пробуем заново
                    {
                        IntPtr stop = MakeProps(out total);
                        ControlTraceW(0, SessionName, stop, 1);
                        Marshal.FreeHGlobal(stop);
                        Marshal.FreeHGlobal(props);
                        props = MakeProps(out total);
                        rc = StartTraceW(out _session, SessionName, props);
                    }
                    if (rc != 0) return LastError = "StartTrace " + rc;

                    Guid g = KernelNetwork;
                    rc = EnableTraceEx2(_session, ref g, 1, 4, ulong.MaxValue, 0, 0, IntPtr.Zero);
                    if (rc != 0) { StopSession(); return LastError = "EnableTrace " + rc; }
                    // DNS-клиент: имена, которые запрашивают процессы (для журнала сети). Не вышло — журнал просто без имён.
                    Guid dg = DnsClient;
                    EnableTraceEx2(_session, ref dg, 1, 5, ulong.MaxValue, 0, 0, IntPtr.Zero);
                    // запуск процессов: имя и путь известны с первой секунды, даже если процесс успел завершиться до разбора события сети
                    Guid kp = KernelProcess;
                    EnableTraceEx2(_session, ref kp, 1, 4, 0x10, 0, 0, IntPtr.Zero);

                    _cb = OnEvent;
                    var lf = new LOGFILE();
                    lf.LoggerName = SessionName;
                    lf.ProcessTraceMode = 0x10000000 | 0x100;     // PROCESS_TRACE_MODE_EVENT_RECORD | REAL_TIME
                    lf.EventCallback = Marshal.GetFunctionPointerForDelegate(_cb);
                    _consumer = OpenTraceW(ref lf);
                    if (_consumer == ulong.MaxValue) { StopSession(); return LastError = "OpenTrace " + Marshal.GetLastWin32Error(); }

                    _tot = new Dictionary<int, long[]>();
                    ulong h = _consumer;
                    _thread = new Thread((ThreadStart)delegate
                    {
                        try { ProcessTrace(new ulong[] { h }, 1, IntPtr.Zero, IntPtr.Zero); }
                        catch (Exception ex) { ErrorLog.Write("etw process", ex); }
                    });
                    _thread.IsBackground = true;
                    _thread.Start();
                    if (!_exitHooked) { _exitHooked = true; AppDomain.CurrentDomain.ProcessExit += delegate { Stop(); }; }
                    Running = true;
                    LastError = "";
                    return "";
                }
                catch (Exception ex)
                {
                    ErrorLog.Write("etw start", ex);
                    try { StopSession(); } catch { }
                    return LastError = ex.Message;
                }
                finally { if (props != IntPtr.Zero) Marshal.FreeHGlobal(props); }
            }
        }

        static void StopSession()
        {
            if (_session == 0) return;
            int total;
            IntPtr p = MakeProps(out total);
            try { ControlTraceW(_session, SessionName, p, 1); }       // EVENT_TRACE_CONTROL_STOP
            finally { Marshal.FreeHGlobal(p); }
            _session = 0;
        }

        public static void Stop()
        {
            Thread t;
            lock (Gate)
            {
                if (!Running && _session == 0) return;
                Running = false;
                try { StopSession(); } catch (Exception ex) { ErrorLog.Write("etw stop", ex); }
                t = _thread;
                _thread = null;
            }
            if (t != null) t.Join(2000);
            lock (Gate)
            {
                if (_consumer != 0 && _consumer != ulong.MaxValue) { try { CloseTrace(_consumer); } catch { } }
                _consumer = 0;
            }
        }

        // ------------------------------------------------------------ события

        static void OnEvent(IntPtr rec)
        {
            try
            {
                int id = (ushort)Marshal.ReadInt16(rec, 40);
                int len = (ushort)Marshal.ReadInt16(rec, 86);
                IntPtr data = Marshal.ReadIntPtr(rec, 96);
                long g1 = Marshal.ReadInt64(rec, 24), g2 = Marshal.ReadInt64(rec, 32);
                if (g1 == DnsA && g2 == DnsB)
                {
                    if (id == 3008 && data != IntPtr.Zero) NetLog.OnDns(Marshal.ReadInt32(rec, 12), data, len);
                    return;
                }
                if (g1 == KpA && g2 == KpB)
                {
                    if (id == 1 && data != IntPtr.Zero) NetLog.OnProcStart(data, len);
                    return;
                }
                if (g1 != KnA || g2 != KnB) return;
                if (data != IntPtr.Zero && len >= 8) NetLog.OnNet(id, data, len);
                bool tx = id == 10 || id == 26 || id == 42 || id == 58;
                bool rx = id == 11 || id == 27 || id == 43 || id == 59;
                if (!tx && !rx) return;
                if (len < 8) return;
                if (data == IntPtr.Zero) return;
                int pid = Marshal.ReadInt32(data, 0);
                long size = (uint)Marshal.ReadInt32(data, 4);
                lock (Gate)
                {
                    long[] a;
                    if (!_tot.TryGetValue(pid, out a)) { a = new long[2]; _tot[pid] = a; }
                    if (rx) a[0] += size; else a[1] += size;
                }
            }
            catch { }
        }

        /// <summary>Накопленные байты по процессам: pid → [принято, отправлено].</summary>
        public static Dictionary<int, long[]> Snapshot()
        {
            lock (Gate)
            {
                var c = new Dictionary<int, long[]>(_tot.Count);
                foreach (KeyValuePair<int, long[]> kv in _tot) c[kv.Key] = new long[] { kv.Value[0], kv.Value[1] };
                return c;
            }
        }
    }
}
