# DeskFit

**Fit windows into free space with just your mouse. No keyboard shortcuts to memorize.**

[日本語版](README.ja.md) · [Releases](https://github.com/ryuforme-lab/DeskFit/releases) · [Build from source](#build-from-source) · [Changelog](CHANGELOG.md) · [Report a bug](https://github.com/ryuforme-lab/DeskFit/issues/new?template=bug_report.yml)

Drag a window to another monitor and let go. DeskFit resizes it to fit the available space and leaves your other windows in place.

Staying on the same monitor? Open the [minimap](#use-the-minimap) and click a green space to fill it, or click another window to swap positions and sizes.

![Two displays. Notes moves into the space below Messages without moving Dashboard or Messages.](docs/demo.gif)

*Illustrated example using DeskFit’s placement calculation.*

## Get started

**Windows x64** · Tested on Windows 11 · English and Japanese

1. Open [Releases](https://github.com/ryuforme-lab/DeskFit/releases) and, under **Assets**, download `DeskFit-v1.5-win-x64.zip` (not **Source code (zip)**). Extract it and run `DeskFit-v1.5.exe`. You can also [build it locally](#build-from-source). No installer is required. If an older copy is running, right-click its tray icon and choose **Exit** first.
2. Drag a resizable window by its title bar to a different display. A blue preview shows where it will land. Release to apply, or hold **Shift** as you release to keep the manual position.
3. Double-click the tray icon to open settings. Right-click for **Undo**, **Pause** or **Exit**.

If more than one gap contains the pointer, DeskFit prefers the largest. If you drop over another window, it looks for the nearest usable gap. If none fits, it leaves the window where you dropped it.

**Language / 言語** follows your Windows display language by default. DeskFit uses Japanese for Japanese Windows and English for all other display languages. To override it, double-click the tray icon, choose **English** or **日本語** at the bottom of Settings, and click **Save** (保存). No restart is needed.

## Use the minimap

Hover over an empty, draggable part of the title bar to reveal the DeskFit button. In Chrome, try the space to the right of the **+** button. In the example below, click the **navy icon just left of Minimize (−)** to open the minimap.

![Chrome tab strip with the DeskFit button, a navy square with white and green panes, just left of Minimize](docs/title-bar.png)

### Move into free space

Click the green space on the right of the minimap. Chrome moves off the dashboard and resizes to fit beside it.

![Opening the minimap from Chrome’s title bar and clicking the free space on the right to place Chrome beside the dashboard](docs/minimap-en.gif)

*This demo shows DeskFit placing a test Chrome window. Zoom, pointer movement and click indicators were added for clarity.*

The minimap mirrors the layout of your displays and windows. Its frosted glass panel picks up the colors behind it and switches between light and dark based on the background brightness when you open it.

You can also move windows between displays. In the example below, click the **green space** on the upper display to move **Chrome**, shown in blue on the lower display, into that space.

<p align="center">
  <img src="docs/minimap-light-en.png" width="508" alt="Light minimap with Chrome in blue on the lower display and free space in green on the upper right">
</p>

### Swap two windows

Here’s the [dark minimap](docs/minimap-dark-en.png) with the pointer over File Explorer. The **orange outline** marks the swap target. Click it to exchange positions and sizes with the blue DeskFit window.

<p align="center">
  <img src="docs/minimap-swap-en.png" width="508" alt="Dark minimap with DeskFit in blue on the upper display and File Explorer outlined in orange on the lower display">
</p>

You can also drag a rectangle on the map to choose an exact area. Click outside the map to cancel.

Another way to open the minimap is to hold the right mouse button on an empty part of the title bar for 0.4 seconds. A short right-click keeps the app’s usual menu.

## Default controls

Click **Undo** on the minimap to undo a move. Keyboard modifiers are optional while dragging.

| While moving a window | Result |
| --- | --- |
| Release on another display | Fit the available space |
| Hold Ctrl as you release | Fit on the same display, too |
| Hold Shift as you release | Skip automatic placement |
| Hold Alt and drop on another resizable window | Exchange positions and sizes |
| Scroll during the drag | Cycle through gaps, half screens and the full work area |

**Ctrl + Alt + Z** undoes the last arrangement. DeskFit remembers up to 10 changes while running. Resizing a shared edge adjusts adjoining windows by default. Hold **Shift** while dragging the edge to resize only that window. A small hint appears next to the pointer when it rests on such an edge, and you can turn it off in Settings. Expanding a neighbor when you close a window and launching at sign-in are both opt-in.

## Compatibility and limits

- Tested with a 3440 × 1440 display at 100% and a 3840 × 2160 display at 150%. Chrome tab detachment was tested with horizontal tabs.
- The floating button needs an area the app identifies as draggable. Some custom title bars have no suitable space. Maximized, fixed-size or elevated windows may restrict placement or swapping.
- The executable is unsigned. For the packaged build, compare `Get-FileHash .\DeskFit-v1.5.exe -Algorithm SHA256` with `SHA256SUMS.txt` from the same release.

## Privacy

DeskFit uses a Windows mouse hook and window events to detect drags. It reads window positions, app names and icons for the minimap. DeskFit samples the area behind the minimap and the linked-resize hint at low resolution and blurs it in memory. It does not save or transmit these samples. There is no telemetry.

Settings are stored in `HKCU\Software\DeskFit`. Enabling launch at sign-in adds a `DeskFit` entry to the current user’s Windows Run key. Switch it off before moving or removing the executable.

## Build from source

On 64-bit Windows, run the following from the repository root in PowerShell.

```powershell
.\build.cmd
```

The script uses the 64-bit .NET Framework C# compiler under `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319` and writes `DeskFit-v1.5.exe` in the same folder. No NuGet restore is needed.

## How it was made

DeskFit was written with the help of AI coding assistants: OpenAI Codex and Anthropic’s Claude. The `Co-authored-by` line on each commit shows which one worked on it.

## License

DeskFit is available under the [MIT License](LICENSE).
