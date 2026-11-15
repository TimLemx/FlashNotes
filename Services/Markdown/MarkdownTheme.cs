using Avalonia;
using Avalonia.Media;

namespace FlashNotes.Services.Markdown;

/// <summary>
/// Colors and fonts of the Markdown rendering. The colors are the <c>Md*</c> / <c>Flash*</c>
/// resources from App.axaml, looked up in the active design (light / dark) every time they are
/// drawn – so switching the design only needs a redraw of the editor
/// (see <see cref="Views.MarkdownEditorController"/>).
/// </summary>
public static class MarkdownTheme
{
    public static IBrush Text => Resource("MdText");

    public static IBrush Muted => Resource("MdMuted");

    public static IBrush Faint => Resource("MdFaint");

    public static IBrush Rule => Resource("MdRule");

    public static IBrush CodeBackground => Resource("MdCodeBackground");

    public static IBrush InlineCodeBackground => Resource("MdInlineCodeBackground");

    public static IBrush QuoteBar => Resource("MdQuoteBar");

    public static IBrush SearchResult => Resource("MdSearchResult");

    /// <summary>Checked checkbox – the same accent as switches and active buttons.</summary>
    public static IBrush Accent => Resource("FlashAccent");

    public static IBrush OnAccent => Resource("FlashOnAccent");

    public static readonly FontFamily Monospace = new("Cascadia Mono, Consolas, Courier New");

    public static IBrush Highlight(MdColor color) => Resource(HighlightKey(color));

    /// <summary>
    /// Resource key of a highlighter color, built from the enum name: <see cref="MdColor.Red"/> →
    /// "MdHighlightRed". A new color therefore only needs an <see cref="MdColor"/> entry, a brush
    /// per design in App.axaml and its names in the language files.
    /// </summary>
    public static string HighlightKey(MdColor color) => "MdHighlight" + color;

    /// <summary>Font size per heading level relative to body text.</summary>
    public static double HeadingScale(int level) => level switch
    {
        1 => 1.6,
        2 => 1.35,
        3 => 1.15,
        _ => 1.0,
    };

    /// <summary>A key missing from App.axaml shows up in magenta – impossible to overlook.</summary>
    private static IBrush Resource(string key) =>
        Application.Current is { } app
        && app.TryGetResource(key, app.ActualThemeVariant, out var value)
        && value is IBrush brush
            ? brush
            : Brushes.Magenta;
}
