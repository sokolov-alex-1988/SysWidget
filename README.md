# SysWidget

**[Русский](#русский) · [English](#english)**

---

## Русский

**SysWidget** — компактный виджет для Windows. Маленькая карточка на экране показывает, сколько заняли оперативная память, процессор, диски, видеокарта и сеть, а также заряд мыши, клавиатуры и наушников. По кнопке «▦» открывается окно мониторинга: состояние ПК, процессы, запуск (автозагрузка, службы, планировщик, драйверы), сеть, история нагрузки и диагностика. Не требует установки, драйверов и прав администратора.

### Что умеет

- **Карточка**: живые значения ОЗУ, ЦП, каждого диска, ГП, сети и периферии. Любую строку можно скрыть. Клик по строке покажет «топ процессов»: кто грузит систему, его можно завершить (с подтверждением).
- **Окно мониторинга** (6 разделов, Ctrl+1 … Ctrl+6; в «Запуск», «История» и «Диагностика» ниже ряд подразделов):

| Раздел | Что даёт |
|---|---|
| Мониторинг | Общая картина без лишнего: состояние ПК (7 проверок, переключатель плана электропитания с подсказкой «ЦП ограничен», блок «Сейчас грузят»), значения и общий график за 1 мин, 10 мин, 1 ч, 24 ч, карточки по метрикам, фраза «почему тормозит» с кнопками «Закрыть» и «Разобраться» (меню действий под главную причину: память, диск, ЦП, видеокарта или сеть) |
| Процессы | Риск и цифровая подпись, группы и дерево, трафик по процессам, приостановить и возобновить, в карантин, правила (приоритет «навсегда», лимиты ЦП и ОЗУ) |
| Запуск | **Автозагрузка** (реестр, папки, задачи, службы; отключить, отложить запуск, снимок и откат, тревога о новых записях), **Службы**, **Планировщик** (все задачи Windows: запустить, остановить, включить, отключить), **Драйверы** (проверка подписи, только просмотр) |
| Сеть | **Соединения** TCP и UDP с процессами, закрыть соединение, определить имя хоста; **Журнал** «кто, когда и куда» с объёмом и именем сервера и **DNS** — запросы по процессам (режим администратора); **Адаптеры** (скорость и график по каждому); **Устройства** в локальной сети (ARP, производитель по MAC); **Проверка сети**: ping с графиком задержки и потерь, трассировка, проверка порта, поиск в DNS; **Wi-Fi**: сети вокруг, каналы, уровень сигнала, защита, загрузка канала и совет по выбору канала; **Блокировки**: запрет программе принимать и отправлять данные (два правила брандмауэра «SysWidget block: …»; пункт «Заблокировать в сети…» в меню «Действия» у процессов и соединений; режим администратора), правила можно снять |
| История | **Нагрузка** по дням и часам; **Тревоги и действия**: журнал тревог, ваших действий, карантин и правила |
| Диагностика | **Журналы**: ошибки и предупреждения Windows без дублей, синие экраны и сбои (мини-дампы), падающие программы, медленный запуск. **Состояние ПК**: паспорт ПК с отчётом в HTML/текст и скрытием личных данных, проверка безопасности (13 проверок), обновления Windows, драйверов и программ с размером загрузки и кнопками «Обновить всё» и «Установить Windows» (режим администратора), здоровье дисков с прогнозом места, USB и устройства. **Инструменты**: «Почему файл занят», быстрые исправления в один клик с подтверждением (сброс DNS и Winsock, sfc, DISM, проверка диска и памяти), очистка диска (сначала подсчёт, удаление после подтверждения; «Глубокая очистка…» отдельной кнопкой: хранилище компонентов Windows и старые точки восстановления, с запросом прав администратора), «Чёрный ящик» (60 секунд записи, пока ПК тормозит, и отчёт «что мешало» с виновными программами; ничего не меняет), «Установленные программы» (версия, издатель, размер; удаление штатным деинсталлятором), «Что изменилось» (снимок программ, служб, задач и автозапуска и сравнение с ним), «Занято на диске» |
| Android | Подключение к телефону, телевизору или приставке по Wi-Fi через отладку по сети (ADB), без кабеля и драйверов; поиск устройств в локальной сети, список приложений с типом, состоянием и размером; очистка кэша и фоновой памяти, отключение, удаление для текущего пользователя и возврат (предустановленные — обратимо), защита системных компонентов, лаунчера и клавиатуры |

  Любую таблицу можно сохранить в CSV или скопировать в Excel; ширину столбцов можно подгонять независимо, она запоминается.
- **Android**: подключение к телефону, телевизору или приставке по Wi-Fi через отладку по сети (ADB) — без кабеля и драйверов. Поиск устройств в локальной сети, список приложений с типом и состоянием, очистка кэша и фоновой памяти, отключение, удаление для текущего пользователя и возврат; предустановленные удаляются обратимо, системные компоненты защищены. ADB (официальные platform-tools) скачивается с сайта Google по кнопке.
- **Освобождение памяти** («⚡»): работает, только когда памяти действительно мало, и трогает только простаивающие фоновые программы.
- **Оповещения**: перегрузка, мало места на диске, низкий заряд периферии, лимит трафика, новые записи автозагрузки; тихие часы; живой значок в трее.
- **Оформление «Терминал»** — единственное и узнаваемое: моноширинный шрифт, острые углы, двойные рамки, пометки `[ OK ]`, строки-графики. Цвет свечения на выбор — зелёный (основной), янтарный (как у ЭЛТ с оранжевой трубкой) или белый (как у чёрно-белых мониторов); яркость, линии развёртки, свечение текста и виньетка настраиваются. Языки: русский и английский.

### Требования

- Windows 10 (1903 и новее) или Windows 11, .NET Framework 4.8 (уже есть в них).
- Права администратора **не обязательны**, драйверы **не нужны**. По желанию включается «Режим администратора» (Настройки → Система): один раз с запросом UAC, дальше без вопросов. С ним доступны трафик по процессам, закрытие соединений, управление чужими процессами, службами и задачами, температура и износ SSD.

### Запуск

1. Скачайте `SysWidget-1.0.1-portable.zip` из раздела Releases и распакуйте в папку, доступную вам на запись (не в `Program Files`).
2. Запустите `SysWidget.exe`. Если Windows пишет «Windows защитила ваш компьютер», нажмите «Подробнее» → «Выполнить всё равно»: это обычное предупреждение для файла без цифровой подписи.

Горячие клавиши: Ctrl+Alt+W — показать или спрятать карточку; в окне мониторинга Ctrl+1 … Ctrl+6 — разделы, F5 — обновить, Ctrl+S — сохранить таблицу в CSV, Esc — закрыть окно.
Подробное описание — в файле [`КАК ЗАПУСТИТЬ.txt`](КАК%20ЗАПУСТИТЬ.txt).

### Приватность

Программа не имеет телеметрии и не отправляет ваши данные. Сеть используется только по вашему действию: проверка обновлений в «Диагностика → Обновления» (через штатные Windows Update и winget), установка обновлений по вашей кнопке, пинг узла, если вы сами задали его в `net.json`, и поиск имени хоста по кнопке «Определить имя» (запрос к вашему DNS-серверу). Настройки и история лежат у вас: `%LOCALAPPDATA%\SysWidget` (или рядом с exe в переносном режиме). Папку можно удалить в любой момент. ADB для вкладки «Android» скачивается с `dl.google.com` по вашей кнопке; подключение к телефону или телевизору идёт в вашей локальной сети.

### Лицензия

Бесплатная программа (freeware), все права защищены. Её можно бесплатно использовать для личных и некоммерческих целей и распространять в неизменённом виде. Нельзя изменять, дизассемблировать, продавать и использовать в коммерческих целях. Исходный код закрыт. Полный текст — в файле [LICENSE](LICENSE). © 2026 Aleksey Sokolov.

---

## English

**SysWidget** is a compact Windows widget. A small on-screen card shows how much RAM, CPU, disks, GPU and network are in use, plus the battery level of your mouse, keyboard and headphones. The “▦” button opens a monitoring window: PC health, processes, startup (startup entries, services, scheduler, drivers), network, load history and diagnostics. It needs no installation, no drivers and no administrator rights.

### Features

- **Card**: live RAM, CPU, every disk, GPU, network and peripherals. Any row can be hidden. Click a row to see the top processes: who loads the system, with a confirmed “End”.
- **Monitoring window** (6 sections, Ctrl+1 … Ctrl+6; “Startup”, “History” and “Diagnostics” have a row of sub-sections):

| Section | What it gives |
|---|---|
| Monitor | The whole picture without clutter: PC health (7 checks, a power-plan switch with a “CPU limited” hint, a “Busiest now” block), values and a common chart for 1 min, 10 min, 1 h, 24 h, per-metric cards, a “why is it slow” sentence with “Close” and “Fix it” buttons (a menu of actions for the main cause: memory, disk, CPU, GPU or network) |
| Processes | Risk and digital signature, groups and tree, per-process traffic, suspend and resume, quarantine, rules (permanent priority, CPU and RAM limits) |
| Startup | **Startup entries** (registry, folders, tasks, services; disable, delay start, snapshot and rollback, alert on new entries), **Services**, **Scheduler** (all Windows tasks: run, stop, enable, disable), **Drivers** (signature check, view only) |
| Network | **Connections** TCP and UDP with processes, close a connection, resolve a host name; **Log** “who, when and where” with volumes and server names and **DNS** queries per process (administrator mode); **Adapters** (speed and a chart per adapter); **Devices** on the local network (ARP, vendor by MAC); **Network check**: ping with a latency and loss chart, trace route, port check, DNS lookup; **Wi-Fi**: nearby networks, channels, signal strength, security, channel load and a channel advice; **Blocked**: stop a program from receiving and sending data (two firewall rules “SysWidget block: …”; the “Block on the network…” item in the “Actions” menu of processes and connections; administrator mode), rules can be removed |
| History | **Load** by day and hour; **Alerts and actions**: the alert log, your actions, quarantine and rules |
| Diagnostics | **Logs**: Windows errors and warnings without duplicates, blue screens and crashes (mini dumps), failing programs, slow startup. **PC state**: PC passport with an HTML/text report and hiding of personal data, security check (13 checks), updates for Windows, drivers and apps with download sizes and “Update all” and “Install Windows” buttons (administrator mode), disk health with a space forecast, USB and devices. **Tools**: “Why a file is busy”, one-click quick fixes with confirmation (DNS and Winsock reset, sfc, DISM, disk and memory check), disk cleanup (counted first, deleted after confirmation; “Deep cleanup…” as a separate button: the Windows component store and old restore points, with an administrator prompt), “Black box” (a 60-second recording while the PC is slow and a “what got in the way” report naming the guilty programs; changes nothing), “Installed programs” (version, publisher, size; removal by the program's own uninstaller), “What changed” (a snapshot of programs, services, tasks and startup, and comparison with it), “Disk usage” |
| Android | Connect to a phone, TV or TV box over Wi-Fi through network debugging (ADB) — no cable, no drivers; find devices on the local network, list apps with type, state and size; clear cache and background memory, disable, remove for the current user and restore (preinstalled apps reversibly), with system UI, launcher and keyboard protected |

  Any table can be saved as CSV or copied to Excel; column widths can be adjusted independently and are remembered.
- **Android**: connect to a phone, TV or TV box over Wi-Fi through network debugging (ADB) — no cable, no drivers. Find devices on the local network, list apps with type and state, clear cache and background memory, disable, remove for the current user and restore; preinstalled apps are removed reversibly and system components are protected. ADB (official platform-tools) is downloaded from Google's site by a button.
- **Memory release** (“⚡”): runs only when memory is really low and touches idle background programs only.
- **Alerts**: overload, low disk space, low peripheral battery, traffic limit, new startup entries; quiet hours; a live tray icon.
- **“Terminal” look** — the only one and the signature of the app: monospaced font, sharp corners, double frames, `[ OK ]` marks, bar-line charts. Phosphor colour is your choice — green (the default), amber (like a CRT with an orange tube) or white (like black-and-white monitors); brightness, scan lines, text glow and vignette are adjustable. Languages: Russian and English.

### Requirements

- Windows 10 (1903 or newer) or Windows 11, .NET Framework 4.8 (already included).
- Administrator rights are **not required**, drivers are **not needed**. Optional “Administrator mode” (Settings → System): one UAC prompt, then no prompts. It enables per-process traffic, closing connections, managing other processes, services and tasks, SSD temperature and wear.

### Running

1. Download `SysWidget-1.0.1-portable.zip` from Releases and unpack it into a folder you can write to (not `Program Files`).
2. Run `SysWidget.exe`. If Windows says “Windows protected your PC”, click “More info” → “Run anyway”: this is the usual warning for an unsigned file.

Hotkeys: Ctrl+Alt+W shows or hides the card; in the monitoring window Ctrl+1 … Ctrl+6 switch sections, F5 refreshes, Ctrl+S saves the table as CSV, Esc closes the window.
Details are in [`КАК ЗАПУСТИТЬ.txt`](КАК%20ЗАПУСТИТЬ.txt) (Russian).

### Privacy

The program has no telemetry and does not send your data. The network is used only on your action: checking for updates in “Diagnostics → Updates” (via the built-in Windows Update and winget), installing updates by your button, pinging a host if you set one in `net.json`, and looking up a host name with the “Resolve name” button (a query to your DNS server). Settings and history stay on your machine: `%LOCALAPPDATA%\SysWidget` (or next to the exe in portable mode). You can delete that folder at any time. The ADB used by the “Android” tab is downloaded from `dl.google.com` by your button; the connection to a phone or TV stays on your local network.

### License

Freeware, all rights reserved. You may use it free of charge for personal and noncommercial purposes and redistribute it unchanged. You may not modify, disassemble, sell or use it commercially. The source code is closed. Full text: [LICENSE](LICENSE). © 2026 Aleksey Sokolov.
