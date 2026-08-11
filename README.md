# QuickSnip

A Windows tray app that replaces the Snipping Tool for one job: getting screenshots into LLM harnesses (Claude Code, the VS Code extension, browser LLM chats) with as little friction as possible.

Press the hotkey, drag a region, optionally drag black boxes over anything sensitive, press Enter. The capture is saved to disk and lands on the clipboard in three formats at once:

- **Bitmap** for image-aware paste targets (Claude desktop app, VS Code, browsers)
- **File path as text** (quoted if it contains spaces) for terminals
- **File drop** for Explorer and email attachments

The paste target picks whichever format it understands. One capture, paste anywhere.

## Build and run

```
dotnet build
dotnet run --project src/QuickSnip
```

Core logic tests (console harness, no framework):

```
dotnet run --project tests/QuickSnip.Core.Tests
```

## Distribution

Single self-contained exe (about 72 MB, no .NET install required):

```
dotnet publish src/QuickSnip -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

Copy `src/QuickSnip/bin/Release/net10.0-windows/win-x64/publish/QuickSnip.exe` to a stable location (e.g. `%LOCALAPPDATA%\Programs\QuickSnip`) and run it from there; running it from the publish folder locks the exe and breaks the next publish.

## Usage

| Action | Input |
|---|---|
| Start a capture | Hotkey (default PrintScreen), a mouse trigger if configured (side or middle button, optional modifiers; set in Settings), tray double-click, or tray menu "Capture now" |
| Select region | Drag on the dimmed overlay |
| Redact | After releasing the drag, drag black boxes inside the selection |
| Undo last redaction | Ctrl+Z |
| Commit (save + clipboard) | Enter, or click the ✓ button |
| Cancel | Esc at any point |
| Re-copy an earlier capture | Tray menu, Recent captures |

Captures save to `Pictures\QuickSnip` as `QuickSnip 2026-08-11 14.32.05.png` (configurable in Settings). Selection is per-monitor: the monitor where the drag starts owns the capture.

A configured mouse trigger is swallowed system-wide while QuickSnip runs (the button stops doing its normal job in other apps), so bare side buttons are allowed but the middle button requires a modifier. Clear it in Settings to give the button back.

If Windows is routing PrintScreen to its own Snipping Tool, the tray icon shows a warning state and Settings offers a one-click "Free up PrintScreen" fix (it sets `PrintScreenKeyForSnippingEnabled=0` under `HKCU\Control Panel\Keyboard`; reversible in Windows Settings > Accessibility > Keyboard).

Settings live at `%APPDATA%\QuickSnip\settings.json`; errors log to `%APPDATA%\QuickSnip\quicksnip.log`.

## Manual test checklist

The overlay, hotkey, and clipboard layers are manual-test only. Before trusting a change, walk through:

- [ ] Capture on each monitor of a mixed-DPI dual-monitor setup; verify the saved PNG is pixel-exact (no offset, no scaling blur)
- [ ] Drag in all four directions; selection normalizes correctly
- [ ] Click without dragging: capture cancels, nothing saved
- [ ] Esc during selection, during redaction, and before any drag: no file, no clipboard change
- [ ] Redact two boxes, Ctrl+Z one, commit; saved PNG shows exactly one black box
- [ ] Paste into: Claude desktop app (image), VS Code (image), a browser chat (image), Windows Terminal (quoted path), Explorer (file)
- [ ] Capture twice in the same second; second file gets " (2)"
- [ ] Point save folder at a read-only location; capture falls back to `%TEMP%\QuickSnip` with a balloon
- [ ] Change hotkey to a combo owned by another app; error shows, old hotkey still works
- [ ] Unplug or sleep a monitor mid-selection; overlay cancels cleanly
- [ ] Launch a second instance; it exits with a message, first instance unaffected

## Known limitations (v1)

- Region capture only; no window or full-monitor modes yet
- Selection cannot span monitors
- GDI capture washes out HDR content (SDR-tone-mapped capture needs Windows.Graphics.Capture, on the roadmap)
- Redaction only; no arrows, text, or highlights
- Untested inside an RDP session (capturing an RDP client window from the local machine is an ordinary capture and works normally)

## Layout

```
src/QuickSnip/
  Core/       pure logic: crop math, redaction burn-in, filenames, settings (harness-tested)
  Capture/    screen freeze, per-monitor overlay windows, capture orchestration
  Tray/       tray icon, menu, settings window
  Interop/    RegisterHotKey, clipboard, Run key, PrintScreen registry setting
tests/QuickSnip.Core.Tests/   console harness: dotnet run prints pass/fail
docs/plans/                   design docs
```
