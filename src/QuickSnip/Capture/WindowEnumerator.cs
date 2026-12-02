using System.Drawing;
using System.Runtime.InteropServices;
using QuickSnip.Core;
using QuickSnip.Interop;

namespace QuickSnip.Capture;

/// <summary>
/// Snapshot of visible top-level window rectangles, taken at freeze time (before the overlays
/// exist, which would otherwise be the topmost window everywhere). Physical pixels, virtual-desktop
/// coordinates, in z-order (topmost first).
/// </summary>
public static class WindowEnumerator
{
    // Desktop and wallpaper hosts cover the whole screen; clicking empty desktop must not
    // capture them as a "window".
    private static readonly HashSet<string> SkippedClasses = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW",
    };

    public static List<Rectangle> Snapshot()
    {
        var result = new List<Rectangle>();
        uint ownPid = (uint)Environment.ProcessId;
        var className = new char[256];
        try
        {
            NativeMethods.EnumWindows((hwnd, _) =>
            {
                if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd))
                    return true;
                NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
                if (pid == ownPid)
                    return true;
                // Cloaked windows (other virtual desktops, suspended UWP frames) are "visible"
                // to user32 but not on screen.
                if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DwmwaCloaked, out int cloaked, sizeof(int)) == 0
                    && cloaked != 0)
                    return true;
                int len = NativeMethods.GetClassNameW(hwnd, className, className.Length);
                if (len > 0 && SkippedClasses.Contains(new string(className, 0, len)))
                    return true;
                // Extended frame bounds exclude the invisible resize border and drop shadow.
                if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DwmwaExtendedFrameBounds,
                        out NativeMethods.Rect r, Marshal.SizeOf<NativeMethods.Rect>()) != 0)
                    return true;
                var rect = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                if (SelectionMath.IsViableSelection(rect))
                    result.Add(rect);
                return true;
            }, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            // Window capture is a convenience; region and full-screen capture still work.
            Logger.Log("Window enumeration failed; window capture unavailable for this capture", ex);
            result.Clear();
        }
        return result;
    }
}
