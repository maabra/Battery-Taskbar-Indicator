# Remaining TrayCharge Work

This document tracks open requirements from `task.md` and the README. Items already implemented but awaiting verification on their target operating system are listed separately from missing features. Items omitted from this list are implemented and covered by the current project plan.

## Open implementation work

### Linux

- [ ] Implement direct UPower D-Bus integration. The current provider reads `upower --dump` when the command is installed.
- [ ] Implement the BlueZ D-Bus `org.bluez.Battery1` provider for BLE battery data.
- [ ] Package and document the optional non-root udev rules for supported vendor HID access.
- [ ] Add tray icon recovery after Linux panel restarts.
- [ ] Add compositor-aware panel/window materials and document supported compositor behavior.

### macOS

- [ ] Add CoreBluetooth battery discovery and GameController battery reporting.
- [ ] Add native NSVisualEffectView materials for the flyout and settings window.

### Cross-platform devices

- [ ] Implement and validate read-only vendor battery protocols: Logitech HID++, DualSense, DualShock 4, Nintendo controllers, and AirPods.
- [ ] Add UPS/NUT battery discovery if it remains in product scope.

### Appearance and interaction

- [ ] Add controls for numeric icon font family, weight, size, and outline.
- [ ] Complete context-driven icon and flyout appearance rules for host battery saver and maximized/fullscreen contexts across supported operating systems.
- [ ] Validate the Windows, Linux, and macOS material fallbacks on their native desktops.

### Release engineering

- [ ] Create and verify release executables/installers for Windows, Linux, and macOS, as requested by the user for the near-finish stage.
- [ ] Add Linux/macOS packaging formats and installation/removal documentation.

## Implemented, awaiting target-platform verification

- [ ] Linux sysfs and optional UPower command-line providers on a Linux host.
- [ ] macOS `ioreg`/`pmset` provider on a macOS host.
- [ ] Windows Explorer `TaskbarCreated` recovery without restarting Explorer during development.
- [ ] Linux/macOS startup entries at login.
- [ ] Tray behavior at 100%, 125%, 150%, and 200% Windows DPI, plus Linux/macOS tray size variants.
- [ ] Sleep/wake device refresh on each operating system.
- [ ] Fullscreen and maximized-window behavior on a Windows desktop.

## Product-scope decisions

- [ ] Decide whether to retain or remove the abandoned Tauri evaluation checklist; Avalonia/.NET is the selected stack.
- [ ] Confirm whether protocol-specific providers beyond OS-reported battery data are required for the first public release.
- [ ] Confirm whether UPS/NUT support is in scope.

## Verification

- [ ] Run the complete automated test suite and resolve failures.
- [ ] Build and publish each target runtime once release packaging is introduced.
- [ ] Perform native desktop verification on Windows, Linux, and macOS.
