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
            // шкала из квадратов, заполнение — одним из трёх цветов
            // (зелёный/жёлтый/красный), который выбирает владелец шкалы по её заполнению;
            // незаполненные ячейки — тусклые
            const double cw = 6, gp = 2;
            int n = Math.Max(1, (int)Math.Floor((w + gp) / (cw + gp)));
            double ch = Math.Min(h, 6.5);
            double y0 = (h - ch) / 2;
            int fill = (int)Math.Round(n * _value);
            if (_value > 0.001 && fill == 0) fill = 1;
            Brush onB = Theme.B(_color), offB = Theme.B(Theme.StrokeSoft);
            for (int i = 0; i < n; i++)
                dc.DrawRectangle(i < fill ? onB : offB, null, new Rect(i * (cw + gp), y0, cw, ch));
        }
    }

    /// <summary>
    /// точечный график метрик: ЦП/ГП — две половины с разделителем, сеть — по максимуму за период.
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

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
            if (_v.Count == 0 || w < 80 || h < 40) return;
            RenderDots(dc, w, h);
        }

        // ---------------------------------------------------------------- точечный график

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

        /// <summary>Сколько столбиков точек помещается в ширину w (те же шаг и размер точки, что в OnRender).</summary>
        public static int ColumnsFor(double w)
        {
            if (w < 4) return 0;
            return Math.Max(1, (int)Math.Floor((w - 1.7) / 3.0) + 1);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 4 || h < 2 || _v.Length == 0) return;
            const double px = 3.0, py = 2.7, dot = 1.7;
            int rows = Math.Max(1, (int)Math.Floor((h - dot) / py) + 1);
            int cols = Math.Max(1, ColumnsFor(w));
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
        double[] _b;
        int _n;

        public SparkRing(int cap) { _b = new double[Math.Max(2, cap)]; }

        /// <summary>Увеличить ёмкость, сохранив накопленные значения (для расширяемых столбиков графика).</summary>
        public void EnsureCapacity(int cap)
        {
            cap = Math.Max(2, cap);
            if (cap <= _b.Length) return;
            var nb = new double[cap];
            Array.Copy(_b, 0, nb, 0, _n);
            _b = nb;
        }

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
