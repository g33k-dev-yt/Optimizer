using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Optimizer
{
    /// <summary>
    /// Modal glass dialog with every preference in one place: General (Start with Windows, Auto-update,
    /// Crash guard), Auto rules (preset on battery / on AC + daily time windows) and the one-key global hotkey.
    /// Every change is saved immediately and announced through the onChanged callback.
    /// </summary>
    public sealed class SettingsDialog : Window
    {
        readonly Settings settings;
        readonly BoostEngine engine;
        readonly List<Preset> presets = new List<Preset>();
        readonly Func<string> onChanged; // saves side effects, returns a hotkey status message ("" = fine)

        bool loading = true;
        bool capturing;

        ToggleSwitch generalAutostart, generalAutoUpdate, generalCrash;
        ToggleSwitch rulesSwitch, hotkeySwitch;
        TextBlock ruleStatus, windowHint, hotkeyMessage, hotkeyHint;
        Border batteryPick, acPick, actionPick, keyBox;
        TextBlock batteryPickText, acPickText, actionPickText, keyText;
        StackPanel windowList;
        GlassButton addWindowBtn;
        readonly List<WindowRow> windowRows = new List<WindowRow>();

        // shared drop-down used by all pickers
        Popup choicePopup;
        StackPanel choiceList;
        Border choiceCard;
        readonly List<Action> closePopupHooks = new List<Action>();

        sealed class WindowRow
        {
            public int Start, End;
            public string Preset = "";
            public TextBox EndBox;
            public TextBox StartBox;
            public bool Valid = true;
        }

        public SettingsDialog(Settings settings, BoostEngine engine, List<Preset> presets, Func<string> onChanged)
        {
            this.settings = settings;
            this.engine = engine;
            this.onChanged = onChanged;
            if (presets != null) this.presets.AddRange(presets);

            Title = "Settings";
            Width = 640;
            SizeToContent = SizeToContent.Height;
            MaxHeight = 900;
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

            ApplyDarkScrollBar();
            BuildUi();
            loading = false;
            RefreshAll();

            PreviewKeyDown += OnPreviewKeyDown;
            Closed += delegate { try { if (choicePopup != null) choicePopup.IsOpen = false; } catch { } };
        }

        // ------------------------------------------------------------------ slim dark scrollbar

        void ApplyDarkScrollBar()
        {
            const string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='{x:Type ScrollBar}'>"
                + "<Setter Property='Width' Value='8'/><Setter Property='MinWidth' Value='8'/>"
                + "<Setter Property='Background' Value='Transparent'/>"
                + "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='{x:Type ScrollBar}'>"
                + "<Grid Background='Transparent'><Track x:Name='PART_Track' IsDirectionReversed='True'>"
                + "<Track.DecreaseRepeatButton><RepeatButton Command='{x:Static ScrollBar.PageUpCommand}' Opacity='0' Focusable='False'/></Track.DecreaseRepeatButton>"
                + "<Track.IncreaseRepeatButton><RepeatButton Command='{x:Static ScrollBar.PageDownCommand}' Opacity='0' Focusable='False'/></Track.IncreaseRepeatButton>"
                + "<Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='{x:Type Thumb}'>"
                + "<Border CornerRadius='4' Background='#3DFFFFFF' Margin='1'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>"
                + "</Track></Grid></ControlTemplate></Setter.Value></Setter></Style>";
            try
            {
                Style st = (Style)System.Windows.Markup.XamlReader.Parse(xaml);
                Resources.Add(typeof(ScrollBar), st);
            }
            catch (Exception ex) { CrashLog.Write("dark scrollbar style", ex); }
        }

        // ------------------------------------------------------------------ keyboard capture

        void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!capturing)
            {
                if (e.Key == Key.Escape) { e.Handled = true; Close(); }
                return;
            }
            e.Handled = true;
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape) { capturing = false; PaintKeyBox(); return; }
            int vk = KeyInterop.VirtualKeyFromKey(key);
            if (vk <= 0) return;
            bool modifier = vk == 0x10 || vk == 0x11 || vk == 0x12 || vk == 0x5B || vk == 0x5C || vk == 0xA0 || vk == 0xA1 || vk == 0xA2 || vk == 0xA3 || vk == 0xA4 || vk == 0xA5;
            if (modifier)
            {
                // still waiting for the actual key: tell the user and stay in capture mode
                hotkeyMessage.Text = "Hold nothing \u2014 just press the single key you want.";
                hotkeyMessage.Foreground = Palette.B(Palette.Muted);
                return;
            }
            string why = Hotkeys.RejectReason(vk);
            if (why.Length > 0)
            {
                capturing = false;
                hotkeyMessage.Text = why;
                hotkeyMessage.Foreground = Palette.B(Palette.Amber);
                PaintKeyBox();
                return;
            }
            capturing = false;
            settings.HotkeyKey = vk;
            settings.HotkeyEnabled = true;
            settings.Save();
            string status = Notify();
            RefreshHotkeyUi(status, false);
        }

        // ------------------------------------------------------------------ helpers

        string Notify()
        {
            if (onChanged == null) return "";
            try { return onChanged() ?? ""; } catch { return ""; }
        }

        Preset Resolve(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            for (int i = 0; i < presets.Count; i++)
                if (string.Equals(presets[i].Name, name, StringComparison.OrdinalIgnoreCase)) return presets[i];
            return null;
        }

        static bool OnBatteryNow()
        {
            try { return System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Offline; }
            catch { return false; }
        }

        // ------------------------------------------------------------------ layout

        static TextBlock Eyebrow(string text)
        {
            TextBlock t = Ui.Mono(text, 10, Palette.Dim, FontWeights.Bold);
            t.Margin = new Thickness(2, 0, 0, 8);
            return t;
        }

        static Border Section()
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(14);
            b.Background = Palette.A(Color.FromRgb(0, 0, 0), 0.22);
            b.BorderThickness = new Thickness(1);
            b.BorderBrush = Palette.A(Colors.White, 0.10);
            b.Padding = new Thickness(16, 6, 16, 6);
            return b;
        }

        static Border Hairline()
        {
            Border d = new Border();
            d.Height = 1;
            d.Background = Palette.A(Colors.White, 0.07);
            return d;
        }

        static Grid Row(params UIElement[] cells)
        {
            Grid g = new Grid();
            g.Margin = new Thickness(0, 10, 0, 10);
            for (int i = 0; i < cells.Length; i++)
            {
                bool star = i == 0 && cells.Length > 1;
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = star ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
                if (cells[i] != null)
                {
                    g.Children.Add(cells[i]);
                    Grid.SetColumn(cells[i], i);
                }
            }
            return g;
        }

        Grid ToggleRow(string title, string sub, ToggleSwitch sw)
        {
            StackPanel text = new StackPanel();
            text.VerticalAlignment = VerticalAlignment.Center;
            text.Margin = new Thickness(0, 0, 14, 0);
            text.Children.Add(Ui.Txt(title, 13, Palette.Ink, FontWeights.SemiBold, Palette.Sans));
            TextBlock s = Ui.Wrap(Ui.Txt(sub, 11, Palette.Muted, FontWeights.Normal, Palette.Sans));
            s.Margin = new Thickness(0, 2, 0, 0);
            text.Children.Add(s);
            sw.VerticalAlignment = VerticalAlignment.Center;
            return Row(text, sw);
        }

        static StackPanel PickContent(TextBlock label, TextBlock arrow)
        {
            StackPanel sp = new StackPanel();
            sp.Orientation = Orientation.Horizontal;
            sp.VerticalAlignment = VerticalAlignment.Center;
            label.VerticalAlignment = VerticalAlignment.Center;
            arrow.Text = "\u25BE";
            arrow.FontFamily = Palette.Sans;
            arrow.FontSize = 8.5;
            arrow.Foreground = Palette.B(Palette.Muted);
            arrow.Margin = new Thickness(8, 1, 0, 0);
            arrow.VerticalAlignment = VerticalAlignment.Center;
            arrow.IsHitTestVisible = false;
            sp.Children.Add(label);
            sp.Children.Add(arrow);
            return sp;
        }

        static void MakePicker(Border b)
        {
            b.Height = 30;
            b.CornerRadius = new CornerRadius(15);
            b.Padding = new Thickness(12, 0, 10, 0);
            b.Cursor = Cursors.Hand;
            b.VerticalAlignment = VerticalAlignment.Center;
            b.Background = Palette.A(Colors.White, 0.06);
            b.BorderThickness = new Thickness(1);
            b.BorderBrush = Palette.A(Colors.White, 0.18);
            b.MouseEnter += delegate { b.Background = Palette.A(Colors.White, 0.13); b.BorderBrush = Palette.A(Colors.White, 0.34); };
            b.MouseLeave += delegate { b.Background = Palette.A(Colors.White, 0.06); b.BorderBrush = Palette.A(Colors.White, 0.18); };
        }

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

            // ---- header
            Grid header = new Grid();
            header.Background = Brushes.Transparent;
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Ui.WireDrag(this, header);
            sp.Children.Add(header);

            StackPanel titles = new StackPanel();
            header.Children.Add(titles);
            titles.Children.Add(Ui.Txt("Settings", 21, Palette.Ink, FontWeights.SemiBold, Palette.Sans));
            TextBlock sub = Ui.Wrap(Ui.Txt("Let Optimizer follow your power source and the clock, give it a single keyboard key, and tune the essentials.", 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans));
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
            closeGlyph.IsHitTestVisible = false;
            close.Child = closeGlyph;
            close.MouseEnter += delegate { close.Background = Palette.A(Colors.White, 0.14); };
            close.MouseLeave += delegate { close.Background = Palette.A(Colors.White, 0.05); };
            close.MouseLeftButtonUp += delegate { Close(); };
            header.Children.Add(close);
            Grid.SetColumn(close, 1);

            // ---- scrollable body
            ScrollViewer scroll = new ScrollViewer();
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroll.MaxHeight = 600;
            scroll.Margin = new Thickness(0, 14, -8, 0);
            scroll.Padding = new Thickness(0, 0, 8, 0);
            sp.Children.Add(scroll);

            StackPanel body = new StackPanel();
            scroll.Content = body;

            BuildGeneralSection(body);
            BuildAutoRulesSection(body);
            BuildHotkeySection(body);
            BuildChoicePopup();
        }

        // ---- general

        void BuildGeneralSection(StackPanel body)
        {
            body.Children.Add(Eyebrow("GENERAL"));
            Border card = Section();
            body.Children.Add(card);
            StackPanel sp = new StackPanel();
            card.Child = sp;

            generalAutostart = new ToggleSwitch(40, 22, Palette.Mint, Palette.MintDeep);
            generalAutostart.Toggled += delegate(bool on)
            {
                if (loading) return;
                settings.Autostart = on;
                try { Program.ApplyAutostartSetting(on); } catch { }
                settings.Save();
                Notify();
            };
            sp.Children.Add(ToggleRow("Start with Windows", "Runs elevated and minimised to the tray when you sign in (Task Scheduler logon task \u2014 no UAC prompt).", generalAutostart));
            sp.Children.Add(Hairline());

            generalAutoUpdate = new ToggleSwitch(40, 22, Palette.Mint, Palette.MintDeep);
            generalAutoUpdate.Toggled += delegate(bool on)
            {
                if (loading) return;
                settings.AutoUpdate = on;
                settings.Save();
                if (on) UpdateService.CheckAndDownload(false);
                else UpdateService.Abandon();
                Notify();
            };
            sp.Children.Add(ToggleRow("Auto-update", "Checks GitHub for new versions, downloads them in the background and installs them on exit or on demand.", generalAutoUpdate));
            sp.Children.Add(Hairline());

            generalCrash = new ToggleSwitch(40, 22, Palette.Mint, Palette.MintDeep);
            generalCrash.Toggled += delegate(bool on)
            {
                if (loading) return;
                try { engine.SetCrashGuard(on); } catch { }
                Notify();
            };
            sp.Children.Add(ToggleRow("Crash guard", "Watches the PC for extreme load, memory pressure or heat and backs everything off before a freeze or blue screen.", generalCrash));
        }

        // ---- auto rules

        void BuildAutoRulesSection(StackPanel body)
        {
            TextBlock eye = Eyebrow("AUTO RULES");
            eye.Margin = new Thickness(2, 16, 0, 8);
            body.Children.Add(eye);

            Border card = Section();
            body.Children.Add(card);
            StackPanel sp = new StackPanel();
            card.Child = sp;

            rulesSwitch = new ToggleSwitch(40, 22, Palette.Mint, Palette.MintDeep);
            rulesSwitch.Toggled += delegate(bool on)
            {
                if (loading) return;
                // materialise the windows that are on screen before switching between stored and edited state
                CommitWindows();
                settings.AutoRules = on;
                settings.Save();
                Notify();
                RefreshRuleStatus();
            };
            sp.Children.Add(ToggleRow("Follow power source and time", "Switch to a preset by itself: when the charger is plugged in or pulled out, and inside the time windows below. A manual preset click stays until the next rule change.", rulesSwitch));
            sp.Children.Add(Hairline());

            // power source pickers
            TextBlock lblB = Ui.Txt("On battery", 12.5, Palette.Ink, FontWeights.Normal, Palette.Sans);
            lblB.VerticalAlignment = VerticalAlignment.Center;
            batteryPickText = Ui.Txt("", 12, Palette.Ink, FontWeights.SemiBold, Palette.Sans);
            batteryPick = new Border();
            MakePicker(batteryPick);
            batteryPick.Child = PickContent(batteryPickText, new TextBlock());
            batteryPick.MouseLeftButtonUp += delegate
            {
                ShowChoices(batteryPick, PresetOptions(true), delegate(string v)
                {
                    settings.RuleBattery = v ?? "";
                    settings.Save();
                    Notify();
                    RefreshAutoRulesUi();
                });
            };
            sp.Children.Add(Row(lblB, batteryPick));

            TextBlock lblA = Ui.Txt("On AC power", 12.5, Palette.Ink, FontWeights.Normal, Palette.Sans);
            lblA.VerticalAlignment = VerticalAlignment.Center;
            acPickText = Ui.Txt("", 12, Palette.Ink, FontWeights.SemiBold, Palette.Sans);
            acPick = new Border();
            MakePicker(acPick);
            acPick.Child = PickContent(acPickText, new TextBlock());
            acPick.MouseLeftButtonUp += delegate
            {
                ShowChoices(acPick, PresetOptions(true), delegate(string v)
                {
                    settings.RuleAc = v ?? "";
                    settings.Save();
                    Notify();
                    RefreshAutoRulesUi();
                });
            };
            sp.Children.Add(Row(lblA, acPick));
            sp.Children.Add(Hairline());

            // time windows
            StackPanel winHead = new StackPanel();
            winHead.Margin = new Thickness(0, 10, 0, 6);
            winHead.Children.Add(Ui.Txt("Time windows", 12.5, Palette.Ink, FontWeights.Normal, Palette.Sans));
            windowHint = Ui.Wrap(Ui.Txt("Daily, in 24-hour HH:mm. A window can cross midnight (23:00 \u2013 07:00). Windows beat the power-source choice while they run.", 11, Palette.Muted, FontWeights.Normal, Palette.Sans));
            windowHint.Margin = new Thickness(0, 2, 0, 0);
            winHead.Children.Add(windowHint);
            sp.Children.Add(winHead);

            windowList = new StackPanel();
            sp.Children.Add(windowList);

            addWindowBtn = new GlassButton("+ Add window", false, Palette.Mint, 30);
            addWindowBtn.CornerRadius = new CornerRadius(15);
            addWindowBtn.Padding = new Thickness(12, 0, 12, 0);
            addWindowBtn.HorizontalAlignment = HorizontalAlignment.Left;
            addWindowBtn.Margin = new Thickness(0, 2, 0, 6);
            addWindowBtn.Clicked += delegate
            {
                CommitWindows();
                List<ScheduleWindow> list = AutoRules.ParseSchedule(settings.RuleSchedule);
                if (list.Count >= AutoRules.MaxWindows) return;
                ScheduleWindow w = new ScheduleWindow();
                int startMin = 22 * 60;
                if (list.Count > 0) startMin = list[list.Count - 1].End;
                w.Start = startMin;
                w.End = (startMin + 8 * 60) % 1440;
                if (w.End == w.Start) w.End = (w.Start + 60) % 1440;
                w.Preset = Resolve("Quiet") != null ? "Quiet" : (presets.Count > 0 ? presets[0].Name : "Everyday");
                list.Add(w);
                settings.RuleSchedule = AutoRules.FormatSchedule(list);
                settings.Save();
                Notify();
                RebuildWindows();
                RefreshRuleStatus();
            };
            sp.Children.Add(addWindowBtn);

            ruleStatus = Ui.Wrap(Ui.Mono("", 10, Palette.Muted, FontWeights.Normal));
            ruleStatus.Margin = new Thickness(0, 2, 0, 12);
            sp.Children.Add(ruleStatus);
        }

        List<KeyValuePair<string, string>> PresetOptions(bool allowNone)
        {
            List<KeyValuePair<string, string>> opts = new List<KeyValuePair<string, string>>();
            if (allowNone) opts.Add(new KeyValuePair<string, string>("", "No change"));
            for (int i = 0; i < presets.Count; i++) opts.Add(new KeyValuePair<string, string>(presets[i].Name, presets[i].Name));
            return opts;
        }

        // ---- hotkey

        void BuildHotkeySection(StackPanel body)
        {
            TextBlock eye = Eyebrow("ONE-KEY HOTKEY");
            eye.Margin = new Thickness(2, 16, 0, 8);
            body.Children.Add(eye);

            Border card = Section();
            body.Children.Add(card);
            StackPanel sp = new StackPanel();
            card.Child = sp;

            hotkeySwitch = new ToggleSwitch(40, 22, Palette.Mint, Palette.MintDeep);
            hotkeySwitch.Toggled += delegate(bool on)
            {
                if (loading) return;
                settings.HotkeyEnabled = on;
                settings.Save();
                string status = Notify();
                RefreshHotkeyUi(status, true);
            };
            sp.Children.Add(ToggleRow("Enable the hotkey", "One key that works in any app, even in a game. Off by default. Keys that type text are refused so a hotkey can never steal letters from other apps.", hotkeySwitch));
            sp.Children.Add(Hairline());

            // key capture box
            StackPanel keyInfo = new StackPanel();
            keyInfo.VerticalAlignment = VerticalAlignment.Center;
            keyInfo.Children.Add(Ui.Txt("Key", 12.5, Palette.Ink, FontWeights.Normal, Palette.Sans));
            hotkeyHint = Ui.Wrap(Ui.Txt("Click, then press the key: F-keys, Pause, Scroll Lock, Print Screen, navigation or media keys. Esc cancels.", 11, Palette.Muted, FontWeights.Normal, Palette.Sans));
            hotkeyHint.Margin = new Thickness(0, 2, 14, 0);
            keyInfo.Children.Add(hotkeyHint);

            keyBox = new Border();
            keyBox.MinWidth = 170;
            keyBox.Height = 32;
            keyBox.CornerRadius = new CornerRadius(10);
            keyBox.Padding = new Thickness(14, 0, 14, 0);
            keyBox.Cursor = Cursors.Hand;
            keyBox.VerticalAlignment = VerticalAlignment.Center;
            keyBox.BorderThickness = new Thickness(1);
            keyText = Ui.Mono("", 12, Palette.Ink, FontWeights.Bold);
            keyText.VerticalAlignment = VerticalAlignment.Center;
            keyText.HorizontalAlignment = HorizontalAlignment.Center;
            keyBox.Child = keyText;
            keyBox.MouseLeftButtonUp += delegate
            {
                capturing = true;
                PaintKeyBox();
                try { Focus(); } catch { }
            };
            sp.Children.Add(Row(keyInfo, keyBox));

            // action picker
            StackPanel actText = new StackPanel();
            actText.VerticalAlignment = VerticalAlignment.Center;
            actText.Children.Add(Ui.Txt("What it does", 12.5, Palette.Ink, FontWeights.Normal, Palette.Sans));
            TextBlock actSub = Ui.Wrap(Ui.Txt("Pick the action the key runs. It ignores key-repeat when held and never fires while Optimizer's own window is in front.", 11, Palette.Muted, FontWeights.Normal, Palette.Sans));
            actSub.Margin = new Thickness(0, 2, 14, 0);
            actText.Children.Add(actSub);

            actionPickText = Ui.Txt("", 12, Palette.Ink, FontWeights.SemiBold, Palette.Sans);
            actionPick = new Border();
            MakePicker(actionPick);
            actionPick.Child = PickContent(actionPickText, new TextBlock());
            actionPick.MouseLeftButtonUp += delegate
            {
                List<KeyValuePair<string, string>> opts = new List<KeyValuePair<string, string>>();
                for (int i = 0; i < Hotkeys.Actions.Length; i++) opts.Add(new KeyValuePair<string, string>(Hotkeys.Actions[i], Hotkeys.ActionLabel(Hotkeys.Actions[i])));
                ShowChoices(actionPick, opts, delegate(string v)
                {
                    settings.HotkeyAction = Hotkeys.CleanAction(v);
                    settings.Save();
                    string status = Notify();
                    RefreshHotkeyUi(status, true);
                });
            };
            sp.Children.Add(Row(actText, actionPick));
            sp.Children.Add(Hairline());

            hotkeyMessage = Ui.Wrap(Ui.Mono("", 10, Palette.Amber, FontWeights.Normal));
            hotkeyMessage.Margin = new Thickness(0, 8, 0, 10);
            sp.Children.Add(hotkeyMessage);
        }

        // ---- choice popup

        void BuildChoicePopup()
        {
            choicePopup = new Popup();
            choicePopup.Placement = PlacementMode.Bottom;
            choicePopup.AllowsTransparency = true;
            choicePopup.StaysOpen = false;
            choicePopup.PopupAnimation = PopupAnimation.None;
            choicePopup.VerticalOffset = 4;

            choiceCard = new Border();
            choiceCard.Margin = new Thickness(10);
            choiceCard.CornerRadius = new CornerRadius(12);
            choiceCard.Background = Palette.B(Palette.BgTop);
            choiceCard.BorderBrush = Palette.A(Colors.White, 0.16);
            choiceCard.BorderThickness = new Thickness(1);
            DropShadowEffect shadow = new DropShadowEffect();
            shadow.BlurRadius = 18; shadow.ShadowDepth = 0; shadow.Opacity = 0.55; shadow.Color = Colors.Black;
            choiceCard.Effect = shadow;

            choiceList = new StackPanel();
            choiceList.Margin = new Thickness(6);
            choiceCard.Child = choiceList;
            choicePopup.Child = choiceCard;
        }

        void ShowChoices(FrameworkElement anchor, List<KeyValuePair<string, string>> options, Action<string> onPick)
        {
            choiceList.Children.Clear();
            string current = null;
            if (anchor == batteryPick) current = settings.RuleBattery ?? "";
            else if (anchor == acPick) current = settings.RuleAc ?? "";
            else if (anchor == actionPick) current = Hotkeys.CleanAction(settings.HotkeyAction);
            else if (anchor.Tag is string) current = (string)anchor.Tag;

            for (int i = 0; i < options.Count; i++)
            {
                string value = options[i].Key;
                string label = options[i].Value;
                Border item = new Border();
                item.CornerRadius = new CornerRadius(8);
                item.Padding = new Thickness(10, 6, 12, 6);
                item.Cursor = Cursors.Hand;
                item.Background = Brushes.Transparent;
                bool sel = string.Equals(value, current, StringComparison.OrdinalIgnoreCase);
                TextBlock t = Ui.Txt(label, 12, sel ? Palette.Mint : Palette.Ink, sel ? FontWeights.SemiBold : FontWeights.Normal, Palette.Sans);
                item.Child = t;
                item.MouseEnter += delegate { item.Background = Palette.A(Colors.White, 0.10); };
                item.MouseLeave += delegate { item.Background = Brushes.Transparent; };
                Action<string> pick = onPick;
                item.MouseLeftButtonUp += delegate
                {
                    choicePopup.IsOpen = false;
                    if (pick != null) pick(value);
                };
                choiceList.Children.Add(item);
            }

            double w = Math.Max(140, anchor.ActualWidth);
            choiceCard.Width = w;
            choicePopup.PlacementTarget = anchor;
            choicePopup.IsOpen = true;
        }

        // ---- time-window rows

        void CommitWindows()
        {
            // nothing to push: rows update the settings live as they are edited
        }

        void RebuildWindows()
        {
            bool wasLoading = loading;
            loading = true;
            windowList.Children.Clear();
            windowRows.Clear();

            List<ScheduleWindow> list = AutoRules.ParseSchedule(settings.RuleSchedule);
            for (int i = 0; i < list.Count; i++) AddWindowRow(list[i].Start, list[i].End, list[i].Preset);
            loading = wasLoading;
            addWindowBtn.IsEnabled = list.Count < AutoRules.MaxWindows;
            addWindowBtn.Opacity = list.Count < AutoRules.MaxWindows ? 1.0 : 0.45;
        }

        void AddWindowRow(int start, int end, string preset)
        {
            WindowRow row = new WindowRow();
            row.Start = start; row.End = end; row.Preset = preset ?? "";

            Grid g = new Grid();
            g.Margin = new Thickness(0, 0, 0, 6);
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.StartBox = TimeBox(AutoRules.FormatTime(start));
            row.StartBox.Tag = row;
            row.StartBox.TextChanged += delegate { if (!loading) OnTimeEdited(row); };
            g.Children.Add(row.StartBox);

            TextBlock dash = Ui.Txt("\u2013", 12, Palette.Muted, FontWeights.Normal, Palette.Sans);
            dash.VerticalAlignment = VerticalAlignment.Center;
            dash.Margin = new Thickness(6, 0, 6, 0);
            g.Children.Add(dash);
            Grid.SetColumn(dash, 1);

            row.EndBox = TimeBox(AutoRules.FormatTime(end));
            row.EndBox.Tag = row;
            row.EndBox.TextChanged += delegate { if (!loading) OnTimeEdited(row); };
            g.Children.Add(row.EndBox);
            Grid.SetColumn(row.EndBox, 2);

            TextBlock presetText = Ui.Txt(row.Preset, 12, Palette.Ink, FontWeights.SemiBold, Palette.Sans);
            Border picker = new Border();
            MakePicker(picker);
            picker.Margin = new Thickness(12, 0, 0, 0);
            picker.HorizontalAlignment = HorizontalAlignment.Left;
            picker.MinWidth = 118;
            picker.Child = PickContent(presetText, new TextBlock());
            picker.Tag = row.Preset;
            picker.MouseLeftButtonUp += delegate
            {
                ShowChoices(picker, PresetOptions(false), delegate(string v)
                {
                    row.Preset = v ?? "";
                    presetText.Text = row.Preset;
                    picker.Tag = row.Preset;
                    SaveSchedule();
                });
            };
            g.Children.Add(picker);
            Grid.SetColumn(picker, 3);

            TextBlock remove = Ui.Txt("\u2715", 10, Palette.Muted, FontWeights.Bold, Palette.Sans);
            remove.VerticalAlignment = VerticalAlignment.Center;
            remove.Cursor = Cursors.Hand;
            remove.Margin = new Thickness(10, 1, 4, 0);
            remove.ToolTip = "Remove this window";
            ToolTipService.SetToolTip(remove, "Remove this window");
            remove.MouseEnter += delegate { remove.Foreground = Palette.B(Palette.Danger); };
            remove.MouseLeave += delegate { remove.Foreground = Palette.B(Palette.Muted); };
            remove.MouseLeftButtonUp += delegate
            {
                windowRows.Remove(row);
                windowList.Children.Remove(g);
                SaveSchedule();
                addWindowBtn.IsEnabled = windowRows.Count < AutoRules.MaxWindows;
                addWindowBtn.Opacity = windowRows.Count < AutoRules.MaxWindows ? 1.0 : 0.45;
            };
            g.Children.Add(remove);
            Grid.SetColumn(remove, 4);

            windowList.Children.Add(g);
            windowRows.Add(row);
        }

        static TextBox TimeBox(string text)
        {
            TextBox tb = new TextBox();
            tb.Text = text;
            tb.Width = 56;
            tb.Height = 30;
            tb.MaxLength = 5;
            tb.FontFamily = Palette.Mono;
            tb.FontSize = 12;
            tb.Foreground = Palette.B(Palette.Ink);
            tb.CaretBrush = Palette.B(Palette.Mint);
            tb.Background = Palette.A(Colors.White, 0.05);
            tb.BorderBrush = Palette.A(Colors.White, 0.18);
            tb.BorderThickness = new Thickness(1);
            tb.TextAlignment = TextAlignment.Center;
            tb.Padding = new Thickness(0, 5, 0, 0);
            tb.ToolTip = "24-hour time, HH:mm";
            ToolTipService.SetToolTip(tb, "24-hour time, HH:mm");
            return tb;
        }

        void OnTimeEdited(WindowRow row)
        {
            int start, end;
            bool okS = AutoRules.TryParseTime(row.StartBox.Text, out start);
            bool okE = AutoRules.TryParseTime(row.EndBox.Text, out end);
            bool ok = okS && okE && start != end;
            row.Valid = ok;
            row.StartBox.BorderBrush = Palette.A(ok ? Colors.White : Palette.Danger, ok ? 0.18 : 0.85);
            row.EndBox.BorderBrush = Palette.A(ok ? Colors.White : Palette.Danger, ok ? 0.18 : 0.85);
            if (okS) row.Start = start;
            if (okE) row.End = end;
            SaveSchedule();
        }

        void SaveSchedule()
        {
            List<ScheduleWindow> list = new List<ScheduleWindow>();
            for (int i = 0; i < windowRows.Count; i++)
            {
                WindowRow r = windowRows[i];
                if (!r.Valid) continue;
                ScheduleWindow w = new ScheduleWindow();
                w.Start = r.Start; w.End = r.End; w.Preset = r.Preset;
                list.Add(w);
            }
            settings.RuleSchedule = AutoRules.FormatSchedule(list);
            settings.Save();
            Notify();
            RefreshRuleStatus();
        }

        // ------------------------------------------------------------------ refresh

        void RefreshAll()
        {
            RefreshGeneralUi();
            RefreshAutoRulesUi();
            RefreshHotkeyUi("", false);
        }

        void RefreshGeneralUi()
        {
            generalAutostart.SetOn(settings.Autostart, false);
            generalAutoUpdate.SetOn(settings.AutoUpdate, false);
            bool crash = settings.CrashGuard;
            try { crash = engine.GetState().CrashGuardEnabled; } catch { }
            generalCrash.SetOn(crash, false);
        }

        void RefreshAutoRulesUi()
        {
            rulesSwitch.SetOn(settings.AutoRules, false);
            Preset pb = Resolve(settings.RuleBattery);
            batteryPickText.Text = string.IsNullOrEmpty(settings.RuleBattery) ? "No change" : (pb != null ? pb.Name : settings.RuleBattery + " (missing)");
            batteryPickText.Foreground = string.IsNullOrEmpty(settings.RuleBattery) ? Palette.B(Palette.Muted) : Palette.B(Palette.Ink);
            Preset pa = Resolve(settings.RuleAc);
            acPickText.Text = string.IsNullOrEmpty(settings.RuleAc) ? "No change" : (pa != null ? pa.Name : settings.RuleAc + " (missing)");
            acPickText.Foreground = string.IsNullOrEmpty(settings.RuleAc) ? Palette.B(Palette.Muted) : Palette.B(Palette.Ink);

            bool wasLoading = loading;
            loading = true;
            windowList.Children.Clear();
            windowRows.Clear();
            List<ScheduleWindow> list = AutoRules.ParseSchedule(settings.RuleSchedule);
            for (int i = 0; i < list.Count; i++) AddWindowRow(list[i].Start, list[i].End, list[i].Preset);
            loading = wasLoading;
            addWindowBtn.IsEnabled = list.Count < AutoRules.MaxWindows;
            addWindowBtn.Opacity = list.Count < AutoRules.MaxWindows ? 1.0 : 0.45;

            bool boom = settings.AutoRules;
            batteryPick.Opacity = boom ? 1.0 : 0.5;
            acPick.Opacity = boom ? 1.0 : 0.5;
            windowList.Opacity = boom ? 1.0 : 0.5;
            RefreshRuleStatus();
        }

        void RefreshRuleStatus()
        {
            if (ruleStatus == null) return;
            if (!settings.AutoRules)
            {
                ruleStatus.Text = "AUTO RULES ARE OFF \u2014 NOTHING IS SWITCHED FOR YOU";
                ruleStatus.Foreground = Palette.B(Palette.Dim);
                return;
            }
            bool onBattery = OnBatteryNow();
            string reason;
            string name = AutoRules.ActivePreset(settings, onBattery, DateTime.Now, out reason);
            if (string.IsNullOrEmpty(name))
            {
                ruleStatus.Text = "ACTIVE NOW \u00B7 NO RULE MATCHES \u2014 YOUR CURRENT SETUP STAYS";
                ruleStatus.Foreground = Palette.B(Palette.Muted);
                return;
            }
            Preset p = Resolve(name);
            if (p == null)
            {
                ruleStatus.Text = "ACTIVE NOW \u00B7 " + AutoRules.Describe(reason, name).ToUpperInvariant() + " \u2014 PRESET NOT FOUND";
                ruleStatus.Foreground = Palette.B(Palette.Amber);
                return;
            }
            ruleStatus.Text = "ACTIVE NOW \u00B7 " + AutoRules.Describe(reason, p.Name).ToUpperInvariant();
            ruleStatus.Foreground = Palette.B(Palette.Mint);
        }

        void RefreshHotkeyUi(string status, bool animate)
        {
            hotkeySwitch.SetOn(settings.HotkeyEnabled, animate);
            actionPickText.Text = Hotkeys.ActionLabel(settings.HotkeyAction);
            PaintKeyBox();

            string msg = status ?? "";
            Color col = Palette.Amber;
            if (msg.Length == 0)
            {
                if (settings.HotkeyEnabled)
                {
                    msg = "HOTKEY ON \u00B7 " + Hotkeys.Summary(settings.HotkeyKey, settings.HotkeyAction).ToUpperInvariant();
                    col = Palette.Mint;
                }
                else
                {
                    msg = "HOTKEY OFF";
                    col = Palette.Dim;
                }
            }
            hotkeyMessage.Text = msg.ToUpperInvariant();
            hotkeyMessage.Foreground = Palette.B(col);
        }

        void PaintKeyBox()
        {
            if (keyBox == null) return;
            if (capturing)
            {
                keyText.Text = "Press a key\u2026";
                keyText.Foreground = Palette.B(Palette.Mint);
                keyBox.BorderBrush = Palette.A(Palette.Mint, 0.85);
                keyBox.Background = Palette.A(Palette.Mint, 0.10);
                return;
            }
            keyBox.BorderBrush = Palette.A(Colors.White, 0.18);
            keyBox.Background = Palette.A(Colors.White, 0.05);
            if (settings.HotkeyKey > 0 && Hotkeys.IsSafeKey(settings.HotkeyKey))
            {
                keyText.Text = Hotkeys.KeyName(settings.HotkeyKey);
                keyText.Foreground = Palette.B(Palette.Ink);
            }
            else
            {
                keyText.Text = "Auto \u2014 pick one for me";
                keyText.Foreground = Palette.B(Palette.Muted);
            }
            keyBox.ToolTip = "Click, then press a single key";
            ToolTipService.SetToolTip(keyBox, "Click, then press a single key");
        }
    }
}
