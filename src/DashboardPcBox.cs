// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace SysWidget
{
    /// <summary>«Диагностика → Инструменты → Чёрный ящик» (режим 15): 60 секунд записи нагрузки и отчёт «что мешало».</summary>
    public sealed partial class Dashboard
    {
        const int DxModeBox = 15;
        readonly List<UIElement> _dxBoxOnly = new List<UIElement>();
        TextBlock _dxBoxBtnText;
        int _dxBoxShown;

        static string DxBoxDescRu = "«Чёрный ящик» всегда держит в памяти последние 15 минут (метрики и топ-процессы). Когда ПК затормозил, нажмите Ctrl+Alt+B (или «Снять сейчас») — отчёт за последнюю минуту откроется сразу здесь: что мешало и кто виноват. Можно и записать 60 секунд вперёд кнопкой «Записать 60 с». Ничего не меняется в системе.";
        static string DxBoxDescEn = "The black box always keeps the last 15 minutes in memory (metrics and top processes). When the PC slows down, press Ctrl+Alt+B (or “Capture now”) — the report for the last minute opens right here: what got in the way and who is to blame. You can also record 60 seconds forward with “Record 60 s”. Nothing is changed in the system.";

        List<PcRow> DxBoxRows()
        {
            return BlackBox.Report ?? new List<PcRow>();
        }

        /// <summary>Открыть окно на вкладке «Диагностика → Инструменты → Чёрный ящик» (после Ctrl+Alt+B).</summary>
        public void ShowBlackBoxReport()
        {
            if (!IsOpen) Show();
            if (_tab != 9) SetTab(9);
            DxSetMode(DxModeBox);
            if (_win != null) _win.Activate();
        }

        void DxBoxToggle()
        {
            if (BlackBox.Running) BlackBox.Stop(); else BlackBox.Start();
            DxBoxUpdate();
        }

        void DxBoxCapture()
        {
            if (BlackBox.CaptureRecent() == null)
            {
                DarkDialog.Show(_win, Lang.S("Данных пока мало: подождите пару секунд после запуска.", "Not enough data yet: wait a couple of seconds after startup."), Lang.S("Чёрный ящик", "Black box"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            _dxBoxShown = BlackBox.Version;
            DxBoxUpdate();
            DxFill();
        }

        /// <summary>Раз в секунду, пока открыт этот режим: подпись кнопки, ход записи и появление нового отчёта.</summary>
        void DxBoxTick()
        {
            DxBoxUpdate();
            if (_dxBoxShown != BlackBox.Version) { _dxBoxShown = BlackBox.Version; DxFill(); }
        }

        void DxBoxUpdate()
        {
            if (_dxBoxBtnText != null)
                SetText(_dxBoxBtnText, BlackBox.Running ? Lang.S("Остановить запись", "Stop recording") : Lang.S("Записать 60 с", "Record 60 s"));
            DxStatus();
        }

        void DxBoxOpenFile()
        {
            string p = BlackBox.ReportPath;
            if (string.IsNullOrEmpty(p) || !File.Exists(p))
            {
                DarkDialog.Show(_win, Lang.S("Отчёта ещё нет: сначала запишите 60 секунд.", "There is no report yet: record 60 seconds first."), Lang.S("Чёрный ящик", "Black box"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            try { Process.Start("notepad.exe", "\"" + p + "\""); }
            catch (Exception ex) { ErrorLog.Write("blackbox open", ex); }
        }

        string DxBoxStatus()
        {
            if (BlackBox.Running)
                return Lang.S("Идёт запись… ", "Recording… ") + BlackBox.Elapsed + Lang.S(" из ", " of ") + BlackBox.Seconds + Lang.S(" с. Работайте как обычно: нужно поймать торможение.", " s. Keep working as usual: the slowdown has to be caught.");
            int span = BlackBox.RingSpanSec;
            string ring = span >= 5
                ? Lang.S("Фоновая запись: последние " + (span >= 90 ? (span / 60) + " мин" : span + " с") + " в памяти. Ctrl+Alt+B — отчёт за последнюю минуту.",
                         "Background buffer: last " + (span >= 90 ? (span / 60) + " min" : span + " s") + " in memory. Ctrl+Alt+B — report for the last minute.")
                : Lang.S("Фоновая запись только началась…", "Background buffer is just starting…");
            if (BlackBox.Report == null) return ring + Lang.S("     Отчётов ещё не было", "     No reports yet");
            return Lang.S("Последний отчёт: ", "Last report: ") + BlackBox.StartedAt.ToString("HH:mm:ss") + (BlackBox.ReportPath.Length > 0 ? Lang.S("     сохранён в папке данных", "     saved to the data folder") : "") + "     ·     " + ring;
        }
    }
}
