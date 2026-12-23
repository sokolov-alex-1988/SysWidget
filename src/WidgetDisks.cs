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
    /// <summary>Карточка виджета — часть: строки физических дисков.</summary>
    public partial class Widget
    {
        // --------------------------------------------------------------- диски

        /// <summary>
        /// Создать по группе на каждый физический диск. Пока Hardware не
        /// прочитан, стоит одна запасная группа «Диск» — её потом заменит
        /// EnsureDisks, когда фоновая загрузка закончится.
        /// </summary>
        void BuildDiskGroups(Hardware h)
        {
            var oldOn = new Dictionary<int, bool>();
            for (int i = 0; i < _disks.Count && i < _diskOn.Length; i++)
                oldOn[_disks[i].Index] = _diskOn[i];

            _disks.Clear();
            if (h != null && h.Disks != null && h.Disks.Count > 0)
            {
                _disks.AddRange(h.Disks);
            }
            else
            {
                var fb = new DiskInfo();
                fb.Index = -1;
                fb.Model = h == null ? "" : h.DiskModel;
                _disks.Add(fb);
            }

            var on = new bool[_disks.Count];
            bool any = false;
            bool hasState = !string.IsNullOrEmpty(_diskState);
            string mask = hasState ? "," + _diskState + "," : "";
            // какие диски были в прошлый раз: диск, появившийся позже, не был
            // «выключен» пользователем — показываем его сразу
            string known = !string.IsNullOrEmpty(_diskKnown) ? "," + _diskKnown + "," : "";
            for (int i = 0; i < _disks.Count; i++)
            {
                bool saved;
                if (oldOn.TryGetValue(_disks[i].Index, out saved))
                    on[i] = saved;
                else if (known.Length > 0)
                    on[i] = known.IndexOf("," + _disks[i].Index + ",", StringComparison.Ordinal) < 0 ||
                            mask.IndexOf("," + _disks[i].Index + ",", StringComparison.Ordinal) >= 0;
                else
                    on[i] = !hasState ||
                            mask.IndexOf("," + _disks[i].Index + ",", StringComparison.Ordinal) >= 0;
                if (on[i]) any = true;
            }
            if (!any) for (int i = 0; i < on.Length; i++) on[i] = true;
            _diskOn = on;

            _diskGroups.Clear();
            _diskLabels.Clear();
            _diskVals.Clear();
            _diskBars.Clear();
            for (int i = 0; i < _disks.Count; i++)
            {
                TextBlock label, value;
                Border bar;
                Border g = MakeDiskGroup(_disks[i], out label, out value, out bar);
                _diskGroups.Add(g);
                _diskLabels.Add(label);
                _diskVals.Add(value);
                _diskBars.Add(bar);
            }

            BuildValBlocks();
            HookDiskGroups();
            UpdateDiskLabels(null);
        }

        Border MakeDiskGroup(DiskInfo d, out TextBlock label, out TextBlock value, out Border bar)
        {
            var g = new Border();
            g.CornerRadius = new CornerRadius(Theme.GroupRadius);
            g.Background = Brushes.Transparent;
            g.BorderBrush = Theme.B(Theme.GroupStroke);
            g.BorderThickness = new Thickness(1);
            g.Padding = new Thickness(Theme.GroupPadX, Theme.GroupPadY, Theme.GroupPadX, Theme.GroupPadY);

            var row = new StackPanel();
            row.Orientation = Orientation.Horizontal;

            // шкала: полупрозрачный фон во всю высоту, поверх — заполнение
            // по загрузке диска (16 px = 100 %)
            var track = new Border();
            track.Width = 3;
            track.Height = BarH;
            track.CornerRadius = new CornerRadius(Theme.BarRadius);
            track.Background = Theme.B(Theme.Fade(Theme.BarGood, 0x80));
            track.VerticalAlignment = VerticalAlignment.Center;
            track.Margin = new Thickness(0, 0, Theme.TrackGap, 0);

            bar = new Border();
            bar.Height = BarH;
            bar.CornerRadius = new CornerRadius(Theme.BarRadius);
            bar.Background = BarFill(Theme.BarGood);
            bar.VerticalAlignment = VerticalAlignment.Bottom;
            track.Child = bar;
            row.Children.Add(track);

            label = new TextBlock();
            label.Text = DiskKindLabel(d);
            label.FontFamily = new FontFamily(Theme.FontUi);
            label.FontSize = Theme.FsLabel;
            label.Foreground = Theme.B(Theme.TextLabel);
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Margin = new Thickness(0, Theme.LabelDrop, Theme.LabelGap, 0);
            row.Children.Add(label);

            value = new TextBlock();
            value.Text = "—";
            value.FontFamily = new FontFamily(Theme.FontNum);
            value.FontSize = Theme.FsValue;
            value.FontWeight = FontWeights.SemiBold;
            Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
            value.Foreground = Theme.B(Theme.TextHi);
            value.Width = ValueWidth;
            value.TextAlignment = TextAlignment.Right;
            value.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(value);

            g.Child = row;
            return g;
        }

        static string DiskAccent(DiskInfo d)
        {
            if (d != null && d.Kind == "HDD") return Theme.HddColor;
            if (d != null && d.Kind == "SSD") return Theme.SsdColor;
            return Theme.TextMid;
        }

        static string DiskKindLabel(DiskInfo d)
        {
            if (d != null && d.Kind == "HDD") return "HDD";
            if (d != null && d.Kind == "SSD") return "SSD";
            return Lang.Disk;
        }

        /// <summary>Подписи дисков: при двух и более дисках добавляем букву тома.</summary>
        void UpdateDiskLabels(SysStats s)
        {
            bool many = _disks.Count > 1;
            for (int i = 0; i < _disks.Count && i < _diskLabels.Count; i++)
            {
                string text = DiskKindLabel(_disks[i]);
                DiskStat st = FindDisk(s, _disks[i].Index);
                string letter = many && st != null ? FirstLetter(st.Letters) : "";
                if (letter.Length > 0) text += " " + letter;
                if (_diskLabels[i].Text != text) _diskLabels[i].Text = text;
            }
        }

        static DiskStat FindDisk(SysStats s, int index)
        {
            if (s == null || s.Disks == null) return null;
            for (int i = 0; i < s.Disks.Count; i++)
                if (s.Disks[i].Index == index) return s.Disks[i];
            return null;
        }

        static string FirstLetter(string letters)
        {
            if (string.IsNullOrEmpty(letters)) return "";
            int sp = letters.IndexOf(' ');
            return sp < 0 ? letters : letters.Substring(0, sp);
        }

        /// <summary>
        /// Если набор дисков изменился (пришло Hardware), пересобрать группы,
        /// подсказки и раскладку. Пока данных нет — ничего не трогаем.
        /// </summary>
        void EnsureDisks()
        {
            Hardware h = Hardware.Current;
            if (h == null || ReferenceEquals(h, _hwSeen)) return;
            _hwSeen = h;                       // Hardware читается один раз за запуск; сравнение без строки-подписи
            BuildDiskGroups(h);
            BuildMetricTips();
            ApplyLayout();
        }
    }
}
