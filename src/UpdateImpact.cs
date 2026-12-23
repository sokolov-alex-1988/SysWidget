// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace SysWidget
{
    /// <summary>Установленное обновление Windows (из журнала WindowsUpdateClient, событие 19).</summary>
    public sealed class WinUpdate
    {
        public DateTime Time;
        public string Title = "";
        public string Id = "";
    }

    /// <summary>
    /// «После обновления Windows»: читает журнал установленных обновлений (событие 19 WindowsUpdateClient),
    /// примечает новые, ставит отметки в «Хронографе» и по команде сравнивает чекпоинт до обновления
    /// с состоянием после: какие службы, автозагрузка, задачи, программы и драйверы появились и какие
    /// сбои случились в следующие 48 часов. Только чтение. Хранит просмотренные в updates-seen.txt.
    /// </summary>
    public static class UpdateImpact
    {
        public const int Days = 30;
        static readonly object Gate = new object();
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static List<WinUpdate> _items = new List<WinUpdate>();        // новые первыми
        static HashSet<string> _seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static bool _loaded, _started;
        static Timer _timer;
        public static volatile bool Busy;
        public static DateTime Checked = DateTime.MinValue;
        public static string Error = "";
        public static volatile int Version;
        public static event Action<string> Notified;

        static string StorePath { get { return AppPaths.File_("updates-seen.txt"); } }
        public static string ReportPath { get { return AppPaths.File_("updateimpact.txt"); } }

        static string KeyOf(DateTime t, string title) { return t.Ticks.ToString(Inv) + "|" + title; }

        static string Clean(string s) { return (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '); }

        /// <summary>
        /// Шумовые обновления, которые Windows ставит по несколько раз в день и которые не меняют
        /// систему: определения Microsoft Defender (KB2267602) и обновления приложений Магазина
        /// (в журнале у них идентификатор вида 9NRZT3Q9R3DL-Microsoft.…). Их не учитываем.
        /// </summary>
        static bool IsNoise(string title)
        {
            if (string.IsNullOrEmpty(title)) return true;
            if (title.Length > 13 && title[12] == '-')
            {
                bool id = true;
                for (int i = 0; i < 12; i++)
                {
                    char c = title[i];
                    if (!((c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z'))) { id = false; break; }
                }
                if (id) return true;
            }
            string l = title.ToLowerInvariant();
            if (l.IndexOf("kb2267602") >= 0) return true;
            if (l.IndexOf("defender antivirus") >= 0) return true;
            if (l.IndexOf("security intelligence") >= 0) return true;
            if (l.IndexOf("defender") >= 0 && l.IndexOf("антивирус") >= 0) return true;
            return false;
        }

        static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                if (!File.Exists(StorePath)) return;
                foreach (string line in File.ReadAllLines(StorePath, Encoding.UTF8))
                {
                    string[] f = line.Split('\t');
                    long ticks;
                    if (f.Length < 2 || !long.TryParse(f[0], NumberStyles.Integer, Inv, out ticks)) continue;
                    if (IsNoise(f[1])) continue;
                    var u = new WinUpdate { Time = new DateTime(ticks), Title = f[1] };
                    _items.Add(u);
                    _seen.Add(KeyOf(u.Time, u.Title));
                }
                _items.Sort(delegate(WinUpdate a, WinUpdate b) { return b.Time.CompareTo(a.Time); });
            }
            catch (Exception ex) { ErrorLog.Write("updates load", ex); }
        }

        static void SaveStore()
        {
            try
            {
                var sb = new StringBuilder();
                foreach (WinUpdate u in _items)
                    sb.Append(u.Time.Ticks.ToString(Inv)).Append('\t').Append(Clean(u.Title)).Append('\n');
                AtomicFile.WriteAllText(StorePath, sb.ToString());
            }
            catch (Exception ex) { ErrorLog.Write("updates save", ex); }
        }

        /// <summary>Запуск фонового чтения: первый раз через 25 секунд после старта, дальше раз в 6 часов.</summary>
        public static void Init()
        {
            if (_started) return;
            _started = true;
            lock (Gate) { EnsureLoaded(); }
            _timer = new Timer(delegate { Refresh(null); }, null, 25000, 6 * 3600 * 1000);
        }

        /// <summary>Просмотренные обновления (новые первыми); без чтения журнала.</summary>
        public static List<WinUpdate> Items()
        {
            lock (Gate) { EnsureLoaded(); return new List<WinUpdate>(_items); }
        }

        public static bool HasStore
        {
            get { try { return File.Exists(StorePath); } catch { return false; } }
        }

        static string P(EventRecord e, int i)
        {
            try
            {
                if (e.Properties == null || i >= e.Properties.Count) return "";
                object v = e.Properties[i].Value;
                return v == null ? "" : Convert.ToString(v).Trim();
            }
            catch { return ""; }
        }

        static bool IsGuid(string s)
        {
            Guid g;
            return Guid.TryParse(s, out g);
        }

        static string TitleOf(EventRecord e)
        {
            string t = P(e, 0);
            if (t.Length > 0 && !IsGuid(t)) return t;
            try
            {
                string d = e.FormatDescription() ?? "";
                int k = d.IndexOf("update:", StringComparison.OrdinalIgnoreCase);
                if (k < 0) k = d.IndexOf("обновление:", StringComparison.OrdinalIgnoreCase);
                if (k >= 0)
                {
                    string rest = d.Substring(k + (d[k] == 'u' || d[k] == 'U' ? 7 : 11)).Trim();
                    int nl = rest.IndexOfAny(new char[] { '\r', '\n' });
                    if (nl > 0) rest = rest.Substring(0, nl);
                    if (rest.Length > 0) return rest.Trim();
                }
            }
            catch { }
            return t.Length > 0 ? t : Lang.S("Обновление Windows", "Windows update");
        }

        static List<WinUpdate> ReadEvents()
        {
            var list = new List<WinUpdate>();
            long ms = (long)Days * 24 * 3600 * 1000;
            string q = "*[System[(Provider[@Name='Microsoft-Windows-WindowsUpdateClient'] and EventID=19) and TimeCreated[timediff(@SystemTime) <= " + ms + "]]]";
            var query = new EventLogQuery("System", PathType.LogName, q);
            using (var r = new EventLogReader(query))
            {
                EventRecord e;
                while ((e = r.ReadEvent()) != null)
                {
                    using (e)
                    {
                        try
                        {
                            var u = new WinUpdate { Time = e.TimeCreated ?? DateTime.MinValue, Title = Clean(TitleOf(e)), Id = e.RecordId.HasValue ? e.RecordId.Value.ToString(Inv) : "" };
                            if (u.Time > DateTime.MinValue && u.Title.Length > 0 && !IsNoise(u.Title)) list.Add(u);
                        }
                        catch (Exception ex) { ErrorLog.Write("updates item", ex); }
                    }
                }
            }
            list.Sort(delegate(WinUpdate a, WinUpdate b) { return b.Time.CompareTo(a.Time); });
            return list;
        }

        static void DoRefresh()
        {
            bool hadStore = HasStore;
            List<WinUpdate> found = null;
            string err = "";
            try { found = ReadEvents(); }
            catch (UnauthorizedAccessException) { err = Lang.S("нет доступа к журналу «Система»", "no access to the System log"); }
            catch (EventLogNotFoundException) { err = ""; }
            catch (Exception ex) { ErrorLog.Write("updates read", ex); err = ex.Message; }

            List<WinUpdate> fresh = new List<WinUpdate>();
            lock (Gate)
            {
                EnsureLoaded();
                if (found != null)
                {
                    foreach (WinUpdate u in found)
                    {
                        string key = KeyOf(u.Time, u.Title);
                        if (_seen.Contains(key)) continue;
                        if (hadStore)
                        {
                            fresh.Add(u);
                            AlertLog.Add(1, Lang.S("Установлено обновление Windows: ", "Windows update installed: ") + u.Title + " — «Действия → Точки и откат → Изменения системы → После обновления»");
                        }
                        _seen.Add(key);
                        _items.Add(u);
                    }
                    _items.Sort(delegate(WinUpdate a, WinUpdate b) { return b.Time.CompareTo(a.Time); });
                    // старые записи храним не дольше 60 дней, чтобы файл не рос
                    DateTime cut = DateTime.Now.AddDays(-60);
                    for (int i = _items.Count - 1; i >= 0; i--) if (_items[i].Time < cut) _items.RemoveAt(i);
                    SaveStore();
                }
                Error = err;
                if (found != null) Checked = DateTime.Now;
                Version++;
            }
            if (fresh.Count > 0)
            {
                WinUpdate u = fresh[0];
                string msg = fresh.Count == 1
                    ? Lang.S("Установлено обновление Windows: ", "Windows update installed: ") + u.Title + Lang.S(" — что изменилось: «Действия → Точки и откат → Изменения системы → После обновления»", " — what changed: Actions → Checkpoints & undo → System changes → After update")
                    : Lang.S("Установлено обновлений Windows: ", "Windows updates installed: ") + fresh.Count + Lang.S(" (последнее — ", " (latest: ") + u.Title + Lang.S(") — «Действия → Точки и откат → Изменения системы»", ") — Actions → Checkpoints & undo → System changes");
                Action<string> h = Notified;
                if (h != null) { try { h(msg); } catch { } }
                try { CheckpointStore.Take(Lang.S("После обновления Windows", "After Windows update"), true); } catch { }
            }
        }

        public static void Refresh(Action done)
        {
            if (Busy) { if (done != null) { try { done(); } catch { } } return; }
            Busy = true;
            Thread t = new Thread((ThreadStart)delegate
            {
                try { DoRefresh(); }
                catch (Exception ex) { ErrorLog.Write("updates refresh", ex); }
                finally { Busy = false; }
                if (done != null) { try { done(); } catch { } }
            });
            t.IsBackground = true;
            t.Priority = ThreadPriority.BelowNormal;
            t.Start();
        }

        /// <summary>То же, но синхронно — вызывать из фонового потока (кнопка «После обновления»).</summary>
        public static void RefreshSync()
        {
            if (Busy) return;
            Busy = true;
            try { DoRefresh(); }
            catch (Exception ex) { ErrorLog.Write("updates refresh sync", ex); }
            finally { Busy = false; }
        }

        // ------------------------------------------------------------ разбор

        static string ShowVal(CpDiff d)
        {
            if (d.Change == 1) return d.After;
            if (d.Change == 2) return d.Before;
            return d.Before + " → " + d.After;
        }

        static string ChangeMark(int c)
        {
            return c == 1 ? "+ " : c == 2 ? "− " : "~ ";
        }

        static void AddLines(StringBuilder sb, List<CpDiff> diffs, string type, int max)
        {
            int n = 0, total = 0;
            foreach (CpDiff d in diffs) if (d.Type == type) total++;
            if (total == 0) return;
            sb.AppendLine("  " + CheckpointStore.TypeTitle(type) + ": " + total);
            foreach (CpDiff d in diffs)
            {
                if (d.Type != type) continue;
                sb.AppendLine("    " + ChangeMark(d.Change) + d.Name + (ShowVal(d).Length > 0 ? "  (" + ShowVal(d) + ")" : ""));
                n++;
                if (n >= max) { if (total > max) sb.AppendLine(Lang.S("    …и ещё ", "    …and ") + (total - max)); break; }
            }
        }

        static string AnalyzeOne(WinUpdate u, DateTime now)
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== " + u.Title + " ===");
            sb.AppendLine(Lang.S("Установлено: ", "Installed: ") + u.Time.ToString("dd.MM.yyyy HH:mm", CultureInfo.CurrentCulture));

            List<CheckpointInfo> cps = CheckpointStore.All();
            CheckpointInfo before = null, after = null;
            foreach (CheckpointInfo c in cps)
            {
                if (c.Time <= u.Time && before == null) before = c;
                if (c.Time > u.Time && after == null) after = c;
            }
            List<CpDiff> diffs = null;
            string basis = "";
            if (before != null)
            {
                if (after != null)
                {
                    diffs = CheckpointStore.Diff(CheckpointStore.Load(before), CheckpointStore.Load(after));
                    basis = Lang.S("сравнение: точка ", "comparison: checkpoint ") + before.Time.ToString("dd.MM HH:mm", CultureInfo.CurrentCulture)
                        + " (до) и " + after.Time.ToString("dd.MM HH:mm", CultureInfo.CurrentCulture) + " (после)";
                }
                else
                {
                    diffs = CheckpointStore.DiffWithNow(before);
                    basis = Lang.S("сравнение: точка ", "comparison: checkpoint ") + before.Time.ToString("dd.MM HH:mm", CultureInfo.CurrentCulture) + Lang.S(" (до) и текущее состояние", " (before) and the current state");
                }
            }
            else
                basis = Lang.S("точки до обновления нет (виджет не работал или обновление было давно) — сравнить состояние нельзя", "no checkpoint before the update (the widget was not running or the update is old) — the state cannot be compared");
            sb.AppendLine("  " + basis);

            int changed = 0;
            if (diffs != null)
            {
                foreach (CpDiff d in diffs) if (d.Type != "prog") changed++;
                if (diffs.Count == 0)
                    sb.AppendLine(Lang.S("  Изменений в службах, автозагрузке, задачах, программах и плане питания нет.", "  No changes in services, startup, tasks, programs or the power plan."));
                else
                {
                    AddLines(sb, diffs, "svc", 12);
                    AddLines(sb, diffs, "auto", 8);
                    AddLines(sb, diffs, "task", 8);
                    AddLines(sb, diffs, "power", 2);
                    AddLines(sb, diffs, "prog", 10);
                    AddLines(sb, diffs, "rule", 4);
                    AddLines(sb, diffs, "quarantine", 4);
                }
            }

            // наблюдение за изменениями: драйверы, брандмауэр и прочее за время установки и сутки после
            int swN = 0;
            try
            {
                DateTime swFrom = u.Time.AddHours(-6), swTo = u.Time.AddHours(48);
                var swLines = new List<string>();
                foreach (SysChange c in SystemWatch.Events())
                {
                    if (c.Time < swFrom || c.Time > swTo) continue;
                    swLines.Add("    " + c.Time.ToString("dd.MM HH:mm", CultureInfo.CurrentCulture) + "  [" + c.Kind + "] " + c.Name + (c.Detail.Length > 0 ? " — " + c.Detail : ""));
                }
                swN = swLines.Count;
                if (swN > 0)
                {
                    sb.AppendLine(Lang.S("  Наблюдение за изменениями заметило: ", "Change monitor noticed: ") + swN);
                    int lim = Math.Min(8, swLines.Count);
                    for (int i = 0; i < lim; i++) sb.AppendLine(swLines[i]);
                    if (swN > lim) sb.AppendLine(Lang.S("    …и ещё ", "    …and ") + (swN - lim));
                }
            }
            catch { }

            // сбои и аварии в течение 48 часов после обновления
            int failN = 0;
            try
            {
                if (WinEvents.Checked == DateTime.MinValue && !WinEvents.Busy) WinEvents.Run(null);
                DateTime evTo = u.Time.AddHours(48);
                var byCat = new int[5];
                var evLines = new List<string>();
                foreach (WinEvent ev in WinEvents.Items)
                {
                    if (ev.Time < u.Time || ev.Time > evTo) continue;
                    if (ev.Cat >= 0 && ev.Cat < byCat.Length) byCat[ev.Cat]++;
                    failN++;
                    if (evLines.Count < 5) evLines.Add("    " + ev.Time.ToString("dd.MM HH:mm", CultureInfo.CurrentCulture) + "  " + ev.Title + (ev.Detail.Length > 0 ? " — " + ev.Detail : ""));
                }
                if (failN == 0 && WinEvents.Checked != DateTime.MinValue)
                    sb.AppendLine(Lang.S("  Сбоев, синих экранов и ошибок диска за 48 часов после обновления не зафиксировано.", "  No crashes, blue screens or disk errors in the 48 hours after the update."));
                else if (failN > 0)
                {
                    sb.AppendLine(Lang.S("  Сбоев за 48 часов после: ", "Failures in the 48 hours after: ") + failN
                        + " (" + Lang.S("падений ", "crashes ") + byCat[WinEvents.CatApp] + ", " + Lang.S("перезагрузок/BSOD ", "reboots/BSOD ") + byCat[WinEvents.CatReboot]
                        + ", " + Lang.S("диск ", "disk ") + byCat[WinEvents.CatDisk] + ", " + Lang.S("службы ", "services ") + byCat[WinEvents.CatService]
                        + ", " + Lang.S("железо ", "hardware ") + byCat[WinEvents.CatHardware] + ")");
                    foreach (string l in evLines) sb.AppendLine(l);
                }
            }
            catch { }

            sb.AppendLine(Lang.S("  Итог: ", "  Summary: ") + (before == null
                ? Lang.S("точки до обновления нет — сравнить состояние нельзя", "no checkpoint before the update — the state cannot be compared")
                : changed > 0
                    ? Lang.S("изменилось записей: ", "changed entries: ") + changed
                    : Lang.S("заметных изменений в службах, автозагрузке, задачах и программах нет", "no notable changes in services, startup, tasks or programs"))
                + (swN > 0 ? Lang.S("; наблюдение за изменениями заметило: ", "; change monitor noticed: ") + swN : "")
                + (failN > 0 ? Lang.S("; сбоев после: ", "; failures after: ") + failN : ""));
            sb.AppendLine();
            return sb.ToString();
        }

        /// <summary>Отчёт по последним обновлениям за days дней (не больше maxUpdates штук).</summary>
        public static string AnalyzeRecent(int days, int maxUpdates)
        {
            DateTime now = DateTime.Now;
            List<WinUpdate> items = Items();
            var pick = new List<WinUpdate>();
            foreach (WinUpdate u in items)
            {
                if (u.Time < now.AddDays(-days)) continue;
                pick.Add(u);
                if (pick.Count >= Math.Max(1, maxUpdates)) break;
            }
            var sb = new StringBuilder();
            sb.AppendLine(Lang.S("SysWidget — что изменилось после обновления Windows", "SysWidget — what changed after Windows updates"));
            sb.AppendLine(Lang.S("Составлен: ", "Built: ") + now.ToString("dd.MM.yyyy HH:mm", CultureInfo.CurrentCulture));
            sb.AppendLine();
            if (pick.Count == 0)
            {
                sb.AppendLine(Lang.S("За последние ", "In the last ") + days + Lang.S(" дн. установленных обновлений Windows в журнале не найдено.", " days no installed Windows updates were found in the log."));
                return sb.ToString();
            }
            if (pick.Count > 1)
            {
                sb.AppendLine(Lang.S("Последние обновления:", "Recent updates:"));
                foreach (WinUpdate u in pick)
                    sb.AppendLine("  " + u.Time.ToString("dd.MM.yyyy HH:mm", CultureInfo.CurrentCulture) + "  " + u.Title);
                sb.AppendLine();
            }
            foreach (WinUpdate u in pick) sb.Append(AnalyzeOne(u, now));
            sb.AppendLine(Lang.S("Подсказка: определения Microsoft Defender и обновления приложений Магазина не учитываются; обновления, меняющие только файлы, службы и автозагрузку не трогают — пустой список ещё не значит, что ничего не изменилось. «Правила» и «Зависания» продолжают наблюдение.", "Note: Microsoft Defender definitions and Store app updates are not included; updates that only replace files do not touch services or startup — an empty list does not mean nothing changed. Rules and the change monitor keep watching."));
            try { AtomicFile.WriteAllText(ReportPath, sb.ToString()); } catch (Exception ex) { ErrorLog.Write("update impact save", ex); }
            return sb.ToString();
        }
    }
}
