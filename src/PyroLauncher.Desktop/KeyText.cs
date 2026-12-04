using Avalonia.Input;

namespace PyroLauncher.Desktop;

/// <summary>Turns a key press into the gesture text that PyroLauncher.UI.Keybinds stores.</summary>
public static class KeyText
{
    /// <summary>Null while only modifier keys are down.</summary>
    public static string? From(KeyEventArgs e)
    {
        var key = KeyName(e.Key);
        if (key == null) return null;
        var parts = new List<string>(5);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) parts.Add("Ctrl");
        if (e.KeyModifiers.HasFlag(KeyModifiers.Alt)) parts.Add("Alt");
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) parts.Add("Shift");
        if (e.KeyModifiers.HasFlag(KeyModifiers.Meta)) parts.Add("Meta");
        parts.Add(key);
        return string.Join('+', parts);
    }

    /// <summary>Several Key names share a value (Return and Enter, Next and PageDown, Oem1 and OemSemicolon...),
    /// so those get one fixed name.</summary>
    private static string? KeyName(Key key) => key switch
    {
        Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt
            or Key.LWin or Key.RWin or Key.CapsLock or Key.NumLock or Key.Scroll or Key.ImeProcessed or Key.DeadCharProcessed => null,
        Key.Enter => "Enter",
        Key.PageUp => "PageUp",
        Key.PageDown => "PageDown",
        Key.PrintScreen => "PrintScreen",
        Key.OemSemicolon => "OemSemicolon",
        Key.OemQuestion => "OemQuestion",
        Key.OemTilde => "OemTilde",
        Key.OemOpenBrackets => "OemOpenBrackets",
        Key.OemPipe => "OemPipe",
        Key.OemCloseBrackets => "OemCloseBrackets",
        Key.OemQuotes => "OemQuotes",
        Key.OemBackslash => "OemBackslash",
        _ => key.ToString(),
    };
}
