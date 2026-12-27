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
    /// <summary>Карточка виджета — часть: секундное обновление значений, шкал и порогов.</summary>
    public partial class Widget
    {
        // ---------------------------------------------------------- обновление

        /// <summary>Применяет значения к таймеру и заодно доводит z-order.</summary>
        public void Update()
        {
            // z-order раз в 100 мс доводит отдельный таймер в Program (KeepAboveTaskbar там же)
            KeepOutOfFullscreen();
            EnsureDisks();
            UpdateFade();

            // замер делает фоновый поток Sampler: UI только забирает готовый
            // снимок и не ждёт PDH, если тот задумался
            SysStats s = _sampler.Latest;
            if (s == null) return;
            _lastStats = s;

            // ядра/частоты/GPU по процессам нужны только открытому мониторингу и плашке;
            // Чёрный ящик Sampler проверяет сам
            _sampler.Details = (_dash != null && _dash.IsOpen) || (_procPopup != null && _procPopup.IsOpen);

            // каждый снимок — в историю один раз, даже если Update позвали чаще
            if (!_histLoaded) LoadHistory();
            if (!ReferenceEquals(s, _histLast)) { _histLast = s; _hist.Add(s); LoadArchive.Add(s); }
            if ((DateTime.UtcNow - _histSaved).TotalMinutes >= 5) SaveHistory();

            try { IncidentAnalyzer.Tick(s, _alerts); } catch (Exception ex) { ErrorLog.Write("incident", ex); }
            try { AutoPilotTick(s); } catch (Exception ex) { ErrorLog.Write("autopilot tick", ex); }
            try { EnergyReport.Tick(s, AutoEnergyTransition); } catch (Exception ex) { ErrorLog.Write("energy tick", ex); }
            try { AutoFullscreenTick(); } catch (Exception ex) { ErrorLog.Write("fullscreen", ex); }
            try { string gnote = GameSessionTracker.Tick(_fsActive); if (!string.IsNullOrEmpty(gnote)) ShowNote(gnote); } catch (Exception ex) { ErrorLog.Write("game session", ex); }
            _alerts.Update(s);
            try
            {
                foreach (string pm in PortWatch.Tick(DateTime.Now))
                {
                    AlertLog.Add(1, pm);
                    if (_alerts.Enabled && !_alerts.InQuiet()) ShowAlert(pm);
                }
            }
            catch (Exception ex) { ErrorLog.Write("port watch", ex); }
            try { SafeModeNotice(); } catch { }
            CheckTrafficLimit();

            // скрытая карточка ничего не рисует: значения и подсказки обновим при показе
            // (ShowWidget зовёт Update сразу), а трей, тревоги и история работают всегда
            if (_win != null && _win.IsVisible)
            {
                SetValue(_valCpu, s.Cpu);
                SetValue(_valRam, s.RamPct);
                for (int d = 0; d < _diskVals.Count && d < _disks.Count; d++)
                {
                    DiskStat st = FindDisk(s, _disks[d].Index);
                    if (_disks[d].Index < 0)
                        SetValue(_diskVals[d], s.DiskPct, s.Disks.Count > 0);
                    else
                        SetValue(_diskVals[d], st == null ? 0 : st.Pct, st != null);
                }
                SetValue(_valGpu, s.Gpu, s.HasGpu);
                SetNet(s);
                UpdateDiskLabels(s);
                // текст шапки нужен только открытой плашке: в простое строки не собираем
                if (_procPopup != null && _procPopup.IsOpen) UpdateGroupTips(s);
            }

            // значок в трее: статичный поток, краснеет, когда любая метрика от 90%
            _host.UpdateTrayIcon(s.Cpu, s.RamPct, s.DiskPct, s.HasGpu ? s.Gpu : -1);

            RefreshDashboard(s);

            // состояние кнопки очистки
            if (_sampler.TrimState == 2)
            {
                _sampler.TrimState = 0;
                StopGlyphShimmer();
                _btn.Background = _brBtnIdle;

                string msg = TrimMessage();
                // памяти всё ещё мало — сразу показываем список ОЗУ: там процесс можно закрыть (это единственный
                // способ реально освободить память, сброс страниц её лишь переносит в кэш)
                ulong tTotal = _sampler.TrimTotal, tAvail = _sampler.TrimAvail;
                bool tight = tTotal > 0 && tAvail * 100.0 / tTotal < 20;
                if (tight) msg += "\n" + Lang.S("Памяти мало — список ОЗУ открыт: закройте лишнее", "Memory is low — RAM list opened: close what you do not need");
                if (tight && _win.IsVisible && (_procPopup == null || !_procPopup.IsOpen)) ToggleProcPanel(ProcessPanel.Kind.Ram);

                if (_win.IsVisible)
                {
                    _alert.IsOpen = false;      // уведомление важнее тревоги
                    _alertUntil = null;
                    _toastText.Text = msg;
                    _toast.IsOpen = true;
                    _toastUntil = DateTime.Now.AddSeconds(msg.IndexOf('\n') >= 0 ? 6 : 4);
                }
                else
                {
                    // виджет свёрнут в трей — показываем уведомление от значка
                    _host.ShowBalloon(msg);
                }
            }

            if (_toastUntil.HasValue && DateTime.Now > _toastUntil.Value)
            {
                _toast.IsOpen = false;
                _toastUntil = null;
            }

            if (_alertUntil.HasValue && DateTime.Now > _alertUntil.Value)
            {
                _alert.IsOpen = false;
                _alertUntil = null;
            }
        }

        static string GbMb(double bytes) { return DiskCleaner.Size((long)bytes); }

        /// <summary>Итог сброса памяти для плашки/уведомления: что сделано и сколько памяти реально доступно.</summary>
        string TrimMessage()
        {
            ulong total = _sampler.TrimTotal, avail = _sampler.TrimAvail;
            double pct = total > 0 ? avail * 100.0 / total : 0;
            string availText = string.Format(Inv, Lang.S("Доступно {0} ({1:0}%)", "Available {0} ({1:0}%)"), GbMb(avail), pct);
            string msg;
            if (!_sampler.TrimNeeded)
                msg = string.Format(Inv, Lang.S("Памяти достаточно, сброс не нужен. {0}", "Memory is fine, no trim needed. {0}"), availText);
            else if (_sampler.TrimProcs == 0)
                msg = Lang.S("Простаивающих фоновых программ нет — сбрасывать нечего. ", "No idle background programs to trim. ") + availText;
            else
                msg = string.Format(Inv, Lang.S("Сброшено {0} у {1} фоновых программ. {2}", "Trimmed {0} from {1} background programs. {2}"),
                    GbMb(_sampler.TrimMoved), _sampler.TrimProcs, availText);
            if (_sampler.TrimTop != null)
                msg += "\n" + Lang.S("Больше всего держит ", "Biggest: ") + _sampler.TrimTop;
            return msg;
        }

        void SetValue(TextBlock t, double pct)
        {
            SetValue(t, pct, true);
        }

        /// <summary>available=false — Windows не отдала этот счётчик, показываем «—».</summary>
        /// <summary>
        /// Сеть: две скорости в одной строке. Проценты тут не нужны, поэтому
        /// анимация значений не используется — текст обновляется как есть.
        /// </summary>
        /// <summary>Заливка шкалы — сплошная полоса.</summary>
        static Brush BarFill(string hex)
        {
            return Theme.B(hex);
        }

        /// <summary>
        /// Цвет вертикальной шкалы по нагрузке (проценты или уровень логарифмической шкалы сети):
        /// зелёный — норма, жёлтый — от «Жёлтый от», красный — от «Красный от».
        /// Вместе с заполнением меняется и полупрозрачная подложка шкалы.
        /// </summary>
        void SetBarTone(Border bar, double level)
        {
            if (bar == null) return;
            Brush fill, track;
            if (level >= Prefs.CritAt) { fill = _brBarCrit; track = _brBarCritTrack; }
            else if (level >= Prefs.WarnAt) { fill = _brBarWarn; track = _brBarWarnTrack; }
            else { fill = _brBarGood; track = _brBarGoodTrack; }
            if (fill == null) return;
            if (!ReferenceEquals(bar.Background, fill)) bar.Background = fill;
            Border trk = bar.Parent as Border;
            if (trk != null && !ReferenceEquals(trk.Background, track)) trk.Background = track;
        }

        /// <summary>Высота заполнения шкалы: BarH (16 px) — 100 %, минимум 1 px при любой нагрузке.</summary>
        static void SetBar(Border bar, double pct)
        {
            if (bar == null) return;
            if (double.IsNaN(pct) || pct <= 0) { if (bar.Height != 0) bar.Height = 0; return; }
            double h = Math.Min(100.0, pct) / 100.0 * BarH;
            // целые пиксели: дробная высота размазывает край по полупрозрачным
            // пикселям и шкала выглядит мутной
            h = Math.Max(1.0, Math.Round(h));
            if (bar.Height != h) bar.Height = h;
        }

        void SetNet(SysStats s)
        {
            if (_valNet == null) return;
            if (s == null)
            {
                _netRx = _netTx = double.NaN;
                if (_valNet.Text != "—")
                {
                    _valNet.Text = "—";
                    _valNet.Foreground = _brDim;
                    SetBar(_barNet, 0);
                    SetBarTone(_barNet, 0);
                }
                return;
            }
            double rx = s.NetRxMBs, tx = s.NetTxMBs;
            // у сети нет «процентов»: шкала показывает активность по
            // логарифму скорости — 50 МБ/с заполняет её целиком
            double speed = rx + tx;
            double lvl = speed <= 0.01 ? 0 : Math.Min(100.0,
                Math.Log10(1 + speed) / Math.Log10(51.0) * 100.0);
            SetBarTone(_barNet, lvl);
            if (rx == _netRx && tx == _netTx) return;      // числа не изменились — не форматируем и не перерисовываем
            _netRx = rx; _netTx = tx;
            Brush fg = (rx >= 0.05 || tx >= 0.05) ? _brNetVal : _brDim;
            if (!ReferenceEquals(_valNet.Foreground, fg)) _valNet.Foreground = fg;
            string text = string.Format(Inv, "↓{0:0.0} ↑{1:0.0}", rx, tx);
            if (_valNet.Text != text) _valNet.Text = text;
            SetBar(_barNet, lvl);
        }

        void SetValue(TextBlock t, double pct, bool available)
        {
            int i = _valBlocks == null ? -1 : Array.IndexOf(_valBlocks, t);

            if (!available)
            {
                if (i >= 0)
                {
                    _animOn[i] = false;
                    _animShown[i] = -1;
                    if (_lastPct != null && i < _lastPct.Length) _lastPct[i] = int.MinValue;
                }
                if (i >= 0 && _barBlocks != null && i < _barBlocks.Length)
                {
                    SetBar(_barBlocks[i], 0);
                    SetBarTone(_barBlocks[i], 0);
                }
                SetThreshold(i, null);
                t.Text = "—";
                t.Foreground = _brDim;
                return;
            }
            if (double.IsNaN(pct)) return;

            double p = Math.Max(0.0, Math.Min(100.0, pct));
            Brush normal = (i >= 0 && _valBrushes != null && i < _valBrushes.Length)
                ? _valBrushes[i] : _brNormal;
            Brush fg = normal;
            Brush threshold = null;
            if (Prefs.ColorByLoad)
            {
                if (p >= Prefs.CritAt) fg = _brWarn;
                else if (p >= Prefs.WarnAt)
                    fg = _brAmber ?? (_brAmber = Theme.B(Theme.BattMidColor));
            }
            else if (p >= 90) fg = _brWarn;
            if (!ReferenceEquals(t.Foreground, fg)) t.Foreground = fg;
            if (ReferenceEquals(fg, _brWarn)) threshold = _brWarn;
            else if (_brAmber != null && ReferenceEquals(fg, _brAmber)) threshold = _brAmber;
            SetThreshold(i, threshold);

            if (i < 0)
            {
                t.Text = string.Format(Inv, "{0:0}%", p);
                return;
            }

            // мелкое колебание — сразу к цели, без кадров анимации
            if (_animShown[i] < 0 || Math.Abs(p - _animShown[i]) < AnimSnap)
            {
                _animShown[i] = p;
                _animOn[i] = false;
                RenderBlock(i, p);
                return;
            }

            _animTarget[i] = p;
            _animOn[i] = true;
            if (!_animTimer.IsEnabled) _animTimer.Start();
        }

        /// <summary>Красит рамку строки по порогу (янтарная/красная) или возвращает обычную; наведение важнее.</summary>
        void SetThreshold(int i, Brush b)
        {
            if (_groupThreshold == null || i < 0 || i >= _groupThreshold.Length) return;
            if (ReferenceEquals(_groupThreshold[i], b)) return;
            _groupThreshold[i] = b;
            Border g = _valGroups != null && i < _valGroups.Length ? _valGroups[i] : null;
            if (g == null || g.IsMouseOver) return;
            Brush nb = b ?? _brGroupStroke;
            if (!ReferenceEquals(g.BorderBrush, nb)) g.BorderBrush = nb;
        }

        /// <summary>
        /// Показать значение блока: число и высоту шкалы. Присваиваем только
        /// изменившееся — прозрачное WPF-окно перерисовывается целиком на любое
        /// изменение, поэтому одинаковые значения трогать незачем.
        /// </summary>
        void RenderBlock(int i, double shown)
        {
            if (_valBlocks == null || i < 0 || i >= _valBlocks.Length) return;

            int pct = (int)Math.Round(shown);
            if (_lastPct == null || i >= _lastPct.Length || _lastPct[i] != pct)
            {
                if (_lastPct != null && i < _lastPct.Length) _lastPct[i] = pct;
                _valBlocks[i].Text = string.Format(Inv, "{0:0}%", shown);
            }
            if (_barBlocks != null && i < _barBlocks.Length)
            {
                SetBar(_barBlocks[i], shown);
                SetBarTone(_barBlocks[i], shown);
            }
        }

        /// <summary>Доводит показанные числа к целям; останавливается, когда всё сошлось.</summary>
        void AnimTick()
        {
            bool moving = false;
            for (int i = 0; i < _animOn.Length; i++)
            {
                if (!_animOn[i]) continue;

                double diff = _animTarget[i] - _animShown[i];
                if (Math.Abs(diff) < 0.5)
                {
                    _animShown[i] = _animTarget[i];
                }
                else
                {
                    _animShown[i] += diff * 0.38;
                    moving = true;
                }
                RenderBlock(i, _animShown[i]);
            }
            if (!moving) _animTimer.Stop();
        }
    }
}
