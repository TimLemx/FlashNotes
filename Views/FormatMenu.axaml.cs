using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using AvaloniaEdit;
using AvaloniaEdit.Editing;
using FlashNotes.Services.Localization;
using FlashNotes.Services.Markdown;

namespace FlashNotes.Views;

/// <summary>
/// The editor's right-click menu: format buttons (bold, italic, …), highlighter colors and the
/// usual clipboard commands. Like the <see cref="SlashMenu"/>, a custom popup instead of a
/// ContextMenu – this keeps focus in the editor (the selection stays visible) and the look
/// matches the rest of the app. Already active formats are highlighted; clicking one
/// removes it again. Layout in FormatMenu.axaml, behavior and per-open state here.
/// </summary>
public partial class FormatMenu : Popup
{
    private readonly (Border Button, MdStyle Style)[] formatButtons;
    private readonly (Border Swatch, MdColor Color)[] swatches;

    public FormatMenu()
    {
        InitializeComponent();

        formatButtons =
        [
            (BoldButton, MdStyle.Bold),
            (ItalicButton, MdStyle.Italic),
            (StrikeButton, MdStyle.Strike),
            (CodeButton, MdStyle.Code),
            (LinkButton, MdStyle.Link),
        ];
        OnClick(BoldButton, e => MarkdownCommands.ToggleWrap(e.TextArea, "**"));
        OnClick(ItalicButton, e => MarkdownCommands.ToggleWrap(e.TextArea, "*"));
        OnClick(StrikeButton, e => MarkdownCommands.ToggleWrap(e.TextArea, "~~"));
        OnClick(CodeButton, e => MarkdownCommands.ToggleWrap(e.TextArea, "`"));
        OnClick(LinkButton, e => MarkdownCommands.InsertLink(e.TextArea));

        swatches = Enum.GetValues<MdColor>().Select(CreateSwatch).ToArray();
        SwatchPanel.Children.InsertRange(0, swatches.Select(s => s.Swatch));
        OnClick(ClearSwatch, e => MarkdownCommands.SetHighlight(e.TextArea, null));

        OnClick(CutRow, e => e.Cut());
        OnClick(CopyRow, e => e.Copy());
        OnClick(PasteRow, e => e.Paste());
        OnClick(SelectAllRow, e => e.SelectAll());
    }

    /// <summary>The editor the menu acts on.</summary>
    public required TextEditor Editor { get; init; }

    private TextArea Area => Editor.TextArea;

    /// <summary>Opens the menu at <paramref name="anchor"/> (coordinates of the placement target).</summary>
    public void Show(Rect anchor)
    {
        UpdateState();
        PlacementRect = anchor;
        IsOpen = true;
    }

    /// <summary>Marks active formats and the current highlight, disables what doesn't apply.</summary>
    private void UpdateState()
    {
        var (active, highlight) = MarkdownCommands.StylesAt(Area);
        var hasSelection = !Area.Selection.IsEmpty;

        foreach (var (button, style) in formatButtons)
            button.Classes.Set("active", active.HasFlag(style));

        foreach (var (swatch, color) in swatches)
            swatch.Classes.Set("selected", highlight == color);

        ClearSwatch.Classes.Set("disabled", highlight is null);
        CutRow.Classes.Set("disabled", !hasSelection);
        CopyRow.Classes.Set("disabled", !hasSelection);
    }

    /// <summary>A color field: brush from the active design, tooltip in the active language.</summary>
    private (Border Swatch, MdColor Color) CreateSwatch(MdColor color)
    {
        var swatch = new Border { Classes = { "colorSwatch" } };
        swatch.Bind(Border.BackgroundProperty, swatch.GetResourceObservable(MarkdownTheme.HighlightKey(color)));
        swatch.Bind(ToolTip.TipProperty, Loc.Instance.Observe("Color." + color));
        OnClick(swatch, e => MarkdownCommands.SetHighlight(e.TextArea, color));
        return (swatch, color);
    }

    /// <summary>
    /// Run, close the menu, return focus to the editor – like the slash menu, via PointerPressed
    /// (a Button would take focus and only fire on release). Items marked "disabled" ignore clicks.
    /// </summary>
    private void OnClick(Control control, Action<TextEditor> action)
    {
        control.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(control).Properties.IsLeftButtonPressed)
                return;

            e.Handled = true;
            if (control.Classes.Contains("disabled"))
                return;

            Close();
            action(Editor);
            Area.Caret.BringCaretToView();
            Area.Focus();
        };
    }
}
