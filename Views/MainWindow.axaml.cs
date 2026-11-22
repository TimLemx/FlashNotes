using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using FlashNotes.Services;
using FlashNotes.Services.Markdown;
using FlashNotes.Services.Localization;
using FlashNotes.Services.Win32;
using FlashNotes.ViewModels;

namespace FlashNotes.Views;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel viewModel;
    private readonly MarkdownEditorController markdown;

    /// <summary>Prevents the minimize signal from hiding the window again during <see cref="Hide"/>.</summary>
    private bool hiding;

    /// <summary>State before minimizing – showing again restores it (a maximized window stays maximized).</summary>
    private WindowState restoreState = WindowState.Normal;

    /// <summary>Only for Rider's XAML preview – at runtime the overload is always used.</summary>
    public MainWindow()
        : this(new MainWindowViewModel(new NoteStore(), new SettingsStore(), new ActivationHotKey(new NullGlobalHotKeyService())))
    {
    }

    public MainWindow(MainWindowViewModel viewModel)
    {
        this.viewModel = viewModel;
        DataContext = viewModel;

        InitializeComponent();

        Width = viewModel.RestoreWidth;
        Height = viewModel.RestoreHeight;

        markdown = new MarkdownEditorController(Editor, EditorHost);
        markdown.CountChanged += viewModel.SetTextCount;
        Editor.TextChanged += (_, _) => UpdatePlaceholderVisibility();
        SyncEditorDocument();

        viewModel.EditorFocusRequested += () => FocusEditor(moveCaretToEnd: false);
        viewModel.PropertyChanged += OnViewModelPropertyChanged;

        // After moving a tab: keep writing.
        new TabDragController(TabStrip, viewModel).Dropped += () => FocusEditor(moveCaretToEnd: false);

        // Intercept in the tunnel pass (runs before the bubble phase, before the key press even
        // reaches the focused control): otherwise AvaloniaEdit's TextArea swallows Escape
        // internally, so it never bubbles up to the window's OnKeyDown.
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);

        UpdateMaximizeButton();
        Loc.Instance.LanguageChanged += UpdateMaximizeButton;

        // The editor belongs to the view: the stopwatch only says what to insert.
        viewModel.Stopwatch.InsertRequested += text => MarkdownCommands.InsertAtCaret(Editor.TextArea, text);
    }

    /// <summary>Click on a reminder notification: show the window with that note.</summary>
    public void ShowNote(string noteId)
    {
        ShowAndFocus();
        viewModel.SelectNote(noteId);
    }

    /// <summary>Set by the app when quitting – only then does the window really close.</summary>
    public bool AllowClose { get; set; }

    /// <summary>The X (or Alt+F4) should quit the app (setting <see cref="Models.AppSettings.CloseButtonExits"/>).</summary>
    public event Action? QuitRequested;

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        // While recording a hotkey, every key (including Esc) belongs to the HotKeyRecorder.
        if (viewModel.Settings.IsRecordingHotKey)
            return;

        // Ctrl+Tab here instead of a KeyBinding: the tunnel pass runs before the editor's own Tab
        // handling and before Avalonia's focus navigation, which would otherwise move the focus
        // out of the editor. Not while an overlay covers the editor – switching notes behind it
        // would happen unseen.
        if (e.Key == Key.Tab && e.KeyModifiers == KeyModifiers.Control)
        {
            e.Handled = true;
            if (!viewModel.Settings.IsOpen && !viewModel.IsHelpOpen)
            {
                CloseHeaderMenus();
                viewModel.SelectNextNote();
            }

            return;
        }

        if (e.Key != Key.Escape)
            return;

        e.Handled = true;

        // Close from the inside out – only the last press hides the whole window, as you'd
        // expect from any dialog.
        if (!CloseHeaderMenus() && !markdown.CloseTopPopup() && !viewModel.CloseTopOverlay())
            HideToTray();
    }

    /// <summary>
    /// Bell and clock menu and the tab's right-click menu; <c>false</c> = none was open.
    /// Not short-circuited: closes all of them.
    /// </summary>
    private bool CloseHeaderMenus() => StopwatchView.CloseMenu() | ReminderView.CloseMenu() | CloseTabMenu();

    /// <summary>The right-click menu of a tab, while it is open.</summary>
    private ContextMenu? openTabMenu;

    private bool CloseTabMenu()
    {
        if (openTabMenu is not { IsOpen: true } menu)
            return false;

        menu.Close();
        return true;
    }

    private void OnTabMenuOpened(object? sender, RoutedEventArgs e) => openTabMenu = sender as ContextMenu;

    /// <summary>After the menu: keep writing.</summary>
    private void OnTabMenuClosed(object? sender, RoutedEventArgs e)
    {
        openTabMenu = null;
        FocusEditor(moveCaretToEnd: false);
    }

    /// <summary>Star on the tab or entry in its right-click menu.</summary>
    private void OnTogglePinClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;

        if (sender is Control { DataContext: NoteViewModel note })
            viewModel.TogglePin(note);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainWindowViewModel.SelectedNote))
            return;

        // A short null is not worth detaching the editor for: moving a tab (pinning) or closing
        // one briefly clears the ListBox selection before the next note is selected. Swapping to
        // null and back would reset the caret of the note being written in.
        if (viewModel.SelectedNote is null)
            Dispatcher.UIThread.Post(SyncEditorDocument);
        else
            SyncEditorDocument();
    }

    /// <summary>
    /// Attaches the editor to the <see cref="AvaloniaEdit.Document.TextDocument"/> of the currently
    /// selected note. AvaloniaEdit doesn't support simple text binding like TextBox – instead every
    /// note carries its own document, which only needs to be plugged in here.
    /// </summary>
    private void SyncEditorDocument()
    {
        Editor.Document = viewModel.SelectedNote?.Document;
        UpdatePlaceholderVisibility();
        markdown.OnDocumentSwapped();
    }

    private void UpdatePlaceholderVisibility() =>
        Placeholder.IsVisible = Editor.Document is null || Editor.Document.TextLength == 0;

    /// <summary>Show the window and really bring it to the foreground (hotkey, tray click).</summary>
    public void ShowAndFocus()
    {
        viewModel.PrepareForActivation();

        if (WindowState == WindowState.Minimized)
            WindowState = restoreState;

        if (!IsVisible)
            Show();

        Activate();

        if (OperatingSystem.IsWindows() && TryGetPlatformHandle() is { } handle)
            ForegroundWindowHelper.Activate(handle.Handle);

        // Showing means "keep writing" – so go to the end of the note.
        FocusEditor(moveCaretToEnd: true);
    }

    /// <summary>Collapse into the tray – write everything to disk first.</summary>
    public void HideToTray()
    {
        if (!IsVisible)
            return;

        markdown.CloseAllPopups();
        CloseHeaderMenus();
        viewModel.Settings.IsRecordingHotKey = false;

        RememberNormalSize();
        viewModel.FlushPending();

        hiding = true;
        try
        {
            Hide();
        }
        finally
        {
            hiding = false;
        }
    }

    private void FocusEditor(bool moveCaretToEnd)
    {
        // After Show() the layout isn't finished yet – wait one tick.
        Dispatcher.UIThread.Post(() =>
        {
            if (!IsVisible)
                return;

            // TextEditor.Focus() only forwards focus to the TextArea in OnGotFocus;
            // focusing the TextArea directly is more reliable when showing programmatically.
            Editor.TextArea.Focus();
            if (moveCaretToEnd)
                Editor.CaretOffset = Editor.Document?.TextLength ?? 0;
        }, DispatcherPriority.Input);
    }

    /// <summary>
    /// Visible and in front? Decides whether the hotkey hides the window or brings it (back) to
    /// the front: an open window behind another app – e.g. while copying something there –
    /// should come to the front on hotkey instead of disappearing.
    ///
    /// Not via <see cref="WindowBase.IsActive"/>: that value occasionally gets stuck at
    /// <c>true</c> when another process takes over the foreground.
    /// On Windows, <c>GetForegroundWindow</c> is the reliable source.
    /// </summary>
    public bool IsInForeground =>
        IsVisible && (OperatingSystem.IsWindows() ? ForegroundWindowHelper.ForegroundBelongsToCurrentProcess() : IsActive);

    /// <summary>
    /// Only the size of the normal (not maximized or minimized) window is worth remembering –
    /// otherwise the next launch would open a window as big as the screen.
    /// </summary>
    private void RememberNormalSize()
    {
        if (WindowState == WindowState.Normal)
            viewModel.RememberWindowSize(Width, Height);
    }

    /// <summary>Replaces the native title bar (SystemDecorations="BorderOnly" removes it):
    /// dragging the header moves the window, a double-click maximizes – like any title bar.</summary>
    private void OnHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        if (e.ClickCount == 2)
            ToggleMaximized();
        else
            BeginMoveDrag(e);
    }

    /// <summary>Like the minimize button of any window; minimized means hidden in the tray (see <see cref="OnPropertyChanged"/>).</summary>
    private void OnMinimizeClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeClick(object? sender, RoutedEventArgs e) => ToggleMaximized();

    /// <summary>Goes through <see cref="OnClosing"/> – the same path as Alt+F4.</summary>
    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    private void ToggleMaximized() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    /// <summary>Maximize button shows "restore" (two squares) while maximized, like in Windows.</summary>
    private void UpdateMaximizeButton()
    {
        var maximized = WindowState == WindowState.Maximized;
        MaximizeButton.Content = maximized ? "" : "";
        ToolTip.SetTip(MaximizeButton, Loc.T(maximized ? "Window.Restore" : "Window.Maximize"));
    }

    /// <summary>Click on a tab's ✕. Deliberately an event instead of a command binding:
    /// the DataTemplate binds to <see cref="NoteViewModel"/>, so the note to close is right in
    /// the button's DataContext – no detour via RelativeSource needed.</summary>
    private void OnCloseTabClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;

        if (sender is Control { DataContext: NoteViewModel note })
            viewModel.CloseTab(note);
    }

    /// <summary>
    /// Since the window appears in the taskbar, it can also be minimized there. A minimized
    /// overlay makes no sense – that simply means "hide", like Esc.
    /// </summary>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property != WindowStateProperty)
            return;

        if (WindowState == WindowState.Minimized)
        {
            if (!hiding)
                Dispatcher.UIThread.Post(HideToTray);
            return;
        }

        restoreState = WindowState;
        UpdateMaximizeButton();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;

            // Default: the X hides instead of quitting – like any tray app. Quitting is the
            // app's job (tray, hotkey, store); posted so it doesn't run inside this Closing event.
            if (viewModel.Settings.CloseButtonExits)
                Dispatcher.UIThread.Post(() => QuitRequested?.Invoke());
            else
                HideToTray();

            return;
        }

        RememberNormalSize();
        viewModel.FlushPending();
        base.OnClosing(e);
    }

    // Intentionally no OnSizeChanged handler: it fires per pixel while dragging and would
    // write settings.json dozens of times. Saving the size on hide and on quit is enough -
    // both go through RememberWindowSize anyway.
}
