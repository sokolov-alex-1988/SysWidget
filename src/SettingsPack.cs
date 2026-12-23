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
    /// <summary>Один файл в пакете настроек.</summary>
    public sealed class PackEntry
    {
        public string Name = "";
        public byte[] Data = new byte[0];
        public int Length { get { return Data == null ? 0 : Data.Length; } }
    }

    /// <summary>Прочитанный пакет настроек: время создания и файлы.</summary>
    public sealed class SettingsPackData
    {
        public DateTime Time;
        public List<PackEntry> Entries = new List<PackEntry>();
    }

    /// <summary>
    /// «Перенос настроек и правил одним файлом»: выгружает пользовательские настройки и правила
    /// (вид, пороги и тихие часы, раскладка, правила и профили «Правил», правила процессов,
    /// карантин, регламент, зависания, веб-панель, тишина в полном экране) в один текстовый файл *.swpack.
    /// При импорте текущие файлы сначала копируются в резервную папку pack-backup-…; после импорта
    /// нужен перезапуск виджета. Журналы, история и чекпоинты в пакет не входят.
    /// </summary>
    public static class SettingsPack
    {
        public const string Header = "SWPACK1";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Какие файлы входят в пакет (белый список — импорт чужих имён запрещён).</summary>
        public static readonly string[] Names =
        {
            "prefs.json", "alerts.json", "state.json", "window.json", "dashboard.json",
            "autopilot.txt", "procrules.txt", "quarantine.txt", "maint.txt", "watchdog.txt",
            "iwatch.txt", "webpanel.txt", "fullscreen.txt", "games.txt"
        };

        static bool Allowed(string name)
        {
            foreach (string n in Names) if (n == name) return true;
            return false;
        }

        static bool IsJson(string name)
        {
            return name.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Сохранить пакет в файл. Пустая строка — успех, иначе текст ошибки.</summary>
        public static string Export(string path)
        {
            if (string.IsNullOrEmpty(path)) return Lang.S("Не указан файл.", "No file specified.");
            try
            {
                var sb = new StringBuilder();
                sb.Append(Header).Append('\n');
                sb.Append("TIME\t").Append(DateTime.Now.Ticks.ToString(Inv)).Append('\n');
                int n = 0;
                foreach (string name in Names)
                {
                    string f = AppPaths.File_(name);
                    if (!File.Exists(f)) continue;
                    try
                    {
                        byte[] data = File.ReadAllBytes(f);
                        if (data.Length == 0 || data.Length > 4 * 1024 * 1024) continue;
                        sb.Append("@@FILE\t").Append(name).Append('\t').Append(Convert.ToBase64String(data)).Append('\n');
                        n++;
                    }
                    catch (Exception ex) { ErrorLog.Write("pack export " + name, ex); }
                }
                if (n == 0) return Lang.S("В папке данных пока нет настроек для выгрузки.", "There are no settings to export in the data folder yet.");
                AtomicFile.WriteAllText(path, sb.ToString());
                return "";
            }
            catch (Exception ex) { ErrorLog.Write("pack export", ex); return ex.Message; }
        }

        /// <summary>Прочитать и проверить пакет. null — ошибка (текст в err).</summary>
        public static SettingsPackData Read(string path, out string err)
        {
            err = "";
            var res = new SettingsPackData();
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) { err = Lang.S("Файл не найден.", "File not found."); return null; }
                var fi = new FileInfo(path);
                if (fi.Length > 16 * 1024 * 1024) { err = Lang.S("Файл слишком большой для пакета настроек.", "The file is too large to be a settings pack."); return null; }
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                if (lines.Length == 0 || lines[0].Trim() != Header) { err = Lang.S("Это не пакет настроек SysWidget (нет заголовка SWPACK1).", "This is not a SysWidget settings pack (no SWPACK1 header)."); return null; }
                for (int i = 1; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (line.Length == 0) continue;
                    if (line.StartsWith("TIME\t", StringComparison.Ordinal))
                    {
                        long ticks;
                        if (long.TryParse(line.Substring(5).Trim(), NumberStyles.Integer, Inv, out ticks) && ticks > 0) res.Time = new DateTime(ticks);
                        continue;
                    }
                    if (!line.StartsWith("@@FILE\t", StringComparison.Ordinal)) continue;
                    string[] f = line.Split('\t');
                    if (f.Length < 3) continue;
                    string name = f[1];
                    if (!Allowed(name)) { err = Lang.S("В пакете неизвестный файл: ", "Unknown file in the pack: ") + name; return null; }
                    byte[] data;
                    try { data = Convert.FromBase64String(f[2]); }
                    catch { err = Lang.S("Повреждён файл в пакете: ", "Corrupted file in the pack: ") + name; return null; }
                    if (data.Length > 4 * 1024 * 1024) { err = Lang.S("Файл в пакете слишком большой: ", "File in the pack is too large: ") + name; return null; }
                    string text;
                    try { text = new UTF8Encoding(false, true).GetString(data); }
                    catch { err = Lang.S("Файл в пакете не в кодировке UTF-8: ", "File in the pack is not UTF-8: ") + name; return null; }
                    if (IsJson(name) && !SafeMode.LooksLikeJson(text)) { err = Lang.S("Повреждён JSON в пакете: ", "Corrupted JSON in the pack: ") + name; return null; }
                    if (name == "autopilot.txt" && !text.TrimStart().StartsWith("APR2", StringComparison.Ordinal)) { err = Lang.S("Файл правил в пакете неверного формата.", "The rules file in the pack has an invalid format."); return null; }
                    res.Entries.Add(new PackEntry { Name = name, Data = data });
                }
                if (res.Entries.Count == 0) { err = Lang.S("В пакете нет файлов настроек.", "The pack contains no settings files."); return null; }
                if (res.Time == DateTime.MinValue) res.Time = fi.LastWriteTime;
                return res;
            }
            catch (Exception ex) { ErrorLog.Write("pack read", ex); err = ex.Message; return null; }
        }

        /// <summary>
        /// Применить пакет: текущие файлы сохраняются в резервную папку пакета данных, затем пишутся новые.
        /// Пустая строка — успех (backupDir — куда сохранена копия).
        /// </summary>
        public static string Apply(SettingsPackData data, out string backupDir)
        {
            backupDir = "";
            if (data == null || data.Entries.Count == 0) return Lang.S("Пакет пуст.", "The pack is empty.");
            try
            {
                backupDir = Path.Combine(AppPaths.DataDir, "pack-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", Inv));
                Directory.CreateDirectory(backupDir);
                foreach (string name in Names)
                {
                    string f = AppPaths.File_(name);
                    if (!File.Exists(f)) continue;
                    try { File.Copy(f, Path.Combine(backupDir, name), true); }
                    catch (Exception ex) { ErrorLog.Write("pack backup " + name, ex); }
                }
                foreach (PackEntry e in data.Entries)
                {
                    string text = Encoding.UTF8.GetString(e.Data);
                    AtomicFile.WriteAllText(AppPaths.File_(e.Name), text);
                }
                ActionLog.Add(0, Lang.S("Импортирован пакет настроек: файлов ", "Settings pack imported: files ") + data.Entries.Count + Lang.S(", резервная копия — ", ", backup — ") + Path.GetFileName(backupDir));
                return "";
            }
            catch (Exception ex) { ErrorLog.Write("pack apply", ex); return ex.Message; }
        }
    }
}
