using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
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
    }

    /// <param name="Text">Display text for <see cref="Kind.OrderedNumber"/>.</param>
    private readonly record struct Replacement(int Offset, int Length, Kind Kind, MdLine Line, string Text = "");

    /// <summary>
    /// Shared by every checkbox: elements are rebuilt on each redraw, and a <see cref="Cursor"/>
    /// is a native OS handle that would otherwise pile up undisposed.
    /// </summary>
    private static readonly Cursor HandCursor = new(StandardCursorType.Hand);

    private static readonly Geometry CheckMark = Geometry.Parse("M2.2,5.9 L4.7,8.4 L9.2,3.2");

    private readonly List<Replacement> replacements = new();
    private int cachedLineOffset = -1;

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
            _ => null,
        };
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
        }

        if (!onCaretLine)
        {
            foreach (var marker in md.HiddenMarkers)
                replacements.Add(new Replacement(start + marker.Start, marker.Length, Kind.Hide, md));
        }

        replacements.Sort((a, b) => a.Offset.CompareTo(b.Offset));
        return replacements;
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
