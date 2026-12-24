// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.IO;
using System.Text;

namespace SysWidget
{
    /// <summary>
    /// Запись небольших файлов состояния «всё или ничего». File.WriteAllText
    /// перезаписывает файл на месте: если в этот момент пропадёт питание или
    /// система упадёт, останется обрезанный JSON — и виджет потеряет позицию,
    /// тему и набор строк. Здесь текст сначала пишется во временный файл рядом,
    /// а потом подменяет старый одной операцией.
    /// </summary>
    public static class AtomicFile
    {
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public static void WriteAllText(string path, string text)
        {
            string tmp = path + ".tmp";
            try
            {
                // WriteThrough + Flush(true): данные должны оказаться на диске до подмены файла,
                // иначе после обрыва питания на месте старого может оказаться пустой новый
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 65536, FileOptions.WriteThrough))
                using (var sw = new StreamWriter(fs, Utf8))
                {
                    sw.Write(text);
                    sw.Flush();
                    fs.Flush(true);
                }
            }
            catch
            {
                try { File.Delete(tmp); } catch { }
                throw;
            }

            // File.Replace атомарен и сохраняет атрибуты старого файла, но
            // требует, чтобы тот существовал и лежал на том же томе.
            try { File.Replace(tmp, path, null); return; }
            catch { }

            // Запасной путь: оригинал не удаляем — если файла ещё нет, переносим;
            // если есть — копируем поверх, чтобы при сбое старый файл не пропал.
            try
            {
                if (!File.Exists(path)) File.Move(tmp, path);
                else
                {
                    File.Copy(tmp, path, true);
                    try { File.Delete(tmp); } catch { }
                }
            }
            catch
            {
                try { File.Delete(tmp); } catch { }
                throw;
            }
        }
    }
}
