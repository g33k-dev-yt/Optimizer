# Optimizer roadmap

Ten planned releases. Each one ships the same way: bump version -> `tools\release.ps1` -> running copies self-update.
Every release adds its own self-test section, so by the last one the test run covers profiles, rules, triggers
and deep-tweak restore too.

| Version | Update | What it adds | Why it's at this spot |
|---|---|---|---|
| **1.4.0** ✅ shipped | Per-app profiles | Pick an exe (e.g. `cs2.exe`, `blender.exe`) and a preset; when that app becomes foreground the preset applies, and the previous one returns when you switch away. | Biggest practical win; reuses the existing foreground-app detection. |
| **1.4.1** ✅ shipped | Button + picker fixes | Fixed buttons swallowed by the title-bar drag handler; App profiles picks from a running-apps list or via the File Explorer dialog. | Patch for 1.4.0. |
| **1.5.0** ✅ shipped | Richer update experience | "What's new" panel on the update pill (release notes from the feed), **Skip this version**, **Remind me later**, update history in a small dialog. | The updater works; now make it informative instead of just a button. |
| **1.6.0** ✅ shipped | Auto rules, Settings, hotkey | "Safe on battery, Turbo on AC" + daily time windows (e.g. Turbo 18:00–23:00, Quiet overnight); one **Settings** dialog holding all toggles, auto rules and a user-picked one-key global hotkey (toggle boost / show-hide / next preset, safe keys only, auto-pick, repeat guard); title-bar ✕ left-click hides to tray, right-click offers Exit. | Turns the app from manual toggle into set-and-forget; presets model already covers the targets. |
| **1.7.0** ✅ shipped | Telemetry upgrade + RAM saver + flat sidebar UI | 60-second CPU load / temperature / memory sparklines, throttle-event log ("Thermal guard engaged · 21:14 · 91 °C"), peak temperature today, **RAM saver** (manual free + auto at 60–90 %), header status badge, and a rebuilt flat Windows-11-style window with a left sidebar (Dashboard, Presets, App profiles, Logs, Settings), one master boost control, a single home for the thermal guard and a top-level admin banner. | Makes the telemetry actually useful and trustworthy, and gives the app a native desktop feel instead of a single glass grid. |
| **1.7.1** ✅ shipped | Apps folder home | On launch the exe moves itself to `<drive>:\Apps\Optimizer.exe` (an existing `Apps` folder on any fixed disk wins, else `C:\Apps` is created), keeps the logon task and updates pointed at the new path and deletes the old copy; does nothing if it is already in an `Apps` folder. | Patch: one predictable home for the exe no matter where the download landed. |
| **1.8.0** | Backup & import | Export/import presets + settings as one `.json`/`.ini` (hotkeys shipped early in 1.6.0). | Cheap to build on `Presets.cs` / `Settings.cs`, helps power users and moving machines. |
| **1.9.0** | Deep tweaks (opt-in) | Reversible extras in their own card, off by default: `Win32PrioritySeparation`, `NetworkThrottlingIndex`, MMCSS game profile, Hardware-accelerated GPU scheduling toggle, each with a one-line explanation. | Classic "optimizer" features; must be opt-in with full snapshot/restore to stay safe. |
| **1.10.0** | Launch triggers | "Boost when this game starts": watch for chosen processes (not just foreground) and apply a preset; optional notice when it happens. | Complements 1.4.0 for launchers that start games via anticheat/child processes. |
| **1.11.0** | Polish + English UI | UI language follows Windows, switchable in Settings; all strings moved into one table. | The author's machine is Polish; likely the top request from anyone you share the exe with. |
| **1.12.0** | Crash guard & diagnostics | Catches unhandled UI exceptions -> restores Windows settings, logs to `%APPDATA%\Optimizer\logs\`, offers "Copy diagnostics" and re-applies on next start. | Hardening release after the feature-heavy 1.9/1.10 bets. |
| **1.13.0** | Look & feel pass | Light theme option, accent colour choice, compact window mode; refreshed screenshots and README. | Polish once the feature set is settled. |

## Sequencing notes

- 1.4.0 and 1.9.0 are the two bigger bets (new engine code, new self-tests) — the rest are 1-file or
  dialog-sized changes.
- 1.4.0, 1.4.1, 1.5.0, 1.6.0, 1.7.0 and 1.7.1 are already published (tags `v1.4.0`, `v1.4.1`, `v1.5.0`, `v1.6.0`, `v1.7.0`, `v1.7.1`). Next up: **1.8.0**.
