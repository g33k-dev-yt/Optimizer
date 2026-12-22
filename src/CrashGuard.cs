using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Optimizer
{
    /// <summary>One health reading taken every second and kept in the crash guard history.</summary>
    public sealed class CrashGuardSample
    {
        public DateTime Time;
        public double CpuPercent;
        public double MemPercent;
        public ulong MemUsed;
        public ulong MemTotal;
        public ulong CommitUsed;
        public ulong CommitTotal;
        public double TempC = double.NaN;
        public bool Throttled;
        public int ProcessCount;

        public double CommitPercent
        {
            get { return CommitTotal > 0 ? Math.Min(100.0, (double)CommitUsed / (double)CommitTotal * 100.0) : 0; }
        }

        public ulong MemAvail
        {
            get { return MemTotal > MemUsed ? MemTotal - MemUsed : 0; }
        }

        public bool HasTemp { get { return !double.IsNaN(TempC); } }
    }

    /// <summary>
    /// Decides when the machine is "about to crash". Pure scoring + a small state machine, so it can be
    /// exercised deterministically by the self-test: feed samples and watch for trigger / release.
    /// A crash is predicted when several independent stress signals add up to TriggerScore for
    /// TriggerStreak consecutive seconds (very high load + almost no free memory + commit nearly full
    /// + extreme temperature). Single extreme readings (>= 102 C, < 120 MB RAM free) fire at once.
    /// </summary>
    public sealed class CrashDetector
    {
        public const int TriggerScore = 60;
        public const int TriggerStreak = 3;
        public const int ReleaseScore = 22;
        public const int ReleaseStreak = 8;

        public int Streak { get; private set; }
        public int CalmStreak { get; private set; }
        public int LastScore { get; private set; }
        public string LastReasons { get; private set; }

        public CrashDetector() { LastReasons = ""; }

        public void Reset()
        {
            Streak = 0; CalmStreak = 0; LastScore = 0; LastReasons = "";
        }

        public static int Score(CrashGuardSample s, int thermalLimit, out string reasons)
        {
            List<string> r = new List<string>();
            int score = 0;
            if (s == null) { reasons = ""; return 0; }

            if (s.CpuPercent >= 98.5) { score += 30; r.Add("CPU pegged at " + Fmt0(s.CpuPercent) + "%"); }
            else if (s.CpuPercent >= 95.0) { score += 15; r.Add("CPU load " + Fmt0(s.CpuPercent) + "%"); }
            else if (s.CpuPercent >= 90.0) { score += 6; r.Add("CPU load " + Fmt0(s.CpuPercent) + "%"); }

            if (s.MemPercent >= 95.0) { score += 35; r.Add("Memory " + Fmt0(s.MemPercent) + "% full"); }
            else if (s.MemPercent >= 90.0) { score += 20; r.Add("Memory " + Fmt0(s.MemPercent) + "% full"); }
            else if (s.MemPercent >= 85.0) { score += 8; r.Add("Memory " + Fmt0(s.MemPercent) + "% full"); }

            ulong availMb = s.MemAvail / 1048576UL;
            if (availMb < 250) { score += 15; r.Add("only " + availMb.ToString(CultureInfo.InvariantCulture) + " MB RAM free"); }
            else if (availMb < 500) { score += 6; r.Add("only " + availMb.ToString(CultureInfo.InvariantCulture) + " MB RAM free"); }

            double commit = s.CommitPercent;
            if (commit >= 96.0) { score += 20; r.Add("commit charge " + Fmt0(commit) + "%"); }
            else if (commit >= 90.0) { score += 10; r.Add("commit charge " + Fmt0(commit) + "%"); }

            if (s.HasTemp)
            {
                double t = s.TempC;
                int limit = thermalLimit > 0 ? thermalLimit : 88;
                if (t >= 99.0) { score += 45; r.Add("CPU at " + Fmt0(t) + " \u00B0C"); }
                else if (t >= 94.0) { score += 30; r.Add("CPU at " + Fmt0(t) + " \u00B0C"); }
                else if (t >= limit) { score += 14; r.Add("CPU at " + Fmt0(t) + " \u00B0C (over the " + limit + " \u00B0C limit)"); }
            }

            if (s.Throttled) { score += 8; r.Add("thermal throttle already active"); }

            if (score > 100) score = 100;
            reasons = string.Join("; ", r.ToArray());
            return score;
        }

        /// <summary>Single readings so extreme that the guard fires on the first sample.</summary>
        public static bool Immediate(CrashGuardSample s)
        {
            if (s == null) return false;
            if (s.HasTemp && s.TempC >= 102.0) return true;
            ulong availMb = s.MemAvail / 1048576UL;
            if (availMb < 120 && s.MemPercent >= 96.0) return true;
            if (s.CommitPercent >= 98.0 && s.MemPercent >= 95.0) return true;
            return false;
        }

        /// <summary>Feeds one sample. Returns the stress score; sets trigger / release when the guard should change state.</summary>
        public int Evaluate(CrashGuardSample s, int thermalLimit, bool guardActive, out bool trigger, out bool release)
        {
            trigger = false; release = false;
            string reasons;
            int score = Score(s, thermalLimit, out reasons);
            bool immediate = Immediate(s);
            LastScore = score;
            LastReasons = reasons;

            if (!guardActive)
            {
                CalmStreak = 0;
                bool hot = score >= TriggerScore || immediate;
                if (hot) Streak++; else Streak = 0;
                int need = immediate ? 1 : TriggerStreak;
                if (hot && Streak >= need) trigger = true;
            }
            else
            {
                Streak = 0;
                if (score <= ReleaseScore && !immediate) CalmStreak++; else CalmStreak = 0;
                if (CalmStreak >= ReleaseStreak) release = true;
            }
            return score;
        }

        static string Fmt0(double v)
        {
            return Math.Round(v).ToString("0", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// Append-only log for unhandled exceptions and guard failures
    /// (%APPDATA%\Optimizer\logs\exceptions.log). Rotates to .old past 512 KB.
    /// </summary>
    public static class CrashLog
    {
        public static string FilePath
        {
            get { return Path.Combine(Settings.DirPath, "logs", "exceptions.log"); }
        }

        public static void Write(string source, Exception ex)
        {
            Write(source, ex == null ? "(no exception object)" : ex.ToString());
        }

        public static void Write(string source, string detail)
        {
            try
            {
                string file = FilePath;
                string dir = Path.GetDirectoryName(file);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                if (File.Exists(file))
                {
                    FileInfo fi = new FileInfo(file);
                    if (fi.Length > 512 * 1024)
                    {
                        string old = file + ".old";
                        try { if (File.Exists(old)) File.Delete(old); File.Move(file, old); } catch { }
                    }
                }
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "] " + source);
                sb.AppendLine(detail ?? "");
                sb.AppendLine();
                File.AppendAllText(file, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }
    }

    /// <summary>A process as seen at the moment the crash guard engaged.</summary>
    public sealed class ProcSnapshot
    {
        public int Pid;
        public string Name = "";
        public long MemMb;
        public string Priority = "";
        public bool Lowered;
    }

    /// <summary>System-side helpers for the crash guard: snapshot processes, lower and restore their priorities.</summary>
    public static class CrashGuard
    {
        public const int CrashAcCap = 65;   // CPU cap while the guard is active (AC)
        public const int CrashDcCap = 60;   // CPU cap while the guard is active (battery)
        public const int HistoryLimit = 180; // seconds of readings kept for the report

        // never lower these: OS core, shell, security, audio and Optimizer itself
        static readonly string[] Protect = new string[]
        {
            "system", "idle", "registry", "memory compression", "smss", "csrss", "wininit", "services", "lsass",
            "winlogon", "svchost", "dwm", "fontdrvhost", "sihost", "taskhostw", "ctfmon", "explorer", "audiodg",
            "spoolsv", "searchindexer", "securityhealthservice", "securityhealthsystray", "msmpeng", "nissrv",
            "optimizer", "conhost", "dllhost", "runtimebroker", "startmenuexperiencehost", "shellexperiencehost",
            "searchhost", "searchapp", "textinputhost", "lockapp", "wudfhost", "systemsettings", "taskmgr",
            "msascuiL", "wlanext", "applicationframehost", "widgets", "widgetservice", "lsaiso", "logonui", "winlogon"
        };

        public static bool IsProtected(string name)
        {
            if (string.IsNullOrEmpty(name)) return true;
            for (int i = 0; i < Protect.Length; i++)
                if (string.Equals(Protect[i], name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>Top processes by working set (for the report and the priority pass).</summary>
        public static List<ProcSnapshot> TopProcesses(int selfPid, int max)
        {
            List<ProcSnapshot> all = new List<ProcSnapshot>();
            Process[] procs = null;
            try { procs = Process.GetProcesses(); } catch { procs = new Process[0]; }
            for (int i = 0; i < procs.Length; i++)
            {
                Process p = procs[i];
                try
                {
                    ProcSnapshot pi = new ProcSnapshot();
                    pi.Pid = p.Id;
                    pi.Name = p.ProcessName;
                    try { pi.MemMb = p.WorkingSet64 / 1048576L; } catch { pi.MemMb = -1; }
                    string prio = "";
                    try
                    {
                        IntPtr h = Native.OpenProcess(Native.PROCESS_QUERY_LIMITED_INFORMATION, false, p.Id);
                        if (h != IntPtr.Zero)
                        {
                            prio = Native.PriorityName(Native.GetPriorityClass(h));
                            Native.CloseHandle(h);
                        }
                    }
                    catch { }
                    pi.Priority = prio;
                    all.Add(pi);
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }
            all.Sort(delegate(ProcSnapshot a, ProcSnapshot b) { return b.MemMb.CompareTo(a.MemMb); });
            if (all.Count > max) all.RemoveRange(max, all.Count - max);
            return all;
        }

        /// <summary>
        /// Lowers every non-protected process that currently runs at Normal or above to Below Normal.
        /// Returns the original priority class per pid so Release() can put them back.
        /// </summary>
        public static Dictionary<int, uint> LowerAll(int selfPid, int maxCount, out int changedCount)
        {
            Dictionary<int, uint> orig = new Dictionary<int, uint>();
            changedCount = 0;
            Process[] procs = null;
            try { procs = Process.GetProcesses(); } catch { procs = new Process[0]; }
            List<KeyValuePair<long, int>> order = new List<KeyValuePair<long, int>>();
            for (int i = 0; i < procs.Length; i++)
            {
                Process p = procs[i];
                try
                {
                    if (p.Id == selfPid) continue;
                    if (IsProtected(p.ProcessName)) continue;
                    long ws = 0;
                    try { ws = p.WorkingSet64; } catch { }
                    order.Add(new KeyValuePair<long, int>(ws, p.Id));
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }
            order.Sort(delegate(KeyValuePair<long, int> a, KeyValuePair<long, int> b) { return b.Key.CompareTo(a.Key); });
            for (int i = 0; i < order.Count && changedCount < maxCount; i++)
            {
                int pid = order[i].Value;
                IntPtr h = Native.OpenProcess(Native.PROCESS_SET_INFORMATION | Native.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (h == IntPtr.Zero) continue;
                try
                {
                    uint cur = Native.GetPriorityClass(h);
                    if (cur == Native.NORMAL_PRIORITY_CLASS || cur == Native.ABOVE_NORMAL_PRIORITY_CLASS || cur == Native.HIGH_PRIORITY_CLASS)
                    {
                        if (Native.SetPriorityClass(h, Native.BELOW_NORMAL_PRIORITY_CLASS))
                        {
                            orig[pid] = cur;
                            changedCount++;
                        }
                    }
                }
                catch { }
                finally { Native.CloseHandle(h); }
            }
            return orig;
        }

        /// <summary>Puts processes lowered by LowerAll back to the class they had before.</summary>
        public static void RestorePriorities(Dictionary<int, uint> orig)
        {
            if (orig == null) return;
            foreach (KeyValuePair<int, uint> kv in orig)
            {
                IntPtr h = Native.OpenProcess(Native.PROCESS_SET_INFORMATION | Native.PROCESS_QUERY_LIMITED_INFORMATION, false, kv.Key);
                if (h == IntPtr.Zero) continue;
                try
                {
                    // only revert when the process still sits where we put it
                    if (Native.GetPriorityClass(h) == Native.BELOW_NORMAL_PRIORITY_CLASS) Native.SetPriorityClass(h, kv.Value);
                }
                catch { }
                finally { Native.CloseHandle(h); }
            }
        }
    }
}
