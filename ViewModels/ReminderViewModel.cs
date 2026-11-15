using System;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FlashNotes.Services.Localization;
using FlashNotes.Services.Reminders;

namespace FlashNotes.ViewModels;

/// <summary>A quick choice in the bell menu: "In 10 minutes" → 14:40.</summary>
public sealed record ReminderPreset(string Label, string Hint, DateTime When);

/// <summary>
/// The bell in the header: reminder for the open note. Quick choices, free text input parsed by
/// <see cref="ReminderTime"/>, remove. Works on <see cref="Note"/>, which the main window view
/// model keeps in sync with the selected tab.
/// </summary>
public sealed partial class ReminderViewModel : ObservableObject, IHeaderMenuViewModel
{
    private readonly Func<DateTime> clock;

    [ObservableProperty] private NoteViewModel? note;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCustomCommand))]
    private string customText = string.Empty;

    [ObservableProperty] private string customHint = string.Empty;

    /// <param name="clock">Local "now" – replaceable in tests.</param>
    public ReminderViewModel(Func<DateTime>? clock = null)
    {
        this.clock = clock ?? (() => DateTime.Now);
        UpdateCustomHint();
        Loc.Instance.LanguageChanged += UpdateCustomHint;
    }

    public event Action? CloseRequested;

    public ObservableCollection<ReminderPreset> Presets { get; } = new();

    public void OnMenuOpening()
    {
        BuildPresets(clock());
        CustomText = string.Empty;
        UpdateCustomHint();
    }

    [RelayCommand]
    private void Choose(ReminderPreset preset) => SetReminder(preset.When);

    [RelayCommand(CanExecute = nameof(CanApplyCustom))]
    private void ApplyCustom()
    {
        // Parsed again on purpose: "in 10 minutes" typed a while ago counts from now.
        if (ReminderTime.TryParse(CustomText, clock(), out var when))
            SetReminder(when);
    }

    private bool CanApplyCustom() => ReminderTime.TryParse(CustomText, clock(), out _);

    [RelayCommand]
    private void Clear()
    {
        if (Note is not null)
            Note.Reminder = null;
        CloseRequested?.Invoke();
    }

    private void SetReminder(DateTime local)
    {
        if (Note is not null)
            Note.Reminder = new DateTimeOffset(local);
        CloseRequested?.Invoke();
    }

    partial void OnCustomTextChanged(string value) => UpdateCustomHint();

    private void UpdateCustomHint()
    {
        var now = clock();
        if (string.IsNullOrWhiteSpace(CustomText))
            CustomHint = Loc.T("Reminder.CustomHelp");
        else if (ReminderTime.TryParse(CustomText, now, out var when))
            CustomHint = "→ " + ReminderTime.Format(new DateTimeOffset(when), now) + "   ·   Enter";
        else
            CustomHint = Loc.T("Reminder.NotUnderstood");
    }

    private void BuildPresets(DateTime now)
    {
        Presets.Clear();

        void Add(string label, DateTime when) =>
            Presets.Add(new ReminderPreset(label, ReminderTime.FormatShort(new DateTimeOffset(when), now), when));

        Add(Loc.T("Reminder.InMinutes", 10), now.AddMinutes(10));
        Add(Loc.T("Reminder.InMinutes", 30), now.AddMinutes(30));
        Add(Loc.T("Reminder.InHour"), now.AddHours(1));
        Add(Loc.T("Reminder.InHours", 3), now.AddHours(3));

        // "This evening" only while it's still a while until then.
        var evening = now.Date.AddHours(18);
        if (now < evening.AddHours(-1))
            Add(Loc.T("Reminder.ThisEvening"), evening);

        Add(Loc.T("Reminder.TomorrowMorning"), now.Date.AddDays(1).AddHours(9));

        var daysToMonday = ((int)DayOfWeek.Monday - (int)now.DayOfWeek + 7) % 7;
        Add(Loc.T("Reminder.NextWeek"), now.Date.AddDays(daysToMonday == 0 ? 7 : daysToMonday).AddHours(9));
    }
}
