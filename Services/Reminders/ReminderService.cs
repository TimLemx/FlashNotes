using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Threading;
using FlashNotes.Services.Localization;
using FlashNotes.ViewModels;

namespace FlashNotes.Services.Reminders;

/// <summary>
/// Rings the bell: checks every few seconds whether a note's reminder is due and then shows the
/// Windows notification. Deliberately a short polling interval against the clock instead of one
/// long timer per reminder – that way sleep/hibernate, clock changes and daylight saving time
/// can't make a reminder fire late or not at all: after waking up, the next tick catches up.
///
/// Reminders that were due while FlashNotes wasn't running are delivered right after the start
/// (marked as missed).
/// </summary>
public sealed class ReminderService : IDisposable
{
    /// <summary>How late a reminder may be before the notification calls it "missed".</summary>
    private static readonly TimeSpan MissedAfter = TimeSpan.FromMinutes(2);

    private readonly Func<IEnumerable<NoteViewModel>> notes;
    private readonly ToastNotifier notifier;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(5) };
    private DateTime lastRefresh = DateTime.Now;

    public ReminderService(Func<IEnumerable<NoteViewModel>> notes, ToastNotifier notifier)
    {
        this.notes = notes;
        this.notifier = notifier;
        timer.Tick += (_, _) => Check();
    }

    /// <summary>A notification could not be shown (Windows refused it) – note title for the warning.</summary>
    public event Action<string>? DeliveryFailed;

    public void Start()
    {
        Check();
        timer.Start();
    }

    /// <summary>Delivers everything that is due. Runs on the UI thread.</summary>
    public void Check()
    {
        var now = DateTimeOffset.UtcNow;

        foreach (var note in notes().Where(n => n.Reminder is { } due && due <= now).ToList())
        {
            var due = note.Reminder!.Value;

            // Cleared before showing: a reminder rings exactly once, snoozing sets a new one.
            note.Reminder = null;

            var body = now - due > MissedAfter
                ? Loc.T("Toast.Missed", ReminderTime.Format(due, DateTime.Now))
                : Loc.T("Toast.Due", ReminderTime.FormatTime(due));

            if (!notifier.Show(note.Id, note.Title, body, note.Preview))
                DeliveryFailed?.Invoke(note.Title);
        }

        // "tomorrow 09:00" has to turn into "today 09:00" at midnight – once a minute is plenty.
        var local = DateTime.Now;
        if (local - lastRefresh >= TimeSpan.FromMinutes(1) || local.Date != lastRefresh.Date)
        {
            lastRefresh = local;
            foreach (var note in notes().Where(n => n.HasReminder))
                note.RefreshReminder();
        }
    }

    public void Dispose() => timer.Stop();
}
