namespace QuickSnip.Core;

public enum PathStyle
{
    Windows = 0,
    Wsl = 1,
}

/// <summary>Formats the saved file's path for the clipboard's text format.</summary>
public static class PathFormatter
{
    public static string ForClipboard(string path, PathStyle style)
    {
        if (style == PathStyle.Wsl && TryWsl(path, out string wsl))
            return wsl;
        // Terminals need quotes around paths with spaces; drag-drop quotes them the same way.
        return path.Contains(' ') ? $"\"{path}\"" : path;
    }

    /// <summary>C:\a\b.png to /mnt/c/a/b.png, shell-quoted for bash. UNC and relative paths have no /mnt form.</summary>
    private static bool TryWsl(string path, out string result)
    {
        result = "";
        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\')
            return false;
        string unix = $"/mnt/{char.ToLowerInvariant(path[0])}/{path[3..].Replace('\\', '/')}";
        result = NeedsQuoting(unix) ? $"'{unix.Replace("'", "'\\''")}'" : unix;
        return true;
    }

    private static bool NeedsQuoting(string s)
    {
        foreach (char c in s)
            if (!(char.IsAsciiLetterOrDigit(c) || c is '/' or '.' or '_' or '-'))
                return true;
        return false;
    }
}
