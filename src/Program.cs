using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace Optimizer
{
    /// <summary>
    /// Entry point: single instance, tray icon, autostart, elevation relaunch and shutdown restore.
    /// </summary>
    public static class Program
    {
        public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public const string RunValueName = "Optimizer";
        const string MutexName = "Local\\OptimizerBoostSingleton";
        const string ShowEventName = "Local\\OptimizerBoostShow";

        static Mutex mutex;
        static EventWaitHandle showEvent;
        static WinForms.NotifyIcon tray;
        static WinForms.ToolStripMenuItem miBoost, miSafe, miTurbo;
        static MainWindow window;
        static BoostEngine engine;
        static Settings settings;
        static System.Windows.Application app;
        static volatile bool exiting;
        static Thread signalThread;

        public static ImageSource WindowIcon;
        public static ImageSource WindowIconBitmap;

        [STAThread]
        public static int Main(string[] args)
        {
            bool minimized = false;
            string selftestLog = null;
            bool elevatedLaunch = false;

            // update helper mode: "Optimizer.exe --apply-update <pid> "<target exe>" [--relaunch]"
            int applyPid = -1;
            string applyTarget = null;
            bool applyRelaunch = false;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--minimized" || a == "--autostart") minimized = true;
                else if (a == "--elevated") { minimized = true; elevatedLaunch = true; }
                else if (a == "--selftest" && i + 1 < args.Length) selftestLog = args[i + 1];
                else if (a == "--apply-update" && i + 2 < args.Length)
                {
                    int.TryParse(args[i + 1], out applyPid);
                    applyTarget = args[i + 2];
                    i += 2;
                }
                else if (a == "--relaunch") applyRelaunch = true;
            }

            if (selftestLog != null) return SelfTest.Run(selftestLog);
            if (applyPid > 0 && !string.IsNullOrEmpty(applyTarget)) return ApplyUpdateHelper(applyPid, applyTarget, applyRelaunch);

            settings = Settings.Load();
            engine = new BoostEngine(settings);

            bool created;
            mutex = new Mutex(true, MutexName, out created);
            if (!created)
            {
                // already running: ask the first instance to show its window, then leave
                try
                {
                    using (EventWaitHandle ev = EventWaitHandle.OpenExisting(ShowEventName)) ev.Set();
                }
                catch { }
                try { mutex.Dispose(); } catch { }
                return 0;
            }
            showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);

            try { LoadIcons(); } catch { }

            // undo leftovers from a previous session that was killed before it could clean up
            try { engine.RecoverFromPreviousRun(); } catch { }

            // keep the autostart entry in sync with the saved preference
            ApplyAutostartSetting(settings.Autostart);

            if (settings.FirstRun) minimized = false;
            if (elevatedLaunch) minimized = true;

            app = new System.Windows.Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            app.Exit += delegate
            {
                exiting = true;
                try { UpdateService.StopAuto(); } catch { }
                try
                {
                    if (window != null) window.PrepareExit();
                    if (engine != null) engine.ShutdownRestore();
                }
                catch { }
            };

            // one-time heads-up when the pre-rename Buster is still running next to Optimizer
            try
            {
                if (Process.GetProcessesByName("Buster").Length > 0)
                    engine.SetNotice("The old Buster is still running \u2014 exit it from its tray icon so the two don't fight over Windows settings");
            }
            catch { }

            window = new MainWindow(engine, settings);
            tray = CreateTray();
            if (!minimized) window.ShowFromTray();
            UpdateTray();
            StartSignalThread();

            // automatic updates: check shortly after launch, then every few hours
            UpdateService.Changed += OnUpdateChanged;
            try { UpdateService.StartAuto(settings); } catch { }

            // first run: one tray greeting once the window is up
            if (settings.FirstRun || (elevatedLaunch && !settings.FirstRun))
            {
                DispatcherTimer once = new DispatcherTimer();
                once.Interval = TimeSpan.FromMilliseconds(1400);
                once.Tick += delegate
                {
                    once.Stop();
                    if (settings.FirstRun)
                    {
                        ShowTrayTip("Optimizer is boosting in the background",
                            "Double-click the tray icon to open it. It starts with Windows and closes to the tray.");
                        settings.FirstRun = false;
                        settings.Save();
                    }
                };
                once.Start();
            }

            app.Run();

            // final cleanup (normally already done by app.Exit)
            exiting = true;
            try { if (tray != null) { tray.Visible = false; tray.Dispose(); } } catch { }
            try { if (showEvent != null) showEvent.Dispose(); } catch { }
            try { if (mutex != null) { try { mutex.ReleaseMutex(); } catch { } mutex.Dispose(); } } catch { }
            return 0;
        }

        // ---------------------------------------------------------------- assets

        static void LoadIcons()
        {
            string exe = Process.GetCurrentProcess().MainModule.FileName;
            using (Icon ico = Icon.ExtractAssociatedIcon(exe))
            {
                if (ico == null) return;
                ImageSource src = Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                WindowIcon = src;
                try
                {
                    using (Bitmap bmp = ico.ToBitmap())
                    {
                        IntPtr h = bmp.GetHicon();
                        try
                        {
                            ImageSource src2 = Imaging.CreateBitmapSourceFromHIcon(h, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                            src2.Freeze();
                            WindowIconBitmap = src2;
                        }
                        finally { Native.DestroyIcon(h); }
                    }
                }
                catch { WindowIconBitmap = WindowIcon; }
            }
        }

        // ---------------------------------------------------------------- autostart

        public static void ApplyAutostartSetting(bool on)
        {
            try
            {
                string exe = Process.GetCurrentProcess().MainModule.FileName;
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    if (k == null) return;
                    if (on) k.SetValue(RunValueName, "\"" + exe + "\" --autostart");
                    else k.DeleteValue(RunValueName, false);
                }
            }
            catch { }
        }

        // ---------------------------------------------------------------- tray

        static WinForms.NotifyIcon CreateTray()
        {
            WinForms.NotifyIcon n = new WinForms.NotifyIcon();
            try { n.Icon = Icon.ExtractAssociatedIcon(Process.GetCurrentProcess().MainModule.FileName); }
            catch { n.Icon = SystemIcons.Application; }
            n.Text = "Optimizer";
            n.Visible = true;

            WinForms.ContextMenuStrip menu = new WinForms.ContextMenuStrip();
            WinForms.ToolStripMenuItem open = new WinForms.ToolStripMenuItem("Open Optimizer");
            open.Font = new Font(open.Font, System.Drawing.FontStyle.Bold);
            open.Click += delegate { OnUi(delegate { window.ShowFromTray(); }); };
            menu.Items.Add(open);
            menu.Items.Add(new WinForms.ToolStripSeparator());

            miBoost = new WinForms.ToolStripMenuItem("Boost active");
            miBoost.Click += delegate { OnUi(delegate { window.ToggleMasterFromTray(); }); };
            menu.Items.Add(miBoost);

            miSafe = new WinForms.ToolStripMenuItem("Safe mode");
            miSafe.Click += delegate { OnUi(delegate { window.SetModeFromTray(false); }); };
            menu.Items.Add(miSafe);

            miTurbo = new WinForms.ToolStripMenuItem("Turbo mode");
            miTurbo.Click += delegate { OnUi(delegate { window.SetModeFromTray(true); }); };
            menu.Items.Add(miTurbo);

            menu.Items.Add(new WinForms.ToolStripSeparator());
            WinForms.ToolStripMenuItem restore = new WinForms.ToolStripMenuItem("Restore Windows defaults");
            restore.Click += delegate { OnUi(delegate { window.RestoreDefaultsFromTray(); }); };
            menu.Items.Add(restore);

            menu.Items.Add(new WinForms.ToolStripSeparator());
            WinForms.ToolStripMenuItem exit = new WinForms.ToolStripMenuItem("Exit Optimizer");
            exit.Click += delegate { OnUi(delegate { ExitApp(); }); };
            menu.Items.Add(exit);

            menu.Opening += delegate
            {
                try
                {
                    BoostState st = engine.GetState();
                    miBoost.Checked = st.Enabled;
                    miSafe.Checked = st.Enabled && !st.Turbo;
                    miTurbo.Checked = st.Enabled && st.Turbo;
                }
                catch { }
            };

            n.ContextMenuStrip = menu;
            n.DoubleClick += delegate { OnUi(delegate { window.ShowFromTray(); }); };
            return n;
        }

        public static void UpdateTray()
        {
            try
            {
                if (tray == null || engine == null) return;
                BoostState st = engine.GetState();
                string mode = !st.Enabled ? "Paused" : (st.ThermalThrottled ? (st.Turbo ? "Turbo" : "Safe") + " \u00B7 Cooling" : (st.Turbo ? "Turbo" : "Safe"));
                string tip = "Optimizer \u2014 " + mode;
                tray.Text = tip.Length > 62 ? tip.Substring(0, 62) : tip;
            }
            catch { }
        }

        public static void ShowTrayTip(string title, string text)
        {
            try
            {
                if (tray != null) tray.ShowBalloonTip(4000, title, text, WinForms.ToolTipIcon.None);
            }
            catch { }
        }

        static void OnUi(Action a)
        {
            try
            {
                if (window != null && window.Dispatcher != null) window.Dispatcher.BeginInvoke(a);
            }
            catch { }
        }

        /// <summary>Graceful exit: allow the window to close, then shut the application down
        /// (the Exit handler restores every Windows setting). A downloaded update is installed
        /// silently on the way out; the new version runs the next time Optimizer starts.</summary>
        public static void ExitApp()
        {
            if (exiting) return;
            exiting = true;
            try { UpdateService.StopAuto(); } catch { }
            try
            {
                if (UpdateService.Snapshot().Phase == UpdatePhase.Ready) UpdateService.LaunchApplyHelper(false);
            }
            catch { }
            try { if (window != null) window.PrepareExit(); } catch { }
            try { if (app != null) app.Shutdown(); } catch { }
        }

        /// <summary>Restart now to install a downloaded update: the staged new Optimizer waits for this
        /// process to exit, swaps the exe in place and launches the new version.</summary>
        public static bool RestartForUpdate()
        {
            if (exiting) return false;
            exiting = true;
            try { UpdateService.StopAuto(); } catch { }
            bool launched = false;
            try { launched = UpdateService.LaunchApplyHelper(true); } catch { launched = false; }
            if (!launched)
            {
                exiting = false;
                return false;
            }
            try { if (window != null) window.PrepareExit(); } catch { }
            try { if (app != null) app.Shutdown(); } catch { }
            return true;
        }

        // ---------------------------------------------------------------- auto-update

        static string updateNotifiedVersion = "";

        static void OnUpdateChanged()
        {
            try
            {
                UpdateStatus st = UpdateService.Snapshot();
                if (st.Phase == UpdatePhase.Ready && st.LatestVersion != updateNotifiedVersion)
                {
                    updateNotifiedVersion = st.LatestVersion;
                    string ver = st.LatestVersion;
                    OnUi(delegate
                    {
                        ShowTrayTip("Optimizer update v" + ver + " ready",
                            "Open Optimizer and click Restart & update, or it installs the next time you exit.");
                    });
                }
            }
            catch { }
        }

        /// <summary>
        /// Helper mode launched from the staged new build: waits for the old Optimizer to exit,
        /// copies itself over the target exe and optionally starts it.
        /// </summary>
        public static int ApplyUpdateHelper(int oldPid, string target, bool relaunch)
        {
            try
            {
                Diag.Log("apply-update helper: waiting for pid " + oldPid);
                DateTime deadline = DateTime.UtcNow.AddSeconds(120);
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
                    Thread.Sleep(200);
                }

                string self = Process.GetCurrentProcess().MainModule.FileName;
                if (string.Equals(Path.GetFullPath(self), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                {
                    if (relaunch) StartDetached(target, "");
                    return 0;
                }

                // give the old process a moment to fully release its image, then swap with retries
                Thread.Sleep(300);
                string tmp = target + ".update";
                bool ok = false;
                for (int attempt = 0; attempt < 60 && !ok; attempt++)
                {
                    try
                    {
                        File.Copy(self, tmp, true);
                        if (File.Exists(target)) File.Delete(target);
                        File.Move(tmp, target);
                        ok = true;
                    }
                    catch
                    {
                        try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                        Thread.Sleep(300);
                    }
                }
                if (!ok)
                {
                    Diag.Log("apply-update helper: could not replace " + target);
                    return 1;
                }
                try { File.Delete(UpdateService.PendingPath); } catch { }
                Diag.Log("apply-update helper: replaced " + target + " relaunch=" + relaunch);
                if (relaunch) StartDetached(target, "");
                return 0;
            }
            catch (Exception ex)
            {
                Diag.Log("apply-update helper failed: " + ex.Message);
                return 1;
            }
        }

        static void StartDetached(string exe, string arguments)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe, arguments ?? "");
                psi.UseShellExecute = false;
                psi.WorkingDirectory = Path.GetDirectoryName(exe);
                Process.Start(psi);
            }
            catch (Exception ex) { Diag.Log("relaunch failed: " + ex.Message); }
        }

        // ---------------------------------------------------------------- single instance / elevation

        static void StartSignalThread()
        {
            signalThread = new Thread(delegate()
            {
                EventWaitHandle ev = showEvent;
                while (!exiting && ev != null)
                {
                    try
                    {
                        if (ev.WaitOne(400) && !exiting)
                        {
                            window.Dispatcher.BeginInvoke(new Action(delegate { window.ShowFromTray(); }));
                        }
                    }
                    catch { Thread.Sleep(200); }
                }
            });
            signalThread.IsBackground = true;
            signalThread.Start();
        }

        static void ReleaseInstance()
        {
            try { if (showEvent != null) { showEvent.Set(); showEvent.Dispose(); } } catch { }
            showEvent = null;
            try { if (mutex != null) { try { mutex.ReleaseMutex(); } catch { } mutex.Dispose(); } } catch { }
            mutex = null;
        }

        /// <summary>Relaunch with administrator rights (real CPU temperature sensor, Ultimate plan).</summary>
        public static void RestartElevated()
        {
            if (exiting) return;
            exiting = true;
            try { window.PrepareExit(); engine.ShutdownRestore(); } catch { }
            ReleaseInstance();
            try { if (tray != null) { tray.Visible = false; tray.Dispose(); } } catch { }
            tray = null;

            bool started = false;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--elevated");
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                Process.Start(psi);
                started = true;
            }
            catch { started = false; }

            if (started)
            {
                app.Shutdown();
                return;
            }

            // UAC was cancelled or failed: carry on in standard mode
            exiting = false;
            bool created;
            mutex = new Mutex(true, MutexName, out created);
            showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            tray = CreateTray();
            UpdateTray();
            StartSignalThread();
            if (settings.Enabled)
            {
                Task.Run(delegate { try { engine.SetEnabled(true); } catch { } });
            }
            OnUi(delegate { window.ShowFromTray(); });
        }
    }
}
