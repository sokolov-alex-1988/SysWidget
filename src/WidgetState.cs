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
    /// <summary>Карточка виджета — часть: состояние state.json и раскладка карточки.</summary>
    public partial class Widget
    {
        // ------------------------------------------------ состояние (state.json)

        bool _stateTopmost = true;

        void LoadState()
        {
            try
            {
                if (!File.Exists(_stateFile)) return;
                string t = File.ReadAllText(_stateFile);

                Match l = Regex.Match(t, "\"Left\"\\s*:\\s*(-?\\d+(?:\\.\\d+)?)");
                Match tp = Regex.Match(t, "\"Top\"\\s*:\\s*(-?\\d+(?:\\.\\d+)?)");
                if (l.Success && tp.Success)
                {
                    double x, y;
                    if (double.TryParse(l.Groups[1].Value, NumberStyles.Float, Inv, out x) &&
                        double.TryParse(tp.Groups[1].Value, NumberStyles.Float, Inv, out y) &&
                        !double.IsNaN(x) && !double.IsNaN(y))
                    {
                        _stateX = x;
                        _stateY = y;
                        _hasState = true;
                    }
                }

                Match tm = Regex.Match(t, "\"Topmost\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
                if (tm.Success)
                {
                    _stateTopmost = tm.Groups[1].Value.Equals("true", StringComparison.OrdinalIgnoreCase);
                }

                // «Rows»:"ram,cpu,ssd,gpu" — какие строки показывать; нет поля — все
                Match rm = Regex.Match(t, "\"Rows\"\\s*:\\s*\"([^\"]*)\"");
                if (rm.Success)
                {
                    string v = "," + rm.Groups[1].Value.ToLowerInvariant() + ",";
                    string[] keys = { "ram", "cpu", "ssd", "gpu", "net", "periph" };
                    bool any = false;
                    for (int i = 0; i < keys.Length; i++)
                    {
                        _rowOn[i] = v.IndexOf("," + keys[i] + ",", StringComparison.Ordinal) >= 0;
                        if (_rowOn[i]) any = true;
                    }
                    // пустой список оставил бы карточку совсем без метрик
                    if (!any) for (int i = 0; i < keys.Length; i++) _rowOn[i] = true;
                }

                // «V»:2 — версия схемы state. У состояния без неё сети ещё не было:
                // включаем новую строку один раз, дальше решает пользователь.
                if (!Regex.IsMatch(t, "\"V\"\\s*:\\s*\\d+"))
                    _rowOn[(int)CardRow.Net] = true;

                // До версии 3 периферия была отдельным окном, и её видимость
                // хранилась полем «Periph». Переводим его в строку карточки.
                if (!Regex.IsMatch(t, "\"V\"\\s*:\\s*[3-9]\\b"))
                {
                    bool legacy = true;
                    Match pm = Regex.Match(t, "\"Periph\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
                    if (pm.Success)
                        legacy = pm.Groups[1].Value.Equals("true", StringComparison.OrdinalIgnoreCase);
                    _rowOn[(int)CardRow.Periph] = legacy;
                }

                // «Order»:"cpu,ram,ssd,gpu" — порядок строк; пропущенные дополняем
                Match om = Regex.Match(t, "\"Order\"\\s*:\\s*\"([^\"]*)\"");
                if (om.Success) ParseOrder(om.Groups[1].Value);

                // «Disks»:"0,1" — какие физические диски видны на карточке
                Match dm = Regex.Match(t, "\"Disks\"\\s*:\\s*\"([^\"]*)\"");
                if (dm.Success) _diskState = dm.Groups[1].Value.ToLowerInvariant();

                // «DisksAll»:"0,1" — какие диски существовали при прошлом запуске
                Match km = Regex.Match(t, "\"DisksAll\"\\s*:\\s*\"([^\"]*)\"");
                if (km.Success) _diskKnown = km.Groups[1].Value.ToLowerInvariant();

                // «TrayAnim»:false — значок в трее без анимации (слабые машины)
                Match an = Regex.Match(t, "\"TrayAnim\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
                if (an.Success)
                    _trayAnim = an.Groups[1].Value.Equals("true", StringComparison.OrdinalIgnoreCase);

                // «Scale»:1.1 — выбранный масштаб карточки
                Match sm = Regex.Match(t, "\"Scale\"\\s*:\\s*(-?\\d+(?:\\.\\d+)?)");
                if (sm.Success)
                {
                    double s;
                    if (double.TryParse(sm.Groups[1].Value, NumberStyles.Float, Inv, out s) &&
                        s >= MinUserScale - 0.001 && s <= MaxUserScale + 0.001)
                        _userScale = s;
                }
            }
            catch { }
        }

        /// <summary>
        /// Разобрать порядок строк: известные ключи — по порядку, повторные и
        /// неизвестные отбрасываем, недостающие дополняем обычным порядком.
        /// </summary>
        void ParseOrder(string list)
        {
            string[] keys = { "ram", "cpu", "ssd", "gpu", "net" };
            string[] parts = list.ToLowerInvariant().Split(',');
            bool[] used = new bool[keys.Length];
            int n = 0;
            for (int i = 0; i < parts.Length && n < keys.Length; i++)
            {
                int k = Array.IndexOf(keys, parts[i].Trim());
                if (k < 0 || used[k]) continue;
                used[k] = true;
                _order[n++] = k;
            }
            for (int k = 0; k < keys.Length && n < keys.Length; k++)
                if (!used[k]) _order[n++] = k;
        }

        public void SaveState()
        {
            Native.RECT r;
            if (!GetRect(out r)) return;
            try
            {
                AtomicFile.WriteAllText(_stateFile, string.Format(Inv,
                    "{{\"V\":3,\"Left\":{0},\"Top\":{1},\"Topmost\":{2},\"Rows\":\"{3}\"," +
                    "\"Order\":\"{4}\",\"Scale\":{5},\"Disks\":\"{6}\"," +
                    "\"DisksAll\":\"{7}\",\"Lang\":\"{8}\",\"TrayAnim\":{9},\"Theme\":\"{10}\"}}",
                    r.Left, r.Top, _win.Topmost ? "true" : "false", RowMask(),
                    OrderMask(),
                    _userScale.ToString("0.##", Inv), DiskMask(), DiskAllMask(),
                    Lang.En ? "en" : "ru", _trayAnim ? "true" : "false",
                    Prefs.TermPhosphor == 1 ? "amber" : Prefs.TermPhosphor == 2 ? "white" : "green"));
            }
            catch (Exception ex) { ErrorLog.Write("save state", ex); }
        }

        /// <summary>Список видимых строк для state.json, в порядке карточки.</summary>
        string RowMask()
        {
            string[] keys = { "ram", "cpu", "ssd", "gpu", "net", "periph" };
            string res = "";
            for (int i = 0; i < keys.Length; i++)
            {
                if (!_rowOn[i]) continue;
                if (res.Length > 0) res += ",";
                res += keys[i];
            }
            return res;
        }

        /// <summary>Порядок строк для state.json — все четыре ключа.</summary>
        string OrderMask()
        {
            string[] keys = { "ram", "cpu", "ssd", "gpu", "net" };
            string res = "";
            for (int k = 0; k < _order.Length; k++)
            {
                if (res.Length > 0) res += ",";
                res += keys[_order[k]];
            }
            return res;
        }

        /// <summary>Видимые физические диски для state.json — их номера.</summary>
        string DiskMask()
        {
            string res = "";
            for (int i = 0; i < _disks.Count && i < _diskOn.Length; i++)
            {
                if (!_diskOn[i]) continue;
                if (res.Length > 0) res += ",";
                res += _disks[i].Index.ToString(Inv);
            }
            return res;
        }

        /// <summary>Все найденные диски для state.json: по этому списку новый
        /// накопитель отличается от выключенного пользователем.</summary>
        string DiskAllMask()
        {
            string res = "";
            for (int i = 0; i < _disks.Count; i++)
            {
                if (res.Length > 0) res += ",";
                res += _disks[i].Index.ToString(Inv);
            }
            return res;
        }

        /// <summary>
        /// Переставить строки карточки под текущую раскладку: порядок, ориентация,
        /// отступы и масштаб. Скрытые строки остаются в дереве (Collapsed), чтобы
        /// настройка «показать строку» не теряла элемент.
        /// </summary>
        void ApplyLayout()
        {
            if (_root == null) return;

            // запоминаем панель, на которой стоит карточка: после пересчёта
            // размера (столбик стал выше/ниже) её центр может выйти за полосу
            // панели, и FitTaskbar решит, что она «вне панели»
            _pinBand = null;
            try
            {
                Native.RECT r0;
                if (GetRect(out r0)) _pinBand = GetTaskbarBand(r0);
            }
            catch { }

            Border[] groups = { _grpRam, _grpCpu, null, _grpGpu, _grpNet };
            _root.Orientation = Orientation.Horizontal;

            // сначала собираем ряды метрик в нужном порядке; каждая строка —
            // отдельная рамка, поэтому разделители между ними больше не нужны
            var rows = new List<FrameworkElement>();
            for (int k = 0; k < _order.Length; k++)
            {
                int r = _order[k];
                if (r == 2)
                {
                    // слот дисков — все группы подряд, по одной на накопитель
                    for (int d = 0; d < _diskGroups.Count; d++)
                        rows.Add(_diskGroups[d]);
                }
                else
                {
                    Border g = groups[r];
                    if (g != null) rows.Add(g);
                }
            }

            // периферия идёт после метрик: в порядке строк она не участвует —
            // устройств бывает разное число, и крутить их вместе с ОЗУ неудобно
            for (int d = 0; d < _periphGroups.Count; d++)
                rows.Add(_periphGroups[d]);

            _root.Children.Clear();
            for (int i = 0; i < rows.Count; i++)
                _root.Children.Add(rows[i]);
            _root.Children.Add(_btn);
            if (_btnDash != null) _root.Children.Add(_btnDash);
            if (_btnCfg != null) _root.Children.Add(_btnCfg);

            // значения в колонках: у сети строка длиннее («↓11.4 ↑0.0»), поэтому
            // её колонка шире остальных
            var vals = new List<TextBlock>();
            vals.Add(_valRam);
            vals.Add(_valCpu);
            vals.AddRange(_diskVals);
            vals.Add(_valGpu);
            vals.Add(_valNet);
            vals.AddRange(_periphVals);
            for (int i = 0; i < vals.Count; i++)
            {
                if (vals[i] == null) continue;
                bool wide = vals[i] == _valNet;
                vals[i].Width = wide ? NetValueWidth : ValueWidth;
                // Значения всегда прижаты вправо. Раньше проценты в строке стояли по
                // центру колонки, и зазор до правого края рамки гулял от 3 до 10 DIP
                // в зависимости от числа («5%» и «100%»), а у дисков и сети значение
                // было вправо, и рамки выглядели по-разному. Теперь правый край
                // везде на одном месте, как левый (там шкала), а колонка, как таблица.
                vals[i].TextAlignment = TextAlignment.Right;
            }

            ApplyRows();
            SetScale(_userScale);
            _naturalW = 0;
            _naturalH = 0;

            if (_win != null && _win.IsVisible)
            {
                FitTaskbar();
                Settle();
                // размер после смены раскладки WPF пересчитает следующим кадром —
                // посадку на панель повторяем, когда он уже известен
                _win.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)delegate
                {
                    if (!_win.IsVisible) return;
                    _naturalW = 0;
                    _naturalH = 0;
                    FitTaskbar();
                    Settle();
                    // отложенная посадка уже посчитана — «привязка» больше не нужна
                    _pinBand = null;
                });
            }
        }

        // ---------------------------------------------------------- раскладка

        public double UserScale { get { return _userScale; } }

        /// <summary>
        /// Живой дождь в значке трея. На слабых машинах его можно выключить:
        /// значок останется, но перестанет перерисовываться каждый кадр.
        /// </summary>
        public bool TrayAnim
        {
            get { return _trayAnim; }
            set
            {
                if (_trayAnim == value) return;
                _trayAnim = value;
                try { if (_host != null) _host.SetTrayAnimation(value); } catch { }
                SaveState();
            }
        }

        /// <summary>Сколько физических дисков нашлось (минимум один слот).</summary>
        public int DiskCount { get { return _disks.Count; } }

        /// <summary>Подпись диска для настроек: «SSD C:», «HDD D:».</summary>
        public string DiskName(int i)
        {
            if (i < 0 || i >= _disks.Count) return "";
            string text = DiskKindLabel(_disks[i]);
            DiskStat st = FindDisk(_lastStats, _disks[i].Index);
            string letter = st == null ? "" : FirstLetter(st.Letters);
            return letter.Length > 0 ? text + " " + letter : text;
        }

        public bool DiskOn(int i)
        {
            return i >= 0 && i < _diskOn.Length && _diskOn[i];
        }

        /// <summary>Показать/скрыть один диск. Последний скрыть нельзя.</summary>
        public bool SetDiskOn(int i, bool on)
        {
            if (i < 0 || i >= _diskOn.Length) return false;
            if (!on)
            {
                int left = 0;
                for (int k = 0; k < _diskOn.Length; k++) if (_diskOn[k]) left++;
                if (left <= 1) return false;
            }
            _diskOn[i] = on;
            ApplyRows();
            SaveState();
            return true;
        }

        /// <summary>Индекс строки, стоящей на месте i (0 — ОЗУ, 1 — ЦП, 2 — диски, 3 — ГП).</summary>
        public int OrderAt(int i)
        {
            return i >= 0 && i < _order.Length ? _order[i] : -1;
        }

        /// <summary>Масштаб карточки: чипы 0.9, 1.0, 1.1, 1.25 в настройках или потянуть за уголок карточки (шаг 0.01).</summary>
        public void SetUserScale(double s)
        {
            if (s < MinUserScale - 0.001 || s > MaxUserScale + 0.001) return;
            if (Math.Abs(s - _userScale) < 0.004) return;
            _userScale = s;
            ApplyLayout();
            SaveState();
        }

        /// <summary>Сдвинуть порядок строк: right — первая уходит в конец.</summary>
        public void ShiftOrder(bool right)
        {
            int[] next = new int[_order.Length];
            for (int i = 0; i < _order.Length; i++)
                next[i] = _order[(i + (right ? 1 : _order.Length - 1)) % _order.Length];
            Array.Copy(next, _order, _order.Length);
            ApplyLayout();
            SaveState();
        }

        /// <summary>
        /// Показать/скрыть строки карточки. Отступы пересчитываем сами: скрытая
        /// группа забирает с собой и свой левый/верхний отступ, иначе у края
        /// карточки оставалась бы лишняя дырка.
        /// </summary>
        void ApplyRows()
        {
            _grpRam.Visibility = _rowOn[0] ? Visibility.Visible : Visibility.Collapsed;
            _grpCpu.Visibility = _rowOn[1] ? Visibility.Visible : Visibility.Collapsed;
            _grpGpu.Visibility = _rowOn[3] ? Visibility.Visible : Visibility.Collapsed;
            _grpNet.Visibility = _rowOn[4] ? Visibility.Visible : Visibility.Collapsed;

            for (int i = 0; i < _diskGroups.Count; i++)
            {
                bool on = _rowOn[2] && i < _diskOn.Length && _diskOn[i];
                _diskGroups[i].Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            }

            for (int i = 0; i < _periphGroups.Count; i++)
            {
                _periphGroups[i].Visibility = _rowOn[(int)CardRow.Periph]
                    ? Visibility.Visible : Visibility.Collapsed;
            }

            bool first = true;
            for (int k = 0; k < _order.Length; k++)
            {
                int r = _order[k];
                if (r == 2)
                {
                    for (int i = 0; i < _diskGroups.Count; i++)
                    {
                        bool on = _rowOn[2] && i < _diskOn.Length && _diskOn[i];
                        if (on) SetRowMargin(_diskGroups[i], ref first);
                    }
                }
                else
                {
                    Border g = r == 0 ? _grpRam : r == 1 ? _grpCpu : r == 3 ? _grpGpu : _grpNet;
                    if (g != null && _rowOn[r]) SetRowMargin(g, ref first);
                }
            }

            if (_rowOn[(int)CardRow.Periph])
            {
                for (int i = 0; i < _periphGroups.Count; i++)
                    SetRowMargin(_periphGroups[i], ref first);
            }
            if (_btn != null)
            {
                _btn.Margin = new Thickness(first ? 0 : Theme.BtnGap, 0, 0, 0);
                _btn.BorderThickness = new Thickness(1);
            }
            if (_btnDash != null)
            {
                _btnDash.Margin = new Thickness(Theme.BtnGap, 0, 0, 0);
            }
            if (_btnCfg != null)
            {
                _btnCfg.Margin = new Thickness(Theme.BtnGap, 0, 0, 0);
            }
        }

        /// <summary>
        /// Отступы между самостоятельными рамками строк: Theme.RowGap DIP слева у всех, кроме первой.
        /// </summary>
        void SetRowMargin(Border g, ref bool first)
        {
            g.Margin = new Thickness(first ? 0 : Theme.RowGap, 0, 0, 0);
            first = false;
        }

        /// <summary>Какая строка карточки сейчас на экране.</summary>
        public bool CardRowVisible(CardRow row)
        {
            int i = (int)row;
            return i >= 0 && i < _rowOn.Length && _rowOn[i];
        }

        /// <summary>
        /// Включить/выключить строку карточки. Последнюю строку выключить нельзя:
        /// пустая карточка бесполезна. Возвращает true, если настройка применена.
        /// </summary>
        public bool SetCardRowVisible(CardRow row, bool on)
        {
            int i = (int)row;
            if (i < 0 || i >= _rowOn.Length) return false;

            bool[] next = (bool[])_rowOn.Clone();
            next[i] = on;

            bool any = false;
            for (int k = 0; k < next.Length; k++) if (next[k]) any = true;
            if (!any) return false;

            for (int k = 0; k < next.Length; k++) _rowOn[k] = next[k];

            ApplyRows();
            SaveState();
            FitTaskbar();
            Settle();
            return true;
        }

        /// <summary>Сохранить пороги оповещений (окно настроек меняет их напрямую).</summary>
        public void SaveAlerts()
        {
            _alerts.Save(_alertsFile);
        }
    }
}
