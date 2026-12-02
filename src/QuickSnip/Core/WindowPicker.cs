using System.Drawing;

namespace QuickSnip.Core;

/// <summary>Picks the window under a point from rectangles captured at freeze time.</summary>
public static class WindowPicker
{
    /// <summary>
    /// The first rectangle (topmost, since the list is in z-order) containing the point, clipped to
    /// <paramref name="clip"/> (the monitor). Empty when no window is under the point or the clipped
    /// window is too small to be a selection.
    /// </summary>
    public static Rectangle HitTest(IReadOnlyList<Rectangle> zOrdered, Point point, Rectangle clip)
    {
        foreach (var r in zOrdered)
        {
            if (!r.Contains(point))
                continue;
            var clipped = SelectionMath.Clamp(r, clip);
            return SelectionMath.IsViableSelection(clipped) ? clipped : Rectangle.Empty;
        }
        return Rectangle.Empty;
    }
}
