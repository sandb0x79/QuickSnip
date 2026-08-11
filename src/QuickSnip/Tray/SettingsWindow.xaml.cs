using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using QuickSnip.Core;
using QuickSnip.Interop;

namespace QuickSnip.Tray;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly HotkeyManager _hotkeys;
    private readonly TrayIconController _tray;
    private readonly bool _initializing = true;

    public SettingsWindow(AppSettings settings, HotkeyManager hotkeys, TrayIconController tray)
    {
        _settings = settings;
        _hotkeys = hotkeys;
        _tray = tray;
        InitializeComponent();
        HotkeyBox.Text = settings.HotkeyDisplay;
        FolderBox.Text = settings.ResolveSaveFolder();
        FileNamePreview.Text = $"Files: {FileNaming.BaseName(DateTime.Now)}.png";
        StartupCheck.IsChecked = settings.LaunchAtStartup;
        UpdatePrintScreenPanel();
        _initializing = false;
    }

    private void HotkeyBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.Escape or Key.Tab)
            return; // leave window navigation alone
        e.Handled = true;
        TryApplyHotkey(key);
    }

    // PrintScreen is special: it raises KeyUp only, never KeyDown.
    private void HotkeyBox_PreviewKeyUp(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Snapshot)
        {
            e.Handled = true;
            TryApplyHotkey(key);
        }
    }

    private void TryApplyHotkey(Key key)
    {
        if (key is Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
            return; // a bare modifier is not a hotkey; wait for the full combo

        uint mods = 0;
        var m = Keyboard.Modifiers;
        if (m.HasFlag(ModifierKeys.Control)) mods |= HotkeyDescriptor.ModControl;
        if (m.HasFlag(ModifierKeys.Shift)) mods |= HotkeyDescriptor.ModShift;
        if (m.HasFlag(ModifierKeys.Alt)) mods |= HotkeyDescriptor.ModAlt;
        if (m.HasFlag(ModifierKeys.Windows)) mods |= HotkeyDescriptor.ModWin;

        // An unmodified ordinary key (say, "a") would be swallowed globally in every app
        // and persisted; only keys that are safe standalone may go modifier-free.
        bool standalone = key is Key.Snapshot or Key.Pause or (>= Key.F13 and <= Key.F24);
        if (mods == 0 && !standalone)
        {
            HotkeyError.Text = "Add a modifier (Ctrl, Shift, Alt) for ordinary keys; a bare key would stop working in every app.";
            HotkeyError.Visibility = Visibility.Visible;
            return;
        }

        uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        string keyName = key == Key.Snapshot ? "PrintScreen" : key.ToString();
        var candidate = new HotkeyDescriptor(mods, vk, HotkeyDescriptor.BuildDisplay(mods, keyName));

        if (_hotkeys.Register(candidate))
        {
            _settings.Hotkey = candidate;
            SettingsStore.Save(_settings);
            HotkeyBox.Text = candidate.Display;
            HotkeyError.Visibility = Visibility.Collapsed;
            // RegisterHotKey can report success for PrintScreen while the shell still
            // intercepts the key for Snipping Tool, so check the Windows setting too.
            bool shadowed = candidate.IsPrintScreen && PrintScreenSetting.IsSnippingToolBoundToPrintScreen();
            if (shadowed)
                _tray.SetHotkeyState(false,
                    "Windows is routing PrintScreen to Snipping Tool; use the Settings button to free it up.");
            else
                _tray.SetHotkeyState(true);
        }
        else
        {
            HotkeyError.Text =
                $"Could not register {candidate.Display}; another app owns it. Keeping {_settings.HotkeyDisplay}.";
            HotkeyError.Visibility = Visibility.Visible;
            bool restored = _hotkeys.Register(_settings.Hotkey);
            _tray.SetHotkeyState(restored);
        }
        UpdatePrintScreenPanel();
    }

    private void ReleasePrtScnButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            PrintScreenSetting.ReleasePrintScreen();
            bool ok = _hotkeys.Register(_settings.Hotkey);
            _tray.SetHotkeyState(ok);
            MessageBox.Show(this, ok
                ? "Done. If PrintScreen still opens Snipping Tool, sign out and back in once; Windows can hold onto the key until then."
                : "The Windows setting was changed, but PrintScreen still could not be registered. Signing out and back in usually releases it.",
                "QuickSnip");
            UpdatePrintScreenPanel();
        }
        catch (Exception ex)
        {
            Logger.Log("ReleasePrintScreen failed", ex);
            MessageBox.Show(this, $"Could not change the Windows setting: {ex.Message}", "QuickSnip");
        }
    }

    private void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { InitialDirectory = _settings.ResolveSaveFolder() };
        if (dialog.ShowDialog(this) == true)
        {
            FolderBox.Text = dialog.FolderName;
            ApplyFolder();
        }
    }

    private void FolderBox_LostFocus(object sender, RoutedEventArgs e) => ApplyFolder();

    private void ApplyFolder()
    {
        if (_initializing)
            return;
        string text = FolderBox.Text.Trim();
        // The box shows the RESOLVED default; don't let an untouched LostFocus pin that
        // path into settings, or "follow Pictures" silently becomes a hard-coded folder.
        if (_settings.SaveFolder.Length == 0 && text == _settings.ResolveSaveFolder())
            return;
        _settings.SaveFolder = text;
        SettingsStore.Save(_settings);
    }

    private bool _revertingStartupCheck;

    private void StartupCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializing || _revertingStartupCheck)
            return;
        bool enabled = StartupCheck.IsChecked == true;
        try
        {
            StartupRegistrar.SetEnabled(enabled);
            _settings.LaunchAtStartup = enabled;
            SettingsStore.Save(_settings);
        }
        catch (Exception ex)
        {
            // Guarded revert: assigning IsChecked re-raises this handler, and if the
            // registry write fails both ways the two handlers would recurse unbounded.
            _revertingStartupCheck = true;
            StartupCheck.IsChecked = !enabled;
            _revertingStartupCheck = false;
            MessageBox.Show(this, $"Could not update the startup entry: {ex.Message}", "QuickSnip");
        }
    }

    private void UpdatePrintScreenPanel()
    {
        bool show = _settings.Hotkey.IsPrintScreen && PrintScreenSetting.IsSnippingToolBoundToPrintScreen();
        PrintScreenPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
