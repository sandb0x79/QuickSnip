using System.Windows;
using System.Windows.Threading;
using QuickSnip.Capture;
using QuickSnip.Core;
using QuickSnip.Interop;
using QuickSnip.Tray;

namespace QuickSnip;

public partial class App : Application
{
    private Mutex? _mutex;
    private bool _ownsMutex;
    private HotkeyManager? _hotkeys;
    private MouseTriggerHook? _mouseTrigger;
    private TrayIconController? _tray;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(initiallyOwned: true, @"Local\QuickSnipSingleInstance", out _ownsMutex);
        if (!_ownsMutex)
        {
            MessageBox.Show("QuickSnip is already running. Look for its icon in the system tray.",
                "QuickSnip");
            Shutdown();
            return;
        }

        try
        {
            Initialize();
        }
        catch (Exception ex)
        {
            // Without this the process lives on with no tray icon, holding the mutex, so every
            // later launch reports "already running". OnExit releases the mutex.
            Logger.Log("Startup failed", ex);
            MessageBox.Show($"QuickSnip could not start: {ex.Message}", "QuickSnip");
            Shutdown(1);
        }
    }

    private void Initialize()
    {
        DispatcherUnhandledException += OnDispatcherException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Logger.Log($"Fatal (terminating={args.IsTerminating})", args.ExceptionObject as Exception
                ?? new Exception(args.ExceptionObject?.ToString() ?? "unknown"));
        TaskScheduler.UnobservedTaskException += (_, args) =>
            Logger.Log("Unobserved task exception", args.Exception);
        SessionEnding += (_, args) =>
            Logger.Log($"Windows session ending ({args.ReasonSessionEnding}).");

        Logger.Log($"QuickSnip starting (pid {Environment.ProcessId}, {Environment.ProcessPath}).");
        string? uncleanPrevious = RunMarker.Begin(RunMarker.DefaultPath,
            Environment.ProcessId, DateTime.Now, Environment.ProcessPath);
        if (uncleanPrevious is not null)
            Logger.Log($"Previous run ended without a clean exit: {uncleanPrevious}. "
                + "It was killed, crashed in native code, or the PC lost power.");
        var settings = SettingsStore.Load();
        var history = new CaptureHistory();
        var controller = new CaptureController(settings, history);
        _hotkeys = new HotkeyManager();
        _hotkeys.HotkeyPressed += controller.StartCapture;
        bool registered = _hotkeys.Register(settings.Hotkey);
        _mouseTrigger = new MouseTriggerHook();
        _mouseTrigger.TriggerPressed += controller.StartCapture;
        _tray = new TrayIconController(settings, history, controller, _hotkeys, _mouseTrigger);
        _tray.StartUpdateChecks();

        // The Run key is the source of truth for launch-at-startup; mirror it into settings
        // so the Settings toggle shows what Windows will actually do at logon.
        bool startupOn = false;
        try
        {
            startupOn = StartupRegistrar.IsEnabled();
            if (settings.LaunchAtStartup != startupOn)
            {
                settings.LaunchAtStartup = startupOn;
                SettingsStore.Save(settings);
            }
        }
        catch (Exception ex) { Logger.Log("Startup setting sync failed", ex); }

        // Repoint the entry only when its exe is gone (install moved). Repointing on every
        // launch let dev builds take over the entry and start a stale exe at logon.
        try
        {
            if (startupOn && StartupEntry.ShouldRepoint(
                    StartupRegistrar.RegisteredExePath(), Environment.ProcessPath, System.IO.File.Exists))
            {
                StartupRegistrar.SetEnabled(true);
                Logger.Log($"Startup entry repointed to {Environment.ProcessPath}");
            }
        }
        catch (Exception ex) { Logger.Log("Startup entry repoint failed", ex); }

        // Checked regardless of RegisterHotKey's result: the shell intercepts PrintScreen
        // for Snipping Tool BEFORE hotkey dispatch, so registration can "succeed" while
        // the key never arrives (verified live 2026-08-11).
        bool prtScnShadowed = settings.Hotkey.IsPrintScreen
            && PrintScreenSetting.IsSnippingToolBoundToPrintScreen();
        if (prtScnShadowed)
            _tray.SetHotkeyState(false,
                "Windows is routing PrintScreen to Snipping Tool. Open Settings to free it up for QuickSnip.");
        else
            _tray.SetHotkeyState(registered);

        // After SetHotkeyState: NotifyIcon balloons replace each other, and a mouse-trigger
        // failure is the rarer, more actionable message, so it must be the survivor.
        if (!_mouseTrigger.Register(settings.MouseTrigger))
            _tray.ShowWarning("Could not activate the mouse trigger "
                + MouseTriggerDescriptor.BuildDisplay(settings.MouseTrigger.Modifiers, settings.MouseTrigger.Button)
                + ". Open Settings to reconfigure it.");
    }

    private void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Logger.Log("Unhandled UI exception", e.Exception);
        _tray?.ShowWarning("QuickSnip hit an unexpected error; details are in quicksnip.log.");
        e.Handled = true; // the tray app must survive
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // The hook goes first: it must not fire a capture into a disposed tray icon.
        _mouseTrigger?.Dispose();
        _tray?.Dispose();
        _hotkeys?.Dispose();
        if (_ownsMutex)
        {
            Logger.Log($"QuickSnip exiting cleanly (code {e.ApplicationExitCode}).");
            RunMarker.End(RunMarker.DefaultPath);
            _mutex?.ReleaseMutex();
        }
        base.OnExit(e);
    }
}
