using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using FlashNotes.ViewModels;

namespace FlashNotes.Views;

/// <summary>
/// Base for the header buttons that open a menu (clock, bell): a button with a
/// <see cref="Flyout"/> – Avalonia's built-in "button opens a popup", which already handles
/// toggling, placement and closing on a click elsewhere. This class adds what both menus
/// share on top:
/// <list type="bullet">
/// <item>the view model is told before opening (<see cref="IHeaderMenuViewModel.OnMenuOpening"/>)
/// and can close the menu itself (<see cref="IHeaderMenuViewModel.CloseRequested"/>),</item>
/// <item>Esc closes only the menu, not the window,</item>
/// <item>a click on an empty spot in the menu stays there – otherwise it would bubble up to the
/// header (the menu is a logical child of it) and start dragging the window.</item>
/// </list>
/// </summary>
public abstract class HeaderMenuView : UserControl
{
    private Flyout? flyout;
    private IHeaderMenuViewModel? menuViewModel;

    protected override Type StyleKeyOverride => typeof(UserControl);

    public bool IsMenuOpen => flyout?.IsOpen == true;

    /// <summary>Closes the menu; <c>false</c> if it wasn't open (Esc then moves on to the window).</summary>
    public bool CloseMenu()
    {
        if (!IsMenuOpen)
            return false;

        flyout!.Hide();
        return true;
    }

    /// <summary>To be called by subclasses after InitializeComponent with the button that carries the flyout.</summary>
    protected void AttachMenu(Button button)
    {
        flyout = button.Flyout as Flyout
                 ?? throw new InvalidOperationException($"{GetType().Name}: the button needs a <Flyout>.");

        flyout.Opening += (_, _) => menuViewModel?.OnMenuOpening();
        flyout.Opened += (_, _) => OnMenuOpened();

        if (flyout.Content is not Control content)
            return;

        content.AddHandler(PointerPressedEvent, (_, e) => e.Handled = true);
        content.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape && CloseMenu())
                e.Handled = true;
        }, RoutingStrategies.Tunnel);
    }

    /// <summary>The menu is visible – e.g. to put the focus into a text box.</summary>
    protected virtual void OnMenuOpened()
    {
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (menuViewModel is not null)
            menuViewModel.CloseRequested -= OnCloseRequested;

        menuViewModel = DataContext as IHeaderMenuViewModel;

        if (menuViewModel is not null)
            menuViewModel.CloseRequested += OnCloseRequested;
    }

    private void OnCloseRequested() => CloseMenu();
}
