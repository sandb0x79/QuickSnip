using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using QuickSnip.Core;
using QuickSnip.Interop;

namespace QuickSnip.Capture;

/// <summary>One monitor's frozen pixels. Bounds are physical pixels in virtual-desktop coordinates.</summary>
public sealed record FrozenScreen(Screen Screen, Bitmap Image);

public static class ScreenFreezer
{
    private static readonly HashSet<string> Logged = new();

    /// <summary>
    /// Grabs every monitor immediately; everything downstream works on these frozen bitmaps.
    /// SDR monitors go through GDI first (instant), then HDR monitors through HdrCapture, which
    /// falls back to GDI for that monitor on any failure.
    /// </summary>
    public static List<FrozenScreen> FreezeAll()
    {
        var screens = Screen.AllScreens;
        var colors = DisplayConfig.Query();
        var frozen = new FrozenScreen?[screens.Length];
        try
        {
            var hdr = new List<(int Index, DisplayColor Color)>();
            for (int i = 0; i < screens.Length; i++)
            {
                DisplayColor? color = colors is not null && colors.TryGetValue(screens[i].DeviceName, out var found) ? found : null;
                if (color is { IsHdr: true } hdrColor)
                {
                    hdr.Add((i, hdrColor));
                    continue;
                }
                var f = frozen[i] = NewFrozen(screens[i]); // stored first so the catch disposes it
                GdiGrab(f);
                LogOnce($"Capture {f.Screen.DeviceName}: SDR, {Describe(color, colors is null)}, GDI.");
            }
            foreach (var (i, color) in hdr)
            {
                var f = frozen[i] = NewFrozen(screens[i]);
                try
                {
                    HdrCapture.Capture(f.Screen, f.Image, color.SdrWhiteLevel);
                    LogOnce($"Capture {f.Screen.DeviceName}: HDR, {Describe(color, false)}, WGC.");
                }
                catch (Exception ex)
                {
                    LogOnce($"Capture {f.Screen.DeviceName}: HDR, {Describe(color, false)}, GDI fallback: {ex.GetType().Name}: {ex.Message}");
                    GdiGrab(f);
                }
            }
        }
        catch
        {
            // Full-monitor bitmaps are large; a failed grab (secure desktop, OOM) must not leak them.
            foreach (var f in frozen)
                f?.Image.Dispose();
            throw;
        }
        if (screens.Length == 0)
            throw new InvalidOperationException("No monitors found to capture.");
        return frozen.Select(f => f!).ToList();
    }

    // XRGB, no alpha channel: GDI screen grabs can contain stray zero-alpha pixels
    // that would otherwise survive as transparent holes in the output.
    private static FrozenScreen NewFrozen(Screen screen) =>
        new(screen, new Bitmap(screen.Bounds.Width, screen.Bounds.Height, PixelFormat.Format32bppRgb));

    private static void GdiGrab(FrozenScreen f)
    {
        var b = f.Screen.Bounds;
        using var g = Graphics.FromImage(f.Image);
        g.CopyFromScreen(b.Location, Point.Empty, b.Size);
    }

    private static string Describe(DisplayColor? color, bool queryFailed) =>
        color is { } c ? $"SDR white {c.SdrWhiteLevel * 80 / 1000} nits"
        : queryFailed ? "color query failed" : "not in display config";

    // Each distinct line once per run: captures repeat, and the monitor setup rarely changes.
    private static void LogOnce(string message)
    {
        lock (Logged)
            if (!Logged.Add(message))
                return;
        Logger.Log(message);
    }
}
