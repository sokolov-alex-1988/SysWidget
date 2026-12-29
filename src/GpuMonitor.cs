// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace SysWidget
{
    /// <summary>
    /// Температура, частоты и кулер видеокарты — только чтение.
    /// Основной источник — родные библиотеки драйвера: NVIDIA — NVML (nvml.dll), AMD — ADL (atiadlxx.dll).
    /// Дополняет их WDDM (D3DKMT из gdi32.dll, им же пользуется диспетчер задач Windows): через него
    /// температура и частоты читаются, когда вендорский API их не отдаёт (например, GT 710: NVML даёт 0 и N/A).
    /// Своих драйверов не ставит, ничего не меняет и грузит библиотеки только по полному пути.
    /// У встроенной графики (Intel) этих счётчиков обычно нет — значения остаются «нет данных» (−1).
    /// </summary>
    public sealed class GpuMonitor : IDisposable
    {
        const int KindNone = 0, KindNvml = 1, KindAdl = 2;
        int _kind;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        static extern IntPtr LoadLibraryW(string path);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
        static extern IntPtr GetProcAddress(IntPtr module, string procName);

        /// <summary>Адрес функции из загруженной библиотеки; null — функции нет.</summary>
        static T Proc<T>(IntPtr lib, string name) where T : class
        {
            IntPtr p = GetProcAddress(lib, name);
            if (p == IntPtr.Zero) return null;
            try { return (T)(object)Marshal.GetDelegateForFunctionPointer(p, typeof(T)); }
            catch { return null; }
        }

        // ------------------------------------------------------------ NVIDIA NVML

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NvmlInit();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NvmlShutdown();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NvmlGetCount(out uint count);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NvmlGetHandle(uint index, out IntPtr device);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NvmlGetTemp(IntPtr device, int sensor, out uint temp);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NvmlGetClock(IntPtr device, int clockType, out uint mhz);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NvmlGetFan(IntPtr device, out uint pct);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NvmlGetFanV2(IntPtr device, uint fan, out uint pct);

        NvmlShutdown _nvShutdown;
        NvmlGetTemp _nvTemp;
        NvmlGetClock _nvClock, _nvMaxClock;
        NvmlGetFan _nvFan;
        NvmlGetFanV2 _nvFanV2;
        IntPtr _nvDev = IntPtr.Zero;

        bool TryNvml()
        {
            string sys = Environment.SystemDirectory;
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string[] cands =
            {
                Path.Combine(sys, "nvml.dll"),
                Path.Combine(pf, @"NVIDIA Corporation\NVSMI\nvml.dll")
            };
            IntPtr lib = IntPtr.Zero;
            for (int i = 0; i < cands.Length && lib == IntPtr.Zero; i++)
            {
                try { if (File.Exists(cands[i])) lib = LoadLibraryW(cands[i]); }
                catch { }
            }
            if (lib == IntPtr.Zero) return false;

            NvmlInit init = Proc<NvmlInit>(lib, "nvmlInit_v2") ?? Proc<NvmlInit>(lib, "nvmlInit");
            NvmlGetCount count = Proc<NvmlGetCount>(lib, "nvmlDeviceGetCount_v2") ?? Proc<NvmlGetCount>(lib, "nvmlDeviceGetCount");
            NvmlGetHandle handle = Proc<NvmlGetHandle>(lib, "nvmlDeviceGetHandleByIndex_v2") ?? Proc<NvmlGetHandle>(lib, "nvmlDeviceGetHandleByIndex");
            if (init == null || count == null || handle == null) return false;
            if (init() != 0) return false;

            _nvShutdown = Proc<NvmlShutdown>(lib, "nvmlShutdown");
            uint n = 0;
            IntPtr dev = IntPtr.Zero;
            if (count(out n) != 0 || n == 0)
            {
                if (_nvShutdown != null) _nvShutdown();
                return false;
            }
            for (uint i = 0; i < n && i < 8 && dev == IntPtr.Zero; i++)
            {
                IntPtr d;
                if (handle(i, out d) == 0 && d != IntPtr.Zero) dev = d;
            }
            if (dev == IntPtr.Zero)
            {
                if (_nvShutdown != null) _nvShutdown();
                return false;
            }
            _nvDev = dev;
            _nvTemp = Proc<NvmlGetTemp>(lib, "nvmlDeviceGetTemperature");
            _nvClock = Proc<NvmlGetClock>(lib, "nvmlDeviceGetClockInfo");
            _nvMaxClock = Proc<NvmlGetClock>(lib, "nvmlDeviceGetMaxClockInfo");
            _nvFan = Proc<NvmlGetFan>(lib, "nvmlDeviceGetFanSpeed");
            _nvFanV2 = Proc<NvmlGetFanV2>(lib, "nvmlDeviceGetFanSpeed_v2");
            if (_nvTemp == null && _nvClock == null && _nvFan == null)
            {
                if (_nvShutdown != null) _nvShutdown();
                _nvShutdown = null;
                _nvDev = IntPtr.Zero;
                return false;
            }
            return true;
        }

        void FillNvml(SysStats s)
        {
            uint v;
            // NVML_TEMPERATURE_GPU = 0; NVML_CLOCK_GRAPHICS = 0, NVML_CLOCK_MEM = 2
            if (_nvTemp != null && _nvTemp(_nvDev, 0, out v) == 0 && v > 0 && v < 150) s.GpuTempC = v;
            if (_nvClock != null)
            {
                if (_nvClock(_nvDev, 0, out v) == 0 && v > 0 && v < 10000) s.GpuCoreMHz = v;
                if (_nvClock(_nvDev, 2, out v) == 0 && v > 0 && v < 10000) s.GpuMemMHz = v;
            }
            if (_nvMaxClock != null)
            {
                if (_nvMaxClock(_nvDev, 0, out v) == 0 && v > 0 && v < 10000) s.GpuCoreMaxMHz = v;
                if (_nvMaxClock(_nvDev, 2, out v) == 0 && v > 0 && v < 10000) s.GpuMemMaxMHz = v;
            }
            uint f = 0;
            bool ok = false;
            if (_nvFan != null && _nvFan(_nvDev, out f) == 0) ok = true;
            else if (_nvFanV2 != null && _nvFanV2(_nvDev, 0, out f) == 0) ok = true;
            if (ok && f <= 100) s.GpuFanPct = f;
        }

        // ------------------------------------------------------------ AMD ADL

        const int AdlMaxPath = 256;

        [StructLayout(LayoutKind.Sequential)]
        struct ADLAdapterInfo
        {
            public int Size;
            public int AdapterIndex;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = AdlMaxPath)] public string UDID;
            public int BusNumber;
            public int DeviceNumber;
            public int FunctionNumber;
            public int VendorID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = AdlMaxPath)] public string AdapterName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = AdlMaxPath)] public string DisplayName;
            public int Present;
            public int Exist;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = AdlMaxPath)] public string DriverPath;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = AdlMaxPath)] public string DriverPathExt;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = AdlMaxPath)] public string PNPString;
            public int OSDisplayIndex;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ADLTemperature { public int iSize; public int iTemperature; }

        [StructLayout(LayoutKind.Sequential)]
        struct ADLFanSpeedValue { public int iSize; public int iSpeedType; public int iFanSpeed; public int iFlags; }

        [StructLayout(LayoutKind.Sequential)]
        struct ADLPMActivity
        {
            public int iSize;
            public int iEngineClock;
            public int iMemoryClock;
            public int iVddc;
            public int iActivityPercent;
            public int iCurrentPerformanceLevel;
            public int iCurrentBusSpeed;
            public int iCurrentBusLanes;
            public int iMaximumBusLanes;
            public int iReserved;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr AdlMalloc(int size);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int AdlMainControlCreate(AdlMalloc cb, int connectedAdapters, ref IntPtr context);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int AdlMainControlDestroy(IntPtr context);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int AdlNumAdapters(IntPtr context, ref int num);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int AdlAdapterInfoGet(IntPtr context, IntPtr info, int size);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int AdlActiveGet(IntPtr context, int adapterIndex, out int status);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int AdlTempGet(IntPtr context, int adapterIndex, int thermalControllerIndex, ref ADLTemperature temp);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int AdlOdNTempGet(IntPtr context, int adapterIndex, int type, ref int temp);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int AdlActivityGet(IntPtr context, int adapterIndex, ref ADLPMActivity act);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int AdlFanGet(IntPtr context, int adapterIndex, int thermalControllerIndex, ref ADLFanSpeedValue fan);

        // выделитель памяти для ADL: драйвер сам просит буфер через этот колбэк; поле держит делегат живым
        readonly AdlMalloc _adlMalloc = new AdlMalloc(Marshal.AllocHGlobal);
        AdlMainControlDestroy _adlDestroy;
        AdlTempGet _adlTemp;
        AdlOdNTempGet _adlOdNTemp;
        AdlActivityGet _adlActivity;
        AdlFanGet _adlFan;
        IntPtr _adlCtx = IntPtr.Zero;
        int _adlAdapter = -1;

        bool TryAdl()
        {
            string dll = IntPtr.Size == 8 ? "atiadlxx.dll" : "atiadlxy.dll";
            string path = Path.Combine(Environment.SystemDirectory, dll);
            if (!File.Exists(path)) return false;
            IntPtr lib = LoadLibraryW(path);
            if (lib == IntPtr.Zero) return false;

            AdlMainControlCreate create = Proc<AdlMainControlCreate>(lib, "ADL2_Main_Control_Create");
            AdlNumAdapters num = Proc<AdlNumAdapters>(lib, "ADL2_Adapter_NumberOfAdapters_Get");
            AdlAdapterInfoGet infoGet = Proc<AdlAdapterInfoGet>(lib, "ADL2_Adapter_AdapterInfo_Get");
            if (create == null || num == null || infoGet == null) return false;

            IntPtr ctx = IntPtr.Zero;
            if (create(_adlMalloc, 1, ref ctx) != 0 || ctx == IntPtr.Zero) return false;

            int n = 0;
            if (num(ctx, ref n) != 0 || n <= 0 || n > 64) return false;

            int sz = Marshal.SizeOf(typeof(ADLAdapterInfo));
            IntPtr buf = Marshal.AllocHGlobal(sz * n);
            int chosen = -1;
            try
            {
                for (int i = 0; i < n; i++) Marshal.WriteInt32(new IntPtr(buf.ToInt64() + (long)i * sz), sz);
                if (infoGet(ctx, buf, sz * n) == 0)
                {
                    AdlActiveGet activeGet = Proc<AdlActiveGet>(lib, "ADL2_Adapter_Active_Get");
                    int firstAny = -1;
                    for (int i = 0; i < n; i++)
                    {
                        var ai = (ADLAdapterInfo)Marshal.PtrToStructure(new IntPtr(buf.ToInt64() + (long)i * sz), typeof(ADLAdapterInfo));
                        if (ai.Present == 0 || ai.Exist == 0) continue;
                        if (firstAny < 0) firstAny = ai.AdapterIndex;
                        if (activeGet != null)
                        {
                            int st = 0;
                            if (activeGet(ctx, ai.AdapterIndex, out st) == 0 && st != 0) { chosen = ai.AdapterIndex; break; }
                        }
                    }
                    if (chosen < 0) chosen = firstAny;
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
            if (chosen < 0) return false;

            _adlCtx = ctx;
            _adlAdapter = chosen;
            _adlDestroy = Proc<AdlMainControlDestroy>(lib, "ADL2_Main_Control_Destroy");
            _adlTemp = Proc<AdlTempGet>(lib, "ADL2_Overdrive5_Temperature_Get");
            _adlOdNTemp = Proc<AdlOdNTempGet>(lib, "ADL2_OverdriveN_Temperature_Get");
            _adlActivity = Proc<AdlActivityGet>(lib, "ADL2_Overdrive5_CurrentActivity_Get");
            _adlFan = Proc<AdlFanGet>(lib, "ADL2_Overdrive5_FanSpeed_Get");
            return _adlTemp != null || _adlOdNTemp != null || _adlActivity != null || _adlFan != null;
        }

        void FillAdl(SysStats s)
        {
            double temp = -1;
            if (_adlTemp != null)
            {
                var t = new ADLTemperature();
                t.iSize = Marshal.SizeOf(typeof(ADLTemperature));
                if (_adlTemp(_adlCtx, _adlAdapter, 0, ref t) == 0)
                {
                    double c = t.iTemperature / 1000.0;       // миллиградусы
                    if (c > 0 && c < 150) temp = c;
                }
            }
            if (_adlOdNTemp != null)
            {
                // OverdriveN, датчик EDGE (1): миллиградусы; у части новых карт работает, когда Overdrive5 молчит
                int raw = 0;
                if (_adlOdNTemp(_adlCtx, _adlAdapter, 1, ref raw) == 0)
                {
                    double c = raw / 1000.0;
                    if (c > 0 && c < 150) temp = c;
                }
            }
            if (temp > 0) s.GpuTempC = temp;

            if (_adlActivity != null)
            {
                var a = new ADLPMActivity();
                a.iSize = Marshal.SizeOf(typeof(ADLPMActivity));
                if (_adlActivity(_adlCtx, _adlAdapter, ref a) == 0)
                {
                    // частоты в ADL — в единицах 10 кГц (0,01 МГц)
                    if (a.iEngineClock > 0 && a.iEngineClock < 1000000) s.GpuCoreMHz = a.iEngineClock / 100.0;
                    if (a.iMemoryClock > 0 && a.iMemoryClock < 1000000) s.GpuMemMHz = a.iMemoryClock / 100.0;
                }
            }
            if (_adlFan != null)
            {
                var f = new ADLFanSpeedValue();
                f.iSize = Marshal.SizeOf(typeof(ADLFanSpeedValue));
                f.iSpeedType = 1;                              // ADL_DL_FANCTRL_SPEED_TYPE_PERCENT
                if (_adlFan(_adlCtx, _adlAdapter, 0, ref f) == 0 && f.iFanSpeed >= 0 && f.iFanSpeed <= 100)
                    s.GpuFanPct = f.iFanSpeed;
            }
        }

        // ------------------------------------------------------------ NVIDIA NVAPI (температура)

        // NVAPI берётся не через .lib, а через nvapi_QueryInterface (числовой ID функции → адрес).
        // Нужен как запасной источник температуры: у части старых карт (GT 710 на 475.14) NVML отдаёт 0 °C,
        // а NvAPI_GPU_GetThermalSettings читает датчик напрямую у драйвера.
        const uint NvApiIdInitialize = 0x0150E828;
        const uint NvApiIdEnumPhysicalGpus = 0xE5AC921F;
        const uint NvApiIdGetThermalSettings = 0xE3640A56;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate IntPtr NvQueryInterface(uint id);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NvInit();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NvEnumGpus([Out] IntPtr[] handles, out int count);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate int NvGetThermalSettings(IntPtr gpu, int sensorIndex, ref NvThermalSettings settings);

        [StructLayout(LayoutKind.Sequential, Pack = 8)]
        struct NvSensor
        {
            public uint Controller;
            public uint DefaultMinTemp;
            public uint DefaultMaxTemp;
            public uint CurrentTemp;
            public uint Target;          // 1 — GPU, 2 — память, …
        }

        [StructLayout(LayoutKind.Sequential, Pack = 8)]
        struct NvThermalSettings
        {
            public uint Version;
            public uint Count;
            public NvSensor S0, S1, S2;  // 3 датчика по 20 байт; размер = 68
        }

        NvGetThermalSettings _nvApiTherm;
        IntPtr _nvApiGpu = IntPtr.Zero;

        bool TryNvApi()
        {
            string dll = IntPtr.Size == 8 ? "nvapi64.dll" : "nvapi32.dll";
            string path = Path.Combine(Environment.SystemDirectory, dll);
            if (!File.Exists(path)) return false;
            IntPtr lib = LoadLibraryW(path);
            if (lib == IntPtr.Zero) return false;
            IntPtr qi = GetProcAddress(lib, "nvapi_QueryInterface");
            if (qi == IntPtr.Zero) return false;
            NvQueryInterface query;
            try { query = (NvQueryInterface)(object)Marshal.GetDelegateForFunctionPointer(qi, typeof(NvQueryInterface)); }
            catch { return false; }
            IntPtr pInit = query(NvApiIdInitialize);
            IntPtr pEnum = query(NvApiIdEnumPhysicalGpus);
            IntPtr pTherm = query(NvApiIdGetThermalSettings);
            if (pInit == IntPtr.Zero || pEnum == IntPtr.Zero || pTherm == IntPtr.Zero) return false;
            try
            {
                var init = (NvInit)(object)Marshal.GetDelegateForFunctionPointer(pInit, typeof(NvInit));
                if (init() != 0) return false;
                var en = (NvEnumGpus)(object)Marshal.GetDelegateForFunctionPointer(pEnum, typeof(NvEnumGpus));
                var th = (NvGetThermalSettings)(object)Marshal.GetDelegateForFunctionPointer(pTherm, typeof(NvGetThermalSettings));
                var handles = new IntPtr[64];
                int cnt = 0;
                if (en(handles, out cnt) != 0 || cnt <= 0 || handles[0] == IntPtr.Zero) return false;
                _nvApiGpu = handles[0];
                _nvApiTherm = th;
                return true;
            }
            catch { return false; }
        }

        /// <summary>Температура ГП из NVAPI (датчик GPU, при отсутствии — первый разумный); −1 — нет данных.</summary>
        double ReadNvApiTemp()
        {
            if (_nvApiTherm == null || _nvApiGpu == IntPtr.Zero) return -1;
            var ts = new NvThermalSettings();
            ts.Version = (uint)(Marshal.SizeOf(typeof(NvThermalSettings)) | (2 << 16));
            ts.Count = 3;
            if (_nvApiTherm(_nvApiGpu, 15 /* все датчики */, ref ts) != 0) return -1;
            NvSensor[] arr = { ts.S0, ts.S1, ts.S2 };
            int n = (int)Math.Min(ts.Count, (uint)arr.Length);
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < n; i++)
                {
                    if (pass == 0 && arr[i].Target != 1) continue;        // сначала именно датчик GPU
                    if (arr[i].CurrentTemp > 0 && arr[i].CurrentTemp < 150) return arr[i].CurrentTemp;
                }
            return -1;
        }

        // ------------------------------------------------------------ WDDM (D3DKMT, gdi32.dll)

        const int KmtPerfNode = 61;      // KMTQAITYPE_NODEPERFDATA — частота каждого движка
        const int KmtPerfAdapter = 62;   // KMTQAITYPE_ADAPTERPERFDATA — температура, частота памяти, вентилятор
        const int KmtPerfCaps = 63;      // KMTQAITYPE_ADAPTERPERFDATA_CAPS — есть ли датчик (TemperatureMax, MaxFanRPM)

        [StructLayout(LayoutKind.Sequential)]
        struct D3DKMT_ADAPTERINFO
        {
            public uint hAdapter;
            public uint LuidLow;
            public int LuidHigh;
            public uint NumOfSources;
            public int PrecisePresentRegionsPreferred;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct D3DKMT_ENUMADAPTERS2 { public uint NumAdapters; public IntPtr pAdapters; }

        [StructLayout(LayoutKind.Sequential)]
        struct D3DKMT_QUERYADAPTERINFO
        {
            public uint hAdapter;
            public int Type;
            public IntPtr pPrivateDriverData;
            public uint PrivateDriverDataSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct D3DKMT_CLOSEADAPTER { public uint hAdapter; }

        [StructLayout(LayoutKind.Sequential)]
        struct D3DKMT_ADAPTER_PERFDATA
        {
            public uint PhysicalAdapterIndex;
            public ulong MemoryFrequency, MaxMemoryFrequency, MaxMemoryFrequencyOC, MemoryBandwidth, PCIEBandwidth;
            public uint FanRPM, Power, Temperature;
            public byte PowerStateOverride;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct D3DKMT_ADAPTER_PERFDATA_CAPS
        {
            public uint PhysicalAdapterIndex;
            public ulong MaxMemoryBandwidth, MaxPCIEBandwidth;
            public uint MaxFanRPM, TemperatureMax, TemperatureWarning;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct D3DKMT_NODE_PERFDATA
        {
            public uint NodeOrdinal, PhysicalAdapterIndex;
            public ulong Frequency, MaxFrequency, MaxFrequencyOC;
            public uint Voltage, VoltageMax, VoltageMaxOC;
            public ulong MaxTransitionLatency, Reserved;
        }

        [DllImport("gdi32.dll")]
        static extern int D3DKMTEnumAdapters2(ref D3DKMT_ENUMADAPTERS2 pEnum);
        [DllImport("gdi32.dll")]
        static extern int D3DKMTQueryAdapterInfo(ref D3DKMT_QUERYADAPTERINFO pData);
        [DllImport("gdi32.dll")]
        static extern int D3DKMTCloseAdapter(ref D3DKMT_CLOSEADAPTER pData);

        sealed class WddmAdapter
        {
            public uint Handle;
            public bool HasTemp;     // драйвер сообщил TemperatureMax > 0
            public uint MaxFanRpm;   // 0 — обороты не отдаются
        }

        readonly List<WddmAdapter> _wddm = new List<WddmAdapter>();

        static bool KmtQuery<T>(uint handle, int type, ref T data) where T : struct
        {
            int sz = Marshal.SizeOf(typeof(T));
            IntPtr buf = Marshal.AllocHGlobal(sz);
            try
            {
                Marshal.StructureToPtr(data, buf, false);
                var q = new D3DKMT_QUERYADAPTERINFO();
                q.hAdapter = handle;
                q.Type = type;
                q.pPrivateDriverData = buf;
                q.PrivateDriverDataSize = (uint)sz;
                if (D3DKMTQueryAdapterInfo(ref q) != 0) return false;
                data = (T)Marshal.PtrToStructure(buf, typeof(T));
                return true;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        void TryWddm()
        {
            var probe = new D3DKMT_ENUMADAPTERS2();
            D3DKMTEnumAdapters2(ref probe);            // с пустым указателем драйвер возвращает запас под число адаптеров (не факт. число)
            uint n = probe.NumAdapters;
            if (n == 0 || n > 256) return;
            int sz = Marshal.SizeOf(typeof(D3DKMT_ADAPTERINFO));
            IntPtr buf = Marshal.AllocHGlobal(sz * (int)n);
            try
            {
                var q = new D3DKMT_ENUMADAPTERS2();
                q.NumAdapters = n;
                q.pAdapters = buf;
                if (D3DKMTEnumAdapters2(ref q) != 0 || q.NumAdapters == 0) return;
                int cnt = (int)Math.Min(q.NumAdapters, n);
                for (int i = 0; i < cnt; i++)
                {
                    var ai = (D3DKMT_ADAPTERINFO)Marshal.PtrToStructure(new IntPtr(buf.ToInt64() + (long)i * sz), typeof(D3DKMT_ADAPTERINFO));
                    if (ai.hAdapter == 0) continue;
                    var ad = new WddmAdapter();
                    ad.Handle = ai.hAdapter;
                    var caps = new D3DKMT_ADAPTER_PERFDATA_CAPS();
                    if (KmtQuery(ad.Handle, KmtPerfCaps, ref caps))
                    {
                        ad.HasTemp = caps.TemperatureMax > 0;
                        ad.MaxFanRpm = caps.MaxFanRPM;
                    }
                    _wddm.Add(ad);
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        /// <summary>
        /// Дописать только недостающее (в снимке ещё −1): температура (десятые °C), частота памяти и ядра (Гц),
        /// кулер (обороты / максимум). Адаптер с датчиком температуры — основной; если такого нет, берётся первый,
        /// который вообще что-то отдаёт. Частоты ядра — максимум по движкам (узлам) адаптера.
        /// </summary>
        void FillWddm(SysStats s)
        {
            if (_wddm.Count == 0) return;
            double temp = -1, core = -1, coreMax = -1, mem = -1, memMax = -1, fan = -1;
            // сначала адаптеры, где драйвер сам сказал «датчик есть» (caps), затем — любой с разумным значением:
            // у части драйверов caps пустой/нулевой, а Temperature в данных всё равно валидная
            bool gotTemp = false;
            for (int pass = 0; pass < 2 && !gotTemp; pass++)
            {
                for (int i = 0; i < _wddm.Count; i++)
                {
                    WddmAdapter ad = _wddm[i];
                    if (pass == 0 && !ad.HasTemp) continue;
                    var p = new D3DKMT_ADAPTER_PERFDATA();
                    if (!KmtQuery(ad.Handle, KmtPerfAdapter, ref p)) continue;
                    double t = p.Temperature > 0 && p.Temperature <= 1500 ? p.Temperature / 10.0 : -1;
                    double cu = -1, mx = -1;
                    for (uint node = 0; node < 16; node++)
                    {
                        var nd = new D3DKMT_NODE_PERFDATA();
                        nd.NodeOrdinal = node;
                        if (!KmtQuery(ad.Handle, KmtPerfNode, ref nd)) break;
                        if (nd.Frequency == 0 || nd.Frequency > 10000000000UL) continue;      // Гц; больше 10 ГГц — мусор
                        double f = nd.Frequency / 1000000.0;
                        if (f > cu)
                        {
                            cu = f;
                            mx = nd.MaxFrequency > nd.Frequency ? nd.MaxFrequency / 1000000.0 : -1;
                        }
                    }
                    double m = p.MemoryFrequency > 1000000UL && p.MemoryFrequency < 200000000000UL ? p.MemoryFrequency / 1000000.0 : -1;
                    double mm = p.MaxMemoryFrequency > 1000000UL && p.MaxMemoryFrequency < 200000000000UL ? p.MaxMemoryFrequency / 1000000.0 : -1;
                    double fn = -1;
                    if (ad.MaxFanRpm > 0 && p.FanRPM > 0)
                        fn = Math.Max(0, Math.Min(100, Math.Round(p.FanRPM * 100.0 / ad.MaxFanRpm)));
                    if (t <= 0 && cu <= 0 && m <= 0) continue;
                    temp = t; core = cu; coreMax = mx; mem = m; memMax = mm; fan = fn;
                    if (t > 0) { gotTemp = true; break; }
                }
            }
            if (s.GpuTempC <= 0 && temp > 0) s.GpuTempC = temp;
            if (s.GpuCoreMHz <= 0 && core > 0) s.GpuCoreMHz = core;
            if (s.GpuCoreMaxMHz <= 0 && coreMax > 0) s.GpuCoreMaxMHz = coreMax;
            if (s.GpuMemMHz <= 0 && mem > 0) s.GpuMemMHz = mem;
            if (s.GpuMemMaxMHz <= 0 && memMax > 0) s.GpuMemMaxMHz = memMax;
            if (s.GpuFanPct < 0 && fan >= 0) s.GpuFanPct = fan;
        }

        // ------------------------------------------------------------ общее

        public GpuMonitor()
        {
            try { if (TryNvml()) _kind = KindNvml; } catch { _nvDev = IntPtr.Zero; }
            if (_kind == KindNone) { try { if (TryAdl()) _kind = KindAdl; } catch { _adlCtx = IntPtr.Zero; } }
            // WDDM пробуем всегда: он ловит то, чего не дал вендорский API (GT 710: температура 0, частоты N/A)
            try { TryWddm(); } catch { }
            // NVAPI — запасной датчик температуры NVIDIA (тот же драйвер, другой вызов)
            try { TryNvApi(); } catch { _nvApiTherm = null; _nvApiGpu = IntPtr.Zero; }
        }

        /// <summary>Какой источник данных найден: «NVML», «ADL», «WDDM», «NVAPI» и их сочетания; пусто — нет данных.</summary>
        public string Provider
        {
            get
            {
                string v = _kind == KindNvml ? "NVML" : _kind == KindAdl ? "ADL" : "";
                if (_wddm.Count > 0) v = v.Length > 0 ? v + "+WDDM" : "WDDM";
                if (_nvApiTherm != null) v = v.Length > 0 ? v + "+NVAPI" : "NVAPI";
                return v;
            }
        }

        /// <summary>Дописать в снимок температуру, частоты и кулер ГП; чего нет — остаётся −1.</summary>
        public void Fill(SysStats s)
        {
            if (s == null) return;
            try
            {
                if (_kind == KindNvml) FillNvml(s);
                else if (_kind == KindAdl) FillAdl(s);
            }
            catch { }
            try { FillWddm(s); } catch { }
            if (s.GpuTempC <= 0)
            {
                try { double t = ReadNvApiTemp(); if (t > 0) s.GpuTempC = t; }
                catch { }
            }
        }

        public void Dispose()
        {
            try
            {
                if (_kind == KindNvml && _nvShutdown != null) _nvShutdown();
                else if (_kind == KindAdl && _adlDestroy != null && _adlCtx != IntPtr.Zero) _adlDestroy(_adlCtx);
            }
            catch { }
            for (int i = 0; i < _wddm.Count; i++)
            {
                try
                {
                    var c = new D3DKMT_CLOSEADAPTER();
                    c.hAdapter = _wddm[i].Handle;
                    D3DKMTCloseAdapter(ref c);
                }
                catch { }
            }
            _wddm.Clear();
            _nvApiTherm = null;
            _nvApiGpu = IntPtr.Zero;
            _kind = KindNone;
            _nvDev = IntPtr.Zero;
            _adlCtx = IntPtr.Zero;
        }
    }
}
