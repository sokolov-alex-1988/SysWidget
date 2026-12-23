// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace SysWidget
{
    /// <summary>
    /// Движок мастера «Ускорить загрузку»: сторонние ли записи, история загрузок Windows из журнала
    /// Diagnostics-Performance (через админ-помощника) и переключатель быстрого запуска (HiberbootEnabled).
    /// Все изменения обратимы и пишутся в ChangeLog.
    /// </summary>
    public static class BootSpeed
    {
        public const string FastSpec = @"HKLM|SYSTEM\CurrentControlSet\Control\Session Manager\Power|HiberbootEnabled";
        public const string HibernateSpec = @"HKLM|SYSTEM\CurrentControlSet\Control\Power|HibernateEnabled";
        public const int DefaultDelaySec = 30;

        [DllImport("kernel32.dll")]
        static extern ulong GetTickCount64();

        /// <summary>Время с момента последней загрузки Windows.</summary>
        public static TimeSpan Uptime()
        {
            try { return TimeSpan.FromMilliseconds((double)GetTickCount64()); }
            catch { return TimeSpan.FromMilliseconds(Environment.TickCount & int.MaxValue); }
        }

        /// <summary>Сторонняя запись: не сам виджет, не Microsoft и не защитная программа.</summary>
        public static bool ThirdParty(StartupItem s)
        {
            if (s == null || s.IsSelf) return false;
            string exe = s.Exe ?? "";
            if ((s.Name ?? "").IndexOf("OneDrive", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            string company = s.Company ?? "";
            if (company.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // задачи сторонних программ иногда запускаются через системные rundll32/cmd — их не отсекаем
                if (s.Kind != 4) return false;
                string exeName = "";
                try { exeName = Path.GetFileName(exe).ToLowerInvariant(); } catch { }
                if (exeName != "rundll32.exe" && exeName != "cmd.exe" && exeName != "powershell.exe"
                    && exeName != "wscript.exe" && exeName != "cscript.exe") return false;
            }
            if (exe.Length > 0)
            {
                string name = "";
                try { name = Path.GetFileNameWithoutExtension(exe); } catch { }
                if (SecurityProcs.IsProtected(name)) return false;
            }
            return true;
        }

        /// <summary>
        /// История загрузок Windows (новые сверху, до 10). promptAdmin = true — при необходимости показать
        /// запрос UAC и запустить помощника; false — только если права уже есть или помощник подключён.
        /// error: "" — успех, "admin" — нужны права, иначе причина.
        /// </summary>
        public static List<BootInfo> History(bool promptAdmin, out string error)
        {
            error = "";
            if (AdminMode.IsElevated) return PcDiag.BootHistory(10, out error);
            if (!promptAdmin && !AdminHelper.Connected) { error = "admin"; return null; }
            return AdminHelper.Boots(10, out error);
        }

        public static bool FastStartupOn { get { return GameTweaks.Raw(FastSpec) == "1"; } }

        /// <summary>Включить (1) или выключить (0) быстрый запуск. prev — прежнее сырое значение для отката.</summary>
        public static string SetFastStartup(int val, out string prev)
        {
            prev = GameTweaks.Raw(FastSpec);
            string want = val != 0 ? "1" : "0";
            string err = GameTweaks.RestoreReg(FastSpec, want);
            if (err.Length > 0) return err;
            string now = GameTweaks.Raw(FastSpec);
            if (now != want) return Lang.S("Windows не приняла настройку быстрого запуска.", "Windows did not accept the fast startup setting.");
            return "";
        }
    }

    /// <summary>
    /// Мастер «Ускорить загрузку»: история времени загрузки, пакетное откладывание программ и задач,
    /// перевод сторонних служб на отложенный запуск, отключение записей с заметным влиянием и тумблер
    /// быстрого запуска Windows. Всё обратимо через «Действия → Точки и откат → Откат».
    /// </summary>
    public static class BootWizardDialog
    {
        public static void Show(Window owner)
        {
            // список автозагрузки мог ещё не сканироваться или устареть
            if (Autostart.Checked == DateTime.MinValue || Autostart.Items == null || Autostart.Items.Count == 0
                || (DateTime.Now - Autostart.Checked).TotalMinutes > 2)
            {
                try
                {
                    var done = new ManualResetEvent(false);
                    Autostart.Run(delegate { try { done.Set(); } catch { } });
                    done.WaitOne(6000);
                }
                catch { }
            }
            var all = new List<StartupItem>();
            if (Autostart.Items != null) all.AddRange(Autostart.Items);
            bool widgetAuto = false;
            foreach (StartupItem it in all) if (it.IsSelf && it.Enabled) widgetAuto = true;

            var delayReg = new List<StartupItem>();
            var delayTasks = new List<StartupItem>();
            var delaySvcs = new List<StartupItem>();
            int skipWidget = 0, skipMachine = 0;
            foreach (StartupItem it in all)
            {
                if (!BootSpeed.ThirdParty(it) || !it.Enabled) continue;
                if (it.Kind <= 3)
                {
                    if (it.DelayMode == 1) continue;
                    if (!widgetAuto) skipWidget++;
                    else if (it.CanToggle) delayReg.Add(it);
                    else skipMachine++;
                }
                else if (it.Kind == 4)
                {
                    if (it.DelayMode != 2) delayTasks.Add(it);
                }
                else if (it.Kind == 5)
                {
                    if (it.DelayMode != 3) delaySvcs.Add(it);
                }
            }
            var disable = new List<StartupItem>();
            foreach (StartupItem it in all)
            {
                if (!BootSpeed.ThirdParty(it) || !it.Enabled || it.Impact < 2 || !it.CanToggle) continue;
                disable.Add(it);
            }

            bool elevated = AdminMode.IsElevated;
            string fastRaw = GameTweaks.Raw(BootSpeed.FastSpec);
            bool fastWasOn = fastRaw == "1";
            bool hibernateOff = GameTweaks.Raw(BootSpeed.HibernateSpec) == "0";
            string caption = Lang.S("SysWidget — ускорить загрузку", "SysWidget — speed up boot");

            bool busy = false;
            int pickDelay = BootSpeed.DefaultDelaySec;

            var win = new Window();
            win.Title = "SysWidget";
            win.WindowStyle = WindowStyle.None;
            win.ResizeMode = ResizeMode.NoResize;
            win.SizeToContent = SizeToContent.Height;
            win.Width = 700;
            win.ShowInTaskbar = false;
            win.Background = Theme.B(Theme.Bg);
            win.FontFamily = new FontFamily(Theme.FontUi);
            win.Foreground = Theme.B(Theme.TextHi);
            win.UseLayoutRounding = true;
            win.SnapsToDevicePixels = true;
            if (owner != null && owner.IsVisible) { win.Owner = owner; win.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
            else win.WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var frame = new Border { BorderBrush = Theme.B(Theme.Stroke), BorderThickness = new Thickness(1), Background = Theme.B(Theme.Bg) };
            var root = new StackPanel();
            var head = new Grid { Background = Theme.B(Theme.Surface), Height = 34 };
            head.MouseLeftButtonDown += delegate { try { win.DragMove(); } catch { } };
            head.Children.Add(new TextBlock
            {
                Text = caption, FontSize = Theme.Fs(11), FontWeight = FontWeights.SemiBold, Foreground = Theme.B(Theme.TextHi),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 14, 0)
            });
            root.Children.Add(head);

            var body = new StackPanel { Margin = new Thickness(18, 10, 18, 6) };
            var scroll = new ScrollViewer { MaxHeight = 560, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            scroll.Content = body;
            root.Children.Add(scroll);

            Action<string> addSection = delegate(string title)
            {
                var h = new TextBlock
                {
                    Text = title, FontSize = Theme.Fs(10.5), FontWeight = FontWeights.SemiBold,
                    Foreground = Theme.B(Theme.Accent), Margin = new Thickness(0, 12, 0, 5)
                };
                body.Children.Add(h);
            };
            Func<string, double, string, TextBlock> makeText = delegate(string text, double size, string color)
            {
                return new TextBlock { Text = text, FontSize = Theme.Fs(size), Foreground = Theme.B(color), TextWrapping = TextWrapping.Wrap };
            };
            Func<string, double, string, Thickness, TextBlock> addNote = delegate(string text, double size, string color, Thickness margin)
            {
                var t = new TextBlock { Text = text, FontSize = Theme.Fs(size), Foreground = Theme.B(color), TextWrapping = TextWrapping.Wrap, Margin = margin };
                body.Children.Add(t);
                return t;
            };

            var intro = makeText(Lang.S(
                "Мастер отложит лишнее на потом, переведёт сторонние службы на отложенный запуск и при желании включит быстрый запуск Windows. Все изменения обратимы: «Действия → Точки и откат → Откат».",
                "The wizard delays the extras, moves third-party services to delayed start and, if you wish, turns on Windows fast startup. All changes are reversible: Actions → Checkpoints & undo → Undo."), 10.5, Theme.TextMid);
            body.Children.Add(intro);

            // ------------------------------------------------------------ время загрузки

            addSection(Lang.S("Время загрузки", "Boot time"));
            DateTime lastBoot = DateTime.Now - BootSpeed.Uptime();
            string baseLine = Lang.S("Последняя загрузка: ", "Last boot: ") + lastBoot.ToString("dd.MM.yyyy HH:mm")
                + Lang.S(" · компьютер работает ", " · up ") + UptimeText(BootSpeed.Uptime());
            var histText = makeText(baseLine, 10.5, Theme.TextHi);
            histText.Margin = new Thickness(0, 0, 0, 4);
            body.Children.Add(histText);
            var histNote = makeText("", 10, Theme.TextMid);
            histNote.Margin = new Thickness(0, 0, 0, 4);
            body.Children.Add(histNote);
            Border histBtn = MakeChip(Lang.S("Показать историю…", "Show history…"), false);
            histBtn.HorizontalAlignment = HorizontalAlignment.Left;
            histBtn.Visibility = Visibility.Collapsed;
            body.Children.Add(histBtn);

            bool histBusy = false;
            Action<bool> loadHist = null;
            loadHist = delegate(bool prompt)
            {
                if (histBusy) return;
                if (!prompt && !AdminMode.IsElevated && !AdminHelper.Connected)
                {
                    histNote.Foreground = Theme.B(Theme.TextMid);
                    histNote.Text = Lang.S("Журнал времени загрузки Windows доступен только администратору.", "The Windows boot time log is available to administrators only.");
                    histBtn.Visibility = Visibility.Visible;
                    return;
                }
                histBusy = true;
                histBtn.Visibility = Visibility.Collapsed;
                histNote.Foreground = Theme.B(Theme.TextMid);
                histNote.Text = Lang.S("Читаю журнал загрузки…", "Reading the boot log…");
                ThreadPool.QueueUserWorkItem(delegate
                {
                    string err = "";
                    List<BootInfo> list = null;
                    try { list = BootSpeed.History(prompt, out err); }
                    catch (Exception ex) { err = ex.Message; }
                    try
                    {
                        win.Dispatcher.BeginInvoke((Action)delegate
                        {
                            histBusy = false;
                            if (list != null && err.Length == 0)
                            {
                                if (list.Count > 0)
                                {
                                    histText.Text = FormatHistory(list);
                                    histNote.Text = "";
                                }
                                else
                                {
                                    histText.Text = baseLine;
                                    histNote.Foreground = Theme.B(Theme.TextMid);
                                    histNote.Text = Lang.S("Журнал загрузки пока пуст: Windows ещё не записала ни одной загрузки.", "The boot log is empty: Windows has not recorded any boot yet.");
                                    histBtn.Visibility = AdminMode.IsElevated ? Visibility.Collapsed : Visibility.Visible;
                                }
                            }
                            else
                            {
                                histText.Text = baseLine;
                                histNote.Foreground = Theme.B(Theme.WarnColor);
                                histNote.Text = Lang.S("История загрузки: ", "Boot history: ") + (err == "admin" || err == "denied"
                                    ? Lang.S("нужны права администратора.", "administrator rights are required.") : err);
                                histBtn.Visibility = AdminMode.IsElevated ? Visibility.Collapsed : Visibility.Visible;
                            }
                        });
                    }
                    catch { }
                });
            };
            histBtn.MouseLeftButtonUp += delegate { loadHist(true); };
            if (!elevated && !AdminHelper.Connected)
            {
                histNote.Text = Lang.S("Журнал времени загрузки Windows доступен только администратору.", "The Windows boot time log is available to administrators only.");
                histBtn.Visibility = Visibility.Visible;
            }

            // ------------------------------------------------------------ автозагрузка и службы

            addSection(Lang.S("Автозагрузка и службы", "Startup and services"));
            int delayTotal = delayReg.Count + delayTasks.Count;
            TextBlock labDelay;
            CheckBox chkDelay = MakeCheck(out labDelay);
            chkDelay.IsEnabled = delayTotal > 0;
            chkDelay.IsChecked = delayTotal > 0;
            body.Children.Add(chkDelay);

            var delayChips = new List<Border>();
            var delayChipTexts = new List<TextBlock>();
            int[] delayVals = { 15, 30, 60, 120 };
            Action markDelayChips = delegate
            {
                for (int i = 0; i < delayChips.Count; i++)
                {
                    bool on = delayVals[i] == pickDelay;
                    delayChips[i].Background = Theme.B(on ? Theme.Accent : Theme.Surface);
                    delayChips[i].BorderBrush = Theme.B(on ? Theme.Accent : Theme.Stroke);
                    delayChipTexts[i].Foreground = Theme.B(on ? Theme.Bg : Theme.TextHi);
                }
            };
            Action refreshDelayLabel = delegate
            {
                if (delayTotal == 0)
                {
                    string why = skipWidget > 0 && !widgetAuto
                        ? Lang.S("нельзя: SysWidget не запускается при входе (включите «Запускать при входе» в меню значка)", "not possible: SysWidget does not start at sign-in (turn on “Run at sign-in” in the tray menu)")
                        : Lang.S("подходящих записей нет", "no suitable entries");
                    labDelay.Text = Lang.S("Отложить запуск программ и задач — ", "Delay startup programs and tasks — ") + why;
                    return;
                }
                string what;
                if (delayReg.Count > 0 && delayTasks.Count > 0) what = Lang.S("программ: ", "programs: ") + delayReg.Count + Lang.S(", задач: ", ", tasks: ") + delayTasks.Count;
                else if (delayReg.Count > 0) what = Lang.S("программ: ", "programs: ") + delayReg.Count;
                else what = Lang.S("задач: ", "tasks: ") + delayTasks.Count;
                labDelay.Text = Lang.S("Отложить запуск (", "Delay startup (") + what + Lang.S(") через ", ") after ") + SecText(pickDelay) + Lang.S(" после входа", " after sign-in");
            };
            refreshDelayLabel();

            if (delayTotal > 0)
            {
                var chipRow = new WrapPanel { Margin = new Thickness(20, 2, 0, 2) };
                for (int i = 0; i < delayVals.Length; i++)
                {
                    int v = delayVals[i];
                    Border c = MakePickChip(SecText(v));
                    c.Margin = new Thickness(0, 0, 6, 4);
                    c.MouseLeftButtonUp += delegate
                    {
                        if (busy) return;
                        pickDelay = v;
                        markDelayChips();
                        refreshDelayLabel();
                    };
                    delayChips.Add(c);
                    delayChipTexts.Add((TextBlock)c.Child);
                    chipRow.Children.Add(c);
                }
                markDelayChips();
                body.Children.Add(chipRow);
            }
            if (delayReg.Count > 0)
                addNote(Lang.S("Программы: ", "Programs: ") + NameList(delayReg, 5), 10, Theme.TextMid, new Thickness(20, 2, 0, 0));
            if (delayTasks.Count > 0)
                addNote(Lang.S("Задачи: ", "Tasks: ") + NameList(delayTasks, 5), 10, Theme.TextMid, new Thickness(20, 2, 0, 0));
            if (skipWidget > 0 && !widgetAuto)
                addNote(Lang.S("Не будут отложены записи реестра и папок (", "Registry and folder entries will not be delayed (") + skipWidget
                    + Lang.S("): SysWidget не запускается при входе. Включите «Запускать при входе» в меню значка.", "): SysWidget does not start at sign-in. Turn on “Run at sign-in” in the tray menu."),
                    10, Theme.WarnColor, new Thickness(20, 2, 0, 0));
            if (skipMachine > 0)
                addNote(Lang.S("Записи «для всех пользователей» (", "Entries for all users (") + skipMachine
                    + Lang.S(") меняются только в режиме администратора.", ") are changed only in administrator mode."),
                    10, Theme.TextMid, new Thickness(20, 2, 0, 0));

            TextBlock labSvcs;
            CheckBox chkSvcs = MakeCheck(out labSvcs);
            chkSvcs.IsEnabled = delaySvcs.Count > 0;
            chkSvcs.IsChecked = delaySvcs.Count > 0;
            labSvcs.Text = delaySvcs.Count > 0
                ? Lang.S("Сторонние службы — на «отложенный запуск» (", "Third-party services → “delayed start” (") + delaySvcs.Count + ")"
                : Lang.S("Сторонние службы — на «отложенный запуск» (подходящих нет)", "Third-party services → “delayed start” (none to change)");
            body.Children.Add(chkSvcs);
            if (delaySvcs.Count > 0)
                addNote(Lang.S("Запустятся после загрузки, когда Windows освободится (обычно через пару минут). Уже отложенные не трогаем. Службы: ",
                    "They start after boot when Windows is free (usually in a couple of minutes). Already delayed ones are left alone. Services: ") + NameList(delaySvcs, 5),
                    10, Theme.TextMid, new Thickness(20, 2, 0, 0));

            TextBlock labDisable;
            CheckBox chkDisable = MakeCheck(out labDisable);
            chkDisable.IsEnabled = disable.Count > 0;
            chkDisable.IsChecked = false;
            labDisable.Text = disable.Count > 0
                ? Lang.S("Отключить автозагрузку с заметным влиянием (", "Disable startup entries with noticeable impact (") + disable.Count + ")"
                : Lang.S("Отключить автозагрузку с заметным влиянием — подходящих нет", "Disable startup entries with noticeable impact — none");
            body.Children.Add(chkDisable);
            if (disable.Count > 0)
                addNote(Lang.S("Сейчас запущены и заметно расходуют память или ЦП; включаются обратно в «Автозагрузке» или через откат. Записи: ",
                    "They are running now and use noticeable memory or CPU; turn them back on in Startup or via Undo. Entries: ") + NameList(disable, 6),
                    10, Theme.TextMid, new Thickness(20, 2, 0, 0));

            // ------------------------------------------------------------ быстрый запуск

            addSection(Lang.S("Быстрый запуск Windows", "Windows fast startup"));
            TextBlock labFast;
            CheckBox chkFast = MakeCheck(out labFast);
            chkFast.IsChecked = fastWasOn;
            labFast.Text = Lang.S("Быстрый запуск Windows (гибридное выключение)", "Windows fast startup (hybrid shutdown)");
            body.Children.Add(chkFast);
            string fastState = fastRaw == "1" ? Lang.S("включён", "on")
                : fastRaw == "0" ? Lang.S("выключен", "off")
                : Lang.S("не задан (считается выключенным)", "not set (treated as off)");
            addNote(Lang.S("Сейчас: ", "Now: ") + fastState + Lang.S(
                ". Включённый быстрый запуск сохраняет ядро и драйверы на диск: выключение идёт быстрее, но «Завершение работы» перестаёт быть полной перезагрузкой (для полной — «Перезагрузка»). Изменение применится после следующего выключения; нужны права администратора; откат доступен.",
                ". Fast startup saves the kernel and drivers to disk: shutdown is faster, but “Shut down” stops being a full restart (use “Restart” for a full one). The change applies at the next shutdown; administrator rights are needed; undo is available."),
                10, Theme.TextMid, new Thickness(20, 2, 0, 0));
            if (hibernateOff)
                addNote(Lang.S("Гибернация отключена — быстрый запуск не сработает, пока гибернация выключена (powercfg /h on в режиме администратора).",
                    "Hibernation is off — fast startup will not work until hibernation is enabled (powercfg /h on as administrator)."),
                    10, Theme.WarnColor, new Thickness(20, 2, 0, 0));

            // ------------------------------------------------------------ статус и кнопки

            string initStatus = Lang.S("Отметьте нужные действия и нажмите «Применить».", "Tick the actions you want and press “Apply”.");
            if (!elevated && (delayTasks.Count > 0 || delaySvcs.Count > 0))
                initStatus += Lang.S(" Для задач и служб понадобится один запрос прав администратора (UAC).", " Tasks and services need one administrator (UAC) prompt.");
            var status = makeText(initStatus, 10.5, Theme.TextMid);
            status.MinHeight = 30;
            status.Margin = new Thickness(18, 4, 18, 8);
            root.Children.Add(status);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(18, 0, 18, 14) };
            Border cancelBtn = MakeChip(Lang.S("Отмена", "Cancel"), false);
            Border applyBtn = MakeChip(Lang.S("Применить", "Apply"), true);
            applyBtn.Margin = new Thickness(8, 0, 0, 0);
            btns.Children.Add(cancelBtn);
            btns.Children.Add(applyBtn);
            root.Children.Add(btns);

            Action<bool> setBusy = delegate(bool b)
            {
                busy = b;
                chkDelay.IsEnabled = !b && delayTotal > 0;
                chkSvcs.IsEnabled = !b && delaySvcs.Count > 0;
                chkDisable.IsEnabled = !b && disable.Count > 0;
                chkFast.IsEnabled = !b;
                applyBtn.Opacity = b ? 0.5 : 1;
                cancelBtn.Opacity = b ? 0.5 : 1;
                for (int i = 0; i < delayChips.Count; i++) delayChips[i].Opacity = b ? 0.5 : 1;
            };
            cancelBtn.MouseLeftButtonUp += delegate { if (!busy) { try { win.Close(); } catch { } } };

            Action applyAct = delegate
            {
                if (busy) return;
                bool wantDelay = delayTotal > 0 && chkDelay.IsChecked == true;
                bool wantSvcs = delaySvcs.Count > 0 && chkSvcs.IsChecked == true;
                bool doDisable = disable.Count > 0 && chkDisable.IsChecked == true;
                bool fastNew = chkFast.IsChecked == true;
                bool doFast = fastNew != fastWasOn;
                if (!wantDelay && !wantSvcs && !doDisable && !doFast)
                {
                    status.Foreground = Theme.B(Theme.WarnColor);
                    status.Text = Lang.S("Ничего не выбрано — отметьте хотя бы одно действие.", "Nothing is selected — tick at least one action.");
                    return;
                }
                // записи, отмеченные на отключение, не откладываем: каждую меняем один раз
                var effReg = new List<StartupItem>();
                var effTasks = new List<StartupItem>();
                var effSvcs = new List<StartupItem>();
                if (wantDelay)
                {
                    foreach (StartupItem s in delayReg) if (!doDisable || !disable.Contains(s)) effReg.Add(s);
                    foreach (StartupItem s in delayTasks) if (!doDisable || !disable.Contains(s)) effTasks.Add(s);
                }
                if (wantSvcs)
                    foreach (StartupItem s in delaySvcs) if (!doDisable || !disable.Contains(s)) effSvcs.Add(s);
                var plan = new List<string>();
                if (effReg.Count > 0) plan.Add(Lang.S("Отложить программы автозагрузки: ", "Delay startup programs: ") + effReg.Count + " (" + SecText(pickDelay) + ")");
                if (effTasks.Count > 0) plan.Add(Lang.S("Отложить задачи планировщика: ", "Delay scheduled tasks: ") + effTasks.Count + " (" + SecText(pickDelay) + ")");
                if (effSvcs.Count > 0) plan.Add(Lang.S("Службы на отложенный запуск: ", "Services to delayed start: ") + effSvcs.Count + " (" + NameList(effSvcs, 5) + ")");
                if (doDisable) plan.Add(Lang.S("Отключить автозагрузку: ", "Disable startup entries: ") + disable.Count + " (" + NameList(disable, 5) + ")");
                if (doFast) plan.Add(fastNew ? Lang.S("Включить быстрый запуск Windows", "Turn on Windows fast startup") : Lang.S("Выключить быстрый запуск Windows", "Turn off Windows fast startup"));
                if (plan.Count == 0)
                {
                    status.Foreground = Theme.B(Theme.WarnColor);
                    status.Text = Lang.S("Ничего не выбрано — отметьте хотя бы одно действие.", "Nothing is selected — tick at least one action.");
                    return;
                }
                bool needAdmin = !elevated && (doFast || effSvcs.Count > 0 || effTasks.Count > 0);
                string msg = Lang.S("Будет сделано:", "Will do:") + "\n• " + string.Join("\n• ", plan.ToArray());
                if (needAdmin) msg += "\n\n" + Lang.S("Для части действий потребуется один запрос прав администратора (UAC).", "Some actions need one administrator (UAC) prompt.");
                msg += "\n\n" + Lang.S("Все изменения можно вернуть: «Действия → Точки и откат → Откат». Продолжить?", "All changes can be reverted: Actions → Checkpoints & undo → Undo. Continue?");
                if (DarkDialog.Show(win, msg, caption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;

                setBusy(true);
                status.Foreground = Theme.B(Theme.TextMid);
                status.Text = Lang.S("Применяю изменения…", "Applying changes…");
                int delaySec = pickDelay;
                bool fastVal = fastNew;

                ThreadPool.QueueUserWorkItem(delegate
                {
                    int ok = 0;
                    var errs = new List<string>();
                    try
                    {
                        if (effReg.Count > 0 || effTasks.Count > 0)
                        {
                            foreach (StartupItem s in effReg) ApplyDelayOne(s, delaySec, ref ok, errs);
                            foreach (StartupItem s in effTasks) ApplyDelayOne(s, delaySec, ref ok, errs);
                        }
                        foreach (StartupItem s in effSvcs) ApplyDelayOne(s, 1, ref ok, errs);
                        if (doDisable)
                        {
                            foreach (StartupItem s in disable)
                            {
                                string err;
                                try { err = SysActions.DisableStartup(s, Lang.S("Отключена автозагрузка: ", "Startup disabled: ") + s.Name, "", true); }
                                catch (Exception ex) { err = ex.Message; }
                                if (string.IsNullOrEmpty(err)) ok++;
                                else errs.Add(s.Name + ": " + err);
                            }
                        }
                        if (doFast)
                        {
                            string prev = "";
                            string err = BootSpeed.SetFastStartup(fastVal ? 1 : 0, out prev);
                            if (string.IsNullOrEmpty(err))
                            {
                                ok++;
                                string text = Lang.S("Быстрый запуск Windows: ", "Windows fast startup: ") + (fastVal ? Lang.S("включён", "on") : Lang.S("выключен", "off"));
                                string undo = prev == "1" ? Lang.S("Включить быстрый запуск Windows", "Turn on Windows fast startup") : Lang.S("Выключить быстрый запуск Windows", "Turn off Windows fast startup");
                                ChangeLog.Record("reg", text, undo, BootSpeed.FastSpec, prev);
                                ActionLog.Add(0, text, "");
                            }
                            else errs.Add(Lang.S("Быстрый запуск: ", "Fast startup: ") + err);
                        }
                    }
                    catch (Exception ex) { errs.Add(ex.Message); }
                    try
                    {
                        win.Dispatcher.BeginInvoke((Action)delegate
                        {
                            if (errs.Count == 0)
                            {
                                status.Foreground = Theme.B(Theme.OkColor);
                                status.Text = Lang.S("Готово: изменений ", "Done: changes ") + ok + ".";
                                DarkDialog.Show(win, Lang.S("Готово. Изменений: ", "Done. Changes: ") + ok + ".\n\n"
                                    + Lang.S("Всё можно вернуть: «Действия → Точки и откат → Откат».", "Everything can be reverted: Actions → Checkpoints & undo → Undo."),
                                    caption, MessageBoxButton.OK, MessageBoxImage.Information);
                                try { win.Close(); } catch { }
                                return;
                            }
                            setBusy(false);
                            var sb = new StringBuilder();
                            sb.Append(Lang.S("Выполнено: ", "Done: ")).Append(ok).Append(Lang.S(", ошибок: ", ", errors: ")).Append(errs.Count);
                            int shown = 0;
                            foreach (string e in errs)
                            {
                                if (shown++ >= 6) { sb.Append("\n…"); break; }
                                sb.Append("\n• ").Append(e);
                            }
                            string box = sb.ToString();
                            status.Foreground = Theme.B(Theme.WarnColor);
                            status.Text = box;
                            if (ok > 0) box += "\n\n" + Lang.S("Успешные изменения записаны в «Откат».", "Successful changes are recorded in Undo.");
                            DarkDialog.Show(win, box, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
                            if (ok > 0) { try { win.Close(); } catch { } }
                        });
                    }
                    catch { }
                });
            };
            applyBtn.MouseLeftButtonUp += delegate { applyAct(); };

            frame.Child = root;
            win.Content = frame;
            win.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape && !busy) { try { win.Close(); } catch { } }
            };
            win.SourceInitialized += delegate
            {
                try
                {
                    Color c = (Color)ColorConverter.ConvertFromString(Theme.Stroke);
                    Color bg = (Color)ColorConverter.ConvertFromString(Theme.Bg);
                    double a = c.A / 255.0;
                    int r = (int)Math.Round(c.R * a + bg.R * (1 - a));
                    int g = (int)Math.Round(c.G * a + bg.G * (1 - a));
                    int bl = (int)Math.Round(c.B * a + bg.B * (1 - a));
                    Native.RoundCorners(new WindowInteropHelper(win).Handle, r | (g << 8) | (bl << 16));
                }
                catch { }
            };
            win.Loaded += delegate
            {
                win.Activate();
                if (AdminMode.IsElevated || AdminHelper.Connected) loadHist(false);
            };
            win.ShowDialog();
        }

        static void ApplyDelayOne(StartupItem s, int sec, ref int ok, List<string> errs)
        {
            try
            {
                int oldMode = s.DelayMode, oldSec = s.DelaySec;
                string oldArg = s.Kind + "|" + s.RegName + "|" + s.Ref;
                string err = Autostart.SetDelay(s, sec);
                if (!string.IsNullOrEmpty(err)) { errs.Add(s.Name + ": " + err); return; }
                ok++;
                if (oldMode == s.DelayMode) return;
                bool svc = s.Kind == 5;
                string text = Lang.S("Отложен запуск: ", "Start delayed: ") + s.Name + (svc ? "" : " (" + SecText(sec) + ")");
                string undo = svc ? Lang.S("Вернуть обычный запуск службы ", "Restore normal service start ") + s.Name
                    : (sec > 0 ? Lang.S("Вернуть прежнюю задержку: ", "Restore previous delay: ") + SecText(sec) : Lang.S("Вернуть задержку ", "Restore delay ") + s.Name);
                ChangeLog.Record("delay", text, undo, s.Name, oldMode + "|" + oldSec + "|" + oldArg);
                ActionLog.Add(0, text, "");
            }
            catch (Exception ex) { errs.Add(s.Name + ": " + ex.Message); }
        }

        static string SecText(int sec)
        {
            if (sec >= 60 && sec % 60 == 0) return sec / 60 + Lang.S(" мин", " min");
            return sec + Lang.S(" с", " s");
        }

        static string MsText(double ms)
        {
            return (ms / 1000.0).ToString("0.0", CultureInfo.CurrentCulture) + Lang.S(" с", " s");
        }

        static string UptimeText(TimeSpan t)
        {
            if (t.TotalDays >= 1) return (int)t.TotalDays + Lang.S(" д ", " d ") + t.Hours + Lang.S(" ч", " h");
            if (t.TotalHours >= 1) return (int)t.TotalHours + Lang.S(" ч ", " h ") + t.Minutes + Lang.S(" мин", " min");
            return Math.Max(1, t.Minutes) + Lang.S(" мин", " min");
        }

        static string NameList(List<StartupItem> list, int max)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < list.Count && i < max; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(list[i].Name);
            }
            if (list.Count > max) sb.Append("…");
            return sb.ToString();
        }

        static string FormatHistory(List<BootInfo> list)
        {
            if (list == null || list.Count == 0) return "";
            var sb = new StringBuilder();
            sb.Append(Lang.S("История загрузки Windows (новые сверху):", "Windows boot history (newest first):"));
            double sum = 0, min = double.MaxValue, max = 0;
            int shown = 0;
            foreach (BootInfo b in list)
            {
                sum += b.BootMs;
                if (b.BootMs < min) min = b.BootMs;
                if (b.BootMs > max) max = b.BootMs;
                if (shown < 8)
                {
                    sb.Append("\n  ").Append(b.Time.ToString("dd.MM HH:mm")).Append(" — ").Append(MsText(b.BootMs));
                    if (b.PostMs >= 100) sb.Append(Lang.S(" (после входа ещё ", " (after sign-in +")).Append(MsText(b.PostMs)).Append(")");
                    shown++;
                }
            }
            double avg = sum / list.Count;
            sb.Append("\n").Append(Lang.S("Среднее: ", "Average: ")).Append(MsText(avg))
              .Append(Lang.S(" · минимум ", " · min ")).Append(MsText(min))
              .Append(Lang.S(" · максимум ", " · max ")).Append(MsText(max));
            if (list.Count >= 2 && list[0].BootMs > avg * 1.15)
                sb.Append("\n").Append(Lang.S("Последняя загрузка медленнее среднего на ", "The last boot is slower than average by ")).Append(MsText(list[0].BootMs - avg));
            return sb.ToString();
        }

        static CheckBox MakeCheck(out TextBlock label)
        {
            label = new TextBlock { FontSize = Theme.Fs(10.5), Foreground = Theme.B(Theme.TextHi), TextWrapping = TextWrapping.Wrap };
            return new CheckBox { Content = label, Margin = new Thickness(0, 4, 0, 2), VerticalContentAlignment = VerticalAlignment.Center };
        }

        static Border MakePickChip(string label)
        {
            var t = new TextBlock { Text = label, FontSize = Theme.Fs(10.5), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Foreground = Theme.B(Theme.TextHi) };
            var b = new Border();
            b.Child = t;
            b.Padding = new Thickness(12, 4, 12, 4);
            b.CornerRadius = new CornerRadius(Theme.RadiusPill);
            b.BorderThickness = new Thickness(1);
            b.BorderBrush = Theme.B(Theme.Stroke);
            b.Background = Theme.B(Theme.Surface);
            b.Cursor = Cursors.Hand;
            return b;
        }

        static Border MakeChip(string label, bool primary)
        {
            var t = new TextBlock { Text = label, FontSize = Theme.Fs(10.5), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            t.Foreground = Theme.B(primary ? Theme.Bg : Theme.TextHi);
            var b = new Border();
            b.Child = t;
            b.Padding = new Thickness(14, 6, 14, 6);
            b.CornerRadius = new CornerRadius(Theme.RadiusPill);
            b.BorderThickness = new Thickness(1);
            b.BorderBrush = Theme.B(primary ? Theme.Accent : Theme.Stroke);
            b.Background = primary ? Theme.B(Theme.Accent) : Theme.B(Theme.Surface);
            b.Cursor = Cursors.Hand;
            b.MouseEnter += delegate { b.Background = primary ? Theme.B(Theme.Accent) : Theme.B(Theme.SurfaceHover); b.Opacity = primary ? 0.9 : 1; };
            b.MouseLeave += delegate { b.Background = primary ? Theme.B(Theme.Accent) : Theme.B(Theme.Surface); b.Opacity = 1; };
            return b;
        }
    }
}
