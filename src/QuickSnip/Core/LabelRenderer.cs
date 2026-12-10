using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace QuickSnip.Core;

/// <summary>
/// Draws a text label as white bold text on a rounded red tag. The overlay shows this exact bitmap
/// and the composer burns the same one, so the preview is the output pixel for pixel.
/// </summary>
public static class LabelRenderer
{
    // Sizes at scale 1.0, in pixels; the overlay passes the monitor's DPI scale.
    public const float FontPx = 15f;
    public const float PadX = 6f;
    public const float PadY = 3f;
    public const float RadiusPx = 4f;

    /// <summary>The tag bitmap (32bpp with alpha corners), or null for empty or whitespace text.</summary>
    public static Bitmap? Render(string? text, float scale)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        text = text.ReplaceLineEndings(" "); // one line, whatever was pasted
        using var font = new Font("Segoe UI", FontPx * scale, FontStyle.Bold, GraphicsUnit.Pixel);
        using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
        format.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;

        SizeF textSize;
        using (var probe = new Bitmap(1, 1))
        using (var pg = Graphics.FromImage(probe))
        {
            pg.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            textSize = pg.MeasureString(text, font, PointF.Empty, format);
        }
        int padX = (int)MathF.Round(PadX * scale), padY = (int)MathF.Round(PadY * scale);
        int w = (int)MathF.Ceiling(textSize.Width) + 2 * padX;
        int h = (int)MathF.Ceiling(textSize.Height) + 2 * padY;

        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        try
        {
            using var g = Graphics.FromImage(bmp);
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (var tag = new SolidBrush(ImageComposer.ArrowColor))
            using (var path = new GraphicsPath())
            {
                float d = 2 * RadiusPx * scale;
                path.AddArc(0, 0, d, d, 180, 90);
                path.AddArc(w - d, 0, d, d, 270, 90);
                path.AddArc(w - d, h - d, d, d, 0, 90);
                path.AddArc(0, h - d, d, d, 90, 90);
                path.CloseFigure();
                g.FillPath(tag, path);
            }
            g.DrawString(text, font, Brushes.White, padX, padY, format);
            return bmp;
        }
        catch
        {
            bmp.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Where a label of <paramref name="label"/> size placed at <paramref name="at"/> lands: shifted
    /// left and up to stay inside <paramref name="bounds"/> when it fits, else pinned at 0 and clipped.
    /// </summary>
    public static Point Fit(Point at, Size label, Size bounds) => new(
        Math.Max(0, Math.Min(at.X, bounds.Width - label.Width)),
        Math.Max(0, Math.Min(at.Y, bounds.Height - label.Height)));
}
