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
    /// <summary>Main liquid-glass window. All UI is built in code (no XAML, no designer).</summary>
    public sealed class MainWindow : Window
    {
        readonly BoostEngine engine;
        readonly Settings settings;
        readonly Telemetry telemetry = new Telemetry();
        readonly TempReader tempReader = new TempReader();

        // layout pieces
        Grid host;
        Canvas glows;
        Ellipse glowMint, glowEmber, glowCool;
        Border statusPill, fgChip;
        Ellipse statusPillDot;
        TextBlock statusPillText;

        ModeSegment modeSeg;
        ToggleSwitch masterSwitch, thermalSwitch, gameSwitch, fgSwitch, crashSwitch;
        GlassButton restoreBtn, elevateBtn, reportsBtn;
        // 1.6.0: auto rules + global hotkey + close-button menu
        bool autoRuleEvaluated;
        string autoRuleKey = "";
        IntPtr hwnd;
        bool hotkeyHooked;
        Popup closeMenu;
        Border titleCloseBtn;
        DateTime closeMenuAt = DateTime.MinValue;
        TextBlock titleText, subText, masterStatus, lastAppliedText, noticeText;
        TextBlock tempValue, tempStatus, tempLimitText, tempNoteText;
        TextBlock cpuValue, memValue, tempMetricValue, memSub;
        Border cpuFill, memFill, tempFill;
        Border cpuTrack, memTrack, tempTrack;
        TextBlock fgName, fgPriority, fgChipText;
        TextBlock valPower, valTimer, valGame, valFg, valThermal, valCrash;
        Ellipse dotPower, dotTimer, dotGame, dotFg, dotThermal, dotCrash;
        BoostState lastState;
        int lastIncidentCount;
        int reportsLabelCount = -1;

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
        double cpuPct, memPct, tempFrac;

        // presets
        StackPanel presetChips;
        readonly List<PresetChipView> presetViews = new List<PresetChipView>();
        readonly List<Preset> customPresets;
        string selectedPresetName;
        string selectedPresetKey;

        // auto-update
        Border updatePill;
        Ellipse updateDot;
        TextBlock updatePillText;
        TextBlock updateWhatLink;
        GlassButton updateBtn;
        TextBlock versionLink;
        DateTime updateTransientAt = DateTime.MinValue;
        Color curAccent = Palette.Mint, curAccentDeep = Palette.MintDeep;
        // "What's new" panel under the update pill
        const double UpdateCardWidth = 464;   // card width; the popup adds an 18px shadow margin on every side
        const double UpdateCardInset = 18;
        Popup updatePopup;
        TextBlock updatePanelTitle;
        TextBlock updatePanelNotes;
        TextBlock updatePanelVersions;
        GlassButton updatePanelRestart;
        DateTime updatePanelClosedAt = DateTime.MinValue;

        public MainWindow(BoostEngine engine, Settings settings)
        {
            this.engine = engine;
            this.settings = settings;
            customPresets = PresetStore.LoadCustom();
            // per-app profiles resolve their preset names against built-ins + the user's presets
            engine.SetPresetResolver(delegate(string name) { return AppProfileStore.Resolve(name, customPresets); });

            Title = "Optimizer";
            Width = 1000;
            Height = 800;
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

        // ============================================================ construction

        void BuildUi()
        {
            Grid outer = new Grid();
            outer.Margin = new Thickness(26);
            Content = outer;

            Border shell = new Border();
            shell.CornerRadius = new CornerRadius(24);
            LinearGradientBrush bg = new LinearGradientBrush();
            bg.StartPoint = new Point(0, 0);
            bg.EndPoint = new Point(1, 1);
            bg.GradientStops.Add(new GradientStop(Palette.BgTop, 0));
            bg.GradientStops.Add(new GradientStop(Palette.BgBottom, 1));
            shell.Background = bg;
            shell.BorderBrush = Palette.Hairline(0.30, 0.06);
            shell.BorderThickness = new Thickness(1);
            DropShadowEffect shadow = new DropShadowEffect();
            shadow.BlurRadius = 34; shadow.ShadowDepth = 0; shadow.Opacity = 0.6; shadow.Color = Colors.Black;
            shell.Effect = shadow;
            outer.Children.Add(shell);

            host = new Grid();
            shell.Child = host;
            host.SizeChanged += delegate
            {
                if (host.ActualWidth > 0 && host.ActualHeight > 0)
                    host.Clip = new RectangleGeometry(new Rect(0, 0, host.ActualWidth, host.ActualHeight), 24, 24);
            };

            // ---- liquid light blobs behind the glass
            glows = new Canvas();
            glows.IsHitTestVisible = false;
            host.Children.Add(glows);

            glowMint = MakeBlob(580, Palette.Mint, 0.34);
            glowMint.SetValue(Canvas.LeftProperty, -190.0);
            glowMint.SetValue(Canvas.TopProperty, -230.0);
            glows.Children.Add(glowMint);

            glowEmber = MakeBlob(540, Palette.Ember, 0.30);
            glowEmber.SetValue(Canvas.LeftProperty, 600.0);
            glowEmber.SetValue(Canvas.TopProperty, 330.0);
            glows.Children.Add(glowEmber);

            glowCool = MakeBlob(360, Color.FromRgb(0x4F, 0xB8, 0xE8), 0.20);
            glowCool.SetValue(Canvas.LeftProperty, 360.0);
            glowCool.SetValue(Canvas.TopProperty, -140.0);
            glows.Children.Add(glowCool);

            // ---- content
            Grid content = new Grid();
            content.Margin = new Thickness(28, 20, 28, 22);
            host.Children.Add(content);
            content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(46) });

            Grid titleBar = BuildTitleBar();
            content.Children.Add(titleBar);
            Grid.SetRow(titleBar, 0);

            Grid presetsBar = BuildPresetsBar();
            content.Children.Add(presetsBar);
            Grid.SetRow(presetsBar, 1);

            Grid body = new Grid();
            body.Margin = new Thickness(0, 12, 0, 0);
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(384) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            content.Children.Add(body);
            Grid.SetRow(body, 2);

            StackPanel left = new StackPanel();
            body.Children.Add(left);
            Grid.SetColumn(left, 0);

            StackPanel right = new StackPanel();
            body.Children.Add(right);
            Grid.SetColumn(right, 2);

            left.Children.Add(BuildHeroCard());
            left.Children.Add(BuildThermalCard());

            right.Children.Add(BuildTelemetryCard());
            right.Children.Add(BuildProfileCard());

            Grid footer = BuildFooter();
            content.Children.Add(footer);
            Grid.SetRow(footer, 3);

            StartGlowAnimations();
        }

        // ============================================================ presets bar

        Grid BuildPresetsBar()
        {
            Grid bar = new Grid();
            bar.Margin = new Thickness(0, 8, 0, 0);
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            TextBlock eyebrow = Ui.Mono("PRESETS", 10.5, Palette.Dim, FontWeights.Bold);
            eyebrow.VerticalAlignment = VerticalAlignment.Center;
            eyebrow.Margin = new Thickness(2, 0, 16, 0);
            bar.Children.Add(eyebrow);

            ScrollViewer sc = new ScrollViewer();
            sc.HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
            sc.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
            sc.PanningMode = PanningMode.HorizontalOnly;
            sc.Height = 36;
            sc.VerticalAlignment = VerticalAlignment.Center;
            sc.PreviewMouseWheel += delegate(object s, MouseWheelEventArgs e)
            {
                if (sc.ScrollableWidth > 0)
                {
                    sc.ScrollToHorizontalOffset(sc.HorizontalOffset - Math.Sign(e.Delta) * 72);
                    e.Handled = true;
                }
            };
            bar.Children.Add(sc);
            Grid.SetColumn(sc, 1);

            presetChips = new StackPanel();
            presetChips.Orientation = Orientation.Horizontal;
            presetChips.VerticalAlignment = VerticalAlignment.Center;
            sc.Content = presetChips;

            RebuildPresetChips();
            return bar;
        }

        void RebuildPresetChips()
        {
            presetChips.Children.Clear();
            presetViews.Clear();

            foreach (Preset p in PresetStore.BuiltIns()) AddPresetChip(p);
            foreach (Preset p in customPresets) AddPresetChip(p);

            GlassButton add = new GlassButton("+ New preset", false, Palette.Mint, 34);
            add.CornerRadius = new CornerRadius(17);
            add.Padding = new Thickness(14, 0, 13, 0);
            add.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(add, "Create your own preset");
            add.Clicked += delegate { OpenPresetDialog(null); };
            presetChips.Children.Add(add);

            GlassButton apps = new GlassButton("App profiles", false, Palette.Mint, 34);
            apps.CornerRadius = new CornerRadius(17);
            apps.Padding = new Thickness(14, 0, 13, 0);
            apps.VerticalAlignment = VerticalAlignment.Center;
            apps.Margin = new Thickness(2, 0, 0, 0);
            ToolTipService.SetToolTip(apps, "Pick a preset for each app: it applies when that app is in front and your previous setup returns when you switch away");
            apps.Clicked += delegate { OpenProfilesDialog(); };
            presetChips.Children.Add(apps);

            PaintPresetChips(engine.GetState());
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

        void AddPresetChip(Preset p)
        {
            PresetChipView chip = new PresetChipView(p);
            chip.Clicked += delegate(Preset pr) { SelectPreset(pr); };
            if (!p.BuiltIn)
            {
                chip.RemoveClicked += delegate(Preset pr) { DeletePreset(pr); };
                chip.EditRequested += delegate(Preset pr) { OpenPresetDialog(pr); };
            }
            presetChips.Children.Add(chip);
            presetViews.Add(chip);
        }

        void PaintPresetChips(BoostState st)
        {
            string key = CurrentKey(st);
            string activeName = null;
            if (st.Enabled)
            {
                // explicit last choice wins while the options still match it
                if (selectedPresetName != null && selectedPresetKey == key)
                {
                    for (int i = 0; i < presetViews.Count; i++)
                        if (string.Equals(presetViews[i].Preset.Name, selectedPresetName, StringComparison.OrdinalIgnoreCase)) { activeName = selectedPresetName; break; }
                }
                if (activeName == null)
                {
                    for (int i = 0; i < presetViews.Count; i++)
                        if (presetViews[i].Preset.Key == key) { activeName = presetViews[i].Preset.Name; break; }
                }
                selectedPresetName = activeName;
                selectedPresetKey = activeName == null ? null : key;
            }
            else
            {
                selectedPresetName = null;
                selectedPresetKey = null;
            }

            for (int i = 0; i < presetViews.Count; i++)
            {
                bool on = activeName != null && string.Equals(presetViews[i].Preset.Name, activeName, StringComparison.OrdinalIgnoreCase);
                presetViews[i].SetState(on, st.Turbo);
            }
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
            RebuildPresetChips();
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
            RebuildPresetChips();
            RunEngine((existing == null ? "Applying " : "Updating ") + made.Name + " preset\u2026", delegate { engine.ApplyPreset(made); });
        }

        static Ellipse MakeBlob(double size, Color color, double peakAlpha)
        {
            Ellipse e = new Ellipse();
            e.Width = size; e.Height = size;
            e.IsHitTestVisible = false;
            RadialGradientBrush rg = new RadialGradientBrush();
            rg.Center = new Point(0.5, 0.5);
            rg.GradientOrigin = new Point(0.5, 0.5);
            rg.RadiusX = 0.5; rg.RadiusY = 0.5;
            rg.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(255 * peakAlpha), color.R, color.G, color.B), 0));
            rg.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(255 * peakAlpha * 0.45), color.R, color.G, color.B), 0.45));
            rg.GradientStops.Add(new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1));
            e.Fill = rg;
            return e;
        }

        void StartGlowAnimations()
        {
            // slow liquid drift + breathing opacity, all auto-reversed and forever
            AnimateBlob(glowMint, 0, 90, 16, 0, 60, 19);
            AnimateBlob(glowEmber, 0, -80, 20, 0, -50, 15);
            AnimateBlob(glowCool, 0, -60, 13, 0, 40, 17);
        }

        static void AnimateBlob(Ellipse e, double x1, double x2, double xSec, double y1, double y2, double ySec)
        {
            TranslateTransform tt = new TranslateTransform();
            e.RenderTransform = tt;

            DoubleAnimation ax = new DoubleAnimation(x1, x2, TimeSpan.FromSeconds(xSec));
            ax.AutoReverse = true; ax.RepeatBehavior = RepeatBehavior.Forever;
            ax.EasingFunction = new SineEase() { EasingMode = EasingMode.EaseInOut };
            tt.BeginAnimation(TranslateTransform.XProperty, ax);

            DoubleAnimation ay = new DoubleAnimation(y1, y2, TimeSpan.FromSeconds(ySec));
            ay.AutoReverse = true; ay.RepeatBehavior = RepeatBehavior.Forever;
            ay.EasingFunction = new SineEase() { EasingMode = EasingMode.EaseInOut };
            tt.BeginAnimation(TranslateTransform.YProperty, ay);
        }

        // ============================================================ title bar

        Grid BuildTitleBar()
        {
            Grid bar = new Grid();
            bar.Background = Brushes.Transparent;
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel brand = new StackPanel();
            brand.Orientation = Orientation.Horizontal;
            brand.VerticalAlignment = VerticalAlignment.Center;
            bar.Children.Add(brand);
            Grid.SetColumn(brand, 0);

            Image logo = new Image();
            logo.Width = 26; logo.Height = 26;
            logo.Source = Program.WindowIconBitmap;
            RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
            logo.VerticalAlignment = VerticalAlignment.Center;
            brand.Children.Add(logo);

            TextBlock word = Ui.Txt("OPTIMIZER", 14, Palette.Ink, FontWeights.SemiBold, Palette.Sans);
            word.Margin = new Thickness(10, 1, 0, 0);
            brand.Children.Add(word);

            TextBlock tag = Ui.Mono("BOOST ENGINE", 9.5, Palette.Dim, FontWeights.SemiBold);
            tag.Margin = new Thickness(10, 2, 0, 0);
            tag.VerticalAlignment = VerticalAlignment.Center;
            brand.Children.Add(tag);

            // version label doubles as the manual "check for updates" link
            versionLink = Ui.Mono("v" + UpdateService.CurrentVersionText, 9.5, Palette.Muted, FontWeights.SemiBold);
            versionLink.Margin = new Thickness(12, 2, 0, 0);
            versionLink.VerticalAlignment = VerticalAlignment.Center;
            versionLink.Cursor = Cursors.Hand;
            versionLink.Background = Brushes.Transparent;
            ToolTipService.SetToolTip(versionLink, "Optimizer v" + UpdateService.CurrentVersionText + " \u00B7 click to check for updates \u00B7 right-click for update history");
            versionLink.MouseEnter += delegate { versionLink.Foreground = Palette.B(Palette.Ink); };
            versionLink.MouseLeave += delegate { versionLink.Foreground = Palette.B(Palette.Muted); };
            versionLink.MouseLeftButtonUp += delegate { CheckForUpdatesManually(); };
            versionLink.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; OpenUpdateHistoryDialog(); };
            brand.Children.Add(versionLink);

            // update pill (column 1, right aligned, hidden while there is nothing to say)
            updatePill = new Border();
            updatePill.CornerRadius = new CornerRadius(14);
            updatePill.Height = 28;
            updatePill.Padding = new Thickness(11, 0, 6, 0);
            updatePill.BorderThickness = new Thickness(1);
            updatePill.HorizontalAlignment = HorizontalAlignment.Right;
            updatePill.VerticalAlignment = VerticalAlignment.Center;
            updatePill.Margin = new Thickness(0, 0, 12, 0);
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
            updatePillText = Ui.Mono("", 10, Palette.Ink, FontWeights.Bold);
            updatePillText.Margin = new Thickness(7, 1, 0, 0);
            updatePillText.VerticalAlignment = VerticalAlignment.Center;
            updateRow.Children.Add(updatePillText);
            // opens the "What's new" panel (release notes + Remind me later / Skip this version)
            updateWhatLink = Ui.Mono("WHAT'S NEW", 9.5, Palette.Mint, FontWeights.Bold);
            updateWhatLink.Margin = new Thickness(10, 1, 4, 0);
            updateWhatLink.VerticalAlignment = VerticalAlignment.Center;
            updateWhatLink.Cursor = Cursors.Hand;
            updateWhatLink.Background = Brushes.Transparent;
            updateWhatLink.Visibility = Visibility.Collapsed;
            ToolTipService.SetToolTip(updateWhatLink, "See what changed in this version, or skip it for now");
            updateWhatLink.MouseEnter += delegate { updateWhatLink.Foreground = Palette.B(Palette.Ink); };
            updateWhatLink.MouseLeave += delegate { updateWhatLink.Foreground = Palette.B(curAccent); };
            updateWhatLink.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; };
            updateWhatLink.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; ToggleUpdatePanel(); };
            updateRow.Children.Add(updateWhatLink);
            updateBtn = new GlassButton("Restart & update", true, Palette.Mint, 22);
            updateBtn.CornerRadius = new CornerRadius(11);
            updateBtn.Padding = new Thickness(10, 0, 10, 0);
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

            // status pill
            statusPill = new Border();
            statusPill.CornerRadius = new CornerRadius(14);
            statusPill.Padding = new Thickness(12, 0, 12, 0);
            statusPill.Height = 28;
            statusPill.VerticalAlignment = VerticalAlignment.Center;
            statusPill.BorderThickness = new Thickness(1);
            statusPill.Margin = new Thickness(0, 0, 14, 0);
            StackPanel pillRow = new StackPanel();
            pillRow.Orientation = Orientation.Horizontal;
            pillRow.VerticalAlignment = VerticalAlignment.Center;
            statusPillDot = new Ellipse();
            statusPillDot.Width = 6; statusPillDot.Height = 6;
            statusPillDot.VerticalAlignment = VerticalAlignment.Center;
            pillRow.Children.Add(statusPillDot);
            statusPillText = Ui.Mono("PAUSED", 10.5, Palette.Muted, FontWeights.Bold);
            statusPillText.Margin = new Thickness(8, 1, 0, 0);
            pillRow.Children.Add(statusPillText);
            statusPill.Child = pillRow;
            bar.Children.Add(statusPill);
            Grid.SetColumn(statusPill, 2);

            StackPanel wins = new StackPanel();
            wins.Orientation = Orientation.Horizontal;
            wins.VerticalAlignment = VerticalAlignment.Center;
            bar.Children.Add(wins);
            Grid.SetColumn(wins, 3);

            Border minBtn = TitleButton("\u2013", "Minimise \u2014 hides to the tray, boosting continues", false, delegate { HideToTray(); });
            minBtn.Name = "TitleMin";
            wins.Children.Add(minBtn);

            // left click hides to the tray like minimise; a right click opens the menu that really exits
            Border closeBtn = TitleButton("\u2715", "Hides to the tray \u2014 boosting continues. Right-click to exit Optimizer.", false, delegate { HideToTray(); });
            closeBtn.Name = "TitleClose";
            closeBtn.Margin = new Thickness(6, 0, 0, 0);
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

        static Border TitleButton(string glyph, string tip, bool danger, Action onClick)
        {
            Border b = new Border();
            b.Width = 30; b.Height = 30;
            b.CornerRadius = new CornerRadius(15);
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
                if (danger && (hover || down)) b.Background = Palette.A(Palette.Danger, down ? 1.0 : 0.85);
                else if (hover) b.Background = Palette.A(Colors.White, down ? 0.24 : 0.14);
                else b.Background = Palette.A(Colors.White, 0.04);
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

        // ---- right-click menu on the title-bar close button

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
            card.CornerRadius = new CornerRadius(12);
            card.Background = Palette.B(Palette.BgTop);
            card.BorderBrush = Palette.A(Colors.White, 0.16);
            card.BorderThickness = new Thickness(1);
            DropShadowEffect shadow = new DropShadowEffect();
            shadow.BlurRadius = 18; shadow.ShadowDepth = 0; shadow.Opacity = 0.55; shadow.Color = Colors.Black;
            card.Effect = shadow;

            StackPanel list = new StackPanel();
            list.Margin = new Thickness(6);
            card.Child = list;

            StackPanel exitText = new StackPanel();
            exitText.Children.Add(Ui.Txt("Exit Optimizer", 12.5, Palette.Danger, FontWeights.SemiBold, Palette.Sans));
            TextBlock exitSub = Ui.Wrap(Ui.Txt("Restores your Windows settings and quits", 10.5, Palette.Muted, FontWeights.Normal, Palette.Sans));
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
            line.Background = Palette.A(Colors.White, 0.08);
            list.Children.Add(line);

            StackPanel hideText = new StackPanel();
            hideText.Children.Add(Ui.Txt("Hide to the tray", 12.5, Palette.Ink, FontWeights.Normal, Palette.Sans));
            TextBlock hideSub = Ui.Wrap(Ui.Txt("Keep boosting in the background", 10.5, Palette.Muted, FontWeights.Normal, Palette.Sans));
            hideSub.Margin = new Thickness(0, 1, 0, 0);
            hideText.Children.Add(hideSub);
            list.Children.Add(CloseMenuItem(hideText, Palette.Mint, delegate
            {
                closeMenu.IsOpen = false;
                HideToTray();
            }));

            closeMenu.Child = card;
        }

        static Border CloseMenuItem(UIElement content, Color hoverAccent, Action onClick)
        {
            Border item = new Border();
            item.CornerRadius = new CornerRadius(8);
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

        // ============================================================ left column

        StackPanel BuildHeroCard()
        {
            GlassCard card = new GlassCard(22);

            StackPanel sp = new StackPanel();
            card.Child = sp;

            modeSeg = new ModeSegment(340, 46);
            modeSeg.HorizontalAlignment = HorizontalAlignment.Left;
            modeSeg.Changed += delegate(bool turbo)
            {
                RunEngine(turbo ? "Switching to Turbo profile\u2026" : "Switching to Safe profile\u2026",
                    delegate { engine.SetMode(turbo ? "turbo" : "safe"); });
            };
            sp.Children.Add(modeSeg);

            titleText = Ui.Txt("Safe boost", 31, Palette.Ink, FontWeights.SemiBold, Palette.Sans);
            titleText.Margin = new Thickness(0, 20, 0, 0);
            sp.Children.Add(titleText);

            subText = Ui.Wrap(Ui.Txt("", 12.5, Palette.Muted, FontWeights.Normal, Palette.Sans));
            subText.Margin = new Thickness(0, 6, 0, 0);
            sp.Children.Add(subText);

            Grid master = new Grid();
            master.Margin = new Thickness(0, 18, 0, 0);
            master.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            master.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(master);

            StackPanel masterL = new StackPanel();
            masterL.VerticalAlignment = VerticalAlignment.Center;
            master.Children.Add(masterL);
            TextBlock masterTitle = Ui.Txt("Boost active", 14.5, Palette.Ink, FontWeights.SemiBold, Palette.Sans);
            masterL.Children.Add(masterTitle);
            masterStatus = Ui.Mono("", 10.5, Palette.Muted, FontWeights.Normal);
            masterStatus.Margin = new Thickness(0, 4, 0, 0);
            masterL.Children.Add(masterStatus);

            masterSwitch = new ToggleSwitch(56, 30, Palette.Mint, Palette.MintDeep);
            masterSwitch.HorizontalAlignment = HorizontalAlignment.Right;
            masterSwitch.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(masterSwitch, "Master switch. Turning it off restores every Windows setting Optimizer changed.");
            masterSwitch.Toggled += delegate(bool on)
            {
                RunEngine(on ? "Boosting\u2026" : "Restoring Windows settings\u2026", delegate { engine.SetEnabled(on); });
            };
            master.Children.Add(masterSwitch);
            Grid.SetColumn(masterSwitch, 1);

            lastAppliedText = Ui.Mono("", 10, Palette.Dim, FontWeights.Normal);
            lastAppliedText.Margin = new Thickness(0, 14, 0, 0);
            sp.Children.Add(lastAppliedText);

            noticeText = Ui.Wrap(Ui.Txt("", 11, Palette.Amber, FontWeights.Normal, Palette.Sans));
            noticeText.Margin = new Thickness(0, 6, 0, 0);
            sp.Children.Add(noticeText);

            return WrapCard(card);
        }

        static StackPanel WrapCard(UIElement card)
        {
            StackPanel holder = new StackPanel();
            holder.Children.Add(card);
            return holder;
        }

        StackPanel BuildThermalCard()
        {
            GlassCard card = new GlassCard(20);
            card.Margin = new Thickness(0, 16, 0, 0);
            StackPanel sp = new StackPanel();
            card.Child = sp;

            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(head);

            StackPanel hl = new StackPanel();
            hl.Children.Add(Ui.Txt("Thermal guard", 14.5, Palette.Ink, FontWeights.SemiBold, Palette.Sans));
            TextBlock hs = Ui.Txt("Cuts clocks before the chip overheats", 11, Palette.Muted, FontWeights.Normal, Palette.Sans);
            hs.Margin = new Thickness(0, 3, 0, 0);
            hl.Children.Add(hs);
            head.Children.Add(hl);

            thermalSwitch = new ToggleSwitch(44, 24, Palette.Mint, Palette.MintDeep);
            thermalSwitch.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(thermalSwitch, "Automatically lowers the CPU limit when it gets too hot");
            thermalSwitch.Toggled += delegate(bool on)
            {
                RunEngine(on ? "Arming thermal guard\u2026" : "Disarming thermal guard\u2026", delegate { engine.SetThermalGuard(on); });
            };
            head.Children.Add(thermalSwitch);
            Grid.SetColumn(thermalSwitch, 1);

            Grid readout = new Grid();
            readout.Margin = new Thickness(0, 12, 0, 0);
            readout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            readout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            readout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(readout);

            tempValue = Ui.Mono("\u2014\u00B0C", 34, Palette.Ink, FontWeights.SemiBold);
            tempValue.Margin = new Thickness(0, 0, 14, 0);
            readout.Children.Add(tempValue);

            StackPanel rr = new StackPanel();
            rr.VerticalAlignment = VerticalAlignment.Center;
            readout.Children.Add(rr);
            Grid.SetColumn(rr, 2);
            tempStatus = Ui.Mono("ARMED", 11, Palette.Mint, FontWeights.Bold);
            tempStatus.HorizontalAlignment = HorizontalAlignment.Right;
            rr.Children.Add(tempStatus);
            tempLimitText = Ui.Mono("", 10, Palette.Dim, FontWeights.Normal);
            tempLimitText.Margin = new Thickness(0, 4, 0, 0);
            tempLimitText.HorizontalAlignment = HorizontalAlignment.Right;
            rr.Children.Add(tempLimitText);

            tempNoteText = Ui.Wrap(Ui.Txt("", 11, Palette.Amber, FontWeights.Normal, Palette.Sans));
            tempNoteText.Margin = new Thickness(0, 8, 0, 0);
            sp.Children.Add(tempNoteText);

            elevateBtn = new GlassButton("Restart as administrator", false, Palette.Mint, 30);
            elevateBtn.HorizontalAlignment = HorizontalAlignment.Left;
            elevateBtn.Margin = new Thickness(0, 10, 0, 0);
            ToolTipService.SetToolTip(elevateBtn, "Reads the real CPU temperature sensor and can create the Ultimate Performance plan");
            elevateBtn.Clicked += delegate { Program.RestartElevated(); };
            sp.Children.Add(elevateBtn);

            return WrapCard(card);
        }

        // ============================================================ right column

        StackPanel BuildTelemetryCard()
        {
            GlassCard card = new GlassCard(20);
            StackPanel sp = new StackPanel();
            card.Child = sp;

            sp.Children.Add(Eyebrow("LIVE TELEMETRY"));

            Grid metrics = new Grid();
            metrics.Margin = new Thickness(0, 14, 0, 0);
            for (int i = 0; i < 3; i++) metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            sp.Children.Add(metrics);

            TextBlock s1, s2, s3;
            StackPanel cpuCol = MetricColumn("CPU LOAD", out cpuValue, out cpuTrack, out cpuFill, out s1);
            metrics.Children.Add(cpuCol);

            StackPanel tempCol = MetricColumn("CPU TEMP", out tempMetricValue, out tempTrack, out tempFill, out s2);
            tempCol.Margin = new Thickness(16, 0, 16, 0);
            metrics.Children.Add(tempCol);
            Grid.SetColumn(tempCol, 1);

            StackPanel memCol = MetricColumn("MEMORY", out memValue, out memTrack, out memFill, out s3);
            metrics.Children.Add(memCol);
            Grid.SetColumn(memCol, 2);
            cpuSubBlock = s1;
            tempSubBlock = s2;
            memSubBlock = s3;

            Border divider = new Border();
            divider.Height = 1;
            divider.Background = Palette.A(Colors.White, 0.08);
            divider.Margin = new Thickness(0, 16, 0, 0);
            sp.Children.Add(divider);

            Grid fgHead = new Grid();
            fgHead.Margin = new Thickness(0, 14, 0, 0);
            fgHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            fgHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(fgHead);
            fgHead.Children.Add(Eyebrow("ACTIVE APP"));

            fgChip = new Border();
            fgChip.CornerRadius = new CornerRadius(11);
            fgChip.Height = 22;
            fgChip.Padding = new Thickness(10, 0, 10, 0);
            fgChip.BorderThickness = new Thickness(1);
            fgChipText = Ui.Mono("", 9.5, Palette.Muted, FontWeights.Bold);
            fgChip.Child = fgChipText;
            fgHead.Children.Add(fgChip);
            Grid.SetColumn(fgChip, 1);

            fgName = Ui.Txt("\u2014", 17, Palette.Ink, FontWeights.SemiBold, Palette.Sans);
            fgName.Margin = new Thickness(0, 8, 0, 0);
            sp.Children.Add(fgName);

            fgPriority = Ui.Mono("", 10.5, Palette.Muted, FontWeights.Normal);
            fgPriority.Margin = new Thickness(0, 3, 0, 0);
            sp.Children.Add(fgPriority);

            return WrapCard(card);
        }

        TextBlock cpuSubBlock, tempSubBlock, memSubBlock;

        StackPanel MetricColumn(string label, out TextBlock value, out Border track, out Border fill, out TextBlock sub)
        {
            StackPanel col = new StackPanel();
            TextBlock l = Ui.Mono(label, 10, Palette.Dim, FontWeights.Bold);
            col.Children.Add(l);
            value = Ui.Mono("\u2014", 26, Palette.Ink, FontWeights.SemiBold);
            value.Margin = new Thickness(0, 5, 0, 0);
            col.Children.Add(value);
            track = new Border();
            track.Height = 4;
            track.CornerRadius = new CornerRadius(2);
            track.Background = Palette.A(Colors.White, 0.10);
            track.Margin = new Thickness(0, 9, 0, 0);
            fill = new Border();
            fill.CornerRadius = new CornerRadius(2);
            fill.HorizontalAlignment = HorizontalAlignment.Left;
            fill.Width = 0;
            fill.Background = Palette.HGrad(Palette.Mint, Palette.MintDeep);
            track.Child = fill;
            col.Children.Add(track);
            sub = Ui.Mono("", 10, Palette.Dim, FontWeights.Normal);
            sub.Margin = new Thickness(0, 7, 0, 0);
            sub.Text = " ";
            col.Children.Add(sub);
            return col;
        }

        static TextBlock Eyebrow(string text)
        {
            return Ui.Mono(text, 10.5, Palette.Dim, FontWeights.Bold);
        }

        StackPanel BuildProfileCard()
        {
            GlassCard card = new GlassCard(20);
            card.Margin = new Thickness(0, 16, 0, 0);
            StackPanel sp = new StackPanel();
            card.Child = sp;

            sp.Children.Add(Eyebrow("BOOST PROFILE"));

            StackPanel rows = new StackPanel();
            rows.Margin = new Thickness(0, 8, 0, 0);
            sp.Children.Add(rows);

            ToggleSwitch dummy;
            rows.Children.Add(ProfileRow("Power plan", out valPower, out dotPower, null, out dummy));
            rows.Children.Add(Divider());
            rows.Children.Add(ProfileRow("System timer", out valTimer, out dotTimer, null, out dummy));
            rows.Children.Add(Divider());
            rows.Children.Add(ProfileRow("Game Mode + DVR off", out valGame, out dotGame, "game", out gameSwitch));
            rows.Children.Add(Divider());
            rows.Children.Add(ProfileRow("Foreground priority", out valFg, out dotFg, "fg", out fgSwitch));
            rows.Children.Add(Divider());
            rows.Children.Add(ProfileRow("Thermal guard", out valThermal, out dotThermal, null, out dummy));
            rows.Children.Add(Divider());
            rows.Children.Add(ProfileRow("Crash guard", out valCrash, out dotCrash, "crash", out crashSwitch));

            return WrapCard(card);
        }

        static Border Divider()
        {
            Border d = new Border();
            d.Height = 1;
            d.Background = Palette.A(Colors.White, 0.06);
            d.Margin = new Thickness(0, 2, 0, 2);
            return d;
        }

        Grid ProfileRow(string label, out TextBlock value, out Ellipse dot, string switchKind, out ToggleSwitch sw)
        {
            sw = null;
            Grid row = new Grid();
            row.Height = 38;
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            dot = new Ellipse();
            dot.Width = 6; dot.Height = 6;
            dot.Fill = Palette.A(Palette.Mint, 0.9);
            dot.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(dot);

            TextBlock l = Ui.Txt(label, 13, Palette.Ink, FontWeights.Normal, Palette.Sans);
            l.Margin = new Thickness(11, 0, 0, 0);
            l.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(l);
            Grid.SetColumn(l, 1);

            value = Ui.Mono("", 11.5, Palette.Mint, FontWeights.SemiBold);
            value.VerticalAlignment = VerticalAlignment.Center;

            if (switchKind == null)
            {
                value.HorizontalAlignment = HorizontalAlignment.Right;
                value.Margin = new Thickness(8, 0, 0, 0);
                row.Children.Add(value);
                Grid.SetColumn(value, 2);
            }
            else
            {
                StackPanel right = new StackPanel();
                right.Orientation = Orientation.Horizontal;
                right.VerticalAlignment = VerticalAlignment.Center;
                right.HorizontalAlignment = HorizontalAlignment.Right;
                value.Margin = new Thickness(0, 0, 10, 0);
                right.Children.Add(value);

                sw = new ToggleSwitch(40, 22, Palette.Mint, Palette.MintDeep);
                sw.VerticalAlignment = VerticalAlignment.Center;
                right.Children.Add(sw);

                row.Children.Add(right);
                Grid.SetColumn(right, 2);

                if (switchKind == "game")
                {
                    ToolTipService.SetToolTip(sw, "Turns Windows Game Mode on and background Game DVR capture off");
                    sw.Toggled += delegate(bool on) { RunEngine(on ? "Enabling Game Mode\u2026" : "Restoring capture settings\u2026", delegate { engine.SetGameTweaks(on); }); };
                }
                else if (switchKind == "crash")
                {
                    ToolTipService.SetToolTip(sw, "Watches for a likely crash (pegged CPU, no free memory, extreme heat). If it sees one coming it lowers everything and saves a PDF report for a repair shop");
                    sw.Toggled += delegate(bool on) { RunEngine(on ? "Arming crash guard\u2026" : "Disarming crash guard\u2026", delegate { engine.SetCrashGuard(on); }); };
                }
                else
                {
                    ToolTipService.SetToolTip(sw, "Raises the priority of whichever app is in front");
                    sw.Toggled += delegate(bool on) { RunEngine(on ? "Enabling priority boost\u2026" : "Disabling priority boost\u2026", delegate { engine.SetBoostForeground(on); }); };
                }
            }
            return row;
        }

        // ============================================================ footer

        Grid BuildFooter()
        {
            Grid f = new Grid();
            f.Margin = new Thickness(0, 12, 0, 0);
            f.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            f.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            f.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel leftRow = new StackPanel();
            leftRow.Orientation = Orientation.Horizontal;
            leftRow.VerticalAlignment = VerticalAlignment.Center;
            f.Children.Add(leftRow);

            // every preference (Start with Windows, Auto-update, Crash guard, auto rules, hotkey) lives in Settings
            GlassButton settingsBtn = new GlassButton("Settings", false, Palette.Mint, 30);
            settingsBtn.CornerRadius = new CornerRadius(15);
            settingsBtn.Padding = new Thickness(12, 0, 12, 0);
            settingsBtn.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(settingsBtn, "Auto rules, the one-key hotkey, Start with Windows, Auto-update and Crash guard");
            settingsBtn.Clicked += delegate { OpenSettingsDialog(); };
            leftRow.Children.Add(settingsBtn);

            reportsBtn = new GlassButton("Crash reports", false, Palette.Mint, 30);
            reportsBtn.CornerRadius = new CornerRadius(15);
            reportsBtn.Padding = new Thickness(12, 0, 12, 0);
            reportsBtn.Margin = new Thickness(8, 0, 0, 0);
            reportsBtn.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(reportsBtn, "Open the reports the Crash Guard wrote \u2014 each one is a PDF you can give to a repair shop");
            reportsBtn.Clicked += delegate { OpenReportsDialog(); };
            leftRow.Children.Add(reportsBtn);

            StackPanel rightRow = new StackPanel();
            rightRow.Orientation = Orientation.Horizontal;
            rightRow.VerticalAlignment = VerticalAlignment.Center;
            f.Children.Add(rightRow);
            Grid.SetColumn(rightRow, 2);

            TextBlock hint = Ui.Mono("\u2013 hides to tray \u00B7 right-click \u2715 to exit", 10, Palette.Dim, FontWeights.Normal);
            hint.Margin = new Thickness(0, 0, 14, 0);
            hint.VerticalAlignment = VerticalAlignment.Center;
            rightRow.Children.Add(hint);

            restoreBtn = new GlassButton("Restore Windows defaults", false, Palette.Mint, 34);
            restoreBtn.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(restoreBtn, "Undo every change Optimizer made and pause boosting");
            restoreBtn.Clicked += delegate
            {
                RunEngine("Restoring Windows defaults\u2026", delegate { engine.RestoreDefaults(); });
            };
            rightRow.Children.Add(restoreBtn);

            return f;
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

        // ---- "What's new" panel: a glass flyout under the update pill with the release notes from the feed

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
            card.CornerRadius = new CornerRadius(18);
            LinearGradientBrush bg = new LinearGradientBrush();
            bg.StartPoint = new Point(0, 0);
            bg.EndPoint = new Point(1, 1);
            bg.GradientStops.Add(new GradientStop(Palette.BgTop, 0));
            bg.GradientStops.Add(new GradientStop(Palette.BgBottom, 1));
            card.Background = bg;
            card.BorderBrush = Palette.Hairline(0.30, 0.06);
            card.BorderThickness = new Thickness(1);
            DropShadowEffect shadow = new DropShadowEffect();
            shadow.BlurRadius = 26; shadow.ShadowDepth = 0; shadow.Opacity = 0.6; shadow.Color = Colors.Black;
            card.Effect = shadow;

            StackPanel sp = new StackPanel();
            sp.Margin = new Thickness(20, 16, 20, 16);
            card.Child = sp;

            TextBlock eyebrow = Ui.Mono("WHAT'S NEW", 10, Palette.Dim, FontWeights.Bold);
            sp.Children.Add(eyebrow);

            updatePanelTitle = Ui.Txt("Optimizer update", 19, Palette.Ink, FontWeights.SemiBold, Palette.Sans);
            updatePanelTitle.Margin = new Thickness(0, 3, 0, 0);
            updatePanelTitle.TextTrimming = TextTrimming.CharacterEllipsis;
            sp.Children.Add(updatePanelTitle);

            Border rule = new Border();
            rule.Height = 1;
            rule.Background = Palette.A(Colors.White, 0.08);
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
            updatePanelNotes.FontSize = 12.5;
            updatePanelNotes.Foreground = Palette.A(Palette.Ink, 0.86);
            updatePanelNotes.TextWrapping = TextWrapping.Wrap;
            updatePanelNotes.LineHeight = 19;
            updatePanelNotes.Margin = new Thickness(0, 0, 10, 0);
            scroll.Content = updatePanelNotes;

            StackPanel actions = new StackPanel();
            actions.Orientation = Orientation.Horizontal;
            actions.Margin = new Thickness(0, 14, 0, 0);
            sp.Children.Add(actions);

            updatePanelRestart = new GlassButton("Restart & update", true, Palette.Mint, 30);
            updatePanelRestart.CornerRadius = new CornerRadius(11);
            updatePanelRestart.Padding = new Thickness(10, 0, 10, 0);
            updatePanelRestart.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(updatePanelRestart, "Restart Optimizer now on the new version");
            updatePanelRestart.Clicked += delegate { updatePopup.IsOpen = false; RestartForUpdate(); };
            actions.Children.Add(updatePanelRestart);

            GlassButton later = new GlassButton("Remind me later", false, Palette.Mint, 30);
            later.CornerRadius = new CornerRadius(11);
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

            GlassButton skip = new GlassButton("Skip this version", false, Palette.Mint, 30);
            skip.CornerRadius = new CornerRadius(11);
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

            TextBlock historyLink = Ui.Mono("UPDATE HISTORY", 9.5, Palette.Muted, FontWeights.Bold);
            historyLink.HorizontalAlignment = HorizontalAlignment.Left;
            historyLink.VerticalAlignment = VerticalAlignment.Center;
            historyLink.Cursor = Cursors.Hand;
            historyLink.Background = Brushes.Transparent;
            historyLink.MouseEnter += delegate { historyLink.Foreground = Palette.B(Palette.Ink); };
            historyLink.MouseLeave += delegate { historyLink.Foreground = Palette.B(Palette.Muted); };
            historyLink.MouseLeftButtonUp += delegate { updatePopup.IsOpen = false; OpenUpdateHistoryDialog(); };
            foot.Children.Add(historyLink);

            updatePanelVersions = Ui.Mono("", 9.5, Palette.Dim, FontWeights.Normal);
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
            updatePanelRestart.SetAccent(curAccent);
            updatePanelVersions.Text = "v" + UpdateService.CurrentVersionText + "  \u2192  v" + ver;
            // line the card's right edge up with the pill's right edge: PlacementMode.Bottom lines the popup's
            // left edge up with the pill's left edge, and the popup is 18px (shadow margin) wider than the card
            double pillWidth = updatePill.ActualWidth > 0 ? updatePill.ActualWidth : 340;
            updatePopup.HorizontalOffset = pillWidth - UpdateCardWidth - UpdateCardInset;
            updatePopup.IsOpen = true;
        }

        /// <summary>Paints the title-bar update pill from the UpdateService state.</summary>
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
                    else { msg = "CHECKING FOR UPDATES\u2026"; tone = Palette.Muted; }
                    break;
                case UpdatePhase.Downloading:
                    msg = "DOWNLOADING v" + st.LatestVersion + " \u00B7 " + st.Progress + "%";
                    tone = Palette.Amber;
                    break;
                case UpdatePhase.Ready:
                    if (st.Snoozed)
                    {
                        visible = false; // "Remind me later": still ready, just out of sight until the snooze ends
                    }
                    else
                    {
                        msg = "UPDATE v" + st.LatestVersion + " READY";
                        tone = curAccent;
                        showBtn = true;
                        showWhat = true;
                    }
                    break;
                case UpdatePhase.UpToDate:
                    msg = "UP TO DATE \u00B7 v" + UpdateService.CurrentVersionText;
                    tone = Palette.Mint;
                    break;
                case UpdatePhase.Failed:
                    msg = string.IsNullOrEmpty(st.Message) ? "UPDATE CHECK FAILED" : st.Message.ToUpperInvariant();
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
            updatePill.BorderBrush = Palette.A(tone, 0.34);
            updatePill.Padding = new Thickness(11, 0, showBtn ? 4 : 11, 0);
            updateDot.Fill = Palette.B(tone);
            updateWhatLink.Visibility = showWhat ? Visibility.Visible : Visibility.Collapsed;
            if (showWhat) updateWhatLink.Foreground = Palette.B(tone);
            updatePill.Cursor = showWhat ? Cursors.Hand : null;
            updateBtn.Visibility = showBtn ? Visibility.Visible : Visibility.Collapsed;
            if (showBtn) updateBtn.SetAccent(curAccent);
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

                engine.UpdateThermal(latestTemp, hasLatestTemp, telemetry.CpuPercent);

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
                        "Optimizer lowered everything and saved a repair-shop report. Open it from Crash reports.");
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
            Color accent = turbo ? Palette.Ember : Palette.Mint;
            Color accentDeep = turbo ? Palette.EmberDeep : Palette.MintDeep;
            curAccent = accent;
            curAccentDeep = accentDeep;

            // ---- toggles / segment
            modeSeg.SetTurbo(turbo, !firstRefresh && turbo != lastTurboShown);
            masterSwitch.SetOn(st.Enabled, !firstRefresh);
            thermalSwitch.SetOn(st.ThermalGuard, !firstRefresh);
            gameSwitch.SetOn(st.GameTweaks, !firstRefresh);
            fgSwitch.SetOn(st.BoostForeground, !firstRefresh);
            crashSwitch.SetOn(st.CrashGuardEnabled, !firstRefresh);

            // ---- accent driven look
            if (turbo != lastTurboShown || firstRefresh)
            {
                glowEmber.Opacity = turbo ? 1.0 : 0.30;
                AnimateOpacity(glowEmber, turbo ? 1.0 : 0.30, 500);
                Color pillAccent = st.Enabled ? accent : Palette.Dim;
                statusPill.Background = Palette.A(pillAccent, 0.12);
                statusPill.BorderBrush = Palette.A(pillAccent, 0.42);
                statusPillDot.Fill = Palette.B(pillAccent);
            }

            // ---- hero
            if (st.Enabled)
            {
                titleText.Text = turbo ? "Turbo boost" : "Safe boost";
                subText.Text = turbo
                    ? "Maximum clocks, a 1 ms system timer and high priority for the app in front. Thermal guard stays on."
                    : "Foreground priority, Game Mode and steady thermals. Nothing aggressive, everything reversible.";
                masterStatus.Text = turbo ? "On \u00B7 Turbo profile" : "On \u00B7 Safe profile";
            }
            else
            {
                titleText.Text = "Boost paused";
                subText.Text = "Windows is running on its own settings. Flip the switch and Optimizer re-applies your profile.";
                masterStatus.Text = "Off \u00B7 nothing changed";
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

            // ---- status pill
            if (st.CrashGuardActive)
            {
                statusPillText.Text = "CRASH GUARD \u00B7 PROTECTING";
                statusPillText.Foreground = Palette.B(Palette.Danger);
            }
            else if (st.Enabled)
            {
                if (st.ThermalThrottled || st.ThermalHot) { statusPillText.Text = "ACTIVE \u00B7 COOLING"; statusPillText.Foreground = Palette.B(Palette.Amber); }
                else { statusPillText.Text = turbo ? "ACTIVE \u00B7 TURBO" : "ACTIVE \u00B7 SAFE"; statusPillText.Foreground = Palette.B(accent); }
            }
            else
            {
                statusPillText.Text = "PAUSED";
                statusPillText.Foreground = Palette.B(Palette.Muted);
            }

            // ---- thermal card
            if (double.IsNaN(st.TempC)) tempValue.Text = "\u2014\u00B0C";
            else tempValue.Text = Math.Round(st.TempC).ToString("0") + "\u00B0C";
            tempValue.Foreground = Palette.B(st.ThermalThrottled ? Palette.Danger : Palette.Ink);

            if (!st.ThermalGuard) { tempStatus.Text = "OFF"; tempStatus.Foreground = Palette.B(Palette.Dim); }
            else if (st.ThermalThrottled) { tempStatus.Text = "THROTTLED \u00B7 COOLING"; tempStatus.Foreground = Palette.B(Palette.Danger); }
            else if (!st.Enabled) { tempStatus.Text = "STANDBY"; tempStatus.Foreground = Palette.B(Palette.Muted); }
            else if (!string.IsNullOrEmpty(st.TempNote)) { tempStatus.Text = "LOAD GUARD"; tempStatus.Foreground = Palette.B(Palette.Amber); }
            else { tempStatus.Text = "ARMED"; tempStatus.Foreground = Palette.B(Palette.Mint); }
            tempLimitText.Text = "Throttles at " + st.ThermalLimit + "\u00B0C \u00B7 resumes at " + Math.Max(60, st.ThermalLimit - 8) + "\u00B0C";

            string note = st.ThermalGuard ? st.TempNote : "";
            if (note != tempNoteText.Text) tempNoteText.Text = note;
            elevateBtn.Visibility = st.Admin ? Visibility.Collapsed : Visibility.Visible;
            elevateBtn.Margin = new Thickness(0, string.IsNullOrEmpty(note) ? 8 : 6, 0, 0);

            // ---- telemetry numbers
            cpuPct = telemetry.CpuPercent;
            memPct = telemetry.MemPercent;
            tempFrac = double.IsNaN(st.TempC) ? 0 : Math.Max(0, Math.Min(1, st.TempC / 100.0));

            cpuValue.Text = Math.Round(cpuPct).ToString("0") + "%";
            memValue.Text = Math.Round(memPct).ToString("0") + "%";
            tempMetricValue.Text = double.IsNaN(st.TempC) ? "\u2014" : Math.Round(st.TempC).ToString("0") + "\u00B0";
            if (memSubBlock != null)
                memSubBlock.Text = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.0} / {1:0.0} GB used", telemetry.MemUsed / 1073741824.0, telemetry.MemTotal / 1073741824.0);
            if (cpuSubBlock != null)
                cpuSubBlock.Text = st.Enabled ? (st.Turbo ? "Turbo priority" : "Safe priority") : "Not boosting";
            if (tempSubBlock != null)
            {
                if (double.IsNaN(st.TempC)) tempSubBlock.Text = st.Admin ? "No sensor" : "Needs admin";
                else tempSubBlock.Text = st.TempC >= st.ThermalLimit ? "Over limit" : "Normal";
            }
            ApplyBarWidths(accentDeep, turbo);
            UpdateForegroundLabels(st);

            // ---- profile rows
            valPower.Text = st.Enabled ? st.ActivePlanLabel : "Paused";
            valTimer.Text = st.TimerOn ? "1.0 ms" : "Default";
            valFg.Text = !st.BoostForeground ? "Off" : (string.IsNullOrEmpty(st.BoostPriority) ? "Standby" : st.BoostPriority);
            valGame.Visibility = Visibility.Collapsed;
            if (!st.ThermalGuard) valThermal.Text = "Off";
            else if (st.ThermalThrottled) valThermal.Text = "Cooling \u00B7 92% cap";
            else valThermal.Text = "Armed \u00B7 " + st.ThermalLimit + "\u00B0C";

            Color onCol = accent;
            Color offCol = Palette.Dim;
            valPower.Foreground = Palette.B(st.Enabled ? onCol : offCol);
            valTimer.Foreground = Palette.B(st.TimerOn ? accent : offCol);
            valFg.Foreground = Palette.B(st.BoostForeground ? accent : offCol);
            valThermal.Foreground = Palette.B(st.ThermalThrottled ? Palette.Danger : (st.ThermalGuard ? accent : offCol));
            dotPower.Fill = Palette.A(st.Enabled ? onCol : offCol, 0.95);
            dotTimer.Fill = Palette.A(st.TimerOn ? accent : offCol, 0.95);
            dotGame.Fill = Palette.A(st.GameTweaks && st.Enabled ? accent : offCol, 0.95);
            dotFg.Fill = Palette.A(st.BoostForeground && st.Enabled ? accent : offCol, 0.95);
            dotThermal.Fill = Palette.A(st.ThermalThrottled ? Palette.Danger : (st.ThermalGuard ? accent : offCol), 0.95);

            // ---- crash guard row
            if (!st.CrashGuardEnabled)
            {
                valCrash.Text = "Off";
                valCrash.Foreground = Palette.B(offCol);
                dotCrash.Fill = Palette.A(offCol, 0.95);
            }
            else if (st.CrashGuardActive)
            {
                valCrash.Text = "ACTIVE \u00B7 risk " + st.CrashScore;
                valCrash.Foreground = Palette.B(Palette.Danger);
                dotCrash.Fill = Palette.A(Palette.Danger, 0.95);
            }
            else
            {
                valCrash.Text = "Armed";
                valCrash.Foreground = Palette.B(accent);
                dotCrash.Fill = Palette.A(accent, 0.95);
            }

            // game / fg switch accent follows mode
            gameSwitch.SetAccent(accent, accentDeep);
            fgSwitch.SetAccent(accent, accentDeep);
            masterSwitch.SetAccent(accent, accentDeep);

            if (reportsBtn != null && (firstRefresh || reportsLabelCount != st.CrashIncidentCount))
            {
                reportsLabelCount = st.CrashIncidentCount;
                int onDisk = CrashReportStore.Count();
                reportsBtn.SetText(onDisk > 0 ? "Crash reports \u00B7 " + onDisk : "Crash reports");
            }

            PaintPresetChips(st);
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
                Color pc = st.Turbo ? Palette.Ember : Palette.Mint;
                fgChipText.Text = "PROFILE \u00B7 " + st.ActiveProfilePreset.ToUpperInvariant();
                fgChipText.Foreground = Palette.B(pc);
                fgChip.Background = Palette.A(pc, 0.12);
                fgChip.BorderBrush = Palette.A(pc, 0.4);
                fgPriority.Text = "pid " + fg.Pid + (string.IsNullOrEmpty(fg.PriorityName) ? "" : " \u00B7 priority " + fg.PriorityName) + " \u00B7 " + st.ActiveProfilePreset + " preset applied";
            }
            else if (boosted)
            {
                fgChipText.Text = st.Turbo ? "BOOSTED \u00B7 HIGH" : "BOOSTED \u00B7 ABOVE NORMAL";
                fgChipText.Foreground = Palette.B(st.Turbo ? Palette.Ember : Palette.Mint);
                fgChip.Background = Palette.A(st.Turbo ? Palette.Ember : Palette.Mint, 0.12);
                fgChip.BorderBrush = Palette.A(st.Turbo ? Palette.Ember : Palette.Mint, 0.4);
                fgPriority.Text = "pid " + fg.Pid + " \u00B7 priority " + st.BoostPriority + " (raised by Optimizer)";
            }
            else if (st.Enabled && st.BoostForeground && !string.IsNullOrEmpty(st.BoostProcess) && fg.Name == st.BoostProcess && string.IsNullOrEmpty(st.BoostPriority))
            {
                fgChipText.Text = "ELEVATED APP";
                fgChipText.Foreground = Palette.B(Palette.Muted);
                fgChip.Background = Palette.A(Colors.White, 0.06);
                fgChip.BorderBrush = Palette.A(Colors.White, 0.18);
                fgPriority.Text = "pid " + fg.Pid + " \u00B7 Windows blocks priority changes for admin apps";
            }
            else
            {
                fgChipText.Text = "NOT BOOSTED";
                fgChipText.Foreground = Palette.B(Palette.Dim);
                fgChip.Background = Palette.A(Colors.White, 0.04);
                fgChip.BorderBrush = Palette.A(Colors.White, 0.12);
                fgPriority.Text = string.IsNullOrEmpty(fg.Name) ? "" : ("pid " + fg.Pid + (string.IsNullOrEmpty(fg.PriorityName) ? "" : " \u00B7 priority " + fg.PriorityName));
            }
        }

        void ApplyBarWidths(Color accentDeep, bool turbo)
        {
            Color a = turbo ? Palette.Ember : Palette.Mint;
            cpuFill.Background = Palette.HGrad(a, accentDeep);
            memFill.Background = Palette.HGrad(a, accentDeep);
            Color hot = tempFrac >= 0.88 ? Palette.Danger : (tempFrac >= 0.75 ? Palette.Amber : a);
            tempFill.Background = Palette.HGrad(hot, accentDeep);
            SetFill(cpuTrack, cpuFill, cpuPct / 100.0);
            SetFill(memTrack, memFill, memPct / 100.0);
            SetFill(tempTrack, tempFill, tempFrac);
        }

        static void SetFill(Border track, Border fill, double frac)
        {
            double w = track.ActualWidth;
            if (w <= 0) w = 100;
            double target = Math.Round(w * Math.Max(0, Math.Min(1, frac)));
            if (Math.Abs(fill.Width - target) > 0.5)
            {
                DoubleAnimation da = new DoubleAnimation(target, TimeSpan.FromMilliseconds(350));
                da.EasingFunction = new CubicEase() { EasingMode = EasingMode.EaseOut };
                fill.BeginAnimation(FrameworkElement.WidthProperty, da);
            }
        }

        static void AnimateOpacity(UIElement el, double to, int ms)
        {
            DoubleAnimation da = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms));
            el.BeginAnimation(OpacityProperty, da);
        }
    }
}
