using System.Text.Json;

namespace QuickSnip.Core;

/// <summary>
/// Pure logic for the update check: where to look, how to read GitHub's answer, and whether
/// a release is newer than this build. The network call lives in Interop/UpdateClient.
/// </summary>
public static class UpdateCheck
{
    public static readonly Uri LatestReleaseApi =
        new("https://api.github.com/repos/sandb0x79/QuickSnip/releases/latest");

    /// <summary>Opened on click. Fixed, never taken from the API response.</summary>
    public const string ReleasesPage = "https://github.com/sandb0x79/QuickSnip/releases/latest";

    /// <summary>Upper bound on the response body; a real answer is a few kilobytes.</summary>
    public const int MaxResponseBytes = 1024 * 1024;

    /// <summary>This build's version (csproj Version, or the release tag in CI builds).</summary>
    public static Version CurrentVersion =>
        typeof(UpdateCheck).Assembly.GetName().Version ?? new Version(0, 0, 0);

    public static readonly TimeSpan FirstCheckDelay = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);

    /// <summary>
    /// "v2.1.0", "2.1.0" or "v2.1" to a three-part version. Anything else, including
    /// pre-release suffixes ("v2.1.0-beta") and four-part tags, is null: only plain
    /// release tags count.
    /// </summary>
    public static Version? ParseTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
            return null;
        string t = tag.Trim();
        if (t.StartsWith('v') || t.StartsWith('V'))
            t = t[1..];
        string[] parts = t.Split('.');
        if (parts.Length is < 2 or > 3)
            return null;
        var nums = new int[3];
        for (int i = 0; i < parts.Length; i++)
        {
            string p = parts[i];
            if (p.Length is 0 or > 6 || !p.All(char.IsAsciiDigit))
                return null;
            nums[i] = int.Parse(p, System.Globalization.CultureInfo.InvariantCulture);
        }
        return new Version(nums[0], nums[1], nums[2]);
    }

    /// <summary>
    /// The version in a GitHub "latest release" JSON body, or null when the body is not
    /// an object, has no usable tag_name, or marks itself draft or prerelease.
    /// </summary>
    public static Version? ParseLatestRelease(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;
            if (IsTrue(root, "draft") || IsTrue(root, "prerelease"))
                return null;
            if (!root.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String)
                return null;
            return ParseTag(tag.GetString());
        }
        // GetString throws InvalidOperationException, not JsonException, on a lone
        // surrogate escape such as "\ud800".
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static bool IsTrue(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    /// <summary>Major.minor.build only: the assembly's fourth (revision) part is ignored.</summary>
    public static Version Normalize(Version v) =>
        new(v.Major, Math.Max(v.Minor, 0), Math.Max(v.Build, 0));

    public static bool IsNewer(Version latest, Version current) =>
        Normalize(latest) > Normalize(current);

    /// <summary>"v2.1.0", the form shown to the user and stored as LastNotifiedUpdate.</summary>
    public static string Display(Version v)
    {
        var n = Normalize(v);
        return $"v{n.Major}.{n.Minor}.{n.Build}";
    }

    /// <summary>An automatic check balloons once per new version, not on every launch.</summary>
    public static bool ShouldNotify(Version latest, Version current, string? lastNotified) =>
        IsNewer(latest, current) && !string.Equals(lastNotified, Display(latest), StringComparison.OrdinalIgnoreCase);
}
