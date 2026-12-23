// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SysWidget
{
    /// <summary>
    /// Пункт на линии рамки в консольном стиле: «┐cpu┌», «┐filter┌», «┐12:04┌». Может быть кнопкой (Click).
    /// </summary>
    public sealed class TermSeg
    {
        public string Text = "";
        public string Color;          // null — TextHi (кнопки — TextMid)
        public bool Bold;
        public Action Click;
        public int Align;             // 0 — слева, 1 — по центру, 2 — справа
        public bool Bottom;           // на нижней линии
        public Func<double> X;        // своё положение по горизонтали (только Align = 0): например, над разделителем колонок
        internal Rect Hit;

        public TermSeg() { }
        public TermSeg(string text) { Text = text ?? ""; }
    }

    /// <summary>
    /// Рамка блока в теме «Терминал»: одна тонкая линия, а заголовок лежит прямо на верхней
    /// линии (разрывает её), как в консольных интерфейсах ╔═╗; линия — по самым краям блока,
    /// как у обычной Border, чтобы все блоки окна совпадали по краям. Заголовок целиком
    /// внутри границ (не обрезается сверху). Содержимое и отступы те же, что у Border.
    /// В теме «Консоль» на линиях могут стоять несколько пунктов (SetSegs): слева, по центру,
    /// справа и снизу, с засечками «┐ ┌» по краям; пункты с Click — кнопки.
    /// </summary>
    public sealed class TermBorder : Border
    {
        string _title = "";
        readonly List<TermSeg> _segs = new List<TermSeg>();
        int _hover = -1;

        /// <summary>Заголовок на верхней рамке; пустой — без заголовка.</summary>
        public void SetTitle(string t)
        {
            t = t ?? "";
            if (t == _title) return;
            _title = t;
            InvalidateVisual();
        }

        /// <summary>Пункты на линиях рамки. Заголовок SetTitle при этом не рисуется.</summary>
        public void SetSegs(IEnumerable<TermSeg> segs)
        {
            _segs.Clear();
            if (segs != null) _segs.AddRange(segs);
            _hover = -1;
            InvalidateMeasure();      // отступы под пункты на линиях зависят от их наличия и высоты
            InvalidateVisual();
        }

        /// <summary>Перерисовать после смены текста пунктов (сами объекты TermSeg меняет владелец).</summary>
        public void RefreshSegs() { InvalidateVisual(); }

        /// <summary>Высота строки текста пунктов на линии (та же гарнитура и размер, что в RenderSegs).</summary>
        double SegTextHeight()
        {
            double th = 0;
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            foreach (TermSeg s in _segs)
            {
                var ft = new FormattedText("A", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface(new FontFamily(Theme.FontUi), FontStyles.Normal, s.Bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal),
                    Theme.Fs(Theme.ConsoleStyle ? 11 : 11.5), Brushes.White, dpi);
                if (ft.Height > th) th = ft.Height;
            }
            return th > 0 ? th : 14;
        }

        /// <summary>
        /// Отступы содержимого с запасом под пункты на линиях: текст пункта свисает с линии внутрь блока,
        /// поэтому под ним (и над нижним пунктом) оставляем небольшой зазор.
        /// </summary>
        Thickness SegPad()
        {
            Thickness p = Padding;
            if (_segs.Count == 0) return p;
            double need = 1 + SegTextHeight() + 4;
            if (p.Top < need) p.Top = need;
            if (p.Bottom < need) p.Bottom = need;
            return p;
        }

        protected override Size MeasureOverride(Size constraint)
        {
            Thickness p = SegPad();
            if (Child == null) return new Size(p.Left + p.Right, p.Top + p.Bottom);
            Child.Measure(new Size(Math.Max(0, constraint.Width - p.Left - p.Right), Math.Max(0, constraint.Height - p.Top - p.Bottom)));
            return new Size(Child.DesiredSize.Width + p.Left + p.Right, Child.DesiredSize.Height + p.Top + p.Bottom);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            Thickness p = SegPad();
            if (Child != null)
                Child.Arrange(new Rect(p.Left, p.Top, Math.Max(0, finalSize.Width - p.Left - p.Right), Math.Max(0, finalSize.Height - p.Top - p.Bottom)));
            return finalSize;
        }

        public bool HasBottomSegs
        {
            get { foreach (TermSeg s in _segs) if (s.Bottom) return true; return false; }
        }

        FormattedText Ft(string text, bool bold, string color)
        {
            return new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily(Theme.FontUi), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal),
                Theme.Fs(Theme.ConsoleStyle ? 11 : 11.5), Theme.B(color), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            // фон — прямоугольник без скругления (углы рамки острые, несмотря на CornerRadius)
            if (Background != null && w > 0 && h > 0) dc.DrawRectangle(Background, null, new Rect(0, 0, w, h));
            Brush b = BorderBrush;
            if (b == null || w < 12 || h < 12) return;
            if (_segs.Count > 0) { RenderSegs(dc, b, w, h); return; }

            FormattedText ft = null;
            if (_title.Length > 0)
                ft = Ft(_title, true, Theme.ConsoleStyle ? Theme.TextHi : Theme.Accent);

            // верхняя линия проходит на уровне середины заголовка; без заголовка — по самому краю
            double top = ft != null ? 1 + ft.Height / 2 : 0.5;
            var pen = new Pen(b, 1);
            pen.Freeze();
            dc.DrawRectangle(null, pen, new Rect(0.5, top, w - 1, h - top - 0.5));

            if (ft == null) return;
            double x = Theme.ConsoleStyle ? 10 : 12, y = 1;
            // вырезаем линию под заголовком фоном самого блока, затем рисуем текст
            dc.DrawRectangle(Background ?? Theme.B(Theme.Bg), null, new Rect(x - 5, y, ft.Width + 10, ft.Height));
            dc.DrawText(ft, new Point(x, y));
        }

        static readonly Dictionary<string, double[]> _inkCache = new Dictionary<string, double[]>();

        /// <summary>
        /// Границы видимых чернил строки относительно её начала (без боковых полей шрифта):
        /// у разных букв поля разные, поэтому засечки ставятся по контуру, а не по ширине набора.
        /// </summary>
        double[] InkBounds(FormattedText ft, string text, bool bold)
        {
            string key = (bold ? "b" : "n") + (Theme.ConsoleStyle ? "c" : "t") + "|" +
                CultureInfo.CurrentUICulture.Name + "|" + (text ?? "");
            double[] res;
            if (_inkCache.TryGetValue(key, out res)) return res;
            try
            {
                Geometry g = ft.BuildGeometry(new Point(0, 0));
                if (g != null && !g.IsEmpty())
                {
                    Rect b = g.Bounds;
                    if (b.Width >= 0 && b.Height >= 0)
                    {
                        res = new[] { b.Left, b.Right };
                        if (_inkCache.Count > 4000) _inkCache.Clear();
                        _inkCache[key] = res;
                        return res;
                    }
                }
            }
            catch { }
            res = new[] { 0.0, ft.Width };
            if (_inkCache.Count > 4000) _inkCache.Clear();
            _inkCache[key] = res;
            return res;
        }

        void RenderSegs(DrawingContext dc, Brush b, double w, double h)
        {
            var fts = new FormattedText[_segs.Count];
            var inks = new double[_segs.Count][];
            double th = 0;
            for (int i = 0; i < _segs.Count; i++)
            {
                TermSeg s = _segs[i];
                string col = i == _hover && s.Click != null ? Theme.Accent
                    : s.Color ?? (s.Click != null && !s.Bold ? Theme.TextMid : Theme.TextHi);
                fts[i] = Ft(s.Text, s.Bold, col);
                inks[i] = InkBounds(fts[i], s.Text, s.Bold);
                th = Math.Max(th, fts[i].Height);
            }
            if (th <= 0) th = 14;
            double top = Math.Round(1 + th / 2) + 0.5;
            // нижняя линия всегда на той же высоте от края, что и верхняя: рамки соседних блоков совпадают,
            // даже если у одного из них есть пункт на нижней линии, а у другого нет
            double bot = Math.Round(h - 1 - th / 2) - 0.5;
            var pen = new Pen(b, 1);
            pen.Freeze();
            var box = new Rect(0.5, top, w - 1, Math.Max(2, bot - top));
            dc.DrawRectangle(null, pen, box);

            // раскладка: слева направо, справа налево, по центру; между пунктами — отрезок линии.
            // Ширина пункта — контур букв + одинаковый зазор InkGap с каждой стороны, целое число
            // пикселей: засечки стоят ровно по границам, а текст центрируется между ними.
            const double InkGap = 4, Gap = 9, Edge = 10;
            double[] xl = { Edge, Edge }, xr = { w - Edge, w - Edge };      // [0] — верх, [1] — низ
            for (int i = 0; i < _segs.Count; i++)
            {
                TermSeg s = _segs[i];
                int row = s.Bottom ? 1 : 0;
                double inkW = inks[i][1] - inks[i][0];
                double sw = Math.Max(4, Math.Round(inkW + InkGap * 2));
                double x;
                if (s.Align == 1) x = (w - sw) / 2;
                else if (s.Align == 2) { x = xr[row] - sw; xr[row] = x - Gap; }
                else
                {
                    x = s.X != null ? Math.Max(xl[row], s.X()) : xl[row];
                    xl[row] = x + sw + Gap;
                }
                double y = s.Bottom ? bot - th / 2 : top - th / 2;
                s.Hit = new Rect(x, y, sw, th);
            }

            Brush bg = Background ?? Theme.B(Theme.Bg);
            for (int i = 0; i < _segs.Count; i++)
            {
                TermSeg s = _segs[i];
                Rect hr = s.Hit;
                if (hr.Right > w - 4 || hr.Left < 4) continue;      // не влезает — не рисуем
                double ly = s.Bottom ? bot : top;
                double sl = Math.Round(hr.Left);                    // пиксель левой засечки
                double sr = sl + Math.Round(hr.Width);              // пиксель правой засечки
                dc.DrawRectangle(bg, null, new Rect(sl, ly - 1, sr - sl + 1, 2));
                // засечки по краям подписи: вертикальная полочка в обе стороны от линии (вверх и вниз)
                double tick = Math.Max(3, th / 2 - 2);
                double y1 = ly - tick, y2 = ly + tick;
                dc.DrawLine(pen, new Point(sl + 0.5, y1), new Point(sl + 0.5, y2));
                dc.DrawLine(pen, new Point(sr + 0.5, y1), new Point(sr + 0.5, y2));
                // текст центрируется по контуру между засечками — зазор слева и справа одинаковый
                double mid = (sl + sr) / 2.0 + 0.5;
                double tx = mid - (inks[i][0] + inks[i][1]) / 2.0;
                dc.DrawText(fts[i], new Point(tx, hr.Top));
            }
        }

        int SegAt(Point p)
        {
            for (int i = 0; i < _segs.Count; i++)
                if (_segs[i].Click != null && _segs[i].Hit.Contains(p)) return i;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_segs.Count == 0) return;
            int i = SegAt(e.GetPosition(this));
            if (i == _hover) return;
            _hover = i;
            Cursor = i >= 0 ? Cursors.Hand : null;
            InvalidateVisual();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hover < 0) return;
            _hover = -1;
            Cursor = null;
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (_segs.Count == 0 || e.Handled) return;
            int i = SegAt(e.GetPosition(this));
            if (i < 0) return;
            e.Handled = true;
            _segs[i].Click();
        }
    }
}
