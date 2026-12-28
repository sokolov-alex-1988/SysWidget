// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace SysWidget
{
    /// <summary>
    /// Вкладка «Процессы»: панель действий, фильтр, виды (список, группы, дерево), таблица (ProcGrid), панель сведений
    /// о выбранном процессе и строка состояния. Данные собирает ProcCollector в фоновом потоке раз в 2 секунды, только
    /// пока вкладка на экране; тяжёлые сведения (командная строка, владелец) читаются при выборе строки.
    /// </summary>
    public sealed partial class Dashboard
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr h);
        [DllImport("psapi.dll")]
        static extern bool EmptyWorkingSet(IntPtr h);

        const uint PROCESS_SET_QUOTA = 0x0100, PROCESS_QUERY_INFORMATION = 0x0400;

        ProcGridHost _pgHost;
        ProcGrid _pg;
        ProcCollector _pc;
        DispatcherTimer _procTimer, _detTimer;
        TextBlock _procStatus, _procHint, _detLeft, _detRight;
        Border _detBox;
        TextBox _procFilter;
        readonly List<Border> _modeChips = new List<Border>();
        readonly List<TextBlock> _modeTexts = new List<TextBlock>();
        readonly List<Border> _styleChips = new List<Border>();
        readonly List<TextBlock> _styleTexts = new List<TextBlock>();
        Action _modeRefresh, _styleRefresh;       // обновление подписей выпадающих списков «Показать» и «Вид»
        readonly Dictionary<int, ProcDetail> _details = new Dictionary<int, ProcDetail>();
        int _procBusy;
        int _pStyle, _pMode;                 // вид таблицы и режим фильтра: запоминаются в dashboard.json
        string _procTabName = "";

        /// <summary>Процессы, которые нельзя завершать и приостанавливать: от них зависит работа Windows.</summary>
        static readonly HashSet<string> Critical = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "System", "Registry", "smss.exe", "csrss.exe", "wininit.exe", "winlogon.exe", "services.exe", "lsass.exe",
            "Memory Compression", "System Idle Process", "Secure System"
        };

        FrameworkElement BuildProcView()
        {
            // окно собирается заново при каждом открытии — списки чипов не должны копить старые
            _modeChips.Clear();
            _modeTexts.Clear();
            _styleChips.Clear();
            _styleTexts.Clear();
            var host = new Grid();
            host.Visibility = Visibility.Collapsed;
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });                       // панель действий
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });   // таблица
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });                       // сведения
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });                       // строка состояния

            // ---- панель действий и фильтр
            var bar = new WrapPanel();
            bar.Margin = new Thickness(14, 8, 14, 2);
            TextBlock t;
            bar.Children.Add(PillBtn(Lang.S("Завершить процесс", "End process"), delegate { ProcTerminate(_pg.Selected); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Приостановить", "Suspend"), delegate { ProcSuspend(_pg.Selected, true); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Возобновить", "Resume"), delegate { ProcSuspend(_pg.Selected, false); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Освободить память процесса", "Free process memory"), delegate { ProcFreeMemory(_pg.Selected); }, out t));
            bar.Children.Add(PillBtn(Lang.S("В карантин", "Quarantine"), delegate { ProcQuarantine(_pg.Selected); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Правило", "Rule"), delegate { ProcRuleFor(_pg.Selected); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Открыть папку", "Open folder"), delegate { ProcOpenFolder(_pg.Selected); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Найти в интернете", "Search the web"), delegate { ProcWebSearch(); }, out t));
            Border vtBtn = PillBtn(Lang.S("VirusTotal", "VirusTotal"), delegate { ProcVirusTotal(); }, out t);
            vtBtn.ToolTip = Theme.Tip(Lang.S("Посчитать SHA-256 файла процесса и открыть его отчёт на VirusTotal в браузере. Сам файл никуда не отправляется.",
                "Compute the process file SHA-256 and open its VirusTotal report in the browser. The file itself is not uploaded."));
            bar.Children.Add(vtBtn);

            TextBlock fl = Small(10.5, cMid);
            fl.Text = Lang.S("Фильтр:", "Filter:");
            fl.VerticalAlignment = VerticalAlignment.Center;
            fl.Margin = new Thickness(10, 0, 6, 4);
            bar.Children.Add(fl);

            _procFilter = MakeFilter(Lang.S("Имя, описание, компания, издатель, путь, PID или автозапуск", "Name, description, company, publisher, path, PID or autostart"));
            _procFilter.TextChanged += delegate { if (_pg != null) { _pg.Filter = _procFilter.Text; ProcUpdateStatus(); } };
            bar.Children.Add(_procFilter);

            string[] modes = { Lang.S("Все", "All"), Lang.S("Приложения", "Applications"), Lang.S("Не системные", "Non-system") };
            string[] styles = { Lang.S("Список", "List"), Lang.S("Группы", "Groups"), Lang.S("Дерево", "Tree") };
            // названия пунктов хранятся в TextBlock без родителя: по ним строка состояния пишет, что показано
            foreach (string s in modes) _modeTexts.Add(new TextBlock { Text = s });
            foreach (string s in styles) _styleTexts.Add(new TextBlock { Text = s });
            bar.Children.Add(DropPill(Lang.S("Показать", "Show"), modes, delegate { return _pg == null ? _pMode : _pg.Mode; }, delegate(int i) { ProcSetMode(i); }, out _modeRefresh));
            bar.Children.Add(DropPill(Lang.S("Вид", "View"), styles, delegate { return _pg == null ? _pStyle : _pg.ViewStyle; }, delegate(int i) { ProcSetStyle(i); }, out _styleRefresh));
            Grid.SetRow(bar, 0);
            host.Children.Add(bar);

            // ---- таблица
            _pgHost = new ProcGridHost();
            _pg = _pgHost.Grid_;
            _pg.ViewStyle = _pStyle;
            _pg.Mode = _pMode;
            _pgHost.Margin = new Thickness(14, 2, 10, 0);
            _pg.SelectionChanged += delegate { ProcUpdateStatus(); ProcSelectionChanged(); };
            _pg.DeleteRequested += delegate(ProcRow r) { ProcTerminate(r); };
            _pg.ContextRequested += delegate(ProcRow r) { ProcContext(r); };
            _pg.RowActivated += delegate(ProcRow r) { ProcWhyRisk(r); };
            Grid.SetRow(_pgHost, 1);
            host.Children.Add(_pgHost);

            // ---- сведения о выбранном процессе
            _detBox = new Border();
            _detBox.Margin = new Thickness(14, 6, 14, 0);
            _detBox.Padding = new Thickness(10, 6, 10, 6);
            _detBox.Background = Theme.B(cCard);
            _detBox.BorderBrush = Theme.B(cEdge);
            _detBox.BorderThickness = new Thickness(1);
            _detBox.CornerRadius = new CornerRadius(Theme.RadiusPill);
            var dg = new Grid();
            dg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            dg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _detLeft = Small(10, cHi);
            _detLeft.TextWrapping = TextWrapping.Wrap;
            _detLeft.Margin = new Thickness(0, 0, 14, 0);
            _detLeft.LineHeight = Theme.Fs(10) * 1.4;
            _detLeft.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            _detRight = Small(10, cHi);
            _detRight.TextWrapping = TextWrapping.Wrap;
            _detRight.LineHeight = Theme.Fs(10) * 1.4;
            _detRight.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            Grid.SetColumn(_detLeft, 0);
            Grid.SetColumn(_detRight, 1);
            dg.Children.Add(_detLeft);
            dg.Children.Add(_detRight);
            // длинная командная строка и путь не должны раздувать панель на всё окно: ограничиваем высоту и даём прокрутку
            var detScroll = new ScrollViewer();
            detScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            detScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            detScroll.Focusable = false;
            detScroll.MaxHeight = 150;
            detScroll.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), SettingsWindow.ScrollBarStyle());
            detScroll.Content = dg;
            _detBox.Child = detScroll;
            Grid.SetRow(_detBox, 2);
            host.Children.Add(_detBox);
            ProcShowDetails(null);

            // ---- строка состояния
            host.Children.Add(MakeStatusRow(3, out _procStatus, out _procHint));

            ProcMarkModes();
            return host;
        }

        void ProcMarkModes()
        {
            if (_modeRefresh != null) _modeRefresh();
            if (_styleRefresh != null) _styleRefresh();
        }

        void ProcSetMode(int mode)
        {
            if (_pg == null) return;
            _pg.Mode = mode;
            _pMode = mode;
            Save();
            ProcMarkModes();
            ProcUpdateStatus();
        }

        void ProcSetStyle(int style)
        {
            if (_pg == null) return;
            _pg.ViewStyle = style;
            _pStyle = style;
            Save();
            ProcMarkModes();
            ProcUpdateStatus();
        }

        // ------------------------------------------------------------ обновление данных

        /// <summary>Включить или выключить сбор данных: идёт только пока вкладка «Процессы» на экране.</summary>
        void ProcActivate(bool on)
        {
            if (on)
            {
                if (_win == null || !_win.IsVisible) return;
                if (_pc == null) _pc = new ProcCollector();
                string ee = NetEtw.Use("procs", true); if (ee.Length > 0) ErrorLog.Write("etw start", ee);
                if (_procTimer == null)
                {
                    _procTimer = new DispatcherTimer();
                    _procTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(100, Prefs.UpdateMs));
                    _procTimer.Tick += delegate { ProcRefresh(); };
                }
                if ((DateTime.Now - Autostart.Checked).TotalMinutes > 5) Autostart.Run(null);
                if (!_procTimer.IsEnabled) { _procTimer.Start(); ProcRefresh(); }
            }
            else
            {
                if (_procTimer != null) _procTimer.Stop();
                if (_detTimer != null) _detTimer.Stop();
                NetEtw.Use("procs", false);
            }
        }

        void ProcRefresh()
        {
            if (_pc == null || _win == null || _procBusy != 0) return;
            _procBusy = 1;
            ProcCollector pc = _pc;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                List<ProcRow> rows = null;
                try { rows = pc.Sample(); }
                catch (Exception ex) { ErrorLog.Write("proc sample", ex); }
                Window w = _win;
                if (w == null) { _procBusy = 0; return; }
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    _procBusy = 0;
                    if (rows == null || _win == null || _tab != 1 || _pg == null) return;
                    _pg.SetRows(rows);
                    ProcUpdateStatus();
                    ProcShowDetails(_pg.Selected);      // значения в сведениях обновляются вместе с таблицей
                });
            });
        }

        void ProcUpdateStatus()
        {
            if (_pg == null || _procStatus == null) return;
            int all = _pg.AllCount;
            if (_tabTexts[1] != null && _procTabName.Length > 0 && all > 0) SetText(_tabTexts[1], _procTabName + " [" + all + "]");

            // число процессов — в подписи вкладки «Процессы [N]», выбранный процесс (имя, PID, путь) —
            // в панели сведений под таблицей, режим и фильтр — на чипах и в поле фильтра; в строке не дублируем
            SetText(_procStatus, "");

            SetText(_procHint, "");
        }

        // ------------------------------------------------------------ сведения о выбранном процессе

        void ProcSelectionChanged()
        {
            ProcRow r = _pg.Selected;
            ProcShowDetails(r);
            // командная строка и владелец читаются через WMI — после короткой паузы, чтобы не дёргать при пролистывании стрелками
            if (r == null || r.Pid < 0) return;
            if (_details.ContainsKey(r.Pid)) return;
            if (_detTimer == null)
            {
                _detTimer = new DispatcherTimer();
                _detTimer.Interval = TimeSpan.FromMilliseconds(250);
                _detTimer.Tick += delegate { _detTimer.Stop(); ProcLoadDetail(); };
            }
            _detTimer.Stop();
            _detTimer.Start();
        }

        void ProcLoadDetail()
        {
            ProcRow r = _pg == null ? null : _pg.Selected;
            if (r == null || r.Pid < 0 || _details.ContainsKey(r.Pid)) return;
            int pid = r.Pid;
            string path = r.Path;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                ProcDetail d = ProcDetail.Query(pid, path);
                Window w = _win;
                if (w == null) return;
                w.Dispatcher.BeginInvoke((Action)delegate
                {
                    if (_win == null) return;
                    _details[pid] = d;
                    ProcRow cur = _pg == null ? null : _pg.Selected;
                    if (cur != null && cur.Pid == pid) ProcShowDetails(cur);
                });
            });
        }

        static void DetLine(TextBlock tb, string label, string value, string valueColor)
        {
            if (tb.Inlines.Count > 0) tb.Inlines.Add(new System.Windows.Documents.LineBreak());
            var l = new System.Windows.Documents.Run(label + ": ");
            l.Foreground = Theme.B(cMid);
            var v = new System.Windows.Documents.Run(string.IsNullOrEmpty(value) ? "—" : value);
            v.Foreground = Theme.B(valueColor);
            tb.Inlines.Add(l);
            tb.Inlines.Add(v);
        }

        /// <summary>Командная строка в панели сведений: одна строка и не длиннее max символов (у консольных программ бывают килобайты JSON).</summary>
        static string ProcClipLine(string s, int max)
        {
            s = (s ?? "").Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
            if (s.Length <= max) return s;
            return s.Substring(0, max) + "… (+" + (s.Length - max).ToString(CultureInfo.InvariantCulture) + Lang.S(" симв.)", " chars)");
        }

        static string Ago(DateTime started)
        {
            if (started == DateTime.MinValue) return "";
            TimeSpan t = DateTime.Now - started;
            string s = t.TotalDays >= 1 ? ((int)t.TotalDays) + Lang.S(" д ", " d ") + t.Hours + Lang.S(" ч", " h")
                     : t.TotalHours >= 1 ? t.Hours + Lang.S(" ч ", " h ") + t.Minutes + Lang.S(" мин", " min")
                     : t.Minutes + Lang.S(" мин", " min");
            return started.ToString("d MMM HH:mm", CultureInfo.CurrentCulture) + " (" + s + ")";
        }

        void ProcShowDetails(ProcRow r)
        {
            if (_detLeft == null) return;
            _detLeft.Inlines.Clear();
            _detRight.Inlines.Clear();
            if (r == null)
            {
                DetLine(_detLeft, Lang.S("Сведения", "Details"), Lang.S("выберите процесс в списке", "select a process in the list"), cMid);
                return;
            }

            if (r.Members > 0)
            {
                // группа одноимённых процессов
                DetLine(_detLeft, Lang.S("Группа", "Group"), r.Name, cHi);
                DetLine(_detLeft, Lang.S("Файл", "File"), r.Path, cLabel);
                DetLine(_detLeft, Lang.S("Сводно", "Total"), Lang.S("память ", "memory ") + r.WsMb.ToString("0", CultureInfo.CurrentCulture) + Lang.S(" МБ", " MB")
                    + (r.Cpu >= 0 ? Lang.S(" · ЦП ", " · CPU ") + r.Cpu.ToString("0.0", CultureInfo.CurrentCulture) + " %" : "")
                    + Lang.S(" · соединений ", " · connections ") + r.Conns, cLabel);
                DetLine(_detRight, Lang.S("Риск (наибольший)", "Risk (highest)"), r.Risk + "%  " + r.RiskWhy, r.Risk >= 50 ? Theme.WarnColor : r.Risk >= 25 ? Theme.BattMidColor : cLabel);
                DetLine(_detRight, Lang.S("Действия", "Actions"), Lang.S("применяются ко всем процессам группы", "apply to every process of the group"), cMid);
                return;
            }

            ProcDetail d;
            _details.TryGetValue(r.Pid, out d);
            ProcRow parent = _pg.FindPid(r.ParentPid);

            DetLine(_detLeft, Lang.S("Процесс", "Process"), r.Name + "  ·  PID " + r.Pid
                + (parent != null ? "  ·  " + Lang.S("родитель ", "parent ") + parent.Name + " (" + r.ParentPid + ")" : ""), cHi);
            DetLine(_detLeft, Lang.S("Файл", "File"), r.Path.Length > 0 ? r.Path : (r.Denied ? Lang.S("нет доступа", "no access") : ""), cLabel);
            DetLine(_detLeft, Lang.S("Версия", "Version"), d == null ? "…" : (d.FileVersion + (d.FileSize.Length > 0 ? "  ·  " + d.FileSize : "")), cLabel);
            DetLine(_detLeft, Lang.S("Командная строка", "Command line"), d == null ? "…" : ProcClipLine(d.CommandLine, 400), cLabel);
            DetLine(_detLeft, Lang.S("Пользователь", "User"), d == null ? "…" : d.Owner, cLabel);
            DetLine(_detLeft, Lang.S("Запущен", "Started"), Ago(r.Started), cLabel);

            string sig = r.Signed == 0 ? Lang.S("проверяется…", "checking…") : r.SigNote + (r.Publisher.Length > 0 ? "  ·  " + r.Publisher : "");
            DetLine(_detRight, Lang.S("Подпись", "Signature"), r.Path.Length == 0 ? "" : sig,
                r.Signed == 1 ? cOk : r.Signed >= 2 ? Theme.BattMidColor : cLabel);
            DetLine(_detRight, Lang.S("Риск", "Risk"), r.Path.Length == 0 ? r.RiskWhy : r.Risk + "%  " + r.RiskWhy,
                r.Risk >= 50 ? Theme.WarnColor : r.Risk >= 25 ? Theme.BattMidColor : cLabel);
            DetLine(_detRight, Lang.S("Службы", "Services"), r.Services, cLabel);
            DetLine(_detRight, Lang.S("Автозапуск", "Autostart"), r.Autostart, cLabel);
            string conn = r.Conns == 0 ? Lang.S("нет", "none")
                : r.Conns + "  (" + string.Join(", ", r.Remotes.GetRange(0, Math.Min(3, r.Remotes.Count)).ToArray()) + (r.Remotes.Count > 3 ? "…" : "") + ")";
            DetLine(_detRight, Lang.S("Соединения TCP", "TCP connections"), conn, cLabel);
            DetLine(_detRight, Lang.S("Память", "Memory"), r.WsMb.ToString("0", CultureInfo.CurrentCulture) + Lang.S(" МБ рабочий набор", " MB working set")
                + (d != null && d.PrivateMb >= 0 ? " · " + d.PrivateMb.ToString("0", CultureInfo.CurrentCulture) + Lang.S(" МБ частная", " MB private") : "")
                + (d != null && d.Threads >= 0 ? Lang.S(" · потоков ", " · threads ") + d.Threads : "")
                + (d != null && d.Handles >= 0 ? Lang.S(" · дескрипторов ", " · handles ") + d.Handles : ""), cLabel);
        }

        // ------------------------------------------------------------ действия

        string ProcCaption { get { return Lang.S("SysWidget — процессы", "SysWidget — processes"); } }

        /// <summary>Причина, по которой с процессом нельзя делать такие действия; null — можно.</summary>
        string ProcProtected(ProcRow r)
        {
            if (r.Pid <= 4 || Critical.Contains(r.Name))
                return Lang.S("Это системный процесс Windows: его остановка приведёт к сбою или остановке системы.",
                              "This is a Windows system process: stopping it would crash or halt the system.");
            // самозащита антивируса: любая попытка открыть процесс на запись трактуется как атака
            if (SecurityProcs.IsProtected(r.Name))
                return Lang.S("Это процесс защитной программы (антивирус или EDR). Его защищает самозащита: " +
                              "виджет такие процессы не останавливает и не приостанавливает — вмешайтесь средствами самой программы.",
                              "This belongs to a security product (antivirus or EDR). Its self-defence protects it: " +
                              "the widget does not stop or suspend such processes — use the product's own tools.");
            if (r.Pid == Process.GetCurrentProcess().Id)
                return Lang.S("Это сам SysWidget. Закройте его из меню значка в трее.", "This is SysWidget itself. Close it from the tray menu.");
            return null;
        }

        /// <summary>Процессы, к которым относится действие: у группы — все её процессы, иначе сам процесс.</summary>
        List<ProcRow> ProcTargets(ProcRow r)
        {
            if (r != null && r.Members > 0) return _pg.SelectedMembers();
            var l = new List<ProcRow>();
            if (r != null) l.Add(r);
            return l;
        }

        void ProcMessage(string text)
        {
            DarkDialog.Show(_win, text, ProcCaption, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        string ProcRightsHint()
        {
            return "";
        }

        void ProcTerminate(ProcRow r)
        {
            if (r == null) { ProcMessage(Lang.S("Выберите процесс в списке.", "Select a process in the list.")); return; }
            List<ProcRow> targets = ProcTargets(r);
            if (targets.Count == 0) return;
            foreach (ProcRow x in targets)
            {
                string why = ProcProtected(x);
                if (why != null) { ProcMessage(x.Name + " (PID " + x.Pid + ")\n\n" + why); return; }
            }
            string q = targets.Count > 1
                ? Lang.S("Завершить все процессы «", "End all ") + targets[0].Name + Lang.S("» (", " processes (") + targets.Count + Lang.S(" шт.)?", ")?")
                : Lang.S("Завершить процесс ", "End process ") + targets[0].Name + " (PID " + targets[0].Pid + ")?";
            q += "\n\n" + Lang.S("Несохранённые данные программы будут потеряны.", "Unsaved data of the program will be lost.");
            if (DarkDialog.Show(_win, q, ProcCaption, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

            int failed = 0;
            string lastError = "";
            foreach (ProcRow x in targets)
            {
                try
                {
                    using (Process p = Process.GetProcessById(x.Pid))
                    {
                        // номер мог достаться другому процессу — сверяем имя
                        if (string.Equals(p.ProcessName + ".exe", x.Name, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(p.ProcessName, x.Name, StringComparison.OrdinalIgnoreCase))
                            p.Kill();
                    }
                }
                catch (ArgumentException) { }          // уже завершился
                catch (Exception ex)
                {
                    failed++;
                    lastError = ex.Message;
                    ErrorLog.Write("proc kill " + x.Name, ex);
                }
            }
            string kn = targets[0].Name;
            if (kn.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) kn = kn.Substring(0, kn.Length - 4);
            ActionLog.Add(0, Lang.S("Завершён процесс: ", "Ended process: ") + targets[0].Name + (targets.Count > 1 ? " ×" + targets.Count : "") + (failed > 0 ? Lang.S(" (не удалось: ", " (failed: ") + failed + ")" : ""),
                failed == 0 ? "kill|" + kn.ToLowerInvariant() : "");
            if (failed > 0)
                ProcMessage(Lang.S("Не удалось завершить процессов: ", "Could not end processes: ") + failed + "\n" + lastError + ProcRightsHint());
            ProcRefreshSoon();
        }

        void ProcSuspend(ProcRow r, bool suspend)
        {
            if (r == null) { ProcMessage(Lang.S("Выберите процесс в списке.", "Select a process in the list.")); return; }
            List<ProcRow> targets = ProcTargets(r);
            foreach (ProcRow x in targets)
            {
                string why = ProcProtected(x);
                if (why != null) { ProcMessage(x.Name + " (PID " + x.Pid + ")\n\n" + why); return; }
            }
            int failed = 0;
            foreach (ProcRow x in targets)
            {
                try
                {
                    using (Process p = Process.GetProcessById(x.Pid))
                    {
                        // номер мог достаться другому процессу — сверяем имя
                        if (!string.Equals(p.ProcessName + ".exe", x.Name, StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(p.ProcessName, x.Name, StringComparison.OrdinalIgnoreCase)) continue;
                        if (SysActions.SuspendPid(x.Pid, suspend) != 0) failed++;
                    }
                }
                catch (ArgumentException) { }          // уже завершился
                catch (Exception ex) { failed++; ErrorLog.Write("proc suspend", ex); }
            }
            if (failed > 0) ProcMessage(Lang.S("Не удалось выполнить действие для процессов: ", "The action failed for processes: ") + failed + ProcRightsHint());
            else
            {
                string sn = r.Name;
                if (sn.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) sn = sn.Substring(0, sn.Length - 4);
                ActionLog.Add(0, (suspend ? Lang.S("Приостановлен процесс: ", "Process suspended: ") : Lang.S("Возобновлён процесс: ", "Process resumed: ")) + sn,
                    suspend ? "suspend|" + sn.ToLowerInvariant() : "");
            }
        }

        void ProcFreeMemory(ProcRow r)
        {
            if (r == null) { ProcMessage(Lang.S("Выберите процесс в списке.", "Select a process in the list.")); return; }
            int failed = 0, skipped = 0;
            foreach (ProcRow x in ProcTargets(r))
            {
                // антивирусы и защищённые системные процессы не сбрасываем: самозащита KES считает это атакой
                if (!ProcessPanel.CanClose(x.Name)) { skipped++; continue; }
                IntPtr h = OpenProcess(PROCESS_SET_QUOTA | PROCESS_QUERY_INFORMATION, false, x.Pid);
                if (h == IntPtr.Zero) { failed++; continue; }
                try { EmptyWorkingSet(h); }
                finally { CloseHandle(h); }
            }
            if (failed > 0) ProcMessage(Lang.S("Нет доступа к процессам: ", "No access to processes: ") + failed + ProcRightsHint());
            else if (skipped > 0) ProcMessage(Lang.S("Пропущены защищённые процессы: ", "Protected processes skipped: ") + skipped);
            ProcRefreshSoon();
        }

        void ProcOpenFolder(ProcRow r)
        {
            if (r == null || r.Path.Length == 0) { ProcMessage(Lang.S("У выбранного процесса нет доступного пути к файлу.", "The selected process has no available file path.")); return; }
            try { Process.Start("explorer.exe", "/select,\"" + r.Path + "\""); }
            catch (Exception ex) { ErrorLog.Write("proc open folder", ex); }
        }

        void ProcWebSearch()
        {
            ProcRow r = _pg == null ? null : _pg.Selected;
            if (r == null) { ProcMessage(Lang.S("Выберите процесс в списке.", "Select a process in the list.")); return; }
            WebSearchGo(WebSearch.ProcessQuery(r.Name), ProcCaption);
        }

        void ProcVirusTotal()
        {
            ProcRow r = _pg == null ? null : _pg.Selected;
            if (r == null) { ProcMessage(Lang.S("Выберите процесс в списке.", "Select a process in the list.")); return; }
            VirusTotalFor(r.Path, ProcCaption);
        }

        void ProcSetPriority(ProcRow r, ProcessPriorityClass pc)
        {
            if (r == null) return;
            List<ProcRow> targets = ProcTargets(r);
            foreach (ProcRow x in targets)
            {
                string why = ProcProtected(x);
                if (why != null) { ProcMessage(x.Name + " (PID " + x.Pid + ")\n\n" + why); return; }
            }
            int failed = 0;
            foreach (ProcRow x in targets)
            {
                try
                {
                    using (Process p = Process.GetProcessById(x.Pid))
                    {
                        if (!string.Equals(p.ProcessName + ".exe", x.Name, StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(p.ProcessName, x.Name, StringComparison.OrdinalIgnoreCase)) continue;
                        p.PriorityClass = pc;
                    }
                }
                catch (ArgumentException) { }          // уже завершился
                catch (Exception ex) { failed++; ErrorLog.Write("proc priority", ex); }
            }
            if (failed > 0) ProcMessage(Lang.S("Не удалось изменить приоритет у процессов: ", "Could not change the priority of processes: ") + failed + ProcRightsHint());
        }

        void ProcWhyRisk(ProcRow r)
        {
            if (r == null) return;
            ProcMessage(r.Name + (r.Pid >= 0 ? "  (PID " + r.Pid + ")" : "") + "\n\n" + Lang.S("Риск: ", "Risk: ") + r.Risk + "%\n" + r.RiskWhy
                + (r.Path.Length > 0 ? "\n\n" + r.Path : ""));
        }

        /// <summary>Сразу после действия обновляем список, не дожидаясь очередного такта.</summary>
        void ProcRefreshSoon()
        {
            if (_win == null) return;
            _win.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate { ProcRefresh(); });
        }

        void ProcContext(ProcRow r)
        {
            var m = DarkMenu.Create();

            m.Items.Add(MenuEntry(Lang.S("Завершить процесс", "End process"), delegate { ProcTerminate(r); }));
            m.Items.Add(MenuEntry(Lang.S("Приостановить", "Suspend"), delegate { ProcSuspend(r, true); }));
            m.Items.Add(MenuEntry(Lang.S("Возобновить", "Resume"), delegate { ProcSuspend(r, false); }));
            m.Items.Add(MenuEntry(Lang.S("Освободить память процесса", "Free process memory"), delegate { ProcFreeMemory(r); }));

            var pri = new MenuItem();
            pri.Header = Lang.S("Приоритет", "Priority");
            pri.Foreground = Theme.B(cHi);
            pri.Items.Add(MenuEntry(Lang.S("Низкий", "Low"), delegate { ProcSetPriority(r, ProcessPriorityClass.Idle); }));
            pri.Items.Add(MenuEntry(Lang.S("Ниже обычного", "Below normal"), delegate { ProcSetPriority(r, ProcessPriorityClass.BelowNormal); }));
            pri.Items.Add(MenuEntry(Lang.S("Обычный", "Normal"), delegate { ProcSetPriority(r, ProcessPriorityClass.Normal); }));
            pri.Items.Add(MenuEntry(Lang.S("Выше обычного", "Above normal"), delegate { ProcSetPriority(r, ProcessPriorityClass.AboveNormal); }));
            pri.Items.Add(MenuEntry(Lang.S("Высокий", "High"), delegate { ProcSetPriority(r, ProcessPriorityClass.High); }));
            m.Items.Add(pri);

            m.Items.Add(new Separator());
            m.Items.Add(MenuEntry(Lang.S("Открыть папку с файлом", "Open file folder"), delegate { ProcOpenFolder(r); }));
            m.Items.Add(MenuEntry(Lang.S("Найти в интернете", "Search the web"), delegate { WebSearchGo(WebSearch.ProcessQuery(r.Name), ProcCaption); }));
            m.Items.Add(MenuEntry(Lang.S("Проверить на VirusTotal", "Check on VirusTotal"), delegate { VirusTotalFor(r.Path, ProcCaption); }));
            m.Items.Add(MenuEntry(Lang.S("Копировать путь", "Copy path"), delegate { try { if (r.Path.Length > 0) Clipboard.SetText(r.Path); } catch { } }));
            m.Items.Add(MenuEntry(Lang.S("Почему такой риск", "Why this risk"), delegate { ProcWhyRisk(r); }));

            m.PlacementTarget = _pg;
            m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            m.IsOpen = true;
        }

        MenuItem MenuEntry(string header, Action click)
        {
            var mi = new MenuItem();
            int tab = header.IndexOf('\t');
            if (tab >= 0) { mi.Header = header.Substring(0, tab); mi.InputGestureText = header.Substring(tab + 1); }
            else mi.Header = header;
            mi.Foreground = Theme.B(cHi);
            mi.Click += delegate { click(); };
            return mi;
        }
    }
}
