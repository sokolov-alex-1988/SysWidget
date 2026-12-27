// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SysWidget
{
    /// <summary>
    /// Общая «оправа» окна в духе AnVir для вкладок «Процессы», «Службы», «Автозагрузка», «Лог»:
    /// строка меню под шапкой (Файл, Вид, Действия, Сервис, Справка) и строка состояния внизу.
    /// На вкладке «Мониторинг» обе скрыты — её раскладка остаётся прежней.
    /// Кнопки с подписями у каждой вкладки свои (панель над таблицей), меню дублирует их и добавляет общие команды.
    /// </summary>
    public sealed partial class Dashboard
    {
        FrameworkElement _menuBar, _statusBar;
        TextBlock _sbLeft, _sbAction, _sbRight;

        FrameworkElement BuildMenuBar()
        {
            var row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            row.Margin = new Thickness(10, 7, 10, 5);

            AddMenu(row, Lang.S("Файл", "File"), delegate(ContextMenu m)
            {
                m.Items.Add(MenuEntry(Lang.S("Обновить\tF5", "Refresh\tF5"), ChromeRefresh));
                if (_tab != 0)
                {
                    m.Items.Add(MenuEntry(Lang.S("Сохранить таблицу в CSV…\tCtrl+S", "Save table as CSV…\tCtrl+S"), ExportCsv));
                    m.Items.Add(MenuEntry(Lang.S("Копировать таблицу", "Copy table"), ExportCopy));
                    m.Items.Add(new Separator());
                }
                m.Items.Add(MenuEntry(Lang.S("Открыть папку данных", "Open data folder"), delegate { ChromeOpen(AppPaths.DataDir); }));
                m.Items.Add(new Separator());
                m.Items.Add(MenuEntry(Lang.S("Скрыть окно\tEsc", "Hide window\tEsc"), delegate { Hide(); }));
            });
            AddMenu(row, Lang.S("Вид", "View"), delegate(ContextMenu m)
            {
                for (int g = 0; g < _tabGroups.Length; g++)
                    for (int k = 0; k < _tabGroups[g].Sections.Length; k++)
                    {
                        Section sec = _tabGroups[g].Sections[k];
                        bool same = string.Equals(sec.Name, _tabGroups[g].Name, StringComparison.OrdinalIgnoreCase);
                        string label = _tabGroups[g].Multi && !same ? _tabGroups[g].Name + " — " + sec.Name : sec.Name;
                        MenuItem mi = MenuEntry(label + (k == 0 && g < 6 ? "\tCtrl+" + (g + 1) : ""), delegate { OpenSection(sec); });
                        mi.IsChecked = SectionOn(sec);
                        m.Items.Add(mi);
                    }
                if (_tab == 1)
                {
                    m.Items.Add(new Separator());
                    string[] st = { Lang.S("Список", "List"), Lang.S("Группы", "Groups"), Lang.S("Дерево", "Tree") };
                    for (int i = 0; i < st.Length; i++)
                    {
                        int s = i;
                        MenuItem mi = MenuEntry(st[i], delegate { ProcSetStyle(s); });
                        mi.IsChecked = _pStyle == i;
                        m.Items.Add(mi);
                    }
                }
            });
            AddMenu(row, Lang.S("Действия", "Actions"), ChromeActions);
            AddMenu(row, Lang.S("Сервис", "Tools"), delegate(ContextMenu m)
            {
                m.Items.Add(MenuEntry(Lang.S("Диспетчер задач", "Task Manager"), delegate { ChromeOpen("taskmgr.exe"); }));
                m.Items.Add(MenuEntry(Lang.S("Монитор ресурсов", "Resource Monitor"), delegate { ChromeOpen("resmon.exe"); }));
                m.Items.Add(MenuEntry(Lang.S("Службы Windows", "Windows Services"), delegate { ChromeOpen("services.msc"); }));
                m.Items.Add(MenuEntry(Lang.S("Планировщик заданий", "Task Scheduler"), delegate { ChromeOpen("taskschd.msc"); }));
                m.Items.Add(MenuEntry(Lang.S("Просмотр событий", "Event Viewer"), delegate { ChromeOpen("eventvwr.msc"); }));
                m.Items.Add(new Separator());
                m.Items.Add(MenuEntry(Lang.S("Освободить память", "Free memory"), delegate { _w.StartClean(); }));
                m.Items.Add(MenuEntry(Lang.S("Параметры SysWidget…", "SysWidget settings…"), delegate { _w.OpenSettings(); }));
            });
            AddMenu(row, Lang.S("Справка", "Help"), delegate(ContextMenu m)
            {
                m.Items.Add(MenuEntry(Lang.S("Горячие клавиши", "Keyboard shortcuts"), delegate
                {
                    DarkDialog.Show(_win, Lang.S(
                        "Ctrl+1 … Ctrl+7 — вкладки\nF5 — обновить текущую вкладку\nEsc — скрыть окно\nCtrl+K — командная палитра (разделы, действия, процессы, службы)\nCtrl+Alt+W — показать или скрыть виджет\nCtrl+Alt+B — отчёт «Чёрного ящика» за последнюю минуту\nDelete — завершить процесс (вкладка «Процессы»)",
                        "Ctrl+1 … Ctrl+7 — tabs\nF5 — refresh the current tab\nEsc — hide the window\nCtrl+K — command palette (tabs, actions, processes, services)\nCtrl+Alt+W — show or hide the widget\nCtrl+Alt+B — black box report for the last minute\nDelete — end the process (“Processes” tab)"),
                        "SysWidget", MessageBoxButton.OK, MessageBoxImage.Information);
                }));
                m.Items.Add(MenuEntry(Lang.S("Проверить обновление…", "Check for updates…"), delegate { _w.OpenSettingsAt(4, true); }));
                m.Items.Add(MenuEntry(Lang.S("О программе", "About"), delegate
                {
                    DarkDialog.Show(_win, BuildInfo.Details(), "SysWidget", MessageBoxButton.OK, MessageBoxImage.Information);
                }));
                m.Items.Add(new Separator());
                m.Items.Add(MenuEntry(Lang.S("Удалить SysWidget…", "Uninstall SysWidget…"), delegate
                {
                    Uninstall.Run(_win, delegate { _w.Win.Close(); });
                }));
            });

            var box = new Border();
            var strip = new Grid();
            strip.Children.Add(row);
            // кнопки окна — на верхней полосе, справа: свернуть, на весь экран, скрыть
            FrameworkElement winBtns = BuildWindowButtons();
            winBtns.HorizontalAlignment = HorizontalAlignment.Right;
            winBtns.VerticalAlignment = VerticalAlignment.Center;
            winBtns.Margin = new Thickness(0, 0, 8, 0);
            strip.Children.Add(winBtns);
            box.Child = strip;
            box.Background = Theme.B(Theme.StrokeSoft);      // заметная полоса; она же принимает мышь для перетаскивания
            box.Cursor = Cursors.SizeAll;                    // над свободным местом — курсор «перемещение» (над пунктами меню — рука)
            box.BorderBrush = Theme.B(Theme.TextMid);
            box.BorderThickness = new Thickness(0, 0, 0, 1);
            box.Visibility = Visibility.Visible;
            // окно без рамки: за свободное место строки меню его тащат, двойной щелчок разворачивает на весь экран и возвращает
            box.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (!ReferenceEquals(e.OriginalSource, box) && !ReferenceEquals(e.OriginalSource, row)) return;      // пункты меню — не область перетаскивания
                if (e.ClickCount > 1)
                {
                    _win.WindowState = _win.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                    return;
                }
                try { _win.DragMove(); } catch { }
            };
            return box;
        }

        /// <summary>
        /// Кнопки окна в верхней полосе (там, где раньше была подпись «SYS://WIDGET»): свернуть,
        /// на весь экран / вернуть прежний размер и скрыть. Символы — из системного шрифта значков,
        /// поэтому кнопки одинаковы на всех размерах и цветах свечения.
        /// </summary>
        FrameworkElement BuildWindowButtons()
        {
            var panel = new StackPanel();
            panel.Orientation = Orientation.Horizontal;
            panel.VerticalAlignment = VerticalAlignment.Center;

            TextBlock minText;
            Border min = Chip("\uE921", delegate { _win.WindowState = WindowState.Minimized; }, out minText, 9);
            minText.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets, Segoe UI Symbol");
            minText.FontSize = Theme.Fs(10);
            min.ToolTip = Theme.Tip(Lang.S("Свернуть в панель задач", "Minimize to the taskbar"));
            panel.Children.Add(min);

            TextBlock maxText;
            Border max = Chip("\uE922", delegate
            {
                _win.WindowState = _win.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            }, out maxText, 9);
            maxText.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets, Segoe UI Symbol");
            maxText.FontSize = Theme.Fs(10);
            max.ToolTip = Theme.Tip(Lang.S("На весь экран", "Full screen"));
            _win.StateChanged += delegate
            {
                bool full = _win.WindowState == WindowState.Maximized;
                maxText.Text = full ? "\uE923" : "\uE922";
                max.ToolTip = Theme.Tip(full ? Lang.S("Вернуть прежний размер", "Restore size") : Lang.S("На весь экран", "Full screen"));
            };
            panel.Children.Add(max);

            TextBlock closeText;
            Border close = Chip("✕", delegate { Hide(); }, out closeText, 9);
            closeText.FontSize = Theme.Fs(11);
            close.ToolTip = Theme.Tip(Lang.S("Скрыть окно", "Hide window"));
            panel.Children.Add(close);
            return panel;
        }

        void AddMenu(StackPanel row, string title, Action<ContextMenu> fill)
        {
            var t = new TextBlock();
            t.Text = title;
            t.FontFamily = new FontFamily(Theme.FontUi);
            t.FontSize = Theme.Fs(11);
            t.Foreground = Theme.B(cLabel);
            t.VerticalAlignment = VerticalAlignment.Center;
            var b = new Border();
            b.Child = t;
            b.Padding = new Thickness(8, 3, 8, 3);
            b.Margin = new Thickness(0, 0, 2, 0);
            b.CornerRadius = new CornerRadius(Theme.RadiusPill);
            b.Background = Brushes.Transparent;
            b.Cursor = Cursors.Hand;
            b.MouseEnter += delegate { b.Background = Theme.B(cCard); t.Foreground = Theme.B(cHi); };
            b.MouseLeave += delegate { b.Background = Brushes.Transparent; t.Foreground = Theme.B(cLabel); };
            b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                ContextMenu m = SvcMenuBase();
                fill(m);
                if (m.Items.Count == 0) return;
                m.PlacementTarget = b;
                m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                m.IsOpen = true;
            };
            row.Children.Add(b);
        }

        /// <summary>Пункты «Действия» зависят от открытой вкладки и выбранной строки.</summary>
        void ChromeActions(ContextMenu m)
        {
            if (_tab == 1)
            {
                ProcRow r = _pg == null ? null : _pg.Selected;
                m.Items.Add(MenuEntry(Lang.S("Завершить процесс\tDel", "End process\tDel"), delegate { ProcTerminate(r); }));
                m.Items.Add(MenuEntry(Lang.S("Приостановить", "Suspend"), delegate { ProcSuspend(r, true); }));
                m.Items.Add(MenuEntry(Lang.S("Возобновить", "Resume"), delegate { ProcSuspend(r, false); }));
                m.Items.Add(MenuEntry(Lang.S("Освободить память процесса", "Free process memory"), delegate { ProcFreeMemory(r); }));
                m.Items.Add(MenuEntry(Lang.S("В карантин…", "Quarantine…"), delegate { ProcQuarantine(r); }));
                m.Items.Add(MenuEntry(Lang.S("Правило для программы…", "Rule for the program…"), delegate { ProcRuleFor(r); }));
                m.Items.Add(MenuEntry(Lang.S("Заблокировать в сети…", "Block on the network…"), delegate { BlockProgramNet(r == null ? "" : r.Path, r == null ? "" : r.Name); }));
                m.Items.Add(new Separator());
                m.Items.Add(MenuEntry(Lang.S("Открыть папку", "Open folder"), delegate { ProcOpenFolder(r); }));
            }
            else if (_tab == 2)
            {
                SvcRow r = SelectedSvc();
                m.Items.Add(MenuEntry(Lang.S("Запустить", "Start"), delegate { SvcAction(r, "start"); }));
                m.Items.Add(MenuEntry(Lang.S("Остановить", "Stop"), delegate { SvcAction(r, "stop"); }));
                m.Items.Add(MenuEntry(Lang.S("Перезапустить", "Restart"), delegate { SvcAction(r, "restart"); }));
                m.Items.Add(new Separator());
                m.Items.Add(MenuEntry(Lang.S("Открыть папку", "Open folder"), delegate { SvcOpenFolder(r); }));
            }
            else if (_tab == 3)
            {
                StartupItem s = SelectedAuto();
                m.Items.Add(MenuEntry(Lang.S("Включить", "Enable"), delegate { AutoToggle(s, true); }));
                m.Items.Add(MenuEntry(Lang.S("Отключить", "Disable"), delegate { AutoToggle(s, false); }));
                m.Items.Add(MenuEntry(Lang.S("Отложить запуск…", "Delay start…"), delegate { AutoDelay(s, false); }));
                m.Items.Add(MenuEntry(Lang.S("Убрать задержку", "Remove delay"), delegate { AutoDelay(s, true); }));
                m.Items.Add(new Separator());
                m.Items.Add(MenuEntry(Lang.S("Открыть папку", "Open folder"), delegate { AutoOpenFolder(s); }));
            }
            else if (_tab == 8)
            {
                SchedRow r = SelectedSched();
                m.Items.Add(MenuEntry(Lang.S("Запустить", "Run now"), delegate { SchedAction(r, "run"); }));
                m.Items.Add(MenuEntry(Lang.S("Остановить", "Stop"), delegate { SchedAction(r, "stop"); }));
                m.Items.Add(MenuEntry(Lang.S("Включить", "Enable"), delegate { SchedAction(r, "enable"); }));
                m.Items.Add(MenuEntry(Lang.S("Отключить", "Disable"), delegate { SchedAction(r, "disable"); }));
                m.Items.Add(new Separator());
                m.Items.Add(MenuEntry(Lang.S("Открыть папку", "Open folder"), delegate { SchedOpenFolder(r); }));
            }
            else if (_tab == 6)
            {
                DrvRow r = SelectedDrv();
                m.Items.Add(MenuEntry(Lang.S("Открыть папку", "Open folder"), delegate { DrvOpenFolder(r); }));
                m.Items.Add(MenuEntry(Lang.S("Копировать путь", "Copy path"), delegate { DrvCopy(r); }));
            }
            else if (_tab == 5)
            {
                NetRow r = SelectedNet();
                m.Items.Add(MenuEntry(Lang.S("Закрыть соединение", "Close connection"), delegate { NetClose(r); }));
                m.Items.Add(MenuEntry(Lang.S("Завершить процесс", "End process"), delegate { NetKill(r); }));
                m.Items.Add(MenuEntry(Lang.S("Заблокировать в сети…", "Block on the network…"), delegate { BlockProgramNet(r == null ? "" : r.Path, r == null ? "" : r.Name); }));
                m.Items.Add(MenuEntry(Lang.S("Определить имя хоста", "Resolve host name"), delegate { NetResolve(r); }));
                m.Items.Add(new Separator());
                m.Items.Add(MenuEntry(Lang.S("Открыть папку", "Open folder"), delegate { NetOpenFolder(r); }));
            }
            else if (_tab == 4)
            {
                m.Items.Add(MenuEntry(Lang.S("Правила для программ", "Program rules"), delegate { SetTab(TabAutoPilot); ApSetMode(1); }));
                m.Items.Add(MenuEntry(Lang.S("Карантин", "Quarantine"), delegate { SetTab(TabAutoPilot); ApSetMode(2); }));
                m.Items.Add(MenuEntry(Lang.S("Откат", "Undo"), delegate { SetTab(TabCheck); CheckSetMode(4); }));
                m.Items.Add(new Separator());
                m.Items.Add(MenuEntry(Lang.S("Очистить журнал", "Clear log"), delegate { LogClear(); }));
            }
            else if (_tab == TabOptimize)
            {
                m.Items.Add(MenuEntry(Lang.S("Ускорить ПК (безопасно)", "Boost PC (safe)"), delegate { OptBoost(); }));
                m.Items.Add(MenuEntry(Lang.S("Отсканировать заново", "Scan again"), delegate { OptScan(false); }));
                m.Items.Add(new Separator());
                m.Items.Add(MenuEntry(Lang.S("Отчёт об оптимизации", "Optimization report"), delegate { OptShowReport(); }));
            }
        }

        void ChromeRefresh()
        {
            switch (_tab)
            {
                case 1: ProcRefreshSoon(); break;
                case 2: SvcRefreshSoon(); break;
                case 3: AutoRescan(); break;
                case 4: LogRefresh(true); break;
                case 5: NetRefresh(); break;
                case 6: DrvRefresh(); break;
                case 7: HistRefresh(); break;
                case 8: SchedRefresh(); break;
                case 9: DxRefreshAll(); break;
                case TabAutoPilot: AutoPilotActivate(true); break;
                case TabCheck: CheckActivate(true); break;
                case TabOptimize: OptScan(false); break;
                case TabGames: GamesRefresh(true); break;
            }
        }

        static void ChromeOpen(string what)
        {
            try
            {
                var psi = new ProcessStartInfo(what);
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (Exception ex) { ErrorLog.Write("open " + what, ex); }
        }

        // ------------------------------------------------------------ строка состояния

        FrameworkElement BuildStatusBar()
        {
            var g = new Grid();
            g.Margin = new Thickness(14, 3, 24, 5);      // справа место под насечку изменения размера в углу окна
            // слева — сводка, в середине — последнее действие (может сокращаться),
            // справа — версия и режим: они не обрезаются никогда
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _sbLeft = Small(10, cLabel);
            _sbLeft.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(_sbLeft, 0);
            g.Children.Add(_sbLeft);
            _sbAction = Small(10, cMid);
            _sbAction.Margin = new Thickness(12, 0, 12, 0);
            _sbAction.TextAlignment = TextAlignment.Right;
            _sbAction.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(_sbAction, 1);
            g.Children.Add(_sbAction);
            _sbRight = Small(10, cMid);
            _sbRight.Margin = new Thickness(0);
            _sbRight.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(_sbRight, 2);
            g.Children.Add(_sbRight);

            var box = new Border();
            box.Child = g;
            box.BorderBrush = Theme.B(Theme.StrokeSoft);
            box.BorderThickness = new Thickness(0, 1, 0, 0);
            box.Visibility = Visibility.Collapsed;
            return box;
        }

        /// <summary>Обновить строку состояния (раз в секунду вместе с общими данными и при смене вкладки).</summary>
        void ChromeUpdate(SysStats s)
        {
            if (_sbLeft == null || _tab == 0) return;
            // ЦП и ОЗУ есть на карточке, счётчики процессов, служб, сокетов, драйверов, задач,
            // автозагрузки и карантина — на своих вкладках: в нижней строке не дублируем
            SetText(_sbLeft, "");

            // права администратора показаны красным «АДМИН» вверху рядом с часами — здесь только версия
            SetText(_sbRight, BuildInfo.Short);

            string action = "";
            ActionEntry last = ActionLog.Latest();
            if (last != null && (DateTime.Now - last.Time).TotalMinutes < 10)
                action = last.Time.ToString("HH:mm", CultureInfo.CurrentCulture) + " " + last.Text;
            SetText(_sbAction, action);
        }
    }
}
