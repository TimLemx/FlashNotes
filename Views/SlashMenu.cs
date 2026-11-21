using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using FlashNotes.Services.Localization;
using FlashNotes.Services.Markdown;

namespace FlashNotes.Views;

/// <summary>
/// The block menu like in Notion: a filtered list below the caret, arrow keys select,
/// Enter/Tab/click applies. Deliberately a custom popup instead of AvaloniaEdit's CompletionWindow:
/// this keeps focus in the editor and the look matches the rest of the app.
/// What happens on apply is decided by the caller via <see cref="Chosen"/>.
/// </summary>
public sealed class SlashMenu
{
    /// <summary>
    /// One entry. Label ("Slash.&lt;Command&gt;") and extra search words
    /// ("Slash.&lt;Command&gt;.Keywords") come from the language files; typing filters by both.
    /// </summary>
    private sealed record Item(MdBlockCommand Command, string Icon, string Hint)
    {
        public string Label => Loc.T("Slash." + Command);

        /// <summary>
        /// Search words of every language – "/todo" or "/aufgabe" should find the checklist
        /// whatever language the UI is in. The language files don't change at runtime.
        /// </summary>
        public string[] Keywords { get; } = Loc.Instance.InAllLanguages("Slash." + Command + ".Keywords")
            .SelectMany(list => list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>Order = order in the menu.</summary>
    private static readonly Item[] Items =
    {
        new(MdBlockCommand.Heading1, "H1", "#"),
        new(MdBlockCommand.Heading2, "H2", "##"),
        new(MdBlockCommand.Heading3, "H3", "###"),
        new(MdBlockCommand.Task, "☐", "- [ ]"),
        new(MdBlockCommand.Bullet, "•", "-"),
        new(MdBlockCommand.Numbered, "1.", "1."),
        new(MdBlockCommand.Quote, "❝", ">"),
        new(MdBlockCommand.CodeBlock, "{ }", "```"),
        new(MdBlockCommand.Rule, "—", "---"),
        new(MdBlockCommand.Table, "▦", "| |"),
    };

    private readonly Popup popup;
    private readonly StackPanel list = new() { Spacing = 1 };
    private List<Item> matches = new();
    private int selected;

    public SlashMenu(Control placementTarget, Panel host)
    {
        popup = new Popup
        {
            PlacementTarget = placementTarget,
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            IsLightDismissEnabled = false,
            Child = new Border { Classes = { "slashMenu" }, Child = list },
        };
        host.Children.Add(popup);
    }

    /// <summary>An entry was chosen via keyboard or click.</summary>
    public event Action<MdBlockCommand>? Chosen;

    public bool IsOpen => popup.IsOpen;

    /// <summary>
    /// Shows all entries matching <paramref name="filter"/> below <paramref name="anchor"/>
    /// (coordinates of the placement target). If nothing matches, the menu stays closed and
    /// <c>false</c> is returned.
    /// </summary>
    public bool Show(string filter, Rect anchor)
    {
        matches = Items.Where(i => Matches(i, filter)).ToList();
        if (matches.Count == 0)
        {
            Close();
            return false;
        }

        if (!popup.IsOpen)
            selected = 0;

        selected = Math.Clamp(selected, 0, matches.Count - 1);
        Render();

        popup.PlacementRect = anchor;
        popup.IsOpen = true;
        return true;
    }

    public void Close() => popup.IsOpen = false;

    /// <summary>Key press while the menu is open. <c>true</c> = consumed by the menu.</summary>
    public bool HandleKey(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down:
                selected = (selected + 1) % matches.Count;
                Render();
                return true;

            case Key.Up:
                selected = (selected - 1 + matches.Count) % matches.Count;
                Render();
                return true;

            case Key.Enter:
            case Key.Tab:
                Choose(selected);
                return true;

            case Key.Escape:
                Close();
                return true;

            default:
                return false;
        }
    }

    private static bool Matches(Item item, string filter) =>
        filter.Length == 0
        || item.Label.Contains(filter, StringComparison.OrdinalIgnoreCase)
        || item.Keywords.Any(k => k.StartsWith(filter, StringComparison.OrdinalIgnoreCase));

    private void Choose(int index)
    {
        if (index < 0 || index >= matches.Count)
            return;

        var command = matches[index].Command;
        Close();
        Chosen?.Invoke(command);
    }

    private void Render()
    {
        list.Children.Clear();

        for (var i = 0; i < matches.Count; i++)
        {
            var item = matches[i];
            var index = i;

            var row = new Border
            {
                Classes = { "slashItem" },
                Child = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("30,*,Auto"),
                    Children =
                    {
                        new Border { Classes = { "slashIcon" }, Child = new TextBlock { Text = item.Icon } },
                        new TextBlock { Text = item.Label, Classes = { "slashLabel" }, [Grid.ColumnProperty] = 1 },
                        new TextBlock { Text = item.Hint, Classes = { "slashHint" }, [Grid.ColumnProperty] = 2 },
                    },
                },
            };
            row.Classes.Set("selected", i == selected);
            row.PointerPressed += (_, e) =>
            {
                e.Handled = true;
                Choose(index);
            };

            list.Children.Add(row);
        }
    }
}
