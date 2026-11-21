using System;
using System.Collections.Generic;
using System.Linq;
using FlashNotes.Services.Localization;
using FlashNotes.Services.Markdown;

namespace FlashNotes.Views;

/// <summary>One row of the Markdown overview.</summary>
public sealed record HelpEntry(string Syntax, string Description, string Shortcut = "");

/// <summary>Markdown overview as an overlay ("?" in the top right).</summary>
public partial class HelpPanel : OverlayPanel
{
    public HelpPanel()
    {
        InitializeComponent();

        EntriesList.ItemsSource = BuildEntries();
        Loc.Instance.LanguageChanged += () => EntriesList.ItemsSource = BuildEntries();
    }

    /// <summary>The rows in the active language – including the color names written by the editor.</summary>
    private static IReadOnlyList<HelpEntry> BuildEntries()
    {
        var rightClick = Loc.T("Help.RightClick");
        var otherColors = string.Join(", ",
            Enum.GetValues<MdColor>().Where(c => c != MdColor.Yellow).Select(MarkdownSyntax.ColorName));

        return new HelpEntry[]
        {
            new("# Text", Loc.T("Help.Heading"), "Ctrl+1 / 2 / 3"),
            new("**Text**", Loc.T("Help.Bold"), "Ctrl+B"),
            new("*Text*", Loc.T("Help.Italic"), "Ctrl+I"),
            new("~~Text~~", Loc.T("Help.Strike"), "Ctrl+Shift+S"),
            new("==Text==", Loc.T("Help.Highlight"), rightClick),
            new(MarkdownSyntax.HighlightOpen(MdColor.Red) + "Text==", Loc.T("Help.HighlightColor", otherColors), rightClick),
            new("`Text`", Loc.T("Help.Code"), "Ctrl+E"),
            new("[Text](url)", Loc.T("Help.Link"), "Ctrl+K"),
            new("- [ ] Text", Loc.T("Help.Task"), "Ctrl+Enter"),
            new("- Text", Loc.T("Help.Bullet")),
            new("1. Text", Loc.T("Help.Numbered")),
            new("> Text", Loc.T("Help.Quote")),
            new("```", Loc.T("Help.CodeBlock")),
            new("---", Loc.T("Help.Rule")),
            new("| a | b |", Loc.T("Help.Table"), "Tab"),
        };
    }
}
