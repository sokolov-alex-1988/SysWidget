// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace SysWidget
{
    /// <summary>Строка вкладки «Тревоги и действия»: тревога, действие или запись карантина/правила.</summary>
    sealed class LogRow
    {
        public DateTime Time;
        public int Type;        // 0 — тревога, 1 — серьёзная тревога, 2 — действие, 3 — карантин, 4 — правило
        public string Text = "";
    }

    /// <summary>
    /// Вкладка «Тревоги и действия»: журнал тревог и действий пользователя.
    /// Правила для программ и карантин — в «Действиях → Правилах», откат изменений — в «Действия → Точки и откат».
    /// </summary>
    public sealed partial class Dashboard
    {
        TableHost _lgHost;
        TableGrid _lg;
        DispatcherTimer _lgTimer;
        TextBlock _lgStatus, _lgHint, _lgEmpty;
        TextBox _lgFilter;
        readonly List<TextBlock> _lgModeTexts = new List<TextBlock>();
        Action _lgModeRefresh;
        int _lgMode;                        // 0 — всё, 1 — тревоги, 2 — действия
        string _lgText = "";
        int _lgAlertVer = -1, _lgActionVer = -1, _lgShownMode = -1;
        string _logTabName = "";

        FrameworkElement BuildLogView()
        {
            // окно собирается заново при каждом открытии — списки не должны копить старые
            _lgModeTexts.Clear();
            _lgShownMode = -1;      // таблица новая и без столбцов: иначе после повторного открытия окна текст не рисуется
            _lgAlertVer = _lgActionVer = -1;
            var host = new Grid();
            host.Visibility = Visibility.Collapsed;
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var bar = new WrapPanel();
            bar.Margin = new Thickness(14, 8, 14, 2);
            TextBlock t;
            bar.Children.Add(PillBtn(Lang.S("Очистить журнал", "Clear log"), delegate { LogClear(); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Правила для программ", "Program rules"), delegate { SetTab(TabAutoPilot); ApSetMode(1); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Карантин", "Quarantine"), delegate { SetTab(TabAutoPilot); ApSetMode(2); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Откат", "Undo"), delegate { SetTab(TabCheck); CheckSetMode(4); }, out t));

            TextBlock fl = Small(10.5, cMid);
            fl.Text = Lang.S("Фильтр:", "Filter:");
            fl.VerticalAlignment = VerticalAlignment.Center;
            fl.Margin = new Thickness(10, 0, 6, 4);
            bar.Children.Add(fl);

            _lgFilter = MakeFilter(null);
            _lgFilter.TextChanged += delegate { if (_lg != null) { _lgText = _lgFilter.Text.Trim(); _lg.Refilter(); LogUpdateStatus(); } };
            bar.Children.Add(_lgFilter);

            string[] modes = { Lang.S("Всё", "All"), Lang.S("Тревоги", "Alerts"), Lang.S("Действия", "Actions") };
            foreach (string mn in modes) _lgModeTexts.Add(new TextBlock { Text = mn });     // названия — для строки состояния
            bar.Children.Add(DropPill(Lang.S("Показать", "Show"), modes, delegate { return _lgMode; }, delegate(int i) { LogSetMode(i); }, out _lgModeRefresh));
            Grid.SetRow(bar, 0);
            host.Children.Add(bar);

            _lgHost = new TableHost();
            _lg = _lgHost.Table;
            _lgHost.Margin = new Thickness(14, 2, 10, 0);
            _lg.Include = LogInclude;
            _lg.SelectionChanged += delegate { LogUpdateStatus(); };
            // подсказка поверх пустой таблицы: без неё пустой журнал выглядит как сбой
            _lgEmpty = Small(11, cMid);
            _lgEmpty.HorizontalAlignment = HorizontalAlignment.Center;
            _lgEmpty.VerticalAlignment = VerticalAlignment.Top;
            _lgEmpty.Margin = new Thickness(0, 70, 0, 0);
            _lgEmpty.TextAlignment = TextAlignment.Center;
            _lgEmpty.TextWrapping = TextWrapping.Wrap;
            _lgEmpty.MaxWidth = 520;
            _lgEmpty.IsHitTestVisible = false;
            _lgEmpty.Visibility = Visibility.Collapsed;
            var tableArea = new Grid();
            tableArea.Children.Add(_lgHost);
            tableArea.Children.Add(_lgEmpty);
            Grid.SetRow(tableArea, 1);
            host.Children.Add(tableArea);

            host.Children.Add(MakeStatusRow(2, out _lgStatus, out _lgHint));

            LogMarkModes();
            return host;
        }

        // ------------------------------------------------------------ столбцы

        static string LogTypeText(int type)
        {
            switch (type)
            {
                case 0: return Lang.S("Тревога", "Alert");
                case 1: return Lang.S("Тревога!", "Alert!");
                case 3: return Lang.S("Карантин", "Quarantine");
                case 4: return Lang.S("Правило", "Rule");
                default: return Lang.S("Действие", "Action");
            }
        }

        static string FmtTime(DateTime t)
        {
            if (t.Ticks == 0) return "—";
            return t.ToString(t.Date == DateTime.Today ? "HH:mm:ss" : "dd.MM HH:mm:ss", CultureInfo.CurrentCulture);
        }

        GridColumn[] LogColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Время", "Time"), Width = 140, Min = 60,
                    Text = delegate(object o) { return FmtTime(((LogRow)o).Time); },
                    Compare = delegate(object a, object b) { return ((LogRow)a).Time.CompareTo(((LogRow)b).Time); } },
                new GridColumn { Title = Lang.S("Вид", "Kind"), Width = 100, Min = 50,
                    Text = delegate(object o) { return LogTypeText(((LogRow)o).Type); },
                    Color = delegate(object o)
                    {
                        int ty = ((LogRow)o).Type;
                        return ty == 1 ? Theme.WarnColor : ty == 0 ? Theme.BattMidColor : ty == 3 || ty == 4 ? Theme.Accent : Theme.TextLabel;
                    } },
                new GridColumn { Title = Lang.S("Событие", "Event"), Width = 600, Min = 120, Flex = true,
                    Text = delegate(object o) { return ((LogRow)o).Text; },
                    Color = delegate(object o) { return Theme.TextHi; } }
            };
        }

        bool LogInclude(object o)
        {
            LogRow r = o as LogRow;
            if (r == null) return false;
            string f = _lgText ?? "";
            if (f.Length == 0) return true;
            return r.Text.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0 || LogTypeText(r.Type).IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        void LogMarkModes()
        {
            if (_lgModeRefresh != null) _lgModeRefresh();
        }

        void LogSetMode(int mode)
        {
            _lgMode = mode;
            LogMarkModes();
            LogRefresh(true);
        }

        // ------------------------------------------------------------ данные

        void LogActivate(bool on)
        {
            if (on)
            {
                if (_win == null || !_win.IsVisible) return;
                if (_lgTimer == null)
                {
                    _lgTimer = new DispatcherTimer();
                    _lgTimer.Interval = TimeSpan.FromSeconds(2);
                    _lgTimer.Tick += delegate { LogRefresh(false); };
                }
                if (!_lgTimer.IsEnabled) { _lgTimer.Start(); LogRefresh(true); }
            }
            else if (_lgTimer != null) _lgTimer.Stop();
        }

        void LogRefresh(bool force)
        {
            if (_lg == null || _win == null) return;
            if (!force && _lgAlertVer == AlertLog.Version && _lgActionVer == ActionLog.Version && _lgShownMode == _lgMode) { LogUpdateStatus(); return; }
            _lgAlertVer = AlertLog.Version;
            _lgActionVer = ActionLog.Version;

            if (_lgShownMode < 0) _lg.SetColumns(LogColumns(), 0, true);
            _lgShownMode = _lgMode;

            var items = new List<object>();
            _lg.KeyOf = delegate(object o) { LogRow r = (LogRow)o; return r.Time.Ticks + "|" + r.Type + "|" + r.Text; };
            if (_lgMode == 0 || _lgMode == 1)
                foreach (AlertEntry a in AlertLog.Recent(100))
                    items.Add(new LogRow { Time = a.Time, Type = a.Level >= 2 ? 1 : 0, Text = a.Text });
            if (_lgMode == 0 || _lgMode == 2)
                foreach (ActionEntry a in ActionLog.All())
                    if (a.Kind == 0 || a.Kind == 2 || _lgMode == 0) items.Add(new LogRow { Time = a.Time, Type = a.Kind == 1 ? 3 : a.Kind == 2 ? 4 : 2, Text = a.Text });
            _lg.SetItems(items);
            LogUpdateStatus();
        }

        void LogUpdateStatus()
        {
            if (_lg == null || _lgStatus == null) return;
            int all = _lg.AllCount, view = _lg.ViewCount;
            string s = Lang.S("Записей: ", "Entries: ") + all;
            if (view != all) s += Lang.S("  (показано ", "  (shown ") + view + ")";
            // режим и фильтр — на чипах и в поле фильтра; в строке не дублируем
            SetText(_lgStatus, s);
            if (view == 0)
            {
                string m;
                if (all > 0) m = Lang.S("Ничего не найдено — измените фильтр.", "Nothing found — change the filter.");
                else if (_lgMode == 1) m = Lang.S("Тревог пока не было.", "No alerts yet.");
                else if (_lgMode == 2) m = Lang.S("Действий пока не было. Здесь появятся завершённые процессы, остановленные службы и изменения автозагрузки, сделанные в этом окне.",
                                                  "No actions yet. Ended processes, stopped services and startup changes made in this window will appear here.");
                else m = Lang.S("Записей пока нет.", "No entries yet.");
                SetText(_lgEmpty, m);
                _lgEmpty.Visibility = Visibility.Visible;
            }
            else _lgEmpty.Visibility = Visibility.Collapsed;
            SetText(_lgHint, "");
        }

        void LogClear()
        {
            if (DarkDialog.Show(_win, Lang.S("Очистить журнал тревог и действий?", "Clear the alert and action log?"), LogCaption,
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            ActionLog.Clear();
            AlertLog.Clear();
            LogRefresh(true);
        }

        string LogCaption { get { return Lang.S("SysWidget — лог", "SysWidget — log"); } }
    }
}
