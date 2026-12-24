// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace SysWidget
{
    /// <summary>
    /// Вкладка «Android»: подключение к телефону, телевизору и приставкам по сети
    /// (ADB), список устройств, поиск в локальной сети и работа с приложениями:
    /// кэш, фоновая память, отключение, удаление для пользователя и возврат.
    /// Root не нужен: всё, что умеет оболочка adb.
    /// </summary>
    public sealed partial class Dashboard
    {
        TableHost _adbHost;
        TableGrid _adbTable;
        TextBox _adbAddr;
        TextBlock _adbStatus, _adbHint;
        Border _adbInstallBtn, _adbDisconnectBtn;
        WrapPanel _adbFound;
        readonly List<UIElement> _adbDeps = new List<UIElement>();   // элементы панели устройств, скрытые пока нет ADB
        WrapPanel _adbDeviceBar, _adbAppBar, _adbPairBar;
        TextBox _adbPairAddr, _adbPairCode;
        DispatcherTimer _adbTimer;
        int _adbBusy;
        int _adbTick;
        bool _adbScanBusy;
        readonly List<string> _adbKnown = new List<string>();     // адреса, к которым уже подключались
        bool _adbAutoConnect;
        bool _adbHasOnline;

        // ---- работа с приложениями выбранного устройства
        TableHost _adbAppHost;
        TableGrid _adbAppTable;
        TextBox _adbFilter;
        TextBlock _adbSysText, _adbAppSelLabel, _adbToggleText;
        Border _adbAppStop, _adbAppToggle, _adbAppUninstall, _adbAppRestore;
        bool _adbShowSystem = true;
        bool _adbAppsMode;
        string _adbAppsSerial = "";
        string _adbAppsInfo = "";
        string _adbAppsErr = "";
        string _adbLauncher = "", _adbKeyboard = "";
        readonly List<AndroidPackage> _adbApps = new List<AndroidPackage>();

        static string AndroidAddrFile { get { return AppPaths.File_("android.txt"); } }
        static string AndroidCaption { get { return Lang.S("SysWidget — Android", "SysWidget — Android"); } }

        FrameworkElement BuildAndroidView()
        {
            _adbKnown.Clear();
            LoadAndroidAddrs();

            var host = new Grid();
            host.Visibility = Visibility.Collapsed;
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 0 — адрес и кнопки
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 1 — сопряжение по коду
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 2 — кнопки приложений
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 3 — найденные в сети
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // ---- панель устройств: ADB, адрес, подключение, поиск
            var bar = new WrapPanel();
            bar.Margin = new Thickness(14, 8, 14, 2);
            _adbDeviceBar = bar;

            TextBlock t;
            _adbInstallBtn = PillBtn(Lang.S("Скачать ADB", "Download ADB"), delegate { AdbInstall(); }, out t);
            _adbInstallBtn.ToolTip = Theme.Tip(Lang.S("Скачать официальные platform-tools (adb) с сайта Google",
                                                      "Download the official platform-tools (adb) from Google"));
            bar.Children.Add(_adbInstallBtn);

            TextBlock al = Small(10.5, cMid);
            al.Text = Lang.S("Адрес:", "Address:");
            al.VerticalAlignment = VerticalAlignment.Center;
            al.Margin = new Thickness(10, 0, 6, 4);
            bar.Children.Add(al);
            _adbDeps.Add(al);

            _adbAddr = MakeFilter(Lang.S("Например, 192.168.1.42 или 192.168.1.42:5555", "For example, 192.168.1.42 or 192.168.1.42:5555"));
            _adbAddr.Width = 170;
            _adbAddr.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { AdbConnectAddress(); e.Handled = true; }
            };
            bar.Children.Add(_adbAddr);
            _adbDeps.Add(_adbAddr);

            Border btn;
            btn = PillBtn(Lang.S("Подключиться", "Connect"), delegate { AdbConnectAddress(); }, out t);
            btn.ToolTip = Theme.Tip(Lang.S("Подключиться к устройству по адресу (порт 5555 подставляется сам)",
                                           "Connect to the device by address (port 5555 is added automatically)"));
            bar.Children.Add(btn);
            _adbDeps.Add(btn);
            _adbDisconnectBtn = PillBtn(Lang.S("Отключиться", "Disconnect"), delegate { AdbDisconnectSelected(); }, out t);
            _adbDisconnectBtn.ToolTip = Theme.Tip(Lang.S("Отключить выбранное устройство от adb", "Disconnect the selected device from adb"));
            _adbDisconnectBtn.Visibility = Visibility.Collapsed;        // пока нет подключённых устройств — не показываем
            bar.Children.Add(_adbDisconnectBtn);
            _adbDeps.Add(_adbDisconnectBtn);
            btn = PillBtn(Lang.S("Приложения", "Apps"), delegate { AdbOpenApps(); }, out t);
            btn.ToolTip = Theme.Tip(Lang.S("Показать приложения выбранного устройства", "Show apps on the selected device"));
            bar.Children.Add(btn);
            _adbDeps.Add(btn);
            btn = PillBtn(Lang.S("Сопряжение", "Pair"), delegate { AdbShowPair(true); }, out t);
            btn.ToolTip = Theme.Tip(Lang.S("Сопряжение по коду для телефонов Android 11+ («Отладка по Wi-Fi» → «Сопряжение по коду»)",
                                           "Pairing by code for Android 11+ phones (“Wireless debugging” → “Pair device with pairing code”)"));
            bar.Children.Add(btn);
            _adbDeps.Add(btn);
            btn = PillBtn(Lang.S("Найти в сети", "Find on the network"), delegate { AdbScan(); }, out t);
            btn.ToolTip = Theme.Tip(Lang.S("Найти устройства с отладкой по сети в локальной сети", "Find devices with network debugging on the local network"));
            bar.Children.Add(btn);
            _adbDeps.Add(btn);
            btn = PillBtn(Lang.S("Перезапустить ADB", "Restart ADB"), delegate { AdbRestartServer(); }, out t);
            btn.ToolTip = Theme.Tip(Lang.S("Перезапустить локальный сервер adb (если связь зависла)", "Restart the local adb server (if the connection hangs)"));
            bar.Children.Add(btn);
            _adbDeps.Add(btn);
            Grid.SetRow(bar, 0);
            host.Children.Add(bar);

            // ---- сопряжение по коду (телефоны Android 11+; для ТВ не нужно)
            _adbPairBar = new WrapPanel();
            _adbPairBar.Margin = new Thickness(14, 0, 14, 2);
            _adbPairBar.Visibility = Visibility.Collapsed;

            TextBlock pl = Small(10.5, cMid);
            pl.Text = Lang.S("Сопряжение:", "Pairing:");
            pl.VerticalAlignment = VerticalAlignment.Center;
            pl.Margin = new Thickness(0, 0, 6, 4);
            _adbPairBar.Children.Add(pl);

            _adbPairAddr = MakeFilter(Lang.S("IP:порт из окна «Сопряжение по коду» на телефоне", "IP:port from “Pair device with pairing code” on the phone"));
            _adbPairAddr.Width = 180;
            _adbPairBar.Children.Add(_adbPairAddr);

            TextBlock cl = Small(10.5, cMid);
            cl.Text = Lang.S("Код:", "Code:");
            cl.VerticalAlignment = VerticalAlignment.Center;
            cl.Margin = new Thickness(10, 0, 6, 4);
            _adbPairBar.Children.Add(cl);

            _adbPairCode = MakeFilter(Lang.S("6 цифр", "6 digits"));
            _adbPairCode.Width = 80;
            _adbPairCode.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { AdbPair(); e.Handled = true; }
            };
            _adbPairBar.Children.Add(_adbPairCode);

            Border pairBtn = PillBtn(Lang.S("Сопрячь", "Pair"), delegate { AdbPair(); }, out t);
            pairBtn.ToolTip = Theme.Tip(Lang.S("Сопрячь телефон по адресу с портом и 6-значному коду из окна на телефоне",
                                               "Pair the phone using the address with port and the 6-digit code from the phone dialog"));
            _adbPairBar.Children.Add(pairBtn);
            Border cancelBtn = PillBtn(Lang.S("Отмена", "Cancel"), delegate { AdbShowPair(false); }, out t);
            cancelBtn.ToolTip = Theme.Tip(Lang.S("Скрыть строку сопряжения", "Hide the pairing row"));
            _adbPairBar.Children.Add(cancelBtn);
            Grid.SetRow(_adbPairBar, 1);
            host.Children.Add(_adbPairBar);

            // ---- панель приложений (появляется вместо панели устройств)
            _adbAppBar = new WrapPanel();
            _adbAppBar.Margin = new Thickness(14, 8, 14, 2);
            _adbAppBar.Visibility = Visibility.Collapsed;
            Border backBtn = PillBtn(Lang.S("← Устройства", "← Devices"), delegate { AdbBackToDevices(); }, out t);
            backBtn.ToolTip = Theme.Tip(Lang.S("Вернуться к списку устройств", "Back to the device list"));
            _adbAppBar.Children.Add(backBtn);

            TextBlock fl = Small(10.5, cMid);
            fl.Text = Lang.S("Фильтр:", "Filter:");
            fl.VerticalAlignment = VerticalAlignment.Center;
            fl.Margin = new Thickness(10, 0, 6, 4);
            _adbAppBar.Children.Add(fl);
            _adbFilter = MakeFilter(Lang.S("Имя пакета или название", "Package name or title"));
            _adbFilter.TextChanged += delegate { if (_adbAppTable != null) { _adbAppTable.Refilter(); AdbAppStatus(); } };
            _adbAppBar.Children.Add(_adbFilter);

            Border sysBtn = null;
            TextBlock sysText = null;
            sysBtn = PillBtn(Lang.S("Системные", "System"), delegate
            {
                _adbShowSystem = !_adbShowSystem;
                AdbMarkSystem();
                if (_adbAppTable != null) _adbAppTable.Refilter();
                AdbAppStatus();
            }, out sysText);
            sysBtn.ToolTip = Theme.Tip(Lang.S("Показывать системные (предустановленные) приложения", "Show system (preinstalled) apps"));
            _adbSysText = sysText;
            _adbAppBar.Children.Add(sysBtn);
            AdbMarkSystem();

            // действия на всё устройство
            btn = PillBtn(Lang.S("Очистить кэш приложений", "Clear app cache"), delegate { AdbTrimCaches(); }, out t);
            btn.ToolTip = Theme.Tip(Lang.S("Очистить кэш всех приложений на устройстве; логины и настройки не затрагиваются",
                                           "Clear the cache of all apps on the device; logins and settings are not touched"));
            _adbAppBar.Children.Add(btn);
            btn = PillBtn(Lang.S("Освободить фоновую память", "Free background memory"), delegate { AdbKillBackground(); }, out t);
            btn.ToolTip = Theme.Tip(Lang.S("Завершить фоновые приложения на устройстве; Android перезапустит нужное",
                                           "Stop background apps on the device; Android restarts what it needs"));
            _adbAppBar.Children.Add(btn);

            // действия над выбранным приложением — отдельной группой
            _adbAppSelLabel = Small(10.5, cMid);
            _adbAppSelLabel.Text = Lang.S("Приложение:", "App:");
            _adbAppSelLabel.VerticalAlignment = VerticalAlignment.Center;
            _adbAppSelLabel.Margin = new Thickness(12, 0, 6, 4);
            _adbAppBar.Children.Add(_adbAppSelLabel);

            _adbAppStop = PillBtn(Lang.S("Остановить", "Stop"), delegate { AdbForceStop(); }, out t);
            _adbAppStop.ToolTip = Theme.Tip(Lang.S("Остановить выбранное приложение", "Stop the selected app"));
            _adbAppBar.Children.Add(_adbAppStop);
            _adbAppToggle = PillBtn(Lang.S("Отключить", "Disable"), delegate { AdbToggleEnable(); }, out _adbToggleText);
            _adbAppToggle.ToolTip = Theme.Tip(Lang.S("Отключить выбранное приложение (вернуть — этой же кнопкой) или включить его снова",
                                                     "Disable the selected app (bring it back with the same button) or enable it again"));
            _adbAppBar.Children.Add(_adbAppToggle);
            _adbAppUninstall = PillBtn(Lang.S("Удалить для пользователя", "Remove for user"), delegate { AdbUninstall(); }, out t);
            _adbAppUninstall.ToolTip = Theme.Tip(Lang.S("Удалить выбранное приложение для текущего пользователя; вернуть можно кнопкой «Восстановить»",
                                                        "Remove the selected app for the current user; it can be brought back with “Restore”"));
            _adbAppBar.Children.Add(_adbAppUninstall);
            _adbAppRestore = PillBtn(Lang.S("Восстановить", "Restore"), delegate { AdbRestore(); }, out t);
            _adbAppRestore.ToolTip = Theme.Tip(Lang.S("Вернуть удалённое для пользователя приложение", "Bring back an app removed for the user"));
            _adbAppBar.Children.Add(_adbAppRestore);
            btn = PillBtn(Lang.S("Обновить", "Refresh"), delegate { AdbLoadApps(true); }, out t);
            btn.ToolTip = Theme.Tip(Lang.S("Перечитать список приложений", "Reload the app list"));
            _adbAppBar.Children.Add(btn);
            Grid.SetRow(_adbAppBar, 2);
            host.Children.Add(_adbAppBar);

            // ---- найденные в сети устройства: строка кликабельных чипов
            _adbFound = new WrapPanel();
            _adbFound.Margin = new Thickness(14, 0, 14, 2);
            _adbFound.Visibility = Visibility.Collapsed;
            Grid.SetRow(_adbFound, 3);
            host.Children.Add(_adbFound);

            // ---- таблицы: устройства и приложения (видна одна)
            var tables = new Grid();
            Grid.SetRow(tables, 4);
            host.Children.Add(tables);

            _adbHost = new TableHost();
            _adbTable = _adbHost.Table;
            _adbHost.Margin = new Thickness(14, 2, 10, 0);
            _adbTable.KeyOf = delegate(object o) { return ((AdbDevice)o).Serial; };
            _adbTable.SetColumns(AdbColumns(), 0, false);
            _adbTable.RowActivated += delegate { AdbOpenApps(); };
            tables.Children.Add(_adbHost);

            _adbAppHost = new TableHost();
            _adbAppTable = _adbAppHost.Table;
            _adbAppHost.Margin = new Thickness(14, 2, 10, 0);
            _adbAppHost.Visibility = Visibility.Collapsed;
            _adbAppTable.KeyOf = delegate(object o) { return ((AndroidPackage)o).Name; };
            _adbAppTable.Include = AdbAppInclude;
            _adbAppTable.SelectionChanged += delegate { AdbAppSelection(); };
            _adbAppTable.SetColumns(AdbAppColumns(), 0, false);
            tables.Children.Add(_adbAppHost);

            host.Children.Add(MakeStatusRow(5, out _adbStatus, out _adbHint));
            _adbHint.Text = Lang.S("Порт 5555 подставляется сам; выберите устройство и нажмите «Приложения»",
                                   "Port 5555 is added automatically; select a device and press “Apps”");

            AdbUpdateReady();
            return host;
        }

        GridColumn[] AdbColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Адрес", "Address"), Width = 190, Min = 80,
                    Text = delegate(object o) { return ((AdbDevice)o).Serial; } },
                new GridColumn { Title = Lang.S("Состояние", "State"), Width = 130, Min = 70,
                    Text = delegate(object o) { return AdbStateText((AdbDevice)o); },
                    Color = delegate(object o) { return ((AdbDevice)o).Online ? cOk : cLabel; } },
                new GridColumn { Title = Lang.S("Модель", "Model"), Width = 280, Min = 80, Flex = true,
                    Text = delegate(object o) { return ((AdbDevice)o).Model; } }
            };
        }

        GridColumn[] AdbAppColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Название", "Name"), Width = 240, Min = 80,
                    Text = delegate(object o) { return ((AndroidPackage)o).Title; } },
                new GridColumn { Title = Lang.S("Пакет", "Package"), Width = 300, Min = 100, Flex = true,
                    Text = delegate(object o) { return ((AndroidPackage)o).Name; } },
                new GridColumn { Title = Lang.S("Тип", "Type"), Width = 90, Min = 60,
                    Text = delegate(object o) { return ((AndroidPackage)o).TypeText; } },
                new GridColumn { Title = Lang.S("Состояние", "State"), Width = 170, Min = 80,
                    Text = delegate(object o) { return ((AndroidPackage)o).StateText; },
                    Color = delegate(object o)
                    {
                        AndroidPackage p = (AndroidPackage)o;
                        if (!p.Installed || !p.Enabled) return cLabel;
                        return cHi;
                    } },
                new GridColumn { Title = Lang.S("Размер", "Size"), Width = 90, Min = 60, Right = true,
                    Text = delegate(object o) { return AdbAppSize((AndroidPackage)o); } },
                new GridColumn { Title = Lang.S("Кэш", "Cache"), Width = 80, Min = 50, Right = true,
                    Text = delegate(object o) { return AndroidApps.Size(((AndroidPackage)o).CacheBytes); } }
            };
        }

        static string AdbAppSize(AndroidPackage p)
        {
            if (p.ApkBytes < 0 && p.DataBytes < 0) return "—";
            long sum = 0;
            if (p.ApkBytes > 0) sum += p.ApkBytes;
            if (p.DataBytes > 0) sum += p.DataBytes;
            return AndroidApps.Size(sum);
        }

        bool AdbAppInclude(object o)
        {
            AndroidPackage p = (AndroidPackage)o;
            if (!_adbShowSystem && p.System) return false;
            if (_adbFilter == null) return true;
            string f = _adbFilter.Text.Trim();
            if (f.Length == 0) return true;
            return p.Name.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0 ||
                   p.Title.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        void AdbMarkSystem()
        {
            if (_adbSysText == null) return;
            _adbSysText.Text = Lang.S("Системные", "System") + (_adbShowSystem ? ": " + Lang.S("да", "yes") : ": " + Lang.S("нет", "no"));
        }

        static string AdbStateText(AdbDevice d)
        {
            if (d.State == "device") return Lang.S("подключено", "connected");
            if (d.State == "offline") return Lang.S("нет связи", "offline");
            if (d.State == "unauthorized") return Lang.S("нет разрешения", "unauthorized");
            return d.State;
        }

        /// <summary>Вкладка на экране — обновляем список; ушли — останавливаем таймер.</summary>
        void AdbActivate(bool on)
        {
            if (on)
            {
                if (_win == null || !_win.IsVisible) return;
                AdbUpdateReady();
                if (_adbTimer == null)
                {
                    _adbTimer = new DispatcherTimer();
                    _adbTimer.Interval = TimeSpan.FromSeconds(3);
                    _adbTimer.Tick += delegate
                    {
                        if (_adbAppsMode) return;      // на экране приложения: не перебиваем таблицу
                        _adbTick++;
                        _adbAutoConnect = (_adbTick % 4) == 0;     // раз в 12 с пробуем вернуть сохранённые адреса
                        AdbRefresh();
                    };
                }
                if (!_adbTimer.IsEnabled)
                {
                    _adbTimer.Start();
                    _adbTick = 0;
                    _adbAutoConnect = true;
                    if (!_adbAppsMode) AdbRefresh();
                }
            }
            else if (_adbTimer != null) _adbTimer.Stop();
        }

        void AdbUpdateReady()
        {
            bool ready = AdbBoot.IsReady;
            if (_adbInstallBtn != null) _adbInstallBtn.Visibility = ready ? Visibility.Collapsed : Visibility.Visible;
            // пока ADB не установлен, остальные элементы панели устройств нерабочие — прячем их
            for (int i = 0; i < _adbDeps.Count; i++)
                if (_adbDeps[i] != null)
                    _adbDeps[i].Visibility = ready && (_adbDeps[i] != _adbDisconnectBtn || _adbHasOnline)
                        ? Visibility.Visible : Visibility.Collapsed;
            if (!ready && _adbHint != null)
                _adbHint.Text = Lang.S("Скачайте ADB — кнопка слева: он нужен для подключения к телефону или телевизору",
                                       "Download ADB with the button on the left: it is needed to connect to a phone or TV");
            if (!ready && _adbStatus != null)
                _adbStatus.Text = Lang.S("ADB не установлен — нажмите «Скачать ADB»", "ADB is not installed — press “Download ADB”");
            if (!ready) AdbAppSelection();
        }

        /// <summary>Прочитать список устройств в фоне и обновить таблицу.</summary>
        void AdbRefresh()
        {
            if (_win == null || _adbBusy != 0 || !AdbBoot.IsReady) return;
            _adbBusy = 1;
            bool auto = _adbAutoConnect;
            _adbAutoConnect = false;
            var known = new List<string>(_adbKnown);

            ThreadPool.QueueUserWorkItem(delegate
            {
                // тихая попытка вернуть ранее подключённые адреса (например, ТВ после сна)
                if (auto)
                    foreach (string a in known)
                    {
                        int c;
                        AdbClient.Connect(a, 2500, out c);
                    }

                string err;
                List<AdbDevice> devs = null;
                try { devs = AdbClient.Devices(out err); }
                catch (Exception ex) { ErrorLog.Write("adb devices", ex); err = ex.Message; }

                Window w = _win;
                if (w == null) { _adbBusy = 0; return; }
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    _adbBusy = 0;
                    if (_win == null || _tab != TabAndroid || _adbTable == null || _adbAppsMode) return;
                    if (devs != null) _adbTable.SetItems(devs.ConvertAll<object>(delegate(AdbDevice d) { return (object)d; }));
                    AdbUpdateStatus(devs == null ? new List<AdbDevice>() : devs, err);
                });
            });
        }

        void AdbUpdateStatus(List<AdbDevice> devs, string err)
        {
            if (_adbStatus == null) return;
            int online = 0, unauthorized = 0;
            foreach (AdbDevice d in devs)
            {
                if (d.Online) online++;
                else if (d.State == "unauthorized") unauthorized++;
            }

            string s = "ADB " + (AdbBoot.InstalledVersion ?? "?") +
                       Lang.S("  ·  устройств: ", "  ·  devices: ") + devs.Count;
            if (online > 0) s += Lang.S("  ·  готово: ", "  ·  ready: ") + online;
            if (err.Length > 0) s += "  ·  " + err;
            _adbStatus.Text = s;
            _adbHasOnline = online > 0;

            // только одно устройство в сети — выделяем его сами, чтобы «Приложения» и «Отключиться» работали сразу
            if (_adbTable != null && online > 0 && _adbTable.Selected == null)
            {
                AdbDevice pick = null;
                foreach (AdbDevice d in devs) if (d.Online && pick == null) pick = d;
                if (pick != null) _adbTable.SelectByKey(pick.Serial);
            }
            if (_adbDisconnectBtn != null)
                _adbDisconnectBtn.Visibility = online > 0 ? Visibility.Visible : Visibility.Collapsed;

            if (!AdbBoot.IsReady) return;
            if (unauthorized > 0)
                _adbHint.Text = Lang.S("На устройстве подтвердите отладку", "Confirm debugging on the device");
            else if (online == 0)
                _adbHint.Text = Lang.S("Введите адрес телевизора или нажмите «Найти в сети»",
                                       "Enter the TV address or press “Find on the network”");
            else if (online == 1)
                _adbHint.Text = Lang.S("Устройство готово — нажмите «Приложения» или дважды щёлкните по строке",
                                       "The device is ready — press “Apps” or double-click the row");
            else
                _adbHint.Text = Lang.S("Выберите устройство и нажмите «Приложения»",
                                       "Select a device and press “Apps”");

            if (_tabTexts[TabAndroid] != null && _tabNames[TabAndroid] != null)
            {
                string name = _tabNames[TabAndroid];
                string want = devs.Count > 0 ? name + " [" + devs.Count + "]" : name;
                if (_tabTexts[TabAndroid].Text != want) _tabTexts[TabAndroid].Text = want;
            }
        }

        void AdbConnectAddress()
        {
            string raw = _adbAddr == null ? "" : _adbAddr.Text.Trim();
            if (raw.Length == 0)
            {
                if (_adbHint != null) _adbHint.Text = Lang.S("Введите адрес устройства", "Enter the device address");
                return;
            }
            if (!AdbBoot.IsReady)
            {
                if (_adbStatus != null) _adbStatus.Text = Lang.S("Сначала скачайте ADB", "Download ADB first");
                return;
            }
            if (_adbBusy != 0) return;
            _adbBusy = 1;
            if (_adbStatus != null) _adbStatus.Text = Lang.S("Подключение к ", "Connecting to ") + raw + "…";

            string target = AdbClient.Normalize(raw);
            ThreadPool.QueueUserWorkItem(delegate
            {
                int code;
                string outp = "";
                try { outp = AdbClient.Connect(target, 15000, out code); }
                catch (Exception ex) { ErrorLog.Write("adb connect", ex); outp = ex.Message; }

                Window w = _win;
                if (w == null) { _adbBusy = 0; return; }
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    _adbBusy = 0;
                    if (_win == null) return;
                    bool ok = outp.IndexOf("connected", StringComparison.OrdinalIgnoreCase) >= 0 &&
                              outp.IndexOf("unable", StringComparison.OrdinalIgnoreCase) < 0 &&
                              outp.IndexOf("failed", StringComparison.OrdinalIgnoreCase) < 0 &&
                              outp.IndexOf("refused", StringComparison.OrdinalIgnoreCase) < 0;
                    if (ok)
                    {
                        RememberAddr(target);
                        if (_adbStatus != null) _adbStatus.Text = Lang.S("Подключено к ", "Connected to ") + target;
                    }
                    else
                    {
                        if (_adbStatus != null) _adbStatus.Text = Lang.S("Не удалось подключиться к ", "Could not connect to ") + target;
                        AdbHint(Lang.S("Проверьте адрес и порт, что на устройстве включена отладка по сети и оно в той же сети, что и компьютер.",
                                       "Check the address and port, that network debugging is enabled on the device and it is on the same network as the PC."));
                    }
                    _adbAutoConnect = true;
                    AdbRefresh();
                });
            });
        }

        void AdbDisconnectSelected()
        {
            AdbDevice d = _adbTable == null ? null : _adbTable.Selected as AdbDevice;
            if (d == null)
            {
                if (_adbHint != null) _adbHint.Text = Lang.S("Выберите устройство в таблице", "Select a device in the table");
                return;
            }
            if (_adbBusy != 0) return;
            _adbBusy = 1;
            string target = d.Serial;
            ThreadPool.QueueUserWorkItem(delegate
            {
                int code;
                string outp = "";
                try { outp = AdbClient.Disconnect(target, out code); }
                catch (Exception ex) { ErrorLog.Write("adb disconnect", ex); outp = ex.Message; }

                Window w = _win;
                if (w == null) { _adbBusy = 0; return; }
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    _adbBusy = 0;
                    if (_win == null) return;
                    if (_adbStatus != null && outp.Length > 0)
                        _adbStatus.Text = outp.Replace("\r", " ").Replace("\n", " | ");
                    AdbRefresh();
                });
            });
        }

        // ------------------------------------------------------------ сопряжение по коду (телефон)

        /// <summary>Перезапуск локального сервера adb: сбрасывает зависшее состояние связи.</summary>
        void AdbRestartServer()
        {
            if (_adbBusy != 0) return;
            _adbBusy = 1;
            if (_adbStatus != null) _adbStatus.Text = Lang.S("Перезапуск ADB…", "Restarting ADB…");

            ThreadPool.QueueUserWorkItem(delegate
            {
                string outp = "";
                try { AdbClient.RestartServer(out outp); }
                catch (Exception ex) { ErrorLog.Write("adb restart", ex); outp = ex.Message; }

                Window w = _win;
                if (w == null) { _adbBusy = 0; return; }
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    _adbBusy = 0;
                    if (_win == null) return;
                    if (_adbStatus != null) _adbStatus.Text = Lang.S("ADB перезапущен", "ADB restarted") + (outp.Length > 0 ? ": " + Flatten(outp) : "");
                    AdbHint(Lang.S("Повторите сопряжение или подключение", "Retry pairing or connecting"));
                    _adbAutoConnect = true;
                    AdbRefresh();
                });
            });
        }

        void AdbShowPair(bool on)
        {
            if (_adbPairBar == null) return;
            _adbPairBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (on)
            {
                if (_adbPairCode != null) _adbPairCode.Text = "";
                if (_adbPairAddr != null && _adbPairAddr.Text.Trim().Length == 0 && _adbAddr != null)
                    _adbPairAddr.Text = _adbAddr.Text.Trim();
                if (_adbHint != null)
                    _adbHint.Text = Lang.S("На телефоне: «Отладка по Wi-Fi» → «Сопряжение по коду» — перенесите сюда адрес и код",
                                           "On the phone: “Wireless debugging” → “Pair device with pairing code” — enter the address and the code here");
            }
        }

        void AdbPair()
        {
            if (!AdbBoot.IsReady) { AdbHint(Lang.S("Сначала скачайте ADB", "Download ADB first")); return; }
            string addr = _adbPairAddr == null ? "" : _adbPairAddr.Text.Trim();
            string code = _adbPairCode == null ? "" : _adbPairCode.Text.Trim();
            if (addr.IndexOf(':') < 0)
            {
                AdbHint(Lang.S("Нужен адрес с портом из окна сопряжения, например 192.168.1.42:37123",
                               "An address with the port from the pairing dialog is required, e.g. 192.168.1.42:37123"));
                return;
            }
            if (code.Length == 0)
            {
                AdbHint(Lang.S("Введите 6-значный код с телефона", "Enter the 6-digit code from the phone"));
                return;
            }
            if (_adbBusy != 0) return;
            _adbBusy = 1;
            if (_adbStatus != null) _adbStatus.Text = Lang.S("Сопряжение с ", "Pairing with ") + addr + "…";

            ThreadPool.QueueUserWorkItem(delegate
            {
                int exit;
                string outp = "";
                try { outp = AdbClient.Pair(addr, code, 30000, out exit); }
                catch (Exception ex) { ErrorLog.Write("adb pair", ex); outp = ex.Message; }

                Window w = _win;
                if (w == null) { _adbBusy = 0; return; }
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    _adbBusy = 0;
                    if (_win == null) return;
                    string flat = Flatten(outp);
                    bool ok = outp.IndexOf("Successfully paired", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (_adbStatus != null) _adbStatus.Text = flat;
                    ActionLog.Add(0, (ok ? Lang.S("Сопряжение: ", "Paired: ") : Lang.S("Сопряжение не удалось: ", "Pairing failed: ")) + addr + " — " + flat);
                    if (ok)
                    {
                        AdbShowPair(false);
                        AdbMdnsConnect();      // обычно порт подключения появляется через пару секунд
                    }
                    else
                    {
                        if (outp.IndexOf("protocol", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            outp.IndexOf("Connection reset", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            outp.IndexOf("couldn't read status", StringComparison.OrdinalIgnoreCase) >= 0)
                            AdbHint(Lang.S("Сбой протокола ADB: нажмите «Перезапустить ADB» и повторите. Адрес с портом и код берите из окна «Сопряжение по коду», код действует пару минут.",
                                           "ADB protocol failure: press “Restart ADB” and try again. Take the address with port and the code from the “Pair device with pairing code” dialog; the code lives for a couple of minutes."));
                        else if (outp.IndexOf("Wrong password", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 outp.IndexOf("incorrect", StringComparison.OrdinalIgnoreCase) >= 0)
                            AdbHint(Lang.S("Код не подошёл или истёк — откройте окно сопряжения на телефоне заново и введите новый код с новым портом.",
                                           "The code is wrong or expired — reopen the pairing dialog on the phone and enter the new code with the new port."));
                        else if (outp.IndexOf("unable to connect", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 outp.IndexOf("refused", StringComparison.OrdinalIgnoreCase) >= 0)
                            AdbHint(Lang.S("Телефон не принял соединение: проверьте, что окно сопряжения открыто, адрес и порт совпадают, телефон в той же сети.",
                                           "The phone refused the connection: check that the pairing dialog is open, the address and port match, and the phone is on the same network."));
                    }
                });
            });
        }

        /// <summary>Порты подключения, которые adb нашёл по mDNS (_adb-tls-connect._tcp).</summary>
        static List<string> MdnsAddresses()
        {
            var res = new List<string>();
            int code;
            string mdns = AdbClient.Run("mdns services", 8000, out code);
            if (mdns.Length == 0) return res;
            foreach (string raw in mdns.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = raw.Trim();
                if (line.IndexOf("_adb-tls-connect", StringComparison.OrdinalIgnoreCase) < 0) continue;
                string[] parts = line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) continue;
                string addr = parts[parts.Length - 1];
                if (addr.IndexOf(':') > 0 && !res.Contains(addr)) res.Add(addr);
            }
            return res;
        }

        /// <summary>После сопряжения найти порт подключения по mDNS и подключиться.</summary>
        void AdbMdnsConnect()
        {
            if (_adbBusy != 0) return;
            _adbBusy = 1;
            if (_adbStatus != null) _adbStatus.Text = Lang.S("Поиск порта подключения…", "Looking for the connection port…");

            ThreadPool.QueueUserWorkItem(delegate
            {
                Thread.Sleep(1500);
                List<string> found = new List<string>();
                try { found = MdnsAddresses(); }
                catch (Exception ex) { ErrorLog.Write("adb mdns", ex); }
                foreach (string a in found)
                {
                    int c;
                    try { AdbClient.Connect(a, 4000, out c); }
                    catch (Exception ex) { ErrorLog.Write("adb mdns connect", ex); }
                }

                Window w = _win;
                if (w == null) { _adbBusy = 0; return; }
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    _adbBusy = 0;
                    if (_win == null) return;
                    if (_adbStatus != null)
                        _adbStatus.Text = found.Count > 0
                            ? Lang.S("Подключено: ", "Connected: ") + string.Join(", ", found.ToArray())
                            : Lang.S("Сопряжение выполнено. Возьмите IP:порт с экрана «Отладка по Wi-Fi» и нажмите «Подключиться».",
                                     "Paired. Take the IP:port from the “Wireless debugging” screen and press “Connect”.");
                    _adbAutoConnect = true;
                    AdbRefresh();
                });
            });
        }

        // ------------------------------------------------------------ приложения устройства

        void AdbOpenApps()
        {
            AdbDevice d = _adbTable == null ? null : _adbTable.Selected as AdbDevice;
            if (d == null)
            {
                if (_adbHint != null) _adbHint.Text = Lang.S("Выберите устройство в таблице", "Select a device in the table");
                return;
            }
            if (!d.Online)
            {
                if (_adbHint != null) _adbHint.Text = Lang.S("Устройство не в сети: проверьте подключение и отладку",
                                                            "The device is offline: check the connection and debugging");
                return;
            }
            _adbAppsSerial = d.Serial;
            _adbAppsMode = true;
            _adbDeviceBar.Visibility = Visibility.Collapsed;
            _adbAppBar.Visibility = Visibility.Visible;
            if (_adbPairBar != null) _adbPairBar.Visibility = Visibility.Collapsed;
            _adbFound.Visibility = Visibility.Collapsed;
            _adbHost.Visibility = Visibility.Collapsed;
            _adbAppHost.Visibility = Visibility.Visible;
            // список прошлого устройства не показываем, пока не прочитан новый
            _adbApps.Clear();
            _adbAppsInfo = "";
            _adbAppsErr = "";
            if (_adbAppTable != null) _adbAppTable.SetItems(new object[0]);
            AdbAppSelection();
            AdbLoadApps(false);
        }

        void AdbBackToDevices()
        {
            _adbAppsMode = false;
            _adbDeviceBar.Visibility = Visibility.Visible;
            _adbAppBar.Visibility = Visibility.Collapsed;
            _adbHost.Visibility = Visibility.Visible;
            _adbAppHost.Visibility = Visibility.Collapsed;
            _adbAppsSerial = "";
            _adbAutoConnect = true;
            AdbRefresh();
        }

        void AdbLoadApps(bool force)
        {
            if (!_adbAppsMode || _adbAppsSerial.Length == 0) return;
            if (_adbBusy != 0) return;
            _adbBusy = 1;
            string serial = _adbAppsSerial;
            if (_adbStatus != null) _adbStatus.Text = Lang.S("Чтение списка приложений…", "Reading the app list…");

            ThreadPool.QueueUserWorkItem(delegate
            {
                List<AndroidPackage> list = null;
                string err = "", info = "", launcher = "", keyboard = "";
                try
                {
                    list = AndroidApps.Load(serial, out err, out info);
                    launcher = AndroidApps.LauncherPackage(serial);
                    keyboard = AndroidApps.KeyboardPackage(serial);
                }
                catch (Exception ex) { ErrorLog.Write("android apps", ex); err = ex.Message; }

                Window w = _win;
                if (w == null) { _adbBusy = 0; return; }
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    _adbBusy = 0;
                    if (_win == null || !_adbAppsMode || _adbAppTable == null || _adbAppsSerial != serial) return;
                    _adbApps.Clear();
                    if (list != null) _adbApps.AddRange(list);
                    _adbAppsErr = err;
                    _adbAppsInfo = info;
                    _adbLauncher = launcher;
                    _adbKeyboard = keyboard;
                    _adbAppTable.SetItems(_adbApps.ConvertAll<object>(delegate(AndroidPackage p) { return (object)p; }));
                    AdbAppStatus();
                    AdbAppSelection();
                });
            });
        }

        /// <summary>
        /// Кнопки над выбранным приложением зависят от выделения и его состояния:
        /// неприменимые скрываются, «Отключить/Включить» — по состоянию приложения.
        /// </summary>
        void AdbAppSelection()
        {
            AndroidPackage p = AdbSelectedApp();
            bool has = p != null, inst = has && p.Installed;
            if (_adbAppStop != null)
                _adbAppStop.Visibility = inst && !AndroidApps.IsCritical(p.Name) ? Visibility.Visible : Visibility.Collapsed;
            if (_adbAppToggle != null)
            {
                _adbAppToggle.Visibility = inst ? Visibility.Visible : Visibility.Collapsed;
                if (inst && _adbToggleText != null)
                    _adbToggleText.Text = p.Enabled ? Lang.S("Отключить", "Disable") : Lang.S("Включить", "Enable");
            }
            if (_adbAppUninstall != null) _adbAppUninstall.Visibility = inst ? Visibility.Visible : Visibility.Collapsed;
            if (_adbAppRestore != null) _adbAppRestore.Visibility = has && !inst ? Visibility.Visible : Visibility.Collapsed;
            if (_adbAppSelLabel != null) _adbAppSelLabel.Visibility = _adbApps.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_adbHint != null && _adbAppsMode)
                _adbHint.Text = _adbAppsInfo + (has || _adbAppsInfo.Length == 0 ? "" : Lang.S("  ·  выберите приложение в таблице", "  ·  select an app in the table"));
        }

        void AdbAppStatus()
        {
            if (_adbStatus == null) return;
            int total = _adbApps.Count, sys = 0, removed = 0, off = 0, view = 0;
            foreach (AndroidPackage p in _adbApps)
            {
                if (p.System) sys++;
                if (!p.Installed) removed++;
                else if (!p.Enabled) off++;
                if (AdbAppInclude(p)) view++;
            }
            string s = Lang.S("Приложений: ", "Apps: ") + total +
                       Lang.S("  ·  системных: ", "  ·  system: ") + sys +
                       Lang.S("  ·  отключено: ", "  ·  disabled: ") + off +
                       Lang.S("  ·  удалено для пользователя: ", "  ·  removed for user: ") + removed +
                       Lang.S("  ·  показано: ", "  ·  shown: ") + view;
            if (_adbAppsErr.Length > 0) s += "  ·  " + _adbAppsErr;
            _adbStatus.Text = s;
            AdbAppSelection();
        }

        AndroidPackage AdbSelectedApp()
        {
            return _adbAppTable == null ? null : _adbAppTable.Selected as AndroidPackage;
        }

        bool AdbConfirm(string text)
        {
            return DarkDialog.Show(_win, text, AndroidCaption, MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
        }

        void AdbHint(string text)
        {
            if (_adbHint != null) _adbHint.Text = text;
        }

        static string Flatten(string text)
        {
            string s = (text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            if (s.Length > 240) s = s.Substring(0, 240) + "…";
            return s.Length == 0 ? "—" : s;
        }

        static bool AdbOutOk(string outp)
        {
            if (string.IsNullOrEmpty(outp)) return false;
            return outp.IndexOf("Success", StringComparison.OrdinalIgnoreCase) >= 0
                || outp.IndexOf("new state", StringComparison.OrdinalIgnoreCase) >= 0
                || outp.IndexOf("installed for user", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>Выполнить команду в фоне, показать ответ и при необходимости перечитать приложения.</summary>
        void AdbRunAction(string label, Func<string> work, bool reloadApps, string undoKind = null, string undoPkg = null)
        {
            if (_adbBusy != 0) return;
            _adbBusy = 1;
            string serial = _adbAppsSerial;
            if (_adbStatus != null) _adbStatus.Text = label + "…";

            ThreadPool.QueueUserWorkItem(delegate
            {
                string outp = "";
                try { outp = work(); }
                catch (Exception ex) { ErrorLog.Write("adb action", ex); outp = ex.Message; }

                Window w = _win;
                if (w == null) { _adbBusy = 0; return; }
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    _adbBusy = 0;
                    if (_win == null) return;
                    if (_adbStatus != null) _adbStatus.Text = label + ": " + Flatten(outp);
                    ActionLog.Add(0, label + " (" + serial + "): " + Flatten(outp));
                    if (undoKind != null && undoPkg != null && AdbOutOk(outp))
                    {
                        string undoText = (undoKind == "enable" ? Lang.S("Включить ", "Enable ") : undoKind == "restore" ? Lang.S("Восстановить ", "Restore ") : Lang.S("Отключить ", "Disable ")) + undoPkg;
                        ChangeLog.Record("android", label + " (" + serial + ")", undoText, serial, undoKind + "|" + undoPkg);
                    }
                    if (reloadApps) AdbLoadApps(true);
                });
            });
        }

        void AdbTrimCaches()
        {
            if (_adbAppsSerial.Length == 0) { AdbHint(Lang.S("Сначала выберите устройство", "Select a device first")); return; }
            if (!AdbConfirm(Lang.S("Очистить кэш всех приложений на устройстве?\n\nДанные приложений (логины, настройки) не затрагиваются. Android со временем снова накопит кэш.",
                                   "Clear the cache of all apps on the device?\n\nApp data (logins, settings) is not touched. Android will fill the cache again over time.")))
                return;
            string serial = _adbAppsSerial;
            AdbRunAction(Lang.S("Очистка кэша", "Cache cleanup"), delegate
            {
                int code;
                return AndroidApps.TrimCaches(serial, out code);
            }, true);
        }

        void AdbKillBackground()
        {
            if (_adbAppsSerial.Length == 0) { AdbHint(Lang.S("Сначала выберите устройство", "Select a device first")); return; }
            if (!AdbConfirm(Lang.S("Завершить фоновые приложения на устройстве?\n\nAndroid перезапустит то, что ему нужно; открытые приложения могут начать заново.",
                                   "Stop background apps on the device?\n\nAndroid will restart what it needs; open apps may start over.")))
                return;
            string serial = _adbAppsSerial;
            AdbRunAction(Lang.S("Очистка памяти", "Memory cleanup"), delegate
            {
                int code;
                return AndroidApps.KillBackground(serial, out code);
            }, true);
        }

        void AdbForceStop()
        {
            AndroidPackage p = AdbSelectedApp();
            if (p == null) { AdbHint(Lang.S("Выберите приложение в таблице", "Select an app in the table")); return; }
            if (!p.Installed) { AdbHint(Lang.S("Приложение удалено для пользователя — сначала восстановите его", "The app is removed for the user — restore it first")); return; }
            if (AndroidApps.IsCritical(p.Name)) { AdbHint(Lang.S("Это системный компонент, останавливать его нельзя", "This is a system component and cannot be stopped")); return; }
            if (!AdbConfirm(Lang.S("Остановить «", "Stop “") + p.Title + Lang.S("»?\n\nПриложение закроется; при запуске оно откроется заново.", "”?\n\nThe app will close; it will start again when launched.")))
                return;
            string serial = _adbAppsSerial, name = p.Name;
            AdbRunAction(Lang.S("Остановка ", "Stopping ") + name, delegate
            {
                int code;
                return AndroidApps.ForceStop(serial, name, out code);
            }, true);
        }

        void AdbToggleEnable()
        {
            AndroidPackage p = AdbSelectedApp();
            if (p == null) { AdbHint(Lang.S("Выберите приложение в таблице", "Select an app in the table")); return; }

            if (!p.Installed)
            {
                AdbHint(Lang.S("Приложение удалено для пользователя — используйте «Восстановить»",
                               "The app is removed for the user — use “Restore”"));
                return;
            }

            string serial = _adbAppsSerial, name = p.Name;
            if (p.Enabled)
            {
                if (AndroidApps.IsCritical(name) || Same(name, _adbLauncher) || Same(name, _adbKeyboard))
                {
                    AdbHint(Lang.S("Отключать системный компонент, лаунчер или клавиатуру нельзя",
                                   "A system component, launcher or keyboard cannot be disabled"));
                    return;
                }
                string q = Lang.S("Отключить «", "Disable “") + p.Title + Lang.S("»?\n\nПриложение исчезнет из списка и перестанет запускаться. Вернуть можно этой же кнопкой.",
                                  "”?\n\nThe app will disappear from the list and stop launching. You can bring it back with the same button.");
                if (AndroidApps.IsRisky(name))
                    q += Lang.S("\n\nВнимание: это системный сервис. После отключения могут перестать работать магазин, YouTube и другие приложения.",
                                "\n\nWarning: this is a system service. The store, YouTube and other apps may stop working.");
                if (!AdbConfirm(q)) return;
                AdbRunAction(Lang.S("Отключение ", "Disabling ") + name, delegate
                {
                    int code;
                    return AndroidApps.Disable(serial, name, out code);
                }, true, "enable", name);
            }
            else
            {
                AdbRunAction(Lang.S("Включение ", "Enabling ") + name, delegate
                {
                    int code;
                    return AndroidApps.Enable(serial, name, out code);
                }, true, "disable", name);
            }
        }

        void AdbUninstall()
        {
            AndroidPackage p = AdbSelectedApp();
            if (p == null) { AdbHint(Lang.S("Выберите приложение в таблице", "Select an app in the table")); return; }
            if (!p.Installed) { AdbHint(Lang.S("Уже удалено для пользователя — можно восстановить", "Already removed for the user — it can be restored")); return; }
            if (AndroidApps.IsCritical(p.Name) || Same(p.Name, _adbLauncher) || Same(p.Name, _adbKeyboard))
            {
                AdbHint(Lang.S("Этот пакет защищён: интерфейс, настройки, установщик, лаунчер или клавиатура",
                               "This package is protected: UI, settings, installer, launcher or keyboard"));
                return;
            }

            string serial = _adbAppsSerial, name = p.Name;
            if (p.System)
            {
                string q = Lang.S("«", "“") + p.Title + Lang.S("» — предустановленное приложение.\n\nОно будет удалено ТОЛЬКО для текущего пользователя: из системного раздела не исчезнет, место в системном разделе не освободится. Вернуть можно кнопкой «Восстановить».\n\nПродолжить?",
                                  "” is a preinstalled app.\n\nIt will be removed FOR THE CURRENT USER ONLY: it stays in the system partition and does not free system space. You can bring it back with “Restore”.\n\nContinue?");
                if (AndroidApps.IsRisky(name))
                    q += Lang.S("\n\nВнимание: это сервис Google. Его удаление может сломать магазин и часть приложений.",
                                "\n\nWarning: this is a Google service. Removing it may break the store and some apps.");
                if (!AdbConfirm(q)) return;
                if (!AdbConfirm(Lang.S("Подтвердите ещё раз: удалить «", "Confirm once more: remove “") + p.Title + Lang.S("» для пользователя 0?", "” for user 0?")))
                    return;
            }
            else
            {
                if (!AdbConfirm(Lang.S("Удалить «", "Uninstall “") + p.Title + Lang.S("»?\n\nПриложение будет удалено с устройства. Вернуть можно только установкой заново.",
                                   "”?\n\nThe app will be removed from the device. It can only be brought back by installing it again.")))
                    return;
            }

            AdbRunAction(Lang.S("Удаление ", "Removing ") + name, delegate
            {
                int code;
                return AndroidApps.UninstallUser(serial, name, out code);
            }, true, "restore", name);
        }

        void AdbRestore()
        {
            AndroidPackage p = AdbSelectedApp();
            if (p == null) { AdbHint(Lang.S("Выберите приложение в таблице", "Select an app in the table")); return; }
            if (p.Installed) { AdbHint(Lang.S("Приложение установлено; восстанавливать нечего", "The app is installed; nothing to restore")); return; }
            string serial = _adbAppsSerial, name = p.Name;
            if (!AdbConfirm(Lang.S("Вернуть «", "Restore “") + p.Title + Lang.S("» для текущего пользователя?", "” for the current user?")))
                return;
            AdbRunAction(Lang.S("Восстановление ", "Restoring ") + name, delegate
            {
                int code;
                return AndroidApps.Restore(serial, name, out code);
            }, true);
        }

        static bool Same(string a, string b)
        {
            return a.Length > 0 && b.Length > 0 && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        // ------------------------------------------------------------ поиск в сети

        void AdbScan()
        {
            if (_win == null || !AdbBoot.IsReady || _adbScanBusy) return;
            _adbScanBusy = true;
            _adbFound.Visibility = Visibility.Visible;
            _adbFound.Children.Clear();
            _adbFound.Children.Add(FoundText(Lang.S("Поиск устройств в сети…", "Searching the network…")));
            if (_adbStatus != null) _adbStatus.Text = Lang.S("Поиск в локальной сети…", "Searching the local network…");

            ThreadPool.QueueUserWorkItem(delegate
            {
                List<string> found = new List<string>();
                try { found = ScanAndroid(); }
                catch (Exception ex) { ErrorLog.Write("adb scan", ex); }

                Window w = _win;
                if (w == null) { _adbScanBusy = false; return; }
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    _adbScanBusy = false;
                    if (_win == null || _adbFound == null) return;
                    _adbFound.Children.Clear();
                    if (found.Count == 0)
                    {
                        _adbFound.Children.Add(FoundText(Lang.S(
                            "Ничего не найдено. Включите на устройстве отладку по сети и проверьте, что оно в той же сети.",
                            "Nothing found. Enable network debugging on the device and check that it is on the same network.")));
                        if (_adbStatus != null) _adbStatus.Text = Lang.S("Найдено: 0", "Found: 0");
                        return;
                    }
                    foreach (string addr in found)
                    {
                        string a = addr;
                        TextBlock ct;
                        Border chip = Chip(a, delegate
                        {
                            if (_adbAddr != null) _adbAddr.Text = a;
                            AdbConnectAddress();
                        }, out ct);
                        chip.Margin = new Thickness(0, 0, 6, 4);
                        _adbFound.Children.Add(chip);
                    }
                    if (_adbStatus != null) _adbStatus.Text = Lang.S("Найдено: ", "Found: ") + found.Count;
                });
            });
        }

        TextBlock FoundText(string text)
        {
            TextBlock t = Small(10.5, cMid);
            t.Text = text;
            t.TextWrapping = TextWrapping.Wrap;
            t.Margin = new Thickness(0, 0, 0, 4);
            return t;
        }

        /// <summary>
        /// Поиск кандидатов двумя способами: службы mDNS (современная отладка по Wi-Fi)
        /// и порт 5555 у соседей из таблицы ARP (телевизоры и приставки).
        /// </summary>
        List<string> ScanAndroid()
        {
            var res = new List<string>();

            // 1. mDNS: adb mdns services — «adb-XXXX  _adb-tls-connect._tcp  ip:port»
            foreach (string a in MdnsAddresses())
                if (!res.Contains(a)) res.Add(a);

            // 2. ARP + проверка порта 5555
            List<ArpRow> arp = NetArp.Read();
            var ips = new List<IPAddress>();
            var seen = new HashSet<string>();
            foreach (ArpRow r in arp)
            {
                if (r.Family != 4 || r.Ip.Length == 0) continue;
                IPAddress ip;
                if (!IPAddress.TryParse(r.Ip, out ip)) continue;
                byte[] b = ip.GetAddressBytes();
                if (b[0] == 0 || b[0] == 127 || b[0] >= 224) continue;
                if (seen.Add(r.Ip)) ips.Add(ip);
            }

            var open = new List<string>();
            var gate = new object();
            try
            {
                Parallel.ForEach(ips, new ParallelOptions { MaxDegreeOfParallelism = 24 }, delegate(IPAddress ip)
                {
                    double ms;
                    if (NetDiag.PortCheck(ip, 5555, 600, out ms) == "open")
                        lock (gate) open.Add(ip.ToString() + ":5555");
                });
            }
            catch (Exception ex) { ErrorLog.Write("adb scan parallel", ex); }

            foreach (string a in open)
                if (!res.Contains(a)) res.Add(a);
            return res;
        }

        // ------------------------------------------------------------ ADB и сохранение адресов

        void AdbInstall()
        {
            if (AdbBoot.Busy) return;
            if (_adbInstallBtn != null) _adbInstallBtn.IsEnabled = false;
            AdbBoot.Install(
                delegate(int p, string m)
                {
                    Window w = _win;
                    if (w == null) return;
                    w.Dispatcher.BeginInvoke((Action)delegate
                    {
                        if (_adbStatus != null) _adbStatus.Text = m;
                    });
                },
                delegate(bool ok, string m)
                {
                    Window w = _win;
                    if (w == null) return;
                    w.Dispatcher.BeginInvoke((Action)delegate
                    {
                        if (_adbInstallBtn != null) _adbInstallBtn.IsEnabled = true;
                        AdbUpdateReady();
                        if (_adbStatus != null) _adbStatus.Text = m;
                        if (ok)
                        {
                            _adbAutoConnect = true;
                            AdbRefresh();
                        }
                    });
                });
        }

        void LoadAndroidAddrs()
        {
            try
            {
                if (!File.Exists(AndroidAddrFile)) return;
                foreach (string raw in File.ReadAllLines(AndroidAddrFile))
                {
                    string a = raw.Trim();
                    if (a.Length == 0 || a.StartsWith("#", StringComparison.Ordinal)) continue;
                    if (!_adbKnown.Contains(a)) _adbKnown.Add(a);
                }
            }
            catch (Exception ex) { ErrorLog.Write("load android", ex); }
        }

        void RememberAddr(string addr)
        {
            string a = AdbClient.Normalize(addr);
            if (a.Length == 0 || _adbKnown.Contains(a)) return;
            _adbKnown.Add(a);
            try { AtomicFile.WriteAllText(AndroidAddrFile, string.Join("\r\n", _adbKnown.ToArray()) + "\r\n"); }
            catch (Exception ex) { ErrorLog.Write("save android", ex); }
        }
    }
}
