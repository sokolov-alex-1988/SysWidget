// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace SysWidget
{
    /// <summary>
    /// Меню окна мониторинга в цветах темы. Стандартное меню WPF рисует слева светлую колонку под значки и системные
    /// пункты; здесь шаблон меню, пункта и разделителя свой: один фон, рамка, подсветка наведения, галочка и стрелка
    /// подменю в цветах Theme, без колонки значков. Используют строка меню, правый клик по строке и меню «Тип запуска».
    /// </summary>
    public static class DarkMenu
    {
        const string Ns = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"";

        static string Fill(string xaml)
        {
            return xaml
                .Replace("@NS@", Ns)
                .Replace("@BG@", Theme.Surface)
                .Replace("@EDGE@", Theme.Stroke)
                .Replace("@HOVER@", Theme.SurfaceHover)
                .Replace("@FG@", Theme.TextHi)
                .Replace("@MID@", Theme.TextMid)
                .Replace("@SEP@", Theme.Stroke)
                .Replace("@ACC@", Theme.Accent);
        }

        const string MenuTemplate =
            "<ControlTemplate @NS@ TargetType=\"ContextMenu\">" +
            "<Border Background=\"@BG@\" BorderBrush=\"@EDGE@\" BorderThickness=\"1\" CornerRadius=\"6\" Padding=\"3\" SnapsToDevicePixels=\"True\">" +
            "<StackPanel IsItemsHost=\"True\" KeyboardNavigation.DirectionalNavigation=\"Cycle\"/></Border></ControlTemplate>";

        const string Styles =
            "<ResourceDictionary @NS@>" +
            "<Style TargetType=\"MenuItem\">" +
            "<Setter Property=\"Foreground\" Value=\"@FG@\"/>" +
            "<Setter Property=\"Template\"><Setter.Value><ControlTemplate TargetType=\"MenuItem\">" +
            "<Border x:Name=\"Bd\" Background=\"Transparent\" CornerRadius=\"4\" Padding=\"6,4,6,4\" SnapsToDevicePixels=\"True\">" +
            "<Grid><Grid.ColumnDefinitions><ColumnDefinition Width=\"16\"/><ColumnDefinition Width=\"*\"/><ColumnDefinition Width=\"Auto\"/><ColumnDefinition Width=\"16\"/></Grid.ColumnDefinitions>" +
            "<Path x:Name=\"Chk\" Visibility=\"Collapsed\" Data=\"M0,4 L3,7 L8,0\" Stroke=\"@ACC@\" StrokeThickness=\"1.6\" HorizontalAlignment=\"Left\" VerticalAlignment=\"Center\" Margin=\"2,0,0,0\"/>" +
            "<ContentPresenter Grid.Column=\"1\" ContentSource=\"Header\" RecognizesAccessKey=\"True\" VerticalAlignment=\"Center\"/>" +
            "<TextBlock Grid.Column=\"2\" Text=\"{TemplateBinding InputGestureText}\" Foreground=\"@MID@\" Margin=\"28,0,0,0\" VerticalAlignment=\"Center\"/>" +
            "<Path x:Name=\"Arrow\" Grid.Column=\"3\" Visibility=\"Collapsed\" Data=\"M0,0 L4,4 L0,8\" Stroke=\"@MID@\" StrokeThickness=\"1.2\" HorizontalAlignment=\"Right\" VerticalAlignment=\"Center\"/>" +
            "<Popup x:Name=\"PART_Popup\" Placement=\"Right\" IsOpen=\"{TemplateBinding IsSubmenuOpen}\" AllowsTransparency=\"True\" Focusable=\"False\" PopupAnimation=\"None\">" +
            "<Border Background=\"@BG@\" BorderBrush=\"@EDGE@\" BorderThickness=\"1\" CornerRadius=\"6\" Padding=\"3\" Margin=\"0,-4,0,0\">" +
            "<StackPanel IsItemsHost=\"True\" KeyboardNavigation.DirectionalNavigation=\"Cycle\"/></Border></Popup>" +
            "</Grid></Border>" +
            "<ControlTemplate.Triggers>" +
            "<Trigger Property=\"IsChecked\" Value=\"True\"><Setter TargetName=\"Chk\" Property=\"Visibility\" Value=\"Visible\"/></Trigger>" +
            "<Trigger Property=\"HasItems\" Value=\"True\"><Setter TargetName=\"Arrow\" Property=\"Visibility\" Value=\"Visible\"/></Trigger>" +
            "<Trigger Property=\"IsHighlighted\" Value=\"True\"><Setter TargetName=\"Bd\" Property=\"Background\" Value=\"@HOVER@\"/></Trigger>" +
            "<Trigger Property=\"IsEnabled\" Value=\"False\"><Setter Property=\"Opacity\" Value=\"0.45\"/></Trigger>" +
            "</ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>" +
            "<Style x:Key=\"{x:Static MenuItem.SeparatorStyleKey}\" TargetType=\"Separator\"><Setter Property=\"Template\"><Setter.Value><ControlTemplate TargetType=\"Separator\">" +
            "<Border Height=\"1\" Background=\"@SEP@\" Margin=\"6,3,6,3\"/></ControlTemplate></Setter.Value></Setter></Style>" +
            "</ResourceDictionary>";

        /// <summary>Новое меню в цветах темы (меню окна мониторинга, шрифт интерфейса).</summary>
        public static ContextMenu Create()
        {
            var m = new ContextMenu();
            m.Background = Theme.B(Theme.Surface);
            m.Foreground = Theme.B(Theme.TextHi);
            m.BorderBrush = Theme.B(Theme.Stroke);
            m.FontFamily = new FontFamily(Theme.FontUi);
            m.FontSize = Theme.Fs(10.5);
            m.HasDropShadow = false;
            try
            {
                m.Template = (ControlTemplate)XamlReader.Parse(Fill(MenuTemplate));
                m.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(Fill(Styles)));
            }
            catch (Exception ex) { ErrorLog.Write("dark menu", ex); }
            return m;
        }
    }
}
