<p align="center">
  <img src="assets/banner.svg" alt="SysWidget — Windows monitoring, tuning & diagnostics" width="100%">
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6?style=flat-square" alt="Windows 10/11">
  <img src="https://img.shields.io/badge/.NET%20Framework-4.8-512BD4?style=flat-square" alt=".NET Framework 4.8">
  <img src="https://img.shields.io/badge/C%23-5%20%C2%B7%20WPF-239120?style=flat-square" alt="C# 5 / WPF">
  <img src="https://img.shields.io/badge/license-GPLv3-blue?style=flat-square" alt="License: GPLv3">
  <img src="https://img.shields.io/badge/telemetry-none-success?style=flat-square" alt="No telemetry">
  <img src="https://img.shields.io/badge/version-2.0.26-brightgreen?style=flat-square" alt="Version 2.0.26">
</p>

<p align="center">
  <b>Русский</b> · <a href="#english">English</a> · <a href="КАК%20ЗАПУСТИТЬ.txt">Руководство (RU)</a> · <a href="docs/USER_GUIDE.en.md">User guide (EN)</a> · <a href="CHANGELOG.md">Changelog</a>
</p>

---

## Русский

**SysWidget** — лёгкий виджет для Windows 10/11, который держит под рукой всё важное: нагрузку системы, процессы, автозагрузку, очистку и диагностику. Маленькая карточка на рабочем столе показывает ЦП, ОЗУ, диски, видеокарту, сеть и заряд беспроводной мыши, клавиатуры и наушников; по кнопке **«▦»** открывается полноценный центр мониторинга и управления.

Без установки и драйверов. Виджет всегда работает с правами администратора: копия в `Program Files` запускается без запросов UAC (через задачу планировщика), из папки, доступной на запись, — с запросом UAC при каждом запуске. Без телеметрии и облака. Исходный код открыт под **GNU GPL v3**.

### ✨ Почему SysWidget

- **Лёгкий и всегда на виду** — компактная карточка в углу экрана; любую строку можно скрыть, а клик по строке показывает, кто именно грузит систему.
- **Ноль установки и драйверов** — один `SysWidget.exe`; работает с флешки в переносном режиме, настройки хранит локально.
- **Порядок в системе** — автозагрузка, службы, планировщик, мастер **«Ускорить загрузку»**, правила автоматизации, чекпоинты и откат обратимых изменений.
- **Диагностика без консоли** — журналы ошибок и BSOD, здоровье дисков, 17 проверок безопасности, 32 быстрых исправления, очистка диска и **шредер** для безвозвратного удаления файлов.
- **Всё для игр** — чек-лист «Перед игрой», профиль «Игра», обратимые переключатели Game DVR / Game Mode / HAGS.
- **Приватность по умолчанию** — никакой телеметрии; сеть используется только по вашему действию, а открытый код можно проверить самому.

### 🚀 Установка

**Одной командой в PowerShell** — скачает последний релиз с GitHub, сверит SHA-256, распакует в `%LOCALAPPDATA%\Programs\SysWidget`, создаст ярлык на рабочем столе и запустит виджет. Установка прав администратора не требует; при запуске Windows запросит их (UAC), выберите «Да»:

```powershell
$ErrorActionPreference='Stop';[Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12;$r=Invoke-RestMethod 'https://api.github.com/repos/sokolov-alex-1988/SysWidget/releases/latest' -Headers @{'User-Agent'='SysWidget'};$a=$r.assets|Where-Object{$_.name -like '*-portable.zip'}|Select-Object -First 1;$s=$r.assets|Where-Object{$_.name -eq ($a.name+'.sha256')}|Select-Object -First 1;$d="$env:LOCALAPPDATA\Programs\SysWidget";$z="$env:TEMP\$($a.name)";$wc=New-Object Net.WebClient;$wc.Headers.Add('User-Agent','SysWidget');$wc.DownloadFile($a.browser_download_url,$z);if($s){if($wc.DownloadString($s.browser_download_url) -notmatch (Get-FileHash $z -Algorithm SHA256).Hash){throw 'SHA-256 mismatch'}};New-Item -ItemType Directory -Force $d|Out-Null;Expand-Archive $z $d -Force;$e="$d\SysWidget\SysWidget.exe";$w=New-Object -ComObject WScript.Shell;$l=$w.CreateShortcut("$([Environment]::GetFolderPath('Desktop'))\SysWidget.lnk");$l.TargetPath=$e;$l.WorkingDirectory=Split-Path $e;$l.IconLocation="$(Join-Path (Split-Path $e) 'icon.ico'),0";$l.Save();Start-Process $e
```

**Или вручную:**

1. Скачайте `SysWidget-2.0.26-portable.zip` из раздела [Releases](https://github.com/sokolov-alex-1988/SysWidget/releases) и распакуйте в папку, доступную на запись (не в `Program Files`).
2. Запустите `SysWidget.exe`. Если Windows пишет «Windows защитила ваш компьютер», нажмите «Подробнее» → «Выполнить всё равно» — это обычное предупреждение для файла без цифровой подписи.

> Переносной режим: пустой файл `portable.flag` рядом с `SysWidget.exe` — настройки и история будут храниться в этой же папке.

### 🧭 Что умеет

| Раздел | Возможности |
|---|---|
| **Карточка** | Живые значения ОЗУ, ЦП, каждого диска, ГП, сети и периферии. Любую строку можно скрыть. Клик по строке — топ процессов и завершение с подтверждением; у сети — кто сейчас активнее всего и с какой скоростью. |
| **Мониторинг** | Графики ЦП и ГП, ядра с мини-графиками, ОЗУ с производителем и частотой, диски с I/O, SMART и прогнозом «хватит на N дней», сеть, топ процессов. У дискретных карт NVIDIA/AMD — температура, частоты ядра и памяти и кулер ГП (через родные библиотеки драйвера, WDDM или NVAPI, только чтение). Две темы: «Тёмная» (тёплый почти чёрный фон) и «Светлая» (тёплый светлый фон), три акцента: зелёный, янтарный, голубой. |
| **Процессы** | Риск и цифровая подпись, группы и дерево, трафик по процессам, приостановка, карантин, правила приоритета и лимитов, «Найти в интернете», VirusTotal по SHA-256 (файл никуда не отправляется). |
| **Запуск** | **Автозагрузка** (реестр, папки, задачи, службы), **Службы**, **Планировщик**, окно «Скрытые места…» (IFEO, AppInit_DLLs, Winlogon, WMI-подписки, RunOnce, надстройки Проводника) с оценкой риска, советом «что делать» и кнопкой «Удалить запись» (с подтверждением; для Winlogon и AppInit возвращаются стандартные значения Windows), фильтром «Подозрительные» и возможностью игнорировать запись. **Мастер «Ускорить загрузку»**: история времени загрузки Windows, пакетное отложенное включение программ, задач и служб, отключение заметных записей и обратимое переключение быстрого запуска. |
| **Действия** | **Ускорение**: оценка ПК 0–100, «Ускорить ПК» и чипы «Сейчас грузит». **Исправления**: 32 быстрых действия с кнопками категорий («Все», «Сеть», «Система», «Диски», «Память», «Окружение», «Звук и устройства»). **Игры**: чек-лист «Перед игрой», переключатели Game DVR / Game Mode / HAGS, профиль «Игра», тишина в полном экране. **Автопилот**: автоматизация «условие → действие», профили «Работа», «Игра», «Тишина», «Экономия». **Откат**: чекпоинты, наблюдение за системой и установкой, журнал обратимых изменений. |
| **Диагностика** | Однословные подразделы: **Журналы** (ошибки и предупреждения, синие экраны и сбои, падающие программы, медленный запуск), **Проверки** (помощник — сводный отчёт «что сделать»: обновления Windows и программ, драйверы и устройства, защита, 11 проверок состояния — обновления, место, диски, автозагрузка, ошибки, время работы, утечки, перезагрузка, защита, температура, батарея; кнопка «Обновить выбранное» или двойной щелчок ставит обновления Windows и драйверы Центра обновления, обновляет программы через winget, для остальных строк открывает раздел; предупреждение перед интернет-проверкой версий; паспорт ПК, 17 проверок безопасности), **Диски** (здоровье дисков, занято на диске с поиском дубликатов, очистка диска, глубокая очистка и шредер), **Обновления** (Windows, драйверы, программы через winget; галочки «Обновить» у строк и кнопка «Обновить» ставят только отмеченное, «Центр обновления»), **Программы** (установленные, удаление с остатками, пакетное удаление отмеченных), **Драйверы**, **Устройства** (USB), **Батарея** (для ноутбуков), **Инструменты** («Почему файл занят», «Чёрный ящик»). |
| **Сеть** | Соединения TCP/UDP, **Лог** «кто, когда и куда», DNS-запросы по процессам, Адаптеры, **Соседи** по сети, **Проверка** (ping, трассировка, порт, DNS), Wi-Fi с советом по каналу, Блокировки программ в брандмауэре, **захват трафика pktmon** (30 с, pcapng), тревоги о новых открытых TCP-портах. |
| **История** | Нагрузка по дням и часам: ЦП, ОЗУ, ГП, диск, сеть, **задержка диска, частота ЦП, троттлинг, страничные ошибки** (среднее и пик), **Журнал** тревог и действий пользователя. |
| **Ещё** | Командная палитра **Ctrl+K**, «Чёрный ящик» **Ctrl+Alt+B**, перенос настроек `*.swpack`, самообновление с GitHub, безопасный режим `--safe`, русский и английский языки, две темы и три акцентные палитры. Столбцы таблиц можно растянуть, а двойным щелчком по границе заголовка — подогнать по самому широкому значению (не уже названия). |

### ⌨️ Горячие клавиши

| Клавиши | Действие |
|---|---|
| `Ctrl+Alt+W` | Показать или скрыть карточку |
| `Ctrl+Alt+B` | Отчёт «Чёрного ящика» за последнюю минуту |
| `Ctrl+K` | Командная палитра (в окне мониторинга) |
| `Ctrl+1 … Ctrl+7` | Переключение разделов |
| `F5` / `Ctrl+S` / `Esc` | Обновить / сохранить таблицу в CSV / закрыть окно |

### 🔒 Приватность

Никакой телеметрии, аккаунтов и облака. Сеть используется только по вашему действию: проверка и установка обновлений, ping узла из `net.json`, определение имени хоста по кнопке, поиск в интернете и отчёт VirusTotal (открывается обычный браузер, виджет лишь считает SHA-256 файла). Настройки и история лежат у вас: `%LOCALAPPDATA%\SysWidget` или рядом с exe в переносном режиме. Папку можно удалить в любой момент.

### 💻 Требования

- Windows 10 (1903 и новее) или Windows 11.
- .NET Framework 4.8 (уже входит в эти версии Windows).
- Программа всегда работает с правами администратора. Для копии в `Program Files` при первом запуске создаётся задача планировщика (один запрос UAC), дальше запуск — без запросов. Из папки, доступной на запись (в том числе `%LOCALAPPDATA%` и флешка), UAC запрашивается при каждом запуске: задача оттуда небезопасна — exe мог бы подменить другой процесс.

### 🛠️ Сборка из исходников

Проекту не нужны Visual Studio, .NET SDK или NuGet: компилятор `csc.exe` уже есть в .NET Framework 4.8, а интерфейс написан на WPF и собирается одним скриптом.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

Готовый `SysWidget.exe` появится в корне репозитория. Дополнительно:

- `deploy.ps1` — собрать и установить в `C:\Program Files (x86)\SysWidget` (запрос UAC);
- `bench.ps1` — A/B-замеры производительности;
- `sign.ps1` — необязательная подпись Authenticode;
- самотесты: `SysWidget.exe --core-test report.txt`, `--privacy-test`, `--box-test`, `--care-test`, `--smoke-test` и др. — результат пишется в указанный файл.

Исходники — C# 5 (совместимость с `csc.exe` из .NET Framework 4.8), файлы в UTF-8, все строки интерфейса — через `Lang.S(ru, en)`.

### 🤝 Участие

Issues и pull request'ы приветствуются. Прежде чем присылать изменения, загляните в [CONTRIBUTING.md](CONTRIBUTING.md): там правила сборки, тестов, локализации и лицензионные условия для вкладов.

### 📄 Лицензия

SysWidget — свободное программное обеспечение: вы можете распространять его и/или изменять на условиях **GNU General Public License v3.0 или любой более поздней версии** (GPL-3.0-or-later), опубликованной Free Software Foundation. Программа распространяется в надежде, что она будет полезна, но **без каких-либо гарантий**, включая подразумеваемые гарантии товарного состояния и пригодности для конкретной цели.

Полный текст лицензии — в файле [LICENSE](LICENSE). © 2026 Aleksey Sokolov.

---

## English

**SysWidget** is a lightweight Windows 10/11 widget that keeps everything important within reach: system load, processes, startup, cleanup and diagnostics. A small desktop card shows CPU, RAM, every disk, GPU, network and the battery level of your wireless mouse, keyboard and headphones; the **“▦”** button opens a full monitoring and control center.

No installation, no drivers. The widget always runs as administrator: a copy in `Program Files` starts without UAC prompts (via a scheduled task), from a writable folder it asks for UAC on every start. No telemetry, no cloud. Open source under **GNU GPL v3**.

### ✨ Why SysWidget

- **Lightweight and always visible** — a compact card in the corner of your screen; hide any row you do not need, click a row to see which processes are loading the system.
- **Zero install and zero drivers** — a single `SysWidget.exe`; runs from a USB stick in portable mode and keeps its settings locally.
- **Order in your system** — startup entries, services, scheduler, the **“Speed up boot” wizard**, automation rules, checkpoints and undo for reversible changes.
- **Diagnostics without the console** — error and BSOD logs, disk health, 17 security checks, 32 quick fixes, disk cleanup and a **shredder** for permanent file deletion.
- **Everything for gaming** — a “Before playing” checklist, the Game profile, reversible Game DVR / Game Mode / HAGS switches.
- **Privacy by default** — no telemetry; the network is used only when you ask, and the open source can be audited by anyone.

### 🚀 Installation

**One PowerShell command** — downloads the latest GitHub release, verifies SHA-256, unpacks it to `%LOCALAPPDATA%\Programs\SysWidget`, creates a desktop shortcut and starts the widget. Installation needs no administrator rights; on start Windows will ask for elevation (UAC), choose “Yes”:

```powershell
$ErrorActionPreference='Stop';[Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12;$r=Invoke-RestMethod 'https://api.github.com/repos/sokolov-alex-1988/SysWidget/releases/latest' -Headers @{'User-Agent'='SysWidget'};$a=$r.assets|Where-Object{$_.name -like '*-portable.zip'}|Select-Object -First 1;$s=$r.assets|Where-Object{$_.name -eq ($a.name+'.sha256')}|Select-Object -First 1;$d="$env:LOCALAPPDATA\Programs\SysWidget";$z="$env:TEMP\$($a.name)";$wc=New-Object Net.WebClient;$wc.Headers.Add('User-Agent','SysWidget');$wc.DownloadFile($a.browser_download_url,$z);if($s){if($wc.DownloadString($s.browser_download_url) -notmatch (Get-FileHash $z -Algorithm SHA256).Hash){throw 'SHA-256 mismatch'}};New-Item -ItemType Directory -Force $d|Out-Null;Expand-Archive $z $d -Force;$e="$d\SysWidget\SysWidget.exe";$w=New-Object -ComObject WScript.Shell;$l=$w.CreateShortcut("$([Environment]::GetFolderPath('Desktop'))\SysWidget.lnk");$l.TargetPath=$e;$l.WorkingDirectory=Split-Path $e;$l.IconLocation="$(Join-Path (Split-Path $e) 'icon.ico'),0";$l.Save();Start-Process $e
```

**Or manually:**

1. Download `SysWidget-2.0.26-portable.zip` from [Releases](https://github.com/sokolov-alex-1988/SysWidget/releases) and unpack it into a folder you can write to (not `Program Files`).
2. Run `SysWidget.exe`. If Windows says “Windows protected your PC”, click “More info” → “Run anyway” — this is the usual warning for an unsigned file.

> Portable mode: put an empty `portable.flag` file next to `SysWidget.exe` and settings and history will live in the same folder.

### 🧭 Features

| Section | What it gives |
|---|---|
| **Card** | Live RAM, CPU, every disk, GPU, network and peripherals. Any row can be hidden. Click a row to see the top processes and end one after confirmation; the Network row shows the current top talker and its speed. |
| **Monitoring** | CPU and GPU charts, per-core mini-charts, RAM maker and speed, disks with I/O, SMART and “lasts about N days” forecast, network, top processes. Discrete NVIDIA/AMD cards also show GPU temperature, core/memory clocks and fan speed (read-only, via the driver’s own libraries, WDDM or NVAPI). Two themes: “Dark” (warm near-black) and “Light” (warm light), three accents: green, amber, blue. |
| **Processes** | Risk and digital signature, groups and tree, per-process traffic, suspend, quarantine, priority and limit rules, “Search the web”, VirusTotal by SHA-256 (the file is never uploaded). |
| **Startup** | **Startup entries** (registry, folders, tasks, services), **Services**, **Scheduler**, the “Hidden places…” window (IFEO, AppInit_DLLs, Winlogon, WMI subscriptions, RunOnce, Explorer add-ons) with a risk score, “What to do” advice and a “Remove entry” button (with confirmation; Winlogon and AppInit are restored to standard Windows values), a “Suspicious” filter and per-entry ignoring. **“Speed up boot” wizard**: Windows boot-time history, batch delayed start for programs, tasks and services, disabling noticeable entries and a reversible Fast Startup switch. |
| **Actions** | **Boost**: 0–100 PC score, “Boost PC” and “Running now” chips. **Fixes**: 32 quick actions with category buttons (“All”, “Network”, “System”, “Disks”, “Memory”, “Shell”, “Sound and devices”). **Games**: “Before playing” checklist, Game DVR / Game Mode / HAGS switches, Game profile, quiet in fullscreen. **Autopilot**: “condition → action” automation and Work / Game / Quiet / Economy profiles. **Undo**: checkpoints, system and install watch, journal of reversible changes. |
| **Diagnostics** | One-word sub-sections: **Logs** (errors and warnings, blue screens and crashes, failing programs, slow boot), **Checks** (Assistant — a “what to do” report: Windows and app updates, drivers and devices, protection, 11 health checks — updates, space, disks, startup, errors, uptime, leaks, restart pending, protection, temperature, battery; “Update selected” or a double-click installs Windows updates and Windows Update drivers, updates apps via winget, and opens the section for other rows; a warning before an online version check; PC passport, 17 security checks), **Disks** (disk health, disk usage with duplicate finder, disk cleanup, deep cleanup and shredder), **Updates** (Windows, drivers, apps via winget; per-row “Update” ticks and the “Update” button install only the selected items, plus “Windows Update”), **Apps** (installed programs, uninstall with leftovers, batch uninstall of selected), **Drivers**, **Devices** (USB), **Battery** (laptop), **Tools** (“Why is this file busy”, “Black box”). |
| **Network** | TCP/UDP connections, **Log** “who, when and where”, per-process DNS queries, Adapters, LAN **Neighbors**, **Check** (ping, traceroute, port, DNS), Wi-Fi with channel advice, firewall Blocks, **pktmon traffic capture** (30 s, pcapng), alerts about new listening TCP ports. |
| **History** | Load by day and hour: CPU, RAM, GPU, disk, network, **disk latency, CPU MHz, throttling, page faults** (average and peak), **Journal** of alerts and user actions. |
| **More** | Command palette **Ctrl+K**, “Black box” **Ctrl+Alt+B**, one-file settings transfer `*.swpack`, GitHub self-update, safe mode `--safe`, Russian and English UI, two themes and three accent palettes. Column widths can be dragged, and a double-click on a header border fits the column to its widest value (never narrower than the header). |

### ⌨️ Hotkeys

| Keys | Action |
|---|---|
| `Ctrl+Alt+W` | Show or hide the card |
| `Ctrl+Alt+B` | Capture the Black box report for the last minute |
| `Ctrl+K` | Command palette (in the monitoring window) |
| `Ctrl+1 … Ctrl+7` | Switch sections |
| `F5` / `Ctrl+S` / `Esc` | Refresh / save table as CSV / close the window |

### 🔒 Privacy

No telemetry, accounts or cloud. The network is used only on your action: update check and install, pinging the host from `net.json`, host-name lookup by a button, web search and VirusTotal reports (your regular browser opens; the widget only computes the file SHA-256). Settings and history stay with you: `%LOCALAPPDATA%\SysWidget` or next to the exe in portable mode. You can delete that folder at any time.

### 💻 Requirements

- Windows 10 (1903 or newer) or Windows 11.
- .NET Framework 4.8 (already included in these Windows versions).
- The program always runs as administrator. For a copy in `Program Files` a scheduled task is created on the first start (one UAC prompt); later starts need no prompts. From a writable folder (including `%LOCALAPPDATA%` and a USB stick) UAC is requested on every start: a task from there would be unsafe because the exe could be replaced.

### 🛠️ Build from source

No Visual Studio, .NET SDK or NuGet is needed: `csc.exe` ships with .NET Framework 4.8, and the WPF interface is built by one script.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

The resulting `SysWidget.exe` appears in the repository root. Also included:

- `deploy.ps1` — build and install to `C:\Program Files (x86)\SysWidget` (UAC prompt);
- `bench.ps1` — A/B performance benchmarks;
- `sign.ps1` — optional Authenticode signing;
- self-tests: `SysWidget.exe --core-test report.txt`, `--privacy-test`, `--box-test`, `--care-test`, `--smoke-test`, etc. — the report is written to the given file.

The sources are C# 5 (compatible with the `csc.exe` from .NET Framework 4.8), UTF-8, and every UI string goes through `Lang.S(ru, en)`.

### 🤝 Contributing

Issues and pull requests are welcome. Before sending changes, please read [CONTRIBUTING.md](CONTRIBUTING.md) — build, tests, localization and license terms for contributions are described there.

### 📄 License

SysWidget is free software: you can redistribute it and/or modify it under the terms of the **GNU General Public License as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version** (GPL-3.0-or-later). This program is distributed in the hope that it will be useful, but **without any warranty**, without even the implied warranty of merchantability or fitness for a particular purpose.

The full license text is in [LICENSE](LICENSE). © 2026 Aleksey Sokolov.
