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
    /// Main window: a flat, native-looking Windows utility with a left sidebar
    /// (Dashboard / Presets / App profiles / Logs / Settings). All UI is built in code.
    /// </summary>
    public sealed class MainWindow : Window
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
        UIElement dashboardPage, presetsPage, logsPage;

        // ---- header
        Border updatePill, statusBadge;
        Ellipse updateDot, statusBadgeDot;
        TextBlock updatePillText, updateWhatLink, statusBadgeText, versionLink;
        GlassButton updateBtn;
        Border titleCloseBtn;

        // ---- dashboard: master control
        ModeSegment modeSeg;
        ToggleSwitch masterSwitch, thermalSwitch, gameSwitch, fgSwitch, crashSwitch, ramSwitch;
        GlassButton restoreBtn, reportsBtn, ramBtn;
        TextBlock masterTitle, masterStatus, lastAppliedText, noticeText, activePresetText;

        // ---- dashboard: thermal guard card (the one place with the toggle + threshold)
        TextBlock tempValue, tempStatus, tempLimitText, tempNoteText;

        // ---- dashboard: telemetry + active app
        TextBlock cpuValue, memValue, tempMetricValue, cpuSubBlock, tempSubBlock, memSubBlock;
        TextBlock fgName, fgPriority, fgChipText;
        Border fgChip;

        // ---- dashboard: system tweaks
        TextBlock valPower, valTimer;

        // ---- presets page
        StackPanel presetList;
        readonly List<PresetRow> presetRows = new List<PresetRow>();

        // ---- logs page
        StackPanel logList;
        TextBlock peakTempText, logEmptyText;
        int logShownCount = -1;
        long logShownSeq = -1;

        // ---- 1.6.0: auto rules + global hotkey + close-button menu
        bool autoRuleEvaluated;
        string autoRuleKey = "";
        IntPtr hwnd;
        bool hotkeyHooked;
        Popup closeMenu;
        DateTime closeMenuAt = DateTime.MinValue;
        BoostState lastState;
        int lastIncidentCount;
        int reportsLabelCount = -1;

        // ---- 1.7.0: 60-second telemetry history and sparklines
        readonly TelemetryHistory history = new TelemetryHistory();
        readonly double[] sparkCpu = new double[TelemetryHistory.WindowSeconds];
        readonly double[] sparkTemp = new double[TelemetryHistory.WindowSeconds];
        readonly double[] sparkMem = new double[TelemetryHistory.WindowSeconds];
        Sparkline cpuSpark, tempSpark, memSpark;

        // ---- RAM saver
        TextBlock ramSub, ramFreedText, ramAutoLabel;
        Border ramTrack, ramFill;
        bool ramBusy;
        long ramFreedLast;
        DateTime ramFreedAt = DateTime.MinValue;
        DateTime ramLastAuto = DateTime.MinValue;
        int ramTrimmedTotal;
        DateTime lastTickAt = DateTime.MinValue;

        DispatcherTimer timer;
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
        double cpuPct, memPct;

        // presets
        readonly List<Preset> customPresets;
        string selectedPresetName;
        string selectedPresetKey;

        // auto-update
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

        sealed class PresetRow
        {
            public Preset Preset;
            public Border Root, TagBox;
            public TextBlock Name, Summary, Tag;
            public bool active, hover;

            public void Paint()
            {
                if (active) Root.Background = Palette.A(Palette.Accent, 0.11);
                else if (hover) Root.Background = Palette.B(Palette.Raise);
                else Root.Background = Brushes.Transparent;
                TagBox.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                Name.Foreground = Palette.B(active ? Colors.White : Palette.Ink);
            }
        }

        // ============================================================ construction

        public MainWindow(BoostEngine engine, Settings settings)
        {
            this.engine = engine;
            this.settings = settings;
            customPresets = PresetStore.LoadCustom();
            // per-app profiles resolve their preset names against built-ins + the user's presets
            engine.SetPresetResolver(delegate(string name) { return AppProfileStore.Resolve(name, customPresets); });

            Title = "Optimizer";
            Width = 1120;
            Height = 728;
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

            BuildUi();
            BuildUpdatePopup();
            BuildCloseMenu();

            Closing += OnClosing;
            Loaded += OnLoaded;
            UpdateService.Changed += OnUpdateChanged;
            RefreshUpdateUi();
            Diag.Log("MainWindow constructed");

            timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromMilliseconds(1000);
            timer.Tick += OnTick;
            timer.Start();
        }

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
            shadow.BlurRadius = 24; shadow.ShadowDepth = 0; shadow.Opacity = 0.5; shadow.Color = Colors.Black;
            shell.Effect = shadow;
            outer.Children.Add(shell);

            Grid root = new Grid();
            shell.Child = root;
            root.SizeChanged += delegate
            {
                if (root.ActualWidth > 0 && root.ActualHeight > 0)
                    root.Clip = new RectangleGeometry(new Rect(0, 0, root.ActualWidth, root.ActualHeight), 8, 8);
            };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(208) });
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
            main.Margin = new Thickness(24, 14, 24, 16);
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
            pageHost.Margin = new Thickness(0, 14, 0, 0);
            main.Children.Add(pageHost);
            Grid.SetRow(pageHost, 2);

            dashboardPage = BuildDashboard();
            presetsPage = BuildPresetsPage();
            logsPage = BuildLogsPage();
            presetsPage.Visibility = Visibility.Collapsed;
            logsPage.Visibility = Visibility.Collapsed;
            pageHost.Children.Add(dashboardPage);
            pageHost.Children.Add(presetsPage);
            pageHost.Children.Add(logsPage);

            PaintNav();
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
            brand.Height = 40;
            brand.Margin = new Thickness(14, 12, 10, 8);
            brand.Background = Brushes.Transparent;
            brand.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            brand.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Image logo = new Image();
            logo.Width = 22; logo.Height = 22;
            logo.Source = Program.WindowIconBitmap;
            RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
            logo.VerticalAlignment = VerticalAlignment.Center;
            brand.Children.Add(logo);
            TextBlock word = Ui.Txt("Optimizer", 15, Palette.Ink, FontWeights.SemiBold, Palette.Sans);
            word.Margin = new Thickness(9, 0, 0, 0);
            brand.Children.Add(word);
            Grid.SetColumn(word, 1);
            Ui.WireDrag(this, brand);
            g.Children.Add(brand);

            // navigation
            StackPanel nav = new StackPanel();
            nav.Margin = new Thickness(8, 6, 8, 0);
            g.Children.Add(nav);
            Grid.SetRow(nav, 1);
            nav.Children.Add(BuildNavItem("dashboard", "\uE80F", "Dashboard"));
            nav.Children.Add(BuildNavItem("presets", "\uE734", "Presets"));
            nav.Children.Add(BuildNavItem("profiles", "\uE71D", "App profiles"));
            nav.Children.Add(BuildNavItem("logs", "\uE81C", "Logs"));
            nav.Children.Add(BuildNavItem("settings", "\uE713", "Settings"));

            // bottom: restore action + version / update link + close hint
            StackPanel bottom = new StackPanel();
            bottom.Margin = new Thickness(12, 0, 12, 12);
            g.Children.Add(bottom);
            Grid.SetRow(bottom, 2);

            restoreBtn = new GlassButton("Restore Windows defaults", false, Palette.Accent, 32);
            restoreBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            ToolTipService.SetToolTip(restoreBtn, "Undo every change Optimizer made and pause boosting");
            restoreBtn.Clicked += delegate
            {
                RunEngine("Restoring Windows defaults\u2026", delegate { engine.RestoreDefaults(); });
            };
            bottom.Children.Add(restoreBtn);

            versionLink = Ui.Txt("v" + UpdateService.CurrentVersionText + " \u00B7 Check for updates", 12, Palette.Muted, FontWeights.Normal, Palette.Sans);
            versionLink.Margin = new Thickness(2, 12, 0, 0);
            versionLink.HorizontalAlignment = HorizontalAlignment.Left;
            versionLink.Cursor = Cursors.Hand;
            versionLink.Background = Brushes.Transparent;
            ToolTipService.SetToolTip(versionLink, "Optimizer v" + UpdateService.CurrentVersionText + " \u00B7 click to check for updates \u00B7 right-click for update history");
            versionLink.MouseEnter += delegate { versionLink.Foreground = Palette.B(Palette.Ink); };
            versionLink.MouseLeave += delegate { versionLink.Foreground = Palette.B(Palette.Muted); };
            versionLink.MouseLeftButtonUp += delegate { CheckForUpdatesManually(); };
            versionLink.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; OpenUpdateHistoryDialog(); };
            bottom.Children.Add(versionLink);

            TextBlock hint = Ui.Wrap(Ui.Txt("\u2715 hides to the tray \u2014 boosting keeps running. Right-click \u2715 to exit.", 11, Palette.Dim, FontWeights.Normal, Palette.Sans));
            hint.Margin = new Thickness(2, 8, 0, 0);
            bottom.Children.Add(hint);

            return g;
        }

        Border BuildNavItem(string key, string glyph, string text)
        {
            NavEntry e = new NavEntry();
            e.Key = key;

            Border item = new Border();
            item.Height = 36;
            item.CornerRadius = new CornerRadius(6);
            item.Cursor = Cursors.Hand;
            item.Background = Brushes.Transparent;
            item.Margin = new Thickness(0, 0, 0, 2);
            e.Root = item;

            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Border marker = new Border();
            marker.Width = 3; marker.Height = 16;
            marker.CornerRadius = new CornerRadius(1.5);
            marker.HorizontalAlignment = HorizontalAlignment.Left;
            marker.VerticalAlignment = VerticalAlignment.Center;
            marker.Background = Palette.B(Palette.Accent);
            marker.Visibility = Visibility.Collapsed;
            row.Children.Add(marker);
            e.Marker = marker;

            TextBlock icon = new TextBlock();
            icon.Text = glyph;
            icon.FontFamily = new FontFamily("Segoe MDL2 Assets");
            icon.FontSize = 14;
            icon.VerticalAlignment = VerticalAlignment.Center;
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            icon.IsHitTestVisible = false;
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
            item.MouseEnter += delegate { if (currentPage != key) item.Background = Palette.A(Colors.White, 0.04); };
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
                e.Root.Background = on ? Palette.B(Palette.Raise) : Brushes.Transparent;
                e.Marker.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                e.Icon.Foreground = Palette.B(on ? Palette.Accent : Palette.Muted);
                e.Label.Foreground = Palette.B(on ? Colors.White : Palette.Muted);
                e.Label.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }

        void Navigate(string key)
        {
            if (key == "profiles") { OpenProfilesDialog(); return; }
            if (key == "settings") { OpenSettingsDialog(); return; }
            if (key != "dashboard" && key != "presets" && key != "logs") return;
            Diag.Log("ui.Navigate " + key);
            currentPage = key;
            dashboardPage.Visibility = key == "dashboard" ? Visibility.Visible : Visibility.Collapsed;
            presetsPage.Visibility = key == "presets" ? Visibility.Visible : Visibility.Collapsed;
            logsPage.Visibility = key == "logs" ? Visibility.Visible : Visibility.Collapsed;
            if (key == "dashboard") { pageTitle.Text = "Dashboard"; pageSubtitle.Text = "Boost control, live load and memory at a glance."; }
            else if (key == "presets") { pageTitle.Text = "Presets"; pageSubtitle.Text = "Apply a ready-made profile or build your own."; }
            else { pageTitle.Text = "Logs"; pageSubtitle.Text = "Thermal guard history and crash reports."; }
            PaintNav();
            if (key == "logs") RefreshThrottleLog();
            if (key == "presets") PaintPresetRows(engine.GetState());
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
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel titles = new StackPanel();
            titles.VerticalAlignment = VerticalAlignment.Center;
            titles.Margin = new Thickness(0, 2, 0, 0);
            bar.Children.Add(titles);
            pageTitle = Ui.Txt("Dashboard", 20, Palette.Ink, FontWeights.SemiBold, Palette.Sans);
            pageTitle.Margin = new Thickness(0, 0, 0, 0);
            titles.Children.Add(pageTitle);
            pageSubtitle = Ui.Txt("Boost control, live load and memory at a glance.", 12, Palette.Muted, FontWeights.Normal, Palette.Sans);
            pageSubtitle.Margin = new Thickness(0, 1, 0, 0);
            titles.Children.Add(pageSubtitle);

            // update pill (hidden while there is nothing to say)
            updatePill = new Border();
            updatePill.CornerRadius = new CornerRadius(6);
            updatePill.Height = 26;
            updatePill.Padding = new Thickness(9, 0, 4, 0);
            updatePill.BorderThickness = new Thickness(1);
            updatePill.HorizontalAlignment = HorizontalAlignment.Right;
            updatePill.VerticalAlignment = VerticalAlignment.Center;
            updatePill.Margin = new Thickness(0, 2, 10, 0);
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
            statusBadge.Margin = new Thickness(0, 2, 12, 0);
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
            wins.Margin = new Thickness(0, 2, 0, 0);
            bar.Children.Add(wins);
            Grid.SetColumn(wins, 3);

            Border minBtn = TitleButton("\u2013", "Minimise \u2014 hides to the tray, boosting continues", false, delegate { HideToTray(); });
            minBtn.Name = "TitleMin";
            wins.Children.Add(minBtn);

            // left click hides to the tray like minimise; a right click opens the menu that really exits
            Border closeBtn = TitleButton("\u2715", "Hides to the tray \u2014 boosting continues. Right-click to exit Optimizer.", false, delegate { HideToTray(); });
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

            TextBlock icon = new TextBlock();
            icon.Text = "\uE946";
            icon.FontFamily = new FontFamily("Segoe MDL2 Assets");
            icon.FontSize = 13;
            icon.Foreground = Palette.B(Palette.Accent);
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
            b.Width = 28; b.Height = 28;
            b.CornerRadius = new CornerRadius(6);
            b.Cursor = Cursors.Hand;
            b.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(b, tip);
            TextBlock t = Ui.Txt(glyph, 12, Palette.Ink, FontWeights.Normal, Palette.Sans);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            t.Margin = new Thickness(0, 0, 0, 1);
            t.IsHitTestVisible = false;
            b.Child = t;

            bool hover = false, down = false;
            Action paint = delegate
            {
                if (danger && (hover || down)) b.Background = Palette.B(down ? Palette.Danger : Color.FromRgb(0xC9, 0x4F, 0x48));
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

        // ============================================================ dashboard page

        UIElement BuildDashboard()
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });

            StackPanel left = new StackPanel();
            g.Children.Add(left);
            StackPanel right = new StackPanel();
            g.Children.Add(right);
            Grid.SetColumn(right, 2);

            left.Children.Add(BuildMasterCard());
            left.Children.Add(BuildTelemetryCard());
            left.Children.Add(BuildRamCard());

            right.Children.Add(BuildSystemCard());
            right.Children.Add(BuildThermalCard());
            right.Children.Add(BuildActiveAppCard());
            return g;
        }

        // ---- master control: one place for on/off, Safe/Turbo and the active preset

        StackPanel BuildMasterCard()
        {
            GlassCard card = new GlassCard(16);
            StackPanel sp = new StackPanel();
            card.Child = sp;

            Grid row1 = new Grid();
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row1.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(row1);

            StackPanel tl = new StackPanel();
            tl.VerticalAlignment = VerticalAlignment.Center;
            row1.Children.Add(tl);
            masterTitle = Ui.Txt("Safe boost", 16, Palette.Ink, FontWeights.SemiBold, Palette.Sans);
            tl.Children.Add(masterTitle);
            masterStatus = Ui.Txt("", 12.5, Palette.Muted, FontWeights.Normal, Palette.Sans);
            masterStatus.Margin = new Thickness(0, 2, 0, 0);
            tl.Children.Add(masterStatus);

            masterSwitch = new ToggleSwitch(44, 24, Palette.Accent, Palette.AccentDeep);
            masterSwitch.HorizontalAlignment = HorizontalAlignment.Right;
            masterSwitch.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(masterSwitch, "Master switch. Turning it off restores every Windows setting Optimizer changed.");
            masterSwitch.Toggled += delegate(bool on)
            {
                RunEngine(on ? "Boosting\u2026" : "Restoring Windows settings\u2026", delegate { engine.SetEnabled(on); });
            };
            row1.Children.Add(masterSwitch);
            Grid.SetColumn(masterSwitch, 1);

            Grid row2 = new Grid();
            row2.Margin = new Thickness(0, 12, 0, 0);
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            sp.Children.Add(row2);

            modeSeg = new ModeSegment(176, 34);
            modeSeg.HorizontalAlignment = HorizontalAlignment.Left;
            modeSeg.VerticalAlignment = VerticalAlignment.Center;
            modeSeg.Changed += delegate(bool turbo)
            {
                RunEngine(turbo ? "Switching to Turbo profile\u2026" : "Switching to Safe profile\u2026",
                    delegate { engine.SetMode(turbo ? "turbo" : "safe"); });
            };
            row2.Children.Add(modeSeg);

            activePresetText = Ui.Txt("", 12, Palette.Muted, FontWeights.Normal, Palette.Sans);
            activePresetText.HorizontalAlignment = HorizontalAlignment.Right;
            activePresetText.VerticalAlignment = VerticalAlignment.Center;
            activePresetText.TextTrimming = TextTrimming.CharacterEllipsis;
            activePresetText.Margin = new Thickness(10, 0, 0, 0);
            row2.Children.Add(activePresetText);
            Grid.SetColumn(activePresetText, 1);

            Grid row3 = new Grid();
            row3.Margin = new Thickness(0, 10, 0, 0);
            row3.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row3.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(row3);

            lastAppliedText = Ui.Mono("", 11, Palette.Dim, FontWeights.Normal);
            lastAppliedText.VerticalAlignment = VerticalAlignment.Center;
            row3.Children.Add(lastAppliedText);

            noticeText = Ui.Wrap(Ui.Txt("", 12, Palette.Amber, FontWeights.Normal, Palette.Sans));
            noticeText.HorizontalAlignment = HorizontalAlignment.Right;
            noticeText.VerticalAlignment = VerticalAlignment.Center;
            noticeText.Margin = new Thickness(10, 0, 0, 0);
            row3.Children.Add(noticeText);
            Grid.SetColumn(noticeText, 1);

            return WrapCard(card);
        }

        static StackPanel WrapCard(UIElement card)
        {
            StackPanel holder = new StackPanel();
            holder.Children.Add(card);
            return holder;
        }

        // ---- telemetry: CPU load / CPU temp / memory, last 60 seconds

        StackPanel BuildTelemetryCard()
        {
            GlassCard card = new GlassCard(16);
            card.Margin = new Thickness(0, 12, 0, 0);
            StackPanel sp = new StackPanel();
            card.Child = sp;

            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(head);
            head.Children.Add(Ui.Txt("Live telemetry", 13, Palette.Ink, FontWeights.SemiBold, Palette.Sans));
            TextBlock range = Ui.Txt("Last 60 seconds", 12, Palette.Muted, FontWeights.Normal, Palette.Sans);
            range.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(range);
            Grid.SetColumn(range, 1);

            Grid metrics = new Grid();
            metrics.Margin = new Thickness(0, 12, 0, 0);
            for (int i = 0; i < 3; i++) metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            sp.Children.Add(metrics);

            StackPanel cpuCol = MetricColumn("CPU load", out cpuValue, out cpuSpark, out cpuSubBlock, 25);
            cpuSpark.SetFloor(0);
            metrics.Children.Add(cpuCol);

            StackPanel tempCol = MetricColumn("CPU temp", out tempMetricValue, out tempSpark, out tempSubBlock, 20);
            tempSpark.SetFloor(0);
            tempCol.Margin = new Thickness(14, 0, 14, 0);
            metrics.Children.Add(tempCol);
            Grid.SetColumn(tempCol, 1);

            StackPanel memCol = MetricColumn("Memory", out memValue, out memSpark, out memSubBlock, 40);
            memSpark.SetFloor(0);
            memSpark.SetCeiling(100);
            metrics.Children.Add(memCol);
            Grid.SetColumn(memCol, 2);

            return WrapCard(card);
        }

        StackPanel MetricColumn(string label, out TextBlock value, out Sparkline spark, out TextBlock sub, double minSpan)
        {
            StackPanel col = new StackPanel();
            col.Children.Add(Ui.Txt(label, 12, Palette.Muted, FontWeights.Normal, Palette.Sans));
            value = Ui.Mono("\u2014", 22, Palette.Ink, FontWeights.SemiBold);
            value.Margin = new Thickness(0, 2, 0, 0);
            col.Children.Add(value);
            spark = new Sparkline(34);
            spark.Margin = new Thickness(0, 6, 0, 0);
            spark.SetMinSpan(minSpan);
            spark.SetColors(Palette.Accent, Color.FromArgb(34, Palette.Accent.R, Palette.Accent.G, Palette.Accent.B));
            col.Children.Add(spark);
            sub = Ui.Txt(" ", 11, Palette.Dim, FontWeights.Normal, Palette.Sans);
            sub.Margin = new Thickness(0, 6, 0, 0);
            sub.TextTrimming = TextTrimming.CharacterEllipsis;
            col.Children.Add(sub);
            return col;
        }

        // ---- RAM saver

        StackPanel BuildRamCard()
        {
            GlassCard card = new GlassCard(16);
            card.Margin = new Thickness(0, 12, 0, 0);
            StackPanel sp = new StackPanel();
            card.Child = sp;

            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(head);

            StackPanel hl = new StackPanel();
            hl.Children.Add(Ui.Txt("RAM saver", 13, Palette.Ink, FontWeights.SemiBold, Palette.Sans));
            TextBlock hs = Ui.Txt("Frees memory held by background apps", 12, Palette.Muted, FontWeights.Normal, Palette.Sans);
            hs.Margin = new Thickness(0, 2, 0, 0);
            hl.Children.Add(hs);
            head.Children.Add(hl);

            StackPanel autoRow = new StackPanel();
            autoRow.Orientation = Orientation.Horizontal;
            autoRow.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(autoRow);
            Grid.SetColumn(autoRow, 1);
            TextBlock autoLabel = Ui.Txt("Auto", 12, Palette.Muted, FontWeights.Normal, Palette.Sans);
            autoLabel.VerticalAlignment = VerticalAlignment.Center;
            autoLabel.Margin = new Thickness(0, 0, 8, 0);
            autoRow.Children.Add(autoLabel);

            ramSwitch = new ToggleSwitch(40, 22, Palette.Accent, Palette.AccentDeep);
            ramSwitch.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(ramSwitch, "Auto mode: frees RAM by itself whenever memory use reaches the threshold below");
            ramSwitch.Toggled += delegate(bool on)
            {
                if (firstRefresh) return;
                settings.RamSaverAuto = on;
                settings.Save();
                Diag.Log("ui.RamSaverAuto " + on);
                RefreshUi();
            };
            autoRow.Children.Add(ramSwitch);

            ramTrack = new Border();
            ramTrack.Height = 6;
            ramTrack.CornerRadius = new CornerRadius(3);
            ramTrack.Background = Palette.B(Palette.Track);
            ramTrack.Margin = new Thickness(0, 12, 0, 0);
            ramFill = new Border();
            ramFill.CornerRadius = new CornerRadius(3);
            ramFill.HorizontalAlignment = HorizontalAlignment.Left;
            ramFill.Width = 0;
            ramFill.Background = Palette.B(Palette.Accent);
            ramTrack.Child = ramFill;
            sp.Children.Add(ramTrack);

            ramSub = Ui.Txt("", 12, Palette.Muted, FontWeights.Normal, Palette.Sans);
            ramSub.Margin = new Thickness(0, 7, 0, 0);
            sp.Children.Add(ramSub);

            Grid actions = new Grid();
            actions.Margin = new Thickness(0, 12, 0, 0);
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(actions);

            ramBtn = new GlassButton("Free up RAM", true, Palette.Accent, 32);
            ramBtn.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(ramBtn, "Trim background apps' working sets and drop cached file data now. Nothing is closed or lost.");
            ramBtn.Clicked += delegate { TriggerRamFree(false); };
            actions.Children.Add(ramBtn);

            StackPanel stepper = new StackPanel();
            stepper.Orientation = Orientation.Horizontal;
            stepper.VerticalAlignment = VerticalAlignment.Center;
            stepper.HorizontalAlignment = HorizontalAlignment.Right;
            actions.Children.Add(stepper);
            Grid.SetColumn(stepper, 2);

            ramAutoLabel = Ui.Txt("Auto at 75%", 12, Palette.Muted, FontWeights.Normal, Palette.Sans);
            ramAutoLabel.VerticalAlignment = VerticalAlignment.Center;
            ramAutoLabel.Margin = new Thickness(8, 0, 8, 0);
            ramAutoLabel.MinWidth = 74;
            ramAutoLabel.TextAlignment = TextAlignment.Center;

            GlassButton minus = new GlassButton("\u2212", false, Palette.Accent, 28);
            minus.Width = 28; minus.Padding = new Thickness(0);
            minus.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(minus, "Free RAM at a lower memory use level");
            minus.Clicked += delegate { ChangeRamThreshold(-5); };
            stepper.Children.Add(minus);
            stepper.Children.Add(ramAutoLabel);
            GlassButton plus = new GlassButton("+", false, Palette.Accent, 28);
            plus.Width = 28; plus.Padding = new Thickness(0);
            plus.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(plus, "Free RAM at a higher memory use level");
            plus.Clicked += delegate { ChangeRamThreshold(5); };
            stepper.Children.Add(plus);

            ramFreedText = Ui.Txt("", 11, Palette.Muted, FontWeights.Normal, Palette.Sans);
            ramFreedText.Margin = new Thickness(0, 8, 0, 0);
            ramFreedText.Text = "No cleanup yet";
            sp.Children.Add(ramFreedText);

            return WrapCard(card);
        }

        void ChangeRamThreshold(int delta)
        {
            settings.RamSaverThreshold = RamSaver.ClampThreshold(settings.RamSaverThreshold + delta);
            settings.Save();
            Diag.Log("ui.RamSaverThreshold " + settings.RamSaverThreshold);
            RefreshUi();
        }

        void TriggerRamFree(bool automatic)
        {
            if (ramBusy) return;
            ramBusy = true;
            ramBtn.SetText("Freeing\u2026");
            int fgPid = 0;
            try { fgPid = Telemetry.GetForeground().Pid; } catch { }
            Diag.Log("ram.free automatic=" + automatic + " fg=" + fgPid);
            Task.Run(delegate
            {
                int trimmed = 0;
                bool purged = false;
                long freed = 0;
                try { freed = RamSaver.Free(fgPid, out trimmed, out purged); }
                catch (Exception ex) { CrashLog.Write("ram saver", ex); }
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    ramBusy = false;
                    ramFreedLast = freed;
                    ramTrimmedTotal += trimmed;
                    ramFreedAt = DateTime.Now;
                    ramLastAuto = DateTime.Now;
                    ramBtn.SetText("Free up RAM");
                    if (automatic)
                        engine.SetNotice("RAM saver \u00B7 freed " + RamSaver.FormatBytes(freed) + " automatically");
                    Diag.Log("ram.free done freed=" + freed + " trimmed=" + trimmed + " purged=" + purged);
                    RefreshUi();
                }));
            });
        }

        // ---- right column: system tweaks (no thermal guard row here: it lives in its own card)

        StackPanel BuildSystemCard()
        {
            GlassCard card = new GlassCard(16);
            StackPanel sp = new StackPanel();
            card.Child = sp;

            sp.Children.Add(Ui.Txt("System tweaks", 13, Palette.Ink, FontWeights.SemiBold, Palette.Sans));

            StackPanel rows = new StackPanel();
            rows.Margin = new Thickness(0, 6, 0, 0);
            sp.Children.Add(rows);

            rows.Children.Add(ValueRow("Power plan", out valPower));
            rows.Children.Add(Divider());
            rows.Children.Add(ValueRow("System timer", out valTimer));

            gameSwitch = MakeRowSwitch(rows, "Game Mode + DVR off",
                "Turns Windows Game Mode on and background Game DVR capture off",
                "Enabling Game Mode\u2026", "Restoring capture settings\u2026",
                delegate(bool on) { engine.SetGameTweaks(on); });
            fgSwitch = MakeRowSwitch(rows, "Foreground priority",
                "Raises the priority of whichever app is in front",
                "Enabling priority boost\u2026", "Disabling priority boost\u2026",
                delegate(bool on) { engine.SetBoostForeground(on); });
            crashSwitch = MakeRowSwitch(rows, "Crash guard",
                "Watches for a likely crash (pegged CPU, no free memory, extreme heat). If it sees one coming it lowers everything and saves a PDF report for a repair shop",
                "Arming crash guard\u2026", "Disarming crash guard\u2026",
                delegate(bool on) { engine.SetCrashGuard(on); });

            return WrapCard(card);
        }

        static Border Divider()
        {
            Border d = new Border();
            d.Height = 1;
            d.Background = Palette.B(Palette.Line);
            d.Margin = new Thickness(0, 0, 0, 0);
            return d;
        }

        Grid ValueRow(string label, out TextBlock value)
        {
            Grid row = new Grid();
            row.Height = 38;
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock l = Ui.Txt(label, 13, Palette.Ink, FontWeights.Normal, Palette.Sans);
            l.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(l);
            value = Ui.Txt("", 12, Palette.Muted, FontWeights.Normal, Palette.Sans);
            value.HorizontalAlignment = HorizontalAlignment.Right;
            value.VerticalAlignment = VerticalAlignment.Center;
            value.TextTrimming = TextTrimming.CharacterEllipsis;
            value.Margin = new Thickness(10, 0, 0, 0);
            value.MaxWidth = 160;
            row.Children.Add(value);
            Grid.SetColumn(value, 1);
            return row;
        }

        /// <summary>Row with a label on the left and a switch on the right — no duplicate value text.</summary>
        ToggleSwitch MakeRowSwitch(StackPanel rows, string label, string tip, string onLabel, string offLabel, Action<bool> apply)
        {
            Grid row = new Grid();
            row.Height = 38;
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock l = Ui.Txt(label, 13, Palette.Ink, FontWeights.Normal, Palette.Sans);
            l.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(l);

            ToggleSwitch sw = new ToggleSwitch(38, 20, Palette.Accent, Palette.AccentDeep);
            sw.VerticalAlignment = VerticalAlignment.Center;
            sw.HorizontalAlignment = HorizontalAlignment.Right;
            ToolTipService.SetToolTip(sw, tip);
            sw.Toggled += delegate(bool on) { RunEngine(on ? onLabel : offLabel, delegate { apply(on); }); };
            row.Children.Add(sw);
            Grid.SetColumn(sw, 1);

            rows.Children.Add(Divider());
            rows.Children.Add(row);
            return sw;
        }

        // ---- thermal guard: the single place with the toggle and the threshold

        StackPanel BuildThermalCard()
        {
            GlassCard card = new GlassCard(16);
            card.Margin = new Thickness(0, 12, 0, 0);
            StackPanel sp = new StackPanel();
            card.Child = sp;

            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(head);
            TextBlock hl = Ui.Txt("Thermal guard", 13, Palette.Ink, FontWeights.SemiBold, Palette.Sans);
            hl.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(hl);

            thermalSwitch = new ToggleSwitch(40, 22, Palette.Accent, Palette.AccentDeep);
            thermalSwitch.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(thermalSwitch, "Automatically lowers the CPU limit when it gets too hot");
            thermalSwitch.Toggled += delegate(bool on)
            {
                RunEngine(on ? "Arming thermal guard\u2026" : "Disarming thermal guard\u2026", delegate { engine.SetThermalGuard(on); });
            };
            head.Children.Add(thermalSwitch);
            Grid.SetColumn(thermalSwitch, 1);

            Grid readout = new Grid();
            readout.Margin = new Thickness(0, 10, 0, 0);
            readout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            readout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(readout);

            tempValue = Ui.Mono("\u2014\u00B0C", 24, Palette.Ink, FontWeights.SemiBold);
            tempValue.VerticalAlignment = VerticalAlignment.Center;
            tempValue.HorizontalAlignment = HorizontalAlignment.Left;
            readout.Children.Add(tempValue);

            tempStatus = Ui.Txt("Armed", 12, Palette.Green, FontWeights.SemiBold, Palette.Sans);
            tempStatus.VerticalAlignment = VerticalAlignment.Center;
            tempStatus.HorizontalAlignment = HorizontalAlignment.Right;
            readout.Children.Add(tempStatus);
            Grid.SetColumn(tempStatus, 1);

            tempLimitText = Ui.Txt("", 12, Palette.Muted, FontWeights.Normal, Palette.Sans);
            tempLimitText.Margin = new Thickness(0, 4, 0, 0);
            tempLimitText.TextWrapping = TextWrapping.Wrap;
            sp.Children.Add(tempLimitText);

            tempNoteText = Ui.Wrap(Ui.Txt("", 12, Palette.Amber, FontWeights.Normal, Palette.Sans));
            tempNoteText.Margin = new Thickness(0, 4, 0, 0);
            sp.Children.Add(tempNoteText);

            return WrapCard(card);
        }

        // ---- active app

        StackPanel BuildActiveAppCard()
        {
            GlassCard card = new GlassCard(16);
            card.Margin = new Thickness(0, 12, 0, 0);
            StackPanel sp = new StackPanel();
            card.Child = sp;

            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(head);
            TextBlock hl = Ui.Txt("Active app", 13, Palette.Ink, FontWeights.SemiBold, Palette.Sans);
            hl.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(hl);

            fgChip = new Border();
            fgChip.CornerRadius = new CornerRadius(4);
            fgChip.Height = 20;
            fgChip.Padding = new Thickness(7, 0, 7, 0);
            fgChip.BorderThickness = new Thickness(1);
            fgChip.VerticalAlignment = VerticalAlignment.Center;
            fgChipText = Ui.Txt("", 11, Palette.Muted, FontWeights.SemiBold, Palette.Sans);
            fgChipText.VerticalAlignment = VerticalAlignment.Center;
            fgChip.Child = fgChipText;
            head.Children.Add(fgChip);
            Grid.SetColumn(fgChip, 1);

            fgName = Ui.Txt("\u2014", 15, Palette.Ink, FontWeights.SemiBold, Palette.Sans);
            fgName.Margin = new Thickness(0, 9, 0, 0);
            fgName.TextTrimming = TextTrimming.CharacterEllipsis;
            sp.Children.Add(fgName);

            fgPriority = Ui.Txt("", 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans);
            fgPriority.Margin = new Thickness(0, 3, 0, 0);
            fgPriority.TextTrimming = TextTrimming.CharacterEllipsis;
            sp.Children.Add(fgPriority);

            return WrapCard(card);
        }

        // ============================================================ presets page

        UIElement BuildPresetsPage()
        {
            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            StackPanel bar = new StackPanel();
            bar.Orientation = Orientation.Horizontal;
            g.Children.Add(bar);

            GlassButton add = new GlassButton("+ New preset", true, Palette.Accent, 32);
            add.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(add, "Create your own preset");
            add.Clicked += delegate { OpenPresetDialog(null); };
            bar.Children.Add(add);

            TextBlock tip = Ui.Txt("Click a preset to apply it. Right-click a custom preset to edit it.", 12, Palette.Muted, FontWeights.Normal, Palette.Sans);
            tip.VerticalAlignment = VerticalAlignment.Center;
            tip.Margin = new Thickness(12, 0, 0, 0);
            bar.Children.Add(tip);

            GlassCard card = new GlassCard(8);
            card.Margin = new Thickness(0, 12, 0, 0);
            g.Children.Add(card);
            Grid.SetRow(card, 1);
            card.Padding = new Thickness(8);

            ScrollViewer sc = new ScrollViewer();
            sc.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sc.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            card.Child = sc;

            presetList = new StackPanel();
            sc.Content = presetList;

            RebuildPresetRows();
            return g;
        }

        void RebuildPresetRows()
        {
            presetList.Children.Clear();
            presetRows.Clear();
            foreach (Preset p in PresetStore.BuiltIns()) AddPresetRow(p);
            foreach (Preset p in customPresets) AddPresetRow(p);
            PaintPresetRows(engine.GetState());
        }

        void AddPresetRow(Preset p)
        {
            PresetRow r = new PresetRow();
            r.Preset = p;

            Border root = new Border();
            root.Padding = new Thickness(12, 9, 10, 9);
            root.CornerRadius = new CornerRadius(6);
            root.Background = Brushes.Transparent;
            root.BorderBrush = Palette.B(Palette.Line);
            root.BorderThickness = new Thickness(0, 0, 0, 1);
            r.Root = root;

            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            root.Child = row;

            StackPanel text = new StackPanel();
            text.Background = Brushes.Transparent;
            text.Cursor = Cursors.Hand;
            row.Children.Add(text);
            r.Name = Ui.Txt(p.Name, 13, Palette.Ink, FontWeights.SemiBold, Palette.Sans);
            text.Children.Add(r.Name);
            r.Summary = Ui.Wrap(Ui.Txt(p.Summary, 12, Palette.Muted, FontWeights.Normal, Palette.Sans));
            r.Summary.Margin = new Thickness(0, 2, 0, 0);
            text.Children.Add(r.Summary);
            text.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; SelectPreset(p); };
            text.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (p.BuiltIn) return;
                e.Handled = true;
                OpenPresetDialog(p);
            };

            StackPanel right = new StackPanel();
            right.Orientation = Orientation.Horizontal;
            right.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(right);
            Grid.SetColumn(right, 1);

            Border tag = new Border();
            tag.CornerRadius = new CornerRadius(4);
            tag.Height = 20;
            tag.Padding = new Thickness(7, 0, 7, 0);
            tag.Background = Palette.A(Palette.Green, 0.14);
            tag.BorderBrush = Palette.A(Palette.Green, 0.40);
            tag.BorderThickness = new Thickness(1);
            tag.VerticalAlignment = VerticalAlignment.Center;
            tag.Margin = new Thickness(10, 0, 0, 0);
            tag.Visibility = Visibility.Collapsed;
            r.TagBox = tag;
            r.Tag = Ui.Txt("Active", 11, Palette.Green, FontWeights.SemiBold, Palette.Sans);
            r.Tag.VerticalAlignment = VerticalAlignment.Center;
            tag.Child = r.Tag;
            right.Children.Add(tag);

            if (!p.BuiltIn)
            {
                StackPanel buttons = new StackPanel();
                buttons.Orientation = Orientation.Horizontal;
                buttons.VerticalAlignment = VerticalAlignment.Center;
                buttons.Margin = new Thickness(6, 0, 0, 0);
                right.Children.Add(buttons);

                GlassButton edit = new GlassButton("Edit", false, Palette.Accent, 26);
                edit.Padding = new Thickness(9, 0, 9, 0);
                edit.VerticalAlignment = VerticalAlignment.Center;
                edit.Clicked += delegate { OpenPresetDialog(p); };
                buttons.Children.Add(edit);

                GlassButton del = new GlassButton("Delete", false, Palette.Accent, 26);
                del.Padding = new Thickness(9, 0, 9, 0);
                del.Margin = new Thickness(5, 0, 0, 0);
                del.VerticalAlignment = VerticalAlignment.Center;
                del.Clicked += delegate { DeletePreset(p); };
                buttons.Children.Add(del);
            }

            root.MouseEnter += delegate { r.hover = true; r.Paint(); };
            root.MouseLeave += delegate { r.hover = false; r.Paint(); };

            presetRows.Add(r);
            presetList.Children.Add(root);
            r.Paint();
        }

        void PaintPresetRows(BoostState st)
        {
            string key = CurrentKey(st);
            string activeName = null;
            if (st.Enabled)
            {
                // explicit last choice wins while the options still match it
                if (selectedPresetName != null && selectedPresetKey == key)
                {
                    for (int i = 0; i < presetRows.Count; i++)
                        if (string.Equals(presetRows[i].Preset.Name, selectedPresetName, StringComparison.OrdinalIgnoreCase)) { activeName = selectedPresetName; break; }
                }
                if (activeName == null)
                {
                    for (int i = 0; i < presetRows.Count; i++)
                        if (presetRows[i].Preset.Key == key) { activeName = presetRows[i].Preset.Name; break; }
                }
                selectedPresetName = activeName;
                selectedPresetKey = activeName == null ? null : key;
            }
            else
            {
                selectedPresetName = null;
                selectedPresetKey = null;
            }

            for (int i = 0; i < presetRows.Count; i++)
            {
                bool on = activeName != null && string.Equals(presetRows[i].Preset.Name, activeName, StringComparison.OrdinalIgnoreCase);
                presetRows[i].active = on;
                presetRows[i].Paint();
            }
            if (activePresetText != null)
                activePresetText.Text = st.Enabled ? (activeName == null ? "" : "Preset \u00B7 " + activeName) : "";
        }

        static string CurrentKey(BoostState st)
        {
            Preset tmp = new Preset("", false, st.Turbo ? "turbo" : "safe", st.ThermalGuard, st.ThermalLimit, st.GameTweaks, st.BoostForeground);
            return tmp.Key;
        }

        void SelectPreset(Preset p)
        {
            if (p == null) return;
            Diag.Log("ui.SelectPreset " + p.Name);
            selectedPresetName = p.Name;
            selectedPresetKey = p.Key;
            RunEngine("Applying " + p.Name + " preset\u2026", delegate { engine.ApplyPreset(p); });
        }

        void DeletePreset(Preset p)
        {
            if (p == null || p.BuiltIn) return;
            Diag.Log("ui.DeletePreset " + p.Name);
            customPresets.RemoveAll(delegate(Preset x) { return string.Equals(x.Name, p.Name, StringComparison.OrdinalIgnoreCase); });
            PresetStore.SaveCustom(customPresets);
            if (string.Equals(selectedPresetName, p.Name, StringComparison.OrdinalIgnoreCase))
            {
                selectedPresetName = null;
                selectedPresetKey = null;
            }
            RebuildPresetRows();
            engine.SetNotice("Preset deleted \u00B7 " + p.Name);
            RefreshUi();
        }

        void OpenPresetDialog(Preset existing)
        {
            if (busy) return;
            if (existing == null && customPresets.Count >= PresetStore.MaxCustom)
            {
                engine.SetNotice("Preset limit reached (" + PresetStore.MaxCustom + ") \u2014 delete one first");
                RefreshUi();
                return;
            }
            List<string> reserved = new List<string>();
            foreach (Preset b in PresetStore.BuiltIns()) reserved.Add(b.Name);

            PresetDialog dlg = new PresetDialog(existing, customPresets, reserved);
            dlg.Owner = this;
            bool ok = dlg.ShowDialog() == true;
            if (!ok || dlg.Result == null) return;

            Preset made = dlg.Result;
            if (existing != null)
            {
                for (int i = 0; i < customPresets.Count; i++)
                {
                    if (string.Equals(customPresets[i].Name, existing.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        customPresets[i] = made;
                        break;
                    }
                }
            }
            else
            {
                customPresets.Add(made);
            }
            PresetStore.SaveCustom(customPresets);
            selectedPresetName = made.Name;
            selectedPresetKey = made.Key;
            RebuildPresetRows();
            RunEngine((existing == null ? "Applying " : "Updating ") + made.Name + " preset\u2026", delegate { engine.ApplyPreset(made); });
        }

        void OpenProfilesDialog()
        {
            if (busy) return;
            ProfilesDialog dlg = new ProfilesDialog(engine);
            dlg.Owner = this;
            dlg.ShowDialog();
            RefreshUi();
        }

        void OpenReportsDialog()
        {
            ReportsDialog dlg = new ReportsDialog();
            dlg.Owner = this;
            dlg.ShowDialog();
            RefreshUi();
        }

        // ============================================================ logs page

        UIElement BuildLogsPage()
        {
            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            Grid head = new Grid();
            g.Children.Add(head);
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel hl = new StackPanel();
            hl.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(hl);
            hl.Children.Add(Ui.Txt("Thermal guard", 13, Palette.Ink, FontWeights.SemiBold, Palette.Sans));
            TextBlock hs = Ui.Txt("Historical events only \u2014 the toggle and limit live on the Dashboard.", 12, Palette.Muted, FontWeights.Normal, Palette.Sans);
            hs.Margin = new Thickness(0, 2, 0, 0);
            hl.Children.Add(hs);

            StackPanel actions = new StackPanel();
            actions.Orientation = Orientation.Horizontal;
            actions.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(actions);
            Grid.SetColumn(actions, 1);

            reportsBtn = new GlassButton("Crash reports", false, Palette.Accent, 32);
            reportsBtn.Padding = new Thickness(11, 0, 11, 0);
            reportsBtn.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(reportsBtn, "Open the reports the Crash Guard wrote \u2014 each one is a PDF you can give to a repair shop");
            reportsBtn.Clicked += delegate { OpenReportsDialog(); };
            actions.Children.Add(reportsBtn);

            GlassButton clear = new GlassButton("Clear events", false, Palette.Accent, 32);
            clear.Padding = new Thickness(11, 0, 11, 0);
            clear.Margin = new Thickness(8, 0, 0, 0);
            clear.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(clear, "Forget the thermal guard events listed below");
            clear.Clicked += delegate
            {
                TelemetryLog.ClearEvents();
                logShownSeq = -1;
                RefreshThrottleLog();
            };
            actions.Children.Add(clear);

            GlassCard card = new GlassCard(16);
            card.Margin = new Thickness(0, 12, 0, 0);
            g.Children.Add(card);
            Grid.SetRow(card, 1);
            StackPanel sp = new StackPanel();
            card.Child = sp;

            Grid peak = new Grid();
            peak.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            peak.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(peak);
            TextBlock peakLabel = Ui.Txt("Peak temperature today", 13, Palette.Ink, FontWeights.Normal, Palette.Sans);
            peakLabel.VerticalAlignment = VerticalAlignment.Center;
            peak.Children.Add(peakLabel);
            peakTempText = Ui.Mono("\u2014", 18, Palette.Ink, FontWeights.SemiBold);
            peakTempText.VerticalAlignment = VerticalAlignment.Center;
            peak.Children.Add(peakTempText);
            Grid.SetColumn(peakTempText, 1);

            Border divider = new Border();
            divider.Height = 1;
            divider.Background = Palette.B(Palette.Line);
            divider.Margin = new Thickness(0, 12, 0, 0);
            sp.Children.Add(divider);

            logEmptyText = Ui.Wrap(Ui.Txt("No thermal guard events yet. If the chip gets too hot, every engage and release lands here with the time and temperature.", 12, Palette.Muted, FontWeights.Normal, Palette.Sans));
            logEmptyText.Margin = new Thickness(0, 12, 0, 0);
            logEmptyText.Visibility = Visibility.Collapsed;
            sp.Children.Add(logEmptyText);

            ScrollViewer sc = new ScrollViewer();
            sc.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sc.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            sc.Margin = new Thickness(0, 8, 0, 0);
            sp.Children.Add(sc);

            logList = new StackPanel();
            sc.Content = logList;

            return g;
        }

        void RefreshThrottleLog()
        {
            if (logList == null) return;
            List<ThrottleEvent> evs = TelemetryLog.Events();
            long seq = evs.Count == 0 ? 0 : evs[0].At.Ticks;
            DateTime now = DateTime.Now;
            double peak = TelemetryLog.PeakToday(now);
            peakTempText.Text = double.IsNaN(peak) ? "\u2014" : Math.Round(peak).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "\u00B0C";
            peakTempText.Foreground = Palette.B(double.IsNaN(peak) ? Palette.Dim : (peak >= 90 ? Palette.Danger : (peak >= 80 ? Palette.Amber : Palette.Ink)));

            if (logShownCount == evs.Count && logShownSeq == seq && logList.Children.Count > 0) return;
            logShownCount = evs.Count;
            logShownSeq = seq;
            logList.Children.Clear();

            if (evs.Count == 0)
            {
                logEmptyText.Visibility = Visibility.Visible;
                return;
            }
            logEmptyText.Visibility = Visibility.Collapsed;
            for (int i = 0; i < evs.Count; i++)
            {
                ThrottleEvent ev = evs[i];
                Grid row = new Grid();
                row.Margin = new Thickness(0, 0, 0, 4);
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                Border tick = new Border();
                tick.Width = 3; tick.Height = 12;
                tick.CornerRadius = new CornerRadius(1.5);
                tick.VerticalAlignment = VerticalAlignment.Center;
                tick.Background = Palette.B(ev.Kind == "released" ? Palette.Green : Palette.Amber);
                row.Children.Add(tick);

                TextBlock line = Ui.Txt(TelemetryLog.FormatEvent(ev, now), 12.5, ev.Kind == "released" ? Palette.Muted : Palette.Ink, FontWeights.Normal, Palette.Sans);
                line.Margin = new Thickness(8, 0, 0, 0);
                line.TextTrimming = TextTrimming.CharacterEllipsis;
                line.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(line);
                Grid.SetColumn(line, 1);
                logList.Children.Add(row);
            }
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
            // apply the saved profile in the background (never blocks the first frame)
            RunEngine(settings.Enabled ? "Applying profile\u2026" : null, null);
            RefreshUi();
            StartTempRead();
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
            if (!allowClose)
            {
                e.Cancel = true;
                HideToTray();
            }
        }

        /// <summary>Called right before the app really exits.</summary>
        public void PrepareExit()
        {
            allowClose = true;
            timer.Stop();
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

        // ============================================================ 1.6.0: settings, auto rules, hotkey

        void OpenSettingsDialog()
        {
            if (busy) return;
            List<Preset> all = new List<Preset>();
            all.AddRange(PresetStore.BuiltIns());
            all.AddRange(customPresets);
            SettingsDialog dlg = new SettingsDialog(settings, engine, all, OnSettingsChangedFromDialog);
            dlg.Owner = this;
            dlg.ShowDialog();
            RefreshUi();
            Program.UpdateTray();
        }

        /// <summary>Called by the Settings dialog after every change: applies side effects and returns a hotkey status line.</summary>
        string OnSettingsChangedFromDialog()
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
            Color accent = Palette.Accent;
            Color accentDeep = Palette.AccentDeep;
            curAccent = accent;
            curAccentDeep = accentDeep;

            // ---- toggles / segment
            modeSeg.SetTurbo(turbo, !firstRefresh && turbo != lastTurboShown);
            masterSwitch.SetOn(st.Enabled, !firstRefresh);
            thermalSwitch.SetOn(st.ThermalGuard, !firstRefresh);
            gameSwitch.SetOn(st.GameTweaks, !firstRefresh);
            fgSwitch.SetOn(st.BoostForeground, !firstRefresh);
            crashSwitch.SetOn(st.CrashGuardEnabled, !firstRefresh);

            // ---- top-level admin banner
            if (adminBanner != null)
                adminBanner.Visibility = st.Admin ? Visibility.Collapsed : Visibility.Visible;

            // ---- header status badge: the one status readout
            Color badgeTone;
            string badgeText;
            if (st.CrashGuardActive) { badgeTone = Palette.Danger; badgeText = "Crash guard active"; }
            else if (!st.Enabled) { badgeTone = Palette.Dim; badgeText = "Paused"; }
            else if (st.ThermalThrottled || st.ThermalHot) { badgeTone = Palette.Amber; badgeText = "Active \u00B7 Cooling"; }
            else { badgeTone = Palette.Green; badgeText = "Active"; }
            statusBadge.Background = Palette.A(badgeTone, 0.13);
            statusBadge.BorderBrush = Palette.A(badgeTone, 0.38);
            statusBadgeDot.Fill = Palette.B(badgeTone);
            statusBadgeText.Text = badgeText;
            statusBadgeText.Foreground = Palette.B(badgeTone);

            // ---- master control
            if (st.Enabled)
            {
                masterTitle.Text = turbo ? "Turbo boost" : "Safe boost";
                masterStatus.Text = turbo ? "On \u00B7 Turbo profile" : "On \u00B7 Safe profile";
            }
            else
            {
                masterTitle.Text = "Boost paused";
                masterStatus.Text = "Off \u00B7 Windows is running on its own settings";
            }

            if (busy && !string.IsNullOrEmpty(busyLabel))
            {
                lastAppliedText.Text = busyLabel;
                lastAppliedText.Foreground = Palette.B(accent);
            }
            else if (st.LastApplied != DateTime.MinValue)
            {
                lastAppliedText.Text = "Last applied " + st.LastApplied.ToString("HH:mm:ss");
                lastAppliedText.Foreground = Palette.B(Palette.Dim);
            }
            else
            {
                lastAppliedText.Text = "";
            }

            if (!string.IsNullOrEmpty(st.Notice) && st.Notice != lastNotice)
            {
                lastNotice = st.Notice;
                noticeShown = DateTime.Now;
                noticeText.Text = st.Notice;
            }
            else if (noticeShown != DateTime.MinValue && (DateTime.Now - noticeShown).TotalSeconds > 6)
            {
                noticeText.Text = "";
                noticeShown = DateTime.MinValue;
            }

            // ---- thermal guard card
            if (double.IsNaN(st.TempC)) tempValue.Text = "\u2014\u00B0C";
            else tempValue.Text = Math.Round(st.TempC).ToString("0") + "\u00B0C";
            if (double.IsNaN(st.TempC)) tempValue.Foreground = Palette.B(Palette.Ink);
            else if (st.ThermalThrottled || st.TempC > st.ThermalLimit) tempValue.Foreground = Palette.B(Palette.Danger);
            else if (st.ThermalGuard && st.TempC >= st.ThermalLimit - 8) tempValue.Foreground = Palette.B(Palette.Amber);
            else tempValue.Foreground = Palette.B(Palette.Ink);

            if (!st.ThermalGuard) { tempStatus.Text = "Off"; tempStatus.Foreground = Palette.B(Palette.Dim); }
            else if (!st.Admin) { tempStatus.Text = "Sensor needs admin"; tempStatus.Foreground = Palette.B(Palette.Dim); }
            else if (st.ThermalThrottled) { tempStatus.Text = "Throttled \u00B7 cooling"; tempStatus.Foreground = Palette.B(Palette.Danger); }
            else if (!st.Enabled) { tempStatus.Text = "Standby"; tempStatus.Foreground = Palette.B(Palette.Muted); }
            else if (!string.IsNullOrEmpty(st.TempNote)) { tempStatus.Text = "Load guard"; tempStatus.Foreground = Palette.B(Palette.Amber); }
            else { tempStatus.Text = "Armed"; tempStatus.Foreground = Palette.B(Palette.Green); }
            tempLimitText.Text = "Throttles at " + st.ThermalLimit + "\u00B0C, resumes at " + Math.Max(60, st.ThermalLimit - 8) + "\u00B0C";

            // the "needs admin" note moved to the top-level admin banner; only show load-guard notes when admin
            string note = st.ThermalGuard && st.Admin ? st.TempNote : "";
            if (note != tempNoteText.Text) tempNoteText.Text = note;

            // ---- telemetry numbers
            cpuPct = telemetry.CpuPercent;
            memPct = telemetry.MemPercent;

            cpuValue.Text = Math.Round(cpuPct).ToString("0") + "%";
            memValue.Text = Math.Round(memPct).ToString("0") + "%";
            tempMetricValue.Text = double.IsNaN(st.TempC) ? "\u2014" : Math.Round(st.TempC).ToString("0") + "\u00B0C";
            if (double.IsNaN(st.TempC)) tempMetricValue.Foreground = Palette.B(Palette.Dim);
            else if (st.ThermalThrottled || st.TempC > st.ThermalLimit) tempMetricValue.Foreground = Palette.B(Palette.Danger);
            else if (st.ThermalGuard && st.TempC >= st.ThermalLimit - 8) tempMetricValue.Foreground = Palette.B(Palette.Amber);
            else tempMetricValue.Foreground = Palette.B(Palette.Ink);

            if (memSubBlock != null)
                memSubBlock.Text = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.0} / {1:0.0} GB used", telemetry.MemUsed / 1073741824.0, telemetry.MemTotal / 1073741824.0);
            if (cpuSubBlock != null)
                cpuSubBlock.Text = st.Enabled ? (st.Turbo ? "Turbo priority" : "Safe priority") : "Not boosting";
            if (tempSubBlock != null)
            {
                if (double.IsNaN(st.TempC)) tempSubBlock.Text = st.Admin ? "No sensor" : "Needs admin";
                else tempSubBlock.Text = st.TempC >= st.ThermalLimit ? "Over limit" : "Normal";
            }

            // ---- sparklines (last 60 s)
            if (cpuSpark != null)
            {
                history.Snapshot(sparkCpu, sparkTemp);
                int n = Math.Max(1, history.Count);
                cpuSpark.SetColors(Palette.Accent, Color.FromArgb(34, Palette.Accent.R, Palette.Accent.G, Palette.Accent.B));
                cpuSpark.SetData(sparkCpu, n);
                Color tempCol = double.IsNaN(st.TempC) ? Palette.Muted
                    : (st.ThermalThrottled || st.TempC > st.ThermalLimit ? Palette.Danger
                    : (st.ThermalGuard && st.TempC >= st.ThermalLimit - 8 ? Palette.Amber : Palette.Green));
                tempSpark.SetColors(tempCol, null);
                tempSpark.SetReference(st.ThermalGuard ? st.ThermalLimit : double.NaN);
                tempSpark.SetData(sparkTemp, n);
                memSpark.SetColors(Palette.Accent, Color.FromArgb(26, Palette.Accent.R, Palette.Accent.G, Palette.Accent.B));
                memSpark.SetData(sparkMem, n);
            }

            // ---- RAM saver card
            if (ramSwitch != null)
            {
                ramSwitch.SetOn(settings.RamSaverAuto, !firstRefresh);
                ramAutoLabel.Text = "Auto at " + settings.RamSaverThreshold + "%";
                double usedGb = telemetry.MemUsed / 1073741824.0;
                double totalGb = telemetry.MemTotal / 1073741824.0;
                string ramText = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0}% used \u00B7 {1:0.0} / {2:0.0} GB", memPct, usedGb, totalGb);
                if (ramSub.Text != ramText) ramSub.Text = ramText;
                Color barCol = memPct >= settings.RamSaverThreshold ? Palette.Amber : Palette.Accent;
                ramFill.Background = Palette.B(barCol);
                SetFill(ramTrack, ramFill, memPct / 100.0);
                if (ramFreedAt != DateTime.MinValue)
                    ramFreedText.Text = "Last cleanup freed " + RamSaver.FormatBytes(ramFreedLast) + " \u00B7 " + ramFreedAt.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
                else
                    ramFreedText.Text = "No cleanup yet";
            }

            RefreshThrottleLog();
            UpdateForegroundLabels(st);

            // ---- system tweaks rows
            valPower.Text = st.Enabled ? st.ActivePlanLabel : "Paused";
            valTimer.Text = st.TimerOn ? "1.0 ms" : "Default";
            valPower.Foreground = Palette.B(st.Enabled ? Palette.Ink : Palette.Dim);
            valTimer.Foreground = Palette.B(st.TimerOn ? Palette.Ink : Palette.Dim);

            if (reportsBtn != null && (firstRefresh || reportsLabelCount != st.CrashIncidentCount))
            {
                reportsLabelCount = st.CrashIncidentCount;
                int onDisk = CrashReportStore.Count();
                reportsBtn.SetText(onDisk > 0 ? "Crash reports \u00B7 " + onDisk : "Crash reports");
            }

            PaintPresetRows(st);
            RefreshUpdateUi();

            lastTurboShown = turbo;
            firstRefresh = false;
        }

        void UpdateForegroundLabels(BoostState st)
        {
            Telemetry.ForegroundInfo fg = Telemetry.GetForeground();
            string name = string.IsNullOrEmpty(fg.Name) ? "\u2014" : fg.Name;
            fgName.Text = name;

            bool boosted = st.Enabled && st.BoostForeground && !string.IsNullOrEmpty(st.BoostProcess) && fg.Name == st.BoostProcess && !string.IsNullOrEmpty(st.BoostPriority);
            bool profiled = st.Enabled && !string.IsNullOrEmpty(st.ActiveProfilePreset) && AppProfileStore.SameProcess(st.ActiveProfileApp, fg.Name);
            if (profiled)
            {
                fgChipText.Text = "Profile \u00B7 " + st.ActiveProfilePreset;
                fgChipText.Foreground = Palette.B(Palette.Accent);
                fgChip.Background = Palette.A(Palette.Accent, 0.12);
                fgChip.BorderBrush = Palette.A(Palette.Accent, 0.40);
                fgPriority.Text = "pid " + fg.Pid + (string.IsNullOrEmpty(fg.PriorityName) ? "" : " \u00B7 priority " + fg.PriorityName) + " \u00B7 " + st.ActiveProfilePreset + " preset applied";
            }
            else if (boosted)
            {
                fgChipText.Text = st.Turbo ? "Boosted \u00B7 High" : "Boosted \u00B7 Above normal";
                fgChipText.Foreground = Palette.B(Palette.Accent);
                fgChip.Background = Palette.A(Palette.Accent, 0.12);
                fgChip.BorderBrush = Palette.A(Palette.Accent, 0.40);
                fgPriority.Text = "pid " + fg.Pid + " \u00B7 priority " + st.BoostPriority + " (raised by Optimizer)";
            }
            else if (st.Enabled && st.BoostForeground && !string.IsNullOrEmpty(st.BoostProcess) && fg.Name == st.BoostProcess && string.IsNullOrEmpty(st.BoostPriority))
            {
                fgChipText.Text = "Elevated app";
                fgChipText.Foreground = Palette.B(Palette.Amber);
                fgChip.Background = Palette.A(Palette.Amber, 0.12);
                fgChip.BorderBrush = Palette.A(Palette.Amber, 0.36);
                fgPriority.Text = "pid " + fg.Pid + " \u00B7 Windows blocks priority changes for admin apps";
            }
            else
            {
                fgChipText.Text = "Not boosted";
                fgChipText.Foreground = Palette.B(Palette.Dim);
                fgChip.Background = Palette.A(Colors.White, 0.04);
                fgChip.BorderBrush = Palette.B(Palette.Line);
                fgPriority.Text = string.IsNullOrEmpty(fg.Name) ? "" : ("pid " + fg.Pid + (string.IsNullOrEmpty(fg.PriorityName) ? "" : " \u00B7 priority " + fg.PriorityName));
            }
        }

        static void SetFill(Border track, Border fill, double frac)
        {
            double w = track.ActualWidth;
            if (w <= 0) return; // not laid out yet: the next tick will size it
            double target = Math.Round(w * Math.Max(0, Math.Min(1, frac)));
            if (Math.Abs(fill.Width - target) > 0.5)
            {
                DoubleAnimation da = new DoubleAnimation(target, TimeSpan.FromMilliseconds(320));
                da.EasingFunction = new CubicEase() { EasingMode = EasingMode.EaseOut };
                fill.BeginAnimation(FrameworkElement.WidthProperty, da);
            }
        }
    }
}
