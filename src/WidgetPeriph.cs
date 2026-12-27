// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WpfPath = System.Windows.Shapes.Path;

namespace SysWidget
{
    /// <summary>Карточка виджета — часть: строки периферии и блоки значений.</summary>
    public partial class Widget
    {
        // ------------------------------------------------------------ периферия

        /// <summary>
        /// Новый список подключённых устройств с фонового обхода. Вызывать на
        /// UI-потоке. Строки пересобираются, только когда меняется состав
        /// устройств; смена заряда обновляет текст на месте — иначе карточка
        /// раз в минуту перекладывалась бы и дёргалась.
        /// </summary>
        public void SetPeripherals(List<Peripheral> list)
        {
            if (list == null) list = new List<Peripheral>();
            _alerts.UpdatePeripherals(list);
            PeriphLog.Observe(list);

            string sig = "", dev = "";
            foreach (Peripheral p in list)
            {
                sig += p.Key + "|" + p.Kind + "|" + p.HasKeyboard + "|" + p.Name
                     + "|" + p.Manufacturer + "|" + p.Link + "|" + p.Battery + ";";
                dev += p.Key + "|" + p.Kind + "|" + p.HasKeyboard + "|" + p.Name
                     + "|" + p.Link + ";";
            }
            if (sig == _periphSig) return;
            _periphSig = sig;

            _periph.Clear();
            _periph.AddRange(list);

            if (dev != _periphDevSig)
            {
                _periphDevSig = dev;
                BuildPeriphGroups();
                ApplyLayout();
            }
            else
            {
                UpdatePeriphValues();
            }
        }

        void BuildPeriphGroups()
        {
            _periphGroups.Clear();
            _periphVals.Clear();
            _periphTips.Clear();
            _periphTipTexts.Clear();

            for (int i = 0; i < _periph.Count; i++)
            {
                TextBlock value, tipText;
                ToolTip tip;
                Border g = MakePeriphGroup(_periph[i], out value, out tip, out tipText);
                _periphGroups.Add(g);
                _periphVals.Add(value);
                _periphTips.Add(tip);
                _periphTipTexts.Add(tipText);
            }

            for (int i = 0; i < _periphGroups.Count; i++)
            {
                HookGroup(_periphGroups[i]);
                // у периферии нет отдельного пункта в настройках — скрывается
                // вся строка периферии, как чипом «Периф.»
                HookRowMenu(_periphGroups[i], delegate { HideRow(CardRow.Periph); });
            }
            UpdatePeriphValues();
        }

        /// <summary>
        /// Строка устройства — та же рамка, что у метрик, но без модели: только
        /// значок типа (мышь, клавиатура, наушники, колонка) и заряд. Модель,
        /// способ подключения и производитель — в подсказке при наведении.
        /// </summary>
        Border MakePeriphGroup(Peripheral p, out TextBlock value,
            out ToolTip tip, out TextBlock tipText)
        {
            var g = new Border();
            g.CornerRadius = new CornerRadius(Theme.GroupRadius);
            g.Background = Brushes.Transparent;
            g.BorderBrush = Theme.B(Theme.GroupStroke);
            g.BorderThickness = new Thickness(1);
            g.Padding = new Thickness(Theme.GroupPadX, Theme.GroupPadY, Theme.GroupPadX, Theme.GroupPadY);

            var row = new StackPanel();
            row.Orientation = Orientation.Horizontal;

            FrameworkElement icon = KindIcon(p.Kind);
            icon.VerticalAlignment = VerticalAlignment.Center;
            icon.Margin = new Thickness(0, 0, Theme.IconGap, 0);
            row.Children.Add(icon);

            // общий USB-приёмник 2,4 ГГц: за ним и мышь, и клавиатура —
            // показываем оба значка, иначе клавиатура «терялась»
            if (p.HasKeyboard && p.Kind == PeriphKind.Mouse)
            {
                FrameworkElement kbd = KindIcon(PeriphKind.Keyboard);
                kbd.VerticalAlignment = VerticalAlignment.Center;
                kbd.Margin = new Thickness(0, 0, Theme.IconGap, 0);
                row.Children.Add(kbd);
            }

            value = new TextBlock();
            value.FontFamily = new FontFamily(Theme.FontNum);
            value.FontSize = Theme.FsValue;
            value.FontWeight = FontWeights.SemiBold;
            Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
            value.Foreground = Theme.B(Theme.TextHi);
            value.Width = ValueWidth;
            value.TextAlignment = TextAlignment.Right;
            value.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(value);

            g.Child = row;

            // подсказки при наведении нет: всё — в плашке по клику (ProcessPanel, Kind.Periph);
            // tip и tipText остаются для совместимости с UpdatePeriphValues
            tip = MakeTip(g, PillAlign.Left);
            Border pill = MakePill(out tipText);
            tip.Content = pill;

            return g;
        }

        /// <summary>Заряд, «USB» или «BT» в колонке значения; цвета — как у метрик.</summary>
        void UpdatePeriphValues()
        {
            for (int i = 0; i < _periph.Count && i < _periphVals.Count; i++)
            {
                Peripheral p = _periph[i];
                TextBlock v = _periphVals[i];
                string text;
                string color;
                if (p.Battery >= 0)
                {
                    text = p.Battery.ToString(Inv) + "%";
                    // 100–50 % — зелёный, 49–20 % — оранжевый, 19–0 % — красный
                    color = p.Battery >= 50 ? Theme.RamColor
                          : p.Battery >= 20 ? Theme.BattMidColor : Theme.WarnColor;
                }
                else
                {
                    text = p.LinkShort;
                    color = Theme.TextMid;
                }
                if (v.Text != text) v.Text = text;
                v.Foreground = Theme.B(color);

                if (i < _periphTipTexts.Count) _periphTipTexts[i].Text = PeriphTipText(p);
            }
        }

        static string PeriphTipText(Peripheral p)
        {
            string t = p.Name;
            if (!string.Equals(p.Name, p.KindName, StringComparison.OrdinalIgnoreCase))
                t = p.KindName + " · " + p.Name;

            if (p.Manufacturer.Length > 0
                && !string.Equals(p.Manufacturer, p.Name, StringComparison.OrdinalIgnoreCase))
                t += "\n" + p.Manufacturer;

            t += "\n" + p.LinkFull;
            if (p.Battery >= 0)
                t += " · " + p.Battery.ToString(Inv) + "%";
            else if (p.Link != PeriphLink.Usb)
                t += " · " + Lang.S("заряд неизвестен", "battery unknown");
            return t;
        }

        /// <summary>
        /// Значок типа устройства рисуем сами: в системных шрифтах нет
        /// монохромных мыши/клавиатуры/наушников, а эмодзи выбиваются из темы.
        /// </summary>
        static FrameworkElement KindIcon(PeriphKind kind)
        {
            var canvas = new Canvas();
            canvas.Width = 14;
            canvas.Height = 14;

            Brush stroke = Theme.B(Theme.TextLabel);
            const double w = 1.1;

            if (kind == PeriphKind.Mouse)
            {
                canvas.Children.Add(Stroke(
                    "M1,4 A3,3 0 0 1 4,1 H6 A3,3 0 0 1 9,4 V9 A4,4 0 0 1 1,9 Z", stroke, w));
                canvas.Children.Add(Stroke("M5,1.5 V4.5", stroke, w));
            }
            else if (kind == PeriphKind.Keyboard)
            {
                canvas.Children.Add(Stroke(
                    "M2,4.5 H12 A1.5,1.5 0 0 1 13.5,6 V9 A1.5,1.5 0 0 1 12,10.5 " +
                    "H2 A1.5,1.5 0 0 1 0.5,9 V6 A1.5,1.5 0 0 1 2,4.5 Z", stroke, w));
                canvas.Children.Add(Stroke(
                    "M2.5,7 H4 M5,7 H6.5 M7.5,7 H9 M10,7 H11.5 M3.5,9 H10.5", stroke, 0.9));
            }
            else if (kind == PeriphKind.Speaker)
            {
                var body = new WpfPath();
                body.Data = Geometry.Parse("M1,5 H4 L7.5,1.5 V12.5 L4,9 H1 Z");
                body.Fill = stroke;
                canvas.Children.Add(body);
                canvas.Children.Add(Stroke("M9.5,4.5 A3.5,3.5 0 0 1 9.5,9.5", stroke, w));
            }
            else
            {
                // наушники (в том числе для «просто аудио»)
                canvas.Children.Add(Stroke("M1.5,9 V7 A5,5 0 0 1 11.5,7 V9", stroke, w));
                canvas.Children.Add(Stroke("M1,8.5 H3 V12 H1 Z M10,8.5 H12 V12 H10 Z", stroke, w));
            }
            return canvas;
        }

        static WpfPath Stroke(string data, Brush brush, double thickness)
        {
            var p = new WpfPath();
            p.Data = Geometry.Parse(data);
            p.Stroke = brush;
            p.StrokeThickness = thickness;
            p.StrokeStartLineCap = PenLineCap.Round;
            p.StrokeEndLineCap = PenLineCap.Round;
            p.StrokeLineJoin = PenLineJoin.Round;
            p.Fill = Brushes.Transparent;
            return p;
        }

        /// <summary>Пересобрать массивы анимации под текущее число дисков.</summary>
        void BuildValBlocks()
        {
            if (_animTimer != null) _animTimer.Stop();

            int n = 4 + _diskVals.Count;
            var blocks = new TextBlock[n];
            blocks[0] = _valRam;
            blocks[1] = _valCpu;
            for (int i = 0; i < _diskVals.Count; i++) blocks[2 + i] = _diskVals[i];
            blocks[n - 2] = _valGpu;
            blocks[n - 1] = _valNet;

            _valBlocks = blocks;

            // шкалы идут теми же слотами, что и значения
            var bars = new Border[n];
            bars[0] = _barRam;
            bars[1] = _barCpu;
            for (int i = 0; i < _diskBars.Count && 2 + i < n; i++) bars[2 + i] = _diskBars[i];
            bars[n - 2] = _barGpu;
            bars[n - 1] = _barNet;
            _barBlocks = bars;

            var vbrushes = new Brush[n];
            for (int i = 0; i < n; i++) vbrushes[i] = _brNormal;
            _valBrushes = vbrushes;

            // рамки строк — те же слоты, что у значений и шкал: по ним красим
            // рамку при превышении порога и при наведении
            var grps = new Border[n];
            grps[0] = _grpRam;
            grps[1] = _grpCpu;
            for (int i = 0; i < _diskGroups.Count && 2 + i < n; i++) grps[2 + i] = _diskGroups[i];
            grps[n - 2] = _grpGpu;
            grps[n - 1] = _grpNet;
            _valGroups = grps;
            var thr = new Brush[n];
            for (int i = 0; i < n; i++)
                if (grps[i] != null && !grps[i].IsMouseOver) grps[i].BorderBrush = _brGroupStroke;
            _groupThreshold = thr;

            _animTarget = new double[n];
            _animShown = new double[n];
            _animOn = new bool[n];
            _lastPct = new int[n];
            for (int i = 0; i < n; i++) { _animShown[i] = -1; _lastPct[i] = int.MinValue; }
        }

        string CardHint()
        {
            return Lang.S("Правый клик — меню",
                          "Right-click — menu");
        }
    }
}
