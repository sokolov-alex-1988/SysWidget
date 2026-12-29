// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace SysWidget
{
    /// <summary>
    /// «Диагностика → Проверки → Помощник» (режим 17): сводный отчёт «что сделать» и кнопка действия «Обновить выбранное»:
    /// установить обновления Windows, необязательные драйверы Центра обновления (в т. ч. сопоставленные с устройством
    /// по идентификатору оборудования), обновить программы через winget, запустить поиск драйверов для устройств с ошибкой.
    /// Локальная часть без сети; точные версии обновлений дают Центр обновления Windows и winget (Updates) после
    /// предупреждения в диалоге. Ничего не устанавливается без подтверждения и без нажатия кнопки.
    /// </summary>
    public sealed partial class Dashboard
    {
        List<PcRow> _asst;
        AsstParts _asstParts;
        bool _asstBusy;                 // идёт локальный сбор данных
        bool _asstWait;                 // ждём фоновые проверки (журнал, автозагрузка, диски, обновления) и пересоберём отчёт
        DateTime _asstAt = DateTime.MinValue, _asstWaitAt = DateTime.MinValue;
        bool _asstOnline;               // идёт интернет-проверка версий (запущена из «Помощника»)
        DispatcherTimer _asstTimer;
        readonly List<UIElement> _dxAsstOnly = new List<UIElement>();
        TextBlock _dxAsstBtnText;
        readonly List<string> _asstDrvQueue = new List<string>();
        int _asstDrvDone, _asstDrvFailed;
        bool _asstDrvReboot;
        readonly List<string> _asstDrvLog = new List<string>();

        bool AsstScansBusy() { return WinEvents.Busy || Autostart.Busy || DiskHealth.Busy; }
        bool AsstBgBusy() { return AsstScansBusy() || Updates.Busy || Updates.Installing; }

        void AsstTimerStart()
        {
            if (_asstTimer == null)
            {
                _asstTimer = new DispatcherTimer();
                _asstTimer.Interval = TimeSpan.FromMilliseconds(300);
                _asstTimer.Tick += delegate { AsstTimerTick(); };
            }
            if (!_asstTimer.IsEnabled) _asstTimer.Start();
        }

        void AsstTimerTick()
        {
            bool changed = false;
            if (_asstOnline && !Updates.Busy && !Updates.Installing)
            {
                _asstOnline = false;
                if (!_asstBusy) { AsstCompose(); changed = true; }
            }
            bool scans = AsstBgBusy() && (DateTime.Now - _asstWaitAt).TotalSeconds < 120;
            if (_asstWait && !scans)
            {
                _asstWait = false;
                if (!_asstBusy) { AsstCompose(); changed = true; }
            }
            if (!_asstOnline && !_asstWait) _asstTimer.Stop();
            if (changed && _dxMode == DxMode.Assistant && _dx != null) DxFill();
        }

        /// <summary>Локальная проверка: фоновый сбор (без сети) и пересборка отчёта. Сеть не используется.</summary>
        void AsstRefresh()
        {
            if (_asstBusy) return;
            if (_asstOnline && Updates.Busy) return;
            _asstBusy = true;
            _asst = null;
            try
            {
                // те же фоновые проверки, что у «Состояния ПК», но без сетевого Updates.Run:
                // обновления в интернете Помощник проверяет только по кнопке с предупреждением
                if ((DateTime.Now - WinEvents.Checked).TotalMinutes > 5) WinEvents.Run(null);
                if ((DateTime.Now - Autostart.Checked).TotalMinutes > 5) Autostart.Run(null);
                DiskHealth.Ensure(null);
            }
            catch (Exception ex) { ErrorLog.Write("assistant scans", ex); }
            DxAsync(delegate { return Assistant.Collect(); }, delegate(object o)
            {
                _asstBusy = false;
                _asstParts = o as AsstParts;
                if (_asstParts == null) _asstParts = new AsstParts();
                AsstCompose();
                if (_dxMode == DxMode.Assistant && _dx != null) DxFill();
            });
        }

        /// <summary>Кнопка «Проверить версии в интернете…»: предупреждение (если не отключено в настройках) и проверка Updates.</summary>
        void AsstOnlineClick()
        {
            if (Updates.Installing)
            {
                DarkDialog.Show(_win, Lang.S("Подождите: идёт установка обновлений.", "Please wait: updates are being installed right now."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (Updates.Busy || _asstOnline)
            {
                DarkDialog.Show(_win, Lang.S("Подождите: проверка обновлений уже идёт.", "Please wait: an update check is already running."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (Prefs.AssistantNetAsk)
            {
                bool remember;
                int res = AssistantNetDialog.Show(_win, out remember);
                if (res == 2) return;
                if (remember) { Prefs.AssistantNetAsk = false; Prefs.Save(); }
                if (res == 1) { AsstRefresh(); return; }
            }
            _asstOnline = true;
            AsstTimerStart();
            Updates.Run(delegate
            {
                // окончание проверит таймер (он работает в потоке интерфейса)
            });
            if (_dxMode == DxMode.Assistant) DxFill();
        }

        List<PcRow> DxAsstItems()
        {
            if ((_asst == null && !_asstBusy && !_asstOnline) || (_asst != null && (DateTime.Now - _asstAt).TotalMinutes > 5 && !_asstBusy && !_asstOnline))
                AsstRefresh();
            return _asst;
        }

        GridColumn[] DxAsstColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Важность", "Priority"), Width = 170, Min = 80, Text = delegate(object o) { return ((PcRow)o).Kind; },
                    Color = delegate(object o) { return AsstColor(((PcRow)o).Severity); },
                    Compare = delegate(object a, object b) { PcRow x = (PcRow)a, y = (PcRow)b; int c = x.Severity.CompareTo(y.Severity); return c != 0 ? c : x.Count.CompareTo(y.Count); } },
                new GridColumn { Title = Lang.S("Что проверить", "Check"), Width = 250, Min = 100, Text = delegate(object o) { return ((PcRow)o).Name; }, Color = delegate(object o) { return Theme.TextHi; } },
                new GridColumn { Title = Lang.S("Сейчас", "Now"), Width = 320, Min = 100, Text = delegate(object o) { return ((PcRow)o).Ver; }, Color = delegate(object o) { return Theme.TextLabel; } },
                new GridColumn { Title = Lang.S("Что сделать", "What to do"), Width = 460, Min = 120, Flex = true, Text = delegate(object o) { return ((PcRow)o).Detail; }, Color = delegate(object o) { return Theme.TextHi; } }
            };
        }

        static string AsstColor(int sev)
        {
            return sev == 0 ? Theme.WarnColor : sev == 1 ? Theme.BattMidColor : sev == 2 ? Theme.TextLabel : Theme.OkColor;
        }

        static string AsstActLabel(string act)
        {
            if (act == "win") return Lang.S("Установить обновления", "Install updates");
            if (act == "drv") return Lang.S("Установить драйвер", "Install driver");
            if (act == "drvall") return Lang.S("Установить драйверы", "Install drivers");
            if (act == "apps") return Lang.S("Обновить программы", "Update apps");
            if (act == "scan") return Lang.S("Найти драйверы", "Find drivers");
            return Lang.S("Открыть раздел", "Open section");
        }

        /// <summary>Надпись кнопки действия зависит от выбранной строки: «Установить драйвер», «Обновить программы», «Открыть раздел»…</summary>
        void AsstUpdateButton(PcRow r)
        {
            if (_dxAsstBtnText == null) return;
            bool act = r != null && !string.IsNullOrEmpty(r.Act);
            bool nav = r != null && !act && (r.GoMode >= 0 || r.GoTab >= 0);
            _dxAsstBtnText.Text = r == null ? Lang.S("Обновить выбранное", "Update selected")
                : act ? AsstActLabel(r.Act)
                : nav ? Lang.S("Открыть раздел", "Open section")
                : Lang.S("Нет действия", "No action");
            _dxAsstBtnText.Foreground = Theme.B(act ? Theme.Accent : Theme.TextHi);
        }

        void AsstAdd(List<PcRow> rows, int sev, string name, string now, string action, string why, int goTab, int goMode, string act, string actArg)
        {
            var r = new PcRow();
            r.Severity = sev;
            r.Kind = sev == 0 ? Lang.S("Сделать обязательно", "Do now")
                : sev == 1 ? Lang.S("Желательно", "Recommended")
                : sev == 2 ? Lang.S("Требует проверки", "Needs a check")
                : Lang.S("В порядке", "OK");
            r.Name = name ?? "";
            r.Ver = now ?? "";
            r.Detail = action ?? "";
            r.Hint = why ?? "";
            r.GoTab = goTab;
            r.GoMode = goMode;
            r.Act = act ?? "";
            r.ActArg = actArg ?? "";
            rows.Add(r);
        }

        /// <summary>Сводка по важности для строки состояния.</summary>
        string AsstSummary()
        {
            if (_asst == null || _asst.Count == 0) return "";
            int red = 0, yel = 0, unk = 0, ok = 0;
            foreach (PcRow r in _asst)
            {
                if (r.Severity == 0) red++;
                else if (r.Severity == 1) yel++;
                else if (r.Severity == 2) unk++;
                else ok++;
            }
            var parts = new List<string>();
            if (red > 0) parts.Add(Lang.S("сделать обязательно: ", "do now: ") + red);
            if (yel > 0) parts.Add(Lang.S("желательно: ", "recommended: ") + yel);
            if (unk > 0) parts.Add(Lang.S("требует проверки: ", "to check: ") + unk);
            parts.Add(Lang.S("в порядке: ", "OK: ") + ok);
            return string.Join(" · ", parts.ToArray());
        }

        static string AsstDriversArg(List<WinDriverInfo> list)
        {
            var t = new List<string>();
            foreach (WinDriverInfo d in list) t.Add(d.Title);
            return string.Join("\n", t.ToArray());
        }

        /// <summary>Сборка отчёта из локальных данных (поток интерфейса): кэш обновлений, драйверы, устройства, защита, «Состояние ПК».</summary>
        void AsstCompose()
        {
            var rows = new List<PcRow>();
            AsstParts p = _asstParts ?? new AsstParts();

            // ---- проверки «Состояния ПК» (кроме обновлений — они разобраны ниже)
            HVal[] h = null;
            try { h = ComputeHealth(); } catch (Exception ex) { ErrorLog.Write("assistant health", ex); }
            string[] hnames = HealthCheckNames();

            // ---- обновления Windows и программы (из кэша Updates; в интернет уходит только кнопка с предупреждением)
            if (Updates.Installing)
                AsstAdd(rows, 2, Lang.S("Обновления Windows", "Windows updates"), Lang.S("идёт установка…", "installing…"),
                    Lang.S("Дождитесь окончания установки; после неё может понадобиться перезагрузка.", "Wait for the installation to finish; a restart may be required afterwards."), "", 12, -1, "", "");
            else if (Updates.Busy)
                AsstAdd(rows, 2, Lang.S("Обновления Windows и программы", "Windows updates and apps"), Lang.S("идёт проверка…", "checking…"),
                    Lang.S("Дождитесь окончания проверки — список обновится сам.", "Wait for the check to finish — the list will refresh itself."), "", 12, -1, "", "");
            else if (Updates.Checked == DateTime.MinValue)
                AsstAdd(rows, 2, Lang.S("Обновления Windows, драйверы и программы", "Windows updates, drivers and apps"), Lang.S("не проверялись", "not checked"),
                    Lang.S("Нажмите «Проверить версии в интернете…»: Windows и winget сообщат, что доступно.", "Press “Check versions online…”: Windows and winget will report what is available."),
                    Lang.S("Без интернета точный список обновлений неизвестен. Запрос уйдёт в Центр обновления Windows (Microsoft) и winget (Microsoft) — перед отправкой виджет спросит разрешение и покажет, что передаётся.",
                           "The exact update list is unknown without the internet. The request goes to Windows Update (Microsoft) and winget (Microsoft) — before sending, the widget asks for permission and shows what is sent."),
                    12, -1, "", "");
            else
            {
                if (Updates.WinTitles.Count > 0)
                {
                    long sz = 0;
                    foreach (long x in Updates.WinSizes) sz += x;
                    string now = Updates.WinTitles.Count + (sz > 0 ? Lang.S(" · около ", " · about ") + DiskMap.Fmt(sz) : "") + " · " + Lang.S("проверено в ", "checked at ") + Updates.Checked.ToString("HH:mm", CultureInfo.InvariantCulture);
                    AsstAdd(rows, 0, Lang.S("Обновления Windows", "Windows updates"), now,
                        Lang.S("Нажмите «Установить обновления» — скачает и установит без перезагрузки; после может понадобиться перезагрузить компьютер.", "Press “Install updates” — it downloads and installs without restarting; a restart may be needed afterwards."),
                        Lang.S("Обновления Windows содержат исправления безопасности и ошибок — их ставят в первую очередь. Список получен от Центра обновления Windows.",
                               "Windows updates include security and bug fixes — install them first. The list comes from Windows Update."),
                        12, -1, "win", "");
                }
                else if (Updates.WinError.Length > 0)
                    AsstAdd(rows, 2, Lang.S("Обновления Windows", "Windows updates"), Lang.S("не удалось проверить: ", "check failed: ") + Updates.WinError,
                        Lang.S("Проверьте подключение к интернету и нажмите «Проверить версии в интернете…» ещё раз.", "Check the internet connection and press “Check versions online…” again."), "", 12, -1, "", "");
                else
                    AsstAdd(rows, 3, Lang.S("Обновления Windows", "Windows updates"), Lang.S("актуальны · проверено в ", "up to date · checked at ") + Updates.Checked.ToString("HH:mm", CultureInfo.InvariantCulture),
                        Lang.S("Ничего делать не нужно.", "Nothing to do."), "", 12, -1, "", "");

                if (Updates.Apps.Count > 0)
                {
                    string names = "";
                    for (int i = 0; i < Updates.Apps.Count && i < 3; i++)
                    {
                        AppUpdate a = Updates.Apps[i];
                        names += (i > 0 ? "; " : "") + a.Name + " " + a.Version + " → " + a.Available;
                    }
                    AsstAdd(rows, 1, Lang.S("Программы (winget)", "Apps (winget)"), Updates.Apps.Count + ": " + names,
                        Lang.S("Нажмите «Обновить программы» — откроется окно winget и обновит всё; после закрытия окна отчёт обновится сам.", "Press “Update apps” — a winget window opens and updates everything; once it closes the report refreshes itself."),
                        Lang.S("Свежие версии программ закрывают уязвимости и ошибки; точные версии сообщает winget (Microsoft).", "Newer app versions fix vulnerabilities and bugs; exact versions come from winget (Microsoft)."),
                        12, -1, "apps", "");
                }
                else if (Updates.AppError.Length > 0)
                    AsstAdd(rows, 2, Lang.S("Программы (winget)", "Apps (winget)"), Lang.S("не удалось проверить: ", "check failed: ") + Updates.AppError,
                        Lang.S("Проверьте, установлен ли «App Installer» (winget), и нажмите «Проверить версии в интернете…» ещё раз.", "Check that App Installer (winget) is installed and press “Check versions online…” again."), "", 12, -1, "", "");
                else
                    AsstAdd(rows, 3, Lang.S("Программы (winget)", "Apps (winget)"), Lang.S("актуальны", "up to date"), Lang.S("Ничего делать не нужно.", "Nothing to do."), "", 12, -1, "", "");
            }

            // ---- устройства с ошибкой и драйверы: сопоставление с необязательными драйверами Центра обновления
            List<WinDriverInfo> infos = Updates.WinDriverInfos ?? new List<WinDriverInfo>();
            bool checkedUpd = Updates.Checked != DateTime.MinValue && !Updates.Busy && !Updates.Installing;
            bool[] used = new bool[infos.Count];
            var errDevs = new List<PnpDevice>();
            foreach (PnpDevice d in p.Devices) if (d.Error != 0) errDevs.Add(d);

            if (errDevs.Count == 0)
                AsstAdd(rows, 3, Lang.S("Устройства с ошибкой", "Devices with errors"), Lang.S("не найдено", "none found"), Lang.S("Ничего делать не нужно.", "Nothing to do."), "", -1, 11, "", "");
            else
            {
                int shown = 0;
                foreach (PnpDevice d in errDevs)
                {
                    if (shown++ >= 6) break;
                    string nm = d.Name.Length > 0 ? d.Name : "?";
                    WinDriverInfo upd = checkedUpd ? Assistant.UpdateFor(p, d.Id) : null;
                    if (upd != null)
                    {
                        int ui = AsstInfoIndex(infos, upd.Title);
                        if (ui >= 0) used[ui] = true;
                        AsstAdd(rows, 0, Lang.S("Устройство с ошибкой: ", "Device with error: ") + nm + " (" + d.Error.ToString(CultureInfo.InvariantCulture) + ")",
                            Lang.S("доступно обновление драйвера: ", "driver update available: ") + upd.Title,
                            Lang.S("Нажмите «Установить драйвер» — скачает и установит драйвер из Центра обновления; после может понадобиться перезагрузка.", "Press “Install driver” — it downloads and installs the driver from Windows Update; a restart may be needed afterwards."),
                            Lang.S("Windows пометила устройство кодом ошибки (например, 28 — нет драйвера, 43 — устройство сообщило о сбое). Найдено подходящее обновление по идентификатору оборудования.", "Windows flagged the device with an error code (e.g. 28 — no driver, 43 — the device reported a failure). A matching update was found by hardware ID."),
                            -1, 11, "drv", upd.Title);
                    }
                    else
                    {
                        AsstAdd(rows, 0, Lang.S("Устройство с ошибкой: ", "Device with error: ") + nm + " (" + d.Error.ToString(CultureInfo.InvariantCulture) + ")",
                            Lang.S("драйвер не найден в Центре обновления", "no driver found in Windows Update"),
                            Lang.S("Нажмите «Найти драйверы» — Windows заново опросит устройства и поищет драйверы (pnputil /scan-devices; может появиться запрос UAC).", "Press “Find drivers” — Windows re-scans the devices and looks for drivers (pnputil /scan-devices; a UAC prompt may appear)."),
                            Lang.S("Windows пометила устройство кодом ошибки (например, 28 — нет драйвера, 43 — устройство сообщило о сбое). Если поиск не поможет — установите драйвер с сайта производителя устройства.", "Windows flagged the device with an error code (e.g. 28 — no driver, 43 — the device reported a failure). If the search does not help, install the driver from the device maker's site."),
                            -1, 11, "scan", "");
                    }
                }
                if (errDevs.Count > 6)
                    AsstAdd(rows, 0, Lang.S("Устройства с ошибкой", "Devices with errors"), Lang.S("ещё ", "and ") + (errDevs.Count - 6) + Lang.S(" — см. раздел «Устройства»", " more — see the Devices section"),
                        Lang.S("Откройте раздел «Устройства»: двойной щелчок по этой строке.", "Open the Devices section: double-click this row."), "", -1, 11, "", "");
            }

            // ---- сторонние драйверы: предлагаем только то, для чего Центр обновления реально даёт обновление
            int third = 0, old = 0;
            DateTime cutoff = DateTime.Now.AddYears(-5);
            var olds = new List<DrvRow>();
            foreach (DrvRow d in p.Drivers)
            {
                if (d.IsMicrosoft || d.Company.Length == 0) continue;
                third++;
                if (d.Date != DateTime.MinValue && d.Date < cutoff) { old++; olds.Add(d); }
            }
            if (checkedUpd && olds.Count > 0)
            {
                olds.Sort(delegate(DrvRow a, DrvRow b) { return a.Date.CompareTo(b.Date); });
                var shownTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (DrvRow dr in olds)
                {
                    PnpDevice dev = Assistant.ByService(p, dr.Name);
                    if (dev == null || dev.Id.Length == 0) continue;
                    WinDriverInfo upd = Assistant.UpdateFor(p, dev.Id);
                    if (upd == null || !shownTitles.Add(upd.Title)) continue;
                    int ui = AsstInfoIndex(infos, upd.Title);
                    if (ui >= 0) used[ui] = true;
                    string devName = dev.Name.Length > 0 ? dev.Name : dr.Display;
                    AsstAdd(rows, 1, Lang.S("Драйвер устройства: ", "Device driver: ") + devName,
                        dr.Company + Lang.S(" · файл от ", " · file dated ") + dr.Date.ToString("MM.yyyy", CultureInfo.InvariantCulture) + Lang.S(" → доступно: ", " → available: ") + upd.Title,
                        Lang.S("Нажмите «Установить драйвер» — скачает и установит обновление из Центра обновления; после может понадобиться перезагрузка.", "Press “Install driver” — it downloads and installs the update from Windows Update; a restart may be needed afterwards."),
                        Lang.S("Драйвер старше 5 лет, и Центр обновления Windows предлагает для этого устройства обновление (сопоставлено по идентификатору оборудования).", "The driver is older than 5 years and Windows Update offers an update for this device (matched by hardware ID)."),
                        6, -1, "drv", upd.Title);
                }
            }

            // ---- драйвер видеокарты: строка с действием, только если Центр обновления даёт обновление
            DateTime vcut = DateTime.Now.AddYears(-2);
            foreach (AsstVideo v in p.Video)
            {
                if (v.Date == DateTime.MinValue) continue;
                PnpDevice dev = Assistant.DisplayByVideoName(p, v.Name);
                WinDriverInfo upd = checkedUpd && dev != null ? Assistant.UpdateFor(p, dev.Id) : null;
                int ui = upd != null ? AsstInfoIndex(infos, upd.Title) : -1;
                if (upd != null && ui >= 0 && !used[ui])
                {
                    used[ui] = true;
                    AsstAdd(rows, 1, Lang.S("Драйвер видеокарты: ", "Video driver: ") + v.Name,
                        Lang.S("драйвер от ", "driver dated ") + v.Date.ToString("MM.yyyy", CultureInfo.InvariantCulture) + Lang.S(" → доступно: ", " → available: ") + upd.Title,
                        Lang.S("Нажмите «Установить драйвер» — скачает и установит обновление из Центра обновления.", "Press “Install driver” — it downloads and installs the update from Windows Update."),
                        Lang.S("Видеодрайвер старше 2 лет, и Центр обновления Windows предлагает обновление для этого адаптера.", "The video driver is older than 2 years and Windows Update offers an update for this adapter."),
                        6, -1, "drv", upd.Title);
                }
                else if (v.Date >= vcut)
                    AsstAdd(rows, 3, Lang.S("Драйвер видеокарты: ", "Video driver: ") + v.Name, Lang.S("драйвер от ", "driver dated ") + v.Date.ToString("MM.yyyy", CultureInfo.InvariantCulture),
                        Lang.S("Ничего делать не нужно.", "Nothing to do."), "", 6, -1, "", "");
            }

            // ---- оставшиеся необязательные драйверы Центра обновления — одной строкой с установкой всех
            var rem = new List<WinDriverInfo>();
            for (int i = 0; i < infos.Count; i++) if (!used[i] && infos[i] != null) rem.Add(infos[i]);
            if (checkedUpd && rem.Count > 0)
            {
                string names = "";
                for (int i = 0; i < rem.Count && i < 2; i++) names += (i > 0 ? "; " : "") + rem[i].Title;
                AsstAdd(rows, 1, Lang.S("Драйверы из Центра обновления", "Drivers from Windows Update"), rem.Count + ": " + names,
                    Lang.S("Нажмите «Установить драйверы» — скачает и установит; после может понадобиться перезагрузка.", "Press “Install drivers” — it downloads and installs them; a restart may be needed afterwards."),
                    Lang.S("Это необязательные драйверы Центра обновления Windows. Они подходят устройствам этого ПК по идентификатору оборудования; ничего не устанавливается без вашего нажатия.", "These are optional Windows Update drivers. They match this PC's devices by hardware ID; nothing is installed without your click."),
                    12, -1, "drvall", AsstDriversArg(rem));
            }
            else if (checkedUpd && infos.Count == 0)
                AsstAdd(rows, 3, Lang.S("Драйверы из Центра обновления", "Drivers from Windows Update"),
                    third > 0 ? Lang.S("обновлений нет (сторонних драйверов: ", "no updates (third-party drivers: ") + third + (old > 0 ? Lang.S(", из них старше 5 лет: ", ", older than 5 years: ") + old : "") + ")" : Lang.S("обновлений нет", "no updates"),
                    Lang.S("Ничего делать не нужно.", "Nothing to do."),
                    Lang.S("Центр обновления Windows не предлагает обновлений драйверов для устройств этого ПК. Сайты производителей не опрашиваются.", "Windows Update offers no driver updates for this PC's devices. Vendor websites are not queried."),
                    6, -1, "", "");

            // ---- остальные проверки «Состояния ПК»
            if (h != null)
            {
                for (int i = 1; i < h.Length && i < hnames.Length; i++)
                {
                    HVal v = h[i];
                    int sev = v.L == 2 ? 0 : v.L == 1 ? 1 : v.L == 0 ? 3 : 2;
                    string name, act = "", why = "";
                    int goTab = -1, goMode = -1;
                    switch (i)
                    {
                        case 1:
                            name = Lang.S("Свободное место на диске", "Free disk space"); goMode = 10;
                            if (sev == 0) act = Lang.S("Срочно освободите место: откройте раздел «Занято на диске» и «Очистка диска».", "Free space urgently: open Disk usage and Disk cleanup.");
                            else if (sev == 1) act = Lang.S("Освободите место: откройте раздел «Занято на диске» и «Очистка диска».", "Free some space: open Disk usage and Disk cleanup.");
                            why = Lang.S("Когда на системном диске меньше 10 % свободного места, Windows и программы работают медленнее, а обновления могут не установиться.", "With less than 10 % free on the system drive Windows and apps run slower and updates may fail to install.");
                            break;
                        case 2:
                            name = Lang.S("Состояние дисков", "Disk health"); goMode = 9;
                            if (sev <= 1) act = Lang.S("Сделайте копию важных данных и проверьте диск (SMART, ошибки).", "Back up important data and check the drive (SMART, errors).");
                            why = Lang.S("Оценка по данным хранилища Windows: предупреждение о диске — повод сохранить данные заранее.", "Based on Windows storage data: a drive warning is a reason to back up data in advance.");
                            break;
                        case 3:
                            name = Lang.S("Автозагрузка", "Startup items"); goTab = 3;
                            if (sev == 1) act = Lang.S("Отключите ненужные программы в «Автозагрузке» — Windows будет запускаться быстрее.", "Turn off unneeded programs in Startup — Windows will start faster.");
                            break;
                        case 4:
                            name = Lang.S("Ошибки системы за сутки", "System errors in 24 h"); goMode = 0;
                            if (sev == 0) act = Lang.S("Откройте «Журналы → Ошибки и предупреждения» и посмотрите, что повторяется.", "Open Logs → Errors and warnings and see what repeats.");
                            else if (sev == 1) act = Lang.S("Посмотрите ошибки в «Журналы → Ошибки и предупреждения».", "Look through the errors in Logs → Errors and warnings.");
                            why = Lang.S("Критические события (сбои, перезагрузки, ошибки оборудования) за последние 24 часа.", "Critical events (crashes, restarts, hardware errors) in the last 24 hours.");
                            break;
                        case 5:
                            name = Lang.S("Время работы без перезагрузки", "Uptime without restart");
                            if (sev == 1) act = Lang.S("Перезагрузите компьютер: после долгой работы обновления и обслуживание применяются полностью.", "Restart the PC: after a long uptime updates and maintenance are fully applied.");
                            break;
                        case 6:
                            name = Lang.S("Утечки памяти", "Memory leaks"); goTab = 1;
                            if (sev == 1) act = Lang.S("Откройте «Процессы»: программа растёт в памяти — перезапустите её.", "Open Processes: the program keeps growing in memory — restart it.");
                            break;
                        case 7:
                            name = Lang.S("Ожидает перезагрузки", "Restart pending");
                            if (sev == 1) act = Lang.S("Перезагрузите компьютер, чтобы завершить установку обновлений или изменений.", "Restart the PC to finish installing updates or changes.");
                            break;
                        case 8:
                            name = Lang.S("Защита: брандмауэр и антивирус", "Protection: firewall and antivirus"); goMode = 5;
                            if (sev == 0) act = Lang.S("Откройте «Проверку безопасности» и включите защиту.", "Open Security check and turn protection on.");
                            else if (sev == 1) act = Lang.S("Откройте «Проверку безопасности».", "Open Security check.");
                            why = Lang.S("Брандмауэр и антивирус должны быть включены и обновлены.", "The firewall and antivirus should be on and up to date.");
                            break;
                        case 9:
                            name = Lang.S("Температура процессора", "CPU temperature"); goTab = 0;
                            if (sev == 0) act = Lang.S("Возможен перегрев: почистите вентиляцию и кулер, проверьте нагрузку.", "Possible overheating: clean the vents and cooler, check the load.");
                            else if (sev == 1) act = Lang.S("Процессор горячий: проверьте охлаждение и нагрузку.", "The CPU is hot: check cooling and load.");
                            break;
                        case 10:
                            name = Lang.S("Батарея", "Battery"); goTab = TabEnergy;
                            if (v.V == Lang.S("нет батареи", "no battery")) continue;
                            if (sev <= 1) act = Lang.S("Батарея почти разряжена — подключите зарядное устройство.", "The battery is nearly empty — plug in the charger.");
                            break;
                        default: continue;
                    }
                    if (sev == 3) { act = Lang.S("Ничего делать не нужно.", "Nothing to do."); why = ""; }
                    if (sev == 2 && act.Length == 0) act = Lang.S("Данные ещё собираются или недоступны — нажмите «Обновить».", "Data is still being collected or is unavailable — press “Refresh”.");
                    AsstAdd(rows, sev, name, v.V, act, why, goTab, goMode, "", "");
                }
            }

            // ---- проверка безопасности: в отчёт идут только замечания, если их нет — одна зелёная строка
            int secOk = 0, secBad = 0;
            foreach (PcRow s in p.Security)
            {
                if (s.Severity == 0) { secOk++; continue; }
                secBad++;
                int sev = s.Severity == 2 ? 0 : s.Severity == 1 ? 1 : 2;
                string act = s.Hint.Length > 0 ? s.Hint
                    : sev == 2 ? Lang.S("Откройте «Проверку безопасности» и посмотрите вручную.", "Open Security check and review manually.")
                    : Lang.S("Ничего делать не нужно.", "Nothing to do.");
                AsstAdd(rows, sev, Lang.S("Безопасность: ", "Security: ") + s.Name, s.Detail, act, "", -1, 5, "", "");
            }
            if (secBad == 0 && secOk > 0)
                AsstAdd(rows, 3, Lang.S("Проверка безопасности", "Security check"), Lang.S("пройдено проверок: ", "checks passed: ") + secOk, Lang.S("Ничего делать не нужно.", "Nothing to do."), "", -1, 5, "", "");

            // сортировка по важности: 0 — сделать обязательно, 1 — желательно, 2 — требует проверки, 3 — в порядке
            var sorted = new List<PcRow>(rows.Count);
            for (int sev = 0; sev <= 3; sev++)
                foreach (PcRow r in rows) if (r.Severity == sev) sorted.Add(r);
            for (int i = 0; i < sorted.Count; i++) sorted[i].Count = i;
            _asst = sorted;
            _asstAt = DateTime.Now;
            if (AsstBgBusy())
            {
                _asstWait = true;
                _asstWaitAt = DateTime.Now;
                AsstTimerStart();
            }
        }

        static int AsstInfoIndex(List<WinDriverInfo> infos, string title)
        {
            for (int i = 0; i < infos.Count; i++) if (infos[i] != null && string.Equals(infos[i].Title, title, StringComparison.Ordinal)) return i;
            return -1;
        }

        void DxAsstOpen(object o)
        {
            PcRow r = o as PcRow;
            if (r == null) return;
            if (r.GoMode >= 0) { OpenDiagMode(r.GoMode); return; }
            if (r.GoTab >= 0) SetTab(r.GoTab);
        }

        // ------------------------------------------------------------ действия «Помощника»

        /// <summary>Кнопка «Обновить выбранное» и двойной щелчок: выполняет действие строки или открывает её раздел.</summary>
        void AsstRunSelected()
        {
            PcRow r = DxSelected();
            if (r == null)
            {
                DarkDialog.Show(_win, Lang.S("Выберите строку в списке: кнопка выполняет действие выбранной строки.", "Select a row in the list: the button runs the action of the selected row."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (string.IsNullOrEmpty(r.Act))
            {
                if (r.GoMode >= 0 || r.GoTab >= 0) { DxAsstOpen(r); return; }
                DarkDialog.Show(_win, r.Detail.Length > 0 ? r.Detail : Lang.S("У этой строки нет действия.", "This row has no action."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (Updates.Installing || Updates.Busy)
            {
                DarkDialog.Show(_win, Lang.S("Подождите: сейчас идёт проверка или установка обновлений.", "Please wait: updates are being checked or installed right now."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (r.Act == "win") { AsstInstallWin(); return; }
            if (r.Act == "drv") { AsstInstallDriver(r.ActArg); return; }
            if (r.Act == "drvall")
            {
                var titles = new List<string>();
                foreach (string t in (r.ActArg ?? "").Split('\n')) if (t.Trim().Length > 0) titles.Add(t.Trim());
                AsstInstallDrivers(titles);
                return;
            }
            if (r.Act == "apps") { AsstUpgradeApps(); return; }
            if (r.Act == "scan") { AsstScanDevices(); return; }
        }

        string AsstInstallMsg(Updates.InstallResult r)
        {
            string msg = r.Installed == 0 && r.Error.Length > 0
                ? Lang.S("Установка не удалась: ", "Installation failed: ") + r.Error
                : r.Installed == 0 && r.Failed == 0 && r.Lines.Count == 0
                    ? Lang.S("Нечего устанавливать.", "Nothing to install.")
                    : Lang.S("Установлено обновлений: ", "Updates installed: ") + r.Installed + (r.Failed > 0 ? Lang.S(", с ошибкой: ", ", failed: ") + r.Failed : "") + ".";
            if (r.RebootRequired) msg += "\n\n" + Lang.S("Для завершения нужна перезагрузка Windows.", "Windows needs a restart to finish.");
            for (int i = 0; i < r.Lines.Count && i < 8; i++) msg += (i == 0 ? "\n\n" : "\n") + r.Lines[i];
            return msg;
        }

        void AsstInstallWin()
        {
            int w = Updates.WinTitles.Count;
            if (w == 0)
            {
                DarkDialog.Show(_win, Lang.S("Обновлений Windows нет (или проверка ещё не закончилась).", "There are no Windows updates (or the check has not finished yet)."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            long size = 0;
            foreach (long x in Updates.WinSizes) size += x;
            if (DarkDialog.Show(_win, Lang.S("Установить обновления Windows (", "Install Windows updates (") + w + ")" + (size > 0 ? Lang.S(", около ", ", about ") + DiskMap.Fmt(size) : "") + "?\n\n"
                + Lang.S("Это может занять десятки минут, нужен интернет. После установки Windows может потребовать перезагрузку: компьютер сам не перезагрузится. Не выключайте компьютер до конца.", "This may take tens of minutes and needs the internet. Windows may ask for a restart afterwards: the computer will not restart by itself. Do not turn the computer off until it is done."),
                DxCaption, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            ActionLog.Add(0, Lang.S("Помощник: запущена установка обновлений Windows (", "Assistant: Windows updates installation started (") + w + ")");
            Window owner = _win;
            Updates.InstallWindows(delegate(Updates.InstallResult r)
            {
                ActionLog.Add(0, Lang.S("Помощник: обновления Windows — установлено ", "Assistant: Windows updates — installed ") + r.Installed + Lang.S(", ошибок ", ", failed ") + r.Failed + (r.Error.Length > 0 ? " (" + r.Error + ")" : ""));
                if (owner == null) return;
                owner.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_win == null) return;
                    DarkDialog.Show(_win, AsstInstallMsg(r), DxCaption, MessageBoxButton.OK, r.Failed > 0 || r.Error.Length > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
                    AsstRefresh();
                }));
            });
            DxFill();
        }

        void AsstInstallDriver(string title)
        {
            if (string.IsNullOrEmpty(title)) return;
            if (DarkDialog.Show(_win, Lang.S("Установить драйвер из Центра обновления?\n\n", "Install the driver from Windows Update?\n\n") + title + "\n\n"
                + Lang.S("Драйвер скачается и установится без лишних вопросов; после может понадобиться перезагрузка. Не выключайте компьютер до конца.", "The driver is downloaded and installed quietly; a restart may be needed afterwards. Do not turn the computer off until it is done."),
                DxCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            ActionLog.Add(0, Lang.S("Помощник: установка драйвера — ", "Assistant: installing driver — ") + title);
            Window owner = _win;
            Updates.InstallDriver(title, delegate(Updates.InstallResult r)
            {
                ActionLog.Add(0, Lang.S("Помощник: драйвер — ", "Assistant: driver — ") + title + (r.Error.Length > 0 ? ": " + r.Error : r.Installed > 0 ? Lang.S(": установлен", ": installed") : ""));
                if (owner == null) return;
                owner.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_win == null) return;
                    string msg = r.Installed > 0
                        ? Lang.S("Драйвер установлен: ", "Driver installed: ") + title + "."
                          + (r.RebootRequired ? "\n\n" + Lang.S("Для завершения нужна перезагрузка Windows.", "Windows needs a restart to finish.") : "")
                        : r.Error.Length > 0
                            ? Lang.S("Установка не удалась: ", "Installation failed: ") + r.Error
                            : Lang.S("Драйвер не установлен (возможно, уже не нужен).", "The driver was not installed (it may no longer be needed).");
                    for (int i = 0; i < r.Lines.Count && i < 8; i++) msg += (i == 0 ? "\n\n" : "\n") + r.Lines[i];
                    DarkDialog.Show(_win, msg, DxCaption, MessageBoxButton.OK, r.Failed > 0 || r.Error.Length > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
                    AsstRefresh();
                }));
            });
            DxFill();
        }

        void AsstInstallDrivers(List<string> titles)
        {
            if (titles.Count == 0) return;
            string list = "";
            for (int i = 0; i < titles.Count && i < 10; i++) list += "\n  • " + titles[i];
            if (titles.Count > 10) list += Lang.S("\n  … и ещё ", "\n  … and ") + (titles.Count - 10);
            if (DarkDialog.Show(_win, Lang.S("Установить драйверы из Центра обновления (", "Install drivers from Windows Update (") + titles.Count + Lang.S(")?\n", ")?\n") + list + "\n\n"
                + Lang.S("Драйверы скачаются и установятся по очереди; после может понадобиться перезагрузка. Не выключайте компьютер до конца.", "The drivers are downloaded and installed one by one; a restart may be needed afterwards. Do not turn the computer off until it is done."),
                DxCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            _asstDrvQueue.Clear();
            _asstDrvQueue.AddRange(titles);
            _asstDrvDone = 0; _asstDrvFailed = 0; _asstDrvReboot = false; _asstDrvLog.Clear();
            ActionLog.Add(0, Lang.S("Помощник: установка драйверов (", "Assistant: installing drivers (") + titles.Count + ")");
            AsstDriversNext();
            DxFill();
        }

        void AsstDriversNext()
        {
            if (_asstDrvQueue.Count == 0)
            {
                string msg = Lang.S("Установлено драйверов: ", "Drivers installed: ") + _asstDrvDone + (_asstDrvFailed > 0 ? Lang.S(", с ошибкой: ", ", failed: ") + _asstDrvFailed : "") + ".";
                if (_asstDrvReboot) msg += "\n\n" + Lang.S("Для завершения нужна перезагрузка Windows.", "Windows needs a restart to finish.");
                for (int i = 0; i < _asstDrvLog.Count && i < 8; i++) msg += (i == 0 ? "\n\n" : "\n") + _asstDrvLog[i];
                ActionLog.Add(0, Lang.S("Помощник: драйверы — установлено ", "Assistant: drivers — installed ") + _asstDrvDone + Lang.S(", ошибок ", ", failed ") + _asstDrvFailed);
                DarkDialog.Show(_win, msg, DxCaption, MessageBoxButton.OK, _asstDrvFailed > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
                AsstRefresh();
                return;
            }
            string title = _asstDrvQueue[0];
            _asstDrvQueue.RemoveAt(0);
            Window owner = _win;
            Updates.InstallDriver(title, delegate(Updates.InstallResult r)
            {
                _asstDrvDone += r.Installed;
                _asstDrvFailed += r.Failed;
                _asstDrvReboot = _asstDrvReboot || r.RebootRequired;
                if (r.Error.Length > 0) _asstDrvLog.Add(title + ": " + r.Error);
                foreach (string ln in r.Lines) if (_asstDrvLog.Count < 10) _asstDrvLog.Add(ln);
                if (owner == null) return;
                owner.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_win == null) return;
                    AsstWaitCheck(delegate { AsstDriversNext(); });
                }));
            });
        }

        /// <summary>Ждёт окончания автоматической перепроверки обновлений (Updates после установки) и вызывает then в потоке интерфейса.</summary>
        void AsstWaitCheck(Action then)
        {
            var t = new DispatcherTimer();
            t.Interval = TimeSpan.FromMilliseconds(500);
            DateTime st = DateTime.Now;
            t.Tick += delegate
            {
                if ((Updates.Busy || Updates.Installing) && (DateTime.Now - st).TotalSeconds < 180) return;
                t.Stop();
                then();
            };
            t.Start();
        }

        void AsstUpgradeApps()
        {
            int n = Updates.Apps.Count;
            if (n == 0)
            {
                DarkDialog.Show(_win, Lang.S("Обновлять нечего: программы актуальны (или проверка ещё не закончилась).", "Nothing to update: apps are up to date (or the check has not finished yet)."), DxCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (DarkDialog.Show(_win, Lang.S("Обновить программы (", "Update apps (") + n + Lang.S(") через winget?\n\nОткроется окно winget; оно может запросить подтверждение (UAC). Когда окно закроется, Помощник проверит заново автоматически.", ") via winget?\n\nA winget window will open; it may ask for confirmation (UAC). When the window closes, the Assistant re-checks automatically."),
                DxCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            ActionLog.Add(0, Lang.S("Помощник: запущено обновление программ (", "Assistant: app update started (") + n + ")");
            Updates.UpgradeAll();
            AsstWatchWinget();
        }

        /// <summary>Ждёт закрытия окна winget (после «Обновить программы») и затем перепроверяет обновления.</summary>
        void AsstWatchWinget()
        {
            var t = new DispatcherTimer();
            t.Interval = TimeSpan.FromMilliseconds(1000);
            DateTime st = DateTime.Now;
            bool seen = false;
            t.Tick += delegate
            {
                bool running = false;
                try { running = Process.GetProcessesByName("winget").Length > 0; } catch { }
                if (running) seen = true;
                double sec = (DateTime.Now - st).TotalSeconds;
                bool done = (seen && !running) || sec > 900 || (!seen && sec > 30);
                if (!done) return;
                t.Stop();
                if (!Updates.Busy && !Updates.Installing) Updates.Run(null);
                AsstRefresh();
                if (_dxMode == DxMode.Updates) DxUpdCheck(false);
            };
            t.Start();
        }

        /// <summary>Запустить поиск драйверов Windows для устройств (pnputil /scan-devices); если виджет без прав — с запросом UAC.</summary>
        void AsstScanDevices()
        {
            if (DarkDialog.Show(_win, Lang.S("Запустить поиск драйверов для устройств?\n\nWindows ещё раз опросит устройства и поищет подходящие драйверы (pnputil /scan-devices). Может появиться запрос UAC.",
                "Run the driver search for devices?\n\nWindows re-scans the devices and looks for matching drivers (pnputil /scan-devices). A UAC prompt may appear."),
                DxCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            ActionLog.Add(0, Lang.S("Помощник: поиск драйверов устройств (pnputil /scan-devices)", "Assistant: searching device drivers (pnputil /scan-devices)"));
            Window owner = _win;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                string err = "";
                int code = -1;
                try
                {
                    string exe = Path.Combine(Environment.SystemDirectory, "pnputil.exe");
                    var psi = new ProcessStartInfo(exe, "/scan-devices");
                    try { psi.WorkingDirectory = Environment.SystemDirectory; } catch { }
                    psi.UseShellExecute = true;
                    psi.WindowStyle = ProcessWindowStyle.Hidden;
                    if (!AdminMode.IsElevated) psi.Verb = "runas";
                    using (Process pr = Process.Start(psi))
                    {
                        if (pr != null && !pr.WaitForExit(60000)) { try { pr.Kill(); } catch { } err = Lang.S("поиск драйверов не завершился за минуту", "the driver search did not finish in a minute"); }
                        else if (pr != null) code = pr.ExitCode;
                    }
                }
                catch (System.ComponentModel.Win32Exception ex)
                {
                    err = ex.NativeErrorCode == 1223 ? Lang.S("запрос прав администратора отклонён", "the administrator prompt was declined") : ex.Message.Trim();
                }
                catch (Exception ex) { err = ex.Message.Trim(); ErrorLog.Write("assistant scan devices", ex); }
                if (owner == null) return;
                owner.Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_win == null) return;
                    string msg = err.Length > 0
                        ? Lang.S("Поиск драйверов не выполнен: ", "Driver search did not run: ") + err
                        : code == 0
                            ? Lang.S("Поиск драйверов выполнен. Список обновится; если Windows нашла драйверы — устройства заработают.", "Driver search finished. The list will refresh; if Windows found drivers, the devices will work.")
                            : Lang.S("Поиск драйверов завершился с кодом ", "Driver search exited with code ") + code + ".";
                    DarkDialog.Show(_win, msg, DxCaption, MessageBoxButton.OK, err.Length > 0 || code != 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
                    AsstRefresh();
                }));
            });
            DxFill();
        }
    }
}
