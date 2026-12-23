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
    /// <summary>Одно обратимое изменение системы: что сделано и как это вернуть.</summary>
    public sealed class ChangeEntry
    {
        public DateTime Time;
        public DateTime Session;
        public DateTime UndoneAt;
        public bool Undone;
        public string Kind = "";      // svc, svc_type, autostart, sched, android, rule, quarantine, power
        public string Arg = "";
        public string Arg2 = "";
        public string Text = "";      // что сделано
        public string UndoText = "";  // что вернётся при откате
        public bool ThisSession { get { return Session == ChangeLog.SessionStart; } }
    }

    /// <summary>
    /// Журнал обратимых изменений ПК («Изменения и откат»): каждая правка, которую виджет может вернуть
    /// как было, записывается с «до/после» в changes.txt. Откат — по одной записи или всех за сессию
    /// (в обратном порядке). Поддерживаются: запуск/остановка служб и тип их запуска, включение и отключение
    /// автозагрузки и задач планировщика, правила процессов (добавленные), карантин (добавленные),
    /// план питания, отключение/удаление приложений Android для пользователя.
    /// </summary>
    public static class ChangeLog
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        const int Max = 300;
        static readonly object Gate = new object();
        static List<ChangeEntry> _items;
        public static readonly DateTime SessionStart = DateTime.Now;
        public static volatile int Version;

        static string FilePath { get { return AppPaths.File_("changes.txt"); } }

        static void EnsureLoaded()
        {
            if (_items != null) return;
            _items = new List<ChangeEntry>();
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    string[] f = line.Split('\t');
                    if (f.Length < 11) continue;
                    long t, ses, und; int undone;
                    if (!long.TryParse(f[0], NumberStyles.Integer, Inv, out t)) continue;
                    if (!long.TryParse(f[1], NumberStyles.Integer, Inv, out ses)) ses = 0;
                    if (!long.TryParse(f[2], NumberStyles.Integer, Inv, out und)) und = 0;
                    if (!int.TryParse(f[3], NumberStyles.Integer, Inv, out undone)) undone = 0;
                    _items.Add(new ChangeEntry
                    {
                        Time = new DateTime(t), Session = ses > 0 ? new DateTime(ses) : DateTime.MinValue,
                        Undone = undone != 0, UndoneAt = und > 0 ? new DateTime(und) : DateTime.MinValue,
                        Kind = f[4], Arg = f[5], Arg2 = f[6], Text = f[7], UndoText = f[8]
                    });
                }
            }
            catch (Exception ex) { ErrorLog.Write("changes load", ex); }
        }

        static void Save()
        {
            var sb = new StringBuilder();
            foreach (ChangeEntry e in _items)
            {
                sb.Append(e.Time.Ticks.ToString(Inv)).Append('\t')
                  .Append(e.Session.Ticks.ToString(Inv)).Append('\t')
                  .Append(e.UndoneAt.Ticks.ToString(Inv)).Append('\t')
                  .Append(e.Undone ? "1" : "0").Append('\t')
                  .Append(Clean(e.Kind)).Append('\t')
                  .Append(Clean(e.Arg)).Append('\t')
                  .Append(Clean(e.Arg2)).Append('\t')
                  .Append(Clean(e.Text)).Append('\t')
                  .Append(Clean(e.UndoText)).Append('\t')
                  .Append('\n');
            }
            try { AtomicFile.WriteAllText(FilePath, sb.ToString()); }
            catch (Exception ex) { ErrorLog.Write("changes save", ex); }
        }

        static string Clean(string s)
        {
            return (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
        }

        /// <summary>Записать обратимое изменение. undoText — короткая подпись кнопки отката.</summary>
        public static void Record(string kind, string text, string undoText, string arg, string arg2)
        {
            try
            {
                lock (Gate)
                {
                    EnsureLoaded();
                    _items.Add(new ChangeEntry
                    {
                        Time = DateTime.Now, Session = SessionStart, Kind = kind, Arg = arg ?? "", Arg2 = arg2 ?? "",
                        Text = Clean(text), UndoText = Clean(undoText)
                    });
                    while (_items.Count > Max) _items.RemoveAt(0);
                    Save();
                    Version++;
                }
            }
            catch (Exception ex) { ErrorLog.Write("changes record", ex); }
            // «чекпоинт перед любым действием»: не чаще раза в 30 минут, в фоне
            try { CheckpointStore.TakeAuto(Lang.S("Авто: перед изменениями", "Auto: before changes"), 30); } catch { }
        }

        /// <summary>Все изменения, новые первыми.</summary>
        public static List<ChangeEntry> All()
        {
            lock (Gate)
            {
                EnsureLoaded();
                var l = new List<ChangeEntry>(_items);
                l.Reverse();
                return l;
            }
        }

        /// <summary>Неоткаченные изменения этой сессии, новые первыми.</summary>
        public static List<ChangeEntry> SessionUndoable()
        {
            lock (Gate)
            {
                EnsureLoaded();
                var l = new List<ChangeEntry>();
                for (int i = _items.Count - 1; i >= 0; i--) if (!_items[i].Undone && _items[i].Session == SessionStart) l.Add(_items[i]);
                return l;
            }
        }

        // ------------------------------------------------------------ откат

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
            catch (Exception ex) { ErrorLog.Write("change sc", ex); return -1; }
        }

        public static string StartArgOf(string startMode, bool delayed)
        {
            string m = (startMode ?? "").ToLowerInvariant();
            if (m == "auto") return delayed ? "delayed-auto" : "auto";
            if (m == "manual") return "demand";
            if (m == "boot") return "boot";
            if (m == "system") return "system";
            return "disabled";
        }

        static StartupItem FindAuto(string name, int kind, string regName, string reference)
        {
            List<StartupItem> items = Autostart.Items;
            if (items != null)
            {
                foreach (StartupItem it in items)
                    if (string.Equals(it.Name, name, StringComparison.OrdinalIgnoreCase) && it.Kind == kind
                        && (regName.Length == 0 || it.RegName == regName) && (reference.Length == 0 || it.Ref == reference)) return it;
            }
            // списка нет или запись обновилась — перечитать
            var done = new ManualResetEvent(false);
            try { Autostart.Run(delegate { try { done.Set(); } catch { } }); } catch { }
            done.WaitOne(8000);
            items = Autostart.Items;
            if (items != null)
            {
                foreach (StartupItem it in items)
                    if (string.Equals(it.Name, name, StringComparison.OrdinalIgnoreCase) && it.Kind == kind) return it;
            }
            return null;
        }

        /// <summary>
        /// Вернуть изменение как было. Пустая строка — успех; иначе причина отказа.
        /// Долгие операции (sc.exe, adb) блокируют поток — вызывать из фонового потока.
        /// </summary>
        public static string Undo(ChangeEntry e)
        {
            if (e == null || e.Undone) return Lang.S("Уже откачено.", "Already undone.");
            string err = "";
            try
            {
                switch (e.Kind)
                {
                    case "svc":
                    {
                        int code = Sc((e.Arg2 == "start" ? "start \"" : "stop \"") + e.Arg + "\"");
                        if (code != 0 && code != 1056 && code != 1062) err = "sc.exe: " + code;
                        break;
                    }
                    case "svc_type":
                    {
                        int code = Sc("config \"" + e.Arg + "\" start= " + e.Arg2);
                        if (code != 0) err = "sc.exe: " + code;
                        break;
                    }
                    case "autostart":
                    {
                        string[] f = e.Arg2.Split('|');
                        if (f.Length < 4) { err = Lang.S("Повреждённая запись.", "Corrupted entry."); break; }
                        int kind; int.TryParse(f[0], NumberStyles.Integer, Inv, out kind);
                        StartupItem it = FindAuto(e.Arg, kind, f[1], f[2]);
                        if (it == null) { err = Lang.S("Запись автозагрузки не найдена.", "Startup entry not found."); break; }
                        bool enable = f[3] == "1";
                        string r = Autostart.SetEnabled(it, enable);
                        if (!string.IsNullOrEmpty(r)) err = r;
                        break;
                    }
                    case "sched":
                    {
                        SchedCollector.SetEnabled(e.Arg, e.Arg2 == "enable");
                        break;
                    }
                    case "android":
                    {
                        string[] f = e.Arg2.Split('|');
                        if (f.Length < 2) { err = Lang.S("Повреждённая запись.", "Corrupted entry."); break; }
                        int code = -1; string outp = "";
                        if (f[0] == "restore") outp = AndroidApps.Restore(e.Arg, f[1], out code);
                        else if (f[0] == "enable") outp = AndroidApps.Enable(e.Arg, f[1], out code);
                        else if (f[0] == "disable") outp = AndroidApps.Disable(e.Arg, f[1], out code);
                        if (code != 0) err = (outp ?? "").Trim();
                        break;
                    }
                    case "rule":
                    {
                        ProcRules.Remove(e.Arg);
                        break;
                    }
                    case "rule_restore":
                    {
                        string r = ProcRules.RestorePacked(e.Arg, e.Arg2);
                        if (!string.IsNullOrEmpty(r)) err = r;
                        break;
                    }
                    case "quarantine_restore":
                    {
                        string r = Quarantine.RestorePacked(e.Arg, e.Arg2);
                        if (!string.IsNullOrEmpty(r)) err = r;
                        break;
                    }
                    case "delay":
                    {
                        string[] f = e.Arg2.Split('|');
                        if (f.Length < 5) { err = Lang.S("Повреждённая запись.", "Corrupted entry."); break; }
                        int oldMode; int.TryParse(f[0], NumberStyles.Integer, Inv, out oldMode);
                        int oldSec; int.TryParse(f[1], NumberStyles.Integer, Inv, out oldSec);
                        int kind; int.TryParse(f[2], NumberStyles.Integer, Inv, out kind);
                        StartupItem it = FindAuto(e.Arg, kind, f[3], f[4]);
                        if (it == null) { err = Lang.S("Запись автозагрузки не найдена.", "Startup entry not found."); break; }
                        int target = oldMode == 0 ? 0 : oldMode == 3 ? 1 : oldSec;
                        string r = Autostart.SetDelay(it, target);
                        if (!string.IsNullOrEmpty(r)) err = r;
                        break;
                    }
                    case "fw_reblock":
                    {
                        string r = FwBlock.Block(e.Arg);
                        if (r != null) err = r;
                        break;
                    }
                    case "fwblock":
                    {
                        string r = FwBlock.Unblock(e.Arg);
                        if (r != null) err = r;
                        break;
                    }
                    case "fw":
                    {
                        string r = InstallWatch.SetFirewallEnabled(e.Arg, e.Arg2, true);
                        if (r.Length > 0) err = r;
                        break;
                    }
                    case "quarantine":
                    {
                        Quarantine.Remove(e.Arg);
                        break;
                    }
                    case "reg":
                    {
                        string r = GameTweaks.RestoreReg(e.Arg, e.Arg2);
                        if (!string.IsNullOrEmpty(r)) err = r;
                        break;
                    }
                    case "regpair":
                    {
                        string[] specs = (e.Arg ?? "").Split(new[] { ";;" }, StringSplitOptions.None);
                        string[] prevs = (e.Arg2 ?? "").Split('|');
                        for (int i = 0; i < specs.Length && i < prevs.Length; i++)
                        {
                            string r = GameTweaks.RestoreReg(specs[i], prevs[i]);
                            if (!string.IsNullOrEmpty(r) && err.Length == 0) err = r;
                        }
                        break;
                    }
                    case "power":
                    {
                        Guid g;
                        if (Guid.TryParse(e.Arg, out g))
                        {
                            if (!PowerPlan.Set(g)) err = Lang.S("Windows не приняла план питания.", "Windows did not accept the power plan.");
                        }
                        break;
                    }
                    default:
                        err = Lang.S("Для этого изменения откат не поддерживается.", "This change cannot be undone.");
                        break;
                }
            }
            catch (Exception ex) { ErrorLog.Write("change undo " + e.Kind, ex); err = ex.Message; }

            if (err.Length == 0)
            {
                lock (Gate)
                {
                    EnsureLoaded();
                    e.Undone = true;
                    e.UndoneAt = DateTime.Now;
                    Save();
                    Version++;
                }
                ActionLog.Add(0, Lang.S("Откат: ", "Reverted: ") + e.UndoText);
            }
            return err;
        }
    }
}
