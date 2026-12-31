<p align="center">
  <img src="Assets/banner.svg" alt="DisplayFlow — Multi-Monitor Profile Switcher for Windows" width="100%" />
</p>

<p align="center">
  <a href="https://github.com/coolygoondev/DisplayFlow/releases"><img src="https://img.shields.io/github/v/release/coolygoondev/DisplayFlow?style=for-the-badge&color=38bdf8&label=Release" alt="Latest Release" /></a>
  <img src="https://img.shields.io/badge/.NET-10.0_WPF-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" alt=".NET 10" />
  <img src="https://img.shields.io/badge/Windows-10_%7C_11-0078D6?style=for-the-badge&logo=windows11&logoColor=white" alt="Windows 10/11" />
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-34d399?style=for-the-badge" alt="MIT License" /></a>
</p>

<p align="center">
  <strong>One-click profiles for your entire Windows desk setup.</strong><br/>
  Monitors &amp; Refresh Rates • HDR / WCG Detection • Per-Monitor Wallpapers • USB-Resilient Audio &amp; Mic Switching • Separate Desktop Folders &amp; Icon Layouts.
</p>

<p align="center">
  <a href="https://github.com/coolygoondev/SearchFlow"><strong>SearchFlow Companion Launcher »</strong></a>
  &nbsp;·&nbsp;
  <a href="https://github.com/coolygoondev/DisplayFlow/issues">Report Bug / Request Feature</a>
</p>

---

## Why DisplayFlow?

If you switch between a multi-monitor desk setup, a sim-racing rig, or a TV/couch display, Windows makes you redo everything every time: toggle monitors, fix refresh rates, swap audio devices, re-enable your mic, change wallpapers, and watch all your desktop icons explode into chaos.

**DisplayFlow** switches all of it atomically with one click, a tray menu item, a global hotkey, or directly from **[SearchFlow](https://github.com/coolygoondev/SearchFlow)**.

## Screenshots

<p align="center">
  <img src="Assets/screenshots/main-window.png" alt="DisplayFlow main window showing profiles and live monitor layout details" width="100%" />
</p>

<table>
  <tr>
    <td width="58%" align="center">
      <img src="Assets/screenshots/edit-profile.png" alt="DisplayFlow profile editor with drag-and-drop monitor positioning, resolution, Hz, HDR, and DPI" width="100%" /><br/>
      <sub><strong>Profile Editor</strong> — drag monitors with snap guides, resolution/Hz (★ max), HDR &amp; DPI</sub>
    </td>
    <td width="42%" align="center">
      <img src="Assets/screenshots/settings.png" alt="DisplayFlow settings window" width="100%" /><br/>
      <sub><strong>Settings</strong> — wallpaper fit, startup profile, autostart &amp; tray behavior</sub>
    </td>
  </tr>
</table>

---

## Features

- **Native Win32 CCD Display Control** — Directly uses `QueryDisplayConfig` / `SetDisplayConfig` to toggle monitors, set primary display, resolution, refresh rate (with `★` on maximum Hz), rotation, scaling, and DPI.
- **Accurate HDR vs. WCG Detection** — Reads `DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2` (type 15) for true HDR capability and state reporting.
- **Per-Monitor Wallpapers** — Sets independent wallpapers per physical monitor via the `IDesktopWallpaper` COM interface using EDID hardware ID matching.
- **USB-Resilient Audio & Microphone Switching** — Uses CoreAudio `IPolicyConfig` to switch `eConsole`, `eMultimedia`, and `eCommunications` endpoints. Automatically normalizes Windows USB re-enumeration prefixes (e.g. `Microphone (USB Audio)` ↔ `Microphone (2- USB Audio)`), verifies the switch, retries up to 8× (~3.2 s), and re-asserts in the background after 1.5 s.
- **Per-Profile Desktop Folders & Icon Layouts** — Uses `SHSetKnownFolderPath` to give each profile its own clean Desktop folder, plus `SysListView32` backup/restore so your icons never scramble when resolutions change.
- **Auto-Detected First Run** — Generates your starter profile dynamically from your actual connected monitors—zero hardcoded hardware IDs.
- **Global Hotkeys, Autostart & Tray Integration** — Switch setups instantly from anywhere without leaving a fullscreen game.

## CLI Support

DisplayFlow also ships clean CLI flags for scripting and [SearchFlow](https://github.com/coolygoondev/SearchFlow) integration:

| Flag | Description |
| --- | --- |
| `--apply-profile="<id-or-name>"` | Apply a profile directly (delegates to running instance via named event if already open) |
| `--place-icon="<name>\|<x>\|<y>"` | Move a single Desktop icon to exact screen coordinates (used by SearchFlow drag-to-desktop) |
| `--dump-icons="<output.json>"` | Export current Desktop icon positions to JSON |
| `--restore-icons="<profile-id>"` | Restore saved Desktop icon layout for a profile |
| `--minimized` / `--autostart` | Launch silently in the system tray |
| `--verify="<report.txt>"` | Read-only verification of Win32 structs, CCD, `IDesktopWallpaper`, CoreAudio & XAML |

## Quickstart

```powershell
git clone https://github.com/coolygoondev/DisplayFlow.git
cd DisplayFlow
dotnet build -c Release
.\bin\Release\net10.0-windows\DisplayFlow.exe --verify=report.txt
.\bin\Release\net10.0-windows\DisplayFlow.exe
```

## Works Great With SearchFlow

Pair DisplayFlow with **[SearchFlow](https://github.com/coolygoondev/SearchFlow)** to switch display profiles right from your `Alt + Space` launcher (or by voice!) and drag search results straight onto your Desktop at exact drop coordinates.

## License

MIT License — see [LICENSE](LICENSE).
