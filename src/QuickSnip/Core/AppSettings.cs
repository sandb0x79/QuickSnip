using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace QuickSnip.Core;

public class AppSettings
{
    public uint HotkeyModifiers { get; set; } = 0;
    public uint HotkeyVirtualKey { get; set; } = HotkeyDescriptor.VkSnapshot;
    public string HotkeyDisplay { get; set; } = "PrintScreen";

    /// <summary>MouseTriggerButton as an int; 0 (None) means no mouse trigger.</summary>
    public int MouseButton { get; set; }
    public uint MouseModifiers { get; set; }
    public string MouseDisplay { get; set; } = "";

    /// <summary>Empty string means the default: Pictures\QuickSnip.</summary>
    public string SaveFolder { get; set; } = "";

    public bool LaunchAtStartup { get; set; }

    /// <summary>PathStyle as an int; anything unknown reads as Windows.</summary>
    public int ClipboardPathStyle { get; set; }

    /// <summary>Longest-side cap in pixels for saved and copied captures; 0 means off.</summary>
    public int MaxLongEdgePx { get; set; }

    public bool AutoRedactSecrets { get; set; } = true;

    /// <summary>Daily check of GitHub for a newer release; the app's only network use.</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>The last release ("v2.1.0") an automatic check announced, so it balloons once.</summary>
    public string LastNotifiedUpdate { get; set; } = "";

    public const int MinLongEdgeCap = 256;
    public const int SuggestedLongEdgeCap = 1568;

    [JsonIgnore]
    public PathStyle PathStyle
    {
        get => ClipboardPathStyle == (int)PathStyle.Wsl ? PathStyle.Wsl : PathStyle.Windows;
        set => ClipboardPathStyle = (int)value;
    }

    /// <summary>The cap actually applied: hand-edited negative or tiny values read as off or the minimum.</summary>
    [JsonIgnore]
    public int EffectiveLongEdgeCap => MaxLongEdgePx <= 0 ? 0 : Math.Max(MaxLongEdgePx, MinLongEdgeCap);

    [JsonIgnore]
    public HotkeyDescriptor Hotkey
    {
        get => new(HotkeyModifiers, HotkeyVirtualKey, HotkeyDisplay);
        set
        {
            HotkeyModifiers = value.Modifiers;
            HotkeyVirtualKey = value.VirtualKey;
            HotkeyDisplay = value.Display;
        }
    }

    [JsonIgnore]
    public MouseTriggerDescriptor MouseTrigger
    {
        get
        {
            // An out-of-range stored value (hand-edited json) degrades to disabled, not to a
            // trigger that can never fire.
            var button = Enum.IsDefined(typeof(MouseTriggerButton), MouseButton)
                ? (MouseTriggerButton)MouseButton
                : MouseTriggerButton.None;
            uint mods = MouseModifiers & (HotkeyDescriptor.ModAlt | HotkeyDescriptor.ModControl
                | HotkeyDescriptor.ModShift | HotkeyDescriptor.ModWin);
            // The settings UI refuses a bare middle trigger (it would eat middle-click
            // system-wide); a hand-edited file must not bypass that rule.
            if (button == MouseTriggerButton.Middle && mods == 0)
                button = MouseTriggerButton.None;
            return new MouseTriggerDescriptor(button, mods, MouseDisplay);
        }
        set
        {
            MouseButton = (int)value.Button;
            MouseModifiers = value.Modifiers;
            MouseDisplay = value.Display;
        }
    }

    public string ResolveSaveFolder()
    {
        string configured = SaveFolder?.Trim() ?? "";
        if (configured.Length > 0 && Path.IsPathRooted(configured))
            return configured;
        if (configured.Length > 0)
            Logger.Log($"Ignoring non-rooted SaveFolder '{configured}'; using the default folder.");
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "QuickSnip");
    }
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                     "QuickSnip", "settings.json");

    public static AppSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options) ?? new AppSettings();
        }
        catch (Exception ex)
        {
            Logger.Log($"Settings load failed, using defaults: {ex.Message}");
        }
        return new AppSettings();
    }

    public static void Save(AppSettings settings, string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(settings, Options));
    }
}
