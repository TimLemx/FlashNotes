using System;
using System.Linq;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;

namespace FlashNotes.Services.Markdown;

/// <summary>
/// Live formatting in the editor: headings in their own size, **bold**, *italic*,
/// ~~strikethrough~~, ==highlighted== (also in color), `code`, links, quotes, code blocks and
/// checked-off checklist items – right while typing, without a preview window, Bear style.
///
/// A line transformer instead of an XSHD syntax definition: XSHD has no notion of font size,
/// and by using <see cref="MarkdownSyntax"/> the formatting recognizes exactly the same ranges
/// that <see cref="MarkdownElementGenerator"/> hides.
/// </summary>
public sealed class MarkdownColorizer : DocumentColorizingTransformer
{
    protected override void ColorizeLine(DocumentLine line)
    {
        var md = MarkdownSyntax.ParseLine(CurrentContext.Document, line);
        var start = line.Offset;
        var end = line.EndOffset;

        switch (md.Block)
        {
            case MdBlock.Code:
                Apply(start, end, el => SetMonospace(el, MarkdownTheme.Text));
                return;

            case MdBlock.Fence:
                Apply(start, end, el => SetMonospace(el, MarkdownTheme.Muted));
                return;

            case MdBlock.Rule:
                Apply(start, end, el => el.TextRunProperties.SetForegroundBrush(MarkdownTheme.Muted));
                return;

            // Only visible as text on the caret line, otherwise drawn as the line below the header.
            case MdBlock.TableDelimiter:
                Apply(start, end, el => el.TextRunProperties.SetForegroundBrush(MarkdownTheme.Faint));
                return;

            case MdBlock.TableHeader:
                Apply(start, end, el => SetTypeface(el, FontWeight.Bold, null));
                break;

            case MdBlock.Heading:
                var size = CurrentContext.GlobalTextRunProperties.FontRenderingEmSize * MarkdownTheme.HeadingScale(md.HeadingLevel);
                Apply(start, end, el =>
                {
                    el.TextRunProperties.SetFontRenderingEmSize(size);
                    SetTypeface(el, FontWeight.Bold, null);
                });
                Apply(start, start + md.MarkerLength, el => el.TextRunProperties.SetForegroundBrush(MarkdownTheme.Faint));
                break;

            case MdBlock.Quote:
                Apply(start + md.ContentStart, end, el =>
                {
                    el.TextRunProperties.SetForegroundBrush(MarkdownTheme.Muted);
                    SetTypeface(el, null, FontStyle.Italic);
                });
                break;

            case MdBlock.Bullet:
            case MdBlock.Ordered:
                Apply(start + md.MarkerStart, start + md.ContentStart, el => SetTypeface(el, FontWeight.Bold, null));
                break;
        }

        foreach (var span in md.Spans)
            Apply(start + span.Start, start + span.Start + span.Length, el => ApplyStyle(el, span));
    }

    private static void ApplyStyle(VisualLineElement el, MdSpan span)
    {
        var props = el.TextRunProperties;
        var style = span.Style;

        if (style.HasFlag(MdStyle.Marker))
        {
            props.SetForegroundBrush(MarkdownTheme.Faint);
            return;
        }

        if (style.HasFlag(MdStyle.Bold))
            SetTypeface(el, FontWeight.Bold, null);

        if (style.HasFlag(MdStyle.Italic))
            SetTypeface(el, null, FontStyle.Italic);

        // Strikethrough and a checked-off checklist item look the same.
        if ((style & (MdStyle.Strike | MdStyle.Done)) != 0)
        {
            props.SetForegroundBrush(MarkdownTheme.Muted);
            AddDecorations(el, TextDecorations.Strikethrough);
        }

        if (style.HasFlag(MdStyle.Highlight))
            props.SetBackgroundBrush(MarkdownTheme.Highlight(span.Color));

        if (style.HasFlag(MdStyle.Code))
        {
            SetMonospace(el, MarkdownTheme.Text);
            props.SetBackgroundBrush(MarkdownTheme.InlineCodeBackground);
        }

        if (style.HasFlag(MdStyle.Link))
            AddDecorations(el, TextDecorations.Underline);
    }

    /// <summary>
    /// Adds instead of replacing: nested ranges (<c>[~~Text~~](url)</c>) pass over the same
    /// element one after another and should keep both lines.
    /// </summary>
    private static void AddDecorations(VisualLineElement el, TextDecorationCollection decorations)
    {
        var current = el.TextRunProperties.TextDecorations;
        if (current is null || current.Count == 0)
        {
            el.TextRunProperties.SetTextDecorations(decorations);
            return;
        }

        var combined = new TextDecorationCollection();
        combined.AddRange(current);
        foreach (var decoration in decorations)
        {
            if (!combined.Any(d => d.Location == decoration.Location))
                combined.Add(decoration);
        }

        el.TextRunProperties.SetTextDecorations(combined);
    }

    private static void SetMonospace(VisualLineElement el, IBrush foreground)
    {
        var current = el.TextRunProperties.Typeface;
        el.TextRunProperties.SetTypeface(new Typeface(MarkdownTheme.Monospace, current.Style, current.Weight));
        el.TextRunProperties.SetFontRenderingEmSize(CurrentEmSize(el) * 0.93);
        el.TextRunProperties.SetForegroundBrush(foreground);
    }

    private static double CurrentEmSize(VisualLineElement el) => el.TextRunProperties.FontRenderingEmSize;

    private static void SetTypeface(VisualLineElement el, FontWeight? weight, FontStyle? style)
    {
        var current = el.TextRunProperties.Typeface;
        el.TextRunProperties.SetTypeface(new Typeface(current.FontFamily, style ?? current.Style, weight ?? current.Weight));
    }

    private void Apply(int startOffset, int endOffset, Action<VisualLineElement> action)
    {
        if (endOffset > startOffset)
            ChangeLinePart(startOffset, endOffset, action);
    }
}
