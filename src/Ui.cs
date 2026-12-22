using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace Optimizer
{
    /// <summary>Palette + typography + small factory helpers for the liquid-glass UI.</summary>
    public static class Palette
    {
        public static readonly Color Ink = Color.FromRgb(0xF2, 0xF6, 0xF5);
        public static readonly Color Muted = Color.FromRgb(0x9A, 0xAD, 0xAB);
        public static readonly Color Dim = Color.FromRgb(0x6C, 0x80, 0x7E);
        public static readonly Color Mint = Color.FromRgb(0x5F, 0xF0, 0xCF);
        public static readonly Color MintDeep = Color.FromRgb(0x1D, 0xA6, 0x90);
        public static readonly Color Ember = Color.FromRgb(0xFF, 0x9A, 0x52);
        public static readonly Color EmberDeep = Color.FromRgb(0xFF, 0x5A, 0x3A);
        public static readonly Color Amber = Color.FromRgb(0xFF, 0xC4, 0x6B);
        public static readonly Color Danger = Color.FromRgb(0xFF, 0x6B, 0x5E);
        public static readonly Color BgTop = Color.FromRgb(0x10, 0x17, 0x1C);
        public static readonly Color BgBottom = Color.FromRgb(0x06, 0x0A, 0x0E);

        public static readonly FontFamily Sans = new FontFamily("Segoe UI Variable Display, Segoe UI");
        public static readonly FontFamily Mono = new FontFamily("Cascadia Mono, Consolas");

        public static SolidColorBrush B(Color c)
        {
            SolidColorBrush b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        public static SolidColorBrush A(Color c, double alpha)
        {
            byte a = (byte)Math.Round(255 * Math.Max(0, Math.Min(1, alpha)));
            SolidColorBrush b = new SolidColorBrush(Color.FromArgb(a, c.R, c.G, c.B));
            b.Freeze();
            return b;
        }

        public static LinearGradientBrush Grad(Color c1, Color c2, double angle)
        {
            LinearGradientBrush g = new LinearGradientBrush(c1, c2, angle);
            g.Freeze();
            return g;
        }

        /// <summary>Glass card border brush: bright specular edge fading out across the diagonal.</summary>
        public static LinearGradientBrush Hairline(double topAlpha, double bottomAlpha)
        {
            LinearGradientBrush g = new LinearGradientBrush();
            g.StartPoint = new Point(0, 0);
            g.EndPoint = new Point(1, 1);
            g.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(255 * topAlpha), 255, 255, 255), 0));
            g.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(255 * bottomAlpha), 255, 255, 255), 0.55));
            g.GradientStops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(255 * (bottomAlpha * 0.5)), 255, 255, 255), 1));
            g.Freeze();
            return g;
        }

        public static LinearGradientBrush HGrad(Color left, Color right)
        {
            LinearGradientBrush g = new LinearGradientBrush();
            g.StartPoint = new Point(0, 0);
            g.EndPoint = new Point(1, 0);
            g.GradientStops.Add(new GradientStop(left, 0));
            g.GradientStops.Add(new GradientStop(right, 1));
            g.Freeze();
            return g;
        }

        public static LinearGradientBrush GlassFill()
        {
            LinearGradientBrush g = new LinearGradientBrush();
            g.StartPoint = new Point(0, 0);
            g.EndPoint = new Point(0.35, 1);
            g.GradientStops.Add(new GradientStop(Color.FromArgb(30, 255, 255, 255), 0));
            g.GradientStops.Add(new GradientStop(Color.FromArgb(12, 255, 255, 255), 0.45));
            g.GradientStops.Add(new GradientStop(Color.FromArgb(7, 255, 255, 255), 1));
            g.Freeze();
            return g;
        }

        public static LinearGradientBrush AccentFill(bool turbo)
        {
            LinearGradientBrush g = new LinearGradientBrush();
            g.StartPoint = new Point(0, 0);
            g.EndPoint = new Point(1, 1);
            if (turbo)
            {
                g.GradientStops.Add(new GradientStop(Ember, 0));
                g.GradientStops.Add(new GradientStop(EmberDeep, 1));
            }
            else
            {
                g.GradientStops.Add(new GradientStop(Color.FromRgb(0x8B, 0xF7, 0xDD), 0));
                g.GradientStops.Add(new GradientStop(Color.FromRgb(0x2C, 0xC9, 0xAE), 1));
            }
            g.Freeze();
            return g;
        }
    }

    /// <summary>Shared factory helpers.</summary>
    public static class Ui
    {
        public static TextBlock Txt(string text, double size, Color color, FontWeight weight, FontFamily font)
        {
            TextBlock t = new TextBlock();
            t.Text = text;
            t.FontFamily = font ?? Palette.Sans;
            t.FontSize = size;
            t.Foreground = Palette.B(color);
            t.FontWeight = weight;
            t.TextWrapping = TextWrapping.NoWrap;
            t.VerticalAlignment = VerticalAlignment.Center;
            return t;
        }

        public static TextBlock Wrap(TextBlock t)
        {
            t.TextWrapping = TextWrapping.Wrap;
            t.LineHeight = Math.Round(t.FontSize * 1.5);
            t.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            return t;
        }

        public static TextBlock Mono(string text, double size, Color color, FontWeight weight)
        {
            TextBlock t = Txt(text, size, color, weight, Palette.Mono);
            Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
            return t;
        }

        public static LinearGradientBrush VGrad(Color top, Color bottom)
        {
            LinearGradientBrush g = new LinearGradientBrush();
            g.StartPoint = new Point(0, 0);
            g.EndPoint = new Point(0, 1);
            g.GradientStops.Add(new GradientStop(top, 0));
            g.GradientStops.Add(new GradientStop(bottom, 1));
            g.Freeze();
            return g;
        }

        public static LinearGradientBrush HGrad(Color left, Color right)
        {
            LinearGradientBrush g = new LinearGradientBrush();
            g.StartPoint = new Point(0, 0);
            g.EndPoint = new Point(1, 0);
            g.GradientStops.Add(new GradientStop(left, 0));
            g.GradientStops.Add(new GradientStop(right, 1));
            g.Freeze();
            return g;
        }

        /// <summary>True when node is ancestor itself or lies inside ancestor's visual/logical tree.</summary>
        public static bool IsInside(DependencyObject node, DependencyObject ancestor)
        {
            try
            {
                while (node != null)
                {
                    if (ReferenceEquals(node, ancestor)) return true;
                    if (node is Visual || node is System.Windows.Media.Media3D.Visual3D) node = VisualTreeHelper.GetParent(node);
                    else node = LogicalTreeHelper.GetParent(node);
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Lets the user drag a borderless window by its handle, but only when the press lands on empty
        /// surface. Presses that start on anything clickable (hand cursor, button, text box) are left
        /// alone: DragMove captures the mouse for its modal loop and swallows the matching release, which
        /// silently kills clicks on close crosses, links and chips sitting inside the drag area.
        /// </summary>
        public static void WireDrag(Window window, UIElement handle)
        {
            if (window == null || handle == null) return;
            handle.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState != MouseButtonState.Pressed) return;
                DependencyObject node = e.OriginalSource as DependencyObject;
                while (node != null)
                {
                    if (node is TextBoxBase || node is ButtonBase) return;
                    FrameworkElement nfe = node as FrameworkElement;
                    if (nfe != null && nfe.Cursor == Cursors.Hand) return;
                    if (ReferenceEquals(node, handle)) break;
                    try
                    {
                        if (node is Visual || node is System.Windows.Media.Media3D.Visual3D) node = VisualTreeHelper.GetParent(node);
                        else node = LogicalTreeHelper.GetParent(node);
                    }
                    catch { break; }
                }
                try { window.DragMove(); } catch { }
            };
        }
    }

    /// <summary>Frosted glass card with specular hairline border and an inner top sheen.</summary>
    public class GlassCard : Border
    {
        public GlassCard()
        {
            CornerRadius = new CornerRadius(18);
            Background = Palette.GlassFill();
            BorderBrush = Palette.Hairline(0.22, 0.05);
            BorderThickness = new Thickness(1);
            SnapsToDevicePixels = true;
        }

        public GlassCard(double padding) : this()
        {
            Padding = new Thickness(padding);
        }
    }

    /// <summary>Pill toggle switch. Animated thumb, accent glow when on.</summary>
    public class ToggleSwitch : Grid
    {
        readonly double w, h;
        readonly Border track;
        readonly Border thumb;
        readonly TranslateTransform tt = new TranslateTransform();
        Color accentTop, accentBottom;
        bool isOn;

        public event Action<bool> Toggled;

        public ToggleSwitch(double width, double height, Color accentTop, Color accentBottom)
        {
            w = width; h = height;
            this.accentTop = accentTop; this.accentBottom = accentBottom;
            Width = w; Height = h;
            Cursor = Cursors.Hand;
            Background = Brushes.Transparent;
            VerticalAlignment = VerticalAlignment.Center;

            track = new Border();
            track.CornerRadius = new CornerRadius(h / 2);
            track.Background = Palette.A(Color.FromRgb(0, 0, 0), 0.32);
            track.BorderBrush = Palette.A(Colors.White, 0.22);
            track.BorderThickness = new Thickness(1);
            Children.Add(track);

            double d = h - 6;
            thumb = new Border();
            thumb.Width = d; thumb.Height = d;
            thumb.CornerRadius = new CornerRadius(d / 2);
            thumb.HorizontalAlignment = HorizontalAlignment.Left;
            thumb.VerticalAlignment = VerticalAlignment.Center;
            thumb.Margin = new Thickness(3, 0, 0, 0);
            thumb.Background = Palette.B(Color.FromRgb(0xE9, 0xF1, 0xEF));
            thumb.RenderTransform = tt;
            DropShadowEffect sh = new DropShadowEffect();
            sh.BlurRadius = 6; sh.ShadowDepth = 1; sh.Opacity = 0.35; sh.Color = Colors.Black;
            thumb.Effect = sh;
            Children.Add(thumb);

            MouseLeftButtonUp += delegate { Toggle(); };
        }

        /// <summary>Flips the switch and raises Toggled, exactly like a click.</summary>
        public void Toggle()
        {
            SetOn(!isOn, true);
            Diag.Log("ToggleSwitch -> " + isOn);
            Action<bool> ev = Toggled;
            if (ev != null) ev(isOn);
        }

        public bool IsOn { get { return isOn; } }

        /// <summary>Changes the "on" colour (follows the active mode: mint for Safe, ember for Turbo).</summary>
        public void SetAccent(Color top, Color bottom)
        {
            if (accentTop == top && accentBottom == bottom) return;
            accentTop = top;
            accentBottom = bottom;
            if (isOn) track.Background = Palette.HGrad(accentTop, accentBottom);
        }

        public void SetOn(bool on, bool animate)
        {
            isOn = on;
            double onX = w - (h - 6) - 6;
            double offX = 0;
            double to = on ? onX : offX;

            if (on)
            {
                track.Background = Palette.HGrad(accentTop, accentBottom);
                track.BorderBrush = Palette.A(Colors.White, 0.35);
                thumb.Background = Palette.B(Colors.White);
            }
            else
            {
                track.Background = Palette.A(Color.FromRgb(0, 0, 0), 0.32);
                track.BorderBrush = Palette.A(Colors.White, 0.22);
                thumb.Background = Palette.B(Color.FromRgb(0xCF, 0xDB, 0xD9));
            }

            if (animate)
            {
                DoubleAnimation da = new DoubleAnimation(to, TimeSpan.FromMilliseconds(170));
                da.EasingFunction = new CubicEase() { EasingMode = EasingMode.EaseOut };
                tt.BeginAnimation(TranslateTransform.XProperty, da);
            }
            else
            {
                tt.BeginAnimation(TranslateTransform.XProperty, null);
                tt.X = to;
            }
        }
    }

    /// <summary>Segmented Safe / Turbo switch with a sliding glowing thumb.</summary>
    public class ModeSegment : Grid
    {
        readonly double segW;
        readonly Border thumb;
        readonly TranslateTransform tt = new TranslateTransform();
        readonly TextBlock safeText, turboText;
        readonly TextBlock[] labels;
        bool turbo;

        public event Action<bool> Changed;

        public ModeSegment(double width, double height)
        {
            Width = width; Height = height;
            Background = Brushes.Transparent;
            Cursor = Cursors.Hand;
            segW = width / 2.0;

            Border bg = new Border();
            bg.CornerRadius = new CornerRadius(height / 2);
            bg.Background = Palette.A(Color.FromRgb(0, 0, 0), 0.30);
            bg.BorderBrush = Palette.A(Colors.White, 0.16);
            bg.BorderThickness = new Thickness(1);
            Children.Add(bg);

            thumb = new Border();
            thumb.Width = segW - 6;
            thumb.Height = height - 8;
            thumb.CornerRadius = new CornerRadius((height - 8) / 2);
            thumb.HorizontalAlignment = HorizontalAlignment.Left;
            thumb.VerticalAlignment = VerticalAlignment.Center;
            thumb.Margin = new Thickness(3, 0, 0, 0);
            thumb.Background = Palette.AccentFill(false);
            thumb.RenderTransform = tt;
            DropShadowEffect glow = new DropShadowEffect();
            glow.BlurRadius = 18; glow.ShadowDepth = 0; glow.Opacity = 0.55; glow.Color = Palette.MintDeep;
            thumb.Effect = glow;
            Children.Add(thumb);

            Grid cols = new Grid();
            cols.ColumnDefinitions.Add(new ColumnDefinition());
            cols.ColumnDefinitions.Add(new ColumnDefinition());
            Children.Add(cols);

            safeText = MakeLabel("SAFE", false);
            turboText = MakeLabel("TURBO", true);
            Grid.SetColumn(safeText, 0); cols.Children.Add(safeText);
            Grid.SetColumn(turboText, 1); cols.Children.Add(turboText);
            labels = new TextBlock[] { safeText, turboText };

            // single click handler on the whole control: left half = Safe, right half = Turbo
            MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
            {
                Point p = e.GetPosition(this);
                Diag.Log("ModeSegment click x=" + p.X + " width=" + Width);
                Pick(p.X >= Width / 2.0);
                e.Handled = true;
            };
        }

        TextBlock MakeLabel(string text, bool isTurbo)
        {
            TextBlock t = new TextBlock();
            t.Text = text;
            t.FontFamily = Palette.Mono;
            t.FontSize = 12.5;
            t.FontWeight = FontWeights.Bold;
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            t.Cursor = Cursors.Hand;
            t.IsHitTestVisible = false;
            return t;
        }

        void Pick(bool toTurbo)
        {
            Diag.Log("ModeSegment.Pick " + toTurbo + " (already=" + turbo + ")");
            if (turbo == toTurbo) return;
            SetTurbo(toTurbo, true);
            Action<bool> ev = Changed;
            if (ev != null) ev(turbo);
        }

        public bool IsTurbo { get { return turbo; } }

        public void SetTurbo(bool toTurbo, bool animate)
        {
            turbo = toTurbo;
            thumb.Background = Palette.AccentFill(turbo);
            DropShadowEffect glow = thumb.Effect as DropShadowEffect;
            if (glow != null) glow.Color = turbo ? Palette.EmberDeep : Palette.MintDeep;

            Color onColor = Color.FromRgb(0x05, 0x12, 0x0F);
            safeText.Foreground = Palette.B(turbo ? Palette.Muted : onColor);
            turboText.Foreground = Palette.B(turbo ? Color.FromRgb(0x1C, 0x0A, 0x04) : Palette.Muted);

            double to = turbo ? segW : 0;
            if (animate)
            {
                DoubleAnimation da = new DoubleAnimation(to, TimeSpan.FromMilliseconds(220));
                da.EasingFunction = new CubicEase() { EasingMode = EasingMode.EaseOut };
                tt.BeginAnimation(TranslateTransform.XProperty, da);
            }
            else
            {
                tt.BeginAnimation(TranslateTransform.XProperty, null);
                tt.X = to;
            }
        }
    }

    /// <summary>Pill-shaped preset chip. Custom chips carry a small delete cross; right-click edits them.</summary>
    public class PresetChipView : Border
    {
        public Preset Preset;
        readonly TextBlock label;
        readonly TextBlock remove;
        bool active, hover, turboActive;

        public event Action<Preset> Clicked;
        public event Action<Preset> RemoveClicked;
        public event Action<Preset> EditRequested;

        public PresetChipView(Preset preset)
        {
            Preset = preset;
            Height = 34;
            CornerRadius = new CornerRadius(17);
            Padding = new Thickness(14, 0, preset.BuiltIn ? 14 : 8, 0);
            Margin = new Thickness(0, 0, 8, 0);
            Cursor = Cursors.Hand;
            VerticalAlignment = VerticalAlignment.Center;
            Background = Brushes.Transparent;
            BorderThickness = new Thickness(1);
            ToolTipService.SetToolTip(this, preset.Summary + (preset.BuiltIn ? "" : "\nRight-click to edit \u00B7 \u2715 to delete"));

            StackPanel row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            row.VerticalAlignment = VerticalAlignment.Center;

            label = new TextBlock();
            label.Text = preset.Name;
            label.FontFamily = Palette.Sans;
            label.FontSize = 12.5;
            label.FontWeight = FontWeights.SemiBold;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.IsHitTestVisible = false;
            row.Children.Add(label);

            if (!preset.BuiltIn)
            {
                remove = new TextBlock();
                remove.Text = "\u2715";
                remove.FontFamily = Palette.Sans;
                remove.FontSize = 9;
                remove.FontWeight = FontWeights.Bold;
                remove.Margin = new Thickness(8, 1, 0, 0);
                remove.VerticalAlignment = VerticalAlignment.Center;
                remove.Cursor = Cursors.Hand;
                remove.MouseEnter += delegate
                {
                    remove.Foreground = active ? Palette.B(Color.FromRgb(0x06, 0x12, 0x10)) : Palette.B(Palette.Danger);
                };
                remove.MouseLeave += delegate { Paint(); };
                remove.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    Action<Preset> ev = RemoveClicked;
                    if (ev != null) ev(Preset);
                };
                row.Children.Add(remove);
            }
            Child = row;

            MouseEnter += delegate { hover = true; Paint(); };
            MouseLeave += delegate { hover = false; Paint(); };
            MouseLeftButtonUp += delegate
            {
                Action<Preset> ev = Clicked;
                if (ev != null) ev(Preset);
            };
            MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                if (Preset.BuiltIn) return;
                e.Handled = true;
                Action<Preset> ev = EditRequested;
                if (ev != null) ev(Preset);
            };

            Paint();
        }

        public void SetState(bool isActive, bool turbo)
        {
            active = isActive;
            turboActive = turbo;
            Paint();
        }

        void Paint()
        {
            Color top = turboActive ? Palette.Ember : Palette.Mint;
            Color bottom = turboActive ? Palette.EmberDeep : Palette.MintDeep;
            if (active)
            {
                Background = Palette.HGrad(top, bottom);
                BorderBrush = Palette.A(Colors.White, 0.42);
                label.Foreground = Palette.B(Color.FromRgb(0x06, 0x12, 0x10));
                if (remove != null) remove.Foreground = Palette.A(Color.FromRgb(0x06, 0x12, 0x10), 0.72);
            }
            else
            {
                Background = Palette.A(Colors.White, hover ? 0.12 : 0.05);
                BorderBrush = Palette.A(Colors.White, hover ? 0.34 : 0.16);
                label.Foreground = Palette.B(hover ? Colors.White : Palette.Ink);
                if (remove != null) remove.Foreground = Palette.A(Palette.Muted, 0.95);
            }
        }
    }

    /// <summary>Flat tactile glass button. Hover brightens the fill and border, press sinks slightly.</summary>
    public class GlassButton : Border
    {
        readonly TextBlock label;
        readonly bool primary;
        private Color accent;
        bool hover, down;
        readonly ScaleTransform scale = new ScaleTransform(1, 1);
        readonly TranslateTransform move = new TranslateTransform(0, 0);
        TransformGroup tg;

        public event Action Clicked;

        public GlassButton(string text, bool primary, Color accent, double height)
        {
            this.primary = primary;
            this.accent = accent;
            CornerRadius = new CornerRadius(11);
            Padding = new Thickness(16, 0, 16, 0);
            Height = height;
            Cursor = Cursors.Hand;
            Background = Brushes.Transparent; // needed for hit testing
            label = new TextBlock();
            label.Text = text;
            label.FontFamily = Palette.Mono;
            label.FontSize = 12;
            label.FontWeight = FontWeights.SemiBold;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.HorizontalAlignment = HorizontalAlignment.Center;
            Child = label;
            tg = new TransformGroup();
            tg.Children.Add(scale);
            tg.Children.Add(move);
            RenderTransform = tg;
            RenderTransformOrigin = new Point(0.5, 0.5);
            Paint();

            MouseEnter += delegate { hover = true; Paint(); };
            MouseLeave += delegate { hover = false; down = false; Paint(); };
            MouseLeftButtonDown += delegate { down = true; Paint(); };
            MouseLeftButtonUp += delegate
            {
                bool wasDown = down;
                down = false; Paint();
                if (wasDown)
                {
                    Action ev = Clicked;
                    if (ev != null) ev();
                }
            };
        }

        public void SetAccent(Color c) { accent = c; Paint(); }

        public void SetText(string text) { label.Text = text ?? ""; }

        void Paint()
        {
            if (primary)
            {
                Color a = accent;
                Color dark = Color.FromRgb((byte)(a.R * 0.68), (byte)(a.G * 0.80), (byte)(a.B * 0.78));
                Background = Palette.HGrad(a, dark);
                BorderBrush = Palette.A(Colors.White, 0.4);
                label.Foreground = Palette.B(Color.FromRgb(0x06, 0x12, 0x10));
            }
            else
            {
                Background = Palette.A(Colors.White, hover ? 0.13 : 0.06);
                BorderBrush = Palette.A(Colors.White, hover ? 0.38 : 0.18);
                label.Foreground = Palette.B(hover ? Colors.White : Palette.Ink);
            }
            BorderThickness = new Thickness(1);
            scale.ScaleX = scale.ScaleY = down ? 0.97 : 1.0;
            move.Y = down ? 1 : 0;
        }
    }
}
