// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;

namespace SysWidget
{
    /// <summary>Вкладка «Диагностика», режимы «Кто держит файл» и «Исправления».</summary>
    public sealed partial class Dashboard
    {
        void DxLockPick(bool folder)
        {
            string path = null;
            if (folder)
            {
                using (var d = new System.Windows.Forms.FolderBrowserDialog())
                {
                    d.Description = Lang.S("Папка, файлы которой нужно проверить", "The folder whose files should be checked");
                    if (d.ShowDialog() == System.Windows.Forms.DialogResult.OK) path = d.SelectedPath;
                }
            }
            else
            {
                var dlg = new Microsoft.Win32.OpenFileDialog();
                dlg.Title = Lang.S("Файл, который не удаляется или не открывается", "The file that cannot be deleted or opened");
                dlg.CheckFileExists = true;
                dlg.DereferenceLinks = true;
                if (dlg.ShowDialog(_win) == true) path = dlg.FileName;
            }
            if (!string.IsNullOrEmpty(path)) DxLockScan(path);
        }

        void DxLockScan(string path)
        {
            if (_dxLockBusy) return;
            _dxLockBusy = true;
            _dxLockPath = path;
            _dxLockErr = "";
            DxStatus();
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err = ""; int files = 0;
                System.Collections.Generic.List<PcRow> res = null;
                try { res = PcLock.Find(path, out err, out files); }
                catch (Exception ex) { err = ex.Message; ErrorLog.Write("pclock", ex); }
                var win = _win;
                if (win == null) return;
                win.Dispatcher.BeginInvoke(new Action(delegate
                {
                    _dxLockBusy = false;
                    if (_dx == null || _win == null) return;
                    _dxLock = res ?? new System.Collections.Generic.List<PcRow>();
                    _dxLockErr = err;
                    _dxLockFiles = files;
                    if (_dxMode == DxMode.FileLock) DxFill();
                }));
            });
        }

        string DxLockProtected(PcRow r)
        {
            if (r.Count <= 4 || (r.Module.Length > 0 && Critical.Contains(r.Module)))
                return Lang.S("системный процесс Windows: его остановка приведёт к сбою системы", "a Windows system process: stopping it would crash the system");
            if (SecurityProcs.IsProtected(r.Module))
                return Lang.S("процесс защитной программы: его защищает самозащита антивируса", "a security product process: its antivirus self-defence protects it");
            if (r.Count == Process.GetCurrentProcess().Id)
                return Lang.S("это сам SysWidget", "this is SysWidget itself");
            return null;
        }

        void DxLockKill()
        {
            PcRow r = DxSelected();
            if (_dxMode != DxMode.FileLock || r == null)
            {
                DarkDialog.Show(_win, Lang.S("Выберите программу в списке.", "Select a program in the list."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string why = DxLockProtected(r);
            if (why != null) { DarkDialog.Show(_win, r.Name + "\n\n" + why + ".", DxCaption, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            if (r.Level == 3)
            {
                DarkDialog.Show(_win, r.Name + "\n\n" + Lang.S("Это служба. Остановите её на вкладке «Службы» — так она завершится корректно.", "This is a service. Stop it on the “Services” tab so it ends cleanly."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (DarkDialog.Show(_win, Lang.S("Завершить «", "End “") + r.Name + Lang.S("» (PID ", "” (PID ") + r.Count + ")?\n\n" +
                Lang.S("Несохранённые данные в этой программе будут потеряны.", "Unsaved data in this program will be lost."), DxCaption, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            try
            {
                using (Process p = Process.GetProcessById(r.Count))
                {
                    // номер мог достаться другому процессу — сверяем имя (PcLock хранит его в Module: «name.exe»)
                    string expect = r.Module ?? "";
                    if (expect.Length > 0 && !string.Equals(p.ProcessName + ".exe", expect, StringComparison.OrdinalIgnoreCase))
                    {
                        DarkDialog.Show(_win, Lang.S("Процесс с этим номером уже другой — файл, возможно, держит другая программа. Список обновлён.", "The process with this PID is now a different one — another program may hold the file. The list has been refreshed."),
                            DxCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                        if (_dxLockPath.Length > 0) DxLockScan(_dxLockPath);
                        return;
                    }
                    p.Kill();
                    p.WaitForExit(3000);
                }
                ActionLog.Add(0, Lang.S("Завершён процесс ", "Ended process ") + r.Name + " (PID " + r.Count + ")" + Lang.S(" — держал файл", " — held a file"),
                    "kill|" + Path.GetFileNameWithoutExtension(r.Name).ToLowerInvariant());
            }
            catch (Exception ex) { DarkDialog.Show(_win, ex.Message, DxCaption, MessageBoxButton.OK, MessageBoxImage.Warning); }
            if (_dxLockPath.Length > 0) DxLockScan(_dxLockPath);
        }

        void DxFixRun()
        {
            PcRow f = DxSelected();
            if (_dxMode != DxMode.Fixes || f == null)
            {
                DarkDialog.Show(_win, Lang.S("Выберите исправление в списке.", "Select a fix in the list."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string msg = f.Name + "\n\n" + f.Detail + "\n\n" + f.Hint + "\n\n" + Lang.S("Команда: ", "Command: ") + f.Path + "\n" +
                Lang.S("\nВыполнить?", "\nRun it?");
            if (DarkDialog.Show(_win, msg, DxCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            string err = PcFixes.Run(f);
            if (err.Length > 0) { DarkDialog.Show(_win, err, DxCaption, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            ActionLog.Add(0, Lang.S("Диагностика: запущено «", "Diagnostics: started “") + f.Name + Lang.S("»", "”"));
        }
    }
}
