using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Optimizer
{
    /// <summary>Modal glass dialog listing the versions Optimizer installed over this exe.</summary>
    public sealed class UpdateHistoryDialog : Window
    {
        readonly List<UpdateHistoryEntry> items;

        public UpdateHistoryDialog()
        {
            items = UpdateHistory.List();
            Title = "Update history";
            Width = 560;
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

            PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { e.Handled = true; Close(); }
            };
        }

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

            // ---- header
            Grid header = new Grid();
            header.Background = Brushes.Transparent;
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Ui.WireDrag(this, header); // the close cross sits in here; WireDrag leaves its clicks alone
            sp.Children.Add(header);

            StackPanel titles = new StackPanel();
            header.Children.Add(titles);
            titles.Children.Add(Ui.Txt("Update history", 21, Palette.Ink, FontWeights.SemiBold, Palette.Sans));
            TextBlock sub = Ui.Wrap(Ui.Txt("Every version Optimizer installed over this exe. The build is replaced in place, so this is the record of what changed.", 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans));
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
            close.Child = closeGlyph;
            close.MouseEnter += delegate { close.Background = Palette.A(Colors.White, 0.14); };
            close.MouseLeave += delegate { close.Background = Palette.A(Colors.White, 0.05); };
            close.MouseLeftButtonUp += delegate { Close(); };
            header.Children.Add(close);
            Grid.SetColumn(close, 1);

            // ---- running version
            Border now = new Border();
            now.CornerRadius = new CornerRadius(8);
            now.Background = Palette.A(Palette.Mint, 0.07);
            now.BorderThickness = new Thickness(1);
            now.BorderBrush = Palette.A(Palette.Mint, 0.24);
            now.Padding = new Thickness(14, 10, 14, 10);
            now.Margin = new Thickness(0, 16, 0, 0);
            sp.Children.Add(now);
            Grid nowRow = new Grid();
            nowRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            nowRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            now.Child = nowRow;
            TextBlock nowLabel = Ui.Txt("Running now", 12, Palette.Muted, FontWeights.Normal, Palette.Sans);
            nowLabel.VerticalAlignment = VerticalAlignment.Center;
            nowRow.Children.Add(nowLabel);
            TextBlock nowVersion = Ui.Mono("v" + UpdateService.CurrentVersionText, 12.5, Palette.Mint, FontWeights.Bold);
            nowVersion.VerticalAlignment = VerticalAlignment.Center;
            nowRow.Children.Add(nowVersion);
            Grid.SetColumn(nowVersion, 1);

            // ---- list
            TextBlock eyebrow = Ui.Txt(items.Count == 0 ? "No updates installed yet" : items.Count + (items.Count == 1 ? " update installed" : " updates installed"), 12.5, Palette.Muted, FontWeights.SemiBold, Palette.Sans);
            eyebrow.Margin = new Thickness(0, 18, 0, 8);
            sp.Children.Add(eyebrow);

            ScrollViewer scroll = new ScrollViewer();
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroll.MaxHeight = 280;
            sp.Children.Add(scroll);

            StackPanel list = new StackPanel();
            scroll.Content = list;

            if (items.Count == 0)
            {
                TextBlock empty = Ui.Wrap(Ui.Txt("No automatic updates yet. When Optimizer downloads and installs a new version, it shows up here with the date and the version it replaced. Manual downloads from GitHub do not appear in this list.", 12.5, Palette.Muted, FontWeights.Normal, Palette.Sans));
                empty.Margin = new Thickness(2, 2, 2, 6);
                list.Children.Add(empty);
            }
            else
            {
                for (int i = 0; i < items.Count; i++)
                {
                    if (i > 0) list.Children.Add(Divider());
                    list.Children.Add(HistoryRow(items[i], i == 0));
                }
            }

            // ---- footer
            Grid footer = new Grid();
            footer.Margin = new Thickness(0, 18, 0, 0);
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(footer);

            TextBlock where = Ui.Mono("Saved in %APPDATA%\\Optimizer\\update-history.ini", 10, Palette.Dim, FontWeights.Normal);
            where.VerticalAlignment = VerticalAlignment.Center;
            where.TextTrimming = TextTrimming.CharacterEllipsis;
            where.Margin = new Thickness(0, 0, 10, 0);
            footer.Children.Add(where);

            GlassButton done = new GlassButton("Close", false, Palette.Mint, 38);
            done.Width = 100;
            done.CornerRadius = new CornerRadius(6);
            done.Clicked += delegate { Close(); };
            footer.Children.Add(done);
            Grid.SetColumn(done, 1);
        }

        static Border Divider()
        {
            Border d = new Border();
            d.Height = 1;
            d.Background = Palette.A(Colors.White, 0.07);
            d.Margin = new Thickness(0, 9, 0, 9);
            return d;
        }

        static Grid HistoryRow(UpdateHistoryEntry e, bool latest)
        {
            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel left = new StackPanel();
            left.Margin = new Thickness(0, 0, 12, 0);
            row.Children.Add(left);

            TextBlock ver = Ui.Mono("v" + e.Version, 13, latest ? Palette.Mint : Palette.Ink, FontWeights.Bold);
            left.Children.Add(ver);

            string detail = "Installed " + e.When;
            if (!string.IsNullOrEmpty(e.From)) detail += "  \u00B7  replaced v" + e.From;
            TextBlock when = Ui.Mono(detail, 10.5, Palette.Muted, FontWeights.Normal);
            when.Margin = new Thickness(0, 4, 0, 0);
            left.Children.Add(when);

            if (latest)
            {
                Border badge = new Border();
                badge.CornerRadius = new CornerRadius(6);
                badge.Background = Palette.A(Palette.Mint, 0.10);
                badge.BorderThickness = new Thickness(1);
                badge.BorderBrush = Palette.A(Palette.Mint, 0.30);
                badge.Padding = new Thickness(9, 3, 9, 4);
                badge.VerticalAlignment = VerticalAlignment.Top;
                badge.Child = Ui.Txt("Latest install", 10.5, Palette.Green, FontWeights.SemiBold, Palette.Sans);
                row.Children.Add(badge);
                Grid.SetColumn(badge, 1);
            }

            return row;
        }
    }
}
