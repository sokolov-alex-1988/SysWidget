// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace SysWidget
{
    /// <summary>SHA-256 файла по запросу (для проверки на VirusTotal): без сети, с кэшем по пути, размеру и времени изменения.</summary>
    public static class HashCheck
    {
        static readonly object Gate = new object();
        static readonly Dictionary<string, string> Cache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Хеш SHA-256 в нижнем регистре; пустая строка и текст ошибки в err.</summary>
        public static string Sha256(string path, out string err)
        {
            err = "";
            if (string.IsNullOrEmpty(path)) { err = Lang.S("путь не указан", "no path"); return ""; }
            string key = null;
            try
            {
                FileInfo fi = new FileInfo(path);
                if (!fi.Exists) { err = Lang.S("файл не найден", "file not found"); return ""; }
                key = fi.FullName + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;
                lock (Gate)
                {
                    string hit;
                    if (Cache.TryGetValue(key, out hit)) return hit;
                }
            }
            catch (Exception ex) { err = ex.Message; return ""; }
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (SHA256 sha = SHA256.Create())
                {
                    byte[] h = sha.ComputeHash(fs);
                    var sb = new System.Text.StringBuilder(h.Length * 2);
                    foreach (byte b in h) sb.Append(b.ToString("x2"));
                    string hex = sb.ToString();
                    lock (Gate)
                    {
                        if (Cache.Count > 256) Cache.Clear();
                        Cache[key] = hex;
                    }
                    return hex;
                }
            }
            catch (Exception ex) { err = ex.Message; return ""; }
        }
    }
}
