using System;

namespace FlashNotes.Services.Win32;

/// <summary>
/// Really brings a window to the foreground.
///
/// Windows only allows <c>SetForegroundWindow</c> with restrictions – otherwise a process
/// without input focus merely gets a flashing taskbar button. The proven workaround: briefly
/// attach to the input queue of the current foreground window, activate, then detach again.
/// </summary>
internal static class ForegroundWindowHelper
{
    /// <summary>
    /// Is the input focus still somewhere in this process?
    ///
    /// Deliberately checked per process rather than per window: context menus, tooltips and the
    /// slash menu are separate top-level windows and still count as "FlashNotes is in front".
    /// </summary>
    internal static bool ForegroundBelongsToCurrentProcess()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero)
            return false;

        NativeMethods.GetWindowThreadProcessId(foreground, out var processId);
        return processId == (uint)Environment.ProcessId;
    }

    internal static void Activate(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero)
            return;

        NativeMethods.ShowWindow(hWnd, NativeMethods.IsIconic(hWnd)
            ? NativeMethods.SW_RESTORE
            : NativeMethods.SW_SHOW);

        if (NativeMethods.SetForegroundWindow(hWnd) && NativeMethods.GetForegroundWindow() == hWnd)
            return;

        var foreground = NativeMethods.GetForegroundWindow();
        var foregroundThread = foreground == IntPtr.Zero
            ? 0
            : NativeMethods.GetWindowThreadProcessId(foreground, out _);
        var ownThread = NativeMethods.GetCurrentThreadId();

        var attached = foregroundThread != 0
                       && foregroundThread != ownThread
                       && NativeMethods.AttachThreadInput(ownThread, foregroundThread, true);
        try
        {
            NativeMethods.BringWindowToTop(hWnd);
            NativeMethods.SetForegroundWindow(hWnd);
            NativeMethods.SetFocus(hWnd);
        }
        finally
        {
            if (attached)
                NativeMethods.AttachThreadInput(ownThread, foregroundThread, false);
        }
    }
}
