// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace SysWidget
{
    /// <summary>
    /// Пользовательские настройки внешнего вида и поведения (prefs.json).
    /// state.json хранит положение и раскладку карточки, alerts.json — тревоги,
    /// здесь — всё остальное: тема, плотность, шрифт, прозрачность, пороги,
    /// имя Wi-Fi и лимит трафика. Горячая клавиша (Ctrl+Alt+W) не настраивается.
    ///
    /// Часть настроек (тема, плотность, шрифт) читается при создании
    /// окон, поэтому действует после перезапуска; остальные применяются сразу.
    /// RestartSignature позволяет понять, что перезапуск нужен.
    /// </summary>
    public static class Prefs
    {
        static readonly IFormatProvider Inv = CultureInfo.InvariantCulture;
        static string _file;

        // ---------------- вид (нужен перезапуск)
        public static int ThemeChoice = 0;       // тема: 0 — Тёмная, 1 — Светлая
        public static int AccentChoice = 0;      // акцент: 0 — зелёный, 1 — янтарный, 2 — голубой
        public static bool ShowDashBtn = true;   // кнопка окна мониторинга на карточке
        public static bool TermScan = false;     // линии развёртки ЭЛТ поверх окна мониторинга
        public static bool TermGlow = false;     // свечение текста
        public static int Density = 0;           // 0 компактно, 1 обычно, 2 свободно
        public static double FontScale = 1.0;    // 0.9 … 1.2

        // ---------------- вид (сразу)
        public static int UpdateMs = 1000;       // частота обновления метрик и списка процессов, мс
        public static double Opacity = 1.0;      // 0.4 … 1.0
        public static bool FadeIdle = false;     // бледнеть, когда курсор далеко
        public static bool HideLabels = false;   // только цветная шкала и значение
        public static bool ColorByLoad = false;  // значение желтеет, а потом краснеет
        public static int WarnAt = 70, CritAt = 90;

        // ---------------- сеть
        public static bool ShowSsid = false;     // имя Wi-Fi в подсказке сети: запрашивает местоположение, поэтому выключено
        public static int TrafficLimitGB = 0;    // лимит трафика за месяц, ГБ; 0 — без предупреждений
        public static int SearchEngine = 0;      // поиск ошибок в интернете: 0 — Яндекс, 1 — Google, 2 — Bing, 3 — DuckDuckGo
        public static bool AssistantNetAsk = true;   // «Помощник»: спрашивать перед проверкой версий в интернете (если false — проверять без вопроса)

        /// <summary>Снимок настроек, которые действуют только после перезапуска.</summary>
        public static string RestartSignature()
        {
            return string.Join("|", new string[]
            {
                ThemeChoice.ToString(Inv), AccentChoice.ToString(Inv),
                (TermScan ? "s" : "-") + (TermGlow ? "g" : "-"), Density.ToString(Inv), FontScale.ToString("0.00", Inv)
            });
        }

        static string _appliedSignature = "";

        /// <summary>Настройки изменены так, что без перезапуска они не вступят в силу.</summary>
        public static bool NeedsRestart { get { return RestartSignature() != _appliedSignature; } }

        // ------------------------------------------------------------ хранение

        /// <summary>
        /// Прочитать prefs.json.
        /// </summary>
        public static void Load(string file)
        {
            _file = file;
            try
            {
                if (File.Exists(file)) Parse(File.ReadAllText(file));
            }
            catch (Exception ex) { ErrorLog.Write("load prefs", ex); }
            Clamp();
            _appliedSignature = RestartSignature();
        }

        /// <summary>Разобрать JSON из строки (файл настроек или профиль).</summary>
        public static void Parse(string t)
        {
            int tc = Int(t, "ThemeChoice", ThemeChoice);
            // старый формат (с TermPhosphor): 0 — «Терминал», 1 — «Консоль», 2 — «Консоль светлая»
            if (t.IndexOf("\"TermPhosphor\"", StringComparison.Ordinal) >= 0) tc = tc == 2 ? 1 : 0;
            ThemeChoice = tc;
            AccentChoice = Int(t, "AccentChoice", AccentChoice);
            TermScan = Bool(t, "TermScan", TermScan);
            TermGlow = Bool(t, "TermGlow", TermGlow);
            ShowDashBtn = Bool(t, "ShowDashBtn", ShowDashBtn);
            Density = Int(t, "Density", Density);
            FontScale = Dbl(t, "FontScale", FontScale);

            Opacity = Dbl(t, "Opacity", Opacity);
            UpdateMs = Int(t, "UpdateMs", UpdateMs);
            FadeIdle = Bool(t, "FadeIdle", FadeIdle);
            HideLabels = Bool(t, "HideLabels", HideLabels);
            ColorByLoad = Bool(t, "ColorByLoad", ColorByLoad);
            WarnAt = Int(t, "WarnAt", WarnAt);
            CritAt = Int(t, "CritAt", CritAt);

            ShowSsid = Bool(t, "ShowSsid", ShowSsid);
            TrafficLimitGB = Int(t, "TrafficLimitGB", TrafficLimitGB);
            SearchEngine = Int(t, "SearchEngine", SearchEngine);
            AssistantNetAsk = Bool(t, "AssistantNetAsk", AssistantNetAsk);
        }

        static void Clamp()
        {
            Density = Math.Max(0, Math.Min(2, Density));
            FontScale = Math.Max(0.8, Math.Min(1.3, FontScale));
            ThemeChoice = Math.Max(0, Math.Min(1, ThemeChoice));      // 0 — Тёмная, 1 — Светлая
            AccentChoice = Math.Max(0, Math.Min(2, AccentChoice));    // 0 — зелёный, 1 — янтарный, 2 — голубой
            Opacity = Math.Max(0.3, Math.Min(1.0, Opacity));
            UpdateMs = Math.Max(100, Math.Min(5000, UpdateMs));
            WarnAt = Math.Max(30, Math.Min(95, WarnAt));
            TrafficLimitGB = Math.Max(0, Math.Min(100000, TrafficLimitGB));
            SearchEngine = Math.Max(0, Math.Min(3, SearchEngine));
            CritAt = Math.Max(WarnAt + 5, Math.Min(99, CritAt));
        }

        public static string ToJson()
        {
            Clamp();
            return string.Format(Inv,
                "{{\"Density\":{0},\"FontScale\":{1:0.00}," +
                "\"Opacity\":{2:0.00},\"FadeIdle\":{3},\"HideLabels\":{4},\"ColorByLoad\":{5}," +
                "\"WarnAt\":{6},\"CritAt\":{7},\"ShowSsid\":{8},\"TrafficLimitGB\":{9},\"ShowDashBtn\":{10},\"TermScan\":{11},\"TermGlow\":{12},\"ThemeChoice\":{13},\"UpdateMs\":{14},\"SearchEngine\":{15},\"AccentChoice\":{16},\"AssistantNetAsk\":{17}}}",
                Density, FontScale,
                Opacity, B(FadeIdle), B(HideLabels), B(ColorByLoad),
                WarnAt, CritAt, B(ShowSsid), TrafficLimitGB, B(ShowDashBtn), B(TermScan), B(TermGlow), ThemeChoice, UpdateMs, SearchEngine, AccentChoice, B(AssistantNetAsk));
        }

        public static void Save()
        {
            try
            {
                if (_file == null) return;
                AtomicFile.WriteAllText(_file, ToJson());
            }
            catch (Exception ex) { ErrorLog.Write("save prefs", ex); }
        }

        /// <summary>Вернуть к значениям по умолчанию настройки внешнего вида (вкладка «Вид»).</summary>
        public static void Reset()
        {
            ThemeChoice = 0; AccentChoice = 0; TermScan = false; TermGlow = false;
            Density = 0; FontScale = 1.0;
            Opacity = 1.0; FadeIdle = false; HideLabels = false; ColorByLoad = false; WarnAt = 70; CritAt = 90;
            ShowDashBtn = true;
        }

        static string B(bool v) { return v ? "true" : "false"; }

        static bool Bool(string t, string key, bool def)
        {
            Match m = Regex.Match(t, "\"" + key + "\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value.Equals("true", StringComparison.OrdinalIgnoreCase) : def;
        }

        static int Int(string t, string key, int def)
        {
            return (int)Math.Round(Dbl(t, key, def));
        }

        static double Dbl(string t, string key, double def)
        {
            Match m = Regex.Match(t, "\"" + key + "\"\\s*:\\s*(-?\\d+(?:\\.\\d+)?)");
            double v;
            return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, Inv, out v) ? v : def;
        }
    }
}
