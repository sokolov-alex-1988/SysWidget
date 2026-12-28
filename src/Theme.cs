// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SysWidget
{
    /// <summary>
    /// Единая палитра и типографика приложения. Любое окно, плашка и меню берут
    /// цвета и шрифты отсюда — так весь виджет выглядит как одно приложение,
    /// а не набор случайных функций.
    /// </summary>
    public static class Theme
    {

        /// <summary>
        /// Тёмная тема: почти чёрный тёплый фон, тёплые серо-коричневые рамки с пунктами на линиях,
        /// текст слоновой кости, зелёно-жёлто-красная логика метрик. Графики точечные.
        /// </summary>
        static void ApplyDark()
        {
            Bg = "#FF1B1917"; BgTop = "#FF24211D"; BgBottom = "#FF141311";
            CardStroke = "#FF5A5245";
            Surface = "#FF24211D"; SurfaceHover = "#FF332F28"; SurfaceActive = "#40B8BB26";
            Stroke = "#FF5A5245"; StrokeStrong = "#FF7C7261"; StrokeSoft = "#FF2E2A23";
            TextHi = "#FFE6DCC8"; TextMid = "#FFA89C84"; TextLabel = "#FFD2C4A6";
            BtnText = "#FFE6DCC8"; BtnHover = "#335A5245"; BtnBusy = "#33FABD2F";
            GroupStroke = "#FF5A5245";
            RamColor = "#FFB8BB26"; CpuColor = "#FF8EC07C"; SsdColor = "#FFFABD2F";
            HddColor = "#FFD3869B"; GpuColor = "#FFD3869B"; NetColor = "#FF83A598";
            WarnColor = "#FFFB4934"; BattMidColor = "#FFFABD2F";
            BarGood = "#FF8FE86A"; BarWarn = "#FFFFD23F"; BarCrit = "#FFFF5A4A";
            Accent = "#FFB8BB26"; OkColor = "#FFB8BB26";
            TrayBg = "#1B1917"; TrayStroke = "#7C7261"; TrayHead = "#E6DCC8"; TrayBody = "#B8BB26";
            FontUi = "Cascadia Mono, Consolas, Courier New"; FontNum = FontUi; FontMenu = "Consolas";
            RadiusCard = 3; RadiusPill = 3; BarRadius = 1.0; GroupRadius = 2;
            ValueWidth = 36; NetValueWidth = 90;
        }

        /// <summary>
        /// Светлая тема: тёплый бумажный фон, тёмный текст и приглушённые цвета метрик.
        /// Раскладка, точечные графики и типографика — как у тёмной; палитра подобрана
        /// так, чтобы линии, шкалы и таблицы читались на светлом фоне.
        /// </summary>
        static void ApplyLight()
        {
            ApplyDark();      // раскладка, шрифты и скругления те же; ниже — только цвета
            Bg = "#F4EFE4"; BgTop = "#FAF6EE"; BgBottom = "#EAE2D2";
            CardStroke = "#C4B79E";
            Surface = "#FBF8F1"; SurfaceHover = "#EFE7D8"; SurfaceActive = "#33556B15";
            Stroke = "#B3A68E"; StrokeStrong = "#8E816B"; StrokeSoft = "#DDD3C0";
            TextHi = "#2B2620"; TextMid = "#6B6052"; TextLabel = "#443C32";
            BtnText = "#2B2620"; BtnHover = "#224A3F2E"; BtnBusy = "#33A56A00";
            GroupStroke = "#C4B79E";
            RamColor = "#5F6E12"; CpuColor = "#2E6B3A"; SsdColor = "#985A00";
            HddColor = "#8E2F4E"; GpuColor = "#7A3E7E"; NetColor = "#1F6B70";
            WarnColor = "#C0392B"; BattMidColor = "#9A6500";
            BarGood = "#2E8B4A"; BarWarn = "#B58900"; BarCrit = "#C0392B";
            Accent = "#556B15"; OkColor = "#2E7D32";
            TrayBg = "#2B2620"; TrayStroke = "#8E816B"; TrayHead = "#F4EFE4"; TrayBody = "#A8B523";
        }

        // Цвета ниже — стартовые значения полей: Apply() (вызывается один раз при запуске, до создания окон)
        // ставит палитру выбранной темы, поэтому эти значения на экране не видны.

        // --- поверхности ---
        public static string Bg = "#FF1F1F28";          // фон панели и настроек
        public static string BgTop = "#FF252530";       // верх градиента карточки
        public static string BgBottom = "#FF1A1A22";    // низ градиента карточки
        public static string CardStroke = "#26DCD7BA";  // рамка карточки
        public static string Surface = "#FF2A2A37";     // плашки, меню
        public static string SurfaceHover = "#FF363646";// наведение в меню
        public static string SurfaceActive = "#40DCD7BA";// выбранный/включённый чип
        public static string Stroke = "#33DCD7BA";      // рамка плашек
        public static string StrokeStrong = "#1FDCD7BA";// рамка панели, настроек
        public static string StrokeSoft = "#1ADCD7BA";  // мягкая заливка кнопок

        // --- текст ---
        public static string TextHi = "#FFDCD7BA";
        public static string TextMid = "#FF8A8878";
        public static string TextLabel = "#FFB0AB8C";   // подписи строк карточки
        public static string BtnText = "#FFDCD7BA";     // глифы кнопок карточки
        public static string BtnHover = "#1FDCD7BA";
        public static string BtnBusy = "#33E6C384";
        public static string GroupStroke = "#26DCD7BA";  // рамка строки карточки

        // --- цвета метрик (они же цветные точки на карточке) ---
        public static string RamColor = "#98BB6C";
        public static string CpuColor = "#7E9CD8";
        public static string SsdColor = "#E6C384";
        public static string HddColor = "#D27E99";
        public static string GpuColor = "#957FB8";
        public static string NetColor = "#7FB4CA";
        public static string WarnColor = "#E46876";
        public static string BattMidColor = "#FFA066";   // заряд 49–20 %
        // яркие цвета трёхцветных шкал компактной карточки: норма / предупреждение / критично
        public static string BarGood = "#FF5FE283", BarWarn = "#FFF0D84F", BarCrit = "#FFF26A5A";

        // --- акценты оболочки окон (заголовки, активные вкладки) и цвет «всё в порядке»
        public static string Accent = "#FF7E9CD8";
        public static string OkColor = "#FF98BB6C";

        // --- значок в трее (RGB; прозрачность задаёт TrayIconFactory) ---
        public static string TrayBg = "#1F1F28";
        public static string TrayStroke = "#DCD7BA";
        public static string TrayHead = "#DCD7BA";
        public static string TrayBody = "#98BB6C";

        // --- типографика и геометрия ---
        // Одна гарнитура на всё приложение. Цифры — та же семья с табличными
        // цифрами (Typography.NumeralAlignment), отдельного моноширинного
        // шрифта больше нет. В меню трея — обычный Segoe UI: GDI+ не умеет
        // вариативные имена, а рисунок у них один.
        public static string FontUi = "Segoe UI Variable Text, Segoe UI";
        public static string FontNum = FontUi;
        public static string FontMenu = "Segoe UI";
        public static double SizeText = 11;     // подписи
        public static double RadiusCard = 8;
        public static double RadiusPill = 8;
        public static double ChipPadX = 5;      // боковой отступ чипов-переключателей: рамка ближе к тексту; меняется здесь для всех сразу
        public static double PillPadX = 6;      // боковой отступ кнопок-«таблеток» и выпадающих списков
        public static double BarRadius = 1.5;   // скругление шкалы
        public static double GroupRadius = 6;   // скругление рамки строки
        public static double ValueWidth = 36;   // колонка значения; точное значение задаёт Apply под шрифт темы
        public static double NetValueWidth = 72;

        // --- плотность карточки (DIP): все отступы в одном месте, чтобы
        // XAML и строки, созданные кодом (диски, периферия), не расходились
        public static double Gap = 4;                        // единый зазор: поля карточки, блоки, кнопки
        public static double CardPadX { get { return Gap; } }
        public static double CardPadY { get { return Gap; } }
        public static double GroupPadX = 3, GroupPadY = 1;   // внутри рамки строки
        public static double TrackGap = 4;      // шкала — подпись
        public static double LabelGap = 1;      // подпись — значение
        // Подпись (10.5) и значение (14) стоят на одной линии: у более мелкого шрифта
        // основание букв выше, чем у цифр, на 1,5 DIP (замер по отрисовке). Верхний
        // отступ подписи вдвое больше сдвига, потому что подпись центрируется по высоте.
        public static double LabelDrop = 3;
        public static double IconGap = 2;       // значок периферии — следующий
        public static double RowGap { get { return Gap; } }    // между строками в ряду
        public static double BtnGap { get { return Gap; } }    // перед кнопками «⟳» и «⚙»
        public static double BtnW = 26, BtnH = 24;
        public static double FsLabel = 10.5, FsValue = 14;   // шрифты подписи и значения карточки

        /// <summary>
        /// Выбрать палитру темы из настроек. Вызывается один раз при старте — до создания окон, меню и значка трея:
        /// они читают Theme в конструкторах. Тема 0 — «Тёмная», 1 — «Светлая»; акцент — зелёный, янтарный или голубой.
        /// </summary>
        public static void Apply()
        {
            if (Prefs.ThemeChoice == 1) ApplyLight(); else ApplyDark();
            ApplyAccent();
        }

        /// <summary>Акцентная палитра поверх выбранной темы: кнопки, выбранные чипы, заголовки, капли в трее.</summary>
        static void ApplyAccent()
        {
            if (Prefs.AccentChoice != 1 && Prefs.AccentChoice != 2) return;     // 0 — зелёный уже в теме
            bool light = Prefs.ThemeChoice == 1;
            if (Prefs.AccentChoice == 1)
            {
                Accent = light ? "#FF985A00" : "#FFFABD2F";
                TrayBody = "#FABD2F";
            }
            else
            {
                Accent = light ? "#FF1F6B70" : "#FF7FB4CA";
                TrayBody = "#7FB4CA";
            }
            SurfaceActive = Fade(Accent, light ? (byte)0x33 : (byte)0x40);
        }

        /// <summary>
        /// Накладывает настройки пользователя (Prefs) поверх палитры темы:
        /// плотность отступов и масштаб шрифтов карточки.
        /// Вызывается один раз при старте, сразу после Apply, — до создания окон.
        /// </summary>
        public static void ApplyPrefs()
        {
            switch (Prefs.Density)
            {
                // Один зазор Gap: от рамки карточки до блоков со всех четырёх сторон,
                // между блоками (в ряду и в столбике) и между кнопками.
                case 1:   // обычно
                    GroupPadX = 4; GroupPadY = 2;
                    TrackGap = 6; LabelGap = 2; IconGap = 3;
                    Gap = 6; BtnW = 28; BtnH = 26;
                    break;
                case 2:   // свободно
                    GroupPadX = 5; GroupPadY = 3;
                    TrackGap = 7; LabelGap = 3; IconGap = 4;
                    Gap = 8; BtnW = 30; BtnH = 28;
                    break;
                default:  // компактно
                    GroupPadX = 3; GroupPadY = 1;
                    TrackGap = 4; LabelGap = 1; IconGap = 2;
                    Gap = 4; BtnW = 26; BtnH = 24;
                    break;
            }

            // Шрифты карточки: подпись и значение растут вместе, а колонки значений
            // и сдвиг подписи к общей линии основания — пропорционально.
            double f = Prefs.FontScale;
            FsLabel = 10.5 * f;
            FsValue = 14 * f;
            ValueWidth = Math.Ceiling(ValueWidth * f);
            NetValueWidth = Math.Ceiling(NetValueWidth * f);
            LabelDrop = Math.Round(3 * f * 2) / 2;
        }
        // --- чипы-переключатели (режимы, периоды, виды): выбранный чип заметен сразу — заливка и рамка акцентного цвета, жирная подпись ---

        /// <summary>Заливка чипа: выбранный — акцентный тон, остальные — мягкая; при наведении светлее.</summary>
        public static string ChipFill(bool on, bool hover)
        {
            if (on) return Accent;
            return hover ? BtnHover : StrokeSoft;
        }

        /// <summary>Цвет текста выбранного чипа или вкладки: акцент.</summary>
        public static string OnText { get { return Bg; } }

        /// <summary>Рамка чипа: у выбранного всегда акцентная, у остальных только при наведении.</summary>
        public static string ChipBorder(bool on, bool hover)
        {
            return on ? Accent : (hover ? Stroke : null);
        }

        /// <summary>
        /// Тот же цвет с прозрачностью — фон шкалы под заполнением. Строка
        /// вида «#RRGGBB» превращается в «#AARRGGBB».
        /// </summary>
        public static string Fade(string hex, byte alpha)
        {
            string h = hex.TrimStart('#');
            // на входе бывает и «#RRGGBB», и «#AARRGGBB» — берём только цвет
            if (h.Length > 6) h = h.Substring(h.Length - 6);
            return "#" + alpha.ToString("X2") + h;
        }

        /// <summary>Коэффициент шрифтов окна настроек: базовые 10–11 DIP читались плохо.</summary>
        public const double SettingsFontScale = 1.15;

        /// <summary>Размер шрифта окна настроек: базовый размер × коэффициент, с шагом 0,5 DIP.</summary>
        public static double Fs(double size)
        {
            return Math.Round(size * SettingsFontScale * 2) / 2;
        }

        /// <summary>Кисть WPF по строке цвета; замораживаем — так быстрее рисуется.</summary>
        public static SolidColorBrush B(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        /// <summary>Цвет для WinForms (меню в трее).</summary>
        public static System.Drawing.Color C(string hex)
        {
            return System.Drawing.ColorTranslator.FromHtml(hex);
        }

        /// <summary>
        /// Плашка сообщения/подсказки — один вид на всё приложение:
        /// уведомления, подсказки к карточке и кнопке.
        /// </summary>
        public static Border Pill(out TextBlock text)
        {
            text = new TextBlock();
            text.Foreground = B(TextHi);
            text.FontFamily = new FontFamily(FontUi);
            text.FontSize = SizeText;
            text.LineHeight = 15;

            var border = new Border();
            border.Background = B(Surface);
            border.BorderBrush = B(Stroke);
            border.BorderThickness = new Thickness(1);
            border.CornerRadius = new CornerRadius(RadiusPill);
            border.Padding = new Thickness(9, 5, 9, 5);
            border.Child = text;
            return border;
        }

        /// <summary>
        /// Плашка предупреждения: та же форма, отступы и шрифт, что у обычной
        /// плашки, но с красной точкой и красноватой рамкой — чтобы тревогу было
        /// видно сразу, не выбиваясь из общего вида.
        /// </summary>
        /// <summary>
        /// Системная подсказка при наведении в фирменном виде: та же плашка Pill
        /// (фон, рамка, шрифт), без белой системной рамки и тени. Шаблон
        /// подменяем заглушкой, как в Widget.MakeTip.
        /// </summary>
        public static ToolTip Tip(string text)
        {
            TextBlock t = new TextBlock();
            t.Foreground = B(TextHi);
            t.FontFamily = new FontFamily(FontUi);
            t.FontSize = SizeText;
            t.LineHeight = 15;
            t.TextWrapping = TextWrapping.Wrap;
            t.MaxWidth = 300;
            t.Text = text;

            var border = new Border();
            border.Background = B(Surface);
            border.BorderBrush = B(Stroke);
            border.BorderThickness = new Thickness(1);
            border.CornerRadius = new CornerRadius(RadiusPill);
            border.Padding = new Thickness(9, 5, 9, 5);
            border.Child = t;

            var tip = new ToolTip();
            tip.HasDropShadow = false;
            tip.Background = Brushes.Transparent;
            tip.BorderThickness = new Thickness(0);
            tip.Padding = new Thickness(0);
            var tpl = new ControlTemplate(typeof(ToolTip));
            tpl.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
            tip.Template = tpl;
            tip.Content = border;
            return tip;
        }

        /// <summary>Задать подсказку в фирменном виде; если она уже такая — только обновить текст.</summary>
        public static void SetTip(FrameworkElement el, string text)
        {
            if (el == null) return;
            var tip = el.ToolTip as ToolTip;
            Border b = tip == null ? null : tip.Content as Border;
            TextBlock t = b == null ? null : b.Child as TextBlock;
            if (t != null)
            {
                if (t.Text != text) t.Text = text;
                return;
            }
            el.ToolTip = Tip(text);
        }

        public static Border AlertPill(out TextBlock text)
        {
            text = new TextBlock();
            text.Foreground = B(TextHi);
            text.FontFamily = new FontFamily(FontUi);
            text.FontSize = SizeText;
            text.LineHeight = 15;
            text.VerticalAlignment = VerticalAlignment.Center;

            var dot = new Ellipse();
            dot.Width = 6;
            dot.Height = 6;
            dot.Fill = B(WarnColor);
            dot.VerticalAlignment = VerticalAlignment.Center;
            dot.Margin = new Thickness(0, 0, 7, 0);

            var row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            row.Children.Add(dot);
            row.Children.Add(text);

            var border = new Border();
            border.Background = B(Surface);
            border.BorderBrush = B(Fade(WarnColor, 0x66));
            border.BorderThickness = new Thickness(1);
            border.CornerRadius = new CornerRadius(RadiusPill);
            border.Padding = new Thickness(9, 5, 9, 5);
            border.Child = row;
            return border;
        }
    }
}
