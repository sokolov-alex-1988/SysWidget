// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Threading;

namespace SysWidget
{
    /// <summary>Одна запись снимка «Наблюдения за установкой».</summary>
    public sealed class WatchItem
    {
        public string Type = "";      // svc, auto, task, prog, fw, rp, sock, file
        public string Kind = "";      // человекочитаемый вид
        public string Name = "";
        public string Detail = "";
        public string Key = "";
        public string Ref = "";       // имя службы | тип запуска; имя записи; путь задачи; имя правила брандмауэра
        public bool Running;          // для службы
        public int AutoKind;
        public string AutoReg = "", AutoRef = "";
    }

    public sealed class WatchSnap
    {
        public DateTime Time;
        public List<WatchItem> Items = new List<WatchItem>();
        public HashSet<string> Procs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Наблюдение за установкой: снимок «до» (службы, автозагрузка, задачи планировщика, установленные программы,
    /// правила брандмауэра, точки восстановления, папки данных), установка программы, затем сравнение — что добавилось
    /// и какие процессы получили новые сетевые соединения. Лишнее можно отключить (службу, запись автозагрузки, задачу,
    /// правило брандмауэра), и это попадёт в журнал отката ChangeLog. Авто-режим сам снимает снимок при запуске
    /// установщика и сравнивает после его завершения. Всё локально.
    /// </summary>
    public static class InstallWatch
    {
        static readonly object Gate = new object();
        public static WatchSnap Before;
        public static DateTime AfterAt = DateTime.MinValue;
        public static List<WatchItem> Delta = new List<WatchItem>();
        public static volatile bool Busy;
        public static string Note = "";
        public static event Action<string> AutoDone;

        // авто-режим: снимок при запуске установщика и сравнение после его завершения
        static bool _autoLoaded;
        static bool _autoEnabled = true;
        static bool _autoHolding;
        static DateTime _autoEndedAt = DateTime.MinValue;
        static bool _autoComparePending;
        static string AutoPath { get { return AppPaths.File_("iwatch.txt"); } }

        static void EnsureAuto()
        {
            if (_autoLoaded) return;
            _autoLoaded = true;
            try { if (File.Exists(AutoPath)) _autoEnabled = File.ReadAllText(AutoPath).Trim() != "0"; }
            catch { }
        }

        public static bool AutoEnabled
        {
            get { lock (Gate) { EnsureAuto(); return _autoEnabled; } }
        }

        public static void SetAutoEnabled(bool on)
        {
            lock (Gate)
            {
                EnsureAuto();
                _autoEnabled = on;
                if (!on) { _autoHolding = false; _autoComparePending = false; _autoEndedAt = DateTime.MinValue; }
            }
            try { AtomicFile.WriteAllText(AutoPath, on ? "1" : "0"); } catch { }
        }

        static bool IsInstallerName(string n)
        {
            if (string.IsNullOrEmpty(n)) return false;
            string s = n.ToLowerInvariant();
            // только настоящие установщики: msiexec, setup*, install*, *setup, *install, *_setup, *installer;
            // системный TrustedInstaller и служебные процессы сюда не попадают
            if (s == "msiexec" || s == "setup" || s == "install" || s == "setup64" || s == "setup32" || s == "setuphost") return true;
            if (s == "trustedinstaller" || s == "syswidget" || s == "setupcl" || s == "installutil" || s == "winsat") return false;
            if (s.Length < 5) return false;
            if (s.StartsWith("setup", StringComparison.Ordinal) || s.StartsWith("install", StringComparison.Ordinal)) return true;
            if (s.EndsWith("setup", StringComparison.Ordinal) || s.EndsWith("install", StringComparison.Ordinal) || s.EndsWith("installer", StringComparison.Ordinal)) return true;
            if (s.IndexOf("_setup", StringComparison.Ordinal) >= 0 || s.IndexOf("-setup", StringComparison.Ordinal) >= 0
                || s.IndexOf("_install", StringComparison.Ordinal) >= 0 || s.IndexOf("-install", StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        /// <summary>Вызывается движком правил по снимку процессов (раз в секунду).</summary>
        public static void AutoTick(ProcSnap snap)
        {
            if (snap == null || snap.Names == null || snap.Names.Count == 0) return;
            if (!AutoEnabled) return;
            bool running = false;
            foreach (string n in snap.Names) if (IsInstallerName(n)) { running = true; break; }
            DateTime now = DateTime.Now;
            lock (Gate)
            {
                if (running)
                {
                    _autoEndedAt = DateTime.MinValue;
                    if (!_autoHolding)
                    {
                        _autoHolding = true;
                        _autoComparePending = false;
                        // новый снимок «до», если предыдущего нет или он старше 30 минут
                        if (Before == null || (now - Before.Time).TotalMinutes > 30) { /* взять ниже, вне блокировки */ }
                        else return;
                    }
                    else return;
                }
                else
                {
                    if (_autoHolding)
                    {
                        _autoHolding = false;
                        _autoEndedAt = now;
                        _autoComparePending = true;
                        return;
                    }
                    if (_autoComparePending && (now - _autoEndedAt).TotalSeconds >= 20 && !Busy && Before != null && AfterAt < Before.Time)
                    {
                        _autoComparePending = false;
                        CompareInternal(true, null);
                    }
                    return;
                }
            }
            // вне блокировки: снять снимок «до»
            TakeBefore(null);
        }

        static void BareProcs(HashSet<string> set)
        {
            try
            {
                foreach (Process p in Process.GetProcesses())
                {
                    try
                    {
                        string n = p.ProcessName;
                        if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 4);
                        if (n.Length > 0) set.Add(n);
                    }
                    catch { }
                    finally { try { p.Dispose(); } catch { } }
                }
            }
            catch { }
        }

        // ------------------------------------------------------------ правила брандмауэра

        /// <summary>Правила брандмауэра Windows через штатный COM-интерфейс (для снимка и наблюдения за изменениями).</summary>
        public static List<WatchItem> CollectFirewall()
        {
            var res = new List<WatchItem>();
            try
            {
                Type t = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
                if (t == null) return res;
                dynamic pol = Activator.CreateInstance(t);
                foreach (dynamic r in (System.Collections.IEnumerable)pol.Rules)
                {
                    string name = ""; string app = ""; int dir = 0; bool en = true; int act = 1;
                    try { name = (string)r.Name ?? ""; } catch { continue; }
                    try { app = (string)r.ApplicationName ?? ""; } catch { }
                    try { dir = (int)r.Direction; } catch { }
                    try { en = (bool)r.Enabled; } catch { }
                    try { act = (int)r.Action; } catch { }
                    if (name.StartsWith("SysWidget block:", StringComparison.Ordinal)) continue;
                    string dirText = dir == 1 ? Lang.S("вход", "in") : Lang.S("исход", "out");
                    string actText = act == 0 ? Lang.S("блокировать", "block") : Lang.S("разрешить", "allow");
                    string disp = name.Length > 0 ? name : (app.Length > 0 ? Path.GetFileName(app) : Lang.S("без имени", "unnamed"));
                    res.Add(new WatchItem
                    {
                        Type = "fw", Kind = Lang.S("Брандмауэр", "Firewall"), Name = disp,
                        Detail = dirText + " · " + actText + (app.Length > 0 ? " · " + app : "") + (en ? "" : Lang.S(" · выключено", " · disabled")),
                        Key = "fw:" + name + "|" + app + "|" + dir.ToString(CultureInfo.InvariantCulture),
                        Ref = name + "|" + dir.ToString(CultureInfo.InvariantCulture) + "|" + (en ? "1" : "0")
                    });
                }
            }
            catch (Exception ex) { ErrorLog.Write("installwatch firewall", ex); }
            return res;
        }

        /// <summary>Включить или выключить правило брандмауэра по имени и направлению. Пустая строка — успех.</summary>
        public static string SetFirewallEnabled(string ruleName, string dirText, bool enabled)
        {
            int wantDir = 2;
            int.TryParse(dirText, NumberStyles.Integer, CultureInfo.InvariantCulture, out wantDir);
            try
            {
                Type t = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
                if (t == null) return Lang.S("Брандмауэр недоступен.", "Windows Firewall is not available.");
                dynamic pol = Activator.CreateInstance(t);
                foreach (dynamic r in (System.Collections.IEnumerable)pol.Rules)
                {
                    string n = ""; int d = 0;
                    try { n = (string)r.Name ?? ""; } catch { continue; }
                    try { d = (int)r.Direction; } catch { }
                    if (n == ruleName && d == wantDir) { r.Enabled = enabled; return ""; }
                }
                return Lang.S("Правило брандмауэра не найдено.", "Firewall rule not found.");
            }
            catch (System.Runtime.InteropServices.COMException ex)
            {
                ErrorLog.Write("installwatch fw set", ex);
                if ((uint)ex.ErrorCode == 0x80070005)
                    return Lang.S("Нужны права администратора: включите «Режим администратора» (Настройки → Система).", "Administrator rights are needed: turn on “Administrator mode” (Settings → System).");
                return ex.Message;
            }
            catch (Exception ex) { ErrorLog.Write("installwatch fw set", ex); return ex.Message; }
        }

        // ------------------------------------------------------------ точки восстановления и папки данных

        static void CollectRestorePoints(List<WatchItem> list)
        {
            try
            {
                var q = new ObjectQuery("SELECT SequenceNumber, Description, CreationTime FROM SystemRestore");
                var scope = new ManagementScope("root\\default");
                using (var s = new ManagementObjectSearcher(scope, q))
                {
                    var e = s.Get().GetEnumerator();
                    int n = 0;
                    while (e.MoveNext() && n++ < 80)
                    {
                        using (ManagementBaseObject o = e.Current as ManagementBaseObject)
                        {
                            if (o == null) continue;
                            string desc = Convert.ToString(o["Description"], CultureInfo.InvariantCulture);
                            string seq = Convert.ToString(o["SequenceNumber"], CultureInfo.InvariantCulture);
                            DateTime at = DateTime.MinValue;
                            try { at = ManagementDateTimeConverter.ToDateTime(Convert.ToString(o["CreationTime"], CultureInfo.InvariantCulture)); } catch { }
                            if (desc.Length == 0) desc = Lang.S("Точка восстановления", "Restore point");
                            list.Add(new WatchItem
                            {
                                Type = "rp", Kind = Lang.S("Точка восстановления", "Restore point"), Name = desc,
                                Detail = at > DateTime.MinValue ? at.ToString("dd.MM.yyyy HH:mm", CultureInfo.CurrentCulture) : "",
                                Key = "rp:" + seq
                            });
                        }
                    }
                }
            }
            catch (ManagementException) { /* без прав администратора WMI не отдаёт точки восстановления — это нормально */ }
            catch (Exception ex) { ErrorLog.Write("installwatch restore points", ex); }
        }

        static void CollectDataFolders(List<WatchItem> list)
        {
            var roots = new List<KeyValuePair<string, string>>();
            try { roots.Add(new KeyValuePair<string, string>(Lang.S("Данные программ", "Roaming AppData"), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData))); } catch { }
            try { roots.Add(new KeyValuePair<string, string>(Lang.S("Локальные данные", "Local AppData"), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData))); } catch { }
            try { roots.Add(new KeyValuePair<string, string>(Lang.S("Общие данные", "ProgramData"), Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData))); } catch { }
            foreach (KeyValuePair<string, string> kv in roots)
            {
                if (string.IsNullOrEmpty(kv.Value)) continue;
                try
                {
                    foreach (string dir in Directory.GetDirectories(kv.Value))
                    {
                        string nm = Path.GetFileName(dir);
                        if (string.IsNullOrEmpty(nm)) continue;
                        list.Add(new WatchItem
                        {
                            Type = "file", Kind = Lang.S("Папка данных", "Data folder"), Name = nm,
                            Detail = kv.Key + " · " + dir, Key = "file:" + dir.ToLowerInvariant(), Ref = dir
                        });
                    }
                }
                catch (Exception ex) { ErrorLog.Write("installwatch folders", ex); }
            }
        }

        static List<WatchItem> Collect(out HashSet<string> procs)
        {
            var list = new List<WatchItem>();
            procs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            BareProcs(procs);

            // службы
            try
            {
                foreach (SvcRow s in new SvcCollector().Sample())
                {
                    list.Add(new WatchItem
                    {
                        Type = "svc", Kind = Lang.S("Служба", "Service"), Name = s.Display,
                        Detail = s.Name + " · " + s.State + " · " + s.StartMode + (s.Exe.Length > 0 ? " · " + s.Exe : ""),
                        Key = "svc:" + s.Name, Ref = s.Name + "|" + s.StartMode, Running = s.Running
                    });
                }
            }
            catch (Exception ex) { ErrorLog.Write("installwatch services", ex); }

            // автозагрузка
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
                {
                    foreach (StartupItem it in auto)
                    {
                        list.Add(new WatchItem
                        {
                            Type = "auto", Kind = Lang.S("Автозагрузка", "Startup"), Name = it.Name,
                            Detail = it.Source + (it.Company.Length > 0 ? " · " + it.Company : "") + (it.Command.Length > 0 ? " · " + it.Command : ""),
                            Key = "auto:" + it.Name + "|" + it.Source + "|" + it.Kind,
                            Ref = it.Name, AutoKind = it.Kind, AutoReg = it.RegName ?? "", AutoRef = it.Ref ?? ""
                        });
                    }
                }
            }
            catch (Exception ex) { ErrorLog.Write("installwatch autostart", ex); }

            // задачи планировщика
            try
            {
                foreach (SchedRow t in new SchedCollector().Sample())
                {
                    list.Add(new WatchItem
                    {
                        Type = "task", Kind = Lang.S("Задача", "Task"), Name = t.Name,
                        Detail = t.Path + (t.Action.Length > 0 ? " · " + t.Action : ""),
                        Key = "task:" + t.Path, Ref = t.Path
                    });
                }
            }
            catch (Exception ex) { ErrorLog.Write("installwatch tasks", ex); }

            // установленные программы
            try
            {
                foreach (PcRow p in InstalledApps.Read())
                    list.Add(new WatchItem
                    {
                        Type = "prog", Kind = Lang.S("Программа", "Program"), Name = p.Name,
                        Detail = p.Ver.Length > 0 ? p.Ver : (p.Detail ?? ""),
                        Key = "prog:" + p.Name
                    });
            }
            catch (Exception ex) { ErrorLog.Write("installwatch programs", ex); }

            list.AddRange(CollectFirewall());
            CollectRestorePoints(list);
            CollectDataFolders(list);
            return list;
        }

        public static void TakeBefore(Action done)
        {
            lock (Gate)
            {
                if (Busy) return;
                Busy = true;
            }
            Note = Lang.S("Снимаю снимок до установки…", "Taking the before snapshot…");
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    HashSet<string> procs;
                    List<WatchItem> l = Collect(out procs);
                    lock (Gate)
                    {
                        Before = new WatchSnap { Time = DateTime.Now, Items = l, Procs = procs };
                        Delta = new List<WatchItem>();
                        AfterAt = DateTime.MinValue;
                    }
                    Note = Lang.S("Снимок до установки сделан в ", "Before snapshot taken at ") + DateTime.Now.ToString("HH:mm:ss", CultureInfo.CurrentCulture)
                        + Lang.S(" (записей: " + l.Count + "). Запустите установщик, установите программу и нажмите «Сравнить и показать».",
                                 " (entries: " + l.Count + "). Run the installer, install the program and press “Compare and show”.");
                    CheckpointStore.TakeAuto(Lang.S("Перед установкой", "Before installation"), 10);
                }
                catch (Exception ex) { ErrorLog.Write("installwatch before", ex); Note = ex.Message; }
                Busy = false;
                if (done != null) { try { done(); } catch { } }
            });
        }

        public static void Compare(Action done)
        {
            CompareInternal(false, done);
        }

        static void CompareInternal(bool auto, Action done)
        {
            WatchSnap b = Before;
            if (b == null) return;
            lock (Gate) { if (Busy) return; Busy = true; }
            Note = Lang.S("Сравниваю с состоянием до установки…", "Comparing with the before state…");
            ThreadPool.QueueUserWorkItem(delegate
            {
                string autoMsg = null;
                try
                {
                    HashSet<string> procs;
                    List<WatchItem> now = Collect(out procs);
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (WatchItem it in b.Items) seen.Add(it.Key);
                    var delta = new List<WatchItem>();
                    foreach (WatchItem it in now) if (!seen.Contains(it.Key)) delta.Add(it);

                    // новые сетевые соединения процессов, которых не было до снимка
                    try
                    {
                        int socks = 0;
                        var sockKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (NetRow row in NetTable.Read())
                        {
                            if (row == null || string.IsNullOrEmpty(row.Name)) continue;
                            string pn = row.Name;
                            if (pn.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) pn = pn.Substring(0, pn.Length - 4);
                            if (b.Procs != null && b.Procs.Contains(pn)) continue;
                            bool listen = row.Proto == "UDP" ? row.LocalPort > 0 : row.State == 2;
                            bool est = row.Proto == "TCP" && row.State == 5 && row.RemoteAddr.Length > 0 && NetRow.IsExternalAddr(row.RemoteAddr);
                            if (!listen && !est) continue;
                            if (!sockKeys.Add(row.Key)) continue;
                            delta.Add(new WatchItem
                            {
                                Type = "sock", Kind = Lang.S("Сеть", "Network"), Name = row.Name,
                                Detail = row.Proto + " " + row.Local + (row.Remote.Length > 0 ? " → " + row.Remote : "") + " · " + row.StateText,
                                Key = "sock:" + row.Key, Ref = row.Name
                            });
                            if (++socks >= 40) break;
                        }
                    }
                    catch (Exception ex) { ErrorLog.Write("installwatch sockets", ex); }

                    lock (Gate) { Delta = delta; AfterAt = DateTime.Now; }
                    Note = delta.Count == 0
                        ? Lang.S("Новых служб, записей автозагрузки, задач, программ, правил брандмауэра, точек восстановления, папок и соединений после снимка не появилось.", "No new services, startup entries, tasks, programs, firewall rules, restore points, folders or connections appeared since the snapshot.")
                        : Lang.S("После снимка появилось записей: " + delta.Count + ". Выберите лишнее в таблице и нажмите «Отключить выбранное» (программы удаляются в разделе «Установленные программы»).",
                                 "New entries since the snapshot: " + delta.Count + ". Select anything unwanted in the table and press “Disable selected” (programs are removed in “Installed programs”).");
                    if (auto)
                        autoMsg = delta.Count == 0
                            ? Lang.S("Установка завершена: новых записей нет", "Installation finished: no new entries")
                            : Lang.S("Установка завершена: новых записей ", "Installation finished: new entries ") + delta.Count + Lang.S(" — откройте «Действия → Точки и откат → Наблюдение за установкой»", " — open Actions → Checkpoints & undo → Install watch");
                }
                catch (Exception ex) { ErrorLog.Write("installwatch compare", ex); Note = ex.Message; }
                Busy = false;
                if (auto && autoMsg != null)
                {
                    try { AlertLog.Add(1, "Наблюдение за установкой: " + autoMsg); } catch { }
                    Action<string> h = AutoDone;
                    if (h != null) { try { h(autoMsg); } catch { } }
                }
                if (done != null) { try { done(); } catch { } }
            });
        }

        /// <summary>Строки таблицы для режима «Действия → Точки и откат → Наблюдение за установкой».</summary>
        public static List<PcRow> Rows()
        {
            var res = new List<PcRow>();
            WatchSnap b = Before;
            if (b == null) return res;
            List<WatchItem> delta;
            DateTime at;
            lock (Gate) { delta = new List<WatchItem>(Delta); at = AfterAt; }
            if (at == DateTime.MinValue) return res;
            for (int i = 0; i < delta.Count; i++)
            {
                WatchItem it = delta[i];
                string hint;
                if (it.Type == "prog")
                    hint = Lang.S("Программа: удалить можно в «Диагностика → Установленные программы» → «Удалить…».", "A program: remove it in Diagnostics → Installed programs → “Uninstall…”.");
                else if (it.Type == "fw")
                    hint = Lang.S("Правило брандмауэра: «Отключить выбранное» выключит его (откат — в «Точки и откат → Откат»).", "A firewall rule: “Disable selected” turns it off (rollback is in Checkpoints & undo → Undo).");
                else if (it.Type == "rp" || it.Type == "file")
                    hint = Lang.S("Точки восстановления и папки данных только показываются — удалите их штатными средствами Windows.", "Restore points and data folders are shown for information — remove them with standard Windows tools.");
                else if (it.Type == "sock")
                    hint = Lang.S("Новое соединение процесса, которого не было до установки. Завершить процесс можно на вкладке «Процессы» или в палитре Ctrl+K.", "A new connection of a process that was not running before install. End it on the Processes tab or in the Ctrl+K palette.");
                else
                    hint = Lang.S("Выберите строку и нажмите «Отключить выбранное» — служба, запись автозагрузки, задача или правило брандмауэра будут отключены (откат доступен в «Точки и откат → Откат»).",
                                 "Select the row and press “Disable selected” — the service, startup entry, task or firewall rule will be disabled (rollback is in Checkpoints & undo → Undo).");
                res.Add(new PcRow
                {
                    Count = i, Severity = 1, Kind = Lang.S("Добавлено", "Added"), Module = it.Kind,
                    Name = it.Name, Detail = it.Detail, Time = at, Hint = hint
                });
            }
            return res;
        }

        public static WatchItem ItemAt(int index)
        {
            lock (Gate)
            {
                return index >= 0 && index < Delta.Count ? Delta[index] : null;
            }
        }

        /// <summary>Убрать запись из списка добавленных (после отключения она больше не новая).</summary>
        public static void RemoveFromDelta(WatchItem it)
        {
            if (it == null) return;
            lock (Gate)
            {
                for (int i = Delta.Count - 1; i >= 0; i--)
                    if (string.Equals(Delta[i].Key, it.Key, StringComparison.OrdinalIgnoreCase)) Delta.RemoveAt(i);
            }
        }

        /// <summary>Отключить добавленную установщиком запись: службу, автозагрузку, задачу или правило брандмауэра. Пустая строка — успех.</summary>
        public static string Disable(WatchItem it)
        {
            if (it == null) return "";
            try
            {
                if (it.Type == "svc")
                {
                    string[] f = it.Ref.Split('|');
                    string name = f.Length > 0 ? f[0] : "";
                    string prevMode = f.Length > 1 ? f[1] : "Manual";
                    if (name.Length == 0) return Lang.S("Нет имени службы.", "No service name.");
                    if (it.Running)
                    {
                        int cs = SysActions.StopService(name);
                        if (cs != 0 && cs != 1062) return "sc stop: " + cs;
                        ChangeLog.Record("svc", Lang.S("Остановлена служба: ", "Service stopped: ") + it.Name,
                            Lang.S("Запустить службу ", "Start the service ") + name, name, "start");
                    }
                    int code = SysActions.SetServiceStart(name, "disabled");
                    if (code != 0) return "sc config: " + code;
                    ChangeLog.Record("svc_type", Lang.S("Отключена служба: ", "Service disabled: ") + it.Name,
                        Lang.S("Вернуть тип запуска службы «", "Restore startup type of “") + name + Lang.S("»: ", "”: ") + prevMode,
                        name, ChangeLog.StartArgOf(prevMode, false));
                    return "";
                }
                if (it.Type == "auto")
                {
                    StartupItem found = null;
                    List<StartupItem> items = Autostart.Items;
                    if (items != null)
                    {
                        foreach (StartupItem x in items)
                            if (string.Equals(x.Name, it.Ref, StringComparison.OrdinalIgnoreCase) && x.Kind == it.AutoKind
                                && (it.AutoReg.Length == 0 || x.RegName == it.AutoReg) && (it.AutoRef.Length == 0 || x.Ref == it.AutoRef)) { found = x; break; }
                    }
                    if (found == null)
                    {
                        var ev = new ManualResetEvent(false);
                        Autostart.Run(delegate { try { ev.Set(); } catch { } });
                        ev.WaitOne(8000);
                        items = Autostart.Items;
                        if (items != null) foreach (StartupItem x in items)
                            if (string.Equals(x.Name, it.Ref, StringComparison.OrdinalIgnoreCase) && x.Kind == it.AutoKind) { found = x; break; }
                    }
                    if (found == null) return Lang.S("Запись автозагрузки не найдена.", "Startup entry not found.");
                    return SysActions.DisableStartup(found, Lang.S("Наблюдение за установкой: отключена автозагрузка: ", "Install watch: startup disabled: ") + found.Name, "", false);
                }
                if (it.Type == "task")
                {
                    SchedCollector.SetEnabled(it.Ref, false);
                    ChangeLog.Record("sched", Lang.S("Отключена задача: ", "Task disabled: ") + it.Name,
                        Lang.S("Включить задачу ", "Enable task ") + it.Name, it.Ref, "enable");
                    return "";
                }
                if (it.Type == "fw")
                {
                    string[] f = it.Ref.Split('|');
                    if (f.Length < 2) return Lang.S("Повреждённая запись.", "Corrupted entry.");
                    string err = SetFirewallEnabled(f[0], f[1], false);
                    if (err.Length > 0) return err;
                    ChangeLog.Record("fw", Lang.S("Отключено правило брандмауэра: ", "Firewall rule disabled: ") + it.Name,
                        Lang.S("Включить правило брандмауэра ", "Enable firewall rule ") + f[0], f[0], f[1]);
                    return "";
                }
                if (it.Type == "prog")
                    return Lang.S("Программы удаляются в разделе «Диагностика → Установленные программы»: выберите программу и нажмите «Удалить…».",
                                  "Programs are removed in Diagnostics → Installed programs: select the program and press “Uninstall…”.");
                if (it.Type == "rp")
                    return Lang.S("Точки восстановления управляются Windows («Восстановление системы»).", "Restore points are managed by Windows (System Restore).");
                if (it.Type == "sock")
                    return Lang.S("Соединение закрывается вместе с завершением процесса — используйте вкладку «Процессы» или Ctrl+K.", "A connection closes when the process ends — use the Processes tab or Ctrl+K.");
                if (it.Type == "file")
                    return Lang.S("Папку данных удалите вручную: ", "Remove the data folder manually: ") + (it.Ref ?? "");
                return Lang.S("Этот тип записи отключить нельзя.", "This kind of entry cannot be disabled.");
            }
            catch (Exception ex) { ErrorLog.Write("installwatch disable", ex); return ex.Message; }
        }
    }
}
