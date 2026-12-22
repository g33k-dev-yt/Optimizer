using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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
