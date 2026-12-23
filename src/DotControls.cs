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
    /// <summary>
    /// Шкала в консольном стиле: ряд отдельных ячеек, залитая часть — значение.
    /// Размер ячейки и зазор фиксированные, поэтому длина шкалы читается «на глаз».
    /// </summary>
    public sealed class MeterBar : FrameworkElement
    {
        double _value;
        string _color = Theme.Accent;

        /// <summary>«чем больше, тем лучше» (свободно, доступно): цвет задаёт владелец шкалы через Dashboard.BarTone.</summary>
        public bool Invert;

        public MeterBar()
        {
            Height = 8;
            IsHitTestVisible = false;
            VerticalAlignment = VerticalAlignment.Center;
            HorizontalAlignment = HorizontalAlignment.Stretch;
        }

        /// <summary>Доля заполнения 0…1 и цвет заливки.</summary>
        public void Set(double value, string color)
        {
            value = Math.Max(0.0, Math.Min(1.0, value));
            color = color ?? Theme.Accent;
            if (Math.Abs(_value - value) < 0.002 && _color == color) return;
            _value = value;
            _color = color;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 6 || h < 2) return;
            if (Theme.ConsoleStyle)
            {
                // тема «Консоль»: шкала из квадратов, заполнение — одним из трёх цветов
                // (зелёный/жёлтый/красный), который выбирает владелец шкалы по её заполнению;
                // незаполненные ячейки — тусклые
                const double cw = 6, gp = 2;
                int n = Math.Max(1, (int)Math.Floor((w + gp) / (cw + gp)));
                double used = n * cw + (n - 1) * gp;
                double x0 = 0;      // шкала начинается от левого края
                double ch = Math.Min(h, 6.5);
                double y0 = (h - ch) / 2;
                int fill = (int)Math.Round(n * _value);
                if (_value > 0.001 && fill == 0) fill = 1;
                Brush onB = Theme.B(_color), offB = Theme.B(Theme.StrokeSoft);
                for (int i = 0; i < n; i++)
                    dc.DrawRectangle(i < fill ? onB : offB, null, new Rect(x0 + i * (cw + gp), y0, cw, ch));
                return;
            }
            const double cellW = 5, gap = 1;
            int nc = Math.Max(1, (int)Math.Floor((w + gap) / (cellW + gap)));
            double usedW2 = nc * cellW + (nc - 1) * gap;
            double x02 = Math.Max(0, (w - usedW2) / 2);
            double bh = Math.Min(h, 7);
            double y2 = (h - bh) / 2;
            int fill2 = (int)Math.Round(nc * _value);
            if (_value > 0.001 && fill2 == 0) fill2 = 1;
            Brush on = Theme.B(_color), off = Theme.B(Theme.StrokeSoft);
            for (int i = 0; i < nc; i++)
                dc.DrawRectangle(i < fill2 ? on : off, null, new Rect(x02 + i * (cellW + gap), y2, cellW, bh));
        }
    }

    /// <summary>
    /// точечный график одной метрики: сплошные вертикальные столбики во всю ширину панели,
    /// авто-шкала слева (максимум за период / половина / 0) и подписи времени снизу.
    /// Под курсором — вертикальная линия и плашка со временем и значением.
    /// </summary>
    public sealed class DotGraph : MultiChart
    {
        static readonly IFormatProvider Inv = CultureInfo.InvariantCulture;

        /// <summary>Шкала в МБ/с (сеть); false — проценты.</summary>
        public bool Net;

        public DotGraph()
        {
            Height = double.NaN;
            MinHeight = 0;
            VerticalAlignment = VerticalAlignment.Stretch;
        }

        Typeface Tf { get { return new Typeface(new FontFamily(Theme.FontUi), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal); } }

        FormattedText Mono(string s, double size, string color)
        {
            return new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Tf, Theme.Fs(size), Theme.B(color),
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }

        static double NiceScale(double v, double min)
        {
            if (v < min) v = min;
            double pow = Math.Pow(10, Math.Floor(Math.Log10(v)));
            double f = v / pow;
            double nf = f <= 1 ? 1 : f <= 2 ? 2 : f <= 2.5 ? 2.5 : f <= 5 ? 5 : 10;
            return nf * pow;
        }

        string FmtScale(double v)
        {
            if (Net)
            {
                if (v >= 10) return v.ToString("0", Inv);
                if (v >= 1) return v.ToString("0.#", Inv);
                return v.ToString("0.00", Inv);
            }
            return v.ToString("0.#", Inv);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
            if (_v.Count == 0 || w < 80 || h < 40) return;
            if (Theme.ConsoleStyle) { RenderDots(dc, w, h); return; }
            double[] v = _v[0];
            int n = v.Length;
            string color = _colors.Count > 0 ? _colors[0] : Theme.TextHi;

            const double Pad = 4;
            double xLabH = XLabels.Length > 0 ? Mono("░", 9, Theme.TextMid).Height + 3 : 2;

            double mx = 0;
            for (int i = 0; i < n; i++) if (!double.IsNaN(v[i]) && v[i] > mx) mx = v[i];
            double scale = Net
                ? NiceScale(mx * 1.15, 0.1)
                : Math.Min(100.0, Math.Max(5.0, Math.Ceiling(mx * 1.05 / 5.0) * 5.0));

            FormattedText tTop = Mono(FmtScale(scale), 9, Theme.TextMid);
            FormattedText tMid = Mono(FmtScale(scale / 2.0), 9, Theme.TextMid);
            FormattedText t0 = Mono("0", 9, Theme.TextMid);
            double labelW = Math.Max(tTop.Width, Math.Max(tMid.Width, t0.Width));

            double x0 = Pad + labelW + 5;
            double graphW = Math.Max(20, w - Pad - x0);
            double top = Pad + 1;
            double bottom = Math.Max(top + 10, h - Pad - xLabH);
            double graphH = bottom - top;

            // шкала слева: максимум за период, половина, 0
            dc.DrawText(tTop, new Point(x0 - 5 - tTop.Width, top));
            dc.DrawText(tMid, new Point(x0 - 5 - tMid.Width, top + graphH / 2 - tMid.Height / 2));
            dc.DrawText(t0, new Point(x0 - 5 - t0.Width, bottom - t0.Height));

            // столбики: почти вплотную друг к другу, во всю ширину (у темы «Консоль» — RenderDots)
            int pts = Math.Max(2, Points);
            int cols = Math.Max(8, Math.Min(pts, (int)(graphW / 4.0)));
            double pitch = graphW / cols;
            double gap = 1.0;
            double barW = Math.Max(1.0, pitch - gap);
            {
                Brush br = Theme.B(color);
                for (int c = 0; c < cols; c++)
                {
                    int pa = (int)Math.Floor(c * (double)pts / cols);
                    int pb = Math.Max(pa + 1, (int)Math.Floor((c + 1) * (double)pts / cols));
                    double best = double.NaN;
                    for (int p = pa; p < pb; p++)
                    {
                        int idx = p - (pts - n);
                        if (idx < 0 || idx >= n || double.IsNaN(v[idx])) continue;
                        if (double.IsNaN(best) || v[idx] > best) best = v[idx];
                    }
                    if (double.IsNaN(best)) continue;
                    double f = Math.Min(1.0, Math.Max(0.0, best / scale));
                    double bh = Math.Max(1.0, Math.Round(f * graphH));
                    dc.DrawRectangle(br, null, new Rect(x0 + c * pitch + gap / 2, bottom - bh, barW, bh));
                }
            }

            // подписи времени под графиком
            int nl = XLabels.Length;
            for (int i = 0; i < nl; i++)
            {
                FormattedText t = Mono(XLabels[i], 9, Theme.TextMid);
                double x;
                if (nl == 1) x = x0;
                else if (i == 0) x = x0;
                else if (i == nl - 1) x = x0 + graphW - t.Width;
                else x = x0 + (graphW - t.Width) * i / (nl - 1);
                dc.DrawText(t, new Point(x, bottom + 3));
            }

            DrawHover(dc, w, h, x0, pitch, cols, pts, top, bottom);
        }

        // ---------------------------------------------------------------- тема «Консоль»: точки

        /// <summary>Зеркально: ряд 0 растёт вверх от середины, ряд 1 (если его нет — тот же ряд 0) — вниз.</summary>
        public bool Mirror;
        /// <summary>Подпись посередине графика, например «ЦП ▲▼ ГП».</summary>
        public string MidLabel;
        /// <summary>Подпись в левом нижнем углу поверх графика («up 4d 16:50»).</summary>
        public string Overlay;

        const double DotPitchX = 3.4, DotPitchY = 3.6, DotSize = 2.0;

        static double SeriesMax(double[] v)
        {
            double m = 0;
            if (v != null) for (int i = 0; i < v.Length; i++) if (!double.IsNaN(v[i]) && v[i] > m) m = v[i];
            return m;
        }

        /// <summary>Значение для столбца c из cols: при густых данных — пик по отрезку, при редких — плавно между соседними замерами.</summary>
        static double Sample(double[] v, int c, int cols, int pts)
        {
            int n = v.Length;
            if (n == 0) return double.NaN;
            if (pts > cols)
            {
                int pa = (int)Math.Floor(c * (double)pts / cols);
                int pb = Math.Max(pa + 1, (int)Math.Floor((c + 1) * (double)pts / cols));
                double best = double.NaN;
                for (int p = pa; p < pb; p++)
                {
                    int idx = p - (pts - n);
                    if (idx < 0 || idx >= n || double.IsNaN(v[idx])) continue;
                    if (double.IsNaN(best) || v[idx] > best) best = v[idx];
                }
                return best;
            }
            double t = cols <= 1 ? pts - 1 : c * (pts - 1.0) / (cols - 1);
            double f = t - (pts - n);
            if (f < -0.5) return double.NaN;      // данных за это время ещё нет
            if (f < 0) f = 0;
            int i0 = (int)Math.Floor(f), i1 = Math.Min(n - 1, i0 + 1);
            if (i0 >= n) return v[n - 1];
            double a = v[i0], b = v[i1];
            if (double.IsNaN(a)) return b;
            if (double.IsNaN(b)) return a;
            return a + (b - a) * (f - i0);
        }

        static string FmtRate(double mbs)
        {
            if (mbs >= 1) return mbs.ToString(mbs >= 10 ? "0" : "0.#", Inv) + Lang.S(" МБ/с", " MB/s");
            return (mbs * 1024).ToString("0", Inv) + Lang.S(" КБ/с", " KB/s");
        }

        /// <summary>Половина графика: столбцы точек от base в сторону limit, цвет точки — по её высоте.</summary>
        void DrawHalf(DrawingContext dc, double[] v, int pts, int cols, double left, double pitch, double baseY, double limitY, double scale, string color)
        {
            bool up = limitY < baseY;
            int rows = Math.Max(1, (int)Math.Floor(Math.Abs(baseY - limitY) / DotPitchY));
            const int Buckets = 10;
            var geos = new StreamGeometry[Buckets];
            var ctxs = new StreamGeometryContext[Buckets];
            try
            {
                for (int c = 0; c < cols; c++)
                {
                    double val = Sample(v, c, cols, pts);
                    if (double.IsNaN(val) || val <= 0) continue;
                    double f = Math.Min(1.0, val / scale);
                    int cnt = (int)Math.Round(f * rows);
                    if (cnt < 1) cnt = 1;
                    double dx = left + c * pitch + (pitch - DotSize) / 2;
                    for (int j = 0; j < cnt; j++)
                    {
                        int bk = Math.Min(Buckets - 1, (int)((j + 0.5) / rows * Buckets));
                        if (ctxs[bk] == null) { geos[bk] = new StreamGeometry(); ctxs[bk] = geos[bk].Open(); }
                        StreamGeometryContext ctx = ctxs[bk];
                        double dy = up ? baseY - (j + 1) * DotPitchY + (DotPitchY - DotSize) / 2
                                       : baseY + j * DotPitchY + (DotPitchY - DotSize) / 2;
                        ctx.BeginFigure(new Point(dx, dy), true, true);
                        ctx.LineTo(new Point(dx + DotSize, dy), true, false);
                        ctx.LineTo(new Point(dx + DotSize, dy + DotSize), true, false);
                        ctx.LineTo(new Point(dx, dy + DotSize), true, false);
                    }
                }
            }
            finally
            {
                for (int k = 0; k < Buckets; k++) if (ctxs[k] != null) ctxs[k].Close();
            }
            for (int k = 0; k < Buckets; k++)
            {
                if (geos[k] == null) continue;
                geos[k].Freeze();
                dc.DrawGeometry(Theme.B(HeatColors.Grad(color, (k + 0.5) / Buckets)), null, geos[k]);
            }
        }

        static double LastValid(double[] v)
        {
            if (v != null) for (int i = v.Length - 1; i >= 0; i--) if (!double.IsNaN(v[i])) return v[i];
            return 0;
        }

        static string FmtPct(double v) { return v.ToString("0", Inv) + "%"; }

        /// <summary>
        /// График ЦП/ГП: две отдельные половины, разделённые горизонтальной линией, — сверху ЦП, снизу ГП.
        /// Каждая растёт вверх от своей нижней границы; слева подписи «ЦП 15%» и «ГП 2%» цветом метрики.
        /// Без ГП вся высота отдана ЦП.
        /// </summary>
        void RenderCpuGpu(DrawingContext dc, double w, double h)
        {
            double[] a = _v[0];
            bool hasB = _v.Count > 1;
            double[] b = hasB ? _v[1] : null;
            string colA = _colors.Count > 0 ? _colors[0] : Theme.TextHi;
            string colB = _colors.Count > 1 ? _colors[1] : colA;
            int pts = Math.Max(2, Points);

            FormattedText la = Mono((_names.Count > 0 ? _names[0] : Lang.Cpu) + " " + FmtPct(LastValid(a)), 10, colA);
            FormattedText lb = hasB ? Mono((_names.Count > 1 ? _names[1] : Lang.Gpu) + " " + FmtPct(LastValid(b)), 10, colB) : null;
            double gutter = Math.Ceiling(Math.Max(la.Width, lb != null ? lb.Width : 0)) + 8;      // колонка подписей слева
            double left = 4 + gutter, top = 3, bottom = h - 3;
            double gw = Math.Max(20, w - left - 4);
            int cols = Math.Max(8, (int)(gw / DotPitchX));
            double pitch = gw / cols;

            double mid = Math.Round((top + bottom) / 2);
            if (!hasB)
            {
                DrawHalf(dc, a, pts, cols, left, pitch, bottom, top, 100, colA);
                dc.DrawText(la, new Point(4, top + 1));
            }
            else
            {
                const double Div = 6;      // зазор вокруг разделительной линии
                DrawHalf(dc, a, pts, cols, left, pitch, mid - Div / 2, top, 100, colA);       // ЦП — вверх от разделителя
                DrawHalf(dc, b, pts, cols, left, pitch, bottom, mid + Div / 2, 100, colB);    // ГП — вверх от нижнего края
                var pen = new Pen(Theme.B(Theme.Stroke), 1);
                pen.Freeze();
                dc.DrawLine(pen, new Point(2, mid + 0.5), new Point(w - 2, mid + 0.5));
                dc.DrawText(la, new Point(4, top + 1));
                dc.DrawText(lb, new Point(4, mid + Div / 2 + 1));
            }
            if (!string.IsNullOrEmpty(Overlay))
            {
                FormattedText to = Mono(Overlay, 9.5, Theme.TextMid);
                Brush pl = Theme.B(Theme.Fade(Theme.Surface, 0xD0));
                dc.DrawRectangle(pl, null, new Rect(2, bottom - to.Height, to.Width + 6, to.Height));
                dc.DrawText(to, new Point(4, bottom - to.Height));
            }

            // наведение: линия и плашка с обоими рядами
            if (_hoverX < left || _hoverX > left + gw) return;
            int c = Math.Max(0, Math.Min(cols - 1, (int)((_hoverX - left) / pitch)));
            double x = left + (c + 0.5) * pitch;
            var hpen = new Pen(Theme.B(Theme.TextMid), 1);
            hpen.Freeze();
            dc.DrawLine(hpen, new Point(x, top), new Point(x, bottom));
            double va = Sample(a, c, cols, pts);
            double vb = hasB ? Sample(b, c, cols, pts) : double.NaN;
            if (double.IsNaN(va) && double.IsNaN(vb)) return;
            double tpos = cols <= 1 ? pts - 1 : c * (pts - 1.0) / (cols - 1);
            int back = Math.Max(0, (pts - 1) - (int)Math.Round(tpos));
            string when = When != null ? When(back) : null;
            var lines = new List<FormattedText>();
            var marks = new List<string>();
            if (!string.IsNullOrEmpty(when)) { lines.Add(Mono(when, 10, Theme.TextHi)); marks.Add(null); }
            if (!double.IsNaN(va)) { lines.Add(Mono((_names.Count > 0 ? _names[0] : "") + "  " + FmtVal(va), 10, Theme.TextHi)); marks.Add(colA); }
            if (!double.IsNaN(vb)) { lines.Add(Mono((_names.Count > 1 ? _names[1] : "") + "  " + FmtVal(vb), 10, Theme.TextHi)); marks.Add(colB); }
            double bw = 0, lh = 0;
            foreach (FormattedText ft in lines) { bw = Math.Max(bw, ft.Width); lh = Math.Max(lh, ft.Height); }
            bw += 30;
            double boxH = lines.Count * (lh + 2) + 8;
            double bx = x + 12;
            if (bx + bw > w) bx = x - 12 - bw;
            if (bx < 0) bx = 0;
            double by = top + 2;
            dc.DrawRoundedRectangle(Theme.B(Theme.Fade(Theme.Surface, 0xF2)), new Pen(Theme.B(Theme.Stroke), 1),
                new Rect(bx, by, bw, boxH), Theme.RadiusPill, Theme.RadiusPill);
            double ty = by + 5;
            for (int i = 0; i < lines.Count; i++)
            {
                if (marks[i] != null) dc.DrawRectangle(Theme.B(marks[i]), null, new Rect(bx + 9, ty + lh / 2 - 3, 6, 6));
                dc.DrawText(lines[i], new Point(bx + (marks[i] != null ? 20 : 10), ty));
                ty += lh + 2;
            }
        }

        void RenderDots(DrawingContext dc, double w, double h)
        {
            if (Mirror && !Net) { RenderCpuGpu(dc, w, h); return; }
            double[] a = _v[0];
            double[] b = Mirror ? (_v.Count > 1 ? _v[1] : a) : null;
            string colA = _colors.Count > 0 ? _colors[0] : Theme.TextHi;
            string colB = _colors.Count > 1 ? _colors[1] : colA;
            int pts = Math.Max(2, Points);
            double left = 2, top = 2, bottom = h - 2;
            double gw = Math.Max(20, w - 4);
            int cols = Math.Max(8, (int)(gw / DotPitchX));
            double pitch = gw / cols;

            // шкала: ЦП/ГП — всегда 0–100 %, сеть — по максимуму за период
            double scA = 100, scB = 100;
            if (Net)
            {
                scA = NiceScale(SeriesMax(a) * 1.1, 0.01);
                scB = b == null ? scA : NiceScale(SeriesMax(b) * 1.1, 0.01);
            }

            double mid = Math.Round((top + bottom) / 2);
            if (b == null) DrawHalf(dc, a, pts, cols, left, pitch, bottom, top, scA, colA);
            else
            {
                DrawHalf(dc, a, pts, cols, left, pitch, mid, top, scA, colA);
                DrawHalf(dc, b, pts, cols, left, pitch, mid, bottom, scB, colB);
            }

            Brush plate = Theme.B(Theme.Fade(Theme.Surface, 0xD0));
            if (Net)
            {
                FormattedText t1 = Mono(FmtRate(scA), 9, Theme.TextMid);
                dc.DrawText(t1, new Point(left + 2, top));
                if (b != null)
                {
                    FormattedText t2 = Mono(FmtRate(scB), 9, Theme.TextMid);
                    dc.DrawText(t2, new Point(left + 2, bottom - t2.Height));
                }
            }
            if (!string.IsNullOrEmpty(MidLabel) && b != null)
            {
                FormattedText tm = Mono(MidLabel, 9.5, Theme.TextMid);
                double mx = left + (gw - tm.Width) / 2, my = mid - tm.Height / 2;
                dc.DrawRectangle(plate, null, new Rect(mx - 4, my, tm.Width + 8, tm.Height));
                dc.DrawText(tm, new Point(mx, my));
            }
            if (!string.IsNullOrEmpty(Overlay))
            {
                FormattedText to = Mono(Overlay, 9.5, Theme.TextMid);
                dc.DrawRectangle(plate, null, new Rect(left, bottom - to.Height, to.Width + 6, to.Height));
                dc.DrawText(to, new Point(left + 2, bottom - to.Height));
            }

            // наведение: линия и плашка с обоими рядами
            if (_hoverX < left || _hoverX > left + gw) return;
            int c = Math.Max(0, Math.Min(cols - 1, (int)((_hoverX - left) / pitch)));
            double x = left + (c + 0.5) * pitch;
            var pen = new Pen(Theme.B(Theme.TextMid), 1);
            pen.Freeze();
            dc.DrawLine(pen, new Point(x, top), new Point(x, bottom));
            double va = Sample(a, c, cols, pts);
            double vb = b != null && !ReferenceEquals(b, a) ? Sample(b, c, cols, pts) : double.NaN;
            if (double.IsNaN(va) && double.IsNaN(vb)) return;
            double tpos = cols <= 1 ? pts - 1 : c * (pts - 1.0) / (cols - 1);
            int back = Math.Max(0, (pts - 1) - (int)Math.Round(tpos));
            string when = When != null ? When(back) : null;
            var lines = new List<FormattedText>();
            var marks = new List<string>();
            if (!string.IsNullOrEmpty(when)) { lines.Add(Mono(when, 10, Theme.TextHi)); marks.Add(null); }
            if (!double.IsNaN(va)) { lines.Add(Mono((_names.Count > 0 ? _names[0] : "") + "  " + FmtVal(va), 10, Theme.TextHi)); marks.Add(colA); }
            if (!double.IsNaN(vb)) { lines.Add(Mono((_names.Count > 1 ? _names[1] : "") + "  " + FmtVal(vb), 10, Theme.TextHi)); marks.Add(colB); }
            double bw = 0, lh = 0;
            foreach (FormattedText ft in lines) { bw = Math.Max(bw, ft.Width); lh = Math.Max(lh, ft.Height); }
            bw += 30;
            double boxH = lines.Count * (lh + 2) + 8;
            double bx = x + 12;
            if (bx + bw > w) bx = x - 12 - bw;
            if (bx < 0) bx = 0;
            double by = top + 2;
            dc.DrawRoundedRectangle(Theme.B(Theme.Fade(Theme.Surface, 0xF2)), new Pen(Theme.B(Theme.Stroke), 1),
                new Rect(bx, by, bw, boxH), Theme.RadiusPill, Theme.RadiusPill);
            double ty = by + 5;
            for (int i = 0; i < lines.Count; i++)
            {
                if (marks[i] != null) dc.DrawRectangle(Theme.B(marks[i]), null, new Rect(bx + 9, ty + lh / 2 - 3, 6, 6));
                dc.DrawText(lines[i], new Point(bx + (marks[i] != null ? 20 : 10), ty));
                ty += lh + 2;
            }
        }

        string FmtVal(double v)
        {
            return Net ? v.ToString(v < 1 ? "0.00" : "0.0", Inv) + Lang.S(" МБ/с", " MB/s") : v.ToString("0", Inv) + "%";
        }

        void DrawHover(DrawingContext dc, double w, double h, double x0, double pitch, int cols, int pts, double top, double bottom)
        {
            if (_hoverX < x0 || _hoverX > x0 + cols * pitch) return;
            if (_v.Count == 0) return;
            double[] v = _v[0];
            int c = (int)((_hoverX - x0) / pitch);
            if (c < 0) c = 0;
            if (c >= cols) c = cols - 1;
            double x = x0 + (c + 0.5) * pitch;
            var pen = new Pen(Theme.B(Theme.TextMid), 1);
            pen.Freeze();
            dc.DrawLine(pen, new Point(x, top), new Point(x, bottom));

            int pa = (int)Math.Floor(c * (double)pts / cols);
            int pb = Math.Max(pa + 1, (int)Math.Floor((c + 1) * (double)pts / cols));
            double best = double.NaN;
            for (int p = pa; p < pb; p++)
            {
                int idx = p - (pts - v.Length);
                if (idx < 0 || idx >= v.Length || double.IsNaN(v[idx])) continue;
                if (double.IsNaN(best) || v[idx] > best) best = v[idx];
            }
            if (double.IsNaN(best)) return;
            int p0 = (pa + pb) / 2;
            int back = (pts - 1) - p0;
            string when = When != null ? When(back) : null;

            string val = Net
                ? best.ToString(best < 1 ? "0.00" : "0.0", Inv) + Lang.S(" МБ/с", " MB/s")
                : best.ToString("0", Inv) + "%";
            string name = _names.Count > 0 ? _names[0] : "";
            string color = _colors.Count > 0 ? _colors[0] : Theme.TextHi;
            FormattedText tWhen = string.IsNullOrEmpty(when) ? null : Mono(when, 10, Theme.TextHi);
            FormattedText tVal = Mono(name + "  " + val, 10, Theme.TextHi);

            double bw = Math.Max(tWhen != null ? tWhen.Width : 0, tVal.Width + 12) + 22;
            double lh = tVal.Height;
            double boxH = (tWhen != null ? 2 : 1) * (lh + 2) + 8;
            double bx = x + 12;
            if (bx + bw > w) bx = x - 12 - bw;
            if (bx < 0) bx = 0;
            double by = Math.Min(bottom - boxH, top + 2);
            if (by < 0) by = 0;
            dc.DrawRoundedRectangle(Theme.B(Theme.Fade(Theme.Surface, 0xF2)), new Pen(Theme.B(Theme.Stroke), 1),
                new Rect(bx, by, bw, boxH), Theme.RadiusPill, Theme.RadiusPill);

            double ty = by + 5;
            if (tWhen != null)
            {
                dc.DrawText(tWhen, new Point(bx + 10, ty));
                ty += lh + 2;
            }
            dc.DrawRectangle(Theme.B(color), null, new Rect(bx + 9, ty + lh / 2 - 3, 6, 6));
            dc.DrawText(tVal, new Point(bx + 20, ty));
        }
    }

    /// <summary>
    /// Тепловой градиент: цвет метрики внизу шкалы → жёлтый в середине → красный вверху.
    /// Нижняя половина шкалы остаётся цветом метрики, чтобы спокойная нагрузка не пестрила.
    /// </summary>
    public static class HeatColors
    {
        static readonly Dictionary<string, string> _cache = new Dictionary<string, string>();

        static Color Parse(string s)
        {
            try { return (Color)ColorConverter.ConvertFromString(s); }
            catch { return Colors.White; }
        }

        static Color Lerp(Color a, Color b, double t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromArgb(255,
                (byte)Math.Round(a.R + (b.R - a.R) * t),
                (byte)Math.Round(a.G + (b.G - a.G) * t),
                (byte)Math.Round(a.B + (b.B - a.B) * t));
        }

        /// <summary>Цвет точки/ячейки на доле шкалы f (0 — низ, 1 — верх).</summary>
        public static string Grad(string baseColor, double f)
        {
            f = Math.Max(0, Math.Min(1, f));
            int q = (int)Math.Round(f * 20);
            string key = baseColor + "|" + q;
            string res;
            if (_cache.TryGetValue(key, out res)) return res;
            double ff = q / 20.0;
            Color c0 = Parse(baseColor), c1 = Parse(Theme.BattMidColor), c2 = Parse(Theme.WarnColor);
            Color c = ff <= 0.45 ? c0 : ff <= 0.75 ? Lerp(c0, c1, (ff - 0.45) / 0.30) : Lerp(c1, c2, (ff - 0.75) / 0.25);
            res = string.Format(CultureInfo.InvariantCulture, "#FF{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
            _cache[key] = res;
            return res;
        }
    }

    /// <summary>
    /// Мини-график высотой в строку: точки по последним замерам, свежие справа
    /// (как графики у ядер «C0 ⣀⣠⣤ 8%», у дисков IO% и у процессов).
    /// </summary>
    public sealed class DotSpark : FrameworkElement
    {
        double[] _v = new double[0];
        string _color = Theme.Accent;
        double _scale = 100;

        public DotSpark()
        {
            Height = 11;
            IsHitTestVisible = false;
            VerticalAlignment = VerticalAlignment.Center;
            HorizontalAlignment = HorizontalAlignment.Stretch;
        }

        /// <summary>Ряд (от старого к новому), цвет и верх шкалы.</summary>
        public void Set(double[] v, string color, double scale)
        {
            _v = v ?? new double[0];
            _color = color ?? Theme.Accent;
            _scale = scale > 0 ? scale : 100;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 4 || h < 2 || _v.Length == 0) return;
            const double px = 3.0, py = 2.7, dot = 1.7;
            int rows = Math.Max(1, (int)Math.Floor((h - dot) / py) + 1);
            int cols = Math.Max(1, (int)Math.Floor((w - dot) / px) + 1);
            const int Buckets = 5;
            var geos = new StreamGeometry[Buckets];
            var ctxs = new StreamGeometryContext[Buckets];
            try
            {
                for (int k = 0; k < cols; k++)
                {
                    int vi = _v.Length - 1 - k;
                    if (vi < 0) break;
                    double val = _v[vi];
                    if (double.IsNaN(val) || val <= 0.05) continue;
                    double f = Math.Min(1.0, val / _scale);
                    int cnt = Math.Max(1, (int)Math.Round(f * rows));
                    double x = w - dot - k * px;
                    for (int j = 0; j < cnt; j++)
                    {
                        int bk = Math.Min(Buckets - 1, (int)((j + 0.5) / rows * Buckets));
                        if (ctxs[bk] == null) { geos[bk] = new StreamGeometry(); ctxs[bk] = geos[bk].Open(); }
                        double y = h - dot - j * py;
                        StreamGeometryContext ctx = ctxs[bk];
                        ctx.BeginFigure(new Point(x, y), true, true);
                        ctx.LineTo(new Point(x + dot, y), true, false);
                        ctx.LineTo(new Point(x + dot, y + dot), true, false);
                        ctx.LineTo(new Point(x, y + dot), true, false);
                    }
                }
            }
            finally
            {
                for (int k = 0; k < Buckets; k++) if (ctxs[k] != null) ctxs[k].Close();
            }
            for (int k = 0; k < Buckets; k++)
            {
                if (geos[k] == null) continue;
                geos[k].Freeze();
                dc.DrawGeometry(Theme.B(HeatColors.Grad(_color, (k + 0.5) / Buckets)), null, geos[k]);
            }
        }
    }

    /// <summary>Кольцо последних значений для мини-графиков (ядра, процессы).</summary>
    public sealed class SparkRing
    {
        readonly double[] _b;
        int _n;

        public SparkRing(int cap) { _b = new double[Math.Max(2, cap)]; }

        public void Add(double v)
        {
            if (_n < _b.Length) { _b[_n++] = v; return; }
            Array.Copy(_b, 1, _b, 0, _b.Length - 1);
            _b[_b.Length - 1] = v;
        }

        public double[] ToArray()
        {
            var r = new double[_n];
            Array.Copy(_b, r, _n);
            return r;
        }
    }
}
