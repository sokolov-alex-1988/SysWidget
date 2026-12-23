// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SysWidget
{
    /// <summary>
    /// Вкладки окна настроек и общие кирпичики для новых настроек: ряд чипов
    /// «выбери одно», переключатель, шаговый регулятор. Каждый кирпичик сам
    /// перерисовывается из Refresh (список _repaints), поэтому состояние чипа
    /// всегда берётся из Prefs, а не хранится в окне.
    /// </summary>
    public sealed partial class SettingsWindow
    {
        const int TabCount = 5;

        StackPanel[] _pages;
        Border[] _tabChips;
        TextBlock[] _tabTexts;
        int _tab;

        // подсказки и плашка «нужен перезапуск» видны на всех вкладках
        Border _restartBar;

        readonly List<Action> _repaints = new List<Action>();

        // ------------------------------------------------------------- вкладки

        /// <summary>Панель вкладок; страницы создаются здесь же, содержимое наполняет Build.</summary>
        FrameworkElement BuildTabBar(StackPanel root)
        {
            string[] names =
            {
                Lang.S("Карточка", "Card"), Lang.S("Вид", "Look"), Lang.S("Данные", "Data"),
                Lang.S("Тревоги", "Alerts"), Lang.S("Система", "System")
            };

            var grid = new System.Windows.Controls.Primitives.UniformGrid();
            grid.Columns = TabCount;
            grid.Margin = new Thickness(0, 10, 0, 0);

            _tabChips = new Border[TabCount];
            _tabTexts = new TextBlock[TabCount];
            _pages = new StackPanel[TabCount];

            for (int i = 0; i < TabCount; i++)
            {
                int idx = i;
                var t = new TextBlock();
                t.Text = names[i].ToUpperInvariant();
                t.FontFamily = new FontFamily(Theme.FontUi);
                t.FontSize = Theme.Fs(11);
                t.FontWeight = FontWeights.SemiBold;
                t.VerticalAlignment = VerticalAlignment.Center;
                t.HorizontalAlignment = HorizontalAlignment.Center;
                TermFx.Glow(t);
                _tabTexts[i] = t;

                var b = new Border();
                b.Child = t;
                b.Padding = new Thickness(2, 4, 2, 4);
                b.Margin = new Thickness(i == 0 ? 0 : 4, 0, 0, 0);
                b.BorderThickness = new Thickness(0, 0, 0, 2);
                b.BorderBrush = Brushes.Transparent;
                b.Background = Brushes.Transparent;
                b.Cursor = Cursors.Hand;
                b.Tag = NoDragTag;
                b.MouseEnter += delegate { if (idx != _tab) t.Foreground = Theme.B(Theme.TextHi); };
                b.MouseLeave += delegate { PaintTabs(); };
                b.MouseLeftButtonUp += delegate { ShowTab(idx); };
                _tabChips[i] = b;
                grid.Children.Add(b);

                _pages[i] = new StackPanel();
                _pages[i].Visibility = i == _tab ? Visibility.Visible : Visibility.Collapsed;
            }
            return grid;
        }

        void ShowTab(int index)
        {
            if (_pages == null || index < 0 || index >= TabCount) return;
            _tab = index;
            if (_scroll != null) _scroll.ScrollToTop();
            for (int i = 0; i < TabCount; i++)
                _pages[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
            Refresh();

            // размер под текущую вкладку: окно само сжимается/растёт под её
            // содержимое (минимально, но всё видно), затем подтягиваем к границам экрана
            if (_win != null)
                _win.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,
                    (Action)delegate
                    {
                        AutoFit();
                        _win.UpdateLayout();
                        Place();
                    });
        }

        void PaintTabs()
        {
            if (_tabChips == null) return;
            for (int i = 0; i < TabCount; i++)
            {
                bool on = i == _tab;
                if (_tabChips[i] == null || _tabTexts[i] == null) continue;
                _tabTexts[i].Foreground = Theme.B(on ? Theme.OnText : Theme.TextMid);
                _tabChips[i].BorderBrush = Brushes.Transparent;
                _tabChips[i].Background = on ? Theme.B(Theme.Accent) : Brushes.Transparent;
            }
        }

        // ---------------------------------------------------------- кирпичики

        /// <summary>Ряд чипов «выбери одно»: текущее значение берётся из get, выбор уходит в set.</summary>
        FrameworkElement Choice(string[] labels, Func<int> get, Action<int> set)
        {
            var host = new StackPanel();
            host.Orientation = Orientation.Horizontal;
            host.HorizontalAlignment = HorizontalAlignment.Right;

            var chips = new Border[labels.Length];
            var texts = new TextBlock[labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                int idx = i;
                chips[i] = Toggle(labels[i], out texts[i]);
                if (i == 0) chips[i].Margin = new Thickness(0);
                chips[i].MouseLeftButtonUp += delegate { set(idx); Refresh(); };
                host.Children.Add(chips[i]);
            }

            _repaints.Add(delegate
            {
                int cur = get();
                for (int i = 0; i < chips.Length; i++) Paint(chips[i], texts[i], i == cur);
            });
            return host;
        }

        /// <summary>Переключатель «Вкл / Выкл».</summary>
        FrameworkElement OnOff(Func<bool> get, Action<bool> set)
        {
            TextBlock text;
            Border chip = Toggle(Lang.S("Выключено", "Off"), out text);
            chip.Margin = new Thickness(0);
            chip.MouseLeftButtonUp += delegate { set(!get()); Refresh(); };
            _repaints.Add(delegate
            {
                bool on = get();
                Paint(chip, text, on);
                text.Text = on ? Lang.S("Включено", "On") : Lang.S("Выключено", "Off");
            });
            return chip;
        }

        /// <summary>«− значение +»: текст значения собирает text(), кнопки зовут dec и inc.</summary>
        FrameworkElement Stepper(Func<string> text, Action dec, Action inc)
        {
            TextBlock value = LimitValue();
            _repaints.Add(delegate { value.Text = text(); });
            return LimitEditor(value, delegate { dec(); Refresh(); }, delegate { inc(); Refresh(); });
        }

        /// <summary>Кнопка-действие: нажал — сделалось (без состояния).</summary>
        Border ActionChip(string label, Action act)
        {
            TextBlock text;
            Border chip = Toggle(label, out text);
            chip.MouseLeftButtonUp += delegate { act(); };
            text.Foreground = Theme.B(Theme.TextHi);
            return chip;
        }

        /// <summary>Изменили настройку вида, которая действует сразу, — сохранить и применить.</summary>
        void LookChanged()
        {
            Prefs.Save();
            _widget.ApplyLook();
        }

        // ------------------------------------------------------------ вкладка «Вид»

        void BuildLookTab(StackPanel page)
        {
            // --- тема, плотность, шрифт: читаются при создании окон — нужен перезапуск
            page.Children.Add(Section(Lang.S("ТЕМА", "THEME")));

            page.Children.Add(Line(Lang.S("Оформление", "Appearance"),
                Choice(new[] { Lang.S("Терминал", "Terminal"), Lang.S("Консоль", "Console"), Lang.S("Консоль светлая", "Console light") },
                    delegate { return Prefs.ThemeChoice; },
                    delegate(int i) { Prefs.ThemeChoice = i; Prefs.Save(); })));

            page.Children.Add(Section(Lang.S("ТЕРМИНАЛ", "TERMINAL")));

            page.Children.Add(Line(Lang.S("Яркость (тема «Терминал»)", "Brightness (Terminal theme)"),
                Stepper(
                    delegate { return Prefs.TermBright + "%"; },
                    delegate { Prefs.TermBright = Math.Max(40, Prefs.TermBright - 10); Prefs.Save(); Refresh(); },
                    delegate { Prefs.TermBright = Math.Min(120, Prefs.TermBright + 10); Prefs.Save(); Refresh(); })));

            page.Children.Add(Line(Lang.S("Цвет свечения («Терминал»)", "Phosphor colour (Terminal)"),
                Choice(new[] { Lang.S("Зелёный", "Green"), Lang.S("Янтарный", "Amber"), Lang.S("Белый", "White") },
                    delegate { return Prefs.TermPhosphor; },
                    delegate(int i) { Prefs.TermPhosphor = i; Prefs.Save(); })));

            page.Children.Add(Line(Lang.S("Линии развёртки", "Scan lines"),
                OnOff(delegate { return Prefs.TermScan; }, delegate(bool v) { Prefs.TermScan = v; Prefs.Save(); Refresh(); })));
            page.Children.Add(Line(Lang.S("Свечение текста", "Text glow"),
                OnOff(delegate { return Prefs.TermGlow; }, delegate(bool v) { Prefs.TermGlow = v; Prefs.Save(); Refresh(); })));

            page.Children.Add(Line(Lang.S("Виньетка", "Vignette"),
                OnOff(delegate { return Prefs.TermVignette; }, delegate(bool v) { Prefs.TermVignette = v; Prefs.Save(); Refresh(); })));

            page.Children.Add(Line(Lang.S("Плотность", "Density"),
                Choice(new[] { Lang.S("Компактно", "Compact"), Lang.S("Обычно", "Normal"), Lang.S("Свободно", "Roomy") },
                    delegate { return Prefs.Density; },
                    delegate(int i) { Prefs.Density = i; Prefs.Save(); })));

            double[] fonts = { 0.9, 1.0, 1.1, 1.2 };
            page.Children.Add(Line(Lang.S("Шрифт", "Font size"),
                Choice(new[] { "90%", "100%", "110%", "120%" },
                    delegate
                    {
                        int best = 0;
                        for (int i = 0; i < fonts.Length; i++)
                            if (Math.Abs(fonts[i] - Prefs.FontScale) < Math.Abs(fonts[best] - Prefs.FontScale)) best = i;
                        return best;
                    },
                    delegate(int i) { Prefs.FontScale = fonts[i]; Prefs.Save(); })));

            // --- сразу
            page.Children.Add(Section(Lang.S("ПРОЗРАЧНОСТЬ И ПОДПИСИ", "OPACITY AND LABELS")));

            page.Children.Add(Line(Lang.S("Прозрачность", "Opacity"),
                Stepper(
                    delegate { return string.Format(Inv, "{0:0}%", Prefs.Opacity * 100); },
                    delegate { Prefs.Opacity = Math.Max(0.4, Math.Round(Prefs.Opacity * 10 - 1) / 10); LookChanged(); },
                    delegate { Prefs.Opacity = Math.Min(1.0, Math.Round(Prefs.Opacity * 10 + 1) / 10); LookChanged(); })));

            page.Children.Add(Line(Lang.S("Бледнеть в простое", "Fade when idle"),
                OnOff(delegate { return Prefs.FadeIdle; },
                      delegate(bool v) { Prefs.FadeIdle = v; LookChanged(); })));

            page.Children.Add(Line(Lang.S("Подписи", "Labels"),
                Choice(new[] { Lang.S("Текст", "Text"), Lang.S("Скрыты", "Hidden") },
                    delegate { return Prefs.HideLabels ? 1 : 0; },
                    delegate(int i) { Prefs.HideLabels = i == 1; LookChanged(); })));

            page.Children.Add(Line(Lang.S("Кнопка «▦» на карточке", "“▦” button on the card"),
                Choice(new[] { Lang.S("Показана", "Shown"), Lang.S("Скрыта", "Hidden") },
                    delegate { return Prefs.ShowDashBtn ? 0 : 1; },
                    delegate(int i) { Prefs.ShowDashBtn = i == 0; Prefs.Save(); _widget.ApplyDashButton(); })));

            // --- цвет по нагрузке
            page.Children.Add(Section(Lang.S("ЦВЕТ ПО НАГРУЗКЕ", "COLOUR BY LOAD")));

            page.Children.Add(Line(Lang.S("Менять цвет числа", "Colour the number"),
                OnOff(delegate { return Prefs.ColorByLoad; },
                      delegate(bool v) { Prefs.ColorByLoad = v; LookChanged(); })));

            page.Children.Add(Line(Lang.S("Жёлтый от", "Amber from"),
                Stepper(
                    delegate { return Prefs.WarnAt + "%"; },
                    delegate { Prefs.WarnAt = Math.Max(30, Prefs.WarnAt - 5); LookChanged(); },
                    delegate { Prefs.WarnAt = Math.Min(Prefs.CritAt - 5, Prefs.WarnAt + 5); LookChanged(); })));

            page.Children.Add(Line(Lang.S("Красный от", "Red from"),
                Stepper(
                    delegate { return Prefs.CritAt + "%"; },
                    delegate { Prefs.CritAt = Math.Max(Prefs.WarnAt + 5, Prefs.CritAt - 5); LookChanged(); },
                    delegate { Prefs.CritAt = Math.Min(99, Prefs.CritAt + 5); LookChanged(); })));
        }

        // -------------------------------------------------- плашка «нужен перезапуск»

        FrameworkElement BuildRestartBar()
        {
            var text = new TextBlock();
            text.Text = Lang.S("Тема, плотность и шрифт применятся после перезапуска",
                               "Theme, density and font apply after a restart");
            text.TextWrapping = TextWrapping.Wrap;
            text.MaxWidth = RestartWrapWidth;
            text.FontFamily = new FontFamily(Theme.FontUi);
            text.FontSize = Theme.Fs(10);
            text.Foreground = Theme.B(Theme.TextHi);
            text.VerticalAlignment = VerticalAlignment.Center;

            Border go = ActionChip(Lang.S("Перезапустить", "Restart"), delegate { _widget.RestartApp(); });
            go.Margin = new Thickness(8, 0, 0, 0);
            go.Background = Theme.B(Theme.SurfaceActive);

            var dock = new DockPanel();
            DockPanel.SetDock(go, Dock.Right);
            dock.Children.Add(go);
            dock.Children.Add(text);

            _restartBar = new Border();
            _restartBar.Margin = new Thickness(0, 12, 0, 0);
            _restartBar.Padding = new Thickness(8, 6, 6, 6);
            _restartBar.CornerRadius = new CornerRadius(Theme.GroupRadius);
            _restartBar.Background = Theme.B(Theme.StrokeSoft);
            _restartBar.BorderBrush = Theme.B(Theme.BtnBusy);
            _restartBar.BorderThickness = new Thickness(1);
            _restartBar.Child = dock;
            _restartBar.Visibility = Visibility.Collapsed;
            return _restartBar;
        }

        // -------------------------------------------- вкладки «Данные» и «Система»

        /// <summary>Где лежат данные и сброс настроек вида.</summary>
        void BuildDataTab(StackPanel page)
        {
            page.Children.Add(Section(Lang.S("ДАННЫЕ", "DATA")));

            page.Children.Add(Line(Lang.S("Имя Wi-Fi в подсказке", "Wi-Fi name in tooltip"),
                OnOff(delegate { return Prefs.ShowSsid; },
                      delegate(bool v) { Prefs.ShowSsid = v; Prefs.Save(); })));
            var ssidNote = new TextBlock();
            ssidNote.Text = Lang.S("Windows считает чтение имени сети обращением к местоположению: при включении раз в 5 минут в трее на секунду появляется значок геолокации («Оболочка сетевых команд»).",
                                   "Windows treats reading the network name as a location request: when on, a location icon flashes in the tray every 5 minutes (“Network Command Shell”).");
            ssidNote.TextWrapping = TextWrapping.Wrap;
            ssidNote.MaxWidth = WrapWidth;
            ssidNote.FontFamily = new FontFamily(Theme.FontUi);
            ssidNote.FontSize = Theme.Fs(10);
            ssidNote.LineHeight = Theme.Fs(14);
            ssidNote.Foreground = Theme.B(Theme.TextMid);
            ssidNote.Margin = new Thickness(0, 4, 0, 0);
            page.Children.Add(ssidNote);

            page.Children.Add(Line(Lang.S("Лимит трафика в месяц", "Monthly traffic limit"),
                Stepper(
                    delegate { return Prefs.TrafficLimitGB > 0 ? Prefs.TrafficLimitGB + Lang.S(" ГБ", " GB") : Lang.S("выкл", "off"); },
                    delegate { Prefs.TrafficLimitGB = Math.Max(0, Prefs.TrafficLimitGB - 10); Prefs.Save(); },
                    delegate { Prefs.TrafficLimitGB = Math.Min(100000, Prefs.TrafficLimitGB + 10); Prefs.Save(); })));

            page.Children.Add(Line(Lang.S("Поиск ошибок в интернете", "Error web search"),
                Choice(new[] { Lang.S("Яндекс", "Yandex"), "Google", "Bing", "DuckDuckGo" },
                    delegate { return Prefs.SearchEngine; },
                    delegate(int i) { Prefs.SearchEngine = i; Prefs.Save(); })));

            page.Children.Add(Line(Lang.S("Папка данных", "Data folder"),
                ActionChip(Lang.S("Открыть", "Open"), delegate
                {
                    try { System.Diagnostics.Process.Start("explorer.exe", "\"" + AppPaths.DataDir + "\""); }
                    catch (Exception ex) { ErrorLog.Write("open data dir", ex); }
                })));

            page.Children.Add(Line(Lang.S("Настройки и правила", "Settings and rules"),
                ChipsPair(ActionChip(Lang.S("Экспорт…", "Export…"), delegate { PackExport(); }),
                          ActionChip(Lang.S("Импорт…", "Import…"), delegate { PackImport(); }))));

            page.Children.Add(Line(Lang.S("Настройки вида", "Look settings"),
                ActionChip(Lang.S("Сбросить", "Reset"), delegate
                {
                    Prefs.Reset();
                    Prefs.Save();
                    _widget.ApplyLook();
                    Refresh();
                })));
        }

        FrameworkElement ChipsPair(UIElement a, UIElement b)
        {
            var row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            row.HorizontalAlignment = HorizontalAlignment.Right;
            row.Children.Add(a);
            row.Children.Add(b);
            return row;
        }

        string PackCaption { get { return Lang.S("Пакет настроек", "Settings pack"); } }

        /// <summary>Выгрузить настройки и правила в один файл *.swpack.</summary>
        void PackExport()
        {
            var dlg = new Microsoft.Win32.SaveFileDialog();
            dlg.Title = Lang.S("Экспорт настроек и правил", "Export settings and rules");
            dlg.Filter = "SysWidget pack (*.swpack)|*.swpack";
            dlg.DefaultExt = ".swpack";
            dlg.FileName = "SysWidget-settings-" + DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".swpack";
            try { dlg.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments); } catch { }
            if (dlg.ShowDialog(_win) != true) return;
            string err = SettingsPack.Export(dlg.FileName);
            if (err.Length > 0)
            {
                DarkDialog.Show(_win, err, PackCaption, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            DarkDialog.Show(_win, Lang.S("Настройки и правила сохранены в файл:\n\n", "Settings and rules were saved to:\n\n") + dlg.FileName,
                PackCaption, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        /// <summary>Прочитать пакет, показать состав, сделать резервную копию текущих файлов и заменить их.</summary>
        void PackImport()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog();
            dlg.Title = Lang.S("Импорт настроек и правил", "Import settings and rules");
            dlg.Filter = "SysWidget pack (*.swpack)|*.swpack|" + Lang.S("Все файлы (*.*)|*.*", "All files (*.*)|*.*");
            if (dlg.ShowDialog(_win) != true) return;
            string err;
            SettingsPackData data = SettingsPack.Read(dlg.FileName, out err);
            if (data == null)
            {
                DarkDialog.Show(_win, err, PackCaption, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var sb = new StringBuilder();
            foreach (PackEntry e in data.Entries)
                sb.AppendLine("• " + e.Name + "  (" + e.Length + Lang.S(" байт", " bytes") + ")");
            string msg = Lang.S("Импортировать пакет настроек", "Import settings pack")
                + (data.Time > DateTime.MinValue ? Lang.S(" от ", " from ") + data.Time.ToString("dd.MM.yyyy HH:mm", CultureInfo.CurrentCulture) : "")
                + "?\n\n" + sb.ToString()
                + Lang.S("\nТекущие файлы будут сохранены в папку pack-backup-… в папке данных, затем заменены файлами из пакета. После импорта виджет нужно перезапустить — настройки читаются при запуске.",
                         "\nCurrent files will be saved to a pack-backup-… folder in the data folder, then replaced by the pack files. The widget must be restarted after import — settings are read at startup.");
            if (DarkDialog.Show(_win, msg, PackCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            string backup;
            err = SettingsPack.Apply(data, out backup);
            if (err.Length > 0)
            {
                DarkDialog.Show(_win, err, PackCaption, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string done = Lang.S("Импортировано файлов: ", "Files imported: ") + data.Entries.Count
                + Lang.S(".\nРезервная копия прежних настроек: ", ".\nBackup of the previous settings: ") + backup;
            if (DarkDialog.Show(_win, done + Lang.S("\n\nПерезапустить виджет сейчас, чтобы применить настройки?", "\n\nRestart the widget now to apply the settings?"),
                PackCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                try { _widget.RestartApp(); } catch (Exception ex) { ErrorLog.Write("restart after pack", ex); }
            }
        }

        void BuildSystemExtras(StackPanel page)
        {
            // сочетание зашито в виджете (Ctrl+Alt+W); null — его уже заняла другая программа
            string hot = _widget.HotkeyText;
            TextBlock t = LimitValue();
            t.Text = hot != null ? hot : Lang.S("занято другой программой", "taken by another program");
            page.Children.Add(Line(Lang.S("Показать / скрыть", "Show / hide"), t));

            BuildAdminModeSection(page);
            BuildAdminSection(page);      // в режиме администратора данные доступны без отдельного подключения — но строку показываем всегда
            BuildUpdateSection(page);
        }

        // ------------------------------------------------ обновление виджета

        bool _updBusy;
        string _updMsg = "";
        AppUpdater.ReleaseInfo _updFound;

        void BuildUpdateSection(StackPanel page)
        {
            page.Children.Add(Section(Lang.S("ОБНОВЛЕНИЕ ВИДЖЕТА", "WIDGET UPDATE")));
            TextBlock ver = LimitValue();
            ver.Text = BuildInfo.Short;
            page.Children.Add(Line(Lang.S("Текущая версия", "Current version"), ver));

            Border check = ActionChip(Lang.S("Проверить обновление", "Check for updates"), delegate { StartUpdateCheck(); });
            Border go = ActionChip(Lang.S("Обновить…", "Update…"), delegate { StartUpdateDialog(); });
            TextBlock status = StatusLine();
            _repaints.Add(delegate
            {
                bool can = _updFound != null && _updFound.Newer && !_updBusy;
                go.Visibility = can ? Visibility.Visible : Visibility.Collapsed;
                status.Text = _updBusy ? Lang.S("Проверяю GitHub…", "Checking GitHub…")
                    : (_updMsg.Length > 0 ? _updMsg : Lang.S("нажмите «Проверить обновление»", "press “Check for updates”"));
                status.Foreground = Theme.B(can ? Theme.Accent : Theme.TextHi);
            });
            page.Children.Add(Line(Lang.S("Версия на GitHub", "Version on GitHub"), ChipsPair(check, go)));
            page.Children.Add(status);

            var note = new TextBlock();
            note.Text = Lang.S(
                "Кнопка проверяет последний релиз на github.com/sokolov-alex-1988/SysWidget. «Обновить…» предлагает папку установки и ярлык на рабочем столе, скачивает архив, затем открывает окно терминала: распаковка и замена файлов идут в нём, после чего новая версия запускается сама. Для папки Program Files понадобится запрос прав администратора. Настройки и данные сохраняются.",
                "The button checks the latest release at github.com/sokolov-alex-1988/SysWidget. “Update…” asks for the install folder and a desktop shortcut, downloads the archive, then opens a terminal window: unpacking and replacing files run there, and the new version starts by itself. For Program Files an administrator prompt is needed. Settings and data stay.");
            note.TextWrapping = TextWrapping.Wrap;
            note.MaxWidth = WrapWidth;
            note.FontFamily = new FontFamily(Theme.FontUi);
            note.FontSize = Theme.Fs(10);
            note.LineHeight = Theme.Fs(14);
            note.Foreground = Theme.B(Theme.TextMid);
            note.Margin = new Thickness(0, 4, 0, 0);
            page.Children.Add(note);
        }

        void StartUpdateCheck()
        {
            if (_updBusy) return;
            _updBusy = true;
            _updMsg = "";
            _updFound = null;
            Refresh();
            Window w = _win;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                AppUpdater.ReleaseInfo info;
                string err = AppUpdater.Check(out info);
                try
                {
                    if (w == null) return;
                    w.Dispatcher.BeginInvoke((Action)delegate
                    {
                        if (_win == null) return;
                        _updBusy = false;
                        if (err.Length > 0) { _updMsg = err; _updFound = null; }
                        else
                        {
                            _updFound = info;
                            if (info.Newer) _updMsg = Lang.S("Доступна новая версия ", "New version available: ") + "v" + info.Version + Lang.S(" (у вас v", " (you have v") + BuildInfo.Version + ").";
                            else _updMsg = Lang.S("У вас последняя версия", "You have the latest version") + " (v" + BuildInfo.Version + Lang.S(", на GitHub v", ", GitHub has v") + info.Version + ").";
                        }
                        Refresh();
                    });
                }
                catch { }
            });
        }

        void StartUpdateDialog()
        {
            if (_updFound == null || !_updFound.Newer || _win == null) return;
            AppUpdater.ReleaseInfo rel = _updFound;
            bool launched = UpdateDialog.Show(_win, rel, AppUpdater.CurrentExeDir());
            if (launched)
            {
                _updBusy = false;
                _updMsg = "";
                try { _widget.CloseForUpdate(); } catch (Exception ex) { ErrorLog.Write("close for update", ex); }
            }
        }

        // ------------------------------------------------ расширенные данные (администратор)

        bool _adminBusy;
        bool _adminModeBusy;
        string _adminModeMsg = "";

        // ------------------------------------------------ режим администратора (постоянный)

        /// <summary>Строка состояния под подписью: мелкий текст с переносом, чтобы длинный статус не выталкивал кнопку за край окна.</summary>
        TextBlock StatusLine()
        {
            var t = new TextBlock();
            t.FontFamily = new FontFamily(Theme.FontUi);
            t.FontSize = Theme.Fs(10.5);
            t.Foreground = Theme.B(Theme.TextHi);
            t.TextWrapping = TextWrapping.Wrap;
            t.MaxWidth = WrapWidth;
            t.Margin = new Thickness(0, 4, 0, 0);
            return t;
        }

        void BuildAdminModeSection(StackPanel page)
        {
            page.Children.Add(Section(Lang.S("ПРАВА АДМИНИСТРАТОРА", "ADMINISTRATOR RIGHTS")));

            TextBlock label;
            Border chip = Toggle(Lang.S("Включить", "Turn on"), out label);
            chip.Margin = new Thickness(0);
            TextBlock status = StatusLine();
            _repaints.Add(delegate
            {
                bool on = Prefs.RunAsAdmin;
                label.Text = on ? Lang.S("Выключить", "Turn off") : Lang.S("Включить", "Turn on");
                status.Text = _adminModeBusy ? Lang.S("жду подтверждения UAC…", "waiting for UAC…")
                            : _adminModeMsg.Length > 0 ? _adminModeMsg
                            : AdminMode.IsElevated ? Lang.S("работает с правами администратора", "running as administrator")
                            : on ? Lang.S("включён, но сейчас без прав", "on, but running without rights")
                            : Lang.S("выключен", "off");
                Paint(chip, label, on);
            });

            chip.MouseLeftButtonUp += delegate
            {
                if (_adminModeBusy) return;
                _adminModeBusy = true;
                _adminModeMsg = "";
                Refresh();
                bool enable = !Prefs.RunAsAdmin;
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    string err = enable ? AdminMode.Enable() : AdminMode.Disable();
                    _win.Dispatcher.BeginInvoke((Action)delegate
                    {
                        _adminModeBusy = false;
                        if (err.Length > 0) { _adminModeMsg = err; Refresh(); return; }
                        Prefs.RunAsAdmin = enable;
                        Prefs.Save();
                        Refresh();
                        // включили без прав или выключили с правами — перезапускаем с нужными правами
                        if (enable != AdminMode.IsElevated) AdminMode.Relaunch(enable);
                    });
                });
            };

            page.Children.Add(Line(Lang.S("Запускать с правами администратора", "Run as administrator"), chip));
            page.Children.Add(status);

            var note = new TextBlock();
            note.Text = Lang.S(
                "Один раз (с запросом UAC) создаётся задача планировщика «SysWidget Elevation». Дальше обычный запуск (ярлык «Пуск», автозапуск) сам запускает программу с правами администратора без запроса. Откроются сведения и управление всеми процессами, службами и данными, недоступными без прав. Программа работает с полными правами: включайте, только если папка с ней недоступна на запись другим программам.",
                "Once (with a UAC prompt) a task “SysWidget Elevation” is created in Task Scheduler. After that a normal start (Start menu, autostart) launches the program as administrator without a prompt. This unlocks details and control of all processes, services and data unavailable without rights. The program runs with full rights: enable only if its folder is not writable by other programs.");
            note.TextWrapping = TextWrapping.Wrap;
            note.MaxWidth = WrapWidth;
            note.FontFamily = new FontFamily(Theme.FontUi);
            note.FontSize = Theme.Fs(10);
            note.LineHeight = Theme.Fs(14);
            note.Foreground = Theme.B(Theme.TextMid);
            note.Margin = new Thickness(0, 4, 0, 0);
            page.Children.Add(note);
        }

        void BuildAdminSection(StackPanel page)
        {
            TextBlock label;
            Border chip = Toggle(Lang.S("Подключить", "Connect"), out label);
            chip.Margin = new Thickness(0);
            if (AdminMode.IsElevated) chip.Visibility = Visibility.Collapsed;      // с правами подключение не нужно — только строка состояния

            TextBlock status = StatusLine();
            _repaints.Add(delegate
            {
                if (AdminMode.IsElevated)
                {
                    label.Text = "—";
                    status.Text = Lang.S("не нужно: программа уже с правами администратора", "not needed: already running as administrator");
                    Paint(chip, label, true);
                    return;
                }
                label.Text = AdminHelper.Connected ? Lang.S("Отключить", "Disconnect") : Lang.S("Подключить", "Connect");
                status.Text = AdminHelper.Connected ? Lang.S("подключено", "connected")
                            : _adminBusy ? Lang.S("жду подтверждения UAC…", "waiting for UAC…")
                            : AdminHelper.LastError.Length > 0 ? AdminHelper.LastError : Lang.S("выключено", "off");
                Paint(chip, label, AdminHelper.Connected);
            });

            chip.MouseLeftButtonUp += delegate
            {
                if (AdminMode.IsElevated) return;
                if (AdminHelper.Connected) { AdminHelper.Stop(); Refresh(); return; }
                if (_adminBusy) return;
                _adminBusy = true;
                Refresh();
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    AdminHelper.Launch();
                    _win.Dispatcher.BeginInvoke((Action)delegate { _adminBusy = false; Refresh(); });
                });
            };

            page.Children.Add(Line(Lang.S("Температура и износ диска", "Drive temperature and wear"), chip));
            page.Children.Add(status);

            var note = new TextBlock();
            note.Text = AdminMode.IsElevated
                ? Lang.S("Программа уже работает с правами администратора — температура и износ диска доступны без отдельного подключения.",
                         "The program already runs as administrator — drive temperature and wear are available without a separate connection.")
                : Lang.S(
                "Windows отдаёт эти данные только администратору. По кнопке этот же файл запускается ещё раз с правами администратора (запрос UAC) и только отвечает на запросы виджета; закрывается вместе с ним. Включайте, если папка с программой недоступна на запись другим программам.",
                "Windows gives this data to administrators only. The button launches this same file once more with administrator rights (UAC prompt); it only answers the widget's requests and closes with it. Enable only if the program folder is not writable by other programs.");
            note.TextWrapping = TextWrapping.Wrap;
            note.MaxWidth = WrapWidth;
            note.FontFamily = new FontFamily(Theme.FontUi);
            note.FontSize = Theme.Fs(10);
            note.LineHeight = Theme.Fs(14);
            note.Foreground = Theme.B(Theme.TextMid);
            note.Margin = new Thickness(0, 4, 0, 0);
            // с правами администратора статус строки уже говорит «не нужно: программа уже с правами»,
            // длинное пояснение под ним — дубль той же мысли
            if (AdminMode.IsElevated) note.Visibility = Visibility.Collapsed;
            page.Children.Add(note);
        }

        /// <summary>Перерисовать всё, что собрано кирпичиками, и плашку перезапуска.</summary>
        void RunRepaints()
        {
            PaintTabs();
            for (int i = 0; i < _repaints.Count; i++)
            {
                try { _repaints[i](); }
                catch (Exception ex) { ErrorLog.Write("settings repaint", ex); }
            }
            if (_restartBar != null)
                _restartBar.Visibility = Prefs.NeedsRestart ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
