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
    /// <summary>Карточка виджета — часть: показ/скрытие, настройки «Вид» без перезапуска, горячие клавиши.</summary>
    public partial class Widget
    {
        // ------------------------------------------------------- показ/скрытие

        void InitialPlace()
        {
            Native.RECT r;
            if (!GetRect(out r)) return;

            if (_hasState)
            {
                MoveTo((int)_stateX, (int)_stateY);
            }
            else
            {
                var wa = System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
                MoveTo(wa.Right - r.Width - 16, wa.Bottom - r.Height - 10);
            }

            // сохранённая позиция могла оказаться под панелью задач или вообще
            // за пределами экрана (например, после смены состава мониторов)
            KeepOnScreen();
            FitTaskbar();
            Settle();
            ApplyLook();
        }

        // ---------------------------------------------------- настройки «Вид» (сразу)

        Brush _brAmber;
        bool _faded;

        /// <summary>Прозрачность, подписи и порог цвета из Prefs — применяется без перезапуска.</summary>
        public void ApplyLook()
        {
            if (_win == null) return;
            _faded = false;
            _win.Opacity = Prefs.Opacity;

            Visibility v = Prefs.HideLabels ? Visibility.Collapsed : Visibility.Visible;
            if (_lblRam != null) _lblRam.Visibility = v;
            if (_lblCpu != null) _lblCpu.Visibility = v;
            if (_lblGpu != null) _lblGpu.Visibility = v;
            if (_lblNet != null) _lblNet.Visibility = v;

            if (_lastStats != null) Update();
        }

        /// <summary>«Бледнеть в простое»: курсор вне карточки — окно прозрачнее.</summary>
        void UpdateFade()
        {
            if (_win == null || !_win.IsVisible) return;
            bool idle = false;
            if (Prefs.FadeIdle)
            {
                try
                {
                    var p = System.Windows.Forms.Cursor.Position;
                    Native.RECT r;
                    idle = GetRect(out r) && (p.X < r.Left || p.X > r.Right || p.Y < r.Top || p.Y > r.Bottom);
                }
                catch { idle = false; }
            }
            if (idle == _faded) return;
            _faded = idle;
            _win.Opacity = idle ? Math.Max(0.25, Prefs.Opacity * 0.45) : Prefs.Opacity;
        }

        void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (!_devHooked)
            {
                _devHooked = true;
                IntPtr hwnd = new WindowInteropHelper(_win).Handle;
                HwndSource src = HwndSource.FromHwnd(hwnd);
                if (src != null) src.AddHook(DeviceHook);
                RegisterHotkey(hwnd);
            }

            if (_firstLoad)
            {
                _firstLoad = false;
                Update();
                _win.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)InitialPlace);
            }
            else if (_lastPx.HasValue)
            {
                // после Hide/Show WPF ставит окно по своим Left/Top — возвращаем
                // физическую позицию, иначе на мониторе с другим масштабом прыжок
                MoveTo((int)_lastPx.Value.X, (int)_lastPx.Value.Y);
            }
        }

        void OnDpiChanged(object sender, DpiChangedEventArgs e)
        {
            // физический размер карточки на новом мониторе другой — сбрасываем
            // замер натурального размера и заново садимся на панель задач
            _naturalW = 0;
            _naturalH = 0;

            // посреди перетаскивания ничего не двигаем: карточку ведёт мышь,
            // а посадку на панель донастроим при отпускании
            if (_dragFrom.HasValue) return;

            // Background, а не Loaded: WPF должен успеть пересчитать размер окна
            // под новый DPI, иначе мерим ещё старый и центрируем неточно
            _win.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
            {
                if (!_win.IsVisible) return;

                // WPF при смене DPI переставляет окно по своим Left/Top, а они
                // устарели: двигаем карточку через Win32, и WPF о наших переносах
                // не знает. Возвращаем физический левый верхний угол — при смене
                // масштаба карточка должна расти/ужиматься от него же.
                if (_lastPx.HasValue) MoveTo((int)_lastPx.Value.X, (int)_lastPx.Value.Y);

                KeepOnScreen();
                FitTaskbar();
                Settle();
            });
        }

        const int WM_DEVICECHANGE = 0x0219;
        const int WM_DISPLAYCHANGE = 0x007E;
        const int WM_HOTKEY = 0x0312;
        const int HotkeyId = 0x5357;          // «SW»
        const int HotkeyIdBox = 0x5358;       // Ctrl+Alt+B — снять отчёт «Чёрного ящика» за последнюю минуту
        bool _devHooked;
        bool _hotkeyOk;
        bool _hotkeyBoxOk;
        bool _displayPending;

        /// <summary>Глобальная клавиша показать/скрыть, или null, если её занял кто-то другой.</summary>
        public string HotkeyText { get { return _hotkeyOk ? "Ctrl+Alt+W" : null; } }

        /// <summary>
        /// WM_DEVICECHANGE приходит, когда воткнули или вынули устройство.
        /// Сообщаем наружу — служба периферии пересмотрит список сразу, а не
        /// через десять секунд. WM_DISPLAYCHANGE — сменилось разрешение или
        /// состав мониторов: карточку возвращаем на экран. WM_HOTKEY — Ctrl+Alt+W.
        /// </summary>
        IntPtr DeviceHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_DEVICECHANGE)
            {
                Action h = DeviceChanged;
                if (h != null)
                {
                    try { h(); } catch { }
                }
            }
            else if (msg == WM_DISPLAYCHANGE)
            {
                OnDisplayChanged();
            }
            else if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId)
            {
                handled = true;
                try { Toggle(); }
                catch (Exception ex) { ErrorLog.Write("hotkey", ex); }
            }
            else if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyIdBox)
            {
                handled = true;
                try { CaptureBlackBoxHotkey(); }
                catch (Exception ex) { ErrorLog.Write("hotkey box", ex); }
            }
            return IntPtr.Zero;
        }

        /// <summary>
        /// Монитор отключили или сменили разрешение — карточка могла остаться
        /// за краем экрана. Ждём, пока Windows закончит перестройку (сообщения
        /// идут пачкой), и возвращаем окно в видимую область.
        /// </summary>
        void OnDisplayChanged()
        {
            if (_displayPending) return;
            _displayPending = true;

            var t = new DispatcherTimer();
            t.Interval = TimeSpan.FromMilliseconds(800);
            t.Tick += delegate
            {
                t.Stop();
                _displayPending = false;
                try
                {
                    if (!_win.IsVisible) return;
                    KeepOnScreen();
                    FitTaskbar();
                    Settle();
                }
                catch (Exception ex) { ErrorLog.Write("display change", ex); }
            };
            t.Start();
        }

        void RegisterHotkey(IntPtr hwnd)
        {
            try
            {
                _hotkeyOk = Native.RegisterHotKey(hwnd, HotkeyId,
                    Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, 0x57);   // W
                if (!_hotkeyOk) ErrorLog.Write("hotkey", "Ctrl+Alt+W уже занято другой программой");
                _hotkeyBoxOk = Native.RegisterHotKey(hwnd, HotkeyIdBox,
                    Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_NOREPEAT, 0x42);   // B
                if (!_hotkeyBoxOk) ErrorLog.Write("hotkey", "Ctrl+Alt+B уже занято другой программой");
            }
            catch (Exception ex) { ErrorLog.Write("hotkey", ex); }
        }

        public void ShowWidget()
        {
            if (_win.IsVisible) { _win.Activate(); return; }
            _autoHidden = false;
            _win.Show();
            if (_lastPx.HasValue) MoveTo((int)_lastPx.Value.X, (int)_lastPx.Value.Y);
            _win.Activate();
            // Show ставит окно по сохранённым WPF Left/Top, а те могут быть
            // в другой системе координат — после показа перепроверяем физически
            _win.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
            {
                KeepOnScreen();
                FitTaskbar();
                Settle();
            });
            Update();
            Action h = VisibilityChanged;
            if (h != null) h();
        }

        public void HideWidget()
        {
            _autoHidden = false;      // спрятал пользователь — из полного экрана не возвращаем
            _win.Hide();
            Action h = VisibilityChanged;
            if (h != null) h();
        }

        /// <summary>
        /// Игра или видео во весь экран на том же мониторе — карточка уходит,
        /// чтобы не торчать поверх. Возвращается сама, когда полный экран
        /// закончился. Пользовательское «скрыть» не трогаем: после ручного
        /// скрытия _autoHidden сброшен и карточка сама не появится.
        /// </summary>
        void KeepOutOfFullscreen()
        {
            try
            {
                IntPtr own = Handle;
                if (own == IntPtr.Zero) return;

                IntPtr mon = Native.FullscreenForegroundMonitor(own);
                bool over = mon != IntPtr.Zero &&
                            mon == Native.MonitorFromWindow(own, Native.MONITOR_DEFAULTTONEAREST);

                if (over)
                {
                    // посреди перетаскивания не дёргаем — донастроим после отпускания
                    if (!_win.IsVisible || _dragFrom.HasValue) return;
                    _autoHidden = true;
                    _win.Hide();
                    Action h = VisibilityChanged;
                    if (h != null) h();
                }
                else if (_autoHidden)
                {
                    _autoHidden = false;
                    _win.Show();
                    if (_lastPx.HasValue) MoveTo((int)_lastPx.Value.X, (int)_lastPx.Value.Y);
                    _win.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
                    {
                        KeepOnScreen();
                        FitTaskbar();
                        Settle();
                    });
                    Action h = VisibilityChanged;
                    if (h != null) h();
                }
            }
            catch { }
        }

        public void Toggle()
        {
            if (_win.IsVisible) HideWidget();
            else ShowWidget();
        }

        /// <summary>
        /// Частота обновления (мс) из рамки ЦП: применяется сразу — таймер метрик, фоновый замер
        /// и обновление списка процессов.
        /// </summary>
        public void SetUpdateMs(int ms)
        {
            ms = Math.Max(100, Math.Min(5000, ms));
            if (Prefs.UpdateMs == ms) return;
            Prefs.UpdateMs = ms;
            Prefs.Save();
            if (_host != null) _host.ApplyUpdateMs(ms);
            if (_procTimer != null) _procTimer.Interval = TimeSpan.FromMilliseconds(ms);
            if (_dash != null) _dash.UpdateMsChanged();
        }
    }
}
