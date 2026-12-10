using System.Collections.Specialized;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using QuickSnip.Core;

namespace QuickSnip.Interop;

/// <summary>
/// Puts a capture on the clipboard in three formats at once: bitmap (DIB) for image-aware apps,
/// the file path as quoted text for terminals, and a file drop for Explorer/email.
/// The paste target picks whichever format it understands.
/// </summary>
public static class ClipboardWriter
{
    public static bool TrySet(Bitmap image, string filePath, PathStyle pathStyle)
    {
        var data = new DataObject();
        data.SetImage(ImageInterop.ToBitmapSource(image));
        data.SetText(PathFormatter.ForClipboard(filePath, pathStyle));
        data.SetFileDropList(new StringCollection { filePath });

        // Another process can hold the clipboard open; WPF's SetDataObject already retries
        // 10x100ms internally, so an outer retry would only freeze the UI thread longer.
        try
        {
            Clipboard.SetDataObject(data, copy: true);
            return true;
        }
        catch (Exception ex) when (ex is ExternalException or UnauthorizedAccessException)
        {
            Logger.Log($"Clipboard busy: {ex.Message}");
            return false;
        }
    }
}
