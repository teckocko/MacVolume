# MacVolumeMinimal

A lightweight **Windows 10 & Windows 11** system tray utility that adds a compact, classic macOS-style vertical volume slider with native Windows visuals. Zero external dependencies—single C# file.

## Download

Grab `MacVolumeMinimal.exe` from the [**Latest Release**](https://github.com/teckocko/MacVolume/releases/latest).

## Features

- Works on **Windows 10 and Windows 11** (uses standard Windows Core Audio, DWM, and `.NET Framework 4.x`)
- Compact vertical volume bar centered directly above the tray icon
- Instant pop-up with click-to-toggle (click once to show, click again to hide)
- Native Windows tray icons (read-only from `SndVolSSO.dll`) and live **Dark/Light**, **Accent Color**, and **Taskbar Accent (`ColorPrevalence`)** theme sync
- Built-in playback device switcher (`^` button at the top and in the right-click menu)
- Mouse drag, scroll wheel, keyboard (`Up`/`Down`/`M`/`Esc`), and **Start with Windows** toggle

## Usage

1. Download and run `MacVolumeMinimal.exe` (pin the icon to your taskbar if it starts in the `^` overflow tray).
2. *(Optional)* Right-click the tray icon → **Start with Windows**.
3. *(Optional)* On Windows 10, hide the built-in volume icon under **Settings → Personalization → Taskbar → Turn system icons on or off → Volume → Off**.

## Build from Source

Compiles with the .NET Framework 4.x compiler built into Windows 10 & 11:

```powershell
& "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" `
  /nologo /target:winexe /optimize+ `
  /out:MacVolumeMinimal.exe `
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
  MacVolumeMinimal.cs
```
