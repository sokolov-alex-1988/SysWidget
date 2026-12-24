// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace SysWidget
{
    /// <summary>
    /// Служебные проверки из командной строки (без окон): «SysWidget.exe --autostart-test файл», «--hist-test файл», «--etw-test файл».
    /// Каждая пишет результат в указанный файл и завершается. Нужны для проверки сбора данных без интерфейса.
    /// </summary>
    public static class SelfTest
    {
        /// <summary>Путь отчёта дымового прогона вкладок (--smoke-test): приложение запускается обычно и выходит после обхода вкладок.</summary>
        public static string SmokePath;

        /// <summary>Выполнить проверку, если она запрошена в args. true — запрос обработан, программе нужно завершиться.</summary>
        public static bool Run(string[] args)
        {
            if (args == null || args.Length < 2) return false;
            if (args[0] == "--smoke-test") { SmokePath = args[1]; return false; }      // прогон идёт в запущенном приложении
            string text;
            switch (args[0])
            {
                case "--autostart-test": text = AutostartScan(); break;
                case "--hist-test": text = History(); break;
                case "--etw-test": text = Etw(); break;
                case "--netlog-test": text = NetLogTest(); break;
                case "--nettools-test": text = NetToolsTest(); break;
                case "--pcdiag-test": text = PcDiagTest(); break;
                case "--pcinfo-test": text = PcInfoTest(); break;
                case "--pclock-test": text = PcLockTest(); break;
                case "--pcmore-test": text = PcMoreTest(); break;
                case "--oui-test": text = OuiTest(args[1]); break;
                case "--adb-test": text = AdbTest(args.Length > 2 ? args[2] : null); break;
                case "--box-test": text = BoxTest(); break;
                case "--iw-test": text = InstallWatchTest(); break;
                case "--core-test": text = CoreTest(); break;
                case "--perf-test": text = PerfTest(args.Length > 1 ? Path.GetDirectoryName(Path.GetFullPath(args[1])) : Path.GetTempPath()); break;
                case "--update-test": text = UpdateTest(args[1], args.Length > 2 ? args[2] : null); break;
                case "--uninstall-test": text = UninstallTest(args[1]); break;
                case "--care-test": text = CareTest(); break;
                case "--web-test": text = WebTest(); break;
                case "--syswatch-test": text = SysWatchTest(); break;
                case "--next-test": text = NextTest(args[1]); break;
                case "--opt-test": text = OptimizerTest(); break;
                case "--websearch-test": text = WebSearchTest(); break;
                case "--privacy-test": text = PrivacyTest(); break;
                case "--hidden-test": text = HiddenTest(); break;
                default: return false;
            }
            // Отчёт — единственный результат проверки: неверный путь (или занятый файл)
            // не должен ронять программу до инициализации журнала — просто выходим.
            try { File.WriteAllText(args[1], text); } catch { }
            return true;
        }

        /// <summary>Скан автозагрузки: сколько записей каждого вида и сколько секунд.</summary>
        static string AutostartScan()
        {
            var done = new ManualResetEvent(false);
            var sw = Stopwatch.StartNew();
            Autostart.Run(delegate { done.Set(); });
            bool ok = done.WaitOne(180000);
            var sb = new StringBuilder();
            sb.AppendLine("finished=" + ok + " sec=" + sw.Elapsed.TotalSeconds.ToString("0.0") + " items=" + Autostart.Items.Count);
            var cnt = new Dictionary<int, int>();
            foreach (StartupItem it in Autostart.Items) { int c; cnt.TryGetValue(it.Kind, out c); cnt[it.Kind] = c + 1; }
            foreach (KeyValuePair<int, int> kv in cnt) sb.AppendLine("kind " + kv.Key + ": " + kv.Value);
            return sb.ToString();
        }

        /// <summary>Прогноз по дискам и дневная сводка нагрузки по файлам истории.</summary>
        static string History()
        {
            var sb = new StringBuilder();
            foreach (DiskForecast d in DiskHistory.Forecasts())
                sb.AppendLine(d.Drive + " free=" + (d.Free / 1073741824.0).ToString("0.0") + " slope/day=" + (d.SlopePerDay / 1073741824.0).ToString("0.00")
                    + " GB left=" + d.DaysLeft.ToString("0.0") + " span=" + d.SpanDays.ToString("0.0"));
            foreach (HourRec h in LoadArchive.Days())
                sb.AppendLine(h.Start.ToString("yyyy-MM-dd") + " n=" + h.N + " cpuAvg=" + h.Avg[0].ToString("0.0") + " cpuMax=" + h.Max[0].ToString("0") + " ram=" + h.Avg[1].ToString("0"));
            foreach (string m in DiskHistory.Alerts()) sb.AppendLine("ALERT " + m);
            return sb.ToString();
        }

        /// <summary>Проверка «Чёрного ящика»: стоимость облегчённого замера процессов и отчёт по кольцу.</summary>
        static string BoxTest()
        {
            var sb = new StringBuilder();
            var sw = Stopwatch.StartNew();
            var fast = new FastProcSampler();
            ProcessInfo[] fr = null;
            for (int i = 0; i < 5; i++) { fr = fast.Sample(); if (i < 4) Thread.Sleep(200); }
            sb.AppendLine("fast sample avg ms=" + ((sw.Elapsed.TotalMilliseconds - 800) / 5).ToString("0.0"));
            if (fr != null)
            {
                double ramSum = 0; int cnt = 0; double cpuSum = 0;
                foreach (ProcessInfo p in fr) { ramSum += p.RamMb; cnt++; cpuSum += p.Cpu; }
                sb.AppendLine("fast groups=" + cnt + " ramSumMB=" + ramSum.ToString("0") + " cpuSum%=" + cpuSum.ToString("0.0"));
            }
            else sb.AppendLine("fast=null");
            sw = Stopwatch.StartNew();
            var sm = new ProcessSampler();
            sm.Light = true;
            for (int i = 0; i < 5; i++) { sm.Sample(); Thread.Sleep(350); }
            sb.AppendLine("light sample avg ms=" + ((sw.Elapsed.TotalMilliseconds - 1750) / 5).ToString("0.0"));
            sw = Stopwatch.StartNew();
            var full = new ProcessSampler();
            for (int i = 0; i < 3; i++) { full.Sample(); Thread.Sleep(350); }
            sb.AppendLine("full sample avg ms=" + ((sw.Elapsed.TotalMilliseconds - 1050) / 3).ToString("0.0"));
            for (int i = 0; i < 70; i++)
            {
                var s = new SysStats
                {
                    Cpu = i % 10 == 0 ? 95 : 12, RamPct = 40, DiskPct = i % 7 == 0 ? 88 : 10,
                    HasGpu = true, Gpu = 5, NetRxMBs = 1, NetTxMBs = 0.5,
                    CommitLimitGB = 16, CommitUsedGB = 8
                };
                BlackBox.Feed(s);
                Thread.Sleep(30);
            }
            string sum = BlackBox.CaptureRecent();
            sb.AppendLine("capture=" + (sum ?? "null"));
            sb.AppendLine("ring span sec=" + BlackBox.RingSpanSec);
            sb.AppendLine("report rows=" + (BlackBox.Report == null ? 0 : BlackBox.Report.Count) + " path=" + BlackBox.ReportPath);
            ChronoPoint cp = ChronoArchive.PointAt(DateTime.Now);
            sb.AppendLine("chrono=" + (cp == null ? "null" : "precise=" + cp.Precise + " cpuAvg=" + cp.CpuAvg.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " cpuMax=" + cp.CpuMax.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " procs=" + cp.Procs.Count + " notes=" + cp.Notes.Count));
            IncidentAnalyzer.Tick(new SysStats { Cpu = 10, RamPct = 40, DiskPct = 5 }, new Alerts());
            sb.AppendLine("incident live=" + (IncidentAnalyzer.LiveVerdict ?? "null") + " sev=" + IncidentAnalyzer.LiveSev);
            AutoPilotStore.Load();
            sb.AppendLine("autopilot rules=" + AutoPilotStore.Rules().Count + " profile=" + AutoPilotStore.Profile.Active);
            string dg = Digest.Build();
            sb.AppendLine("digest chars=" + dg.Length);
            sb.AppendLine("changes=" + ChangeLog.All().Count);
            return sb.ToString();
        }

        /// <summary>Проверка «Наблюдения за установкой»: снимок «до», затем сравнение без установки.</summary>
        static string InstallWatchTest()
        {
            var sb = new StringBuilder();
            var done = new ManualResetEvent(false);
            var sw = Stopwatch.StartNew();
            InstallWatch.TakeBefore(delegate { done.Set(); });
            if (!done.WaitOne(40000)) return "before timeout";
            sb.AppendLine("before entries=" + (InstallWatch.Before == null ? 0 : InstallWatch.Before.Items.Count) + " sec=" + sw.Elapsed.TotalSeconds.ToString("0.0"));
            sb.AppendLine("note=" + InstallWatch.Note);
            done.Reset();
            sw = Stopwatch.StartNew();
            InstallWatch.Compare(delegate { done.Set(); });
            if (!done.WaitOne(40000)) { sb.AppendLine("compare timeout"); return sb.ToString(); }
            sb.AppendLine("delta=" + InstallWatch.Delta.Count + " sec=" + sw.Elapsed.TotalSeconds.ToString("0.0"));
            sb.AppendLine("note=" + InstallWatch.Note);
            sb.AppendLine("rows=" + InstallWatch.Rows().Count);
            return sb.ToString();
        }

        /// <summary>Юнит-проверки движков без окон: дифф чекпоинтов, регламент, правила, JSON веб-панели, безопасный режим.</summary>
        static string CoreTest()
        {
            var sb = new StringBuilder();
            int pass = 0, fail = 0;
            Action<string, bool, string> check = delegate(string name, bool ok, string detail)
            {
                if (ok) pass++; else fail++;
                sb.AppendLine((ok ? "PASS " : "FAIL ") + name + (detail != null && detail.Length > 0 ? " :: " + detail : ""));
            };
            try
            {
                // безопасный режим: валидатор JSON
                check("json-valid", SafeMode.LooksLikeJson("{\"a\":[1,2],\"b\":\"x}y\"}"), "");
                check("json-broken", !SafeMode.LooksLikeJson("{\"a\":[1,2"), "");
                check("json-garbage", !SafeMode.LooksLikeJson("not json"), "");

                // дифф чекпоинтов
                var oldL = new List<CpItem>
                {
                    new CpItem { Type = "svc", Key = "A", Name = "A", Value = "Auto" },
                    new CpItem { Type = "auto", Key = "0|run|", Name = "B", Value = "1" },
                    new CpItem { Type = "task", Key = "\\T", Name = "T", Value = "1" }
                };
                var curL = new List<CpItem>
                {
                    new CpItem { Type = "svc", Key = "A", Name = "A", Value = "Manual" },
                    new CpItem { Type = "auto", Key = "0|run|", Name = "B", Value = "1" },
                    new CpItem { Type = "task", Key = "\\T", Name = "T", Value = "0" },
                    new CpItem { Type = "power", Key = "power", Name = "P", Value = "guid", Extra = "Balanced" }
                };
                List<CpDiff> diffs = CheckpointStore.Diff(oldL, curL);
                CpDiff dA = null, dT = null, dP = null;
                foreach (CpDiff d in diffs)
                {
                    if (d.Type == "svc" && d.Key == "A") dA = d;
                    if (d.Type == "task" && d.Key == "\\T") dT = d;
                    if (d.Type == "power") dP = d;
                }
                check("checkpoint-diff-count", diffs.Count == 3, "count=" + diffs.Count);
                check("checkpoint-diff-changed", dA != null && dA.Change == 3 && dA.BeforeRaw == "Auto" && dA.AfterRaw == "Manual", "");
                check("checkpoint-diff-task", dT != null && dT.Change == 3 && dT.BeforeRaw == "1" && dT.AfterRaw == "0", "");
                check("checkpoint-diff-new", dP != null && dP.Change == 1 && dP.AfterRaw == "guid", "");
                List<CpDiff> reverse = CheckpointStore.Diff(curL, oldL);
                bool hasRemoved = false;
                foreach (CpDiff d in reverse) if (d.Type == "power" && d.Change == 2) hasRemoved = true;
                check("checkpoint-diff-removed", hasRemoved, "");

                // регламент
                DateTime now = DateTime.Now;
                check("maint-due", MaintenanceStore.IsDue(new MaintTask { Id = "cleanup", Last = now.AddDays(-20) }, now), "");
                check("maint-fresh", !MaintenanceStore.IsDue(new MaintTask { Id = "cleanup", Last = now.AddDays(-2) }, now), "");
                check("maint-snoozed", !MaintenanceStore.IsDue(new MaintTask { Id = "cleanup", Last = now.AddDays(-20), SnoozeUntil = now.AddDays(3) }, now), "");

                // правила: описание составного правила и наличие новых условий/действий
                var rule = new AutoRule { Cond = "cpu", CondArg = "90", Sec = 60, Cond2 = "win_event", CondArg2 = "disk", Join = "or", Action = "prio_low", ActionArg = "chrome", Days = "wd", MaxDay = 3 };
                string desc = AutoPilotStore.Describe(rule);
                check("autopilot-describe", desc.IndexOf("chrome", StringComparison.Ordinal) >= 0 && desc.IndexOf("→", StringComparison.Ordinal) >= 0, desc);
                check("autopilot-conds", Array.IndexOf(AutoPilotStore.CondIds, "win_event") >= 0 && Array.IndexOf(AutoPilotStore.CondIds, "smart_temp") >= 0 && Array.IndexOf(AutoPilotStore.CondIds, "wifi") >= 0, "");
                check("autopilot-actions", Array.IndexOf(AutoPilotStore.ActionIds, "snapshot") >= 0 && Array.IndexOf(AutoPilotStore.ActionIds, "fw_block") >= 0 && Array.IndexOf(AutoPilotStore.ActionIds, "suspend") >= 0, "");

                // веб-панель: JSON собирается и содержит метрики и вердикт
                SysStats prev = WebPanel.Stats;
                WebPanel.Stats = new SysStats { Cpu = 42.5, RamPct = 55, RamUsedGB = 8.8, RamTotalGB = 16, DiskPct = 10, HasGpu = true, Gpu = 12.5, NetRxMBs = 1, NetTxMBs = 0.5 };
                string json = WebPanel.BuildJson();
                WebPanel.Stats = prev;
                check("webpanel-json-cpu", json.IndexOf("\"cpu\":42.5", StringComparison.Ordinal) >= 0, "");
                check("webpanel-json-verdict", json.IndexOf("\"verdict\":\"", StringComparison.Ordinal) >= 0 && json.IndexOf("\"procs\":[", StringComparison.Ordinal) >= 0, "");
                check("webpanel-token", WebPanel.Token != null && WebPanel.Token.Length >= 8, "");

                // хронограф: округление до минуты
                DateTime tm = new DateTime(2026, 12, 21, 13, 57, 45);
                check("chrono-trunc", ChronoArchive.TruncMin(tm) == new DateTime(2026, 12, 21, 13, 57, 0), "");
            }
            catch (Exception ex) { fail++; sb.AppendLine("FAIL exception :: " + ex.Message); }
            sb.AppendLine("passed=" + pass + " failed=" + fail);
            return sb.ToString();
        }

        /// <summary>Замеры стоимости горячих путей (для A/B-сравнения через bench.ps1).</summary>
        static string PerfTest(string dir)
        {
            var sb = new StringBuilder();
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < 10; i++) { var fs = new FastProcSampler(); fs.Sample(); }
            sb.AppendLine("fastproc_avg_ms=" + (sw.Elapsed.TotalMilliseconds / 10).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
            try { sb.AppendLine(HistPerf(dir)); } catch (Exception ex) { sb.AppendLine("hist_perf_error=" + ex.Message); }
            SysStats prev = WebPanel.Stats;
            WebPanel.Stats = new SysStats { Cpu = 42.5, RamPct = 55, RamUsedGB = 8.8, RamTotalGB = 16, DiskPct = 10, HasGpu = true, Gpu = 12.5, NetRxMBs = 1, NetTxMBs = 0.5 };
            sw = Stopwatch.StartNew();
            for (int i = 0; i < 200; i++) WebPanel.BuildJson();
            sb.AppendLine("webjson_avg_ms=" + (sw.Elapsed.TotalMilliseconds / 200).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture));
            WebPanel.Stats = prev;
            var rule = new AutoRule { Cond = "cpu", CondArg = "90", Sec = 60, Cond2 = "ram", CondArg2 = "80", Join = "and", Action = "notify" };
            sw = Stopwatch.StartNew();
            for (int i = 0; i < 5000; i++) AutoPilotStore.Describe(rule);
            sb.AppendLine("describe_avg_ms=" + (sw.Elapsed.TotalMilliseconds / 5000).ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture));
            sw = Stopwatch.StartNew();
            string j = "{\"a\":[1,2],\"b\":\"x}y\"}";
            for (int i = 0; i < 5000; i++) SafeMode.LooksLikeJson(j);
            sb.AppendLine("jsoncheck_avg_ms=" + (sw.Elapsed.TotalMilliseconds / 5000).ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture));
            sb.AppendLine("ws_mb=" + (Process.GetCurrentProcess().WorkingSet64 / 1048576));
            return sb.ToString();
        }

        /// <summary>Проверка самообновления: последний релиз с GitHub, скачивание и сверка SHA-256; с папкой — запуск установки.</summary>
        static string UpdateTest(string resultPath, string installDir)
        {
            var sb = new StringBuilder();
            try
            {
                AppUpdater.ReleaseInfo rel;
                string err = AppUpdater.Check(out rel);
                sb.AppendLine("check_err=[" + err + "] version=" + rel.Version + " newer=" + rel.Newer + " sha_asset=" + (rel.ShaUrl ?? ""));
                bool okCheck = err.Length == 0 && rel.Version.Length > 0 && rel.ZipUrl.Length > 0;
                sb.AppendLine("PASS update-check=" + okCheck);
                if (!okCheck) return sb.ToString();

                string dir = Path.GetDirectoryName(Path.GetFullPath(resultPath));
                string zip = Path.Combine(dir, "update-test-" + rel.Version + ".zip");
                try { if (File.Exists(zip)) File.Delete(zip); } catch { }
                string derr = AppUpdater.DownloadAndVerify(rel, zip, null);
                string got = File.Exists(zip) ? AppUpdater.Sha256Of(zip) : "";
                bool okDl = derr.Length == 0 && got.Length == 64 && string.Equals(got, rel.Sha256, StringComparison.OrdinalIgnoreCase);
                sb.AppendLine("download_err=[" + derr + "] sha_match=" + okDl + " bytes=" + (File.Exists(zip) ? new FileInfo(zip).Length : 0));
                sb.AppendLine("PASS update-download=" + okDl);
                if (string.IsNullOrEmpty(installDir) || !okDl) { try { File.Delete(zip); } catch { } return sb.ToString(); }

                string bad = AppUpdater.StartInstall(zip, installDir, false, 1, "0000");
                sb.AppendLine("PASS update-bad-sha-refused=" + (bad.Length > 0));
                string target = Path.GetFullPath(installDir);
                string exe = Path.Combine(target, "SysWidget.exe");
                sb.AppendLine("target_before=" + (File.Exists(exe) ? AppUpdater.Sha256Of(exe) : "missing"));
                string serr = AppUpdater.StartInstall(zip, target, false, Process.GetCurrentProcess().Id, rel.Sha256);
                sb.AppendLine("install_err=[" + serr + "]");
                sb.AppendLine("PASS update-install-start=" + (serr.Length == 0));
                return sb.ToString();
            }
            catch (Exception ex) { sb.AppendLine("FAIL update-test: " + ex.Message); return sb.ToString(); }
        }

        /// <summary>
        /// Проверка скрипта деинсталлятора на dummy-папках: обычные файлы удаляются, а junction внутри папки данных
        /// удаляется как ссылка — цель junction и её файлы остаются целы.
        /// </summary>
        static string UninstallTest(string resultPath)
        {
            var sb = new StringBuilder();
            string dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(resultPath)), "uninstall-test");
            try
            {
                if (Directory.Exists(dir))
                {
                    // прошлый прогон мог оставить junction — снимаем его, не трогая цель
                    try { Directory.Delete(Path.Combine(dir, "data", "link"), false); } catch { }
                    Directory.Delete(dir, true);
                }
            }
            catch { }
            Directory.CreateDirectory(dir);
            string data = Path.Combine(dir, "data");
            string app = Path.Combine(dir, "app");
            string target = Path.Combine(dir, "target");
            Directory.CreateDirectory(Path.Combine(data, "sub"));
            Directory.CreateDirectory(app);
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(data, "a.txt"), "a");
            File.WriteAllText(Path.Combine(data, "sub", "b.txt"), "b");
            File.WriteAllText(Path.Combine(target, "keep.txt"), "keep");
            File.WriteAllText(Path.Combine(app, "app-file.bin"), "x");
            // junction на папку вне данных (как у пользователя: ссылка на рабочую папку)
            var psi = new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + Path.Combine(data, "link") + "\" \"" + target + "\"");
            psi.UseShellExecute = false; psi.CreateNoWindow = true; psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
            using (Process p = Process.Start(psi)) { p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd(); p.WaitForExit(10000); }
            bool junction = Directory.Exists(Path.Combine(data, "link"));
            sb.AppendLine("junction=" + junction);

            string script = Path.Combine(dir, "test-uninstall.ps1");
            File.WriteAllText(script, Uninstall.TestScript(new[] { data, app }), new UTF8Encoding(true));
            var rpsi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\"");
            rpsi.UseShellExecute = false; rpsi.CreateNoWindow = true;
            using (Process p = Process.Start(rpsi)) { p.WaitForExit(40000); }

            bool dataGone = !Directory.Exists(data);
            bool appGone = !Directory.Exists(app);
            bool targetKept = File.Exists(Path.Combine(target, "keep.txt"));
            sb.AppendLine("data_gone=" + dataGone + " app_gone=" + appGone + " junction_target_kept=" + targetKept);
            sb.AppendLine("PASS uninstall-script=" + (junction && dataGone && appGone && targetKept));
            try { Directory.Delete(dir, true); } catch { }
            return sb.ToString();
        }

        /// <summary>Замер полного кольца истории (2880 минут): чтение файла и сериализация на UI-потоке.</summary>
        static string HistPerf(string dir)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string f = Path.Combine(dir, "hist-perf.txt");
            long now = DateTime.UtcNow.Ticks / TimeSpan.TicksPerMinute;
            int rows = SysWidget.History.LongMinutes;
            long first = now - (rows - 1);
            var sb = new StringBuilder();
            sb.Append("SWH1\n");
            for (int key = 0; key < 8; key++)
            {
                sb.Append("K|").Append(key.ToString(inv)).Append('|').Append(first.ToString(inv)).Append('|');
                for (int i = 0; i < rows; i++) { if (i > 0) sb.Append(','); sb.Append(i % 7 == 0 ? "-" : "12.5"); }
                sb.Append('|');
                for (int i = 0; i < rows; i++) { if (i > 0) sb.Append(','); sb.Append(i % 7 == 0 ? "-" : "25"); }
                sb.Append('\n');
            }
            for (int i = 0; i < rows; i++)
            {
                long mm = first + i;
                sb.Append("T|").Append(mm.ToString(inv)).Append("|60\n");
                for (int k = 0; k < 4; k++)
                    sb.Append("P|").Append(mm.ToString(inv)).Append("|proc").Append(k.ToString(inv)).Append("|5.5|120|1.2|3\n");
            }
            File.WriteAllText(f, sb.ToString(), Encoding.UTF8);
            var sw = Stopwatch.StartNew();
            var h = new SysWidget.History();
            h.Load(f);
            double loadMs = sw.Elapsed.TotalMilliseconds;
            sw = Stopwatch.StartNew();
            int len = h.Serialize().Length;
            double serMs = sw.Elapsed.TotalMilliseconds;
            try { File.Delete(f); } catch { }
            return "hist_rows=" + rows + " hist_load_ms=" + loadMs.ToString("0.0", inv) + " hist_serialize_ms=" + serMs.ToString("0.0", inv) + " hist_len=" + len;
        }

        /// <summary>Проверка новой волны: предложения правил, дубликаты, пакет настроек, сводка за сутки, обновления Windows.</summary>
        static string NextTest(string resultPath)
        {
            var sb = new StringBuilder();
            // 1. AutoSuggest на искусственных записях
            try
            {
                DateTime now = DateTime.Now;
                var fake = new List<ActionEntry>();
                for (int i = 0; i < 4; i++) fake.Add(new ActionEntry { Time = now.AddHours(-i), Kind = 0, Text = "Ended process: DemoApp.exe", Key = "kill|DemoApp.exe" });
                fake.Add(new ActionEntry { Time = now.AddHours(-5), Kind = 0, Text = "Suspended: demo", Key = "suspend|demo" });
                fake.Add(new ActionEntry { Time = now.AddHours(-6), Kind = 0, Text = "Suspended: demo", Key = "suspend|demo" });
                for (int i = 0; i < 3; i++) fake.Add(new ActionEntry { Time = now.AddHours(-10 - i), Kind = 0, Text = "Startup disabled: Tool", Key = "auto_off|0|Tool|run|Tool" });
                fake.Add(new ActionEntry { Time = now.AddHours(-20), Kind = 0, Text = "Blocked", Key = "fw_block|C:\\Program Files\\Bad\\bad.exe" });
                fake.Add(new ActionEntry { Time = now.AddHours(-21), Kind = 0, Text = "Blocked", Key = "fw_block|C:\\Program Files\\Bad\\bad.exe" });
                fake.Add(new ActionEntry { Time = now.AddHours(-22), Kind = 0, Text = "Blocked", Key = "fw_block|C:\\Program Files\\Bad\\bad.exe" });
                List<RuleSuggestion> sug = AutoSuggest.FromLog(fake);
                sb.AppendLine("suggestions=" + sug.Count);
                foreach (RuleSuggestion s in sug)
                {
                    AutoRule r = AutoSuggest.BuildRule(s);
                    sb.AppendLine("  SUG " + s.Kind + "|" + s.Display + " x" + s.Count + " -> " + AutoPilotStore.Describe(r));
                }
                bool okSug = sug.Count == 3;
                if (okSug)
                {
                    AutoRule r = AutoSuggest.BuildRule(sug[0]);
                    okSug = sug[0].Count == 4 && AutoPilotStore.ActionIds.Length == 20
                        && Array.IndexOf(AutoPilotStore.ActionIds, "svc_stop") >= 0 && Array.IndexOf(AutoPilotStore.ActionIds, "auto_off") >= 0;
                }
                sb.AppendLine("PASS suggestions=" + okSug);
            }
            catch (Exception ex) { sb.AppendLine("FAIL suggestions: " + ex.Message); }

            // 2. Дубликаты на временной папке рядом с отчётом
            try
            {
                string dir = Path.Combine(Path.GetDirectoryName(resultPath), "selftest-dup");
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
                Directory.CreateDirectory(dir);
                int sz = 1536 * 1024;
                byte[] a = new byte[sz], b = new byte[sz];
                var rnd = new Random(12345);
                rnd.NextBytes(a);
                rnd.NextBytes(b);
                string fa = Path.Combine(dir, "a.bin"), fa2 = Path.Combine(dir, "a-copy.bin"), fa3 = Path.Combine(dir, "sub-a-copy.bin"), fb = Path.Combine(dir, "b.bin");
                File.WriteAllBytes(fa, a);
                File.WriteAllBytes(fa2, a);
                File.WriteAllBytes(fa3, a);
                File.WriteAllBytes(fb, b);
                // одинаковая длина, но другой файл; и маленький файл
                File.WriteAllText(Path.Combine(dir, "small.txt"), "hello");
                var paths = new List<string> { fa, fa2, fa3, fb, Path.Combine(dir, "small.txt") };
                List<DupGroup> gs = DupFinder.FindGroups(paths);
                sb.AppendLine("dup groups=" + gs.Count + (gs.Count > 0 ? " files=" + gs[0].Files.Count + " size=" + gs[0].Size : ""));
                bool okDup = gs.Count == 1 && gs[0].Files.Count == 3 && gs[0].Size == sz;
                sb.AppendLine("PASS duplicates=" + okDup);

                // корзина: маленькая лишняя копия должна уйти в корзину и исчезнуть из группы
                string rc1 = Path.Combine(dir, "rc-1.txt"), rc2 = Path.Combine(dir, "rc-2.txt");
                File.WriteAllText(rc1, "recycle-test");
                File.WriteAllText(rc2, "recycle-test");
                var rg = new List<DupGroup>();
                var grp = new DupGroup { Size = 12 };
                grp.Files.Add(rc1); grp.Files.Add(rc2);
                rg.Add(grp);
                DupFinder.Groups = rg;
                string rerr2 = DupFinder.Recycle(rc2);
                bool okRec = rerr2.Length == 0 && !File.Exists(rc2) && File.Exists(rc1);
                sb.AppendLine("PASS recycle-bin=" + okRec + (rerr2.Length > 0 ? " err=[" + rerr2 + "]" : ""));
                try { Directory.Delete(dir, true); } catch { }
            }
            catch (Exception ex) { sb.AppendLine("FAIL duplicates: " + ex.Message); }

            // 3. Пакет настроек: экспорт → чтение → проверка состава; битый файл отклоняется
            try
            {
                string pack = resultPath + ".swpack";
                string err = SettingsPack.Export(pack);
                sb.AppendLine("pack export=[" + err + "] exists=" + File.Exists(pack) + " size=" + (File.Exists(pack) ? new FileInfo(pack).Length : 0));
                string rerr;
                SettingsPackData data = SettingsPack.Read(pack, out rerr);
                bool okPack = err.Length == 0 && data != null && data.Entries.Count > 0;
                if (data != null)
                {
                    var names = new StringBuilder();
                    foreach (PackEntry e in data.Entries) { if (names.Length > 0) names.Append(","); names.Append(e.Name); }
                    sb.AppendLine("pack entries=" + data.Entries.Count + " names=" + names);
                }
                string bad = resultPath + ".bad";
                File.WriteAllText(bad, "NOTAPACK\n@@FILE\tprefs.json\tAAAA\n");
                string berr;
                SettingsPackData badData = SettingsPack.Read(bad, out berr);
                okPack = okPack && badData == null && berr.Length > 0;
                sb.AppendLine("pack bad rejected=" + (badData == null) + " err=[" + berr + "]");
                sb.AppendLine("PASS pack=" + okPack);
                try { File.Delete(pack); } catch { }
                try { File.Delete(bad); } catch { }
            }
            catch (Exception ex) { sb.AppendLine("FAIL pack: " + ex.Message); }

            // 4. Сводка за сутки собирается
            try
            {
                string brief = DailyBrief.Build();
                bool okB = brief.Length > 300 && brief.IndexOf(Lang.S("Главное: ", "Key points: "), StringComparison.Ordinal) >= 0 && brief.IndexOf(Lang.S("ЧТО СДЕЛАТЬ СЕГОДНЯ", "TO DO TODAY"), StringComparison.Ordinal) >= 0;
                sb.AppendLine("brief chars=" + brief.Length + " lines=" + brief.Split('\n').Length);
                sb.AppendLine("PASS dailybrief=" + okB);
            }
            catch (Exception ex) { sb.AppendLine("FAIL dailybrief: " + ex.Message); }

            // 5. Обновления Windows: чтение журнала и разбор
            try
            {
                var sw = Stopwatch.StartNew();
                UpdateImpact.RefreshSync();
                List<WinUpdate> ups = UpdateImpact.Items();
                sb.AppendLine("updates=" + ups.Count + " checked=" + (UpdateImpact.Checked > DateTime.MinValue) + " err=[" + UpdateImpact.Error + "] sec=" + sw.Elapsed.TotalSeconds.ToString("0.0"));
                int n = 0;
                foreach (WinUpdate u in ups) { if (n++ >= 3) break; sb.AppendLine("  UPD " + u.Time.ToString("dd.MM.yyyy HH:mm") + " " + u.Title); }
                string rep = UpdateImpact.AnalyzeRecent(30, 1);
                bool okU = rep.Length > 50 && rep.IndexOf(Lang.S("что изменилось после обновления", "what changed after Windows updates"), StringComparison.OrdinalIgnoreCase) >= 0;
                sb.AppendLine("update report chars=" + rep.Length + " lines=" + rep.Split('\n').Length);
                sb.AppendLine("PASS updates=" + okU);
            }
            catch (Exception ex) { sb.AppendLine("FAIL updates: " + ex.Message); }

            sb.AppendLine("fullscreen quiet=" + FullscreenAuto.QuietEnabled + " game=" + FullscreenAuto.GameEnabled + " userBusy=" + Native.UserBusy());
            return sb.ToString();
        }

        /// <summary>
        /// Проверка «Разгона»: чистая оценка (здоровый ПК — «летит», мёртвый — у нуля), фильтр автозагрузки,
        /// неизменность галочек очистки диска, живое сканирование без действий и отчёт «было → стало».
        /// </summary>
        static string OptimizerTest()
        {
            var sb = new StringBuilder();
            int pass = 0, fail = 0;
            Action<string, bool, string> check = delegate(string name, bool ok, string detail)
            {
                if (ok) pass++; else fail++;
                sb.AppendLine((ok ? "PASS " : "FAIL ") + name + (detail != null && detail.Length > 0 ? " :: " + detail : ""));
            };

            // здоровый ПК: ни одного штрафа
            var good = new OptMetrics
            {
                HasStats = true, Cpu = 8, RamPct = 45, RamUsedGB = 7.2, RamTotalGB = 16, OnAc = true, PowerWarn = false,
                PowerName = "Сбалансированная", SysTotalBytes = 500L * 1073741824L, SysFreeBytes = 300L * 1073741824L,
                JunkBytes = 50L * 1048576L, JunkFiles = 10, RecycleBytes = 0, StartupOn = 5, StartupHeavy = 0, StartupUser = 0,
                TopCpuPct = 3, TopRamMb = 300
            };
            List<OptFinding> gf = Optimizer.Evaluate(good);
            int gs = Optimizer.ScoreOf(gf);
            check("healthy-score", gs >= 90 && Optimizer.GradeKey(gs) == "fast" && gf.Count == 0, "score=" + gs + " findings=" + gf.Count);

            // мёртвый ПК: все проблемы разом — оценка у нуля
            var dead = new OptMetrics
            {
                HasStats = true, Cpu = 92, RamPct = 95, RamUsedGB = 15.2, RamTotalGB = 16, OnAc = true, PowerWarn = true,
                PowerName = "Экономия", PowerHint = "экономия энергии, ЦП работает медленнее",
                SysTotalBytes = 500L * 1073741824L, SysFreeBytes = 15L * 1073741824L,
                JunkBytes = 8L * 1073741824L, JunkFiles = 5000, RecycleBytes = 6L * 1073741824L,
                StartupOn = 35, StartupHeavy = 6, StartupUser = 20, TopCpuPct = 45, TopCpuName = "demo", TopRamMb = 2500,
                Hangs = 2, Leaks = 2, HangNames = "demo1, demo2", LeakNames = "demo3"
            };
            List<OptFinding> df = Optimizer.Evaluate(dead);
            int ds = Optimizer.ScoreOf(df);
            var ids = new HashSet<string>();
            foreach (OptFinding f in df) ids.Add(f.Id);
            string need = "power,disk,junk,recycle,ram,startup,load,hangs,leaks";
            bool allIds = true;
            foreach (string id in need.Split(',')) if (!ids.Contains(id)) { allIds = false; sb.AppendLine("  missing finding " + id); }
            check("dead-score", ds <= 15 && Optimizer.GradeKey(ds) == "dead", "score=" + ds + " findings=" + df.Count);
            check("dead-findings", allIds, "count=" + df.Count);

            // средний случай: только мусор 1.5 ГБ — штраф 5
            var mid = new OptMetrics { HasStats = true, Cpu = 10, RamPct = 40, OnAc = true, PowerWarn = false, SysTotalBytes = 500L * 1073741824L, SysFreeBytes = 300L * 1073741824L, JunkBytes = 1536L * 1048576L, StartupOn = 4 };
            int ms = Optimizer.ScoreOf(Optimizer.Evaluate(mid));
            check("mid-score", ms == 95, "score=" + ms);

            // фильтр автозагрузки: только включённые личные переключаемые, без защитных и самого виджета
            var list = new List<StartupItem>
            {
                new StartupItem { Name = "AppA", Kind = 0, Enabled = true, CanToggle = true, Impact = 2, MemMB = 100, RegName = "AppA", Exe = "C:\\x\\appa.exe" },
                new StartupItem { Name = "Off", Kind = 0, Enabled = false, CanToggle = true, RegName = "Off" },
                new StartupItem { Name = "NoToggle", Kind = 0, Enabled = true, CanToggle = false, RegName = "NoToggle" },
                new StartupItem { Name = "AllUsers", Kind = 1, Enabled = true, CanToggle = true, RegName = "AllUsers", Exe = "C:\\x\\b.exe" },
                new StartupItem { Name = "SysWidget", Kind = 0, Enabled = true, CanToggle = true, IsSelf = true, RegName = "SysWidget" },
                new StartupItem { Name = "FolderApp", Kind = 2, Enabled = true, CanToggle = true, Impact = 3, MemMB = 300, RegName = "FolderApp", Exe = "C:\\x\\folder.exe" },
                new StartupItem { Name = "avp", Kind = 0, Enabled = true, CanToggle = true, RegName = "avp", Exe = "C:\\x\\avp.exe" },
                new StartupItem { Name = "SecurityHealth", Kind = 0, Enabled = true, CanToggle = true, RegName = "SecurityHealth" }
            };
            List<StartupItem> recs = Optimizer.RecommendedStartup(list);
            check("startup-filter", recs.Count == 2 && recs[0].Name == "FolderApp" && recs[1].Name == "AppA",
                "count=" + recs.Count + (recs.Count > 0 ? " first=" + recs[0].Name : ""));

            // безопасное сканирование мусора не меняет галочки категорий в «Диагностике»
            bool[] before = new bool[DiskCleaner.Categories.Length];
            for (int i = 0; i < before.Length; i++) before[i] = DiskCleaner.Categories[i].On;
            long recBytes = 0; int junkFiles = 0;
            long safe = 0;
            try { safe = DiskCleaner.ScanSafe(out recBytes, out junkFiles); } catch (Exception ex) { sb.AppendLine("  scan safe error: " + ex.Message); }
            bool same = true;
            for (int i = 0; i < before.Length; i++) if (DiskCleaner.Categories[i].On != before[i]) same = false;
            check("cleaner-flags-safe", same, "safe=" + DiskCleaner.Size(safe) + " recycle=" + DiskCleaner.Size(recBytes) + " files=" + junkFiles);

            // живое сканирование (только чтение)
            try
            {
                var sw = Stopwatch.StartNew();
                OptSnapshot live = Optimizer.Scan(null);
                bool ok = live != null && live.Metrics != null && live.Findings != null && live.Hogs != null
                    && live.Score >= 0 && live.Score <= 100 && live.GradeKey.Length > 0 && live.Potential >= 0;
                sb.AppendLine("live score=" + live.Score + " grade=" + live.GradeKey + " findings=" + live.Findings.Count + " hogs=" + live.Hogs.Count
                    + " startupRecs=" + live.StartupRecs.Count + " junk=" + DiskCleaner.Size(live.Metrics.JunkBytes) + " sec=" + sw.Elapsed.TotalSeconds.ToString("0.0"));
                foreach (OptFinding f in live.Findings) sb.AppendLine("  F -" + f.Penalty + " " + f.Id + " | " + f.Detail);
                check("live-scan", ok, "score=" + (live == null ? -1 : live.Score));
            }
            catch (Exception ex) { check("live-scan", false, ex.Message); }

            // отчёт «было → стало»
            var b = new OptSnapshot { Score = 34, GradeKey = "dead" };
            var a = new OptSnapshot { Score = 78, GradeKey = "good", Findings = new List<OptFinding>() };
            string rep = Optimizer.BuildReport(b, a, new List<string> { "test action" });
            check("report", rep.IndexOf("34/100", StringComparison.Ordinal) >= 0 && rep.IndexOf("78/100", StringComparison.Ordinal) >= 0
                && rep.IndexOf("test action", StringComparison.Ordinal) >= 0, "chars=" + rep.Length);

            sb.AppendLine("RESULT pass=" + pass + " fail=" + fail);
            return sb.ToString();
        }

        /// <summary>Проверка поиска ошибок в интернете: адреса поисковиков, очистка личных данных, запросы для строк «Диагностики».</summary>
        static string WebSearchTest()
        {
            var sb = new StringBuilder();
            int pass = 0, fail = 0;
            Action<string, bool, string> check = delegate(string name, bool ok, string detail)
            {
                if (ok) pass++; else fail++;
                sb.AppendLine((ok ? "PASS " : "FAIL ") + name + (detail != null && detail.Length > 0 ? " :: " + detail : ""));
            };

            string q = "Event ID 1000";
            string enc = Uri.EscapeDataString(q);
            check("url-yandex", WebSearch.Url(q, 0) == "https://yandex.ru/search/?text=" + enc, WebSearch.Url(q, 0));
            check("url-google", WebSearch.Url(q, 1) == "https://www.google.com/search?q=" + enc, WebSearch.Url(q, 1));
            check("url-bing", WebSearch.Url(q, 2) == "https://www.bing.com/search?q=" + enc, WebSearch.Url(q, 2));
            check("url-ddg", WebSearch.Url(q, 3) == "https://duckduckgo.com/?q=" + enc, WebSearch.Url(q, 3));

            string s1 = WebSearch.Scrub("Faulting app C:\\Users\\Ivan\\AppData\\Local\\Temp\\foo.log, mail ivan@example.com", 300);
            check("scrub-user-path", s1.IndexOf("Ivan", StringComparison.OrdinalIgnoreCase) < 0 && s1.IndexOf("example.com", StringComparison.OrdinalIgnoreCase) < 0
                && s1.IndexOf("C:\\", StringComparison.OrdinalIgnoreCase) < 0, s1);
            string s2 = WebSearch.Scrub("C:\\Program Files\\App\\app.exe  failed\r\n  again", 300);
            check("scrub-path-spaces", s2.IndexOf("app.exe", StringComparison.OrdinalIgnoreCase) < 0 && s2.IndexOf("again", StringComparison.Ordinal) >= 0 && s2.IndexOf("\\", StringComparison.Ordinal) < 0, s2);
            string s3 = WebSearch.Scrub("1234567890 1234567890 1234567890", 15);
            check("scrub-max", s3.Length <= 16 && s3.EndsWith("…", StringComparison.Ordinal), "len=" + s3.Length + " [" + s3 + "]");

            var ev = new PcRow { Provider = "Application Error", EventId = 1000, Log = "Application", Message = "Faulting application C:\\Users\\Ivan\\app.exe failed" };
            string q0 = WebSearch.RowQuery(0, ev);
            check("query-event", q0.IndexOf("Application Error", StringComparison.Ordinal) >= 0 && q0.IndexOf("Event ID 1000", StringComparison.Ordinal) >= 0
                && q0.IndexOf("Ivan", StringComparison.OrdinalIgnoreCase) < 0 && q0.IndexOf("C:\\", StringComparison.OrdinalIgnoreCase) < 0, q0);

            var bsod = new PcRow { Provider = "Microsoft-Windows-Kernel-Power", EventId = 41, Log = "System", Code = "0x0000007E", Name = "0x0000007E SYSTEM_THREAD_EXCEPTION_NOT_HANDLED" };
            string q1 = WebSearch.RowQuery(1, bsod);
            check("query-bsod", q1.IndexOf("0x0000007E", StringComparison.OrdinalIgnoreCase) >= 0 && q1.IndexOf("BSOD", StringComparison.Ordinal) >= 0, q1);

            var crash = new PcRow { Provider = "Application Error", EventId = 1000, Log = "Application", Name = "demo.exe", Module = "foo.dll", Code = "0xc0000005" };
            string q2 = WebSearch.RowQuery(1, crash);
            check("query-crash", q2.IndexOf("demo.exe", StringComparison.Ordinal) >= 0 && q2.IndexOf("foo.dll", StringComparison.Ordinal) >= 0
                && q2.IndexOf("0xc0000005", StringComparison.Ordinal) >= 0, q2);

            var dump = new PcRow { Provider = "dump", Name = "121922-01.dmp" };
            check("query-dump-empty", WebSearch.RowQuery(1, dump) == "", "");
            var app = new PcRow { Name = "demo.exe", Module = "foo.dll", Code = "0xc0000005", Count = 2 };
            string q3 = WebSearch.RowQuery(2, app);
            check("query-app", q3.IndexOf("demo.exe", StringComparison.Ordinal) >= 0 && q3.IndexOf("Application Error", StringComparison.Ordinal) >= 0, q3);
            check("query-empty-row", WebSearch.RowQuery(0, null) == "", "");

            // поиск «что это?» из списков процессов, служб, автозагрузки, программ, зависаний, изменений
            string pq = WebSearch.ProcessQuery("C:\\x\\demo.exe");
            check("query-process", pq.IndexOf("demo.exe", StringComparison.Ordinal) >= 0 && pq.IndexOf("C:\\", StringComparison.Ordinal) < 0, pq);
            string sq = WebSearch.ServiceQuery("wuauserv", "Windows Update");
            check("query-service", sq.IndexOf("wuauserv", StringComparison.Ordinal) >= 0 && sq.IndexOf("Windows Update", StringComparison.Ordinal) >= 0
                && sq.IndexOf("C:\\", StringComparison.Ordinal) < 0, sq);
            string stq = WebSearch.StartupQuery("AppA", "C:\\Program Files\\AppA\\appa.exe");
            check("query-startup", stq.IndexOf("AppA", StringComparison.Ordinal) >= 0 && stq.IndexOf("appa.exe", StringComparison.Ordinal) >= 0, stq);
            string prq = WebSearch.ProgramQuery("7-Zip", "Igor Pavlov");
            check("query-program", prq.IndexOf("7-Zip", StringComparison.Ordinal) >= 0 && prq.IndexOf("Igor Pavlov", StringComparison.Ordinal) >= 0, prq);
            var inst = new PcRow { Name = "7-Zip", Module = "Igor Pavlov" };
            string q14 = WebSearch.RowQuery(14, inst);
            check("query-installed", q14.IndexOf("7-Zip", StringComparison.Ordinal) >= 0 && q14.IndexOf("Igor Pavlov", StringComparison.Ordinal) >= 0, q14);
            string hq = WebSearch.HangQuery("demo.exe", "leak", "");
            check("query-hang", hq.IndexOf("demo.exe", StringComparison.Ordinal) >= 0 && hq.IndexOf("demo.exe", StringComparison.Ordinal) < hq.Length - 4, hq);
            string cq = WebSearch.ChangeQuery("svc", "SomeService", "SomeSvc");
            check("query-change", cq.IndexOf("SomeService", StringComparison.Ordinal) >= 0 && cq.IndexOf("SomeSvc", StringComparison.Ordinal) >= 0, cq);
            check("query-change-empty-type", WebSearch.ChangeQuery("", "OnlyName", "") == "OnlyName", WebSearch.ChangeQuery("", "OnlyName", ""));

            // разбор hosts: комментарии, инлайн-комментарии, табы, пустые строки
            List<string> ha = PcInfo.HostsActive("# comment\r\n  127.0.0.1\tlocalhost  # local\r\n\r\n0.0.0.0 ads.example.com\r\n");
            check("hosts-active", ha.Count == 2 && ha[0] == "127.0.0.1 localhost" && ha[1] == "0.0.0.0 ads.example.com", "count=" + ha.Count);
            check("hosts-empty", PcInfo.HostsActive("# only comment\n\n").Count == 0, "");

            // настройка поисковика переживает сохранение и чтение prefs.json
            int old = Prefs.SearchEngine;
            Prefs.SearchEngine = 2;
            string json = Prefs.ToJson();
            Prefs.SearchEngine = 0;
            Prefs.Parse(json);
            check("prefs-roundtrip", Prefs.SearchEngine == 2, "engine=" + Prefs.SearchEngine);
            Prefs.SearchEngine = old;

            // VirusTotal: адрес и SHA-256 (эталон для строки «abc»)
            check("vt-url", WebSearch.VirusTotalUrl("ABCDEF") == "https://www.virustotal.com/gui/file/abcdef", WebSearch.VirusTotalUrl("ABCDEF"));
            string tf = Path.Combine(Path.GetTempPath(), "sw-hash-test.txt");
            string hash = ""; string herr = "";
            try
            {
                File.WriteAllText(tf, "abc", new UTF8Encoding(false));
                hash = HashCheck.Sha256(tf, out herr);
            }
            catch (Exception ex) { herr = ex.Message; }
            finally { try { File.Delete(tf); } catch { } }
            check("hash-sha256", hash == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", hash.Length > 0 ? hash.Substring(0, 16) + "…" : herr);
            string missErr = "";
            string miss = HashCheck.Sha256(Path.Combine(Path.GetTempPath(), "sw-no-such-file-12345.bin"), out missErr);
            check("hash-missing", miss.Length == 0 && missErr.Length > 0, missErr);

            sb.AppendLine("RESULT pass=" + pass + " fail=" + fail);
            return sb.ToString();
        }

        /// <summary>Очистка истории и куков: временная копия профилей Chrome, Edge и Firefox; реальные браузеры не трогаются.</summary>
        static string PrivacyTest()
        {
            var sb = new StringBuilder();
            int pass = 0, fail = 0;
            Action<string, bool, string> check = delegate(string name, bool ok, string detail)
            {
                if (ok) pass++; else fail++;
                sb.AppendLine((ok ? "PASS " : "FAIL ") + name + (detail != null && detail.Length > 0 ? " :: " + detail : ""));
            };
            string root = Path.Combine(Path.GetTempPath(), "sw-privacy-" + Process.GetCurrentProcess().Id);
            try
            {
                string local = Path.Combine(root, "local");
                string roaming = Path.Combine(root, "roaming");

                // Chrome: Default и Profile 1; Edge: Default — считается запущенным
                string chrome = Path.Combine(local, @"Google\Chrome\User Data\Default");
                Directory.CreateDirectory(Path.Combine(chrome, "Network"));
                File.WriteAllText(Path.Combine(chrome, "History"), new string('h', 1000));
                File.WriteAllText(Path.Combine(chrome, "History-journal"), "j");
                File.WriteAllText(Path.Combine(chrome, "Network", "Cookies"), new string('c', 200));
                File.WriteAllText(Path.Combine(chrome, "Bookmarks"), "bookmarks");
                File.WriteAllText(Path.Combine(chrome, "Login Data"), "passwords");
                string p2 = Path.Combine(local, @"Google\Chrome\User Data\Profile 1");
                Directory.CreateDirectory(p2);
                File.WriteAllText(Path.Combine(p2, "History"), "12345");
                File.WriteAllText(Path.Combine(p2, "Cookies"), "123");
                File.WriteAllText(Path.Combine(p2, "Web Data"), "autofill");
                string edge = Path.Combine(local, @"Microsoft\Edge\User Data\Default");
                Directory.CreateDirectory(Path.Combine(edge, "Network"));
                File.WriteAllText(Path.Combine(edge, "History"), "edge-hist");
                File.WriteAllText(Path.Combine(edge, "Network", "Cookies"), "edge-cook");

                // Firefox: places.sqlite с закладкой и посещением, cookies.sqlite
                string ffp = Path.Combine(roaming, @"Mozilla\Firefox\Profiles\abc.default");
                Directory.CreateDirectory(ffp);
                string places = Path.Combine(ffp, "places.sqlite");
                File.WriteAllBytes(places, new byte[0]);
                string sqlErr = "";
                bool created = BrowserPrivacy.SqliteExec(places,
                    "CREATE TABLE moz_places(id INTEGER PRIMARY KEY, url TEXT);" +
                    "CREATE TABLE moz_bookmarks(id INTEGER PRIMARY KEY, fk INTEGER);" +
                    "CREATE TABLE moz_historyvisits(id INTEGER PRIMARY KEY, place_id INTEGER);" +
                    "INSERT INTO moz_places VALUES(1,'https://bookmark.example');" +
                    "INSERT INTO moz_places VALUES(2,'https://visited.example');" +
                    "INSERT INTO moz_bookmarks VALUES(1,1);" +
                    "INSERT INTO moz_historyvisits VALUES(1,1);" +
                    "INSERT INTO moz_historyvisits VALUES(2,2);", out sqlErr);
                check("sqlite-create", created, sqlErr);
                File.WriteAllText(Path.Combine(ffp, "cookies.sqlite"), "ff-cookies");

                var running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                running.Add("msedge");
                List<BrowserPrivacy.Target> scan = BrowserPrivacy.ScanAt(local, roaming, running);
                BrowserPrivacy.Target tc = null, te = null, tf = null;
                foreach (BrowserPrivacy.Target t in scan)
                {
                    if (t.Browser == Lang.S("Google Chrome", "Google Chrome") && t.Profile == "Default") tc = t;
                    if (t.Browser == "Microsoft Edge") te = t;
                    if (t.IsFirefox) tf = t;
                }
                check("scan-chrome", tc != null && tc.HistoryBytes == 1001 && tc.CookiesBytes == 200 && tc.Files == 2 && !tc.Running,
                    tc == null ? "нет" : BrowserPrivacy.Describe(tc));
                check("scan-edge-running", te != null && te.Running && te.HistoryBytes == 9, te == null ? "нет" : BrowserPrivacy.Describe(te));
                check("scan-firefox", tf != null && tf.IsFirefox && tf.Profile == "abc.default" && tf.CookiesPath.Length > 0,
                    tf == null ? "нет" : BrowserPrivacy.Describe(tf));
                check("category-present", Array.Exists(DiskCleaner.Categories, delegate(DiskCleaner.Category c) { return c.Special == 2 && !c.On; }), "");

                BrowserPrivacy.Result res = BrowserPrivacy.CleanAt(local, roaming, running);
                check("chrome-history-removed", !File.Exists(Path.Combine(chrome, "History")) && !File.Exists(Path.Combine(chrome, "History-journal")), "");
                check("chrome-cookies-removed", !File.Exists(Path.Combine(chrome, "Network", "Cookies")), "");
                check("chrome-kept", File.Exists(Path.Combine(chrome, "Bookmarks")) && File.Exists(Path.Combine(chrome, "Login Data")), "");
                check("profile1-removed", !File.Exists(Path.Combine(p2, "History")) && !File.Exists(Path.Combine(p2, "Cookies")) && File.Exists(Path.Combine(p2, "Web Data")), "");
                check("edge-skipped", File.Exists(Path.Combine(edge, "History")) && File.Exists(Path.Combine(edge, "Network", "Cookies"))
                    && res.Running.Contains("Microsoft Edge") && res.Skipped >= 2, "running=" + string.Join(",", res.Running.ToArray()) + " skipped=" + res.Skipped);

                string qErr = "";
                string cookGone = File.Exists(Path.Combine(ffp, "cookies.sqlite")) ? "exists" : "gone";
                check("ff-cookies-removed", cookGone == "gone", cookGone);
                string urls = BrowserPrivacy.SqliteScalar(places, "SELECT group_concat(url, '|') FROM moz_places", out qErr);
                check("ff-bookmark-kept", urls == "https://bookmark.example", (urls ?? "null") + " " + qErr);
                string visits = BrowserPrivacy.SqliteScalar(places, "SELECT COUNT(*) FROM moz_historyvisits", out qErr);
                check("ff-visits-cleared", visits == "0", (visits ?? "null") + " " + qErr);
                check("result-counts", res.Freed > 0 && res.Deleted >= 5, "freed=" + res.Freed + " deleted=" + res.Deleted);
            }
            catch (Exception ex)
            {
                fail++;
                sb.AppendLine("FAIL exception :: " + ex.Message);
            }
            finally
            {
                try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
            }
            sb.AppendLine("RESULT pass=" + pass + " fail=" + fail);
            return sb.ToString();
        }

        /// <summary>Расширенный аудит скрытых точек автозапуска: отчёт по текущей системе.</summary>
        static string HiddenTest()
        {
            int n = 0;
            string text = HiddenAutostart.Report(out n);
            return "count=" + n + "\r\n" + text;
        }

        /// <summary>Проверка «Сервиса»: чекпоинт (снимок + сравнение с текущим), регламент, питание, зависания.</summary>
        static string CareTest()
        {
            var sb = new StringBuilder();
            var sw = Stopwatch.StartNew();
            CheckpointInfo ci = CheckpointStore.Take("selftest", false);
            sb.AppendLine("checkpoint entries=" + (ci == null ? 0 : ci.Count) + " sec=" + sw.Elapsed.TotalSeconds.ToString("0.0"));
            sw = Stopwatch.StartNew();
            List<CpDiff> diffs = CheckpointStore.DiffWithNow(ci);
            sb.AppendLine("diff count=" + diffs.Count + " sec=" + sw.Elapsed.TotalSeconds.ToString("0.0"));
            foreach (CheckpointInfo x in CheckpointStore.All()) sb.AppendLine("cp " + x.Time.ToString("HH:mm:ss") + " " + x.Name + " entries=" + x.Count + " auto=" + x.Auto);
            sb.AppendLine("maintenance tasks=" + MaintenanceStore.All().Count + " due=" + MaintenanceStore.Due().Count + " summary=" + MaintenanceStore.Summary());
            sb.AppendLine("energy=" + EnergyReport.Build(new SysStats { Cpu = 15, RamPct = 40 }).Verdict);
            sb.AppendLine("watchdog issues=" + Watchdog.Current().Count + " auto=" + Watchdog.AutoRestart);
            sb.AppendLine("syswatch base=" + SystemWatch.BaselineText() + " events=" + SystemWatch.Events().Count);
            sb.AppendLine("webtoken=" + WebPanel.Token.Length + " port=" + WebPanel.Port);
            return sb.ToString();
        }

        static string HttpGet(string url, out int status, out string body)
        {
            status = 0; body = "";
            try
            {
                var req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
                req.Timeout = 4000;
                req.ReadWriteTimeout = 4000;
                req.AllowAutoRedirect = false;
                using (var resp = (System.Net.HttpWebResponse)req.GetResponse())
                {
                    status = (int)resp.StatusCode;
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) body = sr.ReadToEnd();
                }
            }
            catch (System.Net.WebException ex)
            {
                var resp = ex.Response as System.Net.HttpWebResponse;
                if (resp != null)
                {
                    status = (int)resp.StatusCode;
                    using (resp) using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) body = sr.ReadToEnd();
                }
                else body = ex.Message;
            }
            return body;
        }

        /// <summary>Проверка локальной веб-панели: запуск, доступ по токену, отказ без токена, остановка.</summary>
        static string WebTest()
        {
            var sb = new StringBuilder();
            string e = WebPanel.Start();
            sb.AppendLine("start=[" + e + "] running=" + WebPanel.Running + " port=" + WebPanel.Port + " url=" + WebPanel.Url());
            if (e.Length == 0)
            {
                WebPanel.Stats = new SysStats { Cpu = 12.3, RamPct = 45.6, RamUsedGB = 7.1, RamTotalGB = 16, DiskPct = 5, HasGpu = true, Gpu = 3, NetRxMBs = 0.2, NetTxMBs = 0.1 };
                string baseUrl = "http://" + WebPanel.LocalIp() + ":" + WebPanel.Port;
                int st; string body;
                body = HttpGet(baseUrl + "/api/state?t=" + WebPanel.Token, out st, out body);
                sb.AppendLine("state status=" + st + " hasCpu=" + (body.IndexOf("\"cpu\":12.3", StringComparison.Ordinal) >= 0) + " len=" + body.Length);
                body = HttpGet(baseUrl + "/api/state?t=wrongtoken", out st, out body);
                sb.AppendLine("wrong token status=" + st);
                body = HttpGet(baseUrl + "/?t=" + WebPanel.Token, out st, out body);
                sb.AppendLine("html status=" + st + " hasTitle=" + (body.IndexOf("SysWidget", StringComparison.Ordinal) >= 0) + " len=" + body.Length);
                WebPanel.Stats = null;
            }
            WebPanel.Stop();
            sb.AppendLine("stopped running=" + WebPanel.Running);
            return sb.ToString();
        }

        /// <summary>Проверка наблюдения за изменениями: один проход сбора и сверки с базовой линией.</summary>
        static string SysWatchTest()
        {
            var sb = new StringBuilder();
            var done = new ManualResetEvent(false);
            Action h = delegate { try { done.Set(); } catch { } };
            SystemWatch.Changed += h;
            var sw = Stopwatch.StartNew();
            SystemWatch.Run(true);
            bool ok = done.WaitOne(45000);
            SystemWatch.Changed -= h;
            sb.AppendLine("finished=" + ok + " sec=" + sw.Elapsed.TotalSeconds.ToString("0.0") + " busy=" + SystemWatch.Busy);
            sb.AppendLine("base=" + SystemWatch.BaselineText());
            List<SysChange> evs = SystemWatch.Events();
            sb.AppendLine("events=" + evs.Count);
            int n = 0;
            foreach (SysChange c in evs) { if (n++ >= 8) break; sb.AppendLine("EV " + c.Time.ToString("HH:mm") + " [" + c.Kind + "] " + c.Name + " | " + c.Detail); }
            return sb.ToString();
        }

        static string PcInfoTest()
        {
            var sb = new StringBuilder();
            var sw = Stopwatch.StartNew();
            foreach (PcRow r in PcInfo.Passport()) sb.AppendLine("P [" + r.Kind + "] " + r.Name + " = " + r.Detail + (r.Private ? "  (private)" : ""));
            sb.AppendLine("passport sec=" + sw.Elapsed.TotalSeconds.ToString("0.0"));
            foreach (PcRow r in PcInfo.Security()) sb.AppendLine("S sev=" + r.Severity + " " + r.Name + " = " + r.Detail + (r.Hint.Length > 0 ? " -> " + r.Hint : ""));
            sb.AppendLine("total sec=" + sw.Elapsed.TotalSeconds.ToString("0.0"));
            return sb.ToString();
        }

        static string PcLockTest()
        {
            var sb = new StringBuilder();
            string f = Path.Combine(Path.GetTempPath(), "swlock-test.txt");
            File.WriteAllText(f, "x");
            string err; int n;
            using (var fs = new FileStream(f, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                foreach (PcRow r in PcLock.Find(f, out err, out n)) sb.AppendLine("HELD pid=" + r.Count + " " + r.Name + " [" + r.Kind + "] " + r.Module + " " + r.Path + " self=" + (r.Count == Process.GetCurrentProcess().Id));
                sb.AppendLine("held: err=[" + err + "] files=" + n);
            }
            int c = PcLock.Find(f, out err, out n).Count;
            sb.AppendLine("after close: " + c + " err=[" + err + "]");
            File.Delete(f);
            sb.AppendLine("fixes=" + PcFixes.List().Count);
            return sb.ToString();
        }

        static string PcMoreTest()
        {
            var sb = new StringBuilder();
            var sw = Stopwatch.StartNew();
            foreach (PcRow r in PcDisks.Health()) sb.AppendLine("HEALTH " + r.Severity + " [" + r.Module + "] " + r.Name + " | " + r.Detail + " | " + r.Hint);
            sb.AppendLine("health sec=" + sw.Elapsed.TotalSeconds.ToString("0.0"));
            sw.Reset(); sw.Start();
            int n = 0; foreach (PcRow r in PcUsb.Read()) { if (n++ >= 25) break; sb.AppendLine("USB " + r.Kind + " [" + r.Module + "] " + r.Name + " | " + r.Time + " | " + r.Detail); }
            sb.AppendLine("usb sec=" + sw.Elapsed.TotalSeconds.ToString("0.0"));
            return sb.ToString();
        }

        /// <summary>Чтение журналов Windows: сколько строк в каждом режиме и первые строки.</summary>
        static string PcDiagTest()
        {
            var sb = new StringBuilder();
            var sw = Stopwatch.StartNew();
            PcData d = PcDiag.Load(720);
            sb.AppendLine("sec=" + sw.Elapsed.TotalSeconds.ToString("0.0") + " raw=" + d.Raw + " events=" + d.Events.Count + " crashes=" + d.Crashes.Count + " apps=" + d.Apps.Count + " boot=" + d.Boot.Count + " bootDenied=" + d.BootDenied + " err=[" + d.Error + "]");
            int n = 0;
            foreach (PcRow r in d.Events) { if (n++ >= 12) break; sb.AppendLine("EV L" + r.Level + " " + r.Log + " " + r.Provider + " #" + r.EventId + " x" + r.Count + " " + r.Time + " | " + (r.Message.Length > 90 ? r.Message.Substring(0, 90) : r.Message) + " | hint=" + (r.Hint.Length > 0)); }
            n = 0; foreach (PcRow r in d.Crashes) { if (n++ >= 15) break; sb.AppendLine("CR " + r.Time + " " + r.Kind + " | " + r.Name + " | " + r.Detail); }
            n = 0; foreach (PcRow r in d.Apps) { if (n++ >= 8) break; sb.AppendLine("APP " + r.Name + " crashes=" + r.Count + " hangs=" + r.Hangs + " " + r.Module + " " + r.Code); }
            n = 0; foreach (PcRow r in d.Boot) { if (n++ >= 12) break; sb.AppendLine("BOOT " + r.Time + " " + r.Kind + " | " + r.Name + " | ms=" + r.Ms + " degr=" + r.Degr + " | " + r.Detail); }
            return sb.ToString();
        }

        /// <summary>Проверка скачивания списка IEEE во временный файл (по пути файла результата + .oui), файл удаляется.</summary>
        static string OuiTest(string resultPath)
        {
            string f = resultPath + ".oui";
            string err = NetOui.Download(f);
            string s = "download: [" + err + "] exists=" + File.Exists(f) + "\r\n";
            if (File.Exists(f))
            {
                var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                int n = NetOui.ParseFile(f, d);
                s += "parsed=" + n + " unique=" + d.Count + "\r\n";
                foreach (string k in new string[] { "DCE305", "B4C9B9", "C493BB", "30F6EF", "00FF6E", "000C29", "00000C" })
                { string v; s += k + " => " + (d.TryGetValue(k, out v) ? v : "(нет)") + "\r\n"; }
                try { File.Delete(f); } catch { }
            }
            return s;
        }

        /// <summary>Адаптеры, таблица соседей и диагностика в пределах локальной сети (шлюз): результат в файл.</summary>
        static string NetToolsTest()
        {
            var sb = new StringBuilder();
            NetAdapters.Sample();
            Thread.Sleep(1200);
            foreach (AdapterRow r in NetAdapters.Sample())
                sb.AppendLine("ADAPTER " + r.Name + " [" + r.Kind + "] " + r.Status + " ip=" + r.Ip + " mac=" + r.Mac + " link=" + r.LinkSpeed
                    + " down=" + r.Down.ToString("0") + " up=" + r.Up.ToString("0") + " rx=" + r.Rx + " tx=" + r.Tx);
            foreach (ArpRow a in NetArp.Read())
                sb.AppendLine("ARP v" + a.Family + " " + a.Ip + " " + a.Mac + " if=" + a.IfName + " vendor=[" + a.Vendor + "] " + a.Kind + " " + a.State);
            sb.AppendLine("oui file entries=" + NetOui.FileEntries);
            string gw = NetDiag.Gateway();
            sb.AppendLine("gateway=" + gw);
            System.Net.IPAddress gip;
            if (gw.Length > 0 && System.Net.IPAddress.TryParse(gw, out gip))
            {
                for (int i = 0; i < 3; i++)
                {
                    System.Net.NetworkInformation.IPStatus st; System.Net.IPAddress from;
                    double ms = NetDiag.PingOnce(gip, 1000, 128, out st, out from);
                    sb.AppendLine("ping " + st + " " + ms + " ms from " + from);
                }
                System.Net.NetworkInformation.IPStatus st1; System.Net.IPAddress from1;
                double h1 = NetDiag.PingOnce(gip, 1500, 1, out st1, out from1);
                sb.AppendLine("ttl1 " + st1 + " " + h1 + " from " + from1);
                double pm; sb.AppendLine("port " + gw + ":80 " + NetDiag.PortCheck(gip, 80, 2000, out pm) + " " + pm.ToString("0") + " ms");
            }
            System.Net.IPAddress lo = NetDiag.Resolve("localhost");
            sb.AppendLine("resolve localhost=" + lo);
            return sb.ToString();
        }

        /// <summary>Журнал сети: запись, в это время запускается curl; результат — журнал соединений и DNS и сверка с таблицей сокетов.</summary>
        static string NetLogTest()
        {
            var sb = new StringBuilder();
            string e = NetEtw.Start();
            sb.AppendLine("start: [" + e + "] running=" + NetEtw.Running);
            var seed = new List<string>();
            foreach (NetRow r in NetTable.Read()) seed.Add(r.Path.Length > 0 ? r.Path : r.Name);
            NetLog.Seed(seed);
            Thread.Sleep(1500);
            try
            {
                var psi = new ProcessStartInfo("curl.exe", "-s -o NUL https://example.com/ https://www.wikipedia.org/");
                psi.CreateNoWindow = true; psi.UseShellExecute = false;
                using (Process p = Process.Start(psi)) p.WaitForExit(10000);
            }
            catch (Exception ex) { sb.AppendLine("curl: " + ex.Message); }
            try
            {
                var ns = new ProcessStartInfo("nslookup.exe", "-timeout=2 sysinternals.com 1.1.1.1");
                ns.CreateNoWindow = true; ns.UseShellExecute = false; ns.RedirectStandardOutput = true;
                using (Process p = Process.Start(ns)) { p.StandardOutput.ReadToEnd(); p.WaitForExit(8000); }
            }
            catch (Exception ex) { sb.AppendLine("nslookup: " + ex.Message); }
            Thread.Sleep(2500);
            foreach (FlowRow f in NetLog.FlowSnapshot())
                sb.AppendLine("FLOW " + f.Start.ToString("HH:mm:ss.fff") + " " + f.Name + " pid=" + f.Pid + " " + f.Proto + (f.Family == 6 ? "6" : "") + " "
                    + (f.Inbound ? "<-" : "->") + " " + f.Remote + " local=" + f.Local + " dom=" + f.Domain + " tx=" + f.Tx + " rx=" + f.Rx
                    + " status=" + f.Status + (f.Earlier ? " earlier" : "") + (f.NewProc ? " NEW" : ""));
            foreach (DnsRow d in NetLog.DnsSnapshot())
                sb.AppendLine("DNS " + d.Last.ToString("HH:mm:ss.fff") + " " + d.Name + " pid=" + d.Pid + " " + d.Domain + " " + d.TypeText + " status=" + d.Status
                    + " n=" + d.Count + " -> " + d.Answer);
            sb.AppendLine("--- таблица сокетов (curl и сам SysWidget):");
            foreach (NetRow r in NetTable.Read())
                if (r.Name.StartsWith("curl", StringComparison.OrdinalIgnoreCase) || r.Name.StartsWith("SysWidget", StringComparison.OrdinalIgnoreCase))
                    sb.AppendLine("SOCK " + r.Name + " " + r.Proto + " " + r.Local + " -> " + r.Remote + " " + r.StateText);
            NetEtw.Stop();
            sb.AppendLine("stopped, running=" + NetEtw.Running);
            return sb.ToString();
        }

        /// <summary>
        /// ADB: скачать (если нужно), проверить сумму, запустить сервер на своём порту,
        /// показать версию и список устройств. Без интерфейса — проверка этапа 1.
        /// </summary>
        static string AdbTest(string target)
        {
            var sb = new StringBuilder();
            sb.AppendLine("data=" + AppPaths.DataDir);
            sb.AppendLine("ready=" + AdbBoot.IsReady + " version=" + (AdbBoot.InstalledVersion ?? "-"));

            if (!AdbBoot.IsReady)
            {
                var done = new ManualResetEvent(false);
                bool ok = false;
                string msg = "";
                var sw = Stopwatch.StartNew();
                AdbBoot.Install(
                    delegate(int p, string m) { sb.AppendLine("  [" + p.ToString() + "%] " + m); },
                    delegate(bool o, string m) { ok = o; msg = m; done.Set(); });
                if (!done.WaitOne(300000)) { sb.AppendLine("install: timeout"); return sb.ToString(); }
                sb.AppendLine("install ok=" + ok + " ms=" + sw.ElapsedMilliseconds + " msg=" + msg);
                if (!ok) return sb.ToString();
            }

            int code;
            string ver = AdbClient.Run("version", out code);
            sb.AppendLine("version code=" + code + " out=" + ver.Replace("\r", " ").Replace("\n", " | "));

            string srvOut;
            bool srv = AdbClient.StartServer(out srvOut);
            sb.AppendLine("server=" + srv + " out=[" + srvOut.Replace("\r", " ").Replace("\n", " | ") + "]");

            string err;
            List<AdbDevice> devs = AdbClient.Devices(out err);
            sb.AppendLine("devices=" + devs.Count + (err.Length > 0 ? " err=" + err : ""));
            foreach (AdbDevice d in devs)
                sb.AppendLine("device " + d.Serial + " state=" + d.State + " model=" + d.Model + " product=" + d.Product);

            // необязательный адрес: проверить подключение к телефону/ТВ прямо из командной строки
            if (target != null && target.Trim().Length > 0)
            {
                string addr = AdbClient.Normalize(target.Trim());
                int c2;
                string cout = AdbClient.Connect(addr, 15000, out c2);
                sb.AppendLine("connect " + addr + " code=" + c2 + " out=[" + cout.Replace("\r", " ").Replace("\n", " | ") + "]");
                devs = AdbClient.Devices(out err);
                foreach (AdbDevice d in devs)
                    sb.AppendLine("after connect: " + d.Serial + " state=" + d.State + " model=" + d.Model);

                // если устройство доступно — показать сведения и сводку по приложениям
                foreach (AdbDevice d in devs)
                {
                    if (!d.Online) continue;
                    string aerr, info;
                    var apps = AndroidApps.Load(d.Serial, out aerr, out info);
                    int sys = 0, off = 0, rem = 0;
                    foreach (AndroidPackage p in apps)
                    {
                        if (p.System) sys++;
                        if (!p.Installed) rem++;
                        else if (!p.Enabled) off++;
                    }
                    sb.AppendLine("info=" + info);
                    sb.AppendLine("apps=" + apps.Count + " system=" + sys + " disabled=" + off + " removed=" + rem + " err=" + aerr);
                    sb.AppendLine("launcher=" + AndroidApps.LauncherPackage(d.Serial) + " keyboard=" + AndroidApps.KeyboardPackage(d.Serial));
                    int shown = 0;
                    foreach (AndroidPackage p in apps)
                    {
                        if (shown++ >= 15) break;
                        sb.AppendLine("app " + p.Name + " system=" + p.System + " installed=" + p.Installed + " enabled=" + p.Enabled +
                                      " apk=" + p.ApkBytes + " data=" + p.DataBytes + " cache=" + p.CacheBytes);
                    }
                }
            }
            return sb.ToString();
        }

        /// <summary>Сбор сети по процессам (ETW) в течение 8 секунд; нужны права администратора.</summary>
        static string Etw()
        {            var sb = new StringBuilder();
            string e = NetEtw.Start();
            sb.AppendLine("start: [" + e + "] running=" + NetEtw.Running);
            Thread.Sleep(8000);
            foreach (KeyValuePair<int, long[]> kv in NetEtw.Snapshot())
            {
                string n = "?";
                try { n = Process.GetProcessById(kv.Key).ProcessName; } catch { }
                sb.AppendLine(kv.Key + " " + n + " rx=" + kv.Value[0] + " tx=" + kv.Value[1]);
            }
            NetEtw.Stop();
            sb.AppendLine("stopped, running=" + NetEtw.Running);
            return sb.ToString();
        }
    }
}
