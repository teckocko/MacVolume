# MacVolumeMinimal

A lightweight Windows 10 system tray utility that adds a compact, classic macOS-style vertical volume slider with native Windows 10 visuals. Zero external dependencies—single C# file.

## Download

Grab `MacVolumeMinimal.exe` from the [**Latest Release**](https://github.com/teckocko/MacVolume/releases/latest).

## Features

- Compact vertical volume bar centered directly above the tray icon
- Instant pop-up with click-to-toggle (click once to show, click again to hide)
- Native Windows 10 tray icons (read-only from `SndVolSSO.dll`) and live Dark/Light + Accent Color theme sync
- Built-in playback device switcher (`^` button at the top and in the right-click menu)
- Mouse drag, scroll wheel, keyboard (`Up`/`Down`/`M`/`Esc`), and **Start with Windows** toggle

## Usage

1. Download and run `MacVolumeMinimal.exe` (pin the icon to your taskbar if it starts in the `^` overflow tray).
2. *(Optional)* Right-click the tray icon → **Start with Windows**.
3. *(Optional)* Hide the built-in Windows 10 volume icon under **Settings → Personalization → Taskbar → Turn system icons on or off → Volume → Off**.

## Build from Source

Compiles with the .NET Framework 4.x compiler built into Windows 10:

```powershell
& "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" `
  /nologo /target:winexe /optimize+ `
  /out:MacVolumeMinimal.exe `
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
  MacVolumeMinimal.cs
```
