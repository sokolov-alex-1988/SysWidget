// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;

namespace SysWidget
{
    /// <summary>
    /// Экспорт текущей таблицы (процессы, службы, автозагрузка, лог): сохранение в CSV и копирование в буфер обмена.
    /// Берётся то, что сейчас видно: с учётом фильтра, режима и сортировки, в порядке строк на экране.
    /// CSV — UTF-8 с BOM и разделителем «;» (так его открывает русский Excel); буфер — табуляции (вставляется в Excel ячейками).
    /// </summary>
    public sealed partial class Dashboard
    {
        string ExportName()
        {
            switch (_tab)
            {
                case 1: return Lang.S("процессы", "processes");
                case 2: return Lang.S("службы", "services");
                case 3: return Lang.S("автозагрузка", "startup");
                case 4: return _lgMode == 1 ? Lang.S("тревоги", "alerts") : _lgMode == 2 ? Lang.S("действия", "actions") : Lang.S("лог", "log");
                case 5: return Lang.S("сеть", "network");
                case 6: return Lang.S("драйверы", "drivers");
                case 8: return Lang.S("планировщик", "scheduler");
                case 9: return Lang.S("диагностика", "diagnostics");
                case 7: return _hsMode == 1 ? Lang.S("история-часы", "history-hours") : Lang.S("история-дни", "history-days");
                default: return "";
            }
        }

        /// <summary>Строки видимой таблицы текущей вкладки: первая строка — заголовки; null — таблицы нет.</summary>
        string[][] ExportRows()
        {
            switch (_tab)
            {
                case 1: return _pg == null ? null : _pg.ExportText();
                case 2: return _st == null ? null : _st.ExportText();
                case 3: return _at == null ? null : _at.ExportText();
                case 4: return _lg == null ? null : _lg.ExportText();
                case 5: { TableGrid ta = NetActiveTable(); return ta == null ? null : ta.ExportText(); }
                case 6: return _dt == null ? null : _dt.ExportText();
                case 7: return _hs == null ? null : _hs.ExportText();
                case 8: return _sk == null ? null : _sk.ExportText();
                case 9: return _dx == null ? null : _dx.ExportText();
            }
            return null;
        }

        static string CsvField(string s)
        {
            if (s == null) s = "";
            // Excel считает ячейку формулой, если она начинается с = + - @ (CSV-инъекция): ставим апостроф
            if (s.Length > 0 && (s[0] == '=' || s[0] == '+' || s[0] == '-' || s[0] == '@')) s = "'" + s;
            if (s.IndexOfAny(new char[] { ';', '"', '\r', '\n' }) >= 0) return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        void ExportCsv()
        {
            string[][] rows = ExportRows();
            if (rows == null || rows.Length < 2)
            {
                DarkDialog.Show(_win, Lang.S("В таблице нет строк для сохранения.", "There are no rows to save."), ExportCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var dlg = new Microsoft.Win32.SaveFileDialog();
            dlg.Title = Lang.S("Сохранить таблицу", "Save table");
            dlg.Filter = "CSV (*.csv)|*.csv";
            dlg.DefaultExt = ".csv";
            dlg.FileName = "SysWidget-" + ExportName() + "-" + DateTime.Now.ToString("yyyy-MM-dd_HHmm", CultureInfo.InvariantCulture) + ".csv";
            try { dlg.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments); } catch { }
            if (dlg.ShowDialog(_win) != true) return;

            try
            {
                var sb = new StringBuilder();
                foreach (string[] r in rows)
                {
                    for (int i = 0; i < r.Length; i++)
                    {
                        if (i > 0) sb.Append(';');
                        sb.Append(CsvField(r[i]));
                    }
                    sb.Append("\r\n");
                }
                File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
            }
            catch (Exception ex)
            {
                ErrorLog.Write("export csv", ex);
                DarkDialog.Show(_win, Lang.S("Не удалось сохранить файл:\n", "Could not save the file:\n") + ex.Message, ExportCaption, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            ActionLog.Add(0, Lang.S("Таблица сохранена в CSV: ", "Table saved to CSV: ") + Path.GetFileName(dlg.FileName) + " (" + (rows.Length - 1) + ")");
            if (DarkDialog.Show(_win, Lang.S("Сохранено строк: ", "Rows saved: ") + (rows.Length - 1) + "\n" + dlg.FileName + Lang.S("\n\nПоказать файл в папке?", "\n\nShow the file in its folder?"),
                ExportCaption, MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
            {
                try { Process.Start("explorer.exe", "/select,\"" + dlg.FileName + "\""); }
                catch (Exception ex) { ErrorLog.Write("export show", ex); }
            }
        }

        void ExportCopy()
        {
            string[][] rows = ExportRows();
            if (rows == null || rows.Length < 2)
            {
                DarkDialog.Show(_win, Lang.S("В таблице нет строк для копирования.", "There are no rows to copy."), ExportCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            try
            {
                var sb = new StringBuilder();
                foreach (string[] r in rows)
                {
                    for (int i = 0; i < r.Length; i++)
                    {
                        if (i > 0) sb.Append('\t');
                        sb.Append((r[i] ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' '));
                    }
                    sb.Append("\r\n");
                }
                Clipboard.SetText(sb.ToString());
            }
            catch (Exception ex)
            {
                ErrorLog.Write("export copy", ex);
                DarkDialog.Show(_win, Lang.S("Не удалось скопировать: буфер обмена занят.", "Could not copy: the clipboard is busy."), ExportCaption, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            ActionLog.Add(0, Lang.S("Таблица скопирована в буфер: ", "Table copied to the clipboard: ") + ExportName() + " (" + (rows.Length - 1) + ")");
            ChromeUpdate(null);
        }

        string ExportCaption { get { return Lang.S("SysWidget — экспорт", "SysWidget — export"); } }
    }
}
