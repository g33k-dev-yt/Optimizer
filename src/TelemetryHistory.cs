using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Optimizer
{
    /// <summary>One throttle event recorded by the thermal guard (engaged / released).</summary>
    public sealed class ThrottleEvent
    {
        public DateTime At;
        public string Kind = "";        // "engaged" | "released"
        public double TempC = double.NaN; // NaN = load guard (no sensor reading), or missing in an old line
    }

    /// <summary>
    /// 60-second rolling window of CPU load and temperature samples, one per second,
    /// feeding the sparklines in the Live telemetry card. Pure in-memory data, no I/O.
    /// </summary>
    public sealed class TelemetryHistory
    {
        public const int WindowSeconds = 60;
        readonly double[] cpu = new double[WindowSeconds];
        readonly double[] temp = new double[WindowSeconds];
        readonly bool[] hasTemp = new bool[WindowSeconds];
        int head;   // next write position
        int count;

        public int Count { get { return count; } }

        public void Clear()
        {
            head = 0;
            count = 0;
        }

        /// <summary>Adds one sample (call once per second). tempC is ignored when hasTempValue is false.</summary>
        public void Push(double cpuPercent, double tempC, bool hasTempValue)
        {
            if (double.IsNaN(cpuPercent) || cpuPercent < 0) cpuPercent = 0;
            if (cpuPercent > 100) cpuPercent = 100;
            bool tOk = hasTempValue && !double.IsNaN(tempC) && tempC >= 15 && tempC <= 115;
            cpu[head] = cpuPercent;
            temp[head] = tOk ? tempC : double.NaN;
            hasTemp[head] = tOk;
            head = (head + 1) % WindowSeconds;
            if (count < WindowSeconds) count++;
        }

        /// <summary>
        /// Copies the window into dest arrays (oldest sample first, newest last). Missing temperature
        /// samples are NaN so the sparkline can leave a gap. dest arrays must hold WindowSeconds values.
        /// Returns the number of samples (0 .. WindowSeconds).
        /// </summary>
        public int Snapshot(double[] cpuDest, double[] tempDest)
        {
            int n = count;
            int start = (head - count + WindowSeconds) % WindowSeconds;
            for (int i = 0; i < n; i++)
            {
                int idx = (start + i) % WindowSeconds;
                if (cpuDest != null && i < cpuDest.Length) cpuDest[i] = cpu[idx];
                if (tempDest != null && i < tempDest.Length) tempDest[i] = hasTemp[idx] ? temp[idx] : double.NaN;
            }
            return n;
        }

        public bool HasAnyTemp()
        {
            for (int i = 0; i < count; i++) if (hasTemp[i]) return true;
            return false;
        }
    }

    /// <summary>
    /// Persistent telemetry facts that outlive a restart: peak CPU temperature today and the
    /// throttle-event log ("Thermal guard engaged - 21:14 - 91 C"). Stored in telemetry.ini.
    /// </summary>
    public static class TelemetryLog
    {
        public const int MaxEvents = 20;
        static readonly object gate = new object();
        static bool loaded;
        static DateTime peakDate = DateTime.MinValue; // date only (Kind = Unspecified)
        static double peakTemp = double.NaN;
        static readonly List<ThrottleEvent> events = new List<ThrottleEvent>();

        public static string FilePath { get { return Path.Combine(Settings.DirPath, "telemetry.ini"); } }

        /// <summary>Drops the in-memory cache so the next call re-reads the file (used by the self-test).</summary>
        public static void Reset()
        {
            lock (gate)
            {
                loaded = false;
                peakDate = DateTime.MinValue;
                peakTemp = double.NaN;
                events.Clear();
            }
        }

        static void EnsureLoadedLocked()
        {
            if (loaded) return;
            loaded = true;
            peakDate = DateTime.MinValue;
            peakTemp = double.NaN;
            events.Clear();
            try
            {
                if (!File.Exists(FilePath)) return;
                string[] lines = File.ReadAllLines(FilePath, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = (lines[i] ?? "").Trim();
                    if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    if (k == "PeakDate")
                    {
                        DateTime d;
                        if (TryParseDate(v, out d)) peakDate = d;
                    }
                    else if (k == "PeakTemp")
                    {
                        double t;
                        if (TryParseTemp(v, out t) && t >= 15 && t <= 115) peakTemp = t;
                    }
                    else if (k == "Event")
                    {
                        ThrottleEvent ev;
                        if (TryParseEvent(v, out ev)) events.Add(ev);
                    }
                }
                if (events.Count > MaxEvents) events.RemoveRange(MaxEvents, events.Count - MaxEvents);
            }
            catch
            {
                // a corrupt file must never stop the app; keep whatever was parsed
            }
        }

        static void SaveLocked()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# Optimizer telemetry log - peak temperature today and throttle events");
                if (peakDate != DateTime.MinValue && !double.IsNaN(peakTemp))
                {
                    sb.AppendLine("PeakDate=" + peakDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    sb.AppendLine("PeakTemp=" + peakTemp.ToString("0.0", CultureInfo.InvariantCulture));
                }
                for (int i = 0; i < events.Count; i++) sb.AppendLine("Event=" + FormatStorage(events[i]));
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(tmp, FilePath);
            }
            catch
            {
                // losing a log line is harmless
            }
        }

        // ---- peak temperature today

        /// <summary>Highest CPU temperature seen today (NaN when none has been recorded today).</summary>
        public static double PeakToday(DateTime now)
        {
            lock (gate)
            {
                EnsureLoadedLocked();
                return peakDate == now.Date ? peakTemp : double.NaN;
            }
        }

        /// <summary>Notes a temperature reading; returns true when it set a new peak for today.</summary>
        public static bool NoteTemp(double tempC, DateTime now)
        {
            if (double.IsNaN(tempC) || tempC < 15 || tempC > 115) return false;
            lock (gate)
            {
                EnsureLoadedLocked();
                bool changed = false;
                if (peakDate != now.Date)
                {
                    // a new day starts a new peak
                    peakDate = now.Date;
                    peakTemp = tempC;
                    changed = true;
                }
                else if (double.IsNaN(peakTemp) || tempC > peakTemp + 0.05)
                {
                    peakTemp = tempC;
                    changed = true;
                }
                if (changed) SaveLocked();
                return changed;
            }
        }

        // ---- throttle-event log (newest first)

        public static void Record(string kind, double tempC, DateTime now)
        {
            string k = (kind == "released") ? "released" : "engaged";
            ThrottleEvent ev = new ThrottleEvent();
            ev.At = now;
            ev.Kind = k;
            ev.TempC = (double.IsNaN(tempC) || tempC < 15 || tempC > 115) ? double.NaN : tempC;
            lock (gate)
            {
                EnsureLoadedLocked();
                events.Insert(0, ev);
                if (events.Count > MaxEvents) events.RemoveRange(MaxEvents, events.Count - MaxEvents);
                SaveLocked();
            }
        }

        public static List<ThrottleEvent> Events()
        {
            lock (gate)
            {
                EnsureLoadedLocked();
                return new List<ThrottleEvent>(events);
            }
        }

        public static void ClearEvents()
        {
            lock (gate)
            {
                EnsureLoadedLocked();
                events.Clear();
                SaveLocked();
            }
        }

        // ---- formatting

        /// <summary>"Thermal guard engaged - 21:14 - 91 C" (or the previous day's date instead of 21:14).</summary>
        public static string FormatEvent(ThrottleEvent ev, DateTime now)
        {
            if (ev == null) return "";
            string what = ev.Kind == "released" ? "Thermal guard released" : "Thermal guard engaged";
            string when = ev.At.Date == now.Date ? ev.At.ToString("HH:mm", CultureInfo.InvariantCulture) : ev.At.ToString("d MMM HH:mm", CultureInfo.InvariantCulture);
            string detail;
            if (double.IsNaN(ev.TempC)) detail = ev.Kind == "released" ? "load cooled" : "high CPU load";
            else detail = Math.Round(ev.TempC).ToString("0", CultureInfo.InvariantCulture) + " \u00B0C";
            string dot = " \u00B7 ";
            return what + dot + when + dot + detail;
        }

        static string FormatStorage(ThrottleEvent ev)
        {
            string temp = double.IsNaN(ev.TempC) ? "" : ev.TempC.ToString("0.0", CultureInfo.InvariantCulture);
            return ev.At.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "|" + ev.Kind + "|" + temp;
        }

        static bool TryParseEvent(string value, out ThrottleEvent ev)
        {
            ev = null;
            if (string.IsNullOrEmpty(value)) return false;
            string[] parts = value.Split('|');
            if (parts.Length < 2) return false;
            DateTime at;
            if (!DateTime.TryParseExact(parts[0].Trim(), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out at)) return false;
            string kind = parts[1].Trim().ToLowerInvariant();
            if (kind != "engaged" && kind != "released") return false;
            double temp = double.NaN;
            if (parts.Length >= 3 && parts[2].Trim().Length > 0)
            {
                double t;
                if (TryParseTemp(parts[2].Trim(), out t) && t >= 15 && t <= 115) temp = t;
            }
            ev = new ThrottleEvent();
            ev.At = at;
            ev.Kind = kind;
            ev.TempC = temp;
            return true;
        }

        static bool TryParseDate(string v, out DateTime d)
        {
            return DateTime.TryParseExact((v ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d);
        }

        static bool TryParseTemp(string v, out double t)
        {
            return double.TryParse((v ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out t) && !double.IsNaN(t) && !double.IsInfinity(t);
        }
    }
}
