// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WpfPath = System.Windows.Shapes.Path;

namespace SysWidget
{
    /// <summary>Карточка виджета — часть: подсказки метрик, форматирование значений, язык и всплывающие подсказки.</summary>
    public partial class Widget
    {
        ToolTip _cardTip;
        TextBlock _cardTipText;
        StackPanel[] _groupHeads;      // шапка плашки по слоту: текст + график + строка «за N мин»
        TextBlock[] _groupTipTexts;

        static readonly double Gb = 1073741824.0;

        /// <summary>
        /// Подсказки делаем объектом, а не строкой в ToolTip. Стандартная подсказка
        /// открывается у курсора — то есть прямо в полосе панели задач, и панель
        /// (она тоже topmost) её закрывает. Показываем над карточкой, а окно
        /// подсказки делаем owned от карточки: owned-окно всегда выше владельца.
        /// Оформление — та же плашка, что у уведомления об очистке памяти.
        /// </summary>
        void BuildTips()
        {
            _cardTip = MakeTip(_card, PillAlign.Left);
            _cardTip.Content = MakePill(out _cardTipText);
            _cardTipText.Text = CardHint();
            _card.ToolTip = _cardTip;
            // Общая подсказка карточки показывается и над строками, у которых своей подсказки
            // больше нет (вся информация — в плашке по клику): над строками её гасим,
            // остаётся только лёгкая подсветка при наведении
            _card.ToolTipOpening += delegate(object s, ToolTipEventArgs e)
            {
                DependencyObject o = Mouse.DirectlyOver as DependencyObject;
                while (o != null && !ReferenceEquals(o, _card))
                {
                    var b = o as Border;
                    if (b != null && (ReferenceEquals(b, _grpRam) || ReferenceEquals(b, _grpCpu)
                        || ReferenceEquals(b, _grpGpu) || ReferenceEquals(b, _grpNet)
                        || _diskGroups.Contains(b) || _periphGroups.Contains(b)))
                    {
                        e.Handled = true;
                        return;
                    }
                    o = o is Visual || o is System.Windows.Media.Media3D.Visual3D
                        ? System.Windows.Media.VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o);
                }
            };

            // у каждой метрики своя подсказка: при наведении на группу видно
            // именно её, а не общую сводку по всей карточке
            BuildMetricTips();

            TextBlock btnText;
            ToolTip btnTip = MakeTip(_btn, PillAlign.Right);
            btnTip.Content = MakePill(out btnText);
            _btnTipText = btnText;
            btnText.Text = Lang.S("Освободить оперативную память", "Free up RAM");
            _btn.ToolTip = btnTip;

            TextBlock cfgText;
            ToolTip cfgTip = MakeTip(_btnCfg, PillAlign.Right);
            cfgTip.Content = MakePill(out cfgText);
            _cfgTipText = cfgText;
            cfgText.Text = Lang.S("Настройки", "Settings");
            _btnCfg.ToolTip = cfgTip;

            TextBlock dashText;
            ToolTip dashTip = MakeTip(_btnDash, PillAlign.Right);
            dashTip.Content = MakePill(out dashText);
            _dashTipText = dashText;
            dashText.Text = Lang.S("Окно мониторинга", "Monitor window");
            _btnDash.ToolTip = dashTip;
        }

        /// <summary>
        /// Подсказки метрик в порядке слотов: 0 — ОЗУ, 1 — ЦП, дальше по одному
        /// на диск, последний — ГП. Так индексы совпадают с _valBlocks.
        /// </summary>
        void BuildMetricTips()
        {
            int n = 4 + _diskGroups.Count;
            _groupHeads = new StackPanel[n];
            _groupTipTexts = new TextBlock[n];
            _groupSparks = new Sparkline[n];
            _groupSparkNotes = new TextBlock[n];

            MakeMetricTip(0, _grpRam, Theme.RamColor);
            MakeMetricTip(1, _grpCpu, Theme.CpuColor);
            for (int d = 0; d < _diskGroups.Count; d++)
                MakeMetricTip(2 + d, _diskGroups[d], Theme.SsdColor);
            MakeMetricTip(GpuSlot, _grpGpu, Theme.GpuColor);
            MakeMetricTip(NetSlot, _grpNet, Theme.NetColor);
        }

        // История замеров для мини-графиков в подсказках метрик
        readonly History _hist = new History();
        SysStats _histLast;
        Sparkline[] _groupSparks;
        TextBlock[] _groupSparkNotes;

        void MakeMetricTip(int slot, Border target, string color)
        {
            if (target == null) return;
            TextBlock text;
            Border pill = MakePill(out text);

            // Подсказка при наведении больше не показывается: тот же текст, график и строка
            // «за N мин: ср … · макс …» теперь шапка плашки по клику (ProcessPanel.SetHeader).
            // При наведении строка лишь слегка подсвечивается (HookGroup).
            pill.Child = null;
            var sp = new StackPanel();
            sp.Children.Add(text);

            var spark = new Sparkline(color);
            spark.Margin = new Thickness(0, 6, 0, 0);
            sp.Children.Add(spark);

            var note = new TextBlock();
            note.Foreground = Theme.B(Theme.TextMid);
            note.FontFamily = new FontFamily(Theme.FontUi);
            note.FontSize = Theme.SizeText - 1;
            note.Margin = new Thickness(0, 3, 0, 0);
            note.Visibility = Visibility.Collapsed;
            sp.Children.Add(note);

            text.Text = "…";
            _groupHeads[slot] = sp;
            _groupTipTexts[slot] = text;
            _groupSparks[slot] = spark;
            _groupSparkNotes[slot] = note;
        }

        /// <summary>Ключ ряда истории для слота подсказки.</summary>
        int SparkKey(int slot)
        {
            if (slot == 0) return History.Ram;
            if (slot == 1) return History.Cpu;
            if (slot == GpuSlot) return History.Gpu;
            if (slot == NetSlot) return History.Net;
            int d = slot - 2;
            if (d >= 0 && d < _disks.Count && _disks[d].Index >= 0)
                return History.DiskKey(_disks[d].Index);
            return History.DiskAll;
        }

        void RefreshSpark(int slot)
        {
            if (_groupSparks == null || slot < 0 || slot >= _groupSparks.Length) return;
            Sparkline spark = _groupSparks[slot];
            if (spark == null) return;

            int key = SparkKey(slot);
            bool net = key == History.Net;

            double[] recent = _hist.Series(key, Sparkline.Window);
            double max = net ? Math.Max(0.1, History.Max(recent) * 1.15) : 100.0;
            spark.Set(recent, max);

            TextBlock note = _groupSparkNotes[slot];
            if (note == null) return;
            double[] all = _hist.Series(key, History.Capacity);
            if (all.Length < 30) { note.Visibility = Visibility.Collapsed; return; }

            int mins = (int)Math.Ceiling(all.Length * (Math.Max(100, Prefs.UpdateMs) / 1000.0) / 60.0);
            double avg = History.Avg(all), peak = History.Max(all);
            string t = net
                ? string.Format(Inv, Lang.S("за {0} мин: ср {1:0.0} · макс {2:0.0} МБ/с",
                                            "last {0} min: avg {1:0.0} · max {2:0.0} MB/s"), mins, avg, peak)
                : string.Format(Inv, Lang.S("за {0} мин: ср {1:0}% · макс {2:0}%",
                                            "last {0} min: avg {1:0}% · max {2:0}%"), mins, avg, peak);
            if (note.Text != t) note.Text = t;
            note.Visibility = Visibility.Visible;
        }

        int GpuSlot { get { return 2 + _diskGroups.Count; } }
        int NetSlot { get { return 3 + _diskGroups.Count; } }

        // ------------------------------------------------ подсказки по метрикам

        void UpdateGroupTips(SysStats s)
        {
            SetTip(0, RamTip(s));
            SetTip(1, CpuTip(s));
            for (int d = 0; d < _diskGroups.Count; d++)
                SetTip(2 + d, DiskTip(s, d));
            SetTip(GpuSlot, GpuTip(s));
            SetTip(NetSlot, NetTip(s));

            // раз в секунду обновляем график открытой плашки (текст шапки обновлён выше);
            // ширина плашки меняется вместе с текстом — прижимаем её к левому краю карточки
            if (_procPopup != null && _procPopup.IsOpen && _procSlot >= 0)
            {
                RefreshSpark(_procSlot);
                FixPopupDeferred((Visual)_procPopup.Child, PillAlign.Left);
            }
        }

        void SetTip(int i, string text)
        {
            if (_groupTipTexts == null || i < 0 || i >= _groupTipTexts.Length) return;
            TextBlock t = _groupTipTexts[i];
            if (t != null && t.Text != text) t.Text = text;
        }

        /// <summary>ОЗУ: занято/всего, кэш и подтверждённая память, подозрения на утечку, слоты. card=true — короткий вид для компактного блока.</summary>
        string RamTip(SysStats s, bool card = false)
        {
            string line = string.Format(Inv, Lang.S("Занято {0:0.0} из {1:0.0} ГБ",
                                                    "Used {0:0.0} of {1:0.0} GB"),
                                        s.RamUsedGB, s.RamTotalGB);
            if (s.CommitLimitGB > 0)
                line += "\n" + (card
                    ? string.Format(Inv, Lang.S("Кэш {0:0.0} ГБ · выделено {1:0.0} из {2:0.0} ГБ",
                                                "Cache {0:0.0} GB · committed {1:0.0} of {2:0.0} GB"),
                                    s.CacheGB, s.CommitUsedGB, s.CommitLimitGB)
                    : string.Format(Inv,
                        Lang.S("Кэш файлов {0:0.0} ГБ (освободится при нехватке)\nВыделено программам {1:0.0} из {2:0.0} ГБ (предел с файлом подкачки)",
                               "File cache {0:0.0} GB (freed when needed)\nAllocated to apps {1:0.0} of {2:0.0} GB (limit incl. page file)"),
                        s.CacheGB, s.CommitUsedGB, s.CommitLimitGB));

            Hardware h = Hardware.Current;
            if (h == null) return line;

            string spec = JoinParts(h.RamMaker, h.RamPart);
            if (h.RamSpeedMHz > 0)
            {
                string speed = h.RamType.Length > 0
                    ? h.RamType + "-" + h.RamSpeedMHz.ToString(Inv)
                    : h.RamSpeedMHz.ToString(Inv) + " " + Lang.S("МГц", "MHz");
                spec = JoinParts(spec, speed);
            }
            else if (h.RamType.Length > 0)
            {
                spec = JoinParts(spec, h.RamType);
            }
            return spec.Length > 0 ? line + "\n" + spec : line;
        }

        /// <summary>ЦП: загрузка, текущая частота, модель и ядра. card=true — для карточки окна мониторинга, где загрузка уже показана сверху.</summary>
        string CpuTip(SysStats s, bool card = false)
        {
            Hardware h = Hardware.Current;
            string ghz = "";
            if (h != null && h.CpuMaxMHz > 0 && s.CpuPerf > 1)
                ghz = string.Format(Inv, Lang.S("{0:0.00} ГГц", "{0:0.00} GHz"), h.CpuMaxMHz * s.CpuPerf / 100000.0);
            string line;
            bool powerDone = false;
            if (card)
            {
                // компактный блок: частота и потребление одной строкой
                if (s.CpuPowerW >= 0)
                {
                    line = (ghz.Length > 0 ? Lang.S("Частота ", "Clock ") + ghz + " · " : "")
                         + string.Format(Inv, Lang.S("{0:0.0} Вт", "{0:0.0} W"), s.CpuPowerW);
                    powerDone = true;
                }
                else line = ghz.Length > 0 ? Lang.S("Частота ", "Clock ") + ghz : "";
            }
            else
                line = string.Format(Inv, Lang.S("Загрузка {0:0}%", "Load {0:0}%"), s.Cpu) + (ghz.Length > 0 ? " · " + ghz : "");
            // загрузка по ядрам — столбиками под списком плашки, здесь не дублируем
            if (s.CpuPowerW >= 0 && !powerDone)
                line += (line.Length > 0 ? "\n" : "") + string.Format(Inv, Lang.S("Потребление {0:0.0} Вт", "Power {0:0.0} W"), s.CpuPowerW);
            if (s.Cpu >= 60 && s.CpuPerf > 1 && s.CpuPerf < 60)
                line += (line.Length > 0 ? "\n" : "") + Lang.S("⚠ частота ниже номинала при нагрузке (перегрев или энергосбережение?)",
                                      "⚠ clock below base under load (overheating or power saver?)");
            if (h == null || h.CpuName.Length == 0) return line;

            string spec = h.CpuName;
            if (h.CpuCores > 0 && h.CpuThreads > 0)
                spec += string.Format(Inv, Lang.S(" · ядра: {0} · потоки: {1}",
                                                  " · cores: {0} · threads: {1}"),
                                      h.CpuCores, h.CpuThreads);
            if (h.CpuMaxMHz > 0)
                spec += string.Format(Inv, Lang.S(" · база {0:0.00} ГГц", " · base {0:0.00} GHz"),
                                      h.CpuMaxMHz / 1000.0);
            return line.Length > 0 ? line + "\n" + spec : spec;
        }

        /// <summary>
        /// Диск: занятость, текущее чтение/запись, тома с местом и модель.
        /// У каждого физического диска своя подсказка и свои счётчики.
        /// </summary>
        string DiskTip(SysStats s, int di, bool card = false)
        {
            DiskInfo d = _disks[di];
            DiskStat st = FindDisk(s, d.Index);
            string kind = DiskKindLabel(d);

            // железо ещё не прочитано: показываем общую сводку, как раньше
            if (d.Index < 0)
            {
                string line0 = card
                    ? string.Format(Inv, Lang.S("чтение {0:0.0} · запись {1:0.0} МБ/с",
                                                "read {0:0.0} · write {1:0.0} MB/s"),
                                    s.DiskReadMBs, s.DiskWriteMBs)
                    : string.Format(Inv,
                        Lang.S("{0} · активность {1:0}% · чтение {2:0.0} · запись {3:0.0} МБ/с",
                               "{0} · activity {1:0}% · read {2:0.0} · write {3:0.0} MB/s"),
                        kind, s.DiskPct, s.DiskReadMBs, s.DiskWriteMBs);
                Hardware h0 = Hardware.Current;
                string vol0 = "";
                if (h0 != null && h0.VolumeSize > 0)
                    vol0 = string.Format(Inv, Lang.S("том {0} · {1:0} ГБ · свободно {2:0} ГБ",
                                                     "volume {0} · {1:0} GB · {2:0} GB free"),
                                         h0.SystemDrive, h0.VolumeSize / Gb, h0.VolumeFree / Gb);
                string spec0 = JoinParts(h0 == null ? "" : h0.DiskModel, vol0);
                return spec0.Length > 0 ? (line0.Length > 0 ? line0 + "\n" + spec0 : spec0) : line0;
            }

            // в карточке окна мониторинга активность уже показана сверху и в «ср/макс» —
            // оставляем только чтение/запись
            string line = st == null
                ? (card ? "" : kind)
                : card
                    ? string.Format(Inv, Lang.S("чтение {0:0.0} · запись {1:0.0} МБ/с",
                                                "read {0:0.0} · write {1:0.0} MB/s"),
                                    st.ReadMBs, st.WriteMBs)
                    : string.Format(Inv, Lang.S("{0} · активность {1:0}% · чтение {2:0.0} · запись {3:0.0} МБ/с",
                                                "{0} · activity {1:0}% · read {2:0.0} · write {3:0.0} MB/s"),
                                    kind, st.Pct, st.ReadMBs, st.WriteMBs);

            string spec = JoinParts(d.Model, VolumeText(st));
            return spec.Length > 0 ? (line.Length > 0 ? line + "\n" + spec : spec) : line;
        }

        /// <summary>Тома диска: буквы, общий объём и свободное место.</summary>
        static string VolumeText(DiskStat st)
        {
            if (st == null || st.Letters.Length == 0) return "";

            long total = 0, free = 0;
            string letters = "";
            string[] parts = st.Letters.Split(' ');
            for (int i = 0; i < parts.Length; i++)
            {
                string letter = parts[i].Trim();
                if (letter.Length == 0) continue;
                try
                {
                    var di = new DriveInfo(letter);
                    if (!di.IsReady || di.TotalSize <= 0) continue;
                    total += di.TotalSize;
                    free += di.TotalFreeSpace;
                    letters = JoinParts(letters, letter);
                }
                catch { }
            }
            if (total <= 0) return "";
            return string.Format(Inv, Lang.S("том {0} · {1:0} ГБ · свободно {2:0} ГБ",
                                            "volume {0} · {1:0} GB · {2:0} GB free"),
                                 letters, total / Gb, free / Gb);
        }

        /// <summary>ГП: загрузка, видеопамять с остатком и модель адаптера.</summary>
        string GpuTip(SysStats s, bool card = false)
        {
            Hardware h = Hardware.Current;
            string gpuName = h == null ? "" : h.GpuName;
            if (h != null && h.GpuMaker.Length > 0 &&
                gpuName.IndexOf(h.GpuMaker, StringComparison.OrdinalIgnoreCase) < 0)
                gpuName = (h.GpuMaker + " " + gpuName).Trim();
            if (!s.HasGpu)
            {
                // счётчиков Windows нет, но вендорский датчик/WDDM могли что-то отдать — показываем хотя бы это
                string only = GpuTelemetry(s);
                if (only.Length == 0) return Lang.S("Счётчики Windows недоступны", "Windows counters unavailable");
                return gpuName.Length > 0 ? only + "\n" + gpuName : only;
            }

            double total = h == null ? 0 : h.GpuVramGB;
            // у дискретной карты важна выделенная память, у встроенной — общая
            double used = s.VramUsedGB >= 0.05 ? s.VramUsedGB : s.VramSharedGB;

            string mem;
            if (total > 0.05 && used <= total + 0.5)
            {
                double free = Math.Max(0, total - used);
                mem = string.Format(Inv, Lang.S("видеопамять {0:0.0} из {1:0.0} ГБ · свободно {2:0.0} ГБ",
                                                "VRAM {0:0.0} of {1:0.0} GB · {2:0.0} GB free"),
                                    used, total, free);
            }
            else
            {
                mem = string.Format(Inv, Lang.S("видеопамять занято {0:0.0} ГБ",
                                                "VRAM used {0:0.0} GB"), used);
            }
            // в карточке окна мониторинга загрузка уже показана сверху — оставляем видеопамять
            string line = card ? mem : string.Format(Inv, Lang.S("Загрузка {0:0}% · {1}", "Load {0:0}% · {1}"),
                                        s.Gpu, mem);
            // температура, частоты и кулер — если карта их отдаёт (NVML/ADL/WDDM)
            string tel = GpuTelemetry(s);
            if (tel.Length > 0) line += "\n" + tel;
            if (gpuName.Length == 0) return line;
            return line + "\n" + gpuName;
        }

        /// <summary>Строка «Температура 52 °C · ядро 1830 МГц · память 7001 МГц · кулер 30%» из того, что отдаёт карта; пусто — нет данных.</summary>
        static string GpuTelemetry(SysStats s)
        {
            var parts = new List<string>();
            if (s.GpuTempC > 0 && s.GpuTempC < 150)
                parts.Add(Lang.S("температура ", "temperature ") + string.Format(Inv, "{0:0} °C", s.GpuTempC));
            if (s.GpuCoreMHz > 0)
                parts.Add(Lang.S("ядро ", "core ") + string.Format(Inv, "{0:0} {1}", s.GpuCoreMHz, Lang.S("МГц", "MHz")));
            if (s.GpuMemMHz > 0)
                parts.Add(Lang.S("память ", "memory ") + string.Format(Inv, "{0:0} {1}", s.GpuMemMHz, Lang.S("МГц", "MHz")));
            if (s.GpuFanPct >= 0 && s.GpuFanPct <= 100)
                parts.Add(Lang.S("кулер ", "fan ") + string.Format(Inv, "{0:0}%", s.GpuFanPct));
            if (parts.Count == 0) return "";
            string first = parts[0];
            if (first.Length > 0) parts[0] = char.ToUpperInvariant(first[0]) + first.Substring(1);
            return string.Join(" · ", parts.ToArray());
        }

        static string JoinParts(string a, string b)
        {
            if (string.IsNullOrEmpty(a)) return b ?? "";
            if (string.IsNullOrEmpty(b)) return a;
            return a + " · " + b;
        }

        /// <summary>
        /// Сеть: суммарные скорости и разбивка по активным интерфейсам.
        /// </summary>
        string NetTip(SysStats s, bool card = false)
        {
            if (s == null) return "";

            string topLine = "";
            string topName; double topBps;
            if (NetTop.GetTop(out topName, out topBps))
                topLine = Lang.S("Активнее всего: ", "Top talker: ") + topName + " · " + ProcGrid.Rate(topBps);

            string line = string.Format(Inv, Lang.S("↓ {0:0.0} · ↑ {1:0.0} МБ/с",
                                                    "↓ {0:0.0} · ↑ {1:0.0} MB/s"),
                s.NetRxMBs, s.NetTxMBs);

            NetSnapshot n = _net == null ? null : _net.Current;

            // Фоновая служба ещё не ответила: оставляем прежний вид — только имя адаптера
            if (n == null || (n.Kind.Length == 0 && n.DayRx + n.DayTx <= 0))
            {
                string first = s.Nets.Count == 0 ? Lang.S("нет активности", "idle") : ShortName(s.Nets[0].Name);
                string res = card ? first : line + "\n" + first;
                if (topLine.Length > 0) res += "\n" + topLine;
                return res;
            }

            var sb = new System.Text.StringBuilder(card ? "" : line);
            // к чему подключены
            string conn = "";
            if (n.Kind.Length == 0)
            {
                sb.Append(card && sb.Length > 0 ? "\n" : "").Append(Lang.S("нет подключения", "not connected"));
            }
            else
            {
                conn = n.Kind;
                if (n.Ssid.Length > 0) conn += " «" + ShortName(n.Ssid) + "»";
                else if (n.Name.Length > 0 && n.Kind != "Wi-Fi") conn += " · " + ShortName(n.Name);
                if (n.SpeedBps > 0) conn += " · " + FormatLink(n.SpeedBps);
                if (card)
                {
                    // в компактном блоке пинг в той же строке, что и подключение
                    if (n.PingMs >= 0)
                        conn += string.Format(Inv, Lang.S(" · пинг {0:0} мс · потери {1}%", " · ping {0:0} ms · loss {1}%"),
                            n.PingMs, Math.Max(0, n.Loss));
                    else if (n.Loss >= 0) conn += Lang.S(" · нет ответа на пинг", " · no ping reply");
                }
                sb.Append('\n').Append(conn);

                // задержка до шлюза или заданного узла (в обычной шапке — отдельной строкой)
                if (!card)
                {
                    if (n.PingMs >= 0)
                    {
                        sb.Append('\n').Append(string.Format(Inv,
                            Lang.S("Пинг {0:0} мс · потери {1}%", "Ping {0:0} ms · loss {1}%"),
                            n.PingMs, Math.Max(0, n.Loss)));
                    }
                    else if (n.Loss >= 0)
                    {
                        sb.Append('\n').Append(Lang.S("Нет ответа на пинг", "No ping reply"));
                    }
                }
            }

            // трафик за день и месяц
            if (card)
            {
                sb.Append('\n').Append(string.Format(Inv,
                    Lang.S("Сегодня ↓ {0} ↑ {1} · месяц ↓ {2} ↑ {3}",
                           "Today ↓ {0} ↑ {1} · month ↓ {2} ↑ {3}"),
                    FormatBytes(n.DayRx), FormatBytes(n.DayTx), FormatBytes(n.MonRx), FormatBytes(n.MonTx)));
            }
            else
            {
                sb.Append('\n').Append(string.Format(Inv,
                    Lang.S("Сегодня ↓ {0} ↑ {1}", "Today ↓ {0} ↑ {1}"),
                    FormatBytes(n.DayRx), FormatBytes(n.DayTx)));
                sb.Append('\n').Append(string.Format(Inv,
                    Lang.S("Этот месяц ↓ {0} ↑ {1}", "This month ↓ {0} ↑ {1}"),
                    FormatBytes(n.MonRx), FormatBytes(n.MonTx)));
            }
            // лимит трафика — полосой и строкой в плашке под списком, здесь не дублируем
            if (topLine.Length > 0) sb.Append('\n').Append(topLine);
            return sb.ToString().TrimStart('\n');
        }

        /// <summary>
        /// Предупреждение о лимите трафика за месяц: при 80% и при 100%, по одному разу в месяц
        /// (что уже показано — запоминает NetInfo в traffic.json, чтобы перезапуск не повторял).
        /// </summary>
        void CheckTrafficLimit()
        {
            if (Prefs.TrafficLimitGB <= 0 || _net == null) return;
            NetSnapshot n = _net.Current;
            double limit = Prefs.TrafficLimitGB * 1073741824.0;
            double pct = (n.MonRx + n.MonTx) / limit * 100.0;
            int level = pct >= 100 ? 100 : pct >= 80 ? 80 : 0;
            if (level == 0) return;

            string month = DateTime.Now.ToString("yyyy-MM", Inv);
            int shown = 0;
            string w = _net.Warned;
            if (w.StartsWith(month + ":", StringComparison.Ordinal))
                int.TryParse(w.Substring(month.Length + 1), out shown);
            if (level <= shown) return;

            _net.Warned = month + ":" + level;
            ShowAlert(string.Format(Inv,
                Lang.S("Трафик за месяц {0} из {1} ГБ ({2:0}%)", "Monthly traffic {0} of {1} GB ({2:0}%)"),
                FormatBytes(n.MonRx + n.MonTx), Prefs.TrafficLimitGB, pct));
        }

        string FormatBytes(double b)
        {
            double gb = b / 1073741824.0;
            if (gb >= 100) return gb.ToString("0", Inv) + Lang.S(" ГБ", " GB");
            if (gb >= 1) return gb.ToString("0.0", Inv) + Lang.S(" ГБ", " GB");
            return (b / 1048576.0).ToString("0", Inv) + Lang.S(" МБ", " MB");
        }

        string FormatLink(long bps)
        {
            if (bps >= 1000000000L) return (bps / 1e9).ToString("0.#", Inv) + Lang.S(" Гбит/с", " Gbit/s");
            return (bps / 1e6).ToString("0", Inv) + Lang.S(" Мбит/с", " Mbit/s");
        }

        static string ShortName(string s)
        {
            if (s == null) return "";
            s = s.Trim();
            return s.Length > 42 ? s.Substring(0, 41) + "…" : s;
        }

        /// <summary>
        /// Подписи карточки по текущему языку. Вызывается при сборке окна и при
        /// переключении языка в настройках; подсказка карточки пересоберётся на
        /// ближайшем тике Update.
        /// </summary>
        public void ApplyLanguage()
        {
            if (_win != null) _win.Title = Lang.S("Виджет системы", "System widget");
            if (_lblRam != null) _lblRam.Text = Lang.Ram;
            if (_lblCpu != null) _lblCpu.Text = Lang.Cpu;
            if (_lblGpu != null) _lblGpu.Text = Lang.Gpu;
            if (_lblNet != null) _lblNet.Text = Lang.Net;
            UpdateDiskLabels(_lastStats);
            if (_btnTipText != null)
                _btnTipText.Text = Lang.S("Освободить оперативную память", "Free up RAM");
            if (_cfgTipText != null)
                _cfgTipText.Text = Lang.S("Настройки", "Settings");
            if (_dashTipText != null)
                _dashTipText.Text = Lang.S("Окно мониторинга", "Monitor window");
            if (_cardTipText != null) _cardTipText.Text = CardHint();
        }

        /// <summary>Переключить язык интерфейса и запомнить выбор.</summary>
        public void SetLanguage(bool en)
        {
            Lang.Set(en);
            ApplyLanguage();
            SaveState();
            SaveLang();
        }

        /// <summary>
        /// Записать выбранный язык, даже если карточка сейчас скрыта (SaveState
        /// в этом случае не может снять прямоугольник окна и ничего не пишет).
        /// </summary>
        void SaveLang()
        {
            try
            {
                if (!File.Exists(_stateFile)) return;
                string t = File.ReadAllText(_stateFile);
                string lang = "\"Lang\":\"" + (Lang.En ? "en" : "ru") + "\"";
                if (Regex.IsMatch(t, "\"Lang\"\\s*:\\s*\"(ru|en)\""))
                    t = Regex.Replace(t, "\"Lang\"\\s*:\\s*\"(ru|en)\"", lang);
                else
                    t = t.TrimEnd().TrimEnd('}').TrimEnd() + "," + lang + "}";
                AtomicFile.WriteAllText(_stateFile, t);
            }
            catch (Exception ex) { ErrorLog.Write("save lang", ex); }
        }

        /// <summary>
        /// Голый ToolTip: своя команда рисует плашку, системную рамку (Aero2
        /// подкладывает под неё серую «тень») выкидываем шаблоном-заглушкой.
        /// </summary>
        ToolTip MakeTip(FrameworkElement target, PillAlign align)
        {
            var tip = new ToolTip();
            tip.PlacementTarget = target;
            tip.Placement = PlacementMode.Top;
            tip.VerticalOffset = -6;
            tip.HasDropShadow = false;

            var tpl = new ControlTemplate(typeof(ToolTip));
            tpl.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
            tip.Template = tpl;

            tip.Opened += delegate { FixPopupDeferred(tip, align); };
            return tip;
        }

        /// <summary>
        /// Плашки не должны отставать от карточки: при перетаскивании WPF
        /// пересчитывает положение всплывающего окна сам и ставит его по
        /// собственному выравниванию — возвращаем наше.
        /// </summary>
        void RepositionPills()
        {
            if (_toast != null && _toast.IsOpen) FixPopupDeferred((Visual)_toast.Child, PillAlign.Right);
            if (_alert != null && _alert.IsOpen) FixPopupDeferred((Visual)_alert.Child, PillAlign.Right);
        }

        /// <summary>
        /// Разместить плашку и повторить на следующем кадре. При первом показе
        /// окно всплывающего элемента ещё не имеет окончательной ширины —
        /// выравнивание по правому краю посчиталось бы по старому размеру и
        /// плашка уехала бы влево.
        /// </summary>
        void FixPopupDeferred(Visual popupVisual, PillAlign align)
        {
            FixPopup(popupVisual, align);

            var el = popupVisual as FrameworkElement;
            if (el == null) return;
            el.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
            {
                FixPopup(popupVisual, align);
            });
        }

        /// <summary>
        /// Всплывающее окно подсказки/сообщения: владелец — карточка, при включённом
        /// «поверх всех окон» поднимаем в topmost-слой. По горизонтали прижимаем к
        /// левому/правому краю карточки, по вертикали — зазор над карточкой считаем
        /// сами: WPF для разных целей (карточка/кнопка) ставит плашку по-разному, и
        /// подсказка кнопки наезжала на панель. Если сверху места нет — под карточку.
        /// </summary>
        void FixPopup(Visual popupVisual, PillAlign align)
        {
            try
            {
                var src = PresentationSource.FromVisual(popupVisual) as HwndSource;
                if (src == null) return;
                IntPtr popup = src.Handle;
                IntPtr card = Handle;
                if (popup == IntPtr.Zero || card == IntPtr.Zero) return;

                Native.SetOwner(popup, card);
                if (_win.Topmost) Native.RaiseTopmost(popup);

                Native.RECT pr, cr;
                if (!Native.GetWindowRect(popup, out pr)) return;
                if (!Native.GetWindowRect(card, out cr)) return;

                // зазор 6 DIP, как у стандартной подсказки WPF, — но одинаковый везде
                uint dpi = Native.GetDpiForWindow(card);
                if (dpi == 0) dpi = 96;
                int gap = (int)Math.Round(6.0 * dpi / 96.0);

                int x;
                if (align == PillAlign.Left) x = cr.Left;
                else if (align == PillAlign.Right) x = cr.Right - pr.Width;
                else x = (cr.Left + cr.Right - pr.Width) / 2;

                int y = cr.Top - pr.Height - gap;

                var bd = System.Windows.Forms.Screen.FromPoint(
                    new System.Drawing.Point((cr.Left + cr.Right) / 2, (cr.Top + cr.Bottom) / 2)).Bounds;
                if (y < bd.Top) y = cr.Bottom + gap;

                // плашка шире карточки (или карточка у края экрана) — не выпускаем за монитор
                if (x + pr.Width > bd.Right) x = bd.Right - pr.Width;
                if (x < bd.Left) x = bd.Left;

                if (x != pr.Left || y != pr.Top) Native.MoveTo(popup, x, y);
            }
            catch { }
        }

        static SolidColorBrush Brush(string hex)
        {
            return Theme.B(hex);
        }
    }
}
