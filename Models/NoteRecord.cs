using System;

namespace FlashNotes.Models;

/// <summary>
/// A note as stored on disk: one JSON file per note under
/// <c>%LOCALAPPDATA%\FlashNotes\notes</c>. Deliberately free of logic so the format
/// stays forward/backward compatible.
/// </summary>
public sealed class NoteRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Text { get; set; } = string.Empty;

    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset ModifiedUtc { get; set; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// When the reminder (bell in the header) is due; <c>null</c> = none. Cleared as soon as the
    /// Windows notification has been shown – a past value therefore means "missed while
    /// FlashNotes wasn't running" and is delivered right after the next start.
    /// </summary>
    public DateTimeOffset? ReminderUtc { get; set; }

    /// <summary>
    /// Pinned tabs stay on the left and can't be closed until they are unpinned. Missing in older
    /// files = <c>false</c>.
    /// </summary>
    public bool Pinned { get; set; }
}
