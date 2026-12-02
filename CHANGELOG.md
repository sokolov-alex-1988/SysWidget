# Changelog / История изменений

## 1.1.0 — 2026-12-02

**RU**
- **Сеть → «Журнал»**: лента соединений в реальном времени — время, процесс, протокол, направление, удалённый адрес, имя сервера из запросов DNS, отправлено и принято байт, состояние. Подрежимы «Все / Внешние / Новые процессы», подсветка процессов, впервые вышедших в сеть, и внешнего обмена у файлов без подписи, пауза и очистка. Режим администратора; журнал хранится только в памяти.
- **Сеть → «DNS»**: какие имена запрашивал каждый процесс, тип, результат и ответ.
- **Сеть → «Адаптеры»**: скорость ↓↑ по каждому адаптеру сейчас и всего, состояние, IP, MAC, скорость линка, живой график за 2 минуты.
- **Сеть → «Устройства»**: соседи по сети из таблицы Windows (ARP и IPv6) без сканирования сети, производитель по MAC (список IEEE скачивается по кнопке после подтверждения), имя по кнопке.
- **Сеть → «Диагностика»**: ping с графиком задержки и потерь до шлюза и выбранного адреса, трассировка, проверка TCP-порта, поиск в DNS.
- Задача режима администратора теперь называется «SysWidget Admin» (под прежним именем планировщик на части машин создавал её неработающей).
- **Новая вкладка «Диагностика»** (Ctrl+0): «События» — ошибки и предупреждения System и Application, схлопнутые по источнику и коду, с числом повторов, пояснениями и фильтрами по периоду (24 часа / 7 / 30 дней) и уровню; «Сбои» — синие экраны с кодом и советом, внезапные перезагрузки, сбои и зависания программ, мини-дампы; «Падающие программы» — сводка по программам; «Запуск Windows» — программы, драйверы и службы, замедлившие загрузку (журнал замедления запуска доступен в режиме администратора); «Паспорт ПК» — модель, BIOS, процессор, память по слотам, видео, диски и тома, сеть, устройства с ошибками, кнопка «Отчёт…» сохраняет всё в HTML или текст (личные данные — имя ПК, пользователь, серийные номера, IP, MAC — можно скрыть); «Безопасность» — светофор по 13 проверкам: брандмауэр, антивирус, обновления, UAC, Secure Boot, TPM, BitLocker, RDP, SMBv1, автовход, гостевая запись, порты, с советом, что сделать (программа ничего не меняет); «Кто держит файл» — выберите файл или папку, и покажется, какие программы и службы держат их открытыми (Restart Manager), с кнопкой «Завершить процесс» (с подтверждением, системные процессы защищены); «Исправления» — 11 готовых действий (сброс кэша DNS, Winsock и TCP/IP, обновление IP, sfc, DISM, проверка диска и памяти, перезапуск Проводника и службы печати, кэш значков): у каждого описание, предупреждение и подтверждение, выполняется в видимом окне консоли; «Что изменилось» — снимок программ, служб, задач планировщика и автозапуска (по кнопке) и список добавленного, удалённого и изменённого с тех пор (без снимка показаны программы, установленные за 30 дней); «Диски» — состояние физических дисков, свободное место с прогнозом, ошибки диска за 30 дней, точки восстановления; «Что занимает место» — самые большие папки и файлы системного диска; «USB и устройства» — подключено сейчас, устройства с ошибками и подсказкой, история накопителей и USB-устройств.
- Вкладка «Сеть» запоминает выбранный режим. Экспорт в CSV работает для всех режимов.

**EN**
- **Network → “Log”**: a live connection feed — time, process, protocol, direction, remote address, server name from DNS queries, bytes sent and received, state. Sub-modes “All / External / New processes”, highlighting of processes that reached the network for the first time and of external traffic from unsigned files, pause and clear. Administrator mode; the log is kept in memory only.
- **Network → “DNS”**: which names each process asked for, the type, the result and the answer.
- **Network → “Adapters”**: ↓↑ speed per adapter now and in total, state, IP, MAC, link speed, a live 2-minute chart.
- **Network → “Devices”**: neighbours from the Windows table (ARP and IPv6) without scanning the network, vendor by MAC (the IEEE list is downloaded by a button after confirmation), name by a button.
- **Network → “Diagnostics”**: ping with a latency and loss chart to the gateway and a chosen address, trace route, TCP port check, DNS lookup.
- The administrator-mode task is now named “SysWidget Admin” (under the old name Task Scheduler created a broken task on some machines).
- **New “Diagnostics” tab** (Ctrl+0): “Events” — System and Application errors and warnings collapsed by source and ID, with repeat counts, explanations and filters by period (24 hours / 7 / 30 days) and level; “Crashes” — blue screens with code and advice, unexpected restarts, program crashes and hangs, mini dumps; “Failing programs” — a per-program summary; “Windows startup” — programs, drivers and services that slowed the boot (the startup slowdown log needs administrator mode); “PC passport” — model, BIOS, processor, memory by slot, video, disks and volumes, network, devices with errors, and the “Report…” button saves it all as HTML or text (personal data — PC name, user, serial numbers, IP, MAC — can be hidden); “Security” — a traffic light for 13 checks: firewall, antivirus, updates, UAC, Secure Boot, TPM, BitLocker, RDP, SMBv1, auto-logon, guest account, ports, with advice on what to do (the program changes nothing); “Who holds a file” — choose a file or folder to see which programs and services keep it open (Restart Manager), with an “End process” button (with confirmation, system processes protected); “Fixes” — 11 ready actions (DNS cache, Winsock and TCP/IP reset, IP renew, sfc, DISM, disk and memory check, Explorer and Print Spooler restart, icon cache): each has a description, a warning and a confirmation, and runs in a visible console window; “What changed” — a snapshot of programs, services, scheduled tasks and startup (by a button) and a list of what was added, removed or changed since (without a snapshot, programs installed in the last 30 days are shown); “Disks” — physical disk health, free space with a forecast, disk errors for 30 days, restore points; “Disk space” — the biggest folders and files of the system drive; “USB and devices” — connected now, devices with errors and a hint, history of storage and USB devices.
- The Network tab remembers the selected mode. CSV export works for every mode.

## 1.0.0 — 2026-11-29

Первый публичный выпуск. / First public release.

**RU**
- **Карточка** с ОЗУ, ЦП, дисками, ГП, сетью и периферией (заряд мыши, клавиатуры, наушников), топ процессов по клику, освобождение памяти, живой значок в трее, оповещения с тихими часами, две темы (Kanagawa Wave и Lotus), русский и английский.
- **Окно мониторинга** из девяти вкладок: Мониторинг, Процессы, Службы, Автозагрузка, Лог, Сеть, Драйверы, История, Планировщик (Ctrl+1 … Ctrl+9). Общая строка меню и строка состояния с итогом выбранных условий, экспорт таблиц в CSV и в буфер обмена, периоды графика 1 мин, 10 мин, 1 ч, 24 ч.
- **Процессы**: риск и цифровая подпись, группы и дерево, трафик по процессам (ETW, нужен администратор), карантин (автозавершение выбранных программ), правила (постоянный приоритет, лимиты ЦП и ОЗУ с действием).
- **Службы и Планировщик**: запуск, остановка, смена типа запуска и состояния; защита системных служб, задачи Windows нельзя удалить.
- **Автозагрузка**: реестр, папки, задачи, службы; отключение и включение, отложенный запуск, снимок с откатом, тревога о новых записях.
- **Сеть**: все соединения TCP и UDP с процессами, закрытие соединения (администратор), определение имени хоста по кнопке.
- **Драйверы** (только просмотр, проверка подписи) и **История** (нагрузка по дням и часам, прогноз заполнения дисков).
- **Режим администратора** (необязательный): одна задача планировщика, запуск с правами без запроса.
- Без драйверов и установки; переносной режим (`portable.flag`); без телеметрии.

**EN**
- **Card** with RAM, CPU, disks, GPU, network and peripherals (mouse, keyboard, headphones battery), top processes on click, memory release, a live tray icon, alerts with quiet hours, two themes (Kanagawa Wave and Lotus), Russian and English.
- **Monitoring window** with nine tabs: Monitor, Processes, Services, Startup, Log, Network, Drivers, History, Scheduler (Ctrl+1 … Ctrl+9). A shared menu bar and a status bar with a summary of the selected conditions, table export to CSV and the clipboard, chart periods 1 min, 10 min, 1 h, 24 h.
- **Processes**: risk and digital signature, groups and tree, per-process traffic (ETW, administrator needed), quarantine (auto-ending selected programs), rules (permanent priority, CPU and RAM limits with an action).
- **Services and Scheduler**: start, stop, change startup type and state; system services are protected, Windows tasks cannot be deleted.
- **Startup**: registry, folders, tasks, services; disable and enable, delayed start, snapshot with rollback, alerts on new entries.
- **Network**: all TCP and UDP connections with processes, closing a connection (administrator), host name lookup on a button.
- **Drivers** (view only, signature check) and **History** (load by day and hour, disk-full forecast).
- **Administrator mode** (optional): one Task Scheduler task, starts with rights without a prompt.
- No drivers and no installation; portable mode (`portable.flag`); no telemetry.
