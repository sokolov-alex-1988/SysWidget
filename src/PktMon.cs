// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace SysWidget
{
    /// <summary>
    /// Встроенный монитор пакетов Windows (pktmon.exe, Windows 10 1809+): запись трафика за 30 секунд
    /// в видимом окне консоли с правами администратора и сохранение в pcapng в папку данных.
    /// Драйверы не нужны — pktmon входит в Windows; ничего никуда не отправляется.
    /// </summary>
    public static class PktMon
    {
        public static bool Available
        {
            get
            {
                try { return File.Exists(Path.Combine(Environment.SystemDirectory, "pktmon.exe")); }
                catch { return false; }
            }
        }

        /// <summary>Запустить захват на <paramref name="seconds"/> секунд; вернуть ошибку или пустую строку.</summary>
        public static string StartCapture(int seconds)
        {
            try
            {
                string dir = AppPaths.DataDir;
                Directory.CreateDirectory(dir);
                string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                string etl = Path.Combine(dir, "pktmon-" + stamp + ".etl");
                string pcap = Path.Combine(dir, "pktmon-" + stamp + ".pcapng");
                string exe = "\"%SystemRoot%\\System32\\pktmon.exe\"";
                string cap = Lang.S("Идёт захват ", "Capturing ") + seconds
                    + Lang.S(" с — не закрывайте окно...", " s — do not close this window...");
                string done = Lang.S("Готово. Файл: ", "Done. File: ") + pcap;
                string cmd = exe + " start --capture --comp nics --pkt-size 128 --file-name \"" + etl + "\""
                    + " & echo. & echo " + cap
                    + " & timeout /t " + seconds + " /nobreak >nul"
                    + " & " + exe + " stop"
                    + " & " + exe + " etl2pcap \"" + etl + "\" --out \"" + pcap + "\""
                    + " & echo. & echo " + done;
                string args = "/c \"title SysWidget: pktmon & " + cmd + " & echo. & echo "
                    + Lang.S("Нажмите любую клавишу...", "Press any key...") + " & pause >nul\"";
                var psi = new ProcessStartInfo("cmd.exe", args);
                psi.UseShellExecute = true;
                Process.Start(psi);
                return "";
            }
            catch (Exception ex) { return ex.Message; }
        }
    }
}
