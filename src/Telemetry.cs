using System;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace Optimizer
{
    /// <summary>Lightweight, locale-independent system sampling (no performance counters).</summary>
    public sealed class Telemetry
    {
        ulong prevIdle, prevKernel, prevUser;
        bool hasPrev;

        public double CpuPercent { get; private set; }
        public ulong MemTotal { get; private set; }
        public ulong MemUsed { get; private set; }
        public double MemPercent { get; private set; }
        public ulong CommitTotal { get; private set; }
        public ulong CommitUsed { get; private set; }
        public double CommitPercent { get; private set; }

        public static bool IsAdmin()
        {
            try
            {
                WindowsIdentity id = WindowsIdentity.GetCurrent();
                WindowsPrincipal p = new WindowsPrincipal(id);
                return p.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        public void Sample()
        {
            Native.FILETIME i, k, u;
            if (Native.GetSystemTimes(out i, out k, out u))
            {
                ulong idle = ((ulong)i.High << 32) | i.Low;
                ulong kernel = ((ulong)k.High << 32) | k.Low;
                ulong user = ((ulong)u.High << 32) | u.Low;
                if (hasPrev)
                {
                    ulong dIdle = idle - prevIdle;
                    ulong dKernel = kernel - prevKernel;
                    ulong dUser = user - prevUser;
                    ulong total = dKernel + dUser; // kernel time includes idle time
                    if (total > 0)
                    {
                        ulong busy = total - Math.Min(dIdle, total);
                        double pct = (double)busy / (double)total * 100.0;
                        if (pct < 0) pct = 0;
                        if (pct > 100) pct = 100;
                        CpuPercent = pct;
                    }
                }
                prevIdle = idle; prevKernel = kernel; prevUser = user; hasPrev = true;
            }

            Native.MEMORYSTATUSEX m = new Native.MEMORYSTATUSEX();
            m.dwLength = (uint)Marshal.SizeOf(typeof(Native.MEMORYSTATUSEX));
            if (Native.GlobalMemoryStatusEx(ref m))
            {
                MemTotal = m.ullTotalPhys;
                MemUsed = m.ullTotalPhys - m.ullAvailPhys;
                MemPercent = MemTotal > 0 ? (double)MemUsed / (double)MemTotal * 100.0 : 0;
                // ullTotalPageFile is the commit limit (RAM + page file); the difference is the commit charge
                CommitTotal = m.ullTotalPageFile;
                CommitUsed = m.ullTotalPageFile > m.ullAvailPageFile ? m.ullTotalPageFile - m.ullAvailPageFile : 0;
                CommitPercent = CommitTotal > 0 ? Math.Min(100.0, (double)CommitUsed / (double)CommitTotal * 100.0) : 0;
            }
        }

        public sealed class ForegroundInfo
        {
            public int Pid;
            public string Name = "";
            public string Title = "";
            public uint PriorityClass;
            public string PriorityName = "";
        }

        public static ForegroundInfo GetForeground()
        {
            ForegroundInfo f = new ForegroundInfo();
            try
            {
                IntPtr hwnd = Native.GetForegroundWindow();
                if (hwnd == IntPtr.Zero) return f;
                uint pid;
                Native.GetWindowThreadProcessId(hwnd, out pid);
                if (pid == 0) return f;
                f.Pid = (int)pid;

                StringBuilder sb = new StringBuilder(512);
                if (Native.GetWindowText(hwnd, sb, sb.Capacity) > 0) f.Title = sb.ToString();

                try
                {
                    Process p = Process.GetProcessById((int)pid);
                    f.Name = p.ProcessName;
                }
                catch { f.Name = "pid " + pid; }

                IntPtr h = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, (int)pid);
                if (h != IntPtr.Zero)
                {
                    f.PriorityClass = Native.GetPriorityClass(h);
                    f.PriorityName = Native.PriorityName(f.PriorityClass);
                    Native.CloseHandle(h);
                }
            }
            catch { }
            return f;
        }
    }

    /// <summary>
    /// CPU temperature reader. Tries LibreHardwareMonitor / OpenHardwareMonitor WMI namespaces first
    /// (if the user has them installed), then the ACPI thermal zone (needs elevation on most systems).
    /// All calls are blocking - use from a background thread.
    /// </summary>
    public sealed class TempReader
    {
        int lastGoodSource; // 0 = none yet, 1 = ohm, 2 = acpi
        public bool AccessDenied { get; private set; }

        public double Read()
        {
            // 1. hardware monitor WMI namespaces (best accuracy if present)
            if (lastGoodSource != 2)
            {
                double v;
                if (TryHardwareMonitor("root\\LibreHardwareMonitor", out v) ||
                    TryHardwareMonitor("root\\OpenHardwareMonitor", out v))
                {
                    if (v >= 15 && v <= 115) { lastGoodSource = 1; return v; }
                }
            }

            // 2. ACPI thermal zone
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("root\\WMI",
                    "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature"))
                using (ManagementObjectCollection col = s.Get())
                {
                    double best = double.NaN;
                    foreach (ManagementBaseObject mo in col)
                    {
                        try
                        {
                            object o = mo["CurrentTemperature"];
                            if (o == null) continue;
                            double deciKelvin = Convert.ToDouble(o);
                            double c = deciKelvin / 10.0 - 273.15;
                            if (c >= 15 && c <= 115 && (double.IsNaN(best) || c > best)) best = c;
                        }
                        catch { }
                        finally { mo.Dispose(); }
                    }
                    if (!double.IsNaN(best)) { lastGoodSource = 2; AccessDenied = false; return best; }
                }
            }
            catch (UnauthorizedAccessException)
            {
                AccessDenied = true;
            }
            catch (ManagementException)
            {
                // access denied surfaces as ManagementException on some builds
                if (!Telemetry.IsAdmin()) AccessDenied = true;
            }
            catch { }

            return double.NaN;
        }

        bool TryHardwareMonitor(string ns, out double value)
        {
            value = double.NaN;
            try
            {
                ManagementScope scope = new ManagementScope(ns);
                scope.Connect();
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(scope,
                    new ObjectQuery("SELECT Name, Value FROM Sensor WHERE SensorType='Temperature'")))
                using (ManagementObjectCollection col = s.Get())
                {
                    double bestAll = double.NaN;
                    double bestCpu = double.NaN;
                    foreach (ManagementBaseObject mo in col)
                    {
                        try
                        {
                            object o = mo["Value"];
                            if (o == null) continue;
                            double c = Convert.ToDouble(o);
                            if (c < 15 || c > 115) continue;
                            string name = Convert.ToString(mo["Name"] ?? "");
                            bool isCpu = name.IndexOf("CPU", StringComparison.OrdinalIgnoreCase) >= 0
                                      || name.IndexOf("Core", StringComparison.OrdinalIgnoreCase) >= 0
                                      || name.IndexOf("Package", StringComparison.OrdinalIgnoreCase) >= 0
                                      || name.IndexOf("Tctl", StringComparison.OrdinalIgnoreCase) >= 0
                                      || name.IndexOf("Tdie", StringComparison.OrdinalIgnoreCase) >= 0
                                      || name.IndexOf("CCD", StringComparison.OrdinalIgnoreCase) >= 0;
                            if (isCpu && (double.IsNaN(bestCpu) || c > bestCpu)) bestCpu = c;
                            if (double.IsNaN(bestAll) || c > bestAll) bestAll = c;
                        }
                        catch { }
                        finally { mo.Dispose(); }
                    }
                    double best = !double.IsNaN(bestCpu) ? bestCpu : bestAll;
                    if (!double.IsNaN(best)) { value = best; return true; }
                }
            }
            catch { }
            return false;
        }
    }
}
