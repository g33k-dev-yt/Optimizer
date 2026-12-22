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
    /// <summary>Modal glass dialog listing the crash guard reports, each openable as PDF or folder.</summary>
    public sealed class ReportsDialog : Window
    {
        readonly List<CrashIncidentInfo> items;

        public ReportsDialog()
        {
            items = CrashReportStore.List();
            Title = "Crash reports";
            Width = 600;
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
            header.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed) { try { DragMove(); } catch { } }
            };
            sp.Children.Add(header);

            StackPanel titles = new StackPanel();
            header.Children.Add(titles);
            titles.Children.Add(Ui.Txt("Crash reports", 21, Palette.Ink, FontWeights.SemiBold, Palette.Sans));
            TextBlock sub = Ui.Wrap(Ui.Txt("Written automatically when the Crash Guard steps in. Open the PDF and hand it to a repair shop.", 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans));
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

            // ---- what the guard does
            Border note = new Border();
            note.CornerRadius = new CornerRadius(14);
            note.Background = Palette.A(Palette.Amber, 0.08);
            note.BorderThickness = new Thickness(1);
            note.BorderBrush = Palette.A(Palette.Amber, 0.26);
            note.Padding = new Thickness(14, 10, 14, 10);
            note.Margin = new Thickness(0, 16, 0, 0);
            sp.Children.Add(note);
            TextBlock noteText = Ui.Wrap(Ui.Txt("When stress readings add up to a likely crash (pegged CPU, almost no free memory, extreme temperature), the guard caps the CPU, lowers process priorities, backs the boost off and records everything it saw. It releases by itself once the PC has been calm for a few seconds.", 11, Palette.Muted, FontWeights.Normal, Palette.Sans));
            note.Child = noteText;

            // ---- list
            TextBlock eyebrow = Ui.Mono(items.Count == 0 ? "NO REPORTS YET" : items.Count + (items.Count == 1 ? " REPORT" : " REPORTS"), 10, Palette.Dim, FontWeights.Bold);
            eyebrow.Margin = new Thickness(0, 18, 0, 8);
            sp.Children.Add(eyebrow);

            ScrollViewer scroll = new ScrollViewer();
            scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroll.MaxHeight = 300;
            sp.Children.Add(scroll);

            StackPanel list = new StackPanel();
            scroll.Content = list;

            if (items.Count == 0)
            {
                TextBlock empty = Ui.Wrap(Ui.Txt("The Crash Guard has not had to step in on this PC. If it ever does, the report shows up here with a PDF you can print or email.", 12.5, Palette.Muted, FontWeights.Normal, Palette.Sans));
                empty.Margin = new Thickness(2, 2, 2, 6);
                list.Children.Add(empty);
            }
            else
            {
                for (int i = 0; i < items.Count; i++)
                {
                    if (i > 0) list.Children.Add(Divider());
                    list.Children.Add(ReportRow(items[i]));
                }
            }

            // ---- footer
            Grid footer = new Grid();
            footer.Margin = new Thickness(0, 18, 0, 0);
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(footer);

            TextBlock where = Ui.Mono("Saved in %APPDATA%\\Optimizer\\crashguard", 10, Palette.Dim, FontWeights.Normal);
            where.VerticalAlignment = VerticalAlignment.Center;
            where.TextTrimming = TextTrimming.CharacterEllipsis;
            where.Margin = new Thickness(0, 0, 10, 0);
            footer.Children.Add(where);

            GlassButton done = new GlassButton("Close", false, Palette.Mint, 38);
            done.Width = 100;
            done.CornerRadius = new CornerRadius(12);
            done.Clicked += delegate { Close(); };
            footer.Children.Add(done);
            Grid.SetColumn(done, 1);
        }

        static Border Divider()
        {
            Border d = new Border();
            d.Height = 1;
            d.Background = Palette.A(Colors.White, 0.07);
            d.Margin = new Thickness(0, 8, 0, 8);
            return d;
        }

        Grid ReportRow(CrashIncidentInfo info)
        {
            Grid row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel left = new StackPanel();
            left.Margin = new Thickness(0, 0, 12, 0);
            row.Children.Add(left);

            TextBlock when = Ui.Mono(info.When, 11, Palette.Amber, FontWeights.SemiBold);
            left.Children.Add(when);
            TextBlock sum = Ui.Wrap(Ui.Txt(info.Summary, 12, Palette.Ink, FontWeights.Normal, Palette.Sans));
            sum.Margin = new Thickness(0, 4, 0, 0);
            left.Children.Add(sum);

            StackPanel buttons = new StackPanel();
            buttons.Orientation = Orientation.Horizontal;
            buttons.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(buttons);
            Grid.SetColumn(buttons, 1);

            string pdf = info.PdfPath;
            string dir = info.Dir;
            GlassButton open = new GlassButton("Open PDF", true, Palette.Mint, 32);
            open.CornerRadius = new CornerRadius(10);
            open.Padding = new Thickness(14, 0, 14, 0);
            ToolTipService.SetToolTip(open, "Open the report in your PDF viewer");
            open.Clicked += delegate { OpenPath(pdf); };
            buttons.Children.Add(open);

            GlassButton folder = new GlassButton("Folder", false, Palette.Mint, 32);
            folder.CornerRadius = new CornerRadius(10);
            folder.Padding = new Thickness(12, 0, 12, 0);
            folder.Margin = new Thickness(8, 0, 0, 0);
            ToolTipService.SetToolTip(folder, "Open the folder with the PDF and the full log");
            folder.Clicked += delegate { OpenPath(dir); };
            buttons.Children.Add(folder);

            return row;
        }

        static void OpenPath(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !(System.IO.File.Exists(path) || System.IO.Directory.Exists(path))) return;
                Process.Start(path);
            }
            catch { }
        }
    }
}
