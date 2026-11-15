using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using FlashNotes.Models;

namespace FlashNotes.Services;

/// <summary>
/// Keeps the notes on disk in sync – without the user ever pressing "Save".
///
/// Approach (like Notepad tabs):
/// one JSON file per note, a debounced write after every change (<see cref="DebounceMs"/>),
/// plus a hard flush when hiding and when quitting.
/// Writes are atomic via <see cref="JsonFile.WriteAtomic{T}"/>.
/// </summary>
public sealed class NoteStore : IDisposable
{
    private const int DebounceMs = 500;
    private const int RetryMs = 2000;

    private readonly ConcurrentDictionary<string, NoteRecord> dirty = new();
    private readonly Timer debounce;
    private readonly object writeLock = new();
    private bool disposed;

    /// <summary>true = there are still unsaved changes (for the status line).</summary>
    public event Action<bool>? PendingChanged;

    public NoteStore()
    {
        AppPaths.EnsureCreated();
        debounce = new Timer(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>Loads all notes. Unreadable files are skipped, never deleted.</summary>
    public IReadOnlyList<NoteRecord> LoadAll()
    {
        var result = new List<NoteRecord>();
        if (!Directory.Exists(AppPaths.NotesDir))
            return result;

        foreach (var file in Directory.EnumerateFiles(AppPaths.NotesDir, "*.json"))
        {
            try
            {
                var record = JsonFile.Read<NoteRecord>(file);
                if (record is null || string.IsNullOrWhiteSpace(record.Id))
                    continue;

                // The file name is the source of truth: this way a copied note can never overwrite another one.
                record.Id = Path.GetFileNameWithoutExtension(file);
                result.Add(record);
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                // Leave the damaged file alone – better to not show a note than to lose it.
            }
        }

        return result;
    }

    /// <summary>Marks a note as changed and schedules the write.</summary>
    public void Touch(NoteRecord note)
    {
        if (disposed)
            return;

        dirty[note.Id] = note;
        PendingChanged?.Invoke(true);
        debounce.Change(DebounceMs, Timeout.Infinite);
    }

    /// <summary>Writes all pending changes immediately and synchronously.</summary>
    public void Flush()
    {
        lock (writeLock)
        {
            foreach (var id in dirty.Keys.ToArray())
            {
                if (!dirty.TryRemove(id, out var note))
                    continue;

                try
                {
                    JsonFile.WriteAtomic(NotePath(note.Id), note);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // e.g. a virus scanner briefly holds the file open: back into the queue, retry later.
                    dirty.TryAdd(id, note);
                }
            }
        }

        var stillPending = !dirty.IsEmpty;
        if (stillPending && !disposed)
            debounce.Change(RetryMs, Timeout.Infinite);

        PendingChanged?.Invoke(stillPending);
    }

    /// <summary>Moves a note to the trash folder instead of deleting it.</summary>
    public void Delete(NoteRecord note)
    {
        dirty.TryRemove(note.Id, out _);

        var path = NotePath(note.Id);
        if (!File.Exists(path))
            return; // was never saved

        try
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            File.Move(path, Path.Combine(AppPaths.TrashDir, $"{stamp}-{note.Id}.json"), overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception inner) when (inner is IOException or UnauthorizedAccessException)
            {
                // Give up: the note reappears on the next launch, which is the lesser evil.
            }
        }
    }

    private static string NotePath(string id) => Path.Combine(AppPaths.NotesDir, id + ".json");

    public void Dispose()
    {
        if (disposed)
            return;

        disposed = true;
        debounce.Change(Timeout.Infinite, Timeout.Infinite);
        Flush();
        debounce.Dispose();
    }
}
