// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SysWidget
{
    /// <summary>
    /// Безопасный режим и восстановление конфигов. При запуске проверяет JSON-настройки (state.json,
    /// window.json, alerts.json, prefs.json, dashboard.json) и заголовок autopilot.txt: битые файлы
    /// переименовываются в *.broken-дата, программа стартует с чистыми настройками — без падений.
    /// Запуск с ключом --safe (или файлом safe.flag в папке данных) дополнительно откладывает в сторону
    /// все изменяемые конфиги и стартует «как впервые», сохраняя историю, тревоги и журналы.
    /// </summary>
    public static class SafeMode
    {
        public static bool Active;
        public static string Notice = "";
        public static int Recovered;

        static readonly string[] JsonFiles = { "state.json", "window.json", "alerts.json", "prefs.json", "dashboard.json" };
        static readonly string[] SafeReset = { "state.json", "prefs.json", "window.json", "dashboard.json", "alerts.json", "autopilot.txt" };

        /// <summary>Вызывается в самом начале Main, до чтения настроек.</summary>
        public static void Init(string[] args)
        {
            try
            {
                bool argSafe = false;
                if (args != null) foreach (string a in args) if (string.Equals(a, "--safe", StringComparison.OrdinalIgnoreCase)) argSafe = true;
                string flag = AppPaths.File_("safe.flag");
                bool flagSafe = false;
                try
                {
                    if (File.Exists(flag)) { flagSafe = true; File.Delete(flag); }
                }
                catch { }

                var done = new List<string>();
                if (argSafe || flagSafe)
                {
                    Active = true;
                    string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                    foreach (string name in SafeReset)
                    {
                        try
                        {
                            string p = AppPaths.File_(name);
                            if (!File.Exists(p)) continue;
                            File.Move(p, p + ".safe-" + stamp);
                            done.Add(name);
                        }
                        catch { }
                    }
                    Notice = Lang.S("Безопасный режим: настройки сброшены к исходным (сохранены рядом как *.safe-" + stamp + "). История и журналы сохранены.",
                        "Safe mode: settings were reset to defaults (saved nearby as *.safe-" + stamp + "). History and logs are kept.");
                }
                else
                {
                    // автоматическое восстановление битых конфигов
                    string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                    foreach (string name in JsonFiles)
                    {
                        try
                        {
                            string p = AppPaths.File_(name);
                            if (!File.Exists(p)) continue;
                            if (LooksLikeJson(File.ReadAllText(p, Encoding.UTF8))) continue;
                            File.Move(p, p + ".broken-" + stamp);
                            done.Add(name);
                        }
                        catch { }
                    }
                    try
                    {
                        string ap = AppPaths.File_("autopilot.txt");
                        if (File.Exists(ap))
                        {
                            string first = "";
                            using (var sr = new StreamReader(ap, Encoding.UTF8)) { first = sr.ReadLine(); }
                            if (first == null || (first.Trim() != "APR1" && first.Trim() != "APR2"))
                            {
                                File.Move(ap, ap + ".broken-" + stamp);
                                done.Add("autopilot.txt");
                            }
                        }
                    }
                    catch { }
                    if (done.Count > 0)
                    {
                        Recovered = done.Count;
                        Notice = Lang.S("Восстановлены повреждённые настройки: ", "Recovered damaged settings: ") + string.Join(", ", done.ToArray())
                            + Lang.S(" — файлы сохранены рядом с меткой .broken-" + stamp, " — files are saved nearby with the .broken-" + stamp + " mark");
                    }
                }

                if (Active || done.Count > 0)
                {
                    try
                    {
                        ErrorLog.Init(AppPaths.DataDir);
                        ErrorLog.Write("safe mode", (Active ? "active; " : "") + "moved: " + string.Join(", ", done.ToArray()) + "; " + Notice);
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                try { ErrorLog.Write("safe mode init", ex); } catch { }
            }
        }

        /// <summary>Простая проверка, что текст похож на целый JSON-объект (без внешних библиотек).</summary>
        public static bool LooksLikeJson(string text)
        {
            if (text == null) return false;
            string s = text.Trim();
            if (s.Length == 0) return true;              // пустой файл — не ошибка, просто нет данных
            if (s[0] != '{') return false;
            int depth = 0; bool inStr = false, esc = false;
            foreach (char c in s)
            {
                if (inStr)
                {
                    if (esc) esc = false;
                    else if (c == '\\') esc = true;
                    else if (c == '"') inStr = false;
                    continue;
                }
                if (c == '"') { inStr = true; continue; }
                if (c == '{' || c == '[') depth++;
                else if (c == '}' || c == ']')
                {
                    depth--;
                    if (depth < 0) return false;
                }
                else if (c == '\0') return false;
            }
            return depth == 0 && !inStr;
        }
    }
}
