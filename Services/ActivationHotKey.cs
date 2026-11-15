using System;

namespace FlashNotes.Services;

/// <summary>
/// The app's global hotkey: parse the text from the settings, register it and restore the
/// previous one on failure. The only place that can do this – app, settings and footer just
/// listen to <see cref="Changed"/>.
/// </summary>
public sealed class ActivationHotKey : IDisposable
{
    private readonly IGlobalHotKeyService service;

    public ActivationHotKey(IGlobalHotKeyService service)
    {
        this.service = service;
        service.Pressed += () => Pressed?.Invoke();
    }

    /// <summary>Hotkey pressed (on the UI thread).</summary>
    public event Action? Pressed;

    /// <summary>A new hotkey is active.</summary>
    public event Action<HotKeyGesture>? Changed;

    /// <summary>The active hotkey, or <c>null</c> if none could be registered.</summary>
    public HotKeyGesture? Current => service.Current;

    /// <summary>
    /// Activates <paramref name="text"/> (e.g. "Ctrl+Alt+N"). Returns <c>null</c> on success,
    /// otherwise an error message for the UI – the previous hotkey then stays active.
    /// </summary>
    public string? TryApply(string? text)
    {
        if (!HotKeyGesture.TryParse(text, out var gesture, out var parseError))
            return parseError;

        var previous = service.Current;
        if (!service.TryBind(gesture, out var bindError))
        {
            // TryBind already released the old registration – restore it.
            if (previous is not null)
                service.TryBind(previous, out _);

            return bindError;
        }

        Changed?.Invoke(gesture);
        return null;
    }

    public void Dispose() => service.Dispose();
}
