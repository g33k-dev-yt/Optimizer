using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace Optimizer
{
    /// <summary>Immutable snapshot of the engine state for the UI thread.</summary>
    public sealed class BoostState
    {
        public bool Enabled;
        public bool Turbo;
        public string PowerPlanLabel = "";
        public string ActivePlanLabel = "";
        public bool TimerOn;
        public string BoostProcess = "";
        public string BoostPriority = "";
        public bool ThermalThrottled;
        public bool ThermalHot;
        public double TempC = double.NaN;
        public string TempNote = "";
        public bool ThermalGuard;
        public bool GameTweaks;
        public bool GameTweaksApplied;
        public bool BoostForeground;
        public DateTime LastApplied;
        public string Notice = "";
        public bool Admin;
        public int ThermalLimit;
    }

    /// <summary>
    /// The boost engine. Every tweak is reversible: original values are snapshotted before the
    /// first change and restored when boosting is turned off, when the user restores defaults,
    /// or when the app exits.
    /// </summary>
    public sealed class BoostEngine
    {
        public const string GUID_BALANCED = "381b4222-f694-41f0-9685-ff5bb260df2e";
        public const string GUID_HIGH = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
        public const string GUID_ULTIMATE = "e9a42b02-d5df-448d-aa00-03f14749eb61";

        const string KEY_GAME_BAR = @"Software\Microsoft\GameBar";
        const string KEY_GAME_DVR = @"System\GameConfigStore";
        const string KEY_APP_CAPTURE = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";

        static readonly Regex GuidRx = new Regex(
            "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}",
            RegexOptions.Compiled);

        static readonly string[] SkipNames = new string[]
        {
            "explorer", "Optimizer", "ApplicationFrameHost", "ShellExperienceHost",
            "StartMenuExperienceHost", "SearchHost", "SearchApp", "TextInputHost",
            "LockApp", "SystemSettings", "Taskmgr", "dwm", "csrss", "winlogon",
            "LogonUI", "UserOOBEBroker", "Widgets", "WidgetService", "Microsoft.CmdPal.UI"
        };

        readonly object gate = new object();
        readonly Settings s;

        // runtime state (guarded by gate)
        bool timerHeld;
        string boostProcess = "";
        string boostPriority = "";
        int boostedPid;
        bool boostOwned;
        uint boostOrigClass;
        bool thermalHot;
        bool thermalThrottled;
        double tempC = double.NaN;
        string tempNote = "";
        int highLoadTicks;
        bool gameTweaksApplied;
        DateTime lastApplied = DateTime.MinValue;
        string notice = "";
        bool admin;
        bool triedDuplicateUltimate;
        int selfPid;

        public BoostEngine(Settings settings)
        {
            s = settings;
            selfPid = Process.GetCurrentProcess().Id;
            admin = Telemetry.IsAdmin();
        }

        public Settings Settings { get { return s; } }
        public bool IsAdmin { get { return admin; } }

        public BoostState GetState()
        {
            lock (gate)
            {
                BoostState st = new BoostState();
                st.Enabled = s.Enabled;
                st.Turbo = s.Mode == "turbo";
                st.ActivePlanLabel = ActivePlanLabel();
                st.PowerPlanLabel = TargetPlanLabel();
                st.TimerOn = timerHeld;
                st.BoostProcess = boostProcess;
                st.BoostPriority = boostPriority;
                st.ThermalThrottled = thermalThrottled;
                st.ThermalHot = thermalHot;
                st.TempC = tempC;
                st.TempNote = tempNote;
                st.ThermalGuard = s.ThermalGuard;
                st.GameTweaks = s.GameTweaks;
                st.GameTweaksApplied = gameTweaksApplied;
                st.BoostForeground = s.BoostForeground;
                st.LastApplied = lastApplied;
                st.Notice = notice;
                st.Admin = admin;
                st.ThermalLimit = s.ThermalLimit;
                return st;
            }
        }

        // ------------------------------------------------------------------ startup

        /// <summary>Undo leftovers from a previous run that was killed before it could clean up.</summary>
        public void RecoverFromPreviousRun()
        {
            Diag.Log("engine.RecoverFromPreviousRun");
            lock (gate)
            {
                if (s.ThrottledScheme != "")
                {
                    ReleaseThrottle();
                }
                if (!s.Enabled && s.SnapshotValid)
                {
                    // boosting was off yet a snapshot exists: the last run died while active
                    RestorePlanAndRegs();
                    s.SnapshotValid = false;
                    s.OrigPowerPlan = "";
                }
            }
        }

        // ------------------------------------------------------------------ public controls

        public void SetEnabled(bool on)
        {
            Diag.Log("engine.SetEnabled");
            lock (gate)
            {
                if (on)
                {
                    if (!s.SnapshotValid) SnapshotOriginals();
                    s.Enabled = true;
                    notice = "";
                    ApplyProfile();
                }
                else
                {
                    s.Enabled = false;
                    StopForegroundBoost();
                    ReleaseTimer();
                    thermalHot = false;
                    highLoadTicks = 0;
                    ReleaseThrottle();
                    if (s.SnapshotValid) RestorePlanAndRegs();
                    lastApplied = DateTime.Now;
                    s.Save();
                }
            }
        }

        public void SetMode(string mode)
        {
            Diag.Log("engine.SetMode");
            lock (gate)
            {
                string m = mode == "turbo" ? "turbo" : "safe";
                if (s.Mode == m) return;
                s.Mode = m;
                if (s.Enabled) ApplyProfile();
                else s.Save();
            }
        }

        public void SetThermalGuard(bool on)
        {
            Diag.Log("engine.SetThermalGuard");
            lock (gate)
            {
                s.ThermalGuard = on;
                if (!on)
                {
                    thermalHot = false;
                    highLoadTicks = 0;
                    tempNote = "";
                    if (thermalThrottled || s.ThrottledScheme != "") ReleaseThrottle();
                }
                lastApplied = DateTime.Now;
                s.Save();
            }
        }

        public void SetGameTweaks(bool on)
        {
            Diag.Log("engine.SetGameTweaks");
            lock (gate)
            {
                s.GameTweaks = on;
                if (s.Enabled)
                {
                    if (on)
                    {
                        if (!s.SnapshotValid) SnapshotOriginals();
                        ApplyGameReg();
                    }
                    else RestoreGameReg();
                }
                else if (!on)
                {
                    // even when paused, make sure nothing from a previous session lingers
                    RestoreGameReg();
                }
                lastApplied = DateTime.Now;
                s.Save();
            }
        }

        public void SetBoostForeground(bool on)
        {
            Diag.Log("engine.SetBoostForeground");
            lock (gate)
            {
                s.BoostForeground = on;
                if (!on) StopForegroundBoost();
                s.Save();
            }
        }

        /// <summary>Applies a whole preset in one step (and switches boosting on).</summary>
        public void ApplyPreset(Preset p)
        {
            Diag.Log("engine.ApplyPreset");
            lock (gate)
            {
                if (p == null) return;
                if (!s.SnapshotValid) SnapshotOriginals();

                s.Mode = p.Mode == "turbo" ? "turbo" : "safe";
                s.ThermalGuard = p.ThermalGuard;
                s.ThermalLimit = PresetStore.ClampLimit(p.ThermalLimit);
                s.GameTweaks = p.GameTweaks;
                s.BoostForeground = p.BoostForeground;
                s.Enabled = true;

                if (!s.ThermalGuard)
                {
                    thermalHot = false;
                    highLoadTicks = 0;
                    tempNote = "";
                    if (thermalThrottled || s.ThrottledScheme != "") ReleaseThrottle();
                }
                if (!s.BoostForeground) StopForegroundBoost();

                // the new limit may already be satisfied or exceeded by the current reading
                if (thermalHot && !double.IsNaN(tempC) && tempC < s.ThermalLimit) thermalHot = false;

                ApplyProfile();

                // ApplyProfile re-engages an active throttle; otherwise make sure none lingers
                if (!thermalHot && (thermalThrottled || s.ThrottledScheme != "")) ReleaseThrottle();

                notice = "Preset applied \u00B7 " + p.Name;
                lastApplied = DateTime.Now;
                s.Save();
            }
        }

        /// <summary>Shows a short status line in the hero card without touching any setting.</summary>
        public void SetNotice(string text)
        {
            lock (gate)
            {
                notice = text ?? "";
            }
        }

        /// <summary>Restore every Windows setting to the state it had before Optimizer touched it.</summary>
        public void RestoreDefaults()
        {
            Diag.Log("engine.RestoreDefaults");
            lock (gate)
            {
                s.Enabled = false;
                StopForegroundBoost();
                ReleaseTimer();
                thermalHot = false;
                highLoadTicks = 0;
                ReleaseThrottle();
                if (s.SnapshotValid) RestorePlanAndRegs();
                s.SnapshotValid = false;
                s.OrigPowerPlan = "";
                s.RegAllowAutoGameMode = -1;
                s.RegAutoGameModeEnabled = -1;
                s.RegGameDvrEnabled = -1;
                s.RegAppCaptureEnabled = -1;
                gameTweaksApplied = false;
                s.GameTweaks = true;
                s.ThermalGuard = true;
                s.BoostForeground = true;
                s.Mode = "safe";
                tempNote = "";
                lastApplied = DateTime.Now;
                notice = "Windows defaults restored";
                s.Save();
            }
        }

        /// <summary>Called when the user exits the app: leaves Windows exactly as we found it.
        /// The boost preference itself (Enabled/Mode) stays saved for the next launch.</summary>
        public void ShutdownRestore()
        {
            Diag.Log("engine.ShutdownRestore");
            lock (gate)
            {
                StopForegroundBoost();
                ReleaseTimer();
                ReleaseThrottle();
                if (s.SnapshotValid)
                {
                    RestorePlanAndRegs();
                    s.SnapshotValid = false;
                    s.OrigPowerPlan = "";
                }
                s.Save();
            }
        }

        // ------------------------------------------------------------------ profile

        void SnapshotOriginals()
        {
            s.OrigPowerPlan = GetActiveScheme();
            s.RegAllowAutoGameMode = RegReadDword(KEY_GAME_BAR, "AllowAutoGameMode");
            s.RegAutoGameModeEnabled = RegReadDword(KEY_GAME_BAR, "AutoGameModeEnabled");
            s.RegGameDvrEnabled = RegReadDword(KEY_GAME_DVR, "GameDVR_Enabled");
            s.RegAppCaptureEnabled = RegReadDword(KEY_APP_CAPTURE, "AppCaptureEnabled");
            s.SnapshotValid = true;
            s.Save();
        }

        void ApplyProfile()
        {
            if (!s.SnapshotValid) SnapshotOriginals();

            // 1. Game Mode on + Game DVR background capture off
            if (s.GameTweaks) ApplyGameReg();
            else RestoreGameReg();

            // 2. 1 ms system timer (Turbo only)
            bool wantTimer = s.Mode == "turbo";
            if (wantTimer && !timerHeld) { Native.timeBeginPeriod(1); timerHeld = true; }
            else if (!wantTimer && timerHeld) { Native.timeEndPeriod(1); timerHeld = false; }

            // 3. Power plan
            string target = s.Mode == "turbo" ? ResolveTurboPlan() : ResolveSafePlan();
            if (target != "") SetScheme(target);

            // 4. Keep an engaged thermal throttle on whichever plan is active now
            if (thermalHot && thermalThrottled) EnsureThrottleOnActive();

            lastApplied = DateTime.Now;
            s.Save();
        }

        void RestorePlanAndRegs()
        {
            if (!s.SnapshotValid) return;
            if (!string.IsNullOrEmpty(s.OrigPowerPlan)) RunPowercfg("/setactive " + s.OrigPowerPlan);
            RestoreGameReg();
        }

        // ------------------------------------------------------------------ power plans

        static string RunPowercfg(string args)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("powercfg.exe", args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(8000);
                    return o ?? "";
                }
            }
            catch { return ""; }
        }

        public static string GetActiveScheme()
        {
            Match m = GuidRx.Match(RunPowercfg("/getactivescheme"));
            return m.Success ? m.Value.ToLowerInvariant() : "";
        }

        static List<string> ListSchemes()
        {
            List<string> list = new List<string>();
            MatchCollection ms = GuidRx.Matches(RunPowercfg("/list"));
            foreach (Match m in ms)
            {
                string g = m.Value.ToLowerInvariant();
                if (!list.Contains(g)) list.Add(g);
            }
            return list;
        }

        static bool ContainsGuid(List<string> list, string guid)
        {
            for (int i = 0; i < list.Count; i++)
                if (SameGuid(list[i], guid)) return true;
            return false;
        }

        static bool SameGuid(string a, string b)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        void SetScheme(string guid)
        {
            string active = GetActiveScheme();
            if (SameGuid(active, guid)) return;
            RunPowercfg("/setactive " + guid);
        }

        string ResolveSafePlan()
        {
            List<string> list = ListSchemes();
            if (ContainsGuid(list, GUID_HIGH)) return GUID_HIGH;
            if (ContainsGuid(list, GUID_BALANCED)) return GUID_BALANCED;
            return "";
        }

        string ResolveTurboPlan()
        {
            List<string> list = ListSchemes();
            if (!ContainsGuid(list, GUID_ULTIMATE) && !triedDuplicateUltimate)
            {
                triedDuplicateUltimate = true;
                RunPowercfg("-duplicatescheme " + GUID_ULTIMATE); // requires elevation; harmless if refused
                list = ListSchemes();
            }
            if (ContainsGuid(list, GUID_ULTIMATE)) return GUID_ULTIMATE;
            if (ContainsGuid(list, GUID_HIGH)) return GUID_HIGH;
            // the user's own high-performance plan (e.g. a duplicated Ultimate) - don't downgrade it
            if (!string.IsNullOrEmpty(s.OrigPowerPlan) && !SameGuid(s.OrigPowerPlan, GUID_BALANCED) && ContainsGuid(list, s.OrigPowerPlan))
                return s.OrigPowerPlan;
            string active = GetActiveScheme();
            if (active != "" && !SameGuid(active, GUID_BALANCED)) return active;
            if (ContainsGuid(list, GUID_BALANCED)) return GUID_BALANCED;
            return "";
        }

        string ActivePlanLabel()
        {
            return PlanLabel(GetActiveScheme());
        }

        string TargetPlanLabel()
        {
            if (!s.Enabled) return PlanLabel(GetActiveScheme());
            return PlanLabel(s.Mode == "turbo" ? ResolveTurboPlan() : ResolveSafePlan());
        }

        static string PlanLabel(string guid)
        {
            if (guid == "") return "Unavailable";
            if (SameGuid(guid, GUID_ULTIMATE)) return "Ultimate Performance";
            if (SameGuid(guid, GUID_HIGH)) return "High performance";
            if (SameGuid(guid, GUID_BALANCED)) return "Balanced";
            return "High-performance plan";
        }

        // ------------------------------------------------------------------ thermal guard

        static int QueryThrottleMax(string schemeGuid, bool dc)
        {
            // Locale independent: the LAST two "0x..." values in the dump are the Current AC and
            // Current DC indices (earlier hex lines are the min/max/increment metadata).
            string o = RunPowercfg("/query " + schemeGuid + " SUB_PROCESSOR PROCTHROTTLEMAX");
            string[] lines = o.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            int prev = -1, last = -1;
            for (int i = 0; i < lines.Length; i++)
            {
                int ix = lines[i].IndexOf("0x", StringComparison.OrdinalIgnoreCase);
                if (ix < 0) continue;
                string hex = lines[i].Substring(ix + 2).Trim();
                int cut = 0;
                while (cut < hex.Length && Uri.IsHexDigit(hex[cut])) cut++;
                if (cut == 0) continue;
                int val;
                if (!int.TryParse(hex.Substring(0, cut), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out val)) continue;
                prev = last;
                last = val;
            }
            if (last < 0) return -1;
            int r = dc ? last : prev;
            return (r >= 0 && r <= 100) ? r : -1;
        }

        void EngageThrottle()
        {
            if (s.ThrottledScheme != "" && thermalThrottled) return;
            string active = GetActiveScheme();
            if (active == "") return;
            int ac = QueryThrottleMax(active, false);
            int dc = QueryThrottleMax(active, true);
            if (ac < 0) ac = 100;
            if (dc < 0) dc = 100;
            int targetAc = Math.Min(92, ac);
            int targetDc = Math.Min(88, dc);
            RunPowercfg("/setacvalueindex " + active + " SUB_PROCESSOR PROCTHROTTLEMAX " + targetAc.ToString(CultureInfo.InvariantCulture));
            RunPowercfg("/setdcvalueindex " + active + " SUB_PROCESSOR PROCTHROTTLEMAX " + targetDc.ToString(CultureInfo.InvariantCulture));
            RunPowercfg("/setactive " + active);
            s.ThrottledScheme = active;
            s.ThrottleOrigAc = ac;
            s.ThrottleOrigDc = dc;
            thermalThrottled = true;
            s.Save();
        }

        void ReleaseThrottle()
        {
            string g = s.ThrottledScheme;
            if (g != "" && s.ThrottleOrigAc >= 0 && s.ThrottleOrigDc >= 0)
            {
                RunPowercfg("/setacvalueindex " + g + " SUB_PROCESSOR PROCTHROTTLEMAX " + s.ThrottleOrigAc.ToString(CultureInfo.InvariantCulture));
                RunPowercfg("/setdcvalueindex " + g + " SUB_PROCESSOR PROCTHROTTLEMAX " + s.ThrottleOrigDc.ToString(CultureInfo.InvariantCulture));
                if (SameGuid(GetActiveScheme(), g)) RunPowercfg("/setactive " + g);
            }
            s.ThrottledScheme = "";
            s.ThrottleOrigAc = -1;
            s.ThrottleOrigDc = -1;
            thermalThrottled = false;
            s.Save();
        }

        void EnsureThrottleOnActive()
        {
            string active = GetActiveScheme();
            if (active == "") return;
            if (thermalThrottled && s.ThrottledScheme != "" && SameGuid(s.ThrottledScheme, active)) return;
            ReleaseThrottle();
            EngageThrottle();
        }

        /// <summary>Called once per UI tick with the latest temperature / load sample.</summary>
        public void UpdateThermal(double temp, bool hasTemp, double cpuLoad)
        {
            lock (gate)
            {
                tempC = hasTemp ? temp : double.NaN;

                if (!s.Enabled || !s.ThermalGuard)
                {
                    thermalHot = false;
                    highLoadTicks = 0;
                    tempNote = "";
                    if (thermalThrottled || s.ThrottledScheme != "") ReleaseThrottle();
                    return;
                }

                int limit = s.ThermalLimit;
                int resume = Math.Max(60, limit - 8);

                if (hasTemp)
                {
                    tempNote = "";
                    if (!thermalHot && temp >= limit) thermalHot = true;
                    else if (thermalHot && temp <= resume) thermalHot = false;
                    highLoadTicks = 0;
                }
                else
                {
                    tempNote = admin ? "No sensor exposed by firmware - load guard active"
                                     : "Sensor needs admin - load guard active";
                    if (cpuLoad >= 97.0) highLoadTicks++;
                    else highLoadTicks = 0;
                    if (!thermalHot && highLoadTicks >= 45) thermalHot = true;
                    else if (thermalHot && cpuLoad < 78.0) thermalHot = false;
                }

                if (thermalHot) EnsureThrottleOnActive();
                else if (thermalThrottled || s.ThrottledScheme != "") ReleaseThrottle();
            }
        }

        void ReleaseTimer()
        {
            if (timerHeld)
            {
                Native.timeEndPeriod(1);
                timerHeld = false;
            }
        }

        // ------------------------------------------------------------------ foreground priority

        static bool SkipName(string name)
        {
            for (int i = 0; i < SkipNames.Length; i++)
                if (string.Equals(SkipNames[i], name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public void StopForegroundBoost()
        {
            if (boostedPid != 0 && boostOwned)
            {
                IntPtr h = Native.OpenProcess(Native.PROCESS_SET_INFORMATION | Native.PROCESS_QUERY_LIMITED_INFORMATION, false, boostedPid);
                if (h != IntPtr.Zero)
                {
                    // only revert when the process still sits at the class we gave it
                    uint cur = Native.GetPriorityClass(h);
                    if (cur == Native.HIGH_PRIORITY_CLASS || cur == Native.ABOVE_NORMAL_PRIORITY_CLASS)
                    {
                        uint restore = boostOrigClass;
                        if (restore == 0 || restore == Native.HIGH_PRIORITY_CLASS || restore == Native.ABOVE_NORMAL_PRIORITY_CLASS)
                            restore = Native.NORMAL_PRIORITY_CLASS;
                        Native.SetPriorityClass(h, restore);
                    }
                    Native.CloseHandle(h);
                }
            }
            boostedPid = 0;
            boostOwned = false;
            boostOrigClass = 0;
            boostProcess = "";
            boostPriority = "";
        }

        /// <summary>Called once per UI tick: keeps the active foreground app prioritised.</summary>
        public void TickForeground()
        {
            lock (gate)
            {
                if (!s.Enabled || !s.BoostForeground)
                {
                    if (boostedPid != 0) StopForegroundBoost();
                    return;
                }

                Telemetry.ForegroundInfo fg = Telemetry.GetForeground();
                if (fg.Pid == 0 || fg.Pid == selfPid || SkipName(fg.Name))
                {
                    if (boostedPid != 0) StopForegroundBoost();
                    return;
                }

                if (fg.Pid == boostedPid)
                {
                    // already handled; refresh label in case the app changed its own priority
                    return;
                }

                // the previous foreground app goes back to normal before the new one is raised
                StopForegroundBoost();

                uint want = s.Mode == "turbo" ? Native.HIGH_PRIORITY_CLASS : Native.ABOVE_NORMAL_PRIORITY_CLASS;
                IntPtr h = Native.OpenProcess(Native.PROCESS_SET_INFORMATION | Native.PROCESS_QUERY_LIMITED_INFORMATION, false, fg.Pid);
                if (h == IntPtr.Zero)
                {
                    // elevated app: Windows blocks priority changes from a non-elevated process
                    boostProcess = fg.Name;
                    boostPriority = "";
                    return;
                }
                uint cur = Native.GetPriorityClass(h);
                if (cur == Native.REALTIME_PRIORITY_CLASS || cur == Native.IDLE_PRIORITY_CLASS)
                {
                    // never touch realtime apps or idle helpers
                    Native.CloseHandle(h);
                    return;
                }
                if (cur == want || cur == Native.HIGH_PRIORITY_CLASS)
                {
                    // already at or above the wanted class: remember it, never modify it
                    Native.CloseHandle(h);
                    boostedPid = fg.Pid;
                    boostOwned = false;
                    boostOrigClass = 0;
                    boostProcess = fg.Name;
                    boostPriority = Native.PriorityName(cur);
                    return;
                }
                if (Native.SetPriorityClass(h, want))
                {
                    boostedPid = fg.Pid;
                    boostOwned = true;
                    boostOrigClass = cur == 0 ? Native.NORMAL_PRIORITY_CLASS : cur;
                    boostProcess = fg.Name;
                    boostPriority = Native.PriorityName(want);
                }
                else
                {
                    boostProcess = fg.Name;
                    boostPriority = "";
                }
                Native.CloseHandle(h);
            }
        }

        // ------------------------------------------------------------------ registry (Game Mode / DVR)

        static int RegReadDword(string subKey, string name)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(subKey, false))
                {
                    if (k == null) return -1;
                    object v = k.GetValue(name);
                    if (v == null) return -1;
                    return Convert.ToInt32(v);
                }
            }
            catch { return -1; }
        }

        static void RegWriteDword(string subKey, string name, int value)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(subKey))
                {
                    if (k == null) return;
                    if (value < 0) k.DeleteValue(name, false);
                    else k.SetValue(name, value, RegistryValueKind.DWord);
                }
            }
            catch { }
        }

        void ApplyGameReg()
        {
            RegWriteDword(KEY_GAME_BAR, "AllowAutoGameMode", 1);
            RegWriteDword(KEY_GAME_BAR, "AutoGameModeEnabled", 1);
            RegWriteDword(KEY_GAME_DVR, "GameDVR_Enabled", 0);
            RegWriteDword(KEY_APP_CAPTURE, "AppCaptureEnabled", 0);
            gameTweaksApplied = true;
        }

        void RestoreGameReg()
        {
            if (!s.SnapshotValid) { gameTweaksApplied = false; return; }
            RegWriteDword(KEY_GAME_BAR, "AllowAutoGameMode", s.RegAllowAutoGameMode);
            RegWriteDword(KEY_GAME_BAR, "AutoGameModeEnabled", s.RegAutoGameModeEnabled);
            RegWriteDword(KEY_GAME_DVR, "GameDVR_Enabled", s.RegGameDvrEnabled);
            RegWriteDword(KEY_APP_CAPTURE, "AppCaptureEnabled", s.RegAppCaptureEnabled);
            gameTweaksApplied = false;
        }
    }
}
