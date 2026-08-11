using System.Collections.Specialized;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using QuickSnip.Core;

namespace QuickSnip.Interop;

/// <summary>
/// Puts a capture on the clipboard in three formats at once: bitmap (DIB) for image-aware apps,
/// the file path as quoted text for terminals, and a file drop for Explorer/email.
/// The paste target picks whichever format it understands.
/// </summary>
public static class ClipboardWriter
{
    // WPF's SetDataObject already retries 10x100ms internally before throwing, so a couple
    // of outer attempts is plenty; more would freeze the UI thread for seconds.
    private const int Attempts = 3;
    private const int RetryDelayMs = 100;

    public static bool TrySet(Bitmap image, string filePath)
    {
        var data = new DataObject();
        data.SetImage(ImageInterop.ToBitmapSource(image));
        data.SetText(QuoteIfNeeded(filePath));
        data.SetFileDropList(new StringCollection { filePath });

        // Another process can hold the clipboard open; retry briefly before giving up.
        for (int i = 0; i < Attempts; i++)
        {
            try
            {
                Clipboard.SetDataObject(data, copy: true);
                return true;
            }
            catch (Exception ex) when (ex is ExternalException or UnauthorizedAccessException)
            {
                Logger.Log($"Clipboard busy (attempt {i + 1}/{Attempts}): {ex.Message}");
                Thread.Sleep(RetryDelayMs);
            }
        }
        return false;
    }

    /// <summary>Terminals need quotes around paths with spaces; drag-drop quotes them the same way.</summary>
    public static string QuoteIfNeeded(string path) =>
        path.Contains(' ') ? $"\"{path}\"" : path;
}
