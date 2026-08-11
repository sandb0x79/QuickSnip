using System.Drawing;
using System.Drawing.Imaging;

namespace QuickSnip.Core;

/// <summary>Crops the frozen screen bitmap and burns redaction boxes in as real pixel overwrites.</summary>
public static class ImageComposer
{
    /// <param name="source">Frozen full-monitor bitmap.</param>
    /// <param name="cropPx">Selection in source pixel coordinates.</param>
    /// <param name="redactionsPx">Redaction boxes in cropped-image coordinates (relative to cropPx origin).</param>
    public static Bitmap Compose(Bitmap source, Rectangle cropPx, IReadOnlyList<Rectangle> redactionsPx)
    {
        var crop = SelectionMath.Clamp(cropPx, new Rectangle(Point.Empty, source.Size));
        if (crop.IsEmpty)
            throw new ArgumentException("Selection does not overlap the captured screen.", nameof(cropPx));

        // 24bpp output: strips any zero-alpha pixels a GDI screen grab can contain, which
        // would otherwise paste as transparent holes in image-aware targets.
        var result = source.Clone(crop, PixelFormat.Format24bppRgb);
        if (redactionsPx.Count == 0)
            return result;

        // Redactions are relative to the REQUESTED crop origin; if clamping moved the
        // origin, shift them by the delta so they still cover the same screen pixels.
        int dx = crop.X - cropPx.X;
        int dy = crop.Y - cropPx.Y;
        using var g = Graphics.FromImage(result);
        foreach (var box in redactionsPx)
        {
            var shifted = new Rectangle(box.X - dx, box.Y - dy, box.Width, box.Height);
            var clamped = SelectionMath.Clamp(shifted, new Rectangle(Point.Empty, result.Size));
            if (!clamped.IsEmpty)
                g.FillRectangle(Brushes.Black, clamped);
        }
        return result;
    }
}
