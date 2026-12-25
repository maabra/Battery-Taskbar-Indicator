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

The first preview downloads will appear on the Releases page when a version is published. All downloads are self-contained — no .NET runtime installation needed, just extract and run. macOS packages are not signed or notarized yet, so your Mac may ask you to confirm the first launch.

## Get started

- **Windows:** Unzip the download and open `TrayCharge.App.exe`.
- **Linux:** Extract the archive and run `TrayCharge.App` from your desktop session. Your desktop needs to support tray icons.
- **macOS:** Extract the download, move `TrayCharge.app` to Applications, then open it. If macOS blocks the first launch, use Finder's **Open** command from the app's context menu.

TrayCharge opens its settings window and adds an icon to the system tray or menu bar. Click the icon for a panel with all batteries, or right-click it for the menu. To try TrayCharge without battery devices attached, open **General & diagnostics** and turn on **Show demo devices**.

If TrayCharge already runs, starting it again opens its settings window.

## What it can do

- Show several battery levels together in a compact tray icon.
- Choose different icon shapes, colors, layouts, and built-in themes.
- Import your own PNG or SVG icons.
- Set low-battery alerts and quiet hours, for all devices or for one, and mute them for an hour from the tray menu.
- Get told when a device has charged, and when a battery drains unusually fast.
- See each battery's last 24 hours and an estimate of the time left.
- Group, rename, hide, and arrange devices to suit your setup.
- Undo changes with Ctrl+Z, and export or import your settings, themes, and profiles.

![TrayCharge settings window with demo devices](docs/images/settings.png)

### Icon styles

These examples were rendered by TrayCharge's real icon renderer using sample battery readings.

![TrayCharge icon styles and group layouts](docs/images/icon-styles.png)

## Device support

Battery support depends on the exact model and how it is connected. A brand name by itself does not guarantee that its products report battery information to the computer.

### Available now

- **Laptop batteries:** Windows, Linux, and macOS system battery sources. On Linux, TrayCharge also reads peripheral batteries exposed through UPower and BlueZ's standard Bluetooth battery interface.
- **Windows controllers and Bluetooth devices:** Xbox controller providers, plus Bluetooth and BLE battery levels when Windows exposes them.
- **Wireless receivers, read directly (new, needs checks with real hardware):** Logitech (HID++), Razer, ATK/VXE, VGN headsets, LAMZU, MCHOSE, ZOWIE, Fantech Raigor, and Flydigi in DirectInput mode, on Windows and Linux. On Windows also PlayStation and Switch Pro controllers. Not every model of these brands answers. On Linux, install the [udev rule](docs/linux-desktop-notes.md#raw-hid-access) first.
- **More gaming headsets (optional):** TrayCharge can read the battery-only JSON report from [HeadsetControl](https://github.com/Sapd/HeadsetControl). Install HeadsetControl separately; TrayCharge finds it by itself. It is not bundled with TrayCharge. TrayCharge only asks for battery information and limits queries to about once a minute.

HeadsetControl's model list includes battery reporting for selected **Logitech G/ASTRO, SteelSeries Arctis, HyperX Cloud, Corsair wireless, Audeze Maxwell, Sony INZONE, ROCCAT, Lenovo, Jabra, and Plantronics/Poly** headsets. For example, it lists HyperX Cloud Alpha Wireless, Cloud Flight Wireless, Cloud II Wireless, and some Kingston versions. Only the exact models marked for battery reporting are covered; other products from the same brand may not work. Check [HeadsetControl's current model and platform list](https://github.com/Sapd/HeadsetControl#supported-devices) before installing it.

This bridge is new and still needs checks with real headsets on each operating system. HeadsetControl's own supported-model list and platform column determine whether a particular combination can work.

HeadsetControl is available for [Windows, Linux, and macOS](https://github.com/Sapd/HeadsetControl#installation), and its [JSON output](https://github.com/Sapd/HeadsetControl/blob/master/docs/LIBRARY_USAGE.md) is what TrayCharge reads.

### Planned device families

These are targets for future direct support. Unless a model is covered by one of the paths above, **it is not supported just because its brand appears here**.

| Device type | Brands and families on the support roadmap |
| --- | --- |
| Controllers | Xbox Wireless, PlayStation DualSense and DualShock, Nintendo Switch Pro and Joy-Con, 8BitDo, **Flydigi Vader/Direwolf/Apex**, GameSir Nova/Cyclone, GuliKit, PowerA, Turtle Beach, Scuf, EasySMX, and BEITONG |
| Mice and keyboards | Logitech mice/keyboards and G devices, Razer, SteelSeries, Corsair, HyperX Pulsefire, ASUS ROG, MSI, Glorious, Finalmouse, Pulsar, ATK/VXE, WLmouse, Lamzu, Endgame Gear, MCHOSE, Keychron, Royal Kludge, Rapoo, Ajazz, Attack Shark, Redragon, Cooler Master, CHERRY, VAXEE, Hitscan, Kysona, G-Wolves, Arbiter Studio, NZXT, Ducky, Akko, and ZOWIE |
| Headsets and earbuds | More HyperX, Logitech/ASTRO, SteelSeries, Corsair, and Sony models; Razer, JBL Quantum, Sennheiser/EPOS, Turtle Beach, Bose, Jabra, Samsung Galaxy Buds, Google Pixel Buds, Apple AirPods, Nothing Ear, and Anker Soundcore |

Flydigi and GameSir are specifically on the controller roadmap. HyperX Cloud headsets have some optional coverage through HeadsetControl; HyperX Pulsefire mice are still on the direct-support roadmap. Some models use a USB receiver protocol rather than standard Bluetooth battery reporting, so each model and connection mode needs its own safe, tested reader.

You can turn on simulated devices in settings to explore the interface while using unsupported hardware.

## Command line

| Option | What it does |
| --- | --- |
| `--minimized` | Starts in the tray without opening the settings window |
| `--demo` | Adds simulated devices for this run |
| `--safe-mode` | Starts with custom icons and window effects turned off |
| `--list [--json]` | Prints the detected devices and exits, also without a desktop session |
| `--render-samples DIR` | Writes sample icons of every style to a folder and exits |
| `--version`, `--help` | Print the version or the options |

After three starts in a minute that did not end cleanly, TrayCharge starts in safe mode by itself. The settings window then has a button to leave it.

## How it is made

TrayCharge is a small desktop app built with C# and .NET, Avalonia for its windows and menus, and SkiaSharp for drawing the battery icons. It keeps its settings on your computer and does not require an account.

To build it, install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0):

```
dotnet run --project src/TrayCharge.App -- --demo
dotnet test tests/TrayCharge.Tests
```

| Folder | Contents |
| --- | --- |
| `src/TrayCharge.App` | Windows, tray icons, alerts, command line |
| `src/TrayCharge.Core.Devices` | Battery sources and receiver protocols, without Windows-only code |
| `src/TrayCharge.Devices.Windows` | Windows-only battery sources |
| `src/TrayCharge.Core.Tray` | Icon drawing and tooltips |
| `src/TrayCharge.Core.Config`, `src/TrayCharge.Core.Safety` | Settings and themes; alerts, history, and safe mode |

`Tmds.DBus.Protocol` has to stay on the version that Avalonia uses (0.21.3). A newer one makes the app crash at startup on Linux.

## Help and feedback

If the battery stays blank, [open an issue](https://github.com/maabra/Battery-Taskbar-Indicator/issues) and include your operating system, exact device model, and whether you connect by Bluetooth, cable, or wireless receiver. That information helps us add the right model-specific support.

## Device & brand coverage (full list)

Every brand TrayCharge tracks, the solution that applies to it today, and what comes next. A brand alone never guarantees coverage — the connection method and model decide.

**Legend:** ✅ works today via a generic provider · 🔌 dedicated protocol shipped · ⚠️ conditional (model/connection dependent, or via the optional HeadsetControl bridge) · 🔜 on the roadmap (protocol known or capturable, needs implementation + hardware verification) · ❌ out of scope (no battery surface the OS can reach)

### The solution model (detection tiers)

| Tier | How it works | What it covers |
| --- | --- | --- |
| T1 | Standard Bluetooth SIG Battery Service (0x180F / 0x2A19) — `BleGattBatteryProvider` | Any BT/BLE device implementing BAS, zero per-brand code |
| T2 | Windows PnP `DEVPKEY_Device_BatteryPercentage` — `BluetoothPnpBatteryProvider` | Everything Windows enumerates as a battery device |
| T3 | XInput + raw gamepad input providers (real device names resolved) | Xbox pads and DirectInput pads |
| T4 | Vendor HID registry — `VendorHidBatteryProvider` on Windows, `LinuxHidrawProvider` on Linux; battery queries only | Shipped: **VGN**, **ATK/VXE**, **Flydigi**, **Logitech (HID++ 2.0)**, **Razer**, **LAMZU**, **MCHOSE**, **ZOWIE**, **Fantech Raigor** 🔌, plus **PlayStation** and **Switch Pro** 🔌 on Windows. Extension point for every future chipset/brand |
| T5 | Optional [HeadsetControl](https://github.com/Sapd/HeadsetControl) JSON bridge | Logitech G/ASTRO, SteelSeries Arctis, HyperX Cloud, Corsair, Audeze, Sony INZONE, ROCCAT, Lenovo, Jabra, Poly headsets |
| T6 | System battery providers | Laptop internal batteries on Windows/Linux/macOS |

### Past list — companies #1–150

**Mice & keyboards.** Bluetooth models are ✅ (T1/T2) with zero per-brand code; 2.4 GHz dongle models need a per-chipset protocol (T4/🔜).

- ✅/⚠️ today over Bluetooth: Cherry (BT models), A4Tech, Trust, Kensington, Satechi, Belkin, Keychron, NuPhy, Lofree, Akko, Epomaker, Royal Kludge, Ducky (BT models), Leopold, PFU/HHKB, Realforce, Filco Convertible, Varmilo, IQUNIX, MelGeek, KiiBOOM, Yunzi/YUNZII, Cidoo, Womier, Feker, MonsGeek, Wobkey, Qwertykeys, Meletrix, NocFree, ZSA (Moonlander/ErgoDox EZ/Voyager), Dygma, Kinesis, Targus, Perixx, Evoluent, Contour Design, ProtoArc, Arteck, Seenda, Jelly Comb, Elecom, Sanwa Supply, Buffalo, iClever, Brydge, Hama, Speedlink, Vivanco, Ugreen, Baseus, Xiaomi, Huawei, Honor, Fujitsu (via T6)
- 🔌 shipped: **VGN / VXE** (T4 registry), **Logitech receivers** (T4 registry, HID++ 2.0 battery features; read-only queries, up to 6 paired slots), **Razer**, **LAMZU**, **MCHOSE**, **ZOWIE**, **Fantech Raigor** (T4 registry; written from public protocol notes and not yet checked on real hardware)
- 🔜 roadmap (dongle protocols to capture/verify): Corsair, SteelSeries, HyperX, ASUS (ROG), MSI, Alienware, Glorious, Pulsar, Redragon, Mad Catz, Finalmouse, Endgame Gear, Ninjutso, G-Wolves, Vaxee, Hitscan, Pwnage, Xtrfy, Mountain, Darmoshark, Zaopin, Ajazz, Attack Shark, AULA, Delux, RedSquare/Dark Project, Genesis, Endorfy, AQIRYS, Arozzi, Thermaltake, Gigabyte (AORUS), Acer (Predator/Nitro), NZXT, Riotoro, Fnatic Gear, Roccat

**Headsets & earbuds.** Almost all ✅ over Bluetooth (T1/T2). Gaming headsets: ⚠️ via the HeadsetControl bridge (T5) or 🔜 via direct dongle protocols.

- ✅ today: Sony, Bose, Sennheiser, Jabra, Poly, Audio-Technica, JBL, Beats, Skullcandy, Shokz, Anker (Soundcore), Bang & Olufsen, Bowers & Wilkins, Focal, Audeze, Beyerdynamic, AKG, Shure, Marshall, Edifier, SoundPEATS, 1MORE, Nothing, Google (Pixel Buds), OnePlus, EPOS, Yealink, Koss, Creative, JLab, Baseus, Xiaomi, Huawei, Honor
- ⚠️ via T5: Logitech G/ASTRO, SteelSeries Arctis, HyperX Cloud, Corsair, Audeze Maxwell, Sony INZONE, ROCCAT, Lenovo, Jabra, Poly
- 🔜 roadmap: HyperX Pulsefire, SteelSeries, Corsair, Razer, ASUS ROG, MSI, Turtle Beach, Cooler Master, Alienware, Roccat

**Remaining dongle-only gaps with no public protocol.** Corsair, Glorious, Keychron (2.4 GHz mode), Rapoo, Ajazz, Huion/XP-Pen pens and 3Dconnexion do not document their receiver protocols, and no complete community capture exists yet — implementing them blind would mean guessing at write frames, which is unsafe on devices that share receivers with firmware updates. They stay 🔜 until a capture lands; known community starting points if you want to help: ckb-next (Corsair), OpenTabletDriver (Huion/XP-Pen), the 3DxWare SDK (3Dconnexion).

**Controllers.** ✅ today via T3 (XInput/DirectInput, real names resolved).

- ✅/🔌: Flydigi 🔌 (T4, DInput), 8BitDo, GuliKit, SCUF Gaming, PowerA, EasySMX-class DInput pads, Microsoft Xbox (T2/T6)
- 🔌 PlayStation DualSense/DualShock and Switch Pro: read directly on Windows, through the kernel and UPower on Linux
- 🔜 roadmap: Joy-Con, GameSir Nova/Cyclone (dedicated dongle protocol)

**Tablets & specialty input.** 🔜 roadmap — Wacom, Huion, XP-Pen, 3Dconnexion (all need per-vendor protocol captures).

### Next list — companies #151–650

**1 · Pro wireless audio, mics & intercoms (#151–200).** Receivers present as plain USB audio endpoints with no battery surface → ❌, unless a model also pairs as BLE and exposes BAS → ⚠️ (T1). DECT enterprise gear ❌.

- ⚠️ possible via T1 if paired as BLE: RØDE (Wireless GO/PRO), DJI Mic, Hollyland, Saramonic, Comica, Boya, Synco, Samson, MIPRO, Electro-Voice, Line 6 (Relay), Boss, XVive, NUX, Joyo, Lekato, Donner, M-VAVE, CME (WIDI), Koss (RF), Pyle, Phenyx Pro
- ❌ out of scope (dedicated RF/DECT, no PC battery API): Shure (GLX-D/Axient), Lectrosonics, Wisycom, Zaxcom, Godox, Clear-Com, Riedel, Telex, Eartec, HME, Vokkero, Axon, Snom, JPL Telecom, VTech, Gigaset, Spectralink, Ascom, Mitel, Avaya, Cisco, Grandstream, Fanvil, Alcatel-Lucent Enterprise, Panasonic (Business), Uniden, AT&T (Business/SOHO), RSQ

**2 · Home theater, WiSA/Kleer & assistive audio (#201–250).** Subwoofer/rear kits and WiSA links have no battery reporting → ❌. TV headphones in Bluetooth mode ✅ (T1/T2). Hearing-assist and tour-guide RF ❌ (medical/proprietary).

- ✅ via T1/T2 in BT mode: Avantree, SIMOLIO, Artiste, Sennheiser (BT-mode models), Polk (BT kits), LG/Samsung (BT-mode rear kits)
- ❌ out of scope: Sonos, WiSA (Association/Brands), Platin Audio, Klispsch, Vizio, SVS, REL Acoustics, JL Audio, MartinLogan, Definitive Technology, Paradigm, Kanto, Audioengine, Amphony, Dynasty ProAudio, Rocketfish, Sennheiser (RS RF), TV Ears, ClearSounds, Geemarc, Amplicomms, Bellman & Symfon, Phonak (Roger), Oticon, ReSound, Starkey, Widex, Signia, Unitron, Cochlear, MED-EL, Sennheiser (MobileConnect/Tours), Williams AV, Listen Technologies, Beyerdynamic (Unite), Bosch (Integrus/Dicentis), Taiden, Televic, Audix, Clockaudio, QSC, Biamp, ClearOne, Stem Audio

**3 · Specialty gaming, high-polling dongles & OEM RF (#251–300).** Dongle mice/keyboards share the Telink/PixArt/Beken chipset problem → 🔜 via the T4 registry (one chip-family protocol covers many brands). Controllers ✅ via T3; console adapters ❌.

- 🔜 roadmap (2.4 GHz dongle mice/keyboards): Vaxee (4K), ATK Gear, SCYROX, WAIZOWL, Sprime, Arbiter Studio, Wraith Esports, Kysona, Incott, Rawm, TeeVolution, Motospeed, Machenike, Thunderobot, Hator, Dream Machines, Gembird, Natec, Defender, Oklick, Sven, Canyon, Tracer, Esperanza, Media-Tech
- ✅ via T3: Beitong (Betop), EasySMX, Mobapad, NYXI, Binbok, Retro Fighters, Retro-Bit, Hori, Nacon, PDP (Victrix), HexGaming, Battle Beaver, AIM Controllers, BigBig Won, Mayflash, Qanba
- ❌ out of scope: Brooks Gaming, XIM, Cronus (Zen/Max), Titan (ConsoleTuner), Thrustmaster, Fanatec (USB hubs/rims with no battery surface), Astro (via T5 ⚠️ where HeadsetControl supports the model)

**4 · Barcode scanners, POS, warehouse & industrial RF (#301–350).** Bluetooth-paired scanners ✅ (T1/T2); cradled/sub-GHz RF, printers, payment and RFID infrastructure ❌.

- ✅ via T1/T2 (BT mode): Zebra, Honeywell, Datalogic, Opticon, Unitech, CipherLab, Newland AIDC, Socket Mobile, Inateck, Eyoyo, Netum, Tera, Symcode, Mindeo, Sunlux, Cognex (BT models), Keyence (BT models), Symbol (Zebra), Sato, Bixolon, Star Micronics, Epson (POS)
- ❌ out of scope: NADAMOO, Alacrity, TSC Printronix, Ingenico, Verifone, PAX, Feitian, Yubico, AuthenTrend, Kensington (Security), RFIDeas, HID Global, Elatec, ACS, SpringCard, Identiv, Omnikey, Thales, Impinj, Alien Technology, ThingMagic, Nordic ID, Chainway, Urovo, Point Mobile, M3 Mobile, Casio (IT), Advantech

**5 · Industrial remotes, cranes, drones & RC telemetry (#351–400).** ❌ out of scope across the board — safety-rated proprietary RF with no OS-reachable battery surface.

- ❌: HBC-radiomatic, Hetronic, Cattron, Autec, Tele Radio, NBB Controls, Ikusi, Scanreco, Magnetek, Akerstroms, Jay Electronique, Abrem, Cavotec, Kar-Tech, Laird Connectivity, Cervis, Eaton, Schneider Electric, Banner Engineering, Siemens, Kuka, ABB, DJI (OcuSync), Autel Robotics, Skydio, Parrot, Futaba, Spektrum, FrSky, RadioMaster, TBS, Jumper, FlySky, Graupner, Jeti, Sanwa (Airtronics), KO Propo, Hitec, Multiplex, PowerBox, Skydroid, Herelink, SIYI, ImmersionRC, BetaFPV, Walkera, Radiolink, DumboRC, Turbo Racing, Traxxas

**6 · Photography, cinema, lighting & broadcast (#401–450).** Triggers, DMX links and video transmitters expose no battery API → ❌. A few camera-brand transmitters are 🔜 only if a safe public protocol is documented.

- ❌: PocketWizard, Profoto, Elinchrom, Broncolor, Phottix, Yongnuo, Neewer, Westcott, Paul C. Buff, Cactus, Hähnel, Vello, Pixel, CamRanger, Teradek, SmallHD, Tilta, ARRI, Preston Cinema, cmotion, Chrosziel, PDMOVIE, SmallRig, LumenRadio, City Theatrical, Astera, Aputure, Nanlite, Litepanels, Accsoon, Vaxis, Swit, CVW, Moma/Shimbol, Nyrius, IOGEAR, PeakDo, ScreenBeam, Barco (ClickShare), Kramer (VIA), Mersive, BenQ (InstaShow), Yealink (RoomCast/WPP), Maxhub, ViewSonic, Clevertouch, Epson (ELPWP), Canon, Nikon, Sony (Alpha Radio/RMT)

**7 · Presentation remotes, air mice & smart home RF (#451–500).** Most clickers/air mice are plain HID keyboards with no battery report → ⚠️/❌; BLE models ✅ (T1). Smart-home, alarm and garage RF ❌.

- ⚠️ conditional (BLE models via T1, e.g. Logitech Spotlight-class): DinoFire, Norwii, AMERTEER, Doosl, Kensington (Presenter), Gyration, Rii, WeChip, Dupad Story, Minix, Ugoos, Pepper Jobs, Viboton, SofaBaton
- ❌ out of scope: URC, RTI, Control4, Crestron, Savant, Lutron, Somfy, Bond, BroadLink, EnOcean, YoLink, Ajax Systems, DSC, Qolsys, 2GIG, Honeywell Home (Resideo), Simplisafe, Ring (Alarm), Verisure, Homematic IP, ELV/eQ-3, Intertechno, Trust (KlikAanKlikUit), NEXA, Chacon/DiO, Brennenstuhl, Flic, Turn Touch, Mousr/Savi, Chamberlain/LiftMaster, Hormann, FAAC, Came, BFT, Nice, Linear

**8 · VR/AR, mocap, sim racing & fitness (#501–550).** VR trackers and mocap use closed low-latency links → ❌. Fitness: ANT+ only → ❌, but BLE-capable models ✅ (T1/T2).

- ❌ out of scope: HTC (Vive), Valve (Index), Meta (Quest), Pico, SlimeVR, HaritoraX, Tundra Labs, Manus, Noitom, Xsens, OptiTrack, Vicon, Ultraleap, Bigscreen, Pimax, Simagic, Moza Racing, Simucube, Asetek, Heusinkveld, Quarq (SRAM AXS), Shimano (Di2), Campagnolo (EPS), Magura, RockShox, Fox, SRM, Stages, Zwift controllers
- ✅/⚠️ via T1/T2 (BLE battery when paired): Garmin, Wahoo, Polar, Suunto, Whoop, Bryton, Hammerhead, Lezyne, CatEye, Tacx, Elite Cycling, Saris, PowerTap, Favero, 4iiii, Stryd, Coros, Magene, iGPSPORT, CooSpo, XOSS

**9 · Medical, dental, automotive & security cameras (#551–600).** ❌ out of scope by design — patient-safety and encrypted OEM RF links are never probed; cloud/base-station cameras expose no local battery API.

- ❌: Dexcom, Abbott (FreeStyle Libre), Medtronic, Tandem Diabetes, Insulet, BIOTRONIK, Boston Scientific, Welch Allyn, GE HealthCare, Philips Healthcare, Mindray, Nihon Kohden, Masimo, Spacelabs, 3Shape, Dentsply Sirona, Align Technology, KaVo, NSK Dental, W&H, A-dec, Midmark, Carl Zeiss Meditec, Stryker, Arthrex, Olympus (Medical), Autel (Automotive), Launch Tech, Snap-on, Bosch (Automotive), Denso, Continental, Hella, Valeo, Magna, Lear, Schrader, Viper, Compustar, Clifford, Python, Avital, DroneMobile, Garmin (Automotive/RV), Furrion, Haloview, Yakry, TadiBrothers, Eufy/Anker (Security), Arlo

**10 · Metering, scientific, power tools & RF chipsets (#601–650).** Weather/BBQ probes are app- or cloud-bound → ⚠️/❌; survey and tool RF ❌. The chipset vendors are the key note: **Nordic ESB, Telink, PixArt, Beken and Cypress/Infineon SoCs power the dongles behind most of categories 3 and 7** — the T4 registry is where a per-chipset protocol lands, and one capture then covers dozens of brands at once.

- ⚠️/❌: Fluke, Extech, Testo, Fieldpiece, Yellow Jacket, Kestrel, Davis Instruments, Ambient Weather, Ecowitt, AcuRite, La Crosse Technology, Oregon Scientific, Tempest, ThermoPro, Inkbird, Maverick, FireBoard, MEATER, Weber (Connect), Combustion Inc., ThermoWorks, Topdon, FLIR, Seek Thermal, Hikmicro, Leica Geosystems, Trimble, Topcon, Hilti, Bosch (Pro Tools), Makita (AWS), DeWalt, Metabo, Festool, Milwaukee Tool, Stihl, Husqvarna, John Deere, Ag Leader, Raven Industries, Zebra (RFID/Location), Ubisense, Sewio, Pozyx
- 🔌 chipset targets for T4 registry expansion: Nordic Semiconductor (Enhanced ShockBurst), Telink Semiconductor, PixArt Imaging, Beken Corporation, Cypress/Infineon (WirelessUSB)

### How a 🔜 brand becomes ✅

Each proprietary dongle family needs one safe, read-only protocol capture (USB capture of the receiver's battery query, or a documented public spec), contributed as a row in the T4 vendor registry — the same pattern that shipped VXE and Flydigi. Hardware in hand and a capture available? [Open an issue](https://github.com/maabra/Battery-Taskbar-Indicator/issues) and we will walk through it together.

---

## Windows installer (Inno Setup 6)

A per-user installer script lives at `packaging/windows/TrayCharge.iss`.

1. Publish the app first (framework-dependent win-x64):
   `dotnet publish src/TrayCharge.App -c Release -r win-x64 --self-contained false -o artifacts/publish/win-x64`
2. Compile with Inno Setup 6 (x64 or x86 edition both fine):
   `ISCC.exe packaging\windows\TrayCharge.iss`
3. Result: `artifacts\installer\TrayCharge-Setup-<version>-win-x64.exe`

Notes:
- Installs to `%LOCALAPPDATA%\Programs\TrayCharge` without admin rights (override dialog offered); the installer ships framework-dependent, so it needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) and Windows 10 2004+ x64. (The plain ZIP download from the Releases page is self-contained and needs nothing installed.)
- Optional desktop shortcut task; the app's own in-app setting handles launch-at-login.
- Uninstall leaves user settings in `%APPDATA%\TrayCharge` on purpose; delete that folder manually for a full cleanup.
