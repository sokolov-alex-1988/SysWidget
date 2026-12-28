// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SysWidget
{
    /// <summary>
    /// Диалог обновления виджета: выбор папки установки, флажок ярлыка на рабочем столе,
    /// скачивание архива с прогрессом и запуск установки в видимом окне терминала.
    /// Возвращает true, если установка запущена (после этого виджет закрывается).
    /// </summary>
    public static class UpdateDialog
    {
        public static bool Show(Window owner, AppUpdater.ReleaseInfo rel, string defaultDir)
        {
            bool launched = false;
            bool busy = false;

            var win = new Window();
            win.Title = "SysWidget";
            win.WindowStyle = WindowStyle.None;
            win.ResizeMode = ResizeMode.NoResize;
            win.SizeToContent = SizeToContent.Height;
            win.Width = 540;
            win.ShowInTaskbar = false;
            win.Background = Theme.B(Theme.Bg);
            win.FontFamily = new FontFamily(Theme.FontUi);
            win.Foreground = Theme.B(Theme.TextHi);
            win.UseLayoutRounding = true;
            win.SnapsToDevicePixels = true;
            if (owner != null && owner.IsVisible) { win.Owner = owner; win.WindowStartupLocation = WindowStartupLocation.CenterOwner; }
            else win.WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var frame = new Border();
            frame.BorderBrush = Theme.B(Theme.Stroke);
            frame.BorderThickness = new Thickness(1);
            frame.Background = Theme.B(Theme.Bg);
            var root = new StackPanel();

            var head = new Grid();
            head.Background = Theme.B(Theme.Surface);
            head.Height = 34;
            head.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { try { win.DragMove(); } catch { } };
            var cap = new TextBlock
            {
                Text = Lang.S("Обновление SysWidget ", "SysWidget update ") + "v" + BuildInfo.Version + " → v" + rel.Version,
                FontSize = Theme.Fs(11), FontWeight = FontWeights.SemiBold,
                Foreground = Theme.B(Theme.TextHi), VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(14, 0, 14, 0)
            };
            head.Children.Add(cap);
            root.Children.Add(head);

            var body = new StackPanel { Margin = new Thickness(18, 14, 18, 12) };
            root.Children.Add(body);

            var intro = new TextBlock
            {
                Text = Lang.S("Новая версия опубликована на GitHub: v", "A new version is available on GitHub: v") + rel.Version + ".",
                FontSize = Theme.Fs(11), Foreground = Theme.B(Theme.TextHi), TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            };
            body.Children.Add(intro);

            var lbl = new TextBlock
            {
                Text = Lang.S("Куда установить:", "Install to:"), FontSize = Theme.Fs(10.5),
                Foreground = Theme.B(Theme.TextMid), Margin = new Thickness(0, 0, 0, 4)
            };
            body.Children.Add(lbl);

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var tb = new TextBox();
            tb.Text = defaultDir ?? "";
            tb.FontFamily = new FontFamily(Theme.FontUi);
            tb.FontSize = Theme.Fs(10.5);
            tb.Padding = new Thickness(6, 4, 6, 4);
            tb.Background = Theme.B(Theme.Surface);
            tb.Foreground = Theme.B(Theme.TextHi);
            tb.BorderBrush = Theme.B(Theme.Stroke);
            tb.BorderThickness = new Thickness(1);
            tb.CaretBrush = Theme.B(Theme.TextHi);
            tb.VerticalContentAlignment = VerticalAlignment.Center;
            Grid.SetColumn(tb, 0);
            row.Children.Add(tb);
            var browse = MakeChip(Lang.S("Обзор…", "Browse…"), false);
            browse.Margin = new Thickness(8, 0, 0, 0);
            browse.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(browse, 1);
            row.Children.Add(browse);
            body.Children.Add(row);

            var note = new TextBlock
            {
                FontSize = Theme.Fs(10), Foreground = Theme.B(Theme.TextMid), TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 8)
            };
            body.Children.Add(note);
            Action noteUpdate = delegate
            {
                string dir = (tb.Text ?? "").Trim().Trim('"');
                bool same = dir.Length > 0 && AppUpdater.SameDir(dir, AppUpdater.CurrentExeDir());
                string txt = same
                    ? Lang.S("Текущая версия будет обновлена на месте (файлы заменятся после закрытия виджета, настройки и данные сохранятся).",
                             "The current version will be updated in place (files are replaced after the widget closes; settings and data stay).")
                    : Lang.S("В выбранную папку будет распакована новая копия (портативный режим). Текущая копия останется как есть. Папка должна быть доступна на запись.",
                             "A new copy will be unpacked into the selected folder (portable mode). The current copy stays as is. The folder must be writable.");
                note.Text = txt + "\n" + Lang.S("Архив скачается с GitHub; распаковка и установка пойдут в видимом окне терминала.",
                                               "The archive is downloaded from GitHub; unpacking and installation run in a visible terminal window.");
            };
            tb.TextChanged += delegate { noteUpdate(); };
            noteUpdate();

            var dchk = (Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            bool hasLnk = false;
            try { hasLnk = File.Exists(Path.Combine(dchk, "SysWidget.lnk")); } catch { }
            var chk = new CheckBox();
            // ярлык уже есть — обновляем его на выбранную папку установки, иначе после обновления в другую папку
            // (портативная копия) на рабочем столе остался бы ярлык на старую копию; снять галочку можно вручную
            chk.Content = hasLnk
                ? Lang.S("Обновить ярлык на рабочем столе", "Update the desktop shortcut")
                : Lang.S("Добавить ярлык на рабочий стол", "Add a desktop shortcut");
            chk.Foreground = Theme.B(Theme.TextHi);
            chk.FontSize = Theme.Fs(10.5);
            chk.IsChecked = true;
            chk.Margin = new Thickness(0, 2, 0, 10);
            body.Children.Add(chk);

            var status = new TextBlock
            {
                FontSize = Theme.Fs(10.5), Foreground = Theme.B(Theme.TextMid), TextWrapping = TextWrapping.Wrap,
                MinHeight = 30, Margin = new Thickness(0, 2, 0, 10)
            };
            status.Text = Lang.S("Нажмите «Скачать и обновить» — архив скачается, виджет закроется, установка пройдёт в окне терминала и новая версия запустится сама.",
                                 "Press “Download and update” — the archive downloads, the widget closes, the installation runs in a terminal window and the new version starts by itself.");
            body.Children.Add(status);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var cancel = MakeChip(Lang.S("Отмена", "Cancel"), false);
            var go = MakeChip(Lang.S("Скачать и обновить", "Download and update"), true);
            go.Margin = new Thickness(8, 0, 0, 0);
            btns.Children.Add(cancel);
            btns.Children.Add(go);
            body.Children.Add(btns);
            frame.Child = root;
            win.Content = frame;

            Action close = delegate { try { win.Close(); } catch { } };
            Action browseAct = delegate
            {
                if (busy) return;
                try
                {
                    using (var fbd = new System.Windows.Forms.FolderBrowserDialog())
                    {
                        fbd.Description = Lang.S("Куда установить SysWidget", "Where to install SysWidget");
                        fbd.ShowNewFolderButton = true;
                        string cur = (tb.Text ?? "").Trim();
                        if (cur.Length > 0 && Directory.Exists(cur)) fbd.SelectedPath = cur;
                        if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK) tb.Text = fbd.SelectedPath;
                    }
                }
                catch (Exception ex) { status.Text = ex.Message; }
            };
            browse.MouseLeftButtonUp += delegate { browseAct(); };
            cancel.MouseLeftButtonUp += delegate { if (!busy) close(); };

            Action<string> setStatus = delegate(string s)
            {
                status.Text = s;
                status.Foreground = Theme.B(Theme.Accent);
            };

            go.MouseLeftButtonUp += delegate
            {
                if (busy) return;
                string target = (tb.Text ?? "").Trim().Trim('"');
                if (target.Length == 0) { status.Foreground = Theme.B(Theme.WarnColor); status.Text = Lang.S("Укажите папку установки.", "Specify the install folder."); return; }
                try { target = Path.GetFullPath(target); }
                catch { status.Foreground = Theme.B(Theme.WarnColor); status.Text = Lang.S("Неверный путь к папке.", "Invalid folder path."); return; }
                string driveRoot = Path.GetPathRoot(target) ?? "";
                if (target.TrimEnd('\\', '/').Length <= driveRoot.TrimEnd('\\', '/').Length)
                { status.Foreground = Theme.B(Theme.WarnColor); status.Text = Lang.S("Нельзя выбрать корень диска — укажите папку.", "The drive root cannot be used — choose a folder."); return; }
                bool shortcut = chk.IsChecked == true;
                busy = true;
                go.Opacity = 0.5;
                cancel.Opacity = 0.5;
                tb.IsEnabled = false;
                browse.Opacity = 0.5;
                chk.IsEnabled = false;
                setStatus(Lang.S("Скачиваю обновление…", "Downloading the update…"));
                int waitPid = Process.GetCurrentProcess().Id;
                string zipPath = AppUpdater.DefaultZipPath(rel.Version);
                ThreadPool.QueueUserWorkItem(delegate
                {
                    string err = AppUpdater.DownloadAndVerify(rel, zipPath, delegate(long got, long total)
                    {
                        int pct = total > 0 ? (int)(got * 100 / total) : -1;
                        string txt = Lang.S("Скачивание обновления… ", "Downloading the update… ")
                            + (pct >= 0 ? pct + "%" : (got / 1048576.0).ToString("0.0", System.Globalization.CultureInfo.CurrentCulture) + Lang.S(" МБ", " MB"));
                        try { win.Dispatcher.BeginInvoke((Action)delegate { if (!busy) return; status.Text = txt; }); } catch { }
                    });
                    if (err.Length == 0)
                    {
                        bool signed;
                        err = AppUpdater.CheckZipExeSignature(zipPath, out signed);
                        if (err.Length == 0 && !signed)
                        {
                            ErrorLog.Write("update signature", "Архив обновления v" + rel.Version + " не подписан издателем; SHA-256 " + rel.Sha256 + "; " + zipPath);
                            MessageBoxResult answer = MessageBoxResult.No;
                            try
                            {
                                win.Dispatcher.Invoke((Action)delegate
                                {
                                    answer = DarkDialog.Show(win,
                                        Lang.S("Архив скачан, но SysWidget.exe в нём не подписан издателем.\n\nSHA-256 архива:\n", "The archive is downloaded, but SysWidget.exe is not signed by a publisher.\n\nArchive SHA-256:\n")
                                        + rel.Sha256
                                        + "\n\n" + Lang.S("Сверьте его с контрольной суммой в описании релиза GitHub. Продолжить установку?", "Compare it with the checksum on the GitHub release page. Continue the installation?"),
                                        Lang.S("Обновление не подписано", "Update is not signed"),
                                        MessageBoxButton.YesNo, MessageBoxImage.Warning);
                                });
                            }
                            catch { answer = MessageBoxResult.No; }
                            if (answer != MessageBoxResult.Yes)
                                err = Lang.S("Установка отменена: обновление не подписано издателем.", "Installation cancelled: the update is not signed by a publisher.");
                        }
                    }
                    if (err.Length == 0) err = AppUpdater.StartInstall(zipPath, target, shortcut, waitPid, rel.Sha256);
                    try
                    {
                        win.Dispatcher.BeginInvoke((Action)delegate
                        {
                            if (err.Length == 0) { launched = true; close(); return; }
                            busy = false;
                            go.Opacity = 1;
                            cancel.Opacity = 1;
                            tb.IsEnabled = true;
                            browse.Opacity = 1;
                            chk.IsEnabled = true;
                            status.Foreground = Theme.B(Theme.WarnColor);
                            status.Text = Lang.S("Не удалось обновить: ", "Could not update: ") + err;
                        });
                    }
                    catch { }
                });
            };

            win.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape && !busy) close();
            };
            win.Loaded += delegate { win.Activate(); };
            win.ShowDialog();
            return launched;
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
