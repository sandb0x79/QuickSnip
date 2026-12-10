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
        get
        {
            // A hand-edited file must not bypass the settings UI's rule: only PrintScreen,
            // Pause and F13 to F24 may go modifier-free, or the key is swallowed in every app.
            uint mods = HotkeyModifiers & HotkeyDescriptor.ModMask;
            bool standalone = HotkeyVirtualKey is HotkeyDescriptor.VkSnapshot or 0x13 or (>= 0x7C and <= 0x87);
            return mods == 0 && !standalone
                ? HotkeyDescriptor.Default
                : new(mods, HotkeyVirtualKey, HotkeyDisplay);
        }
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
            uint mods = MouseModifiers & HotkeyDescriptor.ModMask;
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
        string configured = SaveFolder.Trim();
        // Rooted is not enough: "\Shots" and "C:Shots" depend on the current drive or folder.
        if (Path.IsPathFullyQualified(configured))
            return configured;
        if (configured.Length > 0)
            Logger.Log($"Ignoring non-absolute SaveFolder '{configured}'; using the default folder.");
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
        AppSettings? settings = null;
        try
        {
            if (File.Exists(path))
                settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options);
        }
        catch (Exception ex)
        {
            Logger.Log($"Settings load failed, using defaults: {ex.Message}");
        }
        settings ??= new AppSettings();
        // A hand-edited null must not reach callers that read .Length or .Trim().
        settings.SaveFolder ??= "";
        settings.HotkeyDisplay ??= "";
        settings.MouseDisplay ??= "";
        settings.LastNotifiedUpdate ??= "";
        return settings;
    }

    /// <summary>Writes a temp file and swaps it in, so a failed write never truncates the settings.
    /// Never throws: returns false and logs, and the caller shows the warning.</summary>
    public static bool Save(AppSettings settings, string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Options));
            File.Move(tmp, path, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            Logger.Log("Settings save failed", ex);
            return false;
        }
    }
}
