# ARCHITECTURE.md - CrispShot (Clean-Room Snipping Overlay)

## Scope
This project is a **clean-room reimplementation** of the observable behavior of the Windows screen clipping overlay (`Win + Shift + S`). It was built from black-box behavioral goals plus static-analysis evidence extracted with the REA MCP server (Ghidra provider). No Microsoft source code or decompiled code was copied into this implementation.

## REA Analysis Evidence (source artifacts)

Analyzed local copies (never modified originals):
- `<Windows SystemApps>\MicrosoftWindows.Client.Core_cw5n1h2txyewy\ScreenClippingHost.exe`
  - copied to `(local analysis copy, not included in repo)`
  - SHA-256: `73f46e2726b826bbf154263be5750abecd6c4cb0fa8d2308a64bc0983455af8f`
  - PE x86_64, Ghidra analysis (rea-agents 7.0.0, Ghidra 12.2)
- `<Windows SystemApps>\MicrosoftWindows.Client.Core_cw5n1h2txyewy\ScreenClipping.dll`
  - copied to `(local analysis copy, not included in repo)`
  - SHA-256: `5b92b3d9c8bd63dab150f3c5cf7848ae0e09e79c43e99c2409d2442ede255779`
  - PE x86_64, Ghidra analysis

## Findings (strictly separated)

### Confirmed Facts (with function names/offsets)

#### 1) Host bootstrap / entry chain (ScreenClippingHost.exe)
- `FUN_140001010` (0x140001010, size 0x55 bytes, contains string xref at 0x140001019) decompiled by REA/Ghidra:
  - `LoadLibraryExW(L"ScreenClipping.dll", NULL, 0)`
  - `GetProcAddress(hModule, "StartApplication")`
  - `RoInitialize(1)` (single-threaded WinRT init)
  - calls `StartApplication()`
- String evidence: `"ScreenClipping.dll"` at 0x140002200 (UTF-16), referenced by 0x140001019.
- Caller: `FUN_1400011a0` (0x1400011a0) calls `FUN_140001010`; `FUN_1400011a0` shows CRT startup pattern (`_initterm_e/_initterm`, startup lock).

#### 2) DLL application startup (ScreenClipping.dll)
- Export/procedure `StartApplication` (0x180071a30): allocates object (`Platform::Details::Heap::Allocate`), constructs via `FUN_18008b6b0` (0x18008b6b0), calls `FUN_180071a8c` (0x180071a8c), then `FUN_18002f1f0` (0x18002f1f0).
- `FUN_180071a8c` (0x180071a8c): activates `Windows.UI.Xaml.Application` via `GetActivationFactoryByPCWSTR(L"Windows.UI.Xaml.Application", ...)` and invokes vtable+0x38 (XAML app start pattern). Confirms XAML/WinRT app model.

#### 3) Screen capture APIs / capture pipeline
- `FUN_180075024` (0x180075024) activates `L"WindowsUdk.Graphics.Capture.DisplayCapture"` (string at 0x1801316d0 referenced by 0x18007505c/0x180075063) via activation factory and QIs interface (GUID at DAT_180130e08), stores singleton with interlocked refcount (DAT_1801848e0/8e8).
- `FUN_1800a6164` (0x1800a6164) activates `Windows.Graphics.Capture.Direct3D11CaptureFramePool` (string at 0x180131e20 referenced by 0x1800a618e/0x1800a6195) and QIs/stores (DAT_180184800/808).
- `FUN_180067c10` (0x180067c10, "ScreenCapturer::CaptureSingleFrame" string at 0x180130de0 referenced by 0x180067c4e/0x180067c55): logs ETW event, calls `FUN_1800a656c` (0x1800a656c, guards double-start with `_CxxThrowException`), sets flag `param_1+0x6d=1`, calls `FUN_180067d38`.
- Imports present in strings: `CreateDirect3D11DeviceFromDXGIDevice` (0x18016fe58), `CreateDirect3D11SurfaceFromDXGISurface` (0x18016fe80).
- D2D/bitmap pipeline strings: `GraphicsCaptureHelper::CreateNewD2DRenderTarget - START/END`, `GraphicsCaptureHelper::ClipCaptureToD2DBitmap`, `GraphicsCaptureHelper::EncodeD2DBitmapToInMemoryStream - START/END`.

#### 4) Selection clipping / rendering (D2D)
- `FUN_18007e860` (0x18007e860, "GraphicsCaptureHelper::ClipCaptureToD2DBitmap" referenced by 0x18007e8d7/0x18007e8de): logs ETW start/end, computes clip rect from `Windows::Foundation::Rect` (`Right::get`, `Bottom::get`), sets up D2D transform, calls D2D device-context vtable methods (BeginDraw @ +0x180, set transform/props @ +0x178/+0x140, DrawImage @ +0xd0, EndDraw @ +0x148, error check @ +0x188). This confirms D2D render-target based clipping of captured frame to selected bounds.

#### 5) Clipboard export
- `FUN_180088530` (0x180088530, "ClipboardSetContentWithRetries - Setting data package" at 0x18013b530): logs and calls `FUN_180077a84`.
- `FUN_180077a84` (0x180077a84): activates `Windows.ApplicationModel.DataTransfer.Clipboard` via `GetActivationFactoryByPCWSTR(L"Windows.ApplicationModel.DataTransfer.Clipboard", ...)` and invokes vtable+0x38 (SetContent-style call).
- `FUN_18011a8f9` (0x18011a8f9): handles clipboard COM exceptions; logs "Clipboard busy, retrying...", "Final attempt failed", "Unknown ComException"; retries with delays from table at `DAT_18013ce50`.
- Strings confirm `Windows.ApplicationModel.DataTransfer.DataPackage` (0x18012f6d0) and metadata additions (`AddDisplayInfoToDataPackage`, `AddUserActivityToDataPackage`).

#### 6) UI / overlay / selection modes
- XAML/WinRT UI strings: `Windows.UI.Xaml.*`, `ScreenClippingControl.OverlayShadow.xaml` (0x180138740), `ScreenClippingTypeSelectionControl.Overlay.xaml` (0x18013a6f0).
- Mode/viewmodel strings: `RectangularClip`, `FreeformClip`, `WindowClip` (0x18012e5d8), `FullscreenClip`; `ScreenClippingViewModel`, `ScreenClippingTypeSelectionControlViewModel`.
- Interaction strings: `ScreenClippingViewModel::PointerPressed - Should not start rectangular clipping` (xref 0x18003a928 -> proc around 0x18003a928), `OnEscapePressed - Start` (0x180140168, xref -> FUN_1800e9e10 @ 0x1800e9e10 calling FUN_1800ec64c).
- DWM usage: import `DwmGetWindowAttribute` / `dwmapi.dll` (strings 0x180170556/0x18017056c) - consistent with window-bounds detection for window snip.

### Hypotheses (inferred, not fully proven by decompilation)
- **Activation mechanism (Win+Shift+S):** The hotkey is likely registered/handled by Windows Shell/Explorer or system input components, which then launch `ScreenClippingHost.exe`. This binary is a host that bootstraps `ScreenClipping.dll::StartApplication`; no `RegisterHotKey`/hotkey-registration string was found in the analyzed exe/dll. (Evidence is negative-within-binary only.)
- **Capture path:** `WindowsUdk.Graphics.Capture.DisplayCapture` + `Direct3D11CaptureFramePool` suggests modern capture (Windows.Graphics.Capture/UDK) rather than GDI BitBlt; exact call sequence between FUN_180067c10/FUN_1800a656c/FUN_180067d38 and frame-pool callbacks was not fully traced.
- **Window mode:** `DwmGetWindowAttribute` import and `WindowClip`/window-selection strings suggest window bounds are resolved via DWM extended frame bounds; exact function using it was not decompiled.
- **Freeform selection:** presence of `IsFreeformScreenClipPathVisible`/FreeformClip strings implies path clipping; exact geometry pipeline not fully traced.

### Unknowns
- Exact XAML control tree and visual composition (XAML resources are packaged inside app package; only string references were observed in the DLL).
- Full state machine for mode switching, pointer/keyboard transitions, and multi-monitor behavior.
- Exact DataPackage contents (bitmap format, metadata fields) beyond logged function names.
- Whether capture uses DXGI Desktop Duplication as fallback or exclusively Windows.Graphics.Capture/UDK in this build.
- The meaning of some vtable offsets (inferred from WinRT patterns, not symbol-resolved).

## Clean-room implementation mapping

| Observed behavior (REA evidence) | Clone component (`./CrispShot`) |
|---|---|
| Host launches overlay app (ScreenClippingHost.exe -> ScreenClipping.dll StartApplication) | `Program.cs` launches `OverlayForm` (single-process clone; same user-visible entry) |
| XAML dark overlay over screen (OverlayShadow/Overlay strings) | `OverlayForm`: captures virtual screen, draws darkened bitmap (`CreateDarkened`, alpha 120 black) over full virtual bounds |
| Rectangular selection mode (`RectangularClip` strings/viewmodel) | `ClipMode.Rectangular` + mouse drag -> `NormalizeRect`, bright region drawn via `DrawBrightRect` |
| Freeform selection mode (`FreeformClip` strings) | `ClipMode.Freeform` + freehand point list -> `GraphicsPath` clip, copied as clipped bitmap |
| Window selection mode (`WindowClip` string, `DwmGetWindowAttribute` import) | `ClipMode.Window` + `EnumWindows` Z-order scan + `DwmGetWindowAttribute(DWMWA_EXTENDED_FRAME_BOUNDS)` (same API observed) with `GetWindowRect` fallback; does **not** filter borderless/WS_POPUP fullscreen windows |
| Fullscreen selection (`FullscreenClip` strings) | `ClipMode.Fullscreen` selects full virtual screen or the monitor under cursor/click (multi-monitor aware) |
| Clipboard copy with retry (`ClipboardSetContentWithRetries`, FUN_180088530/FUN_180077a84/FUN_18011a8f9) | `CopyToClipboardWithRetry()` sets `DataObject` image + PNG stream, retries on `ExternalException` with delay table |
| Escape cancels (`OnEscapePressed` FUN_1800e9e10) | `ProcessCmdKey` handles Escape -> `Cancel()` |
| D2D clip-to-bitmap (`GraphicsCaptureHelper::ClipCaptureToD2DBitmap` FUN_18007e860) | GDI+ `Graphics.DrawImage`/`SetClip` to produce selected bitmap (different API, same result) |
| Capture (`ScreenCapturer::CaptureSingleFrame`, DisplayCapture/FramePool) | `CopyFromScreen` capture of virtual screen (different API, same observable result) |

## Build & run
```powershell
cd ./CrispShot
dotnet build -c Release
dotnet run -c Release
```
Hotkeys in clone: drag to select, `Enter` copy, `Esc` cancel, `R/F/W/S` switch Rect/Free/Window/Fullscreen.

## Notes
- This is a behavioral clone for analysis/demonstration, not a binary-compatible replacement.
- The real Windows implementation is a packaged XAML/WinRT app using Windows.Graphics.Capture/UDK + D2D; this clone uses WinForms/GDI+ for portability and simplicity.

## Erweiterung: Tray-Betrieb & konfigurierbarer globaler Hotkey

### Neue Komponenten
- `Program.cs` / `TrayApplicationContext`: startet ohne Hauptfenster, erstellt `NotifyIcon` im System-Tray, Kontextmenü (**Screenshot aufnehmen**, **Einstellungen...**, **Beenden**). Linksklick/Doppelklick auf Tray-Icon startet direkt die Aufnahme. Verhindert parallele Overlay-Instanzen.
- `HotkeyManager.cs`: Win32-Hotkey-Verwaltung über verstecktes `NativeWindow` (message-only handle) für `WM_HOTKEY` (0x0312). Registriert/deregistriert via `RegisterHotKey`/`UnregisterHotKey` (user32.dll, `MOD_NOREPEAT`). Fehlerfall (z. B. Hotkey bereits von Windows/App belegt, Win32 1409) wird als verständliche Meldung zurückgegeben; kein Absturz.
- `Settings.cs` / `SettingsStore`: persistiert `AppSettings` als JSON unter `%AppData%\CrispShot\settings.json` (`Hotkey` + `SaveFolder` + `AutoStart` + `QuickCopyMode`). Legacy-Format (nur Hotkey) wird beim Laden weiterhin akzeptiert. Default beim ersten Start: `Ctrl + Shift + S`, Editor-Leiste aktiv, Speicherordner `Bilder\Screenshots`.
- `HotkeySettingsForm.cs`: Einstellungen für Hotkey, Standard-Speicherordner, Editor-Leiste/Schnellmodus und Autostart. Hotkey-Erfassung nur bei Fokus im Hotkey-Feld (kollidiert nicht mit Ordner-Eingabe).
- `AutoStartManager`: setzt/entfernt Autostart sauber unter `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (`CrispShot`).

### Design-Entscheidungen (clean-room)
- Default `Ctrl+Shift+S` statt `Win+Shift+S`, da `Win+Shift+S` systemseitig vom Windows-Shell-Snipping belegt sein kann; die REA-Analyse zeigte den Host nur als Bootstrap (`StartApplication`), nicht als Hotkey-Registrierer.
- Hotkey-Registrierung ist bewusst austauschbar, damit Nutzer eine konfliktfreie Kombination wählen können (z. B. `Ctrl+Alt+S`, `F9`).
- Overlay-Erfassung bleibt on-demand (Tray/Hotkey startet `OverlayForm`), kein dauerhaft sichtbares Fenster.

## Fix: Vollbild-Fenster / Fullscreen-Capture

### Problem
Bei aktivem Vollbild-/Borderless-Fullscreen-Fenster (Video, Spiel, Browser-Fullscreen) konnte das Overlay hinter dem Fenster bleiben oder die Aufnahme den falschen Moment erwischen.

### Umsetzung
- **Capture vor Overlay-Anzeige (`Program.cs`):** `OverlayForm.CaptureVirtualScreen()` wird im Hotkey-/Tray-Callback ausgeführt, bevor das Overlay erstellt/angezeigt wird. Dadurch wird der sichtbare Zustand des Vollbildfensters eingefroren.
- **Foreground-Erzwingung (`OverlayForm.ForceToForeground`):** beim Anzeigen wird das Overlay aktiv in den Vordergrund geholt: `ShowWindow(SW_SHOW)`, `SetWindowPos(HWND_TOPMOST, ..., SWP_SHOWWINDOW)`, `AllowSetForegroundWindow(ASFW_ANY)`, `AttachThreadInput` zum aktuellen Foreground-Thread, dann `BringWindowToTop` + `SetForegroundWindow` + `SetActiveWindow` + `SetFocus`, anschließend nochmals `SetWindowPos(HWND_TOPMOST)`. Das ergänzt das TopMost-Style-Flag.
- **Fullscreen-Modus:** Klick auf den `Full`-Button nimmt den Monitor auf, auf dem sich Maus/Toolbar befinden (`Screen.FromPoint`). Klick auf einen Monitor im Fullscreen-Modus nimmt ebenfalls den angeklickten Monitor. Tastatur-Modus `S` wählt initial den Monitor unter dem Cursor; Bestätigung übernimmt den kompletten Monitor-Ausschnitt.
- **Fenster-Modus (`EnumWindows`):** keine Filterung nach `WS_POPUP`/rahmenlos. Dadurch werden Borderless-Fullscreen-Fenster (typisch `WS_POPUP`, Bounds == Monitor-Bounds) nicht ausgeschlossen. Gefiltert werden nur unsichtbare/iconified/tool/cloaked Fenster.

## Pro-Upgrade: Editor, Speichern, Benachrichtigung

### Auswahl-Workflow
- **Schnell-Modus (optional):** wenn QuickCopyMode aktiv ist, verhält sich die App wie bisher: Auswahl -> direkt in Zwischenablage kopieren -> schließen.
- **Editor-Modus (Standard):** nach finaler Auswahl (Rect/Freeform/Window/Fullscreen) bleibt das Overlay offen und zeigt unterhalb der Auswahl eine abgerundete dunkle Action-Toolbar.

### Editor-Toolbar (OverlayForm)
- Werkzeuge: **Stift (Freihand)**, **Pfeil**, **Rechteck-Rahmen**, **Zensieren/Pixelate**, **Text (T)**.
- Farben: Rot, Gelb, Grün, Blau.
- Strichstärke: 3 Stufen.
- Aktionen: **Rückgängig** (Ctrl+Z), **Speichern** (Ctrl+S), **OCR / Text kopieren**, **Kopieren & Schließen** (Enter oder Häkchen).
- Annotationen werden vor dem Kopieren/Speichern in die finale Bitmap gerendert. Pixelate wird durch Downscale/Upscale (Nearest-Neighbor) auf den markierten Bereich angewendet.
- Freeform-Auswahl bleibt beim Export als transparent beschnittene PNG/Bitmap erhalten.

### Text-Annotation
- Bei aktivem Text-Werkzeug öffnet ein Klick im Auswahlbereich ein kleines, rahmenloses TextBox-Eingabefeld in gewählter Farbe/Schriftgröße (skaliert mit Strichstärke).
- Enter oder Klick außerhalb übernimmt den Text als TextAnnotation (rückgängig über Ctrl+Z). Esc bricht nur die Texteingabe ab (Overlay bleibt offen).
- Text wird beim Rendern mit dunkler Kontur/Schlagschatten gezeichnet (lesbar auf hellem und dunklem Hintergrund).

### OCR (offline, Windows.Media.Ocr)
- Projektziel: 
et10.0-windows10.0.19041.0 (WinRT-APIs ohne extra NuGet-Pakete).
- OCR-Button rendert den aktuellen Auswahlbereich (RenderResult, ohne UI-Rahmen) als GDI-Bitmap, konvertiert zu Windows.Graphics.Imaging.SoftwareBitmap (BGRA8, Premultiplied) und erkennt Text via Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages() (Fallback: n-US, de-DE).
- Ergebnis wird mit Retry-Logik in die Zwischenablage kopiert; Overlay schließt bei Erfolg. Bei leerem Ergebnis zeigt das Tray eine Hinweismeldung.
- OCR läuft sync/wait, UI bleibt responsiv; Bitmap/SoftwareBitmap werden sauber disposed.

### Speichern / Benachrichtigung / Icon
- **Speichern:** PNG direkt in konfigurierbaren Ordner (Default: Bilder\Screenshots\Screenshot_YYYY-MM-DD_HH-mm-ss.png), Dateiname wird bei Kollision hochgezählt.
- **Benachrichtigung:** nach Kopieren/Speichern/OCR zeigt das Tray-Icon ein kurzes Balloon-Tip (Screenshot in Zwischenablage kopiert / Speicherpfad / OCR-Status).
- **App-Icon:** eigenes programmatisch gezeichnetes Vektor-Style-Icon (dunkles abgerundetes Quadrat, Auswahl-Ecken, Akzentlinie) für Tray und Overlay-Fenster (AppIconFactory).

