// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;

namespace SysWidget
{
    /// <summary>
    /// «Удалить SysWidget»: убирает задачу планировщика, правила брандмауэра, ярлыки и (по выбору)
    /// данные, затем папку программы. Всё, что требует прав, делает отдельный процесс PowerShell
    /// с запросом UAC: виджет закрывается сам, а помощник ждёт две секунды и только потом чистит.
    /// </summary>
    public static class Uninstall
    {
        static readonly string[] Tasks = { "SysWidget Elevation", "SysWidget Elevated", "SysWidget Admin", "SysWidget (admin)" };

        public static void Run(Window owner, Action close)
        {
            string text = Lang.S(
                "Удалить SysWidget с этого компьютера?\n\nБудут удалены: задача «SysWidget Elevation», правила брандмауэра «SysWidget block», ярлыки в «Пуске» и автозапуске" +
                (Installed ? ", папка программы" : ". Переносной режим: папку с программой удалите вручную") + ". Виджет закроется.",
                "Uninstall SysWidget from this computer?\n\nThe “SysWidget Elevation” task, “SysWidget block” firewall rules, Start menu and startup shortcuts" +
                (Installed ? " and the program folder" : ". Portable mode: delete the program folder manually") + " will be removed. The widget will close.");
            if (DarkDialog.Show(owner, text, "SysWidget", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

            bool portable = AppPaths.IsPortable;
            bool wipeData = false;
            if (!portable)
                wipeData = DarkDialog.Show(owner,
                    Lang.S("Удалить также настройки, историю и журналы (папка данных SysWidget)?\n\n«Нет» — данные останутся, если вы поставите виджет снова.",
                           "Also delete settings, history and logs (the SysWidget data folder)?\n\n“No” — the data stays in case you install the widget again."),
                    "SysWidget", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

            try
            {
                var psi = new ProcessStartInfo("powershell.exe");
                psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -EncodedCommand " +
                    Convert.ToBase64String(Encoding.Unicode.GetBytes(Script(wipeData)));
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                Process.Start(psi);
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                ErrorLog.Write("uninstall", ex);
                DarkDialog.Show(owner, ex.NativeErrorCode == 1223
                    ? Lang.S("Удаление отменено: запрос прав администратора отклонён.", "Uninstall cancelled: the administrator prompt was declined.")
                    : Lang.S("Не удалось запустить удаление: ", "Could not start the uninstall: ") + ex.Message,
                    "SysWidget", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            catch (Exception ex)
            {
                ErrorLog.Write("uninstall", ex);
                DarkDialog.Show(owner, Lang.S("Не удалось запустить удаление: ", "Could not start the uninstall: ") + ex.Message,
                    "SysWidget", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            close();
        }

        /// <summary>Виджет установлен в Program Files, а не запущен переносным из своей папки.</summary>
        static bool Installed
        {
            get
            {
                try
                {
                    string dir = AppPaths.AppDir.TrimEnd('\\');
                    return string.Equals(Path.GetFileName(dir), "SysWidget", StringComparison.OrdinalIgnoreCase)
                        && dir.IndexOf("Program Files", StringComparison.OrdinalIgnoreCase) >= 0;
                }
                catch { return false; }
            }
        }

        static string Q(string s)
        {
            return "'" + (s ?? "").Replace("'", "''") + "'";
        }

        /// <summary>Функция безопасного рекурсивного удаления без перехода по junction/symlink.</summary>
        static void RemoveSafeDef(StringBuilder sb)
        {
            // удаление без перехода по junction/symlink: сам ярлык-папка удаляется, а то, на что он указывает, остаётся
            sb.Append("function Remove-Safe([string]$p){\r\n");
            sb.Append("  try {\r\n");
            sb.Append("    $attr = [IO.File]::GetAttributes($p)\r\n");
            sb.Append("    if(($attr -band [IO.FileAttributes]::ReparsePoint) -ne 0){\r\n");
            sb.Append("      if(($attr -band [IO.FileAttributes]::Directory) -ne 0){ [IO.Directory]::Delete($p,$false) } else { [IO.File]::Delete($p) }\r\n");
            sb.Append("      return\r\n");
            sb.Append("    }\r\n");
            sb.Append("    if(($attr -band [IO.FileAttributes]::Directory) -ne 0){\r\n");
            sb.Append("      foreach($c in [IO.Directory]::GetFileSystemEntries($p)){ Remove-Safe $c }\r\n");
            sb.Append("      [IO.Directory]::Delete($p,$false)\r\n");
            sb.Append("    } else { [IO.File]::Delete($p) }\r\n");
            sb.Append("  } catch { }\r\n");
            sb.Append("}\r\n");
        }

        /// <summary>Скрипт для самотеста: только безопасное удаление перечисленных папок, без задач/правил/ярлыков.</summary>
        internal static string TestScript(string[] dirs)
        {
            var sb = new StringBuilder();
            sb.Append("$ErrorActionPreference='SilentlyContinue'\r\n");
            RemoveSafeDef(sb);
            if (dirs != null) foreach (string d in dirs) sb.Append(RetryRemove(d, true));
            return sb.ToString();
        }

        static string Script(bool wipeData)
        {
            var sb = new StringBuilder();
            sb.Append("$ErrorActionPreference='SilentlyContinue'\r\n");
            sb.Append("Start-Sleep -Seconds 2\r\n");       // виджет должен успеть закрыться и сохранить состояние
            RemoveSafeDef(sb);
            sb.Append("foreach($n in @(");
            for (int i = 0; i < Tasks.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(Q(Tasks[i]));
            }
            sb.Append(")){ schtasks /Delete /TN $n /F | Out-Null }\r\n");
            sb.Append("Get-NetFirewallRule | Where-Object { $_.Name -like 'SysWidget block: *' } | Remove-NetFirewallRule\r\n");

            // ярлыки: «Пуск» на обоих языках и автозапуск
            string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            sb.Append("Remove-Item -LiteralPath ").Append(Q(Path.Combine(programs, "Виджет системы.lnk"))).Append(" -Force\r\n");
            sb.Append("Remove-Item -LiteralPath ").Append(Q(Path.Combine(programs, "System widget.lnk"))).Append(" -Force\r\n");
            sb.Append("Remove-Item -LiteralPath ").Append(Q(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Startup), "SysWidget.lnk"))).Append(" -Force\r\n");

            string data = AppPaths.DataDir;
            if (wipeData && !AppPaths.IsPortable) sb.Append(RetryRemove(data, true));
            if (Installed) sb.Append(RetryRemove(AppPaths.AppDir.TrimEnd('\\'), true));
            return sb.ToString();
        }

        /// <summary>Удаление с повторами: exe может ещё держать папку секунду-другую после закрытия окна.</summary>
        static string RetryRemove(string path, bool recurse)
        {
            string p = Q(path);
            return "for($i=0;$i -lt 10;$i++){ Remove-Safe " + p +
                   "; if(-not (Test-Path -LiteralPath " + p + ")){break}; Start-Sleep -Milliseconds 500 }\r\n";
        }
    }
}
