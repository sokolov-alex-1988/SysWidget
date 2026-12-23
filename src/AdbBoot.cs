// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Threading;

namespace SysWidget
{
    /// <summary>
    /// Android SDK Platform-Tools (adb.exe): скачивание с официального сайта,
    /// проверка контрольной суммы и распаковка в папку данных.
    ///
    /// adb в архив программы не кладём: Google распространяет platform-tools
    /// по Apache 2.0 и требует сохранять уведомления, поэтому проще скачать
    /// официальный архив по кнопке и проверить его по опубликованной сумме.
    ///
    /// Папка: %LOCALAPPDATA%\SysWidget\adb\platform-tools (или рядом с exe
    /// в переносном режиме — через AppPaths).
    /// </summary>
    public static class AdbBoot
    {
        // Версия и контрольная сумма — из официального каталога
        // https://dl.google.com/android/repository/repository2-1.xml,
        // блок platform-tools, archive/host-os = windows. При обновлении
        // Google меняются только эти три строки.
        public const string Version = "37.0.4";
        public const string Url = "https://dl.google.com/android/repository/platform-tools_r37.0.4-win.zip";
        public const string Sha1 = "1f41bf0a29e264e62226a9800c7e5b7c0f2b39e8";

        static readonly object Gate = new object();
        static bool _busy;

        /// <summary>Папка ADB в каталоге данных программы.</summary>
        public static string Dir { get { return Path.Combine(AppPaths.DataDir, "adb"); } }

        /// <summary>Полный путь к adb.exe.</summary>
        public static string Exe { get { return Path.Combine(Dir, "platform-tools", "adb.exe"); } }

        /// <summary>ADB уже распакован и готов к запуску.</summary>
        public static bool IsReady { get { return File.Exists(Exe); } }

        /// <summary>Идёт скачивание или распаковка.</summary>
        public static bool Busy { get { return _busy; } }

        /// <summary>Версия установленного ADB (из маркера) или null.</summary>
        public static string InstalledVersion
        {
            get
            {
                try
                {
                    string f = Path.Combine(Dir, "version.txt");
                    return File.Exists(f) ? File.ReadAllText(f).Trim() : null;
                }
                catch { return null; }
            }
        }

        /// <summary>
        /// Скачать и распаковать ADB. Работает в фоновом потоке; progress зовётся
        /// с процентами и текстом (не из потока интерфейса), done — с результатом.
        /// Если ADB уже есть, done(true, …) вызывается сразу.
        /// </summary>
        public static void Install(Action<int, string> progress, Action<bool, string> done)
        {
            if (progress == null) progress = delegate { };
            if (done == null) done = delegate { };

            lock (Gate)
            {
                if (_busy) { done(false, Lang.S("Загрузка уже идёт", "A download is already running")); return; }
                if (IsReady) { done(true, Lang.S("ADB уже установлен", "ADB is already installed")); return; }
                _busy = true;
            }

            var t = new Thread(delegate()
            {
                string msg;
                bool ok;
                try { ok = Download(progress, out msg); }
                catch (Exception ex)
                {
                    ErrorLog.Write("adb install", ex);
                    ok = false;
                    msg = ex.Message;
                }
                finally { lock (Gate) _busy = false; }
                done(ok, msg);
            });
            t.IsBackground = true;
            t.Name = "adb-install";
            t.Start();
        }

        static bool Download(Action<int, string> progress, out string msg)
        {
            msg = "";
            string dir = Dir;
            string tmp = Path.Combine(dir, "platform-tools.zip");
            string ext = Path.Combine(dir, "_extract");
            try
            {
                Directory.CreateDirectory(dir);

                try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }

                progress(0, Lang.S("Скачивание ADB…", "Downloading ADB…"));
                using (var wc = new WebClient())
                {
                    wc.Headers.Add("User-Agent", "SysWidget");
                    wc.DownloadProgressChanged += delegate(object s, DownloadProgressChangedEventArgs e)
                    {
                        progress(e.ProgressPercentage, Lang.S("Скачивание ADB: ", "Downloading ADB: ") +
                            e.ProgressPercentage.ToString(System.Globalization.CultureInfo.InvariantCulture) + "%");
                    };
                    wc.DownloadFile(Url, tmp);
                }

                progress(95, Lang.S("Проверка файла…", "Verifying the file…"));
                string got = Sha1Of(tmp);
                if (!string.Equals(got, Sha1, StringComparison.OrdinalIgnoreCase))
                {
                    TryDelete(tmp);
                    msg = Lang.S("Контрольная сумма не совпала — файл повреждён или подменён",
                                 "Checksum mismatch — the file is damaged or tampered with") +
                          " (" + got + ")";
                    return false;
                }

                progress(97, Lang.S("Распаковка…", "Extracting…"));
                if (Directory.Exists(ext)) Directory.Delete(ext, true);
                System.IO.Compression.ZipFile.ExtractToDirectory(tmp, ext);

                string src = Path.Combine(ext, "platform-tools");
                if (!Directory.Exists(src)) src = ext;      // неожиданная раскладка архива

                string dst = Path.Combine(dir, "platform-tools");
                if (Directory.Exists(dst))
                {
                    try { Directory.Delete(dst, true); }
                    catch (Exception ex)
                    {
                        // чаще всего это работающий сервер adb: останавливаем и пробуем ещё раз
                        AdbClient.StopServer();
                        ErrorLog.Write("adb replace", ex);
                        System.Threading.Thread.Sleep(500);
                        Directory.Delete(dst, true);
                    }
                }
                Directory.Move(src, dst);
                if (Directory.Exists(ext)) Directory.Delete(ext, true);
                TryDelete(tmp);

                if (!File.Exists(Exe))
                {
                    msg = Lang.S("В архиве нет adb.exe", "adb.exe is missing from the archive");
                    return false;
                }
                try { File.WriteAllText(Path.Combine(dir, "version.txt"), Version); } catch { }
                progress(100, Lang.S("Готово", "Done"));
                msg = "ADB " + Version + Lang.S(" установлен", " installed");
                return true;
            }
            catch (Exception ex)
            {
                TryDelete(tmp);
                try { if (Directory.Exists(ext)) Directory.Delete(ext, true); } catch { }
                msg = ex.Message;
                return false;
            }
        }

        static string Sha1Of(string path)
        {
            using (var sha = new SHA1Managed())
            using (var fs = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
        }

        static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }
}
