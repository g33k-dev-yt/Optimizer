using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace Optimizer
{
    /// <summary>Presets, App Profiles, Logs and Settings pages of the main window.</summary>
    public sealed partial class MainWindow
    {
        // ---- shared page state
        bool capturingHotkey;
        bool settingsLoading = true;         // guard: programmatic control changes must not save
        GlassButton restoreBtn;              // sidebar "Restore Defaults" (assigned in BuildSidebar)
        string backupStatus = "";
        Color backupStatusColor = Palette.Muted;

        /// <summary>TextBox with a watermark placeholder, wrapped in a themed rounded border.</summary>
        Border MakeInput(string placeholder, out TextBox box, out TextBlock hint, double height, double fontSize)
        {
            Border wrap = new Border();
            wrap.Height = height;
            wrap.CornerRadius = new CornerRadius(6);
            wrap.Background = Palette.B(Palette.Well);
            wrap.BorderBrush = Palette.B(Palette.Line);
            wrap.BorderThickness = new Thickness(1);
            wrap.Padding = new Thickness(10, 0, 10, 0);
            Grid g = new Grid();
            wrap.Child = g;

            TextBox tb = new TextBox();
            tb.BorderThickness = new Thickness(0);
            tb.Background = Brushes.Transparent;
            tb.Foreground = Palette.B(Palette.Ink);
            tb.CaretBrush = Palette.B(Palette.Accent);
            tb.FontFamily = Palette.Sans;
            tb.FontSize = fontSize;
            tb.VerticalContentAlignment = VerticalAlignment.Center;
            tb.Padding = new Thickness(0);
            g.Children.Add(tb);
            box = tb;

            TextBlock ph = Ui.Txt(placeholder, fontSize, Palette.Dim, FontWeights.Normal, Palette.Sans);
            ph.IsHitTestVisible = false;
            ph.VerticalAlignment = VerticalAlignment.Center;
            ph.TextTrimming = TextTrimming.CharacterEllipsis;
            g.Children.Add(ph);
            hint = ph;

            Action sync = delegate
            {
                bool empty = string.IsNullOrEmpty(tb.Text);
                ph.Visibility = empty && !tb.IsKeyboardFocused ? Visibility.Visible : Visibility.Collapsed;
            };
            tb.TextChanged += delegate { sync(); };
            tb.GotKeyboardFocus += delegate { wrap.BorderBrush = Palette.B(Palette.Accent); sync(); };
            tb.LostKeyboardFocus += delegate { wrap.BorderBrush = Palette.B(Palette.Line); sync(); };
            return wrap;
        }

        static void SyncSwitch(ToggleSwitch sw, bool on, bool animate)
        {
            if (sw == null) return;
            if (sw.IsOn != on) sw.SetOn(on, animate);
        }

        // ============================================================ presets page

        sealed class PresetTile
        {
            public Preset Preset;
            public Border Root;
            public Border ActiveChip;
            public GlassButton ApplyBtn;
            public bool Active;
        }

        readonly List<PresetTile> presetTiles = new List<PresetTile>();
        UniformGrid presetBuiltInHost, presetCustomHost;
        TextBlock presetCountText;

        UIElement BuildPresetsPage()
        {
            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // top bar: new preset + hint + count
            Grid bar = new Grid();
            bar.Margin = new Thickness(0, 0, 0, 12);
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(bar);

            GlassButton add = new GlassButton("+ New preset", true, Palette.Accent, 32);
            add.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(add, "Create your own preset");
            add.Clicked += delegate { OpenPresetDialog(null); };
            bar.Children.Add(add);

            TextBlock tip = Ui.Txt("Apply switches to a preset at once. Your own presets can also be edited or deleted.", 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans);
            tip.VerticalAlignment = VerticalAlignment.Center;
            tip.Margin = new Thickness(12, 0, 12, 0);
            tip.TextTrimming = TextTrimming.CharacterEllipsis;
            bar.Children.Add(tip);
            Grid.SetColumn(tip, 1);

            presetCountText = Ui.Mono("", 10.5, Palette.Dim, FontWeights.Normal);
            presetCountText.VerticalAlignment = VerticalAlignment.Center;
            presetCountText.HorizontalAlignment = HorizontalAlignment.Right;
            bar.Children.Add(presetCountText);
            Grid.SetColumn(presetCountText, 2);

            ScrollViewer sc = new ScrollViewer();
            sc.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sc.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            sc.Padding = new Thickness(0, 0, 6, 0);
            g.Children.Add(sc);
            Grid.SetRow(sc, 1);

            StackPanel page = new StackPanel();
            page.Margin = new Thickness(0, 0, 2, 6);
            sc.Content = page;

            // built-in presets
            StackPanel head1 = SectionHead("Built-in presets", "Ready-made setups. Click Apply to switch to one.");
            head1.Margin = new Thickness(2, 0, 0, 9);
            page.Children.Add(head1);
            presetBuiltInHost = new UniformGrid();
            presetBuiltInHost.Columns = 2;
            presetBuiltInHost.Margin = new Thickness(0, 0, 0, 4);
            page.Children.Add(presetBuiltInHost);

            // custom presets
            page.Children.Add(SectionHead("Custom presets", "Your own combinations. They also show up in App Profiles, auto rules and the hotkey."));
            presetCustomHost = new UniformGrid();
            presetCustomHost.Columns = 2;
            page.Children.Add(presetCustomHost);

            RebuildPresetTiles();
            return g;
        }

        void RebuildPresetTiles()
        {
            if (presetBuiltInHost == null) return;
            presetBuiltInHost.Children.Clear();
            presetCustomHost.Children.Clear();
            presetTiles.Clear();

            List<Preset> builtIns = PresetStore.BuiltIns();
            for (int i = 0; i < builtIns.Count; i++) presetBuiltInHost.Children.Add(BuildPresetTile(builtIns[i], i));
            for (int i = 0; i < customPresets.Count; i++) presetCustomHost.Children.Add(BuildPresetTile(customPresets[i], i));
            presetCustomHost.Children.Add(BuildCreatePresetTile(customPresets.Count));
            PaintPresetTiles(engine.GetState());
        }

        UIElement BuildPresetTile(Preset p, int index)
        {
            PresetTile t = new PresetTile();
            t.Preset = p;

            GlassCard card = new GlassCard(16);
            card.Margin = new Thickness(index % 2 == 0 ? 0 : 5, 0, index % 2 == 0 ? 5 : 0, 10);
            card.MinHeight = 158;
            t.Root = card;
            ToolTipService.SetToolTip(card, p.Summary);

            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            card.Child = g;

            // header: name + mode/impact meta + active chip
            Grid head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(head);

            StackPanel hl = new StackPanel();
            head.Children.Add(hl);
            hl.Children.Add(Ui.Txt(p.Name, 16, Palette.Ink, FontWeights.SemiBold, Palette.Display));

            StackPanel meta = new StackPanel();
            meta.Orientation = Orientation.Horizontal;
            meta.Margin = new Thickness(0, 3, 0, 0);
            hl.Children.Add(meta);
            bool turbo = p.Mode == "turbo";
            meta.Children.Add(Ui.Mono(turbo ? "TURBO" : "SAFE", 10, turbo ? Palette.Accent : Palette.Muted, FontWeights.SemiBold));
            meta.Children.Add(Ui.Mono("  \u00B7  IMPACT", 10, Palette.Dim, FontWeights.Normal));
            Color impactCol = p.ImpactLevel == 2 ? Palette.Amber : (p.ImpactLevel == 0 ? Palette.Green : Palette.Muted);
            meta.Children.Add(Ui.Mono(" " + p.Impact.ToUpperInvariant(), 10, impactCol, FontWeights.SemiBold));

            Border chip = new Border();
            chip.CornerRadius = new CornerRadius(4);
            chip.Height = 21;
            chip.Padding = new Thickness(8, 0, 8, 0);
            chip.BorderThickness = new Thickness(1);
            chip.VerticalAlignment = VerticalAlignment.Top;
            chip.Background = Palette.A(Palette.Green, 0.12);
            chip.BorderBrush = Palette.A(Palette.Green, 0.36);
            chip.Visibility = Visibility.Collapsed;
            TextBlock chipText = Ui.Txt("Active", 10.5, Palette.Green, FontWeights.SemiBold, Palette.Sans);
            chipText.VerticalAlignment = VerticalAlignment.Center;
            chip.Child = chipText;
            head.Children.Add(chip);
            Grid.SetColumn(chip, 1);
            t.ActiveChip = chip;

            // description
            TextBlock desc = Ui.Wrap(Ui.Txt(p.Describe(), 12, Palette.Muted, FontWeights.Normal, Palette.Sans));
            desc.Margin = new Thickness(0, 9, 0, 12);
            g.Children.Add(desc);
            Grid.SetRow(desc, 1);

            // footer: Apply + Edit/Delete for custom presets
            Grid foot = new Grid();
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(foot);
            Grid.SetRow(foot, 2);

            GlassButton apply = new GlassButton("Apply", true, Palette.Accent, 30);
            apply.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(apply, "Switch to the " + p.Name + " preset now");
            apply.Clicked += delegate { SelectPreset(p); };
            foot.Children.Add(apply);
            t.ApplyBtn = apply;

            if (!p.BuiltIn)
            {
                GlassButton edit = new GlassButton("Edit", false, Palette.Accent, 30);
                edit.VerticalAlignment = VerticalAlignment.Center;
                edit.Margin = new Thickness(0, 0, 0, 0);
                ToolTipService.SetToolTip(edit, "Change the options of this preset");
                edit.Clicked += delegate { OpenPresetDialog(p); };
                foot.Children.Add(edit);
                Grid.SetColumn(edit, 2);

                GlassButton del = new GlassButton("Delete", false, Palette.Accent, 30);
                del.VerticalAlignment = VerticalAlignment.Center;
                del.Margin = new Thickness(6, 0, 0, 0);
                ToolTipService.SetToolTip(del, "Delete this preset");
                del.Clicked += delegate { DeletePreset(p); };
                foot.Children.Add(del);
                Grid.SetColumn(del, 3);
            }

            card.MouseEnter += delegate
            {
                if (!t.Active) card.BorderBrush = Palette.B(Palette.Mix(Palette.Line, Palette.Ink, 0.24));
            };
            card.MouseLeave += delegate
            {
                if (!t.Active) card.BorderBrush = Palette.B(Palette.Line);
            };

            presetTiles.Add(t);
            return t.Root;
        }

        UIElement BuildCreatePresetTile(int index)
        {
            Border card = new Border();
            card.CornerRadius = new CornerRadius(8);
            card.Padding = new Thickness(16);
            card.MinHeight = 158;
            card.Margin = new Thickness(index % 2 == 0 ? 0 : 5, 0, index % 2 == 0 ? 5 : 0, 10);
            card.Background = Brushes.Transparent;
            card.BorderBrush = Palette.B(Palette.Line);
            card.BorderThickness = new Thickness(1);
            card.SnapsToDevicePixels = true;
            card.Cursor = Cursors.Hand;

            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            card.Child = g;

            StackPanel hl = new StackPanel();
            g.Children.Add(hl);
            hl.Children.Add(Ui.Txt("Custom preset", 16, Palette.Ink, FontWeights.SemiBold, Palette.Display));
            hl.Children.Add(Ui.Mono("YOUR OWN COMBINATION", 10, Palette.Dim, FontWeights.Normal));

            TextBlock desc = Ui.Wrap(Ui.Txt("Pick the boost mode, thermal limit, Game Mode and priority boost. Custom presets also show up in App Profiles, auto rules and the hotkey.", 12, Palette.Muted, FontWeights.Normal, Palette.Sans));
            desc.Margin = new Thickness(0, 9, 0, 12);
            g.Children.Add(desc);
            Grid.SetRow(desc, 1);

            GlassButton create = new GlassButton("New preset", true, Palette.Accent, 30);
            create.HorizontalAlignment = HorizontalAlignment.Left;
            create.VerticalAlignment = VerticalAlignment.Center;
            create.Clicked += delegate { OpenPresetDialog(null); };
            g.Children.Add(create);
            Grid.SetRow(create, 2);

            card.MouseEnter += delegate
            {
                card.BorderBrush = Palette.B(Palette.Accent);
                card.Background = Palette.A(Palette.Accent, 0.05);
            };
            card.MouseLeave += delegate
            {
                card.BorderBrush = Palette.B(Palette.Line);
                card.Background = Brushes.Transparent;
            };
            card.MouseLeftButtonUp += delegate { OpenPresetDialog(null); };
            return card;
        }

        /// <summary>Identity of the option set the engine is running right now.</summary>
        static string CurrentPresetKey(BoostState st)
        {
            Preset tmp = new Preset("", false, st.Turbo ? "turbo" : "safe", st.ThermalGuard, st.ThermalLimit, st.GameTweaks, st.BoostForeground);
            return tmp.Key;
        }

        /// <summary>
        /// Works out which preset matches the live options and returns its name (or null when boosting is off).
        /// Remembers the explicit choice in selectedPresetName / selectedPresetKey.
        /// </summary>
        string SyncActivePreset(BoostState st)
        {
            if (st == null) return null;
            string key = CurrentPresetKey(st);
            string activeName = null;
            if (st.Enabled)
            {
                List<Preset> all = new List<Preset>();
                all.AddRange(PresetStore.BuiltIns());
                all.AddRange(customPresets);
                // the explicit last choice wins while the options still match it
                if (selectedPresetName != null && selectedPresetKey == key)
                {
                    for (int i = 0; i < all.Count; i++)
                        if (string.Equals(all[i].Name, selectedPresetName, StringComparison.OrdinalIgnoreCase)) { activeName = selectedPresetName; break; }
                }
                if (activeName == null)
                {
                    for (int i = 0; i < all.Count; i++)
                        if (all[i].Key == key) { activeName = all[i].Name; break; }
                }
                selectedPresetName = activeName;
                selectedPresetKey = activeName == null ? null : key;
            }
            else
            {
                selectedPresetName = null;
                selectedPresetKey = null;
            }
            return activeName;
        }

        void PaintPresetTiles(BoostState st)
        {
            if (presetTiles.Count == 0) return;
            string activeName = SyncActivePreset(st);
            for (int i = 0; i < presetTiles.Count; i++)
            {
                PresetTile t = presetTiles[i];
                bool on = st != null && st.Enabled && activeName != null && string.Equals(t.Preset.Name, activeName, StringComparison.OrdinalIgnoreCase);
                t.Active = on;
                t.Root.BorderBrush = Palette.B(on ? Palette.Accent : Palette.Line);
                t.Root.Background = Palette.B(Palette.Card);
                t.ActiveChip.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                t.ApplyBtn.SetText(on ? "Applied" : "Apply");
            }
            if (presetCountText != null) presetCountText.Text = customPresets.Count + " of " + PresetStore.MaxCustom + " custom";
        }

        void SelectPreset(Preset p)
        {
            if (p == null || busy) return;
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
            ActivityLog.Record("Delete preset", ActivityLog.StatusOk, p.Name);
            if (string.Equals(selectedPresetName, p.Name, StringComparison.OrdinalIgnoreCase))
            {
                selectedPresetName = null;
                selectedPresetKey = null;
            }
            RebuildPresetTiles();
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
            PresetDialog dlg = new PresetDialog(existing, customPresets, PresetStore.ReservedNames());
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
            ActivityLog.Record(existing == null ? "Save preset" : "Update preset", ActivityLog.StatusOk, made.Name + " \u00B7 " + made.Summary);
            selectedPresetName = made.Name;
            selectedPresetKey = made.Key;
            RebuildPresetTiles();
            RunEngine((existing == null ? "Applying " : "Updating ") + made.Name + " preset\u2026", delegate { engine.ApplyPreset(made); });
        }

        // ============================================================ app profiles page

        sealed class ProfileRow
        {
            public AppProfile Profile;
            public Border Root;
            public Border Chip;
            public TextBlock ChipText;
            public TextBlock Summary;
        }

        readonly List<ProfileRow> pathRows = new List<ProfileRow>();
        ToggleSwitch profilesSwitch;
        Border profilesActiveChip;
        TextBlock profilesActiveText, profilesCountText, profilesEmptyText, profilesErrorText, runningEmptyText;
        WrapPanel runningWrap;
        StackPanel profileList;
        TextBox appBox;
        Border appBoxWrap;
        TextBlock appHint;

        UIElement BuildProfilesPage()
        {
            ScrollViewer sc = new ScrollViewer();
            sc.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sc.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            sc.Padding = new Thickness(0, 0, 6, 0);

            StackPanel page = new StackPanel();
            page.Margin = new Thickness(0, 0, 2, 6);
            sc.Content = page;

            // ---- master switch + active profile chip
            GlassCard top = new GlassCard(16);
            Grid tg = new Grid();
            tg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            tg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.Child = tg;
            page.Children.Add(top);

            StackPanel tl = new StackPanel();
            tl.VerticalAlignment = VerticalAlignment.Center;
            tg.Children.Add(tl);
            tl.Children.Add(Ui.Txt("Automatic app profiles", 14, Palette.Ink, FontWeights.SemiBold, Palette.Sans));
            TextBlock ts = Ui.Txt("When an app below is in front, its preset takes over. Switch to another app and the previous setup comes back.", 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans);
            ts.Margin = new Thickness(0, 2, 12, 0);
            ts.TextTrimming = TextTrimming.CharacterEllipsis;
            tl.Children.Add(ts);

            profilesActiveChip = new Border();
            profilesActiveChip.CornerRadius = new CornerRadius(4);
            profilesActiveChip.Height = 22;
            profilesActiveChip.Padding = new Thickness(8, 0, 8, 0);
            profilesActiveChip.BorderThickness = new Thickness(1);
            profilesActiveChip.VerticalAlignment = VerticalAlignment.Center;
            profilesActiveChip.Margin = new Thickness(0, 0, 12, 0);
            profilesActiveText = Ui.Txt("", 10.5, Palette.Muted, FontWeights.SemiBold, Palette.Sans);
            profilesActiveText.VerticalAlignment = VerticalAlignment.Center;
            profilesActiveChip.Child = profilesActiveText;
            tg.Children.Add(profilesActiveChip);
            Grid.SetColumn(profilesActiveChip, 1);

            profilesSwitch = new ToggleSwitch(42, 24, Palette.Accent, Palette.AccentDeep);
            profilesSwitch.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(profilesSwitch, "Apply profile presets automatically when a listed app is in front");
            profilesSwitch.Toggled += delegate(bool on)
            {
                if (settingsLoading) return;
                RunEngine(on ? "Enabling app profiles\u2026" : "Disabling app profiles\u2026", delegate { engine.SetProfilesEnabled(on); });
            };
            tg.Children.Add(profilesSwitch);
            Grid.SetColumn(profilesSwitch, 2);

            // ---- add an app
            page.Children.Add(SectionHead("Add an app", "Pick an app that is open right now, or type a program name such as notepad or cs2."));
            GlassCard addCard = new GlassCard(16);
            page.Children.Add(addCard);
            StackPanel addStack = new StackPanel();
            addCard.Child = addStack;

            Grid runHead = new Grid();
            runHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            runHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            addStack.Children.Add(runHead);
            TextBlock runLabel = Ui.Eyebrow("Running now");
            runLabel.VerticalAlignment = VerticalAlignment.Center;
            runHead.Children.Add(runLabel);

            GlassButton refreshBtn = new GlassButton("Refresh", false, Palette.Accent, 26);
            refreshBtn.Padding = new Thickness(9, 0, 9, 0);
            refreshBtn.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(refreshBtn, "Look for open apps again");
            refreshBtn.Clicked += delegate { RefreshProfilesPage(); };
            runHead.Children.Add(refreshBtn);
            Grid.SetColumn(refreshBtn, 1);

            runningWrap = new WrapPanel();
            runningWrap.Margin = new Thickness(0, 9, 0, 0);
            addStack.Children.Add(runningWrap);

            runningEmptyText = Ui.Txt("No other app with an open window was found. Type a program name below instead.", 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans);
            runningEmptyText.Margin = new Thickness(0, 8, 0, 0);
            addStack.Children.Add(runningEmptyText);

            Border rule = Hairline(0);
            rule.Margin = new Thickness(0, 10, 0, 12);
            addStack.Children.Add(rule);

            Grid own = new Grid();
            own.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            own.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            own.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            addStack.Children.Add(own);

            appBoxWrap = MakeInput("Program name or full path to an .exe", out appBox, out appHint, 34, 12.5);
            appBoxWrap.VerticalAlignment = VerticalAlignment.Center;
            own.Children.Add(appBoxWrap);

            GlassButton browseBtn = new GlassButton("Browse\u2026", false, Palette.Accent, 34);
            browseBtn.Margin = new Thickness(8, 0, 0, 0);
            browseBtn.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(browseBtn, "Pick an .exe or a shortcut on disk");
            browseBtn.Clicked += delegate { BrowseForProfileApp(); };
            own.Children.Add(browseBtn);
            Grid.SetColumn(browseBtn, 1);

            GlassButton addBtn = new GlassButton("Add app", true, Palette.Accent, 34);
            addBtn.Margin = new Thickness(8, 0, 0, 0);
            addBtn.VerticalAlignment = VerticalAlignment.Center;
            addBtn.Clicked += delegate { AddProfileFromInput(); };
            own.Children.Add(addBtn);
            Grid.SetColumn(addBtn, 2);

            appBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { e.Handled = true; AddProfileFromInput(); }
            };

            profilesErrorText = Ui.Wrap(Ui.Txt("", 11.5, Palette.Amber, FontWeights.Normal, Palette.Sans));
            profilesErrorText.Margin = new Thickness(0, 9, 0, 0);
            profilesErrorText.Visibility = Visibility.Collapsed;
            addStack.Children.Add(profilesErrorText);

            // ---- configured profiles
            GlassCard listCard = new GlassCard(0);
            listCard.Margin = new Thickness(0, 20, 0, 0);
            page.Children.Add(listCard);
            StackPanel lc = new StackPanel();
            listCard.Child = lc;

            Grid listHead = new Grid();
            listHead.Margin = new Thickness(16, 12, 16, 9);
            listHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            listHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            lc.Children.Add(listHead);
            StackPanel lh = new StackPanel();
            listHead.Children.Add(lh);
            lh.Children.Add(Ui.Eyebrow("Your apps"));
            TextBlock lsub = Ui.Txt("The preset each app switches to while it is in front. Choose Off to pause optimization for that app.", 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans);
            lsub.Margin = new Thickness(0, 3, 12, 0);
            lsub.TextTrimming = TextTrimming.CharacterEllipsis;
            lh.Children.Add(lsub);
            profilesCountText = Ui.Mono("", 10.5, Palette.Dim, FontWeights.Normal);
            profilesCountText.VerticalAlignment = VerticalAlignment.Center;
            listHead.Children.Add(profilesCountText);
            Grid.SetColumn(profilesCountText, 1);

            lc.Children.Add(Hairline(0));

            profilesEmptyText = Ui.Wrap(Ui.Txt("No app profiles yet. Pick a running app above, or add one by name or with Browse\u2026.", 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans));
            profilesEmptyText.Margin = new Thickness(16, 14, 16, 14);
            lc.Children.Add(profilesEmptyText);

            profileList = new StackPanel();
            lc.Children.Add(profileList);

            return sc;
        }

        void RefreshProfilesPage()
        {
            if (profilesSwitch == null) return;
            SyncSwitch(profilesSwitch, settings.ProfilesEnabled, false);
            FillRunningChips();
            RebuildProfileRows();
        }

        void RefreshProfilesLive(BoostState st)
        {
            if (profilesSwitch == null || st == null) return;
            SyncSwitch(profilesSwitch, settings.ProfilesEnabled, !firstRefresh);

            // active profile chip
            bool hasApp = !string.IsNullOrEmpty(st.ActiveProfileApp) && !string.IsNullOrEmpty(st.ActiveProfilePreset);
            bool paused = hasApp && !st.Enabled && AppProfileStore.IsOff(st.ActiveProfilePreset);
            if (hasApp)
            {
                Color c = paused ? Palette.Amber : Palette.Accent;
                profilesActiveText.Text = AppProfileStore.Display(st.ActiveProfileApp) + " \u00B7 " + (paused ? "Optimization paused" : st.ActiveProfilePreset + " preset");
                profilesActiveText.Foreground = Palette.B(c);
                profilesActiveChip.Background = Palette.A(c, 0.12);
                profilesActiveChip.BorderBrush = Palette.A(c, 0.36);
            }
            else
            {
                profilesActiveText.Text = "No app profile active";
                profilesActiveText.Foreground = Palette.B(Palette.Dim);
                profilesActiveChip.Background = Palette.A(Theme.IsLight ? Colors.Black : Colors.White, 0.04);
                profilesActiveChip.BorderBrush = Palette.B(Palette.Line);
            }

            // "In front" markers on the rows
            for (int i = 0; i < pathRows.Count; i++)
            {
                ProfileRow r = pathRows[i];
                bool inFront = hasApp && AppProfileStore.SameProcess(r.Profile.Process, st.ActiveProfileApp);
                r.Chip.Visibility = inFront ? Visibility.Visible : Visibility.Collapsed;
                if (!inFront) continue;
                bool off = AppProfileStore.IsOff(st.ActiveProfilePreset);
                Color c = off ? Palette.Amber : Palette.Accent;
                r.ChipText.Text = off ? "In front \u00B7 paused" : "In front";
                r.ChipText.Foreground = Palette.B(c);
                r.Chip.Background = Palette.A(c, 0.12);
                r.Chip.BorderBrush = Palette.A(c, 0.36);
            }
        }

        void FillRunningChips()
        {
            if (runningWrap == null) return;
            runningWrap.Children.Clear();
            List<RunningApp> apps;
            try { apps = DetectedApps.Running(); }
            catch { apps = new List<RunningApp>(); }
            runningEmptyText.Visibility = apps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            List<AppProfile> configured = engine.GetProfiles();
            for (int i = 0; i < apps.Count; i++) runningWrap.Children.Add(BuildRunningChip(apps[i], configured));
        }

        Border BuildRunningChip(RunningApp app, List<AppProfile> configured)
        {
            bool already = false;
            for (int i = 0; i < configured.Count; i++)
                if (AppProfileStore.SameProcess(configured[i].Process, app.Process)) { already = true; break; }

            Border chip = new Border();
            chip.CornerRadius = new CornerRadius(6);
            chip.Height = 30;
            chip.Padding = new Thickness(10, 0, 10, 0);
            chip.Margin = new Thickness(0, 0, 6, 6);
            chip.BorderThickness = new Thickness(1);
            chip.Background = Palette.B(Palette.Raise);
            chip.BorderBrush = Palette.B(Palette.Line);
            chip.Cursor = already ? Cursors.Arrow : Cursors.Hand;
            string title = string.IsNullOrEmpty(app.Title) ? AppProfileStore.Display(app.Process) : app.Title;
            ToolTipService.SetToolTip(chip, title + (already ? "\nAlready in the list below" : "\nClick to add a profile"));

            StackPanel row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            row.VerticalAlignment = VerticalAlignment.Center;
            chip.Child = row;

            TextBlock name = Ui.Mono(AppProfileStore.Display(app.Process), 11.5, already ? Palette.Muted : Palette.Ink, FontWeights.SemiBold);
            name.VerticalAlignment = VerticalAlignment.Center;
            name.IsHitTestVisible = false;
            row.Children.Add(name);

            TextBlock mark = Ui.Txt(already ? "\u2713" : "+", 12, already ? Palette.Green : Palette.Accent, FontWeights.Bold, Palette.Sans);
            mark.Margin = new Thickness(7, 0, 0, 0);
            mark.VerticalAlignment = VerticalAlignment.Center;
            mark.IsHitTestVisible = false;
            row.Children.Add(mark);

            if (!already)
            {
                chip.MouseEnter += delegate { chip.BorderBrush = Palette.B(Palette.Accent); chip.Background = Palette.A(Palette.Accent, 0.10); };
                chip.MouseLeave += delegate { chip.BorderBrush = Palette.B(Palette.Line); chip.Background = Palette.B(Palette.Raise); };
                string proc = app.Process;
                chip.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    AddProfile(proc, DefaultProfilePreset());
                };
            }
            return chip;
        }

        static string DefaultProfilePreset()
        {
            List<Preset> builtIns = PresetStore.BuiltIns();
            return builtIns.Count > 0 ? builtIns[0].Name : "Balanced";
        }

        void SetProfilesError(string msg)
        {
            if (profilesErrorText == null) return;
            profilesErrorText.Text = msg ?? "";
            profilesErrorText.Visibility = string.IsNullOrEmpty(msg) ? Visibility.Collapsed : Visibility.Visible;
        }

        void AddProfileFromInput()
        {
            string raw = appBox == null ? "" : (appBox.Text ?? "").Trim();
            if (raw.Length == 0)
            {
                SetProfilesError("Type a program name first, pick one under Running now, or use Browse\u2026");
                return;
            }
            string clean = AppProfileStore.CleanProcess(raw);
            if (clean.Length == 0)
            {
                SetProfilesError("That is not a program name \u2014 use the .exe name, for example notepad, or pick the file with Browse\u2026");
                return;
            }
            AddProfile(clean, DefaultProfilePreset());
        }

        void AddProfile(string proc, string preset)
        {
            string clean = AppProfileStore.CleanProcess(proc);
            if (clean.Length == 0)
            {
                SetProfilesError("That is not a program name \u2014 use the .exe name, for example notepad, or pick the file with Browse\u2026");
                return;
            }
            if (AppProfileStore.SameProcess(clean, "Optimizer"))
            {
                SetProfilesError("Optimizer cannot profile itself.");
                return;
            }
            List<AppProfile> list = engine.GetProfiles();
            for (int i = 0; i < list.Count; i++)
            {
                if (AppProfileStore.SameProcess(list[i].Process, clean))
                {
                    SetProfilesError(AppProfileStore.Display(clean) + " already has a profile below \u2014 change its preset there.");
                    return;
                }
            }
            if (list.Count >= AppProfileStore.MaxProfiles)
            {
                SetProfilesError("Profile limit reached (" + AppProfileStore.MaxProfiles + "). Remove one first.");
                return;
            }
            string p = AppProfileStore.CleanPresetName(preset);
            if (AppProfileStore.Resolve(p, customPresets) == null) p = DefaultProfilePreset();
            list.Add(new AppProfile(clean, p));
            bool ok = engine.SetProfiles(list);
            ActivityLog.Record("Add app profile", ok ? ActivityLog.StatusOk : ActivityLog.StatusFailed, AppProfileStore.Display(clean) + " \u2192 " + p);
            SetProfilesError("");
            if (appBox != null) appBox.Text = "";
            RebuildProfileRows();
            FillRunningChips();
            RefreshUi();
        }

        void RemoveProfile(AppProfile rule)
        {
            if (rule == null) return;
            List<AppProfile> cur = engine.GetProfiles();
            for (int i = cur.Count - 1; i >= 0; i--)
                if (AppProfileStore.SameProcess(cur[i].Process, rule.Process)) cur.RemoveAt(i);
            bool ok = engine.SetProfiles(cur);
            ActivityLog.Record("Remove app profile", ok ? ActivityLog.StatusOk : ActivityLog.StatusFailed, AppProfileStore.Display(rule.Process));
            SetProfilesError("");
            RebuildProfileRows();
            FillRunningChips();
            RefreshUi();
        }

        void BrowseForProfileApp()
        {
            string picked = null;
            try
            {
                OpenFileDialog dlg = new OpenFileDialog();
                dlg.Title = "Pick the app to profile";
                dlg.Filter = "Programs (*.exe)|*.exe|Shortcuts (*.lnk)|*.lnk|All files (*.*)|*.*";
                dlg.CheckFileExists = true;
                dlg.Multiselect = false;
                dlg.RestoreDirectory = true;
                try
                {
                    string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                    if (!string.IsNullOrEmpty(pf) && Directory.Exists(pf)) dlg.InitialDirectory = pf;
                }
                catch { }
                bool? ok = dlg.ShowDialog(this);
                if (ok == true) picked = dlg.FileName;
            }
            catch (Exception ex)
            {
                SetProfilesError("Could not open the file picker: " + ex.Message);
                return;
            }
            if (string.IsNullOrEmpty(picked)) return;
            string target = ResolveShortcut(picked);
            if (string.IsNullOrEmpty(target))
            {
                SetProfilesError("That shortcut could not be opened \u2014 pick the app's .exe file instead.");
                return;
            }
            AddProfile(target, DefaultProfilePreset());
        }

        /// <summary>Follows a .lnk shortcut to the exe it points at (COM, late bound; returns null when it cannot).</summary>
        static string ResolveShortcut(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return path;
            object shell = null, link = null;
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                if (t == null) return null;
                shell = Activator.CreateInstance(t);
                link = t.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { path });
                if (link == null) return null;
                string target = link.GetType().InvokeMember("TargetPath", System.Reflection.BindingFlags.GetProperty, null, link, null) as string;
                if (string.IsNullOrEmpty(target) || !File.Exists(target)) return null;
                return target;
            }
            catch { return null; }
            finally
            {
                try { if (link != null && Marshal.IsComObject(link)) Marshal.ReleaseComObject(link); } catch { }
                try { if (shell != null && Marshal.IsComObject(shell)) Marshal.ReleaseComObject(shell); } catch { }
            }
        }

        void RebuildProfileRows()
        {
            if (profileList == null) return;
            profileList.Children.Clear();
            pathRows.Clear();
            List<AppProfile> list = engine.GetProfiles();
            if (profilesCountText != null) profilesCountText.Text = list.Count + " of " + AppProfileStore.MaxProfiles;
            if (profilesEmptyText != null) profilesEmptyText.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0) profileList.Children.Add(Hairline(16));
                profileList.Children.Add(BuildProfileRow(list[i]));
            }
            RefreshProfilesLive(engine.GetState());
        }

        static bool ListContainsIgnoreCase(List<string> list, string value)
        {
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i], value, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        List<string> ProfilePresetChoices(string current)
        {
            List<string> items = new List<string>();
            foreach (Preset b in PresetStore.BuiltIns()) items.Add(b.Name);
            for (int i = 0; i < customPresets.Count; i++) items.Add(customPresets[i].Name);
            string cur = AppProfileStore.CleanPresetName(current);
            // keep a preset that no longer exists visible (as its stored name) so nothing is silently reassigned
            if (cur.Length > 0 && !AppProfileStore.IsOff(cur) && !ListContainsIgnoreCase(items, cur)) items.Add(cur);
            items.Add(PresetStore.OffName);
            return items;
        }

        void PaintProfileSummary(ProfileRow r)
        {
            if (r == null || r.Summary == null) return;
            string name = r.Profile.Preset;
            Preset pr = AppProfileStore.Resolve(name, customPresets);
            if (pr == null)
            {
                r.Summary.Text = name + " (preset not found \u2014 pick another one)";
                r.Summary.Foreground = Palette.B(Palette.Danger);
                return;
            }
            r.Summary.Text = pr.Describe();
            r.Summary.Foreground = Palette.B(pr.Off ? Palette.Amber : Palette.Muted);
        }

        UIElement BuildProfileRow(AppProfile rule)
        {
            ProfileRow r = new ProfileRow();
            r.Profile = rule;

            Border row = new Border();
            row.Padding = new Thickness(16, 11, 16, 11);
            row.Background = Brushes.Transparent;
            r.Root = row;

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Child = g;

            StackPanel info = new StackPanel();
            info.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(info);

            StackPanel line1 = new StackPanel();
            line1.Orientation = Orientation.Horizontal;
            info.Children.Add(line1);
            line1.Children.Add(Ui.Mono(AppProfileStore.Display(rule.Process), 12.5, Palette.Ink, FontWeights.SemiBold));

            Border chip = new Border();
            chip.CornerRadius = new CornerRadius(4);
            chip.Height = 19;
            chip.Padding = new Thickness(7, 0, 7, 0);
            chip.BorderThickness = new Thickness(1);
            chip.Margin = new Thickness(10, 0, 0, 0);
            chip.VerticalAlignment = VerticalAlignment.Center;
            chip.Visibility = Visibility.Collapsed;
            r.ChipText = Ui.Txt("In front", 10, Palette.Accent, FontWeights.SemiBold, Palette.Sans);
            r.ChipText.VerticalAlignment = VerticalAlignment.Center;
            chip.Child = r.ChipText;
            r.Chip = chip;
            line1.Children.Add(chip);

            r.Summary = Ui.Txt("", 11, Palette.Muted, FontWeights.Normal, Palette.Sans);
            r.Summary.Margin = new Thickness(0, 3, 12, 0);
            r.Summary.TextTrimming = TextTrimming.CharacterEllipsis;
            info.Children.Add(r.Summary);
            PaintProfileSummary(r);

            Dropdown dd = new Dropdown(172, 30);
            dd.VerticalAlignment = VerticalAlignment.Center;
            dd.Margin = new Thickness(12, 0, 0, 0);
            dd.SetItems(ProfilePresetChoices(rule.Preset));
            dd.SetSelected(AppProfileStore.CleanPresetName(rule.Preset), false);
            dd.Changed += delegate(string v)
            {
                AppProfile prof = r.Profile;
                List<AppProfile> cur = engine.GetProfiles();
                for (int i = 0; i < cur.Count; i++)
                    if (AppProfileStore.SameProcess(cur[i].Process, prof.Process)) cur[i].Preset = AppProfileStore.CleanPresetName(v);
                bool ok = engine.SetProfiles(cur);
                ActivityLog.Record("App profile", ok ? ActivityLog.StatusOk : ActivityLog.StatusFailed, AppProfileStore.Display(prof.Process) + " \u2192 " + v);
                prof.Preset = AppProfileStore.CleanPresetName(v);
                PaintProfileSummary(r);
                RefreshUi();
            };
            g.Children.Add(dd);
            Grid.SetColumn(dd, 1);

            GlassButton rm = new GlassButton("\u2715", false, Palette.Danger, 28);
            rm.Width = 28;
            rm.Padding = new Thickness(0);
            rm.Margin = new Thickness(8, 0, 0, 0);
            rm.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(rm, "Remove this profile");
            AppProfile captured = rule;
            rm.Clicked += delegate { RemoveProfile(captured); };
            g.Children.Add(rm);
            Grid.SetColumn(rm, 2);

            pathRows.Add(r);
            return row;
        }

        // ============================================================ logs page

        bool logsShowActivity = true;
        long activityVersionShown = -1;
        int logShownCount = -1;
        long logShownSeq = -1;
        int crashCountShown = -1;

        Border logTabActivity, logTabThermal;
        TextBlock logTabActivityText, logTabThermalText;
        UIElement logsActivityView, logsThermalView;
        StackPanel logActivityList, logThermalList;
        TextBlock peakTempText, logsFooterLeft;
        GlassButton exportLogsBtn, clearLogsBtn, crashLogsBtn;

        Border MakeLogTab(string text, out TextBlock label)
        {
            Border tab = new Border();
            tab.Height = 28;
            tab.CornerRadius = new CornerRadius(4);
            tab.Padding = new Thickness(14, 0, 14, 0);
            tab.Cursor = Cursors.Hand;
            tab.Background = Brushes.Transparent;
            label = Ui.Txt(text, 12, Palette.Muted, FontWeights.Normal, Palette.Sans);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.IsHitTestVisible = false;
            tab.Child = label;
            return tab;
        }

        UIElement BuildLogsPage()
        {
            Grid g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // header row: segmented tabs (left) + actions (right)
            Grid head = new Grid();
            head.Margin = new Thickness(0, 0, 0, 10);
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(head);

            Border seg = new Border();
            seg.CornerRadius = new CornerRadius(6);
            seg.Background = Palette.B(Palette.Well);
            seg.BorderBrush = Palette.B(Palette.Line);
            seg.BorderThickness = new Thickness(1);
            seg.Padding = new Thickness(3);
            seg.HorizontalAlignment = HorizontalAlignment.Left;
            seg.VerticalAlignment = VerticalAlignment.Center;
            StackPanel segRow = new StackPanel();
            segRow.Orientation = Orientation.Horizontal;
            seg.Child = segRow;
            logTabActivity = MakeLogTab("Activity", out logTabActivityText);
            logTabActivity.MouseLeftButtonUp += delegate { logsShowActivity = true; RefreshLogsPage(); };
            segRow.Children.Add(logTabActivity);
            logTabThermal = MakeLogTab("Thermal events", out logTabThermalText);
            logTabThermal.Margin = new Thickness(2, 0, 0, 0);
            logTabThermal.MouseLeftButtonUp += delegate { logsShowActivity = false; RefreshLogsPage(); };
            segRow.Children.Add(logTabThermal);
            head.Children.Add(seg);

            StackPanel actions = new StackPanel();
            actions.Orientation = Orientation.Horizontal;
            actions.VerticalAlignment = VerticalAlignment.Center;
            actions.HorizontalAlignment = HorizontalAlignment.Right;
            head.Children.Add(actions);
            Grid.SetColumn(actions, 2);

            crashLogsBtn = new GlassButton("Crash reports", false, Palette.Accent, 32);
            crashLogsBtn.Padding = new Thickness(11, 0, 11, 0);
            crashLogsBtn.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(crashLogsBtn, "Open the reports the Crash Guard wrote \u2014 each one is a PDF you can give to a repair shop");
            crashLogsBtn.Clicked += delegate { OpenReportsDialog(); };
            actions.Children.Add(crashLogsBtn);

            exportLogsBtn = new GlassButton("Export logs", false, Palette.Accent, 32);
            exportLogsBtn.Padding = new Thickness(11, 0, 11, 0);
            exportLogsBtn.Margin = new Thickness(8, 0, 0, 0);
            exportLogsBtn.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(exportLogsBtn, "Save the activity history and the thermal events as a plain text file");
            exportLogsBtn.Clicked += delegate { ExportLogs(); };
            actions.Children.Add(exportLogsBtn);

            clearLogsBtn = new GlassButton("Clear logs", false, Palette.Accent, 32);
            clearLogsBtn.Padding = new Thickness(11, 0, 11, 0);
            clearLogsBtn.Margin = new Thickness(8, 0, 0, 0);
            clearLogsBtn.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(clearLogsBtn, "Clear the list on the tab that is open");
            clearLogsBtn.Clicked += delegate { ClearOpenLog(); };
            actions.Children.Add(clearLogsBtn);

            // card with both views stacked; the tabs switch which one is visible
            GlassCard card = new GlassCard(0);
            g.Children.Add(card);
            Grid.SetRow(card, 1);
            Grid body = new Grid();
            card.Child = body;

            ScrollViewer actScroll = new ScrollViewer();
            actScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            actScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            actScroll.Padding = new Thickness(0, 0, 4, 0);
            logActivityList = new StackPanel();
            logActivityList.Margin = new Thickness(0, 4, 0, 4);
            actScroll.Content = logActivityList;
            body.Children.Add(actScroll);
            logsActivityView = actScroll;

            StackPanel thermal = new StackPanel();
            body.Children.Add(thermal);
            logsThermalView = thermal;

            Grid peak = new Grid();
            peak.Margin = new Thickness(16, 14, 16, 12);
            peak.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            peak.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            thermal.Children.Add(peak);
            TextBlock peakLabel = Ui.Txt("Peak temperature today", 12.5, Palette.Ink, FontWeights.Normal, Palette.Sans);
            peakLabel.VerticalAlignment = VerticalAlignment.Center;
            peak.Children.Add(peakLabel);
            peakTempText = Ui.Mono("\u2014", 18, Palette.Ink, FontWeights.SemiBold);
            peakTempText.VerticalAlignment = VerticalAlignment.Center;
            peakTempText.HorizontalAlignment = HorizontalAlignment.Right;
            peak.Children.Add(peakTempText);
            Grid.SetColumn(peakTempText, 1);

            thermal.Children.Add(Hairline(0));

            ScrollViewer thermScroll = new ScrollViewer();
            thermScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            thermScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            thermScroll.Margin = new Thickness(0, 6, 0, 0);
            thermScroll.Padding = new Thickness(0, 0, 4, 0);
            logThermalList = new StackPanel();
            logThermalList.Margin = new Thickness(16, 4, 12, 8);
            thermScroll.Content = logThermalList;
            thermal.Children.Add(thermScroll);

            // footer row: hint (left) + update history link (right)
            Grid footer = new Grid();
            footer.Margin = new Thickness(2, 10, 2, 0);
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(footer);
            Grid.SetRow(footer, 2);

            logsFooterLeft = Ui.Txt("Activity keeps the last 200 actions \u00B7 thermal events keep the last 20 \u00B7 peak temperature is kept until tomorrow", 11, Palette.Dim, FontWeights.Normal, Palette.Sans);
            logsFooterLeft.TextTrimming = TextTrimming.CharacterEllipsis;
            logsFooterLeft.VerticalAlignment = VerticalAlignment.Center;
            footer.Children.Add(logsFooterLeft);

            TextBlock historyLink = Ui.Txt("Update history", 11.5, Palette.Accent, FontWeights.SemiBold, Palette.Sans);
            historyLink.VerticalAlignment = VerticalAlignment.Center;
            historyLink.HorizontalAlignment = HorizontalAlignment.Right;
            historyLink.Margin = new Thickness(12, 0, 0, 0);
            historyLink.Cursor = Cursors.Hand;
            historyLink.Background = Brushes.Transparent;
            historyLink.MouseLeftButtonUp += delegate { OpenUpdateHistoryDialog(); };
            footer.Children.Add(historyLink);
            Grid.SetColumn(historyLink, 1);

            return g;
        }

        void PaintLogsTabs()
        {
            if (logTabActivity == null) return;
            logTabActivity.Background = logsShowActivity ? Palette.B(Palette.Accent) : Brushes.Transparent;
            logTabActivityText.Foreground = Palette.B(logsShowActivity ? Colors.White : Palette.Muted);
            logTabActivityText.FontWeight = logsShowActivity ? FontWeights.SemiBold : FontWeights.Normal;
            logTabThermal.Background = logsShowActivity ? Brushes.Transparent : Palette.B(Palette.Accent);
            logTabThermalText.Foreground = Palette.B(logsShowActivity ? Palette.Muted : Colors.White);
            logTabThermalText.FontWeight = logsShowActivity ? FontWeights.Normal : FontWeights.SemiBold;
        }

        static Color LogStatusColor(string status)
        {
            if (status == ActivityLog.StatusFailed) return Palette.Danger;
            if (status == ActivityLog.StatusWarning) return Palette.Amber;
            if (status == ActivityLog.StatusOk) return Palette.Green;
            return Palette.Muted;
        }

        void RefreshLogsPage()
        {
            if (logActivityList == null) return;
            PaintLogsTabs();
            logsActivityView.Visibility = logsShowActivity ? Visibility.Visible : Visibility.Collapsed;
            logsThermalView.Visibility = logsShowActivity ? Visibility.Collapsed : Visibility.Visible;

            clearLogsBtn.SetText(logsShowActivity ? "Clear logs" : "Clear events");
            ToolTipService.SetToolTip(clearLogsBtn, logsShowActivity
                ? "Forget the activity entries listed here (thermal events and the peak temperature stay)"
                : "Forget the thermal guard events listed here (the peak temperature stays)");

            int crashes = 0;
            try { crashes = CrashReportStore.Count(); } catch { crashes = 0; }
            if (crashes != crashCountShown)
            {
                crashCountShown = crashes;
                crashLogsBtn.SetText(crashes > 0 ? "Crash reports (" + crashes + ")" : "Crash reports");
            }

            // ---- activity history (cached by ActivityLog.Version)
            long ver = ActivityLog.Version;
            if (activityVersionShown != ver)
            {
                activityVersionShown = ver;
                logActivityList.Children.Clear();
                List<ActivityEntry> entries = ActivityLog.Entries();
                if (entries.Count == 0)
                {
                    TextBlock empty = Ui.Wrap(Ui.Txt("No activity yet. Presets, tweaks, cleanups, profiles, backups and updates are recorded here with the time and result.", 12, Palette.Muted, FontWeights.Normal, Palette.Sans));
                    empty.Margin = new Thickness(16, 14, 16, 14);
                    logActivityList.Children.Add(empty);
                }
                for (int i = 0; i < entries.Count; i++) logActivityList.Children.Add(BuildActivityRow(entries[i], i == entries.Count - 1));
            }

            // ---- thermal events + peak temperature
            RefreshThermalLog();
        }

        UIElement BuildActivityRow(ActivityEntry e, bool last)
        {
            Border row = new Border();
            row.Padding = new Thickness(16, 8, 16, 8);
            row.Background = Brushes.Transparent;
            if (!last)
            {
                row.BorderBrush = Palette.B(Palette.Line);
                row.BorderThickness = new Thickness(0, 0, 0, 1);
            }

            Grid g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(92) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Child = g;

            StackPanel when = new StackPanel();
            when.VerticalAlignment = VerticalAlignment.Top;
            g.Children.Add(when);
            TextBlock time = Ui.Mono(e.At.ToString("HH:mm:ss", CultureInfo.InvariantCulture), 11.5, Palette.Ink, FontWeights.SemiBold);
            when.Children.Add(time);
            TextBlock date = Ui.Mono(e.At.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), 10, Palette.Dim, FontWeights.Normal);
            date.Margin = new Thickness(0, 2, 0, 0);
            when.Children.Add(date);

            StackPanel text = new StackPanel();
            text.Margin = new Thickness(4, 0, 12, 0);
            text.VerticalAlignment = VerticalAlignment.Top;
            g.Children.Add(text);
            Grid.SetColumn(text, 1);
            text.Children.Add(Ui.Txt(e.Operation, 12.5, Palette.Ink, FontWeights.SemiBold, Palette.Sans));
            if (!string.IsNullOrEmpty(e.Detail))
            {
                TextBlock detail = Ui.Wrap(Ui.Txt(e.Detail, 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans));
                detail.Margin = new Thickness(0, 2, 0, 0);
                text.Children.Add(detail);
            }

            Color sc = LogStatusColor(e.Status);
            Border chip = new Border();
            chip.CornerRadius = new CornerRadius(4);
            chip.Height = 20;
            chip.Padding = new Thickness(7, 0, 7, 0);
            chip.BorderThickness = new Thickness(1);
            chip.VerticalAlignment = VerticalAlignment.Top;
            chip.Background = Palette.A(sc, 0.12);
            chip.BorderBrush = Palette.A(sc, 0.36);
            TextBlock st = Ui.Txt(e.Status, 10, sc, FontWeights.SemiBold, Palette.Sans);
            st.VerticalAlignment = VerticalAlignment.Center;
            chip.Child = st;
            g.Children.Add(chip);
            Grid.SetColumn(chip, 2);

            return row;
        }

        void RefreshThermalLog()
        {
            if (logThermalList == null) return;
            List<ThrottleEvent> evs = TelemetryLog.Events();
            long seq = evs.Count == 0 ? 0 : evs[0].At.Ticks;
            DateTime now = DateTime.Now;
            double peak = TelemetryLog.PeakToday(now);
            peakTempText.Text = double.IsNaN(peak) ? "\u2014" : Math.Round(peak).ToString("0", CultureInfo.InvariantCulture) + "\u00B0C";
            peakTempText.Foreground = Palette.B(double.IsNaN(peak) ? Palette.Dim : (peak >= 90 ? Palette.Danger : (peak >= 80 ? Palette.Amber : Palette.Ink)));

            if (logShownSeq != -1 && logShownCount == evs.Count && logShownSeq == seq) return;
            logShownCount = evs.Count;
            logShownSeq = seq;
            logThermalList.Children.Clear();

            if (evs.Count == 0)
            {
                TextBlock empty = Ui.Wrap(Ui.Txt("No thermal guard events yet. If the chip gets too hot, every engage and release lands here with the time and temperature.", 12, Palette.Muted, FontWeights.Normal, Palette.Sans));
                empty.Margin = new Thickness(0, 8, 0, 8);
                logThermalList.Children.Add(empty);
                return;
            }
            for (int i = 0; i < evs.Count; i++)
            {
                ThrottleEvent ev = evs[i];
                Grid row = new Grid();
                row.Margin = new Thickness(0, 0, 0, 5);
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                Border tick = new Border();
                tick.Width = 3;
                tick.Height = 12;
                tick.CornerRadius = new CornerRadius(1.5);
                tick.VerticalAlignment = VerticalAlignment.Center;
                tick.Background = Palette.B(ev.Kind == "released" ? Palette.Green : Palette.Amber);
                row.Children.Add(tick);

                TextBlock line = Ui.Txt(TelemetryLog.FormatEvent(ev, now), 12.5, ev.Kind == "released" ? Palette.Muted : Palette.Ink, FontWeights.Normal, Palette.Sans);
                line.Margin = new Thickness(9, 0, 0, 0);
                line.TextTrimming = TextTrimming.CharacterEllipsis;
                line.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(line);
                Grid.SetColumn(line, 1);
                logThermalList.Children.Add(row);
            }
        }

        void ClearOpenLog()
        {
            if (logsShowActivity)
            {
                int n = ActivityLog.Count;
                ActivityLog.Clear();
                ActivityLog.Record("Clear logs", ActivityLog.StatusOk, "Removed " + n + (n == 1 ? " entry" : " entries") + " from the activity log \u00B7 thermal events kept");
            }
            else
            {
                List<ThrottleEvent> evs = TelemetryLog.Events();
                int n = evs.Count;
                TelemetryLog.ClearEvents();
                logShownSeq = -1;
                logShownCount = -1;
                ActivityLog.Record("Clear thermal events", ActivityLog.StatusOk, "Removed " + n + (n == 1 ? " event" : " events") + " \u00B7 peak temperature kept");
            }
            RefreshLogsPage();
        }

        void ExportLogs()
        {
            SaveFileDialog dlg = new SaveFileDialog();
            dlg.Title = "Export logs";
            dlg.Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*";
            dlg.FileName = "Optimizer-logs-" + DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture) + ".txt";
            dlg.AddExtension = true;
            dlg.OverwritePrompt = true;
            dlg.RestoreDirectory = true;
            bool? ok = false;
            try { ok = dlg.ShowDialog(this); }
            catch (Exception ex)
            {
                engine.SetNotice("Could not open the save dialog \u2014 " + ex.Message);
                RefreshUi();
                return;
            }
            if (ok != true) return;
            try
            {
                File.WriteAllText(dlg.FileName, ActivityLog.ExportText(), new UTF8Encoding(false));
                ActivityLog.Record("Export logs", ActivityLog.StatusOk, dlg.FileName);
                engine.SetNotice("Logs exported \u00B7 " + Path.GetFileName(dlg.FileName));
            }
            catch (Exception ex)
            {
                ActivityLog.Record("Export logs", ActivityLog.StatusFailed, ex.Message);
                engine.SetNotice("Could not export logs \u2014 " + ex.Message);
            }
            RefreshUi();
        }

        void OpenReportsDialog()
        {
            ReportsDialog dlg = new ReportsDialog();
            dlg.Owner = this;
            dlg.ShowDialog();
            RefreshUi();
        }

        // ============================================================ settings page

        ToggleSwitch setAutostart, setAutoUpdate, setAnimations, setMinTray, setStartMin, setNotif;
        ToggleSwitch setRules, setHotkey;
        Border themeDarkTab, themeLightTab;
        TextBlock themeDarkText, themeLightText;
        Dropdown ruleBatteryDd, ruleAcDd, hotkeyActionDd;
        StackPanel windowList;
        GlassButton addWindowBtn;
        TextBlock ruleStatus, hotkeyMessage, intervalText, backupStatusText;
        Border keyBox;
        TextBlock keyText;
        readonly List<RuleWindowRow> ruleRows = new List<RuleWindowRow>();

        sealed class RuleWindowRow
        {
            public int Start, End;
            public string Preset = "";
            public TextBox StartBox, EndBox;
            public bool Valid = true;
        }

        ToggleSwitch MakeSwitch()
        {
            ToggleSwitch sw = new ToggleSwitch(42, 24, Palette.Accent, Palette.AccentDeep);
            sw.VerticalAlignment = VerticalAlignment.Center;
            return sw;
        }

        Grid SettingRow(string title, string sub, FrameworkElement right, double padX = 16, double padY = 12)
        {
            Grid g = new Grid();
            g.Margin = new Thickness(padX, padY, padX, padY);
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel l = new StackPanel();
            l.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(l);
            l.Children.Add(Ui.Txt(title, 13, Palette.Ink, FontWeights.Normal, Palette.Sans));
            if (!string.IsNullOrEmpty(sub))
            {
                TextBlock s = Ui.Wrap(Ui.Txt(sub, 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans));
                s.Margin = new Thickness(0, 2, 14, 0);
                l.Children.Add(s);
            }
            if (right != null)
            {
                right.VerticalAlignment = VerticalAlignment.Center;
                right.Margin = new Thickness(12, 0, 0, 0);
                g.Children.Add(right);
                Grid.SetColumn(right, 1);
            }
            return g;
        }

        UIElement BuildSettingsPage()
        {
            ScrollViewer sc = new ScrollViewer();
            sc.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sc.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            sc.Padding = new Thickness(0, 0, 6, 0);

            StackPanel page = new StackPanel();
            page.Margin = new Thickness(0, 0, 2, 8);
            sc.Content = page;

            // ---------------- Appearance
            page.Children.Add(SectionHead("Appearance", "Theme and motion for the Optimizer window."));
            GlassCard apCard = new GlassCard(0);
            page.Children.Add(apCard);
            StackPanel ap = new StackPanel();
            apCard.Child = ap;

            Border themeSeg = new Border();
            themeSeg.CornerRadius = new CornerRadius(6);
            themeSeg.Background = Palette.B(Palette.Well);
            themeSeg.BorderBrush = Palette.B(Palette.Line);
            themeSeg.BorderThickness = new Thickness(1);
            themeSeg.Padding = new Thickness(3);
            themeSeg.VerticalAlignment = VerticalAlignment.Center;
            StackPanel themeSegRow = new StackPanel();
            themeSegRow.Orientation = Orientation.Horizontal;
            themeSeg.Child = themeSegRow;
            themeDarkTab = MakeLogTab("Dark", out themeDarkText);
            themeDarkTab.MouseLeftButtonUp += delegate { SetTheme("dark"); };
            themeSegRow.Children.Add(themeDarkTab);
            themeLightTab = MakeLogTab("Light", out themeLightText);
            themeLightTab.Margin = new Thickness(2, 0, 0, 0);
            themeLightTab.MouseLeftButtonUp += delegate { SetTheme("light"); };
            themeSegRow.Children.Add(themeLightTab);
            ap.Children.Add(SettingRow("Theme", "Dark matches Windows 11 dark mode. Light uses the same layout on a pale canvas.", themeSeg));

            ap.Children.Add(Hairline(0));

            setAnimations = MakeSwitch();
            setAnimations.Toggled += delegate(bool on)
            {
                if (settingsLoading) return;
                settings.Animations = on;
                Theme.Animations = on;
                settings.Save();
                ActivityLog.Record("Appearance", ActivityLog.StatusOk, on ? "Animations on" : "Animations off");
                NotifySettingsChanged();
            };
            ap.Children.Add(SettingRow("Animations", "Subtle fades and sliding switches. Turn off if you prefer instant changes.", setAnimations));

            // ---------------- Startup & behaviour
            page.Children.Add(SectionHead("Startup & behaviour", "How Optimizer starts, closes and talks to you."));
            GlassCard beCard = new GlassCard(0);
            page.Children.Add(beCard);
            StackPanel be = new StackPanel();
            beCard.Child = be;

            setAutostart = MakeSwitch();
            setAutostart.Toggled += delegate(bool on)
            {
                if (settingsLoading) return;
                settings.Autostart = on;
                try { Program.ApplyAutostartSetting(on); } catch { }
                settings.Save();
                ActivityLog.Record("Start with Windows", ActivityLog.StatusOk, on ? "On" : "Off");
                NotifySettingsChanged();
            };
            be.Children.Add(SettingRow("Start with Windows", "Runs elevated and minimised to the tray when you sign in (Task Scheduler logon task \u2014 no UAC prompt).", setAutostart));
            be.Children.Add(Hairline(0));

            setStartMin = MakeSwitch();
            setStartMin.Toggled += delegate(bool on)
            {
                if (settingsLoading) return;
                settings.StartMinimized = on;
                settings.Save();
                ActivityLog.Record("Startup", ActivityLog.StatusOk, on ? "Start in the tray" : "Show the window at startup");
                NotifySettingsChanged();
            };
            be.Children.Add(SettingRow("Start minimised in the tray", "When Optimizer launches, stay in the tray and boost in the background. Open it from the tray icon.", setStartMin));
            be.Children.Add(Hairline(0));

            setMinTray = MakeSwitch();
            setMinTray.Toggled += delegate(bool on)
            {
                if (settingsLoading) return;
                settings.MinimizeToTray = on;
                settings.Save();
                ActivityLog.Record("Window", ActivityLog.StatusOk, on ? "Close hides to the tray" : "Close exits Optimizer");
                NotifySettingsChanged();
            };
            be.Children.Add(SettingRow("Minimise to tray instead of closing", "The X button hides the window and keeps boosting. Right-click the X or the tray icon to exit.", setMinTray));
            be.Children.Add(Hairline(0));

            setNotif = MakeSwitch();
            setNotif.Toggled += delegate(bool on)
            {
                if (settingsLoading) return;
                settings.Notifications = on;
                settings.Save();
                ActivityLog.Record("Notifications", ActivityLog.StatusOk, on ? "On" : "Off");
                NotifySettingsChanged();
            };
            be.Children.Add(SettingRow("Tray notifications", "Show a tray balloon when the Crash Guard steps in, a hotkey fires or a boost change is worth knowing.", setNotif));
            be.Children.Add(Hairline(0));

            setAutoUpdate = MakeSwitch();
            setAutoUpdate.Toggled += delegate(bool on)
            {
                if (settingsLoading) return;
                settings.AutoUpdate = on;
                settings.Save();
                if (on) UpdateService.CheckAndDownload(false);
                else UpdateService.Abandon();
                ActivityLog.Record("Auto-update", ActivityLog.StatusOk, on ? "On" : "Off");
                NotifySettingsChanged();
            };
            be.Children.Add(SettingRow("Auto-update", "Checks GitHub for new versions, downloads them in the background and installs them on exit or on demand.", setAutoUpdate));

            // ---------------- Performance: auto rules + hotkey
            page.Children.Add(SectionHead("Performance", "Presets that switch themselves, and one global hotkey."));
            GlassCard prCard = new GlassCard(0);
            page.Children.Add(prCard);
            StackPanel pr = new StackPanel();
            prCard.Child = pr;

            setRules = MakeSwitch();
            setRules.Toggled += delegate(bool on)
            {
                if (settingsLoading) return;
                settings.AutoRules = on;
                settings.Save();
                ActivityLog.Record("Auto rules", ActivityLog.StatusOk, on ? "On" : "Off");
                NotifySettingsChanged();
                RefreshRuleStatus();
            };
            pr.Children.Add(SettingRow("Auto rules", "Switch to a preset by itself: when the charger is plugged in or pulled out, and inside the time windows below. A manual preset click stays until the next rule change.", setRules));
            pr.Children.Add(Hairline(0));

            StackPanel rulesBody = new StackPanel();
            rulesBody.Margin = new Thickness(16, 12, 16, 14);
            pr.Children.Add(rulesBody);

            ruleBatteryDd = new Dropdown(190, 30);
            ruleBatteryDd.VerticalAlignment = VerticalAlignment.Center;
            ruleBatteryDd.Changed += delegate(string v)
            {
                if (settingsLoading) return;
                settings.RuleBattery = string.Equals(v, "No change", StringComparison.OrdinalIgnoreCase) ? "" : (v ?? "");
                RulesChanged();
            };
            rulesBody.Children.Add(SettingRow("On battery", "", ruleBatteryDd, 0, 3));

            ruleAcDd = new Dropdown(190, 30);
            ruleAcDd.VerticalAlignment = VerticalAlignment.Center;
            ruleAcDd.Changed += delegate(string v)
            {
                if (settingsLoading) return;
                settings.RuleAc = string.Equals(v, "No change", StringComparison.OrdinalIgnoreCase) ? "" : (v ?? "");
                RulesChanged();
            };
            rulesBody.Children.Add(SettingRow("On AC power", "", ruleAcDd, 0, 3));

            StackPanel winHead = new StackPanel();
            winHead.Margin = new Thickness(0, 12, 0, 7);
            rulesBody.Children.Add(winHead);
            winHead.Children.Add(Ui.Txt("Time windows", 12.5, Palette.Ink, FontWeights.Normal, Palette.Sans));
            TextBlock wh = Ui.Wrap(Ui.Txt("Daily, in 24-hour HH:mm. A window can cross midnight (23:00 \u2013 07:00). Windows beat the power-source choice while they run.", 11, Palette.Muted, FontWeights.Normal, Palette.Sans));
            wh.Margin = new Thickness(0, 2, 0, 0);
            winHead.Children.Add(wh);

            windowList = new StackPanel();
            rulesBody.Children.Add(windowList);

            addWindowBtn = new GlassButton("+ Add window", false, Palette.Accent, 30);
            addWindowBtn.HorizontalAlignment = HorizontalAlignment.Left;
            addWindowBtn.Margin = new Thickness(0, 2, 0, 8);
            addWindowBtn.Clicked += delegate { AddRuleWindow(); };
            rulesBody.Children.Add(addWindowBtn);

            ruleStatus = Ui.Wrap(Ui.Mono("", 10, Palette.Muted, FontWeights.Normal));
            ruleStatus.Margin = new Thickness(0, 2, 0, 0);
            rulesBody.Children.Add(ruleStatus);

            pr.Children.Add(Hairline(0));

            setHotkey = MakeSwitch();
            setHotkey.Toggled += delegate(bool on)
            {
                if (settingsLoading) return;
                capturingHotkey = false;
                settings.HotkeyEnabled = on;
                settings.Save();
                ActivityLog.Record("Hotkey", ActivityLog.StatusOk, on ? "On" : "Off");
                string status = NotifySettingsChanged();
                PaintHotkeyUi(status, true);
            };
            pr.Children.Add(SettingRow("One-key hotkey", "One key that works in any app, even in a game. Off by default. Keys that type text are refused so a hotkey can never steal letters from other apps.", setHotkey));

            pr.Children.Add(Hairline(0));
            StackPanel hk = new StackPanel();
            hk.Margin = new Thickness(16, 0, 16, 12);
            pr.Children.Add(hk);

            keyBox = new Border();
            keyBox.MinWidth = 170;
            keyBox.Height = 32;
            keyBox.CornerRadius = new CornerRadius(6);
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
                capturingHotkey = true;
                PaintKeyBox();
                try { Focus(); } catch { }
            };
            hk.Children.Add(SettingRow("Key", "Click, then press the key: F-keys, Pause, Scroll Lock, Print Screen, navigation or media keys. Esc cancels.", keyBox, 0, 8));

            hotkeyActionDd = new Dropdown(220, 30);
            hotkeyActionDd.VerticalAlignment = VerticalAlignment.Center;
            hotkeyActionDd.Changed += delegate(string v)
            {
                if (settingsLoading) return;
                string picked = settings.HotkeyAction;
                for (int i = 0; i < Hotkeys.Actions.Length; i++)
                    if (string.Equals(Hotkeys.ActionLabel(Hotkeys.Actions[i]), v, StringComparison.Ordinal)) { picked = Hotkeys.Actions[i]; break; }
                settings.HotkeyAction = Hotkeys.CleanAction(picked);
                settings.Save();
                ActivityLog.Record("Hotkey action", ActivityLog.StatusOk, Hotkeys.ActionLabel(settings.HotkeyAction));
                string status = NotifySettingsChanged();
                PaintHotkeyUi(status, false);
            };
            hk.Children.Add(SettingRow("What it does", "Pick the action the key runs. It ignores key-repeat when held and never fires while Optimizer's own window is in front.", hotkeyActionDd, 0, 8));

            hotkeyMessage = Ui.Wrap(Ui.Mono("", 10, Palette.Amber, FontWeights.Normal));
            hotkeyMessage.Margin = new Thickness(0, 2, 0, 2);
            hk.Children.Add(hotkeyMessage);

            // ---------------- Monitoring
            page.Children.Add(SectionHead("Monitoring", "How often the live charts read the sensors."));
            GlassCard moCard = new GlassCard(0);
            page.Children.Add(moCard);
            StackPanel mo = new StackPanel();
            moCard.Child = mo;

            Grid stepper = new Grid();
            stepper.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            stepper.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            stepper.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            stepper.VerticalAlignment = VerticalAlignment.Center;
            GlassButton minus = new GlassButton("\u2212", false, Palette.Accent, 28);
            minus.Width = 28;
            minus.Padding = new Thickness(0);
            minus.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(minus, "Read the sensors less often");
            minus.Clicked += delegate { StepInterval(-250); };
            stepper.Children.Add(minus);
            intervalText = Ui.Mono("", 12, Palette.Ink, FontWeights.SemiBold);
            intervalText.Width = 74;
            intervalText.TextAlignment = TextAlignment.Center;
            intervalText.HorizontalAlignment = HorizontalAlignment.Center;
            intervalText.VerticalAlignment = VerticalAlignment.Center;
            stepper.Children.Add(intervalText);
            Grid.SetColumn(intervalText, 1);
            GlassButton plus = new GlassButton("+", false, Palette.Accent, 28);
            plus.Width = 28;
            plus.Padding = new Thickness(0);
            plus.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(plus, "Read the sensors more often");
            plus.Clicked += delegate { StepInterval(250); };
            stepper.Children.Add(plus);
            Grid.SetColumn(plus, 2);
            mo.Children.Add(SettingRow("Telemetry refresh interval", "How often CPU, GPU, memory and temperature are sampled (0.5 to 5 seconds). Shorter is smoother and uses slightly more CPU.", stepper));

            // ---------------- Backup & import
            page.Children.Add(SectionHead("Backup & import", "Take your presets, app profiles and settings to another PC, or keep a copy before changing things."));
            GlassCard bkCard = new GlassCard(0);
            page.Children.Add(bkCard);
            StackPanel bkBody = new StackPanel();
            bkBody.Margin = new Thickness(16, 12, 16, 12);
            bkCard.Child = bkBody;

            TextBlock bkSub = Ui.Wrap(Ui.Txt("One file holds your preferences, custom presets and app profiles. Machine snapshots (original power plan, registry backups, throttle values) are never exported. Export as readable .json or .ini \u2014 import accepts either.", 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans));
            bkBody.Children.Add(bkSub);

            StackPanel bkRow = new StackPanel();
            bkRow.Orientation = Orientation.Horizontal;
            bkRow.Margin = new Thickness(0, 10, 0, 0);
            bkBody.Children.Add(bkRow);
            GlassButton exportJson = new GlassButton("Export .json", true, Palette.Accent, 32);
            exportJson.VerticalAlignment = VerticalAlignment.Center;
            exportJson.Clicked += delegate { ExportBackup(true); };
            bkRow.Children.Add(exportJson);
            GlassButton exportIni = new GlassButton("Export .ini", false, Palette.Accent, 32);
            exportIni.Margin = new Thickness(8, 0, 0, 0);
            exportIni.VerticalAlignment = VerticalAlignment.Center;
            exportIni.Clicked += delegate { ExportBackup(false); };
            bkRow.Children.Add(exportIni);
            GlassButton importBtn = new GlassButton("Import backup\u2026", false, Palette.Accent, 32);
            importBtn.Margin = new Thickness(8, 0, 0, 0);
            importBtn.VerticalAlignment = VerticalAlignment.Center;
            importBtn.Clicked += delegate { ImportBackup(); };
            bkRow.Children.Add(importBtn);

            backupStatusText = Ui.Wrap(Ui.Txt("", 11.5, Palette.Muted, FontWeights.Normal, Palette.Sans));
            backupStatusText.Margin = new Thickness(0, 9, 0, 0);
            backupStatusText.Visibility = Visibility.Collapsed;
            bkBody.Children.Add(backupStatusText);

            // ---------------- Reset
            page.Children.Add(SectionHead("Reset", "Put Windows back the way Optimizer found it."));
            GlassCard rsCard = new GlassCard(0);
            page.Children.Add(rsCard);
            GlassButton restore = new GlassButton("Restore Defaults", false, Palette.Accent, 32);
            restore.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(restore, "Restore the Windows settings Optimizer changed and turn boosting off");
            restore.Clicked += delegate { RestoreDefaultsAction(); };
            rsCard.Child = SettingRow("Restore Windows defaults", "Turns boosting off and writes back the original power plan, timer, Game Mode and throttling values saved before the first change.", restore);

            return sc;
        }

        // ---- appearance

        void PaintThemeTabs()
        {
            if (themeDarkTab == null) return;
            bool light = Theme.IsLight;
            themeDarkTab.Background = light ? Brushes.Transparent : Palette.B(Palette.Accent);
            themeDarkText.Foreground = Palette.B(light ? Palette.Muted : Colors.White);
            themeDarkText.FontWeight = light ? FontWeights.Normal : FontWeights.SemiBold;
            themeLightTab.Background = light ? Palette.B(Palette.Accent) : Brushes.Transparent;
            themeLightText.Foreground = Palette.B(light ? Colors.White : Palette.Muted);
            themeLightText.FontWeight = light ? FontWeights.SemiBold : FontWeights.Normal;
        }

        void SetTheme(string name)
        {
            if (settingsLoading) return;
            string clean = Settings.CleanTheme(name);
            if (string.Equals(Settings.CleanTheme(settings.Theme), clean, StringComparison.Ordinal)) return;
            Diag.Log("ui.SetTheme " + clean);
            settings.Theme = clean;
            settings.Save();
            Theme.Apply(clean);
            ActivityLog.Record("Theme", ActivityLog.StatusOk, clean == "light" ? "Light theme" : "Dark theme");
            RebuildUi();
        }

        // ---- monitoring interval

        void StepInterval(int delta)
        {
            int cur = Settings.ClampInterval(settings.TelemetryIntervalMs);
            int next = Settings.ClampInterval(cur + delta);
            if (next == cur) return;
            settings.TelemetryIntervalMs = next;
            settings.Save();
            ApplyTimerInterval();
            if (intervalText != null) intervalText.Text = next + " ms";
            ActivityLog.Record("Monitoring", ActivityLog.StatusOk, "Refresh interval " + next + " ms");
            NotifySettingsChanged();
        }

        // ---- auto rules

        static bool OnBatteryNow()
        {
            try { return System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Offline; }
            catch { return false; }
        }

        List<string> RulePresetLabels(string current)
        {
            List<string> items = new List<string>();
            items.Add("No change");
            foreach (Preset b in PresetStore.BuiltIns()) items.Add(b.Name);
            for (int i = 0; i < customPresets.Count; i++) items.Add(customPresets[i].Name);
            string cur = (current ?? "").Trim();
            if (cur.Length > 0 && !ListContainsIgnoreCase(items, cur)) items.Add(cur);
            return items;
        }

        string RulePresetLabel(string stored)
        {
            if (string.IsNullOrEmpty(stored)) return "No change";
            Preset p = AppProfileStore.Resolve(stored, customPresets);
            if (p != null && !p.Off) return p.Name;
            return stored;
        }

        List<string> WindowPresetChoices(string current)
        {
            List<string> items = new List<string>();
            foreach (Preset b in PresetStore.BuiltIns()) items.Add(b.Name);
            for (int i = 0; i < customPresets.Count; i++) items.Add(customPresets[i].Name);
            if (!string.IsNullOrEmpty(current) && !ListContainsIgnoreCase(items, current)) items.Add(current);
            return items;
        }

        string CanonicalWindowPreset(string stored)
        {
            Preset p = AppProfileStore.Resolve(stored, customPresets);
            if (p != null && !p.Off) return p.Name;
            List<Preset> builtIns = PresetStore.BuiltIns();
            return builtIns.Count > 0 ? builtIns[0].Name : (stored ?? "");
        }

        void RulesChanged()
        {
            settings.Save();
            autoRuleEvaluated = false;
            autoRuleKey = "";
            try { EvaluateAutoRules(); } catch { }
            RefreshRuleStatus();
            RefreshUi();
        }

        void RebuildRuleWindows()
        {
            if (windowList == null) return;
            bool was = settingsLoading;
            settingsLoading = true;
            try
            {
                windowList.Children.Clear();
                ruleRows.Clear();
                List<ScheduleWindow> list = AutoRules.ParseSchedule(settings.RuleSchedule);
                for (int i = 0; i < list.Count; i++) AddRuleWindowRow(list[i].Start, list[i].End, list[i].Preset);
                if (addWindowBtn != null)
                {
                    bool can = list.Count < AutoRules.MaxWindows;
                    addWindowBtn.IsEnabled = can;
                    addWindowBtn.Opacity = can ? 1.0 : 0.45;
                }
            }
            finally { settingsLoading = was; }
        }

        TextBox MakeTimeBox(string text)
        {
            TextBox tb = new TextBox();
            tb.Text = text;
            tb.Width = 58;
            tb.Height = 30;
            tb.MaxLength = 5;
            tb.FontFamily = Palette.Mono;
            tb.FontSize = 12;
            tb.Foreground = Palette.B(Palette.Ink);
            tb.CaretBrush = Palette.B(Palette.Accent);
            tb.Background = Palette.B(Palette.Well);
            tb.BorderBrush = Palette.B(Palette.Line);
            tb.BorderThickness = new Thickness(1);
            tb.TextAlignment = TextAlignment.Center;
            tb.Padding = new Thickness(0, 5, 0, 0);
            ToolTipService.SetToolTip(tb, "24-hour time, HH:mm");
            return tb;
        }

        void AddRuleWindowRow(int start, int end, string preset)
        {
            RuleWindowRow row = new RuleWindowRow();
            row.Start = start;
            row.End = end;
            row.Preset = CanonicalWindowPreset(preset);

            Grid g = new Grid();
            g.Margin = new Thickness(0, 0, 0, 6);
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.StartBox = MakeTimeBox(AutoRules.FormatTime(start));
            row.StartBox.TextChanged += delegate { if (!settingsLoading) OnRuleTimeEdited(row); };
            g.Children.Add(row.StartBox);

            TextBlock dash = Ui.Txt("\u2013", 12, Palette.Muted, FontWeights.Normal, Palette.Sans);
            dash.VerticalAlignment = VerticalAlignment.Center;
            dash.Margin = new Thickness(6, 0, 6, 0);
            g.Children.Add(dash);
            Grid.SetColumn(dash, 1);

            row.EndBox = MakeTimeBox(AutoRules.FormatTime(end));
            row.EndBox.TextChanged += delegate { if (!settingsLoading) OnRuleTimeEdited(row); };
            g.Children.Add(row.EndBox);
            Grid.SetColumn(row.EndBox, 2);

            Dropdown presetDd = new Dropdown(170, 30);
            presetDd.VerticalAlignment = VerticalAlignment.Center;
            presetDd.Margin = new Thickness(12, 0, 0, 0);
            presetDd.HorizontalAlignment = HorizontalAlignment.Left;
            presetDd.SetItems(WindowPresetChoices(row.Preset));
            presetDd.SetSelected(row.Preset, false);
            presetDd.Changed += delegate(string v)
            {
                if (settingsLoading) return;
                row.Preset = v ?? "";
                SaveRuleSchedule();
            };
            g.Children.Add(presetDd);
            Grid.SetColumn(presetDd, 3);

            GlassButton remove = new GlassButton("\u2715", false, Palette.Danger, 28);
            remove.Width = 28;
            remove.Padding = new Thickness(0);
            remove.Margin = new Thickness(8, 0, 0, 0);
            remove.VerticalAlignment = VerticalAlignment.Center;
            ToolTipService.SetToolTip(remove, "Remove this window");
            remove.Clicked += delegate
            {
                ruleRows.Remove(row);
                windowList.Children.Remove(g);
                SaveRuleSchedule();
                bool can = ruleRows.Count < AutoRules.MaxWindows;
                addWindowBtn.IsEnabled = can;
                addWindowBtn.Opacity = can ? 1.0 : 0.45;
            };
            g.Children.Add(remove);
            Grid.SetColumn(remove, 4);

            windowList.Children.Add(g);
            ruleRows.Add(row);
        }

        void OnRuleTimeEdited(RuleWindowRow row)
        {
            int start, end;
            bool okS = AutoRules.TryParseTime(row.StartBox.Text, out start);
            bool okE = AutoRules.TryParseTime(row.EndBox.Text, out end);
            bool ok = okS && okE && start != end;
            row.Valid = ok;
            row.StartBox.BorderBrush = Palette.B(ok ? Palette.Line : Palette.Danger);
            row.EndBox.BorderBrush = Palette.B(ok ? Palette.Line : Palette.Danger);
            if (okS) row.Start = start;
            if (okE) row.End = end;
            SaveRuleSchedule();
        }

        void SaveRuleSchedule()
        {
            if (settingsLoading) return;
            List<ScheduleWindow> list = new List<ScheduleWindow>();
            for (int i = 0; i < ruleRows.Count; i++)
            {
                RuleWindowRow r = ruleRows[i];
                if (!r.Valid) continue;
                ScheduleWindow w = new ScheduleWindow();
                w.Start = r.Start;
                w.End = r.End;
                w.Preset = r.Preset;
                list.Add(w);
            }
            string next = AutoRules.FormatSchedule(list);
            if (!string.Equals(next, settings.RuleSchedule, StringComparison.Ordinal))
            {
                settings.RuleSchedule = next;
                RulesChanged();
            }
        }

        void AddRuleWindow()
        {
            if (settingsLoading) return;
            List<ScheduleWindow> list = AutoRules.ParseSchedule(settings.RuleSchedule);
            if (list.Count >= AutoRules.MaxWindows) return;
            ScheduleWindow w = new ScheduleWindow();
            int startMin = 22 * 60;
            if (list.Count > 0) startMin = list[list.Count - 1].End;
            w.Start = startMin;
            w.End = (startMin + 8 * 60) % 1440;
            if (w.End == w.Start) w.End = (w.Start + 60) % 1440;
            List<Preset> builtIns = PresetStore.BuiltIns();
            w.Preset = builtIns.Count > 0 ? builtIns[0].Name : "Balanced";
            list.Add(w);
            settings.RuleSchedule = AutoRules.FormatSchedule(list);
            settings.Save();
            RebuildRuleWindows();
            RulesChanged();
        }

        void RefreshRuleStatus()
        {
            if (ruleStatus == null) return;
            if (!settings.AutoRules)
            {
                ruleStatus.Text = "Auto rules are off \u2014 nothing is switched for you";
                ruleStatus.Foreground = Palette.B(Palette.Dim);
                return;
            }
            bool onBattery = OnBatteryNow();
            string reason;
            string name = AutoRules.ActivePreset(settings, onBattery, DateTime.Now, out reason);
            if (string.IsNullOrEmpty(name))
            {
                ruleStatus.Text = "Active now \u00B7 No rule matches \u2014 your current setup stays";
                ruleStatus.Foreground = Palette.B(Palette.Muted);
                return;
            }
            Preset p = AppProfileStore.Resolve(name, customPresets);
            if (p == null)
            {
                ruleStatus.Text = "Active now \u00B7 " + AutoRules.Describe(reason, name) + " \u2014 preset not found";
                ruleStatus.Foreground = Palette.B(Palette.Amber);
                return;
            }
            ruleStatus.Text = "Active now \u00B7 " + AutoRules.Describe(reason, p.Name);
            ruleStatus.Foreground = Palette.B(Palette.Green);
        }

        // ---- hotkey

        void PaintKeyBox()
        {
            if (keyBox == null) return;
            if (capturingHotkey)
            {
                keyText.Text = "Press a key\u2026";
                keyText.Foreground = Palette.B(Palette.Accent);
                keyBox.BorderBrush = Palette.B(Palette.Accent);
                keyBox.Background = Palette.A(Palette.Accent, 0.10);
                return;
            }
            keyBox.BorderBrush = Palette.B(Palette.Line);
            keyBox.Background = Palette.B(Palette.Well);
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
            ToolTipService.SetToolTip(keyBox, "Click, then press a single key");
        }

        void PaintHotkeyUi(string status, bool animate)
        {
            if (setHotkey == null) return;
            SyncSwitch(setHotkey, settings.HotkeyEnabled, animate);
            if (hotkeyActionDd != null) hotkeyActionDd.SetSelected(Hotkeys.ActionLabel(settings.HotkeyAction), false);
            PaintKeyBox();
            string msg = status ?? "";
            Color col = Palette.Amber;
            if (msg.Length == 0)
            {
                if (settings.HotkeyEnabled)
                {
                    msg = "Hotkey on \u00B7 " + Hotkeys.Summary(settings.HotkeyKey, settings.HotkeyAction);
                    col = Palette.Green;
                }
                else
                {
                    msg = "Hotkey off";
                    col = Palette.Dim;
                }
            }
            if (hotkeyMessage != null)
            {
                hotkeyMessage.Text = msg;
                hotkeyMessage.Foreground = Palette.B(col);
            }
        }

        void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            if (!capturingHotkey) return;
            e.Handled = true;
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape)
            {
                capturingHotkey = false;
                PaintKeyBox();
                return;
            }
            int vk = KeyInterop.VirtualKeyFromKey(key);
            if (vk <= 0) return;
            bool modifier = vk == 0x10 || vk == 0x11 || vk == 0x12 || vk == 0x5B || vk == 0x5C
                || vk == 0xA0 || vk == 0xA1 || vk == 0xA2 || vk == 0xA3 || vk == 0xA4 || vk == 0xA5;
            if (modifier)
            {
                // still waiting for the actual key: tell the user and stay in capture mode
                if (hotkeyMessage != null)
                {
                    hotkeyMessage.Text = "Hold nothing \u2014 just press the single key you want.";
                    hotkeyMessage.Foreground = Palette.B(Palette.Muted);
                }
                return;
            }
            string why = Hotkeys.RejectReason(vk);
            if (why.Length > 0)
            {
                capturingHotkey = false;
                if (hotkeyMessage != null)
                {
                    hotkeyMessage.Text = why;
                    hotkeyMessage.Foreground = Palette.B(Palette.Amber);
                }
                PaintKeyBox();
                return;
            }
            capturingHotkey = false;
            settings.HotkeyKey = vk;
            settings.HotkeyEnabled = true;
            settings.Save();
            ActivityLog.Record("Hotkey", ActivityLog.StatusOk, Hotkeys.Summary(settings.HotkeyKey, settings.HotkeyAction));
            string status = NotifySettingsChanged();
            PaintHotkeyUi(status, false);
        }

        // ---- backup & import

        void SetBackupStatus(string msg, Color c)
        {
            backupStatus = msg ?? "";
            backupStatusColor = c;
            if (backupStatusText == null) return;
            backupStatusText.Text = backupStatus;
            backupStatusText.Foreground = Palette.B(backupStatusColor);
            backupStatusText.Visibility = string.IsNullOrEmpty(backupStatus) ? Visibility.Collapsed : Visibility.Visible;
        }

        void ExportBackup(bool json)
        {
            SaveFileDialog dlg = new SaveFileDialog();
            dlg.Title = json ? "Export backup (JSON)" : "Export backup (INI)";
            dlg.Filter = json ? "JSON files (*.json)|*.json|All files (*.*)|*.*" : "INI files (*.ini)|*.ini|All files (*.*)|*.*";
            string stamp = DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            dlg.FileName = "Optimizer-backup-" + stamp + (json ? ".json" : ".ini");
            dlg.DefaultExt = json ? "json" : "ini";
            dlg.AddExtension = true;
            dlg.OverwritePrompt = true;
            dlg.RestoreDirectory = true;
            bool? ok = false;
            try { ok = dlg.ShowDialog(this); }
            catch (Exception ex)
            {
                SetBackupStatus("Could not open the save dialog \u2014 " + ex.Message, Palette.Amber);
                return;
            }
            if (ok != true) return;
            try
            {
                List<AppProfile> profiles = engine.GetProfiles();
                string text = json
                    ? BackupService.ExportJson(settings, customPresets, profiles)
                    : BackupService.ExportIni(settings, customPresets, profiles);
                File.WriteAllText(dlg.FileName, text, new UTF8Encoding(false));
                string name = Path.GetFileName(dlg.FileName);
                ActivityLog.Record("Export backup", ActivityLog.StatusOk, name);
                SetBackupStatus("Backup saved \u00B7 " + name, Palette.Green);
                engine.SetNotice("Backup saved \u00B7 " + name);
            }
            catch (Exception ex)
            {
                ActivityLog.Record("Export backup", ActivityLog.StatusFailed, ex.Message);
                SetBackupStatus("Export failed \u2014 " + ex.Message, Palette.Danger);
                engine.SetNotice("Could not export backup \u2014 " + ex.Message);
            }
            RefreshUi();
        }

        void ImportBackup()
        {
            OpenFileDialog dlg = new OpenFileDialog();
            dlg.Title = "Import backup";
            dlg.Filter = "Optimizer backups (*.json;*.ini)|*.json;*.ini|JSON files (*.json)|*.json|INI files (*.ini)|*.ini|All files (*.*)|*.*";
            dlg.CheckFileExists = true;
            dlg.Multiselect = false;
            dlg.RestoreDirectory = true;
            bool? ok = false;
            try { ok = dlg.ShowDialog(this); }
            catch (Exception ex)
            {
                SetBackupStatus("Could not open the file picker \u2014 " + ex.Message, Palette.Amber);
                return;
            }
            if (ok != true) return;

            string fileName = Path.GetFileName(dlg.FileName);
            string text;
            try { text = File.ReadAllText(dlg.FileName, Encoding.UTF8); }
            catch (Exception ex)
            {
                ActivityLog.Record("Import backup", ActivityLog.StatusFailed, ex.Message);
                SetBackupStatus("Could not read the file \u2014 " + ex.Message, Palette.Danger);
                return;
            }

            BackupData data;
            string error;
            bool okImport;
            try { okImport = BackupService.Import(text, out data, out error); }
            catch (Exception ex) { okImport = false; data = null; error = ex.Message; }
            if (!okImport || data == null)
            {
                string why = string.IsNullOrEmpty(error) ? "unrecognised backup file" : error;
                ActivityLog.Record("Import backup", ActivityLog.StatusFailed, why);
                SetBackupStatus("Import failed \u2014 " + why, Palette.Danger);
                engine.SetNotice("Import failed \u2014 " + why);
                RefreshUi();
                return;
            }

            string oldTheme = Settings.CleanTheme(settings.Theme);
            Diag.Log("ui.ImportBackup applying");
            BackupService.CopyPreferences(data.Settings, settings);
            customPresets.Clear();
            if (data.Presets != null) customPresets.AddRange(data.Presets);
            PresetStore.SaveCustom(customPresets);
            if (data.Profiles != null) engine.SetProfiles(data.Profiles);
            settings.Save();
            Theme.Apply(settings.Theme);
            Theme.Animations = settings.Animations;
            try { Program.ApplyAutostartSetting(settings.Autostart); } catch { }
            try { engine.RefreshAfterSettingsChange(); } catch { }
            try { if (settings.AutoUpdate) UpdateService.CheckAndDownload(false); else UpdateService.Abandon(); } catch { }
            selectedPresetName = null;
            selectedPresetKey = null;

            string notice = "Backup imported \u00B7 " + fileName;
            ActivityLog.Record("Import backup", ActivityLog.StatusOk, fileName);
            engine.SetNotice(notice);
            SetBackupStatus(notice, Palette.Green);
            NotifySettingsChanged();
            if (!string.Equals(oldTheme, Settings.CleanTheme(settings.Theme), StringComparison.Ordinal))
            {
                RebuildUi();
                SetBackupStatus(notice, Palette.Green);
            }
            else
            {
                RefreshSettingsUi();
                RefreshUi();
            }
        }

        // ---- settings refresh

        void RefreshSettingsUi()
        {
            if (setAutostart == null) return;
            bool was = settingsLoading;
            settingsLoading = true;
            try
            {
                SyncSwitch(setAutostart, settings.Autostart, false);
                SyncSwitch(setAutoUpdate, settings.AutoUpdate, false);
                SyncSwitch(setAnimations, settings.Animations, false);
                SyncSwitch(setMinTray, settings.MinimizeToTray, false);
                SyncSwitch(setStartMin, settings.StartMinimized, false);
                SyncSwitch(setNotif, settings.Notifications, false);
                SyncSwitch(setRules, settings.AutoRules, false);
                SyncSwitch(setHotkey, settings.HotkeyEnabled, false);
                PaintThemeTabs();

                ruleBatteryDd.SetItems(RulePresetLabels(settings.RuleBattery));
                ruleBatteryDd.SetSelected(RulePresetLabel(settings.RuleBattery), false);
                ruleAcDd.SetItems(RulePresetLabels(settings.RuleAc));
                ruleAcDd.SetSelected(RulePresetLabel(settings.RuleAc), false);
                RebuildRuleWindows();

                List<string> actLabels = new List<string>();
                for (int i = 0; i < Hotkeys.Actions.Length; i++) actLabels.Add(Hotkeys.ActionLabel(Hotkeys.Actions[i]));
                hotkeyActionDd.SetItems(actLabels);
                hotkeyActionDd.SetSelected(Hotkeys.ActionLabel(settings.HotkeyAction), false);
                PaintHotkeyUi("", false);

                if (intervalText != null) intervalText.Text = Settings.ClampInterval(settings.TelemetryIntervalMs) + " ms";
                SetBackupStatus(backupStatus, backupStatusColor);
                RefreshRuleStatus();
            }
            finally { settingsLoading = was; }
        }

        void RefreshSettingsLive(BoostState st)
        {
            if (setAutostart == null) return;
            bool animate = !firstRefresh;
            SyncSwitch(setAutostart, settings.Autostart, animate);
            SyncSwitch(setAutoUpdate, settings.AutoUpdate, animate);
            SyncSwitch(setAnimations, settings.Animations, animate);
            SyncSwitch(setMinTray, settings.MinimizeToTray, animate);
            SyncSwitch(setStartMin, settings.StartMinimized, animate);
            SyncSwitch(setNotif, settings.Notifications, animate);
            SyncSwitch(setRules, settings.AutoRules, animate);
            SyncSwitch(setHotkey, settings.HotkeyEnabled, animate);
            PaintThemeTabs();
            if (intervalText != null) intervalText.Text = Settings.ClampInterval(settings.TelemetryIntervalMs) + " ms";
            RefreshRuleStatus();
        }
    }
}
