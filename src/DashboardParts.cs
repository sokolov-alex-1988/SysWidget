// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SysWidget
{
    /// <summary>
    /// Общие части вкладок окна мониторинга: поле фильтра, панель сведений под таблицей и нижняя строка с итогом.
    /// Раньше каждая вкладка («Службы», «Автозагрузка», «Сеть», «Драйверы», «Планировщик», «Лог», «Процессы») строила их своим
    /// почти одинаковым кодом.
    /// </summary>
    public sealed partial class Dashboard
    {
        /// <summary>Поле фильтра в общем стиле. Подпись при наведении — tooltip (может быть null); TextChanged подключает вкладка.</summary>
        TextBox MakeFilter(string tooltip)
        {
            var tb = new TextBox();
            tb.Width = 190;
            tb.Margin = new Thickness(0, 0, 8, 4);
            tb.Padding = new Thickness(5, 2, 5, 2);
            tb.FontFamily = new FontFamily(Theme.FontUi);
            tb.FontSize = Theme.Fs(10.5);
            tb.Background = Theme.B(cCard);
            tb.Foreground = Theme.B(cHi);
            tb.CaretBrush = Theme.B(cHi);
            tb.BorderBrush = Theme.B(cEdge);
            tb.BorderThickness = new Thickness(1);
            tb.VerticalContentAlignment = VerticalAlignment.Center;
            if (tooltip != null) tb.ToolTip = Theme.Tip(tooltip);
            return tb;
        }

        /// <summary>Панель сведений о выбранной строке: рамка с двумя колонками текста. Возвращает рамку, колонки — в left и right.</summary>
        Border MakeDetails(int row, out TextBlock left, out TextBlock right)
        {
            var det = new Border();
            det.Margin = new Thickness(14, 6, 14, 0);
            det.Padding = new Thickness(10, 6, 10, 6);
            det.Background = Theme.B(cCard);
            det.BorderBrush = Theme.B(cEdge);
            det.BorderThickness = new Thickness(1);
            det.CornerRadius = new CornerRadius(Theme.RadiusPill);
            var dg = new Grid();
            dg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            dg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            left = Small(10, cHi);
            left.TextWrapping = TextWrapping.Wrap;
            left.Margin = new Thickness(0, 0, 14, 0);
            left.LineHeight = Theme.Fs(10) * 1.4;
            left.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            right = Small(10, cHi);
            right.TextWrapping = TextWrapping.Wrap;
            right.LineHeight = Theme.Fs(10) * 1.4;
            right.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            Grid.SetColumn(left, 0);
            Grid.SetColumn(right, 1);
            dg.Children.Add(left);
            dg.Children.Add(right);
            det.Child = dg;
            Grid.SetRow(det, row);
            return det;
        }

        /// <summary>Нижняя строка вкладки: слева итог («Служб: 299 …»), справа подсказка.</summary>
        Grid MakeStatusRow(int row, out TextBlock status, out TextBlock hint)
        {
            var g = new Grid();
            g.Margin = new Thickness(14, 4, 14, 8);
            // обе колонки делят ширину окна: длинная подсказка переносится, а не обрезается у края
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.35, GridUnitType.Star) });
            status = Small(10, cLabel);
            status.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(status, 0);
            g.Children.Add(status);
            hint = Small(10, cMid);
            hint.Margin = new Thickness(12, 0, 0, 0);
            hint.TextWrapping = TextWrapping.Wrap;
            hint.TextAlignment = TextAlignment.Right;
            Grid.SetColumn(hint, 1);
            g.Children.Add(hint);
            Grid.SetRow(g, row);
            return g;
        }
    }
}
