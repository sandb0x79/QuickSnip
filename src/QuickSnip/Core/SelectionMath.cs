using System.Drawing;

namespace QuickSnip.Core;

/// <summary>Pure rectangle math for drag selections, in pixel space.</summary>
public static class SelectionMath
{
    /// <summary>Builds a normalized rectangle from two drag endpoints, in any drag direction.</summary>
    public static Rectangle FromDrag(Point a, Point b)
    {
        int x = Math.Min(a.X, b.X);
        int y = Math.Min(a.Y, b.Y);
        int w = Math.Abs(a.X - b.X);
        int h = Math.Abs(a.Y - b.Y);
        return new Rectangle(x, y, w, h);
    }

    /// <summary>Clamps a rectangle to the given bounds. Returns Rectangle.Empty if there is no overlap.</summary>
    public static Rectangle Clamp(Rectangle r, Rectangle bounds)
    {
        var clamped = Rectangle.Intersect(r, bounds);
        return clamped.IsEmpty ? Rectangle.Empty : clamped;
    }

    /// <summary>A selection smaller than this in either dimension is treated as an accidental click.</summary>
    public const int MinimumSelectionSize = 3;

    public static bool IsViableSelection(Rectangle r) =>
        r.Width >= MinimumSelectionSize && r.Height >= MinimumSelectionSize;
}
