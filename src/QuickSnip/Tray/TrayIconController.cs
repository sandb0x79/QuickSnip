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
    private readonly Icon _normalIcon = IconFactory.Create(Color.FromArgb(45, 125, 255));
    private readonly Icon _warnIcon = IconFactory.Create(Color.FromArgb(217, 72, 52));
    private SettingsWindow? _settingsWindow;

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
        menu.Items.Add(new ToolStripMenuItem("Capture now", null,
            (_, _) => _controller.StartCaptureAfterMenuCloses()));
        menu.Items.Add(new ToolStripSeparator());
        _recentRoot = new ToolStripMenuItem("Recent captures");
        menu.Items.Add(_recentRoot);
        menu.Items.Add(new ToolStripMenuItem("Open screenshots folder", null, (_, _) => OpenFolder()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Settings...", null, (_, _) => OpenSettings()));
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

        _history.Changed += RefreshRecent;
        _controller.CaptureWarning += ShowWarning;
        RefreshRecent();
    }

    public void SetHotkeyState(bool registered, string? detail = null)
    {
        _icon.Icon = registered ? _normalIcon : _warnIcon;
        _icon.Text = registered ? $"QuickSnip ({_settings.HotkeyDisplay})" : "QuickSnip - hotkey not active";
        if (!registered)
            ShowWarning(detail
                ?? $"Could not register {_settings.HotkeyDisplay}. Open Settings to pick another hotkey.");
    }

    public void ShowWarning(string message) =>
        _icon.ShowBalloonTip(4000, "QuickSnip", message, ToolTipIcon.Warning);

    private void RefreshRecent()
    {
        var old = _recentRoot.DropDownItems.Cast<ToolStripItem>().ToList();
        _recentRoot.DropDownItems.Clear();
        foreach (var item in old)
        {
            item.Image?.Dispose();
            item.Dispose();
        }

        if (_history.Paths.Count == 0)
        {
            _recentRoot.DropDownItems.Add(new ToolStripMenuItem("(no captures yet)") { Enabled = false });
            return;
        }
        foreach (var path in _history.Paths)
        {
            var item = new ToolStripMenuItem(Path.GetFileNameWithoutExtension(path))
            {
                Image = TryThumbnail(path),
            };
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
            if (!ClipboardWriter.TrySet(bmp, path))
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
        if (_settingsWindow is { IsLoaded: true })
        {
            _settingsWindow.Activate();
            return;
        }
        _settingsWindow = new SettingsWindow(_settings, _hotkeys, _mouseTrigger, this);
        _settingsWindow.Show();
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _normalIcon.Dispose();
        _warnIcon.Dispose();
    }
}
