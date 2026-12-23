using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Optimizer
{
    /// <summary>One rule: when this process is in the foreground, apply this preset (or "Off" to pause optimization).</summary>
    public sealed class AppProfile
    {
        public string Process = "";   // normalised exe name without ".exe", e.g. "cs2"
        public string Preset = "";    // preset name (built-in, custom) or "Off"

        public AppProfile() { }

        public AppProfile(string process, string preset)
        {
            Process = AppProfileStore.CleanProcess(process);
            Preset = AppProfileStore.CleanPresetName(preset);
        }

        public bool IsOff { get { return AppProfileStore.IsOff(Preset); } }
    }

    /// <summary>Per-app profiles stored in profiles.ini next to settings.ini.</summary>
    public static class AppProfileStore
    {
        public const int MaxProfiles = 24;
        public const int MaxProcessLength = 48;

        public static string FilePath
        {
            get { return Path.Combine(Settings.DirPath, "profiles.ini"); }
        }

        /// <summary>Accepts "cs2", "cs2.exe", "CS2.EXE", a quoted path or a full path; returns "cs2".</summary>
        public static string CleanProcess(string raw)
        {
            if (raw == null) return "";
            string s = raw.Trim();
            if (s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"') s = s.Substring(1, s.Length - 2).Trim();
            int slash = s.LastIndexOfAny(new char[] { '\\', '/' });
            if (slash >= 0) s = s.Substring(slash + 1);
            if (s.Length == 0) return "";
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < s.Length && sb.Length < MaxProcessLength; i++)
            {
                char c = s[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-' || c == '.' || c == ' ')
                    sb.Append(c);
            }
            string r = sb.ToString().Trim();
            if (r.Length > 4 && r.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) r = r.Substring(0, r.Length - 4).Trim();
            return r;
        }

        /// <summary>Display form: "cs2.exe".</summary>
        public static string Display(string process)
        {
            string p = CleanProcess(process);
            return p.Length == 0 ? "" : p + ".exe";
        }

        public static bool SameProcess(string a, string b)
        {
            return string.Equals(CleanProcess(a), CleanProcess(b), StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsOff(string preset)
        {
            return PresetStore.IsOffName(preset);
        }

        /// <summary>Cleans a preset name for a rule: keeps "Off", migrates renamed built-ins, trims the rest.</summary>
        public static string CleanPresetName(string raw)
        {
            string n = PresetStore.CleanName(raw);
            if (n.Length == 0) return "";
            if (PresetStore.IsOffName(n)) return PresetStore.OffName;
            if (PresetStore.IsLegacyName(n)) return PresetStore.CanonicalName(n);
            return n;
        }

        public static List<AppProfile> Load()
        {
            List<AppProfile> list = new List<AppProfile>();
            try
            {
                if (!File.Exists(FilePath)) return list;
                string[] lines = File.ReadAllLines(FilePath, Encoding.UTF8);
                AppProfile cur = null;
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line[0] == '#' || line[0] == ';') continue;
                    if (line == "[profile]")
                    {
                        AddIfValid(list, cur);
                        cur = new AppProfile();
                        continue;
                    }
                    if (cur == null) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    if (k == "Process") cur.Process = CleanProcess(v);
                    else if (k == "Preset") cur.Preset = CleanPresetName(v);
                }
                AddIfValid(list, cur);
            }
            catch
            {
                return new List<AppProfile>();
            }
            return list;
        }

        static void AddIfValid(List<AppProfile> list, AppProfile p)
        {
            if (p == null || p.Process.Length == 0 || p.Preset.Length == 0) return;
            for (int i = 0; i < list.Count; i++)
                if (SameProcess(list[i].Process, p.Process)) return; // keep the first rule for a process
            if (list.Count < MaxProfiles) list.Add(p);
        }

        public static bool Save(List<AppProfile> profiles)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# Optimizer app profiles - one [profile] block per entry");
                sb.AppendLine("# Process is the exe name without .exe (e.g. cs2 for cs2.exe); Preset is a preset name");
                int count = 0;
                HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (profiles != null)
                {
                    foreach (AppProfile p in profiles)
                    {
                        if (p == null) continue;
                        string proc = CleanProcess(p.Process);
                        string preset = CleanPresetName(p.Preset);
                        if (proc.Length == 0 || preset.Length == 0) continue;
                        if (!seen.Add(proc)) continue;
                        if (count >= MaxProfiles) break;
                        sb.AppendLine("[profile]");
                        sb.AppendLine("Process=" + proc);
                        sb.AppendLine("Preset=" + preset);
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

        /// <summary>
        /// Resolves a preset name against "Off", the built-ins (including legacy aliases such as "Quiet")
        /// and the user's custom presets (case-insensitive).
        /// </summary>
        public static Preset Resolve(string name, List<Preset> customs)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string n = PresetStore.CleanName(name);
            if (n.Length == 0) return null;
            if (PresetStore.IsOffName(n)) return PresetStore.OffPreset();
            string canon = PresetStore.CanonicalName(n);
            foreach (Preset p in PresetStore.BuiltIns())
                if (string.Equals(p.Name, canon, StringComparison.OrdinalIgnoreCase)) return p;
            if (customs != null)
            {
                foreach (Preset p in customs)
                    if (string.Equals(p.Name, n, StringComparison.OrdinalIgnoreCase) || string.Equals(p.Name, canon, StringComparison.OrdinalIgnoreCase)) return p;
            }
            return null;
        }
    }
}
