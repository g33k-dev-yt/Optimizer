using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Optimizer
{
    public enum UpdatePhase { Idle, Checking, UpToDate, Downloading, Ready, Failed }

    public sealed class UpdateStatus
    {
        public UpdatePhase Phase = UpdatePhase.Idle;
        public string LatestVersion = "";
        public string Message = "";
        public int Progress = 0;
        public bool Manual = false;
        public string Notes = "";        // release notes from the feed, lightly cleaned for display
        public string ReleaseUrl = "";   // GitHub release page (html_url)
        public bool Snoozed = false;     // Ready, but "Remind me later" hides it for now
    }

    /// <summary>
    /// Checks GitHub Releases for a newer Optimizer.exe, downloads it into %APPDATA%\Optimizer\update,
    /// verifies size/hash/version and installs it through a tiny copy-helper mode (--apply-update)
    /// either on request ("Restart &amp; update") or silently when the app exits.
    /// </summary>
    public static class UpdateService
    {
        public const string FeedUrl = "https://api.github.com/repos/g33k-dev-yt/Optimizer/releases/latest";
        public const string FeedUrlEnv = "OPTIMIZER_UPDATE_URL"; // test hook: point the updater at a local feed
        public const string ExeAssetName = "Optimizer.exe";
        public const string ShaAssetName = "Optimizer.exe.sha256";

        static readonly object gate = new object();
        static readonly UpdateStatus status = new UpdateStatus();
        static bool checking;
        static volatile bool cancelRequested;
        static volatile bool stopAuto;
        static Thread autoThread;
        static Settings autoSettings;

        /// <summary>Tunable for tests: delay before the first automatic check and between checks.</summary>
        public static int StartDelayMs = 7000;
        public static int IntervalMs = 6 * 60 * 60 * 1000;

        /// <summary>Raised (possibly from a background thread) whenever the update state changes.</summary>
        public static event Action Changed;

        static UpdateService()
        {
            try
            {
                // GitHub only speaks TLS 1.2+; make sure older .NET defaults still work.
                // GitHub only speaks TLS 1.2+; on older .NET Framework builds the default is still TLS 1.0.
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls;
            }
            catch { }
        }

        // ------------------------------------------------------------------ identity

        public static Version CurrentVersion
        {
            get
            {
                Version v = null;
                try { v = Assembly.GetExecutingAssembly().GetName().Version; } catch { }
                if (v == null) return new Version(0, 0, 0);
                return new Version(v.Major, v.Minor, v.Build < 0 ? 0 : v.Build);
            }
        }

        public static string CurrentVersionText { get { return VersionText(CurrentVersion); } }

        public static string VersionText(Version v)
        {
            if (v == null) return "";
            return v.Major.ToString(CultureInfo.InvariantCulture) + "." + v.Minor.ToString(CultureInfo.InvariantCulture) + "." + (v.Build < 0 ? 0 : v.Build).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Accepts "v1.2.3", "1.2.3", "V1.2.3-beta.1", "1.2.3+build". Returns null when unparseable.</summary>
        public static Version ParseVersion(string tag)
        {
            if (tag == null) return null;
            string s = tag.Trim();
            if (s.Length > 0 && (s[0] == 'v' || s[0] == 'V')) s = s.Substring(1);
            int cut = s.IndexOfAny(new char[] { '-', '+', ' ' });
            if (cut >= 0) s = s.Substring(0, cut);
            string[] parts = s.Split('.');
            if (parts.Length < 2 || parts.Length > 4) return null;
            int[] nums = new int[4];
            for (int i = 0; i < 4; i++)
            {
                if (i < parts.Length)
                {
                    int n;
                    if (parts[i].Length == 0 || parts[i].Length > 9 || !int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out n)) return null;
                    nums[i] = n;
                }
                else nums[i] = 0;
            }
            return new Version(nums[0], nums[1], nums[2]);
        }

        public static bool IsNewer(string remoteTag)
        {
            Version r = ParseVersion(remoteTag);
            return r != null && r > CurrentVersion;
        }

        public static string ActiveFeedUrl
        {
            get
            {
                try
                {
                    string o = Environment.GetEnvironmentVariable(FeedUrlEnv);
                    if (!string.IsNullOrEmpty(o)) return o;
                }
                catch { }
                return FeedUrl;
            }
        }

        public static string UpdateDir { get { return Path.Combine(Settings.DirPath, "update"); } }
        public static string StagedExePath { get { return Path.Combine(UpdateDir, ExeAssetName); } }
        public static string PendingPath { get { return Path.Combine(UpdateDir, "pending.ini"); } }

        // ------------------------------------------------------------------ state

        public static UpdateStatus Snapshot()
        {
            lock (gate)
            {
                UpdateStatus c = new UpdateStatus();
                c.Phase = status.Phase;
                c.LatestVersion = status.LatestVersion;
                c.Message = status.Message;
                c.Progress = status.Progress;
                c.Manual = status.Manual;
                c.Notes = status.Notes;
                c.ReleaseUrl = status.ReleaseUrl;
                c.Snoozed = status.Phase == UpdatePhase.Ready && IsSnoozedNow();
                return c;
            }
        }

        // ------------------------------------------------------------------ skip / snooze ("Remind me later")

        /// <summary>Gives the service the settings object that stores the skipped version and snooze time.</summary>
        public static void UseSettings(Settings settings) { if (settings != null) autoSettings = settings; }

        /// <summary>Version the user asked not to be offered again (empty when none).</summary>
        public static string SkippedVersion
        {
            get { Settings s = autoSettings; return s == null ? "" : (s.SkipUpdateVersion ?? ""); }
        }

        /// <summary>True while a ready update is hidden by "Remind me later".</summary>
        public static bool IsSnoozedNow()
        {
            Settings s = autoSettings;
            return s != null && s.SnoozeUntilTicks > 0 && s.SnoozeUntilTicks > DateTime.UtcNow.Ticks;
        }

        /// <summary>
        /// "Skip this version": forget the downloaded update and stop offering that version to automatic checks.
        /// A later, newer release is offered normally, and a manual check offers the skipped one again.
        /// </summary>
        public static void SkipThisVersion()
        {
            string v;
            lock (gate) { v = status.LatestVersion; }
            if (string.IsNullOrEmpty(v)) return;
            Settings s = autoSettings;
            if (s != null)
            {
                s.SkipUpdateVersion = v;
                s.SnoozeUntilTicks = 0;
                s.Save();
            }
            cancelRequested = true;
            DiscardStaged();
            lock (gate)
            {
                status.Phase = UpdatePhase.Idle;
                status.Message = "";
                status.Progress = 0;
                status.Notes = "";
                status.ReleaseUrl = "";
            }
            Diag.Log("update skipped by user: " + v);
            RaiseChanged();
        }

        /// <summary>"Remind me later": keep the ready update on disk but hide the pill and tray tip for a while.</summary>
        public static void RemindLater(int hours)
        {
            lock (gate) { if (status.Phase != UpdatePhase.Ready) return; }
            Settings s = autoSettings;
            if (s == null) return;
            s.SnoozeUntilTicks = DateTime.UtcNow.AddHours(hours).Ticks;
            s.Save();
            Diag.Log("update snoozed for " + hours.ToString(CultureInfo.InvariantCulture) + "h");
            RaiseChanged();
        }

        /// <summary>Brings a snoozed update back right away (manual check).</summary>
        public static void CancelSnooze()
        {
            Settings s = autoSettings;
            if (s == null || s.SnoozeUntilTicks == 0) return;
            s.SnoozeUntilTicks = 0;
            s.Save();
            RaiseChanged();
        }

        /// <summary>
        /// Called from the UI tick: when a snooze runs out the ready update becomes visible again.
        /// Returns true when the snooze ended.
        /// </summary>
        public static bool CheckSnooze()
        {
            Settings s = autoSettings;
            if (s == null || s.SnoozeUntilTicks == 0) return false;
            if (DateTime.UtcNow.Ticks <= s.SnoozeUntilTicks) return false;
            s.SnoozeUntilTicks = 0;
            s.Save();
            bool ready;
            lock (gate) ready = status.Phase == UpdatePhase.Ready;
            if (ready) RaiseChanged();
            return true;
        }

        /// <summary>Clears a remembered "skip this version" (the user asked to check again).</summary>
        public static void ClearSkipped()
        {
            Settings s = autoSettings;
            if (s == null || string.IsNullOrEmpty(s.SkipUpdateVersion)) return;
            s.SkipUpdateVersion = "";
            s.Save();
        }

        /// <summary>Self-test hook: pretends an update is downloaded and ready, with the given release notes.</summary>
        public static void SetReadyForTest(string version, string rawNotes, string releaseUrl)
        {
            cancelRequested = false;
            lock (gate)
            {
                checking = false;
                status.Phase = UpdatePhase.Ready;
                status.Progress = 100;
                status.LatestVersion = version ?? "";
                status.Message = "Update v" + (version ?? "") + " is ready to install.";
                status.Manual = false;
                status.Notes = FormatNotes(rawNotes);
                status.ReleaseUrl = releaseUrl ?? "";
            }
            RaiseChanged();
        }

        static void Set(UpdatePhase phase, string message, int progress, bool manual)
        {
            lock (gate)
            {
                status.Phase = phase;
                status.Message = message ?? "";
                status.Progress = progress;
                status.Manual = manual;
            }
        }

        static void RaiseChanged()
        {
            Action ev = Changed;
            if (ev == null) return;
            try { ev(); } catch { }
        }

        /// <summary>Hides a transient "up to date" / "check failed" message.</summary>
        public static void DismissMessage()
        {
            bool changed = false;
            lock (gate)
            {
                if (status.Phase == UpdatePhase.UpToDate || status.Phase == UpdatePhase.Failed)
                {
                    status.Phase = UpdatePhase.Idle;
                    status.Message = "";
                    status.Progress = 0;
                    changed = true;
                }
            }
            if (changed) RaiseChanged();
        }

        /// <summary>Aborts an in-flight check/download (e.g. the user switched auto-update off) and hides transient messages.</summary>
        public static void CancelPending()
        {
            cancelRequested = true;
            lock (gate)
            {
                if (status.Phase == UpdatePhase.Checking || status.Phase == UpdatePhase.Downloading
                    || status.Phase == UpdatePhase.UpToDate || status.Phase == UpdatePhase.Failed)
                {
                    status.Phase = UpdatePhase.Idle;
                    status.Message = "";
                    status.Progress = 0;
                }
            }
            RaiseChanged();
        }

        // ------------------------------------------------------------------ public API

        /// <summary>Starts a background check + download. Safe to call repeatedly.</summary>
        public static void CheckAndDownload(bool manual)
        {
            lock (gate)
            {
                if (checking) return;
                if (status.Phase == UpdatePhase.Ready || status.Phase == UpdatePhase.Downloading) return;
                checking = true;
                status.Phase = UpdatePhase.Checking;
                status.Manual = manual;
                status.Message = "Checking for updates\u2026";
                status.Progress = 0;
                status.Notes = "";
                status.ReleaseUrl = "";
            }
            RaiseChanged();
            Thread t = new Thread(delegate() { RunCheck(manual); });
            t.IsBackground = true;
            t.Name = "OptimizerUpdateCheck";
            t.Start();
        }

        /// <summary>Self-test hook: runs a check synchronously and returns the resulting state.</summary>
        public static UpdateStatus CheckBlockingForTest(bool manual)
        {
            lock (gate)
            {
                if (checking) return Snapshot();
                checking = true;
                status.Phase = UpdatePhase.Checking;
                status.Manual = manual;
                status.Message = "";
                status.Progress = 0;
                status.LatestVersion = "";
            }
            RunCheck(manual);
            return Snapshot();
        }

        /// <summary>Starts the automatic check loop (a few seconds after launch, then every 6 hours).</summary>
        public static void StartAuto(Settings settings)
        {
            if (settings != null) autoSettings = settings;
            RestoreStaged();
            if (autoThread != null) return;
            autoThread = new Thread(delegate()
            {
                int waited = 0;
                while (!stopAuto && waited < StartDelayMs) { Thread.Sleep(100); waited += 100; }
                while (!stopAuto)
                {
                    try
                    {
                        if (autoSettings != null && autoSettings.AutoUpdate)
                        {
                            UpdateStatus st = Snapshot();
                            if (st.Phase != UpdatePhase.Ready && st.Phase != UpdatePhase.Downloading) CheckAndDownload(false);
                        }
                    }
                    catch { }
                    int slept = 0;
                    while (!stopAuto && slept < IntervalMs) { Thread.Sleep(250); slept += 250; }
                }
            });
            autoThread.IsBackground = true;
            autoThread.Name = "OptimizerUpdateAuto";
            autoThread.Start();
        }

        public static void StopAuto() { stopAuto = true; }

        /// <summary>If a verified update was downloaded in an earlier session, expose it as Ready.</summary>
        public static void RestoreStaged()
        {
            try
            {
                if (!Directory.Exists(UpdateDir)) return;
                string pendingVersion = ReadPendingVersion();
                Version sv = ParseVersion(pendingVersion);
                bool newer = sv != null && sv > CurrentVersion && File.Exists(StagedExePath);
                Version fv = null;
                if (newer)
                {
                    FileVersionInfo vi = FileVersionInfo.GetVersionInfo(StagedExePath);
                    fv = ParseVersion(vi == null ? null : vi.FileVersion);
                    if (fv == null || fv <= CurrentVersion || !string.Equals(vi.ProductName, "Optimizer", StringComparison.OrdinalIgnoreCase)) newer = false;
                }
                if (!newer)
                {
                    // nothing valid waiting: clean up leftovers from an installed or discarded update
                    DiscardStaged();
                    return;
                }
                lock (gate)
                {
                    status.Phase = UpdatePhase.Ready;
                    status.Progress = 100;
                    status.LatestVersion = VersionText(fv);
                    status.Message = "Update v" + VersionText(fv) + " is ready to install.";
                    status.Manual = false;
                    status.Notes = UnescapePendingNotes(ReadPendingField("Notes"));
                    status.ReleaseUrl = ReadPendingField("Url") ?? "";
                }
                RaiseChanged();
            }
            catch { }
        }

        /// <summary>Forgets the downloaded update and removes the staged files.</summary>
        public static void DiscardStaged()
        {
            try { if (File.Exists(StagedExePath)) File.Delete(StagedExePath); } catch { }
            try { if (File.Exists(PendingPath)) File.Delete(PendingPath); } catch { }
            try { string part = StagedExePath + ".part"; if (File.Exists(part)) File.Delete(part); } catch { }
        }

        /// <summary>
        /// User switched auto-update off: abort an in-flight check/download, drop a downloaded update
        /// and hide the update pill. Manual checks (clicking the version label) still work.
        /// </summary>
        public static void Abandon()
        {
            cancelRequested = true;
            DiscardStaged();
            lock (gate)
            {
                status.Phase = UpdatePhase.Idle;
                status.Message = "";
                status.Progress = 0;
                status.Notes = "";
                status.ReleaseUrl = "";
            }
            RaiseChanged();
        }

        /// <summary>
        /// Starts the staged (new) Optimizer.exe in helper mode: it waits for this process to exit,
        /// swaps the exe in place and, when relaunch is true, starts the new version.
        /// </summary>
        public static bool LaunchApplyHelper(bool relaunch)
        {
            try
            {
                string staged = StagedExePath;
                if (!File.Exists(staged)) return false;
                string target = Process.GetCurrentProcess().MainModule.FileName;
                if (string.Equals(Path.GetFullPath(staged), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)) return false;

                string args = "--apply-update " + Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture)
                    + " \"" + target + "\"" + (relaunch ? " --relaunch" : "");
                ProcessStartInfo psi = new ProcessStartInfo(staged, args);
                // The staged build also requires admin rights. From an elevated Optimizer the helper simply
                // inherits the token (no prompt); from a non-elevated older build let the shell raise the
                // UAC prompt so the elevated helper can still start.
                if (Telemetry.IsAdmin())
                {
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                }
                else
                {
                    psi.UseShellExecute = true;
                }
                psi.WorkingDirectory = Path.GetDirectoryName(staged);
                Process p = Process.Start(psi);
                return p != null;
            }
            catch (Exception ex)
            {
                Diag.Log("update helper launch failed: " + ex.Message);
                return false;
            }
        }

        // ------------------------------------------------------------------ check + download

        static void RunCheck(bool manual)
        {
            cancelRequested = false;
            try
            {
                Diag.Log("update check " + ActiveFeedUrl);
                string tag, exeUrl, shaUrl, feedNotes, releaseUrl;
                string json = HttpGetText(ActiveFeedUrl);
                if (cancelRequested) { CancelFinish(); return; }
                bool feedOk = ParseFeed(json, out tag, out exeUrl, out shaUrl, out feedNotes, out releaseUrl);
                if (!feedOk || exeUrl == null)
                {
                    Fail(manual, "No update feed available yet");
                    return;
                }
                Version remote = ParseVersion(tag);
                if (remote == null)
                {
                    Fail(manual, "Update feed returned an unexpected version");
                    return;
                }
                string remoteText = VersionText(remote);
                string notesText = FormatNotes(feedNotes);
                lock (gate)
                {
                    status.LatestVersion = remoteText;
                    status.Notes = notesText;
                    status.ReleaseUrl = releaseUrl ?? "";
                }

                if (remote <= CurrentVersion)
                {
                    Diag.Log("update up-to-date (latest " + remoteText + ")");
                    Set(UpdatePhase.UpToDate, "You're on the latest version (v" + CurrentVersionText + ").", 100, manual);
                    RaiseChanged();
                    return;
                }

                // "Skip this version": automatic checks stay quiet about it; a manual check offers it again.
                string skipped = SkippedVersion;
                if (skipped.Length > 0 && string.Equals(skipped, remoteText, StringComparison.OrdinalIgnoreCase))
                {
                    if (manual)
                    {
                        ClearSkipped();
                    }
                    else
                    {
                        Diag.Log("update " + remoteText + " skipped by user");
                        lock (gate)
                        {
                            status.Phase = UpdatePhase.Idle;
                            status.Message = "";
                            status.Progress = 0;
                        }
                        RaiseChanged();
                        return;
                    }
                }

                // already staged from an earlier session?
                if (File.Exists(StagedExePath) && File.Exists(PendingPath))
                {
                    Version staged = ParseVersion(ReadPendingVersion());
                    if (staged != null && staged >= remote)
                    {
                        string pendingNotes = UnescapePendingNotes(ReadPendingField("Notes"));
                        lock (gate)
                        {
                            status.Phase = UpdatePhase.Ready;
                            status.Progress = 100;
                            status.LatestVersion = remoteText;
                            status.Message = "Update v" + remoteText + " is ready to install.";
                            status.Manual = false;
                            status.Notes = pendingNotes.Length > 0 ? pendingNotes : notesText;
                            if (!string.IsNullOrEmpty(releaseUrl)) status.ReleaseUrl = releaseUrl;
                        }
                        RaiseChanged();
                        return;
                    }
                }

                Diag.Log("update downloading " + remoteText + " from " + exeUrl);
                Set(UpdatePhase.Downloading, "Downloading update v" + remoteText + "\u2026", 0, manual);
                RaiseChanged();

                Directory.CreateDirectory(UpdateDir);
                string part = StagedExePath + ".part";
                try { if (File.Exists(part)) File.Delete(part); } catch { }

                DownloadFile(exeUrl, part);

                if (!string.IsNullOrEmpty(shaUrl))
                {
                    string shaText = HttpGetText(shaUrl);
                    string expect = FirstHexToken(shaText);
                    string actual = Sha256File(part);
                    if (expect == null || !string.Equals(expect, actual, StringComparison.OrdinalIgnoreCase))
                    {
                        try { File.Delete(part); } catch { }
                        Fail(manual, "Update checksum did not match \u2014 download discarded");
                        return;
                    }
                }

                string problem = ValidateStaged(part, remote);
                if (problem != null)
                {
                    try { File.Delete(part); } catch { }
                    Fail(manual, problem);
                    return;
                }

                if (cancelRequested)
                {
                    try { File.Delete(part); } catch { }
                    CancelFinish();
                    return;
                }
                try { if (File.Exists(StagedExePath)) File.Delete(StagedExePath); } catch { }
                File.Move(part, StagedExePath);
                WritePending(remoteText, notesText, releaseUrl);

                lock (gate)
                {
                    status.Phase = UpdatePhase.Ready;
                    status.Progress = 100;
                    status.LatestVersion = remoteText;
                    status.Message = "Update v" + remoteText + " is ready to install.";
                    status.Manual = false;
                    status.Notes = notesText;
                    status.ReleaseUrl = releaseUrl ?? "";
                    checking = false;
                }
                Diag.Log("update staged " + remoteText);
                RaiseChanged();
            }
            catch (Exception ex)
            {
                if (cancelRequested) { CancelFinish(); return; }
                Diag.Log("update check failed: " + ex.Message);
                Fail(manual, "Update check failed \u2014 try again later");
            }
            finally
            {
                lock (gate) checking = false;
            }
        }

        static void CancelFinish()
        {
            lock (gate)
            {
                if (status.Phase == UpdatePhase.Checking || status.Phase == UpdatePhase.Downloading)
                {
                    status.Phase = UpdatePhase.Idle;
                    status.Message = "";
                    status.Progress = 0;
                }
            }
            RaiseChanged();
        }

        static void Fail(bool manual, string message)
        {
            Diag.Log("update fail (" + (manual ? "manual" : "auto") + "): " + message);
            lock (gate)
            {
                if (status.Phase == UpdatePhase.Ready) return; // never lose a ready update
                status.Phase = manual ? UpdatePhase.Failed : UpdatePhase.Idle;
                status.Message = manual ? message : "";
                status.Progress = 0;
                status.Manual = manual;
            }
            RaiseChanged();
        }

        /// <summary>Extracts the release tag and the Optimizer.exe / Optimizer.exe.sha256 asset URLs from GitHub's JSON.</summary>
        public static bool ParseFeed(string json, out string tag, out string exeUrl, out string shaUrl)
        {
            string notes, releaseUrl;
            return ParseFeed(json, out tag, out exeUrl, out shaUrl, out notes, out releaseUrl);
        }

        /// <summary>Like ParseFeed, and also reads the release notes ("body") and the release page URL.</summary>
        public static bool ParseFeed(string json, out string tag, out string exeUrl, out string shaUrl, out string notes, out string releaseUrl)
        {
            tag = null; exeUrl = null; shaUrl = null; notes = null; releaseUrl = null;
            if (string.IsNullOrEmpty(json)) return false;
            Match tm = Regex.Match(json, "\"tag_name\"\\s*:\\s*\"([^\"]+)\"");
            if (!tm.Success) return false;
            tag = tm.Groups[1].Value.Trim();
            Match bm = Regex.Match(json, "\"body\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.Singleline);
            if (bm.Success) notes = UnescapeJson(bm.Groups[1].Value);
            Match hm = Regex.Match(json, "\"html_url\"\\s*:\\s*\"([^\"]+)\"");
            if (hm.Success) releaseUrl = UnescapeJson(hm.Groups[1].Value);
            // the assets array carries its own download URLs; make sure we do not pick "html_url" from an asset
            MatchCollection urls = Regex.Matches(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]+)\"");
            for (int i = 0; i < urls.Count; i++)
            {
                string u = urls[i].Groups[1].Value;
                int slash = u.LastIndexOf('/');
                string file = slash >= 0 ? u.Substring(slash + 1) : u;
                if (string.Equals(file, ExeAssetName, StringComparison.OrdinalIgnoreCase)) exeUrl = u;
                else if (string.Equals(file, ShaAssetName, StringComparison.OrdinalIgnoreCase)) shaUrl = u;
            }
            return true;
        }

        /// <summary>Turns the JSON string escapes of a release body back into plain text.</summary>
        public static string UnescapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c != '\\' || i + 1 >= s.Length) { sb.Append(c); continue; }
                char e = s[++i];
                switch (e)
                {
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'u':
                        {
                            int code;
                            if (i + 4 < s.Length && int.TryParse(s.Substring(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                            {
                                sb.Append((char)code);
                                i += 4;
                            }
                            else sb.Append('u');
                            break;
                        }
                    default: sb.Append(e); break;
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// Makes GitHub's markdown release notes readable in the What's new panel: headings lose their #,
        /// bullets become dots, links keep their label and formatting marks are dropped. Blank lines are kept.
        /// </summary>
        public static string FormatNotes(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string text = raw.Replace("\r\n", "\n").Replace('\r', '\n');
            string[] lines = text.Split('\n');
            StringBuilder sb = new StringBuilder();
            bool lastBlank = true;
            for (int i = 0; i < lines.Length; i++)
            {
                string t = lines[i].Trim();
                if (t.Length == 0) { lastBlank = true; continue; }
                if (t.StartsWith("<!--", StringComparison.Ordinal)) continue;
                if (Regex.IsMatch(t, "^[-*_]{3,}$")) continue;
                if (t.StartsWith("```", StringComparison.Ordinal)) continue;
                t = Regex.Replace(t, "^#{1,6}\\s*", "");
                t = Regex.Replace(t, "^[-*+]\\s+", "\u2022 ");
                t = Regex.Replace(t, "\\[([^\\]]+)\\]\\([^)]*\\)", "$1");
                t = t.Replace("**", "").Replace("__", "").Replace("`", "");
                if (t.Length == 0) continue;
                if (sb.Length > 0) sb.Append(lastBlank ? "\n\n" : "\n");
                sb.Append(t);
                lastBlank = false;
            }
            string s = sb.ToString();
            const int max = 1400;
            if (s.Length > max) s = s.Substring(0, max).TrimEnd() + "\u2026";
            return s;
        }

        static string HttpGetText(string url)
        {
            HttpWebRequest req = CreateRequest(url, 15000);
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (Stream s = resp.GetResponseStream())
            using (StreamReader r = new StreamReader(s, Encoding.UTF8))
            {
                return r.ReadToEnd();
            }
        }

        static HttpWebRequest CreateRequest(string url, int timeoutMs)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Optimizer-Updater/" + CurrentVersionText;
            req.Accept = "application/vnd.github+json";
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.AllowAutoRedirect = true;
            req.KeepAlive = false;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            return req;
        }

        static void DownloadFile(string url, string path)
        {
            HttpWebRequest req = CreateRequest(url, 30000);
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (Stream input = resp.GetResponseStream())
            using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                long total = resp.ContentLength;
                byte[] buf = new byte[32768];
                long done = 0;
                int lastPct = -1;
                int n;
                while ((n = input.Read(buf, 0, buf.Length)) > 0)
                {
                    if (cancelRequested) throw new OperationCanceledException();
                    fs.Write(buf, 0, n);
                    done += n;
                    if (total > 0)
                    {
                        int pct = (int)(done * 100 / total);
                        if (pct > 100) pct = 100;
                        if (pct != lastPct)
                        {
                            lastPct = pct;
                            lock (gate) { if (status.Phase == UpdatePhase.Downloading) status.Progress = pct; }
                            RaiseChanged();
                        }
                    }
                }
            }
        }

        static string FirstHexToken(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            Match m = Regex.Match(text, "\\b[0-9a-fA-F]{64}\\b");
            return m.Success ? m.Value : null;
        }

        static string Sha256File(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder(64);
                for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        /// <summary>Makes sure the download really is a Optimizer build that is at least as new as the tag claims.</summary>
        public static string ValidateStaged(string path, Version remote)
        {
            try
            {
                FileVersionInfo vi = FileVersionInfo.GetVersionInfo(path);
                if (vi == null) return "Update package is invalid \u2014 discarded";
                if (!string.Equals(vi.ProductName, "Optimizer", StringComparison.OrdinalIgnoreCase))
                    return "Update package is not an Optimizer build \u2014 discarded";
                Version fv = ParseVersion(vi.FileVersion);
                if (fv == null || fv < remote)
                    return "Update package is older than expected \u2014 discarded";
                return null;
            }
            catch
            {
                return "Update package is invalid \u2014 discarded";
            }
        }

        /// <summary>Writes pending.ini: the version waiting to be installed, the version it replaces, notes and release page.</summary>
        public static void WritePending(string version, string notes, string releaseUrl)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("Version=" + version);
                sb.AppendLine("From=" + CurrentVersionText);
                sb.AppendLine("Downloaded=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                sb.AppendLine("Notes=" + (notes ?? "").Replace("\r", "").Replace("\n", "\\n"));
                sb.AppendLine("Url=" + (releaseUrl ?? ""));
                File.WriteAllText(PendingPath, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }

        /// <summary>The version written in pending.ini (the update waiting to be installed), or null.</summary>
        public static string ReadPendingVersion()
        {
            return ReadPendingField("Version");
        }

        /// <summary>Reads one "Key=Value" line from pending.ini (Version, From, Notes, Url), or null.</summary>
        public static string ReadPendingField(string key)
        {
            try
            {
                if (!File.Exists(PendingPath) || string.IsNullOrEmpty(key)) return null;
                string prefix = key + "=";
                string[] lines = File.ReadAllLines(PendingPath, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return line.Substring(prefix.Length).Trim();
                }
            }
            catch { }
            return null;
        }

        /// <summary>Pending notes are stored on one line with \n escapes so pending.ini stays line based.</summary>
        static string UnescapePendingNotes(string field)
        {
            if (string.IsNullOrEmpty(field)) return "";
            return field.Replace("\\n", "\n");
        }
    }
}
