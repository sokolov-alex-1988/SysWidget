// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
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
    /// Безвозвратное удаление файлов (шредер): перезапись случайными данными, переименование и удаление.
    /// Без драйверов и прав администратора. Защищённые пути (Windows, Program Files, папка самой программы
    /// и её данных), системные файлы, ссылки и папки не трогаем. На SSD/NVMe, в теневых копиях, журналах
    /// и облачной синхронизации полная гарантия невозможна — это честно сказано в окне.
    /// </summary>
    public static class Shredder
    {
        const int Chunk = 262144;      // 256 КБ за проход

        [StructLayout(LayoutKind.Sequential)]
        struct BY_HANDLE_FILE_INFORMATION
        {
            public uint FileAttributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime, LastAccessTime, LastWriteTime;
            public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle h, out BY_HANDLE_FILE_INFORMATION info);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern uint GetFinalPathNameByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle h, StringBuilder buf, uint bufLen, uint flags);

        /// <summary>Итоговый путь открытого файла (без префикса \\?\); пустая строка — не удалось узнать.</summary>
        static string FinalPath(FileStream fs)
        {
            try
            {
                var sb = new StringBuilder(1024);
                uint n = GetFinalPathNameByHandle(fs.SafeFileHandle, sb, (uint)sb.Capacity, 0);
                if (n == 0 || n >= sb.Capacity) return "";
                string p = sb.ToString();
                if (p.StartsWith(@"\\?\", StringComparison.Ordinal)) p = p.Substring(4);
                return p;
            }
            catch { return ""; }
        }

        /// <summary>
        /// Проверить файл перед удалением. Пустая строка — можно; иначе причина отказа.
        /// size — размер файла, full — полный путь.
        /// </summary>
        public static string Check(string path, out long size, out string full)
        {
            size = 0; full = "";
            if (string.IsNullOrEmpty(path)) return Lang.S("пустой путь", "empty path");
            string p = path.Trim().Trim('"');
            try { full = Path.GetFullPath(p); }
            catch { return Lang.S("неверный путь", "invalid path"); }
            if (Directory.Exists(full)) return Lang.S("это папка — шредер удаляет только файлы", "this is a folder — the shredder removes files only");
            if (!File.Exists(full)) return Lang.S("файл не найден", "file not found");
            FileAttributes a;
            try { a = File.GetAttributes(full); }
            catch (Exception ex) { return ex.Message; }
            if ((a & FileAttributes.ReparsePoint) != 0) return Lang.S("ссылка или точка повторного разбора — выберите сам файл", "a link or reparse point — choose the actual file");
            if ((a & FileAttributes.Device) != 0) return Lang.S("специальный файл устройства", "special device file");
            if ((a & FileAttributes.System) != 0) return Lang.S("системный файл трогать нельзя", "a system file is not allowed");
            if (AppCleanup.IsProtectedPath(full)) return Lang.S("защищённый путь (Windows, Program Files, папка программы и т. п.)", "protected path (Windows, Program Files, the program folder, etc.)");
            string data = AppPaths.DataDir.TrimEnd('\\');
            if (data.Length > 0 && (string.Equals(full, data, StringComparison.OrdinalIgnoreCase)
                || full.StartsWith(data + "\\", StringComparison.OrdinalIgnoreCase)))
                return Lang.S("папка данных SysWidget", "SysWidget data folder");
            try { size = new FileInfo(full).Length; }
            catch (Exception ex) { return ex.Message; }
            return "";
        }

        /// <summary>
        /// Перезаписать файл случайными данными, переименовать и удалить. Пустая строка — успех, иначе причина.
        /// progress(записано, всего) вызывается не чаще раза в ~150 мс. size — размер файла.
        /// </summary>
        public static string Shred(string path, Action<long, long> progress, out long size)
        {
            size = 0;
            string full;
            string err = Check(path, out size, out full);
            if (err.Length > 0) return err;
            long len = size;
            try
            {
                FileAttributes a = File.GetAttributes(full);
                if (a != FileAttributes.Normal) File.SetAttributes(full, FileAttributes.Normal);
                byte[] buf = new byte[Chunk];
                using (var rng = new RNGCryptoServiceProvider())
                // DeleteOnClose: удаляется именно тот файл, который открыт и перезаписан, — подменить путь между
                // проверкой и удалением нельзя (раньше было Check по пути, затем повторное открытие по пути)
                using (var fs = new FileStream(full, FileMode.Open, FileAccess.ReadWrite, FileShare.None, Chunk, FileOptions.DeleteOnClose))
                {
                    // сверка открытого объекта: не ссылка, не жёсткая ссылка (их перезапись задела бы другие файлы)
                    // и итоговый путь совпадает с проверенным
                    BY_HANDLE_FILE_INFORMATION hi;
                    if (GetFileInformationByHandle(fs.SafeFileHandle, out hi))
                    {
                        if (((FileAttributes)hi.FileAttributes & FileAttributes.ReparsePoint) != 0)
                            return Lang.S("файл заменён ссылкой — операция отменена", "the file was replaced by a link — operation cancelled");
                        if (hi.NumberOfLinks > 1)
                            return Lang.S("у файла несколько жёстких ссылок — перезапись затронет и другие ссылки на него", "the file has several hard links — overwriting would affect the other links too");
                        string fp = FinalPath(fs);
                        if (fp.Length > 0 && !string.Equals(fp, full, StringComparison.OrdinalIgnoreCase))
                            return Lang.S("файл подменён другим — операция отменена", "the file was replaced by another one — operation cancelled");
                        len = ((long)hi.FileSizeHigh << 32) | hi.FileSizeLow;
                        size = len;
                    }
                    long done = 0;
                    if (progress != null) progress(0, len);
                    long last = 0;
                    while (done < len)
                    {
                        int n = (int)Math.Min((long)Chunk, len - done);
                        rng.GetBytes(buf);
                        fs.Write(buf, 0, n);
                        done += n;
                        if (progress != null)
                        {
                            long now = Environment.TickCount;
                            if (done >= len || now - last >= 150) { last = now; progress(done, len); }
                        }
                    }
                    fs.Flush(true);
                }
                return "";
            }
            catch (UnauthorizedAccessException)
            {
                return Lang.S("нет доступа: файл защищён или открыт другой программой", "access denied: the file is protected or open in another program");
            }
            catch (IOException ex)
            {
                return Lang.S("файл занят или ошибка диска: ", "the file is busy or a disk error: ") + ex.Message;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }
    }

    /// <summary>Окно шредера: выбор файлов, подтверждение, прогресс, остановка после текущего файла.</summary>
    public static class ShredDialog
    {
        public static void Show(Window owner)
        {
            var files = new List<string>();
            var sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            bool busy = false;
            bool cancel = false;
            string caption = Lang.S("SysWidget — безвозвратное удаление файлов", "SysWidget — shred files");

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

            var body = new StackPanel { Margin = new Thickness(18, 12, 18, 4) };
            root.Children.Add(body);

            Func<string, double, string, TextBlock> makeText = delegate(string text, double size, string color)
            {
                return new TextBlock { Text = text, FontSize = Theme.Fs(size), Foreground = Theme.B(color), TextWrapping = TextWrapping.Wrap };
            };

            var intro = makeText(Lang.S(
                "Файлы будут перезаписаны случайными данными, переименованы и удалены. Восстановить их будет нельзя. Теневые копии, журналы и облачная синхронизация не затрагиваются.",
                "The files will be overwritten with random data, renamed and deleted. They cannot be recovered. Shadow copies, journals and cloud sync are not affected."), 10.5, Theme.TextMid);
            body.Children.Add(intro);

            var addRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 6) };
            Border addBtn = MakeChip(Lang.S("Добавить файлы…", "Add files…"), false);
            Border clearBtn = MakeChip(Lang.S("Очистить список", "Clear list"), false);
            clearBtn.Margin = new Thickness(8, 0, 0, 0);
            addRow.Children.Add(addBtn);
            addRow.Children.Add(clearBtn);
            body.Children.Add(addRow);

            var listInfo = makeText("", 10, Theme.TextMid);
            listInfo.Margin = new Thickness(0, 0, 0, 4);
            body.Children.Add(listInfo);

            var listBorder = new Border
            {
                BorderBrush = Theme.B(Theme.Stroke), BorderThickness = new Thickness(1), Background = Theme.B(Theme.Surface),
                Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 8)
            };
            var listScroll = new ScrollViewer { MaxHeight = 170, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            listScroll.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), SettingsWindow.ScrollBarStyle());
            var listText = makeText("", 10.5, Theme.TextHi);
            listScroll.Content = listText;
            listBorder.Child = listScroll;
            body.Children.Add(listBorder);

            var ssdNote = makeText(Lang.S(
                "Важно: на SSD/NVMe из-за выравнивания износа часть старых блоков может остаться; для обычного HDD одного прохода случайными данными достаточно.",
                "Note: on an SSD/NVMe wear levelling may keep some old blocks; for a regular HDD one pass of random data is enough."), 10, Theme.WarnColor);
            ssdNote.Margin = new Thickness(0, 0, 0, 8);
            body.Children.Add(ssdNote);

            var status = makeText(Lang.S("Выберите файлы кнопкой «Добавить файлы…». Действие необратимо.", "Choose files with “Add files…”. The action is irreversible."), 10.5, Theme.TextMid);
            status.MinHeight = 42;
            status.Margin = new Thickness(0, 0, 0, 4);
            body.Children.Add(status);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(18, 2, 18, 14) };
            Border closeBtn = MakeChip(Lang.S("Закрыть", "Close"), false);
            Border shredBtn = MakeChip(Lang.S("Удалить безвозвратно", "Shred permanently"), true);
            shredBtn.Margin = new Thickness(8, 0, 0, 0);
            btns.Children.Add(closeBtn);
            btns.Children.Add(shredBtn);
            root.Children.Add(btns);
            var closeText = (TextBlock)closeBtn.Child;

            Action refreshList = null;
            refreshList = delegate
            {
                if (files.Count == 0)
                {
                    listInfo.Text = Lang.S("Список файлов", "File list");
                    listText.Foreground = Theme.B(Theme.TextMid);
                    listText.Text = Lang.S("Пока пусто.", "Empty for now.");
                    clearBtn.Opacity = 0.45;
                    shredBtn.Opacity = 0.45;
                    return;
                }
                long total = 0;
                var sb = new StringBuilder();
                for (int i = 0; i < files.Count; i++)
                {
                    long sz;
                    sizes.TryGetValue(files[i], out sz);
                    total += sz;
                    if (i < 200) sb.Append(i + 1).Append(". ").Append(files[i]).Append("  ·  ").Append(SizeText(sz)).Append('\n');
                }
                if (files.Count > 200) sb.Append("… ").Append(Lang.S("ещё ", "more: ")).Append(files.Count - 200).Append('\n');
                listInfo.Text = Lang.S("Выбрано файлов: ", "Files selected: ") + files.Count + Lang.S(" · всего ", " · total ") + SizeText(total);
                listText.Foreground = Theme.B(Theme.TextHi);
                listText.Text = sb.ToString().TrimEnd('\n');
                clearBtn.Opacity = busy ? 0.45 : 1;
                shredBtn.Opacity = busy ? 0.45 : 1;
            };

            Action<bool> setBusy = delegate(bool b)
            {
                busy = b;
                addBtn.Opacity = b ? 0.45 : 1;
                clearBtn.Opacity = b || files.Count == 0 ? 0.45 : 1;
                shredBtn.Opacity = b || files.Count == 0 ? 0.45 : 1;
                closeText.Text = b ? Lang.S("Остановить", "Stop") : Lang.S("Закрыть", "Close");
                closeText.Foreground = Theme.B(b ? Theme.WarnColor : Theme.TextHi);
                closeBtn.Opacity = 1;
            };

            Action<List<string>> addPaths = delegate(List<string> paths)
            {
                var skipped = new List<string>();
                int added = 0;
                foreach (string raw in paths)
                {
                    long sz; string full;
                    string err = Shredder.Check(raw, out sz, out full);
                    if (err.Length > 0) { skipped.Add(Path.GetFileName(raw) + ": " + err); continue; }
                    if (sizes.ContainsKey(full)) continue;
                    files.Add(full);
                    sizes[full] = sz;
                    added++;
                }
                refreshList();
                if (skipped.Count > 0)
                {
                    status.Foreground = Theme.B(Theme.WarnColor);
                    status.Text = Lang.S("Добавлено: ", "Added: ") + added + Lang.S(". Не добавлены: ", ". Skipped: ") + string.Join("; ", skipped.ToArray());
                }
                else if (added > 0)
                {
                    status.Foreground = Theme.B(Theme.TextMid);
                    status.Text = Lang.S("Добавлено файлов: ", "Files added: ") + added + Lang.S(". Проверьте список и нажмите «Удалить безвозвратно».", ". Check the list and press “Shred permanently”.");
                }
            };

            addBtn.MouseLeftButtonUp += delegate
            {
                if (busy) return;
                var dlg = new Microsoft.Win32.OpenFileDialog();
                dlg.Title = Lang.S("Файлы для безвозвратного удаления", "Files to shred permanently");
                dlg.Multiselect = true;
                dlg.CheckFileExists = true;
                dlg.DereferenceLinks = false;
                dlg.Filter = Lang.S("Все файлы (*.*)|*.*", "All files (*.*)|*.*");
                if (dlg.ShowDialog(owner) == true)
                    addPaths(new List<string>(dlg.FileNames));
            };
            clearBtn.MouseLeftButtonUp += delegate
            {
                if (busy) return;
                files.Clear();
                sizes.Clear();
                refreshList();
                status.Foreground = Theme.B(Theme.TextMid);
                status.Text = Lang.S("Список очищен. Файлы на диске не тронуты.", "The list is cleared. Files on disk are untouched.");
            };
            closeBtn.MouseLeftButtonUp += delegate
            {
                if (busy)
                {
                    cancel = true;
                    closeText.Text = Lang.S("Останавливаю…", "Stopping…");
                    closeBtn.Opacity = 0.5;
                    return;
                }
                try { win.Close(); } catch { }
            };
            shredBtn.MouseLeftButtonUp += delegate
            {
                if (busy) return;
                if (files.Count == 0)
                {
                    status.Foreground = Theme.B(Theme.WarnColor);
                    status.Text = Lang.S("Сначала добавьте файлы.", "Add files first.");
                    return;
                }
                long totalBytes = 0;
                foreach (string f in files) { long sz; if (sizes.TryGetValue(f, out sz)) totalBytes += sz; }
                var preview = new StringBuilder();
                int shown = 0;
                foreach (string f in files)
                {
                    if (shown++ >= 5) { preview.Append("\n…"); break; }
                    preview.Append("\n• ").Append(f);
                }
                string msg = Lang.S("Безвозвратно удалить файлов: ", "Permanently shred files: ") + files.Count + " (" + SizeText(totalBytes) + ")?\n\n"
                    + Lang.S("Перезапись случайными данными, переименование и удаление. Восстановить файлы будет нельзя.", "Overwrite with random data, rename and delete. The files cannot be recovered.")
                    + "\n" + preview.ToString()
                    + "\n\n" + Lang.S("На SSD/NVMe, в теневых копиях, журналах и облачной синхронизации часть данных может остаться. Продолжить?", "On SSDs/NVMe, in shadow copies, journals and cloud sync some data may remain. Continue?");
                if (DarkDialog.Show(win, msg, caption, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

                var targets = new List<string>(files);
                setBusy(true);
                cancel = false;
                status.Foreground = Theme.B(Theme.Accent);
                status.Text = Lang.S("Начинаю удаление…", "Starting…");
                ThreadPool.QueueUserWorkItem(delegate
                {
                    int ok = 0;
                    long freed = 0;
                    var errs = new List<string>();
                    var done = new List<string>();
                    bool cancelled = false;
                    for (int i = 0; i < targets.Count; i++)
                    {
                        if (cancel) { cancelled = true; break; }
                        string path = targets[i];
                        string name;
                        try { name = Path.GetFileName(path); } catch { name = path; }
                        int idx = i, cnt = targets.Count;
                        Action<string> show = delegate(string t)
                        {
                            try { win.Dispatcher.BeginInvoke((Action)delegate { if (busy) { status.Foreground = Theme.B(Theme.Accent); status.Text = t; } }); } catch { }
                        };
                        show(Lang.S("Удаляю ", "Shredding ") + (idx + 1) + "/" + cnt + ": " + name + "…");
                        long sz = 0;
                        long lastMs = -1000;
                        string err = Shredder.Shred(path, delegate(long w, long len)
                        {
                            long now = Environment.TickCount;
                            if (w < len && now - lastMs < 120) return;
                            lastMs = now;
                            int pct = len > 0 ? (int)(w * 100 / len) : 100;
                            show(Lang.S("Удаляю ", "Shredding ") + (idx + 1) + "/" + cnt + ": " + name + " — " + pct + "% (" + SizeText(w) + " / " + SizeText(len) + ")");
                        }, out sz);
                        if (err.Length == 0)
                        {
                            ok++; freed += sz; done.Add(path);
                            ActionLog.Add(0, Lang.S("Безвозвратно удалён файл: ", "File shredded: ") + path);
                        }
                        else errs.Add(path + ": " + err);
                    }
                    try
                    {
                        win.Dispatcher.BeginInvoke((Action)delegate
                        {
                            foreach (string p in done)
                            {
                                string pp = p;
                                files.RemoveAll(delegate(string x) { return string.Equals(x, pp, StringComparison.OrdinalIgnoreCase); });
                                sizes.Remove(p);
                            }
                            cancel = false;
                            setBusy(false);
                            refreshList();
                            string sum = ok > 0
                                ? Lang.S("Удалено безвозвратно: ", "Shredded: ") + ok + Lang.S(" файл(ов), ", " file(s), ") + SizeText(freed)
                                : Lang.S("Ничего не удалено.", "Nothing was deleted.");
                            if (cancelled && ok + errs.Count < targets.Count) sum = Lang.S("Остановлено. ", "Stopped. ") + sum;
                            var box = new StringBuilder(sum);
                            if (errs.Count > 0)
                            {
                                box.Append(Lang.S("\nОшибки (", "\nErrors (")).Append(errs.Count).Append("):");
                                int sh = 0;
                                foreach (string e in errs)
                                {
                                    if (sh++ >= 5) { box.Append("\n…"); break; }
                                    box.Append("\n• ").Append(e);
                                }
                                box.Append(Lang.S("\n\nЗакройте программы, которые держат оставшиеся файлы, и повторите.", "\n\nClose the programs that hold the remaining files and try again."));
                            }
                            status.Foreground = Theme.B(errs.Count == 0 ? Theme.OkColor : Theme.WarnColor);
                            status.Text = sum;
                            DarkDialog.Show(win, box.ToString(), caption, MessageBoxButton.OK, errs.Count == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
                        });
                    }
                    catch (Exception ex) { ErrorLog.Write("shred ui", ex); }
                });
            };

            frame.Child = root;
            win.Content = frame;
            win.Closing += delegate(object s, CancelEventArgs e)
            {
                if (busy) e.Cancel = true;
            };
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
            win.Loaded += delegate { win.Activate(); };
            refreshList();
            win.ShowDialog();
        }

        static string SizeText(long bytes)
        {
            if (bytes >= 1073741824L) return (bytes / 1073741824.0).ToString("0.00", CultureInfo.InvariantCulture) + Lang.S(" ГБ", " GB");
            if (bytes >= 1048576L) return (bytes / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + Lang.S(" МБ", " MB");
            if (bytes >= 1024L) return (bytes / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + Lang.S(" КБ", " KB");
            return bytes.ToString(CultureInfo.InvariantCulture) + Lang.S(" Б", " B");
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
            b.MouseEnter += delegate { b.Opacity = 0.9; };
            b.MouseLeave += delegate { b.Opacity = 1; };
            return b;
        }
    }
}
