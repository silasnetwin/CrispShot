<p align="center">
  <img src="assets/icon/logo.png" width="128" height="128" alt="CrispShot logo">
</p>

<h1 align="center">CrispShot</h1>

<p align="center">
  <strong>Lightweight, ultra-fast Windows 11 screen capture, annotation &amp; offline OCR utility.</strong>
</p>

<p align="center">
  <a href="https://dotnet.microsoft.com/"><img src="https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white" alt=".NET 10"></a>
  <a href="https://www.microsoft.com/windows"><img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?logo=windows11&logoColor=white" alt="Windows 10/11"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-2ea44f" alt="MIT License"></a>
  <img src="https://img.shields.io/badge/OCR-Offline%20(Windows%20Media%20OCR)-0B7285" alt="Offline OCR">
  <img src="https://img.shields.io/badge/Memory-~20%20MB-111827" alt="Memory Footprint ~20 MB">
  <img src="https://img.shields.io/badge/Release-v1.0.0-f97316" alt="v1.0.0">
</p>

<p align="center">
  CrispShot is a clean-room, native Windows screenshot tool built for speed: capture instantly, annotate clearly, extract text offline, and get back to work.
</p>

---

## Why CrispShot

The built-in Windows Snipping Tool is convenient, but it can feel heavy for a workflow that lives on hotkeys. CrispShot stays in the tray, opens fast, and keeps the capture-to-clipboard loop tight.

|  | CrispShot | Windows Snipping Tool |
|---|---:|---:|
| **Memory footprint** | ~20 MB | Typically higher / varies by session |
| **Startup** | Instant tray app, hotkey-ready | Heavier app startup |
| **Capture workflow** | Global hotkey → select → annotate/copy/save | Built-in, but less focused for power workflow |
| **Annotation** | Live editor canvas with resize handles | Basic annotation |
| **OCR** | Offline via `Windows.Media.Ocr` | Depends on Windows version/features |
| **Privacy** | Local/offline processing | Local, but feature set varies |
| **Customization** | Custom hotkey, save folder, autostart, editor/quick-copy mode | Limited |

## Features

| Area | What you get |
|---|---|
| **Capture modes** | 4 capture modes designed for real workflows: region, window-focused selection, full-screen, and quick clipboard capture. |
| **Selection & editing** | Precision selection overlay with **8-point resize handles** for pixel-accurate adjustments before export. |
| **Annotation canvas** | Live canvas editing with smooth interactions (no box-flicker text workflow) for clean markups. |
| **Smart Pixelate** | Pixelate/censor sensitive content quickly for sharing screenshots safely. |
| **Offline OCR** | Extract text locally using **Windows.Media.Ocr** (no cloud upload, no API key). |
| **Global hotkey** | Customizable hotkey, including **`Win + Shift + S`** or your own combo. |
| **Fast UX** | Polished ~100 ms cubic-ease-out animations for a responsive, native feel. |
| **Tray-first** | Runs quietly in the system tray with a minimal memory footprint (~20 MB). |
| **Output options** | Copy to clipboard, save to a custom folder, or keep an editor-first workflow. |
| **Windows 11 ready** | Native .NET WinForms app with per-monitor DPI awareness and crisp icon assets. |

## Keyboard & Mouse

| Action | Input |
|---|---|
| **Open capture overlay** | Global hotkey (default: `Ctrl + Shift + S`, configurable) |
| **Capture from tray** | Left click / double-click tray icon |
| **Open settings** | Tray icon → *Einstellungen...* |
| **Select region** | Click and drag on the overlay |
| **Adjust selection** | Drag the 8 resize handles |
| **Copy / Save / OCR / Tools** | Use the editor toolbar after selection (when enabled) |
| **Cancel overlay** | `Esc` (overlay) |

> Tip: Enable **Quick Copy Mode** in settings to copy the selection immediately to the clipboard without showing the editor toolbar.

## Install

### Option 1 — Download (recommended)

1. Download the latest `CrispShot.exe` from the [Releases](../../releases) page.
2. Place it somewhere permanent (for example `C:\Users\<you>\CrispShot\CrispShot.exe`).
3. Run it. CrispShot appears in the system tray.

### Option 2 — Build from source

Requirements:
- Windows 10/11
- [.NET 10 SDK](https://dotnet.microsoft.com/download)

```powershell
git clone https://github.com/<your-username>/CrispShot.git
cd CrispShot
dotnet build -c Release
```

Run locally:

```powershell
dotnet run -c Release
```

Publish a single-file EXE (framework-dependent):

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o ./publish
```

The published executable will be at `./publish/CrispShot.exe`.

## Settings

CrispShot stores settings at:

```text
%AppData%\CrispShot\settings.json
```

Configurable options:
- **Hotkey** (modifier + key)
- **Default save folder** (default: `Pictures\Screenshots`)
- **Editor toolbar** after selection (or Quick Copy mode)
- **Start with Windows** (autostart)

Existing settings from the legacy `WinShiftSClone` folder are migrated automatically on first launch when possible.

## Architecture

See [ARCHITECTURE.md](ARCHITECTURE.md) for the technical overview.

High-level structure:

```text
CrispShot/
├─ Program.cs            # App entry, tray lifecycle, hotkey wiring
├─ OverlayForm.cs        # Capture overlay, selection, annotation/editor tools, OCR/export
├─ HotkeyManager.cs      # Global hotkey registration (Win32)
├─ HotkeySettingsForm.cs # Settings UI
├─ Settings.cs           # JSON settings + autostart + migration
├─ app.ico               # Multi-size Windows icon
└─ assets/icon/          # Exported icon assets (logo + sizes)
```

## Privacy

- OCR runs locally with `Windows.Media.Ocr`.
- Screenshots are processed on your machine.
- No telemetry, no cloud upload.

## License

[MIT](LICENSE)

---

<p align="center">
  Built with .NET 10 for Windows.
</p>
