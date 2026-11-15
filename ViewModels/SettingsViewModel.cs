using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FlashNotes.Models;
using FlashNotes.Services;
using FlashNotes.Services.Localization;

namespace FlashNotes.ViewModels;

/// <summary>An entry of the "Design" dropdown.</summary>
public sealed record ThemeOption(AppTheme Theme, string Label);

/// <summary>The settings overlay. Every change takes effect and is saved immediately.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsStore store;
    private readonly ActivationHotKey hotKeys;

    /// <summary>Suppresses writing back while the switch is being reloaded from the registry.</summary>
    private bool syncingAutoStart;

    [ObservableProperty] private bool isOpen;
    [ObservableProperty] private bool showInTaskbar;
    [ObservableProperty] private bool newNoteOnActivate;
    [ObservableProperty] private bool startWithWindows;
    [ObservableProperty] private bool closeButtonExits;
    [ObservableProperty] private ThemeOption selectedTheme;
    [ObservableProperty] private LanguageInfo? selectedLanguage;
    [ObservableProperty] private IReadOnlyList<ThemeOption> themeOptions = BuildThemeOptions();
    [ObservableProperty] private string? error;
    [ObservableProperty] private string hotKeyText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HotKeyButtonText))]
    private bool isRecordingHotKey;

    public SettingsViewModel(SettingsStore store, ActivationHotKey hotKeys)
    {
        this.store = store;
        this.hotKeys = hotKeys;
        showInTaskbar = store.Settings.ShowInTaskbar;
        newNoteOnActivate = store.Settings.NewNoteOnActivate;
        closeButtonExits = store.Settings.CloseButtonExits;
        selectedTheme = ThemeOptions.FirstOrDefault(o => o.Theme == store.Settings.Theme) ?? ThemeOptions[0];
        selectedLanguage = LanguageOptions.FirstOrDefault(l => l.Code == Loc.Instance.Language);
        hotKeyText = hotKeys.Current?.Display ?? store.Settings.HotKey;

        hotKeys.Changed += gesture => HotKeyText = gesture.Display;
        Loc.Instance.LanguageChanged += OnLanguageChanged;
    }

    /// <summary>On close, the caret should go back into the editor.</summary>
    public event Action? Closed;

    /// <summary>Choices of the "Language" dropdown: every file in Assets/Lang, in its own language.</summary>
    public IReadOnlyList<LanguageInfo> LanguageOptions => Loc.Instance.Available;

    public bool HasError => !string.IsNullOrWhiteSpace(Error);

    public bool IsAutoStartSupported => AutoStart.IsSupported;

    public string HotKeyButtonText => IsRecordingHotKey ? Loc.T("Settings.HotKey.Recording") : HotKeyText;

    /// <summary>Choices of the "Design" dropdown in the active language.</summary>
    private static IReadOnlyList<ThemeOption> BuildThemeOptions() =>
    [
        new(AppTheme.Light, Loc.T("Settings.Theme.Light")),
        new(AppTheme.Dark, Loc.T("Settings.Theme.Dark")),
        new(AppTheme.System, Loc.T("Settings.Theme.System")),
    ];

    /// <summary>The theme labels are plain strings – rebuild them and keep the selection.</summary>
    private void OnLanguageChanged()
    {
        var theme = SelectedTheme?.Theme ?? store.Settings.Theme;
        ThemeOptions = BuildThemeOptions();
        SelectedTheme = ThemeOptions.First(o => o.Theme == theme);
        OnPropertyChanged(nameof(HotKeyButtonText));
    }

    public void Open()
    {
        Error = null;

        // Autostart may have been changed outside the app (Task Manager).
        syncingAutoStart = true;
        StartWithWindows = AutoStart.IsEnabled();
        syncingAutoStart = false;

        IsOpen = true;
    }

    [RelayCommand]
    public void Close()
    {
        IsRecordingHotKey = false;
        IsOpen = false;
        Closed?.Invoke();
    }

    [RelayCommand]
    private void StartHotKeyRecording()
    {
        Error = null;
        IsRecordingHotKey = true;
    }

    /// <summary>
    /// Result of <see cref="Views.HotKeyRecorder"/>. <c>null</c> cancels (Esc). An invalid key
    /// press keeps recording open so the next one can be tried right away.
    /// </summary>
    [RelayCommand]
    private void CompleteHotKeyRecording(string? gesture)
    {
        if (gesture is null)
        {
            IsRecordingHotKey = false;
            return;
        }

        if (!HotKeyGesture.TryParse(gesture, out var parsed, out var parseError))
        {
            Error = parseError;
            return;
        }

        IsRecordingHotKey = false;
        Error = hotKeys.TryApply(parsed.Display);
        if (Error is not null)
            return;

        store.Settings.HotKey = parsed.Display;
        store.Save();
    }

    /// <summary>
    /// While recording, Windows intercepts the current hotkey before the window sees it.
    /// Whoever presses it obviously wants to keep it – recording ends and nothing else happens.
    /// </summary>
    public bool InterceptHotKeyPress()
    {
        if (!IsRecordingHotKey)
            return false;

        IsRecordingHotKey = false;
        return true;
    }

    [RelayCommand]
    private void OpenNotesFolder() => ShellLauncher.Open(AppPaths.NotesDir);

    [RelayCommand]
    private void OpenSettingsFile()
    {
        store.Save();
        ShellLauncher.Open(AppPaths.SettingsFile);
    }

    partial void OnShowInTaskbarChanged(bool value)
    {
        store.Settings.ShowInTaskbar = value;
        store.Save();
    }

    partial void OnNewNoteOnActivateChanged(bool value)
    {
        store.Settings.NewNoteOnActivate = value;
        store.Save();
    }

    /// <summary>Takes effect immediately – the whole window switches while the settings are open.</summary>
    partial void OnSelectedThemeChanged(ThemeOption value)
    {
        // A ComboBox briefly writes null back while its items are being (re)created.
        if (value is null)
            return;

        store.Settings.Theme = value.Theme;
        store.Save();
        AppThemes.Apply(value.Theme);
    }

    /// <summary>Takes effect immediately, like the theme.</summary>
    partial void OnSelectedLanguageChanged(LanguageInfo? value)
    {
        // A ComboBox briefly writes null back while its items are being (re)created.
        if (value is null)
            return;

        store.Settings.Language = value.Code;
        store.Save();
        Loc.Instance.SetLanguage(value.Code);
    }

    partial void OnCloseButtonExitsChanged(bool value)
    {
        store.Settings.CloseButtonExits = value;
        store.Save();
    }

    partial void OnStartWithWindowsChanged(bool value)
    {
        if (syncingAutoStart)
            return;

        Error = AutoStart.SetEnabled(value);
        if (Error is null)
            return;

        syncingAutoStart = true;
        StartWithWindows = AutoStart.IsEnabled();
        syncingAutoStart = false;
    }

    partial void OnHotKeyTextChanged(string value) => OnPropertyChanged(nameof(HotKeyButtonText));

    partial void OnErrorChanged(string? value) => OnPropertyChanged(nameof(HasError));
}
