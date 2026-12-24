// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace SysWidget
{
    /// <summary>
    /// Инструменты диагностики сети: ping и трассировка (ICMP без прав администратора, через системный Ping), проверка TCP-порта,
    /// разрешение имён. Все вызовы блокирующие — запускать из фонового потока.
    /// </summary>
    public static class NetDiag
    {
        /// <summary>Адрес шлюза по умолчанию работающего адаптера (IPv4) или пустая строка.</summary>
        public static string Gateway()
        {
            try
            {
                foreach (NetworkInterface n in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (GatewayIPAddressInformation g in n.GetIPProperties().GatewayAddresses)
                        if (g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)) return g.Address.ToString();
                }
            }
            catch (Exception ex) { ErrorLog.Write("gateway", ex); }
            return "";
        }

        /// <summary>Имя или адрес → IP (IPv4 предпочтительнее). null — не удалось.</summary>
        public static IPAddress Resolve(string host)
        {
            IPAddress ip;
            if (IPAddress.TryParse(host, out ip)) return ip;
            try
            {
                IPAddress v6 = null;
                foreach (IPAddress a in Dns.GetHostAddresses(host))
                {
                    if (a.AddressFamily == AddressFamily.InterNetwork) return a;
                    if (v6 == null && a.AddressFamily == AddressFamily.InterNetworkV6) v6 = a;
                }
                return v6;
            }
            catch { return null; }
        }

        /// <summary>Один эхо-запрос. Возвращает задержку в мс или −1 (нет ответа); status и from — ответ и отвечавший узел.</summary>
        public static double PingOnce(IPAddress ip, int timeoutMs, int ttl, out IPStatus status, out IPAddress from)
        {
            status = IPStatus.Unknown;
            from = null;
            try
            {
                using (var p = new Ping())
                {
                    // у ответа «срок жизни истёк» (промежуточный узел трассировки) RoundtripTime всегда 0,
                    // поэтому время до узла меряем секундомером
                    var sw = Stopwatch.StartNew();
                    PingReply r = p.Send(ip, timeoutMs, new byte[32], new PingOptions(ttl, true));
                    sw.Stop();
                    status = r.Status;
                    from = r.Address;
                    if (r.Status == IPStatus.Success) return r.RoundtripTime;
                    if (r.Status == IPStatus.TtlExpired) return Math.Max(r.RoundtripTime, sw.Elapsed.TotalMilliseconds);
                    return -1;
                }
            }
            catch (Exception ex) { ErrorLog.Write("ping", ex); status = IPStatus.Unknown; return -1; }
        }

        /// <summary>Попытка TCP-соединения с хостом и портом. Текст результата; ms — время установления (или время ожидания).</summary>
        public static string PortCheck(IPAddress ip, int port, int timeoutMs, out double ms)
        {
            var sw = Stopwatch.StartNew();
            using (var c = new TcpClient(ip.AddressFamily))
            {
                try
                {
                    IAsyncResult ar = c.BeginConnect(ip, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(timeoutMs)) { ms = sw.Elapsed.TotalMilliseconds; return "timeout"; }
                    c.EndConnect(ar);
                    ms = sw.Elapsed.TotalMilliseconds;
                    return "open";
                }
                catch (SocketException ex)
                {
                    ms = sw.Elapsed.TotalMilliseconds;
                    return ex.SocketErrorCode == SocketError.ConnectionRefused ? "refused" : "error:" + ex.SocketErrorCode;
                }
                catch (Exception ex) { ms = sw.Elapsed.TotalMilliseconds; return "error:" + ex.Message; }
            }
        }
    }
}
