using System.Windows;
using System.Windows.Interop;
using QuickSnip.Core;

namespace QuickSnip.Interop;

/// <summary>
/// Registers one global hotkey against a hidden window and raises HotkeyPressed on WM_HOTKEY.
/// Registration failures are reported, never silent.
/// </summary>
public sealed class HotkeyManager : IDisposable
{
    private const int HotkeyId = 1;

    private readonly Window _messageWindow;
    private readonly IntPtr _hwnd;
    private bool _registered;

    public event Action? HotkeyPressed;

    public HotkeyManager()
    {
        // A hidden WPF window whose handle exists without ever being shown.
        _messageWindow = new Window
        {
            Width = 0,
            Height = 0,
            WindowStyle = WindowStyle.None,
            ShowInTaskbar = false,
            ShowActivated = false,
            Visibility = Visibility.Hidden,
        };
        var helper = new WindowInteropHelper(_messageWindow);
        _hwnd = helper.EnsureHandle();
        HwndSource.FromHwnd(_hwnd)!.AddHook(WndProc);
    }

    /// <summary>Swaps the registration to the given hotkey. Returns false (and stays unregistered) on failure.</summary>
    public bool Register(HotkeyDescriptor hotkey)
    {
        Unregister();
        _registered = NativeMethods.RegisterHotKey(
            _hwnd, HotkeyId, hotkey.Modifiers | NativeMethods.ModNoRepeat, hotkey.VirtualKey);
        if (!_registered)
            Logger.Log($"RegisterHotKey failed for {hotkey.Display}; combo likely owned by another app.");
        return _registered;
    }

    public void Unregister()
    {
        if (_registered)
        {
            NativeMethods.UnregisterHotKey(_hwnd, HotkeyId);
            _registered = false;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            HotkeyPressed?.Invoke();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        _messageWindow.Close();
    }
}
