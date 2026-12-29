# AGENTS.md

## Project Overview

**WinDvb** is a **100% native Windows desktop Digital TV & Radio Studio** built in **C# (.NET 8 + WPF)** with **embedded LibVLC 3.0.24** and direct **Microsoft WinUSB** user-mode drivers (zero WebView2, zero Java, zero local HTTP server by default).

- **Purpose & spirit:** Built purely for fun, curiosity, and RF tinkering — **vibecoded** with AI coding agents and empirically tested against real hardware (primarily an **RTL-SDR Blog V4**). Contributors and AI agents are encouraged to fork, experiment, fix bugs, and add new RF capabilities.
- **Core modes:**
  1. **Live TV (DVB-T/T2/C):** Native RTL2832U, CXUSB/MyGica T230/T230C (`Si2168 + Si2157/Si2141`), AF9035/IT9135 (`AF9033 + IT913x`), and Hauppauge HVR-900H (`TM6010 + ZL10353` via `libusbK`) hardware demodulators streaming 188-byte MPEG-TS packets directly into LibVLC in RAM (`LiveTsPipeStream`), with DXVA2/D3D11VA hardware decoding ON by default.
  2. **Analog TV Studio (`ViewAnalog`):** Hardware color PAL/SECAM/NTSC + Composite/S-Video + 48 kHz PCM audio on Hauppauge WinTV-HVR-900H (`TM6010 + XC3028L` over `libusbK`), plus experimental RTL2832U software AM video envelope beta.
  3. **Radio Studio — FM Radio (RDS):** Native SDR IQ mode (`960 kHz`), WBFM Stereo (19 kHz pilot PLL, 50/75 µs de-emphasis), IEC 62106 RDS decoder (with 1-bit CRC-10 FEC), Smart RF AGC + manual gain, band auto-scanner, and native WinMM 48 kHz stereo PCM audio.
  4. **Radio Studio — DAB / DAB+ (Band III) & ISDB-T 1-Seg:** Modeled on `AlbrechtL/welle.io` (38 Band III channels `5A–13F`, `2.048 MS/s` Mode I OFDM, `2048`-FFT, 64-state Rate-1/4 Viterbi FIC decoder, CRC-16-CCITT, FIG `0/1`/`0/2`/`1/0`/`1/1`) plus experimental Mode 3 ISDB-T 1-Seg (`Ch 14–69`, `+1/7 MHz`, `2.031746 MS/s`, TMCC decoder).

---

## Setup & Build Commands

**Requirements:** Windows 10/11 x64, [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0), PowerShell.

```powershell
# 1. Restore & build entire solution (must pass with 0 warnings, 0 errors)
dotnet build WinDvb.sln -c Release --nologo

# 2. Publish standalone desktop app (self-contained win-x64, no PDBs)
dotnet publish src\WinDvb.App\WinDvb.App.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=false `
  -p:DebugType=none -p:DebugSymbols=false -o dist\app-win-x64 --nologo

# Prune unused LibVLC architectures, locales & plugins against previous release ZIP,
# and preserve the matching VLC 3.0.24 x64 libdshow_plugin.dll (omitted by NuGet package!)
# Back up dist\app-win-x64\libvlc\win-x64\plugins\access\libdshow_plugin.dll BEFORE publish,
# restore it AFTER publish, then prune dist\app-win-x64\libvlc to match the prior release ZIP (~81 MB ZIP).
Remove-Item -Recurse -Force dist\app-win-x64\libvlc\win-x86, dist\app-win-x64\libvlc\win-arm64, dist\app-win-x64\libvlc\win-x64\locale -ErrorAction SilentlyContinue
Get-ChildItem dist\app-win-x64 -Recurse -Filter "*.pdb" | Remove-Item -Force

# 3. Create portable ZIP and embed as installer payload
# (Pack dist\app-win-x64 -> dist\WinDvb-<ver>-win-x64.zip and copy to src\WinDvb.Installer\payload.zip)

# 4. Publish compressed single-file elevated Admin installer
dotnet publish src\WinDvb.Installer\WinDvb.Installer.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true `
  -p:DebugType=none -p:DebugSymbols=false -o dist\installer-out --nologo
```

---

## Repository Map

```text
WinDvb/
├── WinDvb.sln
├── AGENTS.md                        # This file
├── README.md                        # Human-facing overview & screenshots
├── src/
│   ├── WinDvb.Core/                 # Hardware drivers, DSP, TS engine, services (net8.0-windows)
│   │   ├── Usb/
│   │   │   ├── WinUsbDevice.cs      # Direct winusb.dll / setupapi.dll P/Invoke
│   │   │   ├── LibUsbKDevice.cs     # Direct libusbK.dll P/Invoke (Isoch + Bulk for TM6010)
│   │   │   └── UsbDriverInstaller.cs # Built-in 1-click WinUSB & libusbK INF/CAT/Sign installer
│   │   ├── DriverPayload/           # Signed libusbK.sys + libusbK.dll (148 KB embedded)
│   │   ├── Drivers/
│   │   │   ├── DvbDeviceRegistry.cs # Fast VID/PID pre-filtered WinUSB + libusbK discovery
│   │   │   ├── DvbTypes.cs          # IDvbDevice, DvbTelemetry, DeliverySystem
│   │   │   ├── EmbeddedFirmware.cs  # Shared embedded firmware resource loader
│   │   │   ├── Rtl28xx/
│   │   │   │   ├── Rtl2832Device.cs # RTL2832U DVB-T demod + SDR IQ mode + Bias-T interlock
│   │   │   │   └── R82xxTuner.cs    # R820T/R820T2/R828D/Blog V4 PLL, BW & 29-step gain table
│   │   │   ├── CxUsb/               # Full MyGica T230/T230C/T230C2/PT362 (Si2168 + Si2157/41)
│   │   │   ├── Af9035/              # Beta AF9035 / IT9135 (AF9033 + IT913x, checksum self-test)
│   │   │   └── Tm6010/              # Full Hauppauge HVR-900H (TM6010 + XC3028L + ZL10353)
│   │   ├── Analog/
│   │   │   ├── AnalogChannelPlan.cs # 11 worldwide analog TV channel plans (PAL/NTSC/SECAM)
│   │   │   ├── AnalogEngine.cs      # TM6010 HW color TV + full-frame RTL2832 rasterizer & multi-tuner scan
│   │   │   └── DirectShowAnalogHelper.cs # Pure COM ICreateDevEnum for EasyCAP/EM28xx/CX231xx
│   │   ├── Radio/
│   │   │   ├── RadioModels.cs       # SavedFmStation, SavedDabService, RadioStore, snapshots
│   │   │   ├── WinMmAudioOut.cs     # Native winmm.dll 48 kHz 16-bit stereo PCM (16-buffer ring)
│   │   │   ├── FmDemodulator.cs     # 960 kHz IQ -> 95 kHz FIR -> 192 kHz MPX -> 48 kHz Stereo
│   │   │   ├── RdsDecoder.cs        # 57 kHz BPSK Manchester matched filter + 1-bit CRC-10 FEC
│   │   │   ├── DabConstants.cs      # Band III 5A-13F table, Mode I params, freq de-interleaver
│   │   │   ├── DabOfdmEngine.cs     # 2.048 MS/s radix-2 2048-FFT, NULL sync, CP freq offset
│   │   │   ├── DabFicDecoder.cs     # PI_16/15/X depunct, 64-state Viterbi, PRBS, CRC-16, FIGs
│   │   │   ├── IsdbtOfdmEngine.cs   # Mode 3 ISDB-T 1-Seg 2048-FFT, GI detect, CFO & TMCC decoder
│   │   │   └── RadioEngine.cs       # 2-thread producer/consumer IQ pipeline, Smart AGC, scanners
│   │   ├── Ts/
│   │   │   ├── MpegTsEngine.cs      # 188-byte sync, PAT/PMT/SDT parsing, PID stats
│   │   │   └── LiveTsPipeStream.cs  # Zero-HTTP in-memory StreamMediaInput pipe to LibVLC
│   │   ├── Server/WinDvbEngine.cs   # Unified runtime coordinator (TV + Radio + DVR + optional LAN)
│   │   └── Services/
│   │       ├── AppSettings.cs       # Persistent %APPDATA%\WinDvb\settings.json
│   │       ├── TelemetryService.cs  # Anonymous offline-queued diagnostic client
│   │       └── UpdateService.cs     # GitHub Releases auto-update checker
│   ├── WinDvb.App/                  # Native WPF UI (net8.0-windows, LibVLCSharp.WPF)
│   │   ├── Themes/DarkStudioTheme.xaml  # Modern RF Studio theme + custom dark ComboBox template
│   │   ├── MainWindow.xaml(.cs)     # Live TV, Scan, DVR, Signal, RF Lab, Settings
│   │   ├── MainWindow.Analog.cs     # Analog TV Studio (WriteableBitmap + DirectShow/UVC dshow://)
│   │   ├── MainWindow.Radio.cs      # Radio Studio (FM RDS + HVR-900H HW FM + DAB+ + ISDB-T 1-Seg)
│   │   ├── DriverInstallWindow.xaml # Built-in 1-click UAC USB Driver Installer (zero Zadig)
│   │   ├── UpdateDialogWindow.xaml  # Rich 1-click in-place auto-updater modal
│   │   ├── OnboardingWindow.xaml    # Animated 4-step first-run setup guide
│   │   └── Localization/Strings.cs  # Runtime 15-language localization (100% key parity + AR RTL)
│   └── WinDvb.Installer/            # Elevated single-file WPF installer + built-in WinUSB/libusbK assistant
├── tools/telemetry-worker/          # Stateless Cloudflare Worker -> private GitHub repo
└── docs/                            # GitHub Pages site (index.html, icon.png, screenshots/)
```

---

## Hardware & DSP Invariants (Do Not Break)

1. **RTL-SDR Blog V4 Bias-T Safety (`GPIO0`):**
   - `GPIO0` controls the 4.5V Bias-T on the Blog V4. **NEVER** set `GPIO0` high.
   - Preserve `Rtl2832Device.EnsureBiasTeeOff()` and the safety interlock in `SetGpioOutputBit(0, true)`.
2. **RTL-SDR Blog V4 RF Path & Clock:**
   - Shared `28.8 MHz` TCXO (`XTAL_HIGH_CAP_0P`) — do **not** run generic R828D `xtalCheck()` or treat Blog V4 as a `16 MHz` R828D.
   - Re-read the 24C02 EEPROM *after* power-up in `Rtl2832Device.Open()` to prevent cold-boot EP0 glitches from misidentifying Blog V4.
   - Keep `GPIO5 = HIGH` for VHF/UHF (`>= 28.8 MHz`).
   - Keep `reg 0x05` `airCable1In = 0x60` for `< 250 MHz` (FM/DAB) and `0x00` for `>= 250 MHz` (UHF TV).
   - Keep notch filter `reg 0x17` bit 3 **OFF** inside FM (`85–112 MHz`) and DAB (`172–242 MHz`).
3. **RTL2832U Mode Switching (DVB-T ↔ SDR IQ):**
   - `WinDvbEngine` pauses the DVB-T pump (`_radioActive = true`) while `RadioEngine` owns the `Rtl2832Device` in SDR IQ mode (`EnterSdrMode`).
   - Calling `Rtl2832Device.Tune(...)` for DVB-T automatically calls `ExitSdrModeToDvbt()` to restore the hardware DVB-T demodulator cleanly.
4. **Radio Threading & Audio Stability:**
   - Never run DSP, WinMM writes, or I2C gain changes on the USB bulk reader thread. `RadioEngine` uses a dedicated `ThreadPriority.Highest` USB reader (`64 KB` reads → bounded `Channel<byte[]>`) feeding a separate DSP/audio consumer thread, with calm `1500 ms` AGC hysteresis.
   - FM IQ sample rate is `960,000 Hz` (`28.8 MHz / 30` exact integer ratio → 0 Hz drift) with `350 kHz` R82xx IF filter and `95 kHz` 31-tap Blackman channel FIR.
5. **DAB Mode I Puncturing & Sync:**
   - FIC block = `2304` punctured soft bits (`21 * 96` via `PI_16` + `3 * 92` via `PI_15` + `12` tail bits via `PI_X` → `3096` depunctured soft bits → `768` info + `6` tail bits).
   - Keep `DabOfdmEngine` NULL-dip `TimeSynced` threshold at `>= 6.5 dB` to avoid false sync on empty noise channels.

---

## Code Style & UI Conventions

- **C# / .NET 8:** `<Nullable>enable</Nullable>`, `<ImplicitUsings>enable</ImplicitUsings>`, file-scoped namespaces, target **0 warnings and 0 errors** on `dotnet build WinDvb.sln -c Release`.
- **WPF Theme (`DarkStudioTheme.xaml`):**
  - **Modern RF Studio** dark aesthetic: obsidian background (`#0A0D13`), elevated cards (`#161D2B`), hairline borders (`#253045`), electric cyan (`#22D3EE`), emerald (`#10B981`), amber (`#F59E0B`), rose (`#F43F5E`).
  - Keep all existing XAML resource keys intact (`AppBgBrush`, `ChromeBrush`, `GlassCard`, `LcdPanel`, `PrimaryButton`, `DarkButton`, `DangerButton`, `NavRailButton`, `PillRadio`, etc.).
  - Keep the custom dark `ControlTemplate` on `ComboBox` so Windows never falls back to light/white chrome.
- **Settings Re-entrancy:** Always guard programmatic UI updates in `MainWindow.xaml.cs` with `_settingsInitializing` (using `try/finally`) so initial loading never overwrites `settings.json` booleans.
- **User Data Paths:**
  - `%APPDATA%\WinDvb\settings.json` (first-run flag is `FirstRunCompleted`)
  - `%APPDATA%\WinDvb\channels.json`
  - `%APPDATA%\WinDvb\radio_stations.json`
  - `%APPDATA%\WinDvb\install_meta.json` (written by installer, ingested once and deleted on first launch)
  - `%LOCALAPPDATA%\WinDvb\telemetry_queue.jsonl`

---

## Testing & Verification Instructions

Before committing or opening a PR, run and verify:

1. **Zero-warning build:** `dotnet build WinDvb.sln -c Release --nologo` → `0 Warning(s), 0 Error(s)`.
2. **Deterministic self-test suite (12/12):** Run `WinDvb.exe --self-test` and verify `12/12 [PASS]` (`ExitCode 0`), covering MPEG-TS, AF9035, TM6010, DAB+, ISDB-T end-to-end IQ→TMCC, DriverInstaller, DirectShow, UpdateService (`ZipSlip`), Telemetry (`drop4xx` & dedup), ScanPlan, 15-language 100%-key localization, and Analog 11-standard + full-frame 4Q rasterizer.
3. **Runtime smoke check:** Launch `dist\app-win-x64\WinDvb.exe`, verify the window stays alive without XAML/resource exceptions and does **not** listen on TCP port `8765` unless LAN HTTP mode is manually enabled.
4. **Live hardware check (when a WinUSB RTL-SDR dongle is attached):** Verify `BiasTeeSafelyOff == true`, FM band scan & audio playback without dropouts, and clean return from Radio mode back to DVB-T mode (`PllLocked == true`).
5. **Keep test scripts out of Git:** Put temporary test harnesses outside the `WinDvb/` repository (do not commit scratch projects or `.ts` captures).

---

## Security & Privacy Considerations

- **Never embed secrets** (GitHub tokens, API keys, passwords) in `src/` or compiled binaries.
- **Anonymous technical diagnostics only:** `TelemetryService` scrubs Windows usernames (`C:\Users\<user>`) and **never** collects IP addresses, hostnames, screenshots, or audio/video streams.
- Whenever you add a new telemetry event type in `TelemetryService.cs`, also add its name to `ALLOWED_TYPES` in `tools/telemetry-worker/worker.js`.

---

## Release & Version Bump Checklist

When bumping the version (e.g. `4.3.4` → `4.4.0`), update all of these files consistently:
1. `src/WinDvb.Core/Server/WinDvbEngine.cs` (`CurrentVersion` and `WinDvbStatusSnapshot.AppVersion`)
2. `src/WinDvb.Core/Services/TelemetryService.cs` (default `appVersion`)
3. `src/WinDvb.Core/Services/UpdateService.cs` (`User-Agent`)
4. `src/WinDvb.App/WinDvb.App.csproj` (`<Version>`)
5. `src/WinDvb.App/MainWindow.xaml` (Window `Title` and top bar version pill)
6. `src/WinDvb.Installer/WinDvb.Installer.csproj` (`<AssemblyName>`, `<Version>`)
7. `src/WinDvb.Installer/app.manifest` (`assemblyIdentity version`)
8. `src/WinDvb.Installer/SetupWindow.xaml` and `SetupWindow.xaml.cs`
9. `README.md` and `docs/index.html`

---

## Open Ideas for Experimentation

- **DAB+ Audio Playback (MSC):** Implement MSC time de-interleaving, FireCode/Reed-Solomon superframe assembly, and HE-AAC+ decoding on top of the existing Mode I OFDM + FIC engine.
- **Additional USB Tuners:** Complete live tuning and testing for MyGica T230/T230C2, Astrometa (MN88473 / CXD2837ER), or AF9035/IT9135 dongles.
- **DVB-T EPG:** Parse EIT (`PID 0x12`) Now/Next and 7-day program schedules in `MpegTsEngine.cs`.
- **RF Lab Extras:** Live waterfall display, RDS PI country/network lookup, or AM/Airband demodulation.
