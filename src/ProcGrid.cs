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
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SysWidget
{
    /// <summary>Строка таблицы: процесс, группа одноимённых процессов или узел дерева.</summary>
    public sealed class ProcItem
    {
        public ProcRow R;
        public int Level;       // глубина вложенности (для групп и дерева)
        public int Kids;        // сколько у строки дочерних (0 — стрелки нет)
        public bool Open;       // раскрыта
        public bool Group;      // строка-группа одноимённых процессов
        public string Key;      // «p:номер» или «g:имя» — по нему помним выбор и раскрытие
    }

    /// <summary>
    /// Таблица процессов в духе AnVir Task Manager: плотные строки, много столбцов, цветная полоса «Риск».
    /// Рисуется вручную и только видимые строки — на сотнях процессов это дешевле набора WPF-элементов.
    /// Три вида: список, группы одноимённых процессов и дерево по родителям. Сортировка по клику на заголовок,
    /// ширину столбцов тянут за границу заголовка, выбор — мышью и стрелками.
    /// </summary>
    public sealed class ProcGrid : FrameworkElement
    {
        public const double RowH = 20, HeadH = 24, Indent = 14;

        sealed class Col
        {
            public string Title;
            public double Width, Min;
            public bool Right, Flex;
        }

        readonly Col[] _cols;
        readonly List<ProcRow> _all = new List<ProcRow>();
        readonly List<ProcItem> _view = new List<ProcItem>();
        readonly HashSet<string> _openGroups = new HashSet<string>();      // раскрытые группы (по умолчанию свёрнуты)
        readonly HashSet<string> _closedNodes = new HashSet<string>();     // свёрнутые узлы дерева (по умолчанию раскрыты)
        int _sortCol = 2;
        bool _desc = true;
        string _filter = "";
        int _mode;                       // 0 — все, 1 — приложения (с окном), 2 — не системные (файл вне папки Windows)
        int _style;                      // 0 — список, 1 — группы одноимённых, 2 — дерево
        string _selKey = "";
        int _hoverRow = -1;
        double _vOff, _hOff;
        int _resizeCol = -1;
        double _resizeStartX, _resizeStartW;
        bool _manual;                   // ширины подогнаны вручную: «гибкий» столбец больше не занимает остаток
        string _key = "";               // ключ для запоминания ширин (названия столбцов)
        double[] _defW;                 // ширины по умолчанию

        readonly Typeface _tf, _tfBold;
        readonly Brush _bHi, _bMid, _bLabel, _bAccent, _bOk, _bWarn, _bOrange, _bSel, _bHover, _bZebra, _bGrid, _bHead;
        readonly Pen _penGrid;

        public event Action ScrollChanged;
        public event Action SelectionChanged;
        public event Action ViewChanged;
        public event Action<ProcRow> ContextRequested;
        public event Action<ProcRow> DeleteRequested;
        public event Action<ProcRow> RowActivated;

        public ProcGrid()
        {
            _cols = new Col[]
            {
                new Col { Title = Lang.S("Процесс", "Process"), Width = 250, Min = 70 },
                new Col { Title = Lang.S("Продукт", "Product"), Width = 210, Min = 70 },
                new Col { Title = Lang.S("Риск", "Risk"), Width = 78, Min = 50 },
                new Col { Title = Lang.S("Автозапуск", "Autostart"), Width = 220, Min = 70 },
                new Col { Title = Lang.S("ЦП %", "CPU %"), Width = 58, Min = 44, Right = true },
                new Col { Title = Lang.S("Память", "Memory"), Width = 82, Min = 50, Right = true },
                new Col { Title = Lang.S("Диск МБ/с", "Disk MB/s"), Width = 80, Min = 50, Right = true },
                new Col { Title = Lang.S("Сеть", "Net"), Width = 52, Min = 40, Right = true },
                new Col { Title = Lang.S("Трафик", "Traffic"), Width = 86, Min = 50, Right = true },
                new Col { Title = "PID", Width = 58, Min = 40, Right = true },
                new Col { Title = Lang.S("Компания", "Company"), Width = 150, Min = 60 },
                new Col { Title = Lang.S("Исполняемый файл", "Executable"), Width = 300, Min = 120, Flex = true }
            };
            InitWidths();
            _tf = new Typeface(new FontFamily(Theme.FontUi), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            _tfBold = new Typeface(new FontFamily(Theme.FontUi), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            _bHi = Theme.B(Theme.TextHi);
            _bMid = Theme.B(Theme.TextMid);
            _bLabel = Theme.B(Theme.TextLabel);
            _bAccent = Theme.B(Theme.Accent);
            _bOk = Theme.B(Theme.OkColor);
            _bWarn = Theme.B(Theme.WarnColor);
            _bOrange = Theme.B(Theme.BattMidColor);
            _bSel = Theme.B(Theme.Fade(Theme.Accent, 0x45));
            _bHover = Theme.B(Theme.BtnHover);
            _bZebra = Theme.B(Theme.Fade(Theme.TextHi, 0x07));
            _bGrid = Theme.B(Theme.StrokeSoft);
            _bHead = Theme.B(Theme.Surface);
            _penGrid = new Pen(Theme.B(Theme.Stroke), 1);
            _penGrid.Freeze();
            Focusable = true;
            FocusVisualStyle = null;
            ClipToBounds = true;
            Cursor = Cursors.Arrow;
            _hoverRect = new System.Windows.Shapes.Rectangle();
            _hoverRect.Fill = _bHover;
            _hoverRect.IsHitTestVisible = false;
            _hoverRect.Visibility = Visibility.Collapsed;
            _hoverRect.RenderTransform = _hoverShift;
            AddVisualChild(_hoverRect);
            IsVisibleChanged += delegate
            {
                if (IsVisible && IsMouseOver) UpdateHoverBar();
                else SetHover(-1);
            };
            Unloaded += delegate { SetHover(-1); };
        }

        // Подсветка строки под курсором — отдельный лёгкий слой-элемент: при движении мыши двигается только он,
        // а не вся таблица (сотни ячеек с текстом). Обычный WPF-элемент, как строки в списке «Мониторинга».
        readonly System.Windows.Shapes.Rectangle _hoverRect;
        readonly TranslateTransform _hoverShift = new TranslateTransform();

        protected override int VisualChildrenCount { get { return 1; } }

        protected override Visual GetVisualChild(int index)
        {
            if (index != 0) throw new ArgumentOutOfRangeException("index");
            return _hoverRect;
        }

        void SetHover(int row)
        {
            if (row == _hoverRow) return;
            _hoverRow = row;
            UpdateHoverBar();
        }

        void UpdateHoverBar()
        {
            if (_hoverRect == null) return;
            if (_hoverRow < 0 || _hoverRow >= _view.Count || _view[_hoverRow].Key == _selKey)
            {
                if (_hoverRect.Visibility != Visibility.Collapsed) _hoverRect.Visibility = Visibility.Collapsed;
                return;
            }
            double top = Math.Max(HeadH, HeadH + _hoverRow * RowH - _vOff);
            double bottom = Math.Min(ActualHeight, HeadH + (_hoverRow + 1) * RowH - _vOff);
            if (bottom <= top)
            {
                if (_hoverRect.Visibility != Visibility.Collapsed) _hoverRect.Visibility = Visibility.Collapsed;
                return;
            }
            _hoverShift.Y = top;
            if (_hoverRect.Visibility != Visibility.Visible) _hoverRect.Visibility = Visibility.Visible;
        }

        /// <summary>После прокрутки/перестройки вернуть подсветку на строку под курсором.</summary>
        void RefreshHoverAfterScroll()
        {
            if (IsMouseOver) _hoverRow = RowAt(Mouse.GetPosition(this).Y);
            UpdateHoverBar();
        }

        // ------------------------------------------------------------ данные

        public int ViewCount { get { return _view.Count; } }

        /// <summary>Видимые строки как текст (с учётом вида, фильтра и сортировки): первая строка — заголовки.</summary>
        public string[][] ExportText()
        {
            var res = new List<string[]>();
            var head = new string[_cols.Length];
            for (int i = 0; i < _cols.Length; i++) head[i] = _cols[i].Title;
            res.Add(head);
            var ic = CultureInfo.InvariantCulture;
            foreach (ProcItem it in _view)
            {
                ProcRow r = it.R;
                var row = new string[_cols.Length];
                row[0] = new string(' ', it.Level * 2) + r.Name;
                row[1] = r.Product ?? "";
                row[2] = r.Risk + "%";
                row[3] = r.Autostart ?? "";
                row[4] = r.Cpu < 0 ? "" : r.Cpu.ToString("0.0", ic);
                row[5] = r.WsMb.ToString("0", ic) + " MB";
                row[6] = r.IoMBs < 0 ? "" : r.IoMBs.ToString("0.0", ic);
                row[7] = r.Conns.ToString(ic);
                row[8] = r.NetBps < 0 ? "" : (r.NetBps / 1024).ToString("0", ic) + " KB/s";
                row[9] = r.Pid >= 0 ? r.Pid.ToString(ic) : "";
                row[10] = r.Company ?? "";
                row[11] = r.Path ?? "";
                res.Add(row);
            }
            return res.ToArray();
        }
        public int AllCount { get { return _all.Count; } }

        /// <summary>Выбранная строка (у группы — сводная строка с Pid = −1 и Members &gt; 0) или null.</summary>
        public ProcRow Selected
        {
            get
            {
                foreach (ProcItem it in _view) if (it.Key == _selKey) return it.R;
                return null;
            }
        }

        /// <summary>Все процессы выбранной группы (для остальных строк — сам процесс); пусто, если ничего не выбрано.</summary>
        public List<ProcRow> SelectedMembers()
        {
            var res = new List<ProcRow>();
            ProcItem sel = SelectedItem();
            if (sel == null) return res;
            if (!sel.Group) { res.Add(sel.R); return res; }
            string name = sel.Key.Substring(2);
            foreach (ProcRow r in _all) if (string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)) res.Add(r);
            return res;
        }

        /// <summary>Процесс по номеру среди всех (не только показанных) или null.</summary>
        public ProcRow FindPid(int pid)
        {
            foreach (ProcRow r in _all) if (r.Pid == pid) return r;
            return null;
        }

        ProcItem SelectedItem()
        {
            foreach (ProcItem it in _view) if (it.Key == _selKey) return it;
            return null;
        }

        public string Filter
        {
            get { return _filter; }
            set { value = value ?? ""; if (value == _filter) return; _filter = value; Rebuild(); }
        }

        public int Mode
        {
            get { return _mode; }
            set { if (value == _mode) return; _mode = value; Rebuild(); }
        }

        /// <summary>Вид таблицы: 0 — список, 1 — группы одноимённых процессов, 2 — дерево.</summary>
        public int ViewStyle
        {
            get { return _style; }
            set { if (value == _style) return; _style = value; Rebuild(); }
        }

        /// <summary>Подставить свежий список процессов: выбор и раскрытие запоминаются.</summary>
        public void SetRows(List<ProcRow> rows)
        {
            _all.Clear();
            _all.AddRange(rows);
            Rebuild();
        }

        static bool Has(string hay, string needle)
        {
            return hay != null && hay.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        void Rebuild()
        {
            string f = _filter.Trim();
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
            var rows = new List<ProcRow>();
            foreach (ProcRow r in _all)
            {
                if (_mode == 1 && !r.HasWindow) continue;
                if (_mode == 2 && (r.Path.Length == 0 || r.Path.StartsWith(win, StringComparison.OrdinalIgnoreCase))) continue;
                if (f.Length > 0 && !(Has(r.Name, f) || Has(r.Product, f) || Has(r.Company, f) || Has(r.Path, f)
                                      || Has(r.Autostart, f) || Has(r.Publisher, f)
                                      || r.Pid.ToString(CultureInfo.InvariantCulture).StartsWith(f, StringComparison.Ordinal)))
                    continue;
                rows.Add(r);
            }

            _view.Clear();
            int style = f.Length > 0 && _style == 2 ? 0 : _style;      // при поиске дерево бессмысленно — показываем список
            if (style == 1) BuildGroups(rows);
            else if (style == 2) BuildTree(rows);
            else
            {
                rows.Sort(Compare);
                foreach (ProcRow r in rows) _view.Add(Plain(r, 0));
            }

            bool still = false;
            foreach (ProcItem it in _view) if (it.Key == _selKey) { still = true; break; }
            if (!still && _selKey.Length > 0) { _selKey = ""; if (SelectionChanged != null) SelectionChanged(); }
            ClampScroll();
            InvalidateVisual();
            RefreshHoverAfterScroll();
            if (ViewChanged != null) ViewChanged();
            if (ScrollChanged != null) ScrollChanged();
        }

        static ProcItem Plain(ProcRow r, int level)
        {
            return new ProcItem { R = r, Level = level, Key = "p:" + r.Pid.ToString(CultureInfo.InvariantCulture) };
        }

        // ---- группы одноимённых процессов
        void BuildGroups(List<ProcRow> rows)
        {
            var byName = new Dictionary<string, List<ProcRow>>(StringComparer.OrdinalIgnoreCase);
            foreach (ProcRow r in rows)
            {
                List<ProcRow> l;
                if (!byName.TryGetValue(r.Name, out l)) { l = new List<ProcRow>(); byName[r.Name] = l; }
                l.Add(r);
            }
            var tops = new List<ProcItem>();
            foreach (KeyValuePair<string, List<ProcRow>> kv in byName)
            {
                if (kv.Value.Count == 1) { tops.Add(Plain(kv.Value[0], 0)); continue; }
                ProcRow agg = Aggregate(kv.Key, kv.Value);
                string key = "g:" + kv.Key;
                tops.Add(new ProcItem { R = agg, Group = true, Kids = kv.Value.Count, Key = key, Open = _openGroups.Contains(key), Level = 0 });
            }
            tops.Sort(delegate(ProcItem a, ProcItem b) { return Compare(a.R, b.R); });
            foreach (ProcItem g in tops)
            {
                _view.Add(g);
                if (!g.Group || !g.Open) continue;
                var members = byName[g.Key.Substring(2)];
                members.Sort(Compare);
                foreach (ProcRow m in members) _view.Add(Plain(m, 1));
            }
        }

        /// <summary>Сводная строка группы: суммы нагрузки, наибольший риск, данные первого процесса.</summary>
        static ProcRow Aggregate(string name, List<ProcRow> members)
        {
            var a = new ProcRow();
            a.Pid = -1;
            a.Members = members.Count;
            a.Name = name + " (" + members.Count + ")";
            ProcRow worst = members[0];
            double cpu = 0, io = 0;
            bool anyCpu = false, anyIo = false;
            foreach (ProcRow m in members)
            {
                a.WsMb += m.WsMb;
                a.Conns += m.Conns;
                if (m.NetBps >= 0) { a.NetBps = Math.Max(0, a.NetBps) + m.NetBps; a.NetRx += m.NetRx; a.NetTx += m.NetTx; }
                if (m.Cpu >= 0) { cpu += m.Cpu; anyCpu = true; }
                if (m.IoMBs >= 0) { io += m.IoMBs; anyIo = true; }
                if (m.HasWindow) a.HasWindow = true;
                if (m.Risk > worst.Risk) worst = m;
                if (a.Autostart.Length == 0 && m.Autostart.Length > 0) a.Autostart = m.Autostart;
            }
            a.Cpu = anyCpu ? cpu : -1;
            a.IoMBs = anyIo ? io : -1;
            a.Risk = worst.Risk;
            a.RiskWhy = worst.RiskWhy;
            a.Product = members[0].Product;
            a.Company = members[0].Company;
            a.Path = members[0].Path;
            a.Publisher = members[0].Publisher;
            a.Signed = worst.Signed;
            a.Denied = members.TrueForAll(delegate(ProcRow m) { return m.Denied; });
            return a;
        }

        // ---- дерево по родительским процессам
        void BuildTree(List<ProcRow> rows)
        {
            var byPid = new Dictionary<int, ProcRow>();
            foreach (ProcRow r in rows) byPid[r.Pid] = r;
            var kids = new Dictionary<int, List<ProcRow>>();
            var roots = new List<ProcRow>();
            foreach (ProcRow r in rows)
            {
                ProcRow p;
                // родитель — процесс, который был запущен раньше (номер мог достаться новому процессу после завершения прежнего)
                if (r.ParentPid != r.Pid && byPid.TryGetValue(r.ParentPid, out p) && (p.Started == DateTime.MinValue || r.Started == DateTime.MinValue || p.Started <= r.Started))
                {
                    List<ProcRow> l;
                    if (!kids.TryGetValue(p.Pid, out l)) { l = new List<ProcRow>(); kids[p.Pid] = l; }
                    l.Add(r);
                }
                else roots.Add(r);
            }
            roots.Sort(Compare);
            foreach (ProcRow r in roots) AddNode(r, 0, kids, 0);
        }

        void AddNode(ProcRow r, int level, Dictionary<int, List<ProcRow>> kids, int guard)
        {
            List<ProcRow> ch;
            kids.TryGetValue(r.Pid, out ch);
            ProcItem it = Plain(r, level);
            it.Kids = ch == null ? 0 : ch.Count;
            it.Open = it.Kids > 0 && !_closedNodes.Contains(it.Key);
            _view.Add(it);
            if (ch == null || !it.Open || guard > 40) return;
            ch.Sort(Compare);
            foreach (ProcRow c in ch) AddNode(c, level + 1, kids, guard + 1);
        }

        int Compare(ProcRow a, ProcRow b)
        {
            int c;
            switch (_sortCol)
            {
                case 0: c = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); break;
                case 1: c = string.Compare(a.Product, b.Product, StringComparison.OrdinalIgnoreCase); break;
                case 2: c = a.Risk.CompareTo(b.Risk); break;
                case 3: c = string.Compare(a.Autostart, b.Autostart, StringComparison.OrdinalIgnoreCase); break;
                case 4: c = a.Cpu.CompareTo(b.Cpu); break;
                case 5: c = a.WsMb.CompareTo(b.WsMb); break;
                case 6: c = a.IoMBs.CompareTo(b.IoMBs); break;
                case 7: c = a.Conns.CompareTo(b.Conns); break;
                case 8: c = a.NetBps.CompareTo(b.NetBps); break;
                case 9: c = a.Pid.CompareTo(b.Pid); break;
                case 10: c = string.Compare(a.Company, b.Company, StringComparison.OrdinalIgnoreCase); break;
                default: c = string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase); break;
            }
            if (_desc) c = -c;
            if (c != 0) return c;
            c = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            return c != 0 ? c : a.Pid.CompareTo(b.Pid);
        }

        // ------------------------------------------------------------ прокрутка

        public double VExtent { get { return _view.Count * RowH; } }
        public double VViewport { get { return Math.Max(0, ActualHeight - HeadH); } }
        public double VOffset
        {
            get { return _vOff; }
            set
            {
                double v = Math.Max(0, Math.Min(Math.Max(0, VExtent - VViewport), value));
                if (v == _vOff) return;
                _vOff = v;
                InvalidateVisual();
                RefreshHoverAfterScroll();
            }
        }
        public double HExtent { get { return TotalWidth(); } }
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

        double TotalWidth()
        {
            double sum = 0;
            for (int i = 0; i < _cols.Length; i++) sum += ColW(i);
            return sum;
        }

        void InitWidths()
        {
            var titles = new List<string>();
            _defW = new double[_cols.Length];
            for (int i = 0; i < _cols.Length; i++) { titles.Add(_cols[i].Title ?? ""); _defW[i] = _cols[i].Width; }
            _key = ColumnStore.KeyOf(titles);
            double[] saved = ColumnStore.Get(_key);
            if (saved != null && saved.Length == _cols.Length)
            {
                for (int i = 0; i < _cols.Length; i++) _cols[i].Width = Math.Max(_cols[i].Min, saved[i]);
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

        /// <summary>Текст ячейки столбца c для строки it — так же, как его рисует DrawCell.</summary>
        string CellText(ProcItem it, int c)
        {
            ProcRow r = it.R;
            switch (c)
            {
                case 0: return r.Name;
                case 1: return r.Product;
                case 2: return r.Denied || r.Path.Length == 0 ? (r.Denied ? "?" : "") : r.Risk + "%";
                case 3: return r.Autostart;
                case 4: return r.Cpu < 0 ? "—" : r.Cpu < 0.05 ? "0" : r.Cpu.ToString("0.0", CultureInfo.CurrentCulture);
                case 5: return Mem(r.WsMb);
                case 6: return r.IoMBs < 0 ? "—" : r.IoMBs < 0.05 ? "0" : r.IoMBs.ToString("0.0", CultureInfo.CurrentCulture);
                case 7: return r.Conns > 0 ? r.Conns.ToString(CultureInfo.InvariantCulture) : "0";
                case 8: return r.NetBps < 0 ? "—" : Rate(r.NetBps);
                case 9: return r.Pid >= 0 ? r.Pid.ToString(CultureInfo.InvariantCulture) : "";
                case 10: return r.Company;
                default: return r.Path;
            }
        }

        /// <summary>
        /// Двойной щелчок по границе заголовка: ширина по самому широкому значению столбца,
        /// но не уже названия столбца (заголовок тоже учитывается).
        /// </summary>
        void AutoFitColumn(int c)
        {
            if (c < 0 || c >= _cols.Length) return;
            FreezeWidths();
            Col col = _cols[c];
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            double size = Theme.Fs(9.5);
            string head = col.Title + (c == _sortCol ? (_desc ? " ▼" : " ▲") : "");
            double w = _ftc.Measure(head, size, _tfBold, dpi) + 12;
            var seen = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (ProcItem it in _view)
            {
                string s = CellText(it, c);
                if (string.IsNullOrEmpty(s)) continue;
                bool bold = c == 2 || (c == 0 && (it.R.HasWindow || it.Group));
                double tw;
                string k = (bold ? "b" : "n") + s;
                if (!seen.TryGetValue(k, out tw)) { tw = _ftc.Measure(s, size, bold ? _tfBold : _tf, dpi); seen[k] = tw; }
                // у столбца «Процесс» слева ещё стрелка раскрытия, иконка и отступ уровня дерева
                double need = tw + 12 + (c == 0 ? 33 + it.Level * Indent : 0);
                if (need > w) w = need;
            }
            col.Width = Math.Max(col.Min, Math.Ceiling(w));
            ClampScroll();
            InvalidateVisual();
            SaveWidths();
            if (ScrollChanged != null) ScrollChanged();
        }

        /// <summary>Вернуть ширины по умолчанию (правый щелчок по заголовку).</summary>
        void ResetWidths()
        {
            for (int i = 0; i < _cols.Length && i < _defW.Length; i++) _cols[i].Width = _defW[i];
            _manual = false;
            ColumnStore.Remove(_key);
            ClampScroll();
            InvalidateVisual();
            if (ScrollChanged != null) ScrollChanged();
        }

        /// <summary>Ширина столбца: у последнего «гибкого» — всё оставшееся место, но не меньше своей ширины (пока ширины не подгоняли вручную).</summary>
        double ColW(int i)
        {
            Col c = _cols[i];
            bool last = i == _cols.Length - 1;
            double others = 0;
            for (int k = 0; k < _cols.Length; k++) if (k != i) others += _cols[k].Width;
            double fit = ActualWidth - others;
            if (last)
            {
                // последний столбец не уходит за правый край окна: эластичный (Flex) заполняет остаток
                // и ужимается до Min, если соседние столбцы стали шире (автоширина, ручная ширина)
                if (c.Flex) return Math.Max(c.Min, fit);
                return Math.Min(c.Width, Math.Max(c.Min, fit));
            }
            if (!c.Flex) return c.Width;
            if (_manual) return c.Width;
            return Math.Max(c.Width, fit);
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            double w = double.IsInfinity(availableSize.Width) ? 800 : availableSize.Width;
            double h = double.IsInfinity(availableSize.Height) ? 400 : availableSize.Height;
            if (_hoverRect != null) _hoverRect.Measure(new Size(w, RowH));
            return new Size(w, h);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            if (_hoverRect != null) _hoverRect.Arrange(new Rect(0, 0, finalSize.Width, RowH));
            return finalSize;
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            ClampScroll();
            InvalidateVisual();
            UpdateHoverBar();
            if (ScrollChanged != null) ScrollChanged();
        }

        // ------------------------------------------------------------ рисование

        readonly FtCache _ftc = new FtCache();

        FormattedText Ft(string s, double size, Brush b, Typeface tf, double maxW, bool right)
        {
            return _ftc.Get(s, size, b, tf, maxW, right, VisualTreeHelper.GetDpi(this).PixelsPerDip, RowH);
        }

        Brush _fillWarn, _fillOrange, _fillOk;

        /// <summary>Заливка столбца «Риск»: кисти создаются один раз, а не при каждой перерисовке.</summary>
        Brush RiskFill(Brush b)
        {
            if (b == _bWarn) return _fillWarn ?? (_fillWarn = Theme.B(Theme.Fade(Theme.WarnColor, 0x40)));
            if (b == _bOrange) return _fillOrange ?? (_fillOrange = Theme.B(Theme.Fade(Theme.BattMidColor, 0x40)));
            return _fillOk ?? (_fillOk = Theme.B(Theme.Fade(Theme.OkColor, 0x40)));
        }

        void Cell(DrawingContext dc, string s, double x, double y, double w, Brush b, bool right, Typeface tf)
        {
            if (string.IsNullOrEmpty(s) || w < 6) return;
            FormattedText ft = Ft(s, Theme.Fs(9.5), b, tf, w - 10, right);
            dc.DrawText(ft, new Point(x + 5, y + (RowH - ft.Height) / 2));
        }

        static readonly Dictionary<string, ImageSource> Icons = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);

        static ImageSource _fallbackIcon;
        static bool _fallbackTried;

        /// <summary>Стандартная иконка приложения Windows — для процессов без доступного пути или без своей иконки.</summary>
        static ImageSource FallbackIcon()
        {
            if (_fallbackTried) return _fallbackIcon;
            _fallbackTried = true;
            ImageSource img = null;
            try
            {
                // svchost.exe своей иконки не имеет — оболочка отдаёт для него обычную иконку приложения
                string f = System.IO.Path.Combine(Environment.SystemDirectory, "svchost.exe");
                using (System.Drawing.Icon ic = System.Drawing.Icon.ExtractAssociatedIcon(f))
                {
                    if (ic != null)
                    {
                        img = Imaging.CreateBitmapSourceFromHIcon(ic.Handle, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(16, 16));
                        img.Freeze();
                    }
                }
            }
            catch { img = null; }
            _fallbackIcon = img;
            return img;
        }

        static ImageSource IconOf(string path)
        {
            if (string.IsNullOrEmpty(path)) return FallbackIcon();
            ImageSource img;
            if (Icons.TryGetValue(path, out img)) return img;
            try
            {
                using (System.Drawing.Icon ic = System.Drawing.Icon.ExtractAssociatedIcon(path))
                {
                    if (ic != null)
                    {
                        img = Imaging.CreateBitmapSourceFromHIcon(ic.Handle, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(16, 16));
                        img.Freeze();
                    }
                }
            }
            catch { img = null; }
            if (img == null) img = FallbackIcon();
            Icons[path] = img;
            return img;
        }

        Brush RiskBrush(int risk)
        {
            return risk >= 50 ? _bWarn : risk >= 25 ? _bOrange : _bOk;
        }

        /// <summary>Скорость: «0», «12 КБ/с», «3,4 МБ/с».</summary>
        public static string Rate(double bps)
        {
            if (bps < 1024) return "0";
            if (bps < 1048576) return (bps / 1024).ToString("0", CultureInfo.CurrentCulture) + Lang.S(" КБ/с", " KB/s");
            return (bps / 1048576).ToString("0.0", CultureInfo.CurrentCulture) + Lang.S(" МБ/с", " MB/s");
        }

        static string Mem(double mb)
        {
            return mb >= 1024 ? (mb / 1024).ToString("0.00", CultureInfo.CurrentCulture) + Lang.S(" ГБ", " GB")
                              : mb.ToString("0", CultureInfo.CurrentCulture) + Lang.S(" МБ", " MB");
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w <= 0 || h <= 0) return;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));   // чтобы принимать мышь по всей области

            int first = (int)(_vOff / RowH);
            double y = HeadH - (_vOff - first * RowH);
            for (int i = first; i < _view.Count && y < h; i++, y += RowH)
                DrawRow(dc, _view[i], i, y, w);

            DrawHeader(dc, w);
        }

        void DrawRow(DrawingContext dc, ProcItem it, int index, double y, double w)
        {
            bool sel = it.Key == _selKey;
            if (sel) dc.DrawRectangle(_bSel, null, new Rect(0, y, w, RowH));
            else if ((index & 1) == 1) dc.DrawRectangle(_bZebra, null, new Rect(0, y, w, RowH));

            double x = -_hOff;
            for (int c = 0; c < _cols.Length; c++)
            {
                double cw = ColW(c);
                if (x + cw > 0 && x < w) DrawCell(dc, it, c, x, y, cw);
                x += cw;
            }
        }

        void DrawCell(DrawingContext dc, ProcItem it, int c, double x, double y, double cw)
        {
            ProcRow r = it.R;
            Brush dim = _bMid;
            switch (c)
            {
                case 0:
                {
                    double ix = x + 3 + it.Level * Indent;
                    if (it.Kids > 0)
                    {
                        FormattedText af = Ft(it.Open ? "▾" : "▸", Theme.Fs(9.5), _bAccent, _tfBold, 20, false);
                        dc.DrawText(af, new Point(ix, y + (RowH - af.Height) / 2));
                    }
                    ix += 14;
                    ImageSource ic = IconOf(r.Path);
                    if (ic != null) dc.DrawImage(ic, new Rect(ix, y + (RowH - 16) / 2, 16, 16));
                    else dc.DrawRectangle(_bGrid, null, new Rect(ix, y + 4, 12, 12));
                    Cell(dc, r.Name, ix + 16, y, cw - (ix - x) - 16, r.HasWindow || it.Group ? _bHi : _bLabel, false, r.HasWindow || it.Group ? _tfBold : _tf);
                    break;
                }
                case 1: Cell(dc, r.Product, x, y, cw, _bLabel, false, _tf); break;
                case 2:
                {
                    if (r.Denied || r.Path.Length == 0) { Cell(dc, r.Denied ? "?" : "", x, y, cw, dim, false, _tf); break; }
                    Brush b = RiskBrush(r.Risk);
                    double bw = Math.Max(0, (cw - 2) * r.Risk / 100.0);
                    if (bw > 0)
                    {
                        Brush fill = RiskFill(b);
                        dc.DrawRectangle(fill, null, new Rect(x + 1, y + 1, bw, RowH - 2));
                    }
                    Cell(dc, r.Risk + "%", x, y, cw, b, false, _tfBold);
                    break;
                }
                case 3: Cell(dc, r.Autostart, x, y, cw, _bLabel, false, _tf); break;
                case 4:
                    if (r.Cpu < 0) Cell(dc, "—", x, y, cw, dim, true, _tf);
                    else Cell(dc, r.Cpu < 0.05 ? "0" : r.Cpu.ToString("0.0", CultureInfo.CurrentCulture), x, y, cw,
                        r.Cpu >= 25 ? _bWarn : r.Cpu >= 5 ? _bOrange : (r.Cpu < 0.05 ? dim : _bHi), true, _tf);
                    break;
                case 5: Cell(dc, Mem(r.WsMb), x, y, cw, r.WsMb >= 1024 ? _bOrange : _bHi, true, _tf); break;
                case 6:
                    if (r.IoMBs < 0) Cell(dc, "—", x, y, cw, dim, true, _tf);
                    else Cell(dc, r.IoMBs < 0.05 ? "0" : r.IoMBs.ToString("0.0", CultureInfo.CurrentCulture), x, y, cw, r.IoMBs < 0.05 ? dim : _bHi, true, _tf);
                    break;
                case 7: Cell(dc, r.Conns > 0 ? r.Conns.ToString(CultureInfo.InvariantCulture) : "0", x, y, cw, r.Conns > 0 ? _bHi : dim, true, _tf); break;
                case 8:
                    if (r.NetBps < 0) Cell(dc, "—", x, y, cw, dim, true, _tf);
                    else Cell(dc, Rate(r.NetBps), x, y, cw, r.NetBps < 1024 ? dim : r.NetBps >= 5 * 1048576 ? _bOrange : _bHi, true, _tf);
                    break;
                case 9: Cell(dc, r.Pid >= 0 ? r.Pid.ToString(CultureInfo.InvariantCulture) : "", x, y, cw, _bLabel, true, _tf); break;
                case 10: Cell(dc, r.Company, x, y, cw, _bLabel, false, _tf); break;
                default: Cell(dc, r.Path, x, y, cw, dim, false, _tf); break;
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
                FormattedText ft = Ft(t, Theme.Fs(9.5), c == _sortCol ? _bAccent : _bLabel, _tfBold, cw - 10, _cols[c].Right);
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
                // правый край последнего столбца прижат к краю окна — его не тянем
                if (c == _cols.Length - 1 && cx >= ActualWidth - 4) break;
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
            string key = index >= 0 && index < _view.Count ? _view[index].Key : "";
            if (key == _selKey) return;
            _selKey = key;
            InvalidateVisual();
            UpdateHoverBar();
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
            RefreshHoverAfterScroll();
            if (ScrollChanged != null) ScrollChanged();
        }

        /// <summary>Раскрыть или свернуть строку с дочерними (группа или узел дерева).</summary>
        void Toggle(ProcItem it, bool? open)
        {
            if (it.Kids == 0) return;
            bool want = open.HasValue ? open.Value : !it.Open;
            if (want == it.Open) return;
            if (it.Group) { if (want) _openGroups.Add(it.Key); else _openGroups.Remove(it.Key); }
            else { if (want) _closedNodes.Remove(it.Key); else _closedNodes.Add(it.Key); }
            Rebuild();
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
                    if (e.ClickCount == 2) { AutoFitColumn(edge); e.Handled = true; return; }
                    _resizeCol = edge;
                    _resizeStartX = p.X;
                    FreezeWidths();
                    _resizeStartW = ColW(edge);
                    CaptureMouse();
                    return;
                }
                int col = ColAt(p.X);
                if (col >= 0)
                {
                    if (col == _sortCol) _desc = !_desc;
                    else { _sortCol = col; _desc = col == 2 || col >= 4 && col <= 8; }   // числа — сначала большие
                    Rebuild();
                }
                return;
            }
            int row = RowAt(p.Y);
            Select(row);
            if (row < 0) return;
            ProcItem it = _view[row];
            // клик по стрелке раскрывает и сворачивает
            if (it.Kids > 0 && ColAt(p.X) == 0)
            {
                double ax = -_hOff + 3 + it.Level * Indent - 3;
                if (p.X >= ax && p.X <= ax + 16) { Toggle(it, null); return; }
            }
            if (e.ClickCount == 2)
            {
                if (it.Kids > 0) Toggle(it, null);
                else if (RowActivated != null) RowActivated(it.R);
            }
        }

        protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonDown(e);
            Focus();
            Point p = e.GetPosition(this);
            if (p.Y < HeadH) { ResetWidths(); return; }
            int row = RowAt(p.Y);
            if (row < 0) return;
            Select(row);
            if (ContextRequested != null) ContextRequested(_view[row].R);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Point p = e.GetPosition(this);
            if (_resizeCol >= 0)
            {
                Col c = _cols[_resizeCol];
                c.Width = Math.Max(c.Min, _resizeStartW + (p.X - _resizeStartX));
                ClampScroll();
                InvalidateVisual();
                if (ScrollChanged != null) ScrollChanged();
                return;
            }
            Cursor = p.Y < HeadH && EdgeAt(p.X) >= 0 ? Cursors.SizeWE : Cursors.Arrow;
            int row = RowAt(p.Y);
            SetHover(row);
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
            for (int i = 0; i < _view.Count; i++) if (_view[i].Key == _selKey) { cur = i; break; }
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
                case Key.Right:
                    if (cur >= 0) Toggle(_view[cur], true);
                    e.Handled = true;
                    return;
                case Key.Left:
                    if (cur >= 0)
                    {
                        ProcItem it = _view[cur];
                        if (it.Kids > 0 && it.Open) { Toggle(it, false); }
                        else if (it.Level > 0)
                        {
                            // к родителю — ближайшей строке выше с меньшей глубиной
                            for (int i = cur - 1; i >= 0; i--)
                                if (_view[i].Level < it.Level) { Select(i); EnsureVisible(i); break; }
                        }
                    }
                    e.Handled = true;
                    return;
                case Key.Enter:
                    if (cur >= 0) Toggle(_view[cur], null);
                    e.Handled = true;
                    return;
                case Key.Delete:
                    if (cur >= 0 && DeleteRequested != null) DeleteRequested(_view[cur].R);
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

    /// <summary>Таблица процессов с полосами прокрутки (вертикальной и горизонтальной).</summary>
    public sealed class ProcGridHost : Grid
    {
        public readonly ProcGrid Grid_;
        readonly ScrollBar _v, _h;
        bool _syncing;

        public ProcGridHost()
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Resources.Add(typeof(ScrollBar), SettingsWindow.ScrollBarStyle());

            Grid_ = new ProcGrid();
            SetColumn(Grid_, 0); SetRow(Grid_, 0);
            Children.Add(Grid_);

            _v = new ScrollBar();
            _v.Orientation = Orientation.Vertical;
            SetColumn(_v, 1); SetRow(_v, 0);
            Children.Add(_v);

            _h = new ScrollBar();
            _h.Orientation = Orientation.Horizontal;
            SetColumn(_h, 0); SetRow(_h, 1);
            Children.Add(_h);

            _v.ValueChanged += delegate { if (!_syncing) Grid_.VOffset = _v.Value; };
            _h.ValueChanged += delegate { if (!_syncing) Grid_.HOffset = _h.Value; };
            Grid_.ScrollChanged += Sync;
            Grid_.ViewChanged += Sync;
            Grid_.SizeChanged += delegate { Sync(); };
        }

        void Sync()
        {
            _syncing = true;
            try
            {
                double vmax = Math.Max(0, Grid_.VExtent - Grid_.VViewport);
                _v.Maximum = vmax;
                _v.ViewportSize = Grid_.VViewport;
                _v.SmallChange = ProcGrid.RowH * 3;
                _v.LargeChange = Math.Max(ProcGrid.RowH, Grid_.VViewport - ProcGrid.RowH);
                _v.Value = Grid_.VOffset;
                _v.Visibility = vmax > 0 ? Visibility.Visible : Visibility.Collapsed;

                double hmax = Math.Max(0, Grid_.HExtent - Grid_.HViewport);
                _h.Maximum = hmax;
                _h.ViewportSize = Grid_.HViewport;
                _h.SmallChange = 24;
                _h.LargeChange = Math.Max(24, Grid_.HViewport - 24);
                _h.Value = Grid_.HOffset;
                _h.Visibility = hmax > 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            finally { _syncing = false; }
        }
    }
}
