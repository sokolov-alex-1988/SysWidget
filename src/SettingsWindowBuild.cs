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
    /// <summary>Окно настроек — часть: сборка окна и элементы управления.</summary>
    public sealed partial class SettingsWindow
    {
        // ------------------------------------------------------------------ вид

        void Build()
        {
            _repaints.Clear();
            var root = new StackPanel();        // шапка и вкладки; страницы — в прокручиваемой области ниже

            // оболочка: шапка/вкладки — по содержимому, страницы — на всё свободное место, плашка перезапуска внизу
            var shell = new Grid();
            shell.Margin = new Thickness(Pad);
            shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(root, 0);
            shell.Children.Add(root);
            _shell = shell;

            // --- заголовок и крестик
            var head = new DockPanel();
            head.LastChildFill = false;

            var title = new TextBlock();
            title.Text = Lang.S("НАСТРОЙКИ", "SETTINGS");
            title.FontFamily = new FontFamily(Theme.FontUi);
            title.FontSize = Theme.Fs(12);
            title.FontWeight = FontWeights.SemiBold;
            title.Foreground = Theme.B(Theme.TextHi);
            title.VerticalAlignment = VerticalAlignment.Center;
            TermFx.Glow(title);
            DockPanel.SetDock(title, Dock.Left);
            head.Children.Add(title);

            TextBlock closeText;
            Border close = Toggle("✕", out closeText);
            close.Margin = new Thickness(0);
            close.MouseLeftButtonUp += delegate { Hide(); };
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(close);

            var headBox = new Border();
            headBox.Child = head;
            headBox.Background = Theme.B(Theme.StrokeSoft);      // заливка как у строки меню окна мониторинга
            headBox.BorderBrush = Theme.B(Theme.TextMid);
            headBox.BorderThickness = new Thickness(0, 0, 0, 1);
            headBox.Margin = new Thickness(-Pad, -Pad, -Pad, 0);   // вплотную к рамке окна (верх и бока), как строка меню мониторинга
            headBox.Padding = new Thickness(8, 3, 8, 3);
            root.Children.Add(headBox);

            // --- вкладки: «Карточка», «Вид», «Данные», «Тревоги», «Система»
            root.Children.Add(BuildTabBar(root));
            FrameworkElement scrollArea = BuildScrollArea();
            Grid.SetRow(scrollArea, 1);
            shell.Children.Add(scrollArea);
            StackPanel page = _pages[0];

            // --- карточка: какие строки показывать
            page.Children.Add(Section(Lang.S("КАРТОЧКА", "CARD")));

            // Сетка 3×2: шесть чипов в одну строку не влезают, а перенос
            // WrapPanel'ом оставлял «Периф.» одиноким и не по линии. В сетке
            // ряды выровнены между собой и прижаты вправо, как остальные
            // управления окна.
            var rowGrid = new Grid();
            rowGrid.HorizontalAlignment = HorizontalAlignment.Right;
            rowGrid.VerticalAlignment = VerticalAlignment.Center;
            for (int c = 0; c < 3; c++)
                rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            for (int r = 0; r < 2; r++)
                rowGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            for (int i = 0; i < Rows.Length; i++)
            {
                int index = i;                        // в замыкание — копию счётчика
                _rowChips[i] = Toggle(RowName(i), out _rowTexts[i]);
                // первый чип в ряду прижат к краю колонки, остальные — с отступом
                _rowChips[i].Margin = new Thickness(i % 3 == 0 ? 0 : 6, i >= 3 ? 4 : 0, 0, 0);
                _rowChips[i].MouseLeftButtonUp += delegate { ToggleRow(index); };
                Grid.SetColumn(_rowChips[i], i % 3);
                Grid.SetRow(_rowChips[i], i / 3);
                rowGrid.Children.Add(_rowChips[i]);
            }
            page.Children.Add(Line(Lang.S("Строки карточки", "Card rows"), rowGrid));

            // Отдельно — какие из физических дисков видны. Строка появляется,
            // только когда дисков два и больше: при одном хватает чипа выше.
            _diskChipHost = new StackPanel();
            _diskChipHost.Orientation = Orientation.Horizontal;
            _diskChipHost.HorizontalAlignment = HorizontalAlignment.Right;
            _diskLine = Line(Lang.Disks, _diskChipHost);
            page.Children.Add(_diskLine);
            EnsureDiskChips();

            // --- раскладка карточки
            page.Children.Add(Section(Lang.S("РАСКЛАДКА", "LAYOUT")));

            var scaleRow = new StackPanel();
            scaleRow.Orientation = Orientation.Horizontal;
            scaleRow.HorizontalAlignment = HorizontalAlignment.Right;

            _chip90 = ScaleChip(0.9, out _txt90);
            _chip90.Margin = new Thickness(0);
            _chip100 = ScaleChip(1.0, out _txt100);
            _chip110 = ScaleChip(1.1, out _txt110);
            _chip125 = ScaleChip(1.25, out _txt125);
            scaleRow.Children.Add(_chip90);
            scaleRow.Children.Add(_chip100);
            scaleRow.Children.Add(_chip110);
            scaleRow.Children.Add(_chip125);
            page.Children.Add(Line(Lang.S("Масштаб", "Scale"), scaleRow));

            // порядок: «‹» и «›» прокручивают последовательность метрик
            var orderRow = new StackPanel();
            orderRow.Orientation = Orientation.Horizontal;
            orderRow.HorizontalAlignment = HorizontalAlignment.Right;

            Border prev = Mini("‹");
            prev.MouseLeftButtonUp += delegate { _widget.ShiftOrder(false); Refresh(); };
            orderRow.Children.Add(prev);

            for (int i = 0; i < _ordText.Length; i++)
            {
                Border chip = Toggle("", out _ordText[i]);
                chip.Cursor = Cursors.Arrow;
                chip.Margin = new Thickness(4, 0, 0, 0);
                orderRow.Children.Add(chip);
            }

            Border next = Mini("›");
            next.Margin = new Thickness(4, 0, 0, 0);
            next.MouseLeftButtonUp += delegate { _widget.ShiftOrder(true); Refresh(); };
            orderRow.Children.Add(next);

            page.Children.Add(Line(Lang.S("Порядок", "Order"), orderRow));

            BuildLookTab(_pages[1]);
            BuildDataTab(_pages[2]);
            page = _pages[3];

            // --- оповещения: включение — в строке заголовка раздела, справа,
            // как и все остальные управления окна
            _chipAlerts = Toggle(Lang.S("Включены", "On"), out _txtAlerts);
            _chipAlerts.Margin = new Thickness(0);
            _chipAlerts.MouseLeftButtonUp += delegate
            {
                _widget.AlertsEnabled = !_widget.AlertsEnabled;
                Refresh();
            };
            page.Children.Add(SectionRow(Lang.S("ОПОВЕЩЕНИЯ", "ALERTS"), _chipAlerts));

            for (int i = 0; i < Kinds.Length; i++)
            {
                AlertKind kind = Kinds[i];
                TextBlock value = LimitValue();
                _limits[i] = value;

                var right = new StackPanel();
                right.Orientation = Orientation.Horizontal;
                right.HorizontalAlignment = HorizontalAlignment.Right;

                Border minus = Mini("−");
                minus.MouseLeftButtonUp += delegate { StepLimit(kind, -Step); };
                right.Children.Add(minus);

                value.Margin = new Thickness(4, 0, 4, 0);
                right.Children.Add(value);

                Border plus = Mini("+");
                plus.MouseLeftButtonUp += delegate { StepLimit(kind, Step); };
                right.Children.Add(plus);

                page.Children.Add(Line(KindName(i), right, KindColors[i]));
            }

            // Отдельные пороги: свободное место на диске и заряд периферии.
            // Тревога срабатывает, когда значение НИЖЕ порога, а не выше.
            _freeLimit = LimitValue();
            page.Children.Add(Line(Lang.S("Свободно на диске", "Free disk space"),
                LimitEditor(_freeLimit,
                    delegate { StepFree(-1); }, delegate { StepFree(1); })));

            _periphLimit = LimitValue();
            page.Children.Add(Line(Lang.S("Заряд периферии", "Peripheral battery"),
                LimitEditor(_periphLimit,
                    delegate { StepPeriph(-Step); }, delegate { StepPeriph(Step); })));

            // Тихие часы: в это время плашки и уведомления не показываются.
            _chipQuiet = Toggle(Lang.S("Выключены", "Off"), out _txtQuiet);
            _chipQuiet.Margin = new Thickness(0);
            _chipQuiet.MouseLeftButtonUp += delegate
            {
                _widget.Alerts.QuietOn = !_widget.Alerts.QuietOn;
                _widget.SaveAlerts();
                Refresh();
            };
            page.Children.Add(Line(Lang.S("Тихие часы", "Quiet hours"), _chipQuiet));

            _quietFrom = LimitValue();
            page.Children.Add(Line(Lang.S("Тихо с", "Quiet from"),
                LimitEditor(_quietFrom,
                    delegate { StepQuiet(true, -30); }, delegate { StepQuiet(true, 30); })));

            _quietTo = LimitValue();
            page.Children.Add(Line(Lang.S("Тихо до", "Quiet until"),
                LimitEditor(_quietTo,
                    delegate { StepQuiet(false, -30); }, delegate { StepQuiet(false, 30); })));

            _hint = new TextBlock();
            _hint.TextWrapping = TextWrapping.Wrap;
            _hint.MaxWidth = WrapWidth;
            _hint.FontFamily = new FontFamily(Theme.FontUi);
            _hint.FontSize = Theme.Fs(10);
            _hint.LineHeight = Theme.Fs(14);
            _hint.Foreground = Theme.B(Theme.TextMid);
            _hint.Margin = new Thickness(0, 8, 0, 0);
            page.Children.Add(_hint);

            page = _pages[4];

            // --- система
            page.Children.Add(Section(Lang.S("СИСТЕМА", "SYSTEM")));

            _chipTop = Toggle(Lang.S("Выключено", "Off"), out _txtTop);
            _chipTop.MouseLeftButtonUp += delegate
            {
                bool on = !_widget.Win.Topmost;
                _widget.Win.Topmost = on;
                _widget.SaveState();
                if (on) Native.RaiseTopmost(_widget.Handle);
                Refresh();
            };
            page.Children.Add(Line(Lang.S("Поверх всех окон", "Always on top"), _chipTop));

            _chipAuto = Toggle(Lang.S("Выключено", "Off"), out _txtAuto);
            _chipAuto.MouseLeftButtonUp += delegate
            {
                if (_setAutostart != null)
                {
                    bool on = _getAutostart != null && _getAutostart();
                    _setAutostart(!on);
                }
                Refresh();
            };
            page.Children.Add(Line(Lang.S("Запускать при входе", "Run at sign-in"), _chipAuto));

            _chipTray = Toggle(Lang.S("Включено", "On"), out _txtTray);
            _chipTray.MouseLeftButtonUp += delegate
            {
                _widget.TrayAnim = !_widget.TrayAnim;
                Refresh();
            };
            page.Children.Add(Line(Lang.S("Анимация значка", "Tray animation"), _chipTray));

            // --- язык
            page.Children.Add(Section(Lang.S("ЯЗЫК", "LANGUAGE")));

            _chipRu = Toggle("Русский", out _txtRu);
            _chipRu.Margin = new Thickness(0);
            _chipRu.MouseLeftButtonUp += delegate
            {
                if (_setLanguage != null) _setLanguage(false);
            };

            _chipEn = Toggle("English", out _txtEn);
            _chipEn.MouseLeftButtonUp += delegate
            {
                if (_setLanguage != null) _setLanguage(true);
            };

            var langRow = new StackPanel();
            langRow.Orientation = Orientation.Horizontal;
            langRow.HorizontalAlignment = HorizontalAlignment.Right;
            langRow.Children.Add(_chipRu);
            langRow.Children.Add(_chipEn);
            page.Children.Add(Line(Lang.S("Интерфейс", "Interface"), langRow));

            BuildSystemExtras(page);
            for (int pi = 0; pi < _pages.Length; pi++)
            {
                try { GroupSections(_pages[pi]); } catch (Exception ex) { ErrorLog.Write("settings group", ex); }
            }
            FrameworkElement restart = BuildRestartBar();
            Grid.SetRow(restart, 2);
            shell.Children.Add(restart);

            var card = new Border();
            card.Background = Theme.B(Theme.Bg);
            card.BorderBrush = Theme.B(Theme.StrokeStrong);
            card.BorderThickness = new Thickness(1);
            card.CornerRadius = new CornerRadius(Theme.RadiusCard);
            card.Child = shell;

            _win = new Window();
            _win.WindowStyle = WindowStyle.None;
            _win.AllowsTransparency = true;
            _win.Background = Brushes.Transparent;
            _win.ShowInTaskbar = false;
            _win.ResizeMode = ResizeMode.NoResize;      // размер меняем своими ручками по краям (BuildResizeLayer)
            // авто-размер под содержимое активной вкладки; ручная правка (ручки) —
            // временная, при следующем открытии или смене вкладки окно снова подгоняется
            _win.SizeToContent = SizeToContent.WidthAndHeight;
            _win.MinWidth = 0;
            _win.MinHeight = 0;
            _win.WindowStartupLocation = WindowStartupLocation.Manual;
            _win.Title = Lang.S("Настройки", "Settings");
            FrameworkElement content = card;
            Brush scanBrush = TermFx.ScanBrush(), vigBrush = TermFx.Vignette();
            if (scanBrush != null || vigBrush != null)
            {
                // «Терминал»: линии развёртки и виньетка поверх всего окна настроек, как в окне мониторинга
                var layered = new Grid();
                layered.Children.Add(card);
                if (vigBrush != null)
                {
                    var vig = new Border();
                    vig.Background = vigBrush;
                    vig.IsHitTestVisible = false;
                    layered.Children.Add(vig);
                }
                if (scanBrush != null)
                {
                    var scan = new Border();
                    scan.Background = scanBrush;
                    scan.IsHitTestVisible = false;
                    layered.Children.Add(scan);
                }
                content = layered;
            }
            _win.Content = BuildResizeLayer(content);
            _win.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) Hide();
            };

            // Окно без рамки — тащим его мышью за любое свободное место, а на
            // чипах и кнопках «−/+» обычный клик, их не трогаем.
            //
            // Двигаем по сообщениям мыши самого окна: пока кнопка нажата, оно
            // захватывает мышь в Win32, и Windows шлёт ему WM_MOUSEMOVE, где бы
            // ни был курсор. Таймер и события WPF для этого не годятся — они
            // приходят с задержкой, а отпускание кнопки окно может и не увидеть
            // (окно уезжает из-под курсора).
            _win.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (NoDrag(e.OriginalSource as DependencyObject)) return;
                StartDrag();
                e.Handled = true;
            };

            _win.PreviewMouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                EndDrag();
            };
        }

        /// <summary>Заголовок раздела: мелкий, приглушённый, с воздухом сверху.</summary>
        TextBlock Section(string label)
        {
            var t = new TextBlock();
            t.Text = label;
            t.FontFamily = new FontFamily(Theme.FontUi);
            t.FontSize = Theme.Fs(10);
            t.Foreground = Theme.B(Theme.TextMid);
            t.Margin = new Thickness(0, 16, 0, 2);
            t.Tag = SecTag;
            return t;
        }

        const string SecTag = "section";

        /// <summary>
        /// Каждый раздел вкладки — «модуль» в рамке, как группа ОЗУ/ЦП на карточке: тонкая рамка
        /// GroupStroke, скругление GroupRadius, цветная метка у заголовка, при наведении рамка
        /// светлеет и появляется лёгкая заливка. Дети страницы между заголовками переносятся в рамку.
        /// </summary>
        void GroupSections(StackPanel page)
        {
            string[] accents = { Theme.RamColor, Theme.CpuColor, Theme.SsdColor, Theme.GpuColor, Theme.NetColor, Theme.HddColor };
            var items = new List<UIElement>();
            foreach (UIElement c in page.Children) items.Add(c);
            page.Children.Clear();

            StackPanel body = null;
            int n = 0;
            foreach (UIElement c in items)
            {
                FrameworkElement fe = c as FrameworkElement;
                if (fe != null && SecTag.Equals(fe.Tag))
                {
                    body = new StackPanel();
                    page.Children.Add(MakeModule(body));
                    fe.Margin = new Thickness(0, 0, 0, 2);
                    TextBlock title = fe as TextBlock;
                    DockPanel dock = fe as DockPanel;
                    if (title != null)
                    {
                        body.Children.Add(Titled(title, accents[n % accents.Length], null));
                    }
                    else
                    {
                        if (dock != null && dock.Children.Count > 0 && dock.Children[0] is TextBlock)
                        {
                            TextBlock lt = (TextBlock)dock.Children[0];
                            dock.Children.RemoveAt(0);
                            FrameworkElement left = Titled(lt, accents[n % accents.Length], null);
                            DockPanel.SetDock(left, Dock.Left);
                            dock.Children.Insert(0, left);
                        }
                        body.Children.Add(fe);
                    }
                    n++;
                }
                else if (body != null) body.Children.Add(c);
                else page.Children.Add(c);
            }
        }

        /// <summary>Заголовок раздела. Цветную полоску слева убрали по просьбе пользователя (08.12.2026).</summary>
        static FrameworkElement Titled(TextBlock t, string color, object unused)
        {
            t.Margin = new Thickness(0);
            t.VerticalAlignment = VerticalAlignment.Center;
            return t;
        }

        static Border MakeModule(UIElement body)
        {
            var b = new Border();
            b.Margin = new Thickness(0, 8, 0, 0);
            b.Padding = new Thickness(9, 8, 9, 9);
            b.CornerRadius = new CornerRadius(Theme.GroupRadius);
            b.BorderThickness = new Thickness(1);
            b.BorderBrush = Theme.B(Theme.StrokeStrong);
            b.Background = Brushes.Transparent;     // прозрачный, но принимает мышь — для MouseEnter
            b.Child = body;
            b.MouseEnter += delegate
            {
                b.BorderBrush = Theme.B(Theme.TextMid);
                b.Background = Theme.B(Theme.Fade(Theme.BtnHover, 0x0C));
            };
            b.MouseLeave += delegate
            {
                b.BorderBrush = Theme.B(Theme.StrokeStrong);
                b.Background = Brushes.Transparent;
            };
            return b;
        }

        /// <summary>Заголовок раздела с управлением справа: «ОПОВЕЩЕНИЯ — Вкл».</summary>
        DockPanel SectionRow(string label, UIElement control)
        {
            var row = new DockPanel();
            row.LastChildFill = false;
            row.Margin = new Thickness(0, 16, 0, 2);
            row.Tag = SecTag;

            TextBlock t = Section(label);
            t.Margin = new Thickness(0);
            t.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(t, Dock.Left);
            row.Children.Add(t);

            var right = new Border();
            right.HorizontalAlignment = HorizontalAlignment.Right;
            right.VerticalAlignment = VerticalAlignment.Center;
            right.Child = control;
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(right);

            return row;
        }

        /// <summary>Строка «подпись слева — управление справа».</summary>
        DockPanel Line(string label, UIElement control)
        {
            return Line(label, control, null);
        }

        /// <summary>То же, но с цветной точкой перед подписью (как на карточке).</summary>
        DockPanel Line(string label, UIElement control, string dotColor)
        {
            var row = new DockPanel();
            row.LastChildFill = false;
            row.Margin = new Thickness(0, 7, 0, 0);

            var left = new StackPanel();
            left.Orientation = Orientation.Horizontal;
            left.Margin = new Thickness(0, 0, 12, 0);   // зазор до управления справа (иначе при авто-ширине они слипаются)
            if (dotColor != null)
            {
                var dot = new System.Windows.Shapes.Ellipse();
                dot.Width = 6;
                dot.Height = 6;
                dot.Fill = Theme.B(dotColor);
                dot.VerticalAlignment = VerticalAlignment.Center;
                dot.Margin = new Thickness(0, 0, 7, 0);
                left.Children.Add(dot);
            }

            var text = new TextBlock();
            text.Text = label;
            text.FontFamily = new FontFamily(Theme.FontUi);
            text.FontSize = Theme.Fs(11);
            text.Foreground = Theme.B(Theme.TextMid);
            text.VerticalAlignment = VerticalAlignment.Center;
            left.Children.Add(text);

            DockPanel.SetDock(left, Dock.Left);
            row.Children.Add(left);

            // Border, а не StackPanel: панель с горизонтальной ориентацией
            // меряет детей бесконечной шириной, и WrapPanel внутри неё никогда
            // бы не переносил чипы. Border передаёт ограничение дальше.
            var right = new Border();
            right.HorizontalAlignment = HorizontalAlignment.Right;
            right.VerticalAlignment = VerticalAlignment.Center;
            right.Child = control;
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(right);

            return row;
        }

        /// <summary>Чип-переключатель: включённый — светлее и с ярким текстом.</summary>
        Border Toggle(string label, out TextBlock text)
        {
            text = new TextBlock();
            text.Text = label;
            text.FontFamily = new FontFamily(Theme.FontUi);
            text.FontSize = Theme.Fs(10.5);
            text.Foreground = Theme.B(Theme.TextMid);
            text.VerticalAlignment = VerticalAlignment.Center;

            var b = new Border();
            b.CornerRadius = new CornerRadius(Theme.RadiusPill);
            b.Padding = new Thickness(Theme.ChipPadX + 1, 4, Theme.ChipPadX + 1, 4);
            b.Background = Brushes.Transparent;
            b.BorderThickness = new Thickness(1);   // место под красную рамку отказа
            b.BorderBrush = Theme.B(Theme.Accent);
            b.Child = text;
            b.Cursor = Cursors.Hand;
            b.Margin = new Thickness(6, 0, 0, 0);
            b.Tag = NoDragTag;
            b.MouseEnter += delegate { Hover(b, true); };
            b.MouseLeave += delegate { Hover(b, false); };
            return b;
        }

        /// <summary>
        /// Цветной отклик при наведении, как у групп на карточке: заливка BtnHover и светлая рамка.
        /// Включённое состояние запоминается в Uid (его ставит Paint), чтобы вернуть как было.
        /// </summary>
        static void Hover(Border chip, bool over)
        {
            bool on = chip.Uid == "1";
            chip.Background = on ? Theme.B(Theme.Accent) : (over ? Theme.B(Theme.BtnHover) : Brushes.Transparent);
            chip.BorderBrush = Theme.B(Theme.Accent);
        }

        /// <summary>Чип масштаба: «90%» — нажатие сразу применяет его к карточке.</summary>
        Border ScaleChip(double scale, out TextBlock text)
        {
            Border b = Toggle(string.Format(Inv, "{0:0}%", scale * 100), out text);
            b.MouseLeftButtonUp += delegate { _widget.SetUserScale(scale); Refresh(); };
            return b;
        }

        /// <summary>Кнопка «−» / «+» рядом с порогом.</summary>
        Border Mini(string glyph)
        {
            var text = new TextBlock();
            text.Text = glyph;
            text.FontFamily = new FontFamily(Theme.FontUi);
            text.FontSize = Theme.Fs(13);
            text.Foreground = Theme.B(Theme.TextHi);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            text.VerticalAlignment = VerticalAlignment.Center;

            var b = new Border();
            b.Width = 22;
            b.Height = 22;
            b.CornerRadius = new CornerRadius(Theme.GroupRadius);
            b.Background = Theme.B(Theme.StrokeSoft);
            b.Child = text;
            b.Cursor = Cursors.Hand;
            b.Tag = NoDragTag;

            b.MouseEnter += delegate { b.Background = Theme.B(Theme.BtnHover); b.BorderBrush = Theme.B(Theme.Stroke); };
            b.MouseLeave += delegate { b.Background = Theme.B(Theme.StrokeSoft); b.BorderBrush = Brushes.Transparent; };
            b.BorderThickness = new Thickness(1);
            return b;
        }

        /// <summary>Число порога — та же гарнитура, что и значения на карточке.</summary>
        TextBlock LimitValue()
        {
            var t = new TextBlock();
            t.FontFamily = new FontFamily(Theme.FontNum);
            t.FontSize = Theme.Fs(13);
            t.FontWeight = FontWeights.SemiBold;
            t.Foreground = Theme.B(Theme.TextHi);
            t.MinWidth = 46;
            t.TextAlignment = TextAlignment.Center;
            Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
            t.VerticalAlignment = VerticalAlignment.Center;
            return t;
        }
    }
}
