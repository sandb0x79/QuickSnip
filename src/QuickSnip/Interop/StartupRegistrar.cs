using Microsoft.Win32;
using QuickSnip.Core;

namespace QuickSnip.Interop;

/// <summary>Launch-at-startup via the per-user Run key. No Task Scheduler, no services.</summary>
public static class StartupRegistrar
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "QuickSnip";

    public static void SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (enabled)
            {
                string exe = Environment.ProcessPath
                    ?? throw new InvalidOperationException("Cannot determine executable path.");
                if (exe.StartsWith(@"\\", StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        "QuickSnip is running from a network path; refusing to register a logon-time launch of a binary others could replace.");
                key.SetValue(ValueName, $"\"{exe}\"");
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
        catch (Exception ex)
        {
            Logger.Log("StartupRegistrar.SetEnabled failed", ex);
            throw;
        }
    }

    public static bool IsEnabled()
    {
        // An empty or non-string value is not a working entry; don't show it as enabled.
        return RegisteredExePath() is not null;
    }

    /// <summary>The exe path the Run entry launches, or null when there is no entry.</summary>
    public static string? RegisteredExePath()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
        return StartupEntry.ParseExePath(key?.GetValue(ValueName) as string);
    }
}
