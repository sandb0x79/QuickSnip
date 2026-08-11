# QuickSnip design

2026-08-11. Validated in conversation with Gregg; this document is the source of truth for v1.

## What it is

A Windows native screenshot tray app that replaces the Snipping Tool for the specific job of getting screenshots into LLM harnesses (Claude Code desktop app, the VS Code extension, browser LLM chats) with as little friction as possible. Capture with one keystroke, optionally redact, and the result is instantly paste-ready everywhere: image for image-aware apps, file path for terminals, real file for Explorer and email.

## v1 scope

In: region capture, redact-only editing, configurable global hotkey (default PrintScreen), auto-save PNG, multi-format clipboard, tray icon with last-5 history, settings window, launch at startup.

Out (explicitly deferred): window capture, full-monitor capture, scrolling capture, arrows and highlights, OCR, history viewer, cloud upload, update checker, installer.

## Decisions made during design

- Primary paste targets are the Claude desktop app, VS Code, and browser LLM chats, so the bitmap clipboard format is the priority; the file path as text is the backup flow for terminals.
- Region capture only in v1.
- Redaction ships in v1, but redact-only: black boxes, no other annotation.
- Hotkey is configurable from day one, defaulting to PrintScreen.
- Name: QuickSnip.

## Project shape

New top-level folder `Projects/QuickSnip/`, its own git repo. Single WPF project on `net10.0-windows` (same toolchain as QBJ Tools), one solution.

```
QuickSnip/
  QuickSnip.sln
  src/QuickSnip/            # the WPF tray app
    Core/                   # pure logic: image composition, filenames, settings model
    Capture/                # screen grab, overlay windows, redaction interaction
    Tray/                   # tray icon, menu, settings window
    Interop/                # RegisterHotKey and clipboard Win32 wrappers
  tests/QuickSnip.Core.Tests/   # console harness, QBJ Tools style
  docs/plans/               # this document
```

No separate Domain library; the app is too small to earn the split. Anything with actual logic (crop math, redaction burn-in, filename generation, settings serialization) lives in `Core/` as plain classes with no WPF types in their signatures, so it stays testable and the WPF layer stays thin.

Runtime pieces:

- **App lifetime:** no main window. Start, put an icon in the tray, register the hotkey on a hidden message-only window, wait. Single instance via named mutex; a second launch shows a "already running" message and exits. (Amended at implementation: the design originally said the second instance pings the first; a message box is simpler and enough.)
- **Tray:** WinForms `NotifyIcon` hosted in the WPF app, not hand-rolled `Shell_NotifyIcon`. (Amended at implementation: the design originally named `H.NotifyIcon.Wpf`, but WinForms is already referenced for `Screen` and `System.Drawing`, so the built-in NotifyIcon gets the same result with zero NuGet dependencies.) Menu: Capture now, last 5 captures (thumbnail + timestamp, click re-copies), Open screenshots folder, Settings, Exit.
- **Settings:** JSON at `%APPDATA%\QuickSnip\settings.json`, loaded at startup, written on change. Holds hotkey, save folder, launch-at-startup.
- **DPI:** app manifest declares PerMonitorV2 awareness. Non-negotiable for correct captures on mixed-DPI multi-monitor setups; this is the most common bug in home-built screenshot tools.

## Capture flow

1. **Freeze.** On hotkey, immediately grab every monitor with `Graphics.CopyFromScreen`, one bitmap per screen. Everything after works on frozen pixels, so tooltips and menus cannot vanish mid-selection.
2. **Overlay.** One borderless topmost full-screen window per monitor, each showing its frozen bitmap dimmed to about 60% with a crosshair cursor. Dragging draws the selection rect, rendered at full brightness inside so you see exactly what you get. Live pixel dimensions in a badge by the cursor. Esc cancels the whole capture with no side effects. Selection is per-monitor: the monitor where the drag starts claims the capture and the other overlays close (a cross-monitor selection would need bitmap stitching; deferred with the rest of the v2 ideas).
3. **Redact (optional).** After mouse-up the selection locks and the overlay enters redact mode: drags inside the selection draw solid black rectangles, Ctrl+Z removes the last, Esc still cancels everything. Enter, or a small check button at the selection corner, commits. The no-redaction fast path is mouse-up then Enter.
4. **Commit.** Core crops the frozen bitmap, burns the black boxes in (real pixel overwrite, nothing recoverable from the file), saves a PNG named like `QuickSnip 2026-08-11 14.32.05.png`. Default folder `Pictures\QuickSnip`, configurable.
5. **Clipboard.** One `DataObject` carrying three formats at once: DIB bitmap (Claude desktop, VS Code, browsers), the saved file's full path as plain text (terminals), and `CF_HDROP` with the file itself (Explorer, email attach). The paste target picks the format it understands.

No toast, no sound.

## Hotkey, settings, startup

- **Registration:** `RegisterHotKey` via a hidden `HwndSource` hook, at startup and on settings change. If another app owns the combo, the tray icon flips to a warning state and the settings window names the failed combo. Never fail silently.
- **PrintScreen takeover:** if Windows has "use the Print screen key to open screen capture" enabled (registry value under `HKCU\Control Panel\Keyboard`), settings shows a one-click fix with a plain-English note. Never flip the value without an explicit click.
- **Settings window:** one small WPF window. Hotkey capture box (press the combo, VS Code style, conflicts surface immediately by attempting registration on the spot), save-folder picker with filename-pattern preview, launch-at-startup checkbox implemented as an `HKCU\...\Run` value.

## Failure handling

Rule: a failed capture must never eat the keystroke silently and never crash the tray app. The hotkey handler wraps the whole flow in try/catch; on failure the tray balloons a one-line error and the app keeps running.

Handled explicitly:

- Save folder missing or unwritable: recreate; if that fails, fall back to `%TEMP%\QuickSnip` with a balloon.
- Clipboard locked by another process: retry about 5 times over 500ms, then give up with a balloon; the PNG is on disk either way.
- Monitor layout changed between freeze and commit: abort that capture cleanly.
- Unhandled exceptions: log to `%APPDATA%\QuickSnip\quicksnip.log` before dying.

## Testing

`Core/` gets a console harness at `tests/QuickSnip.Core.Tests/` (QBJ Tools pattern: `dotnet run` prints pass/fail, no framework). Covers crop rect math including negative-direction drags, redaction burn-in, filename generation, settings round-trip.

Overlay, hotkey, and clipboard layers are manual-test only, with a README checklist: mixed-DPI dual monitors, monitor asleep, RDP session, and the paste-target matrix (Claude desktop, VS Code, browser, Explorer, terminal).

## Build and run

```
cd QuickSnip
dotnet build
dotnet run --project src/QuickSnip
```

Distribution later is `dotnet publish` to a single self-contained exe. No installer in v1.

## Roadmap after v1

Window capture, full-monitor capture, arrows and highlights, OCR via Windows.Media.Ocr, proper history viewer.
