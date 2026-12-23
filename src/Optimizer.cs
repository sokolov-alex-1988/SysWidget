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

namespace SysWidget
{
    /// <summary>Измеренные показатели ПК для оценки «скорости» (поля простые — удобно подставлять в самотесте).</summary>
    public sealed class OptMetrics
    {
        public bool HasStats;
        public double Cpu;                      // загрузка ЦП сейчас, %
        public double RamPct;                   // занято ОЗУ, %
        public double RamUsedGB, RamTotalGB;
        public bool OnAc = true;                // питание от сети
        public string PowerName = "";           // текущий план питания
        public string PowerHint = "";           // подсказка PowerPlan.Hint
        public bool PowerWarn;                  // план ограничивает ЦП / экономия от сети
        public long SysFreeBytes, SysTotalBytes; // системный диск
        public long JunkBytes; public int JunkFiles;   // безопасный мусор и кэши (без корзины)
        public long RecycleBytes;               // корзина
        public int StartupOn, StartupHeavy, StartupUser; // включено записей / тяжёлых / можно отключить личных
        public double TopCpuPct;                // самый активный процесс, % всего ЦП
        public string TopCpuName = "";
        public double TopRamMb;                 // самый жадный по памяти процесс, МБ
        public string TopRamName = "";
        public int Hangs, Leaks;                // зависшие окна / подозрения на утечку
        public string HangNames = "", LeakNames = "";
    }

    /// <summary>Одна найденная проблема «Разгона»: что мешает, сколько баллов вернёт исправление и чем чинить.</summary>
    public sealed class OptFinding
    {
        public string Id = "";
        public string Title = "";
        public string Detail = "";
        public int Penalty;                     // сколько баллов теряется из-за этого
        public int Severity;                    // 0 — мелочь, 1 — заметно, 2 — серьёзно
        public string Fix = "";                 // power / clean / recycle / trim / startup / diag_clean / open_hangs
        public string FixLabel = "";
        public long Bytes;                      // объём для очистки, если есть
    }

    /// <summary>Заметный процесс: имя, PID'ы группы и текущая нагрузка.</summary>
    public sealed class OptHog
    {
        public string Name = "";
        public List<int> Pids = new List<int>();
        public double Cpu, RamMb;
    }

    /// <summary>Результат сканирования «Разгона».</summary>
    public sealed class OptSnapshot
    {
        public DateTime At;
        public int Score;                       // 0..100, больше — быстрее работает ПК
        public string GradeKey = "dead";        // fast / good / slow / dead
        public int Potential;                   // сколько баллов можно вернуть исправлениями
        public List<OptFinding> Findings = new List<OptFinding>();
        public OptMetrics Metrics = new OptMetrics();
        public List<OptHog> Hogs = new List<OptHog>();
        public List<StartupItem> StartupRecs = new List<StartupItem>();  // личные записи автозагрузки, которые можно отключить
        public Guid PlanGuid;
    }

    /// <summary>
    /// Движок вкладки «Разгон»: оценка «мёртвый → летит», список проблем и безопасные действия.
    /// Оценка чистая и проверяется самотестом (--opt-test); сбор данных только читает систему,
    /// действия запускает окно после подтверждения (всё обратимо: план — в «Откат», автозагрузка — туда же).
    /// </summary>
    public static class Optimizer
    {
        // Пороги мусора/корзины и штрафы, баллы
        const long GB = 1073741824L, MB = 1048576L;

        // ------------------------------------------------------------ оценка (чистая логика)

        public static List<OptFinding> Evaluate(OptMetrics m)
        {
            var l = new List<OptFinding>();
            if (m == null) return l;
            CultureInfo ci = CultureInfo.CurrentCulture;

            // 1. план питания ограничивает процессор (например, «Экономия» от сети или предел частоты в %)
            if (m.PowerWarn)
            {
                string d = m.PowerHint;
                if (d.Length == 0) d = m.PowerName;
                if (m.PowerName.Length > 0 && d.IndexOf(m.PowerName, StringComparison.OrdinalIgnoreCase) < 0)
                    d = Lang.S("План «", "Plan “") + m.PowerName + Lang.S("»: ", "”: ") + d;
                l.Add(new OptFinding
                {
                    Id = "power", Title = Lang.S("План питания тормозит процессор", "Power plan slows the CPU"),
                    Detail = d, Penalty = 12, Severity = 2, Fix = "power",
                    FixLabel = m.OnAc ? Lang.S("Включить высокую производительность", "Switch to high performance")
                                      : Lang.S("Сменить план питания", "Change power plan")
                });
            }

            // 2. свободное место на системном диске
            if (m.SysTotalBytes > 0)
            {
                double pct = m.SysFreeBytes * 100.0 / m.SysTotalBytes;
                int pen = pct < 5 ? 22 : pct < 10 ? 16 : pct < 15 ? 10 : pct < 20 ? 5 : 0;
                if (pen > 0)
                    l.Add(new OptFinding
                    {
                        Id = "disk", Title = Lang.S("Мало свободного места на диске C:", "Low free space on drive C:"),
                        Detail = Lang.S("Свободно ", "Free: ") + DiskCleaner.Size(m.SysFreeBytes) + Lang.S(" из ", " of ")
                            + DiskCleaner.Size(m.SysTotalBytes) + " (" + pct.ToString("0", ci) + "%)",
                        Penalty = pen, Severity = pen >= 10 ? 2 : 1, Fix = "diag_clean",
                        FixLabel = Lang.S("Открыть очистку диска", "Open disk cleanup")
                    });
            }

            // 3. мусор и кэши (то, что Windows и программы создают заново)
            if (m.JunkBytes > 0)
            {
                int pen = m.JunkBytes >= 5 * GB ? 10 : m.JunkBytes >= 2 * GB ? 7 : m.JunkBytes >= GB ? 5 : m.JunkBytes >= 500 * MB ? 3 : m.JunkBytes >= 200 * MB ? 1 : 0;
                if (pen > 0)
                    l.Add(new OptFinding
                    {
                        Id = "junk", Title = Lang.S("Накопился мусор и кэши", "Junk and caches to clean"),
                        Detail = DiskCleaner.Size(m.JunkBytes) + (m.JunkFiles > 0 ? Lang.S(" · файлов: ", " · files: ") + m.JunkFiles : ""),
                        Penalty = pen, Severity = pen >= 7 ? 2 : pen >= 3 ? 1 : 0, Fix = "clean",
                        FixLabel = Lang.S("Очистить", "Clean"), Bytes = m.JunkBytes
                    });
            }

            // 4. корзина (чистится безвозвратно — только по отдельной кнопке)
            if (m.RecycleBytes > 0)
            {
                int pen = m.RecycleBytes >= 5 * GB ? 3 : m.RecycleBytes >= GB ? 2 : m.RecycleBytes >= 500 * MB ? 1 : 0;
                if (pen > 0)
                    l.Add(new OptFinding
                    {
                        Id = "recycle", Title = Lang.S("Большая корзина", "Large Recycle Bin"),
                        Detail = DiskCleaner.Size(m.RecycleBytes) + Lang.S(" — удаление безвозвратное", " — deletion is permanent"),
                        Penalty = pen, Severity = 0, Fix = "recycle",
                        FixLabel = Lang.S("Очистить корзину", "Empty Recycle Bin"), Bytes = m.RecycleBytes
                    });
            }

            // 5. свободная оперативная память
            if (m.HasStats)
            {
                double freePct = 100.0 - m.RamPct;
                int pen = freePct < 8 ? 18 : freePct < 15 ? 12 : freePct < 22 ? 7 : freePct < 30 ? 3 : 0;
                if (pen > 0)
                    l.Add(new OptFinding
                    {
                        Id = "ram", Title = Lang.S("Мало свободной оперативной памяти", "Low free RAM"),
                        Detail = Lang.S("Занято ", "Used: ") + m.RamPct.ToString("0", ci) + "%"
                            + (m.RamTotalGB > 0 ? " — " + m.RamUsedGB.ToString("0.0", ci) + Lang.S(" из ", " of ") + m.RamTotalGB.ToString("0.0", ci) + Lang.S(" ГБ", " GB") : ""),
                        Penalty = pen, Severity = pen >= 12 ? 2 : 1, Fix = "trim",
                        FixLabel = Lang.S("Освободить память", "Free memory")
                    });
            }

            // 6. автозагрузка
            if (m.StartupOn > 0 || m.StartupHeavy > 0)
            {
                int pen = m.StartupOn >= 30 ? 10 : m.StartupOn >= 20 ? 7 : m.StartupOn >= 12 ? 4 : m.StartupOn >= 8 ? 2 : 0;
                pen += m.StartupHeavy >= 4 ? 4 : m.StartupHeavy >= 2 ? 2 : m.StartupHeavy >= 1 ? 1 : 0;
                if (pen > 14) pen = 14;
                if (pen > 0)
                {
                    string d = Lang.S("Включено записей: ", "Enabled entries: ") + m.StartupOn;
                    if (m.StartupHeavy > 0) d += Lang.S(" · тяжёлых: ", " · heavy: ") + m.StartupHeavy;
                    if (m.StartupUser > 0) d += Lang.S(" · можно отключить: ", " · can be disabled: ") + m.StartupUser;
                    l.Add(new OptFinding
                    {
                        Id = "startup", Title = Lang.S("Автозагрузка замедляет запуск", "Startup slows the boot"),
                        Detail = d, Penalty = pen, Severity = pen >= 7 ? 2 : pen >= 3 ? 1 : 0,
                        Fix = m.StartupUser > 0 ? "startup" : "",
                        FixLabel = m.StartupUser > 0 ? Lang.S("Отключить лишнее", "Disable extra") : ""
                    });
                }
            }

            // 7. текущая загрузка процессора
            if (m.HasStats)
            {
                int pen = m.Cpu >= 85 ? 10 : m.Cpu >= 65 ? 6 : m.Cpu >= 45 ? 2 : 0;
                pen += m.TopCpuPct >= 30 ? 3 : m.TopCpuPct >= 15 ? 1 : 0;
                if (pen > 13) pen = 13;
                if (pen > 0)
                {
                    string d = Lang.S("ЦП загружен на ", "CPU load: ") + m.Cpu.ToString("0", ci) + "%";
                    if (m.TopCpuName.Length > 0 && m.TopCpuPct >= 1) d += " · " + m.TopCpuName + " " + m.TopCpuPct.ToString("0", ci) + "%";
                    l.Add(new OptFinding
                    {
                        Id = "load", Title = Lang.S("Процессор загружен прямо сейчас", "CPU is busy right now"),
                        Detail = d, Penalty = pen, Severity = pen >= 6 ? 2 : 1
                    });
                }
            }

            // 8. зависшие программы и утечки памяти
            if (m.Hangs > 0)
                l.Add(new OptFinding
                {
                    Id = "hangs", Title = Lang.S("Есть зависшие программы", "Programs are not responding"),
                    Detail = m.HangNames.Length > 0 ? m.HangNames : Lang.S("Проблем: ", "Issues: ") + m.Hangs,
                    Penalty = 4, Severity = 1, Fix = "open_hangs", FixLabel = Lang.S("Открыть «Зависания»", "Open “Hangs”")
                });
            if (m.Leaks > 0)
                l.Add(new OptFinding
                {
                    Id = "leaks", Title = Lang.S("Программа растёт в памяти", "A program keeps growing in memory"),
                    Detail = m.LeakNames.Length > 0 ? m.LeakNames : Lang.S("Подозрений: ", "Suspects: ") + m.Leaks,
                    Penalty = 4, Severity = 1, Fix = "open_hangs", FixLabel = Lang.S("Открыть «Зависания»", "Open “Hangs”")
                });
            return l;
        }

        /// <summary>Итоговая оценка 0..100: 100 минус штрафы найденных проблем.</summary>
        public static int ScoreOf(List<OptFinding> findings)
        {
            int pen = 0;
            if (findings != null) foreach (OptFinding f in findings) if (f != null) pen += Math.Max(0, f.Penalty);
            int s = 100 - pen;
            return s < 0 ? 0 : s > 100 ? 100 : s;
        }

        public static string GradeKey(int score)
        {
            return score >= 85 ? "fast" : score >= 65 ? "good" : score >= 45 ? "slow" : "dead";
        }

        public static string GradeTitle(string key)
        {
            switch (key)
            {
                case "fast": return Lang.S("Летит", "Flies");
                case "good": return Lang.S("Хорошо", "Good");
                case "slow": return Lang.S("Тормозит", "Slow");
                default: return Lang.S("Еле дышит", "Barely alive");
            }
        }

        // ------------------------------------------------------------ рекомендации по автозагрузке

        /// <summary>Личные записи автозагрузки (HKCU Run и папка пользователя), которые можно отключить без админа.</summary>
        public static List<StartupItem> RecommendedStartup(List<StartupItem> items)
        {
            var recs = new List<StartupItem>();
            if (items == null) return recs;
            foreach (StartupItem it in items)
            {
                if (it == null || !it.Enabled || it.IsSelf || !it.CanToggle) continue;
                if (it.DelayMode == 1) continue;                        // уже отложена виджетом
                if (it.Kind != 0 && it.Kind != 2) continue;             // только личные записи пользователя
                if (UnsafeStartup(it)) continue;
                recs.Add(it);
            }
            recs.Sort(delegate(StartupItem a, StartupItem b)
            {
                int c = b.Impact.CompareTo(a.Impact); if (c != 0) return c;
                c = b.MemMB.CompareTo(a.MemMB); if (c != 0) return c;
                return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            });
            return recs;
        }

        static bool UnsafeStartup(StartupItem it)
        {
            if (SecurityProcs.IsProtected(it.Name)) return true;
            string exe = "";
            try { if (!string.IsNullOrEmpty(it.Exe)) exe = Path.GetFileNameWithoutExtension(it.Exe); } catch { }
            if (exe.Length > 0 && SecurityProcs.IsProtected(exe)) return true;
            string low = (it.Name ?? "").ToLowerInvariant();
            if (low.IndexOf("security") >= 0 || low.IndexOf("defender") >= 0 || low.IndexOf("защит") >= 0) return true;
            return false;
        }

        // ------------------------------------------------------------ сканирование (только чтение)

        public static OptSnapshot Scan(SysStats s)
        {
            var snap = new OptSnapshot();
            snap.At = DateTime.Now;
            var m = new OptMetrics();
            snap.Metrics = m;

            if (s != null)
            {
                m.HasStats = true;
                m.Cpu = s.Cpu;
                m.RamPct = s.RamPct;
                m.RamUsedGB = s.RamUsedGB;
                m.RamTotalGB = s.RamTotalGB;
            }

            // план питания
            try
            {
                m.OnAc = PowerPlan.OnAc();
                List<PowerScheme> plans = PowerPlan.List();
                Guid act = PowerPlan.Active();
                snap.PlanGuid = act;
                m.PowerName = PowerPlan.ShortName(plans, act);
                bool warn;
                m.PowerHint = PowerPlan.Hint(act, out warn);
                m.PowerWarn = warn && m.OnAc;
            }
            catch (Exception ex) { ErrorLog.Write("optimizer power", ex); }

            // системный диск
            try
            {
                string root = Path.GetPathRoot(Environment.SystemDirectory);
                if (!string.IsNullOrEmpty(root))
                {
                    var di = new DriveInfo(root);
                    if (di.IsReady)
                    {
                        m.SysFreeBytes = di.AvailableFreeSpace;
                        m.SysTotalBytes = di.TotalSize;
                    }
                }
            }
            catch (Exception ex) { ErrorLog.Write("optimizer disk", ex); }

            // безопасный мусор и корзина (галочки в «Диагностике» не меняются)
            try
            {
                long recycle; int junkFiles;
                m.JunkBytes = DiskCleaner.ScanSafe(out recycle, out junkFiles);
                m.JunkFiles = junkFiles;
                m.RecycleBytes = recycle;
            }
            catch (Exception ex) { ErrorLog.Write("optimizer junk", ex); }

            // автозагрузка (если её давно не сканировали — дождаться скана)
            try
            {
                if (Autostart.Checked == DateTime.MinValue || (DateTime.Now - Autostart.Checked).TotalMinutes > 5)
                {
                    var ev = new ManualResetEvent(false);
                    Autostart.Run(delegate { try { ev.Set(); } catch { } });
                    ev.WaitOne(6000);
                }
                List<StartupItem> items = Autostart.Items;
                if (items != null)
                {
                    var copy = new List<StartupItem>(items);
                    foreach (StartupItem it in copy)
                    {
                        if (!it.Enabled || it.IsSelf) continue;
                        m.StartupOn++;
                        if (it.Impact >= 3) m.StartupHeavy++;
                    }
                    snap.StartupRecs = RecommendedStartup(copy);
                    m.StartupUser = snap.StartupRecs.Count;
                }
            }
            catch (Exception ex) { ErrorLog.Write("optimizer startup", ex); }

            // заметные процессы: два быстрых замера подряд
            try
            {
                if (FastProcSampler.Supported)
                {
                    var fs = new FastProcSampler();
                    fs.Sample();
                    Thread.Sleep(450);
                    ProcessInfo[] procs = fs.Sample();
                    if (procs != null)
                    {
                        string self = Process.GetCurrentProcess().ProcessName;
                        var hogs = new List<OptHog>();
                        foreach (ProcessInfo p in procs)
                        {
                            if (p == null || string.IsNullOrEmpty(p.Name)) continue;
                            if (string.Equals(p.Name, self, StringComparison.OrdinalIgnoreCase)) continue;
                            if (p.Cpu > m.TopCpuPct) { m.TopCpuPct = p.Cpu; m.TopCpuName = p.Name; }
                            if (p.RamMb > m.TopRamMb) { m.TopRamMb = p.RamMb; m.TopRamName = p.Name; }
                            if (!ProcessPanel.CanClose(p.Name) || SecurityProcs.IsProtected(p.Name)) continue;
                            if (p.Cpu < 2.0 && p.RamMb < 200) continue;
                            var h = new OptHog();
                            h.Name = p.Name;
                            h.Cpu = p.Cpu;
                            h.RamMb = p.RamMb;
                            if (p.Pids != null) foreach (int pid in p.Pids) if (pid > 4) h.Pids.Add(pid);
                            if (h.Pids.Count > 0) hogs.Add(h);
                        }
                        hogs.Sort(delegate(OptHog a, OptHog b)
                        {
                            int c = b.Cpu.CompareTo(a.Cpu);
                            return c != 0 ? c : b.RamMb.CompareTo(a.RamMb);
                        });
                        if (hogs.Count > 6) hogs.RemoveRange(6, hogs.Count - 6);
                        snap.Hogs = hogs;
                    }
                }
            }
            catch (Exception ex) { ErrorLog.Write("optimizer hogs", ex); }

            // зависшие окна и утечки
            try
            {
                foreach (WatchIssue wi in Watchdog.Current())
                {
                    if (wi == null || wi.Kind != "hang") continue;
                    m.Hangs++;
                    if (m.HangNames.Length < 90) m.HangNames += (m.HangNames.Length > 0 ? ", " : "") + wi.Name;
                }
            }
            catch (Exception ex) { ErrorLog.Write("optimizer hangs", ex); }
            try
            {
                foreach (MemoryGrowth g in MemoryWatch.Suspects())
                {
                    if (g == null) continue;
                    m.Leaks++;
                    if (m.LeakNames.Length < 90) m.LeakNames += (m.LeakNames.Length > 0 ? ", " : "") + g.Name + " +" + g.GrowthMb.ToString("0", CultureInfo.CurrentCulture) + Lang.S(" МБ", " MB");
                }
            }
            catch (Exception ex) { ErrorLog.Write("optimizer leaks", ex); }

            snap.Findings = Evaluate(m);
            snap.Score = ScoreOf(snap.Findings);
            snap.GradeKey = GradeKey(snap.Score);
            int sum = 0;
            foreach (OptFinding f in snap.Findings) sum += f.Penalty;
            snap.Potential = sum;
            return snap;
        }

        // ------------------------------------------------------------ действия

        static bool IsHighPerfName(string n)
        {
            if (string.IsNullOrEmpty(n)) return false;
            string s = n.ToLowerInvariant();
            return s.IndexOf("high") >= 0 || s.IndexOf("performance") >= 0 || s.IndexOf("производительн") >= 0
                || s.IndexOf("высок") >= 0 || s.IndexOf("ultimate") >= 0;
        }

        /// <summary>
        /// Включить план высокой производительности: существующий или созданный из встроенного шаблона.
        /// Возвращает пустую строку или ошибку; prev/prevName — план до переключения (для отчёта и отката).
        /// </summary>
        public static string EnableHighPerformance(out Guid prev, out string prevName, out string newName)
        {
            prev = Guid.Empty; prevName = ""; newName = "";
            try
            {
                prev = PowerPlan.Active();
                List<PowerScheme> plans = PowerPlan.List();
                prevName = PowerPlan.ShortName(plans, prev);
                Guid pick = Guid.Empty;
                foreach (PowerScheme s in plans)
                {
                    if (s.Id == prev) continue;
                    if (IsHighPerfName(s.Name)) { pick = s.Id; newName = s.Name; break; }
                }
                if (pick != Guid.Empty)
                {
                    if (!PowerPlan.Set(pick)) return Lang.S("Windows не приняла план питания.", "Windows did not accept the power plan.");
                    return "";
                }
                string err = PowerPlan.AddHighPerformance();
                if (err.Length > 0) return err;
                Guid now = PowerPlan.Active();
                if (now == prev || now == Guid.Empty) return Lang.S("Не удалось включить высокую производительность.", "Could not switch to high performance.");
                List<PowerScheme> after = PowerPlan.List();
                newName = PowerPlan.ShortName(after, now);
                return "";
            }
            catch (Exception ex) { ErrorLog.Write("optimizer power set", ex); return ex.Message; }
        }

        /// <summary>Отключить выбранные записи автозагрузки, записав каждую в журнал и «Откат».</summary>
        public static string DisableStartupEntries(List<StartupItem> list, out int done, out int failed)
        {
            done = 0; failed = 0;
            string firstErr = "";
            if (list == null) return firstErr;
            foreach (StartupItem s in list)
            {
                if (s == null || !s.Enabled || !s.CanToggle) continue;
                string txt = Lang.S("Разгон: отключена автозагрузка: ", "Tune-up: startup disabled: ") + s.Name;
                string err = SysActions.DisableStartup(s, txt, "auto_off|" + s.Kind + "|" + s.RegName + "|" + s.Ref + "|" + s.Name, true);
                if (err.Length == 0) done++;
                else
                {
                    failed++;
                    if (firstErr.Length == 0) firstErr = s.Name + ": " + err;
                }
            }
            return firstErr;
        }

        /// <summary>Запустить сброс памяти Sampler'ом и дождаться итога (не дольше timeoutMs).</summary>
        public static bool TrimAndWait(Sampler m, int timeoutMs, out bool needed, out long moved, out int procs)
        {
            needed = false; moved = 0; procs = 0;
            if (m == null) return false;
            if (m.TrimState != 0) return false;
            m.TrimStart();
            var sw = Stopwatch.StartNew();
            while (m.TrimState == 1 && sw.ElapsedMilliseconds < timeoutMs) Thread.Sleep(80);
            if (m.TrimState == 1) return false;                 // не успели за отведённое время
            needed = m.TrimNeeded;
            moved = m.TrimMoved;
            procs = m.TrimProcs;
            return true;
        }

        // ------------------------------------------------------------ отчёт

        public static string BuildReport(OptSnapshot before, OptSnapshot after, List<string> actions)
        {
            var sb = new StringBuilder();
            sb.AppendLine(Lang.S("ОТЧЁТ ОБ ОПТИМИЗАЦИИ — SysWidget", "OPTIMIZATION REPORT — SysWidget"));
            sb.AppendLine(DateTime.Now.ToString("dd.MM.yyyy HH:mm", CultureInfo.CurrentCulture));
            sb.AppendLine();
            if (before != null)
                sb.AppendLine(Lang.S("Было: ", "Before: ") + before.Score + "/100 — " + GradeTitle(before.GradeKey));
            if (after != null)
                sb.AppendLine(Lang.S("Стало: ", "After: ") + after.Score + "/100 — " + GradeTitle(after.GradeKey));
            if (before != null && after != null && after.Score > before.Score)
                sb.AppendLine(Lang.S("Прибавка: +", "Gain: +") + (after.Score - before.Score) + Lang.S(" баллов", " points"));
            sb.AppendLine();
            sb.AppendLine(Lang.S("ВЫПОЛНЕНО:", "DONE:"));
            if (actions == null || actions.Count == 0) sb.AppendLine(Lang.S("  — ничего не выполнялось", "  — nothing was done"));
            else foreach (string a in actions) if (!string.IsNullOrEmpty(a)) sb.AppendLine("  • " + a);
            sb.AppendLine();
            if (after != null)
            {
                if (after.Findings.Count == 0)
                    sb.AppendLine(Lang.S("ПРОБЛЕМ НЕ НАЙДЕНО — ПК летит.", "NO PROBLEMS FOUND — the PC flies."));
                else
                {
                    sb.AppendLine(Lang.S("ОСТАЛОСЬ ИСПРАВИТЬ:", "LEFT TO FIX:"));
                    foreach (OptFinding f in after.Findings)
                        sb.AppendLine("  • " + f.Title + " (-" + f.Penalty + Lang.S(" балл.) — ", " pts) — ") + f.Detail
                            + (f.FixLabel.Length > 0 ? Lang.S("  → ", "  → ") + f.FixLabel : ""));
                }
            }
            sb.AppendLine();
            sb.AppendLine(Lang.S("Оценка учитывает: план питания, свободное место на C:, мусор и кэши, корзину, свободную ОЗУ, автозагрузку, текущую нагрузку ЦП, зависания и утечки.",
                "The score takes into account: power plan, free space on C:, junk and caches, Recycle Bin, free RAM, startup entries, current CPU load, hangs and leaks."));
            return sb.ToString();
        }
    }
}
