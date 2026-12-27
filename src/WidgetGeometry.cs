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
    /// <summary>Карточка виджета — часть: геометрия, привязка к панели задач, перетаскивание и кнопки.</summary>
    public partial class Widget
    {
        // ------------------------------------------------------------ геометрия

        void MoveTo(int x, int y)
        {
            IntPtr h = Handle;
            if (h == IntPtr.Zero) return;
            Native.MoveTo(h, x, y);
            _lastPx = new Point(x, y);
            if (PositionChanged != null) PositionChanged();
        }

        /// <summary>Панель задач, на которой стоит карточка: центр окна попал в её полосу.</summary>
        Native.RECT? GetTaskbarBand(Native.RECT r)
        {
            IntPtr tb = Native.TaskbarUnder(Handle);
            if (tb == IntPtr.Zero) return null;
            Native.RECT tr;
            if (!Native.GetWindowRect(tb, out tr)) return null;
            int cy = (r.Top + r.Bottom) / 2;
            if (cy >= tr.Top && cy < tr.Bottom) return tr;

            // столбик выше панели: серединой её не задевает, но низ прижат
            // к краю экрана — значит, он тоже стоит на панели
            if (Math.Abs(r.Bottom - tr.Bottom) <= 2) return tr;
            return null;
        }

        /// <summary>Натуральные размеры карточки в физических пикселях (при масштабе 1).</summary>
        void GetNatural(Native.RECT r, out double w, out double h)
        {
            if (Math.Abs(_scale - 1.0) < 0.004)
            {
                _naturalW = r.Width;
                _naturalH = r.Height;
            }
            if (_naturalW > 8 && _naturalH > 8) { w = _naturalW; h = _naturalH; return; }
            if (_scale <= 0.01) { w = r.Width; h = r.Height; return; }
            w = r.Width / _scale;
            h = r.Height / _scale;
        }

        void SetScale(double s)
        {
            if (s > MaxUserScale) s = MaxUserScale;
            if (s < 0.4) s = 0.4;
            if (Math.Abs(s - _scale) < 0.004) return;
            _scale = s;
            _scaleXf.ScaleX = s;
            _scaleXf.ScaleY = s;
        }

        /// <summary>
        /// Решает, «на панели» ли карточка, подбирает масштаб и отложенную позицию
        /// (после пересчёта размера её применит Settle).
        /// </summary>
        void FitTaskbar()
        {
            if (!_win.IsVisible) return;
            try
            {
                Native.RECT r;
                if (!GetRect(out r)) return;
                if (r.Width <= 8 || r.Height <= 8) return;

                Native.RECT? band = GetTaskbarBand(r);
                if (!band.HasValue) band = _pinBand;
                if (!band.HasValue)
                {
                    // не на панели — масштаб пользователя и то же место, где её положили
                    SetScale(_userScale);
                    _settleTo = new Point(r.Left, r.Top);
                    return;
                }

                double natW, natH;
                GetNatural(r, out natW, out natH);
                int tbH = band.Value.Height;
                if (natH <= 8 || tbH <= 12) return;

                // по 2 px отступа сверху и снизу, чтобы карточка не липла к краям панели
                double targetH = tbH - 4;

                SetScale(Math.Min(_userScale, targetH / natH));

                int newW = (int)Math.Round(natW * _scale);
                int newH = (int)Math.Round(natH * _scale);
                int x = Math.Min(Math.Max(r.Left, band.Value.Left), band.Value.Right - newW);
                int y = band.Value.Top + (tbH - newH) / 2;
                _settleTo = new Point(x, y);
            }
            catch { }
        }

        /// <summary>
        /// Позицию ставим после того, как WPF пересчитал размер окна: иначе окно
        /// уже с новым размером останется со старым углом.
        /// </summary>
        void Settle()
        {
            if (_settleScheduled) return;
            _settleScheduled = true;
            _win.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
            {
                _settleScheduled = false;
                if (_settleTo.HasValue)
                {
                    MoveTo((int)Math.Round(_settleTo.Value.X), (int)Math.Round(_settleTo.Value.Y));
                    _settleTo = null;
                }
                KeepOnScreen();
                SyncTaskbarOwner();
                SaveState();
            });
        }

        /// <summary>
        /// Держим карточку в пределах монитора, но НЕ в рабочей области — поверх
        /// панели задач её тоже можно ставить. Именно WorkingArea раньше
        /// притягивала окно обратно над панелью.
        /// </summary>
        public void KeepOnScreen()
        {
            try
            {
                Native.RECT r;
                if (!GetRect(out r)) return;
                int w = r.Width, h = r.Height;
                if (w <= 0 || h <= 0) return;

                int cx = (r.Left + r.Right) / 2;
                int cy = (r.Top + r.Bottom) / 2;
                var bd = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(cx, cy)).Bounds;
                int l = Math.Min(Math.Max(r.Left, bd.Left), bd.Right - w);
                int t = Math.Min(Math.Max(r.Top, bd.Top), bd.Bottom - h);
                if (l != r.Left || t != r.Top) MoveTo(l, t);
            }
            catch { }
        }

        /// <summary>
        /// WPF-окно не знает о владельце, назначенном через Win32, поэтому держим
        /// связь сами: если карточка пересекает панель задач, панель становится
        /// владельцем. Owned-окно всегда выше владельца, и панель не перекрывает
        /// карточку — не нужно по десять раз в секунду перетягивать z-order.
        /// </summary>
        public void SyncTaskbarOwner()
        {
            if (!_win.IsVisible) return;
            try
            {
                IntPtr hw = Handle;
                if (hw == IntPtr.Zero) return;

                // запоминаем «своего» владельца до первого вмешательства
                if (!_ownOwnerKnown)
                {
                    _ownOwner = Native.OwnerOf(hw);
                    _ownOwnerKnown = true;
                }

                IntPtr tb = Native.TaskbarUnder(hw);
                IntPtr want = tb != IntPtr.Zero ? tb : _ownOwner;
                if (want != Native.OwnerOf(hw)) Native.SetOwner(hw, want);
            }
            catch { }
        }

        /// <summary>
        /// Панель задач тоже topmost: клик по ней поднимает её выше карточки, и
        /// виджет «прячется за панель». Если она перекрыла окно — возвращаем наверх.
        /// </summary>
        public void KeepAboveTaskbar()
        {
            if (!_win.IsVisible || !_win.Topmost) return;
            try
            {
                IntPtr hw = Handle;
                if (hw != IntPtr.Zero && Native.CoveredByTaskbar(hw)) Native.RaiseTopmost(hw);
            }
            catch { }
        }

        // ---------------------------------------------------------- перетаскивание

        void HookMouse()
        {
            _win.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (_btn.IsMouseOver || _btnCfg.IsMouseOver || _btnDash.IsMouseOver) return;
                Native.RECT r;
                if (!GetRect(out r)) return;
                _dragFrom = System.Windows.Forms.Cursor.Position;
                _dragRect = r;
                _hasDragRect = true;
                try { _win.CaptureMouse(); } catch { }
                e.Handled = true;
            };

            _win.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (!_dragFrom.HasValue) return;
                if (Mouse.LeftButton != MouseButtonState.Pressed)
                {
                    _dragFrom = null;
                    _hasDragRect = false;
                    return;
                }
                var p = System.Windows.Forms.Cursor.Position;
                MoveClamped(_dragRect.Left + (p.X - _dragFrom.Value.X),
                            _dragRect.Top + (p.Y - _dragFrom.Value.Y));
            };

            _win.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (!_dragFrom.HasValue) return;
                var from = _dragFrom.Value;
                var to = System.Windows.Forms.Cursor.Position;
                _dragFrom = null;
                _hasDragRect = false;
                try { _win.ReleaseMouseCapture(); } catch { }
                FitTaskbar();
                Settle();

                // почти без сдвига — это клик, а не перенос
                if (Math.Abs(to.X - from.X) <= 3 && Math.Abs(to.Y - from.Y) <= 3)
                    OnCardClick(e);
            };

            // захват мыши мог пропасть (Alt+Tab и т.п.) — доводим состояние до конца
            _win.LostMouseCapture += delegate(object s, MouseEventArgs e)
            {
                if (!_dragFrom.HasValue) return;
                _dragFrom = null;
                _hasDragRect = false;
                FitTaskbar();
                Settle();
            };
        }

        /// <summary>
        /// Перенос карточки мышью: не выпускаем её за монитор. Низ монитора — это
        /// и есть нижняя граница панели задач, ниже карточка не уезжает.
        /// </summary>
        void MoveClamped(int x, int y)
        {
            if (!_hasDragRect) return;
            int w = _dragRect.Width, h = _dragRect.Height;
            if (w <= 0 || h <= 0) return;
            try
            {
                var c = System.Windows.Forms.Cursor.Position;
                var bd = System.Windows.Forms.Screen.FromPoint(c).Bounds;
                x = Math.Min(Math.Max(x, bd.Left), bd.Right - w);
                y = Math.Min(Math.Max(y, bd.Top), bd.Bottom - h);
            }
            catch { }
            MoveTo(x, y);
        }

        // ------------------------------------------------------------ кнопка

        void HookButton()
        {
            _btn.MouseEnter += delegate
            {
                if (_sampler.TrimState == 0) _btn.Background = _brBtnHover;
            };
            _btn.MouseLeave += delegate
            {
                if (_sampler.TrimState == 0) _btn.Background = _brBtnIdle;
            };
            _btn.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                StartClean();
            };

            _btnDash.MouseEnter += delegate { _btnDash.Background = _brBtnHover; };
            _btnDash.MouseLeave += delegate { _btnDash.Background = _brBtnIdle; };
            _btnDash.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                ToggleDashboard();
            };
            ApplyDashButton();

            _btnCfg.MouseEnter += delegate { _btnCfg.Background = _brBtnHover; };
            _btnCfg.MouseLeave += delegate { _btnCfg.Background = _brBtnIdle; };
            _btnCfg.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                Action h = SettingsRequested;
                if (h != null) h();
            };
        }

        /// <summary>
        /// Наведение на метрику подсвечивает всю группу — цветную риску,
        /// подпись и значение — тем же фоном, что и кнопка очистки.
        /// </summary>
        void HookGroups()
        {
            HookGroup(_grpRam);
            HookRowMenu(_grpRam, delegate { HideRow(CardRow.Ram); });
            HookGroup(_grpCpu);
            HookRowMenu(_grpCpu, delegate { HideRow(CardRow.Cpu); });
            HookGroup(_grpGpu);
            HookRowMenu(_grpGpu, delegate { HideRow(CardRow.Gpu); });
            HookGroup(_grpNet);
            HookRowMenu(_grpNet, delegate { HideRow(CardRow.Net); });
        }

        void HookDiskGroups()
        {
            for (int i = 0; i < _diskGroups.Count; i++)
            {
                int idx = i;   // C# 5: в замыкании нужна своя копия
                HookGroup(_diskGroups[i]);
                HookRowMenu(_diskGroups[i], delegate { HideDisk(idx); });
            }
        }

        void HookGroup(Border g)
        {
            if (g == null) return;
            g.Cursor = Cursors.Hand;
            g.MouseEnter += delegate { g.Background = _brBtnHover; g.BorderBrush = _brGroupHover; };
            g.MouseLeave += delegate { g.Background = _brBtnIdle; g.BorderBrush = GroupBorderFor(g); };
        }

        /// <summary>Рамка строки с учётом порога: при наведении — акцент, при пороге — его цвет, иначе обычная.</summary>
        Brush GroupBorderFor(Border g)
        {
            if (_valGroups != null && _groupThreshold != null)
            {
                int i = Array.IndexOf(_valGroups, g);
                if (i >= 0 && i < _groupThreshold.Length && _groupThreshold[i] != null) return _groupThreshold[i];
            }
            return _brGroupStroke;
        }

        /// <summary>Высота кнопок = высота видимой рамки-строки; иначе кнопки выпирают над строками.</summary>
        void SyncButtonHeight()
        {
            double h = 0;
            Border[] gs = { _grpRam, _grpCpu, _grpGpu, _grpNet };
            for (int i = 0; i < gs.Length && h <= 0; i++)
                if (gs[i] != null && gs[i].IsVisible && gs[i].ActualHeight > 0) h = gs[i].ActualHeight;
            for (int i = 0; i < _diskGroups.Count && h <= 0; i++)
                if (_diskGroups[i] != null && _diskGroups[i].IsVisible && _diskGroups[i].ActualHeight > 0) h = _diskGroups[i].ActualHeight;
            for (int i = 0; i < _periphGroups.Count && h <= 0; i++)
                if (_periphGroups[i] != null && _periphGroups[i].IsVisible && _periphGroups[i].ActualHeight > 0) h = _periphGroups[i].ActualHeight;
            if (h <= 0) return;
            Border[] bs = { _btn, _btnDash, _btnCfg };
            for (int i = 0; i < bs.Length; i++)
                if (bs[i] != null && Math.Abs(bs[i].Height - h) > 0.05) bs[i].Height = h;
        }

        // ------------------------------------------------------------ размер за уголок

        Border _grip;
        WpfPath _gripLines;
        bool _gripDrag;
        System.Drawing.Point _gripFrom;          // физические пиксели, как у перетаскивания карточки
        double _gripScale0, _gripW0;

        /// <summary>
        /// Уголок в правом нижнем углу карточки: потянуть мышью — карточка плавно
        /// масштабируется от 60 % до 125 % (чипы «Масштаб» в настройках — 90–125 %).
        /// Масштаб применяется на отпускании и сохраняется в state.json; размер окна
        /// при SizeToContent пересчитывает WPF по LayoutTransform, текст остаётся резким.
        /// </summary>
        void BuildResizeGrip(Grid host)
        {
            _grip = new Border();
            _grip.Width = 10;
            _grip.Height = 10;
            _grip.HorizontalAlignment = HorizontalAlignment.Right;
            _grip.VerticalAlignment = VerticalAlignment.Bottom;
            _grip.Background = Brushes.Transparent;
            _grip.Cursor = Cursors.SizeNWSE;

            // засечки — только в самом уголке: у кнопки-шестерёнки там пустое поле рамки, значок не задет
            _gripLines = new WpfPath();
            _gripLines.Data = Geometry.Parse("M 8,4.5 L 4.5,8 M 8,6.5 L 6.5,8");
            _gripLines.Stroke = _brDim;
            _gripLines.StrokeThickness = 1.1;
            _gripLines.StrokeStartLineCap = PenLineCap.Round;
            _gripLines.StrokeEndLineCap = PenLineCap.Round;
            _gripLines.Opacity = 0.75;
            _gripLines.IsHitTestVisible = false;
            _grip.Child = _gripLines;

            _grip.MouseEnter += delegate { _gripLines.Stroke = _brGroupHover; _gripLines.Opacity = 1; };
            _grip.MouseLeave += delegate
            {
                if (_gripDrag) return;
                _gripLines.Stroke = _brDim;
                _gripLines.Opacity = 0.75;
            };

            _grip.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                Native.RECT r;
                if (!GetRect(out r) || r.Width <= 8) return;
                _gripDrag = true;
                _gripFrom = System.Windows.Forms.Cursor.Position;
                _gripScale0 = _scale;
                _gripW0 = r.Width;
                try { _grip.CaptureMouse(); } catch { }
                e.Handled = true;      // не начинать перетаскивание карточки
            };
            _grip.MouseMove += delegate
            {
                if (!_gripDrag) return;
                var p = System.Windows.Forms.Cursor.Position;
                double s = _gripScale0 * (_gripW0 + (p.X - _gripFrom.X)) / _gripW0;
                if (s < MinUserScale) s = MinUserScale;
                if (s > MaxUserScale) s = MaxUserScale;
                SetScale(Math.Round(s, 2));     // шаг 1 % — как хранится в state.json
            };
            _grip.MouseLeftButtonUp += delegate { EndGripDrag(); };
            _grip.LostMouseCapture += delegate { EndGripDrag(); };
            host.Children.Add(_grip);
        }

        void EndGripDrag()
        {
            if (!_gripDrag) return;
            _gripDrag = false;
            try { _grip.ReleaseMouseCapture(); } catch { }
            _gripLines.Stroke = _grip.IsMouseOver ? _brGroupHover : _brDim;
            _gripLines.Opacity = _grip.IsMouseOver ? 1 : 0.75;

            double s = Math.Round(_scale, 2);
            if (Math.Abs(s - _userScale) < 0.004)
            {
                // масштаб не изменился — только досаживаем (например, карточка на панели задач)
                SetScale(_userScale);
                FitTaskbar();
                Settle();
                return;
            }
            SetUserScale(s);       // применит масштаб, пересчитает посадку и сохранит state.json
        }
    }
}
