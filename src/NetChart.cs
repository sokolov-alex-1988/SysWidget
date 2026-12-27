// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace SysWidget
{
    /// <summary>Один ряд графика: имя, цвет «#RRGGBB», значения (новое справа; NaN — пропуск, на графике отмечается как потеря).</summary>
    public sealed class ChartLine
    {
        public string Name = "";
        public string Color = "#FFFFFF";
        public double[] Data = new double[0];
        public bool Area;               // залить область под линией
    }

    /// <summary>
    /// Лёгкий график для вкладки «Сеть»: несколько рядов на общей шкале с «красивым» верхом, подписи шкалы слева, окно по времени
    /// фиксировано (<see cref="Points"/> точек, новые справа). Пропуски (NaN) рисуются красными засечками у нижнего края —
    /// так на графике задержки видны потери пакетов.
    /// </summary>
    public sealed class NetChart : FrameworkElement
    {
        const double PadL = 70, PadR = 8, PadT = 8, PadB = 20;

        readonly List<ChartLine> _lines = new List<ChartLine>();
        Pen _grid;

        /// <summary>Подпись значения шкалы.</summary>
        public Func<double, string> Fmt = delegate(double v) { return v.ToString("0", CultureInfo.CurrentCulture); };

        /// <summary>Сколько точек помещается по ширине.</summary>
        public int Points = 120;

        /// <summary>Наименьший верх шкалы (чтобы тишина не растягивалась на весь график).</summary>
        public double MinTop = 1;

        public string XLeft = "", XRight = "";
        public string EmptyText = "";

        public NetChart()
        {
            MinHeight = 110;
            ClipToBounds = true;
            _grid = new Pen(Theme.B(Theme.StrokeSoft), 1);
            _grid.Freeze();
        }

        public void Set(List<ChartLine> lines)
        {
            _lines.Clear();
            _lines.AddRange(lines);
            InvalidateVisual();
        }

        static double NiceTop(double v)
        {
            if (v <= 0) return 1;
            double p = Math.Pow(10, Math.Floor(Math.Log10(v)));
            double f = v / p;
            double n = f <= 1 ? 1 : f <= 2 ? 2 : f <= 2.5 ? 2.5 : f <= 5 ? 5 : 10;
            return n * p;
        }

        FormattedText Txt(string s, Brush b, double maxW)
        {
            var ft = new FormattedText(s ?? "", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily(Theme.FontUi), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                Theme.Fs(9), b, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            ft.MaxTextWidth = Math.Max(1, maxW);
            ft.MaxTextHeight = 20;
            ft.Trimming = TextTrimming.CharacterEllipsis;
            return ft;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < PadL + PadR + 20 || h < PadT + PadB + 20) return;
            double x0 = PadL, x1 = w - PadR, y0 = PadT, y1 = h - PadB;
            int pts = Math.Max(2, Points);
            double step = (x1 - x0) / (pts - 1);
            Brush dim = Theme.B(Theme.TextMid);

            // верх шкалы по видимым данным
            double max = 0;
            bool any = false;
            foreach (ChartLine l in _lines)
            {
                int n = l.Data.Length;
                for (int i = Math.Max(0, n - pts); i < n; i++)
                {
                    double v = l.Data[i];
                    if (double.IsNaN(v)) continue;
                    any = true;
                    if (v > max) max = v;
                }
            }
            double top = Math.Max(MinTop, NiceTop(max * 1.1));

            // сетка и подписи шкалы
            for (int g = 0; g <= 2; g++)
            {
                double y = y1 - (y1 - y0) * g / 2.0;
                dc.DrawLine(_grid, new Point(x0, y), new Point(x1, y));
                FormattedText lab = Txt(Fmt(top * g / 2.0), dim, PadL - 8);
                lab.TextAlignment = TextAlignment.Right;
                dc.DrawText(lab, new Point(0, Math.Min(y1 - lab.Height, Math.Max(0, y - lab.Height / 2))));
            }
            if (XLeft.Length > 0) dc.DrawText(Txt(XLeft, dim, (x1 - x0) / 2), new Point(x0, y1 + 3));
            if (XRight.Length > 0)
            {
                FormattedText r = Txt(XRight, dim, (x1 - x0) / 2);
                r.TextAlignment = TextAlignment.Right;
                dc.DrawText(r, new Point(x1 - (x1 - x0) / 2, y1 + 3));
            }

            bool hasPoints = false;
            foreach (ChartLine l in _lines) if (l.Data.Length > 0) hasPoints = true;
            if (!hasPoints || !any && !HasLost())
            {
                if (EmptyText.Length > 0)
                {
                    FormattedText e = Txt(EmptyText, dim, x1 - x0);
                    e.TextAlignment = TextAlignment.Center;
                    dc.DrawText(e, new Point(x0, (y0 + y1) / 2 - e.Height / 2));
                }
                if (!hasPoints) return;
            }

            Brush warn = Theme.B(Theme.WarnColor);
            int lineNo = 0;
            foreach (ChartLine l in _lines)
            {
                int n = l.Data.Length;
                int from = Math.Max(0, n - pts);
                int m = n - from;
                var pen = new Pen(Theme.B(l.Color), 1.6);
                pen.LineJoin = PenLineJoin.Round;
                pen.Freeze();
                Brush fill = l.Area ? Theme.B(Theme.Fade(l.Color, 0x30)) : null;

                var geo = new StreamGeometry();
                var area = l.Area ? new StreamGeometry() : null;
                using (StreamGeometryContext sc = geo.Open())
                using (StreamGeometryContext ac = area == null ? null : area.Open())
                {
                    bool open = false;
                    double lastX = 0;
                    for (int j = 0; j < m; j++)
                    {
                        double v = l.Data[from + j];
                        double x = x1 - (m - 1 - j) * step;
                        if (double.IsNaN(v))
                        {
                            if (open) { if (ac != null) { ac.LineTo(new Point(lastX, y1), false, false); } open = false; }
                            // потеря: красная засечка у нижнего края (ряды чуть смещены по высоте, чтобы не сливались)
                            dc.DrawRectangle(warn, null, new Rect(x - 1, y1 - 9 - lineNo * 3, 2, 9));
                            continue;
                        }
                        double y = y1 - Math.Min(1, Math.Max(0, v / top)) * (y1 - y0);
                        if (!open)
                        {
                            sc.BeginFigure(new Point(x, y), false, false);
                            if (ac != null) { ac.BeginFigure(new Point(x, y1), true, true); ac.LineTo(new Point(x, y), false, false); }
                            open = true;
                        }
                        else
                        {
                            sc.LineTo(new Point(x, y), true, true);
                            if (ac != null) ac.LineTo(new Point(x, y), false, false);
                        }
                        lastX = x;
                    }
                    if (open && ac != null) ac.LineTo(new Point(lastX, y1), false, false);
                }
                geo.Freeze();
                if (area != null) { area.Freeze(); dc.DrawGeometry(fill, null, area); }
                dc.DrawGeometry(null, pen, geo);
                lineNo++;
            }
        }

        bool HasLost()
        {
            foreach (ChartLine l in _lines)
                foreach (double v in l.Data) if (double.IsNaN(v)) return true;
            return false;
        }
    }
}
