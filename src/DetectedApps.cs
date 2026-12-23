using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Optimizer
{
    /// <summary>An app that currently has a window open.</summary>
    public sealed class RunningApp
    {
        public string Process = "";   // cleaned name without ".exe", e.g. "chrome"
        public string Title = "";     // window title of the first window found
        public int Pid;
    }

    /// <summary>Lists apps with a visible window so the App Profiles page can offer them without any setup.</summary>
    public static class DetectedApps
    {
        static readonly string[] Skip = new string[]
        {
            "Optimizer", "ApplicationFrameHost", "ShellExperienceHost", "StartMenuExperienceHost",
            "SearchHost", "SearchApp", "TextInputHost", "LockApp", "SystemSettings", "Widgets",
            "WidgetService", "Microsoft.CmdPal.UI", "Program Manager", "NVIDIA Overlay",
            "GameBar", "GameBarFTServer", "SecurityHealthSystray"
        };

        static bool SkipName(string name)
        {
            for (int i = 0; i < Skip.Length; i++)
                if (string.Equals(Skip[i], name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>Distinct running apps that own a titled window, sorted by name. Never throws.</summary>
        public static List<RunningApp> Running()
        {
            List<RunningApp> list = new List<RunningApp>();
            int selfPid = 0;
            try { selfPid = Process.GetCurrentProcess().Id; } catch { }
            Process[] procs = null;
            try { procs = Process.GetProcesses(); }
            catch { return list; }
            Dictionary<string, RunningApp> byName = new Dictionary<string, RunningApp>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < procs.Length; i++)
            {
                Process p = procs[i];
                try
                {
                    if (p.Id == selfPid) continue;
                    string title = p.MainWindowTitle;
                    if (string.IsNullOrEmpty(title)) continue;
                    string raw = p.ProcessName;
                    if (SkipName(raw)) continue;
                    string clean = AppProfileStore.CleanProcess(raw);
                    if (clean.Length == 0) continue;
                    RunningApp cur;
                    if (!byName.TryGetValue(clean, out cur))
                    {
                        cur = new RunningApp();
                        cur.Process = clean;
                        cur.Title = title.Trim();
                        cur.Pid = p.Id;
                        byName[clean] = cur;
                        list.Add(cur);
                    }
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }
            list.Sort(delegate(RunningApp a, RunningApp b) { return string.Compare(a.Process, b.Process, StringComparison.OrdinalIgnoreCase); });
            return list;
        }
    }
}
