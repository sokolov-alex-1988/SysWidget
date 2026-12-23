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
using System.Windows.Media;
using System.Windows.Threading;

namespace SysWidget
{
    /// <summary>
    /// Вкладка «Планировщик»: все задачи планировщика заданий, включая встроенные задачи Windows: состояние, триггеры, последний и следующий
    /// запуск, результат, команда. Режимы «Все / Не Microsoft / Включены / Отключены / Выполняются / С ошибкой», фильтр, панель сведений.
    /// Можно запустить задачу сейчас, остановить, включить или отключить (чужие и системные задачи — с правами администратора).
    /// Удалять и менять расписание отсюда нельзя.
    /// </summary>
    public sealed partial class Dashboard
    {
        TableHost _scHost;
        TableGrid _sk;
        SchedCollector _scc;
        DispatcherTimer _scTimer;
        TextBlock _scStatus, _scHint, _scDetLeft, _scDetRight;
        TextBox _scFilter;
        readonly List<Border> _scModeChips = new List<Border>();
        readonly List<TextBlock> _scModeTexts = new List<TextBlock>();
        Action _scModeRefresh;
        int _scBusy;
        int _scMode;                        // 0 — все, 1 — не Microsoft, 2 — включены, 3 — отключены, 4 — выполняются, 5 — с ошибкой
        string _scText = "";
        string _schedTabName = "";

        FrameworkElement BuildSchedView()
        {
            // окно собирается заново при каждом открытии — списки чипов не должны копить старые
            _scModeChips.Clear();
            _scModeTexts.Clear();
            var host = new Grid();
            host.Visibility = Visibility.Collapsed;
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var bar = new WrapPanel();
            bar.Margin = new Thickness(14, 8, 14, 2);
            TextBlock t;
            bar.Children.Add(PillBtn(Lang.S("Запустить", "Run now"), delegate { SchedAction(SelectedSched(), "run"); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Остановить", "Stop"), delegate { SchedAction(SelectedSched(), "stop"); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Включить", "Enable"), delegate { SchedAction(SelectedSched(), "enable"); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Отключить", "Disable"), delegate { SchedAction(SelectedSched(), "disable"); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Открыть папку", "Open folder"), delegate { SchedOpenFolder(SelectedSched()); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Копировать команду", "Copy command"), delegate { SchedCopy(SelectedSched()); }, out t));

            TextBlock fl = Small(10.5, cMid);
            fl.Text = Lang.S("Фильтр:", "Filter:");
            fl.VerticalAlignment = VerticalAlignment.Center;
            fl.Margin = new Thickness(10, 0, 6, 4);
            bar.Children.Add(fl);

            _scFilter = MakeFilter(Lang.S("Название, папка, триггер, команда, автор", "Name, folder, trigger, command, author"));
            _scFilter.TextChanged += delegate { if (_sk != null) { _scText = _scFilter.Text.Trim(); _sk.Refilter(); SchedUpdateStatus(); } };
            bar.Children.Add(_scFilter);

            string[] modes = { Lang.S("Все", "All"), Lang.S("Не Microsoft", "Non-Microsoft"), Lang.S("Включены", "Enabled"), Lang.S("Отключены", "Disabled"),
                               Lang.S("Выполняются", "Running"), Lang.S("С ошибкой", "Failed") };
            foreach (string mn in modes) _scModeTexts.Add(new TextBlock { Text = mn });     // названия — для строки состояния
            bar.Children.Add(DropPill(Lang.S("Показать", "Show"), modes, delegate { return _scMode; }, delegate(int i) { SchedSetMode(i); }, out _scModeRefresh));
            Grid.SetRow(bar, 0);
            host.Children.Add(bar);

            _scHost = new TableHost();
            _sk = _scHost.Table;
            _scHost.Margin = new Thickness(14, 2, 10, 0);
            _sk.KeyOf = delegate(object o) { return ((SchedRow)o).Path; };
            _sk.Include = SchedInclude;
            _sk.SetColumns(SchedColumns(), 0, false);
            _sk.SelectionChanged += delegate { SchedUpdateStatus(); SchedShowDetails(SelectedSched()); };
            _sk.ContextRequested += delegate(object o) { SchedContext((SchedRow)o); };
            Grid.SetRow(_scHost, 1);
            host.Children.Add(_scHost);

            host.Children.Add(MakeDetails(2, out _scDetLeft, out _scDetRight));
            SchedShowDetails(null);

            host.Children.Add(MakeStatusRow(3, out _scStatus, out _scHint));

            SchedMarkModes();
            return host;
        }

        // ------------------------------------------------------------ столбцы и фильтр

        static string SchedStateText(SchedRow r)
        {
            if (!r.Enabled) return Lang.S("Отключена", "Disabled");
            switch (r.State)
            {
                case 4: return Lang.S("Выполняется", "Running");
                case 3: return Lang.S("Готова", "Ready");
                case 2: return Lang.S("В очереди", "Queued");
                case 1: return Lang.S("Отключена", "Disabled");
                default: return "";
            }
        }

        static string SchedTime(DateTime d)
        {
            if (d == DateTime.MinValue) return "—";
            return d.ToString(d.Date == DateTime.Today ? "HH:mm:ss" : "dd.MM.yyyy HH:mm", CultureInfo.CurrentCulture);
        }

        GridColumn[] SchedColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Задача", "Task"), Width = 260, Min = 80,
                    Text = delegate(object o) { return ((SchedRow)o).Name; },
                    Color = delegate(object o) { return ((SchedRow)o).Enabled ? Theme.TextHi : Theme.TextMid; } },
                new GridColumn { Title = Lang.S("Папка", "Folder"), Width = 220, Min = 60,
                    Text = delegate(object o) { return ((SchedRow)o).Folder; },
                    Color = delegate(object o) { return Theme.TextMid; } },
                new GridColumn { Title = Lang.S("Состояние", "State"), Width = 110, Min = 60,
                    Text = delegate(object o) { return SchedStateText((SchedRow)o); },
                    Color = delegate(object o)
                    {
                        SchedRow r = (SchedRow)o;
                        return r.Running ? Theme.Accent : !r.Enabled ? Theme.TextMid : Theme.OkColor;
                    },
                    Compare = delegate(object a, object b) { return ((SchedRow)a).State.CompareTo(((SchedRow)b).State); } },
                new GridColumn { Title = Lang.S("Триггеры", "Triggers"), Width = 200, Min = 60,
                    Text = delegate(object o) { return ((SchedRow)o).Triggers; } },
                new GridColumn { Title = Lang.S("Следующий запуск", "Next run"), Width = 150, Min = 60,
                    Text = delegate(object o) { return SchedTime(((SchedRow)o).Next); },
                    Compare = delegate(object a, object b) { return ((SchedRow)a).Next.CompareTo(((SchedRow)b).Next); } },
                new GridColumn { Title = Lang.S("Последний запуск", "Last run"), Width = 150, Min = 60,
                    Text = delegate(object o) { return SchedTime(((SchedRow)o).Last); },
                    Compare = delegate(object a, object b) { return ((SchedRow)a).Last.CompareTo(((SchedRow)b).Last); } },
                new GridColumn { Title = Lang.S("Результат", "Result"), Width = 170, Min = 60,
                    Text = delegate(object o) { return SchedCollector.ResultText(((SchedRow)o).Result); },
                    Color = delegate(object o) { return ((SchedRow)o).Failed ? Theme.WarnColor : Theme.TextLabel; },
                    Compare = delegate(object a, object b) { return ((SchedRow)a).Failed.CompareTo(((SchedRow)b).Failed); } },
                new GridColumn { Title = Lang.S("Команда", "Command"), Width = 400, Min = 120, Flex = true,
                    Text = delegate(object o) { return ((SchedRow)o).Action; },
                    Color = delegate(object o) { return Theme.TextMid; } }
            };
        }

        static bool SchedHas(string hay, string needle)
        {
            return hay != null && hay.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        bool SchedInclude(object o)
        {
            SchedRow r = (SchedRow)o;
            if (_scMode == 1 && r.IsMicrosoft) return false;
            if (_scMode == 2 && !r.Enabled) return false;
            if (_scMode == 3 && r.Enabled) return false;
            if (_scMode == 4 && !r.Running) return false;
            if (_scMode == 5 && !r.Failed) return false;
            string f = _scText ?? "";
            if (f.Length == 0) return true;
            return SchedHas(r.Name, f) || SchedHas(r.Folder, f) || SchedHas(r.Triggers, f) || SchedHas(r.Action, f) || SchedHas(r.Author, f);
        }

        void SchedMarkModes()
        {
            if (_scModeRefresh != null) _scModeRefresh();
        }

        void SchedSetMode(int mode)
        {
            _scMode = mode;
            SchedMarkModes();
            if (_sk != null) _sk.Refilter();
            SchedUpdateStatus();
        }

        SchedRow SelectedSched() { return _sk == null ? null : _sk.Selected as SchedRow; }

        // ------------------------------------------------------------ обновление данных

        void SchedActivate(bool on)
        {
            if (on)
            {
                if (_win == null || !_win.IsVisible) return;
                if (_scc == null) _scc = new SchedCollector();
                if (_scTimer == null)
                {
                    _scTimer = new DispatcherTimer();
                    _scTimer.Interval = TimeSpan.FromSeconds(10);
                    _scTimer.Tick += delegate { SchedRefresh(); };
                }
                if (!_scTimer.IsEnabled) { _scTimer.Start(); SchedRefresh(); }
            }
            else if (_scTimer != null) _scTimer.Stop();
        }

        void SchedRefresh()
        {
            if (_scc == null || _win == null || _scBusy != 0) return;
            _scBusy = 1;
            SchedCollector sc = _scc;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                List<SchedRow> rows = null;
                try { rows = sc.Sample(); }
                catch (Exception ex) { ErrorLog.Write("scheduler refresh", ex); }
                Window w = _win;
                if (w == null) { _scBusy = 0; return; }
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    _scBusy = 0;
                    if (rows == null || _win == null || _tab != 8 || _sk == null) return;
                    _sk.SetItems(rows.ConvertAll<object>(delegate(SchedRow r) { return (object)r; }));
                    SchedUpdateStatus();
                    SchedShowDetails(SelectedSched());
                });
            });
        }

        void SchedUpdateStatus()
        {
            if (_sk == null || _scStatus == null) return;
            int all = _sk.AllCount, view = _sk.ViewCount;
            if (_tabTexts[8] != null && _schedTabName.Length > 0 && all > 0) SetText(_tabTexts[8], _schedTabName + " [" + all + "]");
            // число задач — в подписи категории «Планировщик [N]»; в нижней строке не дублируем
            string s = "";
            // выбранная задача — в панели сведений, режим и фильтр — на чипах и в поле фильтра;
            // в строке не дублируем
            SetText(_scStatus, s);
            SetText(_scHint, AdminMode.IsElevated ? ""
                : Lang.S("Часть задач и их изменение требуют прав администратора (Настройки → Система → «Режим администратора»)",
                         "Some tasks and changing them need administrator rights (Settings → System → “Administrator mode”)"));
        }

        void SchedShowDetails(SchedRow r)
        {
            _scDetLeft.Inlines.Clear();
            _scDetRight.Inlines.Clear();
            if (r == null)
            {
                DetLine(_scDetLeft, Lang.S("Сведения", "Details"), Lang.S("выберите задачу в списке", "select a task in the list"), cMid);
                return;
            }
            DetLine(_scDetLeft, Lang.S("Задача", "Task"), r.Path, cHi);
            DetLine(_scDetLeft, Lang.S("Описание", "Description"), r.Description, cLabel);
            DetLine(_scDetLeft, Lang.S("Команда", "Command"), r.Action, cLabel);
            DetLine(_scDetRight, Lang.S("Состояние", "State"), SchedStateText(r) + "  ·  " + Lang.S("результат: ", "result: ") + SchedCollector.ResultText(r.Result), r.Failed ? Theme.WarnColor : r.Running ? cAccent : cLabel);
            DetLine(_scDetRight, Lang.S("Триггеры", "Triggers"), r.Triggers, cLabel);
            DetLine(_scDetRight, Lang.S("Запуски", "Runs"), Lang.S("последний ", "last ") + SchedTime(r.Last) + "  ·  " + Lang.S("следующий ", "next ") + SchedTime(r.Next), cLabel);
            DetLine(_scDetRight, Lang.S("Автор", "Author"), r.Author, cLabel);
        }

        // ------------------------------------------------------------ действия

        string SchedCaption { get { return Lang.S("SysWidget — планировщик", "SysWidget — scheduler"); } }

        void SchedMessage(string text)
        {
            DarkDialog.Show(_win, text, SchedCaption, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        void SchedAction(SchedRow r, string action)
        {
            if (r == null) { SchedMessage(Lang.S("Выберите задачу в списке.", "Select a task in the list.")); return; }
            if (action == "enable" && r.Enabled) { SchedMessage(r.Name + "\n\n" + Lang.S("Задача уже включена.", "The task is already enabled.")); return; }
            if (action == "disable" && !r.Enabled) { SchedMessage(r.Name + "\n\n" + Lang.S("Задача уже отключена.", "The task is already disabled.")); return; }
            if (action == "stop" && !r.Running) { SchedMessage(r.Name + "\n\n" + Lang.S("Задача сейчас не выполняется.", "The task is not running now.")); return; }

            string what = action == "run" ? Lang.S("Запустить задачу «", "Run the task “")
                : action == "stop" ? Lang.S("Остановить задачу «", "Stop the task “")
                : action == "disable" ? Lang.S("Отключить задачу «", "Disable the task “") : Lang.S("Включить задачу «", "Enable the task “");
            string q = what + r.Name + Lang.S("»?", "”?");
            if (r.IsMicrosoft && action != "enable")
                q += "\n\n" + Lang.S("Это задача Windows: её остановка или отключение может нарушить обслуживание системы (обновления, защита, диагностика).", "This is a Windows task: stopping or disabling it may disturb system maintenance (updates, protection, diagnostics).");
            if (action != "enable" && DarkDialog.Show(_win, q, SchedCaption, MessageBoxButton.YesNo, r.IsMicrosoft ? MessageBoxImage.Warning : MessageBoxImage.Question) != MessageBoxResult.Yes) return;

            string path = r.Path, name = r.Name;
            string err = null;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    if (action == "run") SchedCollector.RunNow(path);
                    else if (action == "stop") SchedCollector.StopNow(path);
                    else SchedCollector.SetEnabled(path, action == "enable");
                }
                catch (Exception ex) { err = ex.Message; ErrorLog.Write("scheduler " + action + " " + path, ex); }
                Window w = _win;
                if (w == null) return;
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    string done = action == "run" ? Lang.S("Запущена задача: ", "Task started: ") : action == "stop" ? Lang.S("Остановлена задача: ", "Task stopped: ")
                        : action == "enable" ? Lang.S("Включена задача: ", "Task enabled: ") : Lang.S("Отключена задача: ", "Task disabled: ");
                    ActionLog.Add(0, done + name + (string.IsNullOrEmpty(err) ? "" : Lang.S(" (ошибка)", " (error)")));
                    if (string.IsNullOrEmpty(err) && (action == "enable" || action == "disable"))
                    {
                        bool enable = action == "enable";
                        ChangeLog.Record("sched", done + name,
                            (enable ? Lang.S("Отключить задачу ", "Disable task ") : Lang.S("Включить задачу ", "Enable task ")) + name,
                            path, enable ? "disable" : "enable");
                    }
                    if (!string.IsNullOrEmpty(err)) SchedMessage(name + "\n\n" + err + (AdminMode.IsElevated ? "" : "\n\n" + Lang.S("Возможно, нужны права администратора.", "Administrator rights may be needed.")));
                    SchedRefresh();
                });
            });
        }

        string SchedExe(SchedRow r)
        {
            string exe, args;
            DelayedStart.Split(r.Action, out exe, out args);
            return exe;
        }

        void SchedOpenFolder(SchedRow r)
        {
            string exe = r == null ? "" : SchedExe(r);
            if (r == null || exe.Length == 0 || !File.Exists(exe)) { SchedMessage(Lang.S("У выбранной задачи нет доступного файла.", "The selected task has no available file.")); return; }
            try { Process.Start("explorer.exe", "/select,\"" + exe + "\""); }
            catch (Exception ex) { ErrorLog.Write("sched open folder", ex); }
        }

        void SchedCopy(SchedRow r)
        {
            if (r == null) return;
            try { Clipboard.SetText(r.Action.Length > 0 ? r.Action : r.Path); } catch { }
        }

        void SchedContext(SchedRow r)
        {
            var m = DarkMenu.Create();
            m.Items.Add(MenuEntry(Lang.S("Запустить", "Run now"), delegate { SchedAction(r, "run"); }));
            m.Items.Add(MenuEntry(Lang.S("Остановить", "Stop"), delegate { SchedAction(r, "stop"); }));
            m.Items.Add(MenuEntry(Lang.S("Включить", "Enable"), delegate { SchedAction(r, "enable"); }));
            m.Items.Add(MenuEntry(Lang.S("Отключить", "Disable"), delegate { SchedAction(r, "disable"); }));
            m.Items.Add(new Separator());
            m.Items.Add(MenuEntry(Lang.S("Открыть папку с файлом", "Open file folder"), delegate { SchedOpenFolder(r); }));
            m.Items.Add(MenuEntry(Lang.S("Копировать команду", "Copy command"), delegate { SchedCopy(r); }));
            m.Items.Add(MenuEntry(Lang.S("Копировать путь задачи", "Copy task path"), delegate { try { Clipboard.SetText(r.Path); } catch { } }));
            m.PlacementTarget = _sk;
            m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            m.IsOpen = true;
        }
    }
}
