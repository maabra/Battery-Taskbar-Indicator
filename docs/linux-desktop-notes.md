# TrayCharge on Linux desktops

How TrayCharge behaves across Linux window systems, desktop environments, and compositors,
and which features depend on what is installed.

## Tray integration (StatusNotifierItem)

TrayCharge uses the [StatusNotifierItem (SNI) / D-Bus](https://www.freedesktop.org/wiki/Specifications/StatusNotifierItem/)
protocol, which is the native tray mechanism on modern Linux desktops.

| Environment | Behavior |
|---|---|
| **GNOME (Wayland or X11)** | Needs an SNI host extension (e.g. *AppIndicator and KStatusNotifierItem Support*). Without one, no tray area exists. |
| **KDE Plasma (KWin)** | Native SNI support in the system tray. Works out of the box. |
| **Hyprland** | Supports `org.kde.StatusNotifierItem` via the `tray` plugin section; older configs may need `misc: hot_edges` style setup or a compatible tray. |
| **X11 (any EWMH WM)** | Works with any SNI-capable panel/starter (xfce4, lxqt, stalonetray, etc.). |
| **Window managers (i3, sway, …)** | Depends on a tray bar that implements SNI (i3bar does not; waybar does). |

### Panel/shell restart recovery

When the SNI watcher (`org.kde.StatusNotifierWatcher`) disappears and reappears — panel
restart, shell crash, extension reload — TrayCharge's `StatusNotifierWatcherMonitor` detects
the `NameOwnerChanged` transition and re-registers every exported tray item automatically.

## Window-state detection (fullscreen / maximized)

`LinuxContextProbe` reads EWMH properties through `xprop`:

- `_NET_ACTIVE_WINDOW` from the root window, then
- `_NET_WM_STATE` of the active window (`_NET_WM_STATE_FULLSCREEN`, `_NET_WM_STATE_MAXIMIZED_HORZ/VERT`).

This powers *Appearance → Adapt to the desktop* and the option to hold back alerts in
fullscreen under *Alerts & history*, matching the Windows behavior.

Requirements and limits:

- **X11 sessions**: fully supported when the `xprop` utility (xorg-utils) is installed and the
  window manager tracks `_NET_ACTIVE_WINDOW` (all mainstream EWMH WMs do).
- **XWayland windows**: works when `DISPLAY` is exported (XWayland provides EWMH).
- **Pure Wayland sessions**: no standardized active-window/fullscreen protocol exists, so the
  state is reported as *unknown* and TrayCharge keeps its last known state (defaults to
  "not fullscreen" — no hiding, no dimming). KWin exposes a scripting API that a future
  version could use.
- Non-EWMH tilers (some i3 setups without `xprop` support) fall back to the same *unknown*
  behavior.

## Alpha / blur / compositor effects

TrayCharge draws its flyout and settings windows with Avalonia transparency. Compositor
behavior differs:

- **KWin (Plasma)**: supports per-window opacity and blur through window rules; TrayCharge
  windows follow the desktop's global transparency setting.
- **Mutter (GNOME)**: blur is not exposed per-application; windows render with plain
  translucency or opaque fallback depending on the `gtk-shell` / experimental features.
- **Hyprland**: applies its own blur/opacity to all toplevel windows; no per-app control is
  needed — set your blur config and TrayCharge windows inherit it.
- **X11 without a compositing manager**: translucency is unavailable; Avalonia falls back to
  opaque windows automatically. No configuration needed.

There is no TrayCharge-specific compositor configuration: the app deliberately follows each
desktop's global appearance settings.

## Battery sources

All sources are read. When several of them see the same device, it is listed once:

1. **sysfs** (`/sys/class/power_supply/BAT*`) — internal batteries.
2. **Direct UPower D-Bus** (`org.freedesktop.UPower` on the system bus) — no external tools required.
3. **`upower --dump`** — for systems where the direct system bus lookup is restricted.
4. **BlueZ `org.bluez.Battery1`** via `busctl` — Bluetooth peripherals (mice, keyboards,
   headsets) that report battery over GATT.

5. **hidraw** (`/dev/hidraw*`) — wireless receivers that only answer the vendor's own battery
   query. Needs the rule below.
6. **HeadsetControl** — when it is installed.

`TrayCharge.App --list` prints what these sources find.

### Raw HID access

By default only root may open `/dev/hidraw*`. The rule file gives the logged-in user access to
the receivers that TrayCharge knows, and to no other devices. It is in the Linux download and in
`packaging/linux/`:

```
sudo cp 70-traycharge.rules /etc/udev/rules.d/
sudo udevadm control --reload-rules && sudo udevadm trigger --subsystem-match=hidraw
```

If you installed the older `99-traycharge.rules`, delete it. Its name sorts after the system
rule that grants the access, so it had no effect.

TrayCharge opens a receiver only for a battery query and stops asking for a while when it does
not answer.

## Known gaps (validated as "works on paper", pending native-hardware checks)

- The receiver protocols have only been tested against recorded and constructed messages, not
  against real receivers.
- UPower has been tested against a simulated UPower service, not a real one.
- BlueZ Battery1 discovery has only been tested against `busctl` output fixtures.
- Fullscreen detection has not been exercised on a real Wayland session (by design it
  reports *unknown* there).
- Panel-restart recovery logic is unit-tested but not yet validated against a live GNOME
  extension reload.
