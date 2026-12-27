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
    /// <summary>
    /// Окно настроек. Оформление то же, что у карточки:
    /// тот же фон, рамка, скругления, чипы и шрифты. Изменения применяются
    /// сразу — без кнопки «Сохранить», как в остальном приложении.
    ///
    /// Всё, что настраивается, уже умеет сохраняться: строки карточки и
    /// «поверх всех окон» — в state.json, пороги — в alerts.json, автозапуск —
    /// ярлыком в папке «Автозагрузка». Окно лишь переключает эти настройки.
    /// </summary>
    public sealed partial class SettingsWindow
    {
        const double WidthDip = 370;
        const double MinWidthDip = 260;
        const double MinHeightDip = 260;
        // ширина, на которой переносятся длинные пояснения;
        // задаёт минимальную «естественную» ширину окна, чтобы текст не растягивал его в строку
        const double WrapWidth = 320;
        const double RestartWrapWidth = 230;
        double _winW = WidthDip;           // ширина окна, как её оставил пользователь
        double _winH;                      // высота; 0 — по содержимому
        const double Pad = 14;
        const double Step = 5;       // шаг порога, %
        const double MinLimit = 50;
        const double MaxLimit = 99;

        static readonly IFormatProvider Inv = CultureInfo.InvariantCulture;

        /// <summary>Метка «этот элемент нажимается, за него окно не тащим».</summary>
        const string NoDragTag = "nodrag";

        static readonly AlertKind[] Kinds = { AlertKind.Ram, AlertKind.Cpu, AlertKind.Disk, AlertKind.Gpu };
        static readonly string[] KindColors = { Theme.RamColor, Theme.CpuColor, Theme.SsdColor, Theme.GpuColor };

        /// <summary>Название порога: ОЗУ, ЦП, Диск, ГП — по текущему языку.</summary>
        static string KindName(int i)
        {
            if (i == 1) return Lang.Cpu;
            if (i == 2) return Lang.Disks;
            if (i == 3) return Lang.Gpu;
            return Lang.Ram;
        }

        static readonly Widget.CardRow[] Rows =
        {
            Widget.CardRow.Ram, Widget.CardRow.Cpu, Widget.CardRow.Ssd, Widget.CardRow.Gpu,
            Widget.CardRow.Net, Widget.CardRow.Periph
        };

        /// <summary>Название строки карточки — по текущему языку.</summary>
        string RowName(int i)
        {
            if (i == 1) return Lang.Cpu;
            if (i == 2) return Lang.Disk;
            if (i == 3) return Lang.Gpu;
            if (i == 4) return Lang.Net;
            if (i == 5) return Lang.S("Периф.", "Periph");
            return Lang.Ram;
        }

        readonly Widget _widget;
        readonly Func<bool> _getAutostart;
        readonly Action<bool> _setAutostart;
        readonly Action<bool> _setLanguage;
        readonly string _posFile;          // где окно стояло в прошлый раз

        Window _win;
        TextBlock _hint;

        bool _hasPos;
        int _posX, _posY;

        // перетаскивание окна
        bool _dragging, _dragMoved;
        System.Drawing.Point _dragStart;
        Native.RECT _dragRect;
        HwndSource _src;
        IntPtr _hwnd;

        readonly Border[] _rowChips = new Border[6];
        readonly TextBlock[] _rowTexts = new TextBlock[6];
        readonly TextBlock[] _limits = new TextBlock[4];
        TextBlock _freeLimit, _periphLimit;
        Border _chipQuiet;
        TextBlock _txtQuiet, _quietFrom, _quietTo;

        // по чипу на каждый физический диск (показываются, когда их два и больше)
        readonly List<Border> _diskChips = new List<Border>();
        readonly List<TextBlock> _diskChipTexts = new List<TextBlock>();
        StackPanel _diskChipHost;
        FrameworkElement _diskLine;

        Border _chipAlerts, _chipTop, _chipAuto, _chipTray;
        TextBlock _txtAlerts, _txtTop, _txtAuto, _txtTray;

        Border _chipRu, _chipEn;
        TextBlock _txtRu, _txtEn;

        // раскладка карточки
        Border _chip90, _chip100, _chip110, _chip125;
        TextBlock _txt90, _txt100, _txt110, _txt125;
        readonly TextBlock[] _ordText = new TextBlock[5];

        public SettingsWindow(Widget widget, Func<bool> getAutostart, Action<bool> setAutostart,
            Action<bool> setLanguage)
        {
            _widget = widget;
            _getAutostart = getAutostart;
            _setAutostart = setAutostart;
            _setLanguage = setLanguage;
            _posFile = AppPaths.File_("window.json");
            LoadPos();
        }

        public bool IsOpen { get { return _win != null && _win.IsVisible; } }

        public void Show()
        {
            if (_win == null) Build();
            Refresh();
            AutoFit();

            // Окно настроек — самостоятельный диалог, а не дочернее окно карточки:
            // карточку можно спрятать в трей, а настройки останутся на экране.
            // Поэтому держим их поверх остальных окон сами, без владельца.
            _win.Topmost = true;
            _win.Opacity = 0;          // покажемся только когда встанем на место
            _win.Show();

            IntPtr h = new WindowInteropHelper(_win).Handle;
            _hwnd = h;
            if (_src == null)
            {
                _src = HwndSource.FromHwnd(h);
                if (_src != null) _src.AddHook(DragHook);
            }
            Native.RaiseTopmost(h);

            Place();
            // SizeToContent доводит размер уже после показа — центрируем ещё раз
            _win.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
            {
                Place();
                _win.Opacity = 1;
            });

            _win.Activate();
        }

        /// <summary>Открыть окно настроек на нужной вкладке (0 — Карточка, 4 — Система).</summary>
        public void ShowAt(int tab)
        {
            if (_win == null) { _tab = tab; Show(); return; }
            Show();
            ShowTab(tab);
        }

        /// <summary>Начать проверку обновления виджета (вызывается после OpenSettingsAt).</summary>
        public void BeginUpdateCheck() { StartUpdateCheck(); }

        public void Hide()
        {
            if (_win != null) _win.Hide();
        }

        public void Close()
        {
            try { if (_src != null) { _src.RemoveHook(DragHook); _src = null; } } catch { }
            if (_win != null) { _win.Close(); _win = null; }
        }

        /// <summary>
        /// Язык сменился: окно пересобирается заново — подписи в нём создаются
        /// один раз при сборке. Пересборку откладываем на конец клика, чтобы не
        /// закрывать окно внутри обработчика его же чипа.
        /// </summary>
        public void ApplyLanguage()
        {
            if (_win == null) return;
            bool open = IsOpen;
            _win.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
            {
                Close();
                if (open) Show();
            });
        }
    }
}
