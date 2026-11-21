using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace FlashNotes.Services.Markdown;

/// <summary>
/// Replaces Markdown control characters while rendering, without removing them from the
/// document – "live preview" like Bear or Obsidian. What gets saved is still plain Markdown.
///
/// <list type="bullet">
/// <item>Inline markers (<c>**</c>, <c>~~</c>, <c>`</c>, link brackets …) and <c>#</c> become
/// invisible – except on the caret line (<see cref="CaretLine"/>); otherwise, while typing the
/// closing <c>*</c>, you couldn't see that you're still "inside".</item>
/// <item>Block markers are always replaced, even on the caret line: <c>- </c> becomes
/// <c>•</c>, <c>- [ ] </c> a clickable checkbox, <c>&gt; </c> an indent for the quote bar
/// (drawn by <see cref="MarkdownBlockBackground"/>), the <c>2.</c> of a nested ordered item
/// its full path <c>1.2.</c>.</item>
/// </list>
///
/// Technically an element with its own document length replaces the characters – the same
/// mechanism AvaloniaEdit uses for collapsed code folding. The caret jumps over such an
/// element in one step, and Backspace right after it deletes it entirely. The elements are our
/// own (<see cref="ReplacementTextElement"/>), not AvaloniaEdit's – see there for why.
/// </summary>
public sealed class MarkdownElementGenerator : VisualLineElementGenerator
{
    private enum Kind
    {
        Hide,
        Bullet,
        Task,
        QuoteIndent,
        OrderedNumber,

        /// <summary>Whitespace + <c>|</c> + whitespace between table cells: padding and a vertical grid line.</summary>
        TableSeparator,

        /// <summary>Delimiter row of a table: a horizontal line (plus a vertical one at separators).</summary>
        TableRule,
    }

    /// <param name="Text">Display text for <see cref="Kind.OrderedNumber"/>.</param>
    /// <param name="Width">Drawn width of a table element.</param>
    /// <param name="LineX">Position of the vertical grid line within a table element; negative = none.</param>
    private readonly record struct Replacement(int Offset, int Length, Kind Kind, MdLine Line, string Text = "", double Width = 0, double LineX = -1);

    /// <summary>Column widths of a table and the width of every cell's content, per line number.</summary>
    private sealed record TableLayout(double[] Columns, Dictionary<int, double[]> Content);

    /// <summary>Space between a cell's content and the grid line, relative to the font size.</summary>
    private const double CellPadding = 0.6;

    /// <summary>
    /// Shared by every checkbox: elements are rebuilt on each redraw, and a <see cref="Cursor"/>
    /// is a native OS handle that would otherwise pile up undisposed.
    /// </summary>
    private static readonly Cursor HandCursor = new(StandardCursorType.Hand);

    private static readonly Geometry CheckMark = Geometry.Parse("M2.2,5.9 L4.7,8.4 L9.2,3.2");

    private readonly List<Replacement> replacements = new();
    private int cachedLineOffset = -1;

    // Table layouts per header line number. Valid for one document version, caret line and font
    // size: the caret line shows its markers, which makes its cells – and so the columns – wider.
    private readonly Dictionary<int, TableLayout> tableLayouts = new();
    private TextDocument? layoutDocument;
    private ITextSourceVersion? layoutVersion;
    private int layoutCaretLine = -2;
    private double layoutEmSize;

    /// <summary>1-based line number of the caret. -1 = no line excluded.</summary>
    public int CaretLine { get; set; } = -1;

    public override void StartGeneration(ITextRunConstructionContext context)
    {
        base.StartGeneration(context);
        cachedLineOffset = -1;
    }

    public override int GetFirstInterestedOffset(int startOffset)
    {
        foreach (var r in ReplacementsFor(startOffset))
        {
            if (r.Offset >= startOffset)
                return r.Offset;
        }

        return -1;
    }

    public override VisualLineElement? ConstructElement(int offset)
    {
        var match = ReplacementsFor(offset).FirstOrDefault(r => r.Offset == offset);
        if (match.Length == 0)
            return null;

        return match.Kind switch
        {
            Kind.Hide => new ReplacementTextElement(string.Empty, match.Length),
            Kind.Bullet => new ReplacementTextElement(BulletGlyph(match.Line.Indent), match.Length),
            Kind.QuoteIndent => new ReplacementTextElement(" ", match.Length),
            Kind.Task => CreateCheckbox(match),
            Kind.OrderedNumber => new ReplacementTextElement(match.Text, match.Length),
            Kind.TableSeparator or Kind.TableRule => CreateTableElement(match),
            _ => null,
        };
    }

    private TableGridElement CreateTableElement(Replacement r)
    {
        var (height, baseline) = MeasureTextLine(CurrentContext.GlobalTextRunProperties);
        return new TableGridElement(r.Length, r.Width, r.LineX, r.Kind == Kind.TableRule, height, baseline);
    }

    // ----- Elements whose visual length equals their document length ------------------------
    //
    // AvaloniaEdit's own FormattedTextElement / InlineObjectElement occupy ONE visual column,
    // however many characters they replace. Avalonia's hit testing (TextLine.
    // GetCharacterHitFromDistance) however returns document positions, which AvaloniaEdit then
    // treats as visual columns – so every click behind a hidden "=={grün}" landed 7 characters
    // too far right, a double-click on "leugnen" selected the next word. With visual length ==
    // document length both numbers are the same and clicks land where they should. The caret
    // still jumps over such an element in one step (VisualLineElement only stops at its edges).

    /// <summary>Replaces <c>length</c> characters with <c>text</c> (empty = hidden).</summary>
    private sealed class ReplacementTextElement(string text, int length) : VisualLineElement(length, length)
    {
        public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context) =>
            new ReplacementTextRun(text, VisualLength, TextRunProperties);
    }

    private sealed class ReplacementTextRun : DrawableTextRun
    {
        private readonly TextLayout layout;

        public ReplacementTextRun(string text, int length, TextRunProperties properties)
        {
            Length = length;
            Properties = properties;
            layout = new TextLayout(text, properties.Typeface, properties.FontRenderingEmSize, properties.ForegroundBrush);
        }

        public override int Length { get; }

        public override TextRunProperties Properties { get; }

        public override Size Size => new(layout.WidthIncludingTrailingWhitespace, layout.Height);

        public override double Baseline => layout.Baseline;

        public override void Draw(DrawingContext drawingContext, Point origin) => layout.Draw(drawingContext, origin);
    }

    /// <summary>
    /// A piece of the table grid: replaces the characters between two cells (or the <c>---</c>
    /// of the delimiter row) with empty space of a computed width, so the columns line up,
    /// and draws the grid line in it. Visual length = document length, like above.
    /// </summary>
    private sealed class TableGridElement(int length, double width, double lineX, bool horizontal, double height, double baseline)
        : VisualLineElement(length, length)
    {
        public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context) =>
            new TableGridRun(VisualLength, TextRunProperties, width, lineX, horizontal, height, baseline);
    }

    private sealed class TableGridRun(int length, TextRunProperties properties, double width, double lineX, bool horizontal, double height, double baseline)
        : DrawableTextRun
    {
        public override int Length => length;

        public override TextRunProperties Properties => properties;

        public override Size Size => new(width, height);

        public override double Baseline => baseline;

        public override void Draw(DrawingContext drawingContext, Point origin)
        {
            var pen = new Pen(MarkdownTheme.Rule, 1);

            // +0.5 on a whole pixel: a 1px line exactly on the pixel grid instead of a blurry 2px one.
            if (lineX >= 0)
            {
                var x = Math.Round(origin.X + lineX) + 0.5;
                drawingContext.DrawLine(pen, new Point(x, origin.Y), new Point(x, origin.Y + height));
            }

            if (horizontal)
            {
                var y = Math.Round(origin.Y + height / 2) + 0.5;
                drawingContext.DrawLine(pen, new Point(origin.X, y), new Point(origin.X + width, y));
            }
        }
    }

    /// <summary>Like <see cref="InlineObjectElement"/>, but spanning all replaced characters.</summary>
    private sealed class ReplacementControlElement(int length, Control control) : VisualLineElement(length, length)
    {
        public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context) =>
            new InlineObjectRun(VisualLength, TextRunProperties, control);
    }

    private List<Replacement> ReplacementsFor(int offset)
    {
        var document = CurrentContext.Document;
        var line = document.GetLineByOffset(offset);
        if (line.Offset == cachedLineOffset)
            return replacements;

        cachedLineOffset = line.Offset;
        replacements.Clear();

        var md = MarkdownSyntax.ParseLine(document, line);
        var onCaretLine = line.LineNumber == CaretLine;
        var start = line.Offset;

        switch (md.Block)
        {
            case MdBlock.Heading when !onCaretLine:
                replacements.Add(new Replacement(start, md.MarkerLength, Kind.Hide, md));
                break;

            case MdBlock.Rule when !onCaretLine:
                // The actual line is drawn full width by MarkdownBlockBackground.
                if (line.Length > 0)
                    replacements.Add(new Replacement(start, line.Length, Kind.Hide, md));
                break;

            case MdBlock.Quote:
                replacements.Add(new Replacement(start, md.MarkerLength, Kind.QuoteIndent, md));
                break;

            case MdBlock.Bullet:
                replacements.Add(new Replacement(start + md.MarkerStart, 1, Kind.Bullet, md));
                break;

            case MdBlock.Task:
                replacements.Add(new Replacement(start + md.MarkerStart, md.MarkerLength, Kind.Task, md));
                break;

            // Nested ordered items show the full path ("1.2.") instead of their own "2.".
            case MdBlock.Ordered when md.Indent > 0:
                if (MarkdownSyntax.OrderedPath(document, line) is { } path && path.Contains('.'))
                {
                    var length = md.OrderedDigits + 1;
                    replacements.Add(new Replacement(start + md.MarkerStart, length, Kind.OrderedNumber, md, path + md.OrderedDelimiter));
                }
                break;

            // The grid is a block marker – drawn on the caret line too, so the row doesn't jump
            // while typing in it. Only the delimiter row turns back into text there, like "---".
            case MdBlock.TableHeader or MdBlock.TableRow:
            {
                var layout = GetTableLayout(document, line);
                if (layout.Content.TryGetValue(line.LineNumber, out var content))
                    AddTableSeparators(start, md, layout, content, Kind.TableSeparator);
                break;
            }

            case MdBlock.TableDelimiter when !onCaretLine:
            {
                var layout = GetTableLayout(document, line);
                var content = new double[md.Cells.Count];
                for (var k = 0; k < md.Cells.Count; k++)
                {
                    var cell = md.Cells[k];
                    var width = k < layout.Columns.Length ? layout.Columns[k] : 0;
                    if (cell.End > cell.Start)
                    {
                        content[k] = width;
                        replacements.Add(new Replacement(start + cell.Start, cell.End - cell.Start, Kind.TableRule, md, Width: width));
                    }
                }

                AddTableSeparators(start, md, layout, content, Kind.TableRule);
                break;
            }
        }

        if (!onCaretLine)
        {
            foreach (var marker in md.HiddenMarkers)
                replacements.Add(new Replacement(start + marker.Start, marker.Length, Kind.Hide, md));
        }

        replacements.Sort((a, b) => a.Offset.CompareTo(b.Offset));
        return replacements;
    }

    // ----- Tables ---------------------------------------------------------------------------

    /// <summary>
    /// One element per separator: padding after the previous cell's content up to its column
    /// width, the grid line, padding before the next cell. <paramref name="content"/> holds the
    /// drawn width of each cell's content.
    /// </summary>
    private void AddTableSeparators(int start, MdLine md, TableLayout layout, double[] content, Kind kind)
    {
        var pad = CurrentContext.GlobalTextRunProperties.FontRenderingEmSize * CellPadding;

        for (var k = 0; k < md.Separators.Count; k++)
        {
            var separator = md.Separators[k];
            if (separator.Length == 0)
                continue;

            // What's left of the previous column after its content.
            var rest = k > 0 && k - 1 < layout.Columns.Length && k - 1 < content.Length
                ? Math.Max(0, layout.Columns[k - 1] - content[k - 1])
                : 0;

            double width;
            double lineX;
            if (k == 0)
            {
                (lineX, width) = (0, pad);
            }
            else if (k < md.Cells.Count)
            {
                (lineX, width) = (rest + pad, rest + 2 * pad);
            }
            else if (separator.HasPipe)
            {
                (lineX, width) = (rest + pad, rest + pad + 1);
            }
            else
            {
                // Row without a closing "|": only trailing whitespace, no right border.
                replacements.Add(new Replacement(start + separator.Start, separator.Length, Kind.Hide, md));
                continue;
            }

            replacements.Add(new Replacement(start + separator.Start, separator.Length, kind, md, Width: width, LineX: lineX));
        }
    }

    /// <summary>Column widths of the table containing <paramref name="line"/> – computed once per redraw state.</summary>
    private TableLayout GetTableLayout(TextDocument document, DocumentLine line)
    {
        var properties = CurrentContext.GlobalTextRunProperties;
        if (!ReferenceEquals(document, layoutDocument) || !ReferenceEquals(document.Version, layoutVersion)
            || CaretLine != layoutCaretLine || !properties.FontRenderingEmSize.Equals(layoutEmSize))
        {
            tableLayouts.Clear();
            layoutDocument = document;
            layoutVersion = document.Version;
            layoutCaretLine = CaretLine;
            layoutEmSize = properties.FontRenderingEmSize;
        }

        var map = MarkdownSyntax.GetBlockMap(document);
        var header = line;
        while (map[header.LineNumber - 1] != MdBlock.TableHeader && header.PreviousLine is { } previous)
            header = previous;

        if (tableLayouts.TryGetValue(header.LineNumber, out var cached))
            return cached;

        var columns = new List<double>();
        var content = new Dictionary<int, double[]>();

        for (var row = header; row is not null; row = row.NextLine)
        {
            var block = map[row.LineNumber - 1];
            if (!MarkdownSyntax.IsTable(block) || (block == MdBlock.TableHeader && row != header))
                break;

            if (block == MdBlock.TableDelimiter)
                continue;

            var md = MarkdownSyntax.ParseLine(document, row);
            var text = document.GetText(row);
            var widths = new double[md.Cells.Count];

            for (var k = 0; k < widths.Length; k++)
            {
                widths[k] = MeasureCell(text, md, md.Cells[k], row.LineNumber == CaretLine, block == MdBlock.TableHeader, properties);
                if (k == columns.Count)
                    columns.Add(0);
                columns[k] = Math.Max(columns[k], widths[k]);
            }

            content[row.LineNumber] = widths;
        }

        // An empty column stays wide enough to click into.
        var minimum = properties.FontRenderingEmSize * 2;
        var layout = new TableLayout(columns.Select(c => Math.Max(c, minimum)).ToArray(), content);
        tableLayouts[header.LineNumber] = layout;
        return layout;
    }

    /// <summary>
    /// Width of a cell's content as <see cref="MarkdownColorizer"/> draws it: hidden markers left
    /// out (unless revealed on the caret line), bold/italic/code in their own font.
    /// </summary>
    private static double MeasureCell(string text, MdLine md, MdTableCell cell, bool revealMarkers, bool header, TextRunProperties properties)
    {
        var width = 0.0;
        var run = new StringBuilder();
        var runStyle = MdStyle.None;

        for (var i = cell.Start; i < cell.End; i++)
        {
            var style = MdStyle.None;
            var hidden = false;
            foreach (var span in md.Spans)
            {
                if (i < span.Start || i >= span.Start + span.Length)
                    continue;

                if (span.Style == MdStyle.Marker)
                    hidden |= !revealMarkers;
                else
                    style |= span.Style & (MdStyle.Bold | MdStyle.Italic | MdStyle.Code);
            }

            if (hidden)
                continue;

            if (run.Length > 0 && style != runStyle)
            {
                width += MeasureRun(run.ToString(), runStyle, header, properties);
                run.Clear();
            }

            runStyle = style;
            run.Append(text[i]);
        }

        if (run.Length > 0)
            width += MeasureRun(run.ToString(), runStyle, header, properties);

        return width;
    }

    private static double MeasureRun(string text, MdStyle style, bool header, TextRunProperties properties)
    {
        var current = properties.Typeface;
        var code = style.HasFlag(MdStyle.Code);
        var typeface = new Typeface(
            code ? MarkdownTheme.Monospace : current.FontFamily,
            style.HasFlag(MdStyle.Italic) ? FontStyle.Italic : current.Style,
            header || style.HasFlag(MdStyle.Bold) ? FontWeight.Bold : current.Weight);
        var size = properties.FontRenderingEmSize * (code ? 0.93 : 1);

        using var layout = new TextLayout(text, typeface, size, foreground: null);
        return layout.WidthIncludingTrailingWhitespace;
    }

    /// <summary>Nested lists alternate the symbol like in Notion: •, ◦, ▪.</summary>
    private static string BulletGlyph(int indent) => (indent / 2 % 3) switch
    {
        0 => "•",
        1 => "◦",
        _ => "▪",
    };

    private VisualLineElement CreateCheckbox(Replacement r)
    {
        var done = r.Line.TaskDone;
        var box = new Border
        {
            Width = 13,
            Height = 13,
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1.5),
            BorderBrush = done ? MarkdownTheme.Accent : MarkdownTheme.Muted,
            Background = done ? MarkdownTheme.Accent : Brushes.Transparent,
            Margin = new Thickness(1, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = HandCursor,
            Child = done
                ? new Path
                {
                    Data = CheckMark,
                    Stroke = MarkdownTheme.OnAccent,
                    StrokeThickness = 1.7,
                    StrokeLineCap = PenLineCap.Round,
                    StrokeJoin = PenLineJoin.Round,
                    Width = 10,
                    Height = 10,
                }
                : null,
        };

        // An inline object is aligned via its baseline offset. A slot exactly as tall as a text
        // line, with the line's real baseline, coincides with the line box – the box centered
        // in it is centered to the text, for any font and size, without making the line taller.
        var (lineHeight, baseline) = MeasureTextLine(CurrentContext.GlobalTextRunProperties);
        var slot = new Panel { Height = lineHeight, Children = { box } };
        TextBlock.SetBaselineOffset(slot, baseline);

        var element = new ReplacementControlElement(r.Length, slot);
        var textView = CurrentContext.TextView;
        var stateDelta = r.Line.TaskStateOffset - r.Line.MarkerStart;

        box.PointerPressed += (_, e) =>
        {
            // Handle it before the TextArea interprets the click as caret placement.
            e.Handled = true;

            var visualLine = textView.VisualLines.FirstOrDefault(vl => vl.Elements.Contains(element));
            if (visualLine is null || textView.Document is not { } document)
                return;

            var stateOffset = visualLine.StartOffset + element.RelativeTextOffset + stateDelta;
            document.Replace(stateOffset, 1, done ? " " : "x");
        };

        return element;
    }

    /// <summary>Height and baseline of a single text line, measured exactly as Avalonia lays it out.</summary>
    private static (double Height, double Baseline) MeasureTextLine(TextRunProperties properties)
    {
        using var layout = new TextLayout("X", properties.Typeface, properties.FontRenderingEmSize, foreground: null);
        var line = layout.TextLines[0];
        return (line.Height, line.Baseline);
    }
}
