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
    /// <summary>Карточка виджета — часть: окно, уведомления и плашки, база подсказок.</summary>
    public partial class Widget
    {
        // ---------------------------------------------------------------- окно

        void BuildWindow()
        {
            _brNormal = Theme.B(Theme.TextHi);
            _brWarn = Theme.B(Theme.WarnColor);
            _brBarGood = Theme.B(Theme.BarGood);
            _brBarGoodTrack = Theme.B(Theme.Fade(Theme.BarGood, 0x80));
            _brBarWarn = Theme.B(Theme.BarWarn);
            _brBarWarnTrack = Theme.B(Theme.Fade(Theme.BarWarn, 0x80));
            _brBarCrit = Theme.B(Theme.BarCrit);
            _brBarCritTrack = Theme.B(Theme.Fade(Theme.BarCrit, 0x80));
            _brGroupStroke = Theme.B(Theme.GroupStroke);
            _brGroupHover = Theme.B(Theme.Accent);
            _brBtnIdle = Brushes.Transparent;
            _brBtnHover = Theme.B(Theme.BtnHover);
            _brBtnBusy = Theme.B(Theme.BtnBusy);
            _brDim = Theme.B(Theme.TextMid);
            _brNetVal = _brNormal;

            _card = (Border)XamlReader.Parse(ThemedXaml());
            _scaleXf = new ScaleTransform(1, 1);

            _root = (StackPanel)_card.FindName("root");

            _valCpu = (TextBlock)_card.FindName("valCpu");
            _valRam = (TextBlock)_card.FindName("valRam");
            _valGpu = (TextBlock)_card.FindName("valGpu");
            _valNet = (TextBlock)_card.FindName("valNet");
            _lblRam = (TextBlock)_card.FindName("lblRam");
            _lblCpu = (TextBlock)_card.FindName("lblCpu");
            _lblGpu = (TextBlock)_card.FindName("lblGpu");
            _lblNet = (TextBlock)_card.FindName("lblNet");
            _grpRam = (Border)_card.FindName("grpRam");
            _grpCpu = (Border)_card.FindName("grpCpu");
            _grpGpu = (Border)_card.FindName("grpGpu");
            _grpNet = (Border)_card.FindName("grpNet");
            _barRam = (Border)_card.FindName("barRam");
            _barCpu = (Border)_card.FindName("barCpu");
            _barGpu = (Border)_card.FindName("barGpu");
            _barNet = (Border)_card.FindName("barNet");
            _btn = (Border)_card.FindName("btn");
            _btnGlyph = (TextBlock)_card.FindName("btnGlyph");
            _btnCfg = (Border)_card.FindName("btnCfg");
            _btnCfgGlyph = (TextBlock)_card.FindName("btnCfgGlyph");
            _btnDash = (Border)_card.FindName("btnDash");

            _animTimer = new DispatcherTimer();
            _animTimer.Interval = TimeSpan.FromMilliseconds(30);
            _animTimer.Tick += delegate { AnimTick(); };

            // диски нужны до BuildTips: у каждого своя группа и подсказка
            Hardware.WarmUp();
            BuildDiskGroups(Hardware.Current);

            BuildToast();
            BuildAlert();
            BuildTips();
            StartAutostartWatch();

            _win = new Window();
            _win.WindowStyle = WindowStyle.None;
            _win.AllowsTransparency = true;
            _win.Background = Brushes.Transparent;
            _win.ShowInTaskbar = false;
            _win.Title = Lang.S("Виджет системы", "System widget");
            _win.ResizeMode = ResizeMode.NoResize;
            _win.SizeToContent = SizeToContent.WidthAndHeight;
            _win.WindowStartupLocation = WindowStartupLocation.Manual;
            _win.Topmost = true;
            _win.Opacity = 0;          // покажемся только когда встанем на место
            // карточка + уголок изменения размера поверх неё (правый нижний угол);
            // масштаб вешаем на общий слой — уголок уменьшается вместе с карточкой
            var host = new Grid();
            host.LayoutTransform = _scaleXf;
            host.Children.Add(_card);
            BuildResizeGrip(host);
            _win.Content = host;

            LoadState();
            ApplyLayout();
            if (_hasState) _win.Topmost = _stateTopmost;

            if (File.Exists(_iconPath))
            {
                try { _win.Icon = new BitmapImage(new Uri(_iconPath)); } catch { }
            }

            HookMouse();
            HookButton();
            HookGroups();

            _win.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                Action h = MenuRequested;
                if (h != null) h();
            };

            _win.Loaded += OnLoaded;
            _win.DpiChanged += OnDpiChanged;
            // высота кнопок подгоняется под высоту рамок-строк (шрифт/плотность могут меняться)
            _root.LayoutUpdated += delegate { SyncButtonHeight(); };

            ApplyLanguage();
        }

        /// <summary>
        /// К чему прижимать плашку по горизонтали. Подсказки выравниваем по краям
        /// самой карточки, а не по элементу, на который навели: длинная подсказка
        /// кнопки иначе уезжала бы сильно правее панели.
        /// </summary>
        enum PillAlign { Left, Center, Right }

        /// <summary>
        /// Плашка сообщения. Один вид на всё: и уведомление «Освобождено …»,
        /// и подсказки при наведении на карточку и на кнопку очистки.
        /// </summary>
        Border MakePill(out TextBlock text)
        {
            return Theme.Pill(out text);
        }

        void BuildToast()
        {
            Border body = MakePill(out _toastText);

            _toast = new Popup();
            _toast.AllowsTransparency = true;
            _toast.StaysOpen = true;
            _toast.PlacementTarget = _card;
            _toast.Placement = PlacementMode.Top;
            _toast.VerticalOffset = -6;
            _toast.PopupAnimation = PopupAnimation.Fade;
            _toast.Child = body;
            _toast.Opened += delegate { FixPopupDeferred((Visual)_toast.Child, PillAlign.Right); };
        }

        /// <summary>
        /// Плашка тревоги. Геометрия та же, что у остальных плашек: над карточкой,
        /// прижата к её правому краю.
        /// </summary>
        void BuildAlert()
        {
            TextBlock text;
            Border body = Theme.AlertPill(out text);
            _alertText = text;

            _alert = new Popup();
            _alert.AllowsTransparency = true;
            _alert.StaysOpen = true;
            _alert.PlacementTarget = _card;
            _alert.Placement = PlacementMode.Top;
            _alert.VerticalOffset = -6;
            _alert.PopupAnimation = PopupAnimation.Fade;
            _alertBody = body;
            _alert.Child = body;
            _alert.Opened += delegate { FixPopupDeferred((Visual)_alert.Child, PillAlign.Right); };

            // Тревога по ЦП или ОЗУ кликабельна: открывает «топ процессов».
            body.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (!_alertKind.HasValue) return;
                ProcessPanel.Kind k = _alertKind.Value == AlertKind.Cpu
                    ? ProcessPanel.Kind.Cpu : ProcessPanel.Kind.Ram;
                _alert.IsOpen = false;
                _alertUntil = null;
                // уже открытую плашку того же вида не закрываем — человек хотел её видеть
                if (_procPopup == null || !_procPopup.IsOpen || _procKind != k) ToggleProcPanel(k);
            };
        }

        // Какая тревога сейчас на плашке (null — не по ЦП/ОЗУ, клик ничего не делает)
        AlertKind? _alertKind;
        Border _alertBody;

        void OnAlert(AlertKind kind, double value)
        {
            string msg;
            if (kind == AlertKind.Ram)
                msg = string.Format(Inv, Lang.S("ОЗУ {0:0}% · память почти заполнена",
                                                "RAM {0:0}% · memory almost full"), value);
            else if (kind == AlertKind.Cpu)
                msg = string.Format(Inv, Lang.S("ЦП {0:0}% · процессор перегружен",
                                                "CPU {0:0}% · processor overloaded"), value);
            else if (kind == AlertKind.Disk)
                msg = string.Format(Inv, Lang.S("Диски {0:0}% · накопитель перегружен",
                                                "Disks {0:0}% · drive overloaded"), value);
            else
                msg = string.Format(Inv, Lang.S("ГП {0:0}% · видеокарта перегружена",
                                                "GPU {0:0}% · graphics card overloaded"), value);

            bool clickable = kind == AlertKind.Cpu || kind == AlertKind.Ram;
            string brief = IncidentAnalyzer.BriefFor(kind);
            if (brief.Length > 0) msg += " · " + brief;
            if (clickable)
                msg += Lang.S(" · клик — что грузит", " · click for top processes");

            ShowAlert(msg);
            if (clickable && _win.IsVisible)
            {
                _alertKind = kind;
                _alertBody.Cursor = Cursors.Hand;
                // времени на то, чтобы навести курсор, нужно чуть больше
                if (_alertUntil.HasValue) _alertUntil = DateTime.Now.AddSeconds(8);
            }
        }

        /// <summary>Заряд устройства ушёл ниже порога из alerts.json.</summary>
        void OnPeripheralLow(Peripheral p)
        {
            string msg = string.Format(Inv,
                Lang.S("{0} {1}% · низкий заряд", "{0} {1}% · low battery"),
                p.KindName, p.Battery);
            ShowAlert(msg);
        }

        /// <summary>На томе почти не осталось свободного места.</summary>
        void OnDiskFreeLow(string drive, double freeGB, double pct)
        {
            string msg = string.Format(Inv,
                Lang.S("Диск {0} · свободно {1:0.#} ГБ ({2:0}%)",
                       "Disk {0} · {1:0.#} GB free ({2:0}%)"),
                drive, freeGB, pct);
            ShowAlert(msg);
        }

        /// <summary>
        /// Показать тревогу. Виджет на экране — плашка над карточкой в общем стиле;
        /// виджет свёрнут в трей — уведомление от значка, иначе его просто не увидят.
        /// </summary>
        public void ShowAlert(string msg)
        {
            if (_alerts != null && _alerts.InQuiet()) return;
            // прямой вызов — тревога не по ЦП/ОЗУ; OnAlert потом выставит вид сам
            _alertKind = null;
            if (_alertBody != null) _alertBody.ClearValue(FrameworkElement.CursorProperty);

            if (!_win.IsVisible)
            {
                // карточка скрыта: уведомление от значка — но не поверх игры,
                // презентации или режима фокусировки
                if (!_autoHidden && !Native.UserBusy()) _host.ShowBalloon(msg);
                return;
            }

            _toast.IsOpen = false;        // две плашки одновременно не нужны
            _toastUntil = null;

            _alertText.Text = msg;
            _alert.IsOpen = true;
            _alertUntil = DateTime.Now.AddSeconds(5);
        }

        /// <summary>Нейтральная плашка об итоге действия — не тревога, без красного.</summary>
        void ShowNote(string msg)
        {
            if (_alerts != null && _alerts.ForceQuiet) return;      // полный экран: не мешаем
            if (!_win.IsVisible)
            {
                _host.ShowBalloon(msg);
                return;
            }
            _alert.IsOpen = false;
            _alertUntil = null;
            _toastText.Text = msg;
            _toast.IsOpen = true;
            _toastUntil = DateTime.Now.AddSeconds(3);
        }
    }
}
