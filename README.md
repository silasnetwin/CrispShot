<p align="center">
  <img src="assets/icon/logo.png" width="128" height="128" alt="CrispShot logo">
</p>

<h1 align="center">CrispShot</h1>

<p align="center">
  <strong>Lightweight Windows screenshot tool for fast capture, annotation, and offline OCR.</strong>
</p>

<p align="center">
  <a href="https://dotnet.microsoft.com/"><img src="https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white" alt=".NET 10"></a>
  <a href="https://www.microsoft.com/windows"><img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?logo=windows11&logoColor=white" alt="Windows 10/11"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-2ea44f" alt="MIT License"></a>
  <img src="https://img.shields.io/badge/OCR-Offline%20(Windows%20Media%20OCR)-0B7285" alt="Offline OCR">
  <img src="https://img.shields.io/badge/Memory-~20%20MB-111827" alt="Memory Footprint">
</p>

<p align="center">
  CrispShot is a native WinForms screenshot utility for Windows. It stays in the system tray, opens instantly with a global hotkey, and keeps the capture workflow simple: select, annotate, copy, save, or extract text.
</p>

---

## Highlights

- **Fast tray workflow** - runs in the background and is ready when you need it.
- **Global hotkey** - default `Ctrl + Shift + S`, fully configurable.
- **Flexible selection** - draw a region, pick a window, or capture the full screen.
- **Annotation tools** - pen, arrow, rectangle, text, and pixelate/censor.
- **Selection editing** - adjust the selected area with resize handles before exporting.
- **Offline OCR** - extract text locally with `Windows.Media.Ocr` (no upload, no API key).
- **Quick actions** - copy to clipboard, save as PNG, or use quick-copy mode.
- **Practical settings** - custom save folder, autostart with Windows, editor/quick-copy toggle.
- **Native Windows app** - .NET 10 + WinForms with per-monitor DPI awareness.

## Keyboard & Mouse

| Action | Input |
|---|---|
| Open capture overlay | Global hotkey (default: `Ctrl + Shift + S`) |
| Capture from tray | Left click or double-click the tray icon |
| Open settings | Tray icon -> *Einstellungen...* |
| Open screenshots folder | Tray icon -> *Screenshot-Ordner öffnen* |
| Select region | Click and drag |
| Adjust selection | Drag the resize handles |
| Copy screenshot | `Enter` or toolbar **Copy** button |
| Save screenshot | `Ctrl + S` or toolbar **Save** button |
| Undo annotation | `Ctrl + Z` |
| Run OCR | Toolbar **OCR** button |
| Cancel | `Esc` |

> Tip: Enable **Quick Copy Mode** in settings to copy the selection to the clipboard immediately after you finish selecting.

## Install

### Option 1 - Download (recommended)

1. Download the latest `CrispShot.exe` from the [Releases](../../releases) page.
2. Place it somewhere permanent (for example `C:\Tools\CrispShot\CrispShot.exe`).
3. Run it. CrispShot appears in the system tray.

### Option 2 - Build from source

Requirements:
- Windows 10/11
- [.NET 10 SDK](https://dotnet.microsoft.com/download)

```powershell
git clone https://github.com/syphon161/CrispShot.git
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

Available options:

- **Hotkey** - choose your preferred modifier + key combination
- **Save folder** - default: `Pictures\Screenshots`
- **Editor toolbar** - show annotation tools after selection, or use quick-copy mode
- **Autostart** - start CrispShot with Windows

If a legacy `WinShiftSClone` settings file exists, CrispShot attempts to migrate it automatically on first launch.

## Project Structure

```text
CrispShot/
├── Program.cs             # App entry point, tray lifecycle, hotkey wiring
├── OverlayForm.cs         # Capture overlay, selection UI, annotations, OCR/export
├── HotkeyManager.cs       # Global hotkey registration (Win32)
├── HotkeySettingsForm.cs  # Settings dialog
├── Settings.cs            # JSON settings, autostart, legacy migration
├── app.ico                # Application icon
└── assets/icon/           # Exported icon assets
```

For a technical overview, see [ARCHITECTURE.md](ARCHITECTURE.md).

## Privacy

- OCR runs locally via `Windows.Media.Ocr`.
- Screenshots are processed on your machine.
- No telemetry and no cloud upload.

## License

[MIT](LICENSE)
