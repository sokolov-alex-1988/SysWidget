// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SysWidget
{
    /// <summary>
    /// Вкладка «Службы»: все службы Windows в таблице (состояние, тип запуска, учётная запись, процесс, файл, компания),
    /// запуск, остановка, перезапуск и смена типа запуска. Читать список можно без прав, управлять — только с правами
    /// администратора. Данные обновляются раз в 5 секунд, пока вкладка на экране.
    /// </summary>
    public sealed partial class Dashboard
    {
        TableHost _svcGridHost;
        TableGrid _st;
        SvcCollector _sc;
        DispatcherTimer _svcTimer;
        TextBlock _svcStatus, _svcHint, _svcDetLeft, _svcDetRight;
        TextBox _svcFilter;
        readonly List<Border> _svcModeChips = new List<Border>();
        readonly List<TextBlock> _svcModeTexts = new List<TextBlock>();
        Action _svcModeRefresh;
        int _svcBusy;
        int _svcMode;                       // 0 — все, 1 — работают, 2 — остановлены, 3 — не Microsoft
        string _svcTabName = "";
        string _svcText = "";

        /// <summary>Службы, без которых Windows не работает: их не останавливаем и не отключаем.</summary>
        static readonly HashSet<string> CriticalServices = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "RpcSs", "RpcEptMapper", "DcomLaunch", "LSM", "SamSs", "PlugPlay", "Power", "ProfSvc", "CoreMessagingRegistrar",
            "BrokerInfrastructure", "SystemEventsBroker", "TimeBrokerSvc", "nsi", "UserManager", "gpsvc", "Schedule", "EventLog"
        };

        FrameworkElement BuildSvcView()
        {
            // окно собирается заново при каждом открытии — списки чипов не должны копить старые
            _svcModeChips.Clear();
            _svcModeTexts.Clear();
            var host = new Grid();
            host.Visibility = Visibility.Collapsed;
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // ---- панель действий и фильтр
            var bar = new WrapPanel();
            bar.Margin = new Thickness(14, 8, 14, 2);
            TextBlock t;
            bar.Children.Add(PillBtn(Lang.S("Запустить", "Start"), delegate { SvcAction(SelectedSvc(), "start"); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Остановить", "Stop"), delegate { SvcAction(SelectedSvc(), "stop"); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Перезапустить", "Restart"), delegate { SvcAction(SelectedSvc(), "restart"); }, out t));
            Border typeBtn = null;
            typeBtn = PillBtn(Lang.S("Тип запуска ▾", "Startup type ▾"), delegate { SvcTypeMenu(SelectedSvc(), typeBtn); }, out t);
            bar.Children.Add(typeBtn);
            bar.Children.Add(PillBtn(Lang.S("Открыть папку", "Open folder"), delegate { SvcOpenFolder(SelectedSvc()); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Найти в интернете", "Search the web"), delegate { SvcWebSearch(); }, out t));

            TextBlock fl = Small(10.5, cMid);
            fl.Text = Lang.S("Фильтр:", "Filter:");
            fl.VerticalAlignment = VerticalAlignment.Center;
            fl.Margin = new Thickness(10, 0, 6, 4);
            bar.Children.Add(fl);

            _svcFilter = MakeFilter(Lang.S("Название, имя, описание, компания, файл или учётная запись", "Display name, name, description, company, file or account"));
            _svcFilter.TextChanged += delegate { if (_st != null) { _svcText = _svcFilter.Text.Trim(); _st.Refilter(); SvcUpdateStatus(); } };
            bar.Children.Add(_svcFilter);

            string[] modes = { Lang.S("Все", "All"), Lang.S("Работают", "Running"), Lang.S("Остановлены", "Stopped"), Lang.S("Не Microsoft", "Non-Microsoft") };
            foreach (string mn in modes) _svcModeTexts.Add(new TextBlock { Text = mn });     // названия — для строки состояния
            bar.Children.Add(DropPill(Lang.S("Показать", "Show"), modes, delegate { return _svcMode; }, delegate(int i) { SvcSetMode(i); }, out _svcModeRefresh));
            Grid.SetRow(bar, 0);
            host.Children.Add(bar);

            // ---- таблица
            _svcGridHost = new TableHost();
            _st = _svcGridHost.Table;
            _svcGridHost.Margin = new Thickness(14, 2, 10, 0);
            _st.KeyOf = delegate(object o) { return ((SvcRow)o).Name; };
            _st.Include = SvcInclude;
            _st.SetColumns(SvcColumns(), 0, false);
            _st.SelectionChanged += delegate { SvcUpdateStatus(); SvcShowDetails(SelectedSvc()); };
            _st.ContextRequested += delegate(object o) { SvcContext((SvcRow)o); };
            Grid.SetRow(_svcGridHost, 1);
            host.Children.Add(_svcGridHost);

            // ---- сведения о выбранной службе
            host.Children.Add(MakeDetails(2, out _svcDetLeft, out _svcDetRight));
            SvcShowDetails(null);

            // ---- строка состояния
            host.Children.Add(MakeStatusRow(3, out _svcStatus, out _svcHint));

            SvcMarkModes();
            return host;
        }

        // ------------------------------------------------------------ столбцы и фильтр

        static string StateText(SvcRow r)
        {
            switch (r.State)
            {
                case "Running": return Lang.S("Работает", "Running");
                case "Stopped": return Lang.S("Остановлена", "Stopped");
                case "Paused": return Lang.S("Приостановлена", "Paused");
                case "Start Pending": return Lang.S("Запускается", "Starting");
                case "Stop Pending": return Lang.S("Останавливается", "Stopping");
                default: return r.State;
            }
        }

        static string StartText(SvcRow r)
        {
            switch (r.StartMode)
            {
                case "Auto": return r.Delayed ? Lang.S("Авто (отложенный)", "Auto (delayed)") : Lang.S("Автоматически", "Automatic");
                case "Manual": return Lang.S("Вручную", "Manual");
                case "Disabled": return Lang.S("Отключена", "Disabled");
                case "Boot": return Lang.S("Загрузка", "Boot");
                case "System": return Lang.S("Система", "System");
                default: return r.StartMode;
            }
        }

        GridColumn[] SvcColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Служба", "Service"), Width = 260, Min = 80,
                    Text = delegate(object o) { return ((SvcRow)o).Display; },
                    Color = delegate(object o) { return ((SvcRow)o).Running ? Theme.TextHi : Theme.TextLabel; } },
                new GridColumn { Title = Lang.S("Имя", "Name"), Width = 150, Min = 60,
                    Text = delegate(object o) { return ((SvcRow)o).Name; } },
                new GridColumn { Title = Lang.S("Состояние", "State"), Width = 110, Min = 60,
                    Text = delegate(object o) { return StateText((SvcRow)o); },
                    Color = delegate(object o)
                    {
                        string s = ((SvcRow)o).State;
                        return s == "Running" ? Theme.OkColor : s == "Stopped" ? Theme.TextMid : Theme.BattMidColor;
                    },
                    Compare = delegate(object a, object b) { return ((SvcRow)a).Running.CompareTo(((SvcRow)b).Running); } },
                new GridColumn { Title = Lang.S("Запуск", "Startup"), Width = 135, Min = 60,
                    Text = delegate(object o) { return StartText((SvcRow)o); },
                    Color = delegate(object o) { return ((SvcRow)o).StartMode == "Disabled" ? Theme.TextMid : Theme.TextLabel; } },
                new GridColumn { Title = Lang.S("Вход от имени", "Log on as"), Width = 160, Min = 60,
                    Text = delegate(object o) { return ((SvcRow)o).Account; } },
                new GridColumn { Title = "PID", Width = 60, Min = 40, Right = true,
                    Text = delegate(object o) { int p = ((SvcRow)o).Pid; return p > 0 ? p.ToString(CultureInfo.InvariantCulture) : ""; },
                    Compare = delegate(object a, object b) { return ((SvcRow)a).Pid.CompareTo(((SvcRow)b).Pid); } },
                new GridColumn { Title = Lang.S("Компания", "Company"), Width = 150, Min = 60,
                    Text = delegate(object o) { return ((SvcRow)o).Company; } },
                new GridColumn { Title = Lang.S("Описание", "Description"), Width = 320, Min = 80,
                    Text = delegate(object o) { return ((SvcRow)o).Description; } },
                new GridColumn { Title = Lang.S("Исполняемый файл", "Executable"), Width = 300, Min = 120, Flex = true,
                    Text = delegate(object o) { return ((SvcRow)o).Exe; },
                    Color = delegate(object o) { return Theme.TextMid; } }
            };
        }

        static bool SvcHas(string hay, string needle)
        {
            return hay != null && hay.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        bool SvcInclude(object o)
        {
            SvcRow r = (SvcRow)o;
            if (_svcMode == 1 && !r.Running) return false;
            if (_svcMode == 2 && r.Running) return false;
            if (_svcMode == 3 && r.IsMicrosoft) return false;
            string f = _svcText ?? "";
            if (f.Length == 0) return true;
            return SvcHas(r.Display, f) || SvcHas(r.Name, f) || SvcHas(r.Description, f) || SvcHas(r.Company, f)
                || SvcHas(r.Exe, f) || SvcHas(r.Account, f);
        }

        void SvcMarkModes()
        {
            if (_svcModeRefresh != null) _svcModeRefresh();
        }

        void SvcSetMode(int mode)
        {
            _svcMode = mode;
            SvcMarkModes();
            if (_st != null) _st.Refilter();
            SvcUpdateStatus();
        }

        SvcRow SelectedSvc() { return _st == null ? null : _st.Selected as SvcRow; }

        // ------------------------------------------------------------ обновление данных

        void SvcActivate(bool on)
        {
            if (on)
            {
                if (_win == null || !_win.IsVisible) return;
                if (_sc == null) _sc = new SvcCollector();
                if (_svcTimer == null)
                {
                    _svcTimer = new DispatcherTimer();
                    _svcTimer.Interval = TimeSpan.FromSeconds(5);
                    _svcTimer.Tick += delegate { SvcRefresh(); };
                }
                if (!_svcTimer.IsEnabled) { _svcTimer.Start(); SvcRefresh(); }
            }
            else if (_svcTimer != null) _svcTimer.Stop();
        }

        void SvcRefresh()
        {
            if (_sc == null || _win == null || _svcBusy != 0) return;
            _svcBusy = 1;
            SvcCollector sc = _sc;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                List<SvcRow> rows = null;
                try { rows = sc.Sample(); }
                catch (Exception ex) { ErrorLog.Write("services refresh", ex); }
                Window w = _win;
                if (w == null) { _svcBusy = 0; return; }
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    _svcBusy = 0;
                    if (rows == null || _win == null || _tab != 2 || _st == null) return;
                    _st.SetItems(rows.ConvertAll<object>(delegate(SvcRow r) { return (object)r; }));
                    SvcUpdateStatus();
                    SvcShowDetails(SelectedSvc());
                });
            });
        }

        void SvcUpdateStatus()
        {
            if (_st == null || _svcStatus == null) return;
            int all = _st.AllCount, view = _st.ViewCount;
            if (_tabTexts[2] != null && _svcTabName.Length > 0 && all > 0) SetText(_tabTexts[2], _svcTabName + " [" + all + "]");
            // число служб — в подписи категории «Службы [N]»; в нижней строке не дублируем
            string s = "";
            // выбранная служба — в панели сведений, режим и фильтр — на чипах и в поле фильтра;
            // в строке не дублируем
            SetText(_svcStatus, s);
            SetText(_svcHint, AdminMode.IsElevated ? ""
                : Lang.S("Запуск, остановка и смена типа запуска требуют прав администратора (Настройки → Система → «Режим администратора»)",
                         "Start, stop and startup type changes need administrator rights (Settings → System → “Administrator mode”)"));
        }

        void SvcShowDetails(SvcRow r)
        {
            _svcDetLeft.Inlines.Clear();
            _svcDetRight.Inlines.Clear();
            if (r == null)
            {
                DetLine(_svcDetLeft, Lang.S("Сведения", "Details"), Lang.S("выберите службу в списке", "select a service in the list"), cMid);
                return;
            }
            DetLine(_svcDetLeft, Lang.S("Служба", "Service"), r.Display + "  ·  " + r.Name, cHi);
            DetLine(_svcDetLeft, Lang.S("Описание", "Description"), r.Description, cLabel);
            DetLine(_svcDetLeft, Lang.S("Командная строка", "Command line"), r.PathName, cLabel);
            DetLine(_svcDetRight, Lang.S("Состояние", "State"), StateText(r) + "  ·  " + StartText(r), r.Running ? cOk : cLabel);
            DetLine(_svcDetRight, Lang.S("Вход от имени", "Log on as"), r.Account, cLabel);
            DetLine(_svcDetRight, Lang.S("Процесс", "Process"), r.Pid > 0 ? "PID " + r.Pid : "", cLabel);
            DetLine(_svcDetRight, Lang.S("Компания", "Company"), r.Company, cLabel);
            DetLine(_svcDetRight, Lang.S("Остановка", "Stopping"), r.AcceptStop ? Lang.S("разрешена", "allowed") : Lang.S("не поддерживается службой", "not supported by the service"), cLabel);
        }

        // ------------------------------------------------------------ действия

        string SvcCaption { get { return Lang.S("SysWidget — службы", "SysWidget — services"); } }

        void SvcMessage(string text)
        {
            DarkDialog.Show(_win, text, SvcCaption, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        /// <summary>Запуск sc.exe через общий слой действий.</summary>
        static int RunSc(string args)
        {
            return SysActions.RunSc(args, 30000);
        }

        string ScError(int code)
        {
            switch (code)
            {
                case 5: return Lang.S("Отказано в доступе. Нужны права администратора (Настройки → Система → «Режим администратора»).", "Access denied. Administrator rights are needed (Settings → System → “Administrator mode”).");
                case 1051: return Lang.S("От этой службы зависят другие работающие службы. Сначала остановите их.", "Other running services depend on this one. Stop them first.");
                case 1056: return Lang.S("Служба уже работает.", "The service is already running.");
                case 1062: return Lang.S("Служба не запущена.", "The service is not running.");
                case 1058: return Lang.S("Службу нельзя запустить: она отключена.", "The service cannot be started: it is disabled.");
                case 1053: return Lang.S("Служба не ответила на запрос вовремя.", "The service did not respond in time.");
                case 1060: return Lang.S("Такой службы нет.", "No such service.");
                case -2: return Lang.S("Команда не завершилась за 30 секунд.", "The command did not finish in 30 seconds.");
                default: return Lang.S("Не удалось выполнить действие (код ", "The action failed (code ") + code + ").";
            }
        }

        /// <summary>Что мешает остановить или отключить службу; null — можно (после подтверждения).</summary>
        string SvcProtected(SvcRow r, bool needStop)
        {
            if (CriticalServices.Contains(r.Name))
                return Lang.S("Это служба, без которой Windows не работает: её остановка или отключение приведёт к сбою.",
                              "Windows cannot work without this service: stopping or disabling it would cause a failure.");
            if (needStop && r.Running && !r.AcceptStop)
                return Lang.S("Эта служба не поддерживает остановку.", "This service does not support stopping.");
            return null;
        }

        bool SvcWaitState(string name, string want, int seconds)
        {
            DateTime end = DateTime.Now.AddSeconds(seconds);
            while (DateTime.Now < end)
            {
                try
                {
                    using (var o = new ManagementObject("Win32_Service.Name='" + name.Replace("'", "''") + "'"))
                    {
                        o.Get();
                        if (string.Equals(Convert.ToString(o["State"]), want, StringComparison.OrdinalIgnoreCase)) return true;
                    }
                }
                catch { }
                System.Threading.Thread.Sleep(400);
            }
            return false;
        }

        void SvcAction(SvcRow r, string action)
        {
            if (r == null) { SvcMessage(Lang.S("Выберите службу в списке.", "Select a service in the list.")); return; }
            if (action != "start")
            {
                string why = SvcProtected(r, true);
                if (why != null) { SvcMessage(r.Display + "\n\n" + why); return; }
                string q = (action == "stop" ? Lang.S("Остановить службу «", "Stop the service “") : Lang.S("Перезапустить службу «", "Restart the service “"))
                         + r.Display + Lang.S("»?", "”?");
                if (DarkDialog.Show(_win, q, SvcCaption, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            }
            string name = r.Name;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                int code = 0;
                if (action == "start") code = RunSc("start \"" + name + "\"");
                else if (action == "stop") code = RunSc("stop \"" + name + "\"");
                else
                {
                    code = RunSc("stop \"" + name + "\"");
                    if (code == 0 || code == 1062) { SvcWaitState(name, "Stopped", 20); code = RunSc("start \"" + name + "\""); }
                }
                Window w = _win;
                if (w == null) return;
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    if (action == "stop" && code == 0)
                    {
                        SysActions.RecordServiceStopped(name, r.Display, "svc_stop|" + name);
                    }
                    else
                    {
                        ActionLog.Add(0, (action == "start" ? Lang.S("Запущена служба: ", "Service started: ") : action == "stop" ? Lang.S("Остановлена служба: ", "Service stopped: ") : Lang.S("Перезапущена служба: ", "Service restarted: ")) + r.Display + (code != 0 && code != 1056 ? Lang.S(" (ошибка ", " (error ") + code + ")" : ""), "");
                        if (code == 0 && action == "start")
                            ChangeLog.Record("svc", Lang.S("Запущена служба: ", "Service started: ") + r.Display, Lang.S("Остановить службу ", "Stop the service ") + r.Display, name, "stop");
                    }

                    if (code != 0 && code != 1056) SvcMessage(r.Display + "\n\n" + ScError(code));
                    SvcRefreshSoon();
                });
            });
        }

        void SvcSetStartType(SvcRow r, string mode, string title)
        {
            if (r == null) { SvcMessage(Lang.S("Выберите службу в списке.", "Select a service in the list.")); return; }
            if (mode == "disabled")
            {
                string why = SvcProtected(r, false);
                if (why != null) { SvcMessage(r.Display + "\n\n" + why); return; }
                if (DarkDialog.Show(_win, Lang.S("Отключить службу «", "Disable the service “") + r.Display + Lang.S("»?\n\nОна не будет запускаться ни автоматически, ни вручную.", "”?\n\nIt will not start automatically or manually."),
                    SvcCaption, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            }
            string name = r.Name;
            string prevArg = ChangeLog.StartArgOf(r.StartMode, r.Delayed);
            string prevTitle = r.StartMode + (r.Delayed ? Lang.S(" (отложенный)", " (delayed)") : "");
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                int code = RunSc("config \"" + name + "\" start= " + mode);
                Window w = _win;
                if (w == null) return;
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    ActionLog.Add(0, Lang.S("Тип запуска службы «", "Service startup type “") + r.Display + Lang.S("»: ", "”: ") + title + (code != 0 ? Lang.S(" (ошибка ", " (error ") + code + ")" : ""));
                    if (code == 0)
                        ChangeLog.Record("svc_type", Lang.S("Тип запуска службы «", "Service startup type “") + r.Display + Lang.S("»: ", "”: ") + title,
                            Lang.S("Вернуть тип запуска службы «", "Restore startup type of “") + r.Display + Lang.S("»: ", "”: ") + prevTitle, name, prevArg);
                    if (code != 0) SvcMessage(r.Display + "\n\n" + ScError(code));
                    SvcRefreshSoon();
                });
            });
        }

        void SvcOpenFolder(SvcRow r)
        {
            if (r == null || r.Exe.Length == 0 || !File.Exists(r.Exe)) { SvcMessage(Lang.S("У выбранной службы нет доступного файла.", "The selected service has no available file.")); return; }
            try { Process.Start("explorer.exe", "/select,\"" + r.Exe + "\""); }
            catch (Exception ex) { ErrorLog.Write("svc open folder", ex); }
        }

        void SvcWebSearch()
        {
            SvcRow r = SelectedSvc();
            if (r == null) { SvcMessage(Lang.S("Выберите службу в списке.", "Select a service in the list.")); return; }
            WebSearchGo(WebSearch.ServiceQuery(r.Name, r.Display), SvcCaption);
        }

        void SvcRefreshSoon()
        {
            if (_win == null) return;
            _win.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate { SvcRefresh(); });
        }

        void SvcTypeMenu(SvcRow r, Border anchor)
        {
            if (r == null) { SvcMessage(Lang.S("Выберите службу в списке.", "Select a service in the list.")); return; }
            var m = SvcMenuBase();
            m.Items.Add(MenuEntry(Lang.S("Автоматически", "Automatic"), delegate { SvcSetStartType(r, "auto", ""); }));
            m.Items.Add(MenuEntry(Lang.S("Автоматически (отложенный запуск)", "Automatic (delayed start)"), delegate { SvcSetStartType(r, "delayed-auto", ""); }));
            m.Items.Add(MenuEntry(Lang.S("Вручную", "Manual"), delegate { SvcSetStartType(r, "demand", ""); }));
            m.Items.Add(MenuEntry(Lang.S("Отключена", "Disabled"), delegate { SvcSetStartType(r, "disabled", ""); }));
            m.PlacementTarget = anchor;
            m.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            m.IsOpen = true;
        }

        ContextMenu SvcMenuBase()
        {
            var m = DarkMenu.Create();
            return m;
        }

        void SvcContext(SvcRow r)
        {
            var m = SvcMenuBase();
            m.Items.Add(MenuEntry(Lang.S("Запустить", "Start"), delegate { SvcAction(r, "start"); }));
            m.Items.Add(MenuEntry(Lang.S("Остановить", "Stop"), delegate { SvcAction(r, "stop"); }));
            m.Items.Add(MenuEntry(Lang.S("Перезапустить", "Restart"), delegate { SvcAction(r, "restart"); }));
            var typ = new MenuItem();
            typ.Header = Lang.S("Тип запуска", "Startup type");
            typ.Foreground = Theme.B(cHi);
            typ.Items.Add(MenuEntry(Lang.S("Автоматически", "Automatic"), delegate { SvcSetStartType(r, "auto", ""); }));
            typ.Items.Add(MenuEntry(Lang.S("Автоматически (отложенный запуск)", "Automatic (delayed start)"), delegate { SvcSetStartType(r, "delayed-auto", ""); }));
            typ.Items.Add(MenuEntry(Lang.S("Вручную", "Manual"), delegate { SvcSetStartType(r, "demand", ""); }));
            typ.Items.Add(MenuEntry(Lang.S("Отключена", "Disabled"), delegate { SvcSetStartType(r, "disabled", ""); }));
            m.Items.Add(typ);
            m.Items.Add(new Separator());
            m.Items.Add(MenuEntry(Lang.S("Открыть папку с файлом", "Open file folder"), delegate { SvcOpenFolder(r); }));
            m.Items.Add(MenuEntry(Lang.S("Найти в интернете", "Search the web"), delegate { WebSearchGo(WebSearch.ServiceQuery(r.Name, r.Display), SvcCaption); }));
            m.Items.Add(MenuEntry(Lang.S("Копировать имя службы", "Copy service name"), delegate { try { Clipboard.SetText(r.Name); } catch { } }));
            m.PlacementTarget = _st;
            m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            m.IsOpen = true;
        }
    }
}
