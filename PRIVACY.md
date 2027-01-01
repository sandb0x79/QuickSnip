# QuickSnip privacy policy

Last updated: January 1, 2027

This policy covers the QuickSnip app for Windows, published by sandb0x79 at <https://github.com/sandb0x79/QuickSnip>.

**In short:** QuickSnip works on your PC. It has no accounts, ads, analytics or telemetry, and it never uploads your captures. Its only network request is a check for a newer version, described below. The publisher does not receive any data from the app.

## What QuickSnip processes and stores on your PC

- **Screen contents.** When you start a capture, including a delayed one, QuickSnip takes an image of your screens and holds it in memory while you select and mark up an area. If you cancel, nothing is saved. If you confirm, only the selected area, with your marks and redactions applied, is saved as a PNG in `Pictures\QuickSnip` or the folder you chose. If that folder is unavailable, it is saved in `%TEMP%\QuickSnip`.
- **Text in the selection.** If automatic secret redaction is on (the default), the Windows OCR engine reads the selected area on your PC to find things like keys, passwords, email addresses and IP addresses. The recognized text is not saved, logged or sent. You can turn this off in Settings. Redaction is best effort, so check a capture before you share it.
- **Clipboard.** A confirmed capture, its file path and a file reference are placed on the Windows clipboard, where other apps can read them. QuickSnip does not read what is already on your clipboard.
- **Recent captures.** The file paths of your last five captures are kept in memory for the tray menu and forgotten when QuickSnip closes.
- **Settings.** Your preferences, such as hotkey and save folder, are stored in `%APPDATA%\QuickSnip\settings.json`. If you choose to start QuickSnip at sign-in, a startup entry is stored in your Windows user registry.
- **Log and run marker.** Errors and basic events are written to `%APPDATA%\QuickSnip\quicksnip.log`, which is cleared when it passes about 512 KB. A small `running.marker` file in the same folder records the current run. These can include times, display details and file paths, and a path can contain your Windows user name. They do not contain captures or recognized text, and they are not sent anywhere.

If you set a mouse button as a capture trigger, QuickSnip watches mouse button events to detect it. It does not record them.

## What QuickSnip sends

The update check makes an HTTPS request to GitHub (`api.github.com`) for the latest QuickSnip release. It runs about a minute after QuickSnip starts and then daily. It sends the QuickSnip version, and GitHub also sees your IP address, as with any web request. It does not send captures, settings or an identifier for you or your device.

To stop the automatic check, untick "Check GitHub for a newer version" in Settings. Choosing "Check for updates" in the tray menu makes the same request.

GitHub handles that request, and any visit you make to the QuickSnip pages or downloads there, under the [GitHub Privacy Statement](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement).

## Windows features and other apps

Other software may copy data that QuickSnip puts on your PC. For example, Windows clipboard history can keep or sync clipboard items if you have turned it on, and OneDrive or another backup tool can upload your Pictures folder. When you paste or send a capture to another app or service, that service's privacy policy applies.

## Keeping and deleting your data

Captures stay on your PC until you delete them. Uninstalling QuickSnip removes the app and its startup entry, but keeps your captures, settings and log. To remove those too, delete `%APPDATA%\QuickSnip`, your captures folder and, if present, `%TEMP%\QuickSnip`.

## Changes and questions

Changes to this policy are published on this page, and its [history](https://github.com/sandb0x79/QuickSnip/commits/main/PRIVACY.md) is public. For questions, open an [issue](https://github.com/sandb0x79/QuickSnip/issues). Issues are public, so leave out anything private.
