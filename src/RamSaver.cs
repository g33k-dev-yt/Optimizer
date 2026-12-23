using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Optimizer
{
    /// <summary>
    /// RAM SAVER: gives memory back to the apps you are actually using. It trims the working set of
    /// background processes (Windows pages them back in on demand, nothing is closed or lost) and
    /// purges the standby list (cached file data the memory manager would drop anyway under pressure).
    /// Nothing is changed permanently, so nothing needs to be restored on exit.
    /// </summary>
    public static class RamSaver
    {
        public const int MinThreshold = 60;
        public const int MaxThreshold = 90;
        public const int DefaultThreshold = 75;
        public const int AutoCooldownSeconds = 60;
        public const long MinWorkingSetBytes = 24L * 1024 * 1024;

        const uint PROCESS_SET_QUOTA = 0x0100;
        const uint PROCESS_QUERY_INFORMATION = 0x0400;
        const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        const uint TOKEN_ADJUST_PRIVILEGES = 0x0020;
        const uint TOKEN_QUERY = 0x0008;
        const int SE_PRIVILEGE_ENABLED = 0x00000002;
        const int SystemMemoryListInformation = 0x50;
        const int MemoryPurgeStandbyList = 4;

        [StructLayout(LayoutKind.Sequential)]
        struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct LUID_AND_ATTRIBUTES
        {
            public long Luid;
            public int Attributes;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct TOKEN_PRIVILEGES
        {
            public int PrivilegeCount;
            public LUID_AND_ATTRIBUTES Privilege;
        }

        [DllImport("psapi.dll", SetLastError = true)]
        static extern bool EmptyWorkingSet(IntPtr hProcess);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr h);

        [DllImport("kernel32.dll")]
        static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        [DllImport("ntdll.dll")]
        static extern int NtSetSystemInformation(int infoClass, ref int info, int length);

        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool LookupPrivilegeValue(string system, string name, out long luid);

        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TOKEN_PRIVILEGES newState, int bufferLength, IntPtr prev, IntPtr retLen);

        // processes that must never be touched: core Windows, memory compression, the compositor, audio
        static readonly string[] ProtectedNames = new string[]
        {
            "system", "idle", "registry", "memcompression", "smss", "csrss", "wininit", "services",
            "lsass", "winlogon", "fontdrvhost", "dwm", "audiodg"
        };

        public static int ClampThreshold(int value)
        {
            if (value < MinThreshold) return MinThreshold;
            if (value > MaxThreshold) return MaxThreshold;
            return value;
        }

        public static bool IsProtectedName(string name)
        {
            string n = (name ?? "").Trim().ToLowerInvariant();
            for (int i = 0; i < ProtectedNames.Length; i++) if (ProtectedNames[i] == n) return true;
            return false;
        }

        /// <summary>
        /// True when a process may be trimmed: real user process, not Optimizer itself, not the app in
        /// front, not a protected Windows process, and holding enough memory to be worth the page-in.
        /// </summary>
        public static bool IsCandidate(int pid, string name, long workingSetBytes, int ownPid, int foregroundPid)
        {
            if (pid <= 4) return false;
            if (pid == ownPid || pid == foregroundPid) return false;
            if (workingSetBytes < MinWorkingSetBytes) return false;
            return !IsProtectedName(name);
        }

        /// <summary>
        /// Auto mode decision: switched on, memory use at or past the threshold, and the cooldown since
        /// the previous cleanup has passed.
        /// </summary>
        public static bool ShouldAutoFree(double memPercent, bool autoEnabled, int threshold, double secondsSinceLastFree)
        {
            if (!autoEnabled) return false;
            if (double.IsNaN(memPercent) || memPercent <= 0) return false;
            if (memPercent + 0.0001 < ClampThreshold(threshold)) return false;
            return secondsSinceLastFree >= AutoCooldownSeconds;
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes <= 0) return "0 MB";
            double gb = bytes / 1073741824.0;
            if (gb >= 1.0) return gb.ToString("0.0", CultureInfo.InvariantCulture) + " GB";
            double mb = bytes / 1048576.0;
            if (mb >= 1.0) return Math.Round(mb).ToString("0", CultureInfo.InvariantCulture) + " MB";
            return Math.Round(bytes / 1024.0).ToString("0", CultureInfo.InvariantCulture) + " KB";
        }

        static ulong UsedMemory()
        {
            MEMORYSTATUSEX m = new MEMORYSTATUSEX();
            m.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            if (GlobalMemoryStatusEx(ref m)) return m.ullTotalPhys > m.ullAvailPhys ? m.ullTotalPhys - m.ullAvailPhys : 0;
            return 0;
        }

        static bool EnablePrivilege(string name)
        {
            IntPtr token = IntPtr.Zero;
            try
            {
                if (!OpenProcessToken(GetCurrentProcess(), TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, out token)) return false;
                long luid;
                if (!LookupPrivilegeValue(null, name, out luid)) return false;
                TOKEN_PRIVILEGES tp = new TOKEN_PRIVILEGES();
                tp.PrivilegeCount = 1;
                tp.Privilege.Luid = luid;
                tp.Privilege.Attributes = SE_PRIVILEGE_ENABLED;
                AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
                return Marshal.GetLastWin32Error() == 0;
            }
            catch { return false; }
            finally { if (token != IntPtr.Zero) CloseHandle(token); }
        }

        /// <summary>Drops cached file data from the standby list (SeProfileSingleProcessPrivilege needed).</summary>
        public static bool PurgeStandbyList()
        {
            try
            {
                if (!EnablePrivilege("SeProfileSingleProcessPrivilege")) return false;
                int cmd = MemoryPurgeStandbyList;
                return NtSetSystemInformation(SystemMemoryListInformation, ref cmd, sizeof(int)) == 0;
            }
            catch { return false; }
        }

        /// <summary>Trims one process's working set. The process keeps running; Windows pages its memory back in on demand.</summary>
        public static bool TrimProcess(int pid)
        {
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_SET_QUOTA, false, pid);
            if (h == IntPtr.Zero) h = OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_SET_QUOTA, false, pid);
            if (h == IntPtr.Zero) return false;
            try { return EmptyWorkingSet(h); }
            catch { return false; }
            finally { CloseHandle(h); }
        }

        /// <summary>
        /// Frees memory: trims every eligible background process, then purges the standby list.
        /// Returns the number of bytes freed (memory in use before minus after).
        /// </summary>
        public static long Free(int foregroundPid, out int trimmed, out bool standbyPurged)
        {
            trimmed = 0;
            standbyPurged = false;
            ulong before = UsedMemory();
            int ownPid = 0;
            try { ownPid = Process.GetCurrentProcess().Id; } catch { }

            Process[] procs;
            try { procs = Process.GetProcesses(); }
            catch { procs = new Process[0]; }
            for (int i = 0; i < procs.Length; i++)
            {
                Process p = procs[i];
                if (p == null) continue;
                try
                {
                    int pid = p.Id;
                    long ws;
                    try { ws = p.WorkingSet64; } catch { continue; }
                    string name;
                    try { name = p.ProcessName; } catch { continue; }
                    if (!IsCandidate(pid, name, ws, ownPid, foregroundPid)) continue;
                    if (TrimProcess(pid)) trimmed++;
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }

            standbyPurged = PurgeStandbyList();
            ulong after = UsedMemory();
            return after < before ? (long)(before - after) : 0;
        }
    }
}
