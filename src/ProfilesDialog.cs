using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Optimizer
{
    /// <summary>
    /// Modal glass dialog for per-app profiles: pick an exe and the preset it should switch to.
    /// Every add/remove is saved straight away (profiles.ini), so closing the dialog keeps the changes.
    /// </summary>
    public sealed class ProfilesDialog : Window
    {
        readonly BoostEngine engine;
        readonly List<Preset> presets = new List<Preset>();
        List<AppProfile> rules;

        TextBox appBox;
        Border appWrap;
        TextBlock errorText;
        TextBlock countText, emptyText;
        StackPanel ruleList;
        WrapPanel presetWrap;
        readonly Dictionary<string, PresetChipView> chips = new Dictionary<string, PresetChipView>(StringComparer.OrdinalIgnoreCase);
        string selectedPreset = "";

        public ProfilesDialog(BoostEngine engine)
        {
            this.engine = engine;
            rules = engine.GetProfiles();
            presets.AddRange(PresetStore.BuiltIns());
            presets.AddRange(PresetStore.LoadCustom());

            Title = "App profiles";
            Width = 580;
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
            shell.CornerRadius = new CornerRadius(22);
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
            header.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed) { try { DragMove(); } catch { } }
            };
            sp.Children.Add(header);

            StackPanel titles = new StackPanel();
            header.Children.Add(titles);
            titles.Children.Add(Ui.Txt("App profiles", 21, Palette.Ink, FontWeights.SemiBold, Palette.Sans));
            TextBlock sub = Ui.Wrap(Ui.Txt("When a profiled app is in front, its preset takes over automatically. Switch away and the setup you had before comes back.", 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans));
            sub.Margin = new Thickness(0, 4, 12, 0);
            titles.Children.Add(sub);

            Border close = new Border();
            close.Width = 30; close.Height = 30;
            close.CornerRadius = new CornerRadius(15);
            close.Background = Palette.A(Colors.White, 0.05);
            close.Cursor = Cursors.Hand;
            close.VerticalAlignment = VerticalAlignment.Top;
            ToolTipService.SetToolTip(close, "Close");
            TextBlock closeGlyph = Ui.Txt("\u2715", 11, Palette.Ink, FontWeights.Normal, Palette.Sans);
            closeGlyph.HorizontalAlignment = HorizontalAlignment.Center;
            closeGlyph.VerticalAlignment = VerticalAlignment.Center;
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
            listHead.Children.Add(Eyebrow("YOUR APPS", 0, 0));
            countText = Ui.Mono("", 10, Palette.Dim, FontWeights.Bold);
            listHead.Children.Add(countText);
            Grid.SetColumn(countText, 1);

            Border listWrap = new Border();
            listWrap.CornerRadius = new CornerRadius(14);
            listWrap.Background = Palette.A(Color.FromRgb(0, 0, 0), 0.22);
            listWrap.BorderThickness = new Thickness(1);
            listWrap.BorderBrush = Palette.A(Colors.White, 0.10);
            listWrap.Padding = new Thickness(8, 6, 8, 6);
            sp.Children.Add(listWrap);

            ScrollViewer listScroll = new ScrollViewer();
            listScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            listScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            listScroll.MaxHeight = 196;
            listWrap.Child = listScroll;

            StackPanel listStack = new StackPanel();
            listScroll.Content = listStack;

            emptyText = Ui.Wrap(Ui.Txt("No app profiles yet. Add one below \u2014 for example cs2 \u2192 Gaming.", 12, Palette.Muted, FontWeights.Normal, Palette.Sans));
            emptyText.Margin = new Thickness(6, 8, 6, 8);
            listStack.Children.Add(emptyText);

            ruleList = new StackPanel();
            listStack.Children.Add(ruleList);

            // ---- add form
            sp.Children.Add(Eyebrow("ADD A PROFILE", 18, 7));

            Grid appRow = new Grid();
            appRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            appRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(appRow);

            appWrap = new Border();
            appWrap.Height = 42;
            appWrap.CornerRadius = new CornerRadius(12);
            appWrap.Background = Palette.A(Color.FromRgb(0, 0, 0), 0.28);
            appWrap.BorderThickness = new Thickness(1);
            appWrap.BorderBrush = Palette.A(Colors.White, 0.18);
            appRow.Children.Add(appWrap);

            appBox = new TextBox();
            appBox.Background = Brushes.Transparent;
            appBox.BorderThickness = new Thickness(0);
            appBox.Foreground = Palette.B(Palette.Ink);
            appBox.CaretBrush = Palette.B(Palette.Mint);
            appBox.SelectionBrush = Palette.A(Palette.Mint, 0.45);
            appBox.FontFamily = Palette.Mono;
            appBox.FontSize = 13;
            appBox.FontWeight = FontWeights.SemiBold;
            appBox.Padding = new Thickness(12, 10, 12, 0);
            appBox.MaxLength = AppProfileStore.MaxProcessLength + 8;
            appBox.VerticalContentAlignment = VerticalAlignment.Center;
            appBox.FocusVisualStyle = null;
            appBox.TextChanged += delegate { SetError(""); };
            appBox.GotFocus += delegate { appWrap.BorderBrush = Palette.A(Palette.Mint, 0.85); };
            appBox.LostFocus += delegate { appWrap.BorderBrush = Palette.A(Colors.White, 0.18); };
            appBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { e.Handled = true; AddRule(); }
            };
            appWrap.Child = appBox;

            GlassButton pick = new GlassButton("Running apps \u25BE", false, Palette.Mint, 42);
            pick.CornerRadius = new CornerRadius(12);
            pick.Margin = new Thickness(8, 0, 0, 0);
            pick.Padding = new Thickness(12, 0, 12, 0);
            ToolTipService.SetToolTip(pick, "Pick an app that is open right now");
            pick.Clicked += delegate { BuildRunningChips(); };
            appRow.Children.Add(pick);
            Grid.SetColumn(pick, 1);

            // preset chooser
            StackPanel presetStack = new StackPanel();
            presetStack.Margin = new Thickness(0, 12, 0, 0);
            sp.Children.Add(presetStack);
            TextBlock pl = Ui.Mono("SWITCH TO PRESET", 9.5, Palette.Dim, FontWeights.Bold);
            pl.Margin = new Thickness(2, 0, 0, 6);
            presetStack.Children.Add(pl);

            presetWrap = new WrapPanel();
            presetStack.Children.Add(presetWrap);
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

            runningWrap = new WrapPanel();
            runningWrap.Visibility = Visibility.Collapsed;
            runningWrap.Margin = new Thickness(0, 2, 0, 0);
            presetStack.Children.Add(runningWrap);

            errorText = Ui.Wrap(Ui.Txt(" ", 11, Palette.Danger, FontWeights.Normal, Palette.Sans));
            errorText.Margin = new Thickness(2, 8, 0, 0);
            errorText.MinHeight = 16;
            sp.Children.Add(errorText);

            // ---- footer
            Grid footer = new Grid();
            footer.Margin = new Thickness(0, 10, 0, 0);
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(footer);

            TextBlock hint = Ui.Wrap(Ui.Txt("Profiles apply while boosting is on. Nothing changes on disk.", 10.5, Palette.Dim, FontWeights.Normal, Palette.Sans));
            hint.VerticalAlignment = VerticalAlignment.Center;
            hint.Margin = new Thickness(0, 0, 10, 0);
            footer.Children.Add(hint);

            GlassButton done = new GlassButton("Done", true, Palette.Mint, 38);
            done.Width = 108;
            done.CornerRadius = new CornerRadius(12);
            done.Clicked += delegate { Close(); };
            footer.Children.Add(done);
            Grid.SetColumn(done, 1);
        }

        WrapPanel runningWrap;

        static TextBlock Eyebrow(string text, double top, double bottom)
        {
            TextBlock t = Ui.Mono(text, 10, Palette.Dim, FontWeights.Bold);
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

        void AddRule()
        {
            string proc = AppProfileStore.CleanProcess(appBox.Text);
            if (proc.Length == 0)
            {
                SetError("Enter an app name \u2014 for example cs2 or chrome.exe.");
                appBox.Focus();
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
                SetError("Pick the preset " + AppProfileStore.Display(proc) + " should switch to.");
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
            appBox.Text = "";
            SetError("");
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
                rm.CornerRadius = new CornerRadius(13);
                rm.VerticalAlignment = VerticalAlignment.Center;
                ToolTipService.SetToolTip(rm, "Remove this profile");
                AppProfile captured = rule;
                rm.Clicked += delegate { RemoveRule(captured); };
                row.Children.Add(rm);
                Grid.SetColumn(rm, 1);

                ruleList.Children.Add(row);
            }
        }

        /// <summary>Fills a row of quick-pick chips with the apps that currently have a visible window.</summary>
        void BuildRunningChips()
        {
            runningWrap.Children.Clear();
            List<string> names = RunningApps(8);
            if (names.Count == 0)
            {
                runningWrap.Visibility = Visibility.Collapsed;
                SetError("No other app with a window is open right now \u2014 type its name instead.");
                return;
            }
            for (int i = 0; i < names.Count; i++)
            {
                string n = names[i];
                PresetChipView chip = new PresetChipView(new Preset(n, true, "safe", true, 88, true, true));
                chip.Margin = new Thickness(0, 0, 7, 7);
                chip.Clicked += delegate
                {
                    appBox.Text = n;
                    appBox.Focus();
                    appBox.CaretIndex = appBox.Text.Length;
                };
                runningWrap.Children.Add(chip);
            }
            runningWrap.Visibility = Visibility.Visible;
        }

        static List<string> RunningApps(int max)
        {
            List<KeyValuePair<long, string>> found = new List<KeyValuePair<long, string>>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int self = Process.GetCurrentProcess().Id;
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
                    if (string.IsNullOrEmpty(name) || !seen.Add(name)) continue;
                    long ws = 0;
                    try { ws = p.WorkingSet64; } catch { }
                    found.Add(new KeyValuePair<long, string>(ws, name));
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }
            found.Sort(delegate(KeyValuePair<long, string> a, KeyValuePair<long, string> b) { return b.Key.CompareTo(a.Key); });
            List<string> list = new List<string>();
            for (int i = 0; i < found.Count && list.Count < max; i++) list.Add(found[i].Value);
            return list;
        }
    }
}
