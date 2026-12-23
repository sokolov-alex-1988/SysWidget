// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;

namespace SysWidget
{
    /// <summary>
    /// «Диагностика → Инструменты → Очистка диска»: две «глубокие» строки, которых нет среди обычных категорий, —
    /// хранилище компонентов Windows (WinSxS) и старые точки восстановления. Им нужны права администратора и время, поэтому они
    /// по умолчанию выключены и выполняются отдельной кнопкой «Глубокая очистка…» в видимом окне консоли с запросом UAC
    /// (тот же механизм, что у «Быстрых исправлений»). Обычная очистка (кнопка «Очистить») их не касается.
    /// </summary>
    public sealed partial class Dashboard
    {
        bool _dxDeepSxs, _dxDeepRp, _dxDeepOld;

        /// <summary>Скрипт: оставить самую свежую точку восстановления, остальные удалить.</summary>
        const string DeepRestoreScript =
            "$all = @(Get-CimInstance Win32_ShadowCopy | Sort-Object InstallDate); " +
            "if ($all.Count -le 1) { 'Restore points: nothing to delete (' + $all.Count + ')' } else { " +
            "$all[0..($all.Count - 2)] | ForEach-Object { vssadmin delete shadows /Shadow=$($_.ID) /Quiet | Out-Null; 'Deleted ' + $_.ID }; " +
            "'Kept the newest restore point' }";

        void DxDeepAddRows(List<PcRow> l)
        {
            l.Add(DxDeepRow("sxs", _dxDeepSxs,
                Lang.S("Хранилище компонентов Windows (WinSxS)", "Windows component store (WinSxS)"),
                Lang.S("Удаляет устаревшие версии системных компонентов, оставшиеся после обновлений (DISM /StartComponentCleanup). Обычно освобождает от сотен мегабайт до нескольких гигабайт. Занимает 5–20 минут.",
                       "Removes outdated versions of system components left after updates (DISM /StartComponentCleanup). Usually frees hundreds of megabytes to several gigabytes. Takes 5–20 minutes."),
                l.Count));
            l.Add(DxDeepRow("rp", _dxDeepRp,
                Lang.S("Старые точки восстановления", "Old restore points"),
                Lang.S("Удаляет все точки восстановления (теневые копии), кроме самой свежей. Освобождает место, занятое теневыми копиями. Затронет и копии, созданные программами резервного копирования.",
                       "Deletes all restore points (shadow copies) except the newest one. Frees the space used by shadow copies. Copies made by backup programs are affected too."),
                l.Count));
            l.Add(DxDeepRow("old", _dxDeepOld,
                Lang.S("Предыдущая версия Windows (Windows.old)", "Previous Windows installation (Windows.old)"),
                Lang.S("Удаляет папку Windows.old, оставшуюся после крупного обновления Windows. Обычно освобождает 10–30 ГБ. После удаления откатиться на прежнюю версию Windows будет нельзя. Занимает несколько минут.",
                       "Deletes the Windows.old folder left after a major Windows upgrade. Usually frees 10–30 GB. After removal you cannot roll back to the previous Windows version. Takes a few minutes."),
                l.Count));
        }

        static PcRow DxDeepRow(string key, bool on, string name, string what, int index)
        {
            var r = new PcRow();
            r.Path = "deep"; r.Code = key;
            r.Kind = on ? Lang.S("Да", "Yes") : Lang.S("Нет", "No");
            r.Checked = on;
            r.Severity = on ? 1 : 3;
            r.Name = name; r.Detail = what;
            r.Hangs = -1;
            r.Count = index;
            return r;
        }

        void DxDeepToggle(PcRow r)
        {
            if (r.Code == "sxs") _dxDeepSxs = !_dxDeepSxs;
            else if (r.Code == "rp") _dxDeepRp = !_dxDeepRp;
            else if (r.Code == "old") _dxDeepOld = !_dxDeepOld;
            DxFill();
        }

        void DxDeepDetails(PcRow r)
        {
            DetLine(_dxDetL, Lang.S("Категория", "Category"), r.Name, cHi);
            DetLine(_dxDetL, Lang.S("В глубокую очистку", "In deep cleanup"), r.Kind, r.Severity == 1 ? cAccent : cMid);
            DetLine(_dxDetR, Lang.S("Что делает", "What it does"), r.Detail, cLabel);
            DetLine(_dxDetR, Lang.S("Что сделать", "What to do"),
                Lang.S("Галочка в первом столбце отмечает строку, «Глубокая очистка…» запускает её в окне консоли с запросом прав администратора (после подтверждения). Размер заранее не считается.",
                       "The tick in the first column marks the row, “Deep cleanup…” runs it in a console window with an administrator prompt (after confirmation). The size is not counted in advance."), cAccent);
        }

        void DxDeepRun()
        {
            var what = new List<string>();
            string cmd = "";
            if (_dxDeepSxs)
            {
                what.Add("• " + Lang.S("хранилище компонентов Windows (5–20 минут)", "the Windows component store (5–20 minutes)"));
                cmd = "DISM /Online /Cleanup-Image /StartComponentCleanup";
            }
            if (_dxDeepRp)
            {
                what.Add("• " + Lang.S("старые точки восстановления (останется самая свежая)", "old restore points (the newest one stays)"));
                string b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes(DeepRestoreScript));
                cmd += (cmd.Length > 0 ? " & " : "") + "powershell -NoProfile -ExecutionPolicy Bypass -EncodedCommand " + b64;
            }
            if (_dxDeepOld)
            {
                what.Add("• " + Lang.S("предыдущая версия Windows (Windows.old, откат станет невозможен)", "the previous Windows installation (Windows.old, rollback becomes impossible)"));
                // takeown /a — владельцем становится группа администраторов, без вопросов /d (не зависит от языка Windows)
                string old = "takeown /f %SystemDrive%\\Windows.old /r /a >nul 2>&1"
                    + " & icacls %SystemDrive%\\Windows.old /grant *S-1-5-32-544:F /t /c /q >nul 2>&1"
                    + " & rd /s /q %SystemDrive%\\Windows.old";
                cmd += (cmd.Length > 0 ? " & " : "") + old;
            }
            if (what.Count == 0)
            {
                DarkDialog.Show(_win, Lang.S("Отметьте нужные строки галочками (их три, они по умолчанию выключены), потом нажмите «Глубокая очистка…».",
                    "Tick the rows you need (there are three, off by default), then press “Deep cleanup…”."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string msg = Lang.S("Запустить глубокую очистку?\n\n", "Start the deep cleanup?\n\n") + string.Join("\n", what.ToArray()) + "\n\n"
                + Lang.S("Откроется окно консоли" + (AdminMode.IsElevated ? "" : " с запросом прав администратора") + ": не закрывайте его, пока не появится «Готово». Удалённое не вернуть: точки восстановления — насовсем, а обновления из хранилища после очистки нельзя откатить на прежние версии компонентов.",
                         "A console window opens" + (AdminMode.IsElevated ? "" : " with an administrator prompt") + ": do not close it until it says “Done”. Deleted items cannot be restored: restore points are gone for good, and component versions removed from the store cannot be rolled back.");
            if (DarkDialog.Show(_win, msg, DxCaption, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

            var fix = new PcRow { Name = Lang.S("Глубокая очистка", "Deep cleanup"), Path = cmd, Code = "admin" };
            string err = PcFixes.Run(fix, AdminMode.IsElevated);
            if (err.Length > 0) { DarkDialog.Show(_win, err, DxCaption, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            ActionLog.Add(0, Lang.S("Диагностика: запущена глубокая очистка (", "Diagnostics: deep cleanup started (") + what.Count + Lang.S(" пункт.)", " item(s))"));
        }
    }
}
