using System.Drawing;
using QuickSnip.Core;
using QuickSnip.Interop;

namespace QuickSnip.Tray;

/// <summary>Builds the tray icon from <see cref="LogoRenderer"/> at the system's small-icon size.</summary>
internal static class IconFactory
{
    public static Icon Create(bool warning)
    {
        // The tray shows small icons (16 px at 100% scaling, 32 at 200%); drawing at that size
        // keeps the bracket strokes crisp instead of letting Windows shrink a larger bitmap.
        int size = Math.Max(16, System.Windows.Forms.SystemInformation.SmallIconSize.Width);
        using var bmp = LogoRenderer.Render(size, warning);
        IntPtr handle = bmp.GetHicon();
        try
        {
            using var wrapper = Icon.FromHandle(handle);
            return (Icon)wrapper.Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(handle);
        }
    }
}
