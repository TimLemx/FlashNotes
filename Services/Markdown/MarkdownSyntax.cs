using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using AvaloniaEdit.Document;

namespace FlashNotes.Services.Markdown;

public enum MdBlock
{
    Paragraph,
    Heading,
    Quote,
    Bullet,
    Ordered,
    Task,
    Rule,

    /// <summary>The <c>```</c> line that opens or closes a code block.</summary>
    Fence,

    /// <summary>A line inside a code block – nothing is interpreted here.</summary>
    Code,

    /// <summary>First line of a table: <c>| a | b |</c>, directly followed by a delimiter row.</summary>
    TableHeader,

    /// <summary>The <c>| --- | --- |</c> line below the table header.</summary>
    TableDelimiter,

    /// <summary>A body row of a table – every <c>|</c> line after the delimiter row.</summary>
    TableRow,
}

[Flags]
public enum MdStyle
{
    None = 0,
    Bold = 1,
    Italic = 2,
    Strike = 4,
    Code = 8,
    Highlight = 16,
    Link = 32,

    /// <summary>Control characters like <c>**</c> – hidden, shown dimmed on the caret line.</summary>
    Marker = 64,

    /// <summary>Text of a checked-off checklist item.</summary>
    Done = 128,
}

/// <summary>Highlighter color of <c>==Text==</c> (yellow) or <c>=={rot}Text==</c>.</summary>
public enum MdColor
{
    Yellow,
    Orange,
    Red,
    Green,
    Blue,
    Purple,
}

/// <summary>Range within a line (offsets relative to the start of the line).</summary>
public readonly record struct MdSpan(int Start, int Length, MdStyle Style, MdColor Color = MdColor.Yellow);

/// <summary>A link together with its entire Markdown range (for Ctrl+click).</summary>
public readonly record struct MdLink(int Start, int Length, string Url);

/// <summary>
/// Content of a table cell without the surrounding whitespace (offsets within the line).
/// An empty cell has <c>Start == End</c>, one space after its <c>|</c> – typing there gives <c>| x |</c>.
/// </summary>
public readonly record struct MdTableCell(int Start, int End);

/// <summary>
/// What lies before, between and after the cells: whitespace, <c>|</c>, whitespace. The last one
/// has <c>HasPipe = false</c> if the row doesn't end with a <c>|</c> (then it is only trailing whitespace).
/// </summary>
public readonly record struct MdTableSeparator(int Start, int Length, bool HasPipe);

/// <summary>Result of <see cref="MarkdownSyntax.Parse"/> for exactly one line.</summary>
public sealed class MdLine
{
    public MdBlock Block { get; internal set; }

    public int HeadingLevel { get; internal set; }

    /// <summary>Leading spaces/tabs before a list marker.</summary>
    public int Indent { get; internal set; }

    /// <summary>Block marker such as <c>"# "</c>, <c>"- "</c>, <c>"- [ ] "</c>, <c>"> "</c> or <c>"1. "</c>.</summary>
    public int MarkerStart { get; internal set; }

    public int MarkerLength { get; internal set; }

    public int ContentStart => MarkerStart + MarkerLength;

    /// <summary>Number of an ordered list item (<c>3</c> in <c>"3. "</c>).</summary>
    public long OrderedNumber { get; internal set; }

    /// <summary><c>'.'</c> or <c>')'</c> after the number of an ordered list item.</summary>
    public char OrderedDelimiter { get; internal set; }

    /// <summary>Characters of <see cref="OrderedNumber"/> in the text (marker = digits + delimiter + one space).</summary>
    public int OrderedDigits => MarkerLength - 2;

    public bool TaskDone { get; internal set; }

    /// <summary>Position of the character between the brackets of <c>[ ]</c> / <c>[x]</c>.</summary>
    public int TaskStateOffset { get; internal set; }

    public List<MdSpan> Spans { get; } = new();

    /// <summary>Inline control characters that become invisible outside the caret line.</summary>
    public List<MdSpan> HiddenMarkers { get; } = new();

    public List<MdLink> Links { get; } = new();

    public bool IsList => Block is MdBlock.Bullet or MdBlock.Ordered or MdBlock.Task;

    /// <summary>Cells of a table line, left to right (empty for every other line).</summary>
    public List<MdTableCell> Cells { get; } = new();

    /// <summary>For a table line: <see cref="Cells"/>.Count + 1 separators, the first one before the first cell.</summary>
    public List<MdTableSeparator> Separators { get; } = new();

    public bool IsTable => MarkdownSyntax.IsTable(Block);
}

/// <summary>
/// Line-based Markdown parser for the editor. Deliberately not a full CommonMark parser:
/// it recognizes exactly what the editor renders live and returns positions within the line –
/// rendering (<see cref="MarkdownColorizer"/>, <see cref="MarkdownElementGenerator"/>),
/// editing commands (<see cref="MarkdownCommands"/>) and tab titles all use the same source.
///
/// The only structures spanning multiple lines are code blocks (<c>```</c>) and tables; those are
/// provided by <see cref="GetBlockMap"/> once per document version for the whole document.
/// </summary>
public static partial class MarkdownSyntax
{
    // Color names in the text (=={red}…==); yellow is the default and needs none. The parser
    // accepts the names of every language (a note written in German must stay readable after
    // switching to English), new highlights use the active language. Both are set from the
    // language files by SetColorNames – until then (and in tests) the lowercase enum names apply.
    private static Dictionary<string, MdColor> colorsByName =
        Enum.GetValues<MdColor>().ToDictionary(DefaultColorName, StringComparer.Ordinal);

    /// <summary>Name written for each color in the active language.</summary>
    private static Dictionary<MdColor, string> writtenColorNames =
        Enum.GetValues<MdColor>().ToDictionary(color => color, DefaultColorName);

    private static Regex highlightRx = BuildHighlightRx();

    // Order matters: "**" before "*", otherwise **bold** would be recognized as two italic pairs.
    private static readonly (Regex Rx, int OpenLength, int CloseLength, MdStyle Style)[] Emphasis =
    {
        (BoldStarRx(), 2, 2, MdStyle.Bold),
        (BoldUnderscoreRx(), 2, 2, MdStyle.Bold),
        (StrikeRx(), 2, 2, MdStyle.Strike),
        (ItalicStarRx(), 1, 1, MdStyle.Italic),
        (ItalicUnderscoreRx(), 1, 1, MdStyle.Italic),
    };

    [GeneratedRegex(@"^(#{1,6})[ \t]+", RegexOptions.CultureInvariant)]
    private static partial Regex HeadingRx();

    [GeneratedRegex(@"^ {0,3}([-*_])(?:[ \t]*\1){2,}[ \t]*$", RegexOptions.CultureInvariant)]
    private static partial Regex RuleRx();

    [GeneratedRegex(@"^>[ \t]?", RegexOptions.CultureInvariant)]
    private static partial Regex QuoteRx();

    [GeneratedRegex(@"^([ \t]*)[-*+][ \t]\[([ xX])\](?:[ \t]|$)", RegexOptions.CultureInvariant)]
    private static partial Regex TaskRx();

    [GeneratedRegex(@"^([ \t]*)[-*+][ \t]", RegexOptions.CultureInvariant)]
    private static partial Regex BulletRx();

    [GeneratedRegex(@"^([ \t]*)(\d{1,9})([.)])[ \t]", RegexOptions.CultureInvariant)]
    private static partial Regex OrderedRx();

    [GeneratedRegex(@"^[ \t]*(```|~~~)", RegexOptions.CultureInvariant)]
    private static partial Regex FenceRx();

    /// <summary>A table line starts with <c>|</c> – the leading pipe is required, unlike on GitHub,
    /// so a paragraph containing a <c>|</c> never turns into a table while typing.</summary>
    [GeneratedRegex(@"^ {0,3}\|", RegexOptions.CultureInvariant)]
    private static partial Regex TableLineRx();

    [GeneratedRegex(@"^ {0,3}\|[ \t]*:?-+:?[ \t]*(?:\|[ \t]*:?-+:?[ \t]*)*\|?[ \t]*$", RegexOptions.CultureInvariant)]
    private static partial Regex TableDelimiterRx();

    [GeneratedRegex(@"(?<!`)(`+)(?!`)(.+?)(?<!`)\1(?!`)", RegexOptions.CultureInvariant)]
    private static partial Regex CodeRx();

    [GeneratedRegex(@"\[([^\]\0]+)\]\(([^)\s\0]+)\)", RegexOptions.CultureInvariant)]
    private static partial Regex LinkRx();

    [GeneratedRegex(@"(?<![\w(\0])(?:https?://|www\.)[^\s\0<>]*[^\s\0<>.,;:!?)\]'""]", RegexOptions.CultureInvariant)]
    private static partial Regex UrlRx();

    /// <summary>
    /// <c>==Text==</c> or <c>=={name}Text==</c> with one of the accepted color names – an unknown
    /// name is not a color but part of the yellow-highlighted text, as before.
    /// </summary>
    private static Regex BuildHighlightRx()
    {
        var names = string.Join("|", colorsByName.Keys.OrderByDescending(n => n.Length).Select(Regex.Escape));
        return new Regex(@"==(?:\{(" + names + @")\})?(?=\S)(.+?)(?<=\S)==", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    }

    /// <summary>
    /// Color names from the language files: <paramref name="accepted"/> are recognized when reading
    /// (all languages), <paramref name="written"/> is used for new highlights. Names must be a
    /// single word – anything else is ignored. Call before documents are parsed; the accepted set
    /// is meant to stay the same for the whole session.
    /// </summary>
    public static void SetColorNames(IEnumerable<(string Name, MdColor Color)> accepted, IReadOnlyDictionary<MdColor, string> written)
    {
        static bool Valid(string name) => name.Length > 0 && name.All(char.IsLetter);

        var map = new Dictionary<string, MdColor>(colorsByName, StringComparer.Ordinal);
        foreach (var (name, color) in accepted)
        {
            if (Valid(name))
                map[name] = color;
        }

        var names = new Dictionary<MdColor, string>(writtenColorNames);
        foreach (var (color, name) in written)
        {
            if (Valid(name) && map.ContainsKey(name))
                names[color] = name;
        }

        writtenColorNames = names;
        if (map.Count != colorsByName.Count)
        {
            colorsByName = map;
            highlightRx = BuildHighlightRx();
        }
    }

    /// <summary>Name written for <paramref name="color"/> in the active language, e.g. "red".</summary>
    public static string ColorName(MdColor color) => writtenColorNames[color];

    private static string DefaultColorName(MdColor color) => color.ToString().ToLowerInvariant();

    [GeneratedRegex(@"\*\*(?=\S)(.+?)(?<=\S)\*\*", RegexOptions.CultureInvariant)]
    private static partial Regex BoldStarRx();

    [GeneratedRegex(@"(?<![\w_])__(?=\S)(.+?)(?<=\S)__(?![\w_])", RegexOptions.CultureInvariant)]
    private static partial Regex BoldUnderscoreRx();

    [GeneratedRegex(@"~~(?=\S)(.+?)(?<=\S)~~", RegexOptions.CultureInvariant)]
    private static partial Regex StrikeRx();

    [GeneratedRegex(@"(?<!\*)\*(?=[^\s*])(.+?)(?<=[^\s*])\*(?!\*)", RegexOptions.CultureInvariant)]
    private static partial Regex ItalicStarRx();

    [GeneratedRegex(@"(?<!\w)_(?=[^\s_])(.+?)(?<=[^\s_])_(?!\w)", RegexOptions.CultureInvariant)]
    private static partial Regex ItalicUnderscoreRx();

    /// <summary>Opening marker for a highlight in <paramref name="color"/>: <c>==</c> or <c>=={red}</c>.</summary>
    public static string HighlightOpen(MdColor color) =>
        color == MdColor.Yellow ? "==" : "=={" + ColorName(color) + "}";

    public const string HighlightClose = "==";

    /// <summary>Header, delimiter or body row of a table.</summary>
    public static bool IsTable(MdBlock block) => block is MdBlock.TableHeader or MdBlock.TableDelimiter or MdBlock.TableRow;

    /// <summary>
    /// Parses a single line. <paramref name="context"/> comes from <see cref="GetBlockMap"/>: whether
    /// the line is part of a code block or a table can't be seen from the line alone.
    /// </summary>
    public static MdLine Parse(string text, MdBlock context = MdBlock.Paragraph)
    {
        var md = new MdLine();

        if (context is MdBlock.Fence or MdBlock.Code)
        {
            md.Block = context;
            return md;
        }

        if (IsTable(context))
        {
            md.Block = context;
            ParseTableCells(text, md);

            // Cells may be formatted; the "---" of the delimiter row is not.
            if (context != MdBlock.TableDelimiter)
                ParseInline(text, md);

            return md;
        }

        if (HeadingRx().Match(text) is { Success: true } heading)
        {
            md.Block = MdBlock.Heading;
            md.HeadingLevel = heading.Groups[1].Length;
            md.MarkerLength = heading.Length;
        }
        else if (RuleRx().IsMatch(text))
        {
            md.Block = MdBlock.Rule;
            return md;
        }
        else if (QuoteRx().Match(text) is { Success: true } quote)
        {
            md.Block = MdBlock.Quote;
            md.MarkerLength = quote.Length;
        }
        else if (TaskRx().Match(text) is { Success: true } task)
        {
            md.Block = MdBlock.Task;
            SetListMarker(md, task);
            md.TaskStateOffset = task.Groups[2].Index;
            md.TaskDone = task.Groups[2].Value != " ";
        }
        else if (BulletRx().Match(text) is { Success: true } bullet)
        {
            md.Block = MdBlock.Bullet;
            SetListMarker(md, bullet);
        }
        else if (OrderedRx().Match(text) is { Success: true } ordered)
        {
            md.Block = MdBlock.Ordered;
            SetListMarker(md, ordered);
            md.OrderedNumber = long.Parse(ordered.Groups[2].Value, CultureInfo.InvariantCulture);
            md.OrderedDelimiter = ordered.Groups[3].Value[0];
        }

        ParseInline(text, md);

        if (md.Block == MdBlock.Task && md.TaskDone && md.ContentStart < text.Length)
            md.Spans.Add(new MdSpan(md.ContentStart, text.Length - md.ContentStart, MdStyle.Done));

        return md;
    }

    /// <summary>
    /// Like <see cref="Parse"/>, but cached per document version: the colorizer, element generator
    /// and background renderer query every visible line while drawing.
    /// </summary>
    public static MdLine ParseLine(TextDocument document, DocumentLine line)
    {
        var cache = GetCache(document);
        if (!cache.Lines.TryGetValue(line.LineNumber, out var md))
        {
            md = Parse(document.GetText(line), cache.BlockMap[line.LineNumber - 1]);
            cache.Lines[line.LineNumber] = md;
        }

        return md;
    }

    /// <summary>
    /// Splits a table line at every <c>|</c> not escaped as <c>\|</c>. Whitespace around a cell's
    /// content belongs to the separators – the editor draws those as the grid.
    /// </summary>
    private static void ParseTableCells(string text, MdLine md)
    {
        var pipes = new List<int>();
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '|' && (i == 0 || text[i - 1] != '\\'))
                pipes.Add(i);
        }

        if (pipes.Count == 0)
            return;

        for (var k = 0; k < pipes.Count; k++)
        {
            var segmentStart = pipes[k] + 1;
            var segmentEnd = k + 1 < pipes.Count ? pipes[k + 1] : text.Length;

            var start = segmentStart;
            while (start < segmentEnd && char.IsWhiteSpace(text[start]))
                start++;
            var end = segmentEnd;
            while (end > start && char.IsWhiteSpace(text[end - 1]))
                end--;

            if (start == end)
            {
                // Nothing after the last pipe: it closes the row instead of opening a cell.
                if (k + 1 == pipes.Count)
                    break;

                start = end = Math.Min(segmentStart + 1, segmentEnd);
            }

            md.Cells.Add(new MdTableCell(start, end));
        }

        var closed = md.Cells.Count == pipes.Count - 1;
        var previousEnd = 0;
        foreach (var cell in md.Cells)
        {
            md.Separators.Add(new MdTableSeparator(previousEnd, cell.Start - previousEnd, HasPipe: true));
            previousEnd = cell.End;
        }

        md.Separators.Add(new MdTableSeparator(previousEnd, text.Length - previousEnd, closed));
    }

    private static void SetListMarker(MdLine md, Match match)
    {
        md.Indent = match.Groups[1].Length;
        md.MarkerStart = md.Indent;
        md.MarkerLength = match.Length - md.Indent;
    }

    private static void ParseInline(string text, MdLine md)
    {
        var from = md.ContentStart;
        if (from >= text.Length)
            return;

        // Ranges already recognized are replaced with '\0' in the working text so that e.g. a
        // "*" inside `code` or a URL doesn't trigger italics.
        var work = text.ToCharArray();

        foreach (Match m in CodeRx().Matches(text, from))
        {
            var ticks = m.Groups[1].Length;
            AddMarker(md, m.Index, ticks);
            AddMarker(md, m.Index + m.Length - ticks, ticks);
            md.Spans.Add(new MdSpan(m.Index + ticks, m.Length - 2 * ticks, MdStyle.Code));
            Mask(work, m.Index, m.Length);
        }

        foreach (Match m in LinkRx().Matches(new string(work), from))
        {
            var label = m.Groups[1];
            var tailStart = label.Index + label.Length;
            var tailLength = m.Index + m.Length - tailStart;

            AddMarker(md, m.Index, 1);
            AddMarker(md, tailStart, tailLength);
            md.Spans.Add(new MdSpan(label.Index, label.Length, MdStyle.Link));
            md.Links.Add(new MdLink(m.Index, m.Length, m.Groups[2].Value));

            // Only mask the brackets and the URL – the link text may still be formatted.
            Mask(work, m.Index, 1);
            Mask(work, tailStart, tailLength);
        }

        foreach (Match m in UrlRx().Matches(new string(work), from))
        {
            md.Spans.Add(new MdSpan(m.Index, m.Length, MdStyle.Link));
            md.Links.Add(new MdLink(m.Index, m.Length, m.Value));
            Mask(work, m.Index, m.Length);
        }

        foreach (Match m in highlightRx.Matches(new string(work), from))
        {
            var content = m.Groups[2];
            var openLength = content.Index - m.Index;
            var closeStart = m.Index + m.Length - HighlightClose.Length;
            var color = m.Groups[1].Success ? colorsByName[m.Groups[1].Value] : MdColor.Yellow;

            AddMarker(md, m.Index, openLength);
            AddMarker(md, closeStart, HighlightClose.Length);
            md.Spans.Add(new MdSpan(content.Index, content.Length, MdStyle.Highlight, color));
            Mask(work, m.Index, openLength);
            Mask(work, closeStart, HighlightClose.Length);
        }

        foreach (var (rx, openLength, closeLength, style) in Emphasis)
        {
            foreach (Match m in rx.Matches(new string(work), from))
            {
                var closeStart = m.Index + m.Length - closeLength;
                AddMarker(md, m.Index, openLength);
                AddMarker(md, closeStart, closeLength);
                md.Spans.Add(new MdSpan(m.Index + openLength, m.Length - openLength - closeLength, style));
                Mask(work, m.Index, openLength);
                Mask(work, closeStart, closeLength);
            }
        }

        md.HiddenMarkers.Sort((a, b) => a.Start.CompareTo(b.Start));
    }

    private static void AddMarker(MdLine md, int start, int length)
    {
        var span = new MdSpan(start, length, MdStyle.Marker);
        md.HiddenMarkers.Add(span);
        md.Spans.Add(span);
    }

    private static void Mask(char[] work, int start, int length) => Array.Fill(work, '\0', start, length);

    /// <summary>URL of the link at <paramref name="column"/> (0-based within the line), otherwise <c>null</c>.</summary>
    public static string? FindUrlAt(MdLine md, int column)
    {
        foreach (var link in md.Links)
        {
            if (column >= link.Start && column <= link.Start + link.Length)
                return link.Url.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + link.Url : link.Url;
        }

        return null;
    }

    /// <summary>
    /// Hierarchical number of an ordered list item: <c>"1.2"</c> for the second item nested
    /// below item 1, <c>"2"</c> for a top-level item. The Markdown itself stays standard (a nested
    /// list starts again at <c>1.</c>) – only the display combines the numbers.
    /// <c>null</c> if the line isn't an ordered list item.
    /// </summary>
    public static string? OrderedPath(TextDocument document, DocumentLine line)
    {
        var md = ParseLine(document, line);
        if (md.Block != MdBlock.Ordered)
            return null;

        var own = md.OrderedNumber.ToString(CultureInfo.InvariantCulture);

        // The parent is the nearest list item above with less indentation.
        for (var previous = line.PreviousLine; previous is not null; previous = previous.PreviousLine)
        {
            var candidate = ParseLine(document, previous);
            if (!candidate.IsList)
                break;

            if (candidate.Indent < md.Indent)
                return candidate.Block == MdBlock.Ordered ? OrderedPath(document, previous) + "." + own : own;
        }

        return own;
    }

    /// <summary>Line without Markdown control characters – for tab titles.</summary>
    public static string ToPlainText(string line)
    {
        var md = Parse(line);
        if (md.Block == MdBlock.Rule)
            return string.Empty;

        var sb = new StringBuilder(line.Length);
        var hidden = md.HiddenMarkers;
        var next = 0;

        for (var i = md.ContentStart; i < line.Length; i++)
        {
            while (next < hidden.Count && hidden[next].Start + hidden[next].Length <= i)
                next++;

            if (next < hidden.Count && i >= hidden[next].Start)
                continue;

            sb.Append(line[i]);
        }

        return sb.ToString().Trim();
    }

    // ----- Cache, code blocks and tables ---------------------------------------------------

    /// <summary>Everything that only needs to be computed once per document version.</summary>
    private sealed class DocumentCache
    {
        public ITextSourceVersion? Version;
        public MdBlock[] BlockMap = Array.Empty<MdBlock>();
        public readonly Dictionary<int, MdLine> Lines = new();
    }

    private static readonly ConditionalWeakTable<TextDocument, DocumentCache> Caches = new();

    private static DocumentCache GetCache(TextDocument document)
    {
        var cache = Caches.GetOrCreateValue(document);
        var version = document.Version;
        if (cache.Version is not null && ReferenceEquals(cache.Version, version) && cache.BlockMap.Length == document.LineCount)
            return cache;

        cache.Version = version;
        cache.BlockMap = BuildBlockMap(document);
        cache.Lines.Clear();
        return cache;
    }

    /// <summary>
    /// The blocks spanning several lines, per line (index = line number - 1):
    /// <see cref="MdBlock.Fence"/> for a <c>```</c> line, <see cref="MdBlock.Code"/> inside a code
    /// block, <see cref="MdBlock.TableHeader"/> / <see cref="MdBlock.TableDelimiter"/> /
    /// <see cref="MdBlock.TableRow"/> for tables, otherwise <see cref="MdBlock.Paragraph"/>.
    /// An unclosed code block extends to the end of the document, like on GitHub. A table starts
    /// with a <c>|</c> line followed by a delimiter row and ends at the first line without a
    /// leading <c>|</c>.
    /// </summary>
    public static MdBlock[] GetBlockMap(TextDocument document) => GetCache(document).BlockMap;

    private static MdBlock[] BuildBlockMap(TextDocument document)
    {
        var map = new MdBlock[document.LineCount];
        string? openFence = null;
        var inTable = false;

        foreach (var line in document.Lines)
        {
            var index = line.LineNumber - 1;
            var text = document.GetText(line);
            var match = FenceRx().Match(text);

            if (openFence is not null)
            {
                if (match.Success && match.Groups[1].Value == openFence)
                {
                    openFence = null;
                    map[index] = MdBlock.Fence;
                }
                else
                {
                    map[index] = MdBlock.Code;
                }

                continue;
            }

            if (match.Success)
            {
                openFence = match.Groups[1].Value;
                map[index] = MdBlock.Fence;
                inTable = false;
                continue;
            }

            if (inTable && TableLineRx().IsMatch(text))
            {
                map[index] = MdBlock.TableRow;
                continue;
            }

            inTable = false;

            // Marked one line ahead by the header below.
            if (map[index] == MdBlock.TableDelimiter)
            {
                inTable = true;
                continue;
            }

            if (TableLineRx().IsMatch(text) && line.NextLine is { } next && TableDelimiterRx().IsMatch(document.GetText(next)))
            {
                map[index] = MdBlock.TableHeader;
                map[index + 1] = MdBlock.TableDelimiter;
            }
        }

        return map;
    }
}
