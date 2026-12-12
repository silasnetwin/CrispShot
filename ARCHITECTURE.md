# CrispShot Architecture

## Overview
CrispShot is a lightweight, tray-first Windows screenshot utility built with .NET 10 and WinForms. It focuses on a fast capture -> annotate/OCR -> copy/save workflow with minimal memory overhead.

## Goals
- Fast startup and low idle footprint
- Native Windows 10/11 behavior (per-monitor DPI awareness, tray integration)
- Local/offline processing (no telemetry; uploads only to user-configured targets)
- Small, readable codebase

## Runtime Flow
1. **Startup (`Program.cs`)**
   - Enables Per-Monitor V2 DPI awareness.
   - Initializes WinForms and starts `TrayApplicationContext`.
2. **Tray app context (`Program.cs`)**
   - Creates the tray icon and context menu (capture, settings, exit).
   - Loads settings from `%AppData%\CrispShot\settings.json`.
   - Registers the global hotkey via `HotkeyManager`.
   - Applies autostart setting (HKCU Run key) on startup.
3. **Capture trigger**
   - Hotkey or tray action calls `StartCapture()`.
   - A full virtual-screen bitmap is captured immediately.
   - `OverlayForm` is shown on top for selection/annotation.
4. **Overlay/editor (`OverlayForm.cs`)**
   - Displays the frozen screenshot.
   - Supports region selection with resize handles.
   - Provides annotation/edit actions and export actions (copy/save/OCR where available).
5. **Settings (`HotkeySettingsForm.cs`, `Settings.cs`)**
   - User configures hotkey, save folder, quick-copy/editor mode, and autostart.
   - Settings persist as JSON; legacy settings are migrated from the old WinShiftSClone folder when found.

## Components

| File | Responsibility |
|---|---|
| `Program.cs` | Entry point, DPI setup, tray app lifecycle, capture orchestration |
| `OverlayForm.cs` | Full-screen overlay, selection UI, annotation tools, clipboard/save/OCR actions |
| `PluginRuntime.cs` | Built-in plugin flags and dynamic file-based plugin host (watch, parse, execute) |
| `HotkeyManager.cs` | Global hotkey registration/unregistration via Win32 `RegisterHotKey` |
| `HotkeySettingsForm.cs` | Settings dialog (hotkey capture, folder picker, behavior toggles) |
| `Settings.cs` | `AppSettings` model, JSON persistence, autostart registry management, legacy migration |
| `SecretProtection.cs` | DPAPI encryption for upload credentials stored in settings |
| `tools/SmokeTest` | Dependency-free checks for DPAPI and update-version logic |
| `app.ico` | Multi-size Windows application icon |

## Settings & Persistence
- Path: `%AppData%\CrispShot\settings.json`
- Stored values: hotkey, save folder, autostart, quick-copy/editor preference
- Secrets: webhook URL/headers, Nextcloud app password, and S3 secret key are encrypted with Windows DPAPI (current user) using the `dpapi:` prefix. Legacy plaintext values are re-saved encrypted on first load.
- Migration: if the new settings file does not exist, CrispShot attempts to import `settings.json` from `%AppData%\WinShiftSClone\`.

## Native/OS Integration
- **Win32 hotkey**: `RegisterHotKey` / `UnregisterHotKey`
- **DPI awareness**: `SetProcessDpiAwarenessContext` (PerMonitorV2) with WinForms high-DPI mode fallback
- **Autostart**: `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (`CrispShot` value)
- **OCR (when used)**: Windows Runtime OCR (`Windows.Media.Ocr`) on Windows 10/11

## Build & Publish
```powershell
dotnet build -c Release
dotnet run --project tools/SmokeTest/SmokeTest.csproj -c Release
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o ./publish
```

## Security/Privacy Notes
- No network telemetry.
- Screenshots and OCR processing stay local.
- The repository contains only original project source/assets (no third-party proprietary binaries).
