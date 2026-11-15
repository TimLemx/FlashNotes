using System;
using Avalonia;
using Avalonia.Markup.Xaml;

namespace FlashNotes.Services.Localization;

/// <summary>
/// Translated text in XAML: <c>Text="{l:Tr Settings.Title}"</c> with
/// <c>xmlns:l="using:FlashNotes.Services.Localization"</c>. Follows a language switch immediately.
/// </summary>
public sealed class TrExtension(string key) : MarkupExtension
{
    public string Key { get; set; } = key;

    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.Instance.Observe(Key).ToBinding();
}
