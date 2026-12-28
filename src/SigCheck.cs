// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;

namespace SysWidget
{
    /// <summary>Результат проверки цифровой подписи файла.</summary>
    public sealed class SigInfo
    {
        /// <summary>1 — подпись действительна; 2 — подписи нет; 3 — подпись нарушена (файл изменён); 4 — издатель не доверенный; 5 — срок сертификата истёк.</summary>
        public int Status;
        public string Publisher = "";
        public string Note = "";
    }

    /// <summary>
    /// Проверка цифровой подписи (Authenticode) через WinVerifyTrust: сначала подпись внутри файла, затем каталоги Windows
    /// (так подписаны почти все системные файлы). Без обращения к сети: отзыв сертификатов не проверяется, только то,
    /// что есть в кэше. Проверка идёт в одном фоновом потоке с низким приоритетом; пока файл не проверен, Get возвращает null.
    /// Результат запоминается по пути на весь сеанс.
    /// </summary>
    public static class SigCheck
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WINTRUST_FILE_INFO
        {
            public uint cbStruct;
            public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WINTRUST_CATALOG_INFO
        {
            public uint cbStruct;
            public uint dwCatalogVersion;
            public string pcwszCatalogFilePath;
            public string pcwszMemberTag;
            public string pcwszMemberFilePath;
            public IntPtr hMemberFile;
            public IntPtr pbCalculatedFileHash;
            public uint cbCalculatedFileHash;
            public IntPtr pcCatalogContext;
            public IntPtr hCatAdmin;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WINTRUST_DATA
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pUnion;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct CATALOG_INFO
        {
            public uint cbStruct;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string wszCatalogFile;
        }

        [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WINTRUST_DATA data);
        [DllImport("wintrust.dll", SetLastError = true)]
        static extern bool CryptCATAdminAcquireContext(out IntPtr hCatAdmin, IntPtr pgSubsystem, uint flags);
        [DllImport("wintrust.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool CryptCATAdminAcquireContext2(out IntPtr hCatAdmin, IntPtr pgSubsystem, string pwszHashAlgorithm, IntPtr pStrongHashPolicy, uint flags);
        [DllImport("wintrust.dll", SetLastError = true)]
        static extern bool CryptCATAdminReleaseContext(IntPtr hCatAdmin, uint flags);
        [DllImport("wintrust.dll", SetLastError = true)]
        static extern bool CryptCATAdminCalcHashFromFileHandle(IntPtr hFile, ref uint cbHash, byte[] pbHash, uint flags);
        [DllImport("wintrust.dll", SetLastError = true)]
        static extern IntPtr CryptCATAdminEnumCatalogFromHash(IntPtr hCatAdmin, byte[] pbHash, uint cbHash, uint flags, ref IntPtr hPrevCatInfo);
        [DllImport("wintrust.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool CryptCATCatalogInfoFromContext(IntPtr hCatInfo, ref CATALOG_INFO info, uint flags);
        [DllImport("wintrust.dll", SetLastError = true)]
        static extern bool CryptCATAdminReleaseCatalogContext(IntPtr hCatAdmin, IntPtr hCatInfo, uint flags);

        static readonly Guid ActionGenericVerifyV2 = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

        const uint WTD_UI_NONE = 2;
        const uint WTD_REVOKE_NONE = 0;
        const uint WTD_CHOICE_FILE = 1, WTD_CHOICE_CATALOG = 2;
        const uint WTD_STATEACTION_VERIFY = 1, WTD_STATEACTION_CLOSE = 2;
        const uint WTD_CACHE_ONLY_URL_RETRIEVAL = 0x1000, WTD_REVOCATION_CHECK_NONE = 0x10;

        sealed class Entry
        {
            public long Len;
            public DateTime Mtime;
            public DateTime Checked;
            public SigInfo Info;
        }

        /// <summary>Файл в папке Windows (драйверы и т.п.): его подпись не держим в кэше бессрочно.</summary>
        static bool IsSystemFile(string path)
        {
            try { return Utils.PathWithin(path, Environment.GetFolderPath(Environment.SpecialFolder.Windows)); }
            catch { return false; }
        }

        static readonly Dictionary<string, Entry> Cache = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        static readonly Queue<string> Pending = new Queue<string>();
        static readonly HashSet<string> Queued = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static Thread _worker;

        /// <summary>
        /// Готовый результат проверки файла или null, если проверка ещё не закончилась (файл ставится в очередь).
        /// Результат привязан к размеру и времени изменения файла: если exe подменили, он проверяется заново.
        /// </summary>
        public static SigInfo Get(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            FileInfo fi = null;
            try { fi = new FileInfo(path); } catch { }
            bool have = fi != null && fi.Exists;
            lock (Cache)
            {
                Entry e;
                if (Cache.TryGetValue(path, out e))
                {
                    // обычные файлы: кэш по размеру и времени изменения; системные (драйверы) перепроверяем не чаще 30 с
                    if (!IsSystemFile(path))
                    {
                        if (!have || (e.Len == fi.Length && e.Mtime == fi.LastWriteTimeUtc)) return e.Info;
                    }
                    else if ((DateTime.UtcNow - e.Checked).TotalSeconds < 30) return e.Info;
                }
                if (Queued.Add(path))
                {
                    Pending.Enqueue(path);
                    if (_worker == null)
                    {
                        _worker = new Thread(Work);
                        _worker.IsBackground = true;
                        _worker.Priority = ThreadPriority.BelowNormal;
                        _worker.Name = "SysWidgetSig";
                        _worker.Start();
                    }
                }
                return null;
            }
        }

        static void Work()
        {
            while (true)
            {
                string p;
                lock (Cache)
                {
                    if (Pending.Count == 0) { _worker = null; return; }
                    p = Pending.Dequeue();
                }
                SigInfo si;
                try { si = Check(p); }
                catch (Exception ex)
                {
                    ErrorLog.Write("sigcheck " + p, ex);
                    si = new SigInfo { Status = 2, Note = Lang.S("проверка не удалась", "check failed") };
                }
                long len = 0; DateTime mt = DateTime.MinValue;
                try { var fi = new FileInfo(p); if (fi.Exists) { len = fi.Length; mt = fi.LastWriteTimeUtc; } } catch { }
                lock (Cache) { Cache[p] = new Entry { Len = len, Mtime = mt, Checked = DateTime.UtcNow, Info = si }; Queued.Remove(p); }
            }
        }

        /// <summary>Проверить файл синхронно (медленно: вызывать только из фонового потока).</summary>
        public static SigInfo Check(string path)
        {
            var si = new SigInfo();
            if (!File.Exists(path)) { si.Status = 2; si.Note = Lang.S("файла нет", "file not found"); return si; }

            int res = VerifyFile(path);
            string signedFile = path;
            if (res != 0 && (uint)res == 0x800B0100u)      // TRUST_E_NOSIGNATURE: внутри файла подписи нет — ищем в каталогах Windows
            {
                string cat;
                int cres = VerifyByCatalog(path, out cat);
                if (cat.Length > 0) { res = cres; signedFile = cat; }
            }

            switch ((uint)res)
            {
                case 0: si.Status = 1; si.Note = Lang.S("подпись действительна", "signature is valid"); break;
                case 0x800B0100u: si.Status = 2; si.Note = Lang.S("цифровой подписи нет", "no digital signature"); break;
                case 0x80096010u: si.Status = 3; si.Note = Lang.S("файл изменён после подписи", "the file was modified after signing"); break;
                case 0x800B0109u:
                case 0x800B010Au: si.Status = 4; si.Note = Lang.S("издатель не входит в доверенные", "the publisher is not trusted"); break;
                case 0x800B0101u: si.Status = 5; si.Note = Lang.S("срок сертификата истёк", "the certificate has expired"); break;
                default: si.Status = 3; si.Note = Lang.S("подпись не подтверждена (код 0x", "signature not confirmed (code 0x") + ((uint)res).ToString("X") + ")"; break;
            }
            if (si.Status != 2) si.Publisher = PublisherOf(signedFile);
            return si;
        }

        static string PublisherOf(string file)
        {
            try
            {
                X509Certificate c = X509Certificate.CreateFromSignedFile(file);
                using (var c2 = new X509Certificate2(c)) return c2.GetNameInfo(X509NameType.SimpleName, false) ?? "";
            }
            catch { return ""; }
        }

        static int VerifyFile(string path)
        {
            var fi = new WINTRUST_FILE_INFO();
            fi.cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_FILE_INFO));
            fi.pcwszFilePath = path;
            IntPtr pfi = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WINTRUST_FILE_INFO)));
            try
            {
                Marshal.StructureToPtr(fi, pfi, false);
                return Run(pfi, WTD_CHOICE_FILE);
            }
            finally
            {
                try { Marshal.DestroyStructure(pfi, typeof(WINTRUST_FILE_INFO)); } catch { }
                Marshal.FreeHGlobal(pfi);
            }
        }

        static int Run(IntPtr union, uint choice)
        {
            var wd = new WINTRUST_DATA();
            wd.cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_DATA));
            wd.dwUIChoice = WTD_UI_NONE;
            wd.fdwRevocationChecks = WTD_REVOKE_NONE;
            wd.dwUnionChoice = choice;
            wd.pUnion = union;
            wd.dwStateAction = WTD_STATEACTION_VERIFY;
            wd.dwProvFlags = WTD_CACHE_ONLY_URL_RETRIEVAL | WTD_REVOCATION_CHECK_NONE;
            Guid action = ActionGenericVerifyV2;
            int res = WinVerifyTrust(new IntPtr(-1), ref action, ref wd);
            wd.dwStateAction = WTD_STATEACTION_CLOSE;
            WinVerifyTrust(new IntPtr(-1), ref action, ref wd);
            return res;
        }

        /// <summary>Проверка по каталогам Windows (системные файлы подписаны не внутри себя, а каталогом .cat).</summary>
        static int VerifyByCatalog(string path, out string catalogPath)
        {
            catalogPath = "";
            // каталоги Windows 11 подписаны по SHA-256, старые — по SHA-1: пробуем оба
            int r = VerifyByCatalogAlg(path, "SHA256", ref catalogPath);
            if (catalogPath.Length > 0) return r;
            return VerifyByCatalogAlg(path, "", ref catalogPath);
        }

        static int VerifyByCatalogAlg(string path, string alg, ref string catalogPath)
        {
            IntPtr admin = IntPtr.Zero;
            IntPtr catInfo = IntPtr.Zero;
            IntPtr hashPtr = IntPtr.Zero;
            IntPtr pci = IntPtr.Zero;
            try
            {
                bool acq;
                if (alg.Length > 0)
                {
                    try { acq = CryptCATAdminAcquireContext2(out admin, IntPtr.Zero, alg, IntPtr.Zero, 0); }
                    catch (EntryPointNotFoundException) { return unchecked((int)0x800B0100); }
                }
                else acq = CryptCATAdminAcquireContext(out admin, IntPtr.Zero, 0);
                if (!acq) return unchecked((int)0x800B0100);
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    uint size = 0;
                    CryptCATAdminCalcHashFromFileHandle(fs.SafeFileHandle.DangerousGetHandle(), ref size, null, 0);
                    if (size == 0) return unchecked((int)0x800B0100);
                    byte[] hash = new byte[size];
                    if (!CryptCATAdminCalcHashFromFileHandle(fs.SafeFileHandle.DangerousGetHandle(), ref size, hash, 0))
                        return unchecked((int)0x800B0100);

                    IntPtr prev = IntPtr.Zero;
                    catInfo = CryptCATAdminEnumCatalogFromHash(admin, hash, size, 0, ref prev);
                    if (catInfo == IntPtr.Zero) return unchecked((int)0x800B0100);

                    var ci = new CATALOG_INFO();
                    ci.cbStruct = (uint)Marshal.SizeOf(typeof(CATALOG_INFO));
                    if (!CryptCATCatalogInfoFromContext(catInfo, ref ci, 0)) return unchecked((int)0x800B0100);
                    catalogPath = ci.wszCatalogFile;

                    var sb = new StringBuilder(hash.Length * 2);
                    foreach (byte b in hash) sb.Append(b.ToString("X2"));

                    hashPtr = Marshal.AllocHGlobal(hash.Length);
                    Marshal.Copy(hash, 0, hashPtr, hash.Length);

                    var cat = new WINTRUST_CATALOG_INFO();
                    cat.cbStruct = (uint)Marshal.SizeOf(typeof(WINTRUST_CATALOG_INFO));
                    cat.pcwszCatalogFilePath = catalogPath;
                    cat.pcwszMemberTag = sb.ToString();
                    cat.pcwszMemberFilePath = path;
                    cat.pbCalculatedFileHash = hashPtr;
                    cat.cbCalculatedFileHash = size;
                    cat.hCatAdmin = admin;
                    pci = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WINTRUST_CATALOG_INFO)));
                    Marshal.StructureToPtr(cat, pci, false);
                    return Run(pci, WTD_CHOICE_CATALOG);
                }
            }
            finally
            {
                if (pci != IntPtr.Zero)
                {
                    try { Marshal.DestroyStructure(pci, typeof(WINTRUST_CATALOG_INFO)); } catch { }
                    Marshal.FreeHGlobal(pci);
                }
                if (hashPtr != IntPtr.Zero) Marshal.FreeHGlobal(hashPtr);
                if (catInfo != IntPtr.Zero && admin != IntPtr.Zero) CryptCATAdminReleaseCatalogContext(admin, catInfo, 0);
                if (admin != IntPtr.Zero) CryptCATAdminReleaseContext(admin, 0);
            }
        }
    }
}
