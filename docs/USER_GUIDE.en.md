# SysWidget — User Guide (English)

> Версия на русском языке: [КАК ЗАПУСТИТЬ.txt](../КАК%20ЗАПУСТИТЬ.txt).
> This guide is a concise English companion to the full Russian manual. The in-app interface is available in both languages (Settings → Interface language / Язык).

## What is SysWidget

SysWidget is a lightweight Windows 10/11 widget. A small card on the desktop shows live CPU, RAM, disk, GPU, network and wireless peripheral battery levels. The **“▦”** button opens the monitoring window with sections:

**Monitor · Processes · Startup · Actions · Diagnostics · Network · History**

Everything runs locally. No drivers, no telemetry, no account, no mandatory installation. The widget always runs as administrator: a copy in `Program Files` starts without UAC prompts via a scheduled task, from a writable folder it asks for UAC on every start.

## Installation

### One PowerShell command

Run in PowerShell (unpacking needs no administrator rights; the widget will ask for UAC on start):

```powershell
$ErrorActionPreference='Stop';[Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12;$r=Invoke-RestMethod 'https://api.github.com/repos/sokolov-alex-1988/SysWidget/releases/latest' -Headers @{'User-Agent'='SysWidget'};$a=$r.assets|Where-Object{$_.name -like '*-portable.zip'}|Select-Object -First 1;$s=$r.assets|Where-Object{$_.name -eq ($a.name+'.sha256')}|Select-Object -First 1;$d="$env:LOCALAPPDATA\Programs\SysWidget";$z="$env:TEMP\$($a.name)";$wc=New-Object Net.WebClient;$wc.Headers.Add('User-Agent','SysWidget');$wc.DownloadFile($a.browser_download_url,$z);if($s){if($wc.DownloadString($s.browser_download_url) -notmatch (Get-FileHash $z -Algorithm SHA256).Hash){throw 'SHA-256 mismatch'}};New-Item -ItemType Directory -Force $d|Out-Null;Expand-Archive $z $d -Force;$e="$d\SysWidget\SysWidget.exe";$w=New-Object -ComObject WScript.Shell;$l=$w.CreateShortcut("$([Environment]::GetFolderPath('Desktop'))\SysWidget.lnk");$l.TargetPath=$e;$l.WorkingDirectory=Split-Path $e;$l.IconLocation="$(Join-Path (Split-Path $e) 'icon.ico'),0";$l.Save();Start-Process $e
```

The script downloads the latest release, verifies its SHA-256, unpacks to `%LOCALAPPDATA%\Programs\SysWidget`, creates a desktop shortcut and starts the widget.

### Manually / portable

1. Download `SysWidget-2.0.26-portable.zip` from Releases.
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
| `Ctrl+1 … Ctrl+7` | Switch sections |
| `F5` | Refresh the current tab |
| `Ctrl+S` | Save the table as CSV |
| `Esc` | Close the window |

## The card

- Shows RAM, CPU, each disk, GPU, network and peripheral charge.
- Drag the bottom-right corner to resize the card (60–125%); the scale is remembered. The Scale chips in Settings are 90–125%.
- Any row can be hidden in Settings → Look (or through the card menu).
- Click a row to see the top processes loading the system; end a process only after confirmation. The Network row panel also shows the current top talker and its speed (“Top talker: chrome.exe · 2.3 MB/s”).
- The tray icon shows alerts; the right-click menu has Show/Hide, Free memory, Alerts, Peripherals, Always on top, Run at sign-in, Monitoring window, Settings, Exit.
- Memory release (“⚡”) works only when RAM is really low and touches idle background programs only.

## Monitoring window

Top menu: File, View, Actions, Tools, Help. Below it are one-word section tabs with one-word sub-tabs: Processes, Startup (Startup, Services, Scheduler), Actions (Boost, Fixes, Games, Autopilot, Undo), Diagnostics (Logs, Checks, Disks, Updates, Apps, Drivers, Devices, Battery, Tools), Network, History (Load, Journal).

Any table can be saved as CSV or copied; column widths are remembered. Drag a header border to resize a column; double-click it to fit the column to its widest value (never narrower than the header). `Ctrl+K` opens the command palette with fuzzy search, history and actions on processes, services, tasks and startup entries.

### 1. Monitor

CPU and GPU charts with per-core mini-charts, core/thread count, Load avg, uptime and period switch (1 min / 10 min / 1 h / 24 h); RAM with maker and speed; disks with I/O, free space, SMART and “lasts about N days”; network chart and top processes. The GPU block also shows temperature, core and memory clocks and fan speed when the card reports them (NVIDIA via NVML, AMD via ADL; values the vendor API does not give are read through WDDM, the same way Windows Task Manager does, and temperature also falls back to NVAPI on NVIDIA; Intel integrated graphics hide these lines). Themes: **Dark** (warm near-black) and **Light** (warm light); accents: **Green**, **Amber**, **Blue** (Settings → Look → Accent, applied after restart).

### 2. Processes

Table with icon, product, risk bar (click for reasons), startup, CPU, RAM, disk, network, per-process traffic, PID, company and path. Actions: end process (system processes protected), suspend/resume, free process memory, quarantine, create rule, open folder, web search, VirusTotal (SHA-256 is computed locally and opened in the browser; the file itself is never uploaded).

- **Quarantine** — a program is ended on every start (the file is not deleted); manage it in Actions → Autopilot → Quarantine.
- **Program rules** — permanent priority and/or CPU/RAM limits with an action (notify, lower priority, end).

### 3. Startup

- **Startup entries** — registry Run keys, Startup folders, scheduled tasks and third-party services, with impact, risk and signature. Disable/enable without deleting; delay start (10 s … 5 min; the widget must be set to run at sign-in for registry/folder entries); alert about new entries; **Hidden places…** window (IFEO, AppInit_DLLs, Winlogon, WMI subscriptions, RunOnce, Explorer add-ons): risk score, “Why” and “What to do” per entry, “Remove entry” (with confirmation; Winlogon/AppInit are restored to standard Windows values), “Open folder”, “All / Suspicious / Show ignored” filters and “Ignore / Restore” (stored in `hidden-ignore.txt`, ignored entries are excluded from the Assistant report).
- **Speed up boot…** — wizard: Windows boot-time history from the Diagnostics-Performance log, batch delayed start for third-party programs, tasks and services (15 s … 2 min), disabling noticeable startup entries, and a reversible Fast Startup switch. Nothing changes without confirmation; every change goes to Actions → Checkpoints & undo → Undo.
- **Services** — start/stop/restart, startup type including delayed auto-start.
- **Scheduler** — all Windows tasks: run, stop, enable, disable.

### 4. Actions

- **Boost** — 0–100 PC score, problem table with fixes, “Boost PC” safe pass (caches, memory, high-performance plan) with a before → after score notification, “Running now” chips.
- **Fixes** — 32 confirmed actions with category buttons above the table (All, Network, System, Disks, Memory, Shell, Sound and devices; column widths are remembered per category): DNS cache, IP renew, Winsock, TCP/IP, ARP, WinHTTP proxy, adapter restart, browser proxy reset, DNS to automatic, DNS Client restart, firewall reset, sfc, DISM, time sync, Windows Update reset, power plans restore, chkdsk /f, TRIM/optimize, memory check, automatic page file, Delivery Optimization cache cleanup, Temp folder cleanup, Explorer/printer/icon and font cache/Store cache/Start menu and search/audio/Bluetooth restarts, hardware rescan.
- **Games** — “Before playing” checklist (display refresh rate, power plan, free RAM/disk, CPU frequency, AC power, background programs, overlays and recording); “Prepare for game”; reversible switches for Game DVR, Windows Game Mode and HAGS; switches for quiet in fullscreen and the Game profile in fullscreen; Game profile options.
- **Autopilot** — automation “condition (or two conditions AND/OR) → action” with schedule and daily limit, rule suggestions from repeated manual actions, profiles Work / Game / Quiet / Economy, program rules (priority, CPU/RAM limits), quarantine.
- **Undo** — state checkpoints and diff/restore; System changes (new services, startup, tasks, firewall rules, drivers; “After Windows update” button); Install watch (snapshot before installation and what appeared); Undo journal of reversible changes (services, startup, tasks, power plan, rules, firewall, start delay).

### 5. Diagnostics

Logs:
- **Errors and warnings** — System/Application event logs, deduplicated, with explanations; web search with paths, user name and e-mail stripped.
- **Blue screens and crashes** — BSOD codes with advice, unexpected restarts, mini dumps.
- **Failing programs**, **Slow boot** (slowdown log from Windows events).

Checks:
- **Assistant** — a “what to do” report sorted by priority: “Do now”, “Recommended”, “Needs a check”, “OK”. It covers Windows updates, optional drivers from Windows Update, apps (winget), devices with errors, third-party drivers older than 5 years, the video driver older than 2 years, protection, free space, disks, startup items, 24 h system errors, memory leaks, restart pending, temperature, battery and all security checks. “Update selected” (or a double-click) runs the row action: install Windows updates, install drivers from Windows Update (matched to devices by hardware ID), update apps via winget (a visible winget window; the report refreshes once it closes), run the driver search for devices with errors (pnputil /scan-devices, may ask for UAC); other rows open the matching section. Nothing is installed without confirmation, and the computer never restarts by itself. The local check uses no internet. It includes the former PC health summary — 11 checks: updates, free space, disk health, startup items, 24 h system errors, uptime, memory leaks, restart pending, protection (firewall and antivirus), CPU temperature (Windows ACPI sensor; “sensor unavailable” if absent) and battery (charge and AC/battery state; desktops show “no battery”). The “Check versions online…” button runs the regular Windows Update and winget check, but first warns which sites are queried (Windows Update and winget, Microsoft) and what is sent (the Windows version, names and versions of installed apps and drivers; logins, serial numbers, file names and the user name are not sent; the server sees the IP address). Buttons: “Check”, “Local only”, “Cancel” and “Remember — do not ask again”; re-enable the warning in Settings → Data → “Assistant: warn before the internet”. Third-party drivers older than 5 years and the video driver older than 2 years appear only when Windows Update actually offers a matching update, with an “Install driver” button; vendor websites are not queried.
- **PC passport** — hardware and Windows summary.
- **Security check** — 17 checks with a traffic-light verdict and advice (firewall, antivirus, updates, UAC, Secure Boot, TPM, BitLocker, RDP, SMBv1, auto-logon, guest account, open ports, hosts, proxy, DNS, hidden startup locations).

Disks:
- **Disk health** — SMART status, free space forecast, disk errors, restore points.
- **Disk usage** — largest folders/files and duplicate search (from 1 MB; extras can go to the Recycle Bin).
- **Disk cleanup** — counts first, deletes after confirmation. Safe categories: temp files, error reports, icon/thumbnail/shader/browser caches. Opt-in irreversible categories (off by default): browser history and cookies; recent documents and paths; Jump Lists; clipboard; recent programs list; Recycle Bin. “Deep cleanup…” handles WinSxS component store, old restore points and Windows.old after confirmation. **Shredder** permanently deletes selected files (random-data overwrite, rename, delete; protects system locations and SysWidget's own files).

Updates:
- **Updates** — Windows updates, optional drivers and apps via winget with download sizes. Every updateable row has a tick in the “Update” column (all ticked by default; click the tick or double-click the row to toggle). The “Update” button installs only the selected items: Windows updates as one batch, optional drivers one by one, then the selected apps in a single visible winget window; it asks for confirmation, never restarts automatically, and the list is re-checked afterwards. With nothing ticked (or nothing to update) it checks for updates again; a list older than 5 minutes refreshes itself when the section is opened. The status line shows how many items are selected and the download size. “Windows Update” opens the system Windows Update. Search/install progress is shown only in the centre pill.

Apps:
- **Installed programs** — version, publisher, size; runs the program's own uninstaller and finds leftovers. Batch uninstall: tick programs in the “Uninstall” column and press “Uninstall selected” (double-clicking a row also toggles the tick) — uninstallers run one after another and leftovers of all removed programs are collected into one combined checklist.

Drivers:
- **Drivers** — signature check, view only.

Devices:
- **USB and devices** — connected devices, errors, history.

Battery:
- **Battery** — laptop battery charge, wear, forecast, “who drains the battery”, economy auto profile.

Tools:
- **Why is this file busy** — shows processes/services holding a file (Restart Manager).
- **Black box** — records 60 seconds while the PC is slow and reports what got in the way; changes nothing.

Any table can be saved as CSV (Ctrl+S).

### 6. Network

Connections (TCP/UDP with processes; close a connection; resolve host), Log (who, when, where with volumes and server names), DNS (per-process queries), Adapters (speed, IP/MAC, live chart), Neighbors (ARP/IPv6 neighbors, vendor by MAC), Check (ping with latency/loss chart, traceroute, TCP port, DNS lookup), Wi-Fi (nearby networks, signal, channel, band, security, channel load and advice), Blocks (two Windows Firewall rules per program). Log and DNS data live in memory only (~20,000 connections, ~5,000 queries); packet contents are never read. In the Log and DNS screens the **“pktmon capture (30 s)”** button starts the built-in Windows Packet Monitor (`pktmon.exe`, Windows 10 1809+) in a visible console with administrator rights: for 30 seconds packet headers and the first 128 bytes are recorded, then `pktmon-date-time.pcapng` is saved to the data folder (open it in Wireshark); nothing is sent anywhere. The widget also raises an alert and a journal entry when a new TCP port starts listening on a non-loopback interface or a new program starts listening on a known port (known “port + program” pairs are kept in `ports-known.txt`; the first run records the current ports as the baseline; UDP is not tracked).

### 7. History

Load by day (30 days) and hour (7 days): CPU, RAM, GPU, disk and network, plus disk latency (ms), CPU frequency (MHz), throttling — how far the frequency is below nominal (%) — and page faults per second (average and peak; older hours without the new metrics show “—”); **Journal** — the log of alerts and user actions (all / alerts / actions).

## Settings

- **Look** — theme (Dark / Light), accent (Green / Amber / Blue), scan lines and text glow, card rows visibility and order, quiet in fullscreen.
- **Data** — history, alerts, thresholds, import/export of settings and rules to a single `*.swpack` file.
- **System** — run at sign-in, check for updates, driver/system options.

## Privacy and network use

SysWidget has no telemetry and does not send your data anywhere. Network is used only by your action:

- checking and installing updates;
- pinging the host you specified in `net.json`;
- resolving a host name by a button (query to your DNS server);
- “Search the web” and “VirusTotal” open your regular browser — the widget only computes the SHA-256 locally.

## Troubleshooting

- **The card disappeared** — check the tray icon and double-click it; launching the exe again also shows the card.
- **Settings are not saved** — check `error.log` in the data folder; on a read-only USB stick remove `portable.flag` or copy the folder to your profile.
- **GPU percent shows “—”** — some Windows/driver combinations do not expose GPU counters.
- **No GPU temperature/clocks/fan** — only discrete NVIDIA and AMD cards report them via the driver’s own libraries (NVML/ADL), WDDM (as Windows Task Manager does) or NVAPI (NVIDIA temperature); Intel integrated graphics, or drivers that do not expose them, hide the lines.
- **The program does not start** — make sure `SysWidget.exe.config` is next to `SysWidget.exe` and .NET Framework 4.8 is installed.
- **An action is refused** — the widget runs as administrator only: accept the UAC prompt at start (a copy in `Program Files` starts elevated without prompts via a scheduled task).
- **Broken config** — start with `--safe`; damaged files are saved aside with a `.broken-…` mark.

## Removal

1. Menu → Exit. If “Run at sign-in” was enabled, disable it before exiting.
2. Delete the SysWidget folder and `%LOCALAPPDATA%\SysWidget`.
3. Optional: remove the “SysWidget Elevation” scheduled task (created when starting from `Program Files`; harmless).
4. Optional: remove the desktop/Start shortcut.
5. If you disabled startup entries and need them back, re-enable them first (StartupApproved flags remain in your registry branch); return delayed entries to “No delay”.

## Building from source

See [CONTRIBUTING.md](../CONTRIBUTING.md) and [README.md](../README.md).
