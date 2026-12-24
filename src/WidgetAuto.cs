// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;

namespace SysWidget
{
    /// <summary>
    /// Движок «Правил» и профилей: проверяет правила «условие (или два условия И/ИЛИ) → действие»
    /// на каждом замере и выполняет действия готовыми средствами виджета (питание, уведомления, очистка,
    /// чёрный ящик, завершение/приоритет/приостановка процесса, закрытие соединений, снимок установки,
    /// брандмауэр, запуск программы, частота обновления, профили). Всё локально.
    /// </summary>
    public sealed partial class Widget
    {
        [StructLayout(LayoutKind.Sequential)]
        struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        static readonly HashSet<string> AutoProtected = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "System", "Idle", "Registry", "Memory Compression", "Secure System", "MemCompression",
            "csrss", "wininit", "winlogon", "services", "lsass", "lsm", "smss", "svchost", "explorer",
            "dwm", "fontdrvhost", "sihost", "ctfmon", "conhost", "lsaiso", "MsMpEng", "NisSrv", "SysWidget"
        };

        bool _apStarted;
        DateTime _apLastTick = DateTime.MinValue;
        readonly Dictionary<string, DateTime> _apAbove = new Dictionary<string, DateTime>();
        readonly Dictionary<string, DateTime> _apCool = new Dictionary<string, DateTime>();
        readonly Dictionary<string, bool> _apProcPrev = new Dictionary<string, bool>();
        readonly Dictionary<string, bool> _apStatePrev = new Dictionary<string, bool>();
        readonly Dictionary<string, DateTime> _apWinSeen = new Dictionary<string, DateTime>();
        readonly Dictionary<string, int> _apTimeDay = new Dictionary<string, int>();
        readonly List<DateTime> _apFireWin = new List<DateTime>();
        DateTime _apThrottleNote = DateTime.MinValue;

        // кэши редких источников для условий
        DateTime _apWinRefresh = DateTime.MinValue;
        DateTime _apSmartAt = DateTime.MinValue;
        int _apSmartTemp = -1, _apSmartWear = -1;
        DateTime _apWifiAt = DateTime.MinValue;
        bool _apWifiUp;
        string _apWifiName = "";

        void StartAutoPilot()
        {
            if (_apStarted) return;
            _apStarted = true;
            try { AutoPilotStore.Load(); } catch (Exception ex) { ErrorLog.Write("autopilot start", ex); }
            InstallWatch.AutoDone += delegate(string msg)
            {
                try
                {
                    if (_win != null) _win.Dispatcher.BeginInvoke((Action)delegate { if (_win != null) ShowNote(msg); });
                }
                catch { }
            };
            Watchdog.Notified += delegate(string msg)
            {
                try
                {
                    if (_win != null) _win.Dispatcher.BeginInvoke((Action)delegate { if (_win != null) ShowNote(msg); });
                }
                catch { }
            };
            SystemWatch.Notified += delegate(string msg)
            {
                try
                {
                    if (_win != null) _win.Dispatcher.BeginInvoke((Action)delegate { if (_win != null) ShowNote(msg); });
                }
                catch { }
            };
            try { Watchdog.Start(); } catch (Exception ex) { ErrorLog.Write("watchdog start", ex); }
            try { SystemWatch.Start(); } catch (Exception ex) { ErrorLog.Write("syswatch start", ex); }
            try { WebPanel.InitOnStart(); } catch (Exception ex) { ErrorLog.Write("webpanel init", ex); }
            try { EnergyReport.WarmUp(); } catch (Exception ex) { ErrorLog.Write("energy warmup", ex); }
            UpdateImpact.Notified += delegate(string msg)
            {
                try { NotifyUser(msg); } catch { }
            };
            try { UpdateImpact.Init(); } catch (Exception ex) { ErrorLog.Write("update impact init", ex); }
        }

        public void NotifyUser(string msg)
        {
            try { if (_win != null) ShowNote(msg); } catch { }
        }

        bool _safeNoticeShown;

        void SafeModeNotice()
        {
            if (_safeNoticeShown) return;
            _safeNoticeShown = true;
            if (!string.IsNullOrEmpty(SafeMode.Notice)) NotifyUser(SafeMode.Notice);
        }

        /// <summary>Автопереключение профиля питания: на батарее — «Экономия», при возврате на сеть — обратно.</summary>
        void AutoEnergyTransition(int dir)
        {
            if (!EnergyReport.AutoProfiles) return;
            try
            {
                AutoProfileState st = AutoPilotStore.Profile;
                if (dir == 0 && !string.Equals(st.Active, "economy", StringComparison.OrdinalIgnoreCase)) ApplyAutoProfile("economy");
                else if (dir == 1 && string.Equals(st.Active, "economy", StringComparison.OrdinalIgnoreCase)) ExitAutoProfile();
            }
            catch (Exception ex) { ErrorLog.Write("energy profile", ex); }
        }

        void AutoPilotTick(SysStats s)
        {
            if (!_apStarted || s == null) return;
            DateTime now = DateTime.Now;
            if (_apLastTick != DateTime.MinValue && (now - _apLastTick).TotalMilliseconds < 900) return;
            _apLastTick = now;

            ProcSnap snap = BlackBox.LastProcSnap();
            try { InstallWatch.AutoTick(snap); } catch (Exception ex) { ErrorLog.Write("installwatch auto", ex); }

            List<AutoRule> rules;
            try { rules = AutoPilotStore.Snapshot(); } catch { return; }
            if (rules == null || rules.Count == 0) return;

            bool needEvents = false, needSmart = false, needWifi = false;
            foreach (AutoRule r in rules)
            {
                if (!r.Enabled) continue;
                if (r.Cond == "win_event" || r.Cond2 == "win_event") needEvents = true;
                if (r.Cond == "smart_temp" || r.Cond == "smart_wear" || r.Cond2 == "smart_temp" || r.Cond2 == "smart_wear") needSmart = true;
                if (r.Cond == "wifi" || r.Cond2 == "wifi") needWifi = true;
            }
            if (needEvents && (now - _apWinRefresh).TotalMinutes >= 5 && !WinEvents.Busy)
            {
                _apWinRefresh = now;
                try { WinEvents.Run(null); } catch { }
            }
            if (needSmart && (now - _apSmartAt).TotalSeconds >= 45) AutoRefreshSmart(now);
            if (needWifi && (now - _apWifiAt).TotalSeconds >= 8) AutoRefreshWifi(now);

            foreach (AutoRule r in rules)
            {
                if (!r.Enabled) continue;
                try
                {
                    if (!AutoDayOk(r, now)) continue;
                    if (!AutoLimitOk(r, now)) continue;
                    if (AutoCondMet(r, s, snap, now) && AutoCoolOk(r, now)) AutoPilotFire(r);
                }
                catch (Exception ex) { ErrorLog.Write("autopilot rule " + r.Cond + "/" + r.Action, ex); }
            }
        }

        // ------------------------------------------------------------ редкие источники

        void AutoRefreshSmart(DateTime now)
        {
            _apSmartAt = now;
            int temp = -1, wear = -1;
            try
            {
                if (AdminHelper.Connected)
                {
                    Hardware hw = Hardware.Current;
                    List<DiskInfo> disks = hw != null && hw.AllDisks != null && hw.AllDisks.Count > 0 ? hw.AllDisks : (hw != null ? hw.Disks : null);
                    if (disks != null)
                        foreach (DiskInfo d in disks)
                        {
                            DiskReliability rel = AdminHelper.GetDisk(d.Index);
                            if (rel == null) continue;
                            if (rel.TempC > temp) temp = rel.TempC;
                            if (rel.WearPct > wear) wear = rel.WearPct;
                        }
                }
            }
            catch (Exception ex) { ErrorLog.Write("autopilot smart", ex); }
            _apSmartTemp = temp;
            _apSmartWear = wear;
        }

        void AutoRefreshWifi(DateTime now)
        {
            _apWifiAt = now;
            bool up = false; string name = "";
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    IPInterfaceProperties ip = ni.GetIPProperties();
                    bool has = false;
                    foreach (UnicastIPAddressInformation u in ip.UnicastAddresses)
                        if (u.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
                            && !u.Address.ToString().StartsWith("169.254.") && !u.Address.ToString().StartsWith("127.")) { has = true; break; }
                    if (!has) continue;
                    up = true;
                    name = (ni.Name + " " + ni.Description).Trim();
                    break;
                }
            }
            catch { }
            _apWifiUp = up;
            _apWifiName = name;
        }

        // ------------------------------------------------------------ условия

        static double AutoNum(string s, double def)
        {
            if (string.IsNullOrEmpty(s)) return def;
            double v;
            if (double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            if (double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            return def;
        }

        bool AutoThreshold(string key, double val, double limit, bool below, int sec, DateTime now)
        {
            bool met = below ? val <= limit : val >= limit;
            if (!met) { _apAbove.Remove(key); return false; }
            DateTime since;
            if (!_apAbove.TryGetValue(key, out since)) { _apAbove[key] = now; since = now; }
            return (now - since).TotalSeconds >= Math.Max(0, sec);
        }

        bool AutoCoolOk(AutoRule r, DateTime now)
        {
            if (r.Last > DateTime.MinValue && (now - r.Last).TotalSeconds < 3) return false;
            DateTime last;
            if (_apCool.TryGetValue(r.Id, out last) && (now - last).TotalSeconds < Math.Max(5, r.Cooldown)) return false;
            return true;
        }

        static bool AutoDayOk(AutoRule r, DateTime now)
        {
            string d = r.Days ?? "";
            if (d.Length == 0) return true;
            if (d == "wd") return now.DayOfWeek >= DayOfWeek.Monday && now.DayOfWeek <= DayOfWeek.Friday;
            if (d == "we") return now.DayOfWeek == DayOfWeek.Saturday || now.DayOfWeek == DayOfWeek.Sunday;
            int mask;
            if (!int.TryParse(d, NumberStyles.Integer, CultureInfo.InvariantCulture, out mask)) return true;
            int idx = (int)now.DayOfWeek;                 // Вс=0
            int bit = idx == 0 ? 6 : idx - 1;             // Пн=0..Вс=6
            return (mask & (1 << bit)) != 0;
        }

        static bool AutoLimitOk(AutoRule r, DateTime now)
        {
            if (r.MaxDay <= 0) return true;
            int day = now.Year * 10000 + now.Month * 100 + now.Day;
            if (r.Day != day) { r.Day = day; r.DayCount = 0; }
            return r.DayCount < r.MaxDay;
        }

        bool AutoCondMet(AutoRule r, SysStats s, ProcSnap snap, DateTime now)
        {
            bool c1 = AutoCheck(r, false, r.Cond, r.CondArg, r.Sec, s, snap, now);
            if (string.IsNullOrEmpty(r.Cond2)) return c1;
            bool c2 = AutoCheck(r, true, r.Cond2, r.CondArg2, r.Sec2, s, snap, now);
            return r.Join == "or" ? (c1 || c2) : (c1 && c2);
        }

        bool AutoCheck(AutoRule r, bool second, string cond, string arg, int sec, SysStats s, ProcSnap snap, DateTime now)
        {
            string key = r.Id + (second ? "#2" : "");
            double limit = AutoNum(arg, 0);
            switch (cond)
            {
                case "cpu": return AutoThreshold(key, s.Cpu, limit, false, sec, now);
                case "ram": return AutoThreshold(key, s.RamPct, limit, false, sec, now);
                case "disk": return AutoThreshold(key, s.DiskPct, limit, false, sec, now);
                case "gpu": return s.HasGpu && AutoThreshold(key, s.Gpu, limit, false, sec, now);
                case "net": return AutoThreshold(key, s.NetRxMBs + s.NetTxMBs, limit, false, sec, now);
                case "free_ram": return AutoThreshold(key, 100.0 - s.RamPct, limit, true, sec, now);
                case "smart_temp": return _apSmartTemp >= 0 && AutoThreshold(key, _apSmartTemp, limit, false, sec, now);
                case "smart_wear": return _apSmartWear >= 0 && AutoThreshold(key, _apSmartWear, limit, false, sec, now);
                case "proc_start":
                case "proc_end":
                {
                    if (snap == null || snap.Names == null || snap.Names.Count == 0) return false;
                    string nm = AutoBare(arg);
                    if (nm.Length == 0) return false;
                    bool present = snap.Names.Contains(nm);
                    bool prev;
                    if (!_apProcPrev.TryGetValue(key, out prev)) { _apProcPrev[key] = present; return false; }
                    _apProcPrev[key] = present;
                    if (cond == "proc_start" && present && !prev) return true;
                    if (cond == "proc_end" && !present && prev) return true;
                    return false;
                }
                case "time":
                {
                    string want = (arg ?? "").Trim();
                    string cur = now.ToString("HH:mm", CultureInfo.InvariantCulture);
                    if (want != cur) return false;
                    int day = now.Year * 10000 + now.Month * 100 + now.Day;
                    int last;
                    if (_apTimeDay.TryGetValue(key, out last) && last == day) return false;
                    _apTimeDay[key] = day;
                    return true;
                }
                case "idle":
                {
                    double mins = AutoIdleMinutes();
                    return mins >= Math.Max(1, limit);
                }
                case "battery":
                {
                    try
                    {
                        System.Windows.Forms.PowerStatus ps = System.Windows.Forms.SystemInformation.PowerStatus;
                        float pc = ps.BatteryLifePercent;
                        if (pc < 0 || pc > 1.0f) return false;
                        return AutoThreshold(key, pc * 100.0, limit, true, sec, now);
                    }
                    catch { return false; }
                }
                case "win_event":
                    return AutoWinEvent(key, arg ?? "", now);
                case "wifi":
                {
                    string a = (arg ?? "").Trim();
                    bool want;
                    if (a.Length == 0 || string.Equals(a, "on", StringComparison.OrdinalIgnoreCase)) want = _apWifiUp;
                    else if (string.Equals(a, "off", StringComparison.OrdinalIgnoreCase)) want = !_apWifiUp;
                    else want = _apWifiUp && _apWifiName.IndexOf(a, StringComparison.OrdinalIgnoreCase) >= 0;
                    return AutoEdge(key, want);
                }
                case "ac":
                {
                    string a = (arg ?? "").Trim().ToLowerInvariant();
                    bool want = a == "off" || a.IndexOf("бат") >= 0;      // true — хотим «от батареи»
                    bool onAc = true;
                    try { onAc = System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online; }
                    catch { }
                    return AutoEdge(key, want ? !onAc : onAc);
                }
            }
            return false;
        }

        bool AutoEdge(string key, bool state)
        {
            bool prev;
            if (!_apStatePrev.TryGetValue(key, out prev)) { _apStatePrev[key] = state; return false; }
            _apStatePrev[key] = state;
            return state && !prev;
        }

        bool AutoWinEvent(string key, string kind, DateTime now)
        {
            List<WinEvent> items = WinEvents.Items;
            DateTime seen;
            if (!_apWinSeen.TryGetValue(key, out seen)) { _apWinSeen[key] = now; return false; }
            bool matched = false;
            if (items != null && items.Count > 0)
            {
                foreach (WinEvent ev in items)
                {
                    if (ev == null || ev.Time <= seen) continue;
                    if (AutoEventMatch(kind, ev)) { matched = true; break; }
                }
            }
            _apWinSeen[key] = now;
            return matched;
        }

        static bool AutoEventMatch(string kind, WinEvent ev)
        {
            kind = (kind ?? "").Trim().ToLowerInvariant();
            if (kind.Length == 0 || kind == "any") return true;
            if (kind == "crash") return ev.Cat == WinEvents.CatApp;
            if (kind == "reboot") return ev.Cat == WinEvents.CatReboot;
            if (kind == "disk") return ev.Cat == WinEvents.CatDisk;
            if (kind == "service") return ev.Cat == WinEvents.CatService;
            if (kind == "hardware") return ev.Cat == WinEvents.CatHardware;
            return false;
        }

        static double AutoIdleMinutes()
        {
            try
            {
                var li = new LASTINPUTINFO();
                li.cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO));
                if (!GetLastInputInfo(ref li)) return 0;
                uint idle = unchecked((uint)Environment.TickCount) - li.dwTime;
                return idle / 60000.0;
            }
            catch { return 0; }
        }

        static string AutoBare(string n)
        {
            n = (n ?? "").Trim();
            if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 4);
            return n;
        }

        // ------------------------------------------------------------ действие

        void AutoPilotFire(AutoRule r)
        {
            DateTime now = DateTime.Now;
            // защита от самозацикливания: не более 20 действий в минуту на все правила
            while (_apFireWin.Count > 0 && (now - _apFireWin[0]).TotalSeconds > 60) _apFireWin.RemoveAt(0);
            if (_apFireWin.Count >= 20)
            {
                if ((now - _apThrottleNote).TotalMinutes >= 5)
                {
                    _apThrottleNote = now;
                    try { AlertLog.Add(1, Lang.S("Правила: слишком много срабатываний подряд — правила приостановлены на минуту", "Rules: too many actions in a row — rules paused for a minute")); } catch { }
                    ShowNote(Lang.S("Правила: слишком много срабатываний подряд — пауза", "Rules: too many actions in a row — pausing"));
                }
                return;
            }
            _apFireWin.Add(now);
            _apCool[r.Id] = now;
            if (r.MaxDay > 0) r.DayCount++;

            string what = r.Name;
            try
            {
                switch (r.Action)
                {
                    case "notify":
                        ShowNote(Lang.S("Правила: ", "Rules: ") + what);
                        break;
                    case "power":
                        AutoPowerSet(r.ActionArg);
                        break;
                    case "kill":
                        AutoPilotKill(r.ActionArg);
                        break;
                    case "blackbox":
                    {
                        string sum = BlackBox.CaptureRecent();
                        ShowNote(Lang.S("Правила: снят отчёт «Чёрного ящика»", "Rules: black box report captured")
                            + (sum != null ? " — " + sum : ""));
                        break;
                    }
                    case "cleanup":
                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            long freed = 0; int deleted = 0;
                            try { DiskCleaner.Result res = DiskCleaner.CleanSafe(); freed = res.Freed; deleted = res.Deleted; }
                            catch (Exception ex) { ErrorLog.Write("autopilot cleanup", ex); }
                            try
                            {
                                if (_win != null) _win.Dispatcher.BeginInvoke((Action)delegate
                                {
                                    ShowNote(Lang.S("Правила: очистка — удалено файлов ", "Rules: cleanup — files deleted ") + deleted
                                        + Lang.S(", освобождено ", ", freed ") + DiskCleaner.Size(freed));
                                });
                            }
                            catch { }
                        });
                        break;
                    case "run":
                        if (!string.IsNullOrEmpty(r.ActionArg))
                        {
                            // при работе с правами администратора запускаем через проводник, чтобы программа
                            // не получила права администратора молча вместе с виджетом
                            string rexe, rargs;
                            DelayedStart.Split(r.ActionArg.Trim(), out rexe, out rargs);
                            string rdir = "";
                            try { rdir = Path.GetDirectoryName(rexe); } catch { }
                            string rerr = Utils.StartProgram(rexe, rargs, rdir);
                            if (rerr.Length > 0) ErrorLog.Write("autopilot run " + r.ActionArg, new Exception(rerr));
                        }
                        break;
                    case "quiet_on":
                        _alerts.QuietOn = true; _alerts.Save(_alertsFile);
                        break;
                    case "quiet_off":
                        _alerts.QuietOn = false; _alerts.Save(_alertsFile);
                        break;
                    case "alerts_on":
                        AlertsEnabled = true;
                        break;
                    case "alerts_off":
                        AlertsEnabled = false;
                        break;
                    case "freq":
                    {
                        int ms = (int)Math.Round(AutoNum(r.ActionArg, 0));
                        if (ms >= 100 && ms <= 5000) SetUpdateMs(ms);
                        break;
                    }
                    case "profile":
                    {
                        // правило включает профиль, а не переключает его: повторное срабатывание
                        // (раз в Cooldown) не должно выключать уже активный профиль
                        string want = (r.ActionArg ?? "").Trim().ToLowerInvariant();
                        if (want.Length > 0)
                        {
                            AutoProfileState pcur = AutoPilotStore.Profile;
                            if (!string.Equals(pcur.Active, want, StringComparison.OrdinalIgnoreCase)) ApplyAutoProfile(r.ActionArg);
                        }
                        break;
                    }
                    case "prio_low":
                        AutoPilotLowerPriority(r.ActionArg);
                        break;
                    case "suspend":
                        AutoPilotSuspend(r.ActionArg, true);
                        break;
                    case "resume":
                        AutoPilotSuspend(r.ActionArg, false);
                        break;
                    case "close_conn":
                        AutoPilotCloseConnections(r.ActionArg);
                        break;
                    case "snapshot":
                        InstallWatch.TakeBefore(null);
                        ShowNote(Lang.S("Правила: снят снимок состояния «Наблюдения за установкой»", "Rules: install-watch state snapshot taken"));
                        break;
                    case "fw_block":
                        AutoPilotFirewallBlock(r.ActionArg);
                        break;
                    case "svc_stop":
                        AutoPilotServiceStop(r.ActionArg);
                        break;
                    case "auto_off":
                        AutoPilotDisableStartup(r.ActionArg);
                        break;
                }
            }
            catch (Exception ex) { ErrorLog.Write("autopilot action " + r.Action, ex); }

            r.Fired++;
            r.Last = DateTime.Now;
            try { AutoPilotStore.Touch(r); } catch { }
            try { AlertLog.Add(1, Lang.S("Правила: ", "Rules: ") + what); } catch { }
        }

        bool AutoPilotSafeProc(string bare, out int selfPid)
        {
            selfPid = Process.GetCurrentProcess().Id;
            if (bare.Length == 0) return false;
            string self = Process.GetCurrentProcess().ProcessName;
            if (string.Equals(bare, self, StringComparison.OrdinalIgnoreCase)) return false;
            if (AutoProtected.Contains(bare)) return false;
            if (SecurityProcs.IsProtected(bare + ".exe")) return false;
            return true;
        }

        void AutoPilotKill(string name)
        {
            string bare = AutoBare(name);
            int selfPid;
            if (!AutoPilotSafeProc(bare, out selfPid)) return;
            Process[] ps;
            try { ps = Process.GetProcessesByName(bare); } catch { return; }
            var pids = new List<int>();
            foreach (Process p in ps)
            {
                try { if (p.Id != selfPid) pids.Add(p.Id); }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }
            SysActions.KillPids(pids);
        }

        void AutoPilotLowerPriority(string name)
        {
            string bare = AutoBare(name);
            int selfPid;
            if (!AutoPilotSafeProc(bare, out selfPid)) return;
            Process[] ps;
            try { ps = Process.GetProcessesByName(bare); } catch { return; }
            foreach (Process p in ps)
            {
                try { if (p.Id != selfPid && p.PriorityClass != ProcessPriorityClass.Idle) p.PriorityClass = ProcessPriorityClass.BelowNormal; }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }
        }

        void AutoPilotSuspend(string name, bool suspend)
        {
            string bare = AutoBare(name);
            int selfPid;
            if (!AutoPilotSafeProc(bare, out selfPid)) return;
            Process[] ps;
            try { ps = Process.GetProcessesByName(bare); } catch { return; }
            var pids = new List<int>();
            foreach (Process p in ps)
            {
                try { if (p.Id != selfPid) pids.Add(p.Id); }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }
            SysActions.SuspendPids(pids, suspend);
        }

        void AutoPilotCloseConnections(string name)
        {
            string bare = AutoBare(name);
            if (bare.Length == 0) return;
            int closed = 0, failed = 0;
            try
            {
                foreach (NetRow row in NetTable.Read())
                {
                    if (row == null || row.Proto != "TCP" || row.State != 5) continue;
                    if (!string.Equals(AutoBare(row.Name), bare, StringComparison.OrdinalIgnoreCase)) continue;
                    if (NetTable.Close(row).Length == 0) closed++; else failed++;
                }
            }
            catch (Exception ex) { ErrorLog.Write("autopilot close_conn", ex); }
            if (closed + failed > 0)
                AlertLog.Add(1, Lang.S("Правила: закрыто соединений ", "Rules: connections closed ") + closed
                    + (failed > 0 ? Lang.S(", не удалось ", ", failed ") + failed : "") + " (" + bare + ")");
        }

        void AutoPilotFirewallBlock(string name)
        {
            string arg = (name ?? "").Trim();
            if (arg.Length == 0) return;
            string path = arg;
            if (!File.Exists(path))
            {
                string bare = AutoBare(arg);
                try
                {
                    foreach (Process p in Process.GetProcessesByName(bare))
                    {
                        try { path = p.MainModule.FileName; } catch { }
                        try { p.Dispose(); } catch { }
                        if (!string.IsNullOrEmpty(path) && File.Exists(path)) break;
                    }
                }
                catch { }
            }
            string err = File.Exists(path) ? FwBlock.Block(path) : Lang.S("Файл программы не найден.", "The program file was not found.");
            if (err != null) { ShowNote(Lang.S("Правила: брандмауэр — ", "Rules: firewall — ") + err); return; }
            string rule = null;
            try
            {
                string full = FwBlock.Normalize(path);
                foreach (FwBlockRow row in FwBlock.List())
                    if (string.Equals(FwBlock.Normalize(row.Program), full, StringComparison.OrdinalIgnoreCase)) { rule = row.Name; break; }
            }
            catch { }
            if (rule != null)
                ChangeLog.Record("fwblock", Lang.S("Брандмауэр: заблокирована программа ", "Firewall: blocked ") + Path.GetFileName(path),
                    Lang.S("Разблокировать ", "Unblock ") + Path.GetFileName(path), rule, "");
            ShowNote(Lang.S("Правила: программа заблокирована в брандмауэре — ", "Rules: program blocked in the firewall — ") + Path.GetFileName(path));
        }

        /// <summary>Переключить план питания по ключу (high / balanced / saver) или по GUID/имени.</summary>
        void AutoPowerSet(string arg)
        {
            AutoPowerSet(arg, true);
        }

        void AutoPowerSet(string arg, bool log)
        {
            arg = (arg ?? "").Trim();
            if (arg.Length == 0) return;
            try
            {
                string done = Lang.S("Правила: план питания ", "Rules: power plan ");
                string undo = Lang.S("Вернуть план питания ", "Restore power plan ");
                Guid g;
                if (Guid.TryParse(arg, out g))
                {
                    if (log) SysActions.SetPowerPlan(g, done, undo); else PowerPlan.Set(g);
                    return;
                }
                List<PowerScheme> list = PowerPlan.List();
                Guid act = PowerPlan.Active();
                string key = arg.ToLowerInvariant();
                Guid pick = Guid.Empty;
                foreach (PowerScheme s in list)
                {
                    string n = (s.Name ?? "").ToLowerInvariant();
                    if (key == "high" || key == "game" || key == "производительность" || key == "игра")
                    {
                        if (n.Contains("high") || n.Contains("высок") || n.Contains("performance") || n.Contains("производительн")) pick = s.Id;
                    }
                    else if (key == "saver" || key == "economy" || key == "экономия")
                    {
                        if (n.Contains("saver") || n.Contains("эконом")) pick = s.Id;
                    }
                    else if (key == "balanced" || key == "work" || key == "сбалансированная" || key == "работа")
                    {
                        if (n.Contains("balanced") || n.Contains("сбаланс")) pick = s.Id;
                    }
                    else if (n == key || n.Contains(key)) pick = s.Id;
                }
                if (pick != Guid.Empty && pick != act)
                {
                    if (log) SysActions.SetPowerPlan(pick, done, undo); else PowerPlan.Set(pick);
                }
            }
            catch (Exception ex) { ErrorLog.Write("autopilot power", ex); }
        }

        void AutoPilotServiceStop(string name)
        {
            string svc = (name ?? "").Trim();
            if (svc.Length == 0 || AutoProtectedServices.Contains(svc)) return;
            int code = SysActions.StopService(svc);
            if (code == 0) SysActions.RecordServiceStopped(svc, svc, "");
            else { try { AlertLog.Add(1, Lang.S("Правила: не удалось остановить службу ", "Rules: could not stop the service ") + svc + " (" + code + ")"); } catch { } }
        }

        static readonly HashSet<string> AutoProtectedServices = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "RpcSs", "RpcEptMapper", "DcomLaunch", "LSM", "SamSs", "PlugPlay", "Power", "ProfSvc", "CoreMessagingRegistrar",
            "BrokerInfrastructure", "SystemEventsBroker", "TimeBrokerSvc", "nsi", "UserManager", "gpsvc", "Schedule", "EventLog"
        };

        void AutoPilotDisableStartup(string arg)
        {
            string[] f = (arg ?? "").Split(new char[] { '|' }, 4);
            if (f.Length < 3) return;
            int kind;
            int.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out kind);
            string reg = f[1], rf = f[2], nm = f.Length > 3 ? f[3] : "";
            StartupItem found = null;
            for (int pass = 0; pass < 2 && found == null; pass++)
            {
                List<StartupItem> items = Autostart.Items;
                if (items != null)
                    foreach (StartupItem it in items)
                    {
                        if (it.Kind != kind) continue;
                        if (reg.Length > 0 && !string.Equals(it.RegName, reg, StringComparison.OrdinalIgnoreCase)) continue;
                        if (rf.Length > 0 && !string.Equals(it.Ref, rf, StringComparison.OrdinalIgnoreCase)) continue;
                        if (pass == 1 && nm.Length > 0 && !string.Equals(it.Name, nm, StringComparison.OrdinalIgnoreCase)) continue;
                        found = it;
                        break;
                    }
                if (pass == 0)
                {
                    var ev = new ManualResetEvent(false);
                    try { Autostart.Run(delegate { try { ev.Set(); } catch { } }); } catch { }
                    ev.WaitOne(6000);
                }
            }
            if (found == null || found.IsSelf || !found.CanToggle) return;
            string text = Lang.S("Правила: отключена автозагрузка: ", "Rules: startup disabled: ") + found.Name;
            string err = SysActions.DisableStartup(found, text, "", true);
            if (err.Length > 0)
                try { AlertLog.Add(1, Lang.S("Правила: не удалось отключить автозагрузку ", "Rules: could not disable startup ") + found.Name + ": " + err); } catch { }
        }

        // ------------------------------------------------------------ тишина в полном экране

        bool _fsActive, _fsGameApplied;
        DateTime _fsSince = DateTime.MinValue;
        DateTime _fsLeftSince = DateTime.MinValue;

        /// <summary>
        /// «Тишина в полном экране»: если на переднем плане игра, видео или презентация во весь экран
        /// (или включён «Помощник по фокусировке») дольше 2 секунд — временно включаются тихие часы,
        /// проверка зависаний ставится на паузу, а по желанию включается профиль «Игра». После выхода всё возвращается.
        /// </summary>
        void AutoFullscreenTick()
        {
            DateTime now = DateTime.Now;
            bool active = false;
            try { active = Native.UserBusy(); } catch { }
            if (active)
            {
                _fsLeftSince = DateTime.MinValue;
                if (_fsSince == DateTime.MinValue) _fsSince = now;
                if (!_fsActive && (now - _fsSince).TotalSeconds >= 2.0)
                {
                    _fsActive = true;
                    if (FullscreenAuto.QuietEnabled)
                    {
                        _alerts.ForceQuiet = true;
                        Watchdog.SetPaused(true);
                    }
                    if (FullscreenAuto.GameEnabled)
                    {
                        try
                        {
                            AutoProfileState st = AutoPilotStore.Profile;
                            if (string.IsNullOrEmpty(st.Active)) { ApplyAutoProfile("game"); _fsGameApplied = true; }
                        }
                        catch (Exception ex) { ErrorLog.Write("fullscreen profile", ex); }
                    }
                }
                else if (_fsActive && !FullscreenAuto.QuietEnabled && _alerts.ForceQuiet)
                {
                    _alerts.ForceQuiet = false;
                    Watchdog.SetPaused(false);
                }
            }
            else
            {
                _fsSince = DateTime.MinValue;
                if (_fsActive)
                {
                    // короткий Alt+Tab (проверка сообщения, переключение окна) не выключает профиль и не обрывает
                    // отчёт после игры: выходим из полного экрана, только если его нет дольше 2 секунд
                    if (_fsLeftSince == DateTime.MinValue) _fsLeftSince = now;
                    if ((now - _fsLeftSince).TotalSeconds < 2.0) return;
                    _fsLeftSince = DateTime.MinValue;
                    _fsActive = false;
                    _alerts.ForceQuiet = false;
                    Watchdog.SetPaused(false);
                    if (_fsGameApplied)
                    {
                        _fsGameApplied = false;
                        try
                        {
                            AutoProfileState st = AutoPilotStore.Profile;
                            if (string.Equals(st.Active, "game", StringComparison.OrdinalIgnoreCase)) ExitAutoProfile();
                        }
                        catch (Exception ex) { ErrorLog.Write("fullscreen profile exit", ex); }
                    }
                }
            }
        }

        // ------------------------------------------------------------ профили

        /// <summary>Включить профиль (work / game / quiet / economy); повторный вызов того же — выключить и вернуть как было.</summary>
        public void ApplyAutoProfile(string id)
        {
            id = (id ?? "").Trim().ToLowerInvariant();
            if (id.Length == 0) return;
            AutoProfileState cur = AutoPilotStore.Profile;
            if (string.Equals(cur.Active, id, StringComparison.OrdinalIgnoreCase)) { ExitAutoProfile(); return; }
            if (!string.IsNullOrEmpty(cur.Active)) ExitAutoProfile();
            AutoProfileState st = AutoPilotStore.Profile;
            st.Active = id;
            st.HasSnap = true;
            st.PlanGuid = PowerPlan.Active().ToString();
            st.Quiet = _alerts.QuietOn;
            st.Alerts = _alerts.Enabled;
            st.UpdateMs = Prefs.UpdateMs;

            if (id == "work") { AutoPowerSet("balanced", false); _alerts.QuietOn = false; AlertsEnabled = true; }
            else if (id == "game") { AutoPowerSet("high", false); _alerts.QuietOn = true; EnterGameExtras(); }
            else if (id == "quiet") { _alerts.QuietOn = true; }
            else if (id == "economy") { AutoPowerSet("saver", false); }
            else { st.Active = ""; st.HasSnap = false; return; }

            _alerts.Save(_alertsFile);
            AutoPilotStore.SaveProfile(st);
            ActionLog.Add(0, Lang.S("Профиль включён: ", "Profile applied: ") + AutoPilotStore.ProfileTitle(id));
            ShowNote(Lang.S("Профиль «", "Profile “") + AutoPilotStore.ProfileTitle(id) + Lang.S("» включён", "” applied"));
        }

        /// <summary>Выключить активный профиль и вернуть план питания, тихие часы, уведомления и частоту обновления как было.</summary>
        public void ExitAutoProfile()
        {
            AutoProfileState st = AutoPilotStore.Profile;
            if (string.IsNullOrEmpty(st.Active)) return;
            string was = st.Active;
            if (st.HasSnap)
            {
                Guid g;
                if (Guid.TryParse(st.PlanGuid, out g) && g != Guid.Empty) PowerPlan.Set(g);
                _alerts.QuietOn = st.Quiet;
                if (_alerts.Enabled != st.Alerts) AlertsEnabled = st.Alerts;
                _alerts.Save(_alertsFile);
                if (Prefs.UpdateMs != st.UpdateMs) SetUpdateMs(st.UpdateMs);
            }
            ExitGameExtras();
            st.Active = "";
            st.HasSnap = false;
            st.PlanGuid = "";
            AutoPilotStore.SaveProfile(st);
            ActionLog.Add(0, Lang.S("Профиль завершён: ", "Profile ended: ") + AutoPilotStore.ProfileTitle(was));
            ShowNote(Lang.S("Профиль «", "Profile “") + AutoPilotStore.ProfileTitle(was) + Lang.S("» выключен — всё вернулось как было", "” ended — everything is back as it was"));
        }

        // ------------------------------------------------------------ «Игра»: опции профиля

        /// <summary>
        /// Дополнительные действия профиля «Игра» по настройкам раздела «Игры»: реже обновление, Game Mode/DVR,
        /// фон ниже приоритетом. Прежние значения реестра сохраняются в GameProfileState (gameprofile.txt),
        /// чтобы точный откат работал и после сбоя или перезапуска виджета.
        /// </summary>
        void EnterGameExtras()
        {
            try
            {
                if (GameSettings.ReduceUpdates && Prefs.UpdateMs < 2000) SetUpdateMs(2000);
                if (GameSettings.ProfileTweaks)
                {
                    if (!GameTweaks.GameModeEnabled)
                    {
                        string prev = GameTweaks.Raw(GameTweaks.ModeSpec);
                        GameTweaks.SetGameMode(true, false);
                        if (prev != "1" && GameTweaks.Raw(GameTweaks.ModeSpec) == "1") GameProfileState.ModePrev = prev;
                    }
                    if (GameTweaks.GameDvrEnabled && !GameTweaks.DvrPolicyBlocked)
                    {
                        string d1 = GameTweaks.Raw(GameTweaks.DvrSpec1), d2 = GameTweaks.Raw(GameTweaks.DvrSpec2);
                        GameTweaks.SetGameDvr(false, false);
                        // восстанавливаем именно то, что было: значения могли быть разными или отсутствовать
                        if (d1 != "0" && GameTweaks.Raw(GameTweaks.DvrSpec1) == "0") GameProfileState.Dvr1Prev = d1;
                        if (d2 != "0" && GameTweaks.Raw(GameTweaks.DvrSpec2) == "0") GameProfileState.Dvr2Prev = d2;
                    }
                    if (GameProfileState.ModePrev != null || GameProfileState.Dvr1Prev != null || GameProfileState.Dvr2Prev != null)
                    {
                        GameProfileState.Save();
                        ActionLog.Add(0, Lang.S("Профиль «Игра»: игровой режим Windows включён / Game DVR выключена (вернутся при выходе)", "Game profile: Windows Game Mode on / Game DVR off (will be restored on exit)"));
                    }
                }
                if (GameSettings.LowerBackground) GameBoost.LowerBackgroundAsync();
            }
            catch (Exception ex) { ErrorLog.Write("game profile extras", ex); }
        }

        /// <summary>Вернуть настройки Windows и приоритеты, которые менял профиль «Игра».</summary>
        void ExitGameExtras()
        {
            try { GameProfileState.RestoreAll(); }
            catch (Exception ex) { ErrorLog.Write("game profile extras exit", ex); }
        }

        /// <summary>При закрытии виджета: вернуть приоритеты фоновым программам и временные настройки профиля «Игра».</summary>
        public void ShutdownGameExtras()
        {
            ExitGameExtras();
        }
    }
}
