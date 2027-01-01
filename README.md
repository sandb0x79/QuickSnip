# QuickSnip

A Windows tray app that replaces the Snipping Tool for one job: getting screenshots into LLM harnesses (Claude Code, the VS Code extension, browser LLM chats) with as little friction as possible.

Press the hotkey, drag a region, optionally drag black boxes over anything sensitive, press Enter. The capture is saved to disk and lands on the clipboard in three formats at once:

- **Bitmap** for image-aware paste targets (Claude desktop app, VS Code, browsers)
- **File path as text** (quoted if it contains spaces) for terminals
- **File drop** for Explorer and email attachments

The paste target picks whichever format it understands. One capture, paste anywhere.

## Features

- Hotkey or mouse-button capture of a region, a single window (click it), or a whole monitor (F)
- Redaction boxes, arrows, highlights and text labels, burned into the saved PNG
- Automatic secret redaction: on-device Windows OCR finds keys, tokens, passwords, emails and IP addresses and boxes them before you share
- Three-format clipboard (image, quoted path, file drop) so one capture pastes into chat apps, terminals and Explorer alike
- WSL path style for pasting into WSL shells, and an optional size cap for LLM image limits
- Recent captures in the tray menu for re-copying
- Per-monitor DPI correct on mixed-DPI multi-monitor setups
- Update check: once a day it asks GitHub for the latest release number and shows a tray balloon when there is a newer one (turn it off in Settings)
- No NuGet dependencies, no telemetry; the update check is the only network call

## Install

Requires Windows 10 version 2004 or later, 64-bit.

**With winget** (pending approval in the winget catalog): `winget install sandb0x79.QuickSnip` installs the same per-user Setup silently, with start at sign-in turned on. `winget upgrade sandb0x79.QuickSnip` updates it.

Or install by hand:

1. Download `QuickSnip-Setup.exe` from the latest release on the [Releases page](https://github.com/sandb0x79/QuickSnip/releases) and run it. No admin rights are needed, and no .NET install.
2. SmartScreen may warn the first time because the installer is not code-signed: click "More info", then "Run anyway".
3. Setup installs to `%LOCALAPPDATA%\Programs\QuickSnip`, adds a Start menu entry, sets QuickSnip to start when you sign in (untick that box if you don't want it), and starts it when you finish with "Start QuickSnip now" ticked. Uninstall it from Settings > Apps; your settings in `%APPDATA%\QuickSnip` are kept.

You can change launch-at-startup any time in the tray icon's Settings. Running a newer Setup over an existing install keeps that choice.

Manual install instead: download `QuickSnip.exe` from the same release, put it in `%LOCALAPPDATA%\Programs\QuickSnip`, run it, and turn on launch-at-startup in Settings.

QuickSnip tells you when a newer release is out: a tray balloon (once per version) and an "Update available" item at the top of the tray menu, both of which open the Releases page. "Check for updates" in the tray menu checks on demand and shows the version you have. To update, run the newer `QuickSnip-Setup.exe`; it closes the running copy, replaces it, and offers to start it again.

## Build and run

Needs the .NET 10 SDK on Windows.

```
dotnet build
dotnet run --project src/QuickSnip
```

Core logic tests (console harness, no framework; exits non-zero on any failure):

```
dotnet run --project tests/QuickSnip.Core.Tests
```

GitHub Actions runs the build and the harness on every push and pull request (`.github/workflows/build.yml`).

## Releasing

Push a version tag and GitHub Actions publishes the single-file exe, builds `QuickSnip-Setup.exe` from `installer/QuickSnip.iss` (Inno Setup 6), and attaches both to a new release (`.github/workflows/release.yml`):

```
git tag v2.1.0
git push origin v2.1.0
```

To build the same exe locally (about 78 MB):

```
dotnet publish src/QuickSnip -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

The exe lands in `src/QuickSnip/bin/Release/net10.0-windows10.0.22621.0/win-x64/publish/`. Copy it somewhere stable before running it: running it from the publish folder locks the exe and breaks the next publish. If QuickSnip is already running from the build output, add `-p:OutDir=<temp folder>/ -o <temp folder>/publish` so the locked files are not touched.

## Usage

| Action | Input |
|---|---|
| Start a capture | Hotkey (default PrintScreen), a mouse trigger if configured (side or middle button, optional modifiers; set in Settings), tray double-click, or tray menu "Capture now" |
| Capture after a delay | Tray menu, Delayed capture, then 3, 5 or 10 seconds. Use the time to open a menu or hover a tooltip; the screen freezes when the time is up. The hotkey during the wait captures at once |
| Select region | Drag on the dimmed overlay |
| Capture a window | Click it (hovering outlines the window under the cursor) |
| Capture the whole monitor | F |
| Redact | After selecting, drag black boxes inside the selection (tool R, the default) |
| Arrow / highlight | A or H (or the toolbar), then drag |
| Text label | T (or the toolbar), click where the label goes, type, Enter to finish it (Enter again saves). Esc drops the label being typed; Ctrl+Z removes a finished one |
| Remove a box | Click it (works on automatic redactions too) |
| Undo last mark | Ctrl+Z |
| Commit (save + clipboard) | Enter, or click the ✓ button |
| Cancel | Esc at any point |
| Re-copy an earlier capture | Tray menu, Recent captures |

Automatic secret redaction (on by default) reads the selection's text with the Windows OCR engine, on this PC, and blacks out anything that looks like a key, token, password value, email or IP address. Automatic boxes have an amber dashed outline. It is best effort, so look before you share. Pressing Enter while the scan runs waits for it (up to 3 seconds).

Settings also offers a WSL path style (`/mnt/c/...` text for WSL shells) and a size cap that shrinks large captures to a maximum longest side before saving and copying.

Captures save to `Pictures\QuickSnip` as `QuickSnip 2026-08-11 14.32.05.png` (configurable in Settings). Selection is per-monitor: the monitor where the drag starts owns the capture.

A configured mouse trigger is swallowed system-wide while QuickSnip runs (the button stops doing its normal job in other apps), so bare side buttons are allowed but the middle button requires a modifier. Clear it in Settings to give the button back.

If Windows is routing PrintScreen to its own Snipping Tool, the tray icon shows a warning state and Settings offers a one-click "Free up PrintScreen" fix (it sets `PrintScreenKeyForSnippingEnabled=0` under `HKCU\Control Panel\Keyboard`; reversible in Windows Settings > Accessibility > Keyboard).

The update check sends one HTTPS request to `api.github.com` for this repository's latest release, a minute after start and then daily; it sends only the QuickSnip version (GitHub also sees your IP address), no captures or settings, and downloads nothing. The tray's "Check for updates" makes the same request on demand, even with the daily check off. Untick "Check GitHub for a newer version" in Settings to stop it.

Settings live at `%APPDATA%\QuickSnip\settings.json`; errors log to `%APPDATA%\QuickSnip\quicksnip.log`.

## Privacy

Captures stay on your PC and there is no telemetry. See the [privacy policy](PRIVACY.md) for what is stored, where, and what the update check sends.

## Logo

Viewfinder brackets around a redaction bar, graphite and amber. `docs/logo.svg` is the master; `src/QuickSnip/Core/LogoRenderer.cs` draws the same shapes for the tray icon at runtime (red tile when the hotkey is not active) and for the exe icon. After changing the renderer, regenerate the exe icon (`docs/logo-preview.png` shows every size on light and dark):

```
dotnet run --project tests/QuickSnip.Core.Tests -- --write-icon "$PWD/src/QuickSnip/Assets/QuickSnip.ico"
```

## Manual test checklist

The overlay, hotkey, and clipboard layers are manual-test only. Before trusting a change, walk through:

- [ ] Capture on each monitor of a mixed-DPI dual-monitor setup; verify the saved PNG is pixel-exact (no offset, no scaling blur)
- [ ] Drag in all four directions; selection normalizes correctly
- [ ] Click without dragging on bare desktop: capture cancels, nothing saved
- [ ] Click a window: selection is exactly that window with no drop shadow; a window spanning two monitors is clipped to the clicked one
- [ ] F on each monitor: whole monitor selected, toolbar and hint stay on screen
- [ ] Arrow, highlight and redaction overlapping: saved PNG shows the redaction pure black on top
- [ ] Screenshot of an `.env` file and a page with an email: values boxed with amber outlines; clicking one removes it; Enter right after selecting still includes the boxes
- [ ] Auto-redaction off in Settings: no scan, no boxes
- [ ] WSL path style: paste into a WSL bash shell and `ls` the pasted path, including a save folder with spaces
- [ ] Size cap at 1568 on a 4K monitor capture: saved PNG and pasted image are 1568 px on the long side
- [ ] Delayed capture 3 s: open a right-click menu during the wait; the frozen screen shows the menu. Press the hotkey during a 10 s wait: capture starts at once and no second overlay appears later
- [ ] Esc during selection, during redaction, and before any drag: no file, no clipboard change
- [ ] Redact two boxes, Ctrl+Z one, commit; saved PNG shows exactly one black box
- [ ] Paste into: Claude desktop app (image), VS Code (image), a browser chat (image), Windows Terminal (quoted path), Explorer (file)
- [ ] Capture twice in the same second; second file gets " (2)"
- [ ] Point save folder at a read-only location; capture falls back to `%TEMP%\QuickSnip` with a balloon
- [ ] Change hotkey to a combo owned by another app; error shows, old hotkey still works
- [ ] Unplug or sleep a monitor mid-selection; overlay cancels cleanly
- [ ] Launch a second instance; it exits with a message, first instance unaffected

## Known limitations

- Selection cannot span monitors
- HDR monitors are captured through Windows.Graphics.Capture and mapped to SDR at the monitor's SDR content brightness; HDR highlights brighter than SDR white clip to white. On Windows 10 a yellow capture border may flash briefly on an HDR monitor
- Annotation is redact, arrow, highlight and one-line text labels only, in fixed colors and sizes
- Automatic redaction depends on OCR accuracy; small or stylized text can be missed
- Requires Windows 10 version 2004 or later (Windows OCR)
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

## Contributing

Issues and pull requests are welcome. Before sending a change:

- Run the harness (`dotnet run --project tests/QuickSnip.Core.Tests`) and walk the relevant lines of the manual test checklist above.
- Keep pure logic in `Core/` with harness tests, and keep the zero-dependency rule unless there is a strong reason.
- Larger changes start with a short design note in `docs/plans/`.

To report a security problem (for example, a redaction miss that would leak a real secret), see [SECURITY.md](SECURITY.md).

## License

MIT. See [LICENSE](LICENSE).
