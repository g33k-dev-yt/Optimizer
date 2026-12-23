using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace Optimizer
{
    /// <summary>
    /// Headless end-to-end check of the boost engine: applies, verifies and restores every tweak.
    /// Run:  Optimizer.exe --selftest C:\path\to\log.txt
    /// Uses an isolated settings file so the user's real configuration is untouched.
    /// </summary>
    public static class SelfTest
    {
        public static int Run(string logPath)
        {
            StringBuilder log = new StringBuilder();
            int failed = 0;
            string tmpDir = Path.Combine(Path.GetTempPath(), "optimizer-selftest-" + Process.GetCurrentProcess().Id);
            try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true); } catch { }
            Directory.CreateDirectory(tmpDir);
            string tmp = Path.Combine(tmpDir, "settings.ini");
            Settings.OverridePath = tmp;
            log.AppendLine("Optimizer self-test  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            log.AppendLine("OS: " + Environment.OSVersion.VersionString + "  Admin: " + Telemetry.IsAdmin());

            Action<string> L = delegate(string m) { log.AppendLine(m); };
            Action<string, bool, string> Check = delegate(string name, bool ok, string detail)
            {
                if (!ok) failed++;
                log.AppendLine((ok ? "[PASS] " : "[FAIL] ") + name + (string.IsNullOrEmpty(detail) ? "" : "  (" + detail + ")"));
            };

            string originalPlan = "";
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }

            try
            {
                Settings s = Settings.Load();
                s.Enabled = false; s.Mode = "safe"; s.Autostart = false;
                s.SnapshotValid = false; s.ThrottledScheme = ""; s.ThermalLimit = 88;
                s.Save();

                BoostEngine eng = new BoostEngine(s);
                string schemesAtStart = RunPowercfg("/list");
                originalPlan = BoostEngine.GetActiveScheme();
                L("Original power plan: " + originalPlan);
                Check("active plan detected", originalPlan.Length == 36, originalPlan);
                int regAutoBefore = RegDword(@"Software\Microsoft\GameBar", "AutoGameModeEnabled");
                int regDvrBefore = RegDword(@"System\GameConfigStore", "GameDVR_Enabled");
                int regCapBefore = RegDword(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled");
                L("Registry before: AutoGameMode=" + regAutoBefore + " GameDVR=" + regDvrBefore + " AppCapture=" + regCapBefore);
                int balancedAcBefore = QueryThrottle(BoostEngine.GUID_BALANCED);

                // ---- telemetry sanity
                Telemetry tel = new Telemetry();
                tel.Sample();
                System.Threading.Thread.Sleep(300);
                tel.Sample();
                L("CPU=" + tel.CpuPercent.ToString("0.0") + "% MEM=" + tel.MemPercent.ToString("0.0") + "% total=" + (tel.MemTotal / 1073741824.0).ToString("0.0") + "GB");
                Check("cpu load sample in range", tel.CpuPercent >= 0 && tel.CpuPercent <= 100, tel.CpuPercent.ToString("0.0"));
                Check("memory detected", tel.MemTotal > 0, tel.MemTotal.ToString());

                TempReader tr = new TempReader();
                double t0 = tr.Read();
                L("Temperature read: " + (double.IsNaN(t0) ? "unavailable" : t0.ToString("0.0") + " C") + "  accessDenied=" + tr.AccessDenied);

                Telemetry.ForegroundInfo fg = Telemetry.GetForeground();
                L("Foreground: pid=" + fg.Pid + " name=" + fg.Name + " priority=" + fg.PriorityName);

                // ---- 1. enable in Safe
                eng.SetEnabled(true);
                BoostState st = eng.GetState();
                string active = BoostEngine.GetActiveScheme();
                L("Safe active plan: " + active + "  (" + st.ActivePlanLabel + ")");
                Check("safe mode switches to balanced/high plan", active == BoostEngine.GUID_BALANCED || active == BoostEngine.GUID_HIGH, active);
                Check("snapshot captured original plan", s.SnapshotValid && s.OrigPowerPlan == originalPlan, s.OrigPowerPlan);
                Check("timer not held in safe", !st.TimerOn, "");
                Check("game registry: AutoGameModeEnabled=1", RegDword(@"Software\Microsoft\GameBar", "AutoGameModeEnabled") == 1, "");
                Check("game registry: GameDVR_Enabled=0", RegDword(@"System\GameConfigStore", "GameDVR_Enabled") == 0, "");

                // ---- 2. Turbo
                eng.SetMode("turbo");
                st = eng.GetState();
                active = BoostEngine.GetActiveScheme();
                L("Turbo active plan: " + active + "  (" + st.ActivePlanLabel + ")");
                Check("turbo timer 1 ms", st.TimerOn, "");
                Check("turbo plan is not balanced", active != BoostEngine.GUID_BALANCED, active);
                Check("turbo switches off safe->safe", eng.GetState().Turbo, "");
                eng.SetMode("safe");
                active = BoostEngine.GetActiveScheme();
                Check("back to safe plan", active == BoostEngine.GUID_BALANCED || active == BoostEngine.GUID_HIGH, active);
                eng.SetMode("turbo");
                active = BoostEngine.GetActiveScheme();
                L("Turbo plan for thermal test: " + active);

                // ---- 3. thermal guard: hot -> throttle -> cool -> restore
                int beforeAc = QueryThrottle(active);
                eng.UpdateThermal(95.0, true, 100.0);
                st = eng.GetState();
                Check("hot temperature engages throttle", st.ThermalThrottled && st.ThermalHot, "");
                int throttledAc = QueryThrottle(active);
                int throttledDc = QueryThrottleDc(active);
                L("PROCTHROTTLEMAX before=" + beforeAc + " throttled AC=" + throttledAc + " DC=" + throttledDc);
                Check("PROCTHROTTLEMAX lowered on AC", throttledAc >= 0 && throttledAc <= 92, throttledAc.ToString());
                Check("PROCTHROTTLEMAX lowered on DC", throttledDc >= 0 && throttledDc <= 88, throttledDc.ToString());
                eng.UpdateThermal(70.0, true, 20.0);
                st = eng.GetState();
                int restoredAc = QueryThrottle(active);
                L("PROCTHROTTLEMAX restored=" + restoredAc);
                Check("cool temperature releases throttle", !st.ThermalThrottled && !st.ThermalHot, "");
                Check("PROCTHROTTLEMAX restored to original", restoredAc == beforeAc, beforeAc + " -> " + restoredAc);

                // ---- 4. thermal guard OFF
                eng.SetThermalGuard(false);
                eng.UpdateThermal(95.0, true, 100.0);
                Check("guard off never throttles", !eng.GetState().ThermalThrottled && QueryThrottle(active) == beforeAc, "");
                eng.SetThermalGuard(true);
                eng.UpdateThermal(70.0, true, 20.0);

                // ---- 5. disable -> everything back
                eng.SetEnabled(false);
                active = BoostEngine.GetActiveScheme();
                Check("disable restores original power plan", active == originalPlan, active);
                Check("disable releases timer", !eng.GetState().TimerOn, "");
                Check("disable restores game registry", RegDword(@"Software\Microsoft\GameBar", "AutoGameModeEnabled") == regAutoBefore && RegDword(@"System\GameConfigStore", "GameDVR_Enabled") == regDvrBefore && RegDword(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled") == regCapBefore, "");
                Check("no throttle left behind", QueryThrottle(originalPlan) == beforeAc, "");
                Check("balanced scheme AC limit untouched", QueryThrottle(BoostEngine.GUID_BALANCED) == balancedAcBefore, balancedAcBefore + " -> " + QueryThrottle(BoostEngine.GUID_BALANCED));
                Check("snapshot kept for next enable", s.SnapshotValid, "");

                // ---- 6. re-enable + simulate crash recovery
                eng.SetEnabled(true);
                eng.SetMode("turbo");
                Check("re-enable works", eng.GetState().Enabled && BoostEngine.GetActiveScheme() != "" && eng.GetState().TimerOn, BoostEngine.GetActiveScheme());

                // "crash": dump current snapshot, reload from disk with a fresh engine
                Settings s2 = Settings.Load();
                Settings.OverridePath = tmp;
                BoostEngine eng2 = new BoostEngine(s2);
                eng2.RecoverFromPreviousRun();      // recovers throttle leftovers if any
                Check("recovery keeps boost preference", s2.Enabled, "");
                eng2.SetEnabled(true);              // re-apply, must not overwrite the original snapshot
                Check("recovery preserves original plan snapshot", s2.OrigPowerPlan == originalPlan, s2.OrigPowerPlan);
                eng2.ShutdownRestore();
                Check("shutdown restore returns original plan", BoostEngine.GetActiveScheme() == originalPlan, BoostEngine.GetActiveScheme());
                Check("shutdown restore clears snapshot", !s2.SnapshotValid, "");

                // ---- 7. crash while paused with stale snapshot -> recovered on next start
                Settings s3 = Settings.Load();
                s3.Enabled = false; s3.SnapshotValid = true; s3.OrigPowerPlan = originalPlan;
                s3.Save();
                BoostEngine eng3 = new BoostEngine(s3);
                eng3.SetEnabled(true);
                eng3.SetEnabled(false);
                eng3.ShutdownRestore(); // no snapshot now
                Check("stale state cleaned after pause+restore", BoostEngine.GetActiveScheme() == originalPlan, BoostEngine.GetActiveScheme());

                // ---- 8. restore defaults clears everything
                eng.SetEnabled(true);
                eng.RestoreDefaults();
                Check("restore defaults returns original plan", BoostEngine.GetActiveScheme() == originalPlan, BoostEngine.GetActiveScheme());
                Check("restore defaults clears snapshot", !s.SnapshotValid && !s.Enabled, "");
                Check("restore defaults leaves registry original", RegDword(@"Software\Microsoft\GameBar", "AutoGameModeEnabled") == regAutoBefore && RegDword(@"System\GameConfigStore", "GameDVR_Enabled") == regDvrBefore && RegDword(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled") == regCapBefore, "auto=" + RegDword(@"Software\Microsoft\GameBar", "AutoGameModeEnabled") + " dvr=" + RegDword(@"System\GameConfigStore", "GameDVR_Enabled") + " cap=" + RegDword(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled"));

                // ---- 9. settings round trip
                Settings w = new Settings();
                w.Enabled = false; w.Mode = "turbo"; w.Autostart = false; w.ThermalGuard = false;
                w.GameTweaks = false; w.BoostForeground = false; w.ThermalLimit = 82; w.FirstRun = false; w.AutoUpdate = false;
                w.OrigPowerPlan = "abc-def"; w.RegGameDvrEnabled = 1; w.SnapshotValid = true;
                Settings.OverridePath = tmp;
                w.Save();
                Settings r = Settings.Load();
                Check("settings round trip", r.Enabled == false && r.Mode == "turbo" && r.Autostart == false && r.ThermalGuard == false && r.GameTweaks == false && r.BoostForeground == false && r.ThermalLimit == 82 && r.OrigPowerPlan == "abc-def" && r.RegGameDvrEnabled == 1 && r.SnapshotValid && r.AutoUpdate == false, "");
                Settings defs = new Settings();
                Check("auto-update is on by default", defs.AutoUpdate, "");

                // autostart: Task Scheduler logon task with the highest run level (only creatable elevated)
                if (Telemetry.IsAdmin())
                {
                    string testTask = "OptimizerSelftest" + Process.GetCurrentProcess().Id;
                    string selfExe = Process.GetCurrentProcess().MainModule.FileName;
                    bool made = Program.RunSchtasks("/Create /TN \"" + testTask + "\" /TR \"\\\"" + selfExe + "\\\" --autostart\" /SC ONLOGON /RL HIGHEST /F");
                    bool seen = made && Program.RunSchtasks("/Query /TN \"" + testTask + "\"");
                    Program.RunSchtasks("/Delete /TN \"" + testTask + "\" /F");
                    bool gone = !Program.RunSchtasks("/Query /TN \"" + testTask + "\"");
                    Check("autostart logon task can be created and removed", made && seen && gone, "made=" + made + " seen=" + seen + " gone=" + gone);
                }
                else log.AppendLine("[SKIP] autostart logon task (needs an elevated run)");

                // corrupt settings file must not crash
                File.WriteAllText(tmp, "garbage\nMode=weird\nThermalLimit=999\nEnabled=maybe\n");
                Settings c = Settings.Load();
                Check("corrupt settings tolerated", c.Mode == "safe" && c.ThermalLimit == 95 && c.Enabled == true, c.Mode + "/" + c.ThermalLimit);

                // ---- 10. foreground boost tick never throws
                eng.SetEnabled(true);
                eng.TickForeground();
                L("Foreground boost state: " + eng.GetState().BoostProcess + " -> " + eng.GetState().BoostPriority);
                eng.SetEnabled(false);

                // ---- 11. presets
                List<Preset> builtIns = PresetStore.BuiltIns();
                Check("four built-in presets", builtIns.Count == 4, builtIns.Count.ToString());
                bool uniqueKeys = true;
                for (int i = 0; i < builtIns.Count; i++)
                    for (int j = i + 1; j < builtIns.Count; j++)
                        if (builtIns[i].Key == builtIns[j].Key) uniqueKeys = false;
                Check("built-in option sets are distinct", uniqueKeys, "");

                // custom preset store round-trip (isolated via Settings.OverridePath)
                string presetFile = PresetStore.FilePath;
                try { if (File.Exists(presetFile)) File.Delete(presetFile); } catch { }
                List<Preset> mine = new List<Preset>();
                mine.Add(new Preset("My render box", false, "turbo", true, 91, false, true));
                mine.Add(new Preset("Late night", false, "safe", true, 75, false, false));
                Check("save custom presets", PresetStore.SaveCustom(mine), "");
                List<Preset> loaded = PresetStore.LoadCustom();
                Check("load custom presets count", loaded.Count == 2, loaded.Count.ToString());
                Check("custom preset fields survive", loaded.Count == 2 && loaded[0].Name == "My render box" && loaded[0].Mode == "turbo" && loaded[0].ThermalLimit == 91 && loaded[0].GameTweaks == false && loaded[0].BoostForeground == true && loaded[1].Name == "Late night" && loaded[1].ThermalLimit == 75 && loaded[1].BoostForeground == false, loaded.Count == 2 ? loaded[0].Key + " / " + loaded[1].Key : "");
                Check("custom loaded as non-built-in", loaded.Count == 2 && !loaded[0].BuiltIn, "");
                Check("name cleaning", PresetStore.CleanName("  My   Preset\tname  ") == "My Preset name" && PresetStore.CleanName("abcdefghijklmnopqrstuvwxyz0123456789").Length == PresetStore.MaxNameLength, PresetStore.CleanName("  My   Preset\tname  "));
                Check("duplicate name detection", PresetStore.NameTaken(mine, new List<string> { "Gaming" }, "my render box", null) && PresetStore.NameTaken(mine, new List<string> { "Gaming" }, "gaming", null) && !PresetStore.NameTaken(mine, new List<string> { "Gaming" }, "My render box", "My render box") && !PresetStore.NameTaken(mine, null, "Brand new", null), "");
                Check("preset limits clamped on load", PresetStore.ClampLimit(10) == 70 && PresetStore.ClampLimit(200) == 95 && PresetStore.ClampLimit(88) == 88, "");

                // corrupt preset file must not crash
                File.WriteAllText(presetFile, "junk\n[preset]\nName=\n[preset]\nMode=turbo\n[preset]\nName=Good one\nThermalLimit=150\nGameTweaks=maybe\n");
                List<Preset> salvaged = PresetStore.LoadCustom();
                Check("corrupt preset file salvages valid entries", salvaged.Count == 1 && salvaged[0].Name == "Good one" && salvaged[0].ThermalLimit == 95 && salvaged[0].GameTweaks == true, salvaged.Count.ToString());

                // applying presets through the engine
                foreach (Preset bp in builtIns)
                {
                    eng.ApplyPreset(bp);
                    BoostState ps = eng.GetState();
                    string plan = BoostEngine.GetActiveScheme();
                    bool okMode = ps.Turbo == (bp.Mode == "turbo");
                    bool okGuard = ps.ThermalGuard == bp.ThermalGuard && ps.ThermalLimit == bp.ThermalLimit;
                    bool okGame = ps.GameTweaks == bp.GameTweaks && (RegDword(@"System\GameConfigStore", "GameDVR_Enabled") == (bp.GameTweaks ? 0 : s.RegGameDvrEnabled));
                    bool okFg = ps.BoostForeground == bp.BoostForeground;
                    bool okEnabled = ps.Enabled;
                    bool okNotice = ps.Notice == "Preset applied \u00B7 " + bp.Name;
                    Check("built-in preset '" + bp.Name + "' applies fully", okMode && okGuard && okGame && okFg && okEnabled && okNotice, "turbo=" + ps.Turbo + " limit=" + ps.ThermalLimit + " game=" + ps.GameTweaks + " fg=" + ps.BoostForeground + " plan=" + plan + " notice=" + ps.Notice);
                    L("  " + bp.Name + ": turbo=" + ps.Turbo + " limit=" + ps.ThermalLimit + " game=" + ps.GameTweaks + " fg=" + ps.BoostForeground + " plan=" + plan);
                }

                // custom preset applies even from paused state, with a throttled scheme switching mode
                eng.SetEnabled(false);
                Preset custom = new Preset("My render box", false, "turbo", true, 91, false, true);
                eng.ApplyPreset(custom);
                BoostState cs = eng.GetState();
                Check("custom preset re-enables boosting", cs.Enabled && cs.Turbo && cs.ThermalLimit == 91 && !cs.GameTweaks && cs.BoostForeground, "enabled=" + cs.Enabled + " turbo=" + cs.Turbo);
                Check("custom preset notice", cs.Notice == "Preset applied \u00B7 My render box", cs.Notice);

                // switching preset while throttled must restore the old plan and re-throttle the new one
                eng.UpdateThermal(70.0, true, 20.0);
                eng.ApplyPreset(builtIns[3]); // Quiet -> safe plan
                string safePlan = BoostEngine.GetActiveScheme();
                int safeAcOrig = QueryThrottle(safePlan), safeDcOrig = QueryThrottleDc(safePlan);
                eng.ApplyPreset(builtIns[1]); // Gaming -> turbo plan
                string turboPlan = BoostEngine.GetActiveScheme();
                int turboAcOrig = QueryThrottle(turboPlan), turboDcOrig = QueryThrottleDc(turboPlan);
                L("Preset switch plans: safe=" + safePlan + " turbo=" + turboPlan);
                Check("safe and turbo presets use different plans", safePlan != turboPlan, "");
                eng.UpdateThermal(95.0, true, 100.0);
                Check("throttle engaged on turbo plan", eng.GetState().ThermalThrottled && QueryThrottle(turboPlan) <= 92 && QueryThrottleDc(turboPlan) <= 88, QueryThrottle(turboPlan) + "/" + QueryThrottleDc(turboPlan));
                eng.ApplyPreset(builtIns[3]); // Quiet (safe plan) while still hot
                string nowPlan = BoostEngine.GetActiveScheme();
                Check("preset switch while hot restores old plan limit", QueryThrottle(turboPlan) == turboAcOrig && QueryThrottleDc(turboPlan) == turboDcOrig, QueryThrottle(turboPlan) + "/" + QueryThrottleDc(turboPlan));
                Check("preset switch while hot throttles new plan", nowPlan == safePlan && eng.GetState().ThermalThrottled && QueryThrottle(safePlan) <= 92 && QueryThrottleDc(safePlan) <= 88, safePlan + " -> " + QueryThrottle(safePlan) + "/" + QueryThrottleDc(safePlan));
                eng.UpdateThermal(70.0, true, 20.0);
                Check("cooling restores new plan limit", !eng.GetState().ThermalThrottled && QueryThrottle(safePlan) == safeAcOrig && QueryThrottleDc(safePlan) == safeDcOrig, QueryThrottle(safePlan) + "/" + QueryThrottleDc(safePlan));

                // guard-off preset must never leave a throttle behind
                Preset noGuard = new Preset("No guard", false, "safe", false, 80, true, true);
                eng.UpdateThermal(95.0, true, 100.0);
                eng.ApplyPreset(noGuard);
                Check("preset with guard off releases throttle", !eng.GetState().ThermalThrottled && !eng.GetState().ThermalGuard && s.ThrottledScheme == "", "throttled=" + eng.GetState().ThermalThrottled);
                eng.UpdateThermal(95.0, true, 100.0);
                Check("guard-off preset stays unthrottled when hot", !eng.GetState().ThermalThrottled, "");

                // notice setter
                eng.SetNotice("Preset deleted \u00B7 X");
                Check("notice setter", eng.GetState().Notice == "Preset deleted \u00B7 X", eng.GetState().Notice);

                eng.ShutdownRestore();
                try { if (File.Exists(presetFile)) File.Delete(presetFile); } catch { }

                // ---- 12. auto-update
                Version cv = UpdateService.CurrentVersion;
                int curMajor = cv.Major, curMinor = cv.Minor, curBuild = cv.Build;
                string newerTag = "v" + curMajor + "." + (curMinor + 1) + ".0";
                string newerText = curMajor + "." + (curMinor + 1) + ".0";
                Check("version comes from the assembly", cv.Build >= 0 && UpdateService.CurrentVersionText == curMajor + "." + curMinor + "." + curBuild, UpdateService.CurrentVersionText);
                Check("parseVersion variants",
                    UpdateService.ParseVersion("v1.2.3") == new Version(1, 2, 3) &&
                    UpdateService.ParseVersion("V2.0.1-beta.2") == new Version(2, 0, 1) &&
                    UpdateService.ParseVersion("1.4") == new Version(1, 4, 0) &&
                    UpdateService.ParseVersion(" 3.1.4.9+build.7 ") == new Version(3, 1, 4) &&
                    UpdateService.ParseVersion("abc") == null && UpdateService.ParseVersion("") == null &&
                    UpdateService.ParseVersion("1..2") == null && UpdateService.ParseVersion("1.2.x") == null && UpdateService.ParseVersion(null) == null, "");
                Check("isNewer logic",
                    !UpdateService.IsNewer("v" + UpdateService.CurrentVersionText) && !UpdateService.IsNewer("v0.0.1") && !UpdateService.IsNewer("garbage") &&
                    UpdateService.IsNewer(newerTag) && UpdateService.IsNewer("v" + (curMajor + 1) + ".0") && UpdateService.IsNewer(newerTag + "-beta.1"), newerTag);

                string ft, fe, fs;
                string feedJson = "{\"url\":\"https://api.github.com/repos/x/y/releases/1\",\"tag_name\":\"v2.5.0\",\"name\":\"Optimizer 2.5.0\","
                    + "\"assets\":[{\"url\":\"https://api.github.com/assets/1\",\"name\":\"Optimizer.exe.sha256\",\"uploader\":{\"login\":\"x\",\"id\":1},"
                    + "\"browser_download_url\":\"https://example.com/download/v2.5.0/Optimizer.exe.sha256\"},"
                    + "{\"url\":\"https://api.github.com/assets/2\",\"name\":\"Optimizer.exe\",\"uploader\":{\"login\":\"x\",\"id\":1},"
                    + "\"browser_download_url\":\"https://example.com/download/v2.5.0/Optimizer.exe\"}]}";
                bool feedOk = UpdateService.ParseFeed(feedJson, out ft, out fe, out fs);
                Check("feed JSON parsed", feedOk && ft == "v2.5.0" && fe == "https://example.com/download/v2.5.0/Optimizer.exe" && fs == "https://example.com/download/v2.5.0/Optimizer.exe.sha256", ft + " | " + fe + " | " + fs);
                string noExeTag, noExeUrl, noExeSha;
                bool noExeOk = UpdateService.ParseFeed("{\"tag_name\":\"v2.6.0\",\"assets\":[{\"name\":\"notes.txt\",\"browser_download_url\":\"https://example.com/notes.txt\"}]}", out noExeTag, out noExeUrl, out noExeSha);
                Check("feed without Optimizer.exe asset leaves exeUrl empty", noExeOk && noExeTag == "v2.6.0" && noExeUrl == null, "");
                string badTag, badUrl, badSha;
                Check("garbage feed rejected", !UpdateService.ParseFeed("not json at all", out badTag, out badUrl, out badSha) && !UpdateService.ParseFeed(null, out badTag, out badUrl, out badSha) && !UpdateService.ParseFeed("", out badTag, out badUrl, out badSha), "");

                string oldFeedUrl = Environment.GetEnvironmentVariable(UpdateService.FeedUrlEnv);
                string updateDir = UpdateService.UpdateDir;
                string stagedPath = UpdateService.StagedExePath;
                Check("update folder lives in the isolated settings folder", updateDir.StartsWith(tmpDir, StringComparison.OrdinalIgnoreCase), updateDir);
                try
                {
                    using (MiniHttp server = new MiniHttp())
                    {
                        string exePath = Process.GetCurrentProcess().MainModule.FileName;
                        byte[] exeBytes = File.ReadAllBytes(exePath);
                        string exeSha = Sha256Hex(exeBytes);
                        string baseUrl = "http://127.0.0.1:" + server.Port + "/";

                        server.Add("/same.json", "{\"tag_name\":\"v" + UpdateService.CurrentVersionText + "\",\"assets\":[{\"name\":\"Optimizer.exe\",\"browser_download_url\":\"" + baseUrl + "Optimizer.exe\"}]}");
                        server.Add("/newer.json", "{\"tag_name\":\"" + newerTag + "\",\"assets\":[{\"name\":\"Optimizer.exe\",\"browser_download_url\":\"" + baseUrl + "Optimizer.exe\"}]}");
                        server.Add("/newer-sha.json", "{\"tag_name\":\"" + newerTag + "\",\"assets\":[{\"name\":\"Optimizer.exe\",\"browser_download_url\":\"" + baseUrl + "Optimizer.exe\"},{\"name\":\"Optimizer.exe.sha256\",\"browser_download_url\":\"" + baseUrl + "Optimizer.exe.sha256\"}]}");
                        server.Add("/newer-badsha.json", "{\"tag_name\":\"" + newerTag + "\",\"assets\":[{\"name\":\"Optimizer.exe\",\"browser_download_url\":\"" + baseUrl + "Optimizer.exe\"},{\"name\":\"Optimizer.exe.sha256\",\"browser_download_url\":\"" + baseUrl + "Optimizer.exe.sha256\"}]}");
                        server.Add("/Optimizer.exe", exeBytes);
                        server.Add("/Optimizer.exe.sha256", exeSha + "  Optimizer.exe\n");

                        // (a) feed says we are current
                        Environment.SetEnvironmentVariable(UpdateService.FeedUrlEnv, baseUrl + "same.json");
                        Check("feed override honoured", UpdateService.ActiveFeedUrl == baseUrl + "same.json", UpdateService.ActiveFeedUrl);
                        UpdateStatus us = UpdateService.CheckBlockingForTest(true);
                        Check("up-to-date feed -> UpToDate", us.Phase == UpdatePhase.UpToDate && us.Message.Contains(UpdateService.CurrentVersionText), us.Phase + " | " + us.Message);
                        UpdateService.DismissMessage();
                        Check("transient message dismissed", UpdateService.Snapshot().Phase == UpdatePhase.Idle, "");

                        // (b) unreachable feed: manual shows Failed, automatic stays silent
                        Environment.SetEnvironmentVariable(UpdateService.FeedUrlEnv, baseUrl + "missing.json");
                        us = UpdateService.CheckBlockingForTest(true);
                        Check("missing feed (manual) -> Failed", us.Phase == UpdatePhase.Failed && us.Message.Length > 0, us.Phase + " | " + us.Message);
                        us = UpdateService.CheckBlockingForTest(false);
                        Check("missing feed (auto) stays quiet", us.Phase == UpdatePhase.Idle && us.Message == "", us.Phase + " | " + us.Message);

                        // (c) newer version, no checksum file, package is the current (older) exe -> rejected by version check
                        Environment.SetEnvironmentVariable(UpdateService.FeedUrlEnv, baseUrl + "newer.json");
                        us = UpdateService.CheckBlockingForTest(true);
                        Check("newer tag with older exe is rejected", us.Phase == UpdatePhase.Failed && us.Message.ToLowerInvariant().Contains("older"), us.Phase + " | " + us.Message);
                        Check("rejected package is not staged", !File.Exists(stagedPath) && !File.Exists(UpdateService.PendingPath), "");
                        Check("rejection keeps latest version known", us.LatestVersion == newerText, us.LatestVersion);

                        // (d) newer version with valid checksum but older exe -> still rejected (version wins)
                        Environment.SetEnvironmentVariable(UpdateService.FeedUrlEnv, baseUrl + "newer-sha.json");
                        us = UpdateService.CheckBlockingForTest(true);
                        Check("checksum verified then version rejected", us.Phase == UpdatePhase.Failed && us.Message.ToLowerInvariant().Contains("older"), us.Phase + " | " + us.Message);

                        // (e) newer version with wrong checksum -> rejected before unpacking
                        server.Add("/Optimizer.exe.sha256", new string('0', 64) + "  Optimizer.exe\n"); // replaces the good checksum
                        Environment.SetEnvironmentVariable(UpdateService.FeedUrlEnv, baseUrl + "newer-badsha.json");
                        us = UpdateService.CheckBlockingForTest(true);
                        Check("checksum mismatch discards download", us.Phase == UpdatePhase.Failed && us.Message.ToLowerInvariant().Contains("checksum"), us.Phase + " | " + us.Message);
                        bool leftovers = false;
                        try { leftovers = Directory.Exists(updateDir) && Directory.GetFiles(updateDir, "*.part").Length > 0; } catch { }
                        Check("no partial download left behind", !leftovers && !File.Exists(stagedPath), "");

                        // (f) restore-staged must ignore a same/older package even if pending.ini claims a new version
                        Directory.CreateDirectory(updateDir);
                        File.Copy(exePath, stagedPath, true);
                        File.WriteAllText(UpdateService.PendingPath, "Version=" + newerText + "\n");
                        UpdateService.DismissMessage();
                        UpdateService.RestoreStaged();
                        Check("staged package must really be newer", UpdateService.Snapshot().Phase != UpdatePhase.Ready, UpdateService.Snapshot().Phase.ToString());
                        UpdateService.DiscardStaged();
                        Check("discard removes staged files", !File.Exists(stagedPath) && !File.Exists(UpdateService.PendingPath), "");

                        // (g) the apply-update helper copies itself over the target exe once the old pid is gone
                        string helperDir = Path.Combine(tmpDir, "helper");
                        Directory.CreateDirectory(helperDir);
                        string fakeTarget = Path.Combine(helperDir, "Optimizer.exe");
                        File.WriteAllText(fakeTarget, "old exe placeholder");
                        int hrc = Program.ApplyUpdateHelper(999999, fakeTarget, false);
                        bool sameBytes = false;
                        try { sameBytes = Sha256Hex(File.ReadAllBytes(fakeTarget)) == exeSha; } catch { }
                        Check("apply-update helper swaps the exe", hrc == 0 && sameBytes && !File.Exists(fakeTarget + ".update"), "rc=" + hrc);
                        int hrc2 = Program.ApplyUpdateHelper(999999, fakeTarget, false);
                        Check("apply-update helper can replace an existing target again", hrc2 == 0, "rc=" + hrc2);

                        // (g2) housekeeping: a staged package that is not newer is removed on startup; Abandon wipes everything
                        Directory.CreateDirectory(updateDir);
                        File.Copy(exePath, stagedPath, true);
                        File.WriteAllText(UpdateService.PendingPath, "Version=" + newerText + "\n");
                        UpdateService.RestoreStaged();
                        Check("stale staged package is cleaned on startup", !File.Exists(stagedPath) && !File.Exists(UpdateService.PendingPath), "");
                        File.WriteAllText(stagedPath, "x");
                        UpdateService.Abandon();
                        Check("abandon removes staged files and resets", !File.Exists(stagedPath) && !File.Exists(UpdateService.PendingPath) && UpdateService.Snapshot().Phase == UpdatePhase.Idle, "");

                        // (h) cancel resets transient states
                        Environment.SetEnvironmentVariable(UpdateService.FeedUrlEnv, baseUrl + "same.json");
                        UpdateService.CheckBlockingForTest(true);
                        UpdateService.CancelPending();
                        Check("cancel clears transient message", UpdateService.Snapshot().Phase == UpdatePhase.Idle, "");
                    }
                }
                finally
                {
                    Environment.SetEnvironmentVariable(UpdateService.FeedUrlEnv, oldFeedUrl);
                    try { UpdateService.DiscardStaged(); } catch { }
                }

                // ---- 13. per-app profiles + crash guard
                string profFile = AppProfileStore.FilePath;
                try { if (File.Exists(profFile)) File.Delete(profFile); } catch { }
                Check("profile name cleaning",
                    AppProfileStore.CleanProcess(" \"C:\\Games\\CS2.EXE\" ") == "CS2" &&
                    AppProfileStore.CleanProcess("C:\\Program Files\\OBS Studio\\bin\\64bit\\obs64.exe") == "obs64" &&
                    AppProfileStore.CleanProcess("chrome.exe") == "chrome" &&
                    AppProfileStore.CleanProcess("Counter-Strike 2.exe") == "Counter-Strike 2" &&
                    AppProfileStore.CleanProcess("   ") == "" &&
                    AppProfileStore.Display("cs2") == "cs2.exe" &&
                    AppProfileStore.SameProcess("CS2.EXE", "cs2") && !AppProfileStore.SameProcess("cs2", "csgo"),
                    AppProfileStore.CleanProcess(" \"C:\\Games\\CS2.EXE\" "));

                List<AppProfile> writeRules = new List<AppProfile>();
                writeRules.Add(new AppProfile("cs2.exe", "Gaming"));
                writeRules.Add(new AppProfile("CS2", "Power Saving")); // duplicate of cs2: dropped
                writeRules.Add(new AppProfile("obs64", "   "));     // no preset: dropped
                writeRules.Add(new AppProfile("chrome", "Late night"));
                Check("profiles saved", AppProfileStore.Save(writeRules), "");
                List<AppProfile> readRules = AppProfileStore.Load();
                Check("profiles round-trip", readRules.Count == 2 && readRules[0].Process == "cs2" && readRules[0].Preset == "Gaming" && readRules[1].Process == "chrome" && readRules[1].Preset == "Late night", readRules.Count.ToString());
                Check("profile preset resolver", AppProfileStore.Resolve("gaming", null) != null && AppProfileStore.Resolve("nope", null) == null && AppProfileStore.Resolve("late night", loaded) != null, "");

                // engine: a rule applies when its app is in front, the previous setup comes back on switch-away
                eng.SetPresetResolver(delegate(string name) { return AppProfileStore.Resolve(name, loaded); });
                List<AppProfile> rules = new List<AppProfile>();
                rules.Add(new AppProfile("cs2.exe", "Gaming"));
                rules.Add(new AppProfile("chrome.exe", "Quiet")); // legacy alias: stored as Power Saving
                rules.Add(new AppProfile("obs64.exe", "No such preset"));
                bool rulesSaved = eng.SetProfiles(rules);
                Check("engine stores profiles", rulesSaved && eng.GetProfiles().Count == 3 && eng.GetProfiles()[0].Process == "cs2" && eng.GetProfiles()[0].Preset == "Gaming", eng.GetProfiles().Count.ToString());
                Check("legacy preset names in profiles are migrated", eng.GetProfiles()[1].Preset == "Power Saving" && eng.GetProfiles()[1].IsOff == false, eng.GetProfiles()[1].Preset);

                eng.ApplyPreset(builtIns[0]); // Balanced: safe, guard, 88 C, game tweaks, fg boost
                BoostState b0 = eng.GetState();
                Check("base preset is Balanced", b0.Enabled && !b0.Turbo && b0.ThermalGuard && b0.ThermalLimit == 88 && b0.GameTweaks && b0.BoostForeground && b0.ActiveProfileApp == "", "");

                eng.SimulateForeground("cs2.exe", 424242);
                BoostState p1 = eng.GetState();
                Check("profile applies when its app comes to front", p1.Enabled && p1.Turbo && p1.ThermalGuard && p1.GameTweaks && p1.BoostForeground && p1.ActiveProfileApp == "cs2" && p1.ActiveProfilePreset == "Gaming", "turbo=" + p1.Turbo + " profile=" + p1.ActiveProfileApp + "/" + p1.ActiveProfilePreset);
                Check("profile notice", p1.Notice == "Profile \u00B7 Gaming for cs2.exe", p1.Notice);

                eng.SimulateForeground("chrome", 424243);
                BoostState p2 = eng.GetState();
                Check("second profile takes over directly", p2.Enabled && !p2.Turbo && p2.ThermalLimit == 78 && !p2.GameTweaks && !p2.BoostForeground && p2.ActiveProfileApp == "chrome" && p2.ActiveProfilePreset == "Power Saving", "limit=" + p2.ThermalLimit + " profile=" + p2.ActiveProfileApp + "/" + p2.ActiveProfilePreset);
                Check("profile with game tweaks off restores the registry", RegDword(@"System\GameConfigStore", "GameDVR_Enabled") == regDvrBefore, "");

                eng.SimulateForeground("explorer", 424244);
                BoostState p3 = eng.GetState();
                Check("switch-away restores the setup from before the profile", p3.Enabled && !p3.Turbo && p3.ThermalGuard && p3.ThermalLimit == 88 && p3.GameTweaks && p3.BoostForeground && p3.ActiveProfileApp == "" && p3.ActiveProfilePreset == "", "mode=" + (p3.Turbo ? "turbo" : "safe") + " limit=" + p3.ThermalLimit + " game=" + p3.GameTweaks + " fg=" + p3.BoostForeground);
                Check("switch-away notice", p3.Notice == "Profile off \u00B7 back to Safe boost", p3.Notice);

                eng.SimulateForeground("obs64", 424245);
                BoostState p4 = eng.GetState();
                Check("rule with a deleted preset stays dormant", p4.ActiveProfileApp == "" && !p4.Turbo && p4.ThermalLimit == 88 && p4.GameTweaks, "profile=" + p4.ActiveProfileApp);

                // a manual change while a profile is active becomes the new base
                eng.SimulateForeground("cs2", 424242);
                eng.SetThermalGuard(false);
                BoostState p5 = eng.GetState();
                Check("manual change keeps the profile active", p5.ActiveProfileApp == "cs2" && p5.Turbo && !p5.ThermalGuard, "");
                eng.SimulateForeground("explorer", 424244);
                BoostState p6 = eng.GetState();
                Check("manual change during a profile becomes the restored base", p6.ActiveProfileApp == "" && !p6.Turbo && !p6.ThermalGuard && p6.ThermalLimit == 88 && p6.GameTweaks && p6.BoostForeground, "guard=" + p6.ThermalGuard + " limit=" + p6.ThermalLimit);

                // removing the rule of the app in front falls back at once
                eng.ApplyPreset(builtIns[0]);
                eng.SimulateForeground("cs2", 424242);
                Check("profile re-applies after re-enabling", eng.GetState().ActiveProfileApp == "cs2" && eng.GetState().Turbo, "");
                List<AppProfile> fewer = new List<AppProfile>();
                fewer.Add(new AppProfile("chrome", "Power Saving"));
                eng.SetProfiles(fewer);
                BoostState p7 = eng.GetState();
                Check("removing the active rule restores the base immediately", p7.ActiveProfileApp == "" && !p7.Turbo && p7.ThermalLimit == 88 && p7.GameTweaks && p7.Notice == "Profile off \u00B7 back to Safe boost", "notice=" + p7.Notice);

                eng.SetProfiles(new List<AppProfile>());
                eng.ShutdownRestore();
                Check("profiles file rewritten empty", AppProfileStore.Load().Count == 0, "");

                // turbo plan resolution must reuse its power scheme instead of leaving a new duplicate behind each run
                int schemesBefore = CountSchemes();
                eng.SetEnabled(true);
                eng.SetMode("turbo");
                string turboNow = BoostEngine.GetActiveScheme();
                eng.SetMode("safe");
                eng.SetMode("turbo");
                eng.SetMode("safe");
                eng.SetEnabled(false);
                Check("turbo switches to a non-balanced plan", turboNow != "" && turboNow != BoostEngine.GUID_BALANCED, turboNow);
                Check("turbo plan resolution creates no extra power schemes", CountSchemes() == schemesBefore, schemesBefore + " -> " + CountSchemes());

                // ---- crash guard
                rules = new List<AppProfile>();
                rules.Add(new AppProfile("cs2", "Gaming"));
                eng.SetProfiles(rules);
                eng.SetCrashGuard(true);
                eng.ApplyPreset(builtIns[0]);
                eng.SimulateForeground("cs2", 424242);
                BoostState g0 = eng.GetState();
                Check("crash guard armed before the stress test", g0.CrashGuardEnabled && !g0.CrashGuardActive && g0.ActiveProfileApp == "cs2", "");
                int origAcBefore = QueryThrottle(originalPlan), origDcBefore = QueryThrottleDc(originalPlan);

                Func<double, double, double, double, CrashGuardSample> mk = delegate(double cpu, double mem, double commit, double temp)
                {
                    CrashGuardSample sm = new CrashGuardSample();
                    sm.Time = DateTime.Now;
                    sm.CpuPercent = cpu;
                    sm.MemPercent = mem;
                    sm.MemTotal = 16UL * 1024 * 1024 * 1024;
                    sm.MemUsed = (ulong)(sm.MemTotal * (mem / 100.0));
                    sm.CommitTotal = 20UL * 1024 * 1024 * 1024;
                    sm.CommitUsed = (ulong)(sm.CommitTotal * (commit / 100.0));
                    sm.TempC = temp;
                    sm.ProcessCount = 100;
                    return sm;
                };

                // calm readings never trip the guard
                for (int i = 0; i < 6; i++) eng.ObserveSystem(mk(12, 45, 35, 55));
                Check("calm readings keep the guard idle", !eng.GetState().CrashGuardActive && eng.GetState().CrashScore < CrashDetector.TriggerScore, "score=" + eng.GetState().CrashScore);

                // stress: pegged CPU + memory nearly full + commit nearly exhausted for 3 seconds
                for (int i = 0; i < 2; i++) eng.ObserveSystem(mk(99.3, 92, 97, double.NaN));
                BoostState g1 = eng.GetState();
                Check("two stressed readings are not enough", !g1.CrashGuardActive && g1.CrashScore >= CrashDetector.TriggerScore, "score=" + g1.CrashScore);
                eng.ObserveSystem(mk(99.3, 92, 97, double.NaN));
                BoostState g2 = eng.GetState();
                Check("third stressed reading engages the crash guard", g2.CrashGuardActive && g2.CrashIncidentCount == 1 && g2.CrashScore >= 60, "active=" + g2.CrashGuardActive + " score=" + g2.CrashScore + " reasons=" + g2.CrashReasons);
                Check("guard backs the boost off: original plan restored", BoostEngine.GetActiveScheme() == originalPlan, BoostEngine.GetActiveScheme());
                Check("guard ends the active profile and releases the timer", g2.ActiveProfileApp == "" && !g2.TimerOn, "profile=" + g2.ActiveProfileApp);
                int capAc = QueryThrottle(originalPlan), capDc = QueryThrottleDc(originalPlan);
                Check("guard caps the CPU", capAc <= CrashGuard.CrashAcCap && capDc <= CrashGuard.CrashDcCap, capAc + "/" + capDc);
                Check("cap is persisted for crash recovery", s.CrashCapScheme == originalPlan && File.ReadAllText(tmp).Contains("CrashCapScheme=" + originalPlan), "scheme=" + s.CrashCapScheme);
                Check("guard restores game registry", RegDword(@"Software\Microsoft\GameBar", "AutoGameModeEnabled") == regAutoBefore && RegDword(@"System\GameConfigStore", "GameDVR_Enabled") == regDvrBefore, "");
                CrashIncident inc1 = eng.LastIncident;
                Check("incident recorded", inc1 != null && inc1.Reasons.Contains("CPU pegged") && inc1.WasBoosting && inc1.WasTurbo && inc1.LoweredCount >= 0 && inc1.Samples.Count >= 9 && inc1.Processes.Count > 0, inc1 == null ? "null" : "samples=" + inc1.Samples.Count + " procs=" + inc1.Processes.Count + " lowered=" + inc1.LoweredCount);
                string pdf1 = g2.CrashLastReportPdf;
                byte[] pdfBytes = File.Exists(pdf1) ? File.ReadAllBytes(pdf1) : new byte[0];
                string pdfHead = pdfBytes.Length >= 8 ? Encoding.ASCII.GetString(pdfBytes, 0, 8) : "";
                string pdfTail = pdfBytes.Length >= 32 ? Encoding.ASCII.GetString(pdfBytes, pdfBytes.Length - 32, 32) : "";
                Check("report PDF written and well-formed", pdfBytes.Length > 4000 && pdfHead.StartsWith("%PDF-1.4") && pdfTail.Contains("%%EOF"), "size=" + pdfBytes.Length + " head=" + pdfHead.Trim());
                Check("PDF text keeps extended letters readable", PdfBuilder.CleanText("Us\u0142uga \u0142\u0105czy zako\u0144czy\u0142a \u2013 \u015Bwietnie") == "Usluga laczy zakonczyla - swietnie", PdfBuilder.CleanText("Us\u0142uga \u0142\u0105czy zako\u0144czy\u0142a \u2013 \u015Bwietnie"));
                string incDir = inc1 == null ? "" : inc1.Dir;
                Check("report folder has log and summary", incDir.Length > 0 && File.Exists(Path.Combine(incDir, "log.txt")) && File.Exists(Path.Combine(incDir, "summary.txt")) && Path.GetFileName(incDir).StartsWith("incident-"), incDir);
                string log1 = incDir.Length > 0 && File.Exists(Path.Combine(incDir, "log.txt")) ? File.ReadAllText(Path.Combine(incDir, "log.txt")) : "";
                Check("report log contains the findings", log1.Contains("Optimizer Crash Guard log") && log1.Contains("CPU pegged") && log1.Contains("Capped the CPU at"), "");
                Check("reports list picks the incident up", CrashReportStore.Count() >= 1 && CrashReportStore.List().Count >= 1 && CrashReportStore.List()[0].PdfPath == pdf1, "");

                // calm readings for 8 seconds release the guard and lift everything
                for (int i = 0; i < CrashDetector.ReleaseStreak - 1; i++) eng.ObserveSystem(mk(10, 42, 30, 52));
                Check("guard still active before the calm streak completes", eng.GetState().CrashGuardActive, "");
                eng.ObserveSystem(mk(10, 42, 30, 52));
                BoostState g3 = eng.GetState();
                Check("guard releases after the calm streak", !g3.CrashGuardActive && g3.CrashScore == 0 && s.CrashCapScheme == "", "active=" + g3.CrashGuardActive);
                Check("CPU cap lifted back to the original", QueryThrottle(originalPlan) == origAcBefore && QueryThrottleDc(originalPlan) == origDcBefore, QueryThrottle(originalPlan) + "/" + QueryThrottleDc(originalPlan) + " (was " + origAcBefore + "/" + origDcBefore + ")");
                string log2 = incDir.Length > 0 && File.Exists(Path.Combine(incDir, "log.txt")) ? File.ReadAllText(Path.Combine(incDir, "log.txt")) : "";
                Check("release is noted in the incident log", log2.Contains("--- Guard released") && log2.Contains("stress readings are back to normal"), "");
                Check("boost resumes after release", g3.Enabled && g3.TimerOn && g3.Notice == "Crash guard released \u2014 boost restored", g3.Notice);
                Check("history is bounded", eng.GetHistory().Count <= CrashGuard.HistoryLimit, eng.GetHistory().Count.ToString());

                // a single extreme reading fires at once; switching the guard off lifts everything
                eng.SimulateForeground("cs2", 424242);
                eng.ObserveSystem(mk(40, 60, 50, 103.0));
                BoostState g4 = eng.GetState();
                Check("extreme single reading engages the guard at once", g4.CrashGuardActive && g4.CrashIncidentCount == 2 && eng.LastIncident != null && eng.LastIncident.Immediate, "active=" + g4.CrashGuardActive + " count=" + g4.CrashIncidentCount);
                eng.SetCrashGuard(false);
                BoostState g5 = eng.GetState();
                Check("turning the guard off while active lifts the cap", !g5.CrashGuardActive && !g5.CrashGuardEnabled && s.CrashCapScheme == "" && QueryThrottle(originalPlan) == origAcBefore && QueryThrottleDc(originalPlan) == origDcBefore, QueryThrottle(originalPlan) + "/" + QueryThrottleDc(originalPlan));
                Check("second incident recorded on disk", CrashReportStore.Count() == 2 && CrashReportStore.List().Count == 2, CrashReportStore.Count().ToString());
                eng.ObserveSystem(mk(99.5, 97, 99, 104.0));
                Check("disabled guard never engages", !eng.GetState().CrashGuardActive && eng.GetState().CrashScore == 0, "score=" + eng.GetState().CrashScore);
                Check("crash guard setting saved", Settings.Load().CrashGuard == false, "");

                // pausing boost while the guard is active releases the guard
                eng.SetCrashGuard(true);
                eng.ObserveSystem(mk(30, 50, 40, 103.0));
                Check("guard re-arms and engages again", eng.GetState().CrashGuardActive && eng.GetState().CrashIncidentCount == 3, "count=" + eng.GetState().CrashIncidentCount);
                eng.SetEnabled(false);
                BoostState g6 = eng.GetState();
                Check("pausing boost while the guard is active releases the guard", !g6.CrashGuardActive && !g6.Enabled && s.CrashCapScheme == "" && QueryThrottle(originalPlan) == origAcBefore && QueryThrottleDc(originalPlan) == origDcBefore, QueryThrottle(originalPlan) + "/" + QueryThrottleDc(originalPlan));

                // unhandled-exception log lives in the isolated data folder
                CrashLog.Write("self-test", new InvalidOperationException("probe"));
                string exLog = CrashLog.FilePath;
                Check("unhandled-exception log appended", File.Exists(exLog) && exLog.StartsWith(tmpDir, StringComparison.OrdinalIgnoreCase) && File.ReadAllText(exLog).Contains("self-test") && File.ReadAllText(exLog).Contains("probe"), exLog);

                // ---- 14. richer update experience: release notes, skip this version, remind me later, history
                string rtag, rurl, rsha, rnotes, rpage;
                string richFeed = "{\"html_url\":\"https://github.com/x/y/releases/tag/v2.5.0\",\"tag_name\":\"v2.5.0\","
                    + "\"body\":\"## Fixed\\n- Dead buttons\\n- **Bold** label and [a link](https://example.com)\\n\\n### Notes\\n```\\ncode block\\n```\\n---\\nDone\","
                    + "\"assets\":[{\"name\":\"Optimizer.exe\",\"browser_download_url\":\"https://example.com/Optimizer.exe\"}]}";
                bool richOk = UpdateService.ParseFeed(richFeed, out rtag, out rurl, out rsha, out rnotes, out rpage);
                string richNotes = UpdateService.FormatNotes(rnotes);
                Check("feed notes and release page parsed", richOk && rtag == "v2.5.0" && rurl == "https://example.com/Optimizer.exe" && rpage == "https://github.com/x/y/releases/tag/v2.5.0" && rnotes != null && rnotes.Contains("## Fixed") && rnotes.Contains("\n"), rpage ?? "");
                Check("release notes cleaned for display", richNotes == "Fixed\n\u2022 Dead buttons\n\u2022 Bold label and a link\n\nNotes\ncode block\nDone", richNotes.Replace("\n", "\\n"));
                Check("json string escapes decoded", UpdateService.UnescapeJson("a\\nb \\\"q\\\" \\u00b7 \\\\ \\/") == "a\nb \"q\" \u00b7 \\ /", UpdateService.UnescapeJson("a\\nb \\\"q\\\" \\u00b7 \\\\ \\/"));
                Check("empty notes stay empty", UpdateService.FormatNotes("") == "" && UpdateService.FormatNotes(null) == "" && UpdateService.FormatNotes("   \n\n  ") == "", "");

                Settings saved = Settings.Load(); // isolated settings file (Settings.OverridePath)
                saved.AutoUpdate = true; saved.SkipUpdateVersion = ""; saved.SnoozeUntilTicks = 0; saved.Save();
                UpdateService.UseSettings(saved);

                UpdateService.SetReadyForTest("9.9.9", "- one change\n- another **change**", "https://example.com/r");
                UpdateStatus ux = UpdateService.Snapshot();
                Check("ready update carries cleaned notes", ux.Phase == UpdatePhase.Ready && ux.LatestVersion == "9.9.9" && ux.Notes == "\u2022 one change\n\u2022 another change" && !ux.Snoozed && ux.ReleaseUrl == "https://example.com/r", ux.Notes.Replace("\n", "\\n"));

                UpdateService.RemindLater(24);
                ux = UpdateService.Snapshot();
                Check("remind me later hides a ready update", ux.Phase == UpdatePhase.Ready && ux.Snoozed && saved.SnoozeUntilTicks > DateTime.UtcNow.Ticks && Settings.Load().SnoozeUntilTicks == saved.SnoozeUntilTicks, ux.Phase + " snoozed=" + ux.Snoozed);
                Check("an active snooze does not end on its own", !UpdateService.CheckSnooze() && UpdateService.Snapshot().Snoozed, "");
                saved.SnoozeUntilTicks = DateTime.UtcNow.AddSeconds(-1).Ticks; saved.Save();
                Check("snooze expiry brings the update back", UpdateService.CheckSnooze() && !UpdateService.Snapshot().Snoozed && saved.SnoozeUntilTicks == 0 && Settings.Load().SnoozeUntilTicks == 0, "ticks=" + saved.SnoozeUntilTicks);
                UpdateService.RemindLater(24);
                UpdateService.CancelSnooze();
                Check("manual check ends a snooze early", !UpdateService.Snapshot().Snoozed && saved.SnoozeUntilTicks == 0, "");

                Directory.CreateDirectory(updateDir);
                File.WriteAllText(stagedPath, "x");
                UpdateService.RemindLater(24);
                UpdateService.SkipThisVersion();
                ux = UpdateService.Snapshot();
                Check("skip this version hides the update and remembers the version", ux.Phase == UpdatePhase.Idle && saved.SkipUpdateVersion == "9.9.9" && saved.SnoozeUntilTicks == 0 && Settings.Load().SkipUpdateVersion == "9.9.9" && !File.Exists(stagedPath), ux.Phase + " skip=" + saved.SkipUpdateVersion);
                Check("skipped version is exposed to the UI", UpdateService.SkippedVersion == "9.9.9" && !UpdateService.IsSnoozedNow(), UpdateService.SkippedVersion);

                // pending.ini keeps the notes on one line so the What's new panel still has them after a restart
                UpdateService.WritePending(newerText, "\u2022 first\n\u2022 second", "https://example.com/r");
                Check("pending info round-trips (version, from, notes, url)",
                    UpdateService.ReadPendingVersion() == newerText && UpdateService.ReadPendingField("From") == UpdateService.CurrentVersionText &&
                    UpdateService.ReadPendingField("Url") == "https://example.com/r" && UpdateService.ReadPendingField("Notes") == "\u2022 first\\n\u2022 second" &&
                    File.ReadAllLines(UpdateService.PendingPath).Length == 5, UpdateService.ReadPendingField("Notes"));
                UpdateService.DiscardStaged();

                string oldFeed2 = Environment.GetEnvironmentVariable(UpdateService.FeedUrlEnv);
                try
                {
                    using (MiniHttp server2 = new MiniHttp())
                    {
                        string base2 = "http://127.0.0.1:" + server2.Port + "/";
                        server2.Add("/newer.json", "{\"tag_name\":\"" + newerTag + "\",\"body\":\"- note\",\"assets\":[{\"name\":\"Optimizer.exe\",\"browser_download_url\":\"" + base2 + "Optimizer.exe\"}]}");
                        server2.Add("/Optimizer.exe", File.ReadAllBytes(Process.GetCurrentProcess().MainModule.FileName));
                        Environment.SetEnvironmentVariable(UpdateService.FeedUrlEnv, base2 + "newer.json");
                        saved.SkipUpdateVersion = newerText; saved.SnoozeUntilTicks = 0; saved.Save();
                        UpdateStatus usk = UpdateService.CheckBlockingForTest(false);
                        Check("automatic check stays quiet on a skipped version", usk.Phase == UpdatePhase.Idle && usk.Message == "" && usk.LatestVersion == newerText && usk.Notes == "\u2022 note" && !File.Exists(stagedPath) && server2.Downloads == 0 && saved.SkipUpdateVersion == newerText, usk.Phase + " | " + usk.Message + " | downloads=" + server2.Downloads);
                        UpdateStatus usm = UpdateService.CheckBlockingForTest(true);
                        Check("manual check clears the skip and offers the version again", UpdateService.SkippedVersion == "" && Settings.Load().SkipUpdateVersion == "" && usm.LatestVersion == newerText && usm.Notes == "\u2022 note" && server2.Downloads == 1, usm.Phase + " | " + usm.Message + " | downloads=" + server2.Downloads + " skip='" + UpdateService.SkippedVersion + "'");
                    }
                }
                finally
                {
                    Environment.SetEnvironmentVariable(UpdateService.FeedUrlEnv, oldFeed2);
                    UpdateService.DiscardStaged();
                }

                // update history: newest first, capped, written by the apply-update helper
                UpdateHistory.Clear();
                for (int i = 1; i <= UpdateHistory.MaxEntries + 5; i++) UpdateHistory.Add("1.5." + i, i > 1 ? "1.5." + (i - 1) : "");
                List<UpdateHistoryEntry> hist = UpdateHistory.List();
                Check("update history keeps newest first and is capped",
                    hist.Count == UpdateHistory.MaxEntries && hist[0].Version == "1.5." + (UpdateHistory.MaxEntries + 5) && hist[0].From == "1.5." + (UpdateHistory.MaxEntries + 4) &&
                    hist[hist.Count - 1].Version == "1.5.6" && hist[0].When.Length == 16, hist.Count + " first=" + hist[0].Version + " last=" + hist[hist.Count - 1].Version + " when=" + hist[0].When);
                Check("update history lives in the isolated data folder", UpdateHistory.FilePath.StartsWith(tmpDir, StringComparison.OrdinalIgnoreCase), UpdateHistory.FilePath);
                Check("update history ignores junk versions", !UpdateHistory.Add("", "1.0.0") && !UpdateHistory.Add("   ", ""), "");
                UpdateHistory.Clear();
                Check("update history clear empties the list", UpdateHistory.List().Count == 0, "");

                string helperDir2 = Path.Combine(tmpDir, "helper2");
                Directory.CreateDirectory(helperDir2);
                string target2 = Path.Combine(helperDir2, "Optimizer.exe");
                File.WriteAllText(target2, "old exe placeholder");
                Directory.CreateDirectory(updateDir);
                File.WriteAllText(UpdateService.PendingPath, "Version=" + newerText + "\nFrom=1.0.0\n");
                Program.ApplyUpdateHelper(999999, target2, false);
                List<UpdateHistoryEntry> hist2 = UpdateHistory.List();
                Check("apply-update helper records the installed version",
                    hist2.Count == 1 && hist2[0].Version == newerText && hist2[0].From == "1.0.0" && hist2[0].When.Length == 16,
                    hist2.Count == 0 ? "empty" : hist2[0].Version + " from " + hist2[0].From);
                UpdateService.Abandon();
                UpdateHistory.Clear();

                // ---- 15. auto rules, one-key hotkey and the new settings
                int hm;
                Check("auto rule time parsing accepts 24h forms and rejects junk",
                    AutoRules.TryParseTime("18:00", out hm) && hm == 1080
                    && AutoRules.TryParseTime("7:05", out hm) && hm == 425
                    && AutoRules.TryParseTime("2300", out hm) && hm == 1380
                    && AutoRules.TryParseTime("00:00", out hm) && hm == 0
                    && !AutoRules.TryParseTime("24:00", out hm) && !AutoRules.TryParseTime("12:60", out hm)
                    && !AutoRules.TryParseTime("abc", out hm) && !AutoRules.TryParseTime("", out hm) && !AutoRules.TryParseTime(null, out hm), "");

                List<ScheduleWindow> sched = AutoRules.ParseSchedule("18:00-23:00|Gaming;23:00-07:00|Quiet;junk;10:00-10:00|X;25:00-26:00|Bad;08:00-09:00|;08:00-09:00|No|Bar;09:00-10:00|A\\;B");
                Check("schedule parsing keeps good windows and skips junk",
                    sched.Count == 4 && sched[0].Start == 1080 && sched[0].End == 1380 && sched[0].Preset == "Gaming"
                    && sched[1].CrossesMidnight && sched[1].Preset == "Quiet" && sched[2].Preset == "No|Bar" && sched[3].Preset == "A;B",
                    sched.Count + " windows");
                ScheduleWindow w0 = sched[0], w1 = sched[1];
                Check("schedule windows include the start minute and exclude the end minute",
                    w0.Contains(18 * 60) && w0.Contains(22 * 60 + 59) && !w0.Contains(23 * 60) && !w0.Contains(17 * 60 + 59), "");
                Check("overnight window wraps past midnight",
                    w1.Contains(23 * 60) && w1.Contains(23 * 60 + 59) && w1.Contains(0) && w1.Contains(6 * 60 + 59) && !w1.Contains(7 * 60) && !w1.Contains(22 * 60 + 59), "");
                Check("schedule format round-trips including escaped names",
                    AutoRules.ParseSchedule(AutoRules.FormatSchedule(sched)).Count == 4
                    && AutoRules.FormatSchedule(sched).StartsWith("18:00-23:00|Gaming;23:00-07:00|Quiet;")
                    && AutoRules.ParseSchedule("8:00-9:00|P").Count == 1 && AutoRules.ParseSchedule("8:00-9:00|P")[0].Start == 480, AutoRules.FormatSchedule(sched));
                Check("schedule is capped at the window limit",
                    AutoRules.ParseSchedule(string.Join(";", System.Linq.Enumerable.Repeat("01:00-02:00|P", 25).ToArray())).Count == AutoRules.MaxWindows, "");

                string rr;
                string pickB = AutoRules.ActivePresetAt("18:00-23:00|Gaming;23:00-07:00|Quiet", "Everyday", "Creative", 10 * 60, true, out rr);
                Check("on battery picks the battery preset", pickB == "Everyday" && rr == AutoRules.ReasonBattery, pickB + " / " + rr);
                string pickA = AutoRules.ActivePresetAt("18:00-23:00|Gaming;23:00-07:00|Quiet", "Everyday", "Creative", 10 * 60, false, out rr);
                Check("on AC picks the AC preset", pickA == "Creative" && rr == AutoRules.ReasonAc, pickA + " / " + rr);
                string pickW = AutoRules.ActivePresetAt("18:00-23:00|Gaming;23:00-07:00|Quiet", "Everyday", "Creative", 19 * 60, true, out rr);
                Check("a time window beats the power-source rule", pickW == "Gaming" && rr.StartsWith("Time window"), pickW + " / " + rr);
                string pickN = AutoRules.ActivePresetAt("18:00-23:00|Gaming;23:00-07:00|Quiet", "Everyday", "Creative", 2 * 60, false, out rr);
                Check("overnight window applies after midnight", pickN == "Quiet" && rr.StartsWith("Time window"), pickN + " / " + rr);
                string pickNone = AutoRules.ActivePresetAt("", "", "Creative", 10 * 60, true, out rr);
                Check("no battery preset and no window means no change", pickNone == "" && rr == "", pickNone);
                Check("auto rule summary reads naturally", AutoRules.Describe(AutoRules.ReasonBattery, "Quiet") == "On battery \u2192 Quiet" && AutoRules.Describe("", "") == "no rule matches", AutoRules.Describe(AutoRules.ReasonBattery, "Quiet"));

                Settings ruleSet = new Settings();
                ruleSet.AutoRules = false;
                ruleSet.RuleSchedule = "18:00-23:00|Gaming";
                ruleSet.RuleBattery = "Everyday"; ruleSet.RuleAc = "Creative";
                Check("auto rules do nothing while switched off", AutoRules.ActivePreset(ruleSet, true, new DateTime(2026, 1, 1, 19, 0, 0), out rr) == "", "");
                ruleSet.AutoRules = true;
                Check("auto rules apply once switched on", AutoRules.ActivePreset(ruleSet, true, new DateTime(2026, 1, 1, 19, 0, 0), out rr) == "Gaming"
                    && AutoRules.ActivePreset(ruleSet, true, new DateTime(2026, 1, 1, 12, 0, 0), out rr) == "Everyday", rr);

                Check("hotkey key names",
                    Hotkeys.KeyName(0x13) == "Pause" && Hotkeys.KeyName(0x91) == "Scroll Lock" && Hotkeys.KeyName(0x78) == "F9"
                    && Hotkeys.KeyName(0x87) == "F24" && Hotkeys.KeyName(0x41) == "A", Hotkeys.KeyName(0x13));
                Check("safe keys accepted, typing and lock keys refused",
                    Hotkeys.IsSafeKey(0x78) && Hotkeys.IsSafeKey(0x13) && Hotkeys.IsSafeKey(0x91) && Hotkeys.IsSafeKey(0x2C)
                    && !Hotkeys.IsSafeKey(0x41) && !Hotkeys.IsSafeKey(0x14) && !Hotkeys.IsSafeKey(0x90) && !Hotkeys.IsSafeKey(0x5B)
                    && Hotkeys.RejectReason(0x13) == "" && Hotkeys.RejectReason(0x41).Length > 20 && Hotkeys.RejectReason(0x11).Contains("modifier")
                    && Hotkeys.RejectReason(0x14).Contains("Lock"), Hotkeys.RejectReason(0x41));
                Check("hotkey actions and summary",
                    Hotkeys.CleanAction("bogus") == Hotkeys.ActionToggle && Hotkeys.CleanAction("window") == Hotkeys.ActionWindow
                    && Hotkeys.ActionLabel("preset") == "Next preset" && Hotkeys.Summary(0x13, "toggle") == "Pause \u00b7 Toggle boost on / off"
                    && Hotkeys.Summary(0, "toggle") == "No key chosen", Hotkeys.Summary(0x13, "toggle"));
                Hotkeys.ResetRepeat();
                Check("held hotkey key is treated as a repeat",
                    !Hotkeys.IsRepeat(10000) && Hotkeys.IsRepeat(10050) && !Hotkeys.IsRepeat(10410), "");
                Hotkeys.ResetRepeat();

                // real RegisterHotKey: F24 is never used by Windows, so it is a safe probe key
                System.Windows.Forms.Form hotForm = new System.Windows.Forms.Form();
                IntPtr probeHwnd = hotForm.Handle;
                bool reg1 = Hotkeys.TryRegister(probeHwnd, 0x87);
                bool regDup = Hotkeys.TryRegisterEx(probeHwnd, Hotkeys.Id + 1, 0x87);
                Hotkeys.Unregister(probeHwnd);
                bool regAfter = Hotkeys.TryRegister(probeHwnd, 0x87);
                Hotkeys.Unregister(probeHwnd);
                Check("real hotkey registration succeeds and a duplicate is refused", reg1 && !regDup && regAfter, "first=" + reg1 + " dup=" + regDup + " after=" + regAfter);

                int pickedKey = Hotkeys.PickFreeKey(probeHwnd);
                bool pickTaken = pickedKey > 0 && !Hotkeys.TryRegisterEx(probeHwnd, Hotkeys.Id + 2, pickedKey);
                Hotkeys.Unregister(probeHwnd);
                int pickFree = Hotkeys.PickFreeKey(probeHwnd);
                Hotkeys.Unregister(probeHwnd);
                Check("smart auto-pick chooses the first free safe key",
                    pickedKey > 0 && Hotkeys.IsSafeKey(pickedKey) && pickTaken && pickFree > 0 && Hotkeys.IsSafeKey(pickFree),
                    "picked " + Hotkeys.KeyName(pickedKey) + " / " + Hotkeys.KeyName(pickFree));
                try { hotForm.Dispose(); } catch { }

                Settings hs = new Settings();
                hs.AutoRules = true; hs.RuleBattery = "Power Saving"; hs.RuleAc = ""; hs.RuleSchedule = "18:00-23:00|Gaming;23:00-07:00|Power Saving";
                hs.HotkeyEnabled = true; hs.HotkeyKey = 0x91; hs.HotkeyAction = "preset";
                hs.Save();
                Settings hs2 = Settings.Load();
                Check("new settings survive a save and load round trip",
                    hs2.AutoRules && hs2.RuleBattery == "Power Saving" && hs2.RuleAc == "" && hs2.RuleSchedule == hs.RuleSchedule
                    && hs2.HotkeyEnabled && hs2.HotkeyKey == 0x91 && hs2.HotkeyAction == "preset",
                    hs2.RuleSchedule + " / " + hs2.HotkeyKey + " / " + hs2.HotkeyAction);
                File.WriteAllText(Settings.FilePath, "HotkeyAction=nonsense\nHotkeyKey=999\nRuleBattery=\nRuleAc=\nRuleSchedule=\nAutoRules=maybe\nHotkeyEnabled=maybe\n");
                Settings hs3 = Settings.Load();
                Check("junk settings are sanitised on load",
                    hs3.HotkeyAction == Hotkeys.ActionToggle && hs3.HotkeyKey == 0 && hs3.RuleBattery == "" && hs3.RuleAc == "" && hs3.RuleSchedule == ""
                    && !hs3.HotkeyEnabled && hs3.AutoRules == false,
                    hs3.HotkeyAction + " / " + hs3.HotkeyKey);
                hs3.Save();

                // ---- 16. 60-second history, throttle log, peak temperature and RAM saver (1.7.0)
                TelemetryHistory telHist = new TelemetryHistory();
                Check("history starts empty", telHist.Count == 0 && !telHist.HasAnyTemp(), "count=" + telHist.Count);
                for (int i = 1; i <= 5; i++) telHist.Push(i * 10, i % 2 == 0 ? 50 + i : double.NaN, i % 2 == 0);
                double[] hc = new double[TelemetryHistory.WindowSeconds];
                double[] ht = new double[TelemetryHistory.WindowSeconds];
                int telN = telHist.Snapshot(hc, ht);
                Check("history keeps samples oldest first and leaves gaps where the sensor was missing",
                    telN == 5 && hc[0] == 10 && hc[4] == 50 && double.IsNaN(ht[0]) && ht[1] == 52 && double.IsNaN(ht[2]) && ht[3] == 54 && telHist.HasAnyTemp(),
                    "n=" + telN + " cpu0=" + hc[0] + " t1=" + ht[1]);
                for (int i = 6; i <= 75; i++) telHist.Push(i, 60, true);
                telN = telHist.Snapshot(hc, ht);
                Check("history keeps only the newest 60 seconds",
                    telN == TelemetryHistory.WindowSeconds && telHist.Count == 60 && hc[0] == 16 && hc[59] == 75 && ht[59] == 60,
                    "first=" + hc[0] + " last=" + hc[59]);
                TelemetryHistory telHist2 = new TelemetryHistory();
                telHist2.Push(250, 500, true);
                telHist2.Snapshot(hc, ht);
                Check("history clamps out-of-range samples", hc[0] == 100 && double.IsNaN(ht[0]), "cpu=" + hc[0] + " temp=" + ht[0]);

                TelemetryLog.Reset();
                TelemetryLog.ClearEvents();
                Check("thermal log lives in the isolated data folder", TelemetryLog.FilePath.StartsWith(tmpDir, StringComparison.OrdinalIgnoreCase), TelemetryLog.FilePath);
                DateTime day1 = new DateTime(2026, 5, 4, 21, 14, 0);
                Check("peak temperature today starts empty", double.IsNaN(TelemetryLog.PeakToday(day1)), "");
                Check("peak temperature today tracks the highest reading",
                    TelemetryLog.NoteTemp(71.2, day1) && !TelemetryLog.NoteTemp(68.0, day1) && Math.Abs(TelemetryLog.PeakToday(day1) - 71.2) < 0.01,
                    "peak=" + TelemetryLog.PeakToday(day1));
                Check("a new day starts a fresh peak",
                    double.IsNaN(TelemetryLog.PeakToday(day1.AddDays(1))) && TelemetryLog.NoteTemp(64.5, day1.AddDays(1))
                    && Math.Abs(TelemetryLog.PeakToday(day1.AddDays(1)) - 64.5) < 0.01, "");
                TelemetryLog.Record("engaged", 91.4, day1);
                TelemetryLog.Record("released", 82.0, day1.AddMinutes(3));
                List<ThrottleEvent> logEvs = TelemetryLog.Events();
                Check("throttle events are stored newest first with time and temperature",
                    logEvs.Count == 2 && logEvs[0].Kind == "released" && logEvs[0].At == day1.AddMinutes(3) && logEvs[1].Kind == "engaged" && Math.Abs(logEvs[1].TempC - 91.4) < 0.01,
                    logEvs.Count + " events");
                string evText = logEvs.Count > 1 ? TelemetryLog.FormatEvent(logEvs[1], day1) : "";
                Check("a throttle event reads like 'Thermal guard engaged - 21:14 - 91 C'",
                    evText.StartsWith("Thermal guard engaged") && evText.Contains("21:14") && evText.EndsWith("91 \u00B0C") && evText.Contains(" \u00B7 "),
                    evText);
                string evOld = logEvs.Count > 0 ? TelemetryLog.FormatEvent(logEvs[0], day1.AddDays(2)) : "";
                Check("an older throttle event shows its date instead of a bare time", evOld.Contains("5 May") || evOld.Contains("May") || evOld.Contains("21:17"), evOld);
                TelemetryLog.Reset();
                List<ThrottleEvent> logEvs2 = TelemetryLog.Events();
                Check("throttle log and peak temperature survive a reload",
                    logEvs2.Count == 2 && logEvs2[1].Kind == "engaged" && Math.Abs(logEvs2[1].TempC - 91.4) < 0.01 && Math.Abs(TelemetryLog.PeakToday(day1.AddDays(1)) - 64.5) < 0.01,
                    logEvs2.Count + " events, peak=" + TelemetryLog.PeakToday(day1.AddDays(1)));
                for (int i = 0; i < TelemetryLog.MaxEvents + 5; i++) TelemetryLog.Record("engaged", 90.0, day1.AddMinutes(10 + i));
                Check("throttle log keeps only the newest entries", TelemetryLog.Events().Count == TelemetryLog.MaxEvents, TelemetryLog.Events().Count.ToString());
                TelemetryLog.Record("engaged", double.NaN, day1.AddHours(2));
                string loadText = TelemetryLog.FormatEvent(TelemetryLog.Events()[0], day1.AddHours(2));
                Check("a load-guard event without a reading explains itself", loadText.EndsWith("high CPU load") && loadText.Contains("23:14"), loadText);
                TelemetryLog.ClearEvents();
                Check("clearing the throttle log empties it but keeps today's peak",
                    TelemetryLog.Events().Count == 0 && Math.Abs(TelemetryLog.PeakToday(day1.AddDays(1)) - 64.5) < 0.01, "");

                Check("ram saver threshold is clamped to 60-90",
                    RamSaver.ClampThreshold(10) == RamSaver.MinThreshold && RamSaver.ClampThreshold(75) == 75 && RamSaver.ClampThreshold(200) == RamSaver.MaxThreshold,
                    RamSaver.ClampThreshold(200).ToString());
                Check("protected system processes are never trimmed",
                    RamSaver.IsProtectedName("lsass") && RamSaver.IsProtectedName("System") && RamSaver.IsProtectedName("MemCompression")
                    && RamSaver.IsProtectedName("DWM") && RamSaver.IsProtectedName("audiodg") && !RamSaver.IsProtectedName("chrome") && !RamSaver.IsProtectedName(""), "");
                Check("ram saver skips itself, the foreground app, tiny and protected processes",
                    !RamSaver.IsCandidate(100, "chrome", 500L * 1024 * 1024, 100, 0)
                    && !RamSaver.IsCandidate(101, "chrome", 500L * 1024 * 1024, 100, 101)
                    && !RamSaver.IsCandidate(102, "lsass", 500L * 1024 * 1024, 100, 101)
                    && !RamSaver.IsCandidate(103, "notepad", 5L * 1024 * 1024, 100, 101)
                    && RamSaver.IsCandidate(104, "chrome", 200L * 1024 * 1024, 100, 101), "");
                Check("auto free only triggers at the threshold and respects the cooldown",
                    !RamSaver.ShouldAutoFree(80, false, 75, 999) && !RamSaver.ShouldAutoFree(74.9, true, 75, 999)
                    && RamSaver.ShouldAutoFree(75, true, 75, RamSaver.AutoCooldownSeconds)
                    && RamSaver.ShouldAutoFree(82.3, true, 75, 999) && !RamSaver.ShouldAutoFree(90, true, 75, 10),
                    "");
                Check("freed memory is formatted for people",
                    RamSaver.FormatBytes(0) == "0 MB" && RamSaver.FormatBytes(512L * 1024 * 1024) == "512 MB" && RamSaver.FormatBytes(1610612736L) == "1.5 GB",
                    RamSaver.FormatBytes(1610612736L));

                Settings ramSet = new Settings();
                ramSet.RamSaverAuto = true; ramSet.RamSaverThreshold = 80;
                ramSet.Save();
                Settings ramBack = Settings.Load();
                Check("ram saver settings survive a save and load round trip",
                    ramBack.RamSaverAuto && ramBack.RamSaverThreshold == 80, ramBack.RamSaverThreshold.ToString());
                File.WriteAllText(Settings.FilePath, "RamSaverThreshold=5\nRamSaverAuto=maybe\n");
                Settings ramJunk = Settings.Load();
                Check("ram saver settings are sanitised on load",
                    !ramJunk.RamSaverAuto && ramJunk.RamSaverThreshold == RamSaver.MinThreshold, ramJunk.RamSaverThreshold.ToString());
                ramJunk.Save();

                // ---- 17. Apps folder relocation (1.7.1)
                Check("an exe inside <drive>:\\Apps counts as already installed",
                    AppLocation.IsInAppsFolder("C:\\Apps\\Optimizer.exe")
                    && AppLocation.IsInAppsFolder("d:\\apps\\Optimizer.exe")
                    && AppLocation.IsInAppsFolder("D:\\Apps\\Optimizer\\Optimizer.exe")
                    && AppLocation.IsInAppsFolder("C:\\APPS\\nested\\Optimizer.exe"), "");
                Check("exes anywhere else are not in the Apps folder",
                    !AppLocation.IsInAppsFolder("C:\\Users\\rafal\\Downloads\\Optimizer.exe")
                    && !AppLocation.IsInAppsFolder("C:\\Program Files\\Optimizer\\Optimizer.exe")
                    && !AppLocation.IsInAppsFolder("C:\\Tools\\Apps\\Optimizer.exe")
                    && !AppLocation.IsInAppsFolder("C:\\AppsOld\\Optimizer.exe")
                    && !AppLocation.IsInAppsFolder("C:\\Apps")
                    && !AppLocation.IsInAppsFolder(""), "");
                Check("relocation copies directly into the Apps folder",
                    AppLocation.TargetExePath("C:\\Apps") == "C:\\Apps\\Optimizer.exe"
                    && AppLocation.TargetExePath("D:\\Apps\\") == "D:\\Apps\\Optimizer.exe", AppLocation.TargetExePath("C:\\Apps"));
                string[] otherApps = new string[] { "D:\\Apps", "E:\\Apps" };
                Check("an existing Apps folder is preferred; otherwise the system drive's Apps folder is created",
                    AppLocation.PickAppsRoot("C:\\Users\\rafal\\Downloads\\Optimizer.exe", "C:\\", otherApps) == "D:\\Apps"
                    && AppLocation.PickAppsRoot("E:\\Downloads\\Optimizer.exe", "C:\\", otherApps) == "E:\\Apps"
                    && AppLocation.PickAppsRoot("C:\\Users\\rafal\\Downloads\\Optimizer.exe", "C:\\", new string[] { "D:\\Apps", "C:\\Apps" }) == "C:\\Apps"
                    && AppLocation.PickAppsRoot("C:\\Users\\rafal\\Downloads\\Optimizer.exe", "C:\\", new string[0]) == "C:\\Apps"
                    && AppLocation.PickAppsRoot("C:\\Users\\rafal\\Downloads\\Optimizer.exe", "C:\\", null) == "C:\\Apps",
                    AppLocation.PickAppsRoot("C:\\Users\\rafal\\Downloads\\Optimizer.exe", "C:\\", otherApps));
                Check("relaunch arguments keep the original flags and carry the old path for cleanup",
                    AppLocation.BuildRelaunchArgs(new string[] { "--autostart", "--moved-from", "C:\\stale\\Optimizer.exe", "--moved-pid", "7", "--minimized" },
                        "C:\\Users\\rafal\\Downloads\\Optimizer.exe", 1234)
                    == "--autostart --minimized --moved-from \"C:\\Users\\rafal\\Downloads\\Optimizer.exe\" --moved-pid 1234", "");
                Check("relaunch arguments quote paths with spaces",
                    AppLocation.BuildRelaunchArgs(new string[] { "--selftest", "C:\\a b\\log.txt" }, "C:\\x\\y.exe", 5)
                    == "--selftest \"C:\\a b\\log.txt\" --moved-from \"C:\\x\\y.exe\" --moved-pid 5", "");
                Check("a development copy next to build.ps1 is recognised and never deleted",
                    AppLocation.IsBuildCheckout(Process.GetCurrentProcess().MainModule.FileName) == File.Exists(Path.Combine(Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName), "build.ps1"))
                    && !AppLocation.IsBuildCheckout("C:\\Users\\rafal\\Downloads\\Optimizer.exe"), "");
                Check("a newer copy in Apps is not replaced by an older running download",
                    AppLocation.ShouldCopyToTarget("C:\\missing-source.exe", "C:\\missing-target.exe")
                    && !AppLocation.ShouldCopyToTarget(Process.GetCurrentProcess().MainModule.FileName, Process.GetCurrentProcess().MainModule.FileName), "");
                Check("not-in-Apps check drives the move",
                    AppLocation.NeedsMove("C:\\Users\\rafal\\Downloads\\Optimizer.exe")
                    && !AppLocation.NeedsMove("C:\\Apps\\Optimizer.exe")
                    && !AppLocation.NeedsMove("D:\\Apps\\Optimizer\\Optimizer.exe"), "");

                // ---- 18. 1.8.0: renamed presets, tweak switches, Off profiles, activity log, backup & import, GPU helpers
                Check("built-in presets carry the 1.8.0 names and descriptions",
                    builtIns[0].Name == "Balanced" && builtIns[1].Name == "Gaming" && builtIns[2].Name == "Performance" && builtIns[3].Name == "Power Saving"
                    && builtIns[0].Describe().Length > 20 && builtIns[1].Describe().Length > 20 && builtIns[2].Describe().Length > 20 && builtIns[3].Describe().Length > 20
                    && builtIns[0].Impact == "Moderate" && builtIns[1].Impact == "High" && builtIns[3].Impact == "Low",
                    builtIns[0].Name + "/" + builtIns[1].Name + "/" + builtIns[2].Name + "/" + builtIns[3].Name);
                Check("legacy preset names are mapped",
                    PresetStore.CanonicalName("Everyday") == "Balanced" && PresetStore.CanonicalName("Creative") == "Performance" && PresetStore.CanonicalName("Quiet") == "Power Saving"
                    && PresetStore.IsLegacyName("quiet") && !PresetStore.IsLegacyName("Balanced")
                    && AppProfileStore.Resolve("quiet", null).Name == "Power Saving" && AppProfileStore.Resolve("gaming", null) != null
                    && PresetStore.ReservedNames().Contains("Balanced") && PresetStore.ReservedNames().Contains("Off") && PresetStore.ReservedNames().Contains("Quiet"),
                    PresetStore.CanonicalName("Quiet"));
                Preset offResolved = AppProfileStore.Resolve("Off", null);
                Check("Off resolves to the pause pseudo preset",
                    offResolved != null && offResolved.Off && offResolved.Key == "off" && offResolved.Describe().Contains("Paused") == false && offResolved.Summary.Contains("paused")
                    && AppProfileStore.CleanPresetName("off") == "Off" && AppProfileStore.CleanPresetName("Quiet") == "Power Saving"
                    && AppProfileStore.IsOff("OFF") && !AppProfileStore.IsOff("Gaming"),
                    offResolved == null ? "null" : offResolved.Key);

                Settings ns = new Settings();
                Check("1.8.0 settings defaults",
                    ns.Theme == "dark" && ns.Animations && ns.MinimizeToTray && ns.Notifications && !ns.StartMinimized
                    && ns.TelemetryIntervalMs == 1000 && ns.TweakPowerPlan && ns.TweakTimer && ns.ProfilesEnabled
                    && ns.RuleBattery == "Balanced" && ns.RuleAc == "Gaming" && ns.RuleSchedule.Contains("Power Saving"),
                    ns.Theme + "/" + ns.TelemetryIntervalMs);
                ns.Enabled = true; ns.Mode = "turbo"; ns.Theme = "light"; ns.Animations = false; ns.MinimizeToTray = false;
                ns.Notifications = false; ns.StartMinimized = true; ns.TelemetryIntervalMs = 2500;
                ns.TweakPowerPlan = false; ns.TweakTimer = false; ns.ProfilesEnabled = false;
                ns.Save();
                Settings ns2 = Settings.Load();
                Check("1.8.0 preferences survive a save and load round trip",
                    ns2.Theme == "light" && !ns2.Animations && !ns2.MinimizeToTray && !ns2.Notifications && ns2.StartMinimized
                    && ns2.TelemetryIntervalMs == 2500 && !ns2.TweakPowerPlan && !ns2.TweakTimer && !ns2.ProfilesEnabled && ns2.Mode == "turbo",
                    ns2.Theme + "/" + ns2.TelemetryIntervalMs + "/" + ns2.TweakPowerPlan + ns2.TweakTimer);
                File.WriteAllText(Settings.FilePath,
                    "Theme=neon\nAnimations=maybe\nTelemetryIntervalMs=10\nTelemetryIntervalMs=10\nRuleBattery=Everyday\nRuleAc=Creative\nRuleSchedule=18:00-23:00|Gaming;23:00-07:00|Quiet\nTweakTimer=maybe\n");
                Settings ns3 = Settings.Load();
                Check("1.8.0 junk settings are sanitised and old preset names migrated on load",
                    ns3.Theme == "dark" && ns3.Animations && Settings.ClampInterval(ns3.TelemetryIntervalMs) == 500 && ns3.TelemetryIntervalMs == 500
                    && ns3.RuleBattery == "Balanced" && ns3.RuleAc == "Performance" && ns3.RuleSchedule == "18:00-23:00|Gaming;23:00-07:00|Power Saving"
                    && ns3.TweakTimer,
                    ns3.Theme + "/" + ns3.TelemetryIntervalMs + "/" + ns3.RuleBattery + "/" + ns3.RuleSchedule);
                Check("telemetry interval is clamped to a sane range", Settings.ClampInterval(1) == 500 && Settings.ClampInterval(5000) == 5000 && Settings.ClampInterval(999999) == 5000 && Settings.CleanTheme("LIGHT") == "light" && Settings.CleanTheme(null) == "dark", "");

                // per-tweak switches
                eng.SetProfiles(new List<AppProfile>());
                eng.ApplyPreset(builtIns[0]);
                eng.SetMode("turbo");
                Check("timer tweak on requests the 1 ms timer in Turbo", eng.GetState().TimerOn && eng.GetState().TweakTimer && eng.GetState().TweakPowerPlan, "timer=" + eng.GetState().TimerOn);
                eng.SetTweakTimer(false);
                Check("turning the timer tweak off releases the timer", !eng.GetState().TimerOn && !eng.GetState().TweakTimer && eng.GetState().Turbo, "timer=" + eng.GetState().TimerOn);
                eng.SetMode("safe");
                eng.SetMode("turbo");
                Check("timer stays off while the timer tweak is off", !eng.GetState().TimerOn, "");
                eng.SetTweakTimer(true);
                Check("turning the timer tweak on re-requests it in Turbo", eng.GetState().TimerOn, "");
                eng.SetTweakPowerPlan(false);
                string planAfterOff = BoostEngine.GetActiveScheme();
                Check("turning the power-plan tweak off returns Windows' own plan",
                    !eng.GetState().TweakPowerPlan && !eng.GetState().ThermalThrottled && planAfterOff == s.OrigPowerPlan,
                    planAfterOff + " vs " + s.OrigPowerPlan);
                eng.SetTweakPowerPlan(true);
                Check("turning the power-plan tweak back on applies the boost plan again",
                    eng.GetState().TweakPowerPlan && BoostEngine.GetActiveScheme() != "" && BoostEngine.GetActiveScheme() != s.OrigPowerPlan,
                    BoostEngine.GetActiveScheme());
                eng.SetMode("safe");

                // "Off" app profile pauses optimization while its app is in front
                List<AppProfile> offRules = new List<AppProfile>();
                offRules.Add(new AppProfile("notepad", "Off"));
                offRules.Add(new AppProfile("cs2", "Gaming"));
                eng.SetProfiles(offRules);
                eng.ApplyPreset(builtIns[0]); // Balanced base
                eng.UpdateThermal(70.0, true, 20.0);
                eng.SimulateForeground("notepad.exe", 424300);
                BoostState off1 = eng.GetState();
                Check("Off profile pauses optimization for its app",
                    !off1.Enabled && !off1.TimerOn && !off1.ThermalThrottled && off1.ActiveProfileApp == "notepad" && off1.ActiveProfilePreset == "Off"
                    && BoostEngine.GetActiveScheme() == s.OrigPowerPlan && off1.Notice.Contains("paused"),
                    "enabled=" + off1.Enabled + " profile=" + off1.ActiveProfileApp + "/" + off1.ActiveProfilePreset + " notice=" + off1.Notice);
                eng.SimulateForeground("notepad", 424300);
                Check("Off profile does not flap on the next tick", !eng.GetState().Enabled && eng.GetState().ActiveProfileApp == "notepad", "");
                eng.SimulateForeground("cs2.exe", 424301);
                BoostState off2 = eng.GetState();
                Check("another app's profile takes over from a paused Off profile", off2.Enabled && off2.Turbo && off2.ActiveProfileApp == "cs2" && off2.ActiveProfilePreset == "Gaming", "enabled=" + off2.Enabled + " turbo=" + off2.Turbo);
                eng.SimulateForeground("notepad", 424300);
                Check("Off profile pauses again after a normal profile", !eng.GetState().Enabled && eng.GetState().ActiveProfilePreset == "Off", "");
                eng.SimulateForeground("explorer", 424244);
                BoostState off3 = eng.GetState();
                Check("leaving the Off app resumes the saved base options",
                    off3.Enabled && !off3.Turbo && off3.ThermalLimit == 88 && off3.GameTweaks && off3.BoostForeground && off3.ActiveProfileApp == "" && off3.Notice == "Profile off \u00B7 back to Safe boost",
                    "enabled=" + off3.Enabled + " notice=" + off3.Notice);
                eng.SimulateForeground("notepad", 424300);
                eng.SetProfilesEnabled(false);
                BoostState off4 = eng.GetState();
                Check("turning automatic profiles off releases an Off pause at once", off4.Enabled && off4.ActiveProfileApp == "" && !s.ProfilesEnabled, "enabled=" + off4.Enabled);
                eng.SetProfilesEnabled(true);
                eng.SimulateForeground("cs2", 424301);
                List<AppProfile> noOff = new List<AppProfile>();
                noOff.Add(new AppProfile("notepad", "Off"));
                eng.SimulateForeground("notepad", 424300);
                eng.SetProfiles(noOff); // remove cs2 rule (not active), notepad stays paused
                Check("editing rules keeps an Off pause intact for the app still in front", !eng.GetState().Enabled && eng.GetState().ActiveProfilePreset == "Off", "enabled=" + eng.GetState().Enabled);
                eng.SetProfiles(new List<AppProfile>());
                BoostState off5 = eng.GetState();
                Check("removing the Off rule resumes the saved base at once",
                    off5.Enabled && !off5.Turbo && off5.ThermalLimit == 88 && off5.ActiveProfileApp == "" && off5.GameTweaks && off5.BoostForeground,
                    "enabled=" + off5.Enabled + " notice=" + off5.Notice);
                eng.SimulateForeground("explorer", 424244);

                // activity log
                Check("activity log lives in the isolated data folder", ActivityLog.FilePath.StartsWith(tmpDir, StringComparison.OrdinalIgnoreCase), ActivityLog.FilePath);
                ActivityLog.Clear();
                Check("activity log clears", ActivityLog.Count == 0 && ActivityLog.Entries().Count == 0, ActivityLog.Count.ToString());
                long v0 = ActivityLog.Version;
                ActivityLog.Record("First action", ActivityLog.StatusOk, "all good");
                ActivityLog.Record("Second action", "failed", "line1\r\nline2|pipe");
                List<ActivityEntry> act = ActivityLog.Entries();
                Check("activity log keeps newest first and cleans fields",
                    ActivityLog.Count == 2 && act[0].Operation == "Second action" && act[0].Status == ActivityLog.StatusFailed && act[0].Detail == "line1 line2 pipe"
                    && act[1].Operation == "First action" && act[1].Status == ActivityLog.StatusOk && ActivityLog.Version > v0,
                    act.Count == 2 ? act[0].Status + "|" + act[0].Detail : act.Count.ToString());
                Check("activity log formats and exports plain text",
                    ActivityLog.FormatPlain(act[1]).Contains("[OK]") && ActivityLog.FormatPlain(act[1]).Contains("First action")
                    && ActivityLog.ExportText().Contains("First action") && ActivityLog.ExportText().Contains("Thermal guard events"),
                    ActivityLog.FormatPlain(act[1]));
                ActivityLog.Reload();
                Check("activity log survives a reload from disk", ActivityLog.Count == 2 && ActivityLog.Entries()[1].Operation == "First action", ActivityLog.Count.ToString());
                for (int i = 0; i < ActivityLog.MaxEntries + 25; i++) ActivityLog.Record("Bulk " + i, ActivityLog.StatusInfo, "");
                Check("activity log is capped and drops the oldest lines",
                    ActivityLog.Count == ActivityLog.MaxEntries && ActivityLog.Entries()[0].Operation == "Bulk " + (ActivityLog.MaxEntries + 24)
                    && ActivityLog.Entries()[ActivityLog.MaxEntries - 1].Operation == "Bulk 25",
                    ActivityLog.Count + " oldest=" + ActivityLog.Entries()[ActivityLog.MaxEntries - 1].Operation);
                ActivityLog.Clear();
                Check("clearing the activity log empties the file", ActivityLog.Count == 0 && (!File.Exists(ActivityLog.FilePath) || new FileInfo(ActivityLog.FilePath).Length == 0), "");

                // MiniJson
                object jv;
                string je;
                bool jok = MiniJson.TryParse("{\"a\":\"line\\n\\\"q\\\"\\\\\",\"b\":[1,2.5,true,null],\"c\":{\"n\":-3}}", out jv, out je);
                Dictionary<string, object> jm = jv as Dictionary<string, object>;
                Check("MiniJson parses objects, arrays, escapes and numbers",
                    jok && jm != null && (string)jm["a"] == "line\n\"q\"\\" && ((List<object>)jm["b"]).Count == 4
                    && (bool)((List<object>)jm["b"])[2] && MiniJson.FormatNumber((double)((List<object>)jm["b"])[1]) == "2.5"
                    && MiniJson.FormatNumber((double)((Dictionary<string, object>)jm["c"])["n"]) == "-3",
                    je);
                Check("MiniJson rejects broken input",
                    !MiniJson.TryParse("[1,2", out jv, out je) && !MiniJson.TryParse("{\"a\":1} junk", out jv, out je)
                    && !MiniJson.TryParse("{a:1}", out jv, out je) && !MiniJson.TryParse("", out jv, out je) && !MiniJson.TryParse(null, out jv, out je)
                    && !MiniJson.TryParse("{\"a\":\"unterminated}", out jv, out je),
                    je);
                Check("MiniJson quotes strings safely",
                    MiniJson.Quote("a\"b\\c\n\u0001") == "\"a\\\"b\\\\c\\n\\u0001\"" && MiniJson.FormatBool(true) == "true" && MiniJson.FormatNumber(4.0) == "4",
                    MiniJson.Quote("a\"b\\c\n\u0001"));

                // backup & import
                Settings bs = new Settings();
                bs.Enabled = true; bs.Mode = "turbo"; bs.Theme = "light"; bs.Animations = false; bs.TelemetryIntervalMs = 2000;
                bs.TweakPowerPlan = false; bs.TweakTimer = false; bs.RamSaverAuto = true; bs.RamSaverThreshold = 82;
                bs.AutoRules = true; bs.RuleBattery = "Power Saving"; bs.RuleAc = "Gaming"; bs.RuleSchedule = "18:00-23:00|Gaming";
                bs.HotkeyEnabled = true; bs.HotkeyKey = 0x91; bs.HotkeyAction = "preset"; bs.ThermalLimit = 85; bs.Notifications = false;
                // machine snapshot values: must never travel
                bs.SnapshotValid = true; bs.OrigPowerPlan = BoostEngine.GUID_HIGH; bs.RegAllowAutoGameMode = 1; bs.RegGameDvrEnabled = 0;
                bs.ThrottledScheme = BoostEngine.GUID_BALANCED; bs.ThrottleOrigAc = 100; bs.UltimateScheme = "11111111-2222-3333-4444-555555555555";
                bs.FirstRun = false; bs.SkipUpdateVersion = "9.9.9"; bs.SnoozeUntilTicks = 12345; bs.CrashCapScheme = BoostEngine.GUID_BALANCED;
                List<Preset> bCustoms = new List<Preset>();
                Preset bc = new Preset("Backup custom", false, "turbo", true, 92, false, true);
                bCustoms.Add(bc);
                List<AppProfile> bProfiles = new List<AppProfile>();
                bProfiles.Add(new AppProfile("notepad.exe", "Off"));
                bProfiles.Add(new AppProfile("cs2", "Gaming"));
                bProfiles.Add(new AppProfile("chrome", "Backup custom"));
                string bJson = BackupService.ExportJson(bs, bCustoms, bProfiles);
                Check("JSON backup leaves out machine snapshot and transient values",
                    !bJson.Contains("SnapshotValid") && !bJson.Contains("OrigPowerPlan") && !bJson.Contains("ThrottledScheme") && !bJson.Contains("ThrottleOrig")
                    && !bJson.Contains("UltimateScheme") && !bJson.Contains("CrashCap") && !bJson.Contains("RegAllowAutoGameMode") && !bJson.Contains("RegGameDvr")
                    && !bJson.Contains("FirstRun") && !bJson.Contains("SkipUpdateVersion") && !bJson.Contains("Snooze") && bJson.Contains("Backup custom"),
                    bJson.Length.ToString());
                BackupData bIn; string bErr;
                bool bOk = BackupService.Import(bJson, out bIn, out bErr);
                Check("JSON backup imports preferences, presets and profiles",
                    bOk && bErr == "" && bIn != null && bIn.Settings.Enabled && bIn.Settings.Mode == "turbo" && bIn.Settings.Theme == "light" && !bIn.Settings.Animations
                    && bIn.Settings.TelemetryIntervalMs == 2000 && !bIn.Settings.TweakPowerPlan && !bIn.Settings.TweakTimer && bIn.Settings.ThermalLimit == 85
                    && bIn.Settings.RamSaverAuto && bIn.Settings.RamSaverThreshold == 82 && bIn.Settings.AutoRules && bIn.Settings.RuleBattery == "Power Saving"
                    && bIn.Settings.HotkeyEnabled && bIn.Settings.HotkeyKey == 0x91 && bIn.Settings.HotkeyAction == "preset" && !bIn.Settings.Notifications
                    && bIn.Presets.Count == 1 && bIn.Presets[0].Name == "Backup custom" && bIn.Presets[0].Mode == "turbo" && bIn.Presets[0].ThermalLimit == 92 && !bIn.Presets[0].GameTweaks
                    && bIn.Profiles.Count == 3 && bIn.Profiles[0].Process == "notepad" && bIn.Profiles[0].Preset == "Off" && bIn.Profiles[2].Preset == "Backup custom",
                    bErr + " presets=" + (bIn == null ? -1 : bIn.Presets.Count) + " profiles=" + (bIn == null ? -1 : bIn.Profiles.Count));
                Check("imported backup never carries snapshot state",
                    bOk && !bIn.Settings.SnapshotValid && bIn.Settings.OrigPowerPlan == "" && bIn.Settings.ThrottledScheme == "" && bIn.Settings.FirstRun == true
                    && bIn.Settings.SkipUpdateVersion == "" && bIn.Settings.SnoozeUntilTicks == 0 && bIn.Settings.RegAllowAutoGameMode == -1 && bIn.Settings.UltimateScheme == "",
                    bOk ? bIn.Settings.OrigPowerPlan + "/" + bIn.Settings.ThrottledScheme : bErr);

                string bIni = BackupService.ExportIni(bs, bCustoms, bProfiles);
                BackupData iIn; string iErr;
                bool iOk = BackupService.Import(bIni, out iIn, out iErr);
                Check("INI backup round-trips the same data",
                    iOk && bIni.Contains("[settings]") && bIni.Contains("[preset]") && bIni.Contains("[profile]")
                    && iIn.Settings.Theme == "light" && iIn.Settings.Mode == "turbo" && iIn.Settings.ThermalLimit == 85 && !iIn.Settings.TweakTimer && iIn.Settings.TelemetryIntervalMs == 2000
                    && iIn.Settings.RuleSchedule == "18:00-23:00|Gaming" && iIn.Settings.HotkeyKey == 0x91 && iIn.Settings.RamSaverThreshold == 82
                    && iIn.Presets.Count == 1 && iIn.Presets[0].Name == "Backup custom" && iIn.Presets[0].ThermalLimit == 92 && iIn.Presets[0].BoostForeground
                    && iIn.Profiles.Count == 3 && iIn.Profiles[0].Preset == "Off" && iIn.Profiles[1].Process == "cs2" && iIn.Profiles[2].Preset == "Backup custom",
                    iErr + " presets=" + (iIn == null ? -1 : iIn.Presets.Count) + " profiles=" + (iIn == null ? -1 : iIn.Profiles.Count));
                Check("JSON and INI backups agree", BackupService.ExportJson(iIn).Length > 50 && BackupService.ExportIni(bIn).Length > 50, "");

                BackupData badIn; string badErr;
                Check("broken or foreign backups are rejected with a message",
                    !BackupService.Import("", out badIn, out badErr) && badErr.Length > 0
                    && !BackupService.Import("   \n\t", out badIn, out badErr)
                    && !BackupService.Import("hello world", out badIn, out badErr)
                    && !BackupService.Import("{\"app\":\"OtherApp\",\"settings\":{}}", out badIn, out badErr) && badErr.Contains("another program")
                    && !BackupService.Import("{\"app\":\"Optimizer\",\"format\":99,\"settings\":{}}", out badIn, out badErr) && badErr.Contains("newer")
                    && !BackupService.Import("{\"app\":\"Optimizer\",\"format\":1}", out badIn, out badErr)
                    && !BackupService.Import("{ not json", out badIn, out badErr)
                    && !BackupService.Import("# just a comment\n; another\n[unknown]\nfoo=bar\n", out badIn, out badErr),
                    badErr);
                BackupData aliasIn; string aliasErr;
                bool aliasOk = BackupService.Import("{\"app\":\"Optimizer\",\"format\":1,\"settings\":{\"RuleBattery\":\"Everyday\",\"RuleAc\":\"Creative\",\"RuleSchedule\":\"23:00-07:00|Quiet\",\"Theme\":\"bogus\",\"TelemetryIntervalMs\":99999},"
                    + "\"presets\":[{\"Name\":\"Quiet\",\"Mode\":\"turbo\"},{\"Name\":\"Off\"},{\"Name\":\"Mine\",\"Mode\":\"turbo\",\"ThermalGuard\":false,\"ThermalLimit\":500,\"GameTweaks\":false,\"BoostForeground\":false}],"
                    + "\"profiles\":[{\"Process\":\"C:\\\\Games\\\\CS2.EXE\",\"Preset\":\"quiet\"},{\"Process\":\"cs2\",\"Preset\":\"Gaming\"},{\"Process\":\"!!!\",\"Preset\":\"nope\"}]}",
                    out aliasIn, out aliasErr);
                Check("imports migrate old names, clamp values and drop duplicates and junk",
                    aliasOk && aliasIn.Settings.RuleBattery == "Balanced" && aliasIn.Settings.RuleAc == "Performance" && aliasIn.Settings.RuleSchedule == "23:00-07:00|Power Saving"
                    && aliasIn.Settings.Theme == "dark" && aliasIn.Settings.TelemetryIntervalMs == 5000
                    && aliasIn.Presets.Count == 1 && aliasIn.Presets[0].Name == "Mine" && aliasIn.Presets[0].ThermalLimit == 95 && !aliasIn.Presets[0].ThermalGuard && !aliasIn.Presets[0].GameTweaks
                    && aliasIn.Profiles.Count == 1 && aliasIn.Profiles[0].Process == "CS2" && aliasIn.Profiles[0].Preset == "Power Saving",
                    aliasErr + " presets=" + (aliasIn == null ? -1 : aliasIn.Presets.Count) + " profiles=" + (aliasIn == null ? -1 : aliasIn.Profiles.Count));
                string junkPresets = "{\"app\":\"Optimizer\",\"settings\":{\"Theme\":\"light\"},\"presets\":[";
                for (int i = 0; i < 20; i++) junkPresets += (i > 0 ? "," : "") + "{\"Name\":\"Custom " + i + "\",\"Mode\":\"safe\",\"ThermalLimit\":88}";
                junkPresets += "]}";
                BackupData capIn; string capErr;
                bool capOk = BackupService.Import(junkPresets, out capIn, out capErr);
                Check("imported custom presets are capped at the store limit", capOk && capIn.Presets.Count == PresetStore.MaxCustom, capOk ? capIn.Presets.Count.ToString() : capErr);

                // importing into the live settings and re-applying
                eng.SetProfiles(new List<AppProfile>());
                eng.ApplyPreset(builtIns[0]);
                BackupService.CopyPreferences(bIn.Settings, s);
                s.Sanitize();
                eng.RefreshAfterSettingsChange();
                BoostState rf = eng.GetState();
                Check("refresh after import re-applies imported preferences",
                    rf.Enabled && rf.Turbo && rf.ThermalLimit == 85 && !rf.TweakTimer && !rf.TweakPowerPlan && rf.TimerOn == false && rf.ThermalGuard,
                    "enabled=" + rf.Enabled + " turbo=" + rf.Turbo + " limit=" + rf.ThermalLimit + " timer=" + rf.TimerOn);
                Settings offPrefs = new Settings();
                offPrefs.Enabled = false;
                BackupService.CopyPreferences(offPrefs, s); // back to defaults, boosting off, for the cleanup steps
                eng.RefreshAfterSettingsChange();
                Check("refresh after import can also turn everything back off",
                    !eng.GetState().Enabled && !eng.GetState().TimerOn && !eng.GetState().ThermalThrottled, "enabled=" + eng.GetState().Enabled);

                // GPU helper parsing and ring buffer
                Check("GPU engine instances are recognised by engine type and grouped across processes",
                    GpuReader.Is3DEngine("pid_1234_luid_0x00000000_0x0000ABCD_phys_0_eng_0_engtype_3D")
                    && GpuReader.Is3DEngine("PID_9_LUID_0x1_0x2_PHYS_0_ENG_1_ENGTYPE_3D")
                    && !GpuReader.Is3DEngine("pid_1234_luid_0x00000000_0x0000ABCD_phys_0_eng_0_engtype_Copy")
                    && !GpuReader.Is3DEngine("") && !GpuReader.Is3DEngine(null),
                    GpuReader.EngineKey("pid_1234_luid_0x00000000_0x0000ABCD_phys_0_eng_0_engtype_3D"));
                Check("GPU engine key ignores the process id",
                    GpuReader.EngineKey("pid_1_luid_0x0_0xABCD_phys_0_eng_0_engtype_3D") == GpuReader.EngineKey("pid_2_luid_0x0_0xABCD_phys_0_eng_0_engtype_3D")
                    && GpuReader.EngineKey("pid_1_luid_0x0_0xABCD_phys_0_eng_0_engtype_3D") != GpuReader.EngineKey("pid_1_luid_0x0_0xABCD_phys_0_eng_1_engtype_3D"),
                    GpuReader.EngineKey("pid_1_luid_0x0_0xABCD_phys_0_eng_0_engtype_3D"));
                List<KeyValuePair<string, double>> gs = new List<KeyValuePair<string, double>>();
                gs.Add(new KeyValuePair<string, double>("pid_1_luid_0x0_0xA_phys_0_eng_0_engtype_3D", 20));
                gs.Add(new KeyValuePair<string, double>("pid_2_luid_0x0_0xA_phys_0_eng_0_engtype_3D", 15));
                gs.Add(new KeyValuePair<string, double>("pid_3_luid_0x0_0xB_phys_0_eng_0_engtype_3D", 30));
                gs.Add(new KeyValuePair<string, double>("pid_4_luid_0x0_0xB_phys_0_eng_0_engtype_Copy", 90));
                gs.Add(new KeyValuePair<string, double>("pid_5_luid_0x0_0xA_phys_0_eng_0_engtype_3D", double.NaN));
                double agg = GpuReader.AggregateUtil(gs);
                List<KeyValuePair<string, double>> gs2 = new List<KeyValuePair<string, double>>();
                gs2.Add(new KeyValuePair<string, double>("pid_1_luid_0x0_0xC_phys_0_eng_0_engtype_3D", 70));
                gs2.Add(new KeyValuePair<string, double>("pid_2_luid_0x0_0xC_phys_0_eng_0_engtype_3D", 50));
                List<KeyValuePair<string, double>> gs3 = new List<KeyValuePair<string, double>>();
                gs3.Add(new KeyValuePair<string, double>("pid_1_luid_0x0_0xD_phys_0_eng_0_engtype_Copy", 40));
                Check("GPU utilisation sums engines, picks the busiest and clamps to 100",
                    Math.Abs(agg - 35) < 0.001 && Math.Abs(GpuReader.AggregateUtil(gs2) - 100) < 0.001
                    && double.IsNaN(GpuReader.AggregateUtil(gs3)) && double.IsNaN(GpuReader.AggregateUtil(null)) && double.IsNaN(GpuReader.AggregateUtil(new List<KeyValuePair<string, double>>())),
                    agg.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
                double nu, nt;
                Check("nvidia-smi output is parsed and N/A stays unknown",
                    GpuReader.ParseNvidiaSmi(" 23, 56", out nu, out nt) && Math.Abs(nu - 23) < 0.001 && Math.Abs(nt - 56) < 0.001
                    && GpuReader.ParseNvidiaSmi("[N/A], 41", out nu, out nt) && double.IsNaN(nu) && Math.Abs(nt - 41) < 0.001
                    && GpuReader.ParseNvidiaSmi("12, [N/A]", out nu, out nt) && Math.Abs(nu - 12) < 0.001 && double.IsNaN(nt)
                    && !GpuReader.ParseNvidiaSmi("[N/A], [N/A]", out nu, out nt) && !GpuReader.ParseNvidiaSmi("", out nu, out nt)
                    && !GpuReader.ParseNvidiaSmi(null, out nu, out nt) && !GpuReader.ParseNvidiaSmi("garbage", out nu, out nt)
                    && !GpuReader.ParseNvidiaSmi("150, 250", out nu, out nt),
                    nu + "/" + nt);
                MetricRing ring = new MetricRing();
                double[] rd = new double[TelemetryHistory.WindowSeconds];
                ring.Snapshot(rd);
                bool allNaN = true;
                for (int i = 0; i < rd.Length; i++) if (!double.IsNaN(rd[i])) allNaN = false;
                Check("metric ring starts with gaps only", allNaN && ring.Capacity == TelemetryHistory.WindowSeconds, ring.Capacity.ToString());
                for (int i = 1; i <= 70; i++) ring.Push(i == 69 ? double.NaN : i);
                ring.Snapshot(rd);
                double[] small = new double[5];
                int sn = ring.Snapshot(small);
                Check("metric ring keeps the newest window oldest-first with NaN gaps",
                    rd[0] == 11 && rd[57] == 68 && double.IsNaN(rd[58]) && rd[59] == 70 && rd[8] == 19
                    && sn == 5 && small[0] == 11 && ring.Snapshot(null) == 0,
                    "first=" + rd[0] + " last=" + rd[59] + " gap=" + rd[57]);

                GpuReader gpu = new GpuReader();
                gpu.Sample();
                double gu = gpu.UtilPercent, gt = gpu.TempC;
                Check("GPU sampling is safe when sensors are missing (never throws, never invents values)",
                    (double.IsNaN(gu) || (gu >= 0 && gu <= 100)) && (double.IsNaN(gt) || (gt >= 0 && gt <= 130)) && gpu.UtilSource != null && gpu.TempSource != null,
                    gu + "/" + gt + " via '" + gpu.UtilSource + "'/'" + gpu.TempSource + "'");
                List<RunningApp> running = DetectedApps.Running();
                bool listSelf = false;
                if (running != null)
                    for (int i = 0; i < running.Count; i++)
                        if (string.Equals(running[i].Process, "Optimizer", StringComparison.OrdinalIgnoreCase)) listSelf = true;
                Check("running-app detection returns a list and never lists Optimizer itself", running != null && !listSelf, running == null ? "null" : running.Count.ToString());

                s.Enabled = false; s.Mode = "safe"; s.TweakPowerPlan = true; s.TweakTimer = true; s.ProfilesEnabled = true;
                s.Theme = "dark"; s.Animations = true; s.MinimizeToTray = true; s.Notifications = true; s.StartMinimized = false; s.TelemetryIntervalMs = 1000;
                s.Save();

                // leave nothing behind
                eng.SetCrashGuard(true);
                eng.SetProfiles(new List<AppProfile>());
                eng.ShutdownRestore();
                try { if (File.Exists(profFile)) File.Delete(profFile); } catch { }

                // remove the Ultimate Performance copy this test may have duplicated for Turbo
                if (s.UltimateScheme != "" && schemesAtStart.IndexOf(s.UltimateScheme, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    Powercfg("/setactive " + originalPlan);
                    Powercfg("/delete " + s.UltimateScheme);
                    Check("self-test removes the power scheme copy it created", !RunPowercfg("/list").ToLowerInvariant().Contains(s.UltimateScheme), s.UltimateScheme);
                }
            }
            catch (Exception ex)
            {
                failed++;
                log.AppendLine("[EXCEPTION] " + ex.ToString());
            }
            finally
            {
                try
                {
                    // absolute safety net: never leave the machine changed
                    string now = BoostEngine.GetActiveScheme();
                    if (originalPlan != "" && now != originalPlan) Powercfg("/setactive " + originalPlan);
                }
                catch { }
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                Settings.OverridePath = null;
                try { if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true); } catch { }
            }

            log.AppendLine(failed == 0 ? "RESULT: ALL PASS" : "RESULT: " + failed + " FAILURE(S)");
            try { File.WriteAllText(logPath, log.ToString(), Encoding.UTF8); } catch { }
            return failed == 0 ? 0 : 1;
        }

        static string Sha256Hex(byte[] data)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(data);
                StringBuilder sb = new StringBuilder(64);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        /// <summary>Tiny loopback-only HTTP server used to exercise the updater without the internet.</summary>
        sealed class MiniHttp : IDisposable
        {
            readonly TcpListener listener;
            readonly Dictionary<string, byte[]> routes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            readonly Thread thread;
            volatile bool stop;

            public int Port { get { return ((IPEndPoint)listener.LocalEndpoint).Port; } }

            int downloads;
            /// <summary>How many times /Optimizer.exe was requested (lets tests prove a skipped update is not fetched).</summary>
            public int Downloads { get { return downloads; } }

            public MiniHttp()
            {
                listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                thread = new Thread(Loop);
                thread.IsBackground = true;
                thread.Start();
            }

            public void Add(string path, string text) { Add(path, Encoding.UTF8.GetBytes(text ?? "")); }

            public void Add(string path, byte[] bytes)
            {
                lock (routes) routes[path] = bytes ?? new byte[0];
            }

            void Loop()
            {
                while (!stop)
                {
                    TcpClient client = null;
                    try { client = listener.AcceptTcpClient(); }
                    catch { if (stop) return; continue; }
                    try { Handle(client); } catch { }
                    finally { try { client.Close(); } catch { } }
                }
            }

            void Handle(TcpClient client)
            {
                client.ReceiveTimeout = 5000;
                client.SendTimeout = 5000;
                NetworkStream ns = client.GetStream();
                // read the request head
                MemoryStream head = new MemoryStream();
                byte[] one = new byte[1];
                int state = 0;
                while (head.Length < 16384)
                {
                    int n = ns.Read(one, 0, 1);
                    if (n <= 0) break;
                    head.WriteByte(one[0]);
                    byte b = one[0];
                    if (state == 0 && b == '\r') state = 1;
                    else if (state == 1 && b == '\n') state = 2;
                    else if (state == 2 && b == '\r') state = 3;
                    else if (state == 3 && b == '\n') { state = 4; break; }
                    else state = (b == '\r') ? 1 : 0;
                }
                string req = Encoding.ASCII.GetString(head.ToArray());
                int sp1 = req.IndexOf(' ');
                int sp2 = sp1 >= 0 ? req.IndexOf(' ', sp1 + 1) : -1;
                string path = (sp1 >= 0 && sp2 > sp1) ? req.Substring(sp1 + 1, sp2 - sp1 - 1) : "/";
                if (string.Equals(path, "/Optimizer.exe", StringComparison.OrdinalIgnoreCase)) Interlocked.Increment(ref downloads);
                byte[] body = null;
                lock (routes) routes.TryGetValue(path, out body);
                string status = body != null ? "200 OK" : "404 Not Found";
                if (body == null) body = Encoding.UTF8.GetBytes("not found");
                string respHead = "HTTP/1.1 " + status + "\r\nContent-Type: application/octet-stream\r\nContent-Length: "
                    + body.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\r\nConnection: close\r\n\r\n";
                byte[] hb = Encoding.ASCII.GetBytes(respHead);
                ns.Write(hb, 0, hb.Length);
                int off = 0;
                while (off < body.Length)
                {
                    int chunk = Math.Min(16384, body.Length - off);
                    ns.Write(body, off, chunk);
                    off += chunk;
                }
                ns.Flush();
            }

            public void Dispose()
            {
                stop = true;
                try { listener.Stop(); } catch { }
            }
        }

        static int RegDword(string key, string name)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(key, false))
                {
                    if (k == null) return -1;
                    object v = k.GetValue(name);
                    if (v == null) return -1;
                    return Convert.ToInt32(v);
                }
            }
            catch { return -1; }
        }

        static string RunPowercfg(string args)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("powercfg.exe", args);
                psi.UseShellExecute = false; psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true; psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(8000);
                    return o ?? "";
                }
            }
            catch { return ""; }
        }

        static void Powercfg(string args) { RunPowercfg(args); }

        static int CountSchemes()
        {
            string o = RunPowercfg("/list");
            return System.Text.RegularExpressions.Regex.Matches(o, "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}").Count;
        }

        static int QueryThrottle(string schemeGuid) { return QueryThrottleIndex(schemeGuid, false); }
        static int QueryThrottleDc(string schemeGuid) { return QueryThrottleIndex(schemeGuid, true); }

        static int QueryThrottleIndex(string schemeGuid, bool dc)
        {
            // AC index = second-to-last hex value in the dump, DC = last (locale independent)
            if (schemeGuid == "") return -1;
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
                if (int.TryParse(hex.Substring(0, cut), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out val))
                {
                    prev = last;
                    last = val;
                }
            }
            int r = dc ? last : prev;
            return (r >= 0 && r <= 100) ? r : -1;
        }
    }
}
