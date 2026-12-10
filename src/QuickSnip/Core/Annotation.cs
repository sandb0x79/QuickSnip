using System.Drawing;

namespace QuickSnip.Core;

public enum AnnotationKind
{
    Redact = 0,
    Highlight = 1,
    Arrow = 2,
    Text = 3,
}

/// <summary>
/// One mark on a capture, in pixels relative to the crop origin. Boxes (redact, highlight) use the
/// rectangle spanned by Start and End; an arrow points from Start to End. A text label has its
/// top-left at Start and is drawn by LabelRenderer at TextScale (the monitor's DPI scale).
/// </summary>
public readonly record struct Annotation(AnnotationKind Kind, Point Start, Point End, string? Text = null, float TextScale = 1f)
{
    public Rectangle Box => SelectionMath.FromDrag(Start, End);

    public bool IsBox => Kind is AnnotationKind.Redact or AnnotationKind.Highlight;

    public static Annotation Redaction(Rectangle r) =>
        new(AnnotationKind.Redact, r.Location, new Point(r.Right, r.Bottom));

    public static Annotation Highlight(Rectangle r) =>
        new(AnnotationKind.Highlight, r.Location, new Point(r.Right, r.Bottom));

    public static Annotation Label(Point topLeft, string text, float scale) =>
        new(AnnotationKind.Text, topLeft, topLeft, text, scale);

    public Annotation Offset(int dx, int dy) =>
        this with { Start = new Point(Start.X + dx, Start.Y + dy), End = new Point(End.X + dx, End.Y + dy) };
}

/// <summary>Arrow shape shared by the overlay preview and the composer, so the preview is what gets burned.</summary>
public static class ArrowGeometry
{
    public const float StrokePx = 4f;
    public const float HeadLengthFactor = 4.5f;
    public const float HeadHalfWidthFactor = 2.5f;

    /// <summary>
    /// The shaft end (where the head's base sits) and the head's three corners: tip, left, right.
    /// A zero-length arrow returns the tip for every point.
    /// </summary>
    public static (PointF ShaftEnd, PointF Tip, PointF Left, PointF Right) Compute(PointF start, PointF end, float stroke = StrokePx)
    {
        float dx = end.X - start.X, dy = end.Y - start.Y;
        float len = MathF.Sqrt(dx * dx + dy * dy);
        if (len < 0.001f)
            return (end, end, end, end);
        float ux = dx / len, uy = dy / len;
        // A short arrow keeps a head no longer than itself.
        float headLen = Math.Min(stroke * HeadLengthFactor, len);
        float halfW = stroke * HeadHalfWidthFactor * (headLen / (stroke * HeadLengthFactor));
        var baseCenter = new PointF(end.X - ux * headLen, end.Y - uy * headLen);
        var left = new PointF(baseCenter.X - uy * halfW, baseCenter.Y + ux * halfW);
        var right = new PointF(baseCenter.X + uy * halfW, baseCenter.Y - ux * halfW);
        return (baseCenter, end, left, right);
    }
}
