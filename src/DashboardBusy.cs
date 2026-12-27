// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace SysWidget
{
    /// <summary>
    /// Общий индикатор «идёт загрузка» для всех вкладок окна: по центру появляется плашка с пояснением, что именно читается.
    /// Следит за флагами занятости активной вкладки сам, поэтому вкладкам ничего подключать не нужно. Плашка показывается, только если
    /// загрузка длится дольше BusyDelayMs: быстрые периодические обновления списков не должны мигать.
    /// </summary>
    public sealed partial class Dashboard
    {
        const double BusyDelayMs = 1200;
        Border _busyPill;
        TextBlock _busyText;
        DispatcherTimer _busyTimer;
        DateTime _busySince = DateTime.MinValue;
        string _busyShown = "";

        FrameworkElement BuildBusyPill()
        {
            _busyText = Small(11.5, cAccent);
            _busyText.TextAlignment = TextAlignment.Center;
            _busyText.TextWrapping = TextWrapping.Wrap;
            _busyText.MaxWidth = 420;

            var b = new Border();
            b.Child = _busyText;
            b.CornerRadius = new CornerRadius(Theme.GroupRadius + 6);
            b.Padding = new Thickness(18, 10, 18, 10);
            b.Background = Theme.B(Theme.Fade(Theme.Surface, 0xEE));
            b.BorderBrush = Theme.B(Theme.Fade(Theme.Accent, 0x99));
            b.BorderThickness = new Thickness(1);
            b.HorizontalAlignment = HorizontalAlignment.Center;
            b.VerticalAlignment = VerticalAlignment.Center;
            b.IsHitTestVisible = false;
            b.Visibility = Visibility.Collapsed;
            _busyPill = b;

            _busySince = DateTime.MinValue;
            _busyShown = "";
            _busyTimer = new DispatcherTimer();
            _busyTimer.Interval = TimeSpan.FromMilliseconds(300);
            _busyTimer.Tick += delegate { BusyTick(); };
            return b;
        }

        void BusyHide()
        {
            if (_busyPill == null || _busyPill.Visibility != Visibility.Visible) return;
            _busyPill.BeginAnimation(UIElement.OpacityProperty, null);
            _busyPill.Opacity = 1;
            _busyPill.Visibility = Visibility.Collapsed;
        }

        void BusyTick()
        {
            UpdateGroupLabels();
            string msg = (_win != null && _win.IsVisible) ? BusyNow() : null;
            if (msg == null) { _busySince = DateTime.MinValue; BusyHide(); return; }
            if (_busySince == DateTime.MinValue) _busySince = DateTime.Now;
            if ((DateTime.Now - _busySince).TotalMilliseconds < BusyDelayMs) return;
            if (_busyShown != msg) { _busyText.Text = msg; _busyShown = msg; }
            if (_busyPill.Visibility != Visibility.Visible)
            {
                _busyPill.Visibility = Visibility.Visible;
                _busyPill.BeginAnimation(UIElement.OpacityProperty,
                    new DoubleAnimation(0.6, 1.0, TimeSpan.FromMilliseconds(800)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
            }
        }

        /// <summary>Что сейчас читается на активной вкладке; null — ничего.</summary>
        string BusyNow()
        {
            switch (_tab)
            {
                case 1: return _procBusy != 0 ? Lang.S("Обновляю список процессов…", "Updating the process list…") : null;
                case 2: return _svcBusy != 0 ? Lang.S("Читаю список служб…", "Reading the service list…") : null;
                case 3: return Autostart.Busy ? Lang.S("Сканирую автозагрузку…", "Scanning startup items…") : null;
                case 5:
                    if (_nwMode <= 3) return _nwBusy != 0 ? Lang.S("Читаю сетевые соединения…", "Reading network connections…") : null;
                    if (_nwMode == 4) return _njBusy ? Lang.S("Читаю журнал соединений…", "Reading the connection log…") : null;
                    if (_nwMode == 5) return _njBusy ? Lang.S("Читаю кэш DNS…", "Reading the DNS cache…") : null;
                    if (_nwMode == 6) return _naBusy ? Lang.S("Читаю сетевые адаптеры…", "Reading network adapters…") : null;
                    if (_nwMode == 9) return _nwfBusy && _nwfManual ? Lang.S("Ищу сети Wi-Fi…", "Looking for Wi-Fi networks…") : null;
                    if (_nwMode == 10) return _nbkBusy ? Lang.S("Читаю правила брандмауэра…", "Reading firewall rules…") : null;
                    if (_nwMode == 7) return _nvBusy ? Lang.S("Опрашиваю устройства в сети…", "Querying devices on the network…") : null;
                    return null;
                case 6: return _drvBusy != 0 ? Lang.S("Читаю драйверы и проверяю подписи…", "Reading drivers and checking signatures…") : null;
                case 8: return _scBusy != 0 ? Lang.S("Читаю задачи планировщика…", "Reading scheduled tasks…") : null;
                case 9:
                    if (DxMode.IsLog(_dxMode)) return _dxBusy ? Lang.S("Читаю журналы Windows…\nэто может занять несколько секунд", "Reading the Windows logs…\nthis may take a few seconds") : null;
                    if (_dxMode == DxMode.Passport) return _dxInfoBusy ? Lang.S("Собираю паспорт ПК…", "Collecting the PC passport…") : null;
                    if (_dxMode == DxMode.Security) return _dxInfoBusy ? Lang.S("Проверяю безопасность…", "Running the security check…") : null;
                    if (_dxMode == DxMode.FileLock) return _dxLockBusy ? Lang.S("Ищу, что держит файл…", "Looking for what holds the file…") : null;
                    if (_dxMode == DxMode.DiskHealth) return _dxHealthBusy ? Lang.S("Проверяю диски…", "Checking the drives…") : null;
                    if (_dxMode == DxMode.DiskUsage) return DiskMap.Busy ? Lang.S("Сканирую диск…\nэто занимает 1–3 минуты", "Scanning the drive…\nit takes 1–3 minutes") : null;
                    if (_dxMode == DxMode.Usb) return _dxUsbBusy ? Lang.S("Читаю устройства…", "Reading devices…") : null;
                    if (_dxMode == DxMode.Programs) return _dxProgBusy ? Lang.S("Читаю список программ…", "Reading the program list…") : null;
                    if (_dxMode == DxMode.Cleanup) return _dxCleanBusy ? Lang.S("Считаю или очищаю мусор…\nэто может занять до минуты", "Counting or cleaning junk…\nthis may take up to a minute") : null;
                    if (_dxMode == DxMode.Updates) return Updates.Installing ? Lang.S("Устанавливаю обновления Windows…\nЭто может занять десятки минут. Не выключайте компьютер.", "Installing Windows updates…\nThis may take tens of minutes. Do not turn off the computer.") : Updates.Busy ? Lang.S("Поиск обновлений…", "Searching for updates…") : null;
                    return null;
            }
            return null;
        }
    }
}
