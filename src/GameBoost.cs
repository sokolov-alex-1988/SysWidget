// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace SysWidget
{
    /// <summary>Настройки раздела «Игры»: что делает профиль «Игра» и нужен ли отчёт после игры (games.txt).</summary>
    public static class GameSettings
    {
        static readonly object Gate = new object();
        static bool _loaded;
        static bool _lower, _reduce = true, _tweaks, _report = true;
        static string CfgPath { get { return AppPaths.File_("games.txt"); } }

        static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                if (!File.Exists(CfgPath)) return;
                foreach (string line in File.ReadAllLines(CfgPath, Encoding.UTF8))
                {
                    string[] f = line.Split('\t');
                    if (f.Length < 2) continue;
                    bool on = f[1] != "0";
                    if (f[0] == "LOWER") _lower = on;
                    else if (f[0] == "REDUCE") _reduce = on;
                    else if (f[0] == "TWEAKS") _tweaks = on;
                    else if (f[0] == "REPORT") _report = on;
                }
            }
            catch (Exception ex) { ErrorLog.Write("game settings load", ex); }
        }

        static void Save()
        {
            try
            {
                var sb = new StringBuilder();
                sb.Append("GAMES1\n");
                sb.Append("LOWER\t").Append(_lower ? "1" : "0").Append('\n');
                sb.Append("REDUCE\t").Append(_reduce ? "1" : "0").Append('\n');
                sb.Append("TWEAKS\t").Append(_tweaks ? "1" : "0").Append('\n');
                sb.Append("REPORT\t").Append(_report ? "1" : "0").Append('\n');
                AtomicFile.WriteAllText(CfgPath, sb.ToString());
            }
            catch (Exception ex) { ErrorLog.Write("game settings save", ex); }
        }

        public static bool LowerBackground { get { lock (Gate) { EnsureLoaded(); return _lower; } } }
        public static bool ReduceUpdates { get { lock (Gate) { EnsureLoaded(); return _reduce; } } }
        public static bool ProfileTweaks { get { lock (Gate) { EnsureLoaded(); return _tweaks; } } }
        public static bool ReportEnabled { get { lock (Gate) { EnsureLoaded(); return _report; } } }

        public static void SetLowerBackground(bool on) { lock (Gate) { EnsureLoaded(); _lower = on; Save(); } }
        public static void SetReduceUpdates(bool on) { lock (Gate) { EnsureLoaded(); _reduce = on; Save(); } }
        public static void SetProfileTweaks(bool on) { lock (Gate) { EnsureLoaded(); _tweaks = on; Save(); } }
        public static void SetReportEnabled(bool on) { lock (Gate) { EnsureLoaded(); _report = on; Save(); } }
    }

    /// <summary>
    /// Настройки Windows, которые влияют на игры: Game DVR (фоновая запись Xbox), игровой режим,
    /// аппаратное планирование GPU (HAGS). Чтение — без прав; запись HKCU — напрямую, HKLM — через
    /// помощник с правами администратора. Каждое ручное переключение пишется в «Откат» (ChangeLog).
    /// </summary>
    public static class GameTweaks
    {
        public const string DvrSpec1 = @"HKCU|System\GameConfigStore|GameDVR_Enabled";
        public const string DvrSpec2 = @"HKCU|Software\Microsoft\Windows\CurrentVersion\GameDVR|AppCaptureEnabled";
        public const string ModeSpec = @"HKCU|Software\Microsoft\GameBar|AutoGameModeEnabled";
        public const string HagsSpec = @"HKLM|SYSTEM\CurrentControlSet\Control\GraphicsDrivers|HwSchMode";
        public const string DvrPolicySpec = @"HKLM|SOFTWARE\Policies\Microsoft\Windows\GameDVR|AllowGameDVR";

        static string[] SplitSpec(string spec)
        {
            string[] f = (spec ?? "").Split('|');
            return f.Length == 3 ? f : null;
        }

        static RegistryHive HiveOf(string h)
        {
            return string.Equals(h, "HKLM", StringComparison.OrdinalIgnoreCase) ? RegistryHive.LocalMachine : RegistryHive.CurrentUser;
        }

        /// <summary>Сырое значение DWORD: число строкой или "ABSENT", если значения нет.</summary>
        public static string Raw(string spec)
        {
            string[] f = SplitSpec(spec);
            if (f == null) return "ABSENT";
            try
            {
                using (RegistryKey b = RegistryKey.OpenBaseKey(HiveOf(f[0]), RegistryView.Registry64))
                using (RegistryKey k = b.OpenSubKey(f[1], false))
                {
                    if (k == null) return "ABSENT";
                    object v = k.GetValue(f[2], null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    if (v == null) return "ABSENT";
                    try { return Convert.ToInt32(v, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture); }
                    catch { return "ABSENT"; }
                }
            }
            catch { return "ABSENT"; }
        }

        static int RawInt(string spec, int def)
        {
            string r = Raw(spec);
            int v;
            return int.TryParse(r, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : def;
        }

        public static bool NeedsAdmin(string spec)
        {
            string[] f = SplitSpec(spec);
            return f != null && string.Equals(f[0], "HKLM", StringComparison.OrdinalIgnoreCase);
        }

        static string WriteDword(string spec, int val)
        {
            string[] f = SplitSpec(spec);
            if (f == null) return Lang.S("Неверный формат настройки.", "Bad setting format.");
            try
            {
                if (NeedsAdmin(spec) && !AdminMode.IsElevated)
                    return AdminHelper.RunRegWrite(f[0], f[1], f[2], val);
                using (RegistryKey b = RegistryKey.OpenBaseKey(HiveOf(f[0]), RegistryView.Registry64))
                using (RegistryKey k = b.CreateSubKey(f[1]))
                {
                    if (k == null) return Lang.S("Не удалось открыть раздел реестра.", "Could not open the registry key.");
                    k.SetValue(f[2], val, RegistryValueKind.DWord);
                }
                return "";
            }
            catch (Exception ex)
            {
                ErrorLog.Write("game reg write " + spec, ex);
                return ex.Message;
            }
        }

        static string DeleteValue(string spec)
        {
            string[] f = SplitSpec(spec);
            if (f == null) return Lang.S("Неверный формат настройки.", "Bad setting format.");
            try
            {
                if (NeedsAdmin(spec) && !AdminMode.IsElevated)
                    return AdminHelper.RunRegDelete(f[0], f[1], f[2]);
                using (RegistryKey b = RegistryKey.OpenBaseKey(HiveOf(f[0]), RegistryView.Registry64))
                using (RegistryKey k = b.OpenSubKey(f[1], true))
                {
                    if (k != null) k.DeleteValue(f[2], false);
                }
                return "";
            }
            catch (Exception ex)
            {
                ErrorLog.Write("game reg delete " + spec, ex);
                return ex.Message;
            }
        }

        /// <summary>Вернуть значение реестра для отката: число из prevRaw или удаление, если было ABSENT.</summary>
        public static string RestoreReg(string spec, string prevRaw)
        {
            int v;
            if (prevRaw == "ABSENT") return DeleteValue(spec);
            if (int.TryParse(prevRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return WriteDword(spec, v);
            return Lang.S("Повреждённая запись отката.", "Corrupted undo entry.");
        }

        // ------------------------------------------------------------ Game DVR

        public static bool DvrPolicyBlocked
        {
            get { return RawInt(DvrPolicySpec, 1) == 0; }
        }

        public static bool GameDvrEnabled
        {
            get
            {
                if (DvrPolicyBlocked) return false;
                bool off = RawInt(DvrSpec1, 1) == 0 && RawInt(DvrSpec2, 1) == 0;
                return !off;
            }
        }

        public static string SetGameDvr(bool on, bool log)
        {
            string p1 = Raw(DvrSpec1), p2 = Raw(DvrSpec2);
            int target = on ? 1 : 0;
            bool ch1 = RawInt(DvrSpec1, 1) != target;
            bool ch2 = RawInt(DvrSpec2, 1) != target;
            if (!ch1 && !ch2) return "";
            string err = "";
            if (ch1) err = WriteDword(DvrSpec1, target);
            if (err.Length == 0 && ch2) err = WriteDword(DvrSpec2, target);
            if (err.Length > 0) return err;
            if (log)
                ChangeLog.Record("regpair", on ? Lang.S("Game DVR включена", "Game DVR turned on") : Lang.S("Game DVR выключена", "Game DVR turned off"),
                    Lang.S("Вернуть Game DVR", "Restore Game DVR"), DvrSpec1 + ";;" + DvrSpec2, p1 + "|" + p2);
            return "";
        }

        // ------------------------------------------------------------ игровой режим

        public static bool GameModeEnabled
        {
            get { return RawInt(ModeSpec, 1) != 0; }
        }

        public static string SetGameMode(bool on, bool log)
        {
            string prev = Raw(ModeSpec);
            int target = on ? 1 : 0;
            if (RawInt(ModeSpec, 1) == target) return "";
            string err = WriteDword(ModeSpec, target);
            if (err.Length > 0) return err;
            if (log)
                ChangeLog.Record("reg", on ? Lang.S("Игровой режим Windows включён", "Windows Game Mode turned on") : Lang.S("Игровой режим Windows выключен", "Windows Game Mode turned off"),
                    Lang.S("Вернуть игровой режим", "Restore Game Mode"), ModeSpec, prev);
            return "";
        }

        // ------------------------------------------------------------ HAGS

        public static bool HagsEnabled
        {
            get { return RawInt(HagsSpec, 1) == 2; }
        }

        public static string SetHags(bool on, bool log)
        {
            string prev = Raw(HagsSpec);
            int target = on ? 2 : 1;
            if (RawInt(HagsSpec, 1) == target) return "";
            string err = WriteDword(HagsSpec, target);
            if (err.Length > 0) return err;
            if (log)
                ChangeLog.Record("reg", on ? Lang.S("Аппаратное планирование GPU (HAGS) включено", "Hardware-accelerated GPU scheduling (HAGS) turned on") : Lang.S("Аппаратное планирование GPU (HAGS) выключено", "Hardware-accelerated GPU scheduling (HAGS) turned off"),
                    Lang.S("Вернуть HAGS", "Restore HAGS"), HagsSpec, prev);
            return "";
        }
    }

    /// <summary>Экран: текущее разрешение и частота обновления и максимум, который поддерживает монитор.</summary>
    public sealed class DisplayModeInfo
    {
        public int Width, Height, Hz, Bpp;
        public int MaxHzSameSize;      // максимальная частота при том же разрешении
        public int MaxHzAll;           // максимальная частота любого режима
    }

    /// <summary>Проверка экрана, оверлеев, фоновых программ и временное снижение их приоритета в профиле «Игра».</summary>
    public static class GameBoost
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
            public int dmFields;
            public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
            public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
            public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DEVMODE devMode);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        const int ENUM_CURRENT_SETTINGS = -1;

        public static DisplayModeInfo CurrentDisplay()
        {
            try
            {
                var cur = new DEVMODE();
                cur.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
                if (!EnumDisplaySettings(null, ENUM_CURRENT_SETTINGS, ref cur)) return null;
                var info = new DisplayModeInfo
                {
                    Width = cur.dmPelsWidth, Height = cur.dmPelsHeight,
                    Hz = cur.dmDisplayFrequency, Bpp = cur.dmBitsPerPel,
                    MaxHzSameSize = cur.dmDisplayFrequency, MaxHzAll = cur.dmDisplayFrequency
                };
                for (int i = 0; i < 400; i++)
                {
                    var dm = new DEVMODE();
                    dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
                    if (!EnumDisplaySettings(null, i, ref dm)) break;
                    if (dm.dmDisplayFrequency > info.MaxHzAll) info.MaxHzAll = dm.dmDisplayFrequency;
                    if (dm.dmPelsWidth == cur.dmPelsWidth && dm.dmPelsHeight == cur.dmPelsHeight && dm.dmBitsPerPel == cur.dmBitsPerPel
                        && dm.dmDisplayFrequency > info.MaxHzSameSize) info.MaxHzSameSize = dm.dmDisplayFrequency;
                }
                return info;
            }
            catch { return null; }
        }

        public static string ForegroundProcessName()
        {
            try
            {
                IntPtr h = Native.GetForegroundWindow();
                if (h == IntPtr.Zero) return "";
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (pid == 0) return "";
                using (Process p = Process.GetProcessById((int)pid)) return p.ProcessName;
            }
            catch { return ""; }
        }

        public static string NormName(string s)
        {
            s = (s ?? "").Trim().ToLowerInvariant();
            if (s.EndsWith(".exe", StringComparison.Ordinal)) s = s.Substring(0, s.Length - 4);
            return s;
        }

        static readonly string[][] Overlays =
        {
            new[] { "GameBar", "Xbox Game Bar" }, new[] { "GameBarFTServer", "Xbox Game Bar" }, new[] { "XboxGameBarWidgets", "Xbox Game Bar" },
            new[] { "obs64", "OBS" }, new[] { "obs32", "OBS" },
            new[] { "Discord", "Discord (оверлей, если включён)" },
            new[] { "NVIDIA Overlay", "NVIDIA Overlay" }, new[] { "NVIDIA Share", "NVIDIA Share" },
            new[] { "GameOverlayUI", "Steam Overlay" }, new[] { "RTSS", "RivaTuner (RTSS)" },
            new[] { "RadeonSoftware", "Radeon Software" }, new[] { "AMDRSServ", "AMD Overlay" }
        };

        /// <summary>Найденные среди процессов оверлеи и программы записи (подписи без повторов).</summary>
        public static List<string> FindOverlays(ProcessInfo[] procs)
        {
            var res = new List<string>();
            if (procs == null) return res;
            foreach (ProcessInfo p in procs)
            {
                if (p == null || string.IsNullOrEmpty(p.Name)) continue;
                string n = NormName(p.Name);
                foreach (string[] o in Overlays)
                {
                    if (!string.Equals(n, NormName(o[0]), StringComparison.OrdinalIgnoreCase)) continue;
                    if (!res.Contains(o[1])) res.Add(o[1]);
                }
            }
            return res;
        }

        // ------------------------------------------------------------ приоритет фоновых программ в профиле «Игра»

        /// <summary>Процесс, которому профиль «Игра» снизил приоритет: PID, имя и прежний приоритет.</summary>
        public sealed class BgSaved { public int Pid; public string Name = ""; public ProcessPriorityClass Old; }
        static readonly object BgGate = new object();
        static readonly List<BgSaved> _bgSaved = new List<BgSaved>();
        static int _bgBusy;
        static int _bgEpoch;     // растёт при каждом восстановлении: фоновый поток не понизит приоритет «после выхода»

        public static bool BackgroundLowered { get { lock (BgGate) return _bgSaved.Count > 0; } }

        /// <summary>Копия списка пониженных приоритетов (для сохранения на диск).</summary>
        public static List<BgSaved> SnapshotSaved()
        {
            lock (BgGate)
            {
                var res = new List<BgSaved>();
                foreach (BgSaved b in _bgSaved) res.Add(new BgSaved { Pid = b.Pid, Name = b.Name, Old = b.Old });
                return res;
            }
        }

        /// <summary>Подхватить список из прошлого запуска (после перезапуска виджета во время игры).</summary>
        public static void LoadSaved(List<BgSaved> list)
        {
            if (list == null) return;
            lock (BgGate)
            {
                foreach (BgSaved b in list)
                    if (!_bgSaved.Exists(delegate(BgSaved x) { return x.Pid == b.Pid; })) _bgSaved.Add(b);
            }
        }

        /// <summary>PID процессов, чьё видимое окно занимает весь монитор: игру понижать нельзя, даже если она не на переднем плане.</summary>
        static HashSet<int> FullscreenPids()
        {
            var res = new HashSet<int>();
            try
            {
                Native.EnumWindows(delegate(IntPtr h, IntPtr l)
                {
                    try
                    {
                        if (!Native.IsWindowVisible(h)) return true;
                        Native.RECT r;
                        if (!Native.GetWindowRect(h, out r)) return true;
                        IntPtr mon = Native.MonitorFromWindow(h, Native.MONITOR_DEFAULTTONEAREST);
                        if (mon == IntPtr.Zero) return true;
                        var mi = new Native.MONITORINFO();
                        mi.cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO));
                        if (!Native.GetMonitorInfo(mon, ref mi)) return true;
                        Native.RECT m = mi.rcMonitor;
                        if (r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom)
                        {
                            uint pid;
                            GameBoost.GetWindowThreadProcessId(h, out pid);
                            if (pid > 0) res.Add((int)pid);
                        }
                    }
                    catch { }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            return res;
        }

        /// <summary>Фоновый поток: найти заметные фоновые программы и снизить им приоритет до «ниже обычного».</summary>
        public static void LowerBackgroundAsync()
        {
            if (!GameSettings.LowerBackground) return;
            if (Interlocked.CompareExchange(ref _bgBusy, 1, 0) != 0) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    int epoch;
                    lock (BgGate) { epoch = _bgEpoch; }
                    ProcessInfo[] procs = null;
                    if (FastProcSampler.Supported)
                    {
                        var fs = new FastProcSampler();
                        fs.Sample();
                        Thread.Sleep(450);
                        procs = fs.Sample();
                    }
                    else
                    {
                        var sm = new ProcessSampler();
                        sm.Light = true;
                        sm.Sample();
                        Thread.Sleep(450);
                        procs = sm.Sample();
                    }
                    if (procs == null) return;
                    AutoProfileState st = AutoPilotStore.Profile;
                    if (!string.Equals(st.Active, "game", StringComparison.OrdinalIgnoreCase)) return;
                    string fg = NormName(ForegroundProcessName());
                    string gcur = NormName(GameSessionTracker.CurrentGame);
                    HashSet<int> full = FullscreenPids();
                    Process self = Process.GetCurrentProcess();
                    string selfName = NormName(self.ProcessName);
                    int selfId = self.Id;
                    int lowered = 0;
                    var names = new List<string>();
                    foreach (ProcessInfo p in procs)
                    {
                        if (p == null || string.IsNullOrEmpty(p.Name) || p.Pids == null) continue;
                        string nm = NormName(p.Name);
                        if (nm == selfName || nm == fg || (gcur.Length > 0 && nm == gcur)) continue;
                        if (!ProcessPanel.CanClose(p.Name) || SecurityProcs.IsProtected(p.Name)) continue;
                        if (p.Cpu < 5.0 && p.RamMb < 400) continue;
                        foreach (int pid in p.Pids)
                        {
                            if (pid <= 4 || pid == selfId || lowered >= 4) continue;
                            if (full.Contains(pid)) continue;      // окно во весь экран (игра) — не трогаем
                            try
                            {
                                using (Process pr = Process.GetProcessById(pid))
                                {
                                    if (!string.Equals(pr.ProcessName, p.Name, StringComparison.OrdinalIgnoreCase)) continue;
                                    AutoProfileState nowSt = AutoPilotStore.Profile;
                                    if (!string.Equals(nowSt.Active, "game", StringComparison.OrdinalIgnoreCase)) return;
                                    ProcessPriorityClass old = pr.PriorityClass;
                                    if (old == ProcessPriorityClass.BelowNormal || old == ProcessPriorityClass.Idle) continue;
                                    lock (BgGate) { if (_bgEpoch != epoch) return; }
                                    pr.PriorityClass = ProcessPriorityClass.BelowNormal;
                                    bool keep = false;
                                    lock (BgGate)
                                    {
                                        keep = _bgEpoch == epoch;
                                        if (keep && !_bgSaved.Exists(delegate(BgSaved x) { return x.Pid == pid; }))
                                            _bgSaved.Add(new BgSaved { Pid = pid, Name = pr.ProcessName, Old = old });
                                    }
                                    if (!keep)
                                    {
                                        // профиль уже выключили, пока мы ставили приоритет — сразу возвращаем как было
                                        try { pr.PriorityClass = old; } catch { }
                                        continue;
                                    }
                                    lowered++;
                                    if (!names.Contains(p.Name)) names.Add(p.Name);
                                }
                            }
                            catch { }
                        }
                        if (lowered >= 4) break;
                    }
                    if (lowered > 0)
                    {
                        try { GameProfileState.Save(); } catch { }
                        ActionLog.Add(0, Lang.S("Профиль «Игра»: снижен приоритет фоновым процессам (", "Game profile: background priority lowered (") + lowered + "): " + string.Join(", ", names.ToArray()));
                    }
                }
                catch (Exception ex) { ErrorLog.Write("game lower background", ex); }
                finally { Interlocked.Exchange(ref _bgBusy, 0); }
            });
        }

        /// <summary>Вернуть приоритеты процессов, которым его снижал профиль «Игра». Возвращает число восстановленных.</summary>
        public static int RestoreBackground()
        {
            var list = new List<BgSaved>();
            lock (BgGate) { _bgEpoch++; list.AddRange(_bgSaved); _bgSaved.Clear(); }
            int ok = 0;
            foreach (BgSaved s in list)
            {
                try
                {
                    using (Process p = Process.GetProcessById(s.Pid))
                    {
                        if (!string.Equals(p.ProcessName, s.Name, StringComparison.OrdinalIgnoreCase)) continue;
                        p.PriorityClass = s.Old;
                        ok++;
                    }
                }
                catch { }
            }
            return ok;
        }
    }

    /// <summary>
    /// Что изменил профиль «Игра» (значения реестра до изменения и пониженные приоритеты): хранится в
    /// gameprofile.txt, чтобы откатить изменения даже после сбоя или перезапуска виджета.
    /// </summary>
    public static class GameProfileState
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        // null — это значение профиль не менял
        public static string ModePrev, Dvr1Prev, Dvr2Prev;

        static string FilePath { get { return AppPaths.File_("gameprofile.txt"); } }

        static string Enc(string s) { return s == null ? "-" : s; }
        static string Dec(string s) { return s == "-" ? null : s; }

        public static bool IsEmpty { get { return ModePrev == null && Dvr1Prev == null && Dvr2Prev == null && GameBoost.SnapshotSaved().Count == 0; } }

        public static void Save()
        {
            try
            {
                if (IsEmpty) { Clear(); return; }
                var sb = new StringBuilder();
                sb.Append("GP1\n");
                sb.Append("MODE\t").Append(Enc(ModePrev)).Append('\n');
                sb.Append("DVR1\t").Append(Enc(Dvr1Prev)).Append('\n');
                sb.Append("DVR2\t").Append(Enc(Dvr2Prev)).Append('\n');
                foreach (GameBoost.BgSaved b in GameBoost.SnapshotSaved())
                    sb.Append("BG\t").Append(b.Pid.ToString(Inv)).Append('\t').Append((b.Name ?? "").Replace('\t', ' ')).Append('\t').Append(((int)b.Old).ToString(Inv)).Append('\n');
                AtomicFile.WriteAllText(FilePath, sb.ToString());
            }
            catch (Exception ex) { ErrorLog.Write("game profile state save", ex); }
        }

        public static bool Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return false;
                ModePrev = Dvr1Prev = Dvr2Prev = null;
                var bg = new List<GameBoost.BgSaved>();
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    string[] f = line.Split('\t');
                    if (f.Length < 2) continue;
                    if (f[0] == "MODE") ModePrev = Dec(f[1]);
                    else if (f[0] == "DVR1") Dvr1Prev = Dec(f[1]);
                    else if (f[0] == "DVR2") Dvr2Prev = Dec(f[1]);
                    else if (f[0] == "BG" && f.Length >= 4)
                    {
                        int pid, old;
                        if (int.TryParse(f[1], NumberStyles.Integer, Inv, out pid) && int.TryParse(f[3], NumberStyles.Integer, Inv, out old))
                            bg.Add(new GameBoost.BgSaved { Pid = pid, Name = f[2], Old = (ProcessPriorityClass)old });
                    }
                }
                GameBoost.LoadSaved(bg);
                return true;
            }
            catch (Exception ex) { ErrorLog.Write("game profile state load", ex); return false; }
        }

        public static void Clear()
        {
            ModePrev = Dvr1Prev = Dvr2Prev = null;
            try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch { }
        }

        /// <summary>Вернуть настройки Windows и приоритеты, которые менял профиль «Игра» (каждое значение — к исходному).</summary>
        public static void RestoreAll()
        {
            try
            {
                if (ModePrev != null) { GameTweaks.RestoreReg(GameTweaks.ModeSpec, ModePrev); ModePrev = null; }
                if (Dvr1Prev != null) { GameTweaks.RestoreReg(GameTweaks.DvrSpec1, Dvr1Prev); Dvr1Prev = null; }
                if (Dvr2Prev != null) { GameTweaks.RestoreReg(GameTweaks.DvrSpec2, Dvr2Prev); Dvr2Prev = null; }
            }
            catch (Exception ex) { ErrorLog.Write("game profile state restore", ex); }
            try { GameBoost.RestoreBackground(); } catch (Exception ex) { ErrorLog.Write("game profile bg restore", ex); }
            Clear();
        }

        /// <summary>
        /// При старте виджета: если в файле остались изменения прошлого запуска, а профиль «Игра» уже не активен —
        /// вернуть всё как было. Если профиль активен (виджет перезапустили во время игры) — подхватить, чтобы
        /// откатить при выходе из профиля.
        /// </summary>
        public static void Recover()
        {
            if (!File.Exists(FilePath)) return;
            if (!Load()) return;
            bool game = false;
            try { game = string.Equals(AutoPilotStore.Profile.Active, "game", StringComparison.OrdinalIgnoreCase); } catch { }
            if (game) return;
            RestoreAll();
        }
    }
}
