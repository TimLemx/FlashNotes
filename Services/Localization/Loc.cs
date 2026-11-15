using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Platform;

namespace FlashNotes.Services.Localization;

/// <summary>A language the app can be switched to – one file in <c>Assets/Lang</c>.</summary>
public sealed record LanguageInfo(string Code, string Name);

/// <summary>
/// All user-visible texts. Each language is one flat JSON file <c>Assets/Lang/&lt;code&gt;.json</c>
/// ("key": "text", placeholders <c>{0}</c>, <c>{1}</c> like <see cref="string.Format(string, object?[])"/>).
/// Adding a language = adding a file: it is discovered at startup and shows up in the settings
/// under the name in its <c>"_language"</c> entry. Keys missing in a language fall back to
/// English, keys missing everywhere show up as the key itself – visible, but nothing breaks.
///
/// XAML uses <see cref="TrExtension"/> (<c>{l:Tr Settings.Title}</c>), code uses <see cref="T(string)"/>.
/// Both follow <see cref="SetLanguage"/> immediately; code that builds texts itself listens to
/// <see cref="LanguageChanged"/>.
/// </summary>
public sealed class Loc
{
    /// <summary>Default for new installations and fallback for missing keys.</summary>
    public const string DefaultLanguage = "en";

    private const string Folder = "avares://FlashNotes/Assets/Lang/";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly Dictionary<string, Dictionary<string, string>> tables = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> fallback;
    private Dictionary<string, string> current;

    private Loc()
    {
        foreach (var uri in AssetLoader.GetAssets(new Uri(Folder), null))
        {
            if (!uri.AbsolutePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                continue;

            var code = Path.GetFileNameWithoutExtension(uri.AbsolutePath);
            if (Load(uri) is { } table)
                tables[code] = table;
        }

        fallback = tables.GetValueOrDefault(DefaultLanguage) ?? new Dictionary<string, string>();
        current = fallback;
        Language = DefaultLanguage;
        Culture = CultureFor(DefaultLanguage);

        Available = tables
            .Select(t => new LanguageInfo(t.Key, t.Value.GetValueOrDefault("_language", t.Key)))
            .OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static Loc Instance { get; } = new();

    /// <summary>All languages found in <c>Assets/Lang</c>, sorted by name.</summary>
    public IReadOnlyList<LanguageInfo> Available { get; }

    /// <summary>Code of the active language, e.g. "en".</summary>
    public string Language { get; private set; }

    /// <summary>
    /// Number and date formats of the active language – the app's texts and the dates inside them
    /// follow the language chosen in the app, not the Windows setting.
    /// </summary>
    public CultureInfo Culture { get; private set; }

    /// <summary>Raised on the UI thread after <see cref="SetLanguage"/> switched the language.</summary>
    public event Action? LanguageChanged;

    public string this[string key] =>
        current.TryGetValue(key, out var text) || fallback.TryGetValue(key, out text) ? text : key;

    /// <summary>Text for <paramref name="key"/> in the active language.</summary>
    public static string T(string key) => Instance[key];

    /// <summary>Text for <paramref name="key"/> with <c>{0}</c>, <c>{1}</c> … filled in.</summary>
    public static string T(string key, params object?[] args)
    {
        var format = Instance[key];
        try
        {
            return string.Format(Instance.Culture, format, args);
        }
        catch (FormatException)
        {
            // A typo in a translation ("{O}") must not crash the app.
            return format;
        }
    }

    /// <summary>Switches the language; unknown codes fall back to <see cref="DefaultLanguage"/>.</summary>
    public void SetLanguage(string? code)
    {
        if (code is null || !tables.TryGetValue(code, out var table))
        {
            code = DefaultLanguage;
            table = fallback;
        }

        if (string.Equals(code, Language, StringComparison.OrdinalIgnoreCase) && ReferenceEquals(table, current))
            return;

        current = table;
        Language = code;
        Culture = CultureFor(code);
        LanguageChanged?.Invoke();
    }

    private static CultureInfo CultureFor(string code)
    {
        try
        {
            return CultureInfo.GetCultureInfo(code);
        }
        catch (CultureNotFoundException)
        {
            // A language file named after something that isn't a culture ("klingon.json").
            return CultureInfo.CurrentCulture;
        }
    }

    /// <summary>The text of <paramref name="key"/> in every language that defines it (e.g. color names the parser should accept).</summary>
    public IEnumerable<string> InAllLanguages(string key) =>
        tables.Values.Select(t => t.GetValueOrDefault(key)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>An observable text that follows the language – the basis of <see cref="TrExtension"/>.</summary>
    public IObservable<string> Observe(string key) => new KeyObservable(this, key);

    private static Dictionary<string, string>? Load(Uri uri)
    {
        try
        {
            using var stream = AssetLoader.Open(uri);
            return JsonSerializer.Deserialize<Dictionary<string, string>>(stream, JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            // A broken language file only loses that language.
            return null;
        }
    }

    private sealed class KeyObservable(Loc loc, string key) : IObservable<string>
    {
        public IDisposable Subscribe(IObserver<string> observer)
        {
            void Push() => observer.OnNext(loc[key]);

            Push();
            loc.LanguageChanged += Push;
            return new Subscription(() => loc.LanguageChanged -= Push);
        }
    }

    private sealed class Subscription(Action dispose) : IDisposable
    {
        private Action? dispose = dispose;

        public void Dispose()
        {
            dispose?.Invoke();
            dispose = null;
        }
    }
}
