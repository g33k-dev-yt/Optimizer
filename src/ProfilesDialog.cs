using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Microsoft.Win32;

namespace Optimizer
{
    /// <summary>
    /// Modal glass dialog for per-app profiles. The app is chosen either from the list of running apps
    /// or with the standard file picker (Browse...) for something that is not running yet. Every add/remove
    /// is saved straight away (profiles.ini), so closing the dialog keeps the changes.
    /// </summary>
    public sealed class ProfilesDialog : Window
    {
        readonly BoostEngine engine;
        readonly List<Preset> presets = new List<Preset>();
        List<AppProfile> rules;

        Border appDisplay;
        TextBlock appNameText, appInfoText;
        GlassButton runningBtn, addBtn;
        Border runningPanel;
        ScrollViewer runningScroll;
        StackPanel runningList;
        TextBlock errorText;
        TextBlock countText, emptyText;
        StackPanel ruleList;
        WrapPanel presetWrap;
        readonly Dictionary<string, PresetChipView> chips = new Dictionary<string, PresetChipView>(StringComparer.OrdinalIgnoreCase);

        string selectedPreset = "";
        string selectedApp = "";        // normalised process name (without .exe)
        string selectedAppInfo = "";    // where the app came from: "Running now" / full exe path

        public ProfilesDialog(BoostEngine engine)
        {
            this.engine = engine;
            rules = engine.GetProfiles();
            presets.AddRange(PresetStore.BuiltIns());
            presets.AddRange(PresetStore.LoadCustom());

            Title = "App profiles";
            Width = 600;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            FontFamily = Palette.Sans;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            try { Icon = Program.WindowIcon; } catch { }

            BuildUi();
            RebuildRules();
            PaintChips();
            PaintAppSelection();

            PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { e.Handled = true; Close(); }
            };
        }

        // ---------------------------------------------------------------- layout

        void BuildUi()
        {
            Grid outer = new Grid();
            outer.Margin = new Thickness(22);
            Content = outer;

            Border shell = new Border();
            shell.CornerRadius = new CornerRadius(8);
            LinearGradientBrush bg = new LinearGradientBrush();
            bg.StartPoint = new Point(0, 0);
            bg.EndPoint = new Point(1, 1);
            bg.GradientStops.Add(new GradientStop(Palette.BgTop, 0));
            bg.GradientStops.Add(new GradientStop(Palette.BgBottom, 1));
            shell.Background = bg;
            shell.BorderBrush = Palette.Hairline(0.30, 0.06);
            shell.BorderThickness = new Thickness(1);
            DropShadowEffect shadow = new DropShadowEffect();
            shadow.BlurRadius = 30; shadow.ShadowDepth = 0; shadow.Opacity = 0.55; shadow.Color = Colors.Black;
            shell.Effect = shadow;
            outer.Children.Add(shell);

            StackPanel sp = new StackPanel();
            sp.Margin = new Thickness(24, 20, 24, 22);
            shell.Child = sp;

            // ---- header (drag handle + close)
            Grid header = new Grid();
            header.Background = Brushes.Transparent;
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Ui.WireDrag(this, header); // the close cross sits in here; WireDrag leaves its clicks alone
            sp.Children.Add(header);

            StackPanel titles = new StackPanel();
            header.Children.Add(titles);
            titles.Children.Add(Ui.Txt("App profiles", 21, Palette.Ink, FontWeights.SemiBold, Palette.Sans));
            TextBlock sub = Ui.Wrap(Ui.Txt("When a profiled app is in front, its preset takes over automatically. Switch away and the setup you had before comes back.", 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans));
            sub.Margin = new Thickness(0, 4, 12, 0);
            titles.Children.Add(sub);

            Border close = new Border();
            close.Width = 30; close.Height = 30;
            close.CornerRadius = new CornerRadius(8);
            close.Background = Palette.A(Colors.White, 0.05);
            close.Cursor = Cursors.Hand;
            close.VerticalAlignment = VerticalAlignment.Top;
            ToolTipService.SetToolTip(close, "Close");
            TextBlock closeGlyph = Ui.Txt("\u2715", 11, Palette.Ink, FontWeights.Normal, Palette.Sans);
            closeGlyph.HorizontalAlignment = HorizontalAlignment.Center;
            closeGlyph.VerticalAlignment = VerticalAlignment.Center;
            closeGlyph.IsHitTestVisible = false;
            close.Child = closeGlyph;
            close.MouseEnter += delegate { close.Background = Palette.A(Colors.White, 0.14); };
            close.MouseLeave += delegate { close.Background = Palette.A(Colors.White, 0.05); };
            close.MouseLeftButtonUp += delegate { Close(); };
            header.Children.Add(close);
            Grid.SetColumn(close, 1);

            // ---- rules list
            Grid listHead = new Grid();
            listHead.Margin = new Thickness(0, 18, 0, 8);
            listHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            listHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(listHead);
            listHead.Children.Add(Eyebrow("Your apps", 0, 0));
            countText = Ui.Mono("", 10, Palette.Dim, FontWeights.Bold);
            listHead.Children.Add(countText);
            Grid.SetColumn(countText, 1);

            Border listWrap = new Border();
            listWrap.CornerRadius = new CornerRadius(8);
            listWrap.Background = Palette.A(Color.FromRgb(0, 0, 0), 0.22);
            listWrap.BorderThickness = new Thickness(1);
            listWrap.BorderBrush = Palette.A(Colors.White, 0.10);
            listWrap.Padding = new Thickness(8, 6, 8, 6);
            sp.Children.Add(listWrap);

            ScrollViewer listScroll = new ScrollViewer();
            listScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            listScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            listScroll.MaxHeight = 176;
            listWrap.Child = listScroll;

            StackPanel listStack = new StackPanel();
            listScroll.Content = listStack;

            emptyText = Ui.Wrap(Ui.Txt("No app profiles yet. Pick an app below \u2014 for example cs2 \u2192 Gaming.", 12, Palette.Muted, FontWeights.Normal, Palette.Sans));
            emptyText.Margin = new Thickness(6, 8, 6, 8);
            listStack.Children.Add(emptyText);

            ruleList = new StackPanel();
            listStack.Children.Add(ruleList);

            // ---- add form: 1. the app
            sp.Children.Add(Eyebrow("Add a profile \u00B7 Step 1 \u00B7 Pick the app", 18, 7));

            Grid appRow = new Grid();
            appRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            appRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            appRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(appRow);

            appDisplay = new Border();
            appDisplay.Height = 46;
            appDisplay.CornerRadius = new CornerRadius(6);
            appDisplay.Background = Palette.A(Color.FromRgb(0, 0, 0), 0.28);
            appDisplay.BorderThickness = new Thickness(1);
            appDisplay.BorderBrush = Palette.A(Colors.White, 0.18);
            appDisplay.Padding = new Thickness(12, 0, 12, 0);
            appRow.Children.Add(appDisplay);

            StackPanel appStack = new StackPanel();
            appStack.VerticalAlignment = VerticalAlignment.Center;
            appDisplay.Child = appStack;
            appNameText = Ui.Mono("No app selected", 13, Palette.Muted, FontWeights.SemiBold);
            appStack.Children.Add(appNameText);
            appInfoText = Ui.Txt("Pick one of the running apps or browse for a .exe", 10.5, Palette.Dim, FontWeights.Normal, Palette.Sans);
            appInfoText.Margin = new Thickness(0, 2, 0, 0);
            appInfoText.TextTrimming = TextTrimming.CharacterEllipsis;
            appStack.Children.Add(appInfoText);

            runningBtn = new GlassButton("Running apps \u25BE", false, Palette.Mint, 46);
            runningBtn.CornerRadius = new CornerRadius(6);
            runningBtn.Margin = new Thickness(8, 0, 0, 0);
            runningBtn.Padding = new Thickness(12, 0, 12, 0);
            ToolTipService.SetToolTip(runningBtn, "Show the apps that are open right now and pick one");
            runningBtn.Clicked += delegate { ToggleRunningApps(); };
            appRow.Children.Add(runningBtn);
            Grid.SetColumn(runningBtn, 1);

            GlassButton browseBtn = new GlassButton("Browse\u2026", false, Palette.Mint, 46);
            browseBtn.CornerRadius = new CornerRadius(6);
            browseBtn.Margin = new Thickness(8, 0, 0, 0);
            browseBtn.Padding = new Thickness(12, 0, 12, 0);
            ToolTipService.SetToolTip(browseBtn, "Pick an app that is not running from Explorer (any .exe or shortcut)");
            browseBtn.Clicked += delegate { BrowseForApp(); };
            appRow.Children.Add(browseBtn);
            Grid.SetColumn(browseBtn, 2);

            // collapsible list of running apps
            runningPanel = new Border();
            runningPanel.CornerRadius = new CornerRadius(6);
            runningPanel.Background = Palette.A(Color.FromRgb(0, 0, 0), 0.24);
            runningPanel.BorderThickness = new Thickness(1);
            runningPanel.BorderBrush = Palette.A(Palette.Mint, 0.28);
            runningPanel.Padding = new Thickness(6, 6, 6, 6);
            runningPanel.Margin = new Thickness(0, 8, 0, 0);
            runningPanel.Visibility = Visibility.Collapsed;
            sp.Children.Add(runningPanel);

            runningScroll = new ScrollViewer();
            runningScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            runningScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            runningScroll.MaxHeight = 164;
            runningPanel.Child = runningScroll;
            runningList = new StackPanel();
            runningScroll.Content = runningList;

            // ---- 2. the preset
            sp.Children.Add(Eyebrow("Step 2 \u00B7 Switch to a preset", 14, 7));

            presetWrap = new WrapPanel();
            sp.Children.Add(presetWrap);
            for (int i = 0; i < presets.Count; i++)
            {
                Preset p = presets[i];
                PresetChipView chip = new PresetChipView(p);
                chip.Margin = new Thickness(0, 0, 7, 7);
                chip.Clicked += delegate(Preset pr)
                {
                    selectedPreset = pr.Name;
                    SetError("");
                    PaintChips();
                };
                chips[p.Name] = chip;
                presetWrap.Children.Add(chip);
            }

            errorText = Ui.Wrap(Ui.Txt(" ", 11, Palette.Danger, FontWeights.Normal, Palette.Sans));
            errorText.Margin = new Thickness(2, 6, 0, 0);
            errorText.MinHeight = 16;
            sp.Children.Add(errorText);

            // ---- footer
            Grid footer = new Grid();
            footer.Margin = new Thickness(0, 8, 0, 0);
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(footer);

            TextBlock hint = Ui.Wrap(Ui.Txt("Profiles apply while boosting is on. Nothing changes on disk.", 10.5, Palette.Dim, FontWeights.Normal, Palette.Sans));
            hint.VerticalAlignment = VerticalAlignment.Center;
            hint.Margin = new Thickness(0, 0, 10, 0);
            footer.Children.Add(hint);

            StackPanel actions = new StackPanel();
            actions.Orientation = Orientation.Horizontal;
            actions.VerticalAlignment = VerticalAlignment.Center;
            footer.Children.Add(actions);
            Grid.SetColumn(actions, 1);

            GlassButton done = new GlassButton("Done", false, Palette.Mint, 38);
            done.Width = 92;
            done.CornerRadius = new CornerRadius(6);
            done.Clicked += delegate { Close(); };
            actions.Children.Add(done);

            addBtn = new GlassButton("Add profile", true, Palette.Mint, 38);
            addBtn.MinWidth = 132;
            addBtn.CornerRadius = new CornerRadius(6);
            addBtn.Margin = new Thickness(10, 0, 0, 0);
            ToolTipService.SetToolTip(addBtn, "Save this app \u2192 preset rule");
            addBtn.Clicked += delegate { AddRule(); };
            actions.Children.Add(addBtn);
        }

        static TextBlock Eyebrow(string text, double top, double bottom)
        {
            TextBlock t = Ui.Txt(text, 12.5, Palette.Muted, FontWeights.SemiBold, Palette.Sans);
            t.Margin = new Thickness(0, top, 0, bottom);
            return t;
        }

        // ---------------------------------------------------------------- behaviour

        void SetError(string msg)
        {
            if (errorText == null) return;
            errorText.Text = string.IsNullOrEmpty(msg) ? " " : msg;
        }

        void PaintChips()
        {
            foreach (KeyValuePair<string, PresetChipView> kv in chips)
            {
                bool on = string.Equals(kv.Key, selectedPreset, StringComparison.OrdinalIgnoreCase);
                kv.Value.SetState(on, kv.Value.Preset.Mode == "turbo");
            }
        }

        void PaintAppSelection()
        {
            bool has = selectedApp.Length > 0;
            appNameText.Text = has ? AppProfileStore.Display(selectedApp) : "No app selected";
            appNameText.Foreground = Palette.B(has ? Palette.Ink : Palette.Muted);
            if (has)
            {
                appInfoText.Text = string.IsNullOrEmpty(selectedAppInfo) ? "Selected" : selectedAppInfo;
                appInfoText.Foreground = Palette.B(Palette.Mint);
                appDisplay.BorderBrush = Palette.A(Palette.Mint, 0.55);
            }
            else
            {
                appInfoText.Text = "Pick one of the running apps or browse for a .exe";
                appInfoText.Foreground = Palette.B(Palette.Dim);
                appDisplay.BorderBrush = Palette.A(Colors.White, 0.18);
            }
        }

        void SelectApp(string rawProcess, string info)
        {
            selectedApp = AppProfileStore.CleanProcess(rawProcess);
            selectedAppInfo = info ?? "";
            SetError("");
            PaintAppSelection();
        }

        // ---------------------------------------------------------------- running apps

        void ToggleRunningApps()
        {
            if (runningPanel.Visibility == Visibility.Visible)
            {
                HideRunningApps();
                return;
            }
            FillRunningApps();
            if (runningList.Children.Count == 0)
            {
                HideRunningApps();
                SetError("No other app with a window is open right now \u2014 use Browse\u2026 to pick the .exe on disk.");
                return;
            }
            runningPanel.Visibility = Visibility.Visible;
            runningBtn.SetText("Running apps \u25B4");
            runningScroll.ScrollToTop();
        }

        void HideRunningApps()
        {
            runningPanel.Visibility = Visibility.Collapsed;
            runningBtn.SetText("Running apps \u25BE");
        }

        sealed class RunningApp
        {
            public string Process = "";
            public string Title = "";
            public long Memory = 0;
        }

        void FillRunningApps()
        {
            runningList.Children.Clear();
            List<RunningApp> apps = RunningApps();
            for (int i = 0; i < apps.Count; i++)
            {
                RunningApp app = apps[i];
                runningList.Children.Add(RunningAppRow(app));
            }
        }

        Border RunningAppRow(RunningApp app)
        {
            Border row = new Border();
            row.CornerRadius = new CornerRadius(6);
            row.Padding = new Thickness(10, 6, 10, 6);
            row.Margin = new Thickness(0, 0, 0, 2);
            row.Background = Brushes.Transparent;
            row.Cursor = Cursors.Hand;

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Child = g;

            StackPanel info = new StackPanel();
            g.Children.Add(info);
            TextBlock name = Ui.Mono(AppProfileStore.Display(app.Process), 12.5, Palette.Ink, FontWeights.SemiBold);
            info.Children.Add(name);
            TextBlock title = Ui.Txt(app.Title, 10.5, Palette.Muted, FontWeights.Normal, Palette.Sans);
            title.Margin = new Thickness(0, 2, 0, 0);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.MaxWidth = 420;
            info.Children.Add(title);

            string size = app.Memory >= 1073741824L
                ? (app.Memory / 1073741824.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " GB"
                : (app.Memory / 1048576L).ToString() + " MB";
            TextBlock mem = Ui.Mono(size, 10, Palette.Dim, FontWeights.Normal);
            mem.VerticalAlignment = VerticalAlignment.Center;
            mem.Margin = new Thickness(10, 0, 0, 0);
            g.Children.Add(mem);
            Grid.SetColumn(mem, 1);

            bool already = HasRule(app.Process);
            if (already)
            {
                name.Foreground = Palette.B(Palette.Muted);
                mem.Text = "already added";
                mem.Foreground = Palette.B(Palette.Dim);
            }

            row.MouseEnter += delegate { row.Background = Palette.A(Palette.Mint, 0.10); };
            row.MouseLeave += delegate { row.Background = Brushes.Transparent; };
            string proc = app.Process;
            string info2 = already ? "Running now \u00B7 already has a profile" : "Running now";
            row.MouseLeftButtonUp += delegate
            {
                SelectApp(proc, info2);
                HideRunningApps();
            };
            return row;
        }

        bool HasRule(string process)
        {
            for (int i = 0; i < rules.Count; i++)
                if (AppProfileStore.SameProcess(rules[i].Process, process)) return true;
            return false;
        }

        static readonly string[] ShellNoise = new string[]
        {
            "TextInputHost", "ApplicationFrameHost", "ShellExperienceHost", "StartMenuExperienceHost",
            "SearchHost", "SearchApp", "SearchUI", "LockApp", "Widgets", "WidgetService", "SystemSettings",
            "PhoneExperienceHost", "MicrosoftSharePoint", "RuntimeBroker", "Taskmgr"
        };

        /// <summary>Apps that currently own a visible top-level window, biggest first, minus Optimizer and shell plumbing.</summary>
        static List<RunningApp> RunningApps()
        {
            List<RunningApp> found = new List<RunningApp>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int self = Process.GetCurrentProcess().Id;
            string selfName = "";
            try { selfName = Process.GetCurrentProcess().ProcessName; } catch { }
            Process[] procs = null;
            try { procs = Process.GetProcesses(); } catch { procs = new Process[0]; }
            for (int i = 0; i < procs.Length; i++)
            {
                Process p = procs[i];
                try
                {
                    if (p.Id == self) continue;
                    string title = "";
                    try { title = p.MainWindowTitle; } catch { title = ""; }
                    if (string.IsNullOrEmpty(title)) continue;
                    string name = p.ProcessName;
                    if (string.IsNullOrEmpty(name)) continue;
                    if (string.Equals(name, "Optimizer", StringComparison.OrdinalIgnoreCase)) continue;
                    if (selfName.Length > 0 && string.Equals(name, selfName, StringComparison.OrdinalIgnoreCase)) continue;
                    bool noise = false;
                    for (int s = 0; s < ShellNoise.Length; s++)
                        if (string.Equals(name, ShellNoise[s], StringComparison.OrdinalIgnoreCase)) { noise = true; break; }
                    if (noise) continue;
                    if (!seen.Add(name)) continue;
                    RunningApp app = new RunningApp();
                    app.Process = name;
                    app.Title = title.Trim();
                    try { app.Memory = p.WorkingSet64; } catch { app.Memory = 0; }
                    found.Add(app);
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }
            found.Sort(delegate(RunningApp a, RunningApp b)
            {
                int c = b.Memory.CompareTo(a.Memory);
                return c != 0 ? c : string.Compare(a.Process, b.Process, StringComparison.OrdinalIgnoreCase);
            });
            return found;
        }

        // ---------------------------------------------------------------- browse for an exe

        void BrowseForApp()
        {
            string picked = null;
            try
            {
                OpenFileDialog dlg = new OpenFileDialog();
                dlg.Title = "Pick the app to profile";
                dlg.Filter = "Programs (*.exe)|*.exe|Shortcuts (*.lnk)|*.lnk";
                dlg.CheckFileExists = true;
                dlg.Multiselect = false;
                dlg.RestoreDirectory = true;
                string pf = "";
                try { pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles); } catch { }
                if (!string.IsNullOrEmpty(pf) && Directory.Exists(pf)) dlg.InitialDirectory = pf;
                bool? ok = dlg.ShowDialog(this);
                if (ok == true) picked = dlg.FileName;
            }
            catch (Exception ex)
            {
                SetError("Could not open the file picker: " + ex.Message);
                return;
            }
            if (string.IsNullOrEmpty(picked)) return;

            string target = ResolveShortcut(picked);
            if (string.IsNullOrEmpty(target))
            {
                SetError("That shortcut could not be opened \u2014 pick the app's .exe file instead.");
                return;
            }
            string proc = AppProfileStore.CleanProcess(target);
            if (proc.Length == 0)
            {
                SetError("That file is not an app \u2014 pick a .exe or a shortcut to one.");
                return;
            }
            SelectApp(proc, "Picked from disk \u00B7 " + target);
            HideRunningApps();
        }

        /// <summary>Follows a .lnk shortcut to the exe it points at (COM, late bound; returns null when it cannot).</summary>
        static string ResolveShortcut(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return path;
            object shell = null, link = null;
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                if (t == null) return null;
                shell = Activator.CreateInstance(t);
                link = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { path });
                if (link == null) return null;
                string target = link.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, link, null) as string;
                if (string.IsNullOrEmpty(target) || !File.Exists(target)) return null;
                return target;
            }
            catch { return null; }
            finally
            {
                try { if (link != null && Marshal.IsComObject(link)) Marshal.ReleaseComObject(link); } catch { }
                try { if (shell != null && Marshal.IsComObject(shell)) Marshal.ReleaseComObject(shell); } catch { }
            }
        }

        // ---------------------------------------------------------------- rules

        void AddRule()
        {
            string proc = selectedApp;
            if (proc.Length == 0)
            {
                SetError("Pick an app first \u2014 choose one of the running apps or use Browse\u2026 for its .exe.");
                return;
            }
            if (AppProfileStore.SameProcess(proc, "Optimizer"))
            {
                SetError("Optimizer cannot profile itself.");
                return;
            }
            for (int i = 0; i < rules.Count; i++)
            {
                if (AppProfileStore.SameProcess(rules[i].Process, proc))
                {
                    SetError(AppProfileStore.Display(proc) + " already has a profile. Remove it first to change it.");
                    return;
                }
            }
            if (selectedPreset.Length == 0 || AppProfileStore.Resolve(selectedPreset, presets) == null)
            {
                SetError("Now pick the preset " + AppProfileStore.Display(proc) + " should switch to.");
                return;
            }
            if (rules.Count >= AppProfileStore.MaxProfiles)
            {
                SetError("Profile limit reached (" + AppProfileStore.MaxProfiles + "). Remove one first.");
                return;
            }
            rules.Add(new AppProfile(proc, selectedPreset));
            engine.SetProfiles(rules);
            rules = engine.GetProfiles();
            selectedApp = "";
            selectedAppInfo = "";
            HideRunningApps();
            SetError("");
            PaintAppSelection();
            RebuildRules();
        }

        void RemoveRule(AppProfile rule)
        {
            for (int i = rules.Count - 1; i >= 0; i--)
                if (AppProfileStore.SameProcess(rules[i].Process, rule.Process)) rules.RemoveAt(i);
            engine.SetProfiles(rules);
            rules = engine.GetProfiles();
            SetError("");
            RebuildRules();
        }

        void RebuildRules()
        {
            ruleList.Children.Clear();
            emptyText.Visibility = rules.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            countText.Text = rules.Count + " OF " + AppProfileStore.MaxProfiles;

            for (int i = 0; i < rules.Count; i++)
            {
                AppProfile rule = rules[i];
                if (i > 0)
                {
                    Border d = new Border();
                    d.Height = 1;
                    d.Background = Palette.A(Colors.White, 0.07);
                    d.Margin = new Thickness(4, 0, 4, 0);
                    ruleList.Children.Add(d);
                }

                Preset pr = AppProfileStore.Resolve(rule.Preset, presets);
                Grid row = new Grid();
                row.Height = 48;
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                StackPanel info = new StackPanel();
                info.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(info);

                StackPanel line1 = new StackPanel();
                line1.Orientation = Orientation.Horizontal;
                info.Children.Add(line1);
                line1.Children.Add(Ui.Mono(AppProfileStore.Display(rule.Process), 12.5, Palette.Ink, FontWeights.SemiBold));
                TextBlock arrow = Ui.Mono("  \u2192  ", 12, Palette.Dim, FontWeights.Normal);
                line1.Children.Add(arrow);
                Color presetCol = pr == null ? Palette.Danger : (pr.Mode == "turbo" ? Palette.Ember : Palette.Mint);
                line1.Children.Add(Ui.Txt(pr == null ? rule.Preset + " (missing)" : pr.Name, 13, presetCol, FontWeights.SemiBold, Palette.Sans));

                TextBlock sum = Ui.Txt(pr == null ? "That preset no longer exists \u2014 remove the rule or recreate the preset." : pr.Summary, 10.5, pr == null ? Palette.Danger : Palette.Muted, FontWeights.Normal, Palette.Sans);
                sum.Margin = new Thickness(0, 3, 8, 0);
                sum.TextTrimming = TextTrimming.CharacterEllipsis;
                info.Children.Add(sum);

                GlassButton rm = new GlassButton("\u2715", false, Palette.Danger, 26);
                rm.Width = 26;
                rm.Padding = new Thickness(0);
                rm.CornerRadius = new CornerRadius(8);
                rm.VerticalAlignment = VerticalAlignment.Center;
                ToolTipService.SetToolTip(rm, "Remove this profile");
                AppProfile captured = rule;
                rm.Clicked += delegate { RemoveRule(captured); };
                row.Children.Add(rm);
                Grid.SetColumn(rm, 1);

                ruleList.Children.Add(row);
            }
        }
    }
}
