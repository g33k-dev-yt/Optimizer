using System;
using System.Collections.Generic;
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
    /// <summary>
    /// Theme state (1.8.0): dark is the default Fluent-style palette, light is a secondary option.
    /// Apply() swaps the mutable palette tokens in place; the window rebuilds its shell after a change.
    /// </summary>
    public static class Theme
    {
        public static bool Animations = true;
        public static bool IsLight { get; private set; }
        public static string Name { get; private set; }

        static Theme() { Name = "dark"; }

        public static void Apply(string name)
        {
            bool light = string.Equals(Settings.CleanTheme(name), "light", StringComparison.Ordinal);
            IsLight = light;
            Name = light ? "light" : "dark";
            if (light)
            {
                Palette.Ink = Color.FromRgb(0x15, 0x18, 0x1D);
                Palette.Muted = Color.FromRgb(0x5C, 0x65, 0x73);
                Palette.Dim = Color.FromRgb(0x8A, 0x93, 0xA0);
                Palette.Accent = Color.FromRgb(0x2F, 0x74, 0xE0);
                Palette.AccentDeep = Color.FromRgb(0x25, 0x5F, 0xC0);
                Palette.Green = Color.FromRgb(0x17, 0x91, 0x6A);
                Palette.Amber = Color.FromRgb(0xB9, 0x77, 0x0F);
                Palette.Danger = Color.FromRgb(0xC9, 0x3B, 0x3B);
                Palette.Bg = Color.FromRgb(0xF3, 0xF4, 0xF6);
                Palette.Secondary = Color.FromRgb(0xFF, 0xFF, 0xFF);
                Palette.Sidebar = Color.FromRgb(0xFF, 0xFF, 0xFF);
                Palette.Card = Color.FromRgb(0xFF, 0xFF, 0xFF);
                Palette.Raise = Color.FromRgb(0xEE, 0xF1, 0xF5);
                Palette.Well = Color.FromRgb(0xE9, 0xEC, 0xF1);
                Palette.Track = Color.FromRgb(0xD3, 0xD8, 0xE0);
                Palette.Line = Color.FromRgb(0xDF, 0xE2, 0xE8);
            }
            else
            {
                Palette.Ink = Color.FromRgb(0xF1, 0xF3, 0xF6);
                Palette.Muted = Color.FromRgb(0x9B, 0xA1, 0xAC);
                Palette.Dim = Color.FromRgb(0x6E, 0x76, 0x83);
                Palette.Accent = Color.FromRgb(0x39, 0x87, 0xF5);
                Palette.AccentDeep = Color.FromRgb(0x2B, 0x6F, 0xD6);
                Palette.Green = Color.FromRgb(0x38, 0xB5, 0x8A);
                Palette.Amber = Color.FromRgb(0xE5, 0xA3, 0x4B);
                Palette.Danger = Color.FromRgb(0xE0, 0x52, 0x52);
                Palette.Bg = Color.FromRgb(0x11, 0x13, 0x18);
                Palette.Secondary = Color.FromRgb(0x19, 0x1B, 0x20);
                Palette.Sidebar = Color.FromRgb(0x19, 0x1B, 0x20);
                Palette.Card = Color.FromRgb(0x20, 0x23, 0x2A);
                Palette.Raise = Color.FromRgb(0x28, 0x2C, 0x34);
                Palette.Well = Color.FromRgb(0x15, 0x17, 0x1C);
                Palette.Track = Color.FromRgb(0x30, 0x34, 0x3D);
                Palette.Line = Color.FromRgb(0x30, 0x34, 0x3D);
            }
        }
    }

    /// <summary>Palette + typography + small factory helpers. Tokens are swapped by Theme.Apply.</summary>
    public static class Palette
    {
        // text
        public static Color Ink = Color.FromRgb(0xF1, 0xF3, 0xF6);
        public static Color Muted = Color.FromRgb(0x9B, 0xA1, 0xAC);
        public static Color Dim = Color.FromRgb(0x6E, 0x76, 0x83);
        // interactive accent (blue): primary buttons, switches, active items, selections
        public static Color Accent = Color.FromRgb(0x39, 0x87, 0xF5);
        public static Color AccentDeep = Color.FromRgb(0x2B, 0x6F, 0xD6);
        // semantic colours, reserved for state: green = healthy/active, amber = warning, red = critical
        public static Color Green = Color.FromRgb(0x38, 0xB5, 0x8A);
        public static Color Amber = Color.FromRgb(0xE5, 0xA3, 0x4B);
        public static Color Danger = Color.FromRgb(0xE0, 0x52, 0x52);
        // surfaces
        public static Color Bg = Color.FromRgb(0x11, 0x13, 0x18);
        public static Color Secondary = Color.FromRgb(0x19, 0x1B, 0x20);
        public static Color Sidebar = Color.FromRgb(0x19, 0x1B, 0x20);
        public static Color Card = Color.FromRgb(0x20, 0x23, 0x2A);
        public static Color Raise = Color.FromRgb(0x28, 0x2C, 0x34);
        public static Color Well = Color.FromRgb(0x15, 0x17, 0x1C);
        public static Color Track = Color.FromRgb(0x30, 0x34, 0x3D);
        public static Color Line = Color.FromRgb(0x30, 0x34, 0x3D);

        // legacy names kept so older call sites keep compiling against the same tokens
        public static Color Mint { get { return Accent; } }
        public static Color MintDeep { get { return AccentDeep; } }
        public static Color Ember { get { return Accent; } }
        public static Color EmberDeep { get { return AccentDeep; } }
        public static Color BgTop { get { return Bg; } }
        public static Color BgBottom { get { return Bg; } }
        public static Color Success { get { return Green; } }
        public static Color Warning { get { return Amber; } }
        public static Color Error { get { return Danger; } }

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

        /// <summary>Subtle 1px border colour. Signature kept so older call sites keep working.</summary>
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

        /// <summary>No glow: returns an invisible, frozen effect so old assignments stay harmless.</summary>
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

        /// <summary>Flat accent fill (controls no longer change colour with the mode).</summary>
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

        public static Color Darken(Color c, int amount)
        {
            return Color.FromRgb((byte)Math.Max(0, c.R - amount), (byte)Math.Max(0, c.G - amount), (byte)Math.Max(0, c.B - amount));
        }

        /// <summary>Mixes c toward white (amount &gt; 0) or black (amount &lt; 0). 0..1</summary>
        public static Color Mix(Color c, Color toward, double amount)
        {
            amount = Math.Max(0, Math.Min(1, amount));
            return Color.FromRgb(
                (byte)Math.Round(c.R + (toward.R - c.R) * amount),
                (byte)Math.Round(c.G + (toward.G - c.G) * amount),
                (byte)Math.Round(c.B + (toward.B - c.B) * amount));
        }
    }

    /// <summary>Shared factory helpers.</summary>
    public static class Ui
    {
        public static readonly FontFamily IconFont = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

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

        /// <summary>Fluent icon glyph rendered in the system icon font.</summary>
        public static TextBlock Icon(string glyph, double size, Color color)
        {
            TextBlock t = Txt(glyph, size, color, FontWeights.Normal, IconFont);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.IsHitTestVisible = false;
            return t;
        }

        /// <summary>Uppercase section label in muted monospace.</summary>
        public static TextBlock Eyebrow(string text)
        {
            TextBlock t = Txt((text ?? "").ToUpperInvariant(), 10.5, Palette.Muted, FontWeights.SemiBold, Palette.Mono);
            return t;
        }

        public static TextBlock Wrap(TextBlock t)
        {
            t.TextWrapping = TextWrapping.Wrap;
            t.LineHeight = Math.Round(t.FontSize * 1.5);
            t.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            t.VerticalAlignment = VerticalAlignment.Top;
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

        /// <summary>Gentle fade + rise used for page switches and freshly revealed content.</summary>
        public static void FadeIn(UIElement el, double shiftY)
        {
            if (el == null) return;
            if (!Theme.Animations)
            {
                el.Opacity = 1;
                return;
            }
            el.Opacity = 0;
            TranslateTransform tt = new TranslateTransform(0, shiftY);
            el.RenderTransform = tt;
            DoubleAnimation fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170));
            fade.EasingFunction = new CubicEase() { EasingMode = EasingMode.EaseOut };
            el.BeginAnimation(UIElement.OpacityProperty, fade);
            DoubleAnimation slide = new DoubleAnimation(shiftY, 0, TimeSpan.FromMilliseconds(210));
            slide.EasingFunction = new CubicEase() { EasingMode = EasingMode.EaseOut };
            tt.BeginAnimation(TranslateTransform.YProperty, slide);
        }

        /// <summary>Installs a slim scrollbar style (8px, rounded thumb) matching the current theme.</summary>
        public static void ApplySlimScrollBars(FrameworkElement target)
        {
            if (target == null) return;
            string thumb = Theme.IsLight ? "#44000000" : "#3DFFFFFF";
            const string xaml =
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='{x:Type ScrollBar}'>"
                + "<Setter Property='Width' Value='8'/><Setter Property='MinWidth' Value='8'/>"
                + "<Setter Property='Background' Value='Transparent'/>"
                + "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='{x:Type ScrollBar}'>"
                + "<Grid Background='Transparent'><Track x:Name='PART_Track' IsDirectionReversed='True'>"
                + "<Track.DecreaseRepeatButton><RepeatButton Command='{x:Static ScrollBar.PageUpCommand}' Opacity='0' Focusable='False'/></Track.DecreaseRepeatButton>"
                + "<Track.IncreaseRepeatButton><RepeatButton Command='{x:Static ScrollBar.PageDownCommand}' Opacity='0' Focusable='False'/></Track.IncreaseRepeatButton>"
                + "<Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='{x:Type Thumb}'>"
                + "<Border CornerRadius='4' Background='__THUMB__' Margin='1'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>"
                + "</Track></Grid></ControlTemplate></Setter.Value></Setter></Style>";
            try
            {
                Style st = (Style)System.Windows.Markup.XamlReader.Parse(xaml.Replace("__THUMB__", thumb));
                target.Resources[typeof(ScrollBar)] = st;
            }
            catch (Exception ex) { CrashLog.Write("slim scrollbar style", ex); }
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

    /// <summary>Toggle switch: accent track when on, muted track when off, round thumb. Thumb slides when animations are on.</summary>
    public class ToggleSwitch : Grid
    {
        readonly double w, h;
        readonly Border track;
        readonly Border thumb;
        readonly TranslateTransform tt = new TranslateTransform();
        Color accentTop, accentBottom;
        bool isOn, hover;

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
            track.BorderThickness = new Thickness(1);
            Children.Add(track);

            double d = h - 6;
            thumb = new Border();
            thumb.Width = d; thumb.Height = d;
            thumb.CornerRadius = new CornerRadius(d / 2.0);
            thumb.HorizontalAlignment = HorizontalAlignment.Left;
            thumb.VerticalAlignment = VerticalAlignment.Center;
            thumb.Margin = new Thickness(3, 0, 0, 0);
            thumb.RenderTransform = tt;
            thumb.IsHitTestVisible = false;
            Children.Add(thumb);

            MouseEnter += delegate { hover = true; PaintTrack(); };
            MouseLeave += delegate { hover = false; PaintTrack(); };
            MouseLeftButtonUp += delegate { Toggle(); };
            PaintTrack();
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

        /// <summary>Kept for compatibility: the theme uses the single blue accent.</summary>
        public void SetAccent(Color top, Color bottom)
        {
            accentTop = top;
            accentBottom = bottom;
            PaintTrack();
        }

        void PaintTrack()
        {
            Color onColor = hover ? Palette.Lighten(Palette.Accent, 14) : Palette.Accent;
            if (isOn)
            {
                track.Background = Palette.B(onColor);
                track.BorderBrush = Palette.B(onColor);
                thumb.Background = Palette.B(Colors.White);
            }
            else
            {
                Color offColor = Theme.IsLight ? Palette.Mix(Palette.Track, Colors.Black, hover ? 0.10 : 0) : Palette.Mix(Palette.Track, Colors.Black, hover ? 0.18 : 0);
                track.Background = Palette.B(offColor);
                track.BorderBrush = Palette.B(Theme.IsLight ? Palette.Line : Palette.Mix(Palette.Track, Colors.Black, 0.12));
                thumb.Background = Palette.B(Theme.IsLight ? Colors.White : Color.FromRgb(0xD5, 0xDA, 0xE0));
            }
        }

        public void SetOn(bool on, bool animate)
        {
            isOn = on;
            double onX = w - (h - 6) - 6;
            double offX = 0;
            double to = on ? onX : offX;
            PaintTrack();

            if (animate && Theme.Animations)
            {
                DoubleAnimation da = new DoubleAnimation(to, TimeSpan.FromMilliseconds(150));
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

    /// <summary>Segmented Safe / Turbo switch: recessed well, accent thumb slides to the selected side.</summary>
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
            if (animate && Theme.Animations)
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

    /// <summary>Preset chip (kept for compatibility): 6px corners, accent fill when selected.</summary>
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
                BorderBrush = Palette.B(hover ? Palette.Mix(Palette.Line, Palette.Ink, 0.22) : Palette.Line);
                label.Foreground = Palette.B(hover ? Palette.Ink : Palette.Mix(Palette.Ink, Palette.Bg, 0.12));
                if (remove != null) remove.Foreground = Palette.B(Palette.Muted);
            }
        }
    }

    /// <summary>Flat button. Primary = accent fill; secondary = subtle raised surface with a 1px border. Press sinks 1px.</summary>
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

        /// <summary>Kept for compatibility: the theme uses the single accent colour.</summary>
        public void SetAccent(Color c) { accent = c; }

        public void SetText(string text) { label.Text = text ?? ""; }

        void Paint()
        {
            if (primary)
            {
                Color baseColor = accent;
                Color bg = down ? Palette.Darken(baseColor, 14) : (hover ? Palette.Lighten(baseColor, 16) : baseColor);
                Background = Palette.B(bg);
                BorderBrush = Palette.B(bg);
                label.Foreground = Palette.B(Colors.White);
                label.FontWeight = FontWeights.SemiBold;
            }
            else
            {
                Color bg = down ? Palette.Well : (hover ? (Theme.IsLight ? Palette.Mix(Palette.Raise, Colors.Black, 0.05) : Palette.Mix(Palette.Raise, Colors.White, 0.06)) : Palette.Raise);
                Background = Palette.B(bg);
                BorderBrush = Palette.B(hover ? Palette.Mix(Palette.Line, Palette.Ink, 0.20) : Palette.Line);
                label.Foreground = Palette.B(Palette.Ink);
                label.FontWeight = FontWeights.SemiBold;
            }
            BorderThickness = new Thickness(1);
            move.Y = down ? 1 : 0;
        }
    }

    /// <summary>
    /// Minimal Fluent-style drop-down: recessed field with a chevron that opens a popup list.
    /// SetItems() fills the list, SetSelected() picks without raising Changed, a user pick raises Changed.
    /// </summary>
    public class Dropdown : Border
    {
        readonly TextBlock valueText;
        readonly TextBlock arrow;
        readonly Popup popup;
        readonly StackPanel list;
        readonly Border box;
        readonly List<string> items = new List<string>();
        string selected = "";
        string placeholder = "";
        bool hover, open;

        public event Action<string> Changed;

        public Dropdown(double width, double height)
        {
            Width = width; Height = height;
            CornerRadius = new CornerRadius(6);
            BorderThickness = new Thickness(1);
            Cursor = Cursors.Hand;
            Background = Palette.B(Palette.Well);
            BorderBrush = Palette.B(Palette.Line);
            SnapsToDevicePixels = true;

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
            valueText = Ui.Txt("", 12, Palette.Ink, FontWeights.Normal, Palette.Sans);
            valueText.Margin = new Thickness(10, 0, 2, 0);
            valueText.TextTrimming = TextTrimming.CharacterEllipsis;
            valueText.IsHitTestVisible = false;
            g.Children.Add(valueText);
            arrow = Ui.Icon("\uE70D", 9, Palette.Muted);
            Grid.SetColumn(arrow, 1);
            g.Children.Add(arrow);
            Child = g;

            list = new StackPanel();
            box = new Border();
            box.CornerRadius = new CornerRadius(6);
            box.Background = Palette.B(Palette.Card);
            box.BorderBrush = Palette.B(Palette.Line);
            box.BorderThickness = new Thickness(1);
            box.Padding = new Thickness(4);
            box.Margin = new Thickness(8, 5, 8, 10);
            DropShadowEffect shadow = new DropShadowEffect();
            shadow.BlurRadius = 14;
            shadow.ShadowDepth = 4;
            shadow.Opacity = 0.40;
            shadow.Color = Colors.Black;
            box.Effect = shadow;
            ScrollViewer scroll = new ScrollViewer();
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroll.MaxHeight = 232;
            scroll.Content = list;
            box.Child = scroll;

            Grid holder = new Grid();
            holder.Width = width;
            holder.Children.Add(box);

            popup = new Popup();
            popup.Child = holder;
            popup.PlacementTarget = this;
            popup.Placement = PlacementMode.Bottom;
            popup.StaysOpen = false;
            popup.AllowsTransparency = true;
            popup.PopupAnimation = Theme.Animations ? PopupAnimation.Fade : PopupAnimation.None;
            popup.Closed += delegate { open = false; Paint(); };

            MouseEnter += delegate { hover = true; Paint(); };
            MouseLeave += delegate { hover = false; Paint(); };
            MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (items.Count == 0) return;
                popup.IsOpen = !popup.IsOpen;
                open = popup.IsOpen;
                Paint();
            };
        }

        public string Selected { get { return selected; } }

        public void SetPlaceholder(string text)
        {
            placeholder = text ?? "";
            valueText.Text = selected.Length > 0 ? selected : placeholder;
        }

        /// <summary>Replaces the list. Keeps the current selection when it is still available, else picks the first item.</summary>
        public void SetItems(IEnumerable<string> values)
        {
            items.Clear();
            list.Children.Clear();
            if (values != null)
            {
                foreach (string v in values)
                {
                    if (v == null) continue;
                    items.Add(v);
                    list.Children.Add(MakeRow(v));
                }
            }
            if (!items.Contains(selected))
            {
                selected = items.Count > 0 ? items[0] : "";
            }
            Paint();
        }

        public void SetSelected(string value, bool animate)
        {
            if (value == null) value = "";
            if (items.Count > 0 && !items.Contains(value)) return;
            selected = value;
            Paint();
            foreach (UIElement child in list.Children)
            {
                Border row = child as Border;
                if (row != null) PaintRow(row);
            }
        }

        Border MakeRow(string text)
        {
            Border row = new Border();
            row.CornerRadius = new CornerRadius(4);
            row.Height = 28;
            row.Padding = new Thickness(8, 0, 8, 0);
            row.Background = Brushes.Transparent;
            row.Cursor = Cursors.Hand;
            row.Tag = text;
            TextBlock t = Ui.Txt(text, 12, Palette.Ink, FontWeights.Normal, Palette.Sans);
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            t.IsHitTestVisible = false;
            row.Child = t;
            row.MouseEnter += delegate { if (!string.Equals(text, selected, StringComparison.Ordinal)) row.Background = Palette.B(Palette.Raise); };
            row.MouseLeave += delegate { PaintRow(row); };
            row.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                popup.IsOpen = false;
                open = false;
                Paint();
                if (!string.Equals(selected, text, StringComparison.Ordinal))
                {
                    selected = text;
                    Paint();
                    Action<string> ev = Changed;
                    if (ev != null) ev(selected);
                }
            };
            PaintRow(row);
            return row;
        }

        void PaintRow(Border row)
        {
            string text = row.Tag as string;
            bool isSel = string.Equals(text, selected, StringComparison.Ordinal);
            row.Background = isSel ? Palette.A(Palette.Accent, Theme.IsLight ? 0.12 : 0.16) : Brushes.Transparent;
            TextBlock t = row.Child as TextBlock;
            if (t != null)
            {
                t.Foreground = Palette.B(isSel ? Palette.Accent : Palette.Ink);
                t.FontWeight = isSel ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }

        void Paint()
        {
            valueText.Text = selected.Length > 0 ? selected : placeholder;
            valueText.Foreground = Palette.B(selected.Length > 0 ? Palette.Ink : Palette.Muted);
            BorderBrush = Palette.B(open || hover ? Palette.Accent : Palette.Line);
            arrow.Foreground = Palette.B(open || hover ? Palette.Accent : Palette.Muted);
            arrow.Text = open ? "\uE70E" : "\uE70D";
        }
    }
}
