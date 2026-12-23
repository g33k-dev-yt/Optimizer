using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Optimizer
{
    /// <summary>
    /// Global one-key hotkey (no modifiers). Off by default; when it is switched on without a key the
    /// app picks a free, keyboard-safe key itself, refuses keys that produce typed text (a global hotkey
    /// swallows its key in every app), ignores key repeat and never fires while Optimizer's own window is in front.
    /// </summary>
    public static class Hotkeys
    {
        public const int WmHotkey = 0x0312;
        public const int Id = 0x4F50; // "OP"
        /// <summary>A held key repeats WM_HOTKEY; presses closer together than this are treated as one.</summary>
        public const int RepeatGuardMs = 350;

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll")]
        static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        /// <summary>
        /// True when the app in front belongs to Optimizer (its own window or one of its dialogs).
        /// The hotkey never fires then, so Optimizer cannot be toggled by a key meant for the app being used.
        /// </summary>
        public static bool IsForegroundOwnedByUs()
        {
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return false;
                uint pid;
                GetWindowThreadProcessId(fg, out pid);
                return pid == (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            }
            catch { return false; }
        }

        // keys tried, in order, when the user switches the hotkey on without choosing one.
        // Pause and Scroll Lock are the least used keys on a full keyboard; F9 / F10 / F8 / F7 follow.
        public static readonly int[] AutoPickOrder = new int[] { 0x13, 0x91, 0x78, 0x79, 0x77, 0x76, 0x75 };

        // ---- registration (one hotkey at a time, id Hotkeys.Id)

        public static bool TryRegister(IntPtr hwnd, int vk)
        {
            return TryRegisterEx(hwnd, Id, vk);
        }

        /// <summary>Registers a key under a custom id (used by the self-test to prove duplicate keys are refused).</summary>
        public static bool TryRegisterEx(IntPtr hwnd, int id, int vk)
        {
            if (hwnd == IntPtr.Zero || vk <= 0) return false;
            try { return RegisterHotKey(hwnd, id, 0, (uint)vk); }
            catch { return false; }
        }

        public static void Unregister(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            try { UnregisterHotKey(hwnd, Id); } catch { }
        }

        public static void UnregisterEx(IntPtr hwnd, int id)
        {
            if (hwnd == IntPtr.Zero) return;
            try { UnregisterHotKey(hwnd, id); } catch { }
        }

        /// <summary>
        /// Picks the first key from AutoPickOrder that Windows lets us register right now. The successful
        /// registration is kept (the caller owns it until Unregister). Returns 0 when every candidate is taken.
        /// </summary>
        public static int PickFreeKey(IntPtr hwnd)
        {
            Unregister(hwnd);
            for (int i = 0; i < AutoPickOrder.Length; i++)
            {
                if (TryRegister(hwnd, AutoPickOrder[i])) return AutoPickOrder[i];
            }
            return 0;
        }

        // ---- smart guards

        /// <summary>
        /// True for keys that are safe as a global single-key hotkey: they do not type text, toggle a lock
        /// or click. Function keys, Pause, Scroll Lock, Print Screen, navigation keys and media keys qualify.
        /// </summary>
        public static bool IsSafeKey(int vk)
        {
            if (vk <= 0 || vk > 0xFE) return false;
            if (vk >= 0x70 && vk <= 0x87) return true;              // F1 - F24
            switch (vk)
            {
                case 0x13: // Pause
                case 0x1B: // Esc
                case 0x2C: // Print Screen
                case 0x2D: // Insert
                case 0x2E: // Delete
                case 0x21: case 0x22: case 0x23: case 0x24: // Page Up/Down, End, Home
                case 0x25: case 0x26: case 0x27: case 0x28: // arrows
                case 0x91: // Scroll Lock
                case 0x6A: case 0x6B: case 0x6D: case 0x6F: // numpad * + - /
                case 0xAD: case 0xAE: case 0xAF: case 0xB0: case 0xB1: case 0xB2: case 0xB3: // media keys
                case 0xA6: case 0xA7: case 0xA8: case 0xA9: case 0xAA: case 0xAB: case 0xAC: // browser keys
                case 0xB4: case 0xB5: case 0xB6: case 0xB7: // launch mail / media / app 1 / app 2
                    return true;
            }
            return false;
        }

        /// <summary>Empty when the key can be used; otherwise a short explanation for the user.</summary>
        public static string RejectReason(int vk)
        {
            if (vk <= 0) return "Press a key to use.";
            if (vk == 0x10 || vk == 0x11 || vk == 0x12 || vk == 0x5B || vk == 0x5C)
                return "That is a modifier key \u2014 pick one key such as Pause, Scroll Lock or F9.";
            if (IsSafeKey(vk)) return "";
            if (vk == 0x14 || vk == 0x90)
                return "Caps Lock and Num Lock switch on every press \u2014 pick a function key, Pause or Scroll Lock.";
            if (vk <= 0x06)
                return "Mouse buttons cannot be used here \u2014 pick a key on the keyboard.";
            return "That key types text, so making it the global hotkey would stop it working in every app. Pick a function key, Pause, Scroll Lock or a media key.";
        }

        // ---- repeat guard

        static long lastFireTicks = long.MinValue / 2;

        /// <summary>True when this WM_HOTKEY is a repeat of the one just handled (key held down).</summary>
        public static bool IsRepeat(long nowMs)
        {
            bool repeat = nowMs - lastFireTicks < RepeatGuardMs;
            lastFireTicks = nowMs;
            return repeat;
        }

        public static void ResetRepeat()
        {
            lastFireTicks = long.MinValue / 2;
        }

        // ---- names

        public static string KeyName(int vk)
        {
            if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x70 + 1).ToString(CultureInfo.InvariantCulture);
            switch (vk)
            {
                case 0x13: return "Pause";
                case 0x1B: return "Esc";
                case 0x2C: return "Print Screen";
                case 0x2D: return "Insert";
                case 0x2E: return "Delete";
                case 0x21: return "Page Up";
                case 0x22: return "Page Down";
                case 0x23: return "End";
                case 0x24: return "Home";
                case 0x25: return "Left Arrow";
                case 0x26: return "Up Arrow";
                case 0x27: return "Right Arrow";
                case 0x28: return "Down Arrow";
                case 0x91: return "Scroll Lock";
                case 0x6A: return "Numpad *";
                case 0x6B: return "Numpad +";
                case 0x6D: return "Numpad -";
                case 0x6F: return "Numpad /";
                case 0xAD: return "Mute";
                case 0xAE: return "Volume Down";
                case 0xAF: return "Volume Up";
                case 0xB0: return "Media Next";
                case 0xB1: return "Media Previous";
                case 0xB2: return "Media Stop";
                case 0xB3: return "Play / Pause";
                case 0xA6: return "Browser Back";
                case 0xA7: return "Browser Forward";
                case 0xA8: return "Browser Refresh";
                case 0xA9: return "Browser Stop";
                case 0xAA: return "Browser Search";
                case 0xAB: return "Browser Favourites";
                case 0xAC: return "Browser Home";
                case 0xB4: return "Launch Mail";
                case 0xB5: return "Launch Media";
                case 0xB6: return "Launch App 1";
                case 0xB7: return "Launch App 2";
            }
            if (vk >= 0x41 && vk <= 0x5A) return ((char)('A' + (vk - 0x41))).ToString();
            if (vk >= 0x30 && vk <= 0x39) return ((char)('0' + (vk - 0x30))).ToString();
            if (vk == 0x20) return "Space";
            return "Key 0x" + vk.ToString("X2", CultureInfo.InvariantCulture);
        }

        // ---- actions

        public const string ActionToggle = "toggle";
        public const string ActionWindow = "window";
        public const string ActionPreset = "preset";

        public static readonly string[] Actions = new string[] { ActionToggle, ActionWindow, ActionPreset };

        public static string CleanAction(string action)
        {
            if (action == ActionWindow || action == ActionPreset || action == ActionToggle) return action;
            return ActionToggle;
        }

        public static string ActionLabel(string action)
        {
            switch (CleanAction(action))
            {
                case ActionWindow: return "Show / hide Optimizer";
                case ActionPreset: return "Next preset";
                default: return "Toggle boost on / off";
            }
        }

        /// <summary>"Pause \u00B7 Toggle boost on / off" style summary for tooltips and the notice line.</summary>
        public static string Summary(int vk, string action)
        {
            if (vk <= 0) return "No key chosen";
            return KeyName(vk) + " \u00B7 " + ActionLabel(action);
        }
    }
}
