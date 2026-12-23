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
    /// <summary>Карточка виджета — часть: меню строки по правому клику.</summary>
    public partial class Widget
    {
        // ------------------------------------------------- меню строки карточки

        /// <summary>
        /// Правый клик по строке: скрыть её — быстрее, чем идти в окно
        /// настроек и снимать галочку. Настройки открываются шестернёй.
        /// </summary>
        void HookRowMenu(Border g, Action hide)
        {
            if (g == null) return;

            var menu = new ContextMenu();
            menu.PlacementTarget = g;
            menu.Placement = PlacementMode.MousePoint;
            menu.Background = Theme.B(Theme.Surface);
            menu.BorderBrush = Theme.B(Theme.Stroke);
            menu.BorderThickness = new Thickness(1);
            menu.Padding = new Thickness(3, 4, 3, 4);
            menu.HasDropShadow = true;
            menu.SnapsToDevicePixels = true;
            menu.Template = RowMenuTemplate();

            menu.Items.Add(RowMenuItem(Lang.S("Скрыть строку", "Hide row"), hide));

            // Меню карточки открывается по правому клику в пустом месте;
            // по строке должно открываться меню строки, а не оба сразу.
            // Открываем сами, а не через ContextMenuService: карточка —
            // окно без активации, и автоматическое открытие там не срабатывает.
            g.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                menu.PlacementTarget = g;
                menu.IsOpen = true;
            };
        }

        /// <summary>
        /// Стандартное меню красит фон системным светлым; шаблон оставляет
        /// только нашу рамку и список пунктов.
        /// </summary>
        static ControlTemplate RowMenuTemplate()
        {
            var border = new FrameworkElementFactory(typeof(Border), "B");
            border.SetValue(Border.BackgroundProperty,
                new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty,
                new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty,
                new TemplateBindingExtension(Control.BorderThicknessProperty));
            border.SetValue(Border.PaddingProperty,
                new TemplateBindingExtension(Control.PaddingProperty));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            border.SetValue(Border.SnapsToDevicePixelsProperty, true);

            var items = new FrameworkElementFactory(typeof(ItemsPresenter));
            border.AppendChild(items);

            var t = new ControlTemplate(typeof(ContextMenu));
            t.VisualTree = border;
            return t;
        }

        /// <summary>Пункт меню строки в тёмном оформлении карточки.</summary>
        MenuItem RowMenuItem(string text, Action click)
        {
            var mi = new MenuItem();
            mi.Header = text;
            mi.FontFamily = new FontFamily(Theme.FontMenu);
            mi.FontSize = 12;
            mi.Foreground = Theme.B(Theme.TextHi);
            mi.Background = Brushes.Transparent;
            mi.Padding = new Thickness(10, 5, 14, 5);
            mi.Template = RowMenuItemTemplate();
            mi.Click += delegate { if (click != null) click(); };
            return mi;
        }

        /// <summary>
        /// Стандартный MenuItem красит наведение системным голубым; шаблон
        /// оставляет только текст и наш фон наведения.
        /// </summary>
        static ControlTemplate RowMenuItemTemplate()
        {
            var border = new FrameworkElementFactory(typeof(Border), "B");
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            border.SetValue(Border.SnapsToDevicePixelsProperty, true);
            border.SetValue(Border.PaddingProperty,
                new TemplateBindingExtension(Control.PaddingProperty));

            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(ContentPresenter.ContentSourceProperty, "Header");
            border.AppendChild(content);

            var t = new ControlTemplate(typeof(MenuItem));
            t.VisualTree = border;

            var hover = new Trigger();
            hover.Property = MenuItem.IsHighlightedProperty;
            hover.Value = true;
            hover.Setters.Add(new Setter(Border.BackgroundProperty,
                Theme.B(Theme.SurfaceHover), "B"));
            t.Triggers.Add(hover);

            return t;
        }

        /// <summary>Скрыть строку; последнюю видимую скрыть нельзя.</summary>
        void HideRow(CardRow row)
        {
            if (SetCardRowVisible(row, false)) return;
            ShowNote(Lang.S("Последнюю строку скрыть нельзя",
                            "The last row can't be hidden"));
        }

        /// <summary>Скрыть один диск; последний видимый убирает строку целиком.</summary>
        void HideDisk(int i)
        {
            if (SetDiskOn(i, false)) return;
            // единственный видимый диск: прячем всю строку диска, как любую метрику
            if (!SetCardRowVisible(CardRow.Ssd, false))
                ShowNote(Lang.S("Последнюю строку скрыть нельзя",
                                "The last row can't be hidden"));
        }

        /// <summary>
        /// Пока идёт очистка памяти, молния переливается: цвет плавно ходит
        /// между обычным и жёлтым акцентом темы. Раньше вместо значка ставились
        /// три точки, которые в моноширинном шрифте превращались в крупные
        /// квадраты.
        /// </summary>
        void StartGlyphShimmer()
        {
            try
            {
                Color from = (Color)ColorConverter.ConvertFromString(Theme.BtnText);
                Color to = (Color)ColorConverter.ConvertFromString(Theme.SsdColor);
                var brush = new SolidColorBrush(from);
                _btnGlyph.Text = CleanGlyph;
                _btnGlyph.Foreground = brush;

                var anim = new System.Windows.Media.Animation.ColorAnimation(
                    from, to, TimeSpan.FromMilliseconds(380));
                anim.AutoReverse = true;
                anim.RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever;
                anim.EasingFunction = new System.Windows.Media.Animation.SineEase();
                brush.BeginAnimation(SolidColorBrush.ColorProperty, anim);
            }
            catch (Exception ex) { ErrorLog.Write("glyph shimmer", ex); }
        }

        void StopGlyphShimmer()
        {
            try
            {
                var brush = _btnGlyph.Foreground as SolidColorBrush;
                if (brush != null && !brush.IsFrozen)
                    brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            }
            catch { }
            _btnGlyph.Text = CleanGlyph;
            _btnGlyph.Foreground = Theme.B(Theme.BtnText);
        }
        public void StartClean()
        {
            if (_sampler.TrimState != 0) return;
            _btn.Background = _brBtnBusy;
            StartGlyphShimmer();
            _toast.IsOpen = false;
            _toastUntil = null;
            _sampler.TrimStart();
        }
    }
}
