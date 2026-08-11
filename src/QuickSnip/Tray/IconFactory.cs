using System.Drawing;
using System.Drawing.Drawing2D;
using QuickSnip.Interop;

namespace QuickSnip.Tray;

/// <summary>Draws the tray icon at runtime (a viewfinder glyph) so no binary assets ship in the repo.</summary>
internal static class IconFactory
{
    public static Icon Create(Color accent)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var bg = new SolidBrush(accent);
            using var rounded = RoundedRect(new Rectangle(2, 2, 28, 28), 7);
            g.FillPath(bg, rounded);

            using var pen = new Pen(Color.White, 3f);
            // Viewfinder corner brackets.
            g.DrawLines(pen, new[] { new Point(9, 14), new Point(9, 9), new Point(14, 9) });
            g.DrawLines(pen, new[] { new Point(18, 9), new Point(23, 9), new Point(23, 14) });
            g.DrawLines(pen, new[] { new Point(23, 18), new Point(23, 23), new Point(18, 23) });
            g.DrawLines(pen, new[] { new Point(14, 23), new Point(9, 23), new Point(9, 18) });
        }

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

    private static GraphicsPath RoundedRect(Rectangle r, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
