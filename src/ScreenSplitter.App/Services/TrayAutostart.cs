// ============================================================================
//  ScreenSplitter - per-user autostart of the tray application (HKCU Run key)
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//  The layout itself is restored by the Windows service at boot (before
//  logon). This entry only starts the tray icon/editor after logon.
// ============================================================================
using Microsoft.Win32;
using ScreenSplitter.Core;

namespace ScreenSplitter.App.Services;

internal static class TrayAutostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "ScreenSplitter";

    public static void Set(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (enabled)
            {
                string exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "ScreenSplitter.exe");
                key.SetValue(ValueName, $"\"{exe}\" --tray");
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            Log.Warn("Tray autostart could not be changed: " + ex.Message);
        }
    }
}
