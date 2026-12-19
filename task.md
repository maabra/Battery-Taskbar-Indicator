# Project: TrayCharge (Cross-Platform Peripheral Battery Indicator)

> **Vision:** A lightweight, deeply customizable, cross-platform system tray / menu bar application for **Windows, Linux, and macOS** that displays real-time battery bars and icons for connected peripherals (gamepads, mice, keyboards, headphones, earbuds, styluses, laptops, etc.) with a blocky, **Wallpaper Engine–style** settings UI and **TranslucentTB-level** appearance tweaking.

---

## 1. Architecture & Core Tech Stack

- [x] **Choose core framework:**
  - [x] Record stack choice: **C#/.NET 10 + Avalonia 11.3.24**; Tauri was not pursued because the available toolchain favored .NET.
  - [x] Chosen implementation: **C#/.NET 10 + Avalonia 11.3.24**. *(The available toolchain favored .NET; Rust/MSVC was not installed.)*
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
  - [ ] `UPower` over D-Bus (current optional provider reads `upower --dump`; direct D-Bus remains open).
  - [x] `/sys/class/power_supply/*` fallback scanner.
  - [x] Optional `upower --dump` command-line reader when UPower is installed (D-Bus integration remains open).
  - [x] `BlueZ` D-Bus GATT battery interface (`org.bluez.Battery1`) via the system `busctl` client.
  - [x] `udev` rules file and installation instructions for non-root HID access to vendor-specific dongles (Linux runtime verification remains open).
- [ ] **macOS:**
  - [x] `IOKit` / `IORegistry` (`BatteryPercent`) and `pmset` system battery scanner (implemented, macOS runtime unverified).
  - [ ] `CoreBluetooth` for BLE GATT peripherals.
  - [ ] `GameController` framework for Xbox/PlayStation/MFi controllers.

### 2.2 Vendor-Specific HID Protocols (2.4GHz Dongles & Proprietary BT)
- [x] Optional read-only HeadsetControl JSON bridge for its supported gaming headsets (separately installed, cross-platform, and rate-limited to one hardware query per minute).
- [ ] **Gamepads:** Xbox Wireless/Bluetooth, Sony DualSense / DualShock 4, Nintendo Switch Pro / Joy-Con, 8BitDo, Flydigi, GameSir, GuliKit, PowerA, Turtle Beach, Scuf, EasySMX, and BEITONG.
- [ ] **Mice & Keyboards:** Logitech (HID++ 2.0 via Unifying/Bolt/Lightspeed), Razer, SteelSeries, Corsair, HyperX Pulsefire, ASUS ROG, MSI, Glorious, Finalmouse, Pulsar, ATK/VXE, WLmouse, Lamzu, Endgame Gear, MCHOSE, Keychron/QMK/VIA, Royal Kludge, Rapoo, Ajazz, Attack Shark, Redragon, Cooler Master, and ZOWIE.
- [ ] **Headphones & Audio:** Direct support for additional HyperX, Logitech/ASTRO, SteelSeries, Corsair, Sony, and Razer models; Audeze, JBL Quantum, Sennheiser/EPOS, Turtle Beach, Bose, Jabra, Samsung Galaxy Buds, Google Pixel Buds, AirPods (L/R/case), and Anker Soundcore.
- [x] Laptop internal battery via OS providers (Windows, Linux sysfs/UPower, and macOS `pmset`; non-Windows runtime unverified).
- [ ] Optional UPS/NUT battery discovery.

### 2.3 Polling & Connection Resilience
- [x] Adaptive polling: faster when charging or low (<20%), slower when idle/full or on host laptop battery saver.
- [x] Windows event-driven hot-plug detection (instant refresh on USB plug/unplug or BT connect/disconnect); Linux/macOS rely on provider polling.
- [x] Windows graceful sleep/wake recovery (provider reset and refresh after resume); Linux/macOS runtime recovery remains unverified.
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
  - [x] **Custom Icon Library & Import:** Built-in blocky icon set per device category + allow users to import custom `.svg` / `.png` icons per device or group.
  - [x] **Per-state styling:** Custom colors/opacity for Full, Normal, Low, Critical, Charging (animated pulse/bolt), Disconnected, and Unknown.
  - [x] **Typography controls:** Font selection, weight, size, outline, and pixel-snapping for small sizes.
- [x] **Hover Tooltips & Quick Flyout Panel:**
  - [x] Rich hover tooltip showing exact % and charging state for all devices in that icon.
  - [x] Left-click flyout card (blocky, frameless, anchored to tray) with quick refresh, mute alerts, pin/unpin, and mini battery bars.
  - [x] Right-click context menu: Open Settings, Force Refresh, Pause Monitoring, Profiles switcher, Quit.

---

## 4. Deep Appearance Tweaking (TranslucentTB-Style)

- [ ] **Window & Flyout Material Effects:**
  - [x] **Windows:** Acrylic, Mica, Mica Alt, Blur Behind, Clear (transparent), Opaque, plus custom tint color & opacity slider through Avalonia transparency hints (native desktop verification remains open).
  - [ ] **macOS:** NSVisualEffectView vibrancy materials (Popover, HUD, Sidebar, UnderWindow) + tint/opacity.
  - [ ] **Linux:** Compositor-aware alpha transparency & blur hints (Wayland layer-shell / KDE KWin / Hyprland / X11 picom compatibility) with solid fallback.
- [x] **Dynamic Context-Aware Rules (Windows):**
  - [x] Adapt tray icon contrast to OS Light / Dark mode.
  - [x] Detect fullscreen / game mode for tray icon hiding/dimming and alert suppression.
  - [x] Apply a tray opacity cap while a foreground window is maximized.
  - [x] Use minimal polling while host battery saver is active when enabled.
  - [ ] Add equivalent context detection and flyout opacity rules on Linux/macOS.
- [x] **Taskbar / Panel Integration Tweaks:**
  - [x] Custom padding/spacing, horizontal offset, corner radius, stroke, and glow controls.
  - [x] Preset themes (*Blocky Industrial*, *Cyber Neon*, *Monochrome Minimal*, *Translucent Glass*, *High Contrast*).
  - [x] Export / Import appearance and layout profiles as JSON.

---

## 5. Blocky, Wallpaper Engine–Inspired Settings UI

- [x] **Visual Language:**
  - [x] Dark-first blocky cards, crisp borders, small corner radii, bold section headers, and accent colors.
  - [x] Live preview banner for dark and light taskbars.
- [x] **Navigation Structure (Sidebar / Top Tabs):**
  - [x] **Installed / Connected Devices:** Device tiles show battery and connection data; hide and alias controls are available in the inspector.
  - [x] **Tray Layout & Groups:** Drag-and-drop group composer, group ordering, and live geometry controls.
  - [x] **Appearance & Effects:** Material, tint, icon colors, typography, and dynamic rules.
  - [x] **Alerts & Safety:** Per-device thresholds, quiet hours, fullscreen suppression, and health history.
  - [x] **General & Diagnostics:** Startup, polling, repair logs, reset, and full config import/export. Raw HID packet inspection remains outside the current provider APIs.
- [x] **Live Property Panel:**
  - [x] Right-side docked inspector with live edits, Undo, and Revert.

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
- [x] **Milestone 2 — Device Reading MVP:** Windows system battery, BT GATT, and Xbox/XInput providers are implemented and verified to poll safely. Vendor HID++ remains open.
- [x] **Milestone 3 — Dynamic Tray Composer:** Procedural HiDPI icon renderer supporting single icons, multi-device combined icons, custom colors, and tooltips.
- [x] **Milestone 4 — Blocky Settings UI:** Wallpaper Engine–style dark blocky dashboard with docked live inspector panel and drag-and-drop grouping.
- [ ] **Milestone 5 — TranslucentTB Tweaks:** Windows materials, context rules, themes, and profiles are implemented; macOS/Linux native materials and context parity remain open.
- [ ] **Milestone 6 — Safety Alerts & Cross-Platform Parity:** Safety alert features and crash/watchdog tests are implemented; Linux/macOS provider parity and native macOS packaging remain open.
- [ ] **Milestone 7 — Packaging & Polish:** Startup-on-login, automated config/icon tests, and self-contained preview packages for Windows, Linux, and macOS are implemented; native OS testing, signed installers, and code signing/notarization remain open.

---

## 9. QA & Edge-Case Checklist

- [ ] App survives Explorer / desktop shell restart with all tray icons intact.
- [x] Corrupting `config.json` manually triggers auto-repair or clean rollback to `config.bak.1` with zero crash.
- [x] Deleting a custom `.svg`/`.png` icon referenced by a group safely falls back to the built-in icon (covered by loader fallback tests).
- [ ] Putting 4 devices into a single 16×16 tray icon remains legible and sharp at 100%, 125%, 150%, and 200% DPI scaling.
- [ ] Waking from sleep/hibernation refreshes all wireless peripherals within 5 seconds.
- [x] Idle CPU usage stays under ~1% and RAM usage remains minimal.
- [ ] Fullscreen game mode properly applies configured suppression/opacity rules.
