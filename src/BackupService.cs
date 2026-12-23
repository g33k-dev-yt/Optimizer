using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Optimizer
{
    /// <summary>Everything a backup file carries: user preferences, custom presets and app profiles.</summary>
    public sealed class BackupData
    {
        public Settings Settings = new Settings();
        public List<Preset> Presets = new List<Preset>();
        public List<AppProfile> Profiles = new List<AppProfile>();
        public string ExportedAt = "";
        public string AppVersion = "";
    }

    /// <summary>
    /// Backup &amp; import (1.8.0): exports the user's settings, custom presets and app profiles as a single
    /// readable .json (or .ini) file and imports it back. Machine-specific snapshot values (original power
    /// plan, registry backups, throttle state) are deliberately never exported.
    /// </summary>
    public static class BackupService
    {
        public const int FormatVersion = 1;
        public const string AppTag = "Optimizer";

        static readonly List<string> ReservedNames = PresetStore.ReservedNames();

        /// <summary>The preference keys that travel in a backup, in a stable order.</summary>
        public static readonly string[] PreferenceKeys = new string[]
        {
            "Enabled", "Mode", "Autostart", "ThermalGuard", "ThermalLimit", "GameTweaks", "BoostForeground",
            "TweakPowerPlan", "TweakTimer", "CrashGuard", "ProfilesEnabled",
            "Theme", "Animations", "MinimizeToTray", "TelemetryIntervalMs", "Notifications", "StartMinimized",
            "AutoUpdate", "AutoRules", "RuleBattery", "RuleAc", "RuleSchedule",
            "HotkeyEnabled", "HotkeyKey", "HotkeyAction", "RamSaverAuto", "RamSaverThreshold"
        };

        // ---------------------------------------------------------------- export

        /// <summary>Snapshot of the preferences (never the machine snapshot) plus copies of the custom presets and profiles.</summary>
        public static BackupData Capture(Settings s, List<Preset> customs, List<AppProfile> profiles)
        {
            BackupData d = new BackupData();
            d.AppVersion = UpdateService.CurrentVersionText;
            d.ExportedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            Settings copy = new Settings();
            if (s != null) CopyPreferences(s, copy);
            copy.Sanitize();
            d.Settings = copy;
            if (customs != null)
            {
                for (int i = 0; i < customs.Count && d.Presets.Count < PresetStore.MaxCustom; i++)
                {
                    Preset p = customs[i];
                    if (p == null || p.BuiltIn) continue;
                    string name = PresetStore.CleanName(p.Name);
                    if (name.Length == 0 || PresetStore.IsLegacyName(name) || PresetStore.IsOffName(name)) continue;
                    if (PresetStore.NameTaken(d.Presets, ReservedNames, name, null)) continue;
                    Preset c = new Preset(name, false, p.Mode, p.ThermalGuard, PresetStore.ClampLimit(p.ThermalLimit), p.GameTweaks, p.BoostForeground);
                    d.Presets.Add(c);
                }
            }
            if (profiles != null)
            {
                for (int i = 0; i < profiles.Count && d.Profiles.Count < AppProfileStore.MaxProfiles; i++)
                {
                    AppProfile p = profiles[i];
                    if (p == null) continue;
                    string proc = AppProfileStore.CleanProcess(p.Process);
                    string preset = AppProfileStore.CleanPresetName(p.Preset);
                    if (proc.Length == 0 || preset.Length == 0) continue;
                    bool dup = false;
                    for (int k = 0; k < d.Profiles.Count; k++)
                        if (AppProfileStore.SameProcess(d.Profiles[k].Process, proc)) { dup = true; break; }
                    if (dup) continue;
                    d.Profiles.Add(new AppProfile(proc, preset));
                }
            }
            return d;
        }

        public static string ExportJson(Settings s, List<Preset> customs, List<AppProfile> profiles)
        {
            return ExportJson(Capture(s, customs, profiles));
        }

        public static string ExportJson(BackupData d)
        {
            BackupData data = d ?? new BackupData();
            StringBuilder sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"app\": ").Append(MiniJson.Quote(AppTag)).Append(",\n");
            sb.Append("  \"format\": ").Append(FormatVersion.ToString(CultureInfo.InvariantCulture)).Append(",\n");
            sb.Append("  \"version\": ").Append(MiniJson.Quote(data.AppVersion ?? "")).Append(",\n");
            sb.Append("  \"exportedAt\": ").Append(MiniJson.Quote(data.ExportedAt ?? "")).Append(",\n");

            sb.Append("  \"settings\": {\n");
            List<KeyValuePair<string, string>> pairs = Pairs(data.Settings);
            for (int i = 0; i < pairs.Count; i++)
            {
                string v = pairs[i].Value ?? "";
                string json;
                if (pairs[i].Key == "Enabled" || pairs[i].Key == "Autostart" || pairs[i].Key == "ThermalGuard"
                    || pairs[i].Key == "GameTweaks" || pairs[i].Key == "BoostForeground" || pairs[i].Key == "TweakPowerPlan"
                    || pairs[i].Key == "TweakTimer" || pairs[i].Key == "CrashGuard" || pairs[i].Key == "ProfilesEnabled"
                    || pairs[i].Key == "Animations" || pairs[i].Key == "MinimizeToTray" || pairs[i].Key == "Notifications"
                    || pairs[i].Key == "StartMinimized" || pairs[i].Key == "AutoUpdate" || pairs[i].Key == "AutoRules"
                    || pairs[i].Key == "HotkeyEnabled" || pairs[i].Key == "RamSaverAuto")
                    json = v == "True" || v == "true" ? "true" : "false";
                else if (pairs[i].Key == "ThermalLimit" || pairs[i].Key == "TelemetryIntervalMs" || pairs[i].Key == "HotkeyKey" || pairs[i].Key == "RamSaverThreshold")
                    json = v;
                else
                    json = MiniJson.Quote(v);
                sb.Append("    ").Append(MiniJson.Quote(pairs[i].Key)).Append(": ").Append(json);
                sb.Append(i < pairs.Count - 1 ? ",\n" : "\n");
            }
            sb.Append("  },\n");

            sb.Append("  \"presets\": [");
            for (int i = 0; i < data.Presets.Count; i++)
            {
                Preset p = data.Presets[i];
                sb.Append(i == 0 ? "\n" : ",\n");
                sb.Append("    { \"Name\": ").Append(MiniJson.Quote(p.Name))
                  .Append(", \"Mode\": ").Append(MiniJson.Quote(p.Mode == "turbo" ? "turbo" : "safe"))
                  .Append(", \"ThermalGuard\": ").Append(MiniJson.FormatBool(p.ThermalGuard))
                  .Append(", \"ThermalLimit\": ").Append(PresetStore.ClampLimit(p.ThermalLimit).ToString(CultureInfo.InvariantCulture))
                  .Append(", \"GameTweaks\": ").Append(MiniJson.FormatBool(p.GameTweaks))
                  .Append(", \"BoostForeground\": ").Append(MiniJson.FormatBool(p.BoostForeground))
                  .Append(" }");
            }
            sb.Append(data.Presets.Count > 0 ? "\n  ],\n" : "],\n");

            sb.Append("  \"profiles\": [");
            for (int i = 0; i < data.Profiles.Count; i++)
            {
                AppProfile p = data.Profiles[i];
                sb.Append(i == 0 ? "\n" : ",\n");
                sb.Append("    { \"Process\": ").Append(MiniJson.Quote(p.Process))
                  .Append(", \"Preset\": ").Append(MiniJson.Quote(p.Preset)).Append(" }");
            }
            sb.Append(data.Profiles.Count > 0 ? "\n  ]\n" : "]\n");
            sb.Append("}\n");
            return sb.ToString();
        }

        public static string ExportIni(Settings s, List<Preset> customs, List<AppProfile> profiles)
        {
            return ExportIni(Capture(s, customs, profiles));
        }

        public static string ExportIni(BackupData d)
        {
            BackupData data = d ?? new BackupData();
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# Optimizer backup - settings, custom presets and app profiles");
            sb.AppendLine("# version=" + (data.AppVersion ?? "") + "  exported=" + (data.ExportedAt ?? ""));
            sb.AppendLine("[settings]");
            List<KeyValuePair<string, string>> pairs = Pairs(data.Settings);
            for (int i = 0; i < pairs.Count; i++)
            {
                string v = (pairs[i].Value ?? "").Replace("\r", " ").Replace("\n", " ");
                sb.AppendLine(pairs[i].Key + "=" + v);
            }
            for (int i = 0; i < data.Presets.Count; i++)
            {
                Preset p = data.Presets[i];
                sb.AppendLine("[preset]");
                sb.AppendLine("Name=" + p.Name.Replace("\r", " ").Replace("\n", " "));
                sb.AppendLine("Mode=" + (p.Mode == "turbo" ? "turbo" : "safe"));
                sb.AppendLine("ThermalGuard=" + (p.ThermalGuard ? "true" : "false"));
                sb.AppendLine("ThermalLimit=" + PresetStore.ClampLimit(p.ThermalLimit).ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("GameTweaks=" + (p.GameTweaks ? "true" : "false"));
                sb.AppendLine("BoostForeground=" + (p.BoostForeground ? "true" : "false"));
            }
            for (int i = 0; i < data.Profiles.Count; i++)
            {
                AppProfile p = data.Profiles[i];
                sb.AppendLine("[profile]");
                sb.AppendLine("Process=" + p.Process);
                sb.AppendLine("Preset=" + p.Preset);
            }
            return sb.ToString();
        }

        /// <summary>Key/value pairs of the preferences that travel in a backup.</summary>
        public static List<KeyValuePair<string, string>> Pairs(Settings s)
        {
            List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>();
            if (s == null) return list;
            Action<string, string> add = delegate(string k, string v) { list.Add(new KeyValuePair<string, string>(k, v ?? "")); };
            add("Enabled", s.Enabled ? "true" : "false");
            add("Mode", s.Mode == "turbo" ? "turbo" : "safe");
            add("Autostart", s.Autostart ? "true" : "false");
            add("ThermalGuard", s.ThermalGuard ? "true" : "false");
            add("ThermalLimit", PresetStore.ClampLimit(s.ThermalLimit).ToString(CultureInfo.InvariantCulture));
            add("GameTweaks", s.GameTweaks ? "true" : "false");
            add("BoostForeground", s.BoostForeground ? "true" : "false");
            add("TweakPowerPlan", s.TweakPowerPlan ? "true" : "false");
            add("TweakTimer", s.TweakTimer ? "true" : "false");
            add("CrashGuard", s.CrashGuard ? "true" : "false");
            add("ProfilesEnabled", s.ProfilesEnabled ? "true" : "false");
            add("Theme", Settings.CleanTheme(s.Theme));
            add("Animations", s.Animations ? "true" : "false");
            add("MinimizeToTray", s.MinimizeToTray ? "true" : "false");
            add("TelemetryIntervalMs", Settings.ClampInterval(s.TelemetryIntervalMs).ToString(CultureInfo.InvariantCulture));
            add("Notifications", s.Notifications ? "true" : "false");
            add("StartMinimized", s.StartMinimized ? "true" : "false");
            add("AutoUpdate", s.AutoUpdate ? "true" : "false");
            add("AutoRules", s.AutoRules ? "true" : "false");
            add("RuleBattery", s.RuleBattery ?? "");
            add("RuleAc", s.RuleAc ?? "");
            add("RuleSchedule", s.RuleSchedule ?? "");
            add("HotkeyEnabled", s.HotkeyEnabled ? "true" : "false");
            add("HotkeyKey", s.HotkeyKey.ToString(CultureInfo.InvariantCulture));
            add("HotkeyAction", Hotkeys.CleanAction(s.HotkeyAction));
            add("RamSaverAuto", s.RamSaverAuto ? "true" : "false");
            add("RamSaverThreshold", RamSaver.ClampThreshold(s.RamSaverThreshold).ToString(CultureInfo.InvariantCulture));
            return list;
        }

        /// <summary>Copies only the preference fields (never the snapshot of original system values).</summary>
        public static void CopyPreferences(Settings from, Settings to)
        {
            if (from == null || to == null) return;
            to.Enabled = from.Enabled;
            to.Mode = from.Mode == "turbo" ? "turbo" : "safe";
            to.Autostart = from.Autostart;
            to.ThermalGuard = from.ThermalGuard;
            to.ThermalLimit = PresetStore.ClampLimit(from.ThermalLimit);
            to.GameTweaks = from.GameTweaks;
            to.BoostForeground = from.BoostForeground;
            to.TweakPowerPlan = from.TweakPowerPlan;
            to.TweakTimer = from.TweakTimer;
            to.CrashGuard = from.CrashGuard;
            to.ProfilesEnabled = from.ProfilesEnabled;
            to.Theme = Settings.CleanTheme(from.Theme);
            to.Animations = from.Animations;
            to.MinimizeToTray = from.MinimizeToTray;
            to.TelemetryIntervalMs = Settings.ClampInterval(from.TelemetryIntervalMs);
            to.Notifications = from.Notifications;
            to.StartMinimized = from.StartMinimized;
            to.AutoUpdate = from.AutoUpdate;
            to.AutoRules = from.AutoRules;
            to.RuleBattery = from.RuleBattery ?? "";
            to.RuleAc = from.RuleAc ?? "";
            to.RuleSchedule = from.RuleSchedule ?? "";
            to.HotkeyEnabled = from.HotkeyEnabled;
            to.HotkeyKey = from.HotkeyKey;
            to.HotkeyAction = Hotkeys.CleanAction(from.HotkeyAction);
            to.RamSaverAuto = from.RamSaverAuto;
            to.RamSaverThreshold = RamSaver.ClampThreshold(from.RamSaverThreshold);
        }

        // ---------------------------------------------------------------- import

        /// <summary>Detects the format (JSON when the text starts with '{', otherwise INI) and imports it.</summary>
        public static bool Import(string text, out BackupData data, out string error)
        {
            data = null;
            error = "";
            if (string.IsNullOrEmpty(text) || text.Trim().Length == 0)
            {
                error = "The file is empty.";
                return false;
            }
            string trimmed = text.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            if (trimmed.Length > 0 && trimmed[0] == '{') return ImportJson(text, out data, out error);
            return ImportIni(text, out data, out error);
        }

        public static bool ImportJson(string text, out BackupData data, out string error)
        {
            data = null;
            error = "";
            object rootObj;
            if (!MiniJson.TryParse(text, out rootObj, out error))
            {
                error = "This is not a valid backup file (" + error + ").";
                return false;
            }
            Dictionary<string, object> root = rootObj as Dictionary<string, object>;
            if (root == null)
            {
                error = "This is not an Optimizer backup file.";
                return false;
            }
            object appObj, fmtObj;
            if (root.TryGetValue("app", out appObj) && appObj != null)
            {
                string app = MiniJson.AsString(appObj);
                if (!string.Equals(app, AppTag, StringComparison.OrdinalIgnoreCase))
                {
                    error = "This backup belongs to another program.";
                    return false;
                }
            }
            if (root.TryGetValue("format", out fmtObj) && fmtObj is double)
            {
                double fmt = (double)fmtObj;
                if (fmt > FormatVersion)
                {
                    error = "This backup was made by a newer version of Optimizer.";
                    return false;
                }
            }
            BackupData d = new BackupData();
            object verObj, atObj;
            if (root.TryGetValue("version", out verObj)) d.AppVersion = MiniJson.AsString(verObj) ?? "";
            if (root.TryGetValue("exportedAt", out atObj)) d.ExportedAt = MiniJson.AsString(atObj) ?? "";

            Dictionary<string, object> setMap;
            if (!MiniJson.TryGetObject(rootObj, "settings", out setMap))
            {
                error = "The backup has no settings section.";
                return false;
            }
            Settings s = new Settings();
            foreach (KeyValuePair<string, object> kv in setMap)
            {
                string v = MiniJson.AsString(kv.Value);
                if (v != null) s.Apply(kv.Key, v);
            }
            s.Sanitize();
            d.Settings = s;

            object presetsObj;
            if (root.TryGetValue("presets", out presetsObj))
            {
                List<object> arr = presetsObj as List<object>;
                if (arr != null)
                {
                    for (int i = 0; i < arr.Count && d.Presets.Count < PresetStore.MaxCustom; i++)
                    {
                        Dictionary<string, object> pm = arr[i] as Dictionary<string, object>;
                        if (pm == null) continue;
                        Preset p = PresetFromMap(pm);
                        if (p != null && !PresetStore.NameTaken(d.Presets, ReservedNames, p.Name, null)) d.Presets.Add(p);
                    }
                }
            }
            object profilesObj;
            if (root.TryGetValue("profiles", out profilesObj))
            {
                List<object> arr = profilesObj as List<object>;
                if (arr != null)
                {
                    for (int i = 0; i < arr.Count && d.Profiles.Count < AppProfileStore.MaxProfiles; i++)
                    {
                        Dictionary<string, object> pm = arr[i] as Dictionary<string, object>;
                        if (pm == null) continue;
                        AddProfile(d.Profiles, MapStr(pm, "Process"), MapStr(pm, "Preset"));
                    }
                }
            }
            data = d;
            return true;
        }

        static Preset PresetFromMap(Dictionary<string, object> m)
        {
            string name = PresetStore.CleanName(MapStr(m, "Name"));
            if (name.Length == 0 || PresetStore.IsLegacyName(name) || PresetStore.IsOffName(name)) return null;
            string mode = MapStr(m, "Mode");
            bool guard = MapBool(m, "ThermalGuard", true);
            int limit = PresetStore.ClampLimit(MapInt(m, "ThermalLimit", 88));
            bool game = MapBool(m, "GameTweaks", true);
            bool fg = MapBool(m, "BoostForeground", true);
            return new Preset(name, false, mode, guard, limit, game, fg);
        }

        static string MapStr(Dictionary<string, object> m, string key)
        {
            object o;
            if (m == null || !m.TryGetValue(key, out o)) return "";
            return MiniJson.AsString(o) ?? "";
        }

        static bool MapBool(Dictionary<string, object> m, string key, bool def)
        {
            object o;
            if (m == null || !m.TryGetValue(key, out o)) return def;
            if (o is bool) return (bool)o;
            string s = MiniJson.AsString(o);
            if (string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(s, "false", StringComparison.OrdinalIgnoreCase)) return false;
            return def;
        }

        static int MapInt(Dictionary<string, object> m, string key, int def)
        {
            object o;
            if (m == null || !m.TryGetValue(key, out o)) return def;
            if (o is double)
            {
                double d = (double)o;
                if (d >= int.MinValue && d <= int.MaxValue) return (int)Math.Round(d);
                return def;
            }
            string s = MiniJson.AsString(o);
            int r;
            if (s != null && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out r)) return r;
            return def;
        }

        static void AddProfile(List<AppProfile> list, string rawProcess, string rawPreset)
        {
            string proc = AppProfileStore.CleanProcess(rawProcess);
            string preset = AppProfileStore.CleanPresetName(rawPreset);
            if (proc.Length == 0 || preset.Length == 0) return;
            for (int i = 0; i < list.Count; i++)
                if (AppProfileStore.SameProcess(list[i].Process, proc)) return;
            list.Add(new AppProfile(proc, preset));
        }

        public static bool ImportIni(string text, out BackupData data, out string error)
        {
            data = null;
            error = "";
            if (text == null) { error = "The file is empty."; return false; }
            Settings s = new Settings();
            List<Preset> presets = new List<Preset>();
            List<AppProfile> profiles = new List<AppProfile>();
            Preset curPreset = null;
            string curProfileProcess = null;
            string curProfilePreset = null;
            string section = "";
            bool sawSettings = false;
            bool sawAny = false;

            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int n = 0; n < lines.Length; n++)
            {
                string line = lines[n].Trim();
                if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
                if (line.Length > 2 && line[0] == '[' && line[line.Length - 1] == ']')
                {
                    if (curPreset != null) { FlushPreset(presets, curPreset); curPreset = null; }
                    if (curProfileProcess != null) { AddProfile(profiles, curProfileProcess, curProfilePreset ?? ""); curProfileProcess = null; curProfilePreset = null; }
                    section = line.Substring(1, line.Length - 2).Trim().ToLowerInvariant();
                    sawAny = true;
                    if (section == "settings") sawSettings = true;
                    else if (section == "preset") { curPreset = new Preset(); curPreset.Mode = "safe"; curPreset.ThermalGuard = true; curPreset.ThermalLimit = 88; curPreset.GameTweaks = true; curPreset.BoostForeground = true; }
                    else if (section == "profile") { curProfileProcess = ""; curProfilePreset = ""; }
                    else section = "";
                    continue;
                }
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq).Trim();
                string v = line.Substring(eq + 1).Trim();
                if (section == "settings")
                {
                    s.Apply(k, v);
                }
                else if (section == "preset" && curPreset != null)
                {
                    if (string.Equals(k, "Name", StringComparison.OrdinalIgnoreCase)) curPreset.Name = PresetStore.CleanName(v);
                    else if (string.Equals(k, "Mode", StringComparison.OrdinalIgnoreCase)) curPreset.Mode = string.Equals(v, "turbo", StringComparison.OrdinalIgnoreCase) ? "turbo" : "safe";
                    else if (string.Equals(k, "ThermalGuard", StringComparison.OrdinalIgnoreCase)) curPreset.ThermalGuard = ParseBool(v, true);
                    else if (string.Equals(k, "ThermalLimit", StringComparison.OrdinalIgnoreCase)) curPreset.ThermalLimit = PresetStore.ClampLimit(ParseInt(v, 88));
                    else if (string.Equals(k, "GameTweaks", StringComparison.OrdinalIgnoreCase)) curPreset.GameTweaks = ParseBool(v, true);
                    else if (string.Equals(k, "BoostForeground", StringComparison.OrdinalIgnoreCase)) curPreset.BoostForeground = ParseBool(v, true);
                }
                else if (section == "profile")
                {
                    if (string.Equals(k, "Process", StringComparison.OrdinalIgnoreCase)) curProfileProcess = AppProfileStore.CleanProcess(v);
                    else if (string.Equals(k, "Preset", StringComparison.OrdinalIgnoreCase)) curProfilePreset = v;
                }
            }
            if (curPreset != null) FlushPreset(presets, curPreset);
            if (curProfileProcess != null) AddProfile(profiles, curProfileProcess, curProfilePreset ?? "");

            if (!sawAny)
            {
                error = "This is not an Optimizer backup file.";
                return false;
            }
            if (!sawSettings && presets.Count == 0 && profiles.Count == 0)
            {
                error = "The backup file contains no Optimizer settings.";
                return false;
            }
            s.Sanitize();
            BackupData d = new BackupData();
            d.Settings = s;
            d.Presets = presets;
            d.Profiles = profiles;
            data = d;
            return true;
        }

        static void FlushPreset(List<Preset> list, Preset p)
        {
            if (p == null || list.Count >= PresetStore.MaxCustom) return;
            string name = PresetStore.CleanName(p.Name);
            if (name.Length == 0 || PresetStore.IsLegacyName(name) || PresetStore.IsOffName(name)) return;
            if (PresetStore.NameTaken(list, ReservedNames, name, null)) return;
            p.Name = name;
            p.BuiltIn = false;
            p.ThermalLimit = PresetStore.ClampLimit(p.ThermalLimit);
            list.Add(p);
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
