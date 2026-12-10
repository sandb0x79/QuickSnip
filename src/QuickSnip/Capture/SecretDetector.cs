using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using QuickSnip.Core;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using DrawingRectangle = System.Drawing.Rectangle;

namespace QuickSnip.Capture;

/// <summary>
/// OCR adapter for secret detection: runs the built-in Windows OCR engine (local, no network) over
/// a crop and hands the words to <see cref="SecretScanner"/>.
/// </summary>
public static class SecretDetector
{
    // Small UI text reads far better upscaled; past this size the 2x copy costs more than it gains.
    private const int UpscaleBelowLongEdge = 2500;
    // Created once per run; null (logged once) when no OCR language is installed.
    private static readonly Lazy<OcrEngine?> Engine = new(() =>
    {
        var engine = OcrEngine.TryCreateFromUserProfileLanguages();
        if (engine is null)
            Logger.Log("No Windows OCR language is installed; automatic secret redaction is off.");
        return engine;
    }, LazyThreadSafetyMode.PublicationOnly); // PublicationOnly: a thrown create is retried next time, not cached

    /// <summary>
    /// Copies the crop out of <paramref name="source"/> synchronously (the caller's thread owns the
    /// GDI bitmap), then OCRs the copy in the background. Returns boxes in source pixel coordinates,
    /// or null when no OCR language is installed.
    /// </summary>
    public static Task<List<DrawingRectangle>?> DetectAsync(Bitmap source, DrawingRectangle cropPx)
    {
        var crop = SelectionMath.Clamp(cropPx, new DrawingRectangle(System.Drawing.Point.Empty, source.Size));
        if (crop.IsEmpty)
            return Task.FromResult<List<DrawingRectangle>?>(new List<DrawingRectangle>());

        int longEdge = Math.Max(crop.Width, crop.Height);
        double scale = longEdge <= UpscaleBelowLongEdge ? 2.0 : 1.0;
        scale = Math.Min(scale, (double)OcrEngine.MaxImageDimension / longEdge);
        int w = Math.Max(1, (int)(crop.Width * scale));
        int h = Math.Max(1, (int)(crop.Height * scale));

        var copy = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(copy))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.DrawImage(source, new DrawingRectangle(0, 0, w, h), crop, GraphicsUnit.Pixel);
        }
        return Task.Run(() => RecognizeAsync(copy, crop, scale));
    }

    private static async Task<List<DrawingRectangle>?> RecognizeAsync(Bitmap copy, DrawingRectangle crop, double scale)
    {
        using (copy)
        {
            if (Engine.Value is not { } engine)
                return null;

            using var softwareBitmap = ToSoftwareBitmap(copy);
            var result = await engine.RecognizeAsync(softwareBitmap);

            var lines = result.Lines.Select(line => new QuickSnip.Core.OcrLine(line.Words.Select(word =>
            {
                var r = word.BoundingRect;
                // Back from the scaled copy to source pixels, rounding outward so the box never
                // ends up a pixel short of the text.
                int left = crop.X + (int)Math.Floor(r.X / scale);
                int top = crop.Y + (int)Math.Floor(r.Y / scale);
                int right = crop.X + (int)Math.Ceiling((r.X + r.Width) / scale);
                int bottom = crop.Y + (int)Math.Ceiling((r.Y + r.Height) / scale);
                return new QuickSnip.Core.OcrWord(word.Text, DrawingRectangle.FromLTRB(left, top, right, bottom));
            }).ToList())).ToList();

            return SecretScanner.Scan(lines);
        }
    }

    private static SoftwareBitmap ToSoftwareBitmap(Bitmap bitmap)
    {
        var data = bitmap.LockBits(new DrawingRectangle(0, 0, bitmap.Width, bitmap.Height),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            // Format32bppArgb is BGRA in memory, which is what Bgra8 expects; rows are packed
            // (stride == width * 4) for 32bpp, so the buffer copies straight across.
            var bytes = new byte[data.Stride * data.Height];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
            return SoftwareBitmap.CreateCopyFromBuffer(bytes.AsBuffer(), BitmapPixelFormat.Bgra8,
                bitmap.Width, bitmap.Height, BitmapAlphaMode.Premultiplied);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }
}
