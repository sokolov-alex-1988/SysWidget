// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace SysWidget
{
    /// <summary>
    /// Необязательные эффекты оформления: свечение текста и линии развёртки ЭЛТ. Включаются в «Настройки → Вид»
    /// (по умолчанию выключены: окна рисуются программным рендером, эффекты ему не бесплатны).
    /// </summary>
    public static class TermFx
    {
        static Effect _glow;
        static Brush _scan;

        static readonly System.Collections.Generic.List<WeakReference> _glowed = new System.Collections.Generic.List<WeakReference>();
        static bool _suspended;

        /// <summary>Свечение вокруг текста, если включено в настройках.</summary>
        public static void Glow(UIElement e)
        {
            if (e == null || !Prefs.TermGlow) return;
            if (_glow == null)
            {
                var g = new DropShadowEffect();
                g.Color = (Color)ColorConverter.ConvertFromString(Theme.TextHi);
                g.BlurRadius = 8;
                g.ShadowDepth = 0;
                g.Opacity = 0.6;
                g.Freeze();
                _glow = g;
            }
            bool known = false;
            for (int i = _glowed.Count - 1; i >= 0; i--)
            {
                if (_glowed[i].Target == null) { _glowed.RemoveAt(i); continue; }
                if (ReferenceEquals(_glowed[i].Target, e)) known = true;
            }
            if (!known) _glowed.Add(new WeakReference(e));
            if (!_suspended) e.Effect = _glow;
        }

        /// <summary>
        /// Временно снять/вернуть эффекты (свечение, развёртку) на время перетаскивания грани окна:
        /// при программном рендере тяжёлые эффекты на каждом кадре ресайза дают рывки и рябь.
        /// </summary>
        public static void Suspend(bool on)
        {
            if (_suspended == on) return;
            _suspended = on;
            for (int i = _glowed.Count - 1; i >= 0; i--)
            {
                UIElement el = _glowed[i].Target as UIElement;
                if (el == null) { _glowed.RemoveAt(i); continue; }
                if (on) { if (_glow != null && ReferenceEquals(el.Effect, _glow)) el.Effect = null; }
                else if (Prefs.TermGlow && _glow != null) el.Effect = _glow;
            }
        }

        /// <summary>Кисть линий развёртки: тонкая тёмная полоса через каждые 3 пикселя; null — выключено.</summary>
        public static Brush ScanBrush()
        {
            if (!Prefs.TermScan) return null;
            if (_scan == null)
            {
                var d = new GeometryDrawing(new SolidColorBrush(Color.FromArgb(0x38, 0, 0, 0)), null, new RectangleGeometry(new Rect(0, 2, 4, 1)));
                d.Freeze();
                var b = new DrawingBrush(d);
                b.TileMode = TileMode.Tile;
                b.Viewport = new Rect(0, 0, 4, 3);
                b.ViewportUnits = BrushMappingMode.Absolute;
                b.Viewbox = new Rect(0, 0, 4, 3);
                b.ViewboxUnits = BrushMappingMode.Absolute;
                b.Freeze();
                _scan = b;
            }
            return _scan;
        }
    }
}
