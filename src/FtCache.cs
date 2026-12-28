// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace SysWidget
{
    /// <summary>
    /// Кэш готового текста для таблиц. Построение FormattedText — самая дорогая часть отрисовки ячейки; при движении мыши
    /// таблица перерисовывается целиком (подсветка строки), и без кэша текст всех видимых ячеек строился бы заново на каждом шаге.
    /// Ключ — всё, от чего зависит вид текста (строка, размер, кисть, шрифт, ширина, выравнивание, масштаб экрана).
    /// </summary>
    internal sealed class FtCache
    {
        const int MaxEntries = 3000;

        struct Key : IEquatable<Key>
        {
            public string S;
            public Brush B;
            public Typeface Tf;
            public double Size, W, Dpi;
            public bool Right;

            public bool Equals(Key o)
            {
                return S == o.S && ReferenceEquals(B, o.B) && Size == o.Size && W == o.W && Dpi == o.Dpi && Right == o.Right && Tf.Equals(o.Tf);
            }

            public override bool Equals(object obj) { return obj is Key && Equals((Key)obj); }

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = S == null ? 0 : S.GetHashCode();
                    h = h * 31 + (B == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(B));
                    h = h * 31 + W.GetHashCode();
                    h = h * 31 + Size.GetHashCode();
                    return h;
                }
            }
        }

        readonly Dictionary<Key, FormattedText> _map = new Dictionary<Key, FormattedText>();

        /// <summary>Естественная ширина строки без обрезки (для автоподбора ширины столбца по двойному щелчку).</summary>
        public double Measure(string s, double size, Typeface tf, double dpi)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            FormattedText ft = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, size, Brushes.Black, dpi);
            ft.MaxTextWidth = 100000;
            ft.MaxLineCount = 1;
            return ft.WidthIncludingTrailingWhitespace;
        }

        public FormattedText Get(string s, double size, Brush b, Typeface tf, double maxW, bool right, double dpi, double maxH)
        {
            var k = new Key { S = s ?? "", B = b, Tf = tf, Size = size, W = maxW, Dpi = dpi, Right = right };
            FormattedText ft;
            if (_map.TryGetValue(k, out ft)) return ft;
            ft = new FormattedText(k.S, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, size, b, dpi);
            ft.MaxTextWidth = Math.Max(1, maxW);
            ft.MaxTextHeight = maxH;
            ft.Trimming = TextTrimming.CharacterEllipsis;
            if (right) ft.TextAlignment = TextAlignment.Right;
            if (_map.Count >= MaxEntries) _map.Clear();
            _map[k] = ft;
            return ft;
        }
    }
}
