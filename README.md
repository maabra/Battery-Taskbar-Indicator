# TrayCharge

**See the battery levels of your connected devices from the taskbar or menu bar.** TrayCharge puts your devices in one small, customizable place so you can spot a low battery before it interrupts you.

> **Preview:** TrayCharge is usable now, but some device brands and platform features are still being added. Battery reporting depends on what your operating system makes available.

## Download

Choose the file for your computer from [TrayCharge Releases](https://github.com/maabra/Battery-Taskbar-Indicator/releases/latest).

| Your computer | Download |
| --- | --- |
| Windows 10 or 11, 64-bit | [TrayCharge for Windows](https://github.com/maabra/Battery-Taskbar-Indicator/releases/latest/download/TrayCharge-win-x64.zip) |
| Linux desktop, 64-bit | [TrayCharge for Linux](https://github.com/maabra/Battery-Taskbar-Indicator/releases/latest/download/TrayCharge-linux-x64.tar.gz) |
| Mac with Apple silicon | [TrayCharge for Mac (Apple silicon)](https://github.com/maabra/Battery-Taskbar-Indicator/releases/latest/download/TrayCharge-osx-arm64.tar.gz) |
| Intel Mac | [TrayCharge for Mac (Intel)](https://github.com/maabra/Battery-Taskbar-Indicator/releases/latest/download/TrayCharge-osx-x64.tar.gz) |

The first preview downloads will appear on the Releases page when a version is published. Windows and Linux packages are self-contained. macOS packages are not signed or notarized yet, so your Mac may ask you to confirm the first launch.

## Get started

- **Windows:** Unzip the download and open `TrayCharge.App.exe`.
- **Linux:** Extract the archive and run `TrayCharge.App` from your desktop session. Your desktop needs to support tray icons.
- **macOS:** Extract the download, move `TrayCharge.app` to Applications, then open it. If macOS blocks the first launch, use Finder's **Open** command from the app's context menu.

TrayCharge opens its settings window and adds an icon to the system tray or menu bar. To try it without battery devices attached, open **General & Diagnostics** and turn on **Demo / Simulated devices**.

## What it can do

- Show several battery levels together in a compact tray icon.
- Choose different icon shapes, colors, layouts, and built-in themes.
- Import your own PNG or SVG icons.
- Set low-battery alerts and quiet hours.
- Group, rename, and arrange devices to suit your setup.
- Save and restore your settings.

### Icon styles

These examples were rendered by TrayCharge's real icon renderer using sample battery readings.

![TrayCharge icon styles and group layouts](docs/images/icon-styles.png)

## Device support

TrayCharge reads the laptop battery on Windows, Linux, and macOS where the operating system exposes it. On Windows it can also read several Xbox, Bluetooth, and BLE battery sources. Linux and macOS peripheral support is more limited today, and brand-specific devices such as Logitech accessories, PlayStation controllers, and earbuds are still being worked on.

You can turn on simulated devices in settings to explore the interface while using unsupported hardware.

## How it is made

TrayCharge is a small desktop app built with C# and .NET, Avalonia for its windows and menus, and SkiaSharp for drawing the battery icons. It keeps its settings on your computer and does not require an account.

## Help and feedback

If something does not work on your computer, [open an issue](https://github.com/maabra/Battery-Taskbar-Indicator/issues) and include your operating system and device model.
