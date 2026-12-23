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
    /// <summary>
    /// Карточка виджета: прозрачное окно без рамки, перетаскивание с зажимом по
    /// монитору, «посадка» на панель задач и всплывающая подсказка «освобождено».
    /// Все координаты — физические пиксели (Win32). Так Window.Left/Top в DIP и
    /// координаты мониторов не расходятся при разном масштабе на мониторах.
    /// </summary>
    public partial class Widget
    {
        /// <summary>Строки карточки слева направо; порядок важен для отступов.</summary>
        public enum CardRow { Ram = 0, Cpu = 1, Ssd = 2, Gpu = 3, Net = 4, Periph = 5 }

        const string CardXaml = @"
<Border xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
        xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml""
        BorderBrush=""@@CARD_STROKE@@"" BorderThickness=""1"" CornerRadius=""@@RADIUS_CARD@@"" Padding=""@@CARD_PAD@@"">
  <Border.Background>
    <LinearGradientBrush StartPoint=""0,0"" EndPoint=""0,1"">
      <GradientStop Color=""@@BG1@@"" Offset=""0""/>
      <GradientStop Color=""@@BG2@@"" Offset=""1""/>
    </LinearGradientBrush>
  </Border.Background>
  <StackPanel x:Name=""root"" Orientation=""Horizontal"" VerticalAlignment=""Center"">

    <Border x:Name=""grpRam"" CornerRadius=""@@GRP_RADIUS@@"" Background=""Transparent"" BorderBrush=""@@GRP_STROKE@@"" BorderThickness=""1"" Padding=""@@GRP_PAD@@"" Cursor=""Hand"">
      <StackPanel Orientation=""Horizontal"">
        <Border Width=""3"" Height=""16"" CornerRadius=""@@BAR_RADIUS@@"" Background=""@@TRACK_RAM@@"" VerticalAlignment=""Center"" Margin=""0,0,@@TRACK_GAP@@,0"">
          <Border x:Name=""barRam"" Height=""16"" CornerRadius=""@@BAR_RADIUS@@"" Background=""@@RAM@@"" VerticalAlignment=""Bottom""/>
        </Border>
        <TextBlock x:Name=""lblRam"" Text=""ОЗУ"" FontFamily=""@@FONT_UI@@"" FontSize=""@@FS_LABEL@@"" Foreground=""@@TEXT_LABEL@@"" VerticalAlignment=""Center"" Margin=""0,@@LABEL_DROP@@,@@LABEL_GAP@@,0""/>
        <TextBlock x:Name=""valRam"" Text=""—"" FontFamily=""@@FONT_NUM@@"" FontSize=""@@FS_VALUE@@"" FontWeight=""SemiBold""
                   Typography.NumeralAlignment=""Tabular"" Foreground=""@@TEXT_HI@@"" Width=""@@VAL_W@@"" TextAlignment=""Right"" VerticalAlignment=""Center""/>
      </StackPanel>
    </Border>

    <Border x:Name=""grpCpu"" CornerRadius=""@@GRP_RADIUS@@"" Background=""Transparent"" BorderBrush=""@@GRP_STROKE@@"" BorderThickness=""1"" Padding=""@@GRP_PAD@@"" Cursor=""Hand"">
      <StackPanel Orientation=""Horizontal"">
        <Border Width=""3"" Height=""16"" CornerRadius=""@@BAR_RADIUS@@"" Background=""@@TRACK_CPU@@"" VerticalAlignment=""Center"" Margin=""0,0,@@TRACK_GAP@@,0"">
          <Border x:Name=""barCpu"" Height=""16"" CornerRadius=""@@BAR_RADIUS@@"" Background=""@@CPU@@"" VerticalAlignment=""Bottom""/>
        </Border>
        <TextBlock x:Name=""lblCpu"" Text=""ЦП"" FontFamily=""@@FONT_UI@@"" FontSize=""@@FS_LABEL@@"" Foreground=""@@TEXT_LABEL@@"" VerticalAlignment=""Center"" Margin=""0,@@LABEL_DROP@@,@@LABEL_GAP@@,0""/>
        <TextBlock x:Name=""valCpu"" Text=""—"" FontFamily=""@@FONT_NUM@@"" FontSize=""@@FS_VALUE@@"" FontWeight=""SemiBold""
                   Typography.NumeralAlignment=""Tabular"" Foreground=""@@TEXT_HI@@"" Width=""@@VAL_W@@"" TextAlignment=""Right"" VerticalAlignment=""Center""/>
      </StackPanel>
    </Border>

    <Border x:Name=""grpGpu"" CornerRadius=""@@GRP_RADIUS@@"" Background=""Transparent"" BorderBrush=""@@GRP_STROKE@@"" BorderThickness=""1"" Padding=""@@GRP_PAD@@"" Cursor=""Hand"">
      <StackPanel Orientation=""Horizontal"">
        <Border Width=""3"" Height=""16"" CornerRadius=""@@BAR_RADIUS@@"" Background=""@@TRACK_GPU@@"" VerticalAlignment=""Center"" Margin=""0,0,@@TRACK_GAP@@,0"">
          <Border x:Name=""barGpu"" Height=""16"" CornerRadius=""@@BAR_RADIUS@@"" Background=""@@GPU@@"" VerticalAlignment=""Bottom""/>
        </Border>
        <TextBlock x:Name=""lblGpu"" Text=""ГП"" FontFamily=""@@FONT_UI@@"" FontSize=""@@FS_LABEL@@"" Foreground=""@@TEXT_LABEL@@"" VerticalAlignment=""Center"" Margin=""0,@@LABEL_DROP@@,@@LABEL_GAP@@,0""/>
        <TextBlock x:Name=""valGpu"" Text=""—"" FontFamily=""@@FONT_NUM@@"" FontSize=""@@FS_VALUE@@"" FontWeight=""SemiBold""
                   Typography.NumeralAlignment=""Tabular"" Foreground=""@@TEXT_HI@@"" Width=""@@VAL_W@@"" TextAlignment=""Right"" VerticalAlignment=""Center""/>
      </StackPanel>
    </Border>

    <Border x:Name=""grpNet"" CornerRadius=""@@GRP_RADIUS@@"" Background=""Transparent"" BorderBrush=""@@GRP_STROKE@@"" BorderThickness=""1"" Padding=""@@GRP_PAD@@"" Cursor=""Hand"">
      <StackPanel Orientation=""Horizontal"">
        <Border Width=""3"" Height=""16"" CornerRadius=""@@BAR_RADIUS@@"" Background=""@@TRACK_NET@@"" VerticalAlignment=""Center"" Margin=""0,0,@@TRACK_GAP@@,0"">
          <Border x:Name=""barNet"" Height=""16"" CornerRadius=""@@BAR_RADIUS@@"" Background=""@@NET@@"" VerticalAlignment=""Bottom""/>
        </Border>
        <TextBlock x:Name=""lblNet"" Text=""Сеть"" FontFamily=""@@FONT_UI@@"" FontSize=""@@FS_LABEL@@"" Foreground=""@@TEXT_LABEL@@"" VerticalAlignment=""Center"" Margin=""0,@@LABEL_DROP@@,@@LABEL_GAP@@,0""/>
        <TextBlock x:Name=""valNet"" Text=""—"" FontFamily=""@@FONT_NUM@@"" FontSize=""@@FS_VALUE@@"" FontWeight=""SemiBold""
                   Typography.NumeralAlignment=""Tabular"" Foreground=""@@TEXT_HI@@"" Width=""@@NET_W@@"" TextAlignment=""Right"" VerticalAlignment=""Center""/>
      </StackPanel>
    </Border>

    <Border x:Name=""btn"" Width=""@@BTN_W@@"" Height=""@@BTN_H@@"" CornerRadius=""@@GRP_RADIUS@@"" Background=""Transparent""
            BorderBrush=""@@GRP_STROKE@@"" BorderThickness=""1""
            Margin=""@@BTN_GAP@@,0,0,0"" Cursor=""Hand"">
      <TextBlock x:Name=""btnGlyph"" Text=""@@CLEAN_GLYPH@@"" FontFamily=""@@CLEAN_FONT@@"" FontSize=""13""
                 Foreground=""@@BTN_TEXT@@"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
    </Border>

    <Border x:Name=""btnDash"" Width=""@@BTN_W@@"" Height=""@@BTN_H@@"" CornerRadius=""@@GRP_RADIUS@@"" Background=""Transparent""
            BorderBrush=""@@GRP_STROKE@@"" BorderThickness=""1""
            Margin=""@@BTN_GAP@@,0,0,0"" Cursor=""Hand"">
      <TextBlock x:Name=""btnDashGlyph"" Text=""@@DASH_GLYPH@@"" FontFamily=""@@BTN_FONT@@"" FontSize=""13""
                 Foreground=""@@BTN_TEXT@@"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
    </Border>

    <Border x:Name=""btnCfg"" Width=""@@BTN_W@@"" Height=""@@BTN_H@@"" CornerRadius=""@@GRP_RADIUS@@"" Background=""Transparent""
            BorderBrush=""@@GRP_STROKE@@"" BorderThickness=""1""
            Margin=""@@BTN_GAP@@,0,0,0"" Cursor=""Hand"">
      <TextBlock x:Name=""btnCfgGlyph"" Text=""@@CFG_GLYPH@@"" FontFamily=""@@BTN_FONT@@"" FontSize=""13""
                 Foreground=""@@BTN_TEXT@@"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
    </Border>

  </StackPanel>
</Border>
";

        static readonly IFormatProvider Inv = CultureInfo.InvariantCulture;

        // Значок кнопки очистки памяти — молния. В Windows 11 это глиф шрифта
        // Segoe Fluent Icons (того же рисунка, что и остальные значки системы);
        // там, где шрифта нет (Windows 10), — символ ⚡ из Segoe UI Symbol.
        static readonly bool HasFluentIcons = FontInstalled("Segoe Fluent Icons");
        static string CleanGlyph { get { return HasFluentIcons ? "\uE945" : "\u26A1"; } }
        static string CleanFont
        {
            get { return HasFluentIcons ? "Segoe Fluent Icons, Segoe UI" : "Segoe UI Symbol, Segoe UI"; }
        }
        // Окно мониторинга (монитор) и настройки (шестерёнка) — из того же
        // набора Segoe Fluent Icons, что и молния: одинаковые толщина линии и
        // размер. На Windows 10 без Fluent — прежние знаки Segoe UI Symbol.
        static string DashGlyph { get { return HasFluentIcons ? "\uE7F4" : "\u25A6"; } }
        static string CfgGlyph { get { return HasFluentIcons ? "\uE713" : "\u2699"; } }
        static string BtnFont
        {
            get { return HasFluentIcons ? "Segoe Fluent Icons, Segoe UI" : "Segoe UI Symbol, Segoe UI"; }
        }

        static bool FontInstalled(string name)
        {
            try
            {
                foreach (FontFamily f in Fonts.SystemFontFamilies)
                    if (string.Equals(f.Source, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch { }
            return false;
        }

        /// <summary>
        /// XAML карточки с подставленной палитрой. Токены вроде @@RAM@@ живут
        /// в константе выше, чтобы тема менялась одним набором значений из
        /// Theme, а не правкой пятидесяти литералов.
        /// </summary>
        static string ThemedXaml()
        {
            return CardXaml
                .Replace("@@CARD_STROKE@@", Theme.CardStroke)
                .Replace("@@BG1@@", Theme.BgTop)
                .Replace("@@BG2@@", Theme.BgBottom)
                .Replace("@@TRACK_RAM@@", Theme.Fade(Theme.BarGood, 0x80))
                .Replace("@@TRACK_CPU@@", Theme.Fade(Theme.BarGood, 0x80))
                .Replace("@@TRACK_GPU@@", Theme.Fade(Theme.BarGood, 0x80))
                .Replace("@@TRACK_NET@@", Theme.Fade(Theme.BarGood, 0x80))
                .Replace("@@RAM@@", Theme.BarGood)
                .Replace("@@CPU@@", Theme.BarGood)
                .Replace("@@GPU@@", Theme.BarGood)
                .Replace("@@NET@@", Theme.BarGood)
                .Replace("@@TEXT_LABEL@@", Theme.TextLabel)
                .Replace("@@TEXT_HI@@", Theme.TextHi)
                .Replace("@@BTN_TEXT@@", Theme.BtnText)
                .Replace("@@FONT_UI@@", Theme.FontUi)
                .Replace("@@FONT_NUM@@", Theme.FontNum)
                .Replace("@@RADIUS_CARD@@", Theme.RadiusCard.ToString(Inv))
                .Replace("@@BAR_RADIUS@@", Theme.BarRadius.ToString(Inv))
                .Replace("@@GRP_RADIUS@@", Theme.GroupRadius.ToString(Inv))
                .Replace("@@GRP_STROKE@@", Theme.GroupStroke)
                .Replace("@@VAL_W@@", Theme.ValueWidth.ToString(Inv))
                .Replace("@@CARD_PAD@@", Theme.CardPadX.ToString(Inv) + "," + Theme.CardPadY.ToString(Inv))
                .Replace("@@GRP_PAD@@", Theme.GroupPadX.ToString(Inv) + "," + Theme.GroupPadY.ToString(Inv))
                .Replace("@@TRACK_GAP@@", Theme.TrackGap.ToString(Inv))
                .Replace("@@LABEL_GAP@@", Theme.LabelGap.ToString(Inv))
                .Replace("@@LABEL_DROP@@", Theme.LabelDrop.ToString(Inv))
                .Replace("@@FS_LABEL@@", Theme.FsLabel.ToString(Inv))
                .Replace("@@FS_VALUE@@", Theme.FsValue.ToString(Inv))
                .Replace("@@BTN_GAP@@", Theme.BtnGap.ToString(Inv))
                .Replace("@@BTN_W@@", Theme.BtnW.ToString(Inv))
                .Replace("@@BTN_H@@", Theme.BtnH.ToString(Inv))
                .Replace("@@CLEAN_GLYPH@@", CleanGlyph)
                .Replace("@@CLEAN_FONT@@", CleanFont)
                .Replace("@@DASH_GLYPH@@", DashGlyph)
                .Replace("@@CFG_GLYPH@@", CfgGlyph)
                .Replace("@@BTN_FONT@@", BtnFont)
                .Replace("@@NET_W@@", Theme.NetValueWidth.ToString(Inv));
        }

        readonly Sampler _sampler;
        readonly Program _host;
        readonly string _stateFile;
        readonly string _iconPath;

        Window _win;
        Border _card, _btn, _btnCfg, _btnDash;
        StackPanel _root;
        TextBlock _valRam, _valCpu, _valGpu, _valNet, _btnGlyph, _btnCfgGlyph;
        double _netRx = double.NaN, _netTx = double.NaN;      // последние показанные скорости: без изменений не форматируем
        TextBlock _lblRam, _lblCpu, _lblGpu, _lblNet;
        TextBlock _btnTipText;
        TextBlock _cfgTipText, _dashTipText;
        Border _grpRam, _grpCpu, _grpGpu, _grpNet;
        // заполнение шкал: высота от 0 до 16 px — та же доля, что в процентах
        Border _barRam, _barCpu, _barGpu, _barNet;
        Border[] _barBlocks;

        // Диски: на каждый физический накопитель — своя группа на карточке,
        // своё значение и своя подсказка. Список собирается, когда приходит
        // Hardware (WMI читается в фоне), поэтому группы создаются не в XAML.
        readonly List<DiskInfo> _disks = new List<DiskInfo>();
        readonly List<Border> _diskGroups = new List<Border>();
        readonly List<Border> _diskBars = new List<Border>();
        readonly List<TextBlock> _diskLabels = new List<TextBlock>();
        readonly List<TextBlock> _diskVals = new List<TextBlock>();
        bool[] _diskOn = new bool[0];
        Hardware _hwSeen;                                         // последний прочитанный Hardware: раскладку пересобираем только при смене
        string _diskState = null;      // «0,1» из state.json: какие диски видны
        string _diskKnown = null;      // «0,1» — какие диски были в прошлый раз
        SysStats _lastStats;

        // Периферия: на каждое подключённое устройство — своя строка карточки,
        // как у дисков. Список приходит из фонового обхода (Program), поэтому
        // строки создаются по месту, а не в XAML.
        readonly List<Peripheral> _periph = new List<Peripheral>();
        readonly List<Border> _periphGroups = new List<Border>();
        readonly List<TextBlock> _periphVals = new List<TextBlock>();
        readonly List<ToolTip> _periphTips = new List<ToolTip>();
        readonly List<TextBlock> _periphTipTexts = new List<TextBlock>();
        string _periphSig = "";        // всё, включая заряд
        string _periphDevSig = "";     // только состав устройств

        // Скрытый владелец, который WPF заводит окну с ShowInTaskbar = false:
        // окно с владельцем не попадает на панель задач. Свой владелец (панель
        // задач) назначается вместо него, а не вместо «нуля» — иначе WPF-овский
        // владелец теряется и карточка выскакивает на панель задач.
        IntPtr _ownOwner;
        bool _ownOwnerKnown;

        // какие строки показывать на карточке: ОЗУ, ЦП, диски, ГП, сеть,
        // периферия (периферия — одна «строка» на каждое устройство)
        readonly bool[] _rowOn = { true, true, true, true, true, true };

        // раскладка карточки: порядок строк (индексы 0-4: ОЗУ, ЦП, диски, ГП,
        // сеть) и выбранный масштаб.
        // Периферия в порядке не участвует: её строки всегда идут после метрик.
        readonly int[] _order = { 0, 1, 2, 3, 4 };
        bool _trayAnim = true;
        double _userScale = 1.0;
        const double MinUserScale = 0.9;
        const double MaxUserScale = 1.25;

        // Высота шкалы: заполнение 100 % = 16 DIP. Строка с текстом 14 px
        // занимает по высоте ~19 DIP, поэтому шкала выше 10 px читается
        // лучше, но карточку не растягивает. В XAML те же 16 — держать
        // в согласии с этим значением.
        const double BarH = 16;

        // ширина колонки значений: проценты и строка сети со стрелками;
        // в неоновой теме цифры моноширинные и шире, поэтому значения берём
        // из палитры. 33 DIP — это «100 %» впритык: в строке проценты
        // центрируются, чтобы пустой хвост колонки не висел между подписью
        // и числом, а в столбике выравниваются вправо.
        static double ValueWidth { get { return Theme.ValueWidth; } }
        // Сеть — отдельная колонка: моноширинный шрифт «Терминала» шире
        // (Consolas); меньше нельзя — «↓100.0 ↑0.0» начнёт обрезаться.
        static double NetValueWidth { get { return Theme.NetValueWidth; } }

        ScaleTransform _scaleXf;
        Popup _toast;
        TextBlock _toastText;
        DateTime? _toastUntil;

        Popup _alert;
        TextBlock _alertText;
        DateTime? _alertUntil;

        SolidColorBrush _brNormal, _brWarn, _brBtnIdle, _brBtnHover, _brBtnBusy, _brDim;
        Brush _brNetVal;
        // трёхцветные шкалы карточки: зелёный — норма, жёлтый — от WarnAt, красный — от CritAt
        Brush _brBarGood, _brBarGoodTrack, _brBarWarn, _brBarWarnTrack, _brBarCrit, _brBarCritTrack;
        Brush _brGroupStroke, _brGroupHover;         // рамка строки: обычная и при наведении
        Border[] _valGroups;                         // рамки строк в том же порядке, что _valBlocks
        Brush[] _groupThreshold;                     // цвет рамки по порогу (null — обычная)
        Brush[] _valBrushes;

        // плавная смена чисел: для каждой метрики — цель и текущее показанное
        // значение; таймер работает только пока числа едут
        TextBlock[] _valBlocks;
        double[] _animTarget;
        double[] _animShown;
        bool[] _animOn;
        int[] _lastPct;            // какой процент уже нарисован в блоке
        DispatcherTimer _animTimer;

        // Мельче этого значения (в процентах) число не анимируем, а ставим
        // сразу: при обновлении раз в секунду «набегание» на 0,8 % незаметно,
        // а каждый кадр — полная перерисовка прозрачного окна.
        const double AnimSnap = 1.5;

        // Масштаб карточки: 1 — обычный вид, меньше единицы — «посаженная» на
        // панель задач карточка. LayoutTransform меняет и размер окна при
        // SizeToContent, поэтому текст остаётся резким.
        double _scale = 1.0;
        double _naturalW, _naturalH;

        Point? _settleTo;          // отложенная физическая позиция
        bool _settleScheduled;
        Native.RECT? _pinBand;     // панель задач, с которой карточка «съехала» при смене раскладки
        bool _autoHidden;          // спрятана сама из-за полного экрана (не пользователем)
        bool _firstLoad = true;
        Point? _lastPx;            // последняя физическая позиция (для Show после Hide)

        // перетаскивание
        System.Drawing.Point? _dragFrom;
        Native.RECT _dragRect;
        bool _hasDragRect;

        bool _hasState;
        double _stateX, _stateY;

        public event Action MenuRequested;
        public event Action VisibilityChanged;
        public event Action SettingsRequested;
        /// <summary>Карточка сдвинулась (перетаскивание, «посадка» после смены размера).</summary>
        public event Action PositionChanged;
        /// <summary>Windows сообщила о подключении или отключении устройства.</summary>
        public event Action DeviceChanged;

        readonly Alerts _alerts = new Alerts();
        string _alertsFile;

        public Widget(Sampler sampler, Program host)
        {
            _sampler = sampler;
            _host = host;
            _stateFile = AppPaths.File_("state.json");
            _iconPath = Path.Combine(AppPaths.AppDir, "icon.ico");

            // язык читаем до сборки окна: подписи сразу строятся нужные
            Lang.Load(_stateFile);

            _alertsFile = AppPaths.File_("alerts.json");
            _alerts.Load(_alertsFile);
            _net = new NetInfo(AppPaths.File_("traffic.json"), AppPaths.File_("net.json"));
            PeriphLog.Load(AppPaths.File_("periph.json"));
            _net.Start();
            _alerts.Raised += OnAlert;
            _alerts.PeripheralLow += OnPeripheralLow;
            _alerts.DiskFreeLow += OnDiskFreeLow;
            StartAutoPilot();

            BuildWindow();
            PositionChanged += delegate { RepositionPills(); };
        }

        public Window Win { get { return _win; } }
        public Alerts Alerts { get { return _alerts; } }

        NetInfo _net;

        /// <summary>Остановить фоновую службу сети и сохранить счётчики трафика.</summary>
        public void Shutdown()
        {
            try { ShutdownGameExtras(); } catch { }
            try { if (_net != null) _net.Dispose(); } catch { }
            try { if (_dash != null) _dash.Close(); } catch { }
            SaveHistory(true);
            LoadArchive.Flush();
        }

        // История нагрузки на диск (history.txt): раз в 5 минут и при выходе — график за сутки
        // переживает перезапуск. Читается при первом замере.
        bool _histLoaded;
        DateTime _histSaved = DateTime.UtcNow;
        static readonly object HistWriteGate = new object();      // две записи подряд (периодическая и при выходе) не делят один .tmp

        void LoadHistory()
        {
            _histLoaded = true;
            try { _hist.Load(AppPaths.File_("history.txt")); }
            catch (Exception ex) { ErrorLog.Write("history load", ex); }
        }

        void SaveHistory()
        {
            SaveHistory(false);
        }

        /// <summary>sync — записать до выхода из процесса; иначе текст собирается здесь, а файл пишется в пуле.</summary>
        void SaveHistory(bool sync)
        {
            _histSaved = DateTime.UtcNow;
            if (!_histLoaded) return;      // ничего не читали — перезаписать нечем
            try
            {
                string file = AppPaths.File_("history.txt");
                string text = _hist.Serialize();      // массивы читаются на UI-потоке
                if (sync)
                {
                    lock (HistWriteGate) { AtomicFile.WriteAllText(file, text); }
                    return;
                }
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        lock (HistWriteGate) { AtomicFile.WriteAllText(file, text); }
                    }
                    catch (Exception ex) { ErrorLog.Write("history save", ex); }
                });
            }
            catch (Exception ex) { ErrorLog.Write("history save", ex); }
        }

        /// <summary>Перезапустить приложение (применить настройки, читаемые при старте).</summary>
        public void RestartApp()
        {
            _host.Restart();
        }

        // ------------------------------------------------------------ новые записи автозагрузки

        DispatcherTimer _autoWatch;

        /// <summary>Раз в 15 минут проверяет автозагрузку; о новых записях — тревога и строка в журнале.</summary>
        void StartAutostartWatch()
        {
            DelayedStart.RunSession();       // отложенные записи автозагрузки: запуск при входе, один раз за сеанс
            Autostart.NewFound += delegate(List<StartupItem> fresh)
            {
                try { _win.Dispatcher.BeginInvoke((Action)delegate { OnNewAutostart(fresh); }); } catch { }
            };
            _autoWatch = new DispatcherTimer();
            _autoWatch.Interval = TimeSpan.FromSeconds(90);      // первая проверка вскоре после запуска
            _autoWatch.Tick += delegate
            {
                _autoWatch.Interval = TimeSpan.FromMinutes(15);
                try { Autostart.Run(null); } catch { }
            };
            _autoWatch.Start();

            // карантин: раз в 3 секунды завершает программы из списка (без правил — пустой вызов)
            var qt = new DispatcherTimer();
            qt.Interval = TimeSpan.FromSeconds(3);
            qt.Tick += delegate
            {
                try { Quarantine.Tick(); } catch (Exception ex) { ErrorLog.Write("quarantine", ex); }
                try { ProcRules.Tick(); } catch (Exception ex) { ErrorLog.Write("proc rules", ex); }
            };
            // свободное место по дискам: замер через минуту после запуска и дальше раз в 30 минут; прогноз «места хватит на N дней»
            var dt = new DispatcherTimer();
            dt.Interval = TimeSpan.FromSeconds(60);
            dt.Tick += delegate
            {
                dt.Interval = TimeSpan.FromMinutes(30);
                try
                {
                    DiskHistory.Sample();
                    foreach (string m in DiskHistory.Alerts())
                    {
                        AlertLog.Add(1, m);
                        if (_alerts.Enabled && !_alerts.InQuiet()) ShowAlert(m);
                    }
                }
                catch (Exception ex) { ErrorLog.Write("disk history", ex); }
            };
            dt.Start();
            ProcRules.Alert += delegate(string text)
            {
                AlertLog.Add(1, Lang.S("Правило: ", "Rule: ") + text);
                if (_alerts.Enabled && !_alerts.InQuiet()) ShowAlert(Lang.S("Правило: ", "Rule: ") + text);
            };
            // еженедельный дайджест здоровья: проверка раз в 5 минут, показывается не чаще раза в 7 дней
            var dg = new DispatcherTimer();
            dg.Interval = TimeSpan.FromMinutes(5);
            dg.Tick += delegate
            {
                try { Digest.ShowIfDue(delegate(string msg) { ShowNote(msg); }); }
                catch (Exception ex) { ErrorLog.Write("digest", ex); }
                try { if (!Native.UserBusy()) DailyBrief.ShowIfDue(delegate(string msg) { ShowNote(msg); }); }
                catch (Exception ex) { ErrorLog.Write("dailybrief", ex); }
                try { MaintenanceStore.NotifyDue(delegate(string msg) { ShowNote(msg); }); }
                catch (Exception ex) { ErrorLog.Write("maintenance notify", ex); }
            };
            dg.Start();
            // «Сводка за сутки»: первая проверка через полминуты после запуска, дальше — вместе с дайджестом
            var db = new DispatcherTimer();
            db.Interval = TimeSpan.FromSeconds(30);
            db.Tick += delegate
            {
                db.Stop();
                try { if (!Native.UserBusy() && (_alerts == null || !_alerts.ForceQuiet)) DailyBrief.ShowIfDue(delegate(string msg) { ShowNote(msg); }); }
                catch (Exception ex) { ErrorLog.Write("dailybrief", ex); }
            };
            db.Start();
            qt.Start();
        }

        void OnNewAutostart(List<StartupItem> fresh)
        {
            if (fresh == null || fresh.Count == 0) return;
            string msg = fresh.Count == 1
                ? Lang.S("Новая запись автозагрузки: ", "New startup entry: ") + fresh[0].Name + " (" + fresh[0].Source + ")"
                : Lang.S("Новых записей автозагрузки: ", "New startup entries: ") + fresh.Count + " — " + fresh[0].Name + Lang.S(" и др.", " and more");
            AlertLog.Add(1, msg);
            if (!_alerts.Enabled || _alerts.InQuiet()) return;
            ShowAlert(msg);
        }

        /// <summary>Оповещения включены; переключатель живёт в меню и в alerts.json.</summary>
        public bool AlertsEnabled
        {
            get { return _alerts.Enabled; }
            set
            {
                if (_alerts.Enabled == value) return;
                _alerts.Enabled = value;
                if (!value)
                {
                    _alert.IsOpen = false;
                    _alertUntil = null;
                }
                _alerts.Save(_alertsFile);
            }
        }
        public bool IsVisible { get { return _win != null && _win.IsVisible; } }

        public IntPtr Handle
        {
            get
            {
                try { return new WindowInteropHelper(_win).Handle; }
                catch { return IntPtr.Zero; }
            }
        }

        public bool GetRect(out Native.RECT r)
        {
            r = new Native.RECT();
            IntPtr h = Handle;
            return h != IntPtr.Zero && Native.GetWindowRect(h, out r);
        }
    }
}
