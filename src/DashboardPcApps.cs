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
    /// «Диагностика → Программы» (режим 14): список из реестра,
    /// удаление штатным деинсталлятором, затем поиск и удаление остатков (папки данных и кэшей,
    /// ключи реестра, ярлыки, службы, задачи, правила брандмауэра).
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
        string _dxLeftScope = "";      // чья программа (или список имён при пакетном удалении) — для журнала действий
        bool _dxLeftBusy;

        GridColumn[] DxProgColumns()
        {
            return new GridColumn[]
            {
                // галочка для пакетного удаления: отметить несколько программ и нажать «Удалить отмеченные»
                new GridColumn { Title = Lang.S("Удалить", "Uninstall"), Width = 92, Min = 60,
                    Text = delegate(object o) { return ((PcRow)o).Checked ? Lang.S("Да", "Yes") : Lang.S("Нет", "No"); },
                    Check = delegate(object o) { return ((PcRow)o).Checked; },
                    Color = delegate(object o) { return ((PcRow)o).Checked ? Theme.WarnColor : Theme.TextLabel; } },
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
                new GridColumn { Title = Lang.S("Что", "Item"), Width = 260, Min = 100, Flex = true, Text = delegate(object o) { return ((PcRow)o).Name; }, Color = delegate(object o) { return Theme.TextHi; } },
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
                if (_dxMode == DxMode.Programs) DxFill();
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
            if (r == null || _dxMode != DxMode.Programs || _dxProgStage != 3)
            {
                DarkDialog.Show(_win, Lang.S("Отметьте позицию галочкой в столбце «Удалить».", "Tick an item in the “Delete” column."),
                    Lang.S("Удаление программы", "Uninstalling a program"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            DxLeftCheck(r);
        }

        /// <summary>Программа — сам SysWidget (его папка совпадает с папкой виджета): удалять нельзя.</summary>
        bool DxProgIsOwn(PcRow r)
        {
            if (r == null) return false;
            string own = AppPaths.AppDir.TrimEnd('\\');
            string dir = AppCleanup.InstallDirOf(r);
            return dir.Length > 0 && (string.Equals(dir, own, StringComparison.OrdinalIgnoreCase)
                || own.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase)
                || dir.StartsWith(own + "\\", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Галочка в столбце «Удалить» (и двойной щелчок по строке) в списке установленных программ.</summary>
        void DxProgCheck(PcRow r)
        {
            if (r == null || _dxMode != DxMode.Programs || _dxProgStage != 0) return;
            if (DxProgIsOwn(r))
            {
                DarkDialog.Show(_win, Lang.S("Это сама программа SysWidget — отметить её к удалению нельзя.", "This is SysWidget itself — it cannot be marked for removal."),
                    Lang.S("Установленные программы", "Installed programs"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            r.Checked = !r.Checked;
            if (_dx != null) _dx.Refilter();
            DxStatus();
            DxDetails();
        }

        void DxProgToggle()
        {
            PcRow r = DxSelected();
            if (r != null) DxProgCheck(r);
        }

        void DxProgUninstall()
        {
            PcRow r = DxSelected();
            if (r == null || _dxMode != DxMode.Programs || _dxProgStage != 0)
            {
                DarkDialog.Show(_win, Lang.S("Выберите программу в списке.", "Select a program in the list."), Lang.S("Установленные программы", "Installed programs"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            // защита от попытки удалить сам виджет
            if (DxProgIsOwn(r))
            {
                DarkDialog.Show(_win, Lang.S("Это сама программа SysWidget — удалять её отсюда нельзя.", "This is SysWidget itself — it cannot be removed from here."),
                    Lang.S("Установленные программы", "Installed programs"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string cmdShown = r.Path ?? "";
            if (cmdShown.Length > 600) cmdShown = cmdShown.Substring(0, 600) + "…";
            string msg = Lang.S("Удалить программу «", "Remove the program “") + r.Name + Lang.S("»?\n\nЗапустится её штатный деинсталлятор — без прав администратора (если ему нужны права, Windows покажет запрос UAC). Он откроет своё окно. После удаления виджет найдёт остатки — папки установки и данных (кэши, логи, сохранения), ключи реестра, ярлыки, службы, задачи, правила брандмауэра. Удаление остатков — только после вашего подтверждения в чек-листе.",
                "?\n\nIts own uninstaller will start — without administrator rights (if it needs them, Windows will show a UAC prompt). It opens its own window. When it finishes, the widget will find leftovers — install and data folders (caches, logs, saves), registry keys, shortcuts, services, tasks, firewall rules. Leftovers are deleted only after you confirm the checklist.")
                + "\n\n" + Lang.S("Команда деинсталлятора:\n", "Uninstaller command:\n") + cmdShown;
            if (string.Equals(r.RegHive, "HKCU", StringComparison.OrdinalIgnoreCase))
                msg += "\n\n" + Lang.S("Запись пользователя (HKCU) — может быть создана любой программой от вашего имени.",
                                        "A per-user record (HKCU) — any program can create it under your account.");
            if (DarkDialog.Show(_win, msg, Lang.S("Установленные программы", "Installed programs"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

            _dxProgStage = 1;
            _dxLeftProg = r;
            _dxLeft = null;
            _dxLeftSnap = null;
            _dxLeftNote = Lang.S("готовлю удаление…", "preparing…");
            _dxLeftScope = r.Name;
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
                    _dxProgStage = 0; _dxLeftBusy = false; _dxLeftNote = ""; _dxLeftScope = "";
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
                            _dxProgStage = 0; _dxLeftBusy = false; _dxLeftScope = "";
                            _dxLeftNote = Lang.S("удаление «", "uninstalling “") + target.Name + Lang.S("» отменено или не завершено", "” was cancelled or not completed");
                            DxMark(); _dxProg = null; DxProgLoad();
                            if (InstalledApps.IsClickToRun(target))
                                DarkDialog.Show(win, Lang.S("Office не завершил удаление компонента «", "Office did not finish removing “") + target.Name
                                    + Lang.S("».\n\nЗакройте все программы Office (Word, Excel, Outlook, Project, Visio) и повторите. Если удаление снова не идёт — удалите компонент вручную: Параметры → Приложения → Установленные приложения (или Панель управления → Программы и компоненты).",
                                        "”.\n\nClose all Office apps (Word, Excel, Outlook, Project, Visio) and try again. If it still does not proceed, remove the component manually: Settings → Apps → Installed apps (or Control Panel → Programs and Features)."),
                                    Lang.S("Удаление программы", "Uninstalling a program"), MessageBoxButton.OK, MessageBoxImage.Warning);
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

        // ------------------------------------------------------------ пакетное удаление

        /// <summary>
        /// Удалить несколько отмеченных программ: деинсталляторы запускаются по очереди (у каждого своё окно),
        /// затем остатки всех удалённых собираются в один общий чек-лист (этап 3).
        /// </summary>
        void DxProgUninstallSelected()
        {
            if (_dxMode != DxMode.Programs || _dxProgStage != 0) return;
            var sel = new List<PcRow>();
            if (_dxProg != null) foreach (PcRow r in _dxProg) if (r.Checked) sel.Add(r);
            if (sel.Count == 0)
            {
                DarkDialog.Show(_win, Lang.S("Ничего не отмечено: поставьте галочки в столбце «Удалить» у нужных программ (или выберите одну и нажмите «Удалить…»).",
                    "Nothing is ticked: tick the programs in the “Uninstall” column (or select one and press “Uninstall…”)."),
                    Lang.S("Установленные программы", "Installed programs"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var names = new List<string>();
            for (int i = 0; i < sel.Count && i < 15; i++) names.Add("• " + sel[i].Name);
            if (sel.Count > 15) names.Add("…");
            string msg = Lang.S("Удалить отмеченные программы (", "Remove the selected programs (") + sel.Count + Lang.S(")?\n\n", ")?\n\n")
                + string.Join("\n", names.ToArray()) + "\n\n"
                + Lang.S("Штатные деинсталляторы запустятся по очереди: у каждой программы откроется своё окно — пройдите его до конца и закройте, прежде чем начнётся следующая. Отменённые (закрытые без удаления) программы останутся. После удаления виджет найдёт остатки всех удалённых программ и покажет один общий чек-лист — удаление остатков только после вашего подтверждения.",
                    "The programs' own uninstallers will start one after another: each opens its own window — finish and close it before the next starts. Cancelled uninstallers leave the program in place. Afterwards the widget will find leftovers of all removed programs and show one combined checklist — leftovers are deleted only after your confirmation.");
            if (DarkDialog.Show(_win, msg, Lang.S("Установленные программы", "Installed programs"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

            _dxLeft = null;
            _dxLeftSnap = null;
            _dxLeftProg = null;
            _dxLeftScope = "";
            _dxLeftNote = Lang.S("готовлю удаление…", "preparing…");
            _dxLeftBusy = true;
            _dxProgStage = 1;
            DxMark(); DxFill();
            Window win = _win;
            if (win == null) return;
            ThreadPool.QueueUserWorkItem(delegate { DxProgBatchWork(win, sel); });
        }

        /// <summary>Строка прогресса пакетного удаления: обновляет подпись в статусе/по центру (из любого потока).</summary>
        void DxProgNote(Window win, string text)
        {
            if (win == null) return;
            win.Dispatcher.BeginInvoke(new Action(delegate
            {
                _dxLeftNote = text;
                if (_dxMode == DxMode.Programs && _dxProgStage != 0 && _dxProgStage != 3) DxStatus();
            }));
        }

        /// <summary>Фоновый поток пакетного удаления: по очереди снимок → деинсталлятор → ожидание → поиск остатков.</summary>
        void DxProgBatchWork(Window win, List<PcRow> targets)
        {
            var combined = new List<LeftoverItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var removed = new List<string>();
            var kept = new List<string>();
            var failed = new List<string>();
            int total = targets.Count;
            for (int i = 0; i < total; i++)
            {
                PcRow target = targets[i];
                string step = " (" + (i + 1).ToString(CultureInfo.InvariantCulture) + " " + Lang.S("из", "of") + " " + total.ToString(CultureInfo.InvariantCulture) + ")";
                DxProgNote(win, Lang.S("удаление «", "uninstalling “") + target.Name + Lang.S("»", "”") + step
                    + Lang.S("… дождитесь закрытия окна деинсталлятора", "… wait for the uninstaller window to close"));
                AppCleanup.Snapshot snap = null;
                try { snap = AppCleanup.TakeSnapshot(target); } catch { }
                Process proc = null;
                string err = null;
                try { err = InstalledApps.Uninstall(target, out proc); }
                catch (Exception ex) { err = ex.Message; }
                if (err != null)
                {
                    failed.Add(target.Name + Lang.S(" — не запустился деинсталлятор: ", " — uninstaller did not start: ") + err);
                    continue;
                }
                ActionLog.Add(0, Lang.S("Запущено удаление программы: ", "Uninstall started: ") + target.Name);
                bool ok = false;
                try { ok = AppCleanup.WaitUninstaller(target, proc, snap != null ? snap.InstallDir : ""); } catch { }
                if (!ok) { kept.Add(target.Name); continue; }
                removed.Add(target.Name);
                DxProgNote(win, Lang.S("ищу остатки «", "searching leftovers of “") + target.Name + Lang.S("»", "”") + step + "…");
                List<LeftoverItem> items = null;
                try { items = AppCleanup.Scan(target, snap); } catch { }
                if (items == null) continue;
                foreach (LeftoverItem it in items)
                {
                    string key = (it.Kind ?? "") + "|" + (it.Path ?? "") + "|" + (it.Name ?? "");
                    if (seen.Add(key)) combined.Add(it);
                }
            }
            win.Dispatcher.BeginInvoke(new Action(delegate { DxProgBatchDone(combined, removed, kept, failed, total); }));
        }

        /// <summary>Итог пакетного удаления: общий чек-лист остатков (этап 3) или возврат к списку с итоговым диалогом.</summary>
        void DxProgBatchDone(List<LeftoverItem> combined, List<string> removed, List<string> kept, List<string> failed, int total)
        {
            if (_win == null) return;
            _dxLeftBusy = false;
            var names = new List<string>(removed);
            names.AddRange(kept);
            _dxLeftScope = string.Join(", ", names.ToArray());
            ActionLog.Add(0, Lang.S("Диагностика: пакетное удаление программ — удалено ", "Diagnostics: batch uninstall — removed ") + removed.Count
                + Lang.S(" из ", " of ") + total + Lang.S(", отменено ", ", cancelled ") + kept.Count + Lang.S(", ошибок ", ", failed ") + failed.Count);

            // пользователь ушёл в другой раздел, пока шли деинсталляторы: просто возвращаем режим в исходное состояние
            if (_dxMode != DxMode.Programs || _dxProgStage != 1)
            {
                _dxProgStage = 0;
                _dxLeft = null; _dxLeftSnap = null; _dxLeftProg = null; _dxLeftScope = "";
                _dxLeftNote = "";
                _dxProg = null;
                return;
            }

            string summary = Lang.S("Удалено программ: ", "Programs removed: ") + removed.Count + Lang.S(" из ", " of ") + total + ".";
            if (kept.Count > 0) summary += "\n" + Lang.S("Не завершено (деинсталлятор закрыт или не закончил удаление): ", "Not completed (uninstaller closed or did not finish removing): ") + string.Join(", ", kept.ToArray());
            if (failed.Count > 0) summary += "\n" + Lang.S("Не удалось: ", "Failed: ") + string.Join("; ", failed.ToArray());

            if (combined.Count > 0)
            {
                _dxLeft = combined;
                _dxLeftProg = null;
                _dxLeftNote = "";
                _dxProgStage = 3;
                DxMark(); DxFill();
                DarkDialog.Show(_win, summary + "\n\n" + Lang.S("Найдены остатки удалённых программ — отметьте нужное в чек-листе и нажмите «Удалить отмеченное».",
                    "Leftovers of the removed programs were found — tick what you need in the checklist and press “Delete selected”."),
                    Lang.S("Удаление программ", "Uninstalling programs"), MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                _dxLeft = null;
                _dxProgStage = 0;
                _dxLeftNote = Lang.S("удалено программ: ", "programs removed: ") + removed.Count + Lang.S(" из ", " of ") + total;
                DxMark(); _dxProg = null; DxProgLoad();
                DarkDialog.Show(_win, summary + (removed.Count > 0 ? "\n\n" + Lang.S("Остатков не найдено.", "No leftovers found.") : ""),
                    Lang.S("Удаление программ", "Uninstalling programs"), MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        /// <summary>Удалить отмеченные в чек-листе остатки.</summary>
        void DxLeftRun()
        {
            if (_dxLeft == null || _dxLeftBusy || _dxProgStage != 3) return;
            int n = 0; long total = 0;
            var sel = new List<LeftoverItem>();
            foreach (LeftoverItem it in _dxLeft)
            {
                if (!it.Checked) continue;
                n++; total += it.Bytes;
                sel.Add(it);
            }
            if (n == 0)
            {
                DarkDialog.Show(_win, Lang.S("Ничего не отмечено: поставьте галочки в столбце «Удалить».", "Nothing is ticked: tick items in the “Delete” column."),
                    Lang.S("Удаление программы", "Uninstalling a program"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string msg = Lang.S("Удалить отмеченное (", "Delete the selected (") + n + (total > 0 ? Lang.S("), около ", "), about ") + DiskMap.Fmt(total) : ")") + "?\n\n"
                + Lang.S("Папки и файлы удаляются безвозвратно. Перед удалением ключей и значений реестра сохраняется резервная копия в папку данных SysWidget (backup); если копию сохранить не удалось, этот ключ не удаляется. ",
                         "Folders and files are deleted permanently. Registry keys and values are backed up to the SysWidget data folder (backup) before deletion; if the backup could not be saved, that key is not deleted.");
            if (DarkDialog.Show(_win, msg, Lang.S("Удаление остатков", "Delete leftovers"), MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

            _dxLeftBusy = true;
            _dxProgStage = 4;
            _dxLeftNote = Lang.S("удаляю…", "deleting…");
            DxMark(); DxFill();
            string progName = _dxLeftScope.Length > 0 ? _dxLeftScope : (_dxLeftProg != null ? _dxLeftProg.Name : "");
            var win = _win;
            Action<string> progress = delegate(string note)
            {
                if (win == null) return;
                win.Dispatcher.BeginInvoke(new Action(delegate
                {
                    _dxLeftNote = note;
                    if (_dxMode == DxMode.Programs && _dxProgStage == 4) DxStatus();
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
                        + (res.Freed > 0 ? Lang.S(", освобождено ", ", freed ") + DiskMap.Fmt(res.Freed) : "");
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
                _dxLeft = null; _dxLeftSnap = null; _dxLeftProg = null; _dxLeftScope = "";
                DxMark(); _dxProg = null; DxProgLoad();
            });
        }

        /// <summary>Оставить остатки как есть и вернуться к списку программ.</summary>
        void DxLeftLeave()
        {
            if (_dxProgStage != 3) return;
            _dxProgStage = 0;
            _dxLeft = null; _dxLeftSnap = null; _dxLeftProg = null; _dxLeftScope = "";
            _dxLeftNote = Lang.S("остатки оставлены", "leftovers kept");
            DxMark(); _dxProg = null; DxProgLoad();
        }

        void DxProgFolder()
        {
            PcRow r = DxSelected();
            string d = r == null || _dxMode != DxMode.Programs ? "" : InstalledApps.Folder(r);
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
            if (_dxMode == DxMode.Programs && _dxProgStage >= 2 && r != null)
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
            DetLine(_dxDetR, Lang.S("Что сделать", "What to do"), Lang.S("«Удалить…» запускает штатный деинсталлятор программы, затем находит и предлагает удалить остатки. Для нескольких программ: галочка в столбце «Удалить» (двойной щелчок по строке — то же) и кнопка «Удалить отмеченные».", "“Uninstall…” starts the program's own uninstaller, then finds and offers to delete leftovers. For several programs: the tick in the “Uninstall” column (a double-click on the row does the same) and the “Uninstall selected” button."), cAccent);
        }

        void DxLeftDetails(PcRow r)
        {
            if (_dxLeft == null || r.Count < 0 || r.Count >= _dxLeft.Count) return;
            LeftoverItem it = _dxLeft[r.Count];
            DetLine(_dxDetL, it.KindText, it.Name, cHi);
            DetLine(_dxDetL, Lang.S("Где", "Location"), DxClip(it.Path, 260), cLabel);
            if (it.Bytes > 0) DetLine(_dxDetL, Lang.S("Размер", "Size"), DiskMap.Fmt(it.Bytes), cLabel);
            DetLine(_dxDetR, Lang.S("Почему своё", "Why ours"), it.Why, cMid);
            DetLine(_dxDetR, Lang.S("Что сделать", "What to do"), Lang.S("Галочка включает позицию в удаление.", "The tick includes the item."), cAccent);
        }
    }
}
