// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace SysWidget
{
    /// <summary>Столбец универсальной таблицы.</summary>
    public sealed class GridColumn
    {
        public string Title;
        public double Width = 100, Min = 40;
        public bool Right, Flex;
        public Func<object, string> Text;               // содержимое ячейки
        public Func<object, string> Color;              // цвет текста «#RRGGBB» (null — обычный)
        public Func<object, bool> Check;                // не null — в ячейке рисуется галочка, клик по ней зовёт CheckToggled
        public Func<object, object, int> Compare;       // сортировка по возрастанию (null — по тексту)
    }

    /// <summary>
    /// Универсальная таблица в том же стиле, что и таблица процессов: плотные строки, сортировка по клику на заголовок,
    /// ширина столбцов тянется за границу заголовка, выбор мышью и стрелками, рисуются только видимые строки.
    /// Строки — любые объекты; содержимое ячеек задаёт столбец. Для служб, автозагрузки и журнала.
    /// </summary>
    public sealed class TableGrid : FrameworkElement
    {
        public const double RowH = 20, HeadH = 24;

        readonly List<object> _all = new List<object>();
        readonly List<object> _view = new List<object>();
        GridColumn[] _cols = new GridColumn[0];
        int _sortCol;
        bool _desc;
        string _selKey = "";
        int _hoverRow = -1;
        long _hoverLastMs;
        double _vOff, _hOff;
        int _resizeCol = -1;
        double _resizeStartX, _resizeStartW;
        bool _manual;                   // ширины подогнаны вручную: «гибкий» столбец больше не занимает остаток
        string _key = "";               // ключ для запоминания ширин (названия столбцов)
        double[] _defW;                 // ширины по умолчанию

        readonly Typeface _tf, _tfBold;
        readonly Brush _bHi, _bLabel, _bAccent, _bSel, _bHover, _bZebra, _bHead;
        readonly Pen _penGrid;
        readonly Pen _penCheckOff, _penCheckOn;
        readonly Dictionary<string, Brush> _brushes = new Dictionary<string, Brush>();

        /// <summary>Ключ строки: по нему выбор сохраняется между обновлениями.</summary>
        public Func<object, string> KeyOf = delegate(object o) { return o.GetHashCode().ToString(CultureInfo.InvariantCulture); };
        /// <summary>Показывать ли строку (фильтр); null — все.</summary>
        public Func<object, bool> Include;

        public event Action ScrollChanged;
        public event Action SelectionChanged;
        public event Action ViewChanged;
        public event Action<object> ContextRequested;
        public event Action<object> DeleteRequested;
        public event Action<object> RowActivated;
        public event Action<object> CheckToggled;       // клик по галочке в столбце с Check

        public TableGrid()
        {
            _tf = new Typeface(new FontFamily(Theme.FontUi), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            _tfBold = new Typeface(new FontFamily(Theme.FontUi), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            _bHi = Theme.B(Theme.TextHi);
            _bLabel = Theme.B(Theme.TextLabel);
            _bAccent = Theme.B(Theme.Accent);
            _bSel = Theme.B(Theme.Fade(Theme.Accent, 0x45));
            _bHover = Theme.B(Theme.BtnHover);
            _bZebra = Theme.B(Theme.Fade(Theme.TextHi, 0x07));
            _bHead = Theme.B(Theme.Surface);
            _penGrid = new Pen(Theme.B(Theme.Stroke), 1);
            _penGrid.Freeze();
            _penCheckOff = new Pen(Theme.B(Theme.TextMid), 1);
            _penCheckOff.Freeze();
            _penCheckOn = new Pen(Theme.B(Theme.Accent), 1.5);
            _penCheckOn.Freeze();
            Focusable = true;
            FocusVisualStyle = null;
            ClipToBounds = true;
            AddVisualChild(_hoverVis);
            Loaded += delegate { if (IsVisible && IsMouseOver) TouchHover(); };
            IsVisibleChanged += delegate
            {
                if (IsVisible && IsMouseOver) TouchHover();
                else { UnhookHoverSync(); SetHover(-1); }
            };
            Unloaded += delegate { UnhookHoverSync(); };
        }

        // Подсветка строки под курсором — отдельный лёгкий слой: при движении мыши перерисовывается только он, а не вся таблица
        // (сотни ячеек с текстом). Основная отрисовка при наведении больше не затрагивается.
        readonly DrawingVisual _hoverVis = new DrawingVisual();

        protected override int VisualChildrenCount { get { return 1; } }

        protected override Visual GetVisualChild(int index)
        {
            if (index != 0) throw new ArgumentOutOfRangeException("index");
            return _hoverVis;
        }

        void SetHover(int row)
        {
            if (row == _hoverRow) return;
            _hoverRow = row;
            DrawHover();
        }

        // Синхронизация подсветки с кадром: пока курсор над таблицей, перед отрисовкой каждого кадра
        // берём текущую позицию мыши. Иначе при быстром движении подсветка отставала на кадр от указателя.
        bool _hoverSync;

        void HookHoverSync()
        {
            if (_hoverSync) return;
            _hoverSync = true;
            CompositionTarget.Rendering += OnHoverRendering;
        }

        // Синхронизация нужна только пока мышь движется: через 250 мс без движения цикл кадров отключаем,
        // иначе обычный курсор, лежащий над таблицей, держит непрерывную отрисовку (≈0,5–0,7 % всех ядер).
        void TouchHover()
        {
            if (!IsMouseOver) return;
            _hoverLastMs = Utils.MonoMs;
            HookHoverSync();
        }

        void UnhookHoverSync()
        {
            if (!_hoverSync) return;
            _hoverSync = false;
            CompositionTarget.Rendering -= OnHoverRendering;
        }

        void OnHoverRendering(object sender, EventArgs e)
        {
            if (_resizeCol >= 0) return;
            if (!IsMouseOver) { UnhookHoverSync(); SetHover(-1); return; }
            // Живая позиция курсора из Windows, а не из последнего обработанного MouseMove:
            // при быстром движении событие мыши может прийти уже после начала кадра.
            Point p;
            try
            {
                System.Drawing.Point sp = System.Windows.Forms.Cursor.Position;
                p = PointFromScreen(new Point(sp.X, sp.Y));
            }
            catch { SetHover(-1); return; }
            if (p.X < 0 || p.Y < 0 || p.X >= ActualWidth || p.Y >= ActualHeight) { SetHover(-1); return; }
            SetHover(RowAt(p.Y));
            if (Utils.MonoMs - _hoverLastMs > 250) UnhookHoverSync();
        }

        void DrawHover()
        {
            using (DrawingContext hc = _hoverVis.RenderOpen())
            {
                if (_hoverRow < 0 || _hoverRow >= _view.Count) return;
                if (KeyOf(_view[_hoverRow]) == _selKey) return;      // выбранная строка уже залита цветом выбора
                double top = Math.Max(HeadH, HeadH + _hoverRow * RowH - _vOff);
                double bottom = Math.Min(ActualHeight, HeadH + (_hoverRow + 1) * RowH - _vOff);
                if (bottom > top) hc.DrawRectangle(_bHover, null, new Rect(0, top, ActualWidth, bottom - top));
            }
        }

        public void SetColumns(GridColumn[] cols, int sortCol, bool desc)
        {
            _cols = cols;
            _sortCol = sortCol;
            _desc = desc;
            var titles = new List<string>();
            _defW = new double[cols.Length];
            for (int i = 0; i < cols.Length; i++) { titles.Add(cols[i].Title ?? ""); _defW[i] = cols[i].Width; }
            _key = ColumnStore.KeyOf(titles);
            _manual = false;
            double[] saved = ColumnStore.Get(_key);
            if (saved != null && saved.Length == cols.Length)
            {
                for (int i = 0; i < cols.Length; i++) cols[i].Width = Math.Max(cols[i].Min, saved[i]);
                _manual = true;
            }
        }

        /// <summary>Закрепить текущие (в том числе растянутые) ширины: дальше каждый столбец меняется сам по себе.</summary>
        void FreezeWidths()
        {
            if (_manual) return;
            var w = new double[_cols.Length];
            for (int i = 0; i < _cols.Length; i++) w[i] = ColW(i);
            for (int i = 0; i < _cols.Length; i++) _cols[i].Width = w[i];
            _manual = true;
        }

        void SaveWidths()
        {
            if (!_manual || _key.Length == 0) return;
            var w = new double[_cols.Length];
            for (int i = 0; i < _cols.Length; i++) w[i] = _cols[i].Width;
            ColumnStore.Set(_key, w);
        }

        /// <summary>Вернуть ширины по умолчанию (правый щелчок по заголовку).</summary>
        void ResetWidths()
        {
            if (_defW == null) return;
            for (int i = 0; i < _cols.Length && i < _defW.Length; i++) _cols[i].Width = _defW[i];
            _manual = false;
            ColumnStore.Remove(_key);
            ClampScroll();
            InvalidateVisual();
            if (ScrollChanged != null) ScrollChanged();
        }

        public int AllCount { get { return _all.Count; } }
        public int ViewCount { get { return _view.Count; } }

        public object Selected
        {
            get
            {
                foreach (object o in _view) if (KeyOf(o) == _selKey) return o;
                return null;
            }
        }

        /// <summary>Выделить строку по ключу (KeyOf); пустая строка — снять выделение.</summary>
        public void SelectByKey(string key)
        {
            if (key == null) key = "";
            if (_selKey == key) return;
            _selKey = key;
            InvalidateVisual();
            if (SelectionChanged != null) SelectionChanged();
        }

        public void SetItems(IEnumerable<object> items)
        {
            _all.Clear();
            _all.AddRange(items);
            Rebuild();
        }

        /// <summary>Видимые строки как текст: первая строка — заголовки столбцов, дальше строки в порядке на экране.</summary>
        public string[][] ExportText()
        {
            var res = new List<string[]>();
            var head = new string[_cols.Length];
            for (int i = 0; i < _cols.Length; i++) head[i] = _cols[i].Title ?? "";
            res.Add(head);
            foreach (object o in _view)
            {
                var row = new string[_cols.Length];
                for (int i = 0; i < _cols.Length; i++) { string s = null; try { s = _cols[i].Text(o); } catch { } row[i] = s ?? ""; }
                res.Add(row);
            }
            return res.ToArray();
        }

        /// <summary>Пересчитать список после смены фильтра.</summary>
        public void Refilter() { Rebuild(); }

        void Rebuild()
        {
            _view.Clear();
            foreach (object o in _all) if (Include == null || Include(o)) _view.Add(o);
            _view.Sort(Compare);
            bool still = false;
            foreach (object o in _view) if (KeyOf(o) == _selKey) { still = true; break; }
            if (!still && _selKey.Length > 0) { _selKey = ""; if (SelectionChanged != null) SelectionChanged(); }
            ClampScroll();
            InvalidateVisual();
            if (ViewChanged != null) ViewChanged();
            if (ScrollChanged != null) ScrollChanged();
        }

        int Compare(object a, object b)
        {
            int c = 0;
            if (_sortCol >= 0 && _sortCol < _cols.Length)
            {
                GridColumn col = _cols[_sortCol];
                c = col.Compare != null ? col.Compare(a, b)
                                        : string.Compare(col.Text(a), col.Text(b), StringComparison.OrdinalIgnoreCase);
                if (_desc) c = -c;
            }
            return c != 0 ? c : string.Compare(KeyOf(a), KeyOf(b), StringComparison.Ordinal);
        }

        // ------------------------------------------------------------ прокрутка

        public double VExtent { get { return _view.Count * RowH; } }
        public double VViewport { get { return Math.Max(0, ActualHeight - HeadH); } }
        public double VOffset
        {
            get { return _vOff; }
            set { double v = Math.Max(0, Math.Min(Math.Max(0, VExtent - VViewport), value)); if (v == _vOff) return; _vOff = v; InvalidateVisual(); TouchHover(); }
        }
        public double HExtent { get { double s = 0; foreach (GridColumn c in _cols) s += c.Width; return s; } }
        public double HViewport { get { return ActualWidth; } }
        public double HOffset
        {
            get { return _hOff; }
            set { double v = Math.Max(0, Math.Min(Math.Max(0, HExtent - HViewport), value)); if (v == _hOff) return; _hOff = v; InvalidateVisual(); }
        }

        void ClampScroll()
        {
            _vOff = Math.Max(0, Math.Min(Math.Max(0, VExtent - VViewport), _vOff));
            _hOff = Math.Max(0, Math.Min(Math.Max(0, HExtent - HViewport), _hOff));
        }

        double ColW(int i)
        {
            GridColumn c = _cols[i];
            if (!c.Flex || _manual) return c.Width;
            double others = 0;
            for (int k = 0; k < _cols.Length; k++) if (k != i) others += _cols[k].Width;
            return Math.Max(c.Width, ActualWidth - others);
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            double w = double.IsInfinity(availableSize.Width) ? 800 : availableSize.Width;
            double h = double.IsInfinity(availableSize.Height) ? 400 : availableSize.Height;
            return new Size(w, h);
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            ClampScroll();
            InvalidateVisual();
            if (ScrollChanged != null) ScrollChanged();
        }

        // ------------------------------------------------------------ рисование

        readonly FtCache _ftc = new FtCache();

        FormattedText Ft(string s, Brush b, Typeface tf, double maxW, bool right)
        {
            return _ftc.Get(s, Theme.Fs(9.5), b, tf, maxW, right, VisualTreeHelper.GetDpi(this).PixelsPerDip, RowH);
        }

        Brush BrushOf(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return _bLabel;
            Brush b;
            if (!_brushes.TryGetValue(hex, out b)) { b = Theme.B(hex); _brushes[hex] = b; }
            return b;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));

            int first = (int)(_vOff / RowH);
            double y = HeadH - (_vOff - first * RowH);
            for (int i = first; i < _view.Count && y < h; i++, y += RowH) DrawRow(dc, _view[i], i, y, w);
            DrawHeader(dc, w);
            DrawHover();
        }

        void DrawRow(DrawingContext dc, object item, int index, double y, double w)
        {
            if (KeyOf(item) == _selKey) dc.DrawRectangle(_bSel, null, new Rect(0, y, w, RowH));
            else if ((index & 1) == 1) dc.DrawRectangle(_bZebra, null, new Rect(0, y, w, RowH));

            double x = -_hOff;
            for (int c = 0; c < _cols.Length; c++)
            {
                double cw = ColW(c);
                if (x + cw > 0 && x < w)
                {
                    GridColumn col = _cols[c];
                    if (col.Check != null)
                    {
                        if (cw > 12)
                        {
                            bool on = false;
                            try { on = col.Check(item); } catch { }
                            double bx = x + 3, by = y + (RowH - 12) / 2;
                            dc.DrawRoundedRectangle(null, on ? _penCheckOn : _penCheckOff,
                                new Rect(bx, by, 12, 12), 2, 2);
                            if (on)
                            {
                                dc.DrawLine(_penCheckOn, new Point(bx + 2.6, by + 6.1), new Point(bx + 5.2, by + 8.7));
                                dc.DrawLine(_penCheckOn, new Point(bx + 5.2, by + 8.7), new Point(bx + 9.4, by + 3.4));
                            }
                        }
                    }
                    else
                    {
                        string s = col.Text(item);
                        if (!string.IsNullOrEmpty(s) && cw > 12)
                        {
                            FormattedText ft = Ft(s, BrushOf(col.Color == null ? null : col.Color(item)), _tf, cw - 10, col.Right);
                            dc.DrawText(ft, new Point(x + 5, y + (RowH - ft.Height) / 2));
                        }
                    }
                }
                x += cw;
            }
        }

        void DrawHeader(DrawingContext dc, double w)
        {
            dc.DrawRectangle(_bHead, null, new Rect(0, 0, w, HeadH));
            dc.DrawLine(_penGrid, new Point(0, HeadH - 0.5), new Point(w, HeadH - 0.5));
            double x = -_hOff;
            for (int c = 0; c < _cols.Length; c++)
            {
                double cw = ColW(c);
                string t = _cols[c].Title + (c == _sortCol ? (_desc ? " ▼" : " ▲") : "");
                FormattedText ft = Ft(t, c == _sortCol ? _bAccent : _bLabel, _tfBold, cw - 10, _cols[c].Right);
                dc.DrawText(ft, new Point(x + 5, (HeadH - ft.Height) / 2));
                x += cw;
                dc.DrawLine(_penGrid, new Point(x - 0.5, 4), new Point(x - 0.5, HeadH - 4));
            }
        }

        // ------------------------------------------------------------ мышь и клавиатура

        int RowAt(double y)
        {
            if (y < HeadH) return -1;
            int i = (int)((y - HeadH + _vOff) / RowH);
            return i >= 0 && i < _view.Count ? i : -1;
        }

        int EdgeAt(double x)
        {
            double cx = -_hOff;
            for (int c = 0; c < _cols.Length; c++)
            {
                cx += ColW(c);
                if (Math.Abs(x - cx) <= 4) return c;
            }
            return -1;
        }

        int ColAt(double x)
        {
            double cx = -_hOff;
            for (int c = 0; c < _cols.Length; c++)
            {
                double cw = ColW(c);
                if (x >= cx && x < cx + cw) return c;
                cx += cw;
            }
            return -1;
        }

        void Select(int index)
        {
            string key = index >= 0 && index < _view.Count ? KeyOf(_view[index]) : "";
            if (key == _selKey) return;
            _selKey = key;
            InvalidateVisual();
            if (SelectionChanged != null) SelectionChanged();
        }

        void EnsureVisible(int index)
        {
            if (index < 0) return;
            double top = index * RowH, bottom = top + RowH;
            if (top < _vOff) _vOff = top;
            else if (bottom > _vOff + VViewport) _vOff = bottom - VViewport;
            ClampScroll();
            InvalidateVisual();
            if (ScrollChanged != null) ScrollChanged();
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            double d = e.Delta / 120.0 * 3 * RowH;
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) HOffset = _hOff - d;
            else VOffset = _vOff - d;
            if (ScrollChanged != null) ScrollChanged();
            e.Handled = true;
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            Focus();
            Point p = e.GetPosition(this);
            if (p.Y < HeadH)
            {
                int edge = EdgeAt(p.X);
                if (edge >= 0)
                {
                    _resizeCol = edge;
                    _resizeStartX = p.X;
                    FreezeWidths();
                    _resizeStartW = ColW(edge);
                    CaptureMouse();
                    return;
                }
                int sortCol = ColAt(p.X);
                if (sortCol >= 0)
                {
                    if (sortCol == _sortCol) _desc = !_desc;
                    else { _sortCol = sortCol; _desc = false; }
                    Rebuild();
                }
                return;
            }
            int row = RowAt(p.Y);
            int col = ColAt(p.X);
            if (row >= 0 && col >= 0 && _cols[col].Check != null)
            {
                Select(row);
                if (e.ClickCount == 1 && CheckToggled != null) CheckToggled(_view[row]);
                e.Handled = true;
                return;
            }
            Select(row);
            if (e.ClickCount == 2 && row >= 0 && RowActivated != null) RowActivated(_view[row]);
        }

        protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonDown(e);
            Focus();
            if (e.GetPosition(this).Y < HeadH) { ResetWidths(); return; }
            int row = RowAt(e.GetPosition(this).Y);
            if (row < 0) return;
            Select(row);
            if (ContextRequested != null) ContextRequested(_view[row]);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Point p = e.GetPosition(this);
            if (_resizeCol >= 0)
            {
                GridColumn c = _cols[_resizeCol];
                c.Width = Math.Max(c.Min, _resizeStartW + (p.X - _resizeStartX));
                ClampScroll();
                InvalidateVisual();
                if (ScrollChanged != null) ScrollChanged();
                return;
            }
            int checkCol = p.Y >= HeadH ? ColAt(p.X) : -1;
            Cursor = p.Y < HeadH && EdgeAt(p.X) >= 0 ? Cursors.SizeWE
                : checkCol >= 0 && _cols[checkCol].Check != null ? Cursors.Hand : Cursors.Arrow;
            int row = RowAt(p.Y);
            SetHover(row);
            TouchHover();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (_resizeCol >= 0) { _resizeCol = -1; ReleaseMouseCapture(); SaveWidths(); }
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            SetHover(-1);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            int cur = -1;
            for (int i = 0; i < _view.Count; i++) if (KeyOf(_view[i]) == _selKey) { cur = i; break; }
            int page = Math.Max(1, (int)(VViewport / RowH) - 1);
            int next = cur;
            switch (e.Key)
            {
                case Key.Down: next = cur < 0 ? 0 : cur + 1; break;
                case Key.Up: next = cur < 0 ? 0 : cur - 1; break;
                case Key.PageDown: next = cur + page; break;
                case Key.PageUp: next = cur - page; break;
                case Key.Home: next = 0; break;
                case Key.End: next = _view.Count - 1; break;
                case Key.Delete:
                    if (cur >= 0 && DeleteRequested != null) DeleteRequested(_view[cur]);
                    e.Handled = true;
                    return;
                default: return;
            }
            if (_view.Count == 0) return;
            next = Math.Max(0, Math.Min(_view.Count - 1, next));
            Select(next);
            EnsureVisible(next);
            e.Handled = true;
        }
    }

    /// <summary>Универсальная таблица с полосами прокрутки.</summary>
    public sealed class TableHost : Grid
    {
        public readonly TableGrid Table;
        readonly ScrollBar _v, _h;
        bool _syncing;

        public TableHost()
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Resources.Add(typeof(ScrollBar), SettingsWindow.ScrollBarStyle());

            Table = new TableGrid();
            SetColumn(Table, 0); SetRow(Table, 0);
            Children.Add(Table);

            _v = new ScrollBar();
            _v.Orientation = Orientation.Vertical;
            SetColumn(_v, 1); SetRow(_v, 0);
            Children.Add(_v);

            _h = new ScrollBar();
            _h.Orientation = Orientation.Horizontal;
            SetColumn(_h, 0); SetRow(_h, 1);
            Children.Add(_h);

            _v.ValueChanged += delegate { if (!_syncing) Table.VOffset = _v.Value; };
            _h.ValueChanged += delegate { if (!_syncing) Table.HOffset = _h.Value; };
            Table.ScrollChanged += Sync;
            Table.ViewChanged += Sync;
            Table.SizeChanged += delegate { Sync(); };
        }

        void Sync()
        {
            _syncing = true;
            try
            {
                double vmax = Math.Max(0, Table.VExtent - Table.VViewport);
                _v.Maximum = vmax;
                _v.ViewportSize = Table.VViewport;
                _v.SmallChange = TableGrid.RowH * 3;
                _v.LargeChange = Math.Max(TableGrid.RowH, Table.VViewport - TableGrid.RowH);
                _v.Value = Table.VOffset;
                _v.Visibility = vmax > 0 ? Visibility.Visible : Visibility.Collapsed;

                double hmax = Math.Max(0, Table.HExtent - Table.HViewport);
                _h.Maximum = hmax;
                _h.ViewportSize = Table.HViewport;
                _h.SmallChange = 24;
                _h.LargeChange = Math.Max(24, Table.HViewport - 24);
                _h.Value = Table.HOffset;
                _h.Visibility = hmax > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            finally { _syncing = false; }
        }
    }
}
