namespace QuickSnip.Core;

/// <summary>A global hotkey as Win32 RegisterHotKey understands it, plus a display string.</summary>
public readonly record struct HotkeyDescriptor(uint Modifiers, uint VirtualKey, string Display)
{
    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    public const uint ModWin = 0x0008;
    public const uint ModMask = ModAlt | ModControl | ModShift | ModWin;
    public const uint VkSnapshot = 0x2C; // PrintScreen

    public static HotkeyDescriptor Default => new(0, VkSnapshot, "PrintScreen");

    public bool IsPrintScreen => Modifiers == 0 && VirtualKey == VkSnapshot;

    public static string BuildDisplay(uint modifiers, string keyName)
    {
        var parts = new List<string>(4);
        if ((modifiers & ModControl) != 0) parts.Add("Ctrl");
        if ((modifiers & ModShift) != 0) parts.Add("Shift");
        if ((modifiers & ModAlt) != 0) parts.Add("Alt");
        if ((modifiers & ModWin) != 0) parts.Add("Win");
        parts.Add(keyName);
        return string.Join("+", parts);
    }
}
