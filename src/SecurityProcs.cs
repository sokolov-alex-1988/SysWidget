// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;

namespace SysWidget
{
    /// <summary>
    /// Процессы защитных программ (антивирусы, EDR). Их самозащита считает любое открытие процесса на запись подозрительным,
    /// поэтому сброс памяти и другие действия над чужими процессами их обходят: не трогаем, даже не открываем.
    /// </summary>
    public static class SecurityProcs
    {
        static readonly string[] Names =
        {
            "msmpeng", "nissrv", "securityhealthservice", "securityhealthsystray", "mssense", "sense", "sgrmbroker",
            "sentinelagent", "sentinelservicehost", "csfalconservice", "csfalconcontainer", "cylancesvc", "cylanceui",
            "cb", "repmgr", "ekrn", "egui", "bdagent", "vsserv", "mbamservice", "mbamtray", "savservice", "ccsvchst",
            "wrsa", "avgsvc", "avastsvc", "avastui", "avgui", "mcshield", "masvc", "mfemms", "mfevtps", "tmbmsrv", "ntrtscan",
            "pccntmon", "dwservice", "drweb", "avp", "avpui", "klnagent", "klnsacsvc", "ksde", "ksdeui",
            "kavfs", "kavfsslp", "kescli", "muwatcher", "avpsus"
        };

        public static bool IsProtected(string processName)
        {
            if (string.IsNullOrEmpty(processName)) return false;
            string n = processName.ToLowerInvariant();
            if (n.EndsWith(".exe")) n = n.Substring(0, n.Length - 4);
            foreach (string s in Names) if (n == s) return true;
            return n.StartsWith("kav") || n.StartsWith("kln") || n.StartsWith("klif") || n.StartsWith("ksn")
                || n.StartsWith("avp") || n.StartsWith("kes") || n.StartsWith("kavf");
        }
    }
}
