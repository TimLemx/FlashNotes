using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace FlashNotes.Services;

/// <summary>Opens folders, files and links with their default program.</summary>
public static class ShellLauncher
{
    public static void Open(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            // No default program registered – no reason to disturb the app.
        }
    }

    /// <summary>
    /// Only opens real web and mail links. A link in a note must never be able to launch a
    /// program or a local file, even if it comes from e.g. pasted text.
    /// </summary>
    public static bool TryOpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https" or "mailto"))
            return false;

        Open(uri.AbsoluteUri);
        return true;
    }
}
