using System.IO;

namespace QuickSnip.Core;

/// <summary>Minimal append-only log at %APPDATA%\QuickSnip\quicksnip.log. Never throws.</summary>
public static class Logger
{
    private static readonly object Gate = new();
    private const long MaxLogBytes = 512 * 1024;

    public static string LogPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                     "QuickSnip", "quicksnip.log");

    public static void Log(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                if (File.Exists(LogPath) && new FileInfo(LogPath).Length > MaxLogBytes)
                    File.WriteAllText(LogPath,
                        $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} Log truncated after exceeding {MaxLogBytes / 1024} KB.{Environment.NewLine}");
                File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Logging must never take the app down.
        }
    }

    public static void Log(string context, Exception ex) =>
        Log($"{context}: {ex.GetType().Name}: {ex.Message}{Environment.NewLine}{ex.StackTrace}");
}
