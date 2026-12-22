using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Management;
using System.Text;

namespace Optimizer
{
    /// <summary>Everything that is written into the crash report when the guard engages.</summary>
    public sealed class CrashIncident
    {
        public string Id = "";
        public string Dir = "";
        public string PdfPath = "";
        public DateTime DetectedAt;
        public int Score;
        public string Reasons = "";
        public bool Immediate;
        public List<string> Actions = new List<string>();
        public List<CrashGuardSample> Samples = new List<CrashGuardSample>();
        public List<ProcSnapshot> Processes = new List<ProcSnapshot>();
        public int LoweredCount;
        public bool WasBoosting;
        public bool WasTurbo;
        public string ModeBefore = "";
        public string PlanBefore = "";
        public int LimitBefore = 88;
        public bool Released;
        public DateTime ReleasedAt;
        public string ReleaseReason = "";
        public string AppVersion = "";
        public int ThermalLimit = 88;
    }

    public sealed class CrashReportFiles
    {
        public string Dir = "";
        public string PdfPath = "";
        public string LogPath = "";
        public string SummaryPath = "";
    }

    public sealed class CrashIncidentInfo
    {
        public string Dir = "";
        public string PdfPath = "";
        public string When = "";
        public string Summary = "";
    }

    /// <summary>
    /// Writes a crash guard incident to %APPDATA%\Optimizer\crashguard\incident-...:
    ///   log.txt      full machine-readable-ish text timeline
    ///   report.pdf   formatted report a repair shop can read (built by hand, no dependencies)
    ///   summary.txt  one-line summary used by the reports list and the UI
    /// </summary>
    public static class CrashReportStore
    {
        public const int KeepIncidents = 15;

        public static string BaseDir
        {
            get { return Path.Combine(Settings.DirPath, "crashguard"); }
        }

        // ------------------------------------------------------------ public API

        public static CrashReportFiles Write(CrashIncident inc)
        {
            CrashReportFiles files = new CrashReportFiles();
            if (inc == null) return files;
            try
            {
                if (string.IsNullOrEmpty(inc.Dir))
                {
                    string baseDir = BaseDir;
                    if (!Directory.Exists(baseDir)) Directory.CreateDirectory(baseDir);
                    string id = inc.DetectedAt.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                    string dir = Path.Combine(baseDir, "incident-" + id);
                    int n = 2;
                    while (Directory.Exists(dir)) { dir = Path.Combine(baseDir, "incident-" + id + "-" + n); n++; }
                    Directory.CreateDirectory(dir);
                    inc.Dir = dir;
                }
                files.Dir = inc.Dir;
                files.PdfPath = Path.Combine(inc.Dir, "report.pdf");
                files.LogPath = Path.Combine(inc.Dir, "log.txt");
                files.SummaryPath = Path.Combine(inc.Dir, "summary.txt");

                SysInfo sys = CollectSystem();
                int eventTotal;
                List<WinEvent> events = RecentEvents(24, 14, out eventTotal);

                File.WriteAllText(files.LogPath, BuildTextLog(inc, sys, events, eventTotal), new UTF8Encoding(false));
                File.WriteAllText(files.SummaryPath, BuildSummary(inc), new UTF8Encoding(false));
                try { File.WriteAllBytes(files.PdfPath, ReportPainter.BuildPdf(inc, sys, events, eventTotal)); }
                catch (Exception ex) { File.AppendAllText(files.LogPath, Environment.NewLine + "PDF generation failed: " + ex.Message); }

                Prune();
            }
            catch
            {
                // a failed report must never take the app or the guard down
            }
            return files;
        }

        /// <summary>Number of incidents on disk that have a PDF report.</summary>
        public static int Count()
        {
            try
            {
                string baseDir = BaseDir;
                if (!Directory.Exists(baseDir)) return 0;
                string[] dirs = Directory.GetDirectories(baseDir, "incident-*");
                int n = 0;
                for (int i = 0; i < dirs.Length; i++)
                    if (File.Exists(Path.Combine(dirs[i], "report.pdf"))) n++;
                return n;
            }
            catch { return 0; }
        }

        /// <summary>Appends the release note to an incident's log.txt once the guard lets go.</summary>
        public static void AppendRelease(string dir, DateTime at, string reason, int loweredCount)
        {
            try
            {
                if (string.IsNullOrEmpty(dir)) return;
                string log = Path.Combine(dir, "log.txt");
                if (!File.Exists(log)) return;
                StringBuilder sb = new StringBuilder();
                sb.AppendLine();
                sb.AppendLine("--- Guard released");
                sb.AppendLine("Released: " + at.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " (" + reason + ")");
                sb.AppendLine("Process priorities restored for " + loweredCount + " lowered process" + (loweredCount == 1 ? "" : "es") + "; CPU cap lifted.");
                File.AppendAllText(log, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        public static List<CrashIncidentInfo> List()
        {
            List<CrashIncidentInfo> list = new List<CrashIncidentInfo>();
            try
            {
                string baseDir = BaseDir;
                if (!Directory.Exists(baseDir)) return list;
                string[] dirs = Directory.GetDirectories(baseDir, "incident-*");
                Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                Array.Reverse(dirs);
                for (int i = 0; i < dirs.Length; i++)
                {
                    string pdf = Path.Combine(dirs[i], "report.pdf");
                    if (!File.Exists(pdf)) continue;
                    CrashIncidentInfo info = new CrashIncidentInfo();
                    info.Dir = dirs[i];
                    info.PdfPath = pdf;
                    info.When = Path.GetFileName(dirs[i]).Replace("incident-", "");
                    try
                    {
                        string[] lines = File.ReadAllLines(Path.Combine(dirs[i], "summary.txt"), Encoding.UTF8);
                        if (lines.Length > 0) info.When = lines[0];
                        if (lines.Length > 1) info.Summary = lines[1];
                    }
                    catch { }
                    list.Add(info);
                }
            }
            catch { }
            return list;
        }

        static void Prune()
        {
            try
            {
                string baseDir = BaseDir;
                if (!Directory.Exists(baseDir)) return;
                string[] dirs = Directory.GetDirectories(baseDir, "incident-*");
                if (dirs.Length <= KeepIncidents) return;
                Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < dirs.Length - KeepIncidents; i++)
                {
                    try { Directory.Delete(dirs[i], true); } catch { }
                }
            }
            catch { }
        }

        static string BuildSummary(CrashIncident inc)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("Crash Guard \u00B7 " + inc.DetectedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            sb.Append(" \u00B7 risk " + inc.Score + "/100");
            if (inc.Released) sb.Append(" \u00B7 released " + inc.ReleasedAt.ToString("HH:mm:ss", CultureInfo.InvariantCulture));
            sb.AppendLine();
            sb.Append(inc.Reasons.Length > 0 ? inc.Reasons : "stress threshold reached");
            return sb.ToString();
        }

        // ------------------------------------------------------------ system info

        public sealed class SysInfo
        {
            public string OsCaption = "";
            public string OsVersion = "";
            public string OsBuild = "";
            public string Arch = "";
            public string Manufacturer = "";
            public string Model = "";
            public string CpuName = "";
            public string CpuCores = "";
            public string Ram = "";
            public string Bios = "";
            public string Gpu = "";
        }

        static string WmiValue(string wql, string prop)
        {
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(wql))
                using (ManagementObjectCollection col = s.Get())
                {
                    foreach (ManagementBaseObject mo in col)
                    {
                        try
                        {
                            object o = mo[prop];
                            if (o != null) return Convert.ToString(o).Trim();
                        }
                        catch { }
                        finally { mo.Dispose(); }
                    }
                }
            }
            catch { }
            return "";
        }

        public static SysInfo CollectSystem()
        {
            SysInfo si = new SysInfo();
            try
            {
                si.OsCaption = WmiValue("SELECT Caption FROM Win32_OperatingSystem", "Caption");
                si.OsVersion = WmiValue("SELECT Version FROM Win32_OperatingSystem", "Version");
                si.OsBuild = WmiValue("SELECT BuildNumber FROM Win32_OperatingSystem", "BuildNumber");
                si.Arch = WmiValue("SELECT OSArchitecture FROM Win32_OperatingSystem", "OSArchitecture");
                if (si.OsCaption.Length == 0) si.OsCaption = Environment.OSVersion.VersionString;
                si.Manufacturer = WmiValue("SELECT Manufacturer FROM Win32_ComputerSystem", "Manufacturer");
                si.Model = WmiValue("SELECT Model FROM Win32_ComputerSystem", "Model");
                si.CpuName = WmiValue("SELECT Name FROM Win32_Processor", "Name");
                string cores = WmiValue("SELECT NumberOfCores FROM Win32_Processor", "NumberOfCores");
                string logical = WmiValue("SELECT NumberOfLogicalProcessors FROM Win32_Processor", "NumberOfLogicalProcessors");
                si.CpuCores = (cores.Length > 0 ? cores : "?") + " cores / " + (logical.Length > 0 ? logical : Environment.ProcessorCount.ToString()) + " threads";
                string ram = WmiValue("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem", "TotalPhysicalMemory");
                si.Ram = ram.Length > 0 ? string.Format(CultureInfo.InvariantCulture, "{0:0.0} GB", ToDouble(ram) / 1073741824.0) : "";
                si.Bios = WmiValue("SELECT SMBIOSBIOSVersion FROM Win32_BIOS", "SMBIOSBIOSVersion");
                si.Gpu = WmiValue("SELECT Name FROM Win32_VideoController", "Name");
            }
            catch { }
            return si;
        }

        static double ToDouble(string s)
        {
            double d;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
            return 0;
        }

        // ------------------------------------------------------------ event log

        public sealed class WinEvent
        {
            public DateTime Time;
            public string Source = "";
            public int Id;
            public string Level = "";
            public string Message = "";
        }

        static bool InterestingWarning(string source)
        {
            if (string.IsNullOrEmpty(source)) return false;
            string[] keys = new string[] { "WHEA", "Thermal", "Kernel-Processor-Power", "Disk", "Ntfs", "volmgr", "nvlddmkm", "amdkmdag", "Display", "BugCheck", "Resource-Exhaustion" };
            for (int i = 0; i < keys.Length; i++)
                if (source.IndexOf(keys[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        public static List<WinEvent> RecentEvents(int hours, int max, out int total)
        {
            List<WinEvent> list = new List<WinEvent>();
            total = 0;
            try
            {
                DateTime cutoff = DateTime.Now.AddHours(-hours);
                using (EventLog log = new EventLog("System"))
                {
                    int count = log.Entries.Count;
                    for (int i = count - 1; i >= 0 && list.Count < max; i--)
                    {
                        EventLogEntry e;
                        try { e = log.Entries[i]; } catch { continue; }
                        if (e.TimeGenerated < cutoff) break;
                        bool isError = e.EntryType == EventLogEntryType.Error || e.EntryType == EventLogEntryType.FailureAudit;
                        bool isWarn = e.EntryType == EventLogEntryType.Warning && InterestingWarning(e.Source);
                        if (!isError && !isWarn) continue;
                        total++;
                        WinEvent w = new WinEvent();
                        w.Time = e.TimeGenerated;
                        w.Source = e.Source ?? "";
                        w.Id = (int)e.InstanceId;
                        w.Level = isError ? "Error" : "Warning";
                        string msg = e.Message ?? "";
                        msg = msg.Replace("\r", " ").Replace("\n", " ");
                        while (msg.IndexOf("  ") >= 0) msg = msg.Replace("  ", " ");
                        if (msg.Length > 230) msg = msg.Substring(0, 227) + "...";
                        w.Message = msg.Trim();
                        list.Add(w);
                    }
                }
            }
            catch { }
            return list;
        }

        // ------------------------------------------------------------ text log

        static string F1(double v) { return v.ToString("0.0", CultureInfo.InvariantCulture); }

        static string DescribeSample(CrashGuardSample s)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(s.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture));
            sb.Append("  cpu " + F1(s.CpuPercent) + "%");
            sb.Append("  ram " + F1(s.MemPercent) + "% (");
            sb.Append(F1(s.MemUsed / 1073741824.0) + " / " + F1(s.MemTotal / 1073741824.0) + " GB)");
            sb.Append("  commit " + F1(s.CommitPercent) + "%");
            sb.Append("  temp " + (s.HasTemp ? F1(s.TempC) + " C" : "n/a"));
            sb.Append("  processes " + s.ProcessCount);
            sb.Append("  thermal-throttle " + (s.Throttled ? "yes" : "no"));
            return sb.ToString();
        }

        public static string BuildTextLog(CrashIncident inc, SysInfo sys, List<WinEvent> events, int eventTotal)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Optimizer Crash Guard log");
            sb.AppendLine("Incident: " + inc.DetectedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " (" + inc.Id + ")");
            sb.AppendLine("Optimizer " + inc.AppVersion);
            sb.AppendLine("Risk score: " + inc.Score + "/100" + (inc.Immediate ? " (immediate trigger)" : ""));
            sb.AppendLine("Reasons: " + inc.Reasons);
            sb.AppendLine("State before: " + (inc.WasBoosting ? (inc.WasTurbo ? "Turbo" : "Safe") + " boost, plan " + inc.PlanBefore + ", thermal limit " + inc.LimitBefore + " C" : "boost paused"));
            sb.AppendLine("Actions taken:");
            for (int i = 0; i < inc.Actions.Count; i++) sb.AppendLine("  " + (i + 1) + ". " + inc.Actions[i]);
            if (inc.Released)
                sb.AppendLine("Guard released: " + inc.ReleasedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " - " + inc.ReleaseReason);
            else
                sb.AppendLine("Guard state: still active when this log was written");

            sb.AppendLine();
            sb.AppendLine("--- Health readings (oldest first, one per second)");
            sb.AppendLine("  time      cpu    ram (used / total)        commit   temp     procs  thermal-throttle");
            for (int i = 0; i < inc.Samples.Count; i++) sb.AppendLine("  " + DescribeSample(inc.Samples[i]));

            sb.AppendLine();
            sb.AppendLine("--- Processes at detection (top by memory)");
            sb.AppendLine("  pid      memory     priority       lowered  name");
            for (int i = 0; i < inc.Processes.Count; i++)
            {
                ProcSnapshot p = inc.Processes[i];
                sb.AppendLine("  " + p.Pid.ToString().PadRight(8) + (p.MemMb.ToString() + " MB").PadRight(11) + (p.Priority.Length > 0 ? p.Priority : "-").PadRight(15) + (p.Lowered ? "yes" : "no").PadRight(9) + p.Name);
            }
            sb.AppendLine("  processes lowered to Below Normal: " + inc.LoweredCount);

            sb.AppendLine();
            sb.AppendLine("--- System");
            sb.AppendLine("  OS: " + sys.OsCaption + " " + sys.OsVersion + " build " + sys.OsBuild + " (" + sys.Arch + ")");
            sb.AppendLine("  Machine: " + sys.Manufacturer + " " + sys.Model);
            sb.AppendLine("  CPU: " + sys.CpuName + " (" + sys.CpuCores + ")");
            sb.AppendLine("  RAM: " + sys.Ram);
            sb.AppendLine("  BIOS: " + sys.Bios);
            sb.AppendLine("  GPU: " + sys.Gpu);

            sb.AppendLine();
            sb.AppendLine("--- Recent errors from the Windows System log (last 24 h, " + eventTotal + " found)");
            for (int i = 0; i < events.Count; i++)
                sb.AppendLine("  " + events[i].Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "  [" + events[i].Level + "] " + events[i].Source + " #" + events[i].Id + ": " + Sanitize(events[i].Message));
            if (events.Count == 0) sb.AppendLine("  (none)");
            return sb.ToString();
        }

        static string Sanitize(string s)
        {
            if (s == null) return "";
            return s.Replace('\u00B0', ' ').Replace("\u00AD", "");
        }
    }

    // ============================================================================================
    // Minimal hand-written PDF 1.4 writer + the report layout (A4, Helvetica core fonts).
    // ============================================================================================

    sealed class PdfBuilder
    {
        public const double PW = 595.28;
        public const double PH = 841.89;
        public const double ML = 46;
        public const double MR = 46;
        public const double FooterZone = 58;
        public double Cw { get { return PW - ML - MR; } }

        readonly List<StringBuilder> pages = new List<StringBuilder>();
        StringBuilder sb;
        string footerLeft = "";
        string footerRight = "";

        public int PageCount { get { return pages.Count; } }
        public int CurrentPage { get { return pages.Count; } }

        static Bitmap mBmp;
        static Graphics mG;
        static StringFormat mFmt;
        static readonly object mGate = new object();

        static void EnsureG()
        {
            if (mG != null) return;
            mBmp = new Bitmap(8, 8);
            mG = Graphics.FromImage(mBmp);
            mFmt = StringFormat.GenericTypographic;
            mFmt.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
        }

        /// <summary>Width of text in points for font 1 = regular, 2 = bold, 3 = courier.</summary>
        public static double Measure(string s, int font, double size)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            try
            {
                lock (mGate)
                {
                    EnsureG();
                    FontStyle st = font == 2 ? FontStyle.Bold : FontStyle.Regular;
                    string fam = font == 3 ? "Courier New" : "Arial";
                    using (Font f = new Font(fam, (float)size, st, GraphicsUnit.Point))
                    {
                        SizeF sz = mG.MeasureString(s, f, 10000, mFmt);
                        return sz.Width * 72.0 / 96.0;
                    }
                }
            }
            catch { return s.Length * size * 0.52; }
        }

        public static string CleanText(string s)
        {
            if (s == null) return "";
            StringBuilder r = new StringBuilder(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\u00B0') { r.Append(c); continue; }            // degree sign exists in WinAnsi
                if (c == '\t' || c == '\r' || c == '\n') { r.Append(' '); continue; }
                if (c == '\u2013' || c == '\u2014') { r.Append('-'); continue; }
                if (c >= 32 && c <= 126) { r.Append(c); continue; }
                if (c >= 0xA0 && c <= 0xFF) { r.Append(c); continue; }
                string t = Translit(c);
                if (t != null) { r.Append(t); continue; }
                r.Append('?');
            }
            return r.ToString();
        }

        // Letters outside Latin-1 (Polish, Czech, Hungarian, Romanian, ...) get their closest plain-letter form
        // so Windows event messages in those languages stay readable instead of turning into question marks.
        static string Translit(char c)
        {
            switch (c)
            {
                // Polish
                case '\u0105': return "a"; case '\u0104': return "A";
                case '\u0107': return "c"; case '\u0106': return "C";
                case '\u0119': return "e"; case '\u0118': return "E";
                case '\u0142': return "l"; case '\u0141': return "L";
                case '\u0144': return "n"; case '\u0143': return "N";
                case '\u015B': return "s"; case '\u015A': return "S";
                case '\u017A': return "z"; case '\u0179': return "Z";
                case '\u017C': return "z"; case '\u017B': return "Z";
                // Czech / Slovak
                case '\u010D': return "c"; case '\u010C': return "C";
                case '\u010F': return "d"; case '\u010E': return "D";
                case '\u011B': return "e"; case '\u011A': return "E";
                case '\u0148': return "n"; case '\u0147': return "N";
                case '\u0159': return "r"; case '\u0158': return "R";
                case '\u0161': return "s"; case '\u0160': return "S";
                case '\u0165': return "t"; case '\u0164': return "T";
                case '\u016F': return "u"; case '\u016E': return "U";
                case '\u017E': return "z"; case '\u017D': return "Z";
                case '\u013A': return "l"; case '\u013D': return "L";
                case '\u013E': return "l"; case '\u0139': return "L";
                case '\u0155': return "r"; case '\u0154': return "R";
                // Hungarian / Romanian / Baltic / Turkish
                case '\u0151': return "o"; case '\u0150': return "O";
                case '\u0171': return "u"; case '\u0170': return "U";
                case '\u0103': return "a"; case '\u0102': return "A";
                case '\u0219': return "s"; case '\u0218': return "S";
                case '\u021B': return "t"; case '\u021A': return "T";
                case '\u0101': return "a"; case '\u0100': return "A";
                case '\u0113': return "e"; case '\u0112': return "E";
                case '\u0123': return "g"; case '\u0122': return "G";
                case '\u012B': return "i"; case '\u012A': return "I";
                case '\u0137': return "k"; case '\u0136': return "K";
                case '\u013C': return "l"; case '\u013B': return "L";
                case '\u0146': return "n"; case '\u0145': return "N";
                case '\u016B': return "u"; case '\u016A': return "U";
                case '\u0173': return "u"; case '\u0172': return "U";
                case '\u011F': return "g"; case '\u011E': return "G";
                case '\u0131': return "i"; case '\u0130': return "I";
                case '\u015F': return "s"; case '\u015E': return "S";
                // punctuation / quotes / spaces
                case '\u2018': case '\u2019': return "'";
                case '\u201C': case '\u201D': return "\"";
                case '\u2026': return "...";
                case '\u2022': return "-";
                case '\u00A0': return " ";
            }
            return null;
        }

        static string Esc(string s)
        {
            string c = CleanText(s);
            StringBuilder r = new StringBuilder(c.Length + 8);
            for (int i = 0; i < c.Length; i++)
            {
                char ch = c[i];
                if (ch == '(' || ch == ')' || ch == '\\') r.Append('\\').Append(ch);
                else r.Append(ch);
            }
            return r.ToString();
        }

        static string N(double v, string fmt)
        {
            return v.ToString(fmt, CultureInfo.InvariantCulture);
        }

        public void NewPage()
        {
            sb = new StringBuilder();
            pages.Add(sb);
        }

        /// <summary>Starts a new page when h points would not fit above the footer. Returns the y to continue at.</summary>
        public double Need(double y, double h)
        {
            if (y + h <= PH - 58) return y;
            NewPage();
            return 64;
        }

        public void SetFooter(string left, string right) { footerLeft = left ?? ""; footerRight = right ?? ""; }

        void Op(string s) { sb.Append(s).Append('\n'); }

        /// <summary>baselineTop is the text baseline measured from the top edge of the page.</summary>
        public void Text(string s, double x, double baselineTop, int font, double size, Color c)
        {
            if (string.IsNullOrEmpty(s)) return;
            Op("BT /F" + font + " " + N(size, "0.##") + " Tf " + N(c.R / 255.0, "0.###") + " " + N(c.G / 255.0, "0.###") + " " + N(c.B / 255.0, "0.###") + " rg 1 0 0 1 " + N(x, "0.##") + " " + N(PH - baselineTop, "0.##") + " Tm (" + Esc(s) + ") Tj ET");
        }

        public void Rect(double x, double top, double w, double h, Color c)
        {
            Op(N(c.R / 255.0, "0.###") + " " + N(c.G / 255.0, "0.###") + " " + N(c.B / 255.0, "0.###") + " rg " + N(x, "0.##") + " " + N(PH - top - h, "0.##") + " " + N(w, "0.##") + " " + N(h, "0.##") + " re f");
        }

        public void Line(double x1, double top1, double x2, double top2, double width, Color c)
        {
            Op(N(width, "0.##") + " w " + N(c.R / 255.0, "0.###") + " " + N(c.G / 255.0, "0.###") + " " + N(c.B / 255.0, "0.###") + " RG 1 J " + N(x1, "0.##") + " " + N(PH - top1, "0.##") + " m " + N(x2, "0.##") + " " + N(PH - top2, "0.##") + " l S");
        }

        public void Polyline(double[] xs, double[] tops, int count, double width, Color c)
        {
            if (count < 2) return;
            StringBuilder o = new StringBuilder();
            o.Append(N(width, "0.##")).Append(" w ").Append(N(c.R / 255.0, "0.###")).Append(' ').Append(N(c.G / 255.0, "0.###")).Append(' ').Append(N(c.B / 255.0, "0.###")).Append(" RG 1 J 1 j ");
            for (int i = 0; i < count; i++)
                o.Append(N(xs[i], "0.##")).Append(' ').Append(N(PH - tops[i], "0.##")).Append(i == 0 ? " m " : " l ");
            o.Append('S');
            Op(o.ToString());
        }

        public void Circle(double cx, double cyTop, double r, Color c)
        {
            double kep = 0.5523 * r;
            double y = PH - cyTop;
            StringBuilder o = new StringBuilder();
            o.Append(N(c.R / 255.0, "0.###")).Append(' ').Append(N(c.G / 255.0, "0.###")).Append(' ').Append(N(c.B / 255.0, "0.###")).Append(" rg ");
            o.Append(N(cx + r, "0.##")).Append(' ').Append(N(y, "0.##")).Append(" m ");
            o.Append(N(cx + r, "0.##")).Append(' ').Append(N(y + kep, "0.##")).Append(' ').Append(N(cx + kep, "0.##")).Append(' ').Append(N(y + r, "0.##")).Append(' ').Append(N(cx, "0.##")).Append(' ').Append(N(y + r, "0.##")).Append(" c ");
            o.Append(N(cx - kep, "0.##")).Append(' ').Append(N(y + r, "0.##")).Append(' ').Append(N(cx - r, "0.##")).Append(' ').Append(N(y + kep, "0.##")).Append(' ').Append(N(cx - r, "0.##")).Append(' ').Append(N(y, "0.##")).Append(" c ");
            o.Append(N(cx - r, "0.##")).Append(' ').Append(N(y - kep, "0.##")).Append(' ').Append(N(cx - kep, "0.##")).Append(' ').Append(N(y - r, "0.##")).Append(' ').Append(N(cx, "0.##")).Append(' ').Append(N(y - r, "0.##")).Append(" c ");
            o.Append(N(cx + kep, "0.##")).Append(' ').Append(N(y - r, "0.##")).Append(' ').Append(N(cx + r, "0.##")).Append(' ').Append(N(y - kep, "0.##")).Append(' ').Append(N(cx + r, "0.##")).Append(' ').Append(N(y, "0.##")).Append(" c f");
            Op(o.ToString());
        }

        public static List<string> Wrap(string text, int font, double size, double maxWidth)
        {
            List<string> lines = new List<string>();
            if (text == null) return lines;
            string[] paras = text.Replace("\r", "").Split('\n');
            for (int p = 0; p < paras.Length; p++)
            {
                string para = paras[p];
                if (para.Length == 0) { lines.Add(""); continue; }
                string[] words = para.Split(' ');
                string cur = "";
                for (int i = 0; i < words.Length; i++)
                {
                    string w = words[i];
                    if (w.Length == 0) continue;
                    // hard-break words that are wider than the line on their own
                    while (Measure(w, font, size) > maxWidth && w.Length > 2)
                    {
                        int cut = w.Length - 1;
                        while (cut > 1 && Measure(w.Substring(0, cut), font, size) > maxWidth) cut--;
                        if (cur.Length > 0) { lines.Add(cur); cur = ""; }
                        lines.Add(w.Substring(0, cut));
                        w = w.Substring(cut);
                    }
                    string trial = cur.Length == 0 ? w : cur + " " + w;
                    if (Measure(trial, font, size) <= maxWidth) cur = trial;
                    else
                    {
                        if (cur.Length > 0) lines.Add(cur);
                        cur = w;
                    }
                }
                if (cur.Length > 0) lines.Add(cur);
            }
            return lines;
        }

        /// <summary>Draws a wrapped block; returns the number of points consumed.</summary>
        public double Wrapped(string text, double x, double top, double maxWidth, int font, double size, double leading, Color c)
        {
            List<string> lines = Wrap(text, font, size, maxWidth);
            for (int i = 0; i < lines.Count; i++) Text(lines[i], x, top + size + i * leading, font, size, c);
            return lines.Count * leading;
        }

        public double WrappedHeight(string text, double maxWidth, int font, double size, double leading)
        {
            return Wrap(text, font, size, maxWidth).Count * leading;
        }

        /// <summary>Truncates with ".." until it fits maxWidth.</summary>
        public static string Fit(string s, int font, double size, double maxWidth)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (Measure(s, font, size) <= maxWidth) return s;
            string t = s;
            while (t.Length > 2 && Measure(t + "..", font, size) > maxWidth) t = t.Substring(0, t.Length - 1);
            return t + "..";
        }

        public byte[] Finish(string title, string producer, DateTime created)
        {
            int n = pages.Count;
            // footers
            for (int i = 0; i < n; i++)
            {
                StringBuilder old = sb;
                sb = pages[i];
                Line(ML, PH - 42, PW - MR, PH - 42, 0.5, ReportPainter.Rule);
                Text(footerLeft, ML, PH - 30, 1, 7.5, ReportPainter.Muted);
                string right = (footerRight.Length > 0 ? footerRight + "  \u00B7  " : "") + "page " + (i + 1) + " of " + n;
                double w = Measure(footerRight.Length > 0 ? (footerRight + "  \u00B7  " + "page " + (i + 1) + " of " + n) : ("page " + (i + 1) + " of " + n), 1, 7.5);
                Text(right, PW - MR - w, PH - 30, 1, 7.5, ReportPainter.Muted);
                sb = old;
            }

            // objects: 1 catalog, 2 pages, 3.. pages + contents, then fonts, then info
            int fontBase = 3 + n * 2;
            int infoId = fontBase + 3;
            List<byte[]> objs = new List<byte[]>();
            objs.Add(Encoding.GetEncoding(28591).GetBytes("<< /Type /Catalog /Pages 2 0 R >>"));
            StringBuilder kids = new StringBuilder();
            for (int i = 0; i < n; i++) kids.Append((3 + i * 2) + " 0 R ");
            objs.Add(Encoding.GetEncoding(28591).GetBytes("<< /Type /Pages /Kids [ " + kids + "] /Count " + n + " >>"));
            Encoding enc = Encoding.GetEncoding(28591);
            for (int i = 0; i < n; i++)
            {
                string content = pages[i].ToString();
                byte[] contentBytes = enc.GetBytes(content);
                objs.Add(enc.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 " + N(PW, "0.##") + " " + N(PH, "0.##") + " ] /Resources << /Font << /F1 " + fontBase + " 0 R /F2 " + (fontBase + 1) + " 0 R /F3 " + (fontBase + 2) + " 0 R >> >> /Contents " + (4 + i * 2) + " 0 R >>"));
                using (MemoryStream ms = new MemoryStream())
                {
                    byte[] head = enc.GetBytes("<< /Length " + contentBytes.Length + " >>\nstream\n");
                    ms.Write(head, 0, head.Length);
                    ms.Write(contentBytes, 0, contentBytes.Length);
                    byte[] tail = enc.GetBytes("\nendstream");
                    ms.Write(tail, 0, tail.Length);
                    objs.Add(ms.ToArray());
                }
            }
            objs.Add(enc.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"));
            objs.Add(enc.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"));
            objs.Add(enc.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding /WinAnsiEncoding >>"));
            string date = created.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
            objs.Add(enc.GetBytes("<< /Title (" + Esc(title) + ") /Producer (" + Esc(producer) + ") /Creator (" + Esc(producer) + ") /CreationDate (D:" + date + ") >>"));

            using (MemoryStream ms = new MemoryStream())
            {
                byte[] header = enc.GetBytes("%PDF-1.4\n%\u00E2\u00E3\u00CF\u00D3\n");
                ms.Write(header, 0, header.Length);
                List<long> offsets = new List<long>();
                for (int i = 0; i < objs.Count; i++)
                {
                    offsets.Add(ms.Position);
                    byte[] pre = enc.GetBytes((i + 1) + " 0 obj\n");
                    ms.Write(pre, 0, pre.Length);
                    ms.Write(objs[i], 0, objs[i].Length);
                    byte[] post = enc.GetBytes("\nendobj\n");
                    ms.Write(post, 0, post.Length);
                }
                long xref = ms.Position;
                StringBuilder x = new StringBuilder();
                x.Append("xref\n0 " + (objs.Count + 1) + "\n");
                x.Append("0000000000 65535 f \n");
                for (int i = 0; i < offsets.Count; i++)
                    x.Append(offsets[i].ToString("0000000000", CultureInfo.InvariantCulture) + " 00000 n \n");
                x.Append("trailer\n<< /Size " + (objs.Count + 1) + " /Root 1 0 R /Info " + infoId + " 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
                byte[] tr = enc.GetBytes(x.ToString());
                ms.Write(tr, 0, tr.Length);
                return ms.ToArray();
            }
        }
    }

    /// <summary>Lays out the crash report pages on top of PdfBuilder.</summary>
    static class ReportPainter
    {
        public static readonly Color Ink = Color.FromArgb(22, 28, 34);
        public static readonly Color Muted = Color.FromArgb(104, 117, 125);
        public static readonly Color Rule = Color.FromArgb(214, 220, 224);
        public static readonly Color Teal = Color.FromArgb(17, 128, 112);
        public static readonly Color TealSoft = Color.FromArgb(232, 245, 242);
        public static readonly Color Orange = Color.FromArgb(222, 118, 38);
        public static readonly Color Red = Color.FromArgb(196, 60, 46);
        public static readonly Color AmberBg = Color.FromArgb(255, 243, 216);
        public static readonly Color Panel = Color.FromArgb(243, 246, 247);
        public static readonly Color White = Color.FromArgb(255, 255, 255);
        static readonly Color HeaderBg = Color.FromArgb(14, 22, 28);
        static readonly Color HeaderSub = Color.FromArgb(158, 176, 180);

        const double ML = PdfBuilder.ML;
        const double MR = PdfBuilder.MR;
        const double PW = PdfBuilder.PW;
        const double PH = PdfBuilder.PH;
        const double BOTTOM = PH - 58;
        static double CW { get { return PW - ML - MR; } }

        static string F1(double v) { return Math.Round(v).ToString("0", CultureInfo.InvariantCulture); }
        static string F2(double v) { return v.ToString("0.0", CultureInfo.InvariantCulture); }

        public static byte[] BuildPdf(CrashIncident inc, CrashReportStore.SysInfo sys, List<CrashReportStore.WinEvent> events, int eventTotal)
        {
            PdfBuilder p = new PdfBuilder();
            p.NewPage();
            string title = "Optimizer Crash Guard Report";
            p.SetFooter("Optimizer " + inc.AppVersion + " \u00B7 Crash Guard report \u00B7 " + inc.DetectedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), "incident " + inc.Id);

            double y = 0;
            double x = ML;

            // ---- header band
            p.Rect(0, 0, PW, 96, HeaderBg);
            p.Rect(0, 96, PW, 3, Teal);
            p.Text("OPTIMIZER  \u00B7  CRASH GUARD REPORT", x, 36, 2, 8.5, Teal);
            p.Text("Crash Guard Report", x, 60, 2, 22, White);
            p.Text("Written automatically the moment a crash looked imminent", x, 78, 1, 9.5, HeaderSub);
            string idLabel = inc.DetectedAt.ToString("dd MMM yyyy  HH:mm:ss", CultureInfo.InvariantCulture);
            double iw = PdfBuilder.Measure(idLabel, 1, 9);
            p.Text(idLabel, PW - MR - iw, 60, 1, 9, White);
            string id2 = "Incident " + inc.Id;
            double iw2 = PdfBuilder.Measure(id2, 1, 8);
            p.Text(id2, PW - MR - iw2, 74, 1, 8, HeaderSub);
            y = 122;

            // ---- 1. what happened (highlight box)
            string acct = "On " + inc.DetectedAt.ToString("d MMMM yyyy", CultureInfo.InvariantCulture) + " at " + inc.DetectedAt.ToString("HH:mm:ss", CultureInfo.InvariantCulture) +
                " Optimizer detected that this PC was under extreme stress and at risk of crashing. It immediately lowered system performance to protect the hardware " +
                "and logged what it saw. If this happens again, hand this report to a repair shop.";
            List<string> accLines = PdfBuilder.Wrap(acct, 1, 9.5, CW - 28);
            double boxH = 30 + accLines.Count * 13 + 8;
            p.Rect(ML, y, CW, boxH, AmberBg);
            p.Rect(ML, y, 4, boxH, Orange);
            p.Text("WHAT HAPPENED", ML + 16, y + 16, 2, 8, Orange);
            for (int i = 0; i < accLines.Count; i++) p.Text(accLines[i], ML + 16, y + 30 + i * 13, 1, 9.5, Ink);
            y += boxH + 18;

            // key facts grid (2 columns)
            y = KeyFacts(p, y, inc);

            // ---- 2. why the guard engaged
            y = SectionTitle(p, y, "1", "Why the guard engaged");
            string[] reasons = (inc.Reasons ?? "").Split(new string[] { "; " }, StringSplitOptions.RemoveEmptyEntries);
            if (reasons.Length == 0) reasons = new string[] { "Stress score reached the trigger threshold" };
            for (int i = 0; i < reasons.Length; i++) y = Bullet(p, y, reasons[i], Red);
            y = Bullet(p, y, "Combined risk score " + inc.Score + " / 100" + (inc.Immediate ? " - an extreme single reading fired the guard immediately" : " (triggered at " + CrashDetector.TriggerScore + " for " + CrashDetector.TriggerStreak + " seconds in a row)"), Muted);
            y += 10;

            // ---- 3. what Optimizer did
            y = SectionTitle(p, y, "2", "What Optimizer did to protect the PC");
            for (int i = 0; i < inc.Actions.Count; i++) y = Numbered(p, y, i + 1, inc.Actions[i]);
            if (inc.Actions.Count == 0) y = Bullet(p, y, "No protective action was recorded", Muted);
            y += 10;

            // ---- 4. your PC
            y = SectionTitle(p, y, "3", "Your PC");
            string[,] sysRows = new string[,]
            {
                { "Windows", (sys.OsCaption + " " + sys.OsVersion + " (build " + sys.OsBuild + ", " + sys.Arch + ")").Trim() },
                { "Computer", (sys.Manufacturer + " " + sys.Model).Trim() },
                { "Processor", (sys.CpuName + "  \u00B7  " + sys.CpuCores).Trim() },
                { "Memory", sys.Ram },
                { "Graphics", sys.Gpu },
                { "BIOS", sys.Bios },
                { "Optimizer", inc.AppVersion + "  \u00B7  running as administrator" }
            };
            for (int i = 0; i < sysRows.GetLength(0); i++)
            {
                if (sysRows[i, 1].Length == 0) continue;
                y = p.Need(y, 18);
                p.Text(sysRows[i, 0], ML, y + 10, 1, 8.5, Muted);
                double vw = CW - 92;
                string val = sysRows[i, 1];
                if (PdfBuilder.Measure(val, 1, 9.5) > vw) val = PdfBuilder.Fit(val, 1, 9.5, vw);
                p.Text(val, ML + 92, y + 10, 1, 9.5, Ink);
                p.Line(ML, y + 15, PW - MR, y + 15, 0.4, Rule);
                y += 18;
            }
            y += 12;

            // ---- 5. chart + readings
            y = SectionTitle(p, y, "4", "Health readings before the event");
            y = Chart(p, y, inc);
            y += 8;
            y = ReadingsTable(p, y, inc);
            y += 14;

            // ---- 6. processes
            y = SectionTitle(p, y, "5", "Busiest processes at that moment");
            y = ProcessTable(p, y, inc);
            y += 14;

            // ---- 7. Windows events
            y = SectionTitle(p, y, "6", "Recent Windows errors and warnings (System log, last 24 hours)");
            if (events.Count == 0)
            {
                y = p.Need(y, 24);
                y += p.Wrapped("No critical entries were found in the Windows System event log in the last 24 hours. A crash caused by hardware (power, overheating, faulty RAM) often leaves no entry here - the readings above are the useful part.", ML, y, CW, 1, 9, 12.5, Muted) + 4;
            }
            else
            {
                string note = "Newest first. " + eventTotal + " matching entr" + (eventTotal == 1 ? "y" : "ies") + " found" + (eventTotal > events.Count ? "; the latest " + events.Count + " are listed" : "") + ".";
                y = p.Need(y, 16);
                y += p.Wrapped(note, ML, y, CW, 1, 8.5, 11.5, Muted) + 2;
                y = p.Need(y, 16);
                p.Rect(ML, y, CW, 16, Panel);
                p.Text("TIME", ML + 4, y + 11, 2, 7, Muted);
                p.Text("LEVEL", ML + 112, y + 11, 2, 7, Muted);
                p.Text("SOURCE / EVENT", ML + 158, y + 11, 2, 7, Muted);
                p.Text("MESSAGE", ML + 268, y + 11, 2, 7, Muted);
                y += 16;
                for (int i = 0; i < events.Count; i++)
                {
                    CrashReportStore.WinEvent e = events[i];
                    string src = e.Source + " #" + e.Id;
                    string srcFit = PdfBuilder.Fit(src, 1, 7.8, 106);
                    List<string> msgLines = PdfBuilder.Wrap(e.Message, 1, 7.8, CW - 270);
                    if (msgLines.Count > 3) { msgLines.RemoveRange(3, msgLines.Count - 3); msgLines[2] = PdfBuilder.Fit(msgLines[2] + " ...", 1, 7.8, CW - 270); }
                    double rh = Math.Max(1, msgLines.Count) * 10 + 5;
                    y = p.Need(y, rh);
                    p.Text(e.Time.ToString("dd.MM HH:mm:ss", CultureInfo.InvariantCulture), ML + 4, y + 10, 3, 7.2, Ink);
                    p.Text(e.Level, ML + 112, y + 10, 1, 7.8, e.Level == "Error" ? Red : Orange);
                    p.Text(srcFit, ML + 158, y + 10, 1, 7.8, Ink);
                    for (int l = 0; l < msgLines.Count; l++) p.Text(msgLines[l], ML + 268, y + 10 + l * 10, 1, 7.8, Ink);
                    y += rh;
                    p.Line(ML, y - 2.5, PW - MR, y - 2.5, 0.4, Rule);
                }
                y += 6;
            }

            // ---- notes for the repair shop
            y = SectionTitle(p, y, "7", "Notes for the repair shop");
            string[] notes = new string[]
            {
                "This report is a snapshot, not a diagnosis. It records what the sensors and Windows itself reported around the time the PC was struggling.",
                "Repeated high readings together with WHEA, Kernel-Power or BugCheck events usually point at power delivery, cooling or memory; a single event with clean readings can be software related.",
                "Optimizer is a reversible performance tool: while the guard was active it only lowered the CPU limit and process priorities. Nothing was deleted or overwritten on this PC."
            };
            for (int i = 0; i < notes.Length; i++) y = Bullet(p, y, notes[i], Muted);

            return p.Finish(title, "Optimizer " + inc.AppVersion + " Crash Guard", DateTime.Now);
        }

        // ---------------------------------------------------------------- pieces

        static double SectionTitle(PdfBuilder p, double y, string no, string title)
        {
            y = p.Need(y, 34);
            y += 6;
            p.Rect(ML, y, 20, 16, Teal);
            p.Text(no, ML + 6, y + 11.5, 2, 9, White);
            p.Text(title.ToUpperInvariant(), ML + 28, y + 11.5, 2, 9.5, Ink);
            p.Line(ML, y + 21, PW - MR, y + 21, 0.5, Rule);
            return y + 32;
        }

        static double KeyFacts(PdfBuilder p, double y, CrashIncident inc)
        {
            string[,] rows = new string[,]
            {
                { "Risk score", inc.Score + " / 100" },
                { "Guard status", inc.Released ? "Released " + inc.ReleasedAt.ToString("HH:mm:ss", CultureInfo.InvariantCulture) : "Active when written" },
                { "State before", inc.WasBoosting ? (inc.WasTurbo ? "Turbo boost" : "Safe boost") + " - " + inc.PlanBefore : "Boost paused" },
                { "Processes lowered", inc.LoweredCount.ToString(CultureInfo.InvariantCulture) }
            };
            double colW = CW / 2.0;
            for (int i = 0; i < 4; i++)
            {
                int col = i % 2, row = i / 2;
                double cx = ML + col * colW;
                double cy = y + row * 34;
                p.Rect(cx, cy, colW - 8, 28, Panel);
                p.Text(rows[i, 0].ToUpperInvariant(), cx + 9, cy + 11, 2, 6.8, Muted);
                string v = PdfBuilder.Fit(rows[i, 1], 2, 10, colW - 26);
                p.Text(v, cx + 9, cy + 23, 2, 10, i == 0 ? Orange : Ink);
            }
            return y + 2 * 34 + 10;
        }

        static double Bullet(PdfBuilder p, double y, string text, Color dot)
        {
            List<string> lines = PdfBuilder.Wrap(text, 1, 9.5, CW - 14);
            y = p.Need(y, lines.Count * 12.5 + 2);
            p.Circle(ML + 3.5, y + 5, 1.9, dot);
            for (int i = 0; i < lines.Count; i++) p.Text(lines[i], ML + 14, y + 8.5 + i * 12.5, 1, 9.5, Ink);
            return y + lines.Count * 12.5 + 2.5;
        }

        static double Numbered(PdfBuilder p, double y, int n, string text)
        {
            List<string> lines = PdfBuilder.Wrap(text, 1, 9.5, CW - 22);
            y = p.Need(y, lines.Count * 12.5 + 2);
            p.Circle(ML + 7, y + 5.5, 6.5, TealSoft);
            string ns = n.ToString(CultureInfo.InvariantCulture);
            p.Text(ns, ML + 7 - PdfBuilder.Measure(ns, 2, 7.5) / 2.0, y + 8, 2, 7.5, Teal);
            for (int i = 0; i < lines.Count; i++) p.Text(lines[i], ML + 22, y + 8.5 + i * 12.5, 1, 9.5, Ink);
            return y + lines.Count * 12.5 + 2.5;
        }

        static double Chart(PdfBuilder p, double y, CrashIncident inc)
        {
            // build arrays over at most the last 150 samples
            List<CrashGuardSample> all = inc.Samples;
            int n = all.Count;
            int start = n > 150 ? n - 150 : 0;
            int count = n - start;
            const double chartH = 118;
            double chartX = ML + 26;
            double chartW = CW - 26;
            y = p.Need(y, chartH + 44);
            double top = y + 6;

            p.Rect(chartX, top, chartW, chartH, Panel);
            // grid + y labels
            for (int g = 0; g <= 4; g++)
            {
                double gy = top + chartH - (chartH * g / 4.0);
                p.Line(chartX, gy, chartX + chartW, gy, g == 0 ? 0.7 : 0.4, g == 0 ? Rule : Color.FromArgb(228, 232, 235));
                string lbl = (g * 25) + (g == 4 ? "% / \u00B0C" : "");
                p.Text(lbl, ML, gy + 2.5, 1, 6.8, Muted);
            }
            if (count >= 2)
            {
                double[] xsC = new double[count]; double[] ysC = new double[count];
                double[] xsM = new double[count]; double[] ysM = new double[count];
                bool[] hasM = new bool[count];
                double[] xsT = new double[count]; double[] ysT = new double[count];
                int tc = 0;
                for (int i = 0; i < count; i++)
                {
                    CrashGuardSample s = all[start + i];
                    double px = chartX + (count == 1 ? 0 : chartW * i / (double)(count - 1));
                    xsC[i] = px; ysC[i] = top + chartH - chartH * Clamp01(s.CpuPercent / 100.0);
                    xsM[i] = px; ysM[i] = top + chartH - chartH * Clamp01(s.MemPercent / 100.0);
                    if (s.HasTemp) { xsT[tc] = px; ysT[tc] = top + chartH - chartH * Clamp01(s.TempC / 100.0); tc++; }
                }
                p.Polyline(xsM, ysM, count, 1.4, Orange);
                p.Polyline(xsC, ysC, count, 1.6, Teal);
                // temperature as separate polylines per contiguous run
                {
                    int i = 0;
                    int tIndex = 0;
                    while (i < count)
                    {
                        if (!all[start + i].HasTemp) { i++; continue; }
                        int j = i;
                        while (j < count && all[start + j].HasTemp) j++;
                        int len = j - i;
                        double[] sx = new double[len]; double[] sy = new double[len];
                        for (int k = 0; k < len; k++) { sx[k] = xsT[tIndex + k]; sy[k] = ysT[tIndex + k]; }
                        p.Polyline(sx, sy, len, 1.3, Red);
                        tIndex += len;
                        i = j;
                    }
                }
            }
            // x labels first / last time
            if (count >= 1)
            {
                string t0 = all[start].Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                string t1 = all[n - 1].Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                p.Text(t0, chartX, top + chartH + 10, 1, 6.8, Muted);
                p.Text(t1 + "  (detection)", chartX + chartW - PdfBuilder.Measure(t1 + "  (detection)", 1, 6.8), top + chartH + 10, 1, 6.8, Muted);
            }
            // legend
            double lx = chartX;
            double ly = top + chartH + 24;
            lx = Legend(p, lx, ly, Teal, "CPU load %");
            lx = Legend(p, lx + 16, ly, Orange, "Memory used %");
            Legend(p, lx + 16, ly, Red, "CPU temperature \u00B0C");
            return ly + 4;
        }

        static double Legend(PdfBuilder p, double x, double y, Color c, string label)
        {
            p.Rect(x, y - 6, 12, 2.4, c);
            p.Text(label, x + 16, y, 1, 7.8, Ink);
            return x + 16 + PdfBuilder.Measure(label, 1, 7.8);
        }

        static double Clamp01(double v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }

        static double ReadingsTable(PdfBuilder p, double y, CrashIncident inc)
        {
            List<CrashGuardSample> all = inc.Samples;
            int n = all.Count;
            if (n == 0) return y;
            // choose up to 9 rows: evenly spaced through the history, always including the last one
            List<int> idx = new List<int>();
            int rows = Math.Min(9, n);
            for (int i = 0; i < rows; i++) idx.Add(rows == 1 ? n - 1 : (int)Math.Round((n - 1) * (i / (double)(rows - 1))));
            rows = idx.Count;

            double[] colX = new double[] { ML, ML + 62, ML + 112, ML + 162, ML + 212, ML + 262, ML + 312, ML + 366 };
            string[] heads = new string[] { "TIME", "CPU %", "RAM %", "COMMIT %", "TEMP", "RAM FREE", "PROCS", "STATE" };
            y = p.Need(y, 20 + rows * 15);
            p.Rect(ML, y, CW, 16, Panel);
            for (int c = 0; c < heads.Length; c++) p.Text(heads[c], colX[c] + 4, y + 11, 2, 6.8, Muted);
            y += 16;
            for (int r = 0; r < rows; r++)
            {
                CrashGuardSample s = all[idx[r]];
                bool last = r == rows - 1;
                if (last) p.Rect(ML, y, CW, 15, AmberBg);
                string[] cells = new string[]
                {
                    s.Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                    F1(s.CpuPercent),
                    F1(s.MemPercent),
                    F1(s.CommitPercent),
                    s.HasTemp ? F2(s.TempC) + " \u00B0C" : "n/a",
                    (s.MemAvail / 1048576UL).ToString(CultureInfo.InvariantCulture) + " MB",
                    s.ProcessCount.ToString(CultureInfo.InvariantCulture),
                    last ? "detected" : (s.Throttled ? "throttled" : "normal")
                };
                for (int c = 0; c < cells.Length; c++)
                    p.Text(cells[c], colX[c] + 4, y + 10.5, c == 0 ? 3 : 1, c == 0 ? 7.2 : 8.3, c == 7 && last ? Orange : Ink);
                p.Line(ML, y + 15, PW - MR, y + 15, 0.4, Rule);
                y += 15;
            }
            return y;
        }

        static double ProcessTable(PdfBuilder p, double y, CrashIncident inc)
        {
            double[] colX = new double[] { ML + 4, ML + 150, ML + 215, ML + 300, ML + 365, ML + 425 };
            string[] heads = new string[] { "PROCESS", "PID", "MEMORY", "PRIORITY NOW", "LOWERED" };
            List<ProcSnapshot> list = inc.Processes;
            if (list == null || list.Count == 0) return y;
            y = p.Need(y, 20 + list.Count * 15);
            p.Rect(ML, y, CW, 16, Panel);
            for (int c = 0; c < 5; c++) p.Text(heads[c], colX[c], y + 11, 2, 6.8, Muted);
            y += 16;
            for (int i = 0; i < list.Count; i++)
            {
                ProcSnapshot ps = list[i];
                y = p.Need(y, 15);
                p.Text(PdfBuilder.Fit(ps.Name, 1, 8.5, 136), colX[0], y + 10.5, 1, 8.5, Ink);
                p.Text(ps.Pid.ToString(CultureInfo.InvariantCulture), colX[1], y + 10.5, 1, 8.5, Ink);
                p.Text(ps.MemMb >= 0 ? ps.MemMb + " MB" : "n/a", colX[2], y + 10.5, 1, 8.5, Ink);
                p.Text(ps.Priority.Length > 0 ? ps.Priority : "n/a", colX[3], y + 10.5, 1, 8.5, Ink);
                p.Text(ps.Lowered ? "yes" : "no", colX[4], y + 10.5, 1, 8.5, ps.Lowered ? Orange : Muted);
                y += 15;
                p.Line(ML, y, PW - MR, y, 0.4, Rule);
            }
            p.Text("Processes lowered to Below Normal while the guard was active: " + inc.LoweredCount, ML + 4, y + 12, 1, 8, Muted);
            y += 18;
            return y;
        }
    }
}
