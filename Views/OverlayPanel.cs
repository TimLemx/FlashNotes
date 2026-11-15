using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace FlashNotes.Views;

/// <summary>
/// Base for overlays covering the whole window (help, settings). When shown, the overlay takes
/// keyboard focus – otherwise it would stay in the editor behind it and everything typed would
/// invisibly end up in the note. Focus returns to the editor via the view model on close.
/// </summary>
public abstract class OverlayPanel : UserControl
{
    protected OverlayPanel() => Focusable = true;

    protected override Type StyleKeyOverride => typeof(UserControl);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        // Only focusable after the layout pass, hence one tick later.
        if (change.Property == IsVisibleProperty && IsVisible)
            Dispatcher.UIThread.Post(() => Focus(), DispatcherPriority.Input);
    }
}
