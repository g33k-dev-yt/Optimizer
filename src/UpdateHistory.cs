using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Optimizer
{
    public sealed class UpdateHistoryEntry
    {
        public string Version = "";
        public string From = "";
        public string When = "";
    }

    /// <summary>
    /// Small record of the versions Optimizer installed over this exe (%APPDATA%\Optimizer\update-history.ini).
    /// Newest first, one "version|from|yyyy-MM-dd HH:mm" line per install, capped at MaxEntries.
    /// </summary>
    public static class UpdateHistory
    {
        public const int MaxEntries = 20;

        public static string FilePath { get { return Path.Combine(Settings.DirPath, "update-history.ini"); } }

        public static List<UpdateHistoryEntry> List()
        {
            List<UpdateHistoryEntry> items = new List<UpdateHistoryEntry>();
            try
            {
                if (!File.Exists(FilePath)) return items;
                string[] lines = File.ReadAllLines(FilePath, Encoding.UTF8);
                for (int i = 0; i < lines.Length && items.Count < MaxEntries; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0) continue;
                    string[] p = line.Split('|');
                    UpdateHistoryEntry e = new UpdateHistoryEntry();
                    e.Version = (p.Length > 0 ? p[0] : "").Trim();
                    e.From = (p.Length > 1 ? p[1] : "").Trim();
                    e.When = (p.Length > 2 ? p[2] : "").Trim();
                    if (e.Version.Length == 0) continue;
                    items.Add(e);
                }
            }
            catch
            {
                // an unreadable history file just means no history
            }
            return items;
        }

        /// <summary>Records an installed update as the newest entry; returns true when it was written.</summary>
        public static bool Add(string version, string from)
        {
            try
            {
                string v = UpdateService.VersionText(UpdateService.ParseVersion(version));
                if (string.IsNullOrEmpty(v)) v = (version ?? "").Trim();
                if (v.Length == 0) return false;
                string f = UpdateService.VersionText(UpdateService.ParseVersion(from));
                if (string.IsNullOrEmpty(f)) f = (from ?? "").Trim();

                List<UpdateHistoryEntry> items = List();
                UpdateHistoryEntry e = new UpdateHistoryEntry();
                e.Version = v;
                e.From = f;
                e.When = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                items.Insert(0, e);
                if (items.Count > MaxEntries) items.RemoveRange(MaxEntries, items.Count - MaxEntries);

                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < items.Count; i++)
                    sb.AppendLine(items[i].Version + "|" + items[i].From + "|" + items[i].When);

                string path = FilePath;
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static void Clear()
        {
            try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch { }
        }
    }
}
