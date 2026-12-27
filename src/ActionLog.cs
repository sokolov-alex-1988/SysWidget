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
    /// <summary>Одна запись журнала действий.</summary>
    public sealed class ActionEntry
    {
        public DateTime Time;
        public int Kind;        // 0 — действие пользователя, 1 — карантин
        public string Text = "";
        public string Key = ""; // машиночитаемый ключ действия (kill|chrome, svc_stop|WSearch…); пусто — нет
    }

    /// <summary>
    /// Журнал действий: что пользователь сделал в окне (завершил процесс, остановил службу, отключил автозагрузку)
    /// и что завершил карантин. Хранится в actionlog.txt, последние 300 записей: «тики, вид, текст[ , ключ]» через табуляцию.
    /// </summary>
    public static class ActionLog
    {
        const int Max = 300;
        static readonly object Gate = new object();
        static List<ActionEntry> _items;        // старые первыми
        public static volatile int Version;

        static string FilePath { get { return AppPaths.File_("actionlog.txt"); } }

        static void EnsureLoaded()
        {
            if (_items != null) return;
            _items = new List<ActionEntry>();
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    string[] f = line.Split('\t');
                    long ticks; int kind;
                    if (f.Length < 3 || !long.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks)) continue;
                    if (!int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out kind)) kind = 0;
                    _items.Add(new ActionEntry { Time = new DateTime(ticks), Kind = kind, Text = f[2], Key = f.Length > 3 ? f[3] : "" });
                }
            }
            catch (Exception ex) { ErrorLog.Write("action log load", ex); }
        }

        static void Save()
        {
            var sb = new StringBuilder();
            foreach (ActionEntry e in _items)
            {
                sb.Append(e.Time.Ticks.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(e.Kind.ToString(CultureInfo.InvariantCulture)).Append('\t')
                  .Append(e.Text);
                if (!string.IsNullOrEmpty(e.Key)) sb.Append('\t').Append(e.Key);
                sb.Append('\n');
            }
            AtomicFile.WriteAllText(FilePath, sb.ToString());
        }

        public static void Add(int kind, string text)
        {
            Add(kind, text, "");
        }

        /// <summary>Запись с машиночитаемым ключом (например, «kill|chrome»): по нему «Правила» предлагают правило.</summary>
        public static void Add(int kind, string text, string key)
        {
            try
            {
                lock (Gate)
                {
                    EnsureLoaded();
                    text = (text ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
                    key = (key ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
                    _items.Add(new ActionEntry { Time = DateTime.Now, Kind = kind, Text = text, Key = key });
                    while (_items.Count > Max) _items.RemoveAt(0);
                    Save();
                    Version++;
                }
            }
            catch (Exception ex) { ErrorLog.Write("action log add", ex); }
        }

        /// <summary>Последняя запись или null (без копирования списка).</summary>
        public static ActionEntry Latest()
        {
            lock (Gate)
            {
                EnsureLoaded();
                return _items.Count == 0 ? null : _items[_items.Count - 1];
            }
        }

        /// <summary>Все записи, новые первыми.</summary>
        public static List<ActionEntry> All()
        {
            lock (Gate)
            {
                EnsureLoaded();
                var l = new List<ActionEntry>(_items);
                l.Reverse();
                return l;
            }
        }

        public static void Clear()
        {
            try
            {
                lock (Gate)
                {
                    EnsureLoaded();
                    _items.Clear();
                    Save();
                    Version++;
                }
            }
            catch (Exception ex) { ErrorLog.Write("action log clear", ex); }
        }
    }
}
