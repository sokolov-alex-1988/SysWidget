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
    /// Запоминает ширину столбцов таблиц, которые пользователь растянул вручную (columns.txt: «ключ, табуляция, ширины через ;»).
    /// Ключ — названия столбцов таблицы: набор столбцов режима узнаётся при каждом открытии, и подогнанная ширина возвращается.
    /// Пока столбцы не трогали, последний «гибкий» столбец занимает остаток ширины; после ручной подгонки столбцы независимы.
    /// </summary>
    public static class ColumnStore
    {
        static readonly object Gate = new object();
        static Dictionary<string, double[]> _map;

        static string FilePath { get { return AppPaths.File_("columns.txt"); } }

        public static string KeyOf(IEnumerable<string> titles)
        {
            return string.Join("|", new List<string>(titles).ToArray());
        }

        static void Ensure()
        {
            if (_map != null) return;
            _map = new Dictionary<string, double[]>();
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (string line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    int tab = line.IndexOf('\t');
                    if (tab <= 0) continue;
                    string[] parts = line.Substring(tab + 1).Split(';');
                    var w = new double[parts.Length];
                    bool ok = true;
                    for (int i = 0; i < parts.Length && ok; i++)
                        ok = double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out w[i]) && w[i] > 0;
                    if (ok) _map[line.Substring(0, tab)] = w;
                }
            }
            catch (Exception ex) { ErrorLog.Write("column widths load", ex); }
        }

        /// <summary>Сохранённые ширины таблицы или null.</summary>
        public static double[] Get(string key)
        {
            lock (Gate)
            {
                Ensure();
                double[] w;
                return _map.TryGetValue(key, out w) ? (double[])w.Clone() : null;
            }
        }

        public static void Set(string key, double[] widths)
        {
            lock (Gate) { Ensure(); _map[key] = (double[])widths.Clone(); Save(); }
        }

        public static void Remove(string key)
        {
            lock (Gate) { Ensure(); if (_map.Remove(key)) Save(); }
        }

        static void Save()
        {
            try
            {
                var sb = new StringBuilder();
                foreach (KeyValuePair<string, double[]> kv in _map)
                {
                    sb.Append(kv.Key).Append('\t');
                    for (int i = 0; i < kv.Value.Length; i++)
                    {
                        if (i > 0) sb.Append(';');
                        sb.Append(Math.Round(kv.Value[i]).ToString(CultureInfo.InvariantCulture));
                    }
                    sb.Append('\n');
                }
                AtomicFile.WriteAllText(FilePath, sb.ToString());
            }
            catch (Exception ex) { ErrorLog.Write("column widths save", ex); }
        }
    }
}
