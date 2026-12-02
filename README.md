# SysWidget

**[Русский](#русский) · [English](#english)**

---

## Русский

**SysWidget** — компактный виджет для Windows. Маленькая карточка на экране показывает, сколько заняли оперативная память, процессор, диски, видеокарта и сеть, а также заряд мыши, клавиатуры и наушников. По кнопке «▦» открывается окно мониторинга: процессы, службы, автозагрузка, сеть, драйверы, история нагрузки и планировщик заданий. Не требует установки, драйверов и прав администратора.

### Что умеет

- **Карточка**: живые значения ОЗУ, ЦП, каждого диска, ГП, сети и периферии. Любую строку можно скрыть. Клик по строке покажет «топ процессов»: кто грузит систему, его можно завершить (с подтверждением).
- **Окно мониторинга** (10 вкладок, Ctrl+1 … Ctrl+0):

| Вкладка | Что даёт |
|---|---|
| Мониторинг | Общая картина: состояние ПК (7 проверок), графики за 1 мин, 10 мин, 1 ч, 24 ч, события Windows, журнал тревог, фраза «почему тормозит» с кнопкой «Закрыть» |
| Процессы | Риск и цифровая подпись, группы и дерево, трафик по процессам, карантин, правила (приоритет «навсегда», лимиты ЦП и ОЗУ) |
| Службы | Запуск, остановка, тип запуска (службы, без которых Windows не работает, защищены) |
| Автозагрузка | Реестр, папки, задачи, службы; отключить, отложить запуск, снимок и откат, тревога о новых записях |
| Лог | Тревоги, ваши действия, карантин, правила |
| Сеть | Все соединения TCP и UDP с процессами, закрыть соединение, определить имя хоста; журнал «кто, когда и куда» с объёмом и именем сервера и журнал запросов DNS (режим администратора); скорость и график по каждому адаптеру; устройства в локальной сети (ARP, производитель по MAC); диагностика: ping с графиком задержки и потерь, трассировка, проверка порта, поиск в DNS |
| Драйверы | Список с проверкой подписи (только просмотр) |
| История | Нагрузка по дням и часам, прогноз «места на диске хватит на N дней» |
| Планировщик | Все задачи Windows: запустить, остановить, включить, отключить |
| Диагностика | События Windows (ошибки и предупреждения без дублей, с пояснениями), сбои и синие экраны (BSOD, мини-дампы), падающие программы, что тормозило запуск и выключение Windows; паспорт ПК (железо, система, диски, сеть) с отчётом в HTML/текст и скрытием личных данных; проверка безопасности (брандмауэр, антивирус, обновления, UAC, Secure Boot, TPM, BitLocker, RDP и др.); «Кто держит файл» (какая программа не даёт удалить или переименовать файл или папку); исправления в один клик с подтверждением (сброс DNS и Winsock, sfc, DISM, проверка диска и памяти, перезапуск Проводника и печати); «Что изменилось» (снимок программ, служб, задач и автозапуска и сравнение с ним); «Диски» (состояние дисков, место и прогноз, ошибки диска в журнале, точки восстановления); «Что занимает место» (самые большие папки и файлы); «USB и устройства» (подключено сейчас, устройства с ошибками, история накопителей) |

  Любую таблицу можно сохранить в CSV или скопировать в Excel.
- **Освобождение памяти** («⚡»): работает, только когда памяти действительно мало, и трогает только простаивающие фоновые программы.
- **Оповещения**: перегрузка, мало места на диске, низкий заряд периферии, лимит трафика, новые записи автозагрузки; тихие часы; живой значок в трее.
- **Диагностика** в настройках: очистка временных файлов, крупные папки, события Windows, проверка обновлений.
- Темы: тёмная Kanagawa Wave и светлая Kanagawa Lotus. Языки: русский и английский.

### Требования

- Windows 10 (1903 и новее) или Windows 11, .NET Framework 4.8 (уже есть в них).
- Права администратора **не обязательны**, драйверы **не нужны**. По желанию включается «Режим администратора» (Настройки → Система): один раз с запросом UAC, дальше без вопросов. С ним доступны трафик по процессам, закрытие соединений, управление чужими процессами, службами и задачами, температура и износ SSD.

### Запуск

1. Скачайте `SysWidget-1.1.0-portable.zip` из раздела Releases и распакуйте в папку, доступную вам на запись (не в `Program Files`).
2. Запустите `SysWidget.exe`. Если Windows пишет «Windows защитила ваш компьютер», нажмите «Подробнее» → «Выполнить всё равно»: это обычное предупреждение для файла без цифровой подписи.

Горячие клавиши: Ctrl+Alt+W — показать или спрятать карточку; в окне мониторинга Ctrl+1 … Ctrl+0 — вкладки, F5 — обновить, Ctrl+S — сохранить таблицу в CSV, Esc — закрыть окно.
Подробное описание — в файле [`КАК ЗАПУСТИТЬ.txt`](КАК%20ЗАПУСТИТЬ.txt).

### Приватность

Программа не имеет телеметрии и не отправляет ваши данные. Сеть используется только по вашему действию: проверка обновлений в настройках (через штатные Windows Update и winget), пинг узла, если вы сами задали его в `net.json`, и поиск имени хоста по кнопке «Определить имя» (запрос к вашему DNS-серверу). Настройки и история лежат у вас: `%LOCALAPPDATA%\SysWidget` (или рядом с exe в переносном режиме). Папку можно удалить в любой момент.

### Лицензия

Бесплатная программа (freeware), все права защищены. Её можно бесплатно использовать для личных и некоммерческих целей и распространять в неизменённом виде. Нельзя изменять, дизассемблировать, продавать и использовать в коммерческих целях. Исходный код закрыт. Полный текст — в файле [LICENSE](LICENSE). © 2026 Aleksey Sokolov.

---

## English

**SysWidget** is a compact Windows widget. A small on-screen card shows how much RAM, CPU, disks, GPU and network are in use, plus the battery level of your mouse, keyboard and headphones. The “▦” button opens a monitoring window: processes, services, startup, network, drivers, load history and Task Scheduler. It needs no installation, no drivers and no administrator rights.

### Features

- **Card**: live RAM, CPU, every disk, GPU, network and peripherals. Any row can be hidden. Click a row to see the top processes: who loads the system, with a confirmed “End”.
- **Monitoring window** (10 tabs, Ctrl+1 … Ctrl+0):

| Tab | What it gives |
|---|---|
| Monitor | The whole picture: PC health (7 checks), charts for 1 min, 10 min, 1 h, 24 h, Windows events, alert log, a “why is it slow” sentence with a “Close” button |
| Processes | Risk and digital signature, groups and tree, per-process traffic, quarantine, rules (permanent priority, CPU and RAM limits) |
| Services | Start, stop, startup type (services Windows cannot work without are protected) |
| Startup | Registry, folders, tasks, services; disable, delay start, snapshot and rollback, alert on new entries |
| Log | Alerts, your actions, quarantine, rules |
| Network | All TCP and UDP connections with processes, close a connection, resolve a host name; a “who, when and where” log with volumes and server names, and a DNS query log (administrator mode); speed and a chart per adapter; devices on the local network (ARP, vendor by MAC); diagnostics: ping with a latency and loss chart, trace route, port check, DNS lookup |
| Drivers | A list with signature check (view only) |
| History | Load by day and hour, forecast “disk space lasts N days” |
| Scheduler | All Windows tasks: run, stop, enable, disable |
| Diagnostics | Windows events (errors and warnings without duplicates, with explanations), crashes and blue screens (BSOD, mini dumps), failing programs, what slowed Windows startup and shutdown; PC passport (hardware, system, disks, network) with an HTML/text report and hiding of personal data; security check (firewall, antivirus, updates, UAC, Secure Boot, TPM, BitLocker, RDP and more); “Who holds a file” (which program prevents deleting or renaming a file or folder); one-click fixes with confirmation (DNS and Winsock reset, sfc, DISM, disk and memory check, Explorer and print restart); “What changed” (a snapshot of programs, services, tasks and startup, and comparison with it); “Disks” (drive health, space and forecast, disk errors in the log, restore points); “Disk space” (the biggest folders and files); “USB and devices” (connected now, devices with errors, storage history) |

  Any table can be saved as CSV or copied to Excel.
- **Memory release** (“⚡”): runs only when memory is really low and touches idle background programs only.
- **Alerts**: overload, low disk space, low peripheral battery, traffic limit, new startup entries; quiet hours; a live tray icon.
- **Diagnostics** in settings: temp-file cleanup, big folders, Windows events, update check.
- Themes: dark Kanagawa Wave and light Kanagawa Lotus. Languages: Russian and English.

### Requirements

- Windows 10 (1903 or newer) or Windows 11, .NET Framework 4.8 (already included).
- Administrator rights are **not required**, drivers are **not needed**. Optional “Administrator mode” (Settings → System): one UAC prompt, then no prompts. It enables per-process traffic, closing connections, managing other processes, services and tasks, SSD temperature and wear.

### Running

1. Download `SysWidget-1.1.0-portable.zip` from Releases and unpack it into a folder you can write to (not `Program Files`).
2. Run `SysWidget.exe`. If Windows says “Windows protected your PC”, click “More info” → “Run anyway”: this is the usual warning for an unsigned file.

Hotkeys: Ctrl+Alt+W shows or hides the card; in the monitoring window Ctrl+1 … Ctrl+0 switch tabs, F5 refreshes, Ctrl+S saves the table as CSV, Esc closes the window.
Details are in [`КАК ЗАПУСТИТЬ.txt`](КАК%20ЗАПУСТИТЬ.txt) (Russian).

### Privacy

The program has no telemetry and does not send your data. The network is used only on your action: checking for updates in settings (via the built-in Windows Update and winget), pinging a host if you set one in `net.json`, and looking up a host name with the “Resolve name” button (a query to your DNS server). Settings and history stay on your machine: `%LOCALAPPDATA%\SysWidget` (or next to the exe in portable mode). You can delete that folder at any time.

### License

Freeware, all rights reserved. You may use it free of charge for personal and noncommercial purposes and redistribute it unchanged. You may not modify, disassemble, sell or use it commercially. The source code is closed. Full text: [LICENSE](LICENSE). © 2026 Aleksey Sokolov.
