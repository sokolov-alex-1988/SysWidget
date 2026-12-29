// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Globalization;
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
            // у «Диагностики» и «Ускорения» своя таблица: при обновлении списка он скрыт, поэтому плашку показываем сразу,
            // без задержки; в остальных вкладках задержка не даёт мигать на быстрых фоновых обновлениях
            bool immediate = _tab == 9 || _tab == TabOptimize;
            if (!immediate && (DateTime.Now - _busySince).TotalMilliseconds < BusyDelayMs) return;
            if (_busyShown != msg) { _busyText.Text = msg; _busyShown = msg; }
            if (_busyPill.Visibility != Visibility.Visible)
            {
                _busyPill.Visibility = Visibility.Visible;
                _busyPill.BeginAnimation(UIElement.OpacityProperty,
                    new DoubleAnimation(0.6, 1.0, TimeSpan.FromMilliseconds(800)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
            }
        }

        /// <summary>Единая надпись плашки на время обновления любого списка/страницы.</summary>
        static string BusyRefreshWord() { return Lang.S("Обновление…", "Refreshing…"); }

        /// <summary>Что сейчас читается на активной вкладке; null — ничего. Одна плашка по центру одного стиля на весь виджет.</summary>
        string BusyNow()
        {
            switch (_tab)
            {
                case 1: return _procBusy != 0 ? BusyRefreshWord() : null;
                case 2: return _svcBusy != 0 ? BusyRefreshWord() : null;
                case 3: return Autostart.Busy ? BusyRefreshWord() : null;
                case 5:
                    if (_nwMode <= 3) return _nwBusy != 0 ? BusyRefreshWord() : null;
                    if (_nwMode == 4) return _njBusy ? BusyRefreshWord() : null;
                    if (_nwMode == 5) return _njBusy ? BusyRefreshWord() : null;
                    if (_nwMode == 6) return _naBusy ? BusyRefreshWord() : null;
                    if (_nwMode == 9) return _nwfBusy && _nwfManual ? BusyRefreshWord() : null;
                    if (_nwMode == 10) return _nbkBusy ? BusyRefreshWord() : null;
                    if (_nwMode == 7) return _nvBusy ? BusyRefreshWord() : null;
                    return null;
                case 6: return _drvBusy != 0 ? BusyRefreshWord() : null;
                case 8: return _scBusy != 0 ? BusyRefreshWord() : null;
                case 9: return BusyNowDiag();
                case TabOptimize: return _optBusy ? Lang.S("Выполняю…", "Working…") : _optScanning ? BusyRefreshWord() : null;
            }
            return null;
        }

        string BusyNowDiag()
        {
            if (DxMode.IsLog(_dxMode)) return _dxBusy ? BusyRefreshWord() : null;
            if (DxMode.IsInfo(_dxMode)) return _dxInfoBusy ? BusyRefreshWord() : null;
            if (_dxMode == DxMode.FileLock) return _dxLockBusy ? BusyRefreshWord() : null;
            if (_dxMode == DxMode.DiskHealth) return _dxHealthBusy ? BusyRefreshWord() : null;
            if (_dxMode == DxMode.Usb) return _dxUsbBusy ? BusyRefreshWord() : null;
            if (_dxMode == DxMode.Programs)
            {
                if (_dxProgStage == 0) return _dxProgBusy ? BusyRefreshWord() : null;
                // ход удаления программ (этапы 1, 2, 4): единственное уведомление — эта же плашка, с названием программы
                if (_dxProgStage == 1 || _dxProgStage == 2 || _dxProgStage == 4)
                    return _dxLeftNote.Length > 0 ? _dxLeftNote : BusyRefreshWord();
                return null;        // этап 3 — чек-лист остатков, ничего не идёт
            }
            if (_dxMode == DxMode.Cleanup)
                return _dxCleanBusy && !_dxCleanRunning ? BusyRefreshWord()
                    : _dxCleanBusy ? Lang.S("Очищаю мусор…\nэто может занять до минуты", "Cleaning junk…\nthis may take up to a minute") : null;
            if (_dxMode == DxMode.Updates)
                return Updates.Installing ? Lang.S("Устанавливаю обновления Windows…\nЭто может занять десятки минут. Не выключайте компьютер.", "Installing Windows updates…\nThis may take tens of minutes. Do not turn off the computer.")
                    : Updates.Busy ? BusyRefreshWord() : null;
            if (_dxMode == DxMode.DiskUsage)
            {
                if (DiskMap.Busy)
                {
                    string seen = DiskMap.SeenFiles.ToString("N0", CultureInfo.InvariantCulture).Replace(',', ' ');
                    return _dxDupView
                        ? Lang.S("Сканирую диск… просмотрено ", "Scanning the drive… ") + seen + Lang.S(" файлов, затем начну искать дубликаты.", " files, then duplicates will be searched.")
                        : Lang.S("Сканирую диск… просмотрено ", "Scanning the drive… ") + seen + Lang.S(" файлов, ", " files, ") + DiskMap.Fmt(DiskMap.SeenBytes) + Lang.S(". Обычно 1–3 минуты.", ". Usually 1–3 minutes.");
                }
                if (_dxDupView && DupFinder.Busy)
                    return Lang.S("Ищу дубликаты… проверено ", "Finding duplicates… checked ") + DupFinder.Done + Lang.S(" из ", " of ") + DupFinder.Total;
                return null;
            }
            if (_dxMode == DxMode.Health) return _dxHealthRefreshing ? BusyRefreshWord() : null;
            if (_dxMode == DxMode.Assistant)
            {
                if (Updates.Installing) return Lang.S("Устанавливаю обновления Windows…\nЭто может занять десятки минут. Не выключайте компьютер.", "Installing Windows updates…\nThis may take tens of minutes. Do not turn off the computer.");
                if (_asstOnline && Updates.Busy) return Lang.S("Проверка версий в интернете…", "Checking versions online…");
                return _asstBusy ? BusyRefreshWord() : null;
            }
            return null;
        }
    }
}
