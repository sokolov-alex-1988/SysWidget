// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.IO;
using System.Runtime.InteropServices;

namespace SysWidget
{
    /// <summary>
    /// Температура, частоты и кулер видеокарты — только чтение, через родные библиотеки драйвера:
    /// NVIDIA — NVML (nvml.dll), AMD — ADL (atiadlxx.dll / atiadlxy.dll). Своих драйверов не ставит,
    /// ничего не меняет и грузит библиотеки только по полному пути из System32 (или папки NVIDIA NVSMI).
    /// У встроенной графики (Intel) таких счётчиков нет — значения остаются «нет данных» (−1).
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

        // ------------------------------------------------------------ общее

        public GpuMonitor()
        {
            try { if (TryNvml()) { _kind = KindNvml; return; } } catch { _nvDev = IntPtr.Zero; }
            try { if (TryAdl()) { _kind = KindAdl; return; } } catch { _adlCtx = IntPtr.Zero; }
            _kind = KindNone;
        }

        /// <summary>Какой источник данных найден: «NVML», «ADL» или пусто (нет данных).</summary>
        public string Provider { get { return _kind == KindNvml ? "NVML" : _kind == KindAdl ? "ADL" : ""; } }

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
        }

        public void Dispose()
        {
            try
            {
                if (_kind == KindNvml && _nvShutdown != null) _nvShutdown();
                else if (_kind == KindAdl && _adlDestroy != null && _adlCtx != IntPtr.Zero) _adlDestroy(_adlCtx);
            }
            catch { }
            _kind = KindNone;
            _nvDev = IntPtr.Zero;
            _adlCtx = IntPtr.Zero;
        }
    }
}
