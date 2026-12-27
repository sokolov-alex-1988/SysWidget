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
    public static partial class AppCleanup
    {
        // ============================================================ очистка

        /// <summary>
        /// Удалить отмеченные остатки. Программа работает с правами администратора: файлы и ключи
        /// удаляются сразу, действия, требующие прав, выполняются тем же процессом.
        /// </summary>
        public static CleanResult Clean(List<LeftoverItem> items, Action<string> progress)
        {
            var res = new CleanResult();
            var ops = new List<string>();
            var opRefs = new List<LeftoverItem>();
            string backupDir = Path.Combine(AppPaths.DataDir, "backup", "uninstall-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", Inv));

            foreach (LeftoverItem it in items)
            {
                if (!it.Checked) continue;
                if (progress != null) progress(Lang.S("удаляю: ", "deleting: ") + it.Name);
                switch (it.Kind)
                {
                    case "folder":
                    case "file":
                    case "shortcut":
                        {
                            long freed = 0;
                            string err = DeletePath(it.Path, ref freed);
                            if (err == null)
                            {
                                res.Deleted++; res.Freed += freed; res.Done.Add(it.Path);
                                CleanEmptyParent(it.Path);
                            }
                            else if (err == "ACCESS")
                            {
                                ops.Add("DEL\t" + it.Path);
                                opRefs.Add(it);
                            }
                            else { res.Failed++; res.Errors.Add(it.Path + ": " + err); }
                        }
                        break;
                    case "regkey":
                        if (string.Equals(it.Hive, "HKCU", StringComparison.OrdinalIgnoreCase))
                        {
                            string bf = Path.Combine(backupDir, SafeName(it.Key) + ".reg");
                            BackupReg(it.Hive, it.View, it.Key, bf);
                            string err = DeleteRegKey(it.Hive, it.View, it.Key);
                            if (err == null) { res.Deleted++; res.Done.Add(it.Path); }
                            else { res.Failed++; res.Errors.Add(it.Path + ": " + err); }
                        }
                        else
                        {
                            ops.Add("REG\t" + it.Hive + "\t" + it.View.ToString(Inv) + "\t" + it.Key + "\t" + Path.Combine(backupDir, SafeName(it.Key) + ".reg"));
                            opRefs.Add(it);
                        }
                        break;
                    case "regval":
                        if (string.Equals(it.Hive, "HKCU", StringComparison.OrdinalIgnoreCase))
                        {
                            string err = DeleteRegValue(it.Hive, it.View, it.Key, it.ValueName);
                            if (err == null) { res.Deleted++; res.Done.Add(it.Path); }
                            else { res.Failed++; res.Errors.Add(it.Path + ": " + err); }
                        }
                        else
                        {
                            ops.Add("REGVAL\t" + it.Hive + "\t" + it.View.ToString(Inv) + "\t" + it.Key + "\t" + it.ValueName);
                            opRefs.Add(it);
                        }
                        break;
                    case "service":
                        ops.Add("SVC\t" + it.Key);
                        opRefs.Add(it);
                        break;
                    case "task":
                        ops.Add("TASK\t" + it.Path);
                        opRefs.Add(it);
                        break;
                    case "firewall":
                        ops.Add("FWVALUE\t" + it.ValueName);
                        opRefs.Add(it);
                        break;
                    default:
                        break;
                }
            }

            if (ops.Count > 0)
            {
                if (progress != null) progress(Lang.S("удаляю с правами администратора: ", "deleting with administrator rights: ") + ops.Count);
                List<string> results;
                string jerr = RunCleanOps(ops, out results);
                if (jerr != null)
                {
                    for (int i = 0; i < opRefs.Count; i++) { res.Failed++; res.Errors.Add(Label(opRefs[i]) + ": " + jerr); }
                }
                else
                {
                    for (int i = 0; i < opRefs.Count; i++)
                    {
                        string rr = i < results.Count ? results[i] : "OK";
                        LeftoverItem it = opRefs[i];
                        if (rr == "OK" || rr.StartsWith("OK\t"))
                        {
                            res.Deleted++;
                            res.Freed += it.Bytes;
                            res.Done.Add(it.Path);
                            if (it.Kind == "folder") CleanEmptyParent(it.Path);
                        }
                        else
                        {
                            string msg = rr.StartsWith("ERR\t") ? rr.Substring(4) : rr;
                            res.Failed++;
                            res.Errors.Add(Label(it) + ": " + msg);
                        }
                    }
                }
            }

            return res;
        }

        static string Label(LeftoverItem it)
        {
            return it.Name.Length > 0 ? it.Name + " (" + it.Path + ")" : it.Path;
        }

        static string SafeName(string s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length && sb.Length < 60; i++)
            {
                char c = s[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-') sb.Append(c); else if (c == '\\') sb.Append('_');
            }
            return sb.Length == 0 ? "key" : sb.ToString();
        }

        /// <summary>Если после удаления вложенной папки родитель (например, издатель в AppData) опустел — убрать и его.</summary>
        static void CleanEmptyParent(string deletedPath)
        {
            try
            {
                string parent = Path.GetDirectoryName(deletedPath.TrimEnd('\\'));
                if (string.IsNullOrEmpty(parent) || IsProtectedPath(parent)) return;
                string root;
                lock (EmptyGate)
                {
                    if (!EmptyParents.TryGetValue(parent.ToLowerInvariant(), out root)) return;
                    EmptyParents.Remove(parent.ToLowerInvariant());
                }
                if (!Directory.Exists(parent)) return;
                if (Directory.GetFileSystemEntries(parent).Length == 0) Directory.Delete(parent, false);
            }
            catch { }
        }

        // ============================================================ операции с правами администратора

        /// <summary>
        /// Выполнить операции, требующие прав администратора (программа всегда с правами):
        /// DEL, REG, REGVAL, SVC, TASK, FWVALUE. null — выполнено; results — по строке на операцию («OK» или «ERR\tтекст»).
        /// </summary>
        static string RunCleanOps(List<string> ops, out List<string> results)
        {
            results = new List<string>();
            for (int i = 0; i < ops.Count; i++)
            {
                try { results.Add(ExecuteCleanOp(ops[i])); }
                catch (Exception ex) { results.Add("ERR\t" + CleanErr(ex.Message)); }
            }
            return null;
        }

        static string CleanErr(string s) { return (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '); }

        static string ExecuteCleanOp(string op)
        {
            string[] f = (op ?? "").Split('\t');
            if (f.Length < 2) return "ERR\t" + Lang.S("пустая операция", "empty operation");
            switch (f[0])
            {
                case "DEL":
                    {
                        if (IsProtectedPath(f[1])) return "ERR\t" + Lang.S("защищённый путь", "protected path");
                        long freed = 0;
                        string err = DeletePath(f[1], ref freed);
                        if (err == "ACCESS") err = Lang.S("нет доступа", "access denied");
                        return err == null ? "OK" : "ERR\t" + CleanErr(err);
                    }
                case "REG":
                    {
                        if (f.Length < 5) return "ERR\t" + Lang.S("неверная операция", "bad operation");
                        int view; int.TryParse(f[2], NumberStyles.Integer, Inv, out view);
                        BackupReg(f[1], view, f[3], f[4]);
                        string err = DeleteRegKey(f[1], view, f[3]);
                        return err == null ? "OK" : "ERR\t" + CleanErr(err);
                    }
                case "REGVAL":
                    {
                        if (f.Length < 5) return "ERR\t" + Lang.S("неверная операция", "bad operation");
                        int view; int.TryParse(f[2], NumberStyles.Integer, Inv, out view);
                        string err = DeleteRegValue(f[1], view, f[3], f[4]);
                        return err == null ? "OK" : "ERR\t" + CleanErr(err);
                    }
                case "SVC":
                    return StopDeleteService(f[1]);
                case "TASK":
                    return DeleteTask(f[1]);
                case "FWVALUE":
                    {
                        string err = DeleteFirewallRule(f[1]);
                        return err == null ? "OK" : "ERR\t" + CleanErr(err);
                    }
                default:
                    return "ERR\t" + Lang.S("неизвестная операция", "unknown operation");
            }
        }

        static string StopDeleteService(string name)
        {
            if (string.IsNullOrEmpty(name) || name.IndexOfAny(new[] { ' ', '\t', '"', '\'', '&', '|', '/', '\\' }) >= 0)
                return "ERR\t" + Lang.S("неверное имя службы", "bad service name");
            try
            {
                RunTool("sc.exe", "stop \"" + name + "\"", 15000);
                Thread.Sleep(1200);
                var psi = new ProcessStartInfo("sc.exe", "delete \"" + name + "\"");
                psi.CreateNoWindow = true; psi.UseShellExecute = false; psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.RedirectStandardError = true; psi.RedirectStandardOutput = true;
                using (Process p = Process.Start(psi))
                {
                    string o = p.StandardError.ReadToEnd() + " " + p.StandardOutput.ReadToEnd();
                    p.WaitForExit(15000);
                    if (p.ExitCode == 0) return "OK";
                    if (o.IndexOf("1060", StringComparison.Ordinal) >= 0) return "OK";      // службы уже нет
                    return "ERR\t" + CleanErr(o.Trim());
                }
            }
            catch (Exception ex) { return "ERR\t" + CleanErr(ex.Message); }
        }

        static string DeleteTask(string taskPath)
        {
            if (string.IsNullOrEmpty(taskPath) || !taskPath.StartsWith("\\", StringComparison.Ordinal)
                || taskPath.StartsWith("\\Microsoft\\", StringComparison.OrdinalIgnoreCase) || taskPath.IndexOf('"') >= 0)
                return "ERR\t" + Lang.S("неверный путь задачи", "bad task path");
            try
            {
                var psi = new ProcessStartInfo("schtasks.exe", " /Delete /TN \"" + taskPath + "\" /F");
                psi.CreateNoWindow = true; psi.UseShellExecute = false; psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.RedirectStandardError = true; psi.RedirectStandardOutput = true;
                using (Process p = Process.Start(psi))
                {
                    string o = p.StandardError.ReadToEnd() + " " + p.StandardOutput.ReadToEnd();
                    p.WaitForExit(15000);
                    return p.ExitCode == 0 ? "OK" : "ERR\t" + CleanErr(o.Trim());
                }
            }
            catch (Exception ex) { return "ERR\t" + CleanErr(ex.Message); }
        }

        static void RunTool(string exe, string args, int waitMs)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, args);
                psi.CreateNoWindow = true; psi.UseShellExecute = false; psi.WindowStyle = ProcessWindowStyle.Hidden;
                using (Process p = Process.Start(psi)) { if (p != null) p.WaitForExit(waitMs); }
            }
            catch { }
        }
    }
}
