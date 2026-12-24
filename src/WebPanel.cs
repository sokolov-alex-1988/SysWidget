// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace SysWidget
{
    /// <summary>
    /// Локальный «второй экран»: встроенный HTTP-сервер без облака и аккаунтов. Показывает
    /// метрики, вердикт разбора инцидентов, тревоги и топ процессов с телефона или другого ПК
    /// в той же сети. Доступ только по адресу с токеном (он в ссылке), сервер слушает порт
    /// 8765 (при занятости — следующий). Ничего не управляет, только показывает.
    /// </summary>
    public static class WebPanel
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly object Gate = new object();
        public static volatile bool Running;
        public static volatile SysStats Stats;
        static readonly List<TcpListener> _srvs = new List<TcpListener>();
        static readonly List<Thread> _ths = new List<Thread>();
        static bool _netHooked;
        static int _port = 8765;
        static string _token = "";
        static bool _auto;
        static bool _loaded;

        static string CfgPath { get { return AppPaths.File_("webpanel.txt"); } }

        static void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            _token = "";
            try
            {
                if (File.Exists(CfgPath))
                {
                    foreach (string line in File.ReadAllLines(CfgPath, Encoding.UTF8))
                    {
                        string[] f = line.Split('\t');
                        if (f.Length < 2) continue;
                        if (f[0] == "AUTO") _auto = f[1] == "1";
                        else if (f[0] == "PORT") { int p; if (int.TryParse(f[1], NumberStyles.Integer, Inv, out p) && p >= 1024 && p <= 65535) _port = p; }
                        else if (f[0] == "TOKEN") _token = f[1];
                    }
                }
            }
            catch (Exception ex) { ErrorLog.Write("webpanel load", ex); }
            if (_token == null || _token.Length < 8) _token = NewToken();
        }

        static string NewToken() { return Guid.NewGuid().ToString("N").Substring(0, 16); }

        static void Save()
        {
            try
            {
                var sb = new StringBuilder();
                sb.Append("AUTO\t").Append(_auto ? "1" : "0").Append('\n');
                sb.Append("PORT\t").Append(_port.ToString(Inv)).Append('\n');
                sb.Append("TOKEN\t").Append(_token).Append('\n');
                AtomicFile.WriteAllText(CfgPath, sb.ToString());
            }
            catch (Exception ex) { ErrorLog.Write("webpanel save", ex); }
        }

        public static bool AutoStart
        {
            get { lock (Gate) { EnsureLoaded(); return _auto; } }
        }

        public static void SetAutoStart(bool on)
        {
            lock (Gate) { EnsureLoaded(); _auto = on; Save(); }
        }

        public static int Port { get { lock (Gate) { EnsureLoaded(); return _port; } } }

        public static string Token { get { lock (Gate) { EnsureLoaded(); return _token; } } }

        public static string RegenToken()
        {
            lock (Gate)
            {
                EnsureLoaded();
                _token = NewToken();
                Save();
                return _token;
            }
        }

        static bool IsPrivateV4(byte[] b)
        {
            if (b[0] == 10) return true;
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
            if (b[0] == 192 && b[1] == 168) return true;
            return false;
        }

        /// <summary>
        /// Адреса, на которых слушает веб-панель: только частные адреса локальной сети (10.x, 172.16–31.x,
        /// 192.168.x). На публичных, VPN и прочих интерфейсах сервер не открывается. Нет частных — 127.0.0.1.
        /// </summary>
        public static List<IPAddress> LocalAddresses()
        {
            var res = new List<IPAddress>();
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    foreach (UnicastIPAddressInformation u in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (u.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        byte[] b = u.Address.GetAddressBytes();
                        if (!IsPrivateV4(b)) continue;
                        bool dup = false;
                        foreach (IPAddress x in res) if (x.Equals(u.Address)) dup = true;
                        if (!dup) res.Add(u.Address);
                    }
                }
            }
            catch { }
            if (res.Count == 0) res.Add(IPAddress.Loopback);
            return res;
        }

        public static string LocalIp()
        {
            try
            {
                List<IPAddress> addrs = LocalAddresses();
                foreach (IPAddress a in addrs)
                {
                    byte[] b = a.GetAddressBytes();
                    if (b[0] == 192 && b[1] == 168) return a.ToString();
                }
                if (addrs.Count > 0) return addrs[0].ToString();
            }
            catch { }
            return "127.0.0.1";
        }

        public static string Url()
        {
            return "http://" + LocalIp() + ":" + Port.ToString(Inv) + "/?t=" + Token;
        }

        static bool TryListen(List<IPAddress> addrs, int port, out List<TcpListener> started)
        {
            started = new List<TcpListener>();
            foreach (IPAddress a in addrs)
            {
                try
                {
                    var l = new TcpListener(a, port);
                    l.Start();
                    started.Add(l);
                }
                catch
                {
                    foreach (TcpListener l in started) { try { l.Stop(); } catch { } }
                    started.Clear();
                    return false;
                }
            }
            return started.Count > 0;
        }

        static void LaunchThreads(List<TcpListener> list)
        {
            _srvs.Clear();
            _ths.Clear();
            foreach (TcpListener l in list)
            {
                TcpListener srv = l;
                _srvs.Add(srv);
                var th = new Thread(delegate() { ListenLoop(srv); });
                th.IsBackground = true;
                th.Name = "SysWidgetWebPanel";
                th.Start();
                _ths.Add(th);
            }
        }

        static void StopListeners()
        {
            foreach (TcpListener l in _srvs) { try { l.Stop(); } catch { } }
            _srvs.Clear();
            _ths.Clear();
        }

        static void HookNetwork()
        {
            if (_netHooked) return;
            _netHooked = true;
            try { NetworkChange.NetworkAddressChanged += OnNetworkChanged; } catch { }
        }

        static void UnhookNetwork()
        {
            if (!_netHooked) return;
            _netHooked = false;
            try { NetworkChange.NetworkAddressChanged -= OnNetworkChanged; } catch { }
        }

        /// <summary>Сменился адрес сети (DHCP, переключение Wi-Fi/кабель): перепривязать панель к актуальным адресам LAN.</summary>
        static void OnNetworkChanged(object sender, EventArgs e)
        {
            try
            {
                if (!Running) return;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    Thread.Sleep(1500);      // дать Windows применить новые адреса
                    lock (Gate) { RebindLocked(); }
                });
            }
            catch { }
        }

        static void RebindLocked()
        {
            if (!Running) return;
            StopListeners();
            List<IPAddress> addrs = LocalAddresses();
            for (int attempt = 0; attempt < 6; attempt++)
            {
                int p = _port + attempt;
                List<TcpListener> started;
                if (!TryListen(addrs, p, out started)) continue;
                _port = p;
                LaunchThreads(started);
                Save();
                ActionLog.Add(0, Lang.S("Веб-панель: адрес сети изменился, теперь ", "Web panel: network address changed, now ") + Url());
                return;
            }
            Running = false;
            ActionLog.Add(0, Lang.S("Веб-панель остановлена: не удалось занять порт после смены сети", "Web panel stopped: could not bind a port after the network change"));
        }

        /// <summary>Запустить сервер. Пустая строка — успех, иначе причина.</summary>
        public static string Start()
        {
            lock (Gate)
            {
                EnsureLoaded();
                if (Running && _srvs.Count > 0) return "";
                List<IPAddress> addrs = LocalAddresses();
                int startPort = _port;
                for (int attempt = 0; attempt < 6; attempt++)
                {
                    int p = startPort + attempt;
                    List<TcpListener> started;
                    if (!TryListen(addrs, p, out started)) continue;
                    _port = p;
                    Running = true;
                    LaunchThreads(started);
                    HookNetwork();
                    Save();
                    ActionLog.Add(0, Lang.S("Веб-панель запущена: ", "Web panel started: ") + Url());
                    return "";
                }
                return Lang.S("Не удалось занять порт (заняты ", "Could not bind a port (busy: ") + startPort + "–" + (startPort + 5) + ").";
            }
        }

        public static void Stop()
        {
            lock (Gate)
            {
                if (!Running && _srvs.Count == 0) return;
                Running = false;
                UnhookNetwork();
                StopListeners();
                ActionLog.Add(0, Lang.S("Веб-панель остановлена", "Web panel stopped"));
            }
        }

        /// <summary>Вызывается при старте виджета: запускает сервер, если включён автозапуск.</summary>
        public static void InitOnStart()
        {
            bool auto;
            lock (Gate) { EnsureLoaded(); auto = _auto; }
            if (auto) { try { Start(); } catch (Exception ex) { ErrorLog.Write("webpanel auto", ex); } }
        }

        static bool Alive(TcpListener srv)
        {
            lock (Gate) return Running && _srvs.Contains(srv);
        }

        static void ListenLoop(TcpListener srv)
        {
            while (Alive(srv))
            {
                if (srv == null) break;
                TcpClient cl = null;
                try { cl = srv.AcceptTcpClient(); }
                catch { if (!Alive(srv)) break; Thread.Sleep(50); continue; }
                ThreadPool.QueueUserWorkItem(delegate { Handle(cl); });
            }
        }

        static void Handle(TcpClient cl)
        {
            try
            {
                cl.ReceiveTimeout = 2500;
                cl.SendTimeout = 4000;
                using (cl)
                using (NetworkStream ns = cl.GetStream())
                {
                    ns.ReadTimeout = 2500;
                    byte[] buf = new byte[8192];
                    int n = 0;
                    DateTime until = DateTime.Now.AddMilliseconds(1500);
                    while (n < buf.Length - 1 && DateTime.Now < until)
                    {
                        int r;
                        try { r = ns.Read(buf, n, buf.Length - 1 - n); } catch { break; }
                        if (r <= 0) break;
                        n += r;
                        string cur = Encoding.ASCII.GetString(buf, 0, n);
                        if (cur.IndexOf("\r\n\r\n", StringComparison.Ordinal) >= 0 || cur.IndexOf("\n\n", StringComparison.Ordinal) >= 0) break;
                    }
                    string req = Encoding.ASCII.GetString(buf, 0, n);
                    int eol = req.IndexOf('\n');
                    string line = (eol > 0 ? req.Substring(0, eol) : req).Trim();
                    string[] parts = line.Split(' ');
                    string method = parts.Length > 0 ? parts[0] : "";
                    string target = parts.Length > 1 ? parts[1] : "/";
                    if (method != "GET" && method != "HEAD")
                    {
                        Send(ns, 405, "text/plain; charset=utf-8", "Method Not Allowed", method == "HEAD");
                        return;
                    }
                    string path = target, query = "";
                    int qi = target.IndexOf('?');
                    if (qi >= 0) { path = target.Substring(0, qi); query = target.Substring(qi + 1); }
                    string tok = QueryParam(query, "t");
                    string want;
                    lock (Gate) { EnsureLoaded(); want = _token; }
                    if (!string.Equals(tok, want, StringComparison.Ordinal))
                    {
                        Send(ns, 403, "text/plain; charset=utf-8", Lang.S("Доступ только по ссылке с токеном.", "Access is only via the link with the token."), method == "HEAD");
                        return;
                    }
                    if (path == "/" || path == "/index.html")
                        Send(ns, 200, "text/html; charset=utf-8", BuildHtml(want), method == "HEAD");
                    else if (path == "/api/state")
                        Send(ns, 200, "application/json; charset=utf-8", BuildJson(), method == "HEAD");
                    else if (path == "/favicon.ico")
                        Send(ns, 204, "text/plain", "", method == "HEAD");
                    else
                        Send(ns, 404, "text/plain; charset=utf-8", "Not Found", method == "HEAD");
                }
            }
            catch (Exception ex) { ErrorLog.Write("webpanel handle", ex); }
        }

        static string QueryParam(string query, string name)
        {
            if (string.IsNullOrEmpty(query)) return "";
            foreach (string kv in query.Split('&'))
            {
                int eq = kv.IndexOf('=');
                if (eq <= 0) continue;
                if (string.Equals(kv.Substring(0, eq), name, StringComparison.OrdinalIgnoreCase))
                    return Uri.UnescapeDataString(kv.Substring(eq + 1));
            }
            return "";
        }

        static void Send(NetworkStream ns, int code, string type, string body, bool headOnly)
        {
            byte[] data = Encoding.UTF8.GetBytes(body ?? "");
            string head = "HTTP/1.1 " + code.ToString(Inv) + (code == 200 ? " OK" : code == 204 ? " No Content" : code == 403 ? " Forbidden" : code == 404 ? " Not Found" : " Error") + "\r\n"
                + "Content-Type: " + type + "\r\n"
                + "Content-Length: " + data.Length.ToString(Inv) + "\r\n"
                + "Cache-Control: no-store\r\n"
                + "X-Content-Type-Options: nosniff\r\n"
                + "Connection: close\r\n\r\n";
            byte[] hb = Encoding.ASCII.GetBytes(head);
            ns.Write(hb, 0, hb.Length);
            if (!headOnly && data.Length > 0) ns.Write(data, 0, data.Length);
            try { ns.Flush(); } catch { }
        }

        static string J(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder();
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') { }
                else if (c == '\t') sb.Append(' ');
                else if (c < 32) sb.Append(' ');
                else sb.Append(c);
            }
            return sb.ToString();
        }

        static string N(double v, string fmt) { return v.ToString(fmt, Inv); }

        public static string BuildJson()
        {
            SysStats s = Stats;
            var sb = new StringBuilder();
            sb.Append('{');
            sb.Append("\"time\":\"").Append(DateTime.Now.ToString("HH:mm:ss", Inv)).Append("\",");
            if (s != null)
            {
                sb.Append("\"cpu\":").Append(N(s.Cpu, "0.0")).Append(',');
                sb.Append("\"ram\":").Append(N(s.RamPct, "0.0")).Append(',');
                sb.Append("\"ramUsed\":").Append(N(s.RamUsedGB, "0.0")).Append(',');
                sb.Append("\"ramTotal\":").Append(N(s.RamTotalGB, "0.0")).Append(',');
                sb.Append("\"disk\":").Append(N(s.DiskPct, "0.0")).Append(',');
                sb.Append("\"hasGpu\":").Append(s.HasGpu ? "true" : "false").Append(',');
                sb.Append("\"gpu\":").Append(N(s.Gpu, "0.0")).Append(',');
                sb.Append("\"net\":").Append(N(s.NetRxMBs + s.NetTxMBs, "0.00")).Append(',');
                sb.Append("\"cpuW\":").Append(N(s.CpuPowerW, "0.0")).Append(',');
            }
            else
            {
                sb.Append("\"cpu\":0,\"ram\":0,\"ramUsed\":0,\"ramTotal\":0,\"disk\":0,\"hasGpu\":false,\"gpu\":0,\"net\":0,\"cpuW\":-1,");
            }
            sb.Append("\"verdict\":\"").Append(J(IncidentAnalyzer.LiveVerdict ?? "")).Append("\",");
            sb.Append("\"sev\":").Append(IncidentAnalyzer.LiveSev.ToString(Inv)).Append(',');

            sb.Append("\"incidents\":[");
            try
            {
                List<Incident> incs = IncidentAnalyzer.Recent(5);
                int k = 0;
                foreach (Incident inc in incs)
                {
                    if (k++ > 0) sb.Append(',');
                    sb.Append("{\"time\":\"").Append(inc.Start.ToString("HH:mm", Inv)).Append("\",\"sev\":").Append(inc.Severity.ToString(Inv))
                      .Append(",\"active\":").Append(inc.Active ? "true" : "false")
                      .Append(",\"text\":\"").Append(J(inc.Verdict)).Append("\"}");
                }
            }
            catch { }
            sb.Append("],\"alerts\":[");
            try
            {
                List<AlertEntry> al = AlertLog.Recent(8);
                for (int i = al.Count - 1, k = 0; i >= 0; i--, k++)
                {
                    if (k > 0) sb.Append(',');
                    sb.Append("{\"time\":\"").Append(al[i].Time.ToString("HH:mm:ss", Inv)).Append("\",\"level\":").Append(al[i].Level.ToString(Inv))
                      .Append(",\"text\":\"").Append(J(al[i].Text)).Append("\"}");
                }
            }
            catch { }
            sb.Append("],\"procs\":[");
            try
            {
                ProcSnap snap = BlackBox.LastProcSnap();
                if (snap != null && snap.Top != null)
                {
                    var list = new List<ProcPoint>(snap.Top);
                    list.Sort(delegate(ProcPoint a, ProcPoint b) { return b.Cpu.CompareTo(a.Cpu); });
                    int k = 0;
                    foreach (ProcPoint pp in list)
                    {
                        if (k >= 7) break;
                        if (k++ > 0) sb.Append(',');
                        sb.Append("{\"name\":\"").Append(J(pp.Name)).Append("\",\"cpu\":").Append(N(pp.Cpu, "0.0"))
                          .Append(",\"ram\":").Append(N(pp.RamMb, "0")).Append('}');
                    }
                }
            }
            catch { }
            sb.Append("]}");
            return sb.ToString();
        }

        public static string BuildHtml(string token)
        {
            string tk = J(token);
            return "<!DOCTYPE html><html lang=\"ru\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">"
                + "<title>SysWidget — панель ПК</title><style>"
                + "body{margin:0;background:#0b0f0c;color:#d7f5dc;font:14px/1.4 Consolas,monospace}"
                + "header{padding:10px 14px;border-bottom:1px solid #1f3324;display:flex;justify-content:space-between;align-items:center}"
                + "h1{font-size:15px;margin:0;color:#7dffa0;letter-spacing:1px}main{padding:12px 14px;max-width:760px;margin:0 auto}"
                + ".card{border:1px solid #1f3324;border-radius:4px;padding:10px 12px;margin-bottom:10px;background:#0f1511}"
                + ".bar{height:10px;background:#16241a;border-radius:2px;overflow:hidden;margin:4px 0 8px}"
                + ".fill{height:100%;background:#4dff7a}.warn{background:#ffb347}.crit{background:#ff5a5a}"
                + ".row{display:flex;justify-content:space-between}.dim{color:#7d9984}.small{font-size:12px}"
                + "table{width:100%;border-collapse:collapse}td{padding:2px 0;border-bottom:1px solid #16241a}"
                + ".inc{color:#ffb347}.inc2{color:#ff5a5a}.ok{color:#7dffa0}"
                + "</style></head><body><header><h1>SYSDESK // ПАНЕЛЬ</h1><span class=\"dim small\" id=\"ts\"></span></header><main>"
                + "<div class=\"card\"><div class=\"row\"><b>ЦП</b><span id=\"vcpu\"></span></div><div class=\"bar\"><div class=\"fill\" id=\"bcpu\"></div></div>"
                + "<div class=\"row\"><b>ОЗУ</b><span id=\"vram\"></span></div><div class=\"bar\"><div class=\"fill\" id=\"bram\"></div></div>"
                + "<div class=\"row\"><b>Диск</b><span id=\"vdisk\"></span></div><div class=\"bar\"><div class=\"fill\" id=\"bdisk\"></div></div>"
                + "<div class=\"row\"><b>ГП</b><span id=\"vgpu\"></span></div><div class=\"bar\"><div class=\"fill\" id=\"bgpu\"></div></div>"
                + "<div class=\"row small\"><span>Сеть</span><span id=\"vnet\"></span></div></div>"
                + "<div class=\"card\"><div id=\"verdict\" class=\"dim\">Загрузка…</div></div>"
                + "<div class=\"card\"><b class=\"small\">ТОП ПРОЦЕССОВ</b><table id=\"procs\"></table></div>"
                + "<div class=\"card\"><b class=\"small\">ИНЦИДЕНТЫ</b><div id=\"inc\" class=\"small\"></div></div>"
                + "<div class=\"card\"><b class=\"small\">ТРЕВОГИ</b><div id=\"alerts\" class=\"small\"></div></div>"
                + "<div class=\"dim small\">Только просмотр · локальная сеть · SysWidget</div></main>"
                + "<script>var T='" + tk + "';"
                + "function set(id,v){document.getElementById(id).textContent=v}"
                + "function bar(id,v){var e=document.getElementById(id);e.style.width=Math.max(0,Math.min(100,v))+'%';e.className='fill'+(v>=90?' crit':v>=70?' warn':'')}"
                + "function esc(s){return String(s).replace(/[<>&]/g,function(c){return c==='<'?'&lt;':c==='>'?'&gt;':'&amp;'})}"
                + "function tick(){fetch('/api/state?t='+T,{cache:'no-store'}).then(function(r){return r.json()}).then(function(d){"
                + "set('ts',d.time);set('vcpu',d.cpu.toFixed(1)+'%');bar('bcpu',d.cpu);"
                + "set('vram',d.ram.toFixed(1)+'% ('+d.ramUsed.toFixed(1)+' / '+d.ramTotal.toFixed(1)+' ГБ)');bar('bram',d.ram);"
                + "set('vdisk',d.disk.toFixed(1)+'%');bar('bdisk',d.disk);"
                + "set('vgpu',d.hasGpu?d.gpu.toFixed(1)+'%':'нет данных');bar('bgpu',d.hasGpu?d.gpu:0);"
                + "set('vnet',d.net.toFixed(2)+' МБ/с');"
                + "var v=document.getElementById('verdict');v.textContent=d.verdict||'—';v.className=d.sev>=2?'inc2':d.sev==1?'inc':'ok';"
                + "var p='';for(var i=0;i<d.procs.length;i++){var x=d.procs[i];p+='<tr><td>'+esc(x.name)+'</td><td style=\"text-align:right\">'+x.cpu.toFixed(1)+'%</td><td style=\"text-align:right\">'+x.ram.toFixed(0)+' МБ</td></tr>'}"
                + "document.getElementById('procs').innerHTML=p||'<tr><td class=dim>нет данных</td></tr>';"
                + "var inc='';for(var j=0;j<d.incidents.length;j++){var n=d.incidents[j];inc+='<div class=\"'+(n.sev>=2?'inc2':n.sev==1?'inc':'')+'\">'+n.time+' · '+esc(n.text)+'</div>'}"
                + "document.getElementById('inc').innerHTML=inc||'<span class=dim>инцидентов нет</span>';"
                + "var al='';for(var k=0;k<d.alerts.length;k++){var a=d.alerts[k];al+='<div>'+a.time+' · '+esc(a.text)+'</div>'}"
                + "document.getElementById('alerts').innerHTML=al||'<span class=dim>тревог нет</span>';"
                + "}).catch(function(e){set('verdict','Нет связи с SysWidget…')})}"
                + "tick();setInterval(tick,2000);</script></body></html>";
        }
    }
}
