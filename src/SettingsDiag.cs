// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace SysWidget
{
    /// <summary>Каркас окна настроек: ручки изменения размера и прокрутка страниц.</summary>
    public sealed partial class SettingsWindow
    {
        // ------------------------------------------------------------ прокрутка страниц

        ScrollViewer _scroll;
        Grid _shell;

        // ------------------------------------------------------------ размер окна

        /// <summary>Карточка окна с ручками по правому и нижнему краям и в правом нижнем углу.</summary>
        FrameworkElement BuildResizeLayer(FrameworkElement card)
        {
            var g = new Grid();
            g.Children.Add(card);
            g.Children.Add(Grip(HorizontalAlignment.Right, VerticalAlignment.Stretch, 7, double.NaN, Cursors.SizeWE, true, false));
            g.Children.Add(Grip(HorizontalAlignment.Stretch, VerticalAlignment.Bottom, double.NaN, 7, Cursors.SizeNS, false, true));
            g.Children.Add(Grip(HorizontalAlignment.Right, VerticalAlignment.Bottom, 16, 16, Cursors.SizeNWSE, true, true));
            return g;
        }

        Thumb Grip(HorizontalAlignment ha, VerticalAlignment va, double w, double h, Cursor cursor, bool horiz, bool vert)
        {
            var t = new Thumb();
            t.HorizontalAlignment = ha;
            t.VerticalAlignment = va;
            if (!double.IsNaN(w)) t.Width = w;
            if (!double.IsNaN(h)) t.Height = h;
            t.Background = Brushes.Transparent;
            t.BorderThickness = new Thickness(0);
            t.Focusable = false;
            t.FocusVisualStyle = null;
            // свой пустой шаблон: у системного Thumb есть светлая заливка, она давала белый контур по краям
            var hit = new FrameworkElementFactory(typeof(Border));
            hit.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            t.Template = new ControlTemplate(typeof(Thumb)) { VisualTree = hit };
            t.Cursor = cursor;
            t.Tag = NoDragTag;                          // тянем размер, а не окно
            t.DragDelta += delegate(object s, DragDeltaEventArgs e)
            {
                ResizeBy(horiz ? e.HorizontalChange : 0, vert ? e.VerticalChange : 0);
            };
            t.DragCompleted += delegate
            {
                SavePos();
                if (_win != null)
                    _win.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,
                        (Action)delegate { Place(); });
            };
            if (vert)
                t.MouseDoubleClick += delegate           // двойной клик по нижнему краю — снова авто-размер под вкладку
                {
                    AutoFit();
                    SavePos();
                    _win.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,
                        (Action)delegate { _win.UpdateLayout(); Place(); });
                };
            return t;
        }

        void ResizeBy(double dx, double dy)
        {
            if (_win == null) return;
            IntPtr h = new System.Windows.Interop.WindowInteropHelper(_win).Handle;
            Native.RECT r, wa;
            if (!Native.GetWindowRect(h, out r) || !Native.GetWorkAreaAt(r.Left + r.Width / 2, r.Top + r.Height / 2, out wa)) return;
            double scale = DipScale();

            // не дальше края рабочей области
            double maxW = (wa.Right - r.Left) / scale;
            double maxH = (wa.Bottom - r.Top) / scale;

            // ручная правка ручками переводит окно в фиксированный размер;
            // при смене вкладки или повторном открытии AutoFit снова включает авто-размер
            if (_win.SizeToContent != SizeToContent.Manual)
            {
                _winW = _win.ActualWidth;
                _winH = _win.ActualHeight;
                _win.SizeToContent = SizeToContent.Manual;
                _win.Width = _winW;
                _win.Height = _winH;
            }
            if (dx != 0)
            {
                _winW = Math.Max(MinWidthDip, Math.Min(maxW, _win.ActualWidth + dx));
                _win.Width = _winW;
            }
            if (dy != 0)
            {
                double nh = Math.Max(MinHeightDip, Math.Min(maxH, _win.ActualHeight + dy));
                _winH = nh;
                _win.Height = nh;
            }
        }

        /// <summary>
        /// Авто-размер под содержимое текущей вкладки: SizeToContent.WidthAndHeight
        /// даёт минимальные ширину и высоту, при которых всё видно (длинные
        /// пояснения ограничены MaxWidth и переносятся), без прокрутки. Если
        /// содержимое выше экрана, окно упирается в рабочую область и появляется прокрутка.
        /// </summary>
        void AutoFit()
        {
            if (_win == null) return;
            _winH = 0;
            _win.SizeToContent = SizeToContent.WidthAndHeight;
            _win.ClearValue(FrameworkElement.WidthProperty);
            _win.ClearValue(FrameworkElement.HeightProperty);
        }

        double DipScale()
        {
            try
            {
                if (_win != null)
                {
                    IntPtr h = new System.Windows.Interop.WindowInteropHelper(_win).Handle;
                    if (h != IntPtr.Zero)
                    {
                        uint dpi = Native.GetDpiForWindow(h);
                        if (dpi >= 72 && dpi <= 480) return dpi / 96.0;
                    }
                }
            }
            catch { }
            double scale = 1;
            PresentationSource src = _win == null ? null : PresentationSource.FromVisual(_win);
            if (src != null && src.CompositionTarget != null) scale = src.CompositionTarget.TransformToDevice.M22;
            return scale <= 0 ? 1 : scale;
        }

        /// <summary>Страницы вкладок в ScrollViewer: шапка и вкладки стоят, содержимое прокручивается.</summary>
        FrameworkElement BuildScrollArea()
        {
            var host = new StackPanel();
            for (int i = 0; i < TabCount; i++) host.Children.Add(_pages[i]);

            _scroll = new ScrollViewer();
            _scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            _scroll.Focusable = false;
            _scroll.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), ScrollBarStyle());
            _scroll.Content = host;
            return _scroll;
        }

        /// <summary>Подогнать окно под рабочую область монитора (в пикселях): не шире и не выше экрана.</summary>
        void FitScroll(int workWidthPx, int workHeightPx)
        {
            if (_scroll == null || _shell == null || _win == null) return;
            double scale = DipScale();
            double maxW = Math.Max(MinWidthDip, workWidthPx / scale - 16);
            double maxH = workHeightPx / scale - 8;

            // высота задана вручную — страницы занимают отведённое место; только следим, чтобы не вылезти за экран
            if (_winH > 0)
            {
                if (!double.IsPositiveInfinity(_scroll.MaxHeight)) _scroll.MaxHeight = double.PositiveInfinity;
                _win.MaxWidth = maxW;
                double cap = maxH;
                if (_win.Height > cap) { _winH = Math.Max(MinHeightDip, cap); _win.Height = _winH; }
                return;
            }

            // авто-размер: не даём окну выйти за рабочую область (по ширине и высоте)
            if (Math.Abs(_win.MaxWidth - maxW) > 0.5) _win.MaxWidth = maxW;
            if (Math.Abs(_win.MaxHeight - maxH) > 0.5) _win.MaxHeight = maxH;

            // всё окно = шапка + вкладки + плашка перезапуска + поля + рамка; на странице остаётся остальное
            double chrome = _shell.ActualHeight - _scroll.ActualHeight + Pad * 2 + 2;
            double max = Math.Max(180, maxH - 8 - chrome);
            if (Math.Abs(_scroll.MaxHeight - max) > 0.5)
            {
                _scroll.MaxHeight = max;
                _win.UpdateLayout();
            }
        }

        /// <summary>Тонкая тёмная полоса прокрутки вместо светлой системной (вертикальная и горизонтальная).</summary>
        internal static Style ScrollBarStyle()
        {
            string empty = "<RepeatButton.Template><ControlTemplate TargetType='{x:Type RepeatButton}'><Border Background='Transparent'/></ControlTemplate></RepeatButton.Template>";
            string thumb = "<Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='{x:Type Thumb}'>" +
                "<Border CornerRadius='3' Background='" + Theme.TextMid + "' Opacity='0.45'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>";
            string vTpl = "<ControlTemplate TargetType='{x:Type ScrollBar}'><Grid Background='Transparent'>" +
                "<Track x:Name='PART_Track' Orientation='Vertical' IsDirectionReversed='True'>" +
                "<Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageUpCommand' Focusable='False'>" + empty + "</RepeatButton></Track.DecreaseRepeatButton>" +
                "<Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.PageDownCommand' Focusable='False'>" + empty + "</RepeatButton></Track.IncreaseRepeatButton>" +
                thumb + "</Track></Grid></ControlTemplate>";
            string hTpl = "<ControlTemplate TargetType='{x:Type ScrollBar}'><Grid Background='Transparent'>" +
                "<Track x:Name='PART_Track' Orientation='Horizontal' IsDirectionReversed='False'>" +
                "<Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageLeftCommand' Focusable='False'>" + empty + "</RepeatButton></Track.DecreaseRepeatButton>" +
                "<Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.PageRightCommand' Focusable='False'>" + empty + "</RepeatButton></Track.IncreaseRepeatButton>" +
                thumb + "</Track></Grid></ControlTemplate>";
            string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='{x:Type ScrollBar}'>" +
                "<Setter Property='Width' Value='6'/><Setter Property='MinWidth' Value='6'/><Setter Property='Background' Value='Transparent'/>" +
                "<Setter Property='Margin' Value='4,0,0,0'/>" +
                "<Setter Property='Template'><Setter.Value>" + vTpl + "</Setter.Value></Setter>" +
                "<Style.Triggers><Trigger Property='Orientation' Value='Horizontal'>" +
                "<Setter Property='Width' Value='Auto'/><Setter Property='MinWidth' Value='0'/>" +
                "<Setter Property='Height' Value='6'/><Setter Property='MinHeight' Value='6'/>" +
                "<Setter Property='Margin' Value='0,4,0,0'/>" +
                "<Setter Property='Template'><Setter.Value>" + hTpl + "</Setter.Value></Setter>" +
                "</Trigger></Style.Triggers></Style>";
            return (Style)System.Windows.Markup.XamlReader.Parse(xaml);
        }
    }
}
