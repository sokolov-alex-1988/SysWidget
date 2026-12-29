// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace SysWidget
{
    /// <summary>
    /// Самообновление виджета из официального GitHub-релиза: проверка последнего релиза
    /// (api.github.com), скачивание portable-zip, обязательная проверка SHA-256 (без неё
    /// обновление не запускается), затем установка в видимом окне PowerShell (распаковка
    /// после повторной проверки SHA-256, замена файлов после выхода виджета, запуск новой
    /// версии, по желанию — ярлык на рабочем столе). Скрипт установки передаётся в PowerShell
    /// в кодированном виде, а не файлом в папке пользователя — подменить его нельзя.
    /// </summary>
    public static class AppUpdater
    {
        public const string Repo = "sokolov-alex-1988/SysWidget";
        const string ApiLatest = "https://api.github.com/repos/" + Repo + "/releases/latest";

        public sealed class ReleaseInfo
        {
            public string Tag = "";
            public string Version = "";
            public string ZipUrl = "";
            public string ShaUrl = "";
            public string Sha256 = "";
            public bool Newer;
        }

        public static string CurrentExeDir()
        {
            try { return Path.GetDirectoryName(System.Reflection.Assembly.GetExecutingAssembly().Location); }
            catch { return AppPaths.AppDir; }
        }

        public static bool SameDir(string a, string b)
        {
            try
            {
                string pa = Path.GetFullPath(a).TrimEnd('\\', '/');
                string pb = Path.GetFullPath(b).TrimEnd('\\', '/');
                return string.Equals(pa, pb, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        public static string DefaultZipPath(string version)
        {
            string dir = AppPaths.File_("update");
            return Path.Combine(dir, "SysWidget-" + (version ?? "new") + "-portable.zip");
        }

        static int[] ParseVer(string s)
        {
            var res = new int[4];
            if (string.IsNullOrEmpty(s)) return res;
            s = s.Trim();
            if (s.Length > 0 && (s[0] == 'v' || s[0] == 'V')) s = s.Substring(1);
            int cut = s.IndexOfAny(new[] { '-', '+', ' ' });
            if (cut >= 0) s = s.Substring(0, cut);
            string[] parts = s.Split('.');
            for (int i = 0; i < parts.Length && i < res.Length; i++)
            {
                int v;
                if (int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) res[i] = v;
            }
            return res;
        }

        /// <summary>Сравнение версий: &gt;0 — a новее b, 0 — равны, &lt;0 — a старше b.</summary>
        public static int CompareVersions(string a, string b)
        {
            int[] x = ParseVer(a), y = ParseVer(b);
            for (int i = 0; i < 4; i++)
            {
                if (x[i] != y[i]) return x[i] > y[i] ? 1 : -1;
            }
            return 0;
        }

        public static string ParseLatest(string json, out ReleaseInfo info)
        {
            info = null;
            if (string.IsNullOrEmpty(json)) return Lang.S("Пустой ответ GitHub.", "Empty response from GitHub.");
            string t = json.Replace("\\/", "/");
            Match mt = Regex.Match(t, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
            if (!mt.Success) return Lang.S("GitHub вернул неожиданный ответ (нет tag_name).", "Unexpected response from GitHub (no tag_name).");
            string tag = mt.Groups[1].Value;
            string ver = tag.Length > 0 && (tag[0] == 'v' || tag[0] == 'V') ? tag.Substring(1) : tag;
            string zip = "", sha = "", anyZip = "";
            foreach (Match m in Regex.Matches(t, "\"browser_download_url\"\\s*:\\s*\"([^\"]+)\""))
            {
                string u = m.Groups[1].Value;
                if (u.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase)) { if (sha.Length == 0 && IsAllowedUrl(u, ".sha256")) sha = u; continue; }
                if (u.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    if (!IsAllowedUrl(u, ".zip")) continue;      // ссылки только с официального релиза этого репозитория
                    if (anyZip.Length == 0) anyZip = u;
                    if (zip.Length == 0 && u.IndexOf("portable", StringComparison.OrdinalIgnoreCase) >= 0) zip = u;
                }
            }
            if (zip.Length == 0) zip = anyZip;
            if (zip.Length == 0) return Lang.S("В последнем релизе GitHub нет zip-архива.", "The latest GitHub release has no zip archive.");
            info = new ReleaseInfo { Tag = tag, Version = ver, ZipUrl = zip, ShaUrl = sha, Newer = CompareVersions(ver, BuildInfo.Version) > 0 };
            return "";
        }

        /// <summary>
        /// Ссылка ведёт на файл официального релиза этого репозитория: только https, хост github.com,
        /// путь /&lt;Repo&gt;/releases/download/… и нужное расширение.
        /// </summary>
        static bool IsAllowedUrl(string u, string ext)
        {
            Uri uri;
            if (string.IsNullOrEmpty(u) || !Uri.TryCreate(u, UriKind.Absolute, out uri)) return false;
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase) || uri.Port != 443) return false;
            if (uri.UserInfo.Length > 0) return false;
            string path = uri.AbsolutePath;
            if (!path.StartsWith("/" + Repo + "/releases/download/", StringComparison.OrdinalIgnoreCase)) return false;
            if (ext.Length > 0 && !path.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        /// <summary>Проверить последний релиз на GitHub (синхронно; вызывать из фонового потока).</summary>
        public static string Check(out ReleaseInfo info)
        {
            info = null;
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var req = (HttpWebRequest)WebRequest.Create(ApiLatest);
                req.UserAgent = "SysWidget/" + BuildInfo.Version;
                req.Accept = "application/vnd.github+json";
                req.Timeout = 15000;
                req.ReadWriteTimeout = 15000;
                string json;
                using (WebResponse resp = req.GetResponse())
                using (Stream st = resp.GetResponseStream())
                using (var sr = new StreamReader(st, Encoding.UTF8))
                    json = sr.ReadToEnd();
                return ParseLatest(json, out info);
            }
            catch (WebException ex)
            {
                return Lang.S("Не удалось проверить обновления: ", "Could not check for updates: ") + ex.Message;
            }
            catch (Exception ex)
            {
                ErrorLog.Write("update check", ex);
                return Lang.S("Не удалось проверить обновления: ", "Could not check for updates: ") + ex.Message;
            }
        }

        static string Hex(byte[] b)
        {
            var sb = new StringBuilder(b.Length * 2);
            foreach (byte x in b) sb.Append(x.ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        public static string Sha256Of(string path)
        {
            using (FileStream fs = File.OpenRead(path))
            using (var sha = new SHA256Managed())
                return Hex(sha.ComputeHash(fs));
        }

        /// <summary>Проверка структуры архива: корректный zip, есть SysWidget.exe, нет опасных путей.</summary>
        public static string VerifyZip(string zipPath)
        {
            try
            {
                using (ZipArchive z = ZipFile.OpenRead(zipPath))
                {
                    bool exe = false;
                    foreach (ZipArchiveEntry e in z.Entries)
                    {
                        string n = (e.FullName ?? "").Replace('\\', '/');
                        // абсолютные пути (/x), выход из папки (..), буква диска и двоеточие (C:/x) — недопустимы
                        if (n.StartsWith("/", StringComparison.Ordinal) || n.IndexOf("../", StringComparison.Ordinal) >= 0
                            || n.Equals("..", StringComparison.Ordinal) || n.IndexOf(':') >= 0)
                            return Lang.S("Архив содержит недопустимые пути.", "The archive contains unsafe paths.");
                        if (n.Equals("SysWidget.exe", StringComparison.OrdinalIgnoreCase) || n.EndsWith("/SysWidget.exe", StringComparison.OrdinalIgnoreCase)) exe = true;
                    }
                    if (!exe) return Lang.S("В архиве нет SysWidget.exe.", "The archive has no SysWidget.exe.");
                }
                return "";
            }
            catch (Exception ex)
            {
                return Lang.S("Архив повреждён или это не zip: ", "The archive is damaged or not a zip: ") + ex.Message;
            }
        }

        /// <summary>
        /// Проверить подпись SysWidget.exe внутри архива обновления. Пустая строка — можно ставить;
        /// signed=false — подписи нет (не ошибка, но вызывающий предупреждает пользователя и пишет в журнал);
        /// непустая строка — подпись есть, но недействительна, установку надо отменить.
        /// </summary>
        public static string CheckZipExeSignature(string zipPath, out bool signed)
        {
            signed = false;
            string dir = null;
            try
            {
                using (ZipArchive z = ZipFile.OpenRead(zipPath))
                {
                    ZipArchiveEntry exe = null;
                    foreach (ZipArchiveEntry e in z.Entries)
                    {
                        string n = (e.FullName ?? "").Replace('\\', '/');
                        if (n.Equals("SysWidget.exe", StringComparison.OrdinalIgnoreCase)
                            || n.EndsWith("/SysWidget.exe", StringComparison.OrdinalIgnoreCase)) { exe = e; break; }
                    }
                    if (exe == null) return Lang.S("В архиве нет SysWidget.exe.", "The archive has no SysWidget.exe.");
                    dir = Path.Combine(Path.GetTempPath(), "SysWidgetSig-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(dir);
                    string tmp = Path.Combine(dir, "SysWidget.exe");
                    exe.ExtractToFile(tmp, true);
                    SigInfo si = SigCheck.Check(tmp);
                    if (si.Status == 2) return "";      // подписи нет — signed остаётся false
                    if (si.Status == 1) { signed = true; return ""; }
                    return Lang.S("Цифровая подпись SysWidget.exe недействительна (", "The SysWidget.exe digital signature is not valid (")
                        + si.Note + ") — " + Lang.S("установка отменена.", "installation cancelled.");
                }
            }
            catch (Exception ex)
            {
                ErrorLog.Write("update signature check", ex);
                return Lang.S("Не удалось проверить подпись SysWidget.exe: ", "Could not verify the SysWidget.exe signature: ") + ex.Message;
            }
            finally
            {
                if (dir != null) { try { Directory.Delete(dir, true); } catch { } }
            }
        }

        /// <summary>Скачать архив обновления, проверить zip и SHA-256 (обязательно: без контрольной суммы обновление не ставится).</summary>
        public static string DownloadAndVerify(ReleaseInfo rel, string zipPath, Action<long, long> progress)
        {
            try
            {
                if (rel == null || string.IsNullOrEmpty(rel.ZipUrl)) return Lang.S("Не указана ссылка на архив.", "No archive URL.");
                if (!IsAllowedUrl(rel.ZipUrl, ".zip")
                    || (!string.IsNullOrEmpty(rel.ShaUrl) && !IsAllowedUrl(rel.ShaUrl, ".sha256")))
                    return Lang.S("Ссылка на обновление не с официального GitHub-релиза — обновление отменено.", "The update link is not from the official GitHub release — update cancelled.");
                string dir = Path.GetDirectoryName(zipPath);
                Directory.CreateDirectory(dir);
                try
                {
                    foreach (string old in Directory.GetFiles(dir, "*.zip")) { try { File.Delete(old); } catch { } }
                }
                catch { }
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                string shaExpected = "";
                if (!string.IsNullOrEmpty(rel.ShaUrl))
                {
                    try
                    {
                        using (var wc = new WebClient())
                        {
                            wc.Headers.Add("User-Agent", "SysWidget/" + BuildInfo.Version);
                            string shaText = wc.DownloadString(rel.ShaUrl);
                            Match m = Regex.Match(shaText ?? "", "[A-Fa-f0-9]{64}");
                            if (m.Success) shaExpected = m.Value.ToLowerInvariant();
                        }
                    }
                    catch (Exception ex) { ErrorLog.Write("update sha download", ex); }
                }
                rel.Sha256 = shaExpected;
                if (shaExpected.Length != 64)
                    return Lang.S("К релизу не приложена контрольная сумма SHA-256 — обновление отменено.", "The release has no SHA-256 checksum attached — update cancelled.");
                using (var wc = new WebClient())
                {
                    wc.Headers.Add("User-Agent", "SysWidget/" + BuildInfo.Version);
                    wc.DownloadProgressChanged += delegate(object s, DownloadProgressChangedEventArgs e)
                    {
                        if (progress != null) progress(e.BytesReceived, e.TotalBytesToReceive);
                    };
                    wc.DownloadFile(rel.ZipUrl, zipPath);
                }
                if (!File.Exists(zipPath) || new FileInfo(zipPath).Length == 0)
                    return Lang.S("Файл обновления не скачался (пустой).", "The update file was not downloaded (empty).");
                string zerr = VerifyZip(zipPath);
                if (zerr.Length > 0) { TryDelete(zipPath); return zerr; }
                string got = Sha256Of(zipPath);
                if (!string.Equals(got, shaExpected, StringComparison.OrdinalIgnoreCase))
                {
                    TryDelete(zipPath);
                    return Lang.S("Контрольная сумма архива не совпала — файл повреждён или подменён.", "Archive checksum mismatch — the file is damaged or tampered with.");
                }
                return "";
            }
            catch (Exception ex)
            {
                ErrorLog.Write("update download", ex);
                return Lang.S("Не удалось скачать обновление: ", "Could not download the update: ") + ex.Message;
            }
        }

        static void TryDelete(string p)
        {
            try { if (File.Exists(p)) File.Delete(p); } catch { }
        }

        static string Q(string s) { return "'" + (s ?? "").Replace("'", "''") + "'"; }

        static string BuildScript(int waitPid, string targetDir, string zipPath, bool shortcut, bool portable, string sha, string logPath)
        {
            var sb = new StringBuilder();
            sb.AppendLine("$ErrorActionPreference = 'Stop'");
            sb.AppendLine("$ProgressPreference = 'SilentlyContinue'");     // без полос прогресса: окно не «замирает» от QuickEdit-выделения
            sb.AppendLine("$WaitPid = " + waitPid);
            sb.AppendLine("$Target = " + Q(targetDir));
            sb.AppendLine("$Zip = " + Q(zipPath));
            sb.AppendLine("$Shortcut = " + (shortcut ? 1 : 0));
            sb.AppendLine("$Portable = " + (portable ? 1 : 0));
            sb.AppendLine("$Sha = " + Q(sha));
            sb.AppendLine("$LogPath = " + Q(logPath ?? ""));
            // окно установки: отключаем QuickEdit у консоли — клик мышью по окну больше не ставит скрипт на паузу
            // (раньше окно «замирало» на «Создаю ярлык…», хотя ярлык уже создан: пауза срабатывала на следующем Write-Host)
            sb.AppendLine("try {");
            sb.AppendLine("  Add-Type -Namespace SysWidgetInst -Name Con -MemberDefinition @\"");
            sb.AppendLine("[DllImport(\"kernel32.dll\", SetLastError=true)] public static extern IntPtr GetStdHandle(int n);");
            sb.AppendLine("[DllImport(\"kernel32.dll\", SetLastError=true)] public static extern bool GetConsoleMode(IntPtr h, out uint m);");
            sb.AppendLine("[DllImport(\"kernel32.dll\", SetLastError=true)] public static extern bool SetConsoleMode(IntPtr h, uint m);");
            sb.AppendLine("\"@");
            sb.AppendLine("  $hIn = [SysWidgetInst.Con]::GetStdHandle(-10)");
            sb.AppendLine("  $cm = [uint32]0");
            sb.AppendLine("  if ([SysWidgetInst.Con]::GetConsoleMode($hIn, [ref]$cm)) { [void][SysWidgetInst.Con]::SetConsoleMode($hIn, [uint32](($cm -band (-bnot 0x40)) -bor 0x80)) }");
            sb.AppendLine("} catch { }");
            sb.AppendLine("try {");
            sb.AppendLine("  Write-Host ''");
            sb.AppendLine("  Write-Host " + Q(Lang.S("SysWidget — установка обновления", "SysWidget — installing update")) + " -ForegroundColor Cyan");
            sb.AppendLine("  Write-Host " + Q(Lang.S("Ожидаю закрытия текущей версии…", "Waiting for the current version to close…")));
            sb.AppendLine("  $deadline = (Get-Date).AddSeconds(40)");
            sb.AppendLine("  while ((Get-Date) -lt $deadline) {");
            sb.AppendLine("    $p = Get-Process -Id $WaitPid -ErrorAction SilentlyContinue");
            sb.AppendLine("    if (-not $p) { break }");
            sb.AppendLine("    Start-Sleep -Milliseconds 300");
            sb.AppendLine("  }");
            sb.AppendLine("  if (Get-Process -Id $WaitPid -ErrorAction SilentlyContinue) { throw " + Q(Lang.S("SysWidget всё ещё работает — закройте его и повторите.", "SysWidget is still running — close it and try again.")) + " }");
            sb.AppendLine("  if ($Sha.Length -ne 64) { throw " + Q(Lang.S("Не указана контрольная сумма архива.", "The archive checksum is missing.")) + " }");
            sb.AppendLine("  $h = (Get-FileHash -LiteralPath $Zip -Algorithm SHA256).Hash.ToLowerInvariant()");
            sb.AppendLine("  if ($h -ne $Sha.ToLowerInvariant()) { throw " + Q(Lang.S("Контрольная сумма архива не совпала — файл повреждён или подменён.", "Archive checksum mismatch — the file is damaged or tampered with.")) + " }");
            sb.AppendLine("  Write-Host " + Q(Lang.S("Распаковываю архив…", "Unpacking the archive…")));
            sb.AppendLine("  $tmp = Join-Path ([IO.Path]::GetTempPath()) ('SysWidgetUpdate-' + [Guid]::NewGuid().ToString('N'))");
            // не Expand-Archive: модуль PowerShell медленный, рисует прогресс (окно с QuickEdit выделением
            // на этом зависает) и на старых ПК распаковывает минутами. ZipFile — нативный .NET, мгновенно.
            sb.AppendLine("  Add-Type -AssemblyName System.IO.Compression.FileSystem");
            sb.AppendLine("  [System.IO.Compression.ZipFile]::ExtractToDirectory($Zip, $tmp)");
            sb.AppendLine("  $src = Join-Path $tmp 'SysWidget'");
            sb.AppendLine("  if (-not (Test-Path -LiteralPath (Join-Path $src 'SysWidget.exe'))) { $src = $tmp }");
            sb.AppendLine("  if (-not (Test-Path -LiteralPath (Join-Path $src 'SysWidget.exe'))) { throw " + Q(Lang.S("В архиве нет папки SysWidget с программой.", "The archive has no SysWidget folder with the program.")) + " }");
            sb.AppendLine("  $sig = Get-AuthenticodeSignature -LiteralPath (Join-Path $src 'SysWidget.exe')");
            sb.AppendLine("  if ($sig.SignerCertificate -ne $null -and $sig.Status -ne 'Valid') { throw " + Q(Lang.S("Цифровая подпись SysWidget.exe недействительна — установка отменена.", "The SysWidget.exe digital signature is not valid — installation cancelled.")) + " }");
            sb.AppendLine("  if ($sig.SignerCertificate -eq $null) {");
            sb.AppendLine("    Write-Host " + Q(Lang.S("Внимание: SysWidget.exe не подписан издателем — проверьте SHA-256 архива вручную.", "Warning: SysWidget.exe is not signed by a publisher — verify the archive SHA-256 manually.")) + " -ForegroundColor Yellow");
            sb.AppendLine("    if ($LogPath) { try { Add-Content -LiteralPath $LogPath -Value ((Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + ' [update signature] SysWidget.exe is not signed; archive SHA-256: ' + $Sha) -Encoding UTF8 } catch { } }");
            sb.AppendLine("  }");
            sb.AppendLine("  Write-Host ((" + Q(Lang.S("Устанавливаю файлы в ", "Installing files to ")) + ") + $Target)");
            sb.AppendLine("  New-Item -ItemType Directory -Path $Target -Force | Out-Null");
            sb.AppendLine("  foreach ($f in @('SysWidget.exe','SysWidget.exe.config','icon.ico','README.md','CHANGELOG.md','LICENSE')) {");
            sb.AppendLine("    $p = Join-Path $src $f");
            sb.AppendLine("    if (Test-Path -LiteralPath $p) { Copy-Item -LiteralPath $p -Destination (Join-Path $Target $f) -Force }");
            sb.AppendLine("  }");
            sb.AppendLine("  $doc = Get-ChildItem -LiteralPath $src -Filter '*.txt' -File | Where-Object { $_.Name -match '^(КАК ЗАПУСТИТЬ|ПРОЧТИ|HOW|README|CHANGELOG)' } | Select-Object -First 1");
            sb.AppendLine("  if ($doc) { Copy-Item -LiteralPath $doc.FullName -Destination (Join-Path $Target $doc.Name) -Force }");
            sb.AppendLine("  if ($Portable -eq 1) {");
            sb.AppendLine("    $pf = Join-Path $src 'portable.flag'");
            sb.AppendLine("    if (Test-Path -LiteralPath $pf) { Copy-Item -LiteralPath $pf -Destination (Join-Path $Target 'portable.flag') -Force }");
            sb.AppendLine("  }");
            sb.AppendLine("  Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue");
            sb.AppendLine("  if ($Shortcut -eq 1) {");
            sb.AppendLine("    Write-Host " + Q(Lang.S("Создаю ярлык на рабочем столе…", "Creating a desktop shortcut…")));
            // ярлык — в отдельном скрытом процессе с таймаутом: WScript.Shell/перенаправленный рабочий стол
            // (OneDrive, сетевая папка) могут зависнуть навсегда, но обновление из-за ярлыка вставать не должно
            sb.AppendLine("    try {");
            sb.AppendLine("      $lnk = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'SysWidget.lnk'");
            sb.AppendLine("      $inner = @'");
            sb.AppendLine("$ErrorActionPreference = 'Stop'");
            sb.AppendLine("$ws = New-Object -ComObject WScript.Shell");
            sb.AppendLine("$l = $ws.CreateShortcut($env:SW_LNK)");
            sb.AppendLine("$l.TargetPath = $env:SW_EXE");
            sb.AppendLine("$l.WorkingDirectory = $env:SW_DIR");
            sb.AppendLine("$l.IconLocation = $env:SW_ICO");
            sb.AppendLine("$l.Description = 'SysWidget'");
            sb.AppendLine("$l.Save()");
            sb.AppendLine("'@");
            sb.AppendLine("      $env:SW_LNK = $lnk");
            sb.AppendLine("      $env:SW_EXE = Join-Path $Target 'SysWidget.exe'");
            sb.AppendLine("      $env:SW_DIR = $Target");
            sb.AppendLine("      $env:SW_ICO = (Join-Path $Target 'icon.ico') + ',0'");
            sb.AppendLine("      $enc = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($inner))");
            sb.AppendLine("      $scp = Start-Process -FilePath 'powershell.exe' -ArgumentList @('-NoProfile','-ExecutionPolicy','Bypass','-WindowStyle','Hidden','-EncodedCommand',$enc) -PassThru -WindowStyle Hidden");
            sb.AppendLine("      $ok = $false");
            sb.AppendLine("      try { if ($scp.WaitForExit(10000)) { $scp.WaitForExit(); $ok = ($scp.ExitCode -eq 0) } else { try { $scp.Kill() } catch { } } } catch { }");
            sb.AppendLine("      if (-not $ok) { Write-Host " + Q(Lang.S("Не удалось создать ярлык на рабочем столе — создайте его вручную (правый щелчок по SysWidget.exe → Отправить → Рабочий стол).", "Could not create the desktop shortcut — create it manually (right-click SysWidget.exe → Send to → Desktop).")) + " -ForegroundColor Yellow }");
            sb.AppendLine("    } catch {");
            sb.AppendLine("      Write-Host ((" + Q(Lang.S("Не удалось создать ярлык: ", "Could not create the shortcut: ")) + ") + $_.Exception.Message) -ForegroundColor Yellow");
            sb.AppendLine("    }");
            sb.AppendLine("  }");
            sb.AppendLine("  Write-Host " + Q(Lang.S("Готово. Запускаю новую версию…", "Done. Starting the new version…")) + " -ForegroundColor Green");
            sb.AppendLine("  Start-Process -FilePath 'explorer.exe' -ArgumentList ('\"' + (Join-Path $Target 'SysWidget.exe') + '\"')");
            sb.AppendLine("  Start-Sleep -Seconds 3");
            sb.AppendLine("} catch {");
            sb.AppendLine("  Write-Host ((" + Q(Lang.S("Ошибка: ", "Error: ")) + ") + $_.Exception.Message) -ForegroundColor Red");
            sb.AppendLine("  Read-Host " + Q(Lang.S("Нажмите Enter, чтобы закрыть", "Press Enter to close")));
            sb.AppendLine("  exit 1");
            sb.AppendLine("}");
            return sb.ToString();
        }

        /// <summary>Можно ли писать в папку без прав администратора (пробный файл).</summary>
        public static bool CanWriteTarget(string targetDir)
        {
            try
            {
                if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir);
                string probe = Path.Combine(targetDir, ".sw-write-test-" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "x");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }

        /// <summary>
        /// Запустить видимое окно PowerShell с установкой: ждёт выхода процесса WaitPid, проверяет
        /// SHA-256 архива, распаковывает zip, копирует файлы в targetDir, по желанию создаёт ярлык
        /// и запускает новую версию. Скрипт передаётся через -EncodedCommand (файла в папке
        /// пользователя нет, подменить его между запросом UAC и запуском нельзя).
        /// Если папка защищена (Program Files), окно запускается с запросом UAC.
        /// </summary>
        public static string StartInstall(string zipPath, string targetDir, bool shortcut, int waitPid, string expectedSha)
        {
            try
            {
                targetDir = Path.GetFullPath(targetDir).TrimEnd('\\', '/');
                if (targetDir.Length == 0) return Lang.S("Не выбрана папка установки.", "No install folder selected.");
                if (!File.Exists(zipPath)) return Lang.S("Архив обновления не найден.", "The update archive was not found.");
                expectedSha = (expectedSha ?? "").Trim().ToLowerInvariant();
                if (expectedSha.Length != 64) return Lang.S("Не указана контрольная сумма SHA-256 — установка отменена.", "The SHA-256 checksum is missing — installation cancelled.");
                string cur = CurrentExeDir();
                bool portable = SameDir(targetDir, cur) ? File.Exists(Path.Combine(targetDir, "portable.flag")) : true;
                bool needAdmin = !CanWriteTarget(targetDir);
                string script = BuildScript(waitPid, targetDir, Path.GetFullPath(zipPath), shortcut, portable, expectedSha, ErrorLog.Path);
                string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
                string args = "-NoProfile -ExecutionPolicy Bypass -EncodedCommand " + encoded;
                var psi = new ProcessStartInfo("powershell.exe", args);
                psi.UseShellExecute = true;
                psi.WindowStyle = ProcessWindowStyle.Normal;
                if (needAdmin) psi.Verb = "runas";
                Process.Start(psi);
                return "";
            }
            catch (Win32Exception ex)
            {
                if (ex.NativeErrorCode == 1223) return Lang.S("Запрос прав администратора отклонён.", "The administrator prompt was declined.");
                return ex.Message;
            }
            catch (Exception ex)
            {
                ErrorLog.Write("update start install", ex);
                return ex.Message;
            }
        }
    }
}
