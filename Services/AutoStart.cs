using System;
using System.Security;
using FlashNotes.Services.Localization;
using Microsoft.Win32;

namespace FlashNotes.Services;

/// <summary>
/// "Start with Windows" via <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c> –
/// the same entry Task Manager shows under "Startup apps". The registry is deliberately the only
/// source, with no field in settings.json: if someone disables FlashNotes in Task Manager, the
/// switch in the app should show that too.
/// </summary>
public static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>This is where Task Manager remembers whether a startup entry was disabled.</summary>
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    private const string ValueName = "FlashNotes";

    /// <summary>
    /// Passed by the Run entry: started at logon, the app stays silently in the tray. Started by
    /// hand (Start menu, double-click on the exe), it shows its window right away.
    /// </summary>
    private const string Argument = "--autostart";

    public static bool IsSupported => OperatingSystem.IsWindows();

    /// <summary><c>true</c> if Windows started this process at logon via the Run entry.</summary>
    public static bool LaunchedAtLogon =>
        Array.Exists(Environment.GetCommandLineArgs(), a => string.Equals(a, Argument, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Entries written by older versions have no <see cref="Argument"/> – the app would pop up
    /// at every logon. Rewrites an enabled entry in the current format; a disabled one is left alone.
    /// </summary>
    public static void UpgradeEntry()
    {
        if (!OperatingSystem.IsWindows() || !IsEnabled())
            return;

        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey);
            if (run?.GetValue(ValueName) is string command && !command.Contains(Argument, StringComparison.OrdinalIgnoreCase))
                SetEnabled(true);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException)
        {
            // Not worth bothering anyone: worst case, the window shows at logon.
        }
    }

    public static bool IsEnabled()
    {
        if (!OperatingSystem.IsWindows())
            return false;

        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey);
            if (run?.GetValue(ValueName) is not string)
                return false;

            // First byte even = enabled, odd = disabled in Task Manager.
            using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
            return approved?.GetValue(ValueName) is not byte[] { Length: > 0 } state || state[0] % 2 == 0;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Returns <c>null</c> on success, otherwise an error message for the UI.</summary>
    public static string? SetEnabled(bool enabled)
    {
        if (!OperatingSystem.IsWindows())
            return Loc.T("AutoStart.Error.Unsupported");

        try
        {
            using var run = Registry.CurrentUser.CreateSubKey(RunKey);

            if (enabled)
            {
                var exe = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exe))
                    return Loc.T("AutoStart.Error.NoPath");

                run.SetValue(ValueName, $"\"{exe}\" {Argument}");
            }
            else
            {
                run.DeleteValue(ValueName, throwOnMissingValue: false);
            }

            // Otherwise an earlier disable in Task Manager would keep the new entry silent.
            using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true);
            approved?.DeleteValue(ValueName, throwOnMissingValue: false);
            return null;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            return Loc.T("AutoStart.Error.Failed", ex.Message);
        }
    }
}
