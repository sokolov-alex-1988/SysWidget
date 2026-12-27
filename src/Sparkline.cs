// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Windows;
using System.Windows.Media;

namespace SysWidget
{
    /// <summary>
    /// Мини-график: линия с лёгкой заливкой. Окно по времени фиксированное, поэтому пока данных
    /// мало, график растёт справа налево, а не растягивается на всю ширину. Пустые значения (NaN)
    /// рвут линию. Для длинных периодов можно добавить тонкую линию пиков.
    /// </summary>
    public sealed class Sparkline : FrameworkElement
    {
        public const int Window = 120;      // точек на графике (секунд)

        readonly Brush _fill;
        readonly Pen _line;
        readonly Pen _base;
        readonly Pen _grid;
        double[] _v = new double[0];
        double _max = 100;

        /// <summary>Сколько точек (секунд) помещается по ширине; для 15-минутного графика — 900.</summary>
        public int Points = Window;

        /// <summary>Пунктирная линия на середине высоты (для графиков в процентах).</summary>
        public bool MidGrid;

        public Sparkline(string color)
        {
            Width = 176;
            Height = 26;
            HorizontalAlignment = HorizontalAlignment.Left;
            IsHitTestVisible = false;

            _fill = Theme.B(Theme.Fade(color, 0x33));
            _line = new Pen(Theme.B(color), 1.3);
            _line.LineJoin = PenLineJoin.Round;
            _line.Freeze();
            _base = new Pen(Theme.B(Theme.StrokeSoft), 1);
            _base.Freeze();
            _grid = new Pen(Theme.B(Theme.StrokeSoft), 1);
            _grid.DashStyle = DashStyles.Dot;
            _grid.Freeze();
        }

        public void Set(double[] values, double max)
        {
            _v = values;
            _max = max > 0 ? max : 1;
            InvalidateVisual();
        }

        double Y(double v, double top, double bottom)
        {
            double f = Math.Min(1.0, Math.Max(0.0, v / _max));
            return bottom - f * (bottom - top);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            double top = 2, bottom = h - 1.5;
            if (MidGrid) dc.DrawLine(_grid, new Point(0, (top + bottom) / 2), new Point(w, (top + bottom) / 2));
            dc.DrawLine(_base, new Point(0, h - 0.5), new Point(w, h - 0.5));
            int n = _v.Length;
            if (n < 2) return;

            double step = w / (Math.Max(2, Points) - 1);
            double x0 = w - (n - 1) * step;

            var line = new StreamGeometry();
            var area = new StreamGeometry();
            using (StreamGeometryContext c = line.Open())
            using (StreamGeometryContext a = area.Open())
            {
                bool open = false;
                double lastX = 0;
                for (int i = 0; i < n; i++)
                {
                    if (double.IsNaN(_v[i]))
                    {
                        if (open) { a.LineTo(new Point(lastX, bottom), false, false); open = false; }
                        continue;
                    }
                    var p = new Point(x0 + i * step, Y(_v[i], top, bottom));
                    if (!open)
                    {
                        c.BeginFigure(p, false, false);
                        a.BeginFigure(new Point(p.X, bottom), true, true);
                        a.LineTo(p, false, false);
                        open = true;
                    }
                    else
                    {
                        c.LineTo(p, true, true);
                        a.LineTo(p, false, false);
                    }
                    lastX = p.X;
                }
                if (open) a.LineTo(new Point(lastX, bottom), false, false);
            }
            line.Freeze();
            area.Freeze();

            dc.DrawGeometry(_fill, null, area);
            dc.DrawGeometry(null, _line, line);

        }
    }
}
