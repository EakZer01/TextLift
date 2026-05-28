using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace TextLift.Core
{
    /// <summary>
    /// Runtime light/dark theming. The app defines a fixed set of named SolidColorBrush
    /// resources in App.xaml; every window references them via StaticResource. Because the
    /// brush instances are shared and not frozen, mutating each brush's Color here repaints
    /// the whole UI live — no resource-dictionary swap or DynamicResource needed.
    ///
    /// "System" reads the current Windows apps theme from the registry.
    /// </summary>
    public static class ThemeManager
    {
        // Brush resource keys defined in App.xaml -> color per theme.
        private static readonly Dictionary<string, string> Light = new Dictionary<string, string>
        {
            { "BgBrush",            "#FFFFFF" },
            { "PanelBrush",         "#FAFAFA" },
            { "SeparatorBrush",     "#F0F0F0" },
            { "AccentBrush",        "#1E90FF" },
            { "TextPrimaryBrush",   "#1A1A1A" },
            { "TextSecondaryBrush", "#6B6B6B" },
            { "ControlBorderBrush", "#D0D0D0" },
            { "ButtonBgBrush",      "#FFFFFF" },
            { "ButtonHoverBrush",   "#F5F5F5" },
            { "ButtonPressedBrush", "#E8E8E8" },
        };

        private static readonly Dictionary<string, string> Dark = new Dictionary<string, string>
        {
            { "BgBrush",            "#1E1E1E" },
            { "PanelBrush",         "#252526" },
            { "SeparatorBrush",     "#333337" },
            { "AccentBrush",        "#3B9EFF" },
            { "TextPrimaryBrush",   "#E8E8E8" },
            { "TextSecondaryBrush", "#A0A0A0" },
            { "ControlBorderBrush", "#3F3F46" },
            { "ButtonBgBrush",      "#2D2D30" },
            { "ButtonHoverBrush",   "#3A3A3D" },
            { "ButtonPressedBrush", "#454548" },
        };

        /// <summary>Apply a theme by name: "Light", "Dark", or "System" (default).</summary>
        public static void Apply(string theme)
        {
            try
            {
                var palette = ResolveDark(theme) ? Dark : Light;
                var app = Application.Current;
                if (app == null) return;

                foreach (var kv in palette)
                {
                    if (app.Resources[kv.Key] is SolidColorBrush brush)
                    {
                        var color = (Color)ColorConverter.ConvertFromString(kv.Value);
                        // Brushes from XAML resources aren't frozen, so this mutates in place.
                        if (!brush.IsFrozen) brush.Color = color;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error("Failed to apply theme '" + theme + "'", ex);
            }
        }

        public static bool IsDarkEffective(string theme) => ResolveDark(theme);

        private static bool ResolveDark(string theme)
        {
            if (string.Equals(theme, "Dark", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(theme, "Light", StringComparison.OrdinalIgnoreCase)) return false;
            return IsSystemDark(); // "System" or anything unrecognized.
        }

        /// <summary>Read the Windows "apps" theme. AppsUseLightTheme==0 means dark.</summary>
        private static bool IsSystemDark()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false))
                {
                    if (key?.GetValue("AppsUseLightTheme") is int v) return v == 0;
                }
            }
            catch { /* default to light on any failure */ }
            return false;
        }
    }
}
