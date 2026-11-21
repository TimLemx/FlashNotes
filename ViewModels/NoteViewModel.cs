using System;
using System.Collections.Generic;
using System.Linq;
using AvaloniaEdit.Document;
using CommunityToolkit.Mvvm.ComponentModel;
using FlashNotes.Models;
using FlashNotes.Services.Localization;
using FlashNotes.Services.Markdown;
using FlashNotes.Services.Reminders;

namespace FlashNotes.ViewModels;

/// <summary>
/// A note as a tab and in the editor. The text lives in its own <see cref="TextDocument"/>
/// per note (instead of a raw string) – so every note gets its own undo history, and on a tab
/// switch the editor only swaps <see cref="Document"/> instead of copying text.
/// </summary>
public sealed class NoteViewModel : ObservableObject
{
    private readonly Action<NoteViewModel> onEdited;

    public NoteViewModel(NoteRecord record, Action<NoteViewModel> onEdited)
    {
        Record = record;
        this.onEdited = onEdited;
        Document = new TextDocument(record.Text);
        Document.TextChanged += OnDocumentTextChanged;
    }

    public NoteRecord Record { get; }

    public TextDocument Document { get; }

    public string Id => Record.Id;

    public bool IsEmpty => string.IsNullOrWhiteSpace(Document.Text);

    /// <summary>
    /// First line with text – like the tab title in Notepad, but without Markdown characters: the
    /// tab shows "# Heading" without the hash, just like the editor (see <see cref="MarkdownSyntax"/>).
    /// </summary>
    public string Title
    {
        get
        {
            // Recomputed on every key press – stops at the first line with text instead of
            // copying and splitting the whole note.
            var title = PlainLines().FirstOrDefault();
            return title is null ? Loc.T("Note.Untitled") : Truncate(title, 54);
        }
    }

    /// <summary>
    /// The text below the title (plain text, lines joined) – the second line of the Windows
    /// notification, so you can see what the reminder is about without opening the note.
    /// </summary>
    public string Preview => Truncate(string.Join("  ·  ", PlainLines().Skip(1)), 140);

    /// <summary>When the bell rings; <c>null</c> = no reminder. Saved with the note.</summary>
    public DateTimeOffset? Reminder
    {
        get => Record.ReminderUtc;
        set
        {
            if (Record.ReminderUtc == value)
                return;

            Record.ReminderUtc = value;
            RefreshReminder();
            onEdited(this);
        }
    }

    public bool HasReminder => Reminder is not null;

    /// <summary>Pinned: always on the left, no ✕, Ctrl+W does nothing. Saved with the note.</summary>
    public bool IsPinned
    {
        get => Record.Pinned;
        set
        {
            if (Record.Pinned == value)
                return;

            Record.Pinned = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(PinMenuText));
            onEdited(this);
        }
    }

    /// <summary>Entry in the tab's right-click menu: "Pin note" or "Unpin note".</summary>
    public string PinMenuText => Loc.T(IsPinned ? "Tabs.Unpin" : "Tabs.Pin");

    /// <summary>"today 14:30", "tomorrow 09:00" … for tooltips and the reminder menu.</summary>
    public string ReminderText => Reminder is { } r ? ReminderTime.Format(r, DateTime.Now) : string.Empty;

    /// <summary>Compact form for the header pill ("14:30", "Fri 10:00").</summary>
    public string ReminderShortText => Reminder is { } r ? ReminderTime.FormatShort(r, DateTime.Now) : string.Empty;

    /// <summary>Tooltip of the bell in the header and of the bell on the tab.</summary>
    public string ReminderTip => Reminder is null ? Loc.T("Reminder.Tip") : Loc.T("Reminder.TipSet", ReminderText);

    /// <summary>After a language switch or at midnight ("tomorrow" becomes "today").</summary>
    public void RefreshReminder()
    {
        OnPropertyChanged(nameof(Reminder));
        OnPropertyChanged(nameof(HasReminder));
        OnPropertyChanged(nameof(ReminderText));
        OnPropertyChanged(nameof(ReminderShortText));
        OnPropertyChanged(nameof(ReminderTip));
    }

    /// <summary>After a language switch: "New note" of empty tabs is a translated text.</summary>
    public void RefreshTitle()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(PinMenuText));
        RefreshReminder();
    }

    private void OnDocumentTextChanged(object? sender, EventArgs e)
    {
        Record.Text = Document.Text;
        Record.ModifiedUtc = DateTimeOffset.UtcNow;

        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(IsEmpty));

        onEdited(this);
    }

    /// <summary>The non-empty lines without Markdown characters, read lazily from the document.</summary>
    private IEnumerable<string> PlainLines() =>
        Document.Lines
            .Select(line => MarkdownSyntax.ToPlainText(Document.GetText(line).Trim(' ', '\t')))
            .Where(plain => plain.Length > 0);

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..(max - 1)].TrimEnd() + "…";
}
