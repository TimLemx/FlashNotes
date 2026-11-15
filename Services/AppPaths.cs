using System;
using System.IO;

namespace FlashNotes.Services;

/// <summary>All of the app's storage locations in one place.</summary>
public static class AppPaths
{
    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "FlashNotes");

    public static string NotesDir { get; } = Path.Combine(Root, "notes");

    /// <summary>Deleted notes end up here instead of vanishing.</summary>
    public static string TrashDir { get; } = Path.Combine(Root, "trash");

    public static string SettingsFile { get; } = Path.Combine(Root, "settings.json");

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(NotesDir);
        Directory.CreateDirectory(TrashDir);
    }
}
