// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace SysWidget
{
    public sealed partial class Dashboard
    {
        /// <summary>
        /// Выпадающий список в виде кнопки-«таблетки»: «Вид: Список ▾». Занимает одно место вместо ряда чипов; пункты открываются
        /// меню в цветах темы, текущий отмечен галочкой. Возвращает кнопку и функцию, обновляющую подпись после смены значения извне.
        /// </summary>
        Border DropPill(string title, string[] items, Func<int> get, Action<int> set, out Action refresh)
        {
            TextBlock label;
            Border b = null;
            Action<int> pick = null;
            Func<string> text = delegate { int i = get(); return title + ": " + (i >= 0 && i < items.Length ? items[i] : "") + "  ▾"; };
            b = PillBtn(text(), delegate
            {
                ContextMenu m = DarkMenu.Create();
                for (int i = 0; i < items.Length; i++)
                {
                    int k = i;
                    MenuItem mi = MenuEntry(items[i], delegate { pick(k); });
                    mi.IsChecked = get() == i;
                    m.Items.Add(mi);
                }
                m.PlacementTarget = b;
                m.Placement = PlacementMode.Bottom;
                m.IsOpen = true;
            }, out label);
            TextBlock lbl = label;
            refresh = delegate { lbl.Text = text(); };
            Action r = refresh;
            pick = delegate(int i) { set(i); r(); };
            return b;
        }
    }
}
