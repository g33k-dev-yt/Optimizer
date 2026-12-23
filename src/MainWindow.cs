using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Optimizer
{
    /// <summary>
    /// Main window (1.8.0 redesign): Fluent-style shell with a left sidebar (Dashboard / Presets /
    /// App Profiles / Logs / Settings), all pages built in code and swapped in place.
    /// </summary>
    public sealed partial class MainWindow : Window
    {
        readonly BoostEngine engine;
        readonly Settings settings;
        readonly Telemetry telemetry = new Telemetry();
        readonly TempReader tempReader = new TempReader();

        // ---- shell
        Grid pageHost;
        Border adminBanner;
        TextBlock pageTitle, pageSubtitle;
        readonly List<NavEntry> navEntries = new List<NavEntry>();
        string currentPage = "dashboard";
        UIElement dashboardPage, presetsPage, profilesPage, logsPage, settingsPage;

        // ---- header
        Border updatePill, statusBadge;
        Ellipse updateDot, statusBadgeDot;
        TextBlock updatePillText, updateWhatLink, statusBadgeText, versionLink;
        GlassButton updateBtn;
        Border titleCloseBtn;

        // ---- shared runtime state
        DispatcherTimer timer, uiTimer;
        Task<double> tempTask;
        double latestTemp = double.NaN;
        bool hasLatestTemp;
        bool tempAccessDenied;
        DateTime tempStamp = DateTime.MinValue;
        int tickCount;
        bool busy;
        string busyLabel;
        string lastNotice = "";
        DateTime noticeShown = DateTime.MinValue;
        bool lastTurboShown;
        bool firstRefresh = true;
        bool allowClose;
        BoostState lastState;
        int lastIncidentCount;

        // ---- GPU monitoring (sampled in the background by GpuReader)
        readonly GpuReader gpuReader = new GpuReader();
        readonly MetricRing gpuUtilRing = new MetricRing();
        readonly MetricRing gpuTempRing = new MetricRing();
        Task gpuTask;
        double gpuUtil = double.NaN, gpuTemp = double.NaN;
        string gpuUtilSource = "", gpuTempSource = "";
        DateTime gpuStamp = DateTime.MinValue;

        // ---- 1.6.0: auto rules + global hotkey + close-button menu
        bool autoRuleEvaluated;
        string autoRuleKey = "";
        IntPtr hwnd;
        bool hotkeyHooked;
        Popup closeMenu;
        DateTime closeMenuAt = DateTime.MinValue;

        // ---- 1.7.0: 60-second telemetry history and sparklines
        readonly TelemetryHistory history = new TelemetryHistory();

        // ---- presets
        readonly List<Preset> customPresets;
        string selectedPresetName;
        string selectedPresetKey;

        // ---- auto-update
        DateTime updateTransientAt = DateTime.MinValue;
        Color curAccent = Palette.Accent, curAccentDeep = Palette.AccentDeep;
        // "What's new" panel under the update pill
        const double UpdateCardWidth = 464;   // card width; the popup adds an 18px shadow margin on every side
        const double UpdateCardInset = 18;
        Popup updatePopup;
        TextBlock updatePanelTitle;
        TextBlock updatePanelNotes;
        TextBlock updatePanelVersions;
        GlassButton updatePanelRestart;
        DateTime updatePanelClosedAt = DateTime.MinValue;

        // ============================================================ small helper types

        sealed class NavEntry
        {
            public string Key;
            public Border Root;
            public Border Marker;
            public TextBlock Icon, Label;
        }

        // ============================================================ construction

        public MainWindow(BoostEngine engine, Settings settings)
        {
            this.engine = engine;
            this.settings = settings;
            customPresets = PresetStore.LoadCustom();
            // per-app profiles resolve their preset names against built-ins + the user's presets
            engine.SetPresetResolver(delegate(string name) { return AppProfileStore.Resolve(name, customPresets); });
            Theme.Animations = settings.Animations;

            Title = "Optimizer";
            Width = 1180;
            Height = 760;
            MinWidth = 980;
            MinHeight = 640;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = true;
            FontFamily = Palette.Sans;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            try { Icon = Program.WindowIcon; } catch { }

            Ui.ApplySlimScrollBars(this);
            BuildUi();
            BuildUpdatePopup();
            BuildCloseMenu();

            Closing += OnClosing;
            Loaded += OnLoaded;
            PreviewKeyDown += OnWindowKeyDown;
            UpdateService.Changed += OnUpdateChanged;
            RefreshUpdateUi();
            Diag.Log("MainWindow constructed");

            // engine tick stays at one second: thermal guard, crash guard and RAM auto-clean depend on it
            timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromMilliseconds(1000);
            timer.Tick += OnTick;
            timer.Start();

            // monitoring tiles repaint at the user's chosen refresh interval
            uiTimer = new DispatcherTimer();
            uiTimer.Tick += OnUiTimerTick;
            ApplyTimerInterval();
        }

        void ApplyTimerInterval()
        {
            if (uiTimer == null) return;
            uiTimer.Stop();
            uiTimer.Interval = TimeSpan.FromMilliseconds(Settings.ClampInterval(settings.TelemetryIntervalMs));
            uiTimer.Start();
        }

        void OnUiTimerTick(object sender, EventArgs e)
        {
            try
            {
                if (currentPage == "dashboard" && IsVisible) RefreshMonitorUi(engine.GetState());
            }
            catch (Exception ex) { CrashLog.Write("UI monitor tick", ex); }
        }

        // ============================================================ shell

        void BuildUi()
        {
            Grid outer = new Grid();
            outer.Margin = new Thickness(12);
            Content = outer;

            Border shell = new Border();
            shell.CornerRadius = new CornerRadius(8);
            shell.Background = Palette.B(Palette.Bg);
            shell.BorderBrush = Palette.B(Palette.Line);
            shell.BorderThickness = new Thickness(1);
            DropShadowEffect shadow = new DropShadowEffect();
            shadow.BlurRadius = 28; shadow.ShadowDepth = 0; shadow.Opacity = 0.55; shadow.Color = Colors.Black;
            shell.Effect = shadow;
            outer.Children.Add(shell);

            Grid root = new Grid();
            root.Background = Brushes.Transparent;
            shell.Child = root;
            root.SizeChanged += delegate
            {
                if (root.ActualWidth > 0 && root.ActualHeight > 0)
                    root.Clip = new RectangleGeometry(new Rect(0, 0, root.ActualWidth, root.ActualHeight), 8, 8);
            };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(216) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // ---- sidebar
            Border side = new Border();
            side.Background = Palette.B(Palette.Sidebar);
            side.BorderBrush = Palette.B(Palette.Line);
            side.BorderThickness = new Thickness(0, 0, 1, 0);
            root.Children.Add(side);
            side.Child = BuildSidebar();

            // ---- main area
            Grid main = new Grid();
            main.Margin = new Thickness(28, 16, 24, 0);
            root.Children.Add(main);
            Grid.SetColumn(main, 1);
            main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            Grid header = BuildHeader();
            main.Children.Add(header);
            Grid.SetRow(header, 0);

            adminBanner = BuildAdminBanner();
            main.Children.Add(adminBanner);
            Grid.SetRow(adminBanner, 1);

            pageHost = new Grid();
            pageHost.Margin = new Thickness(0, 14, 0, 16);
            main.Children.Add(pageHost);
            Grid.SetRow(pageHost, 2);

            dashboardPage = BuildDashboard();
            presetsPage = BuildPresetsPage();
            profilesPage = BuildProfilesPage();
            logsPage = BuildLogsPage();
            settingsPage = BuildSettingsPage();
            pageHost.Children.Add(dashboardPage);
            pageHost.Children.Add(presetsPage);
            pageHost.Children.Add(profilesPage);
            pageHost.Children.Add(logsPage);
            pageHost.Children.Add(settingsPage);
            dashboardPage.Visibility = Visibility.Collapsed;
            presetsPage.Visibility = Visibility.Collapsed;
            profilesPage.Visibility = Visibility.Collapsed;
            logsPage.Visibility = Visibility.Collapsed;
            settingsPage.Visibility = Visibility.Collapsed;

            PaintNav();
        }

        /// <summary>Rebuilds the whole shell in the current theme while keeping the open page and live state.</summary>
        void RebuildUi()
        {
            string keep = currentPage;
            try { if (updatePopup != null) updatePopup.IsOpen = false; } catch { }
            try { if (closeMenu != null) closeMenu.IsOpen = false; } catch { }
            capturingHotkey = false;
            navEntries.Clear();
            presetTiles.Clear();
            pathRows.Clear();
            activityVersionShown = -1;
            logShownCount = -1;
            logShownSeq = -1;
            firstRefresh = true;
            lastTurboShown = false;
            lastNotice = "";
            noticeShown = DateTime.MinValue;

            Ui.ApplySlimScrollBars(this);
            BuildUi();
            BuildUpdatePopup();
            BuildCloseMenu();
            ShowPage(keep, false);
            RefreshUi();
            RefreshUpdateUi();
        }

        // ============================================================ sidebar

        Grid BuildSidebar()
        {
            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // brand row (doubles as the drag handle for the borderless window)
            Grid brand = new Grid();
            brand.Height = 44;
            brand.Margin = new Thickness(16, 16, 10, 10);
            brand.Background = Brushes.Transparent;
            brand.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            brand.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            FrameworkElement logo = BuildLogo(26);
            logo.VerticalAlignment = VerticalAlignment.Center;
            brand.Children.Add(logo);
            TextBlock word = Ui.Txt("Optimizer", 15.5, Palette.Ink, FontWeights.SemiBold, Palette.Display);
            word.Margin = new Thickness(11, 0, 0, 0);
            brand.Children.Add(word);
            Grid.SetColumn(word, 1);
            Ui.WireDrag(this, brand);
            g.Children.Add(brand);

            // navigation
            StackPanel nav = new StackPanel();
            nav.Margin = new Thickness(8, 4, 8, 0);
            g.Children.Add(nav);
            Grid.SetRow(nav, 1);
            nav.Children.Add(BuildNavItem("dashboard", "\uE80F", "Dashboard"));
            nav.Children.Add(BuildNavItem("presets", "\uE734", "Presets"));
            nav.Children.Add(BuildNavItem("profiles", "\uE71D", "App Profiles"));
            nav.Children.Add(BuildNavItem("logs", "\uE81C", "Logs"));
            nav.Children.Add(BuildNavItem("settings", "\uE713", "Settings"));

            // bottom: version / update link + Restore Defaults
            StackPanel bottom = new StackPanel();
            bottom.Margin = new Thickness(12, 0, 12, 14);
            g.Children.Add(bottom);
            Grid.SetRow(bottom, 2);

            versionLink = Ui.Txt("v" + UpdateService.CurrentVersionText + " \u00B7 Check for updates", 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans);
            versionLink.Margin = new Thickness(2, 0, 0, 10);
            versionLink.HorizontalAlignment = HorizontalAlignment.Left;
            versionLink.Cursor = Cursors.Hand;
            versionLink.Background = Brushes.Transparent;
            ToolTipService.SetToolTip(versionLink, "Optimizer v" + UpdateService.CurrentVersionText + " \u00B7 click to check for updates \u00B7 right-click for update history");
            versionLink.MouseEnter += delegate { versionLink.Foreground = Palette.B(Palette.Ink); };
            versionLink.MouseLeave += delegate { versionLink.Foreground = Palette.B(Palette.Muted); };
            versionLink.MouseLeftButtonUp += delegate { CheckForUpdatesManually(); };
            versionLink.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; OpenUpdateHistoryDialog(); };
            bottom.Children.Add(versionLink);

            restoreBtn = new GlassButton("Restore Defaults", false, Palette.Accent, 34);
            restoreBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            ToolTipService.SetToolTip(restoreBtn, "Undo every change Optimizer made to Windows and pause boosting");
            restoreBtn.Clicked += delegate { RestoreDefaultsAction(); };
            bottom.Children.Add(restoreBtn);

            return g;
        }

        /// <summary>In-app logo: accent rounded square with three ascending bars (matches the app icon).</summary>
        public static FrameworkElement BuildLogo(double size)
        {
            Border box = new Border();
            box.Width = size; box.Height = size;
            box.CornerRadius = new CornerRadius(size * 0.24);
            box.Background = Palette.VGrad(Palette.Lighten(Palette.Accent, 12), Palette.AccentDeep);
            box.SnapsToDevicePixels = true;

            StackPanel row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            row.HorizontalAlignment = HorizontalAlignment.Center;
            row.VerticalAlignment = VerticalAlignment.Center;
            double[] heights = new double[] { size * 0.20, size * 0.34, size * 0.48 };
            for (int i = 0; i < 3; i++)
            {
                Border bar = new Border();
                bar.Width = Math.Max(2, size * 0.13);
                bar.Height = heights[i];
                bar.CornerRadius = new CornerRadius(Math.Max(1, size * 0.045));
                bar.Background = Palette.B(Colors.White);
                bar.VerticalAlignment = VerticalAlignment.Bottom;
                bar.Margin = new Thickness(i == 0 ? 0 : Math.Max(1, size * 0.055), 0, 0, 0);
                row.Children.Add(bar);
            }
            box.Child = row;
            return box;
        }

        Border BuildNavItem(string key, string glyph, string text)
        {
            NavEntry e = new NavEntry();
            e.Key = key;

            Border item = new Border();
            item.Height = 40;
            item.CornerRadius = new CornerRadius(6);
            item.Cursor = Cursors.Hand;
            item.Background = Brushes.Transparent;
            item.Margin = new Thickness(0, 0, 0, 2);
            e.Root = item;

            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Border marker = new Border();
            marker.Width = 3; marker.Height = 18;
            marker.CornerRadius = new CornerRadius(1.5);
            marker.HorizontalAlignment = HorizontalAlignment.Left;
            marker.VerticalAlignment = VerticalAlignment.Center;
            marker.Background = Palette.B(Palette.Accent);
            marker.Visibility = Visibility.Collapsed;
            row.Children.Add(marker);
            e.Marker = marker;

            TextBlock icon = Ui.Icon(glyph, 15, Palette.Muted);
            row.Children.Add(icon);
            Grid.SetColumn(icon, 1);
            e.Icon = icon;

            TextBlock label = Ui.Txt(text, 13, Palette.Muted, FontWeights.Normal, Palette.Sans);
            label.Margin = new Thickness(2, 0, 0, 0);
            label.IsHitTestVisible = false;
            row.Children.Add(label);
            Grid.SetColumn(label, 2);
            e.Label = label;

            item.Child = row;
            item.MouseEnter += delegate { if (currentPage != key) item.Background = Palette.A(Palette.Ink, Theme.IsLight ? 0.05 : 0.06); };
            item.MouseLeave += delegate { PaintNav(); };
            item.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs ev) { ev.Handled = true; Navigate(key); };

            navEntries.Add(e);
            return item;
        }

        void PaintNav()
        {
            for (int i = 0; i < navEntries.Count; i++)
            {
                NavEntry e = navEntries[i];
                bool on = e.Key == currentPage;
                e.Root.Background = on ? Palette.A(Palette.Accent, Theme.IsLight ? 0.10 : 0.14) : Brushes.Transparent;
                e.Marker.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                e.Icon.Foreground = Palette.B(on ? Palette.Accent : Palette.Muted);
                e.Label.Foreground = Palette.B(on ? Palette.Ink : Palette.Muted);
                e.Label.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }

        void Navigate(string key)
        {
            ShowPage(key, true);
        }

        UIElement PageFor(string key)
        {
            if (key == "dashboard") return dashboardPage;
            if (key == "presets") return presetsPage;
            if (key == "profiles") return profilesPage;
            if (key == "logs") return logsPage;
            if (key == "settings") return settingsPage;
            return null;
        }

        void ShowPage(string key, bool animate)
        {
            UIElement target = PageFor(key);
            if (target == null) return;
            bool changed = key != currentPage;
            Diag.Log("ui.Navigate " + key);
            if (key != "settings") capturingHotkey = false;
            currentPage = key;
            UIElement[] all = new UIElement[] { dashboardPage, presetsPage, profilesPage, logsPage, settingsPage };
            for (int i = 0; i < all.Length; i++)
                if (all[i] != null) all[i].Visibility = ReferenceEquals(all[i], target) ? Visibility.Visible : Visibility.Collapsed;

            if (key == "dashboard") { pageTitle.Text = "Dashboard"; pageSubtitle.Text = "Boost control, live load and memory at a glance."; }
            else if (key == "presets") { pageTitle.Text = "Presets"; pageSubtitle.Text = "Ready-made profiles and your own presets."; }
            else if (key == "profiles") { pageTitle.Text = "App Profiles"; pageSubtitle.Text = "Per-app presets that apply automatically when an app is in front."; }
            else if (key == "logs") { pageTitle.Text = "Logs"; pageSubtitle.Text = "Action history, thermal events and crash reports."; }
            else { pageTitle.Text = "Settings"; pageSubtitle.Text = "General options, appearance, monitoring, startup and backups."; }

            if (animate && changed) Ui.FadeIn(target, 8);
            else target.Opacity = 1;

            PaintNav();
            OnPageShown(key);
        }

        void OnPageShown(string key)
        {
            BoostState st = engine.GetState();
            if (key == "dashboard") { RefreshMonitorUi(st); }
            else if (key == "presets") { PaintPresetTiles(st); }
            else if (key == "profiles") { RefreshProfilesPage(); }
            else if (key == "logs") { RefreshLogsPage(); }
            else if (key == "settings") { RefreshSettingsUi(); }
        }

        // ============================================================ header + banner

        Grid BuildHeader()
        {
            Grid bar = new Grid();
            bar.Background = Brushes.Transparent;
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel titles = new StackPanel();
            titles.VerticalAlignment = VerticalAlignment.Center;
            titles.Margin = new Thickness(0, 2, 0, 0);
            bar.Children.Add(titles);
            pageTitle = Ui.Txt("Dashboard", 23, Palette.Ink, FontWeights.SemiBold, Palette.Display);
            pageTitle.Margin = new Thickness(0, 0, 0, 0);
            titles.Children.Add(pageTitle);
            pageSubtitle = Ui.Txt("Boost control, live load and memory at a glance.", 12, Palette.Muted, FontWeights.Normal, Palette.Sans);
            pageSubtitle.Margin = new Thickness(0, 3, 0, 0);
            titles.Children.Add(pageSubtitle);

            // update pill (hidden while there is nothing to say)
            updatePill = new Border();
            updatePill.CornerRadius = new CornerRadius(6);
            updatePill.Height = 26;
            updatePill.Padding = new Thickness(9, 0, 4, 0);
            updatePill.BorderThickness = new Thickness(1);
            updatePill.HorizontalAlignment = HorizontalAlignment.Right;
            updatePill.VerticalAlignment = VerticalAlignment.Center;
            updatePill.Margin = new Thickness(0, 4, 10, 0);
            updatePill.Background = Brushes.Transparent;
            updatePill.Visibility = Visibility.Collapsed;
            updatePill.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; };
            StackPanel updateRow = new StackPanel();
            updateRow.Orientation = Orientation.Horizontal;
            updateRow.VerticalAlignment = VerticalAlignment.Center;
            updateDot = new Ellipse();
            updateDot.Width = 6; updateDot.Height = 6;
            updateDot.VerticalAlignment = VerticalAlignment.Center;
            updateRow.Children.Add(updateDot);
            updatePillText = Ui.Txt("", 11.5, Palette.Ink, FontWeights.SemiBold, Palette.Sans);
            updatePillText.Margin = new Thickness(6, 0, 0, 0);
            updatePillText.VerticalAlignment = VerticalAlignment.Center;
            updateRow.Children.Add(updatePillText);
            // opens the "What's new" panel (release notes + Remind me later / Skip this version)
            updateWhatLink = Ui.Txt("What's new", 11.5, Palette.Accent, FontWeights.SemiBold, Palette.Sans);
            updateWhatLink.Margin = new Thickness(10, 0, 2, 0);
            updateWhatLink.VerticalAlignment = VerticalAlignment.Center;
            updateWhatLink.Cursor = Cursors.Hand;
            updateWhatLink.Background = Brushes.Transparent;
            updateWhatLink.Visibility = Visibility.Collapsed;
            ToolTipService.SetToolTip(updateWhatLink, "See what changed in this version, or skip it for now");
            updateWhatLink.MouseEnter += delegate { updateWhatLink.Foreground = Palette.B(Palette.Ink); };
            updateWhatLink.MouseLeave += delegate { updateWhatLink.Foreground = Palette.B(Palette.Accent); };
            updateWhatLink.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; };
            updateWhatLink.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; ToggleUpdatePanel(); };
            updateRow.Children.Add(updateWhatLink);
            updateBtn = new GlassButton("Restart & update", true, Palette.Accent, 20);
            updateBtn.Padding = new Thickness(8, 0, 8, 0);
            updateBtn.Margin = new Thickness(6, 0, 0, 0);
            updateBtn.VerticalAlignment = VerticalAlignment.Center;
            updateBtn.Visibility = Visibility.Collapsed;
            ToolTipService.SetToolTip(updateBtn, "Restart Optimizer now on the new version");
            updateBtn.Clicked += delegate { RestartForUpdate(); };
            updateRow.Children.Add(updateBtn);
            // clicking the pill anywhere else (label, dot, empty pill space) also opens the panel
            updatePill.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                DependencyObject src = e.OriginalSource as DependencyObject;
                if (Ui.IsInside(src, updateBtn) || Ui.IsInside(src, updateWhatLink)) return;
                ToggleUpdatePanel();
            };
            updatePill.Child = updateRow;
            bar.Children.Add(updatePill);
            Grid.SetColumn(updatePill, 1);

            // status badge (header status: Active / Paused / Cooling / Crash guard active)
            statusBadge = new Border();
            statusBadge.CornerRadius = new CornerRadius(6);
            statusBadge.Padding = new Thickness(9, 0, 9, 0);
            statusBadge.Height = 26;
            statusBadge.VerticalAlignment = VerticalAlignment.Center;
            statusBadge.Margin = new Thickness(0, 4, 14, 0);
            statusBadge.BorderThickness = new Thickness(1);
            StackPanel badgeRow = new StackPanel();
            badgeRow.Orientation = Orientation.Horizontal;
            badgeRow.VerticalAlignment = VerticalAlignment.Center;
            statusBadgeDot = new Ellipse();
            statusBadgeDot.Width = 7; statusBadgeDot.Height = 7;
            statusBadgeDot.VerticalAlignment = VerticalAlignment.Center;
            badgeRow.Children.Add(statusBadgeDot);
            statusBadgeText = Ui.Txt("Paused", 11.5, Palette.Muted, FontWeights.SemiBold, Palette.Sans);
            statusBadgeText.Margin = new Thickness(6, 0, 0, 0);
            badgeRow.Children.Add(statusBadgeText);
            statusBadge.Child = badgeRow;
            bar.Children.Add(statusBadge);
            Grid.SetColumn(statusBadge, 2);

            StackPanel wins = new StackPanel();
            wins.Orientation = Orientation.Horizontal;
            wins.VerticalAlignment = VerticalAlignment.Center;
            wins.Margin = new Thickness(0, 4, 0, 0);
            bar.Children.Add(wins);
            Grid.SetColumn(wins, 3);

            Border minBtn = TitleButton("\uE921", "Minimise" + (settings.MinimizeToTray ? " to the tray, boosting continues" : ""), false, delegate { RequestMinimize(); });
            minBtn.Name = "TitleMin";
            wins.Children.Add(minBtn);

            // left click hides to the tray like minimise (when that preference is on); a right click opens the menu that really exits
            Border closeBtn = TitleButton("\uE8BB", "Close" + (settings.MinimizeToTray ? " \u2014 hides to the tray, boosting continues. Right-click to exit Optimizer." : ". Right-click to exit Optimizer."), false, delegate { RequestClose(); });
            closeBtn.Name = "TitleClose";
            closeBtn.Margin = new Thickness(4, 0, 0, 0);
            titleCloseBtn = closeBtn;
            closeBtn.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                OpenCloseMenu(closeBtn);
            };
            wins.Children.Add(closeBtn);

            // Drag the window only when the press starts on empty title-bar space. Buttons, the update pill
            // and the clickable version label are skipped inside WireDrag, so their clicks are never swallowed.
            Ui.WireDrag(this, bar);

            return bar;
        }

        /// <summary>Top-level info banner shown on every page while Optimizer runs without administrator rights.</summary>
        Border BuildAdminBanner()
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(6);
            b.Background = Palette.A(Palette.Accent, 0.10);
            b.BorderBrush = Palette.A(Palette.Accent, 0.34);
            b.BorderThickness = new Thickness(1);
            b.Padding = new Thickness(12, 6, 6, 6);
            b.Margin = new Thickness(0, 12, 0, 0);
            b.Visibility = Visibility.Collapsed;

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            b.Child = g;

            TextBlock icon = Ui.Icon("\uE946", 13, Palette.Accent);
            icon.VerticalAlignment = VerticalAlignment.Center;
            icon.Margin = new Thickness(0, 0, 9, 0);
            g.Children.Add(icon);

            TextBlock msg = Ui.Txt("Running without administrator rights \u2014 the CPU temperature sensor is unavailable and some tweaks are limited.", 12, Palette.Ink, FontWeights.Normal, Palette.Sans);
            msg.TextTrimming = TextTrimming.CharacterEllipsis;
            msg.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(msg);
            Grid.SetColumn(msg, 1);

            GlassButton btn = new GlassButton("Restart as administrator", false, Palette.Accent, 26);
            btn.Padding = new Thickness(10, 0, 10, 0);
            btn.VerticalAlignment = VerticalAlignment.Center;
            btn.Margin = new Thickness(10, 0, 0, 0);
            ToolTipService.SetToolTip(btn, "Reads the real CPU temperature sensor and can create the Ultimate Performance plan");
            btn.Clicked += delegate { Program.RestartElevated(); };
            g.Children.Add(btn);
            Grid.SetColumn(btn, 2);
            return b;
        }

        static Border TitleButton(string glyph, string tip, bool danger, Action onClick)
        {
            Border b = new Border();
            b.Width = 32; b.Height = 30;
            b.CornerRadius = new CornerRadius(6);
            b.Cursor = Cursors.Hand;
            b.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(b, tip);
            TextBlock t = Ui.Icon(glyph, 10, Palette.Ink);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            b.Child = t;

            bool hover = false, down = false;
            Action paint = delegate
            {
                if (danger && (hover || down)) b.Background = Palette.B(down ? Palette.Danger : Palette.Mix(Palette.Danger, Colors.Black, 0.12));
                else if (hover) b.Background = Palette.B(Palette.Raise);
                else b.Background = Brushes.Transparent;
                t.Foreground = Palette.B(danger && hover ? Colors.White : Palette.Ink);
            };
            b.MouseEnter += delegate { hover = true; paint(); };
            b.MouseLeave += delegate { hover = false; down = false; paint(); };
            // Mark the press as handled so the title bar's DragMove never starts from a button,
            // and keep mouse capture until release so press-and-drag-away cancels the click.
            b.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                down = true;
                paint();
                try { b.CaptureMouse(); } catch { }
            };
            b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                bool wasDown = down;
                down = false;
                try { if (b.IsMouseCaptured) b.ReleaseMouseCapture(); } catch { }
                paint();
                if (wasDown && onClick != null) onClick();
            };
            b.LostMouseCapture += delegate { if (down) { down = false; paint(); } };
            paint();
            return b;
        }

        void RequestMinimize()
        {
            if (settings.MinimizeToTray) HideToTray();
            else WindowState = WindowState.Minimized;
        }

        void RequestClose()
        {
            if (settings.MinimizeToTray) HideToTray();
            else Program.ExitApp();
        }

        // ---- right-click menu on the close button

        void BuildCloseMenu()
        {
            closeMenu = new Popup();
            closeMenu.Placement = PlacementMode.Bottom;
            closeMenu.AllowsTransparency = true;
            closeMenu.StaysOpen = false;
            closeMenu.PopupAnimation = PopupAnimation.None;
            closeMenu.VerticalOffset = 6;
            closeMenu.HorizontalOffset = -150;
            closeMenu.Closed += delegate { closeMenuAt = DateTime.Now; };

            Border card = new Border();
            card.Margin = new Thickness(10);
            card.Width = 190;
            card.CornerRadius = new CornerRadius(8);
            card.Background = Palette.B(Palette.Card);
            card.BorderBrush = Palette.B(Palette.Line);
            card.BorderThickness = new Thickness(1);
            DropShadowEffect shadow = new DropShadowEffect();
            shadow.BlurRadius = 22; shadow.ShadowDepth = 6; shadow.Direction = 270; shadow.Opacity = 0.5; shadow.Color = Colors.Black;
            card.Effect = shadow;

            StackPanel list = new StackPanel();
            list.Margin = new Thickness(5);
            card.Child = list;

            StackPanel exitText = new StackPanel();
            exitText.Children.Add(Ui.Txt("Exit Optimizer", 13, Palette.Danger, FontWeights.SemiBold, Palette.Sans));
            TextBlock exitSub = Ui.Wrap(Ui.Txt("Restores your Windows settings and quits", 11, Palette.Muted, FontWeights.Normal, Palette.Sans));
            exitSub.Margin = new Thickness(0, 1, 0, 0);
            exitText.Children.Add(exitSub);
            list.Children.Add(CloseMenuItem(exitText, Palette.Danger, delegate
            {
                closeMenu.IsOpen = false;
                Program.ExitApp();
            }));

            Border line = new Border();
            line.Height = 1;
            line.Margin = new Thickness(4, 4, 4, 4);
            line.Background = Palette.B(Palette.Line);
            list.Children.Add(line);

            StackPanel hideText = new StackPanel();
            hideText.Children.Add(Ui.Txt("Hide to the tray", 13, Palette.Ink, FontWeights.Normal, Palette.Sans));
            TextBlock hideSub = Ui.Wrap(Ui.Txt("Keep boosting in the background", 11, Palette.Muted, FontWeights.Normal, Palette.Sans));
            hideSub.Margin = new Thickness(0, 1, 0, 0);
            hideText.Children.Add(hideSub);
            list.Children.Add(CloseMenuItem(hideText, Palette.Accent, delegate
            {
                closeMenu.IsOpen = false;
                HideToTray();
            }));

            closeMenu.Child = card;
        }

        static Border CloseMenuItem(UIElement content, Color hoverAccent, Action onClick)
        {
            Border item = new Border();
            item.CornerRadius = new CornerRadius(6);
            item.Padding = new Thickness(10, 7, 12, 7);
            item.Cursor = Cursors.Hand;
            item.Background = Brushes.Transparent;
            item.Child = content;
            item.MouseEnter += delegate { item.Background = Palette.A(hoverAccent, 0.14); };
            item.MouseLeave += delegate { item.Background = Brushes.Transparent; };
            item.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (onClick != null) onClick();
            };
            return item;
        }

        void OpenCloseMenu(FrameworkElement anchor)
        {
            if (closeMenu == null) return;
            // a right-click while the menu is just closing must not reopen it straight away
            if ((DateTime.Now - closeMenuAt).TotalMilliseconds < 250) return;
            try
            {
                if (updatePopup != null) updatePopup.IsOpen = false;
                closeMenu.PlacementTarget = anchor;
                closeMenu.IsOpen = true;
            }
            catch { }
        }

        // ============================================================ auto-update UI

        void OnUpdateChanged()
        {
            try
            {
                if (Dispatcher != null) Dispatcher.BeginInvoke(new Action(RefreshUpdateUi));
            }
            catch { }
        }

        void CheckForUpdatesManually()
        {
            UpdateStatus cur = UpdateService.Snapshot();
            if (cur.Phase == UpdatePhase.Ready)
            {
                // clicking the version label always brings a hidden ("Remind me later") update back
                if (cur.Snoozed) { UpdateService.CancelSnooze(); OpenUpdatePanel(); }
                else ToggleUpdatePanel();
                return;
            }
            // a manual check also clears an earlier "Skip this version", so the skipped release is offered again
            UpdateService.CheckAndDownload(true);
        }

        void RestartForUpdate()
        {
            Diag.Log("ui.RestartForUpdate");
            if (!Program.RestartForUpdate())
            {
                engine.SetNotice("Could not start the updater \u2014 exit Optimizer and start it again");
                RefreshUi();
            }
        }

        public void OpenUpdateHistoryDialog()
        {
            UpdateHistoryDialog dlg = new UpdateHistoryDialog();
            dlg.Owner = this;
            dlg.ShowDialog();
            RefreshUi();
        }

        // ---- "What's new" panel: a flyout under the update pill with the release notes from the feed

        void BuildUpdatePopup()
        {
            updatePopup = new Popup();
            updatePopup.PlacementTarget = updatePill;
            updatePopup.Placement = PlacementMode.Bottom;
            updatePopup.AllowsTransparency = true;
            updatePopup.StaysOpen = false;
            updatePopup.PopupAnimation = PopupAnimation.None;
            updatePopup.VerticalOffset = 6;
            // StaysOpen=false closes the popup on the press that lands on the pill; remember when so the
            // matching release does not instantly reopen it.
            updatePopup.Closed += delegate { updatePanelClosedAt = DateTime.UtcNow; };

            Border card = new Border();
            card.Width = UpdateCardWidth;
            card.Margin = new Thickness(UpdateCardInset);
            card.CornerRadius = new CornerRadius(8);
            card.Background = Palette.B(Palette.Card);
            card.BorderBrush = Palette.B(Palette.Line);
            card.BorderThickness = new Thickness(1);
            DropShadowEffect shadow = new DropShadowEffect();
            shadow.BlurRadius = 26; shadow.ShadowDepth = 6; shadow.Direction = 270; shadow.Opacity = 0.55; shadow.Color = Colors.Black;
            card.Effect = shadow;

            StackPanel sp = new StackPanel();
            sp.Margin = new Thickness(18, 14, 18, 14);
            card.Child = sp;

            TextBlock eyebrow = Ui.Txt("What's new", 12, Palette.Muted, FontWeights.Normal, Palette.Sans);
            sp.Children.Add(eyebrow);

            updatePanelTitle = Ui.Txt("Optimizer update", 17, Palette.Ink, FontWeights.SemiBold, Palette.Sans);
            updatePanelTitle.Margin = new Thickness(0, 3, 0, 0);
            updatePanelTitle.TextTrimming = TextTrimming.CharacterEllipsis;
            sp.Children.Add(updatePanelTitle);

            Border rule = new Border();
            rule.Height = 1;
            rule.Background = Palette.B(Palette.Line);
            rule.Margin = new Thickness(0, 12, 0, 0);
            sp.Children.Add(rule);

            ScrollViewer scroll = new ScrollViewer();
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroll.MaxHeight = 210;
            scroll.Margin = new Thickness(0, 10, 0, 0);
            sp.Children.Add(scroll);

            updatePanelNotes = new TextBlock();
            updatePanelNotes.FontFamily = Palette.Sans;
            updatePanelNotes.FontSize = 13;
            updatePanelNotes.Foreground = Palette.B(Palette.Ink);
            updatePanelNotes.TextWrapping = TextWrapping.Wrap;
            updatePanelNotes.LineHeight = 19;
            updatePanelNotes.Margin = new Thickness(0, 0, 10, 0);
            scroll.Content = updatePanelNotes;

            StackPanel actions = new StackPanel();
            actions.Orientation = Orientation.Horizontal;
            actions.Margin = new Thickness(0, 14, 0, 0);
            sp.Children.Add(actions);

            updatePanelRestart = new GlassButton("Restart & update", true, Palette.Accent, 30);
            updatePanelRestart.Padding = new Thickness(10, 0, 10, 0);
            updatePanelRestart.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(updatePanelRestart, "Restart Optimizer now on the new version");
            updatePanelRestart.Clicked += delegate { updatePopup.IsOpen = false; RestartForUpdate(); };
            actions.Children.Add(updatePanelRestart);

            GlassButton later = new GlassButton("Remind me later", false, Palette.Accent, 30);
            later.Padding = new Thickness(9, 0, 9, 0);
            later.Margin = new Thickness(6, 0, 0, 0);
            later.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(later, "Hide this update for 24 hours \u2014 it stays downloaded and is not installed when you exit");
            later.Clicked += delegate
            {
                updatePopup.IsOpen = false;
                UpdateService.RemindLater(24);
            };
            actions.Children.Add(later);

            GlassButton skip = new GlassButton("Skip this version", false, Palette.Accent, 30);
            skip.Padding = new Thickness(9, 0, 9, 0);
            skip.Margin = new Thickness(6, 0, 0, 0);
            skip.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(skip, "Don't offer this version again \u2014 a newer release is still offered, and checking for updates by hand finds it again");
            skip.Clicked += delegate
            {
                updatePopup.IsOpen = false;
                UpdateService.SkipThisVersion();
            };
            actions.Children.Add(skip);

            Grid foot = new Grid();
            foot.Margin = new Thickness(0, 12, 0, 0);
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(foot);

            TextBlock historyLink = Ui.Txt("Update history", 12, Palette.Accent, FontWeights.SemiBold, Palette.Sans);
            historyLink.HorizontalAlignment = HorizontalAlignment.Left;
            historyLink.VerticalAlignment = VerticalAlignment.Center;
            historyLink.Cursor = Cursors.Hand;
            historyLink.Background = Brushes.Transparent;
            historyLink.MouseEnter += delegate { historyLink.Foreground = Palette.B(Palette.Ink); };
            historyLink.MouseLeave += delegate { historyLink.Foreground = Palette.B(Palette.Accent); };
            historyLink.MouseLeftButtonUp += delegate { updatePopup.IsOpen = false; OpenUpdateHistoryDialog(); };
            foot.Children.Add(historyLink);

            updatePanelVersions = Ui.Mono("", 11, Palette.Muted, FontWeights.Normal);
            updatePanelVersions.VerticalAlignment = VerticalAlignment.Center;
            foot.Children.Add(updatePanelVersions);
            Grid.SetColumn(updatePanelVersions, 1);

            updatePopup.Child = card;
        }

        void ToggleUpdatePanel()
        {
            if (updatePopup == null) return;
            if (updatePopup.IsOpen) { updatePopup.IsOpen = false; return; }
            if ((DateTime.UtcNow - updatePanelClosedAt).TotalMilliseconds < 250) return;
            OpenUpdatePanel();
        }

        void OpenUpdatePanel()
        {
            if (updatePopup == null || updatePill == null) return;
            UpdateStatus st = UpdateService.Snapshot();
            if (st.Phase != UpdatePhase.Ready || st.Snoozed) return;
            string ver = st.LatestVersion ?? "";
            updatePanelTitle.Text = "Optimizer v" + ver + " is ready";
            string notes = st.Notes ?? "";
            updatePanelNotes.Text = notes.Length > 0
                ? notes
                : "This release came without notes. The update is already downloaded and verified \u2014 restart Optimizer to start using it.";
            updatePanelRestart.SetAccent(Palette.Accent);
            updatePanelVersions.Text = "v" + UpdateService.CurrentVersionText + "  \u2192  v" + ver;
            // line the card's right edge up with the pill's right edge: PlacementMode.Bottom lines the popup's
            // left edge up with the pill's left edge, and the popup is 18px (shadow margin) wider than the card
            double pillWidth = updatePill.ActualWidth > 0 ? updatePill.ActualWidth : 340;
            updatePopup.HorizontalOffset = pillWidth - UpdateCardWidth - UpdateCardInset;
            updatePopup.IsOpen = true;
        }

        /// <summary>Paints the header update pill from the UpdateService state.</summary>
        void RefreshUpdateUi()
        {
            if (updatePill == null) return;
            UpdateStatus st = UpdateService.Snapshot();
            string msg = "";
            Color tone = Palette.Muted;
            bool showBtn = false;
            bool showWhat = false;
            bool visible = true;

            switch (st.Phase)
            {
                case UpdatePhase.Checking:
                    if (!st.Manual) visible = false;
                    else { msg = "Checking for updates\u2026"; tone = Palette.Muted; }
                    break;
                case UpdatePhase.Downloading:
                    msg = "Downloading v" + st.LatestVersion + " \u00B7 " + st.Progress + "%";
                    tone = Palette.Amber;
                    break;
                case UpdatePhase.Ready:
                    if (st.Snoozed)
                    {
                        visible = false; // "Remind me later": still ready, just out of sight until the snooze ends
                    }
                    else
                    {
                        msg = "Update v" + st.LatestVersion + " ready";
                        tone = Palette.Accent;
                        showBtn = true;
                        showWhat = true;
                    }
                    break;
                case UpdatePhase.UpToDate:
                    msg = "Up to date \u00B7 v" + UpdateService.CurrentVersionText;
                    tone = Palette.Green;
                    break;
                case UpdatePhase.Failed:
                    msg = string.IsNullOrEmpty(st.Message) ? "Update check failed" : st.Message;
                    tone = Palette.Danger;
                    break;
                default:
                    visible = false;
                    break;
            }

            bool transient = st.Phase == UpdatePhase.UpToDate || st.Phase == UpdatePhase.Failed;
            if (transient)
            {
                if (updateTransientAt == DateTime.MinValue) updateTransientAt = DateTime.Now;
            }
            else
            {
                updateTransientAt = DateTime.MinValue;
            }

            if (!visible)
            {
                if (updatePopup != null && updatePopup.IsOpen) updatePopup.IsOpen = false;
                updatePill.Visibility = Visibility.Collapsed;
                return;
            }

            updatePill.Visibility = Visibility.Visible;
            updatePillText.Text = msg;
            updatePillText.Foreground = Palette.B(tone);
            updatePill.Background = Palette.A(tone, 0.10);
            updatePill.BorderBrush = Palette.A(tone, 0.36);
            updatePill.Padding = new Thickness(9, 0, showBtn ? 3 : 9, 0);
            updateDot.Fill = Palette.B(tone);
            updateWhatLink.Visibility = showWhat ? Visibility.Visible : Visibility.Collapsed;
            updateWhatLink.Foreground = Palette.B(tone);
            updatePill.Cursor = showWhat ? Cursors.Hand : null;
            updateBtn.Visibility = showBtn ? Visibility.Visible : Visibility.Collapsed;
            if (showWhat) ToolTipService.SetToolTip(updatePill, "Click to see what's new in v" + st.LatestVersion + " \u2014 restart now, remind me later, or skip this version");
            else ToolTipService.SetToolTip(updatePill, string.IsNullOrEmpty(st.Message) ? msg : st.Message);
        }

        // ============================================================ lifecycle

        void OnLoaded(object sender, RoutedEventArgs e)
        {
            // hook the window for the global hotkey and register it if it is switched on
            try
            {
                if (!hotkeyHooked)
                {
                    hwnd = new WindowInteropHelper(this).Handle;
                    HwndSource src = HwndSource.FromHwnd(hwnd);
                    if (src != null) src.AddHook(WndProc);
                    hotkeyHooked = true;
                }
                ApplyHotkeySetting();
            }
            catch (Exception ex) { CrashLog.Write("hotkey hook", ex); }
            // show the start page (Built pages are all collapsed until one is picked)
            ShowPage(currentPage, false);
            // apply the saved profile in the background (never blocks the first frame)
            RunEngine(settings.Enabled ? "Applying profile\u2026" : null, null);
            RefreshUi();
            StartTempRead();
            StartGpuSample();
        }

        void StartTempRead()
        {
            if (tempTask != null && !tempTask.IsCompleted) return;
            tempTask = Task.Factory.StartNew(delegate
            {
                double t;
                try { t = tempReader.Read(); }
                catch { t = double.NaN; }
                return t;
            });
        }

        void StartGpuSample()
        {
            if (gpuTask != null && !gpuTask.IsCompleted) return;
            gpuStamp = DateTime.Now;
            gpuTask = Task.Run(delegate
            {
                try { gpuReader.Sample(); } catch { }
            });
        }

        void OnTick(object sender, EventArgs e)
        {
            tickCount++;
            try
            {
                telemetry.Sample();

                // temperature sample arrives from the background reader
                if (tempTask != null && tempTask.IsCompleted)
                {
                    try
                    {
                        double t = tempTask.Result;
                        hasLatestTemp = !double.IsNaN(t);
                        latestTemp = t;
                        tempStamp = DateTime.Now;
                        if (double.IsNaN(t)) tempAccessDenied = tempReader.AccessDenied;
                    }
                    catch { }
                    tempTask = null;
                }
                // refresh every ~3 s, or sooner while the sensor is still unknown
                bool stale = (DateTime.Now - tempStamp).TotalSeconds >= 3;
                if (tempTask == null && (stale || (!hasLatestTemp && tickCount % 2 == 0)) && tickCount > 1)
                {
                    // don't hammer WMI when no sensor exists: retry every 15 s in that case
                    if (hasLatestTemp || tickCount % 15 == 0 || tickCount <= 3) StartTempRead();
                }

                // GPU sample arrives from the background reader (new sample every ~2 s)
                if (gpuTask != null && gpuTask.IsCompleted)
                {
                    try { gpuTask.Wait(0); } catch { }
                    gpuTask = null;
                    gpuUtil = gpuReader.UtilPercent;
                    gpuTemp = gpuReader.TempC;
                    gpuUtilSource = gpuReader.UtilSource ?? "";
                    gpuTempSource = gpuReader.TempSource ?? "";
                }
                if (gpuTask == null && (DateTime.Now - gpuStamp).TotalSeconds >= 2) StartGpuSample();
                gpuUtilRing.Push(gpuUtil);
                gpuTempRing.Push(gpuTemp);

                // 60-second history for the sparklines, peak temperature for today, and memory history
                history.Push(telemetry.CpuPercent, hasLatestTemp ? latestTemp : double.NaN, hasLatestTemp);
                if (hasLatestTemp) TelemetryLog.NoteTemp(latestTemp, DateTime.Now);
                for (int i = 0; i < sparkMem.Length - 1; i++) sparkMem[i] = sparkMem[i + 1];
                sparkMem[sparkMem.Length - 1] = telemetry.MemPercent;
                lastTickAt = DateTime.Now;

                engine.UpdateThermal(latestTemp, hasLatestTemp, telemetry.CpuPercent);

                // RAM SAVER auto mode: free memory once use reaches the threshold (with a cooldown)
                if (settings.RamSaverAuto && !ramBusy)
                {
                    double sinceSec = ramLastAuto == DateTime.MinValue ? 99999.0 : (DateTime.Now - ramLastAuto).TotalSeconds;
                    if (RamSaver.ShouldAutoFree(telemetry.MemPercent, settings.RamSaverAuto, settings.RamSaverThreshold, sinceSec))
                        TriggerRamFree(true);
                }

                // crash guard: one health reading per second (CPU, memory, commit, temperature)
                CrashGuardSample sample = new CrashGuardSample();
                sample.Time = DateTime.Now;
                sample.CpuPercent = telemetry.CpuPercent;
                sample.MemPercent = telemetry.MemPercent;
                sample.MemUsed = telemetry.MemUsed;
                sample.MemTotal = telemetry.MemTotal;
                sample.CommitUsed = telemetry.CommitUsed;
                sample.CommitTotal = telemetry.CommitTotal;
                sample.TempC = hasLatestTemp ? latestTemp : double.NaN;
                engine.ObserveSystem(sample);

                engine.TickForeground();
                EvaluateAutoRules();
                RefreshUi();

                if (lastState != null && lastState.CrashIncidentCount > lastIncidentCount)
                {
                    lastIncidentCount = lastState.CrashIncidentCount;
                    if (settings.Notifications)
                        Program.ShowTrayTip("Crash guard stepped in",
                            "Optimizer lowered everything and saved a repair-shop report. Open it from Logs.");
                }

                // a "Remind me later" snooze that ran out brings the update pill back
                UpdateService.CheckSnooze();

                // transient update messages ("up to date", "check failed") fade away after a few seconds
                UpdateStatus ust = UpdateService.Snapshot();
                if ((ust.Phase == UpdatePhase.UpToDate || ust.Phase == UpdatePhase.Failed)
                    && updateTransientAt != DateTime.MinValue && (DateTime.Now - updateTransientAt).TotalSeconds > 6)
                {
                    UpdateService.DismissMessage();
                }
            }
            catch (Exception ex)
            {
                // a UI tick must never crash the app
                CrashLog.Write("UI tick", ex);
            }
        }

        void HideToTray()
        {
            Diag.Log("ui.HideToTray");
            Hide();
            if (settings.FirstRun)
            {
                settings.FirstRun = false;
                settings.Save();
                if (settings.Notifications)
                    Program.ShowTrayTip("Optimizer is still boosting in the background", "Double-click the tray icon to reopen. Right-click it to exit.");
            }
        }

        public void ShowFromTray()
        {
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            Topmost = true; Topmost = false;
            Focus();
        }

        void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            if (allowClose) return;
            e.Cancel = true;
            if (settings.MinimizeToTray) HideToTray();
            else Program.ExitApp();
        }

        /// <summary>Called right before the app really exits.</summary>
        public void PrepareExit()
        {
            allowClose = true;
            try { if (timer != null) timer.Stop(); } catch { }
            try { if (uiTimer != null) uiTimer.Stop(); } catch { }
            try { if (updatePopup != null) updatePopup.IsOpen = false; } catch { }
            try { if (closeMenu != null) closeMenu.IsOpen = false; } catch { }
            try { UpdateService.Changed -= OnUpdateChanged; } catch { }
            UnhookHotkey();
        }

        void UnhookHotkey()
        {
            try
            {
                Hotkeys.Unregister(hwnd);
                if (hotkeyHooked && hwnd != IntPtr.Zero)
                {
                    HwndSource src = HwndSource.FromHwnd(hwnd);
                    if (src != null) src.RemoveHook(WndProc);
                }
            }
            catch { }
            hotkeyHooked = false;
        }

        // ============================================================ 1.6.0: auto rules + hotkey

        /// <summary>Applies side effects after a settings change and returns a hotkey status line.</summary>
        string NotifySettingsChanged()
        {
            autoRuleEvaluated = false;
            autoRuleKey = "";
            string status = ApplyHotkeySetting();
            RefreshUi();
            Program.UpdateTray();
            return status;
        }

        /// <summary>
        /// Registers (or drops) the global hotkey to match the settings. Smart about the key: an empty or
        /// unsafe choice is replaced by the first free key; a key another app already owns switches the
        /// hotkey off and reports why. Returns "" on success or the message to show the user.
        /// </summary>
        string ApplyHotkeySetting()
        {
            if (!hotkeyHooked || hwnd == IntPtr.Zero) return "";
            Hotkeys.Unregister(hwnd);
            if (!settings.HotkeyEnabled) return "";
            int vk = settings.HotkeyKey;
            if (vk <= 0 || !Hotkeys.IsSafeKey(vk))
            {
                vk = Hotkeys.PickFreeKey(hwnd);
                if (vk <= 0)
                {
                    settings.HotkeyEnabled = false;
                    settings.Save();
                    return "No free key found \u2014 every candidate is taken by another app.";
                }
                settings.HotkeyKey = vk;
                settings.Save();
                Hotkeys.ResetRepeat();
                return "";
            }
            if (Hotkeys.TryRegister(hwnd, vk))
            {
                Hotkeys.ResetRepeat();
                return "";
            }
            Hotkeys.Unregister(hwnd);
            settings.HotkeyEnabled = false;
            settings.Save();
            return Hotkeys.KeyName(vk) + " is already taken by another app \u2014 pick another one.";
        }

        IntPtr WndProc(IntPtr hwndSrc, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Hotkeys.WmHotkey)
            {
                Diag.Log("hotkey.WndProc wParam=" + wParam.ToInt64());
            }
            if (msg == Hotkeys.WmHotkey && wParam.ToInt32() == Hotkeys.Id)
            {
                handled = true;
                try { OnHotkeyPressed(); }
                catch (Exception ex) { CrashLog.Write("hotkey", ex); }
            }
            return IntPtr.Zero;
        }

        void OnHotkeyPressed()
        {
            if (!settings.HotkeyEnabled) return;
            // holding a key repeats WM_HOTKEY: act on the first press only
            long nowMs = DateTime.Now.Ticks / TimeSpan.TicksPerMillisecond;
            bool repeat = Hotkeys.IsRepeat(nowMs);
            // the Win32 foreground window is the reliable check (WPF's IsActive can stay true after focus moved away)
            bool ours = Hotkeys.IsForegroundOwnedByUs();
            Diag.Log("hotkey.fire repeat=" + repeat + " fgOurs=" + ours + " busy=" + busy);
            if (repeat) return;
            // never fire while Optimizer's own window (or one of its dialogs) is in front
            if (ours) return;

            string key = Hotkeys.KeyName(settings.HotkeyKey);
            string action = Hotkeys.CleanAction(settings.HotkeyAction);
            if (action == Hotkeys.ActionWindow)
            {
                if (IsVisible) HideToTray();
                else ShowFromTray();
                return;
            }
            if (action == Hotkeys.ActionPreset)
            {
                List<Preset> all = new List<Preset>();
                all.AddRange(PresetStore.BuiltIns());
                all.AddRange(customPresets);
                if (all.Count == 0) return;
                int idx = -1;
                for (int i = 0; i < all.Count; i++)
                    if (selectedPresetName != null && string.Equals(all[i].Name, selectedPresetName, StringComparison.OrdinalIgnoreCase)) { idx = i; break; }
                Preset next = all[(idx + 1) % all.Count];
                selectedPresetName = next.Name;
                selectedPresetKey = next.Key;
                string presetNote = "Hotkey " + key + " \u00B7 " + next.Name + " preset";
                RunEngine("Hotkey \u00B7 applying " + next.Name + " preset\u2026", delegate
                {
                    engine.ApplyPreset(next);
                    engine.SetNotice(presetNote);
                });
                return;
            }
            bool target = !engine.GetState().Enabled;
            string note = "Hotkey " + key + " \u00B7 " + (target ? "boost on" : "boost paused");
            RunEngine(target ? "Hotkey \u00B7 boosting\u2026" : "Hotkey \u00B7 restoring Windows settings\u2026", delegate
            {
                engine.SetEnabled(target);
                engine.SetNotice(note);
            });
        }

        /// <summary>
        /// Follows the auto rules: when the power source or the clock puts us in a different rule,
        /// the matching preset is applied once. Manual clicks stay until the rule result changes.
        /// </summary>
        void EvaluateAutoRules()
        {
            if (settings == null || !settings.AutoRules)
            {
                autoRuleEvaluated = false;
                autoRuleKey = "";
                return;
            }
            BoostState st = engine.GetState();
            if (st.CrashGuardActive)
            {
                // the crash guard is in charge; re-evaluate once it calms down
                autoRuleEvaluated = false;
                return;
            }
            if (st.Enabled && !string.IsNullOrEmpty(st.ActiveProfilePreset))
            {
                // an app profile is in charge of this foreground app; re-evaluate when it ends
                autoRuleEvaluated = false;
                return;
            }
            bool onBattery;
            try { onBattery = System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Offline; }
            catch { onBattery = false; }
            string reason;
            string name = AutoRules.ActivePreset(settings, onBattery, DateTime.Now, out reason);
            string key = string.IsNullOrEmpty(name) ? "" : (reason + "|" + name).ToLowerInvariant();
            if (autoRuleEvaluated && key == autoRuleKey) return;
            if (string.IsNullOrEmpty(name))
            {
                autoRuleEvaluated = true;
                autoRuleKey = "";
                return;
            }
            Preset p = AppProfileStore.Resolve(name, customPresets);
            if (p == null)
            {
                autoRuleEvaluated = true;
                autoRuleKey = key;
                return;
            }
            if (busy) return; // an engine job is running: try again on the next tick
            autoRuleEvaluated = true;
            autoRuleKey = key;

            // already on exactly this preset: nothing to re-apply, only remember the choice
            if (st.Enabled && st.Turbo == (p.Mode == "turbo") && st.ThermalGuard == p.ThermalGuard && st.ThermalLimit == PresetStore.ClampLimit(p.ThermalLimit)
                && st.GameTweaks == p.GameTweaks && st.BoostForeground == p.BoostForeground)
            {
                selectedPresetName = p.Name;
                selectedPresetKey = p.Key;
                return;
            }

            string note = "Auto rule \u00B7 " + reason + " \u2192 " + p.Name;
            selectedPresetName = p.Name;
            selectedPresetKey = p.Key;
            RunEngine("Applying " + p.Name + " preset\u2026", delegate
            {
                engine.ApplyPreset(p);
                engine.SetNotice(note);
            });
        }

        public bool IsBusy { get { return busy; } }

        // ============================================================ actions

        public void ToggleMasterFromTray()
        {
            bool target = !engine.GetState().Enabled;
            RunEngine(target ? "Boosting\u2026" : "Restoring Windows settings\u2026", delegate { engine.SetEnabled(target); });
        }

        public void SetModeFromTray(bool turbo)
        {
            RunEngine(turbo ? "Switching to Turbo profile\u2026" : "Switching to Safe profile\u2026", delegate { engine.SetMode(turbo ? "turbo" : "safe"); });
        }

        public void RestoreDefaultsFromTray()
        {
            RestoreDefaultsAction();
        }

        void RestoreDefaultsAction()
        {
            RunEngine("Restoring Windows defaults\u2026", delegate { engine.RestoreDefaults(); });
        }

        void RunEngine(string label, Action work)
        {
            Diag.Log("ui.RunEngine label=" + label + " work=" + (work != null) + " busy=" + busy);
            if (work == null)
            {
                // initial apply on the UI thread is fine: the window is not interactive yet,
                // but run it in the background anyway so the first paint stays instant
                Task.Run(delegate
                {
                    try { engine.SetEnabled(engine.Settings.Enabled); } catch { }
                    Dispatcher.BeginInvoke(new Action(delegate { Program.UpdateTray(); RefreshUi(); }));
                });
                return;
            }
            if (busy) return;
            busy = true;
            busyLabel = label;
            RefreshUi();
            Task.Run(delegate
            {
                try { work(); } catch (Exception ex) { CrashLog.Write("engine work (" + label + ")", ex); }
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    busy = false;
                    busyLabel = null;
                    Program.UpdateTray();
                    RefreshUi();
                }));
            });
        }

        // ============================================================ refresh

        void RefreshUi()
        {
            BoostState st = engine.GetState();
            lastState = st;
            bool turbo = st.Turbo;
            curAccent = Palette.Accent;
            curAccentDeep = Palette.AccentDeep;

            // ---- top-level admin banner
            if (adminBanner != null)
                adminBanner.Visibility = st.Admin ? Visibility.Collapsed : Visibility.Visible;

            // ---- header status badge: the one status readout
            Color badgeTone;
            string badgeText;
            if (st.CrashGuardActive) { badgeTone = Palette.Danger; badgeText = "Crash guard active"; }
            else if (!st.Enabled) { badgeTone = Palette.Dim; badgeText = st.ActiveProfilePreset == PresetStore.OffName ? "Paused by profile" : "Paused"; }
            else if (st.ThermalThrottled || st.ThermalHot) { badgeTone = Palette.Amber; badgeText = "Active \u00B7 Cooling"; }
            else { badgeTone = Palette.Green; badgeText = "Active"; }
            statusBadge.Background = Palette.A(badgeTone, 0.13);
            statusBadge.BorderBrush = Palette.A(badgeTone, 0.38);
            statusBadgeDot.Fill = Palette.B(badgeTone);
            statusBadgeText.Text = badgeText;
            statusBadgeText.Foreground = Palette.B(badgeTone);

            RefreshDashboardUi(st);
            if (currentPage == "logs") RefreshLogsPage();
            else if (currentPage == "presets") PaintPresetTiles(st);
            else if (currentPage == "profiles") RefreshProfilesLive(st);
            else if (currentPage == "settings") RefreshSettingsLive(st);

            RefreshUpdateUi();

            lastTurboShown = turbo;
            firstRefresh = false;
        }

        static void SetFill(Border track, Border fill, double frac)
        {
            double w = track.ActualWidth;
            if (w <= 0) return; // not laid out yet: the next tick will size it
            double target = Math.Round(w * Math.Max(0, Math.Min(1, frac)));
            if (Math.Abs(fill.Width - target) > 0.5)
            {
                if (!Theme.Animations)
                {
                    fill.BeginAnimation(FrameworkElement.WidthProperty, null);
                    fill.Width = target;
                    return;
                }
                DoubleAnimation da = new DoubleAnimation(target, TimeSpan.FromMilliseconds(320));
                da.EasingFunction = new CubicEase() { EasingMode = EasingMode.EaseOut };
                fill.BeginAnimation(FrameworkElement.WidthProperty, da);
            }
        }
    }
}
