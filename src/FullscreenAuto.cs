// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.IO;
using System.Text;

namespace SysWidget
{
    /// <summary>
    /// Настройки «тишины в полном экране»: когда на переднем плане игра, видео или презентация
    /// во весь экран, виджет временно включает тихие часы, не показывает уведомления, вкладка «Зависания»
    /// не перезапускает приложения, а по желанию включается профиль «Игра». Хранится в fullscreen.txt.
    /// </summary>
    public static class FullscreenAuto
    {
        static readonly object Gate = new object();
        static bool _loaded;
        static bool _quiet = true;
        static bool _game;
        static string CfgPath { get { return AppPaths.File_("fullscreen.txt"); } }

        static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                if (!File.Exists(CfgPath)) return;
                foreach (string line in File.ReadAllLines(CfgPath, Encoding.UTF8))
                {
                    string[] f = line.Split('\t');
                    if (f.Length >= 2 && f[0] == "QUIET") _quiet = f[1] != "0";
                    else if (f.Length >= 2 && f[0] == "GAME") _game = f[1] == "1";
                }
            }
            catch (Exception ex) { ErrorLog.Write("fullscreen load", ex); }
        }

        static void Save()
        {
            try
            {
                var sb = new StringBuilder();
                sb.Append("FS1\n");
                sb.Append("QUIET\t").Append(_quiet ? "1" : "0").Append('\n');
                sb.Append("GAME\t").Append(_game ? "1" : "0").Append('\n');
                AtomicFile.WriteAllText(CfgPath, sb.ToString());
            }
            catch (Exception ex) { ErrorLog.Write("fullscreen save", ex); }
        }

        public static bool QuietEnabled
        {
            get { lock (Gate) { EnsureLoaded(); return _quiet; } }
        }

        public static bool GameEnabled
        {
            get { lock (Gate) { EnsureLoaded(); return _game; } }
        }

        public static void SetQuiet(bool on)
        {
            lock (Gate) { EnsureLoaded(); _quiet = on; Save(); }
        }

        public static void SetGame(bool on)
        {
            lock (Gate) { EnsureLoaded(); _game = on; Save(); }
        }
    }
}
