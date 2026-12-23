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
        public bool TweakPowerPlan;
        public bool TweakTimer;
        public DateTime LastApplied;
        public string Notice = "";
        public bool Admin;
        public int ThermalLimit;
        // per-app profiles
        public string ActiveProfileApp = "";
        public string ActiveProfilePreset = "";
        // crash guard
        public bool CrashGuardEnabled;
        public bool CrashGuardActive;
        public int CrashScore;
        public string CrashReasons = "";
        public int CrashIncidentCount;
        public string CrashLastReportPdf = "";
        public DateTime CrashSince = DateTime.MinValue;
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

        // per-app profiles
        readonly List<AppProfile> profiles;
        Func<string, Preset> presetResolver;
        string activeProfileApp = "";
        string activeProfilePreset = "";
        string activeProfileKey = "";
        bool hasBase;
        bool baseThermalGuard, baseGameTweaks, baseBoostForeground;
        string baseMode = "safe";
        int baseThermalLimit = 88;
        bool offByProfile; // an "Off" app profile is holding optimization paused while its app is in front

        // crash guard
        bool guardActive;
        DateTime guardSince = DateTime.MinValue;
        Dictionary<int, uint> guardLowered;
        string guardCapScheme = "";
        int guardCapOrigAc = -1;
        int guardCapOrigDc = -1;
        CrashIncident activeIncident;
        int incidentSerial;
        string incidentPdf = "";
        readonly List<CrashGuardSample> history = new List<CrashGuardSample>();
        readonly CrashDetector detector = new CrashDetector();
        CrashGuardSample latestSample;
        bool latestEvaluated;
        int crashScore;
        string crashReasons = "";

        public BoostEngine(Settings settings)
        {
            s = settings;
            selfPid = Process.GetCurrentProcess().Id;
            admin = Telemetry.IsAdmin();
            profiles = AppProfileStore.Load();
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
                st.TweakPowerPlan = s.TweakPowerPlan;
                st.TweakTimer = s.TweakTimer;
                st.LastApplied = lastApplied;
                st.Notice = notice;
                st.Admin = admin;
                st.ThermalLimit = s.ThermalLimit;
                st.ActiveProfileApp = activeProfileApp;
                st.ActiveProfilePreset = activeProfilePreset;
                st.CrashGuardEnabled = s.CrashGuard;
                st.CrashGuardActive = guardActive;
                st.CrashScore = crashScore;
                st.CrashReasons = crashReasons;
                st.CrashIncidentCount = incidentSerial;
                st.CrashLastReportPdf = incidentPdf;
                st.CrashSince = guardSince;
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
                // the app died while the crash guard had capped the CPU: lift the cap
                if (s.CrashCapScheme != "")
                {
                    RunPowercfg("/setacvalueindex " + s.CrashCapScheme + " SUB_PROCESSOR PROCTHROTTLEMAX " + s.CrashCapOrigAc.ToString(CultureInfo.InvariantCulture));
                    RunPowercfg("/setdcvalueindex " + s.CrashCapScheme + " SUB_PROCESSOR PROCTHROTTLEMAX " + s.CrashCapOrigDc.ToString(CultureInfo.InvariantCulture));
                    if (SameGuid(GetActiveScheme(), s.CrashCapScheme)) RunPowercfg("/setactive " + s.CrashCapScheme);
                    s.CrashCapScheme = "";
                    s.CrashCapOrigAc = -1;
                    s.CrashCapOrigDc = -1;
                    s.Save();
                }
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
                    if (guardActive)
                    {
                        // the crash guard keeps the PC capped until it calms down
                        notice = "Crash guard is active \u2014 boosting resumes when the system calms down";
                        s.Save();
                        NoteManualChange(NB_ALL);
                        ActivityLog.Record("Optimization enabled", ActivityLog.StatusWarning, "Crash guard is active; resumes when the system calms down");
                        return;
                    }
                    ClearProfileStateLocked();
                    ApplyProfile();
                    ActivityLog.Record("Optimization enabled", ActivityLog.StatusOk, (s.Mode == "turbo" ? "Turbo" : "Safe") + " mode");
                }
                else
                {
                    s.Enabled = false;
                    if (guardActive) ReleaseCrashGuardLocked("boosting paused by the user", false);
                    ClearProfileStateLocked();
                    StopForegroundBoost();
                    ReleaseTimer();
                    thermalHot = false;
                    highLoadTicks = 0;
                    ReleaseThrottle();
                    if (s.SnapshotValid) RestorePlanAndRegs();
                    notice = "";
                    lastApplied = DateTime.Now;
                    s.Save();
                    ActivityLog.Record("Optimization disabled", ActivityLog.StatusOk, "Windows settings restored");
                }
                NoteManualChange(NB_ALL);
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
                if (s.Enabled && !guardActive) ApplyProfile();
                else s.Save();
                NoteManualChange(NB_MODE);
                ActivityLog.Record("Boost mode", ActivityLog.StatusOk, m == "turbo" ? "Turbo" : "Safe");
            }
        }

        /// <summary>Switches the power-plan tweak on/off. Off returns Windows' own power plan immediately.</summary>
        public void SetTweakPowerPlan(bool on)
        {
            Diag.Log("engine.SetTweakPowerPlan");
            lock (gate)
            {
                if (s.TweakPowerPlan == on) return;
                s.TweakPowerPlan = on;
                if (!on)
                {
                    if (thermalThrottled || s.ThrottledScheme != "") ReleaseThrottle();
                    if (s.SnapshotValid && !string.IsNullOrEmpty(s.OrigPowerPlan)) SetScheme(s.OrigPowerPlan);
                    lastApplied = DateTime.Now;
                    s.Save();
                }
                else if (s.Enabled && !guardActive)
                {
                    ApplyProfile();
                }
                else s.Save();
                ActivityLog.Record("Power plan tweak", ActivityLog.StatusOk, on ? "On" : "Off");
            }
        }

        /// <summary>Switches the 1 ms system timer tweak on/off.</summary>
        public void SetTweakTimer(bool on)
        {
            Diag.Log("engine.SetTweakTimer");
            lock (gate)
            {
                if (s.TweakTimer == on) return;
                s.TweakTimer = on;
                if (!on) ReleaseTimer();
                else if (s.Enabled && !guardActive && s.Mode == "turbo" && !timerHeld)
                {
                    Native.timeBeginPeriod(1);
                    timerHeld = true;
                }
                lastApplied = DateTime.Now;
                s.Save();
                ActivityLog.Record("System timer tweak", ActivityLog.StatusOk, on ? "On" : "Off");
            }
        }

        /// <summary>Changes the thermal limit while running.</summary>
        public void SetThermalLimit(int limit)
        {
            Diag.Log("engine.SetThermalLimit");
            lock (gate)
            {
                int v = PresetStore.ClampLimit(limit);
                if (v == s.ThermalLimit) return;
                s.ThermalLimit = v;
                if (thermalHot && !double.IsNaN(tempC) && tempC < v)
                {
                    thermalHot = false;
                    highLoadTicks = 0;
                    if (thermalThrottled || s.ThrottledScheme != "") ReleaseThrottle();
                }
                lastApplied = DateTime.Now;
                s.Save();
                NoteManualChange(NB_LIMIT);
                ActivityLog.Record("Thermal limit", ActivityLog.StatusOk, v + "\u00B0C");
            }
        }

        /// <summary>Master switch for per-app profiles (automatic profile switching).</summary>
        public void SetProfilesEnabled(bool on)
        {
            Diag.Log("engine.SetProfilesEnabled");
            lock (gate)
            {
                if (s.ProfilesEnabled == on) return;
                s.ProfilesEnabled = on;
                if (!on && offByProfile)
                {
                    RestoreBaseIfProfileLocked();
                    s.Enabled = true;
                    if (!guardActive) ApplyProfile();
                    notice = "App profiles off \u00B7 back to " + (s.Mode == "turbo" ? "Turbo" : "Safe") + " boost";
                }
                else s.Save();
                ActivityLog.Record("App profiles", ActivityLog.StatusOk, on ? "Automatic switching on" : "Automatic switching off");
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
                    if (!guardActive && (thermalThrottled || s.ThrottledScheme != "")) ReleaseThrottle();
                }
                lastApplied = DateTime.Now;
                s.Save();
                NoteManualChange(NB_GUARD);
                ActivityLog.Record("Thermal guard", ActivityLog.StatusOk, on ? "On" : "Off");
            }
        }

        public void SetGameTweaks(bool on)
        {
            Diag.Log("engine.SetGameTweaks");
            lock (gate)
            {
                s.GameTweaks = on;
                if (s.Enabled && !guardActive)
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
                NoteManualChange(NB_GAME);
                ActivityLog.Record("Game Mode tweak", ActivityLog.StatusOk, on ? "On (Game Mode on, Game DVR capture off)" : "Off (game settings restored)");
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
                NoteManualChange(NB_FG);
                ActivityLog.Record("Foreground priority tweak", ActivityLog.StatusOk, on ? "On" : "Off");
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

                ApplyPresetSettingsLocked(p);
                notice = guardActive ? "Crash guard is active \u2014 the preset is kept for when the system calms down"
                                     : "Preset applied \u00B7 " + p.Name;
                // a clicked preset is a manual choice: a profile restores to it on switch-away
                NoteManualChange(NB_ALL);
                if (guardActive) ActivityLog.Record("Apply preset", ActivityLog.StatusWarning, p.Name + " \u2014 crash guard is active, kept for later");
                else ActivityLog.Record("Apply preset", ActivityLog.StatusOk, p.Name + " \u00B7 " + p.Summary);
            }
        }

        /// <summary>Copies the preset's options into the settings and re-applies them (caller holds the lock).</summary>
        void ApplyPresetSettingsLocked(Preset p)
        {
            s.Mode = p.Mode == "turbo" ? "turbo" : "safe";
            s.ThermalGuard = p.ThermalGuard;
            s.ThermalLimit = PresetStore.ClampLimit(p.ThermalLimit);
            s.GameTweaks = p.GameTweaks;
            s.BoostForeground = p.BoostForeground;
            s.Enabled = true;
            offByProfile = false;

            if (guardActive)
            {
                // the crash guard stays in charge until the system calms down
                s.Save();
                return;
            }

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

            lastApplied = DateTime.Now;
            s.Save();
        }

        // ------------------------------------------------------------------ per-app profiles

        /// <summary>Lets the UI resolve a preset name against built-ins and the user's custom presets.</summary>
        public void SetPresetResolver(Func<string, Preset> resolver)
        {
            lock (gate)
            {
                presetResolver = resolver;
            }
        }

        public List<AppProfile> GetProfiles()
        {
            lock (gate)
            {
                List<AppProfile> copy = new List<AppProfile>();
                for (int i = 0; i < profiles.Count; i++) copy.Add(new AppProfile(profiles[i].Process, profiles[i].Preset));
                return copy;
            }
        }

        /// <summary>Replaces the profile list and saves profiles.ini. Returns false when the file could not be written.</summary>
        public bool SetProfiles(List<AppProfile> list)
        {
            lock (gate)
            {
                profiles.Clear();
                if (list != null)
                {
                    for (int i = 0; i < list.Count && profiles.Count < AppProfileStore.MaxProfiles; i++)
                    {
                        if (list[i] == null) continue;
                        string proc = AppProfileStore.CleanProcess(list[i].Process);
                        string preset = AppProfileStore.CleanPresetName(list[i].Preset);
                        if (proc.Length == 0 || preset.Length == 0) continue;
                        bool dup = false;
                        for (int k = 0; k < profiles.Count; k++)
                            if (AppProfileStore.SameProcess(profiles[k].Process, proc)) { dup = true; break; }
                        if (!dup) profiles.Add(new AppProfile(proc, preset));
                    }
                }
                bool ok = AppProfileStore.Save(profiles);
                // a changed rule for the app in the foreground is picked up on the next tick
                if (activeProfileApp.Length > 0)
                {
                    AppProfile same = null;
                    for (int i = 0; i < profiles.Count; i++)
                        if (AppProfileStore.SameProcess(profiles[i].Process, activeProfileApp)) { same = profiles[i]; break; }
                    if (same == null)
                    {
                        // rule removed while its app is in front: fall back to the base options now
                        bool wasOff = offByProfile;
                        if (RestoreBaseIfProfileLocked())
                        {
                            if (wasOff) s.Enabled = true;
                            if (s.Enabled && !guardActive)
                            {
                                ApplyProfile();
                                notice = "Profile off \u00B7 back to " + (s.Mode == "turbo" ? "Turbo" : "Safe") + " boost";
                            }
                        }
                        else if (wasOff)
                        {
                            s.Enabled = true;
                            if (!guardActive) ApplyProfile();
                        }
                    }
                    else if (offByProfile && !AppProfileStore.IsOff(same.Preset) && s.ProfilesEnabled)
                    {
                        // the rule for the paused app changed from "Off" to a real preset: picked up on the next tick
                    }
                }
                ActivityLog.Record("App profiles saved", ok ? ActivityLog.StatusOk : ActivityLog.StatusFailed,
                    profiles.Count + (profiles.Count == 1 ? " profile" : " profiles") + (ok ? "" : " \u2014 profiles.ini could not be written"));
                return ok;
            }
        }

        /// <summary>Saves the current options as the base that is restored when a profile ends (caller holds the lock).</summary>
        void CaptureBaseLocked()
        {
            baseMode = s.Mode;
            baseThermalLimit = s.ThermalLimit;
            baseThermalGuard = s.ThermalGuard;
            baseGameTweaks = s.GameTweaks;
            baseBoostForeground = s.BoostForeground;
            hasBase = true;
        }

        /// <summary>Restores the base options saved before a profile took over (caller holds the lock).</summary>
        bool RestoreBaseIfProfileLocked()
        {
            bool had = hasBase;
            ClearProfileStateLocked();
            if (!had) return false;
            s.Mode = baseMode == "turbo" ? "turbo" : "safe";
            s.ThermalLimit = PresetStore.ClampLimit(baseThermalLimit);
            s.ThermalGuard = baseThermalGuard;
            s.GameTweaks = baseGameTweaks;
            s.BoostForeground = baseBoostForeground;
            return true;
        }

        void ClearProfileStateLocked()
        {
            hasBase = false;
            offByProfile = false;
            activeProfileApp = "";
            activeProfilePreset = "";
            activeProfileKey = "";
        }

        // what a manual change touches, so an active profile only adopts that choice into its base
        const int NB_MODE = 1, NB_GUARD = 2, NB_LIMIT = 4, NB_GAME = 8, NB_FG = 16, NB_ALL = 31;

        /// <summary>Called by every manual option change: an active profile keeps the new choice as its base.</summary>
        void NoteManualChange(int what)
        {
            if (!hasBase) return;
            if ((what & NB_MODE) != 0) baseMode = s.Mode == "turbo" ? "turbo" : "safe";
            if ((what & NB_LIMIT) != 0) baseThermalLimit = PresetStore.ClampLimit(s.ThermalLimit);
            if ((what & NB_GUARD) != 0) baseThermalGuard = s.ThermalGuard;
            if ((what & NB_GAME) != 0) baseGameTweaks = s.GameTweaks;
            if ((what & NB_FG) != 0) baseBoostForeground = s.BoostForeground;
        }

        /// <summary>
        /// Picks the profile rule for the foreground app and applies it; when the foreground app has no rule
        /// (or leaves), the options saved before the profile took over are restored. Caller holds the lock.
        /// </summary>
        void UpdateProfileForForegroundLocked(Telemetry.ForegroundInfo fg)
        {
            string matchApp = "";
            Preset matchPreset = null;
            if ((s.Enabled || offByProfile) && s.ProfilesEnabled && !guardActive && fg != null && fg.Pid != 0 && fg.Pid != selfPid && presetResolver != null)
            {
                for (int i = 0; i < profiles.Count; i++)
                {
                    if (!AppProfileStore.SameProcess(profiles[i].Process, fg.Name)) continue;
                    Preset p = presetResolver(profiles[i].Preset);
                    if (p == null) continue; // preset was deleted: rule is dormant until it exists again
                    matchApp = AppProfileStore.CleanProcess(fg.Name);
                    matchPreset = p;
                    break;
                }
            }

            if (matchApp.Length == 0)
            {
                if (offByProfile)
                {
                    // the app with the "Off" rule left the foreground: resume the saved options
                    string was = activeProfileApp;
                    RestoreBaseIfProfileLocked();
                    s.Enabled = true;
                    if (!guardActive) ApplyProfile();
                    notice = "Profile off \u00B7 back to " + (s.Mode == "turbo" ? "Turbo" : "Safe") + " boost";
                    ActivityLog.Record("App profile ended", ActivityLog.StatusInfo, "Optimization resumed after " + AppProfileStore.Display(was));
                }
                // no rule for what is in front: go back to the options from before the profile
                else if (hasBase && s.Enabled && !guardActive)
                {
                    string was = activeProfileApp;
                    RestoreBaseIfProfileLocked();
                    ApplyProfile();
                    notice = "Profile off \u00B7 back to " + (s.Mode == "turbo" ? "Turbo" : "Safe") + " boost";
                    ActivityLog.Record("App profile ended", ActivityLog.StatusInfo, AppProfileStore.Display(was) + " left the foreground; base options restored");
                }
                else if (activeProfileApp.Length > 0 && !s.Enabled)
                {
                    // boosting was paused elsewhere: nothing left to restore
                    ClearProfileStateLocked();
                }
                return;
            }

            string key = matchPreset.Name + "|" + matchPreset.Key;
            if (matchApp == activeProfileApp && key == activeProfileKey) return; // already applied

            if (!hasBase) CaptureBaseLocked();
            activeProfileApp = matchApp;
            activeProfilePreset = matchPreset.Name;
            activeProfileKey = key;

            if (matchPreset.Off)
            {
                // pause optimization while this app is in front; Windows gets its own settings back
                offByProfile = true;
                s.Enabled = false;
                if (guardActive) ReleaseCrashGuardLocked("optimization paused by an app profile", false);
                StopForegroundBoost();
                ReleaseTimer();
                thermalHot = false;
                highLoadTicks = 0;
                tempNote = "";
                ReleaseThrottle();
                if (s.SnapshotValid) RestorePlanAndRegs();
                notice = "Profile \u00B7 Optimization paused for " + AppProfileStore.Display(matchApp);
                lastApplied = DateTime.Now;
                s.Save();
                ActivityLog.Record("App profile", ActivityLog.StatusInfo, "Optimization paused for " + AppProfileStore.Display(matchApp));
                return;
            }

            if (offByProfile)
            {
                offByProfile = false;
                s.Enabled = true;
            }
            ApplyPresetSettingsLocked(matchPreset);
            notice = "Profile \u00B7 " + matchPreset.Name + " for " + AppProfileStore.Display(matchApp);
            ActivityLog.Record("App profile", ActivityLog.StatusOk, matchPreset.Name + " for " + AppProfileStore.Display(matchApp));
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
                if (guardActive) ReleaseCrashGuardLocked("defaults restored", false);
                ClearProfileStateLocked();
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
                s.TweakPowerPlan = true;
                s.TweakTimer = true;
                s.Mode = "safe";
                tempNote = "";
                lastApplied = DateTime.Now;
                notice = "Windows defaults restored";
                s.Save();
                ActivityLog.Record("Restore Windows defaults", ActivityLog.StatusOk, "Power plan, game settings, timer and priority boost restored");
            }
        }

        /// <summary>
        /// Re-applies the current settings after they were replaced wholesale (backup import).
        /// Brings Windows in line with the imported preferences without touching the original snapshot.
        /// </summary>
        public void RefreshAfterSettingsChange()
        {
            Diag.Log("engine.RefreshAfterSettingsChange");
            lock (gate)
            {
                if (!s.CrashGuard && guardActive) ReleaseCrashGuardLocked("crash guard was turned off", true);
                if (!s.Enabled)
                {
                    ClearProfileStateLocked();
                    StopForegroundBoost();
                    ReleaseTimer();
                    thermalHot = false;
                    highLoadTicks = 0;
                    ReleaseThrottle();
                    if (s.SnapshotValid) RestorePlanAndRegs();
                    s.Save();
                    return;
                }
                if (!s.ThermalGuard)
                {
                    thermalHot = false;
                    highLoadTicks = 0;
                    tempNote = "";
                    if (!guardActive && (thermalThrottled || s.ThrottledScheme != "")) ReleaseThrottle();
                }
                if (!s.BoostForeground) StopForegroundBoost();
                if (guardActive)
                {
                    s.Save();
                    return;
                }
                ApplyProfile();
                if (!thermalHot && (thermalThrottled || s.ThrottledScheme != "")) ReleaseThrottle();
                lastApplied = DateTime.Now;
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
                if (guardActive) ReleaseCrashGuardLocked("Optimizer is exiting", false);
                ClearProfileStateLocked();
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

            // 2. 1 ms system timer (Turbo only, when the timer tweak is on)
            bool wantTimer = s.Mode == "turbo" && s.TweakTimer;
            if (wantTimer && !timerHeld) { Native.timeBeginPeriod(1); timerHeld = true; }
            else if (!wantTimer && timerHeld) { Native.timeEndPeriod(1); timerHeld = false; }

            // 3. Power plan (when the power-plan tweak is on; otherwise Windows keeps its own plan)
            if (s.TweakPowerPlan)
            {
                string target = s.Mode == "turbo" ? ResolveTurboPlan() : ResolveSafePlan();
                if (target != "") SetScheme(target);
            }
            else if (s.SnapshotValid && !string.IsNullOrEmpty(s.OrigPowerPlan))
            {
                SetScheme(s.OrigPowerPlan);
            }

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
            // 1. the Ultimate Performance plan we duplicated earlier (powercfg gives the copy a fresh GUID,
            //    so remember it in settings - otherwise every run would leave another duplicate behind)
            if (!string.IsNullOrEmpty(s.UltimateScheme) && ContainsGuid(list, s.UltimateScheme)) return s.UltimateScheme;
            if (ContainsGuid(list, GUID_ULTIMATE)) return GUID_ULTIMATE;

            // 2. duplicate the Ultimate template at most once per install
            if (!triedDuplicateUltimate)
            {
                triedDuplicateUltimate = true;
                string o = RunPowercfg("-duplicatescheme " + GUID_ULTIMATE); // requires elevation; harmless if refused
                Match m = GuidRx.Match(o ?? "");
                if (m.Success)
                {
                    string created = m.Value.ToLowerInvariant();
                    List<string> after = ListSchemes();
                    if (ContainsGuid(after, created))
                    {
                        s.UltimateScheme = created;
                        s.Save();
                        return created;
                    }
                }
            }

            // 3. stock High performance: its template GUID works even while the plan is hidden from powercfg /list
            return GUID_HIGH;
        }

        string ActivePlanLabel()
        {
            return PlanLabel(GetActiveScheme());
        }

        string TargetPlanLabel()
        {
            if (!s.Enabled || !s.TweakPowerPlan) return PlanLabel(GetActiveScheme());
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
            TelemetryLog.Record("engaged", tempC, DateTime.Now);
            ActivityLog.Record("Thermal guard throttled", ActivityLog.StatusWarning,
                (double.IsNaN(tempC) ? "High load" : "Temperature " + Math.Round(tempC).ToString(CultureInfo.InvariantCulture) + "\u00B0C") + " \u2014 CPU capped to " + targetAc + "% AC / " + targetDc + "% battery");
        }

        void ReleaseThrottle()
        {
            bool wasThrottled = thermalThrottled;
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
            if (wasThrottled)
            {
                TelemetryLog.Record("released", tempC, DateTime.Now);
                ActivityLog.Record("Thermal guard released", ActivityLog.StatusOk,
                    (double.IsNaN(tempC) ? "Load is back to normal" : "Temperature " + Math.Round(tempC).ToString(CultureInfo.InvariantCulture) + "\u00B0C") + " \u2014 CPU limit restored");
            }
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

                if (guardActive)
                {
                    // the crash guard owns the CPU cap and the plan while it is active
                    thermalHot = false;
                    highLoadTicks = 0;
                    tempNote = "";
                    return;
                }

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

        // ------------------------------------------------------------------ crash guard

        /// <summary>Turns the crash guard on/off. Turning it off while it is active lifts every restriction.</summary>
        public void SetCrashGuard(bool on)
        {
            Diag.Log("engine.SetCrashGuard");
            lock (gate)
            {
                if (s.CrashGuard == on) return;
                s.CrashGuard = on;
                if (!on)
                {
                    if (guardActive) ReleaseCrashGuardLocked("crash guard was turned off", true);
                    detector.Reset();
                    crashScore = 0;
                    crashReasons = "";
                    s.Save();
                }
                ActivityLog.Record("Crash guard", ActivityLog.StatusOk, on ? "On" : "Off");
            }
        }

        /// <summary>
        /// Called once per UI tick with the latest system reading (CPU, memory, commit, temperature).
        /// Feeds the detector, engages the crash guard when the machine looks about to crash and
        /// releases it once the system has been calm for several seconds in a row.
        /// </summary>
        public void ObserveSystem(CrashGuardSample sample)
        {
            if (sample == null) return;
            lock (gate)
            {
                if (sample.Time == DateTime.MinValue) sample.Time = DateTime.Now;
                sample.Throttled = thermalThrottled;
                if (sample.ProcessCount <= 0) sample.ProcessCount = CountProcesses();
                history.Add(sample);
                if (history.Count > CrashGuard.HistoryLimit) history.RemoveAt(0);

                if (!s.CrashGuard)
                {
                    detector.Reset();
                    crashScore = 0;
                    crashReasons = "";
                    if (guardActive) ReleaseCrashGuardLocked("crash guard was turned off", true);
                    return;
                }

                bool trigger, release;
                int score = detector.Evaluate(sample, s.ThermalLimit, guardActive, out trigger, out release);
                crashScore = score;
                crashReasons = detector.LastReasons;

                if (!guardActive && trigger) EngageCrashGuardLocked(sample, score, detector.LastReasons);
                else if (guardActive && release) ReleaseCrashGuardLocked("stress readings are back to normal", true);
            }
        }

        static int CountProcesses()
        {
            Process[] procs = null;
            try { procs = Process.GetProcesses(); } catch { return 0; }
            int n = procs.Length;
            for (int i = 0; i < procs.Length; i++) { try { procs[i].Dispose(); } catch { } }
            return n;
        }

        /// <summary>Copies of the health history (oldest first) - used by the self-test and the UI sparkline.</summary>
        public List<CrashGuardSample> GetHistory()
        {
            lock (gate) { return new List<CrashGuardSample>(history); }
        }

        /// <summary>The most recent incident, or null when the guard has never engaged this session.</summary>
        public CrashIncident LastIncident
        {
            get { lock (gate) { return activeIncident; } }
        }

        void EngageCrashGuardLocked(CrashGuardSample sample, int score, string reasons)
        {
            Diag.Log("crashguard.engage score=" + score);
            guardActive = true;
            guardSince = DateTime.Now;

            CrashIncident inc = new CrashIncident();
            inc.DetectedAt = DateTime.Now;
            inc.Id = inc.DetectedAt.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            inc.Score = score;
            inc.Reasons = reasons ?? "";
            inc.Immediate = CrashDetector.Immediate(sample);
            inc.WasBoosting = s.Enabled;
            inc.WasTurbo = s.Mode == "turbo";
            inc.ModeBefore = s.Mode;
            inc.PlanBefore = PlanLabel(GetActiveScheme());
            inc.LimitBefore = s.ThermalLimit;
            inc.ThermalLimit = s.ThermalLimit;
            inc.AppVersion = "v" + UpdateService.CurrentVersionText;

            List<string> acts = inc.Actions;

            // 1. back the boost off completely
            if (activeProfileApp.Length > 0) { ClearProfileStateLocked(); acts.Add("Ended the active app profile"); }
            StopForegroundBoost();
            if (timerHeld) { ReleaseTimer(); acts.Add("Released the 1 ms system timer (Turbo)"); }
            if (thermalThrottled || s.ThrottledScheme != "") { ReleaseThrottle(); acts.Add("Released the thermal throttle so it is not stacked on the crash cap"); }
            if (s.SnapshotValid) { RestorePlanAndRegs(); gameTweaksApplied = false; acts.Add("Restored the original power plan and Windows game settings"); }
            thermalHot = false;
            highLoadTicks = 0;
            tempNote = "";

            // 2. cap the CPU on whatever plan is active now
            string cap = GetActiveScheme();
            if (cap != "")
            {
                int ac = QueryThrottleMax(cap, false);
                int dc = QueryThrottleMax(cap, true);
                if (ac < 0) ac = 100;
                if (dc < 0) dc = 100;
                int tAc = Math.Min(CrashGuard.CrashAcCap, ac);
                int tDc = Math.Min(CrashGuard.CrashDcCap, dc);
                if (tAc != ac || tDc != dc)
                {
                    RunPowercfg("/setacvalueindex " + cap + " SUB_PROCESSOR PROCTHROTTLEMAX " + tAc.ToString(CultureInfo.InvariantCulture));
                    RunPowercfg("/setdcvalueindex " + cap + " SUB_PROCESSOR PROCTHROTTLEMAX " + tDc.ToString(CultureInfo.InvariantCulture));
                    RunPowercfg("/setactive " + cap);
                    guardCapScheme = cap;
                    guardCapOrigAc = ac;
                    guardCapOrigDc = dc;
                    s.CrashCapScheme = cap;
                    s.CrashCapOrigAc = ac;
                    s.CrashCapOrigDc = dc;
                    acts.Add("Capped the CPU at " + tAc + "% on AC / " + tDc + "% on battery (was " + ac + "% / " + dc + "%)");
                }
            }

            // 3. lower the priority of the heaviest non-system processes
            int lowered;
            guardLowered = CrashGuard.LowerAll(selfPid, 40, out lowered);
            if (lowered > 0) acts.Add("Lowered " + lowered + " process" + (lowered == 1 ? "" : "es") + " holding the most memory to Below Normal priority");
            else acts.Add("No process priority needed lowering");

            // 4. snapshot what was running and write the report
            inc.LoweredCount = lowered;
            List<ProcSnapshot> procs = CrashGuard.TopProcesses(selfPid, 12);
            for (int i = 0; i < procs.Count; i++)
            {
                if (guardLowered != null && guardLowered.ContainsKey(procs[i].Pid)) { procs[i].Lowered = true; procs[i].Priority = "Below normal"; }
            }
            inc.Processes = procs;
            inc.Samples = new List<CrashGuardSample>(history);
            acts.Add("Saved a crash report (PDF) and a full log for a repair shop");

            CrashReportFiles files = CrashReportStore.Write(inc);
            incidentPdf = files.PdfPath ?? "";
            inc.PdfPath = incidentPdf;
            activeIncident = inc;
            incidentSerial++;
            notice = "Crash guard active \u2014 PC protected, report saved";
            s.Save();
            ActivityLog.Record("Crash guard engaged", ActivityLog.StatusWarning, "Stress score " + score + " \u2014 CPU capped, heaviest apps lowered, report saved" + (string.IsNullOrEmpty(reasons) ? "" : " (" + reasons + ")"));
        }

        void ReleaseCrashGuardLocked(string reason, bool resumeBoost)
        {
            if (!guardActive) return;
            Diag.Log("crashguard.release " + reason);
            guardActive = false;

            // 1. give the processes their priorities back
            CrashGuard.RestorePriorities(guardLowered);
            guardLowered = null;

            // 2. lift the CPU cap
            if (guardCapScheme != "")
            {
                RunPowercfg("/setacvalueindex " + guardCapScheme + " SUB_PROCESSOR PROCTHROTTLEMAX " + guardCapOrigAc.ToString(CultureInfo.InvariantCulture));
                RunPowercfg("/setdcvalueindex " + guardCapScheme + " SUB_PROCESSOR PROCTHROTTLEMAX " + guardCapOrigDc.ToString(CultureInfo.InvariantCulture));
                if (SameGuid(GetActiveScheme(), guardCapScheme)) RunPowercfg("/setactive " + guardCapScheme);
                guardCapScheme = "";
                guardCapOrigAc = -1;
                guardCapOrigDc = -1;
            }
            if (s.CrashCapScheme != "")
            {
                s.CrashCapScheme = "";
                s.CrashCapOrigAc = -1;
                s.CrashCapOrigDc = -1;
            }

            // 3. note the release in the incident log
            if (activeIncident != null)
            {
                activeIncident.Released = true;
                activeIncident.ReleasedAt = DateTime.Now;
                activeIncident.ReleaseReason = reason;
                CrashReportStore.AppendRelease(activeIncident.Dir, activeIncident.ReleasedAt, reason, activeIncident.LoweredCount);
            }

            detector.Reset();
            crashScore = 0;
            crashReasons = "";
            thermalHot = false;
            highLoadTicks = 0;

            if (resumeBoost && s.Enabled)
            {
                notice = "Crash guard released \u2014 boost restored";
                ApplyProfile();
            }
            else
            {
                notice = "Crash guard released";
                lastApplied = DateTime.Now;
                s.Save();
            }
            ActivityLog.Record("Crash guard released", ActivityLog.StatusOk, reason + (resumeBoost && s.Enabled ? " \u2014 boost restored" : ""));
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

        /// <summary>Test hook: runs the profile rules as if this process had just come to the front (self-test only).</summary>
        public void SimulateForeground(string processName, int pid)
        {
            lock (gate)
            {
                Telemetry.ForegroundInfo fg = new Telemetry.ForegroundInfo();
                fg.Name = processName ?? "";
                fg.Pid = pid;
                UpdateProfileForForegroundLocked(fg);
            }
        }

        /// <summary>Called once per UI tick: keeps the active foreground app prioritised.</summary>
        public void TickForeground()
        {
            lock (gate)
            {
                Telemetry.ForegroundInfo fg = Telemetry.GetForeground();

                // per-app profiles: switch to the rule of the app in front, restore when it leaves
                try { UpdateProfileForForegroundLocked(fg); }
                catch (Exception ex) { Diag.Log("profile tick failed: " + ex.Message); }

                if (!s.Enabled || !s.BoostForeground || guardActive)
                {
                    if (boostedPid != 0) StopForegroundBoost();
                    return;
                }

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
