using System.IO;

namespace QuickSnip.Core;

/// <summary>
/// A small file that exists only while QuickSnip runs. Found at startup, it means the
/// previous run ended without reaching OnExit (killed, native crash, power loss).
/// </summary>
public static class RunMarker
{
    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                     "QuickSnip", "running.marker");

    /// <summary>
    /// Writes this run's marker. Returns a description of the previous run when its marker
    /// was still present (an unclean end), otherwise null. Never throws.
    /// </summary>
    public static string? Begin(string path, int pid, DateTime started, string? exePath)
    {
        string? previous = null;
        try
        {
            if (File.Exists(path))
            {
                string contents = File.ReadAllText(path).Trim();
                previous = contents.Length == 0 ? "unknown run" : contents;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, $"pid {pid}, started {started:yyyy-MM-dd HH:mm:ss}, exe {exePath ?? "unknown"}");
        }
        catch
        {
            // A marker failure must never block startup.
        }
        return previous;
    }

    /// <summary>Removes the marker on a clean exit. Never throws.</summary>
    public static void End(string path)
    {
        try { File.Delete(path); }
        catch { }
    }
}
