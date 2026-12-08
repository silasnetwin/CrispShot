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

- **No heavy editor** - capture, mark up, and export in one flow
- **Always ready** - lives in the tray with a global hotkey
- **Local-first** - screenshots and OCR stay on your machine
- **Simple by default** - quick copy mode for one-step captures, editor mode when you need tools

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
CrispShot watches `%AppData%\CrispSuite\active-plugins.json` and loads every entry with `targetApp: "CrispShot"` and `enabled: true` (built-in plugins such as macOS Frame stay available as before). Entries whose `scriptOrPayload` is a JSON action appear in the editor toolbar and run without recompiling CrispShot.

Supported actions:

| Action | Behaviour |
|---|---|
| `powershell` | Saves the screenshot as a temporary PNG and runs a `.ps1` from `%AppData%\CrispSuite\plugins\<id>\`. The PNG path is passed as `{imagePath}`. A path to a new image on stdout is loaded into the editor; other text is copied to the clipboard. |
| `process` | Runs a CLI tool and passes `{imagePath}`. Same stdout handling as `powershell`. |
| `openUrl` | Opens a URL (tokens allowed, for example a file URL with `{imagePath}`). |
| `copyText` | Copies configured text to the clipboard. |

Placeholders available in scripts, arguments, URLs and text: `{imagePath}`, `{imageFileName}`, `{imageName}`, `{pluginDir}`, `{date}`.

Example entry:

```json
{
  "id": "my-filter",
  "name": "My Filter",
  "targetApp": "CrispShot",
  "version": "1.0.0",
  "entryType": "command",
  "scriptOrPayload": "{\"action\":\"powershell\",\"scriptFile\":\"filter.ps1\"}",
  "enabled": true
}
```

The matching `%AppData%\CrispSuite\plugins\my-filter\filter.ps1` receives the image path as its first argument:

```powershell
param([string]$imagePath)
# ... process $imagePath and save $out ...
Write-Output $out   # load new image into the editor
# or: Write-Output "text to copy"
```

Up to three dynamic plugins are shown directly in the editor toolbar; additional plugins are available from the **PL** button next to them. The watcher uses a 250 ms debounce and is completely idle when the manifest does not change.

### Windows Integration
- Native **WinForms** app
- **Per-monitor DPI awareness** (crisp on high-DPI setups)
- **System tray** menu for quick access
- **Light & dark mode** (`System` / `Light` / `Dark`) with an Apple-inspired light appearance
- **Built-in auto-updater** (checks GitHub releases and can install the latest version)
- Settings stored locally in `%AppData%\CrispShot\settings.json`

## Workflow

1. Press your global hotkey (or click the tray icon).
2. Select the area you want to capture.
3. Optionally annotate (draw, add text, pixelate, undo).
4. Copy, save, or run OCR.
5. CrispShot closes the overlay and gets out of your way.

## Keyboard & Mouse

| Action | Input |
|---|---|
| Open capture overlay | Global hotkey (default: `Ctrl + Shift + S`) |
| Capture from tray | Left-click or double-click the tray icon |
| Open settings | Tray icon -> *Einstellungen...* |
| Uninstall | Tray icon -> *Deinstallieren...* (optionally removes app data/autostart) |
| Open screenshots folder | Tray icon -> *Screenshot-Ordner öffnen* |
| Select area | Click and drag |
| Adjust selection | Drag selection handles |
| Copy screenshot | `Ctrl + C`, `Enter`, or toolbar **Copy** |
| Save screenshot | `Ctrl + S` or toolbar **Save** |
| Undo last annotation | `Ctrl + Z` |
| Run OCR | Toolbar **OCR** |
| Cancel capture | `Esc` |

> **Tip:** If you mostly take quick snippets, enable **Quick Copy Mode** in settings to skip the editor toolbar and copy the selection immediately.

## Install

### Option 1 - Download (recommended)

1. Download the latest `CrispShot.exe` from the [Releases](../../releases) page.
2. Place it somewhere permanent (for example `C:\Tools\CrispShot\CrispShot.exe`).
3. Launch it - CrispShot will appear in the system tray.

CrispShot checks for updates automatically (can be disabled in settings). You can also use the tray menu -> *Nach Updates suchen...*.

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

Publish a single-file executable (framework-dependent):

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

You can configure:

- **Hotkey** - custom modifier + key combination
- **Save folder** - default: `Pictures\Screenshots`
- **Editor toolbar** - show annotation tools after selection, or use quick-copy mode
- **Autostart** - launch CrispShot with Windows
- **Appearance** - `System`, `Light`, or `Dark` (System follows the Windows app theme automatically)
- **Auto-update** - automatically check for new GitHub releases on startup (can be disabled)

> CrispShot also attempts to migrate legacy settings from the old `WinShiftSClone` settings location on first launch (when available).

## Uninstall

Use the tray menu -> *Deinstallieren...*. CrispShot asks whether to remove app data (`%AppData%\CrispShot`, settings) and removes the autostart entry. Your screenshots folder is not deleted. Delete `CrispShot.exe` manually afterwards.

## Project Structure

```text
CrispShot/
├── Program.cs             # App entry point, tray lifecycle, hotkey wiring
├── OverlayForm.cs         # Overlay UI, selection, annotations, OCR/export
├── PluginRuntime.cs       # Built-in flags + dynamic file-based plugin host
├── HotkeyManager.cs       # Global hotkey registration (Win32)
├── HotkeySettingsForm.cs  # Settings dialog
├── Settings.cs            # JSON settings, autostart, migration
├── Theme.cs               # Light/dark theme palettes and system-theme resolver
├── UpdateManager.cs       # GitHub release check + auto-update installer
├── app.ico                # Application icon
└── assets/icon/           # Exported icon assets
```

For implementation details, see [ARCHITECTURE.md](ARCHITECTURE.md).

## Privacy

- OCR is performed locally using `Windows.Media.Ocr`.
- Screenshots are processed on your machine.
- No telemetry.
- No cloud uploads.

## License

This project is licensed under the [MIT License](LICENSE).