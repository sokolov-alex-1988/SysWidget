// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace SysWidget
{
    /// <summary>Одна запись чекпоинта: вид, ключ, название и значение.</summary>
    public sealed class CpItem
    {
        public string Type = "";      // svc, auto, task, rule, quarantine, power, prog
        public string Key = "";
        public string Name = "";
        public string Value = "";
        public string Extra = "";
    }

    public sealed class CheckpointInfo
    {
        public string File = "";
        public DateTime Time;
        public string Name = "";
        public bool Auto;
        public int Count;
    }

    /// <summary>Различие между двумя состояниями: Change 1 — появилось, 2 — исчезло, 3 — изменилось.</summary>
    public sealed class CpDiff
    {
        public string Type = "", Key = "", Name = "", Before = "", After = "";
        public string BeforeRaw = "", AfterRaw = "";
        public int Change;
    }

    /// <summary>
    /// «Точки здоровья»: снимок состояния ПК (службы и их тип запуска, автозагрузка, задачи планировщика,
    /// правила процессов, карантин, план питания, установленные программы). Дифф между точками и с текущим
    /// состоянием; откат к точке меняет только тип запуска служб, автозагрузку, задачи и план питания —
    /// каждое изменение записывается в журнал отката ChangeLog. Хранятся последние 12 точек в checkpoints\.
    /// </summary>
    public static class CheckpointStore
    {
        const int MaxKeep = 12;
        static readonly object Gate = new object();
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static DateTime _lastAuto = DateTime.MinValue;
        public static int LastSkipped;

        static string Dir
        {
            get
            {
                string d = Path.Combine(AppPaths.DataDir, "checkpoints");
                try { Directory.CreateDirectory(d); } catch { }
                return d;
            }
        }

        public static string TypeTitle(string t)
        {
            switch (t)
            {
                case "svc": return Lang.S("Службы", "Services");
                case "auto": return Lang.S("Автозагрузка", "Startup");
                case "task": return Lang.S("Задачи", "Tasks");
                case "rule": return Lang.S("Правила процессов", "Process rules");
                case "quarantine": return Lang.S("Карантин", "Quarantine");
                case "power": return Lang.S("План питания", "Power plan");
                case "prog": return Lang.S("Программы", "Programs");
            }
            return t;
        }

        static string Clean(string s)
        {
            return (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
        }

        static string RuleValue(ProcRule r)
        {
            return r.Priority.ToString(Inv) + "|" + r.CpuLimit.ToString("0.##", Inv) + "|" + r.OverSec.ToString(Inv) + "|"
                + r.MemLimitMB.ToString("0.##", Inv) + "|" + r.Action.ToString(Inv);
        }

        static List<CpItem> Collect(out HashSet<string> partial)
        {
            partial = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<CpItem>();
            // службы
            try
            {
                foreach (SvcRow s in new SvcCollector().Sample())
                    list.Add(new CpItem { Type = "svc", Key = s.Name, Name = s.Display, Value = s.StartMode, Extra = s.Delayed ? "1" : "0" });
            }
            catch (Exception ex) { ErrorLog.Write("checkpoint services", ex); partial.Add("svc"); }

            // автозагрузка
            try
            {
                bool loaded = true;
                if (Autostart.Items == null || Autostart.Items.Count == 0)
                {
                    var ev = new ManualResetEvent(false);
                    Autostart.Run(delegate { try { ev.Set(); } catch { } });
                    loaded = ev.WaitOne(8000);
                }
                List<StartupItem> auto = Autostart.Items;
                if (auto != null)
                    foreach (StartupItem it in auto)
                        list.Add(new CpItem
                        {
                            Type = "auto", Key = it.Kind + "|" + it.RegName + "|" + it.Ref, Name = it.Name,
                            Value = it.Enabled ? "1" : "0", Extra = it.Kind + "|" + it.RegName + "|" + it.Ref + "|" + it.Name
                        });
                if (!loaded || auto == null) partial.Add("auto");
            }
            catch (Exception ex) { ErrorLog.Write("checkpoint autostart", ex); partial.Add("auto"); }

            // задачи
            try
            {
                foreach (SchedRow t in new SchedCollector().Sample())
                    list.Add(new CpItem { Type = "task", Key = t.Path, Name = t.Name, Value = t.Enabled ? "1" : "0" });
            }
            catch (Exception ex) { ErrorLog.Write("checkpoint tasks", ex); partial.Add("task"); }

            // правила процессов
            try
            {
                foreach (ProcRule r in ProcRules.All())
                    list.Add(new CpItem { Type = "rule", Key = r.Name, Name = r.Name, Value = RuleValue(r) });
            }
            catch (Exception ex) { ErrorLog.Write("checkpoint rules", ex); }

            // карантин
            try
            {
                foreach (QuarantineRule q in Quarantine.Rules())
                    list.Add(new CpItem { Type = "quarantine", Key = q.Name, Name = q.Name, Value = q.Path ?? "" });
            }
            catch (Exception ex) { ErrorLog.Write("checkpoint quarantine", ex); }

            // план питания
            try
            {
                Guid g = PowerPlan.Active();
                string nm = g.ToString();
                foreach (PowerScheme s in PowerPlan.List()) if (s.Id == g) { nm = s.Name; break; }
                list.Add(new CpItem { Type = "power", Key = "power", Name = Lang.S("Активный план", "Active plan"), Value = g.ToString(), Extra = nm });
            }
            catch (Exception ex) { ErrorLog.Write("checkpoint power", ex); }

            // установленные программы
            try
            {
                foreach (PcRow p in InstalledApps.Read())
                    list.Add(new CpItem { Type = "prog", Key = p.Name, Name = p.Name, Value = p.Ver ?? "" });
            }
            catch (Exception ex) { ErrorLog.Write("checkpoint programs", ex); }

            return list;
        }

        public static List<CheckpointInfo> All()
        {
            var res = new List<CheckpointInfo>();
            try
            {
                foreach (string f in Directory.GetFiles(Dir, "cp-*.txt"))
                {
                    try
                    {
                        using (var sr = new StreamReader(f, Encoding.UTF8))
                        {
                            string head = sr.ReadLine();
                            if (string.IsNullOrEmpty(head)) continue;
                            string[] h = head.Split('\t');
                            if (h.Length < 4 || h[0] != "CP1") continue;
                            long ticks; if (!long.TryParse(h[1], NumberStyles.Integer, Inv, out ticks)) continue;
                            var ci = new CheckpointInfo { File = f, Time = new DateTime(ticks), Auto = h[2] == "1", Name = h[3] };
                            int n = 0;
                            string line;
                            while ((line = sr.ReadLine()) != null) if (line.StartsWith("T\t", StringComparison.Ordinal)) n++;
                            ci.Count = n;
                            res.Add(ci);
                        }
                    }
                    catch { }
                }
            }
            catch (Exception ex) { ErrorLog.Write("checkpoint list", ex); }
            res.Sort(delegate(CheckpointInfo a, CheckpointInfo b) { return b.Time.CompareTo(a.Time); });
            return res;
        }

        static void Prune()
        {
            List<CheckpointInfo> all = All();
            for (int i = MaxKeep; i < all.Count; i++)
            {
                try { File.Delete(all[i].File); } catch { }
            }
        }

        public static CheckpointInfo Take(string name, bool auto)
        {
            HashSet<string> partial;
            List<CpItem> items = Collect(out partial);
            DateTime now = DateTime.Now;
            var sb = new StringBuilder();
            sb.Append("CP1\t").Append(now.Ticks.ToString(Inv)).Append('\t').Append(auto ? "1" : "0").Append('\t').Append(Clean(name)).Append('\n');
            // категории, которые не удалось прочитать целиком: по такому снимку откат их не трогает
            foreach (string pt in partial) sb.Append("P\t").Append(Clean(pt)).Append('\n');
            foreach (CpItem it in items)
                sb.Append("T\t").Append(Clean(it.Type)).Append('\t').Append(Clean(it.Key)).Append('\t').Append(Clean(it.Name)).Append('\t')
                  .Append(Clean(it.Value)).Append('\t').Append(Clean(it.Extra)).Append('\n');
            string file = Path.Combine(Dir, "cp-" + now.ToString("yyyyMMdd-HHmmss", Inv) + ".txt");
            AtomicFile.WriteAllText(file, sb.ToString());
            Prune();
            ActionLog.Add(0, Lang.S("Чекпоинт создан: ", "Checkpoint taken: ") + name + " (" + items.Count + ")");
            return new CheckpointInfo { File = file, Time = now, Name = name, Auto = auto, Count = items.Count };
        }

        /// <summary>Автоматическая точка в фоне, не чаще одного раза в minGapMin минут.</summary>
        public static void TakeAuto(string name, int minGapMin)
        {
            lock (Gate)
            {
                DateTime now = DateTime.Now;
                if (_lastAuto != DateTime.MinValue && (now - _lastAuto).TotalMinutes < Math.Max(1, minGapMin)) return;
                _lastAuto = now;
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { Take(name, true); } catch (Exception ex) { ErrorLog.Write("checkpoint auto", ex); }
            });
        }

        public static List<CpItem> Load(CheckpointInfo info)
        {
            var res = new List<CpItem>();
            if (info == null) return res;
            try
            {
                foreach (string line in File.ReadAllLines(info.File, Encoding.UTF8))
                {
                    string[] f = line.Split('\t');
                    if (f.Length >= 5 && f[0] == "T")
                        res.Add(new CpItem { Type = f[1], Key = f[2], Name = f[3], Value = f[4], Extra = f.Length > 5 ? f[5] : "" });
                }
            }
            catch (Exception ex) { ErrorLog.Write("checkpoint load", ex); }
            return res;
        }

        /// <summary>Категории, неполные в снимке (строки «P»): такие не восстанавливаем, чтобы не отключить лишнего.</summary>
        static HashSet<string> LoadPartial(CheckpointInfo info)
        {
            var res = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (info == null) return res;
            try
            {
                foreach (string line in File.ReadAllLines(info.File, Encoding.UTF8))
                {
                    string[] f = line.Split('\t');
                    if (f.Length >= 2 && f[0] == "P") res.Add(f[1]);
                }
            }
            catch (Exception ex) { ErrorLog.Write("checkpoint partial", ex); }
            return res;
        }

        static string ShowValue(CpItem it)
        {
            if (it.Type == "auto" || it.Type == "task") return it.Value == "1" ? Lang.S("включено", "enabled") : Lang.S("отключено", "disabled");
            if (it.Type == "power") return it.Extra.Length > 0 ? it.Extra : it.Value;
            if (it.Type == "prog") return (it.Value ?? "").Length > 0 ? Lang.S("версия ", "version ") + it.Value : Lang.S("установлена", "installed");
            if (it.Type == "svc") return it.Value + (it.Extra == "1" ? Lang.S(" (отложенный)", " (delayed)") : "");
            return it.Value ?? "";
        }

        static CpDiff Show(string type, string key, string name, string value)
        {
            return new CpDiff { Type = type, Key = key, Name = name, After = value };
        }

        /// <summary>Сравнить два набора: old — раньше, cur — сейчас. Change 1 — добавлено, 2 — удалено, 3 — изменено.</summary>
        public static List<CpDiff> Diff(List<CpItem> oldItems, List<CpItem> curItems)
        {
            var res = new List<CpDiff>();
            var map = new Dictionary<string, CpItem>(StringComparer.OrdinalIgnoreCase);
            if (oldItems != null) foreach (CpItem it in oldItems) map[it.Type + "|" + it.Key] = it;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (curItems != null)
                foreach (CpItem it in curItems)
                {
                    string k = it.Type + "|" + it.Key;
                    seen.Add(k);
                    CpItem was;
                    if (!map.TryGetValue(k, out was))
                        res.Add(new CpDiff { Type = it.Type, Key = it.Key, Name = it.Name, After = ShowValue(it), AfterRaw = it.Value, Change = 1 });
                    else if (!string.Equals(was.Value, it.Value, StringComparison.Ordinal) || !string.Equals(was.Extra, it.Extra, StringComparison.Ordinal))
                        res.Add(new CpDiff { Type = it.Type, Key = it.Key, Name = it.Name, Before = ShowValue(was), After = ShowValue(it), BeforeRaw = was.Value, AfterRaw = it.Value, Change = 3 });
                }
            if (oldItems != null)
                foreach (CpItem it in oldItems)
                {
                    if (seen.Contains(it.Type + "|" + it.Key)) continue;
                    res.Add(new CpDiff { Type = it.Type, Key = it.Key, Name = it.Name, Before = ShowValue(it), After = "", BeforeRaw = it.Value, Change = 2 });
                }
            res.Sort(delegate(CpDiff a, CpDiff b)
            {
                int c = a.Change.CompareTo(b.Change);
                if (c != 0) return c;
                c = string.Compare(a.Type, b.Type, StringComparison.Ordinal);
                return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            });
            return res;
        }

        public static List<CpDiff> DiffWithNow(CheckpointInfo info)
        {
            HashSet<string> partial;
            return Diff(Load(info), Collect(out partial));
        }

        static StartupItem FindAuto(string kindText, string regName, string reference, string name)
        {
            int kind; int.TryParse(kindText, NumberStyles.Integer, Inv, out kind);
            for (int pass = 0; pass < 2; pass++)
            {
                List<StartupItem> items = Autostart.Items;
                if (items != null)
                    foreach (StartupItem it in items)
                        if (it.Kind == kind && (regName.Length == 0 || it.RegName == regName) && (reference.Length == 0 || it.Ref == reference)
                            && (pass == 1 || string.Equals(it.Name, name, StringComparison.OrdinalIgnoreCase) || name.Length == 0)) return it;
                if (pass == 0)
                {
                    var done = new ManualResetEvent(false);
                    try { Autostart.Run(delegate { try { done.Set(); } catch { } }); } catch { }
                    done.WaitOne(8000);
                }
            }
            return null;
        }

        static int Sc(string args)
        {
            try
            {
                var psi = new ProcessStartInfo("sc.exe", args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    p.StandardOutput.ReadToEnd();
                    p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(40000)) { try { p.Kill(); } catch { } return -1; }
                    return p.ExitCode;
                }
            }
            catch (Exception ex) { ErrorLog.Write("checkpoint sc", ex); return -1; }
        }

        /// <summary>Откатить выбранные различия к состоянию чекпоинта. Пустая строка — успех.</summary>
        public static string Restore(CheckpointInfo info, List<CpDiff> selected)
        {
            LastSkipped = 0;
            if (info == null || selected == null) return "";
            var errs = new List<string>();
            List<CpItem> cp = Load(info);
            var cpMap = new Dictionary<string, CpItem>(StringComparer.OrdinalIgnoreCase);
            foreach (CpItem it in cp) cpMap[it.Type + "|" + it.Key] = it;
            HashSet<string> partial = LoadPartial(info);

            foreach (CpDiff d in selected)
            {
                try
                {
                    // снимок категории неполный (например, планировщик не ответил): откат её не трогает,
                    // иначе «Откатить всё» отключило бы все задачи и автозагрузку, которых просто нет в снимке
                    if (partial.Contains(d.Type)) { LastSkipped++; continue; }
                    CpItem was;
                    cpMap.TryGetValue(d.Type + "|" + d.Key, out was);
                    if (d.Type == "svc" && d.Change == 3 && was != null)
                    {
                        string target = d.BeforeRaw;
                        if (string.Equals(target, d.AfterRaw, StringComparison.OrdinalIgnoreCase)) continue;
                        int code = Sc("config \"" + d.Key + "\" start= " + ChangeLog.StartArgOf(target, was.Extra == "1"));
                        if (code != 0) { errs.Add(d.Name + ": sc.exe " + code); continue; }
                        ChangeLog.Record("svc_type", Lang.S("Чекпоинт «", "Checkpoint “") + info.Name + Lang.S("»: тип запуска службы «", "”: startup type of “") + d.Name + "»: " + target,
                            Lang.S("Вернуть тип запуска службы «", "Restore startup type of “") + d.Key + "»", d.Key, d.AfterRaw);
                    }
                    else if (d.Type == "auto" && d.Change != 2)
                    {
                        bool want = d.Change == 3 ? d.BeforeRaw == "1" : false;
                        bool cur = d.AfterRaw == "1";
                        if (cur == want) continue;
                        string[] k = d.Key.Split('|');
                        string kindT = k.Length > 0 ? k[0] : "0";
                        string reg = k.Length > 1 ? k[1] : "";
                        string rf = k.Length > 2 ? k[2] : "";
                        StartupItem it = FindAuto(kindT, reg, rf, d.Name);
                        if (it == null) { errs.Add(d.Name + ": " + Lang.S("запись автозагрузки не найдена", "startup entry not found")); continue; }
                        string r = Autostart.SetEnabled(it, want);
                        if (!string.IsNullOrEmpty(r)) { errs.Add(d.Name + ": " + r); continue; }
                        ChangeLog.Record("autostart", Lang.S("Чекпоинт «", "Checkpoint “") + info.Name + Lang.S("»: автозагрузка «", "”: startup “") + d.Name + "»",
                            (want ? Lang.S("Отключить автозагрузку ", "Disable startup ") : Lang.S("Включить автозагрузку ", "Enable startup ")) + d.Name,
                            it.Name, it.Kind + "|" + it.RegName + "|" + it.Ref + "|" + (want ? "0" : "1"));
                    }
                    else if (d.Type == "task" && d.Change != 2)
                    {
                        bool want = d.Change == 3 ? d.BeforeRaw == "1" : false;
                        bool cur = d.AfterRaw == "1";
                        if (cur == want) continue;
                        SchedCollector.SetEnabled(d.Key, want);
                        ChangeLog.Record("sched", Lang.S("Чекпоинт «", "Checkpoint “") + info.Name + Lang.S("»: задача «", "”: task “") + d.Name + "»",
                            (want ? Lang.S("Отключить задачу ", "Disable task ") : Lang.S("Включить задачу ", "Enable task ")) + d.Name,
                            d.Key, want ? "disable" : "enable");
                    }
                    else if (d.Type == "power" && d.Change == 3)
                    {
                        Guid g;
                        if (Guid.TryParse(d.BeforeRaw, out g))
                        {
                            if (!PowerPlan.Set(g)) { errs.Add(Lang.S("Windows не приняла план питания", "Windows did not accept the power plan")); continue; }
                            ChangeLog.Record("power", Lang.S("Чекпоинт «", "Checkpoint “") + info.Name + Lang.S("»: план питания", "”: power plan"),
                                Lang.S("Вернуть план питания", "Restore the power plan"), d.AfterRaw, "");
                        }
                    }
                    else LastSkipped++;
                }
                catch (Exception ex)
                {
                    ErrorLog.Write("checkpoint restore " + d.Type, ex);
                    errs.Add(d.Name + ": " + ex.Message);
                }
            }
            return errs.Count == 0 ? "" : string.Join("; ", errs.ToArray());
        }
    }
}
