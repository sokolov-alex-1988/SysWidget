// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.IO;

namespace SysWidget
{
    /// <summary>Программа, которой виджет закрыл выход в сеть правилами брандмауэра Windows.</summary>
    public sealed class FwBlockRow
    {
        public string Name = "", Program = "", Created = "", Key = "";
        public bool In, Out, Enabled = true;
    }

    /// <summary>
    /// «Заблокировать программу в сети»: два правила брандмауэра Windows (входящие и исходящие) для выбранного exe.
    /// Правила создаются и удаляются через штатный COM-интерфейс брандмауэра (нужен режим администратора), у них общее имя
    /// «SysWidget block: …», поэтому виджет управляет только своими правилами и чужих не трогает.
    /// </summary>
    public static class FwBlock
    {
        const string Prefix = "SysWidget block: ";

        static dynamic Policy() { return Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2")); }

        static string RuleName(string path)
        {
            uint h = 2166136261;
            foreach (char c in path.ToLowerInvariant()) { h ^= c; h *= 16777619; }
            return Prefix + Path.GetFileName(path) + " [" + h.ToString("x8") + "]";
        }

        public static string Normalize(string path)
        {
            try { return string.IsNullOrEmpty(path) ? "" : Path.GetFullPath(path); }
            catch { return path ?? ""; }
        }

        /// <summary>Правила, созданные виджетом (одна строка на программу).</summary>
        public static List<FwBlockRow> List()
        {
            var map = new Dictionary<string, FwBlockRow>();
            var order = new List<FwBlockRow>();
            try
            {
                dynamic pol = Policy();
                foreach (dynamic r in (System.Collections.IEnumerable)pol.Rules)
                {
                    string name = "";
                    try { name = (string)r.Name ?? ""; } catch { continue; }
                    if (!name.StartsWith(Prefix, StringComparison.Ordinal)) continue;
                    FwBlockRow row;
                    if (!map.TryGetValue(name, out row))
                    {
                        row = new FwBlockRow();
                        row.Name = name;
                        row.Key = name;
                        try { row.Program = (string)r.ApplicationName ?? ""; } catch { }
                        try { row.Created = (string)r.Description ?? ""; } catch { }
                        map[name] = row;
                        order.Add(row);
                    }
                    int dir = 0;
                    try { dir = (int)r.Direction; } catch { }
                    if (dir == 1) row.In = true; else if (dir == 2) row.Out = true;
                    try { if (!(bool)r.Enabled) row.Enabled = false; } catch { }
                }
            }
            catch (Exception ex) { ErrorLog.Write("fwlist", ex); }
            order.Sort(delegate(FwBlockRow a, FwBlockRow b) { return string.Compare(a.Program, b.Program, StringComparison.CurrentCultureIgnoreCase); });
            return order;
        }

        /// <summary>Создаёт правила; null — готово, иначе текст ошибки.</summary>
        public static string Block(string path)
        {
            path = Normalize(path);
            if (path.Length == 0 || !File.Exists(path)) return Lang.S("Не найден файл программы.", "The program file was not found.");
            try
            {
                dynamic pol = Policy();
                string name = RuleName(path);
                foreach (dynamic r in (System.Collections.IEnumerable)pol.Rules)
                {
                    string n = "";
                    try { n = (string)r.Name ?? ""; } catch { continue; }
                    if (n == name) return null;      // уже заблокирована
                }
                string desc = Lang.S("Создано SysWidget ", "Created by SysWidget ") + DateTime.Now.ToString("dd.MM.yyyy HH:mm");
                for (int dir = 1; dir <= 2; dir++)
                {
                    dynamic rule = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule"));
                    rule.Name = name;
                    rule.Description = desc;
                    rule.ApplicationName = path;
                    rule.Action = 0;                  // NET_FW_ACTION_BLOCK
                    rule.Direction = dir;             // 1 — входящие, 2 — исходящие
                    rule.Enabled = true;
                    rule.Profiles = 0x7FFFFFFF;       // все профили
                    pol.Rules.Add(rule);
                }
                return null;
            }
            catch (System.Runtime.InteropServices.COMException ex)
            {
                ErrorLog.Write("fwblock", ex);
                if ((uint)ex.ErrorCode == 0x80070005)
                    return Lang.S("Нужны права администратора: включите «Режим администратора» (Настройки → Система).", "Administrator rights are needed: turn on “Administrator mode” (Settings → System).");
                return ex.Message;
            }
            catch (UnauthorizedAccessException)
            {
                return Lang.S("Нужны права администратора: включите «Режим администратора» (Настройки → Система).", "Administrator rights are needed: turn on “Administrator mode” (Settings → System).");
            }
            catch (Exception ex) { ErrorLog.Write("fwblock", ex); return ex.Message; }
        }

        /// <summary>Удаляет правила виджета для программы по имени правила; null — готово, иначе текст ошибки.</summary>
        public static string Unblock(string ruleName)
        {
            if (!ruleName.StartsWith(Prefix, StringComparison.Ordinal)) return Lang.S("Это не правило виджета.", "This is not a widget rule.");
            try
            {
                dynamic pol = Policy();
                for (int i = 0; i < 6; i++)
                {
                    bool any = false;
                    foreach (dynamic r in (System.Collections.IEnumerable)pol.Rules)
                    {
                        string n = "";
                        try { n = (string)r.Name ?? ""; } catch { continue; }
                        if (n == ruleName) { any = true; break; }
                    }
                    if (!any) break;
                    pol.Rules.Remove(ruleName);
                }
                return null;
            }
            catch (System.Runtime.InteropServices.COMException ex)
            {
                ErrorLog.Write("fwunblock", ex);
                if ((uint)ex.ErrorCode == 0x80070005)
                    return Lang.S("Нужны права администратора: включите «Режим администратора» (Настройки → Система).", "Administrator rights are needed: turn on “Administrator mode” (Settings → System).");
                return ex.Message;
            }
            catch (Exception ex) { ErrorLog.Write("fwunblock", ex); return ex.Message; }
        }

        /// <summary>Пусто — брандмауэр Windows включён (или состояние неизвестно); иначе предупреждение: правила не будут действовать.</summary>
        public static string Warning()
        {
            try
            {
                dynamic pol = Policy();
                bool any = false;
                foreach (int prof in new[] { 1, 2, 4 }) if ((bool)pol.FirewallEnabled(prof)) any = true;
                if (!any) return Lang.S("брандмауэр Windows выключен — правила не действуют", "Windows Firewall is off — the rules have no effect");
            }
            catch { }
            return "";
        }
    }
}
