# Changelog

All notable changes to CrispShot are documented here.

## v1.7.0 - 2026-12-12

### Security

- Dynamic plugins now require explicit user approval before they run. The approval is tied to a SHA-256 fingerprint of the plugin id, source folder, action and referenced script/executable; changing any of them asks again.
- Plugin `openUrl` actions accept only `http`/`https` URLs. `file:`, `javascript:`, `shell:` and similar schemes are rejected.
- PowerShell plugin scripts are resolved against the plugin folder before execution, including symlink/junction targets, so a plugin cannot run a `.ps1` outside its own directory.
- Upload targets now require HTTPS. Plain `http://` is accepted only for loopback addresses (for example a local MinIO or webhook test server).
- The updater additionally checks Authenticode signatures when a downloaded release is signed; invalid signatures are rejected. Unsigned releases remain accepted because the SHA-256 digest still pins the exact published bytes.
- Added a release pipeline that can Authenticode-sign builds (`tools/sign.ps1`, `.github/workflows/release.yml`).

### Reliability

- The overlay now repaints only the invalidated clip rectangle instead of blitting the full virtual screen on every mouse move.
- Clipboard copy uses asynchronous retries instead of `Application.DoEvents()`/`Thread.Sleep()`, so a busy clipboard no longer freezes the UI.
- Copy, save, OCR and upload actions are asynchronous; the overlay stays responsive and no longer closes when an action fails.
- Added `%LocalAppData%\CrispShot\logs\crispshot.log` with rotation, unhandled-exception logging and a tray item to open the log folder.
- Plugin, updater, upload and settings failures are written to the log instead of being swallowed silently.

### Changed

- Settings and overlay now share one palette (`UiPalette`); the separate cyan settings theme is gone.
- `OverlayForm` was split into focused partial files (painting, editor, plugins/input, text editing, actions, helpers) with the annotation model in `Annotations.cs`.
- `PluginRuntime` was split into lifecycle, dynamic execution and frame/OCR partial files; the settings dialog's custom controls moved to `SettingsControls.cs`.
- Selection geometry (normalize, handles, hit-testing, resize) moved to a testable `SelectionGeometry` class.

### Added

- xUnit test project (`tests/CrispShot.Tests`, 48 tests) covering selection geometry, upload URL policy and error redaction, DPAPI/JSON settings, update classification/signature handling and plugin trust/path rules.
- CI now runs the unit tests in addition to the build and smoke tests.
- `tools/release.ps1` builds a compressed self-contained single-file release, optionally signs it, and writes `CrispShot.exe.sha256`.
- GitHub release workflow for tags (`v*`) and manual dispatch, Dependabot for NuGet and GitHub Actions.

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
