namespace FlashNotes.Views;

/// <summary>Clock button plus stopwatch menu. State and logic: <see cref="ViewModels.StopwatchViewModel"/>.</summary>
public partial class StopwatchView : HeaderMenuView
{
    public StopwatchView()
    {
        InitializeComponent();
        AttachMenu(MenuButton);
    }
}
