using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace Optimizer
{
    /// <summary>
    /// Keeps the Optimizer exe inside the Apps folder at the root of a disk (e.g. C:\Apps\Optimizer.exe).
    /// At startup, if the running exe lives anywhere else, it is copied to &lt;drive&gt;:\Apps, the copy is
    /// started with --moved-from and the old process exits; the new instance removes the old file once
    /// this one has let go of it. An existing &lt;drive&gt;:\Apps folder on any fixed disk wins; otherwise
    /// the Apps folder is created on the system drive. Nothing happens when the exe is already inside an
    /// Apps folder, and development copies (an Optimizer.exe next to build.ps1) are copied but never removed.
    /// </summary>
    public static class AppLocation
    {
        public const string AppsFolderName = "Apps";
        public const string ExeName = "Optimizer.exe";
        public const string MovedFromArg = "--moved-from";
        public const string MovedPidArg = "--moved-pid";
        public const string NoRelocateEnv = "OPTIMIZER_NO_RELOCATE";
        public const string AppsRootEnv = "OPTIMIZER_APPS_ROOT";

        static readonly char[] BadArgChars = new char[] { ' ', '\t', '"' };

        public static string CurrentExe()
        {
            try { return Process.GetCurrentProcess().MainModule.FileName; }
            catch { return null; }
        }

        /// <summary>True when the exe sits inside a folder called Apps directly under a drive root
        /// (C:\Apps\Optimizer.exe, D:\Apps\Optimizer\Optimizer.exe, ...).</summary>
        public static bool IsInAppsFolder(string exePath)
        {
            if (string.IsNullOrEmpty(exePath)) return false;
            string full;
            try { full = Path.GetFullPath(exePath); }
            catch { return false; }
            string root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root)) return false;
            string rest = full.Substring(root.Length);
            string[] parts = rest.Split(new char[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
            // parts[0] is the folder directly under the drive root; the last part is the file name
            return parts.Length >= 2 && string.Equals(parts[0], AppsFolderName, StringComparison.OrdinalIgnoreCase);
        }

        public static bool NeedsMove(string exePath)
        {
            return !string.IsNullOrEmpty(exePath) && !IsInAppsFolder(exePath);
        }

        public static string TrimDir(string path)
        {
            if (string.IsNullOrEmpty(path)) return "";
            string full;
            try { full = Path.GetFullPath(path); }
            catch { full = path; }
            string root = Path.GetPathRoot(full);
            if (!string.IsNullOrEmpty(root) && string.Equals(full, root, StringComparison.OrdinalIgnoreCase)) return full;
            return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        public static string TargetExePath(string appsRoot)
        {
            string root = TrimDir(appsRoot);
            if (root == "") return "";
            return Path.Combine(root, ExeName);
        }

        static string DriveOf(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            try
            {
                string full = Path.GetFullPath(path);
                return Path.GetPathRoot(full);
            }
            catch { return null; }
        }

        /// <summary>
        /// Picks the Apps folder to use: an existing one on the current drive, then one on the system
        /// drive, then the first existing one on any other disk, otherwise &lt;system drive&gt;\Apps.
        /// </summary>
        public static string PickAppsRoot(string currentExe, string systemRoot, IEnumerable<string> existingAppsRoots)
        {
            List<string> list = new List<string>();
            if (existingAppsRoots != null)
            {
                foreach (string r in existingAppsRoots)
                {
                    if (string.IsNullOrEmpty(r)) continue;
                    string t = TrimDir(r);
                    bool dup = false;
                    for (int i = 0; i < list.Count; i++) if (string.Equals(list[i], t, StringComparison.OrdinalIgnoreCase)) dup = true;
                    if (!dup) list.Add(t);
                }
            }

            string curDrive = DriveOf(currentExe);
            string sysDrive = DriveOf(systemRoot);
            if (curDrive != null)
            {
                foreach (string r in list)
                    if (string.Equals(DriveOf(r), curDrive, StringComparison.OrdinalIgnoreCase)) return r;
            }
            if (sysDrive != null)
            {
                foreach (string r in list)
                    if (string.Equals(DriveOf(r), sysDrive, StringComparison.OrdinalIgnoreCase)) return r;
            }
            if (list.Count > 0) return list[0];

            string sys = string.IsNullOrEmpty(systemRoot) ? "C:\\" : systemRoot;
            return TrimDir(Path.Combine(sys, AppsFolderName));
        }

        /// <summary>Existing &lt;drive&gt;:\Apps folders on ready fixed disks, in drive-letter order.</summary>
        public static string[] FindExistingAppsRoots()
        {
            List<string> roots = new List<string>();
            try
            {
                DriveInfo[] drives = DriveInfo.GetDrives();
                Array.Sort(drives, delegate(DriveInfo a, DriveInfo b)
                {
                    return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                });
                foreach (DriveInfo d in drives)
                {
                    try
                    {
                        if (!d.IsReady || d.DriveType != DriveType.Fixed) continue;
                        string apps = Path.Combine(d.RootDirectory.FullName, AppsFolderName);
                        if (Directory.Exists(apps)) roots.Add(TrimDir(apps));
                    }
                    catch { }
                }
            }
            catch { }
            return roots.ToArray();
        }

        public static string ResolveAppsRoot(string currentExe)
        {
            // internal override used by the self-test/preview tooling to exercise a move safely
            string over = Environment.GetEnvironmentVariable(AppsRootEnv);
            if (!string.IsNullOrEmpty(over)) return TrimDir(over);

            string sys = "";
            try { sys = Path.GetPathRoot(Environment.SystemDirectory); }
            catch { }
            if (string.IsNullOrEmpty(sys)) sys = "C:\\";
            return PickAppsRoot(currentExe, sys, FindExistingAppsRoots());
        }

        static Version ReadExeVersion(string path)
        {
            try
            {
                FileVersionInfo vi = FileVersionInfo.GetVersionInfo(path);
                if (vi == null || string.IsNullOrEmpty(vi.FileVersion)) return null;
                Version v;
                return Version.TryParse(vi.FileVersion, out v) ? v : null;

            }
            catch { return null; }
        }

        /// <summary>Copy when the target is missing or the running exe is newer than the copy in Apps.
        /// A newer copy already in Apps is kept as it is (an old download never replaces it).</summary>
        public static bool ShouldCopyToTarget(string sourceExe, string targetExe)
        {
            if (string.IsNullOrEmpty(targetExe) || !File.Exists(targetExe)) return true;
            try
            {
                Version src = ReadExeVersion(sourceExe);
                Version dst = ReadExeVersion(targetExe);
                if (src == null || dst == null) return true;
                return src > dst;
            }
            catch { return true; }
        }

        static string QuoteArg(string a)
        {
            if (a == null) return "\"\"";
            if (a.Length > 0 && a.IndexOfAny(BadArgChars) < 0) return a;
            return "\"" + a.Replace("\"", "\\\"") + "\"";
        }

        /// <summary>Relaunch argument line: the original flags minus any old relocation pair, plus
        /// --moved-from / --moved-pid so the new instance can remove the copy we leave behind.</summary>
        public static string BuildRelaunchArgs(string[] args, string oldExe, int oldPid)
        {
            List<string> parts = new List<string>();
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    if (a == MovedFromArg) { i++; continue; }
                    if (a == MovedPidArg) { i++; continue; }
                    parts.Add(QuoteArg(a));
                }
            }
            parts.Add(MovedFromArg);
            parts.Add("\"" + (oldExe ?? "").Replace("\"", "\\\"") + "\"");
            parts.Add(MovedPidArg);
            parts.Add(oldPid.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return string.Join(" ", parts.ToArray());
        }

        public static bool IsBuildCheckout(string exePath)
        {
            try
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(exePath));
                return !string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "build.ps1"));
            }
            catch { return false; }
        }

        static bool StartTarget(string target, string[] args)
        {
            try
            {
                string oldExe = CurrentExe();
                int oldPid = Process.GetCurrentProcess().Id;
                string arguments = BuildRelaunchArgs(args, oldExe, oldPid);
                ProcessStartInfo psi = new ProcessStartInfo(target, arguments);
                psi.UseShellExecute = false;
                psi.WorkingDirectory = Path.GetDirectoryName(target);
                Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                Diag.Log("relocate start failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Called at startup before anything else touches the system. When the running exe is not in an
        /// Apps folder, copies it to &lt;drive&gt;:\Apps\Optimizer.exe, starts that copy and returns true
        /// (the caller exits right away so the new copy becomes the only instance). Returns false when
        /// no move is needed or the move could not be made; Optimizer then keeps running from where it is.
        /// </summary>
        public static bool TryRelocate(string[] args, out int exitCode)
        {
            exitCode = 0;
            try
            {
                if (Environment.GetEnvironmentVariable(NoRelocateEnv) == "1") return false;
                string exe = CurrentExe();
                if (string.IsNullOrEmpty(exe) || !NeedsMove(exe)) return false;

                string appsRoot = ResolveAppsRoot(exe);
                string target = TargetExePath(appsRoot);
                if (target == "") return false;
                if (string.Equals(Path.GetFullPath(exe), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase)) return false;

                if (ShouldCopyToTarget(exe, target))
                {
                    bool copied = false;
                    string tmp = target + ".new";
                    try
                    {
                        Directory.CreateDirectory(appsRoot);
                        File.Copy(exe, tmp, true);
                        if (File.Exists(target))
                        {
                            try { File.Delete(target); }
                            catch
                            {
                                // the Apps copy is probably running: leave it alone and just start it
                                try { File.Delete(tmp); } catch { }
                                if (!File.Exists(target)) throw;
                                return StartTarget(target, args);
                            }
                        }
                        File.Move(tmp, target);
                        copied = true;
                    }
                    catch (Exception ex)
                    {
                        Diag.Log("relocate copy failed: " + ex.Message);
                        try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                    }
                    if (!copied && !File.Exists(target)) return false;
                }

                if (!File.Exists(target)) return false;
                Diag.Log("relocating from " + exe + " to " + target);
                return StartTarget(target, args);
            }
            catch (Exception ex)
            {
                Diag.Log("relocate failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Runs in the new instance started from &lt;drive&gt;:\Apps: waits for the old process to exit, then
        /// removes the old exe (the move). Build checkouts and anything inside an Apps folder are kept.
        /// </summary>
        public static void FinishMove(string oldPath, int oldPid)
        {
            try
            {
                if (string.IsNullOrEmpty(oldPath)) return;
                string oldFull = Path.GetFullPath(oldPath);
                string cur = CurrentExe();
                if (!string.IsNullOrEmpty(cur) && string.Equals(oldFull, Path.GetFullPath(cur), StringComparison.OrdinalIgnoreCase)) return;
                if (IsInAppsFolder(oldFull)) return;
                if (IsBuildCheckout(oldFull)) return;

                if (oldPid > 0)
                {
                    DateTime deadline = DateTime.UtcNow.AddSeconds(10);
                    while (DateTime.UtcNow < deadline)
                    {
                        bool alive = false;
                        try
                        {
                            Process p = Process.GetProcessById(oldPid);
                            alive = !p.HasExited;
                        }
                        catch { alive = false; }
                        if (!alive) break;
                        Thread.Sleep(100);
                    }
                }

                for (int attempt = 0; attempt < 40; attempt++)
                {
                    try
                    {
                        if (!File.Exists(oldFull)) return;
                        File.Delete(oldFull);
                        if (!File.Exists(oldFull)) return;
                    }
                    catch { }
                    Thread.Sleep(150);
                }
                if (File.Exists(oldFull)) Diag.Log("could not remove old copy " + oldFull);
            }
            catch { }
        }
    }
}
