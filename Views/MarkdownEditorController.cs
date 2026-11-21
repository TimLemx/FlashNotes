using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Search;
using FlashNotes.Services;
using FlashNotes.Services.Localization;
using FlashNotes.Services.Markdown;

namespace FlashNotes.Views;

/// <summary>
/// Turns the bare <see cref="TextEditor"/> into the Markdown editor: live rendering, keyboard
/// shortcuts, Enter/Tab in lists, Ctrl+click on links, the <see cref="SlashMenu"/>
/// ("/" at the start of a line) and the <see cref="FormatMenu"/> (right-click). Keeps
/// <see cref="MainWindow"/> free of editor details.
/// </summary>
public sealed class MarkdownEditorController
{
    private readonly TextEditor editor;
    private readonly MarkdownElementGenerator generator = new();
    private readonly MarkdownBlockBackground background = new();
    private readonly SlashMenu slashMenu;
    private readonly FormatMenu formatMenu;

    private int caretLine = -1;

    /// <summary>
    /// <c>true</c>: the markers of the caret line are shown (typing – you need to see whether
    /// you're "inside" a format). <c>false</c> after a mouse press: a mouse action never changes
    /// how the line under the mouse looks, otherwise the text would shift between the two clicks
    /// of a double-click or while dragging a selection. The next key press switches back.
    /// </summary>
    private bool revealFollowsCaret = true;

    private MdBlock[] lastBlockMap = Array.Empty<MdBlock>();

    /// <summary>Offset of the "/" that opened the menu; -1 = menu closed.</summary>
    private int slashOffset = -1;

    /// <summary>
    /// Counting walks the whole note – not on every key press, but once typing (or dragging a
    /// selection) pauses briefly.
    /// </summary>
    private readonly DispatcherTimer countTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };

    public MarkdownEditorController(TextEditor editor, Panel popupHost)
    {
        this.editor = editor;

        // The built-in hyperlinks would clash with our own link rendering.
        editor.Options.EnableHyperlinks = false;
        editor.Options.EnableEmailHyperlinks = false;
        editor.Options.InheritWordWrapIndentation = true;

        var textView = editor.TextArea.TextView;
        textView.ElementGenerators.Add(generator);
        textView.LineTransformers.Add(new MarkdownColorizer());
        textView.BackgroundRenderers.Add(background);

        slashMenu = new SlashMenu(textView, popupHost);
        slashMenu.Chosen += ApplySlashCommand;
        formatMenu = new FormatMenu { Editor = editor, PlacementTarget = textView };
        popupHost.Children.Add(formatMenu);

        // Matches of Ctrl+F / Ctrl+H in the palette's colors instead of AvaloniaEdit's blue-grey.
        editor.SearchResultsBrush = MarkdownTheme.SearchResult;

        // The rendering reads its colors from the active design while drawing (MarkdownTheme) –
        // after switching light/dark everything only has to be drawn again.
        if (Application.Current is { } app)
        {
            app.ActualThemeVariantChanged += (_, _) =>
            {
                editor.SearchResultsBrush = MarkdownTheme.SearchResult;
                textView.Redraw();
            };
        }

        countTimer.Tick += (_, _) => PublishCount();
        editor.TextArea.SelectionChanged += (_, _) => ScheduleCount();

        editor.TextArea.Caret.PositionChanged += (_, _) => OnCaretMoved();
        editor.TextChanged += (_, _) => OnTextChanged();
        editor.TextArea.TextEntered += OnTextEntered;
        editor.TextArea.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        editor.TextArea.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
    }

    public bool IsSlashMenuOpen => slashOffset >= 0;

    /// <summary>
    /// Words/characters of the note – or of the selection (<c>true</c>) while there is one.
    /// Raised shortly after the text or the selection changed.
    /// </summary>
    public event Action<TextCount, bool>? CountChanged;

    private void ScheduleCount()
    {
        countTimer.Stop();
        countTimer.Start();
    }

    private void PublishCount()
    {
        countTimer.Stop();
        if (editor.Document is not { } document)
        {
            CountChanged?.Invoke(default, false);
            return;
        }

        var selection = editor.TextArea.Selection;
        if (selection.IsEmpty)
        {
            CountChanged?.Invoke(TextStats.Count(document, 0, document.TextLength), false);
            return;
        }

        var segment = selection.SurroundingSegment;
        CountChanged?.Invoke(TextStats.Count(document, segment.Offset, segment.EndOffset), true);
    }

    /// <summary>
    /// Esc: closes the topmost open element on the editor (menu or search bar).
    /// <c>false</c> = nothing open, Esc may hide the window.
    /// </summary>
    public bool CloseTopPopup()
    {
        if (IsSlashMenuOpen)
            CloseSlashMenu();
        else if (formatMenu.IsOpen)
            formatMenu.Close();
        else if (editor.SearchPanel is { IsOpened: true } search)
            search.Close();
        else
            return false;

        return true;
    }

    /// <summary>On hide: close everything that sits on top of the text.</summary>
    public void CloseAllPopups()
    {
        CloseSlashMenu();
        formatMenu.Close();
        if (editor.SearchPanel is { IsOpened: true } search)
            search.Close();
    }

    /// <summary>After <see cref="TextEditor.Document"/> was swapped (tab switch).</summary>
    public void OnDocumentSwapped()
    {
        CloseSlashMenu();
        formatMenu.Close();
        caretLine = -1;
        revealFollowsCaret = true;
        lastBlockMap = editor.Document is { } doc ? MarkdownSyntax.GetBlockMap(doc) : Array.Empty<MdBlock>();
        OnCaretMoved();

        // A different note: show its numbers right away instead of the old ones for a moment.
        PublishCount();
    }

    public void CloseSlashMenu()
    {
        slashOffset = -1;
        slashMenu.Close();
    }

    private void OnCaretMoved()
    {
        var document = editor.Document;
        var line = document is null ? -1 : document.GetLineByOffset(editor.CaretOffset).LineNumber;

        if (IsSlashMenuOpen)
            UpdateSlashMenu();

        caretLine = line;
        if (revealFollowsCaret)
            SetRevealedLine(line);
    }

    /// <summary>
    /// Shows the markers of <paramref name="line"/> (-1 = of no line). Only redraws when the
    /// revealed line actually changes, not on every key press.
    /// </summary>
    private void SetRevealedLine(int line)
    {
        if (line == generator.CaretLine)
            return;

        generator.CaretLine = line;
        background.CaretLine = line;
        editor.TextArea.TextView.Redraw();
    }

    private void OnTextChanged()
    {
        if (editor.Document is not { } document)
            return;

        ScheduleCount();

        // A new or deleted ``` (or a table that starts or ends) changes the rendering of every
        // line below it, but AvaloniaEdit on its own only redraws the edited line.
        var blockMap = MarkdownSyntax.GetBlockMap(document);
        var blocksChanged = !blockMap.AsSpan().SequenceEqual(lastBlockMap);
        lastBlockMap = blockMap;

        // Same for lists: nested items display their parent's number ("1.2."), so a change on
        // one list line (renumbering, indenting) can change how the lines below it look. And in
        // a table a wider cell widens its column in every row.
        var caretLine = document.GetLineByOffset(editor.CaretOffset);
        if (blocksChanged || MarkdownSyntax.ParseLine(document, caretLine) is { IsList: true } or { IsTable: true })
            editor.TextArea.TextView.Redraw();

        if (IsSlashMenuOpen)
            UpdateSlashMenu();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        var area = editor.TextArea;
        if (area.Document is null)
            return;

        // Keyboard again: reveal the caret line's markers before the key is processed.
        if (!revealFollowsCaret && !IsModifierKey(e.Key))
        {
            revealFollowsCaret = true;
            SetRevealedLine(caretLine);
        }

        if (IsSlashMenuOpen && slashMenu.HandleKey(e))
        {
            if (!slashMenu.IsOpen)
                slashOffset = -1;

            e.Handled = true;
            return;
        }

        // The right-click menu is mouse-only – anyone who keeps typing doesn't want it anymore.
        formatMenu.Close();

        const KeyModifiers ctrl = KeyModifiers.Control;
        const KeyModifiers ctrlShift = KeyModifiers.Control | KeyModifiers.Shift;

        e.Handled = (e.Key, e.KeyModifiers) switch
        {
            (Key.Enter, KeyModifiers.None) => MarkdownCommands.TableEnter(area) || MarkdownCommands.ContinueBlock(area),
            (Key.Enter, ctrl) => Run(() => MarkdownCommands.ToggleTask(area)),
            (Key.Back, KeyModifiers.None) => MarkdownCommands.TableBackspace(area),
            (Key.Delete, KeyModifiers.None) => MarkdownCommands.TableDelete(area),
            (Key.Tab, KeyModifiers.None) => MarkdownCommands.TableTab(area, backwards: false) || MarkdownCommands.Indent(area, outdent: false),
            (Key.Tab, KeyModifiers.Shift) => MarkdownCommands.TableTab(area, backwards: true) || MarkdownCommands.Indent(area, outdent: true),
            (Key.B, ctrl) => Run(() => MarkdownCommands.ToggleWrap(area, "**")),
            (Key.I, ctrl) => Run(() => MarkdownCommands.ToggleWrap(area, "*")),
            (Key.E, ctrl) => Run(() => MarkdownCommands.ToggleWrap(area, "`")),
            (Key.S, ctrlShift) => Run(() => MarkdownCommands.ToggleWrap(area, "~~")),
            (Key.K, ctrl) => Run(() => MarkdownCommands.InsertLink(area)),
            (Key.D1 or Key.NumPad1, ctrl) => Run(() => MarkdownCommands.ToggleHeading(area, 1)),
            (Key.D2 or Key.NumPad2, ctrl) => Run(() => MarkdownCommands.ToggleHeading(area, 2)),
            (Key.D3 or Key.NumPad3, ctrl) => Run(() => MarkdownCommands.ToggleHeading(area, 3)),
            (Key.D0 or Key.NumPad0, ctrl) => Run(() => MarkdownCommands.SetBlock(area, MdBlockCommand.Paragraph)),
            _ => false,
        };

        if (e.Handled)
            area.Caret.BringCaretToView();
    }

    private static bool Run(Action action)
    {
        action();
        return true;
    }

    /// <summary>Pressing Ctrl/Shift/Alt alone (e.g. on the way to Ctrl+click) isn't typing.</summary>
    private static bool IsModifierKey(Key key) => key is Key.LeftCtrl or Key.RightCtrl
        or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin;

    /// <summary>
    /// Right-click opens the <see cref="FormatMenu"/>; Ctrl+click on a link opens it in the
    /// browser (a normal click only places the caret).
    /// </summary>
    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // The search bar (Ctrl+F) lives inside the TextArea – clicks on it belong to it.
        if (editor.Document is not { } document || (e.Source as Visual)?.FindAncestorOfType<SearchPanel>(includeSelf: true) is not null)
            return;

        // The line under the mouse keeps its current look (see revealFollowsCaret). Only a
        // revealed line elsewhere goes back to rendered – after this click was processed, so the
        // TextArea resolves the click against the layout the user actually saw.
        revealFollowsCaret = false;
        var textView = editor.TextArea.TextView;
        var clickedLine = textView.GetVisualLineFromVisualTop(e.GetPosition(textView).Y + textView.ScrollOffset.Y)
            ?.FirstDocumentLine.LineNumber ?? -1;

        if (generator.CaretLine != -1 && clickedLine != generator.CaretLine)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!revealFollowsCaret)
                    SetRevealedLine(-1);
            });
        }

        var point = e.GetCurrentPoint(editor.TextArea.TextView);
        if (point.Properties.IsRightButtonPressed)
        {
            e.Handled = true;
            OpenFormatMenu(point.Position);
            return;
        }

        formatMenu.Close();

        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control))
            return;

        var position = editor.GetPositionFromPoint(e.GetPosition(editor));
        if (position is null)
            return;

        var line = document.GetLineByNumber(position.Value.Line);
        var md = MarkdownSyntax.ParseLine(document, line);
        var url = MarkdownSyntax.FindUrlAt(md, position.Value.Column - 1);

        if (url is not null && ShellLauncher.TryOpenUrl(url))
            e.Handled = true;
    }

    /// <summary>
    /// A right-click inside the selection keeps it (formatting then applies to it); outside of it,
    /// like in Word, it moves the caret there and the menu acts on the word underneath.
    /// </summary>
    private void OpenFormatMenu(Point pointInTextView)
    {
        var area = editor.TextArea;
        var textView = area.TextView;

        CloseSlashMenu();

        var position = textView.GetPosition(pointInTextView + textView.ScrollOffset);
        if (position is { } pos)
        {
            var offset = area.Document.GetOffset(pos.Location);
            var segment = area.Selection.SurroundingSegment;
            var inSelection = !area.Selection.IsEmpty && offset >= segment.Offset && offset <= segment.EndOffset;

            if (!inSelection)
            {
                area.ClearSelection();
                area.Caret.Position = pos;
            }
        }

        area.Focus();
        formatMenu.Show(new Rect(pointInTextView.X, pointInTextView.Y, 1, 1));
    }

    // ----- Slash menu: trigger, filter, apply ------------------------------------------------

    private void OnTextEntered(object? sender, TextInputEventArgs e)
    {
        if (e.Text != "/" || editor.Document is not { } document)
            return;

        var slash = editor.CaretOffset - 1;
        var line = document.GetLineByOffset(slash);
        var before = document.GetText(line.Offset, slash - line.Offset);

        if (before.Trim().Length != 0 || MarkdownSyntax.GetBlockMap(document)[line.LineNumber - 1] != MdBlock.Paragraph)
            return;

        slashOffset = slash;
        UpdateSlashMenu();
    }

    /// <summary>Filters by the text between "/" and the caret; closes as soon as the "/" is gone or the caret leaves the line.</summary>
    private void UpdateSlashMenu()
    {
        var document = editor.Document;
        var caret = editor.CaretOffset;

        if (document is null || slashOffset >= document.TextLength || document.GetCharAt(slashOffset) != '/'
            || caret <= slashOffset || document.GetLineByOffset(caret).Offset != document.GetLineByOffset(slashOffset).Offset)
        {
            CloseSlashMenu();
            return;
        }

        var filter = document.GetText(slashOffset + 1, caret - slashOffset - 1);
        var caretRect = editor.TextArea.Caret.CalculateCaretRectangle();
        var scroll = editor.TextArea.TextView.ScrollOffset;
        var anchor = new Rect(caretRect.X - scroll.X, caretRect.Y - scroll.Y, 1, caretRect.Height + 4);

        if (filter.Contains(' ') || filter.Length > 24 || !slashMenu.Show(filter, anchor))
            CloseSlashMenu();
    }

    private void ApplySlashCommand(MdBlockCommand command)
    {
        if (slashOffset < 0)
            return;

        var from = slashOffset;
        var length = editor.CaretOffset - from;
        slashOffset = -1;

        // The column titles are text in the note – written in the active language, like the
        // color names of highlights.
        if (command == MdBlockCommand.Table)
            MarkdownCommands.InsertTable(editor.TextArea, [Loc.T("Slash.Table.Column", 1), Loc.T("Slash.Table.Column", 2)], from, length);
        else
            MarkdownCommands.SetBlock(editor.TextArea, command, from, length);

        editor.TextArea.Caret.BringCaretToView();
        editor.TextArea.Focus();
    }
}
