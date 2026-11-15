using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using FlashNotes.Services;
using FlashNotes.Services.Localization;
using FlashNotes.Services.Markdown;
using FlashNotes.Services.Reminders;
using FlashNotes.Services.Win32;
using FlashNotes.ViewModels;
using FlashNotes.Views;

namespace FlashNotes;

public partial class App : Application
{
    private IClassicDesktopStyleApplicationLifetime? lifetime;
    private NoteStore? noteStore;
    private ActivationHotKey? hotKeys;
    private MainWindowViewModel? viewModel;
    private MainWindow? window;
    private TrayIcon? trayIcon;
    private ReminderService? reminders;
    private bool tornDown;

    /// <summary>Set by <see cref="Program"/> so that a second launch wakes up the running instance.</summary>
    public SingleInstanceGate? InstanceGate { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime)
        {
            this.lifetime = lifetime;

            // Essential for a tray app: closing the window does not end the process.
            lifetime.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            lifetime.ShutdownRequested += (_, _) => Teardown();

            Compose();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void Compose()
    {
        var settingsStore = new SettingsStore();
        AppThemes.Apply(settingsStore.Settings.Theme);

        // Language first: everything created below already reads its texts.
        Loc.Instance.LanguageChanged += ApplyMarkdownColorNames;
        Loc.Instance.SetLanguage(settingsStore.Settings.Language);
        ApplyMarkdownColorNames();

        var notes = new NoteStore();
        var activationHotKey = new ActivationHotKey(OperatingSystem.IsWindows()
            ? new Win32GlobalHotKeyService(action => Dispatcher.UIThread.Post(action))
            : new NullGlobalHotKeyService());
        var mainViewModel = new MainWindowViewModel(notes, settingsStore, activationHotKey);
        var tray = BuildTrayIcon();

        noteStore = notes;
        hotKeys = activationHotKey;
        viewModel = mainViewModel;
        trayIcon = tray;
        window = new MainWindow(mainViewModel);
        window.QuitRequested += Quit;

        // Reminders: Windows notification, clicks on it come back on a background thread.
        var notifier = new ToastNotifier();
        notifier.OpenRequested += noteId => Dispatcher.UIThread.Post(() => window?.ShowNote(noteId));
        notifier.SnoozeRequested += (noteId, minutes) => Dispatcher.UIThread.Post(() => viewModel?.SnoozeReminder(noteId, minutes));
        notifier.Initialize();

        var reminderService = new ReminderService(() => mainViewModel.Notes, notifier);
        reminderService.DeliveryFailed += title => mainViewModel.Warning = Loc.T("Warning.Toast", title);
        reminders = reminderService;

        // Last resort in case the process ends without a regular shutdown (e.g. Windows restart).
        AppDomain.CurrentDomain.ProcessExit += (_, _) => notes.Flush();

        activationHotKey.Pressed += OnHotKeyPressed;
        activationHotKey.Changed += gesture => tray.ToolTipText = $"FlashNotes  ·  {gesture.Display}";
        if (activationHotKey.TryApply(settingsStore.Settings.HotKey) is { } error)
            mainViewModel.Warning = Loc.T("Warning.HotKey", error);

        InstanceGate?.ListenForActivation(() => Dispatcher.UIThread.Post(ShowWindow));

        AutoStart.UpgradeEntry();

        // Started by hand: show the window right away, otherwise the app looks like it never
        // started. At logon (Run entry) it stays silently in the tray – and also when Windows
        // started it for a click on a reminder: "Open" shows the window itself, "Remind me
        // again" should not.
        if (!AutoStart.LaunchedAtLogon && !ToastNotifier.LaunchedByToast)
            ShowWindow();

        // Last: delivers reminders missed while FlashNotes wasn't running right away.
        reminderService.Start();
    }

    /// <summary>
    /// Color names in the note text (=={red}…==): every language's names are understood,
    /// new highlights are written in the active language.
    /// </summary>
    private static void ApplyMarkdownColorNames()
    {
        var colors = Enum.GetValues<MdColor>();
        var accepted = colors.SelectMany(c => Loc.Instance.InAllLanguages("Markdown.Color." + c).Select(name => (name, c)));
        var written = colors.ToDictionary(c => c, c => Loc.T("Markdown.Color." + c));
        MarkdownSyntax.SetColorNames(accepted, written);
    }

    private TrayIcon BuildTrayIcon()
    {
        var showItem = new NativeMenuItem();
        showItem.Click += (_, _) => ShowWindow();

        var newNoteItem = new NativeMenuItem();
        newNoteItem.Click += (_, _) =>
        {
            ShowWindow();
            viewModel?.NewNote();
        };

        var notesFolderItem = new NativeMenuItem();
        notesFolderItem.Click += (_, _) => ShellLauncher.Open(AppPaths.NotesDir);

        var settingsItem = new NativeMenuItem();
        settingsItem.Click += (_, _) =>
        {
            ShowWindow();
            viewModel?.OpenSettingsCommand.Execute(null);
        };

        var quitItem = new NativeMenuItem();
        quitItem.Click += (_, _) => Quit();

        void ApplyTexts()
        {
            showItem.Header = Loc.T("Tray.Show");
            newNoteItem.Header = Loc.T("Tray.NewNote");
            notesFolderItem.Header = Loc.T("Tray.OpenFolder");
            settingsItem.Header = Loc.T("Tray.Settings");
            quitItem.Header = Loc.T("Tray.Quit");
        }

        ApplyTexts();
        Loc.Instance.LanguageChanged += ApplyTexts;

        var menu = new NativeMenu();
        menu.Add(showItem);
        menu.Add(newNoteItem);
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(notesFolderItem);
        menu.Add(settingsItem);
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(quitItem);

        var tray = new TrayIcon
        {
            Icon = LoadTrayIcon(),
            ToolTipText = "FlashNotes",
            IsVisible = true,
            Menu = menu,
        };

        // Left-clicking the tray icon toggles the window.
        tray.Clicked += (_, _) => ToggleWindow();

        TrayIcon.SetIcons(this, new TrayIcons { tray });
        return tray;
    }

    private static WindowIcon? LoadTrayIcon()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://FlashNotes/Assets/flashnotes.ico"));
            return new WindowIcon(stream);
        }
        catch (Exception ex) when (ex is ArgumentException or System.IO.IOException)
        {
            return null;
        }
    }

    private void OnHotKeyPressed()
    {
        if (viewModel?.Settings.InterceptHotKeyPress() != true)
            ToggleWindow();
    }

    private void ShowWindow() => window?.ShowAndFocus();

    private void ToggleWindow()
    {
        if (window is null)
            return;

        // A second hotkey press hides it again.
        if (window.IsInForeground)
            window.HideToTray();
        else
            window.ShowAndFocus();
    }

    private void Quit()
    {
        if (window is not null)
            window.AllowClose = true;

        Teardown();
        lifetime?.Shutdown();
    }

    private void Teardown()
    {
        if (tornDown)
            return;

        tornDown = true;

        if (trayIcon is not null)
            trayIcon.IsVisible = false;

        reminders?.Dispose();
        hotKeys?.Dispose();
        noteStore?.Dispose(); // writes pending changes first
        InstanceGate?.Dispose();
    }
}
