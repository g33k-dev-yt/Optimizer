using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Optimizer
{
    /// <summary>Dashboard page: performance mode hero, live monitoring tiles, system tweak switches, thermal guard and memory optimizer.</summary>
    public sealed partial class MainWindow
    {
        // ---- hero / tweak controls
        ModeSegment modeSeg;
        ToggleSwitch masterSwitch, thermalSwitch, gameSwitch, fgSwitch, crashSwitch, ramSwitch, tweakPowerSwitch, tweakTimerSwitch;
        TextBlock masterTitle, masterStatus, lastAppliedText, noticeText, activePresetText, modeHint;
        TextBlock tempValue, tempStatus, tempLimitText, tempLimitValue, tempNoteText;
        TextBlock valPower, valTimer;
        TextBlock fgName, fgPriority, fgChipText;
        Border fgChip;

        // ---- monitoring tiles
        TextBlock cpuValue, memValue, tempMetricValue, gpuUtilValue, gpuTempValue;
        TextBlock cpuSubBlock, tempSubBlock, memSubBlock, gpuUtilSub, gpuTempSub;
        Sparkline cpuSpark, tempSpark, memSpark, gpuUtilSpark, gpuTempSpark;
        readonly double[] sparkCpu = new double[TelemetryHistory.WindowSeconds];
        readonly double[] sparkTemp = new double[TelemetryHistory.WindowSeconds];
        readonly double[] sparkMem = new double[TelemetryHistory.WindowSeconds];
        readonly double[] gpuBuf = new double[TelemetryHistory.WindowSeconds];
        double cpuPct, memPct;

        // ---- memory optimizer
        TextBlock ramSub, ramFreedText, ramAutoLabel, ramBigValue, ramAvailableText;
        Border ramTrack, ramFill;
        GlassButton ramBtn;
        bool ramBusy;
        long ramFreedLast;
        int ramTrimmedTotal;
        DateTime ramFreedAt = DateTime.MinValue, ramLastAuto = DateTime.MinValue, lastTickAt = DateTime.MinValue;

        // ============================================================ layout

        UIElement BuildDashboard()
        {
            ScrollViewer sc = new ScrollViewer();
            sc.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sc.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            sc.Padding = new Thickness(0, 0, 6, 0);

            StackPanel page = new StackPanel();
            page.Margin = new Thickness(0, 0, 2, 6);
            sc.Content = page;

            page.Children.Add(BuildHeroCard());

            page.Children.Add(SectionHead("System monitoring", "Live readings only \u2014 charts cover the last 60 seconds."));
            page.Children.Add(BuildMonitorStrip());

            page.Children.Add(SectionHead("System tweaks", "Each tweak can be switched off on its own."));
            page.Children.Add(BuildTweaksCard());

            page.Children.Add(SectionHead("Protection", "Thermal Guard watches the temperature; Memory Optimizer frees RAM when it is needed."));
            page.Children.Add(BuildProtectionRow());

            page.Children.Add(SectionHead("Active app", ""));
            page.Children.Add(BuildActiveAppCard());

            return sc;
        }

        static StackPanel SectionHead(string title, string sub)
        {
            StackPanel head = new StackPanel();
            head.Margin = new Thickness(2, 20, 0, 9);
            head.Children.Add(Ui.Eyebrow(title));
            if (!string.IsNullOrEmpty(sub))
            {
                TextBlock d = Ui.Txt(sub, 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans);
                d.Margin = new Thickness(0, 3, 0, 0);
                d.TextTrimming = TextTrimming.CharacterEllipsis;
                head.Children.Add(d);
            }
            return head;
        }

        static Border Hairline(double leftRight)
        {
            Border d = new Border();
            d.Height = 1;
            d.Background = Palette.B(Palette.Line);
            d.Margin = new Thickness(leftRight, 0, leftRight, 0);
            return d;
        }

        // ============================================================ hero: performance mode

        GlassCard BuildHeroCard()
        {
            GlassCard card = new GlassCard(18);
            StackPanel sp = new StackPanel();
            card.Child = sp;

            // top row: mode name + master switch
            Grid top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(top);

            StackPanel tl = new StackPanel();
            tl.VerticalAlignment = VerticalAlignment.Center;
            top.Children.Add(tl);
            tl.Children.Add(Ui.Eyebrow("Performance mode"));
            masterTitle = Ui.Txt("Safe boost", 22, Palette.Ink, FontWeights.SemiBold, Palette.Display);
            masterTitle.Margin = new Thickness(0, 4, 0, 0);
            tl.Children.Add(masterTitle);
            masterStatus = Ui.Txt("", 12.5, Palette.Muted, FontWeights.Normal, Palette.Sans);
            masterStatus.Margin = new Thickness(0, 3, 0, 0);
            tl.Children.Add(masterStatus);

            masterSwitch = new ToggleSwitch(46, 26, Palette.Accent, Palette.AccentDeep);
            masterSwitch.HorizontalAlignment = HorizontalAlignment.Right;
            masterSwitch.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(masterSwitch, "Master switch. Turning it off restores every Windows setting Optimizer changed.");
            masterSwitch.Toggled += delegate(bool on)
            {
                RunEngine(on ? "Boosting\u2026" : "Restoring Windows settings\u2026", delegate { engine.SetEnabled(on); });
            };
            top.Children.Add(masterSwitch);
            Grid.SetColumn(masterSwitch, 1);

            Border rule = Hairline(0);
            rule.Margin = new Thickness(0, 14, 0, 13);
            sp.Children.Add(rule);

            // mode segment + hint
            Grid mid = new Grid();
            mid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            mid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(mid);

            modeSeg = new ModeSegment(188, 36);
            modeSeg.VerticalAlignment = VerticalAlignment.Center;
            modeSeg.Changed += delegate(bool turbo)
            {
                RunEngine(turbo ? "Switching to Turbo profile\u2026" : "Switching to Safe profile\u2026",
                    delegate { engine.SetMode(turbo ? "turbo" : "safe"); });
            };
            mid.Children.Add(modeSeg);

            modeHint = Ui.Wrap(Ui.Txt("", 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans));
            modeHint.VerticalAlignment = VerticalAlignment.Center;
            modeHint.Margin = new Thickness(14, 0, 12, 0);
            mid.Children.Add(modeHint);
            Grid.SetColumn(modeHint, 1);

            activePresetText = Ui.Txt("", 12, Palette.Accent, FontWeights.SemiBold, Palette.Sans);
            activePresetText.VerticalAlignment = VerticalAlignment.Center;
            activePresetText.HorizontalAlignment = HorizontalAlignment.Right;
            activePresetText.TextTrimming = TextTrimming.CharacterEllipsis;
            activePresetText.MaxWidth = 190;
            mid.Children.Add(activePresetText);
            Grid.SetColumn(activePresetText, 2);

            // status line: last applied + transient notice
            Grid status = new Grid();
            status.Margin = new Thickness(0, 11, 0, 0);
            status.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            status.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            sp.Children.Add(status);

            lastAppliedText = Ui.Mono("", 11, Palette.Dim, FontWeights.Normal);
            lastAppliedText.VerticalAlignment = VerticalAlignment.Center;
            status.Children.Add(lastAppliedText);

            noticeText = Ui.Wrap(Ui.Txt("", 12, Palette.Amber, FontWeights.Normal, Palette.Sans));
            noticeText.HorizontalAlignment = HorizontalAlignment.Right;
            noticeText.VerticalAlignment = VerticalAlignment.Center;
            noticeText.TextAlignment = TextAlignment.Right;
            noticeText.Margin = new Thickness(12, 0, 0, 0);
            status.Children.Add(noticeText);
            Grid.SetColumn(noticeText, 1);

            return card;
        }

        // ============================================================ system monitoring tiles

        GlassCard MakeTile(string label, Thickness margin, out TextBlock value, out Sparkline spark, out TextBlock sub, double minSpan, bool fixedCeiling)
        {
            GlassCard tile = new GlassCard(12);
            tile.Margin = margin;
            tile.MinHeight = 126;
            StackPanel col = new StackPanel();
            tile.Child = col;

            TextBlock l = Ui.Txt(label, 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans);
            l.TextTrimming = TextTrimming.CharacterEllipsis;
            col.Children.Add(l);

            value = Ui.Mono("\u2014", 21, Palette.Ink, FontWeights.SemiBold);
            value.Margin = new Thickness(0, 3, 0, 0);
            col.Children.Add(value);

            spark = new Sparkline(36);
            spark.Margin = new Thickness(0, 7, 0, 0);
            spark.SetMinSpan(minSpan);
            spark.SetFloor(0);
            if (fixedCeiling) spark.SetCeiling(100);
            col.Children.Add(spark);

            sub = Ui.Txt(" ", 10.5, Palette.Dim, FontWeights.Normal, Palette.Sans);
            sub.Margin = new Thickness(0, 6, 0, 0);
            sub.TextTrimming = TextTrimming.CharacterEllipsis;
            col.Children.Add(sub);
            return tile;
        }

        UniformGrid BuildMonitorStrip()
        {
            UniformGrid strip = new UniformGrid();
            strip.Columns = 5;
            strip.Rows = 1;

            strip.Children.Add(MakeTile("CPU Usage", new Thickness(0, 0, 10, 0), out cpuValue, out cpuSpark, out cpuSubBlock, 25, false));
            strip.Children.Add(MakeTile("CPU Temp", new Thickness(0, 0, 10, 0), out tempMetricValue, out tempSpark, out tempSubBlock, 20, false));
            strip.Children.Add(MakeTile("GPU Usage", new Thickness(0, 0, 10, 0), out gpuUtilValue, out gpuUtilSpark, out gpuUtilSub, 25, false));
            strip.Children.Add(MakeTile("GPU Temp", new Thickness(0, 0, 10, 0), out gpuTempValue, out gpuTempSpark, out gpuTempSub, 20, false));
            strip.Children.Add(MakeTile("RAM", new Thickness(0), out memValue, out memSpark, out memSubBlock, 40, true));

            cpuSpark.SetColors(Palette.Accent, AColor(Palette.Accent, 0.13));
            memSpark.SetColors(Palette.Accent, AColor(Palette.Accent, 0.10));
            gpuUtilSpark.SetColors(Palette.Accent, AColor(Palette.Accent, 0.12));
            tempSpark.SetColors(Palette.Muted, null);
            gpuTempSpark.SetColors(Palette.Muted, null);
            return strip;
        }

        static Color AColor(Color c, double alpha)
        {
            byte a = (byte)Math.Round(255 * Math.Max(0, Math.Min(1, alpha)));
            return Color.FromArgb(a, c.R, c.G, c.B);
        }

        /// <summary>Repaints the live monitoring tiles and charts (called at the user's refresh interval).</summary>
        void RefreshMonitorUi(BoostState st)
        {
            if (cpuValue == null || st == null) return;
            double cpu = telemetry.CpuPercent;
            double mem = telemetry.MemPercent;
            cpuPct = cpu;
            memPct = mem;

            cpuValue.Text = Math.Round(cpu).ToString("0", CultureInfo.InvariantCulture) + "%";
            memValue.Text = Math.Round(mem).ToString("0", CultureInfo.InvariantCulture) + "%";

            bool hasTemp = !double.IsNaN(st.TempC);
            tempMetricValue.Text = hasTemp ? Math.Round(st.TempC).ToString("0", CultureInfo.InvariantCulture) + "\u00B0C" : "\u2014";
            if (!hasTemp) tempMetricValue.Foreground = Palette.B(Palette.Dim);
            else if (st.ThermalThrottled || st.TempC > st.ThermalLimit) tempMetricValue.Foreground = Palette.B(Palette.Danger);
            else if (st.ThermalGuard && st.TempC >= st.ThermalLimit - 8) tempMetricValue.Foreground = Palette.B(Palette.Amber);
            else tempMetricValue.Foreground = Palette.B(Palette.Ink);

            // GPU usage (Windows GPU Engine counters / nvidia-smi; never invented)
            bool hasGpuU = !double.IsNaN(gpuUtil);
            gpuUtilValue.Text = hasGpuU ? Math.Round(gpuUtil).ToString("0", CultureInfo.InvariantCulture) + "%" : "\u2014";
            gpuUtilValue.Foreground = Palette.B(hasGpuU ? Palette.Ink : Palette.Dim);
            gpuUtilSub.Text = hasGpuU ? (gpuUtilSource.Length > 0 ? gpuUtilSource : "Live") : "Unavailable";

            // GPU temperature (hardware monitor / nvidia-smi; may not exist on every machine)
            bool hasGpuT = !double.IsNaN(gpuTemp);
            gpuTempValue.Text = hasGpuT ? Math.Round(gpuTemp).ToString("0", CultureInfo.InvariantCulture) + "\u00B0C" : "\u2014";
            if (!hasGpuT) gpuTempValue.Foreground = Palette.B(Palette.Dim);
            else if (gpuTemp >= 90) gpuTempValue.Foreground = Palette.B(Palette.Danger);
            else if (gpuTemp >= 80) gpuTempValue.Foreground = Palette.B(Palette.Amber);
            else gpuTempValue.Foreground = Palette.B(Palette.Green);
            gpuTempSub.Text = hasGpuT ? (gpuTempSource.Length > 0 ? gpuTempSource : "Live") : "Unavailable";

            // sub lines
            memSubBlock.Text = string.Format(CultureInfo.InvariantCulture, "{0:0.0} / {1:0.0} GB used", telemetry.MemUsed / 1073741824.0, telemetry.MemTotal / 1073741824.0);
            cpuSubBlock.Text = st.Enabled ? (st.Turbo ? "Turbo priority" : "Safe priority") : "Not boosting";
            if (!hasTemp) tempSubBlock.Text = st.Admin ? "No sensor" : "Needs admin";
            else tempSubBlock.Text = st.TempC >= st.ThermalLimit ? "Over limit" : "Normal";

            // sparklines (last 60 s)
            history.Snapshot(sparkCpu, sparkTemp);
            int n = Math.Max(1, history.Count);
            cpuSpark.SetColors(Palette.Accent, AColor(Palette.Accent, 0.13));
            cpuSpark.SetData(sparkCpu, n);

            Color tcol = !hasTemp ? Palette.Muted
                : (st.ThermalThrottled || st.TempC > st.ThermalLimit ? Palette.Danger
                : (st.ThermalGuard && st.TempC >= st.ThermalLimit - 8 ? Palette.Amber : Palette.Green));
            tempSpark.SetColors(tcol, null);
            tempSpark.SetReference(st.ThermalGuard ? st.ThermalLimit : double.NaN);
            tempSpark.SetData(sparkTemp, n);

            memSpark.SetColors(Palette.Accent, AColor(Palette.Accent, 0.10));
            memSpark.SetData(sparkMem, n);

            gpuUtilSpark.SetColors(Palette.Accent, AColor(Palette.Accent, 0.12));
            gpuUtilSpark.SetData(gpuBuf, gpuUtilRing.Snapshot(gpuBuf));

            Color gcol = !hasGpuT ? Palette.Muted : (gpuTemp >= 90 ? Palette.Danger : (gpuTemp >= 80 ? Palette.Amber : Palette.Green));
            gpuTempSpark.SetColors(gcol, null);
            gpuTempSpark.SetData(gpuBuf, gpuTempRing.Snapshot(gpuBuf));

            // memory optimizer card numbers
            double availGb = Math.Max(0, telemetry.MemTotal - telemetry.MemUsed) / 1073741824.0;
            if (ramBigValue != null) ramBigValue.Text = Math.Round(mem).ToString("0", CultureInfo.InvariantCulture) + "%";
            if (ramAvailableText != null) ramAvailableText.Text = string.Format(CultureInfo.InvariantCulture, "{0:0.0} GB available", availGb);
        }

        // ============================================================ system tweaks

        GlassCard BuildTweaksCard()
        {
            GlassCard card = new GlassCard(0);
            StackPanel rows = new StackPanel();
            card.Child = rows;

            tweakPowerSwitch = AddTweakRow(rows, true, "Power Plan", "Switches the Windows power plan with the boost mode", out valPower,
                "Enabling the power plan switch\u2026", "Restoring the power plan\u2026",
                "Off when you want Optimizer to leave the active Windows power plan alone.",
                delegate(bool on) { engine.SetTweakPowerPlan(on); });
            tweakTimerSwitch = AddTweakRow(rows, false, "System Timer", "Requests a 1.0 ms system timer in Turbo mode", out valTimer,
                "Enabling the 1.0 ms timer\u2026", "Restoring the default timer\u2026",
                "Off when another app manages the timer resolution.",
                delegate(bool on) { engine.SetTweakTimer(on); });
            TextBlock gameVal;
            gameSwitch = AddTweakRow(rows, false, "Game Mode", "Turns Windows Game Mode on and background Game DVR capture off", out gameVal,
                "Enabling Game Mode\u2026", "Restoring capture settings\u2026",
                "Applies while boost is active. Turning the switch off puts the capture settings back.",
                delegate(bool on) { engine.SetGameTweaks(on); });
            if (gameVal != null) gameVal.Visibility = Visibility.Collapsed;
            TextBlock fgVal;
            fgSwitch = AddTweakRow(rows, false, "Foreground Priority", "Raises the priority of the app in front so it gets more CPU time", out fgVal,
                "Enabling priority boost\u2026", "Disabling priority boost\u2026",
                "Raised to High in Turbo and Above normal in Safe. Elevated apps are skipped by Windows.",
                delegate(bool on) { engine.SetBoostForeground(on); });
            if (fgVal != null) fgVal.Visibility = Visibility.Collapsed;
            TextBlock crashVal;
            crashSwitch = AddTweakRow(rows, false, "Crash Guard", "Lowers load and saves a repair shop report when a crash looks likely", out crashVal,
                "Arming crash guard\u2026", "Disarming crash guard\u2026",
                "Watches for pegged CPU, almost no free memory and extreme heat. Reports open from Logs.",
                delegate(bool on) { engine.SetCrashGuard(on); });
            if (crashVal != null) crashVal.Visibility = Visibility.Collapsed;

            return card;
        }

        ToggleSwitch AddTweakRow(StackPanel rows, bool first, string title, string desc, out TextBlock valueText, string onLabel, string offLabel, string tip, Action<bool> apply)
        {
            if (!first) rows.Children.Add(Hairline(16));

            Grid row = new Grid();
            row.Margin = new Thickness(16, 11, 16, 11);
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel text = new StackPanel();
            text.VerticalAlignment = VerticalAlignment.Center;
            text.Children.Add(Ui.Txt(title, 13, Palette.Ink, FontWeights.SemiBold, Palette.Sans));
            TextBlock d = Ui.Txt(desc, 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans);
            d.Margin = new Thickness(0, 2, 0, 0);
            d.TextTrimming = TextTrimming.CharacterEllipsis;
            text.Children.Add(d);
            row.Children.Add(text);

            valueText = Ui.Txt("", 12, Palette.Muted, FontWeights.Normal, Palette.Sans);
            valueText.VerticalAlignment = VerticalAlignment.Center;
            valueText.HorizontalAlignment = HorizontalAlignment.Right;
            valueText.Margin = new Thickness(12, 0, 12, 0);
            valueText.TextTrimming = TextTrimming.CharacterEllipsis;
            valueText.MaxWidth = 190;
            row.Children.Add(valueText);
            Grid.SetColumn(valueText, 1);

            ToggleSwitch sw = new ToggleSwitch(40, 22, Palette.Accent, Palette.AccentDeep);
            sw.HorizontalAlignment = HorizontalAlignment.Right;
            sw.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(sw, tip);
            sw.Toggled += delegate(bool on) { RunEngine(on ? onLabel : offLabel, delegate { apply(on); }); };
            row.Children.Add(sw);
            Grid.SetColumn(sw, 2);

            rows.Children.Add(row);
            return sw;
        }

        // ============================================================ protection: thermal guard + memory optimizer

        UIElement BuildProtectionRow()
        {
            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            GlassCard thermal = BuildThermalCard();
            thermal.Margin = new Thickness(0, 0, 6, 0);
            g.Children.Add(thermal);

            GlassCard mem = BuildMemoryCard();
            mem.Margin = new Thickness(6, 0, 0, 0);
            g.Children.Add(mem);
            Grid.SetColumn(mem, 1);
            return g;
        }

        GlassCard BuildThermalCard()
        {
            GlassCard card = new GlassCard(16);
            StackPanel sp = new StackPanel();
            card.Child = sp;

            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(head);

            StackPanel hl = new StackPanel();
            hl.VerticalAlignment = VerticalAlignment.Center;
            hl.Children.Add(Ui.Txt("Thermal Guard", 14, Palette.Ink, FontWeights.SemiBold, Palette.Sans));
            TextBlock hs = Ui.Txt("Lowers the CPU limit when it gets hot", 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans);
            hs.Margin = new Thickness(0, 2, 10, 0);
            hs.TextTrimming = TextTrimming.CharacterEllipsis;
            hl.Children.Add(hs);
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
            readout.Margin = new Thickness(0, 12, 0, 0);
            readout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            readout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(readout);

            tempValue = Ui.Mono("\u2014\u00B0C", 28, Palette.Ink, FontWeights.SemiBold);
            tempValue.VerticalAlignment = VerticalAlignment.Center;
            tempValue.HorizontalAlignment = HorizontalAlignment.Left;
            readout.Children.Add(tempValue);

            tempStatus = Ui.Txt("Armed", 12, Palette.Green, FontWeights.SemiBold, Palette.Sans);
            tempStatus.VerticalAlignment = VerticalAlignment.Center;
            tempStatus.HorizontalAlignment = HorizontalAlignment.Right;
            readout.Children.Add(tempStatus);
            Grid.SetColumn(tempStatus, 1);

            // threshold stepper
            Grid lim = new Grid();
            lim.Margin = new Thickness(0, 10, 0, 0);
            lim.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            lim.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(lim);

            TextBlock limLabel = Ui.Txt("Throttle limit", 12, Palette.Muted, FontWeights.Normal, Palette.Sans);
            limLabel.VerticalAlignment = VerticalAlignment.Center;
            lim.Children.Add(limLabel);

            StackPanel stepper = new StackPanel();
            stepper.Orientation = Orientation.Horizontal;
            stepper.VerticalAlignment = VerticalAlignment.Center;
            stepper.HorizontalAlignment = HorizontalAlignment.Right;
            lim.Children.Add(stepper);
            Grid.SetColumn(stepper, 1);

            GlassButton minus = new GlassButton("\u2212", false, Palette.Accent, 26);
            minus.Width = 26; minus.Padding = new Thickness(0);
            minus.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(minus, "Throttle at a lower temperature (70\u201395\u00B0C)");
            minus.Clicked += delegate { ChangeThermalLimit(-1); };
            stepper.Children.Add(minus);

            tempLimitValue = Ui.Mono("88\u00B0C", 12, Palette.Ink, FontWeights.SemiBold);
            tempLimitValue.VerticalAlignment = VerticalAlignment.Center;
            tempLimitValue.TextAlignment = TextAlignment.Center;
            tempLimitValue.Width = 52;
            stepper.Children.Add(tempLimitValue);

            GlassButton plus = new GlassButton("+", false, Palette.Accent, 26);
            plus.Width = 26; plus.Padding = new Thickness(0);
            plus.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(plus, "Throttle at a higher temperature (70\u201395\u00B0C)");
            plus.Clicked += delegate { ChangeThermalLimit(1); };
            stepper.Children.Add(plus);

            tempLimitText = Ui.Wrap(Ui.Txt("", 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans));
            tempLimitText.Margin = new Thickness(0, 9, 0, 0);
            sp.Children.Add(tempLimitText);

            tempNoteText = Ui.Wrap(Ui.Txt("", 12, Palette.Amber, FontWeights.Normal, Palette.Sans));
            tempNoteText.Margin = new Thickness(0, 5, 0, 0);
            sp.Children.Add(tempNoteText);

            return card;
        }

        void ChangeThermalLimit(int delta)
        {
            int cur = engine.GetState().ThermalLimit;
            int lim = PresetStore.ClampLimit(cur + delta);
            if (lim == cur) return;
            RunEngine("Setting the thermal limit to " + lim + "\u00B0C\u2026", delegate { engine.SetThermalLimit(lim); });
        }

        GlassCard BuildMemoryCard()
        {
            GlassCard card = new GlassCard(16);
            StackPanel sp = new StackPanel();
            card.Child = sp;

            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(head);

            StackPanel hl = new StackPanel();
            hl.VerticalAlignment = VerticalAlignment.Center;
            hl.Children.Add(Ui.Txt("Memory Optimizer", 14, Palette.Ink, FontWeights.SemiBold, Palette.Sans));
            TextBlock hs = Ui.Txt("Frees memory held by background apps", 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans);
            hs.Margin = new Thickness(0, 2, 10, 0);
            hs.TextTrimming = TextTrimming.CharacterEllipsis;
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
            ToolTipService.SetToolTip(ramSwitch, "Auto mode: frees memory by itself whenever RAM use reaches the threshold below");
            ramSwitch.Toggled += delegate(bool on)
            {
                settings.RamSaverAuto = on;
                settings.Save();
                Diag.Log("ui.RamSaverAuto " + on);
                RefreshUi();
            };
            autoRow.Children.Add(ramSwitch);

            // current RAM use + available memory
            Grid readout = new Grid();
            readout.Margin = new Thickness(0, 12, 0, 0);
            readout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            readout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(readout);

            ramBigValue = Ui.Mono("\u2014", 28, Palette.Ink, FontWeights.SemiBold);
            ramBigValue.VerticalAlignment = VerticalAlignment.Center;
            readout.Children.Add(ramBigValue);

            ramAvailableText = Ui.Txt("", 12, Palette.Muted, FontWeights.Normal, Palette.Sans);
            ramAvailableText.VerticalAlignment = VerticalAlignment.Center;
            ramAvailableText.HorizontalAlignment = HorizontalAlignment.Right;
            readout.Children.Add(ramAvailableText);
            Grid.SetColumn(ramAvailableText, 1);

            ramTrack = new Border();
            ramTrack.Height = 6;
            ramTrack.CornerRadius = new CornerRadius(3);
            ramTrack.Background = Palette.B(Palette.Track);
            ramTrack.Margin = new Thickness(0, 10, 0, 0);
            ramFill = new Border();
            ramFill.CornerRadius = new CornerRadius(3);
            ramFill.HorizontalAlignment = HorizontalAlignment.Left;
            ramFill.Width = 0;
            ramFill.Background = Palette.B(Palette.Accent);
            ramTrack.Child = ramFill;
            sp.Children.Add(ramTrack);

            ramSub = Ui.Txt("", 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans);
            ramSub.Margin = new Thickness(0, 7, 0, 0);
            sp.Children.Add(ramSub);

            Grid actions = new Grid();
            actions.Margin = new Thickness(0, 12, 0, 0);
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(actions);

            ramBtn = new GlassButton("Clean Memory", true, Palette.Accent, 32);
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

            GlassButton minus = new GlassButton("\u2212", false, Palette.Accent, 26);
            minus.Width = 26; minus.Padding = new Thickness(0);
            minus.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(minus, "Auto-clean at a lower memory use level");
            minus.Clicked += delegate { ChangeRamThreshold(-5); };
            stepper.Children.Add(minus);
            ramAutoLabel = Ui.Txt("Auto at 75%", 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans);
            ramAutoLabel.VerticalAlignment = VerticalAlignment.Center;
            ramAutoLabel.TextAlignment = TextAlignment.Center;
            ramAutoLabel.Width = 80;
            stepper.Children.Add(ramAutoLabel);
            GlassButton plus = new GlassButton("+", false, Palette.Accent, 26);
            plus.Width = 26; plus.Padding = new Thickness(0);
            plus.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(plus, "Auto-clean at a higher memory use level");
            plus.Clicked += delegate { ChangeRamThreshold(5); };
            stepper.Children.Add(plus);

            ramFreedText = Ui.Txt("No cleanup yet", 11, Palette.Dim, FontWeights.Normal, Palette.Sans);
            ramFreedText.Margin = new Thickness(0, 9, 0, 0);
            ramFreedText.TextTrimming = TextTrimming.CharacterEllipsis;
            sp.Children.Add(ramFreedText);

            return card;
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
            ramBtn.SetText("Cleaning\u2026");
            int fgPid = 0;
            try { fgPid = Telemetry.GetForeground().Pid; } catch { }
            Diag.Log("ram.free automatic=" + automatic + " fg=" + fgPid);
            Task.Run(delegate
            {
                int trimmed = 0;
                bool purged = false;
                long freed = 0;
                string err = null;
                try { freed = RamSaver.Free(fgPid, out trimmed, out purged); }
                catch (Exception ex) { err = ex.Message; CrashLog.Write("ram saver", ex); }
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    ramBusy = false;
                    ramBtn.SetText("Clean Memory");
                    if (err != null)
                    {
                        ActivityLog.Record("Clean memory", ActivityLog.StatusFailed, err);
                        engine.SetNotice("Memory cleanup failed \u2014 " + err);
                    }
                    else
                    {
                        ramFreedLast = freed;
                        ramTrimmedTotal += trimmed;
                        ramFreedAt = DateTime.Now;
                        ramLastAuto = DateTime.Now;
                        ActivityLog.Record(automatic ? "Auto clean memory" : "Clean memory", ActivityLog.StatusOk,
                            "Freed " + RamSaver.FormatBytes(freed) + " \u00B7 " + trimmed + (trimmed == 1 ? " process trimmed" : " processes trimmed") + (purged ? " \u00B7 cached data dropped" : ""));
                        if (automatic)
                            engine.SetNotice("Memory Optimizer \u00B7 freed " + RamSaver.FormatBytes(freed) + " automatically");
                    }
                    Diag.Log("ram.free done freed=" + freed + " trimmed=" + trimmed + " purged=" + purged);
                    RefreshUi();
                }));
            });
        }

        // ============================================================ active app

        GlassCard BuildActiveAppCard()
        {
            GlassCard card = new GlassCard(16);
            StackPanel sp = new StackPanel();
            card.Child = sp;

            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            sp.Children.Add(head);
            TextBlock hl = Ui.Txt("Active app", 14, Palette.Ink, FontWeights.SemiBold, Palette.Sans);
            hl.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(hl);

            fgChip = new Border();
            fgChip.CornerRadius = new CornerRadius(4);
            fgChip.Height = 21;
            fgChip.Padding = new Thickness(8, 0, 8, 0);
            fgChip.BorderThickness = new Thickness(1);
            fgChip.VerticalAlignment = VerticalAlignment.Center;
            fgChipText = Ui.Txt("", 10.5, Palette.Muted, FontWeights.SemiBold, Palette.Sans);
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

            return card;
        }

        void UpdateForegroundLabels(BoostState st)
        {
            if (fgName == null) return;
            Telemetry.ForegroundInfo fg = Telemetry.GetForeground();
            string name = string.IsNullOrEmpty(fg.Name) ? "\u2014" : fg.Name;
            fgName.Text = name;

            bool boosted = st.Enabled && st.BoostForeground && !string.IsNullOrEmpty(st.BoostProcess) && fg.Name == st.BoostProcess && !string.IsNullOrEmpty(st.BoostPriority);
            bool profiled = !string.IsNullOrEmpty(st.ActiveProfilePreset) && AppProfileStore.SameProcess(st.ActiveProfileApp, fg.Name);
            if (profiled)
            {
                bool off = AppProfileStore.IsOff(st.ActiveProfilePreset);
                Color pc = off ? Palette.Amber : Palette.Accent;
                fgChipText.Text = off ? "Profile \u00B7 Off" : "Profile \u00B7 " + st.ActiveProfilePreset;
                fgChipText.Foreground = Palette.B(pc);
                fgChip.Background = Palette.A(pc, 0.12);
                fgChip.BorderBrush = Palette.A(pc, 0.40);
                fgPriority.Text = "pid " + fg.Pid + (string.IsNullOrEmpty(fg.PriorityName) ? "" : " \u00B7 priority " + fg.PriorityName)
                    + (off ? " \u00B7 optimization paused while this app is in front" : " \u00B7 " + st.ActiveProfilePreset + " preset applied");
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
                fgChip.Background = Palette.A(Theme.IsLight ? Colors.Black : Colors.White, 0.04);
                fgChip.BorderBrush = Palette.B(Palette.Line);
                fgPriority.Text = string.IsNullOrEmpty(fg.Name) ? "" : ("pid " + fg.Pid + (string.IsNullOrEmpty(fg.PriorityName) ? "" : " \u00B7 priority " + fg.PriorityName));
            }
        }

        // ============================================================ dashboard refresh (every engine tick)

        void RefreshDashboardUi(BoostState st)
        {
            if (masterSwitch == null) return;
            bool turbo = st.Turbo;
            modeSeg.SetTurbo(turbo, !firstRefresh && turbo != lastTurboShown);
            masterSwitch.SetOn(st.Enabled, !firstRefresh);
            thermalSwitch.SetOn(st.ThermalGuard, !firstRefresh);
            gameSwitch.SetOn(st.GameTweaks, !firstRefresh);
            fgSwitch.SetOn(st.BoostForeground, !firstRefresh);
            crashSwitch.SetOn(st.CrashGuardEnabled, !firstRefresh);
            tweakPowerSwitch.SetOn(st.TweakPowerPlan, !firstRefresh);
            tweakTimerSwitch.SetOn(st.TweakTimer, !firstRefresh);
            ramSwitch.SetOn(settings.RamSaverAuto, !firstRefresh);

            string activeName = SyncActivePreset(st);

            // ---- hero
            if (st.Enabled)
            {
                masterTitle.Text = turbo ? "Turbo boost" : "Safe boost";
                masterStatus.Text = turbo ? "On \u00B7 Turbo mode" : "On \u00B7 Safe mode";
            }
            else
            {
                masterTitle.Text = "Boost paused";
                masterStatus.Text = st.ActiveProfilePreset == PresetStore.OffName
                    ? "Paused by an app profile \u00B7 Windows is running on its own settings"
                    : "Off \u00B7 Windows is running on its own settings";
            }
            modeHint.Text = turbo
                ? "Turbo uses the Ultimate Performance plan, a 1.0 ms timer and higher foreground priority."
                : "Safe keeps the standard power plan and raises the foreground app's priority a little.";
            if (st.Enabled && !string.IsNullOrEmpty(st.ActiveProfilePreset))
                activePresetText.Text = "App profile \u00B7 " + st.ActiveProfilePreset;
            else
                activePresetText.Text = st.Enabled && activeName != null ? "Preset \u00B7 " + activeName : "";

            if (busy && !string.IsNullOrEmpty(busyLabel))
            {
                lastAppliedText.Text = busyLabel;
                lastAppliedText.Foreground = Palette.B(Palette.Accent);
            }
            else if (st.LastApplied != DateTime.MinValue)
            {
                lastAppliedText.Text = "Last applied " + st.LastApplied.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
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
            else tempValue.Text = Math.Round(st.TempC).ToString("0", CultureInfo.InvariantCulture) + "\u00B0C";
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
            tempLimitValue.Text = st.ThermalLimit + "\u00B0C";

            string note = st.ThermalGuard && st.Admin ? st.TempNote : "";
            if (note != tempNoteText.Text) tempNoteText.Text = note;

            // ---- tweak value labels
            valPower.Text = !st.TweakPowerPlan ? "Off" : (st.Enabled ? st.ActivePlanLabel : "Paused");
            valTimer.Text = !st.TweakTimer ? "Off" : (st.TimerOn ? "1.0 ms" : "Default");
            valPower.Foreground = Palette.B(st.TweakPowerPlan && st.Enabled ? Palette.Ink : Palette.Dim);
            valTimer.Foreground = Palette.B(st.TweakTimer && st.TimerOn ? Palette.Ink : Palette.Dim);

            // ---- memory optimizer card
            memPct = telemetry.MemPercent;
            ramAutoLabel.Text = "Auto at " + settings.RamSaverThreshold + "%";
            string ramText = string.Format(CultureInfo.InvariantCulture, "{0:0.0} / {1:0.0} GB used",
                telemetry.MemUsed / 1073741824.0, telemetry.MemTotal / 1073741824.0);
            if (ramSub.Text != ramText) ramSub.Text = ramText;
            Color barCol = memPct >= settings.RamSaverThreshold ? Palette.Amber : Palette.Accent;
            ramFill.Background = Palette.B(barCol);
            SetFill(ramTrack, ramFill, memPct / 100.0);
            if (ramFreedAt != DateTime.MinValue)
                ramFreedText.Text = "Last cleanup freed " + RamSaver.FormatBytes(ramFreedLast) + " at " + ramFreedAt.ToString("HH:mm", CultureInfo.InvariantCulture)
                    + (ramTrimmedTotal > 0 ? " \u00B7 " + ramTrimmedTotal + " processes trimmed so far" : "");
            else
                ramFreedText.Text = "No cleanup yet";

            UpdateForegroundLabels(st);
        }
    }
}
