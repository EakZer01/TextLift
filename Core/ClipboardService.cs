using System;
using System.Threading;
using System.Windows;

namespace TextLift.Core
{
    public static class ClipboardService
    {
        /// <summary>
        /// Set clipboard text on the UI/STA thread with a couple of retries —
        /// Clipboard is a shared resource and other processes may hold the lock briefly.
        /// </summary>
        public static bool SetText(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;

            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null) return false;

            bool ok = false;
            dispatcher.Invoke(() =>
            {
                for (var attempt = 0; attempt < 5; attempt++)
                {
                    try
                    {
                        Clipboard.SetDataObject(text, true);
                        ok = true;
                        return;
                    }
                    catch (Exception ex)
                    {
                        if (attempt == 4) Logger.Error("Clipboard SetText failed after retries", ex);
                        Thread.Sleep(40);
                    }
                }
            });
            return ok;
        }
    }
}
