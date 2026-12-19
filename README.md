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

Battery support depends on the exact model and how it is connected. A brand name by itself does not guarantee that its products report battery information to the computer.

### Available now

- **Laptop batteries:** Windows, Linux, and macOS system battery sources. On Linux, TrayCharge also reads peripheral batteries exposed through UPower and BlueZ's standard Bluetooth battery interface.
- **Windows controllers and Bluetooth devices:** Xbox controller providers, plus Bluetooth and BLE battery levels when Windows exposes them.
- **More gaming headsets (optional):** TrayCharge can read the battery-only JSON report from [HeadsetControl](https://github.com/Sapd/HeadsetControl). Install HeadsetControl separately, then restart TrayCharge. It is not bundled with TrayCharge. TrayCharge only asks for battery information and limits queries to about once a minute.

HeadsetControl's model list includes battery reporting for selected **Logitech G/ASTRO, SteelSeries Arctis, HyperX Cloud, Corsair wireless, Audeze Maxwell, Sony INZONE, ROCCAT, Lenovo, Jabra, and Plantronics/Poly** headsets. For example, it lists HyperX Cloud Alpha Wireless, Cloud Flight Wireless, Cloud II Wireless, and some Kingston versions. Only the exact models marked for battery reporting are covered; other products from the same brand may not work. Check [HeadsetControl's current model and platform list](https://github.com/Sapd/HeadsetControl#supported-devices) before installing it.

This bridge is new and still needs checks with real headsets on each operating system. HeadsetControl's own supported-model list and platform column determine whether a particular combination can work.

HeadsetControl is available for [Windows, Linux, and macOS](https://github.com/Sapd/HeadsetControl#installation), and its [JSON output](https://github.com/Sapd/HeadsetControl/blob/master/docs/LIBRARY_USAGE.md) is what TrayCharge reads.

### Planned device families

These are targets for future direct support. Unless a model is covered by the Windows or optional HeadsetControl paths above, **it is not supported just because its brand appears here**.

| Device type | Brands and families on the support roadmap |
| --- | --- |
| Controllers | Xbox Wireless, PlayStation DualSense and DualShock, Nintendo Switch Pro and Joy-Con, 8BitDo, **Flydigi Vader/Direwolf/Apex**, GameSir Nova/Cyclone, GuliKit, PowerA, Turtle Beach, Scuf, EasySMX, and BEITONG |
| Mice and keyboards | Logitech mice/keyboards and G devices, Razer, SteelSeries, Corsair, HyperX Pulsefire, ASUS ROG, MSI, Glorious, Finalmouse, Pulsar, ATK/VXE, WLmouse, Lamzu, Endgame Gear, MCHOSE, Keychron, Royal Kludge, Rapoo, Ajazz, Attack Shark, Redragon, Cooler Master, CHERRY, VAXEE, Hitscan, Kysona, G-Wolves, Arbiter Studio, NZXT, Ducky, Akko, and ZOWIE |
| Headsets and earbuds | More HyperX, Logitech/ASTRO, SteelSeries, Corsair, and Sony models; Razer, JBL Quantum, Sennheiser/EPOS, Turtle Beach, Bose, Jabra, Samsung Galaxy Buds, Google Pixel Buds, Apple AirPods, Nothing Ear, and Anker Soundcore |

Flydigi and GameSir are specifically on the controller roadmap. HyperX Cloud headsets have some optional coverage through HeadsetControl; HyperX Pulsefire mice are still on the direct-support roadmap. Some models use a USB receiver protocol rather than standard Bluetooth battery reporting, so each model and connection mode needs its own safe, tested reader.

You can turn on simulated devices in settings to explore the interface while using unsupported hardware.

## How it is made

TrayCharge is a small desktop app built with C# and .NET, Avalonia for its windows and menus, and SkiaSharp for drawing the battery icons. It keeps its settings on your computer and does not require an account.

## Help and feedback

If the battery stays blank, [open an issue](https://github.com/maabra/Battery-Taskbar-Indicator/issues) and include your operating system, exact device model, and whether you connect by Bluetooth, cable, or wireless receiver. That information helps us add the right model-specific support.
