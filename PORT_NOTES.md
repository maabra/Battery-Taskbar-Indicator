# BatteryHub port notes (Wave 1) — from krisgfx9/Wireless-Device-Battery-Monitor (cloned at _ref_batteryhub)

## Harness facts (TrayCharge)
- Interface: src/TrayCharge.Core.Devices/VendorHidProtocols.cs
  - `bool UsesFeatureReports => false;` (line ~45) — anchor for inserting new members.
  - `IReadOnlyList<byte[]> BuildFeatureQueries(ushort featureReportLength, string pid) => [];` (~line 52)
  - `VendorReading` record (line 4): (int Percent, bool Charging, ConnectionType Connection, int? VoltageMv, bool PercentKnown = true) + IsSane prop.
- Provider: src/TrayCharge.Devices.Windows/VendorHidBatteryProvider.cs
  - Protocols list (lines ~25-31): VxeVendorProtocol, FlydigiVendorProtocol, LogitechHidppVendorProtocol, RazerVendorProtocol.
  - PollAsync matches: `vid.Equals(protocol.VidToken, OrdinalIgnoreCase)` + `protocol.Pids`.
  - ProbeCollection: CreateFile(overlapped) -> HidD_GetPreparsedData -> HidP_GetCaps -> protocol.MatchesCollection(page,inLen,outLen) -> UsesFeatureReports? ProbeFeature : BuildQueries/Transact/Parse loop -> BuildDevice.
  - Helpers: Transact(handle,request,responseLength) (write+read overlapped), TransactFeature, ReadProductString, ExtractToken, BuildDevice(handle,interfacePath,protocol,percent,charging,connection,voltageMv).
  - Cache: servedKeys + _cache with CacheGrace 10min.

## Planned interface additions (insert after `bool UsesFeatureReports => false;`)
```csharp
    /// <summary>True when the device reports battery spontaneously in input reports; the provider only listens.</summary>
    bool IsPassive => false;

    /// <summary>Parses one passive input report; returns null when it carries no battery reading.</summary>
    VendorReading? ParsePassive(ReadOnlySpan<byte> report) => null;

    /// <summary>Extra time (ms) to keep reading frames after the write until one parses (multi-frame replies).</summary>
    int ReadRetryDeadlineMs => 0;

    /// <summary>Alternative vendor id tokens (e.g. same protocol on a second VID); VidToken still applies.</summary>
    IReadOnlyList<string>? VidTokens => null;
```
## Provider edits
1. Protocols list: add `new RaigorVendorProtocol(), new PlayStationVendorProtocol(), new SwitchProVendorProtocol(),` after RazerVendorProtocol.
2. Vid match:
```csharp
if (!vid.Equals(protocol.VidToken, StringComparison.OrdinalIgnoreCase)
    && protocol.VidTokens?.Contains(vid, StringComparer.OrdinalIgnoreCase) != true) continue;
```
3. After MatchesCollection check, before UsesFeatureReports branch:
```csharp
            if (protocol.IsPassive)
                return ProbePassive(handle, interfacePath, protocol);
```
4. New method ProbePassive (read-only listen ~700ms, ParsePassive each report, first sane wins -> BuildDevice).
5. Transact multi-read: when protocol.ReadRetryDeadlineMs > 0, keep reading frames until Parse succeeds or deadline (pass protocol into query loop; simplest: change loop to call protocol.Parse per frame within deadline).

## Protocol specs (ported from _ref_batteryhub/src/drivers)

### RaigorVendorProtocol (raigor.cpp) — Fantech Raigor III/II WG10 + Sharkoon 1EA7:0066/0064, 32C2:0064/0066 dongles
- Collection: usagePage 0xFFB5, usage 0x0001, in 8, out 8. (MatchesCollection: page==0xFFB5 && inLen==8 && outLen==8)
- Query (output): [B5 05 00 00 00 00 00 00]
- Replies are 8-byte frames, B5-prefixed, streamed; accept:
  - r[0]==0xB5 && r[1]==0x05 && r[2]==0x94 && r[3]==0x04 && r[6]<=100 -> pct=r[6] (status page chunk 0x94)
  - r[0]==0xB5 && r[1]==0x67 && r[7]<=100 -> pct=r[7] (wake/heartbeat)
- No charging info. Needs multi-frame read (ReadRetryDeadlineMs=1200). graceSec 1800 -> not modeled; fine.
- VidToken "1ea7", VidTokens ["32c2"].

### PlayStationVendorProtocol (playstation.cpp) — VID 054C, PASSIVE
- PIDs: DS4: 05c4, 09cc, 0ba0; DualSense: 0ce6, 0df2 (Edge).
- Collection: page 0x01 usage 0x05 (gamepad). inLen>64 => Bluetooth.
- Passive read reports:
  - DS4: r[0]==0x01 -> at=30; r[0]==0x11 -> at=32; else skip. If r[0]==0x01 && bt -> skip (reduced BT report).
    level=r[at]&0x0F; cable=(r[at]&0x10)!=0; pid 0ba0 && r[at]==0 -> adapter w/o pad -> skip.
    pct = cable ? (level>=11?100:level*10) : level*10+5 (clamped); charging = cable && level<11.
    USB (not bt) && !cable && pid!=0ba0 -> pct unknown (PercentKnown=false) — emulated dongles.
  - DualSense: r[0]==0x01 -> at=53; r[0]==0x31 -> at=54; else skip. If r[0]==0x01 && bt -> skip.
    level=r[at]&0x0F; state=r[at]>>4; pct=level*10+5; charging = state==1; state==2 -> pct=100, charging=true.
- Name: DS4->"DualShock 4", 0df2->"DualSense Edge", else "DualSense".
- Connection: bt? Bluetooth : (0ba0? adapter : USB cable) — map to ConnectionType.

### SwitchProVendorProtocol (switch_pro.cpp) — VID 057E PID 2009, PASSIVE
- Collection page 0x01 usage 0x04/0x05, inLen>=13.
- Listen for report r[0]==0x30, len>=13: level=(r[2]&0xE0)>>5 (0..4); pct=25*level; charging=(r[2]&0x10)!=0 && level<4.
- Name "Nintendo Switch Pro Controller" (or product string).

## Next waves (specs to fetch from _ref_batteryhub/src/drivers later)
- lamzu.cpp (4.8K), mchose.cpp (6.7K, VID 5253), vgn.cpp (3.3K), msi.cpp (5.9K), zowie.cpp (5.5K),
  wlmouse.cpp (6K), gamesir_sapjoy.cpp (4.5K), ajazz_ak992.cpp (2.4K), bloody.cpp (4.9K),
  steelseries_elite.cpp (5.1K), finalmouse.cpp (6.6K), glorious.cpp (7.9K), glorious_model_i2.cpp (3.9K, passive),
  gamesir.cpp (7.5K), endgame.cpp (3.9K), vaxee.cpp (3.7K), scyrox.cpp (3.4K),
  BIG: hyperx (27K), keychron (27K), rog (20K), pulsar (18K), corsair (14K), eightbitdo (15K), steelseries (15K), rapoo (11K passive), darmoshark (12K)

## ZOWIE (BenQ, VID 04a5) — ported from BatteryHub `zowie.cpp`
- **EC-CW series** (EC1/EC2/EC3-CW): PIDs `8005` (USB cable → charging, `UsbHid`) and `8006` (2.4 GHz receiver). Unnumbered 64-byte output `[00 A5 03]` on any collection with page ≥ `0xFF00` or `0x00FF` (Enhanced Receiver) and outLen 65. Reply `[mV lo][mV hi][percent]`; mV = 0 → "not linked" (`PercentKnown=false`). Percent byte used when 1–100, else interpolated from voltage via `ZowieDischarge.Percent` (LED-threshold anchors 4200/4000/3890/3760/3680/3500 mV → 100/75/50/25/10/0 %).
- **DW series + U2** (U2-DW, S2-DW …): split-channel. Command collection page `0xFF03`/outLen 16 gets `[08 B4 15]`; the reply arrives as input report `0x09` on the sibling collection page `0xFF04`/inLen 16 (1.5 s deadline, stale frames flushed first). `mV = ([1]*256 + [2]) * 10`, requires `[4] == 0xC8`, rejects `[1] == 0xE6`. PIDs `800a` (DW receiver) / `8008` (U2 receiver) are radio → charging inferred from the per-receiver **charge trend** (+50 mV over trough → on dock, −20 mV off peak → off, first reading ≥ 4250 mV → charging); any other PID = cable → always charging. Name fixes: `8008` → "ZOWIE U2", empty/"Receiver" product strings → "ZOWIE DW mouse".
- **Harness additions:** `Parse(queryIndex, usagePage, response, pid)` overload (default delegates to the 3-arg form), `UsesSplitChannels` + `MatchesReplyCollection` + `SplitReadDeadlineMs` (provider's new `ProbeSplit` opens both handles), and `NameFor(productName, vid, pid)` (applied in `BuildDevice`). All default-implemented; no existing protocol changed behavior.

## ZOWIE (BenQ, VID 04A5) — ported 2026-12-19

Sources: community reverse engineering (github.com/yleshchuk/zowie-battery,
github.com/IgnacioBarb/zowie-battery-tray). Only the read-only battery query below is ever
sent — other EC-CW vendor commands reboot the receiver and unpair the mouse.

### EC-CW series (EC1/EC2/EC3-CW)
- PIDs: 8005 (USB cable → charging), 8006 (2.4 GHz receiver).
- Collection: unnumbered 64-byte output reports (outLen 65); the Enhanced Receiver declares
  usage page 00FF instead of FFxx, so both match.
- Query: `[00 A5 03]`. Reply: `[mV lo][mV hi][pct]`. mV = 0 when the mouse is unlinked
  (→ PercentKnown = false, no stale percentage shown).
- Percent is derived from the mouse's own LED threshold anchors:
  4200/4000/3890/3760/3680/3500 mV ↔ 100/75/50/25/10/0 %, linearly interpolated.

### DW series / U2 (split-channel)
- PIDs: 800A (DW receiver), 8008 (U2 receiver); any other PID ⇒ mouse is on the cable.
- The query is written to the command collection on usage page FF03 (outLen 16):
  report `08 [B4 15]`.
- The reply arrives as an input report on the *sibling* collection on usage page FF04
  (inLen 16): `09 [rawHi][rawLo] [xx] [C8]` with mV = (rawHi*256 + rawLo) * 10;
  `09 E6` is an error frame and is ignored.
- The provider opens both collections (`UsesSplitChannels` / `MatchesReplyCollection`),
  flushes stale frames, writes the query on the command handle, then listens on the reply
  handle until a frame parses or 1500 ms (`SplitReadDeadlineMs`) elapse.
- Wireless charging is inferred from the voltage trend (zowie-battery-tray rules):
  a fresh trend resting ≥ 4250 mV counts as charging; while charging, a drop ≥ 20 mV from
  the peak ends it; otherwise a rise ≥ 50 mV from the trough starts it.

### Harness extensions added for ZOWIE
- `IVendorBatteryProtocol.Parse(..., string pid)` overload (pid context for per-receiver
  state and cable detection), `UsesSplitChannels`, `MatchesReplyCollection`,
  `SplitReadDeadlineMs`, and `NameFor` (display-name override, e.g. PID 8008 → "ZOWIE U2"
  because that receiver only reports "BenQ ZOWIE Gaming Mouse").


## MCHOSE — ported 2026-12-19 from three independent community captures

Sources: marsuyone/mchose-battery-tray (real-device hexdump, A7 + G87), 0xTosz/mousewatch
(feature 0x11 0x06 polling + 0xE2 push), Rapou7/offline-mchose RE guide (A7 V2/AX5/K7/M7/G3/A5).

### Mouse — `MchoseMouseVendorProtocol` (VID 5253, Realtek-based generation)
- Models: A7 / A7 V2 / L7 / M7 / AX5 / K7 Ultra / A5 V2 / G3 Ultra (mousewatch support list).
- Collection: usage page **0xFF01**, feature report **0x11**, length **65**.
- Query: command 0x0600 (LE `00 06`) bitwise inverted → `F9 FF`, remainder padded `0xFF`.
  MUST write the full 65 bytes — short writes are rejected by the stack (error 87).
- Reply (65 B): drop first 2 bytes, XOR rest with 0xFF → inverted stream `s`:
  - `s[0..1]` = device VID little-endian (`53 52` = 0x5253) — used as foreign-reply guard.
  - `s[11]` = battery level. Old firmware: raw 1–10 means 10–100 % (×10); newer: direct 0–100.
    (raw=10 is ambiguous by spec; per offline-mchose it means 100 %.)
  - `s[10]`/`s[12]` = adjacent charge status bytes (0/1 only; OR-ed, false-positive risk is
    cosmetic only). offline-mchose documents charging at data[9] on A7 V2 firmware — the
    adjacent-byte heuristic covers both layouts without guessing a fixed offset.
- MaxAttempts 3 (some dongles answer busy first).

### Keyboard — `MchoseKeyboardVendorProtocol` (VID 41e4, PID 2001, Compx-based G87)
- Collection: usage page **0xFF02**, output report **0x13**, 20 bytes (outLen==20 gate keeps
  ZOWIE EC-CW's 65-byte FF02 collection out).
- Query: `13 4A 01 00` + 16×`00` (official web driver `getBattery.wirelessCommand`).
- Reply: header `13 4A 01 00`, battery at 0-based index **5** (direct 0–100 %, e.g. 0x34=52).
  No ×10 rule here (only the mouse family documents it). Full charge → 0x64 at idx 3/4/5.
- WARNING (marsuyone): do NOT use the 0xFF04 feature 0x06 — it returns full-charge capacity
  (three 0x64 bytes), not live level; reads stuck at 100 % after drain.
- Deep sleep: the FF02 command channel does not answer; show `--` (provider returns no device).

### NOT implemented (deliberately, no safe capture)
- Protocol V2 mice (A5 V3 / K7 V2): 0x4D output packets, `[4D][01][01][len][cmdLE][biz][seq]`
  + XOR checksum over bytes 2..7+N at byte 8+N; battery = device-info cmd 0x0900 reply
  payload[12], charging payload[11], connection payload[10] (1 wired / 2 2.4G / 3 BT).
  Response framing unconfirmed against a real device → left as a documented future wave.
- 0xE2 input-report push channel (mousewatch) — additive only; polling already covers it.

### Harness note
- `NameFor` interface + ZOWIE override parameter changed to `string?` (fixes CS8604 at the
  BuildDevice call site; product string can be empty on some dongles).
- Tests: 23 new facts in `MchoseProtocolTests` (query layout, real-capture 98 % reply,
  ×10 scaling, invalid/foreign/garbage rejection, charge flags, collection matching for both
  protocols, keyboard header gates). Suite: 168/168.
