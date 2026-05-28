# TextLift

> Lift text off your screen with a hotkey. Local OCR for 100+ languages — no cloud, no sign-up.

A lightweight Windows desktop app: press a global hotkey, drag a box, get the text in your clipboard. Optionally pops up an editable notepad-like window with the result.

OCR runs locally via [Tesseract](https://github.com/tesseract-ocr/tesseract) (`tessdata_best` models). Language files download on demand from the official tessdata repo — no installer privileges, no Windows feature packs.

## Features

- **Global hotkey** — default `Ctrl + Shift + G`, rebindable
- **Multi-language OCR** — recognize multiple languages in one pass (e.g. `eng+tha`)
- **Auto-download language data** — fetch `.traineddata` files from inside the app, no admin needed
- **Result window** — view, edit, save, re-copy the text after each grab
- **Toast notification** with preview text
- **System tray** — runs quietly in the background
- **Start with Windows** option
- **Offline & private** — all OCR runs on your machine, nothing is sent anywhere
- **Built-in image preprocessing** — auto-upscale, dark-theme detection + invert, Otsu binarization for better accuracy on screen text

## Install

Grab the latest release from the [Releases](https://github.com/EakZer01/TextLift/releases) page, extract the zip anywhere, and run `TextLift.exe`.

Requirements:
- Windows 10 or 11 (x64 or x86)
- .NET Framework 4.8 (pre-installed on Win10 1903+)

On first launch the Settings window opens. Pick one or more OCR languages and click **Download** — language data lands in `%AppData%\TextLift\tessdata\`.

## Usage

1. Press `Ctrl + Shift + G` (or right-click tray icon → **Grab Now**)
2. Drag a rectangle around the text you want
3. Text is copied to clipboard + result window opens for editing
4. Press `Esc` while dragging to cancel

## Settings

| Setting | Default |
|---|---|
| Hotkey | `Ctrl + Shift + G` |
| OCR languages | `eng` |
| Start with Windows | off |
| Show toast after copy | on |
| Open result window after grab | on |
| Run in system tray | on |

Settings persist at `%AppData%\TextLift\settings.json`.

## Build from source

Requirements: Visual Studio 2022 (Workload: **.NET desktop development**).

```powershell
git clone https://github.com/EakZer01/TextLift.git
cd TextLift
msbuild TextLift.csproj /t:Restore
msbuild TextLift.csproj /p:Configuration=Release
```

Output goes to `bin/Release/`. NuGet pulls in `Tesseract` (5.2.0) and `Newtonsoft.Json` (13.0.3) automatically.

## Distributable output

The `bin/Release/` folder is self-contained. Ship these files together:

```
TextLift.exe
TextLift.exe.config
Tesseract.dll
Newtonsoft.Json.dll
x64/leptonica-1.82.0.dll
x64/tesseract50.dll
x86/leptonica-1.82.0.dll
x86/tesseract50.dll
```

The `x64/` and `x86/` subfolders **must** stay adjacent to the exe — Tesseract loads native binaries from there based on process architecture.

A PowerShell helper at [`scripts/build-release.ps1`](scripts/build-release.ps1) packs everything into a zip.

## Architecture

```
TextLift/
├── App.xaml(.cs)                Entry point, tray icon, hotkey wiring
├── Core/
│   ├── HotkeyManager.cs         RegisterHotKey via P/Invoke + WM_HOTKEY hook
│   ├── ScreenCaptureService.cs  Region capture, DPI-aware, virtual-screen aware
│   ├── OcrService.cs            Tesseract wrapper with preprocessing pipeline
│   ├── TessdataManager.cs       Language file download + storage
│   ├── ClipboardService.cs      STA-thread clipboard set with retry
│   ├── SettingsService.cs       JSON persistence
│   └── StartupService.cs        HKCU Run registry entry
├── Models/AppSettings.cs
└── Windows/
    ├── OverlayWindow            Transparent fullscreen selection
    ├── SettingsWindow           Multi-select language list, hotkey rebind, options
    ├── ToastWindow              Bottom-right fade-in notification
    └── ResultWindow             Notepad-like editor with the grabbed text
```

The OCR preprocessing pipeline (significantly improves accuracy on screen text):
1. Integer upscale (2×–6×) toward ~2400 px on the longest side with bicubic — capped so tiny grabs don't blur
2. Grayscale + dark-theme detection (mean brightness < 128) → invert if dark
3. Keep high-resolution grayscale (no hard threshold) so Tesseract's adaptive binarizer preserves thin strokes
4. Add a white quiet-zone margin around the image
5. Tesseract LSTM-only, auto page-segmentation (single line vs block), `preserve_interword_spaces=1`

## Languages supported

English, Thai, Japanese (+vertical), Korean, Chinese (Simplified & Traditional), French, German, Spanish, Russian, Arabic, Vietnamese, Italian, Portuguese, Dutch.

More can be added by editing `KnownLanguages` in [`Core/TessdataManager.cs`](Core/TessdataManager.cs) — any code with a `.traineddata` file in [`tessdata_best`](https://github.com/tesseract-ocr/tessdata_best) works.

## License

MIT
