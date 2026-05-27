using System;
using System.Reflection;
using Microsoft.Win32;

namespace TextLift.Core
{
    public static class StartupService
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "TextLift";

        public static bool IsEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey, false))
                {
                    return key?.GetValue(ValueName) is string s && !string.IsNullOrWhiteSpace(s);
                }
            }
            catch { return false; }
        }

        public static void SetEnabled(bool enabled)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey, true)
                                 ?? Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (key == null) return;
                    if (enabled)
                    {
                        var exe = Assembly.GetEntryAssembly()?.Location;
                        if (!string.IsNullOrWhiteSpace(exe))
                            key.SetValue(ValueName, "\"" + exe + "\"");
                    }
                    else
                    {
                        if (key.GetValue(ValueName) != null)
                            key.DeleteValue(ValueName, false);
                    }
                }
            }
            catch
            {
                // Best-effort; running without admin is fine for HKCU but we don't want to crash.
            }
        }
    }
}
