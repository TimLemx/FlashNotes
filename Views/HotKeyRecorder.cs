using System;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using FlashNotes.Services;

namespace FlashNotes.Views;

/// <summary>
/// Field for recording a keyboard shortcut: a click starts recording (via <c>Command</c>), the
/// next key press with a main key is sent as text like "Ctrl+Alt+N" to
/// <see cref="RecordedCommand"/>, Esc sends <c>null</c>. Whether it's a valid hotkey is checked
/// by the view model – this control only translates keys.
/// </summary>
public sealed class HotKeyRecorder : Button
{
    public static readonly StyledProperty<bool> IsRecordingProperty =
        AvaloniaProperty.Register<HotKeyRecorder, bool>(nameof(IsRecording), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<ICommand?> RecordedCommandProperty =
        AvaloniaProperty.Register<HotKeyRecorder, ICommand?>(nameof(RecordedCommand));

    /// <summary>
    /// Releasing the recorded key must not reach the button anymore: a button clicks on
    /// Space KeyUp – recording would restart immediately.
    /// </summary>
    private bool swallowRelease;

    protected override Type StyleKeyOverride => typeof(Button);

    public bool IsRecording
    {
        get => GetValue(IsRecordingProperty);
        set => SetValue(IsRecordingProperty, value);
    }

    public ICommand? RecordedCommand
    {
        get => GetValue(RecordedCommandProperty);
        set => SetValue(RecordedCommandProperty, value);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!IsRecording)
        {
            base.OnKeyDown(e);
            return;
        }

        e.Handled = true;

        // Wait through modifier-only presses (Ctrl down, no main key yet).
        if (IsModifierKey(e.Key))
            return;

        swallowRelease = true;
        var gesture = e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None
            ? null
            : HotKeyGesture.Format(e.Key, e.KeyModifiers);

        RecordedCommand?.Execute(gesture);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (!IsRecording && !swallowRelease)
        {
            base.OnKeyUp(e);
            return;
        }

        e.Handled = true;
        if (!IsModifierKey(e.Key))
            swallowRelease = false;
    }

    /// <summary>Without focus the keys would never arrive here – so better end the recording.</summary>
    protected override void OnLostFocus(RoutedEventArgs e)
    {
        base.OnLostFocus(e);

        if (IsRecording)
            RecordedCommand?.Execute(null);
    }

    private static bool IsModifierKey(Key key) =>
        key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;
}
