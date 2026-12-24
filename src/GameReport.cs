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
    /// «Отчёт после игры»: пока на весь экран открыта игра (не браузер, видео или презентация),
    /// запоминается время; после выхода строится сводка по поминутной истории («Хронограф»):
    /// средние и пиковые ЦП/ГП, память, диск, частота ЦП, топ фоновых программ и инциденты.
    /// Никакого оверлея поверх игры — отчёт появляется после выхода.
    /// </summary>
    public static class GameSessionTracker
    {
        static bool _active, _ignored;
        static DateTime _start;
        static string _game = "";
        const int MinSeconds = 120;

        static readonly string[] NonGames =
        {
            "chrome", "msedge", "firefox", "opera", "opera_gx", "brave", "vivaldi", "yandex", "browser", "iexplore",
            "thorium", "waterfox", "vivaldi.exe", "syswidget",
            "vlc", "mpv", "wmplayer", "potplayermini64", "potplayermini", "mpc-hc64", "mpc-be64", "kmplayer",
            "video.ui", "microsoft.media.player", "movies&tv", "zune",
            "powerpnt", "acrord32", "acrobat", "sumatrapdf"
        };

        public static bool IsNonGame(string proc)
        {
            string n = GameBoost.NormName(proc);
            if (n.Length == 0) return true;
            foreach (string x in NonGames) if (string.Equals(n, GameBoost.NormName(x), StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>Имя процесса игры, за которой сейчас идёт наблюдение (пусто — не идёт).</summary>
        public static string CurrentGame { get { return _active && !_ignored ? _game : ""; } }

        /// <summary>Вызывается каждый замер: fullscreen — сейчас полноэкранное приложение. Возвращает текст для плашки, когда отчёт готов.</summary>
        public static string Tick(bool fullscreen)
        {
            if (fullscreen)
            {
                if (!_active)
                {
                    _active = true;
                    _start = DateTime.Now;
                    _game = GameBoost.ForegroundProcessName();
                    _ignored = IsNonGame(_game);
                }
                else if (_ignored)
                {
                    string fg = GameBoost.ForegroundProcessName();
                    if (!IsNonGame(fg))
                    {
                        _game = fg;
                        _ignored = false;
                        _start = DateTime.Now;
                    }
                }
                return null;
            }
            if (!_active) return null;
            _active = false;
            DateTime end = DateTime.Now;
            if (_ignored) return null;
            _ignored = false;
            if ((end - _start).TotalSeconds < MinSeconds) return null;
            if (!GameSettings.ReportEnabled) return null;
            string report, summary;
            GameReportBuilder.Build(_start, end, _game, out report, out summary);
            if (report.Length == 0) return null;
            GameReportBuilder.Save(report);
            return summary;
        }
    }

    /// <summary>Сборка и сохранение текста «Отчёта после игры».</summary>
    public static class GameReportBuilder
    {
        sealed class BgStat
        {
            public string Name = "";
            public double SumCpu, MaxRam, SumIo;
            public double AvgCpu;      // среднее за всю игру: минуты, когда процесса не было в топе, считаются нулём
        }

        public static string ReportPath { get { return AppPaths.File_("gamereport.txt"); } }

        public static bool HasReport
        {
            get { try { return File.Exists(ReportPath) && new FileInfo(ReportPath).Length > 0; } catch { return false; } }
        }

        public static string LoadLast()
        {
            try { return File.Exists(ReportPath) ? File.ReadAllText(ReportPath, Encoding.UTF8) : ""; }
            catch (Exception ex) { ErrorLog.Write("game report load", ex); return ""; }
        }

        public static void Save(string text)
        {
            try { AtomicFile.WriteAllText(ReportPath, text); }
            catch (Exception ex) { ErrorLog.Write("game report save", ex); }
        }

        static string F(double v, string fmt, CultureInfo ci) { return v.ToString(fmt, ci); }

        public static void Build(DateTime start, DateTime end, string game, out string report, out string summary)
        {
            report = ""; summary = "";
            CultureInfo ci = CultureInfo.CurrentCulture;
            string gameName = (game ?? "").Trim();
            if (gameName.Length == 0) gameName = Lang.S("игра", "game");
            double minutes = Math.Max(1, (end - start).TotalMinutes);
            DateTime s0 = new DateTime(start.Year, start.Month, start.Day, start.Hour, start.Minute, 0, start.Kind);
            DateTime e0 = new DateTime(end.Year, end.Month, end.Day, end.Hour, end.Minute, 0, end.Kind);

            List<ChronoMinute> all = ChronoArchive.Minutes();
            var mins = new List<ChronoMinute>();
            foreach (ChronoMinute cm in all)
                if (cm.Start >= s0 && cm.Start <= e0) mins.Add(cm);

            int n = mins.Count;
            double cpuAvg = 0, cpuMax = 0, gpuAvg = 0, gpuMax = 0, ramMax = 0, diskAvg = 0, diskMax = 0, netAvg = 0;
            var mhz = new List<double>();
            int lowMhzMinutes = 0;
            var bg = new Dictionary<string, BgStat>(StringComparer.OrdinalIgnoreCase);
            string ng = GameBoost.NormName(gameName);
            double nominal = 0;
            try { Hardware hw = Hardware.Current; if (hw != null && hw.CpuMaxMHz > 0) nominal = hw.CpuMaxMHz; } catch { }

            foreach (ChronoMinute cm in mins)
            {
                cpuAvg += cm.CpuAvg; if (cm.CpuMax > cpuMax) cpuMax = cm.CpuMax;
                gpuAvg += cm.GpuAvg; if (cm.GpuMax > gpuMax) gpuMax = cm.GpuMax;
                if (cm.RamMax > ramMax) ramMax = cm.RamMax;
                diskAvg += cm.DiskAvg; if (cm.DiskMax > diskMax) diskMax = cm.DiskMax;
                netAvg += cm.NetAvg;
                if (cm.Mhz > 0)
                {
                    mhz.Add(cm.Mhz);
                    if (nominal > 0 && cm.CpuAvg >= 25 && cm.Mhz < nominal * 0.85) lowMhzMinutes++;
                }
                if (cm.Top == null) continue;
                foreach (ChronoProc p in cm.Top)
                {
                    if (p == null || string.IsNullOrEmpty(p.Name)) continue;
                    string norm = GameBoost.NormName(p.Name);
                    if (norm == ng || norm.Length == 0) continue;
                    if (!ProcessPanel.CanClose(p.Name) || SecurityProcs.IsProtected(p.Name)) continue;
                    BgStat st;
                    if (!bg.TryGetValue(norm, out st)) { st = new BgStat { Name = p.Name }; bg[norm] = st; }
                    st.SumCpu += p.Cpu;
                    if (p.RamMb > st.MaxRam) st.MaxRam = p.RamMb;
                    st.SumIo += p.IoMBs;
                }
            }
            if (n > 0) { cpuAvg /= n; gpuAvg /= n; diskAvg /= n; netAvg /= n; }
            var bgList = new List<BgStat>(bg.Values);
            foreach (BgStat st in bgList) st.AvgCpu = n > 0 ? st.SumCpu / n : 0;
            bgList.Sort(delegate(BgStat a, BgStat b)
            {
                int c = b.AvgCpu.CompareTo(a.AvgCpu);
                return c != 0 ? c : b.MaxRam.CompareTo(a.MaxRam);
            });

            var verdicts = new List<string>();
            BgStat topBg = bgList.Count > 0 ? bgList[0] : null;
            if (topBg != null && (topBg.AvgCpu >= 2.0 || topBg.MaxRam >= 250))
            {
                string v = Lang.S("Во время игры заметнее всего мешал ", "The most noticeable background program during the game was ")
                    + topBg.Name + ": " + Lang.S("в среднем ", "avg ") + F(topBg.AvgCpu, "0.0", ci) + Lang.S("% ЦП, до ", "% CPU, up to ")
                    + F(topBg.MaxRam, "0", ci) + Lang.S(" МБ ОЗУ.", " MB RAM.");
                if (bgList.Count > 1 && (bgList[1].AvgCpu >= 2.0 || bgList[1].MaxRam >= 250))
                    v += " " + Lang.S("Ещё: ", "Also: ") + bgList[1].Name + " (" + F(bgList[1].AvgCpu, "0.0", ci) + Lang.S("% ЦП, ", "% CPU, ") + F(bgList[1].MaxRam, "0", ci) + Lang.S(" МБ).", " MB).");
                verdicts.Add(v);
            }
            else verdicts.Add(Lang.S("Заметных фоновых программ во время игры не было.", "No noticeable background programs were running during the game."));

            double minMhz = 0, avgMhz = 0;
            if (mhz.Count > 0)
            {
                minMhz = mhz[0]; avgMhz = 0;
                foreach (double x in mhz) { if (x < minMhz) minMhz = x; avgMhz += x; }
                avgMhz /= mhz.Count;
                if (nominal > 0)
                {
                    if (lowMhzMinutes > 0 || (cpuAvg >= 45 && avgMhz < nominal * 0.85))
                        verdicts.Add(Lang.S("Частота процессора опускалась до ", "The CPU frequency dropped to ") + F(minMhz / 1000.0, "0.00", ci)
                            + Lang.S(" ГГц при номинале ", " GHz (nominal ") + F(nominal / 1000.0, "0.0", ci)
                            + Lang.S(" ГГц — возможен перегрев или энергосбережение.", " GHz) — possible overheating or power saving."));
                    else
                        verdicts.Add(Lang.S("Частота процессора держалась ровно (в среднем ", "The CPU frequency stayed stable (avg ") + F(avgMhz / 1000.0, "0.00", ci) + Lang.S(" ГГц).", " GHz)."));
                }
            }
            if (ramMax >= 90) verdicts.Add(Lang.S("Памяти почти не хватало: занято до ", "RAM was almost full: up to ") + F(ramMax, "0", ci) + "%.");
            else if (ramMax >= 80) verdicts.Add(Lang.S("Память была загружена сильно: до ", "RAM load was high: up to ") + F(ramMax, "0", ci) + "%.");
            if (gpuAvg >= 95) verdicts.Add(Lang.S("Видеокарта работала почти на пределе (в среднем ", "The GPU was almost maxed out (avg ") + F(gpuAvg, "0", ci) + Lang.S("%) — упор в ГП.", "%) — GPU-bound."));
            else if (gpuAvg > 0 && gpuAvg < 60 && cpuAvg >= 75) verdicts.Add(Lang.S("Процессор был загружен сильно (в среднем ", "The CPU was heavily loaded (avg ") + F(cpuAvg, "0", ci) + Lang.S("%) при недогруженной видеокарте — упор в ЦП.", "%) while the GPU was underused — CPU-bound."));

            int incCount = 0;
            try
            {
                foreach (Incident inc in IncidentAnalyzer.Recent(50))
                {
                    if (inc.End < start || inc.Start > end) continue;
                    incCount++;
                }
            }
            catch { }
            if (incCount > 0) verdicts.Add(Lang.S("Инцидентов нагрузки во время игры: ", "Load incidents during the game: ") + incCount + ".");
            else verdicts.Add(Lang.S("Инцидентов нагрузки во время игры не зафиксировано.", "No load incidents were recorded during the game."));

            var sb = new StringBuilder();
            sb.AppendLine(Lang.S("SysWidget — отчёт после игры", "SysWidget — post-game report"));
            sb.AppendLine(Lang.S("Игра: ", "Game: ") + gameName);
            sb.AppendLine(Lang.S("Сессия: ", "Session: ") + start.ToString("dd.MM.yyyy HH:mm", ci) + " – " + end.ToString("HH:mm", ci)
                + " (" + F(minutes, "0", ci) + Lang.S(" мин, ", " min, ") + (n > 0 ? Lang.S("минут с данными: ", "minutes with data: ") + n : Lang.S("данных нет", "no data")) + ")");
            sb.AppendLine();
            sb.AppendLine(Lang.S("ВЕРДИКТ", "VERDICT"));
            foreach (string v in verdicts) sb.AppendLine("• " + v);
            sb.AppendLine();
            sb.AppendLine(Lang.S("НАГРУЗКА", "LOAD"));
            sb.AppendLine("• " + Lang.S("ЦП: среднее ", "CPU: avg ") + F(cpuAvg, "0", ci) + "%, " + Lang.S("пик ", "peak ") + F(cpuMax, "0", ci) + "%.");
            if (gpuAvg > 0 || gpuMax > 0)
                sb.AppendLine("• " + Lang.S("ГП: среднее ", "GPU: avg ") + F(gpuAvg, "0", ci) + "%, " + Lang.S("пик ", "peak ") + F(gpuMax, "0", ci) + "%.");
            else sb.AppendLine("• " + Lang.S("ГП: данных нет.", "GPU: no data."));
            sb.AppendLine("• " + Lang.S("ОЗУ: занято до ", "RAM: up to ") + F(ramMax, "0", ci) + "%.");
            sb.AppendLine("• " + Lang.S("Диск: среднее ", "Disk: avg ") + F(diskAvg, "0", ci) + "%, " + Lang.S("пик ", "peak ") + F(diskMax, "0", ci) + "% · "
                + Lang.S("сеть: ", "net: ") + F(netAvg, "0.0", ci) + Lang.S(" МБ/с.", " MB/s."));
            if (mhz.Count > 0)
                sb.AppendLine("• " + Lang.S("Частота ЦП: средняя ", "CPU frequency: avg ") + F(avgMhz / 1000.0, "0.00", ci)
                    + Lang.S(" ГГц, минимум ", " GHz, min ") + F(minMhz / 1000.0, "0.00", ci) + Lang.S(" ГГц", " GHz")
                    + (nominal > 0 ? Lang.S(" (номинал ", " (nominal ") + F(nominal / 1000.0, "0.0", ci) + Lang.S(" ГГц).", " GHz).") : "."));
            sb.AppendLine();
            sb.AppendLine(Lang.S("ФОНОВЫЕ ПРОГРАММЫ, КОТОРЫЕ МЕШАЛИ", "BACKGROUND PROGRAMS THAT GOT IN THE WAY"));
            int shown = 0;
            foreach (BgStat st in bgList)
            {
                if (shown >= 5) break;
                if (st.AvgCpu < 0.5 && st.MaxRam < 50) continue;
                sb.AppendLine("• " + st.Name + " — " + Lang.S("в среднем ", "avg ") + F(st.AvgCpu, "0.0", ci) + Lang.S("% ЦП, до ", "% CPU, up to ")
                    + F(st.MaxRam, "0", ci) + Lang.S(" МБ ОЗУ.", " MB RAM."));
                shown++;
            }
            if (shown == 0) sb.AppendLine(Lang.S("• нет заметных фоновых программ.", "• no noticeable background programs."));

            report = sb.ToString();
            string firstVerdict = verdicts.Count > 0 ? verdicts[0] : "";
            summary = Lang.S("Отчёт после игры готов: ", "Post-game report ready: ") + gameName + " · " + F(minutes, "0", ci) + Lang.S(" мин · ", " min · ")
                + firstVerdict + Lang.S("  («Действия → Игры → Отчёт после игры»)", "  (Actions → Games → Post-game report)");
        }
    }
}
