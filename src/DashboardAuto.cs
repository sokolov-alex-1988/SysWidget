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
using System.Windows.Threading;

namespace SysWidget
{
    /// <summary>
    /// Вкладка «Автозагрузка»: всё, что запускается при входе в Windows и загрузке системы — реестр (пользователь и все
    /// пользователи), папки «Автозагрузка», задачи планировщика (при входе и загрузке, кроме встроенных) и автоматические
    /// службы сторонних программ. Для каждой записи — влияние, оценка риска, подпись; запись можно отключить и включить обратно.
    /// Записи пользователя меняются без прав, общие, задачи и службы — с правами администратора.
    /// </summary>
    public sealed partial class Dashboard
    {
        TableHost _auGridHost;
        TableGrid _at;
        TextBlock _auStatus, _auHint, _auDetLeft, _auDetRight;
        TextBox _auFilter;
        readonly List<Border> _auModeChips = new List<Border>();
        readonly List<TextBlock> _auModeTexts = new List<TextBlock>();
        Action _auModeRefresh;
        readonly Dictionary<StartupItem, ProcRow> _auRisk = new Dictionary<StartupItem, ProcRow>();
        static readonly Dictionary<string, string> AuDesc = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int _auMode;                        // 0 — все, 1 — включены, 2 — отключены, 3 — сторонние
        string _auText = "";
        string _autoTabName = "";

        FrameworkElement BuildAutoView()
        {
            // окно собирается заново при каждом открытии — списки чипов не должны копить старые
            _auModeChips.Clear();
            _auModeTexts.Clear();
            var host = new Grid();
            host.Visibility = Visibility.Collapsed;
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var bar = new WrapPanel();
            bar.Margin = new Thickness(14, 8, 14, 2);
            TextBlock t;
            bar.Children.Add(PillBtn(Lang.S("Включить", "Enable"), delegate { AutoToggle(SelectedAuto(), true); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Отключить", "Disable"), delegate { AutoToggle(SelectedAuto(), false); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Отложить…", "Delay…"), delegate { AutoDelay(SelectedAuto(), false); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Без задержки", "No delay"), delegate { AutoDelay(SelectedAuto(), true); }, out t));
            Border bootBtn = PillBtn(Lang.S("Ускорить загрузку…", "Speed up boot…"), delegate { AutoBootWizard(); }, out t);
            bootBtn.ToolTip = Theme.Tip(Lang.S("Мастер: отложить лишние программы и службы, включить быстрый запуск Windows и посмотреть историю загрузки. Всё обратимо.",
                "Wizard: delay extra programs and services, turn on Windows fast startup and view boot history. Everything is reversible."));
            bar.Children.Add(bootBtn);
            bar.Children.Add(PillBtn(Lang.S("Открыть папку", "Open folder"), delegate { AutoOpenFolder(SelectedAuto()); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Найти в интернете", "Search the web"), delegate { AutoWebSearch(); }, out t));
            Border vtBtn = PillBtn(Lang.S("VirusTotal", "VirusTotal"), delegate { AutoVirusTotal(); }, out t);
            vtBtn.ToolTip = Theme.Tip(Lang.S("Посчитать SHA-256 файла записи и открыть его отчёт на VirusTotal в браузере. Сам файл никуда не отправляется.",
                "Compute the entry file SHA-256 and open its VirusTotal report in the browser. The file itself is not uploaded."));
            bar.Children.Add(vtBtn);
            Border hidBtn = PillBtn(Lang.S("Скрытые места…", "Hidden places…"), delegate { AutoHiddenPlaces(); }, out t);
            hidBtn.ToolTip = Theme.Tip(Lang.S("Проверить места, которых нет в обычном списке: перехват запуска (IFEO), AppInit_DLLs, Winlogon, WMI-подписки, RunOnce, надстройки Проводника. Только чтение.",
                "Check locations missing from the regular list: launch hijacks (IFEO), AppInit_DLLs, Winlogon, WMI subscriptions, RunOnce, Explorer add-ons. Read only."));
            bar.Children.Add(hidBtn);
            bar.Children.Add(PillBtn(Lang.S("Обновить", "Refresh"), delegate { AutoRescan(); }, out t));

            TextBlock fl = Small(10.5, cMid);
            fl.Text = Lang.S("Фильтр:", "Filter:");
            fl.VerticalAlignment = VerticalAlignment.Center;
            fl.Margin = new Thickness(10, 0, 6, 4);
            bar.Children.Add(fl);

            _auFilter = MakeFilter(Lang.S("Название, источник, компания или команда", "Name, source, company or command"));
            _auFilter.TextChanged += delegate { if (_at != null) { _auText = _auFilter.Text.Trim(); _at.Refilter(); AutoUpdateStatus(); } };
            bar.Children.Add(_auFilter);

            string[] modes = { Lang.S("Все", "All"), Lang.S("Включены", "Enabled"), Lang.S("Отключены", "Disabled"), Lang.S("Сторонние", "Third-party") };
            foreach (string mn in modes) _auModeTexts.Add(new TextBlock { Text = mn });     // названия — для строки состояния
            bar.Children.Add(DropPill(Lang.S("Показать", "Show"), modes, delegate { return _auMode; }, delegate(int i) { AutoSetMode(i); }, out _auModeRefresh));
            Grid.SetRow(bar, 0);
            host.Children.Add(bar);

            _auGridHost = new TableHost();
            _at = _auGridHost.Table;
            _auGridHost.Margin = new Thickness(14, 2, 10, 0);
            _at.KeyOf = delegate(object o) { StartupItem s = (StartupItem)o; return s.Kind + "|" + s.Name + "|" + s.Command; };
            _at.Include = AutoInclude;
            _at.SetColumns(AutoColumns(), 5, true);
            _at.SelectionChanged += delegate { AutoUpdateStatus(); AutoShowDetails(SelectedAuto()); };
            _at.ContextRequested += delegate(object o) { AutoContext((StartupItem)o); };
            Grid.SetRow(_auGridHost, 1);
            host.Children.Add(_auGridHost);

            host.Children.Add(MakeDetails(2, out _auDetLeft, out _auDetRight));
            AutoShowDetails(null);

            host.Children.Add(MakeStatusRow(3, out _auStatus, out _auHint));

            AutoMarkModes();
            return host;
        }

        // ------------------------------------------------------------ данные и столбцы

        StartupItem SelectedAuto() { return _at == null ? null : _at.Selected as StartupItem; }

        static string ImpactText(StartupItem s)
        {
            if (!s.Enabled) return "";
            switch (s.Impact)
            {
                case 3: return Lang.S("Высокое", "High");
                case 2: return Lang.S("Среднее", "Medium");
                case 1: return Lang.S("Низкое", "Low");
                default: return Lang.S("Не запущено", "Not running");
            }
        }

        /// <summary>Оценка риска записи: по файлу (расположение, компания, описание, подпись). Кэш обновляется вместе с таблицей.</summary>
        ProcRow AutoRiskOf(StartupItem s)
        {
            ProcRow r;
            if (_auRisk.TryGetValue(s, out r)) return r;
            r = new ProcRow();
            r.Path = s.Exe != null && Path.IsPathRooted(s.Exe) && File.Exists(s.Exe) ? s.Exe : "";
            r.Name = r.Path.Length > 0 ? Path.GetFileName(r.Path) : s.Name;
            r.Company = s.Company ?? "";
            if (r.Path.Length > 0)
            {
                string d;
                lock (AuDesc)
                {
                    if (!AuDesc.TryGetValue(r.Path, out d))
                    {
                        try { d = (FileVersionInfo.GetVersionInfo(r.Path).FileDescription ?? "").Trim(); } catch { d = ""; }
                        AuDesc[r.Path] = d;
                    }
                }
                r.Product = d;
                SigInfo sig = SigCheck.Get(r.Path);
                if (sig != null) { r.Signed = sig.Status; r.Publisher = sig.Publisher; r.SigNote = sig.Note; }
                ProcCollector.Score(r);
            }
            else r.RiskWhy = Lang.S("файл не найден или путь не определён", "file not found or the path is unknown");
            _auRisk[s] = r;
            return r;
        }

        GridColumn[] AutoColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Название", "Name"), Width = 250, Min = 80,
                    Text = delegate(object o) { return ((StartupItem)o).Name; },
                    Color = delegate(object o) { return ((StartupItem)o).Enabled ? Theme.TextHi : Theme.TextMid; } },
                new GridColumn { Title = Lang.S("Источник", "Source"), Width = 190, Min = 60,
                    Text = delegate(object o) { return ((StartupItem)o).Source; } },
                new GridColumn { Title = Lang.S("Состояние", "State"), Width = 100, Min = 60,
                    Text = delegate(object o) { StartupItem s = (StartupItem)o; return s.DelayMode == 1 ? Lang.S("Отложено", "Delayed") : s.Enabled ? Lang.S("Включено", "Enabled") : Lang.S("Отключено", "Disabled"); },
                    Color = delegate(object o) { StartupItem s = (StartupItem)o; return s.DelayMode == 1 ? Theme.Accent : s.Enabled ? Theme.OkColor : Theme.TextMid; },
                    Compare = delegate(object a, object b) { return ((StartupItem)a).Enabled.CompareTo(((StartupItem)b).Enabled); } },
                new GridColumn { Title = Lang.S("Задержка", "Delay"), Width = 150, Min = 60,
                    Text = delegate(object o) { return DelayText((StartupItem)o); },
                    Color = delegate(object o) { return Theme.Accent; },
                    Compare = delegate(object a, object b) { return ((StartupItem)a).DelaySec.CompareTo(((StartupItem)b).DelaySec); } },
                new GridColumn { Title = Lang.S("Влияние", "Impact"), Width = 110, Min = 60,
                    Text = delegate(object o) { return ImpactText((StartupItem)o); },
                    Color = delegate(object o) { StartupItem s = (StartupItem)o; return s.Impact >= 3 ? Theme.WarnColor : s.Impact == 2 ? Theme.BattMidColor : Theme.TextLabel; },
                    Compare = delegate(object a, object b) { return ((StartupItem)a).Impact.CompareTo(((StartupItem)b).Impact); } },
                new GridColumn { Title = Lang.S("Риск", "Risk"), Width = 70, Min = 50,
                    Text = delegate(object o) { ProcRow r = AutoRiskOf((StartupItem)o); return r.Path.Length > 0 ? r.Risk + "%" : ""; },
                    Color = delegate(object o) { int k = AutoRiskOf((StartupItem)o).Risk; return k >= 50 ? Theme.WarnColor : k >= 25 ? Theme.BattMidColor : Theme.OkColor; },
                    Compare = delegate(object a, object b) { return AutoRiskOf((StartupItem)a).Risk.CompareTo(AutoRiskOf((StartupItem)b).Risk); } },
                new GridColumn { Title = Lang.S("Компания", "Company"), Width = 170, Min = 60,
                    Text = delegate(object o) { return ((StartupItem)o).Company; } },
                new GridColumn { Title = Lang.S("Команда", "Command"), Width = 420, Min = 120, Flex = true,
                    Text = delegate(object o) { return ((StartupItem)o).Command; },
                    Color = delegate(object o) { return Theme.TextMid; } }
            };
        }

        static bool AutoHas(string hay, string needle)
        {
            return hay != null && hay.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        bool AutoInclude(object o)
        {
            StartupItem s = (StartupItem)o;
            if (_auMode == 1 && !s.Enabled) return false;
            if (_auMode == 2 && s.Enabled) return false;
            if (_auMode == 3 && AutoHas(s.Company, "Microsoft")) return false;
            string f = _auText ?? "";
            if (f.Length == 0) return true;
            return AutoHas(s.Name, f) || AutoHas(s.Source, f) || AutoHas(s.Company, f) || AutoHas(s.Command, f);
        }

        void AutoMarkModes()
        {
            if (_auModeRefresh != null) _auModeRefresh();
        }

        void AutoSetMode(int mode)
        {
            _auMode = mode;
            AutoMarkModes();
            if (_at != null) _at.Refilter();
            AutoUpdateStatus();
        }

        // ------------------------------------------------------------ обновление

        /// <summary>Вкладка открылась или закрылась: при открытии показываем последний результат и при необходимости пересканируем.</summary>
        void AutoActivate(bool on)
        {
            if (!on || _win == null || !_win.IsVisible) return;
            AutoApply();
            if (Autostart.Checked == DateTime.MinValue || (DateTime.Now - Autostart.Checked).TotalMinutes > 1) AutoRescan();
        }

        void AutoRescan()
        {
            Autostart.Run(delegate
            {
                Window w = _win;
                if (w == null) return;
                try { w.Dispatcher.BeginInvoke((Action)delegate { AutoApply(); }); } catch { }
            });
            AutoUpdateStatus();
        }

        void AutoApply()
        {
            if (_win == null || _at == null) return;
            _auRisk.Clear();
            var items = new List<object>();
            foreach (StartupItem s in Autostart.Items) items.Add(s);
            _at.SetItems(items);
            AutoUpdateStatus();
            AutoShowDetails(SelectedAuto());
        }

        void AutoUpdateStatus()
        {
            if (_at == null || _auStatus == null) return;
            int all = _at.AllCount, view = _at.ViewCount;
            if (_tabTexts[3] != null && _autoTabName.Length > 0 && all > 0) SetText(_tabTexts[3], _autoTabName + " [" + all + "]");
            // число записей — в подписи категории «Автозагрузка [N]»; в нижней строке не дублируем
            string s = Autostart.Busy && all == 0 ? Lang.S("Идёт сканирование…", "Scanning…") : "";
            // выбранная запись — в панели сведений, режим и фильтр — на чипах и в поле фильтра;
            // в строке не дублируем
            SetText(_auStatus, s);
            SetText(_auHint, AdminMode.IsElevated ? ""
                : Lang.S("Общие записи, задачи планировщика и службы меняются с правами администратора (Настройки → Система → «Режим администратора»)",
                         "Shared entries, scheduled tasks and services are changed with administrator rights (Settings → System → “Administrator mode”)"));
        }

        void AutoShowDetails(StartupItem s)
        {
            if (_auDetLeft == null) return;
            _auDetLeft.Inlines.Clear();
            _auDetRight.Inlines.Clear();
            if (s == null)
            {
                DetLine(_auDetLeft, Lang.S("Сведения", "Details"), Lang.S("выберите запись в списке", "select an entry in the list"), cMid);
                return;
            }
            ProcRow r = AutoRiskOf(s);
            DetLine(_auDetLeft, Lang.S("Запись", "Entry"), s.Name + "  ·  " + s.Source, cHi);
            DetLine(_auDetLeft, Lang.S("Команда", "Command"), s.Command, cLabel);
            DetLine(_auDetLeft, Lang.S("Файл", "File"), s.Exe, cLabel);
            DetLine(_auDetLeft, Lang.S("Расположение записи", "Entry location"), s.Kind == 4 || s.Kind == 5 ? s.Ref : "", cLabel);
            string sig = r.Path.Length == 0 ? "" : (r.Signed == 0 ? Lang.S("проверяется…", "checking…") : r.SigNote + (r.Publisher.Length > 0 ? "  ·  " + r.Publisher : ""));
            DetLine(_auDetRight, Lang.S("Состояние", "State"), (s.Enabled ? Lang.S("включено", "enabled") : Lang.S("отключено", "disabled"))
                + (s.Enabled ? "  ·  " + Lang.S("влияние: ", "impact: ") + ImpactText(s) : ""), s.Enabled ? cOk : cLabel);
            if (s.DelayMode > 0) DetLine(_auDetRight, Lang.S("Задержка", "Delay"), DelayText(s), cAccent);
            DetLine(_auDetRight, Lang.S("Подпись", "Signature"), sig, r.Signed == 1 ? cOk : r.Signed >= 2 ? Theme.BattMidColor : cLabel);
            DetLine(_auDetRight, Lang.S("Риск", "Risk"), r.Path.Length > 0 ? r.Risk + "%  " + r.RiskWhy : r.RiskWhy,
                r.Risk >= 50 ? Theme.WarnColor : r.Risk >= 25 ? Theme.BattMidColor : cLabel);
            DetLine(_auDetRight, Lang.S("Компания", "Company"), s.Company, cLabel);
            if (!s.CanToggle) DetLine(_auDetRight, Lang.S("Изменение", "Changing"), s.Lock, cMid);
        }

        // ------------------------------------------------------------ действия

        string AutoCaption { get { return Lang.S("SysWidget — автозагрузка", "SysWidget — startup"); } }

        void AutoMessage(string text)
        {
            DarkDialog.Show(_win, text, AutoCaption, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        void AutoToggle(StartupItem s, bool enable)
        {
            if (s == null) { AutoMessage(Lang.S("Выберите запись в списке.", "Select an entry in the list.")); return; }
            if (s.DelayMode == 1 && enable) { AutoDelay(s, true); return; }      // «Включить» у отложенной записи = вернуть обычный запуск
            if (s.Enabled == enable) { AutoMessage(enable ? Lang.S("Запись уже включена.", "The entry is already enabled.") : Lang.S("Запись уже отключена.", "The entry is already disabled.")); return; }
            if (!s.CanToggle) { AutoMessage(s.Name + "\n\n" + s.Lock); return; }
            if (!enable && DarkDialog.Show(_win, Lang.S("Отключить запись «", "Disable the entry “") + s.Name + Lang.S("»?\n\nЕё можно будет включить обратно.", "”?\n\nYou can enable it again."),
                AutoCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

            string err = null;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                err = enable ? Autostart.SetEnabled(s, true)
                    : SysActions.DisableStartup(s, Lang.S("Отключена автозагрузка: ", "Startup disabled: ") + s.Name, "auto_off|" + s.Kind + "|" + s.RegName + "|" + s.Ref + "|" + s.Name, true);
                Window w = _win;
                if (w == null) return;
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    if (enable)
                    {
                        string autoText = Lang.S("Включена автозагрузка: ", "Startup enabled: ") + s.Name + (string.IsNullOrEmpty(err) ? "" : Lang.S(" (ошибка)", " (error)"));
                        ActionLog.Add(0, autoText, "");
                        if (string.IsNullOrEmpty(err))
                            ChangeLog.Record("autostart", autoText, Lang.S("Отключить автозагрузку ", "Disable startup ") + s.Name, s.Name, s.Kind + "|" + s.RegName + "|" + s.Ref + "|0");
                    }
                    else if (!string.IsNullOrEmpty(err))
                        ActionLog.Add(0, Lang.S("Не удалось отключить автозагрузку: ", "Could not disable startup: ") + s.Name, "");
                    if (!string.IsNullOrEmpty(err)) AutoMessage(s.Name + "\n\n" + err);
                    if (_at != null) _at.Refilter();
                    AutoUpdateStatus();
                    AutoShowDetails(SelectedAuto());
                    AutoRescan();
                });
            });
        }

        void AutoOpenFolder(StartupItem s)
        {
            if (s == null || string.IsNullOrEmpty(s.Exe) || !File.Exists(s.Exe)) { AutoMessage(Lang.S("У выбранной записи нет доступного файла.", "The selected entry has no available file.")); return; }
            try { Process.Start("explorer.exe", "/select,\"" + s.Exe + "\""); }
            catch (Exception ex) { ErrorLog.Write("auto open folder", ex); }
        }

        void AutoWebSearch()
        {
            StartupItem s = SelectedAuto();
            if (s == null) { AutoMessage(Lang.S("Выберите запись автозагрузки в списке.", "Select a startup entry in the list.")); return; }
            WebSearchGo(WebSearch.StartupQuery(s.Name, s.Exe), AutoCaption);
        }

        void AutoVirusTotal()
        {
            StartupItem s = SelectedAuto();
            if (s == null) { AutoMessage(Lang.S("Выберите запись автозагрузки в списке.", "Select a startup entry in the list.")); return; }
            VirusTotalFor(s.Exe, AutoCaption);
        }

        /// <summary>Мастер «Ускорить загрузку»: отложить лишнее, службы, быстрый запуск, история загрузки.</summary>
        void AutoBootWizard()
        {
            if (_win == null) return;
            BootWizardDialog.Show(_win);
            AutoRescan();
        }

        /// <summary>Расширенный аудит скрытых мест автозапуска (только чтение) — в отдельном окне отчёта.</summary>
        void AutoHiddenPlaces()
        {
            if (_win == null) return;
            SetText(_auStatus, Lang.S("Ищу скрытые точки автозапуска…", "Looking for hidden startup locations…"));
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                string text; int count = 0;
                try { text = HiddenAutostart.Report(out count); }
                catch (Exception ex) { ErrorLog.Write("hidden autostart", ex); text = ex.Message; }
                Window w = _win;
                if (w == null) return;
                try
                {
                    w.Dispatcher.BeginInvoke((Action)delegate
                    {
                        if (_win == null) return;
                        AutoUpdateStatus();
                        ReportWindow.Show(_win, Lang.S("Скрытые точки автозапуска", "Hidden startup locations"), text, "hidden-autostart.txt");
                    });
                }
                catch { }
            });
        }

        void AutoContext(StartupItem s)
        {
            var m = DarkMenu.Create();
            m.Items.Add(MenuEntry(Lang.S("Включить", "Enable"), delegate { AutoToggle(s, true); }));
            m.Items.Add(MenuEntry(Lang.S("Отключить", "Disable"), delegate { AutoToggle(s, false); }));
            m.Items.Add(MenuEntry(Lang.S("Отложить запуск…", "Delay start…"), delegate { AutoDelay(s, false); }));
            m.Items.Add(MenuEntry(Lang.S("Убрать задержку", "Remove delay"), delegate { AutoDelay(s, true); }));
            m.Items.Add(new Separator());
            m.Items.Add(MenuEntry(Lang.S("Открыть папку с файлом", "Open file folder"), delegate { AutoOpenFolder(s); }));
            m.Items.Add(MenuEntry(Lang.S("Найти в интернете", "Search the web"), delegate { WebSearchGo(WebSearch.StartupQuery(s.Name, s.Exe), AutoCaption); }));
            m.Items.Add(MenuEntry(Lang.S("Проверить на VirusTotal", "Check on VirusTotal"), delegate { VirusTotalFor(s.Exe, AutoCaption); }));
            m.Items.Add(MenuEntry(Lang.S("Копировать команду", "Copy command"), delegate { try { Clipboard.SetText(s.Command); } catch { } }));
            m.PlacementTarget = _at;
            m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            m.IsOpen = true;
        }
    }
}
