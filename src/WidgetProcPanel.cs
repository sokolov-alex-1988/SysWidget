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
    /// <summary>Карточка виджета — часть: плашка «топ процессов» по клику на строку.</summary>
    public partial class Widget
    {
        // ------------------------------------------------- топ процессов

        // Клик по строке ЦП или ОЗУ открывает плашку с самыми тяжёлыми процессами.
        // Пока она открыта, раз в 1,5 с идёт фоновый замер; когда курсор ушёл
        // и с плашки, и с карточки — через ~6 с она закрывается сама.
        ProcessPanel _procPanel;
        ProcessSampler _procSampler;
        Popup _procPopup;
        DispatcherTimer _procTimer;
        ProcessPanel.Kind _procKind;
        bool _procBusy;
        int _procIdle;

        void OnCardClick(MouseButtonEventArgs e)
        {
            try
            {
                if (HitGroup(_grpCpu, e)) ToggleProcPanel(ProcessPanel.Kind.Cpu);
                else if (HitGroup(_grpRam, e)) ToggleProcPanel(ProcessPanel.Kind.Ram);
                else if (HitGroup(_grpGpu, e)) ToggleProcPanel(ProcessPanel.Kind.Gpu);
                else if (HitGroup(_grpNet, e)) ToggleProcPanel(ProcessPanel.Kind.Net);
                else
                {
                    for (int i = 0; i < _diskGroups.Count; i++)
                        if (HitGroup(_diskGroups[i], e)) { ToggleProcPanel(ProcessPanel.Kind.Disk, i.ToString(Inv)); return; }
                    // строка периферии: плашка устройства (заряд, прогноз, журнал)
                    for (int i = 0; i < _periphGroups.Count && i < _periph.Count; i++)
                        if (HitGroup(_periphGroups[i], e)) { ToggleProcPanel(ProcessPanel.Kind.Periph, _periph[i].Key); return; }
                }
            }
            catch (Exception ex) { ErrorLog.Write("card click", ex); }
        }

        /// <summary>Попал ли курсор в строку. Через координаты: под захватом мыши IsMouseOver ненадёжен.</summary>
        static bool HitGroup(Border g, MouseButtonEventArgs e)
        {
            if (g == null || !g.IsVisible || g.ActualWidth <= 0) return false;
            return new Rect(0, 0, g.ActualWidth, g.ActualHeight).Contains(e.GetPosition(g));
        }

        string _procKey = "";      // какое устройство открыто в плашке периферии / какой диск (индекс в _diskGroups)
        int _procSlot = -1;        // слот шапки плашки (0 ОЗУ, 1 ЦП, 2+d диск, GpuSlot, NetSlot); −1 — шапки нет

        int SlotFor(ProcessPanel.Kind kind, string key)
        {
            switch (kind)
            {
                case ProcessPanel.Kind.Ram: return 0;
                case ProcessPanel.Kind.Cpu: return 1;
                case ProcessPanel.Kind.Gpu: return GpuSlot;
                case ProcessPanel.Kind.Net: return NetSlot;
                case ProcessPanel.Kind.Disk:
                    int d;
                    return int.TryParse(key, out d) && d >= 0 && d < _diskGroups.Count ? 2 + d : -1;
                default: return -1;
            }
        }

        void ToggleProcPanel(ProcessPanel.Kind kind) { ToggleProcPanel(kind, null); }

        void ToggleProcPanel(ProcessPanel.Kind kind, string key)
        {
            if (_procPopup != null && _procPopup.IsOpen && _procKind == kind && _procKey == (key ?? ""))
            {
                CloseProcPanel();
                return;
            }

            RequestDetails();      // плашке нужны ядра, частоты и GPU по процессам уже на первом кадре

            if (_procPopup == null)
            {
                _procPanel = new ProcessPanel();
                _procPopup = new Popup();
                _procPopup.AllowsTransparency = true;
                _procPopup.StaysOpen = true;
                _procPopup.PlacementTarget = _card;
                _procPopup.Placement = PlacementMode.Top;
                _procPopup.VerticalOffset = -6;
                _procPopup.PopupAnimation = PopupAnimation.Fade;
                _procPopup.Child = _procPanel.Root;
                _procPopup.Opened += delegate { FixPopupDeferred((Visual)_procPopup.Child, PillAlign.Left); };

                _procTimer = new DispatcherTimer();
                _procTimer.Interval = TimeSpan.FromMilliseconds(1500);
                _procTimer.Tick += delegate
                {
                    try { ProcTick(); }
                    catch (Exception ex) { ErrorLog.Write("proc tick", ex); }
                };
            }

            _procKind = kind;
            _procKey = key ?? "";
            _procSlot = SlotFor(kind, _procKey);
            if (kind == ProcessPanel.Kind.Disk) DiskHealth.Ensure(null);   // состояние дисков — в фоне, раз в 10 мин
            _procSampler = kind == ProcessPanel.Kind.Periph ? null : new ProcessSampler();
            _procPanel.SetKind(kind);
            _procPanel.DiskIndex = -1;
            if (kind == ProcessPanel.Kind.Disk)
            {
                int di;
                if (int.TryParse(_procKey, out di) && di >= 0 && di < _disks.Count) _procPanel.DiskIndex = _disks[di].Index;
            }
            // шапка: тот же текст и график, что раньше показывала подсказка при наведении
            _procPanel.SetHeader(_procSlot >= 0 && _groupHeads != null && _procSlot < _groupHeads.Length
                                 ? _groupHeads[_procSlot] : null);
            if (_procSlot >= 0)
            {
                if (_lastStats != null) UpdateGroupTips(_lastStats);      // свежий текст шапки сразу, не ждём тика
                if (!_procPopup.IsOpen) RefreshSpark(_procSlot);
            }
            if (kind == ProcessPanel.Kind.Periph) ShowPeriphPanel();
            _procIdle = 0;

            SetTipsEnabled(false);
            if (_procPopup.IsOpen) FixPopupDeferred((Visual)_procPopup.Child, PillAlign.Left);
            else _procPopup.IsOpen = true;

            _procTimer.Start();
            RefreshProcs();
        }

        void CloseProcPanel()
        {
            if (_procTimer != null) _procTimer.Stop();
            if (_procPopup != null) _procPopup.IsOpen = false;
            _procSampler = null;
            SetTipsEnabled(true);
        }

        void ProcTick()
        {
            if (_procPopup == null || !_procPopup.IsOpen) { CloseProcPanel(); return; }
            if (!_win.IsVisible) { CloseProcPanel(); return; }

            bool over = _procPanel.Root.IsMouseOver || _card.IsMouseOver;
            _procIdle = over ? 0 : _procIdle + 1;
            if (_procIdle >= 4) { CloseProcPanel(); return; }

            RefreshProcs();
        }

        /// <summary>Плашка устройства: берём его из текущего списка (если отключили — по ключу из журнала).</summary>
        void ShowPeriphPanel()
        {
            Peripheral dev = null;
            foreach (Peripheral p in _periph) if (p.Key == _procKey) { dev = p; break; }
            _procPanel.DeviceKey = _procKey;
            _procPanel.Device = dev;
            _procPanel.Redraw();
        }

        /// <summary>Замер — в пуле потоков: перебор сотен процессов не должен вешать окно.</summary>
        void RefreshProcs()
        {
            if (_procKind == ProcessPanel.Kind.Periph) { ShowPeriphPanel(); return; }
            ProcessSampler sampler = _procSampler;
            if (sampler == null || _procBusy) return;
            _procBusy = true;

            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                ProcessInfo[] data = null;
                int n = 0;
                try { data = sampler.Sample(); n = sampler.Samples; }
                catch (Exception ex) { ErrorLog.Write("proc sample", ex); }

                _win.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
                {
                    _procBusy = false;
                    // за время замера плашку могли закрыть или переключить
                    if (data != null && sampler == _procSampler && _procPopup != null && _procPopup.IsOpen)
                    {
                        _procPanel.Stats = _lastStats;
                        _procPanel.Net = _net == null ? null : _net.Current;
                        _procPanel.Update(data, n);
                    }
                });
            });
        }

        /// <summary>
        /// Подсказки строк встают на то же место над карточкой, что и плашка
        /// процессов, и перекрывали бы её — пока плашка открыта, их выключаем.
        /// </summary>
        void SetTipsEnabled(bool on)
        {
            var targets = new List<FrameworkElement>();
            targets.Add(_card);
            targets.Add(_grpRam);
            targets.Add(_grpCpu);
            targets.Add(_grpGpu);
            targets.Add(_grpNet);
            targets.AddRange(_diskGroups.ConvertAll<FrameworkElement>(delegate(Border b) { return b; }));
            targets.AddRange(_periphGroups.ConvertAll<FrameworkElement>(delegate(Border b) { return b; }));

            foreach (FrameworkElement el in targets)
            {
                if (el == null) continue;
                ToolTipService.SetIsEnabled(el, on);
                var tip = el.ToolTip as ToolTip;
                if (!on && tip != null) tip.IsOpen = false;
            }
        }
    }
}
