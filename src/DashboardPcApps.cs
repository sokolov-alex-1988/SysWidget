// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Windows;

namespace SysWidget
{
    /// <summary>
    /// «Диагностика → Инструменты → Установленные программы» (режим 14): список из реестра,
    /// удаление штатным деинсталлятором, затем поиск и удаление остатков (папки данных и кэшей,
    /// ключи реестра, ярлыки, службы, задачи, правила брандмауэра) и связанных компонентов.
    /// </summary>
    public sealed partial class Dashboard
    {
        List<PcRow> _dxProg;
        bool _dxProgBusy;
        readonly List<UIElement> _dxProgOnly = new List<UIElement>();
        readonly List<UIElement> _dxLeftOnly = new List<UIElement>();

        // удаление с остатками: 0 — список программ, 1 — ждём деинсталлятор, 2 — ищем остатки,
        // 3 — чек-лист остатков, 4 — удаляем отмеченное
        int _dxProgStage, _dxShownStage = -1;
        PcRow _dxLeftProg;
        AppCleanup.Snapshot _dxLeftSnap;
        List<LeftoverItem> _dxLeft;
        string _dxLeftNote = "";
        bool _dxLeftBusy;

        GridColumn[] DxProgColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Название", "Name"), Width = 360, Min = 120, Text = delegate(object o) { return ((PcRow)o).Name; }, Color = delegate(object o) { return Theme.TextHi; } },
                new GridColumn { Title = Lang.S("Версия", "Version"), Width = 130, Min = 50, Text = delegate(object o) { return ((PcRow)o).Ver; } },
                new GridColumn { Title = Lang.S("Издатель", "Publisher"), Width = 240, Min = 70, Text = delegate(object o) { return ((PcRow)o).Module; } },
                new GridColumn { Title = Lang.S("Размер", "Size"), Width = 100, Min = 50, Right = true,
                    Text = delegate(object o) { double ms = ((PcRow)o).Ms; return ms > 0 ? DiskMap.Fmt((long)ms) : "—"; },
                    Compare = delegate(object a, object b) { return ((PcRow)a).Ms.CompareTo(((PcRow)b).Ms); } },
                new GridColumn { Title = Lang.S("Установлена", "Installed"), Width = 120, Min = 60,
                    Text = delegate(object o) { DateTime t = ((PcRow)o).Time; return t.Ticks == 0 ? "—" : t.ToString("dd.MM.yyyy", CultureInfo.CurrentCulture); },
                    Compare = delegate(object a, object b) { return ((PcRow)a).Time.CompareTo(((PcRow)b).Time); } },
                new GridColumn { Title = Lang.S("Для кого", "For"), Width = 160, Min = 60, Flex = true, Text = delegate(object o) { return ((PcRow)o).Kind; } }
            };
        }

        /// <summary>Столбцы чек-листа остатков: галочка, тип, что, где, размер, почему своё.</summary>
        GridColumn[] DxLeftColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Удалить", "Delete"), Width = 84, Min = 60, Text = delegate(object o) { return ((PcRow)o).Checked ? Lang.S("Да", "Yes") : Lang.S("Нет", "No"); },
                    Check = delegate(object o) { return ((PcRow)o).Checked; } },
                new GridColumn { Title = Lang.S("Тип", "Type"), Width = 170, Min = 80, Text = delegate(object o) { return ((PcRow)o).Kind; } },
                new GridColumn { Title = Lang.S("Что", "Item"), Width = 260, Min = 100, Flex = true, Text = delegate(object o) { return ((PcRow)o).Name; }, Color = delegate(object o) { return ((PcRow)o).Code == "related" ? Theme.BattMidColor : Theme.TextHi; } },
                new GridColumn { Title = Lang.S("Где", "Location"), Width = 440, Min = 140, Flex = true, Text = delegate(object o) { return ((PcRow)o).Path; }, Color = delegate(object o) { return Theme.TextLabel; } },
                new GridColumn { Title = Lang.S("Размер", "Size"), Width = 90, Min = 50, Right = true,
                    Text = delegate(object o) { double ms = ((PcRow)o).Ms; return ms > 0 ? DiskMap.Fmt((long)ms) : "—"; },
                    Compare = delegate(object a, object b) { return ((PcRow)a).Ms.CompareTo(((PcRow)b).Ms); } },
                new GridColumn { Title = Lang.S("Почему своё", "Why ours"), Width = 320, Min = 100, Flex = true, Text = delegate(object o) { return ((PcRow)o).Detail; }, Color = delegate(object o) { return Theme.TextMid; } }
            };
        }

        void DxProgLoad()
        {
            if (_dxProgBusy) return;
            _dxProgBusy = true;
            DxStatus();
            DxAsync(delegate { return InstalledApps.Read(); }, delegate(object o)
            {
                _dxProgBusy = false;
                _dxProg = o as List<PcRow> ?? new List<PcRow>();
                if (_dxMode == 14) DxFill();
            });
        }

        /// <summary>Строки чек-листа остатков по текущему списку _dxLeft.</summary>
        List<PcRow> DxLeftRows()
        {
            var l = new List<PcRow>();
            if (_dxLeft == null) return l;
            for (int i = 0; i < _dxLeft.Count; i++)
            {
                LeftoverItem it = _dxLeft[i];
                var r = new PcRow();
                r.Count = i;
                r.Name = it.Name;
                r.Kind = it.KindText;
                r.Path = it.Path;
                r.Detail = it.Why;
                r.Ms = it.Bytes;
                r.Checked = it.Checked;
                r.Code = it.Kind;
                r.Severity = it.IsRelated ? 1 : 0;
                l.Add(r);
            }
            return l;
        }

        void DxLeftCheck(PcRow r)
        {
            if (r == null || _dxLeft == null || _dxProgStage != 3) return;
            if (r.Count < 0 || r.Count >= _dxLeft.Count) return;
            LeftoverItem it = _dxLeft[r.Count];
            it.Checked = !it.Checked;
            r.Checked = it.Checked;
            if (_dx != null) _dx.Refilter();
            DxStatus();
            DxDetails();
        }

        void DxLeftToggle()
        {
            PcRow r = DxSelected();
            if (r == null || _dxMode != 14 || _dxProgStage != 3)
            {
                DarkDialog.Show(_win, Lang.S("Отметьте позицию галочкой в столбце «Удалить».", "Tick an item in the “Delete” column."),
                    Lang.S("Удаление программы", "Uninstalling a program"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            DxLeftCheck(r);
        }

        void DxProgUninstall()
        {
            PcRow r = DxSelected();
            if (r == null || _dxMode != 14 || _dxProgStage != 0)
            {
                DarkDialog.Show(_win, Lang.S("Выберите программу в списке.", "Select a program in the list."), Lang.S("Установленные программы", "Installed programs"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            // защита от попытки удалить сам виджет
            string own = AppPaths.AppDir.TrimEnd('\\');
            string dir = AppCleanup.InstallDirOf(r);
            if (dir.Length > 0 && (string.Equals(dir, own, StringComparison.OrdinalIgnoreCase)
                || own.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase)
                || dir.StartsWith(own + "\\", StringComparison.OrdinalIgnoreCase)))
            {
                DarkDialog.Show(_win, Lang.S("Это сама программа SysWidget — удалять её отсюда нельзя.", "This is SysWidget itself — it cannot be removed from here."),
                    Lang.S("Установленные программы", "Installed programs"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string msg = Lang.S("Удалить программу «", "Remove the program “") + r.Name + Lang.S("»?\n\nЗапустится её штатный деинсталлятор: он покажет своё окно и, если нужно, запросит права. После удаления виджет найдёт остатки — папки установки и данных (кэши, логи, сохранения), ключи реестра, ярлыки, службы, задачи, правила брандмауэра — и связанные компоненты, поставленные вместе с ней. Удаление остатков — только после вашего подтверждения в чек-листе.",
                "?\n\nIts own uninstaller will start: it shows its own window and asks for rights if needed. When it finishes, the widget will find leftovers — install and data folders (caches, logs, saves), registry keys, shortcuts, services, tasks, firewall rules — and related components installed with it. Leftovers are deleted only after you confirm the checklist.");
            if (DarkDialog.Show(_win, msg, Lang.S("Установленные программы", "Installed programs"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

            _dxProgStage = 1;
            _dxLeftProg = r;
            _dxLeft = null;
            _dxLeftSnap = null;
            _dxLeftNote = Lang.S("готовлю удаление…", "preparing…");
            _dxLeftBusy = true;
            DxMark();
            DxFill();

            PcRow target = r;
            DxAsync(delegate { return AppCleanup.TakeSnapshot(target); }, delegate(object o)
            {
                _dxLeftSnap = o as AppCleanup.Snapshot;
                Process proc;
                string err = InstalledApps.Uninstall(target, out proc);
                if (err != null)
                {
                    _dxProgStage = 0; _dxLeftBusy = false; _dxLeftNote = "";
                    DxMark(); DxFill();
                    DarkDialog.Show(_win, Lang.S("Не удалось запустить деинсталлятор:\n", "Could not start the uninstaller:\n") + err,
                        Lang.S("Установленные программы", "Installed programs"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                ActionLog.Add(0, Lang.S("Запущено удаление программы: ", "Uninstall started: ") + target.Name);
                _dxLeftNote = Lang.S("идёт удаление «", "uninstalling “") + target.Name + Lang.S("»… дождитесь закрытия окна деинсталлятора", "”… wait for the uninstaller window to close");
                DxStatus();
                AppCleanup.Snapshot snap = _dxLeftSnap;
                var win = _win;
                if (win == null) return;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    bool removed = AppCleanup.WaitUninstaller(target, proc, snap != null ? snap.InstallDir : "");
                    if (!removed)
                    {
                        win.Dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (_dxLeftProg != target) return;
                            _dxProgStage = 0; _dxLeftBusy = false;
                            _dxLeftNote = Lang.S("удаление «", "uninstalling “") + target.Name + Lang.S("» отменено или не завершено", "” was cancelled or not completed");
                            DxMark(); _dxProg = null; DxProgLoad();
                        }));
                        return;
                    }
                    win.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (_dxLeftProg != target) return;
                        _dxProgStage = 2;
                        _dxLeftNote = Lang.S("ищу остатки «", "searching leftovers of “") + target.Name + Lang.S("»…", "”…");
                        DxMark(); DxFill();
                    }));
                    List<LeftoverItem> items = AppCleanup.Scan(target, snap);
                    win.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (_dxLeftProg != target) return;
                        _dxLeft = items;
                        _dxProgStage = 3; _dxLeftBusy = false;
                        _dxLeftNote = "";
                        DxMark(); DxFill();
                    }));
                });
            });
        }

        /// <summary>Удалить отмеченные в чек-листе остатки и связанные компоненты.</summary>
        void DxLeftRun()
        {
            if (_dxLeft == null || _dxLeftBusy || _dxProgStage != 3) return;
            int n = 0, rel = 0; long total = 0;
            var sel = new List<LeftoverItem>();
            foreach (LeftoverItem it in _dxLeft)
            {
                if (!it.Checked) continue;
                n++; total += it.Bytes; if (it.IsRelated) rel++;
                sel.Add(it);
            }
            if (n == 0)
            {
                DarkDialog.Show(_win, Lang.S("Ничего не отмечено: поставьте галочки в столбце «Удалить».", "Nothing is ticked: tick items in the “Delete” column."),
                    Lang.S("Удаление программы", "Uninstalling a program"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string msg = Lang.S("Удалить отмеченное (", "Delete the selected (") + n + (total > 0 ? Lang.S("), около ", "), about ") + DiskMap.Fmt(total) : ")") + "?\n\n"
                + (rel > 0 ? Lang.S("Связанные программы (", "Related programs (") + rel + Lang.S(") будут удалены их штатными деинсталляторами — для них может появиться запрос прав.", ") will be removed by their own uninstallers — they may ask for rights.") + "\n\n" : "")
                + Lang.S("Папки и файлы удаляются безвозвратно. Перед удалением ключей реестра сохраняется резервная копия в папку данных SysWidget (backup). Для системных мест (Program Files, службы, HKLM) один раз может быть запрошены права администратора.",
                         "Folders and files are deleted permanently. Registry keys are backed up to the SysWidget data folder (backup) before deletion. System locations (Program Files, services, HKLM) may ask for administrator rights once.");
            if (DarkDialog.Show(_win, msg, Lang.S("Удаление остатков", "Delete leftovers"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

            _dxLeftBusy = true;
            _dxProgStage = 4;
            _dxLeftNote = Lang.S("удаляю…", "deleting…");
            DxMark(); DxFill();
            string progName = _dxLeftProg != null ? _dxLeftProg.Name : "";
            var win = _win;
            Action<string> progress = delegate(string note)
            {
                if (win == null) return;
                win.Dispatcher.BeginInvoke(new Action(delegate
                {
                    _dxLeftNote = note;
                    if (_dxMode == 14 && _dxProgStage == 4) DxStatus();
                }));
            };
            DxAsync(delegate { return (object)AppCleanup.Clean(sel, progress); }, delegate(object o)
            {
                _dxLeftBusy = false;
                var res = o as CleanResult;
                string summary;
                if (res == null) summary = Lang.S("очистка не удалась — подробности в error.log", "cleanup failed — see error.log");
                else
                {
                    summary = Lang.S("удалено: ", "deleted: ") + res.Deleted + Lang.S(", не удалось: ", ", failed: ") + res.Failed
                        + (res.Freed > 0 ? Lang.S(", освобождено ", ", freed ") + DiskMap.Fmt(res.Freed) : "")
                        + (res.RelatedDone + res.RelatedFailed > 0 ? Lang.S("; связанных программ удалено: ", "; related programs removed: ") + res.RelatedDone : "");
                }
                _dxLeftNote = summary;
                if (res != null)
                {
                    ActionLog.Add(0, Lang.S("Диагностика: удаление программы ", "Diagnostics: uninstalled ") + progName + Lang.S(" с остатками — ", " with leftovers — ") + summary);
                    string extra = "";
                    int shown = 0;
                    foreach (string e in res.Errors)
                    {
                        if (shown >= 8) { extra += "\n…"; break; }
                        extra += "\n• " + e; shown++;
                    }
                    DarkDialog.Show(_win, Lang.S("Очистка завершена.\n\n", "Cleanup finished.\n\n") + summary + extra
                        + (res.Failed > 0 ? "\n\n" + Lang.S("Неудалённое осталось на диске (занято другой программой или нет прав).", "Failed items remain on disk (in use by another program or no rights).") : ""),
                        Lang.S("Удаление остатков", "Delete leftovers"), MessageBoxButton.OK, MessageBoxImage.Information);
                }
                _dxProgStage = 0;
                _dxLeft = null; _dxLeftSnap = null; _dxLeftProg = null;
                DxMark(); _dxProg = null; DxProgLoad();
            });
        }

        /// <summary>Оставить остатки как есть и вернуться к списку программ.</summary>
        void DxLeftLeave()
        {
            if (_dxProgStage != 3) return;
            _dxProgStage = 0;
            _dxLeft = null; _dxLeftSnap = null; _dxLeftProg = null;
            _dxLeftNote = Lang.S("остатки оставлены", "leftovers kept");
            DxMark(); _dxProg = null; DxProgLoad();
        }

        void DxProgFolder()
        {
            PcRow r = DxSelected();
            string d = r == null || _dxMode != 14 ? "" : InstalledApps.Folder(r);
            if (d.Length == 0)
            {
                DarkDialog.Show(_win, r == null ? Lang.S("Выберите программу в списке.", "Select a program in the list.") : Lang.S("У этой программы нет известной папки.", "This program has no known folder."),
                    Lang.S("Установленные программы", "Installed programs"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            try { Process.Start("explorer.exe", "\"" + d + "\""); }
            catch (Exception ex) { ErrorLog.Write("explorer", ex); }
        }

        string DxProgStatus()
        {
            double total = 0; int n = 0;
            if (_dxProg != null) foreach (PcRow r in _dxProg) { n++; total += r.Ms; }
            string s = "";
            if (total > 0) s = Lang.S("размер по данным установщиков: ", "size per the installers: ") + DiskMap.Fmt((long)total);
            return s;
        }

        void DxProgDetails(PcRow r)
        {
            if (_dxMode == 14 && _dxProgStage >= 2 && r != null)
            {
                DxLeftDetails(r);
                return;
            }
            DetLine(_dxDetL, Lang.S("Программа", "Program"), r.Name, cHi);
            if (r.Module.Length > 0) DetLine(_dxDetL, Lang.S("Издатель", "Publisher"), r.Module, cLabel);
            DetLine(_dxDetL, Lang.S("Версия", "Version"), r.Ver.Length > 0 ? r.Ver : "—", cLabel);
            DetLine(_dxDetL, Lang.S("Установлена", "Installed"), r.Time.Ticks == 0 ? "—" : r.Time.ToString("dd.MM.yyyy"), cMid);
            string folder = InstalledApps.Folder(r);
            if (folder.Length > 0) DetLine(_dxDetR, Lang.S("Папка", "Folder"), DxClip(folder, 200), cLabel);
            if (r.Ms > 0) DetLine(_dxDetR, Lang.S("Размер", "Size"), DiskMap.Fmt((long)r.Ms), cLabel);
            if (r.Hint.Length > 0) DetLine(_dxDetR, Lang.S("Сайт", "Web"), DxClip(r.Hint, 160), cMid);
            DetLine(_dxDetR, Lang.S("Что сделать", "What to do"), Lang.S("«Удалить…» запускает штатный деинсталлятор программы, затем находит и предлагает удалить остатки и связанные компоненты.", "“Uninstall…” starts the program's own uninstaller, then finds and offers to delete leftovers and related components."), cAccent);
        }

        void DxLeftDetails(PcRow r)
        {
            if (_dxLeft == null || r.Count < 0 || r.Count >= _dxLeft.Count) return;
            LeftoverItem it = _dxLeft[r.Count];
            DetLine(_dxDetL, it.KindText, it.Name, it.IsRelated ? Theme.BattMidColor : cHi);
            DetLine(_dxDetL, Lang.S("Где", "Location"), DxClip(it.Path, 260), cLabel);
            if (it.Bytes > 0) DetLine(_dxDetL, Lang.S("Размер", "Size"), DiskMap.Fmt(it.Bytes), cLabel);
            DetLine(_dxDetR, Lang.S("Почему своё", "Why ours"), it.Why, cMid);
            if (it.IsRelated)
            {
                PcRow p = it.Prog;
                DetLine(_dxDetR, Lang.S("Издатель", "Publisher"), (p.Module.Length > 0 ? p.Module : "—") + (p.Ver.Length > 0 ? " · " + p.Ver : ""), cLabel);
                DetLine(_dxDetR, Lang.S("Что сделать", "What to do"), Lang.S("Будет удалена штатным деинсталлятором программы (может спросить права). Галочка — удалять ли её вместе с основной программой.", "Will be removed by its own uninstaller (may ask for rights). The tick decides whether to remove it with the main program."), cAccent);
            }
            else
            {
                DetLine(_dxDetR, Lang.S("Что сделать", "What to do"), it.NeedAdmin
                    ? Lang.S("Для удаления нужны права администратора (один запрос). Галочка включает позицию в удаление.", "Needs administrator rights to delete (one prompt). The tick includes the item.")
                    : Lang.S("Удаляется без прав администратора. Галочка включает позицию в удаление.", "Deleted without administrator rights. The tick includes the item."), cAccent);
            }
        }
    }
}
