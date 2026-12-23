// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace SysWidget
{
    /// <summary>Схема электропитания Windows: идентификатор и название.</summary>
    public sealed class PowerScheme
    {
        public Guid Id;
        public string Name = "";
    }

    /// <summary>
    /// Планы электропитания Windows: список, текущий, переключение и подсказка «ЦП ограничен».
    /// Всё через powrprof.dll, без запуска powercfg и без прав администратора (план переключается
    /// для текущего пользователя). Единственное исключение — добавление плана «Высокая
    /// производительность», которого нет на многих ноутбуках: оно копирует встроенную схему.
    /// </summary>
    public static class PowerPlan
    {
        public static readonly Guid HighPerfId = new Guid("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
        public static readonly Guid SaverId = new Guid("a1841308-3541-4fab-bc81-f71556f20b4a");
        static readonly Guid SubProcessor = new Guid("54533251-82be-4824-96c1-47b60b740d00");
        static readonly Guid SetMaxProc = new Guid("bc5038f7-23e0-4960-96da-33abaf5935ec");

        [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr root, out IntPtr scheme);
        [DllImport("powrprof.dll")] static extern uint PowerSetActiveScheme(IntPtr root, ref Guid scheme);
        [DllImport("powrprof.dll")] static extern uint PowerEnumerate(IntPtr root, IntPtr scheme, IntPtr sub, uint flags, uint index, IntPtr buffer, ref uint size);
        [DllImport("powrprof.dll")] static extern uint PowerReadFriendlyName(IntPtr root, ref Guid scheme, IntPtr sub, IntPtr setting, IntPtr buffer, ref uint size);
        [DllImport("powrprof.dll")] static extern uint PowerReadACValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, out uint value);
        [DllImport("powrprof.dll")] static extern uint PowerReadDCValueIndex(IntPtr root, ref Guid scheme, ref Guid sub, ref Guid setting, out uint value);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
        [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out SystemPowerStatus s);

        [StructLayout(LayoutKind.Sequential)]
        struct SystemPowerStatus
        {
            public byte AcLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
            public uint BatteryLifeTime, BatteryFullLifeTime;
        }

        /// <summary>Работает ли ПК от сети (у настольного ПК всегда да).</summary>
        public static bool OnAc()
        {
            SystemPowerStatus s;
            return !GetSystemPowerStatus(out s) || s.AcLineStatus != 0;
        }

        /// <summary>Идентификатор текущего плана; Guid.Empty, если прочитать не удалось.</summary>
        public static Guid Active()
        {
            IntPtr p;
            if (PowerGetActiveScheme(IntPtr.Zero, out p) != 0 || p == IntPtr.Zero) return Guid.Empty;
            try { return (Guid)Marshal.PtrToStructure(p, typeof(Guid)); }
            finally { LocalFree(p); }
        }

        static string NameOf(Guid id)
        {
            uint size = 0;
            PowerReadFriendlyName(IntPtr.Zero, ref id, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ref size);
            if (size == 0 || size > 4096) return id.ToString();
            IntPtr buf = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PowerReadFriendlyName(IntPtr.Zero, ref id, IntPtr.Zero, IntPtr.Zero, buf, ref size) != 0) return id.ToString();
                string s = Marshal.PtrToStringUni(buf);
                return string.IsNullOrEmpty(s) ? id.ToString() : s;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        /// <summary>Все планы, которые есть в системе.</summary>
        public static List<PowerScheme> List()
        {
            var res = new List<PowerScheme>();
            IntPtr buf = Marshal.AllocHGlobal(16);
            try
            {
                for (uint i = 0; i < 32; i++)
                {
                    uint size = 16;
                    if (PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 16, i, buf, ref size) != 0) break;
                    var g = (Guid)Marshal.PtrToStructure(buf, typeof(Guid));
                    res.Add(new PowerScheme { Id = g, Name = NameOf(g) });
                }
            }
            catch (Exception ex) { ErrorLog.Write("power list", ex); }
            finally { Marshal.FreeHGlobal(buf); }
            return res;
        }

        public static bool Set(Guid id)
        {
            try { return PowerSetActiveScheme(IntPtr.Zero, ref id) == 0; }
            catch (Exception ex) { ErrorLog.Write("power set", ex); return false; }
        }

        /// <summary>
        /// Добавить план «Высокая производительность» как копию встроенной схемы и сделать его текущим.
        /// Возвращает пустую строку или текст ошибки.
        /// </summary>
        public static string AddHighPerformance()
        {
            try
            {
                var psi = new ProcessStartInfo("powercfg.exe", "-duplicatescheme " + HighPerfId.ToString());
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    string e = p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(8000)) { try { p.Kill(); } catch { } return "powercfg: timeout"; }
                    if (p.ExitCode != 0) return (e.Length > 0 ? e : o).Trim();
                    // «GUID схемы питания: xxxxxxxx-....  (Высокая производительность)»
                    int i = o.IndexOf(':');
                    Guid g;
                    if (i >= 0 && o.Length >= i + 38 && Guid.TryParse(o.Substring(i + 1, 37).Trim(), out g)) Set(g);
                }
                return "";
            }
            catch (Exception ex) { ErrorLog.Write("power add", ex); return ex.Message; }
        }

        /// <summary>Есть ли в системе схема «Высокая производительность» (своя копия или встроенная).</summary>
        public static bool HasHighPerf(List<PowerScheme> list)
        {
            foreach (PowerScheme s in list)
            {
                if (s.Id == HighPerfId) return true;
                string n = s.Name.ToLowerInvariant();
                if (n.Contains("performance") || n.Contains("производительност") || n.Contains("ultimate")) return true;      // и свои схемы производителя: «Performance (AC)»
            }
            return false;
        }

        /// <summary>
        /// Подсказка по текущему плану: пустая строка, если ЦП не ограничен. warn = true, когда стоит
        /// переключить план. Верхний предел состояния процессора читаем для текущего источника (сеть или батарея).
        /// </summary>
        public static string Hint(Guid active, out bool warn)
        {
            warn = false;
            if (active == Guid.Empty) return "";
            try
            {
                Guid sub = SubProcessor, set = SetMaxProc, id = active;
                uint v;
                bool ac = OnAc();
                uint rc = ac ? PowerReadACValueIndex(IntPtr.Zero, ref id, ref sub, ref set, out v)
                             : PowerReadDCValueIndex(IntPtr.Zero, ref id, ref sub, ref set, out v);
                if (rc == 0 && v < 100)
                {
                    warn = true;
                    return Lang.S("ЦП ограничен до " + v + " %", "CPU limited to " + v + " %");
                }
                if (active == SaverId && ac)
                {
                    warn = true;
                    return Lang.S("экономия энергии, ЦП работает медленнее", "power saver: the CPU runs slower");
                }
                if (active == SaverId) return Lang.S("экономия: дольше от батареи", "saver: longer battery life");
            }
            catch (Exception ex) { ErrorLog.Write("power hint", ex); }
            return "";
        }

        /// <summary>Короткое название плана для кнопки.</summary>
        public static string ShortName(List<PowerScheme> list, Guid active)
        {
            foreach (PowerScheme s in list) if (s.Id == active) return s.Name;
            return active == Guid.Empty ? "—" : active.ToString().Substring(0, 8);
        }
    }
}
