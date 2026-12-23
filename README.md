# Optimizer

A tiny, good-looking Windows 11 performance booster for **games and creative apps**.
One ~516 KB `Optimizer.exe` — no installer, no runtime to download, no telemetry, no accounts.
The only network traffic is the automatic update check against GitHub Releases (see [Auto-update](#auto-update)).
The interface is a Fluent-style Windows 11 dark window (with a light theme option) and a left sidebar:
**Dashboard**, **Presets**, **App Profiles**, **Logs** and **Settings**, with **Restore Defaults** and the
version number at the bottom.

If the exe is launched from anywhere else (for example `Downloads`), it moves itself into the `Apps`
folder at the root of a local disk — `C:\Apps\Optimizer.exe` (or an existing `D:\Apps`, etc.) — and
runs from there from then on; see [Where Optimizer lives](#where-optimizer-lives-apps-folder).

![Optimizer dashboard](docs/screenshot-dashboard.png)

![Optimizer in the light theme](docs/screenshot-light.png)

## What it does

Pick a profile with the **Safe / Turbo** switch, or apply a whole preset (**Balanced**, **Gaming**,
**Performance**, **Power Saving** or your own). Everything is reversible: Optimizer snapshots the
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
  process — in that rare case the Active app card's badge reads "Elevated app").
- **Thermal guard** reads the CPU temperature (hardware-monitor WMI namespaces if installed, else
  the ACPI thermal zone) and temporarily caps the CPU at **92 % (AC) / 88 % (DC)**, restoring the
  exact original value once it cools down. If the firmware exposes no sensor it falls back to a
  **load guard**: after 45 s at ≥ 97 % CPU in Turbo it applies the same cap until load drops below
  78 %. Status is shown live in the Thermal guard card.
- **Temporary files / telemetry**: none. Settings live in `%APPDATA%\Optimizer\settings.ini`.
  The only network access is the update check (`api.github.com`, see [Auto-update](#auto-update)); it
  never sends any personal data and can be switched off with **Auto-update** in the **Settings** page.

## Dashboard

The **Dashboard** is the home page: boost control at the top, live readings below. The header's
status badge is the one status readout: **Active** (green), **Active · Cooling** (amber while the
thermal guard is limiting the CPU), **Crash guard active** (red) or **Paused** (grey).

- **Performance Mode** — the card at the top: one master switch turns boosting on or off, the
  **Safe / Turbo** segment picks the profile, and the active preset name and the last applied action
  are shown underneath (plus a notice line when an auto rule, the hotkey or a per-app profile changed
  something). Turning the master switch off restores every Windows setting Optimizer changed.
- **System Monitoring** — five tiles, each with the current reading and a 60-second animated chart,
  drawn from real data only: **CPU Usage**, **CPU Temp**, **GPU Usage**, **GPU Temp** and **RAM**
  (used / total and percentage). The CPU and RAM lines use the neutral blue accent; temperature lines
  are green normally, amber once the chip is within 8 °C of the throttle limit and red at or above
  it, with a faint line marking the limit. Without a sensor the temperature tiles say **No sensor**
  or **Needs admin**; when no GPU counter or sensor is available the GPU tiles say **Unavailable**
  instead of guessing. GPU utilisation comes from the Windows "GPU Engine" performance counters (or
  `nvidia-smi` when those are unavailable); GPU temperature comes from hardware-monitor sensors or
  `nvidia-smi`.
- **System Tweaks** — five hairline rows, each with its own switch and a short description:
  **Power Plan**, **System Timer** (1.0 ms timer in Turbo), **Game Mode** (Game Mode + DVR off),
  **Foreground Priority** (boost the app in front) and **Crash Guard**. Turning a switch off reverts
  just that tweak immediately; turning it back on re-applies it (stored as `TweakPowerPlan`,
  `TweakTimer`, `GameTweaks`, `BoostForeground`, `CrashGuard`).
- **Thermal Guard** — live CPU temperature, status (**Armed**, **Throttled · cooling**, **Standby**,
  **Load guard**, **Off**, or **Sensor needs admin**), the throttle limit stepper (70–95 °C) and
  what the cooling cap is doing right now. Status is shown live in the Thermal Guard card.
- **Memory Optimizer** — current RAM use, available memory, a **Clean Memory** button that trims the
  working set of background apps (never the foreground app, Optimizer itself, tiny or protected
  processes) and purges the standby list, plus an **Auto** switch and threshold stepper (60–90 %,
  default 75 %) with a 60-second cooldown. Nothing is closed and nothing changes permanently. Stored
  as `RamSaverAuto`, `RamSaverThreshold`.
- **Active app** — the foreground app with its badge: **Not boosted**, **Boosted · Above normal /
  High**, **Profile · name**, **Paused for this app** or **Elevated app**.
- Without administrator rights a banner under the header says what is limited and offers **Restart
  as administrator**.

## Logs

The **Logs** page has two tabs and three actions:

- **Activity** — every operation Optimizer ran for you: date/time, operation, status (**OK**,
  **Failed**, **Warning** or **Info**) and detail or error text. Newest first; the last 200 entries
  are kept in `%APPDATA%\Optimizer\activity.log`.
- **Thermal events** — peak temperature today (red at 90 °C or more, amber from 80 °C) and every
  Thermal Guard engage/release event with time and temperature (e.g. "Thermal guard engaged · 21:14 ·
  91 °C", newest first, last 20 kept). Stored in `%APPDATA%\Optimizer\telemetry.ini`.
- **Export logs** saves the activity history to a `.txt` file; **Clear logs** clears the open tab
  (clearing thermal events keeps today's peak); **Crash reports** opens the crash-guard incident list;
  the **Update history** link opens the installed-update list.

## Presets

The **Presets** page holds four ready-made presets plus your own. Each card shows the preset name, its
mode and **impact** label (Low / Moderate / High), a short description and an **Apply** button that
switches to the whole bundle in one step (and switches boosting on); the active card is highlighted
and tagged **Active** in green. If you change an option by hand, the tag turns off until the settings
match a preset again. The old 1.7.x names (**Everyday**, **Creative**, **Quiet**) are migrated
automatically on load.

| Built-in | Mode | Thermal guard | Game Mode + DVR off | Foreground boost | Impact |
|---|---|---|---|---|---|
| **Balanced** | Safe | on, 88 °C | on | on | Moderate |
| **Gaming** | Turbo | on, 88 °C | on | on | High |
| **Performance** | Turbo | on, 90 °C | off | on | High |
| **Power Saving** | Safe | on, 78 °C | off | off | Low |

![Presets page](docs/screenshot-presets.png)

**Your own presets**

- Click **+ New preset** at the top of the Presets page (or **New preset** on the empty custom card).
- Name it (up to 24 characters), give it a description, pick Safe or Turbo, toggle Thermal guard,
  Game Mode + DVR, Foreground priority boost, and set the throttle temperature with the **− / +**
  stepper (70–95 °C).
- **Save preset** (or Enter) saves it, applies it immediately and adds a card to the list.
- **Edit** or **right-click** a custom card to change it; **Delete** removes it (the applied settings
  stay as they are). Built-in presets cannot be edited or removed.
- Names must be unique (case-insensitive) and can't reuse a built-in name or **Off**; up to 12 custom
  presets.
- Custom presets are stored in `%APPDATA%\Optimizer\presets.ini` and survive restarts. A corrupt or
  hand-edited file is salvaged entry by entry; bad limits are clamped to 70–95 °C.

![New preset dialog](docs/screenshot-new-preset.png)

## App Profiles

Profiles let Optimizer follow what you are doing: pick an app and a preset, and whenever that app is in
front Optimizer applies the preset; when you switch to something else, your previous setup comes back.

- The **App Profiles** page in the sidebar has an **Automatic app profiles** master switch (on by
  default; off pauses all profile switching and releases an active pause at once) and a list of your
  profiles. An app that is in front right now is tagged **In front** and its row shows the preset it
  switches to; the preset is changed with a dropdown on the row (built-ins, your presets, or **Off**
  to pause optimization for that app). The **✕** removes the profile (the active one resumes your
  normal setup immediately).
- **Add an app**: the page lists the apps that are open right now (name, window title) — click one to
  add it. For an app that is not running, type a program name such as `notepad` or `cs2`, or press
  **Browse…** and choose its `.exe` (a `.lnk` shortcut works too), then **Add app**. **Refresh**
  re-scans the running apps. The exe name is stored without `.exe` (`cs2`, `obs64`),
  case-insensitively; rules are saved the moment you add, change or remove one.
- An **Off** profile pauses optimization while that app is in front: the preset is dropped (original
  power plan, timer off, no priority boost) and your saved setup is put back when you leave the app.
- A profile only acts while boosting is on and the crash guard is not active. While a profile is in
  charge the Active app card's badge reads **Profile · Gaming** (and a notice names the app).
- Manual changes you make while a profile is active are remembered as your new "normal" setup, so
  switching away restores what you last chose — not the setup from before the profile ran.
- A profile whose preset was deleted stays in the list but stays dormant until you point it at an
  existing preset.
- Up to 24 profiles, stored in `%APPDATA%\Optimizer\profiles.ini` (`[profile]` blocks with `Process=`
  and `Preset=`).

![App Profiles page](docs/screenshot-app-profiles.png)

## Settings, auto rules, hotkey & backup

Click **Settings** in the sidebar to open the Settings page; changes are saved the moment you flip a
switch or pick a value.

- **Appearance** — **Theme** (Dark / Light) and **Animations**. The light theme uses the same layout on
  a pale canvas; changing the theme rebuilds the window in place. Stored as `Theme` (`dark` / `light`)
  and `Animations`.
- **Startup & behaviour** — **Start with Windows**, **Start minimised in the tray**, **Minimise to
  tray instead of closing**, **Tray notifications** and **Auto-update**. With minimise-to-tray off,
  the ✕ button closes Optimizer (and restores Windows settings) as usual.
- **Performance** — the auto rules and the one-key hotkey described below.
- **Monitoring** — **Telemetry refresh interval**, stepped with **−** / **+** from 0.5 to 5 seconds
  (default 1 s). Shorter is smoother and uses a little more CPU. Stored as `TelemetryIntervalMs`.
- **Backup & import** — **Export .json**, **Export .ini** and **Import backup…** (see below).
- **Reset** — **Restore Defaults** turns boosting off and writes back the original Windows values, then
  asks for confirmation (the same button sits at the bottom of the sidebar).

**Auto rules** (off by default)

- Turn on **Follow power source and time** and Optimizer switches presets by itself: a preset when
  the charger is plugged or pulled out (**On battery** / **On AC power** pickers), plus daily
  **time windows** such as `18:00 - 23:00 · Gaming` or `23:00 - 07:00 · Power Saving`. Up to 10
  windows; a window may cross midnight. **+ Add window** adds another row, the ✕ removes it.
- A time window beats the power-source rule while it is running. A rule only acts when its result
  changes (or the chosen preset is not the active one yet), so you can still flip **Safe / Turbo**
  by hand afterwards — a manual pick stays until the next rule change.
- Set a picker to **No change** to ignore that rule. Rules wait while the crash guard is protecting
  the PC and never interrupt an app profile.
- When a rule fires, the Dashboard's Performance Mode card shows a notice like **Auto rule · On battery → Power Saving** (and the change is written to the Activity log).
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

![Settings page](docs/screenshot-settings.png)

![Settings page — auto rules and hotkey](docs/screenshot-auto-rules-hotkey.png)

## Backup & import

One backup file carries your preferences, custom presets and app profiles, so you can move to another
PC or keep a copy before changing things.

- **Export .json** / **Export .ini** write the same data in either format (JSON is indented and easy to
  read; INI mirrors `settings.ini`). The file also stores the app version and export time.
- **Import backup…** accepts either format and auto-detects it. A file that is not an Optimizer backup
  (or is damaged) is rejected with a plain message and nothing changes.
- Imported preferences are clamped to sane ranges, old preset names are migrated, duplicate or junk
  presets and profiles are dropped, and custom presets are capped at the store limit. Machine-specific
  snapshot values (original power plan, registry backups, throttle values, staged update state) are
  **never** exported or imported — the importing PC's own originals stay intact.
- After an import Optimizer saves everything, applies the imported preferences to the running engine
  and updates the window.
- The Settings page shows the result of the last export/import underneath the buttons, and the action
  is also written to the Activity log.

## Crash guard

The crash guard watches the PC while Optimizer runs and, if the machine looks about to freeze or
blue-screen, it deliberately lowers performance to protect the hardware and writes a report you can
hand to a repair shop. It is on by default (the **Crash Guard** switch in the **System Tweaks** section
of the Dashboard) and only reacts to sustained, extreme readings.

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
- **While active** the header status badge reads **Crash guard active** in red and the **Crash
  reports** button on the **Logs** page shows how many reports are on disk. Boosting is paused; once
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
  repair shop. The newest 15 incidents are kept; older ones are pruned. The **Crash reports** button
  on the **Logs** page lists them with **Open PDF** / **Folder** buttons.
- **Unhandled errors** are appended to `%APPDATA%\Optimizer\logs\exceptions.log` (rotated to `.old`
  past 512 KB) so a crash in Optimizer itself leaves a trace.

## Auto-update

Optimizer keeps itself current. A few seconds after launch (and then every 6 hours) it asks GitHub
Releases for the latest version, compares it with the version built into the exe (`v1.8.0` at the
bottom of the sidebar), and if a newer one exists it downloads `Optimizer.exe` into
`%APPDATA%\Optimizer\update\` in the background.

- The header pill shows progress: **Downloading v1.8.1 · 42%** → **Update v1.8.1 ready** with a
  **What's new** link and a **Restart & update** button. Clicking the button restarts Optimizer on the
  new version right away.
- You can ignore it: a downloaded update is installed **silently when you exit** (via ✕ or the tray
  menu) and the new version is used the next time Optimizer starts. A tray notification appears once
  when an update becomes ready (when **Tray notifications** is on), and the tray tooltip shows
  `· update 1.8.1 ready`.
- **What's new panel**: click the update pill (or the **What's new** link on it) to open a small panel under the pill with the release notes from the GitHub release and three choices: **Restart & update**, **Remind me later** and **Skip this version**. **Remind me later** hides the pill and the tray tip for 24 hours; the downloaded update stays on disk but is *not* installed when you exit. **Skip this version** deletes the staged download and stops automatic checks from offering that release again (a newer release is offered as usual). Checking by hand (clicking the version label or tray · Check for updates) clears a skip and ends a snooze, so the release is offered again. Both choices are saved in `settings.ini` (`SkipUpdateVersion`, `SnoozeUntilTicks`).
- **Update history**: right-click the version label, use the tray menu · **Update history**, or the **Update history** link in the What's new panel. The dialog lists every version Optimizer installed over the exe, with the date and the version it replaced (`%APPDATA%\Optimizer\update-history.ini`, newest first, last 20 installs). The notes and release page are kept in `update\pending.ini`, so the What's new panel still has them after a restart before the update is installed.
- Every download is verified before it is accepted: SHA-256 checksum against the release's
  `Optimizer.exe.sha256` asset (when present), the exe must report product name `Optimizer` and a
  file version at least as new as the release tag. Anything else is discarded and never run.
- Click the version label (`v1.8.0`) or tray menu → **Check for updates** to check manually; the
  pill briefly shows **Up to date** or **Update check failed** (network down, no release published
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
powershell -ExecutionPolicy Bypass -File .\tools\release.ps1 -Version 1.8.0 -Notes "What's new in 1.8.0"
```

It needs `gh` logged in (`gh auth status`), `git`, and push access to `g33k-dev-yt/Optimizer`.
Running copies pick the release up within 6 hours (or immediately via the version label / tray →
Check for updates), download it, and install it on next exit or via **Restart & update**.

Manual equivalent:

1. Bump the version in `src\AssemblyInfo.cs` (`AssemblyVersion` / `AssemblyFileVersion` /
   `AssemblyInformationalVersion`, e.g. `1.8.0`).
2. Build: `powershell -ExecutionPolicy Bypass -File .\build.ps1` → `Optimizer.exe`.
3. Create the checksum file: `(Get-FileHash .\Optimizer.exe -Algorithm SHA256).Hash.ToLower() + "  Optimizer.exe" | Set-Content Optimizer.exe.sha256 -NoNewline -Encoding ascii`.
4. Publish a GitHub release on `g33k-dev-yt/Optimizer` with tag `v1.8.0` and upload **both**
   `Optimizer.exe` and `Optimizer.exe.sha256` as release assets (e.g. `gh release create v1.8.0
   .\Optimizer.exe .\Optimizer.exe.sha256 --repo g33k-dev-yt/Optimizer --title "Optimizer 1.8.0"`).

The feed is `https://api.github.com/repos/g33k-dev-yt/Optimizer/releases/latest`; the updater looks
for assets literally named `Optimizer.exe` and `Optimizer.exe.sha256`. Set the environment variable
`OPTIMIZER_UPDATE_URL` to point a test build at a different feed URL.

## Where Optimizer lives (Apps folder)

Optimizer keeps its exe in the `Apps` folder at the root of a local disk — `C:\Apps\Optimizer.exe` by
default, or `D:\Apps\Optimizer.exe` if that disk already has an `Apps` folder. On every launch:

- If the running exe already sits inside an `Apps` folder at a drive root (directly or in a subfolder,
  e.g. `C:\Apps\Optimizer\Optimizer.exe`), nothing moves.
- Otherwise the exe is copied into the `Apps` folder. An existing `<drive>:\Apps` folder wins: the
  current drive first, then the system drive, then any other fixed disk; if no disk has one yet,
  `<system drive>\Apps` (`C:\Apps`) is created. The copy is started with the same flags (so an
  autostart launch stays minimised), takes over the single-instance mutex and rewrites the
  `Optimizer` logon task and the updater's target to the new path. The old process exits and the new
  one deletes the old exe.
- A copy already in `Apps` is never replaced by an older running download; a newer exe replaces it.
  If the `Apps` copy is locked because it is already running, it is just started (the usual
  single-instance behaviour).
- Development copies (an `Optimizer.exe` next to `build.ps1`) are copied to `Apps` to run from, but
  the build output is left in place.
- `OPTIMIZER_NO_RELOCATE=1` turns the move off, and `OPTIMIZER_APPS_ROOT=<folder>` points it at
  another folder (both are for tests/preview builds).

## Behaviour

- **Always runs as administrator** — `Optimizer.exe` requests admin rights (`requireAdministrator` in
  `app.manifest`), so Windows shows a UAC prompt every time you launch it (your account needs to be an
  administrator). Running elevated is what gives Optimizer the real CPU temperature sensor, the
  Ultimate Performance power plan and the ability to boost elevated apps too. If the exe is ever
  started without elevation (for example a build with a relaxed manifest), a banner under the page
  title says what is limited and offers **Restart as administrator**; that banner is the only place
  the warning appears.
- **Lives in the Apps folder** — on launch the exe makes sure it runs from
  `<drive>:\Apps\Optimizer.exe` (see [Where Optimizer lives](#where-optimizer-lives-apps-folder)), and
  both the autostart task and auto-update follow it there automatically.
- **Starts with Windows** — **Start with Windows** in **Settings**. Autostart is a Task Scheduler
  logon task named `Optimizer` with the highest run level (`Optimizer.exe --autostart`), so it starts
  elevated and minimised to the tray **without** a UAC prompt at logon; a Run-key entry cannot do that
  for an admin app. Switching the toggle off deletes the task. **Start minimised in the tray** makes a
  normal launch stay in the tray too (the window still opens on the very first run).
- **Lives in the tray** — the title-bar **–** button always hides the window to the tray and boosting
  continues. With **Minimise to tray instead of closing** on (default), a left click on **✕** hides to
  the tray as well; with it off, **✕** closes Optimizer and restores Windows settings. Double-click the
  tray icon (or the hotkey, if set to **Show / hide Optimizer**) to reopen, right-click the tray icon
  for quick actions (Boost on/off, Safe/Turbo, Restore Windows defaults, Check for updates, Update
  history, Exit). **Right-click the ✕** button for a small menu: **Exit Optimizer** quits completely
  (restoring your Windows settings), **Hide to the tray** does the same as a left click.
- **Auto rules** — optional, off by default, in **Settings → Performance**: follow the power source
  (Safe on battery, Turbo on AC) and daily time windows; the Performance Mode card shows the rule
  that last fired.
- **One-key hotkey** — optional, off by default, in **Settings → Performance**: a single global key
  that toggles boost, shows/hides the window or moves to the next preset. Safe keys only.
- **Theme & motion** — **Settings → Appearance**: dark (default) or light theme, and subtle animations
  that can be switched off.
- **Single instance** — launching `Optimizer.exe` again just brings the existing window to the front.
- **Exit restores everything** — power plan, CPU limits, registry tweaks and priorities go back
  to their original values. If the process is ever killed, the saved snapshot is used to clean
  up on the next launch.

## Using it

1. Double-click `Optimizer.exe` and accept the UAC prompt (it always runs as administrator). If the
   exe is not in an `Apps` folder yet (for example it was downloaded to `Downloads`), this first
   launch moves it to `C:\Apps\Optimizer.exe` (or an existing `D:\Apps\...`) and runs it from there.
2. Pick **Safe** or **Turbo** on the Dashboard (the switch on the right turns boosting on or off), or
   apply a preset on the **Presets** page.
3. Leave it running — it sits in the tray and starts with Windows.

To exit completely: **right-click** the **✕** in the window's title bar → **Exit Optimizer**, or
right-click the tray icon → **Exit Optimizer**. By default a normal left click on **✕** only hides the
window to the tray (turn **Minimise to tray instead of closing** off in Settings to change that).

To tune it: open **Settings** in the sidebar for theme, animations, startup and tray behaviour,
Auto-update, auto rules, the hotkey, the telemetry interval, backup & import and restore defaults.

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

Section 16 covers 1.7.0: the 60-second telemetry history (oldest-first samples, gaps where the sensor is missing, only the newest 60 kept, out-of-range samples clamped), the throttle log (isolated data path, newest-first events with time and temperature, the `Thermal guard engaged · 21:14 · 91 °C` format, older events showing their date, load-guard events without a reading, survival across a reload, cap at 20 events, clearing keeps today's peak), peak temperature today (tracks the highest reading, starts fresh on a new day), and the RAM saver (threshold clamped to 60–90, protected system processes never trimmed, candidate filtering for self / foreground / tiny / protected processes, auto-free only at the threshold and respecting the 60 s cooldown, byte formatting, settings round-trip and junk sanitising).

Section 17 covers 1.7.1: the Apps folder rule (drive-root `X:\Apps`, direct or in a subfolder, case-insensitive; non-root `Apps` folders and everything else are rejected), the copy target `<Apps>\Optimizer.exe`, choosing an existing `Apps` folder (current drive, then system drive, then any other disk, else `<system drive>\Apps`), relaunch arguments (original flags kept, old relocation pairs dropped, paths with spaces quoted, `--moved-from` / `--moved-pid` appended), keeping build checkouts (next to `build.ps1`) while still moving, never replacing a newer `Apps` copy with an older download, and the not-in-Apps check that triggers the move.

Section 18 covers 1.8.0: the renamed built-in presets (Balanced, Gaming, Performance, Power Saving) with descriptions and impact labels plus migration of the old names (Everyday, Creative, Quiet) in settings, app profiles and schedules; the new preference defaults, round-trip and junk sanitising (theme, animations, minimise-to-tray, notifications, start-minimised, telemetry interval clamped to 0.5–5 s, per-tweak switches, automatic profiles); the per-tweak switches (turning the timer, power plan, Game Mode or foreground boost off reverts just that tweak, turning it back on re-applies it); the **Off** app profile (pauses optimization while its app is in front, no flapping, another profile takes over, leaving resumes the saved base, turning automatic profiles off or removing the rule releases the pause); the activity log (newest first, field cleaning, plain-text export format, reload, 200-entry cap, clear); the MiniJson parser/quoter (objects, arrays, escapes, numbers, broken input, safe quoting); backup & import (machine snapshot and transient values never exported, JSON and INI round-trips agree, import restores preferences, presets and profiles without snapshot state, broken/foreign files rejected with a message, old names migrated, values clamped, duplicates and junk dropped, custom presets capped, importing re-applies to the live engine including turning everything back off); and the GPU helpers (engine-instance grouping across processes, key ignoring the process id, utilisation summing/clamping to 100, `nvidia-smi` parsing with `N/A` staying unknown, metric ring history with NaN gaps).

### Debug tracing

Set the environment variable `OPTIMIZER_DEBUG=1` before launching to append a trace to
`%TEMP%\optimizer-debug.log` (UI actions, engine calls). Off by default.

## Layout

```
Optimizer\
  Optimizer.exe         compiled app
  ROADMAP.md            planned releases (1.4.0–1.8.0 shipped, next: 1.9.0)
  build.ps1             one-command build
  app.manifest          PerMonitorV2 DPI aware, requireAdministrator
  assets\icon.ico       app + tray icon (generated)
  docs\screenshot-dashboard.png        Dashboard (Performance Mode, monitoring tiles, tweaks, Thermal Guard, Memory Optimizer)
  docs\screenshot-light.png            Dashboard in the light theme
  docs\screenshot-presets.png          Presets page
  docs\screenshot-new-preset.png       "New preset" dialog
  docs\screenshot-app-profiles.png     App Profiles page
  docs\screenshot-logs.png             Logs page (Activity / Thermal events)
  docs\screenshot-settings.png         Settings page (top: appearance + startup)
  docs\screenshot-auto-rules-hotkey.png  Settings page (auto rules + hotkey)
  docs\screenshot-crash-reports.png    "Crash reports" dialog
  docs\screenshot-update-panel.png     "What's new" panel under the update pill
  docs\screenshot-update-history.png   "Update history" dialog
  docs\screenshot-close-menu.png       right-click menu on the title-bar ✕
  docs\screenshot-non-admin.png        Banner shown when not running as administrator
  docs\screenshot-auto-rule-notice.png Dashboard with a notice line (auto rule / RAM saver)
  tools\make-icon.ps1   icon generator (System.Drawing)
  tools\release.ps1     one-command release: bump version, build, checksum, tag, push, gh release
  src\
    AssemblyInfo.cs     product name + version (1.8.0) used by the updater
    AppLocation.cs      keeps the exe in <drive>:\Apps\Optimizer.exe (move on launch, cleanup, relaunch args)
    Native.cs           P/Invoke (process priority, timer, CPU/memory sampling)
    Settings.cs         settings.ini (incl. 1.8.0 preferences: theme, animations, tray, notifications, telemetry interval, per-tweak switches, automatic profiles) + snapshot of original system values
    Presets.cs          Preset model (name, description, impact), built-ins Balanced/Gaming/Performance/Power Saving, legacy-name map, custom preset store (presets.ini)
    Profiles.cs         App profile model (incl. Off profiles) + profiles.ini store
    ActivityLog.cs      activity history (activity.log, last 200 actions, plain-text export)
    BackupService.cs    export/import of settings, custom presets and app profiles as JSON or INI (MiniJson based)
    DetectedApps.cs     running apps (process name, window title, pid) for the App Profiles page
    GpuReader.cs        real GPU utilisation ("GPU Engine" perf counters or nvidia-smi) and temperature readers, MetricRing
    MiniJson.cs         tiny JSON parser/quoter used by backups
    Telemetry.cs        CPU load, RAM, commit charge, foreground app, CPU temperature reader
    BoostEngine.cs      all tweaks: power plans, priority, Game Mode/DVR, timer, thermal guard, app profiles, crash guard, restore, ApplyPreset
    CrashGuard.cs       risk detector, system sampler, process snapshots, CPU cap, CrashLog
    CrashReport.cs      incident model, crashguard\incident-* store, hand-written PDF report builder
    TelemetryHistory.cs 60-second telemetry history, throttle-event log, peak temperature today (telemetry.ini)
    Sparkline.cs        lightweight line chart control used by the telemetry card
    RamSaver.cs         RAM saver: background working-set trim, standby purge, auto-free threshold rules
    UpdateService.cs    GitHub Releases check (notes from the feed), verified download, staged update, skip/snooze, apply helper launch
    Ui.cs               theme tokens (Theme/Palette: dark + light), factories, GlassCard, GlassButton, ToggleSwitch, ModeSegment, Dropdown, PresetChipView
    PresetDialog.cs     create / edit preset dialog
    ReportsDialog.cs    crash reports list dialog
    UpdateHistory.cs    installed-update history store (update-history.ini)
    UpdateHistoryDialog.cs  "Update history" dialog
    AutoRules.cs        auto-rule model: power source + daily time windows, schedule parsing/formatting, pure rule evaluation
    Hotkeys.cs          global hotkey helpers: key safety/naming, auto-pick, RegisterHotKey wrappers, repeat guard, foreground check
    MainWindow.cs       window shell: borderless window, sidebar (vector logo, nav, Restore Defaults, version), header, update pill + What's new panel, admin banner, ✕ right-click menu, auto-rule and hotkey handling, tray hooks, UI timer
    MainWindow.Dashboard.cs  Dashboard page: Performance Mode card, five monitoring tiles with charts, System Tweaks switches, Thermal Guard card, Memory Optimizer card, Active app card
    MainWindow.Pages.cs  Presets page, App Profiles page, Logs page (Activity / Thermal events), Settings page (appearance, startup, auto rules + hotkey, monitoring, backup & import, reset)
    Program.cs          single instance, tray icon, autostart, Apps-folder relocation hook, --apply-update helper, global exception logging, shutdown restore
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
