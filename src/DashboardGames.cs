// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SysWidget
{
    /// <summary>
    /// Вкладка «Игры» (группа «Действия»): чек-лист «Перед игрой» (экран и частота обновления,
    /// план питания, память, диск, частота ЦП, питание от сети, фоновые программы, оверлеи),
    /// кнопка «Подготовить к игре», обратимые переключатели Windows для игр (Game DVR, игровой режим,
    /// HAGS), опции профиля «Игра» и «Отчёт после игры».
    /// </summary>
    public sealed partial class Dashboard
    {
        const int TabGames = 15;

        sealed class GameRow
        {
            public string Key = "", Name = "", State = "", Detail = "", Hint = "";
            public int Sev;       // 0 — в порядке, 1 — замечание, 2 — проблема, 3 — нет данных
        }

        FrameworkElement _gamesHost;
        TableHost _gmTableHost;
        TableGrid _gmTable;
        TextBlock _gmStatus, _gmHint, _gmDetL, _gmDetR;
        readonly List<GameRow> _gmRows = new List<GameRow>();
        string _gmSig = "";
        DisplayModeInfo _gmDisp;
        DateTime _gmDispAt = DateTime.MinValue, _gmTickAt = DateTime.MinValue;
        volatile ProcessInfo[] _gmProcs;
        volatile int _gmGen;
        TextBlock _gmDvrText, _gmModeText, _gmHagsText, _gmLowerText, _gmReduceText, _gmTweaksText, _gmReportOptText, _gmFsQuietText, _gmFsGameText;
        bool _gmHagsBusy;

        FrameworkElement BuildGamesView()
        {
            _gmRows.Clear();
            _gmSig = "";
            _gmDisp = null;
            _gmDispAt = DateTime.MinValue;
            _gmProcs = null;
            _gmHagsBusy = false;
            var host = new Grid();
            host.Visibility = Visibility.Collapsed;
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var bar = new WrapPanel();
            bar.Margin = new Thickness(14, 8, 14, 2);
            TextBlock t;
            Border b = PillBtn(Lang.S("Подготовить к игре", "Prepare for game"), delegate { GamesPrepare(); }, out t);
            b.ToolTip = Theme.Tip(Lang.S("Включает профиль «Игра» (высокая производительность, тихие часы), освобождает память простаивающих программ и применяет выбранные опции профиля.",
                "Applies the Game profile (high performance, quiet hours), frees idle memory and applies the selected profile options."));
            bar.Children.Add(b);
            bar.Children.Add(PillBtn(Lang.S("Обновить", "Refresh"), delegate { _gmDispAt = DateTime.MinValue; GamesRefresh(true); }, out t));
            bar.Children.Add(PillBtn(Lang.S("Параметры экрана", "Display settings"), delegate { GamesOpenDisplay(); }, out t));
            TextBlock dt;
            bar.Children.Add(PillBtn(Lang.S("Game DVR", "Game DVR"), delegate { GamesToggleDvr(); }, out dt)); _gmDvrText = dt;
            TextBlock mt;
            bar.Children.Add(PillBtn(Lang.S("Игровой режим", "Game Mode"), delegate { GamesToggleMode(); }, out mt)); _gmModeText = mt;
            TextBlock ht;
            bar.Children.Add(PillBtn(Lang.S("HAGS", "HAGS"), delegate { GamesToggleHags(); }, out ht)); _gmHagsText = ht;
            bar.Children.Add(PillBtn(Lang.S("Отчёт после игры", "Post-game report"), delegate { GamesShowReport(); }, out t));
            Grid.SetRow(bar, 0);
            host.Children.Add(bar);

            var opt = new WrapPanel();
            opt.Margin = new Thickness(14, 2, 14, 4);
            TextBlock lbl = Small(10.5, cMid);
            lbl.Text = Lang.S("Профиль «Игра»:", "Game profile:");
            lbl.VerticalAlignment = VerticalAlignment.Center;
            lbl.Margin = new Thickness(0, 0, 8, 4);
            opt.Children.Add(lbl);
            TextBlock rt;
            opt.Children.Add(PillBtn(Lang.S("Реже обновлять", "Slower updates"), delegate { GamesToggleOption("reduce"); }, out rt)); _gmReduceText = rt;
            TextBlock lt;
            opt.Children.Add(PillBtn(Lang.S("Фон — ниже приоритет", "Lower background priority"), delegate { GamesToggleOption("lower"); }, out lt)); _gmLowerText = lt;
            TextBlock tw;
            opt.Children.Add(PillBtn(Lang.S("Game Mode/DVR", "Game Mode/DVR"), delegate { GamesToggleOption("tweaks"); }, out tw)); _gmTweaksText = tw;
            TextBlock rp;
            opt.Children.Add(PillBtn(Lang.S("Отчёт после игры", "Post-game report"), delegate { GamesToggleOption("report"); }, out rp)); _gmReportOptText = rp;
            TextBlock fq;
            Border fqb = PillBtn(Lang.S("Тишина в полном экране: вкл", "Quiet in fullscreen: on"), delegate
            {
                FullscreenAuto.SetQuiet(!FullscreenAuto.QuietEnabled);
                GamesRefresh(false);
            }, out fq);
            _gmFsQuietText = fq;
            opt.Children.Add(fqb);
            TextBlock fg;
            opt.Children.Add(PillBtn(Lang.S("Профиль «Игра» в полном экране: выкл", "Game profile in fullscreen: off"), delegate
            {
                FullscreenAuto.SetGame(!FullscreenAuto.GameEnabled);
                GamesRefresh(false);
            }, out fg));
            _gmFsGameText = fg;
            Grid.SetRow(opt, 1);
            host.Children.Add(opt);

            _gmTableHost = new TableHost();
            _gmTable = _gmTableHost.Table;
            _gmTableHost.Margin = new Thickness(14, 2, 10, 0);
            _gmTable.KeyOf = delegate(object o) { return ((GameRow)o).Key; };
            _gmTable.SelectionChanged += delegate { GamesDetails(); };
            _gmTable.SetColumns(GameColumns(), -1, false);
            Grid.SetRow(_gmTableHost, 2);
            host.Children.Add(_gmTableHost);

            host.Children.Add(MakeDetails(3, out _gmDetL, out _gmDetR));
            host.Children.Add(MakeStatusRow(4, out _gmStatus, out _gmHint));
            _gamesHost = host;
            GamesDetails();
            GamesRefresh(true);
            return host;
        }

        GridColumn[] GameColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Проверка", "Check"), Width = 210, Min = 100,
                    Text = delegate(object o) { return ((GameRow)o).Name; }, Color = delegate(object o) { return Theme.TextHi; } },
                new GridColumn { Title = Lang.S("Состояние", "State"), Width = 170, Min = 70,
                    Text = delegate(object o) { return ((GameRow)o).State; },
                    Color = delegate(object o) { int k = ((GameRow)o).Sev; return k == 0 ? Theme.OkColor : k == 1 ? Theme.BattMidColor : k == 2 ? Theme.WarnColor : cMid; } },
                new GridColumn { Title = Lang.S("Подробности", "Details"), Width = 620, Min = 140, Flex = true,
                    Text = delegate(object o) { return ((GameRow)o).Detail; }, Color = delegate(object o) { return Theme.TextMid; } }
            };
        }

        void GamesDetails()
        {
            if (_gmDetL == null) return;
            _gmDetL.Inlines.Clear();
            _gmDetR.Inlines.Clear();
            GameRow r = _gmTable != null ? _gmTable.Selected as GameRow : null;
            if (r == null)
            {
                DetLine(_gmDetL, Lang.S("Сведения", "Details"), Lang.S("выберите проверку в списке", "select a check in the list"), cMid);
                return;
            }
            string sc = r.Sev == 0 ? Theme.OkColor : r.Sev == 1 ? Theme.BattMidColor : r.Sev == 2 ? Theme.WarnColor : cMid;
            DetLine(_gmDetL, r.Name, r.State, sc);
            if (r.Detail.Length > 0) DetLine(_gmDetR, Lang.S("Подробности", "Details"), r.Detail, cLabel);
            if (r.Hint.Length > 0) DetLine(_gmDetR, Lang.S("Что сделать", "What to do"), r.Hint, cAccent);
        }

        void GamesActivate(bool on)
        {
            if (on)
            {
                if (_win == null || !_win.IsVisible) return;
                StartGameProbe();
                _gmDispAt = DateTime.MinValue;
                GamesRefresh(true);
            }
            else
            {
                _gmGen++;
            }
        }

        void StartGameProbe()
        {
            _gmGen++;
            int gen = _gmGen;
            Thread th = new Thread(delegate()
            {
                try
                {
                    FastProcSampler fast = FastProcSampler.Supported ? new FastProcSampler() : null;
                    ProcessSampler slow = fast == null ? new ProcessSampler { Light = true } : null;
                    while (_gmGen == gen)
                    {
                        try
                        {
                            ProcessInfo[] procs = fast != null ? fast.Sample() : slow.Sample();
                            if (procs != null) _gmProcs = procs;
                        }
                        catch (Exception ex) { ErrorLog.Write("game probe", ex); }
                        for (int i = 0; i < 10 && _gmGen == gen; i++) Thread.Sleep(100);
                    }
                }
                catch (Exception ex) { ErrorLog.Write("game probe loop", ex); }
            });
            th.IsBackground = true;
            th.Name = "SysWidgetGameProbe";
            th.Start();
        }

        void GamesLiveTick(SysStats s)
        {
            if ((DateTime.Now - _gmTickAt).TotalMilliseconds < 2000) return;
            _gmTickAt = DateTime.Now;
            GamesRefresh(false);
        }

        List<GameRow> GamesBuildRows()
        {
            var rows = new List<GameRow>();
            SysStats s = _w != null ? _w.LastStats : null;
            string fg = GameBoost.NormName(GameBoost.ForegroundProcessName());

            // экран
            if (_gmDisp == null || (DateTime.Now - _gmDispAt).TotalSeconds >= 5)
            {
                _gmDisp = GameBoost.CurrentDisplay();
                _gmDispAt = DateTime.Now;
            }
            var r = new GameRow { Key = "01|display", Name = Lang.S("Экран", "Display") };
            if (_gmDisp == null)
            {
                r.State = Lang.S("не удалось прочитать", "could not read");
                r.Sev = 3;
                r.Detail = Lang.S("Windows не отдала текущий режим экрана.", "Windows did not return the current display mode.");
            }
            else
            {
                r.State = _gmDisp.Width + "×" + _gmDisp.Height + " · " + _gmDisp.Hz + Lang.S(" Гц", " Hz");
                bool lower = _gmDisp.MaxHzSameSize > _gmDisp.Hz + 1;
                r.Sev = lower ? 1 : 0;
                r.Detail = lower
                    ? Lang.S("Монитор поддерживает до ", "The monitor supports up to ") + _gmDisp.MaxHzSameSize + Lang.S(" Гц при этом разрешении — сейчас ", " Hz at this resolution — now ") + _gmDisp.Hz + Lang.S(" Гц.", " Hz.")
                    : Lang.S("Частота обновления максимальная для этого разрешения", "The refresh rate is the maximum for this resolution") + (_gmDisp.MaxHzAll > _gmDisp.MaxHzSameSize ? Lang.S(" (в других режимах до ", " (up to ") + _gmDisp.MaxHzAll + Lang.S(" Гц).", " Hz in other modes).") : ".");
                if (lower) r.Hint = Lang.S("Нажмите «Параметры экрана» и выберите максимальную частоту обновления.", "Press “Display settings” and select the maximum refresh rate.");
            }
            rows.Add(r);

            // план питания
            var rp = new GameRow { Key = "02|power", Name = Lang.S("План питания", "Power plan") };
            try
            {
                List<PowerScheme> plans = PowerPlan.List();
                Guid act = PowerPlan.Active();
                bool warn; string hint = PowerPlan.Hint(act, out warn);
                rp.State = PowerPlan.ShortName(plans, act);
                rp.Sev = warn ? 1 : 0;
                rp.Detail = hint.Length > 0 ? hint : Lang.S("Ограничений частоты процессора нет.", "No CPU frequency limits.");
                if (warn) rp.Hint = Lang.S("«Подготовить к игре» включит «Высокую производительность»; вернуть прежний план — «Автопилот → Профиль → Обычный (выйти)» или «Откат».",
                    "“Prepare for game” switches to High performance; to restore the previous plan use “Autopilot → Profile → Default (exit)” or “Undo”.");
            }
            catch (Exception ex) { ErrorLog.Write("game power row", ex); rp.Sev = 3; rp.State = Lang.S("неизвестно", "unknown"); }
            rows.Add(rp);

            // профиль
            var rpr = new GameRow { Key = "03|profile", Name = Lang.S("Профиль «Игра»", "Game profile") };
            try
            {
                AutoProfileState st = AutoPilotStore.Profile;
                bool active = string.Equals(st.Active, "game", StringComparison.OrdinalIgnoreCase);
                rpr.State = active ? Lang.S("активен", "active") : (string.IsNullOrEmpty(st.Active) ? Lang.S("не активен", "not active") : AutoPilotStore.ProfileTitle(st.Active));
                rpr.Sev = active ? 0 : 3;
                rpr.Detail = active ? Lang.S("План высокой производительности и тихие часы включены.", "High performance power plan and quiet hours are on.")
                    : Lang.S("Не включён; кнопка «Подготовить к игре» включает его.", "Not applied; the “Prepare for game” button turns it on.");
                if (active) rpr.Hint = Lang.S("Выйти из профиля: «Автопилот → Профиль → Обычный (выйти)».", "Exit the profile in “Autopilot → Profile → Default (exit)”.");
            }
            catch (Exception ex) { ErrorLog.Write("game profile row", ex); rpr.Sev = 3; rpr.State = Lang.S("неизвестно", "unknown"); }
            rows.Add(rpr);

            // память
            var rm = new GameRow { Key = "04|ram", Name = Lang.S("Оперативная память", "RAM") };
            if (s == null) { rm.Sev = 3; rm.State = Lang.S("нет данных", "no data"); }
            else
            {
                double free = s.RamTotalGB - s.RamUsedGB;
                rm.State = free.ToString("0.0", CultureInfo.CurrentCulture) + Lang.S(" ГБ свободно", " GB free");
                rm.Detail = Lang.S("Занято ", "Used ") + s.RamPct.ToString("0", CultureInfo.CurrentCulture) + "%" + (s.RamTotalGB > 0 ? Lang.S(" из ", " of ") + s.RamTotalGB.ToString("0.0", CultureInfo.CurrentCulture) + Lang.S(" ГБ", " GB") : "") + ".";
                rm.Sev = s.RamPct >= 90 ? 2 : s.RamPct >= 80 ? 1 : 0;
                if (rm.Sev > 0) rm.Hint = Lang.S("Закройте лишние программы или браузер; «Подготовить к игре» освободит память простаивающих программ.", "Close extra programs or the browser; “Prepare for game” frees idle memory.");
            }
            rows.Add(rm);

            // диск
            var rd = new GameRow { Key = "05|disk", Name = Lang.S("Системный диск", "System drive") };
            try
            {
                DriveInfo di = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
                double freeGb = di.AvailableFreeSpace / 1073741824.0;
                double totalGb = di.TotalSize / 1073741824.0;
                double pct = totalGb > 0 ? freeGb * 100.0 / totalGb : 0;
                rd.State = freeGb.ToString("0.0", CultureInfo.CurrentCulture) + Lang.S(" ГБ свободно (", " GB free (") + pct.ToString("0", CultureInfo.CurrentCulture) + "%)";
                rd.Detail = Lang.S("Всего ", "Total ") + totalGb.ToString("0", CultureInfo.CurrentCulture) + Lang.S(" ГБ.", " GB.");
                rd.Sev = pct < 5 ? 2 : pct < 10 ? 1 : 0;
                if (rd.Sev > 0) rd.Hint = Lang.S("Освободите место: «Диагностика → Диски → Очистка диска» или «Занято на диске».", "Free space in Diagnostics → Disk cleanup or Disk usage.");
            }
            catch (Exception ex) { ErrorLog.Write("game disk row", ex); rd.Sev = 3; rd.State = Lang.S("нет данных", "no data"); }
            rows.Add(rd);

            // процессор
            var rc = new GameRow { Key = "06|cpu", Name = Lang.S("Процессор", "CPU") };
            double nominal = 0;
            try { Hardware hw = Hardware.Current; if (hw != null && hw.CpuMaxMHz > 0) nominal = hw.CpuMaxMHz; } catch { }
            if (s == null) { rc.Sev = 3; rc.State = Lang.S("нет данных", "no data"); }
            else
            {
                double avgMhz = 0;
                if (s.CoreMHz != null && s.CoreMHz.Length > 0) { foreach (double x in s.CoreMHz) avgMhz += x; avgMhz /= s.CoreMHz.Length; }
                else if (nominal > 0) avgMhz = nominal * s.CpuPerf / 100.0;
                rc.State = (avgMhz / 1000.0).ToString("0.00", CultureInfo.CurrentCulture) + Lang.S(" ГГц сейчас", " GHz now");
                rc.Detail = (nominal > 0 ? Lang.S("Номинал ", "Nominal ") + (nominal / 1000.0).ToString("0.0", CultureInfo.CurrentCulture) + Lang.S(" ГГц", " GHz") + " · " : "")
                    + Lang.S("загрузка ЦП ", "CPU load ") + s.Cpu.ToString("0", CultureInfo.CurrentCulture) + "%.";
                bool low = nominal > 0 && s.Cpu >= 40 && avgMhz > 0 && avgMhz < nominal * 0.8;
                rc.Sev = low ? 2 : 0;
                rc.Hint = low ? Lang.S("Частота ниже номинала при нагрузке: возможен перегрев или энергосбережение; подробности — в «Отчёте после игры».", "Frequency is below nominal under load: possible overheating or power saving; see the post-game report.")
                    : Lang.S("В простое частота бывает ниже номинала — это нормально; просадки под нагрузкой покажет «Отчёт после игры».", "At idle the frequency is often below nominal — that is normal; the post-game report shows drops under load.");
            }
            rows.Add(rc);

            // питание от сети
            var ra = new GameRow { Key = "07|ac", Name = Lang.S("Питание", "Power source") };
            try
            {
                bool onAc = PowerPlan.OnAc();
                ra.State = onAc ? Lang.S("от сети", "plugged in") : Lang.S("от батареи", "on battery");
                ra.Detail = onAc ? Lang.S("Питание внешнее — ограничений по мощности нет.", "External power — no power limits.")
                    : Lang.S("Ноутбук работает от батареи: производительность может быть ограничена.", "The laptop is on battery: performance may be limited.");
                ra.Sev = onAc ? 0 : 1;
                if (!onAc) ra.Hint = Lang.S("Подключите зарядное устройство для игры.", "Connect the charger for gaming.");
            }
            catch (Exception ex) { ErrorLog.Write("game ac row", ex); ra.Sev = 3; ra.State = Lang.S("неизвестно", "unknown"); }
            rows.Add(ra);

            // фоновые программы
            var rb = new GameRow { Key = "08|bg", Name = Lang.S("Фоновые программы", "Background programs") };
            ProcessInfo[] procs = _gmProcs;
            if (procs == null) { rb.Sev = 3; rb.State = Lang.S("собираю…", "sampling…"); rb.Detail = Lang.S("Подождите пару секунд.", "Wait a couple of seconds."); }
            else
            {
                string self = GameBoost.NormName(Process.GetCurrentProcess().ProcessName);
                var hogs = new List<ProcessInfo>();
                foreach (ProcessInfo p in procs)
                {
                    if (p == null || string.IsNullOrEmpty(p.Name)) continue;
                    string nm = GameBoost.NormName(p.Name);
                    if (nm == self || nm == fg) continue;
                    if (!ProcessPanel.CanClose(p.Name) || SecurityProcs.IsProtected(p.Name)) continue;
                    if (p.Cpu < 2.0 && p.RamMb < 300) continue;
                    hogs.Add(p);
                }
                hogs.Sort(delegate(ProcessInfo a, ProcessInfo b)
                {
                    int c = b.Cpu.CompareTo(a.Cpu);
                    return c != 0 ? c : b.RamMb.CompareTo(a.RamMb);
                });
                if (hogs.Count == 0)
                {
                    rb.Sev = 0; rb.State = Lang.S("не мешают", "none in the way");
                    rb.Detail = Lang.S("Заметных фоновых программ нет.", "No noticeable background programs.");
                }
                else
                {
                    rb.Sev = 1; rb.State = Lang.S("найдено: ", "found: ") + hogs.Count;
                    var parts = new List<string>();
                    for (int i = 0; i < hogs.Count && i < 3; i++)
                        parts.Add(hogs[i].Name + " — " + hogs[i].Cpu.ToString("0", CultureInfo.CurrentCulture) + Lang.S("% ЦП · ", "% CPU · ") + hogs[i].RamMb.ToString("0", CultureInfo.CurrentCulture) + Lang.S(" МБ", " MB"));
                    rb.Detail = string.Join("; ", parts.ToArray());
                    rb.Hint = Lang.S("Закройте ненужные программы перед игрой; опция профиля «Фон — ниже приоритет» снизит им приоритет на время игры.", "Close unneeded programs before gaming; the profile option “Lower background priority” lowers their priority during the game.");
                }
            }
            rows.Add(rb);

            // оверлеи и запись
            var ro = new GameRow { Key = "09|overlays", Name = Lang.S("Оверлеи и запись", "Overlays and recording") };
            List<string> ov = GameBoost.FindOverlays(procs);
            if (procs == null) { ro.Sev = 3; ro.State = Lang.S("собираю…", "sampling…"); }
            else if (ov.Count == 0)
            {
                ro.Sev = 0; ro.State = Lang.S("не обнаружены", "none found");
                ro.Detail = Lang.S("Похожих на оверлей или запись процессов не запущено.", "No processes resembling an overlay or recorder are running.");
            }
            else
            {
                ro.Sev = 1; ro.State = Lang.S("запущены: ", "running: ") + ov.Count;
                ro.Detail = string.Join(", ", ov.ToArray()) + ".";
                ro.Hint = Lang.S("Закройте оверлеи и запись, если не пишете игру; Game DVR выключается кнопкой «Game DVR».", "Close overlays and recording unless you capture the game; Game DVR can be turned off with the “Game DVR” button.");
            }
            rows.Add(ro);

            // Windows для игр
            var rdvr = new GameRow { Key = "10|dvr", Name = "Game DVR" };
            if (GameTweaks.DvrPolicyBlocked)
            {
                rdvr.Sev = 0; rdvr.State = Lang.S("запрещена политикой", "blocked by policy");
                rdvr.Detail = Lang.S("Game DVR отключена групповой политикой Windows.", "Game DVR is disabled by Windows group policy.");
            }
            else
            {
                bool on = GameTweaks.GameDvrEnabled;
                rdvr.Sev = on ? 1 : 0;
                rdvr.State = on ? Lang.S("включена", "on") : Lang.S("выключена", "off");
                rdvr.Detail = on ? Lang.S("Фоновая запись Xbox может забирать часть производительности в играх.", "Xbox background recording may take some performance in games.")
                    : Lang.S("Фоновая запись выключена — часть нагрузки снята.", "Background recording is off — less overhead.");
                rdvr.Hint = Lang.S("Кнопка «Game DVR» переключает; изменение можно вернуть в «Действия → Откат».", "The “Game DVR” button toggles it; revert in Actions → Undo.");
            }
            rows.Add(rdvr);

            var rmode = new GameRow { Key = "11|mode", Name = Lang.S("Игровой режим Windows", "Windows Game Mode") };
            bool modeOn = GameTweaks.GameModeEnabled;
            rmode.Sev = modeOn ? 0 : 1;
            rmode.State = modeOn ? Lang.S("включён", "on") : Lang.S("выключен", "off");
            rmode.Detail = Lang.S("Игровой режим оставляет ресурсы игре и притормаживает фоновые задачи.", "Game Mode gives resources to the game and throttles background work.");
            rmode.Hint = Lang.S("Кнопка «Игровой режим» переключает; изменение можно вернуть в «Откате».", "The “Game Mode” button toggles it; revert in Undo.");
            rows.Add(rmode);

            var rhags = new GameRow { Key = "12|hags", Name = "HAGS" };
            bool hagsOn = GameTweaks.HagsEnabled;
            rhags.Sev = hagsOn ? 0 : 3;
            rhags.State = hagsOn ? Lang.S("включено", "on") : Lang.S("выключено", "off");
            rhags.Detail = Lang.S("Аппаратное планирование GPU (HAGS). После переключения нужен перезапуск Windows; эффект зависит от игры и драйвера, поэтому включайте осознанно.",
                "Hardware-accelerated GPU scheduling (HAGS). A Windows restart is needed after switching; the effect depends on the game and driver, so enable it deliberately.");
            rhags.Hint = Lang.S("Кнопка «HAGS» переключает; изменение можно вернуть в «Откате».", "The “HAGS” button toggles it; revert in Undo.");
            rows.Add(rhags);

            return rows;
        }

        void GamesRefresh(bool force)
        {
            if (_gmTable == null || _win == null) return;
            List<GameRow> rows = GamesBuildRows();
            var sb = new StringBuilder();
            foreach (GameRow r in rows) sb.Append(r.Key).Append('|').Append(r.Sev).Append('|').Append(r.State).Append('|').Append(r.Detail).Append('\n');
            string sig = sb.ToString();
            if (force || sig != _gmSig)
            {
                _gmSig = sig;
                _gmTable.SetItems(rows);
                if (_gmTable.Selected == null && rows.Count > 0 && force) GamesDetails();
            }
            int warn = 0, bad = 0;
            foreach (GameRow r in rows) { if (r.Sev == 1) warn++; else if (r.Sev == 2) bad++; }
            string st = Lang.S("Проверок: ", "Checks: ") + rows.Count;
            if (warn > 0) st += Lang.S(" · замечаний: ", " · warnings: ") + warn;
            if (bad > 0) st += Lang.S(" · проблем: ", " · problems: ") + bad;
            SetText(_gmStatus, st);
            SetText(_gmHint, Lang.S("«Подготовить к игре» включает профиль «Игра» и освобождает память; переключатели Windows обратимы (журнал «Откат»).",
                "“Prepare for game” applies the Game profile and frees memory; the Windows switches are reversible (Undo log)."));

            if (_gmDvrText != null)
                _gmDvrText.Text = GameTweaks.DvrPolicyBlocked ? Lang.S("Game DVR: политика", "Game DVR: policy") : Lang.S("Game DVR: ", "Game DVR: ") + (GameTweaks.GameDvrEnabled ? Lang.S("вкл", "on") : Lang.S("выкл", "off"));
            if (_gmModeText != null)
                _gmModeText.Text = Lang.S("Игровой режим: ", "Game Mode: ") + (GameTweaks.GameModeEnabled ? Lang.S("вкл", "on") : Lang.S("выкл", "off"));
            if (_gmHagsText != null)
                _gmHagsText.Text = "HAGS: " + (GameTweaks.HagsEnabled ? Lang.S("вкл", "on") : Lang.S("выкл", "off"));
            if (_gmReduceText != null)
                _gmReduceText.Text = Lang.S("Реже обновлять: ", "Slower updates: ") + (GameSettings.ReduceUpdates ? Lang.S("вкл", "on") : Lang.S("выкл", "off"));
            if (_gmLowerText != null)
                _gmLowerText.Text = Lang.S("Фон — ниже приоритет: ", "Lower background priority: ") + (GameSettings.LowerBackground ? Lang.S("вкл", "on") : Lang.S("выкл", "off"));
            if (_gmTweaksText != null)
                _gmTweaksText.Text = Lang.S("Game Mode/DVR: ", "Game Mode/DVR: ") + (GameSettings.ProfileTweaks ? Lang.S("вкл", "on") : Lang.S("выкл", "off"));
            if (_gmReportOptText != null)
                _gmReportOptText.Text = Lang.S("Отчёт после игры: ", "Post-game report: ") + (GameSettings.ReportEnabled ? Lang.S("вкл", "on") : Lang.S("выкл", "off"));
            if (_gmFsQuietText != null)
                _gmFsQuietText.Text = Lang.S("Тишина в полном экране: ", "Quiet in fullscreen: ") + (FullscreenAuto.QuietEnabled ? Lang.S("вкл", "on") : Lang.S("выкл", "off"));
            if (_gmFsGameText != null)
                _gmFsGameText.Text = Lang.S("Профиль «Игра» в полном экране: ", "Game profile in fullscreen: ") + (FullscreenAuto.GameEnabled ? Lang.S("вкл", "on") : Lang.S("выкл", "off"));
        }

        void GamesOpenDisplay()
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:display") { UseShellExecute = true }); }
            catch { try { Process.Start("control.exe", "desk.cpl"); } catch (Exception ex) { ErrorLog.Write("open display settings", ex); } }
        }

        void GamesPrepare()
        {
            if (_win == null) return;
            AutoProfileState st = AutoPilotStore.Profile;
            bool already = string.Equals(st.Active, "game", StringComparison.OrdinalIgnoreCase);
            string q = Lang.S("Подготовить ПК к игре?\n\n", "Prepare the PC for gaming?\n\n")
                + Lang.S("• Профиль «Игра»: план высокой производительности, тихие часы", "• Game profile: high performance power plan, quiet hours")
                + (already ? Lang.S(" (уже включён)", " (already on)") : "")
                + (GameSettings.ReduceUpdates ? Lang.S(", реже обновление виджета", ", slower widget updates") : "")
                + (GameSettings.ProfileTweaks ? Lang.S(", игровой режим Windows вкл / Game DVR выкл", ", Windows Game Mode on / Game DVR off") : "")
                + "\n" + Lang.S("• Освободить память простаивающих программ", "• Free memory of idle programs")
                + "\n\n" + Lang.S("Вернуть как было: «Автопилот → Профиль → Обычный (выйти)» (план и тихие часы) и «Откат».",
                    "To revert: “Autopilot → Profile → Default (exit)” (power plan and quiet hours) and “Undo”.");
            if (DarkDialog.Show(_win, q, Lang.S("Игры", "Games"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            if (!already)
            {
                try { _w.ApplyAutoProfile("game"); }
                catch (Exception ex) { ErrorLog.Write("game prepare profile", ex); }
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                string msg;
                try
                {
                    bool needed; long moved; int procs;
                    bool ok = Optimizer.TrimAndWait(_w != null ? _w.Metrics : null, 12000, out needed, out moved, out procs);
                    if (!ok) msg = Lang.S("Освобождение памяти не запустилось (уже идёт сброс)", "Memory trim did not start (a trim is already running)");
                    else if (!needed) msg = Lang.S("Памяти и так достаточно — сброс не понадобился", "Memory is fine — no trim was needed");
                    else msg = Lang.S("Освобождено памяти: ", "Memory freed: ") + DiskCleaner.Size(moved) + Lang.S(" (процессов: ", " (processes: ") + procs + ")";
                }
                catch (Exception ex)
                {
                    ErrorLog.Write("game prepare trim", ex);
                    msg = Lang.S("Не удалось освободить память: ", "Could not free memory: ") + ex.Message;
                }
                try
                {
                    if (_win != null)
                        _win.Dispatcher.BeginInvoke((Action)delegate
                        {
                            if (_w != null) _w.NotifyUser(msg);
                            GamesRefresh(true);
                        });
                }
                catch { }
            });
            GamesRefresh(true);
        }

        string GamesCaption { get { return Lang.S("Игры", "Games"); } }

        void GamesToggleDvr()
        {
            if (_win == null) return;
            if (GameTweaks.DvrPolicyBlocked)
            {
                DarkDialog.Show(_win, Lang.S("Game DVR отключена групповой политикой Windows — переключить её из виджета нельзя.", "Game DVR is disabled by Windows group policy — it cannot be changed from the widget."),
                    GamesCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            bool cur = GameTweaks.GameDvrEnabled;
            bool want = !cur;
            string q = want
                ? Lang.S("Включить Game DVR (фоновую запись Xbox)?", "Turn Game DVR (Xbox background recording) on?")
                : Lang.S("Выключить Game DVR (фоновую запись Xbox)?\n\nФоновая запись может забирать часть производительности в играх. Переключение можно вернуть в «Действия → Откат».",
                    "Turn Game DVR (Xbox background recording) off?\n\nBackground recording may take some performance in games. You can revert it in Actions → Undo.");
            if (DarkDialog.Show(_win, q, GamesCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            string err = GameTweaks.SetGameDvr(want, true);
            if (err.Length > 0) DarkDialog.Show(_win, Lang.S("Не удалось переключить Game DVR: ", "Could not change Game DVR: ") + err, GamesCaption, MessageBoxButton.OK, MessageBoxImage.Warning);
            GamesRefresh(true);
        }

        void GamesToggleMode()
        {
            if (_win == null) return;
            bool cur = GameTweaks.GameModeEnabled;
            bool want = !cur;
            string q = want
                ? Lang.S("Включить игровой режим Windows?\n\nОн оставляет ресурсы игре и притормаживает фоновые задачи. Переключение можно вернуть в «Откате».",
                    "Turn Windows Game Mode on?\n\nIt gives resources to the game and throttles background work. You can revert it in Undo.")
                : Lang.S("Выключить игровой режим Windows?\n\nПереключение можно вернуть в «Откате».", "Turn Windows Game Mode off?\n\nYou can revert it in Undo.");
            if (DarkDialog.Show(_win, q, GamesCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            string err = GameTweaks.SetGameMode(want, true);
            if (err.Length > 0) DarkDialog.Show(_win, Lang.S("Не удалось переключить игровой режим: ", "Could not change Game Mode: ") + err, GamesCaption, MessageBoxButton.OK, MessageBoxImage.Warning);
            GamesRefresh(true);
        }

        void GamesToggleHags()
        {
            if (_win == null || _gmHagsBusy) return;
            bool cur = GameTweaks.HagsEnabled;
            bool want = !cur;
            string q = want
                ? Lang.S("Включить аппаратное планирование GPU (HAGS)?\n\nНужен перезапуск Windows. Эффект зависит от игры и драйвера (иногда помогает, иногда нет). Изменение можно вернуть в «Откате».",
                    "Turn Hardware-accelerated GPU scheduling (HAGS) on?\n\nA Windows restart is needed. The effect depends on the game and driver (it helps sometimes and not others). You can revert it in Undo.")
                : Lang.S("Выключить аппаратное планирование GPU (HAGS)?\n\nНужен перезапуск Windows. Изменение можно вернуть в «Откате».", "Turn Hardware-accelerated GPU scheduling (HAGS) off?\n\nA Windows restart is needed. You can revert it in Undo.");
            if (DarkDialog.Show(_win, q, GamesCaption, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            _gmHagsBusy = true;
            SetText(_gmStatus, Lang.S("Переключаю HAGS…", "Changing HAGS…"));
            ThreadPool.QueueUserWorkItem(delegate
            {
                string err = GameTweaks.SetHags(want, true);
                try
                {
                    if (_win != null)
                        _win.Dispatcher.BeginInvoke((Action)delegate
                        {
                            _gmHagsBusy = false;
                            if (err.Length > 0) DarkDialog.Show(_win, Lang.S("Не удалось переключить HAGS: ", "Could not change HAGS: ") + err, GamesCaption, MessageBoxButton.OK, MessageBoxImage.Warning);
                            else DarkDialog.Show(_win, Lang.S("HAGS переключено. Перезапустите Windows, чтобы изменение вступило в силу.", "HAGS changed. Restart Windows for the change to take effect."), GamesCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                            GamesRefresh(true);
                        });
                }
                catch { }
            });
        }

        void GamesToggleOption(string key)
        {
            if (key == "reduce") GameSettings.SetReduceUpdates(!GameSettings.ReduceUpdates);
            else if (key == "lower")
            {
                bool on = !GameSettings.LowerBackground;
                GameSettings.SetLowerBackground(on);
                if (!on) GameBoost.RestoreBackground();
            }
            else if (key == "tweaks") GameSettings.SetProfileTweaks(!GameSettings.ProfileTweaks);
            else if (key == "report") GameSettings.SetReportEnabled(!GameSettings.ReportEnabled);
            GamesRefresh(true);
        }

        void GamesShowReport()
        {
            if (_win == null) return;
            string text = GameReportBuilder.LoadLast();
            if (string.IsNullOrEmpty(text))
            {
                DarkDialog.Show(_win, Lang.S("Отчёта пока нет. Поиграйте в игру в полноэкранном режиме не меньше двух минут — отчёт появится после выхода.",
                    "No report yet. Play a game in fullscreen for at least two minutes — the report will appear after you exit."),
                    GamesCaption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            ReportWindow.Show(_win, Lang.S("Отчёт после игры", "Post-game report"), text,
                Lang.S("SysWidget-игра-", "SysWidget-game-") + DateTime.Now.ToString("yyyy-MM-dd") + ".txt");
        }
    }
}
