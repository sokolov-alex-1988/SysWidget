// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace SysWidget
{
    /// <summary>
    /// «Сводка за сутки»: короткий утренний отчёт по уже собранным данным за последние 24 часа —
    /// инциденты нагрузки и виновники, тревоги, пики метрик и топ процессов из «Хронографа»,
    /// сбои Windows, изменения системы, действия пользователя, место на дисках, обновления Windows
    /// и просроченные пункты регламента. Показывается один раз в день (после 05:00) уведомлением,
    /// полный текст сохраняется в dailybrief.txt и открывается из «Действия → Обслуживание».
    /// </summary>
    public static class DailyBrief
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly CultureInfo Cur = CultureInfo.CurrentCulture;
        public static DateTime LastShown = DateTime.MinValue;
        static bool _loaded;

        static string StatePath { get { return AppPaths.File_("dailybrief.json"); } }
        public static string ReportPath { get { return AppPaths.File_("dailybrief.txt"); } }

        public static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                if (!File.Exists(StatePath)) return;
                string t = File.ReadAllText(StatePath);
                int k = t.IndexOf("\"Last\":");
                if (k < 0) return;
                int e = k + 7;
                while (e < t.Length && (char.IsDigit(t[e]) || t[e] == '-')) e++;
                long ticks;
                if (long.TryParse(t.Substring(k + 7, e - k - 7), NumberStyles.Integer, Inv, out ticks) && ticks > 0)
                    LastShown = new DateTime(ticks);
            }
            catch (Exception ex) { ErrorLog.Write("dailybrief load", ex); }
        }

        static void SaveState()
        {
            try { AtomicFile.WriteAllText(StatePath, "{\"Last\":" + LastShown.Ticks.ToString(Inv) + "}"); }
            catch (Exception ex) { ErrorLog.Write("dailybrief state", ex); }
        }

        public static string BuildAndSave()
        {
            string text = Build();
            try { AtomicFile.WriteAllText(ReportPath, text); } catch (Exception ex) { ErrorLog.Write("dailybrief save", ex); }
            return text;
        }

        /// <summary>Показать сводку, если сегодня её ещё не показывали (и уже 05:00 или позже).</summary>
        public static bool ShowIfDue(Action<string> notify)
        {
            Load();
            DateTime now = DateTime.Now;
            if (now.Hour < 5) return false;
            if (LastShown != DateTime.MinValue && LastShown.Date == now.Date) return false;
            string text = BuildAndSave();
            LastShown = now;
            SaveState();
            string head = "";
            foreach (string line in text.Split('\n'))
            {
                string s = line.Trim();
                if (s.StartsWith(Lang.S("Главное: ", "Key points: "), StringComparison.Ordinal))
                {
                    head = s.Substring(Lang.S("Главное: ", "Key points: ").Length);
                    break;
                }
            }
            if (head.Length == 0) head = Lang.S("отчёт готов", "the report is ready");
            if (notify != null)
                notify(Lang.S("Сводка за сутки: ", "Daily brief: ") + head + Lang.S("  (полный текст — «Действия → Обслуживание → Сводка за сутки»)", "  (full text: Actions → Maintenance → Daily brief)"));
            return true;
        }

        static double Gb(double bytes) { return bytes / 1073741824.0; }

        public static string Build()
        {
            DateTime now = DateTime.Now;
            DateTime from = now.AddHours(-24);
            var sb = new StringBuilder();
            sb.AppendLine(Lang.S("SysWidget — сводка за сутки", "SysWidget — daily brief"));
            sb.AppendLine(Lang.S("Составлена: ", "Built: ") + now.ToString("dd.MM.yyyy HH:mm", Cur) + Lang.S(" · период: ", " · period: ") + from.ToString("dd.MM HH:mm", Cur) + " — " + now.ToString("dd.MM HH:mm", Cur));
            sb.AppendLine();

            // 1. главное за сутки — считается заранее для строки «Главное»
            int incN = 0, incSev = 0, alertN = 0, changeN = 0, failN = 0, updateN = 0;
            double incMin = 0;
            string topInc = ""; int topIncN = 0;
            var culprits = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            try
            {
                IncidentAnalyzer.Load();
                foreach (Incident inc in IncidentAnalyzer.Recent(250))
                {
                    if (inc.Start < from) continue;
                    incN++;
                    if (inc.Severity >= 2) incSev++;
                    double sec = inc.Active ? (now - inc.Start).TotalSeconds : (inc.End - inc.Start).TotalSeconds;
                    if (sec > 0) incMin += sec / 60.0;
                    if (!string.IsNullOrEmpty(inc.Culprit))
                    {
                        string first = inc.Culprit;
                        int cut = first.IndexOfAny(new char[] { ' ', ',', '(', '—' });
                        if (cut > 0) first = first.Substring(0, cut);
                        int c; culprits.TryGetValue(first, out c); culprits[first] = c + 1;
                    }
                }
                foreach (KeyValuePair<string, int> kv in culprits) if (kv.Value > topIncN) { topIncN = kv.Value; topInc = kv.Key; }
            }
            catch { }
            try { foreach (AlertEntry a in AlertLog.Recent(100)) if (a.Time >= from) alertN++; } catch { }
            try
            {
                foreach (SysChange c in SystemWatch.Events()) if (c.Time >= from) changeN++;
                updateN = 0;
                foreach (WinUpdate u in UpdateImpact.Items()) if (u.Time >= from) updateN++;
            }
            catch { }
            try { foreach (WinEvent ev in WinEvents.Items) if (ev.Time >= from) failN++; } catch { }

            List<MaintTask> due = new List<MaintTask>();
            try { due = MaintenanceStore.Due(); } catch { }

            sb.AppendLine(Lang.S("Главное: ", "Key points: ")
                + Lang.S("инцидентов ", "incidents ") + incN + Lang.S(" (серьёзных ", " (severe ") + incSev + "), "
                + Lang.S("тревог ", "alerts ") + alertN + ", "
                + Lang.S("сбоев Windows ", "Windows failures ") + failN + ", "
                + Lang.S("изменений системы ", "system changes ") + changeN
                + (due.Count > 0 ? Lang.S(", пора выполнить пунктов регламента: ", ", due maintenance tasks: ") + due.Count : "")
                + ".");
            sb.AppendLine();

            // 2. нагрузка и инциденты
            sb.AppendLine(Lang.S("НАГРУЗКА И ИНЦИДЕНТЫ", "LOAD AND INCIDENTS"));
            if (incN == 0)
                sb.AppendLine(Lang.S("• Подтверждённых инцидентов нагрузки не было.", "• No confirmed load incidents."));
            else
                sb.AppendLine(Lang.S("• Инцидентов: " + incN + " (серьёзных " + incSev + "), суммарно " + Math.Round(incMin) + " мин.",
                    "• Incidents: " + incN + " (severe " + incSev + "), " + Math.Round(incMin) + " min in total.")
                    + (topInc.Length > 0 ? Lang.S(" Чаще всего виноват: ", " Most frequent culprit: ") + topInc + " (" + topIncN + ")." : ""));

            // метрики из Хронографа
            try
            {
                List<ChronoMinute> mins = ChronoArchive.Minutes();
                int n = 0; double cpuSum = 0, cpuMax = 0, ramMax = 0, diskMax = 0, gpuMax = 0;
                var cpuTop = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                var ramTop = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                foreach (ChronoMinute cm in mins)
                {
                    if (cm.Start < from) continue;
                    n++;
                    cpuSum += cm.CpuAvg;
                    if (cm.CpuMax > cpuMax) cpuMax = cm.CpuMax;
                    if (cm.RamMax > ramMax) ramMax = cm.RamMax;
                    if (cm.DiskMax > diskMax) diskMax = cm.DiskMax;
                    if (cm.GpuMax > gpuMax) gpuMax = cm.GpuMax;
                    if (cm.Top == null) continue;
                    foreach (ChronoProc p in cm.Top)
                    {
                        double v;
                        if (cpuTop.TryGetValue(p.Name, out v)) { if (p.Cpu > v) cpuTop[p.Name] = p.Cpu; } else cpuTop[p.Name] = p.Cpu;
                        if (ramTop.TryGetValue(p.Name, out v)) { if (p.RamMb > v) ramTop[p.Name] = p.RamMb; } else ramTop[p.Name] = p.RamMb;
                    }
                }
                if (n > 0)
                {
                    sb.AppendLine(Lang.S("• Средняя загрузка ЦП " + (cpuSum / n).ToString("0.#", Cur) + "% (пик " + cpuMax.ToString("0", Cur) + "%), ОЗУ до " + ramMax.ToString("0", Cur)
                        + "%, диск до " + diskMax.ToString("0", Cur) + "%" + (gpuMax > 0 ? ", ГП до " + gpuMax.ToString("0", Cur) + "%" : "") + ".",
                        "• Average CPU " + (cpuSum / n).ToString("0.#", Cur) + "% (peak " + cpuMax.ToString("0", Cur) + "%), RAM up to " + ramMax.ToString("0", Cur)
                        + "%, disk up to " + diskMax.ToString("0", Cur) + "%" + (gpuMax > 0 ? ", GPU up to " + gpuMax.ToString("0", Cur) + "%" : "") + "."));
                    string ct = TopNames(cpuTop, 3, "%");
                    string rt = TopNames(ramTop, 3, Lang.S(" МБ", " MB"));
                    if (ct.Length > 0) sb.AppendLine(Lang.S("• По ЦП: ", "• By CPU: ") + ct);
                    if (rt.Length > 0) sb.AppendLine(Lang.S("• По памяти: ", "• By RAM: ") + rt);
                }
                else
                    sb.AppendLine(Lang.S("• Поминутной истории нагрузки за сутки пока нет.", "• No per-minute load history for the day yet."));
            }
            catch (Exception ex) { ErrorLog.Write("dailybrief chrono", ex); }

            if (alertN == 0)
                sb.AppendLine(Lang.S("• Тревог в журнале за сутки нет.", "• No alerts in the log for the day."));
            else
            {
                sb.AppendLine(Lang.S("• Тревог в журнале: " + alertN + ".", "• Alerts in the log: " + alertN + "."));
                int k = 0;
                foreach (AlertEntry a in AlertLog.Recent(100))
                {
                    if (a.Time < from) break;
                    sb.AppendLine("    " + a.Time.ToString("HH:mm", Cur) + "  " + a.Text);
                    if (++k >= 3) break;
                }
            }
            sb.AppendLine();

            // 3. сбои Windows
            sb.AppendLine(Lang.S("СОБЫТИЯ WINDOWS", "WINDOWS EVENTS"));
            try
            {
                if (WinEvents.Checked == DateTime.MinValue)
                    sb.AppendLine(Lang.S("• События Windows ещё не проверялись.", "• Windows events have not been checked yet."));
                else
                {
                    var cnt = new int[5];
                    foreach (WinEvent ev in WinEvents.Items)
                    {
                        if (ev.Time < from) continue;
                        if (ev.Cat >= 0 && ev.Cat < cnt.Length) cnt[ev.Cat]++;
                    }
                    if (failN == 0) sb.AppendLine(Lang.S("• Сбоев, синих экранов и ошибок диска не было.", "• No crashes, blue screens or disk errors."));
                    else
                        sb.AppendLine(Lang.S("• Падений программ: " + cnt[WinEvents.CatApp] + ", перезагрузок/BSOD: " + cnt[WinEvents.CatReboot]
                            + ", ошибок диска: " + cnt[WinEvents.CatDisk] + ", аварий служб: " + cnt[WinEvents.CatService] + ", аппаратных: " + cnt[WinEvents.CatHardware] + ".",
                            "• App crashes: " + cnt[WinEvents.CatApp] + ", reboots/BSOD: " + cnt[WinEvents.CatReboot]
                            + ", disk errors: " + cnt[WinEvents.CatDisk] + ", service failures: " + cnt[WinEvents.CatService] + ", hardware: " + cnt[WinEvents.CatHardware] + "."));
                }
            }
            catch { }
            sb.AppendLine();

            // 4. изменения системы и действия
            sb.AppendLine(Lang.S("ИЗМЕНЕНИЯ И ДЕЙСТВИЯ", "CHANGES AND ACTIONS"));
            if (changeN == 0)
                sb.AppendLine(Lang.S("• Наблюдение за изменениями новых записей за сутки не заметило.", "• The change monitor noticed nothing new for the day."));
            else
            {
                sb.AppendLine(Lang.S("• Наблюдение за изменениями заметило: " + changeN + ".", "• Change monitor noticed: " + changeN + "."));
                int k = 0;
                foreach (SysChange c in SystemWatch.Events())
                {
                    if (c.Time < from) continue;
                    sb.AppendLine("    " + c.Time.ToString("HH:mm", Cur) + "  [" + c.Kind + "] " + c.Name);
                    if (++k >= 3) break;
                }
            }
            try
            {
                int actN = 0; int shown = 0;
                foreach (ActionEntry e in ActionLog.All())
                {
                    if (e.Time < from) break;
                    if (e.Kind != 0) continue;
                    actN++;
                }
                if (actN > 0)
                {
                    sb.AppendLine(Lang.S("• Ваших действий в журнале: " + actN + ".", "• Your actions in the log: " + actN + "."));
                    foreach (ActionEntry e in ActionLog.All())
                    {
                        if (e.Time < from) break;
                        if (e.Kind != 0) continue;
                        sb.AppendLine("    " + e.Time.ToString("HH:mm", Cur) + "  " + e.Text);
                        if (++shown >= 3) break;
                    }
                }
            }
            catch { }
            if (updateN > 0)
            {
                sb.AppendLine(Lang.S("• Установленных обновлений Windows: " + updateN + ".", "• Windows updates installed: " + updateN + "."));
                int k = 0;
                foreach (WinUpdate u in UpdateImpact.Items())
                {
                    if (u.Time < from) continue;
                    sb.AppendLine("    " + u.Time.ToString("HH:mm", Cur) + "  " + u.Title);
                    if (++k >= 3) break;
                }
            }
            sb.AppendLine();

            // 5. диски
            sb.AppendLine(Lang.S("ДИСКИ", "DISKS"));
            try
            {
                List<DiskForecast> fc = DiskHistory.Forecasts();
                if (fc.Count == 0) sb.AppendLine(Lang.S("• Данных о свободном месте пока нет.", "• No free space data yet."));
                foreach (DiskForecast d in fc)
                {
                    string line = "• " + d.Drive.TrimEnd('\\') + ": " + Lang.S("свободно ", "free ") + Gb(d.Free).ToString("0.0", Cur) + Lang.S(" ГБ из ", " GB of ") + Gb(d.Total).ToString("0.0", Cur) + Lang.S(" ГБ", " GB");
                    if (!double.IsNaN(d.DaysLeft) && !double.IsInfinity(d.DaysLeft) && d.SlopePerDay < 0)
                        line += Lang.S(", места хватит примерно на " + Math.Round(d.DaysLeft) + " дн.", ", space for about " + Math.Round(d.DaysLeft) + " days");
                    else if (!double.IsNaN(d.SlopePerDay) && d.SlopePerDay >= 0 && d.SpanDays >= 1)
                        line += Lang.S(", место не убывает", ", space is not shrinking");
                    sb.AppendLine(line + ".");
                }
            }
            catch { }
            sb.AppendLine();

            // 6. что сделать сегодня
            sb.AppendLine(Lang.S("ЧТО СДЕЛАТЬ СЕГОДНЯ", "TO DO TODAY"));
            if (due.Count == 0)
                sb.AppendLine(Lang.S("• Просроченных пунктов регламента обслуживания нет — всё под контролем.", "• No overdue maintenance tasks — everything is under control."));
            else
                foreach (MaintTask t in due)
                    sb.AppendLine("• " + MaintenanceStore.Title(t.Id) + " — " + MaintenanceStore.Desc(t.Id));
            sb.AppendLine();
            sb.AppendLine(Lang.S("Полный отчёт открывается в «Действия → Обслуживание → Сводка за сутки».", "Open the full report in Actions → Maintenance → Daily brief."));
            return sb.ToString();
        }

        static string TopNames(Dictionary<string, double> map, int n, string unit)
        {
            var list = new List<KeyValuePair<string, double>>(map);
            list.Sort(delegate(KeyValuePair<string, double> a, KeyValuePair<string, double> b) { return b.Value.CompareTo(a.Value); });
            var sb = new StringBuilder();
            for (int i = 0; i < list.Count && i < n; i++)
            {
                if (list[i].Value <= 0) break;
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(list[i].Key).Append(" ").Append(list[i].Value.ToString("0.#", Cur)).Append(unit);
            }
            return sb.ToString();
        }
    }
}
