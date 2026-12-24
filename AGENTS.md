# AGENTS.md — Contributor & AI Agent Guide for WinDvb

Welcome! **WinDvb** is a hobby open-source project built purely for fun, RF curiosity, and hardware tinkering — **vibecoded** with AI coding agents and empirically tested against real USB hardware (primarily an **RTL-SDR Blog V4** over WinUSB).

Whether you're a human developer or an AI coding agent helping someone experiment, fork, fix bugs, or add weird RF features, this file gives you the exact layout, hardware safety rules, and build commands so you don't break anything.

---

## 1. Non-Negotiable Hardware Safety & Security Rules

1. **NEVER enable the RTL-SDR Blog V4 Bias-T (`GPIO0`):**
   - `Rtl2832Device.EnsureBiasTeeOff()` and `SetGpioOutputBit(0, true)` contain a hard safety interlock. Keep `GPIO0` strictly `0V / OFF` at all times so passive antennas or shorted coax never damage the dongle.
2. **Preserve RTL-SDR Blog V4 RF routing:**
   - Keep `GPIO5 = HIGH` for VHF/UHF (`>= 28.8 MHz`) so the HF upconverter stays bypassed.
   - Keep `reg 0x05` `airCable1In = 0x60` for VHF/FM/DAB (`< 250 MHz`) and `0x00` for UHF (`>= 250 MHz`).
   - Keep notch filter `reg 0x17` bit 3 OFF inside FM (`85–112 MHz`) and DAB (`172–242 MHz`) bands.
   - Blog V4 uses a shared `28.8 MHz` crystal (`XTAL_HIGH_CAP_0P`) — do not confuse it with generic `16 MHz` R828D dongles.
3. **Zero secrets in binaries or Git:**
   - Never hardcode API keys, GitHub PATs, or tokens anywhere in `src/`.
   - Telemetry is anonymous, technical-only (no IP, no usernames, no hostnames, no media/screenshots), and routed through the stateless Cloudflare Worker in `tools/telemetry-worker/worker.js`.

---

## 2. Repository Architecture

```text
WinDvb/
├── WinDvb.sln
├── src/
│   ├── WinDvb.Core/                 # Pure .NET 8 driver, DSP & runtime library
│   │   ├── Usb/WinUsbDevice.cs      # Direct Microsoft WinUSB P/Invoke wrapper
│   │   ├── Drivers/
│   │   │   ├── DvbDeviceRegistry.cs # VID/PID pre-filtered USB discovery
│   │   │   ├── Rtl28xx/             # RTL2832U (DVB-T + SDR IQ mode) & R820T/R828D/Blog V4
│   │   │   ├── Af9035/              # Experimental AF9035/IT9135/IT9303
│   │   │   └── CxUsb/               # Experimental MyGica/Geniatech T230
│   │   ├── Radio/                   # FM Stereo WBFM, IEC 62106 RDS (1-bit FEC),
│   │   │                            # welle.io-based DAB/DAB+ Mode I OFDM/FIC, WinMM PCM audio
│   │   ├── Ts/                      # 188-byte MPEG-TS alignment, PAT/PMT/SDT, LiveTsPipeStream
│   │   ├── Server/WinDvbEngine.cs   # Orchestrates TV, Radio, DVR, spectrum sweep & optional LAN HTTP
│   │   └── Services/                # AppSettings, TelemetryService, UpdateService
│   ├── WinDvb.App/                  # Native WPF desktop app (.NET 8 + embedded LibVLC 3.0.24)
│   │   ├── Themes/DarkStudioTheme.xaml  # Modern RF Studio dark theme + custom dark ComboBox
│   │   ├── MainWindow.xaml(.cs)     # TV, Scan, DVR, Signal, RF Lab, Settings
│   │   ├── MainWindow.Radio.cs      # Radio Studio UI (FM RDS + DAB/DAB+ + live spectrum)
│   │   └── OnboardingWindow.xaml    # First-run interactive guide
│   └── WinDvb.Installer/            # Elevated single-file WPF installer + WinUSB/Zadig assistant
├── tools/telemetry-worker/          # Optional Cloudflare Worker (stores anonymous JSON in GitHub)
└── docs/                            # GitHub Pages website (index.html, icon.png, screenshots/)
```

---

## 3. Build & Publish Commands (Windows x64, .NET 8 SDK)

```powershell
# Fast debug/release build check
dotnet build WinDvb.sln -c Release

# Publish standalone app (win-x64, self-contained)
dotnet publish src\WinDvb.App\WinDvb.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:DebugType=none -p:DebugSymbols=false -o dist\app-win-x64

# Publish compressed single-file elevated installer (requires src\WinDvb.Installer\payload.zip)
dotnet publish src\WinDvb.Installer\WinDvb.Installer.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -p:DebugSymbols=false -o dist\installer-out
```

### Quick Self-Tests Without RF Signal
- **DAB / DAB+ FIC Pipeline:** Call `DabFicDecoder.RunSelfTest()` (or click **Verify DAB+ Engine (Self-Test)** in the Radio → DAB/DAB+ tab) to deterministically test depuncturing (`PI_16`/`PI_15`/`PI_X`) → 64-state Rate-1/4 Viterbi → PRBS → CRC-16-CCITT → FIG `0/1`, `0/2`, `1/0`, `1/1`.
- **Zero-HTTP Verification:** By default, `WinDvb.exe` streams live MPEG-TS straight into LibVLC in RAM (`LiveTsPipeStream`) and does **not** bind port `8765` unless the user explicitly enables the optional LAN HTTP server in RF Lab.

---

## 4. Fun Ideas to Experiment With & Contribute

Feel free to fork, hack, or open a PR — no need to be overly formal:
- **DAB+ Audio Playback (MSC):** Add MSC time de-interleaving, FireCode/Reed-Solomon superframe assembly, and HE-AAC+ audio decoding on top of the existing Mode I OFDM + FIC engine.
- **More USB Tuners:** Test and complete live tuning for MyGica T230/T230C2, Astrometa (MN88473 / CXD2837ER), or AF9035/IT9135 dongles on real hardware.
- **DVB-T EPG (EIT PID `0x12`):** Parse Now/Next and 7-day Electronic Program Guide schedules in `MpegTsEngine.cs`.
- **Radio / RF Lab Extras:** Waterfall view, RDS PI country/region lookup, AM/Airband mode, or custom theme presets.

Have fun breaking and building things!
