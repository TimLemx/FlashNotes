using Avalonia.Threading;

namespace FlashNotes.Views;

/// <summary>Bell button plus reminder menu. State and logic: <see cref="ViewModels.ReminderViewModel"/>.</summary>
public partial class ReminderView : HeaderMenuView
{
    public ReminderView()
    {
        InitializeComponent();
        AttachMenu(MenuButton);
    }

    /// <summary>Typing right away ("20m" Enter) should work without clicking into the box first.</summary>
    protected override void OnMenuOpened() =>
        Dispatcher.UIThread.Post(() => CustomInput.Focus(), DispatcherPriority.Input);
}
