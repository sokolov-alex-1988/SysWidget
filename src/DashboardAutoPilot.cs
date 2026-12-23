// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SysWidget
{
    /// <summary>
    /// Вкладка «Правила»: профили (Работа / Игра / Тишина / Экономия) и правила «условие → действие».
    /// Правило можно добавить, изменить, включить/выключить и удалить; движок работает в фоне (WidgetAuto).
    /// </summary>
    public sealed partial class Dashboard
    {
        const int TabAutoPilot = 12;

        FrameworkElement _apHost;
        TableHost _apTableHost;
        TableGrid _apTable;
        TextBlock _apStatus, _apHint, _apActiveText;
        StackPanel _apEditorHost;
        string _apEditId = "";
        int _apCond, _apAction;
        int _apCond2 = -1, _apJoin, _apDays, _apMaxDay;
        int _apPlanIdx, _apFreqIdx, _apProfileIdx;
        List<Guid> _apPlanIds = new List<Guid>();
        List<PowerScheme> _apPlans = new List<PowerScheme>();
        TextBox _apValBox, _apSecBox, _apArgBox, _apVal2Box, _apSec2Box, _apMaxBox;
        TextBlock _apValLabel, _apSecLabel, _apArgLabel, _apVal2Label, _apSec2Label;
        Action _apCondRefresh, _apActionRefresh, _apPlanRefresh, _apFreqRefresh, _apProfileRefresh, _apCond2Refresh, _apDaysRefresh, _apJoinRefresh;
        int _apShownVer = -1;
        bool _apColsSet;
        StackPanel _apSugHost;
        int _apSugVer = -1;

        // разделы вкладки: 0 — автоматизация, 1 — правила для программ, 2 — карантин
        int _apMode;
        readonly List<Border> _apModeChips = new List<Border>();
        readonly List<TextBlock> _apModeTexts = new List<TextBlock>();
        Grid _apAutoPanel, _apProgPanel, _apQuarPanel;
        TableHost _apProgHost;
        TableGrid _apProgTable;
        TextBlock _apProgStatus, _apProgHint;
        bool _apProgCols;
        int _apProgVer = -1;
        TableHost _apQuarHost;
        TableGrid _apQuarTable;
        TextBlock _apQuarStatus, _apQuarHint;
        bool _apQuarCols;
        int _apQuarVer = -1;

        static readonly string[] ApFreqValues = { "250", "500", "1000", "2000", "5000" };

        FrameworkElement BuildAutoPilotView()
        {
            _apShownVer = -1;
            _apColsSet = false;
            _apProgVer = -1;
            _apProgCols = false;
            _apQuarVer = -1;
            _apQuarCols = false;
            var host = new Grid();
            host.Visibility = Visibility.Collapsed;
            host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // разделы вкладки: автоматизация, правила для программ, карантин
            _apModeChips.Clear();
            _apModeTexts.Clear();
            var mbar = new WrapPanel();
            mbar.Margin = new Thickness(14, 8, 14, 2);
            string[] modeNames = { Lang.S("Автоматизация", "Automation"), Lang.S("Для программ", "Program rules"), Lang.S("Карантин", "Quarantine") };
            for (int i = 0; i < modeNames.Length; i++)
            {
                int mi = i;
                TextBlock mt;
                Border mc = Chip(modeNames[i], delegate { ApSetMode(mi); }, out mt);
                mc.Margin = new Thickness(0, 0, 6, 4);
                _apModeChips.Add(mc); _apModeTexts.Add(mt);
                mbar.Children.Add(mc);
            }
            Grid.SetRow(mbar, 0);
            host.Children.Add(mbar);

            var content = new Grid();
            Grid.SetRow(content, 1);
            host.Children.Add(content);

            // --- автоматизация (прежнее содержимое вкладки)
            _apAutoPanel = new Grid();
            _apAutoPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _apAutoPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _apAutoPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _apAutoPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.Children.Add(_apAutoPanel);
            Grid auto = _apAutoPanel;

            var top = new StackPanel();
            top.Margin = new Thickness(14, 4, 14, 2);

            // профили
            var prow = new WrapPanel();
            TextBlock pl = Small(10.5, cMid);
            pl.Text = Lang.S("Профиль:", "Profile:");
            pl.VerticalAlignment = VerticalAlignment.Center;
            pl.Margin = new Thickness(0, 0, 8, 4);
            prow.Children.Add(pl);
            foreach (string pid in AutoPilotStore.ProfileIds)
            {
                string id = pid;
                TextBlock t;
                Border b = PillBtn(AutoPilotStore.ProfileTitle(id), delegate { _w.ApplyAutoProfile(id); AutoPilotRefreshLive(); }, out t);
                t.ToolTip = Theme.Tip(AutoPilotStore.ProfileDesc(id));
                prow.Children.Add(b);
            }
            TextBlock offT;
            prow.Children.Add(PillBtn(Lang.S("Обычный (выйти)", "Default (exit)"), delegate { _w.ExitAutoProfile(); AutoPilotRefreshLive(); }, out offT));
            _apActiveText = Small(10.5, cAccent);
            _apActiveText.VerticalAlignment = VerticalAlignment.Center;
            _apActiveText.Margin = new Thickness(8, 0, 0, 4);
            prow.Children.Add(_apActiveText);
            top.Children.Add(prow);

            TextBlock pnote = Small(10, cMid);
            pnote.Text = Lang.S("Профиль меняет план питания, тихие часы и уведомления; выход из профиля возвращает всё как было. Игра — высокая производительность и тихие часы, Экономия — план экономии энергии.",
                "A profile changes the power plan, quiet hours and alerts; leaving it restores everything. Game — high performance and quiet hours, Economy — power saver.");
            pnote.TextWrapping = TextWrapping.Wrap;
            pnote.Margin = new Thickness(0, 0, 0, 6);
            top.Children.Add(pnote);

            // предложения правил из повторяющихся действий пользователя
            _apSugHost = new StackPanel();
            _apSugHost.Visibility = Visibility.Collapsed;
            _apSugHost.Margin = new Thickness(0, 0, 0, 6);
            top.Children.Add(_apSugHost);

            // кнопки правил
            var bar = new WrapPanel();
            TextBlock t1;
            bar.Children.Add(PillBtn(Lang.S("Добавить правило", "Add rule"), delegate { ApEditorOpen(null); }, out t1));
            bar.Children.Add(PillBtn(Lang.S("Изменить", "Edit"), delegate { ApEditSelected(); }, out t1));
            bar.Children.Add(PillBtn(Lang.S("Вкл/выкл", "Enable/disable"), delegate { ApToggleSelected(); }, out t1));
            bar.Children.Add(PillBtn(Lang.S("Удалить", "Delete"), delegate { ApDeleteSelected(); }, out t1));
            TextBlock rnote = Small(10, cMid);
            rnote.Text = Lang.S("Правила работают, пока запущен виджет; пример: «Запущен процесс game → план питания высокопроизводительный», «ЦП ≥ 90% дольше 60 с → снять отчёт «Чёрного ящика»»",
                "Rules work while the widget runs; example: “process game started → high performance power plan”, “CPU ≥ 90% for 60 s → capture a black box report”");
            rnote.VerticalAlignment = VerticalAlignment.Center;
            rnote.Margin = new Thickness(8, 0, 0, 4);
            bar.Children.Add(rnote);
            top.Children.Add(bar);
            Grid.SetRow(top, 0);
            auto.Children.Add(top);

            // редактор правила (скрыт, пока не нажали «Добавить» / «Изменить»)
            _apEditorHost = new StackPanel();
            _apEditorHost.Visibility = Visibility.Collapsed;
            _apEditorHost.Margin = new Thickness(14, 2, 14, 4);
            Grid.SetRow(_apEditorHost, 1);
            auto.Children.Add(_apEditorHost);

            _apTableHost = new TableHost();
            _apTable = _apTableHost.Table;
            _apTableHost.Margin = new Thickness(14, 2, 10, 0);
            _apTable.SelectionChanged += delegate { };
            _apTable.RowActivated += delegate(object o) { AutoRule r = o as AutoRule; if (r != null) ApEditorOpen(r); };
            Grid.SetRow(_apTableHost, 2);
            auto.Children.Add(_apTableHost);

            auto.Children.Add(MakeStatusRow(3, out _apStatus, out _apHint));

            // --- правила для программ (ProcRules)
            _apProgPanel = new Grid();
            _apProgPanel.Visibility = Visibility.Collapsed;
            _apProgPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _apProgPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _apProgPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.Children.Add(_apProgPanel);

            var pbar = new WrapPanel();
            pbar.Margin = new Thickness(14, 4, 14, 2);
            TextBlock pt;
            pbar.Children.Add(PillBtn(Lang.S("Правило…", "Rule…"), delegate
            {
                ProcRule sel = ApProgSelected();
                RuleEdit(sel != null ? sel.Name : "");
            }, out pt));
            pbar.Children.Add(PillBtn(Lang.S("Удалить правило", "Delete rule"), delegate { ApProgDelete(); }, out pt));
            TextBlock prnote = Small(10, cMid);
            prnote.Text = Lang.S("Правило держит приоритет программы и/или следит за нагрузкой (ЦП, ОЗУ) с действием при превышении. Создать его можно здесь или кнопкой «Правило» на вкладке «Процессы».",
                "A rule keeps a program's priority and/or watches its load (CPU, RAM) with an action when exceeded. Create one here or with the “Rule” button on the Processes tab.");
            prnote.VerticalAlignment = VerticalAlignment.Center;
            prnote.Margin = new Thickness(8, 0, 0, 4);
            pbar.Children.Add(prnote);
            Grid.SetRow(pbar, 0);
            _apProgPanel.Children.Add(pbar);

            _apProgHost = new TableHost();
            _apProgTable = _apProgHost.Table;
            _apProgHost.Margin = new Thickness(14, 2, 10, 0);
            _apProgTable.RowActivated += delegate(object o) { ProcRule pr = o as ProcRule; if (pr != null) RuleEdit(pr.Name); };
            Grid.SetRow(_apProgHost, 1);
            _apProgPanel.Children.Add(_apProgHost);

            _apProgPanel.Children.Add(MakeStatusRow(2, out _apProgStatus, out _apProgHint));

            // --- карантин
            _apQuarPanel = new Grid();
            _apQuarPanel.Visibility = Visibility.Collapsed;
            _apQuarPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _apQuarPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            _apQuarPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.Children.Add(_apQuarPanel);

            var qbar = new WrapPanel();
            qbar.Margin = new Thickness(14, 4, 14, 2);
            TextBlock qt;
            qbar.Children.Add(PillBtn(Lang.S("Убрать из карантина", "Remove from quarantine"), delegate { ApQuarRemove(); }, out qt));
            TextBlock qnote = Small(10, cMid);
            qnote.Text = Lang.S("Программа из списка завершается при каждом запуске (файл не удаляется). Добавить: «Процессы» → «В карантин» или строка «Изменений» → «В карантин».",
                "A program in this list is ended every time it starts (the file is not deleted). Add one via Processes → Quarantine or a Changes row → Quarantine.");
            qnote.VerticalAlignment = VerticalAlignment.Center;
            qnote.Margin = new Thickness(8, 0, 0, 4);
            qbar.Children.Add(qnote);
            Grid.SetRow(qbar, 0);
            _apQuarPanel.Children.Add(qbar);

            _apQuarHost = new TableHost();
            _apQuarTable = _apQuarHost.Table;
            _apQuarHost.Margin = new Thickness(14, 2, 10, 0);
            Grid.SetRow(_apQuarHost, 1);
            _apQuarPanel.Children.Add(_apQuarHost);

            _apQuarPanel.Children.Add(MakeStatusRow(2, out _apQuarStatus, out _apQuarHint));

            ApMarkModes();
            ApShowMode();
            return host;
        }

        // ------------------------------------------------------------ разделы вкладки

        void ApMarkModes()
        {
            for (int i = 0; i < _apModeChips.Count; i++) Mark(_apModeChips[i], _apModeTexts[i], _apMode == i);
        }

        void ApShowMode()
        {
            if (_apAutoPanel != null) _apAutoPanel.Visibility = _apMode == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_apProgPanel != null) _apProgPanel.Visibility = _apMode == 1 ? Visibility.Visible : Visibility.Collapsed;
            if (_apQuarPanel != null) _apQuarPanel.Visibility = _apMode == 2 ? Visibility.Visible : Visibility.Collapsed;
        }

        void ApSetMode(int mode)
        {
            if (mode < 0 || mode > 2) return;
            _apMode = mode;
            ApMarkModes();
            ApShowMode();
            if (_apMode == 0) AutoPilotRefresh(true);
            else if (_apMode == 1) ApProgRefresh(true);
            else ApQuarRefresh(true);
        }

        // ------------------------------------------------------------ список

        GridColumn[] ApColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Вкл", "On"), Width = 50, Min = 30, Right = true,
                    Text = delegate(object o) { return ((AutoRule)o).Enabled ? "✓" : "—"; },
                    Color = delegate(object o) { return ((AutoRule)o).Enabled ? Theme.BarGood : Theme.TextMid; },
                    Compare = delegate(object a, object b) { return ((AutoRule)a).Enabled.CompareTo(((AutoRule)b).Enabled); } },
                new GridColumn { Title = Lang.S("Правило", "Rule"), Width = 560, Min = 160, Flex = true,
                    Text = delegate(object o) { return ((AutoRule)o).Name; },
                    Color = delegate(object o) { return ((AutoRule)o).Enabled ? Theme.TextHi : Theme.TextMid; } },
                new GridColumn { Title = Lang.S("Сработало", "Fired"), Width = 90, Min = 50, Right = true,
                    Text = delegate(object o) { return ((AutoRule)o).Fired.ToString(CultureInfo.InvariantCulture); },
                    Compare = delegate(object a, object b) { return ((AutoRule)a).Fired.CompareTo(((AutoRule)b).Fired); } },
                new GridColumn { Title = Lang.S("Последний раз", "Last time"), Width = 150, Min = 60,
                    Text = delegate(object o) { AutoRule r = (AutoRule)o; return r.Last > DateTime.MinValue ? FmtTime(r.Last) : "—"; },
                    Compare = delegate(object a, object b) { return ((AutoRule)a).Last.CompareTo(((AutoRule)b).Last); } }
            };
        }

        void AutoPilotActivate(bool on)
        {
            if (!on) return;
            if (_win == null || !_win.IsVisible) return;
            ApMarkModes();
            ApShowMode();
            if (_apMode == 0) AutoPilotRefresh(true);
            else if (_apMode == 1) ApProgRefresh(true);
            else ApQuarRefresh(true);
        }

        void AutoPilotRefreshLive()
        {
            if (_apTable == null) return;
            // активный профиль и смена правил
            AutoProfileState st = AutoPilotStore.Profile;
            if (_apActiveText != null)
            {
                SetText(_apActiveText, string.IsNullOrEmpty(st.Active)
                    ? Lang.S("активен: обычный режим", "active: default mode")
                    : Lang.S("активен профиль «", "active profile: “") + AutoPilotStore.ProfileTitle(st.Active) + "»");
                _apActiveText.Foreground = Theme.B(string.IsNullOrEmpty(st.Active) ? Theme.TextMid : Theme.Accent);
            }
            if (_apShownVer != AutoPilotStore.Version) AutoPilotRefresh(false);
            ApSuggestRefresh(false);
            if (_apMode == 1) ApProgRefresh(false);
            else if (_apMode == 2) ApQuarRefresh(false);
        }

        // ------------------------------------------------------------ правила для программ и карантин

        GridColumn[] ApProgColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Программа", "Program"), Width = 220, Min = 80,
                    Text = delegate(object o) { return ((ProcRule)o).Name; },
                    Color = delegate(object o) { return Theme.TextHi; } },
                new GridColumn { Title = Lang.S("Приоритет", "Priority"), Width = 150, Min = 60,
                    Text = delegate(object o) { return ProcRule.PriorityName(((ProcRule)o).Priority); } },
                new GridColumn { Title = Lang.S("Лимит ЦП", "CPU limit"), Width = 130, Min = 60,
                    Text = delegate(object o) { ProcRule r = (ProcRule)o; return r.CpuLimit > 0 ? r.CpuLimit.ToString("0", CultureInfo.InvariantCulture) + "% / " + r.OverSec + Lang.S(" с", " s") : "—"; } },
                new GridColumn { Title = Lang.S("Лимит ОЗУ", "RAM limit"), Width = 110, Min = 60,
                    Text = delegate(object o) { ProcRule r = (ProcRule)o; return r.MemLimitMB > 0 ? r.MemLimitMB.ToString("0", CultureInfo.InvariantCulture) + Lang.S(" МБ", " MB") : "—"; } },
                new GridColumn { Title = Lang.S("Действие", "Action"), Width = 150, Min = 60,
                    Text = delegate(object o) { ProcRule r = (ProcRule)o; return r.CpuLimit > 0 || r.MemLimitMB > 0 ? ProcRule.ActionName(r.Action) : "—"; } },
                new GridColumn { Title = Lang.S("Сработало", "Fired"), Width = 90, Min = 50, Right = true,
                    Text = delegate(object o) { return ((ProcRule)o).Fired.ToString(CultureInfo.InvariantCulture); },
                    Compare = delegate(object a, object b) { return ((ProcRule)a).Fired.CompareTo(((ProcRule)b).Fired); } },
                new GridColumn { Title = Lang.S("Последний раз", "Last time"), Width = 150, Min = 60, Flex = true,
                    Text = delegate(object o) { return FmtTime(((ProcRule)o).Last); },
                    Compare = delegate(object a, object b) { return ((ProcRule)a).Last.CompareTo(((ProcRule)b).Last); } }
            };
        }

        void ApProgRefresh(bool force)
        {
            if (_apProgTable == null || _win == null) return;
            if (!force && _apProgVer == ProcRules.Version) return;
            _apProgVer = ProcRules.Version;
            if (!_apProgCols) { _apProgTable.SetColumns(ApProgColumns(), 0, true); _apProgCols = true; }
            List<ProcRule> list = ProcRules.All();
            var items = new List<object>();
            foreach (ProcRule pr in list) items.Add(pr);
            _apProgTable.KeyOf = delegate(object o) { return ((ProcRule)o).Name; };
            _apProgTable.SetItems(items);
            SetText(_apProgStatus, Lang.S("Правил: ", "Rules: ") + list.Count);
            SetText(_apProgHint, list.Count == 0
                ? Lang.S("Правил пока нет. Нажмите «Правило…» или выберите процесс на вкладке «Процессы» и нажмите «Правило»", "No rules yet. Press “Rule…” or select a process on the Processes tab and press “Rule”")
                : Lang.S("Двойной клик по правилу — изменить", "Double-click a rule to edit it"));
        }

        ProcRule ApProgSelected()
        {
            return _apProgTable == null ? null : _apProgTable.Selected as ProcRule;
        }

        void ApProgDelete()
        {
            ProcRule r = ApProgSelected();
            if (r == null) { ApMessage(Lang.S("Выберите правило в списке.", "Select a rule in the list.")); return; }
            if (DarkDialog.Show(_win, Lang.S("Удалить правило для «", "Delete the rule for “") + r.Name + Lang.S("»?", "”?"), Lang.S("SysWidget — правила", "SysWidget — rules"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            ProcRules.RemoveAndRemember(r.Name);
            ApProgRefresh(true);
        }

        GridColumn[] ApQuarColumns()
        {
            return new GridColumn[]
            {
                new GridColumn { Title = Lang.S("Программа", "Program"), Width = 260, Min = 80,
                    Text = delegate(object o) { return ((QuarantineRule)o).Name; },
                    Color = delegate(object o) { return Theme.TextHi; } },
                new GridColumn { Title = Lang.S("Добавлена", "Added"), Width = 140, Min = 60,
                    Text = delegate(object o) { return FmtTime(((QuarantineRule)o).Added); },
                    Compare = delegate(object a, object b) { return ((QuarantineRule)a).Added.CompareTo(((QuarantineRule)b).Added); } },
                new GridColumn { Title = Lang.S("Завершено", "Ended"), Width = 100, Min = 50, Right = true,
                    Text = delegate(object o) { return ((QuarantineRule)o).Count.ToString(CultureInfo.InvariantCulture); },
                    Compare = delegate(object a, object b) { return ((QuarantineRule)a).Count.CompareTo(((QuarantineRule)b).Count); } },
                new GridColumn { Title = Lang.S("Последний раз", "Last time"), Width = 160, Min = 60, Flex = true,
                    Text = delegate(object o) { return FmtTime(((QuarantineRule)o).Last); },
                    Compare = delegate(object a, object b) { return ((QuarantineRule)a).Last.CompareTo(((QuarantineRule)b).Last); } }
            };
        }

        void ApQuarRefresh(bool force)
        {
            if (_apQuarTable == null || _win == null) return;
            if (!force && _apQuarVer == Quarantine.Version) return;
            _apQuarVer = Quarantine.Version;
            if (!_apQuarCols) { _apQuarTable.SetColumns(ApQuarColumns(), 0, true); _apQuarCols = true; }
            List<QuarantineRule> list = Quarantine.Rules();
            var items = new List<object>();
            foreach (QuarantineRule q in list) items.Add(q);
            _apQuarTable.KeyOf = delegate(object o) { return ((QuarantineRule)o).Name; };
            _apQuarTable.SetItems(items);
            SetText(_apQuarStatus, Lang.S("Правил карантина: ", "Quarantine rules: ") + list.Count);
            SetText(_apQuarHint, list.Count == 0
                ? Lang.S("Карантин пуст. Чтобы добавить программу, откройте вкладку «Процессы», выберите процесс и нажмите «В карантин»", "The quarantine is empty. To add a program, open the Processes tab, select a process and press “Quarantine”")
                : Lang.S("Выберите правило и нажмите «Убрать из карантина»", "Select a rule and press “Remove from quarantine”"));
        }

        QuarantineRule ApQuarSelected()
        {
            return _apQuarTable == null ? null : _apQuarTable.Selected as QuarantineRule;
        }

        void ApQuarRemove()
        {
            QuarantineRule r = ApQuarSelected();
            if (r == null) { ApMessage(Lang.S("Выберите правило в списке.", "Select a rule in the list.")); return; }
            Quarantine.RemoveAndRemember(r.Name);
            ApQuarRefresh(true);
        }

        /// <summary>Карточки «Правила предлагают»: повторяющиеся ручные действия → готовое правило.</summary>
        void ApSuggestRefresh(bool force)
        {
            if (_apSugHost == null) return;
            int v = ActionLog.Version * 31 + AutoPilotStore.Version;
            if (!force && v == _apSugVer) return;
            _apSugVer = v;
            _apSugHost.Children.Clear();
            List<RuleSuggestion> list = null;
            try { list = AutoSuggest.Current(); } catch (Exception ex) { ErrorLog.Write("autosuggest", ex); }
            if (list == null || list.Count == 0) { _apSugHost.Visibility = Visibility.Collapsed; return; }
            TextBlock title = Small(10.5, cAccent);
            title.Text = Lang.S("Правила заметили повторяющиеся действия — можно создать правило:", "Rules noticed repeated actions — you can create a rule:");
            title.FontWeight = FontWeights.SemiBold;
            title.Margin = new Thickness(0, 0, 0, 4);
            _apSugHost.Children.Add(title);
            int max = 3;
            for (int i = 0; i < list.Count && i < max; i++)
            {
                RuleSuggestion s = list[i];
                var row = new WrapPanel();
                row.Margin = new Thickness(0, 0, 0, 4);
                TextBlock txt = Small(10.5, cHi);
                txt.Text = AutoSuggest.RuleText(s) + "  (" + AutoSuggest.CountText(s) + ")";
                txt.VerticalAlignment = VerticalAlignment.Center;
                txt.Margin = new Thickness(0, 0, 10, 0);
                row.Children.Add(txt);
                TextBlock t;
                row.Children.Add(PillBtn(Lang.S("Создать правило", "Create rule"), delegate { ApSuggestCreate(s); }, out t));
                row.Children.Add(PillBtn(Lang.S("Скрыть", "Hide"), delegate { AutoSuggest.Dismiss(s.Key); ApSuggestRefresh(true); }, out t));
                _apSugHost.Children.Add(row);
            }
            if (list.Count > max)
            {
                TextBlock more = Small(10, cMid);
                more.Text = Lang.S("…и ещё предложений: ", "…more suggestions: ") + (list.Count - max);
                _apSugHost.Children.Add(more);
            }
            _apSugHost.Visibility = Visibility.Visible;
        }

        void ApSuggestCreate(RuleSuggestion s)
        {
            if (s == null) return;
            AutoRule r = AutoSuggest.BuildRule(s);
            AutoPilotStore.SaveRule(r);
            AutoPilotRefresh(true);
            ApSuggestRefresh(true);
            ApMessage(Lang.S("Правило создано:\n\n", "Rule created:\n\n") + AutoPilotStore.Describe(r));
        }

        void AutoPilotRefresh(bool force)
        {
            if (_apTable == null || _win == null) return;
            if (!force && _apShownVer == AutoPilotStore.Version) { AutoPilotStatus(); return; }
            _apShownVer = AutoPilotStore.Version;
            if (!_apColsSet) { _apTable.SetColumns(ApColumns(), 0, true); _apColsSet = true; }
            List<AutoRule> rules = AutoPilotStore.Rules();
            var items = new List<object>();
            foreach (AutoRule r in rules) items.Add(r);
            _apTable.KeyOf = delegate(object o) { return ((AutoRule)o).Id; };
            _apTable.SetItems(items);
            AutoPilotStatus();
            ApSuggestRefresh(force);
        }

        void AutoPilotStatus()
        {
            if (_apStatus == null) return;
            int all = _apTable == null ? 0 : _apTable.AllCount;
            int on = 0;
            foreach (AutoRule r in AutoPilotStore.Rules()) if (r.Enabled) on++;
            SetText(_apStatus, Lang.S("Правил: ", "Rules: ") + all + Lang.S(" (включено ", " (enabled ") + on + ")");
            SetText(_apHint, Lang.S("Двойной клик по правилу — изменить; условия проверяются на каждом замере", "Double-click a rule to edit; conditions are checked on every sample"));
        }

        AutoRule ApSelected()
        {
            return _apTable == null ? null : _apTable.Selected as AutoRule;
        }

        void ApEditSelected()
        {
            AutoRule r = ApSelected();
            if (r == null) { ApMessage(Lang.S("Выберите правило в списке.", "Select a rule in the list.")); return; }
            ApEditorOpen(r);
        }

        void ApToggleSelected()
        {
            AutoRule r = ApSelected();
            if (r == null) { ApMessage(Lang.S("Выберите правило в списке.", "Select a rule in the list.")); return; }
            r.Enabled = !r.Enabled;
            AutoPilotStore.SaveRule(r);
            AutoPilotRefresh(true);
        }

        void ApDeleteSelected()
        {
            AutoRule r = ApSelected();
            if (r == null) { ApMessage(Lang.S("Выберите правило в списке.", "Select a rule in the list.")); return; }
            if (DarkDialog.Show(_win, Lang.S("Удалить правило?\n\n", "Delete the rule?\n\n") + r.Name, Lang.S("SysWidget — правила", "SysWidget — rules"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            AutoPilotStore.RemoveRule(r.Id);
            AutoPilotRefresh(true);
        }

        void ApMessage(string text)
        {
            DarkDialog.Show(_win, text, Lang.S("SysWidget — правила", "SysWidget — rules"), MessageBoxButton.OK, MessageBoxImage.Information);
        }

        // ------------------------------------------------------------ редактор

        TextBox ApBox(string text, double width)
        {
            var tb = new TextBox();
            tb.Width = width;
            tb.Text = text ?? "";
            tb.Padding = new Thickness(5, 2, 5, 2);
            tb.FontFamily = new FontFamily(Theme.FontUi);
            tb.FontSize = Theme.Fs(10.5);
            tb.Background = Theme.B(cCard);
            tb.Foreground = Theme.B(cHi);
            tb.CaretBrush = Theme.B(cHi);
            tb.BorderBrush = Theme.B(cEdge);
            tb.BorderThickness = new Thickness(1);
            tb.VerticalContentAlignment = VerticalAlignment.Center;
            return tb;
        }

        TextBlock ApLabel(string text)
        {
            TextBlock t = Small(10.5, cMid);
            t.Text = text;
            t.VerticalAlignment = VerticalAlignment.Center;
            t.Margin = new Thickness(0, 0, 5, 0);
            return t;
        }

        void ApEditorClose()
        {
            _apEditId = "";
            if (_apEditorHost != null) { _apEditorHost.Children.Clear(); _apEditorHost.Visibility = Visibility.Collapsed; }
        }

        void ApEditorOpen(AutoRule rule)
        {
            if (_apEditorHost == null) return;
            _apEditId = rule == null ? "" : rule.Id;
            _apEditorHost.Children.Clear();
            _apEditorHost.Visibility = Visibility.Visible;

            var box = new Border();
            box.Background = Theme.B(cCard);
            box.BorderBrush = Theme.B(Theme.StrokeStrong);
            box.BorderThickness = new Thickness(1);
            box.CornerRadius = new CornerRadius(3);
            box.Padding = new Thickness(10, 8, 10, 8);
            var sp = new StackPanel();

            string[] condNames = new string[AutoPilotStore.CondIds.Length];
            for (int i = 0; i < condNames.Length; i++) condNames[i] = AutoPilotStore.CondTitle(AutoPilotStore.CondIds[i]);
            string[] cond2Names = new string[AutoPilotStore.CondIds.Length + 1];
            cond2Names[0] = Lang.S("— нет —", "— none —");
            for (int i = 0; i < condNames.Length; i++) cond2Names[i + 1] = condNames[i];
            string[] actionNames = new string[AutoPilotStore.ActionIds.Length];
            for (int i = 0; i < actionNames.Length; i++) actionNames[i] = AutoPilotStore.ActionTitle(AutoPilotStore.ActionIds[i]);

            _apCond = 0; _apAction = 0; _apCond2 = -1; _apJoin = 0; _apDays = 0; _apMaxDay = 0;
            if (rule != null)
            {
                _apCond = Math.Max(0, Array.IndexOf(AutoPilotStore.CondIds, rule.Cond));
                if (!string.IsNullOrEmpty(rule.Cond2))
                {
                    int at2 = Array.IndexOf(AutoPilotStore.CondIds, rule.Cond2);
                    if (at2 >= 0) _apCond2 = at2;
                }
                _apJoin = rule.Join == "or" ? 1 : 0;
                _apDays = rule.Days == "wd" ? 1 : rule.Days == "we" ? 2 : 0;
                _apMaxDay = rule.MaxDay;
                _apAction = Math.Max(0, Array.IndexOf(AutoPilotStore.ActionIds, rule.Action));
            }

            // планы питания
            _apPlans = PowerPlan.List();
            _apPlanIds = new List<Guid>();
            var planNames = new List<string>();
            foreach (PowerScheme ps in _apPlans) { _apPlanIds.Add(ps.Id); planNames.Add(ps.Name); }
            _apPlanIdx = 0;
            string[] planArr = planNames.ToArray();
            _apFreqIdx = 2;
            _apProfileIdx = 0;

            var r1 = new WrapPanel();
            r1.Margin = new Thickness(0, 0, 0, 6);
            r1.Children.Add(DropPill(Lang.S("Условие", "Condition"), condNames, delegate { return _apCond; }, delegate(int i) { _apCond = i; ApEditorSync(); }, out _apCondRefresh));
            _apValLabel = ApLabel("");
            r1.Children.Add(_apValLabel);
            _apValBox = ApBox(rule == null ? "" : rule.CondArg, 130);
            r1.Children.Add(_apValBox);
            _apSecLabel = ApLabel("");
            r1.Children.Add(_apSecLabel);
            _apSecBox = ApBox(rule == null ? "30" : rule.Sec.ToString(CultureInfo.InvariantCulture), 50);
            r1.Children.Add(_apSecBox);
            sp.Children.Add(r1);

            // второе условие: И / ИЛИ
            var r1b = new WrapPanel();
            r1b.Margin = new Thickness(0, 0, 0, 6);
            r1b.Children.Add(DropPill(Lang.S("И/ИЛИ", "AND/OR"), new string[] { Lang.S("И (оба)", "AND (both)"), Lang.S("ИЛИ (любое)", "OR (either)") },
                delegate { return _apJoin; }, delegate(int i) { _apJoin = i; }, out _apJoinRefresh));
            r1b.Children.Add(DropPill(Lang.S("И ещё", "And also"), cond2Names, delegate { return _apCond2 + 1; },
                delegate(int i) { _apCond2 = i - 1; ApEditorSync(); }, out _apCond2Refresh));
            _apVal2Label = ApLabel("");
            r1b.Children.Add(_apVal2Label);
            _apVal2Box = ApBox(rule == null ? "" : rule.CondArg2, 130);
            r1b.Children.Add(_apVal2Box);
            _apSec2Label = ApLabel("");
            r1b.Children.Add(_apSec2Label);
            _apSec2Box = ApBox(rule == null ? "30" : rule.Sec2.ToString(CultureInfo.InvariantCulture), 50);
            r1b.Children.Add(_apSec2Box);
            sp.Children.Add(r1b);

            var r2 = new WrapPanel();
            r2.Margin = new Thickness(0, 0, 0, 6);
            r2.Children.Add(DropPill(Lang.S("Действие", "Action"), actionNames, delegate { return _apAction; }, delegate(int i) { _apAction = i; ApEditorSync(); }, out _apActionRefresh));
            _apArgLabel = ApLabel("");
            r2.Children.Add(_apArgLabel);
            _apArgBox = ApBox(rule == null ? "" : rule.ActionArg, 260);
            if (rule != null && (rule.Action == "kill" || rule.Action == "run")) _apArgBox.Text = rule.ActionArg;
            r2.Children.Add(_apArgBox);
            if (planArr.Length > 0)
            {
                if (rule != null && rule.Action == "power")
                {
                    Guid g;
                    if (Guid.TryParse(rule.ActionArg, out g)) { int at = _apPlanIds.IndexOf(g); if (at >= 0) _apPlanIdx = at; }
                }
                r2.Children.Add(DropPill(Lang.S("План", "Plan"), planArr, delegate { return _apPlanIdx; }, delegate(int i) { _apPlanIdx = i; }, out _apPlanRefresh));
            }
            string[] profNames = new string[AutoPilotStore.ProfileIds.Length];
            for (int i = 0; i < profNames.Length; i++) profNames[i] = AutoPilotStore.ProfileTitle(AutoPilotStore.ProfileIds[i]);
            if (rule != null && rule.Action == "profile") { int at = Array.IndexOf(AutoPilotStore.ProfileIds, rule.ActionArg); if (at >= 0) _apProfileIdx = at; }
            r2.Children.Add(DropPill(Lang.S("Профиль", "Profile"), profNames, delegate { return _apProfileIdx; }, delegate(int i) { _apProfileIdx = i; }, out _apProfileRefresh));
            if (rule != null && rule.Action == "freq")
            {
                int at = Array.IndexOf(ApFreqValues, rule.ActionArg);
                if (at >= 0) _apFreqIdx = at;
            }
            r2.Children.Add(DropPill(Lang.S("Частота, мс", "Interval, ms"), ApFreqValues, delegate { return _apFreqIdx; }, delegate(int i) { _apFreqIdx = i; }, out _apFreqRefresh));
            sp.Children.Add(r2);

            // расписание: дни недели и лимит срабатываний за сутки
            var r2b = new WrapPanel();
            r2b.Margin = new Thickness(0, 0, 0, 6);
            r2b.Children.Add(DropPill(Lang.S("Когда", "When"), new string[] { Lang.S("каждый день", "every day"), Lang.S("будни", "weekdays"), Lang.S("выходные", "weekends") },
                delegate { return _apDays; }, delegate(int i) { _apDays = i; }, out _apDaysRefresh));
            r2b.Children.Add(ApLabel(Lang.S("не более", "at most")));
            _apMaxBox = ApBox(rule == null ? "0" : rule.MaxDay.ToString(CultureInfo.InvariantCulture), 48);
            r2b.Children.Add(_apMaxBox);
            r2b.Children.Add(ApLabel(Lang.S("раз в день (0 — без ограничения)", "times a day (0 — unlimited)")));
            sp.Children.Add(r2b);

            var r3 = new WrapPanel();
            TextBlock saveT;
            r3.Children.Add(PillBtn(Lang.S("Сохранить", "Save"), delegate { ApEditorSave(rule); }, out saveT));
            TextBlock cancelT;
            r3.Children.Add(PillBtn(Lang.S("Отмена", "Cancel"), delegate { ApEditorClose(); }, out cancelT));
            TextBlock hnt = Small(10, cMid);
            hnt.VerticalAlignment = VerticalAlignment.Center;
            hnt.Margin = new Thickness(8, 0, 0, 4);
            hnt.Text = Lang.S("Проверка идёт раз в секунду; для порогов можно задать «дольше N с», чтобы короткие пики не срабатывали", "Checked once a second; thresholds can require “for N s” so short spikes do not fire");
            r3.Children.Add(hnt);
            sp.Children.Add(r3);

            box.Child = sp;
            _apEditorHost.Children.Add(box);
            ApEditorSync();
        }

        static bool ApCondHasSec(string cond)
        {
            return AutoPilotStore.IsMetricCond(cond) || cond == "smart_temp" || cond == "smart_wear";
        }

        static string ApCondValLabel(string cond)
        {
            if (cond == "net") return Lang.S("МБ/с:", "MB/s:");
            if (cond == "free_ram") return Lang.S("свободно, %:", "free, %:");
            if (cond == "battery") return Lang.S("%, не выше:", "%, at or below:");
            if (cond == "proc_start" || cond == "proc_end") return Lang.S("процесс:", "process:");
            if (cond == "time") return Lang.S("HH:mm:", "HH:mm:");
            if (cond == "idle") return Lang.S("минут:", "minutes:");
            if (cond == "win_event") return Lang.S("вид (any/crash/reboot/disk/service/hardware):", "kind (any/crash/reboot/disk/service/hardware):");
            if (cond == "wifi") return Lang.S("on / off / имя сети:", "on / off / network name:");
            if (cond == "smart_temp") return Lang.S("°C, не ниже:", "°C, at or above:");
            if (cond == "smart_wear") return Lang.S("%, износ:", "%, wear:");
            if (cond == "ac") return Lang.S("on / off:", "on / off:");
            return Lang.S("порог, %:", "threshold, %:");
        }

        static string ApValidateCond(string cond, string val, string secText, out int sec)
        {
            sec = 0;
            string err = "";
            if (cond == "proc_start" || cond == "proc_end")
            {
                if (val.Length == 0) err = Lang.S("Укажите имя процесса.", "Enter a process name.");
            }
            else if (cond == "time")
            {
                DateTime tm;
                if (!DateTime.TryParseExact(val, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out tm))
                    err = Lang.S("Время укажите как HH:mm, например 23:00.", "Enter the time as HH:mm, e.g. 23:00.");
            }
            else if (cond == "win_event")
            {
                if (val.Length == 0) err = Lang.S("Укажите вид события: any, crash, reboot, disk, service или hardware.", "Enter an event kind: any, crash, reboot, disk, service or hardware.");
                else if (Array.IndexOf(AutoPilotStore.EventKinds, val.ToLowerInvariant()) < 0)
                    err = Lang.S("Вид события: any, crash, reboot, disk, service или hardware.", "Event kind: any, crash, reboot, disk, service or hardware.");
            }
            else if (cond == "ac")
            {
                if (val.Length > 0 && !string.Equals(val, "on", StringComparison.OrdinalIgnoreCase) && !string.Equals(val, "off", StringComparison.OrdinalIgnoreCase)
                    && val.ToLowerInvariant().IndexOf("бат") < 0)
                    err = Lang.S("Укажите on (от сети) или off (от батареи).", "Enter on (AC power) or off (battery).");
            }
            else
            {
                double v;
                if (!double.TryParse(val.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v) || v <= 0)
                    err = Lang.S("Укажите число больше нуля.", "Enter a number greater than zero.");
            }
            if (err.Length == 0 && ApCondHasSec(cond))
                if (!int.TryParse((secText ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out sec) || sec < 0) sec = 0;
            return err;
        }

        void ApEditorSync()
        {
            if (_apCondRefresh != null) _apCondRefresh();
            if (_apActionRefresh != null) _apActionRefresh();
            if (_apCond2Refresh != null) _apCond2Refresh();
            if (_apJoinRefresh != null) _apJoinRefresh();
            if (_apDaysRefresh != null) _apDaysRefresh();
            string cond = AutoPilotStore.CondIds[Math.Max(0, Math.Min(AutoPilotStore.CondIds.Length - 1, _apCond))];
            string act = AutoPilotStore.ActionIds[Math.Max(0, Math.Min(AutoPilotStore.ActionIds.Length - 1, _apAction))];

            bool metric = ApCondHasSec(cond);
            if (_apSecLabel != null)
            {
                _apSecLabel.Visibility = metric ? Visibility.Visible : Visibility.Collapsed;
                _apSecBox.Visibility = metric ? Visibility.Visible : Visibility.Collapsed;
            }
            if (_apValLabel != null)
            {
                _apValLabel.Text = ApCondValLabel(cond);
                _apSecLabel.Text = Lang.S("секунд подряд:", "seconds:");
            }

            bool has2 = _apCond2 >= 0;
            if (_apCond2 >= 0 && _apCond2 < AutoPilotStore.CondIds.Length)
            {
                string c2 = AutoPilotStore.CondIds[_apCond2];
                bool m2 = ApCondHasSec(c2);
                _apVal2Label.Visibility = Visibility.Visible;
                _apVal2Box.Visibility = Visibility.Visible;
                _apVal2Label.Text = ApCondValLabel(c2);
                _apSec2Label.Visibility = m2 ? Visibility.Visible : Visibility.Collapsed;
                _apSec2Box.Visibility = m2 ? Visibility.Visible : Visibility.Collapsed;
                _apSec2Label.Text = Lang.S("секунд подряд:", "seconds:");
            }
            else if (_apVal2Label != null)
            {
                _apVal2Label.Visibility = Visibility.Collapsed;
                _apVal2Box.Visibility = Visibility.Collapsed;
                _apSec2Label.Visibility = Visibility.Collapsed;
                _apSec2Box.Visibility = Visibility.Collapsed;
            }

            bool useBox = act == "kill" || act == "run" || act == "prio_low" || act == "suspend" || act == "resume" || act == "close_conn" || act == "fw_block" || act == "svc_stop" || act == "auto_off";
            if (_apArgLabel != null)
            {
                _apArgLabel.Visibility = useBox ? Visibility.Visible : Visibility.Collapsed;
                _apArgBox.Visibility = useBox ? Visibility.Visible : Visibility.Collapsed;
                _apArgLabel.Text = act == "run" ? Lang.S("путь:", "path:") : act == "fw_block" ? Lang.S("имя или путь:", "name or path:")
                    : act == "svc_stop" ? Lang.S("служба:", "service:") : act == "auto_off" ? Lang.S("запись:", "entry:")
                    : Lang.S("процесс:", "process:");
                if (useBox && _apArgBox.Text.Length == 0)
                    _apArgBox.Text = act == "run" ? "notepad.exe" : act == "svc_stop" ? "ServiceName" : act == "auto_off" ? "0|Name|Ref|Name" : Lang.S("имя процесса", "process name");
            }
            if (_apPlanRefresh != null) _apPlanRefresh();
            if (_apProfileRefresh != null) _apProfileRefresh();
            if (_apFreqRefresh != null) _apFreqRefresh();
        }

        void ApEditorSave(AutoRule old)
        {
            string cond = AutoPilotStore.CondIds[Math.Max(0, Math.Min(AutoPilotStore.CondIds.Length - 1, _apCond))];
            string act = AutoPilotStore.ActionIds[Math.Max(0, Math.Min(AutoPilotStore.ActionIds.Length - 1, _apAction))];
            string val = (_apValBox.Text ?? "").Trim();
            int sec;
            string err = ApValidateCond(cond, val, _apSecBox.Text, out sec);
            if (cond == "win_event") val = val.ToLowerInvariant();
            if (cond == "ac") val = (val.Length == 0 || val.Equals("on", StringComparison.OrdinalIgnoreCase)) ? "on" : (val.Equals("off", StringComparison.OrdinalIgnoreCase) || val.ToLowerInvariant().IndexOf("бат") >= 0 ? "off" : val);

            string cond2 = ""; string val2 = ""; int sec2 = 0;
            if (_apCond2 >= 0 && _apCond2 < AutoPilotStore.CondIds.Length)
            {
                cond2 = AutoPilotStore.CondIds[_apCond2];
                val2 = (_apVal2Box.Text ?? "").Trim();
                string e2 = ApValidateCond(cond2, val2, _apSec2Box.Text, out sec2);
                if (err.Length == 0 && e2.Length > 0) err = Lang.S("Второе условие: ", "Second condition: ") + e2;
                if (cond2 == "win_event") val2 = val2.ToLowerInvariant();
                if (cond2 == "ac") val2 = (val2.Length == 0 || val2.Equals("on", StringComparison.OrdinalIgnoreCase)) ? "on" : (val2.Equals("off", StringComparison.OrdinalIgnoreCase) || val2.ToLowerInvariant().IndexOf("бат") >= 0 ? "off" : val2);
            }

            string arg = "";
            if (act == "power")
            {
                if (_apPlanIds.Count == 0) err = Lang.S("Windows не отдала список планов питания.", "Windows did not return power plans.");
                else arg = _apPlanIds[Math.Max(0, Math.Min(_apPlanIds.Count - 1, _apPlanIdx))].ToString();
            }
            else if (act == "kill" || act == "prio_low" || act == "suspend" || act == "resume" || act == "close_conn" || act == "fw_block")
            {
                arg = (_apArgBox.Text ?? "").Trim();
                if (arg.Length == 0) err = Lang.S("Укажите имя процесса.", "Enter a process name.");
            }
            else if (act == "svc_stop" || act == "auto_off")
            {
                arg = (_apArgBox.Text ?? "").Trim();
                if (arg.Length == 0) err = Lang.S(act == "svc_stop" ? "Укажите имя службы." : "Укажите запись автозагрузки (вид|раздел|ссылка|имя).", act == "svc_stop" ? "Enter a service name." : "Enter a startup entry (kind|section|ref|name).");
            }
            else if (act == "run")
            {
                arg = (_apArgBox.Text ?? "").Trim();
                if (arg.Length == 0) err = Lang.S("Укажите путь к программе или документу.", "Enter a program or document path.");
            }
            else if (act == "freq") arg = ApFreqValues[Math.Max(0, Math.Min(ApFreqValues.Length - 1, _apFreqIdx))];
            else if (act == "profile") arg = AutoPilotStore.ProfileIds[Math.Max(0, Math.Min(AutoPilotStore.ProfileIds.Length - 1, _apProfileIdx))];

            if (err.Length > 0) { ApMessage(err); return; }

            AutoRule r = old != null ? old : new AutoRule();
            r.Enabled = old != null ? old.Enabled : true;
            r.Cond = cond; r.CondArg = val; r.Action = act; r.ActionArg = arg;
            r.Cond2 = cond2; r.CondArg2 = val2; r.Join = _apJoin == 1 ? "or" : "and";
            r.Sec = sec; r.Sec2 = sec2;
            r.Days = _apDays == 1 ? "wd" : _apDays == 2 ? "we" : "";
            int maxDay;
            if (!int.TryParse((_apMaxBox.Text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out maxDay) || maxDay < 0) maxDay = 0;
            r.MaxDay = maxDay;
            r.Cooldown = old != null ? old.Cooldown : 300;
            AutoPilotStore.SaveRule(r);
            ApEditorClose();
            AutoPilotRefresh(true);
        }
    }
}
