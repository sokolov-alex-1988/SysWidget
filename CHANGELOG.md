# Changelog / История изменений

## 1.0.1 — 2026-12-09

Исправления и оптимизации; вкладка «Android». / Fixes and optimisations; the “Android” tab.

**RU**
- Защита процессов антивирусов/EDR и системных: топ-процессы больше не предлагают их завершение, правила и карантин не применяются к ним даже при старом или вручную добавленном правиле, замер процессов не открывает защищённые процессы (меньше записей самозащиты KES).
- Строка состояния показывает фактический режим прав: «администратор» — только когда права действительно есть.
- История нагрузки пишется в фоне (текст собирается в UI-потоке), интерфейс реже подёргивается; WMI-коллекция в паспорте ПК освобождается.
- Оптимизации: при скрытой карточке не обновляются её текст, шкалы и подсказки (трей, тревоги и история — всегда); ядра, частоты и GPU по процессам читаются только когда открыт мониторинг/плашка или идёт «Чёрный ящик»; буфер PDH переиспользуется, в секундном тике меньше аллокаций (`EnsureDisks`, подсказки, список подозрений, сеть). A/B в одинаковых условиях: ≈0,27 % → ≈0,16–0,19 % всех ядер (−35 %).
- Удалён мёртвый код: неиспользуемые `TrimFreed`/`TrimActive` (Sampler), `DashboardOpen` (WidgetDash), `Widget.Scale`, `FwBlock.IsBlocked` и `NetLog.DomainOf`; мёртвые ветки `Theme.Terminal` в отрисовке (41 место) свернуты. Поведение не изменилось.
- **Вкладка «Android»**: подключение к телефону, телевизору и приставке по Wi-Fi через отладку по сети (ADB), без кабеля и драйверов. Ввод адреса (порт 5555 подставляется сам), поиск в локальной сети (mDNS и открытый порт 5555), несколько устройств, автопереподключение сохранённых. ADB — официальные platform-tools: скачиваются с сайта Google по кнопке, проверяются по контрольной сумме, локальный сервер работает на порту 5038.
- Приложения устройства: тип, состояние, размер и кэш; очистка кэша всех приложений, очистка фоновой памяти, остановка, отключение и включение, удаление для текущего пользователя и восстановление. Предустановленные удаляются обратимо; системный интерфейс, настройки, установщик, лаунчер и клавиатура защищены. Root не нужен.

**EN**
- Antivirus/EDR and system processes are protected: the top-process panel no longer offers to end them, rules and quarantine do not apply to them even with an old or hand-added rule, and process sampling does not open protected processes (fewer KES self-defence entries).
- The status bar shows the actual rights mode: “administrator” only when the rights are really present.
- Load history is written in the background (the text is built on the UI thread), so the UI jitters less; the WMI collection in the PC passport is disposed.
- Optimisations: a hidden card no longer updates its text, bars and tooltips (tray, alerts and history always run); per-core load, frequencies and per-process GPU are read only while the monitor/panel is open or the Black Box is recording; the PDH buffer is reused and the per-second tick allocates less (`EnsureDisks`, tooltips, suspect list, network). Same-conditions A/B: ≈0.27 % → ≈0.16–0.19 % of all cores (−35 %).
- Dead code removed: unused `TrimFreed`/`TrimActive` (Sampler), `DashboardOpen` (WidgetDash), `Widget.Scale`, `FwBlock.IsBlocked` and `NetLog.DomainOf`; dead `Theme.Terminal` rendering branches (41 sites) collapsed. No behaviour change.
- **“Android” tab**: connect to a phone, TV or TV box over Wi-Fi through network debugging (ADB), with no cable and no drivers. Address entry (port 5555 added automatically), local network discovery (mDNS and open port 5555), multiple devices, reconnection of saved ones. ADB is the official platform-tools: downloaded from Google's site by a button, verified by checksum, with the local server on port 5038.
- Device apps: type, state, size and cache; clear the cache of all apps, free background memory, stop, disable and enable, remove for the current user and restore. Preinstalled apps are removed reversibly; system UI, settings, installer, launcher and keyboard are protected. Root is not required.

## 1.0.0 — 2026-12-08

Первый выпуск. / First release.

**RU**
- **Виджет для Windows с характером**: всё оформление — один «Терминал»: моноширинный шрифт, острые углы, двойные рамки блоков с заголовком на рамке, пометки `[ OK ]` / `[WARN]` / `[FAIL]`, шкала проверок `[█████░]`, строки-графики из блочных символов ▁▂▃▄▅▆▇█, мигающий курсор в строке «что нагружает ПК», инверсные активные вкладки. Цвет свечения на выбор — зелёный, янтарный (P3) или белый (P4); яркость, линии развёртки, свечение текста и виньетка настраиваются.
- **Карточка**: ОЗУ, ЦП, каждый диск, ГП, сеть и периферия (заряд мыши, клавиатуры, наушников); любую строку можно скрыть. Клик по строке — «топ процессов», завершение с подтверждением. Кнопки «⚡» (освободить память, только когда её действительно мало), «▦» (окно мониторинга) и «⚙» (настройки). Ctrl+Alt+W — показать или спрятать.
- **Окно мониторинга** — шесть разделов (Ctrl+1 … Ctrl+6): «Мониторинг», «Процессы», «Запуск» (автозагрузка, службы, планировщик, драйверы), «Сеть», «История» (нагрузка, тревоги и действия), «Диагностика» (журналы, состояние ПК, инструменты). Состояние ПК с семью проверками, план питания, блок «Сейчас грузят», фраза «почему тормозит» с меню «Разобраться». Таблицы: сортировка, независимые столбцы, экспорт в CSV и буфер обмена.
- **Процессы**: риск и цифровая подпись, группы и дерево, трафик по процессам (режим администратора), приостановка, карантин по полному пути файла, правила (приоритет «навсегда», лимиты ЦП и ОЗУ с действием). Процессы защитных программ (Kaspersky, Microsoft Defender, ESET и других) виджет не трогает: завершение, приостановка, приоритет, правила и карантин для них закрыты с объяснением причины — самозащита антивируса не считает обращения виджета подозрительными и не пишет в свой журнал блокировки.
- **Запуск**: автозагрузка (реестр, папки, задачи, службы; отключение, отложенный запуск, снимок и откат, тревога о новых записях), службы, планировщик, драйверы с проверкой подписи.
- **Сеть**: соединения TCP и UDP, журнал «кто, когда и куда» и DNS-запросы (ETW, режим администратора), адаптеры, устройства в локальной сети, проверка сети (ping с графиком, трассировка, порт, DNS), Wi-Fi с советом по каналу, блокировки брандмауэра.
- **Диагностика**: журналы ошибок и синих экранов, падающие программы, медленный запуск; паспорт ПК с отчётом в HTML/текст и скрытием личных данных, проверка безопасности по 13 пунктам, обновления Windows и программ (winget), здоровье дисков с прогнозом, USB и устройства; «Почему файл занят», 11 быстрых исправлений, очистка диска с корзиной и глубокой очисткой (WinSxS, точки восстановления, Windows.old), «Чёрный ящик», установленные программы, «Что изменилось», «Занято на диске».
- **Оповещения**: перегрузка, мало места, низкий заряд периферии, лимит трафика, новые записи автозагрузки, сработавшие правила; тихие часы; живой значок в трее.
- **Режим администратора** (необязательный): одна задача планировщика, дальше без запросов UAC. Без него виджет полностью работоспособен.
- Без драйверов и установки, портативный режим (`portable.flag`), без телеметрии, русский и английский языки.

**EN**
- **A Windows widget with a character**: the whole look is one “Terminal” — monospaced font, sharp corners, double block frames with the title on the frame, `[ OK ]` / `[WARN]` / `[FAIL]` marks, a check bar `[█████░]`, bar-line charts made of ▁▂▃▄▅▆▇█, a blinking cursor in the “what loads the PC” line, inverted active tabs. Phosphor colour of your choice — green, amber (P3) or white (P4); brightness, scan lines, text glow and vignette are adjustable.
- **Card**: RAM, CPU, every disk, GPU, network and peripherals (mouse, keyboard, headphones battery); any row can be hidden. A click on a row shows the top processes, ending one takes a confirmation. Buttons “⚡” (release memory, only when it is really low), “▦” (monitoring window) and “⚙” (settings). Ctrl+Alt+W shows or hides the card.
- **Monitoring window** — six sections (Ctrl+1 … Ctrl+6): “Monitor”, “Processes”, “Startup” (startup entries, services, scheduler, drivers), “Network”, “History” (load, alerts and actions), “Diagnostics” (logs, PC state, tools). PC health with seven checks, the power plan, the “Busiest now” block, a “why is it slow” sentence with a “Fix it” menu. Tables: sorting, independent columns, export to CSV and the clipboard.
- **Processes**: risk and digital signature, groups and tree, per-process traffic (administrator mode), suspend, quarantine by the full file path, rules (permanent priority, CPU and RAM limits with an action). Processes of security products (Kaspersky, Microsoft Defender, ESET and others) are left alone: ending, suspending, priority, rules and quarantine are blocked for them with an explanation — the antivirus self-defence no longer treats the widget's calls as suspicious and does not log blocks.
- **Startup**: startup entries (registry, folders, tasks, services; disable, delayed start, snapshot and rollback, alert on new entries), services, scheduler, drivers with a signature check.
- **Network**: TCP and UDP connections, the “who, when and where” log and DNS queries (ETW, administrator mode), adapters, devices on the local network, network check (ping with a chart, trace route, port, DNS), Wi-Fi with channel advice, firewall blocking.
- **Diagnostics**: logs of errors and blue screens, failing programs, slow startup; PC passport with an HTML/text report and hiding of personal data, a 13-point security check, Windows and app updates (winget), disk health with a forecast, USB and devices; “Why a file is busy”, 11 quick fixes, disk cleanup with the Recycle Bin and deep cleanup (WinSxS, restore points, Windows.old), “Black box”, installed programs, “What changed”, “Disk usage”.
- **Alerts**: overload, low disk space, low peripheral battery, traffic limit, new startup entries, triggered rules; quiet hours; a live tray icon.
- **Administrator mode** (optional): one Task Scheduler task, then no UAC prompts. Without it the widget remains fully usable.
- No drivers and no installation, portable mode (`portable.flag`), no telemetry, Russian and English.
