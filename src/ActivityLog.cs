using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Optimizer
{
    /// <summary>One line of the action history shown on the Logs page.</summary>
    public sealed class ActivityEntry
    {
        public DateTime At;
        public string Operation = "";
        public string Status = ActivityLog.StatusOk; // OK | Failed | Warning | Info
        public string Detail = "";
    }

    /// <summary>
    /// Persistent history of actions (what Optimizer did, when, and whether it worked).
    /// Stored as plain text in activity.log next to settings.ini; capped at MaxEntries lines.
    /// </summary>
    public static class ActivityLog
    {
        public const int MaxEntries = 200;
        public const string StatusOk = "OK";
        public const string StatusFailed = "Failed";
        public const string StatusWarning = "Warning";
        public const string StatusInfo = "Info";

        static readonly object gate = new object();
        static readonly List<ActivityEntry> entries = new List<ActivityEntry>(); // oldest first
        static string loadedPath = null;
        static long version;

        public static string FilePath
        {
            get { return Path.Combine(Settings.DirPath, "activity.log"); }
        }

        /// <summary>Bumps on every change so the UI knows when to repaint the list.</summary>
        public static long Version
        {
            get { lock (gate) { EnsureLoadedLocked(); return version; } }
        }

        public static int Count
        {
            get { lock (gate) { EnsureLoadedLocked(); return entries.Count; } }
        }

        public static void Record(string operation, string status, string detail)
        {
            Record(operation, status, detail, DateTime.Now);
        }

        public static void Record(string operation, string status, string detail, DateTime at)
        {
            try
            {
                lock (gate)
                {
                    EnsureLoadedLocked();
                    ActivityEntry e = new ActivityEntry();
                    e.At = at;
                    e.Operation = CleanField(operation, 80);
                    e.Status = CleanStatus(status);
                    e.Detail = CleanField(detail, 300);
                    entries.Add(e);
                    while (entries.Count > MaxEntries) entries.RemoveAt(0);
                    version++;
                    SaveLocked();
                }
            }
            catch
            {
                // logging must never take the app down
            }
        }

        /// <summary>Newest first.</summary>
        public static List<ActivityEntry> Entries()
        {
            lock (gate)
            {
                EnsureLoadedLocked();
                List<ActivityEntry> copy = new List<ActivityEntry>(entries.Count);
                for (int i = entries.Count - 1; i >= 0; i--)
                {
                    ActivityEntry src = entries[i];
                    ActivityEntry e = new ActivityEntry();
                    e.At = src.At; e.Operation = src.Operation; e.Status = src.Status; e.Detail = src.Detail;
                    copy.Add(e);
                }
                return copy;
            }
        }

        public static void Clear()
        {
            try
            {
                lock (gate)
                {
                    EnsureLoadedLocked();
                    entries.Clear();
                    version++;
                    SaveLocked();
                }
            }
            catch { }
        }

        /// <summary>Drops the in-memory copy so the next call re-reads the file (used by the self-test).</summary>
        public static void Reload()
        {
            lock (gate)
            {
                entries.Clear();
                loadedPath = null;
                version++;
                EnsureLoadedLocked();
                version++;
            }
        }

        public static string CleanStatus(string status)
        {
            if (string.Equals(status, StatusFailed, StringComparison.OrdinalIgnoreCase)) return StatusFailed;
            if (string.Equals(status, StatusWarning, StringComparison.OrdinalIgnoreCase)) return StatusWarning;
            if (string.Equals(status, StatusInfo, StringComparison.OrdinalIgnoreCase)) return StatusInfo;
            if (string.Equals(status, "ok", StringComparison.OrdinalIgnoreCase)) return StatusOk;
            return StatusInfo;
        }

        static string CleanField(string text, int max)
        {
            if (string.IsNullOrEmpty(text)) return "";
            StringBuilder sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length && sb.Length < max; i++)
            {
                char c = text[i];
                if (c == '\r' || c == '\n' || c == '\t' || c == '|') { if (sb.Length > 0 && sb[sb.Length - 1] != ' ') sb.Append(' '); continue; }
                if (c < 32) continue;
                sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        static void EnsureLoadedLocked()
        {
            string path = FilePath;
            if (loadedPath != null && string.Equals(loadedPath, path, StringComparison.OrdinalIgnoreCase)) return;
            loadedPath = path;
            entries.Clear();
            version++;
            try
            {
                if (!File.Exists(path)) return;
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (string.IsNullOrEmpty(line)) continue;
                    string[] parts = line.Split(new char[] { '|' }, 4);
                    if (parts.Length < 3) continue;
                    long ticks;
                    DateTime at;
                    if (!long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks)) continue;
                    try { at = new DateTime(ticks, DateTimeKind.Local); } catch { continue; }
                    ActivityEntry e = new ActivityEntry();
                    e.At = at;
                    e.Status = CleanStatus(parts[1]);
                    e.Operation = parts[2];
                    e.Detail = parts.Length > 3 ? parts[3] : "";
                    entries.Add(e);
                }
                while (entries.Count > MaxEntries) entries.RemoveAt(0);
            }
            catch
            {
                entries.Clear();
            }
        }

        static void SaveLocked()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < entries.Count; i++)
                {
                    ActivityEntry e = entries[i];
                    sb.Append(e.At.Ticks.ToString(CultureInfo.InvariantCulture)).Append('|')
                      .Append(e.Status).Append('|')
                      .Append(e.Operation).Append('|')
                      .Append(e.Detail).Append('\n');
                }
                string path = FilePath;
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch { }
        }

        /// <summary>Formats one entry as a plain text line: "2026-12-23 14:05:11  [OK]  Operation - detail".</summary>
        public static string FormatPlain(ActivityEntry e)
        {
            if (e == null) return "";
            string line = e.At.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "  [" + e.Status + "]  " + e.Operation;
            if (!string.IsNullOrEmpty(e.Detail)) line += " - " + e.Detail;
            return line;
        }

        /// <summary>Full plain-text export: activity history plus the thermal guard events.</summary>
        public static string ExportText()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Optimizer " + UpdateService.CurrentVersionText + " logs");
            sb.AppendLine("Exported " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            sb.AppendLine();
            sb.AppendLine("== Activity log (" + Count + ") ==");
            List<ActivityEntry> list = Entries();
            if (list.Count == 0) sb.AppendLine("(empty)");
            for (int i = 0; i < list.Count; i++) sb.AppendLine(FormatPlain(list[i]));
            sb.AppendLine();
            List<ThrottleEvent> evs = TelemetryLog.Events();
            sb.AppendLine("== Thermal guard events (" + evs.Count + ") ==");
            DateTime now = DateTime.Now;
            if (evs.Count == 0) sb.AppendLine("(none)");
            for (int i = 0; i < evs.Count; i++) sb.AppendLine(TelemetryLog.FormatEvent(evs[i], now));
            return sb.ToString();
        }
    }
}
