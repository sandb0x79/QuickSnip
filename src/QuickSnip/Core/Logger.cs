using System.IO;

namespace QuickSnip.Core;

/// <summary>Minimal append-only log at %APPDATA%\QuickSnip\quicksnip.log. Never throws.</summary>
public static class Logger
{
    private static readonly object Gate = new();
    private const long MaxLogBytes = 512 * 1024;

    public static readonly string LogPath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                     "QuickSnip", "quicksnip.log");
    private static bool _dirCreated;

    public static void Log(string message)
    {
        try
        {
            lock (Gate)
            {
                if (!_dirCreated)
                    _dirCreated = Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!).Exists;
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
