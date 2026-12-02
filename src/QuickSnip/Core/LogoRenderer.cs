using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace QuickSnip.Core;

/// <summary>
/// Draws the QuickSnip logo (viewfinder brackets around a redaction bar, graphite and amber) at any
/// size, so the tray icon and the exe icon come from one drawing. Master artwork: docs/logo.svg,
/// on the same 32-unit grid.
/// </summary>
public static class LogoRenderer
{
    public static readonly Color Graphite = Color.FromArgb(0x1E, 0x22, 0x29);
    public static readonly Color Amber = Color.FromArgb(0xFF, 0xC8, 0x57);
    public static readonly Color WarningTile = Color.FromArgb(0xC0, 0x39, 0x2B);
    public static readonly Color TileEdge = Color.FromArgb(0x5A, 0x62, 0x70);

    /// <summary>Sizes written into the exe icon; Explorer picks the closest for each view.</summary>
    public static readonly int[] IcoSizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };

    /// <param name="warning">Red tile with white brackets: the tray's "hotkey not active" state.</param>
    public static Bitmap Render(int size, bool warning = false)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);
        g.ScaleTransform(size / 32f, size / 32f);

        using (var tile = new SolidBrush(warning ? WarningTile : Graphite))
        using (var rounded = RoundedRect(new RectangleF(1, 1, 30, 30), 7))
        {
            g.FillPath(tile, rounded);
            // A one-physical-pixel lighter edge: graphite alone vanishes on the dark taskbar.
            if (!warning)
            {
                using var edge = new Pen(TileEdge, 32f / size);
                g.DrawPath(edge, rounded);
            }
        }

        // At 16 to 20 px a thicker stroke keeps the brackets from going soft.
        float stroke = size <= 20 ? 3.2f : 2.6f;
        using (var pen = new Pen(warning ? Color.White : Amber, stroke)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round,
        })
        {
            g.DrawLines(pen, new[] { new PointF(7.5f, 12), new PointF(7.5f, 7.5f), new PointF(12, 7.5f) });
            g.DrawLines(pen, new[] { new PointF(20, 7.5f), new PointF(24.5f, 7.5f), new PointF(24.5f, 12) });
            g.DrawLines(pen, new[] { new PointF(24.5f, 20), new PointF(24.5f, 24.5f), new PointF(20, 24.5f) });
            g.DrawLines(pen, new[] { new PointF(12, 24.5f), new PointF(7.5f, 24.5f), new PointF(7.5f, 20) });
        }

        var bar = new RectangleF(10.5f, 13, 11, 6);
        using (var barPath = RoundedRect(bar, 1))
        {
            g.FillPath(Brushes.Black, barPath);
            // The dashed outline echoes the overlay's automatic-redaction boxes; below 24 px the
            // dashes turn to mush, so it is drawn solid there.
            using var outline = new Pen(warning ? Color.White : Amber, size < 24 ? 1.3f : 1f);
            if (size >= 24)
                outline.DashPattern = new[] { 2f, 1.2f };
            g.DrawPath(outline, barPath);
        }
        return bmp;
    }

    /// <summary>Writes a multi-size .ico with PNG-compressed entries (supported since Windows Vista).</summary>
    public static void WriteIco(Stream output, IReadOnlyList<int> sizes)
    {
        var images = sizes.Select(s =>
        {
            using var bmp = Render(s);
            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            return (Size: s, Png: ms.ToArray());
        }).ToList();

        using var w = new BinaryWriter(output, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write((ushort)0);            // reserved
        w.Write((ushort)1);            // type: icon
        w.Write((ushort)images.Count);
        int offset = 6 + 16 * images.Count;
        foreach (var (size, png) in images)
        {
            w.Write((byte)(size >= 256 ? 0 : size)); // 0 means 256
            w.Write((byte)(size >= 256 ? 0 : size));
            w.Write((byte)0);          // palette colors
            w.Write((byte)0);          // reserved
            w.Write((ushort)1);        // color planes
            w.Write((ushort)32);       // bits per pixel
            w.Write(png.Length);
            w.Write(offset);
            offset += png.Length;
        }
        foreach (var (_, png) in images)
            w.Write(png);
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
