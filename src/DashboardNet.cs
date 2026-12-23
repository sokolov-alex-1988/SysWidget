// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace SysWidget
{
    /// <summary>
    /// Вкладка «Сеть»: все сокеты TCP и UDP (IPv4 и IPv6) с процессом-владельцем, состоянием и трафиком процесса (если идёт сбор ETW —
    /// режим администратора). Режимы «Все / Установленные / Слушают / Внешние», фильтр, панель сведений; можно закрыть TCP-соединение
    /// (права администратора), завершить процесс, открыть папку, скопировать адрес, определить имя хоста по адресу (запрос к DNS —
    /// только по кнопке). Данные раз в 3 с, пока вкладка на экране.
    /// </summary>
    public sealed partial class Dashboard
    {
        TableHost _nwHost;
        TableGrid _nt;
        DispatcherTimer _nwTimer;
        TextBlock _nwStatus, _nwHint, _nwDetLeft, _nwDetRight;
        TextBox _nwFilter;
        readonly List<Border> _nwModeChips = new List<Border>();
        readonly List<TextBlock> _nwModeTexts = new List<TextBlock>();
        Action _nwModeRefresh;
        readonly List<Border> _nwScreenChips = new List<Border>();
        readonly List<TextBlock> _nwScreenTexts = new List<TextBlock>();
        Border _nwConnDrop;
        int _nwLastConn;      // последний фильтр соединений (0–3): к нему возвращает чип «Соединения»
        int _nwBusy;
        int _nwMode;                        // 0 — все, 1 — установленные, 2 — слушают, 3 — внешние
        string _nwText = "";
        string _netTabName = "";
        Dictionary<int, long[]> _nwPrev;
        DateTime _nwPrevAt = DateTime.MinValue;
        readonly Dictionary<string, string> _nwHosts = new Dictionary<string, string>();

        FrameworkElement BuildNetView()
        {
            // окно собирается заново при каждом открытии — списки чипов не должны копить старые
            _nwModeChips.Clear();
            _nwModeTexts.Clear();
            _nwScreenChips.Clear(); _nwScreenTexts.Clear();
            _nwConnBtns.Clear();
            _nwLogBtns.Clear();
            var host = new Grid();
            host.Visibility = Visibility.Collapsed;
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // две строки: экраны вкладки (чипы), под ними кнопки, фильтр и список фильтра соединений
            var stack = new StackPanel();
            stack.Margin = new Thickness(14, 8, 14, 2);
            var screens = new WrapPanel();
            var bar = new WrapPanel();
            stack.Children.Add(screens);
            stack.Children.Add(bar);
            string[] scrNames = { Lang.S("Соединения", "Connections"), Lang.S("Журнал", "Log"), "DNS", Lang.S("Адаптеры", "Adapters"), Lang.S("Устройства", "Devices"), Lang.S("Проверка сети", "Network check"), "Wi-Fi", Lang.S("Блокировки", "Blocked") };
            for (int si = 0; si < scrNames.Length; si++)
            {
                int scr = si; TextBlock st;
                Border sc = Chip(scrNames[si], delegate { NetSetMode(scr == 0 ? _nwLastConn : scr + 3); }, out st);
                sc.Margin = new Thickness(0, 0, 6, 4);
                _nwScreenChips.Add(sc); _nwScreenTexts.Add(st);
                screens.Children.Add(sc);
            }
            TextBlock t;
            bar.Children.Add(PillBtn(Lang.S("Закрыть соединение", "Close connection"), delegate { NetClose(SelectedNet()); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Завершить процесс", "End process"), delegate { NetKill(SelectedNet()); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Определить имя", "Resolve name"), delegate { NetResolve(SelectedNet()); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Открыть папку", "Open folder"), delegate { NetOpenFolder(SelectedNet()); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Копировать адрес", "Copy address"), delegate { NetCopy(SelectedNet()); }, out t));
            NetLogPills(bar, bar.Children.Count);
            NetToolsPills(bar);

            TextBlock fl = Small(10.5, cMid);
            fl.Text = Lang.S("Фильтр:", "Filter:");
            fl.VerticalAlignment = VerticalAlignment.Center;
            fl.Margin = new Thickness(10, 0, 6, 4);
            bar.Children.Add(fl);

            _nwFilter = MakeFilter(Lang.S("Процесс, адрес, порт, имя, состояние, PID, путь", "Process, address, port, name, state, PID, path"));
            _nwFilter.TextChanged += delegate
            {
                if (_nt == null) return;
                _nwText = _nwFilter.Text.Trim();
                _nt.Refilter();
                if (_nj != null) _nj.Refilter();
                if (_nd != null) _nd.Refilter();
                if (_nwf != null) _nwf.Refilter();
                if (_nbk != null) _nbk.Refilter();
                NetUpdateStatus();
            };
            bar.Children.Add(_nwFilter);

            string[] modes = { Lang.S("Все", "All"), Lang.S("Установленные", "Established"), Lang.S("Слушают", "Listening"), Lang.S("Внешние", "External"), Lang.S("Журнал", "Log"), "DNS", Lang.S("Адаптеры", "Adapters"), Lang.S("Устройства", "Devices"), Lang.S("Проверка сети", "Network check") };
            foreach (string mn in modes) _nwModeTexts.Add(new TextBlock { Text = mn });     // названия — для строки состояния
            string[] connModes = { modes[0], modes[1], modes[2], modes[3] };
            _nwConnDrop = DropPill(Lang.S("Показать", "Show"), connModes, delegate { return _nwMode < 4 ? _nwMode : _nwLastConn; }, delegate(int i) { NetSetMode(i); }, out _nwModeRefresh);
            bar.Children.Add(_nwConnDrop);
            NetLogSubChips(bar);
            Grid.SetRow(stack, 0);
            host.Children.Add(stack);

            _nwHost = new TableHost();
            _nt = _nwHost.Table;
            _nwHost.Margin = new Thickness(14, 2, 10, 0);
            _nt.KeyOf = delegate(object o) { return ((NetRow)o).Key; };
            _nt.Include = NetInclude;
            _nt.SetColumns(NetColumns(), 0, false);
            _nt.SelectionChanged += delegate { NetUpdateStatus(); NetShowDetails(SelectedNet()); };
            _nt.ContextRequested += delegate(object o) { NetContext((NetRow)o); };
            Grid.SetRow(_nwHost, 1);
            host.Children.Add(_nwHost);
            NetLogHosts(host);
            NetToolsHosts(host);

            _nwDetBox = MakeDetails(2, out _nwDetLeft, out _nwDetRight);
            host.Children.Add(_nwDetBox);
            NetShowDetails(null);

            host.Children.Add(MakeStatusRow(3, out _nwStatus, out _nwHint));

            NetMarkModes();
            NetApplyMode();
            return host;
        }

        // ------------------------------------------------------------ столбцы и фильтр

        GridColumn[] NetColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Процесс", "Process"), Width = 200, Min = 70,
                    Text = delegate(object o) { return ((NetRow)o).Name; },
                    Color = delegate(object o) { return Theme.TextHi; } },
                new GridColumn { Title = "PID", Width = 60, Min = 40, Right = true,
                    Text = delegate(object o) { return ((NetRow)o).Pid.ToString(CultureInfo.InvariantCulture); },
                    Compare = delegate(object a, object b) { return ((NetRow)a).Pid.CompareTo(((NetRow)b).Pid); } },
                new GridColumn { Title = Lang.S("Протокол", "Protocol"), Width = 80, Min = 50,
                    Text = delegate(object o) { NetRow r = (NetRow)o; return r.Proto + (r.Family == 6 ? "6" : ""); } },
                new GridColumn { Title = Lang.S("Локальный адрес", "Local address"), Width = 200, Min = 80,
                    Text = delegate(object o) { return ((NetRow)o).Local; } },
                new GridColumn { Title = Lang.S("Удалённый адрес", "Remote address"), Width = 230, Min = 80,
                    Text = delegate(object o) { return ((NetRow)o).Remote; },
                    Color = delegate(object o) { return ((NetRow)o).External ? Theme.Accent : null; } },
                new GridColumn { Title = Lang.S("Состояние", "State"), Width = 110, Min = 60,
                    Text = delegate(object o) { return ((NetRow)o).StateText; },
                    Color = delegate(object o) { NetRow r = (NetRow)o; return r.Established ? Theme.OkColor : r.Listening ? Theme.TextLabel : Theme.TextMid; },
                    Compare = delegate(object a, object b) { return ((NetRow)a).State.CompareTo(((NetRow)b).State); } },
                new GridColumn { Title = Lang.S("Трафик процесса", "Process traffic"), Width = 120, Min = 60, Right = true,
                    Text = delegate(object o) { double v = ((NetRow)o).Traffic; return v < 0 ? "—" : ProcGrid.Rate(v); },
                    Color = delegate(object o) { double v = ((NetRow)o).Traffic; return v < 1024 ? Theme.TextMid : Theme.TextHi; },
                    Compare = delegate(object a, object b) { return ((NetRow)a).Traffic.CompareTo(((NetRow)b).Traffic); } },
                new GridColumn { Title = Lang.S("Исполняемый файл", "Executable"), Width = 300, Min = 120, Flex = true,
                    Text = delegate(object o) { return ((NetRow)o).Path; },
                    Color = delegate(object o) { return Theme.TextMid; } }
            };
        }

        static bool NetHas(string hay, string needle)
        {
            return hay != null && hay.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        bool NetInclude(object o)
        {
            NetRow r = (NetRow)o;
            if (_nwMode == 1 && !r.Established) return false;
            if (_nwMode == 2 && !r.Listening) return false;
            if (_nwMode == 3 && !r.External) return false;
            string f = _nwText ?? "";
            if (f.Length == 0) return true;
            return NetHas(r.Name, f) || NetHas(r.Local, f) || NetHas(r.Remote, f) || NetHas(r.StateText, f)
                || NetHas(r.Path, f) || NetHas(r.Pid.ToString(CultureInfo.InvariantCulture), f) || NetHas(r.Proto, f);
        }

        void NetMarkModes()
        {
            if (_nwMode < 4) _nwLastConn = _nwMode;
            if (_nwModeRefresh != null) _nwModeRefresh();
            int curScr = _nwMode < 4 ? 0 : _nwMode - 3;
            for (int i = 0; i < _nwScreenChips.Count; i++) Mark(_nwScreenChips[i], _nwScreenTexts[i], i == curScr);
        }

        void NetSetMode(int mode)
        {
            _nwMode = mode;
            Save();
            NetMarkModes();
            NetApplyMode();
            if (mode == 4 || mode == 5) NetLogRefresh();
            else if (mode >= 6) NetToolsEnter();
            else
            {
                if (_nt != null) _nt.Refilter();
                NetRefresh();
            }
            NetUpdateStatus();
        }

        NetRow SelectedNet() { return _nt == null ? null : _nt.Selected as NetRow; }

        // ------------------------------------------------------------ обновление данных

        void NetActivate(bool on)
        {
            if (on)
            {
                if (_win == null || !_win.IsVisible) return;
                NetLogSeed();
                string e = NetEtw.Use("net", true);
                if (e.Length > 0 && AdminMode.IsElevated) ErrorLog.Write("etw start", e);
                if (_nwTimer == null)
                {
                    _nwTimer = new DispatcherTimer();
                    _nwTimer.Interval = TimeSpan.FromSeconds(3);
                    _nwTimer.Tick += delegate { NetRefresh(); };
                }
                if (!_nwTimer.IsEnabled) { _nwTimer.Start(); NetRefresh(); }
                if (_njTimer != null && !_njTimer.IsEnabled) { _njTimer.Start(); NetLogRefresh(); }
            }
            else
            {
                if (_nwTimer != null) _nwTimer.Stop();
                if (_njTimer != null) _njTimer.Stop();
                NetToolsStop();
                NetEtw.Use("net", false);
            }
        }

        void NetRefresh()
        {
            if (_win == null || _nwBusy != 0 || _nwMode >= 4) return;
            _nwBusy = 1;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                List<NetRow> rows = null;
                try
                {
                    rows = NetTable.Read();
                    if (NetEtw.Running)
                    {
                        Dictionary<int, long[]> now = NetEtw.Snapshot();
                        DateTime at = DateTime.Now;
                        double dt = (at - _nwPrevAt).TotalSeconds;
                        if (_nwPrev != null && dt > 0.5)
                        {
                            foreach (NetRow r in rows)
                            {
                                long[] c, o;
                                if (now.TryGetValue(r.Pid, out c) && _nwPrev.TryGetValue(r.Pid, out o))
                                    r.Traffic = Math.Max(0, (c[0] - o[0]) + (c[1] - o[1])) / dt;
                                else r.Traffic = 0;
                            }
                        }
                        _nwPrev = now;
                        _nwPrevAt = at;
                    }
                    else _nwPrev = null;
                }
                catch (Exception ex) { ErrorLog.Write("net refresh", ex); }
                Window w = _win;
                if (w == null) { _nwBusy = 0; return; }
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    _nwBusy = 0;
                    if (rows == null || _win == null || _tab != 5 || _nt == null) return;
                    _nt.SetItems(rows.ConvertAll<object>(delegate(NetRow r) { return (object)r; }));
                    NetUpdateStatus();
                    NetShowDetails(SelectedNet());
                });
            });
        }

        void NetUpdateStatus()
        {
            if (_nt == null || _nwStatus == null) return;
            if (_nwMode == 4 || _nwMode == 5) { NetLogStatus(); return; }
            if (_nwMode >= 6) { NetToolsStatus(); return; }
            int all = _nt.AllCount, view = _nt.ViewCount;
            if (_tabTexts[5] != null && _netTabName.Length > 0 && all > 0) SetText(_tabTexts[5], _netTabName + " [" + all + "]");
            // число сокетов — в подписи вкладки «Сеть [N]»; в нижней строке не дублируем
            string s = "";
            // выбранное соединение — в панели сведений, режим и фильтр — на чипах и в поле фильтра;
            // в строке не дублируем
            SetText(_nwStatus, s);
            SetText(_nwHint, NetEtw.Running ? ""
                : AdminMode.IsElevated ? "" : Lang.S("Трафик по процессам и закрытие соединений — в режиме администратора (Настройки → Система)",
                                                       "Per-process traffic and closing connections need administrator mode (Settings → System)"));
        }

        void NetShowDetails(NetRow r)
        {
            _nwDetLeft.Inlines.Clear();
            _nwDetRight.Inlines.Clear();
            if (r == null)
            {
                DetLine(_nwDetLeft, Lang.S("Сведения", "Details"), Lang.S("выберите соединение в списке", "select a connection in the list"), cMid);
                return;
            }
            DetLine(_nwDetLeft, Lang.S("Процесс", "Process"), r.Name + "  ·  PID " + r.Pid, cHi);
            DetLine(_nwDetLeft, Lang.S("Файл", "File"), r.Path, cLabel);
            DetLine(_nwDetLeft, Lang.S("Протокол", "Protocol"), r.Proto + (r.Family == 6 ? " (IPv6)" : " (IPv4)"), cLabel);
            DetLine(_nwDetRight, Lang.S("Локально", "Local"), r.Local, cLabel);
            DetLine(_nwDetRight, Lang.S("Удалённо", "Remote"), r.Remote.Length > 0 ? r.Remote : "—", r.External ? cAccent : cLabel);
            string host;
            DetLine(_nwDetRight, Lang.S("Имя хоста", "Host name"), r.RemoteAddr.Length > 0 && _nwHosts.TryGetValue(r.RemoteAddr, out host) ? host : Lang.S("— (кнопка «Определить имя»)", "— (“Resolve name” button)"), cLabel);
            DetLine(_nwDetRight, Lang.S("Состояние", "State"), r.StateText + (r.Traffic >= 0 ? "  ·  " + Lang.S("трафик процесса ", "process traffic ") + ProcGrid.Rate(r.Traffic) : ""), r.Established ? cOk : cLabel);
        }

        // ------------------------------------------------------------ действия

        string NetCaption { get { return Lang.S("SysWidget — сеть", "SysWidget — network"); } }

        void NetMessage(string text)
        {
            DarkDialog.Show(_win, text, NetCaption, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        void NetClose(NetRow r)
        {
            if (r == null) { NetMessage(Lang.S("Выберите соединение в списке.", "Select a connection in the list.")); return; }
            if (!(r.Proto == "TCP" && r.Family == 4 && r.State == 5)) { NetMessage(r.Name + "\n\n" + Lang.S("Закрыть можно только установленное TCP-соединение IPv4.", "Only an established IPv4 TCP connection can be closed.")); return; }
            if (DarkDialog.Show(_win, Lang.S("Закрыть соединение ", "Close the connection ") + r.Local + " → " + r.Remote + "\n" + r.Name + " (PID " + r.Pid + ")?\n\n"
                + Lang.S("Программа может открыть его заново.", "The program may open it again."), NetCaption, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            string err = NetTable.Close(r);
            ActionLog.Add(0, Lang.S("Закрыто соединение: ", "Connection closed: ") + r.Name + " " + r.Remote + (err.Length > 0 ? Lang.S(" (не удалось)", " (failed)") : ""),
                err.Length > 0 ? "" : "close_conn|" + Path.GetFileNameWithoutExtension(r.Name).ToLowerInvariant());
            if (err.Length > 0) NetMessage(r.Name + "\n\n" + err);
            NetRefresh();
        }

        void NetKill(NetRow r)
        {
            if (r == null) { NetMessage(Lang.S("Выберите соединение в списке.", "Select a connection in the list.")); return; }
            if (r.Pid <= 4 || Critical.Contains(r.Name))
            { NetMessage(r.Name + "\n\n" + Lang.S("Это системный процесс Windows: его остановка приведёт к сбою или остановке системы.", "This is a Windows system process: stopping it would crash or halt the system.")); return; }
            if (SecurityProcs.IsProtected(r.Name))
            { NetMessage(r.Name + "\n\n" + Lang.S("Это процесс защитной программы: его защищает самозащита антивируса, виджет его не останавливает.", "This belongs to a security product: its antivirus self-defence protects it, and the widget does not stop it.")); return; }
            if (r.Pid == Process.GetCurrentProcess().Id)
            { NetMessage(Lang.S("Это сам SysWidget. Закройте его из меню значка в трее.", "This is SysWidget itself. Close it from the tray menu.")); return; }
            if (DarkDialog.Show(_win, Lang.S("Завершить процесс ", "End process ") + r.Name + " (PID " + r.Pid + ")?\n\n"
                + Lang.S("Несохранённые данные программы будут потеряны.", "Unsaved data of the program will be lost."), NetCaption, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            string err = "";
            try
            {
                using (Process p = Process.GetProcessById(r.Pid))
                    if (string.Equals(p.ProcessName + ".exe", r.Name, StringComparison.OrdinalIgnoreCase)) p.Kill();
            }
            catch (ArgumentException) { }
            catch (Exception ex) { err = ex.Message; ErrorLog.Write("net kill " + r.Name, ex); }
            ActionLog.Add(0, Lang.S("Завершён процесс: ", "Ended process: ") + r.Name + (err.Length > 0 ? Lang.S(" (не удалось)", " (failed)") : ""),
                err.Length > 0 ? "" : "kill|" + Path.GetFileNameWithoutExtension(r.Name).ToLowerInvariant());
            if (err.Length > 0) NetMessage(r.Name + "\n\n" + err + (AdminMode.IsElevated ? "" : "\n\n" + Lang.S("Возможно, нужны права администратора.", "Administrator rights may be needed.")));
            NetRefresh();
        }

        void NetResolve(NetRow r)
        {
            if (r == null) { NetMessage(Lang.S("Выберите соединение в списке.", "Select a connection in the list.")); return; }
            string addr = r.RemoteAddr;
            IPAddress ip;
            if (addr.Length == 0 || !IPAddress.TryParse(addr, out ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any))
            { NetMessage(Lang.S("У этого сокета нет удалённого адреса.", "This socket has no remote address.")); return; }
            _nwHosts[addr] = Lang.S("определяется…", "resolving…");
            NetShowDetails(r);
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                string name;
                try { name = Dns.GetHostEntry(ip).HostName; }
                catch { name = Lang.S("не определено", "not resolved"); }
                Window w = _win;
                if (w == null) return;
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    _nwHosts[addr] = name;
                    NetRow cur = SelectedNet();
                    if (cur != null) NetShowDetails(cur);
                });
            });
        }

        void NetOpenFolder(NetRow r)
        {
            if (r == null || r.Path.Length == 0 || !File.Exists(r.Path)) { NetMessage(Lang.S("У выбранного процесса нет доступного файла.", "The selected process has no available file.")); return; }
            try { Process.Start("explorer.exe", "/select,\"" + r.Path + "\""); }
            catch (Exception ex) { ErrorLog.Write("net open folder", ex); }
        }

        void NetCopy(NetRow r)
        {
            if (r == null) { NetMessage(Lang.S("Выберите соединение в списке.", "Select a connection in the list.")); return; }
            try { Clipboard.SetText(r.Remote.Length > 0 ? r.Remote : r.Local); } catch { }
        }

        void NetContext(NetRow r)
        {
            var m = DarkMenu.Create();
            m.Items.Add(MenuEntry(Lang.S("Закрыть соединение", "Close connection"), delegate { NetClose(r); }));
            m.Items.Add(MenuEntry(Lang.S("Завершить процесс", "End process"), delegate { NetKill(r); }));
            m.Items.Add(new Separator());
            m.Items.Add(MenuEntry(Lang.S("Определить имя хоста", "Resolve host name"), delegate { NetResolve(r); }));
            m.Items.Add(MenuEntry(Lang.S("Открыть папку с файлом", "Open file folder"), delegate { NetOpenFolder(r); }));
            m.Items.Add(MenuEntry(Lang.S("Копировать удалённый адрес", "Copy remote address"), delegate { try { Clipboard.SetText(r.Remote.Length > 0 ? r.Remote : r.Local); } catch { } }));
            m.Items.Add(MenuEntry(Lang.S("Копировать локальный адрес", "Copy local address"), delegate { try { Clipboard.SetText(r.Local); } catch { } }));
            m.PlacementTarget = _nt;
            m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            m.IsOpen = true;
        }
    }
}
