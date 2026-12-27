// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;

namespace SysWidget
{
    /// <summary>Один процесс в таблице вкладки «Процессы».</summary>
    public sealed class ProcRow
    {
        public int Pid, ParentPid;
        public string Name = "";        // имя файла (с расширением)
        public string Product = "";     // описание файла или название продукта
        public string Company = "";
        public string Path = "";
        public string Autostart = "";   // что запускает процесс: служба или запись автозагрузки
        public double Cpu = -1;         // % от всего процессора; −1 — недоступно
        public double WsMb;             // рабочий набор, МБ
        public double NetBps = -1, NetRx, NetTx;   // трафик процесса, байт/с (ETW, нужны права администратора); −1 — недоступно
        public double IoMBs = -1;       // чтение + запись, МБ/с; −1 — недоступно
        public int Risk;                // оценка 0–100
        public string RiskWhy = "";
        public bool HasWindow;          // у процесса есть видимое окно (приложение)
        public bool Denied;             // процесс не открылся (нужны права администратора)
        public DateTime Started = DateTime.MinValue;
        public int Signed;              // 0 — ещё не проверено, 1 — подпись действительна, 2 — подписи нет, 3 — нарушена, 4 — не доверенный издатель, 5 — срок истёк
        public string Publisher = "";   // издатель по подписи
        public string SigNote = "";
        public int Conns;               // установленных TCP-соединений
        public List<string> Remotes = new List<string>();
        public string Services = "";    // полный список служб процесса
        public int Members;             // у строки-группы: сколько процессов в группе (иначе 0)
    }

    /// <summary>
    /// Сбор данных для таблицы процессов: по каждому процессу — путь, описание, компания, загрузка ЦП и
    /// ввод-вывод (приростом между замерами), «автозапуск» (служба или запись автозагрузки) и оценка риска.
    /// Всё через обычные вызовы Windows, без драйверов; процессы, которые без прав администратора не открываются,
    /// показываются с пометкой «нет доступа». Вызывать Sample по одному, из фонового потока.
    /// </summary>
    public sealed class ProcCollector
    {
        [StructLayout(LayoutKind.Sequential)]
        struct PROCESS_BASIC_INFORMATION
        {
            public IntPtr Reserved1, PebBaseAddress, Reserved2a, Reserved2b, UniqueProcessId, InheritedFromUniqueProcessId;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool QueryFullProcessImageNameW(IntPtr h, int flags, StringBuilder sb, ref int size);
        [DllImport("kernel32.dll")]
        static extern bool GetProcessTimes(IntPtr h, out long creation, out long exit, out long kernel, out long user);
        [DllImport("kernel32.dll")]
        static extern bool GetProcessIoCounters(IntPtr h, out Native.IO_COUNTERS c);
        [DllImport("ntdll.dll")]
        static extern int NtQueryInformationProcess(IntPtr h, int cls, ref PROCESS_BASIC_INFORMATION info, int len, out int ret);
        [DllImport("user32.dll")]
        static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll")]
        static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")]
        static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("dwmapi.dll")]
        static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
        delegate bool EnumProc(IntPtr h, IntPtr l);

        const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        sealed class Meta { public string Product = "", Company = ""; }

        readonly Dictionary<string, Meta> _meta = new Dictionary<string, Meta>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<int, long> _cpuPrev = new Dictionary<int, long>();
        readonly Dictionary<int, ulong> _ioPrev = new Dictionary<int, ulong>();
        readonly Dictionary<int, string> _pathOf = new Dictionary<int, string>();     // номер → путь (проверяем по времени запуска)
        readonly Dictionary<int, long> _startOf = new Dictionary<int, long>();
        Dictionary<int, string> _services = new Dictionary<int, string>();
        Dictionary<int, string> _servicesFull = new Dictionary<int, string>();
        DateTime _servicesAt = DateTime.MinValue;
        DateTime _prevAt = DateTime.MinValue;
        Dictionary<int, long[]> _netPrev;

        static readonly string WinDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        static readonly string ProgFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        static readonly string ProgFiles86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        static readonly string LocalApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        static readonly string RoamApp = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        static readonly string Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        static readonly string ProgData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

        // имена, под которые любят маскироваться: настоящие лежат только в папке Windows
        static readonly HashSet<string> SystemNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "svchost.exe", "lsass.exe", "csrss.exe", "smss.exe", "winlogon.exe", "wininit.exe", "services.exe",
            "explorer.exe", "taskmgr.exe", "dwm.exe", "spoolsv.exe", "conhost.exe", "taskhostw.exe", "sihost.exe"
        };

        static bool Under(string path, string dir)
        {
            return dir != null && dir.Length > 3 && path.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }

        public List<ProcRow> Sample()
        {
            DateTime now = DateTime.Now;
            double elapsed = _prevAt == DateTime.MinValue ? 0 : (now - _prevAt).TotalSeconds;
            int cores = Math.Max(1, Environment.ProcessorCount);

            if ((now - _servicesAt).TotalSeconds > 10) { _services = ReadServices(out _servicesFull); _servicesAt = now; }

            // установленные TCP-соединения по процессам
            var conns = new Dictionary<int, List<string>>();
            try
            {
                foreach (NetConnections.Conn c in NetConnections.Read())
                {
                    List<string> l;
                    if (!conns.TryGetValue(c.Pid, out l)) { l = new List<string>(); conns[c.Pid] = l; }
                    if (!l.Contains(c.Remote)) l.Add(c.Remote);
                }
            }
            catch { }
            HashSet<uint> windows = WindowPids();
            Dictionary<int, long[]> netNow = NetEtw.Running ? NetEtw.Snapshot() : null;

            // записи автозагрузки по пути к файлу
            var auto = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (StartupItem it in Autostart.Items)
                    if (it.Exe.Length > 0 && !auto.ContainsKey(it.Exe)) auto[it.Exe] = it.Source + ": " + it.Name;
            }
            catch { }

            var rows = new List<ProcRow>();
            var cpuNext = new Dictionary<int, long>();
            var ioNext = new Dictionary<int, ulong>();
            Process[] all;
            try { all = Process.GetProcesses(); }
            catch { return rows; }

            foreach (Process p in all)
            {
                try
                {
                    int pid = p.Id;
                    var r = new ProcRow();
                    r.Pid = pid;
                    r.WsMb = p.WorkingSet64 / 1048576.0;
                    string pname = p.ProcessName;

                    IntPtr h = pid == 0 ? IntPtr.Zero : OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                    if (h == IntPtr.Zero)
                    {
                        r.Denied = pid != 0;
                        r.Name = pname;
                        if (pid == 0) r.Name = "System Idle Process";
                        rows.Add(r);
                        continue;
                    }
                    try
                    {
                        long created, exit, kernel, user;
                        bool times = GetProcessTimes(h, out created, out exit, out kernel, out user);
                        if (times)
                        {
                            r.Started = DateTime.FromFileTime(created);
                            long total = kernel + user;
                            cpuNext[pid] = total;
                            long prev;
                            if (elapsed > 0.05 && _cpuPrev.TryGetValue(pid, out prev) && total >= prev)
                                r.Cpu = (total - prev) / 1e7 / elapsed / cores * 100.0;
                            else r.Cpu = elapsed > 0.05 ? 0 : -1;
                        }

                        Native.IO_COUNTERS io;
                        if (GetProcessIoCounters(h, out io))
                        {
                            ulong sum = io.ReadTransferCount + io.WriteTransferCount;
                            ioNext[pid] = sum;
                            ulong prevIo;
                            if (elapsed > 0.05 && _ioPrev.TryGetValue(pid, out prevIo) && sum >= prevIo)
                                r.IoMBs = (sum - prevIo) / elapsed / 1048576.0;
                            else r.IoMBs = elapsed > 0.05 ? 0 : -1;
                        }

                        // путь не меняется за жизнь процесса: запоминаем (с проверкой, что номер не достался новому процессу)
                        string path;
                        long st;
                        if (!(_pathOf.TryGetValue(pid, out path) && _startOf.TryGetValue(pid, out st) && st == created))
                        {
                            path = ImagePath(h);
                            _pathOf[pid] = path;
                            _startOf[pid] = times ? created : 0;
                        }
                        r.Path = path;

                        var pbi = new PROCESS_BASIC_INFORMATION();
                        int ret;
                        if (NtQueryInformationProcess(h, 0, ref pbi, Marshal.SizeOf(typeof(PROCESS_BASIC_INFORMATION)), out ret) == 0)
                            r.ParentPid = (int)pbi.InheritedFromUniqueProcessId.ToInt64();
                    }
                    finally { CloseHandle(h); }

                    r.Name = r.Path.Length > 0 ? System.IO.Path.GetFileName(r.Path) : pname;
                    r.HasWindow = windows.Contains((uint)pid);

                    if (r.Path.Length > 0)
                    {
                        Meta m = MetaOf(r.Path);
                        r.Product = m.Product;
                        r.Company = m.Company;
                    }

                    SigInfo sig = SigCheck.Get(r.Path);
                    if (sig != null) { r.Signed = sig.Status; r.Publisher = sig.Publisher; r.SigNote = sig.Note; }

                    List<string> rem;
                    if (conns.TryGetValue(pid, out rem)) { r.Conns = rem.Count; r.Remotes = rem; }

                    if (netNow != null)
                    {
                        long[] cur, old;
                        if (_netPrev != null && elapsed > 0.05 && netNow.TryGetValue(pid, out cur) && _netPrev.TryGetValue(pid, out old))
                        {
                            r.NetRx = Math.Max(0, cur[0] - old[0]) / elapsed;
                            r.NetTx = Math.Max(0, cur[1] - old[1]) / elapsed;
                            r.NetBps = r.NetRx + r.NetTx;
                        }
                        else r.NetBps = _netPrev != null && elapsed > 0.05 ? 0 : -1;
                    }

                    string full;
                    if (_servicesFull.TryGetValue(pid, out full)) r.Services = full;

                    string svc;
                    if (_services.TryGetValue(pid, out svc)) r.Autostart = svc;
                    else
                    {
                        string a;
                        if (r.Path.Length > 0 && auto.TryGetValue(r.Path, out a)) r.Autostart = a;
                    }

                    Score(r);
                    rows.Add(r);
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }

            _cpuPrev.Clear();
            foreach (KeyValuePair<int, long> kv in cpuNext) _cpuPrev[kv.Key] = kv.Value;
            _ioPrev.Clear();
            foreach (KeyValuePair<int, ulong> kv in ioNext) _ioPrev[kv.Key] = kv.Value;
            // забываем завершившиеся процессы
            var dead = new List<int>();
            foreach (int pid in _pathOf.Keys) { bool alive = false; foreach (ProcRow r in rows) if (r.Pid == pid) { alive = true; break; } if (!alive) dead.Add(pid); }
            foreach (int pid in dead) { _pathOf.Remove(pid); _startOf.Remove(pid); }
            _prevAt = now;
            _netPrev = netNow;
            return rows;
        }

        static string ImagePath(IntPtr h)
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            return QueryFullProcessImageNameW(h, 0, sb, ref size) ? sb.ToString() : "";
        }

        Meta MetaOf(string path)
        {
            Meta m;
            if (_meta.TryGetValue(path, out m)) return m;
            m = new Meta();
            try
            {
                FileVersionInfo v = FileVersionInfo.GetVersionInfo(path);
                m.Product = !string.IsNullOrEmpty(v.FileDescription) ? v.FileDescription.Trim()
                          : (v.ProductName ?? "").Trim();
                m.Company = (v.CompanyName ?? "").Trim();
            }
            catch { }
            _meta[path] = m;
            return m;
        }

        /// <summary>Процессы со службами: номер процесса → «Служба: имя» или «Службы: N (a, b…)».</summary>
        static Dictionary<int, string> ReadServices(out Dictionary<int, string> full)
        {
            var res = new Dictionary<int, string>();
            full = new Dictionary<int, string>();
            try
            {
                var byPid = new Dictionary<int, List<string>>();
                using (var q = new ManagementObjectSearcher("SELECT ProcessId, DisplayName FROM Win32_Service WHERE ProcessId > 0"))
                using (var found = q.Get())
                {
                    foreach (ManagementObject o in found)
                    {
                        int pid = Convert.ToInt32(o["ProcessId"]);
                        string name = Convert.ToString(o["DisplayName"]);
                        List<string> l;
                        if (!byPid.TryGetValue(pid, out l)) { l = new List<string>(); byPid[pid] = l; }
                        l.Add(name);
                    }
                }
                foreach (KeyValuePair<int, List<string>> kv in byPid)
                {
                    List<string> l = kv.Value;
                    full[kv.Key] = string.Join(", ", l.ToArray());
                    if (l.Count == 1) res[kv.Key] = Lang.S("Служба: ", "Service: ") + l[0];
                    else
                    {
                        string first = string.Join(", ", l.GetRange(0, Math.Min(2, l.Count)).ToArray());
                        res[kv.Key] = Lang.S("Службы: ", "Services: ") + l.Count + " (" + first + (l.Count > 2 ? "…" : "") + ")";
                    }
                }
            }
            catch (Exception ex) { ErrorLog.Write("proc services", ex); }
            return res;
        }

        /// <summary>Номера процессов, у которых есть видимое окно (не свёрнутое и не на другом рабочем столе).</summary>
        static HashSet<uint> WindowPids()
        {
            var set = new HashSet<uint>();
            try
            {
                EnumWindows(delegate(IntPtr h, IntPtr l)
                {
                    try
                    {
                        if (!IsWindowVisible(h) || IsIconic(h)) return true;
                        int cloaked;
                        if (DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true;
                        Native.RECT rc;
                        if (!Native.GetWindowRect(h, out rc) || rc.Width < 8 || rc.Height < 8) return true;
                        uint pid;
                        GetWindowThreadProcessId(h, out pid);
                        if (pid != 0) set.Add(pid);
                    }
                    catch { }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            return set;
        }

        // ------------------------------------------------------------ оценка риска

        /// <summary>
        /// Оценка «насколько стоит присмотреться», 0–100, с объяснением. Это эвристика по признакам, а не вердикт:
        /// расположение файла, наличие сведений об изделии и компании, маскировка под системное имя.
        /// Цифровая подпись (SigCheck) снижает оценку, отсутствие или нарушение — повышает.
        /// </summary>
        internal static void Score(ProcRow r)
        {
            if (r.Denied || r.Path.Length == 0)
            {
                r.Risk = 0;
                r.RiskWhy = r.Denied ? Lang.S("нет доступа к процессу — нужны права администратора", "no access to the process — administrator rights needed") : "";
                return;
            }
            int s = 0;
            var why = new List<string>();
            string p = r.Path;

            bool inWin = Under(p, WinDir);
            if (SystemNames.Contains(r.Name) && !inWin)
            {
                s += 60;
                why.Add(Lang.S("имя системного процесса, но файл не в папке Windows", "system process name, but the file is not in the Windows folder"));
            }

            if (inWin || Under(p, ProgFiles) || Under(p, ProgFiles86))
            {
                // установленное в защищённые папки — без надбавки за расположение
            }
            else if (p.IndexOf("\\Temp\\", StringComparison.OrdinalIgnoreCase) >= 0
                  || Under(p, Path_(Profile, "Downloads")) || Under(p, Path_(Profile, "Desktop"))
                  || Under(p, Path_(Environment.GetEnvironmentVariable("PUBLIC"), "")))
            {
                s += 35;
                why.Add(Lang.S("запуск из временной папки, загрузок или рабочего стола", "runs from a temp, downloads or desktop folder"));
            }
            else if (Under(p, LocalApp) || Under(p, RoamApp) || Under(p, ProgData))
            {
                s += 10;
                why.Add(Lang.S("запуск из профиля пользователя или ProgramData", "runs from the user profile or ProgramData"));
            }
            else
            {
                s += 10;
                why.Add(Lang.S("файл вне стандартных папок программ", "file outside the standard program folders"));
            }

            // цифровая подпись (проверяется в фоне; пока результата нет — не учитывается)
            if (r.Signed == 1) { s -= 15; why.Add(Lang.S("подпись действительна", "valid signature") + (r.Publisher.Length > 0 ? ": " + r.Publisher : "")); }
            else if (r.Signed == 2) { s += 20; why.Add(Lang.S("нет цифровой подписи", "no digital signature")); }
            else if (r.Signed == 3) { s += 60; why.Add(r.SigNote); }
            else if (r.Signed == 4) { s += 25; why.Add(r.SigNote + (r.Publisher.Length > 0 ? ": " + r.Publisher : "")); }
            else if (r.Signed == 5) { s += 5; why.Add(r.SigNote); }

            if (!inWin)
            {
                if (r.Company.Length == 0) { s += 15; why.Add(Lang.S("нет названия компании", "no company name")); }
                if (r.Product.Length == 0) { s += 10; why.Add(Lang.S("нет описания файла", "no file description")); }
            }

            r.Risk = Math.Max(0, Math.Min(100, s));
            r.RiskWhy = why.Count == 0 ? Lang.S("признаков риска не найдено", "no risk signs found") : string.Join("; ", why.ToArray());
        }

        static string Path_(string a, string b)
        {
            return string.IsNullOrEmpty(a) ? "" : (b.Length == 0 ? a : System.IO.Path.Combine(a, b));
        }
    }
}
