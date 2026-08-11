using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace QuickSnip.Core;

public class AppSettings
{
    public uint HotkeyModifiers { get; set; } = 0;
    public uint HotkeyVirtualKey { get; set; } = HotkeyDescriptor.VkSnapshot;
    public string HotkeyDisplay { get; set; } = "PrintScreen";

    /// <summary>Empty string means the default: Pictures\QuickSnip.</summary>
    public string SaveFolder { get; set; } = "";

    public bool LaunchAtStartup { get; set; }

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
