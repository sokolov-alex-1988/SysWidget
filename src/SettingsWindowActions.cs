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
    /// <summary>Окно настроек — часть: действия пользователя и перерисовка значений.</summary>
    public sealed partial class SettingsWindow
    {
        // ------------------------------------------------------------ действия

        void ToggleRow(int index)
        {
            Widget.CardRow row = Rows[index];
            bool on = !_widget.CardRowVisible(row);
            // последнюю строку выключить нельзя — показываем это красной рамкой
            if (!_widget.SetCardRowVisible(row, on)) Deny(_rowChips[index]);
            Refresh();
        }

        /// <summary>Создать/обновить чипы дисков: у каждого своя подпись и флаг.</summary>
        void EnsureDiskChips()
        {
            if (_diskChipHost == null) return;
            int n = _widget.DiskCount;

            if (n <= 1)
            {
                if (_diskLine != null) _diskLine.Visibility = Visibility.Collapsed;
                return;
            }
            if (_diskLine != null) _diskLine.Visibility = Visibility.Visible;

            if (_diskChips.Count != n)
            {
                _diskChipHost.Children.Clear();
                _diskChips.Clear();
                _diskChipTexts.Clear();
                for (int i = 0; i < n; i++)
                {
                    int idx = i;
                    TextBlock text;
                    Border chip = Toggle(_widget.DiskName(i), out text);
                    if (i == 0) chip.Margin = new Thickness(0);
                    chip.MouseLeftButtonUp += delegate { ToggleDisk(idx); };
                    _diskChips.Add(chip);
                    _diskChipTexts.Add(text);
                    _diskChipHost.Children.Add(chip);
                }
            }

            for (int i = 0; i < n && i < _diskChips.Count; i++)
            {
                _diskChipTexts[i].Text = _widget.DiskName(i);
                Paint(_diskChips[i], _diskChipTexts[i], _widget.DiskOn(i));
            }
        }

        void ToggleDisk(int i)
        {
            bool on = !_widget.DiskOn(i);
            if (!_widget.SetDiskOn(i, on)) Deny(_diskChips[i]);
            Refresh();
        }

        void StepLimit(AlertKind kind, double delta)
        {
            double v = _widget.Alerts.Limit(kind) + delta;
            if (v < MinLimit) v = MinLimit;
            if (v > MaxLimit) v = MaxLimit;
            _widget.Alerts.SetLimit(kind, v);
            _widget.SaveAlerts();
            PaintLimits();
        }

        /// <summary>Порог свободного места: ниже него — тревога, %.</summary>
        void StepFree(double delta)
        {
            double v = _widget.Alerts.FreeLimit + delta;
            if (v < 1) v = 1;
            if (v > 50) v = 50;
            _widget.Alerts.FreeLimit = v;
            _widget.SaveAlerts();
            PaintLimits();
        }

        /// <summary>Граница тихих часов: шаг 30 минут по кругу суток.</summary>
        void StepQuiet(bool from, int deltaMin)
        {
            const int Day = 24 * 60;
            Alerts a = _widget.Alerts;
            int v = (from ? a.QuietFrom : a.QuietTo) + deltaMin;
            v = ((v % Day) + Day) % Day;
            if (from) a.QuietFrom = v; else a.QuietTo = v;
            _widget.SaveAlerts();
            PaintLimits();
        }

        static string Hm(int minutes)
        {
            return string.Format(Inv, "{0:00}:{1:00}", minutes / 60, minutes % 60);
        }

        /// <summary>Порог заряда периферии: ниже него — тревога, %.</summary>
        void StepPeriph(double delta)
        {
            double v = _widget.Alerts.PeriphLimit + delta;
            if (v < 5) v = 5;
            if (v > 50) v = 50;
            _widget.Alerts.PeriphLimit = v;
            _widget.SaveAlerts();
            PaintLimits();
        }

        /// <summary>Короткий отказ: рамка на миг краснеет — понятно и без текста.</summary>
        void Deny(Border chip)
        {
            chip.BorderBrush = Theme.B(Theme.WarnColor);
            var timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromMilliseconds(700);
            timer.Tick += delegate
            {
                timer.Stop();
                chip.BorderBrush = Brushes.Transparent;
            };
            timer.Start();
        }

        // ---------------------------------------------------------- отображение

        void Refresh()
        {
            if (_win == null) return;

            for (int i = 0; i < Rows.Length; i++)
            {
                _rowTexts[i].Text = RowName(i);
                Paint(_rowChips[i], _rowTexts[i], _widget.CardRowVisible(Rows[i]));
            }
            EnsureDiskChips();

            Paint(_chipAlerts, _txtAlerts, _widget.AlertsEnabled);
            _txtAlerts.Text = _widget.AlertsEnabled
                ? Lang.S("Включены", "On")
                : Lang.S("Выключены", "Off");

            Paint(_chipTop, _txtTop, _widget.Win.Topmost);
            _txtTop.Text = _widget.Win.Topmost
                ? Lang.S("Включено", "On")
                : Lang.S("Выключено", "Off");

            bool auto = _getAutostart != null && _getAutostart();
            Paint(_chipAuto, _txtAuto, auto);
            _txtAuto.Text = auto
                ? Lang.S("Включено", "On")
                : Lang.S("Выключено", "Off");

            Paint(_chipTray, _txtTray, _widget.TrayAnim);
            _txtTray.Text = _widget.TrayAnim
                ? Lang.S("Включено", "On")
                : Lang.S("Выключено", "Off");

            Paint(_chipRu, _txtRu, !Lang.En);
            Paint(_chipEn, _txtEn, Lang.En);

            Paint(_chip90, _txt90, ScaleOn(0.9));
            Paint(_chip100, _txt100, ScaleOn(1.0));
            Paint(_chip110, _txt110, ScaleOn(1.1));
            Paint(_chip125, _txt125, ScaleOn(1.25));

            for (int i = 0; i < _ordText.Length; i++)
            {
                if (_ordText[i] == null) continue;
                int m = _widget.OrderAt(i);
                if (m >= 0) _ordText[i].Text = RowName(m);
            }

            PaintLimits();

            RunRepaints();

            if (_hint != null)
            {
                Alerts a = _widget.Alerts;
                _hint.Text = string.Format(Inv,
                    Lang.S("Плашка появляется, если показатель держится выше порога {0:0} секунд " +
                           "(небольшие провалы ниже порога не в счёт). " +
                           "Напоминание — не чаще раза в {1:0} мин. Для свободного места " +
                           "и заряда периферии — та же пауза после запуска и напоминание. " +
                           "В тихие часы плашек и уведомлений нет.",
                           "The notice appears when a metric stays above its threshold " +
                           "for {0:0} seconds (short dips below it do not count). " +
                           "Reminders — at most once every {1:0} min. " +
                           "Free disk space and battery level use the same startup delay " +
                           "and reminder interval. No notices during quiet hours."),
                    a.Sustain, a.Cooldown / 60.0);
            }
        }

        /// <summary>Масштаб карточки совпадает с этим чипом.</summary>
        bool ScaleOn(double s)
        {
            return Math.Abs(_widget.UserScale - s) < 0.01;
        }

        void PaintLimits()
        {
            for (int i = 0; i < Kinds.Length; i++)
            {
                if (_limits[i] == null) continue;
                _limits[i].Text = string.Format(Inv, "{0:0}%", _widget.Alerts.Limit(Kinds[i]));
            }
            if (_freeLimit != null)
                _freeLimit.Text = string.Format(Inv, "{0:0}%", _widget.Alerts.FreeLimit);
            if (_periphLimit != null)
                _periphLimit.Text = string.Format(Inv, "{0:0}%", _widget.Alerts.PeriphLimit);

            if (_quietFrom != null) _quietFrom.Text = Hm(_widget.Alerts.QuietFrom);
            if (_quietTo != null) _quietTo.Text = Hm(_widget.Alerts.QuietTo);
            if (_chipQuiet != null)
            {
                bool on = _widget.Alerts.QuietOn;
                Paint(_chipQuiet, _txtQuiet, on);
                _txtQuiet.Text = on ? Lang.S("Включены", "On") : Lang.S("Выключены", "Off");
            }
        }

        /// <summary>Кнопки «− значение +» для порога.</summary>
        FrameworkElement LimitEditor(TextBlock value, Action dec, Action inc)
        {
            var right = new StackPanel();
            right.Orientation = Orientation.Horizontal;
            right.HorizontalAlignment = HorizontalAlignment.Right;

            Border minus = Mini("−");
            minus.MouseLeftButtonUp += delegate { dec(); };
            right.Children.Add(minus);

            value.Margin = new Thickness(4, 0, 4, 0);
            right.Children.Add(value);

            Border plus = Mini("+");
            plus.MouseLeftButtonUp += delegate { inc(); };
            right.Children.Add(plus);

            return right;
        }

        static void Paint(Border chip, TextBlock text, bool on)
        {
            if (chip == null || text == null) return;
            chip.Uid = on ? "1" : "0";
            chip.Background = on ? Theme.B(Theme.Accent) : Brushes.Transparent;
            chip.BorderBrush = Theme.B(Theme.Accent);
            text.Foreground = Theme.B(on ? Theme.OnText : Theme.TextMid);
            text.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }
}
