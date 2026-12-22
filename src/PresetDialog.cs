using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Optimizer
{
    /// <summary>Modal glass dialog used to create or edit a custom preset.</summary>
    public sealed class PresetDialog : Window
    {
        readonly Preset original;
        readonly List<Preset> customPresets;
        readonly List<string> reservedNames;

        TextBox nameBox;
        Border nameWrap;
        TextBlock errorText;
        ModeSegment modeSeg;
        ToggleSwitch guardSwitch, gameSwitch, fgSwitch;
        TextBlock limitValue;
        GlassButton saveBtn;
        Color accent = Palette.Mint;
        int limit = 88;

        /// <summary>Set when the dialog closes with Save. BuiltIn is always false.</summary>
        public Preset Result { get; private set; }

        public PresetDialog(Preset existing, List<Preset> customs, List<string> reserved)
        {
            original = existing;
            customPresets = customs ?? new List<Preset>();
            reservedNames = reserved ?? new List<string>();

            Title = existing == null ? "New preset" : "Edit preset";
            Width = 470;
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

            if (existing != null)
            {
                modeSegTurbo = existing.Mode == "turbo";
                limit = PresetStore.ClampLimit(existing.ThermalLimit);
            }
            else
            {
                modeSegTurbo = false;
                limit = 88;
            }
            accent = modeSegTurbo ? Palette.Ember : Palette.Mint;

            BuildUi();

            PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { e.Handled = true; Close(); }
                else if (e.Key == Key.Enter) { e.Handled = true; Save(); }
            };
            Loaded += delegate
            {
                nameBox.Focus();
                nameBox.SelectAll();
            };
        }

        bool modeSegTurbo;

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
            titles.Children.Add(Ui.Txt(original == null ? "New preset" : "Edit preset", 21, Palette.Ink, FontWeights.SemiBold, Palette.Sans));
            TextBlock sub = Ui.Wrap(Ui.Txt("Name it, pick what Optimizer should do, save. It appears in your preset bar.", 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans));
            sub.Margin = new Thickness(0, 4, 12, 0);
            titles.Children.Add(sub);

            Border close = new Border();
            close.Width = 30; close.Height = 30;
            close.CornerRadius = new CornerRadius(15);
            close.Background = Palette.A(Colors.White, 0.05);
            close.Cursor = Cursors.Hand;
            close.VerticalAlignment = VerticalAlignment.Top;
            ToolTipService.SetToolTip(close, "Cancel");
            TextBlock closeGlyph = Ui.Txt("\u2715", 11, Palette.Ink, FontWeights.Normal, Palette.Sans);
            closeGlyph.HorizontalAlignment = HorizontalAlignment.Center;
            closeGlyph.VerticalAlignment = VerticalAlignment.Center;
            close.Child = closeGlyph;
            close.MouseEnter += delegate { close.Background = Palette.A(Colors.White, 0.14); };
            close.MouseLeave += delegate { close.Background = Palette.A(Colors.White, 0.05); };
            close.MouseLeftButtonUp += delegate { Close(); };
            header.Children.Add(close);
            Grid.SetColumn(close, 1);

            // ---- name
            sp.Children.Add(Eyebrow("NAME", 18, 7));

            nameWrap = new Border();
            nameWrap.Height = 44;
            nameWrap.CornerRadius = new CornerRadius(12);
            nameWrap.Background = Palette.A(Color.FromRgb(0, 0, 0), 0.28);
            nameWrap.BorderThickness = new Thickness(1);
            nameWrap.BorderBrush = Palette.A(Colors.White, 0.18);
            sp.Children.Add(nameWrap);

            nameBox = new TextBox();
            nameBox.Background = Brushes.Transparent;
            nameBox.BorderThickness = new Thickness(0);
            nameBox.Foreground = Palette.B(Palette.Ink);
            nameBox.CaretBrush = Palette.B(accent);
            nameBox.SelectionBrush = Palette.A(accent, 0.45);
            nameBox.FontFamily = Palette.Sans;
            nameBox.FontSize = 15;
            nameBox.FontWeight = FontWeights.SemiBold;
            nameBox.Padding = new Thickness(12, 10, 12, 0);
            nameBox.MaxLength = PresetStore.MaxNameLength + 8; // cleaned + capped on save
            nameBox.VerticalContentAlignment = VerticalAlignment.Center;
            nameBox.FocusVisualStyle = null;
            nameBox.TextChanged += delegate { SetError(""); };
            nameBox.GotFocus += delegate { nameWrap.BorderBrush = Palette.A(accent, 0.85); };
            nameBox.LostFocus += delegate { nameWrap.BorderBrush = Palette.A(Colors.White, 0.18); };
            if (original != null) nameBox.Text = original.Name;
            else nameBox.Text = "";
            nameWrap.Child = nameBox;

            errorText = Ui.Wrap(Ui.Txt(" ", 11, Palette.Danger, FontWeights.Normal, Palette.Sans));
            errorText.Margin = new Thickness(2, 6, 0, 0);
            errorText.MinHeight = 16;
            sp.Children.Add(errorText);

            // ---- mode
            sp.Children.Add(Eyebrow("MODE", 10, 7));
            modeSeg = new ModeSegment(210, 40);
            modeSeg.HorizontalAlignment = HorizontalAlignment.Left;
            modeSeg.SetTurbo(modeSegTurbo, false);
            modeSeg.Changed += delegate(bool turbo)
            {
                accent = turbo ? Palette.Ember : Palette.Mint;
                saveBtn.SetAccent(accent);
                nameBox.CaretBrush = Palette.B(accent);
                if (nameBox.IsKeyboardFocused) nameWrap.BorderBrush = Palette.A(accent, 0.85);
            };
            sp.Children.Add(modeSeg);

            // ---- options
            sp.Children.Add(Eyebrow("OPTIONS", 16, 4));

            guardSwitch = AddToggleRow(sp, "Thermal guard", "Throttle the CPU when it gets too hot");
            guardSwitch.SetOn(original == null || original.ThermalGuard, false);
            guardSwitch.Toggled += delegate(bool on) { PaintLimitRow(); };

            // thermal limit stepper
            Grid limitRow = new Grid();
            limitRow.Height = 40;
            limitRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            limitRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(limitRow);
            limitRowLabel = Ui.Txt("Throttle at", 13, Palette.Muted, FontWeights.Normal, Palette.Sans);
            limitRowLabel.Margin = new Thickness(11, 0, 0, 0);
            limitRowLabel.VerticalAlignment = VerticalAlignment.Center;
            limitRow.Children.Add(limitRowLabel);

            StackPanel stepper = new StackPanel();
            stepper.Orientation = Orientation.Horizontal;
            stepper.VerticalAlignment = VerticalAlignment.Center;
            limitRow.Children.Add(stepper);
            Grid.SetColumn(stepper, 1);

            GlassButton minus = new GlassButton("\u2212", false, accent, 28);
            minus.Width = 28; minus.Padding = new Thickness(0); minus.CornerRadius = new CornerRadius(14);
            ToolTipService.SetToolTip(minus, "Lower the throttle temperature by 1 \u00B0C");
            minus.Clicked += delegate { SetLimit(limit - 1); };
            stepper.Children.Add(minus);

            limitValue = Ui.Mono(limit + "\u00B0C", 12.5, Palette.Ink, FontWeights.SemiBold);
            limitValue.Width = 54;
            limitValue.TextAlignment = TextAlignment.Center;
            limitValue.Margin = new Thickness(4, 0, 4, 0);
            stepper.Children.Add(limitValue);

            GlassButton plus = new GlassButton("+", false, accent, 28);
            plus.Width = 28; plus.Padding = new Thickness(0); plus.CornerRadius = new CornerRadius(14);
            ToolTipService.SetToolTip(plus, "Raise the throttle temperature by 1 \u00B0C");
            plus.Clicked += delegate { SetLimit(limit + 1); };
            stepper.Children.Add(plus);

            gameSwitch = AddToggleRow(sp, "Game Mode + DVR off", "Turns Windows Game Mode on and background Game DVR capture off");
            gameSwitch.SetOn(original == null || original.GameTweaks, false);

            fgSwitch = AddToggleRow(sp, "Foreground priority boost", "Raises the priority of whichever app is in front");
            fgSwitch.SetOn(original == null || original.BoostForeground, false);

            PaintLimitRow();

            // ---- footer
            Grid footer = new Grid();
            footer.Margin = new Thickness(0, 20, 0, 0);
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(footer);

            TextBlock hint = Ui.Txt("Enter saves \u00B7 Esc cancels", 10.5, Palette.Dim, FontWeights.Normal, Palette.Sans);
            hint.VerticalAlignment = VerticalAlignment.Center;
            footer.Children.Add(hint);

            GlassButton cancel = new GlassButton("Cancel", false, Palette.Mint, 38);
            cancel.Width = 96; cancel.CornerRadius = new CornerRadius(12);
            cancel.Clicked += delegate { Close(); };
            footer.Children.Add(cancel);
            Grid.SetColumn(cancel, 1);

            saveBtn = new GlassButton(original == null ? "Save preset" : "Update preset", true, accent, 38);
            saveBtn.Width = 136; saveBtn.CornerRadius = new CornerRadius(12);
            saveBtn.Margin = new Thickness(10, 0, 0, 0);
            saveBtn.Clicked += delegate { Save(); };
            footer.Children.Add(saveBtn);
            Grid.SetColumn(saveBtn, 2);
        }

        TextBlock limitRowLabel;

        static TextBlock Eyebrow(string text, double top, double bottom)
        {
            TextBlock t = Ui.Mono(text, 10, Palette.Dim, FontWeights.Bold);
            t.Margin = new Thickness(0, top, 0, bottom);
            return t;
        }

        ToggleSwitch AddToggleRow(StackPanel parent, string label, string tip)
        {
            Grid row = new Grid();
            row.Height = 40;
            row.Background = Brushes.Transparent;
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            parent.Children.Add(row);

            EllipseDot(row);
            TextBlock l = Ui.Txt(label, 13, Palette.Ink, FontWeights.Normal, Palette.Sans);
            l.Margin = new Thickness(11, 0, 0, 0);
            l.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(l);
            Grid.SetColumn(l, 1);

            ToggleSwitch sw = new ToggleSwitch(44, 24, accent, accent == Palette.Ember ? Palette.EmberDeep : Palette.MintDeep);
            sw.VerticalAlignment = VerticalAlignment.Center;
            sw.Tag = label;
            ToolTipService.SetToolTip(sw, tip);
            // clicking the label works too
            l.Cursor = Cursors.Hand;
            l.MouseLeftButtonUp += delegate { sw.Toggle(); };
            row.Children.Add(sw);
            Grid.SetColumn(sw, 2);
            return sw;
        }

        static void EllipseDot(Grid row)
        {
            System.Windows.Shapes.Ellipse dot = new System.Windows.Shapes.Ellipse();
            dot.Width = 5; dot.Height = 5;
            dot.Fill = Palette.A(Palette.Mint, 0.85);
            dot.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(dot);
        }

        // ---------------------------------------------------------------- behaviour

        void SetLimit(int v)
        {
            int clamped = PresetStore.ClampLimit(v);
            if (clamped == limit) return;
            limit = clamped;
            limitValue.Text = limit + "\u00B0C";
            PaintLimitRow(); // also refreshes accent on the value
        }

        void PaintLimitRow()
        {
            bool on = guardSwitch != null && guardSwitch.IsOn;
            byte a = (byte)(on ? 255 : 90);
            Color c = on ? Palette.Ink : Palette.Muted;
            limitValue.Foreground = Palette.B(Color.FromArgb(a, c.R, c.G, c.B));
            if (limitRowLabel != null)
            {
                Color lc = on ? Palette.Ink : Palette.Muted;
                limitRowLabel.Foreground = Palette.B(Color.FromArgb(a, lc.R, lc.G, lc.B));
            }
        }

        void SetError(string msg)
        {
            if (errorText == null) return;
            errorText.Text = string.IsNullOrEmpty(msg) ? " " : msg;
        }

        void Save()
        {
            string name = PresetStore.CleanName(nameBox.Text);
            if (name.Length == 0)
            {
                SetError("Give your preset a name.");
                nameBox.Focus();
                return;
            }
            if (PresetStore.NameTaken(customPresets, reservedNames, name, original == null ? null : original.Name))
            {
                SetError("That name is already used by another preset.");
                nameBox.Focus();
                return;
            }
            Result = new Preset(name, false,
                modeSeg.IsTurbo ? "turbo" : "safe",
                guardSwitch.IsOn, limit, gameSwitch.IsOn, fgSwitch.IsOn);
            DialogResult = true;
            Close();
        }
    }
}
