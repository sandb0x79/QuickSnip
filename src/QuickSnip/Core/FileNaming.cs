using System.IO;

namespace QuickSnip.Core;

/// <summary>Timestamped, collision-safe capture file names.</summary>
public static class FileNaming
{
    public static string BaseName(DateTime timestamp) =>
        $"QuickSnip {timestamp:yyyy-MM-dd HH.mm.ss}";

    /// <summary>
    /// Returns a full path in <paramref name="folder"/> that does not collide with an existing file.
    /// Same-second captures get " (2)", " (3)", ... suffixes.
    /// </summary>
    public static string NextAvailablePath(string folder, DateTime timestamp, Func<string, bool> fileExists)
    {
        string baseName = BaseName(timestamp);
        string path = Path.Combine(folder, baseName + ".png");
        int n = 2;
        while (fileExists(path))
        {
            path = Path.Combine(folder, $"{baseName} ({n}).png");
            n++;
        }
        return path;
    }
}
