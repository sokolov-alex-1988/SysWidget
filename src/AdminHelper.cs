// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Management;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace SysWidget
{
    /// <summary>Состояние накопителя по данным SMART (читается только с правами администратора).</summary>
    public sealed class DiskReliability
    {
        public int Index;
        public int TempC = -1;          // −1 — диск не отдаёт
        public int TempMaxC = -1;
        public int WearPct = -1;        // израсходованный ресурс SSD, %; −1 — неизвестно
        public long Hours = -1;         // наработка, часов
        public long ReadErrors = -1, WriteErrors = -1;
    }

    /// <summary>
    /// Необязательный режим «расширенные данные». Основной виджет работает без прав администратора
    /// и не требует их. Для данных, которые Windows отдаёт только администратору (температура и
    /// износ накопителя), пользователь по кнопке в настройках запускает ЭТОТ ЖЕ exe ещё раз с
    /// правами администратора (запрос UAC) в режиме «--helper». Помощник невидим, ничего не пишет
    /// на диск и не выполняет чужих команд: он только отвечает на три запроса по именованному
    /// каналу — PING, DISKS и QUIT. Канал доступен только вашей учётной записи (ACL по SID) и
    /// не принимает ничего, кроме этих слов. Помощник закрывается вместе с виджетом.
    ///
    /// ВАЖНО: раз повышенный процесс запускается из exe-файла, папка с программой должна быть
    /// недоступна для записи чужим программам (иначе вредоносная подмена файла получила бы
    /// права администратора при вашем согласии на UAC). Для переносной копии на флешке или
    /// в профиле пользователя режим включайте осознанно.
    /// </summary>
    public static class AdminHelper
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ============================================================ сервер (с правами администратора)

        /// <summary>Точка входа режима «--helper»; возвращает код выхода процесса.</summary>
        public static int RunServer(string[] args)
        {
            string pipe = Arg(args, "--pipe"), sid = Arg(args, "--sid"), ppid = Arg(args, "--ppid");
            int parent;
            if (pipe.Length == 0 || sid.Length == 0 || !int.TryParse(ppid, out parent)) return 2;

            // закрываемся вместе с виджетом
            var watch = new Thread(delegate()
            {
                try { using (Process p = Process.GetProcessById(parent)) p.WaitForExit(); } catch { }
                Environment.Exit(0);
            });
            watch.IsBackground = true;
            watch.Start();

            PipeSecurity ps = new PipeSecurity();
            ps.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(sid), PipeAccessRights.ReadWrite, AccessControlType.Allow));
            ps.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, AccessControlType.Allow));

            while (true)
            {
                try
                {
                    using (var server = new NamedPipeServerStream(pipe, PipeDirection.InOut, 1,
                        PipeTransmissionMode.Byte, PipeOptions.None, 8192, 8192, ps))
                    {
                        server.WaitForConnection();
                        string cmd = ReadLine(server, 1024);
                        string reply;
                        bool quit = false;
                        if (cmd.StartsWith("CLEAN ", StringComparison.Ordinal))
                            reply = RunCleanJob(cmd.Substring(6).Trim());
                        else if (cmd.StartsWith("BOOTS", StringComparison.Ordinal))
                            reply = BootsReply(cmd);
                        else
                        switch (cmd)
                        {
                            case "PING": reply = "OK"; break;
                            case "DISKS": reply = DisksReply(); break;
                            case "QUIT": reply = "BYE"; quit = true; break;
                            default: reply = "ERR"; break;
                        }
                        byte[] bytes = Encoding.UTF8.GetBytes(reply);
                        server.Write(bytes, 0, bytes.Length);
                        server.Flush();
                        try { server.WaitForPipeDrain(); } catch { }
                        try { server.Disconnect(); } catch { }
                        if (quit) return 0;
                    }
                }
                catch (Exception ex)
                {
                    ErrorLog.Write("helper loop", ex);
                    Thread.Sleep(500);
                }
            }
        }

        static string Arg(string[] a, string key)
        {
            for (int i = 0; i + 1 < a.Length; i++) if (a[i] == key) return a[i + 1];
            return "";
        }

        /// <summary>Читает одну строку (до перевода строки), не больше max символов.</summary>
        static string ReadLine(Stream s, int max)
        {
            var sb = new StringBuilder();
            var one = new byte[1];
            while (sb.Length < max)
            {
                if (s.Read(one, 0, 1) <= 0) break;
                char c = (char)one[0];
                if (c == '\n') break;
                if (c != '\r') sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        /// <summary>
        /// Строки «D|номер|темп|макс.темп|износ|часы|ошибки чтения|ошибки записи» по каждому диску.
        /// Класс MSFT_StorageReliabilityCounter читается только администратором.
        /// </summary>
        static string DisksReply()
        {
            var sb = new StringBuilder();
            try
            {
                var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
                scope.Connect();
                // счётчики надёжности отдаются через связь «диск → счётчик» (как у Get-StorageReliabilityCounter);
                // прямой перебор класса на многих машинах пуст
                using (var disks = new ManagementObjectSearcher(scope, new ObjectQuery(
                    "SELECT * FROM MSFT_PhysicalDisk")))
                using (var found = disks.Get())
                {
                    foreach (ManagementObject disk in found)
                    {
                        string id = Convert.ToString(disk["DeviceId"], Inv);
                        using (ManagementObjectCollection rel = disk.GetRelated("MSFT_StorageReliabilityCounter"))
                        {
                            foreach (ManagementBaseObject o in rel)
                            {
                                sb.Append("D|").Append(id).Append('|')
                                  .Append(Num(o, "Temperature")).Append('|').Append(Num(o, "TemperatureMax")).Append('|')
                                  .Append(Num(o, "Wear")).Append('|').Append(Num(o, "PowerOnHours")).Append('|')
                                  .Append(Num(o, "ReadErrorsTotal")).Append('|').Append(Num(o, "WriteErrorsTotal")).Append('\n');
                                break;
                            }
                        }
                    }
                }
                if (sb.Length == 0) sb.Append("E|no reliability data\n");
            }
            catch (Exception ex) { sb.Append("E|").Append(ex.Message.Replace('\n', ' ').Replace('|', '/')).Append('\n'); }
            return sb.ToString();
        }

        static string Num(ManagementBaseObject o, string name)
        {
            try
            {
                object v = o[name];
                if (v == null) return "-1";
                return Convert.ToInt64(v, Inv).ToString(Inv);
            }
            catch { return "-1"; }
        }

        /// <summary>
        /// История загрузок Windows для клиента: строки «B|ticks|мс загрузки|мс после входа|программ в автозагрузке»
        /// и «E|ошибка»; «N|» — журнал пуст. Читается только повышенным процессом: обычному журнал закрыт.
        /// </summary>
        static string BootsReply(string cmd)
        {
            int max = 10;
            if (cmd.Length > 5) int.TryParse(cmd.Substring(5).Trim(), NumberStyles.Integer, Inv, out max);
            if (max <= 0 || max > 30) max = 10;
            var sb = new StringBuilder();
            string err;
            List<BootInfo> list = PcDiag.BootHistory(max, out err);
            foreach (BootInfo b in list)
                sb.Append("B|").Append(b.Time.Ticks.ToString(Inv)).Append('|')
                  .Append(((long)Math.Round(b.BootMs)).ToString(Inv)).Append('|')
                  .Append(((long)Math.Round(b.PostMs)).ToString(Inv)).Append('|')
                  .Append(b.Apps.ToString(Inv)).Append('\n');
            if (!string.IsNullOrEmpty(err)) sb.Append("E|").Append(err.Replace('\n', ' ').Replace('|', '/')).Append('\n');
            if (sb.Length == 0) sb.Append("N|\n");
            return sb.ToString();
        }

        // ============================================================ клиент (обычный виджет)

        static string _pipe = "";
        static volatile bool _connected;
        static string _lastError = "";
        static readonly object Gate = new object();
        static readonly Dictionary<int, DiskReliability> _disks = new Dictionary<int, DiskReliability>();
        static DateTime _disksAt = DateTime.MinValue;
        static bool _disksBusy;

        /// <summary>Данные администратора доступны: подключён помощник или сама программа запущена с правами.</summary>
        public static bool Connected { get { return _connected || AdminMode.IsElevated; } }
        public static string LastError { get { return _lastError; } }

        /// <summary>
        /// Запустить помощника с правами администратора (покажет запрос UAC) и дождаться ответа.
        /// Возвращает пустую строку при успехе, иначе причину. Вызывать из фонового потока.
        /// </summary>
        public static string Launch()
        {
            if (_connected) return "";
            try
            {
                string pipe = "SysWidgetHelper." + Guid.NewGuid().ToString("N");
                string sid = WindowsIdentity.GetCurrent().User.Value;
                string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
                var psi = new ProcessStartInfo(exe,
                    "--helper --pipe " + pipe + " --sid " + sid + " --ppid " + Process.GetCurrentProcess().Id.ToString(Inv));
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                psi.WorkingDirectory = Path.GetDirectoryName(exe);
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                try { Process.Start(psi); }
                catch (Win32Exception ex)
                {
                    if (ex.NativeErrorCode == 1223) return _lastError = Lang.S("запрос UAC отклонён", "UAC prompt declined");
                    return _lastError = ex.Message;
                }

                _pipe = pipe;
                for (int i = 0; i < 40; i++)     // до 10 секунд
                {
                    Thread.Sleep(250);
                    if (Ask("PING", 400) == "OK") { _connected = true; _lastError = ""; return ""; }
                }
                return _lastError = Lang.S("помощник не ответил", "helper did not answer");
            }
            catch (Exception ex)
            {
                ErrorLog.Write("admin helper launch", ex);
                return _lastError = ex.Message;
            }
        }

        public static void Stop()
        {
            if (!_connected) return;
            try { Ask("QUIT", 800); } catch { }
            _connected = false;
            lock (Gate) { _disks.Clear(); _disksAt = DateTime.MinValue; }
        }

        /// <summary>
        /// История загрузок Windows из журнала Diagnostics-Performance. Журнал читается только администратором,
        /// поэтому без повышенных прав запускается помощник (запрос UAC). null — не удалось, error — причина.
        /// </summary>
        public static List<BootInfo> Boots(int max, out string error)
        {
            error = "";
            if (AdminMode.IsElevated) return PcDiag.BootHistory(max, out error);
            if (!_connected)
            {
                string le = Launch();
                if (le.Length > 0) { error = le; return null; }
            }
            string reply = Ask("BOOTS " + max.ToString(Inv), 15000);
            if (reply.Length == 0) { error = Lang.S("помощник не ответил", "helper did not answer"); return null; }
            var list = new List<BootInfo>();
            string helperErr = "";
            foreach (string line in reply.Split('\n'))
            {
                string[] p = line.Trim().Split('|');
                if (p.Length >= 5 && p[0] == "B")
                {
                    long ticks, ms, post;
                    int apps;
                    if (!long.TryParse(p[1], NumberStyles.Integer, Inv, out ticks)) continue;
                    if (!long.TryParse(p[2], NumberStyles.Integer, Inv, out ms)) continue;
                    long.TryParse(p[3], NumberStyles.Integer, Inv, out post);
                    int.TryParse(p[4], NumberStyles.Integer, Inv, out apps);
                    var b = new BootInfo();
                    b.Time = ticks > 0 && ticks < DateTime.MaxValue.Ticks ? new DateTime(ticks) : DateTime.MinValue;
                    b.BootMs = ms; b.PostMs = post; b.Apps = apps;
                    list.Add(b);
                }
                else if (p.Length >= 2 && p[0] == "E") helperErr = p[1];
            }
            if (helperErr.Length > 0) error = helperErr;
            return list;
        }

        static string Ask(string cmd, int timeoutMs)
        {
            try
            {
                using (var c = new NamedPipeClientStream(".", _pipe, PipeDirection.InOut))
                {
                    c.Connect(timeoutMs);
                    byte[] b = Encoding.ASCII.GetBytes(cmd + "\n");
                    c.Write(b, 0, b.Length);
                    c.Flush();
                    using (var r = new StreamReader(c, Encoding.UTF8)) return r.ReadToEnd().TrimEnd();
                }
            }
            catch { return ""; }
        }

        /// <summary>Данные SMART диска (по номеру PhysicalDisk) или null. Обновляются в фоне раз в 30 секунд.</summary>
        public static DiskReliability GetDisk(int index)
        {
            if (!Connected) return null;
            RefreshDisks();
            lock (Gate)
            {
                DiskReliability d;
                return _disks.TryGetValue(index, out d) ? d : null;
            }
        }

        static void RefreshDisks()
        {
            lock (Gate)
            {
                if (_disksBusy || (DateTime.Now - _disksAt).TotalSeconds < 30) return;
                _disksBusy = true;
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                string reply = _connected ? Ask("DISKS", 4000) : (AdminMode.IsElevated ? DisksReply() : "");
                var fresh = new Dictionary<int, DiskReliability>();
                foreach (string line in reply.Split('\n'))
                {
                    string[] p = line.Trim().Split('|');
                    if (p.Length < 8 || p[0] != "D") continue;
                    long idx = L(p[1]);
                    if (idx < 0) continue;
                    fresh[(int)idx] = new DiskReliability
                    {
                        Index = (int)idx, TempC = (int)L(p[2]), TempMaxC = (int)L(p[3]), WearPct = (int)L(p[4]),
                        Hours = L(p[5]), ReadErrors = L(p[6]), WriteErrors = L(p[7])
                    };
                }
                lock (Gate)
                {
                    if (fresh.Count > 0) { _disks.Clear(); foreach (var kv in fresh) _disks[kv.Key] = kv.Value; }
                    _disksAt = DateTime.Now;      // и при неудаче — не опрашиваем каждую секунду
                    _disksBusy = false;
                }
            });
        }

        // ============================================================ очистка остатков удалённых программ

        /// <summary>
        /// Выполнить операции очистки с правами администратора: если процесс уже повышен — сразу,
        /// иначе через помощника (запрос UAC). null — выполнено, results — по строке на операцию («OK» или «ERR\tтекст»).
        /// </summary>
        public static string RunCleanOps(List<string> ops, out List<string> results)
        {
            results = new List<string>();
            if (AdminMode.IsElevated)
            {
                results = ExecuteCleanOps(ops.ToArray());
                return null;
            }
            if (!_connected)
            {
                string le = Launch();
                if (le.Length > 0) return le;
            }
            string job = "";
            try
            {
                string dir = AppPaths.DataDir;
                Directory.CreateDirectory(dir);
                job = Path.Combine(dir, "clean-" + Guid.NewGuid().ToString("N") + ".job");
                File.WriteAllLines(job, ops.ToArray(), Encoding.UTF8);
                string reply = Ask("CLEAN " + job, 300000);
                if (reply != "OK")
                {
                    try { File.Delete(job); } catch { }
                    return reply.Length > 0 ? reply : Lang.S("помощник не ответил", "helper did not answer");
                }
                string resFile = job + ".res";
                for (int i = 0; i < 200 && !File.Exists(resFile); i++) Thread.Sleep(100);
                if (File.Exists(resFile))
                {
                    results.AddRange(File.ReadAllLines(resFile, Encoding.UTF8));
                    try { File.Delete(resFile); } catch { }
                }
                try { File.Delete(job); } catch { }
                return null;
            }
            catch (Exception ex)
            {
                try { if (job.Length > 0 && File.Exists(job)) File.Delete(job); } catch { }
                return ex.Message;
            }
        }

        static string RunCleanJob(string jobPath)
        {
            try
            {
                string dir = Path.GetFullPath(AppPaths.DataDir).TrimEnd('\\') + "\\";
                string full = Path.GetFullPath(jobPath);
                if (!full.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) return "ERR";
                if (!File.Exists(full)) return "ERR";
                string[] ops = File.ReadAllLines(full, Encoding.UTF8);
                List<string> res = ExecuteCleanOps(ops);
                File.WriteAllLines(full + ".res", res.ToArray(), Encoding.UTF8);
                try { File.Delete(full); } catch { }
                return "OK";
            }
            catch (Exception ex) { ErrorLog.Write("helper clean", ex); return "ERR"; }
        }

        /// <summary>Записать DWORD в реестр с правами администратора (через помощника, если процесс не повышен).</summary>
        public static string RunRegWrite(string hive, string path, string name, int value)
        {
            var ops = new List<string>();
            ops.Add("REGWRITE\t" + hive + "\t" + path + "\t" + name + "\t" + value.ToString(CultureInfo.InvariantCulture));
            List<string> res;
            string err = RunCleanOps(ops, out res);
            if (err.Length > 0) return err;
            if (res == null || res.Count == 0) return Lang.S("помощник не ответил", "helper did not answer");
            if (res[0] == "OK") return "";
            return res[0].StartsWith("ERR\t", StringComparison.Ordinal) ? res[0].Substring(4) : res[0];
        }

        /// <summary>Удалить значение реестра с правами администратора (через помощника, если процесс не повышен).</summary>
        public static string RunRegDelete(string hive, string path, string name)
        {
            var ops = new List<string>();
            ops.Add("REGDEL\t" + hive + "\t" + path + "\t" + name);
            List<string> res;
            string err = RunCleanOps(ops, out res);
            if (err.Length > 0) return err;
            if (res == null || res.Count == 0) return Lang.S("помощник не ответил", "helper did not answer");
            if (res[0] == "OK") return "";
            return res[0].StartsWith("ERR\t", StringComparison.Ordinal) ? res[0].Substring(4) : res[0];
        }

        /// <summary>Изменить режим запуска службы (auto / delayed-auto) с правами администратора через помощника.</summary>
        public static string RunServiceMode(string name, string mode)
        {
            return RunSingleOp("SCMODE\t" + name + "\t" + mode);
        }

        /// <summary>Задать задержку триггера задачи планировщика (секунды; 0 — убрать) с правами администратора через помощника.</summary>
        public static string RunTaskDelay(string path, int sec)
        {
            return RunSingleOp("TASKDELAY\t" + path + "\t" + sec.ToString(Inv));
        }

        static string RunSingleOp(string op)
        {
            var ops = new List<string>();
            ops.Add(op);
            List<string> res;
            string err = RunCleanOps(ops, out res);
            if (err.Length > 0) return err;
            if (res == null || res.Count == 0) return Lang.S("помощник не ответил", "helper did not answer");
            if (res[0] == "OK") return "";
            return res[0].StartsWith("ERR\t", StringComparison.Ordinal) ? res[0].Substring(4) : res[0];
        }

        static List<string> ExecuteCleanOps(string[] ops)
        {
            var res = new List<string>();
            foreach (string op in ops)
            {
                try { res.Add(ExecuteCleanOp(op)); }
                catch (Exception ex) { res.Add("ERR\t" + CleanErr(ex.Message)); }
            }
            return res;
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
                        if (AppCleanup.IsProtectedPath(f[1])) return "ERR\t" + Lang.S("защищённый путь", "protected path");
                        long freed = 0;
                        string err = AppCleanup.DeletePath(f[1], ref freed);
                        if (err == "ACCESS") err = Lang.S("нет доступа", "access denied");
                        return err == null ? "OK" : "ERR\t" + CleanErr(err);
                    }
                case "REG":
                    {
                        if (f.Length < 5) return "ERR\t" + Lang.S("неверная операция", "bad operation");
                        int view; int.TryParse(f[2], NumberStyles.Integer, Inv, out view);
                        AppCleanup.BackupReg(f[1], view, f[3], f[4]);
                        string err = AppCleanup.DeleteRegKey(f[1], view, f[3]);
                        return err == null ? "OK" : "ERR\t" + CleanErr(err);
                    }
                case "REGVAL":
                    {
                        if (f.Length < 5) return "ERR\t" + Lang.S("неверная операция", "bad operation");
                        int view; int.TryParse(f[2], NumberStyles.Integer, Inv, out view);
                        string err = AppCleanup.DeleteRegValue(f[1], view, f[3], f[4]);
                        return err == null ? "OK" : "ERR\t" + CleanErr(err);
                    }
                case "REGWRITE":
                    {
                        if (f.Length < 5) return "ERR\t" + Lang.S("неверная операция", "bad operation");
                        string hive = f[1];
                        if (hive != "HKLM" && hive != "HKCU") return "ERR\t" + Lang.S("неверный раздел реестра", "bad registry hive");
                        int val;
                        if (!int.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out val)) return "ERR\t" + Lang.S("неверное значение", "bad value");
                        try
                        {
                            using (RegistryKey b = RegistryKey.OpenBaseKey(hive == "HKLM" ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, RegistryView.Registry64))
                            using (RegistryKey k = b.CreateSubKey(f[2]))
                            {
                                if (k == null) return "ERR\t" + Lang.S("не удалось открыть раздел реестра", "could not open registry key");
                                k.SetValue(f[3], val, RegistryValueKind.DWord);
                            }
                            return "OK";
                        }
                        catch (Exception ex) { return "ERR\t" + CleanErr(ex.Message); }
                    }
                case "REGDEL":
                    {
                        if (f.Length < 4) return "ERR\t" + Lang.S("неверная операция", "bad operation");
                        string hive = f[1];
                        if (hive != "HKLM" && hive != "HKCU") return "ERR\t" + Lang.S("неверный раздел реестра", "bad registry hive");
                        try
                        {
                            using (RegistryKey b = RegistryKey.OpenBaseKey(hive == "HKLM" ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, RegistryView.Registry64))
                            using (RegistryKey k = b.OpenSubKey(f[2], true))
                            {
                                if (k != null) k.DeleteValue(f[3], false);
                            }
                            return "OK";
                        }
                        catch (Exception ex) { return "ERR\t" + CleanErr(ex.Message); }
                    }
                case "SCMODE":
                    {
                        if (f.Length < 3) return "ERR\t" + Lang.S("неверная операция", "bad operation");
                        string err = Autostart.ServiceModeOp(f[1], f[2]);
                        return err.Length == 0 ? "OK" : "ERR\t" + CleanErr(err);
                    }
                case "TASKDELAY":
                    {
                        if (f.Length < 3) return "ERR\t" + Lang.S("неверная операция", "bad operation");
                        int sec;
                        if (!int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out sec)) return "ERR\t" + Lang.S("неверная операция", "bad operation");
                        string err = Autostart.TaskDelayOp(f[1], sec);
                        return err.Length == 0 ? "OK" : "ERR\t" + CleanErr(err);
                    }
                case "SVC":
                    return StopDeleteService(f[1]);
                case "TASK":
                    return DeleteTask(f[1]);
                case "FWVALUE":
                    {
                        string err = AppCleanup.DeleteFirewallRule(f[1]);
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

        static long L(string s)
        {
            long v;
            return long.TryParse(s, NumberStyles.Integer, Inv, out v) ? v : -1;
        }
    }
}
