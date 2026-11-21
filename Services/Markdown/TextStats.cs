using System;
using System.Globalization;
using AvaloniaEdit.Document;

namespace FlashNotes.Services.Markdown;

/// <summary>Words and characters of a text range, as the status line shows them.</summary>
public readonly record struct TextCount(int Words, int Characters);

/// <summary>
/// Counts what the reader sees, not the Markdown source: <c>**bold**</c> is one word with four
/// characters, a <c>- [ ] </c> checkbox or a <c>#</c> isn't counted. The text without control
/// characters comes from <see cref="MarkdownSyntax.ToPlainText"/>; lines inside a code block are
/// counted as they are, the <c>```</c> lines and a table's <c>| --- |</c> row not at all.
/// </summary>
public static class TextStats
{
    /// <summary>Counts the range <paramref name="start"/>..<paramref name="end"/> of <paramref name="document"/>.</summary>
    public static TextCount Count(TextDocument document, int start, int end)
    {
        start = Math.Clamp(start, 0, document.TextLength);
        end = Math.Clamp(end, start, document.TextLength);

        var blockMap = MarkdownSyntax.GetBlockMap(document);
        var words = 0;
        var characters = 0;

        for (var line = document.GetLineByOffset(start); line is not null && line.Offset <= end; line = line.NextLine)
        {
            var block = blockMap[line.LineNumber - 1];
            if (block is MdBlock.Fence or MdBlock.TableDelimiter)
                continue;

            var from = Math.Max(start, line.Offset);
            var to = Math.Min(end, line.EndOffset);
            if (to <= from)
                continue;

            var text = document.GetText(from, to - from);
            var visible = block switch
            {
                MdBlock.Code => text,

                // The pipes are drawn as grid lines, not as characters.
                MdBlock.TableHeader or MdBlock.TableRow => MarkdownSyntax.ToPlainText(text.Replace('|', ' ')),
                _ => MarkdownSyntax.ToPlainText(text),
            };

            words += CountWords(visible);
            characters += new StringInfo(visible).LengthInTextElements;
        }

        return new TextCount(words, characters);
    }

    /// <summary>
    /// A word is a run without whitespace that contains at least one letter or digit – "don't"
    /// and "E-Mail" are one word, a lone "–" or "→" is none.
    /// </summary>
    public static int CountWords(string text)
    {
        var words = 0;
        var inWord = false;
        var hasLetter = false;

        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c))
            {
                if (inWord && hasLetter)
                    words++;

                inWord = hasLetter = false;
                continue;
            }

            inWord = true;
            hasLetter |= char.IsLetterOrDigit(c);
        }

        return inWord && hasLetter ? words + 1 : words;
    }
}
