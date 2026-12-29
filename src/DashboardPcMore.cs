// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace SysWidget
{
    /// <summary>Вкладка «Диагностика», режимы 9–13: «Здоровье дисков», «Занято на диске» (включая дубликаты), «USB и устройства», «Обновления», «Очистка диска».</summary>
    public sealed partial class Dashboard
    {
        List<PcRow> _dxHealth, _dxSpace, _dxUsb, _dxDupRows;
        TextBlock _dxDupBtnText;
        bool _dxDupView, _dxDupAfterScan;
        DispatcherTimer _dxDupTimer;
        bool _dxHealthBusy, _dxUsbBusy;
        DispatcherTimer _dxScanTimer;
        readonly List<UIElement> _dxSpaceOnly = new List<UIElement>();
        readonly List<UIElement> _dxDupOnly = new List<UIElement>();      // кнопки вида дубликатов в «Занято на диске»

        // ------------------------------------------------------------ столбцы

        static string DxTime(DateTime t) { return t.Ticks == 0 ? "—" : t.ToString("dd.MM.yyyy HH:mm", CultureInfo.CurrentCulture); }

        GridColumn[] DxColumns2(int mode)
        {
            if (mode == DxMode.Assistant) return DxAsstColumns();
            if (mode == DxMode.Programs) return _dxProgStage == 3 ? DxLeftColumns() : DxProgColumns();
            if (mode == DxMode.Health)
                return new GridColumn[]
                {
                    new GridColumn { Title = Lang.S("Проверка", "Check"), Width = 280, Min = 100, Text = delegate(object o) { return ((PcRow)o).Name; }, Color = delegate(object o) { return Theme.TextHi; } },
                    new GridColumn { Title = Lang.S("Состояние", "Status"), Width = 110, Min = 60, Text = delegate(object o) { return ((PcRow)o).Kind; },
                        Color = delegate(object o) { int s = ((PcRow)o).Severity; return s == 0 ? Theme.OkColor : s == 1 ? Theme.BattMidColor : s == 2 ? Theme.WarnColor : Theme.TextLabel; },
                        Compare = delegate(object a, object b) { return DxSevKey((PcRow)a).CompareTo(DxSevKey((PcRow)b)); } },
                    new GridColumn { Title = Lang.S("Что видно", "Details"), Width = 600, Min = 120, Flex = true, Text = delegate(object o) { return ((PcRow)o).Detail; } }
                };
            if (mode == DxMode.DiskHealth || mode == DxMode.Box)
                return new GridColumn[]
                {
                    new GridColumn { Title = Lang.S("Состояние", "Status"), Width = 120, Min = 60, Text = delegate(object o) { return ((PcRow)o).Kind; },
                        Color = delegate(object o) { int s = ((PcRow)o).Severity; return s == 0 ? Theme.OkColor : s == 1 ? Theme.BattMidColor : s == 2 ? Theme.WarnColor : Theme.TextLabel; },
                        Compare = delegate(object a, object b) { return DxSevKey((PcRow)a).CompareTo(DxSevKey((PcRow)b)); } },
                    new GridColumn { Title = Lang.S("Раздел", "Section"), Width = 130, Min = 60, Text = delegate(object o) { return ((PcRow)o).Module; } },
                    new GridColumn { Title = Lang.S("Объект", "Item"), Width = 280, Min = 80, Text = delegate(object o) { return ((PcRow)o).Name; }, Color = delegate(object o) { return Theme.TextHi; } },
                    new GridColumn { Title = Lang.S("Подробности", "Details"), Width = 700, Min = 120, Flex = true, Text = delegate(object o) { return ((PcRow)o).Detail; } }
                };
            if (mode == DxMode.DiskUsage && _dxDupView)
                return new GridColumn[]
                {
                    new GridColumn { Title = Lang.S("Размер", "Size"), Width = 100, Min = 60, Right = true, Text = delegate(object o) { return DiskMap.Fmt((long)((PcRow)o).Ms); },
                        Compare = delegate(object a, object b) { return ((PcRow)a).Ms.CompareTo(((PcRow)b).Ms); } },
                    new GridColumn { Title = Lang.S("Копий", "Copies"), Width = 80, Min = 50, Right = true,
                        Text = delegate(object o) { return ((PcRow)o).Hangs.ToString(CultureInfo.InvariantCulture); },
                        Compare = delegate(object a, object b) { return ((PcRow)a).Hangs.CompareTo(((PcRow)b).Hangs); } },
                    new GridColumn { Title = Lang.S("Лишняя копия файла", "Extra file copy"), Width = 900, Min = 120, Flex = true, Text = delegate(object o) { return ((PcRow)o).Name; },
                        Color = delegate(object o) { return Theme.Accent; } }
                };
            if (mode == DxMode.DiskUsage)
                return new GridColumn[]
                {
                    new GridColumn { Title = Lang.S("Размер", "Size"), Width = 100, Min = 60, Right = true, Text = delegate(object o) { return DiskMap.Fmt((long)((PcRow)o).Ms); } },
                    new GridColumn { Title = Lang.S("Доля диска", "Of drive"), Width = 90, Min = 50, Right = true, Text = delegate(object o) { return ((PcRow)o).Detail; } },
                    new GridColumn { Title = Lang.S("Папка или файл", "Folder or file"), Width = 900, Min = 120, Flex = true, Text = delegate(object o) { return ((PcRow)o).Name; },
                        Color = delegate(object o) { PcRow r = (PcRow)o; return r.Kind == "file" ? Theme.Accent : r.Kind == "other" ? Theme.TextLabel : r.Hangs == 0 ? Theme.TextHi : Theme.TextLabel; } }
                };
            if (mode == DxMode.Cleanup)
                return new GridColumn[]
                {
                    new GridColumn { Title = Lang.S("В очистку", "Include"), Width = 110, Min = 60, Text = delegate(object o) { return ((PcRow)o).Kind; },
                        Check = delegate(object o) { return ((PcRow)o).Checked; },
                        Color = delegate(object o) { return ((PcRow)o).Severity == 0 ? Theme.OkColor : Theme.TextLabel; } },
                    new GridColumn { Title = Lang.S("Категория", "Category"), Width = 420, Min = 100, Text = delegate(object o) { return ((PcRow)o).Name; }, Color = delegate(object o) { return Theme.TextHi; } },
                    new GridColumn { Title = Lang.S("Размер", "Size"), Width = 120, Min = 60, Right = true,
                        Text = delegate(object o) { PcRow r = (PcRow)o; return r.Hangs < 0 ? "—" : DiskMap.Fmt((long)r.Ms); },
                        Compare = delegate(object a, object b) { return ((PcRow)a).Ms.CompareTo(((PcRow)b).Ms); } },
                    new GridColumn { Title = Lang.S("Файлов / записей", "Files / entries"), Width = 120, Min = 50, Right = true, Flex = true,
                        Text = delegate(object o) { PcRow r = (PcRow)o; return r.Hangs < 0 ? "—" : r.Hangs.ToString(CultureInfo.InvariantCulture); } }
                };
            if (mode == DxMode.Updates)
                return new GridColumn[]
                {
                    new GridColumn { Title = Lang.S("Обновить", "Update"), Width = 86, Min = 60,
                        Check = delegate(object o) { return ((PcRow)o).Checked; },
                        HasCheck = delegate(object o) { return DxUpdIsUpdatable((PcRow)o); } },
                    new GridColumn { Title = Lang.S("Что", "What"), Width = 160, Min = 60, Text = delegate(object o) { return ((PcRow)o).Kind; },
                        Color = delegate(object o) { int s = ((PcRow)o).Severity; return s == 2 ? Theme.WarnColor : s == 1 ? Theme.BattMidColor : Theme.TextLabel; } },
                    new GridColumn { Title = Lang.S("Название", "Name"), Width = 340, Min = 100, Text = delegate(object o) { return ((PcRow)o).Name; }, Color = delegate(object o) { return Theme.TextHi; } },
                    new GridColumn { Title = Lang.S("Сейчас", "Installed"), Width = 110, Min = 50, Text = delegate(object o) { return ((PcRow)o).Ver; } },
                    new GridColumn { Title = Lang.S("Доступно", "Available"), Width = 140, Min = 50, Text = delegate(object o) { return ((PcRow)o).Code; } },
                    new GridColumn { Title = Lang.S("Размер", "Size"), Width = 90, Min = 50, Right = true, Flex = true,
                        Text = delegate(object o) { double ms = ((PcRow)o).Ms; return ms > 0 ? DiskMap.Fmt((long)ms) : "—"; },
                        Compare = delegate(object a, object b) { return ((PcRow)a).Ms.CompareTo(((PcRow)b).Ms); } }
                };
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Состояние", "Status"), Width = 140, Min = 60, Text = delegate(object o) { return ((PcRow)o).Kind; },
                    Color = delegate(object o) { int s = ((PcRow)o).Severity; return s == 2 ? Theme.WarnColor : s == 0 ? Theme.OkColor : Theme.TextLabel; } },
                new GridColumn { Title = Lang.S("Вид", "Kind"), Width = 120, Min = 50, Text = delegate(object o) { return ((PcRow)o).Module; } },
                new GridColumn { Title = Lang.S("Название", "Name"), Width = 340, Min = 100, Text = delegate(object o) { return ((PcRow)o).Name; }, Color = delegate(object o) { return Theme.TextHi; } },
                new GridColumn { Title = Lang.S("Последний раз", "Last time"), Width = 140, Min = 60, Text = delegate(object o) { return DxTime(((PcRow)o).Time); },
                    Compare = delegate(object a, object b) { return ((PcRow)a).Time.CompareTo(((PcRow)b).Time); } },
                new GridColumn { Title = Lang.S("Подробности", "Details"), Width = 500, Min = 120, Flex = true, Text = delegate(object o) { return ((PcRow)o).Detail; } }
            };
        }

        // ------------------------------------------------------------ данные

        /// <summary>Строки режима; null — данных ещё нет (запущено чтение).</summary>
        List<PcRow> DxItems2(int mode)
        {
            if (mode == DxMode.Assistant) return DxAsstItems();
            if (mode == DxMode.Health) return DxHealthRows();
            if (mode == DxMode.DiskHealth) { if (_dxHealth == null) DxHealthLoad(); return _dxHealth; }
            if (mode == DxMode.DiskUsage)
            {
                if (_dxDupView) return _dxDupRows ?? new List<PcRow>();
                if (_dxSpace == null && DiskMap.Root != null) DxSpaceBuild();
                return _dxSpace;
            }
            if (mode == DxMode.Updates) return DxUpdRows();
            if (mode == DxMode.Cleanup) return DxCleanRows();
            if (mode == DxMode.Programs)
            {
                if (_dxProgStage == 3) return DxLeftRows();
                if (_dxProgStage != 0) return new List<PcRow>();       // идёт удаление/поиск/очистка — состояние в строке статуса
                if (_dxProg == null) DxProgLoad();
                return _dxProg;
            }
            if (mode == DxMode.Box) return DxBoxRows();
            if (_dxUsb == null) DxUsbLoad();
            return _dxUsb;
        }

        /// <summary>
        /// Список текущего раздела «Диагностики» сейчас перечитывается: строки не показываем, по центру — плашка
        /// «Обновление…» (DashboardBusy). «Занято на диске» не входит — там плашка показывает ход сканирования.
        /// </summary>
        bool DxListRefreshing()
        {
            if (_dxMode == DxMode.DiskHealth) return _dxHealthBusy;
            if (_dxMode == DxMode.Usb) return _dxUsbBusy;
            if (_dxMode == DxMode.Updates) return Updates.Busy;
            if (_dxMode == DxMode.Cleanup) return _dxCleanBusy && !_dxCleanRunning;
            if (_dxMode == DxMode.Programs) return _dxProgStage == 0 && _dxProgBusy;
            if (_dxMode == DxMode.Health) return _dxHealthRefreshing;
            if (_dxMode == DxMode.Assistant) return _asstBusy || (_asstOnline && Updates.Busy) || Updates.Installing;
            return false;
        }

        bool _dxCleanRunning;          // идёт очистка (а не пересчёт списка категорий)
        bool _dxHealthRefreshing;      // ручное «Обновить» в «Состоянии ПК»: список скрыт, пока идут проверки
        DispatcherTimer _dxHealthRefTimer;

        void DxMoreRefresh()
        {
            if (_dxMode == DxMode.Assistant) { AsstRefresh(); DxFill(); }
            else if (_dxMode == DxMode.DiskHealth) { _dxHealth = null; DxHealthLoad(); DxFill(); }
            else if (_dxMode == DxMode.DiskUsage) { if (_dxDupView) _dxDupAfterScan = true; DxSpaceScan(); }
            else if (_dxMode == DxMode.Usb) { _dxUsb = null; DxUsbLoad(); DxFill(); }
            else if (_dxMode == DxMode.Updates) { DxUpdRunSelected(); }
            else if (_dxMode == DxMode.Cleanup) { DxCleanScan(); DxFill(); }
            else if (_dxMode == DxMode.Programs)
            {
                if (_dxProgStage == 3) DxLeftLeave();       // «Обновить» на чек-листе = оставить остатки и обновить список
                else if (_dxProgStage == 0) { _dxProg = null; DxProgLoad(); DxFill(); }      // список сразу скрывается, по центру — «Обновление…»
            }
            else if (_dxMode == DxMode.Health)
            {
                // перезапуск всех фоновых проверок чек-листа (журнал событий, автозагрузка, обновления, диски)
                _scanAt = DateTime.MinValue;
                _healthAt = DateTime.MinValue;
                try
                {
                    WinEvents.Run(null);
                    Autostart.Run(null);
                    if (!Updates.Busy) Updates.Run(null);
                    DiskHealth.Ensure(null);
                }
                catch (Exception ex) { ErrorLog.Write("health refresh", ex); }
                // список скрыт и «Обновление…» по центру, пока хоть одна проверка идёт
                _dxHealthRefreshing = true;
                if (_dxHealthRefTimer != null) _dxHealthRefTimer.Stop();
                _dxHealthRefTimer = new DispatcherTimer();
                _dxHealthRefTimer.Interval = TimeSpan.FromMilliseconds(250);
                _dxHealthRefTimer.Tick += delegate
                {
                    if (!_dxHealthRefreshing) { _dxHealthRefTimer.Stop(); return; }
                    if (WinEvents.Busy || Autostart.Busy || Updates.Busy || DiskHealth.Busy) return;
                    _dxHealthRefTimer.Stop();
                    _dxHealthRefreshing = false;
                    if (_dxMode == DxMode.Health) DxFill();
                };
                _dxHealthRefTimer.Start();
                DxFill();
            }
        }

        void DxAsync(Func<object> work, Action<object> done)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                object res = null;
                try { res = work(); } catch (Exception ex) { ErrorLog.Write("pcmore", ex); }
                var win = _win;
                if (win == null) return;
                win.Dispatcher.BeginInvoke(new Action(delegate { if (_dx == null || _win == null) return; done(res); }));
            });
        }

        void DxHealthLoad()
        {
            if (_dxHealthBusy) return;
            _dxHealthBusy = true;
            DxStatus();
            DxAsync(delegate { return PcDisks.Health(); }, delegate(object o)
            {
                _dxHealthBusy = false;
                _dxHealth = o as List<PcRow> ?? new List<PcRow>();
                if (_dxMode == DxMode.DiskHealth) DxFill();
            });
        }

        void DxUsbLoad()
        {
            if (_dxUsbBusy) return;
            _dxUsbBusy = true;
            DxStatus();
            DxAsync(delegate { return PcUsb.Read(); }, delegate(object o)
            {
                _dxUsbBusy = false;
                _dxUsb = o as List<PcRow> ?? new List<PcRow>();
                if (_dxMode == DxMode.Usb) DxFill();
            });
        }

        // ------------------------------------------------------------ очистка диска

        readonly List<UIElement> _dxCleanOnly = new List<UIElement>();
        bool _dxCleanBusy, _dxCleanScanned;
        string _dxCleanNote = "";

        List<PcRow> DxCleanRows()
        {
            if (!_dxCleanScanned && !_dxCleanBusy) DxCleanScan();       // при открытии режима только считаем, ничего не удаляя
            var l = new List<PcRow>();
            for (int i = 0; i < DiskCleaner.Categories.Length; i++)
            {
                DiskCleaner.Category c = DiskCleaner.Categories[i];
                var r = new PcRow();
                r.Kind = c.On ? Lang.S("Да", "Yes") : Lang.S("Нет", "No");
                r.Checked = c.On;
                r.Severity = c.On ? 0 : 3;
                r.Name = c.Name;
                r.Ms = _dxCleanScanned ? c.Bytes : 0;
                r.Hangs = _dxCleanScanned ? c.Files : -1;               // -1 — ещё не считали
                r.Count = i;
                l.Add(r);
            }
            DxDeepAddRows(l);
            return l;
        }

        void DxCleanScan()
        {
            if (_dxCleanBusy) return;
            _dxCleanBusy = true;
            DxAsync(delegate { return DiskCleaner.Scan(); }, delegate(object o)
            {
                _dxCleanBusy = false;
                _dxCleanScanned = true;
                if (_dxMode == DxMode.Cleanup) DxFill();
            });
        }

        void DxCleanToggle()
        {
            PcRow r = DxSelected();
            if (r == null || _dxMode != DxMode.Cleanup)
            {
                DarkDialog.Show(_win, Lang.S("Отметьте категорию галочкой в столбце «В очистку».", "Tick a category in the “Include” column."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            DxCleanCheck(r);
        }

        /// <summary>Галочка в столбце «В очистку» (и двойной щелчок по строке): включить или исключить категорию.</summary>
        void DxCleanCheck(object o)
        {
            PcRow r = o as PcRow;
            if (r == null) return;
            if (_dxMode == DxMode.Programs && _dxProgStage == 3) { DxLeftCheck(r); return; }
            if (_dxMode == DxMode.Programs && _dxProgStage == 0) { DxProgCheck(r); return; }
            if (_dxMode == DxMode.Updates) { DxUpdToggle(r); return; }
            if (_dxMode != DxMode.Cleanup) return;
            if (r.Path == "deep") { DxDeepToggle(r); return; }
            if (r.Count < 0 || r.Count >= DiskCleaner.Categories.Length) return;
            DiskCleaner.Category c = DiskCleaner.Categories[r.Count];
            c.On = !c.On;
            r.Checked = c.On;
            r.Kind = c.On ? Lang.S("Да", "Yes") : Lang.S("Нет", "No");
            r.Severity = c.On ? 0 : 3;
            if (_dx != null) _dx.Refilter();
            DxStatus();
            DxDetails();
        }

        void DxCleanRun()
        {
            if (_dxCleanBusy) return;
            if (!_dxCleanScanned) { DxCleanScan(); return; }            // сначала покажем, что будет удалено
            long total = 0; int n = 0; bool priv = false, privOther = false, anyWork = false;
            foreach (DiskCleaner.Category c in DiskCleaner.Categories)
                if (c.On)
                {
                    n++; total += c.Bytes;
                    if (c.Special == 2) priv = true;
                    if (c.Special >= 3) privOther = true;
                    if (c.Bytes > 0 || c.Files > 0) anyWork = true;
                }
            if (n == 0 || !anyWork)
            {
                DarkDialog.Show(_win, Lang.S("Нечего очищать: включите нужные категории или нажмите «Обновить», чтобы пересчитать.", "Nothing to clean: include some categories or press “Refresh” to recount."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string msg = Lang.S("Очистить выбранные категории (", "Clean the selected categories (") + n + ")"
                + (total > 0 ? Lang.S(", около ", ", about ") + DiskCleaner.Size(total) : "") + "?\n\n";
            if (priv || privOther)
            {
                if (priv)
                {
                    msg += Lang.S("ВНИМАНИЕ: отмечена «История и куки браузеров» — история посещений, список загрузок и куки удаляются БЕЗВОЗВРАТНО, на сайтах придётся войти заново. Пароли, закладки и автозаполнение не затрагиваются.",
                        "WARNING: “Browser history and cookies” is ticked — browsing history, the downloads list and cookies are deleted PERMANENTLY and you will have to sign in to sites again. Passwords, bookmarks and autofill are not touched.");
                    string run = BrowserPrivacy.RunningBrowserNames();
                    if (run.Length > 0)
                        msg += "\n\n" + Lang.S("Сейчас запущены: ", "Currently running: ") + run
                            + Lang.S(". Их история и куки останутся — закройте браузер и нажмите «Обновить», чтобы удалить и их.", ". Their history and cookies will stay — close the browser and press “Refresh” to remove them too.");
                }
                if (privOther)
                {
                    if (priv) msg += "\n\n";
                    msg += Lang.S("ВНИМАНИЕ: отмечены категории приватности (недавние документы, Jump List, буфер обмена, список последних программ) — они очищаются БЕЗВОЗВРАТНО: списки недавних файлов и программ и содержимое буфера будут потеряны; сами документы и программы не удаляются.",
                        "WARNING: privacy categories are ticked (recent documents, jump lists, clipboard, recent programs) — they are cleared PERMANENTLY: recent file and program lists and clipboard contents will be lost; the documents and programs themselves are not deleted.");
                }
                msg += "\n\n" + Lang.S("Если отмечена корзина, она тоже очищается безвозвратно.", "If the Recycle Bin is included, it is emptied for good as well.");
            }
            else
                msg += Lang.S("Удаляется только то, что Windows и программы создают заново; «Загрузки», пароли и куки не затрагиваются. Если отмечена корзина, она очищается безвозвратно.", "Only what Windows and apps recreate on their own is deleted; Downloads, passwords and cookies are untouched. If the Recycle Bin is included, it is emptied for good.");
            if (DarkDialog.Show(_win, msg, DxCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            _dxCleanBusy = true;
            _dxCleanRunning = true;
            _dxCleanNote = "";
            DxStatus();
            DxAsync(delegate { return DiskCleaner.Clean(); }, delegate(object o)
            {
                _dxCleanBusy = false;
                _dxCleanRunning = false;
                var r = o as DiskCleaner.Result;
                _dxCleanScanned = false;                                // размеры устарели: после очистки пересчитаем
                _dxCleanNote = r == null
                    ? Lang.S("очистка не удалась — подробности в error.log", "cleanup failed — see error.log")
                    : Lang.S("освобождено: ", "freed: ") + DiskCleaner.Size(r.Freed) + Lang.S(" (файлов / записей: ", " (files / entries: ") + r.Deleted
                      + (r.Skipped > 0 ? Lang.S(", занято и пропущено: ", ", in use and skipped: ") + r.Skipped : "") + ")"
                      + (r.Note.Length > 0 ? "     " + r.Note : "");
                if (r != null) ActionLog.Add(0, Lang.S("Диагностика: очистка диска, освобождено ", "Diagnostics: disk cleanup, freed ") + DiskCleaner.Size(r.Freed)
                    + (priv || privOther ? Lang.S(" (включая приватные данные)", " (including private data)") : ""));
                if (_dxMode == DxMode.Cleanup) DxFill();
            });
        }

        // ------------------------------------------------------------ обновления

        DispatcherTimer _dxUpdTimer;
        readonly List<UIElement> _dxUpdOnly = new List<UIElement>();

        static PcRow DxUpdRow(string tag, string kind, string name, string ver, string avail, long size)
        {
            var r = new PcRow();
            r.Ms = size;
            r.Log = tag; r.Kind = kind; r.Name = name; r.Ver = ver; r.Code = avail;
            r.Time = Updates.Checked;
            r.Severity = tag == "err" ? 2 : tag == "win" ? 1 : 0;
            r.Checked = tag == "win" || tag == "drv" || tag == "app";     // по умолчанию отмечено всё, что можно обновить
            return r;
        }

        /// <summary>Строки режима из последней проверки; null — проверки ещё не было (запускается сейчас).</summary>
        List<PcRow> DxUpdRows()
        {
            if (Updates.Checked == DateTime.MinValue || (DateTime.Now - Updates.Checked).TotalMinutes > 5) { DxUpdCheck(true); return null; }
            var l = new List<PcRow>();
            for (int i = 0; i < Updates.WinTitles.Count; i++)
                l.Add(DxUpdRow("win", "Windows", Updates.WinTitles[i], "", "", i < Updates.WinSizes.Count ? Updates.WinSizes[i] : 0));
            for (int i = 0; i < Updates.WinDrivers.Count; i++)
                l.Add(DxUpdRow("drv", Lang.S("Драйвер (необязательный)", "Driver (optional)"), Updates.WinDrivers[i], "", "", i < Updates.WinDriverSizes.Count ? Updates.WinDriverSizes[i] : 0));
            foreach (AppUpdate u in Updates.Apps)
            {
                PcRow r = DxUpdRow("app", Lang.S("Программа", "App"), u.Name, u.Version, u.Available, 0);
                r.Path = u.Id;
                l.Add(r);
            }
            if (Updates.WinError.Length > 0) l.Add(DxUpdRow("err", Lang.S("Ошибка проверки Windows", "Windows check failed"), Updates.WinError, "", "", 0));
            if (Updates.AppError.Length > 0) l.Add(DxUpdRow("err", Lang.S("Ошибка проверки программ", "Apps check failed"), Updates.AppError, "", "", 0));
            for (int j = 0; j < l.Count; j++) l[j].Count = j;
            return l;
        }

        /// <summary>Запустить проверку (если её ещё не было или force) и перерисовать режим, когда она закончится.</summary>
        void DxUpdCheck(bool force)
        {
            if (!Updates.Busy && (force || Updates.Checked == DateTime.MinValue)) Updates.Run(null);
            if (!Updates.Busy) return;
            if (_dxUpdTimer != null && _dxUpdTimer.IsEnabled) return;
            _dxUpdTimer = new DispatcherTimer();
            _dxUpdTimer.Interval = TimeSpan.FromMilliseconds(700);
            _dxUpdTimer.Tick += delegate
            {
                if (Updates.Busy && _dx != null && _win != null) return;
                _dxUpdTimer.Stop();
                if (_dx != null && _win != null && _dxMode == DxMode.Updates) DxFill();
            };
            _dxUpdTimer.Start();
        }

        static bool DxUpdIsUpdatable(PcRow r)
        {
            return r != null && (r.Log == "win" || r.Log == "drv" || r.Log == "app");
        }

        void DxUpdToggle(PcRow r)
        {
            if (!DxUpdIsUpdatable(r)) return;
            r.Checked = !r.Checked;
            if (_dx != null) _dx.Refilter();
            DxStatus();
            DxDetails();
        }

        // очередь кнопки «Обновить»: обновления Windows одним пакетом, затем необязательные драйверы по очереди, затем окно winget
        readonly List<string> _updWinQ = new List<string>(), _updDrvQ = new List<string>(), _updAppQ = new List<string>();
        int _updDone, _updFail;
        bool _updReboot;
        readonly List<string> _updLog = new List<string>();

        /// <summary>Кнопка «Обновить» в «Обновлениях»: установить отмеченное галочками (или перепроверить, если обновлять нечего).</summary>
        void DxUpdRunSelected()
        {
            if (Updates.Busy || Updates.Installing)
            {
                DarkDialog.Show(_win, Lang.S("Подождите: сейчас идёт проверка или установка обновлений.", "Please wait: updates are being checked or installed right now."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var win = new List<string>();
            var drv = new List<string>();
            var appIds = new List<string>();
            int updatable = 0;
            if (_dx != null)
                foreach (object o in _dx.Items)
                {
                    PcRow r = (PcRow)o;
                    if (!DxUpdIsUpdatable(r)) continue;
                    updatable++;
                    if (!r.Checked) continue;
                    if (r.Log == "win") win.Add(r.Name);
                    else if (r.Log == "drv") drv.Add(r.Name);
                    else if (r.Log == "app" && r.Path.Length > 0) appIds.Add(r.Path);
                }
            if (updatable == 0)
            {
                // обновлять нечего: «Обновить» ещё раз проверяет, не появилось ли новое
                DxUpdCheck(true);
                DxFill();
                return;
            }
            if (win.Count + drv.Count + appIds.Count == 0)
            {
                DarkDialog.Show(_win, Lang.S("Ничего не отмечено. Поставьте галочки в столбце «Обновить» у того, что нужно обновить (двойной щелчок по строке — то же).", "Nothing is selected. Tick the items to update in the “Update” column (a double-click on a row does the same)."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            long size = 0;
            for (int i = 0; i < Updates.WinTitles.Count; i++) if (win.Contains(Updates.WinTitles[i]) && i < Updates.WinSizes.Count) size += Updates.WinSizes[i];
            for (int i = 0; i < Updates.WinDrivers.Count; i++) if (drv.Contains(Updates.WinDrivers[i]) && i < Updates.WinDriverSizes.Count) size += Updates.WinDriverSizes[i];
            string msg = Lang.S("Обновить отмеченное?\n\n", "Update the selected items?\n\n");
            if (win.Count > 0) msg += "• " + Lang.S("обновления Windows: ", "Windows updates: ") + win.Count + (size > 0 ? Lang.S(", около ", ", about ") + DiskMap.Fmt(size) : "") + "\n";
            if (drv.Count > 0) msg += "• " + Lang.S("драйверы (необязательные): ", "optional drivers: ") + drv.Count + "\n";
            if (appIds.Count > 0) msg += "• " + Lang.S("программы (winget в видимом окне): ", "apps (winget in a visible window): ") + appIds.Count + "\n";
            msg += "\n" + Lang.S("Обновления Windows и драйверы скачаются и установятся тихо; после может понадобиться перезагрузка (компьютер сам не перезагрузится). Программы откроются окном winget после этого. Не выключайте компьютер до конца.",
                "Windows updates and drivers are downloaded and installed quietly; a restart may be needed afterwards (the PC will not restart by itself). Apps open in a winget window after that. Do not turn the computer off until it is done.");
            if (DarkDialog.Show(_win, msg, DxCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            _updWinQ.Clear(); _updWinQ.AddRange(win);
            _updDrvQ.Clear(); _updDrvQ.AddRange(drv);
            _updAppQ.Clear(); _updAppQ.AddRange(appIds);
            _updDone = 0; _updFail = 0; _updReboot = false; _updLog.Clear();
            ActionLog.Add(0, Lang.S("Диагностика: обновление отмеченного — Windows: ", "Diagnostics: updating selected — Windows: ") + win.Count + Lang.S(", драйверы: ", ", drivers: ") + drv.Count + Lang.S(", программы: ", ", apps: ") + appIds.Count);
            DxUpdNext();
            DxFill();
        }

        void DxUpdNext()
        {
            if (_updWinQ.Count > 0)
            {
                var titles = new List<string>(_updWinQ);
                _updWinQ.Clear();
                Window owner = _win;
                Updates.InstallWindowsSelected(titles, delegate(Updates.InstallResult r)
                {
                    _updDone += r.Installed; _updFail += r.Failed; _updReboot = _updReboot || r.RebootRequired;
                    if (r.Error.Length > 0) _updLog.Add(r.Error);
                    foreach (string ln in r.Lines) if (_updLog.Count < 10) _updLog.Add(ln);
                    if (owner == null) return;
                    owner.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (_win == null) return;
                        AsstWaitCheck(delegate { DxUpdNext(); });
                    }));
                });
                return;
            }
            if (_updDrvQ.Count > 0)
            {
                string title = _updDrvQ[0];
                _updDrvQ.RemoveAt(0);
                Window owner = _win;
                Updates.InstallDriver(title, delegate(Updates.InstallResult r)
                {
                    _updDone += r.Installed; _updFail += r.Failed; _updReboot = _updReboot || r.RebootRequired;
                    if (r.Error.Length > 0) _updLog.Add(title + ": " + r.Error);
                    foreach (string ln in r.Lines) if (_updLog.Count < 10) _updLog.Add(ln);
                    if (owner == null) return;
                    owner.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (_win == null) return;
                        AsstWaitCheck(delegate { DxUpdNext(); });
                    }));
                });
                return;
            }
            bool didWua = _updDone > 0 || _updFail > 0 || _updLog.Count > 0 || _updReboot;
            bool hasApps = _updAppQ.Count > 0;
            if (!didWua && hasApps)
            {
                var ids = new List<string>(_updAppQ); _updAppQ.Clear();
                Updates.UpgradeApps(ids);
                AsstWatchWinget();
                return;
            }
            string msg = Lang.S("Установлено: ", "Installed: ") + _updDone + (_updFail > 0 ? Lang.S(", с ошибкой: ", ", failed: ") + _updFail : "") + ".";
            if (_updReboot) msg += "\n\n" + Lang.S("Для завершения нужна перезагрузка Windows.", "Windows needs a restart to finish.");
            for (int i = 0; i < _updLog.Count && i < 8; i++) msg += (i == 0 ? "\n\n" : "\n") + _updLog[i];
            Window w = _win;
            if (w == null) return;
            w.Dispatcher.BeginInvoke(new Action(delegate
            {
                if (_win == null) return;
                DarkDialog.Show(_win, msg, DxCaption, MessageBoxButton.OK, _updFail > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
                if (hasApps)
                {
                    var ids = new List<string>(_updAppQ); _updAppQ.Clear();
                    Updates.UpgradeApps(ids);
                    AsstWatchWinget();
                }
                if (_dxMode == DxMode.Updates) { DxUpdCheck(false); DxFill(); }
            }));
        }

        void DxUpdApp()
        {
            PcRow r = DxSelected();
            if (r == null || r.Log != "app" || r.Path.Length == 0)
            {
                DarkDialog.Show(_win, Lang.S("Выберите программу в списке: обновляются только строки «Программа».", "Select an app in the list: only “App” rows can be updated."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (DarkDialog.Show(_win, Lang.S("Обновить «", "Update “") + r.Name + Lang.S("» до версии ", "” to version ") + r.Code + "?\n\n"
                + Lang.S("Откроется окно winget; оно может запросить подтверждение (UAC).", "A winget window will open; it may ask for confirmation (UAC)."),
                DxCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            Updates.UpgradeApp(r.Path);
            ActionLog.Add(0, Lang.S("Диагностика: запущено обновление программы ", "Diagnostics: app update started: ") + r.Name);
        }

        /// <summary>Установить обновления Windows прямо из виджета: с подтверждением, без драйверов и без автоперезагрузки.</summary>
        /// <summary>Двойной щелчок в «Обновлениях»: строка «Программа» — обновить, «Драйвер» — установить, остальное — подсказка.</summary>
        void DxUpdRowActivate()
        {
            PcRow r = DxSelected();
            if (r != null) DxUpdToggle(r);
        }

        /// <summary>Установить выбранный необязательный драйвер из Центра обновления Windows (с подтверждением, без автоперезагрузки).</summary>
        void DxUpdInstallDriver()
        {
            if (Updates.Installing || Updates.Busy)
            {
                DarkDialog.Show(_win, Lang.S("Подождите: сейчас идёт проверка или установка обновлений.", "Please wait: updates are being checked or installed right now."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            PcRow r = DxSelected();
            if (r == null || r.Log != "drv")
            {
                DarkDialog.Show(_win, Lang.S("Выберите драйвер в списке: устанавливаются только строки «Драйвер (необязательный)».", "Select a driver in the list: only “Driver (optional)” rows can be installed."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (DarkDialog.Show(_win,
                Lang.S("Установить необязательный драйвер?\n\n", "Install the optional driver?\n\n") + r.Name + "\n\n"
                + Lang.S("Необязательные драйверы Центра обновления Windows часто старые или универсальные — ставьте, только если с устройством есть проблема. После установки может понадобиться перезагрузка; компьютер сам не перезагрузится. Если станет хуже, драйвер можно откатить в Диспетчере устройств.",
                    "Optional Windows Update drivers are often old or generic — install one only if the device has a problem. A restart may be needed afterwards; the computer will not restart by itself. If things get worse, roll the driver back in Device Manager."),
                DxCaption, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            string driver = r.Name;
            ActionLog.Add(0, Lang.S("Диагностика: запущена установка драйвера ", "Diagnostics: driver installation started: ") + driver);
            Window owner = _win;
            Updates.InstallDriver(driver, delegate(Updates.InstallResult res)
            {
                ActionLog.Add(0, Lang.S("Диагностика: драйвер ", "Diagnostics: driver ") + driver
                    + (res.Installed > 0 ? Lang.S(" — установлен", " — installed") : Lang.S(" — не установлен", " — not installed"))
                    + (res.Error.Length > 0 ? " (" + res.Error + ")" : ""));
                if (owner == null) return;
                owner.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_win == null) return;
                    string msg = res.Installed > 0
                        ? Lang.S("Драйвер установлен: ", "Driver installed: ") + driver + "."
                          + (res.RebootRequired ? "\n\n" + Lang.S("Для завершения нужна перезагрузка Windows.", "Windows needs a restart to finish.") : "")
                        : res.Error.Length > 0
                            ? Lang.S("Установка не удалась: ", "Installation failed: ") + res.Error
                            : Lang.S("Драйвер не установлен (возможно, уже не нужен).", "The driver was not installed (it may no longer be needed).");
                    for (int i = 0; i < res.Lines.Count && i < 8; i++) msg += (i == 0 ? "\n\n" : "\n") + res.Lines[i];
                    DarkDialog.Show(_win, msg, DxCaption, MessageBoxButton.OK, res.Failed > 0 || res.Error.Length > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
                    if (_dx != null && _dxMode == DxMode.Updates) { DxUpdCheck(true); DxStatus(); }
                }));
            });
            DxStatus();
        }

        void DxUpdInstallWin()
        {
            if (Updates.Installing || Updates.Busy)
            {
                DarkDialog.Show(_win, Lang.S("Подождите: сейчас идёт проверка или установка обновлений.", "Please wait: updates are being checked or installed right now."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            int w = Updates.WinTitles.Count;
            if (w == 0)
            {
                DarkDialog.Show(_win, Lang.S("Обновлений Windows нет (или проверка ещё не закончилась). Необязательные драйверы ставятся отдельно — кнопкой «Установить драйвер».", "There are no Windows updates (or the check has not finished yet). Optional drivers are installed separately with the “Install driver” button."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            long size = 0;
            foreach (long x in Updates.WinSizes) size += x;
            if (DarkDialog.Show(_win, Lang.S("Установить обновления Windows (", "Install Windows updates (") + w + ")" + (size > 0 ? Lang.S(", около ", ", about ") + DiskMap.Fmt(size) : "") + "?\n\n"
                + Lang.S("Это может занять десятки минут, нужен интернет. После установки Windows может потребовать перезагрузку: компьютер сам не перезагрузится. Не выключайте компьютер до конца. Необязательные драйверы ставятся отдельно — кнопкой «Установить драйвер».", "This may take tens of minutes and needs the internet. Windows may ask for a restart afterwards: the computer will not restart by itself. Do not turn the computer off until it is done. Optional drivers are installed separately with the “Install driver” button."),
                DxCaption, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            ActionLog.Add(0, Lang.S("Диагностика: запущена установка обновлений Windows (", "Diagnostics: Windows updates installation started (") + w + ")");
            Window owner = _win;
            Updates.InstallWindows(delegate(Updates.InstallResult r)
            {
                ActionLog.Add(0, Lang.S("Диагностика: обновления Windows — установлено ", "Diagnostics: Windows updates — installed ") + r.Installed + Lang.S(", ошибок ", ", failed ") + r.Failed + (r.Error.Length > 0 ? " (" + r.Error + ")" : ""));
                if (owner == null) return;
                owner.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_win == null) return;
                    string msg = r.Installed == 0 && r.Error.Length > 0
                        ? Lang.S("Установка не удалась: ", "Installation failed: ") + r.Error
                        : r.Installed == 0 && r.Failed == 0 && r.Lines.Count == 0
                            ? Lang.S("Нечего устанавливать.", "Nothing to install.")
                            : Lang.S("Установлено обновлений: ", "Updates installed: ") + r.Installed + (r.Failed > 0 ? Lang.S(", с ошибкой: ", ", failed: ") + r.Failed : "") + "."
                              + (r.RebootRequired ? "\n\n" + Lang.S("Для завершения нужна перезагрузка Windows.", "Windows needs a restart to finish.") : "");
                    for (int i = 0; i < r.Lines.Count && i < 8; i++) msg += (i == 0 ? "\n\n" : "\n") + r.Lines[i];
                    DarkDialog.Show(_win, msg, DxCaption, MessageBoxButton.OK, r.Failed > 0 || r.Error.Length > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
                    if (_dx != null && _dxMode == DxMode.Updates) { DxUpdCheck(true); DxStatus(); }
                }));
            });
            DxStatus();
        }

        void DxUpdAll()
        {
            int a = Updates.Apps.Count, w = Updates.WinTitles.Count;
            if (a == 0 && w == 0)
            {
                DarkDialog.Show(_win, Lang.S("Обновлять нечего: всё актуально (или проверка ещё не закончилась).", "Nothing to update: everything is up to date (or the check has not finished yet)."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string msg = "";
            if (a > 0) msg += Lang.S("Программы (", "Apps (") + a + Lang.S("): все будут обновлены через winget в видимом окне; оно может запросить подтверждение (UAC).", "): all will be updated through winget in a visible window; it may ask for confirmation (UAC).");
            if (w > 0) msg += (msg.Length > 0 ? "\n\n" : "") + "Windows (" + w + Lang.S("): их ставит Центр обновления Windows — он откроется следом. Необязательные драйверы не входят — их ставит «Установить драйвер».", "): installed by Windows Update, which will open next. Optional drivers are not included — use “Install driver” for them.");
            if (DarkDialog.Show(_win, Lang.S("Обновить всё?\n\n", "Update everything?\n\n") + msg, DxCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            if (a > 0) Updates.UpgradeAll();
            if (w > 0) Updates.OpenWindowsUpdate();
            ActionLog.Add(0, Lang.S("Диагностика: запущено «Обновить всё» (программ: ", "Diagnostics: “Update all” started (apps: ") + a + ", Windows: " + w + ")");
        }

        // ------------------------------------------------------------ место на диске

        void DxSpaceScan()
        {
            if (DiskMap.Busy) return;
            DiskMap.Run(delegate
            {
                var win = _win;
                if (win == null) return;
                win.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_dxScanTimer != null) { _dxScanTimer.Stop(); _dxScanTimer = null; }
                    if (_dx == null) return;
                    DxSpaceBuild();
                    if (_dxMode == DxMode.DiskUsage && _dxDupView && _dxDupAfterScan)
                    {
                        _dxDupAfterScan = false;
                        DxDupRun();
                        return;
                    }
                    _dxDupAfterScan = false;
                    if (_dxMode == DxMode.DiskUsage) DxFill();
                }));
            });
            if (_dxScanTimer != null) _dxScanTimer.Stop();
            _dxScanTimer = new DispatcherTimer();
            _dxScanTimer.Interval = TimeSpan.FromMilliseconds(500);
            _dxScanTimer.Tick += delegate { if (DiskMap.Busy && _dxMode == DxMode.DiskUsage) DxStatus(); };
            _dxScanTimer.Start();
            DxStatus();
        }

        void DxSpaceBuild()
        {
            var l = new List<PcRow>();
            if (DiskMap.Root != null)
            {
                foreach (DirNode k in DiskMap.Root.Kids) DxFlatten(l, k, 0);
                if (DiskMap.Root.OtherSize > 0)
                {
                    var o = new PcRow(); o.Kind = "other"; o.Ms = DiskMap.Root.OtherSize; o.Name = Lang.S("…остальные папки (", "…other folders (") + DiskMap.Root.OtherCount + ")"; o.Detail = DxPct(DiskMap.Root.OtherSize);
                    l.Add(o);
                }
                foreach (BigFile f in DiskMap.Files)
                {
                    var r = new PcRow(); r.Kind = "file"; r.Ms = f.Size; r.Name = Lang.S("файл: ", "file: ") + f.Path; r.Path = f.Path; r.Detail = DxPct(f.Size);
                    l.Add(r);
                }
            }
            for (int i = 0; i < l.Count; i++) l[i].Count = i;
            _dxSpace = l;
        }

        static string DxPct(long size)
        {
            return DiskMap.DriveUsed > 0 ? (size * 100.0 / DiskMap.DriveUsed).ToString("0.0", CultureInfo.CurrentCulture) + "%" : "";
        }

        static void DxFlatten(List<PcRow> l, DirNode n, int depth)
        {
            var r = new PcRow();
            r.Kind = "folder"; r.Hangs = depth; r.Ms = n.Size; r.Path = n.Path;
            r.Name = new string(' ', depth * 4) + (depth == 0 ? n.Path : n.Name);
            r.Detail = DxPct(n.Size);
            l.Add(r);
            foreach (DirNode k in n.Kids) DxFlatten(l, k, depth + 1);
        }

        void DxSpaceShow()
        {
            PcRow r = DxSelected();
            if (r == null || r.Path.Length == 0) { DarkDialog.Show(_win, Lang.S("Выберите папку или файл в списке.", "Select a folder or file in the list."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information); return; }
            try { Process.Start("explorer.exe", Directory.Exists(r.Path) ? "\"" + r.Path + "\"" : "/select,\"" + r.Path + "\""); }
            catch (Exception ex) { ErrorLog.Write("explorer", ex); }
        }

        // ------------------------------------------------------------ дубликаты

        void DxDupToggle()
        {
            if (_dxDupView)
            {
                _dxDupView = false;
                _dxShownMode = -1;
                DxMark();
                DxFill();
                return;
            }
            if (DiskMap.Busy || DupFinder.Busy) return;
            _dxDupView = true;
            _dxShownMode = -1;
            if (DiskMap.Root == null)
            {
                _dxDupAfterScan = true;
                DxMark();
                DxSpaceScan();
                return;
            }
            if (DiskMap.Candidates.Count == 0)
            {
                _dxDupView = false;
                DxMark();
                DxFill();
                DarkDialog.Show(_win, Lang.S("На диске не найдено файлов одинакового размера от 1 МБ — дубликатов быть не может.", "No files of the same size of 1 MB or more were found — there can be no duplicates."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            DxMark();
            DxDupRun();
        }

        void DxDupRun()
        {
            if (DupFinder.Busy) return;
            if (_dxDupTimer != null) { _dxDupTimer.Stop(); _dxDupTimer = null; }
            DupFinder.Reset();
            _dxDupRows = new List<PcRow>();
            _dxShownMode = -1;
            DxFill();
            DupFinder.Run(delegate
            {
                var win = _win;
                if (win == null) return;
                win.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_dxDupTimer != null) { _dxDupTimer.Stop(); _dxDupTimer = null; }
                    if (_dx == null) return;
                    if (!_dxDupView) return;
                    DxDupBuild();
                    _dxShownMode = -1;
                    if (_dxMode == DxMode.DiskUsage) DxFill();
                }));
            });
            _dxDupTimer = new DispatcherTimer();
            _dxDupTimer.Interval = TimeSpan.FromMilliseconds(500);
            _dxDupTimer.Tick += delegate { if (DupFinder.Busy && _dxMode == DxMode.DiskUsage && _dxDupView) DxStatus(); };
            _dxDupTimer.Start();
            DxStatus();
        }

        void DxDupBuild()
        {
            var l = new List<PcRow>();
            int n = 0;
            foreach (DupGroup g in DupFinder.Groups)
            {
                if (g == null || g.Files == null || g.Files.Count < 2) continue;
                string orig = g.Files[0];
                for (int i = 1; i < g.Files.Count; i++)
                {
                    var r = new PcRow();
                    r.Kind = "dup";
                    r.Ms = g.Size;
                    r.Path = g.Files[i];
                    r.Name = g.Files[i];
                    r.Detail = orig;
                    r.Hangs = g.Files.Count;
                    r.Count = n++;
                    l.Add(r);
                }
            }
            _dxDupRows = l;
        }

        void DxDupRecycle()
        {
            if (!_dxDupView) return;
            PcRow r = DxSelected();
            if (r == null || r.Kind != "dup")
            {
                DarkDialog.Show(_win, Lang.S("Выберите лишнюю копию в списке.", "Select an extra copy in the list."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string msg = Lang.S("Переместить лишнюю копию в корзину?\n\n", "Move the extra copy to the Recycle Bin?\n\n") + r.Path + "\n\n"
                + Lang.S("Размер: ", "Size: ") + DiskMap.Fmt((long)r.Ms) + Lang.S("\nОстанется оригинал: ", "\nThe original stays: ") + r.Detail
                + Lang.S("\n\nФайл можно вернуть из корзины.", "\n\nThe file can be restored from the Recycle Bin.");
            if (DarkDialog.Show(_win, msg, DxCaption, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            string err = DupFinder.Recycle(r.Path);
            if (err.Length > 0) { DarkDialog.Show(_win, err, DxCaption, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            ActionLog.Add(0, Lang.S("Дубликат в корзину: ", "Duplicate moved to the Recycle Bin: ") + r.Path);
            DxDupBuild();
            _dxShownMode = -1;
            if (_dxMode == DxMode.DiskUsage) DxFill();
        }

        // ------------------------------------------------------------ состояние и подробности

        void DxStatusMore(int all, int view)
        {
            string s = "";
            string hint = "";
            bool busy = _dxMode == DxMode.DiskHealth ? _dxHealthBusy : _dxMode == DxMode.DiskUsage ? (DiskMap.Busy || (_dxDupView && DupFinder.Busy)) : _dxMode == DxMode.Updates ? (Updates.Busy || Updates.Installing) : _dxMode == DxMode.Cleanup ? _dxCleanBusy : _dxMode == DxMode.Box ? false : _dxMode == DxMode.Programs ? (_dxProgBusy || _dxProgStage == 1 || _dxProgStage == 2 || _dxProgStage == 4) : _dxMode == DxMode.Health ? false : _dxMode == DxMode.Assistant ? (_asstBusy || (_asstOnline && Updates.Busy) || Updates.Installing) : _dxUsbBusy;
            bool listRefreshing = DxListRefreshing();
            if (_dxMode == DxMode.DiskHealth)
            {
                // счётчики проверок — в таблице; строка состояния не дублирует их
                hint = Lang.S("Только чтение, диски не трогаются", "Read only, the drives are not touched");
            }
            else if (_dxMode == DxMode.DiskUsage)
            {
                if (_dxDupView)
                {
                    // ход сканирования/поиска показывает плашка по центру (DashboardBusy), в строке его не дублируем
                    if (DiskMap.Busy || DupFinder.Busy) s = "";
                    else if (DupFinder.Checked != DateTime.MinValue)
                        s = DupFinder.ExtraFiles == 0
                            ? Lang.S("Дубликатов не найдено", "No duplicates found")
                            : Lang.S("Лишних копий: ", "Extra copies: ") + DupFinder.ExtraFiles + Lang.S(", можно вернуть ", ", can free ") + DiskMap.Fmt(DupFinder.Wasted)
                                + Lang.S("; групп: ", "; groups: ") + DupFinder.Groups.Count
                                + (DupFinder.Seconds > 0 ? Lang.S("; поиск занял ", "; search took ") + DupFinder.Seconds.ToString("0") + Lang.S(" с", " s") : "");
                    else s = Lang.S("Поиск дубликатов ещё не запускался", "Duplicate search has not run yet");
                    hint = Lang.S("Сравнение по размеру, первым 64 КБ и SHA-1; оригинал — самый старый файл в группе. Выберите лишнюю копию и нажмите «В корзину» — без подтверждения ничего не удаляется",
                        "Compared by size, first 64 KB and SHA-1; the original is the oldest file in the group. Select an extra copy and press “To Recycle Bin” — nothing is deleted without confirmation");
                }
                else
                {
                    // ход сканирования показывает плашка по центру, в строке его не дублируем
                    if (!DiskMap.Busy && DiskMap.Root != null) s = Lang.S("Диск ", "Drive ") + DiskMap.Drive + Lang.S(": занято ", ": used ") + DiskMap.Fmt(DiskMap.DriveUsed) + Lang.S(" из ", " of ") + DiskMap.Fmt(DiskMap.DriveTotal) + Lang.S("; просмотр занял ", "; the scan took ") + DiskMap.Seconds.ToString("0") + Lang.S(" с", " s") + (DiskMap.Denied > 0 ? Lang.S("; папок без доступа: ", "; folders without access: ") + DiskMap.Denied : "");
                    hint = Lang.S("Ничего не удаляется; «Найти дубликаты» ищет одинаковые файлы от 1 МБ среди просмотренных", "Nothing is deleted; “Find duplicates” looks for identical files of 1 MB or more among the scanned ones");
                }
            }
            else if (_dxMode == DxMode.Box)
            {
                s = DxBoxStatus();
                hint = Lang.S("Только наблюдение: ничего не меняется и не закрывается", "Observation only: nothing is changed or closed");
            }
            else if (_dxMode == DxMode.Programs)
            {
                if (_dxProgStage == 3)
                {
                    int total = _dxLeft != null ? _dxLeft.Count : 0, n = 0; long bytes = 0;
                    if (_dxLeft != null) foreach (LeftoverItem it in _dxLeft) if (it.Checked) { n++; bytes += it.Bytes; }
                    s = Lang.S("найдено: ", "found: ") + total + Lang.S(" · отмечено: ", " · selected: ") + n
                        + (bytes > 0 ? " (" + DiskMap.Fmt(bytes) + ")" : "");
                    hint = Lang.S("Галочка в столбце «Удалить» включает позицию; файлы и ключи удаляются только по кнопке «Удалить отмеченное»",
                                  "The tick in the “Delete” column includes an item; files and keys are deleted only by “Delete selected”");
                    if (_dxDesc != null) { _dxDesc.Text = Lang.S(DxDescRu[14], DxDescEn[14]); _dxDesc.Foreground = Theme.B(cMid); }
                }
                else if (_dxProgStage != 0)
                {
                    // удаление/поиск остатков/очистка: сообщение с названием программы — только крупно по центру;
                    // описание под вкладками обычное, строка состояния и подсказка его не дублируют
                    if (_dxDesc != null) { _dxDesc.Text = Lang.S(DxDescRu[14], DxDescEn[14]); _dxDesc.Foreground = Theme.B(cMid); }
                    s = "";
                    hint = "";
                }
                else
                {
                    s = _dxLeftNote.Length > 0 ? _dxLeftNote : DxProgStatus();
                    hint = Lang.S("«Удалить…» убирает выбранную программу, галочки в столбце «Удалить» + «Удалить отмеченные» — несколько (деинсталляторы запускаются по очереди); остатки удаляются только после подтверждения в чек-листе",
                                 "“Uninstall…” removes the selected program; ticks in the “Uninstall” column + “Uninstall selected” remove several (uninstallers run one after another); leftovers are deleted only after you confirm the checklist");
                    if (_dxDesc != null) { _dxDesc.Text = Lang.S(DxDescRu[14], DxDescEn[14]); _dxDesc.Foreground = Theme.B(cMid); }
                }
            }
            else if (_dxMode == DxMode.Cleanup)
            {
                long total = 0; int n = 0;
                foreach (DiskCleaner.Category c in DiskCleaner.Categories) if (c.On) { n++; total += c.Bytes; }
                if (_dxCleanScanned) s = Lang.S("можно освободить: ", "can free: ") + DiskCleaner.Size(total);
                if (_dxCleanNote.Length > 0) s += (_dxCleanScanned ? "     " : "") + _dxCleanNote;
                hint = Lang.S("Только то, что пересоздаётся само; «Загрузки» не затрагиваются; корзина, браузер и приватность (недавние документы, Jump List, буфер, последние программы) — только отдельными галочками",
                    "Only what is recreated on its own; Downloads are untouched; the Recycle Bin, browser and privacy (recent documents, jump lists, clipboard, recent programs) only via their own ticks");
            }
            else if (_dxMode == DxMode.Updates)
            {
                // сколько отмечено и сколько займёт загрузка; число строк видно в таблице
                int selN = 0, selW = 0, selD = 0, selA = 0; long total = 0;
                if (_dx != null)
                    foreach (object o in _dx.Items)
                    {
                        PcRow r = (PcRow)o;
                        if (!r.Checked || !DxUpdIsUpdatable(r)) continue;
                        selN++;
                        if (r.Log == "win") { selW++; total += (long)r.Ms; }
                        else if (r.Log == "drv") { selD++; total += (long)r.Ms; }
                        else selA++;
                    }
                if (selN > 0)
                    s = Lang.S("отмечено: ", "selected: ") + selN + " (Windows " + selW + ", " + Lang.S("драйверы ", "drivers ") + selD + ", " + Lang.S("программы ", "apps ") + selA + ")"
                        + (total > 0 ? Lang.S(" · к загрузке: ", " · to download: ") + DiskMap.Fmt(total) : "");
                else s = _dx != null && _dx.AllCount > 0 ? Lang.S("ничего не отмечено", "nothing selected") : "";
                if (Updates.Checked != DateTime.MinValue) s += (s.Length > 0 ? "     " : "") + Lang.S("проверено в ", "checked at ") + Updates.Checked.ToString("HH:mm");
                if (_dxDesc != null)
                {
                    _dxDesc.Text = Lang.S(DxDescRu[12], DxDescEn[12]);
                    _dxDesc.Foreground = Theme.B(cMid);
                }
                hint = Lang.S("Галочки в столбце «Обновить» — что обновлять (двойной щелчок по строке — то же); «Обновить» установит отмеченное (Windows и драйверы тихо, программы — окном winget); «Центр обновления» откроет Windows Update",
                    "Tick what to update in the “Update” column (a double-click on a row does the same); “Update” installs the selected items (Windows updates and drivers quietly, apps in a visible winget window); “Windows Update” opens Windows Update");
            }
            else if (_dxMode == DxMode.Health)
            {
                s = DxHealthStatus();
                hint = Lang.S("Проверки идут в фоне; «Обновить» запускает их заново. Двойной щелчок по строке открывает раздел.",
                              "Checks run in the background; “Refresh” re-runs them. Double-click a row to open its section.");
            }
            else if (_dxMode == DxMode.Assistant)
            {
                s = AsstSummary();
                hint = Lang.S("Двойной щелчок по строке откроет нужный раздел. Проверка ничего не меняет; «Проверить версии в интернете…» уточнит обновления Windows, драйверы и программы (с предупреждением).",
                              "Double-click a row to open its section. Nothing is changed; “Check versions online…” refines Windows updates, drivers and apps (with a warning).");
            }
            else
            {
                // количество записей и устройств — в таблице; строка состояния не дублирует
                hint = Lang.S("История — из реестра Windows", "History comes from the Windows registry");
            }
            // при обновлении списка нижняя строка пустая — единственная подсказка — плашка «Обновление…» по центру
            if (listRefreshing) s = "";
            SetText(_dxStatus, s.Trim());
            SetText(_dxHint, hint);

            // пустые сообщения — только когда ничего не идёт; во время работы всё показывает плашка по центру
            if (view == 0 && !busy)
            {
                string m;
                if (all > 0) m = Lang.S("Ничего не найдено — измените фильтр.", "Nothing found — change the filter.");
                else if (_dxMode == DxMode.Box) m = BlackBox.Running
                    ? Lang.S("Идёт запись. Через несколько секунд здесь появится отчёт.", "Recording. The report will appear here in a few seconds.")
                    : Lang.S("Нажмите «Записать 60 с» в момент, когда ПК тормозит: через минуту здесь будет отчёт — что мешало (процессор, память, диск, сеть) и какие программы виноваты.", "Press “Record 60 s” when the PC is slow: in a minute the report appears here — what got in the way (CPU, memory, disk, network) and which programs are to blame.");
                else if (_dxMode == DxMode.Programs) m = _dxProgStage == 3
                    ? Lang.S("Остатков не найдено — программа удалена чисто. Нажмите «Оставить», чтобы вернуться к списку программ.", "No leftovers found — the program was removed cleanly. Press “Keep” to return to the program list.")
                    : Lang.S("Список программ пуст.", "The program list is empty.");
                else if (_dxMode == DxMode.Updates) m = Lang.S("Доступных обновлений нет: Windows, драйверы и программы актуальны.", "No updates available: Windows, drivers and apps are up to date.");
                else if (_dxMode == DxMode.DiskUsage && _dxDupView) m = DupFinder.Checked != DateTime.MinValue
                    ? Lang.S("Дубликатов не найдено: одинаковых файлов от 1 МБ среди просмотренных нет.", "No duplicates found: there are no identical files of 1 MB or more among the scanned ones.")
                    : Lang.S("Нажмите «Найти дубликаты»: виджет сравнит файлы одинакового размера от 1 МБ по первым 64 КБ и SHA-1 и покажет лишние копии. Ничего не удаляется без подтверждения.", "Press “Find duplicates”: the widget compares files of the same size (1 MB or more) by their first 64 KB and SHA-1 and shows extra copies. Nothing is deleted without confirmation.");
                else if (_dxMode == DxMode.DiskUsage) m = Lang.S("Нажмите «Сканировать диск»: системный диск обходится в фоне (1–3 минуты) и покажется, какие папки и файлы занимают больше всего места. Ничего не удаляется.", "Press “Scan drive”: the system drive is scanned in the background (1–3 minutes) and shows which folders and files take the most space. Nothing is deleted.");
                else m = Lang.S("Нет данных.", "No data.");
                SetText(_dxEmpty, m);
                _dxEmpty.Visibility = Visibility.Visible;
            }
            else _dxEmpty.Visibility = Visibility.Collapsed;
        }

        void DxDetailsMore(PcRow r)
        {
            if (_dxDetL == null) return;
            if (_dxMode == DxMode.Assistant) AsstUpdateButton(r);
            if (r == null)
            {
                string tip = _dxMode == DxMode.DiskHealth ? Lang.S("выберите проверку: справа — что это значит и что сделать", "select a check: on the right — what it means and what to do")
                    : _dxMode == DxMode.DiskUsage ? (_dxDupView
                        ? Lang.S("выберите лишнюю копию; «В корзину» переместит её в корзину, оригинал останется", "select an extra copy; “To Recycle Bin” moves it to the Recycle Bin, the original stays")
                        : Lang.S("выберите папку или файл; «Показать в проводнике» откроет её", "select a folder or file; “Show in Explorer” opens it"))
                    : _dxMode == DxMode.Box ? Lang.S("выберите строку: справа подробности и что сделать", "select a row: details and what to do on the right")
                    : _dxMode == DxMode.Programs ? (_dxProgStage == 3
                        ? Lang.S("галочка в столбце «Удалить» включает или исключает позицию (двойной щелчок по строке — то же)", "the tick in the “Delete” column includes or excludes an item (a double-click on the row does the same)")
                        : Lang.S("выберите программу: справа сведения; «Удалить…» запускает её деинсталлятор и поиск остатков", "select a program: details on the right; “Uninstall…” starts its uninstaller and finds leftovers"))
                    : _dxMode == DxMode.Cleanup ? Lang.S("галочка в столбце «В очистку» включает или исключает категорию (двойной щелчок по строке — то же)", "the tick in the “Include” column includes or excludes a category (a double-click on the row does the same)")
                    : _dxMode == DxMode.Updates ? Lang.S("галочки в столбце «Обновить» — что обновлять (двойной щелчок по строке — то же); кнопка «Обновить» установит отмеченное", "tick what to update in the “Update” column (a double-click on the row does the same); the “Update” button installs the selected items")
                    : _dxMode == DxMode.Health ? Lang.S("выберите проверку: справа — что она показывает и что сделать; двойной щелчок — открыть раздел", "select a check: on the right — what it shows and what to do; double-click a row to open its section")
                    : _dxMode == DxMode.Assistant ? Lang.S("выберите строку: справа — что сделать и почему; кнопка «Обновить выбранное» или двойной щелчок выполняют действие строки", "select a row: what to do and why on the right; “Update selected” or a double-click runs the row action")
                    : Lang.S("выберите устройство — справа идентификатор и подсказка", "select a device — ID and a hint on the right");
                DetLine(_dxDetL, Lang.S("Сведения", "Details"), tip, cMid);
                return;
            }
            if (_dxMode == DxMode.Assistant)
            {
                DetLine(_dxDetL, Lang.S("Что проверить", "Check"), r.Name, cHi);
                DetLine(_dxDetL, Lang.S("Важность", "Priority"), r.Kind, AsstColor(r.Severity));
                DetLine(_dxDetR, Lang.S("Сейчас", "Now"), r.Ver, cLabel);
                DetLine(_dxDetR, Lang.S("Что сделать", "What to do"), r.Detail, cAccent);
                if (r.Act.Length > 0) DetLine(_dxDetL, Lang.S("Действие кнопки", "Button action"), AsstActLabel(r.Act), cAccent);
                if (r.Hint.Length > 0) DetLine(_dxDetL, Lang.S("Почему", "Why"), DxClip(r.Hint, 600), cMid);
                return;
            }
            if (_dxMode == DxMode.Health)
            {
                string col = r.Severity == 0 ? cOk : r.Severity == 1 ? Theme.BattMidColor : r.Severity == 2 ? Theme.WarnColor : cMid;
                DetLine(_dxDetL, Lang.S("Проверка", "Check"), r.Name, cHi);
                DetLine(_dxDetL, Lang.S("Состояние", "Status"), r.Kind, col);
                DetLine(_dxDetR, Lang.S("Что видно", "Details"), r.Detail, cLabel);
                if (r.Hint.Length > 0) DetLine(_dxDetR, Lang.S("Подробности", "Details"), DxClip(r.Hint, 600), cAccent);
                return;
            }
            if (_dxMode == DxMode.DiskHealth || _dxMode == DxMode.Box)
            {
                string col = r.Severity == 0 ? cOk : r.Severity == 1 ? Theme.BattMidColor : r.Severity == 2 ? Theme.WarnColor : cMid;
                DetLine(_dxDetL, r.Module, r.Name, cHi);
                DetLine(_dxDetL, Lang.S("Состояние", "Status"), r.Kind, col);
                DetLine(_dxDetR, Lang.S("Подробности", "Details"), DxClip(r.Detail, 420), cLabel);
                if (r.Hint.Length > 0) DetLine(_dxDetR, Lang.S("Что сделать", "What to do"), r.Hint, cAccent);
                return;
            }
            if (_dxMode == DxMode.DiskUsage)
            {
                if (_dxDupView)
                {
                    DetLine(_dxDetL, Lang.S("Лишняя копия", "Extra copy"), r.Path, cHi);
                    DetLine(_dxDetR, Lang.S("Размер", "Size"), DiskMap.Fmt((long)r.Ms) + Lang.S("  ·  копий в группе: ", "  ·  copies in the group: ") + r.Hangs, cLabel);
                    DetLine(_dxDetR, Lang.S("Оригинал (останется)", "Original (stays)"), r.Detail, cAccent);
                    return;
                }
                DetLine(_dxDetL, r.Kind == "file" ? Lang.S("Файл", "File") : Lang.S("Папка", "Folder"), r.Path.Length > 0 ? r.Path : r.Name.Trim(), cHi);
                DetLine(_dxDetR, Lang.S("Размер", "Size"), DiskMap.Fmt((long)r.Ms) + (r.Detail.Length > 0 ? "  ·  " + r.Detail + Lang.S(" занятого места", " of used space") : ""), cLabel);
                return;
            }
            if (_dxMode == DxMode.Programs) { DxProgDetails(r); return; }
            if (_dxMode == DxMode.Cleanup && r.Path == "deep") { DxDeepDetails(r); return; }
            if (_dxMode == DxMode.Cleanup)
            {
                int sp = r.Count >= 0 && r.Count < DiskCleaner.Categories.Length ? DiskCleaner.Categories[r.Count].Special : 0;
                bool priv = sp == 2;
                DetLine(_dxDetL, Lang.S("Категория", "Category"), r.Name, cHi);
                DetLine(_dxDetL, Lang.S("В очистку", "Include"), r.Kind, r.Severity == 0 ? cOk : cMid);
                DetLine(_dxDetR, Lang.S("Найдено", "Found"), r.Hangs < 0 ? Lang.S("ещё не проверено", "not scanned yet") : DiskMap.Fmt((long)r.Ms) + Lang.S(", файлов / записей: ", ", files / entries: ") + r.Hangs, cLabel);
                if (priv)
                {
                    List<BrowserPrivacy.Target> list = BrowserPrivacy.LastScan;
                    if (list != null)
                        foreach (BrowserPrivacy.Target t in list)
                        {
                            string line = Lang.S("история ", "history ") + DiskCleaner.Size(t.HistoryBytes) + Lang.S(" · куки ", " · cookies ") + DiskCleaner.Size(t.CookiesBytes)
                                + (t.Running ? Lang.S("  ·  браузер запущен — закройте его", "  ·  browser is running — close it") : "");
                            DetLine(_dxDetR, t.Browser + " · " + t.Profile, line, t.Running ? Theme.WarnColor : cLabel);
                        }
                    DetLine(_dxDetR, Lang.S("Что удаляется", "What is removed"),
                        Lang.S("история посещений, список загрузок и куки — безвозвратно, на сайтах придётся войти заново; пароли, закладки и автозаполнение остаются. Запущенный браузер пропускается: закройте его и нажмите «Обновить».",
                            "browsing history, downloads list and cookies — permanently, you will have to sign in to sites again; passwords, bookmarks and autofill stay. A running browser is skipped: close it and press “Refresh”."),
                        cAccent);
                }
                else if (sp >= 3)
                    DetLine(_dxDetR, Lang.S("Что удаляется", "What is removed"), RecentPrivacy.Describe(sp), cAccent);
                DetLine(_dxDetR, Lang.S("Что сделать", "What to do"), Lang.S("Поставьте галочку в столбце «В очистку» (двойной щелчок по строке — то же); «Очистить» удаляет отмеченное после подтверждения.", "Tick the “Include” column (a double-click on the row does the same); “Clean” deletes the included ones after confirmation."), cAccent);
                return;
            }
            if (_dxMode == DxMode.Updates)
            {
                DetLine(_dxDetL, r.Kind, r.Name, r.Severity == 2 ? Theme.WarnColor : cHi);
                if (r.Ver.Length > 0 || r.Code.Length > 0) DetLine(_dxDetL, Lang.S("Версия", "Version"), (r.Ver.Length > 0 ? r.Ver : "?") + " → " + (r.Code.Length > 0 ? r.Code : "?"), cLabel);
                if (r.Ms > 0) DetLine(_dxDetL, Lang.S("Размер загрузки", "Download size"), DiskMap.Fmt((long)r.Ms), cLabel);
                DetLine(_dxDetL, Lang.S("Проверено", "Checked"), DxTime(r.Time), cMid);
                if (DxUpdIsUpdatable(r))
                    DetLine(_dxDetL, Lang.S("Отмечено", "Selected"), r.Checked ? Lang.S("да — обновится по кнопке «Обновить»", "yes — updated by “Update”") : Lang.S("нет — поставьте галочку в столбце «Обновить»", "no — tick it in the “Update” column"), r.Checked ? cAccent : cMid);
                string todo = r.Log == "win" ? Lang.S("Поставьте галочку в столбце «Обновить» и нажмите «Обновить» (двойной щелчок по строке — то же). Можно установить и в Центре обновления Windows.", "Tick it in the “Update” column and press “Update” (a double-click on the row does the same). You can also install it in Windows Update.")
                    : r.Log == "drv" ? Lang.S("Поставьте галочку в столбце «Обновить» и нажмите «Обновить» — драйвер скачается и установится. Ставьте, только если есть проблема с устройством; можно и вручную в Центре обновления: «Дополнительные параметры → Необязательные обновления».", "Tick it in the “Update” column and press “Update” — the driver is downloaded and installed. Install it only if the device has a problem; it can also be installed manually in Windows Update: “Advanced options → Optional updates”.")
                    : r.Log == "app" ? Lang.S("Поставьте галочку в столбце «Обновить» и нажмите «Обновить» — откроется окно winget и обновит отмеченные программы.", "Tick it in the “Update” column and press “Update” — a winget window will open and update the selected apps.")
                    : Lang.S("Проверка не удалась. Снимите все галочки и нажмите «Обновить», чтобы проверить ещё раз.", "The check failed. Untick everything and press “Update” to check again.");
                DetLine(_dxDetR, Lang.S("Что сделать", "What to do"), todo, cAccent);
                return;
            }
            DetLine(_dxDetL, r.Module.Length > 0 ? r.Module : Lang.S("Устройство", "Device"), r.Name, cHi);
            DetLine(_dxDetL, Lang.S("Состояние", "Status"), r.Kind, r.Severity == 2 ? Theme.WarnColor : r.Severity == 0 ? cOk : cMid);
            if (r.Time.Ticks != 0) DetLine(_dxDetL, Lang.S("Последний раз", "Last time"), r.Time.ToString("dd.MM.yyyy HH:mm") + (r.Level == 3 ? Lang.S(" (время последнего изменения записи в реестре)", " (last change of the registry record)") : ""), cLabel);
            DetLine(_dxDetR, Lang.S("Подробности", "Details"), DxClip(r.Detail, 300), cLabel);
            if (r.Hint.Length > 0) DetLine(_dxDetR, Lang.S("Что сделать", "What to do"), r.Hint, cAccent);
        }
    }
}
