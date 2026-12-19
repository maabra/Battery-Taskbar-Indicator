# TrayCharge — Cross-Platform Peripheral Battery Indicator

A lightweight, customizable system tray / menu bar application that displays real-time battery bars and icons for connected peripherals (gamepads, mice, keyboards, headsets, earbuds, laptops, etc.) with a dark, blocky **Wallpaper Engine–style** settings UI and **TranslucentTB-level** appearance tweaking.

## Stack Choice

The spec (`task.md`) recommends Tauri v2 (Rust) and lists **C# / .NET + Avalonia** as a cross-platform alternative. This machine has **.NET 10 SDK** installed and no Rust/MSVC C++ toolchain, so TrayCharge is built with:

- **.NET 10** (`net10.0` core libraries, conditional `net10.0-windows10.0.19041.0` for Windows WinRT APIs)
- **Avalonia 11.3.24** (Fluent Dark theme + custom blocky styles, `ColorPicker`, cross-platform `TrayIcon`)
- **SkiaSharp 2.88.9** (pinned to match `Avalonia.Skia 11.3.24`) for procedural HiDPI icon compositing
- **CommunityToolkit.Mvvm 8.4.2** & **xUnit**

The module boundaries match the spec verbatim.

## Project Layout

```text
TrayCharge.slnx
Directory.Build.props
packaging/linux/99-traycharge.rules   udev rules for non-root HID++ / dongle read access
src/
  TrayCharge.Core.Config/     Schema v1, migrations, auto-repair, atomic saves, backups, presets, profile I/O
  TrayCharge.Core.Devices/    Unified Device model, DeviceManager (adaptive polling, stale retention, watchdog),
                              DiagnosticsLog, SimulatedProvider, Linux sysfs + optional UPower CLI, macOS ioreg, stubs
  TrayCharge.Core.Safety/     CrashGuard, SafeModePolicy, AlertEngine, BatteryHealthLog (1 MB capped CSV)
  TrayCharge.Core.Tray/       SkiaSharp procedural IconRenderer, IconLibrary, CustomIconLoader, TooltipBuilder
  TrayCharge.Devices.Windows/ System battery, XInput, Windows.Gaming.Input, Bluetooth PnP, BLE GATT,
                              DeviceWatcher, sleep/wake PowerModeChanged, fullscreen probe, startup registration
  TrayCharge.App/             Avalonia desktop app (TrayController, FlyoutWindow, SettingsWindow, AlertPresenter)
tests/
  TrayCharge.Tests/           19 xUnit tests covering config, device manager, safety, and icon rendering
```

## Build, Test & Run

```powershell
# Build entire solution
dotnet build TrayCharge.slnx -c Release

# Run unit tests
dotnet test tests/TrayCharge.Tests/TrayCharge.Tests.csproj -c Release

# Run with simulated demo peripherals
dotnet run --project src/TrayCharge.App -c Release -- --demo

# Run headless icon sample renderer
dotnet run --project src/TrayCharge.App -c Release -- --render-samples .\samples
```

### Command-line Flags

| Flag | Description |
| --- | --- |
| `--demo` | Enables simulated demo devices (gamepad, mouse, keyboard, headset, earbuds L/R/Case). |
| `--minimized` | Starts directly in the system tray without opening the Settings window. |
| `--render-samples <dir>` | Headlessly renders sample PNG icons across all sizes, layouts, and styles and exits. |
| `--safe-mode` | Forces Safe Mode (opaque UI, custom icons disabled, slower polling). |
| `--simulate-crash` | Hidden test flag: exits uncleanly to test CrashGuard's 3-in-60s Safe Mode trigger. |

## Portable Mode

Create an empty file named `portable` next to `TrayCharge.App.exe`. TrayCharge will store `config.json`, rotating backups (`config.bak.1`–`3`), `crash.json`, `icons/`, and `logs/` inside a local `data/` folder instead of `%APPDATA%\TrayCharge`.

## Linux `udev` Rules

To grant non-root read access to vendor-specific wireless dongles on Linux:

```bash
sudo cp packaging/linux/99-traycharge.rules /etc/udev/rules.d/
sudo udevadm control --reload-rules && sudo udevadm trigger
```

## Status Matrix

| Area | Status | Notes |
| --- | --- | --- |
| Config store (atomic write, `bak.1`–`3`, corrupt preservation, rollback, repair, v0→v1 migration) | **Working (verified)** | Unit-tested + live corrupt-config rollback test passed. |
| CrashGuard & Safe Mode (3 crashes in 60s) | **Working (verified)** | Unit-tested + live `--simulate-crash` test passed. |
| AlertEngine (stages, hysteresis, quiet hours, overcharge, abnormal drain, stuck reading) | **Working (verified)** | Unit-tested + OSD/subtle delivery wired in app. |
| Procedural SkiaSharp IconRenderer (all layouts & styles, 16–64 px) | **Working (verified)** | Unit-tested + 51 sample PNGs visually verified. |
| Blocky Settings UI, live preview banner, docked inspector, drag-and-drop groups, undo/revert | **Working (Windows build)** | Compiles cleanly; live theme/material switching implemented. |
| Windows device providers (System Battery, XInput, Gaming.Input, BT PnP, BLE GATT) | **Working (Windows-verified)** | All 5 start & poll safely; 0 physical battery peripherals attached on test PC. |
| Adaptive polling, stale retention, watchdog restart, idle CPU | **Working (verified)** | Unit-tested + 0.000 s idle CPU delta over 10 s in `--demo --minimized`. |
| Linux `/sys/class/power_supply` provider | **Implemented, untested** | Reads `capacity`, with `energy_now/full` and `charge_now/full` ratio fallbacks; not yet run on Linux. |
| Linux UPower command-line provider | **Implemented, untested** | Reads `upower --dump` when the `upower` utility is installed; D-Bus integration remains open. |
| macOS `ioreg` / `pmset` provider | **Implemented, untested** | Written in `MacIoRegProvider.cs`; not yet run on macOS. |
| Windows Explorer restart (`TaskbarCreated`) recovery | **Implemented, untested** | Hidden top-level window listens for the shell broadcast and rebuilds tray icons; runtime restart was not exercised. Linux panel restart recovery remains unimplemented. |
| Start at login | **Implemented** | Windows current-user Run key, Linux XDG autostart entry, and macOS per-user LaunchAgent; all launch minimized. |
| Vendor-specific HID protocols (Logitech HID++ 2.0, DualSense, DualShock 4, Switch Pro, AirPods) | **Stubbed** | Read-only allowlist interfaces & stubs in `IDeviceProvider.cs` (`TODO(M6)`). |
| UPower / BlueZ D-Bus, CoreBluetooth, GameController | **Stubbed** | Interfaces & stubs with `TODO(M6)` notes. |
| Custom `.svg` / `.png` icons | **Implemented** | Import per device or group; SVG is rasterized with size/element limits and external references/scripts blocked. |
| Installers (`.msi`/`.exe`/`.dmg`/`.AppImage`/`.deb`/`.rpm`/Flatpak) | **Stubbed** | Not yet created (Milestone 7). |
