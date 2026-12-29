# Changelog / История изменений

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
