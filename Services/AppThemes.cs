using Avalonia;
using Avalonia.Styling;
using FlashNotes.Models;

namespace FlashNotes.Services;

/// <summary>
/// Switches the app between light and dark. All colors are theme resources (App.axaml), so
/// setting the theme variant is enough – every control and the editor follow immediately.
/// </summary>
public static class AppThemes
{
    public static void Apply(AppTheme theme)
    {
        if (Application.Current is not { } app)
            return;

        app.RequestedThemeVariant = theme switch
        {
            AppTheme.Dark => ThemeVariant.Dark,

            // Default = follow the operating system, including later changes.
            AppTheme.System => ThemeVariant.Default,
            _ => ThemeVariant.Light,
        };
    }
}
