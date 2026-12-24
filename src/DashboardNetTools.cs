// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace SysWidget
{
    /// <summary>
    /// Вкладка «Сеть», режимы «Адаптеры» (скорость и график ↑↓ по каждому адаптеру), «Устройства» (таблица соседей без сканирования
    /// сети: IP, MAC, производитель, имя по кнопке) и «Диагностика» (ping с графиком задержки и потерь до шлюза и выбранного
    /// адреса, трассировка, проверка порта, поиск в DNS). Сеть используется только по вашему нажатию кнопок диагностики.
    /// </summary>
    public sealed partial class Dashboard
    {
        TableHost _naHost, _nvHost;
        TableGrid _na, _nv;
        NetChart _naChart;
        TextBlock _naLegend;
        Border _nwDetBox;
        Grid _ngHost;
        TextBox _ngTarget, _ngPort, _ngOut;
        NetChart _ngChart;
        TextBlock _ngStats, _ngPingLabel, _ngTraceLabel;
        readonly List<UIElement> _nwAdBtns = new List<UIElement>();
        readonly List<UIElement> _nwDevBtns = new List<UIElement>();
        List<AdapterRow> _naRows = new List<AdapterRow>();
        List<ArpRow> _nvRows = new List<ArpRow>();
        readonly Dictionary<string, string> _nvNames = new Dictionary<string, string>();
        string _naSel = "";
        bool _naBusy, _nvBusy;
        int _nvTick;

        // диагностика
        DispatcherTimer _ngTimer;
        bool _ngPinging, _ngPingBusy, _ngBusy, _ngCancel;
        IPAddress _ngTgIp, _ngGwIp;
        readonly List<double> _ngGw = new List<double>();
        readonly List<double> _ngTg = new List<double>();
        PingStat _ngGwStat = new PingStat(), _ngTgStat = new PingStat();
        string _ngTgName = "";

        sealed class PingStat
        {
            public int Sent, Lost, JitN;
            public double Min = double.MaxValue, Max, Sum, Last = double.NaN, Prev = double.NaN, JitSum;
            public void Add(double rtt)
            {
                Sent++;
                if (double.IsNaN(rtt)) { Lost++; Last = double.NaN; return; }
                if (rtt < Min) Min = rtt;
                if (rtt > Max) Max = rtt;
                Sum += rtt;
                if (!double.IsNaN(Prev)) { JitSum += Math.Abs(rtt - Prev); JitN++; }
                Prev = rtt;
                Last = rtt;
            }
            public string Text(string label, string addr)
            {
                if (Sent == 0) return label + (addr.Length > 0 ? " " + addr : "") + ": …";
                int ok = Sent - Lost;
                string s = label + (addr.Length > 0 ? " " + addr : "") + ": " + (double.IsNaN(Last) ? Lang.S("нет ответа", "no reply") : Last.ToString("0", CultureInfo.CurrentCulture) + " " + Lang.S("мс", "ms"));
                if (ok > 0)
                    s += "  ·  " + Lang.S("мин ", "min ") + Min.ToString("0", CultureInfo.CurrentCulture) + " / " + Lang.S("сред ", "avg ") + (Sum / ok).ToString("0.0", CultureInfo.CurrentCulture)
                       + " / " + Lang.S("макс ", "max ") + Max.ToString("0", CultureInfo.CurrentCulture)
                       + (JitN > 0 ? "  ·  " + Lang.S("джиттер ", "jitter ") + (JitSum / JitN).ToString("0.0", CultureInfo.CurrentCulture) : "");
                s += "  ·  " + Lang.S("потери ", "loss ") + Lost + "/" + Sent + " (" + (100.0 * Lost / Sent).ToString("0", CultureInfo.CurrentCulture) + "%)";
                return s;
            }
        }

        // ------------------------------------------------------------ сборка

        void NetToolsPills(WrapPanel bar)
        {
            _nwAdBtns.Clear();
            _nwDevBtns.Clear();
            TextBlock t;
            Border b = PillBtn(Lang.S("Копировать", "Copy"), delegate { NetAdapterCopy(); }, out t);
            bar.Children.Add(b); _nwAdBtns.Add(b);

            b = PillBtn(Lang.S("Обновить", "Refresh"), delegate { NetDevicesRefresh(); }, out t);
            bar.Children.Add(b); _nwDevBtns.Add(b);
            b = PillBtn(Lang.S("Определить имя", "Resolve name"), delegate { NetDeviceResolve(NetDeviceSelected()); }, out t);
            bar.Children.Add(b); _nwDevBtns.Add(b);
            b = PillBtn(Lang.S("Определить все имена", "Resolve all names"), delegate { NetDeviceResolveAll(); }, out t);
            bar.Children.Add(b); _nwDevBtns.Add(b);
            b = PillBtn(Lang.S("Скачать список производителей", "Download vendor list"), delegate { NetDeviceDownloadOui(); }, out t);
            bar.Children.Add(b); _nwDevBtns.Add(b);
            b = PillBtn(Lang.S("Копировать IP", "Copy IP"), delegate { NetDeviceCopy(false); }, out t);
            bar.Children.Add(b); _nwDevBtns.Add(b);
            b = PillBtn(Lang.S("Копировать MAC", "Copy MAC"), delegate { NetDeviceCopy(true); }, out t);
            bar.Children.Add(b); _nwDevBtns.Add(b);
            NetWifiPills(bar);
        }

        void NetToolsHosts(Grid host)
        {
            // ---- адаптеры: таблица сверху, график выбранного адаптера снизу
            var ag = new Grid();
            ag.Margin = new Thickness(14, 2, 10, 0);
            ag.Visibility = Visibility.Collapsed;
            ag.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star) });
            ag.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            ag.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3, GridUnitType.Star) });
            _naHost = new TableHost();
            _na = _naHost.Table;
            _na.KeyOf = delegate(object o) { return ((AdapterRow)o).Id; };
            _na.Include = NetAdapterInclude;
            _na.SetColumns(NetAdapterColumns(), 0, false);
            _na.SelectionChanged += delegate { AdapterRow r = _na.Selected as AdapterRow; if (r != null) _naSel = r.Id; NetAdaptersShow(); NetUpdateStatus(); };
            Grid.SetRow(_naHost, 0);
            ag.Children.Add(_naHost);
            _naLegend = Small(10.5, cLabel);
            _naLegend.Margin = new Thickness(2, 8, 0, 4);
            Grid.SetRow(_naLegend, 1);
            ag.Children.Add(_naLegend);
            _naChart = new NetChart();
            _naChart.Points = 120;
            _naChart.MinTop = 10240;
            _naChart.Fmt = delegate(double v) { return ProcGrid.Rate(v); };
            _naChart.XLeft = Lang.S("−2 мин", "−2 min");
            _naChart.XRight = Lang.S("сейчас", "now");
            _naChart.EmptyText = Lang.S("Нет обмена", "No traffic");
            Grid.SetRow(_naChart, 2);
            ag.Children.Add(_naChart);
            Grid.SetRow(ag, 1);
            host.Children.Add(ag);
            _naGrid = ag;

            // ---- устройства
            _nvHost = new TableHost();
            _nv = _nvHost.Table;
            _nvHost.Margin = new Thickness(14, 2, 10, 0);
            _nvHost.Visibility = Visibility.Collapsed;
            _nv.KeyOf = delegate(object o) { return ((ArpRow)o).Key; };
            _nv.Include = NetDeviceInclude;
            _nv.SetColumns(NetDeviceColumns(), 0, false);
            _nv.SelectionChanged += delegate { NetUpdateStatus(); NetToolsDetails(); };
            _nv.ContextRequested += delegate(object o) { NetDeviceContext(o as ArpRow); };
            Grid.SetRow(_nvHost, 1);
            host.Children.Add(_nvHost);

            NetWifiHosts(host);      // «Wi-Fi» и «Блокировки»

            // ---- диагностика
            _ngHost = NetDiagBuild();
            _ngHost.Visibility = Visibility.Collapsed;
            Grid.SetRow(_ngHost, 1);
            host.Children.Add(_ngHost);
        }

        Grid _naGrid;

        static Visibility NetVis(bool on) { return on ? Visibility.Visible : Visibility.Collapsed; }

        /// <summary>Показать нужные таблицы и кнопки под текущий режим вкладки «Сеть».</summary>
        void NetApplyMode()
        {
            int m = _nwMode;
            bool sock = m < 4, jr = m == 4, dns = m == 5, ad = m == 6, dev = m == 7, dg = m == 8, wf = m == 9, bk = m == 10;
            if (_nwHost != null) _nwHost.Visibility = NetVis(sock);
            if (_njHost != null) _njHost.Visibility = NetVis(jr);
            if (_ndHost != null) _ndHost.Visibility = NetVis(dns);
            if (_naGrid != null) _naGrid.Visibility = NetVis(ad);
            if (_nvHost != null) _nvHost.Visibility = NetVis(dev);
            if (_ngHost != null) _ngHost.Visibility = NetVis(dg);
            if (_nwfHost != null) _nwfHost.Visibility = NetVis(wf);
            if (_nbkHost != null) _nbkHost.Visibility = NetVis(bk);
            foreach (UIElement e in _nwConnBtns) e.Visibility = NetVis(sock);
            if (_nwConnDrop != null) _nwConnDrop.Visibility = NetVis(sock);
            foreach (UIElement e in _nwLogBtns) e.Visibility = NetVis(jr || dns);
            foreach (UIElement e in _nwAdBtns) e.Visibility = NetVis(ad);
            foreach (UIElement e in _nwDevBtns) e.Visibility = NetVis(dev);
            foreach (UIElement e in _nwWifiBtns) e.Visibility = NetVis(wf);
            foreach (UIElement e in _nwBlkBtns) e.Visibility = NetVis(bk);
            if (_njSubLabel != null) _njSubLabel.Visibility = NetVis(jr);
            foreach (Border c in _njSubChips) c.Visibility = NetVis(jr);
            if (_nwFilter != null)
            {
                _nwFilter.Visibility = NetVis(!(ad || dg));
                Panel pp = _nwFilter.Parent as Panel;
                if (pp != null)
                {
                    int i = pp.Children.IndexOf(_nwFilter);
                    if (i > 0) pp.Children[i - 1].Visibility = NetVis(!(ad || dg));
                }
            }
            if (_nwDetBox != null) _nwDetBox.Visibility = NetVis(!dg);
            if (!dg) NetDiagStopPing(false);
            if (sock) NetShowDetails(SelectedNet());
            else NetToolsDetails();
            if (m >= 6) NetUpdateStatus();
        }

        // ------------------------------------------------------------ общий такт и сведения

        /// <summary>Раз в секунду, пока открыта вкладка «Сеть»: снимать скорость адаптеров (история копится всегда) и обновлять показанное.</summary>
        void NetTick()
        {
            if (_win == null) return;
            if (!_naBusy)
            {
                _naBusy = true;
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    List<AdapterRow> rows = null;
                    try { rows = NetAdapters.Sample(); }
                    catch (Exception ex) { ErrorLog.Write("adapters sample", ex); }
                    Window w = _win;
                    if (w == null) { _naBusy = false; return; }
                    w.Dispatcher.BeginInvoke((Action)delegate
                    {
                        _naBusy = false;
                        if (rows == null || _win == null) return;
                        _naRows = rows;
                        if (_nwMode == 6 && _tab == 5) NetAdaptersShow();
                    });
                });
            }
            if (_nwMode == 4 || _nwMode == 5) { if (!_njPaused) NetLogRefresh(); }
            else if (_nwMode == 7) { if (++_nvTick % 5 == 0) NetDevicesRefresh(); }
            // периодическое обновление Wi-Fi — пассивное (без активного сканирования): активный WlanScan каждые 10 с
            // поднимал пинг текущего соединения, теперь он только по кнопке «Найти сети заново» и при открытии экрана
            else if (_nwMode == 9) { if (_nwfTick++ % 10 == 0) NetWifiRefresh(false); }
            else if (_nwMode == 10) { if (!_nbkLoaded) NetBlockRefresh(); }
        }

        /// <summary>Первый показ режима: сразу заполнить таблицу.</summary>
        void NetToolsEnter()
        {
            if (_nwMode == 6) { if (_naRows.Count > 0) NetAdaptersShow(); NetTick(); }
            else if (_nwMode == 7) NetDevicesRefresh();
            else if (_nwMode == 9) { NetWifiShow(); _nwfTick = 0; NetWifiRefresh(true); }
            else if (_nwMode == 10) NetBlockRefresh();
        }

        void NetToolsStatus()
        {
            if (_nwStatus == null) return;
            string s = "", hint = "";
            if (_nwMode == 6 && _na != null)
            {
                s = Lang.S("Адаптеров: ", "Adapters: ") + _na.AllCount;
                if (_na.ViewCount != _na.AllCount) s += Lang.S("  (показано ", "  (shown ") + _na.ViewCount + ")";
                int up = 0;
                foreach (AdapterRow r in _naRows) if (r.IsUp) up++;
                s += "     " + Lang.S("работает: ", "up: ") + up;
                hint = Lang.S("Скорость — по счётчикам системы, раз в секунду; график хранит последние 2 минуты", "Speed comes from system counters once a second; the chart keeps the last 2 minutes");
            }
            else if (_nwMode == 7 && _nv != null)
            {
                s = Lang.S("Устройств: ", "Devices: ") + _nv.AllCount;
                if (_nv.ViewCount != _nv.AllCount) s += Lang.S("  (показано ", "  (shown ") + _nv.ViewCount + ")";
                hint = Lang.S("Только устройства, с которыми компьютер недавно обменивался пакетами; сеть не сканируется. ", "Only devices this computer recently exchanged packets with; the network is not scanned. ")
                    + (NetOui.HasFile ? "" : Lang.S("Для названий производителей положите oui.txt (список IEEE) в папку данных.", "For vendor names put oui.txt (the IEEE list) into the data folder."));
            }
            else if (_nwMode == 9) s = NetWifiStatusText(out hint);
            else if (_nwMode == 10) s = NetBlockStatusText(out hint);
            else if (_nwMode == 8)
            {
                s = Lang.S("Диагностика: ping, трассировка, порт, DNS", "Diagnostics: ping, trace, port, DNS");
                if (_ngPinging) s += "     " + Lang.S("идёт ping", "pinging");
                hint = Lang.S("Сеть используется только по вашим нажатиям; ping идёт, пока открыт этот режим", "The network is used only when you press a button; ping runs while this mode is open");
            }
            SetText(_nwStatus, s);
            SetText(_nwHint, hint);
        }

        void NetToolsDetails()
        {
            if (_nwDetLeft == null) return;
            _nwDetLeft.Inlines.Clear();
            _nwDetRight.Inlines.Clear();
            if (_nwMode == 9) { NetWifiDetails(); return; }
            if (_nwMode == 10) { NetBlockDetails(); return; }
            if (_nwMode == 6)
            {
                AdapterRow r = NetAdapterSelected();
                if (r == null) { DetLine(_nwDetLeft, Lang.S("Сведения", "Details"), Lang.S("выберите адаптер в списке", "select an adapter in the list"), cMid); return; }
                DetLine(_nwDetLeft, Lang.S("Адаптер", "Adapter"), r.Name + "  ·  " + r.Kind, cHi);
                DetLine(_nwDetLeft, Lang.S("Описание", "Description"), r.Desc, cLabel);
                DetLine(_nwDetLeft, Lang.S("Состояние", "State"), r.Status + (r.LinkSpeed > 0 ? "  ·  " + Lang.S("скорость линка ", "link speed ") + LinkText(r.LinkSpeed) : ""), r.IsUp ? cOk : cMid);
                DetLine(_nwDetRight, "IP", r.Ip, cLabel);
                DetLine(_nwDetRight, "MAC", r.Mac, cLabel);
                DetLine(_nwDetRight, Lang.S("Всего", "Total"), Lang.S("принято ", "received ") + NetBytes(r.Rx) + Lang.S(", отправлено ", ", sent ") + NetBytes(r.Tx), cLabel);
                return;
            }
            if (_nwMode == 7)
            {
                ArpRow d = NetDeviceSelected();
                if (d == null) { DetLine(_nwDetLeft, Lang.S("Сведения", "Details"), Lang.S("выберите устройство в списке", "select a device in the list"), cMid); return; }
                string nm;
                DetLine(_nwDetLeft, Lang.S("Адрес", "Address"), d.Ip + "  ·  " + (d.Family == 6 ? "IPv6" : "IPv4"), cHi);
                DetLine(_nwDetLeft, "MAC", d.Mac, cLabel);
                DetLine(_nwDetLeft, Lang.S("Производитель", "Vendor"), d.Vendor.Length > 0 ? d.Vendor : Lang.S("— неизвестно (нужен список oui.txt)", "— unknown (needs oui.txt)"), cLabel);
                DetLine(_nwDetRight, Lang.S("Интерфейс", "Interface"), d.IfName, cLabel);
                DetLine(_nwDetRight, Lang.S("Запись", "Entry"), d.Family == 6 ? d.State : d.Kind, cLabel);
                DetLine(_nwDetRight, Lang.S("Имя", "Name"), _nvNames.TryGetValue(d.Ip, out nm) ? nm : Lang.S("— (кнопка «Определить имя»)", "— (“Resolve name” button)"), cLabel);
            }
        }

        static string LinkText(long bps)
        {
            if (bps >= 1000000000L) return (bps / 1000000000.0).ToString("0.#", CultureInfo.CurrentCulture) + " " + Lang.S("Гбит/с", "Gbit/s");
            if (bps >= 1000000L) return (bps / 1000000.0).ToString("0", CultureInfo.CurrentCulture) + " " + Lang.S("Мбит/с", "Mbit/s");
            return (bps / 1000.0).ToString("0", CultureInfo.CurrentCulture) + " " + Lang.S("кбит/с", "kbit/s");
        }

        // ------------------------------------------------------------ адаптеры

        GridColumn[] NetAdapterColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Адаптер", "Adapter"), Width = 190, Min = 80,
                    Text = delegate(object o) { return ((AdapterRow)o).Name; },
                    Color = delegate(object o) { return ((AdapterRow)o).IsUp ? Theme.TextHi : Theme.TextMid; } },
                new GridColumn { Title = Lang.S("Тип", "Type"), Width = 100, Min = 50,
                    Text = delegate(object o) { return ((AdapterRow)o).Kind; } },
                new GridColumn { Title = Lang.S("Состояние", "State"), Width = 100, Min = 60,
                    Text = delegate(object o) { return ((AdapterRow)o).Status; },
                    Color = delegate(object o) { return ((AdapterRow)o).IsUp ? Theme.OkColor : Theme.TextMid; } },
                new GridColumn { Title = "IP", Width = 150, Min = 60,
                    Text = delegate(object o) { return ((AdapterRow)o).Ip; } },
                new GridColumn { Title = Lang.S("↓ Принимает", "↓ Down"), Width = 100, Min = 60, Right = true,
                    Text = delegate(object o) { return ProcGrid.Rate(((AdapterRow)o).Down); },
                    Color = delegate(object o) { return ((AdapterRow)o).Down < 1024 ? Theme.TextMid : Theme.Accent; },
                    Compare = delegate(object a, object b) { return ((AdapterRow)a).Down.CompareTo(((AdapterRow)b).Down); } },
                new GridColumn { Title = Lang.S("↑ Отдаёт", "↑ Up"), Width = 100, Min = 60, Right = true,
                    Text = delegate(object o) { return ProcGrid.Rate(((AdapterRow)o).Up); },
                    Color = delegate(object o) { return ((AdapterRow)o).Up < 1024 ? Theme.TextMid : Theme.OkColor; },
                    Compare = delegate(object a, object b) { return ((AdapterRow)a).Up.CompareTo(((AdapterRow)b).Up); } },
                new GridColumn { Title = Lang.S("Линк", "Link"), Width = 90, Min = 50, Right = true,
                    Text = delegate(object o) { long s = ((AdapterRow)o).LinkSpeed; return s > 0 && s < 9000000000000L ? LinkText(s) : ""; },
                    Compare = delegate(object a, object b) { return ((AdapterRow)a).LinkSpeed.CompareTo(((AdapterRow)b).LinkSpeed); } },
                new GridColumn { Title = Lang.S("Принято всего", "Total received"), Width = 110, Min = 60, Right = true,
                    Text = delegate(object o) { return NetBytes(((AdapterRow)o).Rx); },
                    Compare = delegate(object a, object b) { return ((AdapterRow)a).Rx.CompareTo(((AdapterRow)b).Rx); } },
                new GridColumn { Title = Lang.S("Отправлено всего", "Total sent"), Width = 120, Min = 60, Right = true,
                    Text = delegate(object o) { return NetBytes(((AdapterRow)o).Tx); },
                    Compare = delegate(object a, object b) { return ((AdapterRow)a).Tx.CompareTo(((AdapterRow)b).Tx); } },
                new GridColumn { Title = Lang.S("Описание", "Description"), Width = 280, Min = 100, Flex = true,
                    Text = delegate(object o) { return ((AdapterRow)o).Desc; },
                    Color = delegate(object o) { return Theme.TextMid; } }
            };
        }

        bool NetAdapterInclude(object o)
        {
            string t = _nwText ?? "";
            if (t.Length == 0) return true;
            AdapterRow r = (AdapterRow)o;
            return NetHas(r.Name, t) || NetHas(r.Desc, t) || NetHas(r.Ip, t) || NetHas(r.Mac, t) || NetHas(r.Kind, t);
        }

        AdapterRow NetAdapterSelected() { return _na == null ? null : _na.Selected as AdapterRow; }

        /// <summary>Заполнить таблицу и график выбранного адаптера (без выбора — самого загруженного из работающих).</summary>
        void NetAdaptersShow()
        {
            if (_na == null) return;
            _na.SetItems(_naRows.ConvertAll<object>(delegate(AdapterRow r) { return (object)r; }));
            AdapterRow cur = null;
            foreach (AdapterRow r in _naRows) if (r.Id == _naSel) cur = r;
            if (cur == null)
            {
                double best = -1;
                foreach (AdapterRow r in _naRows)
                    if (r.IsUp && r.Down + r.Up > best) { best = r.Down + r.Up; cur = r; }
                if (cur == null && _naRows.Count > 0) cur = _naRows[0];
            }
            if (cur == null)
            {
                _naChart.Set(new List<ChartLine>());
                _naLegend.Text = "";
                return;
            }
            double[] d, u;
            NetAdapters.History(cur.Id, out d, out u);
            var lines = new List<ChartLine>();
            lines.Add(new ChartLine { Name = "↓", Color = Theme.Accent, Data = d, Area = true });
            lines.Add(new ChartLine { Name = "↑", Color = Theme.OkColor, Data = u });
            _naChart.Set(lines);
            _naLegend.Text = cur.Name + "     ↓ " + ProcGrid.Rate(cur.Down) + "     ↑ " + ProcGrid.Rate(cur.Up)
                + (_naSel.Length == 0 ? "     " + Lang.S("(самый загруженный; выберите строку, чтобы смотреть другой)", "(the busiest; select a row to see another)") : "");
            NetToolsDetails();
            NetUpdateStatus();
        }

        void NetAdapterCopy()
        {
            AdapterRow r = NetAdapterSelected();
            if (r == null) { NetMessage(Lang.S("Выберите адаптер в списке.", "Select an adapter in the list.")); return; }
            try { Clipboard.SetText(r.Name + "  " + r.Ip + "  " + r.Mac); } catch { }
        }

        // ------------------------------------------------------------ устройства

        GridColumn[] NetDeviceColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = "IP", Width = 220, Min = 80,
                    Text = delegate(object o) { return ((ArpRow)o).Ip; },
                    Color = delegate(object o) { return Theme.TextHi; },
                    Compare = delegate(object a, object b) { return string.CompareOrdinal(IpSortKey(((ArpRow)a).Ip), IpSortKey(((ArpRow)b).Ip)); } },
                new GridColumn { Title = "MAC", Width = 140, Min = 80,
                    Text = delegate(object o) { return ((ArpRow)o).Mac; } },
                new GridColumn { Title = Lang.S("Производитель", "Vendor"), Width = 240, Min = 80,
                    Text = delegate(object o) { return ((ArpRow)o).Vendor; },
                    Color = delegate(object o) { string v = ((ArpRow)o).Vendor; return v.Length == 0 ? Theme.TextMid : Theme.TextLabel; } },
                new GridColumn { Title = Lang.S("Имя", "Name"), Width = 220, Min = 80,
                    Text = delegate(object o) { string n; return _nvNames.TryGetValue(((ArpRow)o).Ip, out n) ? n : ""; },
                    Color = delegate(object o) { return Theme.Accent; } },
                new GridColumn { Title = Lang.S("Запись", "Entry"), Width = 110, Min = 60,
                    Text = delegate(object o) { ArpRow r = (ArpRow)o; return r.Family == 6 ? r.State : r.Kind; },
                    Color = delegate(object o) { return Theme.TextMid; } },
                new GridColumn { Title = Lang.S("Интерфейс", "Interface"), Width = 200, Min = 80, Flex = true,
                    Text = delegate(object o) { return ((ArpRow)o).IfName; },
                    Color = delegate(object o) { return Theme.TextMid; } }
            };
        }

        /// <summary>Ключ для сортировки адресов по числам: IPv4 — по октетам, IPv6 — после них.</summary>
        static string IpSortKey(string ip)
        {
            IPAddress a;
            if (!IPAddress.TryParse(ip, out a)) return "9" + ip;
            byte[] b = a.GetAddressBytes();
            var sb = new StringBuilder(b.Length == 4 ? "0" : "1");
            foreach (byte x in b) sb.Append(x.ToString("000", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        bool NetDeviceInclude(object o)
        {
            string t = _nwText ?? "";
            if (t.Length == 0) return true;
            ArpRow r = (ArpRow)o;
            string nm;
            return NetHas(r.Ip, t) || NetHas(r.Mac, t) || NetHas(r.Vendor, t) || NetHas(r.IfName, t)
                || (_nvNames.TryGetValue(r.Ip, out nm) && NetHas(nm, t));
        }

        ArpRow NetDeviceSelected() { return _nv == null ? null : _nv.Selected as ArpRow; }

        void NetDevicesRefresh()
        {
            if (_win == null || _nvBusy) return;
            _nvBusy = true;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                List<ArpRow> rows = null;
                try { rows = NetArp.Read(); }
                catch (Exception ex) { ErrorLog.Write("devices read", ex); }
                Window w = _win;
                if (w == null) { _nvBusy = false; return; }
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    _nvBusy = false;
                    if (rows == null || _win == null || _nv == null) return;
                    _nvRows = rows;
                    if (_nwMode == 7) { _nv.SetItems(rows.ConvertAll<object>(delegate(ArpRow r) { return (object)r; })); NetUpdateStatus(); NetToolsDetails(); }
                });
            });
        }

        void NetDeviceResolve(ArpRow r)
        {
            if (r == null) { NetMessage(Lang.S("Выберите устройство в списке.", "Select a device in the list.")); return; }
            IPAddress ip;
            if (!IPAddress.TryParse(r.Ip, out ip)) return;
            _nvNames[r.Ip] = Lang.S("определяется…", "resolving…");
            _nv.Refilter();
            System.Threading.ThreadPool.QueueUserWorkItem(delegate { NetDeviceResolveOne(r.Ip, ip); });
        }

        void NetDeviceResolveAll()
        {
            var list = new List<ArpRow>(_nvRows);
            if (list.Count == 0) return;
            foreach (ArpRow r in list) if (!_nvNames.ContainsKey(r.Ip)) _nvNames[r.Ip] = Lang.S("определяется…", "resolving…");
            _nv.Refilter();
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                int n = 0;
                foreach (ArpRow r in list)
                {
                    if (++n > 64) break;
                    IPAddress ip;
                    if (IPAddress.TryParse(r.Ip, out ip)) NetDeviceResolveOne(r.Ip, ip);
                }
            });
        }

        void NetDeviceResolveOne(string key, IPAddress ip)
        {
            string name;
            try { name = Dns.GetHostEntry(ip).HostName; }
            catch { name = Lang.S("не определено", "not resolved"); }
            Window w = _win;
            if (w == null) return;
            w.Dispatcher.BeginInvoke((Action)delegate
            {
                _nvNames[key] = name;
                if (_nv != null) _nv.Refilter();
                NetToolsDetails();
            });
        }

        /// <summary>Скачать официальный список производителей IEEE (около 6 МБ) — только по подтверждению пользователя.</summary>
        void NetDeviceDownloadOui()
        {
            if (DarkDialog.Show(_win, Lang.S("Скачать список производителей сетевых устройств (IEEE, около 6 МБ)?\n\nАдрес: ", "Download the list of network device vendors (IEEE, about 6 MB)?\n\nAddress: ")
                + NetOui.ListUrl + "\n\n" + Lang.S("Это единственное обращение вкладки в интернет; файл oui.txt сохранится в папке данных программы. Передаётся только запрос на файл.", "This is the only internet request of the tab; oui.txt is saved in the program data folder. Only a request for the file is sent."),
                NetCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            NgStatusNote(Lang.S("Скачивается список производителей…", "Downloading the vendor list…"));
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                string err = NetOui.Download(AppPaths.File_("oui.txt"));
                Window w = _win;
                if (w == null) return;
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    if (err.Length > 0) NetMessage(Lang.S("Не удалось скачать список:\n\n", "Could not download the list:\n\n") + err);
                    else ActionLog.Add(0, Lang.S("Скачан список производителей IEEE", "IEEE vendor list downloaded"));
                    NetDevicesRefresh();
                });
            });
        }

        void NgStatusNote(string s)
        {
            if (_nwHint != null) SetText(_nwHint, s);
        }

        void NetDeviceCopy(bool mac)
        {
            ArpRow r = NetDeviceSelected();
            if (r == null) { NetMessage(Lang.S("Выберите устройство в списке.", "Select a device in the list.")); return; }
            try { Clipboard.SetText(mac ? r.Mac : r.Ip); } catch { }
        }

        void NetDeviceContext(ArpRow r)
        {
            if (r == null) return;
            var m = DarkMenu.Create();
            m.Items.Add(MenuEntry(Lang.S("Определить имя", "Resolve name"), delegate { NetDeviceResolve(r); }));
            m.Items.Add(new Separator());
            m.Items.Add(MenuEntry(Lang.S("Копировать IP", "Copy IP"), delegate { try { Clipboard.SetText(r.Ip); } catch { } }));
            m.Items.Add(MenuEntry(Lang.S("Копировать MAC", "Copy MAC"), delegate { try { Clipboard.SetText(r.Mac); } catch { } }));
            m.PlacementTarget = _nv;
            m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            m.IsOpen = true;
        }

        // ------------------------------------------------------------ диагностика

        Grid NetDiagBuild()
        {
            var g = new Grid();
            g.Margin = new Thickness(14, 4, 10, 0);
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var bar = new WrapPanel();
            TextBlock l = Small(10.5, cMid);
            l.Text = Lang.S("Адрес или имя:", "Address or name:");
            l.VerticalAlignment = VerticalAlignment.Center;
            l.Margin = new Thickness(0, 0, 6, 4);
            bar.Children.Add(l);
            _ngTarget = MakeFilter(Lang.S("Куда проверять: IP-адрес или имя (например, 1.1.1.1 или example.com). Пусто — только шлюз", "Where to check: an IP address or a name (e.g. 1.1.1.1 or example.com). Empty — gateway only"));
            _ngTarget.Width = 230;
            bar.Children.Add(_ngTarget);
            TextBlock pl = Small(10.5, cMid);
            pl.Text = Lang.S("Порт:", "Port:");
            pl.VerticalAlignment = VerticalAlignment.Center;
            pl.Margin = new Thickness(0, 0, 6, 4);
            bar.Children.Add(pl);
            _ngPort = MakeFilter(Lang.S("Номер TCP-порта для проверки", "TCP port to check"));
            _ngPort.Width = 60;
            _ngPort.Text = "443";
            bar.Children.Add(_ngPort);
            TextBlock t;
            bar.Children.Add(PillBtn(Lang.S("▶ Ping с графиком", "▶ Ping with chart"), delegate { NetDiagTogglePing(); }, out _ngPingLabel));
            bar.Children.Add(PillBtn(Lang.S("Трассировка", "Trace route"), delegate { NetDiagTrace(); }, out _ngTraceLabel));
            bar.Children.Add(PillBtn(Lang.S("Проверить порт", "Check port"), delegate { NetDiagPort(); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Найти в DNS", "DNS lookup"), delegate { NetDiagDns(); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Очистить", "Clear"), delegate { _ngOut.Clear(); }, out t));
            Grid.SetRow(bar, 0);
            g.Children.Add(bar);

            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5, GridUnitType.Star) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6, GridUnitType.Star) });

            _ngOut = new TextBox();
            _ngOut.IsReadOnly = true;
            _ngOut.AcceptsReturn = true;
            _ngOut.TextWrapping = TextWrapping.NoWrap;
            _ngOut.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _ngOut.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            _ngOut.FontFamily = new FontFamily("Consolas");
            _ngOut.FontSize = Theme.Fs(10.5);
            _ngOut.Background = Theme.B(cCard);
            _ngOut.Foreground = Theme.B(cHi);
            _ngOut.CaretBrush = Theme.B(cHi);
            _ngOut.BorderBrush = Theme.B(cEdge);
            _ngOut.BorderThickness = new Thickness(1);
            _ngOut.Padding = new Thickness(6, 4, 6, 4);
            _ngOut.Margin = new Thickness(0, 4, 8, 0);
            _ngOut.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), SettingsWindow.ScrollBarStyle());
            Grid.SetColumn(_ngOut, 0);
            body.Children.Add(_ngOut);

            var right = new Grid();
            right.Margin = new Thickness(0, 4, 0, 0);
            right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _ngStats = Small(10.5, cLabel);
            _ngStats.TextWrapping = TextWrapping.Wrap;
            _ngStats.Margin = new Thickness(2, 0, 0, 6);
            _ngStats.Text = Lang.S("График задержки и потерь: введите адрес (или оставьте пустым — только шлюз) и нажмите «Ping с графиком»", "Latency and loss chart: enter an address (or leave empty for the gateway only) and press “Ping with chart”");
            Grid.SetRow(_ngStats, 0);
            right.Children.Add(_ngStats);
            _ngChart = new NetChart();
            _ngChart.Points = 120;
            _ngChart.MinTop = 10;
            _ngChart.Fmt = delegate(double v) { return v.ToString("0", CultureInfo.CurrentCulture) + " " + Lang.S("мс", "ms"); };
            _ngChart.XLeft = Lang.S("−2 мин", "−2 min");
            _ngChart.XRight = Lang.S("сейчас", "now");
            _ngChart.EmptyText = Lang.S("Ping не запущен", "Ping is not running");
            Grid.SetRow(_ngChart, 1);
            right.Children.Add(_ngChart);
            Grid.SetColumn(right, 1);
            body.Children.Add(right);
            Grid.SetRow(body, 1);
            g.Children.Add(body);

            if (_ngTimer == null)
            {
                _ngTimer = new DispatcherTimer();
                _ngTimer.Interval = TimeSpan.FromSeconds(1);
                _ngTimer.Tick += delegate { NetDiagPingTick(); };
            }
            return g;
        }

        void NgLog(string s)
        {
            if (_ngOut == null) return;
            _ngOut.AppendText(DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  " + s + "\r\n");
            if (_ngOut.LineCount > 700)
            {
                string t = _ngOut.Text;
                int cut = 0;
                for (int i = 0; i < 100; i++) { int nl = t.IndexOf('\n', cut); if (nl < 0) break; cut = nl + 1; }
                _ngOut.Text = t.Substring(cut);
            }
            _ngOut.ScrollToEnd();
        }

        void NgPost(string s)
        {
            Window w = _win;
            if (w == null) return;
            w.Dispatcher.BeginInvoke((Action)delegate { if (_win != null) NgLog(s); });
        }

        bool NgTarget(out string host)
        {
            host = _ngTarget.Text.Trim();
            if (host.Length > 0) return true;
            NgLog(Lang.S("Укажите адрес или имя.", "Enter an address or a name."));
            return false;
        }

        // ---- ping с графиком

        void NetDiagTogglePing()
        {
            if (_ngPinging) { NetDiagStopPing(true); return; }
            string host = _ngTarget.Text.Trim();
            string gw = NetDiag.Gateway();
            if (host.Length == 0 && gw.Length == 0) { NgLog(Lang.S("Нет шлюза — укажите адрес или имя.", "No gateway — enter an address or a name.")); return; }
            _ngPinging = true;
            SetText(_ngPingLabel, Lang.S("■ Остановить ping", "■ Stop ping"));
            _ngGw.Clear(); _ngTg.Clear();
            _ngGwStat = new PingStat(); _ngTgStat = new PingStat();
            _ngGwIp = null; _ngTgIp = null; _ngTgName = host;
            _ngPingBusy = true;                                 // пока определяем адреса, такты пропускаются
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                IPAddress tip = host.Length > 0 ? NetDiag.Resolve(host) : null;
                IPAddress gip = null;
                if (gw.Length > 0) IPAddress.TryParse(gw, out gip);
                Window w = _win;
                if (w == null) return;
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    if (_win == null || !_ngPinging) { _ngPingBusy = false; return; }
                    if (host.Length > 0 && tip == null)
                    {
                        NgLog(Lang.S("Не удалось определить адрес «", "Could not resolve “") + host + "».");
                        if (gip == null) { _ngPingBusy = false; NetDiagStopPing(false); return; }
                    }
                    _ngTgIp = tip; _ngGwIp = gip;
                    NgLog(Lang.S("Ping: ", "Ping: ") + (tip != null ? host + (host == tip.ToString() ? "" : " [" + tip + "]") : "—")
                        + (gip != null ? Lang.S(", шлюз ", ", gateway ") + gip : ""));
                    _ngPingBusy = false;
                    _ngTimer.Start();
                    NetDiagPingTick();
                });
            });
        }

        void NetDiagStopPing(bool log)
        {
            bool was = _ngPinging;
            _ngPinging = false;
            if (_ngTimer != null) _ngTimer.Stop();
            if (_ngPingLabel != null) SetText(_ngPingLabel, Lang.S("▶ Ping с графиком", "▶ Ping with chart"));
            if (was && log && _ngOut != null)
            {
                if (_ngTgIp != null) NgLog(_ngTgStat.Text(Lang.S("Итог", "Summary"), _ngTgName));
                if (_ngGwIp != null) NgLog(_ngGwStat.Text(Lang.S("Итог, шлюз", "Summary, gateway"), _ngGwIp.ToString()));
            }
        }

        void NetDiagPingTick()
        {
            if (!_ngPinging || _ngPingBusy || _win == null) return;
            _ngPingBusy = true;
            IPAddress tip = _ngTgIp, gip = _ngGwIp;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                double t = double.NaN, g = double.NaN;
                try
                {
                    Action pt = delegate { if (tip != null) { IPStatus s; IPAddress f; double r = NetDiag.PingOnce(tip, 1000, 128, out s, out f); t = r < 0 ? double.NaN : r; } };
                    Action pg = delegate { if (gip != null) { IPStatus s; IPAddress f; double r = NetDiag.PingOnce(gip, 1000, 128, out s, out f); g = r < 0 ? double.NaN : r; } };
                    System.Threading.Tasks.Parallel.Invoke(pt, pg);
                }
                catch (Exception ex) { ErrorLog.Write("ping tick", ex); }
                Window w = _win;
                if (w == null) { _ngPingBusy = false; return; }
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    _ngPingBusy = false;
                    if (_win == null || !_ngPinging) return;
                    try
                    {
                    if (tip != null) { _ngTg.Add(t); _ngTgStat.Add(t); if (_ngTg.Count > 600) _ngTg.RemoveAt(0); }
                    if (gip != null) { _ngGw.Add(g); _ngGwStat.Add(g); if (_ngGw.Count > 600) _ngGw.RemoveAt(0); }
                    var lines = new List<ChartLine>();
                    if (gip != null) lines.Add(new ChartLine { Name = Lang.S("Шлюз", "Gateway"), Color = Theme.TextLabel, Data = _ngGw.ToArray() });
                    if (tip != null) lines.Add(new ChartLine { Name = _ngTgName, Color = Theme.Accent, Data = _ngTg.ToArray(), Area = true });
                    _ngChart.Set(lines);
                    var sb = new StringBuilder();
                    if (tip != null) sb.Append(_ngTgStat.Text(_ngTgName, tip.ToString() == _ngTgName ? "" : tip.ToString()));
                    if (gip != null) { if (sb.Length > 0) sb.Append("\n"); sb.Append(_ngGwStat.Text(Lang.S("Шлюз", "Gateway"), gip.ToString())); }
                    _ngStats.Text = sb.ToString();
                    }
                    catch (Exception ex) { ErrorLog.Write("ping ui", ex); }
                });
            });
        }

        // ---- трассировка

        void NetDiagTrace()
        {
            if (_ngBusy) { _ngCancel = true; return; }
            string host;
            if (!NgTarget(out host)) return;
            _ngBusy = true; _ngCancel = false;
            SetText(_ngTraceLabel, Lang.S("■ Остановить", "■ Stop"));
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    IPAddress ip = NetDiag.Resolve(host);
                    if (ip == null) { NgPost(Lang.S("Не удалось определить адрес «", "Could not resolve “") + host + "»."); return; }
                    NgPost(Lang.S("Трассировка до ", "Trace to ") + host + (host == ip.ToString() ? "" : " [" + ip + "]") + Lang.S(", не более 30 прыжков", ", up to 30 hops"));
                    int silent = 0;
                    for (int ttl = 1; ttl <= 30 && !_ngCancel; ttl++)
                    {
                        IPStatus st; IPAddress from;
                        double rtt = NetDiag.PingOnce(ip, 1500, ttl, out st, out from);
                        string num = ttl.ToString(CultureInfo.InvariantCulture).PadLeft(2);
                        if (st == IPStatus.TimedOut || from == null)
                        {
                            silent++;
                            NgPost(num + "   *    " + Lang.S("нет ответа", "no reply"));
                            if (silent >= 6) { NgPost(Lang.S("Нет ответа шесть прыжков подряд — остановлено.", "No reply for six hops in a row — stopped.")); break; }
                            continue;
                        }
                        silent = 0;
                        string ms = rtt < 1 ? "<1 " + Lang.S("мс", "ms") : rtt.ToString("0", CultureInfo.InvariantCulture) + " " + Lang.S("мс", "ms");
                        NgPost(num + "   " + ms.PadRight(8) + "  " + from);
                        if (st == IPStatus.Success) { NgPost(Lang.S("Трассировка завершена.", "Trace complete.")); break; }
                    }
                    if (_ngCancel) NgPost(Lang.S("Остановлено.", "Stopped."));
                }
                catch (Exception ex) { ErrorLog.Write("net trace", ex); NgPost(Lang.S("Ошибка: ", "Error: ") + ex.Message); }
                finally
                {
                    _ngBusy = false;
                    Window w = _win;
                    if (w != null) w.Dispatcher.BeginInvoke((Action)delegate { if (_ngTraceLabel != null) SetText(_ngTraceLabel, Lang.S("Трассировка", "Trace route")); });
                }
            });
        }

        // ---- порт

        void NetDiagPort()
        {
            if (_ngBusy) { NgLog(Lang.S("Дождитесь окончания трассировки или остановите её.", "Wait for the trace to finish or stop it.")); return; }
            string host;
            if (!NgTarget(out host)) return;
            int port;
            if (!int.TryParse(_ngPort.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port) || port < 1 || port > 65535)
            { NgLog(Lang.S("Порт — число от 1 до 65535.", "The port is a number from 1 to 65535.")); return; }
            _ngBusy = true;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    IPAddress ip = NetDiag.Resolve(host);
                    if (ip == null) { NgPost(Lang.S("Не удалось определить адрес «", "Could not resolve “") + host + "»."); return; }
                    double ms;
                    string res = NetDiag.PortCheck(ip, port, 3000, out ms);
                    string target = host + (host == ip.ToString() ? "" : " [" + ip + "]") + ":" + port;
                    string t = ms.ToString("0", CultureInfo.InvariantCulture) + " " + Lang.S("мс", "ms");
                    if (res == "open") NgPost(target + " — " + Lang.S("порт открыт", "port is open") + " (" + t + ")");
                    else if (res == "refused") NgPost(target + " — " + Lang.S("соединение отклонено: на узле порт закрыт", "connection refused: the port is closed on the host") + " (" + t + ")");
                    else if (res == "timeout") NgPost(target + " — " + Lang.S("нет ответа за 3 с: порт закрыт файрволом или узел недоступен", "no reply in 3 s: filtered by a firewall or the host is unreachable"));
                    else NgPost(target + " — " + Lang.S("ошибка: ", "error: ") + res.Substring(res.IndexOf(':') + 1));
                }
                catch (Exception ex) { ErrorLog.Write("net port", ex); NgPost(Lang.S("Ошибка: ", "Error: ") + ex.Message); }
                finally { _ngBusy = false; }
            });
        }

        // ---- DNS

        void NetDiagDns()
        {
            string host;
            if (!NgTarget(out host)) return;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                var sw = Stopwatch.StartNew();
                try
                {
                    IPAddress ip;
                    if (IPAddress.TryParse(host, out ip))
                    {
                        string name = Dns.GetHostEntry(ip).HostName;
                        NgPost(ip + " → " + name + "  (" + sw.ElapsedMilliseconds + " " + Lang.S("мс", "ms") + ")");
                        return;
                    }
                    IPAddress[] all = Dns.GetHostAddresses(host);
                    NgPost(host + ": " + all.Length + " " + Lang.S("адрес(ов)", "address(es)") + "  (" + sw.ElapsedMilliseconds + " " + Lang.S("мс", "ms") + ")");
                    foreach (IPAddress a in all) NgPost("    " + a + (a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? "  IPv6" : "  IPv4"));
                }
                catch (Exception)
                {
                    IPAddress tmp;
                    NgPost(host + ": " + (IPAddress.TryParse(host, out tmp)
                        ? Lang.S("обратной записи (имени) для этого адреса нет", "no reverse record (name) for this address")
                        : Lang.S("имя не найдено в DNS", "name not found in DNS")));
                }
            });
        }

        /// <summary>Остановить диагностику при закрытии вкладки или окна.</summary>
        void NetToolsStop()
        {
            NetDiagStopPing(false);
            _ngCancel = true;
        }
    }
}
