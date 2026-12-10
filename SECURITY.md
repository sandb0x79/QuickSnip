# Security

QuickSnip runs locally and keeps captures on your own disk. Its only network use is the update check (daily, which can be turned off in Settings, or on demand from the tray menu). It asks GitHub's API for the latest release number and sends only the QuickSnip version; GitHub also sees your IP address. Automatic secret redaction is best effort and depends on OCR accuracy, so always look at a capture before you share it.

## Reporting a problem

Please report security issues privately through the "Report a vulnerability" button on this repository's Security tab, not as a public issue. Include what you captured (with any real secrets replaced), what QuickSnip did, and what you expected.

Redaction misses are welcome as ordinary issues when the example contains no real secret.
