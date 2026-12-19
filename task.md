# Project: TrayCharge (Cross-Platform Peripheral Battery Indicator)

> **Vision:** A lightweight, deeply customizable, cross-platform system tray / menu bar application for **Windows, Linux, and macOS** that displays real-time battery bars and icons for connected peripherals (gamepads, mice, keyboards, headphones, earbuds, styluses, laptops, etc.) with a blocky, **Wallpaper Engine–style** settings UI and **TranslucentTB-level** appearance tweaking.

---

## 1. Architecture & Core Tech Stack

- [x] **Choose core framework:**
  - [ ] Evaluate **Tauri v2 (Rust backend + Web/React/Svelte frontend)** for minimal RAM footprint, native tray support, easy cross-platform packaging, and crisp UI styling.
  - [x] Alternative: **Rust + egui/iced** (fully native) or **C#/.NET Avalonia**. *(Chosen: C#/.NET 10 + Avalonia 11.3.24 — .NET 10 installed, no Rust/MSVC toolchain.)*
- [x] **Define modular workspace layout:**
  - [x] `core-devices/` — Unified device discovery, polling, caching, and normalization trait. *(`src/TrayCharge.Core.Devices/`)*
  - [x] `core-tray/` — Dynamic tray icon renderer (multi-icon & stacked/grouped icon compositing). *(`src/TrayCharge.Core.Tray/`)*
  - [x] `core-config/` — Schema-validated config, auto-repair, backup rotation, and atomic writes. *(`src/TrayCharge.Core.Config/`)*
  - [x] `core-safety/` — Low-battery alerts, battery health tracking, safe shutdown/disconnect warnings, privilege boundaries. *(`src/TrayCharge.Core.Safety/`)*
  - [x] `ui/` — Blocky, card-based Wallpaper Engine–inspired settings & dashboard window. *(`src/TrayCharge.App/`)*
- [x] **Establish unified Device Data Model:**
  - [x] `id` (stable hardware hash/MAC/VID+PID+Serial), `name`, `custom_alias`, `category` (gamepad, mouse, keyboard, headset, earbud_left, earbud_right, case, stylus, laptop, other), `battery_pct` (0–100 or null), `charging_state` (discharging, charging, full, unknown), `connection_type` (bluetooth, hid_wireless_24ghz, usb_wired, system), `last_seen`, `poll_interval_ms`, `rssi` (optional), `voltage_mv` (optional).

---

## 2. Cross-Platform Device Discovery & Battery Reading

### 2.1 Universal & OS-Specific Backends
- [x] **Windows:**
  - [x] Bluetooth LE & Classic GATT Battery Service (`0x180F` / `0x2A19`) via WinRT APIs.
  - [x] SetupAPI / `DEVPKEY_Device_BatteryPercentage` and `hidapi` for USB/2.4GHz dongles.
  - [x] XInput / GameInput / `Windows.Gaming.Input` for Xbox controllers.
- [ ] **Linux:**
  - [ ] `UPower` over D-Bus (primary source for BT, Logitech unifying/bolt, system batteries).
  - [x] `/sys/class/power_supply/*` fallback scanner.
  - [x] Optional `upower --dump` command-line reader when UPower is installed (D-Bus integration remains open).
  - [ ] `BlueZ` D-Bus GATT battery interface (`org.bluez.Battery1`).
  - [ ] `udev` rules package for non-root HID access to vendor-specific dongles.
- [ ] **macOS:**
  - [ ] `IOKit` / `IORegistry` (`BatteryPercent` across HID/Bluetooth devices).
  - [ ] `CoreBluetooth` for BLE GATT peripherals.
  - [ ] `GameController` framework for Xbox/PlayStation/MFi controllers.

### 2.2 Vendor-Specific HID Protocols (2.4GHz Dongles & Proprietary BT)
- [ ] **Gamepads:** Xbox Wireless/Bluetooth, Sony DualSense / DualShock 4, Nintendo Switch Pro / Joy-Con, 8BitDo.
- [ ] **Mice & Keyboards:** Logitech (HID++ 2.0 via Unifying/Bolt/Lightspeed), Razer, SteelSeries, Corsair, Keychron/QMK/VIA custom battery endpoints, Glorious, Finalmouse.
- [ ] **Headphones & Audio:** AirPods (L/R/Case parsing), Sony WH/WF series, HyperX, SteelSeries Arctis, Logitech G Pro/Lightspeed, Bose, standard HFP/A2DP AT-command battery reporting.
- [ ] **System/Host:** Laptop internal battery, UPS (optional via NUT/HID).

### 2.3 Polling & Connection Resilience
- [x] Adaptive polling: faster when charging or low (<20%), slower when idle/full or on host laptop battery saver.
- [x] Event-driven hot-plug detection (instant refresh on USB plug/unplug or BT connect/disconnect).
- [x] Graceful sleep/wake recovery (re-initialize HID handles and D-Bus/WinRT watchers after resume).
- [x] Stale device retention: configurable grace period to keep disconnected/sleeping devices visible as dimmed/grayed out with "Last seen X ago".

---

## 3. System Tray & Dynamic Icon Compositing Engine

- [x] **Multi-Mode Tray Layout:**
  - [x] **Single-device icons:** Dedicated tray icon per selected peripheral.
  - [x] **Grouped/Combined icons:** User can assign **1 or more devices into a single tray icon** (e.g., side-by-side mini bars, vertical stacked bars, 2x2 grid, or cycling carousel).
  - [x] **Multiple custom groups:** E.g., Group 1 = `Mouse + Keyboard`, Group 2 = `Gamepad`, Group 3 = `Headset L/R`.
- [x] **Procedural Icon Renderer (HiDPI / Vector-to-Bitmap):**
  - [x] Render crisp icons at exact OS tray DPI (16px, 20px, 24px, 32px, 48px, macOS Retina @2x).
  - [x] **Icon styles:** Solid battery bar, segmented blocks, vertical/horizontal bars, ring/arc, numeric percentage badge, minimalist device silhouette + integrated bar overlay.
  - [ ] **Custom Icon Library & Import:** Built-in blocky icon set per device category + allow users to import custom `.svg` / `.png` icons per device or group. *(`.png` supported; `.svg` stubbed)*
  - [x] **Per-state styling:** Custom colors/opacity for Full, Normal, Low, Critical, Charging (animated pulse/bolt), Disconnected, and Unknown.
  - [ ] **Typography controls:** Font selection, weight, size, outline/shadow, pixel-snapping for small sizes.
- [x] **Hover Tooltips & Quick Flyout Panel:**
  - [x] Rich hover tooltip showing exact % and charging state for all devices in that icon.
  - [x] Left-click flyout card (blocky, frameless, anchored to tray) with quick refresh, mute alerts, pin/unpin, and mini battery bars.
  - [x] Right-click context menu: Open Settings, Force Refresh, Pause Monitoring, Profiles switcher, Quit.

---

## 4. Deep Appearance Tweaking (TranslucentTB-Style)

- [ ] **Window & Flyout Material Effects:**
  - [ ] **Windows:** Acrylic, Mica, Mica Alt, Blur Behind, Clear (transparent), Opaque, plus custom tint color & opacity slider.
  - [ ] **macOS:** NSVisualEffectView vibrancy materials (Popover, HUD, Sidebar, UnderWindow) + tint/opacity.
  - [ ] **Linux:** Compositor-aware alpha transparency & blur hints (Wayland layer-shell / KDE KWin / Hyprland / X11 picom compatibility) with solid fallback.
- [ ] **Dynamic Context-Aware Rules (like TranslucentTB):**
  - [ ] Switch tray icon theme/color or flyout opacity automatically based on:
    - [ ] OS Light / Dark mode.
    - [ ] Fullscreen app / Game mode detected (auto-hide tray icons or dim alerts).
    - [ ] Maximized window state.
    - [ ] Host laptop on battery saver.
- [ ] **Taskbar / Panel Integration Tweaks:**
  - [ ] Custom padding/spacing around rendered glyphs, horizontal offset nudging, border radius, and outer stroke/glow controls.
  - [ ] Preset themes (e.g., *Blocky Industrial*, *Cyber Neon*, *Monochrome Minimal*, *Translucent Glass*, *High Contrast*).
  - [ ] Export / Import full theme & layout profiles as JSON.

---

## 5. Blocky, Wallpaper Engine–Inspired Settings UI

- [ ] **Visual Language:**
  - [ ] Dark-first, chunky/blocky rectangular cards with crisp 1px borders, sharp or tiny corner radii (`0px–4px`), bold section headers, and strong accent color highlights.
  - [ ] Zero clutter: instant visual preview banner at the top showing how every tray icon/group currently looks on light and dark taskbars.
- [ ] **Navigation Structure (Sidebar / Top Tabs):**
  - [ ] **Installed / Connected Devices:** Blocky tile grid of all discovered & cached devices with live bar, battery %, connection badge, quick hide/group/alias controls.
  - [ ] **Tray Layout & Groups:** Drag-and-drop composer to put one or more devices into any icon slot, reorder slots, and tweak individual icon geometry live.
  - [ ] **Appearance & Effects:** TranslucentTB-style material/blur/tint controls, icon packs, color thresholds, fonts, and dynamic rules.
  - [ ] **Alerts & Safety:** Per-device thresholds, quiet hours, fullscreen suppression, health logs.
  - [ ] **General & Diagnostics:** Startup behavior, polling rates, auto-repair logs, raw HID debug inspector, reset/export config.
- [ ] **Live Property Panel:**
  - [ ] Right-side docked inspector panel (just like Wallpaper Engine) where clicking any device, group, or icon instantly exposes sliders, color pickers, toggles, and dropdowns with **live tray updates** (no "Apply" button required, with Undo/Revert).

---

## 6. Safety Features & Privacy / Security

- [x] **Battery & Hardware Safety:**
  - [x] Configurable multi-stage low-battery alerts (e.g., 20% warning, 10% critical, 5% emergency) with optional sound or toast.
  - [x] **Overcharge / Long-Charge Reminder:** Optional notification when a peripheral stays at 100% plugged in for an extended period (helps preserve Li-ion lifespan).
  - [x] **Abnormal Drain / Heat Anomaly Detection:** Flag sudden battery percentage drops (e.g., >20% in 5 minutes) or stuck sensor readings as potential battery degradation warnings.
  - [x] **Safe Gaming Interrupt Protection:** Suppress intrusive popups while fullscreen/gaming, optionally using a subtle tray flash or corner OSD instead.
- [x] **Software & OS Safety:**
  - [x] **Least-Privilege Execution:** Never require running the main UI as root/Administrator; isolate elevated HID access strictly via `udev` rules (Linux) or standard user-mode APIs (Windows/macOS).
  - [x] **Read-Only Default for Hardware:** Strict allowlist for safe read-battery HID reports—never send arbitrary write/flash commands that could brick wireless dongles.
  - [x] **Crash-Loop & Safe Mode Guard:** If the app crashes 3 times within 60 seconds (e.g., due to a bad custom icon or GPU blur flag), auto-boot into **Safe Mode** (opaque fallback UI, disabled custom icons, minimal polling) and prompt to recover.
  - [x] **Zero Telemetry by Default:** Completely offline-first; no network calls except user-triggered update checks.

---

## 7. Persistence, Auto-Correction & Self-Healing

- [x] **Atomic Preference Saving:**
  - [x] Write config to a temp file (`config.json.tmp`), flush/fsync, then atomically rename over `config.json` to prevent corruption during power loss or crashes.
  - [x] Keep rolling backups (`config.bak.1`, `config.bak.2`, `config.bak.3`).
- [x] **Schema Validation & Auto-Correction:**
  - [x] Versioned config schema with automatic migration when upgrading app versions.
  - [x] Auto-repair invalid values on load (e.g., clamp out-of-range opacity/polling/thresholds, replace missing custom icon paths with built-in defaults, remove orphaned device IDs from broken groups, fall back to a valid font if a selected font is uninstalled).
  - [x] Non-intrusive toast/log entry summarizing what was auto-corrected (e.g., *"Auto-repaired: missing icon for 'Gamepad' reverted to default"*).
- [x] **Self-Healing Device Pipeline:**
  - [x] Watchdog detects stuck/frozen polling threads or hung HID handles and restarts only the affected device worker without restarting the app.
  - [x] Automatic re-binding if a wireless dongle changes USB ports or BT MAC rotation occurs (match via VID+PID+Serial/Name fingerprint).
- [x] Tray icon recovery: Re-register tray icons after Windows Explorer broadcasts `TaskbarCreated`. Linux panel restart recovery remains unimplemented.
- [x] **Portable Mode:**
  - [x] Optional `portable` flag file next to executable to store configs, backups, and custom icons locally in the app folder.

---

## 8. Milestones & Execution Plan

- [x] Per-user startup at login: Windows Run key, Linux XDG autostart, and macOS LaunchAgent (starts minimized).

- [x] **Milestone 1 — Core Skeleton & Config Safety:** .NET 10 + Avalonia workspace, atomic config + schema auto-repair, rolling backups, Safe Mode boot guard.
- [ ] **Milestone 2 — Device Reading MVP:** Working battery readout for system battery + BT GATT + 1 major HID++ / Xbox controller on primary OS. *(Windows providers implemented & verified polling safely; vendor HID++ protocols stubbed.)*
- [x] **Milestone 3 — Dynamic Tray Composer:** Procedural HiDPI icon renderer supporting single icons, multi-device combined icons, custom colors, and tooltips.
- [x] **Milestone 4 — Blocky Settings UI:** Wallpaper Engine–style dark blocky dashboard with docked live inspector panel and drag-and-drop grouping.
- [ ] **Milestone 5 — TranslucentTB Tweaks:** OS-native blur/acrylic/mica/vibrancy materials, dynamic context rules, preset themes, export/import.
- [ ] **Milestone 6 — Safety Alerts & Cross-Platform Parity:** Overcharge/abnormal-drain warnings, Linux `udev` package + macOS entitlements, crash-loop/watchdog tests.
- [ ] **Milestone 7 — Packaging & Polish:** Installers (`.msi`/`.exe`, `.dmg`, `.AppImage`/`.deb`/`.rpm`/Flatpak), startup-on-login, automated tests for config repair & icon rendering.

---

## 9. QA & Edge-Case Checklist

- [ ] App survives Explorer / desktop shell restart with all tray icons intact.
- [x] Corrupting `config.json` manually triggers auto-repair or clean rollback to `config.bak.1` with zero crash.
- [ ] Deleting a custom `.svg`/`.png` icon referenced by a group safely falls back to the built-in icon.
- [ ] Putting 4 devices into a single 16×16 tray icon remains legible and sharp at 100%, 125%, 150%, and 200% DPI scaling.
- [ ] Waking from sleep/hibernation refreshes all wireless peripherals within 5 seconds.
- [x] Idle CPU usage stays under ~1% and RAM usage remains minimal.
- [ ] Fullscreen game mode properly applies configured suppression/opacity rules.
