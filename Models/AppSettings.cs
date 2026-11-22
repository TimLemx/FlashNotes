using System;
using System.Collections.Generic;

namespace FlashNotes.Models;

/// <summary>
/// User settings from <c>%LOCALAPPDATA%\FlashNotes\settings.json</c>.
/// The file is created with these defaults on first launch and may also be edited by hand;
/// normally it is changed through the settings dialog.
/// "Start with Windows" deliberately isn't stored here, only in the registry (see AutoStart).
/// </summary>
public sealed class AppSettings
{
    /// <summary>Global hotkey, e.g. "Ctrl+Shift+Space" or "Ctrl+Alt+N".</summary>
    public string HotKey { get; set; } = "Ctrl+Shift+Space";

    /// <summary>Create a new, empty note on activation instead of opening the last one.</summary>
    public bool NewNoteOnActivate { get; set; }

    /// <summary>
    /// The window's X (and Alt+F4) quits FlashNotes. Default: only hides the window – FlashNotes
    /// keeps running in the tray and stays reachable via the hotkey.
    /// </summary>
    public bool CloseButtonExits { get; set; }

    /// <summary>Code of a language file in Assets/Lang ("en", "de", …). English by default.</summary>
    public string Language { get; set; } = "en";

    /// <summary>Light (default), dark or like Windows.</summary>
    public AppTheme Theme { get; set; } = AppTheme.Light;

    /// <summary>While the window is open, it appears in the taskbar and Alt+Tab.</summary>
    public bool ShowInTaskbar { get; set; } = true;

    public double WindowWidth { get; set; } = 960;

    public double WindowHeight { get; set; } = 600;

    /// <summary>Last edited note, so the hotkey picks up where you left off.</summary>
    public string? LastNoteId { get; set; }

    /// <summary>
    /// Tab order as note ids (set by dragging tabs). Notes missing here – e.g. older files or
    /// notes created since – follow after the listed ones in creation order; ids of notes that
    /// no longer exist are ignored. Pinned tabs always come first regardless.
    /// Stored here rather than in every note file so a drag rewrites one file, not all notes.
    /// </summary>
    public List<string> TabOrder { get; set; } = [];

    /// <summary>Stopwatch: start of the current run, <c>null</c> = paused/stopped. A start time
    /// instead of a counter, so the stopwatch keeps running across hiding, restarts and sleep.</summary>
    public DateTimeOffset? StopwatchStartedUtc { get; set; }

    /// <summary>Stopwatch: time of all earlier runs before the last pause, in milliseconds.</summary>
    public long StopwatchElapsedMs { get; set; }
}
