using Microsoft.Win32;
using QuickSnip.Core;

namespace QuickSnip.Interop;

/// <summary>
/// Windows' "use the Print screen key to open screen capture" toggle, which routes PrtScn
/// to Snipping Tool and blocks our registration. We only ever change it on an explicit click.
/// </summary>
public static class PrintScreenSetting
{
    private const string KeyPath = @"Control Panel\Keyboard";
    private const string ValueName = "PrintScreenKeyForSnippingEnabled";

    /// <summary>Missing value means the Windows 11 default, which is enabled.</summary>
    public static bool IsSnippingToolBoundToPrintScreen()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
            var value = key?.GetValue(ValueName);
            return value is not int i || i != 0;
        }
        catch (Exception ex)
        {
            Logger.Log("PrintScreenSetting read failed", ex);
            return false;
        }
    }

    /// <summary>Frees PrtScn for QuickSnip. Caller is responsible for having asked the user first.</summary>
    public static void ReleasePrintScreen()
    {
        using var key = Registry.CurrentUser.CreateSubKey(KeyPath);
        key.SetValue(ValueName, 0, RegistryValueKind.DWord);
        Logger.Log("Set PrintScreenKeyForSnippingEnabled=0 at user request.");
    }
}
