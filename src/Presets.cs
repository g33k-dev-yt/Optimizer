using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Optimizer
{
    /// <summary>A named bundle of engine options. Built-ins ship with the app; users can add their own.</summary>
    public sealed class Preset
    {
        public string Name = "";
        public bool BuiltIn;
        public string Mode = "safe";        // "safe" | "turbo"
        public bool ThermalGuard = true;
        public int ThermalLimit = 88;       // degrees C
        public bool GameTweaks = true;
        public bool BoostForeground = true;
        public bool Off;                    // special "Off" rule: pause optimization while an app is in front
        public string Description = "";     // short plain-language description (built-ins ship with one)

        public Preset() { }

        public Preset(string name, bool builtIn, string mode, bool thermalGuard, int thermalLimit, bool gameTweaks, bool boostForeground)
        {
            Name = name; BuiltIn = builtIn; Mode = mode == "turbo" ? "turbo" : "safe";
            ThermalGuard = thermalGuard; ThermalLimit = thermalLimit;
            GameTweaks = gameTweaks; BoostForeground = boostForeground;
        }

        public Preset Clone()
        {
            Preset c = new Preset(Name, BuiltIn, Mode, ThermalGuard, ThermalLimit, GameTweaks, BoostForeground);
            c.Description = Description;
            c.Off = Off;
            return c;
        }

        public Preset CopySettingsFrom(Preset other)
        {
            Mode = other.Mode; ThermalGuard = other.ThermalGuard; ThermalLimit = other.ThermalLimit;
            GameTweaks = other.GameTweaks; BoostForeground = other.BoostForeground;
            return this;
        }

        /// <summary>Identity of the option set; two presets with the same key do the same thing.</summary>
        public string Key
        {
            get
            {
                if (Off) return "off";
                return (Mode == "turbo" ? "t" : "s") + "|" + (ThermalGuard ? "1" : "0") + "|"
                    + ThermalLimit.ToString(CultureInfo.InvariantCulture) + "|"
                    + (GameTweaks ? "1" : "0") + "|" + (BoostForeground ? "1" : "0");
            }
        }

        public string Summary
        {
            get
            {
                if (Off) return "Optimization is paused while this app is in front";
                string mode = Mode == "turbo" ? "Turbo" : "Safe";
                string guard = ThermalGuard ? ("throttle at " + ThermalLimit + "\u00B0C") : "thermal guard off";
                string game = GameTweaks ? "Game Mode on, DVR off" : "capture settings left alone";
                string fg = BoostForeground ? "foreground priority boost" : "no priority boost";
                return mode + " \u00B7 " + guard + " \u00B7 " + game + " \u00B7 " + fg;
            }
        }

        /// <summary>Plain-language description: the built-in text, or one generated from the options for custom presets.</summary>
        public string Describe()
        {
            if (Off) return "Pauses optimization and returns Windows to its own settings while this app is in front.";
            if (!string.IsNullOrEmpty(Description)) return Description;
            if (Mode == "turbo")
                return "Turbo power plan with the 1 ms timer" + (BoostForeground ? " and foreground priority boost" : "") + ".";
            return "Safe boost with " + (GameTweaks ? "Game Mode on" : "game settings left alone") + (BoostForeground ? " and foreground priority boost." : " and no priority boost.");
        }

        /// <summary>Performance-impact wording for the preset card ("Low", "Moderate", "High").</summary>
        public string Impact
        {
            get
            {
                if (Off) return "Paused";
                if (Mode == "turbo") return "High";
                if (!GameTweaks && !BoostForeground) return "Low";
                return "Moderate";
            }
        }

        /// <summary>Zero-based level of the impact label, used to colour it.</summary>
        public int ImpactLevel
        {
            get
            {
                if (Off) return 0;
                if (Mode == "turbo") return 2;
                if (!GameTweaks && !BoostForeground) return 0;
                return 1;
            }
        }
    }

    /// <summary>Built-in presets + loading/saving the user's custom presets (presets.ini next to settings.ini).</summary>
    public static class PresetStore
    {
        public const int MaxCustom = 12;
        public const int MaxNameLength = 24;

        /// <summary>Preset name used by per-app profiles to pause optimization while an app is in front.</summary>
        public const string OffName = "Off";

        public static bool IsOffName(string name)
        {
            return string.Equals(PresetStore.CleanName(name), OffName, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The pseudo preset returned when resolving "Off".</summary>
        public static Preset OffPreset()
        {
            Preset p = new Preset(OffName, true, "safe", true, 88, false, false);
            p.Off = true;
            p.Description = "Pauses optimization and returns Windows to its own settings while this app is in front.";
            return p;
        }

        public static List<Preset> BuiltIns()
        {
            List<Preset> list = new List<Preset>();
            Preset balanced = new Preset("Balanced", true, "safe", true, 88, true, true);
            balanced.Description = "Daily driver: steady performance, thermal guard on and Game Mode enabled.";
            Preset gaming = new Preset("Gaming", true, "turbo", true, 88, true, true);
            gaming.Description = "Turbo power plan and 1 ms timer for smoother frame pacing, with the thermal guard watching.";
            Preset performance = new Preset("Performance", true, "turbo", true, 90, false, true);
            performance.Description = "Maximum headroom for heavy workloads; Windows game capture settings are left untouched.";
            Preset saving = new Preset("Power Saving", true, "safe", true, 78, false, false);
            saving.Description = "Keeps things cool and quiet on battery: no timer change, no priority boost, earlier thermal limit.";
            list.Add(balanced);
            list.Add(gaming);
            list.Add(performance);
            list.Add(saving);
            return list;
        }

        /// <summary>Names used by earlier versions, mapped to the current built-in names.</summary>
        public static string CanonicalName(string name)
        {
            string n = CleanName(name);
            if (n.Length == 0) return "";
            if (string.Equals(n, "Everyday", StringComparison.OrdinalIgnoreCase)) return "Balanced";
            if (string.Equals(n, "Creative", StringComparison.OrdinalIgnoreCase)) return "Performance";
            if (string.Equals(n, "Quiet", StringComparison.OrdinalIgnoreCase)) return "Power Saving";
            return n;
        }

        /// <summary>True when the name is a built-in name of an older version (Everyday / Creative / Quiet).</summary>
        public static bool IsLegacyName(string name)
        {
            string n = CleanName(name);
            return string.Equals(n, "Everyday", StringComparison.OrdinalIgnoreCase)
                || string.Equals(n, "Creative", StringComparison.OrdinalIgnoreCase)
                || string.Equals(n, "Quiet", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Built-in names plus legacy aliases and "Off": names a custom preset must not take.</summary>
        public static List<string> ReservedNames()
        {
            List<string> list = new List<string>();
            foreach (Preset p in BuiltIns()) list.Add(p.Name);
            list.Add("Everyday");
            list.Add("Creative");
            list.Add("Quiet");
            list.Add(OffName);
            return list;
        }

        public static string FilePath
        {
            get { return Path.Combine(Settings.DirPath, "presets.ini"); }
        }

        /// <summary>Cleans a user-typed name: trims, collapses whitespace, drops control characters, caps length.</summary>
        public static string CleanName(string raw)
        {
            if (raw == null) return "";
            StringBuilder sb = new StringBuilder();
            bool lastSpace = true;
            for (int i = 0; i < raw.Length && sb.Length < MaxNameLength; i++)
            {
                char c = raw[i];
                if (char.IsWhiteSpace(c) || char.IsControl(c))
                {
                    // tabs/newlines behave like spaces; other control characters are dropped
                    if (!char.IsControl(c) || c == '\t' || c == '\r' || c == '\n')
                    {
                        if (!lastSpace) { sb.Append(' '); lastSpace = true; }
                    }
                    continue;
                }
                sb.Append(c); lastSpace = false;
            }
            return sb.ToString().Trim();
        }

        public static bool NameTaken(IEnumerable<Preset> customs, IEnumerable<string> reserved, string name, string exceptName)
        {
            if (string.IsNullOrEmpty(name)) return true;
            if (customs != null)
            {
                foreach (Preset p in customs)
                {
                    if (exceptName != null && string.Equals(p.Name, exceptName, StringComparison.OrdinalIgnoreCase)) continue;
                    if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            if (reserved != null)
            {
                foreach (string r in reserved)
                    if (string.Equals(r, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public static List<Preset> LoadCustom()
        {
            List<Preset> list = new List<Preset>();
            try
            {
                if (!File.Exists(FilePath)) return list;
                string[] lines = File.ReadAllLines(FilePath, Encoding.UTF8);
                Preset cur = null;
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
                    if (line == "[preset]")
                    {
                        if (cur != null && Validate(cur)) list.Add(cur);
                        cur = new Preset();
                        cur.Name = ""; cur.Mode = "safe"; cur.ThermalGuard = true; cur.ThermalLimit = 88;
                        cur.GameTweaks = true; cur.BoostForeground = true; cur.BuiltIn = false;
                        continue;
                    }
                    if (cur == null) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    switch (k)
                    {
                        case "Name": cur.Name = CleanName(v); break;
                        case "Mode": cur.Mode = v == "turbo" ? "turbo" : "safe"; break;
                        case "ThermalGuard": cur.ThermalGuard = ParseBool(v, true); break;
                        case "ThermalLimit": cur.ThermalLimit = ClampLimit(ParseInt(v, 88)); break;
                        case "GameTweaks": cur.GameTweaks = ParseBool(v, true); break;
                        case "BoostForeground": cur.BoostForeground = ParseBool(v, true); break;
                    }
                }
                if (cur != null && Validate(cur)) list.Add(cur);

                // de-duplicate names case-insensitively, keep first occurrence
                List<Preset> unique = new List<Preset>();
                for (int i = 0; i < list.Count && unique.Count < MaxCustom; i++)
                {
                    bool dup = false;
                    for (int j = 0; j < unique.Count; j++)
                        if (string.Equals(unique[j].Name, list[i].Name, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                    if (!dup) unique.Add(list[i]);
                }
                return unique;
            }
            catch
            {
                return new List<Preset>();
            }
        }

        static bool Validate(Preset p)
        {
            return p != null && !string.IsNullOrEmpty(p.Name) && p.Name.Length <= MaxNameLength && !p.BuiltIn;
        }

        public static bool SaveCustom(List<Preset> customs)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# Optimizer custom presets - one [preset] block per entry");
                int count = 0;
                if (customs != null)
                {
                    foreach (Preset p in customs)
                    {
                        if (!Validate(p)) continue;
                        if (count >= MaxCustom) break;
                        sb.AppendLine("[preset]");
                        sb.AppendLine("Name=" + p.Name);
                        sb.AppendLine("Mode=" + (p.Mode == "turbo" ? "turbo" : "safe"));
                        sb.AppendLine("ThermalGuard=" + (p.ThermalGuard ? "true" : "false"));
                        sb.AppendLine("ThermalLimit=" + ClampLimit(p.ThermalLimit).ToString(CultureInfo.InvariantCulture));
                        sb.AppendLine("GameTweaks=" + (p.GameTweaks ? "true" : "false"));
                        sb.AppendLine("BoostForeground=" + (p.BoostForeground ? "true" : "false"));
                        count++;
                    }
                }
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(tmp, FilePath);
                return true;
            }
            catch { return false; }
        }

        public static int ClampLimit(int v)
        {
            if (v < 70) return 70;
            if (v > 95) return 95;
            return v;
        }

        static bool ParseBool(string v, bool def)
        {
            if (string.Equals(v, "true", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(v, "false", StringComparison.OrdinalIgnoreCase)) return false;
            return def;
        }

        static int ParseInt(string v, int def)
        {
            int r;
            if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out r)) return r;
            return def;
        }
    }
}
