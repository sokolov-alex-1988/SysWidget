// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace SysWidget
{
    /// <summary>
    /// Правило для программы: постоянный приоритет и/или лимит нагрузки с действием. Приоритет применяется к каждому запущенному
    /// экземпляру (и к новым через несколько секунд после старта). Лимит срабатывает, когда программа держит нагрузку выше порога
    /// дольше заданного времени: тогда сообщение, снижение приоритета или завершение.
    /// </summary>
    public sealed class ProcRule
    {
        public string Name = "";            // имя exe в нижнем регистре
        public int Priority = -1;           // −1 не менять, 0 низкий, 1 ниже нормального, 2 нормальный, 3 выше нормального, 4 высокий
        public double CpuLimit;             // % всего процессора; 0 — не проверять
        public int OverSec = 30;            // сколько секунд нагрузка должна держаться выше порога
        public double MemLimitMB;           // рабочий набор процесса, МБ; 0 — не проверять
        public int Action;                  // 0 — сообщить, 1 — снизить приоритет, 2 — завершить
        public int Fired;                   // сколько раз сработал лимит
        public DateTime Last;               // когда в последний раз

        public static ProcessPriorityClass ToClass(int p)
        {
            switch (p)
            {
                case 0: return ProcessPriorityClass.Idle;
                case 1: return ProcessPriorityClass.BelowNormal;
                case 3: return ProcessPriorityClass.AboveNormal;
                case 4: return ProcessPriorityClass.High;
                default: return ProcessPriorityClass.Normal;
            }
        }

        public static string PriorityName(int p)
        {
            switch (p)
            {
                case 0: return Lang.S("Низкий", "Idle");
                case 1: return Lang.S("Ниже нормального", "Below normal");
                case 2: return Lang.S("Нормальный", "Normal");
                case 3: return Lang.S("Выше нормального", "Above normal");
                case 4: return Lang.S("Высокий", "High");
                default: return "—";
            }
        }

        public static string ActionName(int a)
        {
            return a == 2 ? Lang.S("Завершить", "End") : a == 1 ? Lang.S("Снизить приоритет", "Lower priority") : Lang.S("Сообщить", "Notify");
        }
    }

    /// <summary>
    /// Хранилище и проверка правил. Файл procrules.txt: «имя, приоритет, лимит ЦП, секунд, лимит ОЗУ, действие, сработало, последний раз»
    /// через табуляцию. Tick вызывается по таймеру раз в 3 секунды и без правил ничего не стоит; чужие процессы без прав администратора
    /// могут не открыться — тогда правило к ним просто не применяется.
    /// </summary>
    public static class ProcRules
    {
        static readonly object Gate = new object();
        static List<ProcRule> _rules;
        public static volatile int Version;
        /// <summary>Правило сообщило о превышении (вызывается из таймера окна, поток интерфейса).</summary>
        public static event Action<string> Alert;

        // состояние проверки: pid → [процессорное время, метка времени (тики)] и когда нагрузка начала превышать порог
        static readonly Dictionary<int, double[]> CpuPrev = new Dictionary<int, double[]>();
        static readonly Dictionary<string, DateTime> OverCpu = new Dictionary<string, DateTime>();
        static readonly Dictionary<string, DateTime> OverMem = new Dictionary<string, DateTime>();
        static readonly HashSet<string> Fired = new HashSet<string>();              // уже сработавшие эпизоды (pid|start|вид)
        static readonly HashSet<string> PrioDone = new HashSet<string>();           // pid|start, у которых приоритет уже выставлен
        static DateTime _lastClean = DateTime.Now;

        static string FilePath { get { return AppPaths.File_("procrules.txt"); } }

        static void EnsureLoaded()
        {
            if (_rules != null) return;
            _rules = new List<ProcRule>();
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    string[] f = line.Split('\t');
                    if (f.Length < 6 || f[0].Trim().Length == 0) continue;
                    var r = new ProcRule();
                    r.Name = f[0].Trim().ToLowerInvariant();
                    int i; double d; long t;
                    if (int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out i)) r.Priority = i;
                    if (double.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out d)) r.CpuLimit = d;
                    if (int.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out i)) r.OverSec = Math.Max(5, i);
                    if (double.TryParse(f[4], NumberStyles.Float, CultureInfo.InvariantCulture, out d)) r.MemLimitMB = d;
                    if (int.TryParse(f[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out i)) r.Action = i;
                    if (f.Length > 6 && int.TryParse(f[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out i)) r.Fired = i;
                    if (f.Length > 7 && long.TryParse(f[7], NumberStyles.Integer, CultureInfo.InvariantCulture, out t)) r.Last = new DateTime(t);
                    _rules.Add(r);
                }
            }
            catch (Exception ex) { ErrorLog.Write("proc rules load", ex); }
        }

        static void Save()
        {
            var sb = new StringBuilder();
            foreach (ProcRule r in _rules)
                sb.Append(r.Name).Append('\t')
                  .Append(r.Priority.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(r.CpuLimit.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(r.OverSec.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(r.MemLimitMB.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(r.Action.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(r.Fired.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(r.Last.Ticks.ToString(CultureInfo.InvariantCulture)).Append('\n');
            AtomicFile.WriteAllText(FilePath, sb.ToString());
        }

        public static List<ProcRule> All()
        {
            lock (Gate) { EnsureLoaded(); return new List<ProcRule>(_rules); }
        }

        public static ProcRule Find(string name)
        {
            name = Norm(name);
            lock (Gate)
            {
                EnsureLoaded();
                foreach (ProcRule r in _rules) if (r.Name == name) return r;
            }
            return null;
        }

        public static string Norm(string name) { return Utils.NormProcessName(name); }

        /// <summary>Добавить или заменить правило. Пустая строка — успех, иначе причина отказа.</summary>
        public static string Save(ProcRule rule, ICollection<string> protectedNames)
        {
            return SaveCore(rule, protectedNames, true);
        }

        static string SaveCore(ProcRule rule, ICollection<string> protectedNames, bool record)
        {
            rule.Name = Norm(rule.Name);
            if (rule.Name.Length == 0) return Lang.S("Не указана программа.", "No program given.");
            string self = "";
            try { self = Process.GetCurrentProcess().ProcessName.ToLowerInvariant() + ".exe"; } catch { }
            if (rule.Name == self) return Lang.S("Это сам SysWidget.", "This is SysWidget itself.");
            if (protectedNames != null)
                foreach (string p in protectedNames)
                    if (string.Equals(Norm(p), rule.Name, StringComparison.OrdinalIgnoreCase))
                        return Lang.S("Это системный процесс Windows: правила для него не создаются.", "This is a Windows system process: rules are not created for it.");
            if (rule.Priority < 0 && rule.CpuLimit <= 0 && rule.MemLimitMB <= 0)
                return Lang.S("Правило пустое: задайте приоритет или лимит.", "The rule is empty: set a priority or a limit.");
            if (rule.CpuLimit > 100) rule.CpuLimit = 100;
            if (rule.OverSec < 5) rule.OverSec = 5;
            bool isNew;
            lock (Gate)
            {
                EnsureLoaded();
                ProcRule old = null;
                foreach (ProcRule r in _rules) if (r.Name == rule.Name) { old = r; break; }
                isNew = old == null;
                if (old != null) { rule.Fired = old.Fired; rule.Last = old.Last; _rules[_rules.IndexOf(old)] = rule; }
                else _rules.Add(rule);
                Save();
                Version++;
                lock (PrioDone) PrioDone.Clear();      // новый приоритет применится к уже запущенным
            }
            ActionLog.Add(2, (isNew ? Lang.S("Правило добавлено: ", "Rule added: ") : Lang.S("Правило изменено: ", "Rule changed: ")) + Describe(rule));
            if (record && isNew)
                ChangeLog.Record("rule", Lang.S("Правило добавлено: ", "Rule added: ") + Describe(rule),
                    Lang.S("Удалить правило ", "Delete rule ") + rule.Name, rule.Name, "");
            return "";
        }

        /// <summary>Удалить правило, сохранив его в журнале отката (можно вернуть).</summary>
        public static void RemoveAndRemember(string name)
        {
            name = Norm(name);
            ProcRule old = null;
            lock (Gate)
            {
                EnsureLoaded();
                foreach (ProcRule r in _rules) if (r.Name == name) { old = r; break; }
            }
            if (old == null) return;
            string packed = old.Priority.ToString(CultureInfo.InvariantCulture) + "|" + old.CpuLimit.ToString("0.##", CultureInfo.InvariantCulture) + "|"
                + old.OverSec.ToString(CultureInfo.InvariantCulture) + "|" + old.MemLimitMB.ToString("0.##", CultureInfo.InvariantCulture) + "|" + old.Action.ToString(CultureInfo.InvariantCulture);
            string desc = Describe(old);
            Remove(name);
            ChangeLog.Record("rule_restore", Lang.S("Правило удалено: ", "Rule deleted: ") + desc,
                Lang.S("Вернуть правило ", "Restore rule ") + name, name, packed);
        }

        /// <summary>Вернуть удалённое правило из журнала отката.</summary>
        public static string RestorePacked(string name, string packed)
        {
            string[] f = (packed ?? "").Split('|');
            if (f.Length < 5) return Lang.S("Повреждённая запись.", "Corrupted entry.");
            var r = new ProcRule { Name = name };
            int v; double d;
            if (int.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) r.Priority = v;
            if (double.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out d)) r.CpuLimit = d;
            if (int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) r.OverSec = v;
            if (double.TryParse(f[3], NumberStyles.Float, CultureInfo.InvariantCulture, out d)) r.MemLimitMB = d;
            if (int.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) r.Action = v;
            return SaveCore(r, null, false);
        }

        public static void Remove(string name)
        {
            name = Norm(name);
            lock (Gate)
            {
                EnsureLoaded();
                if (_rules.RemoveAll(delegate(ProcRule r) { return r.Name == name; }) == 0) return;
                Save();
                Version++;
            }
            ActionLog.Add(2, Lang.S("Правило удалено: ", "Rule removed: ") + name);
        }

        public static string Describe(ProcRule r)
        {
            var parts = new List<string>();
            if (r.Priority >= 0) parts.Add(Lang.S("приоритет ", "priority ") + ProcRule.PriorityName(r.Priority).ToLowerInvariant());
            if (r.CpuLimit > 0) parts.Add(Lang.S("ЦП > ", "CPU > ") + r.CpuLimit.ToString("0", CultureInfo.InvariantCulture) + "% " + Lang.S("дольше ", "for ") + r.OverSec + Lang.S(" с", " s"));
            if (r.MemLimitMB > 0) parts.Add(Lang.S("ОЗУ > ", "RAM > ") + r.MemLimitMB.ToString("0", CultureInfo.InvariantCulture) + Lang.S(" МБ", " MB"));
            string s = r.Name + ": " + string.Join(", ", parts.ToArray());
            if (r.CpuLimit > 0 || r.MemLimitMB > 0) s += " → " + ProcRule.ActionName(r.Action).ToLowerInvariant();
            return s;
        }

        // ------------------------------------------------------------ проверка

        /// <summary>Проверка правил: раз в 3 секунды.</summary>
        public static void Tick()
        {
            List<ProcRule> list;
            lock (Gate)
            {
                EnsureLoaded();
                if (_rules.Count == 0) return;
                list = new List<ProcRule>(_rules);
            }
            DateTime now = DateTime.Now;
            int cores = Math.Max(1, Environment.ProcessorCount);
            bool changed = false;

            foreach (ProcRule rule in list)
            {
                string pn = rule.Name.EndsWith(".exe") ? rule.Name.Substring(0, rule.Name.Length - 4) : rule.Name;
                // системные и защитные процессы не трогаем даже старым правилом: это защита от правила,
                // добавленного до появления проверки, или вручную в файле
                if (!ProcessPanel.CanClose(pn)) continue;
                Process[] ps;
                try { ps = Process.GetProcessesByName(pn); } catch { continue; }
                double cpuSum = 0, memSum = 0;
                bool anyCpu = false;
                var alive = new List<Process>();
                foreach (Process p in ps)
                {
                    try
                    {
                        string key = p.Id + "|" + p.StartTime.Ticks;
                        // постоянный приоритет — один раз на экземпляр (пользователь потом может сменить вручную)
                        if (rule.Priority >= 0)
                        {
                            bool done;
                            lock (PrioDone) done = PrioDone.Contains(key);
                            if (!done)
                            {
                                try
                                {
                                    ProcessPriorityClass want = ProcRule.ToClass(rule.Priority);
                                    if (p.PriorityClass != want) p.PriorityClass = want;
                                    lock (PrioDone) PrioDone.Add(key);
                                }
                                catch { lock (PrioDone) PrioDone.Add(key); }
                            }
                        }
                        // нагрузка процесса
                        double cpuSec = p.TotalProcessorTime.TotalSeconds;
                        double[] prev;
                        if (CpuPrev.TryGetValue(p.Id, out prev) && prev.Length == 2)
                        {
                            double dt = (now.Ticks - (long)prev[1]) / (double)TimeSpan.TicksPerSecond;
                            if (dt > 0.5) { cpuSum += Math.Max(0, cpuSec - prev[0]) / dt / cores * 100.0; anyCpu = true; }
                        }
                        CpuPrev[p.Id] = new double[] { cpuSec, now.Ticks };
                        memSum += p.WorkingSet64 / 1048576.0;
                        alive.Add(p);
                    }
                    catch { p.Dispose(); }
                }

                bool cpuOver = rule.CpuLimit > 0 && anyCpu && cpuSum > rule.CpuLimit;
                bool memOver = rule.MemLimitMB > 0 && memSum > rule.MemLimitMB;
                string reason = null;
                if (cpuOver)
                {
                    DateTime since;
                    if (!OverCpu.TryGetValue(rule.Name, out since)) { since = now; OverCpu[rule.Name] = since; }
                    if ((now - since).TotalSeconds >= rule.OverSec && !Fired.Contains(rule.Name + "|cpu"))
                    {
                        Fired.Add(rule.Name + "|cpu");
                        reason = Lang.S("ЦП ", "CPU ") + cpuSum.ToString("0", CultureInfo.InvariantCulture) + "% " + Lang.S("уже ", "for ") + (int)(now - since).TotalSeconds + Lang.S(" с", " s");
                    }
                }
                else { OverCpu.Remove(rule.Name); Fired.Remove(rule.Name + "|cpu"); }
                if (memOver)
                {
                    DateTime since;
                    if (!OverMem.TryGetValue(rule.Name, out since)) { since = now; OverMem[rule.Name] = since; }
                    if ((now - since).TotalSeconds >= 10 && !Fired.Contains(rule.Name + "|mem"))
                    {
                        Fired.Add(rule.Name + "|mem");
                        string m = Lang.S("ОЗУ ", "RAM ") + memSum.ToString("0", CultureInfo.InvariantCulture) + Lang.S(" МБ", " MB");
                        reason = reason == null ? m : reason + ", " + m;
                    }
                }
                else { OverMem.Remove(rule.Name); Fired.Remove(rule.Name + "|mem"); }

                if (reason != null)
                {
                    string text = rule.Name + ": " + reason + " → " + ProcRule.ActionName(rule.Action).ToLowerInvariant();
                    int hit = 0;
                    foreach (Process p in alive)
                    {
                        try
                        {
                            if (rule.Action == 2) { p.Kill(); hit++; }
                            else if (rule.Action == 1) { p.PriorityClass = ProcessPriorityClass.BelowNormal; hit++; }
                        }
                        catch { }
                    }
                    lock (Gate) { rule.Fired++; rule.Last = now; changed = true; }
                    ActionLog.Add(2, Lang.S("Правило сработало: ", "Rule fired: ") + text);
                    Action<string> h = Alert;
                    if (h != null) { try { h(text); } catch { } }
                }
                foreach (Process p in alive) p.Dispose();
            }

            if (changed) { lock (Gate) { try { Save(); } catch { } Version++; } }

            // раз в минуту забываем завершившиеся процессы
            if ((now - _lastClean).TotalSeconds > 60)
            {
                _lastClean = now;
                var live = new HashSet<int>();
                try { foreach (Process p in Process.GetProcesses()) { live.Add(p.Id); p.Dispose(); } } catch { }
                var dead = new List<int>();
                foreach (int pid in CpuPrev.Keys) if (!live.Contains(pid)) dead.Add(pid);
                foreach (int pid in dead) CpuPrev.Remove(pid);
                lock (PrioDone) { if (PrioDone.Count > 2000) PrioDone.Clear(); }
            }
        }
    }
}
