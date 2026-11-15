namespace FlashNotes.Models;

/// <summary>Design of the app (setting "Design"); stored by name in settings.json.</summary>
public enum AppTheme
{
    Light,
    Dark,

    /// <summary>Follows the Windows setting "Choose your mode" – also while the app is running.</summary>
    System,
}
