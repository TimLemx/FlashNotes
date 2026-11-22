using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FlashNotes.Models;
using FlashNotes.Services;
using FlashNotes.Services.Localization;
using FlashNotes.Services.Markdown;

namespace FlashNotes.ViewModels;

/// <summary>The main window: notes as tabs, status line, help – for settings see <see cref="Settings"/>.</summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly NoteStore store;
    private readonly SettingsStore settingsStore;

    /// <summary>Active hotkey for the footer; <c>null</c> until one is registered.</summary>
    private HotKeyGesture? hotKey;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyPropertyChangedFor(nameof(CanCloseCurrentTab))]
    [NotifyCanExecuteChangedFor(nameof(CloseCurrentTabCommand))]
    [NotifyCanExecuteChangedFor(nameof(TogglePinCurrentCommand))]
    private NoteViewModel? selectedNote;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    private bool isSaving;

    [ObservableProperty] private bool isHelpOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWarning))]
    private string? warning;

    public MainWindowViewModel(NoteStore store, SettingsStore settingsStore, ActivationHotKey hotKeys)
    {
        this.store = store;
        this.settingsStore = settingsStore;
        Settings = new SettingsViewModel(settingsStore, hotKeys);
        Settings.Closed += () => EditorFocusRequested?.Invoke();
        Stopwatch = new StopwatchViewModel(settingsStore);
        Reminder = new ReminderViewModel();

        // After a header menu: keep writing.
        Stopwatch.CloseRequested += () => EditorFocusRequested?.Invoke();
        Reminder.CloseRequested += () => EditorFocusRequested?.Invoke();

        // Order as last dragged; notes not in the saved order (older settings, new notes) follow
        // in creation order. TryAdd: a hand-edited list with a duplicate id must not crash the start.
        var rank = new Dictionary<string, int>();
        var savedOrder = settingsStore.Settings.TabOrder ?? [];
        for (var i = 0; i < savedOrder.Count; i++)
            rank.TryAdd(savedOrder[i], i);

        foreach (var record in store.LoadAll()
                     .OrderByDescending(r => r.Pinned)
                     .ThenBy(r => rank.GetValueOrDefault(r.Id, int.MaxValue))
                     .ThenBy(r => r.CreatedUtc))
            Notes.Add(new NoteViewModel(record, OnNoteEdited));

        // The store reports from a background thread.
        store.PendingChanged += pending => Dispatcher.UIThread.Post(() => IsSaving = pending);

        hotKeys.Changed += gesture =>
        {
            Warning = null;
            hotKey = gesture;
            OnPropertyChanged(nameof(FooterHint));
        };

        Loc.Instance.LanguageChanged += () =>
        {
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(FooterHint));
            OnPropertyChanged(nameof(CounterText));
            foreach (var note in Notes)
                note.RefreshTitle();
        };

        if (Notes.Count == 0)
            NewNote();
        else
            SelectedNote = Notes.FirstOrDefault(n => n.Id == settingsStore.Settings.LastNoteId) ?? Notes[0];
    }

    public SettingsViewModel Settings { get; }

    /// <summary>The stopwatch behind the clock in the header – one for the whole app, not per note.</summary>
    public StopwatchViewModel Stopwatch { get; }

    /// <summary>The bell in the header – always acts on the selected note.</summary>
    public ReminderViewModel Reminder { get; }

    /// <summary>Each note is a tab: pinned ones first, otherwise in the order the user dragged them into
    /// (see <see cref="MoveNote"/>), new notes at the end.</summary>
    public ObservableCollection<NoteViewModel> Notes { get; } = new();

    public double RestoreWidth => Math.Clamp(settingsStore.Settings.WindowWidth, 520, 3000);

    public double RestoreHeight => Math.Clamp(settingsStore.Settings.WindowHeight, 360, 2000);

    /// <summary>Asks the view to put the caret into the editor.</summary>
    public event Action? EditorFocusRequested;

    public string StatusText => Loc.T(IsSaving ? "Status.Saving" : "Status.Saved");

    private TextCount textCount;
    private bool countIsSelection;

    /// <summary>"Words: 120 · Characters: 734" – of the selection while there is one.</summary>
    public string CounterText => Loc.T(countIsSelection ? "Counter.Selection" : "Counter.Note", textCount.Words, textCount.Characters);

    /// <summary>Reported by the editor shortly after the text or the selection changed.</summary>
    public void SetTextCount(TextCount count, bool selection)
    {
        if (count == textCount && selection == countIsSelection)
            return;

        textCount = count;
        countIsSelection = selection;
        OnPropertyChanged(nameof(CounterText));
    }

    public string FooterHint => hotKey is null
        ? Loc.T("Footer.Shortcuts")
        : Loc.T("Footer.WithHotKey", hotKey.Display, Loc.T("Footer.Shortcuts"));

    public bool HasSelection => SelectedNote is not null;

    /// <summary>Ctrl+W: there is a tab and it isn't pinned.</summary>
    public bool CanCloseCurrentTab => SelectedNote is { IsPinned: false };

    public bool HasWarning => !string.IsNullOrWhiteSpace(Warning);

    [RelayCommand]
    public void NewNote()
    {
        // Don't multiply empty notes: if one is already open, switch to it.
        var reusable = Notes.FirstOrDefault(n => n.IsEmpty);
        if (reusable is not null)
        {
            SelectedNote = reusable;
            EditorFocusRequested?.Invoke();
            return;
        }

        var note = new NoteViewModel(new NoteRecord(), OnNoteEdited);
        Notes.Add(note);
        store.Touch(note.Record);

        SelectedNote = note;
        EditorFocusRequested?.Invoke();
    }

    [RelayCommand(CanExecute = nameof(CanCloseCurrentTab))]
    private void CloseCurrentTab()
    {
        if (SelectedNote is not null)
            CloseTab(SelectedNote);
    }

    /// <summary>Ctrl+Shift+P: pin or unpin the open note.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void TogglePinCurrent()
    {
        if (SelectedNote is not null)
            TogglePin(SelectedNote);
    }

    /// <summary>
    /// Pins or unpins a note and moves its tab to the border between both groups: a pinned note
    /// goes to the end of the pinned tabs, an unpinned one to the start of the others – so it
    /// moves as little as possible. (Formerly back to its creation date, which means nothing
    /// anymore now that tabs can be dragged.)
    /// </summary>
    public void TogglePin(NoteViewModel note)
    {
        var oldIndex = Notes.IndexOf(note);
        if (oldIndex < 0)
            return;

        note.IsPinned = !note.IsPinned;

        var newIndex = Notes.Count(n => n != note && n.IsPinned);
        MoveTab(oldIndex, newIndex);
        SaveTabOrder();

        CloseCurrentTabCommand.NotifyCanExecuteChanged();
        EditorFocusRequested?.Invoke();
    }

    /// <summary>
    /// Dragging a tab: moves it to <paramref name="index"/>, but only within its group – pinned
    /// tabs stay in front of the others. Doesn't save; <see cref="SaveTabOrder"/> follows on drop,
    /// so a drag across many tabs writes settings.json once.
    /// </summary>
    public void MoveNote(NoteViewModel note, int index)
    {
        var oldIndex = Notes.IndexOf(note);
        if (oldIndex < 0)
            return;

        var pinnedCount = Notes.Count(n => n.IsPinned);
        var newIndex = note.IsPinned
            ? Math.Clamp(index, 0, pinnedCount - 1)
            : Math.Clamp(index, pinnedCount, Notes.Count - 1);

        MoveTab(oldIndex, newIndex);
    }

    /// <summary>Remembers the current tab order for the next start.</summary>
    public void SaveTabOrder()
    {
        var order = Notes.Select(n => n.Id).ToList();
        if (order.SequenceEqual(settingsStore.Settings.TabOrder ?? []))
            return;

        settingsStore.Settings.TabOrder = order;
        settingsStore.Save();
    }

    private void MoveTab(int oldIndex, int newIndex)
    {
        if (newIndex == oldIndex)
            return;

        var selected = SelectedNote;
        Notes.Move(oldIndex, newIndex);

        // The ListBox may drop its selection while the item moves – put it back.
        SelectedNote = selected;
    }

    /// <summary>
    /// Ctrl+Tab: the tab to the right, after the last one back to the first – like in a browser.
    /// Keeps writing in the editor of the new tab.
    /// </summary>
    public void SelectNextNote()
    {
        if (Notes.Count == 0)
            return;

        var index = SelectedNote is null ? -1 : Notes.IndexOf(SelectedNote);
        SelectedNote = Notes[(index + 1) % Notes.Count];
        EditorFocusRequested?.Invoke();
    }

    [RelayCommand]
    private void OpenHelp()
    {
        Settings.Close();
        IsHelpOpen = true;
    }

    [RelayCommand]
    private void CloseHelp()
    {
        IsHelpOpen = false;
        EditorFocusRequested?.Invoke();
    }

    [RelayCommand]
    private void OpenSettings()
    {
        IsHelpOpen = false;
        Settings.Open();
    }

    /// <summary>
    /// Esc closes from the inside out: the overlay first, only the last press hides the window.
    /// Returns <c>false</c> if nothing was open anymore.
    /// </summary>
    public bool CloseTopOverlay()
    {
        if (Settings.IsOpen)
            Settings.Close();
        else if (IsHelpOpen)
            CloseHelp();
        else
            return false;

        return true;
    }

    /// <summary>Closes a specific tab (✕ button). At least one tab always remains; pinned tabs stay.</summary>
    public void CloseTab(NoteViewModel note)
    {
        var index = Notes.IndexOf(note);
        if (index < 0 || note.IsPinned)
            return;

        Notes.Remove(note);
        store.Delete(note.Record);

        if (Notes.Count == 0)
        {
            NewNote();
            return;
        }

        if (SelectedNote == note || SelectedNote is null)
            SelectedNote = Notes[Math.Min(index, Notes.Count - 1)];
    }

    /// <summary>Called when the window is shown via the hotkey.</summary>
    public void PrepareForActivation()
    {
        if (settingsStore.Settings.NewNoteOnActivate)
            NewNote();

        SelectedNote ??= Notes.FirstOrDefault();
    }

    /// <summary>"Remind me again" in the Windows notification.</summary>
    public void SnoozeReminder(string noteId, int minutes)
    {
        if (FindNote(noteId) is { } note)
            note.Reminder = DateTimeOffset.UtcNow.AddMinutes(minutes);
    }

    /// <summary>Click on the notification: switch to that note (if it still exists).</summary>
    public bool SelectNote(string noteId)
    {
        if (FindNote(noteId) is not { } note)
            return false;

        SelectedNote = note;
        return true;
    }

    private NoteViewModel? FindNote(string noteId) => Notes.FirstOrDefault(n => n.Id == noteId);

    /// <summary>Write everything pending to disk immediately (hide, quit).</summary>
    public void FlushPending() => store.Flush();

    public void RememberWindowSize(double width, double height)
    {
        var settings = settingsStore.Settings;
        if (width <= 0 || height <= 0)
            return;
        if (Math.Abs(settings.WindowWidth - width) < 1 && Math.Abs(settings.WindowHeight - height) < 1)
            return;

        settings.WindowWidth = width;
        settings.WindowHeight = height;
        settingsStore.Save();
    }

    private void OnNoteEdited(NoteViewModel note) => store.Touch(note.Record);

    partial void OnSelectedNoteChanged(NoteViewModel? value)
    {
        Reminder.Note = value;

        var settings = settingsStore.Settings;
        if (value is null || settings.LastNoteId == value.Id)
            return;

        settings.LastNoteId = value.Id;
        settingsStore.Save();
    }
}
