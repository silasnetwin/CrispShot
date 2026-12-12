# CrispShot Architecture

## Overview
CrispShot is a lightweight, tray-first Windows screenshot utility built with .NET 10 and WinForms. It focuses on a fast capture -> annotate/OCR -> copy/save workflow with minimal memory overhead.

## Goals
- Fast startup and low idle footprint
- Native Windows 10/11 behavior (per-monitor DPI awareness, tray integration)
- Local/offline processing (no telemetry; uploads only to user-configured targets)
- Small, readable codebase with security-sensitive logic isolated and tested

## Runtime Flow
1. **Startup (`Program.cs`)**
   - Enables Per-Monitor V2 DPI awareness.
   - Initializes WinForms, installs crash logging and starts `TrayApplicationContext`.
2. **Tray app context (`Program.cs`)**
   - Creates the tray icon and context menu (capture, settings, updates, log, exit).
   - Loads settings from `%AppData%\CrispShot\settings.json`.
   - Registers the global hotkey via `HotkeyManager`.
   - Applies autostart setting (HKCU Run key) on startup.
3. **Capture trigger**
   - Hotkey or tray action calls `StartCapture()`.
   - A full virtual-screen bitmap is captured immediately.
   - `OverlayForm` is shown on top for selection/annotation.
4. **Overlay/editor (`OverlayForm.cs` and partial files)**
   - Displays the frozen screenshot and only repaints the invalidated clip rectangle.
   - Supports region selection with resize handles and annotations.
   - Copy, save, OCR and upload run asynchronously so the UI stays responsive.
5. **Settings (`HotkeySettingsForm.cs`, `Settings.cs`)**
   - User configures hotkey, save folder, quick-copy/editor mode, theme, uploads and autostart.
   - Settings persist as JSON; legacy settings are migrated from the old WinShiftSClone folder when found.
6. **Logging (`AppLog.cs`)**
   - Writes a rotating log to `%LocalAppData%\CrispShot\logs\crispshot.log`.
   - Captures unhandled UI/background exceptions and non-fatal failures.

## Components

| File | Responsibility |
|---|---|
| `Program.cs` | Entry point, DPI setup, tray app lifecycle, capture orchestration, crash logging |
| `OverlayForm.cs` | Overlay state, window setup, keyboard shortcuts |
| `OverlayForm.Painting.cs` | Screenshot, selection, handles and toolbar painting (clip-rect aware) |
| `OverlayForm.EditorPainting.cs` | Editor toolbar layout, tool buttons and annotation toolbar |
| `OverlayForm.Plugins.cs` | Plugin menu, trust prompts and plugin execution |
| `OverlayForm.Input.cs` | Mouse selection, handle hit-testing and resize |
| `OverlayForm.TextEditing.cs` | Inline text annotation editor |
| `OverlayForm.Actions.cs` | Async copy, save, OCR and upload actions |
| `OverlayForm.Helpers.cs` | Native interop and drawing helpers |
| `Annotations.cs` | Pen, arrow, rectangle, pixelate and text annotation model |
| `PluginRuntime.cs` | Plugin lifecycle, file watcher, built-in plugin flags |
| `PluginRuntime.Dynamic.cs` | Dynamic plugin parsing, trust-sensitive execution and process helpers |
| `PluginRuntime.Frames.cs` | Studio/macOS frames, Markdown link and OCR helpers |
| `PluginTrust.cs` | Plugin fingerprints, URL scheme policy and path containment |
| `HotkeyManager.cs` | Global hotkey registration/unregistration via Win32 `RegisterHotKey` |
| `HotkeySettingsForm.cs` | Settings dialog (hotkey capture, folder picker, behavior toggles) |
| `SettingsControls.cs` | Settings palette and custom controls (buttons, toggles, fields, segments) |
| `Settings.cs` | `AppSettings` model, JSON persistence, autostart registry management, legacy migration |
| `SecretProtection.cs` | DPAPI encryption for upload credentials stored in settings |
| `ClipboardService.cs` | Async clipboard retries without blocking or pumping the UI thread |
| `SelectionGeometry.cs` | Pure selection normalize/resize/handle math (unit-tested) |
| `AppLog.cs` | Rotating file log and unhandled-exception logging |
| `Theme.cs` | Shared light/dark palettes (`UiPalette`) and system-theme resolver |
| `UpdateManager.cs` | GitHub release check, SHA-256 + Authenticode verification, update staging |
| `tests/CrispShot.Tests` | xUnit tests for geometry, uploads, secrets, updates and plugin trust |
| `tools/SmokeTest` | Dependency-free checks for DPAPI and update-version logic |
| `tools/release.ps1` | Test, publish, optional sign, checksum |
| `tools/sign.ps1` | Authenticode signing helper |
| `app.ico` | Multi-size Windows application icon |

## Threading Model
- WinForms UI runs on the main thread.
- Screenshot encoding, saving and uploads use `Task.Run`/async I/O; the overlay stays interactive.
- Clipboard retries use `Task.Delay` instead of `Application.DoEvents()`, so no nested message loop can re-enter the overlay.
- `ClipboardService` and the action handlers resume on the UI thread (`ConfigureAwait(true)`) before touching controls.

## Settings & Persistence
- Path: `%AppData%\CrispShot\settings.json`
- Stored values: hotkey, save folder, autostart, quick-copy/editor preference, theme, upload target, trusted plugin fingerprints
- Secrets: webhook URL/headers, Nextcloud app password, and S3 secret key are encrypted with Windows DPAPI (current user) using the `dpapi:` prefix. Legacy plaintext values are re-saved encrypted on first load.
- Migration: if the new settings file does not exist, CrispShot attempts to import `settings.json` from `%AppData%\WinShiftSClone\`.

## Plugin Trust Model
- File plugins come from `%AppData%\CrispSuite\active-plugins.json`.
- Before executing a plugin, the user approves the plugin's exact action.
- The approval is stored as a SHA-256 fingerprint (id, name, version, folder, action payload and referenced script/executable contents). Any change requires a new approval.
- `openUrl` is limited to `http`/`https`; `file:`, `javascript:` and `shell:` are rejected.
- PowerShell scripts must resolve inside the plugin folder after symlink/junction resolution.

## Update Integrity
- `UpdateManager` queries the latest GitHub release over HTTPS.
- Downloads enforce the published asset size and SHA-256 digest.
- If the downloaded executable has an Authenticode signature, `WinVerifyTrust` must report it as valid; broken signatures are rejected. Unsigned releases pass because the SHA-256 digest already pins the published bytes.
- Release builds can be signed in CI via `tools/sign.ps1` and the `CRISPSHOT_SIGN_*` secrets.

## Native/OS Integration
- **Win32 hotkey**: `RegisterHotKey` / `UnregisterHotKey`
- **DPI awareness**: `SetProcessDpiAwarenessContext` (PerMonitorV2) with WinForms high-DPI mode fallback
- **Autostart**: `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (`CrispShot` value)
- **OCR (when used)**: Windows Runtime OCR (`Windows.Media.Ocr`) on Windows 10/11
- **Update signature**: `WinVerifyTrust` (`wintrust.dll`)

## Build, Test & Release
```powershell
dotnet build CrispShot.csproj -c Release
dotnet test tests/CrispShot.Tests/CrispShot.Tests.csproj -c Release
dotnet run --project tools/SmokeTest/SmokeTest.csproj -c Release
./tools/release.ps1 -Version 1.7.0
```

`release.ps1` publishes a compressed, self-contained, single-file `win-x64` executable, optionally signs it, and writes `CrispShot.exe.sha256`.

## Security/Privacy Notes
- No network telemetry.
- Screenshots and OCR processing stay local.
- Uploads require HTTPS except for loopback test servers.
- The log contains timestamps, messages and exception stacks; it does not contain screenshot pixels or stored credentials.
- The repository contains only original project source/assets (no third-party proprietary binaries).
