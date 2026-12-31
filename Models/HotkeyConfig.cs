using System.Text.Json.Serialization;
using System.Windows.Input;

namespace DisplayFlow.Models;

public class HotkeyConfig
{
    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_WIN = 0x0008;

    public uint Modifiers { get; set; }
    public uint VirtualKey { get; set; }

    [JsonIgnore]
    public bool IsEmpty => VirtualKey == 0;

    public void Clear()
    {
        Modifiers = 0;
        VirtualKey = 0;
    }

    public HotkeyConfig Clone() => new()
    {
        Modifiers = Modifiers,
        VirtualKey = VirtualKey
    };

    public string ToDisplayString()
    {
        if (IsEmpty)
            return "Keine";

        var parts = new List<string>();
        if ((Modifiers & MOD_CONTROL) != 0) parts.Add("Strg");
        if ((Modifiers & MOD_ALT) != 0) parts.Add("Alt");
        if ((Modifiers & MOD_SHIFT) != 0) parts.Add("Umschalt");
        if ((Modifiers & MOD_WIN) != 0) parts.Add("Win");

        var key = KeyInterop.KeyFromVirtualKey((int)VirtualKey);
        parts.Add(FormatKeyName(key));
        return string.Join(" + ", parts);
    }

    private static string FormatKeyName(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => $"Num {(int)(key - Key.NumPad0)}",
        Key.Return => "Eingabe",
        Key.Escape => "Esc",
        Key.Back => "Rücktaste",
        Key.Space => "Leertaste",
        Key.Prior => "Bild↑",
        Key.Next => "Bild↓",
        Key.Left => "←",
        Key.Right => "→",
        Key.Up => "↑",
        Key.Down => "↓",
        Key.OemPlus => "+",
        Key.OemMinus => "-",
        Key.OemComma => ",",
        Key.OemPeriod => ".",
        _ => key.ToString()
    };
}
