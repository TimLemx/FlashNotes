using System;
using System.Diagnostics.CodeAnalysis;
using FlashNotes.Services.Localization;

namespace FlashNotes.Services;

/// <summary>Registers a system-wide hotkey that works even when the app doesn't have focus.</summary>
public interface IGlobalHotKeyService : IDisposable
{
    /// <summary>Raised on the UI thread when the hotkey was pressed.</summary>
    event Action? Pressed;

    /// <summary>The currently registered hotkey, or <c>null</c> if none is active.</summary>
    HotKeyGesture? Current { get; }

    /// <summary>
    /// Registers <paramref name="gesture"/>, replacing any existing registration.
    /// Returns <c>false</c> if the hotkey is e.g. already taken by another program.
    /// </summary>
    bool TryBind(HotKeyGesture gesture, [NotNullWhen(false)] out string? error);
}

/// <summary>Fallback for platforms without an implementation (the app stays usable via the tray).</summary>
public sealed class NullGlobalHotKeyService : IGlobalHotKeyService
{
    /// <summary>Never raised – subscriptions are simply ignored.</summary>
    public event Action? Pressed
    {
        add { }
        remove { }
    }

    public HotKeyGesture? Current => null;

    public bool TryBind(HotKeyGesture gesture, [NotNullWhen(false)] out string? error)
    {
        error = Loc.T("HotKey.Error.Unsupported");
        return false;
    }

    public void Dispose()
    {
    }
}
