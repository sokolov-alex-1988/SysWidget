// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SysWidget
{
    /// <summary>
    /// Область прокрутки списка процессов: при измерении с неограниченной высотой (окно мониторинга
    /// само подгоняет высоту по содержимому) просит не больше Cap DIP — иначе список из всех процессов
    /// растянул бы окно на тысячи пикселей. На практике занимает всю отведённую родителем высоту.
    /// </summary>
    public sealed class CappedScroll : ScrollViewer
    {
        public double Cap = 380;

        protected override Size MeasureOverride(Size constraint)
        {
            if (double.IsInfinity(constraint.Height) && Cap > 0)
            {
                Size d = base.MeasureOverride(new Size(constraint.Width, Cap));
                return new Size(d.Width, Math.Min(d.Height, Cap));
            }
            return base.MeasureOverride(constraint);
        }
    }

    /// <summary>
    /// Блоки окна мониторинга, которые отвечают на вопрос «с ПК всё в порядке?», а не «какая
    /// нагрузка»: чек-лист здоровья с кольцом и быстрыми кнопками. События Windows, тревоги и
    /// автозагрузка здесь не дублируются: у них свои вкладки.
    /// </summary>
    public sealed partial class Dashboard
    {
        [DllImport("kernel32.dll")]
        static extern ulong GetTickCount64();

        sealed class HVal { public string V = ""; public int L = 3; }      // L: 0 в порядке, 1 замечание, 2 проблема, 3 неизвестно

        /// <summary>
        /// Видимая строка виртуального списка процессов: в дереве WPF живут только строки,
        /// попадающие в область прокрутки (плюс одна запасная), и они же переиспользуются при прокрутке.
        /// </summary>
        sealed class TopRowUi
        {
            public Border Line;
            public Grid Grid;
            public TextBlock[] Cells;      // PID, имя, команда, пользователь, память, ЦП%
            public DotSpark Spark;         // «Консоль»: мини-график ЦП
            public ProcessInfo Proc;
        }

        const double TopRowH = 20;                              // высота строки процесса, DIP (одинаковая — нужно для прокрутки)

        Grid _topBox;                                           // «Процесс»: контейнер блока (управление, шапка, прокручиваемый список)
        CappedScroll _procScroll;                               // вертикальная прокрутка списка процессов
        Grid _topRowsHost;                                      // виртуальное полотно строк (высота = все процессы, строки — только видимые)
        readonly List<TopRowUi> _topPool = new List<TopRowUi>();// переиспользуемые видимые строки
        readonly List<ProcessInfo> _topList = new List<ProcessInfo>(); // отфильтрованный и отсортированный замер
        Grid _topHeadGrid;                                      // шапка столбцов (та же ширина столбцов, что у строк)
        double[] _topDefW;                                      // ширины столбцов по умолчанию (0 — растягиваемый столбец)
        double[] _topColW;                                      // ширины, подогнанные пользователем; null — по умолчанию
        string _topColKey;                                      // ключ сохранения ширин столбцов
        string[] _topColTitles;                                 // названия столбцов блока (для автоподбора ширины)
        bool _topConsole;                                       // блок построен в теме «Консоль» (есть колонка мини-графика)
        int _topDragCol = -1;                                   // какой столбец сейчас тянут за границу
        double _topDragX;
        double[] _topDragStart;
        int _topFirstRow = -1;                                  // индекс процесса, привязанного к первой видимой строке
        int _topShownCount;                                     // сколько процессов показано (для счётчика на рамке)
        Border _topBusyPill;                                  // плашка «Обновляю список процессов…» до первого замера
        ProcessInfo[] _topShown;                              // замер, который уже выведен
        TextBox _topFilter;                                   // строка фильтра над списком процессов
        int _topSort;                                         // 0 — ЦП, 1 — ОЗУ, 2 — Диск, 3 — Имя
        bool _topReverse;                                     // обратный порядок
        readonly List<TextBlock> _topSortTexts = new List<TextBlock>();
        TextBlock _topRevText;
        DateTime _healthAt = DateTime.MinValue, _scanAt = DateTime.MinValue;

        // замер процессов для «Процесс» (фон, раз в 5 секунд)
        ProcessSampler _topSampler;
        volatile ProcessInfo[] _topProcs;
        int _topBusy;
        DateTime _topAt = DateTime.MinValue;

        // ------------------------------------------------------------ «Процесс»

        /// <summary>
        /// Блок «Процесс» в консольном стиле: список процессов с PID и загрузкой (ЦП, ОЗУ, диск),
        /// по убыванию ЦП. Выводятся все процессы (без ограничения в 20 строк), список прокручивается
        /// по вертикали, ширину каждого столбца можно менять перетаскиванием границы в шапке.
        /// </summary>
        FrameworkElement BuildTopProcs(bool console = false)
        {
            _topConsole = console;
            var box = new Grid();
            box.Margin = new Thickness(0, 12, 0, 0);
            box.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });       // фильтр/сортировка
            box.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });       // шапка столбцов
            box.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });      // прокручиваемые строки
            _topBox = box;
            _topShown = null;
            _topPool.Clear();
            _topList.Clear();
            _topFirstRow = -1;
            _topShownCount = 0;
            _topTotal = 0;
            _topRowsHost = null;
            _topHeadGrid = null;
            _procScroll = null;
            _topColW = null;
            _topDragCol = -1;

            // строка управления: фильтр по имени/PID, сортировка (ЦП / ОЗУ / Диск / Имя) и направление ↑↓
            var ctl = new StackPanel();
            ctl.Orientation = Orientation.Horizontal;
            ctl.Margin = new Thickness(0, 0, 0, 4);
            TextBlock flab = Small(10, cMid);
            flab.Text = Lang.S("фильтр:", "filter:");
            flab.VerticalAlignment = VerticalAlignment.Center;
            flab.Margin = new Thickness(0, 0, 5, 0);
            ctl.Children.Add(flab);
            _topFilter = MakeFilter(Lang.S("Имя процесса или PID", "Process name or PID"));
            _topFilter.Width = 120;
            _topFilter.Margin = new Thickness(0, 0, 10, 0);
            _topFilter.Padding = new Thickness(4, 1, 4, 1);
            _topFilter.TextChanged += delegate { RefreshTopProcs(); };
            ctl.Children.Add(_topFilter);

            TextBlock slab = Small(10, cMid);
            slab.Text = Lang.S("сорт:", "sort:");
            slab.VerticalAlignment = VerticalAlignment.Center;
            slab.Margin = new Thickness(0, 0, 5, 0);
            ctl.Children.Add(slab);

            _topSortTexts.Clear();
            string[] sortNames = { Lang.S("ЦП", "CPU"), Lang.S("ОЗУ", "RAM"), Lang.S("Имя", "Name"), "PID" };
            for (int i = 0; i < sortNames.Length; i++)
            {
                int idx = i;
                TextBlock st = Small(10.5, cMid);
                st.Text = sortNames[i];
                st.VerticalAlignment = VerticalAlignment.Center;
                st.Margin = new Thickness(0, 0, 8, 0);
                st.Cursor = Cursors.Hand;
                st.MouseLeftButtonUp += delegate { _topSort = idx; MarkTopSort(); RefreshTopProcs(); };
                _topSortTexts.Add(st);
                ctl.Children.Add(st);
            }
            _topRevText = Small(11, cMid);
            _topRevText.Text = "↑";
            _topRevText.VerticalAlignment = VerticalAlignment.Center;
            _topRevText.Cursor = Cursors.Hand;
            _topRevText.MouseLeftButtonUp += delegate { _topReverse = !_topReverse; MarkTopSort(); RefreshTopProcs(); };
            Theme.SetTip(_topRevText, Lang.S("Обратный порядок сортировки", "Reverse sort order"));
            _topRevText.Margin = new Thickness(0, 0, 10, 0);
            ctl.Children.Add(_topRevText);

            // «дерево» открывает вкладку «Процессы» в виде «Дерево»
            TextBlock treeLink = Small(10.5, cMid);
            treeLink.Text = Lang.S("дерево →", "tree →");
            treeLink.VerticalAlignment = VerticalAlignment.Center;
            treeLink.Cursor = Cursors.Hand;
            Theme.SetTip(treeLink, Lang.S("Открыть дерево процессов на вкладке «Процессы»", "Open the process tree on the Processes tab"));
            treeLink.MouseLeftButtonUp += delegate { SetTab(1); ProcSetStyle(2); };
            ctl.Children.Add(treeLink);
            MarkTopSort();
            Grid.SetRow(ctl, 0);
            box.Children.Add(ctl);
            _topCtl = ctl;
            if (console)
            {
                // «Консоль»: сортировка, «обратно» и «дерево» — пункты на рамке; здесь остаётся только поле фильтра,
                // оно появляется по пункту «фильтр»
                slab.Visibility = Visibility.Collapsed;
                treeLink.Visibility = Visibility.Collapsed;
                _topRevText.Visibility = Visibility.Collapsed;
                foreach (TextBlock st in _topSortTexts) st.Visibility = Visibility.Collapsed;
                ctl.Visibility = Visibility.Collapsed;
                _topFilter.Width = 180;
                _topFilter.TextChanged += delegate { TopSegsRefresh(); };
            }

            // колонки: Pid · Program · Command · User · Mem · [график ЦП] · Cpu%
            double[] colW = console ? new double[] { 46, 0, 150, 108, 56, 50, 48 } : new double[] { 46, 0, 150, 108, 60, 48 };      // 1 — звёздная колонка имени программы; 3 — «Пользователь:»
            _topDefW = colW;
            string[] baseCols = { "PID", Lang.S("Программа:", "Program:"), Lang.S("Команда:", "Command:"), Lang.S("Пользователь:", "User:"), Lang.S("Память", "MemB"), "ЦП%" };
            var colTitles = new List<string>();
            for (int i = 0; i < colW.Length; i++)
            {
                if (console && i == 5) colTitles.Add(Lang.S("График", "Graph"));      // мини-график ЦП процесса
                else if (console) colTitles.Add(baseCols[i == 6 ? 5 : i]);
                else colTitles.Add(baseCols[i]);
            }
            var keyTitles = new List<string>();
            keyTitles.Add(console ? "monitor-proc-console" : "monitor-proc");
            for (int i = 0; i < colTitles.Count; i++) keyTitles.Add(colTitles[i]);
            _topColTitles = colTitles.ToArray();
            _topColKey = ColumnStore.KeyOf(keyTitles);
            double[] savedCols = ColumnStore.Get(_topColKey);
            if (savedCols != null && savedCols.Length == colW.Length)
            {
                _topColW = new double[colW.Length];
                for (int i = 0; i < colW.Length; i++) _topColW[i] = Math.Max(TopColMin(i), savedCols[i]);
            }

            var head = new Grid();
            _topHeadGrid = head;
            for (int c = 0; c < colW.Length; c++)
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = TopColLen(c) });
            for (int i = 0; i < colTitles.Count; i++)
            {
                TextBlock h = Small(10.5, cMid);
                h.Text = colTitles[i];
                if (i == 1 || i == 2 || i == 3) h.Margin = new Thickness(8, 0, 4, 0);
                else { h.TextAlignment = TextAlignment.Right; h.Margin = new Thickness(0, 0, 5, 0); }
                h.TextTrimming = TextTrimming.CharacterEllipsis;
                if (console && i == 5) Theme.SetTip(h, Lang.S("Мини-график загрузки ЦП процесса: последние замеры, свежие справа", "Per-process CPU mini-chart: recent samples, newest on the right"));
                Grid.SetColumn(h, i);
                head.Children.Add(h);
            }
            // границы столбцов: видимая вертикальная черта в шапке; наведение и перетаскивание подсвечивают её акцентом
            for (int c = 0; c < colW.Length; c++)
            {
                int ci = c;
                Border hnd = new Border();
                hnd.Width = 9;                                  // широкая зона захвата вокруг самой черты
                hnd.Background = Brushes.Transparent;
                hnd.Cursor = Cursors.SizeWE;
                hnd.HorizontalAlignment = HorizontalAlignment.Right;
                hnd.Margin = new Thickness(0, -2, -4, -2);      // черта ровно по границе столбцов
                var sep = new Border();
                sep.Width = 1;
                sep.Background = Theme.B(Theme.StrokeStrong);
                sep.HorizontalAlignment = HorizontalAlignment.Center;
                hnd.Child = sep;
                Theme.SetTip(hnd, Lang.S("Потяните — изменить ширину столбца (двойной щелчок — по содержимому)",
                                         "Drag to resize the column (double-click to fit content)"));
                hnd.MouseEnter += delegate { if (_topDragCol < 0) TopHandleHot(hnd, true); };
                hnd.MouseLeave += delegate { if (_topDragCol != ci) TopHandleHot(hnd, false); };
                hnd.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { TopColBegin(ci, hnd, e); };
                hnd.MouseMove += delegate(object s, MouseEventArgs e) { TopColMove(ci, hnd, e); };
                hnd.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { TopColEnd(ci, hnd, e); };
                Grid.SetColumn(hnd, c);
                Panel.SetZIndex(hnd, 5);
                head.Children.Add(hnd);
            }
            head.SizeChanged += delegate { ClampTopCols(); };
            var hl = new Border();
            hl.BorderThickness = new Thickness(0, 0, 0, 1);
            hl.BorderBrush = Theme.B(Theme.StrokeSoft);
            hl.Padding = new Thickness(0, 0, 10, 3);      // справа место под полосу прокрутки — колонки шапки и строк совпадают
            hl.Child = head;
            Grid.SetRow(hl, 1);
            box.Children.Add(hl);

            // область строк + плашка ожидания поверх неё: первые данные о процессах приходят
            // через несколько секунд (нужны два замера), чтобы пользователь не смотрел в пустоту
            var rowsHost = new Grid();
            rowsHost.Height = 0;
            rowsHost.VerticalAlignment = VerticalAlignment.Top;
            _topRowsHost = rowsHost;
            var scroller = new CappedScroll();
            _procScroll = scroller;
            scroller.VerticalScrollBarVisibility = ScrollBarVisibility.Visible;
            scroller.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroller.Focusable = false;
            scroller.Cap = Math.Max(120, (_midRow != null ? _midRow.MinHeight : 445) - 70);
            scroller.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), SettingsWindow.ScrollBarStyle());
            scroller.Content = rowsHost;
            scroller.ScrollChanged += delegate(object s, ScrollChangedEventArgs e) { UpdateTopVisible(false); };
            var area = new Grid();
            area.Children.Add(scroller);
            var pill = new Border();
            pill.CornerRadius = new CornerRadius(Theme.GroupRadius + 6);
            pill.Padding = new Thickness(14, 8, 14, 8);
            pill.Background = Theme.B(Theme.Fade(Theme.Surface, 0xEE));
            pill.BorderBrush = Theme.B(Theme.Fade(Theme.Accent, 0x99));
            pill.BorderThickness = new Thickness(1);
            pill.HorizontalAlignment = HorizontalAlignment.Center;
            pill.VerticalAlignment = VerticalAlignment.Center;
            pill.Margin = new Thickness(0, 16, 0, 0);
            pill.IsHitTestVisible = false;
            pill.Visibility = _topProcs == null ? Visibility.Visible : Visibility.Collapsed;
            TextBlock pt = Small(11, cAccent);
            pt.Text = Lang.S("Обновление…", "Refreshing…");        // та же надпись и тот же стиль, что у общей плашки обновления
            pt.TextAlignment = TextAlignment.Center;
            pill.Child = pt;
            _topBusyPill = pill;
            area.Children.Add(pill);
            Grid.SetRow(area, 2);
            box.Children.Add(area);
            return box;
        }

        // ------------------------------------------------------------ строки и столбцы блока процессов

        /// <summary>Минимальная ширина столбца при перетаскивании.</summary>
        double TopColMin(int c)
        {
            if (_topConsole && c == 5) return 24;      // колонка мини-графика ЦП
            if (c == 0) return 34;                     // PID
            if (c == 3) return 100;                    // «Пользователь:» не должен обрезаться
            return 36;
        }

        /// <summary>Ширина столбца для ColumnDefinition: подогнанная пользователем, по умолчанию или «*» (гибкий столбец программы).</summary>
        GridLength TopColLen(int c)
        {
            double w = _topColW != null && c < _topColW.Length ? _topColW[c]
                : (_topDefW != null && c < _topDefW.Length ? _topDefW[c] : 0);
            return w > 0 ? new GridLength(w) : new GridLength(1, GridUnitType.Star);
        }

        void ApplyTopColWidthsAll()
        {
            if (_topHeadGrid != null)
                for (int c = 0; c < _topHeadGrid.ColumnDefinitions.Count; c++)
                    _topHeadGrid.ColumnDefinitions[c].Width = TopColLen(c);
            for (int r = 0; r < _topPool.Count; r++)
            {
                Grid g = _topPool[r].Grid;
                for (int c = 0; c < g.ColumnDefinitions.Count; c++)
                    g.ColumnDefinitions[c].Width = TopColLen(c);
            }
        }

        void SetTopColWidth(int col, double w)
        {
            if (_topHeadGrid != null && col < _topHeadGrid.ColumnDefinitions.Count)
                _topHeadGrid.ColumnDefinitions[col].Width = new GridLength(w);
            for (int r = 0; r < _topPool.Count; r++)
            {
                Grid g = _topPool[r].Grid;
                if (col < g.ColumnDefinitions.Count) g.ColumnDefinitions[col].Width = new GridLength(w);
            }
            if (_topConsole && col == 5)
            {
                // столбец мини-графика расширили: кольца истории процессов тоже расширяем, чтобы график заполнял ширину
                int cap = SparkCapacityForWidth(w - 6);
                foreach (SparkRing ring in _topHist.Values) ring.EnsureCapacity(cap);
            }
        }

        /// <summary>Перед первым перетаскиванием закрепить текущие ширины (включая растянутый столбец программы).</summary>
        void FreezeTopCols()
        {
            if (_topColW != null || _topDefW == null) return;
            var w = new double[_topDefW.Length];
            for (int i = 0; i < w.Length; i++)
            {
                double aw = _topHeadGrid != null && i < _topHeadGrid.ColumnDefinitions.Count
                    ? _topHeadGrid.ColumnDefinitions[i].ActualWidth : 0;
                w[i] = Math.Max(TopColMin(i), aw > 0 ? aw : (_topDefW[i] > 0 ? _topDefW[i] : 80));
            }
            _topColW = w;
            ApplyTopColWidthsAll();
        }

        /// <summary>Подсветка черты-границы столбца: обычная (StrokeStrong) или активная (акцент + мягкая заливка).</summary>
        static void TopHandleHot(Border hnd, bool hot)
        {
            if (hnd == null) return;
            Border sep = hnd.Child as Border;
            if (sep != null) sep.Background = Theme.B(hot ? Theme.Accent : Theme.StrokeStrong);
            hnd.Background = hot ? Theme.B(Theme.BtnHover) : Brushes.Transparent;
        }

        /// <summary>Текст ячейки блока процессов — так же, как его ставит BindTopRow.</summary>
        string TopCellText(ProcessInfo x, int c)
        {
            switch (c)
            {
                case 0: return x.Pids != null && x.Pids.Count > 0 ? x.Pids[0].ToString(Inv) : "—";
                case 1: return (x.Name ?? "") + (x.Count > 1 ? " ×" + x.Count : "");
                case 2: return x.Command.Length > 0 ? x.Command : "—";
                case 3: return x.User.Length > 0 ? x.User : "—";
                case 4: return ShortRamText(x.RamMb);
                case 5: return _topConsole ? "" : string.Format(Inv, "{0:0.0}%", x.Cpu);
                default: return string.Format(Inv, "{0:0.0}%", x.Cpu);
            }
        }

        /// <summary>
        /// Двойной щелчок по границе столбца: ширина по самому широкому значению,
        /// но не уже названия столбца (и не шире оставшегося места в таблице).
        /// </summary>
        void AutoFitTopCol(int col)
        {
            if (_topHeadGrid == null || _topDefW == null || _topColTitles == null) return;
            if (col < 0 || col >= _topDefW.Length) return;
            FreezeTopCols();
            if (_topColW == null || col >= _topColW.Length) return;
            var tf = new Typeface(new FontFamily(Theme.FontUi), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            double dpi = VisualTreeHelper.GetDpi(_topHeadGrid).PixelsPerDip;
            double size = Theme.Fs(10.5);
            var ftc = new FtCache();
            // поля: у левых столбцов (программа, команда, пользователь) 8 слева и 4 справа, у остальных — 5 справа
            bool left = col == 1 || col == 2 || col == 3;
            double pad = left ? 16 : 11;
            double w = ftc.Measure(col < _topColTitles.Length ? _topColTitles[col] : "", size, tf, dpi) + pad;
            var seen = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (ProcessInfo x in _topList)
            {
                string s = TopCellText(x, col);
                if (string.IsNullOrEmpty(s)) continue;
                double tw;
                if (!seen.TryGetValue(s, out tw)) { tw = ftc.Measure(s, size, tf, dpi); seen[s] = tw; }
                if (tw + pad > w) w = tw + pad;
            }
            double minW = TopColMin(col);
            double sum = 0;
            for (int i = 0; i < _topColW.Length; i++) sum += _topColW[i];
            double others = sum - _topColW[col];
            double avail = _topHeadGrid.ActualWidth;
            double maxW = avail <= 0 ? minW + 2000 : Math.Max(minW, avail - others);
            w = Math.Max(minW, Math.Min(maxW, Math.Ceiling(w)));
            _topColW[col] = w;
            SetTopColWidth(col, w);
            if (_topColKey != null) ColumnStore.Set(_topColKey, _topColW);
        }

        void TopColBegin(int col, Border hnd, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
            {
                // двойной щелчок по границе — подогнать столбец по содержимому
                AutoFitTopCol(col);
                e.Handled = true;
                return;
            }
            if (e.LeftButton != MouseButtonState.Pressed) return;
            FreezeTopCols();
            if (_topColW == null) return;
            _topDragCol = col;
            _topDragX = e.GetPosition(_topHeadGrid).X;
            _topDragStart = (double[])_topColW.Clone();
            TopHandleHot(hnd, true);
            hnd.CaptureMouse();
            e.Handled = true;
        }

        void TopColMove(int col, Border hnd, MouseEventArgs e)
        {
            if (_topDragCol != col || !hnd.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed) return;
            double x = e.GetPosition(_topHeadGrid).X;
            double dx = x - _topDragX;
            double minW = TopColMin(col);
            double sum = 0;
            for (int i = 0; i < _topDragStart.Length; i++) sum += _topDragStart[i];
            double others = sum - _topDragStart[col];
            double avail = _topHeadGrid != null ? _topHeadGrid.ActualWidth : double.PositiveInfinity;
            double maxW = double.IsInfinity(avail) || avail <= 0 ? minW + 2000 : Math.Max(minW, avail - others);
            double w = Math.Max(minW, Math.Min(maxW, _topDragStart[col] + dx));
            _topColW[col] = w;
            SetTopColWidth(col, w);
            e.Handled = true;
        }

        void TopColEnd(int col, Border hnd, MouseButtonEventArgs e)
        {
            if (_topDragCol != col) return;
            _topDragCol = -1;
            if (hnd.IsMouseCaptured) hnd.ReleaseMouseCapture();
            TopHandleHot(hnd, hnd.IsMouseOver);
            if (_topColW != null && _topColKey != null) ColumnStore.Set(_topColKey, _topColW);
            e.Handled = true;
        }

        /// <summary>Окно сузили — сжать подогнанные столбцы, чтобы правые не обрезались.</summary>
        void ClampTopCols()
        {
            if (_topColW == null || _topHeadGrid == null || _topDragCol >= 0) return;
            double avail = _topHeadGrid.ActualWidth;
            if (avail <= 10) return;
            double sum = 0;
            for (int i = 0; i < _topColW.Length; i++) sum += _topColW[i];
            if (sum <= avail + 0.5) return;
            double k = avail / sum;
            for (int i = 0; i < _topColW.Length; i++)
                _topColW[i] = Math.Max(TopColMin(i), Math.Floor(_topColW[i] * k));
            ApplyTopColWidthsAll();
        }

        /// <summary>Создать строку пула: в дереве WPF — только видимые строки, остальные процессы в модели списка.</summary>
        TopRowUi CreateTopPoolRow()
        {
            bool console = _topConsole;
            int ncols = _topDefW.Length;
            var g = new Grid();
            for (int c = 0; c < ncols; c++)
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = TopColLen(c) });
            var cells = new TextBlock[6];
            for (int c = 0; c < 6; c++)
            {
                bool left = c == 1 || c == 2 || c == 3;
                TextBlock tb = Small(10.5, c == 1 ? (console ? cAccent : cLabel) : (c == 2 || c == 3) ? cMid : cHi);
                tb.VerticalAlignment = VerticalAlignment.Center;
                if (left)
                {
                    tb.TextTrimming = TextTrimming.CharacterEllipsis;
                    tb.Margin = new Thickness(8, 0, 4, 0);
                }
                else tb.TextAlignment = TextAlignment.Right;
                Grid.SetColumn(tb, console && c == 5 ? 6 : c);
                g.Children.Add(tb);
                cells[c] = tb;
            }
            DotSpark spark = null;
            if (console)
            {
                spark = new DotSpark();
                spark.Height = 10;
                spark.Margin = new Thickness(6, 0, 0, 0);
                Grid.SetColumn(spark, 5);
                g.Children.Add(spark);
            }
            var line = new Border();
            line.BorderThickness = console ? new Thickness(0) : new Thickness(0, 0, 0, 1);      // в «Консоли» строки без разделителей
            line.BorderBrush = Theme.B(Theme.StrokeSoft);
            line.Padding = new Thickness(0, 1.5, 0, 1.5);
            line.Height = TopRowH;
            line.Background = Brushes.Transparent;
            line.Cursor = Cursors.Hand;
            line.Child = g;
            line.VerticalAlignment = VerticalAlignment.Top;
            line.Visibility = Visibility.Collapsed;
            line.MouseEnter += delegate { if (line.Tag == null) line.Background = Theme.B(Theme.StrokeSoft); };
            line.MouseLeave += delegate { if (line.Tag == null) line.Background = Brushes.Transparent; };
            line.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                string name = cells[1].Tag as string;
                if (string.IsNullOrEmpty(name)) return;
                if (console)
                {
                    // «Консоль»: клик выбирает строку (для «подробнее» / «завершить»), двойной клик — во вкладку «Процессы»
                    _topSel = name;
                    MarkTopSel();
                    TopSegsRefresh();
                    return;
                }
                SetTab(1);
                if (_procFilter != null) _procFilter.Text = name;
            };
            if (console)
                line.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                {
                    if (e.ClickCount < 2) return;
                    e.Handled = true;
                    string name = cells[1].Tag as string;
                    if (string.IsNullOrEmpty(name)) return;
                    _topSel = name;
                    TopOpenSel();
                };
            var ui = new TopRowUi { Line = line, Grid = g, Cells = cells, Spark = spark };
            _topRowsHost.Children.Add(line);
            _topPool.Add(ui);
            return ui;
        }

        /// <summary>Заполнить строку пула данными процесса.</summary>
        void BindTopRow(TopRowUi r, ProcessInfo x)
        {
            r.Proc = x;
            TextBlock[] c = r.Cells;
            string name = x.Name ?? "";
            SetText(c[0], x.Pids != null && x.Pids.Count > 0 ? x.Pids[0].ToString(Inv) : "—");
            c[1].Tag = name;
            SetText(c[1], name + (x.Count > 1 ? " ×" + x.Count : ""));
            SetText(c[2], x.Command.Length > 0 ? x.Command : "—");
            if ((c[2].Tag as string) != x.Command)
            {
                c[2].Tag = x.Command;
                if (x.Command.Length > 0) Theme.SetTip(c[2], x.Command);
            }
            SetText(c[3], x.User.Length > 0 ? x.User : "—");
            SetText(c[4], ShortRamText(x.RamMb));
            SetText(c[5], string.Format(Inv, "{0:0.0}%", x.Cpu));
            string col = SeverityColor(x.Cpu, cHi);
            if ((c[5].Tag as string) != col) { c[5].Tag = col; c[5].Foreground = Theme.B(col); }
            if (r.Spark != null) TopSparkSet(r.Spark, name);
            bool sel = !string.IsNullOrEmpty(_topSel) && string.Equals(name, _topSel, StringComparison.OrdinalIgnoreCase);
            r.Line.Tag = sel ? "sel" : null;
            Brush bg = sel ? Theme.B(Theme.SurfaceActive)
                : (r.Line.IsMouseOver ? Theme.B(Theme.StrokeSoft) : Brushes.Transparent);
            if (!ReferenceEquals(r.Line.Background, bg)) r.Line.Background = bg;
        }

        /// <summary>
        /// Виртуализация списка процессов: в полотне высотой «все процессы × высота строки» живут
        /// только строки пула, попадающие в область прокрутки; при прокрутке и новых замерах они перепривязываются.
        /// </summary>
        void UpdateTopVisible(bool force)
        {
            if (_topRowsHost == null || _procScroll == null) return;
            int n = _topList.Count;
            double totalH = n * TopRowH;
            if (Math.Abs(_topRowsHost.Height - totalH) > 0.5) _topRowsHost.Height = totalH;

            double vh = _procScroll.ViewportHeight;
            if (vh <= 1) vh = _procScroll.ActualHeight > 20 ? _procScroll.ActualHeight : 380;
            double off = _procScroll.VerticalOffset;
            if (off < 0) off = 0;
            int first = (int)Math.Floor(off / TopRowH);
            if (first < 0) first = 0;
            if (first > n) first = n;
            int need = (int)Math.Ceiling(vh / TopRowH) + 1;
            if (need < 1) need = 1;
            if (need > n) need = n;

            while (_topPool.Count < need) CreateTopPoolRow();
            bool rebind = force || first != _topFirstRow;
            for (int k = 0; k < _topPool.Count; k++)
            {
                TopRowUi r = _topPool[k];
                int idx = first + k;
                if (k >= need || idx >= n)
                {
                    if (r.Line.Visibility != Visibility.Collapsed) r.Line.Visibility = Visibility.Collapsed;
                    r.Proc = null;
                    continue;
                }
                ProcessInfo x = _topList[idx];
                if (rebind || !ReferenceEquals(r.Proc, x)) BindTopRow(r, x);
                double top = idx * TopRowH;
                if (r.Line.Margin.Top != top) r.Line.Margin = new Thickness(0, top, 0, 0);
                if (r.Line.Visibility != Visibility.Visible) r.Line.Visibility = Visibility.Visible;
            }
            _topFirstRow = first;
        }

        static string RamText(double mb)
        {
            return mb >= 1024 ? string.Format(Inv, "{0:0.0} {1}", mb / 1024.0, Lang.S("ГБ", "GB")) : string.Format(Inv, "{0:0} {1}", mb, Lang.S("МБ", "MB"));
        }

        /// <summary>Замер процессов для блока «Процесс»: раз в 5 секунд в фоне, пока окно открыто.</summary>
        void SampleTopProcs()
        {
            if ((DateTime.UtcNow - _topAt).TotalMilliseconds < Math.Max(100, Prefs.UpdateMs)) return;
            if (System.Threading.Interlocked.CompareExchange(ref _topBusy, 1, 0) != 0) return;
            _topAt = DateTime.UtcNow;
            ProcessSampler sampler = _topSampler;
            if (sampler == null) { sampler = new ProcessSampler(); _topSampler = sampler; }
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    ProcessInfo[] res = sampler.Sample();
                    if (sampler.Samples >= 2) _topProcs = res;      // загрузка ЦП осмысленна со второго замера
                }
                catch { }
                finally { _topBusy = 0; }
            });
        }

        /// <summary>Обновляет «Процесс» по последнему замеру процессов (раз в 5 секунд).</summary>
        void UpdateTopProcs()
        {
            SampleTopProcs();
            ApplyTopProcs(false);
        }

        /// <summary>Пересортировать/перефильтровать уже полученный замер (после ввода фильтра или смены сортировки).</summary>
        void RefreshTopProcs()
        {
            ApplyTopProcs(true);
        }

        /// <summary>Подсветить активный пункт сортировки и направление.</summary>
        void MarkTopSort()
        {
            for (int i = 0; i < _topSortTexts.Count; i++)
            {
                bool on = i == _topSort;
                _topSortTexts[i].Foreground = Theme.B(on ? cAccent : cMid);
                _topSortTexts[i].FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            }
            if (_topRevText != null) _topRevText.Text = _topReverse ? "↓" : "↑";
        }

        void ApplyTopProcs(bool force)
        {
            ProcessInfo[] p = _topProcs;
            if (_topBox == null || p == null) return;
            if (_topBusyPill != null) _topBusyPill.Visibility = Visibility.Collapsed;
            if (!force && ReferenceEquals(p, _topShown)) return;
            if (!ReferenceEquals(p, _topShown) && _topConsole) TopHistAdd(p);      // новый замер — в мини-графики
            _topShown = p;
            string f = _topFilter != null ? (_topFilter.Text ?? "").Trim() : "";
            _topList.Clear();
            for (int i = 0; i < p.Length; i++)
            {
                string n = p[i].Name;
                if (n == "Idle" || n == "System" || n == "Memory Compression" || n == "Registry") continue;
                if (f.Length > 0)
                {
                    bool hit = n.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!hit && p[i].Pids != null) foreach (int pid in p[i].Pids) if (pid.ToString(Inv) == f) { hit = true; break; }
                    if (!hit) continue;
                }
                _topList.Add(p[i]);
            }
            int sort = _topSort;
            bool rev = _topReverse;
            _topList.Sort(delegate(ProcessInfo a, ProcessInfo b)
            {
                int c;
                if (sort == 1) c = b.RamMb.CompareTo(a.RamMb);
                else if (sort == 2) c = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                else if (sort == 3)
                {
                    int pa = a.Pids != null && a.Pids.Count > 0 ? a.Pids[0] : 0, pb = b.Pids != null && b.Pids.Count > 0 ? b.Pids[0] : 0;
                    c = pa.CompareTo(pb);
                }
                else c = Math.Round(b.Cpu, 1).CompareTo(Math.Round(a.Cpu, 1));
                if (c == 0 && sort != 2) c = b.RamMb.CompareTo(a.RamMb);
                if (c == 0 && sort == 2) c = b.Cpu.CompareTo(a.Cpu);
                return rev ? -c : c;
            });
            _topTotal = _topList.Count;
            _topShownCount = _topList.Count;
            _topFirstRow = -1;
            UpdateTopVisible(true);
            if (_topConsole)
            {
                MarkTopSel();
                TopSegsRefresh();
            }
        }

        /// <summary>Память коротко: 576M / 1.2G.</summary>
        static string ShortRamText(double mb)
        {
            return mb >= 1024 ? string.Format(Inv, "{0:0.0}G", mb / 1024.0) : string.Format(Inv, "{0:0}M", mb);
        }

        Border PillBtn(string text, Action click, out TextBlock label)
        {
            TextBlock t = Small(10.5, cLabel);
            t.Text = text;
            t.VerticalAlignment = VerticalAlignment.Center;
            t.Padding = new Thickness(0, 0, 2, 0);      // запас справа: при дробном масштабе экрана последняя буква иначе обрезается
            label = t;

            var b = new Border();
            b.CornerRadius = new CornerRadius(Theme.RadiusPill);
            b.Padding = new Thickness(Theme.PillPadX, 3, Theme.PillPadX, 3);
            b.Margin = new Thickness(0, 0, 6, 4);
            b.BorderThickness = new Thickness(1);
            b.BorderBrush = Theme.B(cEdge);
            b.Background = Theme.B(Theme.StrokeSoft);
            b.Cursor = Cursors.Hand;
            b.Child = t;
            b.MouseEnter += delegate { b.Background = Theme.B(Theme.BtnHover); t.Foreground = Theme.B(cHi); };
            b.MouseLeave += delegate { b.Background = Theme.B(Theme.StrokeSoft); t.Foreground = Theme.B(cLabel); };
            b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; click(); };
            return b;
        }

        /// <summary>Фоновые проверки для чек-листа: журнал событий, автозагрузка, обновления, состояние дисков.</summary>
        void StartHealthScans()
        {
            try
            {
                _scanAt = DateTime.Now;
                if ((DateTime.Now - WinEvents.Checked).TotalMinutes > 5) WinEvents.Run(null);
                if ((DateTime.Now - Autostart.Checked).TotalMinutes > 5) Autostart.Run(null);
                if (Updates.Checked == DateTime.MinValue) Updates.Run(null);       // долго и по сети: один раз за запуск
                DiskHealth.Ensure(null);
            }
            catch (Exception ex) { ErrorLog.Write("dashboard scans", ex); }
        }

        /// <summary>Подсказка к строке «Обновления»: что именно доступно (Windows, драйверы, программы) и когда проверяли.</summary>
        static string UpdatesTip()
        {
            if (Updates.Checked == DateTime.MinValue) return null;
            var sb = new System.Text.StringBuilder();
            AddTipList(sb, "Windows", WithSizes(Updates.WinTitles, Updates.WinSizes));
            AddTipList(sb, Lang.S("Драйверы (необязательные)", "Drivers (optional)"), WithSizes(Updates.WinDrivers, Updates.WinDriverSizes));
            var apps = new List<string>();
            foreach (AppUpdate u in Updates.Apps) apps.Add(u.Name + "  " + u.Version + " → " + u.Available);
            AddTipList(sb, Lang.S("Программы", "Apps"), apps);
            if (Updates.WinError.Length > 0) sb.AppendLine("Windows: " + Updates.WinError);
            if (Updates.AppError.Length > 0) sb.AppendLine(Lang.S("Программы: ", "Apps: ") + Updates.AppError);
            if (sb.Length == 0) sb.AppendLine(Lang.S("Доступных обновлений нет", "No updates available"));
            sb.Append(Lang.S("Проверено в ", "Checked at ") + Updates.Checked.ToString("HH:mm"));
            return sb.ToString();
        }

        static List<string> WithSizes(List<string> titles, List<long> sizes)
        {
            var l = new List<string>();
            for (int k = 0; k < titles.Count; k++)
                l.Add(titles[k] + (k < sizes.Count && sizes[k] > 0 ? "  (" + DiskMap.Fmt(sizes[k]) + ")" : ""));
            return l;
        }

        static void AddTipList(System.Text.StringBuilder sb, string title, List<string> items)
        {
            if (items.Count == 0) return;
            sb.AppendLine(title + ": " + items.Count);
            for (int k = 0; k < items.Count && k < 10; k++) sb.AppendLine("  • " + items[k]);
            if (items.Count > 10) sb.AppendLine("  … " + Lang.S("и ещё ", "and ") + (items.Count - 10));
        }

        static HVal H(string v, int l)
        {
            var h = new HVal();
            h.V = v;
            h.L = l;
            return h;
        }

        HVal[] ComputeHealth()
        {
            var r = new HVal[11];

            // 0. обновления
            if (Updates.Installing) r[0] = H(Lang.S("идёт установка…", "installing…"), 3);
            else if (Updates.Checked == DateTime.MinValue)
                r[0] = H(Updates.Busy ? Lang.S("идёт поиск обновлений…", "searching for updates…") : Lang.S("не проверялись", "not checked"), 3);
            else
            {
                int w = Updates.WinTitles.Count + Updates.WinDrivers.Count, a = Updates.Apps.Count;
                if (w == 0 && a == 0)
                    r[0] = Updates.WinError.Length > 0 ? H(Lang.S("не удалось проверить", "check failed"), 3) : H(Lang.S("всё актуально", "up to date"), 0);
                else
                {
                    long sz = 0;
                    foreach (long x in Updates.WinSizes) sz += x;
                    foreach (long x in Updates.WinDriverSizes) sz += x;
                    string t = w > 0 ? "Windows: " + w + (sz > 0 ? " (" + DiskMap.Fmt(sz) + ")" : "") : "";
                    if (a > 0) t += (t.Length > 0 ? ", " : "") + Lang.S("программы: ", "apps: ") + a;
                    r[0] = H(t, w > 0 ? 1 : 0);
                }
            }

            // 1. свободное место: самый заполненный из постоянных дисков
            double worst = 101;
            string wtxt = "";
            try
            {
                foreach (DriveInfo d in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (d.DriveType != DriveType.Fixed || !d.IsReady || d.TotalSize <= 0) continue;
                        double pct = d.AvailableFreeSpace * 100.0 / d.TotalSize;
                        if (pct >= worst) continue;
                        worst = pct;
                        wtxt = d.Name.TrimEnd('\\') + "  " + (d.AvailableFreeSpace / 1073741824.0).ToString("0") + Lang.S(" ГБ", " GB")
                            + " (" + pct.ToString("0") + "%)";
                    }
                    catch { }
                }
            }
            catch { }
            r[1] = worst > 100 ? H(Lang.S("нет данных", "no data"), 3) : H(wtxt, worst < 10 ? 2 : worst < 20 ? 1 : 0);

            // 2. состояние дисков по данным хранилища Windows
            bool any = false, bad = false;
            string badTxt = "";
            for (int i = 0; i < 16; i++)
            {
                string g = DiskHealth.Get(i);
                if (g.Length == 0) continue;
                any = true;
                if (DiskHealth.NeedsAttention(i)) { bad = true; badTxt = Lang.S("диск ", "disk ") + i + ": " + g; }
            }
            r[2] = !any ? H(Lang.S("нет данных", "no data"), 3) : bad ? H(badTxt, 2) : H(Lang.S("исправны", "healthy"), 0);

            // 3. автозагрузка
            if (Autostart.Checked == DateTime.MinValue)
                r[3] = H(Autostart.Busy ? Lang.S("проверяется…", "checking…") : Lang.S("не проверялась", "not checked"), 3);
            else
            {
                int on = 0, heavy = 0;
                foreach (StartupItem it in Autostart.Items)
                {
                    if (!it.Enabled || it.IsSelf) continue;
                    on++;
                    if (it.Impact >= 3) heavy++;
                }
                r[3] = H(on + (heavy > 0 ? "  ·  " + Lang.S("тяжёлых: ", "heavy: ") + heavy : ""), heavy >= 2 ? 1 : 0);
            }

            // 4. ошибки системы за сутки
            if (WinEvents.Checked == DateTime.MinValue)
                r[4] = H(WinEvents.Busy ? Lang.S("проверяются…", "checking…") : Lang.S("не проверялись", "not checked"), 3);
            else
            {
                DateTime since = DateTime.Now.AddHours(-24);
                int n = 0;
                bool crit = false;
                foreach (WinEvent e in WinEvents.Items)
                {
                    if (e.Time < since) continue;
                    n++;
                    if (e.Cat == WinEvents.CatReboot || e.Cat == WinEvents.CatHardware) crit = true;
                }
                r[4] = n == 0 ? H(Lang.S("нет за сутки", "none in 24 h"), 0) : H(Lang.S("за сутки: ", "in 24 h: ") + n, crit ? 2 : 1);
            }

            // 5. время работы без перезагрузки
            TimeSpan up = TimeSpan.FromMilliseconds((double)GetTickCount64());
            string ut = up.Days > 0
                ? up.Days + Lang.S(" д ", " d ") + up.Hours + Lang.S(" ч", " h")
                : up.Hours + Lang.S(" ч ", " h ") + up.Minutes + Lang.S(" мин", " min");
            r[5] = H(ut, up.TotalDays > 14 ? 1 : 0);

            // 6. подозрения на утечку памяти
            List<MemoryGrowth> sus = MemoryWatch.Suspects();
            r[6] = sus.Count == 0
                ? H(Lang.S("не замечено", "none"), 0)
                : H(sus[0].Name + " +" + sus[0].GrowthMb.ToString("0") + Lang.S(" МБ", " MB") + (sus.Count > 1 ? "  (+" + (sus.Count - 1) + ")" : ""), 1);

            // 7. ожидает перезагрузки (обновления, обслуживание компонентов, отложенное переименование файлов)
            bool pending = false;
            try { pending = PcInfo.PendingReboot(); } catch { }
            r[7] = pending ? H(Lang.S("да, требуется перезагрузка", "yes, restart required"), 1) : H(Lang.S("нет", "no"), 0);

            // 8. защита: брандмауэр и антивирус одной строкой (подробно — в «Проверке безопасности»)
            string prot = "";
            int psev = 3;
            try { psev = PcInfo.ProtectionBrief(out prot); } catch { }
            r[8] = H(prot.Length > 0 ? prot : Lang.S("нет данных", "no data"), psev);

            // 9. температура процессора (ACPI-датчик Windows; на части машин его нет)
            int temp = CpuTemp.Cached();
            r[9] = temp < 0 ? H(Lang.S("датчик недоступен", "sensor unavailable"), 0)
                : temp >= 90 ? H(temp + " °C  ·  " + Lang.S("перегрев", "overheating"), 2)
                : temp >= 80 ? H(temp + " °C  ·  " + Lang.S("горячо", "hot"), 1)
                : H(temp + " °C", 0);

            // 10. батарея (для ноутбуков; на настольных ПК — «нет батареи»)
            try
            {
                var ps = System.Windows.Forms.SystemInformation.PowerStatus;
                bool noBat = (ps.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) != 0;
                float bp = ps.BatteryLifePercent;
                if (noBat || bp < 0 || bp > 1.0f) r[10] = H(Lang.S("нет батареи", "no battery"), 0);
                else
                {
                    int pct = (int)Math.Round(bp * 100);
                    bool charging = (ps.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.Charging) != 0;
                    string st = charging ? Lang.S("заряжается", "charging")
                        : ps.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online ? Lang.S("от сети", "on AC") : Lang.S("от батареи", "on battery");
                    r[10] = H(pct + "% · " + st, pct <= 10 ? 2 : pct <= 20 ? 1 : 0);
                }
            }
            catch { r[10] = H(Lang.S("нет данных", "no data"), 0); }
            return r;
        }

        // ------------------------------------------------------------ «Диагностика → Проверки → Состояние ПК» (режим 16)
        // Чек-лист переехал с вкладки «Мониторинг», где теперь консольная раскладка: те же проверки (теперь их 11)
        // таблицей. Данные берутся из ComputeHealth и фоновых сканов; двойной щелчок по строке открывает раздел-владелец.

        static string[] HealthCheckNames()
        {
            return new string[]
            {
                Lang.S("Обновления", "Updates"), Lang.S("Свободное место", "Free space"), Lang.S("Состояние дисков", "Disk health"),
                Lang.S("Автозагрузка", "Startup items"), Lang.S("Ошибки системы", "System errors"),
                Lang.S("Время работы", "Uptime"), Lang.S("Утечки памяти", "Memory leaks"),
                Lang.S("Ожидает перезагрузки", "Restart pending"), Lang.S("Защита", "Protection"),
                Lang.S("Температура", "Temperature"), Lang.S("Батарея", "Battery")
            };
        }

        List<PcRow> DxHealthRows()
        {
            if ((DateTime.Now - _scanAt).TotalMinutes > 5) StartHealthScans();
            HVal[] v = ComputeHealth();
            string[] names = HealthCheckNames();
            var l = new List<PcRow>();
            for (int i = 0; i < v.Length && i < names.Length; i++)
            {
                var r = new PcRow();
                r.Count = i;
                r.Name = names[i];
                r.Detail = v[i].V;
                r.Severity = v[i].L;
                r.Kind = v[i].L == 0 ? "[ OK ]" : v[i].L == 1 ? "[WARN]" : v[i].L == 2 ? "[FAIL]" : "[ .. ]";
                r.Hint = i == 0 ? (UpdatesTip() ?? "") : "";
                l.Add(r);
            }
            return l;
        }

        /// <summary>Двойной щелчок по строке чек-листа открывает раздел, который отвечает за эту проверку.</summary>
        void DxHealthOpen(object o)
        {
            PcRow r = o as PcRow;
            if (r == null) return;
            switch (r.Count)
            {
                case 0: OpenDiagMode(12); break;        // Обновления
                case 1:
                case 2: OpenDiagMode(9); break;         // Диски → Здоровье дисков
                case 3: SetTab(3); break;               // Автозагрузка
                case 4: OpenDiagMode(0); break;         // Журналы → Ошибки и предупреждения
                case 6: SetTab(1); break;               // Процессы (подозрительный рост памяти выделен стрелкой)
                case 8: OpenDiagMode(DxMode.Security); break;   // Проверки → Проверка безопасности
                case 9: SetTab(0); break;               // Мониторинг
                case 10: SetTab(TabEnergy); break;      // Батарея
            }
        }

        string DxHealthStatus()
        {
            HVal[] v = ComputeHealth();
            int ok = 0, warn = 0, bad = 0, unk = 0;
            for (int i = 0; i < v.Length; i++)
            {
                if (v[i].L == 3) unk++;
                else if (v[i].L == 0) ok++;
                else if (v[i].L == 1) warn++;
                else bad++;
            }
            if (unk >= v.Length) return Lang.S("Данные ещё собираются…", "Collecting data…");
            string s = Lang.S("в порядке: ", "OK: ") + ok + Lang.S(" из ", " of ") + (v.Length - unk);
            if (warn > 0) s += Lang.S(" · замечаний: ", " · attention: ") + warn;
            if (bad > 0) s += Lang.S(" · проблем: ", " · problems: ") + bad;
            if (unk > 0) s += Lang.S(" · проверяется: ", " · checking: ") + unk;
            return s;
        }
    }
}
