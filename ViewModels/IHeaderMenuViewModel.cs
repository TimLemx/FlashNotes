using System;

namespace FlashNotes.ViewModels;

/// <summary>
/// View model behind a menu in the header (bell, clock). Lets the view model end the menu
/// (e.g. after a time was chosen) without knowing anything about popups – the view
/// (<see cref="Views.HeaderMenuView"/>) closes it.
/// </summary>
public interface IHeaderMenuViewModel
{
    /// <summary>The menu's job is done: close it and return to the editor.</summary>
    event Action? CloseRequested;

    /// <summary>Called right before the menu opens – time to refresh what depends on "now".</summary>
    void OnMenuOpening();
}
