# Changelog / История изменений

## 1.1.2 — 2026-12-26

Обновление программ из режима администратора, размер карточки за уголок, ярлык при самообновлении.

**RU**
- **Обновление программ через виджет в режиме администратора**: окно winget теперь открывается с обычными правами пользователя (через проводник, `explorer.exe`), поэтому MSI-пакеты, установленные в пользовательской области (GitHub CLI и подобные), больше не падают с ошибкой «Запрошенная операция не разрешена из контекста администратора для пакетов, установленных в пользовательской области». Пакеты для всей машины winget по-прежнему ставит сам с запросом UAC.
- **Самообновление и ярлык на рабочем столе**: если ярлык уже есть, окно обновления по умолчанию перенацеливает его на выбранную папку установки (раньше после установки в другую папку ярлык оставался на старой копии).
- **Размер карточки за уголок**: в правом нижнем углу карточки появилась ручка — потяните за неё, и карточка плавно масштабируется (60–125 %, шаг 1 %); масштаб сохраняется в `state.json`. Ручка масштабируется вместе с карточкой и не перекрывает кнопку настроек. Чипы «Масштаб» в настройках по-прежнему 90–125 %.

**EN**
- **Updating apps from the widget in administrator mode**: the winget window now opens with the standard user token (through Explorer, `explorer.exe`), so MSI packages installed per-user (GitHub CLI and the like) no longer fail with “The requested operation is not allowed from an elevated context for per-user packages”. Machine-wide packages are still installed by winget itself with a UAC prompt.
- **Self-update and the desktop shortcut**: when the shortcut already exists, the update dialog now re-points it to the chosen install folder by default (previously, installing to another folder left the shortcut on the old copy).
- **Card resize by the corner**: a grip in the bottom-right corner of the card smoothly scales it (60–125%, 1% steps); the scale is saved to `state.json`. The grip scales with the card and does not overlap the settings button. The “Scale” chips in Settings remain 90–125%.

## 1.1.1 — 2026-12-24

Исправления и проверки после 1.1.0.

**RU**
- «Освободить память процесса» больше не трогает антивирусы и защищённые системные процессы (самозащита KES считала это атакой).
- Веб-панель при смене адреса сети (DHCP, переключение Wi-Fi/кабель) сама перепривязывается к новым приватным адресам LAN.
- Подсветка строк: синхронизация с кадром работает только пока мышь движется (отключается через 250 мс без движения) — курсор, лежащий над таблицей, больше не держит непрерывную отрисовку (замер: +0,69 % → +0,09 % всех ядер).
- Сериализация истории ускорена примерно вдвое (полное кольцо 2880 минут: 25,6 → 13,1 мс), формат файла не изменился.
- Самотесты: `--update-test` (последний релиз с GitHub, проверка `.sha256`, запуск установки), `--uninstall-test` (скрипт удаления на dummy-папках с junction), `--perf-test` научился замерять чтение и сериализацию истории.
- Документы: README/руководство — веб-панель только на приватных адресах LAN, режим администратора только для установленной в Program Files версии, архив Хронографа — двое суток.

**EN**
- “Free process memory” now skips antivirus and protected system processes (KES self-defense treated it as an attack).
- The web panel re-binds to the current private LAN addresses when the network address changes (DHCP, Wi-Fi/cable switch).
- Row highlight: frame sync runs only while the mouse moves (disengages after 250 ms idle), so a resting cursor over a table no longer keeps continuous rendering (+0.69% → +0.09% of all cores).
- History serialization is about twice as fast (full 2880-minute ring: 25.6 → 13.1 ms); the file format is unchanged.
- Self-tests: `--update-test` (latest GitHub release, `.sha256` check, install launch), `--uninstall-test` (uninstall script on dummy folders with a junction), `--perf-test` now also measures history load and serialization.
- Docs: README/user guide — web panel on private LAN addresses only, administrator mode for the Program Files installation only, Timeline archive keeps two days.

## 1.1.0 — 2026-12-24

Исправления по итогам аудита кода и подсветка строк под курсором.

**RU**
- **Безопасность помощника**: подключение к каналу принимается только от процесса виджета, запустившего помощника (PID и путь к exe); для записи и удаления параметров реестра через помощника — белый список; имя службы в `SCMODE` и путь задачи в `TASKDELAY` проверяются по формату. Исправлено падение на `err.Length` после успешной записи (три места).
- **Очистка остатков программ**: папка по одному слову из названия больше не ищет «Документы\2024» и «Program Files\Python»; лаунчеры и общие корни (Steam, Epic, GOG, Program Files…) не считаются папкой программы; общие компоненты (VC++, .NET, DirectX, WebView2) по умолчанию не отмечены.
- **Зависания**: проход проверки защищён от повторного входа (таймер и «Проверить сейчас» не идут одновременно); перезапуск не дублируется.
- **Привилегии**: задача администратора не создаётся для exe из доступной на запись папки (подробная причина в окне); правило «запустить программу» и перезапуск зависших программ из режима администратора запускают программы без прав (через проводник); самообновление требует контрольную сумму SHA-256 и проверяет её повторно перед распаковкой, скрипт установки передаётся в PowerShell в кодированном виде.
- **Данные**: `AtomicFile` сбрасывает данные на диск и не удаляет оригинал при сбое; неполные чекпоинты помечаются и не участвуют в «Откатить всё» (не отключают всю автозагрузку и задачи `\Microsoft\`); перед удалением дубликата проверяется наличие оригинала, а слишком большой для корзины файл не удаляется молча навсегда; отложенные ярлыки из «Автозагрузки» больше не теряют аргументы; архив нагрузки и регламент не перезаписываются пустыми, если чтение файла не удалось.
- **«Игры»**: Game Mode и Game DVR после игры возвращаются точно к прежним значениям; состояние профиля «Игра» сохраняется в `gameprofile.txt` и откатывается после сбоя или перезапуска виджета; правило «включить профиль» больше не выключает уже активный профиль при повторном срабатывании; «Фон — ниже приоритет» не трогает игру (полноэкранные окна и текущая игра), а после выхода из профиля приоритеты возвращаются без гонки с фоновым потоком; Alt+Tab не выключает профиль и не обрывает отчёт после игры (задержка 2 с).
- **Сеть, Android, подписи**: результат проверки подписи привязан к размеру и времени изменения файла (подменённый exe проверяется заново), каталоги Windows проверяются по SHA-256, затем по SHA-1; Wi-Fi обновляется пассивно (активное сканирование — по кнопке и при открытии), каналы 5 и 6 ГГц считаются по диапазонам, для 6 ГГц есть совет по каналам; размеры приложений Android читаются из разных форматов `dumpsys diskstats`; ошибка adb больше не показывает все приложения «отключёнными»; имена пакетов проверяются перед передачей в `adb shell`; команды Android ограничены по времени и прерываются при ошибке; трассировка показывает реальное время до промежуточных узлов; у поиска устройств Android есть защита от повторного нажатия.
- **Мелочи**: веб-панель слушает только частные адреса локальной сети; деинсталлятор удаляет данные без перехода по junction/symlink; тревоги и инциденты не «замерзают» при переводе часов назад, активный при закрытии инцидент сохраняется с реальной длительностью; «Хронограф» хранит двое суток, поэтому «Сравнить со вчера» считает весь период; исправлено сравнение путей без границы папки (C:\Windows и C:\WindowsTools), опечатка `syswidget` и завышенное среднее ЦП фоновых программ в отчёте после игры.
- **Подсветка строк**: подсветка в таблицах и плашках процессов синхронизирована с кадром и не отстаёт от указателя при быстром движении мыши.

**EN**
- **Helper security**: the helper pipe accepts only the widget process that started it (PID and exe path); privileged registry writes/deletes use a whitelist; `SCMODE` service names and `TASKDELAY` task paths are validated. Fixed the null `err.Length` crash after a successful write (three places).
- **Leftover cleanup**: single-word name matching no longer flags “Documents\2024” or “Program Files\Python”; launchers and shared roots (Steam, Epic, GOG, Program Files…) are not treated as a program folder; shared components (VC++, .NET, DirectX, WebView2) are unchecked by default.
- **Hangs**: the hang scan is single-entry (timer and “Check now” no longer overlap); restarts are not duplicated.
- **Privileges**: the administrator task is not created for an exe in a user-writable folder (with a clear explanation); “run program” actions and hang restarts from administrator mode start programs without elevation (via Explorer); self-update requires SHA-256 and re-checks it before unpacking, and the install script is passed to PowerShell encoded.
- **Data**: `AtomicFile` flushes to disk and never deletes the original on failure; incomplete checkpoints are marked and skipped by “Restore all”; duplicate removal checks that the original still exists and refuses files too large for the Recycle Bin instead of deleting them permanently; delayed startup shortcuts keep their arguments; the load archive and maintenance schedule are not overwritten if reading failed.
- **Games**: Game Mode and Game DVR are restored to their exact previous values; the Game profile state is persisted in `gameprofile.txt` and rolled back after a crash or restart; a “profile” rule no longer toggles an already active profile off; “Lower background priority” skips the game (fullscreen windows and the tracked game) and restores priorities without a race; Alt+Tab no longer ends the profile or the post-game report (2 s delay).
- **Network, Android, signatures**: signature results are tied to file size and modification time; Windows catalogs are checked by SHA-256 then SHA-1; Wi-Fi refresh is passive (active scan only on button/open), 5/6 GHz channels are range-checked and 6 GHz gets channel advice; Android app sizes parse multiple `dumpsys diskstats` formats; adb errors no longer mark every app “disabled”; package names are validated before `adb shell`; Android commands have time limits and abort on error; traceroute reports real RTT for intermediate hops; network device search cannot be started twice.
- **Minor**: the web panel listens only on private LAN addresses; the uninstaller does not follow junctions/symlinks; alerts and incidents no longer freeze when the clock is turned back, and an incident active at shutdown keeps its real duration; the Timeline keeps two days so “Compare with yesterday” covers the whole period; fixed prefix path comparison (C:\Windows vs C:\WindowsTools), the `syswidget` typo and the inflated background CPU average in the post-game report.
- **Row highlight**: hover highlight in tables and process panels is synced with rendering and no longer lags behind fast pointer movement.

## 1.0.0 — 2026-12-23

Первый выпуск открытого проекта SysWidget под GNU GPL v3. / First release of the open-source SysWidget project under GNU GPL v3.

**RU**
- **Карточка на рабочем столе**: живые значения ОЗУ, ЦП, каждого диска, ГП, сети и заряда мыши, клавиатуры и наушников; любую строку можно скрыть, клик по строке — топ процессов и завершение с подтверждением.
- **Мониторинг**: ЦП и ГП с графиками, ядра с мини-графиками, ОЗУ с производителем и частотой, диски с I/O, SMART и прогнозом места, сеть и топ процессов. Три темы: «Терминал» (зелёный, янтарный или белый «фосфор»), «Консоль» и «Консоль светлая»; русский и английский языки.
- **Процессы и зависания**: риск и цифровая подпись, группы и дерево, трафик по процессам, приостановка, карантин, правила приоритета и лимитов, «Найти в интернете», VirusTotal по SHA-256 (файл не отправляется); перезапуск зависших программ, автоперезапуск и тишина в полном экране.
- **Запуск**: автозагрузка (реестр, папки, задачи, службы), службы, планировщик, отчёт «Скрытые места…» (IFEO, AppInit_DLLs, Winlogon, WMI-подписки, RunOnce, надстройки Проводника). **Мастер «Ускорить загрузку»**: история времени загрузки Windows, пакетное отложенное включение программ, задач и служб, отключение заметных записей и обратимое переключение быстрого запуска.
- **Действия**: «Разгон» с оценкой ПК 0–100 и кнопкой «Ускорить ПК»; вкладка **«Игры»** — чек-лист «Перед игрой», переключатели Game DVR / Game Mode / HAGS, профиль «Игра» и отчёт после игры; **«Правила»** — автоматизация «условие → действие» и профили «Работа», «Игра», «Тишина», «Экономия»; **«Обслуживание»** — регламент, сводка за сутки и дайджест за неделю; **«Точки и откат»** — чекпоинты, наблюдение за системой и установкой и журнал обратимых изменений.
- **Диагностика**: журналы ошибок и предупреждений, синие экраны и сбои, падающие программы, медленный запуск; паспорт ПК с HTML/текстовым отчётом и скрытием личных данных; 17 проверок безопасности; обновления Windows, драйверов и программ; здоровье дисков; USB и устройства; «Почему файл занят»; 23 быстрых исправления.
- **Очистка и приватность**: очистка диска с подсчётом и подтверждением; выключенные по умолчанию безвозвратные категории — история и куки браузеров, недавние документы и пути, Jump List, буфер обмена, список последних программ, корзина; глубокая очистка (WinSxS, старые точки восстановления, Windows.old); **шредер** для безвозвратного удаления файлов (перезапись, переименование, удаление); «Чёрный ящик», установленные программы, «Занято на диске» и поиск дубликатов.
- **Сеть**: соединения TCP/UDP, журнал «кто, когда и куда», DNS-запросы по процессам, адаптеры, устройства в локальной сети, проверка сети (ping, трассировка, порт, DNS), Wi-Fi с советом по каналу, блокировка в брандмауэре и локальная веб-панель для телефона (только по ссылке с токеном, без облака и управления).
- **История и Android**: нагрузка по дням и часам, Хронограф от 5 минут до 24 часов с аномалиями, инцидентами и сравнением «вчера / сегодня»; подключение к Android-устройствам по Wi-Fi через ADB без кабеля и драйверов.
- **Удобство**: командная палитра Ctrl+K, «Чёрный ящик» Ctrl+Alt+B, перенос настроек `*.swpack`, самообновление с GitHub, безопасный режим `--safe`, самотесты из командной строки (`--core-test`, `--privacy-test`, `--box-test`, `--care-test`, `--web-test`, `--smoke-test` и др.).
- **Приватность и открытость**: без телеметрии, аккаунтов и облака; сеть используется только по действию пользователя; исходный код открыт под **GNU GPL v3 (GPL-3.0-or-later)**.

**EN**
- **Desktop card**: live RAM, CPU, every disk, GPU, network and wireless mouse/keyboard/headphone battery; any row can be hidden, clicking a row shows the top processes and lets you end one after confirmation.
- **Monitoring**: CPU and GPU charts, per-core mini-charts, RAM maker and speed, disks with I/O, SMART and a space forecast, network and top processes. Three themes: “Terminal” (green, amber or white phosphor), “Console” and “Console light”; Russian and English UI.
- **Processes and hangs**: risk and digital signature, groups and tree, per-process traffic, suspend, quarantine, priority and limit rules, “Search the web”, VirusTotal by SHA-256 (the file is never uploaded); restart hung apps, auto-restart and quiet in fullscreen.
- **Startup**: startup entries (registry, folders, tasks, services), services, scheduler, the read-only “Hidden places…” report (IFEO, AppInit_DLLs, Winlogon, WMI subscriptions, RunOnce, Explorer add-ons). **“Speed up boot” wizard**: Windows boot-time history, batch delayed start for programs, tasks and services, disabling noticeable entries and a reversible Fast Startup switch.
- **Actions**: **Tune-up** with a 0–100 PC score and “Boost PC”; **Games** tab — “Before playing” checklist, Game DVR / Game Mode / HAGS switches, Game profile and post-game report; **Rules** — “condition → action” automation and Work / Game / Quiet / Economy profiles; **Maintenance** — care schedule, daily brief and weekly digest; **Checkpoints & undo** — checkpoints, system and install watch, and the journal of reversible changes.
- **Diagnostics**: error and warning logs, blue screens and crashes, failing programs, slow boot; PC passport with an HTML/text report and hidden personal data; 17 security checks; Windows, driver and app updates; disk health; USB and devices; “Why is this file busy”; 23 quick fixes.
- **Cleanup and privacy**: disk cleanup with counting and confirmation; opt-in irreversible categories — browser history and cookies, recent documents and paths, Jump Lists, clipboard, recent programs list, Recycle Bin; deep cleanup (WinSxS, old restore points, Windows.old); **shredder** for permanent file deletion (overwrite, rename, delete); “Black box”, installed programs, “Disk usage” and duplicate finder.
- **Network**: TCP/UDP connections, “who, when and where” log, per-process DNS queries, adapters, LAN devices, network checks (ping, traceroute, port, DNS), Wi-Fi with channel advice, firewall blocks and a local web panel for your phone (only via a link with a token, no cloud and no remote control).
- **History and Android**: load by day and hour, Timeline from 5 minutes to 24 hours with anomalies, incidents and today-vs-yesterday comparison; connection to Android devices over Wi-Fi via ADB without cables or drivers.
- **Convenience**: Ctrl+K command palette, Ctrl+Alt+B “Black box” capture, one-file settings transfer `*.swpack`, GitHub self-update, safe mode `--safe`, command-line self-tests (`--core-test`, `--privacy-test`, `--box-test`, `--care-test`, `--web-test`, `--smoke-test`, etc.).
- **Privacy and openness**: no telemetry, accounts or cloud; the network is used only on user action; source code is open under **GNU GPL v3 (GPL-3.0-or-later)**.
