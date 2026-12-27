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
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace SysWidget
{
    /// <summary>Окно настроек — часть: перетаскивание за шапку и запоминание положения.</summary>
    public sealed partial class SettingsWindow
    {
        void StartDrag()
        {
            IntPtr hw = new WindowInteropHelper(_win).Handle;
            Native.RECT r;
            if (!Native.GetWindowRect(hw, out r)) return;

            _dragStart = System.Windows.Forms.Cursor.Position;
            _dragRect = r;
            _dragging = true;
            _dragMoved = false;
            try { Native.SetCapture(hw); } catch { }
        }

        /// <summary>Сообщения окна: движение мыши и отпускание кнопки.</summary>
        IntPtr DragHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (!_dragging) return IntPtr.Zero;

            if (msg == 0x0200)                       // WM_MOUSEMOVE
            {
                DragTick();
            }
            else if (msg == 0x0202)                  // WM_LBUTTONUP
            {
                DragTick();                          // последняя точка курсора
                EndDrag();
                handled = true;
            }
            else if (msg == 0x0215)                  // WM_CAPTURECHANGED
            {
                EndDrag();
            }
            return IntPtr.Zero;
        }

        /// <summary>Шаг перетаскивания: окно идёт за курсором, пока кнопка нажата.</summary>
        void DragTick()
        {
            if (!_dragging || _win == null) return;

            System.Drawing.Point p = System.Windows.Forms.Cursor.Position;
            int x = _dragRect.Left + (p.X - _dragStart.X);
            int y = _dragRect.Top + (p.Y - _dragStart.Y);
            if (p.X != _dragStart.X || p.Y != _dragStart.Y) _dragMoved = true;
            Native.MoveTo(new WindowInteropHelper(_win).Handle, x, y);

            if (!Native.LeftButtonDown()) EndDrag();
        }

        void EndDrag()
        {
            if (!_dragging) return;
            _dragging = false;
            try { Native.ReleaseCapture(); } catch { }
            if (_dragMoved) SavePos();
        }

        /// <summary>
        /// Лежит ли точка нажатия внутри нажимаемого элемента. Идём вверх по
        /// дереву: чипы и мелкие кнопки помечены меткой NoDrag.
        /// </summary>
        static bool NoDrag(DependencyObject d)
        {
            try
            {
                while (d != null)
                {
                    if (d is System.Windows.Controls.Primitives.ScrollBar) return true;     // тянем ползунок, а не окно
                    FrameworkElement fe = d as FrameworkElement;
                    if (fe != null && object.Equals(fe.Tag, NoDragTag)) return true;
                    if (!(d is Visual) && !(d is System.Windows.Media.Media3D.Visual3D)) return false;
                    d = VisualTreeHelper.GetParent(d);
                }
            }
            catch { }
            return false;
        }

        // ------------------------------------------------------------ положение

        /// <summary>
        /// Окно помнит, где его оставили. Первый раз (или если прошлое место
        /// больше не на экране — например, отключили монитор) — по центру того
        /// монитора, на котором стоит карточка.
        /// </summary>
        void Place()
        {
            if (!_win.IsVisible) return;
            try
            {
                IntPtr h = new WindowInteropHelper(_win).Handle;

                // страницы длиннее экрана прокручиваются: сначала ограничиваем их высоту
                Native.RECT r0, w0;
                if (Native.GetWindowRect(h, out r0) &&
                    Native.GetWorkAreaAt(r0.Left + r0.Width / 2, r0.Top + r0.Height / 2, out w0))
                    FitScroll(w0.Width, w0.Height);

                Native.RECT pr;
                if (!Native.GetWindowRect(h, out pr)) return;

                Native.RECT wa = new Native.RECT();
                bool placed = _hasPos && Native.GetWorkAreaAt(
                    _posX + pr.Width / 2, _posY + pr.Height / 2, out wa);

                int x, y;
                if (!placed)
                {
                    // своего места ещё нет — по центру монитора карточки
                    if (!Native.GetWorkArea(_widget.Handle, out wa)) return;
                    x = wa.Left + (wa.Width - pr.Width) / 2;
                    y = wa.Top + (wa.Height - pr.Height) / 2;
                }
                else
                {
                    x = _posX;
                    y = _posY;
                }

                if (x + pr.Width > wa.Right) x = wa.Right - pr.Width;
                if (y + pr.Height > wa.Bottom) y = wa.Bottom - pr.Height;
                if (x < wa.Left) x = wa.Left;
                if (y < wa.Top) y = wa.Top;

                Native.MoveTo(h, x, y);
                // Запомненное место подтягиваем к границам экрана, а «центр по
                // умолчанию» хранить не нужно: пока окно не двигали, его каждый
                // раз считаем заново (размер окна к этому моменту уже точный).
                if (_hasPos)
                {
                    _posX = x;
                    _posY = y;
                }
            }
            catch { }
        }

        void LoadPos()
        {
            try
            {
                if (!File.Exists(_posFile)) return;
                string t = File.ReadAllText(_posFile);

                // размер всегда подгоняется под содержимое (AutoFit) — сохранённые
            // SettingsWidth/SettingsHeight из старых версий не применяем
                // (оставлены в файле для совместимости)

                Match mx = Regex.Match(t, "\"SettingsLeft\"\\s*:\\s*(-?\\d+)");
                Match my = Regex.Match(t, "\"SettingsTop\"\\s*:\\s*(-?\\d+)");
                if (!mx.Success || !my.Success) return;

                int x, y;
                if (int.TryParse(mx.Groups[1].Value, NumberStyles.Integer, Inv, out x) &&
                    int.TryParse(my.Groups[1].Value, NumberStyles.Integer, Inv, out y))
                {
                    _posX = x;
                    _posY = y;
                    _hasPos = true;
                }
            }
            catch { }
        }

        /// <summary>
        /// Где окно остановилось — туда его и вернём в следующий раз. Если его
        /// отпустили за краем экрана, окно сначала подтянется к его границам.
        /// </summary>
        void SavePos()
        {
            try
            {
                IntPtr h = new WindowInteropHelper(_win).Handle;
                Native.RECT r;
                if (!Native.GetWindowRect(h, out r)) return;

                Native.RECT wa;
                if (Native.GetWorkAreaAt(r.Left + r.Width / 2, r.Top + r.Height / 2, out wa))
                {
                    int x = r.Left;
                    int y = r.Top;
                    if (x + r.Width > wa.Right) x = wa.Right - r.Width;
                    if (y + r.Height > wa.Bottom) y = wa.Bottom - r.Height;
                    if (x < wa.Left) x = wa.Left;
                    if (y < wa.Top) y = wa.Top;
                    if (x != r.Left || y != r.Top) Native.MoveTo(h, x, y);
                    r.Left = x;
                    r.Top = y;
                }

                _posX = r.Left;
                _posY = r.Top;
                _hasPos = true;

                double cw = _win != null ? _win.ActualWidth : _winW;
                double ch = _win != null ? _win.ActualHeight : _winH;
                AtomicFile.WriteAllText(_posFile, string.Format(Inv,
                    "{{\"SettingsLeft\":{0},\"SettingsTop\":{1},\"SettingsWidth\":{2},\"SettingsHeight\":{3}}}",
                    r.Left, r.Top, (int)Math.Round(cw), (int)Math.Round(ch)));
            }
            catch (Exception ex) { ErrorLog.Write("save settings pos", ex); }
        }
    }
}
