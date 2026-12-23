// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SysWidget
{
    /// <summary>
    /// Шапка окна мониторинга: периоды графика по центру, часы и колокольчик оповещений справа
    /// (здесь); под ней — всё сразу, без выбора действий (DashboardBody.cs). Оформление берётся
    /// из Theme, поэтому окно выглядит так же, как карточка и настройки.
    /// </summary>
    public sealed partial class Dashboard
    {
        DispatcherTimer _clockTimer;
        TextBlock _clock, _date, _bellText;
        Border _bell;

        // ------------------------------------------------------------ шапка

        FrameworkElement BuildHeaderDl()
        {
            var grid = new Grid();
            grid.Background = Brushes.Transparent;      // чтобы принимать мышь по всей полосе
            grid.Margin = new Thickness(18, 12, 14, 10);
            // вкладки слева, справа периоды графика, колокольчик и часы; посередине свободное место (за него тащат окно)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _head = grid;

            // вкладки «Мониторинг» / «Процессы» — слева
            FrameworkElement tabsStrip = BuildTabs();
            Grid.SetColumn(tabsStrip, 0);
            grid.Children.Add(tabsStrip);

            // период графика — выпадающий фильтр справа, рядом с колокольчиком
            var chips = new StackPanel();
            chips.Orientation = Orientation.Horizontal;
            chips.VerticalAlignment = VerticalAlignment.Center;
            chips.Margin = new Thickness(0, 0, 14, 0);
            _chipsBox = chips;
            Border perDrop = DropPill(Lang.S("Период", "Period"), PeriodNames(),
                delegate { return _period; }, delegate(int i) { SetPeriod(i); }, out _periodRefresh);
            perDrop.ToolTip = Theme.Tip(Lang.S("Период графика и статистики «ср · макс»: 1 мин, 10 мин, 1 ч, 24 ч",
                                               "Chart period and “avg · max” statistics: 1 min, 10 min, 1 h, 24 h"));
            chips.Children.Add(perDrop);

            // справа: периоды графика, колокольчик, время и дата; кнопки окна — в верхней полосе меню
            var right = new StackPanel();
            right.Orientation = Orientation.Horizontal;
            right.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(right, 2);
            right.Children.Add(chips);

            if (AdminMode.IsElevated)
            {
                // программа работает с правами администратора — это видно сразу
                TextBlock adm = Small(9.5, Theme.WarnColor);
                adm.Text = Lang.S("АДМИН", "ADMIN");
                adm.FontWeight = FontWeights.Bold;
                adm.VerticalAlignment = VerticalAlignment.Center;
                adm.Margin = new Thickness(0, 0, 8, 0);
                adm.ToolTip = Theme.Tip(Lang.S("SysWidget работает с правами администратора", "SysWidget is running as administrator"));
                right.Children.Add(adm);
            }
            right.Children.Add(MakeBell());

            var clockBox = new StackPanel();
            clockBox.Margin = new Thickness(12, 0, 0, 0);
            clockBox.VerticalAlignment = VerticalAlignment.Center;
            _clock = Small(15, cHi);
            _clock.FontFamily = new FontFamily(Theme.FontNum);
            _clock.FontWeight = FontWeights.SemiBold;
            _clock.HorizontalAlignment = HorizontalAlignment.Right;
            Typography.SetNumeralAlignment(_clock, FontNumeralAlignment.Tabular);
            _date = Small(9, cMid);
            _date.HorizontalAlignment = HorizontalAlignment.Right;
            clockBox.Children.Add(_clock);
            clockBox.Children.Add(_date);
            right.Children.Add(clockBox);

            grid.Children.Add(right);

            StartClock();

            return grid;      // окно без рамки тащат за строку меню (BuildMenuBar), а не за вкладки
        }

        void StartClock()
        {
            StopClock();
            _clockTimer = new DispatcherTimer();
            _clockTimer.Interval = TimeSpan.FromSeconds(1);
            _clockTimer.Tick += delegate { UpdateClock(); };
            UpdateClock();
            _clockTimer.Start();
        }

        void StopClock()
        {
            if (_clockTimer != null) { _clockTimer.Stop(); _clockTimer = null; }
        }

        void UpdateClock()
        {
            if (_clock == null) return;
            DateTime now = DateTime.Now;
            SetText(_clock, now.ToString("HH:mm:ss", CultureInfo.CurrentCulture));
            SetText(_date, now.ToString("d MMMM, dddd", CultureInfo.CurrentCulture));
        }

        /// <summary>Колокольчик: включает и выключает оповещения (тот же переключатель, что в меню трея).</summary>
        Border MakeBell()
        {
            _bellText = new TextBlock();
            _bellText.FontFamily = new FontFamily("Segoe UI Emoji, Segoe UI Symbol");
            _bellText.FontSize = Theme.Fs(12.5);
            _bellText.VerticalAlignment = VerticalAlignment.Center;

            _bell = new Border();
            _bell.CornerRadius = new CornerRadius(Theme.RadiusPill);
            _bell.Padding = new Thickness(8, 3, 8, 3);
            _bell.Background = Brushes.Transparent;
            _bell.Cursor = Cursors.Hand;
            _bell.VerticalAlignment = VerticalAlignment.Center;
            _bell.Child = _bellText;
            _bell.MouseEnter += delegate { _bell.Background = Theme.B(Theme.BtnHover); };
            _bell.MouseLeave += delegate { _bell.Background = Brushes.Transparent; };
            _bell.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _w.AlertsEnabled = !_w.AlertsEnabled;
                UpdateBell();
            };
            UpdateBell();
            return _bell;
        }

        void UpdateBell()
        {
            if (_bellText == null) return;
            bool on = _w.AlertsEnabled;
            string text = on ? "\U0001F514" : "\U0001F515";
            if (_bellText.Text != text)
            {
                _bellText.Text = text;
                _bellText.Foreground = Theme.B(on ? cAccent : cMid);
                _bell.ToolTip = Theme.Tip(on
                    ? Lang.S("Оповещения включены — нажмите, чтобы выключить", "Alerts are on — click to turn off")
                    : Lang.S("Оповещения выключены — нажмите, чтобы включить", "Alerts are off — click to turn on"));
            }
        }

    }
}
