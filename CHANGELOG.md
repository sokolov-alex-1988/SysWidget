# Changelog / История изменений

## 2.0.26 — 2026-12-29

**RU**
- **«Скрытые точки автозапуска»: совет «что делать» и удаление записи** — у каждой записи теперь есть понятное пояснение и рекомендация (например, OneDriveSetup.exe в RunOnce: установщик OneDrive, не вирус; если OneDrive установлен или не нужен — запись можно удалить; подписанные надстройки Edge/Office/7-Zip/антивируса — «ничего делать не нужно»). Кнопка «Удалить запись» (с подтверждением и описанием, что именно изменится) удаляет значение RunOnce/Policies, отладчик IFEO, DLL из AppInit_DLLs, WMI-подписку с привязками, хук ShellExecuteHooks, BHO, расширение контекстного меню, значок-наложение; для Winlogon Shell/Userinit возвращает стандартные значения Windows. Добавлены «Открыть папку» с файлом и «Игнорировать»; удаление записывается в журнал действий. Нужны права администратора.
- В самотест добавлена проверка удаления записи (временное значение HKCU RunOnce: скан → совет → удаление → проверка).

**EN**
- **Hidden startup locations: “What to do” advice and entry removal** — every entry now has a clear explanation and recommendation (e.g. OneDriveSetup.exe in RunOnce: OneDrive installer, not a virus; if OneDrive is installed or not needed, remove the entry; signed Edge/Office/7-Zip/antivirus add-ons — “nothing to do”). “Remove entry” (with confirmation describing what changes) deletes a RunOnce/Policies value, an IFEO debugger, a DLL from AppInit_DLLs, a WMI subscription with its bindings, a ShellExecuteHooks hook, a BHO, a context-menu handler or an icon overlay; for Winlogon Shell/Userinit it restores standard Windows values. “Open folder” and “Ignore” added; removals go to the action log. Administrator rights required.
- The self-test now covers entry removal (temporary HKCU RunOnce value: scan → advice → remove → verify).

## 2.0.25 — 2026-12-29

**RU**
- **История → Нагрузка**: заголовки средних значений сокращены — «ЦП ср.», «ОЗУ ср.», «ГП ср.», «Диск ср.», «Сеть ср.».
- **Диагностика → Обновления**: кнопка «Копировать» убрана — в разделе остались «Обновить», «Центр обновления» и фильтр.

**EN**
- **History → Load**: average column titles shortened — “ЦП ср.”, “ОЗУ ср.”, “ГП ср.”, “Диск ср.”, “Сеть ср.” (CPU/RAM/GPU/Disk/Net avg).
- **Diagnostics → Updates**: the “Copy” button is removed — the section now has only “Update”, “Windows Update” and the filter.

## 2.0.24 — 2026-12-29

**RU**
- **«Диагностика → Обновления»: выбор галочками** — в таблице появился столбец «Обновить» (по умолчанию отмечены все доступные обновления Windows, необязательные драйверы и программы; двойной щелчок по строке тоже переключает галочку). Кнопки упрощены до «Обновить» и «Центр обновления»: «Обновить» устанавливает только отмеченное — обновления Windows одним пакетом (выбранные названия), необязательные драйверы по очереди и затем отмеченные программы в одном видимом окне winget; если ничего не отмечено или обновлять нечего — ещё раз проверяет список. Прежние кнопки «Обновить программу», «Обновить всё», «Установить Windows», «Установить драйвер» убраны. В строке состояния — сколько отмечено и объём загрузки; после установки список перепроверяется сам, при открытии устаревший список (старше 5 минут) обновляется автоматически.
- **Остальное**: столбец-галочка умеет показываться только у части строк (у строк ошибок проверки галочки нет); обновление выбранных обновлений Windows ставит только отмеченные названия, не трогая снятые.

**EN**
- **Diagnostics → Updates: tick-based selection** — the table now has an “Update” column (all available Windows updates, optional drivers and apps are ticked by default; double-clicking a row toggles the tick as well). The buttons are simplified to “Update” and “Windows Update”: “Update” installs only the selected items — Windows updates as one batch (only the ticked titles), optional drivers one by one, then the selected apps in a single visible winget window; with nothing ticked (or nothing to update) it checks for updates again. The old “Update app”, “Update all”, “Install Windows”, “Install driver” buttons are gone. The status line shows the selection count and download size; the list re-checks itself after installation and refreshes automatically on opening when older than 5 minutes.
- **Other**: the tick column can be shown for only some rows (check-error rows have no tick); installing selected Windows updates installs only the ticked titles and leaves unticked ones alone.

## 2.0.23 — 2026-12-29

**RU**
- **Помощник: кнопка действия** — выбранная строка предлагает конкретное действие: «Установить обновления» (обновления Windows), «Установить драйвер» (необязательный драйвер Центра обновления), «Установить драйверы» (все оставшиеся необязательные), «Обновить программы» (winget в видимом окне; после закрытия отчёт обновляется сам), «Найти драйверы» (pnputil /scan-devices для устройств с ошибкой, при необходимости с запросом UAC); у остальных строк — «Открыть раздел». Двойной щелчок по строке делает то же. Установка — только после подтверждения, без автоперезагрузки; после установки отчёт пересобирается сам.
- **Драйверы — только с реальным обновлением**: необязательные драйверы Центра обновления сверяются с устройствами по идентификатору оборудования (VEN/DEV, VID/PID); сторонние драйверы старше 5 лет и видеодрайвер старше 2 лет попадают в отчёт, только если для них есть обновление в Центре обновления, — с кнопкой «Установить драйвер». Советов «проверьте у производителя» без кнопки больше нет; если обновлений драйверов нет — одна строка «Драйверы из Центра обновления: обновлений нет». Устройства с ошибкой: есть драйвер в Центре обновления — «Установить драйвер», иначе — «Найти драйверы».
- **Таблицы**: правый столбец не уходит за правый край окна. При автоширине (двойной щелчок по границе заголовка) или ручном расширении соседних столбцов эластичный последний столбец ужимается до своего минимума, его правая граница остаётся у края окна, лишняя горизонтальная прокрутка не появляется; правую границу последнего столбца нельзя утащить за окно. То же для таблицы процессов в «Мониторинге».

**EN**
- **Assistant: action button** — the selected row offers a concrete action: “Install updates” (Windows updates), “Install driver” (an optional Windows Update driver), “Install drivers” (all remaining optional ones), “Update apps” (winget in a visible window; the report refreshes itself once it closes), “Find drivers” (pnputil /scan-devices for devices with errors, may ask for UAC); other rows offer “Open section”. Double-clicking a row does the same. Installation happens only after confirmation, without an automatic restart; the report rebuilds itself afterwards.
- **Drivers — only with a real update**: optional Windows Update drivers are matched to devices by hardware ID (VEN/DEV, VID/PID); third-party drivers older than 5 years and the video driver older than 2 years are listed only when Windows Update offers an update for them, with an “Install driver” button. There are no “check at the maker” advices without a button anymore; when no driver updates exist, a single row says “Drivers from Windows Update: no updates”. Devices with errors: if Windows Update has a driver — “Install driver”, otherwise — “Find drivers”.
- **Tables**: the last column no longer goes beyond the window's right edge. When neighbouring columns are auto-fitted (double-click a header border) or widened manually, the flexible last column shrinks down to its minimum, its right border stays at the window edge and no extra horizontal scrollbar appears; the last column's right border cannot be dragged out of the window. Same for the process table in Monitoring.

## 2.0.22 — 2026-12-29

**RU**
- **«Состояние ПК» объединено с «Помощником»**: отдельная вкладка «Состояние ПК» в «Диагностика → Проверки» убрана — все её 11 проверок (обновления, свободное место, диски, автозагрузка, ошибки за сутки, время работы, утечки памяти, ожидает перезагрузки, защита, температура, батарея) уже входят в отчёт «Помощника», а он добавляет обновления Windows, необязательные драйверы, программы winget, устройства с ошибкой, сторонние драйверы, видеодрайвер, защиту и приоритеты «что сделать». «Проверки» открываются на «Помощнике»; рядом остались «Паспорт ПК» и «Проверка безопасности». Сохранённая вкладка «Состояние ПК» и команда палитры (Ctrl+K) «Состояние ПК» открывают «Помощника».

**EN**
- **PC health merged into the Assistant**: the separate PC health tab in Diagnostics → Checks is gone — its 11 checks (updates, free space, disks, startup items, 24 h errors, uptime, memory leaks, restart pending, protection, temperature, battery) are already part of the Assistant report, which also adds Windows updates, optional drivers, winget apps, devices with errors, third-party and video drivers, protection details and “what to do” priorities. Checks now opens on the Assistant; PC passport and Security check remain next to it. A saved PC health tab or the “PC health” command palette entry opens the Assistant.

## 2.0.21 — 2026-12-29

**RU**
- **Помощник в «Диагностика → Проверки → Помощник»**: сводный отчёт «что сделать», строки отсортированы по важности — «Сделать обязательно», «Желательно», «Требует проверки», «В порядке». В отчёте: обновления Windows, необязательные драйверы Центра обновления, программы (winget), устройства с ошибкой, сторонние драйверы старше 5 лет, драйвер видеокарты старше 2 лет, защита (брандмауэр и антивирус), свободное место, диски, автозагрузка, ошибки системы за сутки, утечки памяти, ожидает перезагрузки, температура, батарея и все проверки безопасности. Двойной щелчок по строке открывает нужный раздел. Локальная проверка не обращается в интернет и ничего не устанавливает.
- **Предупреждение перед интернет-проверкой**: кнопка «Проверить версии в интернете…» перед запросом показывает диалог: какие сайты опрашиваются (Центр обновления Windows и winget, Microsoft) и какие данные передаются (версия Windows, названия и версии установленных программ и драйверов; логины, серийные номера, имена файлов и имя пользователя не передаются; как и на любом сайте, сервер видит IP-адрес). Кнопки «Проверить», «Только локально», «Отмена» и галочка «Запомнить выбор — больше не спрашивать»; вернуть предупреждение можно в «Настройки → Данные → Помощник: предупреждать перед интернетом». Ничего не устанавливается — только проверка.
- **Актуальность драйверов**: точные обновления Windows, необязательных драйверов и программ сообщают Центр обновления и winget; публичные каталоги производителей драйверов не опрашиваются — устаревание сторонних драйверов Помощник оценивает по возрасту файла и подсказывает проверить у производителя.

**EN**
- **Assistant in Diagnostics → Checks → Assistant**: a “what to do” report sorted by priority — “Do now”, “Recommended”, “Needs a check”, “OK”. It covers Windows updates, optional drivers from Windows Update, apps (winget), devices with errors, third-party drivers older than 5 years, the video driver older than 2 years, protection (firewall and antivirus), free space, disks, startup items, 24 h system errors, memory leaks, restart pending, temperature, battery and all security checks. Double-click a row to open the matching section. The local check uses no internet and installs nothing.
- **Warning before the online check**: the “Check versions online…” button shows a dialog first: which sites are queried (Windows Update and winget, Microsoft) and what is sent (the Windows version, names and versions of installed apps and drivers; logins, serial numbers, file names and the user name are not sent; as with any website, the server sees the IP address). Buttons “Check”, “Local only”, “Cancel” and the tick “Remember — do not ask again”; re-enable the warning in Settings → Data → “Assistant: warn before the internet”. Nothing is installed — check only.
- **Driver freshness**: exact updates for Windows, optional drivers and apps come from Windows Update and winget; vendor driver catalogues are not queried — third-party driver staleness is estimated from the file age with a hint to check at the maker.

## 2.0.20 — 2026-12-29

**RU**
- **Удаление компонентов Office 2021 (Project, Visio и др.)**: такие записи — части общей установки Office Click-to-Run. Их деинсталлятор `OfficeClickToRun.exe` запускался без прав администратора и молча ничего не делал (UAC не появлялся), а через 3 минуты виджет сбрасывал удаление. Теперь они запускаются напрямую с правами виджета (в режиме без прав — с запросом UAC), виджет ждёт процесс Click-to-Run и пропадания записи «Установленные программы» (папка Office общая с Word/Excel, поэтому её исчезновения не ждёт). «Остатки» у общих компонентов Office не ищутся и не предлагаются к удалению — папка и ключи общие с другими продуктами Office. Если Office всё же не завершил удаление — показывается понятное сообщение с подсказкой закрыть программы Office или удалить через «Параметры → Приложения».

**EN**
- **Removing Office 2021 components (Project, Visio, etc.)**: these entries belong to the shared Office Click-to-Run installation. Their uninstaller `OfficeClickToRun.exe` was started without administrator rights and silently did nothing (no UAC appeared), and after 3 minutes the widget gave up. Now they are started directly with the widget’s rights (with a UAC prompt when not elevated), the widget waits for the Click-to-Run process and for the Installed apps entry to disappear (the Office folder is shared with Word/Excel, so its removal is not awaited). No “leftovers” are searched or offered for shared Office components — the folder and keys are shared with other Office products. If Office still doesn’t finish, a clear message suggests closing Office apps or removing it via Settings → Apps.

## 2.0.19 — 2026-12-29

**RU**
- **Одна подсказка одного стиля на весь виджет**: все состояния обновления списков и загрузки показываются одной плашкой по центру окна (зелёный текст в рамке) с единой надписью «Обновление…». Убраны дубли и разнобой: в «Диагностике» больше нет одновременно белой надписи в таблице и плашки (плашка одна — «Обновление…», в том числе при установке обновлений Windows, очистке мусора, сканировании диска и поиске дубликатов — ход сканирования и число просмотренных файлов переехали в неё); удаление программ показывает ту же плашку с названием программы; «Автозагрузка» — без дубля «Идёт сканирование…» в строке состояния; «Брандмауэр» — без «читаю…»; «Ускорение» — «Сканирую ПК…» / «Выполняю…» переехали в общую плашку; «Мониторинг» — загрузка списка процессов тоже «Обновление…». Тексты обновления списков на всех вкладках (Процессы, Службы, Автозагрузка, Сеть, Драйверы, Планировщик, Диагностика) унифицированы: «Обновление…».

**EN**
- **One hint, one style across the widget**: all list-refresh and loading states are shown by a single centre pill (green text in a frame) with the unified caption “Refreshing…”. Duplicates and mismatches are gone: Diagnostics no longer shows a white table caption together with the pill (one pill only, including Windows updates installation, junk cleanup, drive scan and duplicate search — scan progress and the number of scanned files moved into it); program removal shows the same pill with the program name; Startup has no duplicate “Scanning…” line in the status bar; Firewall has no “reading…” suffix; Boost’s “Scanning the PC…” / “Working…” moved into the common pill; Monitoring’s process list loading also says “Refreshing…”. List-refresh captions on every tab (Processes, Services, Startup, Network, Drivers, Scheduler, Diagnostics) are unified as “Refreshing…”.

## 2.0.17 — 2026-12-29

**RU**
- **Самообновление**: окно установки на время работы отключает QuickEdit у консоли — клик мышью по окну больше не ставит скрипт на паузу. Раньше окно могло «зависнуть» на шаге «Создаю ярлык на рабочем столе…», хотя ярлык и файлы уже были готовы. Если окно старой версии всё же замерло — нажмите в нём Enter или Esc.

**EN**
- **Self-update**: the installer window disables console QuickEdit while it runs — clicking inside the window no longer pauses the script. Previously the window could “hang” at “Creating a desktop shortcut…” even though the shortcut and files were already in place. If an older version’s window does freeze, press Enter or Esc in it.

## 2.0.16 — 2026-12-29

**RU**
- **Установка необязательного драйвера**: выбранный в «Диагностика → Обновления» драйвер больше не пропускается из-за флага Windows «может запросить ввод пользователя» — раньше установка отменялась с советом поставить его в Центре обновления, где такого драйвера могло не быть. Теперь он ставится через Windows Update Agent в тихом режиме после вашего подтверждения в диалоге.

**EN**
- **Optional driver installation**: a driver selected in Diagnostics → Updates is no longer skipped because of Windows’ “may request user input” flag — previously the install was cancelled with advice to install it in Windows Update, where the driver might not be listed. Now it is installed through Windows Update Agent in quiet mode after your confirmation in the dialog.

## 2.0.15 — 2026-12-29

**RU**
- **Единый индикатор «Обновление…» во всей «Диагностике»**: при нажатии «Обновить» (а также при первом открытии раздела) список скрывается, по центру показывается «Обновление…», затем появляются свежие данные. Работает в «Здоровье дисков», «USB и устройства», «Обновления», «Очистка диска», «Состояние ПК», «Установленные программы», а также в журналах, «Паспорте ПК», «Проверке безопасности» и «Почему файл занят». Вместо старого списка и дублирующих подписей внизу («обновляю…», «читаю…», «работаю…») во время обновления — только надпись по центру. «Занято на диске» не тронуто: там своя строка прогресса сканирования.

**EN**
- **Unified “Refreshing…” indicator across Diagnostics**: pressing “Refresh” (or opening a section for the first time) hides the list, shows “Refreshing…” in the centre, then the fresh data appears. Works in Disk health, USB and devices, Updates, Disk cleanup, PC health, Installed programs, and also in logs, PC passport, Security check and Why is this file busy. While refreshing there is only the centre message — no stale list and no duplicate bottom captions (“refreshing…”, “reading…”). Disk usage is unchanged: it has its own scan progress line.

## 2.0.14 — 2026-12-29

**RU**
- **Программы, кнопка «Обновить»**: на время перечитывания списка он скрывается, по центру показывается «Обновляю список программ…», затем список появляется. То же при первом открытии раздела — вместо пустого экрана видно, что список загружается.

**EN**
- **Apps, “Refresh” button**: while the list is being re-read it is hidden and “Refreshing the program list…” appears in the centre; then the list comes back. The same happens when the section is opened for the first time — instead of a blank screen it shows that the list is loading.

## 2.0.13 — 2026-12-29

**RU**
- **Пакетное удаление программ**: в «Диагностика → Программы» появился столбец «Удалить» с галочками и кнопка «Удалить отмеченные» (двойной щелчок по строке тоже ставит/снимает галочку). Деинсталляторы отмеченных программ запускаются по очереди, после чего остатки всех удалённых программ собираются в один общий чек-лист (удаление — только после подтверждения, как и раньше). В итоге показывается, сколько программ удалено, отменено и не удалось удалить. Одиночное «Удалить…» осталось без изменений.
- **Ход удаления без дублей**: сообщение с названием удаляемой программы теперь показывается только по центру списка; описание под вкладками, строка состояния и нижняя подсказка его больше не повторяют.

**EN**
- **Batch uninstall**: Diagnostics → Apps now has an “Uninstall” tick column and an “Uninstall selected” button (double-clicking a row also toggles the tick). Uninstallers of the ticked programs run one after another, then leftovers of all removed programs are collected into one combined checklist (deleted only after confirmation, as before). A summary shows how many programs were removed, cancelled or failed. The single “Uninstall…” flow is unchanged.
- **No duplicate progress text**: the message with the name of the program being removed is shown only in the centre of the list; the description under the tabs, the status bar and the bottom hint no longer repeat it.

## 2.0.12 — 2026-12-29

**RU**
- **Необязательные драйверы Windows**: в «Диагностика → Обновления» выбранный драйвер из строк «Драйвер (необязательный)» теперь можно установить прямо из виджета — кнопка «Установить драйвер» (или двойной щелчок по строке) с предупреждением и подтверждением; ставится один выбранный драйвер через Центр обновления Windows, компьютер сам не перезагружается. Раньше такие строки были только для справки.

**EN**
- **Optional Windows drivers**: in Diagnostics → Updates the selected “Driver (optional)” row can now be installed right from the widget — the “Install driver” button (or double-clicking the row) with a warning and confirmation; only that one driver is installed through Windows Update and the PC does not restart by itself. Previously such rows were informational only.

## 2.0.11 — 2026-12-29

**RU**
- **Самообновление**: распаковка архива в окне установки теперь через `[System.IO.Compression.ZipFile]::ExtractToDirectory` вместо `Expand-Archive` — мгновенная и без полосы прогресса. Раньше на слабых ПК (и при выделении текста мышью в окне PowerShell, когда консоль встаёт на паузу) установка зависала на шаге «Распаковываю архив…».

**EN**
- **Self-update**: extraction in the installer window now uses `[System.IO.Compression.ZipFile]::ExtractToDirectory` instead of `Expand-Archive` — instant and without progress bars. Previously on slow PCs (and when selecting text in the PowerShell window, which pauses the console) the installation hung at “Unpacking the archive…”.

## 2.0.10 — 2026-12-29

**RU**
- **Температура ГП**: добавлен запасной источник через NVAPI (NVIDIA) — используется, когда NVML и WDDM температуру не отдают (например, GT 710 на драйвере 475.14). У WDDM температура теперь принимается и без флага «датчик есть» от драйвера.
- **Мониторинг, блок «ГП»**: колонка подписей шире — «Частота памяти» больше не обрезается многоточием.

**EN**
- **GPU temperature**: added an NVAPI (NVIDIA) fallback — used when NVML and WDDM do not report temperature (e.g. GT 710 on driver 475.14). The WDDM value is now accepted even when the driver does not flag a temperature sensor.
- **Monitor, GPU block**: wider label column — “Mem clock” is no longer truncated with an ellipsis.

## 2.0.9 — 2026-12-29

**RU**
- **Температура и частоты ГП через WDDM**: если вендорский API их не отдаёт (например, NVIDIA GT 710: NVML возвращает температуру 0 °C и частоты N/A), виджет читает их через WDDM (D3DKMT, тот же путь, что у диспетчера задач Windows). Если счётчики Windows недоступны, но эти данные получены, блок ГП и шапка плашки «ГП» всё равно их показывают.

**EN**
- **GPU temperature and clocks via WDDM**: when the vendor API does not report them (e.g. NVIDIA GT 710: NVML returns 0 °C and N/A clocks), the widget reads them through WDDM (D3DKMT, the same path Windows Task Manager uses). If Windows GPU counters are unavailable but these values are present, the GPU block and the GPU plate header still show them.

## 2.0.8 — 2026-12-29

**RU**
- **Температура, частоты и кулер видеокарты**: в «Мониторинге» в блоке ГП и в шапке плашки «ГП» на карточке показываются температура, частота ядра и видеопамяти, обороты кулера. Данные читаются только на просмотр через родные библиотеки драйвера — NVML у NVIDIA (`nvml.dll`) и ADL у AMD (`atiadlxx.dll`); своих драйверов виджет не ставит и ничего не меняет. Если карта их не отдаёт (встроенная графика Intel), строки скрыты.

**EN**
- **GPU temperature, clocks and fan**: the Monitor GPU block and the GPU plate header on the card now show temperature, core and memory clocks, and fan speed. Values are read-only, via the driver’s own libraries — NVML for NVIDIA (`nvml.dll`) and ADL for AMD (`atiadlxx.dll`); the widget installs no drivers and changes nothing. The lines are hidden when the adapter does not report them (Intel integrated graphics).

## 2.0.7 — 2026-12-29

**RU**
- **Плашка «топ процессов»**: подсветка строки под курсором теперь отдельным лёгким слоем, как в таблицах «Процессов» и мониторинга, — список больше не перерисовывает строки на каждом движении мыши. На слабых ПК интерфейс стал отзывчивее.

**EN**
- **Top-processes plate**: the row hover highlight is now a separate lightweight layer, like in the Processes and monitor tables — the list no longer repaints its rows on every mouse move. The UI is more responsive on slow PCs.

## 2.0.6 — 2026-12-28

**RU**
- **Исправления, «Окружение»**: два пункта про поиск объединены в один — «Перезапустить меню «Пуск» и поиск» (перезапускает и службу поиска Windows, и процессы меню/поиска); у «Перестроить кэш значков и миниатюр» уточнено, чем он отличается от «Перезапустить Проводник». Всего действий теперь 32, в «Окружении» — 6.

**EN**
- **Fixes, Shell**: the two search actions are merged into one — “Restart the Start menu and search” (restarts both the Windows Search service and the Start/search processes); the “Rebuild icon and thumbnail caches” description now explains how it differs from “Restart Explorer”. Total actions are now 32, Shell has 6.

## 2.0.5 — 2026-12-28

**RU**
- **Самообновление**: создание ярлыка на рабочем столе вынесено в отдельный скрытый процесс с таймаутом 10 с; если `WScript.Shell` или перенаправленный рабочий стол (OneDrive, сетевая папка) зависли, установка продолжается и запускает новую версию, а в окне появляется предупреждение, что ярлык нужно создать вручную.
- **Исправления**: категории «Сеть» и «Интернет» объединены в одну категорию «Сеть» (11 действий); отдельной кнопки «Интернет» больше нет.

**EN**
- **Self-update**: desktop shortcut creation is moved to a separate hidden process with a 10-second timeout; if `WScript.Shell` or a redirected desktop folder (OneDrive, network share) hangs, the installation continues and starts the new version, and the window warns that the shortcut must be created manually.
- **Fixes**: the Network and Internet categories are merged into one “Network” category (11 actions); there is no separate “Internet” button anymore.

## 2.0.4 — 2026-12-28

**RU**
- **Быстрые исправления**: добавлены 10 действий (теперь 33); «Исправления» разбиты на категории отдельными кнопками со счётчиками: «Все», «Сеть», «Интернет», «Система», «Диски», «Память», «Окружение», «Звук и устройства». Ширины столбцов и автоширина запоминаются отдельно для каждой категории. Новые действия: сброс прокси браузеров, DNS к автоматическому, перезапуск DNS-клиента, сброс брандмауэра Windows, восстановление схем электропитания, автоматический файл подкачки, очистка кэша доставки обновлений и папки Temp, перезапуск меню «Пуск» и поиска, поиск изменений оборудования. У «Перезапустить Проводник» уточнено, что он помогает вернуть буфер обмена.
- **Автоширина столбцов**: двойной щелчок по границе заголовка подгоняет столбец по самому широкому значению, но не уже названия столбца. Работает в таблицах вкладок (История, автозагрузка, службы, журнал и др.), в «Процессах» и в блоке процессов «Мониторинга».
- **Убраны кнопки «Отчёт»**: кнопки и пункты отчётов удалены из «Ускорения», «Паспорта ПК», «Скрытых мест», «Игр» и палитры команд; отчёт после игры больше не создаётся. «Чёрный ящик» и отчёт «После обновления Windows» остались.

**EN**
- **Quick fixes**: 10 actions added (now 33); Fixes are split into categories shown as separate buttons with counters: All, Network, Internet, System, Disks, Memory, Shell, Sound and devices. Column widths and autofit are remembered separately for each category. New actions: reset browser proxy, DNS to automatic, restart DNS Client, reset Windows Firewall, restore default power plans, automatic page file, clear Delivery Optimization cache and Temp folder, restart Start menu and search, scan for hardware changes. “Restart Explorer” now mentions that it helps restore the clipboard.
- **Column autofit**: double-clicking a header border fits the column to its widest value, never narrower than the header. Works in tab tables (History, Startup, Services, Journal, etc.), in Processes and in the Monitor top-processes block.
- **Report buttons removed**: report buttons and menu items are gone from Boost, PC passport, Hidden places, Games and the command palette; the post-game report is no longer generated. The Black box and the “After Windows update” report remain.

## 2.0.3 — 2026-12-28

Три новые возможности: кто ест сеть, акцентные палитры и разбор скрытых мест автозапуска.

**RU**
- **Сеть по процессам на карточке**: клик по строке «Сеть» открывает плашку, в заголовке и шапке которой видно, какой процесс сейчас активнее всего в сети и с какой скоростью (учёт трафика по PID через ETW; при простое строка скрыта).
- **Акцентные палитры**: в «Настройки → Вид → Акцент» можно выбрать зелёный (как было), янтарный или голубой акцент поверх тёмной или светлой темы. Применяется после перезапуска.
- **Скрытые точки автозапуска**: у каждой записи с существующим файлом теперь та же оценка риска, что в «Автозагрузке» (расположение, подпись, компания и описание), с объяснением «Почему». Вместо текстового отчёта — окно со списком, фильтрами «Все / Подозрительные / Показать игнорируемые», кнопками «Игнорировать/Вернуть», «Копировать отчёт» и «Сохранить…». Игнорируемые записи хранятся в `hidden-ignore.txt` и исключаются из сводки проверок ПК.

**EN**
- **Per-process network on the card**: clicking the “Network” row opens the panel whose title and header show which process is currently the top talker and at what speed (per-PID byte accounting via ETW; hidden when idle).
- **Accent palettes**: Settings → Look → Accent offers Green (default), Amber or Blue over the Dark or Light theme. Applied after a restart.
- **Hidden startup locations**: every entry with an existing file now gets the same risk score as in Startup (location, signature, company and description) with a “Why” explanation. Instead of a text report there is a list window with “All / Suspicious / Show ignored” filters, “Ignore/Restore”, “Copy report” and “Save…”. Ignored entries live in `hidden-ignore.txt` and are excluded from the PC health summary.

## 2.0.2 — 2026-12-28

Доработка после аудита: подтверждение удаления и диагностика ошибок. Новых функций нет.

**RU**
- **Удаление программ**: в подтверждении показывается команда деинсталлятора (путь и аргументы); для записей пользователя (HKCU) — предупреждение, что такую запись может создать любая программа от вашего имени.
- **Журнал ошибок**: сбои вспомогательных операций (уборка опустевшей папки, обновление окна шредера, завершение процесса карантином) теперь пишутся в `error.log`, а не теряются; ошибки карантина — не чаще раза в 10 минут на правило.
- **Самообновление**: если `SysWidget.exe` в архиве не подписан издателем, диалог обновления предупреждает об этом, показывает SHA-256 архива и спрашивает подтверждение; окно установки выводит предупреждение, событие записывается в `error.log`. Недействительная подпись по-прежнему отменяет установку.

**EN**
- **Program removal**: the confirmation shows the uninstaller command (path and arguments); for per-user (HKCU) records it warns that any program can create such a record under your account.
- **Error log**: failures of auxiliary operations (removing an emptied folder, updating the shredder window, a quarantine kill) are now written to `error.log` instead of being swallowed; quarantine errors are logged at most once per 10 minutes per rule.
- **Self-update**: if the archive's `SysWidget.exe` is not signed by a publisher, the update dialog warns about it, shows the archive SHA-256 and asks for confirmation; the installer window prints a warning and the event is logged to `error.log`. An invalid signature still cancels the installation.

## 2.0.1 — 2026-12-28

Правки по аудиту кода: безопасность, надёжность и корректность. Новых функций нет.

**RU**
- **Запуск программ без лишних прав**: деинсталлятор в «Установленных программах» и установщик в «Точках и откате» открываются через проводник с обычными правами (UAC — только если программе нужны права); самообновление принимает только https-ссылки официального релиза GitHub и проверяет подпись exe, если он подписан; архив обновления может лежать с `SysWidget.exe` и в корне, и в папке `SysWidget`.
- **Удаление остатков**: если резервная копия реестра не создана, ключ или значение не удаляется; кавычка в пути ключа блокирует экспорт `reg.exe`; табуляция в имени не сдвигает поля служебных операций; защита путей учитывает короткие 8.3-имена.
- **Шредер**: файл открывается один раз и удаляется по открытому дескриптору; ссылки, точки повторного разбора и файлы с несколькими жёсткими ссылками отклоняются.
- **Надёжность**: вывод `sc`, `powercfg`, `netsh`, `schtasks` читается в фоне (настоящий таймаут, без взаимоблокировки); приостановка, приоритет и завершение процессов сверяют имя процесса; плашка «топ процессов» не завершает процессы защитных программ; WMI-коллекции освобождаются; разбор дат трафика устойчив к испорченному файлу.
- **Прочее**: экспорт CSV защищён от формул Excel; переходы поиска — только https; карантин из «Наблюдения» получает полный путь; кэши иконок, подписей и эффектов ограничены; дубликаты сравниваются по SHA-256 и времени изменения; релизная сборка (`build.ps1 -Release`) не содержит служебных `--*-test`; задача планировщика помечает запуск `--from-task` и перепроверяет права папки программы.

**EN**
- **Launching programs without extra rights**: the uninstaller in Installed programs and the installer in Checkpoints & undo open via Explorer with ordinary rights (UAC only when the program needs it); self-update accepts only https links to the official GitHub release and checks the exe signature if present; the update archive may have `SysWidget.exe` either at the root or inside the `SysWidget` folder.
- **Leftover cleanup**: if the registry backup could not be made, the key or value is not deleted; a quote in a key path blocks `reg.exe` export; tabs in names no longer shift internal operations; protected-path checks expand 8.3 short names.
- **Shredder**: the file is opened once and deleted via the open handle; links, reparse points and files with several hard links are rejected.
- **Reliability**: output of `sc`, `powercfg`, `netsh`, `schtasks` is read in the background (real timeout, no deadlock); suspend, priority and kill verify the process name; the top-processes panel does not end security product processes; WMI collections are disposed; traffic date parsing tolerates a damaged file.
- **Other**: CSV export is protected from Excel formulas; web search opens https only; quarantine from System watch receives the full path; icon, signature and effect caches are bounded; duplicates are compared by SHA-256 and modification time; the release build (`build.ps1 -Release`) contains no `--*-test` switches; the scheduled task marks its launch with `--from-task` and re-checks the program folder permissions.

## 2.0.0 — 2026-12-27

Первый выпуск SysWidget: лёгкий виджет для Windows 10/11 с открытым исходным кодом (GNU GPL v3) — мониторинг, порядок в автозагрузке, диагностика, очистка и ускорение без телеметрии и облака.

**RU**
- **Карточка и мониторинг**: ЦП, ОЗУ, диски (I/O, SMART, температура, износ, прогноз места), ГП, сеть и заряд периферии; графики, ядра с мини-графиками, топ процессов. Карточка масштабируется за уголок, любую строку можно скрыть. Две темы — «Тёмная» и «Светлая»; линии развёртки и свечение текста настраиваются.
- **Процессы**: риск и цифровая подпись, группы и дерево, трафик по процессам, приостановка, карантин, правила приоритета и лимитов, поиск в интернете, VirusTotal по SHA-256 (файл никуда не отправляется).
- **Запуск**: автозагрузка (реестр, папки, задачи, службы, скрытые места), отложенный запуск, службы, планировщик, мастер «Ускорить загрузку» (история загрузки Windows, пакетная задержка, отключение заметных записей, быстрый запуск).
- **Действия**: «Ускорение» с числовой оценкой 0–100, 23 быстрых исправления, «Игры» (чек-лист перед игрой, Game DVR / Game Mode / HAGS, профиль «Игра», тишина в полном экране, отчёт после игры), «Автопилот» (правила, профили, правила процессов, карантин), «Откат» (чекпоинты, наблюдение за системой и установкой, журнал обратимых изменений).
- **Диагностика**: журналы ошибок и BSOD, падающие программы и медленный запуск; 11 проверок «Состояние ПК», паспорт ПК, 17 проверок безопасности; здоровье дисков, «Занято на диске» с поиском дубликатов, очистка и глубокая очистка, шредер; обновления Windows, драйверов и программ через winget; установленные программы с удалением остатков, драйверы, USB-устройства, батарея, «Почему файл занят», «Чёрный ящик».
- **Сеть**: соединения TCP/UDP, лог «кто, когда и куда», DNS-запросы, адаптеры, соседи по сети, проверка сети, Wi-Fi с советом по каналу, блокировки в брандмауэре, захват трафика pktmon, тревоги о новых открытых TCP-портах.
- **История**: нагрузка по дням и часам (включая задержку диска, частоту ЦП, троттлинг и страничные ошибки), журнал тревог и действий.
- **Безопасность и приватность**: виджет всегда работает с правами администратора (из `Program Files` — без запросов UAC через задачу планировщика, из папки, доступной на запись, — с запросом UAC при каждом запуске); самообновление с GitHub проверяет SHA-256; никакой телеметрии и облака.
- **Прочее**: командная палитра Ctrl+K, перенос настроек `*.swpack`, безопасный режим `--safe`, русский и английский языки, самотесты из командной строки (`--core-test`, `--smoke-test` и др.).

**EN**
- **Card and monitoring**: CPU, RAM, disks (I/O, SMART, temperature, wear, space forecast), GPU, network and peripheral battery; charts, per-core mini-charts, top processes. The card resizes from the corner and any row can be hidden. Two themes — Dark and Light; scan lines and text glow are configurable.
- **Processes**: risk and digital signature, groups and tree, per-process traffic, suspend, quarantine, priority and limit rules, web search, VirusTotal by SHA-256 (the file is never uploaded).
- **Startup**: startup entries (registry, folders, tasks, services, hidden places), delayed start, services, scheduler, “Speed up boot” wizard (Windows boot history, batch delays, disabling noticeable entries, Fast Startup).
- **Actions**: Boost with a numeric 0–100 score, 23 quick fixes, Games (before-playing checklist, Game DVR / Game Mode / HAGS, Game profile, quiet in fullscreen, post-game report), Autopilot (rules, profiles, program rules, quarantine), Undo (checkpoints, system and install watch, reversible changes journal).
- **Diagnostics**: error logs and BSODs, failing programs and slow boot; 11 PC health checks, PC passport, 17 security checks; disk health, disk usage with duplicate finder, disk and deep cleanup, shredder; Windows, driver and app updates via winget; installed programs with leftover cleanup, drivers, USB devices, battery, “Why is this file busy”, “Black box”.
- **Network**: TCP/UDP connections, “who, when, where” log, DNS queries, adapters, LAN neighbors, network check, Wi-Fi with channel advice, firewall blocks, pktmon traffic capture, alerts about new listening TCP ports.
- **History**: load by day and hour (including disk latency, CPU frequency, throttling and page faults), journal of alerts and user actions.
- **Security and privacy**: the widget always runs as administrator (from `Program Files` without UAC prompts via a scheduled task, from a writable folder with a UAC prompt on each start); GitHub self-update verifies SHA-256; no telemetry or cloud.
- **Other**: command palette Ctrl+K, settings transfer `*.swpack`, safe mode `--safe`, Russian and English UI, command-line self-tests (`--core-test`, `--smoke-test`, etc.).
