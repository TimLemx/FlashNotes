using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text;
using Avalonia.Input;
using FlashNotes.Services.Localization;

namespace FlashNotes.Services;

[Flags]
public enum HotKeyModifiers
{
    None = 0,
    Alt = 0x0001,     // MOD_ALT
    Control = 0x0002, // MOD_CONTROL
    Shift = 0x0004,   // MOD_SHIFT
    Win = 0x0008,     // MOD_WIN
}

/// <summary>
/// A parsed hotkey such as "Ctrl+Shift+Space". The values of <see cref="HotKeyModifiers"/>
/// intentionally match the MOD_* constants of <c>RegisterHotKey</c> 1:1.
/// </summary>
public sealed class HotKeyGesture
{
    private HotKeyGesture(HotKeyModifiers modifiers, uint virtualKey, string display)
    {
        Modifiers = modifiers;
        VirtualKey = virtualKey;
        Display = display;
    }

    public HotKeyModifiers Modifiers { get; }

    public uint VirtualKey { get; }

    /// <summary>Normalized spelling for display, e.g. "Ctrl+Shift+Space".</summary>
    public string Display { get; }

    public override string ToString() => Display;

    public static bool TryParse(
        [NotNullWhen(true)] string? text,
        [NotNullWhen(true)] out HotKeyGesture? gesture,
        [NotNullWhen(false)] out string? error)
    {
        gesture = null;
        error = null;

        if (string.IsNullOrWhiteSpace(text))
        {
            error = Loc.T("HotKey.Error.None");
            return false;
        }

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var modifiers = HotKeyModifiers.None;
        string? keyName = null;

        foreach (var part in parts)
        {
            var modifier = ParseModifier(part);
            if (modifier != HotKeyModifiers.None)
            {
                modifiers |= modifier;
                continue;
            }

            if (keyName is not null)
            {
                error = Loc.T("HotKey.Error.MultipleKeys", text, keyName, part);
                return false;
            }

            keyName = part;
        }

        if (keyName is null)
        {
            error = Loc.T("HotKey.Error.OnlyModifiers", text);
            return false;
        }

        if (!VirtualKeys.TryGetValue(keyName, out var vk))
        {
            error = Loc.T("HotKey.Error.UnknownKey", keyName);
            return false;
        }

        if (modifiers == HotKeyModifiers.None)
        {
            // A global hotkey without a modifier would block the key system-wide.
            error = Loc.T("HotKey.Error.NeedsModifier", text);
            return false;
        }

        gesture = new HotKeyGesture(modifiers, vk, Format(modifiers, keyName));
        return true;
    }

    /// <summary>
    /// Translates a recorded key press into the settings.json spelling, e.g. "Ctrl+Alt+N".
    /// Deliberately validates nothing: an unsupported key or a missing modifier is caught
    /// afterwards by <see cref="TryParse"/> with the same error message a hand-edited, invalid
    /// settings.json gets.
    /// </summary>
    public static string Format(Key key, KeyModifiers modifiers)
    {
        var keyName = key switch
        {
            >= Key.A and <= Key.Z => key.ToString(),
            >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
            >= Key.NumPad0 and <= Key.NumPad9 => "Numpad" + (int)(key - Key.NumPad0),
            >= Key.F1 and <= Key.F24 => key.ToString(),
            Key.Space => "Space",
            Key.Enter => "Enter",
            Key.Tab => "Tab",
            Key.Back => "Backspace",
            Key.Insert => "Insert",
            Key.Delete => "Delete",
            Key.Home => "Home",
            Key.End => "End",
            Key.PageUp => "PageUp",
            Key.PageDown => "PageDown",
            Key.Left => "Left",
            Key.Up => "Up",
            Key.Right => "Right",
            Key.Down => "Down",
            Key.Pause => "Pause",
            Key.OemPlus => "Plus",
            Key.OemMinus => "Minus",
            Key.OemComma => "Comma",
            Key.OemPeriod => "Period",
            Key.Multiply => "Multiply",
            Key.Add => "Add",
            Key.Subtract => "Subtract",
            Key.Divide => "Divide",
            _ => key.ToString(),
        };

        var hotKeyModifiers = HotKeyModifiers.None;
        if (modifiers.HasFlag(KeyModifiers.Control)) hotKeyModifiers |= HotKeyModifiers.Control;
        if (modifiers.HasFlag(KeyModifiers.Alt)) hotKeyModifiers |= HotKeyModifiers.Alt;
        if (modifiers.HasFlag(KeyModifiers.Shift)) hotKeyModifiers |= HotKeyModifiers.Shift;
        if (modifiers.HasFlag(KeyModifiers.Meta)) hotKeyModifiers |= HotKeyModifiers.Win;

        return ModifierPrefix(hotKeyModifiers) + keyName;
    }

    private static HotKeyModifiers ParseModifier(string token) => token.ToUpperInvariant() switch
    {
        "CTRL" or "CONTROL" or "STRG" => HotKeyModifiers.Control,
        "ALT" => HotKeyModifiers.Alt,
        "SHIFT" or "UMSCHALT" => HotKeyModifiers.Shift,
        "WIN" or "WINDOWS" or "META" or "SUPER" or "CMD" => HotKeyModifiers.Win,
        _ => HotKeyModifiers.None,
    };

    private static string Format(HotKeyModifiers modifiers, string keyName)
    {
        // Take the canonical spelling of the main key from the table (case-insensitive).
        var canonical = VirtualKeys.Keys.FirstOrDefault(k => k.Equals(keyName, StringComparison.OrdinalIgnoreCase));
        return ModifierPrefix(modifiers) + (canonical ?? keyName);
    }

    /// <summary>"Ctrl+Alt+Shift+Win+" in this fixed order, only the ones set.</summary>
    private static string ModifierPrefix(HotKeyModifiers modifiers)
    {
        var sb = new StringBuilder();
        if (modifiers.HasFlag(HotKeyModifiers.Control)) sb.Append("Ctrl+");
        if (modifiers.HasFlag(HotKeyModifiers.Alt)) sb.Append("Alt+");
        if (modifiers.HasFlag(HotKeyModifiers.Shift)) sb.Append("Shift+");
        if (modifiers.HasFlag(HotKeyModifiers.Win)) sb.Append("Win+");
        return sb.ToString();
    }

    private static readonly Dictionary<string, uint> VirtualKeys = BuildKeyTable();

    private static Dictionary<string, uint> BuildKeyTable()
    {
        var map = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);

        for (var c = 'A'; c <= 'Z'; c++)
            map[c.ToString()] = c;

        for (var d = 0; d <= 9; d++)
        {
            map[d.ToString()] = (uint)(0x30 + d);
            map["D" + d] = (uint)(0x30 + d);
            map["Numpad" + d] = (uint)(0x60 + d);
        }

        for (var f = 1; f <= 24; f++)
            map["F" + f] = (uint)(0x70 + f - 1);

        map["Space"] = 0x20;
        map["Enter"] = 0x0D;
        map["Return"] = 0x0D;
        map["Tab"] = 0x09;
        map["Esc"] = 0x1B;
        map["Escape"] = 0x1B;
        map["Backspace"] = 0x08;
        map["Insert"] = 0x2D;
        map["Ins"] = 0x2D;
        map["Delete"] = 0x2E;
        map["Del"] = 0x2E;
        map["Home"] = 0x24;
        map["End"] = 0x23;
        map["PageUp"] = 0x21;
        map["PageDown"] = 0x22;
        map["Left"] = 0x25;
        map["Up"] = 0x26;
        map["Right"] = 0x27;
        map["Down"] = 0x28;
        map["Pause"] = 0x13;
        map["Plus"] = 0xBB;
        map["OemPlus"] = 0xBB;
        map["Minus"] = 0xBD;
        map["OemMinus"] = 0xBD;
        map["Comma"] = 0xBC;
        map["Period"] = 0xBE;
        map["Multiply"] = 0x6A;
        map["Add"] = 0x6B;
        map["Subtract"] = 0x6D;
        map["Divide"] = 0x6F;

        return map;
    }
}
