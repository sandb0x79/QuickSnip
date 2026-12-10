using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using QuickSnip.Core;
using QuickSnip.Interop;

namespace QuickSnip.Tray;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly HotkeyManager _hotkeys;
    private readonly MouseTriggerHook _mouseTrigger;
    private readonly TrayIconController _tray;
    private readonly bool _initializing = true;

    public SettingsWindow(AppSettings settings, HotkeyManager hotkeys, MouseTriggerHook mouseTrigger,
                          TrayIconController tray)
    {
        _settings = settings;
        _hotkeys = hotkeys;
        _mouseTrigger = mouseTrigger;
        _tray = tray;
        InitializeComponent();
        ApplyContrastBrushes();
        SystemParameters.StaticPropertyChanged += SystemParameters_StaticPropertyChanged;
        Closed += (_, _) => SystemParameters.StaticPropertyChanged -= SystemParameters_StaticPropertyChanged;
        HotkeyBox.Text = settings.HotkeyDisplay;
        // Derived, not the persisted display string: a hand-edited json with a null or
        // empty MouseDisplay must not blank the box (or throw) for an active trigger.
        MouseBox.Text = settings.MouseTrigger.IsEnabled
            ? MouseTriggerDescriptor.BuildDisplay(settings.MouseModifiers, settings.MouseTrigger.Button)
            : "None";
        FolderBox.Text = settings.ResolveSaveFolder();
        FileNamePreview.Text = $"Files: {FileNaming.BaseName(DateTime.Now)}.png";
        // Read the Run key itself, not the saved flag: it is what Windows acts on at logon.
        StartupCheck.IsChecked = StartupRegistrar.IsEnabled();
        PathStyleBox.SelectedIndex = settings.PathStyle == PathStyle.Wsl ? 1 : 0;
        int cap = settings.EffectiveLongEdgeCap;
        SizeCapCheck.IsChecked = cap > 0;
        SizeCapBox.Text = (cap > 0 ? cap : AppSettings.SuggestedLongEdgeCap).ToString();
        SizeCapBox.IsEnabled = cap > 0;
        AutoRedactCheck.IsChecked = settings.AutoRedactSecrets;
        UpdateCheckBox.IsChecked = settings.CheckForUpdates;
        UpdatePrintScreenPanel();
        _initializing = false;

        // While this window is open the global trigger is paused, so re-clicking the
        // configured combo into the capture box reconfigures instead of firing a capture.
        _mouseTrigger.Suspend();
        Closed += (_, _) => _mouseTrigger.Resume();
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
            ShowError(HotkeyError, "Add a modifier (Ctrl, Shift, Alt) for ordinary keys; a bare key would stop working in every app.");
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
            ShowError(HotkeyError,
                $"Could not register {candidate.Display}; another app owns it. Keeping {_settings.HotkeyDisplay}.");
            bool restored = _hotkeys.Register(_settings.Hotkey);
            _tray.SetHotkeyState(restored);
        }
        UpdatePrintScreenPanel();
    }

    private void MouseBox_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        var button = e.ChangedButton switch
        {
            MouseButton.Middle => MouseTriggerButton.Middle,
            MouseButton.XButton1 => MouseTriggerButton.XButton1,
            MouseButton.XButton2 => MouseTriggerButton.XButton2,
            _ => MouseTriggerButton.None,
        };
        if (button == MouseTriggerButton.None)
            return; // left/right keep their normal focus role

        e.Handled = true;

        uint mods = 0;
        var m = Keyboard.Modifiers;
        if (m.HasFlag(ModifierKeys.Control)) mods |= HotkeyDescriptor.ModControl;
        if (m.HasFlag(ModifierKeys.Shift)) mods |= HotkeyDescriptor.ModShift;
        if (m.HasFlag(ModifierKeys.Alt)) mods |= HotkeyDescriptor.ModAlt;
        if (m.HasFlag(ModifierKeys.Windows)) mods |= HotkeyDescriptor.ModWin;

        // Bare middle-click is paste/close-tab/autoscroll everywhere; side buttons are the
        // feature's whole point, so those may go modifier-free at the user's choice.
        if (button == MouseTriggerButton.Middle && mods == 0)
        {
            ShowError(MouseError, "Add a modifier (Ctrl, Shift, Alt) for the middle button; bare middle-click is used for paste and tab handling in most apps.");
            return;
        }

        var candidate = new MouseTriggerDescriptor(button, mods,
            MouseTriggerDescriptor.BuildDisplay(mods, button));
        if (_mouseTrigger.Register(candidate))
        {
            _settings.MouseTrigger = candidate;
            SettingsStore.Save(_settings);
            MouseBox.Text = candidate.Display;
            MouseError.Visibility = Visibility.Collapsed;
        }
        else
        {
            ShowError(MouseError, "Could not install the mouse hook; the trigger is inactive. Details are in quicksnip.log.");
        }
    }

    private void MouseClearButton_Click(object sender, RoutedEventArgs e)
    {
        _mouseTrigger.Register(MouseTriggerDescriptor.None);
        _settings.MouseTrigger = MouseTriggerDescriptor.None;
        SettingsStore.Save(_settings);
        MouseBox.Text = "None";
        MouseError.Visibility = Visibility.Collapsed;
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

    private void PathStyleBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing)
            return;
        _settings.PathStyle = PathStyleBox.SelectedIndex == 1 ? PathStyle.Wsl : PathStyle.Windows;
        SettingsStore.Save(_settings);
    }

    private void SizeCap_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializing)
            return;
        bool on = SizeCapCheck.IsChecked == true;
        SizeCapBox.IsEnabled = on;
        int cap = 0;
        if (on)
        {
            // Unparseable or tiny input snaps to something sane and shows what was applied.
            cap = int.TryParse(SizeCapBox.Text.Trim(), out int typed) ? typed : AppSettings.SuggestedLongEdgeCap;
            cap = Math.Clamp(cap, AppSettings.MinLongEdgeCap, 20000);
            SizeCapBox.Text = cap.ToString();
        }
        _settings.MaxLongEdgePx = cap;
        SettingsStore.Save(_settings);
    }

    private void AutoRedactCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializing)
            return;
        _settings.AutoRedactSecrets = AutoRedactCheck.IsChecked == true;
        SettingsStore.Save(_settings);
    }

    private void UpdateCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_initializing)
            return;
        _settings.CheckForUpdates = UpdateCheckBox.IsChecked == true;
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
        bool wasShown = PrintScreenPanel.Visibility == Visibility.Visible;
        PrintScreenPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show && !wasShown && !_initializing)
            AnnounceLiveRegion(PrintScreenNotice);
    }

    /// <summary>Shows an inline error and tells screen readers about it; a visibility flip alone is silent.</summary>
    private void ShowError(TextBlock target, string message)
    {
        target.Text = message;
        target.Visibility = Visibility.Visible;
        AnnounceLiveRegion(target);
    }

    private void AnnounceLiveRegion(UIElement element)
    {
        // Deferred until after layout: a just-uncollapsed element has no live automation peer yet.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            var peer = UIElementAutomationPeer.FromElement(element)
                       ?? UIElementAutomationPeer.CreatePeerForElement(element);
            peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        });
    }

    private void SystemParameters_StaticPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast))
            ApplyContrastBrushes();
    }

    /// <summary>
    /// Fixed colors become unreadable under a high contrast theme, so the brush keys switch to
    /// the theme's system colors there. Errors use the hotlight color to stay distinct from text.
    /// </summary>
    private void ApplyContrastBrushes()
    {
        if (SystemParameters.HighContrast)
        {
            Resources["ErrorBrush"] = SystemColors.HotTrackBrush;
            Resources["NoticeBackgroundBrush"] = SystemColors.WindowBrush;
            Resources["NoticeBorderBrush"] = SystemColors.WindowTextBrush;
            Resources["NoticeTextBrush"] = SystemColors.WindowTextBrush;
        }
        else
        {
            Resources["ErrorBrush"] = new SolidColorBrush(Color.FromRgb(0xC0, 0x39, 0x2B));
            Resources["NoticeBackgroundBrush"] = new SolidColorBrush(Color.FromRgb(0xFF, 0xF4, 0xE5));
            Resources["NoticeBorderBrush"] = new SolidColorBrush(Color.FromRgb(0xE0, 0xA0, 0x30));
            Resources["NoticeTextBrush"] = Brushes.Black;
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
