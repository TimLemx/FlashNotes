using System;
using System.IO;
using System.Text.Json;
using FlashNotes.Models;

namespace FlashNotes.Services;

/// <summary>
/// Owns the running app's <see cref="AppSettings"/> and keeps them in sync with settings.json.
/// All parts of the app modify the same instance and call <see cref="Save"/> afterwards.
/// </summary>
public sealed class SettingsStore
{
    public SettingsStore()
    {
        AppPaths.EnsureCreated();

        if (!File.Exists(AppPaths.SettingsFile))
        {
            Settings = new AppSettings();
            Save();
            return;
        }

        try
        {
            Settings = JsonFile.Read<AppSettings>(AppPaths.SettingsFile) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // Broken settings are no reason not to start the app.
            Settings = new AppSettings();
        }
    }

    public AppSettings Settings { get; }

    public void Save()
    {
        try
        {
            JsonFile.WriteAtomic(AppPaths.SettingsFile, Settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Settings are a convenience, not data – a failure must not abort anything.
        }
    }
}
