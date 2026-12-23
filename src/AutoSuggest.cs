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
    /// <summary>Предложение создать правило «Правил» из повторяющихся действий пользователя.</summary>
    public sealed class RuleSuggestion
    {
        public string Key = "";       // вид|объект — им же помечается «скрыть»
        public string Kind = "";      // kill, suspend, close_conn, fw_block, svc_stop, auto_off
        public string Target = "";    // аргумент действия для правила
        public string Display = "";   // как показать человеку
        public int Count;
        public DateTime First, Last;
    }

    /// <summary>
    /// «Правила предлагают сами»: смотрит журнал действий за 14 дней. Если одно и то же
    /// действие (завершить процесс, приостановить, закрыть соединения, заблокировать в брандмауэре,
    /// остановить службу, отключить автозагрузку) пользователь сделал вручную три раза и больше —
    /// предлагает правило «когда ПК простаивает 10 мин → сделать это же». Одно нажатие — правило готово.
    /// Скрытые предложения хранятся в autosuggest.txt.
    /// </summary>
    public static class AutoSuggest
    {
        public const int Days = 14;
        public const int MinCount = 3;
        static readonly object Gate = new object();
        static HashSet<string> _hidden;
        static volatile int _ver;

        static string HiddenPath { get { return AppPaths.File_("autosuggest.txt"); } }

        static void EnsureHidden()
        {
            if (_hidden != null) return;
            _hidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(HiddenPath)) return;
                foreach (string line in File.ReadAllLines(HiddenPath, Encoding.UTF8))
                    if (line.Trim().Length > 0) _hidden.Add(line.Trim());
            }
            catch (Exception ex) { ErrorLog.Write("autosuggest hidden", ex); }
        }

        public static void Dismiss(string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            lock (Gate)
            {
                EnsureHidden();
                _hidden.Add(key);
                try
                {
                    var sb = new StringBuilder();
                    foreach (string k in _hidden) sb.Append(k).Append('\n');
                    AtomicFile.WriteAllText(HiddenPath, sb.ToString());
                }
                catch (Exception ex) { ErrorLog.Write("autosuggest save", ex); }
                _ver++;
            }
        }

        static string Bare(string n)
        {
            n = (n ?? "").Trim();
            if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 4);
            return n.ToLowerInvariant();
        }

        static bool KnownKind(string k)
        {
            return k == "kill" || k == "suspend" || k == "close_conn" || k == "fw_block" || k == "svc_stop" || k == "auto_off";
        }

        static string DisplayOf(string kind, string target)
        {
            if (kind == "fw_block")
            {
                try { return Path.GetFileName(target); } catch { return target; }
            }
            if (kind == "auto_off")
            {
                int p = target.LastIndexOf('|');
                if (p >= 0 && p + 1 < target.Length) return target.Substring(p + 1);
                return target;
            }
            return target;
        }

        static string ArgOf(string kind, string target)
        {
            if (kind == "kill" || kind == "suspend" || kind == "close_conn") return Bare(target);
            return target;
        }

        public static AutoRule BuildRule(RuleSuggestion s)
        {
            var r = new AutoRule();
            r.Id = Guid.NewGuid().ToString("N");
            r.Enabled = true;
            r.Action = s.Kind;
            r.ActionArg = ArgOf(s.Kind, s.Target);
            if (s.Kind == "kill" || s.Kind == "suspend" || s.Kind == "fw_block")
            {
                // процесс появляется — сразу же делаем с ним то, что пользователь делал вручную
                string proc = s.Kind == "fw_block" ? Path.GetFileNameWithoutExtension(s.Target) : s.Target;
                r.Cond = "proc_start";
                r.CondArg = proc;
                r.Sec = 0;
                r.Cooldown = 60;
                r.MaxDay = 10;
            }
            else
            {
                r.Cond = "idle";
                r.CondArg = "10";
                r.Sec = 0;
                r.Cooldown = 1800;
                r.MaxDay = (s.Kind == "svc_stop" || s.Kind == "auto_off") ? 1 : 3;
            }
            return r;
        }

        /// <summary>Описание предлагаемого правила (как оно появится в списке).</summary>
        public static string RuleText(RuleSuggestion s)
        {
            return AutoPilotStore.Describe(BuildRule(s));
        }

        public static string CountText(RuleSuggestion s)
        {
            int n = s.Count;
            string ru = (n % 10 == 1 && n % 100 != 11) ? "раз" : ((n % 10 >= 2 && n % 10 <= 4 && (n % 100 < 10 || n % 100 >= 20)) ? "раза" : "раз");
            return Lang.S("вы делали это вручную " + n + " " + ru + " за 14 дн.", "you did this manually " + n + " time(s) in 14 days");
        }

        static bool Covered(RuleSuggestion s, List<AutoRule> rules)
        {
            if (rules == null) return false;
            foreach (AutoRule r in rules)
            {
                if (r == null || !string.Equals(r.Action, s.Kind, StringComparison.OrdinalIgnoreCase)) continue;
                string a = ArgOf(s.Kind, r.ActionArg);
                string b = ArgOf(s.Kind, s.Target);
                if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>Все повторяющиеся действия из журнала за 14 дней (без учёта скрытых и готовых правил).</summary>
        public static List<RuleSuggestion> FromLog(List<ActionEntry> all)
        {
            var list = new List<RuleSuggestion>();
            DateTime from = DateTime.Now.AddDays(-Days);
            var map = new Dictionary<string, RuleSuggestion>(StringComparer.OrdinalIgnoreCase);
            if (all != null)
                foreach (ActionEntry e in all)       // новые первыми
                {
                    if (e.Kind != 0 || string.IsNullOrEmpty(e.Key)) continue;
                    if (e.Time < from) break;
                    string key = e.Key;
                    int bar = key.IndexOf('|');
                    if (bar <= 0 || bar + 1 >= key.Length) continue;
                    string kind = key.Substring(0, bar);
                    string target = key.Substring(bar + 1);
                    if (!KnownKind(kind) || target.Trim().Length == 0) continue;
                    if (kind == "kill" || kind == "suspend" || kind == "close_conn") target = Bare(target);
                    string id = kind + "|" + target;
                    RuleSuggestion s;
                    if (!map.TryGetValue(id, out s))
                    {
                        s = new RuleSuggestion
                        {
                            Key = id, Kind = kind, Target = target, Display = DisplayOf(kind, target),
                            Count = 0, First = e.Time, Last = e.Time
                        };
                        map[id] = s;
                    }
                    s.Count++;
                    if (e.Time < s.First) s.First = e.Time;
                    if (e.Time > s.Last) s.Last = e.Time;
                }
            foreach (RuleSuggestion s in map.Values) if (s.Count >= MinCount) list.Add(s);
            list.Sort(delegate(RuleSuggestion a, RuleSuggestion b)
            {
                int c = b.Count.CompareTo(a.Count);
                return c != 0 ? c : b.Last.CompareTo(a.Last);
            });
            return list;
        }

        /// <summary>Актуальные предложения (не скрытые и ещё не реализованные правилом).</summary>
        public static List<RuleSuggestion> Current()
        {
            var res = new List<RuleSuggestion>();
            List<RuleSuggestion> all = FromLog(ActionLog.All());
            List<AutoRule> rules = AutoPilotStore.Rules();
            lock (Gate) { EnsureHidden(); }
            foreach (RuleSuggestion s in all)
            {
                lock (Gate) { if (_hidden.Contains(s.Key)) continue; }
                if (Covered(s, rules)) continue;
                res.Add(s);
            }
            return res;
        }
    }
}
