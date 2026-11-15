using System;
using System.Linq;
using FlashNotes.Services.Localization;
using Microsoft.Toolkit.Uwp.Notifications;

namespace FlashNotes.Services.Reminders;

/// <summary>
/// Windows notifications (toasts) for reminders. <see cref="ToastNotificationManagerCompat"/>
/// registers FlashNotes for toasts on first use (under HKCU, name and icon come from the exe) –
/// no installer or MSIX needed. Clicks on the toast or its buttons come back via
/// <see cref="ToastNotificationManagerCompat.OnActivated"/>, even if Windows has to start
/// FlashNotes for that.
///
/// The toast uses the "reminder" scenario: it stays on screen until you react instead of
/// sliding into the notification center after a few seconds.
/// </summary>
public sealed class ToastNotifier
{
    private const string ActionKey = "action";
    private const string NoteKey = "note";
    private const string SnoozeInput = "snoozeMinutes";

    private const string OpenAction = "open";
    private const string SnoozeAction = "snooze";

    private static readonly int[] SnoozeChoices = [5, 10, 30, 60];
    private const int DefaultSnooze = 10;

    /// <summary>Started by Windows because of a click on a toast (instead of by hand or at logon).</summary>
    public static bool LaunchedByToast
    {
        get
        {
            try
            {
                return ToastNotificationManagerCompat.WasCurrentProcessToastActivated();
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>Toast or "Open" clicked: show the note. Raised on a background thread.</summary>
    public event Action<string>? OpenRequested;

    /// <summary>"Remind me again" clicked: note id and minutes. Raised on a background thread.</summary>
    public event Action<string, int>? SnoozeRequested;

    /// <summary>Has to run at startup: only then are clicks forwarded to this process.</summary>
    public void Initialize()
    {
        try
        {
            ToastNotificationManagerCompat.OnActivated += OnActivated;
        }
        catch (Exception)
        {
            // Notifications unavailable (e.g. stripped-down Windows): reminders then simply don't
            // show up as a toast – no reason to stop the app from starting.
        }
    }

    /// <summary>Shows the reminder for a note. Returns <c>false</c> if Windows refused.</summary>
    public bool Show(string noteId, string title, string body, string? preview)
    {
        try
        {
            var snooze = new ToastSelectionBox(SnoozeInput) { DefaultSelectionBoxItemId = DefaultSnooze.ToString() };
            foreach (var minutes in SnoozeChoices)
                snooze.Items.Add(new ToastSelectionBoxItem(minutes.ToString(), Loc.T("Toast.SnoozeMinutes", minutes)));

            var builder = new ToastContentBuilder()
                .AddArgument(ActionKey, OpenAction)
                .AddArgument(NoteKey, noteId)
                .SetToastScenario(ToastScenario.Reminder)
                .AddText(title, hintMaxLines: 2)
                .AddText(body);

            if (!string.IsNullOrWhiteSpace(preview))
                builder.AddText(preview);

            builder
                .AddToastInput(snooze)
                .AddButton(new ToastButton()
                    .SetContent(Loc.T("Toast.Snooze"))
                    .AddArgument(ActionKey, SnoozeAction)
                    .AddArgument(NoteKey, noteId)
                    .SetBackgroundActivation())
                .AddButton(new ToastButton()
                    .SetContent(Loc.T("Toast.Open"))
                    .AddArgument(ActionKey, OpenAction)
                    .AddArgument(NoteKey, noteId))
                .AddButton(new ToastButtonDismiss(Loc.T("Toast.Dismiss")))
                .Show(toast =>
                {
                    // One reminder per note: a newer one replaces an older one still on screen.
                    toast.Tag = noteId;
                    toast.Group = "reminders";
                });

            return true;
        }
        catch (Exception)
        {
            // COMException & co. from WinRT – e.g. notifications disabled by policy.
            return false;
        }
    }

    private void OnActivated(ToastNotificationActivatedEventArgsCompat e)
    {
        ToastArguments args;
        try
        {
            args = ToastArguments.Parse(e.Argument);
        }
        catch (Exception)
        {
            return;
        }

        if (!args.TryGetValue(NoteKey, out var noteId) || string.IsNullOrEmpty(noteId))
            return;

        args.TryGetValue(ActionKey, out var action);

        if (action == SnoozeAction)
        {
            var minutes = DefaultSnooze;
            if (e.UserInput.TryGetValue(SnoozeInput, out var value) && int.TryParse(value as string, out var chosen)
                && SnoozeChoices.Contains(chosen))
                minutes = chosen;

            SnoozeRequested?.Invoke(noteId, minutes);
        }
        else
        {
            OpenRequested?.Invoke(noteId);
        }
    }
}
