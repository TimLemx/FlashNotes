using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Rendering;

namespace FlashNotes.Services.Markdown;

/// <summary>
/// Draws what goes beyond individual characters: the grey area behind code blocks, the bar
/// to the left of quotes and full-width horizontal rules (<c>---</c>).
/// Consecutive lines share one area or one continuous bar.
/// </summary>
public sealed class MarkdownBlockBackground : IBackgroundRenderer
{
    private const double CodeInset = 8;

    /// <summary>On the caret line <c>---</c> is shown as text – then no line is drawn over it.</summary>
    public int CaretLine { get; set; } = -1;

    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (textView.Document is not { } document || !textView.VisualLinesValid)
            return;

        var width = textView.Bounds.Width;
        var scrollY = textView.ScrollOffset.Y;
        var rulePen = new Pen(MarkdownTheme.Rule, 1);

        Rect? codeBlock = null;
        Rect? quoteBar = null;

        foreach (var visualLine in textView.VisualLines)
        {
            var line = visualLine.FirstDocumentLine;
            var md = MarkdownSyntax.ParseLine(document, line);
            var top = visualLine.VisualTop - scrollY;
            var height = visualLine.Height;

            codeBlock = Extend(drawingContext, codeBlock, md.Block is MdBlock.Code or MdBlock.Fence,
                new Rect(-CodeInset, top, width + CodeInset, height), MarkdownTheme.CodeBackground, 6);

            quoteBar = Extend(drawingContext, quoteBar, md.Block == MdBlock.Quote,
                new Rect(1, top + 2, 3, height - 4), MarkdownTheme.QuoteBar, 1.5);

            if (md.Block == MdBlock.Rule && line.LineNumber != CaretLine)
            {
                var y = top + height / 2 + 0.5;
                drawingContext.DrawLine(rulePen, new Point(0, y), new Point(width, y));
            }
        }

        Flush(drawingContext, codeBlock, MarkdownTheme.CodeBackground, 6);
        Flush(drawingContext, quoteBar, MarkdownTheme.QuoteBar, 1.5);
    }

    /// <summary>Grows a running area by <paramref name="lineRect"/>, or draws it when it ends.</summary>
    private static Rect? Extend(DrawingContext dc, Rect? running, bool belongs, Rect lineRect, IBrush brush, double radius)
    {
        if (belongs)
            return running is { } r ? r.Union(lineRect) : lineRect;

        Flush(dc, running, brush, radius);
        return null;
    }

    private static void Flush(DrawingContext dc, Rect? rect, IBrush brush, double radius)
    {
        if (rect is { } r)
            dc.DrawRectangle(brush, null, r, radius, radius);
    }
}
