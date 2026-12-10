using System.Drawing;

namespace QuickSnip.Capture;

/// <summary>What the overlay hands back on commit: the frozen source, the selection, and marks relative to it.</summary>
public sealed record OverlayResult(Bitmap Source, Rectangle CropPx, IReadOnlyList<QuickSnip.Core.Annotation> Annotations,
                                   string? Warning = null);

/// <summary>
/// Coordinates the per-monitor overlay windows for one capture. The first window where a drag
/// starts claims the capture and the others close (selection is per-monitor in v1).
/// </summary>
public sealed class CaptureSession
{
    // Async continuations keep the controller's post-capture work (save, clipboard retries)
    // out of the mouse-up/key handler that called Complete().
    private readonly TaskCompletionSource<OverlayResult?> _tcs =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<OverlayWindow> _windows = new();
    private bool _finished;

    /// <summary>Completes with the overlay result, or null if the capture was cancelled.</summary>
    public Task<OverlayResult?> Result => _tcs.Task;

    public void Attach(OverlayWindow window) => _windows.Add(window);

    public void ClaimActive(OverlayWindow active)
    {
        foreach (var w in _windows.Where(w => !ReferenceEquals(w, active)).ToList())
        {
            _windows.Remove(w);
            w.CloseFromSession();
        }
    }

    /// <summary>
    /// F pressed: the monitor under the cursor takes the whole-screen capture, whichever overlay
    /// had keyboard focus. Falls back to the overlay that got the key.
    /// </summary>
    public void SelectFullScreenUnderCursor(OverlayWindow fallback)
    {
        var cursor = System.Windows.Forms.Cursor.Position;
        var target = _windows.FirstOrDefault(w => w.ScreenBoundsPx.Contains(cursor)) ?? fallback;
        target.SelectWholeMonitor();
        if (ReferenceEquals(target, fallback))
            return;
        // The claim just closed the overlay that had keyboard focus. Without moving focus to the
        // target, Enter and Esc would land in whatever app is underneath.
        FocusOrCancel(target);
    }

    /// <summary>
    /// Gives <paramref name="target"/> keyboard focus or cancels the capture: an unfocused overlay is
    /// worse than none, because its keys (Esc, Enter, Ctrl+Z) would act in the app underneath.
    /// </summary>
    public bool FocusOrCancel(OverlayWindow target)
    {
        target.Activate();
        if (QuickSnip.Interop.ForegroundActivator.EnsureForeground(
                new System.Windows.Interop.WindowInteropHelper(target).Handle))
            return true;
        QuickSnip.Core.Logger.Log("Overlay could not take foreground; capture cancelled.");
        Cancel();
        return false;
    }

    public void Cancel() => Finish(null);

    public void Complete(OverlayResult result) => Finish(result);

    private void Finish(OverlayResult? result)
    {
        if (_finished)
            return;
        _finished = true;
        foreach (var w in _windows.ToList())
            w.CloseFromSession();
        _windows.Clear();
        _tcs.TrySetResult(result);
    }
}
