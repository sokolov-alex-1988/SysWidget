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
    /// Еженедельный дайджест здоровья: короткая сводка за 7 дней из уже собранных журналов —
    /// инциденты нагрузки, тревоги, сбои Windows, средняя нагрузка, место на дисках и SMART,
    /// автозагрузка. Показывается раз в неделю после запуска (плашка или уведомление) и
    /// сохраняется в digest.txt; вручную — из командной палитры Ctrl+K.
    /// </summary>
    public static class Digest
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly CultureInfo Cur = CultureInfo.CurrentCulture;
        public static DateTime LastShown = DateTime.MinValue;
        static bool _loaded;

        static string StatePath { get { return AppPaths.File_("digest.json"); } }
        public static string ReportPath { get { return AppPaths.File_("digest.txt"); } }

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
            catch (Exception ex) { ErrorLog.Write("digest load", ex); }
        }

        static void SaveState()
        {
            try { AtomicFile.WriteAllText(StatePath, "{\"Last\":" + LastShown.Ticks.ToString(Inv) + "}"); }
            catch (Exception ex) { ErrorLog.Write("digest state", ex); }
        }

        /// <summary>Собрать дайджест, сохранить в digest.txt и вернуть его текст.</summary>
        public static string BuildAndSave()
        {
            string text = Build();
            try { AtomicFile.WriteAllText(ReportPath, text); } catch (Exception ex) { ErrorLog.Write("digest save", ex); }
            return text;
        }

        /// <summary>Показать дайджест, если прошло 7 дней с прошлого раза; notify получает короткую строку для плашки.</summary>
        public static bool ShowIfDue(Action<string> notify)
        {
            Load();
            DateTime now = DateTime.Now;
            if (LastShown != DateTime.MinValue && (now - LastShown).TotalDays < 7) return false;
            string text = BuildAndSave();
            LastShown = now;
            SaveState();
            string first = "";
            foreach (string line in text.Split('\n'))
            {
                string s = line.Trim();
                if (s.Length == 0 || s.StartsWith("SysWidget", StringComparison.Ordinal)) continue;
                first = s.TrimStart('•', ' ');
                break;
            }
            if (notify != null)
                notify(Lang.S("Дайджест здоровья за неделю готов: ", "Weekly health digest is ready: ") + first + Lang.S("  (полный текст — digest.txt в папке данных)", "  (full text: digest.txt in the data folder)"));
            return true;
        }

        static double Gb(double bytes) { return bytes / 1073741824.0; }

        public static string Build()
        {
            DateTime now = DateTime.Now;
            DateTime from = now.AddDays(-7);
            var sb = new StringBuilder();
            sb.AppendLine(Lang.S("SysWidget — дайджест здоровья за 7 дней", "SysWidget — health digest for 7 days"));
            sb.AppendLine(Lang.S("Составлен: ", "Built: ") + now.ToString("dd.MM.yyyy HH:mm", Cur) + Lang.S(" · период: ", " · period: ") + from.ToString("dd.MM", Cur) + " — " + now.ToString("dd.MM", Cur));
            sb.AppendLine();

            // 1. нагрузка и инциденты
            sb.AppendLine(Lang.S("НАГРУЗКА И ИНЦИДЕНТЫ", "LOAD AND INCIDENTS"));
            List<Incident> incs = IncidentAnalyzer.Recent(250);
            int incN = 0, incSev = 0; double incSec = 0;
            var culprits = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (Incident inc in incs)
            {
                if (inc.Start < from) continue;
                incN++;
                if (inc.Severity >= 2) incSev++;
                double sec = inc.Active ? (now - inc.Start).TotalSeconds : (inc.End - inc.Start).TotalSeconds;
                if (sec > 0) incSec += sec;
                if (!string.IsNullOrEmpty(inc.Culprit))
                {
                    string first = inc.Culprit;
                    int cut = first.IndexOfAny(new[] { ' ', ',', '(', '—' });
                    if (cut > 0) first = first.Substring(0, cut);
                    int c; culprits.TryGetValue(first, out c); culprits[first] = c + 1;
                }
            }
            string topCulprit = "";
            int topCulpritN = 0;
            foreach (KeyValuePair<string, int> kv in culprits) if (kv.Value > topCulpritN) { topCulpritN = kv.Value; topCulprit = kv.Key; }
            if (incN == 0)
                sb.AppendLine(Lang.S("• Подтверждённых инцидентов нагрузки не было.", "• No confirmed load incidents."));
            else
                sb.AppendLine(Lang.S("• Инцидентов: " + incN + " (серьёзных " + incSev + "), суммарно " + Math.Round(incSec / 60.0) + " мин.",
                                    "• Incidents: " + incN + " (severe " + incSev + "), " + Math.Round(incSec / 60.0) + " min in total.")
                    + (topCulprit.Length > 0 ? Lang.S(" Чаще всего в них был виноват ", " Most frequent culprit: ") + topCulprit + " (" + topCulpritN + ")." : ""));

            List<AlertEntry> alerts = AlertLog.Recent(100);
            int alN = 0;
            foreach (AlertEntry a in alerts) if (a.Time >= from) alN++;
            sb.AppendLine(alN == 0
                ? Lang.S("• Тревог в журнале за неделю нет.", "• No alerts in the log this week.")
                : Lang.S("• Тревог в журнале: " + alN + ".", "• Alerts in the log: " + alN + "."));

            List<HourRec> days = LoadArchive.Days();
            double cpuSum = 0, ramSum = 0, cpuMax = 0; int nSum = 0, dayN = 0;
            foreach (HourRec h in days)
            {
                if (h.Start < from) continue;
                dayN++;
                cpuSum += h.Avg[0] * h.N; ramSum += h.Avg[1] * h.N; nSum += h.N;
                if (h.Max[0] > cpuMax) cpuMax = h.Max[0];
            }
            if (nSum > 0)
                sb.AppendLine(Lang.S("• Средняя загрузка ЦП " + (cpuSum / nSum).ToString("0.#", Cur) + "% (пик " + cpuMax.ToString("0", Cur) + "%), ОЗУ " + (ramSum / nSum).ToString("0.#", Cur) + "%.",
                                    "• Average CPU " + (cpuSum / nSum).ToString("0.#", Cur) + "% (peak " + cpuMax.ToString("0", Cur) + "%), RAM " + (ramSum / nSum).ToString("0.#", Cur) + "%."));
            else
                sb.AppendLine(Lang.S("• Истории нагрузки за неделю пока мало.", "• Little load history for the week yet."));
            sb.AppendLine();

            // 2. сбои Windows
            sb.AppendLine(Lang.S("СБОИ И СОБЫТИЯ WINDOWS", "WINDOWS CRASHES AND EVENTS"));
            List<WinEvent> evs = WinEvents.Items;
            if (WinEvents.Checked == DateTime.MinValue)
            {
                try { WinEvents.Run(null); } catch { }
                sb.AppendLine(Lang.S("• События Windows ещё не проверялись — запущена фоновая проверка.", "• Windows events have not been checked yet — a background check has started."));
            }
            else
            {
                int[] cnt = new int[5];
                foreach (WinEvent ev in evs)
                {
                    if (ev.Time < from) continue;
                    if (ev.Cat >= 0 && ev.Cat < cnt.Length) cnt[ev.Cat]++;
                }
                int total = cnt[0] + cnt[1] + cnt[2] + cnt[3] + cnt[4];
                if (total == 0)
                    sb.AppendLine(Lang.S("• Сбоев, синих экранов и ошибок диска не зафиксировано.", "• No crashes, blue screens or disk errors recorded."));
                else
                    sb.AppendLine(Lang.S("• Падений программ: " + cnt[WinEvents.CatApp] + ", перезагрузок/BSOD: " + cnt[WinEvents.CatReboot]
                        + ", ошибок диска: " + cnt[WinEvents.CatDisk] + ", аварий служб: " + cnt[WinEvents.CatService] + ", аппаратных: " + cnt[WinEvents.CatHardware] + ".",
                        "• App crashes: " + cnt[WinEvents.CatApp] + ", reboots/BSOD: " + cnt[WinEvents.CatReboot]
                        + ", disk errors: " + cnt[WinEvents.CatDisk] + ", service failures: " + cnt[WinEvents.CatService] + ", hardware: " + cnt[WinEvents.CatHardware] + "."));
            }
            sb.AppendLine();

            // 3. диски
            sb.AppendLine(Lang.S("ДИСКИ", "DISKS"));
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
            Hardware hw = Hardware.Current;
            if (hw != null && hw.AllDisks != null)
            {
                foreach (DiskInfo di in hw.AllDisks)
                {
                    if (di.Index < 0) continue;
                    DiskReliability rel = null;
                    try { rel = AdminHelper.GetDisk(di.Index); } catch { }
                    string spec = (di.Maker.Length > 0 ? di.Maker + " " : "") + (di.Model ?? "");
                    if (rel != null && (rel.WearPct >= 0 || rel.TempC >= 0))
                    {
                        string s = "• " + spec.Trim() + ": ";
                        if (rel.WearPct >= 0) s += Lang.S("износ ", "wear ") + rel.WearPct + "%";
                        if (rel.TempC >= 0) s += (rel.WearPct >= 0 ? ", " : "") + rel.TempC + " °C";
                        sb.AppendLine(s + ".");
                    }
                }
            }
            sb.AppendLine();

            // 4. автозагрузка
            sb.AppendLine(Lang.S("АВТОЗАГРУЗКА", "STARTUP"));
            List<StartupItem> autos = Autostart.Items;
            if (autos == null || autos.Count == 0)
                sb.AppendLine(Lang.S("• Список автозагрузки ещё не собирался.", "• The startup list has not been collected yet."));
            else
            {
                int on = 0, off = 0;
                foreach (StartupItem it in autos) { if (it.Enabled) on++; else off++; }
                sb.AppendLine(Lang.S("• Записей: " + autos.Count + " (включено " + on + ", отключено " + off + ").",
                                    "• Entries: " + autos.Count + " (enabled " + on + ", disabled " + off + ")."));
            }

            return sb.ToString();
        }
    }
}
