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
    /// Вкладка «Драйверы»: драйверы Windows (WMI Win32_SystemDriver) с состоянием, типом запуска, файлом, компанией, версией, датой и
    /// проверкой цифровой подписи (SigCheck). Режимы «Все / Работают / Остановлены / Не Microsoft / Без подписи», фильтр, панель сведений.
    /// Только просмотр: драйверы отсюда не запускаются, не останавливаются и не удаляются.
    /// </summary>
    public sealed partial class Dashboard
    {
        TableHost _drvHost;
        TableGrid _dt;
        DrvCollector _dc;
        DispatcherTimer _drvTimer;
        TextBlock _drvStatus, _drvHint, _drvDetLeft, _drvDetRight;
        TextBox _drvFilter;
        readonly List<Border> _drvModeChips = new List<Border>();
        readonly List<TextBlock> _drvModeTexts = new List<TextBlock>();
        Action _drvModeRefresh;
        int _drvBusy;
        int _drvMode;                       // 0 — все, 1 — работают, 2 — остановлены, 3 — не Microsoft, 4 — без подписи
        string _drvText = "";
        string _drvTabName = "";

        FrameworkElement BuildDrvView()
        {
            // окно собирается заново при каждом открытии — списки чипов не должны копить старые
            _drvModeChips.Clear();
            _drvModeTexts.Clear();
            var host = new Grid();
            host.Visibility = Visibility.Collapsed;
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var bar = new WrapPanel();
            bar.Margin = new Thickness(14, 8, 14, 2);
            TextBlock t;
            bar.Children.Add(PillBtn(Lang.S("Открыть папку", "Open folder"), delegate { DrvOpenFolder(SelectedDrv()); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Копировать путь", "Copy path"), delegate { DrvCopy(SelectedDrv()); }, out t));

            TextBlock fl = Small(10.5, cMid);
            fl.Text = Lang.S("Фильтр:", "Filter:");
            fl.VerticalAlignment = VerticalAlignment.Center;
            fl.Margin = new Thickness(10, 0, 6, 4);
            bar.Children.Add(fl);

            _drvFilter = MakeFilter(Lang.S("Название, имя, описание, компания, файл", "Display name, name, description, company, file"));
            _drvFilter.TextChanged += delegate { if (_dt != null) { _drvText = _drvFilter.Text.Trim(); _dt.Refilter(); DrvUpdateStatus(); } };
            bar.Children.Add(_drvFilter);

            string[] modes = { Lang.S("Все", "All"), Lang.S("Работают", "Running"), Lang.S("Остановлены", "Stopped"), Lang.S("Не Microsoft", "Non-Microsoft"), Lang.S("Без подписи", "Unsigned") };
            foreach (string mn in modes) _drvModeTexts.Add(new TextBlock { Text = mn });     // названия — для строки состояния
            bar.Children.Add(DropPill(Lang.S("Показать", "Show"), modes, delegate { return _drvMode; }, delegate(int i) { DrvSetMode(i); }, out _drvModeRefresh));
            Grid.SetRow(bar, 0);
            host.Children.Add(bar);

            _drvHost = new TableHost();
            _dt = _drvHost.Table;
            _drvHost.Margin = new Thickness(14, 2, 10, 0);
            _dt.KeyOf = delegate(object o) { return ((DrvRow)o).Name; };
            _dt.Include = DrvInclude;
            _dt.SetColumns(DrvColumns(), 0, false);
            _dt.SelectionChanged += delegate { DrvUpdateStatus(); DrvShowDetails(SelectedDrv()); };
            _dt.ContextRequested += delegate(object o) { DrvContext((DrvRow)o); };
            Grid.SetRow(_drvHost, 1);
            host.Children.Add(_drvHost);

            host.Children.Add(MakeDetails(2, out _drvDetLeft, out _drvDetRight));
            DrvShowDetails(null);

            host.Children.Add(MakeStatusRow(3, out _drvStatus, out _drvHint));

            DrvMarkModes();
            return host;
        }

        // ------------------------------------------------------------ столбцы и фильтр

        static string DrvStateText(DrvRow r)
        {
            return r.State == "Running" ? Lang.S("Работает", "Running") : r.State == "Stopped" ? Lang.S("Остановлен", "Stopped") : r.State;
        }

        static string DrvStartText(DrvRow r)
        {
            switch (r.StartMode)
            {
                case "Boot": return Lang.S("При загрузке", "Boot");
                case "System": return Lang.S("Система", "System");
                case "Auto": return Lang.S("Автоматически", "Automatic");
                case "Manual": return Lang.S("Вручную", "Manual");
                case "Disabled": return Lang.S("Отключён", "Disabled");
                default: return r.StartMode;
            }
        }

        static string DrvKindText(DrvRow r)
        {
            switch (r.Kind)
            {
                case "Kernel Driver": return Lang.S("Ядро", "Kernel");
                case "File System Driver": return Lang.S("Файловая система", "File system");
                case "Recognizer Driver": return Lang.S("Распознаватель", "Recognizer");
                default: return r.Kind;
            }
        }

        /// <summary>Подпись файла драйвера: null — проверка ещё идёт или файла нет.</summary>
        static SigInfo DrvSig(DrvRow r)
        {
            return r.File.Length == 0 ? null : SigCheck.Get(r.File);
        }

        static string DrvSigText(DrvRow r)
        {
            if (r.File.Length == 0) return "";
            SigInfo s = DrvSig(r);
            if (s == null) return Lang.S("проверяется…", "checking…");
            switch (s.Status)
            {
                case 1: return Lang.S("Подписан", "Signed");
                case 2: return s.Note == Lang.S("файла нет", "file not found") ? Lang.S("Файла нет", "No file") : Lang.S("Нет подписи", "Unsigned");
                case 3: return Lang.S("Нарушена!", "Broken!");
                case 4: return Lang.S("Не доверенный", "Untrusted");
                case 5: return Lang.S("Срок истёк", "Expired");
                default: return "";
            }
        }

        GridColumn[] DrvColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Драйвер", "Driver"), Width = 240, Min = 80,
                    Text = delegate(object o) { return ((DrvRow)o).Display; },
                    Color = delegate(object o) { return ((DrvRow)o).Running ? Theme.TextHi : Theme.TextLabel; } },
                new GridColumn { Title = Lang.S("Имя", "Name"), Width = 140, Min = 60,
                    Text = delegate(object o) { return ((DrvRow)o).Name; } },
                new GridColumn { Title = Lang.S("Состояние", "State"), Width = 100, Min = 60,
                    Text = delegate(object o) { return DrvStateText((DrvRow)o); },
                    Color = delegate(object o) { return ((DrvRow)o).Running ? Theme.OkColor : Theme.TextMid; },
                    Compare = delegate(object a, object b) { return ((DrvRow)a).Running.CompareTo(((DrvRow)b).Running); } },
                new GridColumn { Title = Lang.S("Запуск", "Startup"), Width = 120, Min = 60,
                    Text = delegate(object o) { return DrvStartText((DrvRow)o); },
                    Color = delegate(object o) { return ((DrvRow)o).StartMode == "Disabled" ? Theme.TextMid : Theme.TextLabel; } },
                new GridColumn { Title = Lang.S("Подпись", "Signature"), Width = 110, Min = 60,
                    Text = delegate(object o) { return DrvSigText((DrvRow)o); },
                    Color = delegate(object o)
                    {
                        SigInfo s = DrvSig((DrvRow)o);
                        if (s == null) return Theme.TextMid;
                        return s.Status == 1 ? Theme.OkColor : s.Status == 5 || s.Status == 4 ? Theme.BattMidColor : Theme.WarnColor;
                    },
                    Compare = delegate(object a, object b)
                    {
                        SigInfo x = DrvSig((DrvRow)a), y = DrvSig((DrvRow)b);
                        return (x == null ? 0 : x.Status).CompareTo(y == null ? 0 : y.Status);
                    } },
                new GridColumn { Title = Lang.S("Издатель", "Publisher"), Width = 180, Min = 60,
                    Text = delegate(object o) { SigInfo s = DrvSig((DrvRow)o); return s == null ? "" : s.Publisher; } },
                new GridColumn { Title = Lang.S("Компания", "Company"), Width = 170, Min = 60,
                    Text = delegate(object o) { return ((DrvRow)o).Company; } },
                new GridColumn { Title = Lang.S("Версия", "Version"), Width = 130, Min = 50,
                    Text = delegate(object o) { return ((DrvRow)o).Version; } },
                new GridColumn { Title = Lang.S("Дата файла", "File date"), Width = 100, Min = 60,
                    Text = delegate(object o) { DateTime d = ((DrvRow)o).Date; return d.Ticks == 0 ? "" : d.ToString("dd.MM.yyyy", CultureInfo.CurrentCulture); },
                    Compare = delegate(object a, object b) { return ((DrvRow)a).Date.CompareTo(((DrvRow)b).Date); } },
                new GridColumn { Title = Lang.S("Тип", "Type"), Width = 130, Min = 60,
                    Text = delegate(object o) { return DrvKindText((DrvRow)o); } },
                new GridColumn { Title = Lang.S("Файл", "File"), Width = 340, Min = 120, Flex = true,
                    Text = delegate(object o) { return ((DrvRow)o).File; },
                    Color = delegate(object o) { return Theme.TextMid; } }
            };
        }

        static bool DrvHas(string hay, string needle)
        {
            return hay != null && hay.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        bool DrvInclude(object o)
        {
            DrvRow r = (DrvRow)o;
            if (_drvMode == 1 && !r.Running) return false;
            if (_drvMode == 2 && r.Running) return false;
            if (_drvMode == 3 && r.IsMicrosoft) return false;
            if (_drvMode == 4)
            {
                SigInfo s = DrvSig(r);
                if (s == null || s.Status == 1) return false;
            }
            string f = _drvText ?? "";
            if (f.Length == 0) return true;
            return DrvHas(r.Display, f) || DrvHas(r.Name, f) || DrvHas(r.Description, f) || DrvHas(r.Company, f) || DrvHas(r.File, f);
        }

        void DrvMarkModes()
        {
            if (_drvModeRefresh != null) _drvModeRefresh();
        }

        void DrvSetMode(int mode)
        {
            _drvMode = mode;
            DrvMarkModes();
            if (_dt != null) _dt.Refilter();
            DrvUpdateStatus();
        }

        DrvRow SelectedDrv() { return _dt == null ? null : _dt.Selected as DrvRow; }

        // ------------------------------------------------------------ обновление данных

        void DrvActivate(bool on)
        {
            if (on)
            {
                if (_win == null || !_win.IsVisible) return;
                if (_dc == null) _dc = new DrvCollector();
                if (_drvTimer == null)
                {
                    _drvTimer = new DispatcherTimer();
                    _drvTimer.Interval = TimeSpan.FromSeconds(15);
                    _drvTimer.Tick += delegate { DrvRefresh(); };
                }
                if (!_drvTimer.IsEnabled) { _drvTimer.Start(); DrvRefresh(); }
            }
            else if (_drvTimer != null) _drvTimer.Stop();
        }

        void DrvRefresh()
        {
            if (_dc == null || _win == null || _drvBusy != 0) return;
            _drvBusy = 1;
            DrvCollector dc = _dc;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                List<DrvRow> rows = null;
                try { rows = dc.Sample(); }
                catch (Exception ex) { ErrorLog.Write("drivers refresh", ex); }
                Window w = _win;
                if (w == null) { _drvBusy = 0; return; }
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    _drvBusy = 0;
                    if (rows == null || _win == null || _tab != 6 || _dt == null) return;
                    _dt.SetItems(rows.ConvertAll<object>(delegate(DrvRow r) { return (object)r; }));
                    DrvUpdateStatus();
                    DrvShowDetails(SelectedDrv());
                });
            });
        }

        void DrvUpdateStatus()
        {
            if (_dt == null || _drvStatus == null) return;
            int all = _dt.AllCount, view = _dt.ViewCount;
            if (_tabTexts[6] != null && _drvTabName.Length > 0 && all > 0) SetText(_tabTexts[6], _drvTabName + " [" + all + "]");
            // число драйверов — в подписи категории «Драйверы [N]»; в нижней строке не дублируем
            string s = "";
            // выбранный драйвер — в панели сведений, режим и фильтр — на чипах и в поле фильтра;
            // в строке не дублируем
            SetText(_drvStatus, s);
            SetText(_drvHint, Lang.S("Только просмотр: драйверы отсюда не меняются", "View only: drivers are not changed from here"));
        }

        void DrvShowDetails(DrvRow r)
        {
            _drvDetLeft.Inlines.Clear();
            _drvDetRight.Inlines.Clear();
            if (r == null)
            {
                DetLine(_drvDetLeft, Lang.S("Сведения", "Details"), Lang.S("выберите драйвер в списке", "select a driver in the list"), cMid);
                return;
            }
            DetLine(_drvDetLeft, Lang.S("Драйвер", "Driver"), r.Display + "  ·  " + r.Name, cHi);
            DetLine(_drvDetLeft, Lang.S("Описание", "Description"), r.Description, cLabel);
            DetLine(_drvDetLeft, Lang.S("Файл", "File"), r.File, cLabel);
            SigInfo sg = DrvSig(r);
            DetLine(_drvDetRight, Lang.S("Состояние", "State"), DrvStateText(r) + "  ·  " + DrvStartText(r) + "  ·  " + DrvKindText(r), r.Running ? cOk : cLabel);
            DetLine(_drvDetRight, Lang.S("Подпись", "Signature"), DrvSigText(r) + (sg != null && sg.Publisher.Length > 0 ? "  ·  " + sg.Publisher : ""),
                sg == null ? cLabel : sg.Status == 1 ? cOk : sg.Status >= 4 ? Theme.BattMidColor : Theme.WarnColor);
            DetLine(_drvDetRight, Lang.S("Версия и дата", "Version and date"), r.Version + (r.Date.Ticks > 0 ? "  ·  " + r.Date.ToString("dd.MM.yyyy", CultureInfo.CurrentCulture) : ""), cLabel);
            DetLine(_drvDetRight, Lang.S("Компания", "Company"), r.Company, cLabel);
        }

        // ------------------------------------------------------------ действия

        void DrvOpenFolder(DrvRow r)
        {
            if (r == null || r.File.Length == 0 || !File.Exists(r.File))
            {
                DarkDialog.Show(_win, Lang.S("У выбранного драйвера нет доступного файла.", "The selected driver has no available file."), Lang.S("SysWidget — драйверы", "SysWidget — drivers"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            try { Process.Start("explorer.exe", "/select,\"" + r.File + "\""); }
            catch (Exception ex) { ErrorLog.Write("drv open folder", ex); }
        }

        void DrvCopy(DrvRow r)
        {
            if (r == null) return;
            try { Clipboard.SetText(r.File.Length > 0 ? r.File : r.Name); } catch { }
        }

        void DrvContext(DrvRow r)
        {
            var m = DarkMenu.Create();
            m.Items.Add(MenuEntry(Lang.S("Открыть папку с файлом", "Open file folder"), delegate { DrvOpenFolder(r); }));
            m.Items.Add(MenuEntry(Lang.S("Копировать путь", "Copy path"), delegate { DrvCopy(r); }));
            m.Items.Add(MenuEntry(Lang.S("Копировать имя драйвера", "Copy driver name"), delegate { try { Clipboard.SetText(r.Name); } catch { } }));
            m.PlacementTarget = _dt;
            m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            m.IsOpen = true;
        }
    }
}
