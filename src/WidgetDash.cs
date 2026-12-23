// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace SysWidget
{
    /// <summary>Содержимое одной плитки окна мониторинга: всё, что нужно показать.</summary>
    public sealed class DashTileData
    {
        public string Title = "";
        public string Color = "#FFFFFF";
        public string Value = "";                       // крупное значение: «64%»
        public string Unit = "";                        // мелкая приписка к значению: «МБ/с»
        public string Detail = "";                      // текст подсказки метрики (несколько строк)
        public string Note = "";                        // «за 1 мин: ср 12% · макс 40%»
        public double[] Series = new double[0];         // ряд для графика (NaN — нет данных)
        public double[] Peaks;                          // пики по минутам (только для периодов в час и сутки)
        public double Max = 100;                        // верх шкалы графика
        public double[] Cores;                          // загрузка по ядрам (только у ЦП)
        public bool Net;                                // ряд в МБ/с, а не в процентах
        public double Pct = -1;                         // значение в процентах для цвета по порогам; -1 — не процент
        public int StepSec = 1;                         // сколько секунд между точками ряда
    }

    /// <summary>Данные диска для панели «Диски» окна мониторинга.</summary>
    public sealed class DashDiskData
    {
        public string Kind = "";       // «SSD», «HDD» или «Диск»
        public string Letters = "";    // «C:» или «C: D:»
        public string Maker = "";      // производитель: «Micron», «Samsung», «Seagate»…
        public string Model = "";
        public string Color = "#FFFFFF";
        public double Pct;             // активность, %
        public double ReadMBs, WriteMBs;
        public double TotalGB, FreeGB; // объём томов на диске и свободное место; 0 — нет данных
        public string Health = "";     // «исправен», «предупреждение»…; пусто — неизвестно
        public int TempC = -1;         // температура SMART, °C; −1 — нет данных (нужен режим администратора)
        public int WearPct = -1;       // износ SSD, %; −1 — нет данных
        public bool Warn;              // накопитель требует внимания (состояние, нагрев, износ)
    }

    /// <summary>
    /// Данные для окна мониторинга. Тексты и цвета берутся из тех же функций, что и
    /// подсказки карточки (RamTip, CpuTip …), чтобы в двух местах не расходились.
    /// </summary>
    public partial class Widget
    {
        Dashboard _dash;

        /// <summary>Запрос: открыть настройки на вкладке (4 — «Система») и сразу проверить обновление.</summary>
        public int RequestedSettingsTab = -1;
        public bool RequestedUpdateCheck;

        /// <summary>Открыть окно настроек (кнопка в окне мониторинга).</summary>
        public void OpenSettings()
        {
            Action h = SettingsRequested;
            if (h != null) h();
        }

        public void OpenSettingsAt(int tab, bool checkUpdate)
        {
            RequestedSettingsTab = tab;
            RequestedUpdateCheck = checkUpdate;
            Action h = SettingsRequested;
            if (h != null) h();
            else { RequestedSettingsTab = -1; RequestedUpdateCheck = false; }
        }

        /// <summary>Закрыть виджет после запуска установки обновления (освобождает exe для замены).</summary>
        public void CloseForUpdate()
        {
            try
            {
                if (_win == null) { try { System.Windows.Application.Current.Shutdown(); } catch { } return; }
                _win.Dispatcher.BeginInvoke((Action)delegate
                {
                    try { _win.Close(); } catch { }
                    try { System.Windows.Application.Current.Shutdown(); } catch { }
                });
            }
            catch { }
        }

        /// <summary>Открыть окно мониторинга или закрыть, если оно уже открыто.</summary>
        public void ToggleDashboard()
        {
            try
            {
                EnsureDashboard();
                if (_dash.IsOpen) _dash.Hide();
                else _dash.Show();
            }
            catch (Exception ex) { ErrorLog.Write("dashboard", ex); }
        }

        /// <summary>Создать окно мониторинга, если его ещё нет (для дымового прогона).</summary>
        public Dashboard EnsureDashboard()
        {
            if (_dash == null) _dash = new Dashboard(this);
            return _dash;
        }

        /// <summary>Показать или скрыть кнопку окна мониторинга на карточке (Prefs.ShowDashBtn).</summary>
        public void ApplyDashButton()
        {
            if (_btnDash == null) return;
            _btnDash.Visibility = Prefs.ShowDashBtn
                ? System.Windows.Visibility.Visible
                : System.Windows.Visibility.Collapsed;
        }

        void RefreshDashboard(SysStats s)
        {
            BlackBox.Feed(s);      // «Чёрный ящик» пишет каждую секунду, даже если окно мониторинга закрыли
            try { if (_dash != null && _dash.IsOpen) _dash.Refresh(s); }
            catch (Exception ex) { ErrorLog.Write("dashboard refresh", ex); }
        }

        /// <summary>
        /// Ctrl+Alt+B: снять отчёт «Чёрного ящика» за последнюю минуту по фоновому кольцу и открыть его в окне.
        /// </summary>
        void CaptureBlackBoxHotkey()
        {
            string sum = BlackBox.CaptureRecent();
            if (sum == null)
            {
                ShowNote(Lang.S("Чёрный ящик: данных пока мало — подождите пару секунд.", "Black box: not enough data yet — wait a couple of seconds."));
                return;
            }
            if (_dash == null) _dash = new Dashboard(this);
            _dash.Show();
            _dash.ShowBlackBoxReport();
        }

        /// <summary>Сколько плиток нужно сейчас: ОЗУ, ЦП, диски (по одной на накопитель), ГП, сеть.</summary>
        public int DashSlots { get { return 4 + DashDiskCount; } }

        /// <summary>Список физических дисков для окна мониторинга: все накопители, а не только системный.</summary>
        List<DiskInfo> DashDisks()
        {
            Hardware h = Hardware.Current;
            if (h != null && h.AllDisks != null && h.AllDisks.Count > 0) return h.AllDisks;
            return _disks;      // пока Hardware не прочитан — запасной «Диск», как на карточке
        }

        /// <summary>Сколько сейчас дисков в окне мониторинга.</summary>
        public int DashDiskCount { get { return Math.Max(1, DashDisks().Count); } }

        /// <summary>Слот сети в общем ряду метрик.</summary>
        public int DashNetSlot { get { return NetSlot; } }

        /// <summary>Сведения о сети для панели «Сеть» (подключение, пинг, трафик).</summary>
        public NetSnapshot DashNetInfo { get { return _net == null ? null : _net.Current; } }

        /// <summary>Форматирование байт и скорости канала для окна мониторинга.</summary>
        public string DashBytes(double b) { return FormatBytes(b); }
        public string DashLink(long bps) { return FormatLink(bps); }

        /// <summary>Данные диска по номеру плитки (0 — первый диск) для панели «Диски».</summary>
        public DashDiskData DashDisk(int d, SysStats s)
        {
            var r = new DashDiskData();
            List<DiskInfo> all = DashDisks();
            DiskInfo di = d >= 0 && d < all.Count ? all[d] : null;
            DiskStat st = di == null ? null : FindDisk(s, di.Index);
            r.Color = di != null && di.Kind == "HDD" ? Theme.HddColor : di != null && di.Kind == "SSD" ? Theme.SsdColor : Theme.TextMid;
            r.Kind = di == null ? Lang.Disk : DiskKindLabel(di);
            r.Maker = di == null ? "" : di.Maker;
            r.Model = di == null ? "" : di.Model;
            r.Pct = st != null ? st.Pct : (di != null && di.Index < 0 ? s.DiskPct : 0);
            r.ReadMBs = st != null ? st.ReadMBs : s.DiskReadMBs;
            r.WriteMBs = st != null ? st.WriteMBs : s.DiskWriteMBs;

            string letters = st == null ? "" : (st.Letters ?? "").Trim();
            long total = 0, free = 0;
            if (letters.Length > 0)
            {
                string[] parts = letters.Split(' ');
                for (int i = 0; i < parts.Length; i++)
                {
                    string letter = parts[i].Trim();
                    if (letter.Length == 0) continue;
                    try
                    {
                        var drv = new DriveInfo(letter);
                        if (!drv.IsReady || drv.TotalSize <= 0) continue;
                        total += drv.TotalSize;
                        free += drv.TotalFreeSpace;
                        r.Letters = JoinParts(r.Letters, letter);
                    }
                    catch { }
                }
            }
            if (total <= 0 && di != null && di.Index < 0)
            {
                Hardware h = Hardware.Current;
                if (h != null && h.VolumeSize > 0)
                {
                    total = h.VolumeSize;
                    free = h.VolumeFree;
                    r.Letters = h.SystemDrive ?? "";
                }
            }
            if (total > 0)
            {
                r.TotalGB = total / Gb;
                r.FreeGB = free / Gb;
            }

            // состояние накопителя (хранилище Windows) и SMART: температура и износ
            // приходят только при подключённом режиме администратора
            if (di != null && di.Index >= 0)
            {
                r.Health = DiskHealth.Get(di.Index);
                if (DiskHealth.NeedsAttention(di.Index)) r.Warn = true;
                DiskReliability rel = AdminHelper.GetDisk(di.Index);
                if (rel != null)
                {
                    r.TempC = rel.TempC;
                    r.WearPct = rel.WearPct;
                }
                if (r.TempC >= 70) r.Warn = true;
                if (r.WearPct >= 80) r.Warn = true;
            }
            return r;
        }

        /// <summary>Последний снимок замера (для первого показа окна).</summary>
        public SysStats LastStats { get { return _lastStats; } }

        /// <summary>Замерщик: «Разгону» нужен сброс памяти (TrimStart) и его итог.</summary>
        public Sampler Metrics { get { return _sampler; } }

        /// <summary>Попросить Sampler читать ядра/частоты/GPU по процессам на ближайшем замере.</summary>
        public void RequestDetails()
        {
            if (_sampler != null) _sampler.Details = true;
        }

        /// <summary>Периоды графика в окне мониторинга: 1 мин, 10 мин, 1 ч, 24 ч.</summary>
        public static readonly int[] DashPeriodSec = { 60, 600, 3600, 86400 };

        /// <summary>Плитка слота; slot — тот же номер, что у подсказок метрик. period — номер периода (DashPeriodSec).</summary>
        /// <summary>Ряд истории по ключу History за период окна (как у DashTile): для зеркальных точечных графиков.</summary>
        public double[] DashSeries(int key, int period)
        {
            int spanSec = DashPeriodSec[Math.Max(0, Math.Min(DashPeriodSec.Length - 1, period))];
            if (period >= 2)
            {
                double[] peaks;
                return _hist.LongSeries(key, spanSec / 60, out peaks);
            }
            int n = Math.Max(2, (int)Math.Round(spanSec * 1000.0 / Math.Max(100, Prefs.UpdateMs)));
            return _hist.Series(key, n);
        }

        /// <summary>Активность диска i панели «Диски» за последнюю минуту, % (мини-график).</summary>
        public double[] DashDiskSeries(int i)
        {
            List<DiskInfo> all = DashDisks();
            int key = i >= 0 && i < all.Count && all[i].Index >= 0 ? History.DiskKey(all[i].Index) : History.DiskAll;
            int n = Math.Max(2, (int)Math.Round(60000.0 / Math.Max(100, Prefs.UpdateMs)));
            return _hist.Series(key, n);
        }

        public DashTileData DashTile(int slot, SysStats s, int period)
        {
            var t = new DashTileData();

            int key = SparkKey(slot);
            bool net = key == History.Net;
            t.Net = net;

            double[] ser;
            int spanSec = DashPeriodSec[Math.Max(0, Math.Min(DashPeriodSec.Length - 1, period))];
            if (period >= 2)
            {
                // длинные периоды — по минутам: среднее и пик каждой минуты
                double[] peaks;
                ser = _hist.LongSeries(key, spanSec / 60, out peaks);
                t.Peaks = peaks;
                t.StepSec = 60;
            }
            else
            {
                int n = Math.Max(2, (int)Math.Round(spanSec * 1000.0 / Math.Max(100, Prefs.UpdateMs)));
                ser = _hist.Series(key, n);
            }
            t.Series = ser;
            double top = History.Max(t.Peaks != null ? t.Peaks : ser);
            t.Max = net ? Math.Max(0.1, top * 1.15) : 100.0;

            int valid = History.Valid(ser);
            if (valid >= 10 || (period >= 2 && valid >= 2))
            {
                double avg = History.Avg(ser), peak = top;
                int sec = valid * t.StepSec;
                // период, за который реально есть данные: «за 37 мин» вместо «за 24 ч», пока история короткая
                string span = sec >= 5400
                    ? string.Format(Inv, Lang.S("{0:0.#} ч", "{0:0.#} h"), sec / 3600.0)
                    : sec >= 90
                        ? string.Format(Inv, Lang.S("{0} мин", "{0} min"), (int)Math.Ceiling(sec / 60.0))
                        : string.Format(Inv, Lang.S("{0} с", "{0} s"), sec);
                t.Note = net
                    ? string.Format(Inv, Lang.S("за {0}: ср {1:0.0} · макс {2:0.0} МБ/с",
                                                "last {0}: avg {1:0.0} · max {2:0.0} MB/s"), span, avg, peak)
                    : string.Format(Inv, Lang.S("за {0}: ср {1:0}% · макс {2:0}%",
                                                "last {0}: avg {1:0}% · max {2:0}%"), span, avg, peak);
            }

            if (slot == 0)
            {
                t.Title = Lang.Ram;
                t.Color = Theme.RamColor;
                t.Value = string.Format(Inv, "{0:0}%", s.RamPct);
                t.Pct = s.RamPct;
                t.Detail = RamTip(s, true);
            }
            else if (slot == 1)
            {
                t.Title = Lang.Cpu;
                t.Color = Theme.CpuColor;
                t.Value = string.Format(Inv, "{0:0}%", s.Cpu);
                t.Pct = s.Cpu;
                t.Detail = CpuTip(s, true);
                t.Cores = s.CpuCores;
            }
            else if (slot == GpuSlot)
            {
                t.Title = Lang.Gpu;
                t.Color = Theme.GpuColor;
                t.Value = s.HasGpu ? string.Format(Inv, "{0:0}%", s.Gpu) : "—";
                t.Pct = s.HasGpu ? s.Gpu : -1;
                t.Detail = GpuTip(s, true);
            }
            else if (slot == NetSlot)
            {
                t.Title = Lang.Net;
                t.Color = Theme.NetColor;
                t.Value = string.Format(Inv, "↓{0:0.0}  ↑{1:0.0}", s.NetRxMBs, s.NetTxMBs);
                t.Unit = Lang.S("МБ/с", "MB/s");
                t.Detail = NetTip(s, true);
            }
            else
            {
                int d = slot - 2;
                DiskInfo di = d >= 0 && d < _disks.Count ? _disks[d] : null;
                DiskStat st = di == null ? null : FindDisk(s, di.Index);
                double pct = di != null && di.Index < 0 ? s.DiskPct : (st == null ? 0 : st.Pct);
                t.Title = DiskKindLabel(di);
                t.Color = DiskAccent(di);
                t.Value = string.Format(Inv, "{0:0}%", pct);
                t.Pct = pct;
                t.Detail = di == null ? "" : DiskTip(s, d, true);
            }
            return t;
        }

    }
}
