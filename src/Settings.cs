using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Optimizer
{
    /// <summary>
    /// Persistent user settings + the snapshot of original system values needed
    /// to undo every tweak (even after a crash / forced kill).
    /// </summary>
    public sealed class Settings
    {
        public bool Enabled = true;          // master boost switch
        public string Mode = "safe";         // "safe" | "turbo"
        public bool Autostart = true;        // run at Windows sign-in
        public bool ThermalGuard = true;     // auto throttle when hot
        public bool GameTweaks = true;       // Game Mode on, Game DVR capture off
        public bool BoostForeground = true;  // raise priority of the active app
        public int ThermalLimit = 88;        // degrees C before throttling
        public bool AutoUpdate = true;       // download and install new versions automatically
        public string SkipUpdateVersion = ""; // version the user pressed "Skip this version" on ("" = none)
        public long SnoozeUntilTicks = 0;    // UTC ticks until "Remind me later" hides a ready update (0 = not snoozed)
        public bool CrashGuard = true;       // slow the PC down and write a report when a crash looks imminent
        public bool FirstRun = true;         // show window + tray tip on first launch
        // system tweaks (1.8.0): each tweak can be switched off on its own
        public bool TweakPowerPlan = true;   // switch the Windows power plan with the boost mode
        public bool TweakTimer = true;       // request a 1 ms system timer in Turbo mode
        // per-app profiles (1.8.0): master switch for automatic profile switching
        public bool ProfilesEnabled = true;
        // appearance / behaviour (1.8.0)
        public string Theme = "dark";        // "dark" | "light"
        public bool Animations = true;       // subtle transitions in the window
        public bool MinimizeToTray = true;   // closing the window hides it to the tray
        public int TelemetryIntervalMs = 1000; // system monitoring refresh interval (500..5000)
        public bool Notifications = true;    // tray notifications for notable events
        public bool StartMinimized = false;  // start in the tray without showing the window
        // auto rules (1.6.0): switch presets by power source and daily time windows
        public bool AutoRules = false;
        public string RuleBattery = "Balanced";   // preset on battery ("" = no change)
        public string RuleAc = "Gaming";          // preset on AC ("" = no change)
        public string RuleSchedule = "18:00-23:00|Gaming;23:00-07:00|Power Saving"; // "HH:mm-HH:mm|Preset;..." windows
        // one-key global hotkey (1.6.0): off by default
        public bool HotkeyEnabled = false;
        public int HotkeyKey = 0;             // virtual-key code; 0 = not chosen yet (the app picks a free key)
        public string HotkeyAction = "toggle"; // toggle | window | preset
        // RAM SAVER (1.7.0): free memory automatically when use reaches the threshold
        public bool RamSaverAuto = false;
        public int RamSaverThreshold = RamSaver.DefaultThreshold; // percent of RAM in use

        // ---- snapshot of original system state (so we can always undo) ----
        public bool SnapshotValid = false;
        public string OrigPowerPlan = "";
        public int RegAllowAutoGameMode = -1;    // -1 = value did not exist
        public int RegAutoGameModeEnabled = -1;
        public int RegGameDvrEnabled = -1;
        public int RegAppCaptureEnabled = -1;
        public string ThrottledScheme = "";      // scheme we changed PROCTHROTTLEMAX on
        public int ThrottleOrigAc = -1;
        public int ThrottleOrigDc = -1;
        public string CrashCapScheme = "";       // scheme the crash guard capped PROCTHROTTLEMAX on
        public int CrashCapOrigAc = -1;
        public int CrashCapOrigDc = -1;
        public string UltimateScheme = "";       // Ultimate Performance plan duplicated for Turbo (reused, never duplicated twice)

        /// <summary>Used by the self-test so it never touches the real user settings.</summary>
        public static string OverridePath = null;

        public static string DirPath
        {
            get
            {
                string p;
                if (OverridePath != null) p = Path.GetDirectoryName(OverridePath);
                else p = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Optimizer");
                try { if (!Directory.Exists(p)) Directory.CreateDirectory(p); } catch { }
                return p;
            }
        }

        public static string FilePath
        {
            get { return OverridePath != null ? OverridePath : Path.Combine(DirPath, "settings.ini"); }
        }

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) return s;
                string[] lines = File.ReadAllLines(FilePath, Encoding.UTF8);
                for (int n = 0; n < lines.Length; n++)
                {
                    string line = lines[n].Trim();
                    if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    s.Apply(k, v);
                }
            }
            catch
            {
                // corrupt or unreadable settings: keep defaults rather than crashing
            }
            s.Sanitize();
            return s;
        }

        /// <summary>Applies one key=value preference pair (unknown keys and junk values are ignored).</summary>
        public void Apply(string k, string v)
        {
            switch (k)
            {
                case "Enabled": Enabled = ParseBool(v, Enabled); break;
                case "Mode": Mode = (v == "turbo") ? "turbo" : "safe"; break;
                case "Autostart": Autostart = ParseBool(v, Autostart); break;
                case "ThermalGuard": ThermalGuard = ParseBool(v, ThermalGuard); break;
                case "GameTweaks": GameTweaks = ParseBool(v, GameTweaks); break;
                case "BoostForeground": BoostForeground = ParseBool(v, BoostForeground); break;
                case "ThermalLimit": ThermalLimit = ParseInt(v, ThermalLimit); break;
                case "AutoUpdate": AutoUpdate = ParseBool(v, AutoUpdate); break;
                case "SkipUpdateVersion": SkipUpdateVersion = (v ?? "").Trim(); break;
                case "SnoozeUntilTicks":
                    {
                        long n;
                        if (long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && n >= 0) SnoozeUntilTicks = n;
                        break;
                    }
                case "CrashGuard": CrashGuard = ParseBool(v, CrashGuard); break;
                case "FirstRun": FirstRun = ParseBool(v, FirstRun); break;
                case "TweakPowerPlan": TweakPowerPlan = ParseBool(v, TweakPowerPlan); break;
                case "TweakTimer": TweakTimer = ParseBool(v, TweakTimer); break;
                case "ProfilesEnabled": ProfilesEnabled = ParseBool(v, ProfilesEnabled); break;
                case "Theme": Theme = CleanTheme(v); break;
                case "Animations": Animations = ParseBool(v, Animations); break;
                case "MinimizeToTray": MinimizeToTray = ParseBool(v, MinimizeToTray); break;
                case "TelemetryIntervalMs": TelemetryIntervalMs = ParseInt(v, TelemetryIntervalMs); break;
                case "Notifications": Notifications = ParseBool(v, Notifications); break;
                case "StartMinimized": StartMinimized = ParseBool(v, StartMinimized); break;
                case "AutoRules": AutoRules = ParseBool(v, AutoRules); break;
                case "RuleBattery": RuleBattery = v; break;
                case "RuleAc": RuleAc = v; break;
                case "RuleSchedule": RuleSchedule = v; break;
                case "HotkeyEnabled": HotkeyEnabled = ParseBool(v, HotkeyEnabled); break;
                case "HotkeyKey": HotkeyKey = ParseInt(v, HotkeyKey); break;
                case "HotkeyAction": HotkeyAction = v; break;
                case "RamSaverAuto": RamSaverAuto = ParseBool(v, RamSaverAuto); break;
                case "RamSaverThreshold": RamSaverThreshold = ParseInt(v, RamSaverThreshold); break;
                case "SnapshotValid": SnapshotValid = ParseBool(v, SnapshotValid); break;
                case "OrigPowerPlan": OrigPowerPlan = v; break;
                case "RegAllowAutoGameMode": RegAllowAutoGameMode = ParseInt(v, RegAllowAutoGameMode); break;
                case "RegAutoGameModeEnabled": RegAutoGameModeEnabled = ParseInt(v, RegAutoGameModeEnabled); break;
                case "RegGameDvrEnabled": RegGameDvrEnabled = ParseInt(v, RegGameDvrEnabled); break;
                case "RegAppCaptureEnabled": RegAppCaptureEnabled = ParseInt(v, RegAppCaptureEnabled); break;
                case "ThrottledScheme": ThrottledScheme = v; break;
                case "ThrottleOrigAc": ThrottleOrigAc = ParseInt(v, ThrottleOrigAc); break;
                case "ThrottleOrigDc": ThrottleOrigDc = ParseInt(v, ThrottleOrigDc); break;
                case "CrashCapScheme": CrashCapScheme = v; break;
                case "CrashCapOrigAc": CrashCapOrigAc = ParseInt(v, CrashCapOrigAc); break;
                case "CrashCapOrigDc": CrashCapOrigDc = ParseInt(v, CrashCapOrigDc); break;
                case "UltimateScheme": UltimateScheme = v; break;
            }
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

        public static string CleanTheme(string v)
        {
            return string.Equals((v ?? "").Trim(), "light", StringComparison.OrdinalIgnoreCase) ? "light" : "dark";
        }

        public static int ClampInterval(int ms)
        {
            if (ms < 500) return 500;
            if (ms > 5000) return 5000;
            return ms;
        }

        /// <summary>Clamps and normalises every preference so the object is always in a valid state.</summary>
        public void Sanitize()
        {
            if (Mode != "turbo") Mode = "safe";
            if (ThermalLimit < 70) ThermalLimit = 70;
            if (ThermalLimit > 95) ThermalLimit = 95;
            if (SkipUpdateVersion == null) SkipUpdateVersion = "";
            if (SnoozeUntilTicks < 0) SnoozeUntilTicks = 0;
            if (RuleBattery == null) RuleBattery = "";
            if (RuleAc == null) RuleAc = "";
            if (RuleSchedule == null) RuleSchedule = "";
            // stored preset names: migrate renamed built-ins (Everyday -> Balanced, Creative -> Performance, Quiet -> Power Saving)
            RuleBattery = PresetStore.CanonicalName(RuleBattery);
            RuleAc = PresetStore.CanonicalName(RuleAc);
            if (RuleSchedule.Length > 0) RuleSchedule = Optimizer.AutoRules.MigrateSchedule(RuleSchedule);
            if (HotkeyKey < 0 || HotkeyKey > 254) HotkeyKey = 0;
            HotkeyAction = Hotkeys.CleanAction(HotkeyAction);
            RamSaverThreshold = RamSaver.ClampThreshold(RamSaverThreshold);
            Theme = CleanTheme(Theme);
            TelemetryIntervalMs = ClampInterval(TelemetryIntervalMs);
        }

        public void Save()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# Optimizer settings");
                sb.AppendLine("Enabled=" + (Enabled ? "true" : "false"));
                sb.AppendLine("Mode=" + Mode);
                sb.AppendLine("Autostart=" + (Autostart ? "true" : "false"));
                sb.AppendLine("ThermalGuard=" + (ThermalGuard ? "true" : "false"));
                sb.AppendLine("GameTweaks=" + (GameTweaks ? "true" : "false"));
                sb.AppendLine("BoostForeground=" + (BoostForeground ? "true" : "false"));
                sb.AppendLine("ThermalLimit=" + ThermalLimit.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("AutoUpdate=" + (AutoUpdate ? "true" : "false"));
                sb.AppendLine("SkipUpdateVersion=" + (SkipUpdateVersion ?? ""));
                sb.AppendLine("SnoozeUntilTicks=" + SnoozeUntilTicks.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("CrashGuard=" + (CrashGuard ? "true" : "false"));
                sb.AppendLine("FirstRun=" + (FirstRun ? "true" : "false"));
                sb.AppendLine("TweakPowerPlan=" + (TweakPowerPlan ? "true" : "false"));
                sb.AppendLine("TweakTimer=" + (TweakTimer ? "true" : "false"));
                sb.AppendLine("ProfilesEnabled=" + (ProfilesEnabled ? "true" : "false"));
                sb.AppendLine("Theme=" + CleanTheme(Theme));
                sb.AppendLine("Animations=" + (Animations ? "true" : "false"));
                sb.AppendLine("MinimizeToTray=" + (MinimizeToTray ? "true" : "false"));
                sb.AppendLine("TelemetryIntervalMs=" + TelemetryIntervalMs.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("Notifications=" + (Notifications ? "true" : "false"));
                sb.AppendLine("StartMinimized=" + (StartMinimized ? "true" : "false"));
                sb.AppendLine("AutoRules=" + (AutoRules ? "true" : "false"));
                sb.AppendLine("RuleBattery=" + (RuleBattery ?? ""));
                sb.AppendLine("RuleAc=" + (RuleAc ?? ""));
                sb.AppendLine("RuleSchedule=" + (RuleSchedule ?? ""));
                sb.AppendLine("HotkeyEnabled=" + (HotkeyEnabled ? "true" : "false"));
                sb.AppendLine("HotkeyKey=" + HotkeyKey.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("HotkeyAction=" + Hotkeys.CleanAction(HotkeyAction));
                sb.AppendLine("RamSaverAuto=" + (RamSaverAuto ? "true" : "false"));
                sb.AppendLine("RamSaverThreshold=" + RamSaverThreshold.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("SnapshotValid=" + (SnapshotValid ? "true" : "false"));
                sb.AppendLine("OrigPowerPlan=" + (OrigPowerPlan ?? ""));
                sb.AppendLine("RegAllowAutoGameMode=" + RegAllowAutoGameMode.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("RegAutoGameModeEnabled=" + RegAutoGameModeEnabled.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("RegGameDvrEnabled=" + RegGameDvrEnabled.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("RegAppCaptureEnabled=" + RegAppCaptureEnabled.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("ThrottledScheme=" + (ThrottledScheme ?? ""));
                sb.AppendLine("ThrottleOrigAc=" + ThrottleOrigAc.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("ThrottleOrigDc=" + ThrottleOrigDc.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("CrashCapScheme=" + (CrashCapScheme ?? ""));
                sb.AppendLine("CrashCapOrigAc=" + CrashCapOrigAc.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("CrashCapOrigDc=" + CrashCapOrigDc.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("UltimateScheme=" + (UltimateScheme ?? ""));

                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(tmp, FilePath);
            }
            catch
            {
                // settings save failure must never take the app down
            }
        }
    }
}
