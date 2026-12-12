<p align="center">
  <img src="assets/icon/logo.png" width="128" height="128" alt="CrispShot logo">
</p>

<h1 align="center">CrispShot</h1>

<p align="center">
  <strong>A fast, lightweight screenshot tool for Windows with built-in annotation and offline OCR.</strong>
</p>

<p align="center">
  <a href="https://dotnet.microsoft.com/"><img src="https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white" alt=".NET 10"></a>
  <a href="https://www.microsoft.com/windows"><img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?logo=windows11&logoColor=white" alt="Windows 10/11"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-2ea44f" alt="MIT License"></a>
  <img src="https://img.shields.io/badge/OCR-Offline%20(Windows%20Media%20OCR)-0B7285" alt="Offline OCR">
  <img src="https://img.shields.io/badge/App-Tray--first-111827" alt="Tray first">
</p>

<p align="center">
  CrispShot is a native Windows screenshot utility built with .NET and WinForms.<br>
  It stays in the system tray, opens instantly with a global hotkey, and gives you a clean capture-to-clipboard workflow without unnecessary overhead.
</p>

---

## Why CrispShot?

CrispShot is designed for people who take screenshots often and want the process to feel immediate:

- **No heavy editor** — capture, mark up, and export in one flow
- **Always ready** — lives in the tray with a global hotkey
- **Local-first** — screenshots and OCR stay on your machine
- **Simple by default** — quick copy mode for one-step captures, editor mode when you need tools

## Features

### Capture
- **Global hotkey** (default: `Ctrl + Shift + S`, configurable)
- **Tray-based capture** (left-click or double-click the tray icon)
- **Region selection** with precise resize handles
- **Window-aware selection** support
- **Full virtual screen capture** across monitors

### Annotation & Editing
- **Pen** for freehand drawing
- **Arrow** for pointing out details
- **Rectangle** for highlights and framing
- **Text** annotations
- **Pixelate** tool for censoring sensitive content
- **Undo** support (`Ctrl + Z`)
- Adjustable color and stroke thickness

### Export & Productivity
- **Copy to clipboard** (`Ctrl + C` or `Enter`)
- **Save as PNG** (`Ctrl + S`)
- **Offline OCR** via Windows Media OCR (copies recognized text to clipboard)
- **Quick Copy Mode** for instant clipboard captures
- **Custom save folder**
- **Open screenshots folder** directly from the tray menu
- **Optional autostart** with Windows

### Plugins

CrispShot watches `%AppData%\CrispSuite\active-plugins.json` and loads entries with `targetApp: "CrispShot"` and `enabled: true`.

Supported actions include:

| Action | Behavior |
|---|---|
| `powershell` | Saves the screenshot as a temporary PNG and runs a `.ps1` script from the plugin folder (image path passed as `{imagePath}`) |
| `process` | Runs a CLI tool and passes `{imagePath}` |
| `openUrl` | Opens a URL (tokens allowed, e.g. `{imagePath}`) |
| `copyText` | Copies configured text to the clipboard |

Available placeholders: `{imagePath}`, `{imageFileName}`, `{imageName}`, `{pluginDir}`, `{date}`

### Windows Integration
- Native **WinForms** app
- **Per-monitor DPI awareness**
- **System tray** menu for quick access
- **Light & dark mode** (`System` / `Light` / `Dark`)
- **Built-in auto-updater** (GitHub releases, SHA-256 verified)
- Local settings stored in `%AppData%\CrispShot\settings.json`

## Workflow

1. Press your global hotkey (or click the tray icon)
2. Select the area you want to capture
3. Optionally annotate (draw, add text, pixelate, undo)
4. Copy, save, or run OCR
5. CrispShot closes the overlay and gets out of your way

## Keyboard & Mouse

| Action | Input |
|---|---|
| Open capture overlay | Global hotkey (default: `Ctrl + Shift + S`) |
| Capture from tray | Left-click or double-click the tray icon |
| Open settings | Tray icon → *Settings...* |
| Open screenshots folder | Tray icon → *Open screenshots folder* |
| Select area | Click and drag |
| Adjust selection | Drag selection handles |
| Copy screenshot | `Ctrl + C`, `Enter`, or toolbar **Copy** |
| Save screenshot | `Ctrl + S` or toolbar **Save** |
| Undo last annotation | `Ctrl + Z` |
| Run OCR | Toolbar **OCR** |
| Cancel capture | `Esc` |

> **Tip:** If you mostly take quick snippets, enable **Quick Copy Mode** in settings to skip the editor toolbar and copy the selection immediately.

## Installation

### Option 1 — Download (recommended)

1. Install the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64) if it is not already present
2. Download the latest `CrispShot.exe` from the [Releases](https://github.com/silasnetwin/CrispShot/releases) page
3. Place it somewhere permanent (for example `C:\Tools\CrispShot\CrispShot.exe`)
4. Launch it - CrispShot will appear in the system tray

CrispShot can check for updates automatically (configurable in settings). You can also trigger update checks from the tray menu.

### Option 2 — Build from source

**Requirements**
- Windows 10/11
- [.NET 10 SDK](https://dotnet.microsoft.com/download)

```powershell
git clone https://github.com/silasnetwin/CrispShot.git
cd CrispShot
dotnet build -c Release
```

Run locally:

```powershell
dotnet run -c Release
```

Run the smoke tests (DPAPI, settings serialization, update classification):

```powershell
dotnet run --project tools/SmokeTest/SmokeTest.csproj -c Release
```

Publish the framework-dependent single-file executable used for releases (about 25 MB, requires the .NET 10 Desktop Runtime):

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o ./publish
```

Output:

```text
./publish/CrispShot.exe
```

## Settings

Settings are stored at:

```text
%AppData%\CrispShot\settings.json
```

Configurable options include:
- **Hotkey** (custom modifier + key)
- **Save folder** (default: `Pictures\Screenshots`)
- **Editor toolbar** / Quick Copy Mode
- **Autostart** with Windows
- **Appearance** (`System`, `Light`, `Dark`)
- **Auto-update** checks
- **Upload target** (Webhook, Nextcloud, S3-compatible; optional)

Upload credentials (webhook URL/headers, Nextcloud app password, S3 secret key) are encrypted with Windows DPAPI for the current user before they are written to `settings.json`.

## Project Structure

```text
CrispShot/
├── Program.cs             # App entry point, tray lifecycle, hotkey wiring
├── OverlayForm.cs         # Overlay UI, selection, annotations, OCR/export
├── PluginRuntime.cs       # Built-in and dynamic file-based plugin host
├── HotkeyManager.cs       # Global hotkey registration (Win32)
├── HotkeySettingsForm.cs  # Settings dialog
├── Settings.cs            # JSON settings, autostart, migration
├── SecretProtection.cs    # DPAPI encryption for stored credentials
├── Theme.cs               # Light/dark theme palettes and system-theme resolver
├── UpdateManager.cs       # GitHub release check + SHA-256 verified auto-updater
├── tools/SmokeTest/       # Dependency-free smoke tests
├── app.ico                # Application icon
└── assets/icon/           # Exported icon assets
```

For implementation details, see [ARCHITECTURE.md](ARCHITECTURE.md).

## Privacy

- OCR is performed locally using `Windows.Media.Ocr`
- Screenshots are processed on your machine
- No telemetry
- No uploads unless you configure a target; uploads go directly to the target you choose

## License

[MIT](LICENSE)
