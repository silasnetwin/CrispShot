<div align="center">

  <img src="assets/icon.png" alt="CrispShot" width="128" />

  # CrispShot

  **Lightweight, ultra-fast Windows 11 screen capture, annotation & offline OCR utility.**

  <p>
    <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white" />
    <img alt="Windows 10/11" src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?logo=windows11&logoColor=white" />
    <img alt="License" src="https://img.shields.io/badge/license-MIT-2ea44f" />
    <img alt="Offline OCR" src="https://img.shields.io/badge/OCR-offline%20(Windows%20Media.Ocr)-0ea5a4" />
    <img alt="Memory" src="https://img.shields.io/badge/memory-~20%20MB-10b981" />
  </p>

  <p>
    <a href="#features">Features</a> •
    <a href="#shortcuts">Shortcuts</a> •
    <a href="#install">Install</a> •
    <a href="#build">Build</a> •
    <a href="#architecture">Architecture</a>
  </p>

</div>

---

## Why CrispShot?

CrispShot is a clean-room, native Windows screen capture tool built for speed. It opens with a smooth ~100 ms fade/slide animation, lets you capture exactly what you need, annotate it without friction, and copy or save the result instantly — all with a small memory footprint.

## Features

| Area | What you get |
|---|---|
| **Capture modes** | Rectangular, Freeform, Window, and Fullscreen (per-monitor) capture |
| **Fast workflow** | Pre-captured screen buffer, instant overlay, quick copy/save flow |
| **Annotations** | Pen, arrow, rectangle, pixelate/redact, and live text annotations |
| **Text tool** | Live on-canvas text rendering (no textbox flicker), dashed editing frame, caret, drag-to-move, double-click to edit |
| **Redaction** | Smart pixelate tool for hiding sensitive content |
| **OCR** | Offline text recognition via `Windows.Media.Ocr` (no cloud, no extra packages) |
| **Selection control** | 8-point resize handles before copy/save |
| **Global hotkey** | Configurable hotkey (default `Ctrl+Shift+S`, supports `Win+Shift+S` if available) |
| **Windows 11 feel** | Fluent-style dark floating toolbar, hover states, tooltips, smooth cubic-ease animations |
| **Tray app** | Runs quietly in the system tray with settings, autostart, and notifications |
| **Output** | Copy to clipboard (PNG + bitmap) or save PNG to a configurable folder |

## CrispShot vs Windows Snipping Tool

| Capability | CrispShot | Windows Snipping Tool |
|---|---:|---:|
| Startup/overlay feel | Lightweight overlay, smooth ~100 ms animation | Heavier app flow |
| Memory footprint | ~20 MB (typical, framework-dependent build) | Typically higher |
| Offline OCR | Built in (Windows OCR) | Not the same quick overlay OCR workflow |
| Pixelate/redaction | Yes | Limited workflow |
| Live text placement | On-canvas text, move/edit before export | More modal text editing |
| Global hotkey | Customizable | Fixed/OS-managed behavior |
| Portable single EXE | Yes (publish output) | System app |

> Notes: memory/startup comparisons depend on system, .NET runtime, and Windows version.

## Shortcuts

| Shortcut | Action |
|---|---|
| `Ctrl+Shift+S` (default) | Open CrispShot overlay (configurable) |
| `R` / `F` / `W` / `S` | Rect / Freeform / Window / Fullscreen mode |
| `Enter` | Copy selection (or confirm action) |
| `Esc` | Cancel / close overlay (or cancel active text input) |
| `Ctrl+Z` | Undo annotation |
| `Ctrl+S` | Save PNG |
| `T` | Text tool (editor mode) |
| Double-click text | Edit existing text annotation |
| Drag text (Text tool) | Move text annotation |

## Install

### Option 1: Download release
Download the latest `CrispShot.exe` from the [Releases](../../releases) page and run it.

### Option 2: Build from source
Requirements:
- Windows 10/11
- [.NET 10 SDK](https://dotnet.microsoft.com/download)

```powershell
git clone https://github.com/<your-user>/CrispShot.git
cd CrispShot
dotnet build -c Release
```

## Build

Publish a single-file EXE (framework-dependent):

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o .\publish
```

The output will be in `.\publish\CrispShot.exe`.

## Usage

1. Launch `CrispShot.exe`.
2. CrispShot stays in the system tray.
3. Press the configured hotkey (default `Ctrl+Shift+S`) to capture.
4. Select a region/window/monitor, annotate if needed, then copy or save.

### Settings

Open **Settings...** from the tray icon to configure:
- Global hotkey
- Default save folder
- Quick-copy mode (skip editor)
- Start with Windows (autostart)

## Architecture

CrispShot is a WinForms/.NET 10 app with a small, practical architecture:

- `Program.cs` – app bootstrap, tray app context, hotkey handling, capture launch
- `OverlayForm.cs` – overlay rendering, selection modes, annotations, text editing, OCR, export
- `HotkeyManager.cs` – Win32 global hotkey registration (`RegisterHotKey`)
- `HotkeySettingsForm.cs` – settings UI
- `Settings.cs` – JSON settings (`%AppData%\CrispShot\settings.json`), autostart registry integration

See [ARCHITECTURE.md](ARCHITECTURE.md) for implementation notes and design details.

## Privacy

- CrispShot works locally.
- OCR uses the built-in Windows OCR engine (`Windows.Media.Ocr`).
- No telemetry, no cloud upload.

## License

[MIT](LICENSE)
