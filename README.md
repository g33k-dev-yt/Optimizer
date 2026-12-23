# Optimizer

A tiny, good-looking Windows 11 performance booster for **games and creative apps**.
One ~425 KB `Optimizer.exe` — no installer, no runtime to download, no telemetry, no accounts.
The only network traffic is the automatic update check against GitHub Releases (see [Auto-update](#auto-update)).

![Optimizer with the preset bar](docs/screenshot-safe.png)

## What it does

Pick a profile with the **Safe / Turbo** switch. Everything is reversible: Optimizer snapshots the
original Windows values before touching anything and puts them back when you pause it, restore
defaults, or exit.

| Tweak | Safe | Turbo |
|---|---|---|
| Power plan | Balanced (or High performance if present) | Ultimate Performance if available, otherwise High performance / your own high-performance plan |
| Foreground app priority | Above normal, follows whichever app is in front | High, follows the foreground app |
| System timer resolution | Default | 1.0 ms (smoother frame pacing / lower input latency) |
| Game Mode | On | On |
| Game DVR background capture | Off | Off |
| Thermal guard | Armed (throttles at 88 °C, resumes at 80 °C) | Armed (same) |

- **Foreground boost** only raises the app you are actually using; when you switch to another
  window the previous app is put back to Normal priority. Optimizer runs elevated, so even
  administrator apps can be boosted (Windows blocks a priority change only from a lower-privileged
  process — in that rare case the UI shows "ELEVATED APP").
- **Thermal guard** reads the CPU temperature (hardware-monitor WMI namespaces if installed, else
  the ACPI thermal zone) and temporarily caps the CPU at **92 % (AC) / 88 % (DC)**, restoring the
  exact original value once it cools down. If the firmware exposes no sensor it falls back to a
  **load guard**: after 45 s at ≥ 97 % CPU in Turbo it applies the same cap until load drops below
  78 %. Status is shown live in the Thermal guard card.
- **Temporary files / telemetry**: none. Settings live in `%APPDATA%\Optimizer\settings.ini`.
  The only network access is the update check (`api.github.com`, see [Auto-update](#auto-update)); it
  never sends any personal data and can be switched off with **Auto-update** in the **Settings** dialog.

## Presets

The bar under the title holds ready-made presets plus your own. Clicking a chip applies the whole
bundle in one step (and switches boosting on); the active chip lights up in the current accent
colour. If you change an option by hand, the chip turns off until the settings match a preset again.

| Built-in | Mode | Thermal guard | Game Mode + DVR off | Foreground boost |
|---|---|---|---|---|
| **Everyday** | Safe | on, 88 °C | on | on |
| **Gaming** | Turbo | on, 88 °C | on | on |
| **Creative** | Turbo | on, 90 °C | off | on |
| **Quiet** | Safe | on, 78 °C | off | off |

**Your own presets**

- Click **+ New preset** at the end of the bar.
- Name it (up to 24 characters), pick Safe or Turbo, toggle Thermal guard, Game Mode + DVR,
  Foreground priority boost, and set the throttle temperature with the **− / +** stepper (70–95 °C).
- **Save preset** (or Enter) saves it, applies it immediately and adds a chip with a small **✕**.
- **Right-click** a custom chip to edit it; click its **✕** to delete it (the applied settings stay
  as they are). Built-in chips cannot be edited or removed.
- Names must be unique (case-insensitive) and can't reuse a built-in name; up to 12 custom presets.
- Custom presets are stored in `%APPDATA%\Optimizer\presets.ini` and survive restarts. A corrupt or
  hand-edited file is salvaged entry by entry; bad limits are clamped to 70–95 °C.

![New preset dialog](docs/screenshot-new-preset.png)

## App profiles

Profiles let Optimizer follow what you are doing: pick an app and a preset, and whenever that app is in
front Optimizer applies the preset; when you switch to something else, your previous setup comes back.

- Click **App profiles** at the end of the preset bar to open the manager.
- Pick the app: **Running apps ▾** opens the list of apps that are open right now (name, window title
  and memory); click a row to select it. For an app that is not running, **Browse…** opens the standard
  File Explorer dialog and you choose its `.exe` (a `.lnk` shortcut works too). Then choose a preset
  chip and press **Add profile**. The exe name is stored without `.exe` (`cs2`, `obs64`),
  case-insensitively. Rules are saved the moment you add or remove one, so **Done** only closes the
  dialog.
- A profile only acts while boosting is on and the crash guard is not active. While a profile is in
  charge the status chip under the mode switch reads **PROFILE · GAMING** (and a notice names the app).
- Manual changes you make while a profile is active are remembered as your new "normal" setup, so
  switching away restores what you last chose — not the setup from before the profile ran.
- A rule whose preset was deleted stays in the list but stays dormant until you point it at an
  existing preset. Removing the rule that is currently active restores your normal setup immediately.
- Up to 24 rules, stored in `%APPDATA%\Optimizer\profiles.ini` (`[profile]` blocks with `Process=`
  and `Preset=`).

![App profiles dialog](docs/screenshot-profiles.png)

## Auto rules, hotkey & Settings

Click **Settings** in the footer to open one dialog that holds every option: **Start with Windows**,
**Auto-update**, **Crash guard**, the **auto rules** and the **one-key hotkey**. Changes are saved the
moment you flip a switch or pick a value; **Esc** or the ✕ closes the dialog.

**Auto rules** (off by default)

- Turn on **Follow power source and time** and Optimizer switches presets by itself: a preset when
  the charger is plugged or pulled out (**On battery** / **On AC power** pickers), plus daily
  **time windows** such as `18:00 - 23:00 · Gaming` or `23:00 - 07:00 · Quiet`. Up to 10
  windows; a window may cross midnight. **+ Add window** adds another row, the ✕ removes it.
- A time window beats the power-source rule while it is running. A rule only acts when its result
  changes (or the chosen preset is not the active one yet), so you can still flip **Safe / Turbo**
  by hand afterwards — a manual pick stays until the next rule change.
- Set a picker to **No change** to ignore that rule. Rules wait while the crash guard is protecting
  the PC and never interrupt an app profile.
- When a rule fires, the card shows a notice like **Auto rule · On battery → Quiet**.
- Stored in `settings.ini` (`AutoRules`, `RuleBattery`, `RuleAc`, `RuleSchedule`,
  `HotkeyEnabled`, `HotkeyKey`, `HotkeyAction`).

**One-key hotkey** (off by default)

- Flip **Enable the hotkey** and pick what the key does: **Toggle boost on / off**, **Show / hide
  Optimizer** or **Next preset**. Then click **Auto — pick one for me** (Optimizer registers the
  first free key from Pause, Scroll Lock, F9, F10, F8, F7, F6) or click the key button and press
  your own key.
- Keys are checked before they are accepted. Function keys, Pause, Esc, Print Screen, Insert,
  Delete, PgUp/PgDn/End/Home, arrows, Scroll Lock, numpad operators and media/browser keys are
  allowed; keys that type text, Caps Lock / Num Lock, mouse buttons and modifier-only keys are
  refused with a plain explanation, so a hotkey can never steal letters from other apps. **Esc**
  cancels a capture.
- If another app already owns the key, Optimizer says so and switches the hotkey back off instead of
  registering something that would not work.
- Holding the key down does not repeat it, and the hotkey is ignored while one of Optimizer's own
  windows or dialogs is in front.

![Settings dialog](docs/screenshot-settings.png)

![Settings dialog — auto rules and hotkey](docs/screenshot-hotkey.png)

## Crash guard

The crash guard watches the PC while Optimizer runs and, if the machine looks about to freeze or
blue-screen, it deliberately lowers performance to protect the hardware and writes a report you can
hand to a repair shop. It is on by default (toggle **Crash guard** in the Boost profile card) and
only reacts to sustained, extreme readings.

- **What counts as a crash risk** — every second Optimizer scores CPU load, memory pressure, commit
  charge and CPU temperature. A single extreme value scores high, but the guard engages only when the
  risk stays at **60+ for 3 readings in a row**, or immediately at **102 °C**, under **120 MB free
  RAM** (≥ 96 % used), or a near-full commit charge (≥ 98 % with RAM ≥ 95 %). Normal load and
  short spikes never trigger it.
- **What it does on trigger** — ends the active app profile, stops boosting, releases the 1 ms timer
  and any thermal throttle, restores the original power plan and Windows game settings, caps the CPU
  at **65 % on AC / 60 % on battery** (`PROCTHROTTLEMAX`, original values remembered in
  `settings.ini`), lowers up to 40 memory-hungry background processes to Below Normal priority, and
  writes the report before trying anything else.
- **While active** the status pill reads **CRASH GUARD · PROTECTING**, the crash guard row shows
  **ACTIVE · risk N**, and the footer button shows **Crash reports · N**. Boosting is paused; once
  the readings stay calm for 8 ticks in a row the guard releases itself, lifts the CPU cap, and
  boosting resumes.
- **If Optimizer is closed or killed while the cap is on**, the next launch lifts the cap from the
  values saved in `settings.ini` — the limit never stays behind by accident. Turning the guard off
  in the UI lifts an active cap immediately.
- **The report** is written to
  `%APPDATA%\Optimizer\crashguard\incident-<yyyyMMdd-HHmmss>\` as a readable A4 PDF
  (`report.pdf`, ~3 pages) plus `log.txt` (second-by-second readings and actions) and `summary.txt`:
  what happened and why, what Optimizer changed, PC hardware/Windows details, health readings with
  a graph, the busiest processes, recent System event-log errors/warnings (24 h) and notes for the
  repair shop. The newest 15 incidents are kept; older ones are pruned. The footer's **Crash reports**
  button lists them with **Open PDF** / **Folder** buttons.
- **Unhandled errors** are appended to `%APPDATA%\Optimizer\logs\exceptions.log` (rotated to `.old`
  past 512 KB) so a crash in Optimizer itself leaves a trace.

## Auto-update

Optimizer keeps itself current. A few seconds after launch (and then every 6 hours) it asks GitHub
Releases for the latest version, compares it with the version built into the exe (`v1.6.0` next to
the logo), and if a newer one exists it downloads `Optimizer.exe` into
`%APPDATA%\Optimizer\update\` in the background.

- The title-bar pill shows progress: **DOWNLOADING v1.6.0 · 42%** → **UPDATE v1.6.0 READY** with a
  **Restart & update** button. Clicking it restarts Optimizer on the new version right away.
- You can ignore it: a downloaded update is installed **silently when you exit** (via ✕ or the tray
  menu) and the new version is used the next time Optimizer starts. A tray notification appears once
  when an update becomes ready, and the tray tooltip shows `· update 1.6.0 ready`.
- **What's new panel**: click the update pill (or the **WHAT'S NEW** link on it) to open a small panel under the pill with the release notes from the GitHub release and three choices: **Restart & update**, **Remind me later** and **Skip this version**. **Remind me later** hides the pill and the tray tip for 24 hours; the downloaded update stays on disk but is *not* installed when you exit. **Skip this version** deletes the staged download and stops automatic checks from offering that release again (a newer release is offered as usual). Checking by hand (clicking the version label or tray · Check for updates) clears a skip and ends a snooze, so the release is offered again. Both choices are saved in `settings.ini` (`SkipUpdateVersion`, `SnoozeUntilTicks`).
- **Update history**: right-click the version label, use the tray menu · **Update history**, or the **UPDATE HISTORY** link in the What's new panel. The dialog lists every version Optimizer installed over the exe, with the date and the version it replaced (`%APPDATA%\Optimizer\update-history.ini`, newest first, last 20 installs). The notes and release page are kept in `update\pending.ini`, so the What's new panel still has them after a restart before the update is installed.
- Every download is verified before it is accepted: SHA-256 checksum against the release's
  `Optimizer.exe.sha256` asset (when present), the exe must report product name `Optimizer` and a
  file version at least as new as the release tag. Anything else is discarded and never run.
- Click the version label (`v1.6.0`) or tray menu → **Check for updates** to check manually; the
  pill briefly shows **UP TO DATE** or **UPDATE CHECK FAILED** (network down, no release published
  yet), and hovering the pill repeats the status message.
- Switch **Auto-update** off in **Settings** to stop automatic checks entirely: an in-flight download
  is aborted, a downloaded update is deleted and the pill disappears (manual checks still work); the
  setting is saved in `settings.ini` (`AutoUpdate`). Switching it back on checks immediately.
- Leftovers are cleaned up: on every launch a staged update that is missing its `pending.ini`, is not
  newer than the running exe or is not an `Optimizer` build is deleted, as is the staged file once
  the new version is installed.
- The swap itself is done by the new exe in a tiny helper mode: `Optimizer.exe --apply-update <pid>
  "<path to Optimizer.exe>" [--relaunch]` waits for the old process to exit, copies itself over the
  target (with retries) and optionally launches it. The helper is started by Optimizer, so it
  inherits admin rights and causes no extra UAC prompt.

![What's new panel under the update pill](docs/screenshot-update-panel.png)

![Update history dialog](docs/screenshot-update-history.png)

### Publishing a new version

One command does everything (bump, build, checksum, commit, tag, push, GitHub release):

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\release.ps1 -Version 1.6.0 -Notes "What's new in 1.6.0"
```

It needs `gh` logged in (`gh auth status`), `git`, and push access to `g33k-dev-yt/Optimizer`.
Running copies pick the release up within 6 hours (or immediately via the version label / tray →
Check for updates), download it, and install it on next exit or via **Restart & update**.

Manual equivalent:

1. Bump the version in `src\AssemblyInfo.cs` (`AssemblyVersion` / `AssemblyFileVersion` /
   `AssemblyInformationalVersion`, e.g. `1.6.0`).
2. Build: `powershell -ExecutionPolicy Bypass -File .\build.ps1` → `Optimizer.exe`.
3. Create the checksum file: `(Get-FileHash .\Optimizer.exe -Algorithm SHA256).Hash.ToLower() + "  Optimizer.exe" | Set-Content Optimizer.exe.sha256 -NoNewline -Encoding ascii`.
4. Publish a GitHub release on `g33k-dev-yt/Optimizer` with tag `v1.6.0` and upload **both**
   `Optimizer.exe` and `Optimizer.exe.sha256` as release assets (e.g. `gh release create v1.6.0
   .\Optimizer.exe .\Optimizer.exe.sha256 --repo g33k-dev-yt/Optimizer --title "Optimizer 1.6.0"`).

The feed is `https://api.github.com/repos/g33k-dev-yt/Optimizer/releases/latest`; the updater looks
for assets literally named `Optimizer.exe` and `Optimizer.exe.sha256`. Set the environment variable
`OPTIMIZER_UPDATE_URL` to point a test build at a different feed URL.

## Behaviour

- **Always runs as administrator** — `Optimizer.exe` requests admin rights (`requireAdministrator` in
  `app.manifest`), so Windows shows a UAC prompt every time you launch it (your account needs to be an
  administrator). Running elevated is what gives Optimizer the real CPU temperature sensor, the
  Ultimate Performance power plan and the ability to boost elevated apps too.
- **Starts with Windows** — toggle in **Settings**. Autostart is a Task Scheduler logon task named
  `Optimizer` with the highest run level (`Optimizer.exe --autostart`), so it starts elevated and
  minimised to the tray **without** a UAC prompt at logon; a Run-key entry cannot do that for an admin
  app. Switching the toggle off deletes the task.
- **Lives in the tray** — the title-bar **–** button and a left click on **✕** hide the window to the tray and boosting
  continues; double-click the tray icon (or the hotkey, if set to **Show / hide Optimizer**) to reopen,
  right-click the tray icon for quick actions (Boost on/off, Safe/Turbo, Restore Windows defaults,
  Check for updates, Update history, Exit). **Right-click the ✕** button for a small menu:
  **Exit Optimizer** quits completely (restoring your Windows settings), **Hide to the tray** does
  the same as a left click. A left click on **✕** never exits — it only hides.
- **Auto rules** — optional, off by default, in **Settings**: follow the power source (Safe on
  battery, Turbo on AC) and daily time windows; the card shows the rule that last fired.
- **One-key hotkey** — optional, off by default, in **Settings**: a single global key that
  toggles boost, shows/hides the window or moves to the next preset. Safe keys only.
- **Single instance** — launching `Optimizer.exe` again just brings the existing window to the front.
- **Exit restores everything** — power plan, CPU limits, registry tweaks and priorities go back
  to their original values. If the process is ever killed, the saved snapshot is used to clean
  up on the next launch.

## Using it

1. Double-click `Optimizer.exe` and accept the UAC prompt (it always runs as administrator).
2. Flip the big **Safe / Turbo** switch.
3. Leave it running — it sits in the tray and starts with Windows.

To exit completely: **right-click** the **✕** in the window's title bar → **Exit Optimizer**, or
right-click the tray icon → **Exit Optimizer**. A normal left click on **✕** only hides the
window to the tray (a hint at the bottom right of the footer reminds you: `right-click ✕ to exit`).

To tune it: click **Settings** in the footer for Start with Windows, Auto-update, Crash guard, auto
rules and the hotkey.

## Building from source

Requirements: Windows 10/11 with the built-in .NET Framework 4.x compiler (`csc.exe`).
No Visual Studio, SDK or NuGet needed.

```powershell
cd Optimizer
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

- `-NoIcon` skips icon generation, `-OutFile <path>` builds somewhere else
  (useful while an instance is running and `Optimizer.exe` is locked — exit the tray app first).
- `tools\make-icon.ps1` regenerates `assets\icon.ico` (multi-size: 16–128 DIB, 256 PNG).
- Sources are C# 5-compatible (works with the .NET Framework 4.x `csc`); UI is WPF built in code,
  no XAML and no designer.

### Self-test

The engine has a headless end-to-end test that applies every tweak, verifies the result and
restores the machine using an isolated temporary settings file:

```powershell
.\Optimizer.exe --selftest "$env:TEMP\optimizer-selftest.log"
Get-Content "$env:TEMP\optimizer-selftest.log"   # ends with "RESULT: ALL PASS"
```

The exe always requests admin rights, so accept the UAC prompt (or run from an elevated terminal);
when elevated it also checks that the autostart logon task can be created and removed.

It checks: plan detection, Safe/Turbo plan switching, 1 ms timer, Game Mode/DVR registry writes,
hot→throttle (AC 92 / DC 88)→cool→restore of `PROCTHROTTLEMAX`, crash recovery, restore-defaults,
settings round-trip, corrupt-settings tolerance, foreground boost tick, the preset system (custom
preset save/load round-trip, name cleaning, duplicate-name rules, limit clamping, corrupt preset-file
salvage, every built-in applying fully, applying from paused, switching presets while hot — old plan
restored, new plan throttled, cooling restores it — and guard-off presets), and the updater against a
local loopback feed: version parsing/comparison, release JSON parsing, up-to-date / missing-feed /
newer-version paths, checksum mismatch rejection, older-package rejection, staged-package restore
rules, discard, cancel, and the `--apply-update` helper swapping a target exe.

Section 13 covers the 1.4.x features: app-profile name cleaning (bare names, `.exe`, quoted and
unquoted full paths), save/load/resolve round-trip,
applying a profile on a simulated foreground switch, switching directly between two profiles,
switch-away restoring the base setup, manual changes becoming the new base, dormant rules for
deleted presets and removing the active rule; and the crash guard: arming, ignoring single spikes and
two readings, engaging on the third, restoring the plan/game registry, capping `PROCTHROTTLEMAX` at
65 % AC / 60 % DC (persisted), lowering processes, writing the incident folder (`report.pdf` valid
PDF 1.4 + `log.txt` + `summary.txt`), calm-streak release lifting the cap and resuming boost,
immediate triggers, disabling the guard, shutting down while active, history bounds, the
extended-letter transliteration in PDF text, the exception log, and the Turbo plan resolving to one
reused power scheme without creating extra copies. The test deletes its temporary data directory
and any power scheme copy it created.

Section 14 covers 1.5.0: reading the release notes and release page URL from the GitHub feed, JSON string-escape decoding, the plain-text notes clean-up (headings, bullets, bold, links, code fences, horizontal rules), skip this version (automatic check stays quiet and downloads nothing, manual check clears the skip and offers the release again), remind me later (a ready update is hidden and is not installed on exit, snooze expiry brings it back, manual check ends it early), the `pending.ini` round-trip (version, replaced version, one-line notes, release URL), and update history (newest first, capped at 20, junk rejected, clear, and the `--apply-update` helper recording the installed version).

Section 15 covers 1.6.0: auto-rule time parsing (`H:mm` / `HH:mm` / `HHmm`, junk rejected), schedule parsing (good windows kept, junk skipped, escaping of `\` `;` `|`, round-trip, cap at 10 windows), window boundaries (start minute in, end minute out, overnight wrap), power-source vs time- window priority (window wins), **No change** meaning no action, the human summary, rules doing nothing while switched off, hotkey key names, which keys are safe and why typing / lock / modifier keys are refused, action labels and summary, the repeat guard, a real `RegisterHotKey` on F24 including duplicate rejection, auto-pick choosing a free safe key, and the new settings round-trip with junk values sanitised on load.
### Debug tracing

Set the environment variable `OPTIMIZER_DEBUG=1` before launching to append a trace to
`%TEMP%\optimizer-debug.log` (UI actions, engine calls). Off by default.

## Layout

```
Optimizer\
  Optimizer.exe         compiled app
  ROADMAP.md            planned releases (1.4.0, 1.4.1, 1.5.0 and 1.6.0 shipped, next: 1.7.0)
  build.ps1             one-command build
  app.manifest          PerMonitorV2 DPI aware, requireAdministrator
  assets\icon.ico       app + tray icon (generated)
  docs\screenshot-safe.png         main window with the preset bar
  docs\screenshot-new-preset.png   "New preset" dialog
  docs\screenshot-profiles.png     "App profiles" dialog
  docs\screenshot-update-panel.png  "What's new" panel under the update pill
  docs\screenshot-update-history.png  "Update history" dialog
  docs\screenshot-settings.png     "Settings" dialog (general + auto rules)
  docs\screenshot-hotkey.png       "Settings" dialog (auto rules + hotkey)
  docs\screenshot-close-menu.png   right-click menu on the title-bar ✕
  docs\screenshot-auto-rules.png   main window with an auto-rule notice
  tools\make-icon.ps1   icon generator (System.Drawing)
  tools\release.ps1     one-command release: bump version, build, checksum, tag, push, gh release
  src\
    AssemblyInfo.cs     product name + version (1.6.0) used by the updater
    Native.cs           P/Invoke (process priority, timer, CPU/memory sampling)
    Settings.cs         settings.ini + snapshot of original system values
    Presets.cs          Preset model, built-in presets, custom preset store (presets.ini)
    Profiles.cs         App profile model + profiles.ini store
    Telemetry.cs        CPU load, RAM, commit charge, foreground app, CPU temperature reader
    BoostEngine.cs      all tweaks: power plans, priority, Game Mode/DVR, timer, thermal guard, app profiles, crash guard, restore, ApplyPreset
    CrashGuard.cs       risk detector, system sampler, process snapshots, CPU cap, CrashLog
    CrashReport.cs      incident model, crashguard\incident-* store, hand-written PDF report builder
    UpdateService.cs    GitHub Releases check (notes from the feed), verified download, staged update, skip/snooze, apply helper launch
    Ui.cs               palette, glass card, toggle switch, mode segment, preset chip, buttons
    PresetDialog.cs     create / edit preset dialog
    ProfilesDialog.cs   app profiles manager dialog
    ReportsDialog.cs    crash reports list dialog
    UpdateHistory.cs    installed-update history store (update-history.ini)
    UpdateHistoryDialog.cs  "Update history" dialog
    AutoRules.cs        auto-rule model: power source + daily time windows, schedule parsing/formatting, pure rule evaluation
    Hotkeys.cs          global hotkey helpers: key safety/naming, auto-pick, RegisterHotKey wrappers, repeat guard, foreground check
    SettingsDialog.cs   "Settings" dialog: general toggles, auto rules editor, one-key hotkey capture (built in code)
    MainWindow.cs       liquid-glass window with preset bar, update pill + What's new panel, crash guard card, Settings button, ✕ hide/right-click menu, auto-rule and hotkey handling (built in code)
    Program.cs          single instance, tray icon, autostart, --apply-update helper, global exception logging, shutdown restore
    SelfTest.cs         headless engine + updater + crash guard verification (--selftest <log>)
    Diag.cs             opt-in trace log
```

## Notes & limits

- Power plan changes and the processor-limit cap use `powercfg`; the final `PROCTHROTTLEMAX`
  value is parsed locale-independently from the `powercfg /query` dump.
- Priority changes and the ACPI thermal zone need administrator rights — Optimizer always runs
  elevated (UAC prompt on launch), so both work out of the box; if a sensor is still missing the UI
  says so instead of failing silently.
- The 1 ms timer and process priorities reset automatically when the process exits; the power
  plan, CPU limit and registry values are restored explicitly and snapshotted for crash recovery.
- Hardware support for the ACPI thermal zone varies by laptop/desktop firmware; if firmware
  exposes nothing, Optimizer says "No sensor exposed by firmware – load guard active".
- The crash guard is a heuristic safety net, not a diagnosis: it reacts to sustained high load,
  memory pressure, commit charge and (when a sensor exists) temperature. A crash it did not see
  coming, or a hardware fault that happens instantly, is still covered by `exceptions.log` and the
  Windows System event log. The PDF uses the built-in Helvetica/Courier fonts, so extended letters
  outside Latin-1 (Polish `ł ą ś`, Czech `ř`, …) are printed in their closest plain-letter form.
- **Crash guard** applies to the whole PC only while Optimizer is running; closing Optimizer from
  the tray restores everything it touched, including lifting a crash-guard CPU cap.
