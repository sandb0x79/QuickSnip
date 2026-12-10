using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using Microsoft.Win32;
using QuickSnip.Core;
using QuickSnip.Interop;

namespace QuickSnip.Capture;

/// <summary>
/// Orchestrates one capture end to end. A failed capture never crashes the tray app
/// and never fails silently: every failure surfaces through CaptureWarning.
/// </summary>
public sealed class CaptureController
{
    private readonly AppSettings _settings;
    private readonly CaptureHistory _history;
    private bool _busy;
    private CancellationTokenSource? _pendingDelay;

    /// <summary>Delays offered in the tray's "Delayed capture" menu, in seconds.</summary>
    public static readonly int[] DelayOptionsSeconds = { 3, 5, 10 };

    /// <summary>Raised with the saved file path after a successful capture.</summary>
    public event Action<string>? CaptureSaved;

    /// <summary>Raised with a user-facing message when something went wrong or degraded.</summary>
    public event Action<string>? CaptureWarning;

    public CaptureController(AppSettings settings, CaptureHistory history)
    {
        _settings = settings;
        _history = history;
    }

    /// <summary>UI entry point (hotkey or tray click). Reentrant calls while capturing are ignored.</summary>
    public async void StartCapture()
    {
        // Capturing now supersedes a countdown that has not fired yet.
        CancelPendingDelay();
        if (_busy)
            return;
        _busy = true;
        try
        {
            await RunAsync();
        }
        catch (Exception ex)
        {
            Logger.Log("Capture failed", ex);
            CaptureWarning?.Invoke($"Capture failed: {ex.Message}");
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>For the tray menu: waits for the menu to close so it isn't in the shot.</summary>
    public async void StartCaptureAfterMenuCloses()
    {
        await Task.Delay(250);
        StartCapture();
    }

    /// <summary>
    /// For menus and tooltips that close when a key is pressed: the screen is frozen after
    /// the delay, giving time to open them. No countdown is shown on screen, because it would
    /// end up in the capture. A new delayed request replaces a pending one.
    /// </summary>
    public async void StartCaptureAfterDelay(TimeSpan delay)
    {
        CancelPendingDelay();
        var cts = new CancellationTokenSource();
        _pendingDelay = cts;
        try
        {
            await Task.Delay(delay, cts.Token);
            // The timer can complete just before a hotkey cancels it; honour the cancel.
            cts.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            if (_pendingDelay == cts)
                _pendingDelay = null;
            cts.Dispose();
        }
        StartCapture();
    }

    private void CancelPendingDelay()
    {
        var pending = _pendingDelay;
        _pendingDelay = null;
        pending?.Cancel();
    }

    private async Task RunAsync()
    {
        List<FrozenScreen> frozen = ScreenFreezer.FreezeAll();
        // Enumerated now, before the overlays exist: they would be the topmost window everywhere.
        var options = new OverlayOptions(WindowEnumerator.Snapshot(), _settings.AutoRedactSecrets);
        var session = new CaptureSession();

        // A monitor being unplugged mid-selection invalidates all frozen coordinates.
        EventHandler displayChanged = (_, _) => session.Cancel();
        SystemEvents.DisplaySettingsChanged += displayChanged;
        try
        {
            var windows = frozen.Select(f => new OverlayWindow(f, session, options)).ToList();
            foreach (var w in windows)
                w.Show();
            var cursor = System.Windows.Forms.Cursor.Position;
            var underCursor = windows.FirstOrDefault(w => w.ScreenBoundsPx.Contains(cursor)) ?? windows[0];
            underCursor.Activate();
            // A hook-triggered capture has no foreground rights (the click was swallowed),
            // so Activate() can be refused and Esc/Enter would land in the previous app.
            if (!ForegroundActivator.EnsureForeground(
                new System.Windows.Interop.WindowInteropHelper(underCursor).Handle))
            {
                // An unfocused overlay is worse than no overlay: its keys (Esc, Enter,
                // Ctrl+Z) would act inside the hidden app underneath.
                Logger.Log("Overlay could not take foreground; capture cancelled.");
                CaptureWarning?.Invoke("Could not focus the capture overlay; capture cancelled. Try again.");
                session.Cancel();
            }

            var result = await session.Result;
            if (result is null)
                return;

            using var full = ImageComposer.Compose(result.Source, result.CropPx, result.Annotations);
            // Scaled after composition: redactions are already burned in, and the saved PNG
            // and the clipboard image stay the same picture.
            using var scaled = ImageComposer.Downscale(full, _settings.EffectiveLongEdgeCap);
            var composed = scaled ?? full;
            var (path, usedFallback) = SaveWithFallback(composed);
            _history.Add(path);

            bool clipboardOk = ClipboardWriter.TrySet(composed, path, _settings.PathStyle);
            if (usedFallback)
                CaptureWarning?.Invoke($"Save folder was unavailable; saved to {path}");
            if (!clipboardOk)
                CaptureWarning?.Invoke($"Clipboard was busy; capture is saved at {path}");
            if (result.Warning is not null)
                CaptureWarning?.Invoke(result.Warning);
            CaptureSaved?.Invoke(path);
        }
        finally
        {
            SystemEvents.DisplaySettingsChanged -= displayChanged;
            foreach (var f in frozen)
                f.Image.Dispose();
        }
    }

    private (string Path, bool UsedFallback) SaveWithFallback(Bitmap composed)
    {
        string folder = _settings.ResolveSaveFolder();
        try
        {
            return (SaveTo(folder, composed), false);
        }
        catch (Exception ex)
        {
            Logger.Log($"Save to '{folder}' failed, falling back to temp", ex);
        }
        string fallback = Path.Combine(Path.GetTempPath(), "QuickSnip");
        return (SaveTo(fallback, composed), true);
    }

    private static string SaveTo(string folder, Bitmap composed)
    {
        Directory.CreateDirectory(folder);
        string path = FileNaming.NextAvailablePath(folder, DateTime.Now, File.Exists);
        composed.Save(path, ImageFormat.Png);
        return path;
    }
}
