using System.Runtime.InteropServices;
using System.Windows.Threading;
using QuickSnip.Core;

namespace QuickSnip.Interop;

/// <summary>
/// Global mouse-button trigger via a low-level mouse hook (RegisterHotKey is keyboard-only).
/// The hook lives on its own background thread with a private message pump: WH_MOUSE_LL
/// callbacks are dispatched through the installing thread, and Windows silently removes any
/// hook whose thread stalls past LowLevelHooksTimeout (300 ms default). The capture flow
/// deliberately blocks the UI thread (screen freeze, clipboard retries), so hosting the hook
/// there would kill it after its first real capture with no error and a still-valid-looking
/// handle. A matched click is swallowed (down and its up) so the button does not also act in
/// the app under the cursor.
/// </summary>
public sealed class MouseTriggerHook : IDisposable
{
    /// <summary>Immutable so the hook thread reads one coherent trigger via a single volatile reference.</summary>
    private sealed record TriggerState(MouseTriggerButton Button, uint Modifiers);

    private readonly Dispatcher _uiDispatcher = Dispatcher.CurrentDispatcher;
    private readonly NativeMethods.LowLevelMouseProc _proc; // field, not local: the GC must never collect a delegate the OS still calls
    private readonly ManualResetEventSlim _ready = new(false);

    private Thread? _thread;
    private uint _threadId;
    private IntPtr _hook;                     // hook thread only
    private volatile bool _swallowNextUp;     // hook thread normally, but teardown edge cases can leave two threads alive
    private volatile TriggerState? _state;    // null = disabled
    private volatile bool _suspended;
    private volatile bool _clearSwallow;
    private volatile bool _installOk;

    public event Action? TriggerPressed;

    public MouseTriggerHook() => _proc = HookProc;

    /// <summary>Applies the trigger, starting or stopping the hook thread as needed. False when the hook cannot be installed.</summary>
    public bool Register(MouseTriggerDescriptor trigger)
    {
        _state = trigger.IsEnabled ? new TriggerState(trigger.Button, trigger.Modifiers) : null;
        _clearSwallow = true;
        if (_state is null)
        {
            StopThread();
            return true;
        }
        if (_thread is { IsAlive: true })
            return _installOk;

        _ready.Reset();
        _installOk = false;
        _thread = new Thread(HookThreadProc) { IsBackground = true, Name = "QuickSnip mouse hook" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        if (!_ready.Wait(TimeSpan.FromSeconds(2)))
        {
            // Disarm: the thread may still come up later, and an armed trigger the caller
            // was told is inactive must not quietly go live.
            _state = null;
            Logger.Log("Mouse hook thread did not report in time; mouse trigger inactive.");
            return false;
        }
        return _installOk;
    }

    /// <summary>While suspended every click passes through, so the settings capture box can record buttons.</summary>
    public void Suspend()
    {
        _suspended = true;
        _clearSwallow = true;
    }

    public void Resume() => _suspended = false;

    private void HookThreadProc()
    {
        try
        {
            _threadId = NativeMethods.GetCurrentThreadId();
            _hook = NativeMethods.SetWindowsHookExW(NativeMethods.WhMouseLl, _proc,
                NativeMethods.GetModuleHandleW(null), 0);
            _installOk = _hook != IntPtr.Zero;
            if (!_installOk)
                Logger.Log($"Mouse hook install failed (error {Marshal.GetLastWin32Error()}); mouse trigger inactive.");
        }
        catch (Exception ex)
        {
            // An unhandled exception on a background thread kills the process.
            _installOk = false;
            Logger.Log("Mouse hook thread failed to start", ex);
        }
        finally
        {
            _ready.Set(); // whatever happened, Register must not wait out its full timeout
        }
        if (!_installOk)
            return;
        try
        {
            // Bare pump: WH_MOUSE_LL callbacks arrive during GetMessage. WM_QUIT ends it.
            while (NativeMethods.GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
                NativeMethods.DispatchMessageW(ref msg);
        }
        finally
        {
            NativeMethods.UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
    }

    private void StopThread()
    {
        if (_thread is not { IsAlive: true } thread)
        {
            _thread = null;
            _threadId = 0;
            return;
        }
        // Any path that leaves a live thread MUST keep the references: clearing them would
        // let the next Register spawn a second thread beside this one and install a second
        // global hook. With _state null a parked thread's hook passes all input through.
        if (_threadId == 0)
        {
            Logger.Log("Mouse hook thread id unknown; keeping it parked.");
            return;
        }
        bool posted = NativeMethods.PostThreadMessageW(_threadId, NativeMethods.WmQuit, IntPtr.Zero, IntPtr.Zero);
        if (!posted || !thread.Join(TimeSpan.FromSeconds(1)))
        {
            Logger.Log("Mouse hook thread did not stop; keeping it parked.");
            return;
        }
        _thread = null;
        _threadId = 0;
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        // A managed exception must never unwind through user32's native hook frames; that
        // terminates the process even with UnhandledException wired up. Catch, log, pass through.
        try
        {
            if (_clearSwallow)
            {
                _clearSwallow = false;
                _swallowNextUp = false;
            }
            var state = _state;
            if (nCode >= 0 && !_suspended && state is not null)
            {
                int msg = (int)wParam;
                if (ButtonFromMessage(msg, lParam) == state.Button)
                {
                    bool isDown = msg is NativeMethods.WmXButtonDown or NativeMethods.WmMButtonDown;
                    if (isDown)
                    {
                        if (ModifiersDown(state.Modifiers))
                        {
                            _swallowNextUp = true;
                            if (!_uiDispatcher.HasShutdownStarted)
                                _uiDispatcher.BeginInvoke(() => TriggerPressed?.Invoke());
                            return new IntPtr(1);
                        }
                        // A passed-through down must never inherit a stale swallow from an up
                        // that was delivered where this hook could not see it (UAC, Win+L).
                        _swallowNextUp = false;
                    }
                    else if (_swallowNextUp)
                    {
                        // Swallowing the down but delivering the up would hand apps an orphan
                        // button-up; swallow the pair.
                        _swallowNextUp = false;
                        return new IntPtr(1);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Log("Mouse hook callback failed", ex);
        }
        return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private static MouseTriggerButton ButtonFromMessage(int msg, IntPtr lParam)
    {
        switch (msg)
        {
            case NativeMethods.WmMButtonDown:
            case NativeMethods.WmMButtonUp:
                return MouseTriggerButton.Middle;
            case NativeMethods.WmXButtonDown:
            case NativeMethods.WmXButtonUp:
                // MSLLHOOKSTRUCT.mouseData high word; a direct read keeps the callback cheap.
                int mouseData = Marshal.ReadInt32(lParam, 8);
                return (mouseData >> 16) switch
                {
                    1 => MouseTriggerButton.XButton1,
                    2 => MouseTriggerButton.XButton2,
                    _ => MouseTriggerButton.None, // out-of-spec driver data must not alias to a trigger
                };
            default:
                return MouseTriggerButton.None;
        }
    }

    private static bool ModifiersDown(uint required)
    {
        // Required modifiers must be held; extra held modifiers are ignored.
        if ((required & HotkeyDescriptor.ModControl) != 0 && !KeyDown(NativeMethods.VkControl)) return false;
        if ((required & HotkeyDescriptor.ModShift) != 0 && !KeyDown(NativeMethods.VkShift)) return false;
        if ((required & HotkeyDescriptor.ModAlt) != 0 && !KeyDown(NativeMethods.VkMenu)) return false;
        if ((required & HotkeyDescriptor.ModWin) != 0
            && !KeyDown(NativeMethods.VkLWin) && !KeyDown(NativeMethods.VkRWin)) return false;
        return true;
    }

    private static bool KeyDown(int vk) => NativeMethods.GetAsyncKeyState(vk) < 0;

    public void Dispose()
    {
        _state = null; // the proc no-ops even if a callback is already in flight
        StopThread();
        // _ready is deliberately not disposed: a parked hook thread that stops late would
        // call Set() on it, and Set() on a disposed event kills the process.
    }
}
