using System.Drawing;
using System.Drawing.Imaging;

namespace QuickSnip.Core;

/// <summary>Crops the frozen screen bitmap and burns redaction boxes in as real pixel overwrites.</summary>
public static class ImageComposer
{
    public static readonly Color HighlightColor = Color.FromArgb(96, 255, 230, 0);
    /// <summary>Solid frame on every highlight: a see-through fill alone turns muddy olive on dark pages.</summary>
    public static readonly Color HighlightBorderColor = Color.FromArgb(255, 200, 87);
    public const int HighlightBorderPx = 2;
    public static readonly Color ArrowColor = Color.FromArgb(229, 57, 53);

    /// <param name="source">Frozen full-monitor bitmap.</param>
    /// <param name="cropPx">Selection in source pixel coordinates.</param>
    /// <param name="annotations">Marks in cropped-image coordinates (relative to cropPx origin).</param>
    public static Bitmap Compose(Bitmap source, Rectangle cropPx, IReadOnlyList<Annotation> annotations)
    {
        var crop = SelectionMath.Clamp(cropPx, new Rectangle(Point.Empty, source.Size));
        if (crop.IsEmpty)
            throw new ArgumentException("Selection does not overlap the captured screen.", nameof(cropPx));

        // 24bpp output: strips any zero-alpha pixels a GDI screen grab can contain, which
        // would otherwise paste as transparent holes in image-aware targets.
        var result = source.Clone(crop, PixelFormat.Format24bppRgb);
        if (annotations.Count == 0)
            return result;

        // Marks are relative to the REQUESTED crop origin; if clamping moved the
        // origin, shift them by the delta so they still cover the same screen pixels.
        int dx = crop.X - cropPx.X;
        int dy = crop.Y - cropPx.Y;
        var bounds = new Rectangle(Point.Empty, result.Size);
        var shifted = annotations.Select(a => a.Offset(-dx, -dy)).ToList();

        using var g = Graphics.FromImage(result);
        // Burn order is fixed whatever order the marks were drawn in: highlights, arrows, labels,
        // then redactions LAST, so nothing can tint or draw over a redaction and leak through it.
        using (var highlight = new SolidBrush(HighlightColor))
        using (var border = new SolidBrush(HighlightBorderColor))
        {
            foreach (var a in shifted.Where(a => a.Kind == AnnotationKind.Highlight))
            {
                var box = SelectionMath.Clamp(a.Box, bounds);
                if (box.IsEmpty)
                    continue;
                g.FillRectangle(highlight, box);
                // The frame sits inside the box as four filled strips: exact pixels, no pen
                // alignment rules, and it never grows the mark past what was drawn.
                int t = Math.Min(HighlightBorderPx, Math.Min(box.Width, box.Height) / 2);
                if (t <= 0)
                    continue;
                g.FillRectangle(border, box.X, box.Y, box.Width, t);
                g.FillRectangle(border, box.X, box.Bottom - t, box.Width, t);
                g.FillRectangle(border, box.X, box.Y, t, box.Height);
                g.FillRectangle(border, box.Right - t, box.Y, t, box.Height);
            }
        }

        var arrows = shifted.Where(a => a.Kind == AnnotationKind.Arrow).ToList();
        if (arrows.Count > 0)
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var pen = new Pen(ArrowColor, ArrowGeometry.StrokePx)
            {
                StartCap = System.Drawing.Drawing2D.LineCap.Round,
                EndCap = System.Drawing.Drawing2D.LineCap.Flat,
            };
            using var brush = new SolidBrush(ArrowColor);
            foreach (var a in arrows)
            {
                var (shaftEnd, tip, left, right) = ArrowGeometry.Compute(a.Start, a.End);
                g.DrawLine(pen, a.Start, shaftEnd);
                g.FillPolygon(brush, new[] { tip, left, right });
            }
            // Redaction edges must be hard pixel edges, not antialiased blends.
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
        }

        foreach (var a in shifted.Where(a => a.Kind == AnnotationKind.Text))
        {
            using var label = LabelRenderer.Render(a.Text, a.TextScale);
            if (label is null)
                continue;
            var at = LabelRenderer.Fit(a.Start, label.Size, result.Size);
            g.DrawImage(label, new Rectangle(at, label.Size), 0, 0, label.Width, label.Height, GraphicsUnit.Pixel);
        }

        foreach (var a in shifted.Where(a => a.Kind == AnnotationKind.Redact))
            FillClamped(g, Brushes.Black, a.Box, bounds);
        return result;
    }

    private static void FillClamped(Graphics g, Brush brush, Rectangle box, Rectangle bounds)
    {
        var clamped = SelectionMath.Clamp(box, bounds);
        if (!clamped.IsEmpty)
            g.FillRectangle(brush, clamped);
    }

    /// <summary>
    /// Scales the image so its longest side is at most <paramref name="maxLongEdge"/>, keeping the
    /// aspect ratio. Returns null when no scaling is needed (cap off, or already within it), so the
    /// caller keeps and disposes its own bitmap.
    /// </summary>
    public static Bitmap? Downscale(Bitmap image, int maxLongEdge)
    {
        int longEdge = Math.Max(image.Width, image.Height);
        if (maxLongEdge <= 0 || longEdge <= maxLongEdge)
            return null;
        double scale = (double)maxLongEdge / longEdge;
        int w = Math.Max(1, (int)Math.Round(image.Width * scale));
        int h = Math.Max(1, (int)Math.Round(image.Height * scale));
        var result = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(result);
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
        // Clamp sampling at the edges; the default wrap mode bleeds the opposite edge in.
        using var attrs = new ImageAttributes();
        attrs.SetWrapMode(System.Drawing.Drawing2D.WrapMode.TileFlipXY);
        g.DrawImage(image, new Rectangle(0, 0, w, h), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, attrs);
        return result;
    }
}
