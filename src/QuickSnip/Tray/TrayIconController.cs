using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using QuickSnip.Capture;
using QuickSnip.Core;
using QuickSnip.Interop;

namespace QuickSnip.Tray;

/// <summary>The tray icon, its menu, and balloons. WinForms NotifyIcon inside the WPF app.</summary>
public sealed class TrayIconController : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _recentRoot;
    private readonly AppSettings _settings;
    private readonly CaptureHistory _history;
    private readonly CaptureController _controller;
    private readonly HotkeyManager _hotkeys;
    private readonly MouseTriggerHook _mouseTrigger;
    private readonly Icon _normalIcon = IconFactory.Create(warning: false);
    private readonly Icon _warnIcon = IconFactory.Create(warning: true);
    private SettingsWindow? _settingsWindow;
    private readonly Dictionary<string, Image?> _thumbs = new();
    private readonly ToolStripMenuItem _updateItem;
    private readonly System.Windows.Threading.DispatcherTimer _updateTimer;
    private bool _checkingForUpdates;
    // NotifyIcon raises BalloonTipClicked for whichever balloon is showing; only the
    // update balloon should open the releases page.
    private bool _balloonOpensReleases;

    public TrayIconController(AppSettings settings, CaptureHistory history,
                              CaptureController controller, HotkeyManager hotkeys,
                              MouseTriggerHook mouseTrigger)
    {
        _settings = settings;
        _history = history;
        _controller = controller;
        _hotkeys = hotkeys;
        _mouseTrigger = mouseTrigger;

        var menu = new ContextMenuStrip();
        _updateItem = new ToolStripMenuItem("Update available", null, (_, _) => OpenReleasesPage())
        {
            Visible = false,
        };
        menu.Items.Add(_updateItem);
        menu.Items.Add(new ToolStripMenuItem("Capture now", null,
            (_, _) => _controller.StartCaptureAfterMenuCloses()));
        var delayed = new ToolStripMenuItem("Delayed capture");
        foreach (int seconds in CaptureController.DelayOptionsSeconds)
        {
            int s = seconds;
            delayed.DropDownItems.Add(new ToolStripMenuItem($"In {s} seconds", null,
                (_, _) => _controller.StartCaptureAfterDelay(TimeSpan.FromSeconds(s))));
        }
        menu.Items.Add(delayed);
        menu.Items.Add(new ToolStripSeparator());
        _recentRoot = new ToolStripMenuItem("Recent captures");
        menu.Items.Add(_recentRoot);
        menu.Items.Add(new ToolStripMenuItem("Open screenshots folder", null, (_, _) => OpenFolder()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Settings...", null, (_, _) => OpenSettings()));
        menu.Items.Add(new ToolStripMenuItem(
            $"Check for updates ({UpdateCheck.Display(UpdateCheck.CurrentVersion)})", null,
            async (_, _) => await CheckForUpdatesAsync(manual: true)));
        menu.Items.Add(new ToolStripMenuItem("Exit", null,
            (_, _) => System.Windows.Application.Current.Shutdown()));

        _icon = new NotifyIcon
        {
            Icon = _normalIcon,
            Text = "QuickSnip",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _icon.DoubleClick += (_, _) => _controller.StartCapture();
        _icon.BalloonTipClicked += (_, _) =>
        {
            if (_balloonOpensReleases)
                OpenReleasesPage();
        };
        _icon.BalloonTipClosed += (_, _) => _balloonOpensReleases = false;

        // First check shortly after start (not during logon churn), then daily. Each tick
        // re-reads the setting, so turning it off in Settings takes effect without a restart.
        _updateTimer = new System.Windows.Threading.DispatcherTimer { Interval = UpdateCheck.FirstCheckDelay };
        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer.Interval = UpdateCheck.CheckInterval;
            if (_settings.CheckForUpdates)
                await CheckForUpdatesAsync(manual: false);
        };

        _history.Changed += RefreshRecent;
        _controller.CaptureWarning += ShowWarning;
        RefreshRecent();
    }

    public void SetHotkeyState(bool registered, string? detail = null)
    {
        _icon.Icon = registered ? _normalIcon : _warnIcon;
        _icon.Text = registered ? $"QuickSnip ({_settings.Hotkey.Display})" : "QuickSnip - hotkey not active";
        if (!registered)
            ShowWarning(detail
                ?? $"Could not register {_settings.Hotkey.Display}. Open Settings to pick another hotkey.");
    }

    public void ShowWarning(string message)
    {
        _balloonOpensReleases = false;
        _icon.ShowBalloonTip(4000, "QuickSnip", message, ToolTipIcon.Warning);
    }

    private void ShowInfo(string message, bool opensReleases = false)
    {
        _balloonOpensReleases = opensReleases;
        _icon.ShowBalloonTip(6000, "QuickSnip", message, ToolTipIcon.Info);
    }

    /// <summary>The one place settings are persisted from the UI, so a failed write is never silent.</summary>
    public void SaveSettings()
    {
        if (!SettingsStore.Save(_settings))
            ShowWarning("Could not save settings; the change lasts until QuickSnip exits. Details are in quicksnip.log.");
    }

    public void StartUpdateChecks() => _updateTimer.Start();

    /// <summary>
    /// Automatic checks are silent unless a version is new to this user; a manual check
    /// always reports its result. Never throws: the menu and timer call it fire-and-forget.
    /// </summary>
    private async Task CheckForUpdatesAsync(bool manual)
    {
        if (_checkingForUpdates)
        {
            if (manual)
                ShowInfo("Already checking for updates.");
            return;
        }
        _checkingForUpdates = true;
        try
        {
            var current = UpdateCheck.CurrentVersion;
            var latest = await UpdateClient.FetchLatestAsync();
            if (latest is null)
            {
                if (manual)
                    ShowWarning("Could not check for updates. Details are in quicksnip.log.");
                return;
            }

            if (!UpdateCheck.IsNewer(latest, current))
            {
                _updateItem.Visible = false;
                if (manual)
                    ShowInfo($"QuickSnip {UpdateCheck.Display(current)} is up to date.");
                return;
            }

            string shown = UpdateCheck.Display(latest);
            _updateItem.Text = $"Update available: {shown}...";
            _updateItem.Visible = true;
            if (manual || UpdateCheck.ShouldNotify(latest, current, _settings.LastNotifiedUpdate))
            {
                ShowInfo($"QuickSnip {shown} is available (you have {UpdateCheck.Display(current)}). "
                    + "Click here to open the download page.", opensReleases: true);
                if (_settings.LastNotifiedUpdate != shown)
                {
                    _settings.LastNotifiedUpdate = shown;
                    SaveSettings();
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Log("Update check handling failed", ex);
        }
        finally
        {
            _checkingForUpdates = false;
        }
    }

    private void OpenReleasesPage()
    {
        try
        {
            // A fixed https URL, shell-opened in the default browser.
            Process.Start(new ProcessStartInfo(UpdateCheck.ReleasesPage) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Logger.Log("Open releases page failed", ex);
        }
    }

    private void RefreshRecent()
    {
        var old = _recentRoot.DropDownItems.Cast<ToolStripItem>().ToList();
        _recentRoot.DropDownItems.Clear();
        foreach (var item in old)
        {
            item.Image = null; // owned by the cache below
            item.Dispose();
        }
        // Thumbnails are cached by path: only new captures are decoded; evicted ones are disposed.
        foreach (var gone in _thumbs.Keys.Except(_history.Paths).ToList())
        {
            _thumbs[gone]?.Dispose();
            _thumbs.Remove(gone);
        }

        if (_history.Paths.Count == 0)
        {
            _recentRoot.DropDownItems.Add(new ToolStripMenuItem("(no captures yet)") { Enabled = false });
            return;
        }
        foreach (var path in _history.Paths)
        {
            if (!_thumbs.TryGetValue(path, out var thumb) && (thumb = TryThumbnail(path)) is not null)
                _thumbs[path] = thumb; // a failed decode is not cached, so it is retried
            var item = new ToolStripMenuItem(Path.GetFileNameWithoutExtension(path)) { Image = thumb };
            string captured = path;
            item.Click += (_, _) => ReCopy(captured);
            _recentRoot.DropDownItems.Add(item);
        }
    }

    private static Image? TryThumbnail(string path)
    {
        try
        {
            using var img = Image.FromFile(path);
            return new Bitmap(img, new Size(16, 16));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Rebuilds the full clipboard payload (image + path + file drop) from a capture on disk.</summary>
    private void ReCopy(string path)
    {
        try
        {
            using var img = Image.FromFile(path);
            using var bmp = new Bitmap(img);
            if (!ClipboardWriter.TrySet(bmp, path, _settings.PathStyle))
                ShowWarning("Clipboard was busy; try again.");
        }
        catch (Exception ex)
        {
            Logger.Log("Re-copy failed", ex);
            ShowWarning($"Could not reload {Path.GetFileName(path)}; it may have been moved or deleted.");
        }
    }

    private void OpenFolder()
    {
        try
        {
            string folder = _settings.ResolveSaveFolder();
            Directory.CreateDirectory(folder);
            // Shell-open the folder itself. Never launch a bare "explorer.exe": ShellExecute
            // resolves unqualified names through the process working directory first, which
            // makes a planted exe beside QuickSnip.exe a code-execution vector.
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Logger.Log("Open folder failed", ex);
        }
    }

    private void OpenSettings()
    {
        // IsLoaded is false between construction and Loaded, so a fast second click would open a twin.
        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();
            return;
        }
        _settingsWindow = new SettingsWindow(_settings, _hotkeys, _mouseTrigger, this);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
    }

    public void Dispose()
    {
        _updateTimer.Stop();
        _icon.Visible = false;
        _icon.Dispose();
        _normalIcon.Dispose();
        _warnIcon.Dispose();
    }
}
