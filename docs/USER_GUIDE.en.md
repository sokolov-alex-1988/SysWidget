# SysWidget — User Guide (English)

> Версия на русском языке: [КАК ЗАПУСТИТЬ.txt](../КАК%20ЗАПУСТИТЬ.txt).
> This guide is a concise English companion to the full Russian manual. The in-app interface is available in both languages (Settings → Interface language / Язык).

## What is SysWidget

SysWidget is a lightweight Windows 10/11 widget. A small card on the desktop shows live CPU, RAM, disk, GPU, network and wireless peripheral battery levels. The **“▦”** button opens the monitoring window with sections:

**Monitor · Processes · Startup · Actions · Diagnostics · Network · History · Android**

Everything runs locally. No drivers, no telemetry, no account, no mandatory installation or administrator rights.

## Installation

### One PowerShell command

Run in PowerShell (no administrator rights needed):

```powershell
$ErrorActionPreference='Stop';[Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12;$r=Invoke-RestMethod 'https://api.github.com/repos/sokolov-alex-1988/SysWidget/releases/latest' -Headers @{'User-Agent'='SysWidget'};$a=$r.assets|Where-Object{$_.name -like '*-portable.zip'}|Select-Object -First 1;$s=$r.assets|Where-Object{$_.name -eq ($a.name+'.sha256')}|Select-Object -First 1;$d="$env:LOCALAPPDATA\Programs\SysWidget";$z="$env:TEMP\$($a.name)";$wc=New-Object Net.WebClient;$wc.Headers.Add('User-Agent','SysWidget');$wc.DownloadFile($a.browser_download_url,$z);if($s){if($wc.DownloadString($s.browser_download_url) -notmatch (Get-FileHash $z -Algorithm SHA256).Hash){throw 'SHA-256 mismatch'}};New-Item -ItemType Directory -Force $d|Out-Null;Expand-Archive $z $d -Force;$e="$d\SysWidget\SysWidget.exe";$w=New-Object -ComObject WScript.Shell;$l=$w.CreateShortcut("$([Environment]::GetFolderPath('Desktop'))\SysWidget.lnk");$l.TargetPath=$e;$l.WorkingDirectory=Split-Path $e;$l.IconLocation="$(Join-Path (Split-Path $e) 'icon.ico'),0";$l.Save();Start-Process $e
```

The script downloads the latest release, verifies its SHA-256, unpacks to `%LOCALAPPDATA%\Programs\SysWidget`, creates a desktop shortcut and starts the widget.

### Manually / portable

1. Download `SysWidget-1.1.2-portable.zip` from Releases.
2. Unpack into any writable folder (not `Program Files`).
3. Run `SysWidget.exe`. If SmartScreen appears, choose “More info” → “Run anyway” (the file is not code-signed).
4. To keep settings next to the exe (USB stick), create an empty `portable.flag` file beside it.

### Where data lives

By default `%LOCALAPPDATA%\SysWidget`; in portable mode — next to the exe. Settings and history can be removed at any time. All files are plain text/JSON (see the Russian guide for the full list).

## Hotkeys

| Keys | Action |
|---|---|
| `Ctrl+Alt+W` | Show / hide the card |
| `Ctrl+Alt+B` | Capture the Black box report for the last minute |
| `Ctrl+K` | Command palette in the monitoring window |
| `Ctrl+1 … Ctrl+8` | Switch sections |
| `F5` | Refresh the current tab |
| `Ctrl+S` | Save the table as CSV |
| `Esc` | Close the window |

## The card

- Shows RAM, CPU, each disk, GPU, network and peripheral charge.
- Drag the bottom-right corner to resize the card (60–125%); the scale is remembered. The Scale chips in Settings are 90–125%.
- Any row can be hidden in Settings → Look (or through the card menu).
- Click a row to see the top processes loading the system; end a process only after confirmation.
- The tray icon shows alerts; the right-click menu has Show/Hide, Free memory, Alerts, Peripherals, Always on top, Run at sign-in, Monitoring window, Settings, Exit.
- Memory release (“⚡”) works only when RAM is really low and touches idle background programs only.

## Monitoring window

Top menu: File, View, Actions, Tools, Help. Below it are section tabs with sub-tabs for Processes (Processes, Hangs), Startup (Startup entries, Services, Scheduler), Actions (Tune-up, Games, Rules, Maintenance, Checkpoints & undo), Diagnostics (Diagnostics, Drivers, Power), Network (Network, Web panel) and History (Load, Timeline, Alerts and actions).

Any table can be saved as CSV or copied; column widths are remembered. `Ctrl+K` opens the command palette with fuzzy search, history and actions on processes, services, tasks and startup entries.

### 1. Monitor

CPU and GPU charts with per-core mini-charts, core/thread count, Load avg, uptime and period switch (1 min / 10 min / 1 h / 24 h); RAM with maker and speed; disks with I/O, free space, SMART and “lasts about N days”; network chart and top processes. Themes: **Terminal** (green/amber/white phosphor), **Console** (warm dark) and **Console light**.

### 2. Processes

Table with icon, product, risk bar (click for reasons), startup, CPU, RAM, disk, network, per-process traffic in administrator mode, PID, company and path. Actions: end process (system processes protected), suspend/resume, free process memory, quarantine, create rule, open folder, web search, VirusTotal (SHA-256 is computed locally and opened in the browser; the file itself is never uploaded).

- **Quarantine** — a program is ended on every start (the file is not deleted); manage it in Actions → Rules → Quarantine.
- **Rules** — permanent priority and/or CPU/RAM limits with an action (notify, lower priority, end).
- **Hangs** — hung apps and memory growth, restart, auto-restart, quiet in fullscreen (optionally with the Game profile), web search for the cause.

### 3. Startup

- **Startup entries** — registry Run keys, Startup folders, scheduled tasks and third-party services, with impact, risk and signature. Disable/enable without deleting; delay start (10 s … 5 min; the widget must be set to run at sign-in for registry/folder entries); alert about new entries; **Hidden places…** read-only report (IFEO, AppInit_DLLs, Winlogon, WMI subscriptions, RunOnce, Explorer add-ons).
- **Speed up boot…** — wizard: Windows boot-time history from the Diagnostics-Performance log, batch delayed start for third-party programs, tasks and services (15 s … 2 min), disabling noticeable startup entries, and a reversible Fast Startup switch. Nothing changes without confirmation; every change goes to Actions → Checkpoints & undo → Undo.
- **Services** — start/stop/restart, startup type including delayed auto-start (administrator mode).
- **Scheduler** — all Windows tasks: run, stop, enable, disable.

### 4. Actions

- **Tune-up** — 0–100 PC score, problem table with fixes, “Boost PC” safe pass (caches, memory, high-performance plan) with a before → after report, “Running now” chips.
- **Games** — “Before playing” checklist (display refresh rate, power plan, free RAM/disk, CPU frequency, AC power, background programs, overlays and recording); “Prepare for game”; reversible switches for Game DVR, Windows Game Mode and HAGS; Game profile options; **Post-game report** after leaving a fullscreen game.
- **Rules** — automation “condition (or two conditions AND/OR) → action” with schedule and daily limit, rule suggestions from repeated manual actions, profiles Work / Game / Quiet / Economy, program rules (priority, CPU/RAM limits), quarantine.
- **Maintenance** — care schedule (cleanup, SMART, checkpoint, updates, backup, restart), “Daily brief” and “Weekly digest”.
- **Checkpoints & undo** — state checkpoints and diff/restore; System changes (new services, startup, tasks, firewall rules, drivers; “After Windows update” button); Install watch (snapshot before installation and what appeared); Undo journal of reversible changes (services, startup, tasks, power plan, rules, firewall, start delay, Android).

### 5. Diagnostics

Logs:
- **Errors and warnings** — System/Application event logs, deduplicated, with explanations; web search with paths, user name and e-mail stripped.
- **Blue screens and crashes** — BSOD codes with advice, unexpected restarts, mini dumps.
- **Failing programs**, **Slow boot** (administrator mode for the slowdown log).

PC state:
- **PC passport** — hardware and Windows summary with HTML/text report; personal data (PC name, user, serial numbers, IP, MAC) can be hidden.
- **Security check** — 17 checks with a traffic-light verdict and advice (firewall, antivirus, updates, UAC, Secure Boot, TPM, BitLocker, RDP, SMBv1, auto-logon, guest account, open ports, hosts, proxy, DNS, hidden startup locations).
- **Updates** — Windows updates, optional drivers and apps via winget with download sizes; “Update all”, “Install Windows” (administrator mode).
- **Disk health** — SMART status, free space forecast, disk errors, restore points.
- **USB and devices** — connected devices, errors, history.

Tools:
- **Why is this file busy** — shows processes/services holding a file (Restart Manager).
- **Quick fixes** — 23 confirmed actions: DNS cache, IP renew, Winsock, TCP/IP, ARP, WinHTTP proxy, adapter restart, sfc, DISM, time sync, Windows Update reset, chkdsk /f, TRIM/optimize, memory check, Explorer/printer/icon and font cache/Store cache/search/audio/Bluetooth restarts.
- **Disk cleanup** — counts first, deletes after confirmation. Safe categories: temp files, error reports, icon/thumbnail/shader/browser caches. Opt-in irreversible categories (off by default): browser history and cookies; recent documents and paths; Jump Lists; clipboard; recent programs list; Recycle Bin. “Deep cleanup…” handles WinSxS component store, old restore points and Windows.old with an administrator prompt.
- **Shredder** — permanent deletion of selected files: random-data overwrite, rename, delete; confirmation, progress, stop; warns about SSD specifics; protects system locations and SysWidget's own files.
- **Black box** — records 60 seconds while the PC is slow and reports what got in the way; changes nothing.
- **Installed programs** — version, publisher, size; runs the program's own uninstaller.
- **Disk usage** — largest folders/files and duplicate search (from 1 MB; extras can go to the Recycle Bin).

Also in the Diagnostics group: **Drivers** (signature check, view only) and **Power** (laptop battery charge, wear, forecast, “who drains the battery”).

### 6. Network

Connections (TCP/UDP with processes; close a connection; resolve host), Log (who, when, where with volumes and server names; administrator mode), DNS (per-process queries), Adapters (speed, IP/MAC, live chart), Devices on the LAN (ARP/IPv6 neighbors, vendor by MAC), Network check (ping with latency/loss chart, traceroute, TCP port, DNS lookup), Wi-Fi (nearby networks, signal, channel, band, security, channel load and advice), Blocked (two Windows Firewall rules per program, administrator mode), and **Web panel** — a local second screen for a phone in the same network, reachable only via a link with a secret token; it listens only on private LAN addresses (10.x, 172.16–31.x, 192.168.x) and re-binds when the network address changes; no cloud, no remote control. Log and DNS data live in memory only (~20,000 connections, ~5,000 queries); packet contents are never read.

### 7. History

Load by day (30 days) and hour (7 days); **Timeline** from 5 minutes to 24 hours (the per-minute archive keeps two days): chart of a selected metric or all lines, anomaly marks, alert/event/update markers, mouse-wheel zoom, per-minute breakdown with top processes, today-vs-yesterday comparison, live incident verdict and incident list; Alerts and actions log.

### 8. Android

Connect to an Android phone, TV or TV box over Wi-Fi through network debugging (ADB) — no cable, no drivers. Download ADB (official platform-tools from Google, checksum verified) by a button; connect by address (port 5555 added automatically) or find devices on the LAN; list apps with type/state/size; clear cache and background memory; disable, remove for the current user and restore; system UI, launcher and keyboard are protected.

## Settings

- **Look** — theme (Terminal green/amber/white, Console, Console light), effects, card rows visibility and order, quiet in fullscreen.
- **Data** — history, alerts, thresholds, import/export of settings and rules to a single `*.swpack` file.
- **System** — administrator mode (available only for the copy installed in `Program Files`), run at sign-in, check for updates, driver/system options.

## Privacy and network use

SysWidget has no telemetry and does not send your data anywhere. Network is used only by your action:

- checking and installing updates;
- pinging the host you specified in `net.json`;
- resolving a host name by a button (query to your DNS server);
- “Search the web” and “VirusTotal” open your regular browser — the widget only computes the SHA-256 locally;
- local web panel — only in your LAN, with a token, when started by you;
- downloading ADB platform-tools from `dl.google.com` by a button.

## Troubleshooting

- **The card disappeared** — check the tray icon and double-click it; launching the exe again also shows the card.
- **Settings are not saved** — check `error.log` in the data folder; on a read-only USB stick remove `portable.flag` or copy the folder to your profile.
- **GPU percent shows “—”** — some Windows/driver combinations do not expose GPU counters.
- **The program does not start** — make sure `SysWidget.exe.config` is next to `SysWidget.exe` and .NET Framework 4.8 is installed.
- **Not enough rights** — enable Administrator mode (Settings → System) for services, connections, per-process traffic, SSD temperature/wear.
- **Broken config** — start with `--safe`; damaged files are saved aside with a `.broken-…` mark.

## Removal

1. Menu → Exit. If “Run at sign-in” was enabled, disable it before exiting.
2. If Administrator mode was enabled, turn it off in Settings (or run `SysWidget.exe --admin-off`).
3. Delete the SysWidget folder and `%LOCALAPPDATA%\SysWidget`.
4. Optional: remove the desktop/Start shortcut.
5. If you disabled startup entries and need them back, re-enable them first (StartupApproved flags remain in your registry branch); return delayed entries to “No delay”.

## Building from source

See [CONTRIBUTING.md](../CONTRIBUTING.md) and [README.md](../README.md).
