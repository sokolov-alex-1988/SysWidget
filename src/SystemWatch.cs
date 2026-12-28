// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace SysWidget
{
    /// <summary>Одно новое системное изменение, замеченное наблюдением за изменениями.</summary>
    public sealed class SysChange
    {
        public string Id = "";
        public DateTime Time;
        public string Type = "";      // svc, auto, task, fw, drv
        public string Kind = "";
        public string Name = "";
        public string Detail = "";
        public string Key = "";
        public string Ref = "";
        public int AutoKind;
        public string AutoReg = "", AutoRef = "";
        public bool Handled;          // «оставлено» / уже обработано
    }

    /// <summary>
    /// «Наблюдение за изменениями системы»: раз в 10 минут в фоне сверяет службы, автозагрузку, задачи
    /// планировщика, правила брандмауэра и драйверы с сохранённой базовой линией. О новых записях —
    /// уведомление и строка на вкладке «Действия → Откат → Изменения системы» с действиями «оставить / отключить /
    /// в карантин». Базовая линия и журнал событий — syswatch-base.txt и syswatch.txt.
    /// </summary>
    public static class SystemWatch
    {
        static readonly object Gate = new object();
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static List<SysChange> _events;
        static HashSet<string> _baseKeys;
        static bool _baseLoaded;
        static Timer _timer;
        static bool _started;
        public static volatile bool Busy;
        public static DateTime LastCheck = DateTime.MinValue;
        public static volatile int Version;
        public static event Action<string> Notified;
        public static event Action Changed;

        static readonly string[] ProtectedExe =
        {
            "system.exe", "csrss.exe", "wininit.exe", "winlogon.exe", "services.exe", "lsass.exe", "smss.exe", "svchost.exe",
            "explorer.exe", "dwm.exe", "sihost.exe", "ctfmon.exe", "taskhostw.exe", "runtimebroker.exe", "searchhost.exe",
            "startmenuexperiencehost.exe", "shellexperiencehost.exe", "textinputhost.exe"
        };

        static string BasePath { get { return AppPaths.File_("syswatch-base.txt"); } }
        static string EventsPath { get { return AppPaths.File_("syswatch.txt"); } }

        public static void Start()
        {
            if (_started) return;
            _started = true;
            _timer = new Timer(delegate { Run(false); }, null, 45000, 600000);
        }

        static string Clean(string s) { return (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '); }

        static void EnsureLoaded()
        {
            if (_events != null) return;
            _events = new List<SysChange>();
            try
            {
                if (!File.Exists(EventsPath)) return;
                foreach (string line in File.ReadAllLines(EventsPath, Encoding.UTF8))
                {
                    string[] f = line.Split('\t');
                    if (f.Length < 12 || f[0] != "E") continue;
                    long t; if (!long.TryParse(f[2], NumberStyles.Integer, Inv, out t)) continue;
                    int ak; int.TryParse(f[9], NumberStyles.Integer, Inv, out ak);
                    _events.Add(new SysChange
                    {
                        Id = f[1], Time = new DateTime(t), Type = f[3], Kind = f[4], Name = f[5], Detail = f[6], Key = f[7], Ref = f[8],
                        AutoKind = ak, AutoReg = f[10], AutoRef = f[11], Handled = f.Length > 12 && f[12] == "1"
                    });
                }
            }
            catch (Exception ex) { ErrorLog.Write("syswatch events load", ex); }
        }

        static void SaveEvents()
        {
            try
            {
                var sb = new StringBuilder();
                foreach (SysChange c in _events)
                    sb.Append("E\t").Append(c.Id).Append('\t').Append(c.Time.Ticks.ToString(Inv)).Append('\t')
                      .Append(Clean(c.Type)).Append('\t').Append(Clean(c.Kind)).Append('\t').Append(Clean(c.Name)).Append('\t')
                      .Append(Clean(c.Detail)).Append('\t').Append(Clean(c.Key)).Append('\t').Append(Clean(c.Ref)).Append('\t')
                      .Append(c.AutoKind.ToString(Inv)).Append('\t').Append(Clean(c.AutoReg)).Append('\t').Append(Clean(c.AutoRef)).Append('\t')
                      .Append(c.Handled ? "1" : "0").Append('\n');
                AtomicFile.WriteAllText(EventsPath, sb.ToString());
            }
            catch (Exception ex) { ErrorLog.Write("syswatch events save", ex); }
        }

        static void EnsureBase()
        {
            if (_baseLoaded) return;
            _baseLoaded = true;
            _baseKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(BasePath)) return;
                foreach (string line in File.ReadAllLines(BasePath, Encoding.UTF8))
                    if (line.Trim().Length > 0) _baseKeys.Add(line);
            }
            catch (Exception ex) { ErrorLog.Write("syswatch base load", ex); }
        }

        static void SaveBase()
        {
            try
            {
                var sb = new StringBuilder();
                foreach (string k in _baseKeys) sb.Append(k).Append('\n');
                AtomicFile.WriteAllText(BasePath, sb.ToString());
            }
            catch (Exception ex) { ErrorLog.Write("syswatch base save", ex); }
        }

        static void CollectDrivers(List<WatchItem> list)
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services"))
                {
                    if (k == null) return;
                    foreach (string nm in k.GetSubKeyNames())
                    {
                        try
                        {
                            using (RegistryKey sk = k.OpenSubKey(nm))
                            {
                                if (sk == null) continue;
                                object tv = sk.GetValue("Type");
                                if (tv == null) continue;
                                int type = Convert.ToInt32(tv, Inv);
                                if ((type & 0x0F) != 1 && (type & 0x0F) != 2) continue;      // только драйверы (ядро/ФС), не службы
                                string img = Convert.ToString(sk.GetValue("ImagePath"), Inv);
                                list.Add(new WatchItem
                                {
                                    Type = "drv", Kind = Lang.S("Драйвер", "Driver"), Name = nm,
                                    Detail = (img ?? ""), Key = "drv:" + nm.ToLowerInvariant(), Ref = nm
                                });
                            }
                        }
                        catch { }
                    }
                }
            }
            catch (Exception ex) { ErrorLog.Write("syswatch drivers", ex); }
        }

        static List<WatchItem> CollectLight()
        {
            var list = new List<WatchItem>();
            try
            {
                foreach (SvcRow s in new SvcCollector().Sample())
                    list.Add(new WatchItem
                    {
                        Type = "svc", Kind = Lang.S("Служба", "Service"), Name = s.Display,
                        Detail = s.Name + " · " + s.State + " · " + s.StartMode + (s.Exe.Length > 0 ? " · " + s.Exe : ""),
                        Key = "svc:" + s.Name, Ref = s.Name + "|" + s.StartMode, Running = s.Running
                    });
            }
            catch (Exception ex) { ErrorLog.Write("syswatch services", ex); }

            try
            {
                if (Autostart.Items == null || Autostart.Items.Count == 0)
                {
                    var ev = new ManualResetEvent(false);
                    Autostart.Run(delegate { try { ev.Set(); } catch { } });
                    ev.WaitOne(8000);
                }
                List<StartupItem> auto = Autostart.Items;
                if (auto != null)
                    foreach (StartupItem it in auto)
                        list.Add(new WatchItem
                        {
                            Type = "auto", Kind = Lang.S("Автозагрузка", "Startup"), Name = it.Name,
                            Detail = it.Source + (it.Command.Length > 0 ? " · " + it.Command : ""),
                            Key = "auto:" + it.Name + "|" + it.Source + "|" + it.Kind, Ref = it.Name,
                            AutoKind = it.Kind, AutoReg = it.RegName ?? "", AutoRef = it.Ref ?? ""
                        });
            }
            catch (Exception ex) { ErrorLog.Write("syswatch autostart", ex); }

            try
            {
                foreach (SchedRow t in new SchedCollector().Sample())
                    list.Add(new WatchItem
                    {
                        Type = "task", Kind = Lang.S("Задача", "Task"), Name = t.Name,
                        Detail = t.Path + (t.Action.Length > 0 ? " · " + t.Action : ""), Key = "task:" + t.Path, Ref = t.Path
                    });
            }
            catch (Exception ex) { ErrorLog.Write("syswatch tasks", ex); }

            try { list.AddRange(InstallWatch.CollectFirewall()); }
            catch (Exception ex) { ErrorLog.Write("syswatch firewall", ex); }

            CollectDrivers(list);
            return list;
        }

        static void Work()
        {
            List<WatchItem> items = CollectLight();
            var cur = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var byKey = new Dictionary<string, WatchItem>(StringComparer.OrdinalIgnoreCase);
            foreach (WatchItem it in items) { cur.Add(it.Key); byKey[it.Key] = it; }
            StoreWatch.Clear();
            bool first;
            List<SysChange> fresh = new List<SysChange>();
            lock (Gate)
            {
                EnsureLoaded();
                EnsureBase();
                first = _baseKeys.Count == 0;
                if (!first)
                {
                    foreach (WatchItem it in items)
                    {
                        if (_baseKeys.Contains(it.Key)) continue;
                        if (StoreWatch.Has(it.Key)) continue;
                        var c = new SysChange
                        {
                            Id = Guid.NewGuid().ToString("N"), Time = DateTime.Now, Type = it.Type, Kind = it.Kind, Name = it.Name,
                            Detail = it.Detail, Key = it.Key, Ref = it.Ref, AutoKind = it.AutoKind, AutoReg = it.AutoReg, AutoRef = it.AutoRef
                        };
                        fresh.Add(c);
                        _events.Add(c);
                        StoreWatch.Add(it.Key);
                    }
                    if (fresh.Count > 0)
                    {
                        while (_events.Count > 300) _events.RemoveAt(0);
                        SaveEvents();
                    }
                }
                _baseKeys = cur;
                SaveBase();
                LastCheck = DateTime.Now;
                Version++;
            }
            if (first)
            {
                Action ch0 = Changed;
                if (ch0 != null) { try { ch0(); } catch { } }
                return;
            }
            if (fresh.Count > 0)
            {
                var names = new List<string>();
                foreach (SysChange c in fresh) { if (names.Count < 3) names.Add(c.Kind.ToLowerInvariant() + " «" + c.Name + "»"); }
                string msg = Lang.S("Наблюдение за изменениями: новое в системе — ", "Change monitor: new in the system — ") + string.Join(", ", names.ToArray())
                    + (fresh.Count > 3 ? Lang.S(" и ещё " + (fresh.Count - 3), " and " + (fresh.Count - 3) + " more") : "")
                    + Lang.S(" (вкладка «Действия → Откат → Изменения системы»)", " (Actions → Undo → System changes tab)");
                try { AlertLog.Add(1, msg); } catch { }
                Action<string> h = Notified;
                if (h != null) { try { h(msg); } catch { } }
            }
            Action ch = Changed;
            if (ch != null) { try { ch(); } catch { } }
        }

        // ключи, о которых уже сообщали (чтобы не повторять после перезапуска — они есть в _events)
        static class StoreWatch
        {
            static readonly HashSet<string> Keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public static bool Has(string key)
            {
                Ensure();
                return Keys.Contains(key);
            }
            static bool _done;
            static void Ensure()
            {
                if (_done) return;
                _done = true;
                try
                {
                    foreach (SysChange c in _events) if (!c.Handled) Keys.Add(c.Key);
                }
                catch { }
            }
            public static void Add(string key) { Ensure(); Keys.Add(key); }
            public static void Clear() { /* ключи остаются в памяти до перезапуска — события уже в _events */ }
        }

        /// <summary>Проверить сейчас (в фоне).</summary>
        public static void Run(bool manual)
        {
            if (Busy) return;
            Busy = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { Work(); }
                catch (Exception ex) { ErrorLog.Write("syswatch work", ex); }
                finally { Busy = false; }
                if (manual)
                {
                    Action ch = Changed;
                    if (ch != null) { try { ch(); } catch { } }
                }
            });
        }

        public static void ResetBaseline()
        {
            lock (Gate)
            {
                EnsureBase();
                _baseKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                SaveBase();
                StoreWatch.Clear();
            }
        }

        public static string BaselineText()
        {
            lock (Gate)
            {
                EnsureBase();
                return _baseKeys == null || _baseKeys.Count == 0
                    ? Lang.S("базовая линия ещё не снята", "baseline not taken yet")
                    : Lang.S("в базовой линии записей: ", "baseline entries: ") + _baseKeys.Count;
            }
        }

        public static List<SysChange> Events()
        {
            lock (Gate)
            {
                EnsureLoaded();
                var l = new List<SysChange>(_events);
                l.Reverse();
                return l;
            }
        }

        static WatchItem ToItem(SysChange c)
        {
            return new WatchItem
            {
                Type = c.Type, Kind = c.Kind, Name = c.Name, Detail = c.Detail, Key = c.Key, Ref = c.Ref,
                AutoKind = c.AutoKind, AutoReg = c.AutoReg ?? "", AutoRef = c.AutoRef ?? ""
            };
        }

        /// <summary>Отключить замеченную запись (службу, автозагрузку, задачу, правило брандмауэра).</summary>
        public static string Disable(SysChange c)
        {
            if (c == null) return "";
            if (c.Type == "drv") return Lang.S("Драйверы отключаются в «Диспетчере устройств» — виджет их не трогает.", "Drivers are disabled in Device Manager — the widget does not touch them.");
            string err = InstallWatch.Disable(ToItem(c));
            if (err.Length == 0)
            {
                lock (Gate) { c.Handled = true; SaveEvents(); Version++; }
            }
            return err;
        }

        static string ExeFromDetail(string detail, out string fullPath)
        {
            fullPath = "";
            if (string.IsNullOrEmpty(detail)) return "";
            int at = detail.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (at < 0) return "";
            int end = at + 4;
            int start = at;
            while (start > 0 && detail[start - 1] != ' ' && detail[start - 1] != '"' && detail[start - 1] != '·' && detail[start - 1] != '\t') start--;
            string path = detail.Substring(start, end - start).Trim('"');
            string name = "";
            try
            {
                name = Path.GetFileName(path);
                // полный путь берём, только если он разобран целиком (путь без пробелов); иначе правило — по имени
                if (Path.IsPathRooted(path)) fullPath = path;
            }
            catch { name = path; }
            return name.ToLowerInvariant();
        }

        /// <summary>Добавить замеченную программу в карантин (завершать при запуске).</summary>
        public static string QuarantineEvent(SysChange c)
        {
            if (c == null) return "";
            if (c.Type == "drv" || c.Type == "fw") return Lang.S("В карантин можно добавить программу из автозагрузки, службы или задачи (нужен файл .exe).", "Only a program from startup, a service or a task (with an .exe) can be quarantined.");
            string fullPath;
            string exe = ExeFromDetail(c.Detail, out fullPath);
            if (exe.Length == 0) return Lang.S("Не удалось определить файл .exe у этой записи.", "Could not determine the .exe file of this entry.");
            string err = Quarantine.Add(exe, fullPath, ProtectedExe);
            if (err.Length == 0)
            {
                lock (Gate) { c.Handled = true; SaveEvents(); Version++; }
            }
            return err;
        }

        public static void Keep(SysChange c)
        {
            if (c == null) return;
            lock (Gate) { c.Handled = true; SaveEvents(); Version++; }
        }
    }
}
