# Changelog / История изменений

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
