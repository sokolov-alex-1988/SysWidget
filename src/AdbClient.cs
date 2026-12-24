// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace SysWidget
{
    /// <summary>Одно Android-устройство в том виде, как его видит adb.</summary>
    public sealed class AdbDevice
    {
        public string Serial = "", State = "", Model = "", Product = "", Transport = "";

        /// <summary>Понятное имя: модель, иначе продукт, иначе адрес.</summary>
        public string Title
        {
            get
            {
                if (Model.Length > 0) return Model;
                if (Product.Length > 0) return Product;
                return Serial;
            }
        }

        /// <summary>Устройство доступно для команд.</summary>
        public bool Online { get { return State == "device"; } }
    }

    /// <summary>
    /// Запуск adb.exe и разбор ответов. Сервер поднимается на своём порту
    /// (5038), чтобы не конфликтовать с Android Studio и другими adb:
    /// порт по умолчанию 5037 у них остаётся свободным.
    /// </summary>
    public static class AdbClient
    {
        /// <summary>Порт локального сервера adb, которым пользуется SysWidget.</summary>
        public const int ServerPort = 5038;

        const int DefaultTimeout = 30000;

        /// <summary>Выполнить команду adb; вернуть объединённый вывод (stdout+stderr).</summary>
        public static string Run(string args, out int exitCode)
        {
            return Run(args, DefaultTimeout, out exitCode);
        }

        /// <summary>Выполнить команду adb с ограничением времени.</summary>
        public static string Run(string args, int timeoutMs, out int exitCode)
        {
            exitCode = -1;
            if (!AdbBoot.IsReady) return "";

            var output = new StringBuilder();
            try
            {
                var psi = new ProcessStartInfo(AdbBoot.Exe, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                psi.EnvironmentVariables["ANDROID_ADB_SERVER_PORT"] =
                    ServerPort.ToString(CultureInfo.InvariantCulture);

                using (var p = new Process())
                {
                    p.StartInfo = psi;
                    p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (e.Data != null) lock (output) output.AppendLine(e.Data);
                    };
                    p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (e.Data != null) lock (output) output.AppendLine(e.Data);
                    };
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();

                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        try { p.WaitForExit(3000); } catch { }
                        lock (output) output.AppendLine("TIMEOUT");
                        exitCode = -1;
                    }
                    else
                    {
                        p.WaitForExit();            // дождаться асинхронного чтения вывода
                        exitCode = p.ExitCode;
                    }
                }
            }
            catch (Exception ex)
            {
                ErrorLog.Write("adb run: " + args, ex);
            }

            lock (output) return output.ToString().Trim();
        }

        /// <summary>Убедиться, что сервер adb запущен на нашем порту.</summary>
        public static bool StartServer(out string output)
        {
            int code;
            output = Run("start-server", 60000, out code);
            return code == 0;
        }

        /// <summary>Остановить наш сервер adb (нужно перед заменой файлов).</summary>
        public static void StopServer()
        {
            int code;
            Run("kill-server", 15000, out code);
        }

        /// <summary>Перезапустить сервер: сбрасывает зависшее состояние после сбоя протокола.</summary>
        public static string RestartServer(out string output)
        {
            int code;
            Run("kill-server", 15000, out code);
            output = Run("start-server", 60000, out code);
            return output;
        }

        /// <summary>Список устройств: подключённые и те, что в состоянии offline/unauthorized.</summary>
        public static List<AdbDevice> Devices(out string error)
        {
            error = "";
            var list = new List<AdbDevice>();
            int code;
            string outp = Run("devices -l", out code);
            if (outp.Length == 0)
            {
                error = Lang.S("adb не ответил", "adb did not respond");
                return list;
            }
            string[] lines = outp.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase)) continue;
                if (line.StartsWith("*", StringComparison.Ordinal)) continue;
                if (line.StartsWith("adb:", StringComparison.OrdinalIgnoreCase)) continue;   // сообщения сервера

                string[] parts = line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) continue;

                var d = new AdbDevice();
                d.Serial = parts[0];
                d.State = parts[1];
                for (int i = 2; i < parts.Length; i++)
                {
                    string p = parts[i];
                    int c = p.IndexOf(':');
                    if (c <= 0 || c >= p.Length - 1) continue;
                    string key = p.Substring(0, c), val = p.Substring(c + 1);
                    if (key == "model") d.Model = val.Replace('_', ' ');
                    else if (key == "product") d.Product = val.Replace('_', ' ');
                    else if (key == "transport_id") d.Transport = val;
                }
                list.Add(d);
            }
            return list;
        }

        /// <summary>
        /// Подключиться по адресу. Если порт не указан, берём 5555 — обычный
        /// порт сетевой отладки на Android TV и приставках.
        /// </summary>
        public static string Connect(string hostPort, out int code)
        {
            return Connect(hostPort, 30000, out code);
        }

        /// <summary>Подключиться с ограничением времени (недоступный адрес не должен вешать интерфейс).</summary>
        public static string Connect(string hostPort, int timeoutMs, out int code)
        {
            return Run("connect " + Normalize(hostPort), timeoutMs, out code);
        }

        /// <summary>
        /// Сопряжение с телефоном Android 11+ по коду: adb pair ip:порт код.
        /// Порт здесь — из окна «Сопряжение по коду», он не 5555, поэтому адрес
        /// не дополняется и должен быть указан полностью.
        /// </summary>
        public static string Pair(string hostPort, string code, int timeoutMs, out int codeExit)
        {
            string target = (hostPort ?? "").Trim();
            string c = (code ?? "").Trim();
            return Run("pair " + target + " " + c, timeoutMs, out codeExit);
        }

        /// <summary>Отключиться от устройства (сам телефон/ТВ при этом не меняется).</summary>
        public static string Disconnect(string hostPort, out int code)
        {
            return Run("disconnect " + Normalize(hostPort), 15000, out code);
        }

        /// <summary>Выполнить shell-команду на устройстве.</summary>
        public static string Shell(string serial, string command, out int code)
        {
            return Run("-s " + Quote(serial) + " shell " + command, DefaultTimeout, out code);
        }

        /// <summary>Выполнить shell-команду с ограничением времени (чтобы отключённое устройство не вешало вкладку).</summary>
        public static string Shell(string serial, string command, int timeoutMs, out int code)
        {
            return Run("-s " + Quote(serial) + " shell " + command, timeoutMs, out code);
        }

        /// <summary>Дополнить адрес портом 5555, если его нет.</summary>
        public static string Normalize(string hostPort)
        {
            string s = (hostPort ?? "").Trim();
            if (s.Length == 0) return s;
            if (s.IndexOf(':') < 0) return s + ":5555";
            return s;
        }

        static string Quote(string s)
        {
            if (s == null) return "\"\"";
            if (s.Length == 0) return "\"\"";
            if (s.IndexOf(' ') < 0 && s.IndexOf('\t') < 0) return s;
            return "\"" + s.Replace("\"", "\\\"") + "\"";
        }
    }
}
