using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Optimizer
{
    /// <summary>A daily time window in the auto-rules schedule ("18:00-23:00, Gaming").</summary>
    public sealed class ScheduleWindow
    {
        public int Start;   // minutes after midnight, 0..1439
        public int End;     // minutes after midnight, 0..1439 (smaller than Start = wraps past midnight)
        public string Preset = "";

        public bool CrossesMidnight { get { return End <= Start; } }

        /// <summary>True when the window covers that minute of the day. The start minute is in, the end minute is out.</summary>
        public bool Contains(int minuteOfDay)
        {
            if (Start == End) return false;
            if (Start < End) return minuteOfDay >= Start && minuteOfDay < End;
            return minuteOfDay >= Start || minuteOfDay < End;
        }

        public string TimeRange
        {
            get { return AutoRules.FormatTime(Start) + "\u2013" + AutoRules.FormatTime(End); }
        }

        public ScheduleWindow Clone()
        {
            ScheduleWindow w = new ScheduleWindow();
            w.Start = Start; w.End = End; w.Preset = Preset;
            return w;
        }
    }

    /// <summary>
    /// Auto rules: switch to a preset because of the power source (on battery / on AC) or a daily time window.
    /// Pure logic here (no system calls) so the self-test can exercise every case.
    /// </summary>
    public static class AutoRules
    {
        public const int MaxWindows = 10;
        public const string ReasonBattery = "On battery";
        public const string ReasonAc = "On AC";

        public static int MinuteOfDay(DateTime t)
        {
            return t.Hour * 60 + t.Minute;
        }

        public static string FormatTime(int minutes)
        {
            if (minutes < 0) minutes = 0;
            if (minutes > 1439) minutes = 1439;
            return (minutes / 60).ToString("00", CultureInfo.InvariantCulture) + ":" + (minutes % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        /// <summary>Parses "H:mm", "HH:mm" or "HHmm" into minutes after midnight (0..1439).</summary>
        public static bool TryParseTime(string text, out int minutes)
        {
            minutes = 0;
            if (string.IsNullOrEmpty(text)) return false;
            string t = text.Trim();
            int h, m;
            int colon = t.IndexOf(':');
            if (colon >= 0)
            {
                if (!int.TryParse(t.Substring(0, colon).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out h)) return false;
                if (!int.TryParse(t.Substring(colon + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out m)) return false;
            }
            else if (t.Length == 3 || t.Length == 4)
            {
                if (!int.TryParse(t.Substring(0, t.Length - 2), NumberStyles.Integer, CultureInfo.InvariantCulture, out h)) return false;
                if (!int.TryParse(t.Substring(t.Length - 2), NumberStyles.Integer, CultureInfo.InvariantCulture, out m)) return false;
            }
            else return false;
            if (h < 0 || h > 23 || m < 0 || m > 59) return false;
            minutes = h * 60 + m;
            return true;
        }

        static string EscapeName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            StringBuilder sb = new StringBuilder(name.Length + 4);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (c == '\\' || c == ';' || c == '|' || c == '=') sb.Append('\\');
                sb.Append(c);
            }
            return sb.ToString();
        }

        static string UnescapeName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length) { sb.Append(s[++i]); continue; }
                sb.Append(s[i]);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Splits a stored schedule into windows. Tolerates hand edits: junk entries are skipped,
        /// times are range-checked, names are cleaned and capped at MaxWindows.
        /// Stored form: "HH:mm-HH:mm|Preset;HH:mm-HH:mm|Preset" (\\, \| and \; escape characters in the name).
        /// </summary>
        public static List<ScheduleWindow> ParseSchedule(string schedule)
        {
            List<ScheduleWindow> list = new List<ScheduleWindow>();
            if (string.IsNullOrEmpty(schedule)) return list;
            string[] parts = SplitUnescaped(schedule, ';');
            for (int i = 0; i < parts.Length && list.Count < MaxWindows; i++)
            {
                string part = parts[i].Trim();
                if (part.Length == 0) continue;
                int bar = IndexOfUnescaped(part, '|');
                if (bar < 0) continue;
                string range = part.Substring(0, bar).Trim();
                string name = PresetStore.CleanName(UnescapeName(part.Substring(bar + 1)));
                if (name.Length == 0) continue;
                int dash = range.IndexOf('-');
                if (dash <= 0) continue;
                int start, end;
                if (!TryParseTime(range.Substring(0, dash), out start)) continue;
                if (!TryParseTime(range.Substring(dash + 1), out end)) continue;
                if (start == end) continue; // an empty window makes no sense
                ScheduleWindow w = new ScheduleWindow();
                w.Start = start; w.End = end; w.Preset = name;
                list.Add(w);
            }
            return list;
        }

        /// <summary>
        /// Renames renamed built-in presets inside a stored schedule (Everyday -> Balanced, Creative -> Performance,
        /// Quiet -> Power Saving). The stored text is left untouched unless a rename actually happened.
        /// </summary>
        public static string MigrateSchedule(string schedule)
        {
            if (string.IsNullOrEmpty(schedule)) return schedule ?? "";
            List<ScheduleWindow> windows = ParseSchedule(schedule);
            if (windows.Count == 0) return schedule;
            bool changed = false;
            for (int i = 0; i < windows.Count; i++)
            {
                string canon = PresetStore.CanonicalName(windows[i].Preset);
                if (!string.Equals(canon, windows[i].Preset, StringComparison.Ordinal)) { windows[i].Preset = canon; changed = true; }
            }
            return changed ? FormatSchedule(windows) : schedule;
        }

        public static string FormatSchedule(IEnumerable<ScheduleWindow> windows)
        {
            if (windows == null) return "";
            StringBuilder sb = new StringBuilder();
            int count = 0;
            foreach (ScheduleWindow w in windows)
            {
                if (w == null || count >= MaxWindows) continue;
                string name = PresetStore.CleanName(w.Preset);
                if (name.Length == 0 || w.Start == w.End) continue;
                if (sb.Length > 0) sb.Append(';');
                sb.Append(FormatTime(w.Start)).Append('-').Append(FormatTime(w.End)).Append('|').Append(EscapeName(name));
                count++;
            }
            return sb.ToString();
        }

        static string[] SplitUnescaped(string s, char sep)
        {
            List<string> parts = new List<string>();
            StringBuilder cur = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\' && i + 1 < s.Length) { cur.Append(c).Append(s[++i]); continue; }
                if (c == sep) { parts.Add(cur.ToString()); cur.Length = 0; continue; }
                cur.Append(c);
            }
            parts.Add(cur.ToString());
            return parts.ToArray();
        }

        static int IndexOfUnescaped(string s, char c)
        {
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length) { i++; continue; }
                if (s[i] == c) return i;
            }
            return -1;
        }

        /// <summary>
        /// Picks the preset that should be active: a matching time window wins, otherwise the power-source
        /// choice (on battery / on AC) applies. Returns "" when auto rules are off or nothing matches.
        /// </summary>
        public static string ActivePresetAt(string schedule, string batteryPreset, string acPreset, int minuteOfDay, bool onBattery, out string reason)
        {
            reason = "";
            List<ScheduleWindow> windows = ParseSchedule(schedule);
            for (int i = 0; i < windows.Count; i++)
            {
                if (!windows[i].Contains(minuteOfDay)) continue;
                reason = "Time window " + windows[i].TimeRange;
                return windows[i].Preset;
            }
            if (onBattery)
            {
                string b = PresetStore.CleanName(batteryPreset);
                if (b.Length > 0) { reason = ReasonBattery; return b; }
            }
            else
            {
                string a = PresetStore.CleanName(acPreset);
                if (a.Length > 0) { reason = ReasonAc; return a; }
            }
            return "";
        }

        /// <summary>Same as ActivePresetAt, reading the rule set from the settings ("" when AutoRules is off).</summary>
        public static string ActivePreset(Settings s, bool onBattery, DateTime now, out string reason)
        {
            reason = "";
            if (s == null || !s.AutoRules) return "";
            return ActivePresetAt(s.RuleSchedule, s.RuleBattery, s.RuleAc, MinuteOfDay(now), onBattery, out reason);
        }

        /// <summary>Human readable summary for tooltips and status lines, e.g. "On battery -> Quiet".</summary>
        public static string Describe(string reason, string preset)
        {
            if (string.IsNullOrEmpty(preset)) return "no rule matches";
            return (string.IsNullOrEmpty(reason) ? "Auto" : reason) + " \u2192 " + preset;
        }
    }
}
