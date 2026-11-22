using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using FlashNotes.ViewModels;

namespace FlashNotes.Views;

/// <summary>
/// Reorders the tabs by dragging, like in a browser: the tab moves live while dragging, the order
/// is saved on release. Pinned tabs stay within the pinned group (see
/// <see cref="MainWindowViewModel.MoveNote"/>).
///
/// Plain pointer events instead of Avalonia's <c>DragDrop</c>: that runs an OLE drag loop on
/// Windows (other cursor, other apps as drop targets) – far too heavy for moving a tab a bit.
/// </summary>
internal sealed class TabDragController
{
    /// <summary>Movement before a press becomes a drag – below that it stays a click.</summary>
    private const double DragThreshold = 5;

    private readonly ListBox tabs;
    private readonly MainWindowViewModel viewModel;

    /// <summary>The pressed tab; <c>null</c> = no press in progress.</summary>
    private NoteViewModel? pressedNote;

    private Point pressPoint;

    /// <summary>Where in the tab it was grabbed, so the tab stays under the cursor at that spot.</summary>
    private double grabOffset;

    private bool dragging;

    public TabDragController(ListBox tabs, MainWindowViewModel viewModel)
    {
        this.tabs = tabs;
        this.viewModel = viewModel;

        // handledEventsToo: the ListBoxItem already handles the press to select the tab.
        tabs.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Bubble, handledEventsToo: true);
        tabs.AddHandler(InputElement.PointerMovedEvent, OnPointerMoved, RoutingStrategies.Bubble, handledEventsToo: true);
        tabs.AddHandler(InputElement.PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        tabs.PointerCaptureLost += (_, _) => EndDrag();
    }

    /// <summary>A tab was dropped (not raised for a plain click).</summary>
    public event Action? Dropped;

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        pressedNote = null;

        if (!e.GetCurrentPoint(tabs).Properties.IsLeftButtonPressed || tabs.ItemsPanelRoot is not { } panel)
            return;

        // Star and ✕ are buttons – pressing them should click, not start a drag.
        var source = e.Source as Visual;
        if (source?.FindAncestorOfType<Button>(includeSelf: true) is not null)
            return;

        if (source?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { DataContext: NoteViewModel note } item)
            return;

        pressedNote = note;
        pressPoint = e.GetPosition(panel);
        grabOffset = pressPoint.X - item.Bounds.X;
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (pressedNote is not { } note || tabs.ItemsPanelRoot is not { } panel)
            return;

        if (!e.GetCurrentPoint(tabs).Properties.IsLeftButtonPressed)
        {
            EndDrag();
            return;
        }

        var position = e.GetPosition(panel);
        if (!dragging)
        {
            var delta = position - pressPoint;
            if (Math.Abs(delta.X) < DragThreshold && Math.Abs(delta.Y) < DragThreshold)
                return;

            dragging = true;

            // Capture on the ListBox, not on the tab: moving the item in the collection may
            // recreate its container, which would end a capture held by the tab itself.
            e.Pointer.Capture(tabs);
        }

        e.Handled = true;

        if (FindSlot(note, position.X - grabOffset) is { } index)
            viewModel.MoveNote(note, index);
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!dragging)
        {
            pressedNote = null;
            return;
        }

        e.Handled = true;
        e.Pointer.Capture(null);
        EndDrag();
    }

    private void EndDrag()
    {
        var wasDragging = dragging;
        dragging = false;
        pressedNote = null;

        if (!wasDragging)
            return;

        viewModel.SaveTabOrder();
        Dropped?.Invoke();
    }

    /// <summary>
    /// The position at which the dragged tab would start closest to <paramref name="left"/>.
    /// Computed from the widths of the other tabs rather than "which tab is under the cursor":
    /// with tabs of different widths the latter swaps a narrow tab back and forth over a wide
    /// one, because after each swap the cursor is over the other tab again.
    /// <c>null</c> while a container has no layout yet (just recreated after a move).
    /// </summary>
    private int? FindSlot(NoteViewModel note, double left)
    {
        var notes = viewModel.Notes;
        var draggedIndex = notes.IndexOf(note);
        if (draggedIndex < 0 || tabs.ContainerFromIndex(draggedIndex) is not { } dragged)
            return null;

        var slotLeft = 0.0;
        var bestIndex = 0;
        var bestDistance = double.MaxValue;
        var slot = 0;

        for (var i = 0; i <= notes.Count; i++)
        {
            if (i == draggedIndex)
                continue;

            // Slot "before tab i" (or after the last one).
            var distance = Math.Abs(slotLeft + dragged.Margin.Left - left);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestIndex = slot;
            }

            if (i == notes.Count)
                break;

            if (tabs.ContainerFromIndex(i) is not { Bounds.Width: > 0 } other)
                return null;

            slotLeft += other.Bounds.Width + other.Margin.Left + other.Margin.Right;
            slot++;
        }

        return bestIndex;
    }
}
