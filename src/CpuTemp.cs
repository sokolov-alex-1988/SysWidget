// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (c) 2026 Aleksey Sokolov
// SysWidget - https://github.com/sokolov-alex-1988/SysWidget

using System;
using System.Management;
using System.Threading;

namespace SysWidget
{
    /// <summary>
    /// Температура процессора (термальная зона ACPI, root\WMI → MSAcpi_ThermalZoneTemperature) для строки
    /// частоты/ватт в панели ЦП. Без драйверов Windows отдаёт обычно одну температуру пакета,
    /// а не каждое ядро; если прошивка её не сообщает — возвращается −1, и температура просто не показывается.
    /// Читается в фоне раз в 10 секунд: WMI-запрос не должен тормозить обновление окна.
    /// </summary>
    public static class CpuTemp
    {
        static volatile int _cached = -1;
        static DateTime _at = DateTime.MinValue;
        static int _busy;

        /// <summary>Последняя известная температура, °C; −1 — нет данных (WMI ещё не ответил или не поддерживает).</summary>
        public static int Cached()
        {
            if ((DateTime.Now - _at).TotalSeconds > 10 && Interlocked.CompareExchange(ref _busy, 1, 0) == 0)
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        int t = Read();
                        if (t > 0) _cached = t;
                        _at = DateTime.Now;
                    }
                    catch { }
                    finally { Interlocked.Exchange(ref _busy, 0); }
                });
            }
            return _cached;
        }

        static int Read()
        {
            int best = -1;
            try
            {
                using (var s = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature"))
                using (ManagementObjectCollection found = s.Get())
                {
                    foreach (ManagementBaseObject o in found)
                    {
                        try
                        {
                            object v = o["CurrentTemperature"];
                            if (v == null) continue;
                            double t = Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture) / 10.0 - 273.15;
                            if (t > 1 && t < 125)
                            {
                                int r = (int)Math.Round(t);
                                if (r > best) best = r;
                            }
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return best;
        }
    }
}
