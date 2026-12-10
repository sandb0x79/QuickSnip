using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace QuickSnip.Capture;

/// <summary>One monitor's frozen pixels. Bounds are physical pixels in virtual-desktop coordinates.</summary>
public sealed record FrozenScreen(Screen Screen, Bitmap Image);

public static class ScreenFreezer
{
    /// <summary>Grabs every monitor immediately; everything downstream works on these frozen bitmaps.</summary>
    public static List<FrozenScreen> FreezeAll()
    {
        var result = new List<FrozenScreen>();
        try
        {
            foreach (var screen in Screen.AllScreens)
            {
                var b = screen.Bounds;
                // XRGB, no alpha channel: GDI screen grabs can contain stray zero-alpha pixels
                // that would otherwise survive as transparent holes in the output.
                var bitmap = new Bitmap(b.Width, b.Height, PixelFormat.Format32bppRgb);
                result.Add(new FrozenScreen(screen, bitmap)); // added first so the catch disposes it
                using var g = Graphics.FromImage(bitmap);
                g.CopyFromScreen(b.Location, Point.Empty, b.Size);
            }
        }
        catch
        {
            // Full-monitor bitmaps are large; a failed grab (secure desktop, OOM) must not leak them.
            result.ForEach(f => f.Image.Dispose());
            throw;
        }
        if (result.Count == 0)
            throw new InvalidOperationException("No monitors found to capture.");
        return result;
    }
}
