using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;

namespace FlashNotes.Services.Markdown;

/// <summary>Block types for the slash menu and the keyboard shortcuts.</summary>
public enum MdBlockCommand
{
    Paragraph,
    Heading1,
    Heading2,
    Heading3,
    Bullet,
    Numbered,
    Task,
    Quote,
    CodeBlock,
    Rule,

    /// <summary>Inserted via <see cref="MarkdownCommands.InsertTable"/>, not <see cref="MarkdownCommands.SetBlock"/>.</summary>
    Table,
}

/// <summary>
/// Editing commands like in Bear/Notion: Enter continues lists, Tab indents list items,
/// Ctrl+B/I/… wraps the selection in Markdown, Ctrl+Enter checks off checklist items.
/// All commands work directly on the Markdown text – every action is one undo step.
/// Returning <c>false</c> means: not responsible, the editor should use its default behavior.
/// </summary>
public static partial class MarkdownCommands
{
    [GeneratedRegex(@"^(?:#{1,6}[ \t]+|>[ \t]?|[ \t]*[-*+][ \t]\[[ xX]\](?:[ \t]|$)|[ \t]*[-*+][ \t]|[ \t]*\d{1,9}[.)][ \t])", RegexOptions.CultureInvariant)]
    private static partial Regex BlockPrefixRx();

    /// <summary>Enter in a list item or quote: start the next item or end the list.</summary>
    public static bool ContinueBlock(TextArea area)
    {
        if (!area.Selection.IsEmpty)
            return false;

        var document = area.Document;
        var caret = area.Caret.Offset;
        var line = document.GetLineByOffset(caret);
        var md = MarkdownSyntax.ParseLine(document, line);

        if (!md.IsList && md.Block != MdBlock.Quote)
            return false;

        var contentStart = line.Offset + md.ContentStart;
        if (caret < contentStart)
            return false;

        var text = document.GetText(line);

        // Empty item + Enter ends the list (when indented: one level back first) – like in Notion.
        if (string.IsNullOrWhiteSpace(text[md.ContentStart..]))
        {
            if (md.Indent > 0)
                return Indent(area, outdent: true);

            document.Replace(line.Offset, line.Length, string.Empty);
            return true;
        }

        var prefix = text[..md.MarkerStart] + NextMarker(md, text);
        var newline = TextUtilities.GetNewLineFromDocument(document, line.LineNumber);

        using (document.RunUpdate())
        {
            document.Insert(caret, newline + prefix);
            area.Caret.Offset = caret + newline.Length + prefix.Length;

            // An item inserted in the middle pushes the following numbers up by one.
            if (md.Block == MdBlock.Ordered)
                RenumberOrderedList(document, line);
        }

        area.Caret.BringCaretToView();
        return true;
    }

    private static string NextMarker(MdLine md, string lineText) => md.Block switch
    {
        MdBlock.Task => lineText[md.MarkerStart] + " [ ] ",
        MdBlock.Ordered => (md.OrderedNumber + 1).ToString(CultureInfo.InvariantCulture) + md.OrderedDelimiter + " ",
        MdBlock.Quote => "> ",
        _ => lineText[md.MarkerStart] + " ",
    };

    /// <summary>
    /// Numbers all ordered items of the list containing <paramref name="anyLine"/> consecutively,
    /// per nesting level: a nested list starts at 1 (displayed as "1.1", see
    /// <see cref="MarkdownSyntax.OrderedPath"/>), a top-level list keeps its first number
    /// (lists may deliberately start at 5). A bullet or checklist item on the same level ends
    /// a numbered run – the next numbered item starts over.
    /// </summary>
    private static void RenumberOrderedList(TextDocument document, DocumentLine anyLine)
    {
        var first = anyLine;
        while (first.PreviousLine is { } previous && MarkdownSyntax.ParseLine(document, previous).IsList)
            first = previous;

        // Open levels from the outside in: indentation and the last number used on that level.
        var levels = new List<(int Indent, long Number)>();

        for (var line = first; line is not null; line = line.NextLine)
        {
            var md = MarkdownSyntax.ParseLine(document, line);
            if (!md.IsList)
                break;

            while (levels.Count > 0 && levels[^1].Indent > md.Indent)
                levels.RemoveAt(levels.Count - 1);

            var continuesLevel = levels.Count > 0 && levels[^1].Indent == md.Indent;

            if (md.Block != MdBlock.Ordered)
            {
                if (continuesLevel)
                    levels.RemoveAt(levels.Count - 1);
                continue;
            }

            var number = continuesLevel ? levels[^1].Number + 1
                : md.Indent == 0 ? md.OrderedNumber
                : 1;

            if (continuesLevel)
                levels[^1] = (md.Indent, number);
            else
                levels.Add((md.Indent, number));

            if (number != md.OrderedNumber)
                document.Replace(line.Offset + md.MarkerStart, md.OrderedDigits, number.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Tab / Shift+Tab on a list item: indent or outdent by one level.</summary>
    public static bool Indent(TextArea area, bool outdent)
    {
        var document = area.Document;
        var selection = area.Selection;
        var startLine = document.GetLineByOffset(selection.IsEmpty ? area.Caret.Offset : selection.SurroundingSegment.Offset);
        var endLine = document.GetLineByOffset(selection.IsEmpty ? area.Caret.Offset : selection.SurroundingSegment.EndOffset);

        if (!MarkdownSyntax.ParseLine(document, startLine).IsList)
            return false;

        using (document.RunUpdate())
        {
            for (var line = startLine; line is not null; line = line.NextLine)
            {
                var md = MarkdownSyntax.ParseLine(document, line);
                if (md.IsList)
                {
                    var step = md.Block == MdBlock.Ordered ? 3 : 2;
                    if (!outdent)
                    {
                        document.Insert(line.Offset, new string(' ', step));
                    }
                    else
                    {
                        var text = document.GetText(line);
                        var remove = text.StartsWith('\t') ? 1 : Math.Min(step, md.Indent);
                        if (remove > 0)
                            document.Remove(line.Offset, remove);
                    }
                }

                if (line == endLine)
                    break;
            }

            // Tab on "2." turns it into the first item of a nested list ("1.1"), the items
            // after it move up ("3." becomes "2."); Shift+Tab does the reverse.
            RenumberOrderedList(document, startLine);
        }

        return true;
    }

    /// <summary>
    /// Wraps the selection in <paramref name="open"/>/<paramref name="close"/> (Ctrl+B, Ctrl+I, …)
    /// or removes them if the selection is already formatted that way. Without <paramref name="close"/>
    /// the closing marker is the same as the opening one (<c>**</c>), otherwise e.g. <c>=={rot}</c>/<c>==</c>.
    /// Without a selection the word under the caret is formatted; if the caret isn't inside a
    /// word, an empty pair is inserted with the caret in the middle.
    /// </summary>
    public static void ToggleWrap(TextArea area, string open, string? close = null)
    {
        close ??= open;
        var document = area.Document;
        var (start, end) = SelectionOrWord(area);
        var o = open.Length;
        var c = close.Length;

        using (document.RunUpdate())
        {
            if (start == end)
            {
                document.Insert(start, open + close);
                area.Caret.Offset = start + o;
                return;
            }

            var wrappedOutside = start >= o && end + c <= document.TextLength
                                 && document.GetText(start - o, o) == open
                                 && document.GetText(end, c) == close;

            var inner = document.GetText(start, end - start);
            var wrappedInside = inner.Length >= o + c && inner.StartsWith(open) && inner.EndsWith(close);

            if (wrappedOutside)
            {
                document.Remove(end, c);
                document.Remove(start - o, o);
                Select(area, start - o, end - o);
            }
            else if (wrappedInside)
            {
                document.Remove(end - c, c);
                document.Remove(start, o);
                Select(area, start, end - o - c);
            }
            else
            {
                document.Insert(end, close);
                document.Insert(start, open);
                Select(area, start + o, end + o);
            }
        }
    }

    /// <summary>
    /// Right-click menu: highlight the selection in a color. If it is already inside a
    /// highlight, only the color changes; the same color again – or <c>null</c> – removes
    /// the highlight.
    /// </summary>
    public static void SetHighlight(TextArea area, MdColor? color)
    {
        var document = area.Document;
        var (start, end) = SelectionOrWord(area);

        using (document.RunUpdate())
        {
            if (FindHighlight(document, start, end) is { } existing)
            {
                var (openStart, openLength, contentStart, contentLength, current) = existing;
                var closeStart = contentStart + contentLength;

                if (color is null || color == current)
                {
                    document.Remove(closeStart, MarkdownSyntax.HighlightClose.Length);
                    document.Remove(openStart, openLength);
                    Select(area, openStart, openStart + contentLength);
                }
                else
                {
                    var open = MarkdownSyntax.HighlightOpen(color.Value);
                    document.Replace(openStart, openLength, open);
                    Select(area, openStart + open.Length, openStart + open.Length + contentLength);
                }

                return;
            }

            if (color is not null)
                ToggleWrap(area, MarkdownSyntax.HighlightOpen(color.Value), MarkdownSyntax.HighlightClose);
        }
    }

    /// <summary>Highlight containing <paramref name="start"/>..<paramref name="end"/> (the markers may be part of the selection).</summary>
    private static (int OpenStart, int OpenLength, int ContentStart, int ContentLength, MdColor Color)? FindHighlight(TextDocument document, int start, int end)
    {
        var line = document.GetLineByOffset(start);
        if (end > line.EndOffset)
            return null;

        var md = MarkdownSyntax.ParseLine(document, line);
        foreach (var span in md.Spans)
        {
            if (!span.Style.HasFlag(MdStyle.Highlight))
                continue;

            var open = md.HiddenMarkers.FindLast(m => m.Start + m.Length == span.Start);
            var spanStart = line.Offset + open.Start;
            var spanEnd = line.Offset + span.Start + span.Length + MarkdownSyntax.HighlightClose.Length;

            if (start >= spanStart && end <= spanEnd)
                return (spanStart, open.Length, line.Offset + span.Start, span.Length, span.Color);
        }

        return null;
    }

    /// <summary>
    /// Inline formats covering the whole selection (or the caret position) – for the active
    /// buttons in the right-click menu. <c>Highlight</c> is <c>null</c> if nothing is highlighted.
    /// </summary>
    public static (MdStyle Styles, MdColor? Highlight) StylesAt(TextArea area)
    {
        var document = area.Document;
        var (start, end) = SelectionOrWord(area);
        var line = document.GetLineByOffset(start);
        if (end > line.EndOffset)
            return (MdStyle.None, null);

        var md = MarkdownSyntax.ParseLine(document, line);
        var from = start - line.Offset;
        var to = end - line.Offset;
        var styles = MdStyle.None;
        MdColor? highlight = null;

        foreach (var span in md.Spans)
        {
            if (span.Style == MdStyle.Marker || from < span.Start || to > span.Start + span.Length)
                continue;

            styles |= span.Style;
            if (span.Style.HasFlag(MdStyle.Highlight))
                highlight = span.Color;
        }

        return (styles, highlight);
    }

    /// <summary>Ctrl+K: turn the selection into a link; the caret lands where something is still missing.</summary>
    public static void InsertLink(TextArea area)
    {
        var document = area.Document;
        var (start, end) = SelectionOrWord(area);
        var selected = document.GetText(start, end - start);

        if (selected.Length == 0)
        {
            document.Insert(start, "[]()");
            area.Caret.Offset = start + 1;
        }
        else if (selected.StartsWith("http", StringComparison.OrdinalIgnoreCase) || selected.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
        {
            document.Replace(start, end - start, $"[]({selected})");
            area.Caret.Offset = start + 1;
        }
        else
        {
            document.Replace(start, end - start, $"[{selected}]()");
            area.Caret.Offset = start + selected.Length + 3;
        }

        area.ClearSelection();
    }

    /// <summary>
    /// Writes <paramref name="text"/> at the caret (replaces a selection) – with a space in front
    /// if it would otherwise stick to the preceding word. E.g. the stopwatch's "⏱ 12:34".
    /// </summary>
    public static void InsertAtCaret(TextArea area, string text)
    {
        if (!area.Selection.IsEmpty)
        {
            area.Selection.ReplaceSelectionWithText(text);
            return;
        }

        var document = area.Document;
        var offset = area.Caret.Offset;
        if (offset > 0 && !char.IsWhiteSpace(document.GetCharAt(offset - 1)))
            text = " " + text;

        document.Insert(offset, text);
    }

    /// <summary>Ctrl+Enter: check off a checklist item – or turn the line into a checklist item first.</summary>
    public static void ToggleTask(TextArea area)
    {
        var document = area.Document;
        var line = document.GetLineByOffset(area.Caret.Offset);
        var md = MarkdownSyntax.ParseLine(document, line);

        if (md.Block == MdBlock.Task)
        {
            document.Replace(line.Offset + md.TaskStateOffset, 1, md.TaskDone ? " " : "x");
            return;
        }

        SetBlock(area, MdBlockCommand.Task);
    }

    /// <summary>Ctrl+1/2/3: set a heading; the same level again turns it back into text.</summary>
    public static void ToggleHeading(TextArea area, int level)
    {
        var document = area.Document;
        var md = MarkdownSyntax.ParseLine(document, document.GetLineByOffset(area.Caret.Offset));

        var target = md.Block == MdBlock.Heading && md.HeadingLevel == level
            ? MdBlockCommand.Paragraph
            : MdBlockCommand.Heading1 + (level - 1);

        SetBlock(area, target);
    }

    /// <summary>
    /// Turns the caret line into a block of type <paramref name="kind"/>, replacing an existing
    /// block marker. <paramref name="removeFrom"/>/<paramref name="removeLength"/> additionally
    /// remove text (the typed <c>/command</c> input of the slash menu).
    /// </summary>
    public static void SetBlock(TextArea area, MdBlockCommand kind, int removeFrom = -1, int removeLength = 0)
    {
        var document = area.Document;

        using (document.RunUpdate())
        {
            if (removeFrom >= 0 && removeLength > 0)
                document.Remove(removeFrom, removeLength);

            var line = document.GetLineByOffset(Math.Max(0, removeFrom >= 0 ? removeFrom : area.Caret.Offset));
            var text = document.GetText(line);
            var existing = BlockPrefixRx().Match(text);

            // List indentation is kept so nested items stay nested.
            var indent = existing.Success ? existing.Value[..(existing.Value.Length - existing.Value.TrimStart(' ', '\t').Length)] : string.Empty;
            if (kind is not (MdBlockCommand.Bullet or MdBlockCommand.Numbered or MdBlockCommand.Task))
                indent = string.Empty;

            var prefixLength = existing.Success ? existing.Length : 0;
            var newline = TextUtilities.GetNewLineFromDocument(document, line.LineNumber);

            switch (kind)
            {
                case MdBlockCommand.CodeBlock:
                {
                    var content = text[prefixLength..];
                    var block = "```" + newline + content + newline + "```";
                    document.Replace(line.Offset, line.Length, block);
                    area.Caret.Offset = line.Offset + 3 + newline.Length + content.Length;
                    return;
                }

                case MdBlockCommand.Rule:
                {
                    var content = text[prefixLength..];
                    var replacement = content.Trim().Length == 0 ? "---" + newline : content + newline + "---" + newline;
                    document.Replace(line.Offset, line.Length, replacement);
                    area.Caret.Offset = line.Offset + replacement.Length;
                    return;
                }
            }

            var prefix = kind switch
            {
                MdBlockCommand.Heading1 => "# ",
                MdBlockCommand.Heading2 => "## ",
                MdBlockCommand.Heading3 => "### ",
                MdBlockCommand.Bullet => "- ",
                MdBlockCommand.Numbered => "1. ",
                MdBlockCommand.Task => "- [ ] ",
                MdBlockCommand.Quote => "> ",
                _ => string.Empty,
            };

            var caretInContent = Math.Max(0, area.Caret.Offset - (line.Offset + prefixLength));
            document.Replace(line.Offset, prefixLength, indent + prefix);
            area.Caret.Offset = Math.Min(line.Offset + indent.Length + prefix.Length + caretInContent, line.EndOffset);

            // "1." in the middle of a numbered list continues the count instead.
            if (kind == MdBlockCommand.Numbered)
                RenumberOrderedList(document, line);
        }
    }

    // ----- Tables --------------------------------------------------------------------------

    /// <summary>
    /// "/table": a table with the given column titles, a delimiter row and one empty row. The
    /// first title is selected – typing replaces it. Text that was on the line moves below the
    /// table, because a table needs lines of its own.
    /// </summary>
    public static void InsertTable(TextArea area, IReadOnlyList<string> titles, int removeFrom = -1, int removeLength = 0)
    {
        var document = area.Document;

        using (document.RunUpdate())
        {
            if (removeFrom >= 0 && removeLength > 0)
                document.Remove(removeFrom, removeLength);

            var line = document.GetLineByOffset(Math.Max(0, removeFrom >= 0 ? removeFrom : area.Caret.Offset));
            var newline = TextUtilities.GetNewLineFromDocument(document, line.LineNumber);
            var rest = document.GetText(line).Trim();

            var table = "| " + string.Join(" | ", titles) + " |" + newline
                        + "|" + string.Concat(Enumerable.Repeat(" --- |", titles.Count)) + newline
                        + EmptyTableRow(titles.Count);

            document.Replace(line.Offset, line.Length, rest.Length == 0 ? table : table + newline + rest);
            Select(area, line.Offset + 2, line.Offset + 2 + titles[0].Length);
        }
    }

    /// <summary>
    /// Tab / Shift+Tab in a table. Tab goes right within the row; in the last cell it adds a new
    /// column to the whole table (Tab = right, Enter = down, which adds rows). Shift+Tab goes to
    /// the previous cell, from the first cell of a row to the end of the row above (the delimiter
    /// row is skipped). <c>false</c> = not in a table.
    /// </summary>
    public static bool TableTab(TextArea area, bool backwards)
    {
        var document = area.Document;
        var caret = area.Caret.Offset;
        var line = document.GetLineByOffset(caret);
        var map = MarkdownSyntax.GetBlockMap(document);
        if (!MarkdownSyntax.IsTable(map[line.LineNumber - 1]))
            return false;

        var (first, last) = TableBounds(map, line);
        var onDelimiter = map[line.LineNumber - 1] == MdBlock.TableDelimiter;
        area.ClearSelection();

        if (!backwards && !onDelimiter)
        {
            TableTabRight(area, line, first, last);
            return true;
        }

        var cells = new List<(int Start, int End)>();
        for (var row = first; row is not null; row = row.NextLine)
        {
            if (map[row.LineNumber - 1] != MdBlock.TableDelimiter)
            {
                foreach (var cell in MarkdownSyntax.ParseLine(document, row).Cells)
                    cells.Add((row.Offset + cell.Start, row.Offset + cell.End));
            }

            if (row == last)
                break;
        }

        // The cell the caret is in (or right before): the first one that doesn't end before it.
        var current = cells.FindIndex(c => c.End >= caret);
        if (current < 0)
            current = cells.Count;

        // On the delimiter row the caret is already "before" the first body cell.
        var target = backwards ? current - 1 : current;

        // Shift+Tab in the very first cell: stay – but handled, Tab must not leave the editor.
        if (target >= 0 && target < cells.Count)
            area.Caret.Offset = cells[target].End;

        return true;
    }

    /// <summary>
    /// Tab in a header or body row: the next cell of the row. A row shorter than the header gets
    /// the missing cell; in the last column every line of the table gets a new one – one undo step.
    /// </summary>
    private static void TableTabRight(TextArea area, DocumentLine line, DocumentLine first, DocumentLine last)
    {
        var document = area.Document;
        var caret = area.Caret.Offset;
        var md = MarkdownSyntax.ParseLine(document, line);

        // The cell the caret is in (or right before); after the closing "|" = the last one.
        var column = md.Cells.FindIndex(c => line.Offset + c.End >= caret);
        if (column < 0)
            column = md.Cells.Count - 1;

        if (column + 1 < md.Cells.Count)
        {
            area.Caret.Offset = line.Offset + md.Cells[column + 1].End;
            return;
        }

        var columns = ColumnCount(document, first);

        using (document.RunUpdate())
        {
            if (column + 1 < columns)
            {
                AppendTableCells(document, line, md, 1, delimiter: false);
            }
            else
            {
                // Collect first, then insert: the lines' parse results change with every insert.
                var rows = new List<(DocumentLine Line, MdLine Md, bool Delimiter)>();
                for (var row = first; row is not null; row = row.NextLine)
                {
                    var block = MarkdownSyntax.GetBlockMap(document)[row.LineNumber - 1];
                    rows.Add((row, MarkdownSyntax.ParseLine(document, row), block == MdBlock.TableDelimiter));
                    if (row == last)
                        break;
                }

                // Every line gets as many cells as needed for columns + 1 – short rows are filled up.
                foreach (var (row, rowMd, delimiter) in rows)
                {
                    var missing = columns + 1 - rowMd.Cells.Count;
                    if (missing > 0)
                        AppendTableCells(document, row, rowMd, missing, delimiter);
                }
            }

            var cells = MarkdownSyntax.ParseLine(document, line).Cells;
            if (column + 1 < cells.Count)
                area.Caret.Offset = line.Offset + cells[column + 1].End;
        }
    }

    /// <summary>
    /// Appends <paramref name="count"/> empty cells (<c>"  |"</c>, in the delimiter row <c>" --- |"</c>)
    /// right after the row's closing <c>|</c> – or closes a row without one first.
    /// </summary>
    private static void AppendTableCells(TextDocument document, DocumentLine line, MdLine md, int count, bool delimiter)
    {
        var text = document.GetText(line);
        var closed = md.Separators.Count > 0 && md.Separators[^1].HasPipe;
        var at = closed ? line.Offset + text.LastIndexOf('|') + 1 : line.EndOffset;
        var cell = delimiter ? " --- |" : "  |";

        document.Insert(at, (closed ? string.Empty : " |") + string.Concat(Enumerable.Repeat(cell, count)));
    }

    /// <summary>
    /// Enter in a table: a new empty row below (a row can't be split into two lines). Enter in
    /// an empty last row ends the table, like Enter on an empty list item. <c>false</c> = not in a table.
    /// </summary>
    public static bool TableEnter(TextArea area)
    {
        if (!area.Selection.IsEmpty)
            return false;

        var document = area.Document;
        var line = document.GetLineByOffset(area.Caret.Offset);
        var map = MarkdownSyntax.GetBlockMap(document);
        var block = map[line.LineNumber - 1];
        if (!MarkdownSyntax.IsTable(block))
            return false;

        var (first, last) = TableBounds(map, line);
        var md = MarkdownSyntax.ParseLine(document, line);

        if (block == MdBlock.TableRow && line == last && md.Cells.TrueForAll(c => c.Start == c.End))
        {
            document.Replace(line.Offset, line.Length, string.Empty);
            return true;
        }

        // Below the header means below the delimiter row – otherwise the table would break apart.
        var after = block == MdBlock.TableHeader && line.NextLine is { } delimiter ? delimiter : line;
        InsertTableRow(area, after, ColumnCount(document, first));
        return true;
    }

    /// <summary>
    /// Backspace at the start of a table cell. The grid between two cells is one element for the
    /// editor, so Backspace would delete the whole "| " – the row then stops being a table row
    /// and the line slides into the one above. Instead: at the start of a cell go to the end of
    /// the previous one; at the start of an empty body row remove the whole row.
    /// <c>false</c> = not at a cell start, normal Backspace inside the cell text.
    /// </summary>
    public static bool TableBackspace(TextArea area)
    {
        if (!area.Selection.IsEmpty)
            return false;

        var document = area.Document;
        var caret = area.Caret.Offset;
        var line = document.GetLineByOffset(caret);
        var map = MarkdownSyntax.GetBlockMap(document);
        var block = map[line.LineNumber - 1];

        // The delimiter row is plain text on the caret line – edited like any text.
        if (block is not (MdBlock.TableHeader or MdBlock.TableRow))
            return false;

        var md = MarkdownSyntax.ParseLine(document, line);
        var column = caret - line.Offset;

        // Which separator ends exactly at the caret: 0 = start of the first cell (or the line).
        var separator = column == 0 ? 0 : md.Separators.FindIndex(s => s.HasPipe && s.Length > 0 && s.Start + s.Length == column);
        if (separator < 0)
            return false;

        if (separator > 0 && separator - 1 < md.Cells.Count)
        {
            area.Caret.Offset = line.Offset + md.Cells[separator - 1].End;
            return true;
        }

        // First cell: the end of the previous row's last cell (skipping the delimiter row).
        var previous = line.PreviousLine;
        if (previous is not null && map[previous.LineNumber - 1] == MdBlock.TableDelimiter)
            previous = previous.PreviousLine;

        var target = previous is not null && MarkdownSyntax.IsTable(map[previous.LineNumber - 1])
                     && MarkdownSyntax.ParseLine(document, previous).Cells is { Count: > 0 } cells
            ? previous.Offset + cells[^1].End
            : -1;

        if (block == MdBlock.TableRow && md.Cells.TrueForAll(c => c.Start == c.End) && line.PreviousLine is { } above)
        {
            // An empty row: Backspace removes it, like it would remove an empty line.
            document.Remove(above.EndOffset, line.EndOffset - above.EndOffset);
            area.Caret.Offset = target >= 0 ? target : above.EndOffset;
            return true;
        }

        if (target >= 0)
            area.Caret.Offset = target;

        // Even without a target: never merge a table row into the line above.
        return true;
    }

    /// <summary>
    /// Delete at the end of a table cell: does nothing instead of deleting the grid to the next
    /// cell (or joining the next row onto this one). <c>false</c> = inside the cell text.
    /// </summary>
    public static bool TableDelete(TextArea area)
    {
        if (!area.Selection.IsEmpty)
            return false;

        var document = area.Document;
        var caret = area.Caret.Offset;
        var line = document.GetLineByOffset(caret);
        var map = MarkdownSyntax.GetBlockMap(document);
        if (map[line.LineNumber - 1] is not (MdBlock.TableHeader or MdBlock.TableRow))
            return false;

        var column = caret - line.Offset;
        var md = MarkdownSyntax.ParseLine(document, line);

        return column == line.Length || md.Separators.Exists(s => s.HasPipe && s.Length > 0 && s.Start == column);
    }

    /// <summary>Inserts an empty row below <paramref name="after"/> and puts the caret into its first cell.</summary>
    private static void InsertTableRow(TextArea area, DocumentLine after, int columns)
    {
        var document = area.Document;
        var newline = TextUtilities.GetNewLineFromDocument(document, after.LineNumber);
        var at = after.EndOffset;

        document.Insert(at, newline + EmptyTableRow(columns));

        // "|  |  |": the first cell's content starts after "| ".
        area.Caret.Offset = at + newline.Length + 2;
    }

    private static string EmptyTableRow(int columns) => "|" + string.Concat(Enumerable.Repeat("  |", Math.Max(1, columns)));

    /// <summary>The header decides how many columns a new row gets.</summary>
    private static int ColumnCount(TextDocument document, DocumentLine header) =>
        MarkdownSyntax.ParseLine(document, header).Cells.Count;

    /// <summary>Header line and last line of the table containing <paramref name="line"/>.</summary>
    private static (DocumentLine First, DocumentLine Last) TableBounds(MdBlock[] map, DocumentLine line)
    {
        var first = line;
        while (map[first.LineNumber - 1] != MdBlock.TableHeader && first.PreviousLine is { } previous)
            first = previous;

        var last = line;
        while (last.NextLine is { } next && map[next.LineNumber - 1] is MdBlock.TableDelimiter or MdBlock.TableRow)
            last = next;

        return (first, last);
    }

    private static (int Start, int End) SelectionOrWord(TextArea area)
    {
        var document = area.Document;

        if (!area.Selection.IsEmpty)
        {
            var segment = area.Selection.SurroundingSegment;
            var start = segment.Offset;
            var end = segment.EndOffset;

            // Double-click often selects the trailing space too – "**word **" wouldn't be bold.
            while (end > start && char.IsWhiteSpace(document.GetCharAt(end - 1)))
                end--;
            while (start < end && char.IsWhiteSpace(document.GetCharAt(start)))
                start++;

            return (start, end);
        }

        var caret = area.Caret.Offset;
        var wordStart = caret;
        var wordEnd = caret;

        while (wordStart > 0 && char.IsLetterOrDigit(document.GetCharAt(wordStart - 1)))
            wordStart--;
        while (wordEnd < document.TextLength && char.IsLetterOrDigit(document.GetCharAt(wordEnd)))
            wordEnd++;

        // A caret at the word boundary (e.g. right after typing) doesn't count as "in the word":
        // then an empty pair should be inserted to keep typing in.
        if (wordStart == caret || wordEnd == caret)
            return (caret, caret);

        return (wordStart, wordEnd);
    }

    private static void Select(TextArea area, int start, int end)
    {
        area.Selection = Selection.Create(area, start, end);
        area.Caret.Offset = end;
    }
}
