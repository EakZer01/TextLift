using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace TextLift.Core
{
    /// <summary>
    /// Registers a single global system-wide hotkey via user32 RegisterHotKey.
    /// Listens for WM_HOTKEY through an invisible HwndSource.
    /// </summary>
    public sealed class HotkeyManager : IDisposable
    {
        private const int WM_HOTKEY = 0x0312;
        private const int HOTKEY_ID = 0xB00B;

        [Flags]
        private enum ModKey : uint
        {
            None = 0,
            Alt = 0x0001,
            Control = 0x0002,
            Shift = 0x0004,
            Win = 0x0008,
            NoRepeat = 0x4000
        }

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private HwndSource _source;
        private bool _registered;

        public event EventHandler HotkeyPressed;

        public HotkeyManager()
        {
            // Create an invisible message-only window source so we receive WM_HOTKEY
            // without needing a visible WPF window to be alive.
            var parameters = new HwndSourceParameters("TextLift.HotkeyHost")
            {
                Width = 0,
                Height = 0,
                PositionX = 0,
                PositionY = 0,
                WindowStyle = 0,
                ExtendedWindowStyle = 0,
                ParentWindow = new IntPtr(-3) // HWND_MESSAGE — message-only window
            };
            _source = new HwndSource(parameters);
            _source.AddHook(HwndHook);
        }

        public bool Register(string modifiers, string key)
        {
            Unregister();
            if (_source == null) return false;

            var mods = ParseModifiers(modifiers);
            var vk = ParseKey(key);
            if (vk == 0) return false;

            _registered = RegisterHotKey(_source.Handle, HOTKEY_ID, (uint)(mods | ModKey.NoRepeat), vk);
            return _registered;
        }

        public void Unregister()
        {
            if (_registered && _source != null)
            {
                UnregisterHotKey(_source.Handle, HOTKEY_ID);
                _registered = false;
            }
        }

        private IntPtr HwndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID)
            {
                HotkeyPressed?.Invoke(this, EventArgs.Empty);
                handled = true;
            }
            return IntPtr.Zero;
        }

        private static ModKey ParseModifiers(string modifiers)
        {
            var result = ModKey.None;
            if (string.IsNullOrWhiteSpace(modifiers)) return result;
            foreach (var token in modifiers.Split('+'))
            {
                var t = token.Trim().ToLowerInvariant();
                if (t == "ctrl" || t == "control") result |= ModKey.Control;
                else if (t == "shift") result |= ModKey.Shift;
                else if (t == "alt") result |= ModKey.Alt;
                else if (t == "win" || t == "windows") result |= ModKey.Win;
            }
            return result;
        }

        private static uint ParseKey(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return 0;
            if (Enum.TryParse<Key>(key, true, out var wpfKey))
            {
                return (uint)KeyInterop.VirtualKeyFromKey(wpfKey);
            }
            // Allow single letters/digits not directly matching enum
            if (key.Length == 1)
            {
                var c = char.ToUpperInvariant(key[0]);
                if (c >= 'A' && c <= 'Z') return c;
                if (c >= '0' && c <= '9') return c;
            }
            return 0;
        }

        /// <summary>
        /// Build a human-readable hotkey label from a WPF KeyEventArgs.
        /// Returns null if the press doesn't include a non-modifier key.
        /// </summary>
        public static bool TryCapture(KeyEventArgs e, out string modifiers, out string key)
        {
            modifiers = null;
            key = null;

            var pressed = e.Key == Key.System ? e.SystemKey : e.Key;
            // Ignore pure-modifier key presses
            if (pressed == Key.LeftCtrl || pressed == Key.RightCtrl ||
                pressed == Key.LeftShift || pressed == Key.RightShift ||
                pressed == Key.LeftAlt || pressed == Key.RightAlt ||
                pressed == Key.LWin || pressed == Key.RWin)
                return false;

            var mods = new List<string>();
            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control) mods.Add("Ctrl");
            if ((Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift) mods.Add("Shift");
            if ((Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.Alt) mods.Add("Alt");
            if ((Keyboard.Modifiers & ModifierKeys.Windows) == ModifierKeys.Windows) mods.Add("Win");

            if (mods.Count == 0) return false;

            modifiers = string.Join("+", mods);
            key = pressed.ToString();
            return true;
        }

        public void Dispose()
        {
            Unregister();
            if (_source != null)
            {
                _source.RemoveHook(HwndHook);
                _source.Dispose();
                _source = null;
            }
        }
    }
}
