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
    /// <summary>Palette + typography + small factory helpers for the flat utility UI.</summary>
    public static class Palette
    {
        // text
        public static readonly Color Ink = Color.FromRgb(0xE7, 0xE9, 0xEC);
        public static readonly Color Muted = Color.FromRgb(0x9A, 0xA1, 0xA9);
        public static readonly Color Dim = Color.FromRgb(0x6B, 0x72, 0x7A);
        // interactive accent (blue): primary buttons, switches, selected controls
        public static readonly Color Accent = Color.FromRgb(0x4D, 0x8D, 0xF7);
        public static readonly Color AccentDeep = Color.FromRgb(0x2E, 0x6B, 0xD4);
        // semantic colours, reserved for state: green = healthy/active, amber = warning, red = critical
        public static readonly Color Green = Color.FromRgb(0x3F, 0xB2, 0x7F);
        public static readonly Color Amber = Color.FromRgb(0xE2, 0xA9, 0x4A);
        public static readonly Color Danger = Color.FromRgb(0xE5, 0x64, 0x5C);
        // surfaces
        public static readonly Color Bg = Color.FromRgb(0x12, 0x14, 0x17);
        public static readonly Color Sidebar = Color.FromRgb(0x0F, 0x11, 0x14);
        public static readonly Color Card = Color.FromRgb(0x1A, 0x1D, 0x21);
        public static readonly Color Raise = Color.FromRgb(0x22, 0x26, 0x2B);
        public static readonly Color Well = Color.FromRgb(0x14, 0x17, 0x1A);
        public static readonly Color Track = Color.FromRgb(0x2A, 0x2F, 0x35);
        public static readonly Color Line = Color.FromRgb(0x26, 0x2A, 0x30);

        // legacy names kept so older call sites keep compiling against the same tokens
        public static readonly Color Mint = Accent;
        public static readonly Color MintDeep = AccentDeep;
        public static readonly Color Ember = Accent;
        public static readonly Color EmberDeep = AccentDeep;
        public static readonly Color BgTop = Bg;
        public static readonly Color BgBottom = Bg;

        public static readonly FontFamily Display = new FontFamily("Segoe UI Variable Display, Segoe UI");
        public static readonly FontFamily Sans = new FontFamily("Segoe UI Variable Text, Segoe UI");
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

        /// <summary>Crisp 1px border colour (kept as a brush factory so old call sites keep working).</summary>
        public static LinearGradientBrush Hairline(double topAlpha, double bottomAlpha)
        {
            LinearGradientBrush g = new LinearGradientBrush();
            g.StartPoint = new Point(0, 0);
            g.EndPoint = new Point(1, 1);
            g.GradientStops.Add(new GradientStop(Line, 0));
            g.GradientStops.Add(new GradientStop(Line, 1));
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

        /// <summary>Card surface: flat solid colour.</summary>
        public static LinearGradientBrush GlassFill()
        {
            LinearGradientBrush g = new LinearGradientBrush();
            g.StartPoint = new Point(0, 0);
            g.EndPoint = new Point(0, 1);
            g.GradientStops.Add(new GradientStop(Card, 0));
            g.GradientStops.Add(new GradientStop(Card, 1));
            g.Freeze();
            return g;
        }

        /// <summary>Recessed well surface (inputs, tracks, popup bodies): flat solid colour.</summary>
        public static LinearGradientBrush WellFill()
        {
            LinearGradientBrush g = new LinearGradientBrush();
            g.StartPoint = new Point(0, 0);
            g.EndPoint = new Point(0, 1);
            g.GradientStops.Add(new GradientStop(Well, 0));
            g.GradientStops.Add(new GradientStop(Well, 1));
            g.Freeze();
            return g;
        }

        /// <summary>No glow in the flat theme; returns an invisible, frozen effect so old assignments stay harmless.</summary>
        public static DropShadowEffect Glow(Color c, double opacity, double blur)
        {
            DropShadowEffect fx = new DropShadowEffect();
            fx.Color = c;
            fx.BlurRadius = 0;
            fx.ShadowDepth = 0;
            fx.Opacity = 0;
            fx.Freeze();
            return fx;
        }

        /// <summary>Flat accent fill (the mode no longer changes the colour of controls).</summary>
        public static LinearGradientBrush AccentFill(bool turbo)
        {
            return HGrad(Accent, Accent);
        }

        public static LinearGradientBrush AccentFill(Color top, Color bottom)
        {
            return HGrad(Accent, Accent);
        }

        public static Color Lighten(Color c, int amount)
        {
            return Color.FromRgb((byte)Math.Min(255, c.R + amount), (byte)Math.Min(255, c.G + amount), (byte)Math.Min(255, c.B + amount));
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

    /// <summary>Flat card: solid surface, crisp 1px border, 8px corners. No glow, no shadow.</summary>
    public class GlassCard : Border
    {
        public GlassCard()
        {
            CornerRadius = new CornerRadius(8);
            Background = Palette.B(Palette.Card);
            BorderBrush = Palette.B(Palette.Line);
            BorderThickness = new Thickness(1);
            SnapsToDevicePixels = true;
        }

        public GlassCard(double padding) : this()
        {
            Padding = new Thickness(padding);
        }
    }

    /// <summary>Toggle switch: blue track when on, recessed grey track when off, round thumb. No effects.</summary>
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

            double r = h / 2.0;
            track = new Border();
            track.CornerRadius = new CornerRadius(r);
            track.Background = Palette.B(Palette.Track);
            track.BorderBrush = Palette.A(Colors.White, 0.10);
            track.BorderThickness = new Thickness(1);
            Children.Add(track);

            double d = h - 6;
            thumb = new Border();
            thumb.Width = d; thumb.Height = d;
            thumb.CornerRadius = new CornerRadius(d / 2.0);
            thumb.HorizontalAlignment = HorizontalAlignment.Left;
            thumb.VerticalAlignment = VerticalAlignment.Center;
            thumb.Margin = new Thickness(3, 0, 0, 0);
            thumb.Background = Palette.B(Color.FromRgb(0xD5, 0xDA, 0xE0));
            thumb.RenderTransform = tt;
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

        /// <summary>Kept for compatibility: the flat theme always uses the single blue accent.</summary>
        public void SetAccent(Color top, Color bottom)
        {
            accentTop = top;
            accentBottom = bottom;
            if (isOn) track.Background = Palette.B(Palette.Accent);
        }

        public void SetOn(bool on, bool animate)
        {
            isOn = on;
            double onX = w - (h - 6) - 6;
            double offX = 0;
            double to = on ? onX : offX;

            if (on)
            {
                track.Background = Palette.B(Palette.Accent);
                track.BorderBrush = Palette.B(Palette.Accent);
                thumb.Background = Palette.B(Colors.White);
            }
            else
            {
                track.Background = Palette.B(Palette.Track);
                track.BorderBrush = Palette.A(Colors.White, 0.10);
                thumb.Background = Palette.B(Color.FromRgb(0xD5, 0xDA, 0xE0));
            }

            if (animate)
            {
                DoubleAnimation da = new DoubleAnimation(to, TimeSpan.FromMilliseconds(140));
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

    /// <summary>Segmented Safe / Turbo switch: recessed well, flat blue thumb on the selected side.</summary>
    public class ModeSegment : Grid
    {
        readonly double segW;
        readonly Border thumb;
        readonly TranslateTransform tt = new TranslateTransform();
        readonly TextBlock safeText, turboText;
        bool turbo;

        public event Action<bool> Changed;

        public ModeSegment(double width, double height)
        {
            Width = width; Height = height;
            Background = Brushes.Transparent;
            Cursor = Cursors.Hand;
            segW = width / 2.0;

            Border bg = new Border();
            bg.CornerRadius = new CornerRadius(6);
            bg.Background = Palette.B(Palette.Well);
            bg.BorderBrush = Palette.B(Palette.Line);
            bg.BorderThickness = new Thickness(1);
            Children.Add(bg);

            thumb = new Border();
            thumb.Width = segW - 6;
            thumb.Height = height - 8;
            thumb.CornerRadius = new CornerRadius(4);
            thumb.HorizontalAlignment = HorizontalAlignment.Left;
            thumb.VerticalAlignment = VerticalAlignment.Center;
            thumb.Margin = new Thickness(3, 0, 0, 0);
            thumb.Background = Palette.B(Palette.Accent);
            thumb.RenderTransform = tt;
            Children.Add(thumb);

            Grid cols = new Grid();
            cols.ColumnDefinitions.Add(new ColumnDefinition());
            cols.ColumnDefinitions.Add(new ColumnDefinition());
            Children.Add(cols);

            safeText = MakeLabel("Safe");
            turboText = MakeLabel("Turbo");
            Grid.SetColumn(safeText, 0); cols.Children.Add(safeText);
            Grid.SetColumn(turboText, 1); cols.Children.Add(turboText);

            // single click handler on the whole control: left half = Safe, right half = Turbo
            MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
            {
                Point p = e.GetPosition(this);
                Diag.Log("ModeSegment click x=" + p.X + " width=" + Width);
                Pick(p.X >= Width / 2.0);
                e.Handled = true;
            };
        }

        static TextBlock MakeLabel(string text)
        {
            TextBlock t = new TextBlock();
            t.Text = text;
            t.FontFamily = Palette.Sans;
            t.FontSize = 12;
            t.FontWeight = FontWeights.SemiBold;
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
            safeText.Foreground = Palette.B(turbo ? Palette.Muted : Colors.White);
            turboText.Foreground = Palette.B(turbo ? Colors.White : Palette.Muted);

            double to = turbo ? segW : 0;
            if (animate)
            {
                DoubleAnimation da = new DoubleAnimation(to, TimeSpan.FromMilliseconds(180));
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

    /// <summary>Preset chip (used by the app profiles dialog): 6px corners, blue fill when selected.</summary>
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
            Height = 30;
            CornerRadius = new CornerRadius(6);
            Padding = new Thickness(12, 0, preset.BuiltIn ? 12 : 7, 0);
            Margin = new Thickness(0, 0, 6, 6);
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
            label.FontSize = 12;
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
                remove.Margin = new Thickness(7, 1, 0, 0);
                remove.VerticalAlignment = VerticalAlignment.Center;
                remove.Cursor = Cursors.Hand;
                remove.MouseEnter += delegate { remove.Foreground = active ? Palette.B(Colors.White) : Palette.B(Palette.Danger); };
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
            if (active)
            {
                Background = Palette.B(Palette.Accent);
                BorderBrush = Palette.B(Palette.Accent);
                label.Foreground = Palette.B(Colors.White);
                if (remove != null) remove.Foreground = Palette.A(Colors.White, 0.78);
            }
            else
            {
                Background = Palette.B(hover ? Palette.Raise : Palette.Card);
                BorderBrush = Palette.B(hover ? Color.FromRgb(0x3A, 0x41, 0x49) : Palette.Line);
                label.Foreground = Palette.B(hover ? Colors.White : Palette.Ink);
                if (remove != null) remove.Foreground = Palette.B(Palette.Muted);
            }
        }
    }

    /// <summary>Flat button. Primary = blue fill; secondary = raised grey with a 1px border. Press sinks 1px.</summary>
    public class GlassButton : Border
    {
        readonly TextBlock label;
        readonly bool primary;
        private Color accent;
        bool hover, down;
        readonly TranslateTransform move = new TranslateTransform(0, 0);

        public event Action Clicked;

        public GlassButton(string text, bool primary, Color accent, double height)
        {
            this.primary = primary;
            this.accent = accent;
            CornerRadius = new CornerRadius(6);
            Padding = new Thickness(14, 0, 14, 0);
            Height = height;
            Cursor = Cursors.Hand;
            Background = Brushes.Transparent; // needed for hit testing
            label = new TextBlock();
            label.Text = text;
            label.FontFamily = Palette.Sans;
            label.FontSize = 12;
            label.FontWeight = FontWeights.SemiBold;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.HorizontalAlignment = HorizontalAlignment.Center;
            Child = label;
            RenderTransform = move;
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

        /// <summary>Kept for compatibility: the flat theme always uses the single blue accent.</summary>
        public void SetAccent(Color c) { accent = c; }

        public void SetText(string text) { label.Text = text ?? ""; }

        void Paint()
        {
            if (primary)
            {
                Background = Palette.B(hover ? Color.FromRgb(0x5E, 0x9B, 0xFF) : Palette.Accent);
                BorderBrush = Palette.B(hover ? Color.FromRgb(0x6E, 0xA8, 0xFF) : Palette.Accent);
                label.Foreground = Palette.B(Colors.White);
                label.FontWeight = FontWeights.SemiBold;
            }
            else
            {
                Background = Palette.B(hover ? Color.FromRgb(0x2A, 0x2F, 0x36) : Palette.Raise);
                BorderBrush = Palette.B(hover ? Color.FromRgb(0x3A, 0x41, 0x49) : Palette.Line);
                label.Foreground = Palette.B(hover ? Colors.White : Palette.Ink);
                label.FontWeight = FontWeights.SemiBold;
            }
            BorderThickness = new Thickness(1);
            move.Y = down ? 1 : 0;
        }
    }
}
