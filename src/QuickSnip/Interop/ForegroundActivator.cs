using System.Runtime.InteropServices;

namespace QuickSnip.Interop;

/// <summary>
/// Brings a window to the foreground even when the process lacks foreground-activation
/// rights. A hotkey press grants them (WM_HOTKEY carries the exemption), but a capture
/// started from the low-level mouse hook does not: the triggering click was swallowed, so
/// as far as Windows is concerned the user never touched this process and plain
/// SetForegroundWindow is refused. Without activation the overlay has no keyboard focus,
/// Esc/Enter land in the previous app, and the user's next click cancels the capture.
/// </summary>
internal static class ForegroundActivator
{
    /// <summary>True when the window ended up foreground; callers must not run a keyboard-driven UI on false.</summary>
    public static bool EnsureForeground(IntPtr hwnd)
    {
        IntPtr current = NativeMethods.GetForegroundWindow();
        if (current == hwnd)
            return true;
        // Attaching to a hung app's input queue would wedge OUR thread inside the attach;
        // skip the attach and let plain SetForegroundWindow try (and likely be refused).
        uint fgThread = current != IntPtr.Zero && !NativeMethods.IsHungAppWindow(current)
            ? NativeMethods.GetWindowThreadProcessId(current, out _)
            : 0;
        uint ourThread = NativeMethods.GetCurrentThreadId();
        bool attached = false;
        try
        {
            attached = fgThread != 0 && fgThread != ourThread
                && NativeMethods.AttachThreadInput(fgThread, ourThread, true);
            NativeMethods.SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached)
                NativeMethods.AttachThreadInput(fgThread, ourThread, false);
        }
        return NativeMethods.GetForegroundWindow() == hwnd;
    }
}
