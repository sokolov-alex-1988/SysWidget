// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace SysWidget
{
    /// <summary>Вкладка «Сеть»: экраны «Wi-Fi» (сети вокруг, каналы, сигнал) и «Блокировки» (программы, которым закрыт выход в сеть).</summary>
    public sealed partial class Dashboard
    {
        TableHost _nwfHost, _nbkHost;
        TableGrid _nwf, _nbk;
        List<WifiRow> _nwfRows = new List<WifiRow>();
        List<FwBlockRow> _nbkRows = new List<FwBlockRow>();
        string _nwfErr = "", _nbkWarn = "";
        bool _nwfBusy, _nwfManual, _nbkBusy, _nbkLoaded;
        int _nwfTick;
        readonly List<UIElement> _nwWifiBtns = new List<UIElement>();
        readonly List<UIElement> _nwBlkBtns = new List<UIElement>();

        // ------------------------------------------------------------ сборка

        void NetWifiPills(WrapPanel bar)
        {
            _nwWifiBtns.Clear();
            _nwBlkBtns.Clear();
            TextBlock t;
            Border b = PillBtn(Lang.S("Найти сети заново", "Scan again"), delegate { _nwfManual = true; NetWifiRefresh(true); }, out t);
            bar.Children.Add(b); _nwWifiBtns.Add(b);
            b = PillBtn(Lang.S("Копировать", "Copy"), delegate { NetWifiCopy(); }, out t);
            bar.Children.Add(b); _nwWifiBtns.Add(b);

            b = PillBtn(Lang.S("Разблокировать", "Unblock"), delegate { NetBlockUnblock(); }, out t);
            bar.Children.Add(b); _nwBlkBtns.Add(b);
            b = PillBtn(Lang.S("Открыть папку", "Open folder"), delegate { NetBlockFolder(); }, out t);
            bar.Children.Add(b); _nwBlkBtns.Add(b);
            b = PillBtn(Lang.S("Обновить", "Refresh"), delegate { NetBlockRefresh(); }, out t);
            bar.Children.Add(b); _nwBlkBtns.Add(b);
        }

        void NetWifiHosts(Grid host)
        {
            _nwfHost = new TableHost();
            _nwf = _nwfHost.Table;
            _nwfHost.Margin = new Thickness(14, 2, 10, 0);
            _nwfHost.Visibility = Visibility.Collapsed;
            _nwf.KeyOf = delegate(object o) { return ((WifiRow)o).Key; };
            _nwf.Include = NetWifiInclude;
            _nwf.SetColumns(NetWifiColumns(), 1, true);
            _nwf.SelectionChanged += delegate { NetUpdateStatus(); NetToolsDetails(); };
            Grid.SetRow(_nwfHost, 1);
            host.Children.Add(_nwfHost);

            _nbkHost = new TableHost();
            _nbk = _nbkHost.Table;
            _nbkHost.Margin = new Thickness(14, 2, 10, 0);
            _nbkHost.Visibility = Visibility.Collapsed;
            _nbk.KeyOf = delegate(object o) { return ((FwBlockRow)o).Key; };
            _nbk.Include = NetBlockInclude;
            _nbk.SetColumns(NetBlockColumns(), 0, false);
            _nbk.SelectionChanged += delegate { NetUpdateStatus(); NetToolsDetails(); };
            _nbk.RowActivated += delegate { NetBlockUnblock(); };
            Grid.SetRow(_nbkHost, 1);
            host.Children.Add(_nbkHost);
        }

        // ------------------------------------------------------------ Wi-Fi

        static string SigColor(int pct) { return pct >= 65 ? Theme.OkColor : pct >= 35 ? Theme.BattMidColor : Theme.WarnColor; }

        GridColumn[] NetWifiColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Сеть", "Network"), Width = 250, Min = 100,
                    Text = delegate(object o) { WifiRow r = (WifiRow)o; return (r.Connected ? "● " : "") + (r.Ssid.Length > 0 ? r.Ssid : Lang.S("(скрытая сеть)", "(hidden network)")); },
                    Color = delegate(object o) { return ((WifiRow)o).Connected ? Theme.Accent : Theme.TextHi; } },
                new GridColumn { Title = Lang.S("Сигнал", "Signal"), Width = 160, Min = 80,
                    Text = delegate(object o) { WifiRow r = (WifiRow)o; return r.Signal + " %   " + r.Rssi + " " + Lang.S("дБм", "dBm"); },
                    Color = delegate(object o) { return SigColor(((WifiRow)o).Signal); },
                    Compare = delegate(object a, object b) { return ((WifiRow)a).Signal.CompareTo(((WifiRow)b).Signal); } },
                new GridColumn { Title = Lang.S("Канал", "Channel"), Width = 80, Min = 50, Right = true,
                    Text = delegate(object o) { return ((WifiRow)o).Channel.ToString(CultureInfo.InvariantCulture); },
                    Compare = delegate(object a, object b) { return ((WifiRow)a).FreqMHz.CompareTo(((WifiRow)b).FreqMHz); } },
                new GridColumn { Title = Lang.S("Диапазон", "Band"), Width = 100, Min = 60,
                    Text = delegate(object o) { return ((WifiRow)o).Band; },
                    Compare = delegate(object a, object b) { return ((WifiRow)a).FreqMHz.CompareTo(((WifiRow)b).FreqMHz); } },
                new GridColumn { Title = Lang.S("Стандарт", "Standard"), Width = 120, Min = 60, Text = delegate(object o) { return ((WifiRow)o).Std; } },
                new GridColumn { Title = Lang.S("Защита", "Security"), Width = 190, Min = 70,
                    Text = delegate(object o) { return ((WifiRow)o).Security; },
                    Color = delegate(object o) { return ((WifiRow)o).Open ? Theme.WarnColor : Theme.TextLabel; } },
                new GridColumn { Title = Lang.S("Загрузка канала", "Channel load"), Width = 170, Min = 70,
                    Text = delegate(object o) { WifiRow r = (WifiRow)o; return r.Load < 0 ? "—" : r.Load + " %" + (r.Stations >= 0 ? "  ·  " + r.Stations + " " + Lang.S("устр.", "dev.") : ""); },
                    Color = delegate(object o) { return Theme.TextMid; },
                    Compare = delegate(object a, object b) { return ((WifiRow)a).Load.CompareTo(((WifiRow)b).Load); } },
                new GridColumn { Title = "BSSID", Width = 160, Min = 80, Flex = true, Text = delegate(object o) { return ((WifiRow)o).Bssid; }, Color = delegate(object o) { return Theme.TextMid; } }
            };
        }

        bool NetWifiInclude(object o)
        {
            string t = _nwText ?? "";
            if (t.Length == 0) return true;
            WifiRow r = (WifiRow)o;
            return NetHas(r.Ssid, t) || NetHas(r.Bssid, t) || NetHas(r.Band, t) || NetHas(r.Std, t) || NetHas(r.Security, t)
                || r.Channel.ToString(CultureInfo.InvariantCulture) == t;
        }

        void NetWifiRefresh(bool activeScan)
        {
            if (_win == null || _nwfBusy) return;
            if (!activeScan && _nwfManual) activeScan = true;
            _nwfBusy = true;
            NetUpdateStatus();
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                List<WifiRow> rows = null;
                string err = "";
                try { rows = WifiScan.Scan(activeScan); err = WifiScan.Error; }
                catch (Exception ex) { ErrorLog.Write("wifi scan", ex); err = ex.Message; }
                Window w = _win;
                if (w == null) { _nwfBusy = false; return; }
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    _nwfBusy = false;
                    _nwfManual = false;
                    if (_win == null || _nwf == null) return;
                    if (rows != null) _nwfRows = rows;
                    _nwfErr = err;
                    NetWifiShow();
                });
            });
        }

        void NetWifiShow()
        {
            if (_nwf == null) return;
            _nwf.SetItems(_nwfRows.ConvertAll<object>(delegate(WifiRow r) { return (object)r; }));
            if (_nwMode == 9) { NetUpdateStatus(); NetToolsDetails(); }
        }

        void NetWifiCopy()
        {
            WifiRow r = _nwf == null ? null : _nwf.Selected as WifiRow;
            if (r == null) return;
            try
            {
                Clipboard.SetText(r.Ssid + "\t" + r.Bssid + "\t" + r.Signal + "%\t" + Lang.S("канал ", "channel ") + r.Channel + "\t" + r.Band + "\t" + r.Std + "\t" + r.Security);
            }
            catch (Exception ex) { ErrorLog.Write("wifi copy", ex); }
        }

        static string SigWord(int pct)
        {
            return pct >= 75 ? Lang.S("отличный", "excellent") : pct >= 55 ? Lang.S("хороший", "good") : pct >= 35 ? Lang.S("средний", "fair") : Lang.S("слабый", "weak");
        }

        string NetWifiStatusText(out string hint)
        {
            hint = Lang.S("Только чтение: подключение не меняется; сети ищутся раз в 10 секунд, пока открыт этот экран", "Read only: the connection is not changed; networks are scanned every 10 seconds while this screen is open");
            if (_nwfErr.Length > 0 && _nwfRows.Count == 0) return Lang.S("Wi-Fi: ", "Wi-Fi: ") + _nwfErr;
            int b24 = 0, b5 = 0, b6 = 0;
            var ssids = new HashSet<string>();
            foreach (WifiRow r in _nwfRows)
            {
                if (r.Band.StartsWith("2")) b24++; else if (r.Band.StartsWith("5")) b5++; else b6++;
                ssids.Add(r.Ssid);
            }
            string s = Lang.S("Точек доступа: ", "Access points: ") + _nwfRows.Count + "  (2,4: " + b24 + ", 5: " + b5 + (b6 > 0 ? ", 6: " + b6 : "") + ")     "
                + Lang.S("сетей: ", "networks: ") + ssids.Count;
            if (_nwf != null && _nwf.ViewCount != _nwf.AllCount) s += Lang.S("  (показано ", "  (shown ") + _nwf.ViewCount + ")";
            if (WifiScan.Adapter.Length > 0) s += "     " + WifiScan.Adapter;
            if (_nwfBusy) s += "     " + Lang.S("ищу…", "scanning…");
            return s;
        }

        void NetWifiDetails()
        {
            WifiRow r = _nwf == null ? null : _nwf.Selected as WifiRow;
            if (r == null)
            {
                DetLine(_nwDetLeft, Lang.S("Сведения", "Details"), Lang.S("выберите точку доступа: справа — помехи на канале и совет", "select an access point: on the right — channel interference and advice"), cMid);
                return;
            }
            DetLine(_nwDetLeft, Lang.S("Сеть", "Network"), (r.Ssid.Length > 0 ? r.Ssid : Lang.S("(скрытая сеть)", "(hidden network)")) + (r.Connected ? "  ·  " + Lang.S("вы подключены", "connected") : ""), r.Connected ? cAccent : cHi);
            DetLine(_nwDetLeft, Lang.S("Сигнал", "Signal"), r.Signal + " %  (" + r.Rssi + " " + Lang.S("дБм", "dBm") + ") — " + SigWord(r.Signal), SigColor(r.Signal));
            DetLine(_nwDetLeft, Lang.S("Канал", "Channel"), r.Channel + "  ·  " + r.Band + "  ·  " + r.Std, cLabel);
            DetLine(_nwDetLeft, Lang.S("Защита", "Security"), r.Security + (r.Open ? Lang.S(" — трафик не шифруется", " — traffic is not encrypted") : ""), r.Open ? Theme.WarnColor : cLabel);
            if (r.Connected && r.RxMbps > 0) DetLine(_nwDetRight, Lang.S("Скорость линка", "Link speed"), Lang.S("приём ", "receive ") + r.RxMbps + Lang.S(", передача ", ", transmit ") + r.TxMbps + " " + Lang.S("Мбит/с", "Mbit/s"), cLabel);

            int crowd = WifiScan.Crowd(_nwfRows, r.Band, r.Channel, r.Bssid);
            string cw = crowd == 0 ? Lang.S("канал свободен: других сетей на нём нет", "channel is free: no other networks on it")
                : Lang.S("на этом канале (и пересекающихся) ещё сетей: ", "other networks on this channel (and overlapping ones): ") + crowd + (crowd >= 4 ? Lang.S(" — тесно", " — crowded") : "");
            DetLine(_nwDetRight, Lang.S("Помехи", "Interference"), cw, crowd >= 4 ? Theme.WarnColor : crowd >= 2 ? Theme.BattMidColor : cOk);
            int bc;
            int best = WifiScan.BestChannel(_nwfRows, r.Band, out bc);
            if (best > 0)
            {
                string adv = best == r.Channel ? Lang.S("вы уже на одном из самых свободных каналов диапазона", "you are already on one of the freest channels of the band")
                    : Lang.S("свободнее всего канал ", "the freest channel is ") + best + Lang.S(" (мешает сетей: ", " (networks in the way: ") + bc + ")";
                DetLine(_nwDetRight, Lang.S("Совет", "Advice"), adv + Lang.S(". Канал меняется в настройках роутера, не здесь.", ". The channel is changed in the router settings, not here."), cAccent);
            }
            if (r.Load >= 0) DetLine(_nwDetRight, Lang.S("Загрузка точки", "Access point load"), r.Load + " %" + (r.Stations >= 0 ? Lang.S(", подключено устройств: ", ", connected devices: ") + r.Stations : ""), cLabel);
        }

        // ------------------------------------------------------------ блокировки

        GridColumn[] NetBlockColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Программа", "Program"), Width = 260, Min = 100,
                    Text = delegate(object o) { return Path.GetFileName(((FwBlockRow)o).Program); }, Color = delegate(object o) { return Theme.TextHi; } },
                new GridColumn { Title = Lang.S("Входящие", "Inbound"), Width = 110, Min = 60,
                    Text = delegate(object o) { return ((FwBlockRow)o).In ? Lang.S("закрыты", "blocked") : "—"; }, Color = delegate(object o) { return Theme.WarnColor; } },
                new GridColumn { Title = Lang.S("Исходящие", "Outbound"), Width = 110, Min = 60,
                    Text = delegate(object o) { return ((FwBlockRow)o).Out ? Lang.S("закрыты", "blocked") : "—"; }, Color = delegate(object o) { return Theme.WarnColor; } },
                new GridColumn { Title = Lang.S("Создано", "Created"), Width = 260, Min = 80, Text = delegate(object o) { return ((FwBlockRow)o).Created; }, Color = delegate(object o) { return Theme.TextMid; } },
                new GridColumn { Title = Lang.S("Файл", "File"), Width = 600, Min = 100, Flex = true, Text = delegate(object o) { return ((FwBlockRow)o).Program; }, Color = delegate(object o) { return Theme.TextMid; } }
            };
        }

        bool NetBlockInclude(object o)
        {
            string t = _nwText ?? "";
            if (t.Length == 0) return true;
            FwBlockRow r = (FwBlockRow)o;
            return NetHas(r.Program, t) || NetHas(r.Created, t);
        }

        void NetBlockRefresh()
        {
            if (_win == null || _nbkBusy) return;
            _nbkBusy = true;
            NetUpdateStatus();
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                List<FwBlockRow> rows = null;
                string warn = "";
                try { rows = FwBlock.List(); warn = FwBlock.Warning(); }
                catch (Exception ex) { ErrorLog.Write("fw refresh", ex); }
                Window w = _win;
                if (w == null) { _nbkBusy = false; return; }
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    _nbkBusy = false;
                    if (_win == null || _nbk == null) return;
                    if (rows != null) _nbkRows = rows;
                    _nbkWarn = warn;
                    _nbkLoaded = true;
                    _nbk.SetItems(_nbkRows.ConvertAll<object>(delegate(FwBlockRow r) { return (object)r; }));
                    if (_nwMode == 10) { NetUpdateStatus(); NetToolsDetails(); }
                });
            });
        }

        FwBlockRow NetBlockSelected() { return _nbk == null ? null : _nbk.Selected as FwBlockRow; }

        void NetBlockUnblock()
        {
            FwBlockRow r = NetBlockSelected();
            if (r == null) { DarkDialog.Show(_win, Lang.S("Выберите программу в списке.", "Select a program in the list."), Lang.S("Блокировки", "Blocked programs"), MessageBoxButton.OK, MessageBoxImage.Information); return; }
            if (DarkDialog.Show(_win, Lang.S("Снять блокировку с программы «", "Remove the block from “") + Path.GetFileName(r.Program) + Lang.S("»?\n\nУдалятся оба правила брандмауэра (входящие и исходящие); программа снова сможет выходить в сеть.", "”?\n\nBoth firewall rules (inbound and outbound) will be removed; the program can reach the network again."),
                Lang.S("Блокировки", "Blocked programs"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            string name = r.Name, prog = r.Program;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                string err = FwBlock.Unblock(name);
                Window w = _win;
                if (w == null) return;
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    if (_win == null) return;
                    if (err != null) DarkDialog.Show(_win, err, Lang.S("Блокировки", "Blocked programs"), MessageBoxButton.OK, MessageBoxImage.Warning);
                    else
                    {
                        ActionLog.Add(0, Lang.S("Снята блокировка в сети: ", "Network block removed: ") + Path.GetFileName(prog));
                        ChangeLog.Record("fw_reblock", Lang.S("Брандмауэр: снята блокировка ", "Firewall: unblocked ") + Path.GetFileName(prog),
                            Lang.S("Заблокировать снова ", "Block again ") + Path.GetFileName(prog), prog, "");
                    }
                    NetBlockRefresh();
                });
            });
        }

        void NetBlockFolder()
        {
            FwBlockRow r = NetBlockSelected();
            if (r == null || r.Program.Length == 0) return;
            try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + r.Program + "\""); }
            catch (Exception ex) { ErrorLog.Write("explorer", ex); }
        }

        /// <summary>Закрыть программе выход в сеть (правила брандмауэра). Вызывается из «Процессов» и «Сети»; всё с подтверждением.</summary>
        void BlockProgramNet(string path, string name)
        {
            string cap = Lang.S("Заблокировать в сети", "Block on the network");
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                DarkDialog.Show(_win, Lang.S("Не удалось определить файл программы (защищённый или уже закрытый процесс).", "The program file could not be determined (a protected or already closed process)."), cap, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string self = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
            if ((win.Length > 0 && Utils.PathWithin(path, win)) || string.Equals(path, self, StringComparison.OrdinalIgnoreCase))
            {
                DarkDialog.Show(_win, Lang.S("Системные программы Windows и сам виджет блокировать нельзя: это нарушит работу сети и системы.", "Windows system programs and the widget itself cannot be blocked: it would break the network and the system."), cap, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (!AdminMode.IsElevated)
            {
                DarkDialog.Show(_win, Lang.S("Блокировка меняет правила брандмауэра, для этого нужен режим администратора: Настройки → Система → «Права администратора».", "Blocking changes firewall rules and needs administrator mode: Settings → System → “Administrator rights”."), cap, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string msg = Lang.S("Закрыть «", "Block “") + name + Lang.S("» выход в сеть?\n\n", "” from the network?\n\n") + path
                + Lang.S("\n\nПрограмма не сможет ни принимать, ни отправлять данные (два правила брандмауэра Windows). Снять блокировку можно в «Сеть → Блокировки».", "\n\nThe program will not be able to receive or send data (two Windows Firewall rules). Remove the block in “Network → Blocked”.");
            if (DarkDialog.Show(_win, msg, cap, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                string err = FwBlock.Block(path);
                string warn = err == null ? FwBlock.Warning() : "";
                Window w = _win;
                if (w == null) return;
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    if (_win == null) return;
                    if (err != null) { DarkDialog.Show(_win, err, cap, MessageBoxButton.OK, MessageBoxImage.Warning); return; }
                    ActionLog.Add(0, Lang.S("Заблокирована в сети: ", "Blocked on the network: ") + name + " (" + path + ")", "fw_block|" + path);
                    try
                    {
                        string rule = null;
                        foreach (FwBlockRow row in FwBlock.List())
                            if (string.Equals(FwBlock.Normalize(row.Program), FwBlock.Normalize(path), StringComparison.OrdinalIgnoreCase)) { rule = row.Name; break; }
                        if (rule != null) ChangeLog.Record("fwblock", Lang.S("Брандмауэр: заблокирована программа ", "Firewall: blocked ") + name,
                            Lang.S("Разблокировать ", "Unblock ") + name, rule, "");
                    }
                    catch { }
                    DarkDialog.Show(_win, Lang.S("Готово: «", "Done: “") + name + Lang.S("» больше не выходит в сеть. Правила видны в «Сеть → Блокировки».", "” no longer reaches the network. The rules are listed in “Network → Blocked”.")
                        + (warn.Length > 0 ? "\n\n" + Lang.S("Внимание: ", "Warning: ") + warn + "." : ""), cap, MessageBoxButton.OK, MessageBoxImage.Information);
                    if (_nwMode == 10) NetBlockRefresh();
                });
            });
        }

        string NetBlockStatusText(out string hint)
        {
            hint = Lang.S("Правила брандмауэра Windows с именем «SysWidget block»; чужие правила виджет не показывает и не меняет", "Windows Firewall rules named “SysWidget block”; the widget neither shows nor changes other rules");
            string s = Lang.S("Заблокировано программ: ", "Blocked programs: ") + _nbkRows.Count;
            if (_nbk != null && _nbk.ViewCount != _nbk.AllCount) s += Lang.S("  (показано ", "  (shown ") + _nbk.ViewCount + ")";
            if (_nbkWarn.Length > 0) s += "     " + Lang.S("внимание: ", "warning: ") + _nbkWarn;
            if (_nbkBusy) s += "     " + Lang.S("читаю…", "reading…");
            return s;
        }

        void NetBlockDetails()
        {
            FwBlockRow r = NetBlockSelected();
            if (r == null)
            {
                DetLine(_nwDetLeft, Lang.S("Сведения", "Details"), _nbkRows.Count == 0
                    ? Lang.S("пока ничего не заблокировано: «Заблокировать в сети…» есть в меню «Действия» на вкладках «Процессы» и «Сеть → Соединения»", "nothing is blocked yet: “Block on the network…” is in the “Actions” menu on “Processes” and “Network → Connections”")
                    : Lang.S("выберите программу: «Разблокировать» снимает блокировку", "select a program: “Unblock” removes the block"), cMid);
                return;
            }
            DetLine(_nwDetLeft, Lang.S("Программа", "Program"), Path.GetFileName(r.Program), cHi);
            DetLine(_nwDetLeft, Lang.S("Файл", "File"), DxClip(r.Program, 220), cLabel);
            DetLine(_nwDetRight, Lang.S("Закрыто", "Blocked"), (r.In ? Lang.S("входящие", "inbound") : "") + (r.In && r.Out ? " + " : "") + (r.Out ? Lang.S("исходящие", "outbound") : ""), Theme.WarnColor);
            DetLine(_nwDetRight, Lang.S("Создано", "Created"), r.Created, cMid);
            DetLine(_nwDetRight, Lang.S("Что сделать", "What to do"), Lang.S("«Разблокировать» (или двойной щелчок) удаляет правила, с подтверждением.", "“Unblock” (or a double click) removes the rules, with confirmation."), cAccent);
        }
    }
}
