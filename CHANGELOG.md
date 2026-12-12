# Changelog

All notable changes to CrispShot are documented here.

## v1.6.1 - 2026-12-12

### Security

- Auto-updater now verifies the SHA-256 digest published by the GitHub release API before an update is applied.
- Update downloads use exact size checks and are deleted when verification fails.
- Upload credentials (webhook URL/headers, Nextcloud app password, S3 secret key) are encrypted with Windows DPAPI before being written to `settings.json`. Existing plaintext values are migrated on first load.

### Fixed

- The update dialog no longer shows the internal commit hash (for example `1.6.0+96503a1...`).
- The updater now distinguishes "up to date" from "your build is newer than the latest release" instead of claiming a newer local build is the latest release.
- The 25-second update check timeout no longer cancels downloads or user confirmation dialogs; downloads get their own 10-minute budget.
- The editor toolbar no longer reserves empty width for menu-only plugins and no longer overflows when the "Plugins" button is wider than a single tool button.
- Removed a GDI font leak and undisposed `StringFormat` objects in the custom-painted toolbar.
- "QR & Text erkennen" was renamed to "Text erkennen (OCR)" because no QR decoder is bundled; OCR now runs off the UI thread, has a 15-second timeout, cleans up its temp file, and no longer freezes the overlay.

### Added

- Dependency-free smoke tests (`tools/SmokeTest`) for DPAPI, settings serialization, and update version classification.
- GitHub Actions build and smoke-test workflow.
- `SECURITY.md` and this changelog.
