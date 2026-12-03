namespace QuickSnip.Core;

/// <summary>
/// Pure rules for the per-user Run entry. The Run key is the source of truth for
/// "launch at startup"; the saved setting only mirrors it.
/// </summary>
public static class StartupEntry
{
    /// <summary>Extracts the exe path from a Run value such as <c>"C:\x\QuickSnip.exe" --flag</c>.</summary>
    public static string? ParseExePath(string? runValue)
    {
        if (string.IsNullOrWhiteSpace(runValue)) return null;
        string v = runValue.Trim();
        if (v.StartsWith('"'))
        {
            int close = v.IndexOf('"', 1);
            return close > 1 ? v[1..close] : null;
        }
        // Unquoted values may contain spaces (C:\Program Files\...), so cut after ".exe"
        // rather than at the first space.
        int exe = v.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe > 0 ? v[..(exe + 4)] : v;
    }

    /// <summary>
    /// True when the Run entry should be repointed at the running exe: only when the
    /// registered exe no longer exists (the install moved). A dev build or a second copy
    /// running while the registered one still exists must not take over the entry.
    /// </summary>
    public static bool ShouldRepoint(string? registeredExe, string? runningExe, Func<string, bool> fileExists)
    {
        if (string.IsNullOrEmpty(registeredExe) || string.IsNullOrEmpty(runningExe)) return false;
        if (string.Equals(registeredExe, runningExe, StringComparison.OrdinalIgnoreCase)) return false;
        return !fileExists(registeredExe);
    }
}
