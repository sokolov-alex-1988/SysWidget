// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;

namespace SysWidget
{
    /// <summary>
    /// Вкладка «Диагностика»: события Windows (ошибки и предупреждения, сгруппированные), сбои и синие экраны, падающие программы,
    /// что тормозит запуск Windows. Данные читаются из журналов событий (<see cref="PcDiag"/>) в фоновом потоке по открытию вкладки
    /// и по кнопке «Обновить».
    /// </summary>
    public sealed partial class Dashboard
    {
        FrameworkElement _dxHost;
        TableHost _dxTh;
        TableGrid _dx;
        TextBlock _dxStatus, _dxHint, _dxEmpty, _dxDetL, _dxDetR;
        TextBox _dxFilter;
        readonly List<Border> _dxModeChips = new List<Border>();
        WrapPanel _dxModesRow;          // ряд режимов текущего подраздела; скрыт, если режим один
        readonly List<UIElement> _dxLogOnly = new List<UIElement>();
        readonly List<UIElement> _dxWebOnly = new List<UIElement>();      // «Найти в интернете»: журналы ошибок и сбоев
        // Подразделы вкладки «Диагностика»: какие режимы входят в каждый. Разделы и их порядок — в DashboardTabs.cs.
        static readonly int[] DxSubLogs = { 0, 1, 2, 3 };          // Журналы
        static readonly int[] DxSubChecks = { 17, 4, 5 };          // Проверки: «Помощник» (сюда вошло прежнее «Состояние ПК»), паспорт, безопасность
        static readonly int[] DxSubDisks = { 9, 10, 13 };          // Диски
        static readonly int[] DxSubUpdates = { 12 };               // Обновления
        static readonly int[] DxSubPrograms = { 14 };              // Программы
        static readonly int[] DxSubDevices = { 11 };               // Устройства
        static readonly int[] DxSubTools = { 6, 15 };              // Инструменты
        static readonly int[] DxSubFixes = { 7 };                  // Исправления (раздел группы «Действия»)
        static readonly int[][] DxSubtabs = { DxSubLogs, DxSubChecks, DxSubDisks, DxSubUpdates, DxSubPrograms, DxSubDevices, DxSubTools, DxSubFixes };

        static int DxSubtabOf(int mode)
        {
            for (int i = 0; i < DxSubtabs.Length; i++) if (Array.IndexOf(DxSubtabs[i], mode) >= 0) return i;
            return 0;
        }

        /// <summary>Режимы вкладки «Диагностика»: один режим — один экран.</summary>
        static class DxMode
        {
            public const int Events = 0;        // ошибки и предупреждения журналов Windows
            public const int Crashes = 1;       // синие экраны и сбои
            public const int FailingApps = 2;   // падающие программы
            public const int SlowBoot = 3;      // медленный запуск
            public const int Passport = 4;      // паспорт ПК
            public const int Security = 5;      // проверка безопасности
            public const int FileLock = 6;      // почему файл занят
            public const int Fixes = 7;         // исправления
            public const int DiskHealth = 9;    // здоровье дисков
            public const int DiskUsage = 10;    // занято на диске и дубликаты
            public const int Usb = 11;          // USB и устройства
            public const int Updates = 12;      // обновления
            public const int Cleanup = 13;      // очистка диска
            public const int Programs = 14;     // установленные программы
            public const int Box = 15;          // чёрный ящик
            public const int Health = 16;       // состояние ПК
            public const int Assistant = 17;    // помощник: сводный отчёт «что сделать»

            /// <summary>Журналы Windows: ошибки, сбои, падающие программы, медленный запуск.</summary>
            public static bool IsLog(int m) { return m >= Events && m <= SlowBoot; }
            /// <summary>Информационные экраны: паспорт ПК и проверка безопасности.</summary>
            public static bool IsInfo(int m) { return m == Passport || m == Security; }
            /// <summary>Экраны со своими таблицами (от дисков до чек-листа).</summary>
            public static bool IsList(int m) { return m >= DiskHealth; }
        }

        static string DxModeName(int mode)
        {
            switch (mode)
            {
                case DxMode.Events: return Lang.S("Ошибки и предупреждения", "Errors and warnings");
                case DxMode.Crashes: return Lang.S("Синие экраны и сбои", "Blue screens and crashes");
                case DxMode.FailingApps: return Lang.S("Падающие программы", "Failing programs");
                case DxMode.SlowBoot: return Lang.S("Медленный запуск", "Slow startup");
                case DxMode.Passport: return Lang.S("Паспорт ПК", "PC passport");
                case DxMode.Security: return Lang.S("Проверка безопасности", "Security check");
                case DxMode.FileLock: return Lang.S("Почему файл занят", "Why a file is busy");
                case DxMode.Fixes: return Lang.S("Быстрые исправления", "Quick fixes");
                case DxMode.DiskHealth: return Lang.S("Здоровье дисков", "Disk health");
                case DxMode.DiskUsage: return Lang.S("Занято на диске", "Disk usage");
                case DxMode.Usb: return Lang.S("USB и устройства", "USB and devices");
                case DxMode.Updates: return Lang.S("Обновления", "Updates");
                case DxMode.Cleanup: return Lang.S("Очистка диска", "Disk cleanup");
                case DxMode.Programs: return Lang.S("Установленные программы", "Installed programs");
                case DxMode.Box: return Lang.S("Чёрный ящик", "Black box");
                case DxMode.Health: return Lang.S("Состояние ПК", "PC health");
                case DxMode.Assistant: return Lang.S("Помощник", "Assistant");
                default: return "";
            }
        }
        readonly List<TextBlock> _dxModeTexts = new List<TextBlock>();
        readonly List<Border> _dxPerChips = new List<Border>();
        readonly List<TextBlock> _dxPerTexts = new List<TextBlock>();
        readonly List<Border> _dxLvlChips = new List<Border>();
        readonly List<TextBlock> _dxLvlTexts = new List<TextBlock>();
        Action _dxPerRefresh, _dxLvlRefresh;
        TextBlock _dxDesc;
        Border _dxRefreshBtn;          // общая кнопка «Обновить»; в «Занято на диске» скрыта — там своя «Сканировать диск»; в «Обновлениях» — кнопка действия
        TextBlock _dxRefreshBtnText;   // её надпись: в «Обновлениях» «Обновить»/«Update», в остальных — «Обновить»/«Refresh»
        Border _dxCopyBtn;             // «Копировать»; в «Обновлениях» скрыта — там только «Обновить» и «Центр обновления»
        static readonly string[] DxDescRu =
        {
            "Что Windows записала в журналах System и Application: ошибки и предупреждения, одинаковые схлопнуты и посчитаны. Откройте, когда компьютер ведёт себя странно, и нужно понять почему.",
            "Синие экраны с кодом и советом, внезапные перезагрузки, сбои и зависания программ, мини-дампы. Откройте после синего экрана или самопроизвольной перезагрузки.",
            "Какие программы падали или зависали и сколько раз. Откройте, если одна и та же программа вылетает.",
            "Что замедляет включение Windows: программы, драйверы и службы. Откройте, если компьютер долго загружается .",
            "Всё о компьютере в одном месте: модель, процессор, память, диски, сеть.",
            "Светофор по 17 проверкам: брандмауэр, антивирус, обновления, шифрование, прокси, hosts и другое, с советом, что сделать. Программа ничего не меняет.",
            "Выберите файл или папку: покажем, какая программа держит их открытыми. Откройте, когда файл не удаляется или не переименовывается.",
            "Готовые действия с подтверждением: сброс сети, DNS и Центра обновления, проверка системных файлов и диска, перезапуск Проводника, звука, Bluetooth и поиска. Откройте, когда что-то перестало работать.",
            "Сравнение с вашим снимком: какие программы, службы, задачи и автозапуск добавились, пропали или изменились. Сначала нажмите «Сделать снимок».",
            "Состояние физических дисков, свободное место с прогнозом, ошибки диска и точки восстановления. Откройте, чтобы заранее заметить умирающий диск.",
            "Самые большие папки и файлы системного диска. Откройте, когда не хватает места: нажмите «Сканировать диск».",
            "Что подключено сейчас, устройства с ошибками и история USB-накопителей. Откройте, если устройство не определяется или нужно узнать, что подключали.",
            "Что устарело на компьютере: обновления Windows, необязательные драйверы и программы (через winget). Отметьте галочками в столбце «Обновить», что обновлять, и нажмите «Обновить»: обновления Windows и драйверы скачаются и установятся тихо (после может понадобиться перезагрузка), программы обновятся в видимом окне winget. «Центр обновления» откроет Windows Update. Без нажатия «Обновить» ничего не меняется.",
            "Безопасная очистка мусора: временные файлы, отчёты об ошибках, кэши значков, эскизов и браузеров; корзина — отдельная галочка (по умолчанию выключена). Сначала считается, сколько можно освободить; удаляется только по кнопке «Очистить» и после подтверждения. «Загрузки», пароли и закладки не затрагиваются; история и куки браузеров — отдельная галочка (по умолчанию выключена), удаляются безвозвратно и только у закрытых браузеров.",
            "Список установленных программ: версия, издатель, размер, дата установки. Кнопка «Удалить…» запускает штатный деинсталлятор, затем находит остатки (папки данных и кэшей, реестр, ярлыки, службы, задачи, брандмауэр) — удаление только после подтверждения в чек-листе. Для нескольких программ: отметьте их галочками в столбце «Удалить» и нажмите «Удалить отмеченные» — деинсталляторы запустятся по очереди, остатки всех удалённых соберутся в один общий чек-лист.",
            "Сводка «всё ли в порядке»: обновления, свободное место, состояние дисков, автозагрузка, ошибки системы за сутки, время работы, утечки памяти, ожидает перезагрузки, защита (брандмауэр и антивирус), температура процессора и батарея. Двойной щелчок по строке открывает раздел, который отвечает за проверку.",
            "Помощник проверяет компьютер и составляет список: что сделать обязательно, что желательно и что уже в порядке — обновления Windows и программ, необязательные драйверы, устройства с ошибкой, сторонние драйверы и видеодрайвер, защита, диски, память, температура. Строки отсортированы по важности; двойной щелчок открывает нужный раздел. Всё локально, без интернета. Точные версии обновлений уточняет кнопка «Проверить версии в интернете…» — перед запросом она предупредит, куда и что будет отправлено. Кнопка «Обновить выбранное» (или двойной щелчок) выполняет действие строки: установить обновления Windows, драйверы из Центра обновления, обновить программы через winget — только после подтверждения; после установки отчёт обновляется сам."
        };
        static readonly string[] DxDescEn =
        {
            "What Windows logged in the System and Application logs: errors and warnings, duplicates merged and counted. Open it when the PC acts strangely and you need to know why.",
            "Blue screens with a code and advice, unexpected restarts, program crashes and hangs, mini dumps. Open it after a blue screen or an unexpected restart.",
            "Which programs crashed or hung and how many times. Open it when the same program keeps closing.",
            "What slows Windows start-up: programs, drivers and services. Open it when the PC takes long to boot.",
            "Everything about the PC in one place: model, processor, memory, disks, network.",
            "A traffic light over 17 checks: firewall, antivirus, updates, encryption, proxy, hosts and more, with advice. The program changes nothing.",
            "Choose a file or folder: we show which program keeps it open. Open it when a file cannot be deleted or renamed.",
            "Ready actions with confirmation: network, DNS and Windows Update reset, system file and disk checks, restart of Explorer, audio, Bluetooth and search. Open it when something stops working.",
            "Comparison with your snapshot: which programs, services, tasks and startup entries were added, removed or changed. Press “Take snapshot” first.",
            "Physical disk health, free space with a forecast, disk errors and restore points. Open it to spot a dying disk in advance.",
            "The biggest folders and files of the system drive. Open it when space runs out: press “Scan drive”.",
            "What is connected now, devices with errors and the history of USB drives. Open it when a device is not recognised or to see what was connected.",
            "What is out of date on the PC: Windows updates, optional drivers and apps (via winget). Tick what to update in the “Update” column and press “Update”: Windows updates and drivers are downloaded and installed quietly (a restart may be needed afterwards), apps are updated in a visible winget window. “Windows Update” opens Windows Update. Nothing changes until you press “Update”.",
            "Safe junk cleanup: temp files, error reports, icon, thumbnail and browser caches; the Recycle Bin is a separate tick (off by default). It first counts what can be freed; files are deleted only by the “Clean” button after confirmation. Downloads, passwords and bookmarks are untouched; browser history and cookies are a separate tick (off by default), deleted permanently and only for closed browsers.",
            "Installed programs: version, publisher, size, install date. The “Uninstall…” button starts the program's own uninstaller, then finds leftovers (data and cache folders, registry, shortcuts, services, tasks, firewall) — deletion only after you confirm the checklist. For several programs: tick them in the “Uninstall” column and press “Uninstall selected” — uninstallers run one after another, leftovers of all removed programs go into one combined checklist.",
            "The “is everything OK” summary: updates, free space, disk health, startup items, system errors in 24 h, uptime, memory leaks, restart pending, protection (firewall and antivirus), CPU temperature and battery. Double-click a row to open the section that owns the check.",
            "The Assistant checks the PC and builds a to-do list: what to do now, what is recommended and what is already fine — Windows and app updates, optional drivers, devices with errors, third-party and video drivers, protection, disks, memory, temperature. Rows are sorted by priority; double-click opens the matching section. Everything is local, no internet. Exact update versions are refined by “Check versions online…” — it warns first what is sent and where. “Update selected” (or a double-click) runs the row action: install Windows updates, drivers from Windows Update, update apps via winget — only after confirmation; the report refreshes itself afterwards."
        };
        readonly List<UIElement> _dxEventsOnly = new List<UIElement>();
        readonly List<UIElement> _dxPeriodOnly = new List<UIElement>();
        readonly List<UIElement> _dxLockOnly = new List<UIElement>();
        readonly List<UIElement> _dxFixOnly = new List<UIElement>();
        readonly List<Border> _dxFixCatChips = new List<Border>();
        readonly List<TextBlock> _dxFixCatTexts = new List<TextBlock>();
        string _dxFixCat = "";
        List<PcRow> _dxPass, _dxSec, _dxLock, _dxFix;
        string _dxLockPath = "", _dxLockErr = "";
        int _dxLockFiles;
        bool _dxLockBusy;
        bool _dxInfoBusy;
        PcData _dxData;
        bool _dxBusy;
        int _dxMode, _dxPeriod = 1, _dxLevel, _dxShownMode = -1, _dxLoadedPeriod = -1;
        string _dxShownFixCat;         // категория «Исправлений», для которой уже заданы столбцы (у каждой категории свои ширины)
        string _dxText = "";
        static readonly int[] DxHours = { 24, 168, 720 };

        FrameworkElement BuildDxView()
        {
            _dxModeChips.Clear(); _dxModeTexts.Clear();
            _dxLogOnly.Clear();
            _dxWebOnly.Clear();
            _dxPerChips.Clear(); _dxPerTexts.Clear();
            _dxLvlChips.Clear(); _dxLvlTexts.Clear();
            _dxEventsOnly.Clear();
            _dxPeriodOnly.Clear();
            _dxLockOnly.Clear();
            _dxFixOnly.Clear();
            _dxFixCatChips.Clear(); _dxFixCatTexts.Clear();
            _dxFixCat = "";
            _dxSpaceOnly.Clear();
            _dxDupOnly.Clear();
            _dxUpdOnly.Clear();
            _dxCleanOnly.Clear();
            _dxProgOnly.Clear();
            _dxCleanBusy = false;
            _dxCleanRunning = false;
            _dxHealthRefreshing = false;
            if (_dxHealthRefTimer != null) { _dxHealthRefTimer.Stop(); _dxHealthRefTimer = null; }
            _dxAsstOnly.Clear();
            _asst = null; _asstBusy = false; _asstWait = false; _asstOnline = false;
            if (_asstTimer != null) { _asstTimer.Stop(); _asstTimer = null; }
            var host = new Grid();
            host.Visibility = Visibility.Collapsed;
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Подраздел выбирается в общем ряду разделов (DashboardTabs.cs); здесь — режимы выбранного подраздела,
            // описание режима и его параметры с кнопками.
            var bar = new StackPanel();
            bar.Margin = new Thickness(14, 8, 14, 2);
            var rowModes = new WrapPanel();
            var rowTools = new WrapPanel();
            _dxModesRow = rowModes;
            _dxDesc = Small(10.5, cMid);
            _dxDesc.TextWrapping = TextWrapping.Wrap;
            _dxDesc.Margin = new Thickness(2, 0, 0, 6);
            bar.Children.Add(rowModes); bar.Children.Add(_dxDesc);
            // «Исправления»: отдельные кнопки категорий (Сеть, Интернет, Диски и т. д.)
            if (_dxFix == null) _dxFix = PcFixes.List();
            var rowFixCats = new WrapPanel();
            rowFixCats.Margin = new Thickness(0, 0, 0, 2);
            AddFixCat(rowFixCats, Lang.S("Все", "All"), "", _dxFix.Count);
            foreach (string cat in PcFixes.Groups())
            {
                int n = 0;
                foreach (PcRow r in _dxFix) if (r.Kind == cat) n++;
                if (n > 0) AddFixCat(rowFixCats, cat, cat, n);
            }
            _dxFixOnly.Add(rowFixCats);
            bar.Children.Add(rowFixCats); bar.Children.Add(rowTools);

            foreach (int[] sub in DxSubtabs)
                foreach (int mi in sub)
                {
                    int m = mi; TextBlock mt;
                    Border chip = Chip(DxModeName(mi), delegate { DxSetMode(m); }, out mt);
                    chip.Margin = new Thickness(0, 0, 6, 4);
                    chip.Tag = mi;                       // _dxModeChips хранится в порядке показа: номер режима — в Tag
                    _dxModeChips.Add(chip); _dxModeTexts.Add(mt);
                    rowModes.Children.Add(chip);
                }

            string[] pers = { Lang.S("24 часа", "24 hours"), Lang.S("7 дней", "7 days"), Lang.S("30 дней", "30 days") };
            Border perDrop = DropPill(Lang.S("Период", "Period"), pers, delegate { return _dxPeriod; }, delegate(int i) { DxSetPeriod(i); }, out _dxPerRefresh);
            rowTools.Children.Add(perDrop);
            _dxPeriodOnly.Add(perDrop);

            string[] lvls = { Lang.S("Все", "All"), Lang.S("Ошибки", "Errors"), Lang.S("Предупреждения", "Warnings") };
            Border lvlDrop = DropPill(Lang.S("Уровень", "Level"), lvls, delegate { return _dxLevel; }, delegate(int i) { _dxLevel = i; DxMark(); if (_dx != null) _dx.Refilter(); DxStatus(); }, out _dxLvlRefresh);
            rowTools.Children.Add(lvlDrop);
            _dxEventsOnly.Add(lvlDrop);

            TextBlock fl = Small(10.5, cMid);
            fl.Text = Lang.S("Фильтр:", "Filter:");
            fl.VerticalAlignment = VerticalAlignment.Center;
            fl.Margin = new Thickness(10, 0, 6, 4);
            rowTools.Children.Add(fl);
            _dxFilter = MakeFilter(Lang.S("Источник, код, программа или текст сообщения", "Source, code, program or message text"));
            _dxFilter.TextChanged += delegate { if (_dx != null) { _dxText = _dxFilter.Text.Trim(); _dx.Refilter(); DxStatus(); } };
            rowTools.Children.Add(_dxFilter);

            TextBlock t;
            Border lb;
            _dxRefreshBtn = PillBtn(Lang.S("Обновить", "Refresh"), delegate { DxRefreshAll(); }, out _dxRefreshBtnText);
            rowTools.Children.Add(_dxRefreshBtn);
            _dxCopyBtn = PillBtn(Lang.S("Копировать", "Copy"), delegate { DxCopy(); }, out t);
            rowTools.Children.Add(_dxCopyBtn);
            lb = PillBtn(Lang.S("Найти в интернете", "Search the web"), delegate { DxWebSearch(); }, out t);
            lb.ToolTip = Theme.Tip(Lang.S("Откроет браузер с поиском по выбранной ошибке или программе. В запрос идут только источник, код, название и начало сообщения; пути и имя пользователя вычищаются.",
                "Opens the browser with a search for the selected error or program. Only the source, code, name and the start of the message are sent; paths and the user name are stripped."));
            rowTools.Children.Add(lb); _dxWebOnly.Add(lb);
            lb = PillBtn(Lang.S("Выбрать файл…", "Choose file…"), delegate { DxLockPick(false); }, out t);
            rowTools.Children.Add(lb); _dxLockOnly.Add(lb);
            lb = PillBtn(Lang.S("Выбрать папку…", "Choose folder…"), delegate { DxLockPick(true); }, out t);
            rowTools.Children.Add(lb); _dxLockOnly.Add(lb);
            lb = PillBtn(Lang.S("Завершить процесс", "End process"), delegate { DxLockKill(); }, out t);
            rowTools.Children.Add(lb); _dxLockOnly.Add(lb);
            lb = PillBtn(Lang.S("Выполнить…", "Run…"), delegate { DxFixRun(); }, out t);
            rowTools.Children.Add(lb); _dxFixOnly.Add(lb);
            lb = PillBtn(Lang.S("Центр обновления", "Windows Update"), delegate { Updates.OpenWindowsUpdate(); }, out t);
            rowTools.Children.Add(lb); _dxUpdOnly.Add(lb);
            lb = PillBtn(Lang.S("Очистить", "Clean"), delegate { DxCleanRun(); }, out t);
            rowTools.Children.Add(lb); _dxCleanOnly.Add(lb);
            lb = PillBtn(Lang.S("Глубокая очистка…", "Deep cleanup…"), delegate { DxDeepRun(); }, out t);
            rowTools.Children.Add(lb); _dxCleanOnly.Add(lb);
            lb = PillBtn(Lang.S("Шредер…", "Shredder…"), delegate { ShredDialog.Show(_win); }, out t);
            lb.ToolTip = Theme.Tip(Lang.S("Безвозвратно удалить выбранные файлы: перезапись случайными данными, переименование и удаление. Восстановить нельзя; на SSD гарантий нет.",
                "Permanently shred selected files: overwrite with random data, rename and delete. No recovery; no guarantee on SSDs."));
            rowTools.Children.Add(lb); _dxCleanOnly.Add(lb);
            lb = PillBtn(Lang.S("Записать 60 с", "Record 60 s"), delegate { DxBoxToggle(); }, out _dxBoxBtnText);
            rowTools.Children.Add(lb); _dxBoxOnly.Add(lb);
            lb = PillBtn(Lang.S("Снять за минуту (Ctrl+Alt+B)", "Capture last minute (Ctrl+Alt+B)"), delegate { DxBoxCapture(); }, out t);
            rowTools.Children.Add(lb); _dxBoxOnly.Add(lb);
            lb = PillBtn(Lang.S("Открыть отчёт", "Open report"), delegate { DxBoxOpenFile(); }, out t);
            rowTools.Children.Add(lb); _dxBoxOnly.Add(lb);
            lb = PillBtn(Lang.S("Удалить…", "Uninstall…"), delegate { DxProgUninstall(); }, out t);
            rowTools.Children.Add(lb); _dxProgOnly.Add(lb);
            lb = PillBtn(Lang.S("Удалить отмеченные", "Uninstall selected"), delegate { DxProgUninstallSelected(); }, out t);
            lb.ToolTip = Theme.Tip(Lang.S("Удаляет несколько программ: отметьте их галочками в столбце «Удалить». Деинсталляторы запускаются по очереди, остатки всех удалённых собираются в один чек-лист.",
                "Removes several programs: tick them in the “Uninstall” column. Uninstallers run one after another, leftovers of all removed programs go into one checklist."));
            rowTools.Children.Add(lb); _dxProgOnly.Add(lb);
            lb = PillBtn(Lang.S("Обновить выбранное", "Update selected"), delegate { AsstRunSelected(); }, out _dxAsstBtnText);
            lb.ToolTip = Theme.Tip(Lang.S("Выполняет действие выбранной строки: установить обновления Windows, драйверы из Центра обновления, обновить программы через winget или запустить поиск драйверов; для остальных строк — открывает раздел. Двойной щелчок по строке — то же самое.",
                "Runs the action of the selected row: install Windows updates, drivers from Windows Update, update apps via winget or run the driver search; for other rows it opens the section. Double-clicking the row does the same."));
            rowTools.Children.Add(lb); _dxAsstOnly.Add(lb);
            lb = PillBtn(Lang.S("Проверить версии в интернете…", "Check versions online…"), delegate { AsstOnlineClick(); }, out t);
            lb.ToolTip = Theme.Tip(Lang.S("Запускает проверку обновлений Windows, необязательных драйверов и программ через winget. Перед запросом предупредит, какие сайты опрашиваются и какие данные передаются (если предупреждение не отключено в настройках).",
                "Runs a check of Windows updates, optional drivers and apps via winget. Before sending it warns which sites are queried and what data is sent (unless the warning is disabled in Settings)."));
            rowTools.Children.Add(lb); _dxAsstOnly.Add(lb);
            lb = PillBtn(Lang.S("Открыть папку", "Open folder"), delegate { DxProgFolder(); }, out t);
            rowTools.Children.Add(lb); _dxProgOnly.Add(lb);
            lb = PillBtn(Lang.S("Удалить отмеченное", "Delete selected"), delegate { DxLeftRun(); }, out t);
            rowTools.Children.Add(lb); _dxLeftOnly.Add(lb);
            lb = PillBtn(Lang.S("Оставить", "Keep"), delegate { DxLeftLeave(); }, out t);
            rowTools.Children.Add(lb); _dxLeftOnly.Add(lb);
            lb = PillBtn(Lang.S("Сканировать диск", "Scan drive"), delegate { DxSpaceScan(); }, out t);
            rowTools.Children.Add(lb); _dxSpaceOnly.Add(lb);
            lb = PillBtn(Lang.S("Показать в проводнике", "Show in Explorer"), delegate { DxSpaceShow(); }, out t);
            rowTools.Children.Add(lb); _dxSpaceOnly.Add(lb);
            lb = PillBtn(Lang.S("Найти дубликаты", "Find duplicates"), delegate { DxDupToggle(); }, out _dxDupBtnText);
            rowTools.Children.Add(lb); _dxSpaceOnly.Add(lb);
            lb = PillBtn(Lang.S("В корзину", "To Recycle Bin"), delegate { DxDupRecycle(); }, out t);
            rowTools.Children.Add(lb); _dxDupOnly.Add(lb);
            lb = PillBtn(Lang.S("Просмотр событий", "Event Viewer"), delegate { ChromeOpen("eventvwr.msc"); }, out t);
            rowTools.Children.Add(lb); _dxLogOnly.Add(lb);
            lb = PillBtn(Lang.S("Папка дампов", "Dump folder"), delegate { DxOpenDumps(); }, out t);
            rowTools.Children.Add(lb); _dxLogOnly.Add(lb);
            Grid.SetRow(bar, 0);
            host.Children.Add(bar);

            _dxTh = new TableHost();
            _dx = _dxTh.Table;
            _dxTh.Margin = new Thickness(14, 2, 10, 0);
            _dx.Include = DxInclude;
            _dx.SelectionChanged += delegate { DxDetails(); };
            _dx.CheckToggled += delegate(object o) { DxCleanCheck(o); };
            _dx.RowActivated += delegate(object o) { if (_dxMode == DxMode.Fixes) DxFixRun(); else if (_dxMode == DxMode.Updates) DxUpdRowActivate(); else if (_dxMode == DxMode.Cleanup) DxCleanToggle(); else if (_dxMode == DxMode.Programs && _dxProgStage == 3) DxLeftToggle(); else if (_dxMode == DxMode.Programs && _dxProgStage == 0) DxProgToggle(); else if (_dxMode == DxMode.Health) DxHealthOpen(o); else if (_dxMode == DxMode.Assistant) AsstRunSelected(); };
            _dxEmpty = Small(11, cMid);
            _dxEmpty.HorizontalAlignment = HorizontalAlignment.Center;
            _dxEmpty.VerticalAlignment = VerticalAlignment.Top;
            _dxEmpty.Margin = new Thickness(0, 70, 0, 0);
            _dxEmpty.TextAlignment = TextAlignment.Center;
            _dxEmpty.TextWrapping = TextWrapping.Wrap;
            _dxEmpty.MaxWidth = 560;
            _dxEmpty.IsHitTestVisible = false;
            _dxEmpty.Visibility = Visibility.Collapsed;
            var area = new Grid();
            area.Children.Add(_dxTh);
            area.Children.Add(_dxEmpty);
            Grid.SetRow(area, 1);
            host.Children.Add(area);

            host.Children.Add(MakeDetails(2, out _dxDetL, out _dxDetR));
            host.Children.Add(MakeStatusRow(3, out _dxStatus, out _dxHint));
            DxMark();
            _dxShownMode = -1;
            _dxShownFixCat = null;
            _dxHost = host;
            return host;
        }

        /// <summary>Кнопка категории исправлений: «Все (33)», «Сеть (6)» и т. д.</summary>
        void AddFixCat(WrapPanel row, string label, string cat, int count)
        {
            TextBlock t;
            Border chip = Chip(label + " (" + count.ToString(CultureInfo.InvariantCulture) + ")", delegate { DxSetFixCat(cat); }, out t);
            chip.Margin = new Thickness(0, 0, 6, 4);
            chip.Tag = cat;
            _dxFixCatChips.Add(chip); _dxFixCatTexts.Add(t);
            row.Children.Add(chip);
        }

        void DxSetFixCat(string cat)
        {
            if (_dxFixCat == cat) return;
            _dxFixCat = cat;
            DxMark();
            DxFill();
        }

        void DxMark()
        {
            int sub = DxSubtabOf(_dxMode);
            // Нумерация описаний историческая: слот 15 — «Состояние ПК» (режим 16); «Чёрный ящик» (15) описан отдельно.
            int desc = _dxMode == DxMode.Health ? 15 : _dxMode == DxMode.Assistant ? 16 : _dxMode;
            if (_dxDesc != null && _dxMode == DxMode.Box) { _dxDesc.Text = Lang.S(DxBoxDescRu, DxBoxDescEn); _dxDesc.Foreground = Theme.B(cMid); }
            else if (_dxDesc != null && desc >= 0 && desc < DxDescRu.Length) { _dxDesc.Text = Lang.S(DxDescRu[desc], DxDescEn[desc]); _dxDesc.Foreground = Theme.B(cMid); }
            int shown = 0;
            for (int i = 0; i < _dxModeChips.Count; i++)
            {
                int mode = (int)_dxModeChips[i].Tag;
                Mark(_dxModeChips[i], _dxModeTexts[i], mode == _dxMode);
                bool vis = DxSubtabOf(mode) == sub;
                _dxModeChips[i].Visibility = vis ? Visibility.Visible : Visibility.Collapsed;
                if (vis) shown++;
            }
            if (_dxModesRow != null) _dxModesRow.Visibility = shown > 1 ? Visibility.Visible : Visibility.Collapsed;
            foreach (UIElement e in _dxLogOnly) e.Visibility = DxMode.IsLog(_dxMode) ? Visibility.Visible : Visibility.Collapsed;
            foreach (UIElement e in _dxWebOnly) e.Visibility = ((DxMode.IsLog(_dxMode) && _dxMode <= DxMode.FailingApps) || (_dxMode == DxMode.Programs && _dxProgStage == 0)) ? Visibility.Visible : Visibility.Collapsed;
            if (_dxPerRefresh != null) _dxPerRefresh();
            if (_dxLvlRefresh != null) _dxLvlRefresh();
            foreach (UIElement e in _dxEventsOnly) e.Visibility = _dxMode == DxMode.Events ? Visibility.Visible : Visibility.Collapsed;
            foreach (UIElement e in _dxSpaceOnly) e.Visibility = _dxMode == DxMode.DiskUsage ? Visibility.Visible : Visibility.Collapsed;
            foreach (UIElement e in _dxDupOnly) e.Visibility = _dxMode == DxMode.DiskUsage && _dxDupView ? Visibility.Visible : Visibility.Collapsed;
            foreach (UIElement e in _dxLockOnly) e.Visibility = _dxMode == DxMode.FileLock ? Visibility.Visible : Visibility.Collapsed;
            foreach (UIElement e in _dxFixOnly) e.Visibility = _dxMode == DxMode.Fixes ? Visibility.Visible : Visibility.Collapsed;
            for (int i = 0; i < _dxFixCatChips.Count; i++)
                Mark(_dxFixCatChips[i], _dxFixCatTexts[i], string.Equals((string)_dxFixCatChips[i].Tag, _dxFixCat, StringComparison.Ordinal));
            foreach (UIElement e in _dxUpdOnly) e.Visibility = _dxMode == DxMode.Updates ? Visibility.Visible : Visibility.Collapsed;
            foreach (UIElement e in _dxCleanOnly) e.Visibility = _dxMode == DxMode.Cleanup ? Visibility.Visible : Visibility.Collapsed;
            foreach (UIElement e in _dxProgOnly) e.Visibility = (_dxMode == DxMode.Programs && _dxProgStage == 0) ? Visibility.Visible : Visibility.Collapsed;
            foreach (UIElement e in _dxLeftOnly) e.Visibility = (_dxMode == DxMode.Programs && _dxProgStage == 3) ? Visibility.Visible : Visibility.Collapsed;
            foreach (UIElement e in _dxBoxOnly) e.Visibility = _dxMode == DxMode.Box ? Visibility.Visible : Visibility.Collapsed;
            foreach (UIElement e in _dxAsstOnly) e.Visibility = _dxMode == DxMode.Assistant ? Visibility.Visible : Visibility.Collapsed;
            foreach (UIElement e in _dxPeriodOnly) e.Visibility = DxMode.IsLog(_dxMode) ? Visibility.Visible : Visibility.Collapsed;

            // «Занято на диске»: «Обновить» вызывала тот же DxSpaceScan, что и «Сканировать диск», —
            // две кнопки на одно действие. Оставляем одну, понятную.
            if (_dxRefreshBtn != null) _dxRefreshBtn.Visibility = _dxMode == DxMode.DiskUsage ? Visibility.Collapsed : Visibility.Visible;
            if (_dxRefreshBtnText != null) _dxRefreshBtnText.Text = _dxMode == DxMode.Updates ? Lang.S("Обновить", "Update") : Lang.S("Обновить", "Refresh");
            if (_dxCopyBtn != null) _dxCopyBtn.Visibility = _dxMode == DxMode.Updates ? Visibility.Collapsed : Visibility.Visible;
            if (_dxDupBtnText != null)
            {
                _dxDupBtnText.Text = _dxDupView ? Lang.S("К списку папок", "Back to folders") : Lang.S("Найти дубликаты", "Find duplicates");
                _dxDupBtnText.Foreground = Theme.B(_dxDupView ? Theme.Accent : Theme.TextHi);
            }
        }

        void DxSetMode(int mode)
        {
            _dxMode = mode;
            DxMark();
            DxFill();
            MarkTabs();
        }

        void DxSetPeriod(int p)
        {
            if (_dxPeriod == p) return;
            _dxPeriod = p;
            DxMark();
            DxLoad(true);
        }

        // ------------------------------------------------------------ столбцы

        static string DxLevelText(int lvl)
        {
            switch (lvl)
            {
                case 1: return Lang.S("Критическое", "Critical");
                case 2: return Lang.S("Ошибка", "Error");
                case 3: return Lang.S("Предупреждение", "Warning");
                default: return Lang.S("Сведения", "Information");
            }
        }

        static string DxSevColor(int sev)
        {
            return sev >= 2 ? Theme.WarnColor : sev == 1 ? Theme.BattMidColor : Theme.TextLabel;
        }

        static int DxSevKey(PcRow r) { return r.Severity == 3 ? -1 : r.Severity; }

        static string DxDur(double ms)
        {
            if (ms <= 0) return "—";
            return (ms / 1000.0).ToString("0.0", CultureInfo.CurrentCulture) + Lang.S(" с", " s");
        }

        GridColumn[] DxColumns(int mode)
        {
            if (DxMode.IsList(mode)) return DxColumns2(mode);
            if (mode == DxMode.Events)
                return new GridColumn[]
                {
                    new GridColumn { Title = Lang.S("Последний раз", "Last time"), Width = 120, Min = 60,
                        Text = delegate(object o) { return FmtTime(((PcRow)o).Time); },
                        Compare = delegate(object a, object b) { return ((PcRow)a).Time.CompareTo(((PcRow)b).Time); } },
                    new GridColumn { Title = Lang.S("Уровень", "Level"), Width = 110, Min = 50,
                        Text = delegate(object o) { return DxLevelText(((PcRow)o).Level); },
                        Color = delegate(object o) { int l = ((PcRow)o).Level; return l <= 2 ? Theme.WarnColor : Theme.BattMidColor; },
                        Compare = delegate(object a, object b) { return ((PcRow)a).Level.CompareTo(((PcRow)b).Level); } },
                    new GridColumn { Title = Lang.S("Журнал", "Log"), Width = 90, Min = 40, Text = delegate(object o) { return ((PcRow)o).Log; } },
                    new GridColumn { Title = Lang.S("Источник", "Source"), Width = 230, Min = 80, Text = delegate(object o) { return ((PcRow)o).Provider; },
                        Color = delegate(object o) { return Theme.TextHi; } },
                    new GridColumn { Title = Lang.S("Код", "ID"), Width = 60, Min = 40, Right = true,
                        Text = delegate(object o) { return ((PcRow)o).EventId.ToString(CultureInfo.InvariantCulture); },
                        Compare = delegate(object a, object b) { return ((PcRow)a).EventId.CompareTo(((PcRow)b).EventId); } },
                    new GridColumn { Title = Lang.S("Повторов", "Count"), Width = 80, Min = 40, Right = true,
                        Text = delegate(object o) { return ((PcRow)o).Count.ToString(CultureInfo.InvariantCulture); },
                        Compare = delegate(object a, object b) { return ((PcRow)a).Count.CompareTo(((PcRow)b).Count); } },
                    new GridColumn { Title = Lang.S("Сообщение", "Message"), Width = 600, Min = 120, Flex = true,
                        Text = delegate(object o) { PcRow r = (PcRow)o; return r.Message.Length > 0 ? r.Message : r.Hint; } }
                };
            if (mode == DxMode.Crashes)
                return new GridColumn[]
                {
                    new GridColumn { Title = Lang.S("Время", "Time"), Width = 130, Min = 60,
                        Text = delegate(object o) { return FmtTime(((PcRow)o).Time); },
                        Compare = delegate(object a, object b) { return ((PcRow)a).Time.CompareTo(((PcRow)b).Time); } },
                    new GridColumn { Title = Lang.S("Что случилось", "What happened"), Width = 190, Min = 80,
                        Text = delegate(object o) { return ((PcRow)o).Kind; },
                        Color = delegate(object o) { return DxSevColor(((PcRow)o).Severity); } },
                    new GridColumn { Title = Lang.S("Объект", "Subject"), Width = 240, Min = 80,
                        Text = delegate(object o) { return ((PcRow)o).Name; },
                        Color = delegate(object o) { return Theme.TextHi; } },
                    new GridColumn { Title = Lang.S("Подробности", "Details"), Width = 600, Min = 120, Flex = true,
                        Text = delegate(object o) { return ((PcRow)o).Detail; } }
                };
            if (mode == DxMode.FailingApps)
                return new GridColumn[]
                {
                    new GridColumn { Title = Lang.S("Программа", "Program"), Width = 220, Min = 80,
                        Text = delegate(object o) { return ((PcRow)o).Name; },
                        Color = delegate(object o) { return Theme.TextHi; } },
                    new GridColumn { Title = Lang.S("Сбоев", "Crashes"), Width = 70, Min = 40, Right = true,
                        Text = delegate(object o) { return ((PcRow)o).Count.ToString(CultureInfo.InvariantCulture); },
                        Compare = delegate(object a, object b) { return ((PcRow)a).Count.CompareTo(((PcRow)b).Count); } },
                    new GridColumn { Title = Lang.S("Зависаний", "Hangs"), Width = 90, Min = 40, Right = true,
                        Text = delegate(object o) { return ((PcRow)o).Hangs.ToString(CultureInfo.InvariantCulture); },
                        Compare = delegate(object a, object b) { return ((PcRow)a).Hangs.CompareTo(((PcRow)b).Hangs); } },
                    new GridColumn { Title = Lang.S("Последний раз", "Last time"), Width = 130, Min = 60,
                        Text = delegate(object o) { return FmtTime(((PcRow)o).Time); },
                        Compare = delegate(object a, object b) { return ((PcRow)a).Time.CompareTo(((PcRow)b).Time); } },
                    new GridColumn { Title = Lang.S("Версия", "Version"), Width = 110, Min = 40, Text = delegate(object o) { return ((PcRow)o).Ver; } },
                    new GridColumn { Title = Lang.S("Модуль сбоя", "Faulting module"), Width = 160, Min = 60, Text = delegate(object o) { return ((PcRow)o).Module; } },
                    new GridColumn { Title = Lang.S("Причина", "Cause"), Width = 300, Min = 80, Flex = true,
                        Text = delegate(object o) { PcRow r = (PcRow)o; return r.Code.Length > 0 ? PcHints.Exception(r.Code) + " (" + r.Code + ")" : ""; } }
                };
            if (mode == DxMode.FileLock)
                return new GridColumn[]
                {
                    new GridColumn { Title = Lang.S("Программа", "Program"), Width = 260, Min = 80, Text = delegate(object o) { return ((PcRow)o).Name; },
                        Color = delegate(object o) { return Theme.TextHi; } },
                    new GridColumn { Title = "PID", Width = 70, Min = 40, Right = true, Text = delegate(object o) { return ((PcRow)o).Count.ToString(CultureInfo.InvariantCulture); },
                        Compare = delegate(object a, object b) { return ((PcRow)a).Count.CompareTo(((PcRow)b).Count); } },
                    new GridColumn { Title = Lang.S("Тип", "Type"), Width = 170, Min = 60, Text = delegate(object o) { return ((PcRow)o).Kind; } },
                    new GridColumn { Title = Lang.S("Служба", "Service"), Width = 160, Min = 60, Text = delegate(object o) { return ((PcRow)o).Detail; } },
                    new GridColumn { Title = Lang.S("Файл программы", "Program file"), Width = 500, Min = 100, Flex = true, Text = delegate(object o) { return ((PcRow)o).Path; } }
                };
            if (mode == DxMode.Fixes)
                return new GridColumn[]
                {
                    new GridColumn { Title = Lang.S("Группа", "Group"), Width = 130, Min = 60, Text = delegate(object o) { return ((PcRow)o).Kind; } },
                    new GridColumn { Title = Lang.S("Исправление", "Fix"), Width = 280, Min = 100, Text = delegate(object o) { return ((PcRow)o).Name; },
                        Color = delegate(object o) { return Theme.TextHi; } },
                    new GridColumn { Title = Lang.S("Права", "Rights"), Width = 110, Min = 50, Text = delegate(object o) { return ((PcRow)o).Code == "admin" ? Lang.S("администратор", "administrator") : Lang.S("обычные", "standard"); } },
                    new GridColumn { Title = Lang.S("Что делает", "What it does"), Width = 700, Min = 120, Flex = true, Text = delegate(object o) { return ((PcRow)o).Detail; } }
                };
            if (mode == DxMode.Passport)
                return new GridColumn[]
                {
                    new GridColumn { Title = Lang.S("Раздел", "Section"), Width = 130, Min = 60, Text = delegate(object o) { return ((PcRow)o).Kind; } },
                    new GridColumn { Title = Lang.S("Параметр", "Item"), Width = 230, Min = 80, Text = delegate(object o) { return ((PcRow)o).Name; },
                        Color = delegate(object o) { return Theme.TextHi; } },
                    new GridColumn { Title = Lang.S("Значение", "Value"), Width = 700, Min = 120, Flex = true, Text = delegate(object o) { return ((PcRow)o).Detail; } }
                };
            if (mode == DxMode.Security)
                return new GridColumn[]
                {
                    new GridColumn { Title = Lang.S("Состояние", "Status"), Width = 120, Min = 60, Text = delegate(object o) { return ((PcRow)o).Kind; },
                        Color = delegate(object o) { int s = ((PcRow)o).Severity; return s == 0 ? Theme.OkColor : s == 1 ? Theme.BattMidColor : s == 2 ? Theme.WarnColor : Theme.TextLabel; },
                        Compare = delegate(object a, object b) { return DxSevKey((PcRow)a).CompareTo(DxSevKey((PcRow)b)); } },
                    new GridColumn { Title = Lang.S("Проверка", "Check"), Width = 280, Min = 80, Text = delegate(object o) { return ((PcRow)o).Name; },
                        Color = delegate(object o) { return Theme.TextHi; } },
                    new GridColumn { Title = Lang.S("Подробности", "Details"), Width = 600, Min = 120, Flex = true, Text = delegate(object o) { return ((PcRow)o).Detail; } }
                };
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Время", "Time"), Width = 130, Min = 60,
                    Text = delegate(object o) { return FmtTime(((PcRow)o).Time); },
                    Compare = delegate(object a, object b) { return ((PcRow)a).Time.CompareTo(((PcRow)b).Time); } },
                new GridColumn { Title = Lang.S("Вид", "Kind"), Width = 200, Min = 80,
                    Text = delegate(object o) { return ((PcRow)o).Kind; },
                    Color = delegate(object o) { return DxSevColor(((PcRow)o).Severity); } },
                new GridColumn { Title = Lang.S("Название", "Name"), Width = 260, Min = 80,
                    Text = delegate(object o) { return ((PcRow)o).Name; },
                    Color = delegate(object o) { return Theme.TextHi; } },
                new GridColumn { Title = Lang.S("Длительность", "Duration"), Width = 110, Min = 50, Right = true,
                    Text = delegate(object o) { return DxDur(((PcRow)o).Ms); },
                    Compare = delegate(object a, object b) { return ((PcRow)a).Ms.CompareTo(((PcRow)b).Ms); } },
                new GridColumn { Title = Lang.S("Замедление", "Slowdown"), Width = 100, Min = 50, Right = true,
                    Text = delegate(object o) { return DxDur(((PcRow)o).Degr); },
                    Compare = delegate(object a, object b) { return ((PcRow)a).Degr.CompareTo(((PcRow)b).Degr); } },
                new GridColumn { Title = Lang.S("Подробности", "Details"), Width = 500, Min = 120, Flex = true,
                    Text = delegate(object o) { return ((PcRow)o).Detail; } }
            };
        }

        bool DxInclude(object o)
        {
            PcRow r = (PcRow)o;
            if (_dxMode == DxMode.Fixes && _dxFixCat.Length > 0 && r.Kind != _dxFixCat) return false;
            if (_dxMode == DxMode.Events)
            {
                if (_dxLevel == 1 && r.Level > 2) return false;
                if (_dxLevel == 2 && r.Level != 3) return false;
            }
            string f = _dxText ?? "";
            if (f.Length == 0) return true;
            return Has(r.Provider, f) || Has(r.Name, f) || Has(r.Message, f) || Has(r.Detail, f) || Has(r.Kind, f) || Has(r.Module, f)
                || Has(r.Code, f) || (r.EventId > 0 && r.EventId.ToString(CultureInfo.InvariantCulture) == f);
        }

        static bool Has(string s, string f) { return s != null && s.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0; }

        // ------------------------------------------------------------ данные

        void DxActivate(bool on)
        {
            if (!on) return;
            if (_win == null || !_win.IsVisible) return;
            if (_dxData == null || _dxLoadedPeriod != _dxPeriod || (DateTime.Now - _dxData.Stamp).TotalMinutes > 3) DxLoad(false);
        }

        void DxRefreshAll()
        {
            if (DxMode.IsList(_dxMode)) DxMoreRefresh();
            else if (_dxMode == DxMode.FileLock) { if (_dxLockPath.Length > 0) DxLockScan(_dxLockPath); DxFill(); }
            else if (_dxMode == DxMode.Fixes) { }
            else if (!DxMode.IsLog(_dxMode)) { _dxPass = null; _dxSec = null; DxLoadInfo(null); DxFill(); }
            else { DxLoad(true); DxFill(); }
        }

        /// <summary>Идёт обновление страницы не-списковых разделов «Диагностики» (журналы, паспорт/проверка безопасности, «Почему файл занят»).</summary>
        bool DxPageRefreshing()
        {
            if (DxMode.IsLog(_dxMode)) return _dxBusy;
            if (DxMode.IsInfo(_dxMode)) return _dxInfoBusy;
            if (_dxMode == DxMode.FileLock) return _dxLockBusy;
            return false;
        }

        void DxLoad(bool force)
        {
            if (_dx == null || _win == null) return;
            if (_dxBusy) return;
            _dxBusy = true;
            int period = _dxPeriod;
            int hours = DxHours[period];
            DxFill();       // список скрывается, по центру — «Обновление…»
            ThreadPool.QueueUserWorkItem(delegate
            {
                PcData d = null;
                try { d = PcDiag.Load(hours); }
                catch (Exception ex) { d = new PcData(); d.Error = ex.Message; ErrorLog.Write("pcdiag", ex); }
                var win = _win;
                if (win == null) return;
                win.Dispatcher.BeginInvoke(new Action(delegate
                {
                    _dxBusy = false;
                    if (_dx == null || _win == null) return;
                    _dxData = d;
                    _dxLoadedPeriod = period;
                    if (period != _dxPeriod) { DxLoad(true); return; }
                    DxFill();
                }));
            });
        }

        void DxFill()
        {
            if (_dx == null) return;
            if (_dxShownMode != _dxMode || (_dxMode == DxMode.Programs && _dxShownStage != _dxProgStage)
                || (_dxMode == DxMode.Fixes && _dxShownFixCat != _dxFixCat))
            {
                bool leftView = _dxMode == DxMode.Programs && _dxProgStage == 3;
                string fixKey = _dxMode == DxMode.Fixes ? (_dxFixCat.Length > 0 ? _dxFixCat : "all") : null;
                _dx.SetColumns(DxColumns(_dxMode), leftView ? -1 : _dxMode == DxMode.DiskHealth || _dxMode == DxMode.Programs ? 0 : DxMode.IsList(_dxMode) ? -1 : _dxMode == DxMode.FailingApps ? 1 : _dxMode == DxMode.Events ? 5 : _dxMode == DxMode.Security ? 0 : _dxMode == DxMode.FileLock ? 0 : -1, !leftView && _dxMode != DxMode.Passport && _dxMode != DxMode.FileLock && _dxMode != DxMode.Fixes && (_dxMode < 8 || _dxMode == DxMode.DiskHealth), fixKey);
                _dxShownMode = _dxMode;
                _dxShownStage = _dxProgStage;
                _dxShownFixCat = _dxFixCat;
                if (!DxMode.IsLog(_dxMode)) _dx.KeyOf = delegate(object o) { return ((PcRow)o).Count.ToString("D4", CultureInfo.InvariantCulture); };
                else _dx.KeyOf = delegate(object o) { return o.GetHashCode().ToString(CultureInfo.InvariantCulture); };
            }
            var items = new List<object>();
            if (DxMode.IsList(_dxMode))
            {
                // во время обновления список скрыт: по центру показывается «Обновление…»
                if (!DxListRefreshing())
                {
                    List<PcRow> more = DxItems2(_dxMode);
                    // DxItems2 мог сам запустить фоновое чтение (например, «Очистка диска» при открытии) —
                    // тогда строки не показываем до его завершения
                    if (!DxListRefreshing() && more != null) foreach (PcRow r in more) items.Add(r);
                }
            }
            else if (_dxMode == DxMode.FileLock) { if (_dxLock != null && !_dxLockBusy) foreach (PcRow r in _dxLock) items.Add(r); }
            else if (_dxMode == DxMode.Fixes)
            {
                if (_dxFix == null) _dxFix = PcFixes.List();
                foreach (PcRow r in _dxFix) items.Add(r);
            }
            else if (!DxMode.IsLog(_dxMode))
            {
                List<PcRow> info = _dxMode == DxMode.Passport ? _dxPass : _dxSec;
                if (info == null) DxLoadInfo(null);
                else if (!_dxInfoBusy) foreach (PcRow r in info) items.Add(r);
            }
            else if (_dxData != null && !_dxBusy)
            {
                List<PcRow> src = _dxMode == DxMode.Events ? _dxData.Events : _dxMode == DxMode.Crashes ? _dxData.Crashes : _dxMode == DxMode.FailingApps ? _dxData.Apps : _dxData.Boot;
                foreach (PcRow r in src) items.Add(r);
            }
            _dx.SetItems(items);
            DxStatus();
            DxDetails();
        }

        void DxStatus()
        {
            if (_dx == null || _dxStatus == null) return;
            if (_dxBusy && _dxData == null && !DxMode.IsLog(_dxMode)) return;
            int all = _dx.AllCount, view = _dx.ViewCount;
            if (DxMode.IsList(_dxMode)) { DxStatusMore(all, view); return; }
            // счётчики записей/параметров/проверок, период и «показано» есть в самих
            // таблицах и списках — в нижней строке не дублируем; остаётся только живое состояние
            string s = "";
            if (_dxMode == DxMode.FileLock && _dxLockPath.Length > 0) s = _dxLockPath;
            SetText(_dxStatus, s.Trim());

            string hint = "";
            if (_dxData != null && _dxData.Error.Length > 0) hint = Lang.S("Часть журналов прочитать не удалось", "Some logs could not be read");
            else if (_dxMode == DxMode.FileLock) hint = Lang.S("Ничего не завершается без вашего подтверждения", "Nothing is ended without your confirmation");
            else if (_dxMode == DxMode.Fixes) hint = Lang.S("Каждое действие — с подтверждением, в видимом окне", "Every action asks first and runs in a visible window");
            else if (_dxMode == DxMode.Security) hint = Lang.S("Ничего не меняется — только проверка", "Nothing is changed — checks only");
            else if (_dxMode == DxMode.Passport) hint = Lang.S("Сведения о компьютере и Windows", "Computer and Windows information");
            else if (_dxData != null) hint = Lang.S("Обновлено ", "Updated ") + _dxData.Stamp.ToString("HH:mm:ss");
            if (DxPageRefreshing()) { s = _dxMode == DxMode.FileLock && _dxLockPath.Length > 0 ? _dxLockPath : ""; hint = ""; }
            SetText(_dxStatus, s.Trim());
            SetText(_dxHint, hint);

            // во время обновления страницы список скрыт, а по центру показывается общая плашка «Обновление…» (DashboardBusy)
            if (view == 0 && !DxPageRefreshing())
            {
                string m;
                if (_dxMode == DxMode.FileLock) m = _dxLockErr.Length > 0 ? _dxLockErr : _dxLockPath.Length == 0
                    ? Lang.S("Нажмите «Выбрать файл…» или «Выбрать папку…» — здесь появятся программы и службы, которые держат файл открытым. Так узнают, почему файл не удаляется или не переименовывается («файл используется другим процессом»).",
                             "Press “Choose file…” or “Choose folder…” — the programs and services that hold the file open will appear here. That is how you find out why a file cannot be deleted or renamed (“in use by another process”).")
                    : Lang.S("Никто не держит этот файл (или папку): его можно удалять и переименовывать. Если Windows всё равно не даёт — файл может держать система на уровне драйвера: перезагрузите компьютер.",
                             "Nobody holds this file (or folder): it can be deleted or renamed. If Windows still refuses, a driver-level holder is possible: restart the computer.");
                else if (!DxMode.IsLog(_dxMode)) m = Lang.S("Данные не получены.", "No data received.");
                else if (_dxData == null) m = Lang.S("Данные ещё не прочитаны.", "No data read yet.");
                else if (all > 0) m = Lang.S("Ничего не найдено — измените фильтр.", "Nothing found — change the filter.");
                else if (_dxMode == DxMode.SlowBoot && _dxData.BootDenied)
                    m = Lang.S("Журнал замедления запуска доступен только администратору.",
                               "The startup slowdown log is available to administrators only.");
                else if (_dxMode == DxMode.SlowBoot) m = Lang.S("За выбранный период записей нет: Windows пишет их только когда загрузка или выключение заняли больше обычного. Это хороший знак. Попробуйте период «30 дней».",
                                                   "No entries for the period: Windows records them only when a boot or shutdown took longer than usual. That is a good sign. Try the “30 days” period.");
                else if (_dxMode == DxMode.Crashes) m = Lang.S("За выбранный период сбоев и синих экранов не было.", "No crashes or blue screens in the period.");
                else if (_dxMode == DxMode.FailingApps) m = Lang.S("За выбранный период программы не падали и не зависали.", "No programs crashed or hung in the period.");
                else m = Lang.S("Ошибок и предупреждений за период нет.", "No errors or warnings in the period.");
                SetText(_dxEmpty, m);
                _dxEmpty.Visibility = Visibility.Visible;
            }
            else _dxEmpty.Visibility = Visibility.Collapsed;
        }

        /// <summary>Прочитать паспорт и проверку безопасности в фоне; then — что сделать после (может быть null).</summary>
        void DxLoadInfo(Action then)
        {
            if (_dxInfoBusy) return;
            _dxInfoBusy = true;
            ThreadPool.QueueUserWorkItem(delegate
            {
                List<PcRow> p = null, s = null;
                try { p = PcInfo.Passport(); } catch (Exception ex) { ErrorLog.Write("pcinfo passport", ex); p = new List<PcRow>(); }
                try { s = PcInfo.Security(); } catch (Exception ex) { ErrorLog.Write("pcinfo security", ex); s = new List<PcRow>(); }
                var win = _win;
                if (win == null) return;
                win.Dispatcher.BeginInvoke(new Action(delegate
                {
                    _dxInfoBusy = false;
                    if (_dx == null || _win == null) return;
                    _dxPass = p; _dxSec = s;
                    if (!DxMode.IsLog(_dxMode)) DxFill();
                    if (then != null) then();
                }));
            });
        }

        PcRow DxSelected() { return _dx == null ? null : _dx.Selected as PcRow; }

        static string DxClip(string s, int max)
        {
            if (s == null) return "";
            return s.Length <= max ? s : s.Substring(0, max) + "…";
        }

        void DxDetails()
        {
            if (_dxDetL == null) return;
            _dxDetL.Inlines.Clear();
            _dxDetR.Inlines.Clear();
            PcRow r = DxSelected();
            if (DxMode.IsList(_dxMode)) { DxDetailsMore(r); return; }
            if (r == null)
            {
                string tip = _dxMode == DxMode.Events ? Lang.S("выберите строку: справа появится объяснение и текст сообщения", "select a row: an explanation and the message text will appear on the right")
                    : _dxMode == DxMode.Crashes ? Lang.S("выберите сбой, чтобы увидеть, что это значит и что проверить", "select a crash to see what it means and what to check")
                    : _dxMode == DxMode.FileLock ? Lang.S("выберите программу: справа — что за процесс и где он лежит", "select a program: on the right — what the process is and where it lives")
                    : _dxMode == DxMode.Fixes ? Lang.S("выберите исправление и нажмите «Выполнить…» или дважды щёлкните по строке", "select a fix and press “Run…” or double-click the row")
                    : _dxMode == DxMode.Passport ? Lang.S("сведения о компьютере", "computer information")
                    : _dxMode == DxMode.Security ? Lang.S("выберите проверку: справа — что это значит и что сделать", "select a check: on the right — what it means and what to do")
                    : _dxMode == DxMode.FailingApps ? Lang.S("программы упорядочены по числу сбоев и зависаний", "programs are ordered by the number of crashes and hangs")
                    : Lang.S("замедление — на сколько дольше обычного работал этот объект при запуске", "slowdown — how much longer than normal this item took during startup");
                DetLine(_dxDetL, Lang.S("Сведения", "Details"), tip, cMid);
                return;
            }
            if (_dxMode == DxMode.Events)
            {
                DetLine(_dxDetL, Lang.S("Источник", "Source"), r.Provider + "  ·  " + r.Log + "  ·  " + Lang.S("код ", "ID ") + r.EventId, cHi);
                DetLine(_dxDetL, Lang.S("Уровень", "Level"), DxLevelText(r.Level), r.Level <= 2 ? Theme.WarnColor : Theme.BattMidColor);
                DetLine(_dxDetL, Lang.S("Повторов", "Count"), r.Count + (r.Count > 1 ? "  ·  " + r.First.ToString("dd.MM HH:mm") + " — " + r.Time.ToString("dd.MM HH:mm") : "  ·  " + r.Time.ToString("dd.MM HH:mm:ss")), cLabel);
                DetLine(_dxDetR, Lang.S("Что это", "What it means"), r.Hint.Length > 0 ? r.Hint : Lang.S("нет готового пояснения — смотрите текст сообщения", "no ready explanation — see the message text"), r.Hint.Length > 0 ? cAccent : cMid);
                DetLine(_dxDetR, Lang.S("Сообщение", "Message"), DxClip(r.Message, 420), cLabel);
                return;
            }
            if (_dxMode == DxMode.Crashes)
            {
                DetLine(_dxDetL, Lang.S("Что случилось", "What happened"), r.Kind, DxSevColor(r.Severity));
                DetLine(_dxDetL, Lang.S("Время", "Time"), r.Time.ToString("dd.MM.yyyy HH:mm:ss"), cLabel);
                DetLine(_dxDetL, Lang.S("Объект", "Subject"), r.Name, cHi);
                if (r.Path.Length > 0) DetLine(_dxDetL, Lang.S("Файл", "File"), r.Path, cLabel);
                DetLine(_dxDetR, Lang.S("Подробности", "Details"), DxClip(r.Detail, 420), cLabel);
                if (r.Hint.Length > 0) DetLine(_dxDetR, Lang.S("Что проверить", "What to check"), r.Hint, cAccent);
                return;
            }
            if (_dxMode == DxMode.FailingApps)
            {
                DetLine(_dxDetL, Lang.S("Программа", "Program"), r.Name + (r.Ver.Length > 0 ? "  " + r.Ver : ""), cHi);
                if (r.Path.Length > 0) DetLine(_dxDetL, Lang.S("Файл", "File"), r.Path, cLabel);
                DetLine(_dxDetL, Lang.S("Было", "Seen"), Lang.S("сбоев ", "crashes ") + r.Count + Lang.S(", зависаний ", ", hangs ") + r.Hangs + "  ·  " + r.First.ToString("dd.MM HH:mm") + " — " + r.Time.ToString("dd.MM HH:mm"), cLabel);
                DetLine(_dxDetR, Lang.S("Причина", "Cause"), r.Code.Length > 0 ? PcHints.Exception(r.Code) + " (" + r.Code + ")" + (r.Module.Length > 0 ? Lang.S(", модуль ", ", module ") + r.Module : "") : "—", cLabel);
                if (r.Hint.Length > 0) DetLine(_dxDetR, Lang.S("Что проверить", "What to check"), r.Hint, cAccent);
                return;
            }
            if (_dxMode == DxMode.FileLock)
            {
                DetLine(_dxDetL, Lang.S("Программа", "Program"), r.Name + (r.Module.Length > 0 ? "  (" + r.Module + ")" : ""), cHi);
                DetLine(_dxDetL, "PID", r.Count.ToString(CultureInfo.InvariantCulture) + "  ·  " + r.Kind, cLabel);
                if (r.Detail.Length > 0) DetLine(_dxDetL, Lang.S("Служба", "Service"), r.Detail, cLabel);
                DetLine(_dxDetR, Lang.S("Файл программы", "Program file"), r.Path, cLabel);
                string why = DxLockProtected(r);
                DetLine(_dxDetR, Lang.S("Что можно сделать", "What you can do"), why != null ? why
                    : r.Level == 3 ? Lang.S("это служба: остановите её на вкладке «Службы»", "this is a service: stop it on the “Services” tab")
                    : Lang.S("закройте программу сами (сохранив работу) или нажмите «Завершить процесс»", "close the program yourself (saving your work) or press “End process”"), cAccent);
                return;
            }
            if (_dxMode == DxMode.Fixes)
            {
                DetLine(_dxDetL, Lang.S("Исправление", "Fix"), r.Name, cHi);
                DetLine(_dxDetL, Lang.S("Команда", "Command"), r.Path, cLabel);
                DetLine(_dxDetL, Lang.S("Права", "Rights"), r.Code == "admin" ? Lang.S("нужны права администратора", "administrator rights are needed") : Lang.S("обычные", "standard"), cLabel);
                DetLine(_dxDetR, Lang.S("Что делает", "What it does"), r.Detail, cLabel);
                DetLine(_dxDetR, Lang.S("Важно", "Note"), r.Hint, r.Severity > 0 ? Theme.BattMidColor : cOk);
                return;
            }
            if (_dxMode == DxMode.Passport)
            {
                DetLine(_dxDetL, Lang.S("Раздел", "Section"), r.Kind, cLabel);
                DetLine(_dxDetL, Lang.S("Параметр", "Item"), r.Name, cHi);
                DetLine(_dxDetR, Lang.S("Значение", "Value"), DxClip(r.Detail, 420), cLabel);
                if (r.Private) DetLine(_dxDetR, Lang.S("Заметка", "Note"), Lang.S("личные данные", "personal data"), cMid);
                return;
            }
            if (_dxMode == DxMode.Security)
            {
                string col = r.Severity == 0 ? cOk : r.Severity == 1 ? Theme.BattMidColor : r.Severity == 2 ? Theme.WarnColor : cMid;
                DetLine(_dxDetL, Lang.S("Проверка", "Check"), r.Name, cHi);
                DetLine(_dxDetL, Lang.S("Состояние", "Status"), r.Kind, col);
                DetLine(_dxDetR, Lang.S("Подробности", "Details"), DxClip(r.Detail, 420), cLabel);
                if (r.Hint.Length > 0) DetLine(_dxDetR, Lang.S("Что сделать", "What to do"), r.Hint, cAccent);
                return;
            }
            DetLine(_dxDetL, Lang.S("Вид", "Kind"), r.Kind, DxSevColor(r.Severity));
            DetLine(_dxDetL, Lang.S("Название", "Name"), r.Name, cHi);
            DetLine(_dxDetL, Lang.S("Время события", "Event time"), r.Time.ToString("dd.MM.yyyy HH:mm:ss"), cLabel);
            DetLine(_dxDetR, Lang.S("Длительность", "Duration"), DxDur(r.Ms) + (r.Degr > 0 ? Lang.S(", из них лишних ", ", extra ") + DxDur(r.Degr) : ""), r.Degr > 0 ? Theme.BattMidColor : cLabel);
            DetLine(_dxDetR, Lang.S("Подробности", "Details"), DxClip(r.Detail, 420), cLabel);
        }

        // ------------------------------------------------------------ действия

        string DxText(PcRow r)
        {
            var sb = new StringBuilder();
            sb.Append(r.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            if (r.Kind.Length > 0) sb.Append("  ").Append(r.Kind);
            if (r.Provider.Length > 0 && r.Provider != "dump") sb.Append("  ").Append(r.Provider);
            if (r.EventId > 0) sb.Append("  ID ").Append(r.EventId);
            if (r.Name.Length > 0) sb.Append("  ").Append(r.Name);
            if (r.Count > 1 && _dxMode == DxMode.Events) sb.Append("  ×").Append(r.Count);
            if (r.Detail.Length > 0) sb.Append("\r\n").Append(r.Detail);
            if (r.Message.Length > 0) sb.Append("\r\n").Append(r.Message);
            if (r.Hint.Length > 0) sb.Append("\r\n").Append(r.Hint);
            return sb.ToString();
        }

        void DxCopy()
        {
            PcRow r = DxSelected();
            if (r == null) { DarkDialog.Show(_win, Lang.S("Выберите строку в списке.", "Select a row in the list."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information); return; }
            try { Clipboard.SetText(DxText(r)); } catch { }
        }

        void DxWebSearch()
        {
            PcRow r = DxSelected();
            if (r == null) { DarkDialog.Show(_win, Lang.S("Выберите строку в списке.", "Select a row in the list."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information); return; }
            string q = WebSearch.RowQuery(_dxMode, r);
            if (q.Length == 0)
            {
                DarkDialog.Show(_win, Lang.S("Для этой строки нет кода ошибки — искать нечего.", "This row has no error code — nothing to search for."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            WebSearchGo(q, DxCaption);
        }

        /// <summary>Открыть браузер с готовым запросом; если браузер не запустился — сказать какой запрос.</summary>
        void WebSearchGo(string query, string caption)
        {
            if (string.IsNullOrEmpty(query)) return;
            if (!WebSearch.Open(query))
                DarkDialog.Show(_win, Lang.S("Не удалось открыть браузер. Запрос: ", "Could not open the browser. Query: ") + query, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        /// <summary>Посчитать SHA-256 файла в фоне и открыть его отчёт на VirusTotal (сам файл никуда не отправляется).</summary>
        void VirusTotalFor(string path, string caption)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                DarkDialog.Show(_win, Lang.S("Файл не найден или путь не определён — проверить нечего.", "The file was not found or the path is unknown — nothing to check."),
                    caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err;
                string hash = HashCheck.Sha256(path, out err);
                Window w = _win;
                if (w == null) return;
                try
                {
                    w.Dispatcher.BeginInvoke((Action)delegate
                    {
                        if (_win == null) return;
                        if (hash.Length == 0)
                        {
                            DarkDialog.Show(_win, Lang.S("Не удалось прочитать файл для проверки: ", "Could not read the file: ") + err, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
                            return;
                        }
                        if (!WebSearch.OpenUrl(WebSearch.VirusTotalUrl(hash)))
                            DarkDialog.Show(_win, Lang.S("Не удалось открыть браузер. Хеш SHA-256: ", "Could not open the browser. SHA-256: ") + hash, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
                    });
                }
                catch { }
            });
        }

        void DxOpenDumps()
        {
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string dir = Path.Combine(win, "Minidump");
            ChromeOpen(Directory.Exists(dir) ? dir : win);
        }

        string DxCaption { get { return Lang.S("SysWidget — диагностика", "SysWidget — diagnostics"); } }
    }
}
