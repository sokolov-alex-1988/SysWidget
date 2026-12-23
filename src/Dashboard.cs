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
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;

namespace SysWidget
{
    /// <summary>
    /// Главное окно мониторинга: панели с графиками и показателями (DashboardBody.cs).
    /// Компактная карточка остаётся как есть, а это — «развёрнутый» вид для случаев,
    /// когда нужно видеть больше: график за минуту, 10 минут, час или сутки,
    /// значение и время под курсором.
    /// </summary>
    public sealed partial class Dashboard
    {
        static readonly IFormatProvider Inv = CultureInfo.InvariantCulture;

        const double DefW = 1240, DefH = 660, MinW = 1240, MinH = 280;   // высоту дальше ведёт UpdateMinHeight

        // --- оформление окна целиком берётся из Theme: цвета, шрифты, радиусы и рамки те же,
        // что у карточки виджета, плашек и настроек. Здесь только короткие имена для частых значений.
        static string cWin { get { return Theme.Bg; } }
        static string cWinTop { get { return Theme.BgTop; } }              // фон окна — тот же градиент, что у карточки
        static string cWinBottom { get { return Theme.BgBottom; } }
        static string cFrame { get { return Theme.TextMid; } }             // рамка окна: заметная линия по периметру
        static string cEdge { get { return Theme.GroupStroke; } }          // рамки блоков, как у строк карточки
        static string cCard { get { return Theme.Surface; } }              // заливка блоков, как у плашек
        static string cHi { get { return Theme.TextHi; } }
        static string cMid { get { return Theme.TextMid; } }
        static string cLabel { get { return Theme.TextLabel; } }
        static string cAccent { get { return Theme.Accent; } }             // заголовки, активные вкладки, колокольчик
        static string cOk { get { return Theme.OkColor; } }                // «всё в порядке»

        static Brush Vertical(string top, string bottom)
        {
            var b = new LinearGradientBrush(
                (Color)ColorConverter.ConvertFromString(top),
                (Color)ColorConverter.ConvertFromString(bottom), 90);
            b.Freeze();
            return b;
        }

        readonly Widget _w;
        readonly string _file;

        Window _win;
        ScrollViewer _scroll;
        Panel _host;
        bool _fitAuto = true;      // высоту ведёт содержимое, пока окно не меняли мышью
        double _lastAutoH;         // последняя высота, выставленная подгонкой: от неё отличаем ручное изменение

        int _period;       // период графика: 0 — 1 мин, 1 — 10 мин, 2 — 1 ч, 3 — 24 ч
        // положение — в физических пикселях экрана, как у окна настроек: так оно не зависит
        // от масштаба монитора. Window.Left/Top (DIP) при разных масштабах на двух мониторах
        // сдвигали окно при каждом открытии.
        int _posX, _posY;
        bool _hasPos;
        double _width = DefW, _height = DefH;      // размер — в DIP, как задаёт Window.Width/Height

        Action _periodRefresh;      // обновить подпись выпадающего фильтра периода
        FrameworkElement _head;
        bool _dragging;             // идёт перетаскивание грани или перемещение окна (WM_ENTERSIZEMOVE)
        Border _scanLayer, _vigLayer;
        System.Windows.Controls.Canvas _resizeGrip;

        /// <summary>Подписи периодов графика для выпадающего фильтра.</summary>
        static string[] PeriodNames()
        {
            return new[] { Lang.S("1 мин", "1 min"), Lang.S("10 мин", "10 min"), Lang.S("1 ч", "1 h"), Lang.S("24 ч", "24 h") };
        }

        public Dashboard(Widget w)
        {
            _w = w;
            _file = AppPaths.File_("dashboard.json");
            Load();
        }

        public bool IsOpen { get { return _win != null && _win.IsVisible && _win.WindowState != WindowState.Minimized; } }

        /// <summary>Число вкладок для дымового прогона.</summary>
        public int SmokeTabCount { get { return TabCount; } }

        /// <summary>Показать вкладку i и обновить её (дымовой прогон); возвращает строку отчёта.</summary>
        public string SmokeSelect(int i, SysStats s)
        {
            try
            {
                if (_win == null) return "tab " + i + ": no window";
                SetTab(i);
                if (s != null) Refresh(s);
                _win.UpdateLayout();
                return "tab " + i + " " + (_tabNames[i] ?? "") + " " + (_tab == i ? "ok" : "FAIL current=" + _tab);
            }
            catch (Exception ex)
            {
                ErrorLog.Write("smoke tab " + i, ex);
                return "tab " + i + ": FAIL " + ex.GetType().Name + " " + ex.Message;
            }
        }

        /// <summary>Сколько точек ряда укладывается по ширине графика: число замеров за период при текущей частоте обновления.</summary>
        int Points
        {
            get
            {
                int span = Widget.DashPeriodSec[_period];
                if (_period >= 2) return span / 60;      // длинные периоды — по минутам
                return Math.Max(2, (int)Math.Round(span * 1000.0 / Math.Max(100, Prefs.UpdateMs)));
            }
        }

        // ------------------------------------------------------------ показ

        public void Show()
        {
            if (_win == null) Build();
            _minPaused = false;
            _w.RequestDetails();      // ближайший замер отдаст ядра/частоты/GPU по процессам

            // показываем невидимым, ставим на место и только потом проявляем —
            // иначе окно мелькнуло бы в углу экрана
            _win.Opacity = 0;
            _win.Show();
            if (_busyTimer != null) _busyTimer.Start();
            ProcActivate(_tab == 1);
            SvcActivate(_tab == 2);
            AutoActivate(_tab == 3);
            LogActivate(_tab == 4);
            NetActivate(_tab == 5);
            DrvActivate(_tab == 6);
            HistActivate(_tab == 7);
            SchedActivate(_tab == 8);
            DxActivate(_tab == 9);
            AdbActivate(_tab == TabAndroid);
            ChronoActivate(_tab == TabChrono);
            AutoPilotActivate(_tab == TabAutoPilot);
            MaintActivate(_tab == TabMaint);
            CheckActivate(_tab == TabCheck);
            EnergyActivate(_tab == TabEnergy);
            WatchdogActivate(_tab == TabWatchdog);
            WebActivate(_tab == TabWeb);
            OptimizeActivate(_tab == TabOptimize);
            GamesActivate(_tab == TabGames);
            if (_win.WindowState == WindowState.Minimized) _win.WindowState = WindowState.Normal;
            SysStats s = _w.LastStats;
            if (s != null) Refresh(s);
            _win.UpdateLayout();
            UpdateMinHeight();      // в списке окно сразу получает высоту по строкам, до расстановки на место
            _win.UpdateLayout();
            Place();
            _win.Opacity = 1;
            _win.Activate();
        }

        public void Hide()
        {
            if (_win != null) _win.Close();
        }

        public void Close()
        {
            if (_win != null) { try { _win.Close(); } catch { } }
        }

        bool _minPaused;

        /// <summary>Свёрнутое окно не обновляет данные: таймеры вкладок, часы и плашка «идёт загрузка» стоят до возврата.</summary>
        void PauseWhenMinimized(bool minimized)
        {
            if (minimized)
            {
                if (_minPaused) return;
                _minPaused = true;
                StopTabActivity();
                return;
            }
            if (!_minPaused) return;
            _minPaused = false;
            if (_win == null) return;
            if (_busyTimer != null) _busyTimer.Start();
            StartClock();
            ProcActivate(_tab == 1);
            SvcActivate(_tab == 2);
            AutoActivate(_tab == 3);
            LogActivate(_tab == 4);
            NetActivate(_tab == 5);
            DrvActivate(_tab == 6);
            HistActivate(_tab == 7);
            SchedActivate(_tab == 8);
            DxActivate(_tab == 9);
            AdbActivate(_tab == TabAndroid);
            ChronoActivate(_tab == TabChrono);
            AutoPilotActivate(_tab == TabAutoPilot);
            MaintActivate(_tab == TabMaint);
            CheckActivate(_tab == TabCheck);
            EnergyActivate(_tab == TabEnergy);
            WatchdogActivate(_tab == TabWatchdog);
            WebActivate(_tab == TabWeb);
            OptimizeActivate(_tab == TabOptimize);
            GamesActivate(_tab == TabGames);
        }

        /// <summary>Остановить периодические обновления всех вкладок и часы (закрытие или сворачивание окна).</summary>
        void StopTabActivity()
        {
            if (_busyTimer != null) _busyTimer.Stop();
            StopClock();
            ProcActivate(false);
            SvcActivate(false);
            AutoActivate(false);
            LogActivate(false);
            NetActivate(false);
            DrvActivate(false);
            HistActivate(false);
            SchedActivate(false);
            AdbActivate(false);
            ChronoActivate(false);
            OptimizeActivate(false);
            GamesActivate(false);
        }

        // ------------------------------------------------------------ сборка

        void Build()
        {
            _win = new Window();
            _win.Title = Lang.S("SysWidget — мониторинг", "SysWidget — monitor");
            _win.WindowStyle = WindowStyle.None;
            _win.ResizeMode = ResizeMode.CanResize;
            _win.ShowInTaskbar = true;       // пока окно открыто, у него есть кнопка на панели задач: «Свернуть» уводит туда, и оттуда же окно возвращается
            _win.Background = Theme.B(cWin);
            _win.MinWidth = MinW;
            _win.MinHeight = MinH;
            _win.Width = _width;
            _win.Height = _height;
            _win.UseLayoutRounding = true;
            _win.SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(_win, TextFormattingMode.Display);

            try
            {
                string ico = Path.Combine(AppPaths.AppDir, "icon.ico");
                if (File.Exists(ico)) _win.Icon = BitmapFrame.Create(new Uri(ico));
            }
            catch { }

            WindowChrome.SetWindowChrome(_win, new WindowChrome
            {
                CaptionHeight = 0,
                // размер меняется за правый край и за правый нижний угол (и по нижнему краю);
                // перетаскивание за левую и верхнюю грани в WPF дёргалось — там зон ресайза нет
                ResizeBorderThickness = new Thickness(0, 0, 6, 6),
                GlassFrameThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0),     // иначе WPF обрезает окно регионом со скруглёнными углами и рамка в углах рвётся
                UseAeroCaptionButtons = false
            });

            _win.WindowStartupLocation = WindowStartupLocation.Manual;     // место ставит Place()
            // До Place() окно показывается за пределами экранов: Opacity у окна без прозрачности
            // не действует, и иначе оно на 40–50 мс мелькало бы в углу первого монитора
            // (WPF ставит окно в (100;100) основного экрана), а потом прыгало на своё место.
            _win.Left = -20000;
            _win.Top = -20000;

            const double FrameEdge = 1;      // толщина рамки окна — 1 px, как у компактной карточки
            var frame = new Border();
            frame.BorderBrush = Theme.B(cFrame);
            frame.BorderThickness = new Thickness(FrameEdge);
            frame.Background = Vertical(cWinTop, cWinBottom);

            // Windows 11: линию DWM красим в тот же цвет, что и собственную рамку; скруглений нет —
            // углы острые. Собственная рамка в 1 px остаётся: она совпадает с линией DWM по толщине,
            // но гарантированно видна и на Windows 10, и при любом масштабе.
            _win.SourceInitialized += delegate
            {
                Color stroke = (Color)ColorConverter.ConvertFromString(cFrame);
                Color bg = (Color)ColorConverter.ConvertFromString(cWin);
                double a = stroke.A / 255.0;
                int r = (int)Math.Round(stroke.R * a + bg.R * (1 - a));
                int g = (int)Math.Round(stroke.G * a + bg.G * (1 - a));
                int bl = (int)Math.Round(stroke.B * a + bg.B * (1 - a));
                // без скругления (DWMWCP_DONOTROUND) и с цветной рамкой
                IntPtr hw = new WindowInteropHelper(_win).Handle;
                Native.RoundCorners(hw, r | (g << 8) | (bl << 16));

                // размеры окна при разворачивании на весь экран задаём сами (см. MaxHook)
                HwndSource src = HwndSource.FromHwnd(new WindowInteropHelper(_win).Handle);
                if (src != null) src.AddHook(MaxHook);
            };

            var shell = new Grid();
            shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });      // строка состояния

            // под заголовком — тонкая линия: при прокрутке плитки уходят под неё,
            // а не обрезаются вплотную к чипам
            var headBox = new StackPanel();
            _menuBar = BuildMenuBar();
            headBox.Children.Add(_menuBar);                 // меню («Файл», «Вид»…) — сверху, над вкладками
            headBox.Children.Add(BuildHeaderDl());          // вкладки, периоды, часы и кнопки окна
            var sep = new Border();
            sep.Height = 1;
            sep.Background = Theme.B(Theme.StrokeSoft);
            headBox.Children.Add(sep);
            headBox.Children.Add(BuildSectionBar());      // разделы составных вкладок («Запуск», «История»)
            Grid.SetRow(headBox, 0);
            shell.Children.Add(headBox);

            _scroll = new ScrollViewer();
            _scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            // поля уходят в отступ панели блоков (_host), поэтому область прокрутки без своих полей
            _scroll.Padding = new Thickness(0);
            _scroll.Focusable = false;
            _scroll.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), SettingsWindow.ScrollBarStyle());
            _scroll.SizeChanged += delegate { ScheduleFit(); };
            // верхний край области прокрутки мягко затухает в цвет фона
            var fade = new System.Windows.Shapes.Rectangle();
            fade.Height = 8;
            fade.VerticalAlignment = VerticalAlignment.Top;
            fade.IsHitTestVisible = false;
            fade.Margin = new Thickness(0, 0, 10, 0);       // справа оставляем полосу прокрутки
            fade.Fill = new LinearGradientBrush(
                (Color)ColorConverter.ConvertFromString(cWinTop),
                (Color)ColorConverter.ConvertFromString(Theme.Fade(cWinTop, 0)),
                90);

            var body = new Grid();
            body.Children.Add(_scroll);
            body.Children.Add(fade);
            _fade = fade;
            _procHost = BuildProcView();
            body.Children.Add(_procHost);
            _svcHost = BuildSvcView();
            body.Children.Add(_svcHost);
            _autoHost = BuildAutoView();
            body.Children.Add(_autoHost);
            _logHost = BuildLogView();
            body.Children.Add(_logHost);
            _netHost = BuildNetView();
            body.Children.Add(_netHost);
            _drvHost7 = BuildDrvView();
            body.Children.Add(_drvHost7);
            _histHost = BuildHistView();
            body.Children.Add(_histHost);
            _schedHost = BuildSchedView();
            body.Children.Add(_schedHost);
            _dxHost = BuildDxView();
            body.Children.Add(_dxHost);
            _androidHost = BuildAndroidView();
            body.Children.Add(_androidHost);
            _chronoHost = BuildChronoView();
            body.Children.Add(_chronoHost);
            _apHost = BuildAutoPilotView();
            body.Children.Add(_apHost);
            _maintHost = BuildMaintView();
            body.Children.Add(_maintHost);
            _checkHost = BuildCheckView();
            body.Children.Add(_checkHost);
            _energyHost = BuildEnergyView();
            body.Children.Add(_energyHost);
            _wdHost = BuildWatchdogView();
            body.Children.Add(_wdHost);
            _webHost = BuildWebView();
            body.Children.Add(_webHost);
            _optHost = BuildOptimizeView();
            body.Children.Add(_optHost);
            _gamesHost = BuildGamesView();
            body.Children.Add(_gamesHost);
            body.Children.Add(BuildBusyPill());      // общий индикатор загрузки поверх всех вкладок
            Grid.SetRow(body, 1);
            shell.Children.Add(body);
            _statusBar = BuildStatusBar();
            Grid.SetRow(_statusBar, 2);
            shell.Children.Add(_statusBar);

            Brush scanBrush = TermFx.ScanBrush(), vigBrush = TermFx.Vignette();
            _scanLayer = null; _vigLayer = null;
            // насечка в правом нижнем углу: три диагональные полоски — сюда (за правый край) тянуть ширину
            var rootUi = new Grid();
            rootUi.Children.Add(shell);
            var grip = new System.Windows.Controls.Canvas();
            grip.Width = 14;
            grip.Height = 14;
            grip.HorizontalAlignment = HorizontalAlignment.Right;
            grip.VerticalAlignment = VerticalAlignment.Bottom;
            grip.Margin = new Thickness(0, 0, 4, 4);
            grip.IsHitTestVisible = false;
            grip.Opacity = 0.85;
            Brush gripBrush = Theme.B(Theme.TextMid);
            double[][] gseg =
            {
                new[] { 9.5, 12.5, 12.5, 9.5 },
                new[] { 6.5, 12.5, 12.5, 6.5 },
                new[] { 3.5, 12.5, 12.5, 3.5 }
            };
            for (int i = 0; i < gseg.Length; i++)
            {
                var ln = new System.Windows.Shapes.Line();
                ln.X1 = gseg[i][0]; ln.Y1 = gseg[i][1]; ln.X2 = gseg[i][2]; ln.Y2 = gseg[i][3];
                ln.Stroke = gripBrush;
                ln.StrokeThickness = 1;
                grip.Children.Add(ln);
            }
            _resizeGrip = grip;
            rootUi.Children.Add(grip);
            rootUi.Children.Add(BuildPaletteOverlay());      // командная палитра Ctrl+K поверх всего окна
            if (scanBrush != null || vigBrush != null)
            {
                // «Терминал» и «Консоль» с включёнными эффектами: линии развёртки и виньетка поверх всего окна; мыши не мешают
                var layered = new Grid();
                layered.Children.Add(rootUi);
                if (vigBrush != null)
                {
                    var vig = new Border();
                    vig.Background = vigBrush;
                    vig.IsHitTestVisible = false;
                    layered.Children.Add(vig);
                    _vigLayer = vig;
                }
                if (scanBrush != null)
                {
                    var scan = new Border();
                    scan.Background = scanBrush;
                    scan.IsHitTestVisible = false;
                    layered.Children.Add(scan);
                    _scanLayer = scan;
                }
                frame.Child = layered;
            }
            else frame.Child = rootUi;
            _win.Content = frame;

            _win.KeyDown += delegate(object s, KeyEventArgs e)
            {
                int hg = HotGroup(e.Key);
                if (e.Key == Key.K && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
                {
                    e.Handled = true;
                    if (_palOpen) ClosePalette(); else OpenPalette();
                }
                else if (e.Key == Key.Escape) Hide();
                else if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && hg >= 0 && hg < _groupLast.Length) SetTab(_groupLast[hg]);
                else if (e.Key == Key.F5 && _tab != 0) { ChromeRefresh(); e.Handled = true; }
                else if (e.Key == Key.S && (Keyboard.Modifiers & ModifierKeys.Control) != 0 && _tab != 0) { ExportCsv(); e.Handled = true; }
            };
            _win.Closing += delegate { Save(); };      // пока окно живо, положение ещё можно прочитать
            _win.SizeChanged += delegate(object s, SizeChangedEventArgs e)
            {
                // высота изменилась не нами — пользователь тянет край: подгонку выключаем
                if (_fitAuto && e.HeightChanged && _lastAutoH > 0 && Math.Abs(e.NewSize.Height - _lastAutoH) > 3)
                    _fitAuto = false;
            };

            // Окно без рамки при разворачивании на весь экран выходит за рабочую область на толщину
            // невидимой рамки (около 9 пикселей с каждой стороны): край содержимого оказывался за экраном.
            // Возвращаем его внутрь полем, равным измеренному выходу.
            _win.StateChanged += delegate
            {
                PauseWhenMinimized(_win.WindowState == WindowState.Minimized);
                if (_win.WindowState != WindowState.Maximized)
                {
                    frame.Margin = new Thickness(0);
                    frame.BorderThickness = new Thickness(FrameEdge);      // в обычном окне рамка по периметру видна
                    return;
                }
                frame.BorderThickness = new Thickness(0);      // развёрнуто на весь экран — рамка не нужна
                _win.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)delegate
                {
                    try
                    {
                        IntPtr hh = new WindowInteropHelper(_win).Handle;
                        Native.RECT pr;
                        Native.RECT wa = new Native.RECT();
                        if (!Native.GetWindowRect(hh, out pr)) return;
                        if (!Native.GetWorkAreaAt(pr.Left + pr.Width / 2, pr.Top + pr.Height / 2, out wa)) return;
                        double k = VisualTreeHelper.GetDpi(_win).DpiScaleX;
                        if (k <= 0) k = 1;
                        frame.Margin = new Thickness(
                            Math.Max(0, wa.Left - pr.Left) / k, Math.Max(0, wa.Top - pr.Top) / k,
                            Math.Max(0, pr.Right - wa.Right) / k, Math.Max(0, pr.Bottom - wa.Bottom) / k);
                    }
                    catch (Exception ex) { ErrorLog.Write("dashboard maximize margin", ex); }
                });
            };
            _win.Closed += delegate { StopTabActivity(); if (_dxUpdTimer != null) _dxUpdTimer.Stop(); if (_dxScanTimer != null) { _dxScanTimer.Stop(); _dxScanTimer = null; } if (_dxDupTimer != null) { _dxDupTimer.Stop(); _dxDupTimer = null; } _dx = null; _dxData = null; _pc = null; _sc = null; _win = null; _topSampler = null; _topProcs = null; };

            UpdateChips();
            BuildBodyDl();
            ApplyTab();
        }

        /// <summary>Чип в стиле окна настроек: мягкая заливка, при наведении — рамка.</summary>
        Border Chip(string label, Action click, out TextBlock text)
        {
            return Chip(label, click, out text, Theme.ChipPadX);
        }

        /// <summary>Чип с заданным боковым отступом: у текстовых переключателей он меньше, чтобы рамка была ближе к тексту.</summary>
        Border Chip(string label, Action click, out TextBlock text, double padX)
        {
            var t = new TextBlock();
            t.Text = label;
            t.FontFamily = new FontFamily(Theme.FontUi);
            t.FontSize = Theme.Fs(10.5);
            t.Foreground = Theme.B(cMid);
            t.VerticalAlignment = VerticalAlignment.Center;
            t.Padding = new Thickness(0, 0, 2, 0);      // запас справа: при дробном масштабе экрана последняя буква иначе обрезается

            var b = new Border();
            b.CornerRadius = new CornerRadius(Theme.GroupRadius);
            b.Padding = new Thickness(padX, 4, padX, 4);
            b.Margin = new Thickness(6, 0, 0, 0);
            b.BorderThickness = new Thickness(1);
            b.BorderBrush = Brushes.Transparent;
            b.Background = Theme.B(Theme.StrokeSoft);
            b.Cursor = Cursors.Hand;
            b.Child = t;
            b.Uid = "0";
            b.MouseEnter += delegate
            {
                bool on = b.Uid == "1";
                b.Background = Theme.B(Theme.ChipFill(on, true));
                b.BorderBrush = Theme.B(Theme.ChipBorder(on, true));
            };
            b.MouseLeave += delegate
            {
                bool on = b.Uid == "1";
                b.Background = Theme.B(Theme.ChipFill(on, false));
                string br = Theme.ChipBorder(on, false);
                b.BorderBrush = br == null ? Brushes.Transparent : Theme.B(br);
            };
            b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; click(); };
            text = t;
            return b;
        }

        static void Mark(Border chip, TextBlock text, bool on)
        {
            chip.Uid = on ? "1" : "0";
            chip.Background = Theme.B(Theme.ChipFill(on, false));
            string br = Theme.ChipBorder(on, false);
            chip.BorderBrush = br == null ? Brushes.Transparent : Theme.B(br);
            text.Foreground = Theme.B(on ? Theme.OnText : Theme.TextMid);
            text.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
        }

        void UpdateChips()
        {
            if (_periodRefresh != null) _periodRefresh();
        }

        void SetPeriod(int period)
        {
            if (_period == period) return;
            _period = period;
            UpdateChips();
            SysStats s = _w.LastStats;
            if (s != null) Refresh(s);
            Save();
        }

        // ------------------------------------------------------------ разворачивание

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct MmPoint { public int X, Y; }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct MinMaxInfo
        {
            public MmPoint Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize;
        }

        /// <summary>
        /// Окно без рамки WPF разворачивает с выходом за рабочую область (на 9 пикселей влево и
        /// вверх, а по высоте на столько же не доходит до низа), и снизу оставалась полоса. Размер и
        /// место развёрнутого окна задаём точно по рабочей области монитора, на котором оно стоит.
        /// Заодно следим за перетаскиванием грани: на это время тяжёлые эффекты снимаются,
        /// а подгонка высоты ждёт отпускания мыши — так ресайз идёт плавно.
        /// </summary>
        IntPtr MaxHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_ENTERSIZEMOVE = 0x0231, WM_EXITSIZEMOVE = 0x0232;
            if (msg == WM_ENTERSIZEMOVE)
            {
                _dragging = true;
                SetDragFx(true);
                return IntPtr.Zero;
            }
            if (msg == WM_EXITSIZEMOVE)
            {
                _dragging = false;
                SetDragFx(false);
                ScheduleFit();
                return IntPtr.Zero;
            }
            const int WM_NCHITTEST = 0x0084;
            if (msg == WM_NCHITTEST)
            {
                // правый нижний угол (где насечка) — тянем по диагонали: и ширина, и высота
                try
                {
                    long lp = lParam.ToInt64();
                    int sx = unchecked((short)(lp & 0xFFFF));
                    int sy = unchecked((short)((lp >> 16) & 0xFFFF));
                    Native.RECT rc;
                    if (!Native.GetWindowRect(hwnd, out rc)) return IntPtr.Zero;
                    double k = VisualTreeHelper.GetDpi(_win).DpiScaleX;
                    if (k <= 0) k = 1;
                    double zone = Math.Round(20 * k);
                    if (sx >= rc.Right - zone && sx <= rc.Right && sy >= rc.Bottom - zone && sy <= rc.Bottom)
                    {
                        handled = true;
                        return new IntPtr(17);      // HTBOTTOMRIGHT
                    }
                }
                catch { }
                return IntPtr.Zero;
            }
            const int WM_GETMINMAXINFO = 0x0024;
            if (msg != WM_GETMINMAXINFO) return IntPtr.Zero;
            try
            {
                IntPtr mon = Native.MonitorFromWindow(hwnd, Native.MONITOR_DEFAULTTONEAREST);
                var mi = new Native.MONITORINFO();
                mi.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.MONITORINFO));
                if (mon == IntPtr.Zero || !Native.GetMonitorInfo(mon, ref mi)) return IntPtr.Zero;

                var mmi = (MinMaxInfo)System.Runtime.InteropServices.Marshal.PtrToStructure(lParam, typeof(MinMaxInfo));
                mmi.MaxPosition.X = mi.rcWork.Left - mi.rcMonitor.Left;
                mmi.MaxPosition.Y = mi.rcWork.Top - mi.rcMonitor.Top;
                mmi.MaxSize.X = mi.rcWork.Width;
                mmi.MaxSize.Y = mi.rcWork.Height;
                System.Runtime.InteropServices.Marshal.StructureToPtr(mmi, lParam, true);
                handled = true;
            }
            catch { }
            return IntPtr.Zero;
        }

        // ------------------------------------------------------------ строки

        /// <summary>
        /// Высота рабочей области того монитора, где окно стоит (или будет стоять), в DIP.
        /// SystemParameters.WorkArea — это всегда основной монитор: у второго экрана другая
        /// высота и масштаб, и потолок окна получался слишком низким.
        /// </summary>
        double WorkHeightDip()
        {
            try
            {
                Native.RECT wa = new Native.RECT();
                bool ok = _hasPos
                    ? Native.GetWorkAreaAt(_posX + 50, _posY + 50, out wa)
                    : Native.GetWorkArea(_w.Handle, out wa);
                if (ok && wa.Height > 0)
                {
                    double s = VisualTreeHelper.GetDpi(_win).DpiScaleY;
                    return Math.Floor(wa.Height / (s > 0 ? s : 1));
                }
            }
            catch { }
            return SystemParameters.WorkArea.Height;
        }

        /// <summary>На время перетаскивания грани: снять (on = true) тяжёлые эффекты и развёртку, потом вернуть.</summary>
        void SetDragFx(bool on)
        {
            TermFx.Suspend(on);
            if (_scanLayer != null) _scanLayer.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            if (_vigLayer != null) _vigLayer.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>Пересчитать высоту окна после раскладки: высота строк зависит от переносов текста.</summary>
        void ScheduleFit()
        {
            if (_win != null && !_dragging)
                _win.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)UpdateMinHeight);
        }

        /// <summary>
        /// Высоту окна ведут сами строки — ровно заголовок и все строки, ни пустого места под
        /// последней, ни обрезанной строки. Если строки не помещаются на экране, окно упирается
        /// в рабочую область, остальное прокручивается. Высоту берём суммой строк, а не высотой
        /// панели: панель растягивается на всю область прокрутки, и окно не могло бы уменьшиться.
        /// </summary>
        void UpdateMinHeight()
        {
            if (_win == null || _scroll == null || _host == null) return;
            if (_dragging) return;      // тянем грань — не перестраиваем на каждом пикселе, доделаем после отпускания
            if (_tab != 0) return;      // подгонка высоты и плотность относятся только к вкладке «Мониторинг»

            // отступы области прокрутки (8 сверху, 4 снизу)
            double chrome = _win.ActualHeight - _scroll.ActualHeight;
            if (_host != null)
            {
                // Высота свободная. Пока окно не меняли мышью, оно подстраивается под
                // содержимое (не выше рабочей области), чтобы ничего не пряталось: списки внизу
                // заполняются не сразу. После ручного изменения высоты (и на весь экран) подгонка
                // высоты выключается, но плотность вида (ApplyDensity) продолжает следить за местом:
                // не помещается — убираем второстепенное, места стало больше — возвращаем.
                // DesiredSize — высота содержимого без растяжения.
                double need = _host.DesiredSize.Height;
                if (need <= 20) return;                     // ещё не измерены
                if (_win.WindowState == WindowState.Minimized) return;
                if (_win.WindowState != WindowState.Normal) _fitAuto = false;
                double wa = WorkHeightDip();
                _win.MinHeight = MinH;
                _win.MaxHeight = wa;

                double view = _scroll.ActualHeight;         // место под содержимое сейчас
                if (view <= 50) return;

                // Сравниваем полную высоту окна (шапка + содержимое), а не только область прокрутки,
                // иначе вид «мигает»: убрали — влезло — вернули — не влезло.
                double total = need + chrome;      // сколько высоты окну нужно на этом уровне
                double availT = _fitAuto ? wa : _win.ActualHeight;          // пока высоту ведёт подгонка — вся рабочая область
                _totAt[_density] = total;
                _totW[_density] = _win.ActualWidth;      // при другой ширине текст переносится иначе, и замер устаревает
                if (total > availT + 1 && _density < 3)
                {
                    _density++;
                    _escAvail = availT;
                    ApplyDensity();
                    ScheduleFit();
                    return;
                }
                // вернуть убранное можно, только если места стало больше, чем когда его убрали (развернули окно,
                // перенесли на большой монитор), и прежний уровень с запасом помещается — иначе вид дёргается.
                // Замер прежнего уровня мог устареть (окно было уже, текст переносился и занимал больше места):
                // тогда пробуем вернуть уровень и смотрим на результат; не поместилось — _escAvail снова запомнит это место,
                // и новых попыток не будет, пока места не станет больше
                if (_density > 0 && availT > _escAvail + 8
                    && (_totAt[_density - 1] <= 0 || Math.Abs(_win.ActualWidth - _totW[_density - 1]) > 30 || _totAt[_density - 1] + 8 <= availT))
                {
                    _density--;
                    ApplyDensity();
                    ScheduleFit();
                    return;
                }
                if (_fitAuto)
                {
                    double fit = Math.Max(MinH, Math.Min(Math.Ceiling(chrome + need), wa));      // need уже с полями панели
                    if (Math.Abs(_win.Height - fit) > 1)
                    {
                        _lastAutoH = fit;
                        _win.Height = fit;
                    }
                }
                return;
            }
        }

        TextBlock Small(double size, string color)
        {
            var tb = new TextBlock();
            tb.FontFamily = new FontFamily(Theme.FontUi);
            tb.FontSize = Theme.Fs(size);
            tb.Foreground = Theme.B(color);
            return tb;
        }

        /// <summary>Подпись момента: у коротких периодов «−45 с», у длинных — время на часах.</summary>
        string When(int back)
        {
            if (_period < 2)
            {
                if (back <= 0) return Lang.S("сейчас", "now");
                int sec = (int)Math.Round(back * Math.Max(100, Prefs.UpdateMs) / 1000.0);
                if (sec <= 0) return Lang.S("сейчас", "now");
                if (sec < 60) return "−" + sec + Lang.S(" с", " s");
                return "−" + (sec / 60) + Lang.S(" мин ", " min ") + (sec % 60) + Lang.S(" с", " s");
            }
            DateTime at = DateTime.Now.AddMinutes(-back);
            string clock = at.ToString("HH:mm", CultureInfo.CurrentCulture);
            if (at.Date != DateTime.Now.Date) clock = Lang.S("вчера ", "yesterday ") + clock;
            return clock;
        }

        /// <summary>
        /// Цвет шкалы по её заполнению: зелёный — норма, жёлтый — от «Жёлтый от», красный — от «Красный от».
        /// invert = true для «чем больше, тем лучше» (свободно, доступно): мало — плохо, много — хорошо.
        /// </summary>
        static string BarTone(double pct, bool invert)
        {
            double p = invert ? 100.0 - pct : pct;
            if (p >= Prefs.CritAt) return Theme.BarCrit;
            if (p >= Prefs.WarnAt) return Theme.BarWarn;
            return Theme.BarGood;
        }

        /// <summary>
        /// Цвет значения по порогам из настроек (Warn/Crit); обычное значение — цвет самой метрики.
        /// </summary>
        static string SeverityColor(double pct, string metric)
        {
            string normal = metric;
            if (pct < 0) return normal;
            if (pct >= Prefs.CritAt) return Theme.WarnColor;
            if (pct >= Prefs.WarnAt) return Theme.BattMidColor;
            return normal;
        }

        // ------------------------------------------------------------ обновление

        public void Refresh(SysStats s)
        {
            if (_win == null || s == null) return;
            if (_tab == 9 && _dxMode == DxModeBox) DxBoxTick();
            if (_tab == TabChrono) ChronoLiveTick();
            if (_tab == TabAutoPilot) AutoPilotRefreshLive();
            if (_tab == TabEnergy) EnergyLiveTick(s);
            if (_tab == TabWatchdog) WatchdogLiveTick();
            if (_tab == TabWeb) WebLiveTick();
            if (_tab == TabOptimize) OptimizeLiveTick(s);
            if (_tab == TabGames) GamesLiveTick(s);
            if (_tab == 0) RefreshDl(s);
            else ChromeUpdate(s);
        }

        static void SetText(TextBlock tb, string text)
        {
            if (tb.Text != text) tb.Text = text;
        }

        // ------------------------------------------------------------ положение

        /// <summary>
        /// Поставить окно на сохранённое место (в физических пикселях), подтянув его к
        /// рабочей области монитора, а если места ещё нет — по центру монитора карточки.
        /// </summary>
        void Place()
        {
            if (_win == null || !_win.IsVisible) return;
            try
            {
                IntPtr h = new WindowInteropHelper(_win).Handle;
                Native.RECT pr;
                if (!Native.GetWindowRect(h, out pr)) return;

                Native.RECT wa = new Native.RECT();
                bool placed = _hasPos && Native.GetWorkAreaAt(
                    _posX + pr.Width / 2, _posY + pr.Height / 2, out wa);

                // Окно сейчас стоит за пределами экранов, а его размер в пикселях зависит от масштаба того монитора, где оно
                // стоит (у основного он может быть 125–150%). Поэтому по размеру «из нигде» нельзя ни центрировать, ни
                // проверять границы: окно оказывалось шире второго монитора и прилипало к его левому краю. Сначала переносим
                // окно на нужный монитор, даём системе пересчитать размер под его масштаб и только потом считаем положение.
                int x, y;
                if (!placed)
                {
                    if (!Native.GetWorkArea(_w.Handle, out wa)) return;
                    x = wa.Left + 50;
                    y = wa.Top + 50;
                }
                else
                {
                    if (!Native.GetWorkAreaAt(_posX + 50, _posY + 50, out wa)) return;
                    x = _posX;
                    y = _posY;
                }
                Native.MoveTo(h, x, y);
                if (!Native.GetWindowRect(h, out pr)) return;

                // Окно не должно выходить за рабочую область и прилипать к её краям: сохранённый размер
                // (или MinW=1240 DIP) на мониторе с масштабом 125–150 % бывает равен ширине экрана —
                // при открытии окно упиралось в обе боковые границы. Оставляем одинаковые поля по
                // ширине и высоте — около 10 % меньшей стороны рабочей области (не меньше 24 DIP);
                // окно открывается примерно по центру монитора.
                double dpiK = VisualTreeHelper.GetDpi(_win).DpiScaleX;
                if (dpiK <= 0) dpiK = 1;
                int minGap = (int)Math.Round(24 * dpiK);
                int gap = Math.Max(minGap, (int)Math.Round(Math.Min(wa.Width, wa.Height) * 0.10));
                int maxW = Math.Max(200, wa.Width - 2 * gap);
                int maxH = Math.Max(200, wa.Height - 2 * gap);
                if (_win.WindowState == WindowState.Normal && (pr.Width > maxW || pr.Height > maxH))
                {
                    Native.ResizeTo(h, Math.Min(pr.Width, maxW), Math.Min(pr.Height, maxH));
                    if (!Native.GetWindowRect(h, out pr)) return;
                }

                if (!placed)
                {
                    x = wa.Left + (wa.Width - pr.Width) / 2;
                    y = wa.Top + (wa.Height - pr.Height) / 2;
                }
                else
                {
                    // Не прижимаем окно к краю: если сохранённое место вплотную к границе или не
                    // помещается в рабочую область (другой монитор, другой масштаб), ставим по центру.
                    if (x < wa.Left + gap || x + pr.Width > wa.Right - gap)
                        x = wa.Left + Math.Max(0, (wa.Width - pr.Width) / 2);
                    if (y < wa.Top + gap || y + pr.Height > wa.Bottom - gap)
                        y = wa.Top + Math.Max(0, (wa.Height - pr.Height) / 2);
                }
                Native.MoveTo(h, x, y);
            }
            catch (Exception ex) { ErrorLog.Write("dashboard place", ex); }
        }
        void Load()
        {
            try
            {
                if (!File.Exists(_file)) return;
                string t = File.ReadAllText(_file);
                double l = Num(t, "Left", double.NaN), tp = Num(t, "Top", double.NaN);
                if (!double.IsNaN(l) && !double.IsNaN(tp))
                {
                    _posX = (int)Math.Round(l);
                    _posY = (int)Math.Round(tp);
                    _hasPos = true;
                }
                _width = Math.Max(MinW, Num(t, "Width", DefW));
                _height = Math.Max(MinH, Num(t, "Height", DefH));
                // период графика; раньше был флажок «Long» (15 минут вместо 2)
                _period = (int)Num(t, "Period", Flag(t, "Long") ? 1 : 0);
                if (_period < 0 || _period >= Widget.DashPeriodSec.Length) _period = 0;
                _tab = (int)Num(t, "Tab", 0);
                if (_tab < 0 || _tab >= TabCount) _tab = 0;
                _pStyle = (int)Num(t, "PStyle", 0);
                if (_pStyle < 0 || _pStyle > 2) _pStyle = 0;
                _pMode = (int)Num(t, "PMode", 0);
                if (_pMode < 0 || _pMode > 2) _pMode = 0;
                _nwMode = (int)Num(t, "NMode", 0);
                if (_nwMode < 0 || _nwMode > 10) _nwMode = 0;
                _dxMode = (int)Num(t, "DMode", 0);
                if (_dxMode < 0 || _dxMode > 16 || _dxMode == 8) _dxMode = 0;
                _njSub = (int)Num(t, "NSub", 1);
                if (_njSub < 0 || _njSub > 2) _njSub = 1;
            }
            catch (Exception ex) { ErrorLog.Write("load dashboard", ex); }
        }

        void Save()
        {
            try
            {
                if (_win != null && _win.WindowState == WindowState.Normal)
                {
                    Native.RECT r;
                    if (Native.GetWindowRect(new WindowInteropHelper(_win).Handle, out r))
                    {
                        _posX = r.Left;
                        _posY = r.Top;
                        _hasPos = true;
                    }
                    _width = _win.ActualWidth;
                    _height = _win.ActualHeight;
                }
                if (!_hasPos) return;
                AtomicFile.WriteAllText(_file, string.Format(Inv,
                    "{{\"Left\":{0:0},\"Top\":{1:0},\"Width\":{2:0},\"Height\":{3:0},\"Period\":{4},\"Tab\":{5},\"PStyle\":{6},\"PMode\":{7},\"NMode\":{8},\"NSub\":{9},\"DMode\":{10}}}",
                    _posX, _posY, _width, _height, _period, _tab, _pStyle, _pMode, _nwMode, _njSub, _dxMode));
            }
            catch (Exception ex) { ErrorLog.Write("save dashboard", ex); }
        }

        static double Num(string t, string key, double def)
        {
            Match m = Regex.Match(t, "\"" + key + "\"\\s*:\\s*(-?[0-9.]+)");
            double v;
            return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, Inv, out v) ? v : def;
        }

        static bool Flag(string t, string key)
        {
            return Regex.IsMatch(t, "\"" + key + "\"\\s*:\\s*true", RegexOptions.IgnoreCase);
        }
    }
}
