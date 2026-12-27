// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace SysWidget
{
    /// <summary>
    /// Вкладка «Сеть», режимы «Журнал» и «DNS»: что процессы открывали, принимали и закрывали (с байтами и именем сервера из
    /// ответов DNS) и какие имена они запрашивали у DNS. Данные собирает <see cref="NetLog"/> (ETW, нужны права администратора);
    /// таблицы обновляются раз в секунду, «Пауза» замораживает экран (запись продолжается), «Очистить» стирает журнал.
    /// </summary>
    public sealed partial class Dashboard
    {
        TableHost _njHost, _ndHost;
        TableGrid _nj, _nd;
        DispatcherTimer _njTimer;
        TextBlock _njSubLabel, _njPauseText;
        Action _njSubRefresh;
        Border _njPauseChip;
        readonly List<Border> _njSubChips = new List<Border>();
        readonly List<TextBlock> _njSubTexts = new List<TextBlock>();
        readonly List<UIElement> _nwConnBtns = new List<UIElement>();
        readonly List<UIElement> _nwLogBtns = new List<UIElement>();
        bool _njPaused, _njSeeded, _njBusy;
        int _njSub = 1;                       // 0 — все, 1 — внешние, 2 — только новые процессы

        // ------------------------------------------------------------ сборка

        /// <summary>Кнопки журнала в панели действий. Кнопки сокетов — это первые <paramref name="connCount"/> элементов панели.</summary>
        void NetLogPills(WrapPanel bar, int connCount)
        {
            for (int i = 0; i < connCount; i++) _nwConnBtns.Add(bar.Children[i]);
            TextBlock t;
            _njPauseChip = PillBtn(Lang.S("Пауза", "Pause"), delegate { NetLogTogglePause(); }, out _njPauseText);
            bar.Children.Add(_njPauseChip);
            _nwLogBtns.Add(_njPauseChip);
            Border b = PillBtn(Lang.S("Очистить", "Clear"), delegate { NetLog.Clear(); NetLogRefresh(); }, out t);
            bar.Children.Add(b); _nwLogBtns.Add(b);
            b = PillBtn(Lang.S("Завершить процесс", "End process"), delegate { NetKill(NetLogSelectedRow()); }, out t);
            bar.Children.Add(b); _nwLogBtns.Add(b);
            b = PillBtn(Lang.S("Открыть папку", "Open folder"), delegate { NetOpenFolder(NetLogSelectedRow()); }, out t);
            bar.Children.Add(b); _nwLogBtns.Add(b);
            b = PillBtn(Lang.S("Копировать", "Copy"), delegate { NetLogCopy(); }, out t);
            bar.Children.Add(b); _nwLogBtns.Add(b);
            b = PillBtn(Lang.S("Захват pktmon (30 с)", "pktmon capture (30 s)"), delegate { NetPktMon(); }, out t);
            b.ToolTip = Theme.Tip(Lang.S("Встроенный монитор пакетов Windows: 30 секунд записи заголовков и первых 128 байт каждого пакета в видимом окне консоли, затем файл pcapng в папке данных.",
                "Built-in Windows Packet Monitor: 30 seconds recording headers and the first 128 bytes of every packet in a visible console, then a pcapng file in the data folder."));
            bar.Children.Add(b); _nwLogBtns.Add(b);
        }

        /// <summary>Подрежимы журнала («Показать: все / внешние / новые процессы») — видны только в режиме «Журнал».</summary>
        void NetLogSubChips(WrapPanel bar)
        {
            _njSubChips.Clear();
            _njSubTexts.Clear();
            _njSubLabel = null;      // подпись входит в выпадающий список
            string[] subs = { Lang.S("Все", "All"), Lang.S("Внешние", "External"), Lang.S("Новые процессы", "New processes") };
            foreach (string sn in subs) _njSubTexts.Add(new TextBlock { Text = sn });
            Border drop = DropPill(Lang.S("Показать", "Show"), subs, delegate { return _njSub; },
                delegate(int i) { _njSub = i; Save(); if (_nj != null) _nj.Refilter(); NetUpdateStatus(); }, out _njSubRefresh);
            _njSubChips.Add(drop);
            bar.Children.Add(drop);
            NetLogMarkSub();
        }

        void NetLogMarkSub()
        {
            if (_njSubRefresh != null) _njSubRefresh();
        }

        /// <summary>Таблицы журнала и DNS — в той же строке окна, что и таблица сокетов; видна одна из трёх.</summary>
        void NetLogHosts(Grid host)
        {
            _njHost = new TableHost();
            _nj = _njHost.Table;
            _njHost.Margin = new Thickness(14, 2, 10, 0);
            _njHost.Visibility = Visibility.Collapsed;
            _nj.KeyOf = delegate(object o) { return ((FlowRow)o).Id.ToString(CultureInfo.InvariantCulture); };
            _nj.Include = NetLogInclude;
            _nj.SetColumns(NetLogColumns(), 0, true);
            _nj.SelectionChanged += delegate { NetUpdateStatus(); NetLogDetails(); };
            _nj.ContextRequested += delegate(object o) { NetLogContext(o as FlowRow); };
            Grid.SetRow(_njHost, 1);
            host.Children.Add(_njHost);

            _ndHost = new TableHost();
            _nd = _ndHost.Table;
            _ndHost.Margin = new Thickness(14, 2, 10, 0);
            _ndHost.Visibility = Visibility.Collapsed;
            _nd.KeyOf = delegate(object o) { return ((DnsRow)o).Id.ToString(CultureInfo.InvariantCulture); };
            _nd.Include = NetDnsInclude;
            _nd.SetColumns(NetDnsColumns(), 0, true);
            _nd.SelectionChanged += delegate { NetUpdateStatus(); NetLogDetails(); };
            _nd.ContextRequested += delegate(object o) { NetDnsContext(o as DnsRow); };
            Grid.SetRow(_ndHost, 1);
            host.Children.Add(_ndHost);

            if (_njTimer == null)
            {
                _njTimer = new DispatcherTimer();
                _njTimer.Interval = TimeSpan.FromSeconds(1);
                _njTimer.Tick += delegate { NetTick(); };
            }
        }

        /// <summary>Таблица, которая сейчас на экране (для экспорта в CSV).</summary>
        TableGrid NetActiveTable()
        {
            if (_nwMode == 4) return _nj;
            if (_nwMode == 5) return _nd;
            if (_nwMode == 6) return _na;
            if (_nwMode == 7) return _nv;
            if (_nwMode == 8) return null;
            return _nt;
        }

        // ------------------------------------------------------------ столбцы

        static string NetBytes(long b)
        {
            if (b <= 0) return "0";
            if (b < 1024) return b.ToString(CultureInfo.InvariantCulture) + " " + Lang.S("Б", "B");
            double v = b / 1024.0;
            if (v < 1024) return v.ToString(v < 10 ? "0.0" : "0", CultureInfo.CurrentCulture) + " " + Lang.S("КБ", "KB");
            v /= 1024;
            if (v < 1024) return v.ToString(v < 10 ? "0.0" : "0", CultureInfo.CurrentCulture) + " " + Lang.S("МБ", "MB");
            v /= 1024;
            return v.ToString("0.0", CultureInfo.CurrentCulture) + " " + Lang.S("ГБ", "GB");
        }

        /// <summary>Цвет имени процесса в журнале: красный — впервые вышел в сеть, оранжевый — внешний обмен у файла без подписи.</summary>
        static string FlowNameColor(FlowRow f)
        {
            if (f.NewProc) return Theme.WarnColor;
            if (f.Path.Length > 0 && f.External)
            {
                SigInfo si = SigCheck.Get(f.Path);
                if (si != null && si.Status == 2) return Theme.BattMidColor;
            }
            return Theme.TextHi;
        }

        GridColumn[] NetLogColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Время", "Time"), Width = 72, Min = 56,
                    Text = delegate(object o) { return ((FlowRow)o).Start.ToString("HH:mm:ss", CultureInfo.InvariantCulture); },
                    Color = delegate(object o) { return Theme.TextLabel; },
                    Compare = delegate(object a, object b) { return ((FlowRow)a).Id.CompareTo(((FlowRow)b).Id); } },
                new GridColumn { Title = Lang.S("Процесс", "Process"), Width = 170, Min = 70,
                    Text = delegate(object o) { return ((FlowRow)o).Name; },
                    Color = delegate(object o) { return FlowNameColor((FlowRow)o); } },
                new GridColumn { Title = "PID", Width = 56, Min = 40, Right = true,
                    Text = delegate(object o) { return ((FlowRow)o).Pid.ToString(CultureInfo.InvariantCulture); },
                    Compare = delegate(object a, object b) { return ((FlowRow)a).Pid.CompareTo(((FlowRow)b).Pid); } },
                new GridColumn { Title = Lang.S("Протокол", "Protocol"), Width = 74, Min = 50,
                    Text = delegate(object o) { FlowRow f = (FlowRow)o; return f.Proto + (f.Family == 6 ? "6" : ""); } },
                new GridColumn { Title = Lang.S("Напр.", "Dir."), Width = 52, Min = 40,
                    Text = delegate(object o) { return ((FlowRow)o).Inbound ? "←" : "→"; },
                    Color = delegate(object o) { return ((FlowRow)o).Inbound ? Theme.BattMidColor : Theme.TextLabel; } },
                new GridColumn { Title = Lang.S("Удалённый адрес", "Remote address"), Width = 220, Min = 80,
                    Text = delegate(object o) { return ((FlowRow)o).Remote; },
                    Color = delegate(object o) { return ((FlowRow)o).External ? Theme.Accent : null; } },
                new GridColumn { Title = Lang.S("Имя (из DNS)", "Name (from DNS)"), Width = 230, Min = 80,
                    Text = delegate(object o) { return ((FlowRow)o).Domain; },
                    Color = delegate(object o) { return Theme.TextLabel; } },
                new GridColumn { Title = Lang.S("↑ Отправлено", "↑ Sent"), Width = 92, Min = 60, Right = true,
                    Text = delegate(object o) { return NetBytes(((FlowRow)o).Tx); },
                    Compare = delegate(object a, object b) { return ((FlowRow)a).Tx.CompareTo(((FlowRow)b).Tx); } },
                new GridColumn { Title = Lang.S("↓ Принято", "↓ Received"), Width = 92, Min = 60, Right = true,
                    Text = delegate(object o) { return NetBytes(((FlowRow)o).Rx); },
                    Compare = delegate(object a, object b) { return ((FlowRow)a).Rx.CompareTo(((FlowRow)b).Rx); } },
                new GridColumn { Title = Lang.S("Состояние", "State"), Width = 90, Min = 60,
                    Text = delegate(object o) { return ((FlowRow)o).Status == 0 ? Lang.S("идёт", "active") : Lang.S("закрыто", "closed"); },
                    Color = delegate(object o) { return ((FlowRow)o).Status == 0 ? Theme.OkColor : Theme.TextMid; },
                    Compare = delegate(object a, object b) { return ((FlowRow)a).Status.CompareTo(((FlowRow)b).Status); } },
                new GridColumn { Title = Lang.S("Исполняемый файл", "Executable"), Width = 300, Min = 120, Flex = true,
                    Text = delegate(object o) { return ((FlowRow)o).Path; },
                    Color = delegate(object o) { return Theme.TextMid; } }
            };
        }

        GridColumn[] NetDnsColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Время", "Time"), Width = 72, Min = 56,
                    Text = delegate(object o) { return ((DnsRow)o).Last.ToString("HH:mm:ss", CultureInfo.InvariantCulture); },
                    Color = delegate(object o) { return Theme.TextLabel; },
                    Compare = delegate(object a, object b) { return ((DnsRow)a).Last.CompareTo(((DnsRow)b).Last); } },
                new GridColumn { Title = Lang.S("Процесс", "Process"), Width = 170, Min = 70,
                    Text = delegate(object o) { return ((DnsRow)o).Name; },
                    Color = delegate(object o) { return Theme.TextHi; } },
                new GridColumn { Title = "PID", Width = 56, Min = 40, Right = true,
                    Text = delegate(object o) { return ((DnsRow)o).Pid.ToString(CultureInfo.InvariantCulture); },
                    Compare = delegate(object a, object b) { return ((DnsRow)a).Pid.CompareTo(((DnsRow)b).Pid); } },
                new GridColumn { Title = Lang.S("Имя", "Name"), Width = 280, Min = 100,
                    Text = delegate(object o) { return ((DnsRow)o).Domain; },
                    Color = delegate(object o) { return ((DnsRow)o).Failed ? Theme.WarnColor : Theme.Accent; } },
                new GridColumn { Title = Lang.S("Тип", "Type"), Width = 62, Min = 40,
                    Text = delegate(object o) { return ((DnsRow)o).TypeText; } },
                new GridColumn { Title = Lang.S("Результат", "Result"), Width = 130, Min = 70,
                    Text = delegate(object o) { return ((DnsRow)o).StatusText; },
                    Color = delegate(object o) { return ((DnsRow)o).Failed ? Theme.WarnColor : Theme.TextMid; } },
                new GridColumn { Title = Lang.S("Запросов", "Queries"), Width = 76, Min = 50, Right = true,
                    Text = delegate(object o) { return ((DnsRow)o).Count.ToString(CultureInfo.InvariantCulture); },
                    Compare = delegate(object a, object b) { return ((DnsRow)a).Count.CompareTo(((DnsRow)b).Count); } },
                new GridColumn { Title = Lang.S("Ответ", "Answer"), Width = 400, Min = 120, Flex = true,
                    Text = delegate(object o) { return ((DnsRow)o).Answer; },
                    Color = delegate(object o) { return Theme.TextLabel; } }
            };
        }

        // ------------------------------------------------------------ фильтры

        bool NetLogInclude(object o)
        {
            FlowRow f = (FlowRow)o;
            if (_njSub == 1 && !f.External) return false;
            if (_njSub == 2 && !f.NewProc) return false;
            string t = _nwText ?? "";
            if (t.Length == 0) return true;
            return NetHas(f.Name, t) || NetHas(f.Remote, t) || NetHas(f.Local, t) || NetHas(f.Domain, t) || NetHas(f.Proto, t)
                || NetHas(f.Path, t) || NetHas(f.Pid.ToString(CultureInfo.InvariantCulture), t);
        }

        bool NetDnsInclude(object o)
        {
            DnsRow d = (DnsRow)o;
            string t = _nwText ?? "";
            if (t.Length == 0) return true;
            return NetHas(d.Name, t) || NetHas(d.Domain, t) || NetHas(d.Answer, t) || NetHas(d.TypeText, t)
                || NetHas(d.Path, t) || NetHas(d.Pid.ToString(CultureInfo.InvariantCulture), t);
        }

        // ------------------------------------------------------------ обновление

        void NetLogRefresh()
        {
            if (_win == null || _njBusy || (_nwMode != 4 && _nwMode != 5)) return;
            _njBusy = true;
            int mode = _nwMode;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                List<object> items = null;
                try
                {
                    if (mode == 4) items = NetLog.FlowSnapshot().ConvertAll<object>(delegate(FlowRow f) { return (object)f; });
                    else items = NetLog.DnsSnapshot().ConvertAll<object>(delegate(DnsRow d) { return (object)d; });
                }
                catch (Exception ex) { ErrorLog.Write("netlog refresh", ex); }
                Window w = _win;
                if (w == null) { _njBusy = false; return; }
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    _njBusy = false;
                    if (items == null || _win == null || _tab != 5 || _nwMode != mode) return;
                    if (mode == 4 && _nj != null) _nj.SetItems(items);
                    else if (mode == 5 && _nd != null) _nd.SetItems(items);
                    NetUpdateStatus();
                    NetLogDetails();
                });
            });
        }

        void NetLogTogglePause()
        {
            _njPaused = !_njPaused;
            if (_njPauseText != null) SetText(_njPauseText, _njPaused ? Lang.S("Продолжить", "Resume") : Lang.S("Пауза", "Pause"));
            if (!_njPaused) NetLogRefresh();
            NetUpdateStatus();
        }

        /// <summary>Первый запуск записи: запомнить процессы, которые уже были в сети, — «новыми» станут только появившиеся позже.</summary>
        void NetLogSeed()
        {
            if (_njSeeded) return;
            _njSeeded = true;
            try
            {
                var keys = new List<string>();
                foreach (NetRow r in NetTable.Read()) keys.Add(r.Path.Length > 0 ? r.Path : r.Name);
                NetLog.Seed(keys);
            }
            catch (Exception ex) { ErrorLog.Write("netlog seed", ex); }
        }

        void NetLogStatus()
        {
            if (_nwStatus == null) return;
            string s;
            if (_nwMode == 4 && _nj != null)
            {
                s = Lang.S("Соединений в журнале: ", "Connections in the log: ") + _nj.AllCount;
                if (_nj.ViewCount != _nj.AllCount) s += Lang.S("  (показано ", "  (shown ") + _nj.ViewCount + ")";
                int fresh = 0;
                foreach (object o in NetLog.FlowSnapshot().ConvertAll<object>(delegate(FlowRow f) { return (object)f; })) if (((FlowRow)o).NewProc) fresh++;
                s += "     " + Lang.S("новых процессов: ", "new processes: ") + fresh;
            }
            else if (_nd != null)
            {
                s = Lang.S("Запросов DNS: ", "DNS queries: ") + _nd.AllCount;
                if (_nd.ViewCount != _nd.AllCount) s += Lang.S("  (показано ", "  (shown ") + _nd.ViewCount + ")";
            }
            else return;
            // фильтр уже виден в поле фильтра — в строке не дублируем
            if (_njPaused) s += "     " + Lang.S("ПАУЗА", "PAUSED");
            SetText(_nwStatus, s);
            SetText(_nwHint, NetEtw.Running
                ? Lang.S("Запись идёт, пока открыта вкладка «Сеть» или «Процессы»; журнал хранится только в памяти", "Recording runs while the Network or Processes tab is open; the log is kept in memory only")
                : Lang.S("Запись не запущена", "Recording is not running"));
        }

        // ------------------------------------------------------------ сведения и действия

        FlowRow NetLogSelectedFlow() { return _nj == null ? null : _nj.Selected as FlowRow; }
        DnsRow NetLogSelectedDns() { return _nd == null ? null : _nd.Selected as DnsRow; }

        /// <summary>Выбранная строка журнала или DNS в виде строки таблицы сокетов — для общих действий (завершить процесс, открыть папку).</summary>
        NetRow NetLogSelectedRow()
        {
            FlowRow f = _nwMode == 4 ? NetLogSelectedFlow() : null;
            if (f != null) return FlowAsRow(f);
            DnsRow d = _nwMode == 5 ? NetLogSelectedDns() : null;
            if (d != null) return new NetRow { Pid = d.Pid, Name = d.Name, Path = d.Path };
            return null;
        }

        static NetRow FlowAsRow(FlowRow f)
        {
            return new NetRow { Proto = f.Proto, Family = f.Family, LocalAddr = f.LocalAddr, LocalPort = f.LocalPort,
                RemoteAddr = f.RemoteAddr, RemotePort = f.RemotePort, Pid = f.Pid, Name = f.Name, Path = f.Path };
        }

        void NetLogCopy()
        {
            string text = null;
            if (_nwMode == 4) { FlowRow f = NetLogSelectedFlow(); if (f != null) text = f.Remote + (f.Domain.Length > 0 ? "  " + f.Domain : ""); }
            else { DnsRow d = NetLogSelectedDns(); if (d != null) text = d.Domain; }
            if (text == null) { NetMessage(Lang.S("Выберите строку в списке.", "Select a row in the list.")); return; }
            try { Clipboard.SetText(text); } catch { }
        }

        /// <summary>Захват трафика встроенным pktmon: подтверждение, затем видимое окно консоли с правами администратора.</summary>
        void NetPktMon()
        {
            string cap = Lang.S("Захват pktmon", "pktmon capture");
            if (!PktMon.Available)
            {
                DarkDialog.Show(_win, Lang.S("pktmon.exe не найден: он входит в Windows 10 1809 и новее. Захват пакетов недоступен.",
                    "pktmon.exe was not found: it ships with Windows 10 1809 and newer. Packet capture is unavailable."),
                    cap, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string msg = Lang.S("Снять трафик встроенным монитором пакетов Windows (pktmon)?\n\n• Откроется окно консоли.\n• 30 секунд будут записаны заголовки и первые 128 байт каждого сетевого пакета.\n• Затем файл сохранится в папку данных как pktmon-дата-время.pcapng (открывается в Wireshark).\n• Ничего никуда не отправляется; сеть работает как обычно.\n\nЗахват можно прервать, закрыв окно консоли.",
                "Capture traffic with the built-in Windows Packet Monitor (pktmon)?\n\n• A console window will open.\n• For 30 seconds headers and the first 128 bytes of every network packet are recorded.\n• Then the file is saved to the data folder as pktmon-date-time.pcapng (open it in Wireshark).\n• Nothing is sent anywhere; the network keeps working as usual.\n\nYou can stop the capture by closing the console window.");
            if (DarkDialog.Show(_win, msg, cap, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            string err = PktMon.StartCapture(30);
            if (err.Length > 0) DarkDialog.Show(_win, err, cap, MessageBoxButton.OK, MessageBoxImage.Warning);
            else ActionLog.Add(0, Lang.S("Сеть: запущен захват pktmon на 30 с", "Network: pktmon capture started for 30 s"));
        }

        void NetLogDetails()
        {
            if (_nwDetLeft == null || (_nwMode != 4 && _nwMode != 5)) return;
            _nwDetLeft.Inlines.Clear();
            _nwDetRight.Inlines.Clear();
            if (_nwMode == 4)
            {
                FlowRow f = NetLogSelectedFlow();
                if (f == null) { DetLine(_nwDetLeft, Lang.S("Сведения", "Details"), Lang.S("выберите соединение в журнале", "select a connection in the log"), cMid); return; }
                DetLine(_nwDetLeft, Lang.S("Процесс", "Process"), f.Name + "  ·  PID " + f.Pid, cHi);
                DetLine(_nwDetLeft, Lang.S("Файл", "File"), f.Path, cLabel);
                SigInfo si = f.Path.Length > 0 ? SigCheck.Get(f.Path) : null;
                string sig = f.Path.Length == 0 ? "—" : si == null ? Lang.S("проверяется…", "checking…")
                    : si.Status == 1 ? Lang.S("действительна", "valid") + (si.Publisher.Length > 0 ? ": " + si.Publisher : "")
                    : si.Status == 2 ? Lang.S("нет подписи", "not signed") : si.Note.Length > 0 ? si.Note : Lang.S("есть проблема с подписью", "signature problem");
                DetLine(_nwDetLeft, Lang.S("Подпись", "Signature"), sig, si != null && si.Status != 1 ? Theme.BattMidColor : cLabel);
                string note = (f.NewProc ? Lang.S("впервые вышел в сеть с начала записи", "first network activity since recording started") : "")
                    + (f.NewProc && f.Earlier ? "; " : "")
                    + (f.Earlier ? Lang.S("соединение открыто до начала записи — время приблизительное", "connection was opened before recording — time is approximate") : "");
                if (note.Length > 0) DetLine(_nwDetLeft, Lang.S("Заметка", "Note"), note, f.NewProc ? Theme.WarnColor : cLabel);
                DetLine(_nwDetRight, Lang.S("Протокол", "Protocol"), f.Proto + (f.Family == 6 ? " (IPv6)" : " (IPv4)") + "  ·  " + (f.Inbound ? Lang.S("входящее", "inbound") : Lang.S("исходящее", "outbound")), cLabel);
                DetLine(_nwDetRight, Lang.S("Локально", "Local"), f.Local, cLabel);
                DetLine(_nwDetRight, Lang.S("Удалённо", "Remote"), f.Remote, f.External ? cAccent : cLabel);
                DetLine(_nwDetRight, Lang.S("Имя (из DNS)", "Name (from DNS)"), f.Domain.Length > 0 ? f.Domain : Lang.S("— процессы не запрашивали это имя за время записи", "— no process asked for this name while recording"), cLabel);
                DetLine(_nwDetRight, Lang.S("Трафик", "Traffic"), Lang.S("отправлено ", "sent ") + NetBytes(f.Tx) + Lang.S(", принято ", ", received ") + NetBytes(f.Rx)
                    + "  ·  " + f.Start.ToString("HH:mm:ss") + (f.Status == 0 ? Lang.S(" — идёт", " — active") : " — " + f.Last.ToString("HH:mm:ss")), f.Status == 0 ? cOk : cLabel);
                return;
            }
            DnsRow d = NetLogSelectedDns();
            if (d == null) { DetLine(_nwDetLeft, Lang.S("Сведения", "Details"), Lang.S("выберите запрос в списке", "select a query in the list"), cMid); return; }
            DetLine(_nwDetLeft, Lang.S("Процесс", "Process"), d.Name + "  ·  PID " + d.Pid, cHi);
            DetLine(_nwDetLeft, Lang.S("Файл", "File"), d.Path, cLabel);
            DetLine(_nwDetLeft, Lang.S("Запросов", "Queries"), d.Count + "  ·  " + d.First.ToString("HH:mm:ss") + " — " + d.Last.ToString("HH:mm:ss"), cLabel);
            DetLine(_nwDetRight, Lang.S("Имя", "Name"), d.Domain + "  (" + d.TypeText + ")", cAccent);
            DetLine(_nwDetRight, Lang.S("Результат", "Result"), d.StatusText, d.Failed ? Theme.WarnColor : cOk);
            DetLine(_nwDetRight, Lang.S("Ответ", "Answer"), d.Answer.Length > 0 ? d.Answer : "—", cLabel);
        }

        void NetLogContext(FlowRow f)
        {
            if (f == null) return;
            var m = DarkMenu.Create();
            m.Items.Add(MenuEntry(Lang.S("Завершить процесс", "End process"), delegate { NetKill(FlowAsRow(f)); }));
            m.Items.Add(MenuEntry(Lang.S("Открыть папку с файлом", "Open file folder"), delegate { NetOpenFolder(FlowAsRow(f)); }));
            m.Items.Add(new Separator());
            m.Items.Add(MenuEntry(Lang.S("Копировать удалённый адрес", "Copy remote address"), delegate { try { Clipboard.SetText(f.Remote); } catch { } }));
            if (f.Domain.Length > 0)
                m.Items.Add(MenuEntry(Lang.S("Копировать имя", "Copy name"), delegate { try { Clipboard.SetText(f.Domain); } catch { } }));
            m.Items.Add(MenuEntry(Lang.S("Копировать путь к файлу", "Copy file path"), delegate { try { if (f.Path.Length > 0) Clipboard.SetText(f.Path); } catch { } }));
            m.PlacementTarget = _nj;
            m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            m.IsOpen = true;
        }

        void NetDnsContext(DnsRow d)
        {
            if (d == null) return;
            var m = DarkMenu.Create();
            m.Items.Add(MenuEntry(Lang.S("Копировать имя", "Copy name"), delegate { try { Clipboard.SetText(d.Domain); } catch { } }));
            m.Items.Add(MenuEntry(Lang.S("Копировать ответ", "Copy answer"), delegate { try { Clipboard.SetText(d.Answer); } catch { } }));
            m.Items.Add(new Separator());
            m.Items.Add(MenuEntry(Lang.S("Завершить процесс", "End process"), delegate { NetKill(new NetRow { Pid = d.Pid, Name = d.Name, Path = d.Path }); }));
            m.Items.Add(MenuEntry(Lang.S("Открыть папку с файлом", "Open file folder"), delegate { NetOpenFolder(new NetRow { Pid = d.Pid, Name = d.Name, Path = d.Path }); }));
            m.PlacementTarget = _nd;
            m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            m.IsOpen = true;
        }
    }
}
